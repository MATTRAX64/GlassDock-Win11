using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;

namespace GlassDock;

public partial class MainWindow
{
    private readonly HashSet<string> pendingShellLaunches = new(StringComparer.OrdinalIgnoreCase);
    private readonly int dockSessionId = CurrentSessionId();
    private readonly HashSet<uint> consentProcesses = [];

    private static int CurrentSessionId()
    {
        using var current = Process.GetCurrentProcess();
        return current.SessionId;
    }

    private async Task LaunchThroughShellAsync(string path)
    {
        if (!pendingShellLaunches.Add(path)) return;
        try
        {
            // ShellExecute can wait for the user to answer an elevation prompt.
            await Task.Run(() =>
            {
                using var launched = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            });
        }
        catch (Win32Exception error) when (error.NativeErrorCode == 1223) { } // User canceled.
        catch (Exception error)
        {
            if (!Dispatcher.HasShutdownStarted)
                MessageBox.Show(this, error.Message, "Impossible d’ouvrir l’application");
        }
        finally { pendingShellLaunches.Remove(path); }
    }

    private void RefreshConsentProcesses()
    {
        consentProcesses.Clear();
        foreach (var process in Process.GetProcessesByName("consent"))
        {
            using (process)
            {
                // SessionId comes from the process snapshot. Opening the protected
                // consent process for query access can fail from an unelevated dock.
                if (process.SessionId == dockSessionId)
                    consentProcesses.Add((uint)process.Id);
            }
        }
    }

    private async Task<bool> ActivateConsentWindowAsync(IntPtr window)
    {
        Native.GetWindowThreadProcessId(window, out var process);
        if (!consentProcesses.Contains(process)) return false;
        if (nativeTrayAccessInProgress || calendarBusy || systemFlyoutAccessInProgress) return true;

        var title = new System.Text.StringBuilder(512);
        Native.GetWindowText(window, title, title.Capacity);
        if (title.Length == 0) return false;

        CloseWindowPreview();
        NativeTray.ReleaseCalendarAccess();
        NativeTray.ReleaseQuickSettingsAccess();
        BeginTrayOperation(out var resumeTimer, reveal: false);
        try
        {
            return await NativeTray.ActivateTaskbarWindowAsync(window, title.ToString(), replacing);
        }
        finally
        {
            EndTrayOperation(resumeTimer);
            EnsureDockTopmost();
            if (replacing)
            {
                // Explorer asynchronously recalculates its reserved area when auto-hide returns.
                await Task.Delay(180);
                if (replacing)
                {
                    var area = ScreenBounds();
                    Native.SystemParametersInfo(47, 0, ref area, 2);
                }
            }
        }
    }
}

internal static partial class Native
{
    internal static uint GetTaskbarState()
    {
        var appbar = new APPBARDATA { size = (uint)Marshal.SizeOf<APPBARDATA>() };
        return (uint)SHAppBarMessage(4, ref appbar).ToUInt64();
    }

    internal static void SetTaskbarState(uint state)
    {
        var appbar = new APPBARDATA
        {
            size = (uint)Marshal.SizeOf<APPBARDATA>(),
            parameter = (IntPtr)state
        };
        SHAppBarMessage(10, ref appbar);
    }
}
