// From what the game knows about an item, and what the server adds, to an entry of the list. Which items are shown and under
// which button is decided here.
using System;
using System.Collections.Generic;
using System.Linq;

namespace XicarusJei;

// what the running game knows about one item. Up: the classes above it, nearest first
public sealed class ItemFact
{
    public string Id, Name, Short;
    public string[] Up;
    public int Wide, High;
    public float Weight;
    public bool Quest, Model, Broken, CanSell = true;
    public uint Tint = 0x1D1D1D;
    public string[] Parts;
}

public static class Items
{
    // a button on the left: name, drawing, the classes it stands for. An item belongs to the one with the nearest class above
    // it, else to barter
    public static readonly (string id, string icon, string name, string[] classes)[] Kinds =
    {
        ("gun", "gun", "Weapons", new[] { "5422acb9af1c889c16000029", "5447e1d04bdc2dff2f8b4567" }),
        ("part", "part", "Weapon parts", new[] { "5448fe124bdc2da5018b4567" }),
        ("mag", "mag", "Magazines", new[] { "5448bc234bdc2d3c308b4569" }),
        ("round", "round", "Ammo", new[] { "5485a8684bdc2da71d8b4567", "543be5cb4bdc2deb348b4568" }),
        ("nade", "nade", "Grenades", new[] { "543be6564bdc2df4348b4568" }),
        ("gear", "gear", "Gear", new[] { "543be5f84bdc2dd4348b456a", "644120aa86ffbe10ee032b6f" }),
        (
            "case",
            "case",
            "Containers",
            new[] { "5795f317245977243854e041", "5671435f4bdc2d96058b4569", "5448bf274bdc2dfc2f8b456a" }),
        ("med", "med", "Meds", new[] { "543be5664bdc2dd4348b4569" }),
        ("food", "food", "Food", new[] { "543be6674bdc2df1348b4569" }),
        ("box", "box", "Barter and other", Array.Empty<string>()),
        ("key", "key", "Keys", new[] { "543be5e94bdc2df1348b4568" }),
        ("info", "info", "Info", new[] { "5448ecbe4bdc2d60728b4568", "567849dd4bdc2d150f8b456e" }),
    };
    public static string IconOf(string group)
    {
        foreach (var k in Kinds)
            if (k.id == group)
                return k.icon;
        return "box";
    }

    // no things to own: stash, pockets, whole inventories, world containers, mounted guns, sorting table, areas, sewn in armor
    public static readonly string[] Never =
    {
        "566abbb64bdc2d144c8b457d",
        "557596e64bdc2dc2118b4571",
        "55d720f24bdc2d88028b456d",
        "566965d44bdc2d814c8b4571",
        "567583764bdc2d98058b456e",
        "6050cac987d3f925bf016837",
        "63da6da4784a55176c018dba",
        "65649eb40bf0ed77b8044453"
    };

    public static bool Usable(ItemFact f)
        => !f.Quest && f.Model && Named(f.Name, f.Id) && !(f.Up ?? Array.Empty<string>()).Any(u => Array.IndexOf(Never, u) >= 0);
    static bool Named(string name, string id)
        => !string.IsNullOrWhiteSpace(name)
            && !name.StartsWith(id, StringComparison.Ordinal)
            && !name.StartsWith("!!!", StringComparison.Ordinal);

