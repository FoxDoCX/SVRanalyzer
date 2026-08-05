using System.Windows;
using System.Windows.Controls;
using SVRanalyzer.Engine;

namespace SVRanalyzer;

public partial class SessionsWindow : Window
{
    public SessionsWindow()
    {
        Title = "Активные сессии";
        Width = 640;
        Height = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        FontFamily = new System.Windows.Media.FontFamily("Bahnschrift, Segoe UI");
        Background = System.Windows.Media.Brushes.White;

        var root = new DockPanel { Margin = new Thickness(16) };
        var refresh = new Button { Content = "Обновить", Width = 110, Height = 32, Margin = new Thickness(0, 12, 0, 0), HorizontalAlignment = HorizontalAlignment.Right };
        DockPanel.SetDock(refresh, Dock.Bottom);
        root.Children.Add(refresh);

        var grid = new DataGrid
        {
            AutoGenerateColumns = false,
            IsReadOnly = true,
            HeadersVisibility = DataGridHeadersVisibility.Column,
            CanUserAddRows = false,
            GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
            BorderThickness = new Thickness(1),
            BorderBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xC5, 0xD2, 0xDE))
        };
        grid.Columns.Add(new DataGridTextColumn { Header = "Пользователь", Binding = new System.Windows.Data.Binding("User"), Width = new DataGridLength(1.2, DataGridLengthUnitType.Star) });
        grid.Columns.Add(new DataGridTextColumn { Header = "Браузеры", Binding = new System.Windows.Data.Binding("Browsers"), Width = new DataGridLength(1.6, DataGridLengthUnitType.Star) });
        grid.Columns.Add(new DataGridTextColumn { Header = "Процессов", Binding = new System.Windows.Data.Binding("ProcessCount"), Width = 90 });

        void Load() => grid.ItemsSource = SessionInspector.GetSessions();
        refresh.Click += (_, _) => Load();
        Load();

        root.Children.Add(grid);
        Content = root;
    }
}
