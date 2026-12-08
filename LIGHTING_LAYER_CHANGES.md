# Thay đổi Rendering Layers cho khu tầng 10

Unity 6000.3.22f1; URP 17.3.0. PC giữ Forward+ theo xác nhận của bạn; mobile giữ Forward. Không đổi render path.

## Thay đổi đã thực hiện

- PC_RPAsset và Mobile_RPAsset đều đã bật Rendering Layers từ trước; giữ bật. Trong Unity 6, tên Rendering Layers hiện được lưu ở ProjectSettings/TagManager.asset; không dùng Light Culling Mask để lọc ánh sáng.
- 13 vùng phòng và Hallway; giữ riêng các bit đã được dùng cho đèn đồ cầm, kill-fill, scare và bounce trần. Không tạo thêm layer bounce: component CeilingBounceLighting hiện bị tắt và vẫn giữ tắt.
- 153 đèn hiện có được gán mask; tổng số đèn được author trong scene vẫn là 197. Không thêm đèn mới.
- Không đổi Intensity, màu, Range hay Light.shadows của bất kỳ đèn có sẵn nào. Sáu đèn cabin giữ màu (1, 0.89, 0.69), Intensity 2.25, Range 8.5, Soft shadows.
- Renderer trong phòng nhận Default + Room_X; hành lang nhận Default + Hallway. Default được giữ để các đèn toàn cục và đèn pin tiếp tục hoạt động đúng.
- Tách phần hiển thị của 353 mesh dùng chung theo vùng/mặt nhìn thấy; giữ tọa độ, vật liệu, normal, tangent, UV, lightmap UV. Không sửa FBX gốc, collider hay vị trí đồ vật. Tổng diện tích tam giác sai khác tối đa 0.00012659% do số thực.
- Bản tối ưu tạo thêm 471 renderer con thay vì 703 của bản thử phân nhỏ hơn. Đồ nhỏ ưu tiên vùng theo tâm để giảm draw call; vách kính/cánh cửa và sàn/trần lớn vẫn tách theo phía.
- RoomLightingRegions cập nhật mask của nhân vật, xe, vật có Rigidbody sẵn có và đồ đang cầm khi qua vùng. Đèn pin cầm tay được phép chiếu mọi vùng, không đổi độ sáng đèn pin.
- CeilingBounceLighting hiện đang bị tắt trong scene và vẫn giữ tắt. Chỉ cập nhật code dự phòng: nếu sau này bật lại, Classroom Fill nhận mask của phòng nguồn, bounce hành lang dùng bit riêng; không đổi công thức cường độ/màu/Range. Kiểm tra đường chạy này chỉ bật tạm component trong Play Mode test, không bật trong scene. Không thêm nguồn sáng mới vào cấu hình hiện tại.
- Mobile_RPAsset: Additional Lights > Cast Shadows True → False; Per Object Limit giữ 4. PC giữ cấu hình shadow có sẵn. Không bật shadow bổ sung cho đèn phòng. Không có RP Asset console riêng trong project; khi tạo asset console cần bật Rendering Layers tương tự.

| Layer | Mask | Số đèn | Range cũ → mới (m) |
|---|---:|---:|---|
| Hallway | 2 | 67 | 8.5 → 8.5, 9.5 → 9.5, 10.9 → 10.9, 15.6 → 15.6 |
| Room_Bottom_A | 256 | 8 | 10.4 → 10.4 |
| Room_Bottom_B | 512 | 6 | 10.6 → 10.6 |
| Room_Computer | 1024 | 4 | 10.8 → 10.8 |
| Room_East_Lower | 2048 | 6 | 9.5 → 9.5 |
| Room_East_Middle | 4096 | 6 | 9.5 → 9.5 |
| Room_East_Upper | 8192 | 4 | 9.5 → 9.5 |
| Room_Laboratory | 16384 | 4 | 9.7 → 9.7 |
| Room_Middle_A | 32768 | 8 | 10.4 → 10.4 |
| Room_North_A | 65536 | 8 | 9.6 → 9.6 |
| Room_North_B | 131072 | 10 | 9.4 → 9.4 |
| Room_South_A | 262144 | 8 | 10.4 → 10.4 |
| Room_South_B | 524288 | 8 | 10.4 → 10.4 |
| Room_Restroom | 1048576 | 6 | 9 → 9 |

## Kết quả phòng thử nghiệm

Thử riêng Bottom_B trước khi nhân rộng. Dùng cùng hai góc camera 800×450, chỉ bật sáu đèn phòng Bottom_B, tắt ambient trong phép đo; tạm bỏ hiệu ứng VHS để nhiễu theo thời gian không làm sai so sánh. Mọi trạng thái đèn, ambient và renderer feature được khôi phục sau đo.

