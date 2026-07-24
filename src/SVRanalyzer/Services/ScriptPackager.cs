using System.IO;
using System.Reflection;

namespace SVRanalyzer.Services;

public static class ScriptPackager
{
    public static string EnsureScriptsExtracted()
    {
        var targetDir = Path.Combine(AppContext.BaseDirectory, "Scripts");
        Directory.CreateDirectory(targetDir);

        var asm = Assembly.GetExecutingAssembly();
        var resources = asm.GetManifestResourceNames()
            .Where(n => n.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase)
                     || n.EndsWith(".psm1", StringComparison.OrdinalIgnoreCase))
            .ToArray();

        if (resources.Length == 0)
        {
            CopyFromFallback(targetDir);
        }
        else
        {
            foreach (var res in resources)
            {
                // e.g. SVRanalyzer.Scripts.clear_cache_chrome.ps1
                var fileName = ExtractFileName(res);
                if (fileName is null)
                {
                    continue;
                }

                var outPath = Path.Combine(targetDir, fileName);
                using var stream = asm.GetManifestResourceStream(res);
                if (stream is null)
                {
                    continue;
                }

                using var fs = File.Create(outPath);
                stream.CopyTo(fs);
            }
        }

        var common = Path.Combine(targetDir, "ServerCleanup.Common.psm1");
        if (!File.Exists(common))
        {
            CopyFromFallback(targetDir);
        }

        if (!File.Exists(common))
        {
            throw new FileNotFoundException(
                "Не найден ServerCleanup.Common.psm1. Пересоберите приложение вместе со скриптами.",
                common);
        }

        return targetDir;
    }

    private static string? ExtractFileName(string resourceName)
    {
        // Prefer ...Scripts.Name.ext
        var idx = resourceName.IndexOf("Scripts.", StringComparison.OrdinalIgnoreCase);
        if (idx >= 0)
        {
            return resourceName[(idx + "Scripts.".Length)..];
        }

        var parts = resourceName.Split('.');
        if (parts.Length < 2)
        {
            return null;
        }

        return $"{parts[^2]}.{parts[^1]}";
    }

    private static void CopyFromFallback(string targetDir)
    {
        var candidates = new[]
        {
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "Scripts")),
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "ServerCleanup")),
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "ServerCleanup")),
            @"C:\Users\PortallPro\Documents\SVRanalyzer\ServerCleanup"
        };

        foreach (var dir in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!Directory.Exists(dir) || string.Equals(dir, targetDir, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            foreach (var file in Directory.EnumerateFiles(dir)
                         .Where(f => f.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase)
                                  || f.EndsWith(".psm1", StringComparison.OrdinalIgnoreCase)))
            {
                File.Copy(file, Path.Combine(targetDir, Path.GetFileName(file)), overwrite: true);
            }

            if (File.Exists(Path.Combine(targetDir, "ServerCleanup.Common.psm1")))
            {
                return;
            }
        }
    }
}
