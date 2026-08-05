using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;

namespace SVRanalyzer.Models;

public sealed class AuditedFolderItem : INotifyPropertyChanged
{
    private bool _isSelected;
    private string _status = string.Empty;
    private Brush _statusBrush = Brushes.Transparent;

    public required string Path { get; init; }
    public long SizeBytes { get; init; }
    public string Category { get; init; } = "Система";
    public string Note { get; init; } = string.Empty;

    /// <summary>False for WinSxS / Installer / whole profiles — UI disables checkbox.</summary>
    public bool CanClear { get; init; } = true;

    public string SizeText => Engine.DirectoryCleaner.Format(SizeBytes);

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

    public Brush StatusBrush
    {
        get => _statusBrush;
        set
        {
            _statusBrush = value;
            OnPropertyChanged();
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
