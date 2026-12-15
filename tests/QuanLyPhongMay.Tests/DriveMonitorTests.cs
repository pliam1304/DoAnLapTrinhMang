using System.Threading.Channels;
using QuanLyPhongMay.Agent.Control;
using QuanLyPhongMay.Common.Models;

namespace QuanLyPhongMay.Tests;

public sealed class DriveMonitorTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Z:\\")]
    [InlineData(@"Z:\Course")]
    [InlineData(@"\\Server\Share")]
    [InlineData(@"Course\..\Other")]
    [InlineData(@"Course\.\Other")]
    [InlineData(@"Course\")]
    [InlineData("Course/file:stream")]
    public void RejectsPathsOutsideConfiguredClassroomFolder(string? value)
    {
        Assert.False(DriveMonitor.TryGetFolderParts(value, out _));
    }

    [Fact]
    public void AcceptsNestedRelativeFolder()
    {
        Assert.True(DriveMonitor.TryGetFolderParts(@"Mạng máy tính\Bài tập", out string[] parts));
        Assert.Equal(new[] { "Mạng máy tính", "Bài tập" }, parts);
    }

    [Fact]
    public async Task ReportsOnlyDirectChildNamesWhileFilesModeIsActive()
    {
        string folder = Directory.CreateTempSubdirectory("drive-monitor-").FullName;
        var reports = Channel.CreateUnbounded<MonitorEvent>();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try
        {
            string child = Directory.CreateDirectory(Path.Combine(folder, "Nested")).FullName;
            using var monitor = new DriveMonitor(item => reports.Writer.TryWrite(item), () => folder);
            monitor.Configure("files");
            MonitorEvent status = await reports.Reader.ReadAsync(timeout.Token);
            Assert.Equal(("status", "active"), (status.Kind, status.Name));

            File.WriteAllText(Path.Combine(child, "Outside.txt"), "ignored");
            File.WriteAllText(Path.Combine(folder, "Exercise.txt"), "contents");
            MonitorEvent change = await reports.Reader.ReadAsync(timeout.Token);
            Assert.Equal(("file", "Exercise.txt"), (change.Kind, change.Name));
            Assert.Contains(change.Detail, new[] { "created", "changed" });

            monitor.Configure("live");
            status = await reports.Reader.ReadAsync(timeout.Token);
            Assert.Equal(("status", "stopped"), (status.Kind, status.Name));
            File.WriteAllText(Path.Combine(folder, "AfterStop.txt"), "ignored");
            await Task.Delay(500, timeout.Token);
            Assert.False(reports.Reader.TryRead(out _));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task ReportsUnavailableWhenFolderIsNotEnabled()
    {
        var reports = Channel.CreateUnbounded<MonitorEvent>();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var monitor = new DriveMonitor(item => reports.Writer.TryWrite(item), () => null);
        monitor.Configure("files");
        MonitorEvent status = await reports.Reader.ReadAsync(timeout.Token);
        Assert.Equal(("status", "unavailable"), (status.Kind, status.Name));
        Assert.Contains("PHONGMAY_CLASSROOM_Z_FOLDER", status.Detail);
    }

    [Fact]
    public async Task ReportsAccessDeniedWithoutDisclosingPath()
    {
        var reports = Channel.CreateUnbounded<MonitorEvent>();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var monitor = new DriveMonitor(item => reports.Writer.TryWrite(item),
            () => throw new UnauthorizedAccessException("private-path"));
        monitor.Configure("files");
        var status = await reports.Reader.ReadAsync(timeout.Token);
        Assert.Equal("unavailable", status.Name);
        Assert.Contains("quyền", status.Detail);
        Assert.DoesNotContain("private-path", status.Detail);
    }
}
