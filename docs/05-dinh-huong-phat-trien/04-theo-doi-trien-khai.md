---
title: Theo dõi các phase triển khai
---

# Theo dõi triển khai — Cao Khôi Nguyên

Ngày bắt đầu: 06/12/2026. Git identity hiện có: `Nguyen06-CSE`. Người phụ trách phần công việc này: Cao Khôi Nguyên; WorkBuddy hỗ trợ đọc và triển khai, Codex giao việc và kiểm chứng. Không tự nhận phần đóng góp của thành viên khác.

## Cập nhật review mới nhất — 11/12/2026

Codex chấp nhận OC-07/P2d1 tại `f6f1c95` (code `2988a6b`), full suite độc lập **171/171 pass, 35 s**, phạm vi loopback. Review tổng P2d2/T5 được kiểm lại trên HEAD `17a438e`: full suite **222/222 pass, 35 s**, targeted retry descriptor **25/25**, HTTP host/auth + TCP Agent loopback. Readiness review/report + characterization test được ghi tại `cd3cb11`; test cho thấy local simulator có thể nối TCP bằng endpoint loopback preseed khi không có UDP service, đây là giới hạn evidence chứ không kết luận UDP implementation hỏng. Source vẫn có DISCOVER/ANNOUNCE path; chưa có dedicated UDP discovery test/LAN acceptance. T6/T7 giữ acceptance loopback tại `9f9b628`/`d488aab`; F2 giữ primitive scope tại `d8ab568` và report Stop/Clear **2/2**. Kết luận mới chỉ là `VERIFIED_LOCAL`, không phải production/LAN/Windows; P3 trust/identity, P4 OS thật và P5 LAN/benchmark còn lại. Chi tiết: `nguyen-log/04-kiem-thu/2026-12-11-review-p2d2-final.md` và `nguyen-log/04-kiem-thu/2026-12-11-report-readiness-review.md`.

## Phase và cổng hoàn thành

| Phase | Đầu ra | Cổng hoàn thành | Trạng thái |
|---|---|---|---|
| P0 — Hồ sơ và baseline | Đọc tài liệu cũ, kế thừa kế hoạch; branch riêng; ghi baseline và test hiện tại | Có phạm vi, test baseline, nhật ký và danh sách thay đổi có sẵn | Hoàn thành — Codex đã review baseline và hồ sơ |
| P1 — Vòng đời phiên TCP | Đóng tài nguyên, quản lý phiên cũ/mới, handshake gate và ACK đúng danh tính phiên | Regression test cho phiên cũ đóng muộn, ACK trước handshake/sai ClientId; build/test pass; commit riêng | P1a hoàn thành sau review độc lập (41/41, `fa08ab7`). P1b hoàn thành sau review độc lập 53/53 pass (`84d7ec6`). P1c hoàn thành sau review độc lập tại `3344735` (67/67 pass, loopback macOS) |
| P2 — Lệnh và chịu lỗi | Pending commands, deadline, phát lệnh độc lập, dedupe, heartbeat/reconnect, watchdog unlock | Test slow reader/half-open/retry; không báo thành công giả | P2a/P2b1/P2b2/P2c1/P2c2 hoàn thành; OC-05→OC-07 đã nghiệm thu loopback. P2d2/T1–T7 và T5 caller hiện `VERIFIED_LOCAL` trong scope review; full HEAD `17a438e` **222/222 pass**. Không suy rộng sang P3 trust, P4 OS thật, P5 LAN/benchmark; không đánh dấu toàn roadmap hoàn tất |
| P3 — Tin cậy khi triển khai | Fail-closed ngoài demo, server/Agent identity, chống replay, xác thực kênh và cấu hình | Test server giả, cấu hình thiếu/sai, tương thích; tài liệu cấp phát tin cậy | `DESIGN_DRAFT` — P3a đã chốt threat model/trust boundary và kế hoạch TLS/mTLS/rotation; chưa triển khai/chưa nghiệm thu |
| P4 — Chức năng OS thật | Capture, khóa, popup, schedule/cancel shutdown trên OS đã chốt | P2/P3 đạt trước tác động OS thật; minh chứng từng chức năng trên máy đích | Chưa làm |
| P5 — Tải 1/10/30 máy | Harness, số liệu thô, baseline và tối ưu có căn cứ | Báo cáo có môi trường và giới hạn; không lấy loopback thay LAN thật | Chưa làm |
| P6 — Nghiệm thu nhóm | CI, tài liệu chức năng, cài đặt/firewall, hạn chế, bàn giao | Test tái lập, review và commit rõ ràng; không còn tuyên bố thiếu bằng chứng | Chưa làm |

Test và docs đi cùng mọi phase; P6 là tổng hợp, không phải thời điểm bắt đầu test. Mỗi phase có thể chia thành nhiều lượt nhỏ. Trạng thái agent báo xong chỉ là **chờ review**, chưa mặc định hoàn thành.

## Quy tắc làm việc nhóm

- Branch `codex/nguyen-network-hardening` nếu chưa tồn tại; không thay Git identity, không commit trên main. Nếu branch tồn tại phải kiểm tra trạng thái trước khi tiếp tục.
- Không reset/clean/stash tự động, không sửa hoặc stage phần thay đổi có sẵn không thuộc nhiệm vụ. Stage từng file/hunk; kiểm tra diff staged trước commit.
- Không push/merge hoặc sửa lịch sử commit trong lượt giao việc này. Mỗi commit chỉ một nhóm thay đổi có test và docs liên quan.
- Trước sửa, đọc quy ước lập trình, tài liệu bàn giao, nhật ký quyết định và báo cáo cũ; ghi điểm kế thừa hoặc bất đồng có bằng chứng, không viết lại lịch sử.
- Mỗi lần giao WorkBuddy một gói hữu hạn, lưu task ID, phạm vi file, điều kiện hoàn thành và kết quả. Giao việc dài xong dừng để người dùng báo lại; việc dưới 3 phút có thể chờ.
- Chỉ ghi kết quả test thực chạy, kèm command, môi trường, exit code và test count. Không suy hiệu năng từ thời gian unit test trên máy đang chạy nhiều ứng dụng.

## Đợt đang thực hiện

**WB-02 / P0 + P1a:** kế thừa hồ sơ; sửa vòng đời đăng ký/hủy phiên TCP và dispose/task cleanup, thêm regression test. Giữ nguyên giao thức wire và các chức năng OS. P1b (handshake gate/ACK) giao sau review P1a để diff dễ kiểm chứng.

Kết quả lượt này (06/12/2026): code + test tại commit `2b2fdf8`; 38/38 test pass trên loopback macOS; mutation đỏ đã ghi trong nhật ký phiên. Trạng thái **chờ Codex review**, chưa chuyển P1b. Hạn chế: chờ phiên cũ không có deadline, chưa chạy Windows, chưa có 30 phiên, chưa giới hạn phiên chưa handshake.

Đầu ra: mã và test phạm vi P1a, log kiểm thử trong `nguyen-log/04-kiem-thu/`, ghi chú lỗi trong nhật ký hoặc tệp mới tương ứng, commit hash và báo cáo bàn giao. Không ghi đè nhật ký đang dirty; dùng file phiên mới rồi liên kết sau review.

## Khi cần người dùng chuẩn bị môi trường đo

P0–P3 ưu tiên unit/integration loopback với cổng ngẫu nhiên, tải nhẹ; không cần đóng các ứng dụng đang dùng. Trước P5, thông báo mục đích đo, số Agent/thiết bị, NIC/LAN, thời gian, dữ liệu thu, mức tải dự kiến và cách dừng. Chỉ chạy benchmark có ý nghĩa sau khi người dùng xác nhận khoảng thời gian phù hợp. Máy bận vẫn dùng kiểm tra chức năng, nhưng số CPU/FPS/latency không coi là baseline nghiệm thu.

OS đích và quyền thao tác máy thật cần chốt trước P4. Không thử khóa/tắt máy phát triển đang dùng.

## Review Codex sau WB-02

06/12/2026: 38 test hiện có pass nhưng regression bổ sung handshake đổi ClientId fail (1/39). P1a cần bổ sung trước khi đóng; xem `nguyen-log/04-kiem-thu/2026-12-06-review-wb-02.md`. WB-02R xử lý định danh bất biến, kiểm thử và hiệu chỉnh hồ sơ; chưa chuyển phase.

06/12/2026 (WB-02R): R1 sửa bằng quy tắc danh tính bất biến — handshake lặp cùng/khác ID bị từ chối và đóng phiên; R2 chuyển fixture sang `tcpPort: 0` + `BoundPort`; R3 đổi kết luận MSBuild thành quan sát + giả thuyết, ghi rõ chưa build website. Commit `9da59bd`, 41/41 test pass. Trạng thái: **chờ review vòng 2**, chưa đóng P1a, chưa chuyển P1b/P2.

## WB-03 — P1b (06/12/2026)

Cổng handshake (gói đầu phải là Handshake hợp lệ, sai thì đóng phiên, không cập nhật registry/telemetry nghiệp vụ) và ACK ràng buộc `ClientId` của phiên, từ chối trước mọi side effect. Giữ quy tắc danh tính bất biến của P1a. Commit `4829a84`; 51/51 test pass (41 cũ + 10 case mới); mutation F1/F2/F3/G đều làm test đỏ. Trạng thái: **chờ review**, chưa chuyển P2. Còn thiếu: deadline handshake, giới hạn phiên chưa xác thực, command ledger, TLS, heartbeat.

## Gói tiếp theo WB-03 / P1b

Codex chấp nhận P1a sau review `9da59bd` và 41/41 test pass tại HEAD `b1a73d5`. Gói WB-03 chỉ làm handshake gate (gói đầu phải là handshake hợp lệ) và ACK đúng ClientId của phiên. Test loopback: ACK/frame/PONG trước handshake, handshake sai/rỗng, ACK giả ID khác và ACK hợp lệ. Chưa làm command ledger/retry, TLS, heartbeat hay OS. Deadline handshake và giới hạn kết nối tách gói tiếp theo; chưa tuyên bố an toàn triển khai chỉ nhờ gate này.

## Review WB-03

Codex: 51 test hiện có pass; regression mới `AlertAck_CaseVariantsFromSameSession_CountOnce` fail Expected 1 / Actual 2. Gate so ID không phân biệt hoa/thường nhưng telemetry đếm có phân biệt. P1b chưa đóng; WB-03R sửa tính nhất quán identity. Xem `nguyen-log/04-kiem-thu/2026-12-06-review-wb-03.md`.

## WB-03R — xử lý review vòng 2 (06/12/2026)

Chuẩn hóa `ack.ClientId` theo `ClientSession.ClientId` trước khi chuyển sang registry/telemetry, và đổi `AlertBroadcastRecord.AcknowledgedWorkstations` sang `StringComparer.OrdinalIgnoreCase`. Thêm `AlertAck_ReconnectWithDifferentCasing_CountsOnce`; giữ nguyên test ACK giả máy khác và ACK hợp lệ. Mutation H (bỏ comparer, giữ chuẩn hóa) làm test reconnect đỏ `Expected 1, Actual 2` còn test cùng phiên vẫn xanh — hai test phủ hai mặt khác nhau. Build sạch 0 warning/0 error, 53/53 test pass (lặp 2 lần, 264 ms và 290 ms). Trạng thái: **chờ review vòng 2**, chưa chuyển P2. Giới hạn giữ nguyên: chưa command ledger, deadline handshake, giới hạn phiên chưa xác thực, TLS/heartbeat, chưa chạy Windows/30 máy/website.

## WB-04 / P1c — Giới hạn tài nguyên kết nối

P1b đã được Codex chấp nhận tại `d144b19` với 53/53 test pass. P1c bổ sung deadline handshake tính từ accept (không gia hạn theo từng byte) và trần kết nối TCP đang sống. Mặc định đề xuất 5 giây/64 kết nối cho mục tiêu 30 máy, là tham số thiết kế chưa phải số đo. Client quá hạn hoặc quá trần phải đóng; giải phóng slot đúng một lần trên mọi đường thoát. Deadline hết sau handshake thành công, không cắt phiên hợp lệ về sau.

Test: kết nối im lặng, header/payload gửi dở, handshake thành công, chạm trần, trả slot sau EOF/lỗi/timeout, stop khi còn phiên chờ. Dùng loopback/cổng 0 và giá trị giới hạn nhỏ trong test, không benchmark. Phạm vi không bao gồm command ledger/TLS/OS. Ghi rõ giới hạn payload/bộ nhớ trước xác thực vẫn cần xem xét, không tuyên bố chống DoS đầy đủ. Đọc sổ tay và hồ sơ cũ trước sửa, commit mới sau full test pass; không push.

## WB-04 đã triển khai — chờ review (07/12/2026)

Deadline handshake arm trong constructor `ClientSession` (một hạn duy nhất từ lúc accept, không re-arm theo byte); tắt hạn bằng `CancelAfter(Timeout.InfiniteTimeSpan)` sau khi `_onHandshake` trả về. Callback đăng ký phiên chờ phiên cũ bằng `oldRun.WaitAsync(HandshakeDeadlineToken)` để task phiên không kẹt vô hạn và slot được trả. Trần kết nối dùng `Interlocked` trên `_liveConnections`, tăng sau accept, giảm đúng một lần ở đầu `OnSessionClosed`; vượt trần thì đóng kết nối mới trước khi tạo `ClientSession`.

