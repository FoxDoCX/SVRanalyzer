using System.Globalization;
using System.Text.RegularExpressions;

namespace SVRanalyzer.Services;

public static class OutputParser
{
    // Examples:
    // Freed: 1.23 GB
    // Освобождено: 120,50 МБ
    // Size before / after lines from Complete-CleanupResult
    private static readonly Regex FreedRegex = new(
        @"(?:Freed|Освобождено|freed)\s*[:=]?\s*([0-9]+(?:[.,][0-9]+)?)\s*(TB|GB|MB|KB|ТБ|ГБ|МБ|КБ|bytes|байт)?",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static long? TryParseFreedBytes(string output)
    {
        if (string.IsNullOrWhiteSpace(output))
        {
            return null;
        }

        long? best = null;
        foreach (Match match in FreedRegex.Matches(output))
        {
            if (!match.Success)
            {
                continue;
            }

            var numberText = match.Groups[1].Value.Replace(',', '.');
            if (!double.TryParse(numberText, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
            {
                continue;
            }

            var unit = match.Groups[2].Success ? match.Groups[2].Value.ToUpperInvariant() : "BYTES";
            var bytes = unit switch
            {
                "TB" or "ТБ" => (long)(value * 1024L * 1024 * 1024 * 1024),
                "GB" or "ГБ" => (long)(value * 1024L * 1024 * 1024),
                "MB" or "МБ" => (long)(value * 1024L * 1024),
                "KB" or "КБ" => (long)(value * 1024L),
                _ => (long)value
            };

            if (best is null || bytes > best)
            {
                best = bytes;
            }
        }

        return best;
    }

    public static string FormatBytes(long bytes)
    {
        if (bytes >= 1L << 40) return $"{bytes / (1024.0 * 1024 * 1024 * 1024):0.##} ТБ";
        if (bytes >= 1L << 30) return $"{bytes / (1024.0 * 1024 * 1024):0.##} ГБ";
        if (bytes >= 1L << 20) return $"{bytes / (1024.0 * 1024):0.##} МБ";
        if (bytes >= 1L << 10) return $"{bytes / 1024.0:0.##} КБ";
        return $"{bytes} байт";
    }

    public static string DescribeExitCode(int exitCode, bool cancelled)
    {
        if (cancelled) return "Остановлено";
        return exitCode switch
        {
            0 => "Успех",
            1 => "Частичные ошибки",
            2 => "Критическая ошибка",
            3 => "Нет прав",
            4 => "ОС не поддерживается",
            5 => "Отменено",
            6 => "Ждёт перезагрузки",
            7 => "Уже запущено",
            _ => $"Код {exitCode}"
        };
    }
}
