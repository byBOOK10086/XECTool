using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace WpfApp1;

/// <summary>
/// 内置 MTK 授权库中的单个文件。
/// </summary>
public sealed class MtkBundleFile
{
    public string Name { get; set; } = "";
    public string Role { get; set; } = "";
    public string RoleLabel { get; set; } = "";
    public long Size { get; set; }
    public string Sha256 { get; set; } = "";

    [JsonIgnore]
    public string SizeDisplay => MtkDisplay.FormatBytes(Size);

    [JsonIgnore]
    public string ShortSha => Sha256.Length > 12 ? Sha256[..12] : Sha256;
}

/// <summary>
/// 一个可独立使用的 MTK 授权/DA 组合包。
/// </summary>
public sealed class MtkBundle
{
    public string Id { get; set; } = "";
    public string Vendor { get; set; } = "";
    public string VendorLabel { get; set; } = "";
    public List<string> Chips { get; set; } = new();
    public string ChipLabel { get; set; } = "";
    public string Hash { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public List<MtkBundleFile> Files { get; set; } = new();
    public bool HasPreloader { get; set; }
    public bool HasAuth { get; set; }
    public long TotalBytes { get; set; }

    [JsonIgnore]
    public int FileCount => Files.Count;

    [JsonIgnore]
    public string Summary => $"{Files.Count} 个文件 · {MtkDisplay.FormatBytes(TotalBytes)}";

    [JsonIgnore]
    public string FeatureText
    {
        get
        {
            var features = new List<string>();
            if (HasPreloader) features.Add("Preloader");
            if (HasAuth) features.Add("Auth");
            if (Files.Any(f => f.Role == "DA_XML")) features.Add("XML");
            else if (Files.Any(f => f.Role == "DA_X")) features.Add("XFlash");
            return features.Count == 0 ? "—" : string.Join(" · ", features);
        }
    }

    public bool MatchesPlatform(string? platform)
    {
        if (string.IsNullOrWhiteSpace(platform)) return false;
        string normalized = MtkDisplay.NormalizePlatform(platform);
        if (normalized.Length == 0) return false;
        return Chips.Any(chip =>
            MtkDisplay.NormalizePlatform(chip).Contains(normalized, StringComparison.OrdinalIgnoreCase) ||
            normalized.Contains(MtkDisplay.NormalizePlatform(chip), StringComparison.OrdinalIgnoreCase));
    }

    public bool MatchesQuery(string? query)
    {
        if (string.IsNullOrWhiteSpace(query)) return true;
        string q = query.Trim();
        if (Id.Contains(q, StringComparison.OrdinalIgnoreCase)) return true;
        if (ChipLabel.Contains(q, StringComparison.OrdinalIgnoreCase)) return true;
        if (VendorLabel.Contains(q, StringComparison.OrdinalIgnoreCase)) return true;
        if (DisplayName.Contains(q, StringComparison.OrdinalIgnoreCase)) return true;
        return Files.Any(f => f.Name.Contains(q, StringComparison.OrdinalIgnoreCase));
    }

    public MtkBundleFile? FindFile(string role) =>
        Files.FirstOrDefault(f => string.Equals(f.Role, role, StringComparison.OrdinalIgnoreCase));
}

public sealed class MtkCatalog
{
    public int SchemaVersion { get; set; }
    public string Name { get; set; } = "";
    public string SourceArchive { get; set; } = "";
    public string SourceArchiveSha256 { get; set; } = "";
    public string GeneratedAt { get; set; } = "";
    public string ArchiveFile { get; set; } = "";
    public long ArchiveBytes { get; set; }
    public int BundleCount { get; set; }
    public int FileCount { get; set; }
    public long TotalBytes { get; set; }
    public int UniqueFileCount { get; set; }
    public List<MtkBundle> Bundles { get; set; } = new();
}

public sealed class MtkArchiveVerification
{
    public bool IsValid { get; init; }
    public string Message { get; init; } = "";
    public string ActualSha256 { get; init; } = "";
}

/// <summary>
/// 从程序集资源中读取 MTK 授权库（一个压缩包 + 一份索引）。
/// 运行时不会把全部内容解压到磁盘；仅在导出/生成工作区时按需读取。
/// </summary>
public static class MtkAuthorizationLibrary
{
    public const string CatalogResourceName = "VioletToolBox.MTK.catalog.json";
    public const string ArchiveResourceName = "VioletToolBox.MTK.mtk_authorization_library.zip";

    private static readonly Lazy<MtkCatalog> LazyCatalog =
        new(LoadCatalog, LazyThreadSafetyMode.ExecutionAndPublication);

    public static MtkCatalog Catalog => LazyCatalog.Value;

