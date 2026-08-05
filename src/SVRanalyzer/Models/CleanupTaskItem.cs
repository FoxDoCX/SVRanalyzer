using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;

namespace SVRanalyzer.Models;

public sealed class CleanupTaskItem : INotifyPropertyChanged
{
    private bool _isSelected;
    private string _lastResult = string.Empty;
    private Brush _lastResultBrush = Brushes.Transparent;
    private string _estimateText = string.Empty;

    public required string Id { get; init; }
    public required string Title { get; init; }
    public required string Description { get; init; }
    public required string ScriptFileName { get; init; }
    public string[] ExtraArgs { get; init; } = [];
    public bool IsSafeDefault { get; init; }
    public bool RequiresForce { get; init; }
    public bool UseNativeEngine { get; init; }
    public string Category { get; init; } = "Очистка";
    public string EngineLabel => UseNativeEngine ? "C#" : "PS";

    public string BadgeText
    {
        get
        {
            var cat = Category switch
            {
                "Аудит" => "AUDIT",
                "Система" => "SYSTEM",
                "Браузеры" => "BROWSER",
                "Опасно" => "DANGER",
                _ => Category.ToUpperInvariant()
            };
            return $"{EngineLabel} {cat}";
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

    public string LastResult
    {
        get => _lastResult;
        set
        {
            if (_lastResult == value) return;
            _lastResult = value;
            OnPropertyChanged();
        }
    }

    public Brush LastResultBrush
    {
        get => _lastResultBrush;
        set
        {
            _lastResultBrush = value;
            OnPropertyChanged();
        }
    }

    public string EstimateText
    {
        get => _estimateText;
        set
        {
            if (_estimateText == value) return;
            _estimateText = value;
            OnPropertyChanged();
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
