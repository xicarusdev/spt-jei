// Fills the browser from the running game: the items out of its own table, so that whatever any mod adds is there, and the links
// from the server part.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Comfort.Common;
using EFT;
using EFT.InventoryLogic;
using EFT.UI;
using UnityEngine;

namespace XicarusJei;

static class Data
{
    internal static readonly Browser Browser = new(new Catalog(), new Favorites(Path.Combine(Plugin.Home, "favorites.json")));
    static readonly Asking links = new(
        have => SPTushonka.Common.Http.RequestHandler.PostJsonAsync(
            "/xicarus/jei/links",
            have == null ? "{}" : $"{{\"have\":\"{have}\"}}"),
        () => Time.realtimeSinceStartupAsDouble);
    static readonly Asking<Prices> prices = new(
        have => SPTushonka.Common.Http.RequestHandler.PostJsonAsync(
            "/xicarus/jei/prices",
            have == null ? "{}" : $"{{\"have\":\"{have}\"}}"),
        () => Time.realtimeSinceStartupAsDouble,
        Prices.Read,
        p => p.Data.Stamp);
    static string dear;
    static float again;
    const float Often = 90;
    // the names in English, only asked for when the game speaks another language
    static readonly Asking<English> english = new(
        have => SPTushonka.Common.Http.RequestHandler.PostJsonAsync(
            "/xicarus/jei/english",
            have == null ? "{}" : $"{{\"have\":\"{have}\"}}"),
        () => Time.realtimeSinceStartupAsDouble,
        English.Read,
        e => e.Stamp);
    static string mute;
    static bool foreign;
    // the server is still finding out which mod an item is from: asked again, each time after a longer pause
    static int askedMods;
    static float modsAt;
    static string askedVersion;
    static readonly HashSet<string> reported = new(StringComparer.Ordinal);
    const int Told = 40;
    internal static bool Hidden(string id) => id != null && Browser.Links?.Data.Hidden?.Contains(id) == true;
    internal static bool Unsafe(string id) => Browser.Links?.Data.Unsafe?.Contains(id) == true;
    internal static bool Broken(string id)
        => PresetLibrary.PictureId(id)
            ? PresetLibrary.Picture(id)?.Broken != false
            : Unsafe(id) || Browser.Catalog.Item(id)?.Broken == true;
    internal const string NoGiving = "Giving is off on this server";
    // the server says so in its answer. Without its part nothing is known, then only the stash cannot be used
    internal static bool Gives => Browser.Links?.Data.Giving != false;

    internal static void Report(string why)
    {
        if (reported.Count >= Told || !reported.Add(why))
            return;
        Plugin.L.LogWarning(why);
        if (reported.Count == Told)
            Plugin.L.LogWarning("More of these are not logged");
    }

    static void Reload()
    {
        PresetLibrary.Invalidate();
        Words.Forget();
        Shown.Forget();
        Sharp.Clear();
        Album.Invalidate();
        Controls.Fill?.Clear();
        Browser.CloseMenu();
        sources.Clear();
        sources.Add(items = new ItemSource { Links = links.Good?.Data, English = foreign ? english.Good : null });
        built = false;
        listing.Drop();
    }

    internal static void Reopen()
    {
        PresetLibrary.Ask();
        if (Time.realtimeSinceStartup >= again - Often + 15)
            Ask();
    }

    static readonly List<ISource> sources = new();
    static ItemSource items;
    static string trouble;
    static float next;
    static bool started, built;
    static readonly Waiting waiting = new();
    static string told;
    const string Rouble = "5449016a4bdc2d6f028b456f Name", Bandage = "544fb25a4bdc2dfb738b4567 Name";

    // the server's data may be new. It says "same" when it is not, what is there stays until the answer has come
    internal static void Ask()
    {
        links.Want();
        prices.Want();
        again = Time.realtimeSinceStartup + Often;
    }

