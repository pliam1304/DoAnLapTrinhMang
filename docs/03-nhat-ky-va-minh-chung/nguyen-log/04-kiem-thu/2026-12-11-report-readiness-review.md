# Review readiness báo cáo — 11/12/2026

## Kết luận

Kết luận phù hợp để báo cáo là **DEMO-SAFE / VERIFIED-LOCAL-WITH-LIMITATIONS**. Bản hiện tại chứng minh tốt đường loopback của Server–Agent, framing TCP, JPEG baseline, ACK/ledger, auth HTTP và retry reservation; chưa đủ bằng chứng để nói hệ thống đã điều khiển máy thật trong LAN.

Không nên trình bày ba ý sau như tính năng thật đã hoàn tất:

1. UDP discovery có implementation path, nhưng demo local không chứng minh path tự nhận diện. `UdpDiscoveryService`/`UdpDiscoveryAgent` vẫn có DISCOVER/ANNOUNCE và cập nhật endpoint; đồng thời `WorkstationAgentInstance` nạp sẵn `127.0.0.1:tcpPort` trước khi UDP chạy (`src/Nega.Agent/Simulator/WorkstationAgentInstance.cs:46-60`), còn `TcpClientAgent` có endpoint loopback mặc định (`src/Nega.Agent/TcpClient/TcpClientAgent.cs:42-46`). Characterization test mới chỉ chứng minh local Agent vẫn kết nối TCP khi không có `UdpDiscoveryService` (`tests/Nega.Tests/ReportReadinessRegressionTests.cs:13-36`); đây là giới hạn evidence, không phải bằng chứng UDP feature hỏng. Muốn claim “tự nhận diện bằng UDP” cần acceptance trên hai host cùng LAN, không dùng direct `--server`.
2. Luồng TCP/JPEG là thật ở tầng transport nhưng ảnh mặc định là ảnh dựng. Capture OS chỉ thử khi Agent không mô phỏng và `NEGA_ALLOW_OS_CAPTURE=true`; implementation hiện chỉ có macOS, còn Windows trả về nhánh fallback (`src/Nega.Agent/Capture/ScreenCaptureService.cs:41-65,68-73`).
3. LOCK/ALERT/SHUTDOWN trên máy thật chưa được chứng minh là tác động OS. LOCK chỉ commit cờ trạng thái rồi ACK; ALERT chạy delay nền và ACK, không gọi popup OS (`src/Nega.Agent/Control/RemoteControlExecutor.cs:229-240,363-420`). SHUTDOWN mặc định bị ép Safe/Dry-Run; nhánh thật chỉ Windows khi bật `NEGA_ALLOW_REAL_SHUTDOWN`, và `Process.Start`/lỗi quyền bị nuốt (`src/Nega.Agent/Control/RemoteControlExecutor.cs:490-525,601-604,881-895`).

## Claims đúng và có thể dùng khi báo cáo

- TCP Server–Agent loopback là đường thật, không phải fake server; handshake, PING/PONG, command frame, ACK và lifecycle được chạy trên socket thật.
- UDP DISCOVER/ANNOUNCE có source path trong `UdpDiscoveryService`/`UdpDiscoveryAgent`, nhưng review này chưa có dedicated discovery test hoặc LAN acceptance.
- JPEG baseline hợp lệ và `SCREEN_FRAME` đi qua TCP; dashboard có thể phục vụ frame mới nhất. Claim đúng ở mức **truyền ảnh JPEG**, không phải **ảnh desktop OS thật**.
- LOCK/UNLOCK, ALERT và SHUTDOWN Safe Mode có thể trình diễn an toàn trên Agent mô phỏng: trạng thái/overlay/đếm ngược/ACK là hành vi mô phỏng có kiểm soát.
- HTTP retry review đã kiểm unauth `401`, Viewer `403`, input lỗi `400`, missing descriptor, coalesce, Reserved, CachedFinal và payload attempt trên wire trong fixture loopback (`tests/Nega.Tests/RetryHttpEndpointReviewTests.cs`).
- Fix `expectedAttempt` và owner/registration cleanup được full suite bao phủ; review P2d2 đã ghi nhận interleaving expiry → retry → write-failure không finalize nhầm generation mới.
- Full suite độc lập trên tree trước khi thêm characterization test: **222/222 pass, 0 fail, 0 skip, 35 s**. Test readiness mới: **1/1 pass**.

## Claims sai hoặc cần hạ mức diễn đạt

- “UDP discovery đã được chứng minh trên LAN”: **chưa đúng**. Source có DISCOVER/ANNOUNCE; local demo có direct loopback seed, chưa có test UDP discovery riêng trong `tests/Nega.Tests` và chưa chạy LAN. Đây là thiếu evidence, không phải kết luận implementation UDP hỏng.
- “TCP JPEG là screen capture thật trên máy Windows”: **sai**. Mặc định là desktop dựng; real capture chỉ có nhánh macOS khi bật cờ và được OS cấp quyền.
- “Khóa chuột/bàn phím thật”: **sai** ở bản hiện tại; chỉ đổi state/overlay, chưa có OS input hook.
- “Alert popup thật”: **chưa đúng**; Agent thật cũng chỉ giữ alert state/delay để frame mô phỏng phản ánh trạng thái.
- “Shutdown thật đã an toàn/đã xác nhận thành công”: **chưa đúng**; default Safe Mode, chỉ nhánh Windows có thể gọi lệnh khi bật cờ, không kiểm tra exit code.
- “222 tests chứng minh LAN/30 máy/OS thật”: **sai phạm vi**. 222 là bằng chứng local/loopback/simulation; không phải LAN, capture permission, Windows hook, shutdown, benchmark hay 30 máy thật.

