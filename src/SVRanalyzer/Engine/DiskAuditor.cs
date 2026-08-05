using System.IO;
using System.Management;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;

namespace SVRanalyzer.Engine;

public sealed class DiskAuditReport
{
    public string ComputerName { get; init; } = Environment.MachineName;
    public DateTime GeneratedAt { get; init; } = DateTime.Now;
    public List<string> Lines { get; } = [];
    public List<AuditedFolderHit> Folders { get; } = [];
    public string TxtPath { get; set; } = string.Empty;
    public string JsonPath { get; set; } = string.Empty;
}

public sealed class AuditedFolderHit
{
    public required string Path { get; init; }
    public long SizeBytes { get; init; }
    public string Category { get; init; } = "Система";
    public string Note { get; init; } = string.Empty;
    public bool CanClear { get; init; } = true;
}

public static class DiskAuditor
{
    public static async Task<DiskAuditReport> RunAsync(
        Action<string>? log = null,
        CancellationToken token = default)
    {
        return await Task.Run(() =>
        {
            var report = new DiskAuditReport();
            void L(string s)
            {
                report.Lines.Add(s);
                log?.Invoke(s);
            }

            void AddFolder(string path, string category, bool canClear, string note = "")
            {
                if (!Directory.Exists(path)) return;
                token.ThrowIfCancellationRequested();
                log?.Invoke($"Считаем: {path}");
                var size = PathUtil.GetDirectorySize(path, token: token);
                report.Folders.Add(new AuditedFolderHit
                {
                    Path = path,
                    SizeBytes = size,
                    Category = category,
                    CanClear = canClear,
                    Note = note
                });
            }

            L("ОТЧЁТ АУДИТА ДИСКА (C#)");
            L($"Дата: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            L($"Компьютер: {Environment.MachineName}");
            L("");

            try
            {
                using var os = new ManagementObjectSearcher("SELECT Caption, Version, BuildNumber, LastBootUpTime FROM Win32_OperatingSystem");
                foreach (ManagementObject o in os.Get())
                {
                    L($"ОС: {o["Caption"]} {o["Version"]} build {o["BuildNumber"]}");
                    if (o["LastBootUpTime"] is string bootRaw)
                    {
                        var boot = ManagementDateTimeConverter.ToDateTime(bootRaw);
                        L($"Последняя загрузка: {boot:yyyy-MM-dd HH:mm:ss}");
                        L($"Аптайм, дней: {Math.Round((DateTime.Now - boot).TotalDays, 1)}");
                    }
                }
            }
            catch (Exception ex)
            {
                L("ОС: " + ex.Message);
            }

            L("");
            L("=== ДИСКИ ===");
            try
            {
                using var disks = new ManagementObjectSearcher("SELECT DeviceID, VolumeName, Size, FreeSpace FROM Win32_LogicalDisk WHERE DriveType=3");
                foreach (ManagementObject d in disks.Get())
                {
                    token.ThrowIfCancellationRequested();
                    var size = Convert.ToInt64(d["Size"] ?? 0);
                    var free = Convert.ToInt64(d["FreeSpace"] ?? 0);
                    var pct = size > 0 ? Math.Round(free * 100.0 / size, 1) : 0;
                    L($"{d["DeviceID"]}  {d["VolumeName"]}  всего {DirectoryCleaner.Format(size)}  свободно {DirectoryCleaner.Format(free)} ({pct}%)");
                }
            }
            catch (Exception ex)
            {
                L("Диски: " + ex.Message);
            }

            L("");
            L("=== ТИПОВЫЕ КАТАЛОГИ ===");
            var root = Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";
            var win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);

            AddFolder(Path.Combine(win, "Temp"), "Temp", true, "содержимое Temp");
            AddFolder(Path.Combine(win, "SoftwareDistribution", "Download"), "Windows Update", true, "кэш Download");
            AddFolder(Path.Combine(win, "Logs"), "Журналы", true, "журналы Windows");
            AddFolder(Path.Combine(root, "inetpub", "logs", "LogFiles"), "IIS", true, "логи IIS");
            AddFolder(Path.Combine(win, "System32", "LogFiles", "HTTPERR"), "IIS", true, "HTTPERR");
            AddFolder(Path.Combine(win, "System32", "spool", "PRINTERS"), "Печать", true, "очередь печати");
            AddFolder(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                "Microsoft", "Windows", "WER"), "WER", true, "отчёты об ошибках");
            AddFolder(Path.Combine(win, "ServiceProfiles", "NetworkService", "AppData", "Local",
                "Microsoft", "Windows", "DeliveryOptimization", "Cache"), "DO", true, "Delivery Optimization");
            AddFolder(Path.Combine(win, "WinSxS"), "WinSxS", false,
                "только через DISM, не чистить напрямую (галочка недоступна — прямая очистка ломает систему)");
            AddFolder(Path.Combine(win, "Installer"), "Installer", false,
                "не удалять напрямую (галочка недоступна — «Выбрать все» эти папки не отмечает)");

            foreach (var item in report.Folders.OrderByDescending(x => x.SizeBytes))
            {
                var mark = item.CanClear ? "" : " [не очищать так]";
                L($"{item.Path,-70} {DirectoryCleaner.Format(item.SizeBytes),12}{mark}");
            }

            L("");
            L("=== ПРОФИЛИ / TEMP ПОЛЬЗОВАТЕЛЕЙ ===");
            var usersRoot = Path.Combine(root, "Users");
            if (Directory.Exists(usersRoot))
            {
                var profiles = new List<(string Name, long Size, DateTime Modified)>();
                foreach (var dir in Directory.EnumerateDirectories(usersRoot))
                {
                    token.ThrowIfCancellationRequested();
                    var name = Path.GetFileName(dir);
                    if (name is "Default" or "Default User" or "Public" or "All Users" or "defaultuser0" or "WDAGUtilityAccount")
                        continue;

                    log?.Invoke($"Профиль: {name}");
                    var size = PathUtil.GetDirectorySize(dir, token: token);
                    profiles.Add((name, size, Directory.GetLastWriteTime(dir)));

                    var userTemp = Path.Combine(dir, "AppData", "Local", "Temp");
                    AddFolder(userTemp, "Temp пользователя", true, $"Temp: {name}");
                }

                foreach (var p in profiles.OrderByDescending(x => x.Size))
                {
                    L($"{p.Name,-30} {DirectoryCleaner.Format(p.Size),12}   изменён: {p.Modified:yyyy-MM-dd}");
                }
            }

            L("");
            L("=== ОЖИДАЮЩАЯ ПЕРЕЗАГРУЗКА ===");
            var pending = GetPendingReboot();
            L($"CBS: {pending.Cbs}");
            L($"Windows Update: {pending.Wu}");
            L($"PendingFileRenameOperations: {pending.Rename}");
            L($"ComputerRename: {pending.ComputerRename}");
            L(pending.Any ? "ИТОГ: сервер ожидает перезагрузку." : "ИТОГ: признаков перезагрузки нет.");

            L("");
            L("=== АКТИВНЫЕ СЕССИИ / ПРОЦЕССЫ БРАУЗЕРОВ ===");
            foreach (var line in SessionInspector.GetSummaryLines())
            {
                L(line);
            }

            var reports = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                "ServerCleanup", "Reports");
            Directory.CreateDirectory(reports);
            var stamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss");
            report.TxtPath = Path.Combine(reports, $"Server_Disk_Audit_{stamp}.txt");
            report.JsonPath = Path.Combine(reports, $"Server_Disk_Audit_{stamp}.json");

            File.WriteAllText(report.TxtPath, string.Join(Environment.NewLine, report.Lines), Encoding.UTF8);
            File.WriteAllText(report.JsonPath, JsonSerializer.Serialize(new
            {
                report.ComputerName,
                report.GeneratedAt,
                Folders = report.Folders,
                Lines = report.Lines,
                report.TxtPath
            }, new JsonSerializerOptions { WriteIndented = true }), Encoding.UTF8);

            L("");
            L($"Папок для меню очистки: {report.Folders.Count(f => f.CanClear)}");
            L($"TXT: {report.TxtPath}");
            L($"JSON: {report.JsonPath}");
            return report;
        }, token).ConfigureAwait(false);
    }

    private static (bool Cbs, bool Wu, bool Rename, bool ComputerRename, bool Any) GetPendingReboot()
    {
        bool cbs = false, wu = false, rename = false, computer = false;
        try
        {
            cbs = Registry.LocalMachine.OpenSubKey(
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending") != null;
            wu = Registry.LocalMachine.OpenSubKey(
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired") != null;
            using var sm = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager");
            rename = sm?.GetValue("PendingFileRenameOperations") != null;

            using var active = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\ComputerName\ActiveComputerName");
            using var pending = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\ComputerName\ComputerName");
            var a = active?.GetValue("ComputerName")?.ToString();
            var p = pending?.GetValue("ComputerName")?.ToString();
            computer = a != null && p != null && !string.Equals(a, p, StringComparison.OrdinalIgnoreCase);
        }
        catch { }

        return (cbs, wu, rename, computer, cbs || wu || rename || computer);
    }
}
