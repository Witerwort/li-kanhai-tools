using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.IO;
class Program
{
 [STAThread] static void Main(string[] args)
 {
  var app = CreateOfflineApp();
  if (args is ["--startup-only"]) return;
  Directory.CreateDirectory(args[0]);var type=Assembly.Load("Kanhai.Infrastructure").GetType("LiKanhaiTools.PolicyCapacity")!;
  var value=Activator.CreateInstance(type)!;var initial=(int[])type.GetProperty("Initial")!.GetValue(value)!;initial[0]=0;
  var path=Path.GetFullPath(Path.Combine(args[0],"fixture.json"));File.WriteAllText(path,"{\"existing\":true}");
  type.GetMethod("Save")!.Invoke(null,new[]{path,value});var loaded=type.GetMethod("Load")!.Invoke(null,new[]{path})!;
  if(((int[])type.GetProperty("Initial")!.GetValue(loaded)!)[0]!=0||!File.ReadAllText(path).Contains("existing"))throw new Exception("Round trip or unknown config preservation failed");
  string invalid=Path.Combine(args[0],"invalid.json");
  foreach(string bad in new[]{"[]","null","{broken","123"})
  {
   File.WriteAllText(invalid,bad);
   try { type.GetMethod("Save")!.Invoke(null,new[]{invalid,value}); throw new Exception("Invalid configuration was overwritten"); }
   catch(TargetInvocationException e) when(e.InnerException is InvalidDataException or System.Text.Json.JsonException) { }
   if(File.ReadAllText(invalid)!=bad)throw new Exception("Changed invalid configuration");
  }
  initial[0]=8;if((bool)type.GetMethod("Valid")!.Invoke(value,null)!)throw new Exception("Invalid initial accepted");
  var owner=new Window{Style=new Style(typeof(Window)),Width=1,Height=1,Left=-10000,Top=-10000,ShowInTaskbar=false};owner.Show();
  Exception? failure=null;var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(500)};
  timer.Tick+=(_,_)=>{timer.Stop();var window=app.Windows.Cast<Window>().First(w=>w.Title=="施政格子数量");try{
   var root=(DockPanel)window.Content;root.Measure(new Size(864,720));root.Arrange(new Rect(0,0,864,720));root.UpdateLayout();
   var grid=(Grid)((ScrollViewer)root.Children[root.Children.Count-1]).Content;
   foreach(var box in grid.Children.OfType<TextBox>()) {
    box.ApplyTemplate();box.UpdateLayout();
    var content=(ScrollViewer?)box.Template.FindName("PART_ContentHost",box);
    if(content is null || content.ViewportHeight<16)throw new Exception("Text content clipped by production style");
   }
   if(grid.Children.OfType<TextBox>().Count()!=60)throw new Exception("Missing capacity controls");
   var inputs = grid.Children.OfType<TextBox>().ToArray();
   inputs[0].Text = int.MaxValue.ToString();
   inputs[1].Text = "1";
   var total = grid.Children.OfType<TextBlock>().Single(t => Grid.GetRow(t) == 1 && Grid.GetColumn(t) == 7);
   if(total.Text != "—") throw new Exception("Overflowing input must not produce a misleading total");
   inputs[0].Text = "2";
   inputs[1].Text = "3";
   if(total.Text != inputs.Take(5).Sum(box => int.Parse(box.Text)).ToString())
       throw new Exception("Valid row must recover its total");
   var image=new RenderTargetBitmap(864,720,96,96,PixelFormats.Pbgra32);image.Render(root);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(image));using(var file=File.Create(Path.Combine(args[0],"capacity-window.png")))png.Save(file);
  }catch(Exception ex){failure=ex;}finally{window.Close();}};
  timer.Start();Assembly.Load("🌰看海工具").GetType("LiKanhaiTools.PolicyCapacityDialog")!.GetMethod("Edit")!.Invoke(null,new object[]{owner,path});owner.Close();if(failure!=null)throw failure;
  Console.WriteLine("PASS: capacity validation, config round trip and preservation, 60 controls and rendered window");
 }

    // Keep the production resource assembly. Only automatic shell launch is disabled.
    private static LiKanhaiTools.App CreateOfflineApp()
    {
        var constructor = typeof(LiKanhaiTools.App).GetConstructor(
            BindingFlags.NonPublic | BindingFlags.Instance, null, [typeof(bool)], null)
            ?? throw new MissingMethodException("Missing isolated App constructor");
        var app = (LiKanhaiTools.App)constructor.Invoke([false]);
        int startups = 0;
        app.Startup += (_, _) => startups++;
        app.InitializeComponent();
        app.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        if (startups != 1 || app.MainWindow is not null || app.Windows.Count != 0 || !app.Resources.Contains("Ink"))
            throw new InvalidOperationException("Test startup must load resources without opening the shell");
        Console.WriteLine("PASS isolated WPF startup without shell");
        return app;
    }
}
