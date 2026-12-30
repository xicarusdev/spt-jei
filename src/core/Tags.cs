#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;

namespace XicarusJei;

public sealed class SearchData { public Links Links; public IReadOnlyDictionary<string, string[]> Traders; }

public sealed class Pick { public string Show; public int Count; public string Text; }

internal sealed class Label
{
    internal int Number, Count; internal ulong Set; internal string Name; internal readonly List<string> Keys = new();
    internal readonly List<string> Starts = new(); internal readonly List<string> Spoken = new(); internal string Letters = "";
    internal bool Is(string k) => Keys.Contains(k);
    internal bool Begins(string k) { foreach (var s in Starts) if (s.StartsWith(k, StringComparison.Ordinal)) return true; return false; }
    internal bool Has(string k) { foreach (var s in Keys) if (s.Contains(k, StringComparison.Ordinal)) return true; return false; }
    internal void Add(string name, bool parts)
    {
        var words = Tags.Split(name); if (words.Count == 0) return; var whole = string.Concat(words); if (!Keys.Contains(whole)) Keys.Add(whole);
        for (var i = 0; i < (parts ? words.Count : 1); i++) { var s = string.Concat(words.Skip(i)); if (!Starts.Contains(s)) Starts.Add(s); }
        if (words.Count > 1) Spoken.Add(" " + string.Join(' ', words));
    }
}

internal sealed class Row { internal string Plain, Tight, Category, Letters, Id; internal bool[] Begins; internal int[] Tags, Words; internal int Mod, Brief; }

