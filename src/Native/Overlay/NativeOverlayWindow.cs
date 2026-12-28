using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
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
    private const double DividerHeight = 16;

    private readonly Canvas _canvas = new();
    private readonly TextBlock _header = new();
    private readonly Grid _verticalRoot = new() { Visibility = Visibility.Collapsed };
    private readonly Border _verticalRulesCard = new();
    private readonly Border _verticalResultsCard = new();
    private readonly TextBlock _verticalRulesTitle = new() { Text = "指令与规则" };
    private readonly TextBlock _verticalResultsTitle = new() { Text = "查询与执行结果" };
    private readonly Thumb _verticalSplitter = new() { Cursor = System.Windows.Input.Cursors.SizeNS };
    private double? _draggedSplit;
    private readonly Canvas _verticalRulesViewport = new() { ClipToBounds = true };
    private readonly Canvas _verticalResultsViewport = new() { ClipToBounds = true };
    private readonly TextBlock _verticalRules = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _verticalRulesRepeat = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _verticalResults = new() { TextWrapping = TextWrapping.Wrap };
    private OverlayScrollState? _verticalResultScroll;
    private double _verticalOffset, _verticalCycle;
    private string _headerText = "当前功能均已关闭";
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
        ApplyLayoutSize();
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
        AddVerticalLayout();
        BindWindowEvents();
        RenderResults();
    }

    private bool Vertical => _style.Layout == OverlayLayout.VerticalStrip;

    private void ApplyLayoutSize()
    {
        var area = SystemParameters.WorkArea;
        MinWidth = Vertical ? 200 : 520;
        ApplyMinimumHeight();
        MaxWidth = Vertical ? Math.Max(MinWidth, Math.Min(800, area.Width - 24)) : double.PositiveInfinity;
        MaxHeight = Vertical ? Math.Max(MinHeight, area.Height - 24) : double.PositiveInfinity;
        Width = Vertical ? 320 : 920;
        Height = Vertical ? Math.Min(740, MaxHeight) : 260;
        Left = Vertical ? area.Right - Width - 12 : Math.Max(0, SystemParameters.PrimaryScreenWidth - Width - 40);
        Top = Vertical ? area.Top + 12 : 40;
    }

    private double RulesMinimum => _style.HeaderSize * 2.6 + 20;
    private double ResultsMinimum => _style.ResultSize * 2.6 + 20 + Math.Min(12, _style.LineGap);

    private double MinimumPanelHeight => Math.Max(RulesMinimum + ResultsMinimum,
        Math.Max(RulesMinimum, ResultsMinimum) / 0.8);

    private void ApplyMinimumHeight() =>
        MinHeight = Vertical ? Math.Max(220, MinimumPanelHeight + DividerHeight + 20) : 220;

    private void AddVerticalLayout()
    {
        _verticalRoot.Margin = new Thickness(0);
        _verticalRoot.RowDefinitions.Add(new RowDefinition());
        _verticalRoot.RowDefinitions.Add(new RowDefinition { Height = new GridLength(DividerHeight) });
        _verticalRoot.RowDefinitions.Add(new RowDefinition());
        _verticalRulesViewport.Children.Add(_verticalRules);
        _verticalRulesViewport.Children.Add(_verticalRulesRepeat);
        _verticalRules.Text = _verticalRulesRepeat.Text = _headerText;
        _verticalResultsViewport.Children.Add(_verticalResults);
        System.Windows.Automation.AutomationProperties.SetAutomationId(_verticalRulesViewport, "OverlayVerticalRules");
        System.Windows.Automation.AutomationProperties.SetAutomationId(_verticalResultsViewport, "OverlayVerticalResults");
        AddCard(_verticalRulesCard, _verticalRulesTitle, _verticalRulesViewport, 0);
        AddCard(_verticalResultsCard, _verticalResultsTitle, _verticalResultsViewport, 2);
        AddVerticalSplitter();
        _verticalRulesViewport.SizeChanged += (_, _) => MeasureVerticalRules();
        _verticalResultsViewport.SizeChanged += (_, _) => RenderVerticalResults(resetScroll: true);
        ApplyVerticalFonts();

        void AddCard(Border card, TextBlock title, Canvas viewport, int row)
        {
            var panel = new DockPanel();
            var heading = new Border
            {
                BorderBrush = BrushFrom("#507F9BA4"), BorderThickness = new Thickness(0, 0, 0, 1),
                Child = title,
            };
            DockPanel.SetDock(heading, Dock.Top);
            panel.Children.Add(heading);
            panel.Children.Add(viewport);
            card.BorderBrush = BrushFrom("#6889A2AE");
            card.BorderThickness = new Thickness(1);
            card.CornerRadius = new CornerRadius(8);
            card.Padding = new Thickness(10, 4, 10, 4);
            card.Child = panel;
            Grid.SetRow(card, row);
            _verticalRoot.Children.Add(card);
        }
    }

    private void ApplyVerticalFonts()
    {
        var color = (Color)System.Windows.Media.ColorConverter.ConvertFromString(_style.VerticalBackgroundColor);
        color.A = (byte)Math.Round(_style.VerticalBackgroundOpacity * 255.0 / 100);
        _verticalRulesCard.Background = _verticalResultsCard.Background = new SolidColorBrush(color);
        foreach (var text in new[] { _verticalRules, _verticalRulesRepeat, _verticalRulesTitle, _verticalResults, _verticalResultsTitle })
        {
            bool rules = text != _verticalResults && text != _verticalResultsTitle;
            bool title = text == _verticalRulesTitle || text == _verticalResultsTitle;
            text.FontFamily = new FontFamily(_style.Font);
            text.FontSize = rules ? _style.HeaderSize : _style.ResultSize;
            text.Foreground = BrushFrom(rules ? _style.HeaderColor : _style.ResultColor);
            text.FontWeight = title ? FontWeights.Bold : FontWeights.Medium;
            text.Effect = new System.Windows.Media.Effects.DropShadowEffect
            {
                Color = Colors.Black, BlurRadius = 2, ShadowDepth = 1, Opacity = 0.9,
            };
            if (title && text.Parent is Border heading)
            {
                heading.Margin = new Thickness(0, 0, 0, Math.Min(8, _style.TopGap / 8.0));
                text.TextTrimming = TextTrimming.CharacterEllipsis;
            }
            if (text == _verticalResults)
                text.LineHeight = _style.ResultSize * 1.2 + Math.Min(12, _style.LineGap);
        }
    }

    private void AddVerticalSplitter()
    {
        const string description = "上下拖动调整规则和结果区域";
        _verticalSplitter.ToolTip = description;
        System.Windows.Automation.AutomationProperties.SetAutomationId(_verticalSplitter, "OverlayVerticalSplitter");
        System.Windows.Automation.AutomationProperties.SetName(_verticalSplitter, description);
        var track = new FrameworkElementFactory(typeof(Border));
        track.SetValue(Border.BackgroundProperty, BrushFrom("#C1212B34"));
        track.SetValue(Border.CornerRadiusProperty, new CornerRadius(4));
        track.SetValue(FrameworkElement.MarginProperty, new Thickness(2, 2, 2, 2));
        var handle = new FrameworkElementFactory(typeof(Border));
        handle.SetValue(Border.BackgroundProperty, BrushFrom("#FFD6E5EC"));
        handle.SetValue(Border.CornerRadiusProperty, new CornerRadius(2));
        handle.SetValue(FrameworkElement.WidthProperty, 42.0);
        handle.SetValue(FrameworkElement.HeightProperty, 3.0);
        handle.SetValue(FrameworkElement.HorizontalAlignmentProperty, System.Windows.HorizontalAlignment.Center);
        handle.SetValue(FrameworkElement.VerticalAlignmentProperty, System.Windows.VerticalAlignment.Center);
        track.AppendChild(handle);
        _verticalSplitter.Template = new ControlTemplate(typeof(Thumb)) { VisualTree = track };
        Grid.SetRow(_verticalSplitter, 1);
        _verticalRoot.Children.Add(_verticalSplitter);

        _verticalSplitter.DragDelta += (_, e) =>
        {
            double available = Math.Max(1, _verticalRoot.ActualHeight - DividerHeight);
            double current = _draggedSplit ?? VisibleSplit(_style.VerticalSplitPercent, available);
            _draggedSplit = Math.Clamp(current + 100 * e.VerticalChange / available, 20, 80);
            ApplyVerticalSplit();
        };
        _verticalSplitter.DragCompleted += (_, e) =>
        {
            double? split = _draggedSplit;
            _draggedSplit = null;
            if (!e.Canceled && split is { } value && (int)Math.Round(value) != _style.VerticalSplitPercent)
            {
                _style = _style with { VerticalSplitPercent = (int)Math.Round(value) };
                VerticalSplitChanged?.Invoke(_style.VerticalSplitPercent);
            }
            ApplyVerticalSplit();
        };
    }

    private void ApplyVerticalSplit()
    {
        double visible = VisibleSplit(_draggedSplit ?? _style.VerticalSplitPercent, _verticalRoot.Height - DividerHeight);
        _verticalRoot.RowDefinitions[0].Height = new GridLength(visible, GridUnitType.Star);
        _verticalRoot.RowDefinitions[2].Height = new GridLength(100 - visible, GridUnitType.Star);
    }

    private double VisibleSplit(double percent, double available)
    {
        available = Math.Max(available, MinimumPanelHeight);
        double lower = Math.Max(20, RulesMinimum / available * 100);
        double upper = Math.Min(80, 100 - ResultsMinimum / available * 100);
        return Math.Clamp(percent, Math.Min(lower, upper), Math.Max(lower, upper));
    }

    private void MeasureVerticalRules()
    {
        if (_verticalRulesViewport.ActualWidth <= 0) return;
        double width = _verticalRulesViewport.ActualWidth;
        _verticalRules.Width = _verticalRulesRepeat.Width = width;
        _verticalRules.Measure(new Size(width, double.PositiveInfinity));
        _verticalCycle = Math.Max(_verticalRules.DesiredSize.Height + 20, _verticalRulesViewport.ActualHeight);
        _verticalOffset %= Math.Max(1, _verticalCycle);
        PositionVerticalRules();
    }

    private void PositionVerticalRules()
    {
        Canvas.SetTop(_verticalRules, -_verticalOffset);
        Canvas.SetTop(_verticalRulesRepeat, _verticalCycle - _verticalOffset);
    }

    private void RenderVerticalResults(bool resetScroll = false)
    {
        if (!Vertical || _verticalResultsViewport.ActualWidth <= 0) return;
        var entries = _compactOnly ? Enumerable.Empty<string>() : _results.Reverse();
        if (_compact is not null) entries = entries.Prepend(_compact);
        string text = string.Join("\n\n────────\n\n", entries);
        if (text.Length == 0) text = "等待查询或执行结果";
        if (!resetScroll && _verticalResults.Text == text) return;
        _verticalResults.Text = text;
        _verticalResults.Width = _verticalResultsViewport.ActualWidth;
        _verticalResults.Measure(new Size(_verticalResults.Width, double.PositiveInfinity));
        double view = _verticalResultsViewport.ActualHeight;
        double height = _verticalResults.DesiredSize.Height;
        _verticalResultScroll = view > 0 && height > view
            ? new OverlayScrollState(view, height, Math.Max(ScrollPixelsPerStep, (height - view) / 100), 1) : null;
        Canvas.SetTop(_verticalResults, 0);
    }

    private void AddHeader()
    {
        _header.FontFamily = new FontFamily(_style.Font);
        _header.FontSize = _style.HeaderSize;
        _header.FontWeight = FontWeights.Bold;
        _header.Foreground = BrushFrom(_style.HeaderColor);
        _header.Text = _headerText.Replace('\n', ' ').Replace('\r', ' ');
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
        Canvas.SetZIndex(grip, 1);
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
    internal event Action<int>? VerticalSplitChanged;
    public OverlayStyle OverlayAppearance => _style;

    public void SetHeader(string text)
    {
        bool changed = _headerText != text;
        _headerText = text;
        if (Vertical)
        {
            if (!changed) return;
            _verticalRules.Text = _verticalRulesRepeat.Text = _headerText;
            _verticalOffset = 0;
            MeasureVerticalRules();
            return;
        }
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

    private double ColumnWidth => Vertical ? Math.Max(1, _verticalResultsViewport.ActualWidth + 20) :
        (Math.Max(ActualWidth, MinWidth) - 24) / _style.Columns;
    private double ContentTop => Math.Max(_style.TopGap, _style.HeaderSize + 18);
    private double ContentBottom => Math.Max(ActualHeight, MinHeight) - 12;

    internal bool CanShowCompactResult => (Vertical ? _verticalResultsViewport.ActualHeight : ContentBottom - ContentTop) >= CompactHeight();

    internal bool CanFitCompactResult() => _ordinaryFitsWithCompact ??= MeasureCompactFit();

    private bool MeasureCompactFit()
    {
        if (Vertical) return CanShowCompactResult;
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
        if (!needsLayout && _compact == text) return text is not null && (Vertical || _lineFrames[0].IsVisible);
        _compact = text;
        _compactOnly = compactOnly;
        if (needsLayout || Vertical) RenderResults();
        else if (text is not null) _lineTexts[0].Text = text;
        return text is not null && (Vertical || _lineFrames[0].IsVisible);
    }

    public void SetStyle(OverlayStyle style)
    {
        bool layoutChanged = style.Layout != _style.Layout;
        _style = style.Validate();
        if (layoutChanged) ApplyLayoutSize();
        else if (Vertical)
        {
            ApplyMinimumHeight();
            MaxHeight = Math.Max(MinHeight, SystemParameters.WorkArea.Height - 24);
        }
        _ordinaryFitsWithCompact = null;
        _header.FontFamily = new FontFamily(_style.Font);
        _header.FontSize = _style.HeaderSize;
        _header.Foreground = BrushFrom(_style.HeaderColor);
        _header.Text = _headerText.Replace('\n', ' ').Replace('\r', ' ');
        foreach (var line in _lineTexts)
        {
            line.FontFamily = new FontFamily(_style.Font);
            line.FontSize = _style.ResultSize;
            line.Foreground = BrushFrom(_style.ResultColor);
        }
        ApplyVerticalFonts();
        _verticalRules.Text = _verticalRulesRepeat.Text = _headerText;
        _verticalOffset = 0;
        MeasureVerticalRules();
        RenderResults();
        if (Vertical) RenderVerticalResults(resetScroll: true);
    }

    private void RenderResults()
    {
        _header.Visibility = Vertical ? Visibility.Collapsed : Visibility.Visible;
        _verticalRoot.Visibility = Vertical ? Visibility.Visible : Visibility.Collapsed;
        if (Vertical)
        {
            if (!_canvas.Children.Contains(_verticalRoot)) _canvas.Children.Add(_verticalRoot);
            foreach (var frame in _lineFrames) frame.Visibility = Visibility.Collapsed;
            _verticalRoot.Width = Math.Max(ActualWidth, MinWidth);
            _verticalRoot.Height = Math.Max(ActualHeight, MinHeight) - 20;
            ApplyVerticalSplit();
            RenderVerticalResults();
            return;
        }
        _canvas.Children.Remove(_verticalRoot);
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
        if (Vertical)
        {
            if (_verticalResultScroll is { } scroll)
            {
                scroll.Step(now);
                Canvas.SetTop(_verticalResults, -scroll.Offset);
            }
            return;
        }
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
        if (Vertical)
        {
            if (_verticalCycle <= 0 || string.IsNullOrWhiteSpace(_verticalRules.Text)) return;
            _verticalOffset = (_verticalOffset + ScrollPixelsPerStep) % _verticalCycle;
            PositionVerticalRules();
            return;
        }
        _header.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double headerWidth = _header.DesiredSize.Width;
        _headerOffset -= ScrollPixelsPerStep;
        if (_headerOffset + headerWidth < 0)
            _headerOffset = Math.Max(ActualWidth, MinWidth);
        Canvas.SetLeft(_header, _headerOffset);
    }

    private void OnPointerDown(object sender, MouseButtonEventArgs e)
    {
        if (Vertical && (_verticalSplitter.IsMouseOver || _verticalSplitter.IsDragging)) return;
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
