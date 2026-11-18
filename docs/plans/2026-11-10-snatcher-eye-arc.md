# "Đừng Chớp Mắt": cung truyện Snatcher và hệ thống mắt (webcam / mô phỏng)

Ngày lập: 2026-11-10 · Người lập: Claude Opus 5.5 · Thực hiện: OpenCode (deepseek-v4.1-flash high) và 9 subagent `worker-1`…`worker-9` · QA: Codex

> Tài liệu này vừa là **thiết kế** (vì sao làm như vậy) vừa là **kế hoạch thi công** (ai sửa file nào, hợp đồng code, tiêu chí nghiệm thu). Phải đọc toàn bộ mục 1–4 trước khi làm bất kỳ gói việc nào ở mục 5.

---

## 1. Hiện trạng (đã kiểm tra trong code)

| Phần | Thực tế |
|---|---|
| Snatcher (`WeepingAngelController`) | Chỉ di chuyển khi **không bị quan sát**: bị quan sát = nằm trong khung hình + trong chùm đèn pin + không bị che + `PlayerBlinkInput.EyesClosed == false`. `huntSpeed = 9 m/s`, nên một cái chớp 0,2 s ≈ 1,8 m. |
| Kích hoạt Snatcher (`WeepingAngelEncounter`) | **Chỉ** có hai cách: menu test (ContextMenu) hoặc nút trên Adafruit (`SetCloudActive`). Trong lúc chơi bình thường Snatcher **không bao giờ xuất hiện**. |
| Cấu trúc trận | Đèn pin nháy 8 lần → tắt đèn hành lang → Snatcher săn. Chỉ có hai kết cục: **bị giết** (stress tối đa) hoặc **hết ca**. **Không có mục tiêu và không có cách thắng.** Người chơi không được giải thích luật. |
| Đầu vào mắt (`PlayerBlinkInput`) | Webcam (Python bridge qua UDP) hoặc giữ phím **B**. Mất mặt → coi như mắt mở, nên **che webcam là bất tử**. Không có webcam thì người chơi không bao giờ bị phạt vì chớp. |
| Mẫu tốt có sẵn để học theo | `SmillyChaseEncounter`: có các pha `Introduction → BlackFlash → Chasing → Escaped / Caught`, có cờ lưu `RunSaveData.smillyChaseCompleted`, có UI banner riêng (`SmillyChaseUI`), chữ song ngữ qua `GameLocalization.Pair(vi, en)`, độc thoại nhân vật qua `PlayerDialogueUI.Show(...)`. |

## 2. Nghiên cứu và bài học rút ra

