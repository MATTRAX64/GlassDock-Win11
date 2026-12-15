using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;

namespace GlassDock;

public partial class MainWindow {
 readonly Dictionary<Window,GlassFrameState> glassFrames=new();

 sealed class GlassFrameState {
  public required Grid Root;
  public required Grid Face;
  public required Border Shell;
  public required Border Rim;
  public required Border Glint;
  public required Border Separator;
  public required ContentControl Body;
  public required TextBlock Title;
  public required TextBlock Eyebrow;
  public required Grid Header;
  public required Button Close;
  public required ResourceDictionary Styles;
  public double ClipRadius=22;
  public bool Compact;
  public Border? CaptionPill;
 }

 // Call after assigning the window's content, before its first Show/ShowDialog.
 // On folder rebuilds the same chrome is retained and only its body is replaced.
 void ApplyGlassFrame(Window window) {
  if(glassFrames.TryGetValue(window,out var existing)) {
   if(!ReferenceEquals(window.Content,existing.Root)) {
    var content=window.Content;
    window.Content=null;
    existing.Body.Content=PrepareGlassContent(window,content);
    window.Content=existing.Root;
   }
   RefreshGlassFrameTheme(window);
   return;
  }

  var original=window.Content;
  window.Content=null;
  // AllowsTransparency cannot be changed once the native window has been created.
  if(new WindowInteropHelper(window).Handle==IntPtr.Zero) {
   window.WindowStyle=WindowStyle.None;
   window.AllowsTransparency=true;
  }
  window.Background=Brushes.Transparent;
  window.ResizeMode=ResizeMode.NoResize;
  window.ShowInTaskbar=false;
  window.UseLayoutRounding=true;
  window.SnapsToDevicePixels=true;
  window.MaxHeight=Math.Min(window.MaxHeight,SystemParameters.WorkArea.Height-32);
  window.MaxWidth=Math.Min(window.MaxWidth,SystemParameters.WorkArea.Width-32);

  var root=new Grid {Margin=new Thickness(12),Background=Brushes.Transparent};
  var face=new Grid();
  face.RowDefinitions.Add(new RowDefinition {Height=GridLength.Auto});
  face.RowDefinitions.Add(new RowDefinition {Height=new GridLength(1,GridUnitType.Star)});
  var shell=new Border {
   CornerRadius=new CornerRadius(24),BorderThickness=new Thickness(1),Padding=new Thickness(1),Child=face,
   Effect=new DropShadowEffect {Color=Colors.Black,BlurRadius=26,ShadowDepth=9,Opacity=.28}
  };
  root.Children.Add(shell);
  var glint=new Border {CornerRadius=new CornerRadius(24),IsHitTestVisible=false};
  root.Children.Add(glint);
  var rim=new Border {CornerRadius=new CornerRadius(23),BorderThickness=new Thickness(1),Margin=new Thickness(1),IsHitTestVisible=false};
  root.Children.Add(rim);

  var header=new Grid {Margin=new Thickness(22,15,14,14),Background=Brushes.Transparent};
  header.ColumnDefinitions.Add(new ColumnDefinition {Width=new GridLength(1,GridUnitType.Star)});
  header.ColumnDefinitions.Add(new ColumnDefinition {Width=GridLength.Auto});
  var eyebrow=new TextBlock {Text="GLASSDOCK",Visibility=Visibility.Collapsed};
  var title=new TextBlock {Text=GlassCaption(window),FontSize=21,FontWeight=FontWeights.SemiBold,VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis};
  header.Children.Add(title);
  var close=new Button {Width=32,Height=32,Padding=new Thickness(0),Background=Brushes.Transparent,ToolTip="Fermer",Focusable=false};
  close.Content=new System.Windows.Shapes.Path {Data=Geometry.Parse("M2,2 L10,10 M10,2 L2,10"),StrokeThickness=1.5,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,Width=12,Height=12,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
  ((System.Windows.Shapes.Path)close.Content).SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty,"Ink");
  close.Click+=(_,_)=>window.Close();Grid.SetColumn(close,1);header.Children.Add(close);face.Children.Add(header);
  header.MouseLeftButtonDown+=(_,e)=> {
   if(glassFrames.TryGetValue(window,out var frame)&&frame.Compact)return;
   if(IsGlassControl(e.OriginalSource as DependencyObject))return;
   if(e.ButtonState==MouseButtonState.Pressed){BeginGlassDrag(window,header);e.Handled=true;}
  };
  var separator=new Border {Height=1,VerticalAlignment=VerticalAlignment.Bottom,IsHitTestVisible=false};
  face.Children.Add(separator);
  var body=new ContentControl {Content=PrepareGlassContent(window,original),HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch};
  Grid.SetRow(body,1);face.Children.Add(body);
  var styles=CreateGlassControlStyles();
  var state=new GlassFrameState {Root=root,Face=face,Shell=shell,Rim=rim,Glint=glint,Separator=separator,Body=body,Title=title,Eyebrow=eyebrow,Header=header,Close=close,Styles=styles};
  glassFrames.Add(window,state);
  window.Content=root;
  window.Loaded+=async (_,_)=>{RefreshFrameBlur(window);await System.Threading.Tasks.Task.Delay(230);RefreshFrameBlur(window);};shell.SizeChanged+=(_,_)=>RefreshFrameBlur(window);
  face.SizeChanged+=(_,_)=>face.Clip=new RectangleGeometry(new Rect(0,0,Math.Max(0,face.ActualWidth),Math.Max(0,face.ActualHeight)),state.ClipRadius,state.ClipRadius);
  window.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Escape){window.Close();e.Handled=true;}};
  window.Closed+=(_,_)=>glassFrames.Remove(window);
  window.Loaded+=(_,_)=> {
   root.RenderTransformOrigin=new Point(.5,.5);
   var scale=new ScaleTransform(1,1);var shift=new TranslateTransform();var transform=new TransformGroup();transform.Children.Add(scale);transform.Children.Add(shift);root.RenderTransform=transform;
   var ease=new CubicEase {EasingMode=EasingMode.EaseOut};var duration=TimeSpan.FromMilliseconds(180);
   scale.BeginAnimation(ScaleTransform.ScaleXProperty,new DoubleAnimation(.985,1,duration){EasingFunction=ease});
   scale.BeginAnimation(ScaleTransform.ScaleYProperty,new DoubleAnimation(.985,1,duration){EasingFunction=ease});
   shift.BeginAnimation(TranslateTransform.YProperty,new DoubleAnimation(6,0,duration){EasingFunction=ease});
  };
  RefreshGlassFrameTheme(window);
 }

 void ReframeGlassWindow(Window window)=>ApplyGlassFrame(window);

 void RefreshFrameBlur(Window window) {
  if(!window.IsLoaded||!glassFrames.TryGetValue(window,out var state))return;
  ApplyLiveBlur(window,state.Shell);
  if(state.CaptionPill is not null)ApplyLiveBlur(window,state.CaptionPill);
 }

 // Flou réel de ce qui se trouve derrière un verre. C'est Windows (la carte graphique) qui le calcule : il suit les
 // fenêtres et les animations derrière, sans rien coûter au dock. Windows ne sait flouter qu'une fenêtre entière,
 // donc une petite fenêtre vide, de la taille du verre, est glissée juste derrière et le suit.
 readonly Dictionary<FrameworkElement,BlurBackdrop> blurBackdrops=new();
 readonly Dictionary<FrameworkElement,(int,int,int,int,int,IntPtr)> blurPlaces=new();
 readonly Stack<BlurBackdrop> spareBackdrops=new();
 readonly HashSet<FrameworkElement> blurHooked=new(),popupGlasses=new();
 System.Windows.Threading.DispatcherTimer? popupBlurTimer,blurCareTimer;
 // Verres qui prennent la forme de la pastille de nom d'un dossier (bulle du clic droit, infobulles).
 readonly HashSet<FrameworkElement> pillGlasses=new();
 readonly System.Runtime.CompilerServices.ConditionalWeakTable<ToolTip,object> glassToolTips=new();
 // Infobulle (nom d'une appli au survol) : même verre que le reste (teinte réglable, flou, contour, arrondi).
 internal void StyleDockToolTip(ToolTip tip) {
  tip.Background=GlassTint();tip.BorderBrush=GlassEdge();tip.Foreground=Ink;
  if(glassToolTips.TryGetValue(tip,out _))return;
  glassToolTips.Add(tip,tip);
  tip.Opened+=(_,_)=>Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded,new Action(()=> {
   if(!tip.IsOpen||VisualTreeHelper.GetChildrenCount(tip)==0||VisualTreeHelper.GetChild(tip,0) is not FrameworkElement face)return;
   pillGlasses.Add(face);BlurWhenShown(face);
  }));
 }
 int blurGeneration=-1;

 // L'arrondi choisi dans les réglages, appliqué à chaque verre (barre, dossiers, fenêtres, menus, aperçus).
 void ApplyGlassShape(FrameworkElement glass) {
  if(glass is not Border face)return;
  var radius=GlassRadius;
  var frame=glassFrames.Values.FirstOrDefault(state=>ReferenceEquals(state.Shell,glass)||ReferenceEquals(state.CaptionPill,glass));
  if((frame is not null&&ReferenceEquals(frame.CaptionPill,glass))||pillGlasses.Contains(glass))radius=Math.Min(radius,9);
  if(Math.Abs(face.CornerRadius.TopLeft-radius)>.05)face.CornerRadius=new CornerRadius(radius);
  if(frame is not null&&ReferenceEquals(frame.Shell,glass)) {
   frame.Rim.CornerRadius=new CornerRadius(Math.Max(0,radius-1));frame.Glint.CornerRadius=new CornerRadius(radius);
   var clip=Math.Max(0,radius-2);
   if(Math.Abs(frame.ClipRadius-clip)>.05||frame.Face.Clip is null){frame.ClipRadius=clip;frame.Face.Clip=new RectangleGeometry(new Rect(0,0,Math.Max(0,frame.Face.ActualWidth),Math.Max(0,frame.Face.ActualHeight)),clip,clip);}
  }
 }

 void PlaceBlur(IntPtr owner,FrameworkElement glass,bool visible) {
  ApplyGlassShape(glass);
  if(!LiveBlur){var tracked=popupGlasses.Contains(glass);DropBlur(glass);if(tracked)popupGlasses.Add(glass);return;}
  if(owner==IntPtr.Zero)return;
  // Le flou maison lit l'écran du dock ; sans lui (machine incompatible) le verre reste simplement transparent.
  var compositor=BlurBackdrop.Compositor();
  if(compositor is null||!ScreenBlur.Ensure(new WindowInteropHelper(this).Handle,compositor)){DropBlur(glass);return;}
  if(blurGeneration!=ScreenBlur.Generation){blurGeneration=ScreenBlur.Generation;blurPlaces.Clear();}
  ScreenBlur.Exclude(owner);
  if(blurCareTimer is null) {
   // Toute fenêtre du dock (menus, infobulles, aperçus) est retirée de la lecture d'écran ; si l'écran change de taille, on repart.
   blurCareTimer=new System.Windows.Threading.DispatcherTimer {Interval=TimeSpan.FromMilliseconds(300)};
   blurCareTimer.Tick+=(_,_)=> {
    if(!LiveBlur){blurCareTimer.Stop();return;}
    ScreenBlur.Care();
    ScreenBlur.ExcludeDockWindows();
    if(ScreenBlur.Stale)ApplyBlurMode();
   };
  }
  if(!blurCareTimer.IsEnabled){ScreenBlur.ExcludeDockWindows();blurCareTimer.Start();}
  if(!blurBackdrops.TryGetValue(glass,out var backdrop)) {
   if(!visible)return;
   if(!spareBackdrops.TryPop(out backdrop)){backdrop=BlurBackdrop.Create();if(backdrop is null)return;}
   blurBackdrops[glass]=backdrop;
  }
  if(!visible||!glass.IsVisible||glass.ActualWidth<8||glass.ActualHeight<8){if(blurPlaces.Remove(glass))BlurNative.Place(backdrop.Handle,owner,0,0,0,0,false);return;}
  try {
   var topLeft=glass.PointToScreen(new Point(0,0));var bottomRight=glass.PointToScreen(new Point(glass.ActualWidth,glass.ActualHeight));
   var pixelsPerUnit=(bottomRight.X-topLeft.X)/glass.ActualWidth;
   // Le flou est découpé à la forme exacte du verre, 1 px en retrait pour rester sous son contour.
   const int inset=1;
   int left=(int)Math.Round(topLeft.X)+inset,top=(int)Math.Round(topLeft.Y)+inset,width=(int)Math.Round(bottomRight.X-topLeft.X)-inset*2,height=(int)Math.Round(bottomRight.Y-topLeft.Y)-inset*2;
   var corner=(int)Math.Round(Math.Max(0,(glass is Border face?face.CornerRadius.TopLeft:0)*pixelsPerUnit-inset));
   var place=(left,top,width,height,corner,owner);
   if(blurPlaces.TryGetValue(glass,out var last)&&last==place)return;
   blurPlaces[glass]=place;
   if(width>4&&height>4)backdrop.Sync(left,top,width,height,corner,BlurStrength);
   BlurNative.Place(backdrop.Handle,owner,left,top,width,height,width>4&&height>4);
   ShareBlurRegions();
  }catch(InvalidOperationException){}
 }

 // Réglage « visible sur les captures et partages d'écran ».
 async void ShowInCaptures(bool shown) {
  preferences.ShowInCaptures=shown;SavePreferences();
  ScreenBlur.Shown=shown;
  ScreenBlur.Stop(true);
  ScreenBlur.ExcludeDockWindows();
  // Au retour : laisser Windows retirer la barre de l'image avant de recommencer à lire l'écran.
  if(!shown)await System.Threading.Tasks.Task.Delay(80);
  ApplyBlurMode();
  if(!shown){await System.Threading.Tasks.Task.Delay(400);ScreenBlur.Refresh();}
 }
 void ShareBlurRegions()=>ScreenBlur.SetRegions(blurPlaces.Values.Select(place=>(place.Item1,place.Item2,place.Item3,place.Item4)),(int)BlurPixels+2);

 // La fenêtre de fond est cachée et gardée pour le prochain verre (en créer une à chaque menu serait lent).
 void DropBlur(FrameworkElement glass) {
  popupGlasses.Remove(glass);if(blurPlaces.Remove(glass))ShareBlurRegions();
  if(!blurBackdrops.Remove(glass,out var backdrop))return;
  BlurNative.Place(backdrop.Handle,IntPtr.Zero,0,0,0,0,false);
  if(spareBackdrops.Count<4)spareBackdrops.Push(backdrop);else backdrop.Close();
 }

 // Une fenêtre du dock (réglages, dossier) ne sort jamais de l'écran : son verre reste dans le cadre de Windows,
 // tous écrans confondus (elle peut passer d'un écran à l'autre).
 bool keepingOnScreen;
 (double Left,double Top) OnScreen(Window window,FrameworkElement glass,double left,double top) {
  var origin=glass.TranslatePoint(new Point(0,0),window);
  double minLeft=SystemParameters.VirtualScreenLeft-origin.X,minTop=SystemParameters.VirtualScreenTop-origin.Y;
  double maxLeft=SystemParameters.VirtualScreenLeft+SystemParameters.VirtualScreenWidth-origin.X-glass.ActualWidth,maxTop=SystemParameters.VirtualScreenTop+SystemParameters.VirtualScreenHeight-origin.Y-glass.ActualHeight;
  return (Math.Max(minLeft,Math.Min(left,maxLeft)),Math.Max(minTop,Math.Min(top,maxTop)));
 }
 void KeepOnScreen(Window window,FrameworkElement glass) {
  if(keepingOnScreen||!window.IsLoaded||window.WindowState!=WindowState.Normal||glass.ActualWidth<8||!glass.IsDescendantOf(window))return;
  var (left,top)=OnScreen(window,glass,window.Left,window.Top);
  if(Math.Abs(left-window.Left)<.5&&Math.Abs(top-window.Top)<.5)return;
  keepingOnScreen=true;
  try {window.Left=left;window.Top=top;}finally {keepingOnScreen=false;}
 }
 // Déplacement maison d'une fenêtre du dock : elle glisse vers la souris au lieu de sauter, s'arrête en douceur au
 // bord de l'écran, et son flou suit à chaque image.
 void BeginGlassDrag(Window window,UIElement handle) {
  if(!Native.GetCursorPos(out var start)||!glassFrames.TryGetValue(window,out var frame))return;
  double scale=DpiScale(),startLeft=window.Left,startTop=window.Top;
  handle.CaptureMouse();
  EventHandler? step=null;
  step=(_,_)=> {
   if(Mouse.LeftButton!=MouseButtonState.Pressed||!window.IsVisible||!Native.GetCursorPos(out var now)){CompositionTarget.Rendering-=step;handle.ReleaseMouseCapture();return;}
   var (left,top)=OnScreen(window,frame.Shell,startLeft+(now.X-start.X)/scale,startTop+(now.Y-start.Y)/scale);
   double nextLeft=window.Left+(left-window.Left)*.4,nextTop=window.Top+(top-window.Top)*.4;
   if(Math.Abs(left-nextLeft)<.6)nextLeft=left;if(Math.Abs(top-nextTop)<.6)nextTop=top;
   if(nextLeft!=window.Left)window.Left=nextLeft;if(nextTop!=window.Top)window.Top=nextTop;
  };
  CompositionTarget.Rendering+=step;
 }

 // Verre d'une vraie fenêtre (barre, dossier, réglages).
 void ApplyLiveBlur(Window window,FrameworkElement glass) {
  if(blurHooked.Add(glass)) {
   window.LocationChanged+=(_,_)=>{if(!ReferenceEquals(window,this))KeepOnScreen(window,glass);ApplyLiveBlur(window,glass);};
   window.SizeChanged+=(_,_)=>{if(!ReferenceEquals(window,this))KeepOnScreen(window,glass);};
   window.IsVisibleChanged+=(_,_)=>ApplyLiveBlur(window,glass);
   window.Closed+=(_,_)=>{DropBlur(glass);blurHooked.Remove(glass);};
  }
  PlaceBlur(new WindowInteropHelper(window).Handle,glass,window.IsVisible);
 }

 // Verre d'un élément flottant (menu, icônes masquées, aperçus) : suivi tant qu'il est affiché.
 void BlurWhenShown(FrameworkElement glass) {
  void Track() {
   popupGlasses.Add(glass);
   popupBlurTimer??=NewPopupBlurTimer();
   popupBlurTimer.Start();
   Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ContextIdle,new Action(SyncPopupBlur));
  }
  if(blurHooked.Add(glass)){glass.Loaded+=(_,_)=>Track();glass.Unloaded+=(_,_)=>DropBlur(glass);}
  if(glass.IsLoaded)Track();
  if(pillGlasses.Count>64)pillGlasses.RemoveWhere(old=>!old.IsLoaded);
 }
 System.Windows.Threading.DispatcherTimer NewPopupBlurTimer() {
  var timer=new System.Windows.Threading.DispatcherTimer {Interval=TimeSpan.FromMilliseconds(50)};
  timer.Tick+=(_,_)=>SyncPopupBlur();
  return timer;
 }
 void SyncPopupBlur() {
  foreach(var glass in popupGlasses.ToList()) {
   if(glass.IsVisible&&PresentationSource.FromVisual(glass) is HwndSource source)PlaceBlur(source.Handle,glass,true);
   else DropBlur(glass);
  }
  if(popupGlasses.Count==0)popupBlurTimer?.Stop();
 }

 void UseCompactGlassFrame(Window window) {
  ApplyGlassFrame(window);
  if(!glassFrames.TryGetValue(window,out var state))return;
  if(!state.Compact) {
   state.Compact=true;
   state.Face.Children.Remove(state.Header);
   state.Root.RowDefinitions.Add(new RowDefinition {Height=GridLength.Auto});
   state.Root.RowDefinitions.Add(new RowDefinition {Height=GridLength.Auto});
   foreach(UIElement child in state.Root.Children)Grid.SetRow(child,1);
   state.CaptionPill=new Border {Child=state.Header,CornerRadius=new CornerRadius(9),HorizontalAlignment=HorizontalAlignment.Center,Margin=new Thickness(0,0,0,14),MaxWidth=240};
   Grid.SetRow(state.CaptionPill,0);state.Root.Children.Add(state.CaptionPill);
  }
  state.Root.Margin=new Thickness(6);
  state.Header.Margin=new Thickness(12,5,7,5);
  state.Close.Visibility=Visibility.Visible;state.Close.Width=18;state.Close.Height=18;state.Close.Margin=new Thickness(7,0,0,0);
  state.Separator.Visibility=Visibility.Collapsed;
  state.Title.FontSize=14;state.Title.FontWeight=FontWeights.Normal;state.Title.TextAlignment=TextAlignment.Center;state.Title.HorizontalAlignment=HorizontalAlignment.Stretch;
  state.Title.Margin=new Thickness(0);
  RefreshGlassFrameTheme(window);
  state.Face.Clip=null;ApplyGlassShape(state.Shell);
 }

 // Keep the chrome attached during page changes so its Loaded animation and text
 // layout are not restarted when replacing the folder's grid.
 void SetGlassWindowBody(Window window,object? content) {
  if(glassFrames.TryGetValue(window,out var state)&&ReferenceEquals(window.Content,state.Root))state.Body.Content=PrepareGlassContent(window,content);
  else window.Content=content;
 }

 Brush GlassFill() {
  var fill=new LinearGradientBrush {StartPoint=new Point(0,0),EndPoint=new Point(0,1)};
  fill.GradientStops.Add(new GradientStop(Dark?Color.FromArgb(245,104,113,130):Color.FromArgb(250,255,255,255),0));
  fill.GradientStops.Add(new GradientStop(Dark?Color.FromArgb(244,54,62,77):Color.FromArgb(247,236,245,255),.12));
  fill.GradientStops.Add(new GradientStop(Dark?Color.FromArgb(244,29,35,48):Color.FromArgb(246,222,233,249),.40));
  fill.GradientStops.Add(new GradientStop(Dark?Color.FromArgb(246,21,27,39):Color.FromArgb(246,209,223,244),.81));
  fill.GradientStops.Add(new GradientStop(Dark?Color.FromArgb(246,41,56,85):Color.FromArgb(249,229,240,255),1));
  return fill;
 }

 // Contour : fin et discret avec le flou réel (façon Windows 11), l'ancien liseré brillant sinon.
 Brush GlassEdge()=>new SolidColorBrush(Dark?Color.FromArgb(38,255,255,255):Color.FromArgb(40,0,0,0));

 void RefreshGlassFrameTheme(Window window) {
  if(!glassFrames.TryGetValue(window,out var state))return;
  window.Background=Brushes.Transparent;
  window.Foreground=Ink;
  window.Resources["Ink"]=Ink;
  window.Resources["GlassAccent"]=new SolidColorBrush(Dark?Color.FromRgb(112,177,255):Color.FromRgb(0,103,218));
  window.Resources["Card"]=new LinearGradientBrush(Dark?Color.FromArgb(65,149,182,231):Color.FromArgb(230,255,255,255),Dark?Color.FromArgb(26,93,125,171):Color.FromArgb(170,235,246,255),105);
  window.Resources["Hover"]=new SolidColorBrush(Dark?Color.FromRgb(51,61,77):Color.FromRgb(230,238,250));
  window.Resources["GlassStroke"]=new SolidColorBrush(Dark?Color.FromArgb(24,255,255,255):Color.FromArgb(52,82,106,143));
  window.Resources["GlassPopup"]=new SolidColorBrush(GlassColor());
  window.Resources["GlassScrollTrack"]=new SolidColorBrush(Dark?Color.FromRgb(28,33,43):Color.FromRgb(244,247,252));
  window.Resources["GlassScrollThumb"]=new SolidColorBrush(Dark?Color.FromRgb(83,94,113):Color.FromRgb(169,182,201));
  window.Resources["GlassScrollHover"]=new SolidColorBrush(Dark?Color.FromRgb(120,134,154):Color.FromRgb(119,139,165));
  if(!window.Resources.MergedDictionaries.Contains(state.Styles))window.Resources.MergedDictionaries.Add(state.Styles);
  state.Shell.Background=GlassTint();
  if(state.CaptionPill is not null) {
   state.CaptionPill.Background=GlassTint();
   state.CaptionPill.BorderBrush=GlassEdge();
   state.CaptionPill.BorderThickness=new Thickness(1);
  }
  state.Shell.BorderBrush=GlassEdge();
  state.Rim.BorderBrush=new LinearGradientBrush(Dark?Color.FromArgb(65,219,244,255):Color.FromArgb(200,255,255,255),Colors.Transparent,90);
  state.Glint.Background=new RadialGradientBrush(Color.FromArgb(Dark?(byte)25:(byte)48,181,225,255),Colors.Transparent) {
   Center=new Point(.22,0),GradientOrigin=new Point(.22,0),RadiusX=.9,RadiusY=.35
  };
  state.Glint.Visibility=Visibility.Collapsed;state.Rim.Visibility=Visibility.Collapsed;ApplyGlassShape(state.Shell);if(state.CaptionPill is not null)ApplyGlassShape(state.CaptionPill);
  state.Separator.Background=new SolidColorBrush(Dark?Color.FromArgb(22,255,255,255):Color.FromArgb(35,90,113,145));
  state.Title.Foreground=Ink;state.Eyebrow.Foreground=Ink;state.Title.Text=GlassCaption(window);
  RefreshGlassCards(state.Body.Content as DependencyObject);
 }

 object? PrepareGlassContent(Window window,object? content) {
  // Existing panels already contain a heading; the caption moves into the glass header.
  var container=content as DependencyObject;
  if(content is ScrollViewer scroll)container=scroll.Content as DependencyObject;
  if(container is Panel panel) {
   var heading=panel.Children.OfType<TextBlock>().FirstOrDefault();
   if(heading is null&&panel.Children.OfType<StackPanel>().FirstOrDefault() is StackPanel header)heading=header.Children.OfType<TextBlock>().FirstOrDefault();
   if(heading is not null&&(heading.Text==GlassCaption(window)||heading.Text==window.Title))heading.Visibility=Visibility.Collapsed;
  }
  return content;
 }

 void RefreshGlassCards(DependencyObject? element) {
  if(element is null)return;
  if(element is Border card&&(card.CornerRadius.TopLeft==13||card.CornerRadius.TopLeft==16)&&card.Padding.Left==16) {
   card.Background=(Brush)card.FindResource("Card");
   card.BorderThickness=new Thickness(1);
   card.BorderBrush=(Brush)card.FindResource("GlassStroke");
   card.CornerRadius=new CornerRadius(16);
  }
  foreach(var child in LogicalTreeHelper.GetChildren(element).OfType<DependencyObject>())RefreshGlassCards(child);
 }

 static string GlassCaption(Window window) {
  var title=window.Title;
  if(title.Contains("Réglages",StringComparison.OrdinalIgnoreCase))return "Réglages";
  return string.IsNullOrWhiteSpace(title)?"GlassDock":title;
 }

 static bool IsGlassControl(DependencyObject? element) {
  while(element is not null) {
   if(element is ButtonBase or TextBoxBase or Selector or Thumb)return true;
   element=element is Visual?VisualTreeHelper.GetParent(element):LogicalTreeHelper.GetParent(element);
  }
  return false;
 }

 static ResourceDictionary CreateGlassControlStyles()=>(ResourceDictionary)XamlReader.Parse("""
 <ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
  <Style TargetType="Button">
   <Setter Property="Foreground" Value="{DynamicResource Ink}"/><Setter Property="Background" Value="{DynamicResource Card}"/><Setter Property="BorderBrush" Value="{DynamicResource GlassStroke}"/><Setter Property="BorderThickness" Value="1"/><Setter Property="Padding" Value="12,9"/><Setter Property="FontSize" Value="13"/><Setter Property="Cursor" Value="Hand"/><Setter Property="HorizontalContentAlignment" Value="Center"/><Setter Property="VerticalContentAlignment" Value="Center"/>
   <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="Button"><Border x:Name="Surface" Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="{TemplateBinding BorderThickness}" CornerRadius="11" Padding="{TemplateBinding Padding}"><ContentPresenter HorizontalAlignment="{TemplateBinding HorizontalContentAlignment}" VerticalAlignment="{TemplateBinding VerticalContentAlignment}" RecognizesAccessKey="True"/></Border><ControlTemplate.Triggers><Trigger Property="IsMouseOver" Value="True"><Setter TargetName="Surface" Property="Background" Value="{DynamicResource Hover}"/></Trigger><Trigger Property="IsPressed" Value="True"><Setter TargetName="Surface" Property="Opacity" Value=".65"/></Trigger><Trigger Property="IsKeyboardFocused" Value="True"><Setter TargetName="Surface" Property="BorderBrush" Value="{DynamicResource GlassAccent}"/></Trigger><Trigger Property="IsEnabled" Value="False"><Setter Property="Opacity" Value=".4"/></Trigger></ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style TargetType="CheckBox">
   <Setter Property="Foreground" Value="{DynamicResource Ink}"/><Setter Property="FontSize" Value="13"/><Setter Property="Cursor" Value="Hand"/>
   <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="CheckBox"><Grid Background="Transparent"><Grid.ColumnDefinitions><ColumnDefinition Width="Auto"/><ColumnDefinition Width="*"/></Grid.ColumnDefinitions><Border x:Name="Track" Width="38" Height="22" Background="{DynamicResource Card}" BorderBrush="{DynamicResource GlassStroke}" BorderThickness="1" CornerRadius="11" VerticalAlignment="Center"><Border x:Name="Knob" Width="16" Height="16" HorizontalAlignment="Left" Margin="2" Background="{DynamicResource Ink}" CornerRadius="8"/></Border><ContentPresenter Grid.Column="1" Margin="12,2,0,2" VerticalAlignment="Center" RecognizesAccessKey="True"/></Grid><ControlTemplate.Triggers><Trigger Property="IsChecked" Value="True"><Setter TargetName="Track" Property="Background" Value="{DynamicResource GlassAccent}"/><Setter TargetName="Track" Property="BorderBrush" Value="{DynamicResource GlassAccent}"/><Setter TargetName="Knob" Property="HorizontalAlignment" Value="Right"/><Setter TargetName="Knob" Property="Background" Value="White"/></Trigger><Trigger Property="IsMouseOver" Value="True"><Setter TargetName="Track" Property="Opacity" Value=".8"/></Trigger><Trigger Property="IsEnabled" Value="False"><Setter Property="Opacity" Value=".4"/></Trigger></ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style TargetType="ComboBox">
   <Setter Property="Foreground" Value="{DynamicResource Ink}"/><Setter Property="Background" Value="{DynamicResource Card}"/><Setter Property="BorderBrush" Value="{DynamicResource GlassStroke}"/><Setter Property="FontSize" Value="13"/><Setter Property="Padding" Value="12,9"/><Setter Property="MinHeight" Value="36"/><Setter Property="HorizontalContentAlignment" Value="Left"/>
   <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="ComboBox"><Grid><ToggleButton Focusable="False" IsChecked="{Binding IsDropDownOpen,RelativeSource={RelativeSource TemplatedParent},Mode=TwoWay}" Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}"><ToggleButton.Template><ControlTemplate TargetType="ToggleButton"><Border x:Name="Face" Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="1" CornerRadius="10"><Path Data="M0,0 L4,4 L8,0" Width="8" Height="4" Stroke="{DynamicResource Ink}" StrokeThickness="1.4" StrokeStartLineCap="Round" StrokeEndLineCap="Round" HorizontalAlignment="Right" VerticalAlignment="Center" Margin="0,0,12,0"/></Border><ControlTemplate.Triggers><Trigger Property="IsMouseOver" Value="True"><Setter TargetName="Face" Property="Background" Value="{DynamicResource Hover}"/></Trigger></ControlTemplate.Triggers></ControlTemplate></ToggleButton.Template></ToggleButton><ContentPresenter Content="{TemplateBinding SelectionBoxItem}" ContentTemplate="{TemplateBinding SelectionBoxItemTemplate}" ContentTemplateSelector="{TemplateBinding ItemTemplateSelector}" Margin="12,8,32,8" VerticalAlignment="Center" IsHitTestVisible="False"/><Popup x:Name="PART_Popup" IsOpen="{TemplateBinding IsDropDownOpen}" AllowsTransparency="True" Placement="Bottom" Focusable="False" PopupAnimation="Fade"><Border Background="{DynamicResource GlassPopup}" BorderBrush="{DynamicResource GlassStroke}" BorderThickness="1" CornerRadius="12" Padding="5" MinWidth="{Binding ActualWidth,RelativeSource={RelativeSource TemplatedParent}}"><ScrollViewer MaxHeight="280"><ItemsPresenter KeyboardNavigation.DirectionalNavigation="Contained"/></ScrollViewer></Border></Popup></Grid></ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style TargetType="ComboBoxItem"><Setter Property="Foreground" Value="{DynamicResource Ink}"/><Setter Property="Padding" Value="10,8"/><Setter Property="Template"><Setter.Value><ControlTemplate TargetType="ComboBoxItem"><Border x:Name="Face" CornerRadius="7" Background="Transparent" Padding="{TemplateBinding Padding}"><ContentPresenter/></Border><ControlTemplate.Triggers><Trigger Property="IsHighlighted" Value="True"><Setter TargetName="Face" Property="Background" Value="{DynamicResource Hover}"/></Trigger><Trigger Property="IsSelected" Value="True"><Setter TargetName="Face" Property="Background" Value="{DynamicResource Card}"/></Trigger></ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
  <Style x:Key="GlassSliderBase" TargetType="RepeatButton"><Setter Property="Focusable" Value="False"/><Setter Property="Background" Value="{DynamicResource GlassStroke}"/><Setter Property="Template"><Setter.Value><ControlTemplate TargetType="RepeatButton"><Border Background="{TemplateBinding Background}" Height="4" CornerRadius="2"/></ControlTemplate></Setter.Value></Setter></Style>
  <Style TargetType="Slider"><Setter Property="Height" Value="26"/><Setter Property="Template"><Setter.Value><ControlTemplate TargetType="Slider"><Grid Margin="0,4"><Track x:Name="PART_Track" Minimum="{TemplateBinding Minimum}" Maximum="{TemplateBinding Maximum}" Value="{TemplateBinding Value}" Orientation="{TemplateBinding Orientation}" IsDirectionReversed="{TemplateBinding IsDirectionReversed}"><Track.DecreaseRepeatButton><RepeatButton Command="Slider.DecreaseLarge" Style="{StaticResource GlassSliderBase}" Background="{DynamicResource GlassAccent}"/></Track.DecreaseRepeatButton><Track.IncreaseRepeatButton><RepeatButton Command="Slider.IncreaseLarge" Style="{StaticResource GlassSliderBase}"/></Track.IncreaseRepeatButton><Track.Thumb><Thumb Width="18" Height="18" Cursor="Hand"><Thumb.Template><ControlTemplate TargetType="Thumb"><Border x:Name="Knob" CornerRadius="9" Background="White" BorderBrush="{DynamicResource GlassAccent}" BorderThickness="4"><Border.Effect><DropShadowEffect BlurRadius="5" ShadowDepth="1" Opacity=".18"/></Border.Effect></Border><ControlTemplate.Triggers><Trigger Property="IsMouseOver" Value="True"><Setter TargetName="Knob" Property="BorderThickness" Value="3"/></Trigger><Trigger Property="IsDragging" Value="True"><Setter TargetName="Knob" Property="BorderThickness" Value="2"/></Trigger></ControlTemplate.Triggers></ControlTemplate></Thumb.Template></Thumb></Track.Thumb></Track></Grid></ControlTemplate></Setter.Value></Setter></Style>
  <Style TargetType="TextBox"><Setter Property="Foreground" Value="{DynamicResource Ink}"/><Setter Property="Background" Value="{DynamicResource Card}"/><Setter Property="BorderBrush" Value="{DynamicResource GlassStroke}"/><Setter Property="BorderThickness" Value="1"/><Setter Property="Padding" Value="12,9"/><Setter Property="CaretBrush" Value="{DynamicResource Ink}"/><Setter Property="Template"><Setter.Value><ControlTemplate TargetType="TextBox"><Border x:Name="Face" Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="{TemplateBinding BorderThickness}" CornerRadius="10" Padding="{TemplateBinding Padding}"><ScrollViewer x:Name="PART_ContentHost"/></Border><ControlTemplate.Triggers><Trigger Property="IsKeyboardFocused" Value="True"><Setter TargetName="Face" Property="BorderBrush" Value="{DynamicResource GlassAccent}"/></Trigger></ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
  <Style x:Key="GlassScrollPage" TargetType="RepeatButton"><Setter Property="Focusable" Value="False"/><Setter Property="Template"><Setter.Value><ControlTemplate TargetType="RepeatButton"><Border Background="Transparent"/></ControlTemplate></Setter.Value></Setter></Style>
  <Style TargetType="ScrollBar">
   <Setter Property="Width" Value="8"/><Setter Property="Background" Value="{DynamicResource GlassScrollTrack}"/><Setter Property="Focusable" Value="False"/>
   <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="ScrollBar"><Grid Background="{TemplateBinding Background}"><Track x:Name="PART_Track" Minimum="{TemplateBinding Minimum}" Maximum="{TemplateBinding Maximum}" Value="{TemplateBinding Value}" ViewportSize="{TemplateBinding ViewportSize}" Orientation="{TemplateBinding Orientation}" IsDirectionReversed="True"><Track.DecreaseRepeatButton><RepeatButton x:Name="Decrease" Command="ScrollBar.PageUpCommand" Style="{StaticResource GlassScrollPage}"/></Track.DecreaseRepeatButton><Track.IncreaseRepeatButton><RepeatButton x:Name="Increase" Command="ScrollBar.PageDownCommand" Style="{StaticResource GlassScrollPage}"/></Track.IncreaseRepeatButton><Track.Thumb><Thumb x:Name="Handle" MinHeight="24" Margin="1"><Thumb.Template><ControlTemplate TargetType="Thumb"><Border x:Name="Grip" Background="{DynamicResource GlassScrollThumb}" CornerRadius="3"/><ControlTemplate.Triggers><Trigger Property="IsMouseOver" Value="True"><Setter TargetName="Grip" Property="Background" Value="{DynamicResource GlassScrollHover}"/></Trigger><Trigger Property="IsDragging" Value="True"><Setter TargetName="Grip" Property="Background" Value="{DynamicResource GlassScrollHover}"/></Trigger></ControlTemplate.Triggers></ControlTemplate></Thumb.Template></Thumb></Track.Thumb></Track></Grid><ControlTemplate.Triggers><Trigger Property="Orientation" Value="Horizontal"><Setter TargetName="PART_Track" Property="IsDirectionReversed" Value="False"/><Setter TargetName="Decrease" Property="Command" Value="ScrollBar.PageLeftCommand"/><Setter TargetName="Increase" Property="Command" Value="ScrollBar.PageRightCommand"/><Setter TargetName="Handle" Property="MinHeight" Value="0"/><Setter TargetName="Handle" Property="MinWidth" Value="24"/></Trigger></ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter>
   <Style.Triggers><Trigger Property="Orientation" Value="Horizontal"><Setter Property="Width" Value="Auto"/><Setter Property="Height" Value="8"/></Trigger></Style.Triggers>
  </Style>
 </ResourceDictionary>
 """);
}

