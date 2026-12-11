# Log minh họa từng luồng trên macOS

Tại thư mục repo, chạy `bash scripts/demo-logs-macos.sh --open-terminals`.
Script khởi động **một Server** profile dev, bind loopback, 3 Agent mô phỏng và mở 7 cửa sổ Terminal đọc các nhóm log. macOS có thể hỏi quyền điều khiển Terminal. Nếu không muốn tự mở cửa sổ, chạy `bash scripts/demo-logs-macos.sh`; copy đường dẫn log được in ra rồi mở terminal riêng:

```sh
bash scripts/demo-logs-macos.sh view /duong/dan/log-duoc-in heartbeat
```

Thay `heartbeat` bằng nhóm cần xem:

| Nhóm | Quan sát |
|---|---|
| startup | Cấu hình cổng/profile, host sẵn sàng, bắt đầu dừng |
| discovery | UDP DISCOVER và phát hiện ANNOUNCE |
| connection | Kết nối TCP, TLS nếu chạy profile LAN; log tổng quát không xuất nội dung peer |
| heartbeat | PING gửi, PONG hợp lệ, probe ID, RTT, timeout đóng phiên |
| commands | Ghi packet lệnh, ACK nhận và kết quả kiểm attempt, retry/sự kiện điều khiển |
| stream | Tổng số frame JPEG đã nhận, tối đa một bản tổng kết mỗi 5 giây khi có frame |
| auth | Sự kiện xác thực tổng quát; không xuất username/token/password |

Mở Dashboard tại `http://127.0.0.1:5050`, gửi LOCK/UNLOCK hoặc ALERT cho máy mô phỏng và xem cửa sổ commands cùng heartbeat. Stream ghi số frame, không ghi ảnh. Write complete không phải lệnh đã tác động lên OS; ACK success cũng phải hiểu theo simulator/adapter hiện tại. Không có TLS event trong dev plaintext là bình thường. Loopback demo không chứng minh UDP hai host hay Windows thật.

PIN bị ẩn khỏi console khi bật demo logging. Nếu cần đăng nhập bằng PIN, cấu hình PIN riêng trước khi chạy; không đưa PIN lên màn hình chiếu. Log commands chỉ giữ metadata, detail và nội dung thông báo bị bỏ qua. Log UDP có thể có hostname/IP nên kiểm tra trước khi chia sẻ. Log là dữ liệu quan sát phía Server, không phải capture toàn bộ packet hay audit bảo mật đầy đủ.

Để bật log cho lần chạy Server khác, đặt `PHONGMAY_DEMO_LOG_DIR` tới thư mục riêng của tiến trình. Không dùng chung thư mục cho hai Server. Mỗi nhóm xoay file ở khoảng 2 MiB, giữ hai file cũ; hàng đợi tối đa 2048 bản ghi. Khi đầy, bỏ log và ghi số dropped ở startup để không chặn đường socket. Disk/permission lỗi sẽ tắt file logging và báo stderr; ứng dụng tiếp tục chạy.

Dừng Server bằng Ctrl+C ở terminal khởi chạy, sau đó Ctrl+C các cửa sổ tail. File nằm trong thư mục tạm do script in ra; giữ lại nếu cần minh chứng. Đây là hướng dẫn chạy, chưa phải bằng chứng đã mở GUI Terminal trong phiên phát triển.

## Kiểm chứng triển khai

Ngày 11/12/2026: build Server Debug thành công, 0 warning/error; `bash -n scripts/demo-logs-macos.sh` hợp lệ. Test `DemoLogWriterTests` và `TcpHeartbeatTests`: 6/6 pass (test runner cần quyền socket loopback ngoài sandbox). Test kiểm drain khi dừng, phân nhóm, loại control characters và không xuất ACK detail; heartbeat regression vẫn pass. Chưa chạy GUI tự mở Terminal hoặc benchmark tải file log trên 30 máy. Thay đổi hiện ở worktree, chưa commit/push.