    private static MtkCatalog LoadCatalog()
    {
        using Stream? stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(CatalogResourceName);
        if (stream == null)
            throw new InvalidOperationException("内置 MTK 授权库索引缺失，请重新安装完整版程序。");

        MtkCatalog? catalog;
        try
        {
            catalog = JsonSerializer.Deserialize<MtkCatalog>(
                stream,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("内置 MTK 授权库索引格式损坏。", ex);
        }

        if (catalog == null || catalog.Bundles.Count == 0)
            throw new InvalidDataException("内置 MTK 授权库索引为空。");
        if (catalog.BundleCount != catalog.Bundles.Count)
            throw new InvalidDataException(
                $"内置 MTK 授权库索引数量不一致（{catalog.BundleCount} / {catalog.Bundles.Count}）。");

        return catalog;
    }

    public static IReadOnlyList<MtkBundle> Bundles => Catalog.Bundles;

    public static MtkBundle? FindBundle(string bundleId) =>
        Catalog.Bundles.FirstOrDefault(b => string.Equals(b.Id, bundleId, StringComparison.OrdinalIgnoreCase));

    public static MtkBundle? FindBundleForPlatform(string? platform) =>
        Catalog.Bundles.FirstOrDefault(b => b.MatchesPlatform(platform));

    public static MtkArchiveVerification VerifyArchive()
    {
        try
        {
            using Stream stream = OpenArchiveStream();
            using var sha = SHA256.Create();
            string actual = Convert.ToHexString(sha.ComputeHash(stream)).ToLowerInvariant();
            bool valid = string.Equals(actual, Catalog.SourceArchiveSha256, StringComparison.OrdinalIgnoreCase);
            return new MtkArchiveVerification
            {
                IsValid = valid,
                ActualSha256 = actual,
                Message = valid
                    ? $"内置授权库校验通过（SHA256 {actual[..16]}…）"
                    : $"内置授权库校验不一致：期望 {Catalog.SourceArchiveSha256[..16]}…，实际 {actual[..16]}…"
            };
        }
        catch (Exception ex)
        {
            return new MtkArchiveVerification
            {
                IsValid = false,
                Message = "内置授权库校验失败：" + ex.Message
            };
        }
    }

    public static byte[] ReadFile(string bundleId, string fileName)
    {
        MtkBundle bundle = FindBundle(bundleId)
            ?? throw new FileNotFoundException($"找不到内置授权包：{bundleId}");
        MtkBundleFile record = bundle.Files.FirstOrDefault(
                f => string.Equals(f.Name, fileName, StringComparison.OrdinalIgnoreCase))
            ?? throw new FileNotFoundException($"授权包 {bundleId} 中不存在文件：{fileName}");

        using Stream archiveStream = OpenArchiveStream();
        using var outer = new ZipArchive(archiveStream, ZipArchiveMode.Read, leaveOpen: false);
        string entryName = bundleId + ".zip";
        ZipArchiveEntry outerEntry = outer.Entries.FirstOrDefault(
                e => string.Equals(e.FullName, entryName, StringComparison.OrdinalIgnoreCase))
            ?? throw new FileNotFoundException($"内置授权库中不存在授权包：{bundleId}");

        using Stream innerStream = outerEntry.Open();
        using var innerCopy = new MemoryStream();
        innerStream.CopyTo(innerCopy);
        innerCopy.Position = 0;

        byte[] data;
        using (var inner = new ZipArchive(innerCopy, ZipArchiveMode.Read, leaveOpen: true))
        {
            ZipArchiveEntry entry = inner.Entries.FirstOrDefault(
                    e => string.Equals(e.FullName, fileName, StringComparison.OrdinalIgnoreCase))
                ?? throw new FileNotFoundException($"授权包 {bundleId} 中不存在文件：{fileName}");
            using Stream entryStream = entry.Open();
            using var buffer = new MemoryStream();
            entryStream.CopyTo(buffer);
            data = buffer.ToArray();
        }

        string actual = Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
        if (!string.Equals(actual, record.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"内置文件校验失败：{bundleId}/{fileName}");
        return data;
    }

    public static async Task<string> ExtractBundleAsync(
        string bundleId,
        string destinationDirectory,
        bool overwrite = true,
        CancellationToken cancellationToken = default)
    {
        MtkBundle bundle = FindBundle(bundleId)
            ?? throw new FileNotFoundException($"找不到内置授权包：{bundleId}");
        return await Task.Run(() =>
        {
            Directory.CreateDirectory(destinationDirectory);
            foreach (MtkBundleFile file in bundle.Files)
            {
                cancellationToken.ThrowIfCancellationRequested();
                string safeName = MtkDisplay.SanitizeFileName(file.Name);
                string target = Path.Combine(destinationDirectory, safeName);
                if (File.Exists(target) && !overwrite)
                    continue;
                byte[] data = ReadFile(bundleId, file.Name);
                File.WriteAllBytes(target, data);
            }
            return destinationDirectory;
        }, cancellationToken).ConfigureAwait(false);
    }

    private static Stream OpenArchiveStream() =>
        Assembly.GetExecutingAssembly().GetManifestResourceStream(ArchiveResourceName)
        ?? throw new InvalidOperationException("内置 MTK 授权库压缩包缺失，请重新安装完整版程序。");
}

public static class MtkDisplay
{
    public static string FormatBytes(long bytes)
    {
        if (bytes < 0) return "—";
        if (bytes < 1024) return $"{bytes} B";
        double value = bytes / 1024d;
        string[] units = { "KB", "MB", "GB", "TB" };
        int unit = 0;
        while (value >= 1024d && unit < units.Length - 1)
        {
            value /= 1024d;
            unit++;
        }
        return value >= 100 ? $"{value:0} {units[unit]}" : $"{value:0.##} {units[unit]}";
    }

    public static string FormatAddress(ulong address) => "0x" + address.ToString("X", CultureInfo.InvariantCulture);

    public static string NormalizePlatform(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        var chars = value.Trim().ToUpperInvariant().Where(char.IsLetterOrDigit).ToArray();
        return new string(chars);
    }

    public static string SanitizeFileName(string name)
    {
        string fileName = Path.GetFileName(name);
        foreach (char c in Path.GetInvalidFileNameChars())
            fileName = fileName.Replace(c, '_');
        if (string.IsNullOrWhiteSpace(fileName)) fileName = "file.bin";
        return fileName;
    }
}
