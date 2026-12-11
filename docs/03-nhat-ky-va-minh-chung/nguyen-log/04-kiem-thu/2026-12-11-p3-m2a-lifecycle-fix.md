# P3 M2a — TCP connection lifecycle ownership fix

Ngày: 11/12/2026
Trạng thái: **IMPLEMENTED_UNREVIEWED**

## Finding và nguyên nhân

Reviewer full suite ghi nhận 2 lỗi trong:

- `Eof_WhileBackgroundAckWaitingForWriteLock_CancelsOldSessionAndNewSessionStaysAlive`
- `Stop_WhileAckWaitingForWriteLock_CancelsBeforeSendDeadline`

`RunConnectionAsync` chỉ await sender/receiver loop. ACK callback nền của `RemoteControlExecutor` có thể vẫn giữ `TcpConnection`, đang chờ `WriteLock` hoặc chuẩn bị chạy `finally { Release() }`. `TcpConnection.Dispose` trước đó dispose cả `CancellationTokenSource` và `SemaphoreSlim`, làm callback cũ ném `ObjectDisposedException` sau EOF/Stop.

## Sửa tối thiểu

`src/QuanLyPhongMay.Agent/TcpClient/TcpClientAgent.cs`:

- `TcpConnection.Dispose()` vẫn đóng `Stream` sau khi session tasks đã join, nên socket/TLS stream không bị giữ.
- Không dispose sớm `Lifetime` và `WriteLock`. Đây là managed coordination objects không giữ OS handle; giữ chúng đến khi callback nền cuối cùng mất reference để callback có thể đọc token và `Release()` an toàn, sau đó object tự collectible cùng connection.
- Không hạ deadline, không nuốt `Release`, không tái sử dụng connection/stream cũ.

Đây là ownership boundary phù hợp với callback nền hiện tại: transport đóng ngay; coordination state sống đủ lâu cho mọi holder outstanding.

## Evidence local, chạy tuần tự

Hai regression ban đầu:

```text
Passed: 2/2, Failed: 0, Skipped: 0
```

Lifecycle suite:

```text
--filter FullyQualifiedName~TcpClientAgentLifecycleTests
Passed: 20/20, Failed: 0, Skipped: 0
```

Watchdog suite:

```text
--filter FullyQualifiedName~TcpClientAgentWatchdogTests
Passed: 21/21, Failed: 0, Skipped: 0
```

TLS loopback suite:

```text
--filter FullyQualifiedName~TcpTlsLoopbackIntegrationTests
Passed: 4/4, Failed: 0, Skipped: 0
```

Các lệnh đều build `Common/Agent/Server/Tests` `net8.0`; test dùng loopback/ephemeral fixture, không phải LAN/OS evidence. Full suite do reviewer chạy cuối sau handoff; chưa chạy full trong lượt này.

## Giới hạn

- Chưa thay startup security profile, HTTPS hoặc UDP discovery.
- Không chứng minh LAN30, Windows hooks, certificate store, benchmark hay production readiness.
- Không sửa server/options/CertificateLoader/test cert của reviewer.

Workspace vẫn có rename/delete và index changes unrelated. Chưa stage/commit/reset; reviewer cần commit chọn lọc `TcpClientAgent.cs` và report này sau khi index tách khỏi thay đổi agent khác.
