using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace XECToolLauncher;

internal sealed record LoginOutcome(bool Ok, string Message, string DisplayName = "", string Token = "");

internal static class AuthClient
{
    private static readonly HttpClient Http = new(new SocketsHttpHandler
    {
        ConnectTimeout = TimeSpan.FromSeconds(10),
        AllowAutoRedirect = false,
        AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
    })
    {
        Timeout = TimeSpan.FromSeconds(20)
    };

    public static async Task<LoginOutcome> LoginAsync(
        string serverUrl,
        string username,
        string password,
        string deviceId,
        CancellationToken cancellationToken = default)
    {
        string endpoint = serverUrl.TrimEnd('/') + "/api/v1/auth/login";
        var requestBody = new
        {
            username,
            password,
            deviceId,
            client = LauncherSettings.ClientName,
            version = LauncherSettings.ClientVersion
        };
        string payload = JsonSerializer.Serialize(requestBody);

        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json")
        };
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.UserAgent.ParseAdd($"XECTool/{LauncherSettings.ClientVersion}");

        using HttpResponseMessage response = await Http.SendAsync(
            request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        string text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

        JsonDocument? document = null;
        try
        {
            if (!string.IsNullOrWhiteSpace(text))
                document = JsonDocument.Parse(text);
        }
        catch (JsonException)
        {
            // 下面统一处理非 JSON 响应。
        }

        using (document)
        {
            string message = GetMessage(document);
            bool successFlag = false;
            string token = "";
            string displayName = "";

            if (document != null && document.RootElement.ValueKind == JsonValueKind.Object)
            {
                JsonElement root = document.RootElement;
                if ((root.TryGetProperty("ok", out JsonElement okElement) && okElement.ValueKind == JsonValueKind.True)
                    || (root.TryGetProperty("success", out JsonElement successElement) && successElement.ValueKind == JsonValueKind.True))
                    successFlag = true;

                if (root.TryGetProperty("token", out JsonElement tokenElement) && tokenElement.ValueKind == JsonValueKind.String)
                    token = tokenElement.GetString() ?? "";

                if (root.TryGetProperty("user", out JsonElement userElement) && userElement.ValueKind == JsonValueKind.Object)
                {
                    if (userElement.TryGetProperty("displayName", out JsonElement nameElement) && nameElement.ValueKind == JsonValueKind.String)
                        displayName = nameElement.GetString() ?? "";
                    if (string.IsNullOrWhiteSpace(displayName)
                        && userElement.TryGetProperty("username", out JsonElement userNameElement)
                        && userNameElement.ValueKind == JsonValueKind.String)
                        displayName = userNameElement.GetString() ?? "";
                }
            }

            if (response.IsSuccessStatusCode && successFlag)
            {
                if (string.IsNullOrWhiteSpace(displayName))
                    displayName = username;
                return new LoginOutcome(true, "登录成功", displayName, token);
            }

            int code = (int)response.StatusCode;
            if (string.IsNullOrWhiteSpace(message))
            {
                message = code switch
                {
                    400 => "登录请求格式不正确，请检查账号和密码。",
                    401 => "账号或密码错误。",
                    403 => "账号不可用，请联系管理员。",
                    404 => "登录接口不存在（HTTP 404），请检查服务器地址是否正确。",
                    429 => "尝试次数过多，请稍后再试。",
                    _ => response.IsSuccessStatusCode
                        ? "登录服务器返回了失败结果。"
                        : $"登录失败（HTTP {code}），请稍后再试。"
                };
            }
            return new LoginOutcome(false, message);
        }
    }

    private static string GetMessage(JsonDocument? document)
    {
        if (document == null || document.RootElement.ValueKind != JsonValueKind.Object)
            return "";
        foreach (string name in new[] { "message", "error", "msg" })
        {
            if (document.RootElement.TryGetProperty(name, out JsonElement element)
                && element.ValueKind == JsonValueKind.String)
            {
                string value = (element.GetString() ?? "").Trim();
                if (value.Length > 0)
                    return value;
            }
        }
        return "";
    }
}
