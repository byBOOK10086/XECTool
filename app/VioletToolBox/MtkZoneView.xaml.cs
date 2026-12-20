using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Media;
using Microsoft.Win32;
using WpfBrush = System.Windows.Media.Brush;
using WpfColor = System.Windows.Media.Color;
using MessageBox = System.Windows.MessageBox;
using Button = System.Windows.Controls.Button;
using TextBox = System.Windows.Controls.TextBox;
using OpenFileDialog = Microsoft.Win32.OpenFileDialog;

namespace WpfApp1
{
    public partial class MtkZoneView : System.Windows.Controls.UserControl
    {
        private enum MtkLogKind
        {
            Info,
            Success,
            Warning,
            Error
        }

        private static readonly SolidColorBrush MtkOkBrush = new(WpfColor.FromRgb(0x15, 0x80, 0x3D));
        private static readonly SolidColorBrush MtkWarnBrush = new(WpfColor.FromRgb(0xB4, 0x53, 0x09));
        private static readonly SolidColorBrush MtkBadBrush = new(WpfColor.FromRgb(0xDC, 0x26, 0x26));
        private static readonly SolidColorBrush MtkMutedBrush = new(WpfColor.FromRgb(0x64, 0x74, 0x8B));
        private static readonly SolidColorBrush MtkInfoBrush = new(WpfColor.FromRgb(0x33, 0x41, 0x55));
        private static readonly SolidColorBrush MtkTimestampBrush = new(WpfColor.FromRgb(0x94, 0xA3, 0xB8));
        private static readonly SolidColorBrush MtkAccentBrush = new(WpfColor.FromRgb(0x7C, 0x3A, 0xED));

        private bool _mtkInitialized;
        private bool _mtkBusy;
        private bool _mtkSuppressBundleSelection;
        private string _mtkEngine = "antumbra";
        private List<MtkBundle> _mtkAllBundles = new();
        private MtkBundle? _mtkSelectedBundle;
        private string _mtkWorkRoot = "";
        private string _mtkBundleDir = "";
        private string _mtkPreloaderPath = "";
        private string _mtkDa1Path = "";
        private string _mtkDa2Path = "";
        private string _mtkAuthPath = "";
        private int _mtkBundleLoadVersion;
        private MtkScatterDocument? _mtkScatterDocument;
        private readonly ObservableCollection<MtkPartitionRow> _mtkPartitionRows = new();
        private ICollectionView? _mtkPartitionView;
        private string _mtkSearchText = "";
        private CancellationTokenSource? _mtkOperationCts;
        private string _mtkBackupRoot = "";
        private Window? OwnerWindow => Window.GetWindow(this);

        /// <summary>外壳状态栏用：当前引擎名称与设备状态。</summary>
        public string EngineLabel => IsMtkClientEngine ? "mtkclient 深刷（通用）" : "Antumbra（通用）";
        public string DeviceStatusText => MtkDeviceStatusTextBlock?.Text ?? "";
        public event EventHandler? EngineLabelChanged;
        public event EventHandler? DeviceStatusChanged;

        public MtkZoneView()
        {
            InitializeComponent();
            MtkPartitionSearchBox.TextChanged += (_, _) => UpdateMtkSearchPlaceholder();
            MtkPartitionSearchBox.GotFocus += (_, _) => UpdateMtkSearchPlaceholder();
            MtkPartitionSearchBox.LostFocus += (_, _) => UpdateMtkSearchPlaceholder();
            Loaded += (_, _) =>
            {
                UpdateMtkSearchPlaceholder();
                InitializeMtkZone();
            };
        }

        private void UpdateMtkSearchPlaceholder()
        {
            if (MtkSearchPlaceholder == null || MtkPartitionSearchBox == null)
                return;
            bool empty = string.IsNullOrEmpty(MtkPartitionSearchBox.Text);
            MtkSearchPlaceholder.Visibility = empty && !MtkPartitionSearchBox.IsKeyboardFocusWithin
                ? Visibility.Visible
                : Visibility.Collapsed;
        }

        private async void InitializeMtkZone()
        {
            if (_mtkInitialized)
                return;
            try
            {
                MtkCatalog catalog = MtkAuthorizationLibrary.Catalog;
                _mtkAllBundles = catalog.Bundles.ToList();
                _mtkWorkRoot = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "XECTool", "MTK");
                _mtkBackupRoot = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                    "XECTool", "MTK", "backup");
                Directory.CreateDirectory(_mtkWorkRoot);
                Directory.CreateDirectory(_mtkBackupRoot);
                MtkBackupDirTextBox.Text = _mtkBackupRoot;

                _mtkPartitionView = CollectionViewSource.GetDefaultView(_mtkPartitionRows);
                _mtkPartitionView.Filter = o => o is MtkPartitionRow row && MtkRowMatches(row);
                MtkPartitionGrid.ItemsSource = _mtkPartitionView;

                _mtkSuppressBundleSelection = true;
                MtkBundleComboBox.ItemsSource = _mtkAllBundles;
                MtkBundleComboBox.DisplayMemberPath = "DisplayName";
                MtkBundle? defaultBundle = _mtkAllBundles.FirstOrDefault(b =>
                    b.Id.StartsWith("Comm_MT6895_", StringComparison.OrdinalIgnoreCase))
                    ?? _mtkAllBundles.FirstOrDefault();
                if (defaultBundle != null)
                    MtkBundleComboBox.SelectedItem = defaultBundle;
                _mtkSuppressBundleSelection = false;
                MtkEngineComboBox.SelectedIndex = 0;

                int vendorCount = _mtkAllBundles.Select(b => b.Vendor).Distinct(StringComparer.OrdinalIgnoreCase).Count();
                MtkStatBundlesTextBlock.Text = $"{catalog.BundleCount} 个授权包";
                MtkStatFilesTextBlock.Text = $"{catalog.FileCount} 个文件";
                MtkStatVendorsTextBlock.Text = $"{vendorCount} 个来源";
                _mtkInitialized = true;
                MtkLogTextBox.Document.Blocks.Clear();

                AppendMtkLog(
                    $"MTK 引擎：Antumbra（通用）· {(MtkAntumbraEngine.IsAvailable ? "已就绪" : "缺失")}；mtkclient 深刷引擎（通用）· {(MtkClientEnginePaths.IsAvailable ? "已就绪" : "缺失")}{(MtkClientEnginePaths.HasMt6991Assets ? "，MT6991 专属 OPLUS 深刷资产已配" : "，MT6991 专属深刷资产缺失")} · 内置 {catalog.BundleCount} 个授权包 / {catalog.FileCount} 个 DA 文件",
                    MtkAntumbraEngine.IsAvailable && MtkClientEnginePaths.IsAvailable ? MtkLogKind.Success : MtkLogKind.Warning);
                AppendMtkLog("提示：所有授权包都可使用 mtkclient 深刷引擎读取；它会按所选授权包自动封装 DA，并传入包内 Auth/Preloader（无 Auth 的平台若启用 DAA/SLA 仍可能被拒）。选择一加 MT6991 时自动使用内置 OPLUS 深刷资产。");
                AppendMtkLog("流程：载入全量包 Scatter 会自动匹配授权包/DA 与固件包内 Preloader；也可手动选择授权包 → 连接设备 → 读取分区表 / 备份 / 写入分区。");
                AppendMtkLog("救砖：设备无法开机时，在 Scatter 行载入全量包的 Scatter，然后直接点击橙色“全量刷写”，按 Scatter 地址全量写入所有镜像，无需先读取设备分区表。");
                _ = Task.Run(() =>
                {
                    MtkArchiveVerification verification = MtkAuthorizationLibrary.VerifyArchive();
                    RunOnMtkUi(() => AppendMtkLog(verification.Message,
                        verification.IsValid ? MtkLogKind.Success : MtkLogKind.Error));
                });

                UpdateMtkDeviceStatus("未连接 · 让手机进入 BROM / Preloader 模式后点击“读取分区表”", MtkMutedBrush);
                UpdateMtkPartitionSummary();

