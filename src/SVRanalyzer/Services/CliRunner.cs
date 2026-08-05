using System.Text;
using SVRanalyzer.Engine;
using SVRanalyzer.Models;
using SVRanalyzer.Services;

namespace SVRanalyzer.Services;

public sealed class CliOptions
{
    public bool Quiet { get; set; }
    public bool WhatIf { get; set; } = true;
    public bool ShowHelp { get; set; }
    public string? PresetId { get; set; }
    public List<string> TaskIds { get; set; } = [];
    public List<string> IncludeUsers { get; set; } = [];
    public List<string> ExcludeUsers { get; set; } = [];
    public List<string> ExcludePaths { get; set; } = [];
}

public static class CliParser
{
    public static CliOptions Parse(string[] args)
    {
        var opt = new CliOptions();
        for (var i = 0; i < args.Length; i++)
        {
            var a = args[i];
            switch (a.ToLowerInvariant())
            {
                case "--quiet":
                case "-q":
                    opt.Quiet = true;
                    break;
                case "--whatif":
                    opt.WhatIf = true;
                    break;
                case "--apply":
                case "--no-whatif":
                    opt.WhatIf = false;
                    break;
                case "--help":
                case "-h":
                case "/?":
                    opt.ShowHelp = true;
                    break;
                case "--preset":
                case "-p":
                    if (i + 1 < args.Length) opt.PresetId = args[++i];
                    break;
                case "--tasks":
                case "-t":
                    if (i + 1 < args.Length)
                    {
                        opt.TaskIds = args[++i]
                            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                            .ToList();
                    }
                    break;
                case "--users":
                    if (i + 1 < args.Length)
                    {
                        opt.IncludeUsers = args[++i]
                            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                            .ToList();
                    }
                    break;
                case "--exclude-users":
                    if (i + 1 < args.Length)
                    {
                        opt.ExcludeUsers = args[++i]
                            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                            .ToList();
                    }
                    break;
                case "--exclude-path":
                    if (i + 1 < args.Length)
                        opt.ExcludePaths.Add(args[++i]);
                    break;
            }
        }

        // If quiet without explicit whatif/apply — default WhatIf=true for safety
        // unless --apply was passed (handled above)
        return opt;
    }

    public static string HelpText =>
@"SVRanalyzer — тихий режим

  SVRanalyzer.exe --quiet --preset safe --whatif
  SVRanalyzer.exe --quiet --preset weekly --apply
  SVRanalyzer.exe --quiet --tasks wu,temp,chrome --whatif
  SVRanalyzer.exe --quiet --tasks temp --users User1,User2 --whatif
  SVRanalyzer.exe --quiet --tasks temp --exclude-path ""C:\ProgramData\1C"" --whatif

Параметры:
  --quiet, -q              без окна, только консоль/код выхода
  --preset, -p <id>        safe | system | browsers | weekly | <свой id>
  --tasks, -t <ids>        список id через запятую
  --users <names>          только эти профили (через запятую)
  --exclude-users <names>  пропустить профили
  --exclude-path <path>    whitelist пути (можно несколько раз)
  --whatif                 только проверка (по умолчанию в quiet)
  --apply                  реальное удаление
  --help                   эта справка

Коды выхода: 0 успех, 1 частичные ошибки, 2 критическая, 5 отмена, 6 reboot pending, 7 занято";
}