    internal static void Tick()
    {
        if (Time.realtimeSinceStartup >= next)
        {
            next = Time.realtimeSinceStartup + 1;
            Watch();
        }

        PresetLibrary.Poll();
        if (items == null)
            return;
        var clock = Plugin.Clock;
        // the prices change while the server runs: asked for again now and then as long as somebody looks
        if (Panel.Showing && Time.realtimeSinceStartup >= again)
            Ask();
        if (prices.Tick())
        {
            dear = null;
            Browser.Prices = prices.Good;
            Plugin.L.LogInfo($"prices: {prices.Good.Data.Items.Count} items");
        }
        else if (prices.Trouble != dear)
        {
            dear = prices.Trouble;
            if (dear != null)
                Plugin.L.LogWarning($"prices: {dear}");
        }

        if (english.Tick())
        {
            if (foreign)
                Reload();
            Plugin.L.LogInfo($"English names: {english.Good.Names.Count}");
        }
        else if (english.Trouble != mute)
        {
            mute = english.Trouble;
            if (mute != null)
                Plugin.L.LogWarning($"English names: {mute}");
        }

        if (links.Good?.Data.Resolving == true && askedMods < 6 && links.Settled && Time.realtimeSinceStartup >= modsAt)
        {
            modsAt = Time.realtimeSinceStartup + (5 << askedMods);
            if (askedMods++ > 0)
                links.Want();
        }

        if (links.Tick())
        {
            var linksL = links.Good;
            Browser.Links = linksL;
            trouble = null;
            Browser.NoServer = false;
            Files.All?.SetMarks(linksL.Data.BundleMarks);
            // Recreate the enumerator even on replacements with an unchanged item count.
            if (askedVersion != linksL.Data.Revision)
            {
                askedVersion = linksL.Data.Revision;
                Files.Refresh();
            }

            Reload();
            Plugin.L.LogInfo($"links: {linksL.Data.Crafts.Count} crafts, {linksL.Data.Offers.Count} offers, {linksL.Data.Quests.Count} quests, {linksL.Data.Upgrades.Count} upgrades, {linksL.Data.Fits.Count} hosts");
        }
        else if (links.Trouble != trouble)
        {
            trouble = links.Trouble;
            Browser.NoServer = trouble != null && links.Good == null;
            if (trouble != null)
                Plugin.L.LogWarning($"links: {trouble}. {(links.Good == null ? "Is the server part installed?" : "The last ones stay")}");
        }

        Plugin.Time("data/answers", clock);
        // without the links it is not known which items the game itself has in no price book, so the list waits for the first
        // answer. A fault, or none for some seconds: everything is listed, and made anew when they come after all
        if (built || Panel.Busy || links.Hopes(8) || !Files.Ready())
            return;
        var left = Runner.Share(Plugin.Budget.Value);
        foreach (var source in sources)
            if (!source.Load(left, null))
                return;
        // in slices as well, so that a very long list never holds up one frame
        if (!listing.Busy)
            listing.Begin(Listing());
        if (listing.Step(left, int.MaxValue))
            built = true;
    }

    // the game has other data or another language than what the list was made from: made anew, the old list stays until then
    static void Watch()
    {
        if (!Singleton<ItemFactory>.Instantiated || Singleton<ItemFactory>.Instance.ItemTemplates is not { Count: > 1000 } all)
            return;
        var rouble = Words.Plain(Rouble);
        if (rouble == Rouble)
            return; // the words of the chosen language are not there yet
        var now = $"{Singleton<ItemFactory>.Instance.Pointer} {Singleton<ItemFactory>.Instance._itemPresets?.Pointer} {Singleton<ItemFactory>.Instance._itemPresets?.Count} {all.Pointer} {all.Count} {Plugin.Everything.Value} {rouble} {Words.Plain(Bandage)}";
        Start();
        if (!waiting.Go(now, Builds.There, Panel.Showing))
        {
            if (waiting.Waits(now) && told != now)
            {
                told = now;
                Plugin.L.LogInfo("the list waits for the game's standard builds, they come when a character is chosen");
            }

            return;
        }

        foreign = rouble != "Roubles" || Words.Plain(Bandage) != "Aseptic bandage";
        if (foreign)
            english.Want();
        Reload();
        Ask();
    }

    static void Start()
    {
        if (started)
            return;
        started = true;
        Browser.Word = Words.Of;
        Browser.Clock = () => Time.realtimeSinceStartupAsDouble;
        Browser.Sound = Panel.Sound;
        Browser.Inspect = Inspector.Open;
        Browser.Actions.Add(new GiveAction());
        Browser.SetGiving(Plugin.ClickGives.Value);
        Browser.GivingChanged = on => Plugin.ClickGives.Value = on;
        Browser.Say = (ok, text) =>
        {
            if (ok)
                EFT.Communications.NotificationManager.DisplayMessageNotification(text);
            else
                EFT.Communications.NotificationManager.DisplayWarningNotification(text);
        };
        Browser.Cheats = Controls.AnyGiving;
        if (Browser.Favorites.Trouble != null)
            Plugin.L.LogWarning("favorites: " + Browser.Favorites.Trouble);
    }

