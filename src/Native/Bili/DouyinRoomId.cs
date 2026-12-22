using System.Globalization;

namespace LiKanhaiTools.Native.Bili;

internal static class DouyinRoomId
{
    public static bool TryParse(string? input, out long roomId)
    {
        string value = input?.Trim() ?? "";
        if (Digits(value, out roomId)) return true;
        return Uri.TryCreate(value, UriKind.Absolute, out var uri)
            && uri.Scheme is "http" or "https" && uri.IsDefaultPort && uri.UserInfo.Length == 0
            && uri.IdnHost == "live.douyin.com"
            && Digits(uri.AbsolutePath.Trim('/'), out roomId);
    }

    public static bool IsPage(string? url, long roomId) =>
        url?.StartsWith("https://", StringComparison.OrdinalIgnoreCase) == true
        && TryParse(url, out long id) && id == roomId;

    // The web room number and the internal numeric room_id are different identifiers.
    public static bool TrySocket(string? url, out long internalRoom)
    {
        internalRoom = 0;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || uri.Scheme != "wss" || !uri.IsDefaultPort || uri.UserInfo.Length != 0
            || !uri.IdnHost.StartsWith("webcast", StringComparison.Ordinal)
            || !uri.IdnHost.EndsWith(".douyin.com", StringComparison.Ordinal)
            || uri.AbsolutePath.TrimEnd('/') != "/webcast/im/push/v2") return false;
        long room = 0;
        foreach (var item in uri.Query.TrimStart('?').Split('&'))
        {
            if (!item.StartsWith("room_id=", StringComparison.Ordinal)) continue;
            if (room != 0 || !Digits(item[8..], out room)) return false;
        }
        internalRoom = room;
        return room > 0;
    }

    private static bool Digits(string value, out long number)
    {
        number = 0;
        return value.Length is > 0 and <= 19 && value[0] != '0' && value.All(char.IsAsciiDigit)
            && long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out number);
    }
}
