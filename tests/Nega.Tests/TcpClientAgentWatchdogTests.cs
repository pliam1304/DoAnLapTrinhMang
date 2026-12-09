using Nega.Agent.TcpClient;
using Nega.Common.Models;
using Nega.Common.Protocol;
using static Nega.Tests.TcpTestHarness;

namespace Nega.Tests;

/// <summary>
/// OC-05 / P2c3: watchdog liveness Agent + fail-safe unlock độc lập reconnect.
/// Agent thật + fake framed server loopback + simulated capture/effects.
/// </summary>
public sealed class TcpClientAgentWatchdogTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(6);

    [Fact]
    public async Task InvalidLockId_DoesNotChangeFailSafePolicy()
    {
        await using var server = new FakeServer();
        using var stop = new CancellationTokenSource();
        var agent = CreateAgent(server.Port, inboundLivenessTimeoutMs: 5000, failSafeUnlockSeconds: 1);
        Task run = agent.RunAsync(stop.Token);
        try
        {
            var peer = await server.AcceptAsync(Wait, "connect");
            await ReadHandshakeAndInitialFrameAsync(peer, "agent-watchdog");
            await peer.SendJsonAsync(PacketType.CmdLockInput,
                new LockInputPayload { CommandId = "valid-review", Locked = true, FailSafeUnlockSeconds = 1 }, Wait);
            await ReadUntilAsync(peer, p => IsAck(p, "valid-review", "LOCK"), "valid ACK", Wait);
            await peer.SendJsonAsync(PacketType.CmdLockInput,
                new LockInputPayload { CommandId = "", Locked = true, FailSafeUnlockSeconds = 300 }, Wait);
            await ReadUntilAsync(peer, p => IsAck(p, "", "LOCK"), "rejection ACK", Wait);
            Assert.Equal(1, agent.EffectiveFailSafeUnlockSecondsForTest);
        }
        finally { await StopAgentAsync(agent, stop, run); }
    }

    // ---- OC-05R: rejected command không trì hoãn unlock thật, và không đổi policy ----

    [Fact]
    public async Task RejectedLockDuringWatingPhase_DoesNotDelayRealFailSafeUnlock()
    {
        await using var server = new FakeServer();
        using var stop = new CancellationTokenSource();
        // Liveness lớn hơn fail-safe: phiên còn sống để gửi được các lệnh bị từ chối.
        var agent = CreateAgent(server.Port, inboundLivenessTimeoutMs: 5000, failSafeUnlockSeconds: 1);
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();

        Task run = agent.RunAsync(stop.Token);
        try
        {
            ServerPeer peer = await server.AcceptAsync(Wait, "kết nối");
            await ReadHandshakeAndInitialFrameAsync(peer, "agent-watchdog");
            await peer.SendJsonAsync(PacketType.CmdLockInput,
                new LockInputPayload { CommandId = "lock-reject-clock", Locked = true, FailSafeUnlockSeconds = 1 }, Wait);
            await ReadUntilAsync(peer, p => IsAck(p, "lock-reject-clock", "LOCK"), "ACK LOCK", Wait);
            Assert.True(agent.ControlExecutor.IsLocked);

            // Trong lúc chờ fail-safe, spam lệnh bị từ chối: ID rỗng và cùng ID khác nội dung.
            // Nếu chúng gia hạn đồng hồ fail-safe, unlock sẽ bị đẩy lùi vô ích.
            for (int i = 0; i < 3; i++)
            {
                await peer.SendJsonAsync(PacketType.CmdLockInput,
                    new LockInputPayload { CommandId = "", Locked = true, FailSafeUnlockSeconds = 300 }, Wait);
                await peer.SendJsonAsync(PacketType.CmdLockInput,
                    new LockInputPayload { CommandId = "lock-reject-clock", Locked = false, FailSafeUnlockSeconds = 300 }, Wait);
                await Task.Delay(120);
            }

            await WaitUntilAsync(() => !agent.ControlExecutor.IsLocked, "fail-safe unlock thật dù có lệnh bị từ chối", TimeSpan.FromSeconds(3));
            Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(4),
                $"Unlock phải xảy ra gần hạn 1 s, không bị lệnh bị từ chối kéo dài (thực tế {stopwatch.Elapsed.TotalSeconds:F2}s).");
            Assert.Equal(1, agent.EffectiveFailSafeUnlockSecondsForTest);
        }
        finally { await StopAgentAsync(agent, stop, run); }
    }

    [Fact]
    public async Task RejectedDuplicateConflict_DoesNotApplyRejectedPayload()
    {
        await using var server = new FakeServer();
        using var stop = new CancellationTokenSource();
        var agent = CreateAgent(server.Port, inboundLivenessTimeoutMs: 5000, failSafeUnlockSeconds: 30);

        Task run = agent.RunAsync(stop.Token);
        try
        {
            ServerPeer peer = await server.AcceptAsync(Wait, "kết nối");
            await ReadHandshakeAndInitialFrameAsync(peer, "agent-watchdog");
            await peer.SendJsonAsync(PacketType.CmdLockInput,
                new LockInputPayload { CommandId = "lock-conflict", Locked = true, FailSafeUnlockSeconds = 30 }, Wait);
            await ReadUntilAsync(peer, p => IsAck(p, "lock-conflict", "LOCK"), "ACK LOCK", Wait);

            // Cùng ID nhưng nội dung khác (UNLOCK, policy 300): bị từ chối, không được mở khóa hay đổi policy.
            await peer.SendJsonAsync(PacketType.CmdLockInput,
                new LockInputPayload { CommandId = "lock-conflict", Locked = false, FailSafeUnlockSeconds = 300 }, Wait);
            await ReadUntilAsync(peer,
                p => IsFailureAck(p) && p.DeserializeJson<AckResponsePayload>()?.CommandId == "lock-conflict",
                "ACK từ chối conflict",
                Wait);

            Assert.True(agent.ControlExecutor.IsLocked);
            Assert.Equal(30, agent.EffectiveFailSafeUnlockSecondsForTest);
        }
        finally { await StopAgentAsync(agent, stop, run); }
    }

    [Fact]
    public async Task DuplicateLockAfterFailSafeUnlock_KeepsUnlockedAndDoesNotChangePolicy()
    {
        await using var server = new FakeServer();
        using var stop = new CancellationTokenSource();
        var agent = CreateAgent(server.Port, inboundLivenessTimeoutMs: 5000, failSafeUnlockSeconds: 1);

        Task run = agent.RunAsync(stop.Token);
        try
        {
            ServerPeer peer = await server.AcceptAsync(Wait, "kết nối");
            await ReadHandshakeAndInitialFrameAsync(peer, "agent-watchdog");
            await peer.SendJsonAsync(PacketType.CmdLockInput,
                new LockInputPayload { CommandId = "lock-dup-policy", Locked = true, FailSafeUnlockSeconds = 1 }, Wait);
            await ReadUntilAsync(peer, p => IsAck(p, "lock-dup-policy", "LOCK"), "ACK LOCK", Wait);
            await WaitUntilAsync(() => !agent.ControlExecutor.IsLocked, "fail-safe unlock", TimeSpan.FromSeconds(3));

            // Duplicate đúng nội dung nhưng khác policy: không relock và không ghi đè policy 1 s.
            await peer.SendJsonAsync(PacketType.CmdLockInput,
                new LockInputPayload { CommandId = "lock-dup-policy", Locked = true, FailSafeUnlockSeconds = 300 }, Wait);
            await Task.Delay(300);

            Assert.False(agent.ControlExecutor.IsLocked);
            Assert.Equal(1, agent.EffectiveFailSafeUnlockSecondsForTest);
        }
        finally { await StopAgentAsync(agent, stop, run); }
    }

    // ---- OC-05R: tách đồng hồ fail-safe (xuyên reconnect) khỏi grace inbound đầu của từng phiên ----

    /// <summary>
    /// Finding #2 của review OC-05: khi mốc inbound của Agent đã cũ (đúng tình huống Agent được tạo/khởi
    /// động từ lâu rồi mới có Server, hoặc vừa qua một lần timeout), phiên MỚI vẫn phải có grace riêng tính
    /// từ lúc phiên được kích hoạt. Nếu watchdog dùng đồng hồ global để abort thì phiên bị đóng ngay tick
    /// 250 ms — trước PING đầu của Server — và Agent rơi vào vòng connect/abort vô hạn.
    /// Ở đây không cần seam: chỉ cần tạo Agent trước rồi chờ, mốc khởi tạo đã cũ thật.
    /// </summary>
    [Fact]
    public async Task StaleAgentClock_NewSessionStillGetsItsOwnInboundGrace()
    {
        await using var server = new FakeServer();
        using var stop = new CancellationTokenSource();
        // Liveness 1200 ms -> grace phiên mới = 2.4 s; Agent được tạo sớm hơn ~4 s nên cả mốc
        // _lastInboundTicks lẫn _activeSessionActivatedTicks đều đã cũ hơn grace ngay khi Run.
        var agent = CreateAgent(server.Port, inboundLivenessTimeoutMs: 1200, failSafeUnlockSeconds: 30);
        await Task.Delay(TimeSpan.FromSeconds(4));

        Task run = agent.RunAsync(stop.Token);
        try
        {
            ServerPeer peer = await server.AcceptAsync(Wait, "kết nối");
            await ReadHandshakeAndInitialFrameAsync(peer, "agent-watchdog");

            // Quan sát gần trọn grace (2 s < 2.4 s): phiên phải còn sống, không có reconnect nào.
            // Với đồng hồ global (đã 4 s > liveness 1.2 s), phiên bị abort ngay tick đầu -> test đỏ.
            await WaitNoNewConnectionAsync(server, TimeSpan.FromSeconds(2), "phiên mới bị abort trước grace của chính nó");
            Assert.True(agent.IsConnected);
        }
        finally
        {
            await StopAgentAsync(agent, stop, run);
        }
    }

    /// <summary>
    /// Bổ trợ cho regression: lệnh bị từ chối KHÔNG được làm mới mốc inbound của phiên, nên cũng không
    /// được kéo dài grace inbound đầu. Một LOCK ID rỗng đến sớm không được biến phiên thành "đã có inbound"
    /// và cũng không được đổi policy fail-safe.
    /// </summary>
    [Fact]
    public async Task RejectedInbound_DoesNotCountAsSessionInbound()
    {
        await using var server = new FakeServer();
        using var stop = new CancellationTokenSource();
        var agent = CreateAgent(server.Port, inboundLivenessTimeoutMs: 5000, failSafeUnlockSeconds: 30);

        Task run = agent.RunAsync(stop.Token);
        try
        {
            ServerPeer peer = await server.AcceptAsync(Wait, "kết nối");
            await ReadHandshakeAndInitialFrameAsync(peer, "agent-watchdog");

            await peer.SendJsonAsync(PacketType.CmdLockInput,
                new LockInputPayload { CommandId = "", Locked = true, FailSafeUnlockSeconds = 300 }, Wait);
            await ReadUntilAsync(peer, p => IsFailureAck(p), "ACK từ chối ID rỗng", Wait);

            // Không có inbound hợp lệ nào -> policy giữ nguyên mặc định, Agent vẫn đang mở khóa.
            Assert.Equal(ProtocolConstants.FailSafeAutoUnlockSeconds, agent.EffectiveFailSafeUnlockSecondsForTest);
            Assert.False(agent.ControlExecutor.IsLocked);
        }
        finally
        {
            await StopAgentAsync(agent, stop, run);
        }
    }

    /// <summary>
    /// OC-05R2 finding: executor đặt <c>_isLocked</c> rồi mới <c>await SendAckSafeAsync</c>, trong khi
    /// Agent chỉ gọi <c>ApplyLockPolicy</c>/<c>MarkInboundLiveness</c> SAU await đó. Giữ ACK bằng write lock
    /// của phiên, để mốc inbound cũ gần/vượt hạn fail-safe 2 s, rồi gửi một LOCK hợp lệ mới (policy 5 s).
    ///
    /// Kỳ vọng: trạng thái khóa, policy fail-safe và mốc an toàn phải nhất quán NGAY khi lệnh được chấp nhận,
    /// không phải sau ACK. Nếu không, watchdog đọc snapshot cũ (policy 2 s + mốc đã 2.1 s) và mở khóa ngay
    /// trong khi LOCK mới đã có hiệu lực — fail-safe mở khóa sớm đúng lúc Agent vừa khóa máy.
    /// </summary>
    [Fact]
    public async Task SlowAck_AfterNewLockAccepted_WatchdogDoesNotUnlockWithStalePolicy()
    {
        await using var server = new FakeServer();
        using var stop = new CancellationTokenSource();
        // Liveness rộng để watchdog chỉ có thể ra quyết định bằng nhánh fail-safe.
        var agent = CreateAgent(server.Port, inboundLivenessTimeoutMs: 30_000, failSafeUnlockSeconds: 30);

        Task run = agent.RunAsync(stop.Token);
        try
        {
            ServerPeer peer = await server.AcceptAsync(Wait, "kết nối");
            await ReadHandshakeAndInitialFrameAsync(peer, "agent-watchdog");

            // Chính sách nền 2 s; mốc inbound được làm mới bởi chính LOCK này.
            await peer.SendJsonAsync(PacketType.CmdLockInput,
                new LockInputPayload { CommandId = "slow-ack-base", Locked = true, FailSafeUnlockSeconds = 2 }, Wait);
            await ReadUntilAsync(peer, p => IsAck(p, "slow-ack-base", "LOCK"), "ACK LOCK nền", Wait);
            Assert.True(agent.ControlExecutor.IsLocked);
            Assert.Equal(2, agent.EffectiveFailSafeUnlockSecondsForTest);

            // Để mốc an toàn cũ vượt hạn 2 s (biên 100 ms cho jitter) — trạng thái "chuẩn bị fail-safe".
            await Task.Delay(2_100);

            // Giữ ACK qua write lock của đúng phiên: ACK của LOCK mới không thể ghi trong ~2 s.
            SemaphoreSlim? writeLock = agent.ActiveWriteLockForTest;
            Assert.NotNull(writeLock);
            await writeLock!.WaitAsync(Wait);
            bool policyAppliedWhileAckBlocked;
            bool lockedWhileAckBlocked;
            try
            {
                await peer.SendJsonAsync(PacketType.CmdLockInput,
                    new LockInputPayload { CommandId = "slow-ack-new", Locked = true, FailSafeUnlockSeconds = 5 }, Wait);

                // Executor đã nhận lệnh và đang chờ callback ACK. Phải chờ POLICY chứ không thể chờ
                // IsLocked: LOCK nền đã khóa từ trước nên IsLocked đúng ngay cả khi lệnh mới chưa tới.
                await WaitUntilAsync(() => agent.EffectiveFailSafeUnlockSecondsForTest == 5,
                    "executor áp policy của LOCK mới", TimeSpan.FromSeconds(2));

                // Snapshot ngay TRONG lúc ACK còn bị chặn.
                policyAppliedWhileAckBlocked = agent.EffectiveFailSafeUnlockSecondsForTest == 5;
                lockedWhileAckBlocked = agent.ControlExecutor.IsLocked;
                Assert.True(lockedWhileAckBlocked, "LOCK mới phải đã có hiệu lực trước khi ACK ghi xong.");
            }
            finally
            {
                writeLock.Release();
            }

            PacketEnvelope ackAfterRelease = await ReadUntilAsync(
                peer, p => IsAck(p, "slow-ack-new", "LOCK"), "ACK LOCK mới", Wait);
            Assert.True(ackAfterRelease.DeserializeJson<AckResponsePayload>()?.Success);

            // Lõi của finding: cùng một thời điểm, khóa đã áp dụng nhưng policy vẫn là 2 s.
            Assert.True(policyAppliedWhileAckBlocked,
                "Policy fail-safe phải được áp cùng lúc với trạng thái khóa, không phải sau khi ACK ghi xong.");

            // Hệ quả quan sát được: watchdog đã có snapshot cũ (2 s) trong khi mốc đã quá hạn -> máy bị mở khóa
            // ngay sau LOCK mới. Phải còn khóa tới hạn THẬT của policy mới (5 s tính từ lúc chấp nhận lệnh).
            await WaitUntilAsync(() => true, "nhường một nhịp watchdog", TimeSpan.FromMilliseconds(400));
            Assert.True(agent.ControlExecutor.IsLocked,
                "Watchdog đã mở khóa bằng policy/mốc cũ trong khi LOCK mới (5 s) đang có hiệu lực.");
        }
        finally
        {
            await StopAgentAsync(agent, stop, run);
        }
    }

    [Fact]
    public async Task ServerAcceptsFramesButSilentInbound_AbortSessionAndFailSafeUnlocks()
    {
        await using var server = new FakeServer();
        using var stop = new CancellationTokenSource();
        var agent = CreateAgent(server.Port, inboundLivenessTimeoutMs: 300, failSafeUnlockSeconds: 1);

        Task run = agent.RunAsync(stop.Token);
        try
        {
            ServerPeer first = await server.AcceptAsync(Wait, "kết nối đầu");
            await ReadHandshakeAndInitialFrameAsync(first, "agent-watchdog");
            await first.SendJsonAsync(PacketType.CmdLockInput,
                new LockInputPayload { CommandId = "lock-silent", Locked = true, FailSafeUnlockSeconds = 1 }, Wait);
            await ReadUntilAsync(first, p => IsAck(p, "lock-silent", "LOCK"), "ACK LOCK", Wait);
            Assert.True(agent.ControlExecutor.IsLocked);

            // Server tiếp tục đọc frame (TCP healthy) nhưng không gửi inbound hợp lệ nào.
            // Không assert frame ở đây để tránh race với watchdog abort.

            // Watchdog phải abort session im (để reconnect) và fail-safe phải mở khóa dù reconnect diễn ra.
            ServerPeer second = await server.AcceptAsync(TimeSpan.FromSeconds(3), "reconnect sau silent inbound");
            await ReadHandshakeAndInitialFrameAsync(second, "agent-watchdog");

            await WaitUntilAsync(() => !agent.ControlExecutor.IsLocked, "fail-safe unlock sau silent inbound", TimeSpan.FromSeconds(3));
            Assert.True(agent.ConnectionAttemptsForTest >= 2);
        }
        finally
        {
            await StopAgentAsync(agent, stop, run);
        }
    }

    [Fact]
    public async Task HealthyPingTraffic_KeepsSessionAliveAndDoesNotUnlock()
    {
        await using var server = new FakeServer();
        using var stop = new CancellationTokenSource();
        var agent = CreateAgent(server.Port, inboundLivenessTimeoutMs: 400, failSafeUnlockSeconds: 2);

        Task run = agent.RunAsync(stop.Token);
        try
        {
            ServerPeer peer = await server.AcceptAsync(Wait, "kết nối");
            await ReadHandshakeAndInitialFrameAsync(peer, "agent-watchdog");
            await peer.SendJsonAsync(PacketType.CmdLockInput,
                new LockInputPayload { CommandId = "lock-healthy", Locked = true, FailSafeUnlockSeconds = 2 }, Wait);
            await ReadUntilAsync(peer, p => IsAck(p, "lock-healthy", "LOCK"), "ACK LOCK", Wait);

            // Gửi PING hợp lệ định kỳ: phải gia hạn liveness, không abort session, không unlock.
            for (int i = 0; i < 6; i++)
            {
                await peer.SendJsonAsync(PacketType.PingPong, new PingPongPayload { IsPong = false, SentAtUnixMs = 100 + i }, Wait);
                await ReadUntilAsync(peer, p => p.Type == PacketType.PingPong && p.DeserializeJson<PingPongPayload>()?.IsPong == true,
                    "PONG", Wait);
                await Task.Delay(200);
            }

            Assert.True(agent.ControlExecutor.IsLocked);
            Assert.Equal(1, agent.ConnectionAttemptsForTest);
        }
        finally
        {
            await StopAgentAsync(agent, stop, run);
        }
    }

    [Fact]
    public async Task MalformedOrIncompleteInbound_DoesNotExtendLiveness()
    {
        await using var server = new FakeServer();
        using var stop = new CancellationTokenSource();
        var agent = CreateAgent(server.Port, inboundLivenessTimeoutMs: 300, failSafeUnlockSeconds: 1);

        Task run = agent.RunAsync(stop.Token);
        try
        {
            ServerPeer first = await server.AcceptAsync(Wait, "kết nối đầu");
            await ReadHandshakeAndInitialFrameAsync(first, "agent-watchdog");
            await first.SendJsonAsync(PacketType.CmdLockInput,
                new LockInputPayload { CommandId = "lock-bad", Locked = true, FailSafeUnlockSeconds = 1 }, Wait);
            await ReadUntilAsync(first, p => IsAck(p, "lock-bad", "LOCK"), "ACK LOCK", Wait);

            // Payload JSON sai cho command hợp lệ type: không được gia hạn liveness.
            await PacketFramer.WriteFrameAsync(first.Stream, PacketType.CmdStreamConfig, new byte[] { 0xFF, 0x00, 0x01 }, CancellationToken.None);
            // Frame header hợp lệ nhưng payload chưa gửi đủ (incomplete) - không gia hạn.
            byte[] partial = new byte[] { ProtocolConstants.MagicHigh, ProtocolConstants.MagicLow, (byte)PacketType.PingPong, 0, 0, 0, 20, 1, 2, 3 };
            await first.Stream.WriteAsync(partial, CancellationToken.None);
            await first.Stream.FlushAsync(CancellationToken.None);

            await WaitUntilAsync(() => !agent.ControlExecutor.IsLocked, "fail-safe unlock dù có inbound lỗi/dở", TimeSpan.FromSeconds(3));
        }
        finally
        {
            await StopAgentAsync(agent, stop, run);
        }
    }

    [Fact]
    public async Task DisconnectThenReconnectWithoutValidInbound_StillFailSafeUnlocks()
    {
        await using var server = new FakeServer();
        using var stop = new CancellationTokenSource();
        var agent = CreateAgent(server.Port, inboundLivenessTimeoutMs: 5000, failSafeUnlockSeconds: 1);

        Task run = agent.RunAsync(stop.Token);
        try
        {
            ServerPeer first = await server.AcceptAsync(Wait, "kết nối đầu");
            await ReadHandshakeAndInitialFrameAsync(first, "agent-watchdog");
            await first.SendJsonAsync(PacketType.CmdLockInput,
                new LockInputPayload { CommandId = "lock-reconn", Locked = true, FailSafeUnlockSeconds = 1 }, Wait);
            await ReadUntilAsync(first, p => IsAck(p, "lock-reconn", "LOCK"), "ACK LOCK", Wait);

            // Ngắt kết nối: reconnect sẽ xảy ra nhưng server mới không gửi inbound hợp lệ.
            first.Close();
            ServerPeer second = await server.AcceptAsync(Wait, "reconnect");
            await ReadHandshakeAndInitialFrameAsync(second, "agent-watchdog");
            // Không gửi PING/command nào trên phiên mới.

            await WaitUntilAsync(() => !agent.ControlExecutor.IsLocked, "fail-safe không bị reset bởi reconnect/connect", TimeSpan.FromSeconds(3));
            Assert.True(agent.ConnectionAttemptsForTest >= 2);
        }
        finally
        {
            await StopAgentAsync(agent, stop, run);
        }
    }

    [Fact]
    public async Task RepeatedSilentReconnects_DoNotDelayFailSafeUnlock()
    {
        await using var server = new FakeServer();
        using var stop = new CancellationTokenSource();
        // fail-safe 4s, liveness 800ms: watchdog sẽ abort các phiên im, reconnect xảy ra (delay 1.5s),
        // nhưng fail-safe phải bắn theo mốc inbound cuối cùng (LOCK), không bị reset bởi connect.
        var agent = CreateAgent(server.Port, inboundLivenessTimeoutMs: 800, failSafeUnlockSeconds: 4);

        Task run = agent.RunAsync(stop.Token);
        try
        {
            ServerPeer first = await server.AcceptAsync(Wait, "kết nối đầu");
            await ReadHandshakeAndInitialFrameAsync(first, "agent-watchdog");
            await first.SendJsonAsync(PacketType.CmdLockInput,
                new LockInputPayload { CommandId = "lock-repeat", Locked = true, FailSafeUnlockSeconds = 4 }, Wait);
            await ReadUntilAsync(first, p => IsAck(p, "lock-repeat", "LOCK"), "ACK LOCK", Wait);

            // Chấp nhận các reconnect do watchdog abort (server im). Không gửi inbound hợp lệ.
            ServerPeer second = await server.AcceptAsync(TimeSpan.FromSeconds(4), "reconnect 2");
            await ReadHandshakeAndInitialFrameAsync(second, "agent-watchdog");
            ServerPeer third = await server.AcceptAsync(TimeSpan.FromSeconds(4), "reconnect 3");
            await ReadHandshakeAndInitialFrameAsync(third, "agent-watchdog");

            await WaitUntilAsync(() => !agent.ControlExecutor.IsLocked, "fail-safe không bị reconnect rỗng trì hoãn", TimeSpan.FromSeconds(5));
            // Nếu reset-on-connect xảy ra, deadline bị đẩy mỗi lần connect (~2.3s/lần) và sẽ vượt 5s.
        }
        finally
        {
            await StopAgentAsync(agent, stop, run);
        }
    }

    [Fact]
    public async Task RecoveryBeforeFailSafeDeadline_KeepsLock()
    {
        await using var server = new FakeServer();
        using var stop = new CancellationTokenSource();
        var agent = CreateAgent(server.Port, inboundLivenessTimeoutMs: 5000, failSafeUnlockSeconds: 2);

        Task run = agent.RunAsync(stop.Token);
        try
        {
            ServerPeer peer = await server.AcceptAsync(Wait, "kết nối");
            await ReadHandshakeAndInitialFrameAsync(peer, "agent-watchdog");
            await peer.SendJsonAsync(PacketType.CmdLockInput,
                new LockInputPayload { CommandId = "lock-recover", Locked = true, FailSafeUnlockSeconds = 2 }, Wait);
            await ReadUntilAsync(peer, p => IsAck(p, "lock-recover", "LOCK"), "ACK LOCK", Wait);

            await Task.Delay(800); // im lặng một lúc nhưng chưa quá 2s
            await peer.SendJsonAsync(PacketType.PingPong, new PingPongPayload { IsPong = false, SentAtUnixMs = 999 }, Wait);
            await ReadUntilAsync(peer, p => p.Type == PacketType.PingPong && p.DeserializeJson<PingPongPayload>()?.IsPong == true, "PONG", Wait);

            await Task.Delay(500);
            Assert.True(agent.ControlExecutor.IsLocked);
        }
        finally
        {
            await StopAgentAsync(agent, stop, run);
        }
    }

    [Fact]
    public async Task Stop_WhileLocked_UnlocksAndCleansTasks()
    {
        await using var server = new FakeServer();
        using var stop = new CancellationTokenSource();
        var agent = CreateAgent(server.Port, inboundLivenessTimeoutMs: 5000, failSafeUnlockSeconds: 30);

        Task run = agent.RunAsync(stop.Token);
        ServerPeer peer = await server.AcceptAsync(Wait, "kết nối");
        await ReadHandshakeAndInitialFrameAsync(peer, "agent-watchdog");
        await peer.SendJsonAsync(PacketType.CmdLockInput,
            new LockInputPayload { CommandId = "lock-stop", Locked = true, FailSafeUnlockSeconds = 30 }, Wait);
        await ReadUntilAsync(peer, p => IsAck(p, "lock-stop", "LOCK"), "ACK LOCK", Wait);
        Assert.True(agent.ControlExecutor.IsLocked);

        stop.Cancel();
        await run.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.False(agent.ControlExecutor.IsLocked);
        Assert.False(agent.CaptureLoopRunningForTest);
        Assert.False(agent.WatchdogLoopRunningForTest);
        Assert.False(agent.HasActiveConnectionForTest);
        Assert.Equal(0, agent.LiveSessionTaskCountForTest);
    }

    [Fact]
    public async Task OldSessionPingAfterReconnect_DoesNotExtendNewSessionLiveness()
    {
        await using var server = new FakeServer();
        using var stop = new CancellationTokenSource();
        var agent = CreateAgent(server.Port, inboundLivenessTimeoutMs: 300, failSafeUnlockSeconds: 5);

        Task run = agent.RunAsync(stop.Token);
        try
        {
            ServerPeer first = await server.AcceptAsync(Wait, "kết nối đầu");
            await ReadHandshakeAndInitialFrameAsync(first, "agent-watchdog");
            await first.SendJsonAsync(PacketType.CmdLockInput,
                new LockInputPayload { CommandId = "lock-old", Locked = true, FailSafeUnlockSeconds = 5 }, Wait);
            await ReadUntilAsync(first, p => IsAck(p, "lock-old", "LOCK"), "ACK LOCK", Wait);

            // Buộc reconnect bằng cách đóng server side.
            first.Close();
            ServerPeer second = await server.AcceptAsync(Wait, "reconnect");
            await ReadHandshakeAndInitialFrameAsync(second, "agent-watchdog");

            // Gửi PING vào socket cũ (đã đóng) không được ảnh hưởng; phiên mới im lặng phải bị watchdog abort.
            try { await first.SendJsonAsync(PacketType.PingPong, new PingPongPayload { IsPong = false, SentAtUnixMs = 1 }, TimeSpan.FromMilliseconds(200)); } catch { }

            // Phiên mới im inbound: watchdog phải abort nó (tạo reconnect lần 3) dù "ping cũ" đã cố gửi.
            ServerPeer third = await server.AcceptAsync(TimeSpan.FromSeconds(3), "reconnect do phiên mới im inbound");
            await ReadHandshakeAndInitialFrameAsync(third, "agent-watchdog");
            Assert.True(agent.ConnectionAttemptsForTest >= 3);
        }
        finally
        {
            await StopAgentAsync(agent, stop, run);
        }
    }

    [Fact]
    public async Task AfterFailSafeUnlock_OldDuplicateLockDoesNotRelock_NewLockIdDoes()
    {
        await using var server = new FakeServer();
        using var stop = new CancellationTokenSource();
        // Liveness timeout lớn hơn fail-safe để phiên còn sống cho bước gửi lệnh sau unlock.
        var agent = CreateAgent(server.Port, inboundLivenessTimeoutMs: 5000, failSafeUnlockSeconds: 1);

        Task run = agent.RunAsync(stop.Token);
        try
        {
            ServerPeer peer = await server.AcceptAsync(Wait, "kết nối");
            await ReadHandshakeAndInitialFrameAsync(peer, "agent-watchdog");
            await peer.SendJsonAsync(PacketType.CmdLockInput,
                new LockInputPayload { CommandId = "lock-1", Locked = true, FailSafeUnlockSeconds = 1 }, Wait);
            await ReadUntilAsync(peer, p => IsAck(p, "lock-1", "LOCK"), "ACK LOCK", Wait);

            await WaitUntilAsync(() => !agent.ControlExecutor.IsLocked, "fail-safe unlock", TimeSpan.FromSeconds(3));

            // Duplicate LOCK cũ (cùng commandId) không được khóa lại.
            await peer.SendJsonAsync(PacketType.CmdLockInput,
                new LockInputPayload { CommandId = "lock-1", Locked = true, FailSafeUnlockSeconds = 30 }, Wait);
            await Task.Delay(300);
            Assert.False(agent.ControlExecutor.IsLocked);

            // LOCK mới với ID mới được áp dụng.
            await peer.SendJsonAsync(PacketType.CmdLockInput,
                new LockInputPayload { CommandId = "lock-2", Locked = true, FailSafeUnlockSeconds = 30 }, Wait);
            await ReadUntilAsync(peer, p => IsAck(p, "lock-2", "LOCK"), "ACK LOCK mới", Wait);
            Assert.True(agent.ControlExecutor.IsLocked);
        }
        finally
        {
            await StopAgentAsync(agent, stop, run);
        }
    }

    [Fact]
    public async Task InvalidFailSafeSeconds_IsClamped_NotUnbounded()
    {
        await using var server = new FakeServer();
        using var stop = new CancellationTokenSource();
        var agent = CreateAgent(server.Port, inboundLivenessTimeoutMs: 300, failSafeUnlockSeconds: 30);

        Task run = agent.RunAsync(stop.Token);
        try
        {
            ServerPeer peer = await server.AcceptAsync(Wait, "kết nối");
            await ReadHandshakeAndInitialFrameAsync(peer, "agent-watchdog");
            // yêu cầu 999999s phải bị clamp về max (300), không khóa vô hạn.
            await peer.SendJsonAsync(PacketType.CmdLockInput,
                new LockInputPayload { CommandId = "lock-clamp", Locked = true, FailSafeUnlockSeconds = 999999 }, Wait);
            await ReadUntilAsync(peer, p => IsAck(p, "lock-clamp", "LOCK"), "ACK LOCK", Wait);
            Assert.Equal(ProtocolConstants.MaxFailSafeAutoUnlockSeconds, agent.EffectiveFailSafeUnlockSecondsForTest);
        }
        finally
        {
            await StopAgentAsync(agent, stop, run);
        }
    }

    private static TcpClientAgent CreateAgent(int port, int inboundLivenessTimeoutMs = ProtocolConstants.TcpInboundLivenessTimeoutMs, int failSafeUnlockSeconds = ProtocolConstants.FailSafeAutoUnlockSeconds)
    {
        // failSafeUnlockSeconds chỉ là tài liệu ý định: policy thật do payload LOCK đặt (clamp 1..300),
        // nên test phải gửi LOCK để thiết lập. Không có đường reflection để seed policy.
        _ = failSafeUnlockSeconds;
        var agent = new TcpClientAgent("agent-watchdog", "PC-WATCHDOG", "Windows 11", "127.0.0.1", true, 0,
            sendTimeoutMs: 2000, inboundLivenessTimeoutMs: inboundLivenessTimeoutMs);
        agent.UpdateDiscoveredServer("127.0.0.1", port);
        return agent;
    }

    /// <summary>
    /// Biến thể cho integration với server thật: cùng thân Agent nhưng hạn gửi ngắn để khớp PING nhanh,
    /// và Agent có thể được tạo trước <c>RunAsync</c> để thử đồng hồ khởi tạo.
    /// </summary>
    private static TcpClientAgent CreateAgent(int port, int inboundLivenessTimeoutMs, int sendTimeoutMs, int themeSeed = 0)
    {
        var agent = new TcpClientAgent("agent-watchdog", "PC-WATCHDOG", "Windows 11", "127.0.0.1", true, themeSeed,
            sendTimeoutMs: sendTimeoutMs, inboundLivenessTimeoutMs: inboundLivenessTimeoutMs);
        agent.UpdateDiscoveredServer("127.0.0.1", port);
        return agent;
    }

    private static bool IsAck(PacketEnvelope p, string commandId, string commandType)
    {
        if (p.Type != PacketType.Ack) return false;
        AckResponsePayload? ack = p.DeserializeJson<AckResponsePayload>();
        return string.Equals(ack?.CommandId, commandId, StringComparison.Ordinal)
            && string.Equals(ack?.CommandType, commandType, StringComparison.Ordinal);
    }

    private static bool IsFailureAck(PacketEnvelope p)
    {
        return p.Type == PacketType.Ack && p.DeserializeJson<AckResponsePayload>()?.Success == false;
    }

    // ---- local helpers copied minimal from lifecycle tests ----
    private static async Task ReadHandshakeAndInitialFrameAsync(ServerPeer peer, string expectedClientId)
    {
        PacketEnvelope handshakePacket = await ReadUntilAsync(peer, p => p.Type == PacketType.Handshake, "HANDSHAKE", Wait);
        HandshakePayload handshake = handshakePacket.DeserializeJson<HandshakePayload>()!;
        Assert.Equal(expectedClientId, handshake.ClientId);
        await ReadUntilAsync(peer, p => p.Type == PacketType.ScreenFrame, "frame JPEG đầu", Wait);
    }

    private static async Task<PacketEnvelope> ReadUntilAsync(ServerPeer peer, Func<PacketEnvelope, bool> match, string because, TimeSpan timeout)
    {
        using var cts = new CancellationTokenSource(timeout);
        try
        {
            while (true)
            {
                PacketEnvelope? packet = await peer.ReadAsync(cts.Token);
                if (packet is null) throw new IOException($"EOF trước khi nhận {because}");
                if (match(packet)) return packet;
            }
        }
        catch (OperationCanceledException)
        {
            throw new TimeoutException($"Hết giờ chờ {because}");
        }
    }

    private static async Task WaitUntilAsync(Func<bool> condition, string because, TimeSpan timeout)
    {
        using var cts = new CancellationTokenSource(timeout);
        try
        {
            while (!condition())
            {
                if (cts.IsCancellationRequested) throw new TimeoutException($"Hết giờ chờ {because}");
                await Task.Delay(30, cts.Token);
            }
        }
        catch (OperationCanceledException)
        {
            // Task.Delay ném trước khi kịp hỏi lại điều kiện: vẫn phải báo là hết giờ chờ gì.
            throw new TimeoutException($"Hết giờ chờ {because}");
        }
    }

    private static async Task StopAgentAsync(TcpClientAgent agent, CancellationTokenSource stop, Task run)
    {
        stop.Cancel();
        await run.WaitAsync(Wait);
        Assert.False(agent.CaptureLoopRunningForTest);
        Assert.False(agent.WatchdogLoopRunningForTest);
        Assert.False(agent.HasActiveConnectionForTest);
        Assert.Equal(0, agent.LiveSessionTaskCountForTest);
    }

    /// <summary>
    /// Chờ trong <paramref name="window"/> và KHÔNG được thấy kết nối mới nào. Dùng để chứng minh
    /// một phiên vẫn sống (không bị watchdog abort) trong khoảng thời gian quan sát.
    /// </summary>
    private static async Task WaitNoNewConnectionAsync(FakeServer server, TimeSpan window, string because)
    {
        using var cts = new CancellationTokenSource(window);
        try
        {
            ServerPeer unexpected = await server.AcceptAsync(window, "kết nối ngoài dự kiến");
            unexpected.Dispose();
            throw new InvalidOperationException($"Kết nối ngoài dự kiến: {because}");
        }
        catch (TimeoutException)
        {
            // Đúng như mong đợi: không có kết nối mới trong suốt cửa sổ quan sát.
        }
    }

    private sealed class FakeServer : IAsyncDisposable
    {
        private readonly System.Net.Sockets.TcpListener _listener;
        private readonly System.Threading.Channels.Channel<ServerPeer> _accepted = System.Threading.Channels.Channel.CreateUnbounded<ServerPeer>();
        private readonly CancellationTokenSource _cts = new();
        private readonly Task _acceptLoop;
        public FakeServer()
        {
            _listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
            _listener.Start();
            Port = ((System.Net.IPEndPoint)_listener.LocalEndpoint).Port;
            _acceptLoop = Task.Run(AcceptLoopAsync);
        }
        public int Port { get; }
        public async Task<ServerPeer> AcceptAsync(TimeSpan timeout, string because)
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
            cts.CancelAfter(timeout);
            try { return await _accepted.Reader.ReadAsync(cts.Token); }
            catch (OperationCanceledException) { throw new TimeoutException($"Hết giờ chờ {because}"); }
        }
        private async Task AcceptLoopAsync()
        {
            try
            {
                while (!_cts.IsCancellationRequested)
                {
                    var client = await _listener.AcceptTcpClientAsync(_cts.Token);
                    client.NoDelay = true;
                    var peer = new ServerPeer(client);
                    await _accepted.Writer.WriteAsync(peer, _cts.Token);
                }
            }
            catch { }
        }
        public async ValueTask DisposeAsync()
        {
            _cts.Cancel();
            _listener.Stop();
            try { await _acceptLoop.WaitAsync(TimeSpan.FromSeconds(2)); } catch { }
            _cts.Dispose();
        }
    }

    private sealed class ServerPeer : IDisposable
    {
        private readonly System.Net.Sockets.TcpClient _client;
        public ServerPeer(System.Net.Sockets.TcpClient client) { _client = client; Stream = client.GetStream(); }
        public System.Net.Sockets.NetworkStream Stream { get; }
        public Task<PacketEnvelope?> ReadAsync(CancellationToken ct) => PacketFramer.ReadPacketAsync(Stream, ct);
        public async Task SendJsonAsync<T>(PacketType type, T payload, TimeSpan timeout)
        {
            using var cts = new CancellationTokenSource(timeout);
            await PacketFramer.WriteFrameAsync(Stream, type, PacketEnvelope.FromJson(type, payload).Payload, cts.Token);
        }
        public void Close() { try { _client.Close(); } catch { } }
        public void Dispose() => Close();
    }
}
