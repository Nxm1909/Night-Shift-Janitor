# Blink Detection (Deep Learning)

Model Deep Learning phân loại **mắt mở hoặc nhắm** từ webcam, dùng để điều khiển cơ chế Snatcher (Weeping Angel): **người chơi chớp hoặc nhắm mắt thật thì Snatcher di chuyển**. Thống kê mắt (số lần chớp mỗi phút, PERCLOS, …) được đẩy lên **Adafruit IO+**.

```
Webcam → MediaPipe Face Landmarker (định vị mắt + góc đầu) → cắt 2 ảnh mắt (96×96 ảnh xám)
       → EfficientNet-B0 fine-tune (ONNX) → P(nhắm)
       → bộ lọc thời gian (làm mượt, hysteresis, tự học mức "mắt mở" của từng người, bỏ qua khung hình khi góc đầu lệch)
       → UDP 127.0.0.1:5065 → Unity PlayerBlinkInput → WeepingAngelController (Snatcher)
                                                     → AdafruitLightBridge → Adafruit IO+ (blink-rate, perclos, …)
```

## Dữ liệu (chỉ dùng dataset công khai)

| Dataset | Ảnh | Đặc điểm | Split |
|---|---|---|---|
| **MRL Eye Dataset** (VSB Ostrava) | 84.898 | Ảnh hồng ngoại, 37 người, có nhãn kính / phản sáng / ánh sáng | Theo người: train 27 · val 5 · test 5 |
| **CEW – Closed Eyes in the Wild** (NUAA) | 4.846 | Ảnh màu ngoài đời, nhiều người, nhiều góc, chất lượng khác nhau | Theo khuôn mặt: 70 / 15 / 15 |

Dữ liệu được tải vào `data/raw/mrlEyes_2018_01/` và `data/raw/cew/`. Lệnh `prepare_data.py` gộp hai dataset thành `data/processed/` với ảnh 96×96. Mắt trái và mắt phải của cùng một người hoặc cùng một khuôn mặt luôn nằm chung một split.

**Tăng cường dữ liệu mạnh** (`--aug strong`, chạy trên GPU) để mô phỏng các điều kiện khó:
- Góc đầu: xoay ±20° và nghiêng (shear).
- Mắt hẹp, mắt một mí: ép dẹt ảnh theo chiều dọc.
- Phòng tối chỉ có ánh màn hình: giảm sáng, tăng gamma và nhiễu.
- Lóa: thêm đốm sáng Gaussian.
- Kính: vẽ gọng kính giả, tròng kính ngả màu, vệt phản chiếu màn hình.
- Webcam rẻ tiền: giảm độ phân giải, làm mờ.
- Che khuất: tóc, tay.

## Model

| Model | Tham số | Ảnh vào | Ghi chú |
|---|---|---|---|
| `cnn` BlinkCNN | 0,58M | 64 | CNN tự thiết kế, train từ đầu (baseline) |
| `effnet` **EfficientNet-B0** | 4,0M | 96 | Lấy trọng số ImageNet rồi train trên MRL + CEW |
| `effnet_ft` | 4,0M | 96 | **Fine-tune giai đoạn 2** từ `effnet`, ưu tiên ảnh màu ngoài đời (CEW) với learning rate thấp |
| `mobilenetv3` | 4,2M | 96 | MobileNetV3-Large lấy trọng số ImageNet, dùng để so sánh |

Model tốt nhất được chọn theo **F1 trung bình của MRL và CEW trên tập val**, để model không thể "thắng" nhờ chỉ giỏi một loại camera.

## Chạy trong VS Code

Chọn interpreter `DL\BlinkDetection\.venv\Scripts\python.exe`, rồi trong terminal:
```powershell
cd DL\BlinkDetection
.venv\Scripts\python prepare_data.py                                  # MRL + CEW → data/processed
.venv\Scripts\python train.py --model effnet --name effnet            # giai đoạn 1: ImageNet → MRL + CEW
.venv\Scripts\python train.py --model effnet --name effnet_ft --init effnet --epochs 8 --lr 1e-4 --cew-repeat 10 --mrl-frac 0.4 --patience 4
.venv\Scripts\python train.py --model cnn --name cnn_v2 --epochs 20  # baseline, cùng dữ liệu
.venv\Scripts\python evaluate.py --run cnn --run cnn_v2 --run effnet --run effnet_ft   # bảng so sánh → runs/comparison.md
.venv\Scripts\python export_onnx.py --run effnet_ft                   # → models/blink_cnn.onnx (game dùng file này)
```
**Xem biểu đồ trực tiếp:** mở thêm một terminal, chạy `.venv\Scripts\tensorboard --logdir runs`, rồi bấm `Ctrl+Shift+P` → **Simple Browser: Show** → nhập `http://localhost:6006`.

### Đánh giá (`evaluate.py`)
- **MRL test** (5 người model chưa từng thấy): kết quả tổng và tách theo ánh sáng, kính, phản sáng.
- **CEW test** (ảnh màu ngoài đời, khuôn mặt chưa từng thấy).
- **Bộ kiểm tra độ bền:** áp đúng một kiểu làm hỏng ảnh lên toàn bộ tập test, cho mọi model như nhau:
  `dark`, `very_dark`, `glare`, `glasses`, `narrow_eye`, `head_angle`, `low_res`, `blur`, `noise`.
- Độ trễ trên CPU cho mỗi khung hình.

## Chạy thời gian thực
- **`live_test.py`:** cửa sổ debug gồm 2 ảnh mắt, P(nhắm) của model DL, EAR và MediaPipe, góc đầu, mức "mắt mở" đã học. Phím: **C** hiệu chỉnh, **[ / ]** chỉnh vùng cắt mắt, **S** lưu ảnh mắt, **R** reset, **Q** thoát.
- **`blink_bridge.py`:** gửi trạng thái mắt sang Unity. **Unity tự chạy file này khi bấm Play** (menu *Tools → Night Shift Janitor → Blink Bridge*).
- **Các cải tiến khi chạy thật:**
  - **Tự học mức mắt mở của từng người**, nên mắt hẹp, mắt một mí hay đeo kính không bị báo nhắm. Không cần hiệu chỉnh tay; phím C chỉ dùng khi muốn chính xác hơn.
  - **Bỏ qua khung hình khi đầu lệch quá xa tư thế quen thuộc** (liếc đi chỗ khác, cúi nhìn bàn phím). Tính theo độ lệch so với tư thế của chính người chơi, nên webcam đặt lệch vẫn dùng được.
  - `--tta`: dự đoán thêm trên ảnh mắt lật ngang rồi lấy trung bình (chậm hơn).

## Adafruit IO+
Trong ca làm, `AdafruitLightBridge` gửi lên group `iot-cloud-night-shift-janitor` mỗi 20 giây. Chỉ gửi số liệu, **không gửi hình ảnh**.

| Feed | Nội dung |
|---|---|
| `blink-rate` | Số lần chớp mỗi phút (60 giây gần nhất) |
| `perclos` | % thời gian nhắm mắt trong 60 giây gần nhất (chỉ số mệt mỏi và căng thẳng) |
| `blink-count` | Tổng số lần chớp trong ca |
| `long-closures` | Số lần nhắm mắt lâu (hơn 0,4 giây) trong ca |
| `blink-cam-status` | `OK` / `NO FACE` / `STARTING` / `OFF`, gửi khi thay đổi |

Tạo 5 feed này trên io.adafruit.com, rồi thêm Line Chart, Gauge hoặc Text vào dashboard.
