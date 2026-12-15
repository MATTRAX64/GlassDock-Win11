using System.Runtime.InteropServices;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using Vortice.Direct3D11;
using Vortice.DXGI;
using WinRT;

namespace GlassDock;

// Barre visible sur les captures et les partages d'écran : lire l'écran entier montrerait la barre elle-même, que le verre
// flouterait en boucle. Ici on lit donc séparément le bureau (fond d'écran animé compris) et chaque fenêtre qui passe
// derrière un verre, puis on les empile dans le même ordre que Windows. Le verre montre ainsi ce qui est vraiment derrière lui.
internal static unsafe partial class ScreenBlur {
 const int MostWindows=6,Wider=40;
 sealed class Layer {
  public IntPtr Window;public int Left,Top,Width,Height;public long Seen;public bool Closed;
  public Direct3D11CaptureFramePool? Pool;public GraphicsCaptureSession? Session;public ID3D11Texture2D? Picture;
 }
 sealed class Stack {public readonly Dictionary<IntPtr,Layer> Layers=new();public readonly HashSet<IntPtr> Refused=new();public List<Layer> Order=new();public System.Threading.Timer? Timer;public uint Interface;public double Pace;public int Busy;public long Last;public volatile bool Again;}
 static Stack? behind;static bool behindChanged;static long movedAt;

