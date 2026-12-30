#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace XicarusJei;

public sealed class Stack
{
    [JsonPropertyName("t")] public string Id { get; set; }
    [JsonPropertyName("n")] public double Count { get; set; } = 1;
    [JsonPropertyName("any")] public List<string> Any { get; set; }
    [JsonPropertyName("k")] public string Kind { get; set; }
    [JsonPropertyName("fir")] public bool Fir { get; set; }
    [JsonPropertyName("c")] public string From { get; set; }
    public IEnumerable<string> Ids() => Any ?? (IEnumerable<string>)new[] { Id };
}

public sealed class LinkCraft
{
    [JsonPropertyName("id")] public string Id { get; set; }
    [JsonPropertyName("area")] public int Area { get; set; }
    [JsonPropertyName("lvl")] public int Level { get; set; }
    [JsonPropertyName("sec")] public double Seconds { get; set; }
    [JsonPropertyName("in")] public List<Stack> In { get; set; } = new();
    [JsonPropertyName("out")] public Stack Out { get; set; }
    [JsonPropertyName("quest")] public string Quest { get; set; }
    [JsonPropertyName("locked")] public bool Locked { get; set; }
}
public sealed class LinkOffer
{
    [JsonPropertyName("trader")] public string Trader { get; set; }
    [JsonPropertyName("lvl")] public int Level { get; set; }
    [JsonPropertyName("out")] public Stack Out { get; set; }
    [JsonPropertyName("in")] public List<Stack> In { get; set; } = new();
    [JsonPropertyName("quest")] public string Quest { get; set; }
    [JsonPropertyName("max")] public int Limit { get; set; }
}
public sealed class LinkQuest
{
    [JsonPropertyName("n")] public string Name { get; set; }
    [JsonPropertyName("id")] public string Id { get; set; }
    [JsonPropertyName("trader")] public string Trader { get; set; }
    [JsonPropertyName("in")] public List<Stack> In { get; set; } = new();
    [JsonPropertyName("out")] public List<Stack> Out { get; set; } = new();
}
public sealed class LinkUpgrade
{
    [JsonPropertyName("area")] public int Area { get; set; }
    [JsonPropertyName("lvl")] public int Level { get; set; }
    [JsonPropertyName("sec")] public double Seconds { get; set; }
    [JsonPropertyName("in")] public List<Stack> In { get; set; } = new();
}
public sealed class LinkItem
{
    [JsonPropertyName("c")] public string Category { get; set; }
    [JsonPropertyName("p")] public long Price { get; set; }
    [JsonPropertyName("m")] public int Mod { get; set; } = -1;
    [JsonPropertyName("cal")] public string Caliber { get; set; }
    [JsonPropertyName("fire")] public string Fire { get; set; }
    [JsonPropertyName("ac")] public int? Armor { get; set; }
}
public sealed class LinkPreset
{
    public string Id {get;set;}
    public string Root {get;set;}
    public string Name {get;set;}
    public List<string> Parts {get;set;}=new();
    public bool Default {get;set;}
    public List<PresetNode> Nodes {get;set;}=new();
    public string Error {get;set;}
    [JsonIgnore] public string Detail {get;set;}
    [JsonIgnore] public bool Own {get;set;}
}
public sealed class LinkData
{
    public const int Now = 1;
    [JsonPropertyName("builds")] public List<LinkPreset> Presets {get;set;}=new();
    [JsonPropertyName("invalidBuilds")] public List<LinkPreset> InvalidPresets {get;set;}=new();
    [JsonPropertyName("blocked")] public HashSet<string> Unsafe {get;set;}=new();
    [JsonPropertyName("hidden")] public HashSet<string> Hidden {get;set;}=new();
    [JsonPropertyName("indexed")] public bool Indexed {get;set;}
    [JsonPropertyName("giving")] public bool? Giving {get;set;}
    [JsonPropertyName("bundleMarks")] public Dictionary<string,string> BundleMarks { get; set; }=new();
    [JsonPropertyName("itemsRevision")] public string Revision {get;set;}
    [JsonPropertyName("version"), JsonPropertyOrder(-1)] public int Version { get; set; }
    [JsonPropertyName("stamp")] public string Stamp { get; set; }
    [JsonPropertyName("same")] public bool Same { get; set; }
    [JsonPropertyName("mods")] public List<string> Mods { get; set; } = new();
    [JsonPropertyName("folders")] public List<string> Folders { get; set; } = new();
    [JsonPropertyName("printers")] public HashSet<int> Printers { get; set; } = new();
    [JsonPropertyName("resolving")] public bool Resolving { get; set; }
    [JsonPropertyName("items")] public Dictionary<string, LinkItem> Items { get; set; } = new();
    [JsonPropertyName("categories")] public Dictionary<string, string> Categories { get; set; } = new();
    [JsonPropertyName("traders")] public Dictionary<string, string> Traders { get; set; } = new();
    [JsonPropertyName("crafts")] public List<LinkCraft> Crafts { get; set; } = new();
    [JsonPropertyName("offers")] public List<LinkOffer> Offers { get; set; } = new();
    [JsonPropertyName("quests")] public List<LinkQuest> Quests { get; set; } = new();
    [JsonPropertyName("upgrades")] public List<LinkUpgrade> Upgrades { get; set; } = new();
    [JsonPropertyName("ids")] public List<string> Ids { get; set; } = new();
    [JsonPropertyName("fits")] public Dictionary<int, List<int>> Fits { get; set; } = new();
    [JsonPropertyName("cyl")] public Dictionary<int, int> Cylinders { get; set; } = new();
}

