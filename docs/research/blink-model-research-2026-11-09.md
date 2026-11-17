# Nghiên cứu cải tiến nhận diện mắt và chớp mắt cho Night-Shift-Janitor

Ngày đối chiếu: **09/11/2026**. Bản điều chỉnh theo yêu cầu: danh mục dữ liệu chỉ giữ nguồn tải trực tiếp, không cần gửi yêu cầu hoặc chờ duyệt. Phạm vi: code tại `DL/BlinkDetection`, dữ liệu đã xử lý, các kết quả lưu trong project, tài liệu gốc, repository tác giả và trang phát hành dataset. Đây là báo cáo nghiên cứu và thiết kế thí nghiệm; **chưa huấn luyện model mới, chưa thay model game**. Các con số của model hiện tại là kết quả đã lưu, trừ phần kiểm toán dữ liệu và đếm tham số được thực hiện trong lần nghiên cứu này.

## 1. Quyết định đề xuất

Ưu tiên cải tiến theo thứ tự:

1. **Đo đúng trên video webcam và dữ liệu RGB ngoài domain**, với nhãn trạng thái mắt riêng biệt với nhãn sự kiện chớp.
2. **Bổ sung dữ liệu RGB có nhãn và hard negatives**, lấy RT-BENE làm thử nghiệm tích hợp đầu tiên; bổ sung Raspberry Pi 5 và dùng MPEblink 2.0 để thử nghiệm sự kiện thời gian. Giữ ít nhất một video set độc lập chỉ để test.
3. **Sửa mô phỏng phòng tối và sai số crop**, thử CLAHE có đối chứng train/inference, học thêm khả năng từ chối ảnh không đọc được.
4. **Giữ EfficientNet-B0 làm teacher; thử bản cắt đến stage 5**, sau đó distillation. Đây là ứng viên giảm kích thước có thể kiểm soát tốt nhất từ code sẵn có.
5. **Thêm causal temporal head nhỏ**, so với EMA được tune công bằng. Đánh giá độ trễ bắt đầu báo nhắm và thời gian quái vật được phép di chuyển, không chỉ đếm chớp.
6. **Thử block hoặc backbone mới sau khi cố định dữ liệu/protocol**: fusion feature 12×12–6×6, Coordinate Attention, MobileNetV4-Conv-Small, RepViT, MobileOne.

Không có cơ sở để hứa trước tăng bao nhiêu F1. Khả năng hữu ích của các hướng trên là suy luận từ điểm yếu trong code và tài liệu tham khảo, cần được kiểm chứng bằng ablation.

## 2. Những gì đã kiểm tra trực tiếp trong project

### 2.1. Dữ liệu và kết quả thực tế

| Dataset | Train | Validation | Test | Đơn vị nhóm dùng trong code |
|---|---:|---:|---:|---|
| MRL | 65.209 | 12.120 | 7.569 | 27 / 5 / 5 subject |
| CEW | 3.394 | 726 | 726 | 1.697 / 363 / 363 ảnh khuôn mặt nguồn |

Tổng cộng **89.744 ảnh**. Đã hash SHA-256 pixel của từng ảnh grayscale 96×96 trong `images.npy`: **0 nhóm ảnh giống hệt pixel xuất hiện ở nhiều split**. Đã kiểm tra `subject/group`: **0 nhóm giao nhau**. Đây không phải kiểm tra near-duplicate hoặc xác minh danh tính con người.

`prepare_data.py::parse_cew()` tạo group từ tên ảnh, bỏ hậu tố L/R. Vì vậy code đảm bảo hai mắt của cùng ảnh khuôn mặt nằm cùng split; **chưa chứng minh cùng một người ở hai ảnh khác nhau không nằm khác split**. Câu mô tả chính xác hiện tại: MRL subject-disjoint, CEW source-face-disjoint. Muốn tuyên bố identity-disjoint cho CEW cần metadata danh tính hoặc kiểm tra/clustering trên ảnh mặt gốc và xác nhận thủ công.

`runs/effnet_ft/metrics.json` xác nhận:

- 4.008.253 tham số, MRL F1 = 0,978685, CEW F1 = 0,975000.
- Robustness mean = 0,943879; `very_dark` = 0,812550.
- `models/blink_cnn.json`: ONNX CPU batch hai mắt = **2,92 ms**. Số PyTorch trong `metrics.json` = **13,86 ms**. Hai số này là hai runtime khác nhau.
- `train_summary.json`: stage 2 chọn **epoch 1**, chạy tổng 5 epoch. Fine-tune dài thêm không mặc nhiên tốt hơn.
- MobileNetV3 trong kết quả thực tế có **2.972.625 tham số**. README và docstring vẫn ghi khoảng 4,2M.

### 2.2. Phân bố tham số: có cơ hội cắt model cụ thể

Đếm bằng chính `build_model('effnet', pretrained=False)` và chạy tensor 96×96 qua từng stage:

| `features[i]` | Output C×H×W | Tham số |
|---|---|---:|
| 0 | 32×48×48 | 352 |
| 1 | 16×48×48 | 1.448 |
| 2 | 24×24×24 | 16.714 |
| 3 | 40×12×12 | 46.640 |
| 4 | 80×6×6 | 242.930 |
| 5 | 112×6×6 | 543.148 |
| 6 | 192×3×3 | 2.026.348 |
| 7 | 320×3×3 | 717.232 |
| 8 | 1.280×3×3 | 412.160 |

Stage 6+7 chiếm khoảng **68,45%** tổng tham số. Nếu tính tất cả stage output 3×3, gồm cả stage 8, tỷ lệ là **78,73%**. Kích thước feature map nhỏ không chứng minh stage đó thừa: chúng vẫn có thể học feature phân biệt quan trọng.

Ứng viên triển khai: giữ `features[0:6]`, tức đến hết stage 5, thêm GAP + Linear(112→1): **851.345 tham số**, giảm khoảng **78,76%** so với model hiện tại. Đây là số đếm kiến trúc, chưa phải kết quả train hoặc dự báo tăng tốc. Ưu điểm là có thể khởi tạo phần giữ lại từ checkpoint hiện tại.

### 2.3. Khoảng trống kỹ thuật có tác động trực tiếp

