# 3. Câu hỏi ôn tập và bảo vệ

Các câu trả lời dưới đây dùng kịch bản thiết kế hoàn thiện để luyện nói. Khi được hỏi về bằng chứng, cần phân biệt test local/simulator với chạy Windows native, LAN thật và hosted CI.

## 3.1. Câu hỏi và trả lời mẫu

1. **Vì sao dùng UDP discovery?**  Vì broadcast giúp tìm nhiều agent trong cùng subnet mà không phải nhập từng IP. UDP chỉ là cơ chế tìm kiếm, không phải kênh tin cậy.
2. **Vì sao điều khiển dùng TCP?**  TCP có thứ tự, kiểm soát mất gói và stream ổn định cho command/ACK/JPEG metadata; UDP không cung cấp các bảo đảm này.
3. **UDP có bảo mật không?**  Không tự có. ANNOUNCE chỉ là gợi ý; server phải xác thực handshake và quyền trước điều khiển.
4. **Vì sao không truyền JPEG bằng UDP?**  Ảnh lớn cần phân mảnh, dễ mất và khó tái lắp; TCP phù hợp hơn cho stream có framing.
5. **TCP ACK có nghĩa lệnh đã chạy chưa?**  ACK transport không đủ. ACK ứng dụng phải do agent phát sau khi adapter trả kết quả.
6. **Handshake có vai trò gì?**  Trao đổi protocol/client/capability và tạo session trước khi publish máy online.
7. **SessionId để làm gì?**  Chặn ACK hoặc command của kết nối cũ tác động lên kết nối mới.
8. **Attempt khác CommandId thế nào?**  CommandId là nghiệp vụ; Attempt là lần gửi/retry của nghiệp vụ đó.
9. **Có hứa exactly-once không?**  Không. Dedup giảm chạy lặp, nhưng timeout và side effect OS khiến hệ thống chỉ nên hứa kết quả có tương quan và policy rõ ràng.
10. **Dedup xử lý duplicate ALERT ra sao?**  Record Running/Completed được tra theo key; duplicate không tạo overlay lần hai và replay đúng success/failure đã lưu.
11. **Nếu adapter ALERT lỗi lần đầu?**  Lưu terminal failure hoặc trạng thái retry rõ ràng; duplicate không được đổi thành success giả.
12. **`RequireAck=false` nghĩa gì?**  Không gửi ACK theo contract; vẫn phải validate, authorize và xử lý command.
13. **LOCK thành công được xác định thế nào?**  Adapter báo applied và ACK success có snapshot locked; không suy ra chỉ vì đã gửi packet.
14. **Fail-safe của LOCK là gì?**  Khi adapter không khả dụng, báo lỗi và không tuyên bố đã khóa; khi mở khóa phải có đường khôi phục.
15. **Tại sao cần adapter?**  Tách state machine/test khỏi API Windows, cho phép simulator và native implementation có cùng contract.
16. **Simulator chứng minh được gì?**  Chứng minh protocol, state, dedup và correlation; không chứng minh hook input/popup/shutdown native.
17. **SHUTDOWN nguy hiểm ở điểm nào?**  Có side effect không dễ hoàn tác; cần role, confirmation, safe mode và test trên máy disposable.
18. **Nếu SHUTDOWN timeout?**  Hiển thị unknown/not confirmed, không tự báo thành công; không tự động retry vì retry policy hiện chỉ áp dụng LOCK/UNLOCK/ALERT. Nếu muốn retry SHUTDOWN, phải có policy và xác nhận nguy hiểm riêng.
19. **Heartbeat khác discovery?**  Discovery tìm endpoint; heartbeat đo liveness của phiên đã kết nối.
20. **Khi nào máy offline?**  Khi watchdog không nhận heartbeat/phiên bị đóng theo timeout; ngưỡng phải cấu hình, không dựa vào một packet mất.
21. **JPEG slot mới nhất có lợi gì?**  Bỏ frame cũ đang chờ khi UI chậm, giới hạn lượng frame tồn đọng và tránh queue tăng vô hạn. Nó không bảo đảm tổng network/display latency luôn bounded; độ trễ thực tế vẫn phụ thuộc capture, encode, mạng và lịch gửi.
22. **Framing TCP cần thiết không?**  Có. TCP là byte stream, nên phải có length/type hoặc protocol frame để biết ranh giới message.
23. **30 máy có chắc chạy được không?**  Đây là quy mô thiết kế minh họa; phải benchmark theo JPEG, FPS, switch và máy chủ trước khi cam kết.
24. **LAN khác loopback thế nào?**  LAN đi qua NIC, broadcast domain, firewall và certificate/network policy; loopback không chứng minh các điều đó.
25. **VLAN ảnh hưởng discovery ra sao?**  Broadcast thường không qua router/VLAN; cần relay, cấu hình subnet hoặc cơ chế discovery khác.
26. **TLS giải quyết gì?**  Mã hóa và xác thực peer nếu cấu hình đúng CA, EKU và expected identity; không thay thế authorization nghiệp vụ.
27. **Vì sao certificate identity quan trọng?**  Ngăn certificate hợp lệ nhưng sai máy/URI được đăng ký nhầm.
28. **Role viewer làm được gì?**  Xem danh sách, telemetry, JPEG theo policy; không gửi lệnh điều khiển.
29. **Nếu agent reconnect?**  Tạo generation/phiên socket nội bộ mới, xác thực lại và chỉ nhận command/ACK thuộc phiên mới; không nói rằng `SessionId` đã có sẵn trong mọi packet wire.
30. **Làm sao tránh ACK cũ cập nhật state mới?**  So khớp client, command, attempt và phiên/generation TCP nội bộ trước khi áp dụng; không khẳng định `SessionId` là field wire nếu protocol chưa định nghĩa nó.
31. **Retry có thể gây vấn đề gì?**  Duplicate side effect, ACK đến trễ hoặc hai worker cùng gửi; cần ledger/reservation và giới hạn retry.
32. **Tại sao không retry vô hạn?**  Gây tải, giữ lệnh stale và làm khó phân biệt máy chết với mạng chậm. Với SHUTDOWN, retry còn phải được policy cho phép tường minh vì có side effect nguy hiểm.
33. **Telemetry cần những gì?**  Online state, last heartbeat, frame timestamp/bytes, command result, latency và failure reason; tránh log secret.
34. **Khi packet sai schema thì sao?**  Reject/bỏ qua có log/metric; không deserialize mù hay làm process crash.
35. **Bằng chứng nào đủ cho native LOCK?**  Chạy Windows interactive trên máy disposable, chứng minh khóa, quan sát ACK, rồi khôi phục UNLOCK; unit test không đủ.
36. **Có thể nói full suite pass là Windows pass không?**  Không. Full suite local chỉ chứng minh các test đã chạy; Windows/LAN/native/hosted CI là các phạm vi khác.
37. **Alert hiển thị rồi mới ACK vì sao?**  Để ACK phản ánh kết quả nghiệp vụ mong muốn, không chỉ việc nhận packet.
38. **Nếu popup bị đóng ngay?**  Adapter phải định nghĩa rõ semantics: displayed, read, dismissed hoặc failed; dashboard không được gọi chung là “đã đọc”.
39. **Discovery trả lời giả thì sao?**  Không cấp quyền từ UDP; xác thực TCP identity và authorization trước command.
40. **Điểm mở rộng sau này?**  Relay discovery liên subnet, policy theo nhóm máy, adaptive JPEG, audit log và native adapter; mỗi mở rộng cần contract/test riêng.

