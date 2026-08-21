# Cấu trúc thư mục Unity của Night Shift Janitor

Tài liệu này là nguồn tham chiếu cho cấu trúc `Assets/`. Agent phải đọc tài liệu này và kiểm tra cây thư mục thật trước khi tạo hoặc di chuyển folder, script, scene hay asset.

## Quy tắc bắt buộc

- Nội dung do team tự tạo phải nằm trong `Assets/_Project/`.
- Không tạo các thư mục project trùng ở cấp `Assets/`, đặc biệt là `Assets/Scripts/`, `Assets/Prefabs/`, `Assets/Materials/` hoặc `Assets/Scenes/`.
- Trước khi tạo folder mới, phải kiểm tra xem nhóm phù hợp đã tồn tại chưa và dùng lại nhóm đó.
- Nếu chưa rõ asset thuộc nhóm nào, Agent phải hỏi người dùng trước khi tạo folder.
- Ưu tiên di chuyển asset trong cửa sổ **Project** của Unity để giữ nguyên file `.meta` và GUID.
- Không di chuyển, sao chép hoặc xóa một Unity asset mà bỏ quên file `.meta` đi kèm.

## Cấu trúc chuẩn

```text
Assets/
├── _Project/                         # Toàn bộ nội dung do team tự tạo
│   ├── Animations/
│   ├── Audio/
│   │   ├── Music/
│   │   └── SFX/
│   ├── Fonts/
│   ├── Materials/
│   ├── Models/
│   ├── Prefabs/
│   │   ├── Characters/
│   │   ├── Environment/
│   │   └── UI/                       # Chỉ tạo khi có prefab UI
│   ├── Scenes/                       # Nơi đặt scene mới của project
│   ├── Scripts/
│   │   ├── Core/                     # Manager và hệ thống dùng chung
│   │   ├── Gameplay/                 # Player, enemy, combat, interaction
│   │   │   └── Stress/               # Runtime stress system, emitters và save bridge
│   │   ├── Save/                     # SaveManager, data và persistence
│   │   ├── UI/                       # HUD, menu và UI controller
│   │   └── Utilities/                # Helper và extension dùng chung
│   ├── Settings/                     # Preset và setting thuộc project
│   │   └── Stress/                   # SO settings, event definitions và cooldown groups
│   ├── Shaders/
│   └── Textures/
├── Plugins/                          # Tùy chọn: plugin/SDK cần đúng path này
└── ThirdParty/                       # Tùy chọn: asset bên thứ ba giữ nguyên cấu trúc
```

Không cần tạo trước các folder tùy chọn hoặc folder đang trống. Chỉ tạo chúng khi task thực sự cần và sau khi đã kiểm tra cây thư mục hiện tại.

## Kết quả kiểm tra hiện tại

Kiểm tra ngày 21/08/2026 cho thấy:

- `Assets/_Project/` đã có các nhóm chính: `Animations`, `Audio`, `Fonts`, `Materials`, `Models`, `Prefabs`, `Scripts`, `Settings`, `Shaders`, `Textures`.
- `Assets/_Project/Scripts/` đã có `Core`, `Gameplay`, `UI`, `Utilities`.
- Stress system nằm tại `Assets/_Project/Scripts/Gameplay/Stress/`; các ScriptableObject cấu hình nằm tại `Assets/_Project/Settings/Stress/`.
- Folder save đã được chuyển đúng sang `Assets/_Project/Scripts/Save/` và có đủ ba file:
  - `PlayerDataManager.cs`
  - `PlayerSaveData.cs`
  - `SaveManager.cs`
