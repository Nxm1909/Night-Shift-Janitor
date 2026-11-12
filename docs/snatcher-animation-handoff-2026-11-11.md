# Trạng thái hiện tại: chỉ dùng dáng chạy mới

Theo yêu cầu tiếp theo của người dùng, đã cất pose và kill v2 vào stash `snatcher-v2-poses-and-kill-before-run-only-2026-11-11` (commit `60e62f2dfaedc27d61d937e431f2c808e0b9bd85`). Nội dung bên dưới là báo cáo lịch sử trước khi thu hẹp phạm vi.

- Giữ nguyên file `WA_Hunt_Loop.anim` mới.
- Phục hồi kill và 7 pose `.anim` đúng từng byte từ HEAD.
- Bị nhìn khi đang chạy: dừng NavMeshAgent và giữ nguyên thời gian Animator, không chuyển sang pose theo khoảng cách, không quay thân hay đẩy lùi vị trí. Khi không còn bị nhìn, tiếp tục từ khung hình đã dừng. Đầu vẫn có tính năng nhìn theo người chơi đã có trước đó.
- Kill quay về coroutine cũ, khoảng bắt 1 m theo bản cũ trong Git, không có bước lùi chuẩn bị kill mới. Scene dùng blackoutDelay 0,65 s như trước.
- Source `snatcher_run.js` chỉ chứa bộ sinh dáng chạy; `snatcher_anim.js` giữ dữ liệu pose/kill cũ và ghép vòng chạy mới khi bake. GLB/JSON đã được tạo lại theo tổ hợp này. Không chạy lại importer toàn bộ `.anim` để tránh thay đổi các file cũ đã phục hồi.
- Kiểm tra Unity CLI: recompile thành công; 7/7 WeepingAngelObservationTests Passed, bao gồm test lấy mẫu khung chạy 37%, freeze giữ thời gian/xương và resume được.
- Chưa commit.

---

# Hoàn thiện Snatcher — 11/11/2026

Claude dừng do hạn mức khi đang chỉnh tay và camera của hoạt ảnh mới. Nguồn v2 đã được viết nhưng chưa xuất vào bộ clip Unity đang dùng.

## Đã hoàn thiện

- Xuất 7 pose, vòng chạy 0,62 s và đòn kết liễu 3,2 s vào GLB, JSON và 9 `.anim`; giữ GUID/tên state.
- Sửa preview Blender: đặt FPS trước import, khớp thời gian lấy mẫu, bù ground offset cả model, near clip camera kill 0,05 m.
- Áp pose mở đầu trước khi kiểm tra khoảng trống camera. Đặt killStandDistance=1,575 trong controller và MainScene; khoảng bắt vẫn 0,8 m.
- Đổi blackoutDelay trong scene từ 0,65 xuống 0,04 s để tắt đen ngay sau cắn.
- Hủy chờ tự tiếp tục của Claude bằng Escape để tránh hai phiên sửa cùng phần này.

## Kiểm tra bằng Unity CLI

Editor 6000.3.22f1: `unity recompile` trả 0 lỗi/0 cảnh báo; WeepingAngelObservationTests đạt 6/6.

Chạy lại kiểm tra clip:
`unity command script run --file AgentScripts/ValidateSnatcherClips.cs --entry ValidateSnatcherClips.Main --json`

Kết quả: 9/9 clip có 660 đường cong thành phần/clip, mọi binding xương tồn tại. Lấy mẫu 61 thời điểm/clip không có NaN/Infinity. Vòng chạy lệch góc đầu–cuối 0 độ; các pose đứng không dịch đầu giữa các mẫu. Blender đã kết xuất các mốc túm cổ, nhấc, nghiêng và cắn.

Chưa kiểm tra trọn lượt chơi với NavMesh/ánh sáng. Không bật webcam. Chưa commit.

## Quan sát và đèn: báo cáo, chưa đổi luật

Code yêu cầu mở mắt, điểm cơ thể nằm trong camera, không bị che và nằm trong vùng hữu dụng của đèn pin. Vì vậy tắt đèn hoặc ngoài tầm đèn thì quái được di chuyển dù camera vẫn hướng về nó. Encounter còn tắt đèn hành lang trong lúc hoạt động.

SCP: Secret Laboratory có tiền lệ đèn pin giúp thấy SCP-173 trong blackout: https://en.scpslgame.com/index.php?title=Flashlight . Điều đó hỗ trợ cơ chế bóng tối làm mất quan sát, nhưng không có nghĩa mọi vùng ngoài đèn pin đều tối.

Đề xuất: nếu còn thấy rõ hình thể nhờ đèn môi trường thì quái nên đứng yên; chỉ nhìn về một vùng tối không rõ hình thể thì chưa đủ. Cần xác định nguồn sáng hợp lệ và kiểm tra che khuất. Bỏ hẳn điều kiện sáng sẽ cho phép khóa quái trong bóng tối. Đây là đề xuất chờ duyệt, chưa triển khai.

## SFX và MCP miễn phí

Có hướng dùng Audacity local với MCP cộng đồng. Audacity hỗ trợ Python qua `mod-script-pipe` để chọn đoạn, áp hiệu ứng, sắp xếp và xuất âm thanh: https://manual.audacityteam.org/man/scripting.html . Server https://github.com/tachyonshuggy/audacity-mcp có giấy phép MIT, hỗ trợ import/export, normalize, fade, noise reduction, macro và label. Tác giả ghi chưa kiểm chứng mọi phiên bản Audacity.

Cần dùng bản Audacity có `mod-script-pipe` và thử tương thích Windows. Chưa cài/kết nối MCP này, chưa tạo âm thanh. Hướng local không cần phí API âm thanh; phí agent hiện có là riêng. MCP biên tập âm thanh, không biến Audacity thành model text-to-audio. Có thể tạo âm bằng Foley tự thu hoặc nguồn có giấy phép phù hợp, rồi layer và xử lý pitch/EQ/reverb. Âm procedural cần được nghe thử để tránh giả.

Cue đề xuất: chân trái/phải theo pha chạm đất; tay vung 0,27; siết cổ 0,38; gắng sức 0,50; khớp cổ 1,15; bật cổ 1,95; lấy hơi 2,25; cắn 2,40; nghiến 2,56 và 2,84 dưới màn đen. Chưa gắn các cue này vào game.

## Cách thử

Mở MainScene, vào ca đang hoạt động, trang bị đèn pin và kích hoạt Weeping Angel bằng context menu encounter hoặc feed hiện có. Thử quay lưng/chớp mắt, quay lại ở xa–gần, di chuyển ngang khi quái đứng yên để xem đầu nhìn theo, rồi để bị bắt. Kiểm tra chân trượt, tay xuyên camera, bắt sát tường và thời điểm tắt đen. Không cần nối Animator thủ công.
