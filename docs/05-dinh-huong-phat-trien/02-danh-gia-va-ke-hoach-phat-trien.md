---
id: danh-gia-va-ke-hoach-phat-trien
title: Đánh giá và kế hoạch phát triển tầng mạng
---

# Đánh giá bàn giao và kế hoạch phát triển QuanLyPhongMay

Ngày: 06/12/2026. Mốc code: `1a81fddfae905e029987b011052a56babbed1313`.

Tài liệu này là **đánh giá và đề xuất**, chưa phải kết quả triển khai. Đầu vào là [khảo sát WB-01](01-khao-sat-hien-trang-workbuddy.md), tài liệu bàn giao và đối chiếu trực tiếp các đường đi UDP discovery, TCP session, framing, ACK, capture và executor. Kết quả 34/34 unit test do WorkBuddy báo cáo; Codex không chạy lại test trong lượt biên tập tài liệu này. Chưa nghiệm thu mạng LAN hoặc máy Windows thật.

## 1. Kết luận và phạm vi

QuanLyPhongMay có nền tảng phù hợp môn Lập trình mạng: UDP tìm máy, Agent chủ động kết nối TCP, đóng khung nhị phân, JPEG, khóa ghi và hàng đợi giữ frame mới nhất. Nên tiếp tục trên cấu trúc này. Chưa đủ cơ sở gọi đây là sản phẩm hoàn thiện cho phòng 30 máy: một số hành vi OS là mô phỏng, trạng thái điều khiển chưa đáng tin khi mất mạng và thiếu kiểm thử tích hợp/tải.

Chọn bài toán một phòng máy, một server quản lý, khoảng 30 Agent, ưu tiên LAN dây trong cùng broadcast domain. Windows là **nền tảng nghiệm thu đề xuất**, cần xác nhận với cấu hình phòng thực tế trước khi triển khai; không suy ra từ máy phát triển macOS. Không mặc định có quyền sửa cấu hình VLAN/AP của trường.

| Nhóm | Nội dung | Cách đưa vào báo cáo môn học |
|---|---|---|
| Bắt buộc theo giảng viên | UDP Broadcast tự nhận diện; ảnh màn hình nén JPEG qua TCP thời gian thực; khóa chuột/bàn phím; tắt máy; thông báo khẩn | Phải có minh chứng tác động thật trên nền tảng công bố hỗ trợ |
| Mục tiêu bổ sung của người dùng | Một phòng LAN khoảng 30 máy; ổn định, dễ vận hành | Đo tải và chịu lỗi trên cấu hình ghi rõ |
| Cải tiến kỹ thuật để hoàn thiện | Timeout, xác thực phiên, ACK đúng nghĩa, reconnect, fail-safe, kiểm thử | Ghi là đề xuất cải tiến triển khai, không gán cho đề bài giảng viên |
| Định hướng nâng cao | Nhiều phòng/VLAN, truyền file, phát màn hình giáo viên, quản lý ứng dụng/web, thi cử, đa nền tảng | Để riêng sau khi nghiệm thu lõi; chưa triển khai trong phiên này |

## 2. Hiện trạng đã đối chiếu

Đường dẫn code dưới đây tính từ gốc repository; số dòng gắn với commit nêu trên.

