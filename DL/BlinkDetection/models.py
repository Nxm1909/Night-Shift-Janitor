"""Deep learning models for eye-state classification (open vs closed).

Every model takes grayscale eye crops [N, 1, S, S] in [0, 1] (S = model.input_size) and returns one logit per
image (> 0 means "eye closed"). Normalisation is part of the network, so the exported ONNX model is fed raw
[0, 1] pixels from Python or Unity.

  cnn          BlinkCNN, custom 7-layer CNN (~0.58M params), trained from scratch          input 64
  effnet       EfficientNet-B0 pretrained on ImageNet, fine-tuned (~4.0M params)             input 96
  effnet_s5    EfficientNet-B0 cut after stage 5 + 1x1 conv head (~0.91M params)             input 96
  mobilenetv3  MobileNetV3-Large backbone (classifier removed) + linear head (~2.97M params) input 96
  mobilenetv2  MobileNetV2 pretrained on ImageNet, fine-tuned (~2.2M params)                 input 64
"""
import torch
import torch.nn as nn


class Normalize(nn.Module):
    """[0, 1] grayscale -> ImageNet-like statistics (gray mean/std of the RGB ImageNet values)."""

    def __init__(self, mean=0.5, std=0.5):
        super().__init__()
        self.mean, self.std = mean, std

    def forward(self, x):
        return (x - self.mean) / self.std


def conv_bn_relu(cin, cout):
    return nn.Sequential(nn.Conv2d(cin, cout, 3, padding=1, bias=False), nn.BatchNorm2d(cout), nn.ReLU(inplace=True))


class BlinkCNN(nn.Module):
    """Custom convolutional neural network (~0.58M parameters), the original baseline.

    64x64 -> [32 x2] pool -> 32x32 -> [64 x2] pool -> 16x16 -> [128 x2] pool -> 8x8 -> [256] -> GAP -> FC
    """
    input_size = 64

    def __init__(self, dropout=0.3):
        super().__init__()
        self.norm = Normalize()
        self.features = nn.Sequential(
            conv_bn_relu(1, 32), conv_bn_relu(32, 32), nn.MaxPool2d(2),
            conv_bn_relu(32, 64), conv_bn_relu(64, 64), nn.MaxPool2d(2),
            conv_bn_relu(64, 128), conv_bn_relu(128, 128), nn.MaxPool2d(2),
            conv_bn_relu(128, 256),
        )
        self.pool = nn.AdaptiveAvgPool2d(1)
        self.head = nn.Sequential(nn.Flatten(), nn.Dropout(dropout), nn.Linear(256, 1))

    def forward(self, x):
        return self.head(self.pool(self.features(self.norm(x)))).squeeze(1)

    def parameter_groups(self):
        return [{"params": self.parameters(), "lr_scale": 1.0}]


def _gray_stem(conv):
    """Replace an RGB stem convolution by a 1-channel one whose filter is the sum of the RGB filters."""
    gray = nn.Conv2d(1, conv.out_channels, conv.kernel_size, conv.stride, conv.padding, bias=conv.bias is not None)
    with torch.no_grad():
        gray.weight.copy_(conv.weight.sum(dim=1, keepdim=True))
        if conv.bias is not None:
            gray.bias.copy_(conv.bias)
    return gray


