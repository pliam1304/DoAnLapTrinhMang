---
id: ma-tran-yeu-cau-va-qa
title: Ma trận yêu cầu, evidence và Q&A mạng
---

# Ma trận yêu cầu và Q&A

## 1. Giảng viên vs code vs evidence

| Nhóm | Yêu cầu/claim | Code hiện có | Evidence | Chưa đạt/giới hạn |
|---|---|---|---|---|
| F01 | Discovery máy trong LAN | UDP `DISCOVER`/`ANNOUNCE`, HMAC, broadcast helper | Source path + telemetry; chưa có dedicated discovery test | Chưa chứng minh tự nhận diện đa NIC/LAN; local simulator có direct loopback seed; key rỗng còn fail-open |
| F02 | Truyền ảnh màn hình | TCP framing, JPEG encoder, `LatestFrameSlot` | Packet/JPEG + loopback tests | Capture Windows thật chưa đạt; simulator không phải màn hình thật |
| F03 | Khóa/mở khóa | `RemoteControlExecutor`, LOCK/UNLOCK, fail-safe state | Executor/Agent tests | Chưa có OS hook thật; overlay/cờ RAM không phải khóa bàn phím thật |
| F04 | Alert + ACK | ALERT, `ALERT_READ`, telemetry | Agent/server/ACK tests | Popup/OS thật chưa được nghiệm thu trên máy đích |
| F05 | Shutdown/cancel | Countdown, cancellation, Safe Mode | Executor tests | Real shutdown bị tắt; không chạy trong demo/review |
| F06 | RBAC/API | Host/CoAdmin/Viewer, cookie, PIN/invite | HTTP auth matrix local | HTTP hiện plaintext; password/account hardening còn P3 |
| P2d2 | Retry/idempotency | Attempt, ledger, descriptor, reservation, T5 | `222/222`, targeted `25/25`, loopback | Không exactly-once qua crash/restart; chưa LAN |
| P3a | TLS/trust/fail-closed | Chưa triển khai; design draft | [P3a design](../05-dinh-huong-phat-trien/08-p3a-thiet-ke-trust-tls-fail-closed.md) | Chưa có cert/provisioning/phongmaytive tests |
| P4/P5 | OS thật, LAN 1/10/30 | Chưa đủ môi trường | `BLOCKED_ENV` | Cần máy Windows, quyền, NIC, firewall, topology, thời lượng |

Không dùng tỷ lệ phần trăm để thay evidence; mỗi dòng chỉ được gọi đạt trong phạm vi evidence ghi rõ.

## 2. Q&A tầng mạng

### UDP discovery khác TCP control thế nào?

UDP broadcast là kênh tìm Server/Agent và heartbeat announce; mất gói được chấp nhận, vì Agent còn announce định kỳ. TCP là kết nối có thứ tự để truyền packet control/JPEG và ACK. UDP source IP hiện chỉ là hint; P3a yêu cầu TLS identity làm cổng tin cậy cuối.

### Local simulator có chứng minh tự nhận diện bằng UDP không?

Không đủ để kết luận. Source có `DISCOVER`/`ANNOUNCE`, nhưng `WorkstationAgentInstance` preseed `127.0.0.1:tcpPort`, nên local Agent có thể nối TCP mà không cần nhận `DISCOVER`. Đây là fallback/demo behavior, không tự chứng minh UDP hỏng. Muốn nghiệm thu F01 phải dùng hai host cùng subnet, cùng `PHONGMAY_CLUSTER_KEY`, không truyền `--server`, mở firewall UDP `9999` và TCP `8888`, rồi lưu log/telemetry của announce và handshake.

### TCP framing giải quyết gì?

TCP là byte stream, không giữ ranh giới message. `PacketFramer` thêm magic, length, type và payload để xử lý fragmentation/coalescing và chặn payload vượt trần. Framing không tự mã hóa hoặc xác thực peer.

### JPEG backpressure xử lý ra sao?

Agent dùng `LatestFrameSlot` một phần tử: frame mới ghi đè frame cũ khi mạng chậm. Vì vậy độ trễ không tích lũy như queue vô hạn, nhưng frame có thể bị bỏ; đây là trade-off freshness vs completeness, chưa phải số đo P95 LAN.

### ACK “đã gửi” có phải “đã thực thi” không?

Không. `Sent` chỉ là write thành công lên socket. ACK hợp lệ phải qua ClientId/session/command/type/attempt; `Acknowledged` là Agent báo kết quả theo hợp đồng. Với OS thật, code hiện chưa chứng minh hook/capture/shutdown đã tác động đúng hệ điều hành.

### Retry có exactly-once không?

Không. `CommandId` giữ thao tác, `Attempt` chặn ACK cũ, Agent dedup giúp không thực thi lặp trong retention. Mất Agent/server hoặc hết dedup vẫn có thể cần thao tác mới; chỉ LOCK/UNLOCK/ALERT được retry theo policy, SHUTDOWN không retry.

### Heartbeat và reconnect làm gì?

Server PING/PONG đo liveness và đóng half-open; Agent reconnect khi connection kết thúc. Đây là phát hiện/vòng đời transport, không phải chứng minh máy đã áp dụng lệnh hoặc fail-safe OS hook.

### Fail-safe nghĩa là gì trong bản hiện tại?

Agent có đường hạ trạng thái khóa khi mất phiên theo timer/lifecycle. Registry Server có thể cần ACK/retry/state sync để biết snapshot mới; không nói “30 máy luôn mở khóa” nếu chưa có OS/LAN evidence.

### HMAC hiện tại có phải TLS/pinning không?

Không. HMAC chứng minh biết shared key cho trường đã ký; key rỗng hiện còn nhánh dev fail-open, payload/stream không được mã hóa. Fingerprint pinning nếu thêm cũng không tự định nghĩa identity; phải ràng buộc CA/SAN/EKU hoặc mapping ClientId–certificate và có rotation.

### Vì sao chưa gọi là LAN 30 máy?

`222/222` là test loopback trong một môi trường review. Simulator có thể dùng socket thật nhưng không tạo ra topology, NIC, firewall, loss, CPU và 30 OS Agent thật. Cần manifest môi trường và kế hoạch dừng trước benchmark.

### Nếu giảng viên hỏi “đã đạt yêu cầu chưa?”

Trả lời theo từng dòng ma trận: các đường protocol/API có evidence local; OS hook/capture thật, TLS production và LAN 30 máy chưa đạt hoặc chưa được đo. Không gộp thành một con số phần trăm.
