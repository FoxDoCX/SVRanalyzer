using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using SVRanalyzer.Models;
using SVRanalyzer.Services;

namespace SVRanalyzer;

public partial class MainWindow : Window
{
    private readonly ScriptRunner _runner = new();
    private readonly ObservableCollection<CleanupTaskItem> _tasks = new();
    private string _scriptsDir = string.Empty;
    private bool _busy;

    public MainWindow()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        _runner.OutputReceived += OnOutput;
        _runner.StatusChanged += OnStatus;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            _scriptsDir = ScriptPackager.EnsureScriptsExtracted();
            BuildTasks();
            TaskList.ItemsSource = _tasks;
            AppendLog($"Скрипты готовы: {_scriptsDir}");
            AppendLog("Выберите операции и нажмите «Запустить».");
            AppendLog("Рекомендуется сначала включить «Только проверка (WhatIf)».");
            StatusText.Text = "Готов к работе";
        }
        catch (Exception ex)
        {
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
        void Add(CleanupTaskItem item) => _tasks.Add(item);

        Add(new CleanupTaskItem
        {
            Id = "audit",
            Title = "Аудит диска",
            Description = "Только отчёт, ничего не удаляет. Лёгкий режим без тяжёлого скана.",
            ScriptFileName = "audit_server_disk.ps1",
            ExtraArgs = ["-SkipLargestFiles", "-SkipWinSxSAnalysis", "-MaxScanMinutes", "10"],
            IsSafeDefault = true,
            IsSelected = true,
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
            Category = "Браузеры"
        });
        Add(new CleanupTaskItem
        {
            Id = "spool",
            Title = "Очередь печати (опасно)",
            Description = "Удалит ВСЕ текущие задания печати и перезапустит Spooler при необходимости.",
            ScriptFileName = "clear_print_spooler.ps1",
            ExtraArgs = ["-Force"],
            IsSafeDefault = false,
            RequiresForce = true,
            IsSelected = false,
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
            Category = "Опасно"
        });
    }

    private void SelectSafe_Click(object sender, RoutedEventArgs e)
    {
        foreach (var t in _tasks)
        {
            t.IsSelected = t.IsSafeDefault;
        }
        TaskList.Items.Refresh();
    }

    private void SelectNone_Click(object sender, RoutedEventArgs e)
    {
        foreach (var t in _tasks)
        {
            t.IsSelected = false;
        }
        TaskList.Items.Refresh();
    }

    private async void Run_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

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
            if (answer != MessageBoxResult.Yes)
            {
                return;
            }
        }

        SetBusy(true);
        LogBox.Clear();
        AppendLog("=== Запуск ===");
        AppendLog(WhatIfCheck.IsChecked == true
            ? "Режим: только проверка (WhatIf), удаления не будет."
            : "Режим: реальное выполнение.");

        var jobs = new List<(string ScriptFileName, string[] Args)>();
        foreach (var task in selected)
        {
            var args = task.ExtraArgs.ToList();
            if (WhatIfCheck.IsChecked == true)
            {
                args.Add("-WhatIf");
            }

            // AppX: Apply only when not WhatIf and user selected it intentionally
            if (task.Id == "appx" && WhatIfCheck.IsChecked != true)
            {
                var apply = MessageBox.Show(this,
                    "Удалить AppX-пакеты по-настоящему?\n\nНет = только предпросмотр.",
                    "AppX",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);
                if (apply == MessageBoxResult.Yes)
                {
                    args.Add("-Apply");
                }
            }

            jobs.Add((task.ScriptFileName, args.ToArray()));
        }

        try
        {
            var results = await _runner.RunSequentialAsync(_scriptsDir, jobs).ConfigureAwait(true);
            AppendLog("=== Итог ===");
            foreach (var r in results)
            {
                var mark = r.Cancelled ? "ОСТАНОВЛЕНО" : r.ExitCode == 0 ? "OK" : $"код {r.ExitCode}";
                AppendLog($"{r.ScriptName}: {mark}");
            }

            var hasFail = results.Any(r => !r.Cancelled && r.ExitCode is not (0 or 5 or 6 or 7));
            StatusText.Text = results.Any(r => r.Cancelled)
                ? "Остановлено пользователем"
                : hasFail ? "Завершено с ошибками — смотрите журнал" : "Успешно завершено";
        }
        catch (OperationCanceledException)
        {
            AppendLog("Выполнение отменено.");
            StatusText.Text = "Отменено";
        }
        catch (Exception ex)
        {
            AppendLog("Ошибка: " + ex.Message);
            StatusText.Text = "Ошибка выполнения";
            MessageBox.Show(this, ex.Message, "Ошибка", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async void StopTask_Click(object sender, RoutedEventArgs e)
    {
        AppendLog(">>> Аварийная остановка текущей задачи...");
        StatusText.Text = "Остановка задачи...";
        await _runner.CancelCurrentAsync();
    }

    private void KillAll_Click(object sender, RoutedEventArgs e)
    {
        var answer = MessageBox.Show(this,
            "АВАРИЙНОЕ ВЫКЛЮЧЕНИЕ ПРОГРАММЫ\n\n" +
            "Будут принудительно завершены:\n" +
            "• текущая задача очистки\n" +
            "• связанные процессы PowerShell\n" +
            "• само приложение SVRanalyzer\n\n" +
            "Продолжить?",
            "Аварийное выключение",
            MessageBoxButton.YesNo,
            MessageBoxImage.Stop);
        if (answer != MessageBoxResult.Yes)
        {
            return;
        }

        try
        {
            AppendLog(">>> Аварийное завершение всех связанных процессов...");
            EmergencyKiller.KillRelatedProcesses(_runner.CurrentProcessId, includeSelf: true);
        }
        catch
        {
            Environment.Exit(99);
        }
    }

    private void OpenLogs_Click(object sender, RoutedEventArgs e)
    {
        var logs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "ServerCleanup", "Logs");
        Directory.CreateDirectory(logs);
        Process.Start(new ProcessStartInfo
        {
            FileName = "explorer.exe",
            Arguments = logs,
            UseShellExecute = true
        });
    }

    private void OpenReports_Click(object sender, RoutedEventArgs e)
    {
        var reports = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "ServerCleanup", "Reports");
        Directory.CreateDirectory(reports);
        Process.Start(new ProcessStartInfo
        {
            FileName = "explorer.exe",
            Arguments = reports,
            UseShellExecute = true
        });
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        RunButton.IsEnabled = !busy;
        StopTaskButton.IsEnabled = busy;
        WhatIfCheck.IsEnabled = !busy;
        TaskList.IsEnabled = !busy;
        SelectSafeButton.IsEnabled = !busy;
        SelectNoneButton.IsEnabled = !busy;
        BusyBar.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        BusyBar.IsIndeterminate = busy;
    }

    private void OnOutput(string line)
    {
        Dispatcher.InvokeAsync(() => AppendLog(line), DispatcherPriority.Background);
    }

    private void OnStatus(string status)
    {
        Dispatcher.InvokeAsync(() => StatusText.Text = status, DispatcherPriority.Background);
    }

    private void AppendLog(string text)
    {
        LogBox.AppendText(text + Environment.NewLine);
        LogBox.ScrollToEnd();
    }
}
