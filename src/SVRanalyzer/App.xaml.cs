using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using SVRanalyzer.Services;

namespace SVRanalyzer;

public partial class App : Application
{
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AllocConsole();

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AttachConsole(int dwProcessId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool FreeConsole();

    private const int AttachParentProcess = -1;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var options = CliParser.Parse(e.Args);

        if (options.ShowHelp || options.Quiet)
        {
            var attached = AttachConsole(AttachParentProcess);
            if (!attached)
            {
                AllocConsole();
            }

            // Re-bind stdout/stderr after attaching console (WinExe otherwise swallows output)
            Console.OutputEncoding = Encoding.UTF8;
            Console.InputEncoding = Encoding.UTF8;
            var stdout = new StreamWriter(Console.OpenStandardOutput(), Encoding.UTF8) { AutoFlush = true };
            var stderr = new StreamWriter(Console.OpenStandardError(), Encoding.UTF8) { AutoFlush = true };
            Console.SetOut(stdout);
            Console.SetError(stderr);

            var code = 0;
            try
            {
                code = await CliRunner.RunAsync(options).ConfigureAwait(true);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex);
                code = 2;
            }
            finally
            {
                try { Console.Out.Flush(); Console.Error.Flush(); } catch { }
                try { FreeConsole(); } catch { }
            }

            Environment.Exit(code);
            return;
        }

        var main = new MainWindow();
        MainWindow = main;
        main.Show();
    }
}
