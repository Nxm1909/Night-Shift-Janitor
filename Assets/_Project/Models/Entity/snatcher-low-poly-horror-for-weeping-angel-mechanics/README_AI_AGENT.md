# Snatcher — Weeping Angel Animation Set (spec cho AI Agent / Unity)

> Cập nhật 13/11/2026 — **dáng đi rình kiểu Therizinosaurus (Tempus Triad)**, thay dáng chạy người cũ:
> - Hai loop cùng nhịp **1,3 s / chu kỳ** (2 bước), cùng pha chân: `WA_Hunt_Loop` (CALM: đứng cao gần thẳng, cổ dựng, đầu cúi nhìn xuống, tay dài rủ trước đùi, móng thõng, tay đung đưa trễ như con lắc) và `WA_Hunt_Feral` (FERAL: thân gập ~60°, cổ vươn, mặt khóa vào người chơi và nghiêng 27°, đầu giật lặt vặt, vai nhô, hai tay giơ ngang ngực vươn luân phiên, móng xòe co giật, gối khuỵu sâu, sải dài hơn).
> - State `WA_Hunt_Loop` trong controller giờ là **BlendTree 1D theo float `Menace`** (0 = calm, 1 = feral). `WeepingAngelController` tăng `Menace` khi tới gần (≤ 4 m = 1, ≥ 14 m = 0, smoothstep; lên hết trong 1,2 s, về lại trong 3,5 s) và **chỉ cập nhật khi đang di chuyển không bị nhìn**, nên lúc bị nhìn nó đóng băng đúng mức hung dữ của khoảnh khắc đó.
> - **Ảo giác chậm mà nhanh:** root vẫn chạy `huntSpeed` 9 m/s nhưng bước chân chỉ đi lùi 0,85–1,1 đơn vị model/s (thân "lướt" nhanh hơn chân ~2,2–2,9 lần): nhìn thấy nó bước chậm, nặng nề, nhưng khoảng cách rút ngắn rất nhanh.
> - Bake: `node source/build_run.js --json run.json && python source/json_to_unity_anim.py --json run.json --only WA_Hunt_Loop WA_Hunt_Feral`. Xem trước: `node source/build_run.js --glb run.glb --points points.json` rồi `blender -b -P source/render_preview.py -- run.glb out spec.json`.
> - Phân tích tham chiếu ở mục 8 cuối file.

> Cập nhật 11/11/2026: hiện chỉ dùng dáng chạy mới `WA_Hunt_Loop` (0,62 s). Pose và kill mới đã cất trong stash `snatcher-v2-poses-and-kill-before-run-only-2026-11-11`; các clip pose/kill đang dùng là bản cũ. Khi bị nhìn lúc đang chạy, Animator dừng đúng thời gian hiện tại, không nhảy sang pose theo khoảng cách; khi hết bị nhìn thì tiếp tục khung đó. Khoảng bắt là 1 m, kill cũ và blackoutDelay 0,65 s. Các mục mô tả cơ chế pose theo khoảng cách phía dưới là tài liệu lịch sử. Source `snatcher_run.js` giữ riêng bộ sinh dáng chạy để bake lại không đưa pose/kill mới vào.


Đưa cho AI Agent: **file này + `Snatcher_WeepingAngel.glb`** (hoặc `Snatcher.glb` gốc + `snatcher_weeping_angel_anim.json`). Mọi số liệu keyframe đều nằm trong GLB/JSON; tài liệu này mô tả ý đồ, quy ước và cách dựng lại.

## 1. Gói file

