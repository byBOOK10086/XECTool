using System.Configuration;
using System.Data;
using System.Windows;
using System.Text;

namespace WpfApp1
{
    /// <summary>
    /// Interaction logic for App.xaml
    /// </summary>
    public partial class App : System.Windows.Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            base.OnStartup(e);

            // XECTool：启动新的浅色外壳（MTK 专区）；旧版紫罗兰主窗口改为按需从
            // 外壳的“旧版功能”标签打开，不再作为启动窗口。
            ShutdownMode = ShutdownMode.OnMainWindowClose;
            var shell = new XecShellWindow();
            MainWindow = shell;
            shell.Show();
        }
    }

}