| Hạng mục | Bằng chứng | Kết luận |
|---|---|---|
| Framing | `src/QuanLyPhongMay.Common/Protocol/PacketFramer.cs:47`: magic, độ dài, đọc đủ byte | Giữ lại; bổ sung timeout, giới hạn theo loại và trạng thái phiên |
| Stream | `src/QuanLyPhongMay.Agent/TcpClient/TcpClientAgent.cs:163`, `LatestFrameSlot.cs` | Có producer/sender và bỏ frame cũ; chưa chứng minh độ trễ tại 30 máy |
| Capture thật | `src/QuanLyPhongMay.Agent/Capture/ScreenCaptureService.cs:42,68` | Nhánh thật chỉ macOS khi cấu hình cho phép; còn có fallback ảnh dựng. Windows chưa có capture thật ở đường đi này |
| Khóa và thông báo | `src/QuanLyPhongMay.Agent/Control/RemoteControlExecutor.cs:58,91` | Khóa đổi cờ; thông báo đợi rồi gửi ACK đọc. Chưa có tác động input/UI thật |
| Tắt máy | cùng tệp `:143,225` | Có nhánh gọi Windows shutdown; không thu kết quả OS. Hết countdown không chứng minh đã tắt nguồn |
| Xác thực | `src/QuanLyPhongMay.Common/Security/PacketAuthHelper.cs:31` | Khóa rỗng bỏ kiểm tra; HMAC handshake không bảo vệ toàn bộ dữ liệu TCP |
| ACK | `src/QuanLyPhongMay.Server/TcpServer/ClientSession.cs:136` | Chưa buộc handshake trước ACK, chưa ràng buộc ClientId và lệnh chờ |
| Phát lệnh | `src/QuanLyPhongMay.Server/TcpServer/TcpControlServer.cs:215` | Tuần tự; write thiếu deadline riêng, có nguy cơ giữ các máy sau khi buffer đầy |
| Phiên | cùng tệp `:75,80`; `ClientSession.cs:44` | Ghi đè phiên và xóa theo ClientId; phiên cũ có thể xóa phiên mới khi kết thúc |
| Fail-safe | `src/QuanLyPhongMay.Agent/TcpClient/TcpClientAgent.cs:138` | Kiểm trong finally, không phải watchdog độc lập; chưa bảo đảm hạn 30 giây |
| Trạng thái | `src/QuanLyPhongMay.Server/State/WorkstationRegistry.cs:37,93` | Online gộp discovery với điều khiển; update UDP bỏ trạng thái khóa |

Mức ưu tiên: **P0** trước khi bật điều khiển OS thật (xác thực, ACK trung thực, cơ chế thoát khóa); **P1** trước nghiệm thu 30 máy (phiên, timeout, định danh, tải); **P2** tối ưu sau baseline. Các lỗi mạng là nguy cơ suy ra từ code, chưa phải sự cố đã tái hiện.

## 3. Hiệu chỉnh cần áp dụng khi đọc WB-01

Giữ WB-01 làm đầu vào có nguồn gốc; mục này điều chỉnh kết luận, không ghi đè lịch sử khảo sát.

