using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
namespace GlassDock;
// Réglages en douceur : quand on change la largeur, la taille ou l'alignement, la barre glisse
// jusqu'à sa nouvelle place au lieu de sauter.
// Pendant le mouvement la fenêtre (transparente) garde la plus grande des deux tailles et seul le verre bouge
// à l'intérieur : redimensionner la fenêtre à chaque image la ferait trembler.
public partial class MainWindow {
 // Départ très rapide, arrivée lente. Plus grand = plus lent.
 const double GlideTime=.095;
 bool sizeGliding,glideRunning,glideSave;
 double glideWidth,glideScale,iconsOffset,iconsLeft,startOffset,startLeft;
 TimeSpan glideLast,glideNext;
 // Vrai pendant que ça bouge : l'entretien du dock (liste des fenêtres, masquage…) attend la fin, une demi-seconde au plus.
 long glideMoved;bool GlideMoving=>glideRunning&&Environment.TickCount64-glideMoved<80;

 // Largeur ou taille : appelée après avoir changé preferences.DockWidth / DockScale.
 void GlideDock() {
  glideSave=true;
  if(!IsLoaded||!IsVisible||tucked||dragging||nativeTrayAccessInProgress){PositionDock();StartGlide();return;}
  // Rien à bouger (par exemple le logo Windows a changé de place mais pas la barre).
  if(!sizeGliding&&Math.Abs(Width-DockWidthFor(DockScaleFactor()))<1&&GlassSurface.LayoutTransform is ScaleTransform same&&Math.Abs(same.ScaleX-DockScaleFactor())<.001){StartGlide();return;}
  BeginAnimation(TopProperty,null);
  if(!sizeGliding){
   glideScale=GlassSurface.LayoutTransform is ScaleTransform current?current.ScaleX:1;
   glideWidth=Width;sizeGliding=true;
   RenderOptions.SetBitmapScalingMode(GlassSurface,BitmapScalingMode.LowQuality);// icônes recalculées à chaque image : plus léger
   GlassSurface.UseLayoutRounding=false;// au pixel près, le verre sautillerait pendant le mouvement
   GlassSurface.HorizontalAlignment=HorizontalAlignment.Center;GlassSurface.VerticalAlignment=VerticalAlignment.Bottom;
   PlaceGlidingGlass();
  }
  var scale=DockScaleFactor();
  var width=Math.Max(Width,Math.Max(glideWidth,DockWidthFor(scale)));var height=Math.Max(Height,76*Math.Max(glideScale,scale));
  // Curseur tenu : toute la place d'un coup, pour ne pas agrandir la fenêtre à chaque cran (c'est ça qui faisait lagger).
  if(Mouse.LeftButton==MouseButtonState.Pressed&&(width>Width+.1||height>Height+.1)){
   var screen=ScreenBounds();width=Math.Max(width,(screen.Right-screen.Left)/DpiScale()-24);
   if(height>Height+.1)height=Math.Max(height,76*Math.Min(2,scale+.4));
  }
  if(width>Width+.1||height>Height+.1){
   PlaceDockWindow(width,height);
  }
  StartGlide();
 }
 // Icônes et logo Windows : appelée après avoir changé preferences.Alignment / Position / StartMode.
 void GlideAlignment() {
  glideSave=true;var icons=iconsLeft;var start=startLeft;var startShown=StartButton.Visibility==Visibility.Visible;
  iconsOffset=startOffset=0;ApplyIconAlignment();
  if(IsLoaded&&IsVisible&&!dragging){
   iconsOffset=icons-iconsLeft;startOffset=startShown?start-startLeft:0;ApplyIconAlignment();
  }
  StartGlide();
 }
 // Tant que les réglages sont ouverts, la barre est dessinée par le processeur : avec la carte graphique, chaque image
 // d'une fenêtre transparente fait un aller-retour et certaines prenaient 25 à 35 ms (mesuré : 10 % des images, 2 % ainsi).
 void LightDrawing(bool on) {
  if(PresentationSource.FromVisual(this) is System.Windows.Interop.HwndSource {CompositionTarget: { } screen})
   screen.RenderMode=on?System.Windows.Interop.RenderMode.SoftwareOnly:System.Windows.Interop.RenderMode.Default;
 }
 void StartGlide() {
  if(glideRunning)return;
  glideRunning=true;glideLast=glideNext=TimeSpan.Zero;ScreenBlur.Lively(400);CompositionTarget.Rendering+=GlideStep;
 }
 // La barre reprend sa place exacte (PositionDock appelle ceci : une vraie mise en place coupe le mouvement).
 void EndSizeGlide() {
  if(!sizeGliding)return;
  sizeGliding=false;
  GlassSurface.ClearValue(UseLayoutRoundingProperty);GlassSurface.ClearValue(RenderOptions.BitmapScalingModeProperty);
  GlassSurface.ClearValue(WidthProperty);GlassSurface.ClearValue(HeightProperty);
  GlassSurface.ClearValue(HorizontalAlignmentProperty);GlassSurface.ClearValue(VerticalAlignmentProperty);
 }
 // Taille et place de la fenêtre en une seule fois : réglées l'une après l'autre, la barre s'affichait
 // un instant au mauvais endroit.
 void PlaceDockWindow(double width,double height) {
  var screen=ScreenBounds();var dpi=DpiScale();
  var left=screen.Left/dpi+((screen.Right-screen.Left)/dpi-width)/2;
  var top=tucked?DockTop(true):DockTop(false)+Height-height;
  var handle=new System.Windows.Interop.WindowInteropHelper(this).Handle;
  if(IsLoaded&&handle!=IntPtr.Zero)
   Native.SetWindowPos(handle,IntPtr.Zero,(int)Math.Round(left*dpi),(int)Math.Round(top*dpi),(int)Math.Round(width*dpi),(int)Math.Round(height*dpi),0x14);
  Height=height;Width=width;Left=left;Top=top;
 }
 double GlassWidth()=>Math.Max(1,glideWidth/glideScale-16);
 void PlaceGlidingGlass() {
  GlassSurface.LayoutTransform=new ScaleTransform(glideScale,glideScale);
  GlassSurface.Margin=new Thickness(8*glideScale);
  GlassSurface.Width=GlassWidth();GlassSurface.Height=60;
 }
 void GlideStep(object? sender,EventArgs e) {
  var now=((RenderingEventArgs)e).RenderingTime;
  // 24 images par seconde, sur un rythme régulier : une image un peu en retard ne décale pas les suivantes.
  if(now==glideLast||now<glideNext)return;
  var beat=TimeSpan.FromSeconds(1/ScreenBlur.MoveRate);glideNext=now-glideNext>beat?now+beat:glideNext+beat;
  var time=glideLast==TimeSpan.Zero?1/ScreenBlur.MoveRate:Math.Clamp((now-glideLast).TotalSeconds,.001,.1);glideLast=now;
  if(sizeGliding){
   var scale=DockScaleFactor();var width=DockWidthFor(scale);
   glideScale=Glide(glideScale,scale,time);glideWidth=Glide(glideWidth,width,time);
   // Arrivée : la fenêtre ne reprend sa taille exacte qu'une fois la souris relâchée.
   if(Math.Abs(glideWidth-width)<.4&&Math.Abs(glideScale-scale)<.001){
    glideWidth=width;glideScale=scale;
    if(Mouse.LeftButton!=MouseButtonState.Pressed)PositionDock();
   }
   if(sizeGliding&&(GlassSurface.Width!=GlassWidth()||GlassSurface.LayoutTransform is ScaleTransform shown&&shown.ScaleX!=glideScale)){glideMoved=Environment.TickCount64;ScreenBlur.Lively(400);PlaceGlidingGlass();UpdateLayout();ApplyDockBlur();}
  }
  if(iconsOffset!=0||startOffset!=0){
   glideMoved=Environment.TickCount64;
   iconsOffset=dragging?0:Glide(iconsOffset,0,time);startOffset=dragging?0:Glide(startOffset,0,time);
   if(Math.Abs(iconsOffset)<.4)iconsOffset=0;if(Math.Abs(startOffset)<.4)startOffset=0;
   ApplyIconAlignment();
  }
  if(sizeGliding||iconsOffset!=0||startOffset!=0)return;
  CompositionTarget.Rendering-=GlideStep;glideRunning=false;
  // Une seule écriture sur le disque, à la fin : avant, chaque cran du curseur en faisait une et figeait l'image.
  if(glideSave){glideSave=false;SavePreferences();}
 }
 // Chaque image parcourt une part fixe du chemin restant : très vite au début, puis de plus en plus lentement.
 // Le temps réel compte : une image en retard ne ralentit pas le mouvement.
 static double Glide(double value,double target,double time)=>target+(value-target)*Math.Exp(-time/GlideTime);
}
