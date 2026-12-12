using QuanLyPhongMay.Common.Models;
using QuanLyPhongMay.Common.Protocol;
using QuanLyPhongMay.Server.State;

namespace QuanLyPhongMay.Tests;

public sealed class ScreenMonitoringTests
{
    [Fact]
    public async Task Focus_SwitchesRoomModes_AndReturnsToGrid()
    {
        var registry = new WorkstationRegistry();
        var (server, port) = await TcpTestHarness.StartServerAsync(registry, new TelemetryService());
        try
        {
            await using var first = await Peer.ConnectAsync(port);
            await using var second = await Peer.ConnectAsync(port);
            await first.SendHandshakeAsync("first");
            await second.SendHandshakeAsync("second");
            await TcpTestHarness.WaitUntilAsync(
                () => registry.GetById("first") is not null && registry.GetById("second") is not null,
                "hai máy trạm đăng ký");

            var focus = await server.TryStartScreenFocusAsync("first", CancellationToken.None);
            Assert.NotNull(focus);
            Assert.Equal(18, (await ReadConfigAsync(first)).Fps);
            Assert.Equal(0, (await ReadConfigAsync(second)).Fps);
            Assert.Null(await server.TryStartScreenFocusAsync("second", CancellationToken.None));

            await using var joinedDuringFocus = await Peer.ConnectAsync(port);
            await joinedDuringFocus.SendHandshakeAsync("third");
            Assert.Equal(0, (await ReadConfigAsync(joinedDuringFocus)).Fps);

            await server.StopScreenFocusAsync(focus);
            Assert.Equal(1, (await ReadConfigAsync(first)).Fps);
            Assert.Equal(1, (await ReadConfigAsync(second)).Fps);
            Assert.Equal(1, (await ReadConfigAsync(joinedDuringFocus)).Fps);
        }
        finally
        {
            await TcpTestHarness.StopServerAsync(server);
        }
    }

    private static async Task<StreamConfigPayload> ReadConfigAsync(Peer peer)
    {
        var packet = await peer.ReadUntilTypeAsync(PacketType.CmdStreamConfig, TcpTestHarness.WaitTimeout);
        Assert.NotNull(packet);
        return Assert.IsType<StreamConfigPayload>(packet.DeserializeJson<StreamConfigPayload>());
    }
}
