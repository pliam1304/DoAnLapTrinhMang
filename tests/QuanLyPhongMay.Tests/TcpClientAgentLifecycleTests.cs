using System.Net;
using System.Net.Sockets;
using System.Threading.Channels;
using QuanLyPhongMay.Agent.TcpClient;
using QuanLyPhongMay.Common.Models;
using QuanLyPhongMay.Common.Protocol;
using static QuanLyPhongMay.Tests.TcpTestHarness;

namespace QuanLyPhongMay.Tests;

/// <summary>
/// OC-04 / P2c2: vòng đời kết nối TCP phía Agent. Test chạy đúng <see cref="TcpClientAgent"/> trên
/// loopback với capture giả lập; server giả chỉ nói đúng <see cref="PacketFramer"/>. Seam
/// <see cref="TcpClientAgent.WriteOverride"/> thay bước ghi khi đang giữ write lock của phiên để
/// kiểm chứng deadline/ghi dở mà không cần capture desktop thật.
/// </summary>
public sealed class TcpClientAgentLifecycleTests
{
    private static readonly TimeSpan AgentWait = TimeSpan.FromSeconds(6);

    [Fact]
    public async Task Stop_WhileAckWritePending_CancelsBeforeSendDeadline()
    {
        await using var server = new FakeServer();
        using var stop = new CancellationTokenSource();
        TcpClientAgent agent = CreateAgent(server.Port, sendTimeoutMs: 30_000);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        agent.WriteOverride = async (stream, type, payload, ct) =>
        {
            if (type == PacketType.Ack)
            {
                entered.TrySetResult();
                await release.Task.WaitAsync(ct);
                return;
            }

            await PacketFramer.WriteFrameAsync(stream, type, payload, ct);
        };

        Task run = agent.RunAsync(stop.Token);
        ServerPeer peer = await server.AcceptAsync(AgentWait, "Agent connect");
        try
        {
            await ReadHandshakeAndInitialFrameAsync(peer, "agent-lifecycle");
            await peer.SendJsonAsync(PacketType.CmdLockInput,
                new LockInputPayload { CommandId = "stop-ack-review", Locked = true }, AgentWait);
            await entered.Task.WaitAsync(AgentWait);

            stop.Cancel();

            // Timeout gửi là 30 s; Stop phải huỷ token phiên nên run kết thúc ngay, không chờ deadline.
            await run.WaitAsync(TimeSpan.FromSeconds(1));
            Assert.False(agent.CaptureLoopRunningForTest);
            Assert.False(agent.HasActiveConnectionForTest);
            Assert.Equal(0, agent.LiveSessionTaskCountForTest);
            await WaitForEofAsync(peer, "Stop không đóng socket khi ACK đang ghi");
        }
        finally
        {
            release.TrySetResult();
            stop.Cancel();
            await run.WaitAsync(AgentWait);
            peer.Dispose();
        }
    }

    [Fact]
    public async Task Eof_WhileBackgroundAckWaitingForWriteLock_CancelsOldSessionAndNewSessionStaysAlive()
    {
        await using var server = new FakeServer();
        using var stop = new CancellationTokenSource();
        TcpClientAgent agent = CreateAgent(server.Port, sendTimeoutMs: 30_000);
        Task run = agent.RunAsync(stop.Token);
        try
        {
            ServerPeer first = await server.AcceptAsync(AgentWait, "kết nối đầu");
            await ReadHandshakeAndInitialFrameAsync(first, "agent-lifecycle");

            SemaphoreSlim? writeLock = null;
            await WaitUntilAsync(
                () => (writeLock = agent.ActiveWriteLockForTest) is not null,
                "chưa có write lock phiên",
                AgentWait);

            await first.SendJsonAsync(PacketType.CmdShutdown,
                new ShutdownCommandPayload
                {
                    CommandId = "bg-ack-lock-old",
                    Action = "shutdown",
                    DelaySeconds = 5,
                    DryRun = true
                },
                AgentWait);

            await ReadUntilAsync(
                first,
                p => p.Type == PacketType.Ack
                    && string.Equals(p.DeserializeJson<AckResponsePayload>()?.CommandId, "bg-ack-lock-old", StringComparison.Ordinal)
                    && string.Equals(p.DeserializeJson<AckResponsePayload>()?.CommandType, "SHUTDOWN", StringComparison.Ordinal),
                "ACK đếm ngược shutdown",
                AgentWait);

            // Giữ lock cũ: ACK nền SHUTDOWN_COMPLETED (~5s) sẽ chờ lock và phải bị huỷ bởi token phiên.
            await writeLock!.WaitAsync(AgentWait);
            try
            {
                await Task.Delay(5200);
                first.Close();

                // Reconnect chỉ thành công nếu cleanup phiên cũ không bị kẹt bởi ACK nền chờ lock.
                ServerPeer second = await server.AcceptAsync(TimeSpan.FromSeconds(2), "reconnect sau EOF khi ACK nền chờ lock");
                await ReadHandshakeAndInitialFrameAsync(second, "agent-lifecycle");

                // Nhả lock cũ sau khi phiên mới đã sống để lộ ghi nhầm nếu ACK cũ chưa bị huỷ.
                writeLock.Release();

                await second.SendJsonAsync(PacketType.CmdLockInput,
                    new LockInputPayload { CommandId = "new-after-bg-lock", Locked = true }, AgentWait);
                await ReadUntilAsync(
                    second,
                    p => p.Type == PacketType.Ack
                        && string.Equals(p.DeserializeJson<AckResponsePayload>()?.CommandId, "new-after-bg-lock", StringComparison.Ordinal),
                    "ACK trên phiên mới sau EOF ACK chờ lock",
                    AgentWait);

                Assert.True(agent.IsConnected);
                Assert.Equal(2, agent.ConnectionAttemptsForTest);
                await AssertNoAckAsync(second, "bg-ack-lock-old", TimeSpan.FromMilliseconds(700));
                return;
            }
            catch
            {
                try { writeLock.Release(); } catch { }
                throw;
            }
        }
        finally
        {
            await StopAgentAsync(agent, stop, run);
        }
    }