 [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr FindWindowW(string className,string? title);
 [DllImport("user32.dll")]static extern bool EnumWindows(EnumProc callback,IntPtr parameter);
 [DllImport("user32.dll")]static extern bool IsIconic(IntPtr window);
 [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr window,out uint process);
 [DllImport("user32.dll",EntryPoint="GetWindowLongW")]static extern int WindowStyle(IntPtr window,int index);
 [DllImport("user32.dll")]static extern bool GetLayeredWindowAttributes(IntPtr window,out uint key,out byte alpha,out uint flags);
 [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetClassNameW(IntPtr window,char[] name,int size);
 [StructLayout(LayoutKind.Sequential)]struct WindowArea {public int Left,Top,Right,Bottom;}
 [DllImport("user32.dll")]static extern bool GetWindowRect(IntPtr window,out WindowArea area);
 [DllImport("dwmapi.dll",EntryPoint="DwmGetWindowAttribute")]static extern int WindowBounds(IntPtr window,int attribute,out WindowArea area,int size);
 [DllImport("dwmapi.dll",EntryPoint="DwmGetWindowAttribute")]static extern int WindowCloaked(IntPtr window,int attribute,out int cloaked,int size);

 static void StartBehind() {
  var stack=new Stack {Interface=GetCurrentThreadId()};
  stack.Timer=new System.Threading.Timer(_=>BehindTick(stack));
  lock(gate){behind=stack;behindChanged=true;}
  stack.Timer.Change(0,System.Threading.Timeout.Infinite);
 }
 // Un verre a bougé : on refait l'image tout de suite, sans attendre le prochain battement.
 static void BehindNow(){if(behind is not {} stack)return;try {stack.Timer?.Change((int)Math.Clamp(stack.Last+15-Environment.TickCount64,0,15),System.Threading.Timeout.Infinite);}catch(ObjectDisposedException){}}
 static void StopBehind() {
  Stack? stack;lock(gate){stack=behind;behind=null;}
  if(stack is null)return;
  stack.Timer?.Dispose();
  List<Layer> layers;lock(gate){layers=stack.Layers.Values.ToList();stack.Layers.Clear();stack.Order.Clear();}
  foreach(var layer in layers)Close(layer);
 }
 static void Close(Layer layer) {
  lock(gate){layer.Closed=true;layer.Picture?.Dispose();layer.Picture=null;}
  // Hors du verrou : Windows peut attendre la fin d'une image en cours de livraison.
  try {layer.Session?.Dispose();}catch(Exception){}
  try {layer.Pool?.Dispose();}catch(Exception){}
 }

 // Un battement : 10 fois par seconde au repos, 24 pendant une animation de la barre.
 static void BehindTick(Stack stack) {
  if(System.Threading.Interlocked.Exchange(ref stack.Busy,1)==1){stack.Again=true;return;}
  stack.Again=false;stack.Last=Environment.TickCount64;var rate=Rate();
  try {
   (int Left,int Top,int Right,int Bottom)[] glasses;
   lock(gate){if(!ReferenceEquals(behind,stack))return;
    // Pendant qu'un verre bouge : tout l'écran, pour qu'il ne découvre jamais une vieille image. Sinon juste autour des verres.
    glasses=regions.Length>0&&Environment.TickCount64-movedAt<600?new[]{(0,0,width,height)}:regions.Select(g=>(Math.Max(0,g.Item1-Wider),Math.Max(0,g.Item2-Wider),Math.Min(width,g.Item3+Wider),Math.Min(height,g.Item4+Wider))).ToArray();}
   var info=new MonitorInfo {Size=sizeof(MonitorInfo)};
   if(!GetMonitorInfoW(monitor,ref info)||info.Right-info.Left!=width||info.Bottom-info.Top!=height||info.Left!=Left||info.Top!=Top){stale=true;return;}
   var now=Environment.TickCount64;var found=glasses.Length==0?new List<(IntPtr,WindowArea)>():WindowsBehind(glasses,stack.Interface);
   var order=new List<Layer>();
   for(int i=found.Count-1;i>=0;i--) {
    var (window,area)=found[i];
    if(!stack.Layers.TryGetValue(window,out var layer)) {
     if(stack.Refused.Contains(window))continue;
     layer=Open(window);
     if(layer is null){stack.Refused.Add(window);continue;}
     lock(gate) {
      if(ReferenceEquals(behind,stack)){stack.Layers[window]=layer;behindChanged=true;}
     }
     if(!ReferenceEquals(behind,stack)){Close(layer);return;}
    }
    if(layer.Left!=area.Left||layer.Top!=area.Top){layer.Left=area.Left;layer.Top=area.Top;behindChanged=true;}
    layer.Seen=now;order.Add(layer);
   }
   if(stack.Pace!=rate){stack.Pace=rate;foreach(var layer in stack.Layers.Values)try {if(layer.Session is not null)layer.Session.MinUpdateInterval=TimeSpan.FromMilliseconds(1000/rate);}catch(Exception){}}
   // Une fenêtre partie n'est plus lue après 2 secondes (pas tout de suite : elle revient souvent).
   foreach(var old in stack.Layers.Values.Where(layer=>now-layer.Seen>2000).ToList()){lock(gate)stack.Layers.Remove(old.Window);Close(old);}
   lock(gate) {
    if(!ReferenceEquals(behind,stack))return;
    if(!order.SequenceEqual(stack.Order)){stack.Order=order;behindChanged=true;}
    if(behindChanged||force){behindChanged=force=false;Compose(stack.Order,glasses);}
   }
  }catch(Exception error){Stall.Note("crashes.log","flou (barre visible) : "+error.Message);stale=true;}
  finally {System.Threading.Interlocked.Exchange(ref stack.Busy,0);try {if(ReferenceEquals(behind,stack))stack.Timer?.Change(stack.Again?15:(int)(1000/rate),System.Threading.Timeout.Infinite);}catch(ObjectDisposedException){}}
 }

 // Les fenêtres qui touchent un verre, de la plus haute à la plus basse, puis le bureau.
 static List<(IntPtr,WindowArea)> WindowsBehind((int Left,int Top,int Right,int Bottom)[] glasses,uint own) {
  var found=new List<(IntPtr,WindowArea)>();var covered=false;var name=new char[64];
  EnumWindows((window,_)=> {
   if(!IsWindowVisible(window)||IsIconic(window)||GetWindowThreadProcessId(window,out var _)==own)return true;
   var style=WindowStyle(window,-20);
   if((style&(0x20|0x80))!=0)return true;// transparente aux clics ou fenêtre-outil : surcouches, bulles
   if((style&0x80000)!=0&&(!GetLayeredWindowAttributes(window,out var _,out var alpha,out var flags)||(flags&1)!=0||((flags&2)!=0&&alpha<255)))return true;// à moitié transparente
   if(WindowCloaked(window,14,out var cloaked,4)==0&&cloaked!=0)return true;
   if(WindowBounds(window,9,out var area,16)!=0&&!GetWindowRect(window,out area))return true;
   int left=area.Left-Left,top=area.Top-Top,right=area.Right-Left,bottom=area.Bottom-Top;
   if(!glasses.Any(g=>left<g.Right&&right>g.Left&&top<g.Bottom&&bottom>g.Top))return true;
   var text=new string(name,0,GetClassNameW(window,name,name.Length));
   if(text is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd")return true;
   found.Add((window,area));
   covered=glasses.All(g=>left<=g.Left&&right>=g.Right&&top<=g.Top&&bottom>=g.Bottom);
   return !covered&&found.Count<MostWindows;
  },IntPtr.Zero);
  var desktop=FindWindowW("Progman",null);
  if(!covered&&desktop!=IntPtr.Zero&&GetWindowRect(desktop,out var whole))found.Add((desktop,whole));
  return found;
 }

 static Layer? Open(IntPtr window) {
  var layer=new Layer {Window=window};
  try {
   IDirect3DDevice? graphics;lock(gate)graphics=winrtDevice;
   if(graphics is null)return null;
   var interop=WinRtValue.Factory("Windows.Graphics.Capture.GraphicsCaptureItem",new Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356"));
   var itemId=new Guid("79C3F95B-31F7-4EC2-A464-632EF5D30760");IntPtr pointer;
   var made=((delegate* unmanaged[Stdcall]<IntPtr,IntPtr,Guid*,IntPtr*,int>)(*(void***)interop)[3])(interop,window,&itemId,&pointer);
   Marshal.Release(interop);if(made!=0)return null;
   var item=GraphicsCaptureItem.FromAbi(pointer);Marshal.Release(pointer);
   layer.Width=Math.Max(1,item.Size.Width);layer.Height=Math.Max(1,item.Size.Height);
   layer.Pool=Direct3D11CaptureFramePool.CreateFreeThreaded(graphics,DirectXPixelFormat.B8G8R8A8UIntNormalized,1,new Windows.Graphics.SizeInt32 {Width=layer.Width,Height=layer.Height});
   layer.Session=layer.Pool.CreateCaptureSession(item);
   try {layer.Session.IsCursorCaptureEnabled=false;}catch(Exception){}
   try {layer.Session.IsBorderRequired=false;}catch(Exception){}
   try {layer.Session.MinUpdateInterval=TimeSpan.FromMilliseconds(1000/RestRate);}catch(Exception){}
   layer.Pool.FrameArrived+=(pool,_)=>Store(layer,pool);
   layer.Session.StartCapture();
   return layer;
  }catch(Exception){Close(layer);return null;}
 }

 // Garde une copie de la dernière image d'une fenêtre (sur un fil de travail).
 static void Store(Layer layer,Direct3D11CaptureFramePool pool) {
  try {
   using var frame=pool.TryGetNextFrame();if(frame is null)return;
   var size=frame.ContentSize;bool resized=false;
   lock(gate) {
    if(layer.Closed||context is null||device is null)return;
    var surface=MarshalInterface<IDirect3DSurface>.FromManaged(frame.Surface);
    var asked=Marshal.QueryInterface(surface,in accessId,out var access);Marshal.Release(surface);
    if(asked!=0)return;
    IntPtr pointer;var textureId=typeof(ID3D11Texture2D).GUID;
    var got=((delegate* unmanaged[Stdcall]<IntPtr,Guid*,IntPtr*,int>)(*(void***)access)[3])(access,&textureId,&pointer);Marshal.Release(access);
    if(got!=0)return;
    using var texture=new ID3D11Texture2D(pointer);
    var shape=texture.Description;
    if(layer.Picture is null||layer.Picture.Description.Width!=shape.Width||layer.Picture.Description.Height!=shape.Height) {
     layer.Picture?.Dispose();
     shape.Usage=ResourceUsage.Default;shape.CPUAccessFlags=CpuAccessFlags.None;shape.MiscFlags=ResourceOptionFlags.None;shape.BindFlags=BindFlags.ShaderResource;
     layer.Picture=device.CreateTexture2D(shape);
    }
    context.CopyResource(layer.Picture,texture);behindChanged=true;frames++;
    if(size.Width>0&&size.Height>0&&(size.Width!=layer.Width||size.Height!=layer.Height)){layer.Width=size.Width;layer.Height=size.Height;resized=true;}
   }
   if(resized&&winrtDevice is {} graphics)pool.Recreate(graphics,DirectXPixelFormat.B8G8R8A8UIntNormalized,1,size);
  }catch(Exception){}// fenêtre fermée entre-temps
 }

 // Empile les images derrière chaque verre. Appelé sous le verrou.
 static void Compose(List<Layer> order,(int Left,int Top,int Right,int Bottom)[] glasses) {
  if(swap is null||context is null)return;
  using var back=swap.GetBuffer<ID3D11Texture2D>(0);
  foreach(var glass in glasses)foreach(var layer in order) {
   if(layer.Picture is null)continue;
   var shape=layer.Picture.Description;int x=layer.Left-Left,y=layer.Top-Top;
   int left=Math.Max(glass.Left,x),top=Math.Max(glass.Top,y),right=Math.Min(glass.Right,x+Math.Min((int)shape.Width,layer.Width)),bottom=Math.Min(glass.Bottom,y+Math.Min((int)shape.Height,layer.Height));
   if(right>left&&bottom>top)context.CopySubresourceRegion(back,0,(uint)left,(uint)top,0,layer.Picture,0,new Vortice.Mathematics.Box(left-x,top-y,0,right-x,bottom-y,1));
  }
  copies++;
  swap.Present(0,PresentFlags.None);
 }
}
