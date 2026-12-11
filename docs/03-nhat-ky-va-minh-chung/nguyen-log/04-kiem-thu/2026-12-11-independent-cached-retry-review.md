# Independent review: cached retry offline — 2026-12-11

## Phạm vi và baseline

- Review độc lập fix `f01bbf1` (`fix(retry): serve cached final offline`); HEAD khi kiểm tra là `8730068`.
- Workspace đang có rename lớn `Nega` → `QuanLyPhongMay` ở solution, `src/`, `tests/`, cùng các sửa docs/website đã có từ agent khác. Kết quả dưới đây là trên tree dirty hiện tại, không phải checkout sạch riêng của `f01bbf1`.
- Không reset, stage, commit hoặc sửa các rename có sẵn; không sửa production, tracker/snapshot; không chạy OS thật, LAN, capture, shutdown hay benchmark.
- Project test hiện hành sau rename: `tests/QuanLyPhongMay.Tests/QuanLyPhongMay.Tests.csproj`. Một số tài liệu cũ vẫn còn lệnh/link `Nega.slnx`, `src/Nega.*`, `tests/Nega.Tests/*`; đây là rủi ro reproducibility của runbook sau rename, không phải lỗi runtime được kết luận trong lượt này.

## Kết luận ngắn

**VERIFIED_LOCAL** cho nhánh retry cached-final hiện tại với `Acknowledged`, và cho việc không hồi sinh `Expired`/descriptor thiếu khi client offline. Auth boundary cũng giữ đúng 401/403. Chưa có test HTTP riêng cho `AckFailed` sau disconnect; vì vậy không được ghi claim rằng case đó đã được chạy thực tế dù source dùng cùng nhánh xử lý terminal.

## Findings theo severity

### PASS / S0 — Acknowledged offline không gửi lại

`RetryCommandAsync` đọc descriptor trước khi yêu cầu session; terminal `Acknowledged` hoặc `AckFailed` trả `CachedFinal` với attempt cũ và `Sent=false` (`src/QuanLyPhongMay.Server/TcpServer/TcpControlServer.cs:314-345`). Nhánh này thoát trước reservation, tăng attempt và write frame.

Test HTTP loopback gửi LOCK, nhận ACK, đóng peer rồi retry: trả HTTP 200, `CachedFinal`, `attempt:1`, `kind:Acknowledged`, ledger vẫn `0` (`tests/QuanLyPhongMay.Tests/RetryHttpEndpointReviewTests.cs:149-164`). API chỉ trả `ok=true` cho `Sent` hoặc `CachedFinal` (`src/QuanLyPhongMay.Server/Bridge/ServerApiEndpoints.cs:311-326`).

### PASS / S0 — Expired offline không hồi sinh

Test tạo descriptor `Expired`, đóng peer rồi retry: trả HTTP 409 `SessionUnavailable`, không có `CachedFinal`, ledger `0` (`tests/QuanLyPhongMay.Tests/RetryHttpEndpointReviewTests.cs:166-191`). Không có attempt mới hoặc write tới session đã đóng.

### PASS / S0 — Descriptor thiếu/offline phân biệt đúng

Descriptor thiếu với target không còn session trả `SessionUnavailable` (HTTP 409); descriptor thiếu nhưng client còn live trả `MissingDescriptor` (HTTP 404). Cả hai đều không tạo reservation hay frame mới (`src/QuanLyPhongMay.Server/TcpServer/TcpControlServer.cs:317-325`).

### PASS / S0 — Auth endpoint

Unauthenticated retry trả 401; tài khoản Viewer trả 403; payload lỗi trả 400 (`tests/QuanLyPhongMay.Tests/RetryHttpEndpointReviewTests.cs:73-91`). Đây là test HTTP loopback, không phải kiểm thử quyền trên LAN thật.

### GAP / S3 — Chưa có HTTP regression cho AckFailed offline

Source bao phủ `PendingCommandResultKind.AckFailed` cùng nhánh với `Acknowledged` (`TcpControlServer.cs:336-339`), nhưng bộ test hiện tại chưa tạo ACK thất bại, disconnect, gọi `/api/control/retry`, rồi kiểm HTTP 200 + cached result + attempt/ledger không đổi. Không có bằng chứng test runtime cho nhánh này trong lượt review. Next action tối thiểu: thêm một test focused cho AckFailed offline và assert command/telemetry counter không tăng; không cần refactor production.

### INFO / S3 — Telemetry chưa được assert trực tiếp

Offline cached branch không đi qua dispatch path, nên theo source không tăng `CommandsSentCount`; test hiện assert `ledger.Count == 0` nhưng chưa snapshot counter. Đây là thiếu assertion, không phải finding runtime đã tái hiện.

### INFO / S2 — Rename làm stale runbook

`rg` vẫn thấy nhiều docs cũ trỏ `Nega.slnx`, `src/Nega.*`, `tests/Nega.Tests/*` (ví dụ `docs/03-nhat-ky-va-minh-chung/nguyen-log/07-ghi-chu-ky-thuat/ghi-chu-va-lenh-hay-dung.md` và các log trước rename). Full suite dưới dùng path `QuanLyPhongMay`, nên pass không chứng minh các lệnh/link cũ còn chạy. Cần một lượt cập nhật docs sau khi rename được chốt; không sửa trong review này để tránh đụng ownership.

## Commands và evidence

Targeted cached HTTP review:

```text
dotnet test tests/QuanLyPhongMay.Tests/QuanLyPhongMay.Tests.csproj --no-restore --nologo -m:1 -p:UseSharedCompilation=false --filter FullyQualifiedName~RetryHttpEndpointReviewTests
Passed: 1/1, Failed: 0, Skipped: 0
```

Full suite (lượt duy nhất của reviewer này, chạy ngoài sandbox để loopback socket hoạt động):

```text
dotnet test tests/QuanLyPhongMay.Tests/QuanLyPhongMay.Tests.csproj --no-restore --nologo -m:1 -p:UseSharedCompilation=false
Passed: 223/223, Failed: 0, Skipped: 0, khoảng 34 s
```

Full suite compile/runtime đã đi qua các project renamed hiện tại. Kết quả vẫn chịu ảnh hưởng của dirty rename và các thay đổi chưa commit trong workspace; không nên gọi đây là kết quả của clean `f01bbf1`.

## Limitations và next action trước báo cáo

- Không có OS thật/Windows capture, lock, alert, shutdown; không có LAN/UDP discovery; không benchmark. Các claim đó cần ghi là chưa chứng minh.
- Không có HTTP AckFailed-offline regression; nếu báo cáo cần claim chắc chắn cho cả hai terminal kinds, bổ sung test focused rồi chạy targeted/full lại.
- Khi dùng runbook sau rename, thay path `Nega` bằng `QuanLyPhongMay` sau khi agent sở hữu rename chốt tree; không trộn các file untracked `graphify-out/` hay journal/memory vào commit review.
- Reviewer không tạo commit, không stage và không thay đổi production/tracker/snapshot trong lượt này.
