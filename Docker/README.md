# Docker: đồng bộ game PC và app AR

Docker chạy 3 service cho phép game PC và app AR trên điện thoại cùng chơi một ca trực:

| Service | Image | Cổng | Vai trò |
|---|---|---|---|
| `mqtt` | eclipse-mosquitto 2.0 | 1883 (MQTT), 9001 (WebSocket) | Broker trung gian giữa PC và điện thoại |
| `db` | postgres 16 | không mở ra ngoài | Lưu lịch sử các ca trực và sự kiện |
| `api` | Python 3.12 + FastAPI | 8080 | Ghi mọi message vào Postgres, có REST API và dashboard |

```
Game PC (ArSyncHost) ──MQTT──┐                    ┌── API (FastAPI) ── Postgres
                             ├── Mosquitto :1883 ─┤
App AR (ArPhoneSync) ──MQTT──┘                    └── Dashboard http://localhost:8080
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

**Mở cổng cho điện thoại.** Điện thoại và PC phải dùng chung một mạng Wi-Fi. Lần đầu chạy, cần mở cổng 1883 trên tường lửa Windows bằng cmd chạy quyền Administrator:

```cmd
netsh advfirewall firewall add rule name="NSJ MQTT 1883" dir=in action=allow protocol=TCP localport=1883
```

## Luồng hoạt động

1. Khi game PC vào ca, `ArSyncHost` tạo một mã ca gồm 6 ký tự, ví dụ `K7P2QX`, rồi kết nối tới broker ở `127.0.0.1:1883`.
2. Nếu kết nối được, mã QR trong map sẽ chứa thêm mã ca và địa chỉ LAN của PC: `nsj-ar://area?id=sanh-giua&v=1&s=K7P2QX&h=192.168.1.20%3A1883`.
   - Nếu Docker không chạy, mã QR giữ nguyên như cũ và điện thoại chơi riêng.
3. Điện thoại quét mã, kết nối tới broker theo `h` và nhận danh sách rác **đã biến mất** trên PC. Rác đã nhặt trên PC, hoặc lon không thuộc ca hôm nay, sẽ không hiện trên map AR.
4. Khi điện thoại dọn xong một bãi rác:
   - Lon đó biến mất trong game PC.
   - Nếu là lon soda thì được tính vào nhiệm vụ nhặt lon.
   - PC hiện thông báo "Điện thoại đã dọn một bãi rác ở ...".
5. Khi người chơi nhặt rác trên PC, bãi rác đó cũng biến mất trên map AR, ngay lúc đang chơi.
6. API ghi lại mọi sự kiện. Dashboard hiển thị:
   - số ca trực;
   - số rác dọn bằng AR và nhặt trên PC;
   - tỉ lệ dọn bằng cử chỉ tay so với bấm nút;
   - thống kê theo từng khu vực.

## Các topic MQTT

Mọi message đều là JSON và nằm dưới `nsj/s/<mã ca>/`.

| Topic | Bên gửi | Retained | Nội dung |
|---|---|---|---|
| `state` | PC | có | `{"day":3,"open":true,"hidden":["<id rác>",...]}` |
| `clean` | điện thoại | không | `{"area":"sanh-giua","trash":"<id>","via":"gesture","device":"<máy>"}` |
| `pc` | PC | không | `{"type":"start","day":3}`, `{"type":"end"}`, `{"type":"pickup","area","trash"}` |
| `phone/<máy>` | điện thoại | có | `{"online":true,"area":"..."}`. Khi điện thoại mất kết nối, last will gửi `{"online":false}` |

Có thể theo dõi trực tiếp các message:

```cmd
docker compose exec mqtt mosquitto_sub -v -t "nsj/#"
```

## REST API

| Endpoint | Nội dung |
|---|---|
| `GET /api/health` | Trạng thái kết nối tới Postgres và MQTT |
| `GET /api/stats` | Tổng số liệu và thống kê theo khu vực |
| `GET /api/sessions?limit=20` | Các ca trực gần đây |
| `GET /api/sessions/{sid}` | Một ca trực và các sự kiện của nó |
| `GET /api/events?limit=30` | Các sự kiện mới nhất |

## Kiểm thử

Test EditMode `Assets/_Project/AR/Editor/ArSyncTests.cs` kiểm tra:

- Mã QR online chứa đúng mã ca và địa chỉ máy chủ.
- Các message vẫn đúng sau khi chuyển qua JSON và đọc lại.
- Khi Docker đang chạy: điện thoại nhận được trạng thái retained, PC nhận được rác do điện thoại dọn, và điện thoại biết khi ca trực kết thúc. Test này chạy qua broker thật.

Mã ca `test-*` dùng trong test không được ghi vào Postgres.

## Lưu ý

Broker cho phép kết nối không cần đăng nhập và không dùng TLS. Cấu hình này chỉ để demo trong mạng LAN, không được mở ra Internet.
