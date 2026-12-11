# 1. Tổng quan chức năng hệ thống Quản lý phòng máy

## 1.1. Phạm vi báo cáo

Tài liệu này trình bày hệ thống theo **kịch bản thiết kế hoàn thiện**: các chức năng, luồng dữ liệu và nguyên tắc an toàn cần có để đáp ứng bài toán phòng máy khoảng 30 máy trạm. Đây là mô tả phục vụ báo cáo và bảo vệ, không thay thế bằng chứng chạy trên Windows thật, mạng LAN thật hay CI hosted. Các chức năng native Windows được ghi rõ là mục tiêu tích hợp nếu môi trường hiện tại chưa cung cấp adapter tương ứng.

## 1.2. Bài toán và mục tiêu

Giảng viên cần nhìn thấy danh sách máy trạm, xem màn hình, gửi lệnh điều khiển và nhận kết quả có tương quan. Hệ thống giải quyết bốn nhu cầu chính:

1. Tự động phát hiện máy trong cùng LAN bằng UDP broadcast.
2. Duy trì kênh TCP (có thể bọc TLS) để truyền lệnh, ACK, heartbeat và ảnh JPEG.
3. Điều khiển tập trung: LOCK, UNLOCK, SHUTDOWN/CANCEL_SHUTDOWN và ALERT.
4. Theo dõi trạng thái, lỗi, phiên kết nối và khả năng phục hồi khi mất mạng.

Mục tiêu hiệu năng 30 máy trong báo cáo là **ước lượng thiết kế minh họa**, không phải benchmark hay cam kết tuyệt đối. Năng lực thực tế phụ thuộc CPU, RAM, switch, Wi‑Fi, kích thước JPEG, tần số khung hình và chính sách retry.

## 1.3. Kiến trúc logic

```text
Dashboard/API
     |
Server: registry + authorization + command executor + telemetry
     | UDP discovery (broadcast)       | TCP control/JPEG (TLS tùy cấu hình)
     +-------------------------------+-------------------------------+
     |                               |                               |
 Agent máy 01                    Agent máy 02                    Agent máy N
 discovery + handshake           capture + ACK                    simulator/native adapter
```

- **Server** quản lý `WorkstationRegistry`, trạng thái online/offline, quyền người dùng, hàng đợi lệnh và kết quả.
- **Discovery** dùng UDP broadcast để server/agent tìm thấy nhau trong subnet; UDP không được dùng để mang ảnh hoặc lệnh có yêu cầu tin cậy.
- **Agent** gửi ANNOUNCE/heartbeat, mở TCP, nhận lệnh, chụp màn hình và gửi JPEG.
- **TCP control** là kênh có thứ tự cho handshake, lệnh, ACK, heartbeat và frame JPEG. TLS/mTLS và identity certificate bảo vệ trust boundary khi bật profile bảo mật.
- **Adapter OS** tách nghiệp vụ khỏi API Windows. Simulator/fake dùng cho local test; adapter native là mục tiêu triển khai thật.

## 1.4. Các chức năng cốt lõi

### F01 — UDP broadcast discovery

Server phát `UdpDiscoverMessage` theo chu kỳ (có TCP/TLS port đích, profile và timestamp). Agent phản hồi `UdpAnnounceMessage` bằng client ID, hostname, IP quan sát được, kích thước màn hình, trạng thái khóa và cờ simulated/native. ANNOUNCE hiện không tự mang một trường capability hay TCP port riêng; registry upsert theo client ID, không tạo bản ghi trùng. Khi quá thời gian không có heartbeat, máy chuyển offline.

Discovery chỉ giúp “biết máy ở đâu”; sau đó server phải xác thực handshake TCP. Không coi một UDP packet là bằng chứng máy đã được xác thực.

### F02 — TCP JPEG streaming

Sau handshake, agent gửi các frame JPEG theo slot mới nhất hoặc theo yêu cầu. Server cập nhật ảnh cuối cùng và metadata thời gian/bytes. Slot mới nhất giúp bỏ frame cũ khi người xem không theo kịp, tránh tích lũy hàng đợi vô hạn. JPEG là dữ liệu hình ảnh, không phải kênh điều khiển.

