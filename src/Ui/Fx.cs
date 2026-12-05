// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

namespace LarpLauncher;

/// <summary>
/// Neon lettering as light: a wide bloom, a tight halo and a white-hot core, standing off the wall so its
/// shadow shifts with the pointer.
/// </summary>
public sealed class NeonLabel : Grid
{
    readonly TextBlock shadow, wide, mid, core;
    internal readonly TranslateTransform ShadowShift = new(3, 5);

    public NeonLabel(string text, double size, string color)
    {
        var c = (Color)Application.Current.FindResource(color + "Color");
        var font = (FontFamily)Application.Current.FindResource("NeonFont");
        TextBlock T(Brush b) => new() { Text = text, FontFamily = font, FontSize = size, Foreground = b };

        shadow = T(new SolidColorBrush(Color.FromArgb(0xB0, 0x05, 0x02, 0x0C)));
        shadow.Effect = new BlurEffect { Radius = Math.Max(3, size * 0.07) };
        shadow.RenderTransform = ShadowShift;
        // Blur only spreads across what an element paints, so each glow layer paints a clear margin around the letters.
        TextBlock Bloomed(double radius)
        {
            var t = T(new SolidColorBrush(c));
            double pad = Math.Ceiling(radius * 1.3);
            t.Padding = new Thickness(pad);
            t.Margin = new Thickness(-pad);
            t.Background = Brushes.Transparent;
            t.Effect = new BlurEffect { Radius = radius };
            return t;
        }
        wide = Bloomed(size * 0.6);
        wide.Opacity = 0.8;
        mid = Bloomed(size * 0.16);
        core = T((Brush)Application.Current.FindResource(color + "CoreBrush"));
        core.Effect = new DropShadowEffect { Color = c, ShadowDepth = 0, BlurRadius = size * 0.1, Opacity = 1 };

        Children.Add(shadow);
        Children.Add(wide);
        Children.Add(mid);
        Children.Add(core);
        HorizontalAlignment = HorizontalAlignment.Left;
    }

    public string Text
    {
        get => core.Text;
        set { shadow.Text = wide.Text = mid.Text = core.Text = value; }
    }

    /// <summary>The far bloom: what breathes while the tube hums.</summary>
    public UIElement Bloom => wide;
}

/// <summary>
/// One window's light and depth: a soft light under the pointer, wall washes that drift against it (parallax),
/// and sign shadows that fall away from it.
/// </summary>
public sealed class Scene
{
    readonly Window window;
    readonly Ellipse light;
    readonly TranslateTransform lightAt = new();
    readonly List<(FrameworkElement El, TranslateTransform T, double Depth)> layers = [];
    readonly List<NeonLabel> signs = [];
    Point target, cur;
    bool inside;
    double lightLevel;

    public Scene(Window window, Panel root)
    {
        this.window = window;
        light = new Ellipse
        {
            Width = 760, Height = 760, IsHitTestVisible = false, Opacity = 0,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            RenderTransform = lightAt,
            Fill = new RadialGradientBrush(new GradientStopCollection
            {
                new(Color.FromArgb(0x30, 0xC8, 0xA8, 0xFF), 0), new(Color.FromArgb(0x12, 0xA0, 0x80, 0xFF), 0.45), new(Color.FromArgb(0, 0x80, 0x60, 0xFF), 1),
            }),
        };
        Grid.SetColumnSpan(light, 10);
        Grid.SetRowSpan(light, 10);
        root.Children.Insert(0, light);

        if (MainWindow.ReducedMotionPublic) return;
        window.MouseMove += (_, e) => { target = e.GetPosition(window); inside = true; };
        window.MouseLeave += (_, _) => inside = false;
        CompositionTarget.Rendering += Tick;
        window.Closed += (_, _) => CompositionTarget.Rendering -= Tick;
        cur = target = new Point(window.Width / 2, window.Height / 3);
    }

    /// <summary>A wash or glow that drifts against the pointer; deeper layers move further.</summary>
    public void Parallax(FrameworkElement el, double depth)
    {
        var t = new TranslateTransform();
        el.RenderTransform = t;
        layers.Add((el, t, depth));
    }

    public void Sign(NeonLabel label)
    {
        if (window.IsLoaded) signs.RemoveAll(s => PresentationSource.FromVisual(s) == null);
        signs.Add(label);
    }

    void Tick(object? sender, EventArgs e)
    {
        cur = new Point(cur.X + (target.X - cur.X) * 0.14, cur.Y + (target.Y - cur.Y) * 0.14);
        lightLevel += ((inside ? 1 : 0) - lightLevel) * 0.08;
        light.Opacity = lightLevel;
        lightAt.X = cur.X - light.Width / 2;
        lightAt.Y = cur.Y - light.Height / 2;

        double w = Math.Max(1, window.ActualWidth), h = Math.Max(1, window.ActualHeight);
        double nx = cur.X / w - 0.5, ny = cur.Y / h - 0.5;
        foreach (var (_, t, depth) in layers)
        {
            t.X = -nx * depth;
            t.Y = -ny * depth;
        }
        foreach (var s in signs)
        {
            if (!s.IsVisible) continue;
            Point c;
            try { c = s.TranslatePoint(new Point(s.ActualWidth / 2, s.ActualHeight / 2), window); }
            catch { continue; }
            double dx = c.X - cur.X, dy = c.Y - cur.Y;
            double len = Math.Max(1, Math.Sqrt(dx * dx + dy * dy));
            double reach = Math.Min(11, 4 + len * 0.012);
            s.ShadowShift.X = dx / len * reach;
            s.ShadowShift.Y = dy / len * reach + 2;
        }
    }
}

