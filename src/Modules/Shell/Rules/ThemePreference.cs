namespace LiKanhaiTools;

internal enum ThemeMode
{
    System,
    Light,
    Dark
}

internal enum EffectiveTheme
{
    Light,
    Dark
}

internal static class ThemePreference
{
    public static ThemeMode Parse(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return ThemeMode.System;
        }

        return raw.Trim().ToLowerInvariant() switch
        {
            "light" => ThemeMode.Light,
            "dark" => ThemeMode.Dark,
            "system" => ThemeMode.System,
            _ => ThemeMode.System
        };
    }

    public static string Serialize(ThemeMode mode) => mode switch
    {
        ThemeMode.Light => "light",
        ThemeMode.Dark => "dark",
        _ => "system"
    };

    public static EffectiveTheme Resolve(ThemeMode mode, bool isSystemDark) => mode switch
    {
        ThemeMode.Light => EffectiveTheme.Light,
        ThemeMode.Dark => EffectiveTheme.Dark,
        _ => isSystemDark ? EffectiveTheme.Dark : EffectiveTheme.Light
    };

    public static ThemeMode Next(ThemeMode current) => current switch
    {
        ThemeMode.System => ThemeMode.Dark,
        ThemeMode.Dark => ThemeMode.Light,
        _ => ThemeMode.System
    };

    public static string Label(ThemeMode mode) => mode switch
    {
        ThemeMode.Light => "暖昼宣纸",
        ThemeMode.Dark => "墨夜深色",
        _ => "跟随系统"
    };
}
