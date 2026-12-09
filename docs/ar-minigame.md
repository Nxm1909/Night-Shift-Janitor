# Minigame AR trừ tà (AR · DL · Mobile · Docker)

> **Cập nhật 09/12/2026:** minigame đổi từ dọn rác sang **trừ tà** và chạy **ngay trong bản game mobile** (không cần app riêng). Phần "Trừ tà" và "Trong bản game mobile" dưới đây là luật mới; các mục cũ phía sau (khu AR, điểm đặt QR, cử chỉ, Docker) vẫn đúng, chỗ nào còn nói "rác" thì nay là chỗ quái xuất hiện.

## Trừ tà

Map thu nhỏ của khu chứa mã QR hiện ra, lao công (model `CHR_MainChar` của game, animation đi và quét) cầm đèn pin đi trừ 3 con quái của game:

| Quái | Model trong game | Luật (giống bản PC) |
|---|---|---|
| Smilly | `smily-horror-monster/shia lebeuofsf.fbx` | Vô hình trong bóng tối, chỉ hiện khi bị đèn soi; đi đụng phải khi nó còn vô hình là bị hù |
| Snatcher | `Models/Snatcher/Snatcher_WeepingAngel.fbx` | Chỉ di chuyển khi **không** bị soi đèn, lao thẳng tới lao công; bị soi thì đứng im và mới trừ được |
| Marce | `Prefabs/Characters/young-marce-rage.prefab` | Bỏ chạy khi lao công lại gần, phải dồn vào góc |

- **Đèn pin:** xoè bàn tay (hoặc nút **ĐÈN**) để bật/tắt; pin tụt khi bật, hồi khi tắt, sắp hết thì chớp.
- **Trừ tà:** nắm tay giữ (hoặc giữ nút **TRỪ TÀ**) khoảng 1,2 giây khi quái ở trong vòng tròn dưới chân nó.
- **Tinh thần:** 3 ♥. Bị Snatcher tóm hoặc bị Smilly hù thì mất 1 (rung, chớp đỏ). Hết ♥ là thua.
- Quái xuất hiện ở các điểm rác của khu (đã dời lên vùng đi được), càng xa lao công và xa nhau càng tốt.
- Code: `ArMonster.cs`, `ArFlashlight.cs`, `ArModel.cs` (nạp model game, bỏ script/collider, chạy animation theo thời gian thực), `ChibiJanitor.cs` (dùng model khi có), `ArMinigameController.cs`.

## Trong bản game mobile

Mã QR của ca vẫn nằm ở một `ArQrSpot` như bản PC và **chỉ chơi được 1 lần mỗi ca** (giống hand sigil):

1. Chạm vào mã trong game (nút **Mở nhiệm vụ AR**) → game tạm dừng, ARCore mới được khởi động (`ArXrControl`), scene `ARMinigame` được nạp chồng lên (`MobileArMinigame`). Camera, canvas, audio listener, EventSystem của game bị tắt tạm; gốc AR được dời xuống y = −2000 nên camera AR không thấy khuôn viên trường.
2. **Mã QR ảo được giấu trong phòng thật**: ARCore dò sàn, bàn, tường; mã được dán lên một bề mặt, ưu tiên chỗ **ngoài tầm nhìn** (sau lưng, bên hông, trên tường), cách 0,6–3,5 m (`ArVirtualQr`). Không tìm được bề mặt sau 10 giây thì mã lơ lửng sau lưng người chơi. Nút **Hiện mã trước mặt** đưa mã tới ngay trước camera.
3. Mũi tên đỏ ở mép màn hình chỉ hướng; giữ mã **trong khung, đủ gần, nhìn chính diện** khoảng 0,8 giây là quét xong.
4. Map trừ tà mọc ra từ chỗ mã (như kệ trước mã trên tường, hoặc nằm trên sàn/bàn). Từ lúc map hiện, mã của ca này **đã dùng** (`run.arRewardDay`) và biến mất khỏi game.
5. **Thoát** hoặc **Quay lại game** → dỡ scene AR, tắt ARCore, game chạy tiếp. Thắng thì nhận tiền thưởng (`ArSyncHost.minigameReward`) và giảm 15 stress.

