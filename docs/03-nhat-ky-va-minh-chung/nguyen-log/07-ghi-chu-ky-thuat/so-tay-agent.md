---
title: Sổ tay bàn giao và kinh nghiệm cho agent
---

# Sổ tay agent — Nega / Cao Khôi Nguyên

Đây là điểm đọc đầu mỗi lượt làm việc, lưu kiến thức đã kiểm chứng và trạng thái tiếp nối; không thay thế code hoặc log test. Cập nhật ngắn gọn sau mỗi task, không chép toàn bộ hội thoại, không lưu credentials.

## Quy trình

1. Đọc `git status`, branch/HEAD, hướng dẫn AGENTS nếu có và task hiện hành trong `docs/05-dinh-huong-phat-trien/04-theo-doi-trien-khai.md`.
2. Đọc tài liệu hiện có liên quan, tìm caller trước sửa; dùng skill ponytail khi có: thay đổi nhỏ nhất giải quyết đủ vấn đề, có test cho lỗi thật.
3. Không đụng thay đổi người khác; stage rõ file/hunk. Build/test và kiểm diff trước commit. Giữ Git identity máy local.
4. Ghi task, lý do, file/symbol, test thực chạy, commit và việc còn lại. Khi bất đồng với tài liệu cũ, ghi hiệu chỉnh có căn cứ, không nhận định quá mức.

## Kiến thức đã kiểm chứng ngày 06/12/2026

- `TcpClientAgent.UpdateDiscoveredServer` chỉ đổi đích lần kết nối sau, không ngắt phiên hiện tại.
- JPEG và ACK/PONG cùng chiều Agent → Server dùng chung write lock. Lệnh Server → Agent thuộc chiều TCP khác.
- CLI `--simulate 30` chạy các Agent dùng socket thật; không tương đương 30 máy thật.
- `ClientSession` có callback ngắt chỉ ClientId; phiên cũ có thể xóa phiên mới. P1a phải xử lý cả registry và dictionary session, không chỉ dispose.
- Task `WhenAny` cần thu hồi task còn lại, đóng socket khi kết thúc; kiểm tra cả phiên chưa handshake.
- ACK hiện không chứng minh OS đã thực hiện. Capture Windows, input lock và alert thật chưa hoàn thiện.
- Báo cáo WB-01 có hiệu chỉnh trong `02-danh-gia-va-ke-hoach-phat-trien.md`; đọc cùng nhau.
- Dùng KiB/Mbps nhất quán, không biến estimate thành benchmark. Máy local đang chạy nhiều ứng dụng.

### Sau P1a (WB-02, commit `2b2fdf8`)

- `ClientSession.Close()` là điểm đóng socket duy nhất, idempotent bằng `Interlocked`; `Shutdown(Both)` trước `TcpClient.Close()` để đánh thức read đang chờ.
- `RunSessionAsync` cancel token liên kết rồi `await Task.WhenAll(readTask, pingTask)` — exception của hai vòng lặp được quan sát, không còn task bỏ rơi.
- Danh tính phiên = **instance** `ClientSession`, không phải `ClientId`. `TcpControlServer._sessionGate` bọc đồng thời đổi `_sessions` và `UpsertFromTcpHandshake`; `OnSessionClosed` chỉ xóa/đánh dấu ngắt khi `ReferenceEquals` với phiên hiện hành.
- `_runningSessions` theo dõi cả kết nối chưa handshake, cần cho đường dừng server.
- Dừng server đóng phiên theo **hai** đường: cancel `stoppingToken` (mọi phiên) và `Close()` tường minh. Vì vậy test dừng server không phân biệt được hai đường này.
- Test loopback phải bind `IPAddress.Loopback`; `TcpControlServer` có tham số `bindAddress` (mặc định `Any`) để không mở cổng ra LAN khi test. Fixture dùng `tcpPort: 0` + `BoundPort`, không probe-rồi-đóng.
- **Danh tính phiên bất biến:** `ClientSession` từ chối và đóng phiên khi có handshake thứ hai (cùng hoặc khác `ClientId`). Không được gán lại `ClientId`, vì `OnSessionClosed` chỉ gỡ được một ID.
- Quan sát chưa rõ nguyên nhân: sau khi `cp` hoàn nguyên file, `dotnet test` có lần báo fail đúng như mutation vừa gỡ; build `--no-incremental` rồi chạy lại thì hết. **Giả thuyết** là MSBuild dùng lại binary cũ, chưa có log compiler/timestamp chứng minh — cứ build lại không tăng dần trước khi kết luận.
- Deadline handshake, giới hạn phiên chưa xác thực, command ledger và TLS **chưa** làm (P2/P3).
- Chưa chạy build website Docusaurus/MDX (`website/` đọc `../docs`).