    [Fact]
    public async Task Eof_WhileBackgroundAckWritePending_CancelsOldSessionAndNewSessionStaysAlive()
    {
        await using var server = new FakeServer();
        using var stop = new CancellationTokenSource();
        TcpClientAgent agent = CreateAgent(server.Port, sendTimeoutMs: 30_000);
        int blockCompletionAck = 0;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        agent.WriteOverride = async (stream, type, payload, ct) =>
        {
            if (type == PacketType.Ack && Volatile.Read(ref blockCompletionAck) == 1)
            {
                AckResponsePayload? ack = new PacketEnvelope(type, payload.ToArray()).DeserializeJson<AckResponsePayload>();
                if (string.Equals(ack?.CommandId, "bg-ack-old", StringComparison.Ordinal)
                    && string.Equals(ack?.CommandType, "SHUTDOWN_COMPLETED", StringComparison.Ordinal))
                {
                    entered.TrySetResult();
                    try
                    {
                        await release.Task.WaitAsync(ct);
                    }
                    catch (OperationCanceledException)
                    {
                        cancelled.TrySetResult();
                        throw;
                    }

                    return;
                }
            }

            await PacketFramer.WriteFrameAsync(stream, type, payload, ct);
        };

        Task run = agent.RunAsync(stop.Token);
        try
        {
            ServerPeer first = await server.AcceptAsync(AgentWait, "kết nối đầu");
            await ReadHandshakeAndInitialFrameAsync(first, "agent-lifecycle");

            // Lệnh shutdown trả ACK đếm ngược ngay, rồi task nền gửi SHUTDOWN_COMPLETED sau DelaySeconds.
            // Receiver đã quay lại đọc nên có thể thấy EOF trong lúc ACK nền đang bị chặn.
            Volatile.Write(ref blockCompletionAck, 1);
            await first.SendJsonAsync(PacketType.CmdShutdown,
                new ShutdownCommandPayload
                {
                    CommandId = "bg-ack-old",
                    Action = "shutdown",
                    DelaySeconds = 5,
                    DryRun = true
                },
                AgentWait);

            await ReadUntilAsync(
                first,
                p => p.Type == PacketType.Ack
                    && string.Equals(p.DeserializeJson<AckResponsePayload>()?.CommandId, "bg-ack-old", StringComparison.Ordinal)
                    && string.Equals(p.DeserializeJson<AckResponsePayload>()?.CommandType, "SHUTDOWN", StringComparison.Ordinal),
                "ACK đếm ngược shutdown",
                AgentWait);

            await entered.Task.WaitAsync(TimeSpan.FromSeconds(7));

            // EOF phải làm cleanup phiên cũ huỷ token phiên; ACK nền không được giữ phiên đến 30s.
            first.Close();
            ServerPeer second = await server.AcceptAsync(TimeSpan.FromSeconds(2), "reconnect sau EOF khi ACK nền đang ghi");
            await ReadHandshakeAndInitialFrameAsync(second, "agent-lifecycle");

            await cancelled.Task.WaitAsync(TimeSpan.FromSeconds(1));
            Volatile.Write(ref blockCompletionAck, 0);
            release.TrySetResult();

            // Phiên mới phải còn sống sau khi ACK cũ bị huỷ.
            await second.SendJsonAsync(PacketType.CmdLockInput,
                new LockInputPayload { CommandId = "new-after-bg-ack", Locked = true }, AgentWait);
            await ReadUntilAsync(
                second,
                p => p.Type == PacketType.Ack
                    && string.Equals(p.DeserializeJson<AckResponsePayload>()?.CommandId, "new-after-bg-ack", StringComparison.Ordinal),
                "ACK trên phiên mới sau EOF phiên cũ",
                AgentWait);
            Assert.True(agent.IsConnected);
            Assert.Equal(2, agent.ConnectionAttemptsForTest);
        }
        finally
        {
            release.TrySetResult();
            await StopAgentAsync(agent, stop, run);
        }
    }

    [Fact]
    public async Task Stop_WhileAckWaitingForWriteLock_CancelsBeforeSendDeadline()
    {
        await using var server = new FakeServer();
        using var stop = new CancellationTokenSource();
        TcpClientAgent agent = CreateAgent(server.Port, sendTimeoutMs: 30_000);
        Task run = agent.RunAsync(stop.Token);
        ServerPeer peer = await server.AcceptAsync(AgentWait, "Agent connect");
        try
        {
            await ReadHandshakeAndInitialFrameAsync(peer, "agent-lifecycle");

            SemaphoreSlim? writeLock = null;
            await WaitUntilAsync(
                () => (writeLock = agent.ActiveWriteLockForTest) is not null,
                "chưa có write lock phiên",
                AgentWait);

            // Giữ lock để ACK nền đi vào nhánh chờ lock, chưa vào vùng ghi.
            await writeLock!.WaitAsync(AgentWait);
            try
            {
                await peer.SendJsonAsync(PacketType.CmdLockInput,
                    new LockInputPayload { CommandId = "ack-wait-lock", Locked = true }, AgentWait);
                await Task.Delay(150);

                stop.Cancel();

                // Nếu token phiên không được liên kết, ACK sẽ chờ hết 30s vì lock chưa nhả.
                await run.WaitAsync(TimeSpan.FromSeconds(1));
            }
            finally
            {
                writeLock.Release();
            }

            Assert.False(agent.CaptureLoopRunningForTest);
            Assert.False(agent.HasActiveConnectionForTest);
            Assert.Equal(0, agent.LiveSessionTaskCountForTest);
        }
        finally
        {
            stop.Cancel();
            await run.WaitAsync(AgentWait);
            peer.Dispose();
        }
    }

    [Fact]
    public async Task AllWritePaths_HandshakeInitialFramePongAckAndNormalFrame_ReachServer()
    {
        await using var server = new FakeServer();
        using var stopCts = new CancellationTokenSource();
        TcpClientAgent agent = CreateAgent(server.Port);
        Task runTask = agent.RunAsync(stopCts.Token);

        try
        {
            ServerPeer peer = await server.AcceptAsync(AgentWait, "kết nối Agent đầu tiên");
            await ReadHandshakeAndInitialFrameAsync(peer, "agent-lifecycle");

            await peer.SendJsonAsync(
                PacketType.PingPong,
                new PingPongPayload { IsPong = false, SentAtUnixMs = 4_242 },
                AgentWait);

            PacketEnvelope pongPacket = await ReadUntilAsync(
                peer,
                p => p.Type == PacketType.PingPong && p.DeserializeJson<PingPongPayload>()?.IsPong == true,
                "PONG của Agent",
                AgentWait);
            PingPongPayload pong = pongPacket.DeserializeJson<PingPongPayload>()!;
            Assert.Equal(4_242, pong.SentAtUnixMs);

            await peer.SendJsonAsync(
                PacketType.CmdLockInput,
                new LockInputPayload { CommandId = "path-ack", Locked = true },
                AgentWait);

            PacketEnvelope ackPacket = await ReadUntilAsync(
                peer,
                p => p.Type == PacketType.Ack
                    && string.Equals(p.DeserializeJson<AckResponsePayload>()?.CommandId, "path-ack", StringComparison.Ordinal),
                "ACK khóa máy",
                AgentWait);
            AckResponsePayload ack = ackPacket.DeserializeJson<AckResponsePayload>()!;
            Assert.Equal("LOCK", ack.CommandType);
            Assert.True(ack.Success);

            await ReadUntilAsync(peer, p => p.Type == PacketType.ScreenFrame, "frame thường sau frame đầu", AgentWait);
            Assert.True(agent.IsConnected);
        }
        finally
        {
            await StopAgentAsync(agent, stopCts, runTask);
        }
    }

