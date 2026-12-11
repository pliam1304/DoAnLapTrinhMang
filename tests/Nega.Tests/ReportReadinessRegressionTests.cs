using Nega.Agent.Simulator;
using Nega.Server.State;
using static Nega.Tests.TcpTestHarness;

namespace Nega.Tests;

/// <summary>
/// Characterization evidence for report readiness. These tests intentionally document
/// that the local demo path can connect without exercising UDP discovery.
/// </summary>
public sealed class ReportReadinessRegressionTests
{
    [Fact]
    public async Task SimulatedAgent_ConnectsWithoutUdpDiscoveryBecauseLoopbackTargetIsPreseeded()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new Nega.Server.State.TelemetryService();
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
