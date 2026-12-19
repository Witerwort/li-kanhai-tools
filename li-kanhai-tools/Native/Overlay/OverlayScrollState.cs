using System.Diagnostics;

namespace LiKanhaiTools.Native.Overlay;

/// <summary>
/// Pixel scroll state for one overlay line. Mirrors the Python overlay: the
/// line holds at the start for four seconds, moves two pixels per step, holds
/// again at the end, then restarts.
/// </summary>
internal sealed class OverlayScrollState(double lineWidth, double textWidth,
    double speed = 2, double holdSeconds = 4)
{
    private double _offset;
    private double? _holdUntil;

    public double Offset => _offset;
    public bool NeedsScroll => textWidth > lineWidth;
    public double MaxOffset => Math.Max(0, textWidth - lineWidth);

    public void Reset()
    {
        _offset = 0;
        _holdUntil = null;
    }

    public void Step(double nowSeconds)
    {
        if (!NeedsScroll)
        {
            _offset = 0;
            _holdUntil = null;
            return;
        }
        if (_offset <= 0)
        {
            // 开头先停留 4 秒再开始滚动。
            if (_holdUntil is null) { _holdUntil = nowSeconds + holdSeconds; return; }
            if (nowSeconds < _holdUntil) return;
            _holdUntil = null;
            _offset = Math.Min(speed, MaxOffset);
            return;
        }
        if (_offset >= MaxOffset)
        {
            // 滚动到末尾后停 4 秒，再从头开始。
            if (_holdUntil is null) { _holdUntil = nowSeconds + holdSeconds; return; }
            if (nowSeconds < _holdUntil) return;
            _offset = 0;
            _holdUntil = nowSeconds + holdSeconds;
            return;
        }
        _offset = Math.Min(MaxOffset, _offset + speed);
    }

    public static double NowSeconds() => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
}