| File | Nội dung |
|---|---|
| `Snatcher_WeepingAngel.glb` | Model gốc (không đổi mesh/skin/texture) + clip `mixamo.com` gốc + 9 clip mới `WA_*`, 30 fps, LINEAR |
| `snatcher_weeping_angel_anim.json` | Cùng dữ liệu, dạng JsonUtility: `rest[]` (TRS nghỉ của 65 xương), `clips[].bones[]` (`rot` = xyzw phẳng theo frame, `pos` chỉ có ở Hips), `poseAuthoring` (giá trị gốc dùng để tạo pose) |
| `Unity/SnatcherAnimJsonImporter.cs` | Editor: tạo AnimatorController từ GLB, hoặc dựng `.anim` từ JSON cho bất kỳ bản import nào của rig (tự dò handedness + scale hông) |
| `Unity/WeepingAngelController.cs` | Runtime: kiểm tra bị nhìn (frustum + line-of-sight + nhắm mắt), đóng băng, chọn pose theo khoảng cách, săn bằng NavMeshAgent, kết liễu |
| `source/rig-math.js`, `source/snatcher_anim.js` | Code bake gốc (JS thuần), dùng khi cần chỉnh pose rồi bake lại |

## 2. Rig

- Mixamo, tiền tố `mixamorig:`, 65 joint, cha là node `Armature` (xoay +90° X, scale 0.01). Mesh `Mesh_0.001`, material `modddif_material_0.001`, texture `Chaser`.
- Model ở tỉ lệ gốc cao khoảng **1.0 unit**. Ngón chân nằm ở y ≈ **−0.064** so với gốc model (giống clip mixamo gốc). Trong game nên scale **×2.3–2.6** (bản mô phỏng dùng 2.4 với mắt người chơi ở 1.62 m), và đẩy model con lên `0.064 × scale` nếu muốn bàn chân chạm đúng y = 0 của root.
- Hướng mặt: +Z (glTF). Trái nhân vật: +X.

## 3. Danh sách clip

| Clip | Loại | Frame | Khi nào dùng | Mô tả tư thế |
|---|---|---|---|---|
| `WA_Pose_00_Weep` | freeze | 2 | Lần đầu thấy | Gù, cổ cúi 40°, hai bàn tay úp kín mặt, gối hơi chùng. Tưởng là tượng. |
| `WA_Pose_01_Lurk` | freeze | 2 | > 12 m | Hông đổ 12°, cột sống cong 52°, cổ ngửa lại để mặt nhìn tới, **đầu nghiêng 62°** như gãy cổ, tay phải thõng sâu hơn tay trái, vai phải nhô. |
| `WA_Pose_02_Crawl` | freeze | 2 | 8–12 m | Thân gần nằm ngang (hông 70°), gối bẻ ra ngoài 30–34° kiểu nhện, tay trái chống đất ngón xòe, **tay phải nhấc cao móng quặp**, đầu ngửa & nghiêng −38°. |
| `WA_Pose_03_Stalk` | freeze | 2 | 5–8 m | Ngồi thụp sâu, hông xoay 10°, **tay trái vươn thẳng tới móng xòe**, tay phải giương sau vai khuỷu gập 104°, đầu nghiêng −22°. |
| `WA_Pose_04_Charge` | freeze | 2 | 3–5 m | Giữa cú lao: thân đổ ~60°, gối trái nâng cao (đùi −122°), chân phải đạp sau, tay phải cào tới, tay trái quăng ra sau. |
| `WA_Pose_05_Lunge` | freeze | 2 | 1.5–3 m | Lơ lửng 0.2 m: thân gần ngang (hông 70°), ngực ưỡn, **hai tay vươn thẳng về camera**, mười ngón xòe 34°, chân duỗi sau. |
| `WA_Pose_06_Snatch` | freeze | 2 | < 1.5 m | Chồm vào, hai tay ngang mặt người chơi như sắp kẹp đầu, tay trái quặp mạnh, **đầu nghiêng 74°**, hông xoay 16°. |
| `WA_Hunt_Loop` | loop | 19 (0.6 s) | Chỉ khi KHÔNG bị nhìn | Charge → ChargePass → Charge (mirror) → ChargePass (mirror). Đầu giật liên tục: Head x=6·sin(3ωt), y=8·sin(5ωt+1), z=10·sin(4ωt+2), Neck z=5·sin(2ωt), ω=2π/0.6. Mọi frame đều đủ đáng sợ để đóng băng giữa chừng. |
| `WA_Kill_Snatch` | one-shot | 97 (3.2 s) | ≤ 1 m | 0.00 Stalk → 0.10 **Coil** → 0.24 Lunge → 0.38 **NeckGrab**: hai cổ tay ôm hai bên cổ người chơi, khuỷu luôn ở ngoài nên tay không bắt chéo → 0.95 **Lift**: nhấc bổng → 1.15–1.55 **LiftTilt**: đầu nghiêng **90°** nhìn ngắm → giữ tới 1.95 → 2.08 **giật về góc cũ** → 2.25 **BitePrep**: rút đầu ra sau, **miệng há hướng thẳng vào mắt người chơi** (cách 0.2 model ≈ 0.48 m) → 2.40 **Bite**: đầu phóng lên-tới, miệng đi trước (trục mặt chếch lên 25–30°), miệng chạm cách mắt 0.08 model ≈ 0.19 m, nên miệng há lấp đầy màn hình → 2.56 / 2.84 **BiteDown**: nghiến xuống 2 lần → lắc ngang kiểu chó 7 Hz (yaw ±18°, roll ±12°), miệng giữ nguyên trên mục tiêu → 3.2. Hai pose cắn được giải bằng IK theo **vị trí miệng + hướng mặt** (miệng = Head local (0, 3.5, 7); hướng mặt = Head local (0, −0.3, 1)), không theo đỉnh đầu, nên không còn giống cú cụng đầu. |

