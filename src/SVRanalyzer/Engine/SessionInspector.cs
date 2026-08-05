using System.Diagnostics;
using System.Management;

namespace SVRanalyzer.Engine;

public sealed class SessionInfo
{
    public string User { get; init; } = string.Empty;
    public string Browsers { get; init; } = string.Empty;
    public int ProcessCount { get; init; }
}

public static class SessionInspector
{
    private static readonly (string Process, string Label)[] Browsers =
    [
        ("chrome", "Chrome"),
        ("msedge", "Edge"),
        ("firefox", "Firefox"),
        ("browser", "Yandex")
    ];

    public static IReadOnlyList<SessionInfo> GetSessions()
    {
        var map = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        foreach (var (process, label) in Browsers)
        {
            foreach (var p in Process.GetProcessesByName(process))
            {
                try
                {
                    var user = GetOwner(p.Id) ?? "?";
                    if (!map.TryGetValue(user, out var set))
                    {
                        set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        map[user] = set;
                    }
                    set.Add(label);
                    counts[user] = counts.GetValueOrDefault(user) + 1;
                }
                catch { }
                finally { p.Dispose(); }
            }
        }

        // Also collect interactive users via explorer
        foreach (var p in Process.GetProcessesByName("explorer"))
        {
            try
            {
                var user = GetOwner(p.Id);
                if (string.IsNullOrWhiteSpace(user)) continue;
                if (!map.ContainsKey(user))
                {
                    map[user] = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    counts[user] = counts.GetValueOrDefault(user);
                }
            }
            catch { }
            finally { p.Dispose(); }
        }

        return map.Select(kv => new SessionInfo
        {
            User = kv.Key,
            Browsers = kv.Value.Count == 0 ? "—" : string.Join(", ", kv.Value.OrderBy(x => x)),
            ProcessCount = counts.GetValueOrDefault(kv.Key)
        })
        .OrderBy(x => x.User)
        .ToList();
    }

    public static IEnumerable<string> GetSummaryLines()
    {
        var sessions = GetSessions();
        if (sessions.Count == 0)
        {
            yield return "Активных пользовательских сессий с explorer/браузерами не найдено.";
            yield break;
        }

        foreach (var s in sessions)
        {
            yield return $"{s.User,-24} браузеры: {s.Browsers}  (процессов браузера: {s.ProcessCount})";
        }
    }

    private static string? GetOwner(int pid)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher($"SELECT * FROM Win32_Process WHERE ProcessId = {pid}");
            foreach (ManagementObject obj in searcher.Get())
            {
                var owner = obj.InvokeMethod("GetOwner", null, null);
                return owner?["User"]?.ToString();
            }
        }
        catch { }
        return null;
    }
}
