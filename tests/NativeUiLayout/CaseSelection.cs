using System.Globalization;

namespace NativeUiLayout;

// No ambient selection: a new stage invocation always enumerates the entire group.
internal static class CaseSelection
{
    public static bool TryRead(string[] args, out int? selected)
    {
        selected = null;
        if (args is [var group, var folder, "--case", var number] &&
            group.StartsWith("--", StringComparison.Ordinal) && group != "--case" &&
            !string.IsNullOrWhiteSpace(folder) && folder != "--case" &&
            int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out int value) && value > 0)
        {
            selected = value;
            return true;
        }
        return args.Length <= 2 && !args.Contains("--case");
    }

    public static IEnumerable<int> Numbers(int count, int? selected)
    {
        if (count <= 0 || selected is <= 0 || selected > count)
            throw new ArgumentOutOfRangeException(nameof(selected));
        return selected.HasValue ? [selected.Value] : Enumerable.Range(1, count);
    }
}
