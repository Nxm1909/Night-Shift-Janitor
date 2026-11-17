# Blink Detection (Deep Learning)

Model Deep Learning phân loại **mắt mở hoặc nhắm** từ webcam, dùng để điều khiển cơ chế Snatcher (Weeping Angel): **người chơi chớp hoặc nhắm mắt thật thì Snatcher di chuyển**. Thống kê mắt (số lần chớp mỗi phút, PERCLOS, …) được đẩy lên **Adafruit IO+**.

```
Webcam → MediaPipe Face Landmarker (định vị mắt + góc đầu) → cắt 2 ảnh mắt (96×96 ảnh xám)
       → EfficientNet-B0 rút gọn (effnet_s5, 0,91M tham số, chưng cất từ EfficientNet-B0; ONNX) → P(nhắm) từng mắt → lấy giá trị nhỏ hơn (cả hai mắt phải cùng nhắm)
       → bộ lọc thời gian (làm mượt, hysteresis, tự học mức "mắt mở" của từng người, bỏ qua khung hình khi góc đầu lệch,
         cổng nụ cười: khi MediaPipe mouthSmile cao thì phải P(nhắm) ≥ 0,85 mới tính nhắm, vì cười tươi làm mắt nheo)
       → UDP 127.0.0.1:5065 → Unity PlayerBlinkInput → WeepingAngelController (Snatcher)
                                                     → AdafruitLightBridge → Adafruit IO+ (blink-rate, perclos, …)
```

## Dữ liệu (chỉ dùng dataset công khai)

| Dataset | Ảnh | Đặc điểm | Split |
|---|---|---|---|
| **MRL Eye Dataset** (VSB Ostrava) | 84.898 | Ảnh hồng ngoại, 37 người, có nhãn kính / phản sáng / ánh sáng | Theo người: train 27 · val 5 · test 5 |
| **CEW – Closed Eyes in the Wild** (NUAA) | 4.846 | Ảnh màu ngoài đời, nhiều người, nhiều góc, chất lượng khác nhau | Theo khuôn mặt: 70 / 15 / 15 |
| **RT-BENE** (ETH / Imperial, ICCV-W 2019) | 114.137 cặp mắt (chuỗi video) | Webcam RGB 60×36 trước màn hình, có nhãn chớp theo từng khung hình | Theo người: test = fold 3 chính thức (s000, s011, s015, s016) · val s003, s004 · train 10 người còn lại (bỏ s006) |

Dữ liệu được tải vào `data/raw/mrlEyes_2018_01/`, `data/raw/cew/` và `data/raw/rtbene/`. Lệnh `prepare_data.py` gộp ba dataset thành `data/processed/` với ảnh 96×96 (ảnh RT-BENE được đệm thành hình vuông rồi phóng lên 96; để train classifier lấy mọi khung chớp và 1/3 khung mở, khung hai người gán nhãn khác nhau bị bỏ). Toàn bộ chuỗi RT-BENE còn được lưu ở `data/processed/rtbene_seq.npz` để train và đánh giá mô hình thời gian. Mắt trái và mắt phải của cùng một người hoặc cùng một khuôn mặt luôn nằm chung một split.

**Tăng cường dữ liệu mạnh** (`--aug strong`, chạy trên GPU) để mô phỏng các điều kiện khó:
- Góc đầu: xoay ±20° và nghiêng (shear).
- Mắt hẹp, mắt một mí: ép dẹt ảnh theo chiều dọc.
- Phòng tối chỉ có ánh màn hình: giảm sáng, tăng gamma và nhiễu.
- Lóa: thêm đốm sáng Gaussian.
- Kính: vẽ gọng kính giả, tròng kính ngả màu, vệt phản chiếu màn hình.
- Webcam rẻ tiền: giảm độ phân giải, làm mờ.
- Che khuất: tóc, tay.

`--aug strong2` thêm: lệch khung cắt mắt (±15%), nhòe chuyển động, ánh sáng một bên kèm vệt bóng, nhiễu cảm biến phụ thuộc độ sáng.

## Model

