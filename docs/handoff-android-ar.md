# Handoff: cài và test app AR trên tablet (Samsung Galaxy Tab S11)

Viết ngày 19/11/2026. Tài liệu này dùng để tiếp tục công việc trên **một máy khác (laptop)** có cắm được tablet.
Máy chính (PC) không có dây cắm tablet. Trên PC đã xong 3 việc:
- build APK;
- dựng Docker gồm MQTT, Postgres và API kèm dashboard;
- code đồng bộ giữa game PC và app AR.

> **Gửi Claude Code trên laptop:** đọc hết file này trước. Sau đó đọc thêm `docs/ar-minigame.md` và `Docker/README.md`.
> Việc cần làm là cài APK lên tablet, chạy checklist ở mục 4, và sửa lỗi nếu có.

---

## 1. Mang gì sang laptop

| Thứ | Ở đâu trên PC | Cách mang |
|---|---|---|
| APK | `Builds/Android/NightShiftAR.apk` (70 MB, 69 979 308 byte) | Copy qua USB, Drive hoặc Zalo. Thư mục `Builds/` bị gitignore nên **không có trên git** |
| Code (nếu cần sửa lỗi) | nhánh `An/ar-dl-model` | Commit và push trên PC, sau đó `git pull` trên laptop |
| File này | `docs/handoff-android-ar.md` | Đi theo git, hoặc copy kèm APK |

Mã SHA-256 của APK, dùng để kiểm tra file copy sang không bị lỗi:
`871f666034745e78d0f82051579f045262cd3abd58aaa3eb7d58a0d254f5b409`

Kiểm tra trên laptop bằng cmd: `certutil -hashfile NightShiftAR.apk SHA256`

## 2. Thông số APK

- Package `com.nightshiftjanitor.ar`. Scene duy nhất là `Assets/_Project/AR/Scenes/ARMinigame.unity`.
- Build bằng Build Profile `Assets/Settings/Build Profiles/Android AR.asset`. Profile này chỉ chứa scene AR, nên danh sách scene của bản PC không đổi.
- Cấu hình build:
  - Scripting: IL2CPP, chỉ ARM64.
  - minSdk 24, đồ hoạ OpenGLES3.
  - Màn hình xoay ngang (LandscapeLeft).
  - Có quyền INTERNET (cần cho MQTT).
- Tên app trên máy là **"NightShift Janitor v0.1"**, vì dùng chung Product Name với bản PC.
- Quyền xin cấp: CAMERA, INTERNET, VIBRATE. Bản build chỉ dành cho máy arm64-v8a.
- Manifest khai báo `com.google.ar.core.depth` và `android.hardware.camera.ar`. Hai khai báo này chỉ dùng để Play Store lọc thiết bị. Cài APK trực tiếp thì không bị chặn bởi chúng.
- AR dùng AR Foundation và ARCore 6.7.1, nên máy **bắt buộc có Google Play Services for AR**.
  - Lúc viết file này, danh sách thiết bị hỗ trợ ARCore của Google **chưa xác nhận Tab S11**. Xem mục 5 nếu app báo máy không hỗ trợ.

## 3. Cài APK lên tablet

### Bước chuẩn bị trên tablet (làm một lần)

1. Vào **Cài đặt → Thông tin máy → Thông tin phần mềm**, chạm **Số hiệu bản tạo** 7 lần để mở Tùy chọn nhà phát triển.
2. Vào **Cài đặt → Tùy chọn nhà phát triển**, bật **Gỡ lỗi USB**.
3. Mở **Play Store**, cài hoặc cập nhật **Google Play Services for AR** (tên khác: "ARCore").

### Cách A: dùng adb (nên dùng, vì xem được log)

Nếu laptop có Unity 6000.3.22f1 kèm module Android, adb nằm ở:
`C:\Program Files\Unity\Hub\Editor\6000.3.22f1\Editor\Data\PlaybackEngines\AndroidPlayer\SDK\platform-tools\adb.exe`

Nếu laptop không có Unity:
1. Tải *SDK Platform-Tools for Windows* tại https://developer.android.com/tools/releases/platform-tools
2. Giải nén ra, ví dụ vào `C:\platform-tools`.

Sau đó chạy trong cmd:

