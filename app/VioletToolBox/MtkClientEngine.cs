using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace WpfApp1;

/// <summary>
/// 随程序发布的 mtkclient 2.1.4 深刷引擎（来自 MTK9400_Pro 包，含 MT6991
/// HeapBait/DA1 bypass 及 OPLUS Auth 处理）。引擎本身可处理多种 MTK 平台；
/// 读取时会按当前授权包自动封装 DA，并传入对应的 Preloader/Auth。
/// 以独立 Python 进程运行，避免与 Antumbra/Penumbra 的 XML 协议路径混用。
/// </summary>
public static class MtkClientEnginePaths
{
    public static string RootDirectory =>
        Path.Combine(AppContext.BaseDirectory, "exe", "mtk", "mtkclient");

    public static string PythonExecutable =>
        Path.Combine(RootDirectory, "python", "python.exe");

    public static string LauncherScript =>
        Path.Combine(RootDirectory, "engine", "mtk_engine.py");

    public static string AssetsDirectory =>
        Path.Combine(AppContext.BaseDirectory, "exe", "mtk", "mtkclient_assets");

    public static string DefaultDaPath =>
        Path.Combine(AssetsDirectory, "OPLUS_DA_mt6991.bin");

    public static string DefaultAuthPath =>
        Path.Combine(AssetsDirectory, "OPLUS_mt6991.auth");

    public static string DefaultPreloaderPath =>
        Path.Combine(AssetsDirectory, "MT6991_preloader.bin");

    /// <summary>mtkclient 通用引擎是否完整（任意授权包都可尝试使用）。</summary>
    public static bool IsAvailable =>
        File.Exists(PythonExecutable) && File.Exists(LauncherScript);

    /// <summary>MT6991 深刷专用配套资产（OPLUS DA 容器、Auth、Preloader）是否齐全。</summary>
    public static bool HasMt6991Assets =>
        File.Exists(DefaultDaPath) && File.Exists(DefaultAuthPath) && File.Exists(DefaultPreloaderPath);
}

public sealed class MtkClientEngine
{
    private static readonly Regex AnsiRegex = new(
        @"\x1B(?:\[[0-?]*[ -/]*[@-~]|\][^\x07]*(?:\x07|\x1B\\))",
        RegexOptions.Compiled);

    // mtkclient printgpt (Partitions/__init__.py):
    //   "{name:20} Offset 0x{...}, Length 0x{...}, Flags 0x{...}"
    private static readonly Regex PartitionRegex = new(
        @"^\s*(?<name>[^\s:]+):?\s+Offset\s+0x(?<addr>[0-9A-Fa-f]+)\s*,?\s+Length\s+0x(?<size>[0-9A-Fa-f]+)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex ErrorLineRegex = new(
        @"(error|exception|failed|failure|traceback|无法|失败|错误|异常)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly TimeSpan GptTimeout = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan TransferTimeout = TimeSpan.FromMinutes(30);

    public async Task<MtkPgptResult> ReadPartitionsAsync(
        MtkEngineOptions options,
        Action<string>? log = null,
        CancellationToken cancellationToken = default)
    {
        MtkCommandResult result = await RunAsync(
            options, new[] { "printgpt" }, log, GptTimeout, cancellationToken).ConfigureAwait(false);
        if (result.Cancelled)
            return new MtkPgptResult { Cancelled = true, Error = "操作已取消。" };

        var partitions = new List<MtkDevicePartition>();
        foreach (string raw in result.Output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            Match match = PartitionRegex.Match(raw);
            if (!match.Success) continue;
            if (!ulong.TryParse(match.Groups["addr"].Value, NumberStyles.HexNumber,
                    CultureInfo.InvariantCulture, out ulong addr)) continue;
            if (!ulong.TryParse(match.Groups["size"].Value, NumberStyles.HexNumber,
                    CultureInfo.InvariantCulture, out ulong size)) continue;
            partitions.Add(new MtkDevicePartition
            {
                Name = match.Groups["name"].Value.Trim(),
                Address = addr,
                Size = size,
                Section = ""
            });
        }

        if (partitions.Count > 0)
            return new MtkPgptResult { Success = true, Partitions = partitions };

        string error = result.Error;
        if (string.IsNullOrWhiteSpace(error))
        {
            string tail = string.Join("\n", result.Output.Split('\n')
                .Where(l => !string.IsNullOrWhiteSpace(l)).TakeLast(8));
            error = "mtkclient 已结束，但未从输出中解析到分区表。\n" + tail;
        }
        return new MtkPgptResult { Error = error };
    }

    public async Task<MtkCommandResult> ReadPartitionAsync(
        MtkEngineOptions options,
        string partition,
        string outputPath,
        Action<string>? log = null,
        CancellationToken cancellationToken = default)
    {
        string? parent = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrWhiteSpace(parent))
            Directory.CreateDirectory(parent);

        MtkCommandResult result = await RunAsync(
            options, new[] { "r", partition, outputPath }, log, TransferTimeout, cancellationToken)
            .ConfigureAwait(false);
        if (result.Success && !File.Exists(outputPath))
        {
            return new MtkCommandResult
            {
                Success = false,
                Cancelled = result.Cancelled,
                TimedOut = result.TimedOut,
                ExitCode = result.ExitCode,
                Output = result.Output,
                Error = "mtkclient 退出码为 0，但未生成输出文件：" + outputPath
            };
        }
        return result;
    }

