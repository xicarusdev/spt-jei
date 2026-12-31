#nullable disable
// How things hang together: crafts, offers, barters, quests, hideout upgrades and what fits on what. Comes as one JSON from the
// server part (server/LinkBuilder.cs writes exactly this), is read on another thread and only looked up afterwards.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace XicarusJei;

public sealed class Stack
{
    [JsonPropertyName("t")]
    public string Id { get; set; }

    [JsonPropertyName("n")]
    public double Count { get; set; } = 1;

    // a quest takes any of these instead of Id
    [JsonPropertyName("any")]
    public List<string> Any { get; set; }

    // stays (a tool), only a part of it is used (a resource). In a quest: what is done with it, nothing: handed over
    [JsonPropertyName("k")]
    public string Kind { get; set; }

    [JsonPropertyName("fir")]
    public bool Fir { get; set; }

    // in a quest: the condition it is from. The game has its text under this name
    [JsonPropertyName("c")]
    public string From { get; set; }

    public IEnumerable<string> Ids() => Any ?? (IEnumerable<string>)new[]
    {
        Id
    };
}

public sealed class LinkCraft
{
    [JsonPropertyName("id")]
    public string Id { get; set; }

    [JsonPropertyName("area")]
    public int Area { get; set; }

    [JsonPropertyName("lvl")]
    public int Level { get; set; }

    [JsonPropertyName("sec")]
    public double Seconds { get; set; }

    [JsonPropertyName("in")]
    public List<Stack> In { get; set; } = new();

    [JsonPropertyName("out")]
    public Stack Out { get; set; }

    [JsonPropertyName("quest")]
    public string Quest { get; set; }

    [JsonPropertyName("locked")]
    public bool Locked { get; set; }
}

public sealed class LinkOffer
{
    [JsonPropertyName("trader")]
    public string Trader { get; set; }

    [JsonPropertyName("lvl")]
    public int Level { get; set; }

    [JsonPropertyName("out")]
    public Stack Out { get; set; }

    [JsonPropertyName("in")]
    public List<Stack> In { get; set; } = new();

    [JsonPropertyName("quest")]
    public string Quest { get; set; }

    // so many can be bought until the trader restocks, 0: no limit
    [JsonPropertyName("max")]
    public int Limit { get; set; }
}

public sealed class LinkQuest
{
    // only when the game has none in the player's language, or not in every one
    [JsonPropertyName("n")]
    public string Name { get; set; }

    [JsonPropertyName("id")]
    public string Id { get; set; }

    [JsonPropertyName("trader")]
    public string Trader { get; set; }

    [JsonPropertyName("in")]
    public List<Stack> In { get; set; } = new();

    [JsonPropertyName("out")]
    public List<Stack> Out { get; set; } = new();
}

public sealed class LinkUpgrade
{
    [JsonPropertyName("area")]
    public int Area { get; set; }

    [JsonPropertyName("lvl")]
    public int Level { get; set; }

    [JsonPropertyName("sec")]
    public double Seconds { get; set; }

    [JsonPropertyName("in")]
    public List<Stack> In { get; set; } = new();
}

public sealed class LinkItem
{
    [JsonPropertyName("c")]
    public string Category { get; set; }

    [JsonPropertyName("p")]
    public long Price { get; set; }

    // number in Mods, -1: from the game
    [JsonPropertyName("m")]
    public int Mod { get; set; } = -1;

    // for the tags of the search: caliber as the game writes it, fire modes with a space between, armor class
    [JsonPropertyName("cal")]
    public string Caliber { get; set; }

    [JsonPropertyName("fire")]
    public string Fire { get; set; }

    [JsonPropertyName("ac")]
    public int? Armor { get; set; }
}

public sealed class LinkPreset
{
    public string Id { get; set; }
    public string Root { get; set; }
    public string Name { get; set; }
    public List<string> Parts { get; set; } = new();
    public bool Default { get; set; }
    public List<PresetNode> Nodes { get; set; } = new();
    public string Error { get; set; }

    // what is behind Error, for the log of this side
    [JsonIgnore]
    public string Detail { get; set; }

    [JsonIgnore]
    public bool Own { get; set; }
}

public sealed class LinkData
{
    public const int Now = 1;
    [JsonPropertyName("builds")]
    public List<LinkPreset> Presets { get; set; } = new();

    [JsonPropertyName("invalidBuilds")]
    public List<LinkPreset> InvalidPresets { get; set; } = new();

    [JsonPropertyName("blocked")]
    public HashSet<string> Unsafe { get; set; } = new();

    // cannot be used without harm to the character: not even in the list
    [JsonPropertyName("hidden")]
    public HashSet<string> Hidden { get; set; } = new();

    [JsonPropertyName("indexed")]
    public bool Indexed { get; set; }

    // false: this server gives no items. Not in the answer when it does
    [JsonPropertyName("giving")]
    public bool? Giving { get; set; }

    [JsonPropertyName("bundleMarks")]
    public Dictionary<string, string> BundleMarks { get; set; } = new();

