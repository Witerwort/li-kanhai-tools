namespace LiKanhaiTools;

internal static class MessageRules
{
    public static bool Matches(string user, string text, string query) =>
        query.Length == 0 || SearchTerms.Contains(user, query) || SearchTerms.Contains(text, query);

    public static string CsvCell(string value)
    {
        string safe = value.TrimStart().StartsWith('=') || value.TrimStart().StartsWith('+')
            || value.TrimStart().StartsWith('-') || value.TrimStart().StartsWith('@') ? "'" + value : value;
        return safe.IndexOfAny([',', '"', '\r', '\n']) < 0
            ? safe : "\"" + safe.Replace("\"", "\"\"") + "\"";
    }
}