10 test mới (tổng 63/63 pass, build 0 warning/0 error). Mutation I (bỏ tắt hạn) → test phiên hợp lệ đỏ; K (bỏ trần) → test vượt trần đỏ; L (bỏ thu hồi slot) → cả 3 test trả slot đỏ. Mutation J (bỏ `Register(Close)`) **âm tính**: trên macOS/.NET 8 cancel token một mình cũng bỏ chặn `ReadAsync` — giữ đăng ký vì Windows chưa kiểm chứng, nhưng không nhận là đã được test chứng minh. Trạng thái: **CHỜ REVIEW**, chưa chuyển P2. Hạn chế: payload trước xác thực vẫn cấp phát theo length khai báo (tới 10 MB/kết nối, trần 64), chưa chống DoS đầy đủ, thay phiên khi chạm trần bị từ chối tới khi phiên cũ tự đóng, chưa chạy Windows/30 máy/website.

## Review WB-04 và xử lý WB-04R (07/12/2026)

Codex chạy độc lập 63/63 pass nhưng chưa đóng P1c. R1: test nhỏ giọt gửi toàn `MagicHigh` nên byte magic thứ hai sai, phiên đóng vì lỗi framing chứ không phải hết hạn; bỏ timer handshake test vẫn pass 619 ms. R2: chưa có test đường callback đăng ký/thay phiên đang chờ. Ghi chú: `_handshakeCts` chưa Dispose.

WB-04R sửa: test trickle gửi header hợp lệ + payload chưa hoàn thành, dọn task gửi trong `finally`; bỏ timer nay làm test **đỏ** sau 5 s. Thêm seam `ReplacementWaitOverride` (`internal` + `InternalsVisibleTo`) và hai test tất định (đồng bộ bằng `TaskCompletionSource`): hết hạn trong lúc callback chờ → task thoát, `IsTcpConnected = false`, trả slot kiểm bằng hai kết nối sau với trần 2; dừng server trong lúc callback chờ → `StopAsync` xong với hạn 30 s. Việc này lộ lỗi thật: callback chỉ chờ trên token hạn nên dừng server phải đợi hết hạn — sửa bằng cách truyền token liên kết xuống callback. Dispose `_handshakeCts`/`linkedCts`/registration theo thứ tự phụ thuộc, validate timeout tại constructor `ClientSession`, thêm test đóng-trước-Run.

Build 0 warning/0 error, **67/67 pass** (lặp 3 lần). Mutation I đỏ test trickle + timeout-trong-callback (test dừng server vẫn xanh, đúng vì không phụ thuộc hạn); mutation M (bỏ `WaitAsync`) đỏ cả hai test callback. Mutation J vẫn âm tính, giữ ghi chú trung thực. Bằng chứng `TC-WB04-04` cũ đã đánh dấu **không hợp lệ** kèm mục hiệu chỉnh, không xoá lịch sử. Trạng thái: **CHỜ REVIEW vòng 2**, chưa chuyển P2. Hạn chế giữ nguyên: payload pre-auth tới 10 MB/kết nối, chưa chống DoS đầy đủ, thay phiên khi chạm trần bị từ chối tạm thời, chưa Windows/30 máy/website; cleanup chỉ chứng minh được "không ném exception", không có test đỏ.

## WB-05 / P2a — Deadline gửi và phát lệnh độc lập

P1c được Codex chấp nhận ngày 07/12/2026, 67/67 test pass. Gói tiếp theo chỉ xử lý đường gửi server: đọc tất cả caller SendPacketAsync và các đường phát lệnh một/nhiều máy. Deadline hữu hạn cho mỗi lần gửi phải bao gồm chờ write lock và ghi frame; liên kết cancellation của caller/vòng đời phiên. Ghi dở hoặc lỗi ghi phải đóng phiên để không tái sử dụng stream mất đồng bộ. Hủy trước khi ghi cần có hành vi rõ ràng, kiểm thử được.

Phát lệnh nhiều máy với concurrency hữu hạn, không để một slow peer chặn các peer khỏe. Giữ wire protocol và tương thích caller/API; sentCount chỉ là số gửi thành công, không có nghĩa Agent đã thực thi. Kiểm tra cấu hình timeout/concurrency và ghi mặc định là quyết định thiết kế, chưa đo tải. Không thêm dependency khi thư viện chuẩn đủ dùng.

Test tất định: writer bị giữ/slow write, thời gian chờ lock cũng hết hạn, peer khỏe nhận dù peer khác bị chặn, lỗi một peer không hủy cả đợt, cancel/Stop thu hồi task, ghi lỗi không tái sử dụng phiên. Dùng seam nhỏ nếu cần, không dựa vào việc làm đầy socket buffer tùy OS. Ít nhất một regression đỏ trước sửa hoặc mutation có ý nghĩa; sau mutation phục hồi và build/test lại.

Đọc docs hiện có, sổ tay agent và quy ước trước sửa. Phạm vi chủ yếu TcpServer, caller bị ảnh hưởng, test và docs. Chưa làm command ledger/ACK timeout/retry/idempotency/heartbeat/TLS/OS/benchmark; đó là các gói sau. Ghi log WB-05, cập nhật sổ tay và tracker CHỜ REVIEW, commit riêng code/test và docs bằng identity hiện có; không push/merge. Bảo toàn nhật ký tổng và memory đang dirty. Giao xong chờ người dùng báo agent hoàn tất.

## WB-05 đã triển khai — CHỜ REVIEW (07/12/2026)

Đường gửi phía Server nay có **một hạn duy nhất cho mỗi lần gửi** (`TcpSendTimeoutMs = 2000`, `ProtocolConstants.cs:28-30`) bọc cả bước chờ write lock lẫn bước ghi frame, tạo bằng `CreateLinkedTokenSource(ct, _lifetime)` + `CancelAfter` (`ClientSession.cs:164-221`). Huỷ khi còn chờ lock thì trả `false` và **không** đóng phiên (chưa có byte nào rời đi); lỗi hoặc huỷ trong vùng ghi thì `Close()` vì khung có thể dở dang, không được tái sử dụng stream. `PacketFramer.WriteFrameAsync` được tách khỏi `WritePacketAsync` để caller đặt một hạn cho cả hai bước; chữ ký `WritePacketAsync` giữ nguyên nên 5 chỗ gọi phía Agent không đổi.

Phát lệnh nhiều máy dùng cổng `SemaphoreSlim(MaxDispatchConcurrency = 8)` quanh mỗi lần gửi (`TcpControlServer.cs:383-440`), `await Task.WhenAll` nên `sentCount` vẫn là số ghi thành công thật tại thời điểm trả về — không phải số Agent đã thực thi. Bốn lệnh công khai nhận thêm `CancellationToken ct = default` ở cuối danh sách tham số, caller cũ không phải sửa. Wire protocol không đổi.

8 test mới + 2 case validate mở rộng: tổng **75/75 pass**, build 0 warning/0 error (lặp 3 lần). Mutation N (dispatch tuần tự), O (đóng phiên khi huỷ lúc chờ lock), P (không đóng khi ghi lỗi), Q (bỏ `_lifetime`) đều làm test đỏ đúng thông điệp. Hai lần mutation đầu cho kết quả sai lệch và đã sửa: seam đếm cả gói ping 5 s, và vòng ping `Close()` hộ test — chi tiết trong `nguyen-log/04-kiem-thu/2026-12-07-wb-05.md` §5.

Trạng thái: **CHỜ REVIEW**, chưa chuyển P2b. Giới hạn: `sentCount` vẫn chỉ là "đã ghi lên socket" (chưa có `CommandId`/ACK timeout/retry); hạn gửi được kiểm bằng seam nên chưa chứng minh hành vi driver NIC Windows; cổng concurrency là per-call, không phải trần toàn server; chưa chạy Windows/30 máy/benchmark; 2 000 ms và 8 là quyết định thiết kế, không phải số đo.

## Codex review WB-05 / giao WB-05R

07/12/2026: chạy độc lập 75/75 pass tại `b1c20db`. Chưa đóng P2a: thiếu test trần concurrency với targets > limit và cancellation/Stop trong đợt gửi đang chạy (test sau Stop không thay thế được). Giao WB-05R theo `nguyen-log/04-kiem-thu/2026-12-07-review-wb-05.md`; không chuyển phase. Chưa xác nhận lỗi chức năng, yêu cầu bổ sung bằng chứng.

## WB-05R đã xử lý — CHỜ REVIEW vòng 2 (07/12/2026)

Codex chạy độc lập 75/75 pass tại `b1c20db`, không thấy lỗi chức năng nhưng chưa đóng P2a vì thiếu hai bằng chứng: trần concurrency chưa được kiểm với targets > limit, và đường huỷ/Stop của một đợt **đang chạy** chưa được kiểm (test "sau Stop" có targets rỗng). WB-05R chỉ **thêm test**, không sửa sản phẩm — không test nào phát hiện lỗi.

Bốn test mới: `Dispatch_TargetsExceedConcurrency_NeverExceedsLimit` (5 target, trần 2, writer giữ bằng signal và bỏ qua token, đo `maxActive`/`entered`, cửa sổ âm 150 ms, sau release `dispatch = 5`); `Dispatch_ServerStopWhileWriting_CancelsWaitingTargetsWithoutWriting`; `Dispatch_CallerCancelWhileWriting_StopsWaitingTargetsAndKeepsThemOpen` (writer đóng, **hai target chờ vẫn mở**); `Send_CallerCancelledDuringWrite_ClosesSession`. Writer hợp tác token và hạn gửi để 30 s nên kết quả không đến từ timeout.

Mutation: **R** (bỏ gate) đỏ `đỉnh writer đồng thời là 5 nhưng trần mỗi đợt là 2 — trần bị vượt`; **P2** (bỏ `Close()` khi lỗi ghi) đỏ 4/5 — test Stop **vẫn xanh** và đây là điều đúng, vì Stop đóng phiên theo vòng đời chứ không nhờ nhánh đó; **Q2** (bỏ `_lifetime`) làm test Stop treo, đỏ `đợt gửi không kết thúc sau khi Stop — task còn chờ`. Mutation R lần đầu đỏ vì lý do sai (`active == 2` hết giờ khi gate bị bỏ) nên đã đổi sang `active >= 2` + khẳng định đỉnh có thông điệp rõ.

Kết quả: build 0 warning/0 error, **79/79 pass** (lặp 3 lần). Trạng thái: **CHỜ REVIEW vòng 2**, chưa chuyển P2b. Giới hạn giữ nguyên: trần là per-call (không phải giới hạn toàn server khi nhiều request đồng thời); seam chỉ chứng minh cooperative cancellation, không chứng minh huỷ write đang kẹt trong driver; `sentCount` vẫn là "đã ghi lên socket"; chưa Windows/30 máy/benchmark.

## WB-06 / P2b1 — ACK phải thuộc lệnh đã phát

P2a được nghiệm thu độc lập ngày 07/12/2026 tại `01f9f3f`, 79/79 pass. Gói này xây sổ theo dõi lệnh phía server để gate ACK trước mọi side effect. Đọc ControlModels, các lệnh gửi, callback ACK, registry/telemetry, Agent tạo ACK, API và test cũ trước sửa. CommandId/AlertId đã tồn tại trên wire; không ghi nhầm là chưa có ID.

Phạm vi: LOCK/UNLOCK, SHUTDOWN/CANCEL_SHUTDOWN, ALERT_READ. Chỉ chấp nhận ACK có ID, loại lệnh và ClientId phù hợp một lệnh gửi tới đúng phiên TCP. ClientId tiếp tục không phân biệt hoa/thường; ID lệnh là opaque, không tự đổi casing. ACK lặp, giả ID, sai loại, không nằm trong target, hết hạn hoặc từ phiên thay thế không được đổi registry/telemetry. Success=false phải giữ nghĩa thất bại, không báo trạng thái thành công.

Đăng ký pending trước write để không mất ACK đến nhanh trước khi await send trả về; chỉ đăng ký khi target thực sự tới lượt gửi, không ngay khi còn chờ gate. Xử lý race ACK với kết quả write: không ghi đè kết quả đã nhận bằng trạng thái gửi muộn; ghi lỗi có thể đã gửi một phần nên tài liệu phải nói rõ giới hạn, không hứa exactly-once. Hủy/lỗi gửi/phiên đóng phải thu hồi pending phù hợp, không ảnh hưởng phiên mới cùng ID. Không để ledger tăng vô hạn: deadline hữu hạn, giới hạn entry, cleanup và test biên; dùng đồng hồ có thể điều khiển trong test nếu cần. Khi đầy phải từ chối gửi có kiểm soát, không âm thầm bỏ pending đang chờ.

Giữ wire và return API sentCount hiện tại (chỉ gửi thành công, không phải thực thi). Chưa thêm retry, cache idempotency phía Agent, persistence, TLS, heartbeat, UI mới hoặc OS thật. ACK timeout ở gói này nhằm hết hiệu lực/thu hồi pending; bảng trạng thái lệnh/UI và retry tách sau. Trạng thái ACK chỉ là Agent báo cáo, không tự chứng minh OS thực thi.

Test: ACK hợp lệ qua đường gửi thật, ACK đúng ClientId nhưng không có lệnh, sai loại/ID/target, duplicate, casing ClientId, ACK đến nhanh trong write, write fail/cancel, hết hạn, phiên thay thế, bounded capacity và cleanup. Sửa fixture ACK hợp lệ cũ để tạo lệnh thật, giữ nguyên các assertion bảo vệ P1. Tách test ledger/ACK ra file mới nếu hợp lý, tránh tiếp tục dồn mọi case vào file lifecycle đã lớn. Regression/mutation chứng minh gate có tác dụng, sau phục hồi chạy build/full suite.