- **Before Your Eyes** (game điều khiển bằng chớp mắt thật qua webcam): khoảnh khắc "game nhìn thấy mình chớp" là điểm thần kỳ, cần được **dàn dựng có chủ đích**, không phải bảng hướng dẫn. Game có chế độ **không webcam: click chuột = chớp** cho máy không có camera. Lỗi họ bị phàn nàn: ban đầu tùy chọn tắt webcam **chỉ có sau khi vào game**, nên người không có camera bị kẹt ở bước hiệu chỉnh. Bài học: **luôn có lối ra** ở bước kiểm tra camera.
- **SCP: Containment Breach (SCP-173)**: "đồng hồ chớp mắt" cạn dần → **chớp cưỡng bức**, người chơi có thể **chớp chủ động** để nạp lại vào lúc an toàn. Đây là chuẩn mực cho chế độ không webcam: biến chớp mắt thành **quyết định chiến thuật**, không phải xui rủi.
- **Vigil** (con robot chỉ di chuyển khi bạn chớp thật) và các mod "Weeping Angel": nỗi sợ đến từ việc **biết luật mà vẫn không tránh được**. Luật phải được dạy **trước** khi có nguy hiểm.
- Thiết kế kinh dị nói chung: dạy bằng **cho thấy** (show, don't tell). Cảnh báo trước (foreshadow), không có hậu quả, rồi mới đến thử thách thật, rồi mới đến hậu quả.

Nguồn: [Prima Games – How Blinking Works in Before Your Eyes](https://primagames.com/featured/how-blinking-works-your-eyes) · [Steam FAQ Before Your Eyes](https://steamcommunity.com/app/1082430/discussions/0/3166568651735052303) · [Game Developer – webcam-driven gameplay of Before Your Eyes](https://gamedeveloper.com/design/gone-before-you-blink-the-webcam-driven-gameplay-of-before-your-eyes) · [EarlyGame – Vigil](https://earlygame.com/news/gaming/this-new-horror-game-blinks-when-you-do) · [PCGamesN – Weeping Angels mod](https://www.pcgamesn.com/elden-ring/mod-weeping-angels/)

## 3. Ý tưởng: "Đừng Chớp Mắt", một cung truyện có mở – thân – kết

Nguyên tắc thiết kế (mọi gói việc phải tôn trọng):

1. **Không popup rồi biến mất.** Mọi thông tin đi theo chuỗi: *dấu hiệu → người chơi tự trải nghiệm → nhân vật tự nói ra điều vừa hiểu*.
2. **Người mới phải hiểu, người rành không thấy chán.** Lần đầu: dàn dựng đầy đủ, có nhịp. Lần sau: rút gọn (ít chữ hơn, vào việc nhanh hơn), người chơi có thể bỏ qua.
3. **Công bằng giữa có và không có webcam.** Hai chế độ phải chịu áp lực tương đương; không ai được lợi bằng cách che camera.
4. **Không làm hỏng gameplay hiện có.** Smilly, Marce, hệ thống stress, lưu game, Adafruit phải chạy y như cũ. Snatcher không được xuất hiện chồng lên sự kiện khác (dùng `AbnormalEventDirector.TryReserveExternalEncounter` như hiện tại).
5. **Giữ HUD sạch.** Các chỉ báo mắt chỉ hiện khi có ý nghĩa (khi Snatcher đang đe dọa, hoặc khi trạng thái camera thay đổi).

### 3.1 MỞ ĐẦU: "Chấm công khuôn mặt" và lời cảnh báo

**a) Chấm công khuôn mặt (lần đầu vào ca, ngày 1):** ngay khi ca đầu tiên bắt đầu, game tạm dừng và hiện một **máy chấm công** theo phong cách RetroUI:

1. "Nhìn vào camera để chấm công…". Khi thấy mặt: ✓ "Đã nhận diện".
2. "Chớp mắt 2 lần". Mỗi lần chớp thật: một ô ✓ sáng lên **và mí mắt khép trên màn hình đúng lúc người chơi chớp**. Đây là khoảnh khắc thần kỳ.
3. "Nhắm mắt 1 giây". ✓, rồi một dòng lạnh gáy: *"Ca đêm biết khi nào bạn nhắm mắt."*
4. **Lối ra luôn có sẵn:** nếu sau 8 giây không có camera hoặc không thấy mặt, hoặc người chơi bấm "Không có camera": *"Máy không nhận ra bạn. Dùng thẻ chấm công."* Chuyển sang **chế độ mô phỏng**, và chính bước 2–3 được chơi bằng phím: "Nhấn B để chớp", "Giữ B để nhắm". Người chơi học phím ngay trong lúc làm.
5. Nút "Bỏ qua" luôn hiện. Những ngày sau **không hiện lại**, trừ khi người chơi tự mở từ Cài đặt.

**b) Báo trước (ngày trước ngày Snatcher săn lần đầu, không có nguy hiểm):** Snatcher **đứng bất động** (tư thế `WA_Pose_00_Weep`) ở cuối hành lang. Khi người chơi quay đi rồi nhìn lại: **nó đã gần hơn**. Lần thứ hai: **biến mất**. Nhân vật tự nói: *"Lúc nãy… nó đâu có đứng ở đó."* → *"Nó chỉ di chuyển khi mình không nhìn."* Người chơi học luật cốt lõi **mà không bị phạt**. Chỉ xảy ra một lần mỗi lượt chơi.

### 3.2 THÂN BÀI: cuộc săn có mục tiêu rõ ràng

Kích hoạt tự nhiên (ngoài nút Adafruit vẫn giữ nguyên): từ ngày `firstHuntDay` (mặc định 2), tối đa **1 lần mỗi ngày**, khi ca đang chạy, người chơi đang cầm đèn pin, đường đi hợp lệ, và Director cho phép. Nếu chưa đủ điều kiện thì thử lại sau mỗi 20 giây trong khung giờ cho phép.

Các pha:

