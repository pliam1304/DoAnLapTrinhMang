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

### Điều phối agent ↔ Codex (09/12/2026)

- Executor chỉ làm **task hữu hạn** được giao: sửa, test, log, commit rồi **dừng chờ review**; không tự mở phase kế tiếp.
- Khi người dùng báo agent đã xong, Codex review độc lập rồi **tự giao gói tiếp hoặc gói sửa lỗi**; không cần người dùng nhắc chuyển tiếp.
- Executor nhận gói mới, bám đúng phạm vi, hoàn tất và dừng chờ review; không tự chạy các phase sau.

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

### Sau P2a (WB-05, deadline gửi + dispatch song song)

- **Một CTS cho cả hai bước.** Hạn gửi phải bọc *chờ write lock* **và** *ghi frame* trong cùng một `CancellationTokenSource` (`CreateLinkedTokenSource(ct, _lifetime)` + `CancelAfter(sendTimeoutMs)`). Nếu đặt hạn riêng cho từng bước thì tổng thời gian chờ là 2×hạn — sai yêu cầu "một hạn cho một lần gửi".
- **Ranh giới "chưa ghi" / "đã ghi" quyết định có đóng phiên hay không.** Huỷ khi còn chờ lock ⇒ chưa có byte nào ⇒ trả `false`, **không** đóng. Huỷ/lỗi trong vùng ghi ⇒ khung có thể dở dang ⇒ `Close()`. Đóng phiên khi chưa ghi là phạt oan peer chỉ vì hàng đợi dài; không đóng khi đã ghi dở là để stream mất đồng bộ cho mọi gói sau.
- **Tách `PacketFramer.WriteFrameAsync` khỏi `WritePacketAsync`** thay vì copy code đóng header. `WritePacketAsync` giữ nguyên chữ ký nên 5 chỗ gọi phía Agent (`TcpClientAgent.cs:109, 120, 209, 281, 300`) không phải sửa — đó là lý do chọn cách tách này thay vì đổi API.
- **`_lifetime` là token liên kết của `RunSessionAsync`** (hạn handshake + dừng server), gán ở đầu `RunSessionAsync`. Thiếu nó trong CTS gửi thì phiên đã đóng vẫn chờ lock tới hết hạn — mutation Q chứng minh đúng điểm này.
- **`CreateLinkedTokenSource` có thể ném `ObjectDisposedException`** khi phiên đã dọn `_lifetime`; bắt riêng và trả `false`. Không bắt thì lỗi dọn dẹp của phiên cũ thành exception ở caller.
- **Cổng concurrency đặt ở tầng dispatch, không ở `ClientSession`.** Mỗi phiên đã có `_writeLock` riêng; cổng `SemaphoreSlim(_dispatchConcurrency, …)` giới hạn *một đợt phát lệnh*, để peer chậm giữ một slot tối đa bằng hạn gửi của nó. Đây là giới hạn **per-call**, không phải trần toàn server — đừng mô tả mạnh hơn.
- **Giữ `await Task.WhenAll`**, không "bắn rồi quên": `sentCount` phải là số thật tại thời điểm trả về, đúng hợp đồng cũ. Đổi sang fire-and-forget sẽ làm con số đó thành vô nghĩa.
- **Bẫy test lần này (quan trọng):**
  - Seam đếm **mọi** gói thì vòng ping 5 s cũng chạm bộ đếm ⇒ test dispatch "song song" pass dù tuần tự. Seam chỉ được chặn đúng `PacketType.CmdLockInput`.
  - Vòng ping 5 s gặp lỗi ghi rồi `Close()` **hộ** test ⇒ mutation bỏ `Close()` vẫn xanh. Phải assert đóng trong **1 s**, không phải 5 s.
  - `NetworkStream` có thể bọc *huỷ do hết giờ đọc* thành `IOException` ⇒ `WaitForCloseAsync` báo "đã đóng" sai. Thêm `catch (IOException) when (cts.IsCancellationRequested)` trả `false`/`null` **trước** nhánh `IOException` cũ.
- Seam `ClientSession.WriteOverride` thay **bước ghi** (đang giữ lock), không thay đường quyết định; `TcpControlServer.SessionForTest` chỉ để lấy phiên thật. Ba kiểu seam: treo-bỏ-qua-token (mô phỏng write kẹt OS), treo-tôn-trọng-token (mô phỏng hết hạn giữa ghi), ném ngay (mô phỏng lỗi ghi).
- Vẫn giữ nguyên tắc cũ: sau khi phục hồi mutation phải build `--no-incremental`, nếu không sẽ chạy lại binary đã sửa dở.

### Sau WB-05R (bài học "phép chờ không được che lỗi")

- **Test trần phải có targets > limit.** 4 target với trần 4 chỉ chứng minh "song song"; bỏ gate vẫn xanh. Muốn chứng minh **có trần** thì phải thừa target, giữ writer bằng signal và đo `maxActive` bằng CAS.
- **Đừng chờ `active == N` khi định bắt lỗi vượt trần.** Bỏ gate thì `active` nhảy 0→5 trong một nhịp poll, phép chờ `== 2` hết giờ và test đỏ vì "chưa đầy 2 writer" thay vì "vượt trần". Chờ `>= N`, rồi khẳng định đỉnh bằng `Assert.True` có thông điệp nêu rõ lỗi. Đây là lần thứ ba trong chuỗi WB gặp dạng này (sau trickle test WB-04R và bộ đếm ping WB-05).
- **`Task.WaitAsync` trần chỉ báo "The operation has timed out".** Bọc thành helper `WithTimeoutAsync(task, because)` để một đợt gửi treo nói được nguyên nhân; nếu không, mutation Q2 trông giống lỗi hạ tầng.
- **Đếm "đã vào vùng ghi" có thể nhiễu khi huỷ đồng thời.** Khi Stop, `Close()` chạy song song với huỷ writer; một target chờ có thể kịp lấy gate rồi bị huỷ ngay mà không ghi byte nào. Phát biểu đúng và không race là "không frame nào ghi xong" (`completed == 0` + `sentCount == 0`), không phải `entered == 1`.
- **Test Stop không thay thế test nhánh lỗi ghi.** Mutation P2 (bỏ `Close()` khi lỗi ghi) vẫn để test Stop xanh, vì Stop đóng phiên theo vòng đời. Mỗi test chỉ nên được nhận cho đúng phát biểu nó chứng minh.
- Phía đối chứng rất đáng giá: sau khi caller huỷ, **target chờ phải vẫn mở** còn writer phải đóng. Một test chỉ khẳng định "đã đóng" sẽ không phân biệt được "đóng đúng chỗ" với "đóng tất cả".
- Lambda `async` trong test method bị xUnit analyzer báo `xUnit1030` nếu dùng `ConfigureAwait(false)`; tệp test này không dùng ở đâu khác nên bỏ hẳn cho build sạch.

## Trạng thái bàn giao

- WB-01: khảo sát xong, Codex kiểm chứng những điểm chính và viết kế hoạch.
- WB-02 / P0 + P1a: **đã được Codex chấp nhận** tại `fa08ab7` (chạy độc lập 41/41 pass). Branch `codex/nguyen-network-hardening`; commit `2b2fdf8` (code + test vòng 1), `0aba3c5` (docs vòng 1), `9da59bd` (sửa R1/R2 + test), `b1a73d5` (docs R).
- WB-03 / P1b: xong phần triển khai, **chờ Codex review**. Commit `4829a84` (code + test) + commit tài liệu riêng. Test 51/51 pass trên loopback macOS; chưa chạy Windows, chưa chạy 30 phiên, chưa build website.
- WB-03R: đã xử lý R1 (casing), **chờ review vòng 2**. 53/53 pass sau khi phục hồi mutation; chưa chuyển P2.
- WB-04 / P1c: deadline handshake + trần 64 kết nối, **đã được Codex chấp nhận** tại `cee9654` (chạy độc lập 67/67 pass). WB-04R đã sửa R1/R2 và cleanup; mutation I/M đỏ đúng test, mutation J âm tính có ghi lại.
- WB-05 / P2a: deadline gửi (chờ lock + ghi frame) và dispatch có concurrency hữu hạn, **đã được Codex chấp nhận** tại `ba3dfb7` (chạy độc lập 79/79 pass). WB-05R bổ sung bằng chứng trần dispatch và huỷ khi đang chạy.
- WB-06 / P2b1: pending ledger + cổng ACK, **98/98 pass**, **CHỜ REVIEW** (OC-01 đã sửa ACK theo action, TTL countdown và ownership ledger; commit `7a89cac`). Mutation S/U/V của WB-06 và W/X/X2/Y/Z của OC-01 đỏ đúng test. Chưa chuyển P2b2 (ACK timeout/retry/idempotency).
- WB-09 / P2d2 T1–T2: `attempt` trên wire + cổng attempt của ledger, **182/182 pass**, **đã nghiệm thu loopback** (Codex, `8caf06a`/`f85a7d1`). Base `1dcc55b`.
- WB-10 / P2d2 T3: sổ descriptor retry 128/10 phút, 193/193 pass nhưng **CHƯA NGHIỆM THU** — Codex review `8b98492`/`bfac55` nêu R1–R3. Base `f85a7d1`.
- WB-10R / P2d2 T3: sửa R1–R3 (đồng hồ đơn điệu tách UTC audit; kết quả ghép theo registration; không mất terminal trong cửa sổ đăng ký), **198/198 pass, 34 s**, **CHỜ REVIEW LẠI**. T4–T8 **chưa làm**; không bật retry.
- Việc tiếp theo (chưa làm): P2d2 T4–T8 — quyết định retry, `POST /api/control/retry`, Agent snapshot/duplicate, registry theo `CurrentLocked`, integration + log `ACK-RETRY`/`ACK-STALE`/`ACK-SNAPSHOT`. **T5 phải sau cả T6 và T7.** Chỉ bắt đầu sau khi T3 được duyệt.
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

## WB-05 / P2a đã triển khai — chờ review

