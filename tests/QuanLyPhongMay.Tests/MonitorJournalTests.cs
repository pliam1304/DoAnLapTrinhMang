using QuanLyPhongMay.Common.Models;
using QuanLyPhongMay.Server.State;

namespace QuanLyPhongMay.Tests;

public sealed class MonitorJournalTests
{
    [Fact]
    public async Task SwitchingModeClosesIntervalsAndRejectsLateReports()
    {
        string path = Path.GetTempFileName();
        try
        {
            var journal = new MonitorJournal("test", path);
            Guid id = Guid.Empty;
            Task<bool> Send(MonitorCommand command)
            {
                id = command.Id;
                return Task.FromResult(true);
            }
            await journal.ChangeAsync("history", Send);
            var report = new MonitorReport(id, new("application", "Code", DateTimeOffset.UtcNow.AddMinutes(-5)));
            journal.Accept(report);
            await journal.ChangeAsync("files", Send);
            journal.Accept(report);
            var events = journal.Snapshot().Events;
            Assert.Equal(3, events.Length);
            Assert.NotNull(events[1].End);
            Assert.Equal(3, File.ReadLines(path).Count());
            journal.Accept(new(id, new("status", "unavailable", DateTimeOffset.UtcNow)));
            Assert.Equal("off", journal.Snapshot().Mode);
            Assert.False(await journal.ChangeAsync("live", _ => Task.FromResult(false)));
            Assert.Equal("off", journal.Snapshot().Mode);
        }
        finally { File.Delete(path); }
    }
}
