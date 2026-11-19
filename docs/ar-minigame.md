# Minigame AR dọn rác (AR · DL · Mobile · Docker)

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
2. Quét mặt bàn đến khi thấy vòng tròn xanh, rồi chạm màn hình để đặt map.
3. Đặt điện thoại lên giá đỡ, đưa tay vào trước camera:
   - **Chụm ngón cái + ngón trỏ, rồi kéo tay:** chibi đi theo hướng kéo, tính từ điểm bắt đầu chụm.
   - **Nắm tay giữ khoảng 1 giây** cạnh bãi rác: dọn bãi rác đó.
   - Không muốn dùng tay thì dùng joystick bên trái và nút **DỌN** (giữ) bên phải.
   - Nút **+ / −** hoặc dùng hai ngón tay trên màn hình để zoom. **Đặt lại map**, **Quét khu khác**.
   - **Cử chỉ tay: BẬT/TẮT** để bật hoặc tắt nhận diện tay. **Điểm khớp** để hiện 21 điểm khớp, dùng khi demo.
   - Khi bật **Điểm khớp**, ô chẩn đoán hiện backend, chế độ `track`/`detect`, điểm lòng bàn tay, điểm "có tay", ms mỗi lượt và FPS. Nút **Lưu khung** lưu đúng ảnh mà model nhìn thấy vào `Android/data/com.nightshiftjanitor.ar/files/hand-frames/` (lấy về bằng `adb pull`) để làm dữ liệu test.

Ghi chú kỹ thuật (đo trên Galaxy Tab S11, 19/11/2026):
- Camera sau tối đa 30 fps. ARCore xuất texture 1920×1080 (16:9), nên màn hình 16:10 thấy khoảng 62°×42°. Map mặc định dài 0,4 m để vừa khung hình khi cầm cách bàn khoảng 45 cm.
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
