using System.Diagnostics;
using System.IO;
using System.Text;

namespace SVRanalyzer.Services;

public sealed class ScheduleRequest
{
    public string TaskName { get; set; } = "Daily-Safe";
    public string PresetId { get; set; } = "safe";
    public bool WhatIf { get; set; } = true;
    public string Time { get; set; } = "03:00";
    public string Schedule { get; set; } = "DAILY";
    public string? WeeklyDay { get; set; } = "SUN";
}

public static class SchedulerService
{
    public static string FolderPrefix => @"\SVRanalyzer\";

    public static string BuildCommandLine(string exePath, string presetId, bool whatIf)
    {
        var mode = whatIf ? "--whatif" : "--apply";
        // cmd /c ensures args survive schtasks quoting
        return $"cmd /c \"\"{exePath}\" --quiet --preset {presetId} {mode}\"";
    }

    public static (bool Ok, string Message) Create(ScheduleRequest req, string exePath)
    {
        if (!File.Exists(exePath))
        {
            return (false, "EXE не найден: " + exePath);
        }

        if (!TimeSpan.TryParseExact(req.Time, @"hh\:mm", null, out _) &&
            !TimeSpan.TryParse(req.Time, out _))
        {
            return (false, "Некорректное время. Формат ЧЧ:ММ, например 03:00");
        }

        var fullName = "SVRanalyzer\\" + Sanitize(req.TaskName);
        var tr = BuildCommandLine(exePath, req.PresetId, req.WhatIf);

        RunSchtasks($"/Delete /TN \"{fullName}\" /F");

        var args = $"/Create /TN \"{fullName}\" /TR \"{tr.Replace("\"", "\\\"")}\" /SC {req.Schedule} /ST {req.Time} /RL HIGHEST /F";
        // Prefer current user with highest privileges if SYSTEM fails on some hosts — try without /RU first
        // Actually for cleanup we need admin: /RL HIGHEST is enough when created by admin.

        if (req.Schedule.Equals("WEEKLY", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(req.WeeklyDay))
        {
            args += $" /D {req.WeeklyDay}";
        }

        var (ok, output, exit) = RunSchtasks(args);
        if (!ok || exit != 0)
        {
            // Fallback: simpler TR without nested escaping via temporary .cmd
            var cmdPath = WriteLauncherCmd(exePath, req.PresetId, req.WhatIf);
            var args2 = $"/Create /TN \"{fullName}\" /TR \"{cmdPath}\" /SC {req.Schedule} /ST {req.Time} /RL HIGHEST /F";
            if (req.Schedule.Equals("WEEKLY", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(req.WeeklyDay))
            {
                args2 += $" /D {req.WeeklyDay}";
            }

            (ok, output, exit) = RunSchtasks(args2);
            if (!ok || exit != 0)
            {
                return (false, "Не удалось создать задачу.\n" + output);
            }

            return (true,
                $"Создано: {fullName}\nЛанчер: {cmdPath}\nРасписание: {req.Schedule} в {req.Time}\nРежим: {(req.WhatIf ? "WhatIf" : "APPLY")}");
        }

        return (true,
            $"Создано: {fullName}\nКоманда: {tr}\nРасписание: {req.Schedule} в {req.Time}\nРежим: {(req.WhatIf ? "WhatIf" : "APPLY")}");
    }

    public static (bool Ok, string Message) Delete(string taskName)
    {
        var fullName = "SVRanalyzer\\" + Sanitize(taskName);
        var (ok, output, exit) = RunSchtasks($"/Delete /TN \"{fullName}\" /F");
        if (!ok || exit != 0) return (false, "Не удалось удалить.\n" + output);
        return (true, "Удалено: " + fullName);
    }

    public static string List()
    {
        var (ok, output, _) = RunSchtasks("/Query /FO LIST /V");
        if (!ok) return output;

        var blocks = output.Replace("\r\n", "\n")
            .Split(new[] { "\n\n" }, StringSplitOptions.RemoveEmptyEntries)
            .Where(b => b.Contains("SVRanalyzer", StringComparison.OrdinalIgnoreCase))
            .ToList();

        return blocks.Count == 0 ? "Задач SVRanalyzer не найдено." : string.Join("\n\n", blocks);
    }

    private static string WriteLauncherCmd(string exePath, string presetId, bool whatIf)
    {
        var dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "SVRanalyzer");
        Directory.CreateDirectory(dir);
        var mode = whatIf ? "--whatif" : "--apply";
        var path = Path.Combine(dir, $"run-{Sanitize(presetId)}-{(whatIf ? "whatif" : "apply")}.cmd");
        var content =
            "@echo off\r\n" +
            $"\"{exePath}\" --quiet --preset {presetId} {mode}\r\n" +
            "exit /b %ERRORLEVEL%\r\n";
        File.WriteAllText(path, content, Encoding.ASCII);
        return path;
    }

    private static string Sanitize(string name)
        => string.Concat((name ?? string.Empty).Where(c => char.IsLetterOrDigit(c) || c is '-' or '_')).Trim();

    private static (bool Ok, string Output, int ExitCode) RunSchtasks(string arguments)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "schtasks.exe",
                Arguments = arguments,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            using var p = Process.Start(psi);
            if (p is null) return (false, "Не удалось запустить schtasks.exe", -1);
            var stdout = p.StandardOutput.ReadToEnd();
            var stderr = p.StandardError.ReadToEnd();
            p.WaitForExit(60000);
            return (true, (stdout + "\n" + stderr).Trim(), p.ExitCode);
        }
        catch (Exception ex)
        {
            return (false, ex.Message, -1);
        }
    }
}
