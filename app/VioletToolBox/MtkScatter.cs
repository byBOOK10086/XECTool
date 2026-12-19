using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;

namespace WpfApp1;

/// <summary>
/// MTK Scatter 文本中的一个分区条目。
/// </summary>
public sealed class MtkScatterPartition : INotifyPropertyChanged
{
    private bool _isSelected;

    public string Index { get; set; } = "";
    public string PartitionName { get; set; } = "";
    public string FileName { get; set; } = "";
    public bool IsDownload { get; set; }
    public string Type { get; set; } = "";
    public string Region { get; set; } = "";
    public string Storage { get; set; } = "";
    public string OperationType { get; set; } = "";
    public ulong PhysicalStartAddress { get; set; }
    public ulong PartitionSize { get; set; }
    public string ResolvedPath { get; set; } = "";
    public long ActualFileSize { get; set; }
    public bool FileExists { get; set; }
    public bool SizeExceedsPartition { get; set; }
    public bool HasImage => IsDownload && !string.IsNullOrWhiteSpace(FileName);

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value) return;
            _isSelected = value;
            OnPropertyChanged();
        }
    }

    public string FileDisplay => string.IsNullOrWhiteSpace(FileName) ? "—" : FileName;
    public string SizeDisplay => PartitionSize == 0 ? "—" : MtkDisplay.FormatBytes((long)Math.Min(PartitionSize, long.MaxValue));
    public string AddressDisplay => MtkDisplay.FormatAddress(PhysicalStartAddress);
    public string ImageSizeDisplay => HasImage ? MtkDisplay.FormatBytes(ActualFileSize) : "—";

    public string StatusText
    {
        get
        {
            if (!HasImage) return IsDownload ? "无镜像" : "不刷写";
            if (!FileExists) return "缺少镜像";
            if (SizeExceedsPartition) return "超出分区大小";
            return "就绪";
        }
    }

    public string DetailText =>
        $"{PartitionName} ({Index}) · {Region} · {AddressDisplay} · {SizeDisplay}";

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}

public sealed class MtkScatterDocument
{
    public string ScatterPath { get; init; } = "";
    public string DirectoryPath { get; init; } = "";
    public string Platform { get; init; } = "";
    public string Project { get; init; } = "";
    public string Storage { get; init; } = "";
    public ObservableCollection<MtkScatterPartition> Partitions { get; init; } = new();

    public int ReadyCount => Partitions.Count(p => p.IsSelected);
    public int ImageCount => Partitions.Count(p => p.HasImage);
    public int MissingCount => Partitions.Count(p => p.HasImage && !p.FileExists);
    public int DownloadableCount => Partitions.Count(p => p.IsDownload);
    public int SelectedCount => Partitions.Count(p => p.IsSelected);

    public string Summary =>
        $"{(string.IsNullOrWhiteSpace(Platform) ? "MTK" : Platform)} · {Partitions.Count} 个分区 · {ImageCount} 个镜像 · {MissingCount} 个缺失";

    public string PlatformDisplay => string.IsNullOrWhiteSpace(Platform) ? "未知平台" : Platform;
}

