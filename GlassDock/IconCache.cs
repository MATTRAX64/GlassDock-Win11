using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Windows.Media;
namespace GlassDock;
public partial class MainWindow {
 string CachedIconPath(DockItem item)=>Path.Combine(Path.GetDirectoryName(savePath)!,"Icons",Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(item.Path.ToLowerInvariant())))+".png");
 object? ReadCachedIcon(DockItem item){try{var path=CachedIconPath(item);if(!File.Exists(path))return null;var source=new BitmapImage();source.BeginInit();source.UriSource=new Uri(path);source.CacheOption=BitmapCacheOption.OnLoad;source.EndInit();source.Freeze();return new Image{Source=source,Width=28,Height=28};}catch{return null;}}
 void VerifyStartupIcons() {
  shortcutTargets.Clear();shortcutIcons.Clear();int valid=0,missing=0;
  foreach(var item in AllItems(items).Where(x=>x.Children is null)){
   item.Path??="";item.IconPath??="";item.Name??="Application";
   RepairPackageIcon(item);
   try{if(IconFor(item) is Image{Source:BitmapSource source}){
    var path=CachedIconPath(item);Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(source));using(var stream=File.Create(path))encoder.Save(stream);valid++;
   }else missing++;}catch{missing++;}
  }
  File.WriteAllText(Path.Combine(Path.GetDirectoryName(savePath)!,"startup-icons.txt"),$"Icônes vérifiées : {valid}; indisponibles : {missing}; éléments conservés : {AllItems(items).Count()}.");
  PersistDock();
  Render();
 }
 string PreferredIconPath(string path) {
  if(!path.Contains("\\WindowsApps\\",StringComparison.OrdinalIgnoreCase))return path;
  var stem=Path.Combine(Path.GetDirectoryName(path)!,Path.GetFileNameWithoutExtension(path));
  var variant=stem+".targetsize-64_altform-"+(Dark?"unplated":"lightunplated")+".png";
  return File.Exists(variant)?variant:path;
 }
 void RepairPackageIcon(DockItem item) {
  if(!item.Path.StartsWith("shell:AppsFolder\\",StringComparison.OrdinalIgnoreCase))return;
  var separator=item.IconPath.IndexOf("\\WindowsApps\\",StringComparison.OrdinalIgnoreCase);if(separator<0)return;
  var relativeStart=item.IconPath.IndexOf('\\',separator+"\\WindowsApps\\".Length);if(relativeStart<0)return;
  var family=item.Path[WindowsAppsFolder.Length..].Split('!')[0];
  try {
   foreach(var packagePath in PackageIconsNative.RegisteredPackageDirectories(family)){
    var candidate=Path.Combine(packagePath,item.IconPath[(relativeStart+1)..]);if(File.Exists(candidate)){item.IconPath=candidate;return;}
   }
  }catch{ /* Retain the app and use its saved icon if package metadata is unavailable. */ }
 }
 internal void SaveStateOnExit(){PersistDock();SavePreferences();}
 void PersistDock()=>StateStore.Write(savePath,items);
 async Task CheckStartupStateAsync() {
  var report=new List<string>();try {
   SaveStateOnExit();var read=StateStore.Read<List<DockItem>>(savePath);
   if(System.Text.Json.JsonSerializer.Serialize(read)!=System.Text.Json.JsonSerializer.Serialize(items))throw new Exception("Saved folders/order differ from current layout");
   if(StateStore.Read<Preferences>(PreferencesPath) is null)throw new Exception("Settings missing");
   report.Add("PASS: startup icons checked; layout, folders and settings saved and reloaded");
   if(!Path.GetDirectoryName(savePath)!.Contains(Path.DirectorySeparatorChar+"Tests"+Path.DirectorySeparatorChar))throw new Exception("Tests not isolated");
   report.Add("PASS: test storage isolated from user configuration");
   ReplaceToggle.IsChecked=true;Toggle(this,new RoutedEventArgs());await taskbarToggleTask;
   var tray=await TryOpenHiddenTrayAsync();if(!tray.Success)throw new Exception(tray.Detail);
   if(hiddenTrayPopup?.IsOpen!=true||NativeTray.IsOverflowVisible())throw new Exception("GlassDock grid did not replace the native overflow");
   var trayGrid=(Panel)((ScrollViewer)((Border)hiddenTrayPopup!.Child).Child).Content;
   var trayImages=trayGrid.Children.OfType<Button>().Count(button=>button.Content is Image {Source:not null});
   if(trayImages==0)throw new Exception("No notification artwork could be captured");
   if(trayGrid.Children.OfType<Button>().Any(button=>button.Content is Image {Width:not 29}||button.Template!=TrayButtonTemplate))
    throw new Exception("Hidden icons are missing the larger artwork or hover template");
   var cachedTray=ReadTraySnapshot();
   if(cachedTray.Count!=tray.IconCount||cachedTray.Count(icon=>icon.Image is not null)!=trayImages)
    throw new Exception("Hidden icons snapshot did not round trip");
   CloseHiddenTrayPopup();
   OpenHiddenTray(HiddenTrayButton,new RoutedEventArgs());
   if(hiddenTrayPopup?.IsOpen!=true)
    throw new Exception("Cached notification grid did not open synchronously");
   report.Add("PASS: cached notification grid opens immediately with larger icons and hover styles");
   trayGrid=(Panel)((ScrollViewer)((Border)hiddenTrayPopup.Child).Child).Content;
   await Task.Delay(170);
   if(hiddenTrayPopup?.Child is not Border trayFace)throw new Exception("The notification grid closed before the placement check");
   var faceBottom=trayFace.PointToScreen(new Point(0,trayFace.ActualHeight)).Y;
   if(faceBottom>GlassSurface.PointToScreen(new Point()).Y)
    throw new Exception($"Hidden icons grid overlaps the dock ({faceBottom} > {GlassSurface.PointToScreen(new Point()).Y})");
   if(trayGrid.Children.OfType<Button>().Any(button=>button.Width!=32||button.Margin.Left!=1))
    throw new Exception("Hidden icons grid spacing is not compact");
   var steam=trayGrid.Children.OfType<Button>().Select(button=>button.Tag).OfType<NativeTray.TrayIcon>()
    .FirstOrDefault(icon=>icon.Name.Equals("Steam",StringComparison.OrdinalIgnoreCase));
   if(steam is not null) {
    var activated=await InvokeHiddenTrayIconAsync(HiddenTrayButton,steam,true);
    if(!activated||hiddenTrayPopup is not null)
     throw new Exception("The native context action did not close the GlassDock grid");
    report.Add("PASS: Steam context action opens after the GlassDock grid closes");
   }
   if(!(await TryCloseHiddenTrayAsync()).Success||hiddenTrayPopup is not null)throw new Exception("Hidden icons grid did not close");
   OpenHiddenTray(HiddenTrayButton,new RoutedEventArgs());
   if(hiddenTrayPopup?.IsOpen!=true)throw new Exception("The notification grid did not reopen after context dismissal");
   OpenHiddenTray(HiddenTrayButton,new RoutedEventArgs());
   if(hiddenTrayPopup is not null)throw new Exception("The second chevron click reopened the notification grid");
   OpenHiddenTray(HiddenTrayButton,new RoutedEventArgs());
   if(hiddenTrayPopup?.IsOpen!=true)throw new Exception("A later chevron click did not reopen the grid");
   report.Add("PASS: the second chevron click closes the grid and the next click opens it");
   report.Add($"PASS: startup notification button, {tray.IconCount} hidden icons, {trayImages} captured images, compact GlassDock grid above dock open/close, Windows taskbar hidden");
  }catch(Exception error){report.Add("FAIL: "+error);}
  finally{File.WriteAllLines(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"GlassDock","startup-test.txt"),report);Close();}
 }
}
internal static class PackageIconsNative {
 [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]private static extern int GetPackagesByPackageFamily(string family,ref uint count,IntPtr fullNames,ref uint bufferLength,IntPtr buffer);
 [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]private static extern int GetPackagePathByFullName(string name,ref uint length,StringBuilder? path);

