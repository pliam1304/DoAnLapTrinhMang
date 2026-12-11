# Runbook log theo terminal

Tài liệu này dùng cho demo local trên macOS. Chỉ chạy một Server; các terminal còn lại chỉ đọc file log của cùng tiến trình.

## Khởi động

Từ thư mục gốc repository:

```bash
bash scripts/demo-logs-macos.sh --open-terminals
```

Script đặt profile `dev`, bind `127.0.0.1`, tạo ba Agent mô phỏng và tắt shutdown/capture thật. Terminal khởi chạy in ra `Log directory: ...`.

Nếu macOS không cho AppleScript mở Terminal, chạy Server ở một terminal:

```bash
bash scripts/demo-logs-macos.sh
```

Sau đó mở bảy terminal và chạy lệnh dưới đây, thay `/duong/dan/log` bằng đường dẫn được Server in ra:

```bash
bash scripts/demo-logs-macos.sh view /duong/dan/log startup
bash scripts/demo-logs-macos.sh view /duong/dan/log discovery
bash scripts/demo-logs-macos.sh view /duong/dan/log connection
bash scripts/demo-logs-macos.sh view /duong/dan/log heartbeat
bash scripts/demo-logs-macos.sh view /duong/dan/log commands
bash scripts/demo-logs-macos.sh view /duong/dan/log stream
bash scripts/demo-logs-macos.sh view /duong/dan/log auth
```

## Terminal nào xem thông tin nào

| Terminal | File | Sự kiện |
|---|---|---|
| 1 | `startup.log` | profile, bind address, port và host ready/stopping |
| 2 | `discovery.log` | UDP service, DISCOVER broadcast và ANNOUNCE |
| 3 | `connection.log` | TCP/TLS, handshake, session thay thế/đóng |
| 4 | `heartbeat.log` | PING, PONG, probe ID, RTT và timeout |
| 5 | `commands.log` | TX lệnh, ACK accepted/rejected, retry và điều khiển |
| 6 | `stream.log` | tổng frame JPEG định kỳ, không ghi ảnh/bytes |
| 7 | `auth.log` | đăng nhập/quyền tổng quát, không ghi secret |

Log có timestamp, PID và category. Mỗi nhóm xoay ở khoảng 2 MiB; hàng đợi tối đa 2048 dòng để log không chặn socket.

## Kịch bản kiểm tra

1. Khi Server chạy, `startup.log` có cấu hình và `Host started`; discovery/connection cho thấy dịch vụ bind.
2. Mở Dashboard `http://127.0.0.1:5050`. Agent mô phỏng xuất hiện; xem discovery và connection.
3. Mở JPEG của một máy. `stream.log` xuất hiện tổng frame sau khoảng 5 giây.
4. Gửi LOCK rồi UNLOCK. `commands.log` có TX và ACK; `heartbeat.log` vẫn có PING/PONG.
5. Gửi ALERT hoặc SHUTDOWN Safe Mode rồi CANCEL. Kiểm kết quả trong `commands.log`.
6. Dừng một Agent mô phỏng. Heartbeat có timeout hoặc session kết thúc; connection có session closed.
7. Dừng Server bằng `Ctrl+C`; `startup.log` có `Host stopping`, sau đó đóng các cửa sổ tail.

## Kiểm tra trước khi báo cáo

```bash
bash -n scripts/demo-logs-macos.sh
dotnet build src/QuanLyPhongMay.Server/QuanLyPhongMay.Server.csproj --no-restore --nologo
dotnet test tests/QuanLyPhongMay.Tests/QuanLyPhongMay.Tests.csproj --no-restore --nologo -m:1 -p:UseSharedCompilation=false --filter 'FullyQualifiedName~DemoLogWriterTests|FullyQualifiedName~TcpHeartbeatTests'
```

Ghi exit code, số test, commit và thư mục log. Log local không chứng minh UDP hai host, Windows native input/capture/alert, throughput 30 máy hoặc hosted CI.

## Xử lý lỗi

- Không có log: kiểm `PHONGMAY_DEMO_LOG_DIR`, quyền ghi và dung lượng đĩa.
- Không có PONG: xem `connection.log`, rồi kiểm port TCP và session.
- Không có frame summary: chọn máy online và chờ ít nhất 5 giây.
- Nhiều Server tranh cổng: dừng tiến trình cũ rồi chỉ chạy một Server.
- Khi chia sẻ log, xóa hostname/IP không cần thiết; không chia sẻ cluster key, PIN, cookie, invite token hoặc private key.
