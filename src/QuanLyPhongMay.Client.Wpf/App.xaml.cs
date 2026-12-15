using System.Threading;
using System.Windows;
namespace QuanLyPhongMay.Client.Wpf;
public partial class App : System.Windows.Application
{
    private Mutex? _mutex;
    protected override void OnStartup(StartupEventArgs e)
    {
        _mutex = new Mutex(true, "QuanLyPhongMay.Student.SingleInstance", out bool first);
        if (!first) { Shutdown(); return; }
        base.OnStartup(e);
    }
}