Build: `Night Shift > Mobile > Build Android Game APK` → `Builds/Android/NightShiftJanitor.apk`. Bản build giữ loader ARCore nhưng không khởi động XR lúc mở game, ARCore để **Optional** (máy không có ARCore vẫn cài và chơi game được, chỉ nhiệm vụ AR báo không hỗ trợ), scene `ARMinigame` được thêm vào danh sách scene. App AR riêng (profile Android AR) vẫn dùng cho bản PC: quét mã thật trên màn hình máy tính, chơi trừ tà, kết quả gửi về PC qua Docker để nhận thưởng.

---

# Minigame AR (tài liệu gốc)

Trong game PC có **2 mã QR nhỏ** (khoảng 0,3 m, không có bảng hay chữ):
- **Mã ở tầng 10** dán trên tường, sàn, bàn hoặc trần.
- **Mã ở sân trường** dán trên tường hoặc trần.

Mỗi ca, mỗi mã nhảy tới một trong các **điểm đặt cố định** (`ArQrSpot`) của nhóm mình, chọn ngẫu nhiên và không trùng điểm của ca trước. Các ô của mã chỉ làm tối bề mặt bên dưới nên rất kín đáo. Tìm được mã thì bấm **E** để mã hiện to và rõ trên màn hình, rồi mở app **Night Shift AR** (Android) để quét. App sẽ mở map thu nhỏ của **đúng khu đang chứa mã**, và người chơi điều khiển chibi lao công dọn rác bằng **cử chỉ tay** (hoặc joystick).

```
Game PC (Windows)                               App điện thoại (Android, cùng project Unity)
ArQrBoard: mã QR dán bề mặt, [E] → QR toàn màn hình  ──quét──▶  QrScanner (ZXing, mặt phẳng Y của camera ARCore)
  nsj-ar://area?id=<khu>&v=1                            ArMinigameController: Quét → Đặt map → Chơi → Kết quả
                                                        ARPlaneManager + ARRaycastManager: đặt map lên bàn
                                                        HandGestureTracker: BlazeHand + gesture_mlp (DL/GestureRecognition)
```

## Khu AR

**Tầng 10** (nhóm `tang-10`, tên giống feed đèn trên Adafruit):

| id | Khu | Rác |
|---|---|---|
| `phong-hoc-north-b` | Phòng học North B | **21, đúng vị trí rác của game PC** (TrashItems) |
| `sanh-giua` | Sảnh giữa | 8 (chỉ có trong AR) |
| `hanh-lang-ngang-gan` | Hành lang ngang gần thang máy | 8 |
| `hanh-lang-ngang-xa` | Hành lang ngang cuối tầng | 8 |
| `hanh-lang-doc-thang-may` | Hành lang dọc phía thang máy | 8 |
| `hanh-lang-doc-xa` | Hành lang dọc phía xa | 8 |
| `nha-ve-sinh` | Nhà vệ sinh | 4 |

**Sân trường** (nhóm `san-truong`). Mỗi khu bao quanh một cụm điểm đặt QR, tường cắt ở 6 m, mỗi khu có 8 bãi rác chỉ có trong AR:

| id | Khu | Sàn |
|---|---|---|
| `san-toa-xv` | Sảnh tòa XV | 2,4 m (tầng trệt nâng) |
| `san-toa-e` | Sân sau tòa E | mặt đất campus |
| `bai-xe` | Bãi xe | mặt đất campus |
| `san-toa-h` | Sảnh tòa H (AHB) | 0,87 m (bệ tháp) |

## Điểm đặt mã QR

| Nhóm | Chỗ | Điểm |
|---|---|---|
| Tầng 10 | Sảnh giữa | 4 cột (mặt quay về đầu xa của sảnh) |
| | Hành lang phía sau | Tường cuối, qua chỗ 2 thùng rác |
| | Nhà vệ sinh | Vách ngoài khối buồng (phía bồn rửa); tường phía trên bồn tiểu cuối |
| | Phòng học North B | Tường bắc ở góc đồng hồ; tường tây ở hai bên ghế giáo viên |
| Sân trường | Sảnh tòa XV | Tường sau ở giữa; tường giữa hai cụm thang máy; mặt trong tường trước |
| | Sân sau tòa E | 2 hốc cửa sổ; 2 bức tường đặc ở hông (cạnh 2 tháp cầu thang) |
| | Bãi xe | Tường chắn dưới sàn đỗ xe, bên phải mỗi cầu thang phía sau |
| | Sảnh tòa H (AHB) | Tường hậu, hai bên giữa |

