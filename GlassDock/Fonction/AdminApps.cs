using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;

namespace GlassDock;

// Applications administrateur (Gestionnaire des tâches, éditeur du Registre…).
// Windows interdit à la barre, programme normal, de réduire, restaurer ou fermer leurs fenêtres. Quand l'utilisateur
// a cliqué « Autoriser » dans les réglages (une seule demande de Windows), un petit assistant protégé fait ces gestes
// à la place de la barre : voir Admin\AdminHelper.cs. La barre elle-même ne devient jamais administrateur.
internal static class AdminApps {
 internal const string TaskName="GlassDock Admin";
 // Vrai quand l'utilisateur a autorisé l'assistant et qu'il est bien installé.
 internal static bool Enabled;
 internal static string UserSid=>WindowsIdentity.GetCurrent().User!.Value;
 static string PipeName(string sid)=>"GlassDockAdmin-"+sid;
 internal static string HelperFolder=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"GlassDock");
 internal static string HelperPath=>Path.Combine(HelperFolder,"GlassDockAdmin.exe");
 internal static bool Installed=>File.Exists(HelperPath);

 [DllImport("kernel32.dll",SetLastError=true)]static extern IntPtr OpenProcess(uint access,bool inherit,uint process);
 [DllImport("advapi32.dll",SetLastError=true)]static extern bool OpenProcessToken(IntPtr process,uint access,out IntPtr token);
 [DllImport("advapi32.dll",SetLastError=true)]static extern bool GetTokenInformation(IntPtr token,int kind,ref int value,int size,out int needed);
 [DllImport("kernel32.dll")]static extern bool CloseHandle(IntPtr handle);
 [DllImport("user32.dll")]static extern bool AllowSetForegroundWindow(int process);

 // Vrai si la fenêtre appartient à un programme lancé en administrateur : la barre ne peut pas la toucher elle-même.
 internal static bool IsAdminWindow(IntPtr window) {
  Native.GetWindowThreadProcessId(window,out var pid);
  if(pid==0||pid==Environment.ProcessId)return false;
  const int denied=5,tokenElevation=20;
  var process=OpenProcess(0x1000,false,pid);
  if(process==IntPtr.Zero)return Marshal.GetLastWin32Error()==denied;
  try {
   if(!OpenProcessToken(process,8,out var token))return Marshal.GetLastWin32Error()==denied;
   try {var elevated=0;return GetTokenInformation(token,tokenElevation,ref elevated,4,out _)&&elevated!=0;}
   finally {CloseHandle(token);}
  }finally {CloseHandle(process);}
 }

 // Demande un geste à l'assistant : restore, minimize, maximize ou close. Faux s'il ne répond pas.
 // L'assistant est démarré à la demande (tâche planifiée) et s'arrête seul après 30 minutes sans demande.
 internal static bool Ask(string action,IntPtr window) {
  for(var attempt=0;attempt<2;attempt++) {
   try {
    using var pipe=new NamedPipeClientStream(".",PipeName(UserSid),PipeDirection.InOut);
    pipe.Connect(attempt==0?150:3000);
    var request=Encoding.ASCII.GetBytes(action+" "+window.ToInt64());
    pipe.Write(request,0,request.Length);pipe.Flush();
    var reply=new byte[8];var count=pipe.Read(reply,0,reply.Length);
    return count>=2&&reply[0]=='o'&&reply[1]=='k';
   }catch(Exception error) when(error is TimeoutException or IOException or UnauthorizedAccessException) {
    if(attempt==0)RunQuietly("schtasks.exe",$"/run /tn \"{TaskName}\"");
   }
  }
  return false;
 }

 // Met une fenêtre au premier plan, la restaure si elle était réduite. Vrai si l'assistant s'en est chargé.
 internal static async Task<bool> ActivateAsync(IntPtr window) {
  if(!IsAdminWindow(window)||!await ReadyAsync())return false;
  AllowSetForegroundWindow(-1);
  if(!await Task.Run(()=>Ask("restore",window)))return false;
  Native.SetForegroundWindow(window);
  return true;
 }
 // Ferme une fenêtre : par l'assistant si c'est une appli administrateur, sinon directement comme avant.
 internal static async void Close(IntPtr window) {
  if(IsAdminWindow(window)&&await ReadyAsync())_=Task.Run(()=>Ask("close",window));
  else Native.PostMessage(window,0x10,IntPtr.Zero,IntPtr.Zero);
 }
 // Réduit (6), agrandit (3) ou restaure (9) une fenêtre, de la même façon.
 internal static async void Show(IntPtr window,int command) {
  var action=command switch {6=>"minimize",3=>"maximize",9=>"restore",_=>null};
  if(action is not null&&IsAdminWindow(window)&&await ReadyAsync())_=Task.Run(()=>Ask(action,window));
  else Native.ShowWindowAsync(window,command);
 }
 // La première fois qu'on touche une appli administrateur sans autorisation, la barre la demande elle-même
 // (une seule question de Windows) ; en cas de refus elle ne redemande pas avant le prochain démarrage
 // (le bouton des réglages reste disponible).
 internal static Func<Task<bool>>? Authorize;
 static bool asked;
 static async Task<bool> ReadyAsync() {
  if(Enabled)return true;
  if(asked||Authorize is null)return false;
  asked=true;
  return await Authorize();
 }

 static int RunQuietly(string program,string arguments) {
  try {
   using var process=Process.Start(new ProcessStartInfo(program,arguments) {CreateNoWindow=true,UseShellExecute=false});
   if(process is null||!process.WaitForExit(15000))return -1;
   return process.ExitCode;
  }catch(Exception error) when(error is Win32Exception or InvalidOperationException) {return -1;}
 }

 // Depuis les réglages : lance cette même application avec les droits administrateur pour installer (ou retirer)
 // l'assistant. C'est là que Windows pose sa question, une seule fois. Renvoie vrai si c'est fait.
 internal static async Task<bool> RequestAsync(bool install) {
  try {
   using var process=Process.Start(new ProcessStartInfo(Environment.ProcessPath!,(install?"--install-admin-helper ":"--remove-admin-helper ")+UserSid) {UseShellExecute=true,Verb="runas"});
   if(process is null)return false;
   await process.WaitForExitAsync();
   return process.ExitCode==0;
  }catch(Win32Exception) {return false;} // l'utilisateur a répondu non
 }

 // La tâche planifiée : lancée à la demande, avec les droits les plus élevés, pour cet utilisateur seulement.
 internal static string TaskXml(string sid)=>$"""
  <?xml version="1.0" encoding="UTF-16"?>
  <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
    <RegistrationInfo>
      <Description>GlassDock : permet à la barre de réduire, restaurer et fermer les fenêtres des applications administrateur.</Description>
    </RegistrationInfo>
    <Principals>
      <Principal id="Author">
        <UserId>{sid}</UserId>
        <LogonType>InteractiveToken</LogonType>
        <RunLevel>HighestAvailable</RunLevel>
      </Principal>
    </Principals>
    <Settings>
      <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
      <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
      <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
      <AllowStartOnDemand>true</AllowStartOnDemand>
      <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
      <Enabled>true</Enabled>
    </Settings>
    <Actions Context="Author">
      <Exec>
        <Command>"{HelperPath}"</Command>
        <Arguments>{PipeName(sid)} {sid}</Arguments>
      </Exec>
    </Actions>
  </Task>
  """;

 // Exécuté avec les droits administrateur (arguments --install-admin-helper / --remove-admin-helper + SID).
 // Renvoie 0 si tout s'est bien passé.
 internal static int Setup(string[] args) {
  try {
   if(args.Length!=2)return 2;
   var sid=new SecurityIdentifier(args[1]).Value;
   RunQuietly("schtasks.exe",$"/end /tn \"{TaskName}\"");
   if(args[0]=="--remove-admin-helper") {
    RunQuietly("schtasks.exe",$"/delete /tn \"{TaskName}\" /f");
    for(var attempt=0;attempt<10&&File.Exists(HelperPath);attempt++) {
     try {File.Delete(HelperPath);}catch(Exception error) when(error is IOException or UnauthorizedAccessException) {Thread.Sleep(300);}
    }
    try {Directory.Delete(HelperFolder);}catch(Exception error) when(error is IOException or UnauthorizedAccessException) {}
    return File.Exists(HelperPath)?1:0;
   }
   // L'assistant est rangé dans Program Files : seul un administrateur peut le modifier.
   Directory.CreateDirectory(HelperFolder);
   using(var source=typeof(AdminApps).Assembly.GetManifestResourceStream("GlassDock.AdminHelper")) {
    if(source is null)return 3;
    for(var attempt=0;;attempt++) {
     try {using var target=File.Create(HelperPath);source.Position=0;source.CopyTo(target);break;}
     catch(IOException) when(attempt<10) {Thread.Sleep(300);}
    }
   }
   // La définition est écrite dans le dossier protégé : aucun autre programme ne peut la changer entre-temps.
   var definition=Path.Combine(HelperFolder,"tache.xml");
   File.WriteAllText(definition,TaskXml(sid),Encoding.Unicode);
   try {return RunQuietly("schtasks.exe",$"/create /tn \"{TaskName}\" /xml \"{definition}\" /f")==0?0:4;}
   finally {try {File.Delete(definition);}catch(IOException) {}}
  }catch(Exception error) when(error is IOException or UnauthorizedAccessException or ArgumentException) {return 5;}
 }
}
