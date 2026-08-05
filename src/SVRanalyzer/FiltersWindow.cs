using System.Windows;
using System.Windows.Controls;
using SVRanalyzer.Services;

namespace SVRanalyzer;

public sealed class FiltersWindow : Window
{
    private readonly AppSettings _settings;

    public FiltersWindow(AppSettings settings)
    {
        _settings = settings;
        Title = "Фильтры: пользователи и whitelist путей";
        Width = 640;
        Height = 560;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        FontFamily = new System.Windows.Media.FontFamily("Bahnschrift, Segoe UI");
        Background = System.Windows.Media.Brushes.White;

        var root = new DockPanel { Margin = new Thickness(16) };

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 12, 0, 0)
        };
        var save = new Button { Content = "Сохранить", Width = 110, Height = 32, Margin = new Thickness(0, 0, 8, 0), IsDefault = true };
        var cancel = new Button { Content = "Отмена", Width = 90, Height = 32, IsCancel = true };
        buttons.Children.Add(save);
        buttons.Children.Add(cancel);
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);

        var includeBox = MakeMultiline(string.Join(Environment.NewLine, settings.IncludeUsers), 90);
        var excludeUsersBox = MakeMultiline(string.Join(Environment.NewLine, settings.ExcludeUsers), 70);
        var pathsBox = MakeMultiline(string.Join(Environment.NewLine, settings.ExcludePaths), 160);

        var fillDefaults = new Button
        {
            Content = "Подставить типичные исключения (SQL / 1C / Veeam)",
            Margin = new Thickness(0, 0, 0, 8),
            Padding = new Thickness(10, 6, 10, 6),
            HorizontalAlignment = HorizontalAlignment.Left
        };
        fillDefaults.Click += (_, _) =>
        {
            var defaults = new[]
            {
                @"C:\Program Files\Microsoft SQL Server",
                @"C:\Program Files\PostgreSQL",
                @"C:\ProgramData\1C",
                @"C:\ProgramData\Veeam",
                @"C:\ProgramData\Kaspersky Lab"
            };
            var existing = SplitLines(pathsBox.Text).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var d in defaults) existing.Add(d);
            pathsBox.Text = string.Join(Environment.NewLine, existing.OrderBy(x => x));
        };

        var form = new StackPanel();
        form.Children.Add(Hint("Только эти пользователи (папки в C:\\Users). Пусто = все."));
        form.Children.Add(includeBox);
        form.Children.Add(Hint("Исключить пользователей:"));
        form.Children.Add(excludeUsersBox);
        form.Children.Add(Hint("Whitelist путей (никогда не трогать):"));
        form.Children.Add(pathsBox);
        form.Children.Add(fillDefaults);
        root.Children.Add(form);

        save.Click += (_, _) =>
        {
            _settings.IncludeUsers = SplitLines(includeBox.Text);
            _settings.ExcludeUsers = SplitLines(excludeUsersBox.Text);
            _settings.ExcludePaths = SplitLines(pathsBox.Text);
            DialogResult = true;
            Close();
        };
        cancel.Click += (_, _) => { DialogResult = false; Close(); };

        Content = root;
    }

    private static TextBox MakeMultiline(string text, double height) => new()
    {
        AcceptsReturn = true,
        TextWrapping = TextWrapping.Wrap,
        Height = height,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        Text = text,
        Margin = new Thickness(0, 4, 0, 12),
        FontFamily = new System.Windows.Media.FontFamily("Consolas")
    };

    private static TextBlock Hint(string text) => new()
    {
        Text = text,
        FontWeight = FontWeights.SemiBold,
        TextWrapping = TextWrapping.Wrap,
        Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x14, 0x20, 0x33))
    };

    private static List<string> SplitLines(string text)
        => text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(s => s.Trim())
            .Where(s => s.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
}
