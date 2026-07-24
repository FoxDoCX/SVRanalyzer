using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace SVRanalyzer.Models;

public sealed class CleanupTaskItem : INotifyPropertyChanged
{
    private bool _isSelected;

    public required string Id { get; init; }
    public required string Title { get; init; }
    public required string Description { get; init; }
    public required string ScriptFileName { get; init; }
    public string[] ExtraArgs { get; init; } = [];
    public bool IsSafeDefault { get; init; }
    public bool RequiresForce { get; init; }
    public string Category { get; init; } = "Очистка";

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

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
