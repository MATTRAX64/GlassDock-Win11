using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;

namespace GlassDock;

// Mise à jour automatique depuis la page GitHub du projet.
//  - Le dock regarde la dernière version publiée dès son démarrage, puis toutes les 6 heures.
//  - Si elle est plus récente, il télécharge « GlassDock-Setup.exe » et vérifie le fichier (empreinte SHA-256 donnée
//    par GitHub + numéro de version écrit dans le programme).
//  - Trouvée au démarrage : installée tout de suite, à la place du programme actuel. Trouvée plus tard : quand le PC
//    n'est pas utilisé depuis 3 minutes. Ou à tout moment avec le bouton des réglages.
// Pour publier une version : changer <Version> dans GlassDock.csproj, compiler, puis créer sur GitHub une version
// avec le même numéro (v3.2.0) et y joindre « GlassDock-Setup.exe ». Si les deux numéros ne vont pas ensemble, rien n'est installé.
internal static class Updates {
 const string Feed="https://api.github.com/repos/MATTRAX64/GlassDock-Win11/releases/latest";
 const string DownloadStart="https://github.com/MATTRAX64/GlassDock-Win11/releases/download/";
 const string SetupName="GlassDock-Setup.exe";
 const long LargestSetup=400_000_000;
 const int QuietMinutes=3;
 static string Folder=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"GlassDock","Updates");
 static string Setup=>Path.Combine(Folder,SetupName);
 static string Tried=>Path.Combine(Folder,"essai.txt");
 static string InstalledProgram=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs","GlassDock","GlassDock.exe");

 internal static Version Current {get;}=Short(typeof(Updates).Assembly.GetName().Version);
 // Version téléchargée, vérifiée et prête à installer (sinon null).
 internal static Version? Ready {get;private set;}
 internal static event Action? ReadyChanged;
 static bool started,installing;

 static Version Short(Version? version)=>version is null?new Version(0,0,0):new Version(version.Major,version.Minor,Math.Max(0,version.Build));

 // mayInstall : le dock dit si le moment convient (pas de plein écran, pas de fenêtre du dock ouverte).
 internal static async void Start(Func<bool> mayInstall) {
  // Seul le programme installé se met à jour, jamais une version de développement ou de test.
  if(started||!string.Equals(Environment.ProcessPath,InstalledProgram,StringComparison.OrdinalIgnoreCase))return;
  started=true;
  // Les 5 premières minutes comptent comme le démarrage (internet peut arriver après la session Windows).
  var startup=Environment.TickCount64+5*60_000;var next=Environment.TickCount64+4000;
  while(true) {
   await Task.Delay(Environment.TickCount64<startup?5000:30_000);
   try {
    if(Ready is null&&Environment.TickCount64>=next) {
     next=Environment.TickCount64+6*3600_000L;
     if(await Task.Run(FetchAsync) is { } version){Ready=version;ReadyChanged?.Invoke();}
    }
    if(Ready is not null&&(Environment.TickCount64<startup||IdleTime()>=TimeSpan.FromMinutes(QuietMinutes))&&mayInstall()&&!AlreadyTried(Ready))Install();
   }catch(Exception error) {
    // Pas d'internet, GitHub indisponible, disque plein… : on réessaiera plus tard, le dock n'est jamais dérangé.
    if(Environment.TickCount64<startup)next=Environment.TickCount64+20_000;
    else Stall.Note("updates.log","mise à jour : "+error.Message);
   }
  }
 }

 static async Task<Version?> FetchAsync() {
  using var web=new HttpClient {Timeout=TimeSpan.FromMinutes(10)};
  web.DefaultRequestHeaders.UserAgent.ParseAdd("GlassDock");
  using var page=JsonDocument.Parse(await web.GetStringAsync(Feed));
  var release=page.RootElement;
  if(!Version.TryParse(release.GetProperty("tag_name").GetString()?.TrimStart('v','V'),out var tag))return null;
  var wanted=Short(tag);
  if(wanted<=Current){try{Directory.Delete(Folder,true);}catch(Exception error) when(error is IOException or UnauthorizedAccessException){}return null;}

  foreach(var asset in release.GetProperty("assets").EnumerateArray()) {
   if(!string.Equals(asset.GetProperty("name").GetString(),SetupName,StringComparison.OrdinalIgnoreCase))continue;
   var address=asset.GetProperty("browser_download_url").GetString()??"";
   var digest=asset.TryGetProperty("digest",out var value)?value.GetString()??"":"";
   var size=asset.GetProperty("size").GetInt64();
   if(!address.StartsWith(DownloadStart,StringComparison.OrdinalIgnoreCase)||!digest.StartsWith("sha256:",StringComparison.Ordinal)||size is <=0 or >LargestSetup){Stall.Note("updates.log",$"version {wanted} : fichier non vérifiable, ignoré");return null;}
   var expected=digest["sha256:".Length..];
   Directory.CreateDirectory(Folder);
   if(!File.Exists(Setup)||!await MatchesAsync(Setup,expected)) {
    var partial=Setup+".partiel";
    using(var answer=await web.GetAsync(address,HttpCompletionOption.ResponseHeadersRead)) {
     answer.EnsureSuccessStatusCode();
     await using var source=await answer.Content.ReadAsStreamAsync();
     await using var target=new FileStream(partial,FileMode.Create,FileAccess.Write,FileShare.None);
     var buffer=new byte[1<<16];long total=0;int count;
     while((count=await source.ReadAsync(buffer))>0) {
      if((total+=count)>size)break;
      await target.WriteAsync(buffer.AsMemory(0,count));
     }
    }
    if(!await MatchesAsync(partial,expected)){File.Delete(partial);Stall.Note("updates.log",$"version {wanted} : téléchargement abîmé, abandonné");return null;}
    File.Move(partial,Setup,true);
   }
   // Le programme doit vraiment porter ce numéro, sinon il se réinstallerait en boucle.
   var info=FileVersionInfo.GetVersionInfo(Setup);
   var inside=new Version(info.FileMajorPart,info.FileMinorPart,info.FileBuildPart);
   if(inside!=wanted){Stall.Note("updates.log",$"version {wanted} ignorée : le fichier porte le numéro {inside} (changer <Version> dans GlassDock.csproj)");return null;}
   Stall.Note("updates.log",$"version {wanted} prête (actuelle : {Current})");
   return wanted;
  }
  Stall.Note("updates.log",$"version {wanted} : pas de {SetupName} sur GitHub");
  return null;
 }

 static async Task<bool> MatchesAsync(string file,string expected) {
  await using var stream=File.OpenRead(file);
  return Convert.ToHexString(await SHA256.HashDataAsync(stream)).Equals(expected,StringComparison.OrdinalIgnoreCase);
 }

 // Une version n'est installée toute seule qu'une fois : si ça échoue, il reste le bouton des réglages.
 static bool AlreadyTried(Version version) {
  try {return File.Exists(Tried)&&File.ReadAllText(Tried).Trim()==version.ToString();}catch(IOException){return true;}
 }

 // L'installateur ferme le dock, remplace le programme et le relance (une seconde ou deux).
 internal static void Install() {
  if(Ready is null||installing||!File.Exists(Setup))return;
  installing=true;
  try {
   File.WriteAllText(Tried,Ready.ToString());
   Stall.Note("updates.log",$"installation de la version {Ready}");
   using var setup=Process.Start(new ProcessStartInfo(Setup,"--quiet") {UseShellExecute=false,WorkingDirectory=Folder});
  }catch(Exception error) {Stall.Note("updates.log","installation impossible : "+error.Message);}
  // Si le dock est encore là dans une minute, l'installation n'a pas marché : le bouton redevient utilisable.
  _=Task.Delay(60_000).ContinueWith(_=>installing=false);
 }

 [StructLayout(LayoutKind.Sequential)]struct LastInput {public uint Size,Time;}
 [DllImport("user32.dll")]static extern bool GetLastInputInfo(ref LastInput info);
 static TimeSpan IdleTime() {
  var info=new LastInput {Size=(uint)Marshal.SizeOf<LastInput>()};
  return GetLastInputInfo(ref info)?TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount-info.Time)):TimeSpan.Zero;
 }
}
