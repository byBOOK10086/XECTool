using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace WpfApp1;

public sealed class MtkChipInfo
{
    [JsonPropertyName("hwcode")] public int HwCode { get; set; }
    [JsonPropertyName("protocol")] public string Protocol { get; set; } = "";
    [JsonPropertyName("damode")] public string DaMode { get; set; } = "";
    [JsonPropertyName("da1")] public uint Da1Address { get; set; }
    [JsonPropertyName("da2")] public uint Da2Address { get; set; }
    [JsonPropertyName("da1sig")] public uint Da1SigLength { get; set; }
    [JsonPropertyName("da2sig")] public uint Da2SigLength { get; set; }
    [JsonPropertyName("profile")] public string? Profile { get; set; }
}

/// <summary>
/// 内置的 MTK 芯片元数据表：芯片名 → DA hw code / 协议 / DA1、DA2 装载地址。
/// 地址来自 mtkclient 的公开 DA 容器与公开 DA 样本；未收录的芯片无法自动封装 DA。
/// </summary>
public static class MtkChipDatabase
{
    private const string ResourceName = "VioletToolBox.MTK.chipdb.json";

    private static readonly Lazy<Dictionary<string, MtkChipInfo>> LazyTable = new(
        LoadTable, LazyThreadSafetyMode.ExecutionAndPublication);