Áp dụng ponytail: giải pháp nhỏ đủ yêu cầu, không framework/dependency mới khi .NET đủ dùng. Ghi log WB-06, quyết định và giới hạn vào sổ tay, cập nhật tracker CHỜ REVIEW; commit code/test và docs, giữ identity/branch. Không push/merge/amend, không chạm nhật ký tổng hoặc memory đang dirty. Giao xong dừng chờ người dùng báo hoàn tất.

## WB-06 / P2b1 đã triển khai — CHỜ REVIEW (08/12/2026)

Thêm `PendingCommandLedger` (`src/QuanLyPhongMay.Server/TcpServer/PendingCommandLedger.cs`) làm **cổng thứ hai** cho ACK, sau cổng danh tính phiên của WB-03R: một ACK chỉ được đi tới registry/telemetry khi khớp `CommandId` của lệnh đã phát, đúng loại, đúng `ClientId` và đúng **instance phiên TCP** đã nhận lệnh. `CommandId`/`AlertId` đã có sẵn trên wire nên **không đổi wire protocol**; các phương thức lệnh công khai giữ nguyên chữ ký, `sentCount` vẫn là số lần ghi thành công lên socket.

Cấu trúc: trần cứng `DefaultCapacity = 1024`, hạn `DefaultTtl = 30 s`, `PurgeExpired` chạy trong mọi thao tác nên sổ không tăng vô hạn khi Agent không ACK. Đăng ký **trước** khi ghi và chỉ sau khi target đã lấy slot cổng dispatch, nên hàng đợi không sinh entry. Thu hồi khi ghi thất bại/huỷ (`registered && !sent`) và khi phiên đóng (`RemoveForSession` trong `finally` của `RunSessionAsync`, trước `_onClosed`).

`Success = false` được chặn ở ba nơi: `WorkstationRegistry.UpdateAckState` (không bật `IsLocked`/`IsShutdownPending`), `TelemetryService.RecordAlertAck` (không đếm "đã đọc"), và nhật ký dùng category `ACK-FAIL`.

**Hai lỗi thật phát hiện trong lúc làm, đã sửa và ghim bằng test:**
* `Remove` vô điều kiện trong `finally` xoá entry trước khi ACK kịp tới (ACK gần như luôn đến sau khi hàm ghi trả về) ⇒ mọi ACK thành `UnknownCommand`, 12 test đỏ. Sửa thành `registered && !sent`; mutation U ghim lại.
* Ràng buộc "đủ mọi loại ACK" không gỡ được entry cho lệnh tắt máy vì Agent chỉ đi một nhánh. Thêm `PendingCommandSpec.IsTerminal`.

**Fixture ACK cũ đã sửa:** ba test từ WB-03/WB-03R gửi ACK với `CommandId` tuỳ ý mà không phát lệnh nào; nay phát lệnh thật rồi đọc `CommandId` từ frame. Assertion bảo vệ P1 (`Ack_WithMismatchedClientId_IsRejectedBeforeSideEffects`, casing khác vẫn hợp lệ) giữ nguyên.

Test: **93/93 pass** (từ 79), build 0 warning/0 error, lặp 4 lần; 12 case ledger mới trong `PendingAckLedgerTests.cs`, hạ tầng TCP tách sang `TcpTestHarness.cs`. Mutation: **S** (bỏ cổng) đỏ 9/12, **U** (Remove vô điều kiện) đỏ 6/12, **V** (bỏ đăng ký) đỏ 8/12.

Trạng thái: **CHỜ REVIEW**, chưa chuyển P2b2. Giới hạn: chưa có ACK timeout/retry/idempotency phía Agent nên vẫn không phát hiện Agent chết sau khi ghi hoặc thực thi lại; trần 1 024 là toàn cục nên phòng rất lớn có thể bị **từ chối gửi** (có log) thay vì gửi mà không theo dõi; seam `WriteOverride` chỉ chứng minh ACK chen trong lúc `await` của tầng ghi; chưa Windows/30 máy/benchmark.

## Codex review WB-06 — chuyển executor OpenCode / OC-01

93/93 test cũ pass độc lập, regression cancel nhận nhầm ACK SHUTDOWN fail. P2b1 chưa nghiệm thu. OC-01 sửa loại ACK theo action, TTL bao phủ countdown và ownership/duplicate key ledger theo `nguyen-log/04-kiem-thu/2026-12-07-review-wb-06.md`. WorkBuddy hết quota; từ gói này giao đúng phiên OpenCode desktop đang mở. Không chuyển P2b2.

## OC-01 / WB-06R đã xử lý — CHỜ REVIEW (07/12/2026)

Commit code/test `7a89cac`, base `d7d4362`. Sửa đúng ba điểm review và barrier:

1. **ACK theo action:** lệnh cancel chỉ nhận `CANCEL_SHUTDOWN` (terminal, gỡ entry ngay); lệnh shutdown chỉ nhận `SHUTDOWN` rồi `SHUTDOWN_COMPLETED`, **không** nhận `CANCEL_SHUTDOWN`. Giữ hỗ trợ ACK khởi đầu và hoàn tất.
2. **TTL hữu hạn bao phủ countdown:** shutdown dùng `_pendingTtl + DelaySeconds` (delay clamp 5..300 s), nên tối đa 330 s; cancel/lock/alert vẫn dùng cửa sổ ACK 30 s. Test bằng đồng hồ điều khiển của ledger, không chờ thật.
3. **Ownership ledger:** `TryRegister` từ chối key `(ClientId, CommandId)` đang sống thay vì ghi đè; `Remove` chỉ xoá entry thuộc đúng instance `ClientSession`. Cleanup phiên cũ cùng `ClientId` không xoá lệnh phiên mới.
4. **Barrier:** mỗi lần `BarrierAsync` dùng marker RTT tăng dần, không còn xanh nhờ `PingMs` cũ.

Test: **98/98 pass** (93 cũ + regression Codex + 4 case mới), build 0 warning/0 error. Mutation **W** (bộ ACK chung) đỏ 2 case; **X** (shutdown chỉ 30 s) đỏ case countdown; **X2** (TTL 3 650 ngày) đỏ case expiry; **Y** (ghi đè key trùng) và **Z** (Remove vô điều kiện) đỏ case ownership. Chi tiết, lệnh và một lần hiếm 97/98 không tái hiện trong 70 lần full suite sau đó: `nguyen-log/04-kiem-thu/2026-12-07-oc-01.md`.

Trạng thái: **CHỜ REVIEW**, chưa chuyển P2b2. Giới hạn: TTL kiểm bằng đồng hồ điều khiển, chưa chứng minh timer Windows; cancel không mang ID lệnh shutdown cũ nên entry cũ sống tới hết TTL (có biên); ACK timeout không tự reset `IsShutdownPending`/registry; chưa retry/UI/TLS/OS thật/30 máy/benchmark; `sentCount` giữ nguyên nghĩa "đã ghi lên socket".

## OC-02 / P2b2 — Agent không thực thi lại cùng lệnh

Codex nghiệm thu OC-01/P2b1 tại `dd1dc4c`, độc lập 98/98 pass. Executor tiếp tục là OpenCode đúng phiên hiện tại. Gói hữu hạn này bổ sung idempotency phía Agent cho LOCK/UNLOCK, SHUTDOWN/CANCEL_SHUTDOWN và ALERT; chưa tự động retry phía Server. Đọc RemoteControlExecutor, TcpClientAgent, payload/ACK, test và sổ tay trước sửa.

Cùng ID opaque và cùng nội dung lệnh trong cửa sổ lưu phải chỉ gây tác động một lần, kể cả hai lần đến khi lệnh đầu còn chạy. Không khởi động lại countdown, không lặp popup/task đọc alert, không áp dụng lại lock cũ sau unlock mới. Có thể gửi lại ACK đã biết cho duplicate, nhưng không bịa ACK hoàn tất khi còn đang xử lý; không để lỗi gửi ACK làm quên lệnh đã thực thi. Chốt rõ key gồm loại lệnh/ID và cách từ chối ID trùng nhưng nội dung khác; không âm thầm thực thi payload khác. Giữ wire hiện tại và phân biệt ACK báo cáo với kết quả OS thật.

Bộ nhớ có trần và thời hạn; không loại bỏ entry đang thực thi để lấy chỗ rồi cho duplicate chạy lại. Khi đầy phải từ chối có kiểm soát, không gửi Success=true cho lệnh chưa thực thi. Thời gian lưu phải bao phủ countdown tối đa và cửa sổ duplicate được tài liệu hóa; dùng clock/scheduler điều khiển trong test nếu cần, không chờ nhiều phút. Cần xử lý completion/cancel và quyền sở hữu task/CTS để cleanup an toàn. Phạm vi đảm bảo là một vòng đời Agent/executor còn lưu entry: không hứa exactly-once sau restart hoặc sau expiry. Đọc cách executor tồn tại qua reconnect để mô tả chính xác; không tự đổi wire để thêm epoch.

Test có tác động quan sát được và đếm thực thi: duplicate lúc đang chạy/sau hoàn tất, khác ID vẫn chạy, cùng ID khác payload bị chặn, lỗi callback ACK không gây thực thi lại, capacity/expiry/active entry, cancel shutdown không khởi động lại countdown, alert duplicate không tạo thêm task. Chỉ isSimulated/dry-run hoặc fake effect; tuyệt đối không khóa/tắt máy hay bật popup thật. Có ít nhất regression/mutation chứng minh kiểm soát duplicate có tác dụng, giữ các assertion hiện có; build/full test sau phục hồi. Không thêm retry/server UI/TLS/benchmark trong gói này.

Áp dụng ponytail: dùng thành phần .NET sẵn có, không thêm framework. Ghi log OC-02 và quyết định/giới hạn vào sổ tay, tracker CHỜ REVIEW; commit code/test và docs riêng bằng identity/branch hiện có. Không push/merge/amend, không stage dirty cá nhân. Khi test fail lưu đầy đủ output/TRX và điều tra test cụ thể; không lặp hàng chục full suite để che lỗi. Full pass rồi chỉ lặp nếu có thay đổi hoặc giả thuyết lỗi rõ ràng. Xong báo hash/test/giới hạn và dừng chờ review.

## OC-02 / P2b2 đã triển khai — CHỜ REVIEW (07/12/2026)

Commit code/test `7196749`, base `b2ebd64`. Sổ chống lặp phía Agent dùng khóa `(CommandFamily, CommandId/AlertId)` + fingerprint nội dung (không gồm timestamp). Cùng khóa khác fingerprint bị từ chối bằng ACK `Success=false`; duplicate cùng fingerprint không đổi trạng thái, không reset countdown, không mở popup/task thứ hai và không replay ACK cũ (tránh ACK LOCK lịch sử đè trạng thái sau UNLOCK mới).

Entry ghi nhận trước tác động, `Running` không bao giờ bị purge/đẩy ra. Retention **10 phút tính từ lúc hoàn tất**, phủ countdown tối đa 300 s; sổ đầy (256) thì từ chối lệnh mới, kể cả cancel, thay vì quên entry cũ. Countdown shutdown có ownership CTS: task cũ không được xoá target/không gửi `SHUTDOWN_COMPLETED` cho lệnh mới; CTS dispose trong `finally`, `TryCancel` bỏ qua CTS đã dispose. Lỗi callback ACK được nuốt nhưng entry vẫn đóng trong `finally`, nên duplicate vẫn bị chặn.

Test: **108/108 pass** (98 cũ + 10 case mới), build 0 warning/0 error. Lặp riêng class 14 case **5 lần**, mỗi lần 14/14. Mutation **M1** (duplicate chạy lại) đỏ 7/14; **M2** (bỏ chặn cùng ID khác payload) đỏ 3/3; phục hồi sạch. Hai lần đỏ trong quá trình làm đã giữ full stdout/TRX và phân tích đúng test: (1) test capacity kỳ vọng cancel dọn được khi sổ đầy — sửa kỳ vọng theo chính sách từ chối; (2) race test chờ `Task.Run` gọi delay — thêm `WaitForCountAsync`, không sửa code. Chi tiết trong `nguyen-log/04-kiem-thu/2026-12-07-oc-02.md`.

Trạng thái: **CHỜ REVIEW**, chưa chuyển phase. Giới hạn: chỉ bảo đảm trong một vòng đời executor còn entry; mất sổ khi restart và có thể chạy lại sau retention. Entry đang chạy không hết hạn nên task/ACK treo có thể làm đầy sổ và chặn mọi lệnh mới. Duplicate không replay ACK; nếu ACK đầu mất, Server không nhận lại trong gói này. Fingerprint phải cập nhật nếu payload thêm trường ảnh hưởng hành vi. Chưa kiểm OS thật/Windows/30 máy/TLS/benchmark; 256 và 10 phút là quyết định thiết kế, chưa đo tải.

## Codex review OC-02 / giao OC-02R

108/108 test hiện có pass độc lập tại `027c88c`; regression mới ID rỗng/whitespace fail 2/2 do nhánh thực thi bỏ qua dedup. P2b2 chưa đóng. OC-02R từ chối ID invalid trước tác động cho mọi nhóm lệnh, theo `nguyen-log/04-kiem-thu/2026-12-07-review-oc-02.md`. Không chuyển phase; executor OpenCode phiên hiện tại.

