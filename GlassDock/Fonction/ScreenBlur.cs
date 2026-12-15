using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Graphics.Effects;
using Windows.UI.Composition;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using WinRT;

namespace GlassDock;

// Le flou maison de GlassDock, réglable au pixel près (0 = net).
// Windows ne sait donner qu'un flou de force fixe. Ici le dock lit lui-même l'image de l'écran (sans ses propres
// fenêtres, exclues de la lecture) et la carte graphique la floute derrière chaque verre, à la force choisie.
// Conséquence voulue : tant que le flou est actif, le dock n'apparaît pas dans les captures / partages d'écran.

[GeneratedComInterface,Guid("2FC57384-A068-44D7-A331-30982FCF7177")]
partial interface IGraphicsEffectD2D1Interop {
 [PreserveSig]int GetEffectId(out Guid id);
 [PreserveSig]int GetNamedPropertyMapping([MarshalAs(UnmanagedType.LPWStr)]string name,out uint index,out uint mapping);
 [PreserveSig]int GetPropertyCount(out uint count);
 [PreserveSig]int GetProperty(uint index,out IntPtr value);
 [PreserveSig]int GetSource(uint index,out IntPtr source);
 [PreserveSig]int GetSourceCount(out uint count);
}

// Description de l'effet « flou gaussien » de Direct2D pour le moteur de composition de Windows.
[GeneratedComClass]
sealed partial class GaussianBlurDescription:IGraphicsEffect,IGraphicsEffectSource,IGraphicsEffectD2D1Interop,ICustomQueryInterface {
 static readonly StrategyBasedComWrappers wrappers=new();
 [ThreadStatic]static bool inside;
 static readonly Guid interopId=new("2FC57384-A068-44D7-A331-30982FCF7177");
 public CustomQueryInterfaceResult GetInterface(ref Guid iid,out IntPtr pointer) {
  pointer=IntPtr.Zero;
  if(iid!=interopId||inside)return CustomQueryInterfaceResult.NotHandled;
  inside=true;int result;
  try {
   var unknown=wrappers.GetOrCreateComInterfaceForObject(this,CreateComInterfaceFlags.None);
   var id=interopId;result=Marshal.QueryInterface(unknown,in id,out pointer);Marshal.Release(unknown);
  }finally {inside=false;}
  return result==0?CustomQueryInterfaceResult.Handled:CustomQueryInterfaceResult.Failed;
 }
 public string Name {get;set;}="Blur";
 public IGraphicsEffectSource Source=null!;
 public int GetEffectId(out Guid id){id=new Guid("1FEB6D69-2FE6-4AC9-8C58-1D7F93E7A6A5");return 0;}
 public int GetNamedPropertyMapping(string name,out uint index,out uint mapping){index=0;mapping=1;return name=="BlurAmount"?0:unchecked((int)0x80070057);}
 public int GetPropertyCount(out uint count){count=3;return 0;}
 // 0 = force, 1 = qualité (équilibrée), 2 = bord dur (pas de liseré sombre)
 public int GetProperty(uint index,out IntPtr value){value=index==0?WinRtValue.Single(0):WinRtValue.UInt32(1);return 0;}
 public int GetSource(uint index,out IntPtr source){source=MarshalInterface<IGraphicsEffectSource>.FromManaged(Source);return 0;}
 public int GetSourceCount(out uint count){count=1;return 0;}
}

static unsafe class WinRtValue {
 [DllImport("combase.dll",CharSet=CharSet.Unicode)]static extern int WindowsCreateString(string text,int length,out IntPtr handle);
 [DllImport("combase.dll")]static extern int WindowsDeleteString(IntPtr handle);
 [DllImport("combase.dll")]static extern int RoGetActivationFactory(IntPtr classId,in Guid iid,out IntPtr factory);
 static IntPtr statics;
 internal static IntPtr Factory(string name,Guid iid) {
  WindowsCreateString(name,name.Length,out var handle);
  try {Marshal.ThrowExceptionForHR(RoGetActivationFactory(handle,iid,out var factory));return factory;}
  finally {WindowsDeleteString(handle);}
 }
 static IntPtr Statics()=>statics!=IntPtr.Zero?statics:statics=Factory("Windows.Foundation.PropertyValue",new Guid("629BDBC8-D932-4FF4-96B9-8D96C5C1E858"));
 internal static IntPtr Single(float value){var s=Statics();IntPtr boxed;return ((delegate* unmanaged[Stdcall]<IntPtr,float,IntPtr*,int>)(*(void***)s)[14])(s,value,&boxed)==0?boxed:IntPtr.Zero;}
 internal static IntPtr UInt32(uint value){var s=Statics();IntPtr boxed;return ((delegate* unmanaged[Stdcall]<IntPtr,uint,IntPtr*,int>)(*(void***)s)[11])(s,value,&boxed)==0?boxed:IntPtr.Zero;}
}

