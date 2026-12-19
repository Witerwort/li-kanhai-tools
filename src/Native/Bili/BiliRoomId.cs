using System.Globalization;

namespace LiKanhaiTools.Native.Bili;

internal static class BiliRoomId
{
    public static bool TryParse(string? input, out long roomId)
    {
        roomId = 0;
        var value = input?.Trim();
        if (string.IsNullOrEmpty(value)) return false;
        if (TryPositiveDigits(value, out roomId)) return true;
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || !uri.Host.Equals("live.bilibili.com", StringComparison.OrdinalIgnoreCase)) return false;
        var first = uri.AbsolutePath.Trim('/').Split('/', 2)[0];
        return TryPositiveDigits(first, out roomId);
    }

    private static bool TryPositiveDigits(string value, out long result)
    {
        result = 0;
        return value.Length > 0 && value.All(c => c is >= '0' and <= '9')
            && value[0] != '0'
            && long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out result)
            && result > 0;
    }
}
