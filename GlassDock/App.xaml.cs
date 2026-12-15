using System.Windows;
using System.Diagnostics;
using System.ComponentModel;
using System.Threading;
using System.Windows.Threading;
namespace GlassDock;
public partial class App : Application
{
    private Mutex? instance;
    private EventWaitHandle? cleanExit;
    private EventWaitHandle? settingsRequest;
    private RegisteredWaitHandle? settingsRegistration;
    private bool ownsInstance;
    private volatile bool exiting;

    // Toutes les animations du dock à 24 images par seconde (sinon WPF suit l'écran : 240).
    static App() => System.Windows.Media.Animation.Timeline.DesiredFrameRateProperty.OverrideMetadata(
        typeof(System.Windows.Media.Animation.Timeline), new FrameworkPropertyMetadata((int)GlassDock.ScreenBlur.MoveRate));

    protected override async void OnStartup(StartupEventArgs e)
    {
        // Installation / désinstallation de GlassDock lui-même (GlassDock-Setup.exe, --install, --uninstall).
        if (GlassDock.Installer.Handles(e.Args))
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Shutdown(GlassDock.Installer.Run(e.Args));
            return;
        }

        // Installation ou retrait de l'assistant des applications administrateur (lancé avec les droits administrateur).
        if (e.Args.Length > 0 && e.Args[0] is "--install-admin-helper" or "--remove-admin-helper")
        {
            Shutdown(GlassDock.AdminApps.Setup(e.Args));
            return;
        }

        if (DockRecovery.IsWatcher(e.Args))
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            await DockRecovery.WatchAsync(e.Args);
            Shutdown();
            return;
        }

        if (e.Args.Contains("--register-startup"))
        {
            try { GlassDock.MainWindow.SetAutoStart(true); }
            catch (Exception error)
            {
                Trace.TraceError("GlassDock startup registration: {0}", error.Message);
                Shutdown(1);
                return;
            }
            Shutdown();
            return;
        }

        var atLogon = e.Args.Contains("--startup");
        // Create/open the signal first: a second launch during initial startup can set
        // it before the first instance registers its listener without losing the request.
        settingsRequest = new EventWaitHandle(false, EventResetMode.AutoReset,
            "Local\\GlassDock.ShowSettings");
        instance = new Mutex(true, "Local\\GlassDock.Main", out var created);
        ownsInstance = created;
        if (!created)
        {
            if (!atLogon && !e.Args.Any(arg => arg.StartsWith("--dock-retry=", StringComparison.Ordinal))) settingsRequest.Set();
            Shutdown();
            return;
        }

        using (var process = Process.GetCurrentProcess())
        {
            // "Au-dessus de la normale" garde le dock fluide sans voler le processeur
            // aux autres programmes sur un petit PC (avant : "Haute").
            try { process.PriorityClass = ProcessPriorityClass.AboveNormal; }
            catch (Win32Exception ex) { Trace.TraceWarning("GlassDock priority: {0}", ex.Message); }
        }
        if (!e.Args.Any(arg => arg == "--self-test" || arg.StartsWith("--test-", StringComparison.Ordinal)))
            cleanExit = DockRecovery.Start(e.Args);

        // The Startup folder can launch GlassDock before Explorer creates its taskbar.
        if (atLogon)
        {
            for (var attempt = 0; attempt < 40 && Native.FindWindow("Shell_TrayWnd", null) == IntPtr.Zero; attempt++)
                await Task.Delay(250);
        }

        settingsRegistration = ThreadPool.RegisterWaitForSingleObject(settingsRequest,
            (_, _) =>
            {
                if (exiting || Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished) return;
                // WPF controls remain on their dispatcher. ApplicationIdle also lets
                // the main window load before an early wake request.
                Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
                {
                    if (!exiting && MainWindow is GlassDock.MainWindow dock)
                        dock.ShowSettingsFromShortcut();
                }));
            }, null, Timeout.Infinite, executeOnlyOnce: false);
        // Garde une trace écrite de toute erreur fatale (crashes.log), pour pouvoir la corriger.
        DispatcherUnhandledException += (_, failure) =>
        {
            Stall.Note("crashes.log", failure.Exception.ToString());
            // Panne dans une fonction du dossier « Fonction » : seule cette fonction est relancée, le dock reste ouvert.
            if (GlassDock.Fonctions.Gerer(failure.Exception)) failure.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, failure) => Stall.Note("crashes.log", failure.ExceptionObject?.ToString() ?? "erreur inconnue");
        base.OnStartup(e);
        EventManager.RegisterClassHandler(typeof(FrameworkElement),System.Windows.Controls.ToolTipService.ToolTipOpeningEvent,new System.Windows.Controls.ToolTipEventHandler((sender,tooltipEvent)=>
        {
            var anchor=(FrameworkElement)sender;
            if(anchor.ToolTip is null)return;
            var dock=Window.GetWindow(anchor) as GlassDock.MainWindow;
            if(dock?.SuppressFolderToolTip(anchor)==true){tooltipEvent.Handled=true;return;}
            var tip=anchor.ToolTip as System.Windows.Controls.ToolTip;
            if(tip is null){tip=new System.Windows.Controls.ToolTip{Content=anchor.ToolTip};anchor.ToolTip=tip;}
            if(dock is not null){dock.PositionDockToolTip(anchor,tip);return;}
            (Current.MainWindow as GlassDock.MainWindow)?.StyleDockToolTip(tip);
            tip.PlacementTarget=anchor;
            tip.Placement=System.Windows.Controls.Primitives.PlacementMode.Custom;
            tip.CustomPopupPlacementCallback=(popup,target,offset)=>new[]{new System.Windows.Controls.Primitives.CustomPopupPlacement(new Point((target.Width-popup.Width)/2,-popup.Height-8),System.Windows.Controls.Primitives.PopupPrimaryAxis.Horizontal)};
        }));
        MainWindow = new GlassDock.MainWindow();
        MainWindow.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if(MainWindow is GlassDock.MainWindow dock)dock.SaveStateOnExit();
        exiting = true;
        settingsRegistration?.Unregister(null);
        settingsRegistration = null;
        settingsRequest?.Dispose();
        settingsRequest = null;
        if (ownsInstance)
        {
            try { instance?.ReleaseMutex(); }
            catch (ApplicationException) { /* Startup may have ended before ownership settled. */ }
        }
        instance?.Dispose();
        instance = null;
        if (e.ApplicationExitCode == 0) cleanExit?.Set();
        cleanExit?.Dispose();
        DockRecovery.StopHeartbeat();
        Stall.Stop();
        base.OnExit(e);
    }
    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        if(MainWindow is GlassDock.MainWindow dock)dock.SaveStateOnExit();
        base.OnSessionEnding(e);
        if (!e.Cancel) cleanExit?.Set();
    }
}
