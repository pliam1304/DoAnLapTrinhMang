using QuanLyPhongMay.Agent.Control;
using QuanLyPhongMay.Common.Models;

namespace QuanLyPhongMay.Tests;

public sealed class RemoteControlExecutorTests
{
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Lock_InvalidCommandId_DoesNotBypassDedup(string id)
    {
        var acks = new List<AckResponsePayload>();
        var executor = new RemoteControlExecutor("review", "review", true, ack =>
        {
            acks.Add(ack);
            return Task.CompletedTask;
        }, dedupCapacity: 1);
        await executor.ExecuteLockCommandAsync(new LockInputPayload { CommandId = id, Locked = true });
        Assert.False(executor.IsLocked);
        Assert.DoesNotContain(acks, ack => ack.Success);
    }

    [Fact]
    public async Task Lock_NullCommandId_DoesNotExecuteOrConsumeCapacity()
    {
        var acks = new List<AckResponsePayload>();
        var executor = CreateExecutor(
            ack =>
            {
                acks.Add(ack);
                return Task.CompletedTask;
            },
            capacity: 1);

        await executor.ExecuteLockCommandAsync(new LockInputPayload { CommandId = null!, Locked = true });
        Assert.False(executor.IsLocked);
        Assert.DoesNotContain(acks, ack => ack.Success);

        await executor.ExecuteLockCommandAsync(new LockInputPayload { CommandId = "lock-hop-le", Locked = true });
        Assert.True(executor.IsLocked);
        Assert.Contains(acks, ack => ack.Success && ack.CommandType == "LOCK");
    }

