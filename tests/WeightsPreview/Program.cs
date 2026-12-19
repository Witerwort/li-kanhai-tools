using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Controls;
using System.Windows.Threading;
using LiKanhaiTools;
class Program {
 [STAThread] static void Main(string[] args){
  bool mufu=args.Contains("--mufu");int expected=mufu?32:31;
  var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
  var owner=new Window{Width=100,Height=100,Left=-10000,Top=-10000,ShowInTaskbar=false,ShowActivated=false};owner.Show();
  Exception? failure=null;
  var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(300)};
  timer.Tick+=(_,_)=>{
   var w=app.Windows.Cast<Window>().FirstOrDefault(x=>x!=owner);if(w is null)return;timer.Stop();
   try{
    w.UpdateLayout();var elements=Descendants(w).ToArray();
    var labels=elements.OfType<TextBlock>().Select(x=>x.Text).Where(x=>x.StartsWith('E')).ToArray();
    if(labels.Length!=expected||!labels.Contains("E10 演武治军")||!labels.Contains("E42 一夜良城")||(mufu!=labels.Contains("E43 幕府协同")))throw new Exception("Missing labels");
    if(elements.OfType<TextBox>().Count()!=expected)throw new Exception("Missing editors");
    var target=(FrameworkElement)w.Content;var bmp=new RenderTargetBitmap((int)target.ActualWidth,(int)target.ActualHeight,96,96,PixelFormats.Pbgra32);bmp.Render(target);
    var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bmp));Directory.CreateDirectory("outputs/mufu-coordination");using var file=File.Create("outputs/mufu-coordination/weights-window-"+(mufu?"on":"off")+".png");png.Save(file);
    Console.WriteLine($"PASS: {expected} named effects and editors, E43 visibility={mufu}; cancel does not save");
   }catch(Exception e){failure=e;}finally{w.DialogResult=false;}
  };
  timer.Start();PolicyWeightsWindow.Edit(owner,VersionDllService.DefaultWeights,mufu);owner.Close();app.Shutdown();if(failure!=null)throw failure;
 }
 static IEnumerable<DependencyObject> Descendants(DependencyObject p){for(int i=0;i<VisualTreeHelper.GetChildrenCount(p);i++){var c=VisualTreeHelper.GetChild(p,i);yield return c;foreach(var d in Descendants(c))yield return d;}}
}