    [Fact]
    public async Task Eof_OneLoopEnds_CancelsAndAwaitsOtherLoopBeforeReconnect()
    {
        await using var server = new FakeServer();
        using var stopCts = new CancellationTokenSource();
        TcpClientAgent agent = CreateAgent(server.Port, sendTimeoutMs: 500);

        int blockFrames = 0;
        var frameEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFrame = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        agent.WriteOverride = async (stream, type, payload, ct) =>
        {
            if (type == PacketType.ScreenFrame && Volatile.Read(ref blockFrames) == 1)
            {
                frameEntered.TrySetResult();
                await releaseFrame.Task; // cố ý không theo ct: mô phỏng write còn chạy
                return;
            }

            await PacketFramer.WriteFrameAsync(stream, type, payload, ct);
        };

        Task runTask = agent.RunAsync(stopCts.Token);

        try
        {
            ServerPeer first = await server.AcceptAsync(AgentWait, "kết nối đầu");
            await ReadHandshakeAndInitialFrameAsync(first, "agent-lifecycle");
            await WaitUntilAsync(
                () => agent.LiveSessionTaskCountForTest == 2,
                "sender/receiver chưa chạy",
                AgentWait);

            Volatile.Write(ref blockFrames, 1);
            await frameEntered.Task.WaitAsync(AgentWait);

            first.Close();

            // Receiver kết thúc vì EOF, sender vẫn bị chặn. Reconnect chỉ được bắt đầu sau khi
            // sender được await xong; nếu bỏ await, kết nối thứ hai sẽ xuất hiện sau delay 1,5 s.
            ServerPeer? early = await server.TryAcceptAsync(TimeSpan.FromSeconds(1.8));
            Assert.True(early is null, "Agent reconnect khi sender của phiên cũ còn chạy");
            early?.Dispose();

            Volatile.Write(ref blockFrames, 0);
            releaseFrame.TrySetResult();

            ServerPeer second = await server.AcceptAsync(AgentWait, "kết nối sau reconnect");
            await ReadHandshakeAndInitialFrameAsync(second, "agent-lifecycle");
            await WaitUntilAsync(
                () => agent.LiveSessionTaskCountForTest == 2,
                "sender/receiver của phiên mới chưa chạy",
                AgentWait);

            Assert.Equal(2, agent.ConnectionAttemptsForTest);
            Assert.True(agent.IsConnected);
        }
        finally
        {
            await StopAgentAsync(agent, stopCts, runTask);
        }
    }

    [Fact]
    public async Task SlowHandshakeWrite_TimesOut_AbortsSessionAndRetries()
    {
        await using var server = new FakeServer();
        using var stopCts = new CancellationTokenSource();
        TcpClientAgent agent = CreateAgent(server.Port, sendTimeoutMs: 80);

        agent.WriteOverride = async (stream, type, payload, ct) =>
        {
            if (type == PacketType.Handshake)
            {
                await Task.Delay(Timeout.Infinite, ct);
                return;
            }

            await PacketFramer.WriteFrameAsync(stream, type, payload, ct);
        };

        Task runTask = agent.RunAsync(stopCts.Token);

        try
        {
            ServerPeer first = await server.AcceptAsync(AgentWait, "kết nối đầu");
            await WaitForEofAsync(first, "ghi handshake quá hạn không đóng phiên");

            ServerPeer second = await server.AcceptAsync(AgentWait, "Agent không thử kết nối lại sau deadline");
            second.Dispose();

            Assert.True(
                agent.ConnectionAttemptsForTest >= 2,
                "Deadline ghi handshake không dẫn tới reconnect");
        }
        finally
        {
            await StopAgentAsync(agent, stopCts, runTask);
        }
    }

    [Fact]
    public async Task Stop_WhileHandshakeWritePending_CleansSessionAndCaptureLoop()
    {
        await using var server = new FakeServer();
        using var stopCts = new CancellationTokenSource();
        TcpClientAgent agent = CreateAgent(server.Port, sendTimeoutMs: 5_000);

        var handshakeEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        agent.WriteOverride = async (stream, type, payload, ct) =>
        {
            if (type == PacketType.Handshake)
            {
                handshakeEntered.TrySetResult();
                await Task.Delay(Timeout.Infinite, ct);
                return;
            }

            await PacketFramer.WriteFrameAsync(stream, type, payload, ct);
        };

        Task runTask = agent.RunAsync(stopCts.Token);
        ServerPeer peer = await server.AcceptAsync(AgentWait, "kết nối đang handshake");
        await handshakeEntered.Task.WaitAsync(AgentWait);

        await StopAgentAsync(agent, stopCts, runTask);

        Assert.False(agent.HasActiveConnectionForTest);
        Assert.False(agent.CaptureLoopRunningForTest);
        Assert.Equal(0, agent.LiveSessionTaskCountForTest);
        await WaitForEofAsync(peer, "Stop không đóng socket đang handshake");
    }

    [Fact]
    public async Task Stop_WhenNoServerAvailable_DoesNotHang()
    {
        int unusedPort = GetUnusedLoopbackPort();
        using var stopCts = new CancellationTokenSource();
        TcpClientAgent agent = CreateAgent(unusedPort);
        Task runTask = agent.RunAsync(stopCts.Token);

        await WaitUntilAsync(
            () => agent.ConnectionAttemptsForTest >= 1,
            "Agent chưa thử kết nối",
            AgentWait);

        // Dừng trong lúc connect thất bại/đang chờ reconnect; không có task phiên nào để await.
        await StopAgentAsync(agent, stopCts, runTask);

        Assert.False(agent.HasActiveConnectionForTest);
        Assert.False(agent.CaptureLoopRunningForTest);
        Assert.Equal(0, agent.LiveSessionTaskCountForTest);
    }

