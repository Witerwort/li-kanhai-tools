namespace LiKanhaiTools;

internal static class SearchTerms
{
    public static bool Contains(string text, string query) =>
        text.Contains(query, StringComparison.OrdinalIgnoreCase);

    public static bool Numbered(int id, string name, string query) =>
        id.ToString("D4").Contains(query, StringComparison.Ordinal) || Contains(name, query);

    public static bool Officer(int status, int category, int id, string name, string city, string query)
    {
        bool included = category switch
        {
            1 => status <= 6,
            2 => status == 7,
            3 => status == 8,
            4 => status == 9,
            _ => true
        };
        return included && (Numbered(id, name, query) || Contains(city, query));
    }
}
