using Nega.Common.Models;
using Nega.Common.Protocol;
using Nega.Server.State;
using Nega.Server.TcpServer;
using static Nega.Tests.TcpTestHarness;

namespace Nega.Tests;

/// <summary>
/// P2b1: sổ lệnh đang chờ ACK phía Server. ACK chỉ được chấp nhận khi khớp ID lệnh đã phát,
/// đúng loại, đúng ClientId và đúng phiên TCP đã nhận lệnh — và phải khớp **trước** mọi
/// cập nhật registry/telemetry.
///
/// Nguyên tắc của bộ test này: mọi ID lệnh đều đọc từ payload trên wire, không bịa; các phép
/// thử "không đổi trạng thái" đều có barrier pong để chắc chắn ACK đã được xử lý xong.
/// </summary>
public sealed class PendingAckLedgerTests
{
    [Fact]
    public async Task CancelShutdown_RejectsShutdownAckForSameCommandId()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        var (server, port) = await StartServerAsync(registry, telemetry);
        try
        {
            await using Peer peer = await Peer.ConnectAsync(port);
            await peer.SendHandshakeAsync("cancel-review");
            await WaitUntilAsync(() => registry.GetById("cancel-review")?.IsTcpConnected == true, "handshake");
            Assert.Equal(1, await server.SendShutdownCommandAsync("cancel-review", "cancel", 0, true, "review"));
            string id = await peer.ReadCommandIdAsync(PacketType.CmdShutdown, WaitTimeout);
            await peer.SendAckAsync(id, "SHUTDOWN", "cancel-review", detail: "wrong-action");
            await BarrierAsync(peer, registry, "cancel-review");
            Assert.False(registry.GetById("cancel-review")!.IsShutdownPending);
            Assert.Equal(1, server.LedgerForTest.Count);
            await peer.SendAckAsync(id, "CANCEL_SHUTDOWN", "cancel-review", detail: "cancelled");
            await BarrierAsync(peer, registry, "cancel-review");
            Assert.Equal(0, server.LedgerForTest.Count);
        }
        finally { await StopServerAsync(server); }
    }

    [Fact]
    public async Task Shutdown_RejectsCancelAckForSameCommandId()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        var (server, port) = await StartServerAsync(registry, telemetry);
        try
        {
            await using Peer peer = await Peer.ConnectAsync(port);
            await peer.SendHandshakeAsync("shutdown-review");
            await WaitUntilAsync(() => registry.GetById("shutdown-review")?.IsTcpConnected == true, "handshake");
            Assert.Equal(1, await server.SendShutdownCommandAsync("shutdown-review", "shutdown", 5, true, "review"));
            string id = await peer.ReadCommandIdAsync(PacketType.CmdShutdown, WaitTimeout);

            // Cùng ID nhưng ACK của nhánh huỷ không thuộc lệnh shutdown: không được bật cờ chờ tắt máy.
            await peer.SendAckAsync(id, "CANCEL_SHUTDOWN", "shutdown-review", detail: "wrong-action");
            await BarrierAsync(peer, registry, "shutdown-review");
            Assert.False(registry.GetById("shutdown-review")!.IsShutdownPending);
            Assert.NotEqual("wrong-action", registry.GetById("shutdown-review")!.LastAckDetail);
            Assert.Contains(telemetry.GetRecentLogs(60), log => log.Message.Contains("loại ACK không thuộc lệnh"));
            Assert.Equal(1, server.LedgerForTest.Count);

            // ACK khởi đầu và ACK hoàn tất vẫn phải qua.
            await peer.SendAckAsync(id, "SHUTDOWN", "shutdown-review", detail: "countdown");
            await WaitUntilAsync(
                () => registry.GetById("shutdown-review")!.IsShutdownPending,
                "ACK SHUTDOWN không được áp dụng");
            await peer.SendAckAsync(id, "SHUTDOWN_COMPLETED", "shutdown-review", detail: "done");
            await WaitUntilAsync(
                () => !registry.GetById("shutdown-review")!.IsShutdownPending,
                "ACK SHUTDOWN_COMPLETED bị từ chối");
            await WaitUntilAsync(
                () => server.LedgerForTest.Count == 0,
                "entry chưa được gỡ sau ACK hoàn tất");
        }
        finally { await StopServerAsync(server); }
    }

    [Fact]
    public async Task Shutdown_TtlCoversCountdownAndCompletionAck()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        var clock = new ManualClock(new DateTimeOffset(2026, 12, 7, 0, 0, 0, TimeSpan.Zero));
        var (server, port) = await StartServerAsync(registry, telemetry, ledgerClock: () => clock.Now);
        try
        {
            await using Peer peer = await Peer.ConnectAsync(port);
            await peer.SendHandshakeAsync("ttl-countdown");
            await WaitUntilAsync(() => registry.GetById("ttl-countdown")?.IsTcpConnected == true, "handshake");
            Assert.Equal(1, await server.SendShutdownCommandAsync("ttl-countdown", "shutdown", 300, true, "ttl"));
            string id = await peer.ReadCommandIdAsync(PacketType.CmdShutdown, WaitTimeout);

            // 200 s > DefaultTtl 30 s nhưng vẫn trong countdown 300 s: ACK khởi đầu phải còn hiệu lực.
            clock.Advance(TimeSpan.FromSeconds(200));
            await peer.SendAckAsync(id, "SHUTDOWN", "ttl-countdown", detail: "countdown");
            await WaitUntilAsync(
                () => registry.GetById("ttl-countdown")!.IsShutdownPending,
                "ACK khởi đầu bị loại vì hạn chỉ 30 s");

            // Chạm mốc 300 s: countdown xong, vẫn còn cửa sổ chờ ACK hoàn tất.
            clock.Advance(TimeSpan.FromSeconds(100));
            await peer.SendAckAsync(id, "SHUTDOWN_COMPLETED", "ttl-countdown", detail: "done");
            await WaitUntilAsync(
                () => !registry.GetById("ttl-countdown")!.IsShutdownPending,
                "ACK hoàn tất sau countdown bị loại");
            await WaitUntilAsync(
                () => server.LedgerForTest.Count == 0,
                "entry chưa được gỡ sau ACK hoàn tất");
        }
        finally { await StopServerAsync(server); }
    }

    [Fact]
    public async Task Shutdown_AfterCountdownAckWindow_IsRejected()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        var clock = new ManualClock(new DateTimeOffset(2026, 12, 7, 0, 0, 0, TimeSpan.Zero));
        var (server, port) = await StartServerAsync(registry, telemetry, ledgerClock: () => clock.Now);
        try
        {
            await using Peer peer = await Peer.ConnectAsync(port);
            await peer.SendHandshakeAsync("ttl-expire");
            await WaitUntilAsync(() => registry.GetById("ttl-expire")?.IsTcpConnected == true, "handshake");
            Assert.Equal(1, await server.SendShutdownCommandAsync("ttl-expire", "shutdown", 5, true, "ttl"));
            string id = await peer.ReadCommandIdAsync(PacketType.CmdShutdown, WaitTimeout);
            Assert.Equal(1, server.LedgerForTest.Count);

            // 5 s countdown + 30 s cửa sổ ACK + 1 s: quá hạn hữu hạn, không chờ 300 s thật.
            clock.Advance(TimeSpan.FromSeconds(36));
            await peer.SendAckAsync(id, "SHUTDOWN_COMPLETED", "ttl-expire", detail: "too-late");
            await BarrierAsync(peer, registry, "ttl-expire");

            Assert.False(registry.GetById("ttl-expire")!.IsShutdownPending);
            Assert.NotEqual("too-late", registry.GetById("ttl-expire")!.LastAckDetail);
            Assert.Contains(telemetry.GetRecentLogs(60), log => log.Message.Contains("không có lệnh nào đang chờ"));
            Assert.Equal(0, server.LedgerForTest.Count);
        }
        finally { await StopServerAsync(server); }
    }

    [Fact]
    public async Task Ledger_DuplicateKeyKeepsOwnerAndOldCleanupDoesNotRemoveNewEntry()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        (TcpControlServer server, int port) = await StartServerAsync(registry, telemetry);
        try
        {
            ClientSession first;
            await using (Peer oldPeer = await Peer.ConnectAsync(port))
            {
                await oldPeer.SendHandshakeAsync("own-01");
                await WaitUntilAsync(
                    () => registry.GetById("own-01")?.IsTcpConnected == true,
                    "phiên cũ chưa đăng ký");
                first = server.SessionForTest("own-01")!;
                Assert.NotNull(first);
            }

            await WaitUntilAsync(
                () => registry.GetById("own-01")?.IsTcpConnected == false,
                "phiên cũ chưa đóng");

            await using Peer peer = await Peer.ConnectAsync(port);
            await peer.SendHandshakeAsync("own-01");
            await WaitUntilAsync(
                () => registry.GetById("own-01")?.IsTcpConnected == true,
                "phiên mới chưa đăng ký");
            ClientSession second = server.SessionForTest("own-01")!;

            string commandId = "dup-own-key";
            var spec = new PendingCommandSpec(commandId, new[] { "LOCK" }, TimeSpan.FromMinutes(1));
            Assert.True(server.LedgerForTest.TryRegister(second, spec));

            // Trùng key từ phiên cũ: bị từ chối, không ghi đè entry/ownership của phiên mới.
            Assert.False(server.LedgerForTest.TryRegister(first, spec));
            Assert.False(server.LedgerForTest.TryRegister(second, spec));

            // Dọn dẹp phiên cũ (theo instance hoặc theo ID) không được xoá entry của phiên mới.
            server.LedgerForTest.RemoveForSession(first);
            server.LedgerForTest.Remove(first, commandId);
            Assert.Equal(1, server.LedgerForTest.Count);

            var ack = new AckResponsePayload
            {
                CommandId = commandId,
                ClientId = "own-01",
                CommandType = "LOCK",
                Success = true,
                Detail = "new-owner"
            };
            Assert.Equal(PendingAckOutcome.WrongSession, server.LedgerForTest.TryAccept(first, ack));
            Assert.Equal(PendingAckOutcome.Accepted, server.LedgerForTest.TryAccept(second, ack));
            Assert.Equal(0, server.LedgerForTest.Count);
        }
        finally { await StopServerAsync(server); }
    }

    [Fact]
    public async Task Ack_WithoutPendingCommand_IsRejected()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        (TcpControlServer server, int port) = await StartServerAsync(registry, telemetry);
        try
        {
            await using Peer peer = await Peer.ConnectAsync(port);
            await peer.SendHandshakeAsync("ghost-01");
            await WaitUntilAsync(
                () => registry.GetById("ghost-01")?.IsTcpConnected == true,
                "phiên chưa đăng ký");

            // ID bịa hoàn toàn: không có lệnh nào được phát trước đó.
            await peer.SendAckAsync("khong-he-gui", "LOCK", "ghost-01", detail: "forged");
            await BarrierAsync(peer, registry, "ghost-01");

            Assert.False(registry.GetById("ghost-01")!.IsLocked);
            Assert.DoesNotContain(telemetry.GetRecentLogs(60), log => log.Message.Contains("forged"));
            Assert.Contains(telemetry.GetRecentLogs(60), log => log.Message.Contains("không có lệnh nào đang chờ"));
        }
        finally
        {
            await StopServerAsync(server);
        }
    }

    [Fact]
    public async Task Ack_WithWrongType_IsRejectedAndKeepsPending()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        (TcpControlServer server, int port) = await StartServerAsync(registry, telemetry);
        try
        {
            await using Peer peer = await Peer.ConnectAsync(port);
            await peer.SendHandshakeAsync("type-01");
            await WaitUntilAsync(
                () => registry.GetById("type-01")?.IsTcpConnected == true,
                "phiên chưa đăng ký");

            Assert.Equal(1, await server.SendLockInputCommandAsync("type-01", true));
            string commandId = await peer.ReadCommandIdAsync(PacketType.CmdLockInput, WaitTimeout);

            // Lệnh gửi đi là LOCK nhưng ACK khai UNLOCK: sai loại, không được đổi trạng thái.
            await peer.SendAckAsync(commandId, "UNLOCK", "type-01", detail: "wrong-type");
            await BarrierAsync(peer, registry, "type-01");

            Assert.False(registry.GetById("type-01")!.IsLocked);
            Assert.Contains(telemetry.GetRecentLogs(60), log => log.Message.Contains("loại ACK không thuộc lệnh"));

            // ACK sai loại không được tiêu thụ pending: ACK đúng loại sau đó vẫn phải qua.
            await peer.SendAckAsync(commandId, "LOCK", "type-01", detail: "right-type");
            await WaitUntilAsync(
                () => registry.GetById("type-01")!.IsLocked,
                "ACK đúng loại bị từ chối sau một ACK sai loại");
            Assert.Equal(0, server.LedgerForTest.Count);
        }
        finally
        {
            await StopServerAsync(server);
        }
    }

    [Fact]
    public async Task Ack_Duplicate_AppliesOnce()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        (TcpControlServer server, int port) = await StartServerAsync(registry, telemetry);
        try
        {
            await using Peer peer = await Peer.ConnectAsync(port);
            await peer.SendHandshakeAsync("dup-ack-01");
            await WaitUntilAsync(
                () => registry.GetById("dup-ack-01")?.IsTcpConnected == true,
                "phiên chưa đăng ký");

            Assert.Equal(1, await server.SendLockInputCommandAsync("dup-ack-01", true));
            string commandId = await peer.ReadCommandIdAsync(PacketType.CmdLockInput, WaitTimeout);

            await peer.SendAckAsync(commandId, "LOCK", "dup-ack-01", detail: "first");
            await WaitUntilAsync(
                () => registry.GetById("dup-ack-01")!.IsLocked,
                "ACK đầu không được áp dụng");

            // ACK lặp cùng ID/loại: bị từ chối, chi tiết cũ giữ nguyên.
            await peer.SendAckAsync(commandId, "LOCK", "dup-ack-01", detail: "second");
            await BarrierAsync(peer, registry, "dup-ack-01");

            Assert.Equal("first", registry.GetById("dup-ack-01")!.LastAckDetail);
            Assert.Contains(telemetry.GetRecentLogs(60), log => log.Message.StartsWith("Từ chối ACK", StringComparison.Ordinal));
        }
        finally
        {
            await StopServerAsync(server);
        }
    }

    /// <summary>
    /// Lệnh tắt máy có hai ACK cho cùng ID (SHUTDOWN rồi SHUTDOWN_COMPLETED). Đây là chỗ duy nhất
    /// entry sống qua lần ACK đầu, nên cũng là chỗ kiểm được nhánh "ACK lặp" đúng nghĩa.
    /// </summary>
    [Fact]
    public async Task Ack_DuplicateShutdown_IsRejectedAndCompletionStillApplies()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        (TcpControlServer server, int port) = await StartServerAsync(registry, telemetry);
        try
        {
            await using Peer peer = await Peer.ConnectAsync(port);
            await peer.SendHandshakeAsync("sd-01");
            await WaitUntilAsync(
                () => registry.GetById("sd-01")?.IsTcpConnected == true,
                "phiên chưa đăng ký");

            Assert.Equal(
                1,
                await server.SendShutdownCommandAsync("sd-01", "shutdown", 5, dryRun: true, reason: "test"));
            string commandId = await peer.ReadCommandIdAsync(PacketType.CmdShutdown, WaitTimeout);

            await peer.SendAckAsync(commandId, "SHUTDOWN", "sd-01", detail: "countdown");
            await WaitUntilAsync(
                () => registry.GetById("sd-01")!.IsShutdownPending,
                "ACK SHUTDOWN không được áp dụng");

            // Lặp SHUTDOWN: bị từ chối, entry vẫn còn để chờ ACK hoàn tất.
            await peer.SendAckAsync(commandId, "SHUTDOWN", "sd-01", detail: "countdown-again");
            await BarrierAsync(peer, registry, "sd-01");
            Assert.Equal("countdown", registry.GetById("sd-01")!.LastAckDetail);
            Assert.Contains(telemetry.GetRecentLogs(60), log => log.Message.Contains("ACK lặp cho cùng lệnh"));
            Assert.Equal(1, server.LedgerForTest.Count);

            // ACK hoàn tất vẫn qua được và gỡ entry. Đây là ACK cuối của bộ loại đã chờ
            // (SHUTDOWN đã tiêu thụ trước đó), nên sổ chỉ về 0 sau bước này.
            await peer.SendAckAsync(commandId, "SHUTDOWN_COMPLETED", "sd-01", detail: "done");
            await WaitUntilAsync(
                () => !registry.GetById("sd-01")!.IsShutdownPending,
                "ACK SHUTDOWN_COMPLETED bị từ chối");
            await WaitUntilAsync(
                () => server.LedgerForTest.Count == 0,
                "entry chưa được gỡ sau khi đủ bộ ACK");
        }
        finally
        {
            await StopServerAsync(server);
        }
    }

    [Fact]
    public async Task Ack_ForDifferentTarget_IsRejected()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        (TcpControlServer server, int port) = await StartServerAsync(registry, telemetry);
        try
        {
            await using Peer a = await Peer.ConnectAsync(port);
            await a.SendHandshakeAsync("target-a");
            await WaitUntilAsync(
                () => registry.GetById("target-a")?.IsTcpConnected == true,
                "phiên A chưa đăng ký");

            await using Peer b = await Peer.ConnectAsync(port);
            await b.SendHandshakeAsync("target-b");
            await WaitUntilAsync(
                () => registry.GetById("target-b")?.IsTcpConnected == true,
                "phiên B chưa đăng ký");

            // Lệnh chỉ gửi cho A. B biết ID nhưng không nằm trong target.
            Assert.Equal(1, await server.SendLockInputCommandAsync("target-a", true));
            string commandId = await a.ReadCommandIdAsync(PacketType.CmdLockInput, WaitTimeout);

            await b.SendAckAsync(commandId, "LOCK", "target-b", detail: "wrong-target");
            await BarrierAsync(b, registry, "target-b");

            Assert.False(registry.GetById("target-b")!.IsLocked);
            Assert.Contains(telemetry.GetRecentLogs(60), log => log.Message.Contains("không có lệnh nào đang chờ"));
        }
        finally
        {
            await StopServerAsync(server);
        }
    }

    [Fact]
    public async Task Ack_FromReplacementSession_IsRejected()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        (TcpControlServer server, int port) = await StartServerAsync(registry, telemetry);
        try
        {
            string commandId;
            await using (Peer first = await Peer.ConnectAsync(port))
            {
                await first.SendHandshakeAsync("repl-01");
                await WaitUntilAsync(
                    () => registry.GetById("repl-01")?.IsTcpConnected == true,
                    "phiên đầu chưa đăng ký");

                Assert.Equal(1, await server.SendLockInputCommandAsync("repl-01", true));
                commandId = await first.ReadCommandIdAsync(PacketType.CmdLockInput, WaitTimeout);
            }

            await WaitUntilAsync(
                () => registry.GetById("repl-01")?.IsTcpConnected == false,
                "phiên đầu chưa đóng");

            // Phiên thay thế cùng ClientId không được thừa hưởng lệnh của phiên cũ.
            await using (Peer second = await Peer.ConnectAsync(port))
            {
                await second.SendHandshakeAsync("repl-01");
                await WaitUntilAsync(
                    () => registry.GetById("repl-01")?.IsTcpConnected == true,
                    "phiên sau chưa đăng ký");

                await second.SendAckAsync(commandId, "LOCK", "repl-01", detail: "stale-session");
                await BarrierAsync(second, registry, "repl-01");

                Assert.False(registry.GetById("repl-01")!.IsLocked);
                Assert.DoesNotContain(telemetry.GetRecentLogs(60), log => log.Message.Contains("stale-session"));
            }
        }
        finally
        {
            await StopServerAsync(server);
        }
    }

    [Fact]
    public async Task Ack_SuccessFalse_DoesNotReportSuccess()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        (TcpControlServer server, int port) = await StartServerAsync(registry, telemetry);
        try
        {
            await using Peer peer = await Peer.ConnectAsync(port);
            await peer.SendHandshakeAsync("fail-01");
            await WaitUntilAsync(
                () => registry.GetById("fail-01")?.IsTcpConnected == true,
                "phiên chưa đăng ký");

            Assert.Equal(1, await server.SendLockInputCommandAsync("fail-01", true));
            string commandId = await peer.ReadCommandIdAsync(PacketType.CmdLockInput, WaitTimeout);

            // ACK hợp lệ về danh tính nhưng Agent báo thực thi thất bại: không được bật IsLocked.
            await peer.SendAckAsync(commandId, "LOCK", "fail-01", success: false, detail: "không khóa được");
            await BarrierAsync(peer, registry, "fail-01");

            WorkstationState state = registry.GetById("fail-01")!;
            Assert.False(state.IsLocked);
            Assert.Equal("không khóa được", state.LastAckDetail);
            Assert.Contains(telemetry.GetRecentLogs(60), log => log.Category == "ACK-FAIL");
        }
        finally
        {
            await StopServerAsync(server);
        }
    }

    [Fact]
    public async Task Ack_ArrivingDuringWrite_IsAcceptedOnce()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        (TcpControlServer server, int port) = await StartServerAsync(registry, telemetry);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            await using Peer peer = await Peer.ConnectAsync(port);
            await peer.SendHandshakeAsync("fast-01");
            await WaitUntilAsync(
                () => registry.GetById("fast-01")?.IsTcpConnected == true,
                "phiên chưa đăng ký");

            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            string? commandId = null;
            server.SessionForTest("fast-01")!.WriteOverride = (envelope, _) =>
            {
                // Giữ write lại để ACK về trước khi await gửi trả về (đúng kịch bản ACK nhanh).
                commandId = envelope.DeserializeJson<LockInputPayload>()?.CommandId;
                entered.TrySetResult();
                return release.Task;
            };

            Task<int> dispatch = server.SendLockInputCommandAsync("fast-01", true);
            await entered.Task.WaitAsync(WaitTimeout);
            Assert.False(string.IsNullOrEmpty(commandId));

            await peer.SendAckAsync(commandId!, "LOCK", "fast-01", detail: "fast");
            await WaitUntilAsync(
                () => registry.GetById("fast-01")!.IsLocked,
                "ACK đến trong lúc ghi không được áp dụng");

            // Lúc này write vẫn đang bị giữ: ACK đã được xử lý và entry đã bị tiêu thụ.
            Assert.Equal(0, server.LedgerForTest.Count);

            release.TrySetResult();
            Assert.Equal(1, await WithTimeoutAsync(dispatch, "đợt gửi không kết thúc sau khi ACK nhanh"));
            Assert.True(registry.GetById("fast-01")!.IsLocked);
        }
        finally
        {
            release.TrySetResult();
            await StopServerAsync(server);
        }
    }

    [Fact]
    public async Task WriteFailure_RemovesPendingAndClosesSession()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        (TcpControlServer server, int port) = await StartServerAsync(registry, telemetry);
        try
        {
            await using Peer peer = await Peer.ConnectAsync(port);
            await peer.SendHandshakeAsync("wf-01");
            await WaitUntilAsync(
                () => registry.GetById("wf-01")?.IsTcpConnected == true,
                "phiên chưa đăng ký");

            server.SessionForTest("wf-01")!.WriteOverride = (_, _) => throw new IOException("ghi lỗi");

            Assert.Equal(
                0,
                await WithTimeoutAsync(
                    server.SendLockInputCommandAsync("wf-01", true),
                    "đợt gửi không kết thúc sau lỗi ghi"));

            // Ghi lỗi thì pending bị thu hồi ngay, không chờ hết hạn; phiên cũng đóng nên
            // không còn ACK nào có thể tới (đây là lý do không thể kiểm "ACK sau lỗi ghi bị từ chối"
            // bằng một ACK thật — phải kiểm bằng trạng thái sổ).
            Assert.Equal(0, server.LedgerForTest.Count);
            Assert.True(
                await peer.WaitForCloseAsync(TimeSpan.FromSeconds(1)),
                "phiên không đóng sau lỗi ghi");
        }
        finally
        {
            await StopServerAsync(server);
        }
    }

    [Fact]
    public async Task CallerCancelWhileWaitingWriteLock_RemovesPendingAndKeepsSession()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        (TcpControlServer server, int port) = await StartServerAsync(
            registry, telemetry, sendTimeoutMs: 30_000);
        using var caller = new CancellationTokenSource();
        var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            await using Peer peer = await Peer.ConnectAsync(port);
            await peer.SendHandshakeAsync("cx-01");
            await WaitUntilAsync(
                () => registry.GetById("cx-01")?.IsTcpConnected == true,
                "phiên chưa đăng ký");

            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            server.SessionForTest("cx-01")!.WriteOverride = (_, _) =>
            {
                entered.TrySetResult();
                return hold.Task; // giữ write lock, bỏ qua token
            };

            // Lệnh thứ nhất giữ write lock và có pending riêng.
            Task<int> holder = server.SendLockInputCommandAsync("cx-01", true);
            await entered.Task.WaitAsync(WaitTimeout);

            // Lệnh thứ hai đăng ký pending rồi kẹt ở write lock; alert trả về AlertId nên test
            // biết được ID của lệnh **không bao giờ được ghi** — đúng thứ cần kiểm.
            Task<(string AlertId, int SentCount)> cancelled = server.SendEmergencyAlertCommandAsync(
                "cx-01", "Test", "Test", ct: caller.Token);
            await WaitUntilAsync(
                () => server.LedgerForTest.Count == 2,
                "lệnh thứ hai chưa đăng ký pending");

            caller.Cancel();

            (string alertId, int sentCount) = await WithTimeoutAsync(
                cancelled,
                "lệnh chờ write lock không kết thúc sau khi caller huỷ");
            Assert.Equal(0, sentCount);
            Assert.Equal(1, server.LedgerForTest.Count); // chỉ còn pending của lệnh đang ghi

            hold.TrySetResult();
            Assert.Equal(1, await WithTimeoutAsync(holder, "lệnh đang ghi không kết thúc sau release"));

            // Huỷ trước khi ghi thì phiên vẫn mở, nhưng pending đã bị thu hồi nên ACK không còn hiệu lực.
            Assert.True(registry.GetById("cx-01")!.IsTcpConnected);
            await peer.SendAckAsync(alertId, "ALERT_READ", "cx-01", detail: "never-written");
            await BarrierAsync(peer, registry, "cx-01");

            Assert.DoesNotContain(telemetry.GetRecentLogs(60), log => log.Message.Contains("never-written"));
            object summary = Assert.Single(telemetry.GetAlertSummaries());
            Assert.Equal(0, (int)summary.GetType().GetProperty("AckCount")!.GetValue(summary)!);
        }
        finally
        {
            hold.TrySetResult();
            caller.Cancel();
            await StopServerAsync(server);
        }
    }

    [Fact]
    public async Task Ack_AfterExpiry_IsRejectedAndEntryIsPurged()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        // Hạn 150 ms để phép thử là "hết hiệu lực", không phải chờ 30 s của giá trị triển khai.
        (TcpControlServer server, int port) = await StartServerAsync(
            registry, telemetry, pendingTtl: TimeSpan.FromMilliseconds(150));
        try
        {
            await using Peer peer = await Peer.ConnectAsync(port);
            await peer.SendHandshakeAsync("ttl-01");
            await WaitUntilAsync(
                () => registry.GetById("ttl-01")?.IsTcpConnected == true,
                "phiên chưa đăng ký");

            Assert.Equal(1, await server.SendLockInputCommandAsync("ttl-01", true));
            string commandId = await peer.ReadCommandIdAsync(PacketType.CmdLockInput, WaitTimeout);
            Assert.Equal(1, server.LedgerForTest.Count);

            await Task.Delay(300);

            // ACK đúng ID nhưng quá hạn: bị từ chối, và lần đối chiếu này purge luôn entry.
            await peer.SendAckAsync(commandId, "LOCK", "ttl-01", detail: "too-late");
            await BarrierAsync(peer, registry, "ttl-01");

            Assert.False(registry.GetById("ttl-01")!.IsLocked);
            Assert.Equal(0, server.LedgerForTest.Count);
        }
        finally
        {
            await StopServerAsync(server);
        }
    }

    [Fact]
    public async Task Dispatch_WhenLedgerIsFull_RefusesSendWithoutDroppingPending()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        // Trần 1 cho 2 máy: một máy được gửi, máy còn lại bị từ chối có kiểm soát.
        (TcpControlServer server, int port) = await StartServerAsync(
            registry, telemetry, pendingCapacity: 1);
        try
        {
            await using Peer a = await Peer.ConnectAsync(port);
            await a.SendHandshakeAsync("cap-a");
            await WaitUntilAsync(
                () => registry.GetById("cap-a")?.IsTcpConnected == true,
                "phiên A chưa đăng ký");

            await using Peer b = await Peer.ConnectAsync(port);
            await b.SendHandshakeAsync("cap-b");
            await WaitUntilAsync(
                () => registry.GetById("cap-b")?.IsTcpConnected == true,
                "phiên B chưa đăng ký");

            int sent = await server.SendLockInputCommandAsync("ALL", true);

            Assert.Equal(1, sent);
            Assert.Equal(1, server.LedgerForTest.Count);
            Assert.Contains(
                telemetry.GetRecentLogs(60),
                log => log.Message.Contains("Sổ lệnh đầy"));
        }
        finally
        {
            await StopServerAsync(server);
        }
    }

    /// <summary>
    /// Barrier: gửi pong và chờ server xử lý xong, để mọi ACK gửi trước đó chắc chắn đã đi qua
    /// nhánh xử lý. Không dùng sleep vì thời điểm xử lý mới là thứ cần biết.
    /// Mỗi lần dùng một mốc RTT lớn hơn lần trước: lặp cùng ngưỡng sẽ thấy <c>PingMs</c> cũ và
    /// trả về ngay trước khi pong/ACK mới được xử lý.
    /// </summary>
    private static long _barrierMarker = 10_000;

    private static async Task BarrierAsync(
        Peer peer,
        WorkstationRegistry registry,
        string clientId)
    {
        long marker = Interlocked.Add(ref _barrierMarker, 1_000);
        await peer.SendPongAsync(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - marker);
        await WaitUntilAsync(
            () => registry.GetById(clientId)?.PingMs >= marker,
            $"barrier pong {marker} chưa tới");
    }

    /// <summary>Đồng hồ điều khiển được cho ledger: kiểm countdown 300 s mà không chờ thật.</summary>
    private sealed class ManualClock
    {
        private long _unixMs;

        public ManualClock(DateTimeOffset start) => _unixMs = start.ToUnixTimeMilliseconds();

        public DateTimeOffset Now => DateTimeOffset.FromUnixTimeMilliseconds(Interlocked.Read(ref _unixMs));

        public void Advance(TimeSpan delta) => Interlocked.Add(ref _unixMs, (long)delta.TotalMilliseconds);
    }
}
