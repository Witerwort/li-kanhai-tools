using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Threading;
using Color = System.Windows.Media.Color;
using Point = System.Windows.Point;
using Brushes = System.Windows.Media.Brushes;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using Cursors = System.Windows.Input.Cursors;
using Pen = System.Windows.Media.Pen;

namespace LiKanhaiTools;

/// <summary>Native, offline WPF 3D atlas. Tile positions and membership come from the loaded shared scenario.
/// Elevation is a stylized terrain-category relief, not the game's original height map.</summary>
public sealed class RegionIncomeMap : Grid
{
    private readonly Viewport3D _viewport = new();
    private readonly OrthographicCamera _camera = new();
    private readonly Model3DGroup _world = new();
    private readonly Dictionary<Model3D, int> _modelIds = new();
    private readonly Dictionary<int, List<GeometryModel3D>> _regionModels = new();
    private readonly AtlasOverlay _overlay;
    private readonly DispatcherTimer _timer;
    private RegionIncomeDocument? _document;
    private Dictionary<int, RegionIncome> _byId = new();
    private double _yaw, _pitch = 66, _width = 480, _pulse;
    private bool _flying;
    private Point3D _flightTarget;
    private double _flightWidth;
    private Point3D _target = new();
    private Point _down, _previous;
    private bool _dragging, _moved, _pan, _animate = true;
    private int _selected, _hover;
    private HashSet<int>? _filtered;
    private string _metric = "都市圈";
    public event Action<int>? RegionClicked;
    public int SelectedId => _selected;

