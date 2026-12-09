using System;
using System.Collections.Generic;
using System.Linq;
using GamesByMalcs.Melvor2.Data.Items;
using Godot;

namespace Alerts;

/// <summary>The window: a form for a new alert, the character's alerts with where each stands, and how alerts show.</summary>
public sealed class AlertsWindow
{
    static readonly (Kind Kind, string Text)[] Kinds =
    {
        (Kind.Level, "A skill reaches a level"),
        (Kind.AtLeast, "The bank has at least ... of an item"),
        (Kind.AtMost, "The bank is down to ... of an item"),
        (Kind.Gained, "Gain ... of an item (counted from now)"),
        (Kind.Spent, "Use up ... of an item (counted from now)"),
        (Kind.Idle, "Nothing is running any more"),
    };
    const int MaxMatches = 40;

    readonly AlertsMod _mod;
    readonly CanvasLayer _layer = new() { Layer = 117, Name = "Alerts", Visible = false };
    readonly OptionButton _kind = new(), _skill = new();
    readonly LineEdit _search = new() { PlaceholderText = "Search an item..." };
    readonly ItemList _matches = new() { CustomMinimumSize = new Vector2(0, 150), FixedIconSize = new Vector2I(24, 24), SameColumnWidth = true };
    readonly Label _picked = Look.Label("", Look.Muted), _amountLabel = Look.Label("Level", Look.Text), _note = Look.Label("", Look.Muted);
    readonly SpinBox _amount = new() { MinValue = 1, MaxValue = 99, Value = 50, Step = 1, CustomMinimumSize = new Vector2(140, 0) };
    readonly Button _repeat = new() { Text = "Once", ToggleMode = true, TooltipText = "Once: the alert goes off one time. Every time: it goes off again each time the condition is met." };
    readonly VBoxContainer _list = new();
    readonly Label _how = Look.Label("", Look.Muted);
    readonly OptionButton _bannerFor = new(), _bannerAt = new();
    // no bottom right: the game's loot notifications show there
    static readonly (BannerPlace Place, string Text)[] Places =
    {
        (BannerPlace.TopRight, "top right"), (BannerPlace.TopCenter, "top centre"), (BannerPlace.TopLeft, "top left (next to the menu)"),
        (BannerPlace.BottomLeft, "bottom left (next to the menu)"), (BannerPlace.BottomCenter, "bottom centre (above the status bar)"),
    };
    static readonly (int Seconds, string Text)[] Lifetimes =
    {
        (5, "5 seconds"), (10, "10 seconds"), (20, "20 seconds"), (30, "30 seconds"), (60, "1 minute"), (0, "until I click it"),
    };
    readonly List<(Rule Rule, Label Status, bool Done)> _rows = new();
    readonly List<string> _skillIds = new();
    readonly List<Item> _matchItems = new();
    Item? _item;
    Button _close = null!;
    bool _escapeDown;

    public bool Visible => _layer.Visible;

