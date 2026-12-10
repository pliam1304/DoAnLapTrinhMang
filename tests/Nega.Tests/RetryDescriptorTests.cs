using System.Text;
using Nega.Common.Models;
using Nega.Common.Protocol;
using Nega.Server.State;
using Nega.Server.TcpServer;
using static Nega.Tests.TcpTestHarness;

namespace Nega.Tests;

/// <summary>
/// P2d2/T3: sổ descriptor retry. Mọi test đi qua **đường phát lệnh thật** (Server + Peer trên loopback)
/// để chứng minh descriptor được tạo đúng chỗ, đúng payload và đúng danh tính — không dựng descriptor tay
/// rồi kiểm lại chính nó. Chỉ phần "thông tin tới muộn" và "đóng sổ" mới gọi thẳng API registry vì chưa có
/// caller production nào tạo được attempt &gt; 0 (endpoint retry là T5).
/// </summary>
public sealed class RetryDescriptorTests
{
    [Fact]
    public async Task LockSend_StoresDescriptorWithWirePayloadTargetAndActor()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        var (server, port) = await StartServerAsync(registry, telemetry);
        try
        {
            await using Peer peer = await Peer.ConnectAsync(port);
            await peer.SendHandshakeAsync("desc-01");
            await WaitUntilAsync(() => registry.GetById("desc-01")?.IsTcpConnected == true, "handshake");

            Assert.Equal(1, await server.SendLockInputCommandAsync("desc-01", true, "khoa-hoc", "gv-a"));
            PacketEnvelope packet = (await peer.ReadUntilTypeAsync(PacketType.CmdLockInput, WaitTimeout))!;
            LockInputPayload sent = packet.DeserializeJson<LockInputPayload>()!;

            RetryDescriptor descriptor = server.RetryDescriptorsForTest.TryGet("desc-01", sent.CommandId)!;
            Assert.NotNull(descriptor);
            Assert.Equal("desc-01", descriptor.ClientId);
            Assert.Equal(sent.CommandId, descriptor.CommandId);
            Assert.Equal(PacketType.CmdLockInput, descriptor.PacketType);
            Assert.Equal("LOCK", descriptor.Family);
            Assert.Equal("gv-a", descriptor.Actor);
            Assert.Equal(0, descriptor.Attempt);
            Assert.Null(descriptor.Terminal);
            Assert.False(string.IsNullOrEmpty(descriptor.Fingerprint));

            // Snapshot phải là đúng byte đã ghi lên wire, không phải payload dựng lại.
            Assert.Equal(packet.Payload, descriptor.PayloadSnapshot);
            Assert.Contains("khoa-hoc", Encoding.UTF8.GetString(descriptor.PayloadSnapshot));

            // Descriptor trỏ đúng phiên đã nhận lệnh (T4 cần biết retry đi tới đâu).
            Assert.Same(server.SessionForTest("desc-01"), descriptor.Session);
        }
        finally { await StopServerAsync(server); }
    }

    [Fact]
    public async Task AlertBroadcast_StoresOneDescriptorPerClientWithSameCommandId()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        var (server, port) = await StartServerAsync(registry, telemetry);
        try
        {
            await using Peer first = await Peer.ConnectAsync(port);
            await using Peer second = await Peer.ConnectAsync(port);
            await first.SendHandshakeAsync("bc-01");
            await second.SendHandshakeAsync("bc-02");
            await WaitUntilAsync(
                () => registry.GetById("bc-01")?.IsTcpConnected == true &&
                      registry.GetById("bc-02")?.IsTcpConnected == true,
                "handshake hai máy");

            (string alertId, int sent) = await server.SendEmergencyAlertCommandAsync("ALL", "T", "M", "urgent", "gv-b");
            Assert.Equal(2, sent);

            RetryDescriptor one = server.RetryDescriptorsForTest.TryGet("bc-01", alertId)!;
            RetryDescriptor two = server.RetryDescriptorsForTest.TryGet("bc-02", alertId)!;
            Assert.NotNull(one);
            Assert.NotNull(two);

            // Broadcast không được trộn hai máy vào một descriptor.
            Assert.Equal(alertId, one.CommandId);
            Assert.Equal(alertId, two.CommandId);
            Assert.Equal("bc-01", one.ClientId);
            Assert.Equal("bc-02", two.ClientId);
            Assert.Equal("ALERT", one.Family);
            Assert.Equal("ALERT", two.Family);
            Assert.Equal(2, server.RetryDescriptorsForTest.Count);
            Assert.NotSame(one.Session, two.Session);

            // Mỗi descriptor giữ bản sao payload riêng: không chia sẻ buffer với envelope hay với máy khác.
            Assert.NotSame(one.Payload, two.Payload);
            Assert.Equal(one.PayloadSnapshot, two.PayloadSnapshot);
        }
        finally { await StopServerAsync(server); }
    }

    [Fact]
    public async Task WriteFailure_KeepsDescriptorWithWriteFailedTerminal()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        var (server, port) = await StartServerAsync(registry, telemetry);
        try
        {
            await using Peer peer = await Peer.ConnectAsync(port);
            await peer.SendHandshakeAsync("wf-desc");
            await WaitUntilAsync(() => registry.GetById("wf-desc")?.IsTcpConnected == true, "handshake");

            string? commandId = null;
            server.SessionForTest("wf-desc")!.WriteOverride = (envelope, _) =>
            {
                commandId = envelope.DeserializeJson<LockInputPayload>()?.CommandId;
                throw new IOException("ghi lỗi");
            };

            Assert.Equal(
                0,
                await WithTimeoutAsync(
                    server.SendLockInputCommandAsync("wf-desc", true),
                    "đợt gửi không kết thúc sau lỗi ghi"));
            Assert.False(string.IsNullOrEmpty(commandId));

            // Lệnh đã đăng ký pending rồi mới ghi hỏng: descriptor phải tồn tại (WriteFailed được phép retry)
            // và mang đúng kết quả cuối của attempt đó.
            RetryDescriptor descriptor = server.RetryDescriptorsForTest.TryGet("wf-desc", commandId!)!;
            Assert.NotNull(descriptor);
            Assert.Equal(PendingCommandResultKind.WriteFailed, descriptor.TerminalKind);
            Assert.Equal(0, descriptor.Terminal!.Attempt);
            Assert.Equal(0, server.LedgerForTest.Count);
        }
        finally { await StopServerAsync(server); }
    }

    [Fact]
    public async Task Capacity_EvictsOldestDescriptorWithoutTouchingPendingLedger()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        var clock = new ManualClock(new DateTimeOffset(2026, 12, 10, 8, 0, 0, TimeSpan.Zero));
        var (server, port) = await StartServerAsync(registry, telemetry, retryCapacity: 2, retryClock: () => clock.Now);
        try
        {
            await using Peer peer = await Peer.ConnectAsync(port);
            await peer.SendHandshakeAsync("cap-01");
            await WaitUntilAsync(() => registry.GetById("cap-01")?.IsTcpConnected == true, "handshake");

            string first = await SendLockAndReadIdAsync(server, peer, "cap-01");
            clock.Advance(TimeSpan.FromSeconds(1));
            string second = await SendLockAndReadIdAsync(server, peer, "cap-01");
            clock.Advance(TimeSpan.FromSeconds(1));
            string third = await SendLockAndReadIdAsync(server, peer, "cap-01");

            Assert.Equal(2, server.RetryDescriptorsForTest.Count);
            Assert.Null(server.RetryDescriptorsForTest.TryGet("cap-01", first));
            Assert.NotNull(server.RetryDescriptorsForTest.TryGet("cap-01", second));
            Assert.NotNull(server.RetryDescriptorsForTest.TryGet("cap-01", third));

            // Đẩy descriptor không được đụng sổ pending: ba lệnh vẫn đang chờ ACK như cũ.
            Assert.Equal(3, server.LedgerForTest.Count);
        }
        finally { await StopServerAsync(server); }
    }

    [Fact]
    public async Task Retention_ExpiresExactlyAtBoundaryFromFirstSend()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        var clock = new ManualClock(new DateTimeOffset(2026, 12, 10, 8, 0, 0, TimeSpan.Zero));
        var (server, port) = await StartServerAsync(registry, telemetry, retryClock: () => clock.Now);
        try
        {
            await using Peer peer = await Peer.ConnectAsync(port);
            await peer.SendHandshakeAsync("age-01");
            await WaitUntilAsync(() => registry.GetById("age-01")?.IsTcpConnected == true, "handshake");
            string id = await SendLockAndReadIdAsync(server, peer, "age-01");

            clock.Advance(TimeSpan.FromMinutes(10) - TimeSpan.FromSeconds(1));
            Assert.Equal(1, server.RetryDescriptorsForTest.Count);
            Assert.NotNull(server.RetryDescriptorsForTest.TryGet("age-01", id));

            clock.Advance(TimeSpan.FromSeconds(1));
            Assert.Equal(0, server.RetryDescriptorsForTest.Count);
            Assert.Null(server.RetryDescriptorsForTest.TryGet("age-01", id));
        }
        finally { await StopServerAsync(server); }
    }

    [Fact]
    public async Task Reading_DoesNotExtendDescriptorAge()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        var clock = new ManualClock(new DateTimeOffset(2026, 12, 10, 8, 0, 0, TimeSpan.Zero));
        var (server, port) = await StartServerAsync(registry, telemetry, retryClock: () => clock.Now);
        try
        {
            await using Peer peer = await Peer.ConnectAsync(port);
            await peer.SendHandshakeAsync("read-01");
            await WaitUntilAsync(() => registry.GetById("read-01")?.IsTcpConnected == true, "handshake");
            string id = await SendLockAndReadIdAsync(server, peer, "read-01");

            clock.Advance(TimeSpan.FromMinutes(5));
            Assert.NotNull(server.RetryDescriptorsForTest.TryGet("read-01", id));

            // Đọc ở giữa cửa sổ không được gia hạn: mốc vẫn tính từ lần phát đầu.
            clock.Advance(TimeSpan.FromMinutes(5));
            Assert.Null(server.RetryDescriptorsForTest.TryGet("read-01", id));
        }
        finally { await StopServerAsync(server); }
    }

    [Fact]
    public async Task PayloadSnapshot_ReturnsIndependentCopy()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        var (server, port) = await StartServerAsync(registry, telemetry);
        try
        {
            await using Peer peer = await Peer.ConnectAsync(port);
            await peer.SendHandshakeAsync("copy-01");
            await WaitUntilAsync(() => registry.GetById("copy-01")?.IsTcpConnected == true, "handshake");
            string id = await SendLockAndReadIdAsync(server, peer, "copy-01");

            RetryDescriptor descriptor = server.RetryDescriptorsForTest.TryGet("copy-01", id)!;
            byte[] firstRead = descriptor.PayloadSnapshot;
            byte[] secondRead = descriptor.PayloadSnapshot;
            Assert.NotSame(firstRead, secondRead);

            byte original = secondRead[0];
            firstRead[0] ^= 0xFF;
            Assert.Equal(original, descriptor.PayloadSnapshot[0]);
        }
        finally { await StopServerAsync(server); }
    }

    [Fact]
    public async Task ShutdownCommands_DoNotCreateDescriptors()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        var (server, port) = await StartServerAsync(registry, telemetry);
        try
        {
            await using Peer peer = await Peer.ConnectAsync(port);
            await peer.SendHandshakeAsync("sd-01");
            await WaitUntilAsync(() => registry.GetById("sd-01")?.IsTcpConnected == true, "handshake");

            Assert.Equal(1, await server.SendShutdownCommandAsync("sd-01", "shutdown", 5, true, "het ca", "gv-c"));
            Assert.Equal(0, server.RetryDescriptorsForTest.Count);

            Assert.Equal(1, await server.SendShutdownCommandAsync("sd-01", "cancel", 0, true, "huy", "gv-c"));
            Assert.Equal(0, server.RetryDescriptorsForTest.Count);

            // Đối chứng: lệnh được phép retry thì vẫn tạo descriptor trên cùng server.
            await SendLockAndReadIdAsync(server, peer, "sd-01");
            Assert.Equal(1, server.RetryDescriptorsForTest.Count);
        }
        finally { await StopServerAsync(server); }
    }

    [Fact]
    public async Task Result_AttachesOnlyForSameAttemptAndSession()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        var (server, port) = await StartServerAsync(registry, telemetry);
        try
        {
            await using Peer peer = await Peer.ConnectAsync(port);
            await using Peer other = await Peer.ConnectAsync(port);
            await peer.SendHandshakeAsync("link-01");
            await other.SendHandshakeAsync("link-02");
            await WaitUntilAsync(
                () => registry.GetById("link-01")?.IsTcpConnected == true &&
                      registry.GetById("link-02")?.IsTcpConnected == true,
                "handshake hai máy");

            string id = await SendLockAndReadIdAsync(server, peer, "link-01");
            await peer.SendAckAsync(id, "LOCK", "link-01", detail: "da khoa");
            await WaitUntilAsync(
                () => server.RetryDescriptorsForTest.TryGet("link-01", id)?.TerminalKind is not null,
                "kết quả ACK chưa được ghép vào descriptor");

            RetryDescriptor descriptor = server.RetryDescriptorsForTest.TryGet("link-01", id)!;
            Assert.Equal(PendingCommandResultKind.Acknowledged, descriptor.TerminalKind);
            Assert.Equal(0, descriptor.Terminal!.Attempt);
            Assert.Equal("da khoa", descriptor.Terminal.Detail);

            ClientSession session = server.SessionForTest("link-01")!;
            ClientSession otherSession = server.SessionForTest("link-02")!;

            // Thông tin của lần gửi khác (attempt lệch) không được ghi đè kết quả đã có.
            Assert.False(server.RetryDescriptorsForTest.TryAttachResult(
                session,
                new PendingCommandResult(id, "link-01", PendingCommandResultKind.Expired, null, null,
                    Array.Empty<string>(), DateTimeOffset.UtcNow, attempt: 1)));

            // Kết quả của phiên khác cùng danh tính cũng không được ghép.
            Assert.False(server.RetryDescriptorsForTest.TryAttachResult(
                otherSession,
                new PendingCommandResult(id, "link-01", PendingCommandResultKind.Expired, null, null,
                    Array.Empty<string>(), DateTimeOffset.UtcNow, attempt: 0)));

            // Kết quả cuối chỉ ghi một lần: lần ghép thứ hai cùng attempt bị từ chối.
            Assert.False(server.RetryDescriptorsForTest.TryAttachResult(
                session,
                new PendingCommandResult(id, "link-01", PendingCommandResultKind.AckFailed, "LOCK", "khac",
                    Array.Empty<string>(), DateTimeOffset.UtcNow, attempt: 0)));

            Assert.Equal(PendingCommandResultKind.Acknowledged, descriptor.TerminalKind);
            Assert.Equal("da khoa", descriptor.Terminal!.Detail);
        }
        finally { await StopServerAsync(server); }
    }

    [Fact]
    public async Task Expiry_AttachesExpiredResultWithoutSessionReference()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        var (server, port) = await StartServerAsync(registry, telemetry, pendingTtl: TimeSpan.FromMilliseconds(150));
        try
        {
            await using Peer peer = await Peer.ConnectAsync(port);
            await peer.SendHandshakeAsync("exp-01");
            await WaitUntilAsync(() => registry.GetById("exp-01")?.IsTcpConnected == true, "handshake");
            string id = await SendLockAndReadIdAsync(server, peer, "exp-01");

            // Vòng hết hạn chạy theo đồng hồ, không còn giữ phiên: vẫn phải ghép đúng theo danh tính + attempt.
            await WaitUntilAsync(
                () => server.RetryDescriptorsForTest.TryGet("exp-01", id)?.TerminalKind == PendingCommandResultKind.Expired,
                "kết quả Expired chưa được ghép vào descriptor");
        }
        finally { await StopServerAsync(server); }
    }

    [Fact]
    public async Task Stop_ClearsDescriptors_AndNewInstanceDoesNotInherit()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        var (server, port) = await StartServerAsync(registry, telemetry);
        TcpControlServer? second = null;
        bool stopped = false;
        try
        {
            await using Peer peer = await Peer.ConnectAsync(port);
            await peer.SendHandshakeAsync("stop-01");
            await WaitUntilAsync(() => registry.GetById("stop-01")?.IsTcpConnected == true, "handshake");
            string id = await SendLockAndReadIdAsync(server, peer, "stop-01");
            ClientSession session = server.SessionForTest("stop-01")!;
            Assert.Equal(1, server.RetryDescriptorsForTest.Count);

            await StopServerAsync(server);
            stopped = true;

            Assert.Equal(0, server.RetryDescriptorsForTest.Count);
            Assert.Null(server.RetryDescriptorsForTest.TryGet("stop-01", id));

            // Sổ đã đóng một chiều: callback/lần phát còn chạy không tạo lại descriptor.
            var packet = PacketEnvelope.FromJson(PacketType.CmdLockInput, new LockInputPayload { CommandId = id });
            var spec = new PendingCommandSpec(id, new[] { "LOCK" }, TimeSpan.FromMinutes(1));
            Assert.Null(server.RetryDescriptorsForTest.TryAdd(
                session, packet, spec, new RetryDescriptorSeed("LOCK", "fp", "gv")));
            Assert.Equal(0, server.RetryDescriptorsForTest.Count);

            // Instance mới không thừa hưởng descriptor của instance trước.
            (second, _) = await StartServerAsync(new WorkstationRegistry(), new TelemetryService());
            Assert.Equal(0, second.RetryDescriptorsForTest.Count);
            Assert.Null(second.RetryDescriptorsForTest.TryGet("stop-01", id));
        }
        finally
        {
            if (!stopped)
            {
                await StopServerAsync(server);
            }

            if (second is not null)
            {
                await StopServerAsync(second);
            }
        }
    }

    private static async Task<string> SendLockAndReadIdAsync(TcpControlServer server, Peer peer, string clientId)
    {
        Assert.Equal(1, await server.SendLockInputCommandAsync(clientId, true));
        return await peer.ReadCommandIdAsync(PacketType.CmdLockInput, WaitTimeout);
    }

    /// <summary>Đồng hồ điều khiển được cho tuổi descriptor: kiểm biên 10 phút mà không chờ thật.</summary>
    private sealed class ManualClock
    {
        private long _unixMs;

        public ManualClock(DateTimeOffset start) => _unixMs = start.ToUnixTimeMilliseconds();

        public DateTimeOffset Now => DateTimeOffset.FromUnixTimeMilliseconds(Interlocked.Read(ref _unixMs));

        public void Advance(TimeSpan delta) => Interlocked.Add(ref _unixMs, (long)delta.TotalMilliseconds);
    }
}