Một hạn gửi duy nhất (`TcpSendTimeoutMs = 2000`) bọc cả chờ write lock lẫn ghi frame, liên kết `ct` của caller và `_lifetime` của phiên; dispatch nhiều máy dùng cổng `SemaphoreSlim(MaxDispatchConcurrency = 8)` để peer chậm không chặn peer khỏe. Huỷ khi còn chờ lock ⇒ `false` không đóng phiên; lỗi/huỷ trong vùng ghi ⇒ `Close()` để không tái sử dụng stream mất đồng bộ. `PacketFramer.WriteFrameAsync` được tách ra, `WritePacketAsync` giữ nguyên chữ ký nên phía Agent không đổi. API lệnh công khai nhận thêm `CancellationToken ct = default` ở cuối — caller cũ không phải sửa.

Kết quả: build 0 warning/0 error, **75/75 pass** (lặp 3 lần). Mutation N (dispatch tuần tự), O (đóng phiên khi huỷ lúc chờ lock), P (không đóng khi ghi lỗi), Q (bỏ `_lifetime`) đều đỏ đúng test. Hai lần mutation đầu **đỏ/xanh vì lý do sai** và đã sửa: seam đếm cả gói ping, và vòng ping 5 s `Close()` hộ test — xem mục P2a ở trên.

Trạng thái: **CHỜ REVIEW**, chưa chuyển P2b. Giới hạn: `sentCount` vẫn chỉ là "đã ghi lên socket"; hạn gửi chưa kiểm chứng trên driver NIC Windows thật (test dùng seam); cổng concurrency là per-call chứ không phải trần toàn server; chưa Windows/30 máy/website/benchmark.

## WB-05R — bổ sung bằng chứng, chờ review vòng 2

Codex chạy độc lập 75/75 pass tại `b1c20db`, không thấy lỗi chức năng, nhưng chưa đóng P2a: test cũ có 4 target với trần 4 nên bỏ gate vẫn xanh, và test "sau Stop" không chạm đường huỷ của đợt đang chạy.

Đã thêm 4 test, **không sửa sản phẩm** (không test nào phát hiện lỗi):
- `Dispatch_TargetsExceedConcurrency_NeverExceedsLimit` — 5 target/trần 2, writer bỏ qua token, đo `maxActive`/`entered`, cửa sổ âm 150 ms, sau release `dispatch = 5`.
- `Dispatch_ServerStopWhileWriting_CancelsWaitingTargetsWithoutWriting` — trần 1, 3 target, Stop khi writer đang ghi: `dispatch = 0`, `active = 0`, `completed = 0`.
- `Dispatch_CallerCancelWhileWriting_StopsWaitingTargetsAndKeepsThemOpen` — caller huỷ khi đang ghi: writer đóng, **hai target chờ vẫn mở**, `entered = 1`.
- `Send_CallerCancelledDuringWrite_ClosesSession` — huỷ giữa write ⇒ đóng phiên trong 1 s với hạn gửi 30 s.

Mutation: **R** (bỏ gate) đỏ với "đỉnh writer đồng thời là 5 nhưng trần mỗi đợt là 2 — trần bị vượt"; **P2** (bỏ `Close()` khi lỗi ghi) đỏ 4/5, test Stop vẫn xanh và đó là điều đúng; **Q2** (bỏ `_lifetime`) làm test Stop treo, đỏ với "đợt gửi không kết thúc sau khi Stop". Mutation R lần đầu đỏ vì lý do sai (`active == 2` hết giờ) — đã đổi sang `active >= 2` + `Assert.True`.

Kết quả: build 0 warning/0 error, **79/79 pass** (lặp 3 lần). Trạng thái: **CHỜ REVIEW vòng 2**, chưa chuyển P2b. Giới hạn: trần per-call; seam chỉ chứng minh cooperative cancellation; chưa Windows/30 máy/benchmark.

### Codex nghiệm thu WB-05R và giao WB-06

79/79 pass độc lập tại `01f9f3f`, P2a được chấp nhận. Trần dispatch là mỗi đợt, không phải toàn server. Khi sửa test có task giữ bằng signal, giữ handle ngoài try và await cleanup trong finally. WB-06 chỉ correlation ACK + pending có giới hạn/expiry, không retry/OS. CommandId/AlertId đã có trên wire; thiếu sổ theo dõi phía server, không phải thiếu ID.

## WB-06 / P2b1 — pending ledger và cổng ACK

Cổng ACK có **hai tầng**: (1) danh tính phiên — `ack.ClientId` phải khớp `ClientId` của phiên (WB-03R), (2) **sổ lệnh** — phải tồn tại lệnh đã phát tới đúng phiên với đúng `CommandId`. Tầng 2 chạy trước mọi side effect registry/telemetry, và trả `Accepted` / `UnknownCommand` / `WrongSession` / `WrongType` / `Duplicate`.

Thứ tự kiểm trong `TryAccept` quan trọng: **tồn tại → đúng phiên → đúng loại → chưa thấy loại này**. Đảo "đúng phiên" lên trước "tồn tại" sẽ làm ACK giả báo `WrongSession` (tiết lộ rằng ID có thật).

### Ba cái bẫy đã sập

1. **Đăng ký phải trước khi ghi.** ACK có thể về trước khi `await SendPacketAsync` trả về. Đăng ký sau khi ghi ⇒ mất đúng những ACK nhanh nhất. Mutation V (bỏ `TryRegister`) làm `Ack_ArrivingDuringWrite…` đỏ.
2. **Thu hồi phải chỉ khi ghi không trọn.** Bản đầu `Remove` vô điều kiện trong `finally` với lý do "ACK nhanh đã tiêu thụ thì Remove là no-op" — **sai**: ACK gần như luôn đến *sau* khi ghi trả về, nên Remove vô điều kiện xoá entry trước khi ACK tới và mọi ACK thành `UnknownCommand` (12 test đỏ). Đúng là `if (registered && !sent)`. Mutation U ghim lại.
3. **"Đủ bộ loại ACK" không phải điều kiện gỡ entry.** Lệnh tắt máy có 3 loại hợp lệ nhưng Agent chỉ đi **một** nhánh; điều kiện `Seen.Count == Expected.Count` không bao giờ đúng ⇒ entry sống tới hết TTL. Dùng `IsTerminal` (loại ACK khép lại lệnh).

### Spec phải đúng theo payload, không theo "mọi loại có thể"

Lệnh khoá phát `locked: true` thì Agent chỉ ACK `LOCK`. Cho `ExpectedAckTypes = { LOCK, UNLOCK }` sẽ chấp nhận một ACK `UNLOCK` **sai nghĩa** (mutation thực tế: ACK sai loại lọt qua và tắt khoá). Dùng `locked ? "LOCK" : "UNLOCK"`.

### `Success = false`

Phải chặn ở **ba** nơi, không chỉ một: `WorkstationRegistry.UpdateAckState` (không bật cờ), `TelemetryService.RecordAlertAck` (không đếm "đã đọc"), và nhật ký (category `ACK-FAIL` để không lẫn với ACK thành công). Chỉ sửa registry là chưa đủ — alert vẫn bị tính là đã đọc.

### Quy trình

- **Không `git checkout --` trên tệp đang chứa thay đổi chưa commit** để phục hồi mutation. Việc này đã xoá mất cổng ACK vừa viết trong `ClientSession.cs`. Sao lưu ra `/tmp` trước, rồi `cp` ngược lại.
- Sửa file lớn bằng `perl -0pi` có thể **âm thầm không khớp** và làm rơi dòng lân cận (đã làm mất `_registry.UpdateAckState(ack)`), mà build vẫn xanh. Sau mỗi lần sửa hàng loạt phải đọc lại vùng vừa sửa, và tin test chứ không tin build.
- Test cũ không gắn lệnh (ACK với `CommandId` tuỳ ý) là **phát hiện đúng**, không phải phiền toái: chúng đỏ ngay khi bật cổng, xác nhận cổng có hiệu lực. Sửa fixture bằng cách phát lệnh thật rồi đọc `CommandId` từ frame, giữ nguyên assertion P1.

## OC-01 / WB-06R — sửa review WB-06

### ACK phải theo action, không theo "mọi nhánh có thể"

`SendShutdownCommandAsync` từng dùng chung `{ SHUTDOWN, SHUTDOWN_COMPLETED, CANCEL_SHUTDOWN }` cho cả action shutdown và cancel. Agent thực tế chỉ đi **một** nhánh: cancel trả `CANCEL_SHUTDOWN` rồi return; shutdown trả `SHUTDOWN` rồi `SHUTDOWN_COMPLETED` sau countdown. Vì vậy spec phải là:

- cancel: `{ CANCEL_SHUTDOWN }`, terminal `CANCEL_SHUTDOWN`;
- shutdown: `{ SHUTDOWN, SHUTDOWN_COMPLETED }`, terminal `SHUTDOWN_COMPLETED`, **không** nhận `CANCEL_SHUTDOWN`.

Bài học lặp lại từ lệnh khoá: tập loại ACK phải suy từ payload/action thực tế, không phải hợp của mọi loại "có thể" trong enum.

### `DefaultTtl` là cửa sổ chờ ACK, không phải tổng hạn lệnh

Agent clamp countdown 5..300 s, nên `SHUTDOWN_COMPLETED` có thể tới sau 30 s. Shutdown dùng `_pendingTtl + DelaySeconds` (tối đa 330 s); cancel/lock/alert vẫn 30 s. Muốn test không chờ thật: `PendingCommandLedger` nhận `Func<DateTimeOffset>`; harness truyền `ledgerClock`, test đẩy 200 s rồi 100 s và kiểm cả ACK khởi đầu lẫn ACK hoàn tất. Thêm case expiry ở 5 + 30 + 1 s để chứng minh hạn **hữu hạn**, không chỉ "đủ dài".

### Ownership khi trùng key

`TryRegister` phải **từ chối** key `(ClientId, CommandId)` đang sống, không gán đè entry. `Remove(session, id)` phải so `ReferenceEquals(entry.Session, session)` trước khi xoá; `RemoveForSession` đã đúng từ trước. Test dùng hai phiên thật cùng `ClientId`: đăng ký key cho phiên mới, thử đăng ký trùng từ phiên cũ, rồi gọi cleanup/Remove của phiên cũ — entry phiên mới phải còn và ACK phiên mới vẫn `Accepted`.

### Barrier pong phải có marker tăng dần

`BarrierAsync` cũ dùng `pingMs` cố định; lần gọi thứ hai thấy `PingMs` cũ đã đủ lớn nên trả về trước khi ACK mới được xử lý. Dùng `Interlocked.Add` trên một marker tăng dần cho mỗi lần barrier; không truyền ngưỡng thủ công.

