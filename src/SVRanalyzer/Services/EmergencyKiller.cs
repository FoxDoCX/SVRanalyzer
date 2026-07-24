using System.Diagnostics;
using System.IO;
using System.Management;

namespace SVRanalyzer.Services;

public static class EmergencyKiller
{
    private static readonly string[] ScriptMarkers =
    [
        "ServerCleanup",
        "audit_server_disk.ps1",
        "clear_windows_update_cache.ps1",
        "clear_windows_logs.ps1",
        "clear_iis_logs.ps1",
        "clear_print_spooler.ps1",
        "clear_windows_temp_all_user_os.ps1",
        "clear_cache_chrome.ps1",
        "clear_cache_edge.ps1",
        "clear_cache_firefox.ps1",
        "clear_cache_yandex.ps1",
        "remove_optional_windows_apps.ps1",
        "Invoke-ServerCleanup.ps1",
        "ServerCleanup.Common.psm1",
        "SVRanalyzer"
    ];

    public static int KillRelatedProcesses(int? currentChildPid = null, bool includeSelf = true)
    {
        var killed = 0;
        var selfPid = Environment.ProcessId;
        var targets = new HashSet<int>();

        if (currentChildPid is int child && child > 0)
        {
            CollectTree(child, targets);
        }

        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT ProcessId, Name, CommandLine FROM Win32_Process");
            foreach (ManagementObject obj in searcher.Get())
            {
                var pid = Convert.ToInt32(obj["ProcessId"]);
                var name = (obj["Name"]?.ToString() ?? string.Empty);
                var cmd = obj["CommandLine"]?.ToString() ?? string.Empty;
                var baseName = Path.GetFileNameWithoutExtension(name);

                var isPowerShell = baseName.Equals("powershell", StringComparison.OrdinalIgnoreCase)
                                   || baseName.Equals("pwsh", StringComparison.OrdinalIgnoreCase);
                var isApp = baseName.Equals("SVRanalyzer", StringComparison.OrdinalIgnoreCase);

                var relatedScript = ScriptMarkers.Any(m =>
                    cmd.Contains(m, StringComparison.OrdinalIgnoreCase));

                if (targets.Contains(pid))
                {
                    continue;
                }

                if (isPowerShell && relatedScript)
                {
                    targets.Add(pid);
                    CollectTree(pid, targets);
                }
                else if (isApp && pid != selfPid)
                {
                    targets.Add(pid);
                    CollectTree(pid, targets);
                }
            }
        }
        catch
        {
            // WMI may fail; child PID tree is still enough
        }

        foreach (var pid in targets.Where(p => p != selfPid).Distinct())
        {
            try
            {
                ScriptRunner.KillTreeById(pid);
                killed++;
            }
            catch
            {
                // ignored
            }
        }

        if (includeSelf)
        {
            try
            {
                Process.GetCurrentProcess().Kill(entireProcessTree: true);
            }
            catch
            {
                Environment.Exit(99);
            }
        }

        return killed;
    }

    private static void CollectTree(int pid, HashSet<int> targets)
    {
        targets.Add(pid);
        try
        {
            using var searcher = new ManagementObjectSearcher(
                $"SELECT ProcessId FROM Win32_Process WHERE ParentProcessId = {pid}");
            foreach (var obj in searcher.Get())
            {
                var childId = Convert.ToInt32(obj["ProcessId"]);
                if (targets.Add(childId))
                {
                    CollectTree(childId, targets);
                }
            }
        }
        catch
        {
            // ignored
        }
    }
}