Event của clip kết liễu (có trong JSON `events`, và là giá trị mặc định trong controller): coil 0.10, lunge 0.24, **grab 0.38**, **lift 0.50**, **tilt 1.15**, **untilt 1.95**, biteprep 2.25, **bite 2.40** (tắt đen sau 0.04 s), chomp 2.56 / 2.84 (dùng cho âm thanh nghiến khi màn hình đã đen).

Clip pose có 2 key giống nhau (t = 0 và 1/30) để importer nào cũng nhận là clip hợp lệ.

## 4. Cơ chế Weeping Angel (logic cần cài)

1. **Bị nhìn = đóng băng tuyệt đối.** Bị nhìn khi có ít nhất một điểm (đầu, ngực, hông, 2 tay) nằm trong viewport (+ biên 8%) và không bị che (Linecast). Mắt nhắm, chớp mắt, mất điện đều tính là không nhìn.
2. **Chuyển tư thế không blend.** Ngay frame bắt đầu bị nhìn: `Animator.Play(pose,0,0)` → `Animator.Update(0)` → `Animator.speed = 0`. Người chơi chỉ thấy kết quả, không bao giờ thấy chuyển động.
3. **Leo thang theo khoảng cách**, không lặp pose liền kề (nếu trùng thì lùi/tiến 1 bậc). Mỗi lần bị nhìn lại, nó gần hơn và hung hơn.
4. **Đầu luôn hướng về người chơi**: tại lúc đóng băng, tính góc từ hướng mặt Head (+Z local) tới camera, giới hạn 75°, trọng số 0.85, cộng vào Head trong LateUpdate (cố định, không chuyển động khi đang bị nhìn).
5. **Không bị nhìn**: phát `WA_Hunt_Loop` từ thời điểm ngẫu nhiên, NavMeshAgent 9 m/s, gia tốc cực lớn, xoay theo vận tốc. Animator `cullingMode = AlwaysAnimate`.
6. **≤ 1 m**: `WA_Kill_Snatch`. Từ 0.38 s mắt người chơi = điểm giữa hai bàn tay nó + 0.13 m lên trên + 0.10 m về phía người chơi, nên camera bị nhấc bổng theo tay. Camera luôn **nhìn vào miệng** (`headBone.TransformPoint(mouthLocal)`) chứ không nhìn tâm đầu, nên lúc cắn người chơi thấy cái miệng há lao tới rồi tắt đen. Event: `onGrab`, `onLift`, `onHeadTilt`, `onHeadReturn`, `onBite`, `onBlackout`.
7. Event `onRepositioned` để phát stinger âm thanh mỗi lần nó "đã ở chỗ khác", `onStartHunting` để phát tiếng cào/bước chân.

