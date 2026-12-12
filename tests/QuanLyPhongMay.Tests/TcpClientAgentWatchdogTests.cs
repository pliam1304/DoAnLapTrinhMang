using QuanLyPhongMay.Agent.TcpClient;
using QuanLyPhongMay.Common.Models;
using QuanLyPhongMay.Common.Protocol;
using static QuanLyPhongMay.Tests.TcpTestHarness;

namespace QuanLyPhongMay.Tests;

/// <summary>
/// OC-05 / P2c3: watchdog liveness Agent + fail-safe unlock độc lập reconnect.
/// Agent thật + fake framed server loopback + simulated capture/effects.
/// </summary>
[Collection("NetworkLifecycle")]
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
        // Liveness 5000 ms -> grace phiên mới = 10 s; Agent được tạo sớm hơn ~8 s nên đồng hồ
        // global cũ đã quá hạn, còn phiên mới vẫn có đủ headroom cho scheduler của full suite.
        // _lastInboundTicks lẫn _activeSessionActivatedTicks đều đã cũ hơn grace ngay khi Run.
        var agent = CreateAgent(server.Port, inboundLivenessTimeoutMs: 5000, failSafeUnlockSeconds: 30);
        await Task.Delay(TimeSpan.FromSeconds(8));

        // Không để scheduler delay phần setup qua hết grace: dừng đúng decision đầu tiên,
        // hoàn tất handshake rồi mới cho watchdog đánh giá phiên mới.
        var watchdogDecisionEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseWatchdogDecision = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int firstDecision = 0;
        agent.WatchdogBeforeDecisionForTest = async ct =>
        {
            if (Interlocked.Exchange(ref firstDecision, 1) == 0)
            {
                watchdogDecisionEntered.TrySetResult();
                await releaseWatchdogDecision.Task.WaitAsync(ct);
            }
        };
        agent.ReconnectDelayForTest = (_, ct) => Task.Delay(Timeout.InfiniteTimeSpan, ct);

        Task run = agent.RunAsync(stop.Token);
        try
        {
            ServerPeer peer = await server.AcceptAsync(Wait, "kết nối");
            await ReadHandshakeAndInitialFrameAsync(peer, "agent-watchdog");

            await watchdogDecisionEntered.Task.WaitAsync(Wait);
            releaseWatchdogDecision.TrySetResult();

            // Quan sát một phần grace (2 s < 10 s): phiên phải còn sống.
            // Nếu đồng hồ global cũ làm abort, vòng reconnect bị chặn ở seam nhưng attempt count tăng lên 2.
            await WaitNoNewConnectionAsync(server, TimeSpan.FromSeconds(2), "phiên mới bị abort trước grace của chính nó");
            Assert.Equal(1, agent.ConnectionAttemptsForTest);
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
    /// của phiên, để mốc inbound cũ vượt hạn của policy MỚI, rồi gửi một LOCK hợp lệ mới.
    ///
    /// Kỳ vọng: trạng thái khóa, policy fail-safe và mốc an toàn phải nhất quán NGAY khi lệnh được chấp nhận,
    /// không phải sau ACK. Tham số được chọn để mutation "chỉ áp policy, bỏ làm mới mốc" bị bắt:
    /// mốc cũ 2.2 s &gt; policy mới 2 s, nếu mốc không được làm mới trước ACK thì watchdog mở khóa ngay.
    /// </summary>
    [Fact]
    public async Task SlowAck_AfterNewLockAccepted_WatchdogDoesNotUnlockWithStalePolicyOrTimestamp()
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

            // Chính sách nền 3 s; mốc inbound được làm mới bởi chính LOCK này.
            await peer.SendJsonAsync(PacketType.CmdLockInput,
                new LockInputPayload { CommandId = "slow-ack-base", Locked = true, FailSafeUnlockSeconds = 3 }, Wait);
            await ReadUntilAsync(peer, p => IsAck(p, "slow-ack-base", "LOCK"), "ACK LOCK nền", Wait);
            Assert.True(agent.ControlExecutor.IsLocked);
            Assert.Equal(3, agent.EffectiveFailSafeUnlockSecondsForTest);

            // Mốc cũ vượt hạn policy MỚI (2 s) nhưng chưa vượt policy nền 3 s — đúng điều kiện
            // để bắt mutation bỏ làm mới mốc trước ACK.
            await Task.Delay(2_200);

            // Giữ ACK qua write lock của đúng phiên: ACK của LOCK mới không thể ghi trong ~0.6 s.
            SemaphoreSlim? writeLock = agent.ActiveWriteLockForTest;
            Assert.NotNull(writeLock);
            await writeLock!.WaitAsync(Wait);
            bool policyAppliedWhileAckBlocked;
            bool lockedWhileAckBlocked;
            try
            {
                await peer.SendJsonAsync(PacketType.CmdLockInput,
                    new LockInputPayload { CommandId = "slow-ack-new", Locked = true, FailSafeUnlockSeconds = 2 }, Wait);

                // Executor đã nhận lệnh và đang chờ callback ACK. Phải chờ POLICY chứ không thể chờ
                // IsLocked: LOCK nền đã khóa từ trước nên IsLocked đúng ngay cả khi lệnh mới chưa tới.
                await WaitUntilAsync(() => agent.EffectiveFailSafeUnlockSecondsForTest == 2,
                    "executor áp policy của LOCK mới", TimeSpan.FromSeconds(2));

                // ACK vẫn bị giữ qua ít nhất 2 tick watchdog (250 ms/tick = 500 ms). Nếu mốc cũ
                // 2.2 s không được làm mới cùng policy 2 s, watchdog sẽ mở khóa ngay trong cửa sổ này.
                await Task.Delay(600);

                policyAppliedWhileAckBlocked = agent.EffectiveFailSafeUnlockSecondsForTest == 2;
                lockedWhileAckBlocked = agent.ControlExecutor.IsLocked;
                Assert.True(lockedWhileAckBlocked,
                    "Watchdog đã mở khóa bằng mốc cũ trong khi LOCK mới (2 s) đang hiệu lực.");
            }
            finally
            {
                writeLock.Release();
            }

            PacketEnvelope ackAfterRelease = await ReadUntilAsync(
                peer, p => IsAck(p, "slow-ack-new", "LOCK"), "ACK LOCK mới", Wait);
            Assert.True(ackAfterRelease.DeserializeJson<AckResponsePayload>()?.Success);

            Assert.True(policyAppliedWhileAckBlocked,
                "Policy fail-safe phải được áp cùng lúc với trạng thái khóa, không phải sau khi ACK ghi xong.");
        }
        finally
        {
            await StopAgentAsync(agent, stop, run);
        }
    }

    /// <summary>
    /// OC-05R3 interleaving có signal: watchdog đọc bộ fail-safe cũ (đang MỞ khóa, policy 1 s, mốc đã
    /// 1.2 s) rồi dừng trước quyết định. Trong lúc dừng, một LOCK mới policy 300 s commit (ACK bình
    /// thường). Nếu watchdog dùng mốc/policy cũ đọc trước đó để quyết định, nó sẽ mở khóa LOCK mới ngay;
    /// đúng ra quyết định phải dựa trên một snapshot nhất quán hoặc thấy state đã đổi thì bỏ qua.
    /// </summary>
    [Fact]
    public async Task Watchdog_StaleReadAcrossNewLock_DoesNotUnlockCommittedLock()
    {
        await using var server = new FakeServer();
        using var stop = new CancellationTokenSource();
        var agent = CreateAgent(server.Port, inboundLivenessTimeoutMs: 30_000, failSafeUnlockSeconds: 30);

        Task run = agent.RunAsync(stop.Token);
        try
        {
            ServerPeer peer = await server.AcceptAsync(Wait, "kết nối");
            await ReadHandshakeAndInitialFrameAsync(peer, "agent-watchdog");

            // Trạng thái nền: policy 1 s, đang MỞ khóa, mốc inbound đã cũ hơn 1 s.
            await peer.SendJsonAsync(PacketType.CmdLockInput,
                new LockInputPayload { CommandId = "stale-lock", Locked = true, FailSafeUnlockSeconds = 1 }, Wait);
            await ReadUntilAsync(peer, p => IsAck(p, "stale-lock", "LOCK"), "ACK LOCK", Wait);
            await peer.SendJsonAsync(PacketType.CmdLockInput,
                new LockInputPayload { CommandId = "stale-unlock", Locked = false, FailSafeUnlockSeconds = 1 }, Wait);
            await ReadUntilAsync(peer, p => IsAck(p, "stale-unlock", "UNLOCK"), "ACK UNLOCK", Wait);
            Assert.False(agent.ControlExecutor.IsLocked);

            await Task.Delay(1_200); // mốc cũ > policy 1 s, nhưng đang mở khóa nên watchdog không unlock

            var paused = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            int pauseOnce = 0;
            agent.WatchdogBeforeDecisionForTest = async ct =>
            {
                if (Interlocked.Exchange(ref pauseOnce, 1) == 0)
                {
                    paused.TrySetResult();
                    await resume.Task.WaitAsync(ct);
                }
            };

            await paused.Task.WaitAsync(TimeSpan.FromSeconds(3));

            // LOCK mới commit trong lúc watchdog đã đọc bộ cũ (locked=false, policy 1, mốc 1.2 s).
            await peer.SendJsonAsync(PacketType.CmdLockInput,
                new LockInputPayload { CommandId = "stale-new-lock", Locked = true, FailSafeUnlockSeconds = 300 }, Wait);
            await ReadUntilAsync(peer, p => IsAck(p, "stale-new-lock", "LOCK"), "ACK LOCK mới", Wait);
            Assert.True(agent.ControlExecutor.IsLocked);
            Assert.Equal(300, agent.EffectiveFailSafeUnlockSecondsForTest);

            resume.TrySetResult();

            // Qua vài tick watchdog: quyết định phải dùng snapshot đã đọc (chưa khóa) hoặc thấy state
            // đổi và bỏ qua; tuyệt đối không dùng mốc/policy cũ để mở LOCK mới.
            await Task.Delay(700);
            Assert.True(agent.ControlExecutor.IsLocked,
                "Watchdog đã mở LOCK mới bằng policy/mốc cũ đọc trước khi lệnh commit.");
            Assert.Equal(300, agent.EffectiveFailSafeUnlockSecondsForTest);
        }
        finally
        {
            await StopAgentAsync(agent, stop, run);
        }
    }

    /// <summary>
    /// OC-05R4 finding: callback publish <c>FailSafeState.Locked=true</c> dưới gate rồi rời gate,
    /// executor mới gán <c>_isLocked</c> ngoài gate. Nếu thread bị dừng ở ranh giới đó quá hạn
    /// fail-safe, watchdog hạ snapshot xuống <c>Locked=false</c>; khi thread tiếp tục, executor khóa
    /// lại nhưng snapshot đã mở nên không còn tự mở. Test dùng signal tại đúng ranh giới, không sleep
    /// ngẫu nhiên, và đòi hai nguồn trạng thái luôn nhất quán sau khi hết hạn.
    /// </summary>
    [Fact]
    public async Task PausedLockCommit_AfterDeadline_DoesNotLeaveExecutorLockedWhileSnapshotUnlocked()
    {
        await using var server = new FakeServer();
        using var stop = new CancellationTokenSource();
        // Liveness rộng để watchdog chỉ có thể hạ snapshot bằng nhánh fail-safe của LOCK 1 s.
        var agent = CreateAgent(server.Port, inboundLivenessTimeoutMs: 30_000, failSafeUnlockSeconds: 30);
        Task run = agent.RunAsync(stop.Token);
        using var applied = new ManualResetEventSlim();
        using var resume = new ManualResetEventSlim();

        try
        {
            ServerPeer peer = await server.AcceptAsync(Wait, "kết nối");
            await ReadHandshakeAndInitialFrameAsync(peer, "agent-watchdog");

            // Bắt đúng cửa sổ giữa callback (snapshot Locked=true) và bước gán trạng thái executor.
            agent.ControlExecutor.AfterOnLockAppliedForTest = () =>
            {
                applied.Set();
                resume.Wait(Wait);
            };

            await peer.SendJsonAsync(PacketType.CmdLockInput,
                new LockInputPayload { CommandId = "paused-lock", Locked = true, FailSafeUnlockSeconds = 1 }, Wait);

            Assert.True(applied.Wait(Wait), "executor chưa tới ranh giới callback/áp trạng thái");
            Assert.True(agent.FailSafeLockedForTest,
                "callback phải publish snapshot Locked=true trước khi test dừng thread");

            // Chờ watchdog thật sự hết hạn và hạ snapshot, không dựa vào sleep mù.
            await WaitUntilAsync(() => !agent.FailSafeLockedForTest,
                "watchdog hết hạn fail-safe và hạ snapshot", TimeSpan.FromSeconds(3));

            // Thread nhận lệnh vẫn đang dừng: không được có executor khóa trong khi watchdog đã mở.
            Assert.False(agent.ControlExecutor.IsLocked,
                "Executor báo khóa trong khi snapshot fail-safe đã mở");

            resume.Set();
            PacketEnvelope ack = await ReadUntilAsync(
                peer, p => IsAck(p, "paused-lock", "LOCK"), "ACK LOCK sau khi resume", Wait);
            AckResponsePayload? resumedAck = ack.DeserializeJson<AckResponsePayload>();
            Assert.False(resumedAck?.Success);
            Assert.False(resumedAck?.CurrentLocked);

            // Sau khi thread tiếp tục, executor không được tự khóa lại trong khi snapshot đã mở.
            Assert.False(agent.FailSafeLockedForTest);
            Assert.False(agent.ControlExecutor.IsLocked,
                "Sau khi resume, executor khóa nhưng watchdog đã mở: trạng thái lệch và không còn fail-safe.");
        }
        finally
        {
            resume.Set();
            agent.ControlExecutor.AfterOnLockAppliedForTest = null;
            await StopAgentAsync(agent, stop, run);
        }
    }

    /// <summary>
    /// OC-05R3 finding: <c>_activeConnection</c> được publish trước khi mốc phiên mới được khởi tạo.
    /// Sau một lần idle đủ lâu, mốc phiên cũ đã quá liveness; khi reconnect, watchdog có thể abort
    /// phiên mới ngay trong lúc handshake/frame đầu còn đang chạy. Test giữ frame đầu 700 ms
    /// (&lt; grace phiên mới 1.2 s nhưng &gt; liveness phiên cũ 0.6 s) và đòi phiên mới sống.
    /// </summary>
    [Fact]
    public async Task DelayedInitialFrame_AfterIdleReconnect_IsNotAbortedByOldSessionState()
    {
        await using var server = new FakeServer();
        using var stop = new CancellationTokenSource();
        // Liveness 600 ms -> grace phiên mới 1.2 s. Khoảng reconnect 1.5 s đủ làm mốc phiên cũ quá hạn.
        var agent = CreateAgent(server.Port, inboundLivenessTimeoutMs: 600, failSafeUnlockSeconds: 30);

        Task run = agent.RunAsync(stop.Token);
        try
        {
            ServerPeer first = await server.AcceptAsync(Wait, "kết nối đầu");
            await ReadHandshakeAndInitialFrameAsync(first, "agent-watchdog");
            await first.SendJsonAsync(PacketType.PingPong,
                new PingPongPayload { IsPong = false, SentAtUnixMs = 1 }, Wait);
            await ReadUntilAsync(first,
                p => p.Type == PacketType.PingPong && p.DeserializeJson<PingPongPayload>()?.IsPong == true,
                "PONG phiên đầu", Wait);
            first.Close();

            // Chờ mốc inbound cũ vượt liveness trong lúc không có phiên active.
            await Task.Delay(600);

            var initialFrameBlocked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var releaseInitialFrame = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            int blockNextScreenFrame = 0;
            agent.WriteOverride = async (stream, type, payload, token) =>
            {
                if (type == PacketType.ScreenFrame && Interlocked.Exchange(ref blockNextScreenFrame, 1) == 0)
                {
                    initialFrameBlocked.TrySetResult();
                    await releaseInitialFrame.Task.WaitAsync(token);
                }

                await PacketFramer.WriteFrameAsync(stream, type, payload, token);
            };

            ServerPeer second = await server.AcceptAsync(Wait, "reconnect");
            PacketEnvelope handshake = await ReadUntilAsync(second, p => p.Type == PacketType.Handshake, "HANDSHAKE phiên mới", Wait);
            Assert.Equal("agent-watchdog", handshake.DeserializeJson<HandshakePayload>()?.ClientId);

            // Frame đầu bị giữ 700 ms: < grace 1.2 s của phiên mới, nhưng > liveness 0.6 s của phiên cũ.
            await initialFrameBlocked.Task.WaitAsync(TimeSpan.FromSeconds(2));
            await Task.Delay(700);
            await WaitNoNewConnectionAsync(server, TimeSpan.FromMilliseconds(300),
                "phiên mới bị abort bằng mốc phiên cũ");

            releaseInitialFrame.TrySetResult();
            await ReadUntilAsync(second, p => p.Type == PacketType.ScreenFrame, "frame đầu sau khi release", Wait);
            await second.SendJsonAsync(PacketType.PingPong,
                new PingPongPayload { IsPong = false, SentAtUnixMs = 2 }, Wait);
            await ReadUntilAsync(second,
                p => p.Type == PacketType.PingPong && p.DeserializeJson<PingPongPayload>()?.IsPong == true,
                "PONG phiên mới", Wait);

            Assert.True(agent.IsConnected);
            Assert.True(agent.ConnectionAttemptsForTest >= 2);
        }
        finally
        {
            agent.WriteOverride = null;
            await StopAgentAsync(agent, stop, run);
        }
    }

    /// <summary>
    /// OC-05R3: callback <c>OnLockApplied</c> phải dùng connection NGUỒN của lệnh, không dùng
    /// <c>_activeConnection</c>. Gọi executor trực tiếp (không có phiên TCP nguồn) phải áp khóa nhưng
    /// KHÔNG được gia hạn liveness của phiên đang active — nếu không, một lệnh ngoài luồng/phiên cũ
    /// có thể "cứu" phiên mới khỏi watchdog.
    /// </summary>
    [Fact]
    public async Task LockAppliedWithoutSessionSource_DoesNotExtendActiveSessionLiveness()
    {
        await using var server = new FakeServer();
        using var stop = new CancellationTokenSource();
        var agent = CreateAgent(server.Port, inboundLivenessTimeoutMs: 600, failSafeUnlockSeconds: 30);

        Task run = agent.RunAsync(stop.Token);
        try
        {
            ServerPeer first = await server.AcceptAsync(Wait, "kết nối đầu");
            await ReadHandshakeAndInitialFrameAsync(first, "agent-watchdog");
            await first.SendJsonAsync(PacketType.PingPong,
                new PingPongPayload { IsPong = false, SentAtUnixMs = 1 }, Wait);
            await ReadUntilAsync(first,
                p => p.Type == PacketType.PingPong && p.DeserializeJson<PingPongPayload>()?.IsPong == true,
                "PONG", Wait);

            // Gần hết cửa sổ liveness 600 ms nhưng chưa quá hạn.
            await Task.Delay(450);

            // Lệnh không có connection nguồn (gọi trực tiếp executor): được áp khóa, nhưng không
            // được làm mới mốc inbound của phiên TCP active.
            await agent.ControlExecutor.ExecuteLockCommandAsync(
                new LockInputPayload { CommandId = "no-source-lock", Locked = true, FailSafeUnlockSeconds = 30 });
            Assert.True(agent.ControlExecutor.IsLocked);

            // Đúng: watchdog abort phiên ở mốc 600 ms tính từ PING (còn ~150 ms sau lệnh).
            // Nếu callback dùng activeConnection, phiên sống thêm 600 ms và test hết giờ.
            await WaitUntilAsync(() => !agent.IsConnected,
                "phiên phải bị abort theo mốc liveness cũ, không được lệnh ngoài nguồn gia hạn",
                TimeSpan.FromMilliseconds(350));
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