public sealed class English
{
    [JsonPropertyName("version"), JsonPropertyOrder(-1)] public int Version { get; set; }
    [JsonPropertyName("stamp")] public string Stamp { get; set; }
    [JsonPropertyName("same")] public bool Same { get; set; }
    [JsonPropertyName("names")] public Dictionary<string, string> Names { get; set; } = new();
    public static English Read(string json, bool had = false)
    {
        var d = JsonSerializer.Deserialize<English>(json) ?? throw new JsonException("empty answer");
        if (d.Version != LinkData.Now) throw new JsonException($"version {d.Version}");
        if (d.Same) return had ? null : throw new JsonException("nothing in the answer"); d.Names ??= new(); return d;
    }
    public string Of(string id, string name, string brief) => id != null && Names.TryGetValue(id, out var w) && w != null && w != name + "\n" + brief ? w : "";
}

public enum Way { Craft, Offer, Barter, Quest, Upgrade, Fits, Preset }

public sealed class Recipe
{
    public string Preset, BuildId; public Way Way; public int Area = -1; public string Trader, Quest, Called, Lock; public int Level; public double Seconds; public int Limit; public bool Locked;
    public IReadOnlyList<Stack> In = Array.Empty<Stack>(), Out = Array.Empty<Stack>();
}

public sealed class Links
{
    public static readonly HashSet<string> Money = new() { "5449016a4bdc2d6f028b456f", "5696686a4bdc2da3298b456a", "569668774bdc2da2298b4568" };
    public LinkData Data { get; }
    readonly Dictionary<string, List<Recipe>> get = new(), use = new();
    readonly Dictionary<string, List<string>> hosts = new();
    static readonly List<Recipe> none = new(); static readonly List<string> nothing = new();

    public static Links Read(string json, bool had = false)
    {
        var d = JsonSerializer.Deserialize<LinkData>(json) ?? throw new JsonException("empty answer");
        if (d.Version != LinkData.Now) throw new JsonException($"the server part speaks version {d.Version}, this one {LinkData.Now}");
        if (d.Same) return had ? null : throw new JsonException("nothing in the answer"); return new Links(d);
    }