## 5. Cài vào Unity (đường chính: GLB)

1. Cài **glTFast** (`com.unity.cloud.gltfast`) hoặc **UnityGLTF**. Kéo `Snatcher_WeepingAngel.glb` vào `Assets/Snatcher/`.
2. Import settings của GLB: **Animation = Mecanim** (glTFast mặc định là Legacy). Apply.
3. Chép `SnatcherAnimJsonImporter.cs` vào `Assets/Editor/`, chọn GLB → menu **Tools ▸ Snatcher ▸ Create Animator Controller From Selected GLB** → có `Snatcher_WeepingAngel.controller` (mỗi clip một state, tên = tên clip, không cần transition).
4. Tạo prefab: root rỗng có `NavMeshAgent` (radius 0.35, height 2.4) + `WeepingAngelController`; con là model GLB (scale 2.4, có `Animator` dùng controller trên, `Apply Root Motion` tắt).
5. Gán `playerCamera`, `player`, `headBone` = `mixamorig:Head`, `leftHand`/`rightHand` = `mixamorig:LeftHand`/`RightHand`, `sightPoints` = Head, Spine2, Hips, LeftHand, RightHand. Đặt `occluders` = layer tường/đồ vật.
6. Nối hệ thống chớp mắt / đèn chập chờn vào `playerEyesClosed`.

**Đường dự phòng (JSON):** nếu model đã chuyển sang FBX hoặc import bằng cách khác, mở **Tools ▸ Snatcher ▸ Build Clips From JSON**, chọn JSON + instance của model trong scene → script tự chọn cách lật trục (None / X / Z) bằng cách so rest pose, tự tính tỉ lệ vị trí Hips, rồi ghi các file `.anim` + controller.

## 6. Quy ước tạo pose (để AI Agent chỉnh hoặc tạo pose mới)

- Mỗi pose là tập **delta độ** cho từng xương, biểu diễn trong **không gian nhân vật ở rest pose** và áp kiểu FK (delta của một khớp áp như thể các khớp cha vẫn ở rest):
  - `x+`: đầu trên của xương ngả về TRƯỚC (thân cúi, tay đang thõng vung RA SAU, gối gập). Tay/đùi đưa ra trước dùng `x−`.
  - `y+`: xoay về phía TRÁI nhân vật.
  - `z+`: nghiêng đỉnh xương về phía PHẢI nhân vật (tay trái đang thõng dang ra ngoài). Đối xứng cho bên phải: `[x, −y, −z]`.
  - Giá trị thứ 4 (tùy chọn) là **pre-twist** quanh trục Y thế giới, tức trục dọc của chi đang thõng, áp trước tiên. Ở tay trái giá trị âm xoay lòng bàn tay vào trong (tay phải ngược dấu). Ở rest pose lòng bàn tay hướng ra trước; mọi pose với tay chia xoắn khoảng 35% cho `Arm`, 65% cho `ForeArm` để không vặn cổ tay.
  - Vai (`Shoulder`): `z+` nâng vai, `y−` đưa vai ra trước (tay trái). Tay đưa ngang/lên cao luôn kèm nâng 10–26° và đưa vai trước 14–26° để vai không bị bóp.
  - Cổ tay (`Hand`): `x−` gập về phía lòng bàn tay, `x+` ngửa ra sau. Tay vươn/chộp dùng `x+` 20–40° để móng chĩa về phía nạn nhân.
  - Thứ tự: twist → roll(z) → pitch(x) → yaw(y), trục cố định: `D = Ry · Rx · Rz · Ry(twist)`.