### F03 — LOCK/UNLOCK

Server gửi lệnh có `CommandId`, `Attempt`, `SessionId` và kỳ vọng ACK. Agent kiểm tra quyền/phiên, chuyển qua `InputLockAdapter`, rồi trả ACK thành công hoặc thất bại kèm chi tiết. Fail-safe nghĩa là khi adapter không khả dụng, hệ thống không giả vờ đã khóa; trạng thái hiển thị phải phản ánh lỗi.

Trong simulator, adapter có thể mô phỏng trạng thái. Trên Windows thật cần adapter dùng API native và phải kiểm thử trong phiên interactive có cơ chế khôi phục.

### F04 — SHUTDOWN/CANCEL_SHUTDOWN

SHUTDOWN là thao tác nguy hiểm nên mặc định cần quyền cao, xác nhận và safe mode. Adapter nhận lệnh chỉ sau khi kiểm tra policy. CANCEL_SHUTDOWN chỉ được coi là thành công khi agent xác nhận đã hủy được lịch tắt. Local demo nên tắt quyền shutdown thật và dùng simulator.

### F05 — ALERT

ALERT mang nội dung, thời hạn và yêu cầu ACK. Adapter hiển thị thông báo, sau đó executor mới phát ACK `ALERT_READ`/kết quả tương ứng. Dedup theo AlertId/CommandId ngăn duplicate tạo nhiều overlay. Nếu native adapter thất bại, ACK phải là thất bại; overlay giả lập không được trình bày như popup Windows native.

## 1.5. Luồng tổng quát

1. Server khởi động config port, security profile và registry.
2. UDP discovery tìm agent; agent phản hồi ANNOUNCE.
3. Server tạo/ cập nhật bản ghi, rồi agent mở TCP và gửi handshake.
4. Hai bên kiểm tra identity, capability và phiên; chỉ sau đó mới publish online.
5. Agent gửi heartbeat/JPEG; server cập nhật telemetry.
6. Người dùng gửi command; server ghi correlation fields, kiểm tra quyền, gửi TCP.
7. Agent kiểm tra session/attempt, chạy adapter, trả ACK.
8. Server cập nhật trạng thái theo ACK; timeout thì retry có giới hạn hoặc báo unknown/failure, không tự kết luận thành công.
9. Mất kết nối kích hoạt watchdog/offline transition; phiên cũ không được phép điều khiển phiên mới.

## 1.6. Phân loại cốt lõi và cải tiến

| Nhóm | Nội dung | Ý nghĩa |
|---|---|---|
| Cốt lõi môn học | UDP discovery, TCP control, JPEG, registry, ACK | Đáp ứng bài toán quản lý máy qua mạng |
| An toàn bắt buộc | quyền, identity, TLS/mTLS khi triển khai, fail-closed | Ngăn máy lạ/lệnh không rõ nguồn |
| Cải tiến chất lượng | retry có giới hạn, dedup, heartbeat/watchdog, telemetry | Tăng khả năng phục hồi và quan sát |
| Cải tiến native | khóa input, popup, shutdown thật | Phụ thuộc Windows, quyền và interactive session |
| Demo/giảng dạy | simulator, QR/account, dashboard | Giúp trình bày ổn định nhưng không thay thế LAN/native evidence |

## 1.7. Giới hạn cần nói khi bảo vệ

- UDP broadcast không đi qua mọi router/VLAN; khác subnet cần relay hoặc cấu hình server rõ ràng.
- TCP bảo đảm thứ tự byte, không tự bảo đảm command đã được thực thi; ACK ứng dụng mới mang ý nghĩa đó.
- Retry có thể tạo lại request sau timeout; dedup giảm tác động nhưng không nên hứa exactly-once cho thao tác OS.
- “Online” là trạng thái theo heartbeat/phiên, không phải cam kết máy đang hoạt động bình thường.
- Local loopback/simulator chứng minh logic ứng dụng, không chứng minh discovery LAN, firewall, chứng thư hay native Windows.
