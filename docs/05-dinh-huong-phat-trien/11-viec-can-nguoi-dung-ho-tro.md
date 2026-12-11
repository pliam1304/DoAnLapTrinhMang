# Việc cần người dùng hỗ trợ để nghiệm thu

Cập nhật: 11/12/2026. Tài liệu này chỉ liệt kê những việc cần thiết bị, mạng hoặc thời điểm do người dùng sắp xếp. Không cần gửi secret hay mã nguồn qua chat.

## 1. Chuẩn bị máy Windows riêng cho P4

Chọn một máy Windows 10/11 dùng làm máy Agent thử nghiệm; không dùng máy đang làm việc hoặc máy có dữ liệu cần giữ. Cần phiên desktop người dùng đang đăng nhập để kiểm tra capture, popup và input. Cho biết:

- Phiên bản Windows (Settings → System → About), loại máy/VM và độ phân giải.
- Agent chạy trong phiên người dùng thường hay dưới service account; quyền admin có hay không.
- Máy có thể khôi phục/restart mà không ảnh hưởng công việc không.

Trong buổi kiểm tra, ban đầu chỉ chạy capture và popup. Khóa input cần có người trực tiếp cạnh máy và đường mở khóa dự phòng. Shutdown chỉ dry-run trước; chỉ thử đặt/hủy shutdown thật trên máy test riêng khi người dùng đã xác nhận buổi thử và đã lưu dữ liệu.

## 2. Chuẩn bị LAN cho P3/P5

Sắp xếp Server và Agent trên cùng LAN dây/broadcast domain. Cho biết số lượng khả dụng theo bậc:

| Bậc | Thiết bị tối thiểu | Mục tiêu |
|---|---:|---|
| UDP smoke | 2 máy | DISCOVER/ANNOUNCE qua broadcast và TCP TLS identity |
| Tải trung gian | 10 máy/VM | Kết nối, JPEG, lệnh/ACK, reconnect |
| Mục tiêu phòng | 30 máy/VM + Server | Kiểm tra ổn định và ghi số liệu 1/10/30 |

Thông tin cần chuẩn bị: LAN dây hay Wi‑Fi, cùng subnet/VLAN hay không, Server IP, số máy, cấu hình CPU/RAM/NIC, độ phân giải màn hình và có dashboard trên máy riêng hay cùng Server. Không gửi public IP hoặc sơ đồ mạng nhạy cảm nếu không cần.

## 3. Chốt khung thời gian đo

Báo trước một khoảng thời gian mà máy có thể chạy tải 10–20 phút cho mỗi bậc đo, không ảnh hưởng bài học/ứng dụng đang chạy. Nếu chỉ sắp xếp được một hoặc hai máy, vẫn có thể đóng UDP smoke nhưng P5 30 máy sẽ còn mở. Trong khung đó cần biết có thể bật log CPU/RAM/NIC và chạy Agent liên tục hay không.

## 4. Cấp chứng thư cho profile LAN

Nếu nhóm đã có CA lab, người phụ trách hạ tầng cấp certificate public/private riêng cho Server và mỗi Agent theo hướng dẫn [cấu hình bảo mật local/LAN](10-huong-dan-cau-hinh-bao-mat-local-lan.md). Private key và cluster key chỉ đặt trực tiếp trên máy test qua secret store/đường dẫn bảo vệ quyền truy cập; không gửi vào chat, không commit repo.

Nếu nhóm chưa có CA lab, chỉ cần báo “chưa có CA”; agent sẽ chuẩn bị hướng dẫn provision an toàn và giữ P3 LAN ở trạng thái chưa nghiệm thu cho tới khi có certificate. Người dùng không cần tự tạo cert bằng lệnh chưa được review.

## 5. Khi gửi kết quả cho agent

Chỉ cần phản hồi bằng cấu hình đã sắp được (Windows/version, số máy, loại mạng và khung giờ). Sau buổi thử gửi pass/fail theo từng bước và log đã loại PIN, key, certificate private, thông tin tài khoản và nội dung màn hình. Không gửi credential hoặc ảnh màn hình sinh viên.

## Việc người dùng không cần làm lúc này

- Không sửa source hoặc chạy lệnh shutdown/lock trên máy đang sử dụng.
- Không gửi `.env`, cluster key, password, private key hoặc token.
- Không cần chạy benchmark trên máy bận; chỉ chốt thời gian phù hợp.
- Không cần commit/push thay đổi workspace; phần đó được agent tiếp tục sau khi rà trạng thái Git và scope an toàn.
