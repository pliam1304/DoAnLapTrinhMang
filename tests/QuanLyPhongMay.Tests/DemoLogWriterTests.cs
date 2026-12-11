using QuanLyPhongMay.Server.State;

namespace QuanLyPhongMay.Tests;

public sealed class DemoLogWriterTests
{
    [Fact]
    public async Task DrainsOnStopRoutesGroupsAndDoesNotExportAckDetails()
    {
        string directory = Path.Combine(Path.GetTempPath(), "phongmay-log-test-" + Guid.NewGuid().ToString("N"));
        using var writer = new DemoLogWriter(directory);
        try
        {
            await writer.StartAsync(CancellationToken.None);
            writer.Write("HEARTBEAT", "PING\nforged\u001b[31m");
            var telemetry = new TelemetryService(writer);
            telemetry.AddLog("ACK-FAIL", "secret-peer-detail");
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await writer.StopAsync(timeout.Token);
            string[] heartbeat = File.ReadAllLines(Path.Combine(directory, "heartbeat.log"));
            Assert.Single(heartbeat);
            Assert.DoesNotContain('\u001b', heartbeat[0]);
            Assert.Contains("PING forged", heartbeat[0]);
            string command = File.ReadAllText(Path.Combine(directory, "commands.log"));
            Assert.Contains("ACK-FAIL", command);
            Assert.DoesNotContain("secret-peer-detail", command);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }
}
