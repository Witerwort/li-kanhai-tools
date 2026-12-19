namespace LiKanhaiTools;

internal static class RegionRules
{
    public static bool Matches(int id, string name, int cityId, string city, int selectedCity, string query) =>
        (selectedCity == 0 || cityId == selectedCity) &&
        (query.Length == 0 || SearchTerms.Contains(name, query) || SearchTerms.Contains(city, query) ||
         id.ToString(System.Globalization.CultureInfo.InvariantCulture) == query);

    public static int Scale(int original, int? input, bool percent) => input switch
    {
        null => original,
        int value when percent => (int)Math.Round(original * (double)value / 100, MidpointRounding.AwayFromZero),
        int value => value
    };
}
