# Review/fix CachedFinal offline retry — 11/12/2026

## Kết luận

Đã sửa finding trong report readiness `cd3cb11`: `RetryCommandAsync` trước đây kiểm tra session sống trước descriptor, nên `CachedFinal` không trả được sau khi Agent đã ACK rồi disconnect.

Commit code/test: `f01bbf1` (`fix(retry): serve cached final offline`). Không sửa UDP/TLS/config, không cập nhật tracker/snapshot, không chạy OS thật/benchmark/LAN.

## Semantics sau sửa

- API boundary vẫn kiểm auth/permission trước khi gọi caller: unauth `401`, Viewer `403`.
- Lookup descriptor theo đúng `(clientId, commandId)` trước khi cần live session.
- Terminal `Acknowledged`/`AckFailed` trả `CachedFinal`, attempt hiện tại và kết quả đã lưu dù client đã disconnect; không reserve, không tăng attempt, không ghi frame.
- `Expired`, `SessionLost`, `WriteFailed`, descriptor missing hoặc client offline không được hồi sinh thành cached final. Nếu cần gửi retry thì vẫn phải có current session; offline trả `SessionUnavailable`/HTTP `409`.
- Descriptor của client khác không thể bị dùng vì key lookup giữ đúng client ID + command ID.

## Regression/checks

- `RetryHttpEndpointReviewTests` mở rộng cùng fixture: completed ACK → disconnect → retry cached `200`, đúng `attempt=1` và `kind=Acknowledged`, ledger vẫn `0`; không có session để tạo frame mới.
- Cùng fixture tạo descriptor `Expired` rồi disconnect; retry trả `409 SessionUnavailable`, không `CachedFinal`, ledger vẫn `0`.
- Auth matrix unauth/Viewer vẫn được chạy trong test hiện hữu.
- Targeted: `dotnet test tests/Nega.Tests/Nega.Tests.csproj --no-restore --nologo -m:1 -p:UseSharedCompilation=false --filter FullyQualifiedName~RetryHttpEndpointReviewTests` → **1/1 pass**.
- Full: `dotnet test tests/Nega.Tests/Nega.Tests.csproj --no-restore --nologo -m:1 -p:UseSharedCompilation=false` → **223/223 pass**, 0 fail, 0 skip, 34 s. Count 223 bao gồm characterization `ReportReadinessRegressionTests.cs` đã có sẵn trong working tree từ review `cd3cb11`; file đó không thuộc commit `f01bbf1`.
- `git diff --check` và staged diff check: sạch.

## Giới hạn

Đây là cached-result behavior trong HTTP/TCP loopback fixture, không chứng minh TLS, LAN, Windows, OS hook, capture, shutdown thật, exactly-once qua crash/restart hay hiệu năng 30 máy. Bước tiếp theo hữu hạn là giữ semantics này khi triển khai P3 trust/TLS và bổ sung integration reconnect nếu nhóm cần; không tự mở rộng retry cho SHUTDOWN.
