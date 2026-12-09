using System;
using System.Collections.Generic;
using GamesByMalcs.Melvor2.GameMenus.Footer;
using GamesByMalcs.Melvor2.GameMenus.Header;
using GamesByMalcs.Melvor2.GameMenus.Sidebar;
using GamesByMalcs.Melvor2.GameMenus.SidebarLegacy;
using Godot;
using MelvorModLoader;

namespace Alerts;

/// <summary>Where the in-game banner shows. Bottom right is left out: the game's loot notifications appear there.</summary>
public enum BannerPlace
{
    TopRight,
    TopCenter,
    /// <summary>At the top, just right of the game's side menu.</summary>
    TopLeft,
    /// <summary>At the bottom, right of the side menu, above the status bar.</summary>
    BottomLeft,
    /// <summary>At the bottom, above the status bar.</summary>
    BottomCenter,
}

/// <summary>
/// Alerts inside the game: a card for each one, gone after a while (fading out over its last second) or on a click. The
/// cards are placed against the game's own side menu and status bar, measured while they show, so a resized or hidden
/// menu moves them along.
/// </summary>
public sealed class Banner
{
    /// <summary>A card fades out over its last second.</summary>
    const ulong FadeMs = 1000;
    /// <summary>The top places' height when the game's top bar is not found.</summary>
    const float DefaultTop = 64;
    const float Gap = 16;

    readonly CanvasLayer _layer = new() { Layer = 112, Name = "AlertsBanner" };
    readonly VBoxContainer _cards = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    /// <summary>The cards on show and when each goes (0: when it is clicked).</summary>
    readonly List<(Control Card, ulong Until)> _shown = new();

    public BannerPlace Place { get; set; } = BannerPlace.TopRight;

    public Banner(SceneTree tree)
    {
        _cards.AddThemeConstantOverride("separation", 6);
        _layer.AddChild(_cards);
        tree.Root.CallDeferred(Node.MethodName.AddChild, _layer);
    }

    /// <param name="seconds">How long it stays; 0 = until it is clicked.</param>
    public void Show(string title, string body, int seconds)
    {
        var card = new PanelContainer { CustomMinimumSize = new Vector2(380, 0), Theme = Look.Theme(), TooltipText = "Click to close" };
        StyleBoxFlat box = Look.Box(Look.Window, 8, Look.Accent, 1, 16, 10);
        box.ShadowColor = new Color(0, 0, 0, 0.5f);
        box.ShadowSize = 10;
        card.AddThemeStyleboxOverride("panel", box);
        var column = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        column.AddChild(Look.Label("ALERT  ·  " + title, Look.Accent, 16));
        Label text = Look.Label(body, Look.Text);
        text.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        column.AddChild(text);
        card.AddChild(column);
        card.GuiInput += e => { if (e is InputEventMouseButton { Pressed: true }) Close(card); };
        _cards.AddChild(card);
        // never shorter than the fade itself
        _shown.Add((card, seconds <= 0 ? 0 : Time.GetTicksMsec() + Math.Max((ulong)seconds * 1000, FadeMs)));
        Arrange();
    }

    /// <summary>Every frame: cards fade out over their last second and go when their time is up; the rest stay in place.</summary>
    public void Poll()
    {
        if (_shown.Count == 0) return;
        ulong now = Time.GetTicksMsec();
        foreach (var (card, until) in _shown.ToArray())
        {
            if (until == 0 || !GodotObject.IsInstanceValid(card)) continue;
            if (now >= until) { Close(card); continue; }
            ulong left = until - now;
            card.Modulate = new Color(1, 1, 1, left >= FadeMs ? 1f : (float)left / FadeMs);
        }
        if (_shown.Count > 0) Arrange();
    }

    void Close(Control card)
    {
        _shown.RemoveAll(s => s.Card == card);
        if (GodotObject.IsInstanceValid(card))
        {
            _cards.RemoveChild(card);
            card.QueueFree();
        }
        _cards.ResetSize();   // shrink to the cards that are left
    }

    /// <summary>Puts the column of cards at its place, against the side menu and the status bar as they are now.</summary>
    void Arrange()
    {
        Vector2 screen = _layer.GetViewport()?.GetVisibleRect().Size ?? Vector2.Zero;
        if (screen == Vector2.Zero) return;
        Vector2 size = _cards.GetCombinedMinimumSize();
        _cards.Size = size;

        float top = TopBarBottom(screen) + Gap / 2;
        float left = MenuRight(screen) + Gap;
        float bottom = StatusBarTop(screen) - Gap;
        float centre = (left - Gap + screen.X) / 2;   // the middle of what the side menu leaves of the screen
        _cards.Position = Place switch
        {
            BannerPlace.TopCenter => new Vector2(centre - size.X / 2, top),
            BannerPlace.TopLeft => new Vector2(left, top),
            BannerPlace.BottomLeft => new Vector2(left, bottom - size.Y),
            BannerPlace.BottomCenter => new Vector2(centre - size.X / 2, bottom - size.Y),
            _ => new Vector2(screen.X - Gap - size.X, top),
        };
    }

    /// <summary>The bottom of the game's top bar (with the skill and XP), or a fixed height when it is not found.</summary>
    static float TopBarBottom(Vector2 screen)
    {
        GameHeader? header = GameAccess.FindNode<GameHeader>();
        if (header == null || !header.IsVisibleInTree()) return DefaultTop - Gap / 2;
        float bottom = header.GetGlobalRect().End.Y;
        return bottom > 0 && bottom < screen.Y / 4 ? bottom : DefaultTop - Gap / 2;   // (a header that fills the screen: not the bar)
    }

    /// <summary>The right edge of the game's side menu (either kind), or 0 when it is hidden or not found.</summary>
    static float MenuRight(Vector2 screen)
    {
        float right = 0;
        foreach (Control? menu in new Control?[] { GameAccess.FindNode<GameSidebar>(), GameAccess.FindNode<GameSidebarLegacy>() })
        {
            if (menu == null || !menu.IsVisibleInTree()) continue;
            Rect2 r = menu.GetGlobalRect();
            if (r.Position.X < screen.X / 2) right = Math.Max(right, r.End.X);   // (a menu on the left only)
        }
        return right;
    }

    /// <summary>The top of the game's status bar, or the bottom of the screen when it is hidden or not found.</summary>
    static float StatusBarTop(Vector2 screen)
    {
        GameFooter? footer = GameAccess.FindNode<GameFooter>();
        if (footer == null || !footer.IsVisibleInTree()) return screen.Y;
        float top = footer.GetGlobalRect().Position.Y;
        return top > screen.Y / 2 ? top : screen.Y;
    }
}