## OC-02R đã triển khai — CHỜ REVIEW (07/12/2026)

Commit code/test `ef33a07`, base `798cc8b`. Từ chối ID `null`/rỗng/whitespace trước mọi tác động ở lock/unlock, shutdown/cancel và alert: không đổi state, không tạo/thay/huỷ countdown, không tạo task/popup, không gọi OS, không vào sổ nên không chiếm capacity. Không tự sinh ID thay payload explicit-invalid; ACK lỗi `Success=false` mang ID gốc chỉ để chẩn đoán và **không correlate được** với pending phía Server. Giữ schema/default initializer: JSON thiếu field vẫn được initializer sinh ID; đó là trường hợp khác explicit-invalid, không phải bằng chứng tương thích ID rỗng.

Giữ regression Codex empty/whitespace; thêm null cho lock, null/whitespace cho shutdown/cancel, null/empty/whitespace cho alert. Test shutdown dùng countdown hợp lệ 25 s rồi invalid không reset/huỷ; test alert dùng popup gốc rồi invalid không thay/tạo task; capacity 1 + invalid rồi valid chứng minh invalid không chiếm slot.

Test: **115/115 pass** (108 cũ + 7 case invalid), build 0 warning/0 error. Mutation **R1** (bỏ cổng ID invalid ở lock) đỏ 3/3; phục hồi sạch. Output/TRX giữ tại `/private/var/folders/vy/sb1qhh5d17dfz00xg95kfd6h0000gp/T/opencode/oc02r/`. Chi tiết trong `nguyen-log/04-kiem-thu/2026-12-07-oc-02r.md`.

Trạng thái: **CHỜ REVIEW**, chưa chuyển phase. Giới hạn: ACK lỗi ID invalid không đóng được pending Server; capacity đầy vẫn chặn mọi lệnh mới kể cả cancel/unlock, cần xử lý khả năng phục hồi trước OS thật nhưng chưa mở trong OC-02R; chưa retry/ACK replay/UI/TLS/OS thật/Windows/30 máy/benchmark.

## OC-03 / P2c1 — Phát hiện phiên không trả PONG phía Server

P2b2 nghiệm thu tại `17778cf`, độc lập 115/115 pass. Chuyển sang phần chịu lỗi kết nối trước retry; không coi toàn P2 đã xong. Hiện ClientSession gửi PING định kỳ nhưng nhận bất kỳ PONG có IsPong=true rồi tính RTT từ timestamp peer, chưa có hạn phản hồi.

Gói hữu hạn: PING sau handshake, theo dõi probe đang chờ và deadline hữu hạn, PONG phải khớp probe thật của đúng phiên. Dùng trường SentAtUnixMs có sẵn làm correlation, không đổi wire; tránh trùng probe do clock/race. Không lấy timestamp peer làm nguồn thời gian tin cậy cho deadline/RTT; dùng thời gian elapsed đơn điệu nếu có thể. Chọn chính sách một probe đang chờ hoặc hữu hạn rõ ràng; ACK/JPEG hay PONG giả/cũ/lặp không gia hạn probe đang chờ. PONG hợp lệ cập nhật RTT không âm và cho vòng kế tiếp. Ghi mặc định interval/timeout là quyết định thiết kế chưa đo LAN.

Hết hạn: đóng socket, task kết thúc, gỡ đúng phiên hiện hành, thu hồi slot và pending ledger; phiên cũ timeout không làm ngắt phiên mới cùng ClientId. Stop/cancel phải bỏ chặn sạch, không tạo timer/task mồ côi. Kế thừa deadline gửi P2a, không thêm vòng gửi song song tùy ý. Không chạy heartbeat làm thay deadline handshake trước xác thực.

Test loopback cổng 0: peer vẫn đọc PING nhưng im PONG bị đóng; peer trả đúng sống qua nhiều chu kỳ; PONG sai timestamp/không có probe/lặp không làm sống lại deadline; timeout thu hồi slot/pending, replacement không ảnh hưởng phiên mới, Stop khi đang chờ. Dùng clock/scheduler/seam nhỏ để kiểm deadline không flaky; test thực đường server, không chỉ helper. Mutation bỏ timeout hoặc bỏ correlation phải đỏ đúng lý do.

Lưu ý test cũ dùng PONG tự bịa làm barrier/RTT: khi gate mới chặn unsolicited PONG, phải đổi helper sang đồng bộ có ý nghĩa (ví dụ trả probe thật và quan sát xử lý), không nới production gate cho test. Đọc mọi caller/helper dùng PingMs/SendPongAsync trước sửa; giữ assertion bảo vệ ACK/lifecycle, không xóa test để xanh.

Phạm vi chủ yếu ClientSession/TcpControlServer, constants, test harness và docs. Chưa làm Agent reconnect/watchdog, ACK replay/retry, UI/TLS/OS/benchmark. Ghi log OC-03, quyết định và giới hạn vào sổ tay; tracker CHỜ REVIEW. Build/full test, lưu full output nếu lỗi, không lặp hàng chục suite. Commit code/test và docs riêng, giữ branch/identity và dirty cá nhân; không push/merge/amend. Xong dừng chờ người dùng báo review.

## OC-03 đã triển khai — CHỜ REVIEW (07/12/2026)

Commit code/test `2e7c2f4`, base `17778cf`. Thêm `TcpPongTimeoutMs = 5000`; mỗi phiên chỉ một probe PING đang chờ sau handshake. `SentAtUnixMs` trên wire là token tăng dần trong phiên, không phải giờ peer; PONG chỉ được chấp nhận khi khớp đúng token. RTT tính bằng `Stopwatch` đơn điệu. ACK/JPEG/PONG sai/cũ/lặp không làm mới hạn.

Hết hạn `TcpPongTimeoutMs`: đóng socket, vòng PING kết thúc, `RunSessionAsync` thu hồi pending ledger, slot và registry; phiên cũ timeout không chạm phiên mới cùng `ClientId`. Stop/cancel huỷ vòng chờ sạch. Giữ deadline gửi P2a, không thêm vòng gửi song song.

Test: **120/120 pass** (115 cũ + 5 heartbeat), build 0 warning/0 error; lặp `TcpHeartbeatTests` 5 lần đều 5/5. Test cũ dùng PONG bịa làm barrier đã đổi sang `FrameBarrierAsync` (ScreenFrame thật + chờ bộ đếm frame), không nới production gate và giữ assertion P1. Mutation H1 (bỏ đóng khi timeout) đỏ silent-peer; H2 (bỏ đối chiếu token) đỏ stale/duplicate sau khi bổ sung assertion quan sát probe kế tiếp. Chi tiết trong `nguyen-log/04-kiem-thu/2026-12-07-oc-03.md`.

Trạng thái: **CHỜ REVIEW**, chưa chuyển phase. Giới hạn: phát hiện muộn nhất ~`interval + send budget + pong timeout` (nhanh thì ~10 s với mặc định 5 s + 2 s + 5 s), 10 s không phải hard upper bound; mặc định chưa đo LAN; `SentAtUnixMs` đổi nghĩa thành token nên công cụ ngoài từng đọc như Unix time sẽ sai; chưa Agent reconnect/watchdog, retry/ACK replay, UI/TLS/OS/Windows/30 máy/benchmark. Test không thuộc OC-03 dùng interval 60 s để PING không nhiễu `WriteOverride`, nên chưa có soak heartbeat chen giữa mọi loại traffic.

## OC-04 / P2c2 — Vòng đời kết nối TCP phía Agent

P2c1 được Codex chấp nhận tại `274b820`, độc lập 120/120 pass. Đọc báo cáo review OC-03, sổ tay, TcpClientAgent, capture/LatestFrameSlot, RemoteControlExecutor và caller trước sửa. Correction báo cáo heartbeat: thời gian phát hiện gồm interval + thời gian gửi + pong timeout, không hứa hard bound 10 s.

Vấn đề hiện tại: ConnectionLifecycleLoopAsync dùng WhenAny(sender,receiver), Cancel rồi rời scope mà chưa await cả hai; write handshake/frame/ACK/PONG chưa có deadline gửi như Server. Gói này sửa lifecycle Agent, chưa watchdog/retry lệnh. Mỗi connection có ownership rõ ràng của socket/stream/token/tasks; khi một vòng thoát phải cancel + đóng socket để bỏ chặn I/O, await/quan sát cả hai rồi mới reconnect. Stop phải dọn cả capture loop và mọi task phiên, kể cả lỗi trước khi tạo sender/receiver. Không dùng Task.Run rời rạc để né await.

Đường ghi Agent (handshake, frame đầu, frame thường, ACK, PONG) có deadline hữu hạn gồm chờ lock + write; liên kết caller và token phiên. Lỗi/ghi dở đóng đúng phiên để không tái dùng framing hỏng. Kiểm tất cả caller để không còn đường write bỏ qua. Callback ACK bất đồng bộ phải gắn với đúng phiên nguồn của lệnh; callback cũ sau reconnect không được ghi ACK lên stream mới hay hủy phiên mới. Chọn cách nhỏ đủ ownership, không đổi wire. Giữ executor/dedup sống qua reconnect. Capture không tạo nhiều producer hoặc giữ frame cũ vô hạn; xác định rõ việc bỏ frame từ phiên cũ.

Test fake effects/simulated và loopback cổng 0: EOF/error một vòng dọn vòng kia trước reconnect, slow write/lock deadline, cancel trong connect/handshake/initial frame/đang chạy, nhiều reconnect không tăng số loop sống, ACK của lệnh cũ hoàn tất sau reconnect không ghi lên phiên mới, Stop không treo. Dùng seam nhỏ và signal để đếm task/ownership, không capture desktop thật/khóa/tắt máy. Có regression/mutation chứng minh await/ownership/deadline. Không coi test helper riêng là bằng chứng integration Agent nếu chưa chạy đường Agent.

Không thay chính sách retry lệnh/ACK replay, không TLS/UI/OS/benchmark. Watchdog fail-safe mở khóa và reconnect backoff/jitter là gói sau; giữ giới hạn đó rõ ràng, không tuyên bố hết half-open phía Agent. Nếu phải đổi interface nội bộ callback, cập nhật caller/test và giải thích compatibility. Áp dụng ponytail, không thêm framework khi .NET đủ dùng.

Build/full test, giữ full output/TRX khi lỗi, không lặp hàng chục lượt. Ghi log OC-04, sổ tay và tracker CHỜ REVIEW; commit code/test và docs riêng. Giữ branch/identity và dirty cá nhân; không push/merge/amend. Xong báo kết quả và dừng chờ review.

## OC-04 đã triển khai — CHỜ REVIEW (07/12/2026)

Code/test commit riêng sau bản này; base review OC-03 là `7b9abbd`/`274b820`. Sửa vòng đời TCP Agent: mỗi phiên có `TcpConnection` riêng (socket/stream/write lock/cờ đóng). Khi `WhenAny(sender, receiver)` xong hoặc Stop/lỗi sớm, Agent cancel token phiên, đóng socket để bỏ chặn I/O, `await`/quan sát cả hai vòng rồi mới reconnect. `RunAsync` liên kết capture loop + connection loop nên Stop không để task nền.

Mọi đường ghi Agent (handshake, frame đầu, frame thường, ACK, PONG) có deadline hữu hạn gồm chờ lock + write (`TcpSendTimeoutMs`, mặc định 2 s). Chờ lock quá hạn thì chỉ kết thúc phiên; đã vào vùng ghi mà lỗi/hết hạn thì đóng đúng phiên vì framing có thể dở. Frame đầu chỉ gửi sau handshake; slot frame cũ bị xóa trước khi producer phiên mới chạy.

ACK callback nền gắn với phiên nguồn bằng `AsyncLocal<TcpConnection?>`, nên ACK của lệnh cũ hoàn tất sau reconnect không ghi lên stream mới và không đóng phiên mới. `RemoteControlExecutor` giữ nguyên sổ chống lặp qua reconnect.

Test: **129/129 pass** (120 cũ + 9 lifecycle Agent), build 0 warning/0 error; lặp `TcpClientAgentLifecycleTests` 3 lần đều 9/9. Mutation M1 (bỏ await cleanup) đỏ EOF/reconnect; M2 (ACK theo active connection) đỏ leak ACK cũ; M3 (bỏ deadline) đỏ slow handshake. Chi tiết trong `nguyen-log/04-kiem-thu/2026-12-07-oc-04.md`.

Trạng thái: **CHỜ REVIEW**, chưa chuyển phase. Giới hạn: chưa watchdog fail-safe khi kết nối còn sống nhưng im, chưa reconnect backoff/jitter, chưa retry ACK/lệnh/ACK replay, chưa integration thật Agent↔TcpControlServer cho ACK reconnect, không TLS/UI/OS thật/Windows/30 máy/benchmark. CTS/`SemaphoreSlim` phiên không dispose để tránh race với ACK nền còn giữ reference; socket đã đóng và phiên không tái sử dụng (không có bằng chứng leak OS handle ở cấu hình hiện tại). Correction OC-03: bound heartbeat là `interval + send budget + pong timeout + scheduler delay`; 10 s chỉ khi gửi nhanh.

## OC-04R đã xử lý — CHỜ REVIEW (08/12/2026)

Commit code/test `ff88939`; docs commit riêng. Sửa finding review `7a31673`: `TcpConnection` có `CancellationTokenSource Lifetime`; `Abort()` huỷ token phiên rồi đóng socket; `TryWriteAsync` liên kết CTS gửi với token caller + token phiên + deadline 2s. Giữ `AsyncLocal` ownership.