internal static class Tags
{
    static readonly (string name, string more, string classes)[] kinds =
    {
        ("weapon", "weapons gun guns firearm firearms", "5422acb9af1c889c16000029"),
        ("ammo", "round rounds bullet bullets cartridge cartridges", "5485a8684bdc2da71d8b4567 543be5cb4bdc2deb348b4568"),
        ("mag", "mags magazine magazines clip", "5448bc234bdc2d3c308b4569"),
        ("suppressor", "suppressors silencer silencers can cans muffler", "550aa4cd4bdc2dd8348b456c"),
        ("scope", "scopes magnified", "55818add4bdc2d5b648b456f 55818ae44bdc2dde698b456c 55818aeb4bdc2ddc698b456a"),
        ("armor", "armour vest vests bodyarmor bodyarmour", "5448e54d4bdc2dcc718b4568 6ae864769f8be12373086334"),
        ("helmet", "helmets helm", "6ae86466726040b858086332"),
        ("med", "meds medical medicine heal", "543be5664bdc2dd4348b4569"),
        ("food", "foods provisions", "543be6674bdc2df1348b4569"),
        ("key", "keys", "543be5e94bdc2df1348b4568"),
        ("barter", "barteritem barteritems loot junk", "5448eb774bdc2d0a728b4567"),
        ("part", "parts mod mods attachment attachments", "5448fe124bdc2da5018b4567"),
        ("rifle", "rifles", "5447b5f14bdc2d61278b4567 5447b5fc4bdc2d87278b4567 5447b6194bdc2d67278b4567 5447b6254bdc2dc3278b4568"),
        ("assaultrifle", "assaultrifles assault ar", "5447b5f14bdc2d61278b4567"),
        ("carbine", "carbines assaultcarbine assaultcarbines", "5447b5fc4bdc2d87278b4567"),
        ("smg", "smgs submachinegun submachineguns pdw", "5447b5e04bdc2d62278b4567"),
        ("sniper", "snipers sniperrifle sniperrifles bolt boltaction", "5447b6254bdc2dc3278b4568"),
        ("dmr", "marksman marksmanrifle marksmanrifles", "5447b6194bdc2d67278b4567"),
        ("shotgun", "shotguns", "5447b6094bdc2dc3278b4567 6ae8645fe91febd4b008632a"),
        ("pistol", "pistols handgun handguns sidearm", "5447b5cf4bdc2d65278b4567 6ae8645f4c3cc7e32e086329"),
        ("revolver", "revolvers", "617f1ef5e8b54b0998387733"),
        ("lmg", "lmgs mg machinegun machineguns saw", "5447bed64bdc2d97278b4568"),
        ("launcher", "launchers gl grenadelauncher grenadelaunchers", "5447bedf4bdc2d87278b4568 55818b014bdc2ddc698b456b 6ae86460737688abd408632b 67446d4f04141c10630604e7"),
        ("melee", "knife knives", "5447e1d04bdc2dff2f8b4567"),
        ("muzzle", "muzzles muzzledevice brake brakes compensator compensators flashhider flashhiders", "5448fe394bdc2d0d028b456c"),
        ("sight", "sights optic optics", "5448fe7a4bdc2d6f028b456b"),
        ("reddot", "reddots reflex reflexsight holo holographic collimator", "55818ad54bdc2ddc698b4569 55818acf4bdc2dde698b456b"),
        ("ironsight", "ironsights irons iron", "55818ac54bdc2d5b648b456e"),
        ("nightvision", "nvg nvgs nv nods", "5a2c3a9486f774688b05e574"),
        ("thermal", "thermals", "5d21f59b6dbe99052b54ef83"),
        ("stock", "stocks buttstock", "55818a594bdc2db9688b456a"),
        ("pistolgrip", "pistolgrips grip grips", "55818a684bdc2ddd698b456d"),
        ("foregrip", "foregrips grip grips vgrip", "55818af64bdc2d5b648b4570"),
        ("handguard", "handguards forend", "55818a104bdc2db9688b4569"),
        ("barrel", "barrels", "555ef6e44bdc2de9068b457e"),
        ("receiver", "receivers upper uppers slide slides dustcover", "55818a304bdc2db5418b457d"),
        ("charginghandle", "charginghandles charge ch", "55818a6f4bdc2db9688b456b"),
        ("gasblock", "gasblocks gastube gastubes gas", "56ea9461d2720b67698b456f"),
        ("mount", "mounts rail rails", "55818b224bdc2dde698b456f"),
        ("tactical", "light lights flashlight flashlights laser lasers", "55818b084bdc2d5b648b4571 55818b0e4bdc2dde698b456e 55818b164bdc2ddc698b456c"),
        ("bipod", "bipods", "55818afb4bdc2dde698b456d"),
        ("auxiliary", "aux", "5a74651486f7744e73386dd1"),
        ("ammobox", "ammoboxes ammopack ammopacks", "543be5cb4bdc2deb348b4568"),
        ("grenade", "grenades nade nades throwable throwables", "543be6564bdc2df4348b4568"),
        ("gear", "equipment", "543be5f84bdc2dd4348b456a 644120aa86ffbe10ee032b6f"),
        ("plate", "plates armorplate armorplates", "644120aa86ffbe10ee032b6f"),
        ("rig", "rigs chestrig chestrigs tacticalrig", "5448e5284bdc2dcb718b4567"),
        ("backpack", "backpacks bag bags", "5448e53e4bdc2d60728b4567"),
        ("headwear", "hat hats cap caps", "5a341c4086f77401f2541505"),
        ("headset", "headsets headphone headphones earpro", "5645bcb74bdc2ded0b8b4578"),
        ("mask", "masks facecover facecovers", "5a341c4686f77469e155819e"),
        ("glasses", "eyewear visor visors", "5448e5724bdc2ddf718b4568"),
        ("armband", "armbands", "5b3f15d486f77432d0509248"),
        ("container", "containers case cases", "5795f317245977243854e041 5671435f4bdc2d96058b4569 5448bf274bdc2dfc2f8b456a"),
        ("secure", "securecontainer securecontainers", "5448bf274bdc2dfc2f8b456a"),
        ("medkit", "medkits ifak firstaid", "5448f39d4bdc2d0a728b4568"),
        ("stim", "stims stimulant stimulants stimulator injector injectors syringe", "5448f3a64bdc2d60728b456a"),
        ("painkiller", "painkillers drug drugs pills", "5448f3a14bdc2d27728b4569"),
        ("bandage", "bandages tourniquet splint surgery injury", "5448f3ac4bdc2dce718b4569"),
        ("drink", "drinks", "5448e8d64bdc2dce718b4568"),
        ("electronics", "electronic", "57864a66245977548f04a81f"),
        ("tool", "tools", "57864bb7245977548b3b66c2"),
        ("building", "buildingmaterial buildingmaterials", "57864ada245977548638de91"),
        ("household", "householdgoods", "57864c322459775490116fbf"),
        ("valuable", "valuables jewelry", "57864a3d24597754843f8721"),
        ("medsupplies", "medicalsupplies", "57864c8c245977548867e7f1"),
        ("fuel", "", "5d650c3e815116009f6201d2"),
        ("battery", "batteries", "57864ee62459775490116fc1"),
        ("dogtag", "dogtags", "6aa0113024680d57d406b661"),
        ("keycard", "keycards card cards", "5c164d2286f774194c5e69fa"),
        ("info", "intel", "5448ecbe4bdc2d60728b4568"),
        ("map", "maps", "567849dd4bdc2d150f8b456e"),
        ("money", "currency cash", "543be5dd4bdc2deb348b4569"),
        ("special", "specialequipment", "5447e0e74bdc2d3c308b4567"),
        ("repair", "repairkit repairkits", "616eb7aea207f41933308f46"),
    };
    const string Headwear = "5a341c4086f77401f2541505", Bolt = "5447b6254bdc2dc3278b4568", Bare = "Caliber";
    static readonly Dictionary<string, string> calibers = new(StringComparer.OrdinalIgnoreCase)
    {
        ["545x39"] = "5.45x39 545", ["556x45NATO"] = "5.56x45 556 556nato 223", ["762x39"] = "7.62x39 762", ["762x51"] = "7.62x51 762 762nato 308", ["762x54R"] = "7.62x54R 762x54 762",
        ["762x35"] = "300blk 300 300blackout 762x35", ["762x25TT"] = "7.62x25 762 762tt", ["9x19PARA"] = "9x19 9mm 9mmpara", ["9x18PM"] = "9x18 9mm 9mmpm", ["9x18PMM"] = "9x18 9mm 9mmpm", ["9x21"] = "9x21 9mm",
        ["9x33R"] = "357 9x33 9x33r 357magnum 357mag", ["1143x23ACP"] = "45acp 45 1143x23", ["46x30"] = "4.6x30 46", ["57x28"] = "5.7x28 57", ["366TKM"] = "366 366tkm", ["127x55"] = "12.7x55 127", ["127x33"] = "50ae 50 127x33",
        ["127x99"] = "50bmg 50 127x99", ["127x108"] = "12.7x108", ["86x70"] = "338lm 338 338lapua 86x70", ["93x64"] = "9.3x64 93", ["68x51"] = "6.8x51 68 277", ["58x42"] = "5.8x42 58", ["12g"] = "12ga 12g 12gauge", ["20g"] = "20ga 20g 20gauge",
        ["22LR"] = "22lr 22", ["23x75"] = "23x75 23mm", ["40x46"] = "40x46 40mm", ["40mmRU"] = "40mmRU 40mm vog", ["30x29"] = "30x29 30mm", ["26x75"] = "26x75 flare flares",
    };
    internal static readonly string[] Game = { "Tarkov", "vanilla", "escape from tarkov", "eft", "bsg", "game" };