    [Fact]
    public async Task PartialFrameWrite_AbortsOnlyThatSession_NewSessionFramingIsValid()
    {
        await using var server = new FakeServer();
        using var stopCts = new CancellationTokenSource();
        TcpClientAgent agent = CreateAgent(server.Port, sendTimeoutMs: 300);

        int breakFrames = 0;
        agent.WriteOverride = async (stream, type, payload, ct) =>
        {
            if (type == PacketType.ScreenFrame && Volatile.Read(ref breakFrames) == 1)
            {
                // Ghi dở 3 byte header rồi lỗi: framing của phiên này không còn dùng được.
                await stream.WriteAsync(new byte[] { ProtocolConstants.MagicHigh, ProtocolConstants.MagicLow, (byte)type }, ct)
                    ;
                await stream.FlushAsync(ct);
                throw new IOException("ghi frame dở trong test");
            }

            await PacketFramer.WriteFrameAsync(stream, type, payload, ct);
        };

        Task runTask = agent.RunAsync(stopCts.Token);

        try
        {
            ServerPeer first = await server.AcceptAsync(AgentWait, "kết nối đầu");
            await ReadHandshakeAndInitialFrameAsync(first, "agent-lifecycle");

            Volatile.Write(ref breakFrames, 1);
            await WaitForEofOrBrokenFrameAsync(first, "ghi frame dở không đóng phiên");
            Volatile.Write(ref breakFrames, 0);

            ServerPeer second = await server.AcceptAsync(AgentWait, "không reconnect sau ghi dở");
            await ReadHandshakeAndInitialFrameAsync(second, "agent-lifecycle");
            await WaitUntilAsync(
                () => agent.LiveSessionTaskCountForTest == 2,
                "phiên mới chưa chạy đủ hai vòng",
                AgentWait);

            Assert.Equal(2, agent.ConnectionAttemptsForTest);
            Assert.True(agent.IsConnected);
        }
        finally
        {
            await StopAgentAsync(agent, stopCts, runTask);
        }
    }

    [Fact]
    public async Task Pong_WhileWriteLockHeld_WaitsThenWritesWithinDeadline()
    {
        await using var server = new FakeServer();
        using var stopCts = new CancellationTokenSource();
        TcpClientAgent agent = CreateAgent(server.Port, sendTimeoutMs: 500);
        Task runTask = agent.RunAsync(stopCts.Token);

        try
        {
            ServerPeer peer = await server.AcceptAsync(AgentWait, "kết nối đầu");
            await ReadHandshakeAndInitialFrameAsync(peer, "agent-lifecycle");

            SemaphoreSlim? writeLock = null;
            await WaitUntilAsync(
                () => (writeLock = agent.ActiveWriteLockForTest) is not null,
                "chưa có write lock của phiên",
                AgentWait);

            await writeLock!.WaitAsync(AgentWait);
            try
            {
                await peer.SendJsonAsync(
                    PacketType.PingPong,
                    new PingPongPayload { IsPong = false, SentAtUnixMs = 7_777 },
                    AgentWait);
                await Task.Delay(100);
            }
            finally
            {
                writeLock.Release();
            }

            PacketEnvelope pongPacket = await ReadUntilAsync(
                peer,
                p => p.Type == PacketType.PingPong && p.DeserializeJson<PingPongPayload>()?.IsPong == true,
                "PONG sau khi write lock được trả",
                TimeSpan.FromSeconds(2));
            Assert.Equal(7_777, pongPacket.DeserializeJson<PingPongPayload>()!.SentAtUnixMs);
            Assert.True(agent.IsConnected);
        }
        finally
        {
            await StopAgentAsync(agent, stopCts, runTask);
        }
    }

    [Fact]
    public async Task ShutdownAckFromOldSession_AfterReconnect_DoesNotLeakToNewStream()
    {
        await using var server = new FakeServer();
        using var stopCts = new CancellationTokenSource();
        TcpClientAgent agent = CreateAgent(server.Port);
        Task runTask = agent.RunAsync(stopCts.Token);

        try
        {
            ServerPeer first = await server.AcceptAsync(AgentWait, "kết nối đầu");
            await ReadHandshakeAndInitialFrameAsync(first, "agent-lifecycle");

            // Countdown tối thiểu 5 s: ACK SHUTDOWN_COMPLETED phát sau khi phiên đã bị thay.
            await first.SendJsonAsync(
                PacketType.CmdShutdown,
                new ShutdownCommandPayload
                {
                    CommandId = "old-ack",
                    Action = "shutdown",
                    DelaySeconds = 5,
                    DryRun = true
                },
                AgentWait);

            await ReadUntilAsync(
                first,
                p => p.Type == PacketType.Ack
                    && string.Equals(p.DeserializeJson<AckResponsePayload>()?.CommandId, "old-ack", StringComparison.Ordinal),
                "ACK nhận lệnh shutdown",
                AgentWait);

            first.Close();

            ServerPeer second = await server.AcceptAsync(AgentWait, "kết nối sau reconnect");
            await ReadHandshakeAndInitialFrameAsync(second, "agent-lifecycle");

            // ACK nền của phiên cũ hoàn tất sau reconnect. Nó phải bị bỏ, không được ghi lên stream mới.
            await AssertNoAckAsync(second, "old-ack", TimeSpan.FromSeconds(5.5));

            Assert.True(agent.IsConnected);
            Assert.Equal(2, agent.ConnectionAttemptsForTest);
        }
        finally
        {
            await StopAgentAsync(agent, stopCts, runTask);
        }
    }

    [Fact]
    public async Task ExecutorDedupAndLockState_SurviveReconnect()
    {
        await using var server = new FakeServer();
        using var stopCts = new CancellationTokenSource();
        TcpClientAgent agent = CreateAgent(server.Port);
        Task runTask = agent.RunAsync(stopCts.Token);

        var command = new LockInputPayload { CommandId = "dedup-survive", Locked = true };

        try
        {
            ServerPeer first = await server.AcceptAsync(AgentWait, "kết nối đầu");
            await ReadHandshakeAndInitialFrameAsync(first, "agent-lifecycle");
            await first.SendJsonAsync(PacketType.CmdLockInput, command, AgentWait);
            await ReadUntilAsync(
                first,
                p => p.Type == PacketType.Ack
                    && string.Equals(p.DeserializeJson<AckResponsePayload>()?.CommandId, "dedup-survive", StringComparison.Ordinal),
                "ACK lệnh khóa đầu",
                AgentWait);
            first.Close();

            ServerPeer second = await server.AcceptAsync(AgentWait, "kết nối sau reconnect");
            await ReadHandshakeAndInitialFrameAsync(second, "agent-lifecycle");

            // Cùng ID/nội dung sau reconnect: executor còn nhớ nên không chạy lại, nhưng trả snapshot hiện tại.
            await second.SendJsonAsync(PacketType.CmdLockInput, command, AgentWait);
            PacketEnvelope duplicateAck = await ReadUntilAsync(
                second,
                p => p.Type == PacketType.Ack
                    && string.Equals(p.DeserializeJson<AckResponsePayload>()?.CommandId, "dedup-survive", StringComparison.Ordinal),
                "ACK snapshot duplicate sau reconnect",
                AgentWait);
            AckResponsePayload snapshot = duplicateAck.DeserializeJson<AckResponsePayload>()!;
            Assert.True(snapshot.Success);
            Assert.True(snapshot.CurrentLocked);

            Assert.True(agent.ControlExecutor.IsLocked);
            Assert.True(agent.IsConnected);
        }
        finally
        {
            await StopAgentAsync(agent, stopCts, runTask);
        }
    }

