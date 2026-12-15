using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using Microsoft.Win32;

namespace GlassDock;

// Installation et désinstallation de GlassDock, sans outil externe : le programme s'installe lui-même.
//  - « GlassDock-Setup.exe » (le même programme, renommé) ou « GlassDock.exe --install » : copie le programme dans
//    %LOCALAPPDATA%\Programs\GlassDock, crée le raccourci du menu Démarrer, l'inscrit dans les applications
//    installées de Windows (Paramètres et Panneau de configuration), active le démarrage automatique et le lance.
//  - « GlassDock.exe --uninstall » (c'est ce que Windows lance depuis « Désinstaller ») : retire tout cela.
//    Les réglages de l'utilisateur (%LOCALAPPDATA%\GlassDock) sont conservés.
//  - « --quiet » : sans question ni message.
// Rien ne demande les droits administrateur, sauf le retrait de l'assistant des applications administrateur s'il existe.
internal static class Installer {
 const string UninstallKey=@"Software\Microsoft\Windows\CurrentVersion\Uninstall\GlassDock";
 static string InstallFolder=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs","GlassDock");
 static string InstalledProgram=>Path.Combine(InstallFolder,"GlassDock.exe");
 static string StartMenuShortcut=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs),"GlassDock.lnk");
 static string Current=>Environment.ProcessPath!;

 internal static bool Handles(string[] args)=>args.Contains("--install")||args.Contains("--uninstall")
  ||Path.GetFileName(Current).StartsWith("GlassDock-Setup",StringComparison.OrdinalIgnoreCase);

 internal static int Run(string[] args) {
  var quiet=args.Contains("--quiet");
  try {
   if(args.Contains("--uninstall")) {
    if(!quiet&&MessageBox.Show("Désinstaller GlassDock de cet ordinateur ?\n\nVos réglages sont conservés.","GlassDock",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return 1;
    Uninstall();
    if(!quiet)MessageBox.Show("GlassDock a été désinstallé.","GlassDock",MessageBoxButton.OK,MessageBoxImage.Information);
    return 0;
   }
   if(!quiet&&MessageBox.Show("Installer GlassDock sur cet ordinateur ?\n\nIl démarrera avec Windows et apparaîtra dans les applications installées.","GlassDock",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return 1;
   Install();
   return 0;
  }catch(Exception error) when(error is IOException or UnauthorizedAccessException or InvalidOperationException) {
   if(!quiet)MessageBox.Show("L'opération n'a pas pu se terminer :\n"+error.Message,"GlassDock",MessageBoxButton.OK,MessageBoxImage.Error);
   return 2;
  }
 }

 static void Install() {
  StopRunningDocks();
  Directory.CreateDirectory(InstallFolder);
  if(!string.Equals(Path.GetFullPath(Current),InstalledProgram,StringComparison.OrdinalIgnoreCase)) {
   for(var attempt=0;;attempt++) {
    try {File.Copy(Current,InstalledProgram,true);break;}
    catch(IOException) when(attempt<20) {Thread.Sleep(300);}
   }
  }
  CreateShortcut(StartMenuShortcut,InstalledProgram);
  using(var key=Registry.CurrentUser.CreateSubKey(UninstallKey)) {
   var version=Assembly.GetExecutingAssembly().GetName().Version;
   key.SetValue("DisplayName","GlassDock");
   key.SetValue("DisplayVersion",version is null?"1.0":$"{version.Major}.{version.Minor}.{version.Build}");
   key.SetValue("Publisher","Mattrax");
   key.SetValue("DisplayIcon",InstalledProgram);
   key.SetValue("InstallLocation",InstallFolder);
   key.SetValue("UninstallString",$"\"{InstalledProgram}\" --uninstall");
   key.SetValue("QuietUninstallString",$"\"{InstalledProgram}\" --uninstall --quiet");
   key.SetValue("EstimatedSize",(int)(new FileInfo(InstalledProgram).Length/1024),RegistryValueKind.DWord);
   key.SetValue("NoModify",1,RegistryValueKind.DWord);
   key.SetValue("NoRepair",1,RegistryValueKind.DWord);
  }
  // Démarrage automatique : c'est le programme installé qui s'inscrit lui-même (et non ce fichier d'installation).
  using(var register=Process.Start(new ProcessStartInfo(InstalledProgram,"--register-startup") {UseShellExecute=false}))register?.WaitForExit(15000);
  using var started=Process.Start(new ProcessStartInfo(InstalledProgram) {UseShellExecute=true});
 }

 static void Uninstall() {
  StopRunningDocks();
  try {MainWindow.SetAutoStart(false);}catch(Exception error) when(error is IOException or UnauthorizedAccessException) {}
  if(File.Exists(StartMenuShortcut))File.Delete(StartMenuShortcut);
  Registry.CurrentUser.DeleteSubKeyTree(UninstallKey,false);
  // L'assistant des applications administrateur, s'il a été autorisé : Windows demande de confirmer son retrait.
  if(AdminApps.Installed)AdminApps.RequestAsync(false).GetAwaiter().GetResult();
  // Un programme ne peut pas effacer son propre fichier : une commande discrète efface le dossier juste après.
  // Seul le dossier d'installation fixe est effacé, jamais un autre.
  if(Directory.Exists(InstallFolder)) {
   using var cleanup=Process.Start(new ProcessStartInfo("cmd.exe",$"/c ping -n 3 127.0.0.1 >nul & rmdir /s /q \"{InstallFolder}\"") {CreateNoWindow=true,UseShellExecute=false});
  }
 }

 // Ferme proprement les GlassDock en cours (la barre Windows est alors rendue), puis arrête ceux qui resteraient.
 static void StopRunningDocks() {
  var others=Process.GetProcessesByName("GlassDock").Concat(Process.GetProcessesByName("GlassDock-Setup")).Where(process=>process.Id!=Environment.ProcessId).ToList();
  foreach(var process in others) {
   try {if(process.MainWindowHandle!=IntPtr.Zero)process.CloseMainWindow();}catch(InvalidOperationException) {}
  }
  var limit=Environment.TickCount64+10000;
  while(Environment.TickCount64<limit&&others.Any(process=>!process.HasExited))Thread.Sleep(200);
  foreach(var process in others) {
   try {if(!process.HasExited)process.Kill();}catch(Exception error) when(error is InvalidOperationException or System.ComponentModel.Win32Exception) {}
   process.Dispose();
  }
 }

 static void CreateShortcut(string shortcutPath,string target) {
  object? shell=null,shortcut=null;
  try {
   shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!);
   shortcut=shell!.GetType().InvokeMember("CreateShortcut",BindingFlags.InvokeMethod,null,shell,new object[] {shortcutPath});
   var type=shortcut!.GetType();
   type.InvokeMember("TargetPath",BindingFlags.SetProperty,null,shortcut,new object[] {target});
   type.InvokeMember("WorkingDirectory",BindingFlags.SetProperty,null,shortcut,new object[] {Path.GetDirectoryName(target)!});
   type.InvokeMember("Description",BindingFlags.SetProperty,null,shortcut,new object[] {"GlassDock"});
   type.InvokeMember("Save",BindingFlags.InvokeMethod,null,shortcut,null);
  }finally {
   if(shortcut is not null)System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shortcut);
   if(shell is not null)System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell);
  }
 }
}
