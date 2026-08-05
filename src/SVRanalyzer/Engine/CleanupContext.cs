using System.IO;

namespace SVRanalyzer.Engine;

/// <summary>
/// Runtime filters shared by C# cleanup operations.
/// </summary>
public sealed class CleanupContext
{
    /// <summary>If non-empty — only these profile folder names are processed.</summary>
    public HashSet<string> IncludeUsers { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Always skipped profile folder names.</summary>
    public HashSet<string> ExcludeUsers { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Paths that must never be deleted/scanned for cleanup size.</summary>
    public HashSet<string> ExcludePaths { get; } = new(StringComparer.OrdinalIgnoreCase);

    public static CleanupContext FromSettings(
        IEnumerable<string>? includeUsers,
        IEnumerable<string>? excludeUsers,
        IEnumerable<string>? excludePaths)
    {
        var ctx = new CleanupContext();
        foreach (var u in includeUsers ?? [])
        {
            if (!string.IsNullOrWhiteSpace(u)) ctx.IncludeUsers.Add(u.Trim());
        }
        foreach (var u in excludeUsers ?? [])
        {
            if (!string.IsNullOrWhiteSpace(u)) ctx.ExcludeUsers.Add(u.Trim());
        }
        foreach (var p in excludePaths ?? [])
        {
            if (string.IsNullOrWhiteSpace(p)) continue;
            try { ctx.ExcludePaths.Add(Path.GetFullPath(p.Trim())); }
            catch { ctx.ExcludePaths.Add(p.Trim()); }
        }

        // Sensible defaults for 1C / SQL / backups if list empty — still allow user to clear
        return ctx;
    }

    public bool IsUserAllowed(string profileName)
    {
        if (ExcludeUsers.Contains(profileName)) return false;
        if (IncludeUsers.Count == 0) return true;
        return IncludeUsers.Contains(profileName);
    }

    public bool IsPathExcluded(string path)
    {
        string full;
        try { full = Path.GetFullPath(path); }
        catch { full = path; }

        foreach (var ex in ExcludePaths)
        {
            if (full.StartsWith(ex, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    public string[] ExcludePathsArray => ExcludePaths.ToArray();
}