| Vị trí | Quan sát | Hệ quả / việc nên làm |
|---|---|---|
| `data.py` và `evaluate.py` | Train và robustness dùng chung `photometric`, `glasses`, `affine`, `blur`, `low_res` | Kết quả corruption có ích cho regression nhưng chưa đại diện lỗi ngoài đời; cần corruption khác cách tạo và video thật |
| `prepare_data.py::load_image()` | MRL/CEW resize ảnh mắt có sẵn; runtime crop bằng MediaPipe | Cần đo sai lệch ROI, scale và interpolation, không chỉ domain ánh sáng |
| `pipeline.py::step()` | `mean(eye_p)` trước filter | Không thể hiện rõ quy tắc hai mắt; một mắt bị che có thể kéo sai quyết định |
| `blink_filter.py` | EMA alpha và tốc độ baseline tính theo frame | Khi FPS thay đổi, hằng số thời gian thực thay đổi; thử alpha phụ thuộc delta-time |
| `pipeline.py` | Pose lệch bị gate nhưng sau 4 giây tái lấy mốc | Cần kiểm thử cúi lâu, quay lại, camera lệch; chất lượng ảnh không được suy ra chỉ từ pose tương đối |
| `blink_filter.py` | Frame không reliable không bắt đầu closure, closure đang có chỉ kết thúc khi p thấp | Trạng thái có thể giữ trong thời gian chất lượng kém; cần timeout và trạng thái UNKNOWN có định nghĩa |
| `live_test.py`, phím S | Chỉ lưu crop ở thời điểm bấm; filename chỉ chính xác đến giây | Khó bắt blink tự nhiên, có thể trùng tên; cần ghi chuỗi có timestamp/session thay vì chỉ snapshot |
| `evaluate.py::latency()` | Đo PyTorch với 4 thread; docstring ghi single thread | Sửa mô tả và benchmark cùng backend/thread trước khi so kiến trúc |
| `export_onnx.py` | ORT benchmark không đặt số thread giống `pipeline.py` | Số export và số chạy game chưa cùng điều kiện |
| `train.py::predict()` và `pipeline.py` | TTA offline lấy trung bình logit; live lấy trung bình probability | Hiện TTA tắt; nếu bật cần thống nhất và tune lại threshold |
| `runs/calibration.json` | Không có `model_run` | Bị pipeline bỏ threshold theo đúng cơ chế chống dùng calibration khác model; không phải calibration mới của EfficientNet |
| `PlayerBlinkInput.cs` | Thống kê dùng face-visible, chưa dùng `pose_ok` để xác định thời gian hợp lệ | Cần thống nhất valid-time cho PERCLOS và blink-rate |

Stem 1 kênh cộng trọng số RGB là cách tận dụng pretrained hợp lý. Tính tương đương chính xác của phép cộng chỉ áp dụng khi ba kênh đầu vào conv có cùng giá trị; normalization ImageNet từng kênh của pipeline RGB gốc và normalization grayscale hiện tại không hoàn toàn giống nhau.

## 3. Nghiên cứu mới đáng chú ý đến ngày 09/11/2026

