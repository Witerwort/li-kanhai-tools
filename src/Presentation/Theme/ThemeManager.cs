using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;
using MediaColor = System.Windows.Media.Color;

namespace LiKanhaiTools;

internal static class ThemeManager
{
    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private static bool _listening;
    private static bool _exitHooked;

    public static ThemeMode CurrentMode { get; private set; } = ThemeMode.System;
    public static EffectiveTheme CurrentEffective { get; private set; } = EffectiveTheme.Light;
    public static event Action<EffectiveTheme>? ThemeChanged;

    public static bool IsSystemDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(PersonalizeKey);
            return key?.GetValue("AppsUseLightTheme") is int value && value == 0;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            return false;
        }
    }

    public static EffectiveTheme Initialize(ThemeMode initialMode)
    {
        EnsureSystemListener();
        return Apply(initialMode);
    }

    public static EffectiveTheme Apply(ThemeMode mode)
    {
        CurrentMode = mode;
        var effective = ThemePreference.Resolve(mode, IsSystemDark());
        CurrentEffective = effective;

        var app = System.Windows.Application.Current;
        if (app is not null)
        {
            ApplyWpfUiTheme(effective);
            ApplySemanticDictionary(app.Resources, effective);
        }

        ThemeChanged?.Invoke(effective);
        return effective;
    }

    public static void Shutdown()
    {
        if (_listening)
        {
            _listening = false;
            SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        }

        if (_exitHooked && System.Windows.Application.Current is { } app)
        {
            app.Exit -= OnApplicationExit;
        }

        _exitHooked = false;
    }

    private static void EnsureSystemListener()
    {
        if (!_listening)
        {
            _listening = true;
            SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        }

        if (!_exitHooked && System.Windows.Application.Current is { } app)
        {
            _exitHooked = true;
            app.Exit -= OnApplicationExit;
            app.Exit += OnApplicationExit;
        }
    }

    private static void OnApplicationExit(object sender, ExitEventArgs e)
    {
        Shutdown();
    }

    private static void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (CurrentMode != ThemeMode.System)
        {
            return;
        }

        if (e.Category is not (UserPreferenceCategory.General or UserPreferenceCategory.Color or UserPreferenceCategory.VisualStyle))
        {
            return;
        }

        var app = System.Windows.Application.Current;
        if (app is null || app.Dispatcher.HasShutdownStarted)
        {
            return;
        }

        _ = app.Dispatcher.BeginInvoke(() =>
        {
            if (CurrentMode == ThemeMode.System)
            {
                Apply(ThemeMode.System);
            }
        });
    }

    private static void ApplyWpfUiTheme(EffectiveTheme effective)
    {
        try
        {
            var appTheme = effective == EffectiveTheme.Dark ? ApplicationTheme.Dark : ApplicationTheme.Light;
            MediaColor accent = effective == EffectiveTheme.Dark
                ? MediaColor.FromRgb(0xEB, 0x8A, 0x3E)
                : MediaColor.FromRgb(0xD9, 0x6B, 0x27);
            ApplicationThemeManager.Apply(appTheme, WindowBackdropType.None, updateAccent: false);
            ApplicationAccentColorManager.Apply(accent, appTheme);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.WriteLine($"同步 WPF-UI 主题失败：{ex.Message}");
        }
    }

    private static void ApplySemanticDictionary(ResourceDictionary resources, EffectiveTheme effective)
    {
        ResourceDictionary next = effective == EffectiveTheme.Dark ? new DarkTheme() : new LightTheme();
        var merged = resources.MergedDictionaries;
        for (int i = merged.Count - 1; i >= 0; i--)
        {
            if (merged[i] is LightTheme or DarkTheme)
            {
                merged.RemoveAt(i);
            }
        }

        merged.Add(next);
    }
}
