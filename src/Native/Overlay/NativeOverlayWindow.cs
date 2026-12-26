using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using System.Globalization;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using FontFamily = System.Windows.Media.FontFamily;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using Point = System.Windows.Point;
using Size = System.Windows.Size;

namespace LiKanhaiTools.Native.Overlay;

/// <summary>
/// WPF overlay for native query results. Renders a scrolling instruction header
/// and per-line pixel scrolling for long results, mirroring the Python overlay;
/// capturability by a capture application still has to be verified on site.
/// </summary>
internal sealed class NativeOverlayWindow : Window
{
    private const double LineStepMilliseconds = 60;
    private const double HeaderStepMilliseconds = 40;
    private const double HoldSeconds = 4;
    private const double ScrollPixelsPerStep = 2;

    private readonly Canvas _canvas = new();
    private readonly TextBlock _header = new();
    private readonly List<Border> _lineFrames = [];
    private readonly List<TextBlock> _lineTexts = [];
    private readonly List<TranslateTransform> _lineTransforms = [];
    private readonly List<OverlayScrollState?> _scrollStates = [];
    private readonly DispatcherTimer _lineTimer = new() { Interval = TimeSpan.FromMilliseconds(LineStepMilliseconds) };
    private readonly DispatcherTimer _headerTimer = new() { Interval = TimeSpan.FromMilliseconds(HeaderStepMilliseconds) };
    private OverlayStyle _style;
    private IReadOnlyList<string> _results = Array.Empty<string>();
    private string? _compact;
    private bool _compactOnly;
    private bool? _ordinaryFitsWithCompact;
    private readonly Dictionary<string, (double Width, double View, double Height, OverlayScrollState State)> _resultScroll =
        new(StringComparer.Ordinal);
    private double _headerOffset = 12;
    private Point? _resizeStart;
    private double _resizeWidth, _resizeHeight;
    private bool _resizing;

    public NativeOverlayWindow(OverlayMode mode, OverlayStyle? style = null)
    {
        _style = (style ?? new OverlayStyle()).Validate();
        Mode = mode;
        Title = mode == OverlayMode.DesktopTransparent ? "今日牢房查询字幕"
            : "今日牢房查询字幕 - 直播姬窗口捕获";
        Width = 920;
        Height = 260;
        MinWidth = 520;
        MinHeight = 220;
        Left = Math.Max(0, SystemParameters.PrimaryScreenWidth - Width - 40);
        Top = 40;
        Topmost = true;
        ShowInTaskbar = mode != OverlayMode.DesktopTransparent;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = mode != OverlayMode.CaptureOpaque;
        Background = mode == OverlayMode.CaptureOpaque
            ? new SolidColorBrush(Color.FromRgb(33, 29, 26)) : Brushes.Transparent;
        _canvas.Background = Background;
        _canvas.ClipToBounds = true;
        Content = _canvas;

        AddHeader();
        AddResultLines();
        BindWindowEvents();
        RenderResults();
    }

    private void AddHeader()
    {
        _header.FontFamily = new FontFamily(_style.Font);
        _header.FontSize = _style.HeaderSize;
        _header.FontWeight = FontWeights.Bold;
        _header.Foreground = BrushFrom(_style.HeaderColor);
        _header.TextWrapping = TextWrapping.NoWrap;
        _header.Effect = new System.Windows.Media.Effects.DropShadowEffect
        {
            Color = Colors.Black, BlurRadius = 1, ShadowDepth = 2, Opacity = 0.9,
        };
        _header.Text = "当前功能均已关闭";
        _canvas.Children.Add(_header);
        Canvas.SetLeft(_header, _headerOffset);
        Canvas.SetTop(_header, 12);
    }

    private void AddResultLines()
    {
        for (int i = 0; i < 20; i++)
        {
            var text = new TextBlock
            {
                FontFamily = new FontFamily(_style.Font), FontSize = _style.ResultSize,
                FontWeight = FontWeights.Bold,
                Foreground = BrushFrom(_style.ResultColor),
                TextWrapping = TextWrapping.Wrap,
                Effect = new System.Windows.Media.Effects.DropShadowEffect
                {
                    Color = Colors.Black, BlurRadius = 1, ShadowDepth = 2, Opacity = 0.9,
                },
            };
            var transform = new TranslateTransform();
            text.RenderTransform = transform;
            var frame = new Border { ClipToBounds = true, Child = text, Visibility = Visibility.Collapsed };
            _lineTexts.Add(text);
            _lineTransforms.Add(transform);
            _lineFrames.Add(frame);
            _scrollStates.Add(null);
            _canvas.Children.Add(frame);
        }
    }

