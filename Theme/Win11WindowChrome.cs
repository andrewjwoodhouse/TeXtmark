using System.Drawing;
using System.Runtime.InteropServices;

namespace ModE.Theme;

public static partial class Win11WindowChrome
{
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWA_BORDER_COLOR = 34;
    private const int DWMWA_CAPTION_COLOR = 35;
    private const int DWMWA_TEXT_COLOR = 36;
    private const int DWMWA_SYSTEMBACKDROP_TYPE = 38;

    private const int DWMWCP_ROUND = 2;
    private const int DWMSBT_MAINWINDOW = 2; // Mica

    [LibraryImport("dwmapi.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    [LibraryImport("uxtheme.dll", StringMarshalling = StringMarshalling.Utf16)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int SetWindowTheme(IntPtr hwnd, string? pszSubAppName, string? pszSubIdList);

    public static void ApplyToForm(Form form, FluentPalette palette)
    {
        if (!form.IsHandleCreated)
        {
            return;
        }

        IntPtr hwnd = form.Handle;

        int useDark = palette.IsDark ? 1 : 0;
        TrySetDwmAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, useDark);

        int cornerPreference = DWMWCP_ROUND;
        TrySetDwmAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, cornerPreference);

        int captionColor = ToColorRef(palette.ChromeBackground);
        TrySetDwmAttribute(hwnd, DWMWA_CAPTION_COLOR, captionColor);

        int textColor = ToColorRef(palette.TextPrimary);
        TrySetDwmAttribute(hwnd, DWMWA_TEXT_COLOR, textColor);

        int borderColor = ToColorRef(palette.BorderSubtle);
        TrySetDwmAttribute(hwnd, DWMWA_BORDER_COLOR, borderColor);

        int backdrop = DWMSBT_MAINWINDOW;
        TrySetDwmAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, backdrop);
    }

    public static void ApplyScrollbarTheme(Control control, bool isDark)
    {
        if (!control.IsHandleCreated)
        {
            return;
        }

        try
        {
            _ = SetWindowTheme(control.Handle, isDark ? "DarkMode_Explorer" : "Explorer", null);
        }
        catch
        {
            // Ignore on platforms where DarkMode_Explorer is not supported.
        }
    }

    private static void TrySetDwmAttribute(IntPtr hwnd, int attribute, int value)
    {
        try
        {
            _ = DwmSetWindowAttribute(hwnd, attribute, ref value, sizeof(int));
        }
        catch
        {
            // Ignore on older Windows versions that do not support the attribute.
        }
    }

    private static int ToColorRef(Color color) =>
        color.R | (color.G << 8) | (color.B << 16);
}