Các điểm nằm trong `AR QR Codes/Spots` của MainScene. Trong Editor, mỗi điểm hiện một khung xanh nhỏ, có thể kéo để chỉnh vị trí. Muốn thêm điểm: hướng Scene View vào bề mặt cần dán rồi chọn **Night Shift > AR > Add QR Spot at Scene View Centre**; công cụ tự gán khu và nhóm. **Rebuild Default QR Spots** tạo lại danh sách điểm ở trên (mọi chỉnh tay sẽ mất).

## Cách chơi trên điện thoại

1. Hướng camera vào mã QR trên màn hình máy tính.
2. Quét được mã thì app hỏi **hiện map ở đâu**:
   - **Trên mã QR**: giữ mã trong khung và trượt nhẹ máy sang ngang vài cm. Khi đã định vị được mã trong không gian 3D, map tự hiện ngay trước mã, như một kệ nhô ra khỏi màn hình PC. Nếu sau 12 giây chưa định vị được, app chuyển sang cách đặt lên mặt bàn.
   - **Tự chọn chỗ đặt**: quét mặt bàn đến khi thấy vòng tròn xanh, rồi chạm màn hình để đặt map.
   - **Đặt lại map** dùng lại cách đã chọn.
3. Đặt điện thoại lên giá đỡ, đưa tay vào trước camera:
   - **Chụm ngón cái + ngón trỏ, rồi kéo tay:** chibi đi theo hướng kéo, tính từ điểm bắt đầu chụm. Trạng thái chụm được giữ cả khi:
     - mô hình đoán nhầm vài khung hình, miễn là đầu hai ngón vẫn chạm nhau;
     - tay mất khỏi khung hình dưới 0,6 giây.

     Chụm lại trong vòng 0,8 giây thì chibi đi tiếp từ tâm cũ.
   - **Nắm tay giữ khoảng 1 giây** cạnh bãi rác: dọn bãi rác đó.
   - Không muốn dùng tay thì dùng joystick bên trái và nút **DỌN** (giữ) bên phải.
   - Nút **+ / −** hoặc dùng hai ngón tay trên màn hình để zoom. **Đặt lại map**, **Quét khu khác**.
   - **Xoay ← / →** (giữ nút) hoặc vặn hai ngón tay trên màn hình để xoay map quanh tâm.
   - **Nghiêng ↑ / ↓** để nghiêng map về phía người xem, tối đa 65°, nên không cần đứng cao để nhìn xuống. **Góc gốc** để trả về góc ban đầu.
   - Chế độ trên mã QR mặc định nghiêng sẵn 35°, chế độ đặt lên bàn mặc định nằm phẳng.
   - Đang chụm tay mà nắm lại đủ 3 khung hình liên tiếp thì chuyển ngay sang dọn rác.
   - Mỗi bãi rác có một **vùng tròn xanh mờ trên sàn**, bán kính đúng bằng tầm dọn. Đưa chibi vào vùng đó rồi nắm tay hoặc giữ nút DỌN. Vùng sẽ sáng lên khi chibi đã ở trong tầm.
- Khi đặt map, `ArWalkGrid` đo trực tiếp trên collider của map:
  - Ô nào có sàn đúng cao độ và phía trên không vướng tường hay bàn.
  - Hai ô cạnh nhau có bị tường chắn giữa không.

  Lưới chỉ giữ vùng liền mạch nơi chibi xuất phát. Rác nằm ngoài vùng này (ngoài toà nhà, dưới chân tường, dưới gầm bàn) được dời tới ô gần nhất còn đi tới được, và vẫn giữ id nên đồng bộ với PC vẫn khớp. Chibi cũng không đi ra khỏi vùng này.
   - **Cử chỉ tay: BẬT/TẮT** để bật hoặc tắt nhận diện tay. Khi bật, bộ xương tay 21 khớp (giống bảng vẽ sigil trên PC) luôn hiện đè lên camera, được làm mượt bằng bộ lọc 1€.
   - Ảnh đưa vào model được tự cân sáng (AutoLevels, giống bản PC) và ngưỡng nhận tay được hạ (lòng bàn tay 0,4, giữ tay đang theo 0,3) để chơi được trong phòng tối.
   - Nút **Chẩn đoán** hiện ô chẩn đoán: backend, chế độ `track`/`detect`, điểm lòng bàn tay, điểm "có tay", ms mỗi lượt và FPS. Nút **Lưu khung** lưu đúng ảnh mà model nhìn thấy vào `Android/data/com.nightshiftjanitor.ar/files/hand-frames/` (lấy về bằng `adb pull`) để làm dữ liệu test.

