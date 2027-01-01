using System.Runtime.InteropServices;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;

namespace MiNaTube;

/// <summary>Giao diện "auto" (theo Windows), "light" hoặc "dark".</summary>
internal static class Theme
{
    public static string Next(string theme) => theme switch { "auto" => "light", "light" => "dark", _ => "auto" };

    public static string Label(string theme) => theme switch { "light" => "☀ Sáng", "dark" => "☾ Tối", _ => "◐ Tự động" };

    public static CoreWebView2PreferredColorScheme Scheme(string theme) => theme switch
    {
        "light" => CoreWebView2PreferredColorScheme.Light,
        "dark" => CoreWebView2PreferredColorScheme.Dark,
        _ => CoreWebView2PreferredColorScheme.Auto,
    };

    public static bool IsDark(string theme) => theme == "dark" || (theme != "light" &&
        Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is 0);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    // Thanh tiêu đề theo cùng tông (Windows cũ không hỗ trợ thì bỏ qua).
    public static void TitleBar(Form form, bool dark)
    {
        int value = dark ? 1 : 0;
        DwmSetWindowAttribute(form.Handle, 20, ref value, sizeof(int));
    }
}
