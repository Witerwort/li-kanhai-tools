using System.IO;
using System.Text.Json;

namespace LiKanhaiTools;

internal sealed record UpdatePreferences(string? IgnoredVersion = null)
{
    private static string FilePath(string? directory) => Path.Combine(directory ?? AppContext.BaseDirectory, "update-settings.json");

    internal static UpdatePreferences Load(string? directory = null)
    {
        try { return JsonSerializer.Deserialize<UpdatePreferences>(File.ReadAllText(FilePath(directory))) ?? new(); }
        catch (IOException) { return new(); }
        catch (UnauthorizedAccessException) { return new(); }
        catch (JsonException) { return new(); }
    }

    internal bool Ignores(UpdateRelease release) =>
        System.Version.TryParse(IgnoredVersion, out var ignored) &&
        System.Version.TryParse(release.Version, out var available) && ignored == available;

    internal static void Ignore(UpdateRelease release, string? directory = null)
    {
        var path = FilePath(directory);
        var root = JsonObjectFile.Read(path);
        if (root[nameof(IgnoredVersion)] is { } version && version.GetValueKind() != JsonValueKind.String)
            throw new InvalidDataException("忽略版本字段必须是字符串或空值，已保留原文件。");
        root[nameof(IgnoredVersion)] = release.Version;
        JsonObjectFile.Save(path, root);
    }
}
