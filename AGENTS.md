# Project Guidelines & Git Workflow (Unity)

## 📋 Git Workflow Guidelines for Unity Developers

### 1. Thư mục làm việc & Nhánh (Branches)
- **Thư mục làm việc**: Làm việc trực tiếp trên thư mục dự án duy nhất trên máy local (không tạo thư mục mới mỗi ngày để tránh Unity re-import folder `Library/`).
- **Format tên nhánh**: `[TênDev/loại-công-việc-mô-tả]`
  - Ví dụ: `Hien/feature-player-movement`, `Hoa/fix-camera-collision`
- **Cách tạo nhánh từ `main` mới nhất**:
  ```bash
  git fetch origin
  git checkout main
  git pull origin main
  git checkout -b Hien/feature-name
  ```

### 2. Quy tắc Commit & Quản lý Asset Unity
- **File `.meta`**: BẮT BUỘC commit file `.meta` đi kèm mỗi khi tạo/đổi tên/di chuyển Script hoặc Asset mới.
- **Conventional Commits**:
  - `feat:` Tính năng mới
  - `fix:` Sửa lỗi
  - `refactor:` Tối ưu / cấu trúc lại code
  - `docs:` Cập nhật tài liệu
  - `style:` Format code
- **File rác**: Không commit các file tạm, file build, hoặc thư mục `Library/`, `Temp/`, `Logs/`, `UserSettings/`.

### 3. Cập nhật Code mới từ `main` trong khi dev
```bash
git status
git stash push -m "work in progress before main sync"
git fetch origin
git rebase origin/main
git stash pop
```
*Lưu ý conflict trên `.unity` (Scene) và `.prefab`: Hạn chế 2 dev cùng chỉnh sửa trên 1 file Scene chính.*

### 4. Push Code & Báo cáo
```bash
git status
git add .
git commit -m "feat: implement player movement controller"
git push -u origin Hien/feature-name
```
**Thông báo Zalo Group:**
```text
✅ Đã push code lên nhánh: [TênNhánh]
📝 Mô tả: [Mô tả ngắn gọn công việc]
🔗 Link PR: [Link Pull Request nếu có]
```

### 5. Quy trình Merge (Tech Manager)
- Project UAT/Production: Merge vào `Before_Main`.
- Project đang Dev: Merge trực tiếp vào `main`.
- Đảm bảo review code và test cẩn thận trước khi merge.