1. **Báo động** (giữ hiệu ứng nháy đèn pin hiện có): âm thanh rè, đèn hành lang tắt.
2. **Lộ diện (~2,5 s)**: Snatcher hiện ra, đứng im trong ánh đèn. Không cướp camera (tránh khó chịu). Độc thoại: lần đầu *"Nó… vừa động đậy?"*, *"Đừng rời mắt. Đừng chớp."*; lần sau chỉ một câu ngắn.
3. **Săn**. Mục tiêu hiện trên banner: **"Giữ đèn pin vào nó · Bật lại đèn hành lang (0/3)"**.
   - Bật lại công tắc đèn hành lang (`hallwayLights`, đã có 6 công tắc trong scene). Mỗi công tắc người chơi bật lại sẽ **không bị cuộc săn tắt đi nữa**.
   - Để bật công tắc thì phải **quay lưng hoặc quay đi**. Đó chính là thế lưỡng nan: nhìn nó để giữ an toàn, hay quay đi để tiến tới mục tiêu.
   - Đủ `switchesRequired` (mặc định 3) → thắng.
   - **Mắt**: webcam thì chớp thật; mô phỏng thì có **thanh mỏi mắt** (xem 3.4). Cả hai chế độ: mỗi lần chớp có **mí mắt khép trên màn hình** (chỉ trong lúc bị đe dọa), để người chơi thấy và hiểu ngay vì sao Snatcher vừa nhích lại gần.

### 3.3 KẾT: hậu quả và dư âm

- **Thoát được:** đèn hành lang sáng lại; Snatcher bị ánh sáng "đóng băng" ở tư thế cuối, rung nhẹ rồi biến mất qua một nhịp nháy đèn. Độc thoại *"…Nó đi rồi. Lần sau mình sẽ không may vậy đâu."* Giảm stress (mặc định −15). Lưu `snatcherSurvivals++`.
- **Bị bắt:** giữ nguyên đoạn giết hiện có, rồi ngất. Game ghi lại **nguyên nhân** (`BlinkedWhileClose` / `FlashlightOff` / `LookedAway`). Lần săn sau mở đầu bằng một câu gợi ý **theo đúng nguyên nhân** (ví dụ *"Lần trước mình đã chớp mắt khi nó chỉ còn cách vài bước…"*). Dạy lại bằng ký ức nhân vật, không dùng bảng hướng dẫn.
- **Báo cáo cuối ca** (panel cuối ngày có sẵn): thêm mục **"Đôi mắt ca đêm"**: số lần chớp trong ca, số lần chớp khi Snatcher đang săn, lần nhìn chằm chằm lâu nhất, chế độ (Webcam / Mô phỏng). Đây là chỗ nối khép kín DL → gameplay → IoT, và cũng là phần thưởng cảm xúc cho người chơi.

### 3.4 Hệ thống mắt: webcam và mô phỏng phối hợp mượt mà

- **Bộ điều phối `EyeStateArbiter`**: gộp các nguồn (Webcam, Mô phỏng, Bàn phím) và quyết định `EyesClosed` cuối cùng. `PlayerBlinkInput.EyesClosed` trở thành lớp vỏ gọi tới bộ điều phối, nên `WeepingAngelController` không phải đổi cách đọc.
- **Chế độ** (Cài đặt): `Tự động` (mặc định: webcam khi khỏe, ngược lại mô phỏng) / `Chỉ mô phỏng`.
- **Máy trạng thái** có độ trễ chống nhảy qua lại:
  - Đang thấy mặt → **Webcam**.
  - Mất mặt dưới `0,7 s` → giữ trạng thái trước (MediaPipe rớt khung).
  - Mất mặt lâu hơn, hoặc mất kết nối bridge quá `2 s` → **Mô phỏng**, kèm thông báo nhỏ có biểu tượng mắt *"Không thấy khuôn mặt — đang dùng chớp mắt mô phỏng (B)"*.
  - Thấy mặt ổn định lại `1,5 s` → quay về **Webcam**.
  - **Che camera = chuyển sang mô phỏng**, không còn bất tử, cũng không bị phạt oan.
- **Thanh mỏi mắt (chỉ ở chế độ mô phỏng, chỉ khi bị đe dọa)**: đầy dần khi mắt mở. Thời gian đầy phụ thuộc mức stress: Normal 7 s, Warning 5,5 s, Strong 4,5 s; mức "Dễ" ×1,3. Khi đầy → **chớp cưỡng bức 0,25 s**. Nhấn **B** = chớp chủ động, thanh về 0. Giữ B = nhắm mắt (như cũ), thanh cũng hồi.
- **Mức độ chớp mắt** (Cài đặt) để người mới hoặc người hay chớp không bị trừng phạt quá tay:

  | Mức | Bỏ qua lần nhắm ngắn hơn | Bước tối đa của Snatcher mỗi lần chớp |
  |---|---|---|
  | Thử thách | 0 s | không giới hạn |
  | **Bình thường** (mặc định) | 0,08 s | 2,0 m |
  | Dễ | 0,18 s | 1,0 m |

  Lý do: `huntSpeed = 9 m/s`, nên một cái chớp tự nhiên đã bằng gần 2 m.
- **Thống kê Adafruit** chỉ lấy chớp **thật** từ webcam (như hiện nay), không trộn chớp mô phỏng.

