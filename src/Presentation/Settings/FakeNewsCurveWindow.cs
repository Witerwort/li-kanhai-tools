using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using TextBox = System.Windows.Controls.TextBox;
using Point = System.Windows.Point;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using Pen = System.Windows.Media.Pen;
using Orientation = System.Windows.Controls.Orientation;
namespace LiKanhaiTools;

internal sealed class FakeNewsCurveWindow : Window
{
    private readonly CurvePlot _plot;
    private readonly TextBox[] _inputs = new TextBox[6];
    private bool _sync;
    private int[]? _result;
    public FakeNewsCurveWindow(int[] values)
    {
        Title="伪报成功率曲线";Width=850;Height=620;MinWidth=700;MinHeight=540;
        ThemeBrush.ThemeWindow(this);WindowStartupLocation=WindowStartupLocation.CenterOwner;
        var grid=new Grid{Margin=new Thickness(24)};
        foreach(var h in new[]{GridLength.Auto,new GridLength(1,GridUnitType.Star),GridLength.Auto,GridLength.Auto,GridLength.Auto})grid.RowDefinitions.Add(new RowDefinition{Height=h});
        Content=grid;
        var intro=new TextBlock{Text="拖动圆点上下调整成功率，也可在下方输入整数。节点间分段线性过渡。",TextWrapping=TextWrapping.Wrap,FontSize=15,Margin=new Thickness(0,0,0,12)};grid.Children.Add(intro);
        _plot=new CurvePlot((int[])values.Clone()){MinHeight=260};Grid.SetRow(_plot,1);grid.Children.Add(_plot);
        var row=new System.Windows.Controls.Primitives.UniformGrid{Columns=6,Margin=new Thickness(0,10,0,10)};Grid.SetRow(row,2);grid.Children.Add(row);
        for(int i=0;i<6;i++){
            int index=i;var panel=new StackPanel{Margin=new Thickness(5)};row.Children.Add(panel);
            panel.Children.Add(new TextBlock{Text=$"智力差 {CurvePlot.Xs[i]:+0;-0;0}",HorizontalAlignment=System.Windows.HorizontalAlignment.Center});
            var box=new TextBox{Text=values[i].ToString(),MinHeight=36,Padding=new Thickness(5),FontSize=14,Margin=new Thickness(0,6,0,0),HorizontalContentAlignment=System.Windows.HorizontalAlignment.Center,ToolTip="基础成功率，1～100%"};_inputs[i]=box;panel.Children.Add(box);
            box.TextChanged+=(_,_)=>{if(_sync)return;if(SettingsGuard.TryCurvePoint(box.Text, out int n)){_plot.Values[index]=n;_plot.InvalidateVisual();box.ClearValue(BorderBrushProperty);}else box.BorderBrush=Brushes.Red;};
        }
        _plot.Changed += changed =>
        {
            _sync = true;
            try
            {
                for (int i = 0; i < _inputs.Length; i++)
                {
                    if (changed is not null && changed != i) continue;
                    _inputs[i].Text = _plot.Values[i].ToString();
                    _inputs[i].ClearValue(BorderBrushProperty);
                }
            }
            finally { _sync = false; }
        };
        var note=new TextBlock{Text="显示基础成功率（1～100%）。区间两端延用端点值，游戏内截去小数，再加个性加成。最终上限为70%与最高节点中较大者。目标计算智力≥100仍免疫；AI下令门槛仍为35%。保存并重启游戏后生效。",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,14)};ThemeBrush.Bind(note,TextBlock.ForegroundProperty,"KanhaiTextSecondaryBrush");Grid.SetRow(note,3);grid.Children.Add(note);
        var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=System.Windows.HorizontalAlignment.Right};Grid.SetRow(buttons,4);grid.Children.Add(buttons);
        void Button(string text,Action action,string styleKey){var b=new System.Windows.Controls.Button{Content=text,Padding=new Thickness(16,8,16,8),Margin=new Thickness(6,0,0,0)};ThemeBrush.ApplyStyle(b,styleKey);b.Click+=(_,_)=>action();buttons.Children.Add(b);}
        Button("恢复默认", () =>
        {
            SettingsGuard.CurveDefaults(VersionDllService.DefaultFakeNewsPoints).CopyTo(_plot.Values, 0);
            _plot.Notify();
        }, "KanhaiSecondaryButton");
        Button("取消",()=>DialogResult=false, "KanhaiSecondaryButton");
        Button("使用此曲线", () =>
        {
            if (!SettingsGuard.TryCurve(_inputs.Select(input => input.Text).ToArray(), out var points))
            {
                System.Windows.MessageBox.Show(this, "请输入1～100的整数成功率。");
                return;
            }
            _result = points;
            DialogResult = true;
        }, "KanhaiPrimaryButton");
    }
    public static int[]? Edit(Window owner,int[] values){var w=new FakeNewsCurveWindow(values){Owner=owner};return w.ShowDialog()==true?w._result:null;}
}