public static class Fx
{
    static readonly IEasingFunction Out = new ExponentialEase { EasingMode = EasingMode.EaseOut, Exponent = 5 };

    /// <summary>A sign that leans toward the pointer and settles back when it leaves.</summary>
    public static void Tilt(FrameworkElement el, double degrees = 5, double grow = 1.035)
    {
        if (MainWindow.ReducedMotionPublic) return;
        var scale = new ScaleTransform(1, 1);
        var skew = new SkewTransform();
        var group = new TransformGroup();
        group.Children.Add(scale);
        group.Children.Add(skew);
        el.RenderTransformOrigin = new Point(0.5, 0.5);
        el.RenderTransform = group;

        el.MouseMove += (_, e) =>
        {
            if (!el.IsEnabled) return;
            var p = e.GetPosition(el);
            double nx = Math.Clamp(p.X / Math.Max(1, el.ActualWidth) - 0.5, -0.5, 0.5) * 2;
            double ny = Math.Clamp(p.Y / Math.Max(1, el.ActualHeight) - 0.5, -0.5, 0.5) * 2;
            To(skew, SkewTransform.AngleYProperty, nx * degrees * 0.5, 90);
            To(skew, SkewTransform.AngleXProperty, -ny * degrees * 0.6, 90);
            To(scale, ScaleTransform.ScaleXProperty, grow - Math.Abs(nx) * 0.012, 90);
            To(scale, ScaleTransform.ScaleYProperty, grow, 90);
        };
        el.MouseLeave += (_, _) =>
        {
            To(skew, SkewTransform.AngleYProperty, 0, 420);
            To(skew, SkewTransform.AngleXProperty, 0, 420);
            To(scale, ScaleTransform.ScaleXProperty, 1, 420);
            To(scale, ScaleTransform.ScaleYProperty, 1, 420);
        };
    }

    static void To(Animatable target, DependencyProperty prop, double value, int ms) =>
        target.BeginAnimation(prop, new DoubleAnimation(value, TimeSpan.FromMilliseconds(ms)) { EasingFunction = Out });

    /// <summary>A sign's wall glow strengthens while the pointer is on it.</summary>
    public static void Glow(FrameworkElement sign, UIElement bloom, double rest, double lit)
    {
        sign.MouseEnter += (_, _) => bloom.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(lit, TimeSpan.FromMilliseconds(140)));
        sign.MouseLeave += (_, _) => bloom.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(rest, TimeSpan.FromMilliseconds(420)));
    }

    /// <summary>A row that rises a little under the pointer.</summary>
    public static void Lift(FrameworkElement row)
    {
        var t = new TranslateTransform();
        row.RenderTransform = t;
        row.MouseEnter += (_, _) =>
        {
            if (!MainWindow.ReducedMotionPublic) t.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-2, TimeSpan.FromMilliseconds(160)) { EasingFunction = Out });
        };
        row.MouseLeave += (_, _) =>
        {
            t.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(320)) { EasingFunction = Out });
        };
    }

    /// <summary>A page arriving: its blocks rise into place one after another.</summary>
    public static void Arrive(Panel page)
    {
        if (MainWindow.ReducedMotionPublic) return;
        int i = 0;
        foreach (var child in page.Children.OfType<FrameworkElement>())
        {
            var delay = TimeSpan.FromMilliseconds(Math.Min(i, 7) * 45);
            var t = new TranslateTransform(0, 18);
            child.RenderTransform = t;
            var rise = new DoubleAnimation(18, 0, TimeSpan.FromMilliseconds(380)) { BeginTime = delay, EasingFunction = Out };
            var fade = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
            fade.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            fade.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(delay)));
            fade.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromTimeSpan(delay + TimeSpan.FromMilliseconds(300)), Out));
            t.BeginAnimation(TranslateTransform.YProperty, rise);
            child.BeginAnimation(UIElement.OpacityProperty, fade);
            i++;
        }
    }

    /// <summary>The slow hum of a lit tube.</summary>
    public static void Breathe(UIElement el, double low, double high, double seconds)
    {
        if (MainWindow.ReducedMotionPublic) return;
        el.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(low, high, TimeSpan.FromSeconds(seconds))
        {
            AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
        });
    }

    /// <summary>Wheel scrolling that glides to its target instead of jumping.</summary>
    public static void Glide(ScrollViewer sv)
    {
        if (MainWindow.ReducedMotionPublic) return;
        double target = 0;
        bool running = false;
        void Step(object? s, EventArgs e)
        {
            double cur = sv.VerticalOffset, next = cur + (target - cur) * 0.22;
            if (Math.Abs(target - cur) < 0.6) { sv.ScrollToVerticalOffset(target); CompositionTarget.Rendering -= Step; running = false; return; }
            sv.ScrollToVerticalOffset(next);
        }
        sv.PreviewMouseWheel += (_, e) =>
        {
            if (e.Handled || sv.ScrollableHeight <= 0) return;
            // An open drop-down scrolls itself.
            if (e.OriginalSource is DependencyObject d && FindParent<ComboBoxItem>(d) != null) return;
            if (!running) target = sv.VerticalOffset;
            target = Math.Clamp(target - e.Delta * 0.9, 0, sv.ScrollableHeight);
            e.Handled = true;
            if (!running) { running = true; CompositionTarget.Rendering += Step; }
        };
        sv.Unloaded += (_, _) => { if (running) { CompositionTarget.Rendering -= Step; running = false; } };
    }

    static T? FindParent<T>(DependencyObject d) where T : DependencyObject
    {
        while (d != null)
        {
            if (d is T t) return t;
            d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        }
        return null;
    }
}
