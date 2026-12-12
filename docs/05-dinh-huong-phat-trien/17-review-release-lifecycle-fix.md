---
id: review-release-lifecycle-fix
title: Review Release — sửa regression lifecycle P6
---

# Review Release — sửa regression lifecycle P6

Ngày: **11/12/2026**
Baseline trước sửa: HEAD `50ada5d`, Release local trên macOS arm64/.NET 10 SDK, assets restore hiện có. Không chạy OS/LAN thật, không push/hosted CI.

## Before

Lệnh Release trước sửa:

```text
dotnet test tests/QuanLyPhongMay.Tests/QuanLyPhongMay.Tests.csproj --no-build --no-restore --configuration Release --nologo -m:1 -p:UseSharedCompilation=false
```

Kết quả từ report 15: **264/266 pass, 2 fail, exit 1, 32 s**:

- `TcpSessionLifecycleTests.ServerStop_DuringReplacementWait_CompletesWithoutHanging` — barrier `entered` timeout khi chạy cùng suite.
- `TcpClientAgentWatchdogTests.StaleAgentClock_NewSessionStillGetsItsOwnInboundGrace` — phiên mới bị abort/reconnect hoặc trạng thái quan sát bị lệch khi scheduler chịu tải.

Hai test đều pass khi chạy riêng, cho thấy timing/synchronization sensitivity; không tăng timeout production và không skip test.

## Root cause và thay đổi nhỏ

1. Hai lớp test loopback lifecycle chạy song song mặc định, cạnh tranh scheduler/socket trong các barrier thời gian nhạy. Thêm xUnit collection `NetworkLifecycle` cho `TcpSessionLifecycleTests` và `TcpClientAgentWatchdogTests`, chỉ tuần tự hóa hai lớp này.
2. Test stale-clock dùng grace 2.4–4 s và có thể bị full-suite scheduling làm trễ setup. Dùng test-only `WatchdogBeforeDecisionForTest` để chặn decision đầu tiên, hoàn tất handshake rồi mới release; dùng `ReconnectDelayForTest` để chặn reconnect backoff trong test và kiểm `ConnectionAttemptsForTest == 1`. Liveness test fixture dùng 5 s/10 s grace với pre-stale 8 s: code cũ dùng đồng hồ global vẫn quá hạn, code hiện tại dùng activation timestamp phiên mới.
3. Bỏ assertion `IsConnected` tức thời vì đó là trạng thái volatile trong lúc lifecycle cleanup; invariant ổn định là không có reconnect/attempt thứ hai. Không thay đổi production source.

Files thuộc scope sửa:

- `tests/QuanLyPhongMay.Tests/TcpSessionLifecycleTests.cs`
- `tests/QuanLyPhongMay.Tests/TcpClientAgentWatchdogTests.cs`
- `tests/QuanLyPhongMay.Tests/NetworkLifecycleCollection.cs`

## After

Build Release sau sửa:

```text
dotnet build QuanLyPhongMay.slnx --no-restore --configuration Release --nologo -m:1 -p:UseSharedCompilation=false
```

`Build succeeded`, **0 warning, 0 error, exit 0, 2.20 s**.

Targeted lifecycle pair:

```text
dotnet test tests/QuanLyPhongMay.Tests/QuanLyPhongMay.Tests.csproj --no-build --no-restore --configuration Release --nologo -m:1 -p:UseSharedCompilation=false --filter 'FullyQualifiedName~ServerStop_DuringReplacementWait_CompletesWithoutHanging|FullyQualifiedName~StaleAgentClock_NewSessionStillGetsItsOwnInboundGrace' --logger 'console;verbosity=minimal'
```

**2/2 pass, 0 fail, 0 skip, khoảng 10 s**.

Full Release sau sửa (một lượt cuối):

```text
dotnet test tests/QuanLyPhongMay.Tests/QuanLyPhongMay.Tests.csproj --no-build --no-restore --configuration Release --nologo -m:1 -p:UseSharedCompilation=false
```

**268/268 pass, 0 fail, 0 skip, exit 0, 43 s**.

## Giới hạn còn lại

- Tất cả kết quả là local loopback trên assets đã restore trước đó. `dotnet restore QuanLyPhongMay.slnx --nologo` ở lượt trước treo hơn 90 s trong sandbox và đã bị cancel; restore/CI hosted vẫn **chưa verified**.
- Full Release pass không chứng minh Windows OS hooks, UDP two-host, LAN 30 máy, throughput hoặc GitHub Actions.
- Không sửa source production và không kết luận các thay đổi source/test dirty ngoài ba file test nêu trên.

## Trạng thái P6

Release local hiện đạt sau test synchronization fix: **VERIFIED_LOCAL** cho build/test scope. P6 tổng thể vẫn `IMPLEMENTED_UNREVIEWED` cho tới khi restore sạch trên runner, hosted CI có run ID/log và docs/link audit hoàn tất.