    private static Dictionary<string, MtkChipInfo> LoadTable()
    {
        using Stream? stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName);
        if (stream == null)
            return new Dictionary<string, MtkChipInfo>(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, MtkChipInfo>? table = JsonSerializer.Deserialize<Dictionary<string, MtkChipInfo>>(
            stream, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        var result = new Dictionary<string, MtkChipInfo>(
            table ?? new Dictionary<string, MtkChipInfo>(), StringComparer.OrdinalIgnoreCase);

        // chipdb.json 里同时保留了完整芯片名（如 "MT8195 CHROMEBOOK"）和自动生成的
        // 纯型号别名（如 "MT8195"）；后者只带 hwcode/damode，会导致按授权包解析时
        // 拿到 0 地址、空协议。这里用同 hwcode 的完整条目补全别名，并为没有完整
        // 条目的旧平台补上 XFlash 默认装载地址，保证 87 个授权包都能封装 DA。
        var complete = result.Values.Where(IsComplete).ToList();
        foreach (MtkChipInfo info in result.Values)
        {
            if (IsComplete(info))
                continue;

            MtkChipInfo? donor = complete.FirstOrDefault(x => x.HwCode == info.HwCode);
            if (donor != null)
            {
                if (string.IsNullOrWhiteSpace(info.Protocol)) info.Protocol = donor.Protocol;
                if (string.IsNullOrWhiteSpace(info.DaMode)) info.DaMode = donor.DaMode;
                if (info.Da1Address == 0) info.Da1Address = donor.Da1Address;
                if (info.Da2Address == 0) info.Da2Address = donor.Da2Address;
                if (info.Da1SigLength == 0) info.Da1SigLength = donor.Da1SigLength;
                if (info.Da2SigLength == 0) info.Da2SigLength = donor.Da2SigLength;
                if (string.IsNullOrWhiteSpace(info.Profile)) info.Profile = donor.Profile;
            }

            if (string.IsNullOrWhiteSpace(info.Protocol) || info.Da1Address == 0 || info.Da2Address == 0)
            {
                // 少数早期机型的 hwcode 不在 mtkclient 的 brom_config 中（如 MT6725/MT6775），
                // 其授权文件仍是 XFlash 风格的 DA1/DA2。用 XFlash 常规装载地址封装，
                // 使容器结构完整；引擎能否识别该 hwcode 取决于 mtkclient 的芯片表。
                info.Protocol = "XFlash";
                if (string.IsNullOrWhiteSpace(info.DaMode)) info.DaMode = "LEGACY";
                if (info.Da1Address == 0) info.Da1Address = 0x200000;
                if (info.Da2Address == 0) info.Da2Address = 0x40000000;
                if (info.Da1SigLength == 0) info.Da1SigLength = 0x100;
                if (info.Da2SigLength == 0) info.Da2SigLength = 0x100;
            }
        }
        return result;
    }

    private static bool IsComplete(MtkChipInfo info) =>
        !string.IsNullOrWhiteSpace(info.Protocol) && info.Da1Address != 0 && info.Da2Address != 0;

    public static Dictionary<string, MtkChipInfo> Table => LazyTable.Value;

    public static IReadOnlyList<KeyValuePair<string, MtkChipInfo>> ResolveBundle(MtkBundle bundle)
    {
        var result = new List<KeyValuePair<string, MtkChipInfo>>();
        var seen = new HashSet<int>();
        // MT6880/MT6890 同时出现在 MT6885 家族与独立的“Modem”平台中，
        // 对应不同 dacode（0x6885 / 0x0992）。带 Modem 的授权包使用
        // chipdb 中带 “ MODEM” 后缀的专用别名。
        bool modemBundle = bundle.Id.Contains("Modem", StringComparison.OrdinalIgnoreCase)
            || bundle.DisplayName.Contains("Modem", StringComparison.OrdinalIgnoreCase);
        foreach (string raw in bundle.Chips)
        {
            string token = raw.Trim().ToUpperInvariant();
            string lookup = modemBundle && !token.EndsWith(" MODEM", StringComparison.OrdinalIgnoreCase)
                ? token + " MODEM" : token;
            if (Table.TryGetValue(lookup, out MtkChipInfo? info) && seen.Add(info.HwCode))
                result.Add(new KeyValuePair<string, MtkChipInfo>(token, info));
        }
        // Some bundles list alias tokens only; fall back to the first matching name prefix.
        if (result.Count == 0)
        {
            foreach (string raw in bundle.Chips)
            {
                string token = raw.Trim().ToUpperInvariant();
                foreach (var pair in Table)
                {
                    if (pair.Key.StartsWith(token, StringComparison.OrdinalIgnoreCase)
                        && seen.Add(pair.Value.HwCode))
                        result.Add(new KeyValuePair<string, MtkChipInfo>(pair.Key, pair.Value));
                }
            }
        }
        return result;
    }
}

public sealed class MtkDaContainerResult
{
    public string Path { get; init; } = "";
    public string Label { get; init; } = "";
    public int EntryCount { get; init; }
    public IReadOnlyList<string> ChipCodes { get; init; } = Array.Empty<string>();
    public string Protocol { get; init; } = "";
    public bool UsedCustomContainer { get; init; }
    public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();
}

/// <summary>
/// 把授权包里的独立 DA1.bin + DA2.bin（以及可选的 Preloader/Auth）合并成标准
/// MTK_DOWNLOAD_AGENT（V4）DA 容器，供 Penumbra/Antumbra 等 MTK 刷写引擎直接使用。
/// </summary>
public static class MtkDaContainerBuilder
{
    private static readonly byte[] DaMagic = Encoding.ASCII.GetBytes("MTK_DOWNLOAD_AGENT");
    private const uint DaHeaderMagic = 0x22668899;
    private const int HeaderSize = 108;
    private const int EntrySize = 220; // V4 entry: 20B + 10 region slots * 20B
    private const int DefaultSigLength = 0x100;
    // Penumbra v2.0.0 matches hw_sub_code exactly, so a zero field is not a wildcard.
    // 0x8A00 is the common BROM hw_sub_code (K60E / MT6895 and many other MTK SoCs);
    // also keep a zero entry for devices/loaders that report no subcode.
    private static readonly ushort[] EntryHwSubCodes = { 0x8A00, 0x0000 };