- Công thức ra quaternion local: `local = restLocal · inverse(restWorld) · D · restWorld`, với `restWorld` là hướng thế giới của xương ở rest (đã gồm Armature).
- Ngón tay dùng trục **local**: `[curl, 0, spread]` cho đốt 1, curl cho đốt 2–3; spread nhân hệ số Index 1, Middle 0.15, Ring −0.55, Pinky −1 (đảo dấu cho tay phải).
- **Ground lock** mỗi frame: tính FK, lấy điểm thấp nhất trong {ngón chân, gót (cổ chân − 0.04), bàn tay − 0.015, đầu ngón − 0.006, gối − 0.03, đầu − 0.06, ngực − 0.07}, dịch Hips theo Y để điểm đó chạm y = −0.064 (+ `air` cho pose bay).
- Hips: translation local gốc `(0, −1.56, −54.55)` (lấy từ clip mixamo), dịch thêm theo ground lock.
- Toàn bộ giá trị gốc của từng pose nằm trong `poseAuthoring` của JSON và trong `source/snatcher_anim.js`.

## 7. Gợi ý tinh chỉnh

- Muốn hung hơn: tăng `huntSpeed`, giảm khoảng `bandMax`, thêm pose vào `poseStates`.
- Muốn "công bằng" hơn: tăng `viewportMargin` (nhìn khóe mắt cũng làm nó đứng yên).
- Có thể tạo thêm pose bằng cách mirror (`Left↔Right`, `[x,−y,−z]`) để tăng đa dạng mà không cần animator.

## 8. Phân tích tham chiếu: Therizinosaurus trong Tempus Triad (13/11/2026)

Nguồn đã xem từng khung (tải bằng yt-dlp, tách khung bằng ffmpeg): Dino Guy "Surviving the Therizinosaurus!" (`2GkjE_26F-k`, đoạn 12:00–17:40) và P1Pike "The Only Game That Makes Dinosaurs Terrifying" (`1zQd0pB47WQ`, đoạn 3:55–7:35, có phân tích lý do nó đáng sợ).

- **Bản chất kẻ thù:** cũng là kiểu weeping angel (P1Pike 4:55). Đáng sợ vì vóc dáng gần giống người (cổ dài, móng dài nhưng đứng như một người cao lớn), mắt nhìn thẳng về phía trước kiểu thú săn, và nó lặng lẽ "theo dõi" chứ không lao vào như thú ăn thịt.
- **Ở xa / đứng nhìn:** gần thẳng đứng, cổ dựng thẳng, đầu cúi nhìn xuống người chơi, hai tay buông rủ trước thân, móng dài thõng tới gối. Chỉ lắc lư rất nhẹ.
- **Dáng đi:** bước chậm, nặng, có chủ ý: mỗi bước ~0,7–0,9 s; đi bằng mũi chân; đầu gần như trôi ngang (không nhún), thân lắc dưới đầu; tay rủ đung đưa trễ một nhịp như con lắc; đuôi cứng nằm ngang (Snatcher không có đuôi).
- **Khi tiếp cận (Dino Guy ~4:12–4:18, 6,5 s):** từ thẳng đứng gập dần về trước, cổ hạ xuống ~45° nhưng mặt vẫn hướng vào camera, hai tay nâng từ rủ lên vươn ngang ngực với móng xòe, đuôi nhấc lên cân bằng. Càng gần càng hung — đây là nguồn của blend `Menace`.
- **Ảo giác tốc độ:** chuyển động từng chi chậm, mềm, có độ trễ; nhưng khoảng cách tới người chơi rút ngắn nhanh hơn mắt chờ đợi. Ở đây làm bằng chu kỳ dài 1,3 s + root 9 m/s (thân lướt nhanh hơn bước).