    [Fact]
    public async Task Shutdown_InvalidId_DoesNotStartReplaceOrCancelCountdown()
    {
        var clock = new FakeClock();
        var delay = new ManualDelay();
        var acks = new List<AckResponsePayload>();
        var executor = CreateExecutor(
            ack =>
            {
                acks.Add(ack);
                return Task.CompletedTask;
            },
            clock,
            delay: delay.DelayAsync);

        await executor.ExecuteShutdownCommandAsync(new ShutdownCommandPayload
        {
            CommandId = "sd-hop-le",
            Action = "shutdown",
            DelaySeconds = 30,
            DryRun = true
        });
        await delay.FirstStarted.WaitAsync(TimeSpan.FromSeconds(5));
        clock.Advance(TimeSpan.FromSeconds(5));
        Assert.Equal(25, executor.ShutdownRemainingSeconds);

        await executor.ExecuteShutdownCommandAsync(new ShutdownCommandPayload
        {
            CommandId = null!,
            Action = "shutdown",
            DelaySeconds = 60,
            DryRun = true
        });
        Assert.Equal(25, executor.ShutdownRemainingSeconds);
        Assert.Equal(1, delay.Count);
        Assert.False(acks[^1].Success);

        await executor.ExecuteShutdownCommandAsync(new ShutdownCommandPayload
        {
            CommandId = "   ",
            Action = "cancel",
            DryRun = true
        });
        Assert.Equal(25, executor.ShutdownRemainingSeconds);
        Assert.Equal(1, delay.Count);
        Assert.False(acks[^1].Success);

        await executor.ExecuteShutdownCommandAsync(new ShutdownCommandPayload
        {
            CommandId = "sd-huy",
            Action = "cancel",
            DryRun = true
        });
        Assert.Null(executor.ShutdownRemainingSeconds);

        await executor.ExecuteShutdownCommandAsync(new ShutdownCommandPayload
        {
            CommandId = "",
            Action = "shutdown",
            DelaySeconds = 10,
            DryRun = true
        });
        Assert.Null(executor.ShutdownRemainingSeconds);
        Assert.Equal(1, delay.Count);
        Assert.False(acks[^1].Success);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Alert_InvalidId_DoesNotReplacePopupOrStartTask(string? id)
    {
        var delay = new ManualDelay();
        var acks = new List<AckResponsePayload>();
        var rejection = new TaskCompletionSource<AckResponsePayload>(TaskCreationOptions.RunContinuationsAsynchronously);
        var read = new TaskCompletionSource<AckResponsePayload>(TaskCreationOptions.RunContinuationsAsynchronously);
        var executor = CreateExecutor(
            ack =>
            {
                acks.Add(ack);
                if (!ack.Success)
                {
                    rejection.TrySetResult(ack);
                }
                else if (ack.CommandType == "ALERT_READ")
                {
                    read.TrySetResult(ack);
                }

                return Task.CompletedTask;
            },
            delay: delay.DelayAsync);

        executor.ExecuteEmergencyAlert(new EmergencyAlertPayload
        {
            AlertId = "al-hop-le",
            Title = "Nội dung gốc",
            Message = "M",
            RequireAck = true
        });
        await delay.FirstStarted.WaitAsync(TimeSpan.FromSeconds(5));

        executor.ExecuteEmergencyAlert(new EmergencyAlertPayload
        {
            AlertId = id!,
            Title = "Nội dung invalid",
            Message = "M",
            RequireAck = true
        });

        var rejected = await rejection.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("ALERT_READ", rejected.CommandType);
        Assert.True(string.IsNullOrWhiteSpace(rejected.CommandId));
        Assert.Equal("Nội dung gốc", executor.ActiveAlertTitle);
        Assert.Equal(1, delay.Count);
        Assert.DoesNotContain(acks, ack => ack.Success);

        delay.Release(0);
        var readAck = await read.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("al-hop-le", readAck.CommandId);
        Assert.Null(executor.ActiveAlertTitle);
    }

    [Fact]
    public async Task ExecuteLockAndUnlock_TogglesStateAndEmitsAck()
    {
        var acks = new List<AckResponsePayload>();
        var executor = new RemoteControlExecutor("sim-may-01", "MAY-01", isSimulated: true, ack =>
        {
            acks.Add(ack);
            return Task.CompletedTask;
        });

        await executor.ExecuteLockCommandAsync(new LockInputPayload { CommandId = "cmd1", Locked = true });
        Assert.True(executor.IsLocked);
        Assert.Single(acks);
        Assert.Equal("LOCK", acks[0].CommandType);

        await executor.ExecuteLockCommandAsync(new LockInputPayload { CommandId = "cmd2", Locked = false });
        Assert.False(executor.IsLocked);
        Assert.Equal(2, acks.Count);
        Assert.Equal("UNLOCK", acks[1].CommandType);
    }

    [Fact]
    public async Task RealInputLockWithoutOsAdapterFailsWithoutAppliedAckOrStateChange()
    {
        var acks = new List<AckResponsePayload>();
        var executor = new RemoteControlExecutor(
            "real-01", "REAL-01", isSimulated: false,
            ack => { acks.Add(ack); return Task.CompletedTask; });

        RemoteControlExecutor.CommandDisposition disposition = await executor.ExecuteLockCommandAsync(
            new LockInputPayload { CommandId = "real-lock", Locked = true });

        Assert.Equal(RemoteControlExecutor.CommandDisposition.Rejected, disposition);
        Assert.False(executor.IsLocked);
        Assert.Contains(acks, ack => !ack.Success && ack.Detail.Contains("unsupported-real-input-lock", StringComparison.Ordinal));
    }

    [Fact]
    public async Task InputLockDuplicateDoesNotInvokeAdapterTwice()
    {
        var adapter = new CountingInputLockAdapter();
        var executor = new RemoteControlExecutor(
            "sim-01", "SIM-01", isSimulated: true, _ => Task.CompletedTask,
            inputLockAdapter: adapter);

        await executor.ExecuteLockCommandAsync(new LockInputPayload { CommandId = "same-lock", Locked = true });
        await executor.ExecuteLockCommandAsync(new LockInputPayload { CommandId = "same-lock", Locked = true, Attempt = 1 });

        Assert.Equal(1, adapter.SetLockedCalls);
        Assert.True(executor.IsLocked);
    }

    [Fact]
    public async Task TriggerFailSafeUnlockIfDisconnected_UnlocksLockedWorkstation()
    {
        var executor = new RemoteControlExecutor("sim-may-01", "MAY-01", isSimulated: true, _ => Task.CompletedTask);
        await executor.ExecuteLockCommandAsync(new LockInputPayload { Locked = true });
        Assert.True(executor.IsLocked);

        executor.TriggerFailSafeUnlockIfDisconnected();
        Assert.False(executor.IsLocked);
    }

    [Fact]
    public async Task ExecuteShutdownAndCancel_RespectsDryRunAndEmitsAcks()
    {
        var acks = new List<AckResponsePayload>();
        var executor = new RemoteControlExecutor("sim-may-01", "MAY-01", isSimulated: true, ack =>
        {
            acks.Add(ack);
            return Task.CompletedTask;
        });

        await executor.ExecuteShutdownCommandAsync(new ShutdownCommandPayload
        {
            CommandId = "sd1",
            Action = "shutdown",
            DelaySeconds = 30,
            DryRun = true
        });

        Assert.NotNull(executor.ShutdownRemainingSeconds);
        Assert.InRange(executor.ShutdownRemainingSeconds!.Value, 1, 30);
        Assert.Contains(acks, a => a.CommandType == "SHUTDOWN" && a.CommandId == "sd1");

        // Hủy là một lệnh riêng trên wire, nên dùng CommandId riêng; dùng lại ID shutdown sẽ bị
        // bộ chống lặp coi là cùng ID khác nội dung.
        await executor.ExecuteShutdownCommandAsync(new ShutdownCommandPayload
        {
            CommandId = "sd2",
            Action = "cancel",
            DryRun = true
        });

        Assert.Null(executor.ShutdownRemainingSeconds);
        Assert.Contains(acks, a => a.CommandType == "CANCEL_SHUTDOWN" && a.CommandId == "sd2" && a.Success);
    }

    [Fact]
    public async Task ExecuteEmergencyAlert_SetsActiveAlertWithoutBlocking()
    {
        var ackTcs = new TaskCompletionSource<AckResponsePayload>(TaskCreationOptions.RunContinuationsAsynchronously);
        var executor = new RemoteControlExecutor("sim-may-01", "MAY-01", isSimulated: true, ack =>
        {
            if (ack.CommandType == "ALERT_READ")
            {
                ackTcs.TrySetResult(ack);
            }
            return Task.CompletedTask;
        });

        executor.ExecuteEmergencyAlert(new EmergencyAlertPayload
        {
            AlertId = "al1",
            Title = "THÔNG BÁO THI",
            Message = "Còn 5 phút",
            RequireAck = false
        });

        Assert.Equal("THÔNG BÁO THI", executor.ActiveAlertTitle);
        Assert.Equal("Còn 5 phút", executor.ActiveAlertMessage);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task RealAlertWithoutNativeUiFailsAsAlertReadAndDoesNotStartOverlay()
    {
        var ackTcs = new TaskCompletionSource<AckResponsePayload>(TaskCreationOptions.RunContinuationsAsynchronously);
        var executor = new RemoteControlExecutor(
            "real-01", "REAL-01", isSimulated: false,
            ack =>
            {
                ackTcs.TrySetResult(ack);
                return Task.CompletedTask;
            });

        RemoteControlExecutor.CommandDisposition disposition = executor.ExecuteEmergencyAlert(
            new EmergencyAlertPayload
            {
                AlertId = "real-alert",
                Title = "Native UI required",
                Message = "Not shown",
                RequireAck = true
            });

        Assert.Equal(RemoteControlExecutor.CommandDisposition.Rejected, disposition);
        Assert.Null(executor.ActiveAlertTitle);
        AckResponsePayload failure = await ackTcs.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal("ALERT_READ", failure.CommandType);
        Assert.False(failure.Success);
        Assert.Contains("unsupported-real-alert-ui", failure.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RealAlertFailureDuplicateStaysFailedAndDoesNotStartOverlay()
    {
        var acks = new List<AckResponsePayload>();
        var twoAcks = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var executor = new RemoteControlExecutor(
            "real-01", "REAL-01", isSimulated: false,
            ack =>
            {
                acks.Add(ack);
                if (acks.Count == 2) twoAcks.TrySetResult();
                return Task.CompletedTask;
            });

        var alert = new EmergencyAlertPayload
        {
            AlertId = "real-alert-duplicate",
            Title = "Native UI required",
            Message = "Not shown",
            RequireAck = true
        };
        executor.ExecuteEmergencyAlert(alert);
        executor.ExecuteEmergencyAlert(new EmergencyAlertPayload
        {
            AlertId = alert.AlertId,
            Title = alert.Title,
            Message = alert.Message,
            RequireAck = alert.RequireAck,
            Attempt = 1
        });

        await twoAcks.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(2, acks.Count);
        Assert.All(acks, ack => Assert.False(ack.Success));
        Assert.All(acks, ack => Assert.Contains("unsupported-real-alert-ui", ack.Detail, StringComparison.Ordinal));
        Assert.Null(executor.ActiveAlertTitle);
    }

    [Fact]
    public void AlertNoAckConflictAndCapacityDoNotEmitAlertRead()
    {
        var acks = new List<AckResponsePayload>();
        var executor = new RemoteControlExecutor(
            "sim-01", "SIM-01", isSimulated: true,
            ack => { acks.Add(ack); return Task.CompletedTask; },
            dedupCapacity: 1);

        executor.ExecuteEmergencyAlert(new EmergencyAlertPayload
        {
            AlertId = "alert-a", Title = "A", Message = "A", RequireAck = false
        });
        executor.ExecuteEmergencyAlert(new EmergencyAlertPayload
        {
            AlertId = "alert-a", Title = "B", Message = "B", RequireAck = false
        });
        executor.ExecuteEmergencyAlert(new EmergencyAlertPayload
        {
            AlertId = "alert-b", Title = "B", Message = "B", RequireAck = false
        });

        Assert.Empty(acks);
    }

    [Fact]
    public async Task Lock_DuplicateAfterNewerUnlock_DoesNotReapplyUntilRetentionExpires()
    {
        var clock = new FakeClock();
        var acks = new List<AckResponsePayload>();
        var executor = CreateExecutor(
            ack =>
            {
                acks.Add(ack);
                return Task.CompletedTask;
            },
            clock,
            retention: TimeSpan.FromMinutes(10));

        await executor.ExecuteLockCommandAsync(new LockInputPayload { CommandId = "lock-1", Locked = true });
        await executor.ExecuteLockCommandAsync(new LockInputPayload { CommandId = "lock-2", Locked = false });
        Assert.False(executor.IsLocked);
        Assert.Equal(2, acks.Count);

        // Duplicate lệnh khóa cũ sau lệnh mở khóa mới: không được áp lại khóa.
        await executor.ExecuteLockCommandAsync(new LockInputPayload { CommandId = "lock-1", Locked = true });
        Assert.False(executor.IsLocked);
        Assert.Equal(3, acks.Count);

        clock.Advance(TimeSpan.FromMinutes(10) + TimeSpan.FromSeconds(1));
        await executor.ExecuteLockCommandAsync(new LockInputPayload { CommandId = "lock-1", Locked = true });
        Assert.True(executor.IsLocked);
        Assert.Equal(4, acks.Count);
    }

    [Fact]
    public async Task Lock_SameIdDifferentPayload_IsRejectedWithoutChangingState()
    {
        var acks = new List<AckResponsePayload>();
        var executor = CreateExecutor(ack =>
        {
            acks.Add(ack);
            return Task.CompletedTask;
        });

        await executor.ExecuteLockCommandAsync(new LockInputPayload { CommandId = "lock-1", Locked = true });
        await executor.ExecuteLockCommandAsync(new LockInputPayload { CommandId = "lock-1", Locked = false });

        Assert.True(executor.IsLocked);
        Assert.Equal(2, acks.Count);
        Assert.True(acks[0].Success);
        Assert.False(acks[1].Success);
        Assert.Equal("UNLOCK", acks[1].CommandType);
    }

    [Fact]
    public async Task Shutdown_DuplicateWhileRunning_DoesNotRestartCountdown()
    {
        var clock = new FakeClock();
        var delay = new ManualDelay();
        var acks = new List<AckResponsePayload>();
        var executor = CreateExecutor(
            ack =>
            {
                acks.Add(ack);
                return Task.CompletedTask;
            },
            clock,
            delay: delay.DelayAsync);

        var shutdown = new ShutdownCommandPayload
        {
            CommandId = "sd-1",
            Action = "shutdown",
            DelaySeconds = 30,
            DryRun = true
        };

        await executor.ExecuteShutdownCommandAsync(shutdown);
        await delay.FirstStarted.WaitAsync(TimeSpan.FromSeconds(5));
        clock.Advance(TimeSpan.FromSeconds(10));

        await executor.ExecuteShutdownCommandAsync(shutdown);

        Assert.Equal(20, executor.ShutdownRemainingSeconds);
        Assert.Equal(1, acks.Count(a => a.CommandType == "SHUTDOWN"));
        Assert.Equal(1, delay.Count);

        await executor.ExecuteShutdownCommandAsync(new ShutdownCommandPayload
        {
            CommandId = "sd-2",
            Action = "cancel",
            DryRun = true
        });
        Assert.Null(executor.ShutdownRemainingSeconds);
    }

    [Fact]
    public async Task Shutdown_SameIdDifferentPayload_IsRejectedWithoutReplacingCountdown()
    {
        var clock = new FakeClock();
        var delay = new ManualDelay();
        var acks = new List<AckResponsePayload>();
        var executor = CreateExecutor(
            ack =>
            {
                acks.Add(ack);
                return Task.CompletedTask;
            },
            clock,
            delay: delay.DelayAsync);

        await executor.ExecuteShutdownCommandAsync(new ShutdownCommandPayload
        {
            CommandId = "sd-1",
            Action = "shutdown",
            DelaySeconds = 30,
            DryRun = true
        });
        await delay.FirstStarted.WaitAsync(TimeSpan.FromSeconds(5));
        clock.Advance(TimeSpan.FromSeconds(5));

        await executor.ExecuteShutdownCommandAsync(new ShutdownCommandPayload
        {
            CommandId = "sd-1",
            Action = "shutdown",
            DelaySeconds = 60,
            DryRun = true
        });

        Assert.Equal(25, executor.ShutdownRemainingSeconds);
        Assert.False(acks[^1].Success);
        Assert.Equal(1, delay.Count);

        await executor.ExecuteShutdownCommandAsync(new ShutdownCommandPayload
        {
            CommandId = "sd-2",
            Action = "cancel",
            DryRun = true
        });
    }

    [Fact]
    public async Task Shutdown_CancelThenDuplicateOriginal_DoesNotRestartOrClearNewCountdown()
    {
        var clock = new FakeClock();
        var delay = new ManualDelay();
        var executor = CreateExecutor(_ => Task.CompletedTask, clock, delay: delay.DelayAsync);

        await executor.ExecuteShutdownCommandAsync(new ShutdownCommandPayload
        {
            CommandId = "sd-1",
            Action = "shutdown",
            DelaySeconds = 30,
            DryRun = true
        });
        await delay.FirstStarted.WaitAsync(TimeSpan.FromSeconds(5));
        clock.Advance(TimeSpan.FromSeconds(3));

        await executor.ExecuteShutdownCommandAsync(new ShutdownCommandPayload
        {
            CommandId = "sd-2",
            Action = "cancel",
            DryRun = true
        });
        Assert.Null(executor.ShutdownRemainingSeconds);

        // Duplicate lệnh gốc sau khi huỷ: không được khởi động lại countdown.
        await executor.ExecuteShutdownCommandAsync(new ShutdownCommandPayload
        {
            CommandId = "sd-1",
            Action = "shutdown",
            DelaySeconds = 30,
            DryRun = true
        });
        Assert.Null(executor.ShutdownRemainingSeconds);
        Assert.Equal(1, delay.Count);

        // Lệnh mới khác ID vẫn chạy; duplicate cũ không được xoá target của lệnh mới.
        await executor.ExecuteShutdownCommandAsync(new ShutdownCommandPayload
        {
            CommandId = "sd-3",
            Action = "shutdown",
            DelaySeconds = 10,
            DryRun = true
        });
        await delay.WaitForCountAsync(2);
        Assert.Equal(10, executor.ShutdownRemainingSeconds);

        await executor.ExecuteShutdownCommandAsync(new ShutdownCommandPayload
        {
            CommandId = "sd-1",
            Action = "shutdown",
            DelaySeconds = 30,
            DryRun = true
        });
        Assert.Equal(10, executor.ShutdownRemainingSeconds);
        Assert.Equal(2, delay.Count);

        await executor.ExecuteShutdownCommandAsync(new ShutdownCommandPayload
        {
            CommandId = "sd-4",
            Action = "cancel",
            DryRun = true
        });
        Assert.Null(executor.ShutdownRemainingSeconds);
    }

    [Fact]
    public async Task Shutdown_DuplicateAfterCompletion_DoesNotStartNewCountdown()
    {
        var clock = new FakeClock();
        int delayCalls = 0;
        var completion = new TaskCompletionSource<AckResponsePayload>(TaskCreationOptions.RunContinuationsAsynchronously);
        var executor = CreateExecutor(
            ack =>
            {
                if (ack.CommandType == "SHUTDOWN_COMPLETED")
                {
                    completion.TrySetResult(ack);
                }

                return Task.CompletedTask;
            },
            clock,
            delay: (_, _) =>
            {
                Interlocked.Increment(ref delayCalls);
                return Task.CompletedTask;
            });

        var shutdown = new ShutdownCommandPayload
        {
            CommandId = "sd-1",
            Action = "shutdown",
            DelaySeconds = 30,
            DryRun = true
        };

        await executor.ExecuteShutdownCommandAsync(shutdown);
        await completion.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Null(executor.ShutdownRemainingSeconds);
        Assert.Equal(1, Volatile.Read(ref delayCalls));

        await executor.ExecuteShutdownCommandAsync(shutdown);
        Assert.Null(executor.ShutdownRemainingSeconds);
        Assert.Equal(1, Volatile.Read(ref delayCalls));
    }

    [Fact]
    public async Task Alert_DuplicateWhileRunningOrCompleted_DoesNotStartSecondTask()
    {
        var delay = new ManualDelay();
        var acks = new List<AckResponsePayload>();
        var read = new TaskCompletionSource<AckResponsePayload>(TaskCreationOptions.RunContinuationsAsynchronously);
        var executor = CreateExecutor(
            ack =>
            {
                acks.Add(ack);
                if (ack.CommandType == "ALERT_READ" && ack.Success)
                {
                    read.TrySetResult(ack);
                }

                return Task.CompletedTask;
            },
            delay: delay.DelayAsync);

        var alert = new EmergencyAlertPayload
        {
            AlertId = "al-1",
            Title = "THÔNG BÁO THI",
            Message = "Còn 5 phút",
            RequireAck = true
        };

        executor.ExecuteEmergencyAlert(alert);
        await delay.FirstStarted.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("THÔNG BÁO THI", executor.ActiveAlertTitle);

        executor.ExecuteEmergencyAlert(alert);
        Assert.Equal(1, delay.Count);
        Assert.Empty(acks);
        Assert.Equal("THÔNG BÁO THI", executor.ActiveAlertTitle);

        delay.Release(0);
        var readAck = await read.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("al-1", readAck.CommandId);
        Assert.Null(executor.ActiveAlertTitle);
        Assert.Single(acks);

        executor.ExecuteEmergencyAlert(alert);
        Assert.Equal(1, delay.Count);
        Assert.Equal(2, acks.Count);
    }

    [Fact]
    public async Task Alert_SameIdDifferentPayload_IsRejectedWithoutReplacingPopup()
    {
        var delay = new ManualDelay();
        var rejection = new TaskCompletionSource<AckResponsePayload>(TaskCreationOptions.RunContinuationsAsynchronously);
        var read = new TaskCompletionSource<AckResponsePayload>(TaskCreationOptions.RunContinuationsAsynchronously);
        var executor = CreateExecutor(
            ack =>
            {
                if (!ack.Success)
                {
                    rejection.TrySetResult(ack);
                }
                else if (ack.CommandType == "ALERT_READ")
                {
                    read.TrySetResult(ack);
                }

                return Task.CompletedTask;
            },
            delay: delay.DelayAsync);

        executor.ExecuteEmergencyAlert(new EmergencyAlertPayload
        {
            AlertId = "al-1",
            Title = "Nội dung gốc",
            Message = "M",
            RequireAck = true
        });
        await delay.FirstStarted.WaitAsync(TimeSpan.FromSeconds(5));

        executor.ExecuteEmergencyAlert(new EmergencyAlertPayload
        {
            AlertId = "al-1",
            Title = "Nội dung khác",
            Message = "M",
            RequireAck = true
        });

        var rejected = await rejection.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("ALERT_READ", rejected.CommandType);
        Assert.Equal(1, delay.Count);
        Assert.Equal("Nội dung gốc", executor.ActiveAlertTitle);

        delay.Release(0);
        await read.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, delay.Count);
    }

    [Fact]
    public async Task Capacity_ActiveEntryIsNotEvictedAndNewCommandIsRejected()
    {
        var clock = new FakeClock();
        var delay = new ManualDelay();
        var acks = new List<AckResponsePayload>();
        var executor = CreateExecutor(
            ack =>
            {
                acks.Add(ack);
                return Task.CompletedTask;
            },
            clock,
            capacity: 1,
            delay: delay.DelayAsync);

        var shutdown = new ShutdownCommandPayload
        {
            CommandId = "sd-1",
            Action = "shutdown",
            DelaySeconds = 30,
            DryRun = true
        };

        await executor.ExecuteShutdownCommandAsync(shutdown);
        await delay.FirstStarted.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(30, executor.ShutdownRemainingSeconds);

        await executor.ExecuteLockCommandAsync(new LockInputPayload { CommandId = "lock-1", Locked = true });
        Assert.False(executor.IsLocked);
        Assert.False(acks[^1].Success);
        Assert.Equal("LOCK", acks[^1].CommandType);

        // Entry đang chạy vẫn còn nguyên: duplicate của nó không được chạy lại.
        await executor.ExecuteShutdownCommandAsync(shutdown);
        Assert.Equal(30, executor.ShutdownRemainingSeconds);
        Assert.Equal(1, delay.Count);

        // Sổ đầy vì entry đang chạy: lệnh mới kể cả cancel cũng bị từ chối có kiểm soát,
        // không gửi Success=true và không đẩy entry đang chạy ra.
        await executor.ExecuteShutdownCommandAsync(new ShutdownCommandPayload
        {
            CommandId = "sd-2",
            Action = "cancel",
            DryRun = true
        });
        Assert.Equal(30, executor.ShutdownRemainingSeconds);
        Assert.False(acks[^1].Success);
        Assert.Equal("CANCEL_SHUTDOWN", acks[^1].CommandType);
    }

    [Fact]
    public async Task AckCallbackFailure_DoesNotForgetExecutedShutdownOrStopCountdown()
    {
        var clock = new FakeClock();
        var delay = new ManualDelay();
        var executor = CreateExecutor(
            _ => throw new InvalidOperationException("ACK transport down"),
            clock,
            delay: delay.DelayAsync);

        var shutdown = new ShutdownCommandPayload
        {
            CommandId = "sd-1",
            Action = "shutdown",
            DelaySeconds = 30,
            DryRun = true
        };

        await executor.ExecuteShutdownCommandAsync(shutdown);
        await delay.FirstStarted.WaitAsync(TimeSpan.FromSeconds(5));
        clock.Advance(TimeSpan.FromSeconds(10));

        await executor.ExecuteShutdownCommandAsync(shutdown);
        Assert.Equal(20, executor.ShutdownRemainingSeconds);
        Assert.Equal(1, delay.Count);

        await executor.ExecuteShutdownCommandAsync(new ShutdownCommandPayload
        {
            CommandId = "sd-2",
            Action = "cancel",
            DryRun = true
        });
        Assert.Null(executor.ShutdownRemainingSeconds);
    }

    /// <summary>
    /// P2d2/T1: ACK phải echo đúng attempt của lệnh (Server đối chiếu theo số lần gửi) và LOCK/UNLOCK
    /// phải mang ảnh chụp trạng thái khóa tại thời điểm ACK. Đi qua executor thật, không dựng ACK tay.
    /// </summary>
    [Fact]
    public async Task Lock_AckEchoesAttemptAndCurrentLockSnapshot()
    {
        var acks = new List<AckResponsePayload>();
        var executor = CreateExecutor(ack =>
        {
            acks.Add(ack);
            return Task.CompletedTask;
        });

        await executor.ExecuteLockCommandAsync(new LockInputPayload
        {
            CommandId = "lock-attempt",
            Locked = true,
            Attempt = 3
        });
        Assert.Equal(3, acks[^1].Attempt);
        Assert.Equal("LOCK", acks[^1].CommandType);
        Assert.True(acks[^1].CurrentLocked);

        await executor.ExecuteLockCommandAsync(new LockInputPayload
        {
            CommandId = "unlock-attempt",
            Locked = false,
            Attempt = 4
        });
        Assert.Equal(4, acks[^1].Attempt);
        Assert.Equal("UNLOCK", acks[^1].CommandType);
        Assert.False(acks[^1].CurrentLocked);
    }

    [Fact]
    public async Task ShutdownAndCancel_AckEchoesAttempt()
    {
        var clock = new FakeClock();
        var delay = new ManualDelay();
        var acks = new List<AckResponsePayload>();
        var executor = CreateExecutor(
            ack =>
            {
                acks.Add(ack);
                return Task.CompletedTask;
            },
            clock,
            delay: delay.DelayAsync);

        await executor.ExecuteShutdownCommandAsync(new ShutdownCommandPayload
        {
            CommandId = "sd-attempt",
            Action = "shutdown",
            DelaySeconds = 30,
            DryRun = true,
            Attempt = 5
        });
        await delay.FirstStarted.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(5, acks[^1].Attempt);
        Assert.Equal("SHUTDOWN", acks[^1].CommandType);
        Assert.Null(acks[^1].CurrentLocked);

        await executor.ExecuteShutdownCommandAsync(new ShutdownCommandPayload
        {
            CommandId = "sd-cancel-attempt",
            Action = "cancel",
            DryRun = true,
            Attempt = 6
        });
        Assert.Equal(6, acks[^1].Attempt);
        Assert.Equal("CANCEL_SHUTDOWN", acks[^1].CommandType);
    }

    [Fact]
    public async Task Alert_AckEchoesAttempt()
    {
        var delay = new ManualDelay();
        var read = new TaskCompletionSource<AckResponsePayload>(TaskCreationOptions.RunContinuationsAsynchronously);
        var executor = CreateExecutor(
            ack =>
            {
                if (ack.CommandType == "ALERT_READ")
                {
                    read.TrySetResult(ack);
                }

                return Task.CompletedTask;
            },
            delay: delay.DelayAsync);

        executor.ExecuteEmergencyAlert(new EmergencyAlertPayload
        {
            AlertId = "al-attempt",
            Title = "T",
            Message = "M",
            RequireAck = true,
            Attempt = 7
        });

        await delay.FirstStarted.WaitAsync(TimeSpan.FromSeconds(5));
        delay.Release(0);

        AckResponsePayload ack = await read.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(7, ack.Attempt);
        Assert.Null(ack.CurrentLocked);
    }

    [Fact]
    public async Task Lock_DuplicateAfterFailSafe_ReturnsCurrentSnapshotWithoutRelocking()
    {
        bool locked = false;
        var acks = new List<AckResponsePayload>();
        var executor = new RemoteControlExecutor(
            "sim", "SIM", true,
            ack => { acks.Add(ack); return Task.CompletedTask; },
            onLockApplied: cmd => locked = cmd.Locked,
            isLockedProvider: () => locked);

        await executor.ExecuteLockCommandAsync(new LockInputPayload
        {
            CommandId = "retry-lock", Locked = true, Attempt = 0
        });
        locked = false; // authoritative fail-safe snapshot changed after the original success

        await executor.ExecuteLockCommandAsync(new LockInputPayload
        {
            CommandId = "retry-lock", Locked = true, Attempt = 1
        });

        Assert.False(locked);
        Assert.Equal(2, acks.Count);
        Assert.False(acks[^1].Success);
        Assert.False(acks[^1].CurrentLocked);
        Assert.Equal(1, acks[^1].Attempt);
    }

    [Fact]
    public async Task DuplicateStaleAttempt_DoesNotRelabelNewerReply()
    {
        var acks = new List<AckResponsePayload>();
        var executor = CreateExecutor(ack =>
        {
            acks.Add(ack);
            return Task.CompletedTask;
        });

        await executor.ExecuteLockCommandAsync(new LockInputPayload
        {
            CommandId = "attempt-order", Locked = true, Attempt = 2
        });
        await executor.ExecuteLockCommandAsync(new LockInputPayload
        {
            CommandId = "attempt-order", Locked = true, Attempt = 1
        });

        Assert.Equal(2, acks[^1].Attempt);
        Assert.True(acks[^1].CurrentLocked);
    }

    [Fact]
    public async Task InvalidQuanLyPhongMaytiveAttempt_IsRejectedBeforeLockAndCarriesSnapshot()
    {
        var acks = new List<AckResponsePayload>();
        var executor = CreateExecutor(ack =>
        {
            acks.Add(ack);
            return Task.CompletedTask;
        });

        RemoteControlExecutor.CommandDisposition result = await executor.ExecuteLockCommandAsync(
            new LockInputPayload { CommandId = "phongmaytive", Locked = true, Attempt = -1 });

        Assert.Equal(RemoteControlExecutor.CommandDisposition.Rejected, result);
        Assert.False(executor.IsLocked);
        Assert.Single(acks);
        Assert.False(acks[0].Success);
        Assert.False(acks[0].CurrentLocked);
        Assert.Equal(0, acks[0].Attempt);
    }

    [Fact]
    public async Task Alert_DuplicateRunningUsesNewestAttemptOnce()
    {
        var delay = new ManualDelay();
        var acks = new List<AckResponsePayload>();
        var completed = new TaskCompletionSource<AckResponsePayload>(TaskCreationOptions.RunContinuationsAsynchronously);
        var executor = CreateExecutor(
            ack => { acks.Add(ack); completed.TrySetResult(ack); return Task.CompletedTask; },
            delay: delay.DelayAsync);

        executor.ExecuteEmergencyAlert(new EmergencyAlertPayload
        {
            AlertId = "alert-attempt-order", Title = "T", Message = "M", Attempt = 2, RequireAck = true
        });
        await delay.FirstStarted.WaitAsync(TimeSpan.FromSeconds(5));
        executor.ExecuteEmergencyAlert(new EmergencyAlertPayload
        {
            AlertId = "alert-attempt-order", Title = "T", Message = "M", Attempt = 1, RequireAck = true
        });
        delay.Release(0);

        AckResponsePayload reply = await completed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Single(acks);
        Assert.Equal(2, reply.Attempt);
    }

    [Fact]
    public async Task Alert_SameAttemptFromOldSessionCannotReclaimNewOwner()
    {
        var delay = new ManualDelay();
        var oldAcks = new List<AckResponsePayload>();
        var newAcks = new List<AckResponsePayload>();
        var ackObserved = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Func<AckResponsePayload, Task> oldCallback = ack =>
        {
            oldAcks.Add(ack);
            ackObserved.TrySetResult();
            return Task.CompletedTask;
        };
        Func<AckResponsePayload, Task> newCallback = ack =>
        {
            newAcks.Add(ack);
            ackObserved.TrySetResult();
            return Task.CompletedTask;
        };
        Func<AckResponsePayload, Task> currentCallback = oldCallback;
        long currentGeneration = 1;
        var executor = new RemoteControlExecutor(
            "sim", "SIM", true, oldCallback,
            delayAsync: delay.DelayAsync,
            ackCallbackProvider: () => currentCallback,
            ackOwnerGenerationProvider: () => currentGeneration);

        executor.ExecuteEmergencyAlert(new EmergencyAlertPayload
        {
            AlertId = "owner-handoff",
            Title = "T",
            Message = "M",
            RequireAck = true,
            Attempt = 2
        });
        await delay.FirstStarted.WaitAsync(TimeSpan.FromSeconds(5));

        currentCallback = newCallback;
        currentGeneration = 2;
        executor.ExecuteEmergencyAlert(new EmergencyAlertPayload
        {
            AlertId = "owner-handoff",
            Title = "T",
            Message = "M",
            RequireAck = true,
            Attempt = 0
        });

        // Same new session with a lower attempt must not downgrade the ACK snapshot.
        executor.ExecuteEmergencyAlert(new EmergencyAlertPayload
        {
            AlertId = "owner-handoff",
            Title = "T",
            Message = "M",
            RequireAck = true,
            Attempt = 1
        });

        // Packet from the old session arrives after handoff with a higher attempt: generation wins.
        currentCallback = oldCallback;
        currentGeneration = 1;
        executor.ExecuteEmergencyAlert(new EmergencyAlertPayload
        {
            AlertId = "owner-handoff",
            Title = "T",
            Message = "M",
            RequireAck = true,
            Attempt = 99
        });

        delay.Release(0);
        await ackObserved.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Empty(oldAcks);
        Assert.Equal(2, Assert.Single(newAcks).Attempt);
    }

    private static RemoteControlExecutor CreateExecutor(
        Func<AckResponsePayload, Task> ack,
        FakeClock? clock = null,
        int capacity = RemoteControlExecutor.DefaultDedupCapacity,
        TimeSpan? retention = null,
        Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        Func<DateTimeOffset>? now = clock is null ? null : () => clock.Now;
        return new RemoteControlExecutor(
            "sim-may-01",
            "MAY-01",
            isSimulated: true,
            ack,
            now,
            capacity,
            retention,
            delay);
    }

    private sealed class CountingInputLockAdapter : IInputLockAdapter
    {
        public int SetLockedCalls { get; private set; }

        public InputLockResult SetLocked(bool locked)
        {
            SetLockedCalls++;
            return InputLockResult.Success;
        }
    }

    private sealed class FakeClock
    {
        private readonly object _gate = new();
        private DateTimeOffset _now = new(2026, 12, 7, 0, 0, 0, TimeSpan.Zero);

        public DateTimeOffset Now
        {
            get
            {
                lock (_gate)
                {
                    return _now;
                }
            }
        }

        public void Advance(TimeSpan delta)
        {
            lock (_gate)
            {
                _now += delta;
            }
        }
    }

    private sealed class ManualDelay
    {
        private readonly object _gate = new();
        private readonly List<TaskCompletionSource<bool>> _pending = new();
        private readonly TaskCompletionSource<bool> _firstStarted =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task FirstStarted => _firstStarted.Task;

        public int Count
        {
            get
            {
                lock (_gate)
                {
                    return _pending.Count;
                }
            }
        }

        public Task DelayAsync(TimeSpan _, CancellationToken ct)
        {
            var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (_gate)
            {
                _pending.Add(tcs);
            }

            _firstStarted.TrySetResult(true);
            if (ct.CanBeCanceled)
            {
                ct.Register(() => tcs.TrySetCanceled(ct));
            }

            return tcs.Task;
        }

        public void Release(int index)
        {
            TaskCompletionSource<bool> tcs;
            lock (_gate)
            {
                tcs = _pending[index];
            }

            tcs.TrySetResult(true);
        }

        public async Task WaitForCountAsync(int expected)
        {
            DateTimeOffset deadline = DateTimeOffset.UtcNow.AddSeconds(5);
            while (Count < expected)
            {
                if (DateTimeOffset.UtcNow >= deadline)
                {
                    throw new TimeoutException($"Chỉ thấy {Count}/{expected} lần gọi delay.");
                }

                await Task.Delay(10);
            }
        }
    }
}
