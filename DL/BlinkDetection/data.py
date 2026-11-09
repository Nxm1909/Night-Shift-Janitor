"""Loading the processed eye images, GPU-side augmentation and the robustness (corruption) benchmark."""
import math

import numpy as np
import pandas as pd
import torch
import torch.nn.functional as F

from common import DATA_PROCESSED

CORRUPTIONS = ("clean", "dark", "very_dark", "glare", "glasses", "narrow_eye", "head_angle", "low_res", "blur", "noise")


def load_processed():
    images_path = DATA_PROCESSED / "images.npy"
    if not images_path.exists():
        raise SystemExit("Processed data not found. Run: python prepare_data.py")
    images = np.load(images_path)
    meta = pd.read_csv(DATA_PROCESSED / "meta.csv")
    if "dataset" not in meta.columns:
        meta["dataset"] = "mrl"
    return images, meta


def split_indices(meta, split, limit=None, seed=0, dataset=None):
    mask = meta["split"].to_numpy() == split
    if dataset is not None:
        mask &= meta["dataset"].to_numpy() == dataset
    idx = np.flatnonzero(mask)
    if limit and limit < len(idx):
        idx = np.random.default_rng(seed).choice(idx, size=limit, replace=False)
    return idx


def to_float(batch_u8, size=None):
    """uint8 [B, H, W] -> float [B, 1, size, size] in [0, 1]."""
    x = batch_u8.unsqueeze(1).float().div_(255.0)
    if size is not None and size != x.shape[-1]:
        x = F.interpolate(x, size=(size, size), mode="bilinear", align_corners=False, antialias=True)
    return x


# --------------------------------------------------------------------------------------------- primitives
def _gaussian_kernel(sigma, size, device):
    ax = torch.arange(size, device=device, dtype=torch.float32) - (size - 1) / 2
    k = torch.exp(-(ax ** 2) / (2 * sigma ** 2))
    k = k / k.sum()
    return (k[:, None] * k[None, :]).view(1, 1, size, size)


def affine(x, angle_deg, zoom, squash, shear, tx, ty, flip):
    """Per-sample affine warp. zoom < 1 zooms in, squash > 1 compresses the eye vertically (narrow eye),
    shear slants it like a turned head."""
    a = angle_deg * math.pi / 180
    cos, sin = torch.cos(a), torch.sin(a)
    s00, s01, s11 = zoom * flip, shear, zoom * squash
    theta = torch.stack([torch.stack([cos * s00, cos * s01 - sin * s11, tx], 1),
                         torch.stack([sin * s00, sin * s01 + cos * s11, ty], 1)], 1)
    grid = F.affine_grid(theta, x.shape, align_corners=False)
    return F.grid_sample(x, grid, mode="bilinear", padding_mode="border", align_corners=False)


def glare(x, cx, cy, radius, strength):
    """Additive Gaussian highlight (lamp / screen reflection on the cornea or glasses). Inputs are [N] tensors."""
    n, _, h, w = x.shape
    ys = torch.linspace(0, 1, h, device=x.device).view(1, h, 1)
    xs = torch.linspace(0, 1, w, device=x.device).view(1, 1, w)
    d2 = (xs - cx.view(n, 1, 1)) ** 2 + (ys - cy.view(n, 1, 1)) ** 2
    blob = torch.exp(-d2 / (2 * radius.view(n, 1, 1) ** 2)) * strength.view(n, 1, 1)
    return x + blob.unsqueeze(1)


def glasses(x, y0, slope, thickness, darkness, tint, reflection):
    """A dark frame line across the crop, slightly tinted lens and a faint rectangular screen reflection."""
    n, _, h, w = x.shape
    ys = torch.linspace(0, 1, h, device=x.device).view(1, h, 1)
    xs = torch.linspace(0, 1, w, device=x.device).view(1, 1, w)
    line_y = y0.view(n, 1, 1) + slope.view(n, 1, 1) * (xs - 0.5)
    frame = (ys - line_y).abs() < thickness.view(n, 1, 1)
    x = x * tint.view(n, 1, 1, 1)
    x = torch.where(frame.unsqueeze(1), x * darkness.view(n, 1, 1, 1), x)
    rect = (xs > 0.55) & (xs < 0.85) & (ys > 0.25) & (ys < 0.5)
    return x + rect.unsqueeze(1) * reflection.view(n, 1, 1, 1)