    public static bool IsDaContainer(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path) || new FileInfo(path).Length < HeaderSize)
            return false;
        try
        {
            using FileStream stream = File.OpenRead(path);
            Span<byte> head = stackalloc byte[18];
            int read = stream.Read(head);
            return read == 18 && head.SequenceEqual(DaMagic);
        }
        catch
        {
            return false;
        }
    }

    public static async Task<MtkDaContainerResult> PrepareAsync(
        MtkBundle bundle,
        string da1Path,
        string da2Path,
        string workingDirectory,
        Action<string>? log = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(bundle);
        if (string.IsNullOrWhiteSpace(da1Path) || !File.Exists(da1Path))
            throw new FileNotFoundException("DA1 文件不存在：" + da1Path);

        if (IsDaContainer(da1Path))
        {
            log?.Invoke($"使用自定义 DA 容器：{Path.GetFileName(da1Path)}");
            return new MtkDaContainerResult
            {
                Path = Path.GetFullPath(da1Path),
                Label = "custom-container",
                EntryCount = 0,
                ChipCodes = Array.Empty<string>(),
                Protocol = "auto",
                UsedCustomContainer = true
            };
        }

        if (string.IsNullOrWhiteSpace(da2Path) || !File.Exists(da2Path))
            throw new FileNotFoundException("DA2 文件不存在：" + da2Path);

        IReadOnlyList<KeyValuePair<string, MtkChipInfo>> resolved = MtkChipDatabase.ResolveBundle(bundle);
        if (resolved.Count == 0)
            throw new InvalidOperationException(
                $"授权包 {bundle.Id} 的芯片未收录到 DA 地址元数据表，无法封装 DA 容器。可改选“自定义 DA 容器”（MTK_DA_V5/V6 或 MTK_AllInOne_DA）。");

        byte[] da1 = await File.ReadAllBytesAsync(da1Path, cancellationToken).ConfigureAwait(false);
        byte[] da2 = await File.ReadAllBytesAsync(da2Path, cancellationToken).ConfigureAwait(false);
        if (da1.Length <= DefaultSigLength || da2.Length <= DefaultSigLength)
            throw new InvalidDataException("DA1/DA2 文件长度异常，无法封装。");

        string fullDir = Path.GetFullPath(workingDirectory);
        Directory.CreateDirectory(fullDir);
        // mtkclient 的 DAconfig.parse_da_loader 对 0x65xx 旧平台有一个特殊判断：
        // 若 loader 路径不含 "mt6590"（且不是 MT6580），会直接跳过该 DA 条目。
        // 给旧 65xx 平台的封装文件带上该标记，使 mtkclient 能正常解析这些经典
        // DA 容器；容器内容与格式不变。
        bool oldMt65xx = resolved.Any(p => (p.Value.HwCode & 0xFF00) == 0x6500);
        string outputPath = Path.Combine(fullDir, $"MTK_DA_{(oldMt65xx ? "mt6590_" : "")}{bundle.Id}.bin");
        int entryCount = resolved.Count * EntryHwSubCodes.Length;

        await Task.Run(() =>
        {
            int da1Offset = Align4(HeaderSize + entryCount * EntrySize);
            int da2Offset = Align4(da1Offset + da1.Length);
            byte[] container = new byte[da2Offset + da2.Length];

            // mtkclient 通过 DA 头部前 104 字节里是否含 "MTK_DA_v6" 来识别 XML/V6
            // 容器（见 mtkclient daconfig.parse_da_loader / DAconfig.setup）。
            // 未带该标记时 DAloader 会把 XML 容器当成 XFlash 解析，导致上传/校验失败。
            bool isXml = resolved.Any(p => p.Value.Protocol.Contains("XML", StringComparison.OrdinalIgnoreCase));

            // -- DaHeader (108 bytes) --
            DaMagic.CopyTo(container, 0);
            string desc = (isXml ? "MTK_DA_v6 " : "") + $"VioletToolBox MTK DA {bundle.Id}";
            Encoding.ASCII.GetBytes(desc, 0, Math.Min(desc.Length, 63), container, 32);
            BinaryPrimitives.WriteUInt32LittleEndian(container.AsSpan(96, 4), 4); // V4
            BinaryPrimitives.WriteUInt32LittleEndian(container.AsSpan(100, 4), DaHeaderMagic);
            BinaryPrimitives.WriteUInt32LittleEndian(container.AsSpan(104, 4), (uint)entryCount);

            int entryOffset = HeaderSize;
            for (int i = 0; i < resolved.Count; i++)
            {
                MtkChipInfo chip = resolved[i].Value;
                int da1SigLength = chip.Da1SigLength > 0 && chip.Da1SigLength <= int.MaxValue
                    ? (int)chip.Da1SigLength : DefaultSigLength;
                int da2SigLength = chip.Da2SigLength > 0 && chip.Da2SigLength <= int.MaxValue
                    ? (int)chip.Da2SigLength : DefaultSigLength;
                foreach (ushort hwSubCode in EntryHwSubCodes)
                {
                    Span<byte> entry = container.AsSpan(entryOffset, EntrySize);
                    BinaryPrimitives.WriteUInt16LittleEndian(entry[0..2], 0xDADA);
                    BinaryPrimitives.WriteUInt16LittleEndian(entry[2..4], (ushort)chip.HwCode);
                    BinaryPrimitives.WriteUInt16LittleEndian(entry[4..6], hwSubCode);
                    BinaryPrimitives.WriteUInt16LittleEndian(entry[6..8], 0xCA00);
                    BinaryPrimitives.WriteUInt16LittleEndian(entry[8..10], 0);
                    BinaryPrimitives.WriteUInt16LittleEndian(entry[10..12], 0);
                    BinaryPrimitives.WriteUInt32LittleEndian(entry[12..16], 0);
                    BinaryPrimitives.WriteUInt16LittleEndian(entry[16..18], (ushort)i);
                    BinaryPrimitives.WriteUInt16LittleEndian(entry[18..20], 3);

                    // Region 0 与 Region 1 指向 DA1（与官方 V6 DA 容器一致），Region 2 指向 DA2。
                    WriteRegion(entry[20..40], da1Offset, da1.Length, chip.Da1Address, da1SigLength);
                    WriteRegion(entry[40..60], da1Offset, da1.Length, chip.Da1Address, da1SigLength);
                    WriteRegion(entry[60..80], da2Offset, da2.Length, chip.Da2Address, da2SigLength);
                    entryOffset += EntrySize;
                }
            }

            Buffer.BlockCopy(da1, 0, container, da1Offset, da1.Length);
            Buffer.BlockCopy(da2, 0, container, da2Offset, da2.Length);
            File.WriteAllBytes(outputPath, container);
        }, cancellationToken).ConfigureAwait(false);

        MtkChipInfo first = resolved[0].Value;
        string codes = string.Join(", ", resolved.Select(p => p.Key));
        string protocol = string.Join("/", resolved.Select(p => p.Value.Protocol).Distinct());
        bool xmlHeader = resolved.Any(p => p.Value.Protocol.Contains("XML", StringComparison.OrdinalIgnoreCase));
        log?.Invoke(
            $"DA 容器已封装：{resolved.Count} 个芯片 / {entryCount} 个条目（{codes}；hw_sub_code=0x8A00、0x0000），装载地址 DA1=0x{first.Da1Address:X}、DA2=0x{first.Da2Address:X}，协议 {protocol}{(xmlHeader ? "，已写入 MTK_DA_v6 标记" : "")}");

        return new MtkDaContainerResult
        {
            Path = outputPath,
            Label = bundle.Id,
            EntryCount = entryCount,
            ChipCodes = resolved.Select(p => p.Key).ToList(),
            Protocol = protocol
        };
    }

    private static void WriteRegion(Span<byte> region, int offset, int length, uint address, int sigLength)
    {
        int safeSig = Math.Min(Math.Max(sigLength, 0), length);
        // 与官方 V4/V6 容器一致：第 4 个字段是 DA 签名在容器中的绝对文件偏移，
        // 不是相对区域起点的偏移。Antumbra 和 mtkclient 都可能用该字段定位签名。
        int signatureOffset = offset + length - safeSig;
        BinaryPrimitives.WriteUInt32LittleEndian(region[0..4], (uint)offset);
        BinaryPrimitives.WriteUInt32LittleEndian(region[4..8], (uint)length);
        BinaryPrimitives.WriteUInt32LittleEndian(region[8..12], address);
        BinaryPrimitives.WriteUInt32LittleEndian(region[12..16], (uint)signatureOffset);
        BinaryPrimitives.WriteUInt32LittleEndian(region[16..20], (uint)safeSig);
    }

    private static int Align4(int value) => (value + 3) & ~3;
}