1. `UpdateDiscoveredServer` chỉ đổi IP/port mục tiêu. DISCOVER giả có thể chuyển đích **ở lần kết nối tiếp theo**, không tự hủy kết nối hiện tại. Cổng TCP đã nằm trong dữ liệu ký DISCOVER; vấn đề còn lại là tin cậy danh tính server, địa chỉ đích, replay và xác thực kênh TCP.
2. Agent CLI `--simulate 30` tạo các instance chạy UDP/TCP thật và có thể kết nối server. Nó chạy ngoài tiến trình Server, không có nghĩa là “không đi qua Server”. Mô phỏng này không đại diện capture/OS của 30 máy thật.
3. TCP song công: ảnh Agent → Server không trực tiếp xếp trước lệnh Server → Agent trong cùng một luồng byte. **ACK/PONG đi cùng chiều với ảnh**, dùng chung write lock, nên có thể chờ sau frame lớn; receiver cũng có thể bị giữ khi await gửi ACK. Đo trước khi quyết định tách hai kết nối.
4. Gói lệnh nhỏ có thể vẫn được OS buffer nhận khi máy đích ngừng đọc. Kiểm thử slow reader phải tạo đủ áp lực để bão hòa buffer hoặc dùng transport kiểm thử có thể trì hoãn write; một lần gửi nhỏ không chứng minh đã loại được lỗi.
5. Không lấy UDP ANNOUNCE làm nguồn chân lý cho trạng thái khóa: gói có thể cũ, đảo thứ tự hoặc trường trạng thái chưa được ký đầy đủ. Ưu tiên snapshot có phiên/sequence trên TCP đã xác thực, cùng ACK tương ứng.
6. Hostname+MAC không bảo đảm định danh bền vững. Đề xuất UUID lưu lúc cài Agent, xử lý clone image và trùng UUID; hostname/IP là thuộc tính thay đổi.
7. Không thể suy phần trăm airtime Wi-Fi chỉ từ Mbps ứng dụng. Không thể khẳng định 26% frame “đã tải về rồi vứt” từ chênh lệch FPS: server giữ frame mới nhất, browser có thể bỏ qua frame trung gian hoặc tải lặp ảnh cũ.
8. Không đo “UDP drop” chỉ bằng bộ đếm phía nhận. Cần sequence/counter phía gửi hoặc packet capture hai đầu; phân biệt mất datagram với frame chủ động bỏ do backpressure.
9. Tắt máy: OS chấp nhận lịch tắt không chứng minh máy đã tắt. Socket rớt cũng có thể do mạng. Tiêu chí phải ghi `Scheduled/Failed/Disconnected`, còn xác nhận tắt nguồn cần quan sát ngoài luồng Agent.
10. Các ngưỡng CPU giảm 30%, dashboard 8 KB hay 15 Mbps trong WB-01 chưa có baseline. Không dùng làm cam kết nghiệm thu. Test length phải bao gồm **max + 1**; length đúng max là kiểm tra biên hợp lệ.

## 4. Thiết kế mạng đề xuất

### 4.1. Discovery và danh tính

Giữ UDP Broadcast là chức năng bắt buộc. Cho phép chọn NIC/subnet phòng máy; không mặc định gửi trên mọi VPN/NIC ảo. Ghi rõ UDP 9999, TCP 8888, HTTP 5050 hiện tại trong hướng dẫn firewall và hướng truyền. Broadcast thường không qua router/VLAN; discovery thất bại không đồng nghĩa Agent tắt.

Đề xuất thông điệp có version, roomId, serverId/clientId, port hợp lệ, nonce và giới hạn kích thước. Ký toàn bộ trường có ảnh hưởng định tuyến/trạng thái bằng encoding chuẩn hóa, không ghép chuỗi tự do dễ nhập nhằng. Nonce hoặc cache request chống replay có TTL và giới hạn dung lượng; timestamp chỉ hỗ trợ freshness, không đủ chống phát lại trong cửa sổ cho phép. Jitter phản hồi/announce tránh 30 máy cùng phát một thời điểm. Có cooldown/rate limit gói không hợp lệ.

Chế độ thực phải từ chối khởi động điều khiển khi thiếu cấu hình tin cậy. Demo không khóa chỉ cho loopback với nhãn mô phỏng. Khóa chung phòng không phân biệt được máy thành viên độc hại với server; không tuyên bố HMAC chung giải quyết hết giả mạo. Định hướng trước triển khai thật: TCP qua `SslStream`, xác minh chứng thư server đã ghim và danh tính Agent được cấp trước; không bỏ kiểm tra chứng thư. TLS vẫn chạy trên TCP, giữ JPEG/framing tự xây để đúng mục tiêu môn học. Phần cấp phát/thu hồi danh tính là đầu việc riêng cần chốt khi triển khai.

### 4.2. Vòng đời phiên

Luồng đề xuất: `Discovered → Connecting → Authenticating → Ready → Suspect → Disconnected`. Chỉ `Ready` được nhận lệnh nghiệp vụ. Discovery có TTL riêng; ảnh có tuổi riêng; không gộp thành một cờ Online.