def low_res(x, size):
    s = x.shape[-1]
    small = F.interpolate(x, size=(size, size), mode="bilinear", align_corners=False, antialias=True)
    return F.interpolate(small, size=(s, s), mode="bilinear", align_corners=False)


def blur(x, sigma):
    k = _gaussian_kernel(sigma, 7, x.device)
    return F.conv2d(F.pad(x, (3, 3, 3, 3), mode="replicate"), k)


def photometric(x, gamma, contrast, brightness):
    n = x.shape[0]
    x = x.clamp(1e-4, 1).pow(gamma.view(n, 1, 1, 1))
    mean = x.mean(dim=(1, 2, 3), keepdim=True)
    x = (x - mean) * contrast.view(n, 1, 1, 1) + mean
    return x * brightness.view(n, 1, 1, 1)


# --------------------------------------------------------------------------------------------- augmentation
class GpuAugment:
    """Vectorised training augmentation on the GPU (no DataLoader workers needed on Windows).

    basic : zoom, rotation +-15, shift, flip, gamma/contrast/brightness, blur, noise, bright patch (v1 recipe)
    strong: basic + wider zoom (MRL and CEW crop tightly differently), vertical squash (narrow / monolid eyes),
            shear (head yaw), low light, glare highlights, synthetic glasses frames and lens reflections,
            low resolution / defocus (cheap webcams), sensor noise and occlusion (hair).
    """

    def __init__(self, device, strength="strong"):
        self.device = device
        self.strong = strength == "strong"

    def _u(self, n, lo, hi):
        return torch.empty(n, device=self.device).uniform_(lo, hi)

    def _mask(self, n, p):
        return (torch.rand(n, device=self.device) < p).view(n, 1, 1, 1)

    def __call__(self, x):
        n = x.shape[0]
        flip = torch.where(torch.rand(n, device=self.device) < 0.5, -1.0, 1.0)
        if self.strong:
            squash = torch.where(torch.rand(n, device=self.device) < 0.4, self._u(n, 1.0, 1.4), torch.ones(n, device=self.device))
            x = affine(x, self._u(n, -20, 20), self._u(n, 0.78, 1.25), squash, self._u(n, -0.2, 0.2),
                       self._u(n, -0.08, 0.08), self._u(n, -0.08, 0.08), flip)
        else:
            one = torch.ones(n, device=self.device)
            x = affine(x, self._u(n, -15, 15), self._u(n, 0.88, 1.08), one, 0 * one,
                       self._u(n, -0.06, 0.06), self._u(n, -0.06, 0.06), flip)

        if self.strong:
            # resolution / focus of cheap webcams
            m = self._mask(n, 0.3)
            x = torch.where(m, low_res(x, int(torch.randint(14, 40, (1,)).item())), x)
            m = self._mask(n, 0.25)
            x = torch.where(m, blur(x, float(np.random.uniform(0.6, 1.8))), x)
            # glasses
            m = self._mask(n, 0.25)
            g = glasses(x, self._u(n, 0.08, 0.92), self._u(n, -0.3, 0.3), self._u(n, 0.01, 0.04),
                        self._u(n, 0.1, 0.55), self._u(n, 0.85, 1.05), self._u(n, 0.0, 0.35))
            x = torch.where(m, g, x)
            # glare highlights (two chances)
            for p in (0.3, 0.15):
                m = self._mask(n, p)
                x = torch.where(m, glare(x, self._u(n, 0.1, 0.9), self._u(n, 0.15, 0.85), self._u(n, 0.03, 0.14),
                                         self._u(n, 0.4, 1.0)), x)
            # lighting: normal or dark room lit by the monitor
            dark = self._mask(n, 0.25).view(n)
            gamma = torch.where(dark, self._u(n, 1.3, 2.4), self._u(n, 0.5, 1.6))
            bright = torch.where(dark, self._u(n, 0.15, 0.45), self._u(n, 0.6, 1.4))
            x = photometric(x, gamma, self._u(n, 0.5, 1.4), bright)
            noise_sigma = torch.where(dark, self._u(n, 0.02, 0.09), self._u(n, 0.0, 0.05)).view(n, 1, 1, 1)
            x = x + self._mask(n, 0.5) * torch.randn_like(x) * noise_sigma
            # occlusion (hair, hand)
            x = self._erase(x, p=0.15, value_lo=0.0, value_hi=1.0)
        else:
            x = photometric(x, self._u(n, 0.6, 1.6), self._u(n, 0.6, 1.4), self._u(n, 0.6, 1.4))
            x = torch.where(self._mask(n, 0.3), blur(x, 1.0), x)
            x = x + self._mask(n, 0.3) * torch.randn_like(x) * self._u(n, 0.01, 0.06).view(n, 1, 1, 1)
            x = self._erase(x, p=0.2, value_lo=0.8, value_hi=1.0)
        return x.clamp_(0, 1)

    def _erase(self, x, p, value_lo, value_hi):
        n, _, h, w = x.shape
        erase = torch.rand(n, device=self.device) < p
        if not erase.any():
            return x
        ys = torch.arange(h, device=self.device).view(1, h, 1)
        xs = torch.arange(w, device=self.device).view(1, 1, w)
        bh = torch.randint(h // 10, h // 4, (n, 1, 1), device=self.device)
        bw = torch.randint(w // 10, w // 4, (n, 1, 1), device=self.device)
        y0 = (torch.rand(n, 1, 1, device=self.device) * (h - bh)).long()
        x0 = (torch.rand(n, 1, 1, device=self.device) * (w - bw)).long()
        box = (ys >= y0) & (ys < y0 + bh) & (xs >= x0) & (xs < x0 + bw) & erase.view(n, 1, 1)
        value = self._u(n, value_lo, value_hi).view(n, 1, 1, 1)
        return torch.where(box.unsqueeze(1), value, x)


# --------------------------------------------------------------------------------------------- robustness benchmark
def corrupt(x, kind, seed=0):
    """Deterministic corruption of a batch for the robustness benchmark (same images for every model)."""
    if kind == "clean":
        return x
    n, dev = x.shape[0], x.device
    g = torch.Generator(device=dev).manual_seed(seed)

    def u(lo, hi):
        return torch.rand(n, generator=g, device=dev) * (hi - lo) + lo

    one = torch.ones(n, device=dev)
    if kind == "dark":
        x = photometric(x, 1.6 * one, 0.8 * one, 0.35 * one) + torch.randn(x.shape, generator=g, device=dev) * 0.03
    elif kind == "very_dark":
        x = photometric(x, 2.2 * one, 0.7 * one, 0.18 * one) + torch.randn(x.shape, generator=g, device=dev) * 0.05
    elif kind == "glare":
        x = glare(x, u(0.3, 0.7), u(0.3, 0.6), 0.09 * one, 0.9 * one)
    elif kind == "glasses":
        x = glasses(x, torch.where(u(0, 1) < 0.5, u(0.12, 0.22), u(0.78, 0.88)), u(-0.2, 0.2), 0.025 * one,
                    0.25 * one, 0.92 * one, 0.25 * one)
    elif kind == "narrow_eye":
        x = affine(x, 0 * one, one, 1.35 * one, 0 * one, 0 * one, 0 * one, one)
    elif kind == "head_angle":
        sign = torch.where(u(0, 1) < 0.5, -one, one)
        x = affine(x, 20 * sign, one, one, 0.18 * sign, 0 * one, 0 * one, one)
    elif kind == "low_res":
        x = low_res(x, 20)
    elif kind == "blur":
        x = blur(x, 1.6)
    elif kind == "noise":
        x = x + torch.randn(x.shape, generator=g, device=dev) * 0.08
    else:
        raise ValueError(kind)
    return x.clamp(0, 1)