```cmd
cd C:\platform-tools
adb devices
adb install -r "D:\duong\dan\NightShiftAR.apk"
adb shell monkey -p com.nightshiftjanitor.ar 1
```

- `adb devices` phải hiện một dòng có chữ `device`. Nếu hiện `unauthorized`, bấm **Cho phép** trên tablet.
- Lệnh `monkey` dùng để mở app, nếu muốn mở từ máy tính.

Xem log khi app chạy (mở cửa sổ cmd thứ hai):

```cmd
adb logcat -c
adb logcat -s Unity ARCore AndroidRuntime
```

Nếu app bị crash, lưu log ra file để gửi Claude:
`adb logcat -d > nsj-log.txt`

### Cách B: không dùng adb

1. Copy APK vào tablet (qua Drive, Zalo, hoặc cắm USB rồi chọn chế độ truyền file).
2. Mở file APK bằng **My Files** trên tablet.
3. Cho phép "Cài ứng dụng không rõ nguồn gốc", rồi bấm cài.

Cách này không xem được log.

## 4. Checklist test

### 4.1 Offline (không cần PC hay Docker)

Mã QR mẫu: trên máy chạy game PC, đứng gần mã QR trong map và bấm **E** để mã hiện to trên màn hình, rồi dùng tablet quét mã đó.

Nếu chưa mở được game PC, có thể tạo mã bằng bất kỳ trang tạo QR nào, nội dung:
`nsj-ar://area?id=phong-hoc-north-b&v=1`

Các khu có sẵn: `phong-hoc-north-b`, `sanh-giua`, `hanh-lang-ngang-gan`, `hanh-lang-ngang-xa`, `hanh-lang-doc-thang-may`, `hanh-lang-doc-xa`, `nha-ve-sinh`, `san-toa-xv`, `san-toa-e`, `bai-xe`, `san-toa-h`.

- [ ] Mở app: app xin quyền camera và hiện hình camera.
  - Nếu màn hình đen, xem mục 5.
- [ ] Quét mã: tablet rung, tiêu đề đổi thành tên khu, dòng phụ hiện "Offline".
- [ ] Quét mặt bàn: hiện vòng tròn xanh. Chạm màn hình thì map thu nhỏ xuất hiện, chibi đứng trong map, có các bãi rác với mũi tên xanh.
- [ ] Joystick làm chibi đi được, va vào tường thì trượt theo tường.
- [ ] Nút **DỌN**: giữ khoảng 1 giây gần bãi rác thì rác biến mất và bộ đếm tăng.
- [ ] Cử chỉ tay (đưa tay ra trước camera sau):
  - Chụm ngón cái với ngón trỏ rồi kéo tay thì chibi đi.
  - Nắm tay khoảng 1 giây thì dọn rác.
  - Bảng cử chỉ hiện xác suất và thời gian suy luận (ms).
- [ ] Zoom bằng nút +/− hoặc chụm hai ngón trên màn hình.
- [ ] Dọn hết rác thì hiện màn kết quả, ghi số lần dọn bằng cử chỉ tay và bằng nút.
- [ ] Ghi lại: FPS có mượt không, inference khoảng bao nhiêu ms, máy có nóng không.

### 4.2 Đồng bộ với game PC (cần Docker)

Máy chạy **game PC và Docker** (PC chính, IP Wi-Fi lúc viết là `192.168.1.237`) và tablet phải dùng **chung một mạng Wi-Fi**.

Trên máy chạy game PC, làm một lần:
1. Mở cổng 1883: chạy cmd với quyền **Administrator** rồi gõ
   `netsh advfirewall firewall add rule name="NSJ MQTT 1883" dir=in action=allow protocol=TCP localport=1883`
   Mạng Wi-Fi của PC đang ở chế độ *Public*, nên nếu không có rule này tablet sẽ không kết nối được.
2. Bật Docker: `cd Docker`, rồi `docker compose up -d --build`. Mở http://localhost:8080 phải thấy dashboard có hai chấm xanh.
3. Chạy game PC (Play trong Unity hoặc bản build). Console phải có dòng
   `[AR Sync] Connected to the broker 127.0.0.1:1883; QR codes now carry session XXXXXX`.