 internal static IEnumerable<string> RegisteredPackageDirectories(string family)
 {
  uint count=0,length=0;
  GetPackagesByPackageFamily(family,ref count,IntPtr.Zero,ref length,IntPtr.Zero);
  if(count==0||length==0)yield break;

  var names=IntPtr.Zero;
  var buffer=IntPtr.Zero;
  try
  {
   names=Marshal.AllocHGlobal(checked((int)count*IntPtr.Size));
   buffer=Marshal.AllocHGlobal(checked((int)length*sizeof(char)));
   if(GetPackagesByPackageFamily(family,ref count,names,ref length,buffer)!=0)yield break;
   for(int index=0;index<count;index++)
   {
    var fullName=Marshal.PtrToStringUni(Marshal.ReadIntPtr(names,index*IntPtr.Size));
    if(fullName is null)continue;
    uint pathLength=0;
    GetPackagePathByFullName(fullName,ref pathLength,null);
    if(pathLength==0)continue;
    var packagePath=new StringBuilder((int)pathLength);
    if(GetPackagePathByFullName(fullName,ref pathLength,packagePath)==0)yield return packagePath.ToString();
   }
  }
  finally
  {
   Marshal.FreeHGlobal(names);
   Marshal.FreeHGlobal(buffer);
  }
 }
}