    internal static List<string> Split(string s)
    {
        var l = new List<string>(); var f = Text.Fold(s); var from = -1;
        for (var i = 0; i <= f.Length; i++) { var on = i < f.Length && char.IsLetterOrDigit(f[i]); if (on && from < 0) from = i; else if (!on && from >= 0) { l.Add(f[from..i]); from = -1; } }
        return l;
    }
    static string Apart(string s)
    {
        var b = new System.Text.StringBuilder(); s ??= "";
        for (var i = 0; i < s.Length; i++) { if (i > 0 && char.IsUpper(s[i]) && (char.IsLower(s[i - 1]) || i + 1 < s.Length && char.IsUpper(s[i - 1]) && char.IsLower(s[i + 1]))) b.Append(' '); b.Append(s[i]); }
        return b.ToString();
    }
    internal static string Letters(IEnumerable<string> words) => string.Concat(words.Select(w => w[0]));
    internal static void Name(Label to, string name, string folder)
    {
        to.Name = name; to.Add(name, true); var l = Letters(Split(Apart(name))); if (l.Length > 1) to.Letters = l + "\n";
        if (string.IsNullOrEmpty(folder)) return; to.Add(folder, true); to.Add(Apart(folder), true); l = Letters(Split(Apart(folder))); if (l.Length > 1) to.Letters += l + "\n";
    }

