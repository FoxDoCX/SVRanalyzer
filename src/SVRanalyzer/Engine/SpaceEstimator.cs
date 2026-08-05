using System.IO;
using System.Management;
using SVRanalyzer.Models;

namespace SVRanalyzer.Engine;

public sealed class EstimateItem
{
    public required string TaskId { get; init; }
    public required string Title { get; init; }
    public long Bytes { get; init; }
    public string Note { get; init; } = string.Empty;
}

public static class SpaceEstimator
{
    private static readonly string[] SystemProfiles =
    [
        "Default", "Default User", "Public", "All Users", "defaultuser0", "WDAGUtilityAccount"
    ];

    private static readonly string[] ChromiumCacheDirs =
    [
        "Cache", @"Cache\Cache_Data", "Code Cache", "GPUCache", "DawnCache",
        "GrShaderCache", "ShaderCache", "Media Cache", @"Service Worker\CacheStorage"
    ];

    public static async Task<IReadOnlyList<EstimateItem>> EstimateAsync(
        IEnumerable<CleanupTaskItem> tasks,
        Action<string>? log = null,
        CleanupContext? context = null,
        CancellationToken token = default)
    {
        var ctx = context ?? new CleanupContext();
        return await Task.Run(() =>
        {
            var list = new List<EstimateItem>();
            foreach (var task in tasks)
            {
                token.ThrowIfCancellationRequested();
                log?.Invoke($"Оценка: {task.Title}...");
                list.Add(EstimateOne(task, ctx, token));
            }
            return (IReadOnlyList<EstimateItem>)list;
        }, token).ConfigureAwait(false);
    }

    private static EstimateItem EstimateOne(CleanupTaskItem task, CleanupContext ctx, CancellationToken token)
    {
        try
        {
            return task.Id switch
            {
                "wu" => Item(task, SizeOf(Path.Combine(WindowsRoot, "SoftwareDistribution", "Download"), ctx, token),
                    "весь кэш Download"),
                "wlogs" => Item(task, SumOld(WindowsLogPaths(), 30, [".log", ".cab", ".etl", ".tmp", ".old"],
                    ["CBS.log", "DISM.log", "setupact.log", "setuperr.log"], ctx, token), "файлы старше 30 дней"),
                "iis" => Item(task, SumOld(IisPaths(), 30, [".log", ".old", ".zip", ".gz"], null, ctx, token),
                    "файлы старше 30 дней"),
                "temp" => Item(task, EstimateTemp(ctx, token), "Temp старше 7 дней, без активных пользователей"),
                "chrome" => Item(task, EstimateChromium(@"AppData\Local\Google\Chrome\User Data", "chrome", ctx, token),
                    "кэш неактивных профилей"),
                "edge" => Item(task, EstimateChromium(@"AppData\Local\Microsoft\Edge\User Data", "msedge", ctx, token),
                    "кэш неактивных профилей"),
                "yandex" => Item(task, EstimateChromium(@"AppData\Local\Yandex\YandexBrowser\User Data", "browser", ctx, token),
                    "кэш неактивных профилей"),
                "firefox" => Item(task, EstimateFirefox(ctx, token), "локальный кэш неактивных профилей"),
                "audit" => Item(task, 0, "аудит ничего не удаляет"),
                "spool" => Item(task, SizeOf(Path.Combine(WindowsRoot, "System32", "spool", "PRINTERS"), ctx, token),
                    "все задания печати"),
                "do" => Item(task, EstimateDeliveryOptimization(ctx, token), "кэш Delivery Optimization"),
                "thumb" => Item(task, EstimateThumbnails(ctx, token), "thumbcache неактивных пользователей"),
                "winsxs" => Item(task, 0, "размер заранее неизвестен — DISM Analyze/Cleanup"),
                "appx" => Item(task, 0, "размер AppX заранее не оценивается"),
                _ => Item(task, 0, "нет оценки")
            };
        }
        catch (Exception ex)
        {
            return Item(task, 0, "ошибка оценки: " + ex.Message);
        }
    }

    private static EstimateItem Item(CleanupTaskItem task, long bytes, string note) => new()
    {
        TaskId = task.Id,
        Title = task.Title,
        Bytes = Math.Max(0, bytes),
        Note = note
    };

    private static string WindowsRoot => Environment.GetFolderPath(Environment.SpecialFolder.Windows);
    private static string SystemDriveRoot => Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";

