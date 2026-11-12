# Deep learning trong Night Shift Janitor: đánh giá lại, cách cải tiến, hướng mở rộng cho game kinh dị

Ngày 10/11/2026. Báo cáo nghiên cứu, **chưa triển khai gì vào game**. Mọi con số trong mục 2 và 3 là đo lại hôm nay
bằng model đang chạy trong game (`s5_kd_T2_a06_s42`), không mở webcam.

## 1. Tóm tắt

1. Model phân loại từng ảnh mắt đã tốt (F1 trung bình 0,947). Điểm yếu còn lại nằm ở **điều kiện chơi thật**,
   không nằm ở kiến trúc mạng: phòng tối, webcam tụt khung hình, và một bên mắt bị nhiễu.
2. Có một cải tiến gần như miễn phí: **bắt buộc cả hai mắt cùng nhắm** mới tính là nhắm. Trên dữ liệu thử, số lần
   bị tính oan giảm một nửa (1,90 → 0,95 lần/phút), thời gian bị tính oan giảm 68%, đổi lại bỏ sót thêm 4 điểm phần trăm.
3. Phòng rất tối làm model gần như mù (chỉ bắt được 17% cái chớp). Train thêm không cứu được vì ảnh không còn
   thông tin. Cần **đo chất lượng tín hiệu và tự chuyển sang chế độ dự phòng** thay vì chạy sai trong im lặng.
4. Model bắt **nhắm mắt lâu** (trên 0,5 giây) đúng 100%, nhưng chỉ bắt được 69% cái chớp rất ngắn (dưới 0,13 giây).
   Vì vậy cơ chế chơi nên dựa vào hành động nhắm mắt có chủ ý, đừng dựa vào việc phạt từng cái chớp nhỏ.
5. Hướng mở rộng đáng làm nhất: (a) thế giới thay đổi đúng lúc bạn chớp mắt, (b) khoảnh khắc buộc phải nhắm mắt
   thật và nghe, (c) tiếng động lớn ép bạn chớp mắt theo phản xạ, (d) báo cáo cuối ca "nó đã nhìn bạn".
   Cả bốn đều dùng tín hiệu đã có, không cần model mới.

## 2. Hiện trạng phần deep learning

Đường đi của dữ liệu: webcam → MediaPipe Face Landmarker → cắt 2 ảnh mắt 96×96 → mạng `effnet_s5` (0,91 triệu tham
số, ONNX, khoảng 1,5 ms) → bộ lọc thời gian → UDP 5065 → `PlayerBlinkInput` → `WeepingAngelController`.

Game hiện chỉ dùng tín hiệu này ở hai nơi:
- Snatcher được di chuyển khi `PlayerBlinkInput.EyesClosed` là đúng (`WeepingAngelController.cs:240`).
- Tần suất chớp và PERCLOS được gửi lên Adafruit (`AdafruitLightBridge.cs:1029`).

### 2.1. Đo theo "đơn vị của người chơi"

Chạy lại 23,2 phút video của 6 người mà model chưa từng học (RT-BENE val + test), qua đúng bộ lọc đang dùng trong game.
Script: `DL/BlinkDetection/experiments/game_terms_probe.py`.

| Chỉ số | Giá trị |
|---|---|
| Cái chớp bắt được | 84% |
| Lần bị tính nhắm oan | 1,90 lần/phút |
| Thời gian bị tính nhắm oan | 0,33 giây/phút |
| Độ trễ phát hiện (trung vị / 90%) | 1 khung hình / 2 khung hình (33 ms / 67 ms) |

Snatcher chạy 9 m/giây khi bạn nhắm mắt. 0,33 giây oan mỗi phút nghĩa là nó được tiến **khoảng 3 mét mỗi phút mà
người chơi không hề có lỗi**.

Lưu ý khi đọc các số này:
- RT-BENE là bộ dữ liệu khó: ảnh mắt gốc chỉ 60×36 điểm ảnh, người được quay đi lại và quay đầu nhiều. Webcam để bàn
  thường cho ảnh mắt rõ hơn, nên số thật có thể tốt hơn.