    [Fact]
    public async Task DuplicateRunningAfterReconnect_ReplyMustReachNewSession()
    {
        await using var server = new FakeServer();
        using var stopCts = new CancellationTokenSource();
        TcpClientAgent agent = CreateAgent(server.Port);
        Task runTask = agent.RunAsync(stopCts.Token);

        try
        {
            ServerPeer first = await server.AcceptAsync(AgentWait, "kết nối đầu");
            await ReadHandshakeAndInitialFrameAsync(first, "agent-lifecycle");

            // ALERT chạy nền; duplicate retry tới phiên mới cập nhật ReplyAttempt trong dedup record.
            await first.SendJsonAsync(PacketType.CmdAlert,
                new EmergencyAlertPayload
                {
                    AlertId = "running-retry-reconnect",
                    Title = "retry",
                    Message = "đang chạy",
                    RequireAck = true,
                    Attempt = 0
                }, AgentWait);
            await WaitUntilAsync(
                () => agent.ControlExecutor.ActiveAlertTitle == "retry",
                "Agent chưa bắt đầu alert nền trước khi reconnect",
                AgentWait);
            first.Close();

            ServerPeer second = await server.AcceptAsync(AgentWait, "reconnect phiên mới");
            await ReadHandshakeAndInitialFrameAsync(second, "agent-lifecycle");
            await second.SendJsonAsync(PacketType.CmdAlert,
                new EmergencyAlertPayload
                {
                    AlertId = "running-retry-reconnect",
                    Title = "retry",
                    Message = "đang chạy",
                    RequireAck = true,
                    Attempt = 1
                }, AgentWait);

            // Hợp đồng T23 yêu cầu ACK hoàn tất mang attempt mới nhất và về phiên retry.
            PacketEnvelope ackPacket = await ReadUntilAsync(
                second,
                p => p.Type == PacketType.Ack
                    && p.DeserializeJson<AckResponsePayload>()?.CommandId == "running-retry-reconnect",
                "ACK duplicate running trên phiên mới",
                TimeSpan.FromSeconds(6));
            AckResponsePayload ack = ackPacket.DeserializeJson<AckResponsePayload>()!;
            Assert.Equal(1, ack.Attempt);
        }
        finally
        {
            await StopAgentAsync(agent, stopCts, runTask);
        }
    }

    [Fact]
    public void ReconnectDelay_SequenceReachesCap_JitterBounded_NoOverflow()
    {
        TcpClientAgent agent = CreateAgent(GetUnusedLoopbackPort());
        agent.ReconnectBaseDelay = TimeSpan.FromMilliseconds(100);
        agent.ReconnectMaxDelay = TimeSpan.FromMilliseconds(400);
        agent.ReconnectJitterFraction = 0.25;

        agent.ReconnectJitterForTest = () => 0.0;
        Assert.Equal(TimeSpan.FromMilliseconds(100), agent.ComputeReconnectDelayForTest(1));
        Assert.Equal(TimeSpan.FromMilliseconds(200), agent.ComputeReconnectDelayForTest(2));
        Assert.Equal(TimeSpan.FromMilliseconds(400), agent.ComputeReconnectDelayForTest(3));
        Assert.Equal(TimeSpan.FromMilliseconds(400), agent.ComputeReconnectDelayForTest(4));
        Assert.Equal(TimeSpan.FromMilliseconds(400), agent.ComputeReconnectDelayForTest(int.MaxValue));

        agent.ReconnectJitterForTest = () => 1.0;
        Assert.Equal(TimeSpan.FromMilliseconds(75), agent.ComputeReconnectDelayForTest(1));
        Assert.Equal(TimeSpan.FromMilliseconds(150), agent.ComputeReconnectDelayForTest(2));
        Assert.Equal(TimeSpan.FromMilliseconds(300), agent.ComputeReconnectDelayForTest(3));
        Assert.Equal(TimeSpan.FromMilliseconds(300), agent.ComputeReconnectDelayForTest(int.MaxValue));

        // Random biên/NaN vẫn cho delay dương, hữu hạn, không vượt trần.
        agent.ReconnectJitterForTest = () => double.NaN;
        Assert.Equal(TimeSpan.FromMilliseconds(100), agent.ComputeReconnectDelayForTest(1));
        for (int failures = 0; failures <= 1_000; failures++)
        {
            TimeSpan delay = agent.ComputeReconnectDelayForTest(failures);
            Assert.True(delay > TimeSpan.Zero, $"delay không dương ở lỗi {failures}: {delay}");
            Assert.True(delay <= agent.ReconnectMaxDelay, $"delay vượt trần ở lỗi {failures}: {delay}");
        }

        // Chính sách production: cơ số 1 s, trần 30 s, jitter 25% (quyết định thiết kế, chưa đo LAN).
        TcpClientAgent production = CreateAgent(GetUnusedLoopbackPort());
        Assert.Equal(TimeSpan.FromSeconds(1), production.ReconnectBaseDelay);
        Assert.Equal(TimeSpan.FromSeconds(30), production.ReconnectMaxDelay);
        Assert.Equal(0.25, production.ReconnectJitterFraction);
        Assert.InRange(
            production.ComputeReconnectDelayForTest(int.MaxValue).TotalSeconds,
            22.5,
            30.0);
    }