## 4. Quy tắc thi công chung (bắt buộc cho mọi worker)

1. **Làm trên branch hiện tại**, KHÔNG commit, KHÔNG đổi branch, KHÔNG stash, KHÔNG `git checkout -- …`.
2. **Chỉ sửa file mình sở hữu** (cột "Sở hữu" ở mục 5). Đọc thì đọc tùy ý. Cần đổi file của người khác thì ghi vào báo cáo.
3. **KHÔNG sửa** `.unity`, `.prefab`, `.asset`, `ProjectSettings/`, `Packages/`. Mọi thành phần mới phải **tự khởi tạo lúc chạy**: dùng `[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]` và `DontDestroyOnLoad`, hoặc `FindFirstObjectByType<T>()` để lấy tham chiếu. UI dựng bằng code: Canvas Screen Space Overlay, `sortingOrder` cao, font TMP mặc định như các UI khác.
4. **Không sửa** `DL/` (Python) và `Assets/AddressableAssetsData/_Project/Scripts/Integrations/Adafruit/AdafruitLightBridge.cs`, trừ gói được giao.
5. **Phong cách code:** `sealed class`, `[SerializeField] private`, namespace `NightShiftJanitor.*`, Unity 6 API (`FindFirstObjectByType`, `FindObjectsByType`). Mọi chữ hiển thị đều qua `NightShiftJanitor.Localization.GameLocalization.Pair("tiếng Việt", "English")`. Không `Debug.Log` rác trong `Update`.
6. **Thời gian:** logic gameplay dùng `Time.deltaTime`, tôn trọng pause (`DayBootstrapper.IsGameplayPaused`, `Time.timeScale`). Hiệu ứng mắt và UI dùng `Time.unscaledDeltaTime`.
7. **Kiểm tra biên dịch nhanh** (Unity Editor đang đóng; Unity tạo `*.csproj` liệt kê từng file):
   - Gói 0 (agent chính) **đã thêm sẵn mọi file mới vào csproj**. Worker **không** sửa `*.csproj`.
   - Lệnh build riêng cho worker N (tránh tranh thư mục):
     ```
     dotnet build Assembly-CSharp-Editor.csproj -nologo -v q -p:BaseIntermediateOutputPath=Temp/wN/obj/ -p:OutputPath=Temp/wN/bin/
     ```
   - Lỗi ở file của worker khác (đang viết dở) thì bỏ qua, chỉ báo lại. File của mình phải 0 lỗi.
8. **Test EditMode** (NUnit) cho logic thuần đặt trong thư mục `Editor/` cạnh code. Lớp logic thuần (không MonoBehaviour, thời gian truyền vào) để test được.
9. **Tương thích save:** chỉ **thêm** trường mới có giá trị mặc định an toàn. Save cũ phải load được.
10. Báo cáo cuối mỗi worker bằng **tiếng Việt** theo mẫu trong định nghĩa agent.

## 5. Hợp đồng code (gói 0 tạo trước, các worker dựa vào)

Thư mục mới: `Assets/_Project/Scripts/Gameplay/EyeInput/` (namespace `NightShiftJanitor.Gameplay.EyeInput`). Trong bảng gói việc, đường dẫn bắt đầu bằng `EyeInput/` nghĩa là `Assets/_Project/Scripts/Gameplay/EyeInput/`. UI mới nằm ở `Assets/_Project/Scripts/UI/EyeInput/` (namespace `NightShiftJanitor.UI`).