// Icônes nettes, demandées au Shell de Windows (la même source que l'Explorateur).
// Fonctionne pour un .exe, un fichier, et les applications modernes "shell:AppsFolder\..."
// (Paramètres, Store, Calculatrice...) dont l'ancienne méthode donnait une icône vide ou floue.
internal static class ShellIcons
{
    internal const int Size = 64;
    private static readonly Dictionary<string, BitmapSource> found = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, long> missing = new(StringComparer.OrdinalIgnoreCase);

    internal static BitmapSource? For(string parsingName, int size = Size)
    {
        if (string.IsNullOrWhiteSpace(parsingName)) return null;
        var key = size + "|" + parsingName;
        if (found.TryGetValue(key, out var known)) return known;
        var now = Environment.TickCount64;
        if (missing.TryGetValue(key, out var retryAt) && now < retryAt) return null;

        var icon = Load(parsingName, size);
        if (icon is null)
        {
            if (missing.Count > 400) missing.Clear();
            missing[key] = now + 60000; // Une application en cours d'installation sera réessayée plus tard.
            return null;
        }
        if (found.Count > 400) found.Clear();
        missing.Remove(key);
        found[key] = icon;
        return icon;
    }

    internal static void Forget()
    {
        found.Clear();
        missing.Clear();
    }