Kiểm tra trước từ tablet: mở trình duyệt, vào `http://192.168.1.237:8080`. Nếu thấy dashboard thì mạng thông. Nếu không thấy, cũng mở thêm cổng 8080 để thử, và kiểm tra lại xem hai máy có chung Wi-Fi không.

- [ ] Bấm E ở mã QR trong game PC: dòng chữ dưới mã ghi "Đồng bộ với điện thoại: ca XXXXXX (192.168.1.237:1883)".
- [ ] Quét mã bằng tablet: dòng phụ hiện "Đồng bộ PC · ca XXXXXX". Dashboard ghi sự kiện "Điện thoại vào khu ...".
- [ ] Map North B chỉ có các lon của ca hôm nay. Ngày 1 có 3 lon, khác với 21 lon khi chơi offline.
- [ ] Dọn một lon trên tablet:
  - Trên PC lon đó biến mất, kèm thông báo "Điện thoại đã dọn một bãi rác ở ...".
  - Nhiệm vụ nhặt lon tăng 1. Điều kiện: người chơi đã nhận nhiệm vụ trên PC.
  - Dashboard tăng số rác dọn bằng AR.
- [ ] Nhặt một lon trên PC: lon đó biến mất trên map AR ngay lúc đang chơi, và dashboard ghi "PC nhặt rác".
- [ ] Kết thúc ca trên PC (hoặc dừng Play): tablet hiện "Ca trực trên máy tính đã kết thúc...".

Theo dõi trực tiếp các message MQTT (chạy trong thư mục `Docker/` trên máy chạy Docker):
`docker compose exec mqtt mosquitto_sub -v -t "nsj/#"`

## 5. Lỗi có thể gặp

| Triệu chứng | Nguyên nhân hay gặp | Cách xử lý |
|---|---|---|
| App mở rồi thoát ngay, hoặc báo cần ARCore | Thiếu Google Play Services for AR, hoặc máy không được ARCore hỗ trợ | Cài hoặc cập nhật "Google Play Services for AR" từ Play Store. Nếu Play Store báo không tương thích thì Tab S11 chưa được hỗ trợ: phải mượn một điện thoại có trong danh sách https://developers.google.com/ar/devices |
| Màn hình đen, không có hình camera | Chưa cấp quyền camera, hoặc thiếu ARBackgroundRendererFeature | Cấp quyền camera trong Cài đặt → Ứng dụng. Kiểm tra `Assets/Settings/Mobile_Renderer.asset` có ARBackgroundRendererFeature, và quality level Android đang dùng Mobile_Renderer |
| Không quét được QR | Ánh sáng kém, mã quá nhỏ hoặc bị loá | Dùng mã to (bấm E trên PC), giảm độ sáng màn hình PC, giữ tablet cách màn hình khoảng 20 đến 40 cm |
| Không có plane, không đặt được map | Mặt bàn trơn, một màu, hoặc thiếu sáng | Dùng bàn có vân hoặc đặt tờ giấy có chữ lên, quét chậm sang ngang |
| Cử chỉ không ăn | Tay ra khỏi khung hình, hoặc camera sau bị ngược chiều | Xem ảnh xem trước các điểm khớp (nút debug). Log có `inference ms`. Code ở `Assets/_Project/AR/Scripts/Gestures/HandGestureTracker.cs` |
| Đứng ở "Đang kết nối PC..." hoặc "Không kết nối được PC (ip:1883)" | Tường lửa, khác mạng Wi-Fi, hoặc Docker chưa chạy | Xem mục 4.2. Thử vào `http://<ip PC>:8080` trên trình duyệt tablet |
| QR trên PC không kèm mã ca | PC không kết nối được broker | Kiểm tra `docker compose ps` và log `[AR Sync]` trong Console |
| Tablet đang xoay dọc | APK khoá xoay ngang | Xoay tablet nằm ngang |

## 6. Build lại APK sau khi sửa code

Cần Unity 6000.3.22f1 kèm module Android: OpenJDK, SDK và NDK cài qua Unity Hub.

**Trong Editor:**
1. Mở **File → Build Profiles** và chọn **Android AR**. Profile này chỉ có scene `ARMinigame`.
2. Bấm **Switch Profile**, rồi bấm **Build**, lưu ra `Builds/Android/NightShiftAR.apk`. Nếu tablet đang cắm, bấm **Build And Run** để Unity tự cài lên máy.
3. Lần đầu chuyển sang Android, Unity import lại toàn bộ asset nên mất khoảng 5 đến 15 phút.
4. Build xong thì chuyển lại profile **Windows** để làm game PC.

