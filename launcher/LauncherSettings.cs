using System.Reflection;
using System.Text.Json;

namespace XECToolLauncher;

internal sealed class LauncherSettings
{
    public string ServerUrl { get; set; } = "";
    public string Username { get; set; } = "";
    public string DeviceId { get; set; } = "";
    public bool RememberUsername { get; set; } = true;

    /// <summary>
    /// 正式发布时可在这里填入登录服务器根地址（例如 https://auth.example.com）。
    /// 登录窗口里也允许用户手动填写并会记住；每次启动仍然必须重新输入账号和密码。
    /// </summary>
    public const string BuiltInServerUrl = "";

    public const string ClientName = "XECTool";
    public static string ClientVersion =>
        Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0";

    public static string LocalDataDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "XECTool");

    public static string SettingsPath => Path.Combine(LocalDataDir, "settings.json");

    public static LauncherSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                LauncherSettings? loaded = JsonSerializer.Deserialize<LauncherSettings>(
                    File.ReadAllText(SettingsPath),
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                if (loaded != null)
                {
                    if (string.IsNullOrWhiteSpace(loaded.DeviceId))
                        loaded.DeviceId = Guid.NewGuid().ToString("N");
                    return loaded;
                }
            }
        }
        catch
        {
            // 配置损坏时继续使用默认值，不阻塞登录。
        }

        return new LauncherSettings { DeviceId = Guid.NewGuid().ToString("N") };
    }

    public void Save()
    {
        Directory.CreateDirectory(LocalDataDir);
        string tmp = SettingsPath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(tmp, SettingsPath, overwrite: true);
    }

    /// <summary>
    /// 启动时可用 --server URL 或环境变量 XECT_SERVER_URL 临时覆盖服务器地址；
    /// 这是为了方便本地联调或企业内网部署，不会绕过账号密码登录。
    /// </summary>
    public static string? GetStartupServerOverride()
    {
        string env = Environment.GetEnvironmentVariable("XECT_SERVER_URL") ?? "";
        if (!string.IsNullOrWhiteSpace(env))
            return env.Trim();

        string[] args = Environment.GetCommandLineArgs();
        for (int i = 1; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], "--server", StringComparison.OrdinalIgnoreCase))
                return args[i + 1].Trim();
        }
        return null;
    }

    public static string NormalizeServerUrl(string? raw)
    {
        string text = (raw ?? "").Trim().TrimEnd('/');
        if (text.Length == 0)
            throw new ArgumentException("请填写登录服务器地址（由管理员提供）。");
        if (!text.Contains("://", StringComparison.Ordinal))
            text = "https://" + text;
        if (!Uri.TryCreate(text, UriKind.Absolute, out Uri? uri) || string.IsNullOrWhiteSpace(uri.Host))
            throw new ArgumentException("登录服务器地址格式不正确。");

        bool loopback = uri.IsLoopback || string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase);
        if (uri.Scheme == Uri.UriSchemeHttps)
        {
            // ok
        }
        else if (uri.Scheme == Uri.UriSchemeHttp && loopback)
        {
            // 仅允许本机回环地址做 HTTP 联调；其它地址必须 HTTPS，避免密码明文传输。
        }
        else
        {
            throw new ArgumentException("登录服务器必须使用 HTTPS（仅 127.0.0.1 / localhost 本机联调可用 HTTP）。");
        }

        string path = uri.AbsolutePath.TrimEnd('/');
        return uri.GetLeftPart(UriPartial.Authority) + path;
    }
}
