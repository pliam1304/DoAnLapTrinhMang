---
id: p6-release-ci-review
title: P6 — Review Release build và CI workflow
---

# P6 — Review Release build và CI workflow

Ngày: **11/12/2026**
Baseline: HEAD `50ada5d`, macOS arm64, .NET SDK `10.0.401`, các project target `net8.0`. Không push, không chạy GitHub-hosted workflow và không thực hiện OS action.

## Kiểm tra tĩnh

- `QuanLyPhongMay.slnx` tham chiếu đúng ba project `src/QuanLyPhongMay.*` và test `tests/QuanLyPhongMay.Tests`.
- `.github/workflows/ci.yml` chạy `actions/checkout@v4`, `actions/setup-dotnet@v4` với `10.0.x`, restore solution, Release build solution và Release test test project; permission chỉ `contents: read`.
- Các `.csproj` đều target `net8.0`; test project tham chiếu đủ Common/Server/Agent. Solution `.slnx` cần SDK hiện đại hơn .NET 8 SDK; máy review có SDK 10.0.401.

Kiểm tra tĩnh không chứng minh YAML đã chạy trên GitHub, không chứng minh dependency restore trên runner và không chứng minh Release test xanh.

## Lệnh và kết quả thực tế

### Restore theo workflow

```text
dotnet restore QuanLyPhongMay.slnx --nologo
```

Kết quả: **không hoàn tất trong hơn 90 giây, không có output; đã gửi cancel** trong sandbox. Đây là blocker môi trường/network của restore, không được ghi là restore pass.

### Release build dùng assets hiện có

```text
dotnet build QuanLyPhongMay.slnx --no-restore --configuration Release --nologo -m:1 -p:UseSharedCompilation=false
```

Kết quả: **exit 0**, `Build succeeded`, `0 Warning(s)`, `0 Error(s)`, elapsed **7.36 s**. Build tạo được Common/Agent/Server/Tests Release DLL. Vì restore chưa hoàn tất ở lượt này, kết quả này dùng assets NuGet hiện có và không thay thế CI restore evidence.

### Release test dùng assets/build vừa có

```text
dotnet test tests/QuanLyPhongMay.Tests/QuanLyPhongMay.Tests.csproj --no-build --no-restore --configuration Release --nologo -m:1 -p:UseSharedCompilation=false
```

Lần chạy trong sandbox bị `System.Net.Sockets.SocketException (13): Permission denied` khi vstest bind communication socket. Chạy lại với quyền local socket để chẩn đoán đúng, kết quả:

```text
Failed: 2, Passed: 264, Skipped: 0, Total: 266, Duration: 32 s
exit 1
```

Hai lỗi cụ thể:

1. `TcpSessionLifecycleTests.ServerStop_DuringReplacementWait_CompletesWithoutHanging` — `TimeoutException` tại test line 975/980/988.
2. `TcpClientAgentWatchdogTests.StaleAgentClock_NewSessionStillGetsItsOwnInboundGrace` — `InvalidOperationException`: phiên mới bị abort trước grace của chính nó (test line 942, 163/168).

Đây là regression/test failure trên Release local hiện tại. Không sửa source trong lượt audit vì nguyên nhân chưa được phân tích đủ và user yêu cầu không mở rộng scope.

## Cập nhật sau report 17

Lifecycle test-only fix đã được review riêng: collection serialization + watchdog/reconnect seams giữ được coverage replacement-wait và stale-clock/session-age. Sau P4-A adapter review, full Release local đạt **270/270 pass, 0 fail, 0 skip, exit 0, 42 s**. Chi tiết ở [report 17](17-review-release-lifecycle-fix.md) và [report 21](21-review-p4a-release-final.md).

Đây là evidence mới trên workspace hiện tại; các thay đổi production/security của luồng khác không được quy là “test-only”. Restore sạch và hosted CI vẫn chưa chạy thành công.

## Kết luận P6

- Release **build đạt** trên assets hiện có.
- Release **test baseline cũ chưa đạt**: 264/266, exit 1. Sau report 21, local Release đạt **270/270**.
- Restore command chưa hoàn tất trong sandbox.
- Hosted CI **chưa chạy/chưa có run ID**, nên workflow chỉ ở trạng thái reviewed statically.
- P6 giữ nhãn `IMPLEMENTED_UNREVIEWED`; local test scope có evidence 268/268 nhưng không claim CI xanh hoặc bàn giao Release hoàn tất.

## Việc tiếp theo

1. Điều tra riêng hai test fail trên HEAD hiện tại, chạy targeted từng test rồi full Release sau khi sửa; không che bằng retry nhiều lần.
2. Chạy `dotnet restore` trên môi trường có NuGet/network hợp lệ rồi lặp build/test đúng thứ tự workflow.
3. Khi có quyền repo, mở một push/PR để lấy GitHub Actions run ID; nếu không có quyền, ghi manual action thay vì tự suy đoán.
4. Cập nhật tracker/report13 chỉ khi có lệnh và kết quả mới; không đổi P6 thành VERIFIED từ build 0 warning.
