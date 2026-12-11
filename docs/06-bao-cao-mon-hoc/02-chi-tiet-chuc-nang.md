# 2. Chi tiết chức năng và luồng xử lý

## 2.1. Quy ước dữ liệu chung

Mỗi command nên có `CommandId` duy nhất, `ClientId`, `Attempt`, `CommandType`, `RequireAck`, thời điểm tạo và deadline. `CommandId` nhận diện nghiệp vụ; `Attempt` nhận diện lần gửi. Ở tầng điều phối, server/agent còn phải gắn command với phiên TCP đang hoạt động (session nội bộ hoặc generation tương đương) để ACK của phiên cũ không làm thay đổi phiên mới; không mặc nhiên coi `SessionId` là một field wire nếu hợp đồng hiện tại chưa có field đó. Envelope/framer phải kiểm tra kích thước, loại packet và JSON/schema trước khi chuyển vào nghiệp vụ.

ACK tối thiểu gồm `Success`, `CommandType`, `CommandId` hoặc attempt tương ứng, chi tiết lỗi và snapshot trạng thái nếu có. ACK “đã nhận packet” khác ACK “adapter đã áp dụng”. Với ALERT, `ALERT_READ` chỉ nên phát sau kết quả hiển thị/đọc theo contract đã chọn.

## 2.2. UDP discovery

### Luồng thành công

1. Server gửi `UdpDiscoverMessage` (`DISCOVER`, server name, TCP/TLS port, security profile, timestamp và auth tag) đến broadcast port cấu hình.
2. Agent kiểm tra payload hợp lệ và trả `UdpAnnounceMessage` gồm type, client ID, hostname, OS description, IP, kích thước màn hình, `IsLocked`, `IsSimulated`, timestamp và auth tag. Không mô tả thêm capability/TCP-port field nếu contract chưa có.
3. Registry upsert theo ID; nếu IP thay đổi thì cập nhật endpoint.
4. Agent kết nối TCP để handshake và xác thực.

### Luồng lỗi

- Không nhận ANNOUNCE: hiển thị `unknown/offline`, tiếp tục chu kỳ sau.
- Trùng ID: không tạo hai máy; cần cảnh báo identity collision.
- Payload sai/ quá lớn: bỏ qua và ghi telemetry, không deserialize mù.
- UDP đến từ mạng không tin cậy: chỉ dùng làm hint; không cấp quyền điều khiển.

## 2.3. TCP handshake và heartbeat

Handshake hiện trao đổi client ID, hostname, OS description, username, IP, kích thước màn hình, simulated flag, timestamp và auth tag. Khi bật TLS, certificate chain, EKU và expected identity phải được kiểm tra trước khi publish registry. Heartbeat/PING-PONG đo liveness; watchdog đóng phiên khi quá timeout. Generation/session của socket là khái niệm điều phối nội bộ, không phải mặc nhiên là field trong `HandshakePayload` hay ACK. Server không giữ quyền điều khiển dựa trên một session đã hết hạn.

Ví dụ: máy A mất mạng sau ACK attempt 1. Server đánh dấu phiên cũ disconnected. Khi A kết nối lại, session mới được cấp; ACK attempt 1 đến muộn phải bị bỏ qua nếu không khớp session.

## 2.4. TCP JPEG

Agent capture theo chu kỳ, encode JPEG và gửi frame có độ dài/metadata. Framer đọc đủ một message trước khi parse. Server lưu frame mới nhất, cập nhật timestamp/bytes và bỏ frame cũ khi slot đầy.

Ước lượng minh họa: nếu 30 máy gửi 1 frame/s ở 100 KB/frame thì lưu lượng thô khoảng 3 MB/s trước overhead; ở 5 frame/s là khoảng 15 MB/s. Đây chỉ là phép tính quy hoạch, không phải số đo hay SLA. Giảm độ phân giải/tần số khi cần và không để queue tăng vô hạn.

## 2.5. LOCK/UNLOCK

```text
Dashboard -> authorization -> Server executor -> TCP command
                                          -> Agent session/attempt guard
                                          -> InputLockAdapter
                                          <- ACK success/failure + snapshot
```

