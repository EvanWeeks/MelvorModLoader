using System.Collections.Generic;
using Godot;

namespace Alerts;

/// <summary>Alerts inside the game: a card under the top bar for each one, gone after a while or on a click.</summary>
public sealed class Banner
{
    const ulong ShownMs = 10_000;

    readonly CanvasLayer _layer = new() { Layer = 112, Name = "AlertsBanner" };
    readonly VBoxContainer _cards = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    readonly List<(Control Card, ulong Until)> _shown = new();

    public Banner(SceneTree tree)
    {
        var top = new MarginContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        top.SetAnchorsPreset(Control.LayoutPreset.CenterTop);
        top.GrowHorizontal = Control.GrowDirection.Both;
        top.AddThemeConstantOverride("margin_top", 64);
        _cards.AddThemeConstantOverride("separation", 6);
        top.AddChild(_cards);
        _layer.AddChild(top);
        tree.Root.CallDeferred(Node.MethodName.AddChild, _layer);
    }

    public void Show(string title, string body)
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
        _shown.Add((card, Time.GetTicksMsec() + ShownMs));
    }

    /// <summary>Every frame: cards whose time is up go.</summary>
    public void Poll()
    {
        if (_shown.Count == 0) return;
        ulong now = Time.GetTicksMsec();
        foreach (var (card, until) in _shown.ToArray())
            if (now >= until) Close(card);
    }

    void Close(Control card)
    {
        _shown.RemoveAll(s => s.Card == card);
        if (GodotObject.IsInstanceValid(card)) card.QueueFree();
    }
}
