using System.Diagnostics;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace XECToolLauncher;

internal sealed class LoginForm : Form
{
    [DllImport("user32.dll")]
    private static extern bool ShowWindowAsync(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);

    private static readonly Color Accent = Color.FromArgb(124, 58, 237);
    private static readonly Color AccentDark = Color.FromArgb(91, 33, 182);
    private static readonly Color PageBack = Color.FromArgb(247, 246, 252);
    private static readonly Color TextDark = Color.FromArgb(31, 41, 55);
    private static readonly Color TextMuted = Color.FromArgb(100, 116, 139);
    private static readonly Color ErrorRed = Color.FromArgb(220, 38, 38);
    private static readonly Color OkGreen = Color.FromArgb(21, 128, 61);

    private readonly LauncherSettings _settings;

    private readonly TextBox _usernameBox = new();
    private readonly TextBox _passwordBox = new();
    private readonly TextBox _serverBox = new();
    private readonly CheckBox _rememberCheck = new();
    private readonly Button _loginButton = new();
    private readonly Button _quitButton = new();
    private readonly Label _messageLabel = new();
    private readonly ProgressBar _progressBar = new();

    private CancellationTokenSource? _loginCts;
    private bool _busy;
    private bool _launching;
    private bool _allowClose;
    private Process? _child;

    public LoginForm()
    {
        _settings = LauncherSettings.Load();
        BuildUi();
        PopulateInitialValues();
    }

