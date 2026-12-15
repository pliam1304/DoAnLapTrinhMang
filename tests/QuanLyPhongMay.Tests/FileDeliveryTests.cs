using QuanLyPhongMay.Agent.Control;
using QuanLyPhongMay.Common.Protocol;

namespace QuanLyPhongMay.Tests;

public class FileDeliveryTests
{
    [Theory]
    [InlineData(FileDestination.Inbox)]
    [InlineData(FileDestination.ZRoot)]
    [InlineData(FileDestination.Classroom)]
    public void TransferRoundTrip(FileDestination destination)
    {
        var id = Guid.NewGuid();
        var frame = FileDelivery.Encode(id, destination, ClassroomFile.Encode("Đề 01.txt", [0, 1, 255]));
        Assert.True(FileDelivery.TryDecode(frame.Payload, out var actual, out var folder, out var name, out var data));
        Assert.Equal(destination, folder);
        Assert.Equal(id, actual);
        Assert.Equal("Đề 01.txt", name);
        Assert.Equal(new byte[] { 0, 1, 255 }, data.ToArray());
        frame.Payload[16] = 255;
        Assert.False(FileDelivery.TryDecode(frame.Payload, out _, out _, out _, out _));
        Assert.False(FileDelivery.TryDecode(frame.Payload[..16], out _, out _, out _, out _));
    }

    [Fact]
    public async Task MissingDriveNeverFallsBackToInbox()
    {
        if (OperatingSystem.IsWindows()) return;
        foreach (var destination in new[] { FileDestination.ZRoot, FileDestination.Classroom })
            Assert.Equal(FileSaveResult.Unavailable, await FileReceiver.SaveAsync(destination, "sample.txt", new byte[] { 1 }, default));
    }
}
