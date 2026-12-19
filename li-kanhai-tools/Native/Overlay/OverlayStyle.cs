using System.Text.RegularExpressions;

namespace LiKanhaiTools.Native.Overlay;

internal enum OverlayMode
{
    DesktopTransparent,
    CaptureTransparent,
    CaptureOpaque
}

internal sealed record OverlayStyle(
    string Font = "Microsoft YaHei UI",
    int HeaderSize = 14,
    int ResultSize = 16,
    string HeaderColor = "#ffe28a",
    string ResultColor = "#ffffff",
    int Rows = 6,
    int TopGap = 40,
    int LineGap = 8,
    int Columns = 1)
{
    public OverlayStyle Validate()
    {
        if (string.IsNullOrWhiteSpace(Font) || Font.Length > 80)
            throw new ArgumentOutOfRangeException(nameof(Font), "请选择有效字体");
        if (HeaderSize is < 8 or > 48) throw new ArgumentOutOfRangeException(nameof(HeaderSize));
        if (ResultSize is < 8 or > 64) throw new ArgumentOutOfRangeException(nameof(ResultSize));
        if (Rows is < 1 or > 10) throw new ArgumentOutOfRangeException(nameof(Rows));
        if (TopGap is < 0 or > 160) throw new ArgumentOutOfRangeException(nameof(TopGap));
        if (LineGap is < 0 or > 60) throw new ArgumentOutOfRangeException(nameof(LineGap));
        if (Columns is < 1 or > 2) throw new ArgumentOutOfRangeException(nameof(Columns));
        ValidateColors();
        return this;
    }

    private void ValidateColors()
    {
        if (!ColorPattern.IsMatch(HeaderColor)) throw new ArgumentException("提示颜色应为 #RRGGBB", nameof(HeaderColor));
        if (!ColorPattern.IsMatch(ResultColor)) throw new ArgumentException("结果颜色应为 #RRGGBB", nameof(ResultColor));
    }

    public int Capacity => Rows * Columns;

    private static readonly Regex ColorPattern = new("^#[0-9a-fA-F]{6}$", RegexOptions.CultureInvariant | RegexOptions.Compiled);
}