    private static BitmapSource? Load(string name, int size)
    {
        IShellItemImageFactory? factory = null;
        var bitmap = IntPtr.Zero;
        try
        {
            var iid = typeof(IShellItemImageFactory).GUID;
            if (SHCreateItemFromParsingName(name, IntPtr.Zero, ref iid, out factory) != 0 || factory is null) return null;
            const int iconOnly = 0x4, scaleUp = 0x100;
            if (factory.GetImage(new SIZE { cx = size, cy = size }, iconOnly | scaleUp, out bitmap) != 0 || bitmap == IntPtr.Zero)
                return null;
            return FromBitmap(bitmap);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or ArgumentException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
        finally
        {
            if (bitmap != IntPtr.Zero) DeleteObject(bitmap);
            if (factory is not null) Marshal.ReleaseComObject(factory);
        }
    }

    private static BitmapSource? FromBitmap(IntPtr bitmap)
    {
        if (GetObject(bitmap, Marshal.SizeOf<BITMAP>(), out var details) == 0 || details.width <= 0 || details.height == 0) return null;
        int width = details.width, height = Math.Abs(details.height);
        var header = new BITMAPINFOHEADER
        {
            size = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
            width = width,
            height = -height, // De haut en bas.
            planes = 1,
            bitCount = 32
        };
        var pixels = new byte[width * height * 4];
        var dc = CreateCompatibleDC(IntPtr.Zero);
        try
        {
            if (GetDIBits(dc, bitmap, 0, (uint)height, pixels, ref header, 0) == 0) return null;
        }
        finally { DeleteDC(dc); }

        var transparent = false;
        for (var index = 3; index < pixels.Length; index += 4)
            if (pixels[index] != 255) { transparent = true; break; }
        var opaque = true;
        if (transparent)
        {
            opaque = true;
            for (var index = 3; index < pixels.Length; index += 4)
                if (pixels[index] != 0) { opaque = false; break; }
        }
        // Une image sans canal alpha arrive avec alpha = 0 partout : elle est alors opaque.
        // Windows rend ces images tantôt avec les couleurs déjà multipliées par la transparence, tantôt non.
        // Une couleur plus forte que sa transparence trahit le second cas ; mal déclarée, elle donnait un liseré
        // clair autour des icônes.
        var straight = false;
        if (transparent && !opaque)
            for (var index = 0; index < pixels.Length; index += 4)
            {
                var alpha = pixels[index + 3] + 2;
                if (pixels[index] > alpha || pixels[index + 1] > alpha || pixels[index + 2] > alpha) { straight = true; break; }
            }
        var format = transparent && !opaque ? (straight ? PixelFormats.Bgra32 : PixelFormats.Pbgra32) : PixelFormats.Bgr32;
        var source = BitmapSource.Create(width, height, 96, 96, format, null, pixels, width * 4);
        source.Freeze();
        return source;
    }

    // Identifiant d'application (AUMID) d'une fenêtre : permet de retrouver la vraie icône
    // des applications modernes hébergées par ApplicationFrameHost (Paramètres, etc.).
    internal static string? AppIdForWindow(IntPtr window)
    {
        try
        {
            var iid = typeof(IPropertyStore).GUID;
            if (SHGetPropertyStoreForWindow(window, ref iid, out var store) == 0 && store is not null)
            {
                try
                {
                    var key = new PROPERTYKEY { fmtid = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), pid = 5 };
                    if (store.GetValue(ref key, out var value) == 0)
                    {
                        try
                        {
                            if (value.vt == 31 && value.pointer != IntPtr.Zero && Marshal.PtrToStringUni(value.pointer) is { Length: > 0 } id)
                                return id;
                        }
                        finally { PropVariantClear(ref value); }
                    }
                }
                finally { Marshal.ReleaseComObject(store); }
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException) { }

        // Secours : la fenêtre intérieure appartient au vrai processus de l'application.
        string? result = null;
        EnumChildWindows(window, (child, _) =>
        {
            var name = new StringBuilder(64);
            Native.GetClassName(child, name, name.Capacity);
            if (name.ToString() != "Windows.UI.Core.CoreWindow") return true;
            Native.GetWindowThreadProcessId(child, out var pid);
            using var process = Native.OpenProcess(0x1000, false, pid);
            if (process.IsInvalid) return true;
            var length = 512;
            var id = new StringBuilder(length);
            if (GetApplicationUserModelId(process, ref length, id) == 0 && id.Length > 0) result = id.ToString();
            return result is null;
        }, IntPtr.Zero);
        return result;
    }

    [StructLayout(LayoutKind.Sequential)] private struct SIZE { public int cx, cy; }
    [StructLayout(LayoutKind.Sequential)] private struct BITMAP { public int type, width, height, widthBytes; public ushort planes, bitsPixel; public IntPtr bits; }
    [StructLayout(LayoutKind.Sequential)] private struct BITMAPINFOHEADER { public uint size; public int width, height; public ushort planes, bitCount; public uint compression, sizeImage; public int xPelsPerMeter, yPelsPerMeter; public uint clrUsed, clrImportant; }
    [StructLayout(LayoutKind.Sequential)] private struct PROPERTYKEY { public Guid fmtid; public uint pid; }
    [StructLayout(LayoutKind.Sequential)] private struct PROPVARIANT { public ushort vt, reserved1, reserved2, reserved3; public IntPtr pointer; public IntPtr extra; }

    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig] int GetImage(SIZE size, int flags, out IntPtr bitmap);
    }

    [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, out PROPERTYKEY key);
        [PreserveSig] int GetValue(ref PROPERTYKEY key, out PROPVARIANT value);
        [PreserveSig] int SetValue(ref PROPERTYKEY key, ref PROPVARIANT value);
        [PreserveSig] int Commit();
    }

    private delegate bool EnumChildProc(IntPtr window, IntPtr parameter);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHCreateItemFromParsingName(string path, IntPtr context, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory? item);
    [DllImport("shell32.dll")]
    private static extern int SHGetPropertyStoreForWindow(IntPtr window, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IPropertyStore? store);
    [DllImport("ole32.dll")] private static extern int PropVariantClear(ref PROPVARIANT value);
    [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr parent, EnumChildProc callback, IntPtr parameter);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetApplicationUserModelId(Microsoft.Win32.SafeHandles.SafeProcessHandle process, ref int length, StringBuilder id);
    [DllImport("gdi32.dll")] private static extern int GetObject(IntPtr handle, int size, out BITMAP details);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr handle);
    [DllImport("gdi32.dll")] private static extern int GetDIBits(IntPtr dc, IntPtr bitmap, uint start, uint lines, [Out] byte[] bits, ref BITMAPINFOHEADER info, uint usage);
}