## 3.2. Câu hỏi phản biện và cách trả lời

- **“Em có benchmark 30 máy chưa?”** — Trả lời đúng: chưa dùng con số minh họa làm benchmark; đây là sizing sơ bộ, cần đo với workload thật.
- **“Em đã chứng minh khóa bàn phím Windows chưa?”** — Nếu chưa có run Windows native: chưa; code/adapter contract và simulator chỉ là nền tảng, native validation còn là điều kiện nghiệm thu.
- **“Mất ACK thì server biết lệnh chạy chưa?”** — Không chắc chắn tuyệt đối; server giữ trạng thái unknown/retry theo policy và dùng dedup để hạn chế lặp.
- **“Tại sao không dùng HTTP cho mọi thứ?”** — HTTP/API phù hợp dashboard và quản trị; TCP session riêng phù hợp heartbeat, framing, JPEG và command hai chiều thời gian thực.
- **“Nếu server chết thì agent làm gì?”** — Agent watchdog dừng/giảm tác vụ phụ thuộc server, giữ fail-safe state và reconnect có backoff; không tự thực hiện lệnh stale.
- **“UDP và TCP có tự mã hóa dữ liệu không?”** — Không. UDP và TCP chỉ là transport; muốn bí mật/toàn vẹn/xác thực phải dùng TLS/mTLS hoặc cơ chế bảo mật phù hợp, kèm kiểm tra certificate/identity và authorization.
- **“Dùng AI trong đồ án thì trách nhiệm thuộc về ai?”** — AI chỉ hỗ trợ gợi ý, tổng hợp hoặc tạo bản nháp. Nhóm phải đọc source, kiểm tra logic, chạy test phù hợp, bảo vệ dữ liệu/secret và chịu trách nhiệm về quyết định, số liệu cũng như giới hạn đã công bố; không trích dẫn kết quả AI thay cho bằng chứng thực nghiệm.

## 3.3. Checklist trước bảo vệ

- Nói được sự khác nhau giữa discovery, handshake, command và ACK.
- Vẽ được đường đi của LOCK và ALERT, chỉ ra session/attempt/dedup.
- Phân biệt simulator, loopback, LAN thật, Windows native và hosted CI.
- Chuẩn bị kịch bản lỗi: agent offline, duplicate, timeout, certificate sai, payload sai.
- Không dùng các từ “đảm bảo tuyệt đối”, “exactly once” hoặc “đã kiểm thử Windows” nếu chưa có bằng chứng tương ứng.
