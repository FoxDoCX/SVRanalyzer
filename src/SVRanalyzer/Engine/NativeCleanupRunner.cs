using System.Diagnostics;
using System.IO;
using System.Management;
using System.ServiceProcess;
using System.Text;
using SVRanalyzer.Models;

namespace SVRanalyzer.Engine;

public sealed class NativeCleanupRunner
{
    private readonly DirectoryCleaner _cleaner = new();
    private CancellationTokenSource? _cts;

    public bool IsRunning => _cts is { IsCancellationRequested: false } && _busy;
    private volatile bool _busy;

    public void Cancel() => _cts?.Cancel();

    public async Task<CleanupResult> RunAsync(
        CleanupTaskItem task,
        bool whatIf,
        Action<string>? log,
        CleanupContext? context = null,
        CancellationToken external = default)
    {
        _cts?.Cancel();
        _cts = CancellationTokenSource.CreateLinkedTokenSource(external);
        var token = _cts.Token;
        _busy = true;
        var ctx = context ?? new CleanupContext();

        try
        {
            return await Task.Run(() =>
            {
                token.ThrowIfCancellationRequested();
                var result = task.Id switch
                {
                    "audit" => RunAudit(token, log),
                    "temp" => ClearTemp(whatIf, ctx, token, log),
                    "iis" => ClearIis(whatIf, ctx, token, log),
                    "wlogs" => ClearWindowsLogs(whatIf, ctx, token, log),
                    "wu" => ClearWindowsUpdate(whatIf, ctx, token, log),
                    "spool" => ClearSpooler(whatIf, token, log),
                    "do" => ClearDeliveryOptimization(whatIf, ctx, token, log),
                    "thumb" => ClearThumbnails(whatIf, ctx, token, log),
                    "winsxs" => RunWinSxSCleanup(whatIf, token, log),
                    "chrome" => ClearChromium(task, @"AppData\Local\Google\Chrome\User Data", "chrome", whatIf, ctx, token, log),
                    "edge" => ClearChromium(task, @"AppData\Local\Microsoft\Edge\User Data", "msedge", whatIf, ctx, token, log),
                    "yandex" => ClearChromium(task, @"AppData\Local\Yandex\YandexBrowser\User Data", "browser", whatIf, ctx, token, log),
                    "firefox" => ClearFirefox(whatIf, ctx, token, log),
                    _ => new CleanupResult
                    {
                        TaskId = task.Id,
                        Title = task.Title,
                        ExitCode = 2,
                        Log = "Операция не реализована в C#-движке."
                    }
                };

                return new CleanupResult
                {
                    TaskId = task.Id,
                    Title = task.Title,
                    ExitCode = result.ExitCode,
                    Cancelled = result.Cancelled,
                    DeletedFiles = result.DeletedFiles,
                    DeletedDirectories = result.DeletedDirectories,
                    FailedItems = result.FailedItems,
                    SkippedItems = result.SkippedItems,
                    SizeBeforeBytes = result.SizeBeforeBytes,
                    SizeAfterBytes = result.SizeAfterBytes,
                    Log = result.Log,
                    AuditReport = result.AuditReport
                };
            }, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            log?.Invoke(">>> C#-задача остановлена.");
            return new CleanupResult
            {
                TaskId = task.Id,
                Title = task.Title,
                ExitCode = 5,
                Cancelled = true,
                Log = "Cancelled"
            };
        }
        finally
        {
            _busy = false;
        }
    }

    private CleanupResult RunAudit(CancellationToken token, Action<string>? log)
    {
        log?.Invoke("[C#] Аудит диска...");
        try
        {
            // sync wait already inside Task.Run of RunAsync
            var report = DiskAuditor.RunAsync(log, token).GetAwaiter().GetResult();
            return new CleanupResult
            {
                ExitCode = 0,
                Log = string.Join(Environment.NewLine, report.Lines),
                AuditReport = report
            };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            log?.Invoke("Ошибка аудита: " + ex.Message);
            return new CleanupResult { ExitCode = 2, Log = ex.Message };
        }
    }

    private static readonly string[] SystemProfiles =
    [
        "Default", "Default User", "Public", "All Users", "defaultuser0", "WDAGUtilityAccount"
    ];

    private static readonly string[] ChromiumCacheDirs =
    [
        "Cache",
        @"Cache\Cache_Data",
        "Code Cache",
        "GPUCache",
        "DawnCache",
        "GrShaderCache",
        "ShaderCache",
        "Media Cache",
        @"Service Worker\CacheStorage"
    ];

    private CleanupResult ClearTemp(bool whatIf, CleanupContext ctx, CancellationToken token, Action<string>? log)
    {
        log?.Invoke("[C#] Очистка временных файлов (старше 7 дней)...");
        var active = GetActiveUserNames();
        long before = 0, after = 0;
        var deletedFiles = 0;
        var deletedDirs = 0;
        var failed = 0;
        var skipped = 0;
        var sb = new StringBuilder();

        void Acc(CleanupResult r)
        {
            before += r.SizeBeforeBytes;
            after += r.SizeAfterBytes;
            deletedFiles += r.DeletedFiles;
            deletedDirs += r.DeletedDirectories;
            failed += r.FailedItems;
            skipped += r.SkippedItems;
            sb.AppendLine(r.Log);
        }

        var winTemp = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp");
        if (!ctx.IsPathExcluded(winTemp))
        {
            Acc(_cleaner.ClearContents(winTemp, olderThanDays: 7, whatIf: whatIf,
                excludePaths: ctx.ExcludePathsArray, token: token, log: log));
        }

        var users = Path.Combine(Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\", "Users");
        if (Directory.Exists(users))
        {
            foreach (var userDir in Directory.EnumerateDirectories(users))
            {
                token.ThrowIfCancellationRequested();
                var name = Path.GetFileName(userDir);
                if (SystemProfiles.Contains(name, StringComparer.OrdinalIgnoreCase))
                {
                    skipped++;
                    continue;
                }

                if (!ctx.IsUserAllowed(name))
                {
                    log?.Invoke($"Пропуск по фильтру пользователей: {name}");
                    skipped++;
                    continue;
                }

                if (active.Contains(name))
                {
                    log?.Invoke($"Пропуск активного пользователя: {name}");
                    skipped++;
                    continue;
                }

                var temp = Path.Combine(userDir, "AppData", "Local", "Temp");
                if (ctx.IsPathExcluded(temp)) continue;
                Acc(_cleaner.ClearContents(temp, olderThanDays: 7, whatIf: whatIf,
                    excludePaths: ctx.ExcludePathsArray, token: token, log: log));
            }
        }

        return new CleanupResult
        {
            ExitCode = failed > 0 ? 1 : 0,
            DeletedFiles = deletedFiles,
            DeletedDirectories = deletedDirs,
            FailedItems = failed,
            SkippedItems = skipped,
            SizeBeforeBytes = before,
            SizeAfterBytes = after,
            Log = sb.ToString()
        };
    }

    private CleanupResult ClearSpooler(bool whatIf, CancellationToken token, Action<string>? log)
    {
        log?.Invoke("[C#] Очистка очереди печати...");
        log?.Invoke("ВНИМАНИЕ: будут удалены ВСЕ текущие задания печати.");
        var spool = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            "System32", "spool", "PRINTERS");

        ServiceControllerStatus? initial = null;
        try
        {
            using var sc = new ServiceController("Spooler");
            initial = sc.Status;
            if (!whatIf && sc.Status != ServiceControllerStatus.Stopped)
            {
                log?.Invoke("Остановка Spooler...");
                sc.Stop();
                sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(60));
            }

            var result = _cleaner.ClearContents(spool, whatIf: whatIf, token: token, log: log);
            return result;
        }
        catch (Exception ex)
        {
            log?.Invoke("Ошибка Spooler: " + ex.Message);
            return new CleanupResult { ExitCode = 2, Log = ex.Message };
        }
        finally
        {
            if (initial == ServiceControllerStatus.Running && !whatIf)
            {
                try
                {
                    using var sc = new ServiceController("Spooler");
                    if (sc.Status != ServiceControllerStatus.Running)
                    {
                        log?.Invoke("Запуск Spooler...");
                        sc.Start();
                        sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(60));
                    }
                }
                catch (Exception ex)
                {
                    log?.Invoke("Не удалось восстановить Spooler: " + ex.Message);
                }
            }
        }
    }

    private CleanupResult ClearIis(bool whatIf, CleanupContext ctx, CancellationToken token, Action<string>? log)
    {
        log?.Invoke("[C#] Очистка журналов IIS / HTTPERR...");
        var root = Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";
        var paths = new[]
        {
            Path.Combine(root, "inetpub", "logs", "LogFiles"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "LogFiles", "HTTPERR")
        }.Where(p => !ctx.IsPathExcluded(p));

        return Aggregate(paths.Select(p =>
            _cleaner.ClearContents(p, olderThanDays: 30,
                extensions: [".log", ".old", ".zip", ".gz"],
                excludePaths: ctx.ExcludePathsArray,
                whatIf: whatIf, token: token, log: log)));
    }

    private CleanupResult ClearWindowsLogs(bool whatIf, CleanupContext ctx, CancellationToken token, Action<string>? log)
    {
        log?.Invoke("[C#] Очистка старых журналов Windows...");
        var win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var paths = new[]
        {
            Path.Combine(win, "Logs", "CBS"),
            Path.Combine(win, "Logs", "DISM"),
            Path.Combine(win, "Logs", "MoSetup"),
            Path.Combine(win, "Panther")
        }.Where(p => !ctx.IsPathExcluded(p));

        return Aggregate(paths.Select(p =>
            _cleaner.ClearContents(p, olderThanDays: 30,
                extensions: [".log", ".cab", ".etl", ".tmp", ".old"],
                excludeNames: ["CBS.log", "DISM.log", "setupact.log", "setuperr.log"],
                excludePaths: ctx.ExcludePathsArray,
                whatIf: whatIf, token: token, log: log)));
    }

    private CleanupResult ClearWindowsUpdate(bool whatIf, CleanupContext ctx, CancellationToken token, Action<string>? log)
    {
        log?.Invoke("[C#] Очистка кэша Windows Update...");
        if (IsRebootPending())
        {
            log?.Invoke("Обнаружена ожидающая перезагрузка — очистка отменена (код 6).");
            return new CleanupResult { ExitCode = 6, Log = "Reboot pending" };
        }

        var cache = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            "SoftwareDistribution", "Download");
        if (ctx.IsPathExcluded(cache))
        {
            log?.Invoke("Путь в whitelist исключений — пропуск.");
            return new CleanupResult { ExitCode = 0, SkippedItems = 1, Log = "excluded" };
        }

        var states = new List<(string Name, ServiceControllerStatus Initial)>();

        try
        {
            foreach (var name in new[] { "wuauserv", "bits" })
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    using var sc = new ServiceController(name);
                    states.Add((name, sc.Status));
                    if (!whatIf && sc.Status != ServiceControllerStatus.Stopped)
                    {
                        log?.Invoke($"Остановка службы {name}...");
                        sc.Stop();
                        sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(60));
                    }
                }
                catch (Exception ex)
                {
                    log?.Invoke($"Служба {name}: {ex.Message}");
                }
            }

            return _cleaner.ClearContents(cache, whatIf: whatIf,
                excludePaths: ctx.ExcludePathsArray, token: token, log: log);
        }
        finally
        {
            foreach (var state in states)
            {
                if (state.Initial != ServiceControllerStatus.Running) continue;
                try
                {
                    using var sc = new ServiceController(state.Name);
                    if (sc.Status != ServiceControllerStatus.Running)
                    {
                        log?.Invoke($"Запуск службы {state.Name}...");
                        sc.Start();
                        sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(60));
                    }
                }
                catch (Exception ex)
                {
                    log?.Invoke($"Не удалось восстановить {state.Name}: {ex.Message}");
                }
            }
        }
    }

    private CleanupResult ClearChromium(
        CleanupTaskItem task,
        string relativeUserData,
        string processName,
        bool whatIf,
        CleanupContext ctx,
        CancellationToken token,
        Action<string>? log)
    {
        log?.Invoke($"[C#] Кэш браузера ({task.Title}), процессы не закрываем...");
        var busy = GetProcessOwners(processName);
        long before = 0, after = 0;
        var deletedFiles = 0; var deletedDirs = 0; var failed = 0; var skipped = 0;
        var sb = new StringBuilder();

        var users = Path.Combine(Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\", "Users");
        if (!Directory.Exists(users))
        {
            return new CleanupResult { ExitCode = 0, SkippedItems = 1, Log = "Users missing" };
        }

        foreach (var userDir in Directory.EnumerateDirectories(users))
        {
            token.ThrowIfCancellationRequested();
            var name = Path.GetFileName(userDir);
            if (SystemProfiles.Contains(name, StringComparer.OrdinalIgnoreCase)) continue;
            if (!ctx.IsUserAllowed(name))
            {
                log?.Invoke($"Пропуск по фильтру: {name}");
                skipped++;
                continue;
            }
            if (busy.Contains(name))
            {
                log?.Invoke($"Пропуск занятого профиля: {name}");
                skipped++;
                continue;
            }

            var userData = Path.Combine(userDir, relativeUserData);
            if (!Directory.Exists(userData) || ctx.IsPathExcluded(userData)) continue;

            foreach (var profile in Directory.EnumerateDirectories(userData))
            {
                var leaf = Path.GetFileName(profile);
                if (!(leaf.Equals("Default", StringComparison.OrdinalIgnoreCase)
                      || leaf.StartsWith("Profile ", StringComparison.OrdinalIgnoreCase)
                      || leaf.Equals("Guest Profile", StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                foreach (var rel in ChromiumCacheDirs)
                {
                    var target = Path.Combine(profile, rel);
                    if (!Directory.Exists(target) || ctx.IsPathExcluded(target)) continue;
                    var r = _cleaner.ClearContents(target, whatIf: whatIf,
                        excludePaths: ctx.ExcludePathsArray, token: token, log: log);
                    before += r.SizeBeforeBytes;
                    after += r.SizeAfterBytes;
                    deletedFiles += r.DeletedFiles;
                    deletedDirs += r.DeletedDirectories;
                    failed += r.FailedItems;
                    skipped += r.SkippedItems;
                    sb.AppendLine(r.Log);
                }
            }
        }

        return new CleanupResult
        {
            ExitCode = failed > 0 ? 1 : 0,
            DeletedFiles = deletedFiles,
            DeletedDirectories = deletedDirs,
            FailedItems = failed,
            SkippedItems = skipped,
            SizeBeforeBytes = before,
            SizeAfterBytes = after,
            Log = sb.ToString()
        };
    }

    private CleanupResult ClearFirefox(bool whatIf, CleanupContext ctx, CancellationToken token, Action<string>? log)
    {
        log?.Invoke("[C#] Кэш Firefox (локальный)...");
        var busy = GetProcessOwners("firefox");
        var cacheDirs = new[] { "cache2", "startupCache", "shader-cache", "jumpListCache", "thumbnails" };
        long before = 0, after = 0;
        var deletedFiles = 0; var deletedDirs = 0; var failed = 0; var skipped = 0;
        var sb = new StringBuilder();

        var users = Path.Combine(Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\", "Users");
        if (!Directory.Exists(users))
        {
            return new CleanupResult { ExitCode = 0, SkippedItems = 1 };
        }

        foreach (var userDir in Directory.EnumerateDirectories(users))
        {
            token.ThrowIfCancellationRequested();
            var name = Path.GetFileName(userDir);
            if (SystemProfiles.Contains(name, StringComparer.OrdinalIgnoreCase)) continue;
            if (!ctx.IsUserAllowed(name))
            {
                skipped++;
                continue;
            }
            if (busy.Contains(name))
            {
                skipped++;
                log?.Invoke($"Пропуск занятого Firefox-профиля: {name}");
                continue;
            }

            var root = Path.Combine(userDir, "AppData", "Local", "Mozilla", "Firefox", "Profiles");
            if (!Directory.Exists(root) || ctx.IsPathExcluded(root)) continue;

            foreach (var profile in Directory.EnumerateDirectories(root))
            {
                foreach (var rel in cacheDirs)
                {
                    var target = Path.Combine(profile, rel);
                    if (!Directory.Exists(target) || ctx.IsPathExcluded(target)) continue;
                    var r = _cleaner.ClearContents(target, whatIf: whatIf,
                        excludePaths: ctx.ExcludePathsArray, token: token, log: log);
                    before += r.SizeBeforeBytes;
                    after += r.SizeAfterBytes;
                    deletedFiles += r.DeletedFiles;
                    deletedDirs += r.DeletedDirectories;
                    failed += r.FailedItems;
                    skipped += r.SkippedItems;
                    sb.AppendLine(r.Log);
                }
            }
        }

        return new CleanupResult
        {
            ExitCode = failed > 0 ? 1 : 0,
            DeletedFiles = deletedFiles,
            DeletedDirectories = deletedDirs,
            FailedItems = failed,
            SkippedItems = skipped,
            SizeBeforeBytes = before,
            SizeAfterBytes = after,
            Log = sb.ToString()
        };
    }

    private CleanupResult ClearDeliveryOptimization(bool whatIf, CleanupContext ctx, CancellationToken token, Action<string>? log)
    {
        log?.Invoke("[C#] Delivery Optimization Cache...");
        var win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var paths = new[]
        {
            Path.Combine(win, "ServiceProfiles", "NetworkService", "AppData", "Local",
                "Microsoft", "Windows", "DeliveryOptimization", "Cache"),
            Path.Combine(win, "SoftwareDistribution", "DeliveryOptimization", "Cache")
        }.Where(p => Directory.Exists(p) && !ctx.IsPathExcluded(p));

        return Aggregate(paths.Select(p =>
            _cleaner.ClearContents(p, whatIf: whatIf, excludePaths: ctx.ExcludePathsArray, token: token, log: log)));
    }

    private CleanupResult ClearThumbnails(bool whatIf, CleanupContext ctx, CancellationToken token, Action<string>? log)
    {
        log?.Invoke("[C#] Кэш эскизов (thumbcache)...");
        var active = GetActiveUserNames();
        long before = 0, after = 0;
        var deletedFiles = 0;
        var failed = 0;
        var skipped = 0;
        var sb = new StringBuilder();

        var users = Path.Combine(Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\", "Users");
        if (!Directory.Exists(users))
            return new CleanupResult { ExitCode = 0, Log = "Нет C:\\Users" };

        foreach (var userDir in Directory.EnumerateDirectories(users))
        {
            token.ThrowIfCancellationRequested();
            var name = Path.GetFileName(userDir);
            if (SystemProfiles.Contains(name, StringComparer.OrdinalIgnoreCase)) { skipped++; continue; }
            if (!ctx.IsUserAllowed(name)) { skipped++; continue; }
            if (active.Contains(name))
            {
                log?.Invoke($"Пропуск активного пользователя: {name}");
                skipped++;
                continue;
            }

            var explorer = Path.Combine(userDir, "AppData", "Local", "Microsoft", "Windows", "Explorer");
            if (!Directory.Exists(explorer) || ctx.IsPathExcluded(explorer)) continue;

            try
            {
                foreach (var file in Directory.EnumerateFiles(explorer, "thumbcache_*.db"))
                {
                    token.ThrowIfCancellationRequested();
                    if (ctx.IsPathExcluded(file)) continue;
                    long size = 0;
                    try { size = new FileInfo(file).Length; } catch { }
                    before += size;
                    if (whatIf)
                    {
                        log?.Invoke($"WhatIf: {file}");
                        deletedFiles++;
                    }
                    else
                    {
                        try
                        {
                            File.SetAttributes(file, FileAttributes.Normal);
                            File.Delete(file);
                            deletedFiles++;
                        }
                        catch (Exception ex)
                        {
                            failed++;
                            log?.Invoke($"Не удалось: {file} — {ex.Message}");
                            after += size;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                failed++;
                sb.AppendLine(ex.Message);
            }
        }

        return new CleanupResult
        {
            ExitCode = failed > 0 ? 1 : 0,
            DeletedFiles = deletedFiles,
            FailedItems = failed,
            SkippedItems = skipped,
            SizeBeforeBytes = before,
            SizeAfterBytes = after,
            Log = sb.ToString()
        };
    }

    private CleanupResult RunWinSxSCleanup(bool whatIf, CancellationToken token, Action<string>? log)
    {
        log?.Invoke("[C#] WinSxS через DISM...");
        if (whatIf)
        {
            log?.Invoke("WhatIf: AnalyzeComponentStore (без удаления).");
            return RunDism("/Online /Cleanup-Image /AnalyzeComponentStore", token, log);
        }

        log?.Invoke("ВНИМАНИЕ: StartComponentCleanup. /ResetBase НЕ используется.");
        log?.Invoke("Операция может занять долгое время.");
        return RunDism("/Online /Cleanup-Image /StartComponentCleanup", token, log);
    }

    private static CleanupResult RunDism(string arguments, CancellationToken token, Action<string>? log)
    {
        var dism = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            "System32", "Dism.exe");
        if (!File.Exists(dism))
        {
            log?.Invoke("DISM не найден: " + dism);
            return new CleanupResult { ExitCode = 2, Log = "DISM not found" };
        }

        try
        {
            using var proc = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = dism,
                    Arguments = arguments,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                }
            };
            var sb = new StringBuilder();
            proc.OutputDataReceived += (_, e) =>
            {
                if (e.Data is null) return;
                sb.AppendLine(e.Data);
                log?.Invoke(e.Data);
            };
            proc.ErrorDataReceived += (_, e) =>
            {
                if (e.Data is null) return;
                sb.AppendLine(e.Data);
                log?.Invoke(e.Data);
            };
            proc.Start();
            proc.BeginOutputReadLine();
            proc.BeginErrorReadLine();

            while (!proc.WaitForExit(500))
            {
                if (token.IsCancellationRequested)
                {
                    try { proc.Kill(entireProcessTree: true); } catch { }
                    token.ThrowIfCancellationRequested();
                }
            }

            var code = proc.ExitCode == 0 ? 0 : 1;
            log?.Invoke($"DISM ExitCode={proc.ExitCode}");
            return new CleanupResult { ExitCode = code, Log = sb.ToString() };
        }
        catch (OperationCanceledException)
        {
            return new CleanupResult { ExitCode = 5, Cancelled = true, Log = "Отменено" };
        }
        catch (Exception ex)
        {
            log?.Invoke("Ошибка DISM: " + ex.Message);
            return new CleanupResult { ExitCode = 2, Log = ex.Message };
        }
    }

    private static CleanupResult Aggregate(IEnumerable<CleanupResult> parts)
    {
        long before = 0, after = 0;
        var df = 0; var dd = 0; var fail = 0; var skip = 0;
        var sb = new StringBuilder();
        foreach (var r in parts)
        {
            before += r.SizeBeforeBytes;
            after += r.SizeAfterBytes;
            df += r.DeletedFiles;
            dd += r.DeletedDirectories;
            fail += r.FailedItems;
            skip += r.SkippedItems;
            sb.AppendLine(r.Log);
        }

        return new CleanupResult
        {
            ExitCode = fail > 0 ? 1 : 0,
            DeletedFiles = df,
            DeletedDirectories = dd,
            FailedItems = fail,
            SkippedItems = skip,
            SizeBeforeBytes = before,
            SizeAfterBytes = after,
            Log = sb.ToString()
        };
    }

    private static HashSet<string> GetActiveUserNames()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT * FROM Win32_Process");
            foreach (ManagementObject obj in searcher.Get())
            {
                try
                {
                    var outParams = obj.InvokeMethod("GetOwner", null, null);
                    var user = outParams?["User"]?.ToString();
                    if (!string.IsNullOrWhiteSpace(user)) set.Add(user);
                }
                catch
                {
                    // ignore
                }
            }
        }
        catch
        {
            // ignore
        }

        return set;
    }

    private static HashSet<string> GetProcessOwners(string processName)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var p in Process.GetProcessesByName(processName))
            {
                try
                {
                    using var searcher = new ManagementObjectSearcher(
                        $"SELECT * FROM Win32_Process WHERE ProcessId = {p.Id}");
                    foreach (ManagementObject obj in searcher.Get())
                    {
                        var outParams = obj.InvokeMethod("GetOwner", null, null);
                        var user = outParams?["User"]?.ToString();
                        if (!string.IsNullOrWhiteSpace(user)) set.Add(user);
                    }
                }
                catch
                {
                    // ignore
                }
                finally
                {
                    p.Dispose();
                }
            }
        }
        catch
        {
            // ignore
        }

        return set;
    }

    private static bool IsRebootPending()
    {
        try
        {
            if (Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                    @"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending") != null)
                return true;
            if (Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                    @"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired") != null)
                return true;
            using var sm = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                @"SYSTEM\CurrentControlSet\Control\Session Manager");
            if (sm?.GetValue("PendingFileRenameOperations") != null) return true;
        }
        catch
        {
            // ignore
        }

        return false;
    }
}