    // what belongs to the game but is in no price book (leftovers, bosses' things) is only listed with everything; what a mod
    // brings always is
    public static List<Entry> List(
        IEnumerable<ItemFact> facts,
        LinkData links,
        Func<string, string> word,
        bool everything,
        Action<string, Exception> trouble = null) => Each(facts, links, word, everything, trouble).Where(e => e != null).ToList();
    // the same one by one, null for what is not listed: whoever has little time in a frame stops in between
    internal static IEnumerable<Entry> Each(
        IEnumerable<ItemFact> facts,
        LinkData links,
        Func<string, string> word,
        bool everything,
        Action<string, Exception> trouble = null)
    {
        var paths = new Dictionary<string, string>();
        var presets = links?.Presets?.Where(p => p?.Root != null).GroupBy(p => p.Root).ToDictionary(
            g => g.Key,
            g => string.Join("\n", g.Select(p => p.Name).Distinct()));
        foreach (var f in facts)
        {
            Entry made = null;
            try
            {
                made = One(f);
            }
            catch (Exception e)
            {
                trouble?.Invoke("item " + f?.Id, e);
            }

            yield return made;
        } // one bad item costs only itself

        Entry One(ItemFact f)
        {
            if (f == null || string.IsNullOrWhiteSpace(f.Id) || f.Up == null)
                throw new FormatException("Incomplete item record");
            if (f.Quest || links?.Hidden?.Contains(f.Id) == true)
                return null;
            var parents = f.Up ?? Array.Empty<string>();
            if (parents.Any(p => Array.IndexOf(Never, p) >= 0))
                return null;
            LinkItem known = null;
            links?.Items.TryGetValue(f.Id, out known);
            var mod = known is { Mod: >= 0 } && known.Mod < links.Mods.Count ? links.Mods[known.Mod] : "";
            if (known == null && links?.Indexed == true)
                mod = "Client mod";
            if (string.IsNullOrEmpty(mod) && (!Usable(f) || f.Broken || links != null && !everything && known?.Category == null))
                return null;
            bool broken = f.Broken || !f.Model || links?.Unsafe?.Contains(f.Id) == true;
            string title = Named(f.Name, f.Id) ? f.Name : Named(f.Short, f.Id) ? f.Short : "Item " + f.Id;
            var kind = parents.Select(u => Array.FindIndex(Kinds, k => Array.IndexOf(k.classes, u) >= 0)).FirstOrDefault(
                k => k >= 0,
                Array.FindIndex(Kinds, k => k.classes.Length == 0));
            return new Entry
            {
                Id = f.Id,
                Up = parents,
                Name = title,
                Short = Named(f.Short, f.Id) ? f.Short : title,
                PresetNames = presets?.GetValueOrDefault(f.Id) ?? "",
                Group = Kinds[kind].id,
                Order = kind,
                Wide = f.Wide,
                High = f.High,
                Weight = f.Weight,
                Mod = mod,
                Tint = f.Tint,
                Broken = broken,
                CanSell = f.CanSell,
                Parts = f.Parts,
                Price = known?.Price ?? 0,
                Category = Path(known?.Category) ?? Kinds[kind].name
            };
        }

        string Path(string id)
        {
            if (string.IsNullOrEmpty(id) || links == null)
                return null;
            if (paths.TryGetValue(id, out var text))
                return text;
            var up = new List<string>();
            var at = id;
            var seen = new HashSet<string>();
            for (var n = 0; n < 32 && !string.IsNullOrEmpty(at) && seen.Add(at); n++)
            {
                string wordW;
                try
                {
                    wordW = word(at);
                }
                catch
                {
                    wordW = null;
                }

                if (!string.IsNullOrEmpty(wordW) && wordW != at)
                    up.Insert(0, wordW);
                else if (at.Length < 24)
                    up.Insert(0, at);
                links.Categories.TryGetValue(at, out at);
            }

            return paths[id] = up.Count > 0 ? string.Join(" / ", up) : null;
        }
    }

    public static List<Browser.Group> Groups(Browser b)
    {
        var groupValues = new List<Browser.Group>
        {
            new()
            {
                Id = "",
                Icon = "grid",
                Name = "All"
            }
        };
        foreach (var k in Kinds)
            if (b.Catalog.All.Any(e => e.Group == k.id))
            {
                var id = k.id;
                groupValues.Add(new() { Id = id, Icon = k.icon, Name = k.name, Has = e => e.Group == id });
            }

        if (b.Catalog.All.Any(b.Printed))
            groupValues.Add(new() { Id = "print", Icon = "printer", Name = "3D printed", Has = b.Printed });
        return groupValues;
    }
}
