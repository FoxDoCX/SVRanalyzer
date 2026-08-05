using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using SVRanalyzer.Engine;
using SVRanalyzer.Models;
using SVRanalyzer.Services;

namespace SVRanalyzer;

public partial class MainWindow : Window
{
    private readonly ScriptRunner _runner = new();
    private readonly NativeCleanupRunner _native = new();
    private readonly ObservableCollection<CleanupTaskItem> _tasks = new();
    private string _scriptsDir = string.Empty;
    private AppSettings _settings = new();
    private bool _busy;
    private bool _suppressSettingsSave;
    private bool _suppressPresetEvent;
    private List<AuditedFolderHit> _lastAuditFolders = [];
    private bool _pendingOpenFolders;

    public MainWindow()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Closing += (_, _) => SaveSettings();
        _runner.OutputReceived += OnOutput;
        _runner.StatusChanged += OnStatus;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            if (FindResource("FadeIn") is Storyboard sb)
            {
                Storyboard.SetTarget(sb, RootContent);
                sb.Begin();
            }
            else
            {
                RootContent.Opacity = 1;
            }

            _scriptsDir = ScriptPackager.EnsureScriptsExtracted();
            BuildTasks();
            LoadSettings();
            ApplyTheme(_settings.DarkTheme);
            TaskList.ItemsSource = _tasks;
            AppendLog("SVRanalyzer готов.");
            AppendLog("C#-движок: аудит, Temp, журналы, WU, IIS, браузеры, печать, DO, эскизы, WinSxS.");
            AppendLog("PowerShell: AppX.");
            AppendLog("Фильтры · HTML-отчёт после прогона · Тема.");
            AppendLog("Пресеты + «Оценить место» — перед реальной очисткой.");
            AppendLog("Тихий режим: SVRanalyzer.exe --quiet --preset safe --whatif");
            AppendLog("Сначала включите «Только проверка».");
            StatusText.Text = "Готов к работе";
            EngineHint.Text = "готово";
        }
        catch (Exception ex)
        {
            RootContent.Opacity = 1;
            MessageBox.Show(this,
                "Не удалось подготовить скрипты очистки.\n\n" + ex.Message,
                "SVRanalyzer",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            StatusText.Text = "Ошибка инициализации";
        }
    }

    private void BuildTasks()
    {
        _tasks.Clear();
        void Add(CleanupTaskItem item)
        {
            item.PropertyChanged += (_, args) =>
            {
                if (!_suppressSettingsSave && args.PropertyName == nameof(CleanupTaskItem.IsSelected))
                {
                    SaveSettings();
                }
            };
            _tasks.Add(item);
        }

        Add(new CleanupTaskItem
        {
            Id = "audit",
            Title = "Аудит диска",
            Description = "Только отчёт, ничего не удаляет. Лёгкий режим без тяжёлого скана.",
            ScriptFileName = "audit_server_disk.ps1",
            ExtraArgs = ["-SkipLargestFiles", "-SkipWinSxSAnalysis", "-MaxScanMinutes", "10"],
            IsSafeDefault = true,
            IsSelected = true,
            UseNativeEngine = true,
            Category = "Аудит"
        });
        Add(new CleanupTaskItem
        {
            Id = "wu",
            Title = "Кэш Windows Update",
            Description = "Очищает SoftwareDistribution\\Download. Не трогает при ожидающей перезагрузке.",
            ScriptFileName = "clear_windows_update_cache.ps1",
            IsSafeDefault = true,
            IsSelected = true,
            UseNativeEngine = true,
            Category = "Система"
        });
        Add(new CleanupTaskItem
        {
            Id = "wlogs",
            Title = "Старые журналы Windows",
            Description = "Файлы старше 30 дней. Без crash dumps и WER.",
            ScriptFileName = "clear_windows_logs.ps1",
            ExtraArgs = ["-Days", "30"],
            IsSafeDefault = true,
            IsSelected = true,
            UseNativeEngine = true,
            Category = "Система"
        });
        Add(new CleanupTaskItem
        {
            Id = "iis",
            Title = "Журналы IIS / HTTPERR",
            Description = "Старые .log/.old/.zip/.gz. IIS не останавливается.",
            ScriptFileName = "clear_iis_logs.ps1",
            ExtraArgs = ["-Days", "30"],
            IsSafeDefault = true,
            IsSelected = true,
            UseNativeEngine = true,
            Category = "Система"
        });
        Add(new CleanupTaskItem
        {
            Id = "temp",
            Title = "Временные файлы",
            Description = "Windows Temp и пользовательские Temp старше 7 дней. Активные пользователи пропускаются.",
            ScriptFileName = "clear_windows_temp_all_user_os.ps1",
            ExtraArgs = ["-OlderThanDays", "7"],
            IsSafeDefault = true,
            IsSelected = true,
            UseNativeEngine = true,
            Category = "Система"
        });
        Add(new CleanupTaskItem
        {
            Id = "chrome",
            Title = "Кэш Google Chrome",
            Description = "Без закрытия браузеров. Занятые профили пропускаются.",
            ScriptFileName = "clear_cache_chrome.ps1",
            ExtraArgs = ["-SkipActiveSessions"],
            IsSafeDefault = true,
            IsSelected = true,
            UseNativeEngine = true,
            Category = "Браузеры"
        });
        Add(new CleanupTaskItem
        {
            Id = "edge",
            Title = "Кэш Microsoft Edge",
            Description = "Без закрытия браузеров. Занятые профили пропускаются.",
            ScriptFileName = "clear_cache_edge.ps1",
            ExtraArgs = ["-SkipActiveSessions"],
            IsSafeDefault = true,
            IsSelected = true,
            UseNativeEngine = true,
            Category = "Браузеры"
        });
        Add(new CleanupTaskItem
        {
            Id = "firefox",
            Title = "Кэш Mozilla Firefox",
            Description = "Только локальный кэш. Roaming-профиль не трогается.",
            ScriptFileName = "clear_cache_firefox.ps1",
            ExtraArgs = ["-SkipActiveSessions"],
            IsSafeDefault = true,
            IsSelected = true,
            UseNativeEngine = true,
            Category = "Браузеры"
        });
        Add(new CleanupTaskItem
        {
            Id = "yandex",
            Title = "Кэш Яндекс Браузера",
            Description = "Только кэш, включая Service Worker\\CacheStorage.",
            ScriptFileName = "clear_cache_yandex.ps1",
            ExtraArgs = ["-SkipActiveSessions"],
            IsSafeDefault = true,
            IsSelected = true,
            UseNativeEngine = true,
            Category = "Браузеры"
        });
        Add(new CleanupTaskItem
        {
            Id = "spool",
            Title = "Очередь печати (опасно)",
            Description = "Удалит ВСЕ текущие задания печати. Spooler восстанавливается в исходное состояние.",
            ScriptFileName = "clear_print_spooler.ps1",
            ExtraArgs = ["-Force"],
            IsSafeDefault = false,
            RequiresForce = true,
            IsSelected = false,
            UseNativeEngine = true,
            Category = "Опасно"
        });
        Add(new CleanupTaskItem
        {
            Id = "do",
            Title = "Delivery Optimization (опасно)",
            Description = "Кэш Delivery Optimization. Может увеличить трафик обновлений после очистки.",
            ScriptFileName = "",
            IsSafeDefault = false,
            IsSelected = false,
            UseNativeEngine = true,
            Category = "Опасно"
        });
        Add(new CleanupTaskItem
        {
            Id = "thumb",
            Title = "Кэш эскизов",
            Description = "thumbcache_*.db неактивных пользователей. Активные пропускаются.",
            ScriptFileName = "",
            IsSafeDefault = true,
            IsSelected = false,
            UseNativeEngine = true,
            Category = "Система"
        });
        Add(new CleanupTaskItem
        {
            Id = "winsxs",
            Title = "WinSxS / DISM (опасно)",
            Description = "WhatIf = AnalyzeComponentStore. Apply = StartComponentCleanup (без ResetBase). Долго.",
            ScriptFileName = "",
            IsSafeDefault = false,
            IsSelected = false,
            UseNativeEngine = true,
            Category = "Опасно"
        });
        Add(new CleanupTaskItem
        {
            Id = "appx",
            Title = "Удаление AppX (только Win10/11)",
            Description = "Не для Windows Server. Без реальной очистки в режиме предпросмотра используйте WhatIf/без Apply.",
            ScriptFileName = "remove_optional_windows_apps.ps1",
            ExtraArgs = [],
            IsSafeDefault = false,
            IsSelected = false,
            UseNativeEngine = false,
            Category = "Опасно"
        });
    }

    private void LoadSettings()
    {
        _suppressSettingsSave = true;
        _suppressPresetEvent = true;
        try
        {
            _settings = SettingsStore.Load();
            WhatIfCheck.IsChecked = _settings.WhatIf;
            RefreshPresetCombo(_settings.LastPresetId);
            if (_settings.SelectedTaskIds.Count > 0)
            {
                var set = _settings.SelectedTaskIds.ToHashSet(StringComparer.OrdinalIgnoreCase);
                foreach (var task in _tasks)
                {
                    task.IsSelected = set.Contains(task.Id);
                }
            }
        }
        finally
        {
            _suppressSettingsSave = false;
            _suppressPresetEvent = false;
        }

        WhatIfCheck.Checked += (_, _) => SaveSettings();
        WhatIfCheck.Unchecked += (_, _) => SaveSettings();
    }

    private void RefreshPresetCombo(string? selectId = null)
    {
        var presets = SettingsStore.GetAllPresets(_settings);
        PresetCombo.ItemsSource = presets;
        if (!string.IsNullOrWhiteSpace(selectId))
        {
            PresetCombo.SelectedItem = presets.FirstOrDefault(p => p.Id == selectId);
        }
        else if (PresetCombo.SelectedItem is null)
        {
            PresetCombo.SelectedItem = presets.FirstOrDefault(p => p.Id == "safe");
        }
    }

    private void SaveSettings()
    {
        if (_suppressSettingsSave) return;
        _settings.WhatIf = WhatIfCheck.IsChecked == true;
        _settings.SelectedTaskIds = _tasks.Where(t => t.IsSelected).Select(t => t.Id).ToList();
        if (PresetCombo.SelectedItem is TaskPreset preset)
        {
            _settings.LastPresetId = preset.Id;
        }
        SettingsStore.Save(_settings);
    }

    private void PresetCombo_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_suppressPresetEvent) return;
        if (PresetCombo.SelectedItem is not TaskPreset preset) return;

        _suppressSettingsSave = true;
        try
        {
            var set = preset.TaskIds.ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var task in _tasks)
            {
                task.IsSelected = set.Contains(task.Id);
            }
            WhatIfCheck.IsChecked = preset.WhatIf;
        }
        finally
        {
            _suppressSettingsSave = false;
        }

        SaveSettings();
        AppendLog($"Пресет: {preset.Name}");
    }

    private void SavePreset_Click(object sender, RoutedEventArgs e)
    {
        var name = PromptName("Название пресета:", "Мой набор");
        if (string.IsNullOrWhiteSpace(name)) return;

        var preset = new TaskPreset
        {
            Name = name.Trim(),
            WhatIf = WhatIfCheck.IsChecked == true,
            TaskIds = _tasks.Where(t => t.IsSelected).Select(t => t.Id).ToList(),
            IsBuiltIn = false
        };

        if (preset.TaskIds.Count == 0)
        {
            MessageBox.Show(this, "Отметьте хотя бы одну операцию.", "Пресет",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        _settings.CustomPresets.Add(preset);
        _settings.LastPresetId = preset.Id;
        SettingsStore.Save(_settings);
        _suppressPresetEvent = true;
        try { RefreshPresetCombo(preset.Id); }
        finally { _suppressPresetEvent = false; }
        AppendLog($"Сохранён пресет: {preset.Name}");
    }

    private string? PromptName(string title, string defaultName)
    {
        var win = new Window
        {
            Title = title,
            Width = 420,
            Height = 160,
            Owner = this,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ResizeMode = ResizeMode.NoResize
        };
        var box = new TextBox { Text = defaultName, Margin = new Thickness(16), FontSize = 14 };
        var ok = new Button { Content = "Сохранить", Width = 110, Height = 32, Margin = new Thickness(0, 0, 8, 0), IsDefault = true };
        var cancel = new Button { Content = "Отмена", Width = 90, Height = 32, IsCancel = true };
        string? result = null;
        ok.Click += (_, _) => { result = box.Text; win.DialogResult = true; };
        cancel.Click += (_, _) => win.DialogResult = false;
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(16, 0, 16, 16)
        };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        var root = new DockPanel();
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);
        root.Children.Add(box);
        win.Content = root;
        return win.ShowDialog() == true ? result : null;
    }

    private async void Estimate_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        var selected = _tasks.Where(t => t.IsSelected).ToList();
        if (selected.Count == 0)
        {
            MessageBox.Show(this, "Выберите операции для оценки.", "Оценка",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        SetBusy(true, selected.Count);
        BusyBar.IsIndeterminate = true;
        AppendLog("=== Оценка возможного освобождения ===");
        EngineHint.Text = "оценка";

        try
        {
            foreach (var t in _tasks) t.EstimateText = string.Empty;
            var items = await SpaceEstimator.EstimateAsync(selected, AppendLog, CreateContext()).ConfigureAwait(true);
            long total = 0;
            foreach (var item in items)
            {
                total += item.Bytes;
                var task = _tasks.FirstOrDefault(t => t.Id == item.TaskId);
                if (task != null)
                {
                    task.EstimateText = item.Bytes > 0
                        ? $"≈ {DirectoryCleaner.Format(item.Bytes)} ({item.Note})"
                        : $"≈ 0 ({item.Note})";
                }
                AppendLog($"{item.Title}: {(item.Bytes > 0 ? DirectoryCleaner.Format(item.Bytes) : "0")} — {item.Note}");
            }

            SummaryText.Text = $"Можно освободить ≈ {DirectoryCleaner.Format(total)}";
            StatusText.Text = "Оценка завершена";
            AppendLog($"Итого примерно: {DirectoryCleaner.Format(total)}");
        }
        catch (Exception ex)
        {
            AppendLog("Ошибка оценки: " + ex.Message);
            StatusText.Text = "Ошибка оценки";
        }
        finally
        {
            SetBusy(false);
            EngineHint.Text = "готово";
        }
    }

    private void SelectSafe_Click(object sender, RoutedEventArgs e)
    {
        _suppressPresetEvent = true;
        try
        {
            PresetCombo.SelectedItem = SettingsStore.GetAllPresets(_settings).FirstOrDefault(p => p.Id == "safe");
        }
        finally
        {
            _suppressPresetEvent = false;
        }

        foreach (var t in _tasks) t.IsSelected = t.IsSafeDefault;
        WhatIfCheck.IsChecked = true;
        SaveSettings();
    }

    private void SelectNone_Click(object sender, RoutedEventArgs e)
    {
        foreach (var t in _tasks) t.IsSelected = false;
        SaveSettings();
    }

    private void Help_Click(object sender, RoutedEventArgs e)
    {
        new HelpWindow { Owner = this }.ShowDialog();
    }

    private void Sessions_Click(object sender, RoutedEventArgs e)
    {
        new SessionsWindow { Owner = this }.ShowDialog();
    }

    private void Folders_Click(object sender, RoutedEventArgs e)
        => OpenAuditFoldersWindow(auto: false);

    private void OpenAuditFoldersWindow(bool auto)
    {
        if (_lastAuditFolders.Count == 0)
        {
            if (!auto)
            {
                MessageBox.Show(this,
                    "Сначала выполните «Аудит диска» — после него здесь появятся найденные папки.",
                    "Папки", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            return;
        }

        new AuditFoldersWindow(
            _lastAuditFolders,
            CreateContext,
            () => WhatIfCheck.IsChecked == true,
            AppendLog) { Owner = this }.ShowDialog();
    }

    private void Schedule_Click(object sender, RoutedEventArgs e)
    {
        var exe = Environment.ProcessPath
                   ?? System.Diagnostics.Process.GetCurrentProcess().MainModule?.FileName
                   ?? Path.Combine(AppContext.BaseDirectory, "SVRanalyzer.exe");
        new ScheduleWindow(exe) { Owner = this }.ShowDialog();
    }

    private void Filters_Click(object sender, RoutedEventArgs e)
    {
        var win = new FiltersWindow(_settings) { Owner = this };
        if (win.ShowDialog() == true)
        {
            SettingsStore.Save(_settings);
            AppendLog("Фильтры сохранены.");
            AppendLog($"  Только пользователи: {(_settings.IncludeUsers.Count == 0 ? "(все)" : string.Join(", ", _settings.IncludeUsers))}");
            AppendLog($"  Исключить пользователей: {(_settings.ExcludeUsers.Count == 0 ? "(нет)" : string.Join(", ", _settings.ExcludeUsers))}");
            AppendLog($"  Whitelist путей: {_settings.ExcludePaths.Count}");
        }
    }

    private void Theme_Click(object sender, RoutedEventArgs e)
    {
        _settings.DarkTheme = !_settings.DarkTheme;
        ApplyTheme(_settings.DarkTheme);
        SettingsStore.Save(_settings);
        AppendLog(_settings.DarkTheme ? "Тема: тёмная" : "Тема: светлая");
    }

    private void ApplyTheme(bool dark)
    {
        void Set(string key, string hex)
        {
            var c = (Color)ColorConverter.ConvertFromString(hex)!;
            Resources[key] = new SolidColorBrush(c);
        }

        if (dark)
        {
            // Stitch mock — dark mint Fluent
            Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#0B1326")!);
            Set("AppBg", "#0B1326");
            Set("Ink", "#DAE2FD");
            Set("Muted", "#BBCABF");
            Set("Panel", "#131B2E");
            Set("PanelHigh", "#2D3449");
            Set("PanelHighest", "#2D3449");
            Set("PanelLowest", "#060E20");
            Set("PanelBorder", "#3C4A42");
            Set("Outline", "#86948A");
            Set("Brand", "#4EDEA3");
            Set("Accent", "#10B981");
            Set("AccentHover", "#059669");
            Set("OnAccent", "#003824");
            Set("Danger", "#93000A");
            Set("Warn", "#D97707");
            Set("LogBg", "#060E20");
            Set("GhostBg", "#060E20");
            Set("GhostHover", "#222A3D");
            Set("RowHover", "#222A3D");
            Set("BadgeBg", "#1A3D32");
            Set("BadgeFg", "#4EDEA3");
            Set("EstimateFg", "#4EDEA3");
            Set("LogFg", "#BBCABF");
            Set("LogHeaderFg", "#DAE2FD");
            if (ThemeButton != null) ThemeButton.Content = "Светлая";
            if (BrandTitle != null) BrandTitle.Foreground = (Brush)Resources["Brand"];
        }
        else
        {
            // DESIGN.md Fluent Edge light
            Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#F7F9FC")!);
            Set("AppBg", "#F7F9FC");
            Set("Ink", "#191C1E");
            Set("Muted", "#434655");
            Set("Panel", "#FFFFFF");
            Set("PanelHigh", "#F2F4F7");
            Set("PanelHighest", "#E6E8EB");
            Set("PanelLowest", "#F7F9FC");
            Set("PanelBorder", "#E5E7EB");
            Set("Outline", "#737686");
            Set("Brand", "#004AC6");
            Set("Accent", "#2563EB");
            Set("AccentHover", "#1D4ED8");
            Set("OnAccent", "#FFFFFF");
            Set("Danger", "#DC2626");
            Set("Warn", "#D97707");
            Set("LogBg", "#0F172A");
            Set("GhostBg", "#FFFFFF");
            Set("GhostHover", "#F2F4F7");
            Set("RowHover", "#F2F4F7");
            Set("BadgeBg", "#DBE1FF");
            Set("BadgeFg", "#003EA8");
            Set("EstimateFg", "#16A34A");
            Set("LogFg", "#CBD5E1");
            Set("LogHeaderFg", "#F8FAFC");
            if (ThemeButton != null) ThemeButton.Content = "Тёмная";
            if (BrandTitle != null) BrandTitle.Foreground = (Brush)Resources["Brand"];
        }
    }

    private CleanupContext CreateContext()
        => CleanupContext.FromSettings(_settings.IncludeUsers, _settings.ExcludeUsers, _settings.ExcludePaths);

    private async void Run_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;

        var selected = _tasks.Where(t => t.IsSelected).ToList();
        if (selected.Count == 0)
        {
            MessageBox.Show(this, "Выберите хотя бы одну операцию.", "SVRanalyzer",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var dangerous = selected.Where(t => !t.IsSafeDefault).ToList();
        if (dangerous.Count > 0 && WhatIfCheck.IsChecked != true)
        {
            var names = string.Join("\n• ", dangerous.Select(d => d.Title));
            var answer = MessageBox.Show(this,
                "Выбраны потенциально опасные операции:\n\n• " + names +
                "\n\nПродолжить реальное выполнение?",
                "Подтверждение",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);
            if (answer != MessageBoxResult.Yes) return;
        }

        foreach (var t in _tasks)
        {
            t.LastResult = string.Empty;
            t.LastResultBrush = Brushes.Transparent;
        }

        var whatIf = WhatIfCheck.IsChecked == true;
        SetBusy(true, selected.Count);
        LogBox.Clear();
        AppendLog("=== Запуск ===");
        AppendLog(whatIf ? "Режим: только проверка." : "Режим: реальное выполнение.");

        long totalFreed = 0;
        var cancelled = false;
        var hasFail = false;
        var report = new CleanupReportData
        {
            WhatIf = whatIf,
            StartedAt = DateTime.Now,
            IncludeUsers = _settings.IncludeUsers.Count == 0 ? null : string.Join(", ", _settings.IncludeUsers),
            ExcludeUsers = _settings.ExcludeUsers.Count == 0 ? null : string.Join(", ", _settings.ExcludeUsers),
            ExcludePathCount = _settings.ExcludePaths.Count
        };
        var reportLog = new List<string>();

        void CaptureLog(string s)
        {
            reportLog.Add(s);
            AppendLog(s);
        }

        try
        {
            for (var i = 0; i < selected.Count; i++)
            {
                var task = selected[i];
                var n = i + 1;
                BusyBar.IsIndeterminate = false;
                BusyBar.Maximum = selected.Count;
                BusyBar.Value = n;
                ProgressText.Text = $"Задача {n} из {selected.Count}: {task.Title} [{task.EngineLabel}]";
                StatusText.Text = ProgressText.Text;
                EngineHint.Text = task.UseNativeEngine ? "C#-движок" : "PowerShell";

                CaptureLog($"--- {task.Title} ({task.EngineLabel}) ---");

                if (task.UseNativeEngine)
                {
                    var result = await _native.RunAsync(task, whatIf, CaptureLog, CreateContext()).ConfigureAwait(true);
                    cancelled = result.Cancelled;
                    totalFreed += result.FreedBytes;
                    hasFail |= !result.Cancelled && result.ExitCode is not (0 or 5 or 6 or 7);

                    if (task.Id == "audit" && result.AuditReport?.Folders is { Count: > 0 } folders)
                    {
                        _lastAuditFolders = folders.ToList();
                        FoldersButton.IsEnabled = true;
                        CaptureLog($"Найдено папок: {_lastAuditFolders.Count} (кнопка «Папки»).");
                    }

                    var status = OutputParser.DescribeExitCode(result.ExitCode, result.Cancelled);
                    var freedText = result.FreedBytes > 0 ? $" · {DirectoryCleaner.Format(result.FreedBytes)}" : string.Empty;
                    task.LastResult = $"{status}{freedText}";
                    task.LastResultBrush = BrushForResult(result.ExitCode, result.Cancelled);
                    CaptureLog($"{task.Title}: {status}{freedText}");
                    report.Tasks.Add(new ReportTaskRow
                    {
                        Title = task.Title,
                        Engine = task.EngineLabel,
                        Status = status,
                        FreedBytes = result.FreedBytes,
                        ExitCode = result.Cancelled ? 5 : result.ExitCode
                    });
                    if (cancelled) break;
                }
                else
                {
                    var args = task.ExtraArgs.ToList();
                    if (whatIf) args.Add("-WhatIf");
                    if (task.Id == "appx" && !whatIf)
                    {
                        var apply = MessageBox.Show(this,
                            "Удалить AppX-пакеты по-настоящему?\n\nНет = только предпросмотр.",
                            "AppX", MessageBoxButton.YesNo, MessageBoxImage.Question);
                        if (apply == MessageBoxResult.Yes) args.Add("-Apply");
                    }

                    void PsLog(string s) => CaptureLog(s);
                    _runner.OutputReceived += PsLog;
                    ScriptRunResult r;
                    try
                    {
                        var results = await _runner.RunSequentialAsync(
                            _scriptsDir,
                            [(task.ScriptFileName, args.ToArray())]).ConfigureAwait(true);
                        r = results[0];
                    }
                    finally
                    {
                        _runner.OutputReceived -= PsLog;
                    }

                    cancelled = r.Cancelled;
                    var freed = OutputParser.TryParseFreedBytes(r.Output);
                    if (freed is long fb) totalFreed += fb;
                    hasFail |= !r.Cancelled && r.ExitCode is not (0 or 5 or 6 or 7);

                    var status = OutputParser.DescribeExitCode(r.ExitCode, r.Cancelled);
                    var freedText = freed is long f ? $" · {OutputParser.FormatBytes(f)}" : string.Empty;
                    task.LastResult = $"{status}{freedText}";
                    task.LastResultBrush = BrushForResult(r.ExitCode, r.Cancelled);
                    CaptureLog($"{r.ScriptName}: {status}{freedText}");
                    report.Tasks.Add(new ReportTaskRow
                    {
                        Title = task.Title,
                        Engine = task.EngineLabel,
                        Status = status,
                        FreedBytes = freed ?? 0,
                        ExitCode = r.Cancelled ? 5 : r.ExitCode
                    });
                    if (cancelled) break;
                }
            }

            CaptureLog("=== Итог ===");
            StatusText.Text = cancelled
                ? "Остановлено пользователем"
                : hasFail ? "Завершено с ошибками — смотрите журнал" : "Успешно завершено";
            SummaryText.Text = totalFreed > 0
                ? $"Освобождено ≈ {OutputParser.FormatBytes(totalFreed)}"
                : "C:\\ProgramData\\ServerCleanup\\";
            EngineHint.Text = "готово";

            var openFolders = !cancelled && _lastAuditFolders.Count > 0 && selected.Any(t => t.Id == "audit");

            report.FinishedAt = DateTime.Now;
            report.Cancelled = cancelled;
            report.HasFailures = hasFail;
            report.TotalFreedBytes = totalFreed;
            report.LogLines.AddRange(reportLog);
            try
            {
                var htmlPath = HtmlReportWriter.Write(report);
                CaptureLog("HTML-отчёт: " + htmlPath);
                if (_settings.OpenHtmlReport)
                {
                    Process.Start(new ProcessStartInfo { FileName = htmlPath, UseShellExecute = true });
                }
            }
            catch (Exception ex)
            {
                CaptureLog("Не удалось записать HTML-отчёт: " + ex.Message);
            }

            // remember for after SetBusy
            if (openFolders) CaptureLog("Открываю меню папок после аудита...");
            _pendingOpenFolders = openFolders;
        }
        catch (OperationCanceledException)
        {
            AppendLog("Выполнение отменено.");
            StatusText.Text = "Отменено";
            _pendingOpenFolders = false;
        }
        catch (Exception ex)
        {
            AppendLog("Ошибка: " + ex.Message);
            StatusText.Text = "Ошибка выполнения";
            _pendingOpenFolders = false;
            MessageBox.Show(this, ex.Message, "Ошибка", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            SetBusy(false);
            SaveSettings();
            if (_pendingOpenFolders)
            {
                _pendingOpenFolders = false;
                OpenAuditFoldersWindow(auto: true);
            }
        }
    }

    private static Brush BrushForResult(int exitCode, bool cancelled)
    {
        if (cancelled) return new SolidColorBrush(Color.FromRgb(0x9A, 0x5B, 0x12));
        return exitCode switch
        {
            0 => new SolidColorBrush(Color.FromRgb(0x0A, 0x6B, 0x5C)),
            1 or 6 or 7 => new SolidColorBrush(Color.FromRgb(0x9A, 0x5B, 0x12)),
            _ => new SolidColorBrush(Color.FromRgb(0x9E, 0x2A, 0x2B))
        };
    }

    private async void StopTask_Click(object sender, RoutedEventArgs e)
    {
        AppendLog(">>> Остановка текущей задачи...");
        StatusText.Text = "Остановка...";
        _native.Cancel();
        await _runner.CancelCurrentAsync();
    }

    private void KillAll_Click(object sender, RoutedEventArgs e)
    {
        var answer = MessageBox.Show(this,
            "АВАРИЙНОЕ ВЫКЛЮЧЕНИЕ ПРОГРАММЫ\n\n" +
            "Будут принудительно завершены текущая задача, связанные PowerShell-процессы и приложение.\n\nПродолжить?",
            "Аварийное выключение",
            MessageBoxButton.YesNo,
            MessageBoxImage.Stop);
        if (answer != MessageBoxResult.Yes) return;

        try
        {
            _native.Cancel();
            EmergencyKiller.KillRelatedProcesses(_runner.CurrentProcessId, includeSelf: true);
        }
        catch
        {
            Environment.Exit(99);
        }
    }

    private void OpenLogs_Click(object sender, RoutedEventArgs e)
        => OpenFolder(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "ServerCleanup", "Logs"));

    private void OpenReports_Click(object sender, RoutedEventArgs e)
        => OpenFolder(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "ServerCleanup", "Reports"));

    private static void OpenFolder(string path)
    {
        Directory.CreateDirectory(path);
        Process.Start(new ProcessStartInfo { FileName = "explorer.exe", Arguments = path, UseShellExecute = true });
    }

    private void SetBusy(bool busy, int totalTasks = 0)
    {
        _busy = busy;
        RunButton.IsEnabled = !busy;
        StopTaskButton.IsEnabled = busy;
        WhatIfCheck.IsEnabled = !busy;
        TaskList.IsEnabled = !busy;
        SelectSafeButton.IsEnabled = !busy;
        SelectNoneButton.IsEnabled = !busy;
        EstimateButton.IsEnabled = !busy;
        PresetCombo.IsEnabled = !busy;
        SavePresetButton.IsEnabled = !busy;
        BusyBar.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        ProgressText.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        if (busy)
        {
            BusyBar.IsIndeterminate = totalTasks <= 0;
            BusyBar.Minimum = 0;
            BusyBar.Maximum = Math.Max(1, totalTasks);
            BusyBar.Value = 0;
            ProgressText.Text = totalTasks > 0 ? $"Подготовка: 0 из {totalTasks}" : "Выполнение...";
        }
        else
        {
            BusyBar.Value = 0;
            ProgressText.Text = string.Empty;
        }
    }

    private void OnOutput(string line) => AppendLog(line);

    private void OnStatus(string status)
    {
        void Apply()
        {
            StatusText.Text = status;
            if (_busy) ProgressText.Text = status;
        }

        if (Dispatcher.CheckAccess()) Apply();
        else Dispatcher.Invoke(Apply, DispatcherPriority.Background);
    }

    private void AppendLog(string text)
    {
        void Apply()
        {
            LogBox.AppendText(text + Environment.NewLine);
            LogBox.ScrollToEnd();
        }

        if (Dispatcher.CheckAccess()) Apply();
        else Dispatcher.Invoke(Apply, DispatcherPriority.Background);
    }
}
