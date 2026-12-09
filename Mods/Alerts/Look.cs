using Godot;

namespace Alerts;

/// <summary>
/// Colours, boxes and the theme of the Alerts window and banner: the same look as the other Melvor Mod Loader mods
/// (Cheat Menu, Save Backup...), so the windows sit together.
/// </summary>
internal static class Look
{
    public static readonly Color Window = new(0.075f, 0.082f, 0.102f);
    public static readonly Color Header = new(0.055f, 0.060f, 0.075f);
    public static readonly Color Card = new(0.118f, 0.129f, 0.157f);
    public static readonly Color Input = new(0.060f, 0.066f, 0.082f);
    public static readonly Color Button = new(0.176f, 0.192f, 0.235f);
    public static readonly Color ButtonHover = new(0.235f, 0.255f, 0.310f);
    public static readonly Color Line = new(0.255f, 0.275f, 0.330f);
    public static readonly Color Text = new(0.905f, 0.915f, 0.935f);
    public static readonly Color Muted = new(0.560f, 0.590f, 0.650f);
    public static readonly Color Accent = new(0.925f, 0.745f, 0.345f);
    public static readonly Color AccentDark = new(0.360f, 0.290f, 0.135f);
    public static readonly Color Good = new(0.380f, 0.800f, 0.490f);

    /// <summary>A flat box: background, rounded corners, an optional border and inner padding.</summary>
    public static StyleBoxFlat Box(Color background, int corner = 4, Color? border = null, int borderWidth = 0, int padX = 0, int padY = 0)
    {
        var box = new StyleBoxFlat { BgColor = background, BorderColor = border ?? Line };
        box.SetCornerRadiusAll(corner);
        box.SetBorderWidthAll(borderWidth);
        box.ContentMarginLeft = box.ContentMarginRight = padX;
        box.ContentMarginTop = box.ContentMarginBottom = padY;
        return box;
    }

    /// <summary>A row of the list; a live alert has a stripe of the accent colour on its left.</summary>
    public static StyleBoxFlat Row(bool live)
    {
        StyleBoxFlat box = Box(Card, 5, live ? Accent : Card, 0, 12, 5);
        box.BorderWidthLeft = 3;
        return box;
    }

    public static Label Label(string text, Color? color = null, int fontSize = 0)
    {
        var label = new Label { Text = text };
        if (color is Color c) label.AddThemeColorOverride("font_color", c);
        if (fontSize > 0) label.AddThemeFontSizeOverride("font_size", fontSize);
        return label;
    }

    /// <summary>
    /// The theme for everything inside the window. The game's own theme does not reach a CanvasLayer of a mod, and
    /// Godot's default one has see-through pop-ups.
    /// </summary>
    public static Theme Theme()
    {
        var theme = new Theme();
        foreach (string type in new[] { "Button", "OptionButton" })
        {
            theme.SetStylebox("normal", type, Box(Button, 5, Line, 1, 12, 5));
            theme.SetStylebox("hover", type, Box(ButtonHover, 5, Accent, 1, 12, 5));
            theme.SetStylebox("pressed", type, Box(AccentDark, 5, Accent, 1, 12, 5));
            theme.SetStylebox("hover_pressed", type, Box(AccentDark, 5, Accent, 1, 12, 5));
            theme.SetStylebox("disabled", type, Box(Card, 5, Card, 1, 12, 5));
            theme.SetStylebox("focus", type, new StyleBoxEmpty());
            foreach (string font in new[] { "font_color", "font_focus_color" }) theme.SetColor(font, type, Text);
            foreach (string font in new[] { "font_hover_color", "font_pressed_color", "font_hover_pressed_color" }) theme.SetColor(font, type, Colors.White);
            theme.SetColor("font_disabled_color", type, new Color(Muted, 0.5f));
        }
        theme.SetColor("font_color", "Label", Text);

        theme.SetStylebox("normal", "LineEdit", Box(Input, 4, Line, 1, 8, 5));
        theme.SetStylebox("focus", "LineEdit", Box(Input, 4, Accent, 1, 8, 5));
        theme.SetColor("font_color", "LineEdit", Text);
        theme.SetColor("font_placeholder_color", "LineEdit", Muted);
        theme.SetColor("caret_color", "LineEdit", Accent);
        theme.SetColor("selection_color", "LineEdit", AccentDark);

        theme.SetStylebox("panel", "PopupMenu", Box(Card, 4, Line, 1, 4, 4));
        theme.SetStylebox("hover", "PopupMenu", Box(AccentDark, 3));
        theme.SetColor("font_color", "PopupMenu", Text);
        theme.SetColor("font_hover_color", "PopupMenu", Colors.White);

        theme.SetStylebox("panel", "ItemList", Box(Input, 4, Line, 1, 4, 4));
        theme.SetStylebox("focus", "ItemList", new StyleBoxEmpty());
        theme.SetStylebox("hovered", "ItemList", Box(Button, 3));
        theme.SetStylebox("selected", "ItemList", Box(AccentDark, 3));
        theme.SetStylebox("selected_focus", "ItemList", Box(AccentDark, 3));
        theme.SetStylebox("cursor", "ItemList", new StyleBoxEmpty());
        theme.SetStylebox("cursor_unfocused", "ItemList", new StyleBoxEmpty());
        theme.SetColor("font_color", "ItemList", Text);
        theme.SetColor("font_selected_color", "ItemList", Colors.White);

        foreach (string type in new[] { "VScrollBar", "HScrollBar" })
        {
            StyleBoxFlat track = Box(Input, 3, null, 0, 3, 3);
            theme.SetStylebox("scroll", type, track);
            theme.SetStylebox("scroll_focus", type, track);
            theme.SetStylebox("grabber", type, Box(Line, 3));
            theme.SetStylebox("grabber_highlight", type, Box(Muted, 3));
            theme.SetStylebox("grabber_pressed", type, Box(Accent, 3));
        }
        return theme;
    }
}
