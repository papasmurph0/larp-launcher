// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;

namespace LarpLauncher;

public enum Tube { Dark, Lit, Next, Fail }

/// <summary>Builders for the pieces every page is made of: neon titles, ruled sections, rows, tubes.</summary>
public partial class MainWindow
{
    static Brush Res(string key) => (Brush)Application.Current.FindResource(key);
    static FontFamily Font(string key) => (FontFamily)Application.Current.FindResource(key);
    static Effect Glow(string color) => (Effect)Application.Current.FindResource(color + "Glow");

    static TextBlock Dim(string text, double size = 13, double top = 0) => new()
    {
        Text = text, FontSize = size, Foreground = Res("TextDimBrush"), TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, top, 0, 0), LineHeight = size * 1.45,
    };

    static TextBlock Mono(string text, string brush = "TextDimBrush") => new()
    {
        Text = text, FontFamily = Font("MonoFont"), FontSize = 12.5, Foreground = Res(brush),
        TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
    };

    /// <summary>The row under the fascia: a note or the page's buttons, right-aligned. The title itself is the fascia sign.</summary>
    static void PageHeader(Panel page, string title, string? note = null, UIElement? right = null)
    {
        UIElement? side = right;
        if (side == null && note != null)
            side = new TextBlock { Text = note, FontSize = 14, Foreground = Res("TextDimBrush") };
        if (side == null) return;
        var g = new Grid { Margin = new Thickness(0, 0, 0, 18), HorizontalAlignment = HorizontalAlignment.Right };
        g.Children.Add(side);
        page.Children.Add(g);
    }

    /// <summary>A titled group of ruled rows. Rows go into the returned panel.</summary>
    static StackPanel Section(Panel page, string title, string? note = null, UIElement? right = null)
    {
        var outer = new StackPanel { Margin = new Thickness(0, 0, 0, 34) };
        var head = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        head.ColumnDefinitions.Add(new ColumnDefinition());
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom };
        titles.Children.Add(new TextBlock { Text = title, FontSize = 18, FontWeight = FontWeights.SemiBold });
        if (!string.IsNullOrEmpty(note)) titles.Children.Add(Dim(note, 13, 3));
        head.Children.Add(titles);
        if (right != null)
        {
            if (right is FrameworkElement fe) fe.VerticalAlignment = VerticalAlignment.Bottom;
            Grid.SetColumn(right, 1);
            head.Children.Add(right);
        }
        outer.Children.Add(head);
        var body = new StackPanel();
        outer.Children.Add(body);
        page.Children.Add(outer);
        return body;
    }

    static StackPanel Buttons(params Button[] buttons)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var b in buttons)
        {
            if (sp.Children.Count > 0) b.Margin = new Thickness(8, 0, 0, 0);
            sp.Children.Add(b);
        }
        return sp;
    }

    static Button Btn(string text, Action onClick, string? tip = null)
    {
        var b = new Button { Content = text };
        if (tip != null) b.ToolTip = tip;
        b.Click += (_, _) => onClick();
        return b;
    }

    static Button DangerBtn(string text, Action onClick)
    {
        var b = new Button { Content = text, Style = (Style)Application.Current.FindResource("DangerButton") };
        b.Click += (_, _) => onClick();
        return b;
    }

    /// <summary>Label and help on the left, the control on the right; a hairline rule above.</summary>
    static Grid Row(Panel section, string label, string? help, FrameworkElement control, double width = 300)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var left = new StackPanel { Margin = new Thickness(0, 0, 28, 0), VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(new TextBlock { Text = label, FontSize = 14.5, TextWrapping = TextWrapping.Wrap });
        if (!string.IsNullOrEmpty(help)) left.Children.Add(Dim(help, 12.5, 2));
        g.Children.Add(left);
        if (control is not CheckBox && double.IsNaN(control.Width)) control.Width = width;
        control.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(control, 1);
        g.Children.Add(control);
        section.Children.Add(new Border
        {
            BorderBrush = Res("LineBrush"), BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(0, 12, 0, 12), Child = g,
        });
        return g;
    }

    static ComboBox Combo(IEnumerable<Choice> choices, string current, Action<string> set)
    {
        var cb = new ComboBox();
        ComboBoxItem? selected = null;
        foreach (var c in choices)
        {
            var item = new ComboBoxItem { Content = c.Label, Tag = c.Value };
            cb.Items.Add(item);
            if (string.Equals(c.Value, current, StringComparison.OrdinalIgnoreCase)) selected = item;
        }
        if (selected == null && !string.IsNullOrEmpty(current))
        {
            selected = new ComboBoxItem { Content = current + " (custom)", Tag = current };
            cb.Items.Add(selected);
        }
        cb.SelectedItem = selected ?? cb.Items[0];
        cb.SelectionChanged += (_, _) =>
        {
            if (cb.SelectedItem is ComboBoxItem i) set((string)i.Tag);
        };
        return cb;
    }

    static CheckBox Toggle(bool value, Action<bool> set)
    {
        var c = new CheckBox { IsChecked = value, HorizontalAlignment = HorizontalAlignment.Right };
        c.Click += (_, _) => set(c.IsChecked == true);
        return c;
    }

    /// <summary>A text box with a hint when empty and a red outline when the value is invalid.</summary>
    static Grid TextField(string value, string hint, Func<string, bool>? valid, Action<string> set, bool mono = false)
    {
        var tb = new TextBox { Text = value };
        if (mono) tb.FontFamily = Font("MonoFont");
        var hintText = new TextBlock
        {
            Text = hint, Foreground = Res("TextMuteBrush"), IsHitTestVisible = false,
            Margin = new Thickness(11, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
            Visibility = value.Length == 0 && hint.Length > 0 ? Visibility.Visible : Visibility.Collapsed,
        };
        void Check()
        {
            var t = tb.Text.Trim();
            bool ok = t.Length == 0 || valid == null || valid(t);
            if (ok) tb.ClearValue(Control.BorderBrushProperty); else tb.BorderBrush = Res("RedBrush");
        }
        Check();
        tb.TextChanged += (_, _) =>
        {
            hintText.Visibility = tb.Text.Length == 0 && hint.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            Check();
            set(tb.Text.Trim());
        };
        var g = new Grid();
        g.Children.Add(tb);
        g.Children.Add(hintText);
        return g;
    }

    /// <summary>The control for a LARP_* switch, reading and writing the current profile.</summary>
    FrameworkElement EnvControl(EnvOpt o)
    {
        var v = profile.GetEnv(o.Key);
        switch (o.Kind)
        {
            case OptKind.Choice:
                return Combo(o.Choices, v, nv => { profile.SetEnv(o.Key, nv); Changed(); });
            case OptKind.Toggle:
                bool on = o.On.Length > 0 ? v.Equals(o.On, StringComparison.OrdinalIgnoreCase) : !v.Equals(o.Off, StringComparison.OrdinalIgnoreCase);
                return Toggle(on, c => { profile.SetEnv(o.Key, c ? o.On : o.Off); Changed(); });
            default:
                return TextField(v, o.Hint, o.Valid, nv => { profile.SetEnv(o.Key, nv); Changed(); });
        }
    }

    void EnvRow(Panel section, EnvOpt o, string? extraHelp = null) =>
        Row(section, o.Label, string.Join(" ", new[] { o.Help, extraHelp }.Where(s => !string.IsNullOrEmpty(s))), EnvControl(o));

    /// <summary>A notice: an amber tube beside one line of text.</summary>
    static Grid Notice(string text, Tube kind = Tube.Next)
    {
        var g = new Grid { Margin = new Thickness(0, 0, 0, 22) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        var t = TubeBar(kind, 22);
        g.Children.Add(t);
        var tb = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(tb, 1);
        g.Children.Add(tb);
        return g;
    }

    static Border KeyChip(string key) => new()
    {
        Background = Res("PanelBrush"), BorderBrush = Res("Line2Brush"), BorderThickness = new Thickness(1),
        Padding = new Thickness(9, 3, 9, 3), Margin = new Thickness(0, 0, 12, 0), MinWidth = 38,
        Child = new TextBlock
        {
            Text = key, FontFamily = Font("MonoFont"), FontSize = 12.5, HorizontalAlignment = HorizontalAlignment.Center,
        },
    };

    // ---------------------------------------------------------------- tubes

    static string TubeColor(Tube t) => t switch { Tube.Lit => "Teal", Tube.Next => "Amber", Tube.Fail => "Red", _ => "" };

    /// <summary>A vertical status tube: lit with a white-hot core and bloom, or dark.</summary>
    static Border TubeBar(Tube state, double height = 30)
    {
        var b = new Border { Width = 6, Height = height, CornerRadius = new CornerRadius(3), VerticalAlignment = VerticalAlignment.Center };
        SetTube(b, state);
        return b;
    }

    static void SetTube(Border tube, Tube state)
    {
        var c = TubeColor(state);
        tube.Background = c.Length == 0 ? Res("DarkTubeBrush") : Res(c + "CoreBrush");
        tube.Effect = c.Length == 0 ? null : Glow(c);
    }

    /// <summary>The light a lit tube throws across its row.</summary>
    static Brush RowWash(Tube state)
    {
        var c = TubeColor(state);
        if (c.Length == 0) return Res("PanelBrush");
        var col = (Color)Application.Current.FindResource(c + "Color");
        var panel = Color.FromRgb(0x1A, 0x0F, 0x2E);
        // Light falling off along the row, pre-mixed over the panel so it ends without a seam.
        Color Mix(double a) => Color.FromRgb((byte)(col.R * a + panel.R * (1 - a)), (byte)(col.G * a + panel.G * (1 - a)), (byte)(col.B * a + panel.B * (1 - a)));
        return new LinearGradientBrush(new GradientStopCollection
        {
            new(Mix(0.24), 0), new(Mix(0.15), 0.2), new(Mix(0.07), 0.45), new(Mix(0.025), 0.7), new(panel, 1),
        }, new Point(0, 0), new Point(1, 0));
    }

    static bool ReducedMotion => !SystemParameters.ClientAreaAnimation;
    internal static bool ReducedMotionPublic => ReducedMotion;
    static Scene? scene;

    /// <summary>The signature move: a tube strikes, flickers twice, then holds.</summary>
    static void Ignite(UIElement tube, UIElement? wash, TimeSpan delay)
    {
        if (ReducedMotion) return;
        // Dark from the first frame, held dark until its turn, then the strike.
        var d = delay.TotalMilliseconds;
        var flicker = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
        void K(double v, double ms) => flicker.KeyFrames.Add(new DiscreteDoubleKeyFrame(v, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(ms))));
        K(0, 0); K(0, d); K(0.9, d + 40); K(0.15, d + 90); K(1, d + 150); K(0.35, d + 210); K(1, d + 290);
        tube.Opacity = 1;
        tube.BeginAnimation(UIElement.OpacityProperty, flicker);
        if (wash != null)
        {
            var fade = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
            fade.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            fade.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(d + 120))));
            fade.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(d + 540)),
                new ExponentialEase { EasingMode = EasingMode.EaseOut, Exponent = 4 }));
            wash.BeginAnimation(UIElement.OpacityProperty, fade);
        }
    }

    static void SetCursorWait(bool on) => Mouse.OverrideCursor = on ? Cursors.Wait : null;
}

