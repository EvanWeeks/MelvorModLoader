using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using GamesByMalcs.Melvor2;
using GamesByMalcs.Melvor2.Components.Inventories;
using GamesByMalcs.Melvor2.Data.Items;
using GamesByMalcs.Melvor2.Entities;
using GamesByMalcs.Melvor2.Entities.Bank;
using Godot;
using MelvorModLoader;

namespace Alerts;

/// <summary>
/// Alerts: the player sets conditions (a skill reaches a level, the bank holds at least / at most so many of an item,
/// so many of an item gained or used up, nothing running any more) and gets the desktop's own notification when one is
/// met, plus an in-game banner and a flashing taskbar entry. Alerts are kept per character in alerts.json.
/// </summary>
public class AlertsMod : IMod
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    /// <summary>After a character opens, the game restores its action and may compute offline progress first.</summary>
    const ulong SettleMs = 3000;

    ModContext _ctx = null!;
    AlertsWindow? _window;
    Banner? _banner;
    ISystemNotifier _notifier = null!;
    string _file = "";
    ModWindow _key = null!;

    // Rules are also touched by the bank's events, which the game raises on its own thread during offline progress.
    readonly object _gate = new();
    List<Rule> _rules = new();
    public Options Options { get; private set; } = new();

    Game? _game;
    BankEntity? _bank;
    readonly Dictionary<string, Item?> _items = new();
    ulong _openedAt, _lastSave;
    bool _settled, _dirty;
    int _frame;
    string _lastRunning = "";

    public Game? Game => _game;
    public string NotifierDescription => _notifier.Description;

    public void OnLoad(ModContext ctx)
    {
        _ctx = ctx;
        _file = Path.Combine(ctx.Directory, "alerts.json");
        try { Options = AlertFile.Read(_file).Options; }
        catch (Exception e) { ctx.Log("alerts.json could not be read, the defaults are used: " + e.Message); }
        _notifier = Notifiers.Create(ctx.Log);
        // listed in the loader's Mods menu (F1), where the player can change or switch off the key (loader 0.2.0 or later)
        _key = ctx.AddWindow("Alerts", Toggle, Godot.Key.F4);
        _key.Changed += () => _window?.SetCloseText(CloseText);
        ctx.Frame += OnFrame;
        ctx.Tree.Root.TreeExiting += () => { SaveNow(); _notifier.Dispose(); };
        ctx.Log($"Ready. Press {(_key.KeyLabel == "" ? "the Mods menu (F1)" : _key.KeyLabel)} while a character is open.");
    }

    void Toggle()
    {
        if (_window is { Visible: true }) { _window.Hide(); return; }
        if (_game == null) { _ctx.Log("Open a character first."); return; }
        _window ??= new AlertsWindow(this, _ctx.Tree, CloseText);
        _window.Show();
    }

    /// <summary>"Close  (F4)", or just "Close" when the player switched the key off.</summary>
    string CloseText => _key.KeyLabel == "" ? "Close" : $"Close  ({_key.KeyLabel})";

    void OnFrame()
    {
        _window?.Poll();
        _banner?.Poll();
        if (++_frame % 15 != 0) return;   // four times a second is plenty

        Game? now = GameAccess.CurrentGame;
        if (now is not { IsSaveLoaded: true }) now = null;
        if (!ReferenceEquals(now, _game))
        {
            if (_game != null) Closed();
            if (now != null) Opened(now);
        }
        if (_game == null) return;

        if (!_settled)
        {
            if (Time.GetTicksMsec() - _openedAt < SettleMs) return;
            _settled = true;
            Settle();
        }
        Check();
        if (_window is { Visible: true }) _window.Refresh();
        if (_dirty && Time.GetTicksMsec() - _lastSave > 20_000) SaveNow();
    }

    // ---- the character

    void Opened(Game game)
    {
        _game = game;
        _items.Clear();
        _bank = game.Entities.TryGetObjectById("MelvorBase:Bank", out GameEntity? e) ? e as BankEntity : null;
        List<Rule> rules;
        try { rules = AlertFile.Read(_file).Characters.GetValueOrDefault(game.CharacterName) ?? new(); }
        catch (Exception ex) { _ctx.Log("alerts.json could not be read: " + ex.Message); rules = new(); }
        lock (_gate) _rules = rules;
        if (_bank != null) _bank.Inventory.ItemQuantityChanged += OnItemChanged;
        else _ctx.Log("The bank was not found (the game was updated?): item alerts will not work.");
        _openedAt = Time.GetTicksMsec();
        _settled = false;
        _lastRunning = "";
        _ctx.Log($"{game.CharacterName}: {rules.Count} alert(s).");
    }

    void Closed()
    {
        SaveNow();
        if (_bank != null) _bank.Inventory.ItemQuantityChanged -= OnItemChanged;
        _window?.Hide();
        _game = null;
        _bank = null;
        lock (_gate) _rules = new();
    }

    /// <summary>Once the character has settled: "nothing running" counts from what runs now, not from the moment of loading.</summary>
    void Settle()
    {
        bool running = _game!.ActionManager.HasActiveAction;
        lock (_gate)
            foreach (Rule r in _rules.Where(r => r.Kind == Kind.Idle && !r.Done))
                r.Armed = running;
    }

    /// <summary>The bank's own event: every change of every item (also during offline progress, on the game's thread).</summary>
    void OnItemChanged(object? sender, ItemQuantityChangedEventArgs e)
    {
        int change = e.QuantityChange;
        if (change == 0 || e.Item == null) return;
        string id = e.Item.Id;
        lock (_gate)
            foreach (Rule r in _rules)
            {
                if (r.Done || r.Target != id) continue;
                if (r.Kind == Kind.Gained && change > 0) { r.Progress += change; _dirty = true; }
                else if (r.Kind == Kind.Spent && change < 0) { r.Progress -= change; _dirty = true; }
            }
    }

    // ---- checking

    void Check()
    {
        Game game = _game!;
        bool running = game.ActionManager.HasActiveAction;
        if (running) _lastRunning = Running(game);
        var fired = new List<(string Title, string Body)>();
        lock (_gate)
        {
            foreach (Rule r in _rules)
            {
                if (r.Done) continue;
                bool? met = Met(r, running);
                if (met == null) continue;           // the skill or item is gone (game update)
                if (met == false)
                {
                    if (!r.Armed) { r.Armed = true; _dirty = true; }
                    continue;
                }
                if (!r.Armed) continue;              // still met since it last went off, or since it was set
                fired.Add(Fired(r, game));
                r.LastFired = DateTime.Now;
                if (r.CountsItems && r.Repeat)
                    r.Progress = r.Amount > 0 ? r.Progress % r.Amount : 0;   // the next lot counts from here
                else
                    r.Armed = false;
                if (!r.Repeat) r.Done = true;
                _dirty = true;
            }
        }
        foreach (var (title, body) in fired) Notify(title, body);
        if (fired.Count > 0) SaveNow();
    }

    /// <summary>Whether the rule's condition holds now; null when its skill or item no longer exists.</summary>
    bool? Met(Rule r, bool running)
    {
        switch (r.Kind)
        {
            case Kind.Level:
                var skill = Skill(r.Target);
                return skill == null ? null : skill.Experience.Level >= r.Amount;
            case Kind.AtLeast:
            case Kind.AtMost:
                long? have = BankCount(r.Target);
                if (have == null) return null;
                return r.Kind == Kind.AtLeast ? have >= r.Amount : have <= r.Amount;
            case Kind.Gained:
            case Kind.Spent:
                return r.Progress >= r.Amount;
            case Kind.Idle:
                return !running;
            default:
                return null;
        }
    }

    /// <summary>"Woodcutting: Oak Tree" (the last of the running actions).</summary>
    static string Running(Game game)
    {
        var action = game.ActionManager.ActiveActions.LastOrDefault();
        if (action == null) return "";
        string what = action.CurrentDescription?.DisplayName.Text ?? "";
        return what == "" ? action.Entity.DisplayName.Text : $"{action.Entity.DisplayName.Text}: {what}";
    }

    // ---- the game's things, by id

    internal ILeveledEntity<GamesByMalcs.Melvor2.Components.Experience.ExperienceComponent>? Skill(string id) =>
        _game?.LeveledEntities.FirstOrDefault(s => s.Id == id);

    internal Item? Item(string id)
    {
        if (_game == null) return null;
        if (!_items.TryGetValue(id, out Item? item))
            _items[id] = item = _game.Data.GetDataRegistryOutput<Item>().TryGetObjectById(id, out Item? found) ? found : null;
        return item;
    }

    internal long? BankCount(string itemId)
    {
        Item? item = Item(itemId);
        return item == null || _bank == null ? null : _bank.Inventory.GetQuantity(item);
    }

    internal IEnumerable<Item> AllItems() =>
        _game?.Data.GetDataRegistryOutput<Item>().GetAllObjects() ?? Enumerable.Empty<Item>();

    internal string ItemName(Rule r, long n)
    {
        Item? item = Item(r.Target);
        return item != null ? item.DisplayName.GetPluralText((int)Math.Clamp(n, 0, int.MaxValue)) : r.TargetName;
    }

    internal string SkillName(Rule r) => Skill(r.Target)?.DisplayName.Text ?? r.TargetName;

    // ---- texts

    static string N(long n) => n.ToString("N0", Inv);

    /// <summary>What the alert waits for, for the list.</summary>
    internal string Describe(Rule r) => r.Kind switch
    {
        Kind.Level => $"{SkillName(r)} reaches level {r.Amount}",
        Kind.AtLeast => $"At least {N(r.Amount)} {ItemName(r, r.Amount)} in the bank",
        Kind.AtMost => $"{ItemName(r, 2)} down to {N(r.Amount)} or fewer",
        Kind.Gained => $"Gain {N(r.Amount)} {ItemName(r, r.Amount)}",
        Kind.Spent => $"Use up {N(r.Amount)} {ItemName(r, r.Amount)}",
        Kind.Idle => "Nothing is running any more",
        _ => r.Kind.ToString(),
    };

    /// <summary>Where it stands now, for the list.</summary>
    internal string Status(Rule r)
    {
        string now;
        lock (_gate)
        {
            now = r.Kind switch
            {
                Kind.Level => Skill(r.Target) is { } s ? $"now level {s.Experience.Level}" : "skill not found",
                Kind.AtLeast or Kind.AtMost => BankCount(r.Target) is long n ? $"now {N(n)}" : "item not found",
                Kind.Gained => $"{N(r.Progress)} of {N(r.Amount)} gained",
                Kind.Spent => $"{N(r.Progress)} of {N(r.Amount)} used",
                Kind.Idle => _game?.ActionManager.HasActiveAction == true ? "running: " + Running(_game) : "nothing running",
                _ => "",
            };
            if (r.Done) return $"went off {When(r.LastFired)}";
            if (!r.Armed) now += r.Kind == Kind.Idle ? "  ·  waits for something to run" : "  ·  already met: waits until it is not";
        }
        string last = r.Repeat && r.LastFired != null ? $"  ·  last went off {When(r.LastFired)}" : "";
        return now + last;
    }

    static string When(DateTime? t) =>
        t == null ? "" : t.Value.Date == DateTime.Today ? "at " + t.Value.ToString("HH:mm", Inv) : "on " + t.Value.ToString("d MMM, HH:mm", Inv);

    /// <summary>The notification's title and text.</summary>
    (string, string) Fired(Rule r, Game game)
    {
        string who = game.CharacterName;
        return r.Kind switch
        {
            Kind.Level => ($"{SkillName(r)} is level {r.Amount}", $"{who} reached level {r.Amount} in {SkillName(r)}."),
            Kind.AtLeast => ($"{N(r.Amount)} {ItemName(r, r.Amount)} in the bank", $"{who}'s bank now holds {N(BankCount(r.Target) ?? 0)} {ItemName(r, BankCount(r.Target) ?? 0)}."),
            Kind.AtMost => ($"{ItemName(r, 2)} running low", $"{who}'s bank is down to {N(BankCount(r.Target) ?? 0)} {ItemName(r, BankCount(r.Target) ?? 0)}."),
            Kind.Gained => ($"Gained {N(r.Amount)} {ItemName(r, r.Amount)}", $"{who} gained {N(r.Amount)} {ItemName(r, r.Amount)}."),
            Kind.Spent => ($"Used up {N(r.Amount)} {ItemName(r, r.Amount)}", $"{who} used up {N(r.Amount)} {ItemName(r, r.Amount)}."),
            Kind.Idle => ("Nothing is running any more", _lastRunning == "" ? $"{who} is idle." : $"{_lastRunning} stopped. {who} is idle."),
            _ => ("Alert", Describe(r)),
        };
    }

    // ---- going off

    public void Notify(string title, string body)
    {
        _ctx.Log($"Alert: {title}. {body}");
        if (Options.System) _notifier.Show(title, body);
        if (Options.Banner)
        {
            _banner ??= new Banner(_ctx.Tree);
            _banner.Place = Options.BannerPlace;
            _banner.Show(title, body, Options.BannerSeconds);
        }
        if (Options.Flash)
        {
            try { DisplayServer.WindowRequestAttention(); } catch { }
        }
    }

    // ---- changes from the window

    public List<Rule> Rules() { lock (_gate) return _rules.ToList(); }

    public void Add(Rule r)
    {
        bool running = _game?.ActionManager.HasActiveAction == true;
        lock (_gate)
        {
            r.Progress = 0;
            r.Done = false;
            r.Armed = r.Kind == Kind.Idle ? running : Met(r, running) != true;
            _rules.Add(r);
        }
        SaveNow();
    }

    public void Remove(string id)
    {
        lock (_gate) _rules.RemoveAll(r => r.Id == id);
        SaveNow();
    }

    /// <summary>A one-time alert that went off, set again from now.</summary>
    public void SetAgain(string id)
    {
        bool running = _game?.ActionManager.HasActiveAction == true;
        lock (_gate)
            foreach (Rule r in _rules.Where(r => r.Id == id))
            {
                r.Done = false;
                r.Progress = 0;
                r.Armed = r.Kind == Kind.Idle ? running : Met(r, running) != true;
            }
        SaveNow();
    }

    public void SetRepeat(string id, bool repeat)
    {
        lock (_gate) foreach (Rule r in _rules.Where(r => r.Id == id)) r.Repeat = repeat;
        SaveNow();
    }

    public void SaveOptions() => SaveNow(force: true);

    void SaveNow(bool force = false)
    {
        try
        {
            string? who = _game?.CharacterName;
            List<Rule>? rules;
            lock (_gate) { rules = who == null ? null : _rules.ToList(); _dirty = false; }
            if (who == null && !force) return;
            AlertFile.Write(_file, who, rules, Options);
            _lastSave = Time.GetTicksMsec();
        }
        catch (Exception e) { _ctx.Log("alerts.json could not be saved: " + e.Message); }
    }
}