    public Links(LinkData d)
    {
        Data = d;
        foreach (var c in d.Crafts) Add(new Recipe { Way = Way.Craft, Area = c.Area, Level = c.Level, Seconds = c.Seconds, In = c.In, Out = new[] { c.Out }, Lock = c.Quest, Locked = c.Locked });
        foreach (var o in d.Offers) Add(new Recipe { Way = o.In.Count > 0 && o.In.All(s => Money.Contains(s.Id)) ? Way.Offer : Way.Barter, Trader = o.Trader, Level = o.Level, In = o.In, Out = new[] { o.Out }, Lock = o.Quest, Limit = o.Limit });
        foreach (var q in d.Quests) Add(new Recipe { Way = Way.Quest, Quest = q.Id, Called = q.Name, Trader = q.Trader, In = q.In, Out = q.Out });
        foreach (var u in d.Upgrades) Add(new Recipe { Way = Way.Upgrade, Area = u.Area, Level = u.Level, Seconds = u.Seconds, In = u.In });
        foreach (var p in d.Presets)
        {
            var parts=p.Parts.GroupBy(x=>x).Select(x=>new Stack{Id=x.Key,Count=x.Count()}).ToList();
            Add(new Recipe{Way=Way.Preset, Preset=p.Name, BuildId=p.Id, In=parts, Out=new[]{new Stack{Id=p.Root}}});
        }
        foreach (var (host, parts) in d.Fits) foreach (var p in parts) Into(hosts, d.Ids[p], d.Ids[host]);
        foreach (var l in get.Values) Sort(l); foreach (var l in use.Values) Sort(l);
    }
    void Add(Recipe r)
    {
        foreach (var id in r.Out.SelectMany(s => s.Ids()).Distinct()) Into(get, id, r);
        if (r.Way != Way.Offer) foreach (var id in r.In.SelectMany(s => s.Ids()).Distinct()) Into(use, id, r);
    }
    static void Into<T>(Dictionary<string, List<T>> d, string id, T r) { if (string.IsNullOrEmpty(id)) return; if (!d.TryGetValue(id, out var l)) d[id] = l = new(); l.Add(r); }
    static void Sort(List<Recipe> l)
    {
        var sorted = l.OrderBy(r => r.Way).ThenBy(r => r.Lock != null || r.Locked).ThenBy(r => r.Level).ThenBy(r => r.Area).ThenBy(r => r.Trader, StringComparer.Ordinal).ToList();
        l.Clear(); l.AddRange(sorted);
    }
    public IReadOnlyList<Recipe> Get(string id) => id != null && get.TryGetValue(id, out var l) ? l : none;
    public IReadOnlyList<Recipe> Use(string id) => id != null && use.TryGetValue(id, out var l) ? l : none;
    Dictionary<string, int> number;
    public HashSet<string> Linked(string id)
    {
        var all = new HashSet<string>(StringComparer.Ordinal); if (id == null) return all; all.UnionWith(Hosts(id));
        if (number == null) { var n = new Dictionary<string, int>(StringComparer.Ordinal); for (var i = 0; i < Data.Ids.Count; i++) n[Data.Ids[i]] = i; number = n; }
        if (!number.TryGetValue(id, out var at)) return all; if (Data.Fits.TryGetValue(at, out var parts)) foreach (var p in parts) all.Add(Data.Ids[p]);
        if (Data.Cylinders.TryGetValue(at, out var c) && Data.Fits.TryGetValue(c, out var rounds)) foreach (var p in rounds) all.Add(Data.Ids[p]); return all;
    }
    public HashSet<string> Needed(string id) { var all = new HashSet<string>(StringComparer.Ordinal); if (id != null && !Money.Contains(id)) foreach (var r in Use(id)) if (r.Way == Way.Barter) foreach (var o in r.Out) all.Add(o.Id); return all; }
    public IReadOnlyList<string> Hosts(string id) => id != null && hosts.TryGetValue(id, out var l) ? l : nothing;
}