### Bài học mutation

Mutation W (dùng lại bộ ACK chung) lần đầu chỉ làm test cancel đỏ; test chiều ngược vẫn xanh vì `CANCEL_SHUTDOWN` bị chấp nhận nhưng trạng thái cuối `IsShutdownPending` vẫn false. Phải assert **dấu hiệu bị từ chối** (`LastAckDetail` không đổi + log "loại ACK không thuộc lệnh"), không chỉ trạng thái cuối. Tương tự, test expiry phải assert `LastAckDetail`/log, nếu không ACK được chấp nhận cũng cho ra cùng trạng thái cuối và sổ 0.

Kết quả OC-01: **98/98 pass**, build 0 warning/0 error, commit `7a89cac`. Mutation W/X/X2/Y/Z đều đỏ đúng case; chi tiết trong `04-kiem-thu/2026-12-07-oc-01.md`. Trạng thái **CHỜ REVIEW**, chưa chuyển P2b2.

### Codex nghiệm thu OC-01 / giao OC-02

98/98 pass độc lập tại `dd1dc4c`, P2b1 chấp nhận. OC-02 làm idempotency Agent trước retry Server, phạm vi đầy đủ ở tracker. Một failure chưa lưu tên trong OC-01 vẫn là quan sát chưa giải thích: từ nay lưu full output/TRX, không chỉ tail; không lặp 70 full suite/50 subset khi không có giả thuyết mới. Báo cáo phải phân biệt lần chạy của executor và reviewer.

## OC-02 / P2b2 — chống thực thi lặp phía Agent

### Khóa theo gói lệnh + ID, fingerprint theo nội dung

Sổ dùng `(CommandFamily, CommandId/AlertId)`, ID phân biệt hoa/thường. Family theo **gói lệnh** (Lock/Shutdown/Alert), nên cùng ID cho shutdown và cancel là xung đột nội dung. Fingerprint là JSON các trường ảnh hưởng hành vi, bỏ timestamp. Cùng khóa + fingerprint khác phải gửi ACK `Success=false` và **không** chạy payload mới; không ghi đè entry cũ.

Hệ quả test: test cũ dùng cùng `CommandId` cho shutdown rồi cancel phải đổi ID cancel. Không nới điều kiện để test cũ xanh, vì làm vậy sẽ cho phép hai payload khác nhau dưới cùng ID.

### Entry đang chạy không bị đẩy ra

Retention tính từ lúc **hoàn tất** (mặc định 10 phút), đủ phủ countdown tối đa 300 s. Khi sổ đầy thì từ chối lệnh mới, kể cả cancel; tuyệt đối không evict entry `Running` để lấy chỗ. Đây là lựa chọn an toàn nhưng có giá: nếu một task/ACK treo, sổ có thể đầy và mọi lệnh mới bị từ chối. Phải ghi rõ trong giới hạn.

### Không replay ACK lịch sử

Duplicate im lặng, không gửi lại ACK cũ. Replay ACK `LOCK` sau một `UNLOCK` mới có thể đẩy registry Server về trạng thái khóa sai. Gói này chưa có retry Server nên bỏ replay an toàn hơn. Nếu ACK đầu mất, entry phía Agent vẫn nhớ đã thực thi; Server chờ TTL.

### Lỗi ACK không được xoá ký ức

Mọi ACK đi qua `SendAckSafeAsync`. Callback ném lỗi ⇒ nuốt lỗi, entry vẫn được đóng trong `finally`; duplicate sau đó vẫn bị chặn. Với shutdown, countdown vẫn chạy tiếp. Với alert, task vẫn kết thúc và entry completed.

### Ownership CTS countdown

Mỗi shutdown tạo CTS mới, chuyển `_shutdownCts`/target dưới gate **trước** khi huỷ CTS cũ. Task chỉ được xoá target và gửi `SHUTDOWN_COMPLETED` nếu CTS của nó vẫn là CTS hiện tại. Task cũ bị thay thế/huỷ chỉ dispose CTS của mình, không chạm lệnh mới. `TryCancel` bỏ qua `ObjectDisposedException` vì task có thể đã tự kết thúc và dispose trước khi lệnh huỷ tới.

### Test scheduler phải chờ task thật chạy

Test duplicate shutdown từng đỏ `delay.Count` 1 thay vì 2 vì `Task.Run` của countdown mới chưa kịp gọi seam delay. Không sửa code; thêm `WaitForCountAsync` để chờ scheduler. Bài học: seam delay/clock điều khiển vẫn phải chờ task được schedule, không giả định `Task.Run` chạy đồng bộ.

Lần đỏ capacity đầu tiên là test kỳ vọng sai: sổ đầy thì cancel cũng bị từ chối theo chính sách. Sửa kỳ vọng test, không nới code. Cả hai lần đỏ đều giữ full stdout/TRX và phân tích đúng test; không lặp full suite để che lỗi.

Kết quả OC-02: **108/108 pass**, build 0 warning/0 error, commit code/test `7196749`. Mutation M1 (duplicate chạy lại) đỏ 7/14; M2 (bỏ chặn cùng ID khác payload) đỏ 3/3. Chi tiết trong `04-kiem-thu/2026-12-07-oc-02.md`. Trạng thái **CHỜ REVIEW**, chưa chuyển phase.

## OC-02R — ID explicit-invalid không được bỏ qua sổ

### Explicit-invalid khác missing field

Ba nhánh `IsNullOrWhiteSpace(ID)` từng thực thi ngoài sổ vì gọi đó là "legacy"; Codex chứng minh không có bằng chứng. Model có initializer sinh GUID: JSON **thiếu field** ⇒ initializer sinh ID; JSON có field `null`/`""`/whitespace ⇒ explicit-invalid. Không được suy từ test cũ không gán ID. Không tự sinh ID thay payload lỗi.

### Từ chối trước mọi tác động

Lock/unlock invalid: không đổi `_isLocked`, không ACK success. Shutdown/cancel invalid: không tạo/không thay/không huỷ countdown, không gọi OS. Alert invalid: không đặt active alert, không tạo task/popup, không thay popup đang hiện. Không vào sổ nên không chiếm capacity; capacity 1 + invalid rồi valid vẫn chạy.

ACK từ chối `Success=false` mang ID gốc (null → rỗng) chỉ để chẩn đoán; Server không correlate được nếu không có pending. Không được coi ACK này là hoàn tất lệnh.

### Test bằng scheduler/state cũ

Giữ regression Codex empty/whitespace; thêm null cho lock, null/whitespace cho shutdown và cancel, null/empty/whitespace cho alert. Test shutdown dùng countdown hợp lệ 25 s rồi invalid không được reset/huỷ; test alert dùng popup gốc rồi invalid không được thay/tạo task. Mutation R1 (bỏ cổng lock bằng `if (false)`) đỏ 3/3.

Kết quả OC-02R: **115/115 pass**, build 0 warning/0 error, code/test `ef33a07`. Chi tiết trong `04-kiem-thu/2026-12-07-oc-02r.md`. Trạng thái **CHỜ REVIEW**. Capacity đầy vẫn chặn cả cancel/unlock — giới hạn vận hành phải xử lý trước OS thật, chưa mở ở gói này.

### Codex nghiệm thu OC-02R / OC-03

115/115 pass độc lập tại `17778cf`; P2b2 chấp nhận trong giới hạn đã ghi. OC-03 chỉ heartbeat Server, chưa retry. PONG giả đang dùng trong helper test phải được thay khi thêm correlation; không mở lỗ production để giữ helper cũ. Theo task cuối tracker.

## OC-03 / P2c1 — Heartbeat Server phải khớp probe thật

### Một probe, token tuần tự, RTT đơn điệu

Sau handshake mới bắt đầu PING. Mỗi phiên chỉ một probe đang chờ; `SentAtUnixMs` là token tăng dần trong phiên, không phải giờ peer. PONG chỉ được nhận khi `IsPong=true` và token khớp đúng probe đang chờ. PONG không có probe/sai/cũ/lặp bị bỏ qua, không cập nhật `PingMs`. RTT dùng `Stopwatch.GetElapsedTime`; không trừ timestamp peer. Đặt pending trước khi gửi để PONG đến trong lúc `SendPacketAsync` chưa trả vẫn hoàn tất đúng probe.

Hệ quả: `SentAtUnixMs` đổi nghĩa trên thực tế thành token correlation, dù tên trường vẫn cũ. Không đổi schema/wire. Nếu công cụ ngoài từng đọc trường này như Unix time thật thì phải sửa; Agent hiện chỉ echo.

### Timeout là đóng phiên, không phải retry

`TcpPongTimeoutMs = 5000` cùng interval 5000 là quyết định thiết kế, chưa đo LAN. Nếu ghi PING nhanh, phát hiện muộn nhất khoảng interval + timeout (10 s) kể từ PONG cuối; bound thực tế phải cộng thêm thời gian chờ/ghi PING (`TcpSendTimeoutMs`, mặc định 2 s) và độ trễ scheduler, nên 10 s không phải hard upper bound. Hết hạn thì `Close()` socket; `RunSessionAsync` thu hồi pending, slot, registry. Chỉ phiên đang là hiện hành mới bị `OnSessionClosed` đánh dấu ngắt, nên phiên cũ timeout không đóng phiên mới. Stop/cancel làm `WaitAsync` ném cancel, không để timer/task mồ côi. Giữ deadline gửi P2a.

### Test barrier cũ không được dùng PONG bịa

PONG bịa trước đây vừa là barrier vừa cập nhật RTT; sau OC-03 nó là unsolicited PONG và bị bỏ qua, có thể làm test treo. Đổi helper sang `FrameBarrierAsync`: gửi ScreenFrame thật rồi chờ `TotalFramesReceived` tăng. TCP bảo toàn thứ tự nên ACK gửi trước đã được xử lý; không nới production gate, không xóa assertion P1. `ValidSession` chờ trực tiếp bộ đếm frame. Heartbeat test dùng `AnswerNextProbeAsync` đọc PING thật và echo đúng token.

### Mutation phải quan sát probe kế tiếp