- Chỉ có 6 người, trong đó 3 người chớp rất ít. Sai số lớn.
- Nhãn của RT-BENE có nhiễu, một phần "tính oan" có thể là cái chớp chưa được gán nhãn.

### 2.2. Bắt được cái chớp dài, sót cái chớp ngắn

| Độ dài cái chớp | Bắt được |
|---|---|
| Tới 4 khung hình (≤ 0,13 giây) | 86/125 = 69% |
| 5–8 khung hình | 81/84 = 96% |
| 9–15 khung hình | 23/23 = 100% |
| Trên 15 khung hình (> 0,5 giây) | 37/37 = 100% |

Sót cái chớp ngắn thì người chơi được lợi, không gây ức chế. Nhưng nó cho thấy tín hiệu đáng tin nhất của hệ thống
là **nhắm mắt có chủ ý**.

### 2.3. Lỗi tập trung ở vài người, và thường chỉ ở một bên mắt

Script: `experiments/operating_point.py`.

| Người | Phút | Lần oan/phút |
|---|---|---|
| s000 | 7,5 | 0,1 |
| s011 | 7,3 | 0,1 |
| s004 | 2,7 | 1,1 |
| s015 | 1,2 | 5,7 |
| s003 | 1,9 | 7,8 |
| s016 | 2,6 | 6,6 |

Ba người chiếm gần hết số lần oan. Ở họ, điểm "nhắm" lúc mắt mở bình thường vẫn thấp (trung vị 0,03) nhưng có
những đợt vọt lên. Khi lấy giá trị **nhỏ hơn** giữa hai mắt thay cho trung bình, các đợt vọt gần như biến mất
(phân vị 90% của s015 giảm từ 0,29 xuống 0,07). Nghĩa là phần lớn lỗi đến từ **một bên mắt** bị che, bị chói hoặc bị
cắt lệch.

### 2.4. Phòng tối và webcam tụt khung hình

| Điều kiện giả lập | Bắt được | Lần oan/phút |
|---|---|---|
| Bình thường | 84% | 1,90 |
| Tối | 76% | 2,59 |
| Rất tối | **17%** | 2,46 |
| Webcam tự tăng độ nhạy, nhiễu vừa (σ = 0,10) | 80% | 3,45 |
| Webcam tự tăng độ nhạy, nhiễu nặng (σ = 0,25) | 39% | 3,19 |
| 15 khung hình/giây | 83% | 1,47 |
| 10 khung hình/giây | 75% | 1,42 |
| 7,5 khung hình/giây | 69% | 1,42 |

- Game kinh dị thường được chơi trong phòng tối, màn hình game cũng tối. Đây là rủi ro lớn nhất.
- Trong điều kiện rất tối, điểm của mắt mở và mắt nhắm dồn về giữa (0,29 và 0,48). Thử kéo sáng ảnh trước khi đưa
  vào model thì không cứu được (bắt được 6%). CLAHE đã thử từ trước, cũng không có lợi.