**Bằng Unity CLI, khi Editor đang mở:**
```
unity command build.target switch --target Android --confirm true
unity command build.target switch_status
unity command build run --target Android --scenes "[\"Assets/_Project/AR/Scenes/ARMinigame.unity\"]" --outputPath "Builds/Android/NightShiftAR.apk" --confirm true
unity command build status
unity command build.target switch --target StandaloneWindows64 --confirm true
```
- Phải chuyển hẳn sang target Android **trước khi** build.
- Nếu đang ở target Windows mà gọi `build run --profileName "Android AR"`, Unity sẽ build ra bản **Windows** nhưng đặt tên `.apk`. Lỗi này đã xảy ra một lần.

**Ba lỗi build đã gặp và đã sửa:**
- `Handheld.Vibrate()` không biên dịch được cho Android trên Unity 6.3.
  - Đã thay bằng `ArMinigameController.Vibrate()`, gọi thẳng Android Vibrator service.
  - Quyền VIBRATE được thêm bằng `Assets/_Project/AR/Editor/ArAndroidManifestPatch.cs`.
- M2Mqtt cần define `SSL`, nhưng trước đây chỉ Standalone có define này. Đã thêm `SSL` vào Scripting Define Symbols của Android. `ArSceneBuilder` cũng tự thêm define này.
- Hộp thoại "Addressables Build Report" chặn build ở lần đầu. Chọn **No** là được, và lần sau hộp thoại không hiện lại.

Test EditMode liên quan:
- `NightShiftJanitor.AR.EditorTools.ArGestureTests`: 7 test về DL, QR và catalog khu.
- `NightShiftJanitor.AR.EditorTools.ArSyncTests`: 3 test. Test qua broker sẽ tự bỏ qua nếu Docker không chạy.

## 7. Trạng thái code lúc bàn giao

- **Đã commit** (8339cff): minigame AR, mô hình DL nhận cử chỉ tay, mã QR đặt tại các điểm cố định.
- **Chưa commit** lúc viết file này. Đây là phần Docker và đồng bộ:
  - `Docker/`: docker-compose, mosquitto, `db/init.sql`, API FastAPI kèm dashboard, README.
  - `Assets/_Project/AR/Scripts/Sync/`: `ArSyncProtocol.cs`, `ArSyncLink.cs`, `ArPhoneSync.cs`.
  - `Assets/_Project/Scripts/Gameplay/ArSyncHost.cs`: phía PC. Object "AR QR Codes/AR Sync (Docker)" trong MainScene.
  - `Assets/Plugins/M2Mqtt/M2Mqtt.asmdef`: để assembly AR dùng chung thư viện MQTT với Adafruit.
  - Các file sửa:
    - `ArMinigameController.cs`, `ArQrBoard.cs`, `ArQrBoardPlacer.cs`, `ArSceneBuilder.cs`;
    - `NightShiftJanitor.AR.asmdef`;
    - `ProjectSettings.asset` (bật ForceInternetPermission);
    - `MainScene.unity`;
    - `docs/ar-minigame.md`.
  - `Assets/Settings/Build Profiles/Android AR.asset`.
  - Các sửa đổi để build được Android:
    - `ArMinigameController.Vibrate()`;
    - `ArAndroidManifestPatch.cs`;
    - define `SSL` cho Android trong `ProjectSettings.asset`.
- Đã kiểm tra trên PC: 3 test sync đều qua. Đã chạy thử ở Play Mode cả hai chiều PC và điện thoại (điện thoại giả lập bằng mosquitto_pub), và kết thúc ca.
- **Chưa test trên máy thật.** Đây là việc của bước này.

## 8. Ghi kết quả

Sau khi test xong, ghi lại cho lần làm việc tiếp theo:
- Mỗi mục trong checklist đạt hay lỗi. Nếu lỗi, ghi mô tả và đính kèm `nsj-log.txt`.
- FPS và thời gian suy luận (ms) hiển thị trên app.
- Ảnh chụp màn hình hoặc video ngắn để đưa vào báo cáo.