Mutation bỏ correlation lần đầu không đỏ vì test chỉ so `LastAcceptedProbeId` với token cũ — trùng giá trị nên không phân biệt. Thêm assertion "không có PING mới trong 120 ms" mới bắt được việc probe thứ hai bị hoàn tất oan. Bài học: test correlation phải chứng minh probe đang chờ vẫn pending, không chỉ nhìn giá trị RTT/token đã ghi. Lần đỏ đầu của test replacement cũng là lỗi test: tự sleep 300 ms sau khi trả probe trong khi timeout phiên mới 250 ms; sửa bằng trả probe liên tiếp để vượt hạn phiên cũ, không sửa code.

Kết quả OC-03: **120/120 pass**, build 0 warning/0 error, code/test `2e7c2f4`; lặp heartbeat 5 lần đều 5/5. Mutation H1 (bỏ đóng khi timeout) đỏ silent-peer; H2 (bỏ đối chiếu token) đỏ stale/duplicate. Chi tiết trong `04-kiem-thu/2026-12-07-oc-03.md`. Trạng thái **CHỜ REVIEW**. Test không thuộc OC-03 dùng interval 60 s để PING không nhiễu `WriteOverride`; chưa soak heartbeat chen giữa mọi loại traffic.

### Codex nghiệm thu OC-03 / giao OC-04

120/120 pass độc lập tại `274b820`; P2c1 chấp nhận. Hạn phát hiện heartbeat phải tính cả send budget, không chỉ interval+PONG timeout. OC-04 xử lý vòng đời/write deadline/ACK ownership Agent; watchdog và retry chưa làm. Đọc task cuối tracker trước sửa.

## OC-04 / P2c2 — Vòng đời TCP Agent phải có owner và deadline

### Một phiên = một owner

Mỗi kết nối Agent có `TcpConnection` riêng (socket, stream, write lock, cờ đóng). Khi `WhenAny(sender, receiver)` xong hoặc Stop/connect lỗi sớm: cancel token phiên, `Abort()` socket để bỏ chặn read/write, `await`/quan sát cả hai vòng rồi mới reconnect. Không dùng `Task.Run` rời rạc; không bỏ task phiên chạy ngầm.

`RunAsync` liên kết capture loop + connection loop bằng CTS chung; một bên dừng thì cancel và await bên còn lại. Nếu không làm vậy, Stop có thể rời connection loop nhưng capture loop vẫn sống.

### Deadline mọi đường ghi

Handshake, frame đầu, frame thường, ACK, PONG đều đi qua một hàm ghi có hạn duy nhất cho cả chờ lock lẫn write (`TcpSendTimeoutMs`, mặc định 2 s). CTS gửi liên kết token caller + token vòng đời phiên, nên Stop/EOF/Abort huỷ được cả ACK nền đang chờ lock hoặc đang ghi (không chỉ chờ hết deadline). Chờ lock quá hạn: chưa ghi byte nào, chỉ kết thúc phiên. Vào vùng ghi rồi lỗi/hết hạn: đóng đúng phiên vì framing có thể dở. Frame đầu chỉ gửi sau handshake; `_isConnected` chỉ bật sau frame đầu và `LatestFrameSlot.Clear()` để không gửi frame phiên cũ.

### ACK phải gắn phiên nguồn

Callback ACK của executor không có tham số phiên và có thể chạy nền sau reconnect. Dùng `AsyncLocal<TcpConnection?>` bọc phạm vi xử lý gói lệnh; callback chỉ ghi vào connection đó, không đụng `_activeConnection` hiện hành. Nếu đổi sang connection hiện hành, ACK cũ sẽ lọt stream mới hoặc đóng nhầm phiên mới.

### Mutation/giới hạn

M1 bỏ await cleanup đỏ `Eof_OneLoopEnds` (reconnect khi sender cũ còn chạy). M2 gắn ACK vào active connection đỏ `ShutdownAckFromOldSession` (ACK cũ lọt stream mới). M3 bỏ `CancelAfter` đỏ `SlowHandshakeWrite`. OC-04R R1 (bỏ liên kết token phiên trong CTS gửi) đỏ 3/4 test ACK-pending (Stop đang ghi, EOF khi ACK nền đang ghi, Stop khi ACK chờ lock); test "ACK nền chờ lock rồi EOF/reconnect" vẫn xanh vì receiver bị block bởi ACK chờ lock nên không đọc EOF trong kịch bản đó — giới hạn của mutation/test, không phải bằng chứng đường này đúng nếu không có session token.

Giới hạn: chưa watchdog fail-safe khi còn kết nối nhưng im, chưa backoff/jitter, chưa retry ACK/lệnh, chưa integration thật Agent↔TcpControlServer cho ACK reconnect, không OS thật/Windows/LAN/30 máy/TLS/benchmark. CTS/`SemaphoreSlim` phiên không dispose để tránh race với callback nền còn giữ reference; socket đóng và phiên không tái sử dụng. Không khẳng định leak OS handle ở cấu hình hiện tại (`SemaphoreSlim` chỉ cấp wait handle khi contended). Correction OC-03: bound heartbeat là `interval + send budget + pong timeout + scheduler delay`; 10 s chỉ khi gửi nhanh.

### Codex nghiệm thu OC-04R / OC-05

133/133 pass độc lập tại `d24f86e`, P2c2 chấp nhận. Test EOF background ACK chờ lock không chứng minh token cancellation khi mutation còn xanh; đọc review để hiệu chỉnh diễn giải. OC-05 watchdog/fail-safe phải độc lập vòng reconnect và không reset chỉ vì TCP connect/ghi frame thành công.

### OC-05 / P2c3 (đã triển khai, CHỜ REVIEW)

- Liveness Agent đo bằng mốc đơn điệu (`Stopwatch`) từ inbound hợp lệ đã parse/dispatch trên connection active (`PingPong` không phải pong, `CmdLockInput/Alert/Shutdown/StreamConfig` parse được). Không reset mốc khi TCP connect/handshake/ghi JPEG.
- Watchdog (`PeriodicTimer` 250ms) thuộc `RunAsync`, được await khi stop. Quá `TcpInboundLivenessTimeoutMs` (mặc định 15s, thiết kế tương thích heartbeat server 5+2+5s, chưa đo LAN) thì abort đúng connection active để reconnect. Callback/phiên cũ không được mark/abort phiên mới (`ReferenceEquals`).
- Fail-safe unlock chạy độc lập reconnect: khi locked và quá `FailSafeUnlockSeconds` thì `TriggerFailSafeUnlockIfDisconnected()` ngay cả khi đang reconnect hoặc session im nhưng chưa bị abort. `FailSafeUnlockSeconds` lấy từ LOCK payload, clamp 1..300s.
- Stop chủ động unlock mô phỏng để không kẹt lock. Sau fail-safe, LOCK mới (ID mới) có hiệu lực; duplicate LOCK cũ vẫn bị chặn bởi sổ chống lặp.
- Giới hạn: không retry/backoff/ACK replay/TLS/UI/OS thật/benchmark. Nếu fail-safe < liveness timeout, unlock đúng hạn nhưng abort session im có thể trễ hơn tới liveness timeout.

### OC-05R — hai đồng hồ, disposition trước khi đổi policy (08/12/2026)

Review Codex `9d2e789` tìm ra hai lỗi thật trong OC-05. Xem `04-kiem-thu/2026-12-08-oc-05r.md` để có số liệu đầy đủ.

**Lỗi 1 — policy đổi sau lệnh bị từ chối.** `CommandReceiverLoopAsync` parse LOCK, dispatch, rồi áp `ApplyLockPolicy(cmd.FailSafeUnlockSeconds)` bất kể executor có thực thi hay không. LOCK `CommandId` rỗng bị từ chối vẫn đẩy policy 1 s → 300 s. Sửa: executor trả `CommandDisposition { Applied, Duplicate, Rejected }` (thêm cho cả `ExecuteShutdownCommandAsync`, `ExecuteEmergencyAlert`); policy **chỉ** đổi khi `Applied`; `MarkInboundLiveness` return sớm khi `Rejected`.

Phân biệt quan trọng: `Duplicate` **là** inbound hợp lệ (Server thật sự đang phục vụ, gói đến đúng phiên) nên vẫn gia hạn liveness — chỉ `Rejected` mới không. Nếu gộp duplicate vào rejected, Server gửi lại cùng một lệnh nhiều lần sẽ khiến Agent tự abort phiên khỏe mạnh.

**Lỗi 2 — một đồng hồ phục vụ hai mục đích.** `_lastInboundTicks` vừa là mốc fail-safe (toàn Agent) vừa là mốc abort liveness. Sau lần timeout đầu nó đã quá hạn, nên phiên reconnect bị abort ngay tick 250 ms — trước PING đầu. Hai khái niệm khác nhau **phải** có hai đồng hồ:

- Fail-safe: mốc inbound hợp lệ cuối của **toàn Agent**, không bao giờ reset khi connect/reconnect. Đây là điều OC-05 hứa.
- Liveness: mốc của **phiên đang hoạt động**. Phiên mới lấy `_activeSessionActivatedTicks` làm base và được **grace riêng** (`2 × liveness`, chừa biên độ PING 5 s + send 2 s + pong 5 s < 30 s ở mặc định). Có inbound hợp lệ rồi thì quay về `lastInbound` + `liveness`.

Ai sửa watchdog sau này: đừng "hợp nhất cho gọn" hai đồng hồ. Gộp lại là tái tạo đúng lỗi finding #2, và `StaleAgentClock_NewSessionStillGetsItsOwnInboundGrace` sẽ đỏ.

**Bẫy test đáng nhớ.** Case reconnect ban đầu pass ở cả code đúng lẫn mutation, vì cửa sổ abort của hai phiên trùng nhau: mutation giết phiên mới sớm nhưng fail-safe vẫn bắn unlock tại cùng thời điểm. Cách pin tất định là dựng **một** phiên với mốc khởi tạo đã cũ — tạo Agent trước `RunAsync` vài giây, không cần seam production nào. Bài học: khi mutation xanh, kiểm tra lại *kịch bản* có thật sự quan sát được khác biệt không, trước khi kết luận code đúng.

