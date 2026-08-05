using System.Diagnostics;
using System.IO;
using System.Management;
using System.Text;

namespace SVRanalyzer.Services;

public sealed class ScriptRunResult
{
    public required string ScriptName { get; init; }
    public int ExitCode { get; init; }
    public bool Cancelled { get; init; }
    public string Output { get; init; } = string.Empty;
}

public sealed class ScriptRunner
{
    private readonly object _sync = new();
    private Process? _currentProcess;
    private CancellationTokenSource? _cts;

    public bool IsRunning
    {
        get
        {
            lock (_sync)
            {
                return _currentProcess is { HasExited: false };
            }
        }
    }

    public int? CurrentProcessId
    {
        get
        {
            lock (_sync)
            {
                try
                {
                    return _currentProcess is { HasExited: false } ? _currentProcess.Id : null;
                }
                catch
                {
                    return null;
                }
            }
        }
    }

    public event Action<string>? OutputReceived;
    public event Action<string>? StatusChanged;

    public async Task<IReadOnlyList<ScriptRunResult>> RunSequentialAsync(
        string scriptsDirectory,
        IReadOnlyList<(string ScriptFileName, string[] Args)> jobs,
        IProgress<(int Current, int Total, string ScriptFileName)>? progress = null,
        CancellationToken externalToken = default)
    {
        var results = new List<ScriptRunResult>();
        lock (_sync)
        {
            _cts?.Cancel();
            _cts?.Dispose();
            _cts = CancellationTokenSource.CreateLinkedTokenSource(externalToken);
        }

        var token = _cts!.Token;
        var total = jobs.Count;

        for (var i = 0; i < jobs.Count; i++)
        {
            var job = jobs[i];
            token.ThrowIfCancellationRequested();
            var scriptPath = Path.Combine(scriptsDirectory, job.ScriptFileName);
            if (!File.Exists(scriptPath))
            {
                var msg = $"Скрипт не найден: {job.ScriptFileName}";
                OutputReceived?.Invoke(msg);
                results.Add(new ScriptRunResult
                {
                    ScriptName = job.ScriptFileName,
                    ExitCode = 2,
                    Output = msg
                });
                progress?.Report((i + 1, total, job.ScriptFileName));
                continue;
            }

            StatusChanged?.Invoke($"Задача {i + 1} из {total}: {job.ScriptFileName}");
            progress?.Report((i + 1, total, job.ScriptFileName));
            var result = await RunOneAsync(scriptPath, job.Args, token).ConfigureAwait(false);
            results.Add(result);

            if (result.Cancelled)
            {
                break;
            }
        }

        StatusChanged?.Invoke("Готово");
        return results;
    }

    private async Task<ScriptRunResult> RunOneAsync(string scriptPath, string[] args, CancellationToken token)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = Path.GetDirectoryName(scriptPath) ?? AppContext.BaseDirectory
        };

        psi.ArgumentList.Add("-NoProfile");
        psi.ArgumentList.Add("-ExecutionPolicy");
        psi.ArgumentList.Add("Bypass");
        psi.ArgumentList.Add("-File");
        psi.ArgumentList.Add(scriptPath);
        foreach (var a in args)
        {
            psi.ArgumentList.Add(a);
        }

        var output = new StringBuilder();
        var process = new Process { StartInfo = psi, EnableRaisingEvents = true };

        process.OutputDataReceived += (_, e) =>
        {
            if (e.Data is null) return;
            output.AppendLine(e.Data);
            OutputReceived?.Invoke(e.Data);
        };
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is null) return;
            output.AppendLine(e.Data);
            OutputReceived?.Invoke(e.Data);
        };

        lock (_sync)
        {
            _currentProcess = process;
        }

        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        try
        {
            await process.WaitForExitAsync(token).ConfigureAwait(false);
            return new ScriptRunResult
            {
                ScriptName = Path.GetFileName(scriptPath),
                ExitCode = process.ExitCode,
                Cancelled = false,
                Output = output.ToString()
            };
        }
        catch (OperationCanceledException)
        {
            await KillProcessTreeAsync(process).ConfigureAwait(false);
            OutputReceived?.Invoke(">>> Задача аварийно остановлена пользователем.");
            return new ScriptRunResult
            {
                ScriptName = Path.GetFileName(scriptPath),
                ExitCode = 5,
                Cancelled = true,
                Output = output.ToString()
            };
        }
        finally
        {
            lock (_sync)
            {
                if (ReferenceEquals(_currentProcess, process))
                {
                    _currentProcess = null;
                }
            }

            process.Dispose();
        }
    }

    public async Task CancelCurrentAsync()
    {
        CancellationTokenSource? cts;
        Process? process;
        lock (_sync)
        {
            cts = _cts;
            process = _currentProcess;
        }

        cts?.Cancel();
        if (process is not null)
        {
            await KillProcessTreeAsync(process).ConfigureAwait(false);
        }
    }

    public static async Task KillProcessTreeAsync(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                KillTreeById(process.Id);
                try
                {
                    if (!process.HasExited)
                    {
                        process.Kill(entireProcessTree: true);
                    }
                }
                catch
                {
                    // ignored
                }
            }
        }
        catch
        {
            // ignored
        }

        await Task.Delay(200).ConfigureAwait(false);
    }

    public static void KillTreeById(int pid)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(
                $"SELECT ProcessId FROM Win32_Process WHERE ParentProcessId = {pid}");
            foreach (var obj in searcher.Get())
            {
                var childId = Convert.ToInt32(obj["ProcessId"]);
                KillTreeById(childId);
            }
        }
        catch
        {
            // ignored
        }

        try
        {
            using var p = Process.GetProcessById(pid);
            p.Kill(entireProcessTree: true);
        }
        catch
        {
            // ignored
        }
    }
}