internal sealed class CurvePlot : FrameworkElement
{
    internal static readonly int[] Xs=[-5,0,10,20,30,40];
    internal int[] Values;internal event Action<int?>? Changed;
    private int _drag=-1;
    internal CurvePlot(int[] values){Values=values;Focusable=true;Cursor=System.Windows.Input.Cursors.Hand;AutomationPropertiesName();}
    private void AutomationPropertiesName()=>System.Windows.Automation.AutomationProperties.SetName(this,"拖动伪报成功率曲线节点");
    private double W=>Math.Max(1,ActualWidth-92);private double H=>Math.Max(1,ActualHeight-62);
    private Point At(int i)=>new(56+(Xs[i]+5)*W/45,18+(100-Values[i])*H/100);
    internal void Notify() => NotifyPoint(null);
    private void NotifyPoint(int? changed){InvalidateVisual();Changed?.Invoke(changed);}
    private Brush ResolveBrush(string key, Brush fallback) => TryFindResource(key) as Brush ?? fallback;
    private void Label(DrawingContext dc,string s,double x,double y,Brush? color=null){var t=new FormattedText(s,CultureInfo.CurrentCulture,System.Windows.FlowDirection.LeftToRight,new Typeface("Microsoft YaHei UI"),12,color??ResolveBrush("KanhaiTextSecondaryBrush",Brushes.DimGray),VisualTreeHelper.GetDpi(this).PixelsPerDip);dc.DrawText(t,new Point(x,y));}
    protected override void OnRender(DrawingContext dc){base.OnRender(dc);var bg=ResolveBrush("KanhaiCardBrush",Brushes.White);var gridBrush=ResolveBrush("KanhaiBorderBrush",Brushes.Gainsboro);var accent=ResolveBrush("KanhaiAccentBrush",new SolidColorBrush(Color.FromRgb(225,133,47)));var text=ResolveBrush("KanhaiTextBrush",Brushes.SaddleBrown);dc.DrawRectangle(bg,new Pen(gridBrush,1),new Rect(RenderSize));
        for(int n=0;n<=100;n+=20){double y=18+(100-n)*H/100;dc.DrawLine(new Pen(gridBrush,1),new Point(56,y),new Point(56+W,y));Label(dc,$"{n}%",8,y-8);}
        double threshold=18+65*H/100;var warnBrush=ResolveBrush("KanhaiTealBrush",Brushes.DarkGoldenrod);dc.DrawLine(new Pen(warnBrush,1){DashStyle=DashStyles.Dash},new Point(56,threshold),new Point(56+W,threshold));Label(dc,"AI门槛 35%",60,threshold-20,warnBrush);
        var geometry=new StreamGeometry();using(var c=geometry.Open()){c.BeginFigure(At(0),false,false);for(int i=1;i<6;i++)c.LineTo(At(i),true,false);}dc.DrawGeometry(null,new Pen(accent,3){LineJoin=PenLineJoin.Round},geometry);
        for(int i=0;i<6;i++){var p=At(i);dc.DrawEllipse(bg,new Pen(accent,3),p,7,7);Label(dc,$"{Values[i]}%",p.X-12,Math.Max(0,p.Y-25),text);Label(dc,Xs[i].ToString(),p.X-7,18+H+10);}
    }
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e){base.OnMouseLeftButtonDown(e);var p=e.GetPosition(this);for(int i=0;i<6;i++)if((p-At(i)).Length<18){_drag=i;Focus();CaptureMouse();e.Handled=true;break;}}
    protected override void OnMouseMove(System.Windows.Input.MouseEventArgs e){base.OnMouseMove(e);if(_drag<0)return;Values[_drag]=(int)Math.Clamp(Math.Round(100-(e.GetPosition(this).Y-18)*100/H),1,100);NotifyPoint(_drag);e.Handled=true;}
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e){base.OnMouseLeftButtonUp(e);if(_drag<0)return;_drag=-1;ReleaseMouseCapture();e.Handled=true;}
    protected override void OnLostMouseCapture(System.Windows.Input.MouseEventArgs e){_drag=-1;base.OnLostMouseCapture(e);}
}