**Hiệu chỉnh nhận định cũ về build (OC-05R2).** Log OC-05R từng viết "`dotnet test` không rebuild khi chỉ đổi nội dung file". **Sai, đã sửa.** `dotnet test` build mặc định; với `--no-restore -m:1 -p:UseSharedCompilation=false` nó vẫn chạy target Build. OC-05R2 kiểm chứng trực tiếp: chèn `#error` vào `TcpClientAgent.cs`, đặt mtime file nguồn **bằng đúng** mtime `Nega.Agent.dll`, rồi build — MSBuild vẫn báo `error CS1029` (tức đã biên dịch lại). Vậy giả thuyết "mtime trùng nên bỏ qua compile" **không đúng** với cấu hình này.

Sự cố thật ở OC-05R chỉ còn mô tả được đúng như đã quan sát: sau khi khôi phục source bằng `cp`, một lần chạy suite cho kết quả **đỏ y hệt mutation** dù source đã sạch, và lần chạy sau (sau rebuild) thì xanh. Nguyên nhân chính xác **chưa xác định được**; ghi nhận là sự cố build/timestamp chưa giải thích hết, không phải quy tắc chung. Cách phòng thực dụng: sau khi sửa/khôi phục source, chạy `dotnet build --no-incremental` một lần rồi mới đọc kết quả test, và nếu kết quả trùng khớp một cách đáng ngờ với mutation vừa thử thì kiểm tra lại build trước khi kết luận.

### Bàn giao OpenCode → WorkBuddy (08/12/2026)

OC-05 do **OpenCode** triển khai (`1e7b362`), **Codex** review (`9d2e789`). OpenCode hết quota khi đang sửa OC-05R; worktree còn diff dở **không build được** (`TcpClientAgent` gọi `ExecuteEmergencyAlertWithDisposition` không tồn tại, `RemoteControlExecutor` có đuôi rác lặp của `TryRunOsCommand`). WorkBuddy tiếp nhận: đọc diff, cắt đuôi rác, thay lời gọi không tồn tại bằng cách cho `ExecuteEmergencyAlert` trả disposition, hoàn thiện watchdog + test, rồi nghiệm chứng bằng mutation. Bài học quy trình: WIP chưa build là bình thường khi bàn giao giữa đường — đọc `git diff` trước, **không** reset, **không** làm lại từ đầu; nhưng cũng **không** tin WIP là đã kiểm chứng.

### OC-05R2 — commit trước ACK, và integration thật với TcpControlServer (09/12/2026)

Chi tiết + số liệu: `04-kiem-thu/2026-12-08-oc-05r2.md`.

**Lỗi thứ tự.** `ExecuteLockCommandAsync` đặt `_isLocked` rồi `await SendAckSafeAsync`, còn Agent chỉ `ApplyLockPolicy` **sau** await đó. ACK nghẽn ⇒ máy đã khóa nhưng policy/mốc vẫn là bộ cũ ⇒ watchdog mở khóa ngay. Sửa: executor nhận callback `onLockApplied` (tham số tuỳ chọn cuối, không phá caller cũ) chạy **đồng bộ trước khi ghi ACK**; Agent đặt policy + mốc trong callback ấy. Thêm `MarkApplied()` + `Snapshot()` để watchdog đọc `(locked, applied)` **một lần** thay vì đọc `IsLocked` rồi đọc policy ở hai thời điểm. **OC-05R3 đã bỏ `MarkApplied()`/`Snapshot()`**: chúng chỉ đặt một chiều và không đại diện cho một thế hệ trạng thái; xem mục OC-05R3 bên dưới.

Ai sửa chỗ này sau: commit **phải** trước ACK. Đảo lại là tái tạo đúng lỗi, và `SlowAck_AfterNewLockAccepted_...` sẽ đỏ (đã kiểm chứng bằng mutation R1).

**Bẫy test đáng nhớ (lần 2).** Test chờ `IsLocked` để biết executor đã nhận LOCK mới — sai, vì LOCK nền đã khóa sẵn nên điều kiện đúng ngay. Chạy đơn lẻ xanh, chạy cả lớp đỏ 3/3. Chẩn đoán bằng timestamp cho thấy test đọc policy **trước** khi executor xử lý lệnh. Quy tắc: điều kiện chờ phải là đại lượng **do chính hành động đang đo thay đổi**, không phải cái đã đúng sẵn.

**Bẫy test đáng nhớ (lần 3).** Integration đặt PING Server 2 s nhưng liveness Agent 1.5 s rồi khẳng định "không reconnect" → đỏ 3 lần kết nối. Trace cho thấy **Agent abort đúng** (`noSess=1724 > grace=1500`): liveness ngắn hơn chu kỳ PING thì abort phiên "khỏe" là hành vi đúng. Sửa **tham số test** (PING 400 ms < liveness 2.5 s), **không** sửa sản phẩm. Khi integration đỏ, xác định bên nào sai trước khi sửa code.

**Integration thật.** `TcpClientAgentServerIntegrationTests` chạy Agent thật ↔ `TcpControlServer` thật trên loopback (3 case): sống qua nhiều heartbeat, LOCK/UNLOCK có ACK thật rồi reconnect và phục vụ lại, silent reconnect vẫn unlock đúng hạn. Để quan sát PONG **thật** cần hook `PongCountForTest` (tăng sau khi ghi PONG thành công) — không có hook thì test buộc phải tự bịa PONG.

**graphify.** Skill thật nằm ở `/Users/caotiendattx/Developer/Foundation-Project/.agents/skills/graphify/SKILL.md` (dự án khác); máy **chưa cài** binary (`which graphify` → not found) và dự án này **không** có `graphify-out/`. Không cài mới (ngoài phạm vi) ⇒ rà caller **thủ công**. Lần sau nếu cần: cài graphify rồi `graphify query "..."` trên repo này mới có giá trị; đừng nhắc tên skill mà không chạy.

### OC-05R3 — một snapshot fail-safe, thứ tự publish phiên, callback theo nguồn (09/12/2026)

Chi tiết + số liệu: `04-kiem-thu/2026-12-09-oc-05r3.md`. Base `876dcc0`/`4371f42`, code/test `d251442`.

**Đừng đọc rời trạng thái fail-safe.** Ba đại lượng `locked`, `FailSafeSeconds`, mốc inbound phải đến từ **cùng một** instance bất biến (`FailSafeState`), cập nhật dưới `_failSafeGate`. Watchdog đọc một reference, quyết định trên reference đó, rồi trước khi hạ khóa phải recheck `ReferenceEquals(_failSafeState, state)` dưới gate. Nếu LOCK/UNLOCK mới chen vào, bỏ tick đó. Gate chỉ bọc vài phép bộ nhớ, **không** giữ qua `await`.

**Đừng thêm lại `_isApplied` kiểu một chiều.** Cờ chỉ chuyển `false → true` không đại diện cho thế hệ trạng thái: nó không reset khi LOCK/UNLOCK mới, nên không chứng minh snapshot hiện tại đã nhất quán. OC-05R3 đã xóa `_isApplied`, `MarkApplied()`, `Snapshot()`; `_isLocked` chỉ còn là cờ volatile cho executor/hiển thị. **OC-05R4 bỏ bản sao này khỏi đường Agent:** `IsLocked` đọc thẳng snapshot qua `isLockedProvider`.

**Thứ tự publish phiên.** `_activeConnection` chỉ được publish **sau khi** đã ghi `_activeSessionActivatedTicks`, `_activeSessionLastInboundTicks`, `_activeSessionHasInbound = 0`. Nếu publish trước, watchdog có thể thấy connection mới + mốc phiên cũ và abort phiên mới trong lúc handshake/frame đầu. Không reset mốc sau frame đầu (sẽ nới grace). Fail-safe toàn Agent vẫn **không** reset khi reconnect; chỉ liveness phiên mới reset.

**Callback liveness phải theo connection nguồn.** `OnLockAppliedByExecutor` dùng `_ackConnection.Value`, không dùng `_activeConnection`; chỉ mark liveness nếu nguồn vẫn active. Lệnh của phiên cũ/gọi executor trực tiếp không được "cứu" phiên mới. R3 gọi callback **trước** khi gán `_isLocked`; **R4 bỏ hẳn bước gán `_isLocked` trên đường Agent** và cho `IsLocked` đọc snapshot, nên không còn khoảng executor đã khóa nhưng snapshot chưa commit (hoặc ngược lại).

**Bài học mutation R2 (quan trọng).** Mutation "chỉ áp policy, bỏ làm mới mốc" từng xanh trong OC-05R2 và bị ghi sai là **equivalent mutant**. Thực tế kịch bản cũ không quan sát được: mốc cũ 2.1 s < policy mới 5 s, và receiver chỉ mark **sau** `await`; nếu ACK bị chặn thì dòng mark đó chưa chạy. Test đúng phải để mốc cũ **vượt policy mới** và giữ ACK qua vài tick watchdog; khi đó bỏ làm mới mốc sẽ mở khóa sớm và test đỏ. Khi mutation xanh, kiểm tra kịch bản có thật sự phân biệt được hai code path trước khi kết luận tương đương.

**Hiệu chỉnh nhận định `activeConnection` của OC-05R2.** Log cũ nói publish trước khi khởi tạo mốc là "chủ ý, không nới grace". Đó **không** phải hành vi an toàn: nó tạo cửa sổ abort phiên mới bằng mốc phiên cũ. OC-05R3 sửa bằng thứ tự publish đúng và test `DelayedInitialFrame_AfterIdleReconnect_...`.

**Bằng chứng.** Watchdog 20/20, integration thật 3/3, 3 regression mới lặp 3/3 ba lần, full **156/156** (36 s), build 0 warning/0 error. Mutation M1 (callback sau ACK), M2 (bỏ làm mới mốc), M3 (đọc ticks/policy cũ), M4 (publish trước khởi tạo phiên), M5 (dùng `activeConnection`) đều đỏ đúng case. Giới hạn: seam nội bộ + delay/250 ms tick, loopback máy đơn; không LAN/Windows/TLS/UI/OS thật/benchmark.

### OC-05R4 — một nguồn trạng thái khóa, không giữ bản sao thứ hai (09/12/2026)

Chi tiết + số liệu: `04-kiem-thu/2026-12-09-oc-05r4.md`. Base `937fc0c`/`d251442`, code/test `5bbc63e`.