    private static IEnumerable<string> WindowsLogPaths()
    {
        yield return Path.Combine(WindowsRoot, "Logs", "CBS");
        yield return Path.Combine(WindowsRoot, "Logs", "DISM");
        yield return Path.Combine(WindowsRoot, "Logs", "MoSetup");
        yield return Path.Combine(WindowsRoot, "Panther");
    }

    private static IEnumerable<string> IisPaths()
    {
        yield return Path.Combine(SystemDriveRoot, "inetpub", "logs", "LogFiles");
        yield return Path.Combine(WindowsRoot, "System32", "LogFiles", "HTTPERR");
    }

    private static long EstimateTemp(CleanupContext ctx, CancellationToken token)
    {
        long total = 0;
        var active = GetProcessOwners();
        var winTemp = Path.Combine(WindowsRoot, "Temp");
        if (!ctx.IsPathExcluded(winTemp))
            total += SumOld([winTemp], 7, null, null, ctx, token);

        var users = Path.Combine(SystemDriveRoot, "Users");
        if (!Directory.Exists(users)) return total;

        foreach (var userDir in Directory.EnumerateDirectories(users))
        {
            token.ThrowIfCancellationRequested();
            var name = Path.GetFileName(userDir);
            if (SystemProfiles.Contains(name, StringComparer.OrdinalIgnoreCase)) continue;
            if (!ctx.IsUserAllowed(name)) continue;
            if (active.Contains(name)) continue;
            var temp = Path.Combine(userDir, "AppData", "Local", "Temp");
            if (ctx.IsPathExcluded(temp)) continue;
            total += SumOld([temp], 7, null, null, ctx, token);
        }

        return total;
    }