    public AlertsWindow(AlertsMod mod, SceneTree tree, string closeText)
    {
        _mod = mod;
        var shade = new ColorRect { Color = new Color(0, 0, 0, 0.35f), MouseFilter = Control.MouseFilterEnum.Stop };
        shade.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        shade.GuiInput += e => { if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left }) Hide(); };
        _layer.AddChild(shade);
        var center = new CenterContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        center.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _layer.AddChild(center);

        var panel = new PanelContainer { CustomMinimumSize = new Vector2(760, 0), Theme = Look.Theme() };
        StyleBoxFlat frame = Look.Box(Look.Window, 8, Look.AccentDark, 1);
        frame.ShadowColor = new Color(0, 0, 0, 0.55f);
        frame.ShadowSize = 14;
        panel.AddThemeStyleboxOverride("panel", frame);
        center.AddChild(panel);
        var root = new VBoxContainer();
        root.AddThemeConstantOverride("separation", 0);
        panel.AddChild(root);

        // ---- header
        StyleBoxFlat headBox = Look.Box(Look.Header, 0, null, 0, 18, 12);
        headBox.CornerRadiusTopLeft = headBox.CornerRadiusTopRight = 7;
        headBox.BorderColor = Look.Line;
        headBox.BorderWidthBottom = 1;
        var head = new PanelContainer();
        head.AddThemeStyleboxOverride("panel", headBox);
        var header = new HBoxContainer();
        header.AddThemeConstantOverride("separation", 12);
        header.AddChild(Look.Label("ALERTS", Look.Accent, 20));
        Label hint = Look.Label("A desktop notification when something happens in the game.", Look.Muted);
        hint.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        hint.VerticalAlignment = VerticalAlignment.Center;
        hint.SizeFlagsVertical = Control.SizeFlags.Fill;
        hint.ClipText = true;
        header.AddChild(hint);
        _close = new Button { Text = closeText };
        _close.Pressed += Hide;
        header.AddChild(_close);
        head.AddChild(header);
        root.AddChild(head);

        var margin = new MarginContainer();
        foreach (string m in new[] { "margin_left", "margin_right", "margin_top", "margin_bottom" })
            margin.AddThemeConstantOverride(m, 16);
        var body = new VBoxContainer();
        body.AddThemeConstantOverride("separation", 10);
        margin.AddChild(body);
        root.AddChild(margin);

        // ---- new alert
        VBoxContainer form = Card(body);
        form.AddChild(Look.Label("New alert", Look.Text, 16));
        var grid = new GridContainer { Columns = 2 };
        grid.AddThemeConstantOverride("h_separation", 12);
        grid.AddThemeConstantOverride("v_separation", 8);
        form.AddChild(grid);

        grid.AddChild(Look.Label("When", Look.Text));
        foreach (var (_, text) in Kinds) _kind.AddItem(text);
        _kind.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _kind.ItemSelected += _ => KindChanged();
        grid.AddChild(_kind);

        // skill
        Label skillLabel = Look.Label("Skill", Look.Text);
        grid.AddChild(skillLabel);
        _skill.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _skill.ItemSelected += _ => ClampAmount();
        grid.AddChild(_skill);

        // item: search, matches, the one picked
        Label itemLabel = Look.Label("Item", Look.Text);
        itemLabel.SizeFlagsVertical = Control.SizeFlags.ShrinkBegin;
        grid.AddChild(itemLabel);
        var itemBox = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        itemBox.AddThemeConstantOverride("separation", 6);
        _search.TextChanged += Search;
        itemBox.AddChild(_search);
        _matches.ItemSelected += i => Pick((int)i);
        itemBox.AddChild(_matches);
        itemBox.AddChild(_picked);
        grid.AddChild(itemBox);

        // amount
        grid.AddChild(_amountLabel);
        var amountBox = new HBoxContainer();
        amountBox.AddThemeConstantOverride("separation", 10);
        amountBox.AddChild(_amount);
        _repeat.Toggled += on => _repeat.Text = on ? "Every time" : "Once";
        amountBox.AddChild(_repeat);
        grid.AddChild(amountBox);

        var add = new Button { Text = "Add alert", SizeFlagsHorizontal = Control.SizeFlags.ShrinkEnd };
        add.Pressed += AddRule;
        var addRow = new HBoxContainer();
        _note.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _note.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        addRow.AddChild(_note);
        addRow.AddChild(add);
        form.AddChild(addRow);

        // the cells that belong together, for showing and hiding by kind
        _cells = new()
        {
            [skillLabel] = k => k == Kind.Level, [_skill] = k => k == Kind.Level,
            [itemLabel] = k => k is Kind.AtLeast or Kind.AtMost or Kind.Gained or Kind.Spent, [itemBox] = k => k is Kind.AtLeast or Kind.AtMost or Kind.Gained or Kind.Spent,
            [_amount] = k => k != Kind.Idle,   // (the label stays, so the grid keeps its two columns)
        };

        // ---- the alerts
        VBoxContainer listCard = Card(body);
        listCard.AddChild(Look.Label("This character's alerts", Look.Text, 16));
        _list.AddThemeConstantOverride("separation", 6);
        var scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, CustomMinimumSize = new Vector2(0, 200) };
        _list.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        scroll.AddChild(_list);
        listCard.AddChild(scroll);

        // ---- how alerts show
        VBoxContainer showCard = Card(body);
        var toggles = new HBoxContainer();
        toggles.AddThemeConstantOverride("separation", 8);
        toggles.AddChild(Look.Label("Show alerts as", Look.Text));
        toggles.AddChild(Toggle("Desktop notification", () => _mod.Options.System, v => _mod.Options.System = v));
        toggles.AddChild(Toggle("In-game banner", () => _mod.Options.Banner, v => _mod.Options.Banner = v));
        toggles.AddChild(Toggle("Flash the taskbar", () => _mod.Options.Flash, v => _mod.Options.Flash = v));
        var spacer = new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        toggles.AddChild(spacer);
        var test = new Button { Text = "Send a test alert" };
        test.Pressed += () => _mod.Notify("Test alert", "If you can see this, alerts from Melvor Idle 2 work.");
        toggles.AddChild(test);
        showCard.AddChild(toggles);

        var stays = new HBoxContainer();
        stays.AddThemeConstantOverride("separation", 8);
        stays.AddChild(Look.Label("The in-game banner stays", Look.Text));
        foreach (var (_, text) in Lifetimes) _bannerFor.AddItem(text);
        int chosen = Array.FindIndex(Lifetimes, l => l.Seconds == _mod.Options.BannerSeconds);
        if (chosen < 0)
        {
            // a number written into alerts.json by hand: shown as one more choice
            _bannerFor.AddItem($"{_mod.Options.BannerSeconds} seconds");
            chosen = Lifetimes.Length;
        }
        _bannerFor.Selected = chosen;
        _bannerFor.ItemSelected += i =>
        {
            if (i < Lifetimes.Length) _mod.Options.BannerSeconds = Lifetimes[i].Seconds;
            _mod.SaveOptions();
        };
        stays.AddChild(_bannerFor);
        stays.AddChild(Look.Label("at the", Look.Text));
        foreach (var (_, text) in Places) _bannerAt.AddItem(text);
        _bannerAt.Selected = Math.Max(Array.FindIndex(Places, p => p.Place == _mod.Options.BannerPlace), 0);
        _bannerAt.ItemSelected += i => { _mod.Options.BannerPlace = Places[i].Place; _mod.SaveOptions(); };
        stays.AddChild(_bannerAt);
        showCard.AddChild(stays);
        _how.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        showCard.AddChild(_how);

        tree.Root.CallDeferred(Node.MethodName.AddChild, _layer);
    }

    readonly Dictionary<Control, Func<Kind, bool>> _cells;

    static VBoxContainer Card(VBoxContainer body)
    {
        var card = new PanelContainer();
        card.AddThemeStyleboxOverride("panel", Look.Box(Look.Card, 5, null, 0, 12, 10));
        var inner = new VBoxContainer();
        inner.AddThemeConstantOverride("separation", 8);
        card.AddChild(inner);
        body.AddChild(card);
        return inner;
    }

    Button Toggle(string text, Func<bool> get, Action<bool> set)
    {
        var b = new Button { ToggleMode = true, ButtonPressed = get() };
        void Label(bool on) => b.Text = $"{text}: {(on ? "ON" : "OFF")}";
        Label(get());
        b.Toggled += on => { set(on); Label(on); _mod.SaveOptions(); };
        return b;
    }

    Kind SelectedKind => Kinds[Math.Max(_kind.Selected, 0)].Kind;

    public void Show()
    {
        // skills: the open character's, in the game's order
        string? keep = _skill.Selected >= 0 && _skill.Selected < _skillIds.Count ? _skillIds[_skill.Selected] : null;
        _skill.Clear();
        _skillIds.Clear();
        foreach (var s in _mod.Game?.LeveledEntities ?? Enumerable.Empty<GamesByMalcs.Melvor2.Entities.ILeveledEntity<GamesByMalcs.Melvor2.Components.Experience.ExperienceComponent>>())
        {
            _skill.AddItem($"{s.DisplayName.Text}  (level {s.Experience.Level})");
            _skillIds.Add(s.Id);
        }
        int at = keep == null ? -1 : _skillIds.IndexOf(keep);
        _skill.Selected = at >= 0 ? at : _skillIds.Count > 0 ? 0 : -1;
        if (_kind.Selected < 0) _kind.Selected = 0;
        KindChanged();
        Search(_search.Text);
        _how.Text = $"Desktop notifications go through {_mod.NotifierDescription}. "
            + "Alerts are checked four times a second, also after offline progress: what happened while the game was closed goes off when you come back.";
        Rebuild();
        _layer.Visible = true;
    }

    public void Hide() => _layer.Visible = false;

    public void SetCloseText(string text) => _close.Text = text;

    /// <summary>Every frame: Escape closes it (an open drop-down list closes first, on its own).</summary>
    public void Poll()
    {
        bool down = Input.IsKeyPressed(Key.Escape);
        bool pressed = down && !_escapeDown;
        _escapeDown = down;
        if (!pressed || !Visible) return;
        if (_kind.GetPopup().Visible || _skill.GetPopup().Visible || _bannerFor.GetPopup().Visible || _bannerAt.GetPopup().Visible) return;
        Hide();
    }

    void KindChanged()
    {
        Kind kind = SelectedKind;
        foreach (var (cell, shown) in _cells) cell.Visible = shown(kind);
        _amountLabel.Text = kind switch { Kind.Level => "Level", Kind.Idle => "Go off", _ => "Amount" };
        _amount.MaxValue = kind == Kind.Level ? 999 : 2_000_000_000;
        _amount.MinValue = kind == Kind.AtMost ? 0 : 1;   // "down to 0": none left
        if (kind == Kind.Level && _amount.Value > 99) _amount.Value = 99;
        ClampAmount();
        _note.Text = kind switch
        {
            Kind.Gained => "Counts every item that comes into the bank from now on, also while you are offline.",
            Kind.Spent => "Counts every item that leaves the bank from now on: used in a recipe, eaten, sold, equipped.",
            Kind.AtMost => "For example the logs a fire needs, or the food a fight eats.",
            Kind.Idle => "Goes off when the last running action stops: out of materials, the game's own stop condition, a lost fight.",
            _ => "",
        };
    }

    /// <summary>A level alert for a skill: at most its level cap.</summary>
    void ClampAmount()
    {
        if (SelectedKind != Kind.Level || _skill.Selected < 0 || _skill.Selected >= _skillIds.Count) return;
        var skill = _mod.Skill(_skillIds[_skill.Selected]);
        if (skill != null) _amount.MaxValue = Math.Max(skill.Experience.LevelCap, 1);
    }

    void Search(string text)
    {
        _matches.Clear();
        _matchItems.Clear();
        string q = text.Trim();
        IEnumerable<Item> found = _mod.AllItems();
        if (q.Length > 0)
            found = found.Where(i => i.DisplayName.GetPluralText(1).Contains(q, StringComparison.OrdinalIgnoreCase))
                .OrderBy(i => !i.DisplayName.GetPluralText(1).StartsWith(q, StringComparison.OrdinalIgnoreCase))
                .ThenBy(i => i.DisplayName.GetPluralText(1).Length);
        else if (_mod.Game != null)
            found = found.Where(i => (_mod.BankCount(i.Id) ?? 0) > 0);   // nothing typed: what the bank holds
        foreach (Item item in found.Take(MaxMatches))
        {
            long have = _mod.BankCount(item.Id) ?? 0;
            _matches.AddItem($"{item.DisplayName.GetPluralText(1)}   ({have:N0} in the bank)", item.Icon);
            _matchItems.Add(item);
        }
    }

    void Pick(int index)
    {
        if (index < 0 || index >= _matchItems.Count) return;
        _item = _matchItems[index];
        _picked.Text = "Picked: " + _item.DisplayName.GetPluralText(1);
    }

    void AddRule()
    {
        Kind kind = SelectedKind;
        var rule = new Rule { Kind = kind, Amount = (long)_amount.Value, Repeat = _repeat.ButtonPressed };
        switch (kind)
        {
            case Kind.Level:
                if (_skill.Selected < 0 || _skill.Selected >= _skillIds.Count) { _note.Text = "Pick a skill first."; return; }
                rule.Target = _skillIds[_skill.Selected];
                rule.TargetName = _mod.Skill(rule.Target)?.DisplayName.Text ?? rule.Target;
                break;
            case Kind.AtLeast or Kind.AtMost or Kind.Gained or Kind.Spent:
                if (_item == null) { _note.Text = "Search an item and click it first."; return; }
                rule.Target = _item.Id;
                rule.TargetName = _item.DisplayName.GetPluralText(2);
                break;
            case Kind.Idle:
                rule.Amount = 0;
                break;
        }
        _mod.Add(rule);
        _note.Text = "Added: " + _mod.Describe(rule) + ".";
        Rebuild();
    }

    /// <summary>The list, built again after a change.</summary>
    void Rebuild()
    {
        foreach (Node n in _list.GetChildren()) { _list.RemoveChild(n); n.QueueFree(); }
        _rows.Clear();
        List<Rule> rules = _mod.Rules();
        if (rules.Count == 0) _list.AddChild(Look.Label("No alerts yet. Add one above.", Look.Muted));
        foreach (Rule rule in rules)
        {
            var row = new PanelContainer();
            row.AddThemeStyleboxOverride("panel", Look.Row(!rule.Done));
            var line = new HBoxContainer();
            line.AddThemeConstantOverride("separation", 8);
            var texts = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            texts.AddThemeConstantOverride("separation", 0);
            Label what = Look.Label(_mod.Describe(rule), rule.Done ? Look.Muted : Look.Text);
            what.ClipText = true;
            texts.AddChild(what);
            Label status = Look.Label(_mod.Status(rule), rule.Done ? Look.Muted : Look.Good);
            status.ClipText = true;
            texts.AddChild(status);
            line.AddChild(texts);

            string id = rule.Id;
            var repeat = new Button { ToggleMode = true, ButtonPressed = rule.Repeat, Text = rule.Repeat ? "Every time" : "Once", TooltipText = _repeat.TooltipText };
            repeat.Toggled += on => { _mod.SetRepeat(id, on); repeat.Text = on ? "Every time" : "Once"; };
            line.AddChild(repeat);
            if (rule.Done)
            {
                var again = new Button { Text = "Set again" };
                again.Pressed += () => { _mod.SetAgain(id); Rebuild(); };
                line.AddChild(again);
            }
            var remove = new Button { Text = "Remove" };
            remove.Pressed += () => { _mod.Remove(id); Rebuild(); };
            line.AddChild(remove);

            row.AddChild(line);
            _list.AddChild(row);
            _rows.Add((rule, status, rule.Done));
        }
    }

    /// <summary>Four times a second while open: where each alert stands (and the list again when one went off).</summary>
    public void Refresh()
    {
        List<Rule> rules = _mod.Rules();
        if (rules.Count != _rows.Count || _rows.Any(r => r.Rule.Done != r.Done) || rules.Where((r, i) => !ReferenceEquals(r, _rows[i].Rule)).Any())
        {
            Rebuild();
            return;
        }
        foreach (var (rule, status, _) in _rows) status.Text = _mod.Status(rule);
    }
}