**Đừng sửa race bằng cách đảo thứ tự callback/gán cờ.** R3 gọi callback trước `_isLocked = cmd.Locked`, nhưng vẫn còn cửa sổ giữa hai bước: callback publish `FailSafeState.Locked=true` dưới gate rồi rời gate, executor mới gán cờ ngoài gate. Thread dừng ở đó quá hạn ⇒ watchdog hạ snapshot false; thread tiếp tục khóa lại nhưng snapshot đã false, không còn fail-safe. Đảo thứ tự chỉ đổi ai thấy trạng thái lệch trước, không loại bỏ hai nguồn.

**Một nguồn trạng thái.** `RemoteControlExecutor` nhận `Func<bool>? isLockedProvider`; Agent truyền `GetFailSafeLocked`, nên `IsLocked` đọc thẳng `FailSafeState.Locked` dưới `_failSafeGate`. Khi có provider, executor **không** gán `_isLocked` sau callback; `TriggerFailSafeUnlockIfDisconnected` không tự hạ bản sao thứ hai (caller đã hạ snapshot). `_isLocked` chỉ còn cho executor độc lập/test không có Agent. Không giữ gate xuyên `await`.

**Rà các đường:** fail-safe hạ snapshot dưới gate; Stop hạ snapshot rồi Trigger no-op; UNLOCK publish false; duplicate không đổi khóa/policy; rejected không đổi gì; ACK chậm vẫn commit trước ACK và `IsLocked` đúng ngay. Giữ regression ACK chậm, stale snapshot, delayed frame, integration Server thật.

**Bẫy test.** Phải dừng đúng ranh giới callback/áp trạng thái bằng signal (`AfterOnLockAppliedForTest` + `ManualResetEventSlim`), rồi chờ watchdog **thật sự** hạ snapshot bằng điều kiện, không sleep mù. Assertion quyết định là sau khi resume: executor không được khóa trong khi snapshot đã mở. Regression này **đỏ trên base**, **xanh 3/3 lần** sau sửa; mutation bỏ provider **đỏ** đúng assertion. Targeted watchdog + integration + executor **45/45**; full **157/157** (37 s); build 0 warning/0 error.

**Giới hạn:** seam nội bộ + fail-safe thật 1 s, loopback máy đơn; không LAN/Windows/TLS/UI/OS thật/benchmark; `_isLocked` vẫn tồn tại cho executor độc lập, chỉ đường Agent dùng một nguồn. Graphify vẫn chưa dùng được (skill dự án khác, binary chưa cài, không có `graphify-out/`) → rà caller thủ công.

### OC-06 — reconnect backoff có trần, jitter và reset theo phiên khỏe (09/12/2026)

Chi tiết + số liệu: `04-kiem-thu/2026-12-09-oc-06.md`. Base `ba79f7a`, code/test `8d53198`.

**Đừng reset backoff vì TCP connect/handshake/ghi JPEG.** Những thành công đó chỉ chứng minh socket mở được, không chứng minh Server đang phục vụ. Chuỗi lỗi chỉ được xóa khi phiên có **traffic inbound hợp lệ thực sự trải qua 10 s**: mốc inbound **cuối** trừ mốc inbound **đầu** ≥ 10 s, đo bằng `Stopwatch` đơn điệu. Tuổi phiên từ packet đầu không đủ: một PING rồi im tới watchdog có span 0 và **không** reset. Server accept-rồi-đóng, phiên ngắn hoặc im đều phải tiếp tục tăng backoff.

**Chính sách phiên từng khỏe rồi mất mạng (OC-06R).** Nếu phiên đã tích lũy đủ traffic trải qua ngưỡng, nó được tính khỏe kể cả khi sau đó im và bị watchdog abort; lần mất mạng đó được xem là **lỗi mới** sau khi reset, nên delay kế tiếp về cơ số. Không tính tuổi bằng tổng thời gian cleanup: chỉ mốc inbound đầu/cuối của chính phiên mới có ý nghĩa.

**Policy production:** cơ số 1 s, trần 30 s, jitter giảm 0–25% (`[0.75,1] × backoff`), lần kết nối đầu không chờ. Đây là quyết định thiết kế cho ~30 Agent, chưa đo LAN. `ComputeReconnectDelay` chặn số mũ, bão hòa bộ đếm và kẹp `[1 ms, trần]` nên delay luôn dương/hữu hạn, không overflow. Delay luôn dùng token chạy: Stop hủy ngay, không thử lại.

**Endpoint là một cặp bất biến.** `UpdateDiscoveredServer` publish record `(IP, port)`; mỗi attempt đọc một reference nên không ghép IP mới với port cũ. Lặp discovery cùng endpoint không reset backoff; đổi endpoint áp dụng ở lần thử kế tiếp và không ngắt phiên đang khỏe. Nếu đang chờ backoff, phải chờ hết delay hiện tại — tối đa bằng trần 30 s — không có cơ chế đánh thức delay.

**Watchdog/fail-safe không thuộc backoff.** Chúng là vòng riêng; delay/connect không cập nhật `LastInboundTicks` và không kéo dài liveness. Test phải chặn delay seam rồi chứng minh fail-safe vẫn unlock trong lúc lifecycle đang chờ.

**Bẫy test.** Dùng delay seam trả `Task.CompletedTask` để quan sát dãy backoff nhanh, nhưng phải có một test riêng dùng seam chặn + token để chứng minh Stop hủy. Muốn test reset mà không chờ 10 s, dùng clock seam `SessionSpanForTest`; đặt span giả **trước khi đóng phiên**. Regression OC-06R dùng Agent thật + fake framed server, healthy-duration 50 ms < liveness 400 ms: một PING rồi im phải cho delay `200` (tiếp chuỗi), traffic 100 ms phải reset về `100`. Mutation "mọi inbound hợp lệ là khỏe" và mutation "mọi TCP connect là khỏe" đều đỏ đúng chỗ.

**Bằng chứng OC-06R:** regression đỏ trước sửa (`100/100` thay vì `100/200`), xanh sau sửa 3/3 lần; targeted **65/65** (35 s); full **164/164** (35 s); build 0 warning/0 error. Chi tiết: `04-kiem-thu/2026-12-09-oc-06r.md`.

**Bằng chứng:** 6 test mới **6/6**, lặp **3/3 lần**; targeted Agent/lifecycle/integration/executor **64/64** (35 s); full **163/163** (34 s); build 0 warning/0 error. Giới hạn: loopback máy đơn, server restart cùng cổng, seam nội bộ; chưa LAN/30 máy/Windows/TLS/UI/OS thật/benchmark; chưa retry lệnh/ACK replay. Graphify vẫn chưa dùng được → rà caller thủ công.

### OC-07 — timeout chủ động, kết quả lệnh hữu hạn (10/12/2026)

Chi tiết + số liệu: `04-kiem-thu/2026-12-10-oc-07.md`. Base `7012267`, code/test `2988a6b` (gồm commit timeout `4969879`).

**Purge khi có thao tác không phải timeout.** `PurgeExpired` chỉ chạy trong `TryRegister`/`TryAccept`; phòng không phát lệnh mới thì entry không bao giờ hết hạn. Timeout phải thuộc vòng đời Server: một vòng riêng gọi `ExpireDue()` theo deadline, không phụ thuộc traffic mới. Poll ≤ 100 ms để entry hạn ngắn vẫn kịp; đây là quyết định thiết kế, chưa đo tải.

**Deadline đơn điệu, Stop phải cancel + await.** Production dùng `Stopwatch.GetTimestamp`; seam `Func<DateTimeOffset>` chỉ để test đẩy đồng hồ. Vòng hết hạn dùng CTS liên kết token dừng Server và `finally` Cancel + await **trước khi** đóng phiên: sau khi Stop bắt đầu, pending chỉ được kết thúc bởi close (`SessionLost`), không có timeout muộn chạy tiếp.

**Exactly-once dưới một lock, log ngoài lock.** ACK/timeout/close/write-failure đều đi qua `FinalizeLocked`; nó chỉ gỡ khi key vẫn trỏ đúng entry instance, nên cleanup của phiên cũ không xoá entry mới cùng `(ClientId, CommandId)`. Không gọi telemetry/consumer dưới lock ledger.

**ACK thất bại là kết quả cuối.** Lệnh shutdown có hai loại ACK nhưng `Success=false` phải kết thúc ngay, không chờ completion; completion đến muộn bị từ chối và không hồi sinh entry. Đây là semantics nghiệp vụ, không phải tối ưu.

**Kết quả lệnh ≠ trạng thái OS.** `Expired` chỉ nói Server không nhận xác nhận cuối trong cửa sổ TTL; không đổi registry, không suy ra Agent chưa thực thi hay máy đang khoá/mở. Log phải ghi rõ. `sentCount` vẫn là số lần ghi socket, không phải số ACK thành công; API kết quả là `GetRecentCommandResults`/`commandResults`, lịch sử có trần 128 **và tuổi 1 giờ** (API trả 20).

**Bẫy test.** Test "không ACK vẫn timeout" phải không gửi barrier/thao tác ledger nào sau lệnh, nếu không sẽ vô tình kiểm purge-on-access. Dùng `ManualClock` cho ACK sát deadline, nhưng vòng quét vẫn chạy thật nên phải chờ điều kiện thay vì sleep mù; muốn test timeout với `ManualClock` thì phải đẩy đồng hồ qua TTL, vì vòng quét thật không tự làm thời gian test trôi. Test Stop phải giữ tham chiếu task vòng hết hạn và chứng minh nó đã hoàn tất, rồi chờ thêm một chu kỳ để chắc không có timeout muộn. Mutation bỏ `ExpireDue`, bỏ gỡ entry, bỏ `!ack.Success`, bỏ trần dung lượng, bỏ giới hạn tuổi đều phải đỏ đúng chỗ.

**Bằng chứng OC-07:** 7 test hành vi mới **7/7**, lặp **3/3**; ledger **24/24**, lặp **3/3**; full **171/171** (35 s); build 0 warning/0 error. Giới hạn: loopback macOS, TTL test 120–200 ms, poll 100 ms/trần 128/tuổi 1 giờ chưa đo LAN/30 máy; chưa chứng minh mọi interleaving; chưa retry/ACK replay/TLS/UI/OS thật/benchmark. Graphify vẫn không dùng được → rà caller thủ công.