class PretrainedEye(nn.Module):
    """ImageNet-pretrained backbone fine-tuned for eye state (transfer learning).

    The backbone gets a smaller learning rate than the new head (discriminative fine-tuning).
    """

    def __init__(self, arch, pretrained=True, dropout=0.3):
        super().__init__()
        import torchvision.models as tvm

        if arch == "effnet":
            net = tvm.efficientnet_b0(weights=tvm.EfficientNet_B0_Weights.IMAGENET1K_V1 if pretrained else None)
            net.features[0][0] = _gray_stem(net.features[0][0])
            features, width = net.features, net.classifier[1].in_features
            self.input_size = 96
        elif arch == "mobilenetv3":
            net = tvm.mobilenet_v3_large(weights=tvm.MobileNet_V3_Large_Weights.IMAGENET1K_V2 if pretrained else None)
            net.features[0][0] = _gray_stem(net.features[0][0])
            features, width = net.features, net.classifier[0].in_features
            self.input_size = 96
        elif arch == "mobilenetv2":
            net = tvm.mobilenet_v2(weights=tvm.MobileNet_V2_Weights.IMAGENET1K_V1 if pretrained else None)
            net.features[0][0] = _gray_stem(net.features[0][0])
            features, width = net.features, net.last_channel
            self.input_size = 64
        else:
            raise ValueError(arch)
        self.norm = Normalize(0.449, 0.226)     # gray value of the ImageNet mean / std
        self.features = features
        self.pool = nn.AdaptiveAvgPool2d(1)
        self.head = nn.Sequential(nn.Flatten(), nn.Dropout(dropout), nn.Linear(width, 1))

    def forward(self, x):
        return self.head(self.pool(self.features(self.norm(x)))).squeeze(1)

    def parameter_groups(self):
        return [{"params": self.features.parameters(), "lr_scale": 0.3},
                {"params": self.head.parameters(), "lr_scale": 1.0}]


class TruncatedEffNet(nn.Module):
    """EfficientNet-B0 cut after stage 5 (features[0:6], output 112 x 6 x 6 at 96 px) - compact student model.

    Stage outputs of MBConv blocks are linear bottlenecks (BN, no activation), so a GAP + Linear placed directly on
    them would leave the classifier with no non-linearity after stage 5. Like the original EfficientNet conv head,
    a 1x1 conv + BN + SiLU expands the features (112 -> 512) before pooling.
    """
    input_size = 96

    def __init__(self, pretrained=True, dropout=0.3, cut=6, head_width=512):
        super().__init__()
        import torchvision.models as tvm

        net = tvm.efficientnet_b0(weights=tvm.EfficientNet_B0_Weights.IMAGENET1K_V1 if pretrained else None)
        net.features[0][0] = _gray_stem(net.features[0][0])
        self.norm = Normalize(0.449, 0.226)
        self.features = nn.Sequential(*list(net.features.children())[:cut])
        width = {5: 80, 6: 112, 7: 192}[cut]
        self.conv_head = nn.Sequential(nn.Conv2d(width, head_width, 1, bias=False), nn.BatchNorm2d(head_width), nn.SiLU(inplace=True))
        self.pool = nn.AdaptiveAvgPool2d(1)
        self.head = nn.Sequential(nn.Flatten(), nn.Dropout(dropout), nn.Linear(head_width, 1))

    def forward(self, x):
        return self.head(self.pool(self.conv_head(self.features(self.norm(x))))).squeeze(1)

    def parameter_groups(self):
        return [{"params": self.features.parameters(), "lr_scale": 0.3},
                {"params": list(self.conv_head.parameters()) + list(self.head.parameters()), "lr_scale": 1.0}]


MODELS = ("cnn", "effnet", "effnet_s5", "mobilenetv3", "mobilenetv2")


def build_model(name, pretrained=True):
    if name == "cnn":
        return BlinkCNN()
    if name == "effnet_s5":
        return TruncatedEffNet(pretrained=pretrained)
    if name in MODELS:
        return PretrainedEye(name, pretrained=pretrained)
    raise ValueError(f"Unknown model '{name}'. Choose from: {', '.join(MODELS)}")


def count_parameters(model):
    return sum(p.numel() for p in model.parameters() if p.requires_grad)


class ProbabilityHead(nn.Module):
    """Wraps a model so it outputs P(eye closed) instead of a logit (used for ONNX export)."""

    def __init__(self, model):
        super().__init__()
        self.model = model

    def forward(self, eyes):
        return torch.sigmoid(self.model(eyes))
