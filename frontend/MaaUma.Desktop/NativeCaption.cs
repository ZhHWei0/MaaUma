using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace MaaUma.Desktop;

internal static class NativeCaption
{
    private const int UseImmersiveDarkMode = 20;
    private const int CaptionColor = 35;
    private const int TextColor = 36;
    private const uint ColorDefault = 0xFFFFFFFF;

    internal static void Apply(Window window, bool dark)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return;
        var highContrast = SystemParameters.HighContrast;
        Set(handle, UseImmersiveDarkMode, dark && !highContrast ? 1u : 0u);
        // Windows 11 supports explicit caption colors, matching the chosen app theme
        // independently of the system-wide setting. Retain native window controls.
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000)) return;
        Set(handle, CaptionColor, highContrast ? ColorDefault : ReadColor(window, "Canvas"));
        Set(handle, TextColor, highContrast ? ColorDefault : ReadColor(window, "Text"));
    }

    private static uint ReadColor(Window window, string key) => window.TryFindResource(key) is SolidColorBrush brush
        ? (uint)(brush.Color.R | brush.Color.G << 8 | brush.Color.B << 16) : ColorDefault;

    private static void Set(IntPtr handle, int attribute, uint value) => _ = DwmSetWindowAttribute(handle, attribute, ref value, sizeof(uint));

    [DllImport("dwmapi.dll", ExactSpelling = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref uint value, int size);
}
