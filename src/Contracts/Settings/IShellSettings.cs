namespace LiKanhaiTools;

internal interface IShellSettings
{
    string ReadExe();
    bool ReadCustomTraitsPreference(string exe);
    void SaveCustomTraitsPreference(string exe, bool enabled);
    void Save(string root, string exe);
    string? SyncLegacy(string exe);
    ThemeMode ReadThemeMode() => ThemeMode.System;
    void SaveThemeMode(ThemeMode mode) { }
}

