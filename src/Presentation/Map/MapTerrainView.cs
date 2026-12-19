using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;
using Pen = System.Windows.Media.Pen;
using Point = System.Windows.Point;

namespace LiKanhaiTools;

public sealed class MapTerrainView : FrameworkElement
{
    private static readonly Brush[] Palette = "#242D2C,#A1AD70,#D4AC74,#D2BA84,#677E74,#597E4B,#345638,#876686,#939175,#827C6E,#645E57,#B79869,#79BAC1,#589CB1,#327A9B,#E5D298,#FAE6AB,#C49A76,#9CC6C8,#68636F,#514D53,#396D87,#3B4541,#283633,#396782"
        .Split(',').Select(value =>
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(value));
            brush.Freeze();
            return (Brush)brush;
        }).ToArray();
    private static readonly Pen Mark = new(Brushes.White, 0.22);
    private static readonly Pen CursorMark = new(Brushes.Gold, 0.28);
    private static readonly Brush Backdrop = Palette[0];
    private readonly StreamGeometry _hex = CreateHex();
    private MapTerrainDocument? _document;
    private Point _origin;
    private Point? _drag;
    private double _scale = 1;
    private int _selected = -1;
    private bool _fit = true;

    internal event Action<int>? TileClicked;

    internal void SetDocument(MapTerrainDocument document)
    {
        _document = document;
        _selected = -1;
        Fit();
    }

    internal void Fit()
    {
        _fit = true;
        InvalidateVisual();
    }

    private static StreamGeometry CreateHex()
    {
        var shape = new StreamGeometry();
        using (var path = shape.Open())
        {
            path.BeginFigure(new Point(-2d / 3, 0), true, true);
            path.PolyLineTo([new(-1d / 3, -.5), new(1d / 3, -.5), new(2d / 3, 0),
                new(1d / 3, .5), new(-1d / 3, .5)], true, false);
        }
        shape.Freeze();
        return shape;
    }

    private static double CenterY(int x, int y) => y + (x % 2 == 0 ? .25 : -.25);

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Backdrop, null, new Rect(RenderSize));
        if (_document is null || ActualWidth <= 0 || ActualHeight <= 0) return;
        const int size = MapTerrainDocument.Size;
        if (_fit)
        {
            _scale = Math.Max(0.1, Math.Min(ActualWidth, ActualHeight) / (size + 4));
            _origin = new Point((ActualWidth - (size - 1) * _scale) / 2, (ActualHeight - (size - 1) * _scale) / 2);
            _fit = false;
        }
        dc.PushClip(new RectangleGeometry(new Rect(RenderSize)));
        dc.PushTransform(new MatrixTransform(_scale, 0, 0, _scale, _origin.X, _origin.Y));
        int firstX = Math.Clamp((int)Math.Floor(-_origin.X / _scale) - 1, 0, size - 1);
        int lastX = Math.Clamp((int)Math.Ceiling((ActualWidth - _origin.X) / _scale) + 1, 0, size - 1);
        int firstY = Math.Clamp((int)Math.Floor(-_origin.Y / _scale) - 1, 0, size - 1);
        int lastY = Math.Clamp((int)Math.Ceiling((ActualHeight - _origin.Y) / _scale) + 1, 0, size - 1);
        for (int y = firstY; y <= lastY; y++)
        for (int x = firstX; x <= lastX; x++)
        {
            int tile = y * size + x;
            byte terrain = _document.Terrain(tile);
            dc.PushTransform(new TranslateTransform(x, CenterY(x, y)));
            dc.DrawGeometry(Palette[terrain], tile == _selected ? CursorMark : _document.IsChanged(tile) ? Mark : null, _hex);
            dc.Pop();
        }
        dc.Pop();
        dc.Pop();
    }

    private int Hit(Point point)
    {
        double x = (point.X - _origin.X) / _scale, y = (point.Y - _origin.Y) / _scale;
        int result = -1;
        for (int col = (int)Math.Floor(x) - 1; col <= (int)Math.Ceiling(x) + 1; col++)
        for (int row = (int)Math.Floor(y) - 1; row <= (int)Math.Ceiling(y) + 1; row++)
        {
            if (col is < 0 or >= MapTerrainDocument.Size || row is < 0 or >= MapTerrainDocument.Size) continue;
            if (_hex.FillContains(new Point(x - col, y - CenterY(col, row))))
                result = row * MapTerrainDocument.Size + col;
        }
        return result;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (_document is null || (_selected = Hit(e.GetPosition(this))) < 0) return;
        TileClicked?.Invoke(_selected);
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        if (_document is null) return;
        Point point = e.GetPosition(this);
        double next = Math.Clamp(_scale * Math.Pow(1.25, e.Delta / 120d), 0.5, 34);
        _origin = point - (point - _origin) * (next / _scale);
        _scale = next;
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
    {
        if (_document is null) return;
        if (CaptureMouse()) _drag = e.GetPosition(this);
        e.Handled = true;
    }

    protected override void OnMouseMove(System.Windows.Input.MouseEventArgs e)
    {
        if (_drag is not { } previous) return;
        Point now = e.GetPosition(this);
        _origin += now - previous;
        _drag = now;
        InvalidateVisual();
    }

    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e) => ReleaseMouseCapture();
    protected override void OnLostMouseCapture(System.Windows.Input.MouseEventArgs e) => _drag = null;
}
