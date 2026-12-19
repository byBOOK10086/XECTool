using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace WpfApp1;

public sealed class MtkWorkspaceRequest
{
    public MtkBundle? Bundle { get; set; }
    public string Mode { get; set; } = "BROM";
    public string? PreloaderOverridePath { get; set; }
    public string? Da1OverridePath { get; set; }
    public string? Da2OverridePath { get; set; }
    public string? AuthOverridePath { get; set; }
    public MtkScatterDocument? Scatter { get; set; }
    public string OutputParentDirectory { get; set; } = "";
    public bool CopyImages { get; set; } = true;
    public IReadOnlyList<MtkScatterPartition> SelectedPartitions { get; set; } =
        Array.Empty<MtkScatterPartition>();
}

public sealed class MtkWorkspaceComponent
{
    public string Role { get; set; } = "";
    public string RoleLabel { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public bool IsCustom { get; set; }
    public string SourceName { get; set; } = "";
    public string? SourcePath { get; set; }
    public string? BuiltinFileName { get; set; }
    public string TargetRelativePath { get; set; } = "";
    public long Size { get; set; }
    public string Sha256 { get; set; } = "";

    public string SourceDisplay => IsCustom ? (SourcePath ?? "") : $"内置 · {BuiltinFileName}";
}

public sealed class MtkWorkspacePlan
{
    public MtkBundle? Bundle { get; set; }
    public string Mode { get; set; } = "BROM";
    public MtkScatterDocument? Scatter { get; set; }
    public MtkWorkspaceComponent? Preloader { get; set; }
    public MtkWorkspaceComponent? Da1 { get; set; }
    public MtkWorkspaceComponent? Da2 { get; set; }
    public List<MtkWorkspaceComponent> AuthFiles { get; set; } = new();
    public List<MtkWorkspaceComponent> PayloadFiles { get; set; } = new();
    public List<MtkScatterPartition> SelectedPartitions { get; set; } = new();
    public List<string> Errors { get; set; } = new();
    public List<string> Warnings { get; set; } = new();
    public bool IsValid => Errors.Count == 0;
    public string ScatterTargetName { get; set; } = "";
}

public sealed class MtkWorkspaceResult
{
    public string RootDirectory { get; init; } = "";
    public string ManifestPath { get; init; } = "";
    public string ReadmePath { get; init; } = "";
    public List<string> Files { get; init; } = new();
    public List<string> Warnings { get; init; } = new();
    public MtkWorkspacePlan Plan { get; init; } = new();
}

public static class MtkFlashWorkspaceBuilder
{
    private static readonly HashSet<string> PayloadRoles = new(StringComparer.OrdinalIgnoreCase)
    {
        "DA_X", "DA_XML", "EXTLOADER", "BROM_PAYLOAD", "ESPRESSO", "ESPRESSO_CONFIG"
    };

