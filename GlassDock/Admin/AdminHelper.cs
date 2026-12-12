// GlassDock : assistant pour les fenêtres des applications administrateur.
//
// Windows interdit à un programme normal de réduire, restaurer ou fermer la fenêtre d'un programme lancé en
// administrateur (Gestionnaire des tâches, éditeur du Registre…). La barre reste un programme normal ; ce petit
// assistant, lui, est lancé en administrateur par une tâche planifiée (« GlassDock Admin ») créée une seule fois,
// quand l'utilisateur clique sur « Autoriser » dans les réglages et valide la demande de Windows.
//
// Par sécurité il ne sait faire QUE quatre gestes sur une fenêtre : restore, minimize, maximize, close.
// Il ne lance aucun programme et n'accepte rien d'autre. Il est installé dans « Program Files\GlassDock »,
// où seul un administrateur peut écrire. Il s'arrête tout seul après 30 minutes sans demande.
//
// Compilation (voir build.cmd) : csc /target:winexe /optimize /out:..\Assets\GlassDockAdmin.exe AdminHelper.cs
using System;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;

static class AdminHelper
{
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr window);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr window, int command);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
    [DllImport("kernel32.dll")] static extern bool ProcessIdToSessionId(uint process, out uint session);
    [DllImport("kernel32.dll")] static extern uint GetCurrentProcessId();

    // Arguments : <nom du canal> <identifiant (SID) de l'utilisateur autorisé à parler à l'assistant>
    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length != 2) return 2;
        SecurityIdentifier user;
        try { user = new SecurityIdentifier(args[1]); } catch (Exception) { return 2; }

        bool first;
        using (new Mutex(true, "Local\\GlassDockAdminHelper", out first))
        {
            if (!first) return 0;
            uint session;
            ProcessIdToSessionId(GetCurrentProcessId(), out session);

            // Seul cet utilisateur (et les administrateurs) peut parler à l'assistant ; jamais depuis le réseau.
            var security = new PipeSecurity();
            security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, AccessControlType.Deny));
            security.AddAccessRule(new PipeAccessRule(user, PipeAccessRights.ReadWrite, AccessControlType.Allow));
            security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), PipeAccessRights.FullControl, AccessControlType.Allow));

            while (true)
            {
                using (var pipe = new NamedPipeServerStream(args[0], PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 256, 256, security))
                {
                    var waiting = pipe.BeginWaitForConnection(null, null);
                    if (!waiting.AsyncWaitHandle.WaitOne(TimeSpan.FromMinutes(30))) return 0;
                    try
                    {
                        pipe.EndWaitForConnection(waiting);
                        var buffer = new byte[64];
                        var reading = pipe.BeginRead(buffer, 0, buffer.Length, null, null);
                        if (!reading.AsyncWaitHandle.WaitOne(2000)) continue;
                        var count = pipe.EndRead(reading);
                        var done = Handle(Encoding.ASCII.GetString(buffer, 0, count), session);
                        var reply = Encoding.ASCII.GetBytes(done ? "ok" : "no");
                        pipe.Write(reply, 0, reply.Length);
                        pipe.WaitForPipeDrain();
                    }
                    catch (Exception) { }
                }
            }
        }
    }

    // Une demande : « geste numéro-de-fenêtre ». Tout le reste est refusé.
    static bool Handle(string request, uint session)
    {
        var parts = request.Trim().Split(' ');
        if (parts.Length == 1 && parts[0] == "ping") return true;
        long number;
        if (parts.Length != 2 || !long.TryParse(parts[1], out number)) return false;
        var window = new IntPtr(number);
        if (!IsWindow(window)) return false;
        uint process, windowSession;
        GetWindowThreadProcessId(window, out process);
        if (process == 0 || !ProcessIdToSessionId(process, out windowSession) || windowSession != session) return false;
        switch (parts[0])
        {
            case "restore":
                if (IsIconic(window)) ShowWindowAsync(window, 9);
                SetForegroundWindow(window);
                return true;
            case "minimize": return ShowWindowAsync(window, 6);
            case "maximize": return ShowWindowAsync(window, 3);
            case "close": return PostMessage(window, 0x10, IntPtr.Zero, IntPtr.Zero);
            default: return false;
        }
    }
}