### Sau P1b (WB-03, commit `4829a84`)

- Cổng handshake nằm ngay trong `ReceiveLoopAsync`: `ClientId is null` → mọi gói phải qua `TryAcceptHandshakeAsync`; sai loại/JSON/rỗng/HMAC → đóng phiên, không chạm registry hay bộ đếm.
- Thứ tự kiểm tra cố ý: loại gói → JSON → `ClientId` → HMAC. Test handshake rỗng phải kèm HMAC hợp lệ, nếu không nó bị chặn ở nhánh HMAC và không chứng minh được nhánh `ClientId`.
- ACK so khớp `ClientId` bằng `OrdinalIgnoreCase` cho khớp `ConcurrentDictionary` của registry; ACK sai bị chặn trước `UpdateAckState`/`RecordAlertAck`.
- ACK sai ID **không** đóng phiên (tránh vòng reconnect do lỗi Agent); chỉ log và bỏ qua.
- Test dùng `[ModuleInitializer]` đặt `NEGA_CLUSTER_KEY` trước khi `NegaRuntimeConfig.Current` nạp lần đầu — nhờ vậy kiểm tra HMAC không phụ thuộc `.env`, và không được đổi thứ tự này.
- Chưa có deadline handshake hay giới hạn phiên chưa xác thực: kết nối "câm" vẫn giữ socket tới khi server dừng.

### Sau WB-03R (chuẩn hóa danh tính downstream)

- Gate ACK so `OrdinalIgnoreCase` **không** đủ: nơi đếm phải cùng quy tắc. `TelemetryService.AcknowledgedWorkstations` nay dùng `StringComparer.OrdinalIgnoreCase`, khớp `WorkstationRegistry`.
- Trước khi chuyển ACK sang registry/telemetry, `ClientSession` ghi đè `ack.ClientId = ClientId!` — downstream chỉ thấy ClientId chuẩn của phiên, không thấy casing Agent gửi.
- Hai lớp sửa bù nhau: chuẩn hóa theo phiên xử lý cùng phiên; comparer xử lý reconnect đổi casing (vì `ClientSession.ClientId` mới là chuỗi khác). Mutation chỉ tắt một lớp sẽ đỏ đúng một test.
- Khi mutation test: nhớ phục hồi file và `grep` sạch dấu mutation trước khi build, nếu không kết quả 53/53 là của bản đã sửa dở.

### Sau P1c (WB-04, deadline handshake + trần kết nối)

- Deadline handshake arm **trong constructor** `ClientSession` (`CancelAfter(handshakeTimeoutMs)`), ngay sau `AcceptTcpClientAsync` nên mốc là lúc accept. Không re-arm ở bất kỳ đâu trong vòng đọc — đó là điều kiện "không reset mỗi byte".
- Tắt hạn bằng `CancelAfter(Timeout.InfiniteTimeSpan)`, **không** `Cancel()`: `Cancel()` sẽ kích callback đóng socket và giết luôn phiên vừa handshake xong.
- Hạn được đưa vào `CreateLinkedTokenSource(ct, _handshakeCts.Token)` để hết hạn và dừng server dùng chung một token cho hai vòng lặp.
- Callback `RegisterClientSessionAsync` nhận **token liên kết** (`ct` trong `TryAcceptHandshakeAsync`, gồm hạn handshake + dừng server) và dùng `waitTarget.WaitAsync(ct)`. Nếu chỉ cancel vòng đọc, task phiên kẹt ở `await oldRun` vô hạn → `_onClosed` không chạy → slot không trả, `_sessions` giữ phiên chết. **Bản WB-04 đầu chỉ dùng token hạn**, nên dừng server trong lúc callback đang chờ phải đợi hết hạn mới xong — WB-04R sửa thành token liên kết.
- Bất biến chống ghost: `_onClosed` chỉ chạy sau `await Task.WhenAll(readTask, pingTask)`, mà `readTask` chính là task đang chạy `_onHandshake`. Nên `_sessions[clientId]` luôn được ghi xong trước khi bị gỡ.
- Trần kết nối: `Interlocked.Increment` ngay sau accept, `> max` thì `Decrement` + `Close()` + `continue` (không tạo `ClientSession`). Slot trả đúng một lần ở dòng đầu `OnSessionClosed` — chạy một lần khi task phiên kết thúc.
- **Quan sát có bằng chứng**: trên macOS/.NET 8, chỉ cancel token cũng đủ bỏ chặn `ReadAsync` — mutation bỏ `Register(Close)` **không** làm test deadline đỏ. Vẫn giữ đăng ký đóng socket vì Windows chưa kiểm chứng và vì trường hợp vòng đọc kẹt trong callback; nhưng **không** được nói test đã chứng minh điều đó.
- Payload trước xác thực: `PacketFramer` cấp phát theo 4 byte length khai báo (tối đa 10 MB) **trước** khi biết là Handshake. Trần 64 → xấu nhất ~640 MB. Chưa sửa vì phải đổi cách đọc theo trạng thái phiên.

