// SPDX-License-Identifier: GPL-3.0-or-later
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace LarpLauncher;

/// <summary>
/// A colour button that opens a chart with a draggable point: hue left to right, vivid at the top fading to
/// white at the bottom. An LED has no "dark" colours, so brightness is always full. The value is "" (the
/// default blue), "off", or RRGGBB.
/// </summary>
public sealed class LightbarPicker : Grid
{
    const double ChartW = 280, ChartH = 160;
    static readonly Color DefaultBlue = Color.FromRgb(0x20, 0x40, 0xFF);

    readonly Action<string> set;
    readonly Border swatch = new() { Width = 18, Height = 18, BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock label = new() { Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    readonly Ellipse thumb = new()
    {
        Width = 16, Height = 16, Stroke = Brushes.White, StrokeThickness = 2, IsHitTestVisible = false,
        HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
        Effect = new System.Windows.Media.Effects.DropShadowEffect { ShadowDepth = 1, BlurRadius = 4, Opacity = 0.7 },
    };
    readonly Popup popup = new() { StaysOpen = false, AllowsTransparency = true, Placement = PlacementMode.Bottom, PopupAnimation = PopupAnimation.Fade };
    readonly Grid chart = new() { Width = ChartW, Height = ChartH, Cursor = Cursors.Cross };
    string value;

    public LightbarPicker(string current, Action<string> set)
    {
        this.set = set;
        value = current;
        Brush Res(string k) => (Brush)Application.Current.FindResource(k);
        swatch.BorderBrush = Res("Line2Brush");

        var content = new StackPanel { Orientation = Orientation.Horizontal };
        content.Children.Add(swatch);
        content.Children.Add(label);
        var open = new Button { Content = content, HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(10, 7, 10, 7) };
        open.Click += (_, _) => { PlaceThumb(); popup.IsOpen = true; };
        Children.Add(open);

        // The chart: a hue sweep with white rising from the bottom.
        var hues = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
        for (int i = 0; i <= 6; i++) hues.GradientStops.Add(new GradientStop(FromHsv(i * 60 % 360, 1), i / 6.0));
        chart.Children.Add(new Rectangle { Fill = hues });
        chart.Children.Add(new Rectangle
        {
            Fill = new LinearGradientBrush(Color.FromArgb(0, 255, 255, 255), Colors.White, new Point(0, 0), new Point(0, 1)),
        });
        chart.Children.Add(thumb);
        chart.MouseLeftButtonDown += (_, e) => { chart.CaptureMouse(); Drag(e.GetPosition(chart)); };
        chart.MouseMove += (_, e) => { if (chart.IsMouseCaptured) Drag(e.GetPosition(chart)); };
        chart.MouseLeftButtonUp += (_, _) => { if (chart.IsMouseCaptured) { chart.ReleaseMouseCapture(); set(value); } };

        var reset = new Button { Content = "Default", Padding = new Thickness(12, 5, 12, 5) };
        reset.Click += (_, _) => { value = ""; Show(); set(value); popup.IsOpen = false; };
        var off = new Button { Content = "Off", Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(8, 0, 0, 0) };
        off.Click += (_, _) => { value = "off"; Show(); set(value); popup.IsOpen = false; };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
        buttons.Children.Add(reset);
        buttons.Children.Add(off);

        var panel = new StackPanel();
        panel.Children.Add(new Border { BorderBrush = Res("Line2Brush"), BorderThickness = new Thickness(1), Child = chart });
        panel.Children.Add(buttons);
        popup.PlacementTarget = open;
        popup.Child = new Border
        {
            Background = Res("RaisedBrush"), BorderBrush = Res("Line2Brush"), BorderThickness = new Thickness(1),
            Padding = new Thickness(14), Margin = new Thickness(0, 4, 0, 0), Child = panel,
        };
        Show();
    }

    void Drag(Point p)
    {
        double x = Math.Clamp(p.X, 0, ChartW), y = Math.Clamp(p.Y, 0, ChartH);
        var c = FromHsv(x / ChartW * 360, 1 - y / ChartH);
        value = $"{c.R:X2}{c.G:X2}{c.B:X2}";
        thumb.Margin = new Thickness(x - 8, y - 8, 0, 0);
        Show();
    }

    void Show()
    {
        if (value.Equals("off", StringComparison.OrdinalIgnoreCase))
        {
            swatch.Background = Brushes.Transparent;
            label.Text = "Off";
        }
        else if (TryParse(value, out var c))
        {
            swatch.Background = new SolidColorBrush(c);
            label.Text = "#" + value.ToUpperInvariant();
        }
        else
        {
            swatch.Background = new SolidColorBrush(DefaultBlue);
            label.Text = "Blue (default)";
        }
    }

    void PlaceThumb()
    {
        var c = TryParse(value, out var parsed) ? parsed : DefaultBlue;
        var (h, s) = ToHueSat(c);
        thumb.Visibility = value.Equals("off", StringComparison.OrdinalIgnoreCase) ? Visibility.Hidden : Visibility.Visible;
        thumb.Margin = new Thickness(h / 360 * ChartW - 8, (1 - s) * ChartH - 8, 0, 0);
    }

    static bool TryParse(string hex, out Color c)
    {
        c = default;
        if (hex.Length != 6 || !int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var n)) return false;
        c = Color.FromRgb((byte)(n >> 16), (byte)(n >> 8), (byte)n);
        return true;
    }

    /// <summary>Full-brightness colour for a hue (degrees) and saturation (0..1).</summary>
    static Color FromHsv(double h, double s)
    {
        h = (h % 360 + 360) % 360;
        double c = s, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = 1 - c;
        var (r, g, b) = h switch
        {
            < 60 => (c, x, 0.0), < 120 => (x, c, 0.0), < 180 => (0.0, c, x), < 240 => (0.0, x, c), < 300 => (x, 0.0, c), _ => (c, 0.0, x),
        };
        return Color.FromRgb((byte)Math.Round((r + m) * 255), (byte)Math.Round((g + m) * 255), (byte)Math.Round((b + m) * 255));
    }

    static (double Hue, double Sat) ToHueSat(Color c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
        double h = d == 0 ? 0 : max == r ? 60 * ((g - b) / d % 6) : max == g ? 60 * ((b - r) / d + 2) : 60 * ((r - g) / d + 4);
        return ((h + 360) % 360, max == 0 ? 0 : d / max);
    }
}
