using System.Windows;
using System.Windows.Controls;
using SVRanalyzer.Services;

namespace SVRanalyzer;

public partial class ScheduleWindow : Window
{
    private readonly string _exePath;

    public ScheduleWindow(string exePath)
    {
        _exePath = exePath;
        Title = "Планировщик SVRanalyzer";
        Width = 560;
        Height = 520;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        FontFamily = new System.Windows.Media.FontFamily("Bahnschrift, Segoe UI");
        Background = System.Windows.Media.Brushes.White;

        var root = new DockPanel { Margin = new Thickness(16) };

        var form = new StackPanel();
        form.Children.Add(Label("Имя задачи"));
        var nameBox = new TextBox { Text = "Daily-Safe", Margin = new Thickness(0, 4, 0, 12) };

        form.Children.Add(Label("Пресет"));
        var presetBox = new ComboBox
        {
            Margin = new Thickness(0, 4, 0, 12),
            DisplayMemberPath = "Name",
            ItemsSource = SettingsStore.GetAllPresets(SettingsStore.Load()),
            SelectedIndex = 0
        };

        form.Children.Add(Label("Расписание"));
        var scheduleBox = new ComboBox { Margin = new Thickness(0, 4, 0, 12) };
        scheduleBox.Items.Add("DAILY");
        scheduleBox.Items.Add("WEEKLY");
        scheduleBox.SelectedIndex = 0;

        form.Children.Add(Label("День недели (для WEEKLY)"));
        var dayBox = new ComboBox { Margin = new Thickness(0, 4, 0, 12) };
        foreach (var d in new[] { "MON", "TUE", "WED", "THU", "FRI", "SAT", "SUN" })
            dayBox.Items.Add(d);
        dayBox.SelectedItem = "SUN";

        form.Children.Add(Label("Время (ЧЧ:ММ)"));
        var timeBox = new TextBox { Text = "03:00", Margin = new Thickness(0, 4, 0, 12) };

        var whatIf = new CheckBox
        {
            Content = "Только проверка (WhatIf) — рекомендуется для первой ночной задачи",
            IsChecked = true,
            Margin = new Thickness(0, 0, 0, 12)
        };

        var log = new TextBox
        {
            IsReadOnly = true,
            TextWrapping = TextWrapping.Wrap,
            Height = 140,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Margin = new Thickness(0, 8, 0, 0),
            FontFamily = new System.Windows.Media.FontFamily("Consolas")
        };

        form.Children.Add(whatIf);
        form.Children.Add(log);
        root.Children.Add(form);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 12, 0, 0)
        };
        DockPanel.SetDock(buttons, Dock.Bottom);

        var create = new Button { Content = "Создать", Width = 110, Height = 32, Margin = new Thickness(0, 0, 8, 0) };
        var list = new Button { Content = "Список", Width = 90, Height = 32, Margin = new Thickness(0, 0, 8, 0) };
        var delete = new Button { Content = "Удалить", Width = 90, Height = 32, Margin = new Thickness(0, 0, 8, 0) };
        var close = new Button { Content = "Закрыть", Width = 90, Height = 32, IsCancel = true };

        create.Click += (_, _) =>
        {
            if (presetBox.SelectedItem is not TaskPreset preset)
            {
                log.Text = "Выберите пресет.";
                return;
            }

            var req = new ScheduleRequest
            {
                TaskName = nameBox.Text,
                PresetId = preset.Id,
                WhatIf = whatIf.IsChecked == true,
                Time = timeBox.Text.Trim(),
                Schedule = scheduleBox.SelectedItem?.ToString() ?? "DAILY",
                WeeklyDay = dayBox.SelectedItem?.ToString()
            };

            var (ok, msg) = SchedulerService.Create(req, _exePath);
            log.Text = msg;
            if (ok)
            {
                MessageBox.Show(this, msg, "Планировщик", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            else
            {
                MessageBox.Show(this, msg, "Ошибка", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        };

        list.Click += (_, _) => { log.Text = SchedulerService.List(); };
        delete.Click += (_, _) =>
        {
            var (ok, msg) = SchedulerService.Delete(nameBox.Text);
            log.Text = msg;
        };
        close.Click += (_, _) => Close();

        buttons.Children.Add(create);
        buttons.Children.Add(list);
        buttons.Children.Add(delete);
        buttons.Children.Add(close);
        root.Children.Insert(0, buttons);

        // Fix dock order: buttons bottom, form fill
        root.Children.Clear();
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);
        root.Children.Add(form);
        Content = root;
    }

    private static TextBlock Label(string text) => new()
    {
        Text = text,
        FontWeight = FontWeights.SemiBold,
        Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x14, 0x20, 0x33))
    };
}
