using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace WpfApp1;

public sealed class MtkEngineOptions
{
    public string DaPath { get; init; } = "";
    public string? PreloaderPath { get; init; }
    public string? AuthPath { get; init; }
    public string Backend { get; init; } = "auto";
    public string LogLevel { get; init; } = "info";
}

public sealed class MtkDevicePartition
{
    public string Name { get; init; } = "";
    public ulong Address { get; init; }
    public ulong Size { get; init; }
    public string Section { get; init; } = "";
}

public sealed class MtkPgptResult
{
    public bool Success { get; init; }
    public bool Cancelled { get; init; }
    public string Error { get; init; } = "";
    public IReadOnlyList<MtkDevicePartition> Partitions { get; init; } = Array.Empty<MtkDevicePartition>();
}

public sealed class MtkCommandResult
{
    public bool Success { get; init; }
    public bool Cancelled { get; init; }
    public bool TimedOut { get; init; }
    public int ExitCode { get; init; }
    public string Output { get; init; } = "";
    public string Error { get; init; } = "";
}

/// <summary>
/// 通过随程序发布的 antumbra.exe（Penumbra CLI）完成 MTK BROM/Preloader/DA
/// 通信。本类负责封装标准 DA 容器、调用命令、实时转发日志并解析分区表。
/// </summary>
public sealed class MtkAntumbraEngine
{
    private static readonly Regex AnsiRegex = new(
        @"\x1B(?:\[[0-?]*[ -/]*[@-~]|\][^\x07]*(?:\x07|\x1B\\))",
        RegexOptions.Compiled);

