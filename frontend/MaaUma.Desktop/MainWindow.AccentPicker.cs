using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace MaaUma.Desktop;

public partial class MainWindow
{
    private double accentSaturation, accentBrightness;
    private bool syncingAccent;

    private void InitializeAccentPicker()
    {
        LoadAccentDraft(AccentInput.Text);
        AccentInput.TextChanged += (_, _) =>
        {
            var value = AccentInput.Text.Trim();
            if (!syncingAccent && ValidHex(value)) LoadAccentDraft(value);
        };
        AccentHue.ValueChanged += (_, _) =>
        {
            if (!syncingAccent) UpdateAccentDraft();
        };
        AccentPlane.SizeChanged += (_, _) => PositionAccentMarker();
    }

    private void LoadAccentDraft(string hex)
    {
        var color = ParseColor(hex);
        var max = Math.Max(color.R, Math.Max(color.G, color.B));
        var min = Math.Min(color.R, Math.Min(color.G, color.B));
        accentBrightness = max / 255.0;
        accentSaturation = max == 0 ? 0 : (max - min) / (double)max;
        var delta = (double)(max - min);
        var hue = delta == 0 ? 0 : max == color.R ? (color.G - color.B) / delta :
            max == color.G ? 2 + (color.B - color.R) / delta : 4 + (color.R - color.G) / delta;
        syncingAccent = true;
        AccentHue.Value = (60 * hue + 360) % 360;
        syncingAccent = false;
        RefreshAccentDraft(color);
    }

    private void UpdateAccentDraft()
    {
        var color = FromHsv(AccentHue.Value, accentSaturation, accentBrightness);
        syncingAccent = true;
        AccentInput.Text = $"#{color.R:X2}{color.G:X2}{color.B:X2}";
        syncingAccent = false;
        AccentHint.Text = "点击「应用自选色」保存。界面会自动调整对比度以保持可读。";
        RefreshAccentDraft(color);
    }

    private void RefreshAccentDraft(Color color)
    {
        AccentPlane.Background = new SolidColorBrush(FromHsv(AccentHue.Value, 1, 1));
        AccentSwatch.Background = new SolidColorBrush(color);
        PositionAccentMarker();
    }

    private void PositionAccentMarker()
    {
        Canvas.SetLeft(AccentMarker, accentSaturation * AccentPlane.ActualWidth - AccentMarker.Width / 2);
        Canvas.SetTop(AccentMarker, (1 - accentBrightness) * AccentPlane.ActualHeight - AccentMarker.Height / 2);
    }

    private void SetAccentPosition(double saturation, double brightness)
    {
        accentSaturation = Math.Clamp(saturation, 0, 1);
        accentBrightness = Math.Clamp(brightness, 0, 1);
        UpdateAccentDraft();
    }

    private void PickAccentAt(Point point)
    {
        if (AccentPlane.ActualWidth > 0 && AccentPlane.ActualHeight > 0)
            SetAccentPosition(point.X / AccentPlane.ActualWidth, 1 - point.Y / AccentPlane.ActualHeight);
    }

    private void AccentPlanePressed(object sender, MouseButtonEventArgs e)
    {
        AccentPlane.Focus();
        AccentPlane.CaptureMouse();
        PickAccentAt(e.GetPosition(AccentPlane));
        e.Handled = true;
    }

    private void AccentPlaneMoved(object sender, MouseEventArgs e)
    {
        if (AccentPlane.IsMouseCaptured && e.LeftButton == MouseButtonState.Pressed)
            PickAccentAt(e.GetPosition(AccentPlane));
    }

    private void AccentPlaneReleased(object sender, MouseButtonEventArgs e)
    {
        if (!AccentPlane.IsMouseCaptured) return;
        PickAccentAt(e.GetPosition(AccentPlane));
        AccentPlane.ReleaseMouseCapture();
        e.Handled = true;
    }

    private void AccentPlaneKeyDown(object sender, KeyEventArgs e)
    {
        const double step = 0.02;
        switch (e.Key)
        {
            case Key.Left: SetAccentPosition(accentSaturation - step, accentBrightness); break;
            case Key.Right: SetAccentPosition(accentSaturation + step, accentBrightness); break;
            case Key.Up: SetAccentPosition(accentSaturation, accentBrightness + step); break;
            case Key.Down: SetAccentPosition(accentSaturation, accentBrightness - step); break;
            default: return;
        }
        e.Handled = true;
    }

    private static Color FromHsv(double hue, double saturation, double brightness)
    {
        var h = hue % 360 / 60;
        var chroma = brightness * saturation;
        var x = chroma * (1 - Math.Abs(h % 2 - 1));
        var (r, g, b) = (int)h switch
        {
            0 => (chroma, x, 0.0),
            1 => (x, chroma, 0.0),
            2 => (0.0, chroma, x),
            3 => (0.0, x, chroma),
            4 => (x, 0.0, chroma),
            _ => (chroma, 0.0, x),
        };
        var match = brightness - chroma;
        byte Channel(double value) => (byte)Math.Round((value + match) * 255);
        return Color.FromRgb(Channel(r), Channel(g), Channel(b));
    }
}
