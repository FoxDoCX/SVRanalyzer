using System.IO;
using System.Net;
using System.Text;

namespace SVRanalyzer.Services;

public sealed class ReportTaskRow
{
    public required string Title { get; init; }
    public required string Engine { get; init; }
    public required string Status { get; init; }
    public long FreedBytes { get; init; }
    public int ExitCode { get; init; }
}

public sealed class CleanupReportData
{
    public string ComputerName { get; init; } = Environment.MachineName;
    public DateTime StartedAt { get; init; } = DateTime.Now;
    public DateTime FinishedAt { get; set; } = DateTime.Now;
    public bool WhatIf { get; init; }
    public bool Cancelled { get; set; }
    public bool HasFailures { get; set; }
    public long TotalFreedBytes { get; set; }
    public List<ReportTaskRow> Tasks { get; } = [];
    public List<string> LogLines { get; } = [];
    public string? IncludeUsers { get; init; }
    public string? ExcludeUsers { get; init; }
    public int ExcludePathCount { get; init; }
}

public static class HtmlReportWriter
{
    public static string ReportsRoot =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "ServerCleanup", "Reports");

    public static string Write(CleanupReportData data)
    {
        Directory.CreateDirectory(ReportsRoot);
        var stamp = data.FinishedAt.ToString("yyyy-MM-dd_HH-mm-ss");
        var path = Path.Combine(ReportsRoot, $"SVRanalyzer_Report_{stamp}.html");

        var mode = data.WhatIf ? "WhatIf (проверка)" : "APPLY (удаление)";
        var outcome = data.Cancelled ? "Остановлено"
            : data.HasFailures ? "С ошибками"
            : "Успешно";

        var sb = new StringBuilder();
        sb.AppendLine("<!DOCTYPE html>");
        sb.AppendLine("<html lang=\"ru\"><head><meta charset=\"utf-8\"/>");
        sb.AppendLine("<title>SVRanalyzer — отчёт</title>");
        sb.AppendLine("<style>");
        sb.AppendLine("body{font-family:Bahnschrift,Segoe UI,sans-serif;margin:0;background:#EEF3F7;color:#142033}");
        sb.AppendLine(".wrap{max-width:960px;margin:32px auto;padding:0 20px}");
        sb.AppendLine("h1{font-size:28px;margin:0 0 4px;letter-spacing:-.02em}");
        sb.AppendLine(".muted{color:#5A6A7A;margin:0 0 24px}");
        sb.AppendLine(".card{background:#F8FBFD;border:1px solid #C5D2DE;border-radius:8px;padding:20px;margin-bottom:16px}");
        sb.AppendLine("table{width:100%;border-collapse:collapse}");
        sb.AppendLine("th,td{text-align:left;padding:10px 8px;border-bottom:1px solid #D5DEE8}");
        sb.AppendLine("th{font-size:12px;text-transform:uppercase;letter-spacing:.04em;color:#5A6A7A}");
        sb.AppendLine(".ok{color:#0A6B5C;font-weight:600}.fail{color:#9E2A2B;font-weight:600}.warn{color:#9A5B12;font-weight:600}");
        sb.AppendLine(".stat{display:inline-block;margin-right:24px;margin-bottom:8px}");
        sb.AppendLine(".stat b{display:block;font-size:22px}");
        sb.AppendLine("pre{background:#1A2430;color:#D7E0EA;padding:14px;border-radius:6px;overflow:auto;font-size:12px;max-height:420px}");
        sb.AppendLine("</style></head><body><div class=\"wrap\">");
        sb.AppendLine("<h1>SVRanalyzer</h1>");
        sb.AppendLine($"<p class=\"muted\">{Esc(data.ComputerName)} · {Esc(data.FinishedAt.ToString("dd.MM.yyyy HH:mm:ss"))}</p>");

        sb.AppendLine("<div class=\"card\">");
        sb.AppendLine($"<div class=\"stat\"><span class=\"muted\">Режим</span><b>{Esc(mode)}</b></div>");
        sb.AppendLine($"<div class=\"stat\"><span class=\"muted\">Итог</span><b class=\"{(data.HasFailures ? "fail" : data.Cancelled ? "warn" : "ok")}\">{Esc(outcome)}</b></div>");
        sb.AppendLine($"<div class=\"stat\"><span class=\"muted\">Освобождено</span><b>{Esc(FormatBytes(data.TotalFreedBytes))}</b></div>");
        sb.AppendLine($"<div class=\"stat\"><span class=\"muted\">Длительность</span><b>{Esc((data.FinishedAt - data.StartedAt).ToString(@"mm\:ss"))}</b></div>");
        if (!string.IsNullOrWhiteSpace(data.IncludeUsers))
            sb.AppendLine($"<p class=\"muted\">Только пользователи: {Esc(data.IncludeUsers)}</p>");
        if (!string.IsNullOrWhiteSpace(data.ExcludeUsers))
            sb.AppendLine($"<p class=\"muted\">Исключены: {Esc(data.ExcludeUsers)}</p>");
        if (data.ExcludePathCount > 0)
            sb.AppendLine($"<p class=\"muted\">Whitelist путей: {data.ExcludePathCount}</p>");
        sb.AppendLine("</div>");

        sb.AppendLine("<div class=\"card\"><h2 style=\"margin-top:0;font-size:18px\">Операции</h2><table>");
        sb.AppendLine("<tr><th>Операция</th><th>Движок</th><th>Статус</th><th>Освобождено</th></tr>");
        foreach (var t in data.Tasks)
        {
            var cls = t.ExitCode == 0 ? "ok" : t.ExitCode is 5 or 6 or 7 ? "warn" : "fail";
            sb.AppendLine($"<tr><td>{Esc(t.Title)}</td><td>{Esc(t.Engine)}</td>" +
                          $"<td class=\"{cls}\">{Esc(t.Status)}</td><td>{Esc(FormatBytes(t.FreedBytes))}</td></tr>");
        }
        sb.AppendLine("</table></div>");

        if (data.LogLines.Count > 0)
        {
            sb.AppendLine("<div class=\"card\"><h2 style=\"margin-top:0;font-size:18px\">Журнал</h2><pre>");
            foreach (var line in data.LogLines.TakeLast(400))
                sb.AppendLine(Esc(line));
            sb.AppendLine("</pre></div>");
        }

        sb.AppendLine("<p class=\"muted\">Файл отчёта: " + Esc(path) + "</p>");
        sb.AppendLine("</div></body></html>");

        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        return path;
    }

    private static string Esc(string? s) => WebUtility.HtmlEncode(s ?? string.Empty);

    private static string FormatBytes(long bytes)
    {
        if (bytes <= 0) return "0 B";
        string[] u = ["B", "KB", "MB", "GB", "TB"];
        double v = bytes;
        var i = 0;
        while (v >= 1024 && i < u.Length - 1) { v /= 1024; i++; }
        return $"{v:0.##} {u[i]}";
    }
}