    [JsonPropertyName("itemsRevision")]
    public string Revision { get; set; }

    [JsonPropertyName("version"), JsonPropertyOrder(-1)]
    public int Version { get; set; }

    // changes when anything in it changes
    [JsonPropertyName("stamp")]
    public string Stamp { get; set; }

    // nothing else is in the answer: the asker has exactly this already
    [JsonPropertyName("same")]
    public bool Same { get; set; }

    [JsonPropertyName("mods")]
    public List<string> Mods { get; set; } = new();

    // the names of their folders in the same order, "" when there is none. No path
    [JsonPropertyName("folders")]
    public List<string> Folders { get; set; } = new();

    // hideout areas that are a 3D printer by their English name
    [JsonPropertyName("printers")]
    public HashSet<int> Printers { get; set; } = new();

    // who made some items is not found out yet: worth asking again soon
    [JsonPropertyName("resolving")]
    public bool Resolving { get; set; }

    [JsonPropertyName("items")]
    public Dictionary<string, LinkItem> Items { get; set; } = new();

    // handbook category -> the one above it
    [JsonPropertyName("categories")]
    public Dictionary<string, string> Categories { get; set; } = new();

    [JsonPropertyName("traders")]
    public Dictionary<string, string> Traders { get; set; } = new();

    [JsonPropertyName("crafts")]
    public List<LinkCraft> Crafts { get; set; } = new();

    [JsonPropertyName("offers")]
    public List<LinkOffer> Offers { get; set; } = new();

    [JsonPropertyName("quests")]
    public List<LinkQuest> Quests { get; set; } = new();

    [JsonPropertyName("upgrades")]
    public List<LinkUpgrade> Upgrades { get; set; } = new();

    // the ids Fits points into, to keep the text short
    [JsonPropertyName("ids")]
    public List<string> Ids { get; set; } = new();

    // host -> everything that goes into its slots, chambers and magazines
    [JsonPropertyName("fits")]
    public Dictionary<int, List<int>> Fits { get; set; } = new();

    // revolver -> its first cylinder. The flea market's linked search counts the rounds in it to the gun
    [JsonPropertyName("cyl")]
    public Dictionary<int, int> Cylinders { get; set; } = new();
}

// the English names, a second name for whoever plays in another language: id -> name and short name on a line each
public sealed class English
{
    [JsonPropertyName("version"), JsonPropertyOrder(-1)]
    public int Version { get; set; }

    [JsonPropertyName("stamp")]
    public string Stamp { get; set; }

    [JsonPropertyName("same")]
    public bool Same { get; set; }

    [JsonPropertyName("names")]
    public Dictionary<string, string> Names { get; set; } = new();

    public static English Read(string json, bool had = false)
    {
        var english = JsonSerializer.Deserialize<English>(json) ?? throw new JsonException("empty answer");
        if (english.Version != LinkData.Now)
            throw new JsonException($"version {english.Version}");
        if (english.Same)
            return had ? null : throw new JsonException("nothing in the answer");
        english.Names ??= new();
        return english;
    }

    // the English names of an item, nothing when the game shows the same ones
    public string Of(string id, string name, string brief)
        => id != null && Names.TryGetValue(id, out var word) && word != null && word != name + "\n" + brief ? word : "";
}

public enum Way
{
    Craft,
    Offer,
    Barter,
    Quest,
    Upgrade,
    Fits,
    Preset
}

// one line of the answer to "how do I get it" or "what is it for"
public sealed class Recipe
{
    public string Preset, BuildId;
    public Way Way;
    public int Area = -1;
    public string Trader, Quest, Called, Lock;
    public int Level;
    public double Seconds;
    public int Limit;
    public bool Locked;
    public IReadOnlyList<Stack> In = Array.Empty<Stack>(), Out = Array.Empty<Stack>();
}

public sealed class Links
{
    public static readonly HashSet<string> Money = new()
    {
        "5449016a4bdc2d6f028b456f",
        "5696686a4bdc2da3298b456a",
        "569668774bdc2da2298b4568"
    };
    public LinkData Data { get; }

    readonly Dictionary<string, List<Recipe>> get = new(), use = new();
    readonly Dictionary<string, List<string>> hosts = new();
    static readonly List<Recipe> none = new();
    static readonly List<string> nothing = new();

    // null: nothing new since the last time, only possible when something was there
    public static Links Read(string json, bool had = false)
    {
        var linkData = JsonSerializer.Deserialize<LinkData>(json) ?? throw new JsonException("empty answer");
        if (linkData.Version != LinkData.Now)
            throw new JsonException($"the server part speaks version {linkData.Version}, this one {LinkData.Now}");
        if (linkData.Same)
            return had ? null : throw new JsonException("nothing in the answer");
        return new Links(linkData);
    }