    // What is done once for every item: where it comes from, what is wrong with it, what the log says. A few hundred at a time.
    static readonly Slices listing = new();
    const int Some = 256;
    static IEnumerator<int> Listing()
    {
        var all = new List<Entry>();
        foreach (var s in sources)
            s.Load(() => true, all);
        var n = 0;
        yield return 0;
        var kinds = new Dictionary<string, ItemFact>(items.Facts.Count);
        foreach (var f in items.Facts)
        {
            kinds.TryAdd(f.Id, f);
            if (++n % Some == 0)
                yield return 0;
        }

        var visible = new HashSet<string>(all.Count);
        var broken = new Dictionary<string, int>();
        var lost = new List<string>();
        int without = 0, modded = 0;
        foreach (var e in all)
        {
            e.PresetNames = "";
            visible.Add(e.Id); // a build has a tile of its own, its name does not find the plain weapon
            if (!string.IsNullOrEmpty(e.Mod))
            {
                modded++;
                if (e.Broken)
                    broken[e.Mod] = broken.GetValueOrDefault(e.Mod) + 1;
            }

            if (e.Broken)
            {
                without++;
                if (lost.Count < 8)
                    lost.Add(e.Id + " " + e.Short);
            }

            if (++n % Some == 0)
                yield return 0;
        }

        if (Browser.Links?.Data is { } data)
        {
            var counts = new Dictionary<string, (int found, int shown)>();
            foreach (var pair in data.Items)
            {
                if (++n % Some == 0)
                    yield return 0;
                int index = pair.Value?.Mod ?? -1;
                if (index < 0 || index >= data.Mods.Count)
                    continue;
                var name = data.Mods[index];
                var(found, shown) = counts.GetValueOrDefault(name);
                if (visible.Contains(pair.Key))
                    shown++;
                else
                {
                    string why = !kinds.TryGetValue(pair.Key, out var fact)
                        ? "missing on client"
                        : fact.Quest
                            ? "quest-only"
                            : fact.Up.Any(p => Items.Never.Contains(p)) ? "internal container" : "invalid template";
                    Report($"Skipped {name} {pair.Key} ({why})");
                }

                counts[name] = (found + 1, shown);
            }

            foreach (var name in broken.Keys)
                counts.TryAdd(name, default);
            foreach (var(name, (found, shown))in counts)
                Plugin.L.LogInfo($"Catalog {name}: {shown} shown of {found}, {broken.GetValueOrDefault(name)} lookup only, {found - shown} excluded or unavailable on client");
        }

        yield return 0;
        PresetLibrary.Bind(all, kinds);
        Plugin.L.LogInfo($"{all.Count} items of {items.Facts.Count}, {modded} from mods, {(Browser.Links == null ? "no links" : "with links")}, {items.Read.Gaps} with empty fields, bound in {listing.Frames} frames");
        if (without > 0)
            Plugin.L.LogInfo($"{without} without a model file, only to look up: {string.Join(", ", lost)}");
        foreach (var line in items.Read.Lines())
            Report(line);
    }
}

sealed class ItemSource : ISource
{
    public string Kind => "item";

    internal LinkData Links;
    internal English English;
    internal readonly List<ItemFact> Facts = new();
    internal readonly Reading Read = new();
    List<ItemTemplate> all;
    IEnumerator<ItemTemplate> table;
    int at;
    IEnumerator<Entry> making;
    readonly List<Entry> done = new();
    bool whole;

    List<ItemTemplate> found;
    static IEnumerator<ItemTemplate> Table()
    {
        foreach (var kv in Singleton<ItemFactory>.Instance.ItemTemplates)
            yield return kv.Value;
    }

    public bool Load(Func<bool> timeLeft, List<Entry> into)
    {
        if (all == null)
        {
            table ??= Table();
            found ??= new();
            try
            {
                do
                {
                    if (!table.MoveNext())
                    {
                        all = found;
                        break;
                    }

                    if (table.Current != null)
                        found.Add(table.Current);
                }
                while (timeLeft());
            }
            catch
            {
                table = null;
                found = null;
                throw;
            } // the game has changed its table meanwhile: from the beginning

            return false;
        }

        for (; at < all.Count; at++)
        {
            if (!timeLeft())
                return false;
            try
            {
                var itemTemplate = all[at];
                if (itemTemplate._type == NodeType.Item && Read.Read(new Template(itemTemplate))is { } itemFact)
                    Facts.Add(itemFact);
            }
            catch (Exception error)
            {
                Runner.Trouble("item number " + at, Reading.Short(error));
            }
        }

        making ??= Items.Each(Facts, Links, Words.Plain, Plugin.Everything.Value, Runner.Trouble).GetEnumerator();
        while (!whole)
        {
            if (!timeLeft())
                return false;
            if (!making.MoveNext())
                whole = true;
            else if (making.Current is { } entry)
            {
                if (English != null)
                    entry.Other = English.Of(entry.Id, entry.Name, entry.Short);
                entry.Warm();
                done.Add(entry);
            }
        }

        into?.AddRange(done);
        return true;
    }

