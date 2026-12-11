# SUB-07 — Review tổng P2d2/T5 draft

> **Historical review artifact.** Baseline dirty và số liệu `221/221` bên dưới là ảnh chụp ngày 10/12/2026. Xác minh sau cùng trên HEAD hiện tại (`17a438e`) và regression generation cleanup nằm ở [2026-12-11-review-p2d2-final.md](2026-12-11-review-p2d2-final.md).

Ngày: 10/12/2026
Reviewer: Codex GPT-5.6 Luna (độc lập với executor SUB-06)
Baseline tham chiếu: `02f324f` và working tree dirty hiện tại

## Kết luận

Endpoint `POST /api/control/retry` đạt scope local/loopback sau một finding thực tế đã sửa:

- HTTP host thật được dựng trên loopback, gọi qua `HttpClient`, đồng thời có Agent/`TcpControlServer` TCP thật.
- Auth/permission: unauth `401`, Viewer `403`, CoAdmin được retry, Host qua `X-Nega-Admin-Pin` được retry.
- Input thiếu/trống và JSON hỏng trả `400`; payload tùy ý không được dùng để dựng frame.
- Pending retry coalesce trả `409`, không tăng attempt; descriptor cached trả `200`, không ghi frame mới.
- Retry allowed ghi đúng frame cùng `CommandId`, payload gốc và `Attempt=1`; ACK attempt mới được nhận và cached result trả lại.
- Không có bằng chứng OS thật, LAN, benchmark hoặc capture; các giới hạn đó vẫn ngoài scope.

Chưa nên gán P2d2 “hoàn tất toàn bộ” chỉ từ review này: endpoint là local/loopback evidence, chưa phải rollout production/LAN. Caller vẫn phụ thuộc F2 reservation primitive và T6/T7 semantics đã được review riêng.

## Finding và thay đổi

### F-01 — outcome không tạo attempt mới vẫn báo attempt kế tiếp (đã sửa)

`TcpControlServer.RetryCommandAsync` trước đây trả `original.Attempt + 1` cho mọi outcome sau `TryReserve`, kể cả `CoalescedPending`, `CachedFinal`, `Denied*` và capacity/session rejection. Điều này làm API ngụ ý đã tạo attempt/frame dù coordinator không reserve.

Đã sửa tại `src/Nega.Server/TcpServer/TcpControlServer.cs:352-359`: các nhánh không `Reserved` trả `original.Attempt`; nhánh gửi thành công và `WriteFailed` vẫn trả `nextAttempt`. Regression deterministic tại `tests/Nega.Tests/RetryEndpointTests.cs:62-92`; HTTP coalesce/cached được kiểm tại `tests/Nega.Tests/RetryHttpEndpointReviewTests.cs:108-147`.

### F-02 — write failure có thể bị close cleanup phân loại thành SessionLost (đã sửa)

Tái hiện từ test có sẵn `RetryDescriptorTests.WriteFailure_KeepsDescriptorWithWriteFailedTerminal`: `WriteOverride` ném lỗi, `ClientSession.SendPacketAsync` đóng socket, rồi callback close có thể thắng dispatcher thu hồi pending. Descriptor khi đó là `SessionLost` thay vì `WriteFailed`, trái acceptance retry write failure.

Đã thêm callback `onWriteFailure` tại `src/Nega.Server/TcpServer/ClientSession.cs:27,100-112,335-350`, được nối từ `TcpControlServer` và thu hồi/ghép đúng registration trước `Close`. Socket vẫn đóng, nên không nới lifecycle safety; cleanup sau đó là no-op. Test cũ và endpoint retry đều xanh.

## Bằng chứng chạy

- Baseline trước review: `dotnet test ...` **219/219 pass**.
- Targeted sau regression + HTTP host: **5/5 pass**.
- Full suite lần đầu sau endpoint: **220/221**, một failure F-02 (`Expected WriteFailed`, `Actual SessionLost`).
- Full suite cuối sau F-02: **221/221 pass, 35s**.
- `git diff --check`: sạch.

Lệnh full:

```text
dotnet test tests/Nega.Tests/Nega.Tests.csproj --no-restore --nologo -m:1 -p:UseSharedCompilation=false
```

## Files do review sở hữu

- `src/Nega.Server/TcpServer/TcpControlServer.cs` — attempt result semantics và write-failure callback wiring.
- `src/Nega.Server/TcpServer/ClientSession.cs` — finalize WriteFailed trước close.
- `tests/Nega.Tests/RetryEndpointTests.cs` — cached-final attempt regression.
- `tests/Nega.Tests/RetryHttpEndpointReviewTests.cs` — HTTP host/auth/input/outcome/wire integration loopback.
- Báo cáo này.

Không stage/commit; journal, memory và các docs/tracker dirty của agent khác được giữ nguyên.

## Giới hạn còn lại

Review không chứng minh mọi interleaving/race vô hạn, không thay thế review T6/T7/F2 riêng, không test shutdown thật/Windows/LAN. HTTP test đặt `NEGA_REQUIRE_PIN_ON_LOCALHOST=true` qua module initializer để phân biệt unauth với Host implicit; Host path vẫn được kiểm bằng admin PIN header. Endpoint hiện dùng `.Trim()` cho hai ID trước khi gọi caller; payload bổ sung bị bỏ qua chứ không được tin cậy.