    [Fact]
    public async Task Backoff_FirstAttemptNoWait_ShortIdleSessionsDoNotReset_HealthySessionResets()
    {
        await using var server = new FakeServer();
        using var stopCts = new CancellationTokenSource();
        TcpClientAgent agent = CreateAgent(server.Port);
        agent.ReconnectBaseDelay = TimeSpan.FromMilliseconds(100);
        agent.ReconnectMaxDelay = TimeSpan.FromMilliseconds(400);
        agent.ReconnectJitterFraction = 0.0;
        agent.HealthySessionMinDuration = TimeSpan.FromSeconds(10);

        long fakeTrafficSpanSeconds = 1;
        agent.SessionSpanForTest = (_, _) => TimeSpan.FromSeconds(Volatile.Read(ref fakeTrafficSpanSeconds));

        var delays = new List<TimeSpan>();
        var delayGate = new object();
        agent.ReconnectDelayForTest = (delay, _) =>
        {
            lock (delayGate)
            {
                delays.Add(delay);
            }

            return Task.CompletedTask;
        };

        Task runTask = agent.RunAsync(stopCts.Token);
        try
        {
            ServerPeer first = await server.AcceptAsync(AgentWait, "kết nối đầu");
            Assert.Empty(DelaySnapshot(delays, delayGate)); // lần kết nối đầu không chờ backoff
            await ReadHandshakeAndInitialFrameAsync(first, "agent-lifecycle");

            // Phiên ngắn có inbound hợp lệ nhưng chưa đủ 10 s: không reset chuỗi lỗi.
            await first.SendJsonAsync(
                PacketType.PingPong,
                new PingPongPayload { IsPong = false, SentAtUnixMs = 1 },
                AgentWait);
            await ReadUntilAsync(
                first,
                p => p.Type == PacketType.PingPong && p.DeserializeJson<PingPongPayload>()?.IsPong == true,
                "PONG phiên ngắn",
                AgentWait);
            first.Close();

            // Server accept rồi đóng, không inbound: cũng không reset.
            ServerPeer second = await server.AcceptAsync(AgentWait, "kết nối sau phiên ngắn");
            await ReadHandshakeAndInitialFrameAsync(second, "agent-lifecycle");
            second.Close();

            // Lặp discovery cùng endpoint không được reset backoff.
            agent.UpdateDiscoveredServer("127.0.0.1", server.Port);
            ServerPeer third = await server.AcceptAsync(AgentWait, "kết nối sau phiên im");
            await ReadHandshakeAndInitialFrameAsync(third, "agent-lifecycle");
            await third.SendJsonAsync(
                PacketType.PingPong,
                new PingPongPayload { IsPong = false, SentAtUnixMs = 2 },
                AgentWait);
            await ReadUntilAsync(
                third,
                p => p.Type == PacketType.PingPong && p.DeserializeJson<PingPongPayload>()?.IsPong == true,
                "PONG phiên thứ ba",
                AgentWait);
            third.Close();

            // Phiên khỏe: inbound hợp lệ + đủ thời gian ổn định theo đồng hồ giả -> reset về cơ số.
            ServerPeer fourth = await server.AcceptAsync(AgentWait, "kết nối sau phiên thứ ba");
            await ReadHandshakeAndInitialFrameAsync(fourth, "agent-lifecycle");
            await fourth.SendJsonAsync(
                PacketType.PingPong,
                new PingPongPayload { IsPong = false, SentAtUnixMs = 3 },
                AgentWait);
            await ReadUntilAsync(
                fourth,
                p => p.Type == PacketType.PingPong && p.DeserializeJson<PingPongPayload>()?.IsPong == true,
                "PONG phiên khỏe",
                AgentWait);
            Volatile.Write(ref fakeTrafficSpanSeconds, 10);
            fourth.Close();

            ServerPeer fifth = await server.AcceptAsync(AgentWait, "kết nối sau phiên khỏe");
            await ReadHandshakeAndInitialFrameAsync(fifth, "agent-lifecycle");

            Assert.Equal(
                new[]
                {
                    TimeSpan.FromMilliseconds(100),
                    TimeSpan.FromMilliseconds(200),
                    TimeSpan.FromMilliseconds(400),
                    TimeSpan.FromMilliseconds(100)
                },
                DelaySnapshot(delays, delayGate));
        }
        finally
        {
            await StopAgentAsync(agent, stopCts, runTask);
        }
    }

    [Fact]
    public async Task Backoff_SingleInboundThenSilence_DoesNotReset_StableTrafficResets()
    {
        await using var server = new FakeServer();
        using var stopCts = new CancellationTokenSource();
        // Quan hệ phải giữ: healthy-duration (50 ms) < liveness timeout (400 ms).
        // Agent thật + fake framed server; constructor riêng để hạ liveness so với CreateAgent mặc định.
        TcpClientAgent shortLiveness = new(
            "agent-lifecycle",
            "TEST-PC",
            "macOS-simulated",
            "10.10.0.42",
            isSimulated: true,
            themeSeed: 0,
            sendTimeoutMs: ProtocolConstants.TcpSendTimeoutMs,
            inboundLivenessTimeoutMs: 400);
        shortLiveness.UpdateDiscoveredServer("127.0.0.1", server.Port);
        shortLiveness.ReconnectBaseDelay = TimeSpan.FromMilliseconds(100);
        shortLiveness.ReconnectMaxDelay = TimeSpan.FromMilliseconds(400);
        shortLiveness.ReconnectJitterFraction = 0.0;
        shortLiveness.HealthySessionMinDuration = TimeSpan.FromMilliseconds(50);
        var delays = new List<TimeSpan>();
        var delayGate = new object();
        shortLiveness.ReconnectDelayForTest = (delay, _) =>
        {
            lock (delayGate)
            {
                delays.Add(delay);
            }

            return Task.CompletedTask;
        };

        Task runTask = shortLiveness.RunAsync(stopCts.Token);
        try
        {
            // Lỗi 1: handshake xong rồi đóng, không có inbound -> delay cơ số.
            ServerPeer first = await server.AcceptAsync(AgentWait, "kết nối đầu");
            await ReadHandshakeAndInitialFrameAsync(first, "agent-lifecycle");
            first.Close();

            // Lỗi 2: đúng MỘT PING rồi im tới watchdog abort. Tuổi phiên vượt 50 ms nhưng
            // traffic không trải qua 50 ms, nên không được reset chuỗi.
            ServerPeer second = await server.AcceptAsync(AgentWait, "kết nối thứ hai");
            await ReadHandshakeAndInitialFrameAsync(second, "agent-lifecycle");
            await second.SendJsonAsync(
                PacketType.PingPong,
                new PingPongPayload { IsPong = false, SentAtUnixMs = 10 },
                AgentWait);
            await ReadUntilAsync(
                second,
                p => p.Type == PacketType.PingPong && p.DeserializeJson<PingPongPayload>()?.IsPong == true,
                "PONG duy nhất",
                AgentWait);

            ServerPeer third = await server.AcceptAsync(AgentWait, "reconnect sau phiên một PING rồi im");
            await ReadHandshakeAndInitialFrameAsync(third, "agent-lifecycle");
            Assert.Equal(
                new[] { TimeSpan.FromMilliseconds(100), TimeSpan.FromMilliseconds(200) },
                DelaySnapshot(delays, delayGate));

            // Lỗi 3: traffic hợp lệ trải qua khoảng ổn định > 50 ms -> reset về cơ số.
            await third.SendJsonAsync(
                PacketType.PingPong,
                new PingPongPayload { IsPong = false, SentAtUnixMs = 20 },
                AgentWait);
            await ReadUntilAsync(
                third,
                p => p.Type == PacketType.PingPong && p.DeserializeJson<PingPongPayload>()?.IsPong == true,
                "PONG đầu phiên khỏe",
                AgentWait);
            await Task.Delay(100);
            await third.SendJsonAsync(
                PacketType.PingPong,
                new PingPongPayload { IsPong = false, SentAtUnixMs = 21 },
                AgentWait);
            await ReadUntilAsync(
                third,
                p => p.Type == PacketType.PingPong && p.DeserializeJson<PingPongPayload>()?.IsPong == true,
                "PONG cuối phiên khỏe",
                AgentWait);
            third.Close();

            ServerPeer fourth = await server.AcceptAsync(AgentWait, "reconnect sau phiên khỏe");
            await ReadHandshakeAndInitialFrameAsync(fourth, "agent-lifecycle");
            Assert.Equal(
                new[]
                {
                    TimeSpan.FromMilliseconds(100),
                    TimeSpan.FromMilliseconds(200),
                    TimeSpan.FromMilliseconds(100)
                },
                DelaySnapshot(delays, delayGate));
        }
        finally
        {
            await StopAgentAsync(shortLiveness, stopCts, runTask);
        }
    }

