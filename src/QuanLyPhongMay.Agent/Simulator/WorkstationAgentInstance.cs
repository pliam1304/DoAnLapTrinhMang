using QuanLyPhongMay.Common.Models;
using System.Runtime.InteropServices;
using QuanLyPhongMay.Agent.Discovery;
using QuanLyPhongMay.Agent.TcpClient;
using QuanLyPhongMay.Common.Networking;
using QuanLyPhongMay.Common.Protocol;
using QuanLyPhongMay.Common.Security;

namespace QuanLyPhongMay.Agent.Simulator;

/// <summary>
/// Đại diện cho một phiên bản Máy trạm hoàn chỉnh (gồm UdpDiscoveryAgent + TcpClientAgent).
/// Có thể khởi chạy cho máy trạm thật (IsSimulated = false) hoặc máy trạm giả lập trong phòng máy (IsSimulated = true).
/// </summary>
public sealed class WorkstationAgentInstance : IAsyncDisposable
{
    public string ClientId { get; }
    public string Hostname { get; }
    public string IpAddress { get; }
    public string OsDescription { get; }
    public bool IsSimulated { get; }

    private readonly UdpDiscoveryAgent _udpAgent;
    private bool _manualTarget;
    private readonly TcpClientAgent _tcpAgent;
    private CancellationTokenSource? _cts;
    private Task? _runningTask;

    public bool IsConnected => _tcpAgent.IsConnected;
    public string? LastDeliveryPath => _tcpAgent.LastDeliveryPath;
    public bool SupportsClassroomFiles => _tcpAgent.SupportsClassroomFiles;
    public Task<bool> SubmitClassroomFileAsync(string path, CancellationToken ct) =>
        _tcpAgent.SubmitClassroomFileAsync(path, ct);
    public LessonView? Lesson => _tcpAgent.Lesson;
    public string? LastAlert => _tcpAgent.ControlExecutor.ActiveAlertMessage;
    public Task<bool> SubmitAssignmentAsync(Guid assignmentId, Guid requestId, string path, CancellationToken ct) =>
        _tcpAgent.SubmitAssignmentAsync(assignmentId, requestId, path, ct);
    public Task<bool> SetHelpAsync(Guid lessonId, bool raised, CancellationToken ct) =>
        _tcpAgent.RequestAsync(new(raised ? "raise" : "cancel", lessonId), ct);
    public Task<bool> RequestPromptAsync(Guid assignmentId, CancellationToken ct) =>
        _tcpAgent.RequestAsync(new("prompt", assignmentId), ct);
    public bool IsLocked => _tcpAgent.ControlExecutor.IsLocked;

    public WorkstationAgentInstance(
        string clientId,
        string hostname,
        string ipAddress,
        string osDescription,
        bool isSimulated,
        int themeSeed = 0,
        int udpPort = ProtocolConstants.DefaultUdpDiscoveryPort,
        int tcpPort = ProtocolConstants.DefaultTcpControlPort,
        TcpTlsClientOptions? tlsOptions = null)
    {
        ClientId = clientId;
        Hostname = hostname;
        IpAddress = ipAddress;
        OsDescription = osDescription;
        IsSimulated = isSimulated;

        _tcpAgent = new TcpClientAgent(
            clientId,
            hostname,
            osDescription,
            ipAddress,
            isSimulated,
            themeSeed,
            tlsOptions: tlsOptions);
        _tcpAgent.UpdateDiscoveredServer("127.0.0.1", tcpPort);

        _udpAgent = new UdpDiscoveryAgent(
            clientId,
            hostname,
            osDescription,
            ipAddress,
            isSimulated,
            udpPort,
            () => _tcpAgent.ControlExecutor.IsLocked);

        _udpAgent.OnServerDiscovered += (serverIp, discoveredTcpPort) =>
        {
            if (!_manualTarget) _tcpAgent.UpdateDiscoveredServer(serverIp, discoveredTcpPort);
        };
    }

    public void SetTargetServer(string serverIp, int tcpPort = ProtocolConstants.DefaultTcpControlPort)
    {
        _manualTarget = true;
        _tcpAgent.UpdateDiscoveredServer(serverIp, tcpPort);
    }

    public static WorkstationAgentInstance CreateHostAgent(
        int udpPort = ProtocolConstants.DefaultUdpDiscoveryPort,
        int tcpPort = ProtocolConstants.DefaultTcpControlPort,
        TcpTlsClientOptions? tlsOptions = null)
    {
        bool maskIdentity = QuanLyPhongMayRuntimeConfig.Current.MaskHostIdentity;
        string hostname = maskIdentity ? "HOST-MASTER-PC" : Environment.MachineName;
        string ip = SubnetBroadcastHelper.GetPrimaryLocalIpAddress();
        string os = $"{RuntimeInformation.OSDescription} ({RuntimeInformation.ProcessArchitecture})";
        string clientId = maskIdentity ? "host-master-pc" : $"host-{hostname.ToLowerInvariant()}";

        return new WorkstationAgentInstance(
            clientId,
            hostname,
            ip,
            os,
            isSimulated: false,
            themeSeed: 0,
            udpPort: udpPort,
            tcpPort: tcpPort,
            tlsOptions: tlsOptions);
    }

    public static WorkstationAgentInstance CreateSimulatedWorkstation(
        int index,
        int udpPort = ProtocolConstants.DefaultUdpDiscoveryPort,
        int tcpPort = ProtocolConstants.DefaultTcpControlPort)
    {
        string hostname = $"MAY-{index:D2}";
        string ip = $"10.10.0.{100 + index}";
        string os = index % 3 == 0 ? "Windows 11 Pro 23H2" : (index % 2 == 0 ? "Windows 10 Enterprise" : "macOS Sequoia 15");
        string clientId = $"sim-may-{index:D2}";

        return new WorkstationAgentInstance(
            clientId,
            hostname,
            ip,
            os,
            isSimulated: true,
            themeSeed: index,
            udpPort: udpPort,
            tcpPort: tcpPort);
    }

    public void Start()
    {
        if (_runningTask is not null)
        {
            return;
        }

        _cts = new CancellationTokenSource();
        CancellationToken ct = _cts.Token;
        _runningTask = Task.Run(async () =>
        {
            Task udpTask = _udpAgent.RunAsync(ct);
            Task tcpTask = _tcpAgent.RunAsync(ct);
            await Task.WhenAll(udpTask, tcpTask).ConfigureAwait(false);
        }, ct);
    }

    public async ValueTask DisposeAsync()
    {
        if (_cts is not null)
        {
            _cts.Cancel();
            if (_runningTask is not null)
            {
                try
                {
                    await _runningTask.ConfigureAwait(false);
                }
                catch
                {
                    // Ignore cancellation
                }
            }
            _cts.Dispose();
            _cts = null;
            _runningTask = null;
        }
    }
}