| Model | Tham số | Ảnh vào | Ghi chú |
|---|---|---|---|
| `cnn` BlinkCNN | 0,58M | 64 | CNN tự thiết kế, train từ đầu (baseline) |
| `effnet` **EfficientNet-B0** | 4,0M | 96 | Lấy trọng số ImageNet rồi train trên MRL + CEW |
| `effnet_ft` | 4,0M | 96 | **Fine-tune giai đoạn 2** từ `effnet`, ưu tiên ảnh màu ngoài đời (CEW) với learning rate thấp |
| `mobilenetv3` | 2,97M | 96 | MobileNetV3-Large lấy trọng số ImageNet, dùng để so sánh |
| `effnet_s5` **(đang dùng trong game)** | 0,91M | 96 | EfficientNet-B0 cắt sau stage 5 + Conv1×1(112→512)+BN+SiLU, khởi tạo từ teacher `rt_aug2_s42` và chưng cất (KD, T=2, α=0,6) |

Model tốt nhất được chọn theo **F1 trung bình của MRL, CEW và RT-BENE trên tập val** (trung bình 3 seed), để model không thể "thắng" nhờ chỉ giỏi một loại camera.

### Kết quả (test, người chưa thấy, trung bình 3 seed — chi tiết `runs/seeds.md`)

| Cấu hình | MRL F1 | CEW F1 | RT-BENE F1 | Mean F1 | Robust A | Held-out B | very_dark | ONNX CPU (2 mắt) |
|---|---|---|---|---|---|---|---|---|
| Cũ: EfficientNet-B0, MRL+CEW | 0,978 | 0,975 | 0,787 | 0,913 | 0,855 | 0,849 | 0,652 | 2,9 ms |
| EfficientNet-B0 + RT-BENE + `strong2` | 0,972 | 0,969 | 0,894 | 0,945 | 0,883 | 0,877 | 0,604 | 2,4 ms |
| **effnet_s5 + KD (game)** | 0,976 | 0,968 | 0,896 | 0,947 | 0,889 | 0,884 | 0,633 | **1,5 ms** |

- Thêm RT-BENE: RT-BENE F1 +0,11 (khoảng tin cậy 95% bootstrap theo người không chứa 0), MRL/CEW giảm nhẹ 0,2–1%.
- Model rút gọn nhỏ hơn 4,4 lần, nhanh hơn ~2 lần, không kém model lớn. KD so với không KD: chênh lệch nằm trong nhiễu.
- Kết quả âm (đã thử, không dùng): CLAHE (giảm mạnh very_dark), INT8 tĩnh (không nhanh hơn, CEW F1 0,97→0,85).
- `very_dark` (phòng rất tối) vẫn là điểm yếu nhất.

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

```powershell
.venv\Scripts\python prepare_data.py                                  # MRL + CEW + RT-BENE → data/processed
bash experiments/exp_phaseA.sh; bash experiments/exp_phaseBC.sh; bash experiments/exp_phaseD.sh   # toàn bộ thí nghiệm (seed 42/1/2, KD)
.venv\Scripts\python evaluate.py --run rt_aug2_s42 --run s5_kd_T2_a06_s42 --out comparison_x.md
.venv\Scripts\python aggregate.py --group base=effnet,base_old_s1,base_old_s2 --group s5_kd=s5_kd_T2_a06_s42,s5_kd_T2_a06_s1,s5_kd_T2_a06_s2 --baseline base
.venv\Scripts\python train_temporal.py --encoder s5_kd_T2_a06_s42 --name temporal_s5_kd   # bộ lọc thời gian / Conv1D / GRU trên RT-BENE
.venv\Scripts\python quantize_onnx.py --onnx runs/s5_kd_T2_a06_s42/model.onnx         # thử INT8
.venv\Scripts\python export_onnx.py --run s5_kd_T2_a06_s42                              # → models/blink_cnn.onnx (game)
```
Train thêm: `--aug strong2`, `--no-rtbene-train`, `--no-rtbene-val`, `--rt-frac`, `--rt-closed-repeat`, `--init-backbone RUN`, `--teacher RUN --kd-T --kd-alpha`, `--clahe-p`.

### Đánh giá (`evaluate.py`)
- **MRL test** (5 người model chưa từng thấy): kết quả tổng và tách theo ánh sáng, kính, phản sáng.
- **CEW test** (ảnh màu ngoài đời, khuôn mặt chưa từng thấy).
- **RT-BENE test** (webcam, 4 người chưa từng thấy).
- **Bộ kiểm tra độ bền:** áp đúng một kiểu làm hỏng ảnh lên toàn bộ tập test, cho mọi model như nhau:
  `dark`, `very_dark`, `glare`, `glasses`, `narrow_eye`, `head_angle`, `low_res`, `blur`, `noise` (bộ A, giống kiểu augmentation khi train).
