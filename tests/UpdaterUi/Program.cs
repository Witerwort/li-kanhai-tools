using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.IO;
class Program {
 [STAThread] static void Main() {
  var hidden = BindingFlags.Instance | BindingFlags.NonPublic;
  var app=(LiKanhaiTools.App)typeof(LiKanhaiTools.App).GetConstructor(hidden,null,[typeof(bool)],null)!.Invoke([false]);
  app.InitializeComponent();
  app.ShutdownMode=ShutdownMode.OnExplicitShutdown;
  app.Dispatcher.Invoke(()=>{},System.Windows.Threading.DispatcherPriority.ApplicationIdle);
  if(app.Windows.Count!=0||app.MainWindow!=null)throw new Exception("Unwanted startup");
  int calls=0;
  var ctor=typeof(LiKanhaiTools.MainWindow).GetConstructors(hidden).Single(c=>c.GetParameters().Length==8);
  var main=(LiKanhaiTools.MainWindow)ctor.Invoke([Environment.CurrentDirectory,
    (Func<Task<(string?,bool)>>)(()=>{calls++;return Task.FromResult<(string?,bool)>((null,false));}),
    (Func<string,int>)(_=>{calls++;return 0;}),(Action<string>)(_=>calls++),(Func<bool>)(()=>{calls++;return true;}),
    (Func<string,IProgress<int>,CancellationToken,Task<string>>)((_,_,_)=>{calls++;return Task.FromResult("fake");}),
    (Action<string>)(_=>calls++),(Action<string>)(_=>calls++)]);
  main.Width=1280;main.Height=850;main.Left=-10000;main.Top=-10000;main.ShowInTaskbar=false;main.ShowActivated=false;
  main.Show();main.UpdateLayout();
  var flags=BindingFlags.NonPublic|BindingFlags.Instance;
  foreach(var name in new[]{"CheckUpdateButton","InstallUpdateButton","UpdateHint"})
   if(main.GetType().GetField(name,flags)?.GetValue(main) is null)throw new Exception(name+" missing");
  var check=(Button)main.GetType().GetField("CheckUpdateButton",flags)!.GetValue(main)!;
  if(!check.IsVisible||check.ActualWidth<60||check.ActualHeight<20)throw new Exception("Update button clipped");
  var element=(FrameworkElement)main.Content;
  var visual=new DrawingVisual();
  using(var drawing=visual.RenderOpen())drawing.DrawRectangle(new VisualBrush(element),null,new Rect(0,0,element.ActualWidth,element.ActualHeight));
  var bitmap=new RenderTargetBitmap((int)element.ActualWidth,(int)element.ActualHeight,96,96,PixelFormats.Pbgra32);bitmap.Render(visual);
  var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bitmap));
  Directory.CreateDirectory("outputs/auto-update-1.1.13");
  using(var stream=File.Create("outputs/auto-update-1.1.13/ui.png"))png.Save(stream);
  var assembly=main.GetType().Assembly;
  var releaseType=System.Reflection.Assembly.Load("Kanhai.Infrastructure").GetType("LiKanhaiTools.UpdateRelease")!;
  var release=Activator.CreateInstance(releaseType,new object?[]{"1.1.14",2026110601L,"https://li-miaomiao-tools.coops859.chatgpt.site/download/test.zip",new string('a',64),100L,new string('更',1700),null,null,null,null,null,null})!;
  var prompt=assembly.GetType("LiKanhaiTools.UpdatePrompt")!.GetMethod("Show",BindingFlags.NonPublic|BindingFlags.Static)!;
  foreach(var label in new[]{"忽略此版本","稍后再说","下载并自动更新"}){
   Exception? failure=null;
   var timer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(150)};
   timer.Tick+=(_,_)=>{
    timer.Stop();
    try{
     var window=app.Windows.Cast<Window>().Single(w=>w.Title=="发现新版本 1.1.14");
     var panel=(DockPanel)window.Content;
     if(window.Height>250||panel.Children.OfType<TextBlock>().Any(t=>t.Text.Length>100))throw new Exception("Update notice too large");
     var buttons=panel.Children.OfType<StackPanel>().Single().Children.OfType<Button>().ToArray();
     if(buttons.Length!=3)throw new Exception("Missing choice");
     buttons.Single(b=>(string)b.Content==label).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }catch(Exception e){failure=e;foreach(var w in app.Windows.Cast<Window>().Where(w=>w!=main).ToArray())w.Close();}
   };
   timer.Start();
   var result=prompt.Invoke(null,new object?[]{main,release})!.ToString();
   if(failure!=null)throw failure;
   var expected=label=="忽略此版本"?"Ignore":label=="稍后再说"?"Later":"Install";
   if(result!=expected)throw new Exception("Wrong choice "+result);
  }
  if(calls!=0)throw new Exception("Unexpected update workflow");
  Console.WriteLine("PASS production update notes dialog and all three choice buttons");
  main.GetType().GetField("_allowClose",flags)!.SetValue(main,true);main.Close();
  Console.WriteLine("PASS production WPF update controls and screenshot at 1280x850");
 }
}