```csharp
// EyeInputContracts.cs  (Gói 0 tạo, sau đó KHÔNG ai đổi chữ ký; chỉ worker-1 được thêm thành viên mới)
namespace NightShiftJanitor.Gameplay.EyeInput
{
    public enum EyeInputMode { Auto = 0, SimulatedOnly = 1 }
    public enum EyeSourceKind { None = 0, Webcam = 1, Simulated = 2, Keyboard = 3 }
    public enum EyeTrackingStatus { Off = 0, Starting = 1, Tracking = 2, FaceLost = 3, Simulated = 4 }
    public enum BlinkLeniency { Challenge = 0, Normal = 1, Relaxed = 2 }

    public readonly struct BlinkEvent
    {
        public BlinkEvent(EyeSourceKind source, float closedSeconds, bool forced) { Source = source; ClosedSeconds = closedSeconds; Forced = forced; }
        public EyeSourceKind Source { get; }
        public float ClosedSeconds { get; }
        public bool Forced { get; }   // true = chớp cưỡng bức của chế độ mô phỏng
    }

    public interface IEyeStateSource
    {
        EyeSourceKind Kind { get; }
        bool IsAvailable { get; }
        bool EyesClosed { get; }
    }

    /// FILE RIÊNG: EyeInputSettings.cs (KHÔNG đặt trong EyeInputContracts.cs).
    /// Đọc/ghi PlayerPrefs. Gói 0 tạo bản chạy được với đúng chữ ký; worker-5 sở hữu và hoàn thiện.
    public static class EyeInputSettings
    {
        public const string ModeKey = "NSJ.EyeInput.Mode", CameraKey = "NSJ.EyeInput.Camera",
                            LeniencyKey = "NSJ.EyeInput.Leniency", CheckInDoneKey = "NSJ.EyeInput.CheckInDone";
        public static event System.Action Changed;
        public static EyeInputMode Mode { get; set; }        // mặc định Auto
        public static int CameraIndex { get; set; }          // mặc định 0
        public static BlinkLeniency Leniency { get; set; }   // mặc định Normal
        public static bool CheckInDone { get; set; }         // đã hoàn thành chấm công lần đầu
        public static float MinClosedSeconds(BlinkLeniency l);   // 0 / 0.08 / 0.18
        public static float MaxStepPerBlinkMeters(BlinkLeniency l); // 0 (= không giới hạn) / 2.0 / 1.0
    }
}
```

API công khai mà **worker-1** phải cung cấp trong `EyeStateArbiter.cs` (gói 0 tạo khung rỗng biên dịch được với đúng chữ ký):

```csharp
public sealed class EyeStateArbiter : MonoBehaviour
{
    public static EyeStateArbiter Instance { get; }
    public static bool EyesClosed { get; }               // kết quả cuối (sau leniency), gồm cả phím B
    public EyeTrackingStatus Status { get; }
    public EyeSourceKind ActiveSource { get; }             // Webcam hoặc Simulated (Keyboard chỉ cộng thêm)
    public bool ThreatActive { get; set; }                 // encounter bật/tắt; thanh mỏi mắt chỉ chạy khi true
    public float SimulatedStrain01 { get; }                // 0..1, do nguồn mô phỏng cung cấp
    public float SecondsSinceLastBlink { get; }
    public float CurrentStareSeconds { get; }              // thời gian mắt mở liên tục hiện tại
    public event System.Action<BlinkEvent> BlinkRegistered;          // phát khi mắt mở lại sau một lần nhắm được tính
    public event System.Action<EyeTrackingStatus> StatusChanged;
    public void RegisterSimulatedSource(ISimulatedEyeSource source);  // worker-2 gọi
}

public interface ISimulatedEyeSource : IEyeStateSource
{
    float Strain01 { get; }
    void SetThreatActive(bool active);
    void Tick(float unscaledDeltaTime, bool keyHeld);
    event System.Action<BlinkEvent> ForcedBlink;
}
```

API **worker-6** phải thêm trong `WeepingAngelEncounter.cs` (gói 0 thêm sẵn khung biên dịch được):

```csharp
public enum SnatcherPhase { Idle, Warning, Reveal, Hunt, Survived, Caught }
public enum SnatcherCatchCause { None, BlinkedWhileClose, FlashlightOff, LookedAway }
// trong WeepingAngelEncounter:
public SnatcherPhase Phase { get; }
public int SwitchesRestored { get; }
public int SwitchesRequired { get; }
public bool IsFirstHunt { get; }                       // chưa từng săn trong lượt chơi này
public SnatcherCatchCause LastCatchCause { get; }      // từ save, cho câu gợi ý
public WeepingAngelController Brain { get; }
public Transform SpawnAnchor { get; }
public event System.Action<SnatcherPhase> PhaseChanged;
```

Trường mới trong `RunSaveData` (chỉ **worker-6** sửa file này; gói 0 thêm sẵn):

```csharp
public bool snatcherForeshadowSeen;
public int snatcherHuntsStarted;
public int snatcherSurvivals;
public int snatcherLastHuntDay;
public int snatcherLastCatchCause;   // (int)SnatcherCatchCause
```

API **worker-4** phải cung cấp: `public static void ShiftEyeCheckIn.OpenFromSettings();` (gói 0 tạo khung rỗng).

## 6. Gói việc