### Sau WB-04R (bài học kiểm chứng)

- **Test "gửi byte rải" phải gửi header hợp lệ + payload chưa xong.** Gửi toàn `MagicHigh` thì byte magic thứ hai sai, parser đóng phiên vì lỗi framing — test pass vì lý do sai. Cách kiểm: bỏ timer mà test vẫn xanh nghĩa là test vô dụng.
- Muốn test đường callback đang chờ một cách tất định thì cần **seam**: `TcpControlServer.ReplacementWaitOverride` (`internal` + `InternalsVisibleTo`) thay *task được chờ*, còn `WaitAsync(ct)` và `catch` vẫn là code sản phẩm. Đồng bộ bằng `TaskCompletionSource`, không sleep.
- Dispose CTS theo thứ tự phụ thuộc: registration → `linkedCts` → `_handshakeCts`, **sau** `WhenAll` và `_onClosed`. Dùng `using var` sẽ dispose `linkedCts` sau `finally`, tức sau khi nguồn đã chết — đổi sang dispose tường minh.
- Cleanup không chứng minh được bằng test đỏ; chỉ chứng minh được "không ném exception trên mọi đường thoát". Đừng nhận mạnh hơn.
- Validate tham số đặt ở chính constructor được gọi trực tiếp (`ClientSession`), không chỉ ở tầng trên (`TcpControlServer`).

## Trạng thái bàn giao

- WB-01: khảo sát xong, Codex kiểm chứng những điểm chính và viết kế hoạch.
- WB-02 / P0 + P1a: **đã được Codex chấp nhận** tại `fa08ab7` (chạy độc lập 41/41 pass). Branch `codex/nguyen-network-hardening`; commit `2b2fdf8` (code + test vòng 1), `0aba3c5` (docs vòng 1), `9da59bd` (sửa R1/R2 + test), `b1a73d5` (docs R).
- WB-03 / P1b: xong phần triển khai, **chờ Codex review**. Commit `4829a84` (code + test) + commit tài liệu riêng. Test 51/51 pass trên loopback macOS; chưa chạy Windows, chưa chạy 30 phiên, chưa build website.
- WB-03R: đã xử lý R1 (casing), **chờ review vòng 2**. 53/53 pass sau khi phục hồi mutation; chưa chuyển P2.
- WB-04 / P1c: deadline handshake + trần 64 kết nối, **chờ review vòng 2**. WB-04R đã sửa R1/R2 và cleanup: 67/67 pass; mutation I/M đỏ đúng test, mutation J âm tính có ghi lại. Chưa chuyển P2.
- Việc tiếp theo (chưa làm): P2 — command ledger/`CommandId`, phát lệnh độc lập có deadline, heartbeat/reconnect; cân nhắc giới hạn payload trước xác thực. Chỉ bắt đầu sau khi P1c được duyệt.
- Thay đổi có sẵn cần giữ: nhật ký `01-tien-trinh/nhat-ky-lam-viec.md`, `docs/index.md`, thư mục tài liệu hướng phát triển và `.workbuddy-ai/memory/2026-12-06.md`. Kiểm tra lại status vì danh sách có thể đổi.

## Mẫu ghi sau mỗi lượt