    public static MtkWorkspacePlan BuildPlan(MtkWorkspaceRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var plan = new MtkWorkspacePlan
        {
            Bundle = request.Bundle,
            Mode = string.Equals(request.Mode, "Preloader", StringComparison.OrdinalIgnoreCase)
                ? "Preloader"
                : "BROM",
            Scatter = request.Scatter
        };

        if (request.Bundle == null)
        {
            plan.Errors.Add("请先在内置授权库中选择一个授权包。");
            return plan;
        }
        MtkBundle bundle = request.Bundle;

        plan.Preloader = ResolveSingle(
            bundle, "PRELOADER", "Preloader", "preloader/preloader.img",
            request.PreloaderOverridePath, plan);
        plan.Da1 = ResolveSingle(
            bundle, "DA1", "DA1", "da/DA1.bin", request.Da1OverridePath, plan);
        plan.Da2 = ResolveSingle(
            bundle, "DA2", "DA2", "da/DA2.bin", request.Da2OverridePath, plan);

        if (plan.Preloader == null)
            plan.Errors.Add("未找到 Preloader：请选择 Preloader 镜像，或使用带内置 Preloader 的授权包（当前仅个别授权包内置）。");
        if (plan.Da1 == null)
            plan.Errors.Add("未找到 DA1：请选择 DA1 文件，或确认授权包包含 *_DA1.bin。");
        if (plan.Da2 == null)
            plan.Errors.Add("未找到 DA2：请选择 DA2 文件，或确认授权包包含 *_DA2.bin。");

        var usedAuthNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (MtkBundleFile file in bundle.Files.Where(f => f.Role == "AUTH"))
        {
            string target = UniqueFileName("auth", MtkDisplay.SanitizeFileName(file.Name), usedAuthNames);
            plan.AuthFiles.Add(new MtkWorkspaceComponent
            {
                Role = "AUTH",
                RoleLabel = file.RoleLabel,
                DisplayName = file.Name,
                IsCustom = false,
                SourceName = file.Name,
                BuiltinFileName = file.Name,
                TargetRelativePath = target,
                Size = file.Size,
                Sha256 = file.Sha256
            });
        }

        if (!string.IsNullOrWhiteSpace(request.AuthOverridePath))
        {
            string authPath = Path.GetFullPath(request.AuthOverridePath);
            if (!File.Exists(authPath))
            {
                plan.Errors.Add("自定义授权文件不存在：" + authPath);
            }
            else
            {
                string safeName = MtkDisplay.SanitizeFileName(authPath);
                string target = UniqueFileName("auth", safeName, usedAuthNames);
                plan.AuthFiles.Add(new MtkWorkspaceComponent
                {
                    Role = "AUTH",
                    RoleLabel = "SLA / BROM 认证文件（自定义）",
                    DisplayName = Path.GetFileName(authPath),
                    IsCustom = true,
                    SourceName = Path.GetFileName(authPath),
                    SourcePath = authPath,
                    TargetRelativePath = target,
                    Size = SafeFileLength(authPath),
                    Sha256 = SafeFileSha256(authPath)
                });
            }
        }

        if (plan.AuthFiles.Count == 0)
            plan.Warnings.Add("当前授权包未内置 .auth 认证文件；若目标设备启用了 SLA/DAA，请同时补充对应的认证文件。");

        var usedPayloadNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (MtkBundleFile file in bundle.Files.Where(f =>
                     PayloadRoles.Contains(f.Role)))
        {
            string target = UniqueFileName("payload", MtkDisplay.SanitizeFileName(file.Name), usedPayloadNames);
            plan.PayloadFiles.Add(new MtkWorkspaceComponent
            {
                Role = file.Role,
                RoleLabel = file.RoleLabel,
                DisplayName = file.Name,
                IsCustom = false,
                SourceName = file.Name,
                BuiltinFileName = file.Name,
                TargetRelativePath = target,
                Size = file.Size,
                Sha256 = file.Sha256
            });
        }

        if (request.Scatter == null)
        {
            plan.Errors.Add("请先载入 MTK Scatter 文件并完成分区解析。");
        }
        else
        {
            MtkScatterDocument scatter = request.Scatter;
            plan.ScatterTargetName = MtkDisplay.SanitizeFileName(
                string.IsNullOrWhiteSpace(scatter.ScatterPath)
                    ? "scatter.txt"
                    : Path.GetFileName(scatter.ScatterPath));
            plan.SelectedPartitions = request.SelectedPartitions
                .Where(p => p.IsSelected)
                .ToList();

            if (plan.SelectedPartitions.Count == 0)
                plan.Errors.Add("Scatter 中尚未勾选任何要刷写的分区。");

            foreach (MtkScatterPartition partition in plan.SelectedPartitions)
            {
                if (!partition.HasImage)
                {
                    plan.Errors.Add($"分区 {partition.PartitionName} 没有关联镜像文件。");
                    continue;
                }
                if (!partition.FileExists)
                {
                    plan.Errors.Add(
                        $"分区 {partition.PartitionName} 的镜像缺失：{partition.FileName}");
                    continue;
                }
                if (partition.SizeExceedsPartition)
                {
                    plan.Warnings.Add(
                        $"分区 {partition.PartitionName} 的镜像大小（{MtkDisplay.FormatBytes(partition.ActualFileSize)}）超过 Scatter 分区大小（{MtkDisplay.FormatBytes((long)Math.Min(partition.PartitionSize, long.MaxValue))}）。");
                }
            }

            if (!string.IsNullOrWhiteSpace(scatter.Platform) && !bundle.MatchesPlatform(scatter.Platform))
            {
                plan.Warnings.Add(
                    $"Scatter 平台（{scatter.Platform}）与授权包平台（{bundle.ChipLabel}）不一致，请确认机型与 DA/Preloader 是否匹配。");
            }
        }

        return plan;
    }

