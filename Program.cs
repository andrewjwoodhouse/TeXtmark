using ModE.Core;
using ModE.Theme;

namespace ModE;

internal static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();

        AppSettings settings = AppSettings.Load();
        FluentTheme.Mode = settings.ThemeMode;

#pragma warning disable WFO5001 // SystemColorMode API in .NET 9/10 WinForms
        SystemColorMode colorMode = settings.ThemeMode switch
        {
            AppThemeMode.Dark => SystemColorMode.Dark,
            AppThemeMode.Light => SystemColorMode.Classic,
            _ => SystemColorMode.System
        };
        Application.SetColorMode(colorMode);
#pragma warning restore WFO5001

        string? initialFile = args.Length > 0 && File.Exists(args[0]) ? args[0] : null;
        Application.Run(new Form1(settings, initialFile));
    }
}