    public RegionIncomeMap()
    {
        ClipToBounds = true;
        Background = new SolidColorBrush(Color.FromRgb(12, 30, 38));
        _viewport.Camera = _camera;
        _world.Children.Add(new AmbientLight(Color.FromRgb(155, 168, 170)));
        _world.Children.Add(new DirectionalLight(Color.FromRgb(255, 234, 202), new Vector3D(-0.4, -1, -0.35)));
        _viewport.Children.Add(new ModelVisual3D { Content = _world });
        Children.Add(_viewport);
        _overlay = new AtlasOverlay(this) { IsHitTestVisible = false };
        Children.Add(_overlay);
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(45) };
        _timer.Tick += (_, _) =>
        {
            _pulse += .11;
            if (_flying)
            {
                _target += (_flightTarget - _target) * .22;
                _width += (_flightWidth - _width) * .22;
                if ((_flightTarget - _target).Length < .05 && Math.Abs(_flightWidth - _width) < .05)
                { _target = _flightTarget; _width = _flightWidth; _flying = false; }
                UpdateCamera();
            }
            _overlay.InvalidateVisual();
        };
        Loaded += (_, _) => { if (_animate && IsVisible) _timer.Start(); };
        Unloaded += (_, _) => _timer.Stop();
        IsVisibleChanged += (_, _) => { if (IsVisible && _animate) _timer.Start(); else _timer.Stop(); };
        SizeChanged += (_, _) => UpdateCamera();
        MouseLeftButtonDown += (_, e) => StartDrag(e, false);
        MouseRightButtonDown += (_, e) => StartDrag(e, true);
        MouseMove += Move;
        MouseLeftButtonUp += EndDrag;
        MouseRightButtonUp += EndDrag;
        LostMouseCapture += (_, _) => _dragging = false;
        MouseLeave += (_, _) => { if (!_dragging) { _hover = 0; _overlay.InvalidateVisual(); } };
        MouseWheel += (_, e) => { _flying = false; _width = Math.Clamp(_width * (e.Delta > 0 ? .84 : 1.19), 18, 1100); UpdateCamera(); e.Handled = true; };
    }

    public void Load(RegionIncomeDocument document)
    {
        _byId = document.Regions.ToDictionary(row => row.Id);
        _document = document; _selected = _hover = 0;
        while (_world.Children.Count > 2) _world.Children.RemoveAt(2);
        _modelIds.Clear(); _regionModels.Clear();
        var meshes = new Dictionary<(int Region, bool Water), MeshGeometry3D>();
        double[] heights = document.Terrain.Select(t => TerrainHeight(t)).ToArray();
        var distance = RegionDistances(document);
        BuildMeshes(document, meshes, heights, distance);
        AddModels(meshes);
        AddBorders(document, heights);
        RefreshColors();
        Fit();
    }

    private static int[] RegionDistances(RegionIncomeDocument document)
    {
        var distance = Enumerable.Repeat(int.MaxValue, 220 * 220).ToArray();
        var frontier = new Queue<int>();
        for (int i = 0; i < distance.Length; i++) if (document.TileRegions[i] > 0) { distance[i] = 0; frontier.Enqueue(i); }
        while (frontier.TryDequeue(out int tile))
        {
            if (distance[tile] >= 8) continue;
            foreach (var n in Neighbors(tile % 220, tile / 220))
            {
                if (n.X is < 0 or >= 220 || n.Y is < 0 or >= 220) continue;
                int index = n.Y * 220 + n.X;
                if (distance[index] > distance[tile] + 1) { distance[index] = distance[tile] + 1; frontier.Enqueue(index); }
            }
        }
        return distance;
    }

    private static int TileIndex(int x, int y) =>
        x < 0 || x >= 220 || y < 0 || y >= 220 ? -1 : y * 220 + x;

    private static void BuildMeshes(RegionIncomeDocument document,
        Dictionary<(int Region, bool Water), MeshGeometry3D> meshes, double[] heights, int[] distance)
    {
        for (int y = 0; y < 220; y++) for (int x = 0; x < 220; x++)
        {
            int i = y * 220 + x, region = document.TileRegions[i];
            bool water = IsWater(document.Terrain[i]);
            if (region == 0 && !water && distance[i] > 8) continue;
            var key = (region, water);
            if (!meshes.TryGetValue(key, out var mesh)) meshes[key] = mesh = new MeshGeometry3D();
            AddTile(mesh, heights, i, x, y);
        }
    }

    private static void AddTile(MeshGeometry3D mesh, double[] heights, int i, int x, int y)
    {
        double H(int index, int fallback) => index < 0 ? heights[fallback] : heights[index];
        var c = Center(i);
        int begin = mesh.Positions.Count;
        mesh.Positions.Add(new Point3D(c.X, heights[i], c.Z));
        var neighbors = Neighbors(x, y).Select(n => TileIndex(n.X, n.Y)).ToArray();
        for (int k = 0; k < 6; k++)
        {
            double a = k * Math.PI / 3;
            // corner k touches edges k-1 and k; all adjoining tiles calculate the same height.
            double h = (heights[i] + H(neighbors[(k + 5) % 6], i) + H(neighbors[k], i)) / 3;
            mesh.Positions.Add(new Point3D(c.X + Math.Cos(a), h, c.Z + Math.Sin(a)));
        }
        for (int k = 0; k < 6; k++)
        {
            mesh.TriangleIndices.Add(begin);
            mesh.TriangleIndices.Add(begin + 1 + (k + 1) % 6);
            mesh.TriangleIndices.Add(begin + 1 + k);
        }
    }

    private void AddModels(Dictionary<(int Region, bool Water), MeshGeometry3D> meshes)
    {
        foreach (var (key, mesh) in meshes)
        {
            mesh.Freeze();
            var model = new GeometryModel3D { Geometry = mesh };
            model.SetValue(FrameworkElement.TagProperty, key.Water);
            _modelIds[model] = key.Region;
            if (!_regionModels.TryGetValue(key.Region, out var list)) _regionModels[key.Region] = list = [];
            list.Add(model); _world.Children.Add(model);
        }
    }

    private void AddBorders(RegionIncomeDocument document, double[] heights)
    {
        // Region borders, sourced from exact adjacent tile membership.
        var border = new MeshGeometry3D();
        for (int y = 0; y < 220; y++) for (int x = 0; x < 220; x++)
        {
            int i = y * 220 + x, id = document.TileRegions[i];
            if (id == 0) continue;
            AddTileBorder(document, heights, border, i, id, x, y);
        }
        border.Freeze();
        _world.Children.Add(new GeometryModel3D(border, new EmissiveMaterial(new SolidColorBrush(Color.FromRgb(108, 139, 137)))));
    }

    private static void AddTileBorder(RegionIncomeDocument document, double[] heights,
        MeshGeometry3D border, int i, int id, int x, int y)
    {
        double H(int index, int fallback) => index < 0 ? heights[fallback] : heights[index];
        var c = Center(i); var ns = Neighbors(x, y);
        for (int k = 0; k < 6; k++)
        {
            int ni = TileIndex(ns[k].X, ns[k].Y);
            int other = ni < 0 ? 0 : document.TileRegions[ni];
            if (other == id || (other != 0 && other < id)) continue;
            double a = k * Math.PI / 3, b = (k + 1) * Math.PI / 3;
            double y1 = (heights[i] + H(ns[(k + 5) % 6].X < 0 ? -1 : TileIndex(ns[(k + 5) % 6].X, ns[(k + 5) % 6].Y), i) + H(ni, i)) / 3 + .10;
            int next = TileIndex(ns[(k + 1) % 6].X, ns[(k + 1) % 6].Y);
            double y2 = (heights[i] + H(ni, i) + H(next, i)) / 3 + .10;
            double ax = c.X + Math.Cos(a), az = c.Z + Math.Sin(a), bx = c.X + Math.Cos(b), bz = c.Z + Math.Sin(b);
            AddRibbon(border, ax, az, y1, bx, bz, y2, .055);
        }
    }

    public void Select(int id, bool focus = false)
    {
        int old = _selected; _selected = id;
        if (old > 0) ColorRegion(old);
        if (id > 0) ColorRegion(id);
        if (focus && _byId.TryGetValue(id, out var selected))
        {
            _flightTarget = Center(selected.Center); _flightWidth = Math.Min(_width, 145);
            if (_animate && IsVisible) _flying = true;
            else { _target = _flightTarget; _width = _flightWidth; UpdateCamera(); }
        }
        _overlay.InvalidateVisual();
    }
    public void SetMetric(string metric) { _metric = metric; RefreshColors(); }
    public void SetFilter(IEnumerable<int> ids) { _filtered = ids.ToHashSet(); RefreshColors(); }
    public void SetMotion(bool enabled) { _animate = enabled; if (enabled && IsVisible) _timer.Start(); else { _timer.Stop(); _flying = false; } _overlay.InvalidateVisual(); }
    public void SetTopDown(bool top) { _flying = false; _pitch = top ? 89.9 : 66; _yaw = 0; UpdateCamera(); }
    public void Zoom(double factor) { _flying = false; _width = Math.Clamp(_width * factor, 18, 1100); UpdateCamera(); }
    public void Fit()
    {
        _flying = false; _target = new Point3D(); _yaw = 0;
        double aspect = ActualHeight > 0 ? Math.Max(.5, ActualWidth / ActualHeight) : 1.2;
        _width = Math.Max(340, 384 * aspect * Math.Sin(_pitch * Math.PI / 180)) * 1.12;
        UpdateCamera();
    }
    public void RefreshColors() { foreach (int id in _regionModels.Keys) ColorRegion(id); _overlay.InvalidateVisual(); }
    public void UpdateDocument(RegionIncomeDocument document)
    {
        _byId = document.Regions.ToDictionary(row => row.Id);
        _document = document;
        RefreshColors();
    }

    private void ColorRegion(int id)
    {
        if (_document is null || !_regionModels.TryGetValue(id, out var models)) return;
        var row = id > 0 ? _byId.GetValueOrDefault(id) : null;
        Color color = RegionColor(id, row, _document);
        foreach (var model in models)
        {
            bool water = (bool)model.GetValue(FrameworkElement.TagProperty);
            var brush = new SolidColorBrush(water ? Mix(color, Color.FromRgb(23, 64, 80), .84) : color); brush.Freeze();
            var group = new MaterialGroup();
            group.Children.Add(new DiffuseMaterial(brush));
            group.Children.Add(new EmissiveMaterial(new SolidColorBrush(id == _selected ? Color.FromRgb(50, 32, 12) : Color.FromRgb(5, 10, 10))));
            group.Freeze(); model.Material = group; model.BackMaterial = group;
        }
    }

    private Color RegionColor(int id, RegionIncome? row, RegionIncomeDocument document)
    {
        Color color = Color.FromRgb(55, 78, 68);
        if (row is not null)
        {
            color = Palette[(row.CityId - 1) % Palette.Length];
            if (_metric != "都市圈")
            {
                int value = MetricValue(row);
                int max = Math.Max(1, document.Regions.Max(MetricValue));
                color = Mix(Color.FromRgb(38, 87, 91), Color.FromRgb(248, 190, 91), Math.Sqrt((double)value / max));
            }
            if (_filtered is not null && !_filtered.Contains(id)) color = Mix(color, Color.FromRgb(28, 43, 46), .78);
            if (id == _selected) color = Color.FromRgb(244, 188, 101);
        }
        return color;
    }

    private int MetricValue(RegionIncome row) =>
        _metric == "金钱" ? row.Gold : _metric == "粮食" ? row.Food : row.Troops;

    private void UpdateCamera()
    {
        double a = _yaw * Math.PI / 180, p = _pitch * Math.PI / 180;
        var offset = new Vector3D(Math.Sin(a) * Math.Cos(p), Math.Sin(p), Math.Cos(a) * Math.Cos(p)) * 600;
        _camera.Position = _target + offset; _camera.LookDirection = -offset; _camera.UpDirection = new Vector3D(0, 1, 0);
        _camera.Width = _width; _camera.NearPlaneDistance = .1; _camera.FarPlaneDistance = 2000;
        _overlay.InvalidateVisual();
    }
    private Point Project(Point3D point)
    {
        var forward = _camera.LookDirection; forward.Normalize();
        var right = Vector3D.CrossProduct(forward, _camera.UpDirection); right.Normalize();
        var up = Vector3D.CrossProduct(right, forward); up.Normalize();
        var relative = point - _target;
        double s = ActualWidth / Math.Max(_width, 1);
        return new Point(ActualWidth / 2 + Vector3D.DotProduct(relative, right) * s, ActualHeight / 2 - Vector3D.DotProduct(relative, up) * s);
    }
    private int Hit(Point point)
    {
        if (_document is null) return 0;
        double best = 120; int nearest = 0;
        foreach (var r in _document.Regions)
        {
            var p = Project(Center(r.Center)); double d = (point - p).LengthSquared;
            if (d < best) { best = d; nearest = r.Id; }
        }
        if (nearest > 0) return nearest;
        int id = 0;
        VisualTreeHelper.HitTest(_viewport, null, result =>
        {
            if (result is RayMeshGeometry3DHitTestResult hit && _modelIds.TryGetValue(hit.ModelHit, out int found))
            { id = found; return HitTestResultBehavior.Stop; }
            return HitTestResultBehavior.Continue;
        }, new PointHitTestParameters(point));
        return id;
    }
    private void StartDrag(MouseButtonEventArgs e, bool pan)
    { _flying = false; _down = _previous = e.GetPosition(this); _pan = pan; _dragging = true; _moved = false; CaptureMouse(); e.Handled = true; }
    private void Move(object sender, MouseEventArgs e)
    {
        var p = e.GetPosition(this);
        if (_dragging)
        {
            if ((p - _down).Length > 4) _moved = true;
            if (_moved)
            {
                var d = p - _previous;
                if (_pan)
                {
                    var f = _camera.LookDirection; f.Normalize(); var r = Vector3D.CrossProduct(f, _camera.UpDirection); r.Normalize();
                    var u = Vector3D.CrossProduct(r, f); u.Y = 0; u.Normalize();
                    _target -= (r * d.X - u * d.Y) * (_width / Math.Max(ActualWidth, 1));
                }
                else { _yaw -= d.X * .25; _pitch = Math.Clamp(_pitch + d.Y * .20, 30, 89.9); }
                UpdateCamera();
            }
            _previous = p;
        }
        else
        {
            int next = Hit(p);
            if (_hover != next) { _hover = next; Cursor = next > 0 ? Cursors.Hand : Cursors.Arrow; _overlay.InvalidateVisual(); }
        }
    }
    private void EndDrag(object sender, MouseButtonEventArgs e)
    {
        if (!_dragging) return;
        _dragging = false; ReleaseMouseCapture();
        if (!_moved && !_pan) { int id = Hit(e.GetPosition(this)); if (id > 0) { Select(id); RegionClicked?.Invoke(id); } }
        e.Handled = true;
    }

    private static bool IsWater(byte t) => t is 12 or 13 or 14 or 21 or 24;
    // 19=险山、20=崖：它们组成府域间的山脉带，须略高于普通高山；22/23为不可地形，仍作底面。
    private static double TerrainHeight(byte t) => t switch
    {
        8 => 1, 9 => 2, 10 => 3.25, 11 => .75,
        19 => 4.25, 20 => 3.75,
        4 => .425, 5 or 6 => .65, _ => 0
    };
    private static Point3D Center(int index) => new((index % 220 - 109.5) * 1.5, 0, (index / 220 - 109.5) * Math.Sqrt(3) + (index % 2 == 0 ? Math.Sqrt(3) / 2 : 0));
    private static (int X, int Y)[] Neighbors(int x, int y)
    { int down = x % 2 == 0 ? 1 : 0; return [(x + 1, y + down), (x, y + 1), (x - 1, y + down), (x - 1, y + down - 1), (x, y - 1), (x + 1, y + down - 1)]; }
    private static void AddRibbon(MeshGeometry3D mesh, double ax, double az, double ay, double bx, double bz, double by, double width)
    {
        int i = mesh.Positions.Count; double dx = bz - az, dz = ax - bx, length = Math.Sqrt(dx * dx + dz * dz);
        dx *= width / length; dz *= width / length;
        mesh.Positions.Add(new Point3D(ax + dx, ay, az + dz)); mesh.Positions.Add(new Point3D(bx + dx, by, bz + dz));
        mesh.Positions.Add(new Point3D(bx - dx, by, bz - dz)); mesh.Positions.Add(new Point3D(ax - dx, ay, az - dz));
        foreach (int v in new[] { 0, 2, 1, 0, 3, 2 }) mesh.TriangleIndices.Add(i + v);
    }
    private static Color Mix(Color a, Color b, double v) => Color.FromRgb((byte)(a.R + (b.R - a.R) * v), (byte)(a.G + (b.G - a.G) * v), (byte)(a.B + (b.B - a.B) * v));
    private static readonly Color[] Palette = [Color.FromRgb(86, 135, 125), Color.FromRgb(145, 158, 112), Color.FromRgb(97, 134, 155),
        Color.FromRgb(165, 136, 112), Color.FromRgb(114, 147, 112), Color.FromRgb(137, 123, 153), Color.FromRgb(173, 158, 116), Color.FromRgb(98, 151, 146)];

    private sealed class AtlasOverlay(RegionIncomeMap owner) : FrameworkElement
    {
        protected override void OnRender(DrawingContext dc)
        {
            if (owner._document is null) return;
            double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            var textBrush = new SolidColorBrush(Color.FromRgb(229, 237, 229));
            var muted = new SolidColorBrush(Color.FromArgb(120, 180, 202, 193));
            var capitals = owner._document.Regions.GroupBy(r => r.CityId).Select(g => g.First().Id).ToHashSet();
            foreach (var r in owner._document.Regions)
            {
                DrawRegion(dc, r, capitals.Contains(r.Id), dpi, textBrush, muted);
            }
        }

        private void DrawRegion(DrawingContext dc, RegionIncome r, bool capital,
            double dpi, SolidColorBrush textBrush, SolidColorBrush muted)
        {
            var p = owner.Project(Center(r.Center));
            if (OutsideViewport(p)) return;
            bool selected = r.Id == owner._selected, hover = r.Id == owner._hover;
            bool dim = owner._filtered is not null && !owner._filtered.Contains(r.Id);
            var brush = MarkerBrush(r, selected, dim, textBrush, muted);
            double size = capital ? 3.5 : 2;
            dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(17, 39, 44)), new Pen(brush, 1), p, size, size);
            if (selected)
            {
                double radius = 10 + (owner._animate ? (Math.Sin(owner._pulse) + 1) * 3 : 0);
                dc.DrawEllipse(null, new Pen(new SolidColorBrush(Color.FromArgb(160, 255, 194, 99)), 1.5), p, radius, radius);
                dc.DrawEllipse(null, new Pen(Brushes.Orange, 1), p, 6, 6);
            }
            if (ShowLabel(dim, capital, selected, hover))
                DrawLabel(dc, r, p, brush, dpi, selected || hover);
        }

        private bool OutsideViewport(Point p) =>
            p.X < 0 || p.X > ActualWidth || p.Y < 0 || p.Y > ActualHeight;

        private static SolidColorBrush MarkerBrush(RegionIncome r, bool selected, bool dim,
            SolidColorBrush textBrush, SolidColorBrush muted) =>
            selected || r.IsChanged ? Brushes.Orange : dim ? muted : textBrush;

        private bool ShowLabel(bool dim, bool capital, bool selected, bool hover) =>
            !dim && ((capital && owner.ActualWidth >= 480) || selected || hover || owner._width < 115);

        private static void DrawLabel(DrawingContext dc, RegionIncome r, Point p,
            SolidColorBrush brush, double dpi, bool emphasized)
        {
            string label = r.Name + (r.IsChanged ? " •" : "");
            var text = new FormattedText(label, System.Globalization.CultureInfo.CurrentCulture, System.Windows.FlowDirection.LeftToRight,
                new Typeface("Microsoft YaHei UI"), emphasized ? 13 : 10.5, brush, dpi);
            var at = new Point(p.X + 7, p.Y - text.Height / 2 - 1);
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(180, 11, 28, 34)), null,
                new Rect(at.X - 3, at.Y - 1, text.Width + 6, text.Height + 2), 3, 3);
            dc.DrawText(text, at);
        }
    }
}