    [Fact]
    public async Task Stop_WhileWaitingBackoff_DoesNotRetry()
    {
        int unusedPort = GetUnusedLoopbackPort();
        using var stopCts = new CancellationTokenSource();
        TcpClientAgent agent = CreateAgent(unusedPort);
        agent.ReconnectBaseDelay = TimeSpan.FromMilliseconds(50);
        agent.ReconnectMaxDelay = TimeSpan.FromMilliseconds(50);
        agent.ReconnectJitterFraction = 0.0;

        var delayEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int delayCalls = 0;
        agent.ReconnectDelayForTest = async (_, ct) =>
        {
            Interlocked.Increment(ref delayCalls);
            delayEntered.TrySetResult();
            await Task.Delay(Timeout.Infinite, ct);
        };

        Task runTask = agent.RunAsync(stopCts.Token);
        await delayEntered.Task.WaitAsync(AgentWait);
        Assert.Equal(1, agent.ConnectionAttemptsForTest);

        stopCts.Cancel();
        await runTask.WaitAsync(AgentWait);

        Assert.Equal(1, delayCalls);
        Assert.Equal(1, agent.ConnectionAttemptsForTest); // Stop khi đang chờ: không thử lại
        Assert.False(agent.HasActiveConnectionForTest);
        Assert.Equal(0, agent.LiveSessionTaskCountForTest);
    }

    [Fact]
    public async Task FailSafeUnlock_StillRunsDuringBackoff()
    {
        await using var server = new FakeServer();
        using var stopCts = new CancellationTokenSource();
        TcpClientAgent agent = CreateAgent(server.Port);

        var delayEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        agent.ReconnectDelayForTest = async (_, ct) =>
        {
            delayEntered.TrySetResult();
            await Task.Delay(Timeout.Infinite, ct);
        };

        Task runTask = agent.RunAsync(stopCts.Token);
        try
        {
            ServerPeer peer = await server.AcceptAsync(AgentWait, "kết nối đầu");
            await ReadHandshakeAndInitialFrameAsync(peer, "agent-lifecycle");
            await peer.SendJsonAsync(PacketType.CmdLockInput, new LockInputPayload
            {
                CommandId = "backoff-lock",
                Locked = true,
                FailSafeUnlockSeconds = 1
            }, AgentWait);
            await ReadUntilAsync(
                peer,
                p => p.Type == PacketType.Ack
                    && string.Equals(p.DeserializeJson<AckResponsePayload>()?.CommandId, "backoff-lock", StringComparison.Ordinal),
                "ACK LOCK",
                AgentWait);
            Assert.True(agent.ControlExecutor.IsLocked);

            peer.Close();
            await delayEntered.Task.WaitAsync(AgentWait);
            Assert.Equal(1, agent.ConnectionAttemptsForTest);

            // Watchdog vẫn chạy độc lập trong lúc lifecycle đang chờ backoff.
            await WaitUntilAsync(
                () => !agent.ControlExecutor.IsLocked,
                "fail-safe không unlock trong backoff",
                TimeSpan.FromSeconds(3));
            Assert.Equal(1, agent.ConnectionAttemptsForTest);
        }
        finally
        {
            await StopAgentAsync(agent, stopCts, runTask);
        }
    }

    [Fact]
    public async Task EndpointChangedDuringBackoff_NextAttemptUsesNewPair()
    {
        await using var firstServer = new FakeServer();
        await using var secondServer = new FakeServer();
        using var stopCts = new CancellationTokenSource();
        TcpClientAgent agent = CreateAgent(firstServer.Port);

        var delayEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseDelay = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        agent.ReconnectDelayForTest = async (_, ct) =>
        {
            delayEntered.TrySetResult();
            await releaseDelay.Task.WaitAsync(ct);
        };

        Task runTask = agent.RunAsync(stopCts.Token);
        try
        {
            ServerPeer first = await firstServer.AcceptAsync(AgentWait, "kết nối server cũ");
            await ReadHandshakeAndInitialFrameAsync(first, "agent-lifecycle");
            first.Close();
            await delayEntered.Task.WaitAsync(AgentWait);

            agent.UpdateDiscoveredServer("127.0.0.1", secondServer.Port);
            releaseDelay.TrySetResult();

            // Nếu Agent còn dùng endpoint cũ, secondServer sẽ không nhận được kết nối.
            ServerPeer second = await secondServer.AcceptAsync(AgentWait, "kết nối server mới");
            await ReadHandshakeAndInitialFrameAsync(second, "agent-lifecycle");
            Assert.Equal(2, agent.ConnectionAttemptsForTest);
            Assert.Null(await firstServer.TryAcceptAsync(TimeSpan.FromMilliseconds(250)));
        }
        finally
        {
            releaseDelay.TrySetResult();
            await StopAgentAsync(agent, stopCts, runTask);
        }
    }

    private static List<TimeSpan> DelaySnapshot(List<TimeSpan> delays, object gate)
    {
        lock (gate)
        {
            return delays.ToList();
        }
    }

    private static TcpClientAgent CreateAgent(int port, int sendTimeoutMs = ProtocolConstants.TcpSendTimeoutMs)
    {
        var agent = new TcpClientAgent(
            "agent-lifecycle",
            "TEST-PC",
            "macOS-simulated",
            "10.10.0.42",
            isSimulated: true,
            themeSeed: 0,
            sendTimeoutMs: sendTimeoutMs);
        agent.UpdateDiscoveredServer("127.0.0.1", port);
        return agent;
    }