- Nhiều webcam tự kéo dài thời gian phơi sáng khi thiếu sáng, làm khung hình tụt còn 15 hoặc 7 hình/giây
  ([TechNexion](https://developer.technexion.com/docs/embedded-vision/vizioncam-usb3/troubleshooting/streaming-performance/low-light-framerate),
  [OBS forum](https://obsproject.com/forum/threads/camera-frame-rate-issues.119429/post-449226)).
  Tới 15 hình/giây thì model gần như không bị ảnh hưởng; từ 10 hình/giây trở xuống mới sót nhiều.
- Trong phòng tối, bản thân bước tìm khuôn mặt cũng có thể thất bại. Lúc đó game coi như mắt đang mở, Snatcher
  đứng im mãi. Điểm này **chưa đo được** vì bộ dữ liệu chỉ có ảnh mắt, không có ảnh cả khuôn mặt.

### 2.5. Mắt nheo và nụ cười

- Model tính nhắm cho 33% khung hình mắt khép hờ (model cũ: 72%). Script: `experiments/squint_probe.py`.
- "Cổng nụ cười" đã thêm hôm nay xử lý trường hợp cười. Nó mới được kiểm thử bằng dữ liệu giả lập, chưa thử trên
  webcam thật.
- Nheo mắt không kèm cười (nhìn xuống bàn phím, chói, sợ) vẫn chưa có cách xử lý riêng.

### 2.6. Hiệu chỉnh từng người không phải là đòn bẩy

Giả lập đúng cách hiệu chỉnh của phím C trong `live_test.py`: lấy 1/3 đầu video của mỗi người để đặt ngưỡng, đánh
giá trên 2/3 còn lại. Script: `experiments/calib_sim.py`.

| Cách ghép hai mắt | Không hiệu chỉnh | Có hiệu chỉnh |
|---|---|---|
| Trung bình | 2,01 lần oan/phút, bắt 84% | 1,88 lần oan/phút, bắt 80% |
| Lấy giá trị nhỏ hơn | 0,84 lần oan/phút, bắt 80% | 1,29 lần oan/phút, bắt 76% |

Hiệu chỉnh không giúp, có lúc còn làm tệ hơn. Bộ lọc vốn đã tự học mức "mắt mở" của từng người. Đây là tin tốt cho
trải nghiệm: một người chơi game Vigil (cùng cơ chế) phàn nàn "90% thời gian là hiệu chỉnh chớp mắt, 10% là chơi"
([Steam](https://steamcommunity.com/app/3817090)). Game của mình không cần bắt người chơi hiệu chỉnh.

## 3. Cách cải tiến, xếp theo lợi ích trên công sức

### 3.1. Bắt buộc cả hai mắt cùng nhắm (đề xuất làm đầu tiên)

Thay `mean(p_phải, p_trái)` bằng `min(p_phải, p_trái)` trong `pipeline.py`.

| Cách ghép, ngưỡng nhắm | Chính xác | Bắt được | Lần oan/phút | Giây oan/phút |
|---|---|---|---|---|
| Trung bình, 0,48 (đang dùng) | 0,84 | 0,84 | 1,90 | 0,325 |
| **Nhỏ hơn, 0,48** | **0,91** | **0,80** | **0,95** | **0,105** |
| Trung bình, 0,60 | 0,92 | 0,77 | 0,82 | 0,134 |
| Nhỏ hơn, 0,60 | 0,95 | 0,71 | 0,43 | 0,053 |
| Lớn hơn, 0,48 | 0,66 | 0,93 | 5,52 | 1,091 |

- Quãng đường Snatcher tiến oan giảm từ khoảng 3 m/phút xuống dưới 1 m/phút.
- Nháy một mắt sẽ không còn bị tính là nhắm. Với luật "đừng rời mắt" thì đúng: một mắt còn mở là còn nhìn thấy.
- Giới hạn: trong game đã có bước bỏ qua khung hình khi quay đầu quá 30°, còn phép đo này không có bước đó. Lợi ích
  thật khi chơi có thể nhỏ hơn. Cần đo lại trên webcam.
- Thêm "phải nhắm đủ 2–3 khung hình mới tính" không giúp: bỏ sót tăng mạnh mà số lần oan không giảm đều.

### 3.2. Đo chất lượng tín hiệu và tự chuyển chế độ dự phòng

- Bridge tự đo 4 thứ: độ sáng trung bình của ảnh mắt, mức nhiễu, số khung hình/giây thật, tỉ lệ khung hình mất mặt.
  Gửi kèm một trường `quality` trong gói UDP.
- Lúc "chấm công" đầu ca: nếu chất lượng thấp, game nhắc bằng lời của nhân vật, ví dụ camera chấm công báo "không
  nhận diện được".
- Trong lúc chơi: chất lượng thấp kéo dài thì chuyển sang thanh chớp mắt mô phỏng (đã thiết kế trong
  `docs/plans/2026-11-10-snatcher-eye-arc.md`, chưa được duyệt). Người chơi không bị phạt oan và cũng không được miễn.
- Phía camera: thử tắt "low light compensation" và ưu tiên giữ khung hình. Giá trị cài đặt khác nhau theo từng
  webcam và driver, cần thử trên máy thật.

### 3.3. Tăng tỉ lệ bắt cái chớp ngắn bằng mô hình thời gian

- Đã có kết quả từ trước: lớp tích chập theo thời gian (3.457 tham số) bắt được 94–95% cái chớp, không trễ, so với
  81% của bộ lọc hiện tại.
- Đổi lại số sự kiện sai tăng (1,5–2,2 so với 1,08 trên 1.000 khung hình).
- Chỉ nên làm sau 3.1, và chỉ khi game cần đếm đúng từng cái chớp. Bỏ sót cái chớp ngắn vốn có lợi cho người chơi.

### 3.4. Dữ liệu: dạy model rằng "hẹp" chưa phải là "nhắm"

- 6.787 khung hình khép hờ của RT-BENE đang bị bỏ đi. Dùng chúng làm nhãn mềm (0,5) sẽ biến đầu ra thành "độ mở
  của mắt" liên tục.
- Thêm mẫu mắt nheo, mắt cười, mắt nhìn xuống được gán nhãn mở. Nguồn sạch nhất là chính người chơi thử nghiệm
  trong nhóm, ghi tại máy, có sự đồng ý.
- Cần train lại và đo lại. Chưa chạy thử.

### 3.5. Chạy được trong bản build

- Hiện blink chỉ chạy trong Unity Editor vì `BlinkBridgeLauncher` tìm Python trong `.venv` của project.
- Đường nhanh: đóng gói bridge thành một file chạy riêng đi kèm game.
- Đường dài: chạy trong Unity bằng Inference Engine. Gói này nhận ONNX opset 7–15
  ([tài liệu Unity](https://docs.unity3d.com/Packages/com.unity.ai.inference@2.3/manual/index.html)); model của mình
  là opset 15. Unity có mẫu BlazeFace cho Unity 6
  ([Hugging Face](https://huggingface.co/unity/inference-engine-blaze-face)) và model face landmark cho bản Sentis cũ
  ([Hugging Face](https://huggingface.co/unity/sentis-face-landmarks)). Phần điểm nụ cười và góc đầu phải làm lại.

### 3.6. Không nên làm

- **Đo nhịp tim qua webcam (rPPG):** độ chính xác giảm mạnh khi đầu cử động và khi nhịp tim cao
  ([nghiên cứu 2025](https://arxiv.org/html/2503.11697v1),
  [PMC](https://www.ncbi.nlm.nih.gov/pmc/articles/PMC8704576/)). Người chơi game kinh dị có cả hai.
- **Mô hình nhận diện "sợ hãi" tổng quát:** một bộ phân loại cộng đồng dựa trên blendshape của MediaPipe chỉ đạt
  F1 khoảng 0,32 cho "sợ" ([nguồn](https://cloudfare-proxy.pages.dev/Nonovogo/face-emotions2)).
- **Lượng tử hoá INT8, CLAHE:** đã thử, kết quả âm.

## 4. Hướng mở rộng cho game kinh dị

Nguyên tắc chọn:
- Người có webcam được thêm trải nghiệm. Người không có webcam không mất gì và không bị bất lợi.
- Không bao giờ phạt người chơi vì lỗi của model. Tín hiệu yếu thì chỉ dùng cho hiệu ứng, không dùng để giết.
- Mỗi ý tưởng có mở đầu, thân và kết trong mạch truyện, không phải thứ hiện lên rồi biến mất.

### 4.1. Thế giới thay đổi đúng lúc bạn chớp mắt (đề xuất số 1)

**Trải nghiệm.** Game đã có các sự kiện bất thường do `AbnormalEventDirector` điều phối: bàn ghế tự dịch
(`MovingTableAnimation`), bóng thoáng qua (`FleetingEntityAnimation`), chữ tự viết (`IdleHauntingController`).
Hiện chúng xảy ra vào thời điểm ngẫu nhiên. Đề xuất: khi có webcam, Director **chờ đúng cái chớp mắt thật** rồi mới
cho đồ vật đổi chỗ. Bạn mở mắt ra và cái ghế đã quay về phía bạn. Bạn không bao giờ thấy nó di chuyển.

**Vì sao đáng sợ và không giả.**
- Con người gần như mù trong lúc chớp mắt, và não không nhận ra thay đổi xảy ra trong lúc đó. Nghiên cứu thực tế ảo
  năm 2018 dịch chuyển người dùng 4–9 cm và xoay 2–5° mỗi lần chớp mà họ không nhận ra
  ([SIGGRAPH](https://s2018.siggraph.org/press/news-releases/improving-vr-experience-blink-eye),
  [ĐH Hamburg](https://www.inf.uni-hamburg.de/en/inst/ab/hci/projects/in-the-blink-of-an-eye.html)).
- Người chơi các game cùng cơ chế tả cảm giác này là "bất an" và "biến một phản xạ tự nhiên thành điểm yếu"
  ([BLINK trên itch.io](https://curiousbyte.itch.io/blink), [Vigil](https://store.steampowered.com/app/3817090/Vigil/)).

**Mạch truyện.**
- Mở: ngày 1–2, thay đổi rất nhỏ ở rìa tầm nhìn (ghế xoay, cửa hé).
- Thân: các ngày giữa, đồ vật tiến gần hơn sau mỗi cái chớp. Nhân vật tự nói: "Mình vừa chớp mắt thôi mà."
- Kết: cuộc săn của Snatcher. Lúc này người chơi đã tự hiểu luật "nó chỉ di chuyển khi mình không nhìn" mà không
  cần bảng hướng dẫn.

**Rủi ro.**
- Độ trễ. Phát hiện chậm 1–2 khung hình, cộng độ trễ của webcam. Cái chớp ngắn có thể đã xong trước khi đồ vật kịp
  đổi chỗ, người chơi sẽ thấy đồ vật "nhảy". Cách giảm: chỉ đổi đồ vật ở rìa tầm nhìn hoặc ngoài khung hình, và đổi
  tức thì thay cho hoạt ảnh 0,35 giây hiện tại.
- Người ta chớp mắt ít hơn khi tập trung vào màn hình: một nghiên cứu đo được 6,6 lần/phút khi dùng máy tính so với
  16,8 lần/phút khi trò chuyện ([PubMed](https://pubmed.ncbi.nlm.nih.gov/14747951/)), và tần suất cũng giảm khi chơi game
  ([UPC](https://recercat.cat/handle/2072/242321)). Director có thể phải chờ khoảng 10 giây mới có một cái chớp, nên cần
  thời hạn chờ tối đa rồi quay về cách ngẫu nhiên.
- Không có webcam: giữ nguyên cách chạy ngẫu nhiên như hiện tại.

### 4.2. Khoảnh khắc phải nhắm mắt thật và nghe (đề xuất số 2)

**Trải nghiệm.** Một thực thể săn bằng ánh nhìn: nếu bạn nhìn nó, nó thấy bạn. Một tờ ghi chú của người lao công cũ
dặn: "Nghe tiếng nó thở thì nhắm mắt lại. Đừng mở cho tới khi hết tiếng." Khi nó tới, đèn hành lang tắt (đèn thật
trong phòng cũng tắt qua X10), tiếng thở lại gần. Người chơi nhắm mắt thật, chỉ còn âm thanh. Mở mắt sớm là bị bắt.

**Vì sao hợp với model.** Đây là tín hiệu model làm tốt nhất: nhắm trên 0,5 giây được bắt đúng 37/37 lần trong phép
đo. Cơ chế cũng tha lỗi tự nhiên: model lỡ sót vài khung hình thì chỉ cần cho một khoảng dung sai ngắn.

**Tiền lệ.** Nhóm làm *Before Your Eyes* nói phần chơi nhắm mắt là thứ họ nghĩ ra muộn và rất thích
([Game Rant](https://gamerant.com/before-your-eyes-interview/)).

**Mạch truyện.** Mở bằng tờ ghi chú. Thân là 2–3 lần gặp với độ dài tăng dần, có tiếng động giả để dụ mở mắt. Kết là
lần cuối, tiếng thở dừng ngay sát tai.

**Rủi ro.** Người không có webcam giữ phím B (đã có sẵn) và màn hình đen lại, trải nghiệm tương đương. Người chơi
trong phòng rất tối thì model kém, nên cần mục 3.2 trước.

### 4.3. Tiếng động ép bạn chớp mắt

**Trải nghiệm.** Trong cuộc săn, một tiếng sập cửa hoặc bóng đèn nổ vang lên. Bạn giật mình và chớp mắt theo phản
xạ. Snatcher tiến một bước. Game không cần ăn gian: cơ thể bạn tự phản bội bạn.

**Cơ sở.** Phản xạ chớp mắt khi giật mình có độ trễ khoảng 35 ms và mạnh hơn khi người ta đang lo sợ chờ đợi
([PMC](https://www.ncbi.nlm.nih.gov/pmc/articles/PMC4061786/),
[Davis, Emory](https://acoustics.org/pressroom/httpdocs/138th/davis.htm)).
*SCP – Containment Breach* đạt hiệu ứng tương tự bằng thanh chớp mắt bắt buộc
([Wikipedia](https://en.wikipedia.org/wiki/SCP_%E2%80%93_Containment_Breach)).

**Rủi ro.** Lạm dụng thành rẻ tiền và bất công. Giới hạn 1–2 lần mỗi cuộc săn, có báo trước (đèn chập chờn). Người
không có webcam nhận một cái chớp mô phỏng bắt buộc để hai bên ngang nhau. Chưa kiểm chứng được tiếng động trong
game có đủ gây phản xạ qua loa thường hay không.

### 4.4. Báo cáo cuối ca: "nó đã nhìn bạn"

Sau mỗi ca, phiếu chấm công ghi thêm vài dòng lấy từ số liệu thật: "Bạn chớp mắt 142 lần. Lần dài nhất 1,8 giây.
Trong lúc đó nó đã tiến 11 mét." Chi phí thấp, không ảnh hưởng lối chơi. Người chơi các game dùng webcam cho biết
riêng đèn báo webcam sáng đã tạo cảm giác bị theo dõi ([itch.io](https://itch.io/post/8855979/view-in-topic)); phiếu
chấm công biến cảm giác đó thành một phần của truyện.

Điều kiện: số liệu chớp mắt phải đủ tin. Hiện model sót 31% cái chớp ngắn nên con số "142 lần" sẽ thấp hơn thực tế.
Nên ghi số liệu về các lần nhắm dài, vốn chính xác hơn.

### 4.5. Phản ứng sau cú hù, dùng để điều chỉnh nhịp

- Không phân loại "sợ" chung chung (mục 3.6). Chỉ so khuôn mặt **trong 1 giây ngay sau một cú hù đã biết trước thời
  điểm** với ngay trước đó: miệng há, mắt mở to, đầu giật lùi. MediaPipe đã cho sẵn các chỉ số này.
- Chỉ dùng để Director điều chỉnh nhịp: người chơi không phản ứng thì đổi loại sự kiện, phản ứng mạnh thì cho nghỉ
  rồi dựng lại. *Nevermind* dùng webcam theo cách tương tự
  ([Affectiva](https://www.affectiva.com/success-story/flying-mollusk/)).
- Không bao giờ dùng để phạt. Cần dữ liệu thật từ người chơi thử để đặt ngưỡng. Xếp sau 4.1–4.4.

### 4.6. Đã cân nhắc và không đề xuất

- **Phạt khi người chơi buồn ngủ thật (PERCLOS cao):** phạt người mệt là mất vui. Chỉ nên dùng làm chi tiết trong
  báo cáo cuối ca.
- **Nghe tiếng người chơi qua micro:** không phải deep learning. Ở *Alien: Isolation* tính năng này gây tranh cãi vì
  tiếng ồn trong nhà cũng giết người chơi ([Steam](https://steamcommunity.com/app/214490/discussions/0/1843566500527118501)).
  Nếu làm thì phải là tuỳ chọn.
- **Ước lượng điểm nhìn trên màn hình:** sai số của webcam thường quá lớn để chơi được.
- **Smilly phản ứng khi bạn cười thật:** điểm nụ cười đã có trong pipeline từ hôm nay. Ý tưởng hợp tên nhân vật,
  nhưng mình chưa đọc được cốt truyện của Smilly, nên chỉ ghi lại, chưa đề xuất.

## 5. Thứ tự đề xuất

| Bước | Việc | Chạm vào | Điều kiện |
|---|---|---|---|
| 1 | Chế độ ghi log số (không lưu ảnh) trong `live_test.py`, để bạn tự đo trên webcam | DL | Không |
| 2 | Hai mắt cùng nhắm (3.1) | DL | Đo lại bằng bước 1 |
| 3 | Chất lượng tín hiệu + dự phòng (3.2) | DL, và game nếu dùng chế độ mô phỏng | Duyệt chế độ mô phỏng |
| 4 | Thế giới đổi khi chớp mắt (4.1) | Game | Bước 2 |
| 5 | Nhắm mắt và nghe (4.2) | Game, âm thanh | Bước 3 |
| 6 | Báo cáo cuối ca (4.4), tiếng động ép chớp (4.3) | Game | Bước 2 |
| 7 | Đóng gói cho bản build (3.5) | DL, game | Quyết định demo bằng Editor hay build |

## 6. Những gì chưa kiểm chứng

- Mọi phép đo dùng RT-BENE, không phải webcam của người chơi thật. Bước 1 là để lấp chỗ này.
- "Cổng nụ cười" và "hai mắt cùng nhắm" chưa thử trên webcam thật.
- Tìm khuôn mặt trong phòng tối chưa đo được.
- Mức độ đáng sợ của các ý tưởng ở mục 4 là dự đoán dựa trên game tương tự và nghiên cứu. Cần bản thử và người chơi thử.

## 7. Tái lập phép đo

Chạy trong `DL/BlinkDetection`, cần GPU:

```
.venv\Scripts\python experiments\game_terms_probe.py runs\game_terms.json
.venv\Scripts\python experiments\operating_point.py runs\rtbene_valtest_peye.npy
.venv\Scripts\python experiments\calib_sim.py runs\rtbene_valtest_peye.npy
.venv\Scripts\python experiments\squint_probe.py runs\cew_top_open.png
```

## 8. Nguồn

- [Langbehn và cộng sự, 2018, SIGGRAPH: dịch chuyển trong lúc chớp mắt](https://s2018.siggraph.org/press/news-releases/improving-vr-experience-blink-eye)
- [ĐH Hamburg: In the Blink of an Eye](https://www.inf.uni-hamburg.de/en/inst/ab/hci/projects/in-the-blink-of-an-eye.html)
- [Độ trễ của phản xạ giật mình, PMC4061786](https://www.ncbi.nlm.nih.gov/pmc/articles/PMC4061786/)
- [Michael Davis, Emory: phản xạ giật mình](https://acoustics.org/pressroom/httpdocs/138th/davis.htm)
- [Tần suất chớp mắt giảm khi dùng màn hình, PubMed 14747951](https://pubmed.ncbi.nlm.nih.gov/14747951/)
- [Tần suất chớp mắt khi chơi game, UPC](https://recercat.cat/handle/2072/242321)
- [Before Your Eyes: phỏng vấn nhóm phát triển, Game Rant](https://gamerant.com/before-your-eyes-interview/)
- [Vigil trên Steam](https://store.steampowered.com/app/3817090/Vigil/) và [trang cộng đồng](https://steamcommunity.com/app/3817090)
- [BLINK của CuriousByte](https://curiousbyte.itch.io/blink)
- [SCP – Containment Breach, Wikipedia](https://en.wikipedia.org/wiki/SCP_%E2%80%93_Containment_Breach)
- [Nevermind và Affectiva](https://www.affectiva.com/success-story/flying-mollusk/)
- [Alien: Isolation, thảo luận trên Steam](https://steamcommunity.com/app/214490/discussions/0/1843566500527118501)
- [rPPG trong ánh sáng yếu và nhịp tim cao, arXiv 2503.11697](https://arxiv.org/html/2503.11697v1)
- [rPPG và cử động, PMC8704576](https://www.ncbi.nlm.nih.gov/pmc/articles/PMC8704576/)
- [Webcam tụt khung hình khi thiếu sáng, TechNexion](https://developer.technexion.com/docs/embedded-vision/vizioncam-usb3/troubleshooting/streaming-performance/low-light-framerate)
- [Unity Inference Engine](https://docs.unity3d.com/Packages/com.unity.ai.inference@2.3/manual/index.html)
- [Unity BlazeFace cho Inference Engine](https://huggingface.co/unity/inference-engine-blaze-face)
