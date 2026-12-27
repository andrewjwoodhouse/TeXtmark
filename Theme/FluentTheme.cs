using Microsoft.Win32;
using System.Collections.Concurrent;
using System.Drawing;

namespace ModE.Theme;

public enum AppThemeMode
{
    System,
    Light,
    Dark
}

public sealed record FluentPalette
{
    public required bool IsDark { get; init; }

    // Layer & surface tokens (Fluent 2 Design System)
    public required Color LayerBackground { get; init; }
    public required Color ChromeBackground { get; init; }
    public required Color SurfacePrimary { get; init; }
    public required Color SurfaceSecondary { get; init; }
    public required Color SurfaceElevated { get; init; }

    // Interactive subtle fills
    public required Color SubtleHover { get; init; }
    public required Color SubtlePressed { get; init; }
    public required Color SubtleSelected { get; init; }

    // Borders & dividers
    public required Color BorderSubtle { get; init; }
    public required Color BorderControl { get; init; }
    public required Color Divider { get; init; }

    // Text tokens
    public required Color TextPrimary { get; init; }
    public required Color TextSecondary { get; init; }
    public required Color TextTertiary { get; init; }
    public required Color TextDisabled { get; init; }

    // Accent tokens
    public required Color Accent { get; init; }
    public required Color AccentHover { get; init; }
    public required Color AccentPressed { get; init; }
    public required Color AccentSubtle { get; init; }
    public required Color TextOnAccent { get; init; }

    // Semantic status
    public required Color DirtyDot { get; init; }
    public required Color SavedDot { get; init; }

    public static string ToCssHex(Color color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}";
}

public static class FluentTheme
{
    private readonly record struct FontCacheKey(string Family, float Size, FontStyle Style);

    private static readonly ConcurrentDictionary<FontCacheKey, Font> FontCache = new();
    private static AppThemeMode _mode = AppThemeMode.System;
    private static FluentPalette _current = BuildPalette(ResolveIsDark(AppThemeMode.System));

    public static event EventHandler? ThemeChanged;

    public static AppThemeMode Mode
    {
        get => _mode;
        set
        {
            if (_mode == value)
            {
                return;
            }

            _mode = value;
            Refresh();
        }
    }

    public static FluentPalette Current => _current;

    public static bool IsDark => _current.IsDark;

    private static readonly (string Ui, string Mono, string Icon) ResolvedFonts = ResolveFontFamilies();

    public static string UiFontFamily => ResolvedFonts.Ui;

    public static string MonoFontFamily => ResolvedFonts.Mono;

    public static string IconFontFamily => ResolvedFonts.Icon;