`Task / ngày / branch + base SHA → vấn đề → thay đổi → lệnh test + kết quả → commit → bài học đã chứng minh → việc tiếp theo hoặc điều chưa kiểm chứng`.

## Review WB-02 — cần nhớ

Codex đã tái hiện handshake lần hai đổi ClientId để lại identity TCP-connected sau khi socket đóng (38 pass, 1 regression mới fail). Danh tính phiên phải bất biến; callback theo instance chưa đủ nếu ClientId có thể đổi. Xem báo cáo `04-kiem-thu/2026-12-06-review-wb-02.md`; test đỏ đang chờ WB-02R sửa. Chưa đóng P1a.

**Đã xử lý trong WB-02R:** handshake lặp (cùng/khác ID) bị từ chối và đóng phiên; test đỏ của Codex nay xanh; thêm 2 regression; fixture chuyển sang `tcpPort: 0` + `BoundPort`. Toàn bộ 41/41 pass. P1a **vẫn chờ review**, không tự đóng.

## WB-02R đã review

Codex chạy độc lập tại `b1a73d5`: 41/41 pass, exit 0. Chấp nhận P0/P1a trong phạm vi loopback macOS. Danh tính không đổi sau handshake; fixture bind port 0 trực tiếp. WB-03 sẽ xử lý handshake gate/ACK đúng ClientId, chưa có command ledger hoặc deadline handshake. Không dùng kết quả này để tuyên bố sẵn sàng 30 máy thật.

## Review WB-03

Codex: 51 test hiện có pass; regression mới `AlertAck_CaseVariantsFromSameSession_CountOnce` fail Expected 1 / Actual 2. Gate so ID không phân biệt hoa/thường nhưng telemetry đếm có phân biệt. P1b chưa đóng; WB-03R sửa tính nhất quán identity. Xem `nguyen-log/04-kiem-thu/2026-12-06-review-wb-03.md`.

**Đã xử lý trong WB-03R:** chuẩn hóa `ack.ClientId` theo `ClientSession.ClientId` trước khi chuyển downstream, và đổi `AcknowledgedWorkstations` sang `OrdinalIgnoreCase`. Test của Codex nay xanh; thêm regression reconnect khác casing; mutation H (bỏ comparer) làm đúng test reconnect đỏ `Expected 1, Actual 2` trong khi test cùng phiên vẫn xanh. Toàn bộ 53/53 pass. P1b **vẫn chờ review vòng 2**, không tự đóng.

## WB-03R đã review

Codex chạy tại `d144b19`: 53/53 pass, chấp nhận P1b gate/identity. So sánh ID và nơi đếm phải cùng comparer; chuẩn hóa theo phiên chưa đủ cho reconnect khác casing. Tiếp WB-04/P1c deadline handshake + trần kết nối, chưa command ledger.

## Review WB-04

Codex: 63/63 pass nhưng hai bằng chứng chưa đủ. R1: test nhỏ giọt gửi toàn `MagicHigh` nên parser đóng phiên vì sai magic; bỏ timer handshake test vẫn pass 619 ms. R2: đường callback/thay phiên chưa được kiểm chứng; test `ClientSession` trực tiếp không thay được test slot phía server. Ghi chú: `_handshakeCts` chưa Dispose. Xem `04-kiem-thu/2026-12-07-review-wb-04.md`.

**Đã xử lý trong WB-04R:** test trickle gửi header hợp lệ + payload chưa xong, bỏ timer thì đỏ sau 5 s; thêm seam `ReplacementWaitOverride` và hai test callback (hết hạn / dừng server) chứng minh task thoát, không ghost, slot trả; phát hiện và sửa lỗi dừng server phải đợi hết hạn (truyền token liên kết xuống callback); dispose CTS theo thứ tự và validate timeout tại constructor `ClientSession`. Toàn bộ 67/67 pass. P1c **vẫn chờ review vòng 2**, không tự đóng.

### Nghiệm thu WB-04R / chuyển WB-05

Codex kiểm tra độc lập 67/67 pass tại `3344735`; P1c được chấp nhận. Gói WB-05 chỉ deadline gửi và dispatch có concurrency hữu hạn, theo tracker. Test timeout phải giữ framing hợp lệ để không xanh vì lỗi parser; test cancellation phải kiểm cả task/slot, không chỉ EOF. Phân biệt bằng chứng mutation agent cung cấp với lệnh reviewer thực chạy.
