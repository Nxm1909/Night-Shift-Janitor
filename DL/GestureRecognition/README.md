# Gesture Recognition (Deep Learning) – điều khiển minigame AR bằng cử chỉ tay

Model nhận diện **cử chỉ tay từ camera sau của điện thoại** trong minigame AR dọn rác:

| Cử chỉ | Lớp | Tác dụng trong game |
|---|---|---|
| Chụm ngón cái + ngón trỏ (ký hiệu OK) | `pinch` | Joystick ảo: giữ chụm rồi kéo tay để chibi đi |
| Nắm tay | `fist` | Dọn bãi rác đang đứng cạnh (giữ khoảng 1 giây) |
| Bàn tay mở | `open` | Không thao tác |
| Tay ở tư thế khác | `none` | Không thao tác |

```
Camera ARCore (ảnh CPU) → BlazeHand: phát hiện lòng bàn tay (192×192) → 21 điểm khớp (224×224)
   → chuẩn hoá điểm khớp (42 số: bỏ vị trí, góc xoay, kích thước, tay trái/phải)
   → gesture_mlp.onnx (MLP 42→128→64→4, 14,4k tham số) → P(none, open, fist, pinch)
   → GestureStateMachine (3 khung liên tiếp, ngưỡng 0,6, joystick theo điểm bắt đầu chụm)
```

Tất cả chạy **trên điện thoại** bằng Unity Inference Engine 2.4 (`Assets/_Project/AR/Scripts/Gestures`), không cần mạng.

## Dữ liệu

**HaGRIDv2** (SberDevices, WACV 2024; giấy phép biến thể CC BY-SA 4.0), chỉ dùng **file annotation có sẵn 21 điểm khớp MediaPipe** (`annotations_with_landmarks/annotations.zip`, ~720 MB). Không cần tải 1,5 TB ảnh.

| Split (theo người, giữ nguyên HaGRID) | Tổng | none | open | fist | pinch |
|---|---|---|---|---|---|
| train | 241.476 | 126.858 | 68.738 | 22.824 | 23.056 |
| val | 39.777 | 24.923 | 8.935 | 2.923 | 2.996 |
| test | 50.277 | 25.500 | 14.911 | 4.877 | 4.989 |

Ánh xạ nhãn trong `common.py`: `ok`→pinch, `fist`→fist, `palm`/`stop`/`stop_inverted`→open, `no_gesture` và ~25 cử chỉ khác→none (mỗi nhãn tối đa 2.500 mẫu). Các nhãn dễ nhầm với chụm/nắm (`grabbing`, `grip`, `thumb_index`, `thumb_index2`) **bị loại** khỏi train.

**Tăng cường dữ liệu** (chạy trên GPU, `train.py`):
- **Tỉ lệ ảnh:** kéo giãn trục x ngẫu nhiên ×0,5–2. HaGRID không ghi kích thước ảnh, và camera điện thoại cho ảnh ngang.
- **Nhìn từ trên xuống:** ép dẹt theo một trục ngẫu nhiên ×0,65–1, mô phỏng bàn tay nhìn từ điện thoại đặt trên giá.
- **Nhiễu:** điểm khớp rung 4% chiều dài lòng bàn tay, vì BlazeHand trên điện thoại nhiễu hơn annotation của HaGRID.

## Kết quả (HaGRIDv2 test, 50.277 bàn tay của người không có trong train)

| Mô hình | Accuracy | Macro-F1 | Recall none / open / fist / pinch |
|---|---|---|---|
| **MLP (DL)** | **98,46%** | **0,985** | 0,973 / 0,997 / 0,993 / 0,999 |
| Luật ngưỡng thủ công (không DL) | 49,13% | 0,532 | **0,000** / 1,000 / 0,997 / 0,989 |
| MLP, ảnh kéo giãn 1,78× (camera ngang) | 98,64% | 0,986 | 0,976 / 0,997 / 0,994 / 0,999 |

Luật ngưỡng (khoảng cách ngón cái–ngón trỏ, độ co của các ngón) bắt chụm và nắm tốt nhưng **không phân biệt được "tay không thao tác"**: mọi bàn tay đều bị hiểu thành một lệnh. MLP giữ recall `none` 97% nên người chơi có thể để tay trong khung hình mà chibi không tự chạy. Confusion matrix nằm ở `runs/<thời điểm>/confusion.png` và `confusion_rule.png`. Train mất khoảng 12 giây trên RTX 5060.

## Chạy lại

Môi trường Python 3.11 nằm ở `DL\GestureRecognition\.venv` (cài theo `requirements.txt`):

```powershell
cd DL\GestureRecognition
uv venv --python 3.11 .venv
uv pip install --python .venv\Scripts\python.exe torch --index-url https://download.pytorch.org/whl/cu128
uv pip install --python .venv\Scripts\python.exe -r requirements.txt
mkdir data\hagrid
curl -L -o data\hagrid\annotations.zip https://rndml-team-cv.obs.ru-moscow-1.hc.sbercloud.ru/datasets/hagrid_v2/annotations_with_landmarks/annotations.zip
.venv\Scripts\python.exe prepare_data.py      # ~1 phút -> data/processed/*.npz
.venv\Scripts\python.exe train.py             # -> runs/<thời điểm>/, models/gesture_mlp.pt
.venv\Scripts\python.exe export_onnx.py --unity   # -> Assets/_Project/AR/Models/gesture_mlp.onnx
```

`export_onnx.py` còn ghi `gesture_parity.json`, gồm 12 bàn tay thật với điểm khớp, đặc trưng và xác suất mong đợi. Test Unity `ArGestureTests` dùng file này để kiểm tra code C# chuẩn hoá và chạy ONNX **giống hệt Python** (sai số < 0,001).

## File

| File | Nội dung |
|---|---|
| `common.py` | Danh sách lớp, ánh xạ nhãn HaGRID, `canonicalize()` (bản C#: `GestureFeatures.cs`), luật ngưỡng baseline |
| `prepare_data.py` | Đọc `annotations.zip` → `data/processed/{train,val,test}.npz` |
| `train.py` | MLP + tăng cường dữ liệu + đánh giá (MLP, luật ngưỡng, ảnh kéo giãn) |
| `export_onnx.py` | ONNX (đã gồm softmax) + vector đối chiếu cho Unity |
| `models/` | `gesture_mlp.pt`, `gesture_mlp.onnx`, `gesture_mlp_metrics.json`, `gesture_parity.json` |
| `camera_bridge.py` | Webcam PC cho màn vẽ ký hiệu trên tường: chỉ chụp ảnh và chép vào shared memory `NSJ_HandFrames`; BlazeHand và MLP chạy trong Unity (`WebcamHandTracker.cs`). Unity tự bật khi mở màn vẽ và tắt khi đóng (`CameraBridgeLauncher.cs`) |

Model phát hiện bàn tay và 21 điểm khớp là **BlazeHand** của Google MediaPipe, bản chuyển sang ONNX của Unity: https://huggingface.co/unity/inference-engine-blaze-hand (Apache-2.0).

## Hướng mở rộng

- **Fine-tune theo góc camera thật:** thu khoảng 200 mẫu mỗi lớp bằng chính điện thoại đặt trên giá, gộp với HaGRID rồi train lại và so sánh.
- **Mô hình thời gian:** dùng chuỗi vài khung hình (1D-CNN/GRU) để nhận diện cử chỉ động như vẫy tay.