public static class CliRunner
{
    public static async Task<int> RunAsync(CliOptions options)
    {
        if (options.ShowHelp)
        {
            Console.WriteLine(CliParser.HelpText);
            return 0;
        }

        try
        {
            ScriptPackager.EnsureScriptsExtracted();
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("Ошибка подготовки скриптов: " + ex.Message);
            return 2;
        }

        var settings = SettingsStore.Load();
        var presets = SettingsStore.GetAllPresets(settings);
        var taskIds = options.TaskIds;

        if (!string.IsNullOrWhiteSpace(options.PresetId))
        {
            var preset = presets.FirstOrDefault(p =>
                p.Id.Equals(options.PresetId, StringComparison.OrdinalIgnoreCase)
                || p.Name.Equals(options.PresetId, StringComparison.OrdinalIgnoreCase));
            if (preset is null)
            {
                Console.Error.WriteLine("Пресет не найден: " + options.PresetId);
                return 2;
            }
            taskIds = preset.TaskIds.ToList();
            // If user didn't pass --apply, keep CLI WhatIf; if only preset, optional inherit
            Console.WriteLine($"Пресет: {preset.Name}");
        }

        if (taskIds.Count == 0)
        {
            Console.Error.WriteLine("Не указаны задачи. Используйте --preset или --tasks.");
            Console.WriteLine(CliParser.HelpText);
            return 2;
        }

        var catalog = BuildCatalog();
        var selected = catalog.Where(t => taskIds.Contains(t.Id, StringComparer.OrdinalIgnoreCase)).ToList();
        if (selected.Count == 0)
        {
            Console.Error.WriteLine("Ни одна задача не распознана.");
            return 2;
        }

        Console.WriteLine(options.WhatIf ? "Режим: WhatIf" : "Режим: APPLY");

        var includeUsers = options.IncludeUsers.Count > 0 ? options.IncludeUsers : settings.IncludeUsers;
        var excludeUsers = options.ExcludeUsers.Count > 0 ? options.ExcludeUsers : settings.ExcludeUsers;
        var excludePaths = options.ExcludePaths.Count > 0
            ? options.ExcludePaths.Concat(settings.ExcludePaths).Distinct(StringComparer.OrdinalIgnoreCase).ToList()
            : settings.ExcludePaths;
        var context = CleanupContext.FromSettings(includeUsers, excludeUsers, excludePaths);

        var native = new NativeCleanupRunner();
        var scriptsDir = ScriptPackager.EnsureScriptsExtracted();
        var runner = new ScriptRunner();
        var worst = 0;
        long freed = 0;

        void Log(string s) => Console.WriteLine(s);

        foreach (var task in selected)
        {
            Console.WriteLine($"--- {task.Title} [{task.EngineLabel}] ---");
            try
            {
                if (task.UseNativeEngine)
                {
                    var result = await native.RunAsync(task, options.WhatIf, Log, context).ConfigureAwait(false);
                    freed += result.FreedBytes;
                    worst = Math.Max(worst, NormalizeExit(result.ExitCode, result.Cancelled));
                    Console.WriteLine($"{task.Title}: {OutputParser.DescribeExitCode(result.ExitCode, result.Cancelled)} · {DirectoryCleaner.Format(result.FreedBytes)}");
                }
                else
                {
                    var args = task.ExtraArgs.ToList();
                    if (options.WhatIf) args.Add("-WhatIf");
                    if (task.Id == "appx" && !options.WhatIf) args.Add("-Apply");
                    if (task.Id == "spool" && !options.WhatIf) { /* Force already in ExtraArgs */ }

                    runner.OutputReceived += Log;
                    try
                    {
                        var results = await runner.RunSequentialAsync(scriptsDir, [(task.ScriptFileName, args.ToArray())]);
                        var r = results[0];
                        var f = OutputParser.TryParseFreedBytes(r.Output) ?? 0;
                        freed += f;
                        worst = Math.Max(worst, NormalizeExit(r.ExitCode, r.Cancelled));
                        Console.WriteLine($"{task.Title}: {OutputParser.DescribeExitCode(r.ExitCode, r.Cancelled)}");
                    }
                    finally
                    {
                        runner.OutputReceived -= Log;
                    }
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("Ошибка: " + ex.Message);
                worst = Math.Max(worst, 2);
            }
        }

        Console.WriteLine($"Итого освобождено ≈ {DirectoryCleaner.Format(freed)}");
        Console.WriteLine($"ExitCode={worst}");

        try
        {
            var report = new CleanupReportData
            {
                WhatIf = options.WhatIf,
                StartedAt = DateTime.Now,
                FinishedAt = DateTime.Now,
                Cancelled = worst == 5,
                HasFailures = worst is 1 or 2,
                TotalFreedBytes = freed,
                ExcludePathCount = context.ExcludePaths.Count
            };
            foreach (var task in selected)
            {
                report.Tasks.Add(new ReportTaskRow
                {
                    Title = task.Title,
                    Engine = task.EngineLabel,
                    Status = "см. консоль",
                    FreedBytes = 0,
                    ExitCode = worst
                });
            }
            var html = HtmlReportWriter.Write(report);
            Console.WriteLine("HTML: " + html);
        }
        catch (Exception ex)
        {
            Console.WriteLine("HTML report skipped: " + ex.Message);
        }

        return worst;
    }

    private static int NormalizeExit(int code, bool cancelled)
    {
        if (cancelled) return 5;
        return code;
    }

    public static List<CleanupTaskItem> BuildCatalog()
    {
        // Same catalog as GUI — keep in sync via shared builder ideally; duplicated for quiet boot.
        return
        [
            new CleanupTaskItem { Id="audit", Title="Аудит диска", Description="", ScriptFileName="audit_server_disk.ps1", IsSafeDefault=true, UseNativeEngine=true, Category="Аудит" },
            new CleanupTaskItem { Id="wu", Title="Кэш Windows Update", Description="", ScriptFileName="clear_windows_update_cache.ps1", IsSafeDefault=true, UseNativeEngine=true, Category="Система" },
            new CleanupTaskItem { Id="wlogs", Title="Старые журналы Windows", Description="", ScriptFileName="clear_windows_logs.ps1", ExtraArgs=["-Days","30"], IsSafeDefault=true, UseNativeEngine=true, Category="Система" },
            new CleanupTaskItem { Id="iis", Title="Журналы IIS", Description="", ScriptFileName="clear_iis_logs.ps1", ExtraArgs=["-Days","30"], IsSafeDefault=true, UseNativeEngine=true, Category="Система" },
            new CleanupTaskItem { Id="temp", Title="Временные файлы", Description="", ScriptFileName="clear_windows_temp_all_user_os.ps1", ExtraArgs=["-OlderThanDays","7"], IsSafeDefault=true, UseNativeEngine=true, Category="Система" },
            new CleanupTaskItem { Id="chrome", Title="Кэш Chrome", Description="", ScriptFileName="clear_cache_chrome.ps1", ExtraArgs=["-SkipActiveSessions"], IsSafeDefault=true, UseNativeEngine=true, Category="Браузеры" },
            new CleanupTaskItem { Id="edge", Title="Кэш Edge", Description="", ScriptFileName="clear_cache_edge.ps1", ExtraArgs=["-SkipActiveSessions"], IsSafeDefault=true, UseNativeEngine=true, Category="Браузеры" },
            new CleanupTaskItem { Id="firefox", Title="Кэш Firefox", Description="", ScriptFileName="clear_cache_firefox.ps1", ExtraArgs=["-SkipActiveSessions"], IsSafeDefault=true, UseNativeEngine=true, Category="Браузеры" },
            new CleanupTaskItem { Id="yandex", Title="Кэш Yandex", Description="", ScriptFileName="clear_cache_yandex.ps1", ExtraArgs=["-SkipActiveSessions"], IsSafeDefault=true, UseNativeEngine=true, Category="Браузеры" },
            new CleanupTaskItem { Id="spool", Title="Очередь печати", Description="", ScriptFileName="clear_print_spooler.ps1", ExtraArgs=["-Force"], IsSafeDefault=false, UseNativeEngine=true, Category="Опасно" },
            new CleanupTaskItem { Id="do", Title="Delivery Optimization", Description="", ScriptFileName="", IsSafeDefault=false, UseNativeEngine=true, Category="Опасно" },
            new CleanupTaskItem { Id="thumb", Title="Кэш эскизов", Description="", ScriptFileName="", IsSafeDefault=true, UseNativeEngine=true, Category="Система" },
            new CleanupTaskItem { Id="winsxs", Title="WinSxS / DISM", Description="", ScriptFileName="", IsSafeDefault=false, UseNativeEngine=true, Category="Опасно" },
            new CleanupTaskItem { Id="appx", Title="AppX", Description="", ScriptFileName="remove_optional_windows_apps.ps1", IsSafeDefault=false, UseNativeEngine=false, Category="Опасно" }
        ];
    }
}
