using QuanLyPhongMay.Agent.Simulator;
using QuanLyPhongMay.Common.Security;

namespace QuanLyPhongMay.Agent;

public static class Program
{
    private static async Task ReadClassroomFileCommandsAsync(WorkstationAgentInstance agent, CancellationToken ct)
    {
        const string command = "nop-tep ";
        Console.WriteLine("[Tệp lớp học] Để nộp tệp (tối đa 5 MiB), nhập nop-tep rồi đến đường dẫn của một tệp.");
        while (!ct.IsCancellationRequested && Console.ReadLine() is string line)
        {
            if (!line.StartsWith(command, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            try
            {
                string path = line[command.Length..].Trim().Trim('"');
                bool sent = await agent.SubmitClassroomFileAsync(path, ct);
                Console.WriteLine(sent
                    ? "[Tệp lớp học] Đã truyền tệp tới kết nối máy chủ."
                    : "[Tệp lớp học] Chưa thể gửi tệp. Hãy kiểm tra kết nối.");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                Console.WriteLine($"[Tệp lớp học] Không thể gửi tệp: {ex.Message}");
            }
        }
    }

    public static async Task Main(string[] args)
    {
        var cfg = QuanLyPhongMayRuntimeConfig.Current;
        int simulatedCount = 0;
        int udpPort = cfg.UdpPort;
        int tcpPort = cfg.TcpPort;
        string? manualServerIp = null;
        string? customHostname = null;
        string? customClientIp = null;

        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--simulate" && i + 1 < args.Length && int.TryParse(args[i + 1], out int count))
            {
                simulatedCount = Math.Clamp(count, 1, 30);
                i++;
            }
            else if (args[i] == "--server" && i + 1 < args.Length)
            {
                manualServerIp = args[i + 1].Trim();
                i++;
            }
            else if (args[i] == "--name" && i + 1 < args.Length)
            {
                customHostname = args[i + 1].Trim();
                i++;
            }
            else if (args[i] == "--ip" && i + 1 < args.Length)
            {
                customClientIp = args[i + 1].Trim();
                i++;
            }
        }

        SecurityStartupLoader.ValidateManualAgentTarget(cfg.SecurityProfile, manualServerIp);

        var instances = new List<WorkstationAgentInstance>();
        if (simulatedCount > 0)
        {
            if (!SecurityProfileValidator.TryParse(cfg.SecurityProfile, out SecurityProfileMode profile)
                || profile == SecurityProfileMode.Lan)
            {
                throw new InvalidOperationException(
                    "Simulator mode is disabled for LAN security profile; provision one certificate identity per Agent instead.");
            }

            Console.WriteLine($"[QuanLyPhongMay.Agent] Đang khởi chạy {simulatedCount} máy trạm giả lập (UDP :{udpPort}, TCP :{tcpPort})...");
            for (int idx = 1; idx <= simulatedCount; idx++)
            {
                var sim = WorkstationAgentInstance.CreateSimulatedWorkstation(idx, udpPort, tcpPort);
                if (!string.IsNullOrWhiteSpace(manualServerIp))
                {
                    sim.SetTargetServer(manualServerIp, tcpPort);
                }
                sim.Start();
                instances.Add(sim);
            }
        }
        else if (!string.IsNullOrWhiteSpace(customHostname))
        {
            string clientIp = string.IsNullOrWhiteSpace(customClientIp) ? "10.10.0.250" : customClientIp;
            string clientId = $"lan-{customHostname.ToLowerInvariant()}";
            AgentSecurityStartupOptions security = SecurityStartupLoader.LoadAgent(cfg, clientId);
            var lanAgent = new WorkstationAgentInstance(
                clientId,
                customHostname,
                clientIp,
                "Windows 11 Pro (LAN Workstation)",
                isSimulated: true,
                themeSeed: Math.Abs(customHostname.GetHashCode() % 4),
                udpPort: udpPort,
                tcpPort: tcpPort,
                tlsOptions: security.TcpTls);

            if (!string.IsNullOrWhiteSpace(manualServerIp))
            {
                lanAgent.SetTargetServer(manualServerIp, tcpPort);
            }
            Console.WriteLine($"[QuanLyPhongMay.Agent] Đang khởi chạy Máy trạm LAN: {customHostname} ({clientIp})");
            lanAgent.Start();
            instances.Add(lanAgent);
        }
        else
        {
            var hostAgent = WorkstationAgentInstance.CreateHostAgent(udpPort, tcpPort);
            AgentSecurityStartupOptions security = SecurityStartupLoader.LoadAgent(cfg, hostAgent.ClientId);
            if (security.TcpTls is not null)
            {
                hostAgent = new WorkstationAgentInstance(
                    hostAgent.ClientId,
                    hostAgent.Hostname,
                    hostAgent.IpAddress,
                    hostAgent.OsDescription,
                    hostAgent.IsSimulated,
                    themeSeed: 0,
                    udpPort: udpPort,
                    tcpPort: tcpPort,
                    tlsOptions: security.TcpTls);
            }
            if (!string.IsNullOrWhiteSpace(manualServerIp))
            {
                hostAgent.SetTargetServer(manualServerIp, tcpPort);
                Console.WriteLine($"[QuanLyPhongMay.Agent] Đang khởi chạy Máy trạm thật: {hostAgent.Hostname} ({hostAgent.IpAddress}) -> Kết nối tới Server {manualServerIp}:{tcpPort}");
            }
            else
            {
                Console.WriteLine($"[QuanLyPhongMay.Agent] Đang khởi chạy Máy trạm thật: {hostAgent.Hostname} ({hostAgent.IpAddress}) -> Tự động tìm Server qua UDP Broadcast :{udpPort}");
            }
            hostAgent.Start();
            instances.Add(hostAgent);
        }

        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            cts.Cancel();
        };

        try
        {
            if (instances.Count == 1 && instances[0].SupportsClassroomFiles && !Console.IsInputRedirected)
            {
                _ = Task.Run(() => ReadClassroomFileCommandsAsync(instances[0], cts.Token));
            }

            await Task.Delay(Timeout.Infinite, cts.Token);
        }
        catch (OperationCanceledException)
        {
            // Exiting
        }
        finally
        {
            foreach (var inst in instances)
            {
                await inst.DisposeAsync();
            }
        }
    }
}
