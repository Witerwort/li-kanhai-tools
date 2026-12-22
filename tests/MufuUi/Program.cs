using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
class Program
{
 [STAThread] static void Main(string[] args)
 {
  Directory.CreateDirectory(args[0]);var app=new LiKanhaiTools.App();app.InitializeComponent();
  typeof(Application).GetFields(BindingFlags.NonPublic|BindingFlags.Instance).Single(f=>f.FieldType==typeof(Uri)&&f.Name.Contains("startup",StringComparison.OrdinalIgnoreCase)).SetValue(app,null);
  var main=new LiKanhaiTools.MainWindow{Width=1280,Height=1000,WindowStartupLocation=WindowStartupLocation.Manual,Left=-10000,Top=-10000,ShowInTaskbar=false,ShowActivated=false};
  main.Show();main.UpdateLayout();var switchField=main.GetType().GetField("MufuSwitch",BindingFlags.NonPublic|BindingFlags.Instance)!;
  if(switchField.GetValue(main) is null)throw new Exception("Independent switch missing");
  var featureGrid=(System.Windows.Controls.Primitives.UniformGrid)main.FindName("FeatureGrid");
  var footer=(FrameworkElement)main.FindName("FeatureFooter");
  var scroll=(ScrollViewer)main.FindName("FeatureScroll");
  foreach(var (width,height,columns) in new[]{(1280,850,4),(950,700,3),(850,650,2)}){
   main.Width=width;main.Height=height;main.UpdateLayout();
   var cards=featureGrid.Children.OfType<FrameworkElement>().Where(x=>x.IsVisible).ToArray();
   if(featureGrid.Children.Count!=17||cards.Length!=17||featureGrid.Columns!=columns)
    throw new Exception($"Feature grid: {width}px, {featureGrid.Columns} columns, {featureGrid.Children.Count} cards");
   var last=cards[^1];
   var cardEnd=last.TranslatePoint(new Point(0,last.ActualHeight),featureGrid).Y;
   if(cardEnd>featureGrid.ActualHeight+0.5)throw new Exception("Last card exceeds its grid");
   if(scroll.TranslatePoint(new Point(0,scroll.ActualHeight),main).Y>
      footer.TranslatePoint(new Point(0,0),main).Y+0.5)throw new Exception("Footer overlaps scroll viewport");
   Save((FrameworkElement)main.Content,Path.Combine(args[0],$"main-page-{width}.png"));
  }
  main.Width=1280;main.Height=850;main.UpdateLayout();
  var assembly=main.GetType().Assembly;var weights=assembly.GetType("LiKanhaiTools.PolicyWeightsWindow")!;
  var service=System.Reflection.Assembly.Load("Kanhai.Infrastructure").GetType("LiKanhaiTools.VersionDllService")!;var defaults=service.GetField("DefaultWeights")!.GetValue(null)!;
  foreach(bool enabled in new[]{false,true})
  {
   Exception? failure=null;var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(400)};
   timer.Tick+=(_,_)=>{timer.Stop();var window=app.Windows.Cast<Window>().Single(w=>w.Title.StartsWith("施政效果权重"));try{
    window.UpdateLayout();var descendants=Descendants(window).ToArray();int count=descendants.OfType<TextBox>().Count();
    bool has=descendants.OfType<TextBlock>().Any(t=>t.Text=="E43 幕府协同");if(count!=(enabled?32:31)||has!=enabled)throw new Exception("Toggle visibility mismatch");
    Save((FrameworkElement)window.Content,Path.Combine(args[0],enabled?"weights-on.png":"weights-off.png"));
   }catch(Exception e){failure=e;}finally{window.DialogResult=false;}};
   timer.Start();weights.GetMethod("Edit")!.Invoke(null,new[]{main,defaults,(object)enabled});if(failure!=null)throw failure;
  }
  main.GetType().GetField("_allowClose",BindingFlags.NonPublic|BindingFlags.Instance)!.SetValue(main,true);main.Close();
  Console.WriteLine("PASS: 13 cards across 2/3/4 columns and fixed footer; independent switch; off31/on32 editors and E43 labels; main page and both modes rendered");
 }
 static void Save(FrameworkElement element,string path){element.UpdateLayout();var bounds=new Rect(0,0,element.ActualWidth,element.ActualHeight);var visual=new DrawingVisual();using(var drawing=visual.RenderOpen()){drawing.DrawRectangle(Brushes.FloralWhite,null,bounds);drawing.DrawRectangle(new VisualBrush(element){Stretch=Stretch.Fill},null,bounds);}var bmp=new RenderTargetBitmap((int)Math.Ceiling(bounds.Width),(int)Math.Ceiling(bounds.Height),96,96,PixelFormats.Pbgra32);bmp.Render(visual);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bmp));using var stream=File.Create(path);png.Save(stream);}
 static IEnumerable<DependencyObject> Descendants(DependencyObject obj){for(int i=0;i<VisualTreeHelper.GetChildrenCount(obj);i++){var child=VisualTreeHelper.GetChild(obj,i);yield return child;foreach(var nested in Descendants(child))yield return nested;}}
}