Test: **133/133 pass** full, **13/13** lifecycle Agent. Giữ regression Codex `Stop_WhileAckWritePending_CancelsBeforeSendDeadline` và thêm 2 case: ACK nền đang ghi khi EOF (`Eof_WhileBackgroundAckWritePending_CancelsOldSessionAndNewSessionStaysAlive`) và ACK nền chờ lock khi EOF (`Eof_WhileBackgroundAckWaitingForWriteLock_CancelsOldSessionAndNewSessionStaysAlive`). Mutation R1 (bỏ liên kết token phiên) đỏ 3/4 case; 1 case pass do giới hạn kịch bản (receiver bị block bởi ACK đếm ngược nên không đọc EOF) — ghi rõ trong `04-kiem-thu/2026-12-08-oc-04r.md`.

Giới hạn giữ nguyên: không watchdog/backoff/retry ACK/TLS/UI/OS thật/Windows/LAN/30 máy/benchmark; không integration thật Agent↔TcpControlServer.

## Codex review OC-04 / giao OC-04R (08/12/2026)

129/129 test cũ pass độc lập tại `9d7f263`. Regression Stop khi ACK đang ghi fail: SendAckAsync dùng CancellationToken.None, không liên kết token phiên. P2c2 chưa nghiệm thu. OC-04R theo `nguyen-log/04-kiem-thu/2026-12-08-review-oc-04.md`; chưa chuyển watchdog.

## OC-05 / P2c3 — Watchdog Agent và fail-safe độc lập reconnect (đã sửa OC-05R, CHỜ REVIEW)

P2c2 nghiệm thu tại `d24f86e`, độc lập 133/133 pass. OC-05 thêm watchdog liveness (PeriodicTimer 250ms, lifetime thuộc `RunAsync`, await khi stop) và fail-safe unlock độc lập reconnect.

- Liveness chỉ gia hạn khi nhận inbound hợp lệ đã parse/dispatch từ connection active (`CmdLockInput/Alert/Shutdown/StreamConfig/Ping` hợp lệ). Không reset khi connect/handshake/ghi JPEG. Payload dở/sai không gia hạn.
- Quá `TcpInboundLivenessTimeoutMs` (mặc định 15s, thiết kế chưa đo LAN) => abort đúng connection active để reconnect. Quá `FailSafeUnlockSeconds` (clamp 1..300, từ payload LOCK) => fail-safe unlock mô phỏng, độc lập reconnect.
- Stop chủ động unlock mô phỏng để không kẹt lock. `TriggerFailSafeUnlockIfDisconnected()` chỉ mở khóa khi đang lock (executor); command LOCK mới ID mới vẫn có hiệu lực, duplicate LOCK cũ không relock.

Test: `TcpClientAgentWatchdogTests` 10 case (Agent thật + fake framed server loopback + simulated). Full suite **143/143 pass** (`oc-05-final-after-restore.trx`). Mutation: bỏ watchdog-abort đỏ case silent-inbound; reset-on-connect bị bắt bởi case repeated silent reconnect (fail). Hiệu chỉnh OC-04R log: case EOF-lock waiter không phải bằng chứng cancellation khi mutation xanh.

Giới hạn: không retry ACK/lệnh/replay/backoff/TLS/UI/OS thật/Windows/LAN/30 máy/benchmark. Khi fail-safe < liveness timeout, unlock xảy ra đúng hạn nhưng abort phiên im có thể trễ hơn tới liveness timeout.

## Codex review OC-05 / giao OC-05R (08/12/2026)

143/143 test cũ pass độc lập tại `a8deb56`. Regression mới cho thấy LOCK ID rỗng vẫn đổi policy fail-safe 1 → 300 giây dù bị từ chối. Đọc code còn thấy timestamp global có thể abort phiên reconnect trước PING đầu. **P2c3 chưa nghiệm thu**; sửa theo `nguyen-log/04-kiem-thu/2026-12-08-review-oc-05.md`, giữ regression đang dirty. Không chuyển phase trước review.

## OC-05R — Sửa fail-safe/liveness theo disposition (đã sửa, CHỜ REVIEW)

Hai lỗi review được sửa, không mở rộng phase. Chi tiết: `nguyen-log/04-kiem-thu/2026-12-08-oc-05r.md`.

- **Policy chỉ đổi khi `Applied`.** Executor (`ExecuteLockCommandAsync`, `ExecuteShutdownCommandAsync`, `ExecuteEmergencyAlert`) trả `CommandDisposition { Applied, Duplicate, Rejected }`; `CommandReceiverLoopAsync` chỉ gọi `ApplyLockPolicy` khi `Applied`, và `MarkInboundLiveness` bỏ qua `Rejected`. `Duplicate` vẫn là inbound hợp lệ nên vẫn gia hạn liveness (Server gửi lại cùng lệnh không làm Agent tự abort phiên khỏe).
- **Hai đồng hồ tách hẳn.** `_lastInboundTicks` chỉ dùng cho fail-safe toàn Agent, không reset khi reconnect. Liveness của phiên mới dùng `_activeSessionActivatedTicks` + grace riêng `2 × liveness` (mặc định 30 s, chừa biên độ PING 5 + send 2 + pong 5 s). Hết grace mới có inbound thì mới quay về `lastInbound` + `liveness`.
- Giữ nguyên ownership/cleanup phiên và `ReferenceEquals` chống packet phiên cũ của OC-04R.

