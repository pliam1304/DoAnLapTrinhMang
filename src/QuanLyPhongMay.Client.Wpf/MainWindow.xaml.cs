using System.Diagnostics;
using System.IO;
using System.Net;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using QuanLyPhongMay.Agent.Simulator;
using QuanLyPhongMay.Common.Models;
using QuanLyPhongMay.Common.Protocol;
using QuanLyPhongMay.Common.Security;
using Forms = System.Windows.Forms;
using MessageBox = System.Windows.MessageBox;

namespace QuanLyPhongMay.Client.Wpf;

public partial class MainWindow : Window
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string StartupName = "PhongMay.Student";
    private const string Cert = @"C:\PhongMayCerts";
    private static readonly string Root = Path.Combine(Environment.GetFolderPath(
        Environment.SpecialFolder.LocalApplicationData), "QuanLyPhongMay");
    private static readonly string Settings = Path.Combine(Root, "student-server.txt");
    private static readonly string Inbox = Path.Combine(Root, "ReceivedFiles");
    private readonly Forms.NotifyIcon _tray = new() { Text = "Phòng máy", Icon = System.Drawing.SystemIcons.Application };
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private WorkstationAgentInstance? _agent;
    private TcpTlsClientOptions? _tls;
    private string? _selectedFile, _savedIp, _target;
    private LessonView? _view;
    private long _updated;
    private bool _closing, _sending, _connecting;
    private Guid? _pending;
    private long _pendingSince;
    private StudentAssignment? Selected => _view?.Assignments.FirstOrDefault(x => Equals(x.Id, Assignments.SelectedValue));

    public MainWindow()
    {
        InitializeComponent();
        HostText.Text = Environment.MachineName;
        _tray.DoubleClick += (_, _) => Restore();
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Mở lại", null, (_, _) => Restore());
        menu.Items.Add("Thoát", null, async (_, _) => await ExitAsync());
        _tray.ContextMenuStrip = menu;
        _tray.Visible = true;
        _timer.Tick += (_, _) => Refresh();
        _timer.Start();
        FooterText.Text = "Nhập IP máy chủ để kết nối. Nút X thu ứng dụng xuống khay hệ thống.";
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            Startup.IsChecked = key?.GetValue(StartupName) != null;
            if (File.Exists(Settings)) _savedIp = File.ReadAllText(Settings).Trim();
            ServerBox.Text = _savedIp ?? "";
            if (!string.IsNullOrEmpty(_savedIp)) Loaded += async (_, _) => await ConnectAsync();
        }
        catch (Exception ex) { FooterText.Text = ex.Message; }
        Refresh();
    }

    private void Restore() { Show(); WindowState = WindowState.Normal; Activate(); }

    private void Startup_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (Startup.IsChecked == true)
                key.SetValue(StartupName, $"\"{Environment.ProcessPath}\"");
            else key.DeleteValue(StartupName, false);
        }
        catch (Exception ex) { Startup.IsChecked = Startup.IsChecked != true; FooterText.Text = ex.Message; }
    }

    private static TcpTlsClientOptions LoadTls(string ip)
    {
        string PathOf(string file) => Path.Combine(Cert, file);
        foreach (var file in new[] { "agent.pem", "agent.key", "ca.pem", "cluster.txt" })
            if (!File.Exists(PathOf(file))) throw new IOException($"Thiếu {PathOf(file)}");
        string cluster = File.ReadAllText(PathOf("cluster.txt")).Trim();
        if (cluster.Length == 0) throw new IOException("Khóa cụm trống.");
        Environment.SetEnvironmentVariable("PHONGMAY_CLUSTER_KEY", cluster);
        Environment.SetEnvironmentVariable("PHONGMAY_SECURITY_PROFILE", "lan");
        Environment.SetEnvironmentVariable("PHONGMAY_MASK_HOST_IDENTITY", "false");
        Environment.SetEnvironmentVariable("PHONGMAY_ALLOW_REAL_SHUTDOWN", "false");
        Environment.SetEnvironmentVariable("PHONGMAY_ALLOW_OS_CAPTURE", "true");
        string client = "host-" + Environment.MachineName.ToLowerInvariant();
        Environment.SetEnvironmentVariable("PHONGMAY_CLASSROOM_Z_FOLDER",
            Environment.GetEnvironmentVariable("PHONGMAY_CLASSROOM_Z_FOLDER") ?? client);
        if (QuanLyPhongMayRuntimeConfig.Current.ClusterKey != cluster)
            throw new IOException("Khóa cụm đã thay đổi. Hãy thoát rồi mở lại ứng dụng.");
        var config = new QuanLyPhongMayRuntimeConfig
        {
            SecurityProfile = "lan", ClusterKey = cluster, ExpectedServerIdentityType = "ip",
            ExpectedServerIdentity = ip, CaCertificatePath = PathOf("ca.pem"),
            AgentCertificatePath = PathOf("agent.pem"), AgentPrivateKeyPath = PathOf("agent.key")
        };
        return SecurityStartupLoader.LoadAgent(config, client).TcpTls!;
    }

    private async void Connect_Click(object sender, RoutedEventArgs e) => await ConnectAsync();

    private async Task ConnectAsync()
    {
        if (_connecting || _closing) return;
        if (!IPAddress.TryParse(ServerBox.Text.Trim(), out var address) ||
            address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork)
        { FooterText.Text = "Nhập địa chỉ IPv4 hợp lệ."; return; }
        _connecting = true;
        ConnectButton.IsEnabled = false;
        try
        {
            string ip = address.ToString();
            var tls = LoadTls(ip);
            await DisconnectAsync();
            _tls = tls;
            if (_closing) return;
            _target = ip;
            var cfg = QuanLyPhongMayRuntimeConfig.Current;
            _agent = WorkstationAgentInstance.CreateHostAgent(cfg.UdpPort, cfg.TcpPort, tls);
            _agent.SetTargetServer(ip, cfg.TcpPort);
            _agent.Start();
            FooterText.Text = "Đang xác thực. Nếu chưa kết nối, kiểm tra IP, Tailscale và chứng chỉ.";
        }
        catch (Exception ex) { FooterText.Text = ex.Message; }
        finally { _connecting = false; ConnectButton.IsEnabled = true; Refresh(); }
    }

    private async Task DisconnectAsync()
    {
        var old = _agent;
        _agent = null;
        _pending = null;
        if (old is not null) await old.DisposeAsync();
        _tls?.ClientCertificate.Dispose();
        _tls?.TrustAnchor.Dispose();
        _tls = null;
    }

    private void Refresh()
    {
        try
        {
            var view = _agent?.Lesson;
            StatusText.Text = view != null ? $"Đã kết nối · {_target}" :
                _agent == null ? "Chưa kết nối" : $"Đang kết nối lại · {_target}";
            if (view != null && _view == null)
                FooterText.Text = "Máy đang chia sẻ màn hình với máy chủ.";
            if (!_sending && _pending != null && Stopwatch.GetElapsedTime(_pendingSince).TotalSeconds >= 15)
            {
                _pending = null;
                FooterText.Text = "Chưa nhận xác nhận từ máy chủ. Kiểm tra trạng thái bài trước khi thử lại.";
            }
            if (view != null && _target != _savedIp)
            {
                Directory.CreateDirectory(Root);
                File.WriteAllText(Settings + ".tmp", _target);
                File.Move(Settings + ".tmp", Settings, true);
                _savedIp = _target;
                FooterText.Text = "Đã lưu IP. Máy đang chia sẻ màn hình với máy chủ.";
            }
            if (!ReferenceEquals(view, _view))
            {
                var selected = Assignments.SelectedValue;
                var oldIds = _view?.Assignments.Select(a => a.Id) ?? [];
                _view = view;
                _updated = Stopwatch.GetTimestamp();
                if (!oldIds.SequenceEqual(view?.Assignments.Select(a => a.Id) ?? []))
                {
                    Assignments.ItemsSource = view?.Assignments;
                    Assignments.SelectedValue = selected;
                    if (Assignments.SelectedIndex < 0 && Assignments.Items.Count > 0) Assignments.SelectedIndex = 0;
                }
                if (view?.Message is { } message) FooterText.Text = message;
                if (view?.Id is null || view.Message != null || Selected?.Receipt == _pending) _pending = null;
            }
            IdentityText.Text = view?.Title ?? "Chờ buổi học";
            HelpText.Text = view?.Help switch
            {
                "raised" => "Đang chờ giảng viên.",
                "accepted" => "Giảng viên đã nhận yêu cầu.",
                _ => "Gửi yêu cầu đến giảng viên."
            };
            HandButton.Content = view?.Help is "raised" or "accepted" ? "Hủy yêu cầu" : "Giơ tay xin hỗ trợ";
            HandButton.IsEnabled = view?.Id != null;
            if (_agent?.LastAlert is string alert) AlertText.Text = alert;
            RefreshAssignment();
            var latest = _agent?.LastDeliveryPath;
            OpenNetworkFile.Visibility = latest?.StartsWith(@"Z:\", StringComparison.OrdinalIgnoreCase) == true
                ? Visibility.Visible : Visibility.Collapsed;
            OpenNetworkFile.Content = "Mở vị trí tệp mới trên Z:";
            OpenNetworkFile.ToolTip = latest;
            if (Directory.Exists(Inbox))
            {
                var files = new DirectoryInfo(Inbox).EnumerateFiles().Where(f => f.Name.Length > 33 && f.Name[32] == '_')
                    .OrderByDescending(f => f.LastWriteTimeUtc).Take(12).Select(f => f.Name[33..]).ToArray();
                if (!files.SequenceEqual(Received.Items.Cast<string>())) Received.ItemsSource = files;
            }
        }
        catch (Exception ex) { FooterText.Text = ex.Message; }
    }

    private void RefreshAssignment()
    {
        var a = Selected;
        var remaining = a == null ? TimeSpan.Zero : a.Deadline - _view!.ServerTime - Stopwatch.GetElapsedTime(_updated);
        CountdownText.Text = a == null ? "Chưa có bài" : remaining <= TimeSpan.Zero ? "Đã hết giờ" :
            $"Còn {(int)remaining.TotalHours:00}:{remaining.Minutes:00}:{remaining.Seconds:00}";
        DeadlineText.Text = a == null ? "" : $"Hạn nộp {a.Deadline.LocalDateTime:dd/MM/yyyy HH:mm:ss}";
        bool canSend = a != null && (a.Receipt == null || a.Reopened) && remaining > TimeSpan.Zero;
        Assignments.IsEnabled = ConnectButton.IsEnabled = !_sending && !_connecting && _pending == null;
        PromptButton.IsEnabled = a?.PromptName != null;
        PromptButton.Content = a?.PromptName == null ? "Không có tệp đề" : a.Received ? "Tải lại đề" : "Tải đề bài";
        PickButton.IsEnabled = canSend && !_sending && _pending == null;
        SubmitButton.IsEnabled = PickButton.IsEnabled && _selectedFile != null;
        ReceiptText.Text = _sending ? "Đang gửi…" : _pending != null ? "Đang chờ biên nhận…" :
            a?.Reopened == true ? "Giáo viên đã mở thêm một lượt nộp." :
            a?.SubmittedAt is DateTimeOffset at ? $"Đã nộp lúc {at.LocalDateTime:HH:mm:ss} · {a.FileName ?? "Tệp đã xóa"}" : "Chưa nộp bài";
    }

    private void AssignmentChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        _selectedFile = null;
        FileText.Text = "Chưa chọn tệp · tối đa 5 MiB";
        RefreshAssignment();
    }

    private void Pick_Click(object sender, RoutedEventArgs e)
    {
        var picker = new Microsoft.Win32.OpenFileDialog { Title = "Chọn tệp bài làm" };
        if (picker.ShowDialog() != true) return;
        try
        {
            if (new FileInfo(picker.FileName).Length > ClassroomFile.MaxBytes || !ClassroomFile.IsSafeName(picker.SafeFileName))
                throw new IOException("Tên tệp không hợp lệ hoặc tệp vượt 5 MiB.");
            _selectedFile = picker.FileName;
            FileText.Text = picker.SafeFileName;
            RefreshAssignment();
        }
        catch (IOException ex) { FooterText.Text = ex.Message; }
    }

    private async void Submit_Click(object sender, RoutedEventArgs e)
    {
        if (_agent is null || Selected is not { } a || _selectedFile is null) return;
        var file = _selectedFile;
        var agent = _agent;
        if (MessageBox.Show($"Nộp {Path.GetFileName(_selectedFile)} cho {a.Title}? Mỗi máy chỉ có một lượt.",
            "Xác nhận nộp bài", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        if (agent != _agent || file != _selectedFile || Selected?.Id != a.Id) return;
        var request = Guid.NewGuid();
        _pendingSince = Stopwatch.GetTimestamp();
        _pending = request;
        _sending = true;
        RefreshAssignment();
        try
        {
            if (!await agent.SubmitAssignmentAsync(a.Id, request, file, CancellationToken.None))
            { _pending = null; FooterText.Text = "Kết nối gián đoạn. Kiểm tra biên nhận trước khi thử lại."; }
        }
        catch (Exception ex) { _pending = null; FooterText.Text = ex.Message; }
        finally { _sending = false; RefreshAssignment(); }
    }

    private async void Hand_Click(object sender, RoutedEventArgs e)
    {
        if (_agent?.Lesson is { Id: Guid id } l && !await _agent.SetHelpAsync(id, l.Help == "off", CancellationToken.None))
            FooterText.Text = "Chưa gửi được yêu cầu hỗ trợ.";
    }

    private async void Prompt_Click(object sender, RoutedEventArgs e)
    {
        if (_agent != null && Selected is { } a)
            FooterText.Text = await _agent.RequestPromptAsync(a.Id, CancellationToken.None)
                ? "Đang tải đề…" : "Không gửi được yêu cầu tải đề.";
    }

    private void OpenNetworkFile_Click(object sender, RoutedEventArgs e)
    {
        if (OpenNetworkFile.ToolTip is not string path || Path.GetDirectoryName(path) is not string folder) return;
        try { Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true }); }
        catch (Exception ex) { FooterText.Text = ex.Message; }
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        try { Directory.CreateDirectory(Inbox); Process.Start(new ProcessStartInfo(Inbox) { UseShellExecute = true }); }
        catch (Exception ex) { FooterText.Text = ex.Message; }
    }

    private void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (!_closing) { e.Cancel = true; Hide(); }
    }

    private async Task ExitAsync()
    {
        if (_closing) return;
        _closing = true;
        _timer.Stop();
        _tray.Visible = false;
        _tray.Dispose();
        await DisconnectAsync();
        System.Windows.Application.Current.Shutdown();
    }
}