- Vùng sàn hành lang: độ sáng RGB trung bình 7.76974/255 → 0/255. Không còn đóng góp trực tiếp của sáu đèn phòng lên vùng sàn này.
- Trial trước khi nhân rộng: ảnh trong phòng 40.92289 → 40.65843/255; sai khác tuyệt đối trung bình 0.26583/255, khoảng 0.65% so với ảnh trước.
- Bản đầy đủ giảm renderer: ảnh trong phòng 40.92289 → 40.32161/255; sai khác tuyệt đối trung bình 0.60265/255, khoảng 1.47%. Khác biệt nằm ở các mép/khung nhỏ được ưu tiên phía hành lang, không do thay tham số đèn.
- Ảnh đối chiếu: Logs/layers-before-hall.png, Logs/layers-after-hall.png, Logs/layers-before-room.png, Logs/layers-after-room.png. Đây là ảnh đo cô lập nguồn sáng, không phải ảnh gameplay sau khi tắt đèn hành lang.
- Audit cấu hình/mesh: Logs/room-layers-final-audit.txt.

## Điểm cần lưu ý

- Nhìn qua cửa mở/kính vẫn thấy phần nội thất đang sáng là đúng; đó không phải ánh sáng chiếu lên mesh hành lang.
- Chưa thấy cần thêm shadow trong vùng thử. Chưa kiểm tra trực quan mọi góc và mọi trạng thái cửa của cả 13 vùng; nếu phát hiện một khung chung sáng lệch, ưu tiên chỉnh mask phía quan trọng hoặc tách mặt đó trước. Chỉ cân nhắc 1–2 shadow ở PC khi còn cần thiết, không tự bật trên mobile.
- Rendering Layers loại bỏ chi phí shadow đại trà nhưng các mesh tách làm tăng renderer/draw call. Chưa benchmark GPU/FPS trên thiết bị mobile/console thật. Giới hạn 4 đèn/object của mobile Forward vẫn có thể làm khác phân bố sáng so với PC Forward+; không tự giảm thêm giới hạn này.

## Hoàn tác và áp dụng lại

1. Thoát Play Mode, mở MainScene.
2. Menu **Tools > Night Shift Janitor > Lighting > Restore Before Layer Setup**.
3. Công cụ dùng **LightingLayerChanges.tsv** ở gốc project để khôi phục mask, mesh gốc, tên layer, setting RP và bỏ renderer/component nó đã thêm. Không xóa hay sửa file nhật ký nếu còn cần hoàn tác.
4. Áp dụng lại bằng **1 - Trial Bottom B**, kiểm tra ảnh, Restore, rồi **2 - Apply All Rooms**. Không chạy Apply chồng lên một journal đang tồn tại.

Công cụ: Assets/_Project/Scripts/Utilities/RoomLightLayerSetup.cs. Mesh hiển thị sinh ra: Assets/_Project/Models/Room Lighting Meshes.asset. Có thể giữ archive sau Restore; nó không được dùng khi scene đã khôi phục. Không xóa archive khi scene đang tham chiếu nó.

Nhật ký TSV có từng đèn theo đường dẫn hierarchy, mask cũ/mới, Range cũ/mới, màu, Intensity và shadow; từng renderer có GlobalObjectId và tham chiếu mesh gốc để khôi phục chính xác. Không có thao tác Git staging/commit/merge/push.

## Kiểm tra gameplay sau thay đổi

7 kiểm tra đạt: hai nhánh bảo vệ kéo người chơi (có xác nhận trạng thái Run); camera và SFX khi cutscene di chuyển; nhân vật/đèn pin qua Rendering Layers và hệ fill dự phòng; bỏ qua đoạn đi bộ rồi bảo vệ bấm nút ngoài cửa; toàn bộ chuyến bảo vệ lên tầng 10 rồi trở xuống; mở cửa lớp và hai câu thoại hướng tới công tắc. Chi tiết: Logs/guard-camera-lighting-final-results.json.

## Cập nhật độ nhìn rõ khi phòng tắt đèn

Theo phản hồi phòng tắt đèn quá tối, nâng ambient nền trong nhà; không đổi đèn phòng, đèn cabin, Range, màu hay Intensity của các đèn, không thêm shadow/light và không thay Rendering Layers.

| Trường trong LightingModeController | Cũ | Mới |
|---|---|---|
| Indoor Ambient | (0.04, 0.04, 0.05) | (0.15, 0.15, 0.17) |
| Indoor Ambient Off | (0.03, 0.03, 0.04) | (0.14, 0.14, 0.16) |

Cả hai mức nền được nâng vì khi đứng ngoài cửa, camera có thể chọn trạng thái sáng của hành lang trong khi nhìn vào phòng tắt đèn. Bật đèn vẫn tạo tương phản rõ. Reflection giữ 0.03; bounce vẫn tắt.

Kiểm tra Play Mode ở North_B, cùng vị trí và hướng nhìn, không dùng đèn pin: vùng bàn ghế tăng trung bình khoảng 2.97 → 16.08/255 khi đèn tắt; bật đèn đạt khoảng 52.13/255. Ảnh: Logs/dark-room-ambient-before.png, Logs/dark-room-ambient-after.png, Logs/dark-room-ambient-lit.png. Đây là phép đo tại một góc nhìn, không phải tỷ lệ tăng độ sáng của toàn bộ cảnh.

Để hoàn tác riêng điều chỉnh này, đặt lại hai trường màu về giá trị cũ trong bảng. Menu Restore Before Layer Setup khôi phục phân lớp ánh sáng; điều chỉnh ambient này độc lập với nhật ký Light Layers.