Ghi chú kỹ thuật (đo trên Galaxy Tab S11, 19/11/2026):
- Camera sau tối đa 30 fps. ARCore xuất texture 1920×1080 (16:9), nên màn hình 16:10 thấy khoảng 62°×42°. Map mặc định dài 0,28 m (zoom nhỏ nhất ×0,15) để thấy trọn map khi cầm cách bàn khoảng 45 cm. Rác cao bằng 0,75 lần chibi, tầm với của chổi ít nhất 1,6 lần chiều cao chibi, giữ 0,8 giây là dọn xong.
- Chế độ map trên mã QR:
  - Mỗi lần đọc được mã, ZXing trả về 3 tâm ô định vị (finder) trong ảnh CPU. App lấy kèm tư thế camera và thông số nội (intrinsics) của chính khung hình đó, rồi tạo 3 tia trong không gian.
  - `QrTriangulator` tìm giao điểm bình phương tối thiểu của các tia. Điều kiện để chấp nhận:
    - có ít nhất 4 lần nhìn thấy mã;
    - góc lệch giữa các tia ít nhất 3°;
    - sai lệch trung bình (RMS) dưới 12 mm.
  - Map được giữ bằng `ARAnchorManager.TryAddAnchorAsync`, không cần mặt phẳng. Không dùng được Augmented Images vì nội dung mã đổi theo từng ca, và màn hình PC cũng không cho ra mặt phẳng AR ổn định.
- Map được gắn vào `ARAnchor` trên mặt phẳng đã chạm, nên không bị trôi khi ARCore tự hiệu chỉnh.
- Nhận diện tay chạy bằng backend CPU (Burst), không tranh GPU với việc vẽ AR. Ảnh CPU được chuyển với `MirrorX` (đảo thứ tự dòng thành bottom-up). Model chỉ chạy phát hiện lòng bàn tay khi chưa có tay; các lượt sau bám theo vùng tay của khung trước như MediaPipe.
- Các khối tạo lúc chạy (chibi, vạch rác, vòng đặt map) dùng `Materials/ArPrimitive.mat` (URP Lit), vì material mặc định của `CreatePrimitive` không có trong bản build URP và sẽ hiện màu hồng. `AR/link.xml` giữ lại các class collider mà `CreatePrimitive` cần.

## Dựng lại từ editor (menu Night Shift > AR)

| Menu | Việc |
|---|---|
| **Bake Area Catalog** | Mở MainScene trước. Cắt lưới tầng 10 và sân trường theo từng khu: cắt tam giác đúng theo mép khu, bỏ trần, cắt tường ở độ cao 3 m, gộp theo vật liệu, thêm MeshCollider. Kết quả là `Assets/_Project/AR/Areas/<id>.prefab` và `ArAreaCatalog.asset` |
| **Place QR Codes in MainScene** | Tạo 2 mã `AR QR - Tang 10` và `AR QR - San truong` (trong nhóm `AR QR Codes`, giữ nguyên `Spots`). Lúc game chạy và mỗi khi ca chuyển sang `IN_PROGRESS`, `ArQrBoard.Relocate()` chuyển mã tới một điểm ngẫu nhiên trong nhóm. Trong Editor, Console in ra điểm đang dùng (`[AR QR] …`) để tiện tìm khi test |
| **Rebuild Default QR Spots** / **Add QR Spot at Scene View Centre** | Xem mục "Điểm đặt mã QR" |
| **Build AR Scene + Android Settings** | Tạo `Assets/_Project/AR/Scenes/ARMinigame.unity`. Gán ARCore loader **chỉ cho Android**. Thêm AR Background Renderer Feature vào `Mobile_Renderer` (mức chất lượng Mobile, mặc định của Android). Đặt Android: IL2CPP, ARM64, minSdk ≥ 24, OpenGLES3, xoay ngang, id `com.nightshiftjanitor.ar` |

