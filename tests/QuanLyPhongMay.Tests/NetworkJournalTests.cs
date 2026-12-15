using QuanLyPhongMay.Common.Protocol;
using QuanLyPhongMay.Server.State;

namespace QuanLyPhongMay.Tests;

public sealed class NetworkJournalTests
{
    [Fact]
    public async Task MeasuresActualFrameAndDoesNotExposePayload()
    {
        var journal = new NetworkJournal();
        var frame = PacketEnvelope.FromJson(PacketType.CmdLockInput, new { locked = true, message = "secret-content" });
        using var bytes = new MemoryStream();
        await PacketFramer.WriteFrameAsync(bytes, frame.Type, frame.Payload);
        journal.Tcp("TX", "pc", frame, "Khóa", "abc");
        journal.Udp("TX", "broadcast", "DISCOVER", 43, "");
        var rows = journal.Read();
        Assert.Equal(344L, rows[0].Bits);
        Assert.Equal(bytes.Length * 8, rows[1].Bits);
        Assert.Equal((byte?)3, rows[1].Code);
        Assert.DoesNotContain("secret-content", System.Text.Json.JsonSerializer.Serialize(rows));
    }

    [Fact]
    public void BackgroundFramesCannotEvictCommandAndReply()
    {
        var journal = new NetworkJournal();
        journal.Tcp("TX", "pc", new(PacketType.CmdLockInput, []), "Khóa", "abc");
        journal.Tcp("RX", "pc", new(PacketType.Ack, []), "OK", "abc");
        for (int i = 0; i < 500; i++)
        {
            journal.Tcp("RX", "pc", new(PacketType.ScreenFrame, []));
            journal.Udp("TX", "broadcast", "DISCOVER", 1, "");
        }
        var rows = journal.Read();
        Assert.Equal(258, rows.Length);
        Assert.Equal("abc", rows[^1].CommandId);
        Assert.Equal("Ack", rows[^2].Kind);
        Assert.Single(journal.Read(rows[1].Id));
    }
}