    public async Task<MtkCommandResult> WritePartitionAsync(
        MtkEngineOptions options,
        string partition,
        string imagePath,
        Action<string>? log = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(imagePath) || !File.Exists(imagePath))
            return new MtkCommandResult { Error = "写入镜像不存在：" + imagePath };

        return await RunAsync(
            options, new[] { "w", partition, imagePath }, log, TransferTimeout, cancellationToken)
            .ConfigureAwait(false);
    }

    public Task<MtkCommandResult> ErasePartitionAsync(
        MtkEngineOptions options,
        string partition,
        Action<string>? log = null,
        CancellationToken cancellationToken = default) =>
        RunAsync(options, new[] { "e", partition }, log, TransferTimeout, cancellationToken);

    public Task<MtkCommandResult> RebootAsync(
        MtkEngineOptions options,
        string mode = "normal",
        Action<string>? log = null,
        CancellationToken cancellationToken = default) =>
        RunAsync(options, new[] { "reset" }, log, TimeSpan.FromMinutes(2), cancellationToken);

    private static async Task<MtkCommandResult> RunAsync(
        MtkEngineOptions options,
        IReadOnlyList<string> command,
        Action<string>? log,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        if (!File.Exists(MtkClientEnginePaths.PythonExecutable)
            || !File.Exists(MtkClientEnginePaths.LauncherScript))
        {
            return new MtkCommandResult
            {
                Error = "mtkclient 深刷引擎缺失：需要 exe\\mtk\\mtkclient 下的 Python 3.12 运行时与引擎文件。"
            };
        }
        if (string.IsNullOrWhiteSpace(options.DaPath) || !File.Exists(options.DaPath))
            return new MtkCommandResult { Error = "DA 文件不存在：" + options.DaPath };

        var args = new List<string>
        {
            "--skipmeid",
            "--loader", options.DaPath
        };
        if (!string.IsNullOrWhiteSpace(options.PreloaderPath) && File.Exists(options.PreloaderPath))
        {
            args.Add("--preloader");
            args.Add(options.PreloaderPath);
        }
        if (!string.IsNullOrWhiteSpace(options.AuthPath) && File.Exists(options.AuthPath))
        {
            args.Add("--auth");
            args.Add(options.AuthPath);
        }
        args.AddRange(command);

        string engineDirectory = Path.Combine(MtkClientEnginePaths.RootDirectory, "engine");
        var startInfo = new ProcessStartInfo
        {
            FileName = MtkClientEnginePaths.PythonExecutable,
            WorkingDirectory = engineDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        startInfo.ArgumentList.Add(MtkClientEnginePaths.LauncherScript);
        foreach (string arg in args)
            startInfo.ArgumentList.Add(arg);
        startInfo.Environment["PYTHONIOENCODING"] = "utf-8";
        startInfo.Environment["PYTHONUTF8"] = "1";
        startInfo.Environment["PYTHONUNBUFFERED"] = "1";

        log?.Invoke($"mtkclient 深刷引擎：{string.Join(" ", command)}");

        using var process = new Process { StartInfo = startInfo };
        var output = new List<string>();
        var gate = new object();
        void Collect(string? line)
        {
            if (string.IsNullOrWhiteSpace(line)) return;
            string clean = AnsiRegex.Replace(line, "").TrimEnd();
            if (clean.Length == 0) return;
            if (clean.Equals("fuse library not installed", StringComparison.OrdinalIgnoreCase))
                return;
            lock (gate) output.Add(clean);
            log?.Invoke(clean);
        }

        process.OutputDataReceived += (_, e) => Collect(e.Data);
        process.ErrorDataReceived += (_, e) => Collect(e.Data);

        try
        {
            if (!process.Start())
                return new MtkCommandResult { Error = "无法启动 mtkclient 深刷引擎。" };
        }
        catch (Exception ex)
        {
            return new MtkCommandResult { Error = "无法启动 mtkclient 深刷引擎：" + ex.Message };
        }

        try { process.StandardInput.Close(); } catch { }
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        bool timedOut = false;
        bool userCancelled = false;
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(timeout);
        using CancellationTokenRegistration registration = timeoutCts.Token.Register(() =>
        {
            userCancelled = cancellationToken.IsCancellationRequested;
            if (!userCancelled) timedOut = true;
            try
            {
                if (!process.HasExited)
                    process.Kill(entireProcessTree: true);
            }
            catch
            {
                // ignored
            }
        });

        try
        {
            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            process.WaitForExit();
        }
        catch (Exception ex)
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch { }
            return new MtkCommandResult { Error = "mtkclient 引擎运行异常：" + ex.Message };
        }

        string joined;
        lock (gate) joined = string.Join("\n", output);
        bool success = !timedOut && !userCancelled && process.ExitCode == 0;
        string error = "";
        if (timedOut)
        {
            error = $"mtkclient 等待超时（{timeout.TotalMinutes:0} 分钟）。请确认手机处于 BROM/Preloader 模式、驱动正常，并适当缩短单次写入范围。";
        }
        else if (userCancelled)
        {
            error = "操作已取消。";
        }
        else if (!success)
        {
            string[] lines = joined.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            string important = string.Join("\n", lines.Where(l => ErrorLineRegex.IsMatch(l)).TakeLast(8));
            string tail = string.Join("\n", lines.TakeLast(8));
            error = !string.IsNullOrWhiteSpace(important) ? important : tail;
            if (string.IsNullOrWhiteSpace(error))
                error = $"mtkclient 引擎退出码 {process.ExitCode}";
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
}