                if (MtkBundleComboBox.SelectedItem is MtkBundle first)
                    await LoadMtkBundleAsync(first);
            }
            catch (Exception ex)
            {
                _mtkInitialized = true;
                AppendMtkLog("MTK专区初始化失败：" + ex.Message, MtkLogKind.Error);
                MessageBox.Show(OwnerWindow, "MTK专区初始化失败：\n" + ex.Message, "MTK专区",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async Task LoadMtkBundleAsync(MtkBundle bundle)
        {
            int version = ++_mtkBundleLoadVersion;
            _mtkSelectedBundle = bundle;
            _mtkBundleDir = Path.Combine(_mtkWorkRoot, "bundles", bundle.Id);
            try
            {
                await MtkAuthorizationLibrary.ExtractBundleAsync(bundle.Id, _mtkBundleDir, overwrite: true);
                if (version != _mtkBundleLoadVersion)
                    return;
                _mtkDa1Path = Path.Combine(_mtkBundleDir, bundle.FindFile("DA1")?.Name ?? "");
                _mtkDa2Path = Path.Combine(_mtkBundleDir, bundle.FindFile("DA2")?.Name ?? "");
                MtkBundleFile? preloader = bundle.FindFile("PRELOADER");
                _mtkPreloaderPath = preloader == null ? "" : Path.Combine(_mtkBundleDir, preloader.Name);
                MtkBundleFile? auth = bundle.FindFile("AUTH");
                _mtkAuthPath = auth == null ? "" : Path.Combine(_mtkBundleDir, auth.Name);
                UpdateMtkFileTextboxes();
                AppendMtkLog(
                    $"已载入内置授权包：{bundle.DisplayName}（DA1 / DA2 已就绪{(preloader != null ? "，含内置 Preloader" : "")}{(auth != null ? "，含 Auth" : "")}）",
                    MtkLogKind.Success);
                if (IsMtkClientEngine)
                {
                    if (bundle.Chips.Any(c => string.Equals(c, "MT6991", StringComparison.OrdinalIgnoreCase)))
                    {
                        ApplyMtkClientAssets();
                    }
                    else
                    {
                        string authNote = auth != null
                            ? "包含 Auth"
                            : "未包含 Auth（若设备启用 DAA/SLA，校验可能失败，请换用同平台带 Auth 的授权包）";
                        AppendMtkLog(
                            $"mtkclient 模式将自动封装该授权包的 DA 容器（{bundle.ChipLabel}，{authNote}）；Preloader 使用包内文件或 Scatter 自动匹配结果。",
                            auth != null ? MtkLogKind.Success : MtkLogKind.Warning);
                    }
                }
            }
            catch (Exception ex)
            {
                if (version == _mtkBundleLoadVersion)
                {
                    AppendMtkLog("载入内置授权包失败：" + ex.Message, MtkLogKind.Error);
                    MessageBox.Show(OwnerWindow, "载入内置授权包失败：\n" + ex.Message, "MTK专区",
                        MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        private void UpdateMtkFileTextboxes()
        {
            MtkPreloaderPathTextBox.Text = !string.IsNullOrWhiteSpace(_mtkPreloaderPath)
                ? _mtkPreloaderPath
                : "未指定 · 请选择 Preloader 镜像";
            MtkDa1PathTextBox.Text = !string.IsNullOrWhiteSpace(_mtkDa1Path) ? _mtkDa1Path : "未指定 · 请选择 DA1";
            bool da1IsContainer = !string.IsNullOrWhiteSpace(_mtkDa1Path) && MtkDaContainerBuilder.IsDaContainer(_mtkDa1Path);
            MtkDa2PathTextBox.Text = da1IsContainer
                ? "（完整 DA 容器已包含，DA2 不使用）"
                : (!string.IsNullOrWhiteSpace(_mtkDa2Path) ? _mtkDa2Path : "未指定 · 请选择 DA2");
            MtkAuthPathTextBox.Text = !string.IsNullOrWhiteSpace(_mtkAuthPath) ? _mtkAuthPath : "未提供（可选）";
            foreach (TextBox box in new[] { MtkPreloaderPathTextBox, MtkDa1PathTextBox, MtkDa2PathTextBox, MtkAuthPathTextBox })
                box.ToolTip = box.Text;
        }

        private void MtkBundleComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_mtkInitialized || _mtkSuppressBundleSelection)
                return;
            if (MtkBundleComboBox.SelectedItem is MtkBundle bundle)
                _ = LoadMtkBundleAsync(bundle);
        }

        private bool IsMtkClientEngine => string.Equals(_mtkEngine, "mtkclient", StringComparison.OrdinalIgnoreCase);

        private async void MtkEngineComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_mtkInitialized) return;
            string engine = (MtkEngineComboBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "antumbra";
            if (string.Equals(engine, _mtkEngine, StringComparison.OrdinalIgnoreCase)) return;
            _mtkEngine = engine;
            EngineLabelChanged?.Invoke(this, EventArgs.Empty);

            if (engine == "mtkclient")
            {
                if (!MtkClientEnginePaths.IsAvailable)
                {
                    AppendMtkLog("mtkclient 深刷引擎缺失：请确认 exe\\mtk\\mtkclient 与 mtkclient_assets 已完整放入工具箱目录。", MtkLogKind.Error);
                    MessageBox.Show(OwnerWindow, "mtkclient 深刷引擎缺失（Python 运行时或引擎文件不完整）。", "MTK专区",
                        MessageBoxButton.OK, MessageBoxImage.Error);
                    _mtkEngine = "antumbra";
                    MtkEngineComboBox.SelectedIndex = 0;
                    return;
                }
                AppendMtkLog("已切换引擎：mtkclient 深刷引擎（通用读取；所有授权包均会自动封装 DA，并使用包内 Auth/Preloader；MT6991 自动使用内置 OPLUS 深刷资产）。", MtkLogKind.Success);
            }
            else
            {
                AppendMtkLog("已切换引擎：Antumbra（通用，支持 V5/XFlash、V6/XML 与 Scatter 全量刷写）。", MtkLogKind.Info);
            }
            if (_mtkSelectedBundle != null)
                await LoadMtkBundleAsync(_mtkSelectedBundle);
        }

        private void ApplyMtkClientAssets()
        {
            if (!MtkClientEnginePaths.HasMt6991Assets)
            {
                AppendMtkLog("MT6991 专属 mtkclient 深刷资产不完整（OPLUS_DA_mt6991.bin / OPLUS_mt6991.auth / MT6991_preloader.bin）；可继续使用当前授权包自带资产。", MtkLogKind.Error);
                return;
            }
            _mtkDa1Path = MtkClientEnginePaths.DefaultDaPath;
            _mtkDa2Path = "";
            _mtkPreloaderPath = MtkClientEnginePaths.DefaultPreloaderPath;
            _mtkAuthPath = MtkClientEnginePaths.DefaultAuthPath;
            UpdateMtkFileTextboxes();
            AppendMtkLog("已自动填入 MTK9400 深刷资产：OPLUS_DA_mt6991.bin（完整 DA 容器）/ OPLUS_mt6991.auth / MT6991_preloader.bin", MtkLogKind.Success);
        }

        private void MtkPreloaderBrowseButton_Click(object sender, RoutedEventArgs e)
        {
            string? path = PickMtkFile("选择 MTK Preloader 镜像",
                "MTK Preloader|*preloader*.img;*preloader*.bin;*.img;*.bin|所有文件|*.*");
            if (path == null) return;
            _mtkPreloaderPath = path;
            UpdateMtkFileTextboxes();
            AppendMtkLog("已选择 Preloader：" + path);
        }

        private void MtkDa1BrowseButton_Click(object sender, RoutedEventArgs e)
        {
            string? path = PickMtkFile("选择 DA1（或完整 DA 容器）",
                "MTK DA|*DA1*.bin;*.bin|所有文件|*.*");
            if (path == null) return;
            _mtkDa1Path = path;
            UpdateMtkFileTextboxes();
            AppendMtkLog(MtkDaContainerBuilder.IsDaContainer(path)
                ? "已选择自定义 DA 容器：" + path
                : "已选择 DA1：" + path);
        }

        private void MtkDa2BrowseButton_Click(object sender, RoutedEventArgs e)
        {
            string? path = PickMtkFile("选择 DA2", "MTK DA2|*DA2*.bin;*.bin|所有文件|*.*");
            if (path == null) return;
            _mtkDa2Path = path;
            UpdateMtkFileTextboxes();
            AppendMtkLog("已选择 DA2：" + path);
        }

        private void MtkAuthBrowseButton_Click(object sender, RoutedEventArgs e)
        {
            string? path = PickMtkFile("选择 MTK 授权文件", "MTK 授权文件|*.auth;*.bin|所有文件|*.*");
            if (path == null) return;
            _mtkAuthPath = path;
            UpdateMtkFileTextboxes();
            AppendMtkLog("已选择授权文件：" + path);
        }

        private async void MtkScatterBrowseButton_Click(object sender, RoutedEventArgs e)
        {
            string? path = PickMtkFile("选择 MTK Scatter 文件",
                "MTK Scatter|*scatter*.txt;*Scatter*.txt;*.txt|所有文件|*.*");
            if (path == null) return;
            try
            {
                MtkScatterDocument document = MtkScatterParser.Parse(path);
                _mtkScatterDocument = document;
                MtkScatterPathTextBox.Text = document.ScatterPath;
                MtkScatterPathTextBox.ToolTip = document.ScatterPath;
                int added = MergeScatterIntoRows(document);
                AppendMtkLog(
                    $"Scatter 已载入：{document.PlatformDisplay} · {document.Project} · {document.Partitions.Count} 个分区（新增 {added} 个，镜像缺失 {document.MissingCount} 个）",
                    document.MissingCount > 0 ? MtkLogKind.Warning : MtkLogKind.Success);
                if (document.MissingCount > 0)
                {
                    string[] missing = document.Partitions.Where(p => p.HasImage && !p.FileExists)
                        .Take(5).Select(p => p.PartitionName).ToArray();
                    AppendMtkLog("缺失镜像：" + string.Join("、", missing) + (document.MissingCount > 5 ? " …" : ""), MtkLogKind.Warning);
                }
                await AutoMatchBundleAndPreloaderAsync(document);
            }
            catch (Exception ex)
            {
                AppendMtkLog("Scatter 解析失败：" + ex.Message, MtkLogKind.Error);
                MessageBox.Show(OwnerWindow, "Scatter 解析失败：\n" + ex.Message, "MTK专区",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        /// <summary>
        /// 载入 Scatter 后自动匹配：
        ///  1) 按 Scatter 的 platform 选择内置授权包 → 自动填入 DA1 / DA2 / Auth；
        ///  2) 优先使用 Scatter 固件包自带的 preloader 镜像（partition_name=preloader 或
        ///     operation_type 含 BOOTLOADERS 且文件存在）。
        /// </summary>
        private async Task AutoMatchBundleAndPreloaderAsync(MtkScatterDocument document)
        {
            MtkBundle? matched = MtkAuthorizationLibrary.FindBundleForPlatform(document.Platform);
            if (matched != null)
            {
                bool changed = _mtkSelectedBundle == null
                    || !string.Equals(_mtkSelectedBundle.Id, matched.Id, StringComparison.OrdinalIgnoreCase);
                if (changed)
                {
                    _mtkSuppressBundleSelection = true;
                    MtkBundleComboBox.SelectedItem = matched;
                    _mtkSuppressBundleSelection = false;
                    await LoadMtkBundleAsync(matched);
                    AppendMtkLog(
                        $"已按 Scatter 平台 {document.Platform} 自动匹配授权包：{matched.DisplayName}（DA1 / DA2 / Auth 已自动填入）",
                        MtkLogKind.Success);
                }
                else
                {
                    AppendMtkLog($"当前授权包已匹配 Scatter 平台 {document.Platform}。", MtkLogKind.Success);
                }
            }
            else if (!string.IsNullOrWhiteSpace(document.Platform))
            {
                AppendMtkLog(
                    $"未找到与 Scatter 平台 {document.Platform} 匹配的内置授权包，请手动选择授权包或 DA。",
                    MtkLogKind.Warning);
            }

            MtkScatterPartition? preloader = document.Partitions.FirstOrDefault(p =>
                p.FileExists
                && (p.PartitionName.Equals("preloader", StringComparison.OrdinalIgnoreCase)
                    || p.OperationType.Contains("BOOTLOADER", StringComparison.OrdinalIgnoreCase)));
            if (preloader != null && !string.IsNullOrWhiteSpace(preloader.ResolvedPath)
                && File.Exists(preloader.ResolvedPath))
            {
                _mtkPreloaderPath = preloader.ResolvedPath;
                UpdateMtkFileTextboxes();
                AppendMtkLog(
                    $"已自动匹配 Preloader（来自固件包）：{preloader.ResolvedPath}",
                    MtkLogKind.Success);
            }
            else if (string.IsNullOrWhiteSpace(_mtkPreloaderPath))
            {
                AppendMtkLog(
                    "Scatter 内未找到 Preloader，当前授权包也没有内置 Preloader；XFlash 机型在 BROM 模式需要手动选择 Preloader。",
                    MtkLogKind.Warning);
            }
            else
            {
                AppendMtkLog(
                    $"Scatter 内未找到 Preloader，继续使用授权包内置 Preloader：{_mtkPreloaderPath}",
                    MtkLogKind.Warning);
            }
        }

        private int MergeScatterIntoRows(MtkScatterDocument document)
        {
            var byName = _mtkPartitionRows.ToDictionary(r => r.Name, StringComparer.OrdinalIgnoreCase);
            int added = 0;
            foreach (MtkScatterPartition p in document.Partitions)
            {
                string name = p.PartitionName.Trim();
                if (name.Length == 0) continue;
                if (!byName.TryGetValue(name, out MtkPartitionRow? row))
                {
                    row = new MtkPartitionRow { Name = name, Source = "Scatter" };
                    row.PropertyChanged += MtkRow_PropertyChanged;
                    _mtkPartitionRows.Add(row);
                    byName[name] = row;
                    added++;
                }
                row.Address = p.PhysicalStartAddress;
                row.Size = p.PartitionSize;
                row.Section = p.Region;
                row.LocalPath = p.FileExists ? p.ResolvedPath : "";
                row.IsSelected = p.IsSelected;
                row.Status = p.FileExists ? "镜像就绪" : (p.HasImage ? "缺少镜像" : "不刷写");
            }
            _mtkPartitionView?.Refresh();
            UpdateMtkPartitionSummary();
            return added;
        }

        private void MtkPartitionSearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (!_mtkInitialized) return;
            _mtkSearchText = MtkPartitionSearchBox.Text?.Trim() ?? "";
            _mtkPartitionView?.Refresh();
            UpdateMtkPartitionSummary();
        }

        private bool MtkRowMatches(MtkPartitionRow row)
        {
            if (string.IsNullOrWhiteSpace(_mtkSearchText)) return true;
            return row.Name.Contains(_mtkSearchText, StringComparison.OrdinalIgnoreCase)
                   || row.Section.Contains(_mtkSearchText, StringComparison.OrdinalIgnoreCase)
                   || row.Status.Contains(_mtkSearchText, StringComparison.OrdinalIgnoreCase)
                   || row.FileDisplay.Contains(_mtkSearchText, StringComparison.OrdinalIgnoreCase);
        }

        private void MtkRow_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(MtkPartitionRow.IsSelected)
                || e.PropertyName == nameof(MtkPartitionRow.LocalPath)
                || e.PropertyName == nameof(MtkPartitionRow.Status))
                UpdateMtkPartitionSummary();
        }

        private void UpdateMtkPartitionSummary()
        {
            int total = _mtkPartitionRows.Count;
            int selected = _mtkPartitionRows.Count(r => r.IsSelected);
            int withFile = _mtkPartitionRows.Count(r => !string.IsNullOrWhiteSpace(r.LocalPath) && File.Exists(r.LocalPath));
            MtkPartitionCountTextBlock.Text = $"共 {total} 个 · 已选 {selected} · 可写镜像 {withFile}";
        }

        private void MtkSelectAllButton_Click(object sender, RoutedEventArgs e)
        {
            IEnumerable<MtkPartitionRow> rows = _mtkPartitionView?.Cast<MtkPartitionRow>() ?? _mtkPartitionRows;
            foreach (MtkPartitionRow row in rows.ToList())
                row.IsSelected = true;
            UpdateMtkPartitionSummary();
        }

        private void MtkUnselectAllButton_Click(object sender, RoutedEventArgs e)
        {
            foreach (MtkPartitionRow row in _mtkPartitionRows)
                row.IsSelected = false;
            UpdateMtkPartitionSummary();
        }

        private void MtkChooseImageButton_Click(object sender, RoutedEventArgs e)
        {
            if (_mtkBusy) return;
            if (MtkPartitionGrid.SelectedItem is not MtkPartitionRow row)
            {
                MessageBox.Show(OwnerWindow, "请先在分区表中单击选中一个分区行，再指定要写入的镜像。", "MTK专区",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            string? path = PickMtkFile($"为分区 {row.Name} 选择镜像文件",
                "镜像文件|*.img;*.bin;*.mbn|所有文件|*.*");
            if (path == null) return;
            row.LocalPath = path;
            row.IsSelected = true;
            row.Status = File.Exists(path) ? "镜像就绪" : "缺少镜像";
            AppendMtkLog($"为分区 {row.Name} 指定镜像：{path}");
            UpdateMtkPartitionSummary();
        }

        private async Task<MtkEngineOptions?> PrepareMtkEngineAsync(CancellationToken cancellationToken)
        {
            MtkBundle? bundle = _mtkSelectedBundle;
            if (bundle == null)
            {
                MessageBox.Show(OwnerWindow, "请先选择内置授权包。", "MTK专区", MessageBoxButton.OK, MessageBoxImage.Warning);
                return null;
            }
            if (IsMtkClientEngine && !MtkClientEnginePaths.IsAvailable)
            {
                MessageBox.Show(OwnerWindow, "mtkclient 深刷引擎缺失（Python 运行时或引擎文件不完整）。", "MTK专区",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                return null;
            }
            if (string.IsNullOrWhiteSpace(_mtkDa1Path) || !File.Exists(_mtkDa1Path))
            {
                MessageBox.Show(OwnerWindow, "DA1 文件不存在，请选择内置授权包或重新选择 DA1。", "MTK专区",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return null;
            }
            bool da1IsContainer = MtkDaContainerBuilder.IsDaContainer(_mtkDa1Path);
            if (!da1IsContainer && (string.IsNullOrWhiteSpace(_mtkDa2Path) || !File.Exists(_mtkDa2Path)))
            {
                MessageBox.Show(OwnerWindow, "DA2 文件不存在，请选择内置授权包或重新选择 DA2（也可以直接选择完整 DA 容器）。", "MTK专区",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return null;
            }

            try
            {
                MtkDaContainerResult daResult = await MtkDaContainerBuilder.PrepareAsync(
                    bundle, _mtkDa1Path, _mtkDa2Path, Path.Combine(_mtkWorkRoot, "run"),
                    msg => RunOnMtkUi(() => AppendMtkLog(msg)), cancellationToken);

                string? auth = !string.IsNullOrWhiteSpace(_mtkAuthPath) && File.Exists(_mtkAuthPath)
                    ? _mtkAuthPath : null;
                string? preloader = !string.IsNullOrWhiteSpace(_mtkPreloaderPath) && File.Exists(_mtkPreloaderPath)
                    ? _mtkPreloaderPath : null;

                if (IsMtkClientEngine)
                {
                    if (auth == null)
                        AppendMtkLog("提示：当前未提供 Auth。若设备启用 DAA/SLA，mtkclient 可能无法通过校验；请换用同平台带 Auth 的授权包或手动选择 Auth。", MtkLogKind.Warning);
                    if (!daResult.UsedCustomContainer && daResult.Protocol.Contains("XFlash", StringComparison.OrdinalIgnoreCase) && preloader == null)
                        AppendMtkLog("提示：XFlash 设备在 BROM 模式通常需要 Preloader，当前未选择 Preloader；连接可能失败。", MtkLogKind.Warning);
                    return new MtkEngineOptions
                    {
                        DaPath = daResult.Path,
                        PreloaderPath = preloader,
                        AuthPath = auth
                    };
                }

                if (!daResult.UsedCustomContainer && daResult.Protocol.Contains("Legacy", StringComparison.OrdinalIgnoreCase))
                {
                    MessageBox.Show(OwnerWindow,
                        "该授权包属于旧版 V3/Legacy 平台。Antumbra 引擎支持 V5/XFlash 与 V6/XML，旧版芯片请切换到“mtkclient 深刷”引擎尝试读取。",
                        "MTK专区", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return null;
                }
                if (!daResult.UsedCustomContainer && daResult.Protocol.Contains("XFlash", StringComparison.OrdinalIgnoreCase) && preloader == null)
                    AppendMtkLog("提示：XFlash 设备在 BROM 模式需要 Preloader，当前未选择 Preloader；连接可能失败。", MtkLogKind.Warning);
                return new MtkEngineOptions
                {
                    DaPath = daResult.Path,
                    PreloaderPath = preloader,
                    AuthPath = auth
                };
            }
            catch (OperationCanceledException)
            {
                return null;
            }
            catch (Exception ex)
            {
                AppendMtkLog("准备 DA 容器失败：" + ex.Message, MtkLogKind.Error);
                MessageBox.Show(OwnerWindow, "准备 DA 容器失败：\n" + ex.Message, "MTK专区",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                return null;
            }
        }

        private Task<MtkCommandResult> ReadMtkPartitionWithEngineAsync(
            MtkEngineOptions options, string partition, string outputPath, Action<string> log, CancellationToken token) =>
            IsMtkClientEngine
                ? new MtkClientEngine().ReadPartitionAsync(options, partition, outputPath, log, token)
                : new MtkAntumbraEngine().ReadPartitionAsync(options, partition, outputPath, log, token);

        private Task<MtkCommandResult> WriteMtkPartitionWithEngineAsync(
            MtkEngineOptions options, string partition, string imagePath, Action<string> log, CancellationToken token) =>
            IsMtkClientEngine
                ? new MtkClientEngine().WritePartitionAsync(options, partition, imagePath, log, token)
                : new MtkAntumbraEngine().WritePartitionAsync(options, partition, imagePath, log, token);

        private Task<MtkCommandResult> EraseMtkPartitionWithEngineAsync(
            MtkEngineOptions options, string partition, Action<string> log, CancellationToken token) =>
            IsMtkClientEngine
                ? new MtkClientEngine().ErasePartitionAsync(options, partition, log, token)
                : new MtkAntumbraEngine().ErasePartitionAsync(options, partition, log, token);

        private Task<MtkCommandResult> RebootMtkDeviceWithEngineAsync(
            MtkEngineOptions options, Action<string> log, CancellationToken token) =>
            IsMtkClientEngine
                ? new MtkClientEngine().RebootAsync(options, "normal", log, token)
                : new MtkAntumbraEngine().RebootAsync(options, "normal", log, token);

        private void MtkReadGptButton_Click(object sender, RoutedEventArgs e)
        {
            if (_mtkBusy) return;
            _ = ReadMtkPartitionTableAsync();
        }

        private async Task ReadMtkPartitionTableAsync()
        {
            CancellationToken token = BeginMtkOperation("正在等待 MTK 设备并读取分区表…");
            UpdateMtkDeviceStatus("等待设备… 请让手机进入 BROM / Preloader 模式", MtkWarnBrush);
            try
            {
                MtkEngineOptions? options = await PrepareMtkEngineAsync(token);
                if (options == null) return;
                Action<string> engineLog = line => RunOnMtkUi(() => AppendMtkLog(line, ClassifyMtkLog(line)));
                MtkPgptResult result;
                if (IsMtkClientEngine)
                {
                    AppendMtkLog("使用 mtkclient 深刷引擎读取分区表（按授权包自动使用 DA/Auth/Preloader 与对应绕过流程）…");
                    result = await new MtkClientEngine().ReadPartitionsAsync(options, engineLog, token);
                }
                else
                {
                    AppendMtkLog("使用 Antumbra 引擎读取分区表…");
                    result = await new MtkAntumbraEngine().ReadPartitionsAsync(options, engineLog, token);
                }
                if (result.Cancelled)
                {
                    UpdateMtkDeviceStatus("已停止操作", MtkMutedBrush);
                    return;
                }
                if (!result.Success)
                {
                    AppendMtkLog("读取分区表失败：" + result.Error, MtkLogKind.Error);
                    UpdateMtkDeviceStatus("读取分区表失败", MtkBadBrush);
                    MessageBox.Show(OwnerWindow, "读取分区表失败：\n" + result.Error, "MTK专区",
                        MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }
                MergeDevicePartitions(result.Partitions);
                UpdateMtkDeviceStatus($"已连接 · 读取到 {result.Partitions.Count} 个分区", MtkOkBrush);
                AppendMtkLog($"分区表读取成功：{result.Partitions.Count} 个分区。勾选分区后可读取备份；载入 Scatter 可为分区匹配镜像后写入。",
                    MtkLogKind.Success);
            }
            catch (Exception ex)
            {
                AppendMtkLog("读取分区表异常：" + ex.Message, MtkLogKind.Error);
                UpdateMtkDeviceStatus("读取分区表异常", MtkBadBrush);
            }
            finally
            {
                EndMtkOperation();
            }
        }

        private void MergeDevicePartitions(IReadOnlyList<MtkDevicePartition> partitions)
        {
            var byName = _mtkPartitionRows.ToDictionary(r => r.Name, StringComparer.OrdinalIgnoreCase);
            foreach (MtkDevicePartition part in partitions)
            {
                if (!byName.TryGetValue(part.Name, out MtkPartitionRow? row))
                {
                    row = new MtkPartitionRow { Name = part.Name, Source = "设备" };
                    row.PropertyChanged += MtkRow_PropertyChanged;
                    _mtkPartitionRows.Add(row);
                    byName[part.Name] = row;
                }
                row.Address = part.Address;
                row.Size = part.Size;
                row.Section = part.Section;
                if (string.IsNullOrWhiteSpace(row.LocalPath))
                    row.Status = "已读取";
                else
                    row.Status = File.Exists(row.LocalPath) ? "镜像就绪" : "已读取";
            }
            _mtkPartitionView?.Refresh();
            UpdateMtkPartitionSummary();
        }

        private void MtkReadPartitionsButton_Click(object sender, RoutedEventArgs e)
        {
            if (_mtkBusy) return;
            _ = ReadMtkSelectedPartitionsAsync();
        }

        private async Task ReadMtkSelectedPartitionsAsync()
        {
            List<MtkPartitionRow> selected = _mtkPartitionRows
                .Where(r => r.IsSelected && !string.IsNullOrWhiteSpace(r.Name)).ToList();
            if (selected.Count == 0)
            {
                MessageBox.Show(OwnerWindow, "请先在分区表中勾选要读取（备份）的分区。", "MTK专区",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            CancellationToken token = BeginMtkOperation("正在准备读取所选分区…");
            try
            {
                MtkEngineOptions? options = await PrepareMtkEngineAsync(token);
                if (options == null) return;

                string parent = (MtkBackupDirTextBox.Text ?? "").Trim();
                if (string.IsNullOrWhiteSpace(parent)) parent = _mtkBackupRoot;
                string chipToken = _mtkSelectedBundle?.Chips.FirstOrDefault() ?? "MTK";
                string outDir = GetUniqueMtkDirectory(parent,
                    $"MTK_backup_{MtkDisplay.SanitizeFileName(chipToken)}_{DateTime.Now:yyyyMMdd_HHmmss}");
                AppendMtkLog($"读取分区备份目录：{outDir}");

                int ok = 0, failed = 0;
                bool aborted = false;
                for (int i = 0; i < selected.Count; i++)
                {
                    MtkPartitionRow row = selected[i];
                    if (token.IsCancellationRequested) { aborted = true; break; }
                    string output = Path.Combine(outDir, MtkDisplay.SanitizeFileName(row.Name) + ".bin");
                    row.Status = "读取中…";
                    MtkBusyTextBlock.Text = $"读取分区 {i + 1}/{selected.Count}：{row.Name}";
                    AppendMtkLog($"读取分区 {row.Name} → {output}");
                    MtkCommandResult result = await ReadMtkPartitionWithEngineAsync(
                        options, row.Name, output,
                        line => RunOnMtkUi(() => AppendMtkLog(line, ClassifyMtkLog(line))), token);
                    if (result.Cancelled) { row.Status = "已停止"; aborted = true; break; }
                    if (result.Success)
                    {
                        row.LocalPath = output;
                        row.Status = "已备份";
                        ok++;
                        AppendMtkLog($"分区 {row.Name} 读取完成（{MtkDisplay.FormatBytes(new FileInfo(output).Length)}）", MtkLogKind.Success);
                    }
                    else
                    {
                        row.Status = "读取失败";
                        failed++;
                        AppendMtkLog($"读取分区 {row.Name} 失败：{result.Error}", MtkLogKind.Error);
                        break;
                    }
                }

                if (aborted) AppendMtkLog("读取分区操作已取消。", MtkLogKind.Warning);
                else AppendMtkLog($"读取分区完成：成功 {ok} 个，失败 {failed} 个。", failed == 0 ? MtkLogKind.Success : MtkLogKind.Warning);
                if (ok > 0)
                {
                    MessageBox.Show(OwnerWindow,
                        $"读取分区完成。\n\n成功：{ok} 个\n失败：{failed} 个\n保存目录：\n{outDir}",
                        "MTK专区 · 读取分区", MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }
            catch (Exception ex)
            {
                AppendMtkLog("读取所选分区异常：" + ex.Message, MtkLogKind.Error);
            }
            finally
            {
                EndMtkOperation();
            }
        }

        private void MtkWritePartitionsButton_Click(object sender, RoutedEventArgs e)
        {
            if (_mtkBusy) return;
            _ = WriteMtkSelectedPartitionsAsync();
        }

        private async Task WriteMtkSelectedPartitionsAsync()
        {
            List<MtkPartitionRow> selected = _mtkPartitionRows
                .Where(r => r.IsSelected && !string.IsNullOrWhiteSpace(r.Name)).ToList();
            if (selected.Count == 0)
            {
                MessageBox.Show(OwnerWindow, "请先勾选要写入的分区。", "MTK专区", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            List<MtkPartitionRow> noFile = selected
                .Where(r => string.IsNullOrWhiteSpace(r.LocalPath) || !File.Exists(r.LocalPath)).ToList();
            if (noFile.Count > 0)
            {
                MessageBox.Show(OwnerWindow,
                    "以下分区还没有可用镜像，请先载入 Scatter 或点击“指定镜像”为分区选择文件：\n\n" +
                    string.Join("\n", noFile.Take(10).Select(r => "• " + r.Name)),
                    "MTK专区", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            List<MtkPartitionRow> tooLarge = selected.Where(r =>
            {
                if (r.Size == 0) return false;
                long len = new FileInfo(r.LocalPath).Length;
                return r.Size < long.MaxValue && (ulong)len > r.Size;
            }).ToList();
            if (tooLarge.Count > 0)
            {
                MessageBox.Show(OwnerWindow,
                    "以下分区的镜像大小超过分区大小，已拒绝写入：\n\n" +
                    string.Join("\n", tooLarge.Select(r => $"• {r.Name}（镜像 {MtkDisplay.FormatBytes(new FileInfo(r.LocalPath).Length)} / 分区 {r.SizeDisplay}）")),
                    "MTK专区", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            MessageBoxResult confirm = MessageBox.Show(OwnerWindow,
                $"即将写入 {selected.Count} 个分区：\n\n" +
                string.Join("\n", selected.Take(12).Select(r => $"• {r.Name}  ←  {Path.GetFileName(r.LocalPath)}")) +
                (selected.Count > 12 ? "\n…" : "") +
                "\n\n写入错误的分区或镜像可能导致设备无法开机。请确认机型和分区完全匹配。\n\n是否继续？",
                "MTK专区 · 写入分区", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (confirm != MessageBoxResult.Yes) return;

            CancellationToken token = BeginMtkOperation("正在准备写入分区…");
            try
            {
                MtkEngineOptions? options = await PrepareMtkEngineAsync(token);
                if (options == null) return;

                int ok = 0, failed = 0;
                for (int i = 0; i < selected.Count; i++)
                {
                    MtkPartitionRow row = selected[i];
                    if (token.IsCancellationRequested) break;
                    row.Status = "写入中…";
                    MtkBusyTextBlock.Text = $"写入分区 {i + 1}/{selected.Count}：{row.Name}";
                    AppendMtkLog($"写入分区 {row.Name} ← {row.LocalPath}");
                    MtkCommandResult result = await WriteMtkPartitionWithEngineAsync(
                        options, row.Name, row.LocalPath,
                        line => RunOnMtkUi(() => AppendMtkLog(line, ClassifyMtkLog(line))), token);
                    if (result.Cancelled) { row.Status = "已停止"; break; }
                    if (result.Success)
                    {
                        row.Status = "写入完成";
                        ok++;
                        AppendMtkLog($"分区 {row.Name} 写入完成", MtkLogKind.Success);
                    }
                    else
                    {
                        row.Status = "写入失败";
                        failed++;
                        AppendMtkLog($"写入分区 {row.Name} 失败：{result.Error}", MtkLogKind.Error);
                        break;
                    }
                }

                AppendMtkLog($"写入分区结束：成功 {ok} 个，失败 {failed} 个。",
                    failed == 0 && ok == selected.Count ? MtkLogKind.Success : MtkLogKind.Warning);
                if (ok > 0)
                {
                    MessageBox.Show(OwnerWindow,
                        $"写入分区结束。\n\n成功：{ok} 个\n失败：{failed} 个\n\n如设备未自动重启，可点击“重启设备”。",
                        "MTK专区 · 写入分区", MessageBoxButton.OK,
                        failed == 0 ? MessageBoxImage.Information : MessageBoxImage.Warning);
                }
            }
            catch (Exception ex)
            {
                AppendMtkLog("写入所选分区异常：" + ex.Message, MtkLogKind.Error);
            }
            finally
            {
                EndMtkOperation();
            }
        }

        private void MtkErasePartitionsButton_Click(object sender, RoutedEventArgs e)
        {
            if (_mtkBusy) return;
            _ = EraseMtkSelectedPartitionsAsync();
        }

        private void MtkFullFlashButton_Click(object sender, RoutedEventArgs e)
        {
            if (_mtkBusy) return;
            _ = FullFlashMtkScatterAsync();
        }

        /// <summary>
        /// 救砖核心流程：直接用 Scatter 按物理地址全量刷写（antumbra scatter），
        /// 不依赖设备现有 GPT；适用于系统/分区表损坏但仍可进入 BROM/Preloader 的设备。
        /// </summary>
        private async Task FullFlashMtkScatterAsync()
        {
            if (IsMtkClientEngine)
            {
                MessageBox.Show(OwnerWindow,
                    "“全量刷写（Scatter）”当前由 Antumbra 引擎执行。\n\nmtkclient 深刷引擎暂支持：读取分区表、读取分区、写入分区、擦除分区和重启；要做全量 Scatter 刷写，请先在“引擎”下拉框切回 Antumbra。\n\n若只是测试握手/绕过并读取分区表，可以继续使用 mtkclient 引擎。",
                    "MTK专区 · 全量刷写", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (_mtkScatterDocument == null)
            {
                MessageBox.Show(OwnerWindow,
                    "请先在“Scatter”一行选择全量包的 Scatter 文件。\n\n全量刷写不需要先读取设备分区表，会按 Scatter 中的地址一次性写入全部镜像（救砖模式）。",
                    "MTK专区 · 全量刷写", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            MtkScatterDocument doc = _mtkScatterDocument;
            List<MtkScatterPartition> downloadParts = doc.Partitions.Where(p => p.IsDownload).ToList();
            if (downloadParts.Count == 0)
            {
                MessageBox.Show(OwnerWindow, "当前 Scatter 中没有 is_download: true 的分区，无法全量刷写。",
                    "MTK专区 · 全量刷写", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            List<MtkScatterPartition> missing = downloadParts
                .Where(p => !p.HasImage || !p.FileExists).ToList();
            if (missing.Count > 0)
            {
                MessageBox.Show(OwnerWindow,
                    "全量包不完整，以下下载项缺少镜像文件：\n\n" +
                    string.Join("\n", missing.Take(12).Select(p => $"• {p.PartitionName} → {(string.IsNullOrWhiteSpace(p.FileName) ? "(无文件名)" : p.FileName)}")) +
                    (missing.Count > 12 ? "\n…" : "") +
                    "\n\n请检查 Scatter 所在目录和镜像文件后再试。",
                    "MTK专区 · 全量刷写", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            decimal totalMb = downloadParts.Sum(p => (decimal)p.ActualFileSize) / (1024m * 1024m);
            string names = string.Join("、", downloadParts.Take(8).Select(p => p.PartitionName));
            if (downloadParts.Count > 8) names += " …";
            string platformWarning = string.Empty;
            if (!string.IsNullOrWhiteSpace(doc.Platform) && _mtkSelectedBundle != null
                && !_mtkSelectedBundle.MatchesPlatform(doc.Platform))
            {
                platformWarning = $"\n\n⚠ Scatter 平台（{doc.Platform}）与当前授权包平台（{_mtkSelectedBundle.ChipLabel}）不一致，请确认 DA/Auth 是否匹配！";
            }
            MessageBoxResult confirm = MessageBox.Show(OwnerWindow,
                $"全量刷写（救砖）将按 Scatter 一次性写入全部下载项：\n\n" +
                $"共 {downloadParts.Count} 个分区，镜像约 {totalMb:0.##} MB\n{names}\n\n" +
                $"将覆盖 preloader / boot / 系统分区等，可能清除数据。\n" +
                $"此模式按 Scatter 地址直接写入，不需要设备当前 GPT 完好，适合无法开机的救砖场景。\n\n" +
                $"请确认 Scatter 与机型、存储类型完全匹配。" + platformWarning + "\n\n是否继续？",
                "MTK专区 · 全量刷写（救砖）", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (confirm != MessageBoxResult.Yes) return;

            CancellationToken token = BeginMtkOperation("正在准备全量刷写（救砖）…");
            try
            {
                MtkEngineOptions? options = await PrepareMtkEngineAsync(token);
                if (options == null) return;
                var engine = new MtkAntumbraEngine();
                void LogEngineLine(string line) =>
                    RunOnMtkUi(() => AppendMtkLog(line, ClassifyMtkLog(line)));

                MtkBusyTextBlock.Text = $"全量刷写中：{downloadParts.Count} 个镜像，约 {totalMb:0.##} MB…";
                AppendMtkLog(
                    $"开始全量刷写（救砖）：{doc.ScatterPath} · {downloadParts.Count} 个镜像，约 {totalMb:0.##} MB",
                    MtkLogKind.Warning);
                MtkCommandResult result = await engine.FlashScatterAsync(
                    options, doc.ScatterPath, LogEngineLine, token);

                if (result.Cancelled)
                {
                    AppendMtkLog("全量刷写已取消。", MtkLogKind.Warning);
                    UpdateMtkDeviceStatus("全量刷写已停止", MtkMutedBrush);
                    return;
                }
                if (!result.Success)
                {
                    AppendMtkLog("全量刷写失败：" + result.Error, MtkLogKind.Error);
                    UpdateMtkDeviceStatus("全量刷写失败", MtkBadBrush);
                    MessageBox.Show(OwnerWindow, "全量刷写失败：\n" + result.Error, "MTK专区 · 全量刷写",
                        MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }

                var flashedNames = new HashSet<string>(
                    downloadParts.Select(p => p.PartitionName), StringComparer.OrdinalIgnoreCase);
                foreach (MtkPartitionRow row in _mtkPartitionRows)
                {
                    if (flashedNames.Contains(row.Name) && !string.IsNullOrWhiteSpace(row.LocalPath)
                        && File.Exists(row.LocalPath))
                        row.Status = "全量写入完成";
                }
                UpdateMtkPartitionSummary();
                UpdateMtkDeviceStatus("全量刷写完成 · 请重启设备", MtkOkBrush);
                AppendMtkLog($"全量刷写完成：共写入 {downloadParts.Count} 个镜像（约 {totalMb:0.##} MB）。", MtkLogKind.Success);

                MessageBoxResult reboot = MessageBox.Show(OwnerWindow,
                    "全量刷写完成。\n\n是否立即重启设备到系统？",
                    "MTK专区 · 全量刷写完成", MessageBoxButton.YesNo, MessageBoxImage.Information);
                if (reboot == MessageBoxResult.Yes)
                {
                    MtkBusyTextBlock.Text = "正在重启设备…";
                    MtkCommandResult rebootResult = await engine.RebootAsync(
                        options, "normal", LogEngineLine, token);
                    if (rebootResult.Success)
                    {
                        AppendMtkLog("已发送重启到系统命令，请等待设备开机。", MtkLogKind.Success);
                        UpdateMtkDeviceStatus("已发送重启命令 · 请等待设备开机", MtkOkBrush);
                    }
                    else if (!rebootResult.Cancelled)
                    {
                        AppendMtkLog("重启设备失败：" + rebootResult.Error, MtkLogKind.Warning);
                    }
                }
            }
            catch (Exception ex)
            {
                AppendMtkLog("全量刷写异常：" + ex.Message, MtkLogKind.Error);
                MessageBox.Show(OwnerWindow, "全量刷写异常：\n" + ex.Message, "MTK专区 · 全量刷写",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                EndMtkOperation();
            }
        }

        private async Task EraseMtkSelectedPartitionsAsync()
        {
            List<MtkPartitionRow> selected = _mtkPartitionRows
                .Where(r => r.IsSelected && !string.IsNullOrWhiteSpace(r.Name)).ToList();
            if (selected.Count == 0)
            {
                MessageBox.Show(OwnerWindow, "请先勾选要擦除的分区。", "MTK专区", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            MessageBoxResult confirm = MessageBox.Show(OwnerWindow,
                $"即将擦除 {selected.Count} 个分区：\n\n{string.Join("、", selected.Take(15).Select(r => r.Name))}{(selected.Count > 15 ? " …" : "")}\n\n擦除后分区数据将丢失，是否继续？",
                "MTK专区 · 擦除分区", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (confirm != MessageBoxResult.Yes) return;

            CancellationToken token = BeginMtkOperation("正在准备擦除分区…");
            try
            {
                MtkEngineOptions? options = await PrepareMtkEngineAsync(token);
                if (options == null) return;
                int ok = 0, failed = 0;
                for (int i = 0; i < selected.Count; i++)
                {
                    MtkPartitionRow row = selected[i];
                    if (token.IsCancellationRequested) break;
                    row.Status = "擦除中…";
                    MtkBusyTextBlock.Text = $"擦除分区 {i + 1}/{selected.Count}：{row.Name}";
                    AppendMtkLog($"擦除分区 {row.Name}");
                    MtkCommandResult result = await EraseMtkPartitionWithEngineAsync(
                        options, row.Name,
                        line => RunOnMtkUi(() => AppendMtkLog(line, ClassifyMtkLog(line))), token);
                    if (result.Cancelled) { row.Status = "已停止"; break; }
                    if (result.Success) { row.Status = "已擦除"; ok++; AppendMtkLog($"分区 {row.Name} 擦除完成", MtkLogKind.Success); }
                    else { row.Status = "擦除失败"; failed++; AppendMtkLog($"擦除分区 {row.Name} 失败：{result.Error}", MtkLogKind.Error); break; }
                }
                AppendMtkLog($"擦除分区结束：成功 {ok} 个，失败 {failed} 个。", failed == 0 ? MtkLogKind.Success : MtkLogKind.Warning);
                if (ok > 0)
                {
                    MessageBox.Show(OwnerWindow, $"擦除分区结束。\n\n成功：{ok} 个\n失败：{failed} 个",
                        "MTK专区 · 擦除分区", MessageBoxButton.OK, failed == 0 ? MessageBoxImage.Information : MessageBoxImage.Warning);
                }
            }
            catch (Exception ex)
            {
                AppendMtkLog("擦除所选分区异常：" + ex.Message, MtkLogKind.Error);
            }
            finally
            {
                EndMtkOperation();
            }
        }

        private void MtkStopButton_Click(object sender, RoutedEventArgs e)
        {
            if (!_mtkBusy) return;
            AppendMtkLog("正在停止当前 MTK 操作…", MtkLogKind.Warning);
            try { _mtkOperationCts?.Cancel(); } catch { }
        }

        private void MtkRebootButton_Click(object sender, RoutedEventArgs e)
        {
            if (_mtkBusy) return;
            _ = RebootMtkDeviceAsync();
        }

        private async Task RebootMtkDeviceAsync()
        {
            CancellationToken token = BeginMtkOperation("正在重启设备…");
            try
            {
                MtkEngineOptions? options = await PrepareMtkEngineAsync(token);
                if (options == null) return;
                MtkCommandResult result = await RebootMtkDeviceWithEngineAsync(
                    options, line => RunOnMtkUi(() => AppendMtkLog(line, ClassifyMtkLog(line))), token);
                if (result.Success)
                {
                    AppendMtkLog("已发送重启到系统命令。", MtkLogKind.Success);
                    UpdateMtkDeviceStatus("已发送重启命令 · 设备将重新启动", MtkOkBrush);
                }
                else if (!result.Cancelled)
                {
                    AppendMtkLog("重启设备失败：" + result.Error, MtkLogKind.Error);
                    MessageBox.Show(OwnerWindow, "重启设备失败：\n" + result.Error, "MTK专区",
                        MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
            catch (Exception ex)
            {
                AppendMtkLog("重启设备异常：" + ex.Message, MtkLogKind.Error);
            }
            finally
            {
                EndMtkOperation();
            }
        }

        private async void MtkVerifyLibraryButton_Click(object sender, RoutedEventArgs e)
        {
            if (_mtkBusy) return;
            AppendMtkLog("正在校验内置授权库…");
            MtkArchiveVerification verification = await Task.Run(() => MtkAuthorizationLibrary.VerifyArchive());
            AppendMtkLog(verification.Message, verification.IsValid ? MtkLogKind.Success : MtkLogKind.Error);
        }

        private async void MtkExportBundleButton_Click(object sender, RoutedEventArgs e)
        {
            if (_mtkBusy || _mtkSelectedBundle == null) return;
            MtkBundle bundle = _mtkSelectedBundle;
            string parent = Path.GetDirectoryName((MtkBackupDirTextBox.Text ?? "").Trim());
            if (string.IsNullOrWhiteSpace(parent)) parent = _mtkWorkRoot;
            string destination = GetUniqueMtkDirectory(parent, "MTK_Auth_" + bundle.Id);
            CancellationToken token = BeginMtkOperation("正在导出授权包…");
            try
            {
                await MtkAuthorizationLibrary.ExtractBundleAsync(bundle.Id, destination, true, token);
                AppendMtkLog($"授权包已导出：{destination}（{bundle.FileCount} 个文件）", MtkLogKind.Success);
                MessageBox.Show(OwnerWindow, $"授权包导出完成。\n\n目录：\n{destination}\n\n共 {bundle.FileCount} 个文件。",
                    "MTK专区 · 导出授权包", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                AppendMtkLog("导出授权包失败：" + ex.Message, MtkLogKind.Error);
            }
            finally
            {
                EndMtkOperation();
            }
        }

        private void MtkBackupBrowseButton_Click(object sender, RoutedEventArgs e)
        {
            string? folder = PickMtkFolder("选择分区备份 / 导出目录", MtkBackupDirTextBox.Text);
            if (folder == null) return;
            MtkBackupDirTextBox.Text = folder;
            AppendMtkLog("备份目录已设为：" + folder);
        }

        private void MtkOpenBackupButton_Click(object sender, RoutedEventArgs e)
        {
            string path = (MtkBackupDirTextBox.Text ?? "").Trim();
            if (string.IsNullOrWhiteSpace(path)) path = _mtkBackupRoot;
            try
            {
                Directory.CreateDirectory(path);
                OpenMtkFolder(path);
            }
            catch (Exception ex)
            {
                AppendMtkLog("无法打开备份目录：" + ex.Message, MtkLogKind.Error);
            }
        }

        private void MtkClearLogButton_Click(object sender, RoutedEventArgs e)
        {
            MtkLogTextBox.Document.Blocks.Clear();
            AppendMtkLog("日志已清空。");
        }

        private CancellationToken BeginMtkOperation(string busyText)
        {
            _mtkOperationCts?.Dispose();
            _mtkOperationCts = new CancellationTokenSource();
            SetMtkBusy(true, busyText);
            return _mtkOperationCts.Token;
        }

        private void EndMtkOperation()
        {
            if (_mtkOperationCts != null)
            {
                _mtkOperationCts.Dispose();
                _mtkOperationCts = null;
            }
            SetMtkBusy(false);
        }

        private void SetMtkBusy(bool busy, string? status = null)
        {
            _mtkBusy = busy;
            MtkBusyTextBlock.Text = busy ? status ?? "" : "无";
            bool enabled = !busy;
            Button[] buttons =
            {
                MtkReadGptButton, MtkReadPartitionsButton, MtkWritePartitionsButton,
                MtkFullFlashButton, MtkErasePartitionsButton, MtkChooseImageButton,
                MtkSelectAllButton, MtkUnselectAllButton,
                MtkPreloaderBrowseButton, MtkDa1BrowseButton, MtkDa2BrowseButton, MtkAuthBrowseButton,
                MtkScatterBrowseButton, MtkBackupBrowseButton, MtkOpenBackupButton,
                MtkExportBundleButton, MtkVerifyLibraryButton, MtkRebootButton, MtkClearLogButton
            };
            foreach (Button button in buttons)
                button.IsEnabled = enabled;
            MtkStopButton.IsEnabled = busy;
            MtkBundleComboBox.IsEnabled = enabled;
            MtkEngineComboBox.IsEnabled = enabled;
            MtkPartitionGrid.IsEnabled = enabled;
            MtkPartitionSearchBox.IsEnabled = enabled;
            MtkBackupDirTextBox.IsEnabled = enabled;
            if (!busy)
            {
                MtkProgressBar.IsIndeterminate = false;
                MtkProgressBar.Value = 0;
            }
            else
            {
                MtkProgressBar.IsIndeterminate = true;
            }
        }

        private void UpdateMtkDeviceStatus(string text, WpfBrush brush)
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke(new Action(() => UpdateMtkDeviceStatus(text, brush)));
                return;
            }
            if (this.FindName("MtkDeviceStatusTextBlock") is TextBlock block)
            {
                block.Text = text;
                block.Foreground = brush;
                block.ToolTip = text;
                DeviceStatusChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        private void RunOnMtkUi(Action action)
        {
            if (Dispatcher.CheckAccess()) action();
            else Dispatcher.BeginInvoke(action);
        }

        private static MtkLogKind ClassifyMtkLog(string line)
        {
            if (line.Contains("❂", StringComparison.Ordinal)
                || line.Contains("Error", StringComparison.OrdinalIgnoreCase)
                || line.Contains("failed", StringComparison.OrdinalIgnoreCase)
                || line.Contains("not found", StringComparison.OrdinalIgnoreCase))
                return MtkLogKind.Error;
            if (line.Contains("✧", StringComparison.Ordinal)
                || line.Contains("warning", StringComparison.OrdinalIgnoreCase)
                || line.Contains("warn", StringComparison.OrdinalIgnoreCase))
                return MtkLogKind.Warning;
            if (line.Contains("completed", StringComparison.OrdinalIgnoreCase)
                || line.Contains("success", StringComparison.OrdinalIgnoreCase)
                || line.Contains("Successfully", StringComparison.OrdinalIgnoreCase)
                || line.Contains("accepted", StringComparison.OrdinalIgnoreCase)
                || line.Contains("Patched", StringComparison.OrdinalIgnoreCase))
                return MtkLogKind.Success;
            return MtkLogKind.Info;
        }

        private void AppendMtkLog(string message, MtkLogKind kind = MtkLogKind.Info)
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.Invoke(() => AppendMtkLog(message, kind));
                return;
            }
            WpfBrush bodyBrush = kind switch
            {
                MtkLogKind.Success => MtkOkBrush,
                MtkLogKind.Warning => MtkWarnBrush,
                MtkLogKind.Error => MtkBadBrush,
                _ => MtkInfoBrush
            };
            var paragraph = new Paragraph
            {
                Margin = new Thickness(0, 0, 0, 2),
                LineHeight = 18
            };
            paragraph.Inlines.Add(new Run($"[{DateTime.Now:HH:mm:ss}] ") { Foreground = MtkTimestampBrush });
            paragraph.Inlines.Add(new Run(message) { Foreground = bodyBrush });
            MtkLogTextBox.Document.Blocks.Add(paragraph);
            while (MtkLogTextBox.Document.Blocks.Count > 500)
                MtkLogTextBox.Document.Blocks.Remove(MtkLogTextBox.Document.Blocks.FirstBlock);
            MtkLogTextBox.ScrollToEnd();
        }

        private string? PickMtkFile(string title, string filter)
        {
            var dialog = new OpenFileDialog
            {
                Title = title,
                Filter = filter,
                CheckFileExists = true,
                Multiselect = false
            };
            string? scatterDirectory = _mtkScatterDocument?.DirectoryPath;
            if (!string.IsNullOrWhiteSpace(scatterDirectory) && Directory.Exists(scatterDirectory))
                dialog.InitialDirectory = scatterDirectory;
            return dialog.ShowDialog(OwnerWindow) == true ? dialog.FileName : null;
        }

        private string? PickMtkFolder(string title, string? initialDirectory)
        {
            var dialog = new OpenFolderDialog { Title = title, Multiselect = false };
            if (!string.IsNullOrWhiteSpace(initialDirectory) && Directory.Exists(initialDirectory))
                dialog.InitialDirectory = initialDirectory;
            return dialog.ShowDialog(OwnerWindow) == true ? dialog.FolderName : null;
        }

        private static string GetUniqueMtkDirectory(string parent, string folderName)
        {
            string parentFull = Path.GetFullPath(parent);
            Directory.CreateDirectory(parentFull);
            string candidate = Path.Combine(parentFull, folderName);
            int index = 2;
            while (Directory.Exists(candidate) || File.Exists(candidate))
                candidate = Path.Combine(parentFull, $"{folderName}_{index++}");
            Directory.CreateDirectory(candidate);
            return candidate;
        }

        private static void OpenMtkFolder(string path)
        {
            if (!Directory.Exists(path))
                Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
        }
    }
}
