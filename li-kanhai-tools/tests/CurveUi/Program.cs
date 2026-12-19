using System.Reflection;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
class Program
{
 [STAThread] static void Main(string[] args)
 {
  var assembly=Assembly.Load("🌰看海工具");
  var type=assembly.GetType("LiKanhaiTools.FakeNewsCurveWindow")!;
  var window=(Window)Activator.CreateInstance(type,new object[]{new int[]{1,10,25,45,60,70}})!;
  var grid=(Grid)window.Content;
  grid.Background=window.Background;
  void Layout(){grid.Measure(new Size(790,510));grid.Arrange(new Rect(0,0,790,510));grid.UpdateLayout();}
  Layout();
  var row=(System.Windows.Controls.Primitives.UniformGrid)grid.Children[2];
  var inputs=row.Children.Cast<StackPanel>().Select(p=>(TextBox)p.Children[1]).ToArray();
  var plot=grid.Children[1];var valuesField=plot.GetType().GetField("Values",BindingFlags.NonPublic|BindingFlags.Instance)!;
  inputs[2].Text="38";if(((int[])valuesField.GetValue(plot)!)[2]!=38)throw new Exception("numeric edit not synced");
  inputs[2].Text="101";if(((int[])valuesField.GetValue(plot)!)[2]!=38)throw new Exception("invalid edit accepted");
  inputs[2].Text="25";
  var values=(int[])valuesField.GetValue(plot)!;values[3]=58;
  plot.GetType().GetMethod("Notify",BindingFlags.NonPublic|BindingFlags.Instance)!.Invoke(plot,null);
  if(inputs[3].Text!="58")throw new Exception("plot edit not synced");
  values[3]=45;plot.GetType().GetMethod("Notify",BindingFlags.NonPublic|BindingFlags.Instance)!.Invoke(plot,null);
  Layout();var bmp=new RenderTargetBitmap(790,510,96,96,PixelFormats.Pbgra32);bmp.Render(grid);
  Directory.CreateDirectory(args[0]);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bmp));using(var f=File.Create(Path.Combine(args[0],"curve-editor.png")))encoder.Save(f);
  window.Close();Console.WriteLine("PASS: numeric edits, range rejection, plot-to-input updates and WPF layout render");
 }
}