internal static class BlurNative {
 [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]struct AccentPolicy {public int State,Flags,Color,Animation;}
 [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]struct CompositionData {public int Attribute;public IntPtr Data;public int Size;}
 [System.Runtime.InteropServices.DllImport("user32.dll")]static extern int SetWindowCompositionAttribute(IntPtr window,ref CompositionData data);
 [System.Runtime.InteropServices.DllImport("user32.dll")]static extern bool SetWindowPos(IntPtr window,IntPtr after,int x,int y,int width,int height,uint flags);
 [System.Runtime.InteropServices.DllImport("user32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode)]internal static extern IntPtr CreateWindowExW(uint extended,string className,string name,uint style,int x,int y,int width,int height,IntPtr parent,IntPtr menu,IntPtr instance,IntPtr parameter);
 [System.Runtime.InteropServices.DllImport("user32.dll")]internal static extern bool DestroyWindow(IntPtr window);

 // Place la fenêtre de fond juste derrière son verre (after = la fenêtre du verre), sans jamais l'activer.
 internal static void Place(IntPtr window,IntPtr after,int x,int y,int width,int height,bool show) {
  if(show)SetWindowPos(window,after,x,y,width,height,0x0010|0x0040|0x4000);
  else SetWindowPos(window,IntPtr.Zero,0,0,0,0,0x0010|0x0080|0x0001|0x0002|0x0004);
 }

 internal static void SetAccent(IntPtr window,int state) {
  // 2 = fenetre ordinaire rendue vraiment transparente (couleur de fond a zero), 5 = fond flou disponible.
  var policy=new AccentPolicy {State=state,Flags=state==2?2:0};
  var size=System.Runtime.InteropServices.Marshal.SizeOf<AccentPolicy>();
  var memory=System.Runtime.InteropServices.Marshal.AllocHGlobal(size);
  try {
   System.Runtime.InteropServices.Marshal.StructureToPtr(policy,memory,false);
   var data=new CompositionData {Attribute=19,Data=memory,Size=size};
   SetWindowCompositionAttribute(window,ref data);
  }finally {System.Runtime.InteropServices.Marshal.FreeHGlobal(memory);}
 }
}

[System.Runtime.InteropServices.ComImport,System.Runtime.InteropServices.Guid("29E691FA-4567-4DCA-B319-D0F207EB6807"),System.Runtime.InteropServices.InterfaceType(System.Runtime.InteropServices.ComInterfaceType.InterfaceIsIUnknown)]
interface ICompositorDesktopInterop {void CreateDesktopWindowTarget(IntPtr window,[System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]bool topmost,out IntPtr target);}

// Une fenêtre de fond : rien dedans, sauf l'image de l'écran derrière elle, floutée à la force choisie et découpée en
// rectangle arrondi. La carte graphique fait tout (composition Windows) ; l'image vient de ScreenBlur.
internal sealed class BlurBackdrop {
 [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]struct QueueOptions {public int Size,ThreadType,ApartmentType;}
 [System.Runtime.InteropServices.DllImport("CoreMessaging.dll")]static extern int CreateDispatcherQueueController(QueueOptions options,out IntPtr controller);
 static global::Windows.UI.Composition.Compositor? compositor;static IntPtr queueController;static bool unavailable;
 static global::Windows.UI.Composition.CompositionEffectFactory? blurFactory;
 public IntPtr Handle {get;private set;}
 global::Windows.UI.Composition.Desktop.DesktopWindowTarget? target;
 global::Windows.UI.Composition.SpriteVisual? visual;
 global::Windows.UI.Composition.CompositionRoundedRectangleGeometry? geometry;
 global::Windows.UI.Composition.CompositionSurfaceBrush? screen;
 global::Windows.UI.Composition.CompositionEffectBrush? blur;
 int generation=-1;

 internal static global::Windows.UI.Composition.Compositor? Compositor() {
  if(unavailable)return null;
  if(compositor is not null)return compositor;
  try {
   // La composition a besoin d'une file de messages Windows sur ce fil (celui de l'interface).
   CreateDispatcherQueueController(new QueueOptions {Size=12,ThreadType=2,ApartmentType=2},out queueController);
   compositor=new global::Windows.UI.Composition.Compositor();
   blurFactory=compositor.CreateEffectFactory(new GaussianBlurDescription {Source=new global::Windows.UI.Composition.CompositionEffectSourceParameter("backdrop")},new[] {"Blur.BlurAmount"});
   return compositor;
  }catch(Exception error) {
   unavailable=true;compositor=null;Stall.Note("crashes.log","flou indisponible : "+error.Message);
   return null;
  }
 }

 internal static BlurBackdrop? Create() {
  if(Compositor() is not {} composer)return null;
  try {
   var backdrop=new BlurBackdrop();
   // Sans surface propre, jamais active, absente d'Alt+Tab, transparente aux clics, au premier plan.
   backdrop.Handle=BlurNative.CreateWindowExW(0x00200000|0x80|0x08000000|0x20|0x8,"Static","",0x80000000,-32000,-32000,10,10,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero);
   if(backdrop.Handle==IntPtr.Zero)return null;
   ScreenBlur.Exclude(backdrop.Handle);
   global::WinRT.CastExtensions.As<ICompositorDesktopInterop>(composer).CreateDesktopWindowTarget(backdrop.Handle,false,out var pointer);
   backdrop.target=global::Windows.UI.Composition.Desktop.DesktopWindowTarget.FromAbi(pointer);
   System.Runtime.InteropServices.Marshal.Release(pointer);
   backdrop.visual=composer.CreateSpriteVisual();
   backdrop.geometry=composer.CreateRoundedRectangleGeometry();
   backdrop.visual.Clip=composer.CreateGeometricClip(backdrop.geometry);
   backdrop.target.Root=backdrop.visual;
   return backdrop;
  }catch(Exception error) {
   unavailable=true;Stall.Note("crashes.log","flou indisponible : "+error.Message);
   return null;
  }
 }
 // Position à l'écran (pixels), taille, arrondi et force du flou.
 internal void Sync(int left,int top,int width,int height,int corner,float amount) {
  if(visual is null||geometry is null||compositor is null||blurFactory is null||ScreenBlur.Surface is null)return;
  if(generation!=ScreenBlur.Generation||screen is null||blur is null) {
   screen?.Dispose();blur?.Dispose();
   screen=compositor.CreateSurfaceBrush(ScreenBlur.Surface);
   screen.Stretch=global::Windows.UI.Composition.CompositionStretch.None;screen.HorizontalAlignmentRatio=0;screen.VerticalAlignmentRatio=0;
   blur=blurFactory.CreateBrush();blur.SetSourceParameter("backdrop",screen);
   visual.Brush=blur;generation=ScreenBlur.Generation;
  }
  screen.Offset=new System.Numerics.Vector2(-(left-ScreenBlur.Left),-(top-ScreenBlur.Top));
  blur.Properties.InsertScalar("Blur.BlurAmount",amount);
  visual.Size=new System.Numerics.Vector2(width,height);
  geometry.Size=new System.Numerics.Vector2(width,height);
  geometry.CornerRadius=new System.Numerics.Vector2(corner,corner);
 }
 internal void Fade(float opacity){if(visual is not null)visual.Opacity=opacity;}
 internal void Close() {
  try {target?.Dispose();visual?.Dispose();geometry?.Dispose();screen?.Dispose();blur?.Dispose();}catch(Exception){}
  target=null;visual=null;geometry=null;screen=null;blur=null;
  if(Handle!=IntPtr.Zero){BlurNative.DestroyWindow(Handle);Handle=IntPtr.Zero;}
 }
}
