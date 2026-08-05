using System.IO;

namespace SVRanalyzer.Engine;

public sealed class CleanupResult
{
    public string TaskId { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public int ExitCode { get; init; }
    public bool Cancelled { get; init; }
    public int DeletedFiles { get; init; }
    public int DeletedDirectories { get; init; }
    public int FailedItems { get; init; }
    public int SkippedItems { get; init; }
    public long SizeBeforeBytes { get; init; }
    public long SizeAfterBytes { get; init; }
    public long FreedBytes => Math.Max(0, SizeBeforeBytes - SizeAfterBytes);
    public string Log { get; init; } = string.Empty;
    public DiskAuditReport? AuditReport { get; init; }
}

public static class PathUtil
{
    public static bool IsReparsePoint(FileSystemInfo info)
        => (info.Attributes & FileAttributes.ReparsePoint) == FileAttributes.ReparsePoint;

    public static long GetDirectorySize(string path, bool skipReparse = true, CancellationToken token = default)
    {
        if (!Directory.Exists(path))
        {
            return 0;
        }

        long total = 0;
        var stack = new Stack<string>();
        stack.Push(path);

        while (stack.Count > 0)
        {
            token.ThrowIfCancellationRequested();
            var current = stack.Pop();
            DirectoryInfo dir;
            try
            {
                dir = new DirectoryInfo(current);
            }
            catch
            {
                continue;
            }

            try
            {
                foreach (var file in dir.EnumerateFiles())
                {
                    token.ThrowIfCancellationRequested();
                    try
                    {
                        if (skipReparse && IsReparsePoint(file)) continue;
                        total += file.Length;
                    }
                    catch
                    {
                        // skip locked
                    }
                }

                foreach (var child in dir.EnumerateDirectories())
                {
                    try
                    {
                        if (skipReparse && IsReparsePoint(child)) continue;
                        stack.Push(child.FullName);
                    }
                    catch
                    {
                        // skip
                    }
                }
            }
            catch
            {
                // skip inaccessible
            }
        }

        return total;
    }
}

public sealed class DirectoryCleaner
{
    public CleanupResult ClearContents(
        string path,
        int olderThanDays = 0,
        IEnumerable<string>? extensions = null,
        IEnumerable<string>? excludeNames = null,
        IEnumerable<string>? excludePaths = null,
        bool whatIf = false,
        CancellationToken token = default,
        Action<string>? log = null)
    {
        var deletedFiles = 0;
        var deletedDirs = 0;
        var failed = 0;
        var skipped = 0;
        var lines = new List<string>();

        void L(string msg)
        {
            lines.Add(msg);
            log?.Invoke(msg);
        }

        if (!Directory.Exists(path))
        {
            L($"Папка отсутствует: {path}");
            return new CleanupResult
            {
                ExitCode = 0,
                SkippedItems = 1,
                Log = string.Join(Environment.NewLine, lines)
            };
        }

        var before = PathUtil.GetDirectorySize(path, token: token);
        L($"Размер до: {Format(before)} — {path}");

        var extSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (extensions != null)
        {
            foreach (var e in extensions)
            {
                if (string.IsNullOrWhiteSpace(e)) continue;
                extSet.Add(e.StartsWith('.') ? e : "." + e);
            }
        }

        var excludeNameSet = new HashSet<string>(excludeNames ?? [], StringComparer.OrdinalIgnoreCase);
        var excludePathSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in excludePaths ?? [])
        {
            if (!string.IsNullOrWhiteSpace(p))
            {
                try { excludePathSet.Add(Path.GetFullPath(p)); } catch { excludePathSet.Add(p); }
            }
        }

        var files = new List<FileInfo>();
        var dirs = new List<DirectoryInfo>();
        var stack = new Stack<string>();
        stack.Push(path);

        while (stack.Count > 0)
        {
            token.ThrowIfCancellationRequested();
            var current = stack.Pop();
            DirectoryInfo dirInfo;
            try { dirInfo = new DirectoryInfo(current); }
            catch { failed++; continue; }

            try
            {
                foreach (var file in dirInfo.EnumerateFiles())
                {
                    token.ThrowIfCancellationRequested();
                    try
                    {
                        if (PathUtil.IsReparsePoint(file)) { skipped++; continue; }
                        if (excludeNameSet.Contains(file.Name)) { skipped++; continue; }
                        if (excludePathSet.Contains(file.FullName)) { skipped++; continue; }
                        if (extSet.Count > 0 && !extSet.Contains(file.Extension)) { skipped++; continue; }
                        if (olderThanDays > 0 && file.LastWriteTime >= DateTime.Now.AddDays(-olderThanDays))
                        {
                            skipped++;
                            continue;
                        }
                        files.Add(file);
                    }
                    catch { failed++; }
                }

                foreach (var child in dirInfo.EnumerateDirectories())
                {
                    try
                    {
                        if (PathUtil.IsReparsePoint(child)) { skipped++; continue; }
                        if (excludeNameSet.Contains(child.Name)) { skipped++; continue; }
                        if (excludePathSet.Contains(child.FullName)) { skipped++; continue; }
                        dirs.Add(child);
                        stack.Push(child.FullName);
                    }
                    catch { failed++; }
                }
            }
            catch { failed++; }
        }

        foreach (var file in files.OrderByDescending(f => f.FullName.Length))
        {
            token.ThrowIfCancellationRequested();
            if (whatIf)
            {
                skipped++;
                continue;
            }

            try
            {
                file.Delete();
                if (!File.Exists(file.FullName)) deletedFiles++;
                else { failed++; L($"Не удалён: {file.FullName}"); }
            }
            catch (Exception ex)
            {
                failed++;
                L($"Ошибка файла: {file.FullName} :: {ex.Message}");
            }
        }

        foreach (var dir in dirs.OrderByDescending(d => d.FullName.Length))
        {
            token.ThrowIfCancellationRequested();
            if (string.Equals(dir.FullName, path, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            try
            {
                if (dir.EnumerateFileSystemInfos().Any()) continue;
                if (whatIf) { skipped++; continue; }
                dir.Delete(false);
                if (!Directory.Exists(dir.FullName)) deletedDirs++;
                else failed++;
            }
            catch
            {
                // leave non-empty / locked
            }
        }

        var after = PathUtil.GetDirectorySize(path, token: token);
        var freed = Math.Max(0, before - after);
        L($"Удалено файлов: {deletedFiles}, папок: {deletedDirs}, ошибок: {failed}");
        L($"Освобождено: {Format(freed)}");

        return new CleanupResult
        {
            ExitCode = failed > 0 ? 1 : 0,
            DeletedFiles = deletedFiles,
            DeletedDirectories = deletedDirs,
            FailedItems = failed,
            SkippedItems = skipped,
            SizeBeforeBytes = before,
            SizeAfterBytes = after,
            Log = string.Join(Environment.NewLine, lines)
        };
    }

    public static string Format(long bytes)
    {
        if (bytes >= 1L << 40) return $"{bytes / (1024d * 1024 * 1024 * 1024):0.##} ТБ";
        if (bytes >= 1L << 30) return $"{bytes / (1024d * 1024 * 1024):0.##} ГБ";
        if (bytes >= 1L << 20) return $"{bytes / (1024d * 1024):0.##} МБ";
        if (bytes >= 1L << 10) return $"{bytes / 1024d:0.##} КБ";
        return $"{bytes} байт";
    }
}