Bản PC không bị ảnh hưởng: Standalone không có XR loader nào, và vẫn dùng `PC_Renderer`.

## Build APK

1. Unity Hub đã có **Android Build Support** cho 6000.3.22f1.
2. File > Build Profiles: tạo profile **Android**, chỉ chứa scene `Assets/_Project/AR/Scenes/ARMinigame.unity`, bấm **Switch Profile** rồi **Build**. Lần đầu chuyển sang Android, Unity import lại toàn bộ asset nên mất khá lâu.
3. Cài APK lên điện thoại **có hỗ trợ ARCore** (danh sách máy: https://developers.google.com/ar/devices), máy cần có *Google Play Services for AR*.

## Kiểm thử

- `Assets/_Project/AR/Editor/ArGestureTests.cs` (EditMode):
  - Chuẩn hoá điểm khớp và ONNX trong Unity khớp với Python.
  - Bộ lọc cử chỉ và joystick hoạt động đúng.
  - Mã QR do game PC tạo được bộ giải mã của điện thoại đọc lại đúng.
  - Đủ khu cho 2 nhóm, mỗi khu có map và rác; mọi điểm đặt QR nằm trong một khu cùng nhóm.
- Phần DL: xem `DL/GestureRecognition/README.md`.

## Thư viện bên ngoài

- AR Foundation và Google ARCore XR Plugin 6.7.1; Unity Inference Engine 2.4.1.
- ZXing.Net 0.16.10 (Apache-2.0), file `Assets/Plugins/ZXing/zxing.dll`.
- BlazeHand ONNX (Apache-2.0, MediaPipe Hands), từ Unity trên Hugging Face.

## Đồng bộ với game PC (Docker)

Chi tiết xem `Docker/README.md`. Tóm tắt:
- Chạy `docker compose up -d --build` trong thư mục `Docker/` để bật 3 service: Mosquitto, Postgres và API kèm dashboard.
- `ArSyncHost` (nằm trong "AR QR Codes" của MainScene) kết nối tới broker và tạo mã ca.
- Khi đã kết nối, mã QR chứa thêm `s=<mã ca>` và `h=<IP LAN của PC>:1883`.
- `ArPhoneSync` trên điện thoại:
  - Ẩn rác đã nhặt trên PC.
  - Gửi lên rác đã dọn trên điện thoại. PC xoá lon đó, và nếu là lon soda thì tính vào nhiệm vụ nhặt lon.
- Không có Docker thì mã QR offline như trước và app chơi riêng.
- **Thưởng minigame:**
  - Dọn xong một khu, điện thoại gửi `done` về PC. `ArSyncHost` cộng tiền vào game: mặc định 1.000.000, đổi được ở mục *Minigame reward* trong Inspector.
  - PC trả lời bằng `reward`, điện thoại hiện số tiền đã nhận.
  - Bật `oneRewardPerDay` thì mỗi ngày chỉ nhận thưởng một lần (lưu trong `RunSaveData.arRewardDay`). Nhận xong, **mọi mã QR biến mất tới hết ngày**. Ví dụ đã chơi ở sân trường thì mã ở tầng 10 không còn hiện nữa, để tránh chơi lại kiếm tiền.
  - Chơi offline (mã không kèm ca trực) thì không có thưởng.
- **UI trên điện thoại và tablet:**
  - CanvasScaler dùng chế độ Expand với bố cục 1920×1080, nên toàn bộ bố cục luôn nằm vừa màn hình.
  - Các nhóm nút được ghim vào góc hoặc cạnh màn hình với kích thước theo thiết kế. Trên màn rộng (điện thoại 20:9), các nhóm giãn xa nhau chứ không bị kéo to ra.
  - Toàn bộ UI nằm trong vùng an toàn (`Screen.safeArea`) để tránh tai thỏ và lỗ camera.