| Công trình | Trạng thái đã xác minh | Ý tưởng có thể áp dụng | Giới hạn đối với game |
|---|---|---|---|
| **Eye-TRANS**, Applied Soft Computing, online 15/10/2026 | In Press / Journal Pre-proof; CNN + transformer local attention/sliding window; repository được chỉ dẫn hiện chỉ có README | Phân biệt nhắm hoàn toàn/không hoàn toàn, khai thác diễn biến gần nhau | Chưa có implementation/checkpoint trong repo đã mở; chưa xác minh causal hoặc latency CPU phù hợp. [Bài báo](https://www.sciencedirect.com/science/article/pii/S1568494626020934), [repository](https://github.com/gdelacruzfdez/eye-trans) |
| **DeFB**, AAAI 2026 | Có code tác giả và pipeline train/eval | Tách feature phục vụ định vị mặt và feature mắt; học vùng mắt ở độ phân giải phù hợp | Bài toán nhiều người, metric Blink-AP và detector toàn mặt; không so trực tiếp với CEW F1. Chỉ mượn ý tưởng feature mắt, chưa nên thay MediaPipe bằng toàn bộ hệ thống. [Code](https://github.com/jinfanggan/DeFB) |
| **MPEblink 2.0 + InstBlink++**, thông báo tác giả tháng 04/2026 | Có dataset mới được repo tác giả liên kết, nâng annotation và cảnh video dài/đông người | Dữ liệu ngoài đời khó và nhãn thời gian để kiểm tra tổng quát hóa | Môi trường phim khác webcam; nhãn blink event không tự động là nhãn fully-closed. [Repo tác giả](https://github.com/wenzhengzeng/MPEblink) |
| **BlinkNet-Q**, TVST 01/09/2026 | Công bố riêng development cohort và independent testing cohort | Đo blink-rate bằng MAE/độ đồng thuận, kiểm tra incomplete blink riêng | Điều kiện ghi chuẩn hóa; không lấy hiệu năng nghiên cứu này làm kỳ vọng webcam phòng tối. [Bài nghiên cứu](https://pubmed.ncbi.nlm.nih.gov/42684105/) |
| **BlinkLinMulT**, paper 2023, repository đang được cập nhật | Có inference ONNX, model per-frame và sequence, tài liệu data/evaluation | Baseline bên ngoài và tham khảo cách phân biệt score mắt với event | Main branch khác bản paper; phải pin commit, kiểm tra train corpus, input RGB 64 px và chồng lặp dữ liệu trước khi dùng checkpoint. [Repo](https://github.com/fodorad/BlinkLinMulT) |
| **DE-ViViT**, WACV 2024 | Paper gốc xác nhận tubelet + residual embedding | Thử feature biến thiên `f_t − f_(t−1)` trong head nhỏ | Transformer clip không mặc nhiên chạy online causal; dùng ý tưởng, không mặc định bê nguyên model. [Paper](https://openaccess.thecvf.com/content/WACV2024/html/Hong_Robust_Eye_Blink_Detection_Using_Dual_Embedding_Video_Vision_Transformer_WACV_2024_paper.html) |

Các nguồn mới hơn không đồng nghĩa phù hợp hơn. Với game một người và CPU, tận dụng dữ liệu video, crop chuẩn và head thời gian nhỏ có tỷ lệ lợi ích/chi phí hợp lý hơn dựng lại detector nhiều người.

## 4. Dữ liệu tải trực tiếp, không cần xin quyền truy cập

Danh sách này chỉ giữ nguồn có file tải công khai. Đã đối chiếu trang file/README; chưa tải toàn bộ archive. Quyền tải và quyền dùng thương mại là hai vấn đề khác nhau: RT-BENE/MPEblink 1.0 có giới hạn phi thương mại, vẫn phù hợp nghiên cứu theo điều kiện công bố.

### 4.1. Các nguồn giữ lại

| Dataset | Dữ liệu và nhãn | Tải / license | Cách dùng trong project |
|---|---|---|---|
| **RT-BENE** | 243.714 ảnh mắt: 218.548 open, 10.444 closed, 14.722 uncertain; visible-light, có nhóm subject và fold | [Zenodo: ảnh + CSV, ~937 MB](https://zenodo.org/records/3685316). Chính trang dataset ghi **CC BY-NC-SA 4.0**, không dùng thương mại. [Thống kê gốc](https://open.qcr.ai/dataset/rt_bene_dataset/) | Ưu tiên đầu tiên cho classifier RGB. CSV: 0=open, 1=blink/closed, 0,5=bất đồng annotator. Mask uncertain khỏi BCE; không dùng 0,5 như nhãn soft khi chưa kiểm duyệt. Đây là phần “noglasses”, không thay dữ liệu kính thật |
| **Raspberry Pi 5 Annotated Drowsiness** | Video 640×480, 30 FPS; 1.193 mẫu open + 207 closed tĩnh; annotation video 30.922 open / 4.662 closed | [Mendeley: Download All, CC BY 4.0](https://data.mendeley.com/datasets/chvz7vh2dc/1) | Thêm ảnh mặt/video camera phổ thông, crop bằng pipeline hiện tại. Chỉ lấy nhãn mắt, không lấy yawning. [Bài mô tả](https://www.sciencedirect.com/science/article/pii/S2352340925009321) xác nhận 0 lux dùng IR; tách modality/lighting khi train và test, kiểm tra subject ID trước khi chia |
| **MPEblink 2.0** | Video RGB untrimmed, nhiều người và blink-event annotation; bản mở rộng năm 2026 | [File công khai ~26,8 GB](https://huggingface.co/datasets/Tao-HUST/MPEblink2.0/blob/main/mpeblink2.0.zip). Dataset card ghi **Apache-2.0**; [repo tác giả](https://github.com/wenzhengzeng/MPEblink) liên kết tới nguồn này | Ưu tiên external event benchmark trước; sau đó có thể train event head trên training split. Nhãn blink interval không đồng nghĩa fully-closed từng frame. Metadata license chưa thay việc kiểm tra điều kiện tài sản video phim khi phát hành thương mại |
| **PopEYE v2** | 14.976 ảnh NIR / 22 người; 1.790 closed, còn lại correct/up/down/left/right | [Zenodo: ảnh ZIP ~3 GB](https://zenodo.org/records/18595048). **README của dataset ghi CC BY 4.0**, đã kiểm tra [file gốc](https://zenodo.org/records/18595048/files/readme.md?download=1) | Dữ liệu bổ trợ gaze-down và phản xạ NIR, ưu tiên thấp hơn RGB. “Correct” là open/centered; kiểm duyệt các lớp hướng trước khi gộp binary. Subject ID không có trong schema labels.csv công bố, không random ảnh để tuyên bố unseen-subject |
| **MPEblink 1.0** | 686 video / 8.748 blink events theo [paper tác giả](https://arxiv.org/abs/2303.16053) | [Zenodo: ZIP 21,6 GB](https://zenodo.org/records/7754768); **non-commercial research only**, tải trực tiếp | Phương án thay thế để so paper 2023. Chọn 1.0 hoặc 2.0 trước; không gộp hai bản rồi chia frame vì nguy cơ overlap nguồn |

### 4.2. Thứ tự sử dụng

1. RT-BENE: mở rộng trực tiếp bài toán ảnh mắt open/closed.
2. Raspberry Pi 5: tăng độ gần camera thực; kiểm kê chất lượng nhãn và phần IR trước.
3. MPEblink 2.0: đánh giá event trên video khó và phát triển temporal head.
4. PopEYE: ablation bổ trợ NIR/gaze; không mặc định gộp toàn bộ vào training.
5. MPEblink 1.0: chỉ dùng khi cần benchmark cũ hoặc thay cho 2.0.

### 4.3. Quy trình nhập dữ liệu

Mỗi sample nên có `dataset`, `version`, `subject_id`, `session_id`, `video_id`, `frame_id`, `timestamp_ms`, `eye_side`, `source_path`, `split`, `state_label`, `state_valid`, `quality_label`, `event_id`, `event_phase`, `sensor/modality`, `license_reference`.

Quy tắc quan trọng:

- **Chia theo người trước khi sinh crop/window/augmentation**. Khi không có danh tính, dùng nhóm nguồn tốt nhất và mô tả giới hạn rõ; chia theo video không bảo đảm người khác nhau.
- Kiểm tra ảnh giống hệt, near-duplicate, frame lân cận và phiên bản dataset trước khi gộp. Cả hai mắt, toàn bộ session cùng người và cửa sổ chồng nhau phải ở cùng split.
- Có ba loại nhãn khác nhau: trạng thái mắt, sự kiện chớp, mức buồn ngủ. Dùng validity mask theo task thay vì phát minh nhãn còn thiếu.
- Ưu tiên tái crop từ **ảnh mặt/video gốc bằng `eye_crop.py`** để thu hẹp lệch preprocessing; nếu chỉ có crop sẵn, giữ cờ nguồn crop và đánh giá riêng.
- Sample theo dataset → subject → state/session; tránh một người có hàng chục nghìn frame áp đảo training.
- Giai đoạn đầu thử một nguồn RGB mỗi lần, sau đó mới phối hợp. Chốt một external set chưa dùng để chỉnh augmentation/hyperparameter.

Đề xuất mixture ban đầu để thử, không phải tỷ lệ đã tối ưu: **50% visible-light ảnh/video có nhãn, 30% MRL, 20% hard cases từ training**. Khi có webcam train hợp lệ, thay một phần RGB công khai bằng dữ liệu đó. Hard cases chỉ lấy từ train, có kiểm tra nhãn; validation/test giữ phân bố tự nhiên. Không tự động ép batch 50/50 khi live có closed frames hiếm hơn nhiều.

## 5. Augmentation và giải pháp phòng tối

### 5.1. Phải tìm đúng tầng đang hỏng

Có ba trường hợp: MediaPipe không tìm được mặt/mắt; landmark có nhưng crop sai; crop đúng nhưng classifier sai. Đo tỷ lệ từng trường hợp và recall blink trên **toàn video**, kể cả lúc mất mặt. Chỉ nâng classifier không chữa được trường hợp thứ nhất.

Đặc biệt, cần lưu kích thước mắt gốc trước resize, độ sáng và độ mờ. Crop 96×96 có thể được nội suy từ mắt chỉ rộng vài chục pixel; CEW crop hiện có khoảng 24×24. Tăng input lên 128 không tự sinh thêm chi tiết.

### 5.2. Các phép bổ sung có mục tiêu

| Nhóm | Thử nghiệm cụ thể | Vì sao phù hợp | Điều kiện kiểm soát |
|---|---|---|---|
| **Crop jitter** | Dịch tâm 2–8% bề rộng mắt, lệch góc nhẹ, thay scale 1,3–1,9 quanh 1,6 | Mô phỏng sai số landmark thật | Đo phân bố sai số trước; không cắt mất mí rồi vẫn giữ nhãn confident |
| **Ánh sáng có cấu trúc** | Gradient sáng một bên, bóng mũi/tóc, patch ánh màn hình, thay đổi độ sáng chậm theo clip | Game tối có ánh màn hình, không phải chỉ giảm toàn ảnh | Sampling cùng profile qua một clip; giữ sample bình thường để tránh hại clean |
| **Noise camera** | Shot/read noise xấp xỉ, banding/black-level, clipping và quantization | Gaussian sau gamma hiện tại chưa phủ hết lỗi sensor | Webcam trả ảnh qua ISP; inverse-gamma chỉ là xấp xỉ, không gọi là RAW chuẩn vật lý. Tham khảo [mô hình noise CVPR 2020](https://openaccess.thecvf.com/content_CVPR_2020/html/Wei_A_Physics-Based_Noise_Formation_Model_for_Extreme_Low-Light_Raw_Denoising_CVPR_2020_paper.html) |
| **Motion blur** | Blur có hướng/tích phân chuyển động, mức nhẹ–vừa | Đầu hoặc mí di chuyển khác Gaussian defocus | Không blur đến mức không còn xác định được mắt rồi ép label |
| **Codec webcam** | JPEG/MJPEG quality, ringing và block artifacts | Camera hiện yêu cầu MJPG qua DirectShow | Áp ở kích thước gần native trước resize, dùng mức đo từ camera |
| **Temporal camera** | Exposure ramp, thay FPS, bỏ/lặp frame, lệch timestamp và gián đoạn ngắn | Tránh temporal model học thời lượng giả do FPS cố định | Giữ thời gian thật, mask khoảng thiếu; không nội suy thành ground truth mới |
| **Occlusion thật** | Thêm crop kính/hair/hand thực ở train; random erase nhẹ | Tách “mắt mở hẹp” khỏi “không quan sát được” | Che hết mí phải là invalid/unknown, không phải closed |
| **Hard negatives** | Cúi chỉ mắt, nheo, cười, ánh kính, dụi mắt, liếc bàn phím, một mắt bị che | Trực tiếp giảm false closure gây quái di chuyển sai | Cần nhãn thật; affine squash không thay thế hết monolid anatomy |

**Train temporal phải dùng augmentation nhất quán theo clip** về geometry/đặc tính camera, với noise biến thiên phù hợp. Nếu mỗi frame bị random crop/brightness độc lập quá mạnh, model có thể học chuyển động giả do augmentation.

Hai kỹ thuật bổ trợ có nguồn rõ: [AugMix](https://github.com/google-research/augmix) để thử robustness/consistency; [MixStyle](https://github.com/KaiyangZhou/mixstyle-release) để perturb feature statistics giữa domain khi train. Với mắt nhỏ, phải giới hạn transform bảo toàn trạng thái; MixStyle không bảo đảm RGB↔NIR tương đương và chỉ nên là ablation riêng, tháo khi inference theo thiết kế của phương pháp.

### 5.3. CLAHE và enhancement: so có đối chứng

Thực hiện thiết kế 2×2: train raw/test raw; train raw/test CLAHE; train mixed raw+CLAHE/test raw; train mixed/test CLAHE. Clip-limit và tile grid chọn bằng validation. Trường hợp raw model + CLAHE chỉ ở inference có thể hại do đổi distribution; CLAHE cũng khuếch đại noise.

Một nhánh thử thêm là raw + CLAHE/gradient, hoặc encoder chung hai view rồi fusion. Không cần nhân đôi backbone ngay: có thể dùng stem hai kênh, khởi tạo mỗi kênh bằng một nửa filter grayscale để giữ scale tổng lúc khởi tạo, sau đó fine-tune. Hai view tương quan không tạo thêm thông tin đã mất.

[Zero-DCE++](https://github.com/Li-Chongyi/Zero-DCE_extension) có code và pretrained nhưng license academic/non-commercial; [HVI-CIDNet, CVPR 2025](https://github.com/Fediory/HVI-CIDNet) có code MIT, xử lý color/intensity. Có thể dùng làm **đối chứng offline** hoặc teacher tạo view bổ sung. HVI là phương pháp màu, đặt sau grayscale không giữ được lợi ích chromatic; nếu dùng phải thử từ frame RGB. Chỉ giữ enhancement nếu tăng metric mắt/event sau khi cộng cả latency; ảnh đẹp/PSNR cao không đủ.

Nếu ảnh thực sự mất tín hiệu, output phù hợp là **UNKNOWN/insufficient quality**. Báo cả coverage và lỗi trên phần còn lại; không được loại mọi ảnh khó rồi chỉ công bố F1 tăng.

Nếu mất face/landmark là lỗi chính, thử enhancement ở đầu vào định vị mặt như một nhánh chẩn đoán riêng; enhancement chỉ trên crop không giúp khi chưa tìm được crop. Phải đo tính ổn định landmark và tổng latency của nhánh này, giữ tọa độ ảnh nhất quán.

## 6. Thêm block và thay kiến trúc như thế nào

### 6.1. Các ứng viên sát kiến trúc đang có

| Ứng viên | Thiết kế đề xuất | Ưu tiên / rủi ro |
|---|---|---|
| **EfficientNet cắt stage 5** | Giữ đến feature 112×6×6, GAP, dropout, Linear112→1; khởi tạo từ checkpoint | Cao cho giảm size. Cần fine-tune và so với cùng model có/không distill |
| **Fusion nhiều scale** | Lấy stage 3 (40×12×12) và stage 5 (112×6×6); 1×1 projection từng nhánh rồi GAP và concatenate | Cao–vừa: giữ tín hiệu mí và ngữ cảnh, ít thay pretrained backbone. Đo xem tốt hơn bản cắt head đơn không |
| **Coordinate Attention** | Thêm duy nhất một residual adapter ở feature 12×12 hoặc 6×6 trước head/fusion | Vừa: vị trí theo trục có thể hợp hình mí. Paper có [code gốc](https://github.com/houqb/CoordAttention); lợi ích trên mắt vẫn là giả thuyết |
| **ECA** | Thử adapter channel attention nhỏ trên feature của bản cắt hoặc CNN baseline | Vừa–thấp. [ECA](https://github.com/BangguWu/ECANet) rất ít tham số, nhưng EfficientNet đã có SE; chồng thêm chưa chắc có ích |
| **SE→ECA / CBAM** | Ablation riêng, chỉ sửa một stage/adapter đầu tiên | Thấp: thay SE bên trong làm mất sự tương thích hoàn toàn của pretrained block; CBAM thêm spatial ops/latency. Không gộp nhiều attention rồi quy mọi tăng trưởng cho một block |
| **Causal delta-feature** | Gắn `f_t`, `f_t−f_(t−1)` và quality vào head | Cao–vừa nếu có video nhãn. Chênh feature cũng phản ánh camera/đầu; phải có hard negatives |
| **Online TSM** | Shift một phần channel từ quá khứ, có state/cache rõ | Vừa. [TSM có chế độ online](https://hanlab.mit.edu/projects/tsm); FLOPs bằng 0 cho shift không có nghĩa chi phí bộ nhớ/ONNX bằng 0 |

Giữ phần pretrained và thêm adapter có gate khởi tạo nhỏ là phương án triển khai đề xuất để hạn chế phá feature đang tốt. Mỗi block cần đối chứng bằng head/adapter không attention có chi phí gần tương đương, cùng split, seed và số bước optimizer.

### 6.2. Backbone nên benchmark sau bản cắt

| Backbone | Điểm đáng thử | Lưu ý |
|---|---|---|
| **MobileNetV4-Conv-Small** | UIB thiết kế cho nhiều phần cứng; ưu tiên bản Conv trước Hybrid. [Paper gốc](https://arxiv.org/abs/2404.10518), [timm của maintainer](https://huggingface.co/blog/rwightman/mobilenetv4) | Thử weight có sẵn, input 96 và export ONNX trước. Không lấy latency Pixel/EdgeTPU làm latency Windows CPU |
| **RepViT nhỏ** | CNN có structural reparameterization, code pretrained. [Repo tác giả](https://github.com/THU-MIG/RepViT) | Gộp nhánh deploy trước khi export; benchmark graph đã gộp |
| **MobileOne-S0** | Reparameterization, đường tính inference đơn giản. [Apple research](https://machinelearning.apple.com/research/mobileone) | Tốc độ paper đo iPhone; chưa chứng minh nhanh hơn EfficientNet ONNX batch2 hiện tại |
| **EfficientViT-M0/M1** | Nghiên cứu có đo CPU/ONNX. [Paper tác giả](https://arxiv.org/abs/2305.07027) | Kiểm tra model có support 96 px hoặc chỉnh attention resolution; tên EfficientViT có nhiều họ khác nhau |
| **ConvNeXt-Femto hoặc MobileNetV3-Small** | Student nhẹ/đối chứng CNN khác | Benchmark 64/96 và grayscale; không suy từ tên “small” ra latency. Checkpoint bên ngoài có thể đã train MRL/CEW |

Không ưu tiên MobileNetV5 chỉ vì số phiên bản cao: [timm hiện mô tả encoder từ Gemma 3n](https://huggingface.co/docs/timm/main/models/mobilenetv5), không phải bản mobile classifier nhỏ mặc nhiên thay thế B0. [DINOv3](https://github.com/facebookresearch/dinov3) là hướng teacher/features nếu có nhu cầu SSL lớn hơn; access/license và chi phí không làm nó thành lựa chọn mặc định cho crop 96 px hai lớp. Trước mắt teacher EfficientNet hiện tại dễ kiểm soát hơn.

### 6.3. Distillation cụ thể

Teacher: checkpoint `effnet_ft`, eval mode, có thể là ensemble seed nếu sau này xác minh tốt hơn. Student: bản cắt 851.345 tham số hoặc backbone nhẹ khác. Dùng cùng ảnh mắt ở hai bên trước; nếu teacher thấy ảnh sạch còn student thấy ảnh tối, chỉ distill khi thông tin student vẫn đủ và giữ supervised label thật.

Loss đề xuất từ [knowledge distillation](https://arxiv.org/abs/1503.02531):

`L = (1−λ)·BCE(z_s, y) + λ·T²·KL(Bernoulli(sigmoid(z_t/T)) || Bernoulli(sigmoid(z_s/T)))`.

Thử `T ∈ {1,2,4}`, `λ ∈ {0,0.3,0.6}` ở vòng screening nhỏ; `λ=0` là đối chứng bắt buộc. Không tính KL trên tensor chỉ có một probability rồi normalize như categorical 1 lớp. Feature matching có projection 1×1 là nhánh sau, chưa cần tăng độ phức tạp ngay. Teacher sai trên ảnh tối có thể truyền lỗi cho student, nên không bỏ ground truth.

## 7. Mô hình thời gian và hợp nhất hai mắt

### 7.1. Thiết kế causal phù hợp gameplay

```mermaid
flowchart LR
    A[Eye crops hiện tại] --> B[Shared eye encoder]
    B --> C[Feature trái và phải]
    C --> D[Quality và fusion hai mắt]
    D --> E[Causal temporal head]
    F[Timestamp và valid mask] --> E
    E --> G[Trạng thái CLOSED tức thời]
    E --> H[Event bắt đầu và kết thúc blink]
    G --> I[Unity gameplay]
    H --> J[Thống kê theo valid time]
```

Khởi đầu bằng head Conv1D depthwise + pointwise hoặc Conv1D nhỏ trên projection 32–64 chiều, kernel 3, hai lớp. Với dilation=1, hai lớp có receptive field 5 frame; causal left padding chỉ đọc `[t−4, ..., t]`. So thêm GRU 16/32 hidden. Cửa sổ 5–10 frame ở 30 FPS chứa lịch sử, **không có nghĩa chờ đủ 5–10 frame mỗi lần ra quyết định**. Khi warm-up phải có mask hoặc trạng thái khởi tạo đã định nghĩa.

Đặc trưng có thể gồm probability/logit từng mắt, feature projected, EAR từng mắt, yaw/pitch, độ sáng/mờ, kích thước crop gốc, delta-time, mask missing. So mức đơn giản nhất chỉ dùng logits + quality với mức dùng feature để biết phần DL temporal có cần thiết hay không.

Phải phân biệt:

- **Game cần state ngay khi nhắm**. Không chờ mắt mở lại mới công nhận blink để cho Snatcher di chuyển.
- **Đếm sự kiện** được hoàn thiện ở offset; long closure và blink ngắn phân loại sau theo thời lượng.
- **Blink interval** gồm closing/opening phases, không đồng nhất với khoảng fully-closed. Không gán mọi frame trong event là closed.
- Model causal chỉ không cần future frame; nó vẫn có thể học phản ứng chậm, nên phải đo onset/offset delay thực tế.

Với video, lưu embedding theo frame sau khi đã chia subject để giảm VRAM, train temporal head trước; sau đó unfreeze một ít stage với LR thấp. Không ép toàn bộ video mới vào tensor uint8 trên GPU như pipeline hiện tại: cần memmap/shard hoặc DataLoader/cache để tránh hết VRAM.

### 7.2. Hai mắt cần quy tắc rõ ràng

Trung bình, min và max biểu diễn các đánh đổi khác nhau. **Không có công thức nào mặc nhiên đúng**. Nếu thiết kế game yêu cầu hai mắt cùng đóng mới mất quan sát, max có thể cho quái di chuyển khi một mắt bị che/nháy riêng; min dễ bỏ blink khi một crop sai. Quality-weighted mean là điểm khởi đầu, nhưng không bảo đảm cả hai mắt đóng.

Đề xuất lưu cả `(p_left, p_right, q_left, q_right)` và benchmark:

1. Mean hiện tại làm đối chứng.
2. Hai state per-eye, quy tắc AND cho “hai mắt đóng”, kèm xử lý mắt invalid đã định nghĩa.
3. Fusion MLP rất nhỏ, train trên cặp mắt thật; eye-dropout để mô phỏng một crop lỗi.

MRL là mắt đơn, không tạo cặp giả cùng người/cùng frame. Khi một mắt invalid, hệ thống không biết chắc mắt ấy mở hay đóng; phải công bố lựa chọn degraded-mode của game và đo riêng. Feature EAR/MediaPipe dùng chung landmark nên có thể cùng lỗi, không được coi là hai cảm biến độc lập.

### 7.3. Bộ lọc hiện có vẫn đáng cải tiến

Đổi EMA sang `alpha(dt)=1−exp(−dt/tau)` và baseline tương tự, tune `tau` trên validation video. Baseline cá nhân chỉ cập nhật trên frame chất lượng tốt và trạng thái mở đủ tin cậy; hạn chế tự drift theo squint/occlusion kéo dài. Cần thời gian warm-up rõ, kiểm thử khởi động khi mắt đang nhắm, mất mặt rồi trở lại, camera auto-exposure đổi và FPS tụt.

So temporal model với EMA **đã tune** theo cùng tradeoff false closure/recall/latency. Không kết luận “GRU ít trễ hơn EMA” nếu chưa đo.

Kiểm thử riêng closure chỉ được quan sát trong một frame: ở 30 FPS, lượng tử hóa thời gian có thể làm event ngắn không đạt `min_blink=0,05 s`, dù state CLOSED đã từng bật. Đây là lý do cần so nhãn sự kiện, state gameplay và bộ đếm IoT tách biệt.

## 8. Training, calibration và tối ưu triển khai

### 8.1. Điều chỉnh training có cơ sở

| Hướng | Thử nghiệm | Cách tránh kết luận sai |
|---|---|---|
| Domain/subject balanced sampling | Thay repeat cố định bằng sampler phân tầng, báo số sample/subject và số step | So cùng số optimizer step; số epoch không tương đương sau khi thêm data |
| Label smoothing | So 0 / 0,02 / 0,05 | Ảnh mơ hồ nên mask hoặc nhãn riêng; smoothing không chữa label sai |
| Loss khi closed hiếm | BCE là baseline; thử weighted BCE/focal nếu imbalance video gây bỏ blink | Không đồng thời oversample mạnh + weight lớn một cách mù quáng; calibrate lại trên prior live |
| Hard-example mining | Lấy lỗi từ training/out-of-fold training, kiểm tra nhãn rồi oversample có giới hạn | Không dùng test lỗi làm training mà vẫn giữ tên “test” |
| Consistency / semi-supervised | View sáng/tối cùng nhãn, teacher EMA/pseudo-label confidence cao | Có thể tham khảo [FixMatch](https://arxiv.org/abs/2001.07685); confidence cao có thể vẫn sai ngoài domain. Chỉ dùng unlabeled của train subjects |
| BatchNorm | So giữ stats hiện tại, recalibrate stats bằng RGB train, hoặc domain-specific BN nếu cần | Mọi stats fit chỉ từ train. Chọn nhánh RGB ở export nếu dùng DSBN; kiểm tra mất lợi ích NIR |
| Checkpoint EMA | So weight averaging trong training với best epoch hiện có | Đây khác EMA lọc probability ở runtime. Báo cả metric và compute; chưa cần optimizer mới nếu data đang là nút thắt |

Hiện stage 1 CEW repeat×4 tương đương khoảng 17% lượt ảnh/epoch; stage 2 CEW repeat×10, MRL fraction0,4 tương đương khoảng 57%. Đây là tính từ metadata và recipe, không phải tỷ lệ tối ưu đã chứng minh. Khi thêm hàng triệu frame, cần budget theo subject/sequence và optimizer steps để tránh domain lớn nhất thắng theo số lượng.

### 8.2. Calibration và chọn operating point

Sigmoid chỉ là score chưa chắc đã calibrated. Dùng [temperature scaling](https://proceedings.mlr.press/v70/guo17a.html) trên validation để giảm NLL/ECE, rồi tune riêng threshold close/open theo mục tiêu gameplay. Temperature scaling không tự tăng thứ hạng/AUC và không tự giải quyết threshold phù hợp game.

Tối ưu theo ràng buộc, ví dụ false closure events/phút ≤ mức cho phép rồi tối đa recall, thay vì chỉ max F1 trên ảnh cân bằng. Ngưỡng `0,41±0,10` hiện tại là heuristic; cần quét cả hysteresis, smoothing và min-duration trên validation video. Test chỉ dùng sau khi đã chốt.

Calibration lưu hash/model id, crop config, normalization, fusion rule, filter config và ngày/phiên. Calibration người chơi không được lẫn vào đánh giá zero-calibration; báo kết quả trước và sau adaptation riêng.

### 8.3. ONNX/INT8 và độ trễ thật

[ONNX Runtime](https://onnxruntime.ai/docs/performance/quantization.html) khuyến nghị static quantization cho CNN. Thử QDQ INT8, calibration từ train/validation phù hợp camera gồm sạch/tối/kính; không dùng test để chọn scales. Sau PTQ phải kiểm tra lại xác suất, ngưỡng, worst-group và event metrics; nếu tụt mới cân nhắc QAT.

Không hứa INT8 nhanh hơn batch2 FP32: depthwise conv, SiLU/SE, phần không quantize và overhead có thể giới hạn lợi ích. Đo model bytes, RSS, p50/p95/p99 CPU và điện năng/CPU load nếu cần. Kiểm tra kernel/CPU support, thử profile khi INT8 chậm.

Threading cũng đáng thử trước đổi backbone: 1/2/4 thread, graph optimization, warm-up, batch2 và input thật. [Tài liệu ORT threading](https://onnxruntime.ai/docs/performance/tune-performance/threading.html) giải thích thread pools/spinning; khi Unity cùng chạy, thread nhiều có thể tăng tranh chấp CPU. Đặt cùng cấu hình cho benchmark export và live.

Ngân sách **33,3 ms/frame** ở 30 FPS gồm camera capture/decode, MediaPipe, crop, classifier, filter, UDP và Unity. Tốc độ classifier 2,92 ms không chứng minh cả hệ thống không ảnh hưởng game. Đo input age và thời điểm game nhận state, không chỉ `process_ms`; camera buffering/exposure có thể chiếm phần lớn delay. Nếu chuyển sang async/latest-frame, không để queue tích lũy và phải bảo toàn timestamp.

## 9. Protocol đánh giá nên dùng

### 9.1. Webcam set: bắt đầu nhỏ nhưng có session/subject rõ

Đề xuất pilot 12–20 người trưởng thành, 2 session khác ngày, 3–5 phút/session ở một số điều kiện có chủ đích; đây là thiết kế thu thập, không phải sample size đã chứng minh power thống kê. Khi nguồn lực cho phép mở rộng 25–40 người để đánh giá nhóm tốt hơn. Tách train/development/test theo người, dành một camera chưa thấy làm device-shift test. Không cần nhãn stress để hoàn thành task mắt.

Điều kiện: ánh sáng phòng thường, chỉ ánh màn hình, màn hình sáng/tối thay đổi, kính, khoảng cách/độ cao camera khác nhau, mắt hẹp, nhìn bàn phím, cười/nheo/che một mắt, blink tự nhiên, nhắm lâu có chủ ý và mất mặt. Không ép người tham gia cố nhịn chớp để có nhãn; thu chuyển động tự nhiên phù hợp gameplay.

Ghi video/crop chuỗi local có đồng ý, không gửi hình lên Adafruit. Nhãn gồm state trái/phải (`open`, `partial`, `closed`, `unobservable`), blink onset/peak/offset và valid mask. Kiểm tra thủ công các event và một subset bằng hai annotator; mâu thuẫn giữ nhãn uncertain. 30 FPS chỉ có độ phân giải thời gian khoảng 33 ms, không báo sai số ms chính xác hơn dữ liệu cho phép.

Phím S hiện tại đủ để xem lỗi ảnh, chưa đủ xây event test. Recorder cần timestamp monotonic, session/subject ID, sequence number, capture FPS thực và crop config; filename có subsecond hoặc UUID. Label không lấy trực tiếp từ probability model đang đánh giá.

### 9.2. Những metric cần báo

| Mức | Metric | Mục đích |
|---|---|---|
| Frame / per-eye | Closed precision/recall/F1, open/closed macro-F1, AUROC và AUPRC | AUPRC hữu ích khi closed hiếm; macro-F1 tách hai state |
| Quality | Coverage/valid-time %, error-vs-coverage, lost-face rate | Không che lỗi bằng cách loại hết ảnh khó |
| Event | Precision/recall/F1, false events/phút, missed blink, split/merge event, long-closure recall | Bắt đúng sự kiện thay vì nhiều frame gần giống nhau |
| Timing | Onset delay, offset delay, duration MAE, p50/p95 delay | Trực tiếp phản ánh gameplay |
| Game | False movement seconds/phút khi ground-truth mắt mở; missed movement seconds khi thực nhắm | Đo “phạt oan” và bỏ lỡ tác động quái |
| Runtime | Full pipeline p50/p95/p99, input age, dropped/duplicate frame, Unity frame-time khi bật/tắt bridge | Kiểm tra ảnh hưởng khi chạy game |
| Domain/group | Theo camera, ánh sáng thật, kính, pose, độ rộng mắt gốc, subject | Tránh average cao che worst-group |
| Probability | NLL, Brier, ECE/reliability plot | Tách calibration khỏi classification |

Matching event phải định nghĩa trước, ghép một-một: có thể dùng onset tolerance ±1–2 frame cộng overlap hoặc temporal IoU, nhưng không đổi tiêu chí sau khi xem test. Báo riêng fully-closed state interval và blink event interval để tránh hai model được chấm hai quy ước khác nhau.

### 9.3. Thống kê và tránh test-set overfitting

- So paired prediction trên cùng video và cluster-bootstrap **subject** (MRL/webcam), **source-face** (CEW nếu chưa có identity), hoặc video/session khi subject không có; nêu giới hạn tương ứng.
- CEW 726 mắt nhưng chỉ 363 source-face groups; hai mắt tương quan. Không khẳng định CI ±1 điểm F1 khi chưa bootstrap; MRL test chỉ 5 subject cũng hạn chế độ chắc chắn.
- Screening một seed để loại ý tưởng hỏng; confirm top 2–3 phương án bằng 3 seed, sau đó 5 seed nếu cần chứng minh cải thiện nhỏ. Nếu retrain pipeline hai giai đoạn, thay seed ở cả hai giai đoạn; đổi seed ở stage 2 không phải full independent replicate.
- Cross-validation theo người là nghiên cứu riêng. Giữ external test khóa; không vừa chọn architecture theo external test vừa gọi đó là xác nhận độc lập.
- Không suy attribution nhân quả từ bảng hiện tại: baseline→CNN_v2 thay cả data lẫn augmentation, đổi backbone cũng có thể khác recipe. Muốn nói augmentation đóng góp riêng bao nhiêu cần factorial/ablation đúng.
- Khi so nhiều ý tưởng, dùng validation để sàng lọc và hiệu chỉnh multiple comparisons cho các kết luận confirmatory nếu thực hiện kiểm định.

## 10. PERCLOS và chất lượng chỉ số IoT

Trong code hiện tại, PERCLOS là tỷ lệ thời gian `closed` sau filter trong lúc `face=true`, không có nhãn mức che mí 80%. Định nghĩa PERCLOS kinh điển liên quan thời gian mắt che 80–100% theo [NHTSA](https://www.nhtsa.gov/sites/nhtsa.gov/files/811117.pdf). Vì vậy nên ghi rõ đây là **binary closed-time proxy**, hoặc bổ sung nhãn aperture và quy ước đầy đủ trước khi tuyên bố tương đương.

Đề xuất công thức cùng valid-time cho telemetry:

`closed_time_percent = 100 × Σ(dt × valid × closed) / Σ(dt × valid)`.

`blink_rate = 60 × valid_blink_count / valid_observation_seconds`.

Giới hạn dt trên packet stale/gap; invalid không tính như open. Kiểm tra thời gian không quan sát đủ, pose không hợp lệ và restart bridge; giữ số đo quality trong log local hoặc status hiện có. Hiện `BlinkRate()` chuẩn hóa theo thời gian session/window, khác mẫu số face-visible của `Perclos()`; nên thống nhất để số liệu có thể so sánh.

Blink-rate/closed-time phản ánh hành vi mắt, chưa phải model định lượng stress đã được train/validate. Nếu muốn báo “stress”, cần target và protocol riêng; không chuyển blink-rate thành stress score bằng quy tắc chưa kiểm chứng.

## 11. Kế hoạch thí nghiệm có thể thực hiện

Chi phí dưới đây là mức độ tương đối và số run, không cam kết phút train. Quy mô video mới khác recipe hiện tại; benchmark smoke trước khi dự toán GPU.

| ID | Thay đổi chính | Đối chứng | Tiêu chí quyết định | Mức công sức |
|---|---|---|---|---|
| E00 | Đóng băng split/hash/config, thống nhất đo ORT và full pipeline | Artifact hiện tại | Reproduce metric; không có group overlap; số đo có backend/thread | Thấp |
| E01 | Recorder video + event labels + valid mask + evaluator | Snapshot S và frame-only report | Replay deterministic; phân biệt state/event; báo coverage và delay | Vừa, chủ yếu annotation |
| E02 | Thêm RT-BENE theo subject, uncertain masked | B0 hiện tại, cùng số optimizer step | RGB holdout và worst-group tăng, false closure không tăng | Vừa |
| E03 | Clip/crop jitter + camera-realistic low-light | E02 với aug hiện tại | Tăng ở tối thật và lỗi crop, clean không tụt quá biên định trước | Vừa |
| E04 | CLAHE 2×2, tune ở val | Raw pipeline | Giữ nếu cải thiện task sau khi cộng latency/coverage | Thấp |
| E05 | Quality head/gating + per-eye fusion | Mean hai mắt hiện tại | Giảm false movement; coverage không bị co quá mức | Vừa |
| E06 | Bản cắt stage5, không KD / có KD | Full B0 cùng data/aug | Quality nằm trong biên chấp nhận + model bytes/p95 giảm | Vừa |
| E07 | Fusion stage3+5; thêm Coordinate Attention riêng | E06 hoặc bản fusion không attention | Cải thiện có lặp seed; không chỉ do thêm capacity | Vừa |
| E08 | Causal Conv1D rồi GRU nhỏ | EMA time-based đã tune | Event F1/false events tốt hơn tại cùng giới hạn onset delay | Vừa–cao, cần video |
| E09 | MobileNetV4-Conv-Small / RepViT nhỏ / MobileOne-S0 | E06 tốt nhất | Pareto quality–size–latency trên đúng CPU | Vừa, 3 backbone screening |
| E10 | Static QDQ INT8, QAT nếu cần | FP32 của model thắng | Worst-group/event giữ trong biên và p95/bytes tốt hơn | Thấp–vừa |
| E11 | Mở rộng temporal training bằng training split MPEblink 2.0, dùng loss/mask đúng loại nhãn | Model thắng sau E08 | Tăng generalization trên webcam/video test khóa, không dùng test để mining | Vừa–cao |
| E12 | Consistency/MixStyle/SSL trên RGB train subjects | Supervised data cố định | Lợi ích thực so với thêm cùng số bước supervised | Tùy chọn |

Ngưỡng nghiệm thu pilot đề xuất, phải chốt sau khi đo E00/E01: giảm ≥30% false movement hoặc false closure events ở độ khó mục tiêu; không tăng onset delay p95 quá 1 frame; clean-domain F1 không giảm quá 0,5 điểm phần trăm; classifier p95 batch2 ≤5 ms trên CPU mục tiêu. Đây là **mục tiêu sản phẩm ban đầu**, không phải kết quả đã đạt hoặc ngưỡng thống kê phổ quát. Khi baseline đã rất ít lỗi, dùng paired CI và số lỗi tuyệt đối thay vì phần trăm giảm thiếu ổn định.

Thứ tự thực hiện thực dụng: **E00–E01 → E02–E04 → E05–E06 → E08 → E07/E09 → E10**; E11 làm khi temporal pipeline đã đúng nhãn, E12 làm sau nếu còn nhu cầu. Chỉ thay model deploy sau khi qua regression replay và kiểm thử Unity.

## 12. Phạm vi kết luận và tài liệu kèm theo

Đã hoàn thành trong lần nghiên cứu: đọc code train/data/model/crop/filter/ONNX/UDP và phần Unity tính chỉ số; đối chiếu artifact kết quả; kiểm kê split, hash pixel và đếm stage; tìm và kiểm tra nguồn gốc dữ liệu/phương pháp đến ngày ghi trên báo cáo; thiết kế backlog có đối chứng.

Chưa thực hiện: thu webcam người chơi; tải/giải nén dataset mới; ký hoặc gửi yêu cầu dataset; train/benchmark biến thể mới; sửa gameplay hay model deploy. Vì vậy không có “F1 mới” để báo và không coi đề xuất nào là cải thiện đã chứng minh.

Tệp kèm theo: [audit snapshot](./blink-audit-2026-11-09.json). Link nguồn gốc được đặt ngay tại bảng/dòng mô tả để có thể mở kiểm tra, thay vì dựa vào bài tổng hợp hay mirror không rõ nguồn.