- LOCK thành công: adapter báo applied, ACK success và snapshot `CurrentLocked=true`.
- LOCK thất bại: ACK failure, snapshot không được suy diễn thành locked.
- UNLOCK phải độc lập với việc LOCK trước đó có thành công hay không.
- Duplicate cùng command không chạy adapter lần hai nếu bản ghi đã completed.
- Khi session thay đổi, ACK từ session cũ bị loại bỏ.

Native Windows lock là mục tiêu triển khai; cần kiểm thử “khóa rồi khôi phục” trong máy disposable và phiên interactive. Fail-safe chỉ là cơ chế gọi mở khóa khi mất kết nối; trạng thái an toàn cuối cùng chỉ được xác nhận khi adapter native thực sự mở khóa thành công. Simulator chỉ chứng minh state machine.

## 2.6. SHUTDOWN/CANCEL_SHUTDOWN

Server kiểm tra role, safe mode và policy trước khi gửi. Agent kiểm tra một lần nữa, vì agent là trust boundary cuối. Với timeout, server hiển thị `unknown` hoặc `not confirmed`, không tự đổi thành success. SHUTDOWN luôn cần dedup/correlation; chỉ retry nếu policy của thao tác nguy hiểm cho phép một cách tường minh, còn không thì từ chối retry hoặc yêu cầu xác nhận lại. Không hứa exactly-once.

## 2.7. ALERT và dedup

Record trạng thái nên có `Running`, `CompletedSuccess`, `CompletedFailure`, `Expired` và failure detail. Với duplicate khi Running, chờ/replay kết quả theo policy; với duplicate Completed, replay đúng kết quả cũ. Adapter failure phải được lưu như terminal failure nếu contract không cho retry tự động. `RequireAck=false` nghĩa là không phát ACK đọc; nó không có nghĩa là bỏ qua authorization hoặc validation.

## 2.8. Retry, ACK và offline

Retry endpoint dùng quyết định tường minh: chỉ các family `LOCK`, `UNLOCK` và `ALERT` là retryable; policy hiện giới hạn tối đa 3 attempts, còn kiểm tra pending, horizon, fingerprint và cached final. Ledger/reservation phải giữ correlation để hai worker không gửi cùng một attempt ngoài ý muốn. Với agent offline hoặc không có descriptor hợp lệ, API phải trả outcome tương ứng (ví dụ missing/denied), không tự tạo trạng thái `queued` và không giả lập ACK thành công.

## 2.9. Auth và phân quyền

Ba role hiện có là `Host`, `CoAdmin` và `Viewer`: cả Host/CoAdmin được phát discovery thủ công và điều khiển LOCK/UNLOCK, ALERT, SHUTDOWN; Viewer xem dữ liệu nhưng bị từ chối các endpoint điều khiển. Chỉ Host quản lý/cấp/thu hồi tài khoản và QR. PIN/cookie/header là cơ chế đăng nhập của API; certificate identity và authorization mới là ranh giới bảo mật kênh. Log không ghi private key, secret hoặc nội dung nhạy cảm không cần thiết.

## 2.10. Ma trận acceptance thiết kế

| Chức năng | Thành công cần thấy | Thất bại cần thấy | Bằng chứng phù hợp |
|---|---|---|---|
| Discovery | registry upsert, không trùng | timeout/offline | packet/test + LAN run |
| JPEG | frame mới nhất hiển thị | malformed/timeout | integration + metrics |
| LOCK | ACK applied, state đúng | failed adapter | adapter test + Windows run |
| UNLOCK | state mở khóa | session cũ bị từ chối | lifecycle test |
| SHUTDOWN | policy + ACK rõ | safe-mode rejection | safe demo/Windows disposable |
| ALERT | display rồi ACK | duplicate/failure replay đúng | dedup test + native run |

## 2.11. Kịch bản demo an toàn

Trước demo, bật safe mode, dùng simulator hoặc máy thử, kiểm tra port và certificate test. Trình tự: mở server → cho 3–5 agent giả lập announce → chọn máy → xem JPEG → LOCK/UNLOCK → ALERT → ngắt một agent để trình bày offline/watchdog → kết nối lại. Nếu trình bày native Windows, phải nói rõ máy, quyền và recovery; không gọi loopback là LAN evidence.