Mỗi kết nối có SessionId/generation; mỗi ClientId chỉ có một phiên hiện hành. Nếu thay phiên, đóng và chờ các task phiên cũ kết thúc; callback ngắt kết nối chỉ xóa đúng instance/generation đã đăng ký. Theo dõi cả kết nối chưa handshake, giới hạn số lượng và thời gian handshake để không giữ socket vô hạn. Đóng/dispose trong mọi nhánh, thu exception của sender/receiver/ping sau cancellation.

Đặt deadline riêng cho connect, handshake, chờ write lock và write. Nếu hết hạn sau khi đã ghi một phần frame thì đóng phiên, không gửi tiếp trên stream đã lệch framing. Không dùng một read timeout ngắn cho mọi tình huống idle; dùng heartbeat/PONG có ID và thời điểm monotonic để xác định liveness. Reconnect exponential backoff có trần và jitter; reset sau phiên ổn định.

### 4.3. Giao thức điều khiển và ACK

CommandId đã có ở payload hiện tại; bổ sung **sổ lệnh chờ** thay vì chỉ thêm trường. Ràng buộc `(ClientId, SessionId, CommandId, loại lệnh)`, người phát, deadline, kết quả và mã lỗi. Lệnh toàn phòng chụp danh sách đích tại thời điểm gửi, phát song song có giới hạn; kết quả từng máy độc lập.

Phân biệt `Queued`, `Sent`, `Received`, `Applied`, `Failed`, `TimedOut`; thông báo có thêm `Displayed` và `UserConfirmed` khi thực sự có thao tác người dùng. Không đổi trạng thái khóa thành công chỉ vì write thành công. Sau reconnect hỏi trạng thái thực có revision và thời điểm, không tự phát lại lệnh nguy hiểm.

Retry giữ nguyên CommandId và cache kết quả có TTL/dung lượng giới hạn ở Agent. Lệnh khóa là đặt trạng thái đích (locked=true/false), không là toggle. Với shutdown, quá hạn hoặc kết nối lại không tự retry mù; cache RAM mất sau restart nên không hứa “exactly once”. Sử dụng operation ID/expiry và đối soát lịch OS nếu hỗ trợ.

Fail-safe chạy độc lập với gửi ảnh/ACK, dùng thời gian monotonic từ heartbeat điều khiển hợp lệ cuối. Khi mất quyền sở hữu phiên hoặc hết lease thì mở khóa tại máy; thông báo kết quả khi kết nối phục hồi. Có đường mở khóa cục bộ cho quản trị viên và kiểm tra lifecycle OS; không triển khai hook trước khi có kiểm thử thoát khóa.

### 4.4. JPEG và backpressure

Giữ LatestFrameSlot. Đặt trần JPEG theo độ phân giải được hỗ trợ, giới hạn JSON điều khiển thấp hơn frame; giới hạn tổng bộ nhớ/phiên và số phiên chưa xác thực. Kiểm loại packet, version, JSON schema và miền giá trị. Frame lỗi phải cô lập ở phiên đó.

Gắn frame sequence, capture/send/receive timing và nhãn nguồn thật/mô phỏng/lỗi capture. Trên máy thật, capture thất bại phải hiện lỗi hoặc ảnh cuối kèm tuổi ảnh; không âm thầm dựng desktop giả. Đo capture/encode riêng khỏi truyền, không so timestamp hai máy như latency chính xác nếu chưa đồng bộ đồng hồ.

Khởi đầu Grid 3 FPS, Zoom một máy, các máy còn lại Grid. Giảm FPS/quality khi backlog/latency cao theo dữ liệu đo. Chỉ xem xét hai TCP channel khi ACK/PONG vẫn trễ dưới tải sau khi đã giới hạn frame; nếu tách phải ràng buộc hai channel vào cùng phiên xác thực. Không thay UDP discovery hay JPEG/TCP bằng VNC/WebRTC trong lõi đồ án.

## 5. Ngân sách tải 30 máy

