# Review tổng P2d2/T5 — 11/12/2026

## Kết luận

`VERIFIED_LOCAL` trong phạm vi loopback/local: baseline review là HEAD `035bdc3`, code/tests chốt tại commit `17a438e`. Không đánh dấu P2d2 hay toàn roadmap hoàn tất; không suy rộng sang production, LAN, Windows, OS thật, TLS hoặc benchmark.

## Finding đã sửa

Callback `onWriteFailure` và các đường cleanup trước đây chỉ match pending bằng `(session, commandId)`. Khi write attempt cũ còn in-flight, bị expiry dọn rồi retry attempt mới đăng ký lại cùng ID, cleanup cũ có thể finalize nhầm generation mới. Sửa bằng `PendingCommandLedger.Remove(..., expectedAttempt)`, parse command packet + attempt trong callback, và truyền attempt tương ứng từ `SendOneAsync`, retry failure, coordinator rollback. JPEG/PING và JSON không parse được không có command identity nên không đi qua finalize callback.

Regression: `RetryDescriptorTests.ExpiredWriteFailure_DoesNotFinalizeNewRetryAttempt` dựng interleaving expiry → retry attempt 1 → write attempt 0 fail bằng clock/barrier tất định. Kết quả generation mới không bị `WriteFailed` bởi cleanup cũ; session close sau đó được phân loại theo cleanup hiện hành.

## Checks thực chạy

- `dotnet test tests/Nega.Tests/Nega.Tests.csproj --no-restore --nologo -m:1 -p:UseSharedCompilation=false --filter FullyQualifiedName~RetryDescriptorTests` → **25/25 pass**, 0 fail, 0 skip.
- Full cùng command không filter → **222/222 pass**, 0 fail, 0 skip, 35 s.
- `git diff --check` → sạch.
- Test full build output: `Nega.Common`, `Nega.Agent`, `Nega.Server`, `Nega.Tests` build thành công; không có warning/error trong output.
- HTTP review kiểm unauth `401`, Viewer `403`, CoAdmin/Host PIN, input lỗi `400`, missing descriptor, coalesce/cached/Reserved và payload wire qua TCP Agent loopback. ModuleInitializer đặt `NEGA_REQUIRE_PIN_ON_LOCALHOST=true` process-global trước `NegaRuntimeConfig.Current`; fixture không sửa `.env`. Đây là side effect đã quan sát/kiểm soát trong test process, không phải bằng chứng production config.

## Provenance và giới hạn

- T6 independent210: `9f9b628`, loopback scope.
- T7 independent210: `d488aab`, loopback scope.
- F2 close/reservation parent: `d8ab568`; Stop/Clear report **2/2**, caller condition được kiểm lại ở `17a438e`.
- SUB-07 cũ ghi baseline dirty `221/221`; xác minh mới trên HEAD hiện tại là `222/222` sau regression.
- Đã chứng minh interleaving regression cụ thể và HTTP/TCP local path; chưa chứng minh mọi race, socket transaction/exactly-once, TLS/trust/fail-closed, Windows/OS thật, LAN, 1/10/30 máy hoặc hiệu năng.

## Bước P3 tiếp theo

Chốt threat model và trust boundary; thiết kế cấu hình chứng thư/pinning hoặc trust store; thêm test thiếu/sai trust, identity mismatch, fail-closed và replay ngoài loopback. Chỉ sau khi P3 có evidence mới chuẩn bị manifest Windows/LAN cho P4/P5. Không chạy OS thật, benchmark hoặc capture trong review này.
