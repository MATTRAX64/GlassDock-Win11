using System.ComponentModel;
using System.Diagnostics;
using System.Threading;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows.Interop;
using System.Windows.Threading;

namespace GlassDock;

internal static class DockRecovery
{
    private const string Watch = "--watch-dock";
    private const string Retry = "--dock-retry";

    private static string? recoveryPath;
    private static EventWaitHandle? heartbeat;
    internal static void Pulse() => heartbeat?.Set();
    internal static void StopHeartbeat()
    {
        heartbeat?.Dispose();
        heartbeat = null;
    }
    private static readonly JsonSerializerOptions SnapshotOptions = new() { IncludeFields = true };
    private sealed record ShellSnapshot(uint AppBarState, Native.RECT WorkArea, Dictionary<long, Native.RECT> Taskbars);

    internal static void CaptureShell(uint state, Native.RECT area, Dictionary<IntPtr, Native.RECT> taskbars)
    {
        if (recoveryPath is null) return;
        var snapshot = new ShellSnapshot(state, area, taskbars.ToDictionary(pair => pair.Key.ToInt64(), pair => pair.Value));
        try
        {
            var pending = recoveryPath + ".tmp";
            File.WriteAllText(pending, JsonSerializer.Serialize(snapshot, SnapshotOptions));
            File.Move(pending, recoveryPath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning("GlassDock shell snapshot: {0}", ex.Message);
        }
    }

    internal static void ClearShellSnapshot()
    {
        if (recoveryPath is not null) DeleteSnapshot(recoveryPath);
    }

    private static void DeleteSnapshot(string path)
    {
        try { File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { Trace.TraceWarning("GlassDock shell snapshot: {0}", ex.Message); }
    }

    private static void RestoreShell(string path)
    {
        try
        {
            if (!File.Exists(path)) return;
            var snapshot = JsonSerializer.Deserialize<ShellSnapshot>(File.ReadAllText(path), SnapshotOptions);
            if (snapshot is null) return;
            var appBar = new Native.APPBARDATA
            {
                size = (uint)Marshal.SizeOf<Native.APPBARDATA>(),
                parameter = (IntPtr)snapshot.AppBarState
            };
            Native.SHAppBarMessage(10, ref appBar);
            foreach (var (value, rect) in snapshot.Taskbars)
            {
                var handle = new IntPtr(value);
                var name = new StringBuilder(64);
                Native.GetClassName(handle, name, name.Capacity);
                if (name.ToString() is not ("Shell_TrayWnd" or "Shell_SecondaryTrayWnd")) continue;
                Native.EnableWindow(handle, true);
                Native.SetWindowPos(handle, IntPtr.Zero, rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top, 0x14);
                Native.ShowWindow(handle, 5);
            }
            var area = snapshot.WorkArea;
            Native.SystemParametersInfo(47, 0, ref area, 2);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Trace.TraceWarning("GlassDock shell recovery: {0}", ex.Message);
        }
    }

    internal static bool IsWatcher(string[] args) => args.Length > 0 && args[0] == Watch;

    internal static EventWaitHandle? Start(string[] args)
    {
        using var current = Process.GetCurrentProcess();
        EventWaitHandle? cleanExit = null;
        try
        {
            var token = Guid.NewGuid();
            var name = ExitEventName(token);
            cleanExit = new EventWaitHandle(false, EventResetMode.ManualReset, name);
            heartbeat = new EventWaitHandle(false, EventResetMode.AutoReset, name + ".Pulse");
            var start = NewProcess();
            start.ArgumentList.Add(Watch);
            start.ArgumentList.Add(current.Id.ToString());
            start.ArgumentList.Add(current.StartTime.ToUniversalTime().Ticks.ToString());
            start.ArgumentList.Add(token.ToString("N"));
            foreach (var arg in args) start.ArgumentList.Add(arg);
            using var watcher = Process.Start(start);
            recoveryPath = SnapshotPath(token);
            return cleanExit;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or UnauthorizedAccessException)
        {
            cleanExit?.Dispose();
            StopHeartbeat();
            Trace.TraceWarning("GlassDock recovery: {0}", ex.Message);
            return null;
        }
    }

    internal static async Task WatchAsync(string[] args)
    {
        if (args.Length < 4 || !int.TryParse(args[1], out var pid) || !long.TryParse(args[2], out var started) || !Guid.TryParseExact(args[3], "N", out var token)) return;
        try
        {
            using var cleanExit = EventWaitHandle.OpenExisting(ExitEventName(token));
            using var dock = Process.GetProcessById(pid);
            var startedAt = dock.StartTime.ToUniversalTime();
            if (startedAt.Ticks != started) return;
            using var pulse = EventWaitHandle.OpenExisting(ExitEventName(token) + ".Pulse");
            var exit = dock.WaitForExitAsync();
            // Le surveillant ne fait qu'attendre : il rend sa mémoire tout de suite.
            _ = Task.Run(async () => { await Task.Delay(4000); MemoryCare.Trim(); });
            var lastCheck = Environment.TickCount64;
            var deadline = lastCheck + 60000; // Allow Explorer and the dock to start after logon.
            while (!exit.IsCompleted)
            {
                await Task.WhenAny(exit, Task.Delay(2000));
                if (exit.IsCompleted) break;
                var now = Environment.TickCount64;
                if (pulse.WaitOne(0) || now - lastCheck > 7000) deadline = now + 30000;
                lastCheck = now;
                if (now < deadline || cleanExit.WaitOne(0)) continue;
                try { dock.Kill(); } // Only the original dock process, already checked by start time.
                catch (InvalidOperationException) when (dock.HasExited) { }
                break;
            }
            await exit;
            var path = SnapshotPath(token);
            var intentional = cleanExit.WaitOne(0);
            if (!intentional) RestoreShell(path);
            DeleteSnapshot(path);
            DeleteSnapshot(path + ".tmp");
            if (intentional) return;

            var attempts = 0;
            var restart = NewProcess();
            foreach (var arg in args.Skip(4))
            {
                if (arg.StartsWith(Retry + "=", StringComparison.Ordinal))
                    int.TryParse(arg.AsSpan(Retry.Length + 1), out attempts);
                else if (arg != "--settings")
                    restart.ArgumentList.Add(arg);
            }
            if (DateTime.UtcNow - startedAt >= TimeSpan.FromMinutes(1)) attempts = 0;
            if (attempts is < 0 or >= 3) return;
            restart.ArgumentList.Add($"{Retry}={attempts + 1}");
            await Task.Delay(TimeSpan.FromSeconds(1 << attempts));
            using var replacement = Process.Start(restart);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or ArgumentException or WaitHandleCannotBeOpenedException or UnauthorizedAccessException)
        {
            Trace.TraceWarning("GlassDock recovery: {0}", ex.Message);
        }
    }

    private static string ExitEventName(Guid token) => $"Local\\GlassDock.Exit.{token:N}";
    private static string SnapshotPath(Guid token) => Path.Combine(Path.GetTempPath(), $"GlassDock-shell-{token:N}.json");

    private static ProcessStartInfo NewProcess() => new(Environment.ProcessPath!) { UseShellExecute = false };
}

// Surveille le fil de l'interface. Quand le dock reste bloqué, on note OÙ il était bloqué
// (stalls.log) et, dès qu'il repart, on relance ses fonctions sans redémarrer le programme.
internal static class Stall
{
    private const int ReportAfter = 4000;
    private static long lastBeat = Environment.TickCount64;
    private static volatile string step = "repos";
    private static volatile int lastMessage;
    private static string? folder;
    private static Thread? watcher;
    private static DispatcherTimer? beat;
    private static volatile bool stopped;

    // Appelé sur le fil de surveillance quand le dock repart après un blocage.
    internal static event Action<long>? Recovered;

    internal readonly struct Scope : IDisposable
    {
        private readonly string previous;
        internal Scope(string previous) => this.previous = previous;
        public void Dispose() => step = previous;
    }

    internal static Scope Step(string name)
    {
        var previous = step;
        step = name;
        return new Scope(previous);
    }

    internal static void Start(string directory)
    {
        if (watcher is not null) return;
        folder = directory;
        ComponentDispatcher.ThreadPreprocessMessage += (ref MSG message, ref bool _) => lastMessage = message.message;
        beat = new DispatcherTimer(DispatcherPriority.Send) { Interval = TimeSpan.FromMilliseconds(500) };
        beat.Tick += (_, _) => Volatile.Write(ref lastBeat, Environment.TickCount64);
        beat.Start();
        Volatile.Write(ref lastBeat, Environment.TickCount64);
        watcher = new Thread(Watch) { IsBackground = true, Name = "GlassDock.Stall", Priority = ThreadPriority.BelowNormal };
        watcher.Start();
    }

    internal static void Stop()
    {
        stopped = true;
        beat?.Stop();
    }

    internal static void Note(string file, string text)
    {
        if (folder is null) return;
        try
        {
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, file);
            var info = new FileInfo(path);
            if (info.Exists && info.Length > 256 * 1024) File.Move(path, path + ".old", overwrite: true);
            File.AppendAllText(path, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + text + Environment.NewLine);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static void Watch()
    {
        var lastLoop = Environment.TickCount64;
        long blockedSince = 0;
        while (!stopped)
        {
            Thread.Sleep(1000);
            var now = Environment.TickCount64;
            // Après une mise en veille (ou un PC saturé), le premier tour ne compte pas.
            if (now - lastLoop > 5000)
            {
                Volatile.Write(ref lastBeat, now);
                lastLoop = now;
                continue;
            }
            lastLoop = now;
            var silence = now - Volatile.Read(ref lastBeat);
            if (blockedSince == 0 && silence >= ReportAfter)
            {
                blockedSince = now - silence;
                Note("stalls.log", $"bloqué depuis {silence / 1000} s · étape = {step} · dernier message = 0x{lastMessage:X4}");
            }
            else if (blockedSince != 0 && silence < 1500)
            {
                var duration = now - blockedSince;
                blockedSince = 0;
                Note("stalls.log", $"reparti après {duration / 1000} s · fonctions relancées");
                try { Recovered?.Invoke(duration); }
                catch (Exception ex) when (ex is InvalidOperationException or TaskCanceledException) { }
            }
        }
    }
}

// Rend à Windows la mémoire que le dock n'utilise pas quand il est au repos.
internal static class MemoryCare
{
    [DllImport("psapi.dll")] private static extern bool EmptyWorkingSet(IntPtr process);

    internal static void Trim()
    {
        try
        {
            System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            using var current = Process.GetCurrentProcess();
            EmptyWorkingSet(current.Handle);
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception) { }
    }
}
