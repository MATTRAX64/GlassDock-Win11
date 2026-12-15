using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Controls.Primitives;
using Microsoft.Win32;
using System.Runtime.InteropServices;
using System.IO;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
namespace GlassDock;
public partial class MainWindow {
 Window? folderWindow;DockItem? openedFolder;bool? appliedDark;bool Dark=>preferences.Theme=="Sombre"||(preferences.Theme=="Windows"&&(int)(Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","AppsUseLightTheme",1)??1)==0);
 SolidColorBrush Ink=>new(Dark?Color.FromRgb(240,244,255):Color.FromRgb(30,41,59));
 void ApplyTheme() {appliedDark=Dark;Application.Current.Resources["TooltipBackground"]=new SolidColorBrush(GlassColor());Application.Current.Resources["TooltipForeground"]=Ink;Application.Current.Resources["TooltipStroke"]=new SolidColorBrush(Dark?Color.FromRgb(89,97,112):Color.FromRgb(198,207,219));Resources["DockHover"]=new SolidColorBrush(Dark?Color.FromArgb(52,255,255,255):Color.FromArgb(150,255,255,255));
  ApplyGlassBackground();
  Foreground=Ink;ClockText.Foreground=Ink;DateText.Foreground=Ink;BatteryText.Foreground=Ink;foreach(var button in SystemButtons.Children.OfType<Button>())button.Foreground=Ink;
  GlassSurface.BorderBrush=GlassEdge();if(settingsWindow is not null)ApplyWindowTheme(settingsWindow);if(folderWindow is not null){ApplyWindowTheme(folderWindow);BuildFolderGrid();}if(!dragging)Render();
 }
 // Teinte de verre de la barre. Avec le flou réel, la teinte est allégée pour laisser voir le flou.
 double glassTintOpacity=1;
 // Le flou est toujours actif : de 1 px (comme net) à 50 px. Plus le verre est transparent, plus le flou est réduit d'autant.
 bool LiveBlur=>true;
 double BlurPixels=>Math.Clamp(preferences.Blur,1,50);
 float BlurStrength=>(float)(BlurPixels*Math.Clamp(preferences.Opacity,0,100)/100/3);
 // Une seule teinte pour la barre, les dossiers et les fenêtres : le réglage de transparence agit partout.
 Brush GlassTint() {
  glassTintOpacity=Math.Clamp(preferences.Opacity,0,100)/100;
  // Plus aucune couche de l'ancien verre : une teinte unie. La réglette va de presque rien à mi-opaque (l'ancien 50 % est le nouveau 100 %).
  // Jamais tout à fait zéro : un verre totalement invisible laisserait passer les clics.
  return new SolidColorBrush(GlassColor()) {Opacity=Math.Max(.006,glassTintOpacity*.5)};
 }
 Color GlassColor()=>Dark?Color.FromRgb(32,32,32):Color.FromRgb(243,243,243);
 double GlassRadius=>Math.Clamp(preferences.Roundness,5,28);
 void ApplyGlassBackground() {
  GlassSurface.Background=GlassTint();
  // Seulement la teinte : refaire tout le thème d'une fenêtre pendant qu'on tire une réglette lui fait lâcher la souris.
  foreach(var state in glassFrames.Values){state.Shell.Background=GlassTint();if(state.CaptionPill is not null)state.CaptionPill.Background=GlassTint();}
 }
 void ApplyBlurMode() {
  blurPlaces.Clear();
  if(!LiveBlur){while(spareBackdrops.TryPop(out var spare))spare.Close();}
  ApplyDockBlur();
  foreach(var window in glassFrames.Keys.ToList())RefreshFrameBlur(window);
  if(!LiveBlur)ScreenBlur.Stop(true);
 }
 void ApplyDockBlur() {
  if(!IsLoaded)return;
  // L'ombre portée de toute la barre était recalculée à chaque image d'une animation (survol d'une icône) :
  // c'est elle qui chargeait la carte graphique.
  GlassSurface.Effect=null;
  ApplyLiveBlur(this,GlassSurface);
 }
 void ApplyWindowTheme(Window window) {StyleWindow(window);window.Background=new SolidColorBrush(Dark?Color.FromRgb(28,32,42):Color.FromRgb(244,247,252));window.Foreground=Ink;RefreshGlassFrameTheme(window);}
 static object? DockAnimationKey(Button button)=>button.Tag switch {
  DockItem {Children:not null} folder=>folder,
  DockItem item=>item.Path.ToUpperInvariant(),
  RunningApp app=>app.Path.Length==0?app.Handle:app.Path.ToUpperInvariant(),
  _=>null
 };
 Dictionary<object,double> CapturePositions() {
  var result=new Dictionary<object,double>();if(!IsLoaded)return result;
  foreach(var button in ItemsPanel.Children.OfType<Button>())if(DockAnimationKey(button) is { } key)
   result[key]=button.TranslatePoint(new Point(),IconViewport).X;
  return result;
 }
 void AnimatePositions(Dictionary<object,double> previous) {
  if(!IsLoaded||previous.Count==0)return;
  foreach(var button in ItemsPanel.Children.OfType<Button>())button.RenderTransform=Transform.Identity;
  UpdateLayout();UpdateCarouselLayout();UpdateLayout();
  var buttons=ItemsPanel.Children.OfType<Button>().ToList();
  var added=buttons.Where(button=>DockAnimationKey(button) is { } key&&!previous.ContainsKey(key)).ToList();
  // Reveal a newly added icon without shrinking the icons when the dock overflows.
  if(added.LastOrDefault() is Button newest&&IconViewport.ScrollableWidth>0) {
   var x=newest.TranslatePoint(new Point(),IconViewport).X;
   var offset=IconViewport.HorizontalOffset;
   if(x<0)offset+=x;else if(x+newest.ActualWidth>IconViewport.ActualWidth)offset+=x+newest.ActualWidth-IconViewport.ActualWidth;
   IconViewport.ScrollToHorizontalOffset(Math.Clamp(offset,0,IconViewport.ScrollableWidth));UpdateLayout();
  }
  var duration=TimeSpan.FromMilliseconds(260);var ease=new CubicEase {EasingMode=EasingMode.EaseOut};
  foreach(var button in buttons) {
   if(DockAnimationKey(button) is not { } key)continue;
   if(previous.TryGetValue(key,out var old)) {
    var delta=old-button.TranslatePoint(new Point(),IconViewport).X;
    if(Math.Abs(delta)<.5)continue;
    var transform=new TranslateTransform();button.RenderTransform=transform;
    transform.BeginAnimation(TranslateTransform.XProperty,new DoubleAnimation(delta,0,duration){EasingFunction=ease,FillBehavior=FillBehavior.Stop});
   }else {
    var scale=new ScaleTransform(1,1);var shift=new TranslateTransform();
    var transform=new TransformGroup();transform.Children.Add(scale);transform.Children.Add(shift);
    button.RenderTransformOrigin=new Point(.5,.5);button.RenderTransform=transform;
    scale.BeginAnimation(ScaleTransform.ScaleXProperty,new DoubleAnimation(.65,1,duration){EasingFunction=ease,FillBehavior=FillBehavior.Stop});
    scale.BeginAnimation(ScaleTransform.ScaleYProperty,new DoubleAnimation(.65,1,duration){EasingFunction=ease,FillBehavior=FillBehavior.Stop});
    shift.BeginAnimation(TranslateTransform.YProperty,new DoubleAnimation(7,0,duration){EasingFunction=ease,FillBehavior=FillBehavior.Stop});
    button.BeginAnimation(OpacityProperty,new DoubleAnimation(0,1,duration){EasingFunction=ease,FillBehavior=FillBehavior.Stop});
   }
  }
 }
 sealed record RemovalIcon(object Key,System.Windows.Media.Imaging.BitmapSource Bitmap,Size Size,Point Position,Rect Clip);
 List<RemovalIcon> CaptureRemovalIcons() {
  var result=new List<RemovalIcon>();if(!IsLoaded)return result;
  var clip=new Rect(IconViewport.TranslatePoint(new Point(),DockLayout),new Size(IconViewport.ActualWidth,IconViewport.ActualHeight));
  foreach(var button in ItemsPanel.Children.OfType<Button>()) {
   if(DockAnimationKey(button) is not { } key||button.ActualWidth<=0||button.ActualHeight<=0)continue;
   var position=button.TranslatePoint(new Point(),DockLayout);
   var size=new Size(button.ActualWidth,button.ActualHeight);
   if(!clip.IntersectsWith(new Rect(position,size)))continue;
   var bitmap=new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Ceiling(size.Width),(int)Math.Ceiling(size.Height),96,96,PixelFormats.Pbgra32);
   var drawing=new DrawingVisual();
   using(var context=drawing.RenderOpen())context.DrawRectangle(new VisualBrush(button){Stretch=Stretch.Fill},null,new Rect(size));
   bitmap.Render(drawing);bitmap.Freeze();result.Add(new(key,bitmap,size,position,clip));
  }
  return result;
 }
 void AnimateRemovedIcons(List<RemovalIcon> previous) {
  if(previous.Count==0)return;
  var current=ItemsPanel.Children.OfType<Button>().Select(DockAnimationKey).ToHashSet();
  var removed=previous.Where(icon=>!current.Contains(icon.Key)).ToList();if(removed.Count==0)return;
  var overlay=new Canvas {IsHitTestVisible=false,Clip=new RectangleGeometry(removed[0].Clip)};
  Panel.SetZIndex(overlay,4);DockLayout.Children.Add(overlay);
  int pending=0;
  foreach(var icon in removed) {
   var scale=new ScaleTransform(1,1);var shift=new TranslateTransform();var transforms=new TransformGroup();transforms.Children.Add(scale);transforms.Children.Add(shift);
   var ghost=new Image {Source=icon.Bitmap,Width=icon.Size.Width,Height=icon.Size.Height,RenderTransformOrigin=new Point(.5,.5),RenderTransform=transforms};
   Canvas.SetLeft(ghost,icon.Position.X);Canvas.SetTop(ghost,icon.Position.Y);overlay.Children.Add(ghost);pending++;
   var duration=TimeSpan.FromMilliseconds(220);var ease=new CubicEase {EasingMode=EasingMode.EaseIn};
   scale.BeginAnimation(ScaleTransform.ScaleXProperty,new DoubleAnimation(1,.65,duration){EasingFunction=ease});
   scale.BeginAnimation(ScaleTransform.ScaleYProperty,new DoubleAnimation(1,.65,duration){EasingFunction=ease});
   shift.BeginAnimation(TranslateTransform.YProperty,new DoubleAnimation(0,7,duration){EasingFunction=ease});
   var fade=new DoubleAnimation(1,0,duration){EasingFunction=ease};
   fade.Completed+=(_,_)=>{overlay.Children.Remove(ghost);if(--pending==0)DockLayout.Children.Remove(overlay);};
   ghost.BeginAnimation(OpacityProperty,fade);
  }
 }
 object FolderIcon(DockItem folder) {
  var border=new Border {Width=34,Height=34,CornerRadius=new CornerRadius(8),Background=new SolidColorBrush(Dark?Color.FromArgb(30,255,255,255):Color.FromArgb(96,255,255,255)),BorderBrush=GlassEdge(),BorderThickness=new Thickness(1)};var grid=new UniformGrid {Rows=3,Columns=3,Margin=new Thickness(2)};NormalizeSlots(folder);var preview=folder.Children!.Where(x=>x.Slot>=0&&x.Slot<9).ToDictionary(x=>x.Slot);for(int index=0;index<9;index++){var tile=new Border {CornerRadius=new CornerRadius(2),Margin=new Thickness(.6),Background=new SolidColorBrush(Color.FromArgb(24,255,255,255))};if(preview.TryGetValue(index,out var child)){var icon=(FrameworkElement)IconFor(child);tile.Child=new Viewbox {Child=icon,Stretch=Stretch.Uniform};}grid.Children.Add(tile);}border.Child=grid;return border;
 }
 int folderPage;
 Point folderAnchorScreen;
 DateTime lastFolderPageTurn;
 HashSet<DockItem> knownFolderChildren=new();

 int FirstFreeSlot(DockItem folder) {
  NormalizeSlots(folder);
  var used=folder.Children!.Where(x=>x.Slot>=0).Select(x=>x.Slot).ToHashSet();
  int slot=0;while(used.Contains(slot))slot++;return slot;
 }
 void NormalizeSlots(DockItem folder) {
  // Slots are absolute across pages: 0..8 is page one, 9..17 page two, etc.
  // Reserve all valid positions first so importing new apps cannot displace saved ones.
  folder.GridSize=3;folder.IconSize=Math.Clamp(folder.IconSize,24,56);
  var reserved=folder.Children!.Where(x=>x.Slot>=0).Select(x=>x.Slot).ToHashSet();
  var seen=new HashSet<int>();
  foreach(var child in folder.Children!) {
   if(child.Slot>=0&&seen.Add(child.Slot))continue;
   int free=0;while(reserved.Contains(free))free++;
   child.Slot=free;reserved.Add(free);seen.Add(free);
  }
 }
 int FolderPageCount(DockItem folder) {
  var maximum=folder.Children!.Select(x=>x.Slot).DefaultIfEmpty(-1).Max();
  return Math.Max(1,Math.Max((folder.Children!.Count+8)/9,(maximum+9)/9));
 }
 void ChangeFolderPage(int page) {
  if(openedFolder is null)return;
  var next=Math.Clamp(page,0,FolderPageCount(openedFolder)-1);
  if(next==folderPage)return;
  folderPage=next;lastFolderPageTurn=DateTime.UtcNow;BuildFolderGrid();
 }
 void OpenFolderGrid(DockItem folder,Button anchor) {
  // Un second clic sur le dossier déjà ouvert le referme.
  if(ReferenceEquals(openedFolder,folder)&&folderWindow?.IsVisible==true){folderWindow.Close();return;}
  // Le clic a parfois déjà refermé le dossier (il perd le focus) juste avant d'arriver ici : ne pas le rouvrir aussitôt.
  if(ReferenceEquals(folderJustClosed,folder)&&Environment.TickCount64-folderClosedAt<400){folderJustClosed=null;return;}
  folderWindow?.Close();openedFolder=folder;folderPage=0;NormalizeSlots(folder);
  ToolTipService.SetIsEnabled(anchor,false);
  if(anchor.ToolTip is ToolTip tip)tip.IsOpen=false;
  var dpi=DpiScale();folderAnchorScreen=new Point((Left+Width/2)*dpi,Top*dpi);
  if(anchor.IsLoaded)try {folderAnchorScreen=anchor.PointToScreen(new Point(anchor.ActualWidth/2,0));}catch(InvalidOperationException){}
  // Retain the clicked button until WPF completes its mouse-up routing.
  // Re-rendering here steals activation back from the newly opened folder.
  knownFolderChildren=folder.Children!.ToHashSet();
  var window=new Window {Title=folder.Name,Width=280,Topmost=true,ShowInTaskbar=false,WindowStartupLocation=WindowStartupLocation.Manual,SizeToContent=SizeToContent.Height,MaxWidth=SystemParameters.PrimaryScreenWidth-24,MaxHeight=SystemParameters.PrimaryScreenHeight-24};
  folderWindow=window;ApplyWindowTheme(window);
  window.Closed+=(_,_)=>{ToolTipService.SetIsEnabled(anchor,true);folderJustClosed=folder;folderClosedAt=Environment.TickCount64;if(folderWindow==window){folderWindow=null;openedFolder=null;knownFolderChildren.Clear();}};
  // Fermeture animée : le dossier s'efface en glissant un peu vers la barre (verre et flou ensemble), puis se ferme vraiment.
  bool closing=false,faded=false;
  window.Closing+=(_,e)=> {
   if(faded||!window.IsVisible||!glassFrames.TryGetValue(window,out var frame)){closing=true;return;}
   e.Cancel=true;
   if(closing)return;
   closing=true;
   // Pour le reste du dock, le dossier est fermé dès maintenant.
   ToolTipService.SetIsEnabled(anchor,true);folderJustClosed=folder;folderClosedAt=Environment.TickCount64;
   if(folderWindow==window){folderWindow=null;openedFolder=null;knownFolderChildren.Clear();}
   var shell=frame.Shell;shell.IsHitTestVisible=false;
   var slide=new TranslateTransform();shell.RenderTransform=slide;
   blurBackdrops.TryGetValue(shell,out var backdrop);
   var started=Environment.TickCount64;EventHandler? step=null;
   step=(_,_)=> {
    var progress=Math.Min(1,(Environment.TickCount64-started)/150.0);var eased=progress*progress;
    shell.Opacity=1-eased;slide.Y=10*eased;backdrop?.Fade((float)(1-eased));
    if(progress<1)return;
    CompositionTarget.Rendering-=step;faded=true;backdrop?.Fade(1);
    try {window.Close();}catch(InvalidOperationException){}
   };
   CompositionTarget.Rendering+=step;
  };
  window.Deactivated+=(_,_)=>{if(!closing&&!dragging)window.Close();};
  window.SizeChanged+=(_,_)=>PositionFolderPopup();window.Loaded+=(_,_)=>PositionFolderPopup();
  window.KeyDown+=(_,e)=>{if(e.Key==System.Windows.Input.Key.Left||e.Key==System.Windows.Input.Key.Right){ChangeFolderPage(folderPage+(e.Key==System.Windows.Input.Key.Left?-1:1));e.Handled=true;}};
  BuildFolderGrid();EnableFolderTitleRename(window,folder);MeasurePanelBeforeShow(window);PositionFolderPopup();window.Show();
 }
 DockItem? folderJustClosed;long folderClosedAt;
 void PositionFolderPopup() {
 if(folderWindow is null||openedFolder is null)return;
  var anchor=ItemsPanel.Children.OfType<Button>().FirstOrDefault(x=>ReferenceEquals(x.Tag,openedFolder)&&x.IsLoaded);
  if(anchor is not null)try {folderAnchorScreen=anchor.PointToScreen(new Point(anchor.ActualWidth/2,0));}catch(InvalidOperationException){}
  var dpi=DpiScale();var screen=ScreenBounds();var width=folderWindow.ActualWidth>0?folderWindow.ActualWidth:folderWindow.Width;var height=folderWindow.ActualHeight>0?folderWindow.ActualHeight:(double.IsNaN(folderWindow.Height)?290:folderWindow.Height);
  var minimumLeft=screen.Left/dpi+6;var maximumLeft=Math.Max(minimumLeft,screen.Right/dpi-width-6);
  var minimumTop=screen.Top/dpi+6;var maximumTop=Math.Max(minimumTop,screen.Bottom/dpi-height-6);
  folderWindow.Left=Math.Clamp(folderAnchorScreen.X/dpi-width/2,minimumLeft,maximumLeft);
  folderWindow.Top=Math.Clamp(Math.Min(folderAnchorScreen.Y/dpi-8,PanelBottom)-height,minimumTop,maximumTop);
 }
 void BuildFolderGrid() {
  if(folderWindow is null||openedFolder is null)return;
  folderIndicatorButtons.Clear();
  var folder=openedFolder;var oldSlots=folder.Children!.Select(x=>x.Slot).ToArray();var oldGrid=folder.GridSize;NormalizeSlots(folder);
  if(oldGrid!=folder.GridSize||!oldSlots.SequenceEqual(folder.Children!.Select(x=>x.Slot)))Save();
  var added=folder.Children!.Where(x=>!knownFolderChildren.Contains(x)).ToList();
  if(added.Count>0)folderPage=added[0].Slot/9;
  knownFolderChildren=folder.Children!.ToHashSet();
  var pages=FolderPageCount(folder);folderPage=Math.Clamp(folderPage,0,pages-1);
  var outer=new StackPanel {Margin=new Thickness(12,12,12,8)};SetGlassWindowBody(folderWindow,outer);
  var grid=new UniformGrid {Rows=3,Columns=3,AllowDrop=true,Width=228,Height=228,HorizontalAlignment=HorizontalAlignment.Center};outer.Children.Add(grid);
  grid.MouseWheel+=(_,e)=>{ChangeFolderPage(folderPage+(e.Delta<0?1:-1));e.Handled=true;};
  for(int index=0;index<9;index++) {
   int slot=folderPage*9+index;
   var cell=new Border {Margin=new Thickness(3),CornerRadius=new CornerRadius(12),Background=new SolidColorBrush(Dark?Color.FromArgb(18,200,225,255):Color.FromArgb(95,255,255,255)),AllowDrop=true};grid.Children.Add(cell);
   var child=folder.Children!.FirstOrDefault(x=>x.Slot==slot);
   if(child is not null) {
    var icon=(FrameworkElement)IconFor(child);icon.Width=Math.Min(40,folder.IconSize);icon.Height=Math.Min(40,folder.IconSize);icon.HorizontalAlignment=HorizontalAlignment.Center;icon.VerticalAlignment=VerticalAlignment.Center;
    // Icône + nom centrés dans la case ; le trait « ouvert » est posé en bas de la case sans décaler le reste.
    var label=new StackPanel {VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center};label.Children.Add(icon);
    label.Children.Add(new TextBlock {Text=child.Name,FontSize=9,Foreground=Ink,TextAlignment=TextAlignment.Center,TextWrapping=TextWrapping.Wrap,TextTrimming=TextTrimming.CharacterEllipsis,MaxHeight=23,MaxWidth=64,HorizontalAlignment=HorizontalAlignment.Center,Margin=new Thickness(0,3,0,0)});
    var content=new Grid {Width=68,Height=68};content.Children.Add(label);
    content.Children.Add(new Border {Tag="indicator",Height=3,Width=18,CornerRadius=new CornerRadius(2),Margin=new Thickness(0,0,0,1),HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Bottom,Visibility=Visibility.Hidden});
    var button=new Button {Tag=child,Content=content,Background=Brushes.Transparent,BorderThickness=new Thickness(0),Padding=new Thickness(0),HorizontalContentAlignment=HorizontalAlignment.Center,VerticalContentAlignment=VerticalAlignment.Center,ToolTip=child.Name};
    button.Click+=(_,_)=>Launch(child);WireDrag(button,child);button.ContextMenu=BuildAppMenu(child);cell.Child=button;
    folderIndicatorButtons.Add(button);
   }
  }
  grid.Background=Brushes.Transparent;
  int? previewSlot=null;
  DockItem? previewSource=null;
  void HandleFolderDrag(DragEventArgs e,bool drop) {
   if(e.Data.GetData(typeof(DockItem)) is not DockItem {Children:null} source)return;
   var point=e.GetPosition(grid);
   var column=Math.Clamp((int)(point.X/(grid.ActualWidth/3)),0,2);
   var row=Math.Clamp((int)(point.Y/(grid.ActualHeight/3)),0,2);
   var index=row*3+column;
   var slot=folderPage*9+index;
   if(drop) {
    PlaceInSlot(source,folder,ReferenceEquals(source,previewSource)?previewSlot??slot:slot);
    BuildFolderGrid();
   } else {
    previewSource=source;
    previewSlot=slot;
    var sourceIndex=folder.Children!.Contains(source)?source.Slot-folderPage*9:-1;
    var occupant=((Border)grid.Children[index]).Child as FrameworkElement;
    var samePage=sourceIndex is >=0 and <9&&sourceIndex!=index;
    var offset=new Point((sourceIndex%3-column)*grid.ActualWidth/3,(sourceIndex/3-row)*grid.ActualHeight/3);
    var draggedButton=samePage?((Border)grid.Children[sourceIndex]).Child as FrameworkElement:null;
    PreviewFolderSwap(draggedButton,samePage?occupant:null,samePage?offset:default);
   }
   e.Effects=DragDropEffects.Move;
   e.Handled=true;
  }
  grid.PreviewDragOver+=(_,e)=>HandleFolderDrag(e,false);
  grid.PreviewDrop+=(_,e)=>HandleFolderDrag(e,true);
  grid.DragLeave+=(_,e)=>{
   if(new Rect(grid.RenderSize).Contains(e.GetPosition(grid)))return;
   previewSlot=null;
   previewSource=null;
  };
  var dots=new StackPanel {Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center};
  var dotsScroll=new ScrollViewer {Content=dots,HorizontalContentAlignment=HorizontalAlignment.Center,HorizontalScrollBarVisibility=ScrollBarVisibility.Hidden,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled,MaxWidth=216,Margin=new Thickness(0,4,0,0)};outer.Children.Add(dotsScroll);
  void PageDrag(Button button,Func<int> destination) {
   button.AllowDrop=true;button.PreviewDragOver+=(_,e)=>{var valid=e.Data.GetData(typeof(DockItem)) is DockItem item&&item.Children is null;e.Effects=valid?DragDropEffects.Move:DragDropEffects.None;if(valid&&DateTime.UtcNow-lastFolderPageTurn>TimeSpan.FromMilliseconds(650))ChangeFolderPage(destination());e.Handled=true;};
  }
  for(int index=0;index<pages;index++) {
   int page=index;var dot=new Border {Width=page==folderPage?7:5,Height=page==folderPage?7:5,CornerRadius=new CornerRadius(4),Background=new SolidColorBrush(page==folderPage?(Dark?Color.FromRgb(126,184,255):Color.FromRgb(16,102,213)):(Dark?Color.FromRgb(86,96,110):Color.FromRgb(164,175,189)))};
   var button=new Button {Content=dot,Width=18,Height=20,Padding=new Thickness(0),BorderThickness=new Thickness(0),Background=Brushes.Transparent,ToolTip=$"Page {page+1}"};dots.Children.Add(button);button.Click+=(_,_)=>ChangeFolderPage(page);PageDrag(button,()=>page);
  }
  UseCompactGlassFrame(folderWindow);PositionFolderPopup();
  UpdateAppIndicators();
  grid.BeginAnimation(OpacityProperty,new DoubleAnimation(.45,1,TimeSpan.FromMilliseconds(150)));
 }
 void PlaceInSlot(DockItem source,DockItem folder,int slot) {
  if(slot<0||source.Children is not null)return;
  NormalizeSlots(folder);var occupant=folder.Children!.FirstOrDefault(x=>x.Slot==slot);
  if(ReferenceEquals(occupant,source))return;
  var fromSlot=folder.Children!.Contains(source)?source.Slot:-1;
  var previousFolder=FindParentFolder(source);
  RemoveFromContainers(source,items);
  if(occupant is not null)occupant.Slot=fromSlot>=0?fromSlot:FirstFreeSlot(folder);
  source.Slot=slot;folder.Children!.Add(source);
  if(previousFolder is not null&&!ReferenceEquals(previousFolder,folder))DissolveSmallFolder(previousFolder);
  if(ReferenceEquals(openedFolder,folder))folderPage=slot/9;
  Save();
 }
 readonly Dictionary<IntPtr,Native.RECT> taskbarRects=new();
 Native.WinEventProc? showCallback;IntPtr showHook;
 void InitializeTaskbarGuard() {showCallback=(_,eventId,handle,objectId,childId,thread,time)=>{if(replacing&&objectId==0&&IsTaskbar(handle))SuppressTaskbarWindow(handle);};showHook=Native.SetWinEventHook(0x8002,0x8002,IntPtr.Zero,showCallback,0,0,0);Closed+=(_,_)=>{if(showHook!=IntPtr.Zero)Native.UnhookWinEvent(showHook);};}
 bool IsTaskbar(IntPtr handle) {var cls=new System.Text.StringBuilder(256);Native.GetClassName(handle,cls,256);return cls.ToString() is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd";}
 void SuppressTaskbarWindow(IntPtr handle) {if(NativeTray.IsTransparentTaskbar(handle))return;if(!taskbarRects.ContainsKey(handle)){Native.GetWindowRect(handle,out var rect);taskbarRects[handle]=rect;}
  // Ces appels vont vers l'Explorateur Windows. S'il est occupé ou figé, un appel direct figeait le dock avec lui :
  // on ne change l'état que s'il est différent, et le déplacement/masquage est envoyé sans attendre la réponse.
  var enable=calendarBusy||systemFlyoutAccessInProgress;if(Native.IsWindowEnabled(handle)!=enable)Native.EnableWindow(handle,enable);
  if(Native.IsWindowVisible(handle)) {Native.SetWindowPos(handle,IntPtr.Zero,0,ScreenBounds().Bottom+200,0,0,0x4015);Native.ShowWindowAsync(handle,0);}}
 void SuppressTaskbar() {Native.EnumWindows((handle,_)=>{if(IsTaskbar(handle))SuppressTaskbarWindow(handle);return true;},IntPtr.Zero);}
 void RestoreTaskbar() {foreach(var (handle,rect) in taskbarRects){if(!IsTaskbar(handle))continue;Native.EnableWindow(handle,true);Native.SetWindowPos(handle,IntPtr.Zero,rect.Left,rect.Top,rect.Right-rect.Left,rect.Bottom-rect.Top,0x14);Native.ShowWindow(handle,8);}taskbarRects.Clear();}
 void OpenOverflowLegacy(object sender,RoutedEventArgs e) {var handle=Native.FindWindow("TopLevelWindowForOverflowXamlIsland",null);if(handle==IntPtr.Zero)handle=Native.FindWindow("NotifyIconOverflowWindow",null);if(handle!=IntPtr.Zero){Native.SetWindowPos(handle,(IntPtr)(-1),(int)((Left+Width-350)*DpiScale()),(int)((Top-240)*DpiScale()),0,0,0x51);Native.ShowWindow(handle,5);Native.SetForegroundWindow(handle);return;}var menu=new ContextMenu();StyleDockMenu(menu);foreach(var app in FindWindows()){var entry=new MenuItem {Header=app.Name,Icon=WindowIcon(app)};entry.Click+=(_,_)=>Activate(app.Handle);menu.Items.Add(entry);}if(menu.Items.Count==0)menu.Items.Add(new MenuItem {Header="Aucune fenêtre ouverte",IsEnabled=false});menu.IsOpen=true;}
 void UpdateSystemGroup() {
  UpdateStatusIcons();UpdateKeyboardLanguage();
  if(!Native.GetSystemPowerStatus(out var status)||!SystemStatus.HasBattery(status.BatteryFlag)) {
   BatteryStatusGroup.Visibility=Visibility.Collapsed;return;
  }
  BatteryStatusGroup.Visibility=Visibility.Visible;
  var icon=BatteryIcons.Get(status.BatteryLifePercent,status.ACLineStatus==1,Ink.Color);
  if(!ReferenceEquals(BatteryStatusGroup.Source,icon))BatteryStatusGroup.Source=icon;
  BatteryText.Text=status.BatteryLifePercent==255?"Batterie":$"{status.BatteryLifePercent}%";
  BatteryStatusGroup.ToolTip=BatteryText.Text;
 }

}
