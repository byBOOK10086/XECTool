using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;

namespace XECToolLauncher;

internal static class PayloadManager
{
    private const string PayloadResourceName = "XECToolLauncher.XECToolPayload.zip";
    private const string InnerExeName = "XECToolApp.exe";

    public static string RuntimeRoot =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "XECTool", "runtime");

    /// <summary>
    /// 首次运行时把内嵌的完整运行环境（主程序、antumbra、mtkclient 及资产、platform-tools 等）
    /// 释放到 %LocalAppData%\XECTool\runtime\&lt;payload hash&gt;；后续启动复用缓存。
    /// 用户只需要下载一个 XECTool.exe。
    /// </summary>
    public static Task<string> EnsureExtractedAsync(IProgress<int>? progress = null, CancellationToken cancellationToken = default)
        => Task.Run(() => EnsureExtracted(progress, cancellationToken), cancellationToken);

    private static string EnsureExtracted(IProgress<int>? progress, CancellationToken cancellationToken)
    {
        byte[] payload = ReadPayload();
        string hash = Convert.ToHexString(SHA256.HashData(payload)).ToLowerInvariant();
        string runtimeDir = Path.Combine(RuntimeRoot, hash[..16]);
        string readyFile = Path.Combine(runtimeDir, ".ready");
        string innerExe = Path.Combine(runtimeDir, InnerExeName);

        if (File.Exists(readyFile) && File.Exists(innerExe))
        {
            progress?.Report(100);
            return runtimeDir;
        }

        string tempDir = runtimeDir + ".tmp-" + Environment.ProcessId + "-" + Guid.NewGuid().ToString("N")[..6];
        Directory.CreateDirectory(RuntimeRoot);
        if (Directory.Exists(tempDir))
            Directory.Delete(tempDir, true);
        Directory.CreateDirectory(tempDir);

        try
        {
            using var archive = new ZipArchive(new MemoryStream(payload, writable: false), ZipArchiveMode.Read);
            int total = Math.Max(1, archive.Entries.Count);
            int done = 0;
            foreach (ZipArchiveEntry entry in archive.Entries)
            {
                cancellationToken.ThrowIfCancellationRequested();
                string destination = SafeDestinationPath(tempDir, entry.FullName);
                if (string.IsNullOrEmpty(entry.Name) || entry.FullName.EndsWith("/", StringComparison.Ordinal)
                    || entry.FullName.EndsWith("\\", StringComparison.Ordinal))
                {
                    Directory.CreateDirectory(destination);
                }
                else
                {
                    string? parent = Path.GetDirectoryName(destination);
                    if (!string.IsNullOrEmpty(parent))
                        Directory.CreateDirectory(parent);
                    using Stream source = entry.Open();
                    using var target = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 17);
                    source.CopyTo(target);
                }
                done++;
                if (done % 8 == 0 || done == total)
                    progress?.Report(Math.Clamp(done * 100 / total, 0, 100));
            }

            if (!File.Exists(Path.Combine(tempDir, InnerExeName)))
                throw new InvalidDataException("内置运行环境中缺少主程序 " + InnerExeName + "。");
            File.WriteAllText(Path.Combine(tempDir, ".ready"), hash);

            cancellationToken.ThrowIfCancellationRequested();
            if (Directory.Exists(runtimeDir))
                Directory.Delete(runtimeDir, true);
            Directory.Move(tempDir, runtimeDir);
        }
        catch
        {
            try
            {
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, true);
            }
            catch
            {
                // best effort cleanup
            }
            throw;
        }

        TryCleanupOldRuntimes(hash[..16]);
        progress?.Report(100);
        if (!File.Exists(innerExe))
            throw new InvalidDataException("运行环境释放后未找到 " + InnerExeName + "。");
        return runtimeDir;
    }

    private static byte[] ReadPayload()
    {
        using Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(PayloadResourceName)
            ?? throw new InvalidOperationException("单文件负载缺失：XECToolPayload.zip。");
        using var memory = new MemoryStream(checked((int)stream.Length));
        stream.CopyTo(memory);
        return memory.ToArray();
    }

    private static string SafeDestinationPath(string baseDir, string entryName)
    {
        string relative = entryName.Replace('/', Path.DirectorySeparatorChar);
        string full = Path.GetFullPath(Path.Combine(baseDir, relative));
        string root = Path.GetFullPath(baseDir);
        if (!root.EndsWith(Path.DirectorySeparatorChar))
            root += Path.DirectorySeparatorChar;
        if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("内置运行环境包含非法路径：" + entryName);
        return full;
    }

    private static void TryCleanupOldRuntimes(string currentName)
    {
        try
        {
            foreach (string dir in Directory.EnumerateDirectories(RuntimeRoot))
            {
                string name = Path.GetFileName(dir);
                if (string.Equals(name, currentName, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (name.Contains(".tmp-", StringComparison.OrdinalIgnoreCase))
                {
                    try { Directory.Delete(dir, true); } catch { }
                }
                else
                {
                    try { Directory.Delete(dir, true); } catch { }
                }
            }
        }
        catch
        {
            // 清理旧缓存失败不影响使用。
        }
    }
}