    private static long EstimateChromium(string relativeUserData, string processName, CleanupContext ctx, CancellationToken token)
    {
        long total = 0;
        var busy = GetProcessOwners(processName);
        var users = Path.Combine(SystemDriveRoot, "Users");
        if (!Directory.Exists(users)) return 0;

        foreach (var userDir in Directory.EnumerateDirectories(users))
        {
            token.ThrowIfCancellationRequested();
            var name = Path.GetFileName(userDir);
            if (SystemProfiles.Contains(name, StringComparer.OrdinalIgnoreCase)) continue;
            if (!ctx.IsUserAllowed(name)) continue;
            if (busy.Contains(name)) continue;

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
                    total += SizeOf(Path.Combine(profile, rel), ctx, token);
                }
            }
        }

        return total;
    }

    private static long EstimateFirefox(CleanupContext ctx, CancellationToken token)
    {
        long total = 0;
        var busy = GetProcessOwners("firefox");
        var cacheDirs = new[] { "cache2", "startupCache", "shader-cache", "jumpListCache", "thumbnails" };
        var users = Path.Combine(SystemDriveRoot, "Users");
        if (!Directory.Exists(users)) return 0;

        foreach (var userDir in Directory.EnumerateDirectories(users))
        {
            token.ThrowIfCancellationRequested();
            var name = Path.GetFileName(userDir);
            if (SystemProfiles.Contains(name, StringComparer.OrdinalIgnoreCase)) continue;
            if (!ctx.IsUserAllowed(name)) continue;
            if (busy.Contains(name)) continue;

            var root = Path.Combine(userDir, "AppData", "Local", "Mozilla", "Firefox", "Profiles");
            if (!Directory.Exists(root) || ctx.IsPathExcluded(root)) continue;

            foreach (var profile in Directory.EnumerateDirectories(root))
            {
                foreach (var rel in cacheDirs)
                {
                    total += SizeOf(Path.Combine(profile, rel), ctx, token);
                }
            }
        }

        return total;
    }

    private static long EstimateDeliveryOptimization(CleanupContext ctx, CancellationToken token)
    {
        var win = WindowsRoot;
        long total = 0;
        foreach (var p in new[]
                 {
                     Path.Combine(win, "ServiceProfiles", "NetworkService", "AppData", "Local",
                         "Microsoft", "Windows", "DeliveryOptimization", "Cache"),
                     Path.Combine(win, "SoftwareDistribution", "DeliveryOptimization", "Cache")
                 })
        {
            total += SizeOf(p, ctx, token);
        }
        return total;
    }

    private static long EstimateThumbnails(CleanupContext ctx, CancellationToken token)
    {
        long total = 0;
        var active = GetProcessOwners();
        var users = Path.Combine(SystemDriveRoot, "Users");
        if (!Directory.Exists(users)) return 0;

        foreach (var userDir in Directory.EnumerateDirectories(users))
        {
            token.ThrowIfCancellationRequested();
            var name = Path.GetFileName(userDir);
            if (SystemProfiles.Contains(name, StringComparer.OrdinalIgnoreCase)) continue;
            if (!ctx.IsUserAllowed(name)) continue;
            if (active.Contains(name)) continue;
            var explorer = Path.Combine(userDir, "AppData", "Local", "Microsoft", "Windows", "Explorer");
            if (!Directory.Exists(explorer) || ctx.IsPathExcluded(explorer)) continue;
            try
            {
                foreach (var file in Directory.EnumerateFiles(explorer, "thumbcache_*.db"))
                {
                    if (ctx.IsPathExcluded(file)) continue;
                    try { total += new FileInfo(file).Length; } catch { }
                }
            }
            catch { }
        }

        return total;
    }

    private static long SumOld(
        IEnumerable<string> roots,
        int olderThanDays,
        IEnumerable<string>? extensions,
        IEnumerable<string>? excludeNames,
        CleanupContext ctx,
        CancellationToken token)
    {
        var ext = extensions?.Select(e => e.StartsWith('.') ? e : "." + e).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var exclude = excludeNames?.ToHashSet(StringComparer.OrdinalIgnoreCase) ?? [];
        var cutoff = DateTime.Now.AddDays(-olderThanDays);
        long total = 0;

        foreach (var root in roots)
        {
            if (!Directory.Exists(root) || ctx.IsPathExcluded(root)) continue;
            var stack = new Stack<string>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                token.ThrowIfCancellationRequested();
                var current = stack.Pop();
                if (ctx.IsPathExcluded(current)) continue;
                DirectoryInfo dir;
                try { dir = new DirectoryInfo(current); }
                catch { continue; }

                try
                {
                    foreach (var file in dir.EnumerateFiles())
                    {
                        try
                        {
                            if (PathUtil.IsReparsePoint(file)) continue;
                            if (ctx.IsPathExcluded(file.FullName)) continue;
                            if (exclude.Contains(file.Name)) continue;
                            if (ext is { Count: > 0 } && !ext.Contains(file.Extension)) continue;
                            if (file.LastWriteTime >= cutoff) continue;
                            total += file.Length;
                        }
                        catch { }
                    }

                    foreach (var child in dir.EnumerateDirectories())
                    {
                        try
                        {
                            if (PathUtil.IsReparsePoint(child)) continue;
                            if (ctx.IsPathExcluded(child.FullName)) continue;
                            stack.Push(child.FullName);
                        }
                        catch { }
                    }
                }
                catch { }
            }
        }

        return total;
    }

    private static long SizeOf(string path, CleanupContext ctx, CancellationToken token)
    {
        if (!Directory.Exists(path) || ctx.IsPathExcluded(path)) return 0;
        return PathUtil.GetDirectorySize(path, token: token);
    }

    private static HashSet<string> GetProcessOwners(string? processName = null)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var query = string.IsNullOrWhiteSpace(processName)
                ? "SELECT ProcessId FROM Win32_Process"
                : $"SELECT ProcessId FROM Win32_Process WHERE Name = '{processName}.exe'";

            // For chrome etc GetProcessesByName is more reliable for filtering
            if (!string.IsNullOrWhiteSpace(processName))
            {
                foreach (var p in System.Diagnostics.Process.GetProcessesByName(processName))
                {
                    try
                    {
                        using var searcher = new ManagementObjectSearcher(
                            $"SELECT * FROM Win32_Process WHERE ProcessId = {p.Id}");
                        foreach (ManagementObject obj in searcher.Get())
                        {
                            var owner = obj.InvokeMethod("GetOwner", null, null);
                            var user = owner?["User"]?.ToString();
                            if (!string.IsNullOrWhiteSpace(user)) set.Add(user);
                        }
                    }
                    catch { }
                    finally { p.Dispose(); }
                }
                return set;
            }

            using var all = new ManagementObjectSearcher(query);
            foreach (ManagementObject obj in all.Get())
            {
                try
                {
                    var owner = obj.InvokeMethod("GetOwner", null, null);
                    var user = owner?["User"]?.ToString();
                    if (!string.IsNullOrWhiteSpace(user)) set.Add(user);
                }
                catch { }
            }
        }
        catch { }

        return set;
    }
}
