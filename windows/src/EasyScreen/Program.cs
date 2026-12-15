using System.Runtime.InteropServices;

namespace EasyScreen;

internal static class Program
{
    [DllImport("kernel32.dll")]
    private static extern bool AttachConsole(int processId);

    /// <summary>
    /// <c>EasyScreen.exe</c> — start (or show the running copy's library).
    /// <c>EasyScreen.exe --background</c> — start in the notification area only (used at sign-in).
    /// <c>EasyScreen.exe &lt;image&gt;</c> — open an image in the editor.
    /// <c>EasyScreen.exe --self-test &lt;dir&gt;</c> — run the Windows self-test and exit (0 = pass).
    /// </summary>
    [STAThread]
    private static int Main(string[] args)
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        int selfTest = Array.FindIndex(args, a => a.Equals("--self-test", StringComparison.OrdinalIgnoreCase));
        if (selfTest >= 0)
        {
            if (!Console.IsOutputRedirected || !Console.IsErrorRedirected) AttachConsole(-1);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
            string output = selfTest + 1 < args.Length ? args[selfTest + 1] : Path.Combine(Environment.CurrentDirectory, "self-test");
            return SelfTest.SelfTestRunner.Run(output);
        }

        bool background = args.Any(a => a.Equals("--background", StringComparison.OrdinalIgnoreCase));
        string? openPath = args.Where(a => !a.StartsWith("--", StringComparison.Ordinal)).Select(FullPath).FirstOrDefault(File.Exists);

        using var instance = SingleInstance.TryAcquire();
        if (instance is null)
        {
            // Already running: hand the request over (a sign-in launch has nothing to ask).
            if (!background) SingleInstance.Signal(openPath is null ? "show" : "open\t" + openPath);
            return 0;
        }

        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => ReportCrash(e.Exception, fatal: false);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => ReportCrash(e.ExceptionObject as Exception, fatal: true);
        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());

        App.Initialize(SettingsStore.DefaultPath, LibraryStore.DefaultRoot, selfTest: false);
        Application.ApplicationExit += (_, _) =>
        {
            App.Library.Flush();
            App.FlushSettings();
        };
        using (var context = new TrayApplication(instance, background, openPath))
            Application.Run(context);
        return 0;
    }

    private static string FullPath(string path)
    {
        try { return Path.GetFullPath(path); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return ""; }
    }

    private static void ReportCrash(Exception? exception, bool fatal)
    {
        try
        {
            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EasyScreen");
            Directory.CreateDirectory(folder);
            File.AppendAllText(Path.Combine(folder, "error.log"), $"[{DateTime.Now:O}] EasyScreen {App.Version}{(fatal ? " (fatal)" : "")}\n{exception}\n\n");
        }
        catch (Exception) { }
        if (!fatal)
        {
            MessageBox.Show($"Something went wrong in EasyScreen:\n\n{exception?.Message}\n\nDetails were written to %LOCALAPPDATA%\\EasyScreen\\error.log.",
                            "EasyScreen", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
