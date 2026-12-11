using QuanLyPhongMay.Agent.Simulator;
using QuanLyPhongMay.Server.State;
using QuanLyPhongMay.Server.Bridge;
using static QuanLyPhongMay.Tests.TcpTestHarness;

namespace QuanLyPhongMay.Tests;

/// <summary>
/// Characterization evidence for report readiness. These tests intentionally document
/// that the local demo path can connect without exercising UDP discovery.
/// </summary>
public sealed class ReportReadinessRegressionTests
{
    [Fact]
    public void SimulatorClamp_MatchesThirtyMachineRoomTarget()
    {
        Assert.Equal(30, LabSimulatorService.MaxSimulatedAgents);
        Assert.Equal(0, LabSimulatorService.ClampSimulatedCount(-1));
        Assert.Equal(30, LabSimulatorService.ClampSimulatedCount(30));
        Assert.Equal(30, LabSimulatorService.ClampSimulatedCount(31));
    }
    [Fact]
    public async Task SimulatedAgent_ConnectsWithoutUdpDiscoveryBecauseLoopbackTargetIsPreseeded()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new QuanLyPhongMay.Server.State.TelemetryService();
        var (server, tcpPort) = await StartServerAsync(registry, telemetry);
        var agent = WorkstationAgentInstance.CreateSimulatedWorkstation(
            index: 1,
            udpPort: 0,
            tcpPort: tcpPort);

        try
        {
            agent.Start();
            await WaitUntilAsync(
                () => registry.GetById(agent.ClientId)?.IsTcpConnected == true,
                "Agent kết nối TCP trực tiếp dù không có UdpDiscoveryService");

            Assert.True(agent.IsSimulated);
        }
        finally
        {
            await agent.DisposeAsync();
            await StopServerAsync(server);
        }
    }
}