**Nghiệm thu OC-07:** Codex review độc lập tại `f6f1c95` ngày **10/12/2026**, **171/171 pass, 35 s**, phạm vi loopback. **P2d1 đã nghiệm thu.** Chi tiết: `04-kiem-thu/2026-12-10-review-oc-07.md`.

### OC-08 — hợp đồng ACK replay/retry (10/12/2026)

Chi tiết: `docs/05-dinh-huong-phat-trien/05-hop-dong-ack-replay-va-retry.md`. Base `f6f1c95`; **chỉ docs**, chưa sửa production. Trạng thái: **thiết kế CHỜ REVIEW**; implementation P2d2 chưa làm.

**`Attempt` là tính đúng, không phải metadata.** Nếu Server mở lại đúng key `(ClientId, CommandId)` sau expiry mà không có attempt, ACK cũ đến muộn vẫn khớp ID/type/session và có thể được nhận như ACK của lần gửi mới. Khi đó registry bị đẩy về trạng thái cũ. Vì vậy mỗi retry phải `Attempt+1`, entry/ACK/result đều mang attempt; ACK attempt thấp bị `WrongAttempt`. Đây là lý do không được bật retry trước khi thêm trường này.

**ACK lịch sử ≠ trạng thái hiện tại.** LOCK thành công chỉ chứng minh máy đã khóa tại thời điểm đó. Sau fail-safe unlock (không ACK), retry LOCK phải đọc trạng thái hiện tại và trả `Success=false` + `CurrentLocked=false`; Server ghi `AckFailed` và hạ `IsLocked`. Không được replay `Success=true` cũ. Tương tự, UNLOCK retry sau một LOCK mới phải trả `CurrentLocked=true`, không mở máy.

**Fail-safe vẫn là khoảng trống state propagation.** `UpsertFromUdpDiscovery` chỉ gán `IsLocked` khi tạo mới, không cập nhật entry đã có; Agent fail-safe không ACK. Nếu không retry, registry có thể còn `true`. P2d2 chỉ bảo đảm replay/retry không làm sai thêm và retry snapshot sửa được khi có người gọi; muốn hội tụ liên tục phải làm state epoch/handshake state sync ở task nâng cao. Đừng vá UDP bằng cách luôn gán `IsLocked`: announce cũ đến sau ACK LOCK có thể kéo trạng thái về sai.

**Không retry SHUTDOWN/CANCEL.** Không có cách phân biệt an toàn "ACK mất" với "máy đã tắt/đang đếm ngược"; replay `SHUTDOWN` có thể đặt lại `IsShutdownPending`, replay `SHUTDOWN_COMPLETED` cũ có thể xóa cờ của một shutdown mới. Lệnh mới phải ID mới sau khi kiểm tra trạng thái. `WriteFailed` của shutdown cũng không được retry vì lỗi ghi có thể mơ hồ.

**Horizon retry lấy theo Agent, không theo result history.** Agent dedup giữ 10 phút từ lúc hoàn tất; result history giữ 1 giờ. Retry horizon phải là **10 phút**, tối đa 3 attempt; quá hạn thì thao tác mới. Descriptor 128 entry/10 phút; Server restart/evict thì không retry vì mất attempt/descriptor. Không tuyên bố exactly-once; LOCK/UNLOCK idempotent, ALERT chấp nhận hiển thị lặp, shutdown không retry.

**Concurrency/ACK failure.** Agent phải giữ ký ức hoàn tất dù ghi ACK lỗi; retry sau đó trả snapshot, không thực thi lại. Nếu operation đang chạy khi retry tới, không gửi success giả: cập nhật `ReplyAttempt`, ACK hoàn tất mang attempt mới nhất. Hai retry đồng thời chỉ một cái tăng attempt/ghi frame; cái kia coalesce. Retry đua ACK/close/expiry phải đi qua cùng ledger lock và identity check.

**Bẫy test.** T21 phải seed registry `IsLocked=false` trước khi replay ACK cũ, nếu không chỉ chứng minh "đang true vẫn true". T13 phải tạo entry attempt 1 rồi mới gửi ACK attempt 0. T17/T18 cần harness Agent/Server cũ thật, không chỉ JSON unit. T15 dùng `ManualClock` nhưng vòng expiry thật vẫn chạy, phải chờ điều kiện. Mutation tối thiểu: bỏ attempt check, bỏ `CurrentLocked`, cho retry shutdown, bỏ horizon, bỏ coalesce — mỗi cái phải đỏ đúng test.

**Bàn giao OC-08:** thiết kế + ma trận 24 ca + 8 task T1–T8 với acceptance/thứ tự phụ thuộc. **Chưa implement, chưa đánh dấu P2d2 hoàn tất.** Graphify vẫn không dùng được (binary chưa cài, repo không có `graphify-out/`, skill không thuộc repo) → rà call site thủ công.

### WB-09 / P2d2 T1–T2 — attempt trên wire và cổng attempt (10/12/2026)

Chi tiết + mutation: `04-kiem-thu/2026-12-10-wb-09.md`. Base `1dcc55b`, code/test `8caf06a`, docs commit riêng.

**Cổng attempt phải đứng trước bước ghi nhận loại ACK.** Nếu đặt sau `Seen.Add`, ACK lạc của lần gửi khác vẫn "chiếm" loại hợp lệ và ACK thật của attempt đang sống bị coi là `Duplicate` — mất xác nhận đúng vì một gói lạc. Mutation đặt cổng sau `Seen.Add` đỏ đúng ở vế "ACK đúng attempt phải qua", không đỏ ở vế "ACK sai bị chặn": test phải có **cả hai vế** mới bắt được lỗi này.

**Điều kiện khớp là "khác", không phải "nhỏ hơn".** Attempt cao hơn entry cũng không thuộc lần gửi này; viết `<` sẽ để lọt.

**Echo attempt thuộc T1, không phải T6.** Thiết kế để acceptance "ACK echo đúng `Attempt`" ở T1 nhưng giao Agent cho T6 ⇒ không thể nghiệm thu. Khi acceptance không có nơi thực thi, sửa ranh giới task, đừng hạ acceptance.

**Thứ tự T5/T6 là điều kiện an toàn.** Server gửi attempt 1 khi Agent chưa echo attempt ⇒ ACK mang 0 ⇒ `WrongAttempt` ⇒ `Expired`. Không false success, nhưng retry vô ích — đừng mở endpoint retry trước T6.

**`CurrentLocked` trên wire ≠ registry đã áp.** T1 chỉ mang trường; `UpdateAckState` vẫn chỉ áp `Success=true`, nên ca fail-safe chưa hội tụ (T7). Đừng đọc T1–T2 là đã sửa khoảng trống fail-safe.

**Test projection API khi không có HTTP host.** Tách mapper nhỏ trong endpoint rồi serialize bằng camelCase; ghi trung thực đây là kiểm hợp đồng DTO, không phải test HTTP. Đừng dựng host thật chỉ để kiểm một field (bind UDP/TCP + simulator).

**Hiệu chỉnh docs.** Mục "Bắt buộc môn học" trong hợp đồng OC-08 gán retry/`Attempt` thành yêu cầu giảng viên là **sai** (F04 chỉ yêu cầu alert + đếm `ALERT_READ`); đã chuyển thành tiêu chí nội bộ P2d2 và ghi rõ là cải tiến nâng cao.

**Graphify:** vẫn không dùng được — `which graphify` → not found, repo không có `graphify-out/`, skill nằm ở `Foundation-Project/.agents/skills/graphify/` (dự án khác). Không cài mới ⇒ rà call site thủ công.

### WB-10 / P2d2 T3 — sổ descriptor retry (10/12/2026)

Chi tiết + mutation: `04-kiem-thu/2026-12-10-wb-10.md`. Base `f85a7d1`, code/test `bfacb55`, docs commit riêng.

**Thứ tự trong `SendOneAsync` là hợp đồng, không phải chi tiết:** `TryRegister` (ledger) → **tạo descriptor** → ghi socket. Đảo lên trước `TryRegister` thì lệnh bị từ chối đăng ký vẫn có descriptor (retry một thao tác chưa từng phát); đảo xuống sau khi ghi thì `WriteFailed` không có bản ghi, trái R3.

**Descriptor là bản ghi phụ, không phải nguồn sự thật.** Sổ đầy/đóng/không đủ chỗ chỉ làm retry tương lai không khả dụng — không được chặn lệnh, không được xoá pending hay đổi kết quả lệnh đang chạy. Test phải chứng minh bằng `LedgerForTest.Count` sau khi eviction.

**Copy payload ngay tại `TryAdd`, không giữ mảng của `PacketEnvelope`.** Broadcast dùng **cùng một envelope** cho N máy: không copy thì N descriptor chia sẻ một buffer, và một lần sửa là hỏng tất cả. Mutation bỏ `.ToArray()` chỉ đỏ đúng `Assert.NotSame(one.Payload, two.Payload)` — nếu test chỉ so nội dung thì mutation này lọt.

**Tuổi tính từ lần phát đầu, đọc không gia hạn.** `TryGet`/`Count` được prune (bỏ entry quá tuổi) nhưng tuyệt đối không chạm mốc thời gian; biên dùng `>=` và phải có test đúng mốc 10:00 (mutation `>` đỏ 2 test).

**Kết quả ghép theo registration của entry nguồn, ghi một lần.** (Hiệu chỉnh WB-10R/R2 — đoạn cũ nói "theo attempt + phiên" và chấp nhận `session: null`, **sai**.) `TryAccept`/`TryRegister` purge **toàn cục**, nên một lần gọi log của máy A có thể chứa kết quả hết hạn của máy B; truyền `this` sẽ từ chối kết quả của B và mất vĩnh viễn vì ledger đã gỡ entry. Mỗi entry có `PendingCommandRegistration`; kết quả mang registration đó; attach chỉ so registration. Đừng "sửa" bằng cách giữ `ClientSession` trong `PendingCommandResult`: kết quả lịch sử sống 1 giờ, sẽ giữ phiên đã đóng quá lâu — registration là token nhẹ, không giữ phiên.

**Stop phải đóng sổ một chiều.** `Clear()` sau khi phiên đã đóng (để `SessionLost` kịp ghép) và đặt cờ đóng để `TryAdd` trả null — nếu chỉ `Clear()` thì một lần phát đang chạy có thể tạo lại descriptor cho instance đã dừng.

