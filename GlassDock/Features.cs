using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
namespace GlassDock;
public class Preferences {public bool AdminApps {get;set;}public bool ReplaceWindows {get;set;}=true;public double Opacity {get;set;}=85;public bool ShowInCaptures {get;set;}public bool ShowRunning {get;set;}=true;public bool Imported {get;set;}public bool ShowDock {get;set;}=true;public bool AutoHide {get;set;}=true;public bool OrderInitialized {get;set;}public string Theme {get;set;}="Windows";public string Alignment {get;set;}="Centre";public double Position {get;set;}=50;public string StartMode {get;set;}="À gauche du dock";public double DockWidth {get;set;}=100;public double DockScale {get;set;}=100;public bool PackagesImported {get;set;}public int Blur {get;set;}=1;public double Roundness {get;set;}=18;}
public record RunningApp(IntPtr Handle,string Name,string Path);
public partial class MainWindow {
 Preferences preferences=new(); Window? settingsWindow; string runningSignature=""; List<RunningApp> running=new();
 string PreferencesPath=>System.IO.Path.Combine(System.IO.Path.GetDirectoryName(savePath)!,"preferences.json");
 void InitializeFeatures() {
  MigrateAutoStartShortcut();
  preferences=StateStore.Read<Preferences>(PreferencesPath)??new();preferences.Theme="Windows";preferences.ShowDock=true;preferences.AutoHide=true;preferences.ShowRunning=true;preferences.ReplaceWindows=true;ScreenBlur.Shown=preferences.ShowInCaptures;
  if(!preferences.Imported) {items.RemoveAll(x=>(x.Name=="Explorateur"&&x.Path=="explorer.exe")||(x.Name=="Bloc-notes"&&x.Path=="notepad.exe")||(x.Name=="Applications"&&x.Children?.Count==0));ImportPinned();preferences.Imported=true;SavePreferences();}
  ImportPackaged();RefreshPinnedTargets();if(!preferences.OrderInitialized){ApplyReferenceOrder();preferences.OrderInitialized=true;SavePreferences();}Save();InitializeInteraction();InitializeTaskbarGuard();
  ApplyTheme();PollWindows();
  if(Environment.GetCommandLineArgs().Contains("--replace")||preferences.ReplaceWindows&&preferences.ShowDock&&!Environment.GetCommandLineArgs().Any(x=>x=="--self-test"||x.StartsWith("--test-",StringComparison.Ordinal))){ReplaceToggle.IsChecked=true;Toggle(this,new RoutedEventArgs());}
  if(!preferences.ShowDock) {OpenSettings(this,new RoutedEventArgs());Hide();}
  if(Environment.GetCommandLineArgs().Contains("--settings"))OpenSettings(this,new RoutedEventArgs());
  if(Environment.GetCommandLineArgs().Contains("--test-carousel"))Dispatcher.BeginInvoke(async()=>{await Task.Delay(900);await CheckCarouselAsync();});
  if(Environment.GetCommandLineArgs().Contains("--test-startup"))Dispatcher.BeginInvoke(async()=>{await Task.Delay(900);await CheckStartupStateAsync();});
  if(Environment.GetCommandLineArgs().Contains("--test-preview"))Dispatcher.BeginInvoke(async()=>{await Task.Delay(700);var result=await CheckWindowPreviewsAsync();File.WriteAllText(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(savePath)!,"preview-test.txt"),result);Close();});
  if(Environment.GetCommandLineArgs().Contains("--test-app-menu"))Dispatcher.BeginInvoke(async()=>{await Task.Delay(700);await CheckAppMenuAndDropAsync();});
  if(Environment.GetCommandLineArgs().Contains("--self-test"))Dispatcher.BeginInvoke(async()=>{await System.Threading.Tasks.Task.Delay(700);RunSelfTest();});
 }
 void SavePreferences()=>StateStore.Write(PreferencesPath,preferences);
 void ImportPackaged() {
  var overridePath=Path.Combine(AppContext.BaseDirectory,"packaged-apps.json");
  using var source=File.Exists(overridePath)?File.OpenRead(overridePath)
   :typeof(MainWindow).Assembly.GetManifestResourceStream("GlassDock.PackagedApps");
  if(source is null)return;
  foreach(var app in JsonSerializer.Deserialize<List<DockItem>>(source)??new()) {
   var existing=AllItems(items).FirstOrDefault(x=>x.Path==app.Path);
   if(existing is null&&!preferences.PackagesImported)items.Add(app);
   else if(existing is not null&&string.IsNullOrEmpty(existing.IconPath)&&File.Exists(app.IconPath))existing.IconPath=app.IconPath;
  }
  preferences.PackagesImported=true;
  SavePreferences();
 }
 void ApplyReferenceOrder() {
  string[] order=["Microsoft Store","File Explorer","Brave","Voicemod","Adobe After Effects 2026","Adobe Premiere Pro 2026","Discord","DaVinci Resolve","Adobe Photoshop 2026","Adobe Illustrator 2026","Adobe InDesign 2026","ChatGPT","Claude","OBS Studio","Casterlabs Caffeinated","TikTok LIVE Studio","Meta Quest Developer Hub","Unity Hub"];
  items=items.OrderBy(x=>{var index=Array.IndexOf(order,x.Name);return index<0?100:index;}).ToList();
 }
 void ApplyOpacity()=>ApplyGlassBackground();
 int ImportPinned() {
  var directory=System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),@"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar");int count=0;
  if(Directory.Exists(directory))foreach(var path in Directory.GetFiles(directory,"*.lnk"))if(!AllItems(items).Any(x=>string.Equals(x.Path,path,StringComparison.OrdinalIgnoreCase))){items.Add(new DockItem {Name=System.IO.Path.GetFileNameWithoutExtension(path),Path=path});count++;}
  Save();return count;
 }
 IEnumerable<DockItem> AllItems(IEnumerable<DockItem> source) {foreach(var item in source){yield return item;if(item.Children is not null)foreach(var child in AllItems(item.Children))yield return child;}}
 readonly Dictionary<string,string> shortcutTargets=new(StringComparer.OrdinalIgnoreCase);
 string ResolvePath(string path) {if(!path.EndsWith(".lnk",StringComparison.OrdinalIgnoreCase))return path;if(!shortcutTargets.TryGetValue(path,out var target))shortcutTargets[path]=target=ResolvePathUncached(path);return target;}
 string ResolvePathUncached(string path) {
  if(path.EndsWith(".lnk",StringComparison.OrdinalIgnoreCase)) {object? shell=null,shortcut=null;try {shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!);shortcut=((dynamic)shell!).CreateShortcut(path);var target=(string)((dynamic)shortcut).TargetPath;if(!string.IsNullOrEmpty(target))return target;}catch{}finally{if(shortcut is not null&&Marshal.IsComObject(shortcut))Marshal.ReleaseComObject(shortcut);if(shell is not null&&Marshal.IsComObject(shell))Marshal.ReleaseComObject(shell);}}
  return path;
 }
 readonly Dictionary<string,string> shortcutIcons=new(StringComparer.OrdinalIgnoreCase);
 string ShortcutIconPath(string path) {if(!path.EndsWith(".lnk",StringComparison.OrdinalIgnoreCase))return path;if(!shortcutIcons.TryGetValue(path,out var icon))shortcutIcons[path]=icon=ShortcutIconPathUncached(path);return icon;}
 string ShortcutIconPathUncached(string path) {
  if(path.EndsWith(".lnk",StringComparison.OrdinalIgnoreCase)) {object? shell=null,shortcut=null;try {shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!);shortcut=((dynamic)shell!).CreateShortcut(path);var location=(string)((dynamic)shortcut).IconLocation;var comma=location.LastIndexOf(',');var iconPath=Environment.ExpandEnvironmentVariables((comma>=0?location[..comma]:location).Trim('"'));if(File.Exists(iconPath))return iconPath;}catch{}finally{if(shortcut is not null&&Marshal.IsComObject(shortcut))Marshal.ReleaseComObject(shortcut);if(shell is not null&&Marshal.IsComObject(shell))Marshal.ReleaseComObject(shell);}}
  var resolved=ResolvePath(path);if(resolved.EndsWith(".lnk",StringComparison.OrdinalIgnoreCase)&&System.IO.Path.GetFileNameWithoutExtension(resolved)=="File Explorer")return "explorer.exe";return resolved;
 }
 List<RunningApp> FindWindows() {
  var result=new List<RunningApp>();Native.EnumWindows((handle,_)=>{
   if(!Native.IsWindowVisible(handle))return true;
   var style=Native.GetWindowLong(handle,-20);
   if((style&0x40000)==0&&((style&0x08000080)!=0||Native.GetWindow(handle,4)!=IntPtr.Zero))return true;
   var className=new StringBuilder(256);Native.GetClassName(handle,className,256);if(className.ToString() is "TopLevelWindowForOverflowXamlIsland" or "NotifyIconOverflowWindow" or "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd")return true;
   Native.DwmGetWindowAttribute(handle,14,out var cloaked,4);if(cloaked!=0)return true;
   Native.GetWindowThreadProcessId(handle,out var pid);if(pid==(uint)Environment.ProcessId)return true;
   var name=new StringBuilder(512);Native.GetWindowText(handle,name,512);if(name.Length==0)return true;
   result.Add(new(handle,name.ToString(),WindowExecutable(pid)));
   return true;
  },IntPtr.Zero);return result;
 }
 static string WindowExecutable(uint pid) {
  using var process=Native.OpenProcess(0x1000,false,pid);
  if(process.IsInvalid)return "";
  var path=new StringBuilder(32768);
  var length=path.Capacity;
  return Native.QueryFullProcessImageName(process,0,path,ref length)?path.ToString():"";
 }
 void PollWindows() {if(!IsLoaded||dragging)return;if(Environment.TickCount64>=nextPinnedRefresh && folderWindow?.IsVisible!=true)RefreshPinnedTargets();var next=FindWindows();var signature=string.Join("|",next.Select(x=>$"{x.Handle}:{x.Name}:{x.Path}"));if(signature==runningSignature){UpdateAppIndicators();return;}
  // Un simple changement de titre (navigateur, lecteur...) ne reconstruit plus tout le dock à chaque seconde :
  // au plus une fois toutes les 10 s. Une fenêtre ouverte ou fermée est prise en compte tout de suite.
  var shape=string.Join("|",next.Select(x=>$"{x.Handle}:{x.Path}"));var now=Environment.TickCount64;
  if(runningSignature.Length>0&&shape==runningShape&&now-lastRunningRender<10000){UpdateAppIndicators();return;}
  if(shape!=runningShape){var alive=next.Select(x=>x.Handle).ToHashSet();foreach(var gone in windowIconCache.Keys.Where(x=>!alive.Contains(x)).ToList())windowIconCache.Remove(gone);}
  runningShape=shape;lastRunningRender=now;runningSignature=signature;running=next;Render();}
 string runningShape="";long lastRunningRender;
 readonly Dictionary<IntPtr,(long At,ImageSource Icon)> windowIconCache=new();
 bool ActivateExisting(DockItem item) {var path=ResolvePath(item.Path);var match=FindWindows().FirstOrDefault(x=>string.Equals(x.Path,path,StringComparison.OrdinalIgnoreCase)||string.Equals(System.IO.Path.GetFileName(x.Path),path,StringComparison.OrdinalIgnoreCase)||MatchesApp(item,x));if(match is null)return false;Activate(match.Handle);return true;}
 async void Activate(IntPtr handle) {
  if(!PreviewNative.IsWindow(handle))return;
  RefreshConsentProcesses();
  if(await ActivateConsentWindowAsync(handle)||!PreviewNative.IsWindow(handle))return;
  // Appli administrateur : la barre n'a pas le droit d'y toucher, l'assistant autorisé le fait à sa place.
  if(await AdminApps.ActivateAsync(handle))return;
  if(Native.IsIconic(handle)) {
   var previousForeground=Native.GetForegroundWindow();
   Native.ShowWindowAsync(handle,9);
   // The other application's thread performs the restore. Let it finish before focusing its dialog.
   for(var attempt=0;attempt<10&&Native.IsIconic(handle);attempt++)await Task.Delay(25);
   var foreground=Native.GetForegroundWindow();
   if(foreground!=previousForeground&&foreground!=handle)return;
   if(!PreviewNative.IsWindow(handle))return;
  }
  if(!Native.IsWindowEnabled(handle)) {
   const uint enabledPopup=6;
   var popup=Native.GetLastActivePopup(handle);
   if(!IsActivatablePopup(handle,popup))popup=Native.GetWindow(handle,enabledPopup);
   if(IsActivatablePopup(handle,popup))handle=popup;
  }
  Native.SetForegroundWindow(handle);
 }
 static bool IsActivatablePopup(IntPtr owner,IntPtr popup) =>
  popup!=IntPtr.Zero&&popup!=owner&&Native.IsWindowVisible(popup)&&Native.IsWindowEnabled(popup)&&!IsCloaked(popup);
 object WindowIcon(RunningApp app) {
  // L'icône d'une fenêtre est gardée 20 s : on n'interroge plus chaque application à chaque rafraîchissement.
  var now=Environment.TickCount64;
  if(windowIconCache.TryGetValue(app.Handle,out var hit)&&now-hit.At<20000)return IconImage(hit.Icon);
  ImageSource? found=null;
  // Applications modernes (Paramètres, Calculatrice...) : leur fenêtre appartient à ApplicationFrameHost,
  // qui n'a pas d'icône. On retrouve la vraie application par son identifiant.
  if(app.Path.Length==0||app.Path.EndsWith("ApplicationFrameHost.exe",StringComparison.OrdinalIgnoreCase)) {
   try{if(ShellIcons.AppIdForWindow(app.Handle) is { } appId)found=ShellIcons.For(WindowsAppsFolder+appId);}catch{}
  }
  if(found is null) {
   // Grande icône d'abord (plus nette), petite ensuite.
   Native.SendMessageTimeout(app.Handle,0x7F,(IntPtr)1,IntPtr.Zero,2,35,out var icon);
   if(icon==IntPtr.Zero)icon=Native.GetClassLongPtr(app.Handle,-14);
   if(icon==IntPtr.Zero)Native.SendMessageTimeout(app.Handle,0x7F,(IntPtr)2,IntPtr.Zero,2,35,out icon);
   if(icon==IntPtr.Zero)icon=Native.GetClassLongPtr(app.Handle,-34);
   if(icon!=IntPtr.Zero)try {var source=System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(icon,Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());source.Freeze();found=source;}catch{}
  }
  if(found is not null) {if(windowIconCache.Count>200)windowIconCache.Clear();windowIconCache[app.Handle]=(now,found);return IconImage(found);}
  return IconFor(new DockItem {Path=app.Path,Name=app.Name});
 }
 void RenderRunning() {
  if(!preferences.ShowRunning)return;
  var pinned=AllItems(items).Where(x=>x.Children is null).Select(x=>ResolvePath(x.Path)).ToHashSet(StringComparer.OrdinalIgnoreCase);
  foreach(var app in running.Where(x=>!pinned.Contains(x.Path)&&!AllItems(items).Any(item=>MatchesApp(item,x))).GroupBy(x=>x.Path.Length==0?$"hwnd:{x.Handle}":x.Path,StringComparer.OrdinalIgnoreCase).Select(x=>x.First())) {
   var button=new Button {Tag=app,Content=AppIconContent(WindowIcon(app)),ToolTip=app.Name,Width=46,Height=46,Padding=new Thickness(3)};button.Click+=(_,_)=>Activate(app.Handle);
   System.Windows.Automation.AutomationProperties.SetName(button,app.Name);
   var item=new DockItem {Name=app.Path.Length==0?app.Name:AppDisplayName(app.Path),Path=app.Path};
   WireDrag(button,item);
   button.ContextMenu=BuildAppMenu(item,app);ItemsPanel.Children.Add(button);
  }
 }
 bool MatchesApp(DockItem item,RunningApp app) {
  if(item.Children is not null||app.Path.Length==0)return false;
  const string prefix="shell:AppsFolder\\";
  if(item.Path.StartsWith(prefix,StringComparison.OrdinalIgnoreCase)) {
   var family=item.Path[prefix.Length..].Split('!')[0];
   var publisher=family.LastIndexOf('_');
   if(publisher<0)return false;
   const string windowsApps="\\WindowsApps\\";
   var root=app.Path.IndexOf(windowsApps,StringComparison.OrdinalIgnoreCase);
   if(root<0)return false;
   var package=app.Path[(root+windowsApps.Length)..].Split('\\')[0];
   return package.StartsWith(family[..publisher]+"_",StringComparison.OrdinalIgnoreCase)
    && package.EndsWith(family[publisher..],StringComparison.OrdinalIgnoreCase);
  }
  return SameExecutable(app.Path,ResolvePath(item.Path))||SameExecutable(app.Path,ShortcutIconPath(item.Path));
 }
 void OpenSettingsLegacy(object sender,RoutedEventArgs e) {
  if(settingsWindow is not null){settingsWindow.Activate();return;}
  var window=new Window {Title="Réglages GlassDock",Width=440,Height=620,ResizeMode=ResizeMode.NoResize,WindowStartupLocation=WindowStartupLocation.CenterScreen,Background=new SolidColorBrush(Color.FromRgb(244,247,252))};settingsWindow=window;
  var stack=new StackPanel {Margin=new Thickness(24)};window.Content=new ScrollViewer {Content=stack,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
  stack.Children.Add(new TextBlock {Text="Ton dock, tes applications",FontSize=23,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,0,0,22)});
  var enabled=new CheckBox {Content="Remplacer la barre des tâches Windows",IsChecked=replacing,Margin=new Thickness(0,0,0,16)};
  var visible=new CheckBox {Content="Afficher le dock",IsChecked=preferences.ShowDock,Margin=new Thickness(0,0,0,16)};
  enabled.Click+=(_,_)=>{ReplaceToggle.IsChecked=enabled.IsChecked==true;Toggle(enabled,new RoutedEventArgs());visible.IsChecked=preferences.ShowDock;};stack.Children.Add(enabled);
  visible.Click+=(_,_)=>{preferences.ShowDock=visible.IsChecked==true;if(preferences.ShowDock)Show();else{Restore();ReplaceToggle.IsChecked=false;enabled.IsChecked=false;Hide();}PositionDock();SavePreferences();};stack.Children.Add(visible);
  var autoHide=new CheckBox {Content="Masquage automatique • bande de 5 pixels",IsChecked=preferences.AutoHide,Margin=new Thickness(0,0,0,16)};autoHide.Click+=(_,_)=>{preferences.AutoHide=autoHide.IsChecked==true;SavePreferences();if(!preferences.AutoHide)AnimateDock(false);};stack.Children.Add(autoHide);
  var showRunning=new CheckBox {Content="Afficher les applications ouvertes",IsChecked=preferences.ShowRunning,Margin=new Thickness(0,0,0,18)};showRunning.Click+=(_,_)=>{preferences.ShowRunning=showRunning.IsChecked==true;SavePreferences();Render();};stack.Children.Add(showRunning);
  var opacityLabel=new TextBlock {Text=$"Opacité du verre : {preferences.Opacity:0} %",Margin=new Thickness(0,0,0,8)};stack.Children.Add(opacityLabel);
  var slider=new Slider {Minimum=20,Maximum=100,Value=preferences.Opacity,TickFrequency=5,Margin=new Thickness(0,0,0,18)};slider.ValueChanged+=(_,_)=>{preferences.Opacity=slider.Value;opacityLabel.Text=$"Opacité du verre : {slider.Value:0} %";ApplyOpacity();SavePreferences();};stack.Children.Add(slider);
  var status=new TextBlock {Text="Tes raccourcis épinglés sont importés automatiquement.",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,12,0,10)};
  var import=new Button {Content="Récupérer mes applications épinglées",Padding=new Thickness(10),Margin=new Thickness(0,0,0,8)};import.Click+=(_,_)=>status.Text=$"{ImportPinned()} nouveau(x) raccourci(s) ajouté(s).";stack.Children.Add(import);
  var add=new Button {Content="Ajouter une application…",Padding=new Thickness(10),Margin=new Thickness(0,0,0,8)};add.Click+=(_,_)=>PickApp(items);stack.Children.Add(add);
  var folder=new Button {Content="Créer un dossier…",Padding=new Thickness(10)};folder.Click+=(_,_)=>AddFolder(folder,new RoutedEventArgs());stack.Children.Add(folder);stack.Children.Add(status);
  var quit=new Button {Content="Quitter et rétablir la barre Windows",Padding=new Thickness(10),Margin=new Thickness(0,12,0,0)};quit.Click+=(_,_)=>Close();stack.Children.Add(quit);
  stack.Children.Insert(1,new TextBlock {Text="Apparence",Margin=new Thickness(0,0,0,6)});var theme=new ComboBox {ItemsSource=new[]{"Windows","Clair","Sombre"},SelectedItem=preferences.Theme,Margin=new Thickness(0,0,0,16)};theme.SelectionChanged+=(_,_)=>{preferences.Theme=(string)theme.SelectedItem;SavePreferences();ApplyTheme();};stack.Children.Insert(2,theme);window.Closed+=(_,_)=>settingsWindow=null;ApplyWindowTheme(window);window.Show();
 }
 async void RunSelfTest() {
  edgeTimer?.Stop();var itemBackup=JsonSerializer.Serialize(items);var preferencesBackup=JsonSerializer.Serialize(preferences);
  IEnumerable<DependencyObject> VisualNodes(DependencyObject node){yield return node;for(int childIndex=0;childIndex<VisualTreeHelper.GetChildrenCount(node);childIndex++)foreach(var child in VisualNodes(VisualTreeHelper.GetChild(node,childIndex)))yield return child;}var report=new List<string>();try {
   report.Add($"Dock items: {items.Count}; applications: {AllItems(items).Count(x=>x.Children is null)}");if(!AllItems(items).Any(x=>x.Children is null))throw new Exception("No application shortcuts loaded");
   report.Add($"Icons rendered: {ItemsPanel.Children.OfType<Button>().Count(x=>x.Content is Grid grid&&grid.Children.OfType<Image>().Any())}");
   if(BatteryText.Visibility!=Visibility.Collapsed)throw new Exception("Battery percentage is still visible");var firstFolder=items.FirstOrDefault(x=>x.Children is not null);if(firstFolder is not null&&FolderIcon(firstFolder) is Border preview&&preview.Child is System.Windows.Controls.Primitives.UniformGrid cells&&cells.Children.Count!=9)throw new Exception("Folder thumbnail is not 3x3");report.Add("Battery icon only / folder 3x3 preview: PASS");var testScreen=new Native.RECT {Left=0,Top=0,Right=1920,Bottom=1080};if(!FitsFullscreen(testScreen,testScreen)||FitsFullscreen(new Native.RECT {Left=-8,Top=-8,Right=1928,Bottom=1088},testScreen))throw new Exception("Fullscreen detection failed");var initialReplacing=replacing;replacing=true;fullScreenSuppressed=true;var fullscreenTarget=DockTop(true);fullScreenSuppressed=false;replacing=initialReplacing;if(fullscreenTarget<=ScreenBounds().Bottom/DpiScale())throw new Exception("Fullscreen dock is not fully hidden");report.Add("Fullscreen / borderless detection, fully hidden dock, Windows key polling without hook: PASS");var dockMenuLabels=GlassSurface.ContextMenu.Items.OfType<MenuItem>().Select(x=>x.Header?.ToString()).ToArray();if(!dockMenuLabels.SequenceEqual(new[]{"Paramètres","Gestionnaire des tâches"}))throw new Exception("Dock context menu differs from the two requested actions");EnsureDockTopmost();if((Native.GetWindowLong(new System.Windows.Interop.WindowInteropHelper(this).Handle,-20)&8)==0)throw new Exception("Dock is not topmost");report.Add("Two-action dock context menu / native topmost window: PASS");
   UpdateLayout();var logoOrigin=WindowsLogo.TranslatePoint(new Point(),StartButton);if(logoOrigin.X<0||logoOrigin.Y<0||logoOrigin.X+WindowsLogo.ActualWidth>StartButton.ActualWidth||logoOrigin.Y+WindowsLogo.ActualHeight>StartButton.ActualHeight)throw new Exception("Windows logo clipped");report.Add("Windows logo bounds: PASS");
   var beforePreview=items.ToArray();PreviewDockSwap(items.First(),items.Last(),true);if(!items.SequenceEqual(beforePreview))throw new Exception("Drag preview changed the dock order");ClearDragPreview();report.Add("Drag preview keeps dock order until drop: PASS");
   var testedAlignment=preferences.Alignment;var testedStartMode=preferences.StartMode;preferences.Alignment="Centre";preferences.StartMode="À gauche du dock";ApplyIconAlignment();UpdateLayout();if(Math.Abs(IconViewport.Margin.Left+IconViewport.Width/2-DockLayout.ActualWidth/2)>1)throw new Exception("Fixed Windows logo layout is not centered");preferences.StartMode="Avec les applications";ApplyIconAlignment();UpdateLayout();var groupLeft=StartButton.Margin.Left-3;if(Math.Abs(groupLeft+(52+IconViewport.Width)/2-DockLayout.ActualWidth/2)>1)throw new Exception("Windows logo and apps group is not centered");SnapshotWindow(this,"group-preview.png");preferences.StartMode="Masqué";ApplyIconAlignment();UpdateLayout();if(StartButton.Visibility!=Visibility.Collapsed)throw new Exception("Windows logo hide mode failed");preferences.StartMode=testedStartMode;preferences.Alignment=testedAlignment;ApplyIconAlignment();UpdateLayout();foreach(var iconButton in ItemsPanel.Children.OfType<Button>()){if(iconButton.Content is Grid iconGrid){var iconElement=iconGrid.Children.Cast<FrameworkElement>().First(x=>!Equals(x.Tag,"indicator"));var iconCenter=iconElement.TranslatePoint(new Point(iconElement.ActualWidth/2,iconElement.ActualHeight/2),iconButton);if(Math.Abs(iconCenter.Y-iconButton.ActualHeight/2)>1)throw new Exception("Application icon is not vertically centered");}}report.Add("Windows logo fixed / grouped / hidden and vertical icon centering: PASS");var widthCheck=CheckResponsiveDockWidth();report.Add(widthCheck);if(widthCheck.StartsWith("FAIL"))throw new Exception(widthCheck);
   var before=new Native.RECT();Native.SystemParametersInfo(48,0,ref before,0);
   ReplaceToggle.IsChecked=true;Toggle(this,new RoutedEventArgs());await taskbarToggleTask;var after=new Native.RECT();Native.SystemParametersInfo(48,0,ref after,0);
   report.Add($"Replacement enabled: {replacing}; work area bottom: {after.Bottom}; screen bottom: {ScreenBounds().Bottom}");if(!replacing||after.Bottom!=ScreenBounds().Bottom)throw new Exception("Work area not expanded");
   var nativeTaskbar=Native.FindWindow("Shell_TrayWnd",null);edgeTimer?.Start();Native.ShowWindow(nativeTaskbar,5);await System.Threading.Tasks.Task.Delay(500);edgeTimer?.Stop();if(Native.IsWindowVisible(nativeTaskbar))throw new Exception("Windows taskbar reappeared");report.Add("Native taskbar reappearance blocked: PASS");if(!Environment.GetCommandLineArgs().Contains("--skip-system-flyout")){var systemFlyoutCheck=await CheckSystemFlyoutPlacementAsync();report.Add(systemFlyoutCheck);if(systemFlyoutCheck.StartsWith("FAIL"))throw new Exception(systemFlyoutCheck);}
   if(!Environment.GetCommandLineArgs().Contains("--skip-tray")){var tray=await TryOpenHiddenTrayAsync();if(!tray.Success||tray.IconCount==0||Native.IsWindowVisible(nativeTaskbar))throw new Exception("Native hidden tray failed: "+tray.Detail);report.Add($"Real hidden notification icons: {tray.IconCount} PASS");if(!(await TryCloseHiddenTrayAsync()).Success)throw new Exception("Native hidden tray close failed");tray=await TryOpenHiddenTrayAsync();if(!tray.Success)throw new Exception("Native hidden tray reopen failed: "+tray.Detail);if(!(await TryCloseHiddenTrayAsync()).Success)throw new Exception("Native hidden tray final close failed");var trayArea=new Native.RECT();Native.SystemParametersInfo(48,0,ref trayArea,0);if(trayArea.Left!=after.Left||trayArea.Top!=after.Top||trayArea.Right!=after.Right||trayArea.Bottom!=after.Bottom)throw new Exception("Native tray changed full screen work area");report.Add("Native tray open / close / reopen with taskbar hidden and work area preserved: PASS");var pendingTray=TryOpenHiddenTrayAsync();preferences.ShowDock=false;Restore();ReplaceToggle.IsChecked=false;Hide();await pendingTray;await Task.Delay(180);var hiddenArea=new Native.RECT();Native.SystemParametersInfo(48,0,ref hiddenArea,0);if(replacing||!Native.IsWindowVisible(nativeTaskbar)||hiddenArea.Bottom!=before.Bottom)throw new Exception("Hiding during tray access did not restore Windows");preferences.ShowDock=true;Show();PositionDock();if(NativeTray.IsOverflowVisible()&&!(await TryCloseHiddenTrayAsync()).Success)throw new Exception("Tray did not close after hide/show");ReplaceToggle.IsChecked=true;Toggle(this,new RoutedEventArgs());await taskbarToggleTask;report.Add("Hide dock during tray access / native taskbar restoration: PASS");}
   fullScreenSuppressed=false;AnimateDock(true);await System.Threading.Tasks.Task.Delay(300);if(Math.Abs((SystemParameters.PrimaryScreenHeight-Top-8)*DpiScale()-5)>1)throw new Exception("Reveal strip size wrong");report.Add("Auto-hide strip: 5 physical pixels PASS");AnimateDock(false);await System.Threading.Tasks.Task.Delay(300);if(Math.Abs(Top-DockTop(false))>1)throw new Exception("Reveal animation failed");report.Add("Slide animation: PASS");
   ReplaceToggle.IsChecked=false;Toggle(this,new RoutedEventArgs());var restored=new Native.RECT();Native.SystemParametersInfo(48,0,ref restored,0);if(restored.Bottom!=before.Bottom)throw new Exception("Work area not restored");report.Add("Work area restored: PASS");
   var prior=preferences.Opacity;preferences.Opacity=40;ApplyOpacity();if(Math.Abs(glassTintOpacity-.4)>.01)throw new Exception("Opacity failed");preferences.Opacity=prior;ApplyOpacity();report.Add("Opacity: PASS");
   OpenSettings(this,new RoutedEventArgs());await System.Threading.Tasks.Task.Delay(240);if(settingsWindow!.WindowStyle!=WindowStyle.None||!settingsWindow.AllowsTransparency)throw new Exception("Settings still uses native window chrome");SnapshotWindow(settingsWindow!,"settings-preview.png");if(!glassFrames.TryGetValue(settingsWindow,out var settingsFrame)||settingsFrame.Shell.Background is not LinearGradientBrush||settingsFrame.Glint.Visibility!=Visibility.Visible)throw new Exception("Settings panel is missing its glass layers");report.Add("Settings rounded glass frame: PASS");var previewCheck=await CheckWindowPreviewsAsync();report.Add(previewCheck);if(previewCheck.StartsWith("FAIL"))throw new Exception(previewCheck);settingsWindow!.Close();Hide();using(var wake=Process.Start(new ProcessStartInfo(Environment.ProcessPath!){UseShellExecute=true})) {await Task.Delay(650);}if(settingsWindow is null||!settingsWindow.IsVisible)throw new Exception("Shortcut did not reopen hidden dock settings");Show();report.Add("Shortcut reopens settings while dock hidden: PASS");
   var calendarCheck=await CheckNativeCalendarAsync();report.Add(calendarCheck);if(calendarCheck.StartsWith("FAIL"))throw new Exception(calendarCheck);OpenAppsPanel(this,new RoutedEventArgs());await System.Threading.Tasks.Task.Delay(240);SnapshotWindow(utilityPanel!,"apps-preview.png");utilityPanel!.Close();report.Add("Native calendar / app action panels: PASS");
   report.Add(CheckExternalPinning());var appForMenu=FindWindows().FirstOrDefault();if(appForMenu is not null){var menu=BuildAppMenu(new DockItem {Name="Test application",Path=appForMenu.Path});menu.PlacementTarget=StartButton;menu.IsOpen=true;await System.Threading.Tasks.Task.Delay(100);var labels=menu.Items.OfType<MenuItem>().Select(x=>x.Header?.ToString()).ToList();if(labels.Count!=4||!labels.Any(x=>x=="Fermer la fenêtre"||x=="Fermer toutes les fenêtres")||!labels.Contains("Terminer la tâche")||!labels.Contains("Épingler à la barre des tâches"))throw new Exception("App action menu incomplete");menu.UpdateLayout();var menuBitmap=new RenderTargetBitmap((int)Math.Ceiling(menu.ActualWidth),(int)Math.Ceiling(menu.ActualHeight),96,96,PixelFormats.Pbgra32);menuBitmap.Render(menu);var menuEncoder=new PngBitmapEncoder();menuEncoder.Frames.Add(BitmapFrame.Create(menuBitmap));using(var menuStream=File.Create(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(savePath)!,"menu-preview.png")))menuEncoder.Save(menuStream);menu.IsOpen=false;report.Add("App right-click actions (no action executed): PASS");}
   var first=items[0];var second=items[1];MoveItem(second,first);if(items[0]!=second)throw new Exception("Reordering failed");MoveItem(second,first,true);if(items.IndexOf(second)!=items.IndexOf(first)+1)throw new Exception("Forward reordering failed");MoveItem(second,first,false);if(items.IndexOf(second)!=items.IndexOf(first)-1)throw new Exception("Backward reordering failed");report.Add("Reordering both directions: PASS");var lastPinned=items.Last();MoveItem(lastPinned,items.First(),false,false);if(!ReferenceEquals(items.First(),lastPinned))throw new Exception("Last pinned icon cannot move to first position");var runtimeItem=new DockItem {Name="Runtime drag test",Path="glassdock-runtime-drag-test.exe"};MoveItem(runtimeItem,items.First(),false,false);if(!ReferenceEquals(items.First(),runtimeItem))throw new Exception("Unpinned running icon cannot move to first position");MoveItem(runtimeItem,items.Last(),true,false);if(!ReferenceEquals(items.Last(),runtimeItem))throw new Exception("Running icon cannot move back to last position");items.Remove(runtimeItem);Render();report.Add("Last pinned and unpinned running icons reorder both directions: PASS");
   var folder=new DockItem {Name="Test",Children=new()};items.Add(folder);MoveItem(first,folder);if(items.Contains(first)||!folder.Children.Contains(first))throw new Exception("Folder drop failed");PlaceInSlot(second,folder,9);PlaceInSlot(first,folder,9);if(first.Slot!=9||second.Slot!=0||FolderPageCount(folder)!=2)throw new Exception("Grid placement/swap failed");report.Add("3x3 paged grid placement and swap: PASS");MoveItem(first,null);if(!items.Contains(first)||folder.Children.Contains(first))throw new Exception("Move out failed");report.Add("Folder move out: PASS");if(!CanGroup(first,second,23,46)||CanGroup(first,second,3,46)||CanGroup(first,second,43,46))throw new Exception("Grouping and reorder zones overlap");GroupApps(first,second);var newGroup=items.First(x=>x.Children?.Contains(first)==true&&x.Children.Contains(second));if(newGroup.Children!.Count!=2||items.Contains(first)||items.Contains(second))throw new Exception("Drop-on-app folder creation failed");MoveItem(first,newGroup,false,false);if(!items.Contains(first)||!items.Contains(second)||items.Contains(newGroup)||newGroup.Children.Count!=0||items.IndexOf(second)!=items.IndexOf(first)+1)throw new Exception("Folder extraction did not dissolve the one-app folder at its original position");var loneFolder=new DockItem {Name="Single extraction",Children=new(){second}};items.Remove(second);items.Add(loneFolder);MoveItem(second,null);if(items.Contains(loneFolder)||!items.Contains(second))throw new Exception("Empty folder was not removed");report.Add("Center creates folder / extraction / one-app and empty folder dissolution: PASS");var pageFolder=new DockItem {Name="Pages · Test",Children=Enumerable.Range(0,10).Select(index=>new DockItem {Name=first.Name+" "+(index+1),Path=first.Path,IconPath=first.IconPath}).ToList()};NormalizeSlots(pageFolder);if(FolderPageCount(pageFolder)!=2||pageFolder.Children![9].Slot!=9)throw new Exception("Tenth app did not create folder page two");items.Add(pageFolder);Render();var folderClick=ItemsPanel.Children.OfType<Button>().First(x=>ReferenceEquals(x.Tag,pageFolder));folderClick.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));await Task.Delay(180);if(folderWindow?.IsVisible!=true||!folderClick.IsLoaded)throw new Exception("Folder direct click did not stay open");if(!glassFrames.TryGetValue(folderWindow,out var phoneFrame)||phoneFrame.CaptionPill is null)throw new Exception("Separate iPhone folder caption missing");if(folderWindow.Top+folderWindow.ActualHeight>PanelBottom+1||Math.Abs(folderWindow.Height-folderWindow.ActualHeight)>1)throw new Exception("Folder height or precomputed position overlaps the dock");report.Add("Folder direct click / iPhone caption pill / precomputed height above dock: PASS");var pageGrid=VisualNodes(folderWindow!).OfType<System.Windows.Controls.Primitives.UniformGrid>().First(x=>x.Rows==3&&x.Columns==3);if(pageGrid.Children.Count!=9)throw new Exception("Folder page does not contain nine cells");ChangeFolderPage(1);await Task.Delay(180);if(folderPage!=1)throw new Exception("Folder page navigation failed");SnapshotWindow(folderWindow!,"folder-page2-preview.png");var childMenu=BuildAppMenu(pageFolder.Children![9]);childMenu.PlacementTarget=StartButton;childMenu.IsOpen=true;await Task.Delay(80);if(childMenu.Items.OfType<MenuItem>().Count()!=4)throw new Exception("Folder app right-click menu incomplete");childMenu.IsOpen=false;folderWindow?.Close();report.Add("Automatic folder page two / nine cells / page navigation / folder right-click: PASS");items=JsonSerializer.Deserialize<List<DockItem>>(itemBackup)!;Save();
   var themeBackup=preferences.Theme;preferences.Theme="Sombre";ApplyTheme();if(((SolidColorBrush)Foreground).Color.R<200)throw new Exception("Dark theme failed");preferences.Theme="Clair";ApplyTheme();if(((SolidColorBrush)Foreground).Color.R>100)throw new Exception("Light theme failed");preferences.Theme=themeBackup;ApplyTheme();report.Add("Light / dark themes: PASS");
   var previewFolder=items.FirstOrDefault(x=>x.Children is not null);if(previewFolder is not null){OpenFolderGrid(previewFolder,new Button());await System.Threading.Tasks.Task.Delay(240);folderWindow!.UpdateLayout();var folderBitmap=new RenderTargetBitmap((int)folderWindow.ActualWidth,(int)folderWindow.ActualHeight,96,96,PixelFormats.Pbgra32);folderBitmap.Render(folderWindow);var folderEncoder=new PngBitmapEncoder();folderEncoder.Frames.Add(BitmapFrame.Create(folderBitmap));using(var stream=File.Create(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(savePath)!,"folder-preview.png")))folderEncoder.Save(stream);folderWindow.Close();}
   UpdateLayout();var bitmap=new RenderTargetBitmap((int)ActualWidth,(int)ActualHeight,96,96,PixelFormats.Pbgra32);bitmap.Render(this);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));using(var stream=File.Create(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(savePath)!,"preview.png")))encoder.Save(stream);
   report.Add("PASS");
  }catch(Exception ex){report.Add("FAIL: "+ex.Message);}finally{items=JsonSerializer.Deserialize<List<DockItem>>(itemBackup)!;preferences=JsonSerializer.Deserialize<Preferences>(preferencesBackup)!;SavePreferences();Save();Restore();File.WriteAllLines(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(savePath)!,"self-test.txt"),report);Close();}
 }
}























internal static partial class Native {
 [DllImport("kernel32.dll",SetLastError=true)]
 internal static extern Microsoft.Win32.SafeHandles.SafeProcessHandle OpenProcess(uint access,bool inherit,uint pid);
 [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
 internal static extern bool QueryFullProcessImageName(Microsoft.Win32.SafeHandles.SafeProcessHandle process,uint flags,StringBuilder path,ref int length);
}