    public Links(LinkData d)
    {
        Data = d;
        foreach (var linkCraft in d.Crafts)
            Add(new Recipe
            {
                Way = Way.Craft,
                Area = linkCraft.Area,
                Level = linkCraft.Level,
                Seconds = linkCraft.Seconds,
                In = linkCraft.In,
                Out = new[] { linkCraft.Out },
                Lock = linkCraft.Quest,
                Locked = linkCraft.Locked
            });
        foreach (var linkOffer in d.Offers)
            Add(new Recipe
            {
                Way = linkOffer.In.Count > 0 && linkOffer.In.All(s => Money.Contains(s.Id)) ? Way.Offer : Way.Barter,
                Trader = linkOffer.Trader,
                Level = linkOffer.Level,
                In = linkOffer.In,
                Out = new[] { linkOffer.Out },
                Lock = linkOffer.Quest,
                Limit = linkOffer.Limit
            });
        foreach (var linkQuest in d.Quests)
            Add(new Recipe
            {
                Way = Way.Quest,
                Quest = linkQuest.Id,
                Called = linkQuest.Name,
                Trader = linkQuest.Trader,
                In = linkQuest.In,
                Out = linkQuest.Out
            });
        foreach (var linkUpgrade in d.Upgrades)
            Add(new Recipe
            {
                Way = Way.Upgrade,
                Area = linkUpgrade.Area,
                Level = linkUpgrade.Level,
                Seconds = linkUpgrade.Seconds,
                In = linkUpgrade.In
            });
        foreach (var linkPreset in d.Presets)
        {
            var parts = linkPreset.Parts.GroupBy(x => x).Select(x => new Stack { Id = x.Key, Count = x.Count() }).ToList();
            Add(new Recipe
            {
                Way = Way.Preset,
                Preset = linkPreset.Name,
                BuildId = linkPreset.Id,
                In = parts,
                Out = new[] { new Stack { Id = linkPreset.Root } }
            });
        }

        foreach (var(host, parts)in d.Fits)
            foreach (var p in parts)
                Into(hosts, d.Ids[p], d.Ids[host]);
        foreach (var recipes in get.Values)
            Sort(recipes);
        foreach (var recipes in use.Values)
            Sort(recipes);
    }

    void Add(Recipe r)
    {
        foreach (var id in r.Out.SelectMany(s => s.Ids()).Distinct())
            Into(get, id, r);
        if (r.Way != Way.Offer)
            foreach (var id in r.In.SelectMany(s => s.Ids()).Distinct())
                Into(use, id, r); // money buys everything: not worth a list
    }

    static void Into<T>(Dictionary<string, List<T>> d, string id, T r)
    {
        if (string.IsNullOrEmpty(id))
            return;
        if (!d.TryGetValue(id, out var items))
            d[id] = items = new();
        items.Add(r);
    }

    // the easiest first: by kind, then what is needed for it
    static void Sort(List<Recipe> l)
    {
        var sorted = l.OrderBy(r => r.Way)
            .ThenBy(r => r.Lock != null || r.Locked)
            .ThenBy(r => r.Level)
            .ThenBy(r => r.Area)
            .ThenBy(r => r.Trader, StringComparer.Ordinal)
            .ToList();
        l.Clear();
        l.AddRange(sorted);
    }

    public IReadOnlyList<Recipe> Get(string id) => id != null && get.TryGetValue(id, out var recipes) ? recipes : none;
    public IReadOnlyList<Recipe> Use(string id) => id != null && use.TryGetValue(id, out var recipes) ? recipes : none;
    // the two searches of the flea market, with its own rules
    Dictionary<string, int> number;
    // linked: what goes onto or into this, and what this goes onto or into
    public HashSet<string> Linked(string id)
    {
        var all = new HashSet<string>(StringComparer.Ordinal);
        if (id == null)
            return all;
        all.UnionWith(Hosts(id));
        if (number == null)
        {
            var lookup = new Dictionary<string, int>(StringComparer.Ordinal);
            for (var i = 0; i < Data.Ids.Count; i++)
                lookup[Data.Ids[i]] = i;
            number = lookup;
        }

        if (!number.TryGetValue(id, out var at))
            return all;
        if (Data.Fits.TryGetValue(at, out var parts))
            foreach (var p in parts)
                all.Add(Data.Ids[p]);
        if (Data.Cylinders.TryGetValue(at, out var c) && Data.Fits.TryGetValue(c, out var rounds))
            foreach (var p in rounds)
                all.Add(Data.Ids[p]);
        return all;
    }

    // required: what is given for this in a barter. Money does not count
    public HashSet<string> Needed(string id)
    {
        var all = new HashSet<string>(StringComparer.Ordinal);
        if (id != null && !Money.Contains(id))
            foreach (var recipe in Use(id))
                if (recipe.Way == Way.Barter)
                    foreach (var stack in recipe.Out)
                        all.Add(stack.Id);
        return all;
    }

    // guns, magazines and parts this goes onto or into
    public IReadOnlyList<string> Hosts(string id) => id != null && hosts.TryGetValue(id, out var texts) ? texts : nothing;
}