    sealed class Template : ITemplate
    {
        readonly ItemTemplate t;
        internal Template(ItemTemplate t) => this.t = t;
        public string Id => t._id.ToString();
        public string Name => Words.Plain(Id + " Name");
        public string Short => Words.Plain(Id + " ShortName");
        public string Inner => t._name;

        public IEnumerable<string> Up
        {
            get
            {
                var n = 0;
                for (var p = t.Parent; p != null && n < 12; p = p.Parent, n++)
                    yield return p._id.ToString();
            }
        }

        public int Wide => t.Width;
        public int High => t.Height;
        public float Weight => t.Weight;
        public bool Quest => t.QuestItem;
        public bool Model => !string.IsNullOrEmpty(t.Prefab?.path);
        public bool Loads => t.Prefab?.path is not { Length: > 0 } path || Files.Has(path);
        public bool CanSell => t.CanSellOnRagfair;

        public uint Tint
        {
            get
            {
                Color32 c = JsonType.TaxonomyColorExtension.ToColor(t.BackgroundColor);
                return (uint)(c.r << 16 | c.g << 8 | c.b);
            }
        }

        public object Build => Data.Unsafe(Id) ? null : Singleton<ItemFactory>.Instance.GetPresetItem(Id);

        public (int wide, int high) SizeOf(object build)
        {
            var intVec2 = ((Item)build).CalculateCellSize();
            return (intVec2.X, intVec2.Y);
        }

        public float WeightOf(object build) => ((Item)build).TotalWeight;
        public string[] PartsOf(object build) => GiveGame.Parts((Item)build).Select(p => p.TemplateId.ToString()).ToArray();
    }
}

// the game's standard builds. In 5.0.0 this table is null until a character is chosen: TarkovApplication.PrepareGameJob then
// makes a new ItemFactory and GlobalsDataLoader.Apply fills it
static class Builds
{
    static ItemFactory Factory => Singleton<ItemFactory>.Instance;

    internal static bool There()
    {
        if (Factory._itemPresets is not { Count: > 0 } all)
            return false;
        var n = 0;
        foreach (var pair in all)
        {
            if (!Data.Unsafe(pair.Key.ToString()) && !string.IsNullOrEmpty(pair.Key.ToString()))
                return true;
            if (++n >= 100)
                break;
        }

        return false;
    }

    // the standard build, or the bare item when the game has none it can copy
    internal static Item Of(string id)
    {
        if (Data.Broken(id))
            throw new InvalidOperationException("Lookup only");
        try
        {
            if (Factory.GetPresetItem(id)is { } whole && whole.TemplateId.ToString() == id)
                return whole;
            Runner.Trouble("build " + id, Reading.Builds + " is empty");
        }
        catch (Exception error)
        {
            Runner.Trouble("build " + id, $"{Reading.Builds} is empty ({Reading.Short(error)})");
        }

        return Bare(id);
    }

    internal static Item Bare(string id)
        => Factory.CreateItem(MongoID.Generate(false).ToString(), id, null) ?? throw new Exception("This item does not exist");
}

// the game's own words for ids
static class Words
{
    static readonly Dictionary<string, string> known = new();
    internal static void Forget() => known.Clear();
    internal static string Plain(string key) => LocalizationExtensions.Localized(key, (string)null);
    internal static string Of(string what)
    {
        if (known.TryGetValue(what, out var word))
            return word;
        var i = what.IndexOf(':');
        var id = what[(i + 1)..];
        if (what[..i] is "ask" or "text")
        {
            word = Plain(id);
            return known[what] = word == null || word.Trim() == id ? "" : word;
        }

        var key = what[..i] switch
        {
            "quest" => id + " name",
            "trader" => id + " Nickname",
            "area" => $"hideout_area_{id}_name",
            _ => id + " Name"
        };
        word = Plain(key);
        if (string.IsNullOrEmpty(word) || word == key)
            word = what[..i] == "trader" && Data.Browser.Links?.Data.Traders.TryGetValue(id, out var name) == true
                ? name
                : what[..i] == "quest" ? "" : id;
        return known[what] = word;
    }
}