    private static readonly Regex PartitionRegex = new(
        @"Name:\s*(?<name>.+?)\s+Addr:\s*0x(?<addr>[0-9A-Fa-f]+)\s+Size:\s*0x(?<size>[0-9A-Fa-f]+).*?Section:\s*(?<section>\S+)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(180);

    public static string ExecutablePath =>
        Path.Combine(AppContext.BaseDirectory, "exe", "mtk", "antumbra.exe");

    public string WorkDirectory { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "XECTool", "MTK", "run");

    public static bool IsAvailable => File.Exists(ExecutablePath);

    public async Task<MtkPgptResult> ReadPartitionsAsync(
        MtkEngineOptions options,
        Action<string>? log = null,
        CancellationToken cancellationToken = default)
    {
        MtkCommandResult result = await RunAsync(options, new[] { "pgpt" }, log, cancellationToken)
            .ConfigureAwait(false);
        if (result.Cancelled)
            return new MtkPgptResult { Cancelled = true, Error = "操作已取消。" };
        if (!result.Success)
            return new MtkPgptResult { Error = result.Error };

        var partitions = new List<MtkDevicePartition>();
        foreach (string raw in result.Output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            string line = StripAnsi(raw);
            Match match = PartitionRegex.Match(line);
            if (!match.Success) continue;
            if (!ulong.TryParse(match.Groups["addr"].Value, System.Globalization.NumberStyles.HexNumber,
                    System.Globalization.CultureInfo.InvariantCulture, out ulong addr)) continue;
            if (!ulong.TryParse(match.Groups["size"].Value, System.Globalization.NumberStyles.HexNumber,
                    System.Globalization.CultureInfo.InvariantCulture, out ulong size)) continue;
            partitions.Add(new MtkDevicePartition
            {
                Name = match.Groups["name"].Value.Trim(),
                Address = addr,
                Size = size,
                Section = match.Groups["section"].Value.Trim()
            });
        }

        if (partitions.Count == 0)
        {
            string tail = string.Join("\n", result.Output.Split('\n').Where(l => !string.IsNullOrWhiteSpace(l)).TakeLast(6));
            return new MtkPgptResult { Error = "命令已结束，但未从输出中解析到分区表。\n" + tail };
        }
        return new MtkPgptResult { Success = true, Partitions = partitions };
    }

    public async Task<MtkCommandResult> ReadPartitionAsync(
        MtkEngineOptions options,
        string partition,
        string outputPath,
        Action<string>? log = null,
        CancellationToken cancellationToken = default)
    {
        MtkCommandResult first = await RunAsync(
            options, new[] { "read-flash", partition, outputPath }, log, cancellationToken).ConfigureAwait(false);
        if (first.Success || first.Cancelled || first.TimedOut)
            return first;
        log?.Invoke("read-flash 失败，改用 upload 方式重试…");
        return await RunAsync(
            options, new[] { "upload", partition, outputPath }, log, cancellationToken).ConfigureAwait(false);
    }

    public async Task<MtkCommandResult> WritePartitionAsync(
        MtkEngineOptions options,
        string partition,
        string imagePath,
        Action<string>? log = null,
        CancellationToken cancellationToken = default)
    {
        MtkCommandResult first = await RunAsync(
            options, new[] { "download", partition, imagePath }, log, cancellationToken).ConfigureAwait(false);
        if (first.Success || first.Cancelled || first.TimedOut)
            return first;
        log?.Invoke("download 失败，改用 write-flash 方式重试…");
        return await RunAsync(
            options, new[] { "write-flash", partition, imagePath }, log, cancellationToken).ConfigureAwait(false);
    }

    public Task<MtkCommandResult> ErasePartitionAsync(
        MtkEngineOptions options,
        string partition,
        Action<string>? log = null,
        CancellationToken cancellationToken = default) =>
        RunAsync(options, new[] { "erase", partition }, log, cancellationToken);

    public Task<MtkCommandResult> RebootAsync(
        MtkEngineOptions options,
        string mode = "normal",
        Action<string>? log = null,
        CancellationToken cancellationToken = default) =>
        RunAsync(options, new[] { "reboot", mode }, log, cancellationToken);

    /// <summary>
    /// 按 Scatter 一次性全量刷写（救砖模式）。该命令由 DA 按 Scatter 中的物理地址
    /// 写入全部 is_download 分区，不依赖设备当前 GPT 是否完好，适合系统/分区表损坏
    /// 导致无法开机但还能进入 BROM/Preloader 的设备。
    /// </summary>
    public Task<MtkCommandResult> FlashScatterAsync(
        MtkEngineOptions options,
        string scatterPath,
        Action<string>? log = null,
        CancellationToken cancellationToken = default) =>
        RunAsync(options, new[] { "scatter", scatterPath }, log, cancellationToken);

    public async Task<MtkCommandResult> RunAsync(
        MtkEngineOptions options,
        IReadOnlyList<string> command,
        Action<string>? log = null,
        CancellationToken cancellationToken = default)
    {
        if (!File.Exists(ExecutablePath))
            return new MtkCommandResult { Error = "MTK 引擎缺失：" + ExecutablePath };
        if (string.IsNullOrWhiteSpace(options.DaPath) || !File.Exists(options.DaPath))
            return new MtkCommandResult { Error = "DA 文件不存在：" + options.DaPath };

        Directory.CreateDirectory(WorkDirectory);
        var args = new List<string> { "-b", options.Backend, "-l", options.LogLevel, "-d", options.DaPath };
        if (!string.IsNullOrWhiteSpace(options.PreloaderPath) && File.Exists(options.PreloaderPath))
            args.AddRange(new[] { "-p", options.PreloaderPath });
        if (!string.IsNullOrWhiteSpace(options.AuthPath) && File.Exists(options.AuthPath))
            args.AddRange(new[] { "-a", options.AuthPath });
        args.AddRange(command);

        // Antumbra 在 Windows 上会检查 GetConsoleWindow()/父进程：无控制台时强制进入 TUI。
        // 通过隐藏的 cmd.exe 控制台启动，既能保持 CLI 输出可解析，也不会弹出可见窗口。
        string exeDirectory = Path.GetDirectoryName(ExecutablePath) ?? WorkDirectory;
        string commandLine = "antumbra.exe " + string.Join(" ", args.Select(QuoteCmdArgument));
        var startInfo = new ProcessStartInfo
        {
            FileName = Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe",
            WorkingDirectory = exeDirectory,
            UseShellExecute = false,
            CreateNoWindow = false,
            WindowStyle = ProcessWindowStyle.Hidden,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        // Use a raw argument string: cmd.exe /s strips exactly the outer pair of quotes.
        // (ArgumentList would escape those quotes and cmd would treat the whole line as a program name.)
        startInfo.Arguments = "/d /s /c \"" + commandLine + "\"";
        startInfo.Environment["NO_COLOR"] = "1";

        using var process = new Process { StartInfo = startInfo };
        var output = new List<string>();
        var gate = new object();
        void Collect(string? line)
        {
            if (string.IsNullOrWhiteSpace(line)) return;
            string clean = StripAnsi(line).TrimEnd();
            if (clean.Length == 0) return;
            lock (gate) output.Add(clean);
            log?.Invoke(clean);
        }

        process.OutputDataReceived += (_, e) => Collect(e.Data);
        process.ErrorDataReceived += (_, e) => Collect(e.Data);
        try
        {
            if (!process.Start())
                return new MtkCommandResult { Error = "无法启动 MTK 引擎。" };
        }
        catch (Exception ex)
        {
            return new MtkCommandResult { Error = "无法启动 MTK 引擎：" + ex.Message };
        }
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        bool timedOut = false;
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(DefaultTimeout);
        bool userCancelled = false;
        using CancellationTokenRegistration registration = timeoutCts.Token.Register(() =>
        {
            userCancelled = cancellationToken.IsCancellationRequested;
            if (!userCancelled) timedOut = true;
            try
            {
                if (!process.HasExited) process.Kill(entireProcessTree: true);
            }
            catch
            {
                // ignored
            }
        });

        try
        {
            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            // Ensure redirected async readers flush.
            process.WaitForExit();
        }
        catch (Exception ex)
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch { }
            return new MtkCommandResult { Error = "MTK 引擎运行异常：" + ex.Message };
        }

        string joined;
        lock (gate) joined = string.Join("\n", output);
        bool success = !timedOut && !userCancelled && process.ExitCode == 0;
        string error = "";
        if (timedOut)
            error = $"等待设备超时（{DefaultTimeout.TotalSeconds:0} 秒）。请确认手机已进入 BROM/Preloader 模式并通过 USB 连接后重试。";
        else if (userCancelled)
            error = "操作已取消。";
        else if (!success)
        {
            string[] lines = joined.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            string important = string.Join("\n",
                lines.Where(l => l.Contains("Error", StringComparison.OrdinalIgnoreCase)
                                 || l.Contains("error", StringComparison.OrdinalIgnoreCase)
                                 || l.Contains("failed", StringComparison.OrdinalIgnoreCase)
                                 || l.Contains("❂")).TakeLast(6));
            string tail = string.Join("\n", lines.TakeLast(8));
            error = !string.IsNullOrWhiteSpace(important) ? important : tail;
            if (string.IsNullOrWhiteSpace(error)) error = $"MTK 引擎退出码 {process.ExitCode}";
        }

        return new MtkCommandResult
        {
            Success = success,
            Cancelled = userCancelled,
            TimedOut = timedOut,
            ExitCode = process.ExitCode,
            Output = joined,
            Error = error
        };
    }

    private static string StripAnsi(string value) => AnsiRegex.Replace(value, "");

    private static string QuoteCmdArgument(string arg)
    {
        if (arg.Length > 0 && arg.All(c => char.IsLetterOrDigit(c) || "-_./:\\".Contains(c)))
            return arg;
        return "\"" + arg.Replace("\"", "\\\"") + "\"";
    }
}
