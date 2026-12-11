# S3 — HTTP cached retry giữ AckFailed sau disconnect

Ngày: 11/12/2026
Phạm vi: regression test độc lập, không sửa production.

## File mới

- `tests/QuanLyPhongMay.Tests/RetryAckFailedOfflineRegressionTests.cs`
- `docs/03-nhat-ky-va-minh-chung/nguyen-log/04-kiem-thu/2026-12-11-ackfailed-offline-regression.md`

Test dùng `TcpTestHarness`, TCP/HTTP bind loopback và clock giả cho TTL. Không dùng LAN thật, Windows/OS hooks, benchmark hoặc OS trust store.

## Regression được chứng minh

1. HTTP không đăng nhập nhận `401 Unauthorized`; tài khoản Viewer nhận `403 Forbidden`.
2. CoAdmin phát LOCK attempt `0`; sau expiry, endpoint retry reserve đúng attempt `1`.
3. Peer gửi ACK hợp lệ theo command/client/attempt nhưng `success=false`; descriptor giữ `AckFailed`, detail và attempt `1`.
4. Peer disconnect; gọi lại `/api/control/retry` bằng CoAdmin trả `200`, `CachedFinal`, `attempt:1`, `kind:AckFailed` và đúng detail.
5. Sau cached retry: `ledger.Count == 0`, descriptor không tăng attempt, `WriteOverride` sau disconnect không bị gọi (`0`). Điều này kiểm đường cached terminal không reserve/increment/write.

## Evidence local

```text
MSBUILDDISABLENODEREUSE=1 dotnet test tests/QuanLyPhongMay.Tests/QuanLyPhongMay.Tests.csproj --no-restore -m:1 --filter FullyQualifiedName~RetryAckFailedOfflineRegressionTests --logger "console;verbosity=minimal"
```

Kết quả: **1 passed, 0 failed, 0 skipped**, thời gian test 312 ms. Build trong cùng lệnh pass cho `QuanLyPhongMay.Common`, `QuanLyPhongMay.Agent`, `QuanLyPhongMay.Server` và `QuanLyPhongMay.Tests` (`net8.0`). Lần chạy sandbox thường bị VSTest chặn socket nội bộ; lần chạy được cấp quyền socket cục bộ đã pass.

## Giới hạn

- Đây là bằng chứng local loopback cho HTTP auth + cached terminal outcome; không phải bằng chứng LAN30, production readiness hay TLS/security readiness.
- Chưa chạy full suite theo yêu cầu để reviewer cuối chạy độc lập, không chạy đồng thời.
- Không thay đổi `TcpControlServer`/`ServerApiEndpoints`; nếu full suite phát hiện lỗi production khác, reviewer/root quyết định scope riêng.
- Workspace đang có rename/delete lớn và staged/index changes của agent khác; chưa stage/commit/reset. File test và report cần commit chọn lọc sau khi index sạch phần unrelated.