| Gói | Ai | Sở hữu (chỉ người này được sửa) | Nội dung |
|---|---|---|---|
| 0 | **OpenCode chính** | `EyeInputContracts.cs`, mọi file khung, `*.csproj` (cục bộ, đã bị git ignore) | Tạo hợp đồng mục 5 + khung rỗng cho **mọi** file mới trong bảng này, thêm vào `Assembly-CSharp.csproj` hoặc `Assembly-CSharp-Editor.csproj` (file trong thư mục `Editor/`), build 0 lỗi, rồi mới phát 9 gói song song. |
| 1 | `worker-1` | `EyeInput/EyeStateArbiter.cs`, `EyeInput/EyeSourceStateMachine.cs` (logic thuần), `EyeInput/Editor/EyeSourceStateMachineTests.cs`, `Gameplay/Stress/PlayerBlinkInput.cs` | Bộ điều phối + máy trạng thái (mục 3.4: 0,7 s / 2 s / 1,5 s, che cam → mô phỏng, chế độ `SimulatedOnly`). Áp leniency: nhắm ngắn hơn `MinClosedSeconds` không được tính. Phím B gộp vào mọi chế độ. `PlayerBlinkInput.EyesClosed` trả về `EyeStateArbiter.EyesClosed` khi có Instance; giữ nguyên UDP, thống kê, overlay F9 (thêm hiển thị nguồn và trạng thái). Tự bootstrap. Test: mất mặt ngắn không đổi nguồn; mất >0,7 s → Simulated; ổn định 1,5 s → Webcam; mất kết nối 2 s → Simulated; `SimulatedOnly` không bao giờ dùng webcam; leniency lọc nhắm ngắn. |
| 2 | `worker-2` | `EyeInput/SimulatedBlinkSource.cs`, `EyeInput/BlinkStrainModel.cs` (logic thuần), `EyeInput/Editor/BlinkStrainModelTests.cs` | Thanh mỏi mắt (mục 3.4): chỉ tăng khi `ThreatActive` và mắt mở; thời gian đầy theo `StressSystem.CurrentLevel` (lấy bằng `FindFirstObjectByType<StressSystem>()`, null → Normal); Relaxed ×1,3; đầy → chớp cưỡng bức 0,25 s (`ForcedBlink`); nhấn B → về 0; giữ B → hồi. Đăng ký với `EyeStateArbiter.Instance.RegisterSimulatedSource`. Test thuần cho mọi quy tắc. |
| 3 | `worker-3` | `Assets/_Project/Scripts/UI/EyeInput/EyelidOverlay.cs`, `EyeStatusHud.cs`, `EyeStrainMeterUI.cs` | **Mí mắt**: hai dải đen trên/dưới, mép mềm (gradient), khép 70 ms / mở 110 ms. Hiện khi `EyesClosed` **và** (`ThreatActive` hoặc đang chấm công). Không che HUD khác quá mức cần thiết. **Biểu tượng mắt** góc trên phải: hiện khi `ThreatActive`, hoặc 3 s mỗi khi `StatusChanged`, kèm chữ ngắn song ngữ ("Webcam", "Mô phỏng (B)", "Không thấy mặt"). **Thanh mỏi mắt**: chỉ khi nguồn = Simulated và `ThreatActive`; đổi màu dần sang đỏ, rung nhẹ khi >0,85; lần đầu xuất hiện trong lượt chơi có một dòng gợi ý trong 4 s: "Mắt bạn đang mỏi — nhấn B để chớp chủ động lúc an toàn". UI tự bootstrap, dùng `unscaledDeltaTime`. |
| 4 | `worker-4` | `Assets/_Project/Scripts/UI/EyeInput/ShiftEyeCheckIn.cs` | "Chấm công khuôn mặt" (mục 3.1a): kích hoạt khi `DayBootstrapper.GameplaySessionStarted` và `!EyeInputSettings.CheckInDone`, hoặc qua `OpenFromSettings()`. Gọi `PauseGameplay()` khi mở và `ResumeGameplay()` khi đóng (chỉ khi gameplay đang chạy). Có các bước, ô ✓, đường rẽ sang mô phỏng sau 8 s hoặc khi bấm nút, nút Bỏ qua. Chỉ đếm chớp qua `BlinkRegistered`. Xong thì đặt `CheckInDone = true`. Ngày sau, nếu ở chế độ Auto mà vào ca không thấy mặt: chỉ một thông báo nhỏ 4 s (không mở panel). Phong cách RetroUI (đọc `docs/RetroUI/Design.md`). Chuột được mở khóa trong lúc panel hiện và khóa lại khi đóng, theo cách menu pause hiện có làm. |
| 5 | `worker-5` | `Assets/_Project/Scripts/Gameplay/EyeInput/EyeInputSettings.cs` (hiện thực hợp đồng), `Assets/AddressableAssetsData/_Project/Scripts/UI/MenuScreenController.cs`, `Assets/_Project/Scripts/Gameplay/Stress/BlinkBridgeLauncher.cs`; **được phép** sửa prefab/asset của menu **chỉ khi** generator có sẵn (`BuildLayoutForPrefabGeneration`) bắt buộc, và phải ghi rõ trong báo cáo | Cài đặt mắt: Chế độ (Tự động / Chỉ mô phỏng), Camera (0–3), Mức chớp mắt (Thử thách / Bình thường / Dễ), nút "Kiểm tra mắt" → `ShiftEyeCheckIn.OpenFromSettings()`. Mặc định / Áp dụng theo cơ chế có sẵn. Launcher: không chạy bridge khi `SimulatedOnly`; truyền `--camera N`; thêm `Restart()` gọi khi đổi camera hoặc chế độ; hoạt động cả khi đang Play. Nếu thêm control vào trang Settings mà buộc phải đổi prefab thì ưu tiên tạo control bằng code lúc runtime trong trang Controls (tìm qua `FindObject`). |
| 6 | `worker-6` | `Assets/_Project/Scripts/Gameplay/Stress/WeepingAngelEncounter.cs`, `Assets/AddressableAssetsData/_Project/Scripts/Save/RunSaveData.cs`, `Gameplay/Stress/Editor/WeepingAngelEncounterPhaseTests.cs` (nếu test được logic thuần) | Cung truyện (mục 3.2–3.3, phần logic): các pha `Idle → Warning → Reveal(2,5 s) → Hunt → Survived / Caught`, phát `PhaseChanged`; kích hoạt tự nhiên (`firstHuntDay` = 2, 1 lần/ngày, thử lại mỗi 20 s, đọc ngày qua `DayBootstrapper.CurrentDay`, chỉ khi ca `IN_PROGRESS`); giữ `SetCloudActive` cũ; mục tiêu bật lại `switchesRequired` = 3 công tắc (công tắc người chơi bật không bị tắt lại); thắng → Snatcher biến mất sau 1,5 s, giảm stress 15 qua `SetStress`, cập nhật save; thua → xác định `SnatcherCatchCause` (đèn pin tắt → FlashlightOff; nhắm/chớp trong 0,6 s trước khi bị bắt → BlinkedWhileClose; còn lại → LookedAway) và lưu. Bật `EyeStateArbiter.Instance.ThreatActive` chỉ trong pha Hunt (tắt ở mọi lối ra, kể cả `StopEncounter`/`OnDisable`). Đặt `Brain.maxStepPerBlink` theo `EyeInputSettings.MaxStepPerBlinkMeters(Leniency)` khi bắt đầu săn. Không phá tích hợp Adafruit/Director/save hiện tại. |
| 7 | `worker-7` | `Assets/_Project/Scripts/UI/SnatcherEncounterUI.cs` | Trình bày cho cung truyện: banner mục tiêu "Giữ đèn pin vào nó · Bật lại đèn hành lang (x/3)" trong Hunt; độc thoại qua `PlayerDialogueUI.Show` ở Reveal (lần đầu: 2 câu; lần sau: 1 câu; có `LastCatchCause` → câu gợi ý theo nguyên nhân), Survived (1–2 câu), Caught (không chữ). Âm thanh nhịp tim tùy chọn (`[SerializeField] AudioClip heartbeat`, null thì bỏ qua), tăng theo khoảng cách. Tự tìm `WeepingAngelEncounter` qua `FindFirstObjectByType`, đăng ký `PhaseChanged`. Kiểu chữ và cách ẩn hiện học theo `SmillyChaseUI`. |
| 8 | `worker-8` | `Assets/AddressableAssetsData/_Project/Models/Entity/snatcher-low-poly-horror-for-weeping-angel-mechanics/Unity/WeepingAngelController.cs`, `Assets/_Project/Scripts/Gameplay/Stress/SnatcherForeshadow.cs` | (a) Trong controller: thêm `public float maxStepPerBlink = 0f` (0 = không giới hạn). Khi Snatcher bắt đầu di chuyển vì không bị quan sát **do mắt nhắm** (đèn pin vẫn chiếu, vẫn trong khung hình), giới hạn quãng đường đi được trong lần nhắm đó ≤ `maxStepPerBlink`. Thêm `public bool IsInPlayerView()` (khung hình + không bị che, không cần đèn pin). Thêm `public void ShowStaticPose(string state)`. Không đổi hành vi khi `maxStepPerBlink = 0`. (b) `SnatcherForeshadow` (mục 3.1b): vào ngày `firstHuntDay - 1` (đọc từ encounter, tối thiểu ngày 1), khi `!run.snatcherForeshadowSeen`, ca đang chạy, không có sự kiện khác (`TryReserveExternalEncounter`); đặt Brain bất động gần `SpawnAnchor`, NavMeshAgent tắt; khi người chơi đã nhìn thấy rồi quay đi ≥1,2 s → dời gần hơn 4–6 m (vị trí hợp lệ trên NavMesh, không trong tầm nhìn); lần thứ hai → ẩn; độc thoại 2 câu; đặt cờ save (gọi qua API công khai của encounter nếu worker-6 cung cấp, hoặc ghi chú trong báo cáo); luôn release Director và trả Brain về trạng thái tắt. |
| 9 | `worker-9` | `Assets/AddressableAssetsData/_Project/Scripts/UI/EndOfDayPanel.cs`, `Assets/_Project/Scripts/Gameplay/EyeInput/EyeShiftStats.cs`, `Assets/AddressableAssetsData/_Project/Scripts/Integrations/Adafruit/AdafruitLightBridge.cs` (chỉ phần blink), `docs/plans/2026-11-10-snatcher-eye-arc-TEST.md` | `EyeShiftStats`: đếm theo ca (reset khi ca bắt đầu): tổng số chớp, số chớp trong Hunt, lần nhìn chằm chằm dài nhất trong Hunt, chế độ chiếm ưu thế; tự bootstrap, dùng `BlinkRegistered` và `PhaseChanged`. EndOfDayPanel: thêm mục "Đôi mắt ca đêm" (song ngữ), không phá bố cục cũ (tạo phần tử bằng code nếu cần). Adafruit: chỉ gửi blink khi nguồn là webcam (giữ hành vi cũ); thêm trạng thái `SIMULATED` cho feed `blink-cam-status` khi đang mô phỏng. Viết file TEST.md: kịch bản kiểm thử thủ công cho người chơi (có/không webcam, che cam, ngày 1 chấm công, ngày 1→2 báo trước, ngày 2 săn, thắng, thua, gợi ý, cài đặt, save/load giữa ca), mỗi kịch bản có bước và kết quả mong đợi. |