Đây là **ước lượng payload**, không phải benchmark. Dùng KiB = 1024 byte, Mbps = 10^6 bit/s; chưa cộng Ethernet/IP/TCP/TLS, ACK và retransmission. TCP chia frame thành nhiều segment nên không cộng cố định 40 byte TCP/IP cho cả JPEG.

`Mbps = số máy × KiB/frame × 1024 × 8 × FPS / 1_000_000`.

| Kịch bản giả định | Payload tổng |
|---|---:|
| 30 Grid, 20 KiB, 3 FPS | 14,75 Mbps |
| 30 Grid, 12–30 KiB, 3 FPS | 8,85–22,12 Mbps |
| 29 Grid như trên + 1 Zoom 90 KiB, 10 FPS | 21,63 Mbps |
| 30 Zoom 90 KiB, 10 FPS | 221,18 Mbps |
| Browser tải 30 ảnh 20 KiB mỗi 450 ms | 10,92 Mbps mỗi tab, chưa tính HTTP |

Ingress Agent và egress dashboard là hai chiều riêng trên Ethernet full-duplex; không cộng rồi coi đó là phần trăm bão hòa một chiều NIC. Dashboard cùng server có thể dùng loopback; tab trên máy khác mới tạo egress qua LAN. Wi-Fi dùng airtime chung và phụ thuộc AP, tín hiệu, retransmission; phải đo tại phòng.

Tối ưu theo thứ tự: nhận đúng ảnh thật → đo kích thước p50/p95 và độ trễ → tránh tải ảnh không đổi (sequence/ETag) và tab ẩn → giới hạn zoom → cân nhắc transport dashboard/encoder khác nếu có nút thắt. Không chọn SSE cho binary JPEG hoặc đổi codec chỉ vì tên công nghệ.

## 6. Học từ sản phẩm đã vận hành

Nguồn chính thức được tra ngày 06/12/2026. Phân biệt lỗi được nhà cung cấp ghi nhận với bài học thiết kế do nhóm suy ra; không suy đoán lịch sử người dùng.

