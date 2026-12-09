using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Alerts;

/// <summary>What an alert watches.</summary>
public enum Kind
{
    /// <summary>A skill reaches a level (Target: the skill's id).</summary>
    Level,
    /// <summary>The bank holds at least Amount of an item (Target: the item's id).</summary>
    AtLeast,
    /// <summary>The bank holds Amount or fewer of an item.</summary>
    AtMost,
    /// <summary>Amount of an item came into the bank since the alert was set (or last went off).</summary>
    Gained,
    /// <summary>Amount of an item left the bank (used, sold, eaten, equipped) since the alert was set.</summary>
    Spent,
    /// <summary>Nothing runs any more: the action stopped (out of materials, the game's own stop, a death).</summary>
    Idle,
}

/// <summary>One alert of one character.</summary>
public sealed class Rule
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public Kind Kind { get; set; }
    /// <summary>A skill id for Level, an item id for the item kinds, empty for Idle.</summary>
    public string Target { get; set; } = "";
    /// <summary>A display name kept with the rule, for when the item or skill is not found (game update).</summary>
    public string TargetName { get; set; } = "";
    public long Amount { get; set; }
    /// <summary>Gained/Spent: the count so far.</summary>
    public long Progress { get; set; }
    /// <summary>Go off again each time (instead of once).</summary>
    public bool Repeat { get; set; }
    /// <summary>A one-time alert that went off. Kept in the list so it can be set again.</summary>
    public bool Done { get; set; }
    /// <summary>
    /// The condition was not met when last seen, so meeting it is news. An alert goes off on the change from "not met"
    /// to "met", never just because it is met: one set when it is already met waits until it is not.
    /// </summary>
    public bool Armed { get; set; } = true;
    public DateTime? LastFired { get; set; }

    [JsonIgnore] public bool CountsItems => Kind is Kind.Gained or Kind.Spent;
}

/// <summary>How an alert is shown. The same for every character.</summary>
public sealed class Options
{
    /// <summary>The desktop's own notification (Windows toast, KDE/GNOME/... notification).</summary>
    public bool System { get; set; } = true;
    /// <summary>A banner inside the game.</summary>
    public bool Banner { get; set; } = true;
    /// <summary>How long a banner stays, in seconds; 0 = until it is clicked.</summary>
    public int BannerSeconds { get; set; } = 5;
    /// <summary>Where the banner shows.</summary>
    public BannerPlace BannerPlace { get; set; } = BannerPlace.TopRight;
    /// <summary>Flash the game's taskbar entry.</summary>
    public bool Flash { get; set; } = true;
}

/// <summary>alerts.json in the mod's folder: the options and every character's alerts.</summary>
public sealed class AlertFile
{
    public Options Options { get; set; } = new();
    public Dictionary<string, List<Rule>> Characters { get; set; } = new();

    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };

    public static AlertFile Read(string path)
    {
        try { return JsonSerializer.Deserialize<AlertFile>(File.ReadAllText(path), Json) ?? new AlertFile(); }
        catch (FileNotFoundException) { return new AlertFile(); }
        catch (DirectoryNotFoundException) { return new AlertFile(); }
    }

    /// <summary>
    /// Reads the file again and replaces only this character's alerts and the options: two copies of the game can run
    /// at once, and neither should wipe the other's characters.
    /// </summary>
    public static void Write(string path, string? character, List<Rule>? rules, Options options)
    {
        AlertFile all;
        try { all = Read(path); }
        catch
        {
            // a broken file: kept aside for the player, and a new one started (rather than never saving again)
            try { File.Copy(path, path + ".broken", overwrite: true); } catch { }
            all = new AlertFile();
        }
        all.Options = options;
        if (character != null && rules != null) all.Characters[character] = rules;
        string temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(all, Json));
        File.Move(temp, path, overwrite: true);
    }
}