    private static async Task StopAgentAsync(TcpClientAgent agent, CancellationTokenSource stopCts, Task runTask)
    {
        stopCts.Cancel();
        await runTask.WaitAsync(AgentWait);
        await WaitUntilAsync(
            () => agent.LiveSessionTaskCountForTest == 0 && !agent.HasActiveConnectionForTest,
            "Agent chưa dọn hết task/socket phiên",
            AgentWait);
    }

    private static async Task ReadHandshakeAndInitialFrameAsync(ServerPeer peer, string expectedClientId)
    {
        PacketEnvelope handshakePacket = await ReadUntilAsync(
            peer,
            p => p.Type == PacketType.Handshake,
            "HANDSHAKE của Agent",
            AgentWait);
        HandshakePayload handshake = handshakePacket.DeserializeJson<HandshakePayload>()!;
        Assert.Equal(expectedClientId, handshake.ClientId);

        await ReadUntilAsync(
            peer,
            p => p.Type == PacketType.ScreenFrame,
            "frame JPEG đầu tiên",
            AgentWait);
    }

    private static async Task<PacketEnvelope> ReadUntilAsync(
        ServerPeer peer,
        Func<PacketEnvelope, bool> match,
        string because,
        TimeSpan timeout)
    {
        using var cts = new CancellationTokenSource(timeout);
        try
        {
            while (true)
            {
                PacketEnvelope? packet = await peer.ReadAsync(cts.Token);
                if (packet is null)
                {
                    throw new IOException($"EOF trước khi nhận {because}");
                }

                if (match(packet))
                {
                    return packet;
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw new TimeoutException($"Hết giờ chờ {because}");
        }
    }

    private static async Task AssertNoAckAsync(ServerPeer peer, string commandId, TimeSpan duration)
    {
        using var cts = new CancellationTokenSource(duration);
        try
        {
            while (true)
            {
                PacketEnvelope? packet = await peer.ReadAsync(cts.Token);
                if (packet is null)
                {
                    throw new IOException("Kết nối mới đóng trong lúc kiểm ACK cũ");
                }

                if (packet.Type == PacketType.Ack &&
                    string.Equals(packet.DeserializeJson<AckResponsePayload>()?.CommandId, commandId, StringComparison.Ordinal))
                {
                    Assert.Fail($"ACK '{commandId}' của phiên cũ lọt sang stream mới");
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Hết cửa sổ quan sát: không có ACK cũ.
        }
    }

    private static async Task WaitForEofAsync(ServerPeer peer, string because)
    {
        using var cts = new CancellationTokenSource(AgentWait);
        try
        {
            PacketEnvelope? packet = await peer.ReadAsync(cts.Token);
            Assert.True(packet is null, because);
        }
        catch (OperationCanceledException)
        {
            Assert.Fail(because);
        }
    }

    private static async Task WaitForEofOrBrokenFrameAsync(ServerPeer peer, string because)
    {
        using var cts = new CancellationTokenSource(AgentWait);
        try
        {
            while (true)
            {
                PacketEnvelope? packet = await peer.ReadAsync(cts.Token);
                if (packet is null)
                {
                    return;
                }
            }
        }
        catch (OperationCanceledException)
        {
            Assert.Fail(because);
        }
        catch (InvalidDataException)
        {
            // Magic/độ dài hỏng cũng chứng minh stream cũ không được tái sử dụng.
        }
    }

    private static int GetUnusedLoopbackPort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private sealed class FakeServer : IAsyncDisposable
    {
        private readonly TcpListener _listener;
        private readonly Channel<ServerPeer> _accepted = Channel.CreateUnbounded<ServerPeer>();
        private readonly CancellationTokenSource _cts = new();
        private readonly Task _acceptLoop;
        private readonly List<ServerPeer> _peers = new();

        public FakeServer()
        {
            _listener = new TcpListener(IPAddress.Loopback, 0);
            _listener.Start();
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _acceptLoop = Task.Run(AcceptLoopAsync);
        }

        public int Port { get; }

        public async Task<ServerPeer> AcceptAsync(TimeSpan timeout, string because)
        {
            ServerPeer? peer = await TryAcceptAsync(timeout);
            if (peer is null)
            {
                throw new TimeoutException($"Hết giờ chờ {because}");
            }

            return peer;
        }

        public async Task<ServerPeer?> TryAcceptAsync(TimeSpan timeout)
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
            cts.CancelAfter(timeout);
            try
            {
                return await _accepted.Reader.ReadAsync(cts.Token);
            }
            catch (OperationCanceledException)
            {
                return null;
            }
        }

        private async Task AcceptLoopAsync()
        {
            while (!_cts.IsCancellationRequested)
            {
                System.Net.Sockets.TcpClient client;
                try
                {
                    client = await _listener.AcceptTcpClientAsync(_cts.Token);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
                catch (SocketException) when (_cts.IsCancellationRequested)
                {
                    break;
                }

                var peer = new ServerPeer(client);
                lock (_peers)
                {
                    _peers.Add(peer);
                }

                if (!_accepted.Writer.TryWrite(peer))
                {
                    peer.Dispose();
                }
            }
        }

        public async ValueTask DisposeAsync()
        {
            _cts.Cancel();
            _listener.Stop();
            try
            {
                await _acceptLoop.WaitAsync(TimeSpan.FromSeconds(2));
            }
            catch
            {
            }

            lock (_peers)
            {
                foreach (ServerPeer peer in _peers)
                {
                    peer.Dispose();
                }
            }

            _cts.Dispose();
        }
    }

    private sealed class ServerPeer : IDisposable
    {
        private readonly System.Net.Sockets.TcpClient _client;
        private readonly NetworkStream _stream;
        private readonly SemaphoreSlim _writeLock = new(1, 1);

        public ServerPeer(System.Net.Sockets.TcpClient client)
        {
            _client = client;
            _client.NoDelay = true;
            _stream = client.GetStream();
        }

        public Task<PacketEnvelope?> ReadAsync(CancellationToken ct) =>
            PacketFramer.ReadPacketAsync(_stream, ct);

        public Task SendJsonAsync<T>(PacketType type, T payload, TimeSpan timeout)
        {
            using var cts = new CancellationTokenSource(timeout);
            PacketEnvelope packet = PacketEnvelope.FromJson(type, payload);
            return PacketFramer.WritePacketAsync(_stream, packet.Type, packet.Payload, _writeLock, cts.Token);
        }

        public void Close()
        {
            try
            {
                _client.Close();
            }
            catch
            {
            }
        }

        public void Dispose()
        {
            Close();
            _writeLock.Dispose();
        }
    }
}