## Endpoint auth/retry — đúng, giới hạn và finding còn mở

Đường protected API chặn unauth và Viewer trong fixture HTTP; CoAdmin/Host PIN/cookie và bad JSON/input đã được kiểm. Tuy nhiên cấu hình runtime mặc định vẫn có hai điểm phải ghi rõ trước demo LAN:

- `NEGA_REQUIRE_PIN_ON_LOCALHOST` mặc định `false`, nên request loopback được coi là Host (`ServerApiEndpoints.ResolveCallerSession`).
- Khi `NEGA_CLUSTER_KEY` rỗng, `PacketAuthHelper.VerifyTag` trả `true` (`src/Nega.Common/Security/PacketAuthHelper.cs:29-35`); đây là fail-open dev mode, không phải trust boundary LAN.

Retry endpoint đúng với phiên còn sống: descriptor payload gốc được dùng lại, attempt tăng, pending reservation và write cleanup match exact attempt. Finding còn mở: `RetryCommandAsync` kiểm tra session sống trước descriptor (`src/Nega.Server/TcpServer/TcpControlServer.cs:314-325`), nên CachedFinal không thể được trả lại sau khi Agent đã ACK xong rồi disconnect; test hiện chỉ chứng minh CachedFinal khi session vẫn sống. Không sửa production trong review này.

## Đường demo an toàn đã xác minh

1. Chạy Server với simulator mặc định hoặc `NEGA_DEFAULT_SIMULATED_COUNT`; xác nhận các Agent ảo hiện trong overview.
2. Trình diễn frame JPEG, Grid/Zoom, LOCK/UNLOCK overlay, ALERT overlay/ACK và SHUTDOWN Safe/Dry-Run; gọi chúng là **mô phỏng qua TCP thật**.
3. Với retry, dùng command result/attempt và nói rõ đó là retry protocol local; không tuyên bố exactly-once hay LAN reliability.
4. Nếu cần nói về UDP, mô tả đúng là code có periodic broadcast/HMAC path; không dùng kết quả loopback direct-connect để nhận là discovery proof. Để chứng minh yêu cầu tự nhận diện, dùng checklist hai host ở phần dưới.

## Checklist trước giờ báo cáo

- Local safe: kiểm tra cổng `5050/8888/9999` không bị chiếm, đặt `NEGA_CLUSTER_KEY` demo riêng, giữ `NEGA_ALLOW_REAL_SHUTDOWN=false` và `NEGA_ALLOW_OS_CAPTURE=false`, rồi chạy đúng runbook `docs/04-ban-giao/04-kich-ban-demo-local-5-7-phut.md`.
- UDP self-discovery (chỉ khi muốn claim): chuẩn bị hai host cùng subnet; cùng `NEGA_CLUSTER_KEY`; mở inbound UDP `9999` và TCP `8888`; chạy Agent không có `--server`; ghi lại DISCOVER/ANNOUNCE, ClientId, IP quan sát được và thời gian từ announce tới handshake. Không dùng simulator in-process/direct loopback làm bằng chứng LAN.
- OS thật: chuẩn bị một Windows workstation không phải máy trình bày, quyền admin/accessibility và quyền capture; định nghĩa lệnh cancel/abort; chỉ thử shutdown trên máy có thể khôi phục. Không bật cờ OS thật nếu chưa được người dùng/giảng viên xác nhận.
- LAN/load: chốt 1/10/30 Agent thật, NIC/topology/firewall, thời lượng và metrics cần ghi; đây là P5 riêng, không lấy `222/222` hoặc simulator thay benchmark.

## Checks và evidence

- `dotnet test tests/Nega.Tests/Nega.Tests.csproj --no-restore --nologo -m:1 -p:UseSharedCompilation=false` → **222/222 pass**, 35 s (chạy ngoài sandbox để mở loopback sockets).
- `dotnet test tests/Nega.Tests/Nega.Tests.csproj --no-restore --nologo -m:1 -p:UseSharedCompilation=false --filter FullyQualifiedName~ReportReadinessRegressionTests` → **1/1 pass**.
- Test mới: `tests/Nega.Tests/ReportReadinessRegressionTests.cs`, characterization direct TCP without UDP listener.
- Review source: `src/Nega.Agent/Simulator/WorkstationAgentInstance.cs`, `src/Nega.Agent/TcpClient/TcpClientAgent.cs`, `src/Nega.Agent/Capture/ScreenCaptureService.cs`, `src/Nega.Agent/Control/RemoteControlExecutor.cs`, `src/Nega.Common/Security/PacketAuthHelper.cs`, `src/Nega.Server/TcpServer/TcpControlServer.cs`.
- Full suite và test mới đều là loopback/simulation; không chạy OS shutdown, input hook, capture quyền thật, LAN broadcast, 1/10/30 máy thật hoặc benchmark. `graphify-out/` đang dirty không thuộc review này, không được stage và review không dùng graphify evidence.

## Provenance

- Review base: HEAD `7d3999d`, gồm fix `17a438e` và docs handoff `eb91695`/`7d3999d`.
- Không sửa production, không stage journal/memory/`graphify-out`; không dùng graphify evidence.