    private void BindWindowEvents()
    {
        var grip = new TextBlock
        {
            Text = "◢", FontSize = 20, Foreground = Brushes.LightGray,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
            VerticalAlignment = System.Windows.VerticalAlignment.Bottom,
        };
        _canvas.Children.Add(grip);
        SizeChanged += (_, _) =>
        {
            _ordinaryFitsWithCompact = null;
            Canvas.SetLeft(grip, ActualWidth - 24);
            Canvas.SetTop(grip, ActualHeight - 29);
            RenderResults();
        };
        MouseLeftButtonDown += OnPointerDown;
        MouseMove += OnPointerMove;
        MouseLeftButtonUp += (_, _) =>
        {
            if (_canvas.IsMouseCaptured) _canvas.ReleaseMouseCapture();
            _resizeStart = null;
            _resizing = false;
        };
        var menu = new ContextMenu();
        var close = new MenuItem { Header = "关闭悬浮字幕" };
        close.Click += (_, _) => Close();
        menu.Items.Add(close);
        _canvas.ContextMenu = menu;
        _lineTimer.Tick += (_, _) => StepLines();
        _headerTimer.Tick += (_, _) => ScrollHeader();
        Closed += (_, _) => StopTimers();
    }

    internal void StartTimers()
    {
        _lineTimer.Start();
        _headerTimer.Start();
    }

    internal void StopTimers()
    {
        _lineTimer.Stop();
        _headerTimer.Stop();
    }

    public OverlayMode Mode { get; }
    public OverlayStyle OverlayAppearance => _style;

    public void SetHeader(string text)
    {
        _header.Text = text.Replace('\n', ' ').Replace('\r', ' ');
        _headerOffset = 12;
        Canvas.SetLeft(_header, _headerOffset);
    }

    /// <summary>Replaces the visible results. Result expiry and capacity are owned by the caller.</summary>
    public void ShowResults(IReadOnlyList<string> results)
    {
        _results = results.ToArray();
        _ordinaryFitsWithCompact = null;
        foreach (var key in _resultScroll.Keys.Where(key => !_results.Contains(key, StringComparer.Ordinal)).ToArray())
            _resultScroll.Remove(key);
        RenderResults();
    }

    private double ColumnWidth => (Math.Max(ActualWidth, MinWidth) - 24) / _style.Columns;
    private double ContentTop => Math.Max(_style.TopGap, _style.HeaderSize + 18);
    private double ContentBottom => Math.Max(ActualHeight, MinHeight) - 12;

    internal bool CanShowCompactResult => ContentBottom - ContentTop >= CompactHeight();

    internal bool CanFitCompactResult() => _ordinaryFitsWithCompact ??= MeasureCompactFit();

    private bool MeasureCompactFit()
    {
        var ordinary = _results;
        if (!CanShowCompactResult || ordinary.Count + 1 > _style.Capacity) return false;
        var tops = Enumerable.Repeat(ContentTop, _style.Columns).ToArray();
        tops[0] += CompactHeight() + _style.LineGap;
        for (int index = 0; index < ordinary.Count; index++)
        {
            int column = (index + 1) % _style.Columns;
            tops[column] += MeasureText(ordinary[ordinary.Count - 1 - index], _style.ResultSize) + _style.LineGap;
            if (tops[column] - _style.LineGap > ContentBottom) return false;
        }
        return true;
    }

    internal (string Text, bool Last) CompactPage(string text, int page)
    {
        int[] glyphs = StringInfo.ParseCombiningCharacters(text);
        if (glyphs.Length == 0) return (text, true);
        var pages = new List<string>();
        int start = 0;
        while (start < glyphs.Length)
        {
            int low = start + 1, high = glyphs.Length;
            while (low < high)
            {
                int probe = (low + high + 1) / 2;
                int end = probe == glyphs.Length ? text.Length : glyphs[probe];
                if (MeasureText(text[glyphs[start]..end], CompactFont) <= CompactHeight()) low = probe;
                else high = probe - 1;
            }
            int stop = low == glyphs.Length ? text.Length : glyphs[low];
            pages.Add(text[glyphs[start]..stop].Trim());
            start = low;
        }
        int index = Math.Clamp(page, 0, pages.Count - 1);
        return (pages[index], index == pages.Count - 1);
    }

    private double CompactFont => Math.Min(19, _style.ResultSize);
    private double CompactHeight() => MeasureText("问\n答", CompactFont);

    private double MeasureText(string text, double size)
    {
        var formatted = new FormattedText(text, CultureInfo.CurrentUICulture, System.Windows.FlowDirection.LeftToRight,
            new Typeface(new FontFamily(_style.Font), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal),
            size, Brushes.White, VisualTreeHelper.GetDpi(this).PixelsPerDip)
        { MaxTextWidth = Math.Max(1, ColumnWidth - 20) };
        return formatted.Height;
    }

    internal bool ShowCompactResult(string? text, bool compactOnly = false)
    {
        bool needsLayout = (text is null) != (_compact is null) || compactOnly != _compactOnly;
        if (!needsLayout && _compact == text) return text is not null && _lineFrames[0].IsVisible;
        _compact = text;
        _compactOnly = compactOnly;
        if (needsLayout) RenderResults();
        else if (text is not null) _lineTexts[0].Text = text;
        return text is not null && _lineFrames[0].IsVisible;
    }