**F2 chốt lại: T5 sau cả T6 và T7.** Echo `Attempt` chỉ làm ACK khớp lần gửi; retry LOCK/UNLOCK còn cần `CurrentLocked` được **áp** vào registry (T7), nếu không thì retry sau fail-safe vẫn để `IsLocked=true`.

**Retry là cải tiến nội bộ**, không phải yêu cầu giảng viên — đừng ghi vào phần bắt buộc môn học.

### WB-10R / P2d2 T3 — sửa R1–R3 sau review (10/12/2026)

Chi tiết + bảng đỏ/xanh: `04-kiem-thu/2026-12-10-wb-10r.md`; review: `04-kiem-thu/2026-12-10-review-wb-10.md`.

**`DateTimeOffset.UtcNow` không phải đồng hồ đơn điệu.** Đừng viết "dùng đồng hồ đơn điệu" khi code gọi UTC. TTL và thứ tự eviction phải dùng `Stopwatch`/elapsed; UTC chỉ là mốc audit/hiển thị. Tách hai seam (`Func<TimeSpan>` và `Func<DateTimeOffset>`) để test chứng minh UTC nhảy lùi/tiến **không** đổi vòng đời. Regression phải đảo cả thứ tự UTC, không chỉ kiểm TTL — nếu không, lỗi eviction lọt.

**Danh tính kết quả phải lấy từ entry nguồn, không từ caller đang log.** `TryAccept` và `TryRegister` purge **toàn cục**: danh sách trả ra có thể chứa kết quả của máy khác. Một `TryAttachResult(session, result)` với `session = this` sẽ từ chối kết quả của máy kia và mất vĩnh viễn vì entry đã bị gỡ. Dùng token registration (generation) trên entry; kết quả mang token; attach so token. Token nhẹ hơn `ClientSession` và phân biệt được hai lần đăng ký cùng `(ClientId, CommandId, attempt)` sau evict/reinsert.

**Cửa sổ `TryRegister` → `TryAdd` là thật.** Entry có thể kết thúc (close/expiry/write-fail) trước khi descriptor được tạo. Đừng chỉ dựa vào attach: ghi terminal lên registration trong `FinalizeLocked`, và `TryAdd` copy `registration.Terminal` khi tạo descriptor. Test bằng seam `AfterRegisterOverride` chạy đúng cửa sổ — **không** dùng sleep để chờ race.

**Test "không xảy ra" cần tất định.** Để chứng minh ACK của A purge entry của B (thay vì vòng hết hạn purge trước), hạ `expiryPollInterval` xuống 1 giờ bằng tham số constructor. Vòng hết hạn là tham số vận hành thật, không phải hack test; đừng dựa vào "loopback nhanh nên ACK thắng".

**Phục hồi mutation cần kiểm tra trạng thái build.** Trong một lần phục hồi, file có mtime cũ hơn DLL hiện có và build incremental không biên dịch lại; đã dùng `touch` + `dotnet build --no-incremental`. Đây là hiện tượng của lần chạy đó, chưa đủ chứng cứ để khẳng định chung `cp`/mtime luôn khiến MSBuild bỏ qua rebuild.

**`TryAdd` không phải API "làm mới" descriptor.** Khi key còn sống, `TryAdd` trả descriptor cũ (giữ registration cũ). T4/T5 retry phải cập nhật descriptor hiện có (attempt, registration, reset terminal) bằng API riêng; nếu chỉ gọi `TryAdd` lần nữa, kết quả của attempt mới sẽ không ghép được.

### SUB-01 / P2d2 T4 — quyết định retry (10/12/2026)

Codex subagent **GPT-5.6 Luna** triển khai `RetryDecisionPolicy` thuần: bảy outcome theo hợp đồng, policy
LOCK/UNLOCK/ALERT, cache kết quả cuối, horizon 10 phút từ elapsed phát đầu, tối đa 3 attempt và fingerprint
không đổi. `RetryCapacityState` là metadata riêng (`Available`/`PendingExists`/`Full`), không giả vờ là
reservation. Không endpoint, socket, Agent snapshot hay registry mutation; caller tương lai phải reserve và
cập nhật descriptor dưới semantics atomic của ledger. Targeted **19/19 pass**; full suite **201/201 pass,
34 s** sau bổ sung ledger classification.

### SUB-02 / P2d2 T6 — Agent duplicate/retry và snapshot (10/12/2026)

Codex subagent **GPT-5.6 Luna** sửa executor để duplicate LOCK/UNLOCK không relock và trả snapshot từ nguồn
fail-safe authoritative; duplicate ALERT không tạo task/popup thứ hai; running duplicate chỉ nâng
`ReplyAttempt`, ACK hoàn tất dùng attempt mới nhất; attempt âm bị chặn trước tác động; rejection LOCK mang
`CurrentLocked`. Targeted **28/28 pass**, Agent watchdog/lifecycle **40/40 pass**, full suite **205/205 pass,
35 s**. Review còn chờ; T5/T7 chưa mở.

### SUB-03 / P2d2 T7 — registry/telemetry theo snapshot ACK (10/12/2026)

Codex subagent **GPT-5.6 Luna** cập nhật registry: `CurrentLocked` là snapshot authoritative cho LOCK/UNLOCK
kể cả failure; Agent cũ null chỉ fallback khi success. ACK sai gate không chạm registry/telemetry; UDP/TCP
ordering không được tuyên bố hội tụ vì chưa có epoch/sequence. Targeted **34/34 pass**; full suite **207/207 pass,
35 s**; review còn chờ. T5 chỉ sau review T4+T6+T7.

### SUB-04 — sửa review F1/F3 sau SUB-01–03 (10/12/2026)

F1: callback ACK được giữ trên `CommandRecord` cùng owner-generation; generation mới hơn được handoff, cùng generation chỉ nhận attempt không thấp hơn, nên
retry qua reconnect nhận ACK đúng phiên mà stale/conflict không cướp owner. F3: integration Agent thật +
`TcpControlServer` thật chứng minh fail-safe unlock rồi duplicate attempt 1 trả snapshot false, `AckFailed`,
registry false. Targeted **2/2 pass**, full suite **210/210 pass, 34 s**. F2 atomic reservation/advance
chưa triển khai; T5 chưa mở.

### SUB-05 / P2d2 F2 — reservation/advance atomic (10/12/2026)

Codex subagent **GPT-5.6 Luna** thêm `RetryReservationCoordinator` nội bộ trước T5. Primitive giữ
coordinator lock tối thiểu, dùng lock order ledger → descriptor, recheck `PendingExists`/capacity và
terminal retryable trước khi đăng ký attempt kế tiếp. Một request tạo đúng một registration + descriptor
generation; request cạnh tranh cùng key trả `CoalescedPending`. `TryAdvance` giữ first-sent elapsed/UTC,
fingerprint, actor và payload identity gốc; terminal cũ chỉ được thay nếu là `Expired`/`SessionLost`/
`WriteFailed`. Không giữ lock qua socket, không tự retry, không rollback/exactly-once sau khi frame có thể
đã ghi; `ReservationLost` không tiêu attempt. Targeted loopback **1/1 pass**; trạng thái **CHỜ REVIEW**,
T5 endpoint chưa mở.

### SUB-05R / P2d2 F2-01 — lifecycle reservation (10/12/2026)

Review độc lập phát hiện close có thể lọt giữa policy precheck và ledger registration. Codex subagent
**GPT-5.6 Luna** sửa bằng lifecycle lease synchronous và check sát insert: `Close` flip bit đóng không
chờ; seam chặn sau check đầu, chờ `Close` + `RemoveForSession` xong rồi resume, check sát
`TryRegister` trả `SessionUnavailable` và không tiêu attempt/orphan. Close sau điểm đó nghĩa là
reservation đã thắng; `SessionLost` cleanup của phiên xử lý pending,
không hứa socket exactly-once. Stop/replace đi cùng Close path, descriptor clear/reference-check vẫn là
cổng cuối. Regression **1/1 pass**, full suite **212/212 pass, 35 s**; trạng thái **CHỜ REVIEW**, T5
chưa mở.

### SUB-05R3 / P2d2 F2 — ledger-gate lifecycle proof (10/12/2026)

Review chỉ ra precheck ở coordinator vẫn TOCTOU. Codex subagent **GPT-5.6 Luna** sửa root trong
`PendingCommandLedger._gate`: closed-check và dictionary insert cùng critical section với
`RemoveForSession`. Close trước in-gate check trả `SessionUnavailable`, không tiêu attempt; close sau
check cho reservation thắng, cleanup chờ gate rồi dọn `SessionLost`. Giữ seam ngoài ledger để chứng minh
Close + cleanup hoàn tất trước `TryRegister`, thêm race close sau in-gate check. Targeted close **3/3**,
full suite **215/215 pass, 35 s**; **CHỜ REVIEW**, T5 chưa mở.

### Review tổng P2d2/T5 (11/12/2026)

- HEAD review: `035bdc3`; code/tests chốt tại `17a438e`.
- Finding thật: cleanup write-failure chỉ match `(session, commandId)`, nên write attempt cũ còn in-flight có thể xoá nhầm pending generation mới sau expiry → retry. Sửa bằng `expectedAttempt` trong `PendingCommandLedger.Remove`; callback packet chỉ parse LOCK/ALERT/SHUTDOWN và truyền đúng attempt. `SendOneAsync`, retry failure, coordinator rollback cũng truyền attempt; JPEG/PING/JSON không có command identity nên không finalize.
- Regression tất định `RetryDescriptorTests.ExpiredWriteFailure_DoesNotFinalizeNewRetryAttempt`; targeted retry descriptor **25/25**, full suite **222/222 pass, 35 s**, `git diff --check` sạch. HTTP review giữ module initializer `NEGA_REQUIRE_PIN_ON_LOCALHOST=true`; đây là process-global fixture side effect cần ghi rõ, không sửa `.env`/production config.
- Trạng thái: `VERIFIED_LOCAL` cho T5 endpoint/caller trên loopback; không suy ra production/LAN/Windows. T6/T7 independent accepted tại `9f9b628`/`d488aab`; F2 parent `d8ab568`, Stop/Clear **2/2** scoped. P3 trust/identity/fail-closed, P4 OS thật, P5 LAN/benchmark còn lại.