    static FluentTheme()
    {
        SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color)
            {
                Refresh();
            }
        };
    }

    public static void Refresh()
    {
        bool isDark = ResolveIsDark(_mode);
        FluentPalette next = BuildPalette(isDark);
        if (next == _current)
        {
            return;
        }

        _current = next;
        ThemeChanged?.Invoke(null, EventArgs.Empty);
    }

    /// <summary>
    /// Returns a shared, cached UI Font instance. Callers must NOT dispose cached fonts.
    /// </summary>
    public static Font GetUiFont(float size, FontStyle style = FontStyle.Regular) =>
        FontCache.GetOrAdd(new FontCacheKey(UiFontFamily, size, style), static k => new Font(k.Family, k.Size, k.Style, GraphicsUnit.Point));

    /// <summary>
    /// Returns a shared, cached monospace Font instance. Callers must NOT dispose cached fonts.
    /// </summary>
    public static Font GetMonoFont(float size, FontStyle style = FontStyle.Regular) =>
        FontCache.GetOrAdd(new FontCacheKey(MonoFontFamily, size, style), static k => new Font(k.Family, k.Size, k.Style, GraphicsUnit.Point));

    /// <summary>
    /// Returns a shared, cached Fluent icon Font instance. Callers must NOT dispose cached fonts.
    /// </summary>
    public static Font GetIconFont(float size) =>
        FontCache.GetOrAdd(new FontCacheKey(IconFontFamily, size, FontStyle.Regular), static k => new Font(k.Family, k.Size, k.Style, GraphicsUnit.Point));

    private static bool ResolveIsDark(AppThemeMode mode) => mode switch
    {
        AppThemeMode.Dark => true,
        AppThemeMode.Light => false,
        _ => IsSystemDarkMode()
    };

    private static bool IsSystemDarkMode()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            if (key?.GetValue("AppsUseLightTheme") is int value)
            {
                return value == 0;
            }
        }
        catch
        {
            // Fall back to light mode if registry access is unavailable.
        }

        return false;
    }

    private static Color TryGetSystemAccentColor(bool isDark)
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\DWM");
            if (key?.GetValue("AccentColor") is int abgr)
            {
                int r = abgr & 0xFF;
                int g = (abgr >> 8) & 0xFF;
                int b = (abgr >> 16) & 0xFF;
                Color raw = Color.FromArgb(255, r, g, b);
                return AdjustAccentForContrast(raw, isDark);
            }
        }
        catch
        {
            // Fall back to Fluent 2 default accent.
        }

        return isDark ? Color.FromArgb(96, 205, 255) : Color.FromArgb(0, 103, 192);
    }

    private static Color AdjustAccentForContrast(Color color, bool isDark)
    {
        double luminance = (0.299 * color.R + 0.587 * color.G + 0.114 * color.B) / 255.0;
        if (isDark && luminance < 0.45)
        {
            return Blend(color, Color.White, 0.35f);
        }

        if (!isDark && luminance > 0.65)
        {
            return Blend(color, Color.Black, 0.30f);
        }

        return color;
    }

    public static Color Blend(Color a, Color b, float amount)
    {
        amount = Math.Clamp(amount, 0f, 1f);
        int r = (int)Math.Round(a.R + (b.R - a.R) * amount);
        int g = (int)Math.Round(a.G + (b.G - a.G) * amount);
        int bl = (int)Math.Round(a.B + (b.B - a.B) * amount);
        return Color.FromArgb(255, r, g, bl);
    }

    private static FluentPalette BuildPalette(bool isDark)
    {
        Color accent = TryGetSystemAccentColor(isDark);

        if (isDark)
        {
            return new FluentPalette
            {
                IsDark = true,
                LayerBackground = Color.FromArgb(32, 32, 32),      // #202020 Mica Base
                ChromeBackground = Color.FromArgb(32, 32, 32),     // #202020
                SurfacePrimary = Color.FromArgb(39, 39, 39),       // #272727 Card Fill
                SurfaceSecondary = Color.FromArgb(45, 45, 45),     // #2D2D2D Header / Control
                SurfaceElevated = Color.FromArgb(52, 52, 52),      // #343434 Elevated Pill / Popup
                SubtleHover = Color.FromArgb(54, 54, 54),          // #363636
                SubtlePressed = Color.FromArgb(46, 46, 46),        // #2E2E2E
                SubtleSelected = Color.FromArgb(58, 58, 58),       // #3A3A3A
                BorderSubtle = Color.FromArgb(56, 56, 56),         // #383838
                BorderControl = Color.FromArgb(72, 72, 72),        // #484848
                Divider = Color.FromArgb(52, 52, 52),              // #343434
                TextPrimary = Color.FromArgb(255, 255, 255),       // #FFFFFF
                TextSecondary = Color.FromArgb(200, 200, 200),     // #C8C8C8
                TextTertiary = Color.FromArgb(148, 148, 148),      // #949494
                TextDisabled = Color.FromArgb(110, 110, 110),      // #6E6E6E
                Accent = accent,
                AccentHover = Blend(accent, Color.White, 0.14f),
                AccentPressed = Blend(accent, Color.Black, 0.12f),
                AccentSubtle = Blend(Color.FromArgb(39, 39, 39), accent, 0.18f),
                TextOnAccent = Color.FromArgb(0, 0, 0),
                DirtyDot = Color.FromArgb(252, 225, 0),            // Fluent Caution Yellow
                SavedDot = Color.FromArgb(108, 203, 95)            // Fluent Success Green
            };
        }

        return new FluentPalette
        {
            IsDark = false,
            LayerBackground = Color.FromArgb(243, 243, 243),       // #F3F3F3 Mica Base
            ChromeBackground = Color.FromArgb(243, 243, 243),      // #F3F3F3
            SurfacePrimary = Color.FromArgb(255, 255, 255),        // #FFFFFF Card Fill
            SurfaceSecondary = Color.FromArgb(249, 249, 249),      // #F9F9F9 Header / Control
            SurfaceElevated = Color.FromArgb(255, 255, 255),       // #FFFFFF Elevated Pill / Popup
            SubtleHover = Color.FromArgb(234, 234, 234),           // #EAEAEA
            SubtlePressed = Color.FromArgb(224, 224, 224),         // #E0E0E0
            SubtleSelected = Color.FromArgb(230, 238, 248),        // #E6EEF8
            BorderSubtle = Color.FromArgb(229, 229, 229),          // #E5E5E5
            BorderControl = Color.FromArgb(209, 209, 209),         // #D1D1D1
            Divider = Color.FromArgb(229, 229, 229),               // #E5E5E5
            TextPrimary = Color.FromArgb(26, 26, 26),              // #1A1A1A
            TextSecondary = Color.FromArgb(92, 92, 92),            // #5C5C5C
            TextTertiary = Color.FromArgb(132, 132, 132),          // #848484
            TextDisabled = Color.FromArgb(166, 166, 166),          // #A6A6A6
            Accent = accent,
            AccentHover = Blend(accent, Color.White, 0.10f),
            AccentPressed = Blend(accent, Color.Black, 0.14f),
            AccentSubtle = Blend(Color.White, accent, 0.11f),
            TextOnAccent = Color.FromArgb(255, 255, 255),
            DirtyDot = Color.FromArgb(196, 130, 14),               // Fluent Caution Amber
            SavedDot = Color.FromArgb(15, 123, 15)                 // Fluent Success Green
        };
    }

    private static (string Ui, string Mono, string Icon) ResolveFontFamilies()
    {
        HashSet<string> installed;
        using (var collection = new System.Drawing.Text.InstalledFontCollection())
        {
            installed = new HashSet<string>(collection.Families.Length, StringComparer.OrdinalIgnoreCase);
            foreach (FontFamily family in collection.Families)
            {
                installed.Add(family.Name);
            }
        }

        string fallback = SystemFonts.DefaultFont.FontFamily.Name;
        static string Pick(HashSet<string> set, string defaultName, params string[] candidates)
        {
            foreach (string candidate in candidates)
            {
                if (set.Contains(candidate))
                {
                    return candidate;
                }
            }

            return defaultName;
        }

        return (
            Pick(installed, fallback, "Segoe UI Variable Text", "Segoe UI Variable Display", "Segoe UI"),
            Pick(installed, fallback, "Cascadia Code", "Cascadia Mono", "Consolas"),
            Pick(installed, fallback, "Segoe Fluent Icons", "Segoe MDL2 Assets", "Segoe UI Symbol"));
    }
}