/// <summary>A small modal text prompt.</summary>
public static class Prompt
{
    public static string? Ask(Window owner, string title, string message, string initial, Func<string, string?> validate)
    {
        var w = new Window
        {
            Title = title, Owner = owner, Width = 440, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
            Background = (Brush)Application.Current.FindResource("GroundBrush"),
            Foreground = (Brush)Application.Current.FindResource("TextBrush"),
            FontFamily = owner.FontFamily, FontSize = 14,
        };
        var sp = new StackPanel { Margin = new Thickness(24) };
        sp.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) });
        var tb = new TextBox { Text = initial };
        sp.Children.Add(tb);
        var err = new TextBlock
        {
            Foreground = (Brush)Application.Current.FindResource("RedTextBrush"), Margin = new Thickness(0, 8, 0, 0),
            Visibility = Visibility.Collapsed, TextWrapping = TextWrapping.Wrap,
        };
        sp.Children.Add(err);
        var ok = new Button { Content = "OK", IsDefault = true, MinWidth = 90 };
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 90, Margin = new Thickness(8, 0, 0, 0) };
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0),
        };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        sp.Children.Add(buttons);
        w.Content = sp;
        w.SourceInitialized += (_, _) => MainWindow.DarkChrome(w);

        string? result = null;
        ok.Click += (_, _) =>
        {
            var problem = validate(tb.Text);
            if (problem != null)
            {
                err.Text = problem;
                err.Visibility = Visibility.Visible;
                return;
            }
            result = tb.Text.Trim();
            w.DialogResult = true;
        };
        w.Loaded += (_, _) => { tb.Focus(); tb.SelectAll(); };
        return w.ShowDialog() == true ? result : null;
    }
}
