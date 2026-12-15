using System.IO.Pipes;
using System.Text;
using EasyScreen.Native;
using Microsoft.Win32;

namespace EasyScreen;

/// <summary>Global hotkeys via RegisterHotKey on a message-only window.</summary>
internal sealed class HotkeyManager : NativeWindow, IDisposable
{
    private readonly Dictionary<int, HotkeyAction> _registered = new();
    private readonly List<HotkeyAction> _failed = [];
    private int _suspendCount;
    private AppSettings? _settings;

    public HotkeyManager()
    {
        CreateHandle(new CreateParams { Parent = NativeMethods.HWND_MESSAGE, Caption = "EasyScreen Hotkeys" });
        Current = this;
    }

    public static HotkeyManager? Current { get; private set; }

    public event Action<HotkeyAction>? Pressed;

    /// <summary>Raised after shortcuts were (re)registered; <see cref="Failed"/> lists the ones Windows refused.</summary>
    public event Action? RegistrationChanged;

    public IReadOnlyList<HotkeyAction> Failed => _failed;

    public void Apply(AppSettings settings)
    {
        _settings = settings;
        UnregisterAll();
        _failed.Clear();
        if (_suspendCount == 0)
        {
            int id = 1;
            foreach (var (action, combo) in settings.HotkeyBindings)
            {
                if (!combo.IsValidGlobalHotkey) continue;
                if (NativeMethods.RegisterHotKey(Handle, id, (int)combo.Modifiers | NativeMethods.MOD_NOREPEAT, combo.KeyCode))
                    _registered[id] = action;
                else
                    _failed.Add(action);
                id++;
            }
        }
        RegistrationChanged?.Invoke();
    }

    /// <summary>Stops listening (e.g. while a shortcut is being recorded, so pressing it doesn't capture).</summary>
    public void Suspend()
    {
        _suspendCount++;
        if (_suspendCount == 1) UnregisterAll();
    }

    public void Resume()
    {
        if (_suspendCount == 0) return;
        _suspendCount--;
        if (_suspendCount == 0 && _settings is not null) Apply(_settings);
    }

    private void UnregisterAll()
    {
        foreach (var id in _registered.Keys) NativeMethods.UnregisterHotKey(Handle, id);
        _registered.Clear();
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == NativeMethods.WM_HOTKEY && _registered.TryGetValue(m.WParam.ToInt32(), out var action))
        {
            Pressed?.Invoke(action);
            return;
        }
        base.WndProc(ref m);
    }

    public void Dispose()
    {
        UnregisterAll();
        DestroyHandle();
        if (Current == this) Current = null;
    }
}

/// <summary>"Start EasyScreen when I sign in": the HKCU Run key.</summary>
internal static class StartupRegistration
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "EasyScreen";

    private static string Command => $"\"{Environment.ProcessPath}\" --background";

    public static bool IsEnabled
    {
        get
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKey);
                return key?.GetValue(ValueName) is string;
            }
            catch (Exception) { return false; }
        }
    }

    public static bool SetEnabled(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey, writable: true);
            if (enabled) key.SetValue(ValueName, Command);
            else key.DeleteValue(ValueName, throwOnMissingValue: false);
            return true;
        }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            return false;
        }
    }

    /// <summary>Keeps the Run entry pointing at this exe (it moves when an update installs elsewhere).</summary>
    public static void RefreshPath()
    {
        if (!IsEnabled) return;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            if (key?.GetValue(ValueName) is string current && !string.Equals(current, Command, StringComparison.OrdinalIgnoreCase))
                key.SetValue(ValueName, Command);
        }
        catch (Exception) { }
    }

    /// <summary>The installer already asked about starting at sign-in (its task sets or leaves the Run value).</summary>
    public static bool InstallerConfigured
    {
        get
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(@"Software\EasyScreen");
                return key?.GetValue("InstallerConfiguredStartup") is not null;
            }
            catch (Exception) { return false; }
        }
    }
}

/// <summary>One EasyScreen per user session: later launches pass their request to the first one.</summary>
internal sealed class SingleInstance : IDisposable
{
    private readonly Mutex _mutex;
    private readonly CancellationTokenSource _stop = new();
    private static string Id => $"EasyScreen-{Environment.UserName}-{System.Diagnostics.Process.GetCurrentProcess().SessionId}";

    private SingleInstance(Mutex mutex) => _mutex = mutex;

    /// <summary>The instance if this is the first launch; null if another is already running.</summary>
    public static SingleInstance? TryAcquire()
    {
        var mutex = new Mutex(true, @"Local\" + Id, out bool created);
        if (created) return new SingleInstance(mutex);
        mutex.Dispose();
        return null;
    }

    /// <summary>Sends a request ("show", "open\t&lt;path&gt;") to the running instance.</summary>
    public static bool Signal(string message)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", Id, PipeDirection.Out);
            client.Connect(2000);
            var bytes = Encoding.UTF8.GetBytes(message + "\n");
            client.Write(bytes, 0, bytes.Length);
            client.Flush();
            return true;
        }
        catch (Exception e) when (e is TimeoutException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Listens for requests from later launches; <paramref name="handler"/> runs on the UI thread.</summary>
    public void Listen(Action<string> handler)
    {
        var ui = SynchronizationContext.Current;
        var token = _stop.Token;
        var thread = new Thread(() =>
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    using var server = new NamedPipeServerStream(Id, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                    server.WaitForConnectionAsync(token).GetAwaiter().GetResult();
                    using var reader = new StreamReader(server, Encoding.UTF8);
                    var line = reader.ReadLine();
                    if (line is not null)
                    {
                        if (ui is null) handler(line);
                        else ui.Post(_ => handler(line), null);
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (IOException)
                {
                    Thread.Sleep(200);
                }
            }
        })
        { IsBackground = true, Name = "EasyScreen single instance" };
        thread.Start();
    }

    public void Dispose()
    {
        _stop.Cancel();
        try { _mutex.ReleaseMutex(); } catch (ApplicationException) { }
        _mutex.Dispose();
    }
}