internal static unsafe partial class ScreenBlur {
 [StructLayout(LayoutKind.Sequential)]struct MonitorInfo {public int Size,Left,Top,Right,Bottom,WorkLeft,WorkTop,WorkRight,WorkBottom,Flags;}
 [DllImport("user32.dll")]static extern IntPtr MonitorFromWindow(IntPtr window,uint flags);
 [DllImport("user32.dll")]static extern bool GetMonitorInfoW(IntPtr monitor,ref MonitorInfo info);
 [DllImport("user32.dll")]static extern bool SetWindowDisplayAffinity(IntPtr window,uint affinity);
 delegate bool EnumProc(IntPtr window,IntPtr parameter);
 [DllImport("user32.dll")]static extern bool EnumThreadWindows(uint thread,EnumProc callback,IntPtr parameter);
 [DllImport("kernel32.dll")]static extern uint GetCurrentThreadId();
 [DllImport("d3d11.dll")]static extern int CreateDirect3D11DeviceFromDXGIDevice(IntPtr dxgiDevice,out IntPtr graphicsDevice);

 static readonly object gate=new();
 static ID3D11Device? device;static ID3D11DeviceContext? context;static IDXGISwapChain1? swap;
 static Direct3D11CaptureFramePool? pool;static GraphicsCaptureSession? session;static IDirect3DDevice? winrtDevice;
 static IntPtr monitor;static int width,height;static volatile bool stale;static bool unavailable;
 static (int,int,int,int)[] regions=Array.Empty<(int,int,int,int)>(),selves=Array.Empty<(int,int,int,int)>();
 // Windows dit quelles zones de l'écran ont changé : on ne recopie que si un changement touche un verre.
 // Nos propres rafraîchissements comptent aussi comme « changement » : sans ce tri, le flou se réveillait lui-même en boucle.
 static bool dirtyKnown,force=true,lastReal,missed;static long lastCopy,frames,copies,nudges;static int nudgesInRow;
 // Zones de l'écran (pixels, relatifs à l'écran lu) qui se trouvent derrière un verre, marge de flou comprise.
 internal static void SetRegions(IEnumerable<(int Left,int Top,int Width,int Height)> glasses,int margin) {
  var list=new List<(int,int,int,int)>();var own=new List<(int,int,int,int)>();
  foreach(var glass in glasses) {
   own.Add((glass.Left-Left,glass.Top-Top,glass.Left-Left+glass.Width,glass.Top-Top+glass.Height));
   int left=Math.Max(0,glass.Left-Left-margin),top=Math.Max(0,glass.Top-Top-margin),right=Math.Min(width,glass.Left-Left+glass.Width+margin),bottom=Math.Min(height,glass.Top-Top+glass.Height+margin);
   if(right>left&&bottom>top)list.Add((left,top,right,bottom));
  }
  var next=list.ToArray();
  bool moved;
  lock(gate) {
   selves=own.ToArray();moved=!next.AsSpan().SequenceEqual(regions);
   if(moved) {
    regions=next;force=true;movedAt=Environment.TickCount64;
    // Un verre bouge sans que ce soit une animation du dock : c'est la souris qui le déplace.
    if(movedAt>=livelyUntil)dragUntil=movedAt+400;
   }
  }
  if(moved)SetPace();
  if(moved&&Shown)BehindNow();
 }
 // Rythme de la barre : 10 images par seconde au repos, 24 pendant une animation, 60 pendant qu'on déplace un verre à la souris.
 internal const double RestRate=10,MoveRate=24,DragRate=60;
 static long livelyUntil,dragUntil;static double pace;
 static double Rate(){var now=Environment.TickCount64;return now<dragUntil?DragRate:now<livelyUntil?MoveRate:RestRate;}
 // Une animation de la barre commence ou continue : 24 images par seconde pendant ce temps (Care revient ensuite à 10).
 internal static void Lively(int milliseconds){livelyUntil=Math.Max(livelyUntil,Environment.TickCount64+milliseconds);SetPace();}
 static void SetPace() {
  lock(gate) {
   var wanted=Rate();
   if(session is null||wanted==pace)return;
   pace=wanted;
   try {session.MinUpdateInterval=TimeSpan.FromMilliseconds(1000/wanted);}catch(Exception){}// Windows plus ancien : pas de limite
  }
 }
 // Barre visible sur les captures et les partages d'écran (réglage caméra). La lecture d'écran verrait alors la barre
 // elle-même et la flouterait en boucle : c'est BehindGlass.cs qui fournit l'image à la place.
 static bool shown;internal static bool Shown {get=>shown;set{shown=value;unavailable=false;}}
 internal static void Refresh(){lock(gate)force=true;}
 static readonly HashSet<IntPtr> excluded=new();static readonly EnumProc excludeEach=ExcludeEach;

