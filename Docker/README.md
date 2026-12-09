# Docker: lịch sử ca trực của game PC

Docker chạy 3 service lưu lại lịch sử các ca trực mà game PC gửi lên và hiển thị thống kê trên dashboard. Bản mobile chạy độc lập, không kết nối tới máy chủ này.

| Service | Image | Cổng | Vai trò |
|---|---|---|---|
| `mqtt` | eclipse-mosquitto 2.0 | 1883 (MQTT), 9001 (WebSocket) | Broker nhận sự kiện từ game PC |
| `db` | postgres 16 | không mở ra ngoài | Lưu các ca trực và sự kiện |
| `api` | Python 3.12 + FastAPI | 8080 | Ghi mọi message vào Postgres, có REST API và dashboard |

```
Game PC (ArSyncHost) ──MQTT──> Mosquitto :1883 ──> API (FastAPI) ── Postgres
                                                    └── Dashboard http://localhost:8080
```

## Chạy

Từ thư mục gốc của repo, chạy `cd Docker`. Trên mỗi máy triển khai, đặt `POSTGRES_PASSWORD` trong môi trường hoặc tạo file `.env` một lần bằng Python. Lệnh sau tạo mật khẩu ngẫu nhiên, giữ kín giá trị trên terminal và dừng nếu file đã tồn tại.

```sh
python -c "import secrets; from pathlib import Path; f = Path('.env').open('x', encoding='ascii'); f.write('POSTGRES_PASSWORD=' + secrets.token_urlsafe(32) + '\n'); f.close()"
```

**Database mới.** Chạy `docker compose up -d --build`. Postgres dùng mật khẩu này khi khởi tạo volume.

**Database đã có dữ liệu.** File `.env` cấu hình mật khẩu cho ứng dụng. Để cập nhật cả tài khoản `nsj` trong volume hiện có, chạy từ thư mục `Docker` trên máy đang giữ volume:

```sh
docker compose up -d db
docker compose exec db psql -U nsj -d nsj
```

Trong psql, gõ `\password nsj`, nhập mật khẩu mới đúng như trong `.env` ở cả hai lần nhắc, rồi gõ `\q`. Chạy `docker compose up -d --build` và kiểm tra `http://localhost:8080/api/health` trả về `"db": true`. Giữ volume `db-data` trong suốt quá trình đổi mật khẩu.

- Dashboard: http://localhost:8080
- Kiểm tra trạng thái: http://localhost:8080/api/health trả về `{"db": true, "mqtt": true}`
- Dừng: `docker compose down`. Thêm `-v` nếu muốn xoá luôn dữ liệu.

## Luồng hoạt động

1. Khi game PC vào ca, `ArSyncHost` tạo một mã ca gồm 6 ký tự, ví dụ `K7P2QX`, rồi kết nối tới broker ở `127.0.0.1:1883`.
2. Trong ca, game gửi sự kiện bắt đầu ca, mỗi lần nhặt đồ (khu, mã đồ vật) và kết thúc ca.
3. API ghi lại mọi sự kiện. Dashboard hiển thị số ca trực, ca đã kết thúc, số đồ đã nhặt, ngày cao nhất, thời lượng ca trung bình, các sự kiện mới nhất và số đồ nhặt theo từng khu vực.
4. Nếu Docker không chạy, game vẫn chơi bình thường, chỉ là không có lịch sử được ghi lại.

## Các topic MQTT

Mọi message đều là JSON và nằm dưới `nsj/s/<mã ca>/`.

| Topic | Retained | Nội dung |
|---|---|---|
| `state` | có | `{"day":3,"open":true,"hidden":["<id>",...]}` |
| `pc` | không | `{"type":"start","day":3}`, `{"type":"end"}`, `{"type":"pickup","area","trash"}` |

Có thể theo dõi trực tiếp các message:

```cmd
docker compose exec mqtt mosquitto_sub -v -t "nsj/#"
```

## REST API

| Endpoint | Nội dung |
|---|---|
| `GET /api/health` | Trạng thái kết nối tới Postgres và MQTT |
| `GET /api/stats` | Số ca, ca đã kết thúc, đồ đã nhặt, ngày cao nhất, thời lượng ca trung bình, thống kê theo khu vực |
| `GET /api/sessions?limit=20` | Các ca trực gần đây |
| `GET /api/sessions/{sid}` | Một ca trực và các sự kiện của nó |
| `GET /api/events?limit=30` | Các sự kiện mới nhất |

## Kiểm thử

Test EditMode `Assets/_Project/AR/Editor/ArSyncTests.cs` kiểm tra các message vẫn đúng sau khi chuyển qua JSON và đọc lại, và khi Docker đang chạy thì message được gửi, nhận qua broker thật.

Mã ca `test-*` dùng trong test không được ghi vào Postgres.

## Lưu ý

Broker cho phép kết nối không cần đăng nhập và không dùng TLS. Cấu hình này chỉ để demo trong mạng LAN, không được mở ra Internet.