- `Assets/Scripts/` hiện đã rỗng; có thể xóa folder này trong Unity để xóa luôn `Assets/Scripts.meta`.
- `Assets/Scenes/SampleScene.unity`, `Assets/Settings/`, `Assets/TutorialInfo/`, `Assets/InputSystem_Actions.inputactions` và `Assets/Readme.asset` là nội dung template/legacy đang tồn tại ở root. Không tự ý di chuyển hoặc xóa chúng trong lúc sửa hệ thống save.
- `Assets/_Project/Scenes/`, `Assets/_Project/Prefabs/UI/`, `Assets/Plugins/` và `Assets/ThirdParty/` chưa tồn tại; đây không phải lỗi nếu project chưa cần dùng.

## Cách chuyển các file save về đúng chỗ

Nên thao tác trong Unity thay vì File Explorer:

1. Mở project và chờ Unity import/compile xong.
2. Trong cửa sổ **Project**, mở `Assets/Scripts/`.
3. Cắt cả folder `Save` rồi dán vào `Assets/_Project/Scripts/`, hoặc kéo thả folder vào vị trí đó.
4. Xác nhận đường dẫn mới là `Assets/_Project/Scripts/Save/` và ba file `.cs` vẫn có đủ.
5. Xóa folder `Assets/Scripts/` sau khi nó đã trống. Thao tác trong Unity sẽ xử lý cả `Assets/Scripts.meta`.
6. Chờ Unity compile lại, mở Console và sửa mọi compile error nếu có.
7. Chạy thử luồng tạo, ghi và đọc save để bảo đảm việc đổi đường dẫn không làm hỏng hệ thống.

Kết quả mong đợi:

```text
Assets/_Project/Scripts/Save/
├── PlayerDataManager.cs
├── PlayerSaveData.cs
└── SaveManager.cs
```

Phải di chuyển cả folder `Save`, không chỉ ba file `.cs`, để Unity giữ nguyên `Save.meta` và GUID của folder.

## Commit bản sửa bằng GitHub Desktop

Nhánh được kiểm tra hiện tại là `feature/player-save-data`, không phải `main`. Tiếp tục commit bản sửa trên nhánh này. Nếu GitHub Desktop đang hiển thị `main`, hãy dừng lại và chuyển sang `feature/player-save-data`; nếu nhánh đó không tồn tại trên máy, tạo một branch mới như `fix/move-save-under-project` trước khi commit.

1. Mở GitHub Desktop và chọn repository **Night-Shift-Janitor**.
2. Kiểm tra ô **Current branch** phải là `feature/player-save-data` hoặc một branch sửa lỗi riêng, tuyệt đối không phải `main`.
3. Sau khi di chuyển trong Unity, quay lại tab **Changes**.
4. Kiểm tra diff. GitHub Desktop có thể hiển thị file cũ bị xóa và file mới được thêm, hoặc nhận diện chúng là rename; cả hai cách hiển thị đều bình thường nếu nội dung không bị mất.
5. Chỉ chọn các thay đổi thuộc bản sửa này:
   - `Assets/Scripts.meta` và nội dung cũ dưới `Assets/Scripts/Save/` được xóa/di chuyển.
   - `Assets/_Project/Scripts/Save.meta` và các file save ở đường dẫn mới.
   - Thay đổi `.gitignore` nếu muốn lưu quy tắc không commit tài liệu Agent cho repository.
6. Bỏ chọn các thay đổi không liên quan nếu chúng không chủ ý thuộc commit này, ví dụ `.vscode/` hoặc `ProjectSettings/ShaderGraphSettings.asset`.
7. Nhập summary gợi ý: `Move save system under _Project and add structure rules`.
8. Chọn **Commit to feature/player-save-data** (hoặc tên branch sửa lỗi đang dùng).
9. Chọn **Push origin** hoặc **Publish branch**.
10. Dùng **Branch > Create Pull Request** để mở pull request vào `main`. Kiểm tra lại base là `main` và compare là branch vừa push trước khi tạo PR.

Không chọn **Commit to main** và không gộp trực tiếp vào `main` từ GitHub Desktop.

`AGENTS.md` và `PROJECT_STRUCTURE.md` là tài liệu local cho Agent, đã được `.gitignore` bỏ qua và không được đưa vào commit.