**Sau khi 9 gói xong, OpenCode chính (gói 10, tích hợp):**

1. Đọc 9 báo cáo, sửa lỗi ghép nối.
2. Build cả hai csproj, 0 lỗi.
3. Rà các mục "cần người khác làm" trong báo cáo.
4. Đối chiếu từng tiêu chí ở mục 7.
5. Gửi **một** báo cáo tiếng Việt cho Codex.

## 7. Tiêu chí nghiệm thu (Codex QA dùng)

1. `dotnet build Assembly-CSharp.csproj` và `Assembly-CSharp-Editor.csproj`: **0 lỗi**.
2. Unity batchmode (Unity Editor phải đóng; chỉ Codex chạy, một lần một):
   ```
   "C:/Program Files/Unity/Hub/Editor/6000.3.22f1/Editor/Unity.exe" -batchmode -nographics -projectPath "D:/DO_AN_TOT_NGHIEP/project/Night-Shift-Janitor" -runTests -testPlatform EditMode -testResults Temp/qa-editmode.xml -logFile Temp/qa-unity.log
   ```
   Không có lỗi biên dịch, mọi test EditMode (cũ và mới) đều qua.
3. `git status` / `git diff --stat`:
   - Không file `.unity`, `.prefab`, `.asset`, `ProjectSettings/`, `Packages/` nào bị đổi, trừ ngoại lệ gói 5 đã được ghi rõ lý do.
   - Không file `DL/` nào bị đổi.
   - Mỗi file chỉ do đúng chủ sở hữu sửa.
4. Đọc code đối chiếu mục 3 và 6:
   - Webcam ↔ mô phỏng có độ trễ đúng số.
   - Che cam → mô phỏng.
   - `ThreatActive` luôn được tắt ở mọi lối ra.
   - Pause được tôn trọng.
   - Save cũ không vỡ.
   - Mọi chữ hiển thị đều song ngữ.
   - Không có popup "hiện rồi biến mất" mà không có ngữ cảnh.
5. Smilly, Marce, Adafruit, Director không bị đổi hành vi (đọc diff các chỗ gọi).

Mẫu yêu cầu sửa của Codex (mỗi lỗi một mục): **Vấn đề**, **Vị trí** (`file:dòng`), **Cách giải quyết** (cụ thể, có thể kiểm chứng).

## 8. Ngoài phạm vi lần này (ghi lại cho sau)

- Đóng gói bridge Python cho bản build (PyInstaller) và chuyển `calibration.json` sang `%AppData%`.
- Chạy suy luận trong Unity (Inference Engine) để có thể lên mobile.
- Mô hình thời gian GRU cho bộ lọc chớp mắt.