    public static async Task<MtkWorkspaceResult> BuildWorkspaceAsync(
        MtkWorkspaceRequest request,
        Action<string>? log = null,
        Action<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        MtkWorkspacePlan plan = BuildPlan(request);
        if (!plan.IsValid)
            throw new InvalidOperationException(string.Join("\n", plan.Errors));

        string parent = request.OutputParentDirectory?.Trim() ?? "";
        if (string.IsNullOrWhiteSpace(parent))
            throw new InvalidOperationException("请先选择输出目录。");

        return await Task.Run(
            () => BuildWorkspaceCore(request, plan, parent, log, progress, cancellationToken),
            cancellationToken).ConfigureAwait(false);
    }

    private static MtkWorkspaceResult BuildWorkspaceCore(
        MtkWorkspaceRequest request,
        MtkWorkspacePlan plan,
        string parentDirectory,
        Action<string>? log,
        Action<string>? progress,
        CancellationToken cancellationToken)
    {
        MtkBundle bundle = plan.Bundle!;
        MtkScatterDocument scatter = plan.Scatter!;
        string parentFull = Path.GetFullPath(parentDirectory);
        Directory.CreateDirectory(parentFull);

        string chipToken = MtkDisplay.SanitizeFileName(bundle.Chips.FirstOrDefault() ?? "MTK");
        string folderName = $"MTK_{chipToken}_{DateTime.Now:yyyyMMdd_HHmmss}";
        string root = Path.Combine(parentFull, folderName);
        int suffix = 2;
        while (Directory.Exists(root) || File.Exists(root))
            root = Path.Combine(parentFull, $"{folderName}_{suffix++}");
        Directory.CreateDirectory(root);

        var files = new List<string>();

        void Log(string message) => log?.Invoke(message);
        void Report(string message) => progress?.Invoke(message);

        string WriteComponent(MtkWorkspaceComponent component)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string target = Path.Combine(root, component.TargetRelativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            if (component.IsCustom)
            {
                File.Copy(component.SourcePath!, target, overwrite: true);
                Log($"写入 {component.TargetRelativePath} ← 自定义 {component.SourceName} ({MtkDisplay.FormatBytes(component.Size)})");
            }
            else
            {
                byte[] data = MtkAuthorizationLibrary.ReadFile(bundle.Id, component.BuiltinFileName!);
                File.WriteAllBytes(target, data);
                Log($"写入 {component.TargetRelativePath} ← 内置 {component.BuiltinFileName} ({MtkDisplay.FormatBytes(component.Size)})");
            }
            files.Add(target);
            return target;
        }

        Log($"输出目录：{root}");
        Log($"刷写模式：{plan.Mode} · 授权包：{bundle.DisplayName}");
        Report("写入 Preloader 与 DA...");

        WriteComponent(plan.Preloader!);
        WriteComponent(plan.Da1!);
        WriteComponent(plan.Da2!);
        foreach (MtkWorkspaceComponent component in plan.AuthFiles)
            WriteComponent(component);
        foreach (MtkWorkspaceComponent component in plan.PayloadFiles)
            WriteComponent(component);

        string scatterTarget = Path.Combine(root, "scatter", plan.ScatterTargetName);
        Directory.CreateDirectory(Path.GetDirectoryName(scatterTarget)!);
        File.Copy(scatter.ScatterPath, scatterTarget, overwrite: true);
        files.Add(scatterTarget);
        Log($"复制 Scatter → scatter/{plan.ScatterTargetName}");

        var partitionManifest = new List<Dictionary<string, object?>>();
        var copiedImagePaths = new Dictionary<MtkScatterPartition, string>();
        int imageIndex = 0;
        int imageTotal = plan.SelectedPartitions.Count;
        long copiedBytes = 0;

        foreach (MtkScatterPartition partition in plan.SelectedPartitions)
        {
            cancellationToken.ThrowIfCancellationRequested();
            imageIndex++;
            string? workspaceImage = null;
            if (request.CopyImages)
            {
                string partitionFolder = MtkDisplay.SanitizeFileName(partition.PartitionName);
                string fileName = MtkDisplay.SanitizeFileName(partition.FileName);
                string relative = Path.Combine("images", partitionFolder, fileName);
                string target = Path.Combine(root, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                Report($"复制镜像 {imageIndex}/{imageTotal}：{partition.PartitionName} ({MtkDisplay.FormatBytes(partition.ActualFileSize)})");
                File.Copy(partition.ResolvedPath, target, overwrite: true);
                workspaceImage = relative.Replace('\\', '/');
                copiedImagePaths[partition] = workspaceImage;
                files.Add(target);
                copiedBytes += partition.ActualFileSize;
            }

            partitionManifest.Add(new Dictionary<string, object?>
            {
                ["index"] = partition.Index,
                ["name"] = partition.PartitionName,
                ["file"] = partition.FileName,
                ["type"] = partition.Type,
                ["region"] = partition.Region,
                ["storage"] = partition.Storage,
                ["operationType"] = partition.OperationType,
                ["address"] = MtkDisplay.FormatAddress(partition.PhysicalStartAddress),
                ["partitionSize"] = partition.PartitionSize,
                ["imageSize"] = partition.ActualFileSize,
                ["imageSourcePath"] = partition.ResolvedPath,
                ["workspaceImage"] = workspaceImage
            });
        }
        if (request.CopyImages && imageTotal > 0)
            Log($"已复制 {imageTotal} 个分区镜像，共 {MtkDisplay.FormatBytes(copiedBytes)}。");

        object ComponentManifest(MtkWorkspaceComponent c) => new Dictionary<string, object?>
        {
            ["role"] = c.Role,
            ["roleLabel"] = c.RoleLabel,
            ["sourceName"] = c.SourceName,
            ["source"] = c.IsCustom ? "custom" : "builtin",
            ["sourcePath"] = c.IsCustom ? c.SourcePath : null,
            ["workspacePath"] = c.TargetRelativePath.Replace('\\', '/'),
            ["size"] = c.Size,
            ["sha256"] = c.Sha256
        };

        var manifest = new Dictionary<string, object?>
        {
            ["schemaVersion"] = 1,
            ["generator"] = "XECTool · MTK专区",
            ["createdAt"] = DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture),
            ["flashMode"] = plan.Mode,
            ["bundle"] = new Dictionary<string, object?>
            {
                ["id"] = bundle.Id,
                ["vendor"] = bundle.Vendor,
                ["vendorLabel"] = bundle.VendorLabel,
                ["chips"] = bundle.Chips,
                ["displayName"] = bundle.DisplayName,
                ["sourceArchive"] = MtkAuthorizationLibrary.Catalog.SourceArchive,
                ["sourceArchiveSha256"] = MtkAuthorizationLibrary.Catalog.SourceArchiveSha256
            },
            ["preloader"] = ComponentManifest(plan.Preloader!),
            ["da"] = new Dictionary<string, object?>
            {
                ["da1"] = ComponentManifest(plan.Da1!),
                ["da2"] = ComponentManifest(plan.Da2!)
            },
            ["auth"] = plan.AuthFiles.Select(ComponentManifest).ToList(),
            ["payloads"] = plan.PayloadFiles.Select(ComponentManifest).ToList(),
            ["scatter"] = new Dictionary<string, object?>
            {
                ["originalFile"] = scatter.ScatterPath,
                ["workspaceFile"] = $"scatter/{plan.ScatterTargetName}",
                ["platform"] = scatter.Platform,
                ["project"] = scatter.Project,
                ["storage"] = scatter.Storage,
                ["partitions"] = partitionManifest
            },
            ["imagesCopied"] = request.CopyImages,
            ["warnings"] = plan.Warnings
        };

        string manifestPath = Path.Combine(root, "mtk_flash_manifest.json");
        string manifestJson = JsonSerializer.Serialize(
            manifest,
            new JsonSerializerOptions
            {
                WriteIndented = true,
                Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            });
        File.WriteAllText(manifestPath, manifestJson + "\n", new UTF8Encoding(false));
        files.Add(manifestPath);
        Log("生成 mtk_flash_manifest.json");

        string readmePath = Path.Combine(root, "README.txt");
        string readme = BuildReadme(plan, root);
        File.WriteAllText(readmePath, readme, new UTF8Encoding(false));
        files.Add(readmePath);
        Log("生成 README.txt");
        Log($"工作区生成完成：{root}");
        return new MtkWorkspaceResult
        {
            RootDirectory = root,
            ManifestPath = manifestPath,
            ReadmePath = readmePath,
            Files = files,
            Warnings = plan.Warnings,
            Plan = plan
        };
    }