Test: `TcpClientAgentWatchdogTests` **16/16 pass** (3 lần liên tiếp), full suite **149/149 pass** (2 lần liên tiếp). Giữ nguyên regression Codex `InvalidLockId_DoesNotChangeFailSafePolicy`. Thêm 5 case: rejected không trì hoãn unlock thật, conflict cùng ID không áp payload bị từ chối, duplicate sau unlock không relock/không đổi policy, `StaleAgentClock_NewSessionStillGetsItsOwnInboundGrace` (pin finding #2), `RejectedInbound_DoesNotCountAsSessionInbound`.

Mutation: **M1** (áp policy bất kể disposition + mark mọi inbound) đỏ **5** case gồm regression Codex; **M2** (liveness dùng đồng hồ global) và **M2b** (đúng base nhưng không cộng grace) mỗi cái đỏ đúng `StaleAgentClock_...` — cả hai vế của finding #2 đều được pin.

Giới hạn: chưa integration thật Agent ↔ `TcpControlServer` (hai case thật đã thử, không tất định nên loại bỏ chứ không làm yếu); grace 30 s là suy ra từ thiết kế, chưa đo trên LAN; không retry/backoff/ACK replay/TLS/UI/OS thật/Windows/30 máy/benchmark.

Bàn giao: OC-05 do OpenCode (`1e7b362`), review Codex (`9d2e789`), OC-05R do WorkBuddy sau khi OpenCode hết quota giữa đường. **Chờ Codex review, không push/merge.**

## OC-05R2 — Nhất quán trước await ACK, integration Agent ↔ TcpControlServer (đã sửa, CHỜ REVIEW)

Base `9043a25`. Codex chạy độc lập **149/149 pass (32 s)** nhưng **chưa nghiệm thu**. Chi tiết: `nguyen-log/04-kiem-thu/2026-12-08-oc-05r2.md`.

**Lỗi tái hiện được.** `ExecuteLockCommandAsync` đặt `_isLocked` rồi `await SendAckSafeAsync`; Agent chỉ `ApplyLockPolicy` + làm mới mốc **sau** await đó. ACK nghẽn (write lock bận/socket chậm) ⇒ máy đã khóa nhưng policy + mốc vẫn là bộ cũ ⇒ watchdog đọc snapshot cũ và **mở khóa ngay** trong khi LOCK mới đang hiệu lực. Regression `SlowAck_AfterNewLockAccepted_WatchdogDoesNotUnlockWithStalePolicy` dựng đúng kịch bản (giữ write lock của phiên, mốc cũ vượt hạn 2 s, gửi LOCK policy 5 s) và **đỏ trên base trước khi sửa**.

**Sửa nhỏ nhất.** Executor nhận `onLockApplied` (tham số **tuỳ chọn cuối**, 7 caller cũ không phải sửa) chạy **đồng bộ trước khi ghi ACK**; Agent đặt policy + mốc trong callback đó. `_isLocked` thành `volatile`; thêm `MarkApplied()` + `Snapshot()` trả `(locked, applied)` để watchdog đọc một lần, bỏ torn read giữa `IsLocked` và policy. Rejected vẫn không gia hạn; Duplicate không đổi policy/không relock. Giữ nguyên ownership/cleanup/cancellation OC-04R.

**Integration thật (bù cho giới hạn của OC-05R).** File mới `TcpClientAgentServerIntegrationTests`: Agent thật + `TcpControlServer` thật trên loopback, capture simulated — (1) sống qua nhiều heartbeat với 3 PONG **thật**, không reconnect; (2) LOCK/UNLOCK có ACK thật qua `LastAckDetail`, `SessionForTest(id).Close()` → Agent tự reconnect → lệnh trên phiên mới vẫn ACK; (3) silent reconnect vẫn unlock đúng hạn (`InRange(1.8, 4.0)` s). Thêm hook `PongCountForTest` vì không có nó test buộc phải tự bịa PONG.

Test: watchdog **17/17** (3 lần), integration **3/3** (3 lần), full suite **153/153** (2 lần, 32 s/lần) = 149 baseline + 1 regression + 3 integration. Build 0 warning/0 error. Mutation **R1** (hoãn commit xuống sau ACK) đỏ đúng 1 case — pin đúng finding; **R2** (bỏ làm mới mốc trong callback) **xanh** trong kịch bản cũ, nhưng **không phải equivalent mutant**: tham số cũ (policy nền 2 s, chờ 2.1 s, policy mới 5 s) không quan sát được khác biệt, và receiver chỉ mark sau `await`. OC-05R3 đã sửa kịch bản (mốc cũ 2.2 s > policy mới 2 s, giữ ACK qua watchdog) và mutation này **đỏ** — xem mục OC-05R3.

**Hiệu chỉnh docs.** Nhận định ở OC-05R "`dotnet test` không rebuild khi đổi nội dung file" là **sai**; đã kiểm chứng bằng `#error` + mtime bằng đúng mtime DLL → MSBuild vẫn biên dịch lại. Sự cố gốc chỉ còn mô tả đúng như quan sát, **nguyên nhân chưa xác định**. Đã sửa cả sổ tay và log OC-05R.

**graphify.** Skill có thật ở `Foundation-Project/.agents/skills/graphify/SKILL.md` nhưng thuộc dự án khác; binary chưa cài, repo này không có `graphify-out/` ⇒ không cài mới, **rà caller thủ công** và ghi rõ.

Giới hạn: `applied=true` chưa có test pin được (phòng thủ bổ sung); integration chỉ loopback máy đơn; grace 2 × liveness chưa đo LAN; không retry/backoff/TLS/UI/OS thật/benchmark. **Chờ Codex review, không push/merge.**

## OC-05R3 — Snapshot fail-safe nhất quán, publish phiên trước watchdog, callback theo connection nguồn (09/12/2026)

Base `876dcc0` (docs) / code `4371f42`; baseline **153/153 pass**. Code/test `d251442`; docs commit riêng. Chi tiết + mutation: `nguyen-log/04-kiem-thu/2026-12-09-oc-05r3.md`. P2c3 vẫn **CHỜ REVIEW**, chưa nghiệm thu.

- **Một snapshot bất biến.** `FailSafeState(Locked, FailSafeSeconds, LastInboundTicks)` được thay nguyên khối dưới `_failSafeGate`; watchdog đọc một reference, quyết định trên đó, rồi recheck `ReferenceEquals` trước khi hạ khóa. Gate không giữ qua `await`. Xóa `_isApplied`/`MarkApplied()`/`Snapshot()` vì chỉ đặt một chiều, không bảo đảm thế hệ trạng thái.
- **Callback trước ACK, theo nguồn.** `OnLockAppliedByExecutor` dùng `_ackConnection.Value` (connection nguồn), không dùng `_activeConnection`; chỉ mark liveness phiên nếu nguồn vẫn active. Executor gọi callback **trước** khi gán `_isLocked`. Lệnh phiên cũ không kéo dài phiên mới.
- **Publish phiên sau khi khởi tạo mốc.** `_activeSessionActivatedTicks`, `_activeSessionLastInboundTicks`, `_activeSessionHasInbound = 0` được ghi **trước** `Volatile.Write(ref _activeConnection, ...)`; bỏ reset sau frame đầu. Sau idle/reconnect, watchdog không còn dùng mốc phiên cũ để abort phiên mới trong lúc handshake/frame đầu.
- **Hiệu chỉnh R2.** R2 cũ **không phải equivalent mutant**: kịch bản cũ (mốc 2.1 s < policy mới 5 s) không quan sát được; nếu ACK bị chặn, dòng mark sau `await` chưa chạy. Test mới dùng mốc cũ 2.2 s > policy mới 2 s và giữ ACK qua ≥2 tick watchdog; mutation bỏ làm mới mốc **đỏ** đúng assertion.

Test: watchdog **20/20**, integration thật **3/3** (giữ nguyên 3 case R2), 3 regression mới lặp **3/3 ba lần**, full suite **156/156** (36 s) = 153 baseline + 3 test mới; build **0 warning/0 error**. Mutation: M1 callback sau ACK đỏ; M2 bỏ làm mới mốc đỏ (R2 không tương đương); M3 đọc ticks/policy cũ đỏ; M4 publish trước khởi tạo phiên đỏ; M5 callback dùng `activeConnection` đỏ. Sau phục hồi: grep marker = 0.

**graphify:** không dùng được (skill ở dự án khác, binary chưa cài, không có `graphify-out/`) → rà caller thủ công, không nhận đã dùng. Giới hạn: test dùng seam nội bộ + delay/`PeriodicTimer`, loopback máy đơn; không LAN/Windows/TLS/UI/OS thật/benchmark; chưa chứng minh mọi interleaving. **Chờ Codex review, không push/merge.**

## OC-05R4 — Một nguồn trạng thái khóa giữa executor và watchdog (09/12/2026)

Base `937fc0c` (docs review OC-05R3), code `d251442`; Codex chạy độc lập **156/156 pass (36 s)** nhưng P2c3 **chưa nghiệm thu**. Code/test `5bbc63e`; docs commit riêng. Chi tiết + mutation: `nguyen-log/04-kiem-thu/2026-12-09-oc-05r4.md`.

- **Race tái hiện được.** Callback publish `FailSafeState.Locked=true` dưới gate rồi rời gate; executor mới gán `_isLocked=true` ngoài gate. Thread dừng ở ranh giới quá hạn ⇒ watchdog hạ snapshot `Locked=false`; thread tiếp tục khóa lại nhưng snapshot đã mở, không còn fail-safe. Regression `PausedLockCommit_AfterDeadline_...` dùng seam signal tại đúng ranh giới, **đỏ trên base** với thông điệp “Sau khi resume, executor khóa nhưng watchdog đã mở”.
- **Sửa gốc — một nguồn.** `RemoteControlExecutor` nhận `Func<bool>? isLockedProvider`; Agent truyền `GetFailSafeLocked`, nên `IsLocked` đọc thẳng `FailSafeState.Locked` dưới `_failSafeGate`. Khi có provider, executor không gán `_isLocked` sau callback và `TriggerFailSafeUnlockIfDisconnected` không tự hạ bản sao thứ hai. Không đảo thứ tự hai dòng, không giữ gate xuyên `await`.
- **Rà đường trạng thái.** Fail-safe hạ snapshot dưới gate; Stop hạ snapshot rồi Trigger no-op; UNLOCK publish false; duplicate không đổi khóa/policy; rejected không đổi gì. ACK chậm vẫn commit trước ACK; `IsLocked` đúng ngay.
- **Test:** regression mới **đỏ trước sửa**, **xanh 3/3 lần** sau sửa; targeted watchdog + integration thật + executor **45/45**; full **157/157** (37 s) = 156 baseline + 1 regression; build 0 warning/0 error. Mutation **M1** bỏ provider → regression **đỏ** đúng assertion. Giữ nguyên ACK chậm, stale snapshot, delayed frame và integration 3 case.
- **graphify:** vẫn không dùng được (skill dự án khác, binary chưa cài, không có `graphify-out/`) → rà caller thủ công. Giới hạn: seam nội bộ + fail-safe thật 1 s, loopback máy đơn; không LAN/Windows/TLS/UI/OS thật/benchmark; chưa phủ mọi interleaving.

**Chờ Codex review, không push/merge.**

## OC-06 / P2c4 — Reconnect backoff có trần và jitter (09/12/2026)

Base `ba79f7a`; P2c3 đã được Codex nghiệm thu. Code/test `8d53198`; docs commit riêng. Chi tiết + mutation: `nguyen-log/04-kiem-thu/2026-12-09-oc-06.md`.

- **Chính sách.** Thay `Task.Delay(1500, ct)` bằng exponential backoff: cơ số **1 s**, trần **30 s**, jitter giảm **0–25%** (delay nằm trong `[0.75, 1] × backoff`), lần kết nối đầu **không chờ**. Chọn cho phòng ~30 Agent, là quyết định thiết kế chưa đo LAN. Số mũ bị chặn và bộ đếm bão hòa nên delay luôn dương, hữu hạn, không overflow; `Task.Delay(delay, ct)` hủy ngay khi Stop.
- **Reset theo phiên khỏe.** Ban đầu chỉ xét inbound hợp lệ + tuổi từ inbound đầu ≥ 10 s; **điều kiện này bị hiệu chỉnh ở OC-06R** vì một PING rồi im vẫn reset. TCP connect, handshake, ghi JPEG, server accept-rồi-đóng, phiên ngắn/im đều **không** reset. Watchdog/fail-safe vẫn chạy độc lập trong backoff; delay/connect không gia hạn đồng hồ.
- **Endpoint discovery.** `UpdateDiscoveredServer` publish một cặp `(IP, port)` bất biến; mỗi lần thử đọc đúng một reference nên không ghép IP mới với port cũ. Lặp discovery cùng endpoint không reset backoff. Đổi endpoint áp dụng ở lần thử kế tiếp, **không** ngắt phiên đang khỏe; nếu đang chờ backoff thì phải chờ hết delay hiện tại, tối đa bằng trần **30 s**.
- **Test.** 6 test mới: dãy lỗi tới trần + biên jitter + `int.MaxValue`; first-attempt-no-wait / phiên ngắn-im không reset / phiên khỏe reset / lặp endpoint; Stop khi đang chờ không thử lại; fail-safe unlock trong backoff; đổi endpoint dùng cặp mới; integration Agent thật ↔ Server thật dừng rồi trở lại cùng cổng, có heartbeat và LOCK/ACK mới.
- **Bằng chứng.** 6 test mới **6/6**, lặp **3/3 lần**; targeted Agent/lifecycle/integration/executor **64/64** (35 s); full **163/163** (34 s), TRX `oc06-final-green.trx`; build **0 warning/0 error**. Mutation **M1** (coi mọi TCP connect là phiên khỏe) làm test chuỗi đỏ đúng `100/100/100/100` thay vì `100/200/400/100`.
- **Giới hạn.** Loopback máy đơn; server restart cùng cổng; seam nội bộ; 10 s và tham số backoff là quyết định thiết kế chưa đo LAN/30 máy; chưa retry lệnh/ACK replay/TLS/UI/OS thật/benchmark. `graphify` vẫn không dùng được (skill dự án khác, binary chưa cài, không có `graphify-out/`) → rà caller thủ công.

**CHỜ REVIEW** — không push/merge/amend.

## OC-06R — Reset backoff theo traffic trải qua khoảng ổn định (09/12/2026)

Base `c282869`; code/test `30457a2`; docs `7012267`. Codex review độc lập tại `7012267` ngày **10/12/2026**: **164/164 pass**, **35 s** — **đã nghiệm thu P2c4 trong phạm vi loopback**. Chi tiết + mutation: `nguyen-log/04-kiem-thu/2026-12-09-oc-06r.md`; kết luận review: `nguyen-log/04-kiem-thu/2026-12-10-review-oc-06r.md`.

- **Finding tái hiện.** OC-06 chỉ xét `HasValidInbound` + tuổi từ inbound đầu ≥ 10 s. Phiên nhận một PING rồi im tới watchdog 15 s vẫn có tuổi > 10 s nên reset. Regression Agent thật + fake framed server, healthy-duration 50 ms < liveness 400 ms: trước sửa delay `100/100`, kỳ vọng `100/200`.
- **Sửa gốc.** Lưu `FirstValidInboundTicks` và `LastValidInboundTicks` của chính phiên; healthy chỉ khi `Last - First >= HealthySessionMinDuration`. Một packet rồi im có span 0, không reset; traffic hợp lệ trải qua ngưỡng vẫn reset. Không tính bằng tuổi phiên/tổng cleanup. Seam test đổi sang `SessionSpanForTest`.
- **Chính sách phiên từng khỏe rồi mất mạng.** Đã tích lũy đủ span thì tính khỏe; lần im/mất mạng sau đó là lỗi mới, delay kế tiếp về cơ số. Đây là policy đơn giản, ghi rõ trong log/sổ tay.
- **Giữ nguyên.** Stop hủy ngay; fail-safe/watchdog độc lập trong backoff; endpoint atomic; jitter/cap; integration Server restart.
- **Bằng chứng.** Regression **đỏ trước sửa**, **xanh 3/3 lần** sau sửa; 7 test backoff **7/7**; targeted **65/65** (35 s); full **164/164** (35 s), TRX `oc06r-final-green.trx`; build 0 warning/0 error. Mutation **M1** (mọi inbound hợp lệ reset, bỏ span) **đỏ** đúng `100/100` thay vì `100/200`.
- **Giới hạn.** Loopback máy đơn; thời gian test rút ngắn 50/400 ms; policy span đầu–cuối là quyết định thiết kế chưa đo traffic thật; chưa LAN/Windows/30 máy/TLS/UI/OS thật/benchmark/retry/ACK replay. `graphify` vẫn không dùng được → rà caller thủ công.
- **Nghiệm thu.** Codex review độc lập tại `7012267` ngày **10/12/2026**: **164/164 pass**, **35 s**, phạm vi loopback. **P2c4 đã nghiệm thu.**

## OC-07 — ACK timeout chủ động và kết quả lệnh hữu hạn (10/12/2026)

Base `7012267`; code/test `2988a6b` (gồm commit timeout `4969879`); docs commit riêng. Chi tiết + mutation: `nguyen-log/04-kiem-thu/2026-12-10-oc-07.md`.

- **Vấn đề.** `PurgeExpired` chỉ chạy khi có `TryRegister`/`TryAccept`; phòng không phát lệnh mới thì pending không bao giờ hết hạn. Server cũng chỉ có `sentCount` (ghi socket), chưa có kết quả cuối của từng lệnh.
- **Sửa.** Deadline đơn điệu (`Stopwatch` production, seam UTC ticks cho test); vòng hết hạn thuộc `TcpControlServer`, poll ≤100 ms, gọi `ExpireDue()` dù không có traffic; CTS liên kết Stop, Cancel + await trước khi đóng phiên. Kết quả `Acknowledged`/`AckFailed`/`Expired`/`SessionLost`/`WriteFailed`, lịch sử trần 128 **và tuổi 1 giờ**, `/api/overview` trả 20; log `ACK-TIMEOUT`/`ACK-LOST`/`ACK-WRITE` ngoài lock.
- **Semantics.** ACK thất bại là kết quả cuối (không chờ completion); timeout chỉ là kết quả xử lý lệnh, **không** đổi registry hay suy ra trạng thái OS/Agent chưa thực thi. Entry kết thúc đúng một lần dưới lock + kiểm tra identity; phiên cũ không xoá entry mới. `sentCount` giữ nghĩa số lần ghi socket, đã ghi XML doc.
- **Giữ nguyên.** Gate ID/type/ClientId/session, TTL shutdown bao countdown, Stop/race semantics, không retry/ACK replay, không đổi wire/UI.
- **Bằng chứng.** 7 test hành vi mới **7/7** (lặp 3/3); ledger **24/24** (lặp 3/3); full **171/171** (35 s), TRX `oc07-final2.trx`; build 0 warning/0 error. Mutation M1 (bỏ `ExpireDue`), M2 (không gỡ entry), M4 (bỏ `!ack.Success`), M5 (bỏ trần dung lượng), M6 (bỏ giới hạn tuổi) đều **đỏ đúng chỗ**.
- **Giới hạn.** Loopback macOS; TTL test 120–200 ms; poll 100 ms/trần 128 là quyết định thiết kế chưa đo LAN/30 máy; chưa chứng minh mọi interleaving, chưa TLS/UI/OS thật/benchmark/retry/ACK replay. `graphify` vẫn không dùng được → rà caller thủ công.
- **Nghiệm thu.** Codex review độc lập tại `f6f1c95` ngày **10/12/2026**: **171/171 pass**, **35 s**, phạm vi loopback. **P2d1 đã nghiệm thu.** Kết luận: `nguyen-log/04-kiem-thu/2026-12-10-review-oc-07.md`.

**ĐÃ NGHIỆM THU (loopback)** — không push/merge/amend.

## OC-08 — Hợp đồng ACK replay và retry (10/12/2026)

Base `f6f1c95`; **chỉ docs**, chưa sửa production. Tài liệu thiết kế + ma trận test: `05-hop-dong-ack-replay-va-retry.md`. Trạng thái: **thiết kế CHỜ REVIEW**; implementation P2d2 **chưa làm**.

- **Quyết định chính.** Retry tường minh, không timer; giữ `CommandId` cho cùng thao tác và thêm `Attempt` tăng đơn điệu; chỉ retry sau `Expired`/`SessionLost`/`WriteFailed`; `Acknowledged`/`AckFailed` trả kết quả đã lưu, không ghi lại.
- **An toàn replay.** `Attempt` là trường bắt buộc: nếu mở lại key mà không có attempt, ACK cũ đến muộn có thể lọt vào entry mới. ACK retry của LOCK/UNLOCK mang `CurrentLocked` là ảnh chụp trạng thái hiện tại, không phải replay lịch sử; registry chỉ áp sau khi ACK accepted.
- **Ca fail-safe.** LOCK thành công → fail-safe unlock không ACK → ACK cũ bị `UnknownCommand`/`WrongAttempt`; retry LOCK trả `Success=false` + `CurrentLocked=false`, registry về `false`. Nếu không retry, registry có thể còn `true` — khoảng trống state propagation hiện có, không che trong P2d2.
- **SHUTDOWN.** Không retry `SHUTDOWN`/`CANCEL_SHUTDOWN`; không có hợp đồng an toàn để phân biệt ACK mất với máy đã tắt/đang đếm ngược. Lệnh mới phải ID mới sau khi kiểm tra trạng thái.
- **Giới hạn retry.** Descriptor 128 entry/10 phút; tối đa 3 attempt; không retry sau Server restart/evict; Agent dedup 256/10 phút. Không tuyên bố exactly-once qua crash/restart.
- **Tương thích.** Trường additive, không bump protocol version; Agent cũ bỏ qua `Attempt`, retry sẽ hết hạn nhưng không false success. Capability/version là hướng nâng cao.
- **Bàn giao.** Ma trận 24 ca + 8 task T1–T8 với acceptance và thứ tự phụ thuộc. Chưa đánh dấu P2d2 implementation hoàn tất.

**CHỜ REVIEW thiết kế** — không push/merge/amend; implementation chỉ bắt đầu sau review.

## WB-09 / P2d2 T1–T2 — attempt trên wire và cổng attempt của ledger (10/12/2026)

Base `1dcc55b`; OC-07/P2d1 đã nghiệm thu loopback. Code/test `8caf06a`; docs commit riêng. OC-08 là **bản thiết kế chưa được review toàn bộ**, nên gói này vừa rà hợp đồng vừa triển khai **đúng hai task đầu**: T1 (DTO attempt/snapshot, tương thích dữ liệu cũ) và T2 (ledger gate theo attempt, kết quả/API có attempt). Chi tiết + mutation: `nguyen-log/04-kiem-thu/2026-12-10-wb-09.md`.

- **T1.** `Attempt` (int, mặc định 0) trên `LockInputPayload`/`ShutdownCommandPayload`/`EmergencyAlertPayload`/`AckResponsePayload`; `CurrentLocked` (bool?) trên ACK; `Attempt` trên `PendingCommandSpec`/`PendingCommandResult`. Agent **echo** `Attempt` ở cả 5 chỗ tạo ACK và nhánh từ chối; ACK LOCK/UNLOCK thành công mang `CurrentLocked`. JSON cũ thiếu trường đọc ra 0/null; tên trường cũ không đổi.
- **T2.** `PendingAckOutcome.WrongAttempt`; cổng `TryAccept` theo thứ tự **tồn tại → phiên → attempt → loại → lặp**, so **khác** (không chỉ nhỏ hơn) và đứng **trước** bước ghi nhận loại ACK. Spec lấy `Attempt` từ chính payload nên entry và frame không lệch. `PendingCommandResult.Attempt`; `/api/overview` trả `attempt`; log từ chối kèm attempt.
- **Giữ nguyên.** Không đổi hành vi lệnh thường (mọi entry production hiện có attempt 0); không endpoint retry, descriptor, retry tự động, Agent replay, UI, OS thật; không đổi wire/framing/packet type.
- **Bất nhất thiết kế đã sửa trong docs:** (1) mục "Bắt buộc môn học" gán retry/`Attempt` thành yêu cầu giảng viên là **sai** — đã chuyển thành tiêu chí nội bộ P2d2 và ghi rõ là **cải tiến nâng cao** (F04 chỉ yêu cầu alert + đếm `ALERT_READ`); (2) attempt key mô tả như khóa 3 thành phần sẽ trái T13; (3) "attempt thấp" chỉ nói một chiều; (4) ranh giới T1/T6 của echo attempt.
- **Finding chưa sửa:** `TryRegister` chỉ trả `bool` nên T4/T5 chưa phân biệt được "coalesce vì đang pending" với "sổ đầy"; **T5 phải sau T6** (nếu Server gửi attempt 1 khi Agent chưa hiểu attempt thì ACK bị `WrongAttempt` ⇒ `Expired`, không false success nhưng retry vô ích); `CurrentLocked` mới ở trên wire, registry **chưa** áp (T7) nên ca fail-safe chưa hội tụ; Dashboard hiện tại chưa tiêu thụ `commandResults`.
- **Bằng chứng.** 11 test mới (5 hợp đồng serialize + 3 ledger + 3 executor) **11/11**; full suite **182/182 pass, 35 s** (171 baseline + 11); build **0 warning/0 error**; `git diff --check` sạch. Mutation: bỏ cổng attempt đỏ 2 test; đặt cổng attempt **sau** `Seen.Add` đỏ đúng test "ACK sai attempt không chiếm loại ACK"; bỏ `Attempt` khỏi result đỏ đúng assertion. Phục hồi + build `--no-incremental` rồi chạy lại full suite.
- **Giới hạn.** Loopback macOS; chưa LAN/Windows/30 máy/TLS/UI/OS thật/benchmark; projection `/api/overview` kiểm ở tầng DTO + camelCase, **không** qua HTTP host thật; `graphify` vẫn không dùng được (binary chưa cài, repo không có `graphify-out/`, skill thuộc dự án khác) → rà call site thủ công.

**ĐÃ NGHIỆM THU loopback** (Codex review độc lập tại `f85a7d1`, code `8caf06a`): **182/182 pass, 35 s**, `git diff --check` sạch, ngày 10/12/2026. **Chưa** nghiệm thu retry end-to-end (chưa có descriptor/T5/T6). Kết luận: `nguyen-log/04-kiem-thu/2026-12-10-review-wb-09.md`.

## WB-10 / P2d2 T3 — sổ descriptor retry hữu hạn (10/12/2026)

Base `f85a7d1`. Phạm vi: **chỉ T3** — registry lưu bằng chứng của lần phát để retry sau này. **Chưa** mở endpoint retry, chưa tự gửi lại, chưa đụng T4–T8.

- **Registry.** `RetryDescriptorRegistry` trần **128**, tuổi **10 phút** tính từ lần phát đầu, đọc **không** gia hạn; đầy thì đẩy entry **cũ nhất**; `Clear()` một chiều khi Stop nên callback/lần phát còn chạy không tạo lại descriptor. Danh tính `(ClientId, CommandId)` — broadcast tạo một descriptor cho mỗi máy.
  **Hiệu chỉnh WB-10R/R1:** bản WB-10 dùng `DateTimeOffset.UtcNow` cho TTL/eviction và gọi đó là "đồng hồ đơn điệu" — **sai**. WB-10R tách elapsed (Stopwatch) khỏi UTC audit.
- **Nội dung descriptor.** Packet type, **bản sao** byte payload đã ghi lên wire (không giữ tham chiếu mảng mutable), fingerprint canonical (bỏ ID/attempt/timestamp), family `LOCK|UNLOCK|ALERT`, actor, attempt, kết quả cuối. `PayloadSnapshot` trả bản sao mỗi lần đọc.
- **Thời điểm tạo.** Sau khi `TryRegister` của ledger thành công và **trước** khi ghi socket: lệnh bị từ chối đăng ký không có descriptor; lệnh ghi hỏng có descriptor với `WriteFailed` (R3 cho phép retry). Registry đầy/đóng **không bao giờ** chặn lệnh.
- **Liên kết kết quả.** Bản WB-10 ghép theo attempt + phiên và coi nhánh `session: null` là chấp nhận được — **sai**: `TryAccept` purge toàn cục nên caller A ghi log kết quả của B, và kết quả của B bị mất vĩnh viễn. **Hiệu chỉnh WB-10R/R2:** kết quả mang `PendingCommandRegistration` của entry nguồn; chỉ ghép khi trùng registration; không suy từ caller. **R3:** descriptor tạo muộn đọc `registration.Terminal`, không treo "đang chờ".
- **Không lưu shutdown.** `SendShutdownCommandAsync` truyền `seed: null`: SHUTDOWN/CANCEL không có descriptor, đúng R8 (không retry).
- **Actor.** Lấy từ `actorUsername` của lệnh (nguồn: `session.Username` ở `ServerApiEndpoints`; `"host"` cho lời gọi nội bộ). Không suy từ handshake Agent, không bịa.
- **F1/F2/F3.** Không sửa gì thêm ngoài phần T3 cần: `TryRegister` vẫn trả `bool` (F1, thuộc T4); `CurrentLocked` vẫn chưa được registry áp (F3, thuộc T7). **F2 chốt lại: T5 phải sau cả T6 và T7** — chỉ echo `Attempt` chưa đủ an toàn cho replay vì retry LOCK/UNLOCK còn cần `CurrentLocked` được áp thì `IsLocked` mới hết sai sau fail-safe.
- **Bằng chứng.** 11 test mới qua Server + Peer thật: payload/target/actor, broadcast riêng từng máy, write failure, trần/eviction (ledger còn nguyên), tuổi biên 10 phút, đọc không gia hạn, snapshot độc lập, shutdown không lưu, liên kết theo attempt/phiên, hết hạn, Stop/restart. Full suite **193/193 pass, 35 s** (182 baseline + 11); build **0 warning/0 error**; `git diff --check` sạch. Mutation: bỏ tạo descriptor **11 đỏ**; bỏ copy payload **1 đỏ** (`NotSame`); bỏ ghép kết quả ACK **1 đỏ**; đổi biên `>=` thành `>` **2 đỏ**; bỏ `Clear` khi Stop **1 đỏ**.
- **Giới hạn.** Loopback macOS; chưa LAN/Windows/30 máy/TLS/UI/OS thật/benchmark; descriptor giữ tham chiếu phiên (tối đa 128 object, tối đa 10 phút); chưa có caller production tạo attempt > 0 nên phần "attempt cũ không ghi đè" kiểm bằng API registry; `graphify` vẫn không dùng được (binary chưa cài, repo không có `graphify-out/`, skill thuộc dự án khác) → rà call site thủ công.
- **Retry vẫn là cải tiến nội bộ**, không phải yêu cầu giảng viên (F04 chỉ yêu cầu alert + đếm `ALERT_READ`).

**CHƯA NGHIỆM THU** — Codex review `8b98492`/`bfacb55`: 193/193 pass, 35 s, `git diff --check` sạch, nhưng có R1–R3 (xem `nguyen-log/04-kiem-thu/2026-12-10-review-wb-10.md`). WB-10R sửa các finding này; T4–T8 vẫn chưa mở.

## WB-10R / P2d2 T3 — sửa R1–R3 sau review (10/12/2026)

Base `bfacb55`. Chỉ sửa ba finding; **không** mở T4–T8, không đổi wire, không endpoint retry.

- **R1 — đồng hồ.** `RetryDescriptor` giữ `FirstSentAtUtc` (audit) **và** `FirstSentAtElapsed` (đơn điệu). `RetryDescriptorRegistry` nhận hai seam độc lập: `Func<TimeSpan>` (mặc định `Stopwatch.GetElapsedTime`) và `Func<DateTimeOffset>` (audit). TTL/eviction chỉ dùng elapsed. Regression: UTC lùi 1 giờ/tiến 2 ngày không đổi TTL; eviction theo elapsed dù UTC đảo thứ tự.
- **R2 — danh tính kết quả.** Thêm `PendingCommandRegistration` cho mỗi lần đăng ký; `PendingCommandResult.Registration`; `TryAttachResult(result)` bỏ tham số phiên và chỉ ghép khi `ReferenceEquals(descriptor.Registration, result.Registration)`. Rà 5 đường ACK/register/expiry/close/write-fail. Regression: ACK ở A làm expire B ⇒ descriptor B vẫn `Expired`; kết quả cũ sau evict/reinsert cùng key/attempt không ghép.
- **R3 — cửa sổ đăng ký.** `TryAdd` nhận registration và copy `registration.Terminal`; seam `AfterRegisterOverride` chạy đúng giữa `TryRegister` và `TryAdd` (không sleep). Regression: entry kết thúc trong cửa sổ ⇒ descriptor vẫn có `WriteFailed`.
- **Phụ trợ.** `expiryPollInterval` thành tham số constructor (mặc định 100 ms) để test R2 tất định và vận hành chỉnh; `TryRegister` có overload trả registration; harness đổi `retryClock` → `retryElapsed` + `retryUtcNow`.
- **Bằng chứng.** `RetryDescriptorTests` **16/16**; full suite **198/198 pass, 34 s** (193 + 5); build **0 warning/0 error** kể cả `--no-incremental`; `git diff --check` sạch. Đỏ khi hoàn nguyên từng semantics: R1 2/2, R2 caller 1/1, R2 registration 1/1, R3 1/1. Chi tiết: `nguyen-log/04-kiem-thu/2026-12-10-wb-10r.md`.
- **Ràng buộc T4.** `TryAdd` giữ descriptor cũ khi key còn sống; retry phải cập nhật descriptor hiện có (attempt/registration/terminal) bằng API riêng, không dựa vào `TryAdd`.
- **Giới hạn.** Loopback macOS; chưa LAN/Windows/30 máy/TLS/UI/OS thật/benchmark; chưa có caller production tạo attempt > 0; graphify vẫn không dùng được.

**CHỜ REVIEW LẠI** — không push/merge/amend; T4 đã triển khai quyết định thuần ở SUB-01, T5–T8 chưa mở.

## SUB-01 / P2d2 T4 — quyết định retry (10/12/2026)

`RetryDecisionPolicy` trả đúng bảy outcome của hợp đồng: `Allowed`, `CoalescedPending`, `CachedFinal`,
`DeniedKind`, `DeniedHorizon`, `DeniedAttempts`, `MissingDescriptor`; có `RetryCapacityState` riêng để
phân biệt pending tồn tại với sổ đầy. Policy thuần, không socket/endpoint, không consume attempt. Test
targeted **19/19 pass**, full suite **201/201 pass, 34 s**. **CHỜ REVIEW**. T5–T8 chưa mở.

## SUB-02 / P2d2 T6 — Agent duplicate/retry và snapshot (10/12/2026)

`RemoteControlExecutor` đã cập nhật reply attempt đơn điệu, duplicate LOCK/UNLOCK trả snapshot fail-safe hiện
tại, duplicate ALERT không tạo task/popup thứ hai, rejection LOCK mang `CurrentLocked`, attempt âm bị chặn.
Targeted **28/28 pass**, watchdog/lifecycle **40/40 pass**, full suite **205/205 pass, 35 s**. **CHỜ REVIEW**. T5 endpoint và T7 registry chưa mở.

## SUB-03 / P2d2 T7 — registry/telemetry theo snapshot ACK (10/12/2026)

`WorkstationRegistry` áp `CurrentLocked` từ ACK LOCK/UNLOCK kể cả `Success=false`; ACK legacy null chỉ
fallback khi success. Ledger gate giữ side effect ngoài ACK đúng client/session/command/type/attempt; UDP
ordering không được tuyên bố realtime/global vì chưa có epoch. Targeted **34/34 pass**; full suite **207/207 pass, 35 s**.
**CHỜ REVIEW**. T5/T8 chưa mở.

## SUB-04 — sửa review F1/F3 sau SUB-01–03 (10/12/2026)

F1: `CommandRecord` giữ callback ownership theo owner-generation; generation mới hơn được handoff, cùng generation chỉ nhận attempt không thấp hơn, stale/conflict không cướp owner. F3:
loopback Agent thật + `TcpControlServer` thật chứng minh LOCK → fail-safe unlock → retry cùng ID attempt 1
→ snapshot false/`AckFailed`/registry false. Targeted F1/F3 **2/2 pass**; full suite **210/210 pass, 34 s**.
F2 atomic reservation/advance vẫn chưa làm; **CHỜ REVIEW LẠI**, T5 chưa mở.

## Review độc lập SUB-01/T4 + SUB-02/T6 + SUB-03/T7 (10/12/2026)

Codex review độc lập tại `9007e62`: full suite trước regression **207/207 pass, 34 s**;
targeted T4/T6/T7/ledger **81/81 pass** (19 + 28 + 7 + 27). Review giữ nguyên trạng thái
**CHỜ REVIEW**, chưa mở T5.

- **F1 cần xử lý trước T5:** duplicate đang chạy qua reconnect có thể nâng `ReplyAttempt`
  nhưng task nền giữ callback phiên cũ, nên ACK attempt mới không tới phiên retry. Regression
  `TcpClientAgentLifecycleTests.DuplicateRunningAfterReconnect_ReplyMustReachNewSession`
  tái hiện đỏ (timeout 7 s). Chi tiết: `nguyen-log/04-kiem-thu/2026-12-10-review-sub-01-03.md`.
- **F2 là precondition atomic:** T4 chỉ trả policy/capacity observation; chưa reserve/advance
  attempt và `RetryDescriptor` chưa có API cập nhật generation/phiên. Không coi `Allowed` là
  đã reserve; T5 cần primitive atomic chung với ledger.
- T7 snapshot/stale/failed ACK đúng trên gate accepted/unit-harness, nhưng **chưa có integration
  Agent thật + TcpControlServer thật** cho LOCK → fail-safe → retry → ACK `CurrentLocked=false`
  → registry false. Hai test T7 mới không phải bằng chứng end-to-end.

## Review độc lập SUB-04 (10/12/2026)

Review tại `7a0def8`/`98777ba`: F3 loopback Agent thật + `TcpControlServer` thật đạt **1/1**;
targeted handoff phiên mới/F3/shutdown **3/3**. Regression bổ sung phát hiện F1 chưa đóng:
packet phiên cũ cùng `Attempt` vẫn có thể reclaim `ReplyCallback`, và các đường gửi đọc
`ReplyAttempt`/callback bằng hai lock riêng, chưa có snapshot tuple nguyên tử. Full suite độc lập
**209 pass, 1 fail / 210** (failure là regression `Alert_SameAttemptFromOldSessionCannotReclaimNewOwner`).

F3 nay assert rõ registry stale `true` sau Agent fail-safe trước retry, rồi `false` sau ACK
`CurrentLocked=false`/`AckFailed`; tuy nhiên attempt 1 vẫn đăng ký qua `LedgerForTest` vì chưa
có T5 endpoint. SHUTDOWN/CANCEL tiếp tục không có descriptor và duplicate không handoff.
F2 reservation/advance atomic vẫn ngoài phạm vi và chưa triển khai. **CHỜ REVIEW LẠI**, T5
chưa mở. Chi tiết: `nguyen-log/04-kiem-thu/2026-12-10-review-sub-04-01.md`.

## Review độc lập SUB-04R (10/12/2026)

Review tại `8c6a8a1`/`2eec451` đạt F1/T6 và F3/T7 trong phạm vi loopback: generation lấy từ
connection lifetime, stale generation kể cả attempt cao không reclaim, cùng generation không
downgrade attempt, generation mới giữ `Math.Max` attempt; mọi ACK record dùng snapshot
attempt+callback trong một lock. Regression ownership được tăng cường để chứng minh các thứ tự
này. Targeted **7/7 pass**; full suite độc lập **210/210 pass, 34 s**.

Integration F3 vẫn chứng minh registry `true` stale sau fail-safe rồi `false` sau retry
`CurrentLocked=false`/`AckFailed`, nhưng đăng ký retry còn qua `LedgerForTest` vì T5 endpoint
chưa có. SHUTDOWN/CANCEL vẫn ngoài retry policy; duplicate không handoff, không mở rộng retry
shutdown ngoài phạm vi. T4 pure policy chưa có reservation/advance atomic; đề xuất task F2 primitive atomic
nhỏ tiếp theo. **Đóng F1/T6/F3/T7 trong scope loopback; T5 vẫn CHỜ F2 và endpoint thật.**
Chi tiết: `nguyen-log/04-kiem-thu/2026-12-10-review-sub-04r-01.md`.

## SUB-05 / P2d2 F2 — reservation/advance atomic trước T5 (10/12/2026)

`RetryReservationCoordinator` là primitive nội bộ, chưa mở endpoint và không tự ghi socket. Dưới một
coordinator lock, nó recheck capacity/pending trong ledger, kiểm tra policy rồi đăng ký đúng một
`PendingCommandRegistration` và thay descriptor bằng generation mới; request đồng thời cùng key trả
`CoalescedPending`. Lock order giữ ledger → descriptor như đường phát thường; không giữ lock qua I/O.
`TryAdvance` kiểm lại terminal retryable (`Expired`/`SessionLost`/`WriteFailed`) dưới lock, nên cached
final không bị biến thành retry. First-sent elapsed/UTC, fingerprint và actor gốc được giữ; attempt mới
không được gia hạn horizon. Reservation chỉ là quyền chuẩn bị frame: caller phải xử lý write/cancel;
không tuyên bố transaction hay exactly-once với socket, và không rollback sau khi có thể đã ghi.

Loopback test qua `TcpControlServer` + Agent seam chứng minh initial registration hết hạn, retry reserve
được đúng một generation và request thứ hai coalesce; payload/attempt mới và first-sent horizon được giữ.
Targeted **1/1 pass**. Trạng thái **CHỜ REVIEW**; T5 endpoint chưa mở.

## SUB-05R / P2d2 F2-01 — lifecycle reservation (10/12/2026)

Review độc lập `1438e71` tái hiện close giữa precheck và `TryRegister`; đã sửa bằng lifecycle lease
synchronous trên `ClientSession` và check sát insert. Seam chặn sau check đầu, chờ `Close` +
`RemoveForSession` hoàn tất rồi resume; coordinator từ chối trước registration, không tạo orphan/tiêu
attempt. Close sau check sát insert để reservation thắng và cleanup `SessionLost` của phiên sở hữu
pending; không giữ lock qua await/socket.
Regression **1/1 pass**, full suite **212/212 pass, 35 s**, `git diff --check` sạch. **CHỜ REVIEW**;
T5 endpoint chưa mở.

## SUB-05R3 / P2d2 F2 — ledger-gate lifecycle proof (10/12/2026)

SUB-05R2 còn TOCTOU giữa coordinator check và `TryRegister`. Đã chuyển closed-check vào bên trong
`PendingCommandLedger._gate`, ngay trước dictionary insert; `RemoveForSession` dùng cùng gate. Close
trước check bị từ chối với `SessionUnavailable`; close sau check cho phép reservation linearize trước,
cleanup chờ gate rồi finalize `SessionLost`, không orphan pending. Targeted close **3/3 pass**, full
suite **215/215 pass, 35 s**, `git diff --check` sạch. **CHỜ REVIEW**; T5 chưa mở.

## Review độc lập SUB-05R (10/12/2026)

Review tại `c5cdfc7`/`2197c22`: lifecycle lease serialize retry callers và final closed recheck xử lý
được close trước recheck. Tuy nhiên `Close` không lấy lease; final `IsClosedForRetry` và
`PendingCommandLedger.TryRegister` chưa cùng synchronization point. Ledger `_gate` bảo vệ
`TryRegister`/`RemoveForSession` khi close đã vào đường cleanup (barrier chứng minh không còn pending),
nhưng chưa có seam/proof cho thread bị preempt sau final check trước lời gọi insert, cũng chưa có
stop gate chung với descriptor `Clear`.

Đã bổ sung concurrent-reserve, close/ledger barrier và capacity-vs-pending regressions; targeted
**4/4 pass**, full suite độc lập **214/214 pass, 34 s**. F2 policy/capacity đạt primitive scope,
nhưng lifecycle/Stop **chưa đủ evidence để chuyển T5**. Chi tiết:
`nguyen-log/04-kiem-thu/2026-12-10-review-sub-05r-01.md`.

## Review tổng P2d2/T5 — VERIFIED_LOCAL (11/12/2026)

Review SUB-07 được kiểm lại trên HEAD `035bdc3` rồi chốt code/tests tại commit `17a438e` (`fix(retry): bind write-failure cleanup to attempt`). Finding thực tế: callback `onWriteFailure` và các đường `finally` trước đây chỉ xoá theo `(session, commandId)`. Nếu write attempt cũ bị expiry dọn trong lúc còn in-flight rồi retry attempt mới đăng ký cùng ID, cleanup cũ có thể finalize nhầm generation mới. Sửa nhỏ: `PendingCommandLedger.Remove` nhận `expectedAttempt`; callback parse đúng command packet + attempt; `SendOneAsync`, retry failure và coordinator rollback truyền attempt của chính registration. Packet JPEG/PING/packet JSON không nhận dạng được không đi qua callback finalize.

Regression deterministic `RetryDescriptorTests.ExpiredWriteFailure_DoesNotFinalizeNewRetryAttempt` chứng minh interleaving expiry → retry attempt 1 → write attempt 0 fail; targeted `RetryDescriptorTests` **25/25 pass**. Full command độc lập `dotnet test tests/QuanLyPhongMay.Tests/QuanLyPhongMay.Tests.csproj --no-restore --nologo -m:1 -p:UseSharedCompilation=false`: **222/222 pass, 35 s**; `git diff --check` sạch. HTTP test có auth matrix unauth/Viewer/CoAdmin/Host PIN, input và outcome; ModuleInitializer đặt `PHONGMAY_REQUIRE_PIN_ON_LOCALHOST=true` cho process test trước khi config lazy nạp, không sửa `.env`.

Kết luận chỉ `VERIFIED_LOCAL`: endpoint/caller, callback generation cleanup và HTTP/TCP loopback evidence đã được kiểm chứng trên HEAD hiện tại. Không chứng minh mọi interleaving, socket transaction/exactly-once, TLS/trust, Windows/OS thật, LAN hay benchmark. T6/T7 giữ acceptance độc lập `9f9b628`/`d488aab`; F2 giữ primitive/Stop-Clear scope `d8ab568`, report **2/2**. Bước kế tiếp cụ thể là P3 threat model + trust/cert/fail-closed tests; sau đó người dùng cung cấp manifest Windows/LAN trước P4/P5. Không đánh dấu toàn roadmap complete.

## Review độc lập SUB-05/F2 (10/12/2026)

Review tại `6f0ca26`/`1682511`/`7741ad7` tái hiện finding F2-01: `TryReserve` chỉ kiểm
`IsClosedForRetry` trước policy/ledger, còn `PendingCommandLedger.TryRegister` không kiểm session
đóng. Regression barrier đóng session giữa hai bước nhưng primitive vẫn trả `Reserved`, tạo
registration/descriptor attempt mới trên session đã đóng. Concurrent reserve đã được kiểm bằng
`Task.WhenAll`: một `Reserved`, một `CoalescedPending`.

Targeted không tính regression đỏ **20/20 pass**; regression F2-01 **1 fail**; full suite độc lập
**211 pass, 1 fail / 212**. Stop/evict sau khi `Clear` có reference guard, nhưng chưa có stop gate
atomic với in-flight reservation; primitive không nhận cancellation token. **F2 chưa đạt để chuyển
T5**. Cần task nhỏ bổ sung session lifecycle/Stop gate cùng ledger registration, rồi regression
closed/replaced/Stop và capacity-vs-pending coordinator. Chi tiết:
`nguyen-log/04-kiem-thu/2026-12-10-review-sub-05-01.md`.
