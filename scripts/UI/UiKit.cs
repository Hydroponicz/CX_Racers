using System;
using Godot;

namespace CXRacers.UI;

/// <summary>Small helpers so all code-built UI shares one look. Swap in your own Theme resource later.</summary>
public static class UiKit
{
    public static readonly Color Accent = new("ffd43b");
    public static readonly Color PanelBg = new(0.07f, 0.08f, 0.12f, 0.82f);

    private static Theme _theme;

    public static Theme Theme => _theme ??= CreateTheme();

    private static Theme CreateTheme()
    {
        var theme = new Theme { DefaultFontSize = 24 };
        theme.SetStylebox("panel", "PanelContainer", PanelStyle());
        theme.SetStylebox("panel", "Panel", PanelStyle());

        var normal = ButtonStyle(new Color("2b2f45"));
        theme.SetStylebox("normal", "Button", normal);
        theme.SetStylebox("hover", "Button", ButtonStyle(new Color("3d4363")));
        theme.SetStylebox("pressed", "Button", ButtonStyle(new Color("ffd43b").Darkened(0.3f)));
        theme.SetStylebox("focus", "Button", ButtonStyle(new Color("3d4363"), Accent));
        theme.SetFontSize("font_size", "Button", 26);
        return theme;
    }

    public static StyleBoxFlat PanelStyle(Color? bg = null)
    {
        var s = new StyleBoxFlat { BgColor = bg ?? PanelBg };
        s.SetCornerRadiusAll(14);
        s.SetContentMarginAll(18);
        return s;
    }

    private static StyleBoxFlat ButtonStyle(Color bg, Color? border = null)
    {
        var s = new StyleBoxFlat { BgColor = bg };
        s.SetCornerRadiusAll(10);
        s.SetContentMarginAll(12);
        if (border is { } b)
        {
            s.BorderColor = b;
            s.SetBorderWidthAll(3);
        }
        return s;
    }

    public static Label Label(string text, int size = 24, Color? color = null, HorizontalAlignment align = HorizontalAlignment.Left)
    {
        var label = new Label { Text = text, HorizontalAlignment = align };
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", color ?? Colors.White);
        label.AddThemeConstantOverride("outline_size", Math.Max(4, size / 6));
        label.AddThemeColorOverride("font_outline_color", new Color(0, 0, 0, 0.85f));
        return label;
    }

    public static Button Button(string text, Action onPressed, int minWidth = 320)
    {
        var button = new Button { Text = text, CustomMinimumSize = new Vector2(minWidth, 0) };
        button.Pressed += onPressed;
        return button;
    }

    public static T FullRect<T>(T control) where T : Control
    {
        // SetAnchorsPreset alone keeps the current (zero) size; the offsets must be reset too.
        control.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        return control;
    }

    /// <summary>
    /// Anchors a control to a preset point and places it by offsets from that anchor
    /// (Control.Position would be relative to the parent's top-left instead).
    /// </summary>
    public static T Place<T>(T control, Control.LayoutPreset preset, Vector2 offset, Vector2 minSize) where T : Control
    {
        control.SetAnchorsPreset(preset);
        control.OffsetLeft = offset.X;
        control.OffsetTop = offset.Y;
        control.OffsetRight = offset.X + minSize.X;
        control.OffsetBottom = offset.Y + minSize.Y;
        control.CustomMinimumSize = minSize;
        return control;
    }

    /// <summary>Escapes text for a BBCode RichTextLabel (chat messages are untrusted).</summary>
    public static string EscapeBbcode(string text) => (text ?? "").Replace("[", "[lb]");

    public static string Ordinal(int n) => n + ((n % 100) is 11 or 12 or 13 ? "th" : (n % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" });

    public static string FormatTime(double seconds)
    {
        int m = (int)(seconds / 60);
        return $"{m}:{seconds - m * 60:00.00}";
    }
}