    internal sealed class Maker
    {
        readonly List<Label> all; readonly Dictionary<string, List<Label>> byKey = new(), byClass = new(); readonly LinkData data; readonly SearchData from; int number;
        readonly Dictionary<string, Label> named = new(), segments = new(), traders = new();
        internal Maker(List<Label> to, SearchData from)
        {
            all = to; this.from = from; data = from?.Links?.Data;
            foreach (var (name, more, classes) in kinds) { var l = Of(name, more); foreach (var c in classes.Split(' ')) { if (!byClass.TryGetValue(c, out var at)) byClass[c] = at = new(); at.Add(l); } }
        }
        Label Of(string name, string more = "", params string[] spaced)
        {
            if (named.TryGetValue(name, out var l)) return l; named[name] = l = new Label { Number = all.Count, Name = name }; all.Add(l);
            foreach (var k in (name + " " + more).Split(' ', StringSplitOptions.RemoveEmptyEntries)) Key(l, k); foreach (var k in spaced) l.Add(k, false); return l;
        }
        void Key(Label l, string word) { l.Add(word, false); var k = Text.Tight(word); if (!byKey.TryGetValue(k, out var at)) byKey[k] = at = new(); if (!at.Contains(l)) at.Add(l); }
        Label Spoken(Dictionary<string, Label> known, string id, params string[] names)
        {
            if (known.TryGetValue(id, out var l)) return l; var first = names.FirstOrDefault(n => Text.Tight(n).Length > 0); if (first == null) return known[id] = null;
            if (byKey.TryGetValue(Text.Tight(first), out var same) && same.Count == 1) l = same[0]; else { l = new Label { Number = all.Count, Name = string.Join(' ', Text.Fold(first).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Where(x => x.Any(char.IsLetterOrDigit))) }; all.Add(l); }
            foreach (var n in names) if (Text.Tight(n).Length > 0) { Key(l, n); l.Add(n, true); } return known[id] = l;
        }
        static bool Printer(LinkData d, int area) => d.Printers?.Contains(area) == true;
        internal int[] Of(Entry e, Entry whole)
        {
            var set = new HashSet<int>(); void Put(Label l) { if (l != null) set.Add(l.Number); }
            foreach (var u in whole.Up ?? Array.Empty<string>()) if (byClass.TryGetValue(u, out var l)) foreach (var t in l) Put(t);
            foreach (var part in e.Category.Split(" / ", StringSplitOptions.RemoveEmptyEntries)) Put(Spoken(segments, part, part));
            if (e.Wide > 0 && e.High > 0) { int a = Math.Min(e.Wide, e.High), b = Math.Max(e.Wide, e.High); Put(Of($"{a}x{b}", $"{b}x{a}")); }
            if (e.BuildId != null) Put(e.OwnBuild ? Of("mybuild", "mybuilds build builds") : Of("preset", "presets"));
            LinkItem known = null; data?.Items.TryGetValue(e.Id, out known);
            if (known != null)
            {
                if (known.Armor is { } ac) { Put(Of("class" + ac, $"lvl{ac} level{ac} armor{ac} ac{ac}", $"class {ac}", $"level {ac}")); if (Array.IndexOf(whole.Up ?? Array.Empty<string>(), Headwear) >= 0) Put(Of("helmet")); }
                if (!string.IsNullOrEmpty(known.Caliber))
                {
                    var c = known.Caliber.StartsWith(Bare, StringComparison.OrdinalIgnoreCase) ? known.Caliber[Bare.Length..] : known.Caliber;
                    if (calibers.TryGetValue(c, out var says)) { var at = says.IndexOf(' '); Put(at < 0 ? Of(says) : Of(says[..at], says[(at + 1)..])); }
                    else if (Text.Tight(c) is { Length: > 0 } raw) { var digits = new string(raw.TakeWhile(char.IsDigit).ToArray()); Put(Of(raw, digits.Length is > 1 and < 5 ? digits : "")); }
                }
                if (known.Fire is { Length: > 0 } fire) { bool auto = fire.Contains("fullauto"), burst = fire.Contains("burst"); if (auto) Put(Of("auto", "fullauto automatic")); if (burst) Put(Of("burst")); if (!auto && !burst && Array.IndexOf(whole.Up ?? Array.Empty<string>(), Bolt) < 0) Put(Of("semi", "semiauto single")); }
            }
            if (from?.Links is { } links)
            {
                foreach (var r in links.Get(e.BuildId == null ? e.Id : null))
                {
                    if (r.Way == Way.Craft) { Put(Of("craft", "crafts craftable crafted")); if (Printer(data, r.Area)) Put(Of("print", "prints printable printed 3dprint 3dprinted")); }
                    else if (r.Way is Way.Offer or Way.Barter && r.Trader != null)
                    {
                        if (r.Way == Way.Barter) Put(Of("trade", "trades")); else Put(Of("buy", "sold trader"));
                        Put(Spoken(traders, r.Trader, (from.Traders?.GetValueOrDefault(r.Trader) ?? Array.Empty<string>()).Append(data.Traders.GetValueOrDefault(r.Trader)).ToArray()));
                    }
                }
                foreach (var r in links.Use(e.BuildId == null ? e.Id : null)) if (r.Way == Way.Quest) Put(Of("quest", "quests questitem")); else if (r.Way == Way.Upgrade) Put(Of("hideout", "upgrade upgrades"));
            }
            var made = set.ToArray(); number++; foreach (var n in made) { all[n].Count++; all[n].Set += (ulong)number * 0x9E3779B97F4A7C15UL ^ (ulong)number; } return made;
        }
    }
}

