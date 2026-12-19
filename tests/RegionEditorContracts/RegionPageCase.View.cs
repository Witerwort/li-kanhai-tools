using LiKanhaiTools;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Threading;

internal sealed partial class RegionPageCase
{
    private OrthographicCamera Camera => Field<OrthographicCamera>("_camera");
    private ComboBox Metric => Get<ComboBox>("MetricBox");

    internal void Metrics()
    {
        var items = Metric.Items.Cast<ComboBoxItem>().Select(i => i.Content);
        Check(items.SequenceEqual(new[] { "都市圈","金钱","粮食","募兵" }), "metric order");
        Check(Metric.SelectedIndex == 0 && Field<string>("_metric") == "都市圈", "metric initial");
        ColorCase(1, 143, 138);
    }

    internal void ColorCase(int index, byte red, byte green)
    {
        string title = new[] { "都市圈", "金钱", "粮食", "募兵" }[index];
        Metric.SelectedIndex = index == 0 ? 1 : 0;
        Metric.SelectedIndex = index;
        Check(Field<string>("_metric") == title && Get<TextBlock>("LegendLabel").Text.Contains(title), "legend");
        var models = Field<Dictionary<int, List<GeometryModel3D>>>("_regionModels");
        var material = (MaterialGroup)models[11].Single().Material;
        var brush = (SolidColorBrush)((DiffuseMaterial)material.Children[0]).Brush;
        Check(brush.Color == Color.FromRgb(red, green, index == 0 ? (byte)125 : (byte)91), "region color");
        Check(Atlas.SelectedId == 1 && !page.HasPendingChanges, "view only");
    }

    internal void TopDown()
    {
        var box = Get<CheckBox>("TopDownBox");
        box.IsChecked = true;
        Check(Math.Abs(Camera.LookDirection.Z) < 2, "vertical");
        box.IsChecked = false;
        Check(Camera.LookDirection.Z < -200, "tilted");
    }

    internal void Motion()
    {
        var box = Get<CheckBox>("MotionBox");
        var timer = Field<DispatcherTimer>("_timer");
        box.IsChecked = false;
        box.IsChecked = true;
        Check(Field<bool>("_animate") && !timer.IsEnabled, "motion armed while detached");
        box.IsChecked = false;
        Check(!Field<bool>("_animate") && !Field<bool>("_flying") && !timer.IsEnabled, "motion off");
    }

    internal void Zoom(string title, double factor)
    {
        double start = Camera.Width;
        Click(title);
        Check(Math.Abs(Camera.Width - start * factor) < .001, "zoom factor");
        for (int i = 0; i < 25; i++) Click(title);
        Check(Camera.Width == (factor < 1 ? 18 : 1100), "limit");
    }

    internal void Fit()
    {
        Click("全图");
        double start = Camera.Width;
        Click("定位此府");
        Check(Camera.Width < start, "focused");
        Click("全图");
        Check(Camera.Width == start && Field<Point3D>("_target") == new Point3D(), "overview");
    }

    internal void Focus()
    {
        List.SelectedIndex = 1;
        Click("定位此府");
        var target = Field<Point3D>("_target");
        Check(Atlas.SelectedId == 11 && target.X == -50.25, "focus center");
        Check(Camera.Width == 145, "width");
        Click("+");
        Click("定位此府");
        Check(Camera.Width == 116, "retain close view");
    }
}