public static class MtkScatterParser
{
    private static readonly Regex PartitionStartRegex =
        new(@"^\s*-\s*partition_index\s*:\s*(?<index>[^\s#]+)\s*$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex KeyValueRegex =
        new(@"^\s*(?:-\s*)?(?<key>[A-Za-z0-9_]+)\s*:\s*(?<value>.*?)\s*$", RegexOptions.Compiled);

    private static readonly Regex PlatformRegex =
        new(@"^\s*(?:-\s*)?platform\s*:\s*(?<value>.+?)\s*$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex ProjectRegex =
        new(@"^\s*(?:-\s*)?project\s*:\s*(?<value>.+?)\s*$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static MtkScatterDocument Parse(string scatterPath)
    {
        if (string.IsNullOrWhiteSpace(scatterPath))
            throw new ArgumentException("Scatter 文件路径为空。", nameof(scatterPath));
        if (!File.Exists(scatterPath))
            throw new FileNotFoundException("Scatter 文件不存在。", scatterPath);

        string fullPath = Path.GetFullPath(scatterPath);
        string directory = Path.GetDirectoryName(fullPath)
            ?? throw new InvalidDataException("无法确定 Scatter 所在目录。");
        string text;
        try
        {
            text = File.ReadAllText(fullPath, Encoding.UTF8);
        }
        catch (Exception ex)
        {
            throw new InvalidDataException("无法读取 Scatter 文本：" + ex.Message, ex);
        }

        string[] lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        string platform = "";
        string project = "";
        string storage = "";

        foreach (string line in lines)
        {
            Match platformMatch = PlatformRegex.Match(line);
            if (platformMatch.Success && platform.Length == 0)
                platform = CleanValue(platformMatch.Groups["value"].Value);
            Match projectMatch = ProjectRegex.Match(line);
            if (projectMatch.Success && project.Length == 0)
                project = CleanValue(projectMatch.Groups["value"].Value);
        }

        var rawSections = new List<(string Index, Dictionary<string, string> Values)>();
        string? currentIndex = null;
        Dictionary<string, string>? current = null;

        void Flush()
        {
            if (current != null && currentIndex != null)
                rawSections.Add((currentIndex, current));
            current = null;
            currentIndex = null;
        }

        foreach (string line in lines)
        {
            if (string.IsNullOrWhiteSpace(line) || line.TrimStart().StartsWith("#"))
                continue;

            Match start = PartitionStartRegex.Match(line);
            if (start.Success)
            {
                Flush();
                currentIndex = CleanValue(start.Groups["index"].Value);
                current = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                continue;
            }

            if (current == null)
                continue;

            // Every new top-level list item (other than the partition_index itself)
            // closes the current partition section.
            if (line.TrimStart().StartsWith("- "))
            {
                Flush();
                continue;
            }

            Match kv = KeyValueRegex.Match(line);
            if (!kv.Success)
                continue;

            string key = kv.Groups["key"].Value;
            string value = CleanValue(kv.Groups["value"].Value);
            if (key.Equals("partition_index", StringComparison.OrdinalIgnoreCase) && currentIndex == null)
                currentIndex = value;
            else
                current[key] = value;
        }
        Flush();

        if (rawSections.Count == 0)
            throw new InvalidDataException("在 Scatter 文件中未找到 partition_index 分区条目。");

        var partitions = new ObservableCollection<MtkScatterPartition>();
        foreach (var (index, values) in rawSections)
        {
            string name = Get(values, "partition_name");
            if (string.IsNullOrWhiteSpace(name))
                continue;

            string fileName = Get(values, "file_name");
            if (fileName.Equals("NONE", StringComparison.OrdinalIgnoreCase))
                fileName = "";

            bool isDownload = ParseBool(Get(values, "is_download"), defaultValue: !string.IsNullOrWhiteSpace(fileName));
            string entryStorage = Get(values, "storage");
            if (storage.Length == 0 && entryStorage.Length > 0)
                storage = entryStorage;

            var partition = new MtkScatterPartition
            {
                Index = index,
                PartitionName = name,
                FileName = fileName,
                IsDownload = isDownload,
                Type = Get(values, "type"),
                Region = Get(values, "region"),
                Storage = entryStorage,
                OperationType = Get(values, "operation_type"),
                PhysicalStartAddress = ParseNumber(
                    FirstNonEmpty(Get(values, "physical_start_addr"), Get(values, "linear_start_addr"))),
                PartitionSize = ParseNumber(Get(values, "partition_size"))
            };

            if (partition.HasImage)
            {
                string? resolved = ResolveImageFile(directory, fileName);
                partition.ResolvedPath = resolved ?? Path.GetFullPath(Path.Combine(directory, fileName));
                partition.FileExists = resolved != null;
                if (partition.FileExists)
                {
                    try
                    {
                        partition.ActualFileSize = new FileInfo(partition.ResolvedPath).Length;
                        partition.SizeExceedsPartition = partition.PartitionSize > 0
                            && partition.ActualFileSize > 0
                            && (ulong)partition.ActualFileSize > partition.PartitionSize;
                    }
                    catch
                    {
                        partition.FileExists = false;
                        partition.ActualFileSize = 0;
                    }
                }
            }

            partition.IsSelected = partition.IsDownload && partition.FileExists;
            partitions.Add(partition);
        }

        if (partitions.Count == 0)
            throw new InvalidDataException("Scatter 中没有有效的 partition_name 分区。");

        return new MtkScatterDocument
        {
            ScatterPath = fullPath,
            DirectoryPath = directory,
            Platform = platform,
            Project = project,
            Storage = storage,
            Partitions = partitions
        };
    }

    private static string? ResolveImageFile(string directory, string fileName)
    {
        string normalized = fileName.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar);
        string candidate;
        try
        {
            candidate = Path.GetFullPath(Path.Combine(directory, normalized));
        }
        catch
        {
            return null;
        }
        if (File.Exists(candidate))
            return candidate;

        // Scatter files are authored on case-insensitive Windows systems; tolerate
        // case differences when the firmware folder was unpacked on Linux.
        try
        {
            string? parent = Path.GetDirectoryName(candidate);
            string name = Path.GetFileName(candidate);
            if (parent != null && Directory.Exists(parent))
            {
                string? match = Directory.EnumerateFiles(parent)
                    .FirstOrDefault(path => string.Equals(Path.GetFileName(path), name, StringComparison.OrdinalIgnoreCase));
                if (match != null)
                    return match;
            }
        }
        catch
        {
            // Ignore probing failures; the caller will report a missing image.
        }
        return null;
    }

    private static string Get(Dictionary<string, string> values, string key) =>
        values.TryGetValue(key, out string? value) ? value.Trim() : "";

    private static string FirstNonEmpty(params string[] values) =>
        values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v)) ?? "";

    private static string CleanValue(string value)
    {
        string trimmed = value.Trim();
        if (trimmed.Length >= 2 &&
            ((trimmed[0] == '"' && trimmed[^1] == '"') || (trimmed[0] == '\'' && trimmed[^1] == '\'')))
            trimmed = trimmed[1..^1].Trim();
        return trimmed;
    }

    private static bool ParseBool(string value, bool defaultValue)
    {
        if (string.IsNullOrWhiteSpace(value)) return defaultValue;
        value = CleanValue(value);
        return value.Equals("true", StringComparison.OrdinalIgnoreCase)
            || value.Equals("yes", StringComparison.OrdinalIgnoreCase)
            || value == "1";
    }

    private static ulong ParseNumber(string value)
    {
        value = CleanValue(value);
        if (string.IsNullOrWhiteSpace(value)) return 0;
        if (value.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            return ulong.TryParse(value[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ulong hex)
                ? hex : 0;
        }
        return ulong.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong number)
            ? number : 0;
    }
}