 internal static ICompositionSurface? Surface {get;private set;}
 internal static int Generation {get;private set;}
 internal static int Left {get;private set;}
 internal static int Top {get;private set;}
 internal static bool Running=>Surface is not null;
 internal static bool Stale=>stale;

 // Démarre (ou redémarre si l'écran a changé) la lecture de l'écran où se trouve le dock.
 internal static bool Ensure(IntPtr dockWindow,Compositor compositor) {
  if(unavailable)return false;
  var wanted=MonitorFromWindow(dockWindow,2);
  if(Running&&wanted==monitor&&!stale)return true;
  Stop(false);
  try {
   var info=new MonitorInfo {Size=sizeof(MonitorInfo)};GetMonitorInfoW(wanted,ref info);
   D3D11.D3D11CreateDevice(null,DriverType.Hardware,DeviceCreationFlags.BgraSupport,null!,out device).CheckError();
   context=device!.ImmediateContext;
   using(var threads=device.QueryInterface<ID3D11Multithread>())threads.SetMultithreadProtected(true);
   IntPtr inspectable;using(var dxgi=device.QueryInterface<IDXGIDevice>())Marshal.ThrowExceptionForHR(CreateDirect3D11DeviceFromDXGIDevice(dxgi.NativePointer,out inspectable));
   winrtDevice=MarshalInterface<IDirect3DDevice>.FromAbi(inspectable);Marshal.Release(inspectable);

   GraphicsCaptureItem? item=null;
   if(Shown){width=info.Right-info.Left;height=info.Bottom-info.Top;}
   else {
   var interop=WinRtValue.Factory("Windows.Graphics.Capture.GraphicsCaptureItem",new Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356"));
   var itemId=new Guid("79C3F95B-31F7-4EC2-A464-632EF5D30760");IntPtr itemPointer;
   var created=((delegate* unmanaged[Stdcall]<IntPtr,IntPtr,Guid*,IntPtr*,int>)(*(void***)interop)[4])(interop,wanted,&itemId,&itemPointer);
   Marshal.Release(interop);Marshal.ThrowExceptionForHR(created);
   item=GraphicsCaptureItem.FromAbi(itemPointer);Marshal.Release(itemPointer);
   width=item.Size.Width;height=item.Size.Height;
   }

   using(var factory=DXGI.CreateDXGIFactory2<IDXGIFactory2>(false))
    swap=factory.CreateSwapChainForComposition(device,new SwapChainDescription1 {
     Width=(uint)width,Height=(uint)height,Format=Format.B8G8R8A8_UNorm,Stereo=false,SampleDescription=new SampleDescription(1,0),
     BufferUsage=Usage.RenderTargetOutput,BufferCount=2,Scaling=Scaling.Stretch,SwapEffect=SwapEffect.FlipSequential,AlphaMode=Vortice.DXGI.AlphaMode.Ignore});

   var compositorPointer=((IWinRTObject)compositor).NativeObject.ThisPtr;var compositorInteropId=new Guid("25297D5C-3AD4-4C9C-B5CF-E36A38512330");
   Marshal.ThrowExceptionForHR(Marshal.QueryInterface(compositorPointer,in compositorInteropId,out var compositorInterop));
   IntPtr surfacePointer;
   var made=((delegate* unmanaged[Stdcall]<IntPtr,IntPtr,IntPtr*,int>)(*(void***)compositorInterop)[4])(compositorInterop,swap.NativePointer,&surfacePointer);
   Marshal.Release(compositorInterop);Marshal.ThrowExceptionForHR(made);
   Surface=MarshalInterface<ICompositionSurface>.FromAbi(surfacePointer);Marshal.Release(surfacePointer);

   if(item is null) {
    monitor=wanted;Left=info.Left;Top=info.Top;stale=false;Generation++;force=true;
    StartBehind();return true;
   }
   pool=Direct3D11CaptureFramePool.CreateFreeThreaded(winrtDevice,DirectXPixelFormat.B8G8R8A8UIntNormalized,1,item.Size);
   session=pool.CreateCaptureSession(item);
   try {session.IsCursorCaptureEnabled=false;}catch(Exception){}
   try {session.IsBorderRequired=false;}catch(Exception){}
   try {session.DirtyRegionMode=GraphicsCaptureDirtyRegionMode.ReportOnly;dirtyKnown=true;}catch(Exception){dirtyKnown=false;}
   pace=0;SetPace();
   pool.FrameArrived+=OnFrame;
   monitor=wanted;Left=info.Left;Top=info.Top;stale=false;Generation++;force=true;
   session.StartCapture();
   return true;
  }catch(Exception error) {
   // Lecture d'écran impossible sur cette machine : pas de flou, le verre reste simplement transparent.
   Stop(false);unavailable=true;Stall.Note("crashes.log","flou maison indisponible : "+error.Message);
   return false;
  }
 }

 static readonly Guid accessId=new("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1");
 // Sur un fil de travail, à chaque image où l'écran a changé : copie dans la surface que les verres floutent.
 static void OnFrame(Direct3D11CaptureFramePool sender,object _) {
  try {
   using var frame=sender.TryGetNextFrame();if(frame is null)return;
   if(frame.ContentSize.Width!=width||frame.ContentSize.Height!=height){stale=true;return;}
   lock(gate) {
    if(swap is null||context is null||!ReferenceEquals(sender,pool))return;
    frames++;
    if(photo==3)return;
    if(photo is 1 or 2)force=true;
    bool real=true,own=false;
    if(dirtyKnown) {
     try {
      real=false;
      foreach(var dirty in frame.DirtyRegions) {
       int left=dirty.X,top=dirty.Y,right=dirty.X+dirty.Width,bottom=dirty.Y+dirty.Height;bool self=false;
       foreach(var (l,t,r,b) in selves)if(Math.Abs(left-l)<=2&&Math.Abs(top-t)<=2&&Math.Abs(right-r)<=2&&Math.Abs(bottom-b)<=2){self=true;break;}
       if(self){own=true;continue;}
       foreach(var (l,t,r,b) in regions)if(left<r&&right>l&&top<b&&bottom>t){real=true;why=(left,top,right-left,bottom-top);break;}
       if(real)break;
      }
     }catch(Exception){real=true;}
    }
    if(!real&&!force) {
     // Rien de neuf derrière un verre. Si c'est l'écho de notre propre rafraîchissement, un vrai changement a pu
     // se cacher dedans : une dernière lecture sera faite une fois l'écran calme (voir Care).
     if(own&&lastReal)missed=true;
     return;
    }
    lastReal=real&&!force;force=false;copies++;nudgesInRow=0;lastCopy=Environment.TickCount64;
    var surfacePointer=MarshalInterface<IDirect3DSurface>.FromManaged(frame.Surface);
    var asked=Marshal.QueryInterface(surfacePointer,in accessId,out var access);Marshal.Release(surfacePointer);
    if(asked!=0)return;
    IntPtr texturePointer;var textureId=typeof(ID3D11Texture2D).GUID;
    var got=((delegate* unmanaged[Stdcall]<IntPtr,Guid*,IntPtr*,int>)(*(void***)access)[3])(access,&textureId,&texturePointer);Marshal.Release(access);
    if(got!=0)return;
    using var texture=new ID3D11Texture2D(texturePointer);
    using var back=swap.GetBuffer<ID3D11Texture2D>(0);
    // Copier tout l'écran à chaque image chargeait la carte graphique pour rien : seules les zones derrière un verre
    // sont copiées à chaque image ; l'écran entier seulement de temps en temps, ou quand un verre apparaît ou bouge.
    if(photo is 1 or 2){context.CopyResource(back,texture);photo++;}
    // Pendant un déplacement : tout l'écran, pour que le verre ne découvre jamais une vieille image.
    else if(Environment.TickCount64<dragUntil)context.CopyResource(back,texture);
    else foreach(var (left,top,right,bottom) in regions)context.CopySubresourceRegion(back,0,(uint)left,(uint)top,0,texture,0,new Vortice.Mathematics.Box(left,top,0,right,bottom,1));
    swap.Present(0,PresentFlags.None);
   }
  }catch(Exception) {stale=true;}
 }

 // Entretien (toutes les 300 ms, fil de l'interface) : dernière lecture après un changement peut-être manqué,
 // ou quand un verre a bougé sans que l'écran ne change. Recréer la réserve d'images fait arriver une image neuve.
 // Mode photo : la barre est normalement invisible sur les captures d'écran (sinon le verre flouterait sa propre image).
 // Tant que le fichier captures.on existe dans le dossier des réglages (10 minutes au plus), le fond flouté est figé
 // et la barre redevient visible sur les captures. Supprimer le fichier remet tout comme avant.
 static int photo;static bool photoShown;
 static void PhotoMode() {
  var wanted=false;
  try {
   var flag=System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"GlassDock","captures.on");
   if(System.IO.File.Exists(flag)) {
    if(DateTime.UtcNow-System.IO.File.GetLastWriteTimeUtc(flag)>TimeSpan.FromMinutes(10))System.IO.File.Delete(flag);
    else wanted=true;
   }
  }catch(Exception){}
  lock(gate) {
   if(wanted&&photo==0){photo=1;force=true;}
   if(!wanted&&photo!=0){photo=0;photoShown=false;force=true;}
   if(photo==3&&!photoShown){photoShown=true;foreach(var window in excluded)SetWindowDisplayAffinity(window,0);}
  }
 }
 internal static void Care() {
  if(!Shown)PhotoMode();
  SetPace();
  lock(gate) {
   if(pool is null||winrtDevice is null)return;
   var quiet=Environment.TickCount64-lastCopy>250;
   if((missed||force)&&quiet) {
    // Deux demandes restées sans image : on repart de zéro (Stale relance la lecture d'écran).
    if(nudgesInRow>=2){nudgesInRow=0;missed=false;stale=true;return;}
    missed=false;force=true;nudges++;nudgesInRow++;
    try {pool.Recreate(winrtDevice,DirectXPixelFormat.B8G8R8A8UIntNormalized,1,new Windows.Graphics.SizeInt32 {Width=width,Height=height});}catch(Exception){stale=true;}
   }
  }
  // Mesure à la demande : si le fichier blur-stats.on existe, écrit les compteurs dans blur-stats.txt.
  try {
   var folder=System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"GlassDock");
   if(Environment.TickCount64-statsAt>5000&&System.IO.File.Exists(System.IO.Path.Combine(folder,"blur-stats.on"))) {
    statsAt=Environment.TickCount64;
    System.IO.File.AppendAllText(System.IO.Path.Combine(folder,"blur-stats.txt"),$"{DateTime.Now:HH:mm:ss} images {frames} copies {copies} relances {nudges} zones {regions.Length} tri {dirtyKnown} cause {why} verre {(selves.Length>0?selves[0]:default)}\r\n");
   }
  }catch(Exception){}
 }
 static long statsAt;static (int,int,int,int) why;

 internal static void Stop(bool showAgain) {
  StopBehind();
  try {session?.Dispose();}catch(Exception){}
  try {pool?.Dispose();}catch(Exception){}
  lock(gate) {
   session=null;pool=null;Surface=null;
   try {swap?.Dispose();context?.Dispose();device?.Dispose();}catch(Exception){}
   swap=null;context=null;device=null;winrtDevice=null;monitor=IntPtr.Zero;
  }
  if(showAgain){foreach(var window in excluded)SetWindowDisplayAffinity(window,0);excluded.Clear();}
 }

 // Les fenêtres du dock ne doivent pas être lues avec l'écran, sinon chaque verre flouterait sa propre image.
 [DllImport("user32.dll")]static extern bool GetWindowDisplayAffinity(IntPtr window,out uint affinity);
 internal static void Exclude(IntPtr window) {
  if(window==IntPtr.Zero||photoShown)return;
  excluded.Add(window);
  // Relu à chaque fois : Windows réutilise les numéros de fenêtre.
  var wanted=Shown?0u:0x11u;
  if(!GetWindowDisplayAffinity(window,out var current)||current!=wanted)SetWindowDisplayAffinity(window,wanted);
 }
 [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr window);
 // Seulement les fenêtres réellement affichées : ne jamais toucher aux fenêtres de service cachées du programme.
 static bool ExcludeEach(IntPtr window,IntPtr _){if(IsWindowVisible(window))Exclude(window);return true;}
 internal static void ExcludeDockWindows(){if(photoShown)return;excluded.Clear();EnumThreadWindows(GetCurrentThreadId(),excludeEach,IntPtr.Zero);}
}