    private static string BuildReadme(MtkWorkspacePlan plan, string root)
    {
        MtkBundle bundle = plan.Bundle!;
        MtkScatterDocument scatter = plan.Scatter!;
        var sb = new StringBuilder();
        sb.AppendLine("XECTool · MTK专区 · MTK 模式刷写工作区");
        sb.AppendLine("================================================");
        sb.AppendLine();
        sb.AppendLine($"生成时间：{DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine($"刷写模式：{(plan.Mode == "Preloader" ? "Preloader（VCOM / 预加载器模式）" : "BROM（BootROM 模式）")}");
        sb.AppendLine($"授权包：{bundle.DisplayName}");
        sb.AppendLine($"平台：{bundle.ChipLabel}");
        sb.AppendLine($"Scatter：{scatter.Platform} / {scatter.Project}");
        sb.AppendLine();
        sb.AppendLine("目录结构");
        sb.AppendLine("--------");
        sb.AppendLine("  preloader/preloader.img   Preloader 引导镜像");
        sb.AppendLine("  da/DA1.bin                下载代理第一阶段（DA1）");
        sb.AppendLine("  da/DA2.bin                下载代理主阶段（DA2）");
        sb.AppendLine("  auth/                     SLA / BROM 认证文件（如有）");
        sb.AppendLine("  payload/                  协议扩展 / BROM / DA2 载荷（如有）");
        sb.AppendLine("  scatter/                  原始 MTK Scatter 文件副本");
        sb.AppendLine("  images/                   已勾选分区的镜像副本（如选择复制）");
        sb.AppendLine("  mtk_flash_manifest.json   机器可读的组件、校验值与分区清单");
        sb.AppendLine();
        sb.AppendLine("使用说明");
        sb.AppendLine("--------");
        sb.AppendLine("1. 本工作区把 Preloader、DA1、DA2、认证文件、协议载荷、Scatter 和所选分区镜像");
        sb.AppendLine("   按 MTK 模式刷写所需的结构整理在一起，并记录 SHA256 与原始来源。");
        sb.AppendLine("2. 在支持 MTK 模式的线刷工具中，按目标工具要求依次选择 Preloader、DA1、DA2（或对应");
        sb.AppendLine("   的合并 DA）、认证文件与 scatter/ 下的 Scatter；镜像位于 images/（或清单中的原路径）。");
        sb.AppendLine("3. 请先核对机型、平台、存储类型（EMMC / UFS）与 Scatter 分区地址，再执行任何写入。");
        sb.AppendLine("4. 本工作区只负责整理刷写要素，不包含设备通信驱动，也不会自动向设备写入数据。");
        sb.AppendLine();
        sb.AppendLine("重要提示");
        sb.AppendLine("--------");
        sb.AppendLine("• 刷写错误的分区、Preloader 或 DA 可能导致设备无法开机，请提前备份并确认文件来源。");
        sb.AppendLine("• auth/ 与 payload/ 中的文件涉及设备授权机制，请仅在您拥有或获授权维护的设备上使用。");
        sb.AppendLine("• 本目录中的文件来自用户提供的「授权文件..zip」及可选的自定义文件，请自行确认使用权限。");
        sb.AppendLine();
        if (plan.Warnings.Count > 0)
        {
            sb.AppendLine("本次生成的警告");
            sb.AppendLine("--------------");
            foreach (string warning in plan.Warnings)
                sb.AppendLine("• " + warning);
            sb.AppendLine();
        }
        sb.AppendLine("文件校验值见 mtk_flash_manifest.json。");
        return sb.ToString().Replace("\r\n", "\n");
    }

    private static MtkWorkspaceComponent? ResolveSingle(
        MtkBundle bundle,
        string role,
        string displayName,
        string targetRelativePath,
        string? overridePath,
        MtkWorkspacePlan plan)
    {
        if (!string.IsNullOrWhiteSpace(overridePath))
        {
            string fullPath;
            try
            {
                fullPath = Path.GetFullPath(overridePath);
            }
            catch (Exception ex)
            {
                plan.Errors.Add($"自定义 {displayName} 路径无效：{ex.Message}");
                return null;
            }
            if (!File.Exists(fullPath))
            {
                plan.Errors.Add($"自定义 {displayName} 文件不存在：{fullPath}");
                return null;
            }
            return new MtkWorkspaceComponent
            {
                Role = role,
                RoleLabel = displayName,
                DisplayName = Path.GetFileName(fullPath),
                IsCustom = true,
                SourceName = Path.GetFileName(fullPath),
                SourcePath = fullPath,
                TargetRelativePath = targetRelativePath,
                Size = SafeFileLength(fullPath),
                Sha256 = SafeFileSha256(fullPath)
            };
        }

        MtkBundleFile? builtin = bundle.FindFile(role);
        if (builtin == null)
            return null;
        return new MtkWorkspaceComponent
        {
            Role = role,
            RoleLabel = displayName,
            DisplayName = builtin.Name,
            IsCustom = false,
            SourceName = builtin.Name,
            BuiltinFileName = builtin.Name,
            TargetRelativePath = targetRelativePath,
            Size = builtin.Size,
            Sha256 = builtin.Sha256
        };
    }

    private static string UniqueFileName(string folder, string fileName, HashSet<string> used)
    {
        string stem = Path.GetFileNameWithoutExtension(fileName);
        string extension = Path.GetExtension(fileName);
        string candidate = fileName;
        int index = 2;
        while (!used.Add(candidate))
            candidate = $"{stem}_{index++}{extension}";
        return Path.Combine(folder, candidate).Replace('\\', '/');
    }

    private static long SafeFileLength(string path)
    {
        try { return new FileInfo(path).Length; }
        catch { return 0; }
    }

    private static string SafeFileSha256(string path)
    {
        try
        {
            using FileStream stream = File.OpenRead(path);
            return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
        }
        catch
        {
            return "";
        }
    }
}