| Nguồn và bằng chứng | Áp dụng cho QuanLyPhongMay | Phạm vi |
|---|---|---|
| [Veyon release notes](https://docs.veyon.io/en/latest/admin/release-notes.html): cảnh báo cấu hình cũ khi nâng phiên bản có thể làm access rule hoạt động sai; 4.11 bổ sung giới hạn kết nối và hardening | Ghi version giao thức/cấu hình; test tương thích và giới hạn connection; từ chối cấu hình không hợp lệ | Cải tiến độ tin cậy, không chép kiến trúc VNC |
| [LanSchool: mất thumbnail](https://helpdesk.lanschool.com/portal/en/kb/articles/troubleshooting-missing-student-thumbnails-26-6-2020): kiểm channel, mạng/firewall và dùng công cụ kiểm TCP/UDP | Có roomId, kiểm NIC/cổng, phân biệt discovery/control/frame; hướng dẫn chẩn đoán từng lớp | Ưu tiên vận hành một phòng |
| [LanSchool Classic FAQ](https://helpdesk.lanschool.com/portal/en/kb/articles/lanschool-classic-general-faq): LCS giảm broadcast và hỗ trợ subnet/VLAN | Nếu phát triển nhiều phòng mới cân nhắc registry trung tâm; hiện tại giữ broadcast đúng đề bài | Nâng cao, ngoài đợt lõi |
| [NetSupport security update 06/01/2026](https://kb.netsupportsoftware.com/knowledge-base/updating-and-securing-netsupport-school/): cập nhật School 15.12.0001 gồm bản vá thành phần Gateway/Connectivity Server dùng chung | Kiểm tra biên tin cậy của mọi thành phần dùng chung; có quy trình nâng cấp Agent/Server đồng bộ và rollback | Bài học có nguồn sự cố/bản vá; không khẳng định QuanLyPhongMay có cùng lỗ hổng |

Chức năng nên học trước là trạng thái kết nối rõ ràng, chẩn đoán, thumbnail thật và thao tác theo nhóm có kết quả từng máy. Truyền file, khóa ứng dụng/web, phát màn hình giáo viên và quản lý thi cử chỉ là định hướng; chúng tăng tải và quyền OS, không giúp sửa các thiếu sót lõi hiện nay.

## 7. Kế hoạch triển khai sau phiên tài liệu

Không cam kết thời gian khi chưa chốt OS/phòng nghiệm thu. Mỗi gói có đầu ra kiểm chứng; CI và test đồng hành từ đầu, không dồn cuối.

| Gói | Nội dung, phạm vi code chính | Phụ thuộc | Điều kiện hoàn tất |
|---|---|---|---|
| K0 — Chốt baseline | Chọn OS, NIC, 30 máy/VM, ghi phiên bản SDK; phân biệt simulator; đo và log hiện có | Không | Manifest môi trường, ma trận yêu cầu và bộ lệnh tái lập; số liệu chưa đo để trống |
| K1 — Phiên tin cậy | `PacketAuthHelper`, discovery, `ClientSession`, `TcpControlServer`: fail-closed, handshake gate, session generation, đóng socket, giới hạn tài nguyên | K0 | ACK trước handshake/sai phiên không đổi trạng thái; phiên cũ không xóa phiên mới; thiếu trust không bật điều khiển thật |
| K2 — Lệnh chịu lỗi | Executor/TCP/registry: pending commands, timeout, dispatch độc lập, dedupe, heartbeat, watchdog | K1 | Một máy chậm không giữ 29 máy; không thực thi trùng khi retry; unlock đúng hạn khi half-open |
| K3 — Hoàn tất bắt buộc | Capture thật và input/alert/shutdown cho OS đã chọn, capability handshake và mã lỗi | K1–K2 | Minh chứng trên máy thật cho từng chức năng; không ACK giả; dry-run tách khỏi tắt thật |
| K4 — Nghiệm thu 30 máy | 1→10→30, Grid/Zoom, reconnect, đo CPU/RSS/socket và độ trễ; tối ưu theo baseline | K2–K3 | Báo cáo tải có dữ liệu thô, cấu hình và kết quả pass/fail từng tiêu chí |
| K5 — Đóng hồ sơ | Cập nhật F01–F05, bảng tổng kết, hướng dẫn firewall/cài đặt, hạn chế và video/packet capture đã bỏ dữ liệu nhạy cảm | K4 | Không còn tuyên bố hoàn thành thiếu minh chứng; build/test CI tái lập được |

Với nhóm ba người, đề xuất chia theo đầu ra: A chịu trách nhiệm discovery/session/framing; B executor/OS/ACK; C harness tải, telemetry và hồ sơ nghiệm thu. Chốt schema chung trước; kiểm tra chéo thay đổi giao thức. Đây là đề xuất phân công, chưa gán người cụ thể hay giao việc triển khai.

## 8. Kế hoạch kiểm chứng và tiêu chí đề xuất

Các ngưỡng sau là mục tiêu ban đầu để nhóm chốt sau baseline, không phải số đã đạt. Đo trên LAN dây kiểm soát, 30 Agent và một dashboard, ghi CPU/RAM/NIC/OS/SDK, resolution/FPS/quality, hash code, thời gian chạy và trạng thái simulator.

| Ca | Cách chứng minh | Mục tiêu đề xuất |
|---|---|---|
| Discovery | Chạy 1/10/30 máy; ghi first-seen, restart, đổi IP, nhiều NIC | 30/30 xuất hiện trong 10 s trên mạng không gây lỗi |
| Stream | Nội dung màn hình có counter thay đổi; lưu frame sequence/tuổi ảnh | Grid nhận ít nhất 2 FPS/máy, tuổi ảnh p95 ≤ 2 s trong 10 phút ổn định |
| Điều khiển | 30 lệnh/mỗi vòng, 10 vòng lock/unlock; ghi Applied ACK | p95 ≤ 2 s từ phát tới Applied; báo riêng máy timeout |
| Slow reader | Transport trì hoãn write hoặc client không đọc đến khi buffer đầy | 29 máy khỏe nhận đúng kết quả trong deadline; máy lỗi kết thúc timeout riêng |
| Fail-safe | Mất mạng một chiều và hai chiều, server chết, sender treo | Mở khóa tại máy ≤ 35 s từ heartbeat hợp lệ cuối nếu lease 30 s |
| Phiên | 20 lần reconnect; trùng ID; phiên cũ đóng muộn | Một phiên hiện hành/ID; không xóa nhầm; socket/task trở về baseline |
| Framing | Split header/payload, ghép nhiều packet, EOF giữa frame, loại lạ, length âm/max/max+1, JSON sai | Xử lý theo đặc tả; không crash server, không cấp phát vô hạn |
| Trust/ACK | ACK trước handshake, sai ID/command/session, replay; server giả | Không đổi trạng thái/đích tin cậy; log nguyên nhân có giới hạn |
| OS | Capture thật, khóa/mở thật, popup thật, schedule/cancel shutdown | Người quan sát xác minh; lỗi quyền/OS có kết quả Failed, không thành công giả |
| Soak | 2 giờ 30 máy, 1 Zoom + 29 Grid; log mỗi 5 s | Không crash; bộ nhớ/socket không tăng không giới hạn, so cửa sổ 15 phút sau warmup |

Không tính throughput loopback là LAN; không tính 30 Agent cùng tiến trình là 30 thiết bị; không nhận 34 unit test là đã nghiệm thu end-to-end. Nếu chỉ có VM/một máy, ghi rõ giới hạn và để nghiệm thu 30 máy thật ở trạng thái chưa thực hiện.

Mỗi lần đo lưu dưới nhật ký/minh chứng hiện có: manifest, CSV thô, log CommandId/SessionId đã ẩn danh, bảng tổng hợp p50/p95/max và kết luận từng ca. Dùng Stopwatch/monotonic cho thời gian trong một tiến trình; độ trễ end-to-end khác máy cần đồng bộ hoặc đo bằng quan sát ngoài hệ thống. Không ghi khóa, mật khẩu hay nội dung màn hình sinh viên vào log mặc định.

## 9. Định hướng nâng cao, chưa đưa vào phạm vi hoàn thiện lõi

- Nhiều phòng/VLAN: room registry, discovery có cấu hình bổ sung, phân quyền theo phòng. Vẫn giữ chế độ UDP Broadcast của đồ án.
- Hai kênh TCP control/data, adaptive FPS/quality và JPEG encoder tối ưu: chỉ thực hiện khi số đo chỉ ra nghẽn.
- Triển khai Agent như service và UI trong user session; hỗ trợ nhiều OS bằng capability rõ ràng. Không hứa một hook dùng được trên mọi phiên đăng nhập/secure desktop.
- Truyền file/bài tập, phát màn hình giáo viên, chính sách ứng dụng/web, quản lý thi cử: đặc tả riêng về quyền, tải và vòng đời phiên học.
- Dashboard: tuổi ảnh, nguồn ảnh, trạng thái discovery/control, kết quả lệnh từng máy, cảnh báo lỗi capture. Đây là cải tiến phản hồi vận hành; không cần thiết kế lại giao diện hiện tại.

## 10. Việc còn chưa xác minh

Chưa có phòng máy/OS đích được xác nhận, chưa thử API và socket tích hợp, chưa đo 30 máy, chưa kiểm thử quyền OS và shutdown thật. Chưa chạy build website trong lượt này vì dependency website chưa được cài. Chỉ sửa tài liệu; mọi thay đổi mạng/OS ở trên còn là đề xuất.
