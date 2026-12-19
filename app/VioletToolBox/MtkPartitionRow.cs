using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;

namespace WpfApp1;

public sealed class MtkPartitionRow : INotifyPropertyChanged
{
    private bool _isSelected;
    private string _localPath = "";
    private string _status = "";
    private ulong _address;
    private ulong _size;

    public string Name { get; set; } = "";
    public string Section { get; set; } = "";
    public string Source { get; set; } = "设备";

    public ulong Address
    {
        get => _address;
        set
        {
            if (_address == value) return;
            _address = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(AddressDisplay));
        }
    }

    public ulong Size
    {
        get => _size;
        set
        {
            if (_size == value) return;
            _size = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(SizeDisplay));
        }
    }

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

    /// <summary>写入选中的镜像文件，或读取分区后保存的备份文件。</summary>
    public string LocalPath
    {
        get => _localPath;
        set
        {
            if (_localPath == value) return;
            _localPath = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(FileDisplay));
        }
    }

    public string Status
    {
        get => _status;
        set
        {
            if (_status == value) return;
            _status = value;
            OnPropertyChanged();
        }
    }

    public string AddressDisplay => MtkDisplay.FormatAddress(Address);
    public string SizeDisplay => Size == 0 ? "—" : MtkDisplay.FormatBytes((long)Math.Min(Size, long.MaxValue));
    public string FileDisplay => string.IsNullOrWhiteSpace(LocalPath) ? "—" : Path.GetFileName(LocalPath);

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