- **Bộ held-out B** (không có trong augmentation): `jpeg_q10`, `pixelate`, `dead_pixels`, `low_contrast`, `overexposed`.
- `aggregate.py`: trung bình ± độ lệch qua các seed, và khoảng tin cậy 95% bootstrap ghép cặp theo người / khuôn mặt test.
- Độ trễ trên CPU cho mỗi khung hình.

## Chạy thời gian thực
- **`live_test.py`:** cửa sổ debug gồm 2 ảnh mắt, P(nhắm) của model DL, EAR và MediaPipe, góc đầu, mức "mắt mở" đã học. Phím: **C** hiệu chỉnh, **[ / ]** chỉnh vùng cắt mắt, **S** lưu ảnh mắt, **R** reset, **Q** thoát. **L** bật/tắt ghi log số từng khung hình vào `runs/live_logs/*.csv` (chỉ số, không lưu ảnh), **M** chuyển mục `normal → smile → blink → free`; khi dừng log sẽ in bảng tóm tắt từng mục.
- **`blink_bridge.py`:** gửi trạng thái mắt sang Unity. **Unity tự chạy file này khi bấm Play** (menu *Tools → Night Shift Janitor → Blink Bridge*).
- **Các cải tiến khi chạy thật:**
  - **Tự học mức mắt mở của từng người**, nên mắt hẹp, mắt một mí hay đeo kính không bị báo nhắm. Không cần hiệu chỉnh tay; phím C chỉ dùng khi muốn chính xác hơn.
  - **Bỏ qua khung hình khi đầu lệch quá xa tư thế quen thuộc** (liếc đi chỗ khác, cúi nhìn bàn phím). Tính theo độ lệch so với tư thế của chính người chơi, nên webcam đặt lệch vẫn dùng được.
  - `--tta`: dự đoán thêm trên ảnh mắt lật ngang rồi lấy trung bình (chậm hơn).
  - Làm mượt EMA theo **thời gian thật** (τ = 36 ms) nên hành vi không đổi khi FPS webcam thay đổi.
  - `blink_bridge.py --profile 10`: in thời gian từng bước (camera, MediaPipe, cắt mắt, model, bộ lọc; p50/p95) và % khung có mặt, mỗi 10 giây.
  - Đổi lại model cũ: `blink_bridge.py --model runs/effnet_ft/model.onnx` (hoặc `git checkout models/blink_cnn.onnx models/blink_cnn.json`).

## Adafruit IO+
Trong ca làm, `AdafruitLightBridge` gửi lên group `iot-cloud-night-shift-janitor`. Chỉ gửi số liệu, **không gửi hình ảnh**.

- `eyes-closed` gửi ngay khi mắt nhắm hoặc mở (thường dưới 1 giây tới dashboard). Mỗi lần nhắm tốn 2 điểm dữ liệu. Cái chớp thường gửi tối đa 15 lần mỗi phút; quá mức đó thì bỏ qua (vẫn được đếm trong `blink-count`). Lần nhắm lâu (từ 0,4 giây, lúc Snatcher di chuyển) không bị giới hạn này và luôn được gửi.
- Các số liệu còn lại chỉ gửi khi giá trị thay đổi, mỗi feed cách nhau ít nhất 4 giây, gửi lần lượt feed nào chờ lâu nhất trước.
- Cả bridge dùng 90% giới hạn tài khoản (IO+ 60 điểm/phút → 54), luôn chừa 10 điểm/phút cho công tắc đèn, tiến độ và quái. Tài khoản miễn phí: đặt `Account Data Points Per Minute` = 30. Nếu Adafruit báo throttle, bridge tự giảm một nửa cho tới hết lượt chạy.
- Số liệu chớp mắt gửi QoS 0 (không chờ máy chủ xác nhận) để giá trị sau không phải xếp hàng chờ giá trị trước.

| Feed | Nội dung |
|---|---|
| `eyes-closed` | `1` khi model thấy mắt nhắm, `0` khi mở (chỉ webcam, không tính phím B) |
| `blink-rate` | Số lần chớp mỗi phút (60 giây gần nhất) |
| `perclos` | % thời gian nhắm mắt trong 60 giây gần nhất (chỉ số mệt mỏi và căng thẳng) |
| `blink-count` | Tổng số lần chớp trong ca |
| `long-closures` | Số lần nhắm mắt lâu (hơn 0,4 giây) trong ca |
| `blink-cam-status` | `OK` / `NO FACE` / `STARTING` / `OFF`, gửi khi thay đổi |

Tạo 6 feed này trên io.adafruit.com (feed mới: `eyes-closed`), rồi thêm Line Chart, Gauge hoặc Text vào dashboard.
