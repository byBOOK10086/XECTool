using System;
using System.ComponentModel;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace WpfApp1
{
    /// <summary>
    /// XECTool 新外壳：浅色卡片风格（标题栏 / 顶部标签 / 主体 / 状态栏）。
    /// 主体承载 <see cref="MtkZoneView"/>；其余尚未迁移的功能通过“旧版功能”
    /// 打开原 VioletToolBox 主窗口。
    /// </summary>
    public partial class XecShellWindow : Window
    {
        private const string DefaultServer = "http://42.193.123.248:8010";

        private static readonly SolidColorBrush OnlineBrush = new(System.Windows.Media.Color.FromRgb(0x12, 0xA1, 0x50));
        private static readonly SolidColorBrush OfflineBrush = new(System.Windows.Media.Color.FromRgb(0xD9, 0x2D, 0x20));

        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(5) };

        private readonly DispatcherTimer _serverTimer = new() { Interval = TimeSpan.FromSeconds(30) };
        private readonly string _server;
        private MainWindow? _legacyWindow;
        private bool _closing;
        private bool _allowClose;

        public XecShellWindow()
        {
            InitializeComponent();

            // 按当前屏幕工作区自适应初始尺寸，避免在小屏/高 DPI 下超出屏幕。
            double workWidth = SystemParameters.WorkArea.Width;
            double workHeight = SystemParameters.WorkArea.Height;
            Width = Math.Min(1280, Math.Max(MinWidth, workWidth * 0.94));
            Height = Math.Min(880, Math.Max(MinHeight, workHeight * 0.94));

            Dictionary<string, string> args = ParseArgs(Environment.GetCommandLineArgs());
            UserText.Text = args.TryGetValue("--xec-user", out string? user) && !string.IsNullOrWhiteSpace(user)
                ? user
                : "-";
            VersionText.Text = args.TryGetValue("--xec-version", out string? version) && !string.IsNullOrWhiteSpace(version)
                ? "v" + version
                : "v" + (typeof(XecShellWindow).Assembly.GetName().Version?.ToString(3) ?? "1.0.0");
            _server = args.TryGetValue("--xec-server", out string? server) && !string.IsNullOrWhiteSpace(server)
                ? server.TrimEnd('/')
                : DefaultServer;

            MtkView.EngineLabelChanged += (_, _) => UpdateStatus();
            MtkView.DeviceStatusChanged += (_, _) => UpdateStatus();
            UpdateStatus();

            _serverTimer.Tick += async (_, _) => await CheckServerAsync();
            _serverTimer.Start();

            Loaded += async (_, _) =>
            {
                XecWindowRestore.EnsureNormal(this);
                await CheckServerAsync();
            };
        }

        private static Dictionary<string, string> ParseArgs(string[] argv)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 1; i < argv.Length - 1; i++)
            {
                if (argv[i].StartsWith("--xec-", StringComparison.OrdinalIgnoreCase))
                    result[argv[i]] = argv[i + 1];
            }
            return result;
        }

        private void UpdateStatus()
        {
            EngineText.Text = MtkView.EngineLabel;
            string status = MtkView.DeviceStatusText;
            if (string.IsNullOrWhiteSpace(status))
                status = "等待连接";
            DeviceText.Text = status;
            DevicePillText.Text = status.Length > 18 ? status[..18] + "…" : status;
            DevicePillText.ToolTip = status;
        }

        private async Task CheckServerAsync()
        {
            bool reachable;
            try
            {
                using HttpResponseMessage response = await Http.GetAsync(_server + "/");
                reachable = true; // 任何 HTTP 响应都说明服务器可达（含 404 的参考服务端根路径）。
            }
            catch
            {
                reachable = false;
            }

            ServerText.Text = reachable ? "on" : "off";
            ServerText.Foreground = reachable ? OnlineBrush : OfflineBrush;
            ServerText.ToolTip = _server;
        }

        private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ClickCount == 2)
            {
                WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
                return;
            }
            if (e.ButtonState == MouseButtonState.Pressed)
                DragMove();
        }

        private void MinimizeButton_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

        private async void CloseButton_Click(object sender, RoutedEventArgs e) => await CloseAsync();

        protected override void OnClosing(CancelEventArgs e)
        {
            if (!_allowClose)
            {
                // 关闭前先执行清理（结束 adb/fastboot/scrcpy、删除桌面下载目录），再真正退出。
                e.Cancel = true;
                _ = CloseAsync();
            }
            base.OnClosing(e);
        }

        private async Task CloseAsync()
        {
            if (_closing)
                return;
            _closing = true;
            _serverTimer.Stop();
            try
            {
                _legacyWindow?.Close();
            }
            catch
            {
                // 旧窗口关闭失败不应阻止外壳退出。
            }
            _legacyWindow = null;
            Hide();
            await XecCleanup.RunAsync();
            _allowClose = true;
            Close();
        }

        private void MtkTabButton_Click(object sender, RoutedEventArgs e) => SetActiveTab(mtk: true);

        private void LegacyTabButton_Click(object sender, RoutedEventArgs e)
        {
            if (_legacyWindow == null)
            {
                _legacyWindow = new MainWindow();
                _legacyWindow.Title = "XECTool · 旧版功能";
                _legacyWindow.Loaded += (_, _) => _legacyWindow.Title = "XECTool · 旧版功能";
                _legacyWindow.Closed += (_, _) =>
                {
                    _legacyWindow = null;
                    SetActiveTab(mtk: true);
                };
                _legacyWindow.Show();
            }
            else
            {
                if (_legacyWindow.WindowState == WindowState.Minimized)
                    _legacyWindow.WindowState = WindowState.Normal;
                _legacyWindow.Activate();
            }
            SetActiveTab(mtk: false);
        }

        private void SetActiveTab(bool mtk)
        {
            MtkTabButton.Style = (Style)FindResource(mtk ? "XecTabButtonActive" : "XecTabButton");
            LegacyTabButton.Style = (Style)FindResource(mtk ? "XecTabButton" : "XecTabButtonActive");
        }
    }
}