    private void BuildUi()
    {
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = PageBack;
        Font = new Font("Microsoft YaHei UI", 9.5F);
        ClientSize = new Size(560, 520);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        Text = "XECTool 登录";
        ShowInTaskbar = true;
        AutoSize = false;

        var topBar = new Panel { Location = new Point(0, 0), Size = new Size(560, 6), BackColor = Accent };
        Controls.Add(topBar);

        var brand = new Label
        {
            Text = "XECTool",
            AutoSize = true,
            Location = new Point(38, 24),
            Font = new Font("Microsoft YaHei UI", 28F, FontStyle.Bold),
            ForeColor = AccentDark,
            BackColor = Color.Transparent
        };
        Controls.Add(brand);

        var subtitle = new Label
        {
            Text = "全功能刷机工具箱 · 请登录后使用",
            AutoSize = true,
            Location = new Point(42, 88),
            Font = new Font("Microsoft YaHei UI", 10F),
            ForeColor = TextMuted,
            BackColor = Color.Transparent
        };
        Controls.Add(subtitle);

        AddFieldLabel("账号", 142);
        ConfigureInput(_usernameBox, new Point(132, 136), "请输入账号");
        _usernameBox.MaxLength = 64;
        Controls.Add(_usernameBox);

        AddFieldLabel("密码", 194);
        ConfigureInput(_passwordBox, new Point(132, 188), "请输入密码");
        _passwordBox.UseSystemPasswordChar = true;
        _passwordBox.MaxLength = 256;
        Controls.Add(_passwordBox);

        AddFieldLabel("服务器", 246);
        ConfigureInput(_serverBox, new Point(132, 240), "https://auth.yourdomain.com");
        _serverBox.MaxLength = 300;
        Controls.Add(_serverBox);

        var hint = new Label
        {
            Text = "已预填 XEC Hub 登录服务器；自定义地址须为 https://（本机 127.0.0.1 可用 HTTP）",
            AutoSize = true,
            Location = new Point(132, 279),
            Font = new Font("Microsoft YaHei UI", 8.2F),
            ForeColor = TextMuted,
            BackColor = Color.Transparent
        };
        Controls.Add(hint);

        _rememberCheck.Text = "记住账号";
        _rememberCheck.AutoSize = true;
        _rememberCheck.Location = new Point(130, 307);
        _rememberCheck.ForeColor = TextDark;
        _rememberCheck.BackColor = Color.Transparent;
        _rememberCheck.Checked = true;
        Controls.Add(_rememberCheck);

        _messageLabel.Location = new Point(42, 342);
        _messageLabel.Size = new Size(476, 48);
        _messageLabel.Font = new Font("Microsoft YaHei UI", 9.5F);
        _messageLabel.ForeColor = TextMuted;
        _messageLabel.BackColor = Color.Transparent;
        _messageLabel.Text = "请输入账号和密码。密码只用于本次登录，不会保存在本机。";
        Controls.Add(_messageLabel);

        _progressBar.Location = new Point(42, 401);
        _progressBar.Size = new Size(476, 14);
        _progressBar.Style = ProgressBarStyle.Continuous;
        _progressBar.Minimum = 0;
        _progressBar.Maximum = 100;
        _progressBar.Visible = false;
        Controls.Add(_progressBar);

        ConfigureButton(_loginButton, "登录", new Point(132, 428), new Size(170, 44), primary: true);
        _loginButton.Click += async (_, _) => await TryLoginAsync();
        _loginButton.Font = new Font("Microsoft YaHei UI", 10.5F, FontStyle.Bold);
        Controls.Add(_loginButton);

        ConfigureButton(_quitButton, "退出", new Point(318, 428), new Size(100, 44), primary: false);
        _quitButton.Click += (_, _) => Close();
        Controls.Add(_quitButton);

        var versionLabel = new Label
        {
            Text = "XECTool " + LauncherSettings.ClientVersion,
            AutoSize = true,
            Location = new Point(452, 486),
            Font = new Font("Microsoft YaHei UI", 8F),
            ForeColor = TextMuted,
            BackColor = Color.Transparent
        };
        Controls.Add(versionLabel);

        AcceptButton = _loginButton;
        CancelButton = _quitButton;
        _usernameBox.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                _passwordBox.Focus();
            }
        };
        _serverBox.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                _usernameBox.Focus();
            }
        };
        Shown += (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(_usernameBox.Text))
                _usernameBox.Focus();
            else
                _passwordBox.Focus();
        };
        ResumeLayout(false);
    }

    private void AddFieldLabel(string text, int y)
    {
        var label = new Label
        {
            Text = text,
            AutoSize = true,
            Location = new Point(42, y),
            Font = new Font("Microsoft YaHei UI", 10F),
            ForeColor = TextDark,
            BackColor = Color.Transparent
        };
        Controls.Add(label);
    }

    private static void ConfigureInput(TextBox box, Point location, string placeholder)
    {
        box.Location = location;
        box.Size = new Size(386, 34);
        box.AutoSize = false;
        box.Font = new Font("Microsoft YaHei UI", 11F);
        box.BorderStyle = BorderStyle.FixedSingle;
        box.BackColor = Color.White;
        box.ForeColor = TextDark;
        box.PlaceholderText = placeholder;
    }

    private static void ConfigureButton(Button button, string text, Point location, Size size, bool primary)
    {
        button.Text = text;
        button.Location = location;
        button.Size = size;
        button.FlatStyle = FlatStyle.Flat;
        button.FlatAppearance.BorderSize = 0;
        button.Cursor = Cursors.Hand;
        button.Font = new Font("Microsoft YaHei UI", 10F);
        if (primary)
        {
            button.BackColor = Accent;
            button.ForeColor = Color.White;
            button.FlatAppearance.MouseOverBackColor = AccentDark;
            button.FlatAppearance.MouseDownBackColor = AccentDark;
        }
        else
        {
            button.BackColor = Color.FromArgb(238, 242, 247);
            button.ForeColor = TextDark;
            button.FlatAppearance.MouseOverBackColor = Color.FromArgb(226, 232, 240);
            button.FlatAppearance.MouseDownBackColor = Color.FromArgb(203, 213, 225);
        }
    }

    private void PopulateInitialValues()
    {
        string? forced = LauncherSettings.GetStartupServerOverride();
        string initialServer = !string.IsNullOrWhiteSpace(forced)
            ? forced
            : !string.IsNullOrWhiteSpace(_settings.ServerUrl)
                ? _settings.ServerUrl
                : LauncherSettings.BuiltInServerUrl;
        _serverBox.Text = initialServer;
        _usernameBox.Text = _settings.Username;
        _rememberCheck.Checked = _settings.RememberUsername;
        _passwordBox.Text = "";
    }

    private void ShowMessage(string text, bool error)
    {
        if (IsDisposed) return;
        _messageLabel.ForeColor = error ? ErrorRed : TextMuted;
        _messageLabel.Text = text;
    }

    private void SetSuccessMessage(string text)
    {
        _messageLabel.ForeColor = OkGreen;
        _messageLabel.Text = text;
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        _usernameBox.Enabled = !busy;
        _passwordBox.Enabled = !busy;
        _serverBox.Enabled = !busy;
        _rememberCheck.Enabled = !busy;
        _loginButton.Enabled = !busy;
        _quitButton.Enabled = !busy;
        _loginButton.Text = busy ? "登录中…" : "登录";
        UseWaitCursor = busy;
    }

    private async Task TryLoginAsync()
    {
        if (_busy || _launching) return;

        string username = _usernameBox.Text.Trim();
        string password = _passwordBox.Text;
        if (username.Length == 0)
        {
            ShowMessage("请输入账号。", true);
            _usernameBox.Focus();
            return;
        }
        if (password.Length == 0)
        {
            ShowMessage("请输入密码。", true);
            _passwordBox.Focus();
            return;
        }

        string server;
        try
        {
            server = LauncherSettings.NormalizeServerUrl(_serverBox.Text);
        }
        catch (ArgumentException ex)
        {
            ShowMessage(ex.Message, true);
            _serverBox.Focus();
            return;
        }

        _settings.Username = _rememberCheck.Checked ? username : "";
        _settings.RememberUsername = _rememberCheck.Checked;
        _settings.ServerUrl = server;
        try { _settings.Save(); } catch { /* 保存失败不影响本次登录 */ }
        _serverBox.Text = server;

        _loginCts?.Dispose();
        _loginCts = new CancellationTokenSource();
        CancellationToken token = _loginCts.Token;
        SetBusy(true);
        ShowMessage("正在连接登录服务器…", false);

        try
        {
            LoginOutcome outcome = await AuthClient.LoginAsync(server, username, password, _settings.DeviceId, token);
            if (IsDisposed) return;
            if (!outcome.Ok)
            {
                _passwordBox.Clear();
                SetBusy(false);
                ShowMessage(outcome.Message, true);
                _passwordBox.Focus();
                return;
            }

            _passwordBox.Clear();
            SetSuccessMessage("登录成功：" + outcome.DisplayName + "，正在准备运行环境…");
            _progressBar.Value = 0;
            _progressBar.Visible = true;
            _launching = true;
            await LaunchInnerAsync(token);
        }
        catch (TaskCanceledException) when (!token.IsCancellationRequested)
        {
            if (IsDisposed) return;
            _passwordBox.Clear();
            SetBusy(false);
            ShowMessage("连接登录服务器超时，请检查网络或服务器地址后重试。", true);
        }
        catch (OperationCanceledException)
        {
            if (!IsDisposed)
            {
                SetBusy(false);
                ShowMessage("登录已取消。", true);
            }
        }
        catch (HttpRequestException ex)
        {
            if (IsDisposed) return;
            _passwordBox.Clear();
            SetBusy(false);
            ShowMessage("无法连接登录服务器，请检查服务器地址和网络。\n" + ex.Message, true);
        }
        catch (Exception ex)
        {
            if (IsDisposed) return;
            _passwordBox.Clear();
            SetBusy(false);
            ShowMessage("登录失败：" + ex.Message, true);
        }
    }

    private async Task LaunchInnerAsync(CancellationToken token)
    {
        try
        {
            var progress = new Progress<int>(value =>
            {
                if (!IsDisposed && _progressBar.Visible)
                    _progressBar.Value = Math.Clamp(value, 0, 100);
            });
            string runtimeDir = await PayloadManager.EnsureExtractedAsync(progress, token);
            if (IsDisposed) return;
            _progressBar.Value = 100;
            SetSuccessMessage("登录成功，正在启动 XECTool…");

            string innerExe = Path.Combine(runtimeDir, "XECToolApp.exe");
            if (!File.Exists(innerExe))
                throw new FileNotFoundException("未找到主程序 XECToolApp.exe。", innerExe);

            var startInfo = new ProcessStartInfo
            {
                FileName = innerExe,
                WorkingDirectory = runtimeDir,
                UseShellExecute = false,
                WindowStyle = ProcessWindowStyle.Normal
            };
            _child = Process.Start(startInfo) ?? throw new InvalidOperationException("无法启动 XECTool 主程序。");

            // 登录窗口隐藏，但登录器进程继续等待主程序退出并持有单实例互斥量。
            ShowInTaskbar = false;
            Hide();
            await BringChildWindowToFrontAsync(_child);
            await _child.WaitForExitAsync();
            _launching = false;
            _allowClose = true;
            if (!IsDisposed) Close();
        }
        catch (OperationCanceledException)
        {
            _launching = false;
            if (!IsDisposed)
            {
                SetBusy(false);
                ShowMessage("操作已取消。", true);
            }
        }
        catch (Exception ex)
        {
            _launching = false;
            if (!IsDisposed)
            {
                SetBusy(false);
                ShowMessage("启动失败：" + ex.Message, true);
            }
        }
    }

    /// <summary>
    /// 某些启动方式（例如从被最小化的快捷方式或启动器启动）会让子进程继承最小化状态。
    /// 等主窗口创建后主动恢复并置前，保证用户双击 XECTool.exe 后看到的是正常主界面。
    /// </summary>
    private static async Task BringChildWindowToFrontAsync(Process child)
    {
        IntPtr handle = IntPtr.Zero;
        for (int i = 0; i < 80; i++)
        {
            try
            {
                if (child.HasExited)
                    return;
                child.Refresh();
                if (handle == IntPtr.Zero)
                    handle = child.MainWindowHandle;
                if (handle != IntPtr.Zero)
                {
                    // 先等 WPF 应用完自身的启动显示状态，再反复恢复，避免被它随后再次最小化。
                    await Task.Delay(800);
                    for (int j = 0; j < 16; j++)
                    {
                        if (child.HasExited)
                            return;
                        ShowWindowAsync(handle, 9); // SW_RESTORE：恢复最小化；正常窗口保持正常
                        SetForegroundWindow(handle);
                        if (!IsIconic(handle))
                            return;
                        await Task.Delay(300);
                    }
                    return;
                }
            }
            catch
            {
                return;
            }
            await Task.Delay(200);
        }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (_launching && !_allowClose)
        {
            // 正在释放组件/启动主程序，禁止中途关闭，避免留下半成品缓存。
            e.Cancel = true;
            return;
        }
        try { _loginCts?.Cancel(); } catch { }
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _loginCts?.Dispose();
            _loginCts = null;
        }
        base.Dispose(disposing);
    }
}