internal sealed class SearchIndex
{
    internal Row[] Rows = Array.Empty<Row>(); readonly Dictionary<Entry, Row> of = new();
    internal readonly List<Label> Tags = new(), Mods = new(); readonly List<string> words = new(); string[] digits; readonly HashSet<int> single = new();
    internal static readonly SearchIndex None = new();
    internal Row Of(Entry e) => of.TryGetValue(e, out var r) ? r : null;
    internal int Words => words.Count;

    internal static SearchIndex Make(IReadOnlyList<Entry> all, IReadOnlyDictionary<string, Entry> byId, SearchData data)
    {
        var ix = new SearchIndex { Rows = new Row[all.Count] }; var tags = new Tags.Maker(ix.Tags, data); var mods = new Dictionary<string, Label>(); var words = new Dictionary<string, int>(); var mine = new List<int>(); var d = data?.Links?.Data;
        int Word(string w, bool two = false) { if (!words.TryGetValue(w, out var n)) { words[w] = n = ix.words.Count; ix.words.Add(w); } if (!two) ix.single.Add(n); return n; }
        for (var i = 0; i < all.Count; i++)
        {
            var e = all[i]; var mod = e.Mod ?? "";
            if (!mods.TryGetValue(mod, out var m))
            {
                mods[mod] = m = new Label { Number = ix.Mods.Count }; ix.Mods.Add(m);
                if (mod.Length == 0) { m.Name = XicarusJei.Tags.Game[0]; foreach (var g in XicarusJei.Tags.Game) m.Add(g, false); }
                else { var at = d?.Mods.IndexOf(mod) ?? -1; XicarusJei.Tags.Name(m, mod, at >= 0 && at < (d.Folders?.Count ?? 0) ? d.Folders[at] : null); }
            }
            m.Count++; mine.Clear(); var letters = "";
            foreach (var line in e.Plain.Split('\n'))
            {
                string before = null;
                foreach (var token in line.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                {
                    var whole = Text.Joined(token); if (whole.Length == 0) continue; if (whole.Length > 3) mine.Add(Word(whole));
                    if (whole.Length < token.Length) foreach (var part in XicarusJei.Tags.Split(token)) if (part.Length > 3) mine.Add(Word(part));
                    if (before != null && before.Length + whole.Length is > 5 and < 24) mine.Add(Word(before + whole, true)); before = whole;
                }
                letters += XicarusJei.Tags.Letters(XicarusJei.Tags.Split(line)) + "\n";
            }
            var tight = new System.Text.StringBuilder(e.Plain.Length); var begins = new List<bool>(e.Plain.Length); var inside = false;
            foreach (var ch in e.Plain) { if (ch == '\n') { tight.Append(ch); begins.Add(false); inside = false; } else if (char.IsLetterOrDigit(ch)) { tight.Append(ch); begins.Add(!inside); inside = true; } else inside = false; }
            var brief = Text.Tight(e.Short); var row = new Row { Id = e.Id, Brief = brief.Length > 3 ? Word(brief) : -1, Plain = e.Plain, Tight = tight.ToString(), Begins = begins.ToArray(), Category = e.CategoryKey, Mod = m.Number, Letters = letters, Words = mine.Distinct().ToArray(), Tags = tags.Of(e, e.Up == null && byId != null && byId.TryGetValue(e.Id ?? "", out var b) ? b : e) };
            ix.Rows[i] = row; ix.of[e] = row;
        }
        ix.digits = ix.words.Select(Digits).ToArray();
        foreach (var q in new[] { "a", "#mag", "@tarkov", "-a b", "suppresor", "#", "abcd efgh", "\"a b\" | c" }) { var query = Query.Parse(q, ix); foreach (var r in ix.Rows.Take(40)) { query.Rank(r, null); } query.Closer(ix, true); foreach (var r in ix.Rows.Take(40)) query.Near(r, null); ix.Hints(q); }
        return ix;
    }
    static string Digits(string s) { var n = 0; foreach (var c in s) if (char.IsDigit(c)) n++; return n == 0 ? "" : string.Concat(s.Where(char.IsDigit)); }

    internal bool[] Means(char sign, string key)
    {
        var all = sign == '@' ? Mods : Tags; var r = new bool[all.Count]; if (key.Length == 0) return r; bool Any(Func<Label, bool> fits) { var any = false; foreach (var l in all) if (fits(l)) r[l.Number] = any = true; return any; }
        if (sign == '#') { if (Any(l => l.Is(key)) || Any(l => l.Begins(key)) || key.Length > 2 && Any(l => l.Has(key))) return r; }
        else { if (Any(l => l.Name == XicarusJei.Tags.Game[0] && l.Is(key))) return r; if (Any(l => l.Is(key) || l.Begins(key) || key.Length > 1 && l.Letters.Split('\n').Contains(key)) || Any(l => l.Has(key))) return r; }
        if (key.Length > 3) { var most = Near.Most(key); for (var d = 1; d <= most; d++) { var now = d; if (Any(l => l.Starts.Concat(l.Keys).Any(k => Near.Far(key, k, now, true) <= now))) return r; } }
        return r;
    }
    internal bool Goes(char sign, string so)
    {
        foreach (var l in sign == '@' ? Mods : Tags) foreach (var s in l.Spoken) if (s.Contains(so, StringComparison.Ordinal)) return true; return false;
    }
    internal List<Pick> Hints(string typed, int most = 8)
    {
        var made = new List<Pick>(); var q = Query.Parse(typed, this); if (q.Tail is not { } t) return made; var all = t.sign == '@' ? Mods : Tags; var key = t.key;
        int Tier(Label l) => key.Length == 0 ? 0 : l.Is(key) ? 0 : Text.Joined(l.Name).StartsWith(key, StringComparison.Ordinal) ? 1 : l.Begins(key) || t.sign == '@' && l.Letters.Split('\n').Any(x => x.StartsWith(key, StringComparison.Ordinal)) ? 2 : key.Length > 2 && l.Has(key) ? 3 : 9;
        var fit = all.Where(l => l.Count > 0).Select(l => (l, tier: Tier(l))).Where(x => x.tier < 9).ToList();
        if (fit.Count == 0) { var means = Means(t.sign, key); fit = all.Where(l => l.Count > 0 && means[l.Number]).Select(l => (l, 0)).ToList(); }
        var lone = key.Length == 0 && t.sign == '#'; 
        if (key.Length > 0 && fit.Any(x => x.tier == 0)) fit.RemoveAll(x => x.tier > 1);
        var sorted = fit.OrderBy(x => x.tier).ThenBy(x => lone ? x.l.Number : -x.l.Count).ThenBy(x => x.l.Number).DistinctBy(x => t.sign == '#' ? x.l.Set : (ulong)x.l.Number).Take(most).Select(x => x.l).ToList();
        if (sorted.Count == 1 && sorted[0].Is(key) && Text.Joined(Text.Fold(sorted[0].Name)) == key) return made;
        foreach (var l in sorted)
        {
            var name = l.Name; var text = typed[..t.from] + t.sign + name;
            var again = Query.Parse(text, this); if (again.Tail is not { } back || back.from != t.from || back.key != Text.Tight(name)) text = typed[..t.from] + t.sign + "\"" + name.Replace("\"", "") + "\"";
            made.Add(new Pick { Show = t.sign + name, Count = l.Count, Text = text + " " });
        }
        return made;
    }

    internal byte[] Closest(string word)
    {
        var r = new byte[words.Count]; Array.Fill(r, (byte)9); var most = Near.Most(word); if (most == 0) return r; var mine = Digits(word); var best = 9;
        for (var i = 0; i < r.Length; i++)
        {
            var w = words[i]; if (w.Length < word.Length - most || (mine.Length > 0 || digits[i].Length > 0) && (word.Length < 6 ? digits[i] != mine : !digits[i].StartsWith(mine, StringComparison.Ordinal))) continue;
            var d = Near.Far(word, w, Math.Min(most, best), word.Length > 5); if (d > most) continue; if (d < best) best = d; r[i] = (byte)(d * 2 + (!single.Contains(i) || Near.Far(word, w, d, false) > d ? 1 : 0));
        }
        for (var i = 0; i < r.Length; i++) if (r[i] > best * 2 + 1) r[i] = 9; return r;
    }
}

internal static class Near
{
    internal static int Most(string word) => word.Length < 4 ? 0 : word.Length < 7 ? 1 : 2;
    internal static int Far(string a, string b, int most, bool begins)
    {
        if (b.Length < a.Length - most || !begins && b.Length > a.Length + most) return 99; var n = Math.Min(b.Length, a.Length + most); if (n > 60 || a.Length > 60) return 99;
        if (a[0] != b[0] && (a.Length < 6 || b.Length < 2 || a[0] != b[1] && a[1] != b[0] && a[1] != b[1])) return 99;
        Span<int> old = stackalloc int[n + 1], last = stackalloc int[n + 1], now = stackalloc int[n + 1]; for (var j = 0; j <= n; j++) last[j] = j;
        for (var i = 1; i <= a.Length; i++)
        {
            now[0] = i; var low = i;
            for (var j = 1; j <= n; j++)
            {
                var v = Math.Min(Math.Min(last[j], now[j - 1]) + 1, last[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1]) v = Math.Min(v, old[j - 2] + 1); now[j] = v; if (v < low) low = v;
            }
            if (low > most) return 99; var t = old; old = last; last = now; now = t;
        }
        if (!begins) return b.Length == n ? last[n] : 99; var best = 99; for (var j = 1; j <= n; j++) best = Math.Min(best, last[j]); return best;
    }
}
