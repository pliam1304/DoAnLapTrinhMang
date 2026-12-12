using QuanLyPhongMay.Common.Protocol;

namespace QuanLyPhongMay.Tests;

public sealed class ClassroomFileTests
{
    [Fact]
    public void PacketRoundTripsUnicodeNameAndBinaryContent()
    {
        byte[] data = [0, 0xAA, 0x55, 0xFF];
        PacketEnvelope packet = ClassroomFile.Encode("Bài nộp.pdf", data);

        Assert.Equal(PacketType.ClassroomFile, packet.Type);
        Assert.True(ClassroomFile.TryDecode(packet.Payload, out string name, out var content));
        Assert.Equal("Bài nộp.pdf", name);
        Assert.Equal(data, content.ToArray());
    }

    [Theory]
    [InlineData("../file")]
    [InlineData("..\\file")]
    [InlineData("C:file")]
    [InlineData("file. ")]
    [InlineData(".")]
    public void RejectsUnsafeNamesInReceivedPackets(string name)
    {
        byte[] packet = ClassroomFile.Encode(new string('s', name.Length), []).Payload;
        System.Text.Encoding.UTF8.GetBytes(name).CopyTo(packet, sizeof(ushort));

        Assert.False(ClassroomFile.IsSafeName(name));
        Assert.False(ClassroomFile.TryDecode(packet, out _, out _));
    }

    [Fact]
    public void RejectsMalformedOrOversizePackets()
    {
        Assert.False(ClassroomFile.TryDecode([0, 2, 0x61], out _, out _));
        Assert.False(ClassroomFile.TryDecode([0, 1, 0xFF], out _, out _));

        byte[] oversized = new byte[3 + ClassroomFile.MaxBytes + 1];
        oversized[1] = 1;
        oversized[2] = 0x61;
        Assert.False(ClassroomFile.TryDecode(oversized, out _, out _));
    }

    [Fact]
    public async Task SavingSameNamePreservesBothFiles()
    {
        string folder = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            string first = await ClassroomFile.SaveAsync(folder, "report.txt", new byte[] { 1 }, default);
            string second = await ClassroomFile.SaveAsync(folder, "report.txt", new byte[] { 2 }, default);

            Assert.NotEqual(first, second);
            Assert.Equal(new byte[] { 1 }, File.ReadAllBytes(first));
            Assert.Equal(new byte[] { 2 }, File.ReadAllBytes(second));
            Assert.Empty(Directory.EnumerateFiles(folder, "*.part"));
        }
        finally
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
    }
}