    public void SetStyle(OverlayStyle style)
    {
        _style = style.Validate();
        _ordinaryFitsWithCompact = null;
        _header.FontFamily = new FontFamily(_style.Font);
        _header.FontSize = _style.HeaderSize;
        _header.Foreground = BrushFrom(_style.HeaderColor);
        foreach (var line in _lineTexts)
        {
            line.FontFamily = new FontFamily(_style.Font);
            line.FontSize = _style.ResultSize;
            line.Foreground = BrushFrom(_style.ResultColor);
        }
        RenderResults();
    }

    private void RenderResults()
    {
        int columns = _style.Columns;
        double columnWidth = ColumnWidth;
        double viewWidth = columnWidth - 20;
        double bottom = ContentBottom;
        double top = ContentTop;
        var columnTops = Enumerable.Repeat(top, columns).ToArray();
        for (int index = 0; index < _lineFrames.Count; index++)
        {
            var frame = _lineFrames[index];
            frame.Visibility = Visibility.Collapsed;
            _scrollStates[index] = null;
            bool compact = index == 0 && _compact is not null;
            int resultIndex = index - (_compact is null ? 0 : 1);
            if ((!compact && (resultIndex >= _results.Count || _compactOnly)) || index >= _style.Capacity) continue;

            int column = index % columns;
            double y = columnTops[column];
            double available = bottom - y;
            if (available <= 0) continue;

            var text = _lineTexts[index];
            text.Text = compact ? _compact! : _results[_results.Count - 1 - resultIndex];
            text.FontSize = compact ? CompactFont : _style.ResultSize;
            text.MaxHeight = double.PositiveInfinity;
            text.Width = viewWidth;
            text.Measure(new Size(viewWidth, double.PositiveInfinity));
            double textHeight = compact ? CompactHeight() : text.DesiredSize.Height;
            if (compact && textHeight > available) continue;
            // Only the first result in a column may scroll if it exceeds the full height.
            if (y > top && textHeight > available)
            {
                columnTops[column] = bottom;
                continue;
            }

            double viewHeight = Math.Min(textHeight, available);
            frame.Width = viewWidth;
            frame.Height = viewHeight;
            Canvas.SetLeft(frame, 12 + column * columnWidth);
            Canvas.SetTop(frame, y);
            frame.Visibility = Visibility.Visible;
            columnTops[column] = y + viewHeight + _style.LineGap;
            if (compact)
            {
                _lineTransforms[index].Y = 0;
                continue;
            }

            double overflow = textHeight - viewHeight;
            double speed = Math.Max(ScrollPixelsPerStep, overflow / 100);
            if (!_resultScroll.TryGetValue(text.Text, out var remembered) ||
                remembered.Width != viewWidth || remembered.View != viewHeight || remembered.Height != textHeight)
            {
                remembered = (viewWidth, viewHeight, textHeight, new OverlayScrollState(viewHeight, textHeight, speed, 1));
                _resultScroll[text.Text] = remembered;
            }
            _scrollStates[index] = remembered.State;
            _lineTransforms[index].Y = -remembered.State.Offset;
        }
    }

    private void StepLines()
    {
        double now = OverlayScrollState.NowSeconds();
        var updated = new HashSet<OverlayScrollState>();
        for (int index = 0; index < _lineFrames.Count; index++)
        {
            if (_lineFrames[index].Visibility != Visibility.Visible) continue;
            var state = _scrollStates[index];
            if (state is null) continue;
            if (updated.Add(state)) state.Step(now);
            _lineTransforms[index].Y = -state.Offset;
        }
    }

    private void ScrollHeader()
    {
        _header.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double headerWidth = _header.DesiredSize.Width;
        _headerOffset -= ScrollPixelsPerStep;
        if (_headerOffset + headerWidth < 0)
            _headerOffset = Math.Max(ActualWidth, MinWidth);
        Canvas.SetLeft(_header, _headerOffset);
    }

    private void OnPointerDown(object sender, MouseButtonEventArgs e)
    {
        Point point = e.GetPosition(_canvas);
        _resizing = point.X >= ActualWidth - 42 && point.Y >= ActualHeight - 42;
        if (!_resizing)
        {
            DragMove();
            return;
        }
        _resizeStart = PointToScreen(point);
        _resizeWidth = Width;
        _resizeHeight = Height;
        _canvas.CaptureMouse();
    }

    private void OnPointerMove(object sender, MouseEventArgs e)
    {
        if (!_resizing || _resizeStart is null || e.LeftButton != MouseButtonState.Pressed) return;
        Point current = PointToScreen(e.GetPosition(_canvas));
        Width = Math.Max(MinWidth, _resizeWidth + current.X - _resizeStart.Value.X);
        Height = Math.Max(MinHeight, _resizeHeight + current.Y - _resizeStart.Value.Y);
    }

    private static Brush BrushFrom(string hex) => (Brush)new BrushConverter().ConvertFromString(hex)!;
}
