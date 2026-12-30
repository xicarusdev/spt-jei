#nullable enable
using SPTarkov.Server.Core.Models.Common;
using Preset=SPTarkov.Server.Core.Models.Spt.Tables.Preset;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Hideout;

namespace XicarusJei;

public static class LinkBuilder
{
    public static ulong PresetMark(IEnumerable<KeyValuePair<MongoId,Preset>>? presets)
    {
        ulong key=0;
        void Add(string? value)
        {
            if (value!=null) foreach(var c in value) key=unchecked((key^c)*1099511628211UL);
            key=unchecked((key^0xffUL)*1099511628211UL);
        }
        foreach(var (id,p) in presets??[])
        {
            Add(id.ToString()); Add(p?.Id.ToString()); Add(p?.Name); Add(p?.Encyclopedia?.ToString()); Add(p?.Parent.ToString());
            foreach(var i in p?.Items??[]) {Add(i?.Id.ToString());Add(i?.Template.ToString());Add(i?.ParentId);Add(i?.SlotId);Add(i?.Location!=null?"at":i?.Upd?.Dogtag!=null?"tag":null);}
        }
        return key;
    }
    static bool Weapon(MongoId id,IReadOnlyDictionary<MongoId,TemplateItem> templates)
    {
        for(int n=0;n<64 && !id.IsEmpty;n++)
        {
            if(id==SPTarkov.Server.Core.Models.Enums.BaseClasses.WEAPON) return true;
            if(!templates.TryGetValue(id,out var item) || item==null) break;
            id=item.Parent;
        }
        return false;
    }
    static string PresetLabel(string? value,MongoId id)
    {
        var label=string.IsNullOrWhiteSpace(value)?id.ToString():value.Trim();
        return label.Length>140?label[..(char.IsHighSurrogate(label[139])?139:140)]:label;
    }

    public static void Presets(LinkData d,IEnumerable<KeyValuePair<MongoId,Preset>>? presets,
        IReadOnlyDictionary<MongoId,TemplateItem> templates,Action<string> skipped)
    {
        foreach(var (id,p) in presets??[])
        {
            try
            {
                if(p?.Items is not { Count: >0 and <=500 } pieces)
                    throw Reasons.Broken("Empty or excessive preset");
                var map=pieces.ToDictionary(i=>i.Id.ToString(),StringComparer.OrdinalIgnoreCase);
                var root=map.GetValueOrDefault(p.Parent.ToString()) ?? throw Reasons.Broken("Missing root");
                if(!string.IsNullOrEmpty(root.ParentId) && map.ContainsKey(root.ParentId))
                    throw Reasons.Broken("Nested root");
                var list=new List<string>();
                foreach(var piece in pieces)
                {
                    if (!templates.TryGetValue(piece.Template,out var t) || t==null || t.Type=="Node")
                        throw new FormatException("Missing part "+piece.Template);
                    var cursor=piece;
                    for (int n=0;cursor.Id!=root.Id;n++)
                    {
                        if(n>=30 || string.IsNullOrEmpty(cursor.ParentId) || !map.TryGetValue(cursor.ParentId,out cursor))
                            throw Reasons.Broken("Disconnected, cyclic or deep preset");
                    }
                    if (piece.Id!=root.Id) list.Add(piece.Template.ToString());
                }
                var label=PresetLabel(p.Name,id);
                var entry=new LinkPreset { Id=id.ToString(), Root=root.Template.ToString(),
                    Name=label, Parts=list, Default=p.Encyclopedia==root.Template };
                if(Weapon(root.Template,templates))
                {
                    try
                    {
                        if(p.Id!=id) throw StashRefusal.Fault("Wrong preset ID");
                        entry.Nodes=StashBuildKey.Nodes(StashBuildKey.Strip(pieces,templates));
                        entry.Parts=entry.Nodes.Skip(1).Select(n=>n.Template).ToList();
                    }
                    catch(StashRefusal problem) { entry.Error=problem.Caption;if(problem.Detail!=null) skipped($"preset {id}: {problem.Detail}"); }
                    catch(Exception other) { entry.Error=Reasons.Preset;skipped($"preset {id}: {Reasons.Detail(other)}"); }
                }
                d.Presets.Add(entry);
            }
            catch(Exception ex)
            {
                if(p?.Encyclopedia is {} host && !host.IsEmpty) d.Unsafe.Add(host.ToString());
                if(p?.Items is { Count:>0 and <=500 } rejected &&
                   rejected.FirstOrDefault(r=>r!=null && r.Id==p.Parent) is {} hostItem && Weapon(hostItem.Template,templates))
                {
                    var label=PresetLabel(p.Name,id);
                    d.InvalidPresets.Add(new LinkPreset { Id=id.ToString(), Root=hostItem.Template.ToString(),
                        Name=label, Error=ex is FormatException ? ex.Message : Reasons.Preset });
                }
                skipped($"preset {id}: {Reasons.Detail(ex)}");
            }
        }
    }

    static Stack Demand(Stack s)
    {
        if (string.IsNullOrWhiteSpace(s.Id) || s.Id=="000000000000000000000000" ||
            !double.IsFinite(s.Count) || s.Count<=0 || s.Count>9007199254740991d)
            throw new FormatException("Invalid item or amount");
        return s;
    }
    static double Seconds(double seconds) => double.IsFinite(seconds) && seconds>=0 && seconds<int.MaxValue ? seconds : 0;
    static long Money(double? value) => value is >0 and <100000000000000 ? (long)value.Value : 0;
    public static LinkData Build(IReadOnlyDictionary<MongoId, TemplateItem> items, HandbookBase? handbook, IEnumerable<HideoutProduction> crafts, IEnumerable<HideoutArea> areas,
        IEnumerable<KeyValuePair<MongoId, Trader>> traders, IEnumerable<Quest> quests, IReadOnlyDictionary<string, string>? madeBy, Action<string> skipped)
    {
        var d = new LinkData { Version = LinkData.Now };
        void Each<T>(string what, IEnumerable<T>? all, Action<T> one) { foreach (var x in all?.ToList() ?? []) try { one(x); } catch (Exception e) { skipped($"{what}: {e.Message}"); } }

        var mods = new Dictionary<string, int>();
        Each("handbook category", handbook?.Categories, c => d.Categories[c.Id.ToString()] = c.ParentId is { } p && !p.IsEmpty ? p.ToString() : "");
        Each("handbook item", handbook?.Items, i => d.Items[i.Id.ToString()] = new LinkItem { Category = i.ParentId.ToString(), Price = Money(i.Price) });
        foreach (var (id, mod) in madeBy ?? new Dictionary<string, string>())
        {
            if (!mods.TryGetValue(mod, out var n)) { mods[mod] = n = d.Mods.Count; d.Mods.Add(mod); }
            if (!d.Items.TryGetValue(id, out var it)) d.Items[id] = it = new LinkItem();
            it.Mod = n;
        }
        Each("craft", crafts, c => d.Crafts.Add(Craft(c)));
        var stages=new HashSet<(int area, int level)>();
        Each("hideout area", areas, a => Each("upgrade",a.Stages, pair => {
            if (Upgrade(a,pair.Key,pair.Value) is { } u && stages.Add((u.Area,u.Level))) d.Upgrades.Add(u);
        }));
        Each("trader", traders, t => Offers(t.Key.ToString(), t.Value, d, skipped));
        var asks = new Asked(items); Each("quest", quests, q => { if (OfQuest(q, asks, skipped) is { } l) d.Quests.Add(l); });
        Fits(items, d, skipped);
        return d;
    }

    static LinkCraft Craft(HideoutProduction c)
    {
        var r = new LinkCraft { Id = c.Id.ToString(), Area = (int)c.AreaType, Seconds = Seconds(c.ProductionTime), Locked = c.Locked, Out = new Stack { Id = c.EndProduct.ToString(), Count = Math.Max(1, c.Count) } };
        foreach (var q in c.Requirements ?? [])
            switch (q.Type)
            {
                case "Item": r.In.Add(new Stack { Id = q.TemplateId.ToString()!, Count = q.Count ?? 1, Fir = q.IsSpawnedInSession == true }); break;
                case "Tool": r.In.Add(new Stack { Id = q.TemplateId.ToString()!, Count = q.Count ?? 1, Kind = "tool" }); break;
                case "Resource": r.In.Add(new Stack { Id = q.TemplateId.ToString()!, Count = q.Resource ?? 1, Kind = "resource" }); break;
                case "Area": if (q.AreaType == r.Area) r.Level = q.RequiredLevel ?? 0; break;
                case "QuestComplete": r.Quest = q.QuestId?.ToString(); break;
            }
        Demand(r.Out);
        foreach(var s in r.In) Demand(s);
        return r;
    }

    static LinkUpgrade? Upgrade(HideoutArea a, string level, Stage s)
    {
        var u = new LinkUpgrade { Area = (int)a.Type, Level = int.Parse(level), Seconds = Seconds(s.ConstructionTime) };
        foreach (var q in s.Requirements ?? []) if (q.Type is "Item" or "Tool") u.In.Add(new Stack { Id = q.TemplateId.ToString(), Count = q.Count ?? 1, Fir = q.IsSpawnedInSession == true });
        foreach(var part in u.In) Demand(part);
        return u.In.Count > 0 ? u : null;
    }

    static void Offers(string id, Trader t, LinkData d,Action<string> skipped)
    {
        var name=t.Base?.Nickname;
        if (string.IsNullOrWhiteSpace(name)) name=t.Base?.Name;
        d.Traders[id] = string.IsNullOrWhiteSpace(name)?id:name;
        var a = t.Assort; if (a?.BarterScheme == null || a.Items == null) return;
        var lockedBy = new Dictionary<MongoId, string>();
        foreach (var state in t.QuestAssort?.Values ?? Enumerable.Empty<Dictionary<MongoId, MongoId>>()) foreach (var (offer, quest) in state ?? []) lockedBy.TryAdd(offer, quest.ToString());
        var things = new Dictionary<MongoId, Item>(); foreach (var i in a.Items) if(i!=null) things.TryAdd(i.Id, i);
        foreach (var (key, ways) in a.BarterScheme)
        {
            if (!things.TryGetValue(key, out var what)) continue;
            foreach (var way in ways ?? [])
            try
            {
                if(way is not { Count: > 0 }) throw new FormatException("missing price");
                var row=new LinkOffer
                {
                    Trader = id, Level = a.LoyalLevelItems != null && a.LoyalLevelItems.TryGetValue(key, out var l) ? l : 1, Quest = lockedBy.GetValueOrDefault(key),
                    Limit = what.Upd?.BuyRestrictionMax is { } m ? (int)m : 0, Out = new Stack { Id = what.Template.ToString() },
                    In = way.Select(b => new Stack { Id = b.Template.ToString(), Count = b.Count ?? 1, Kind = b.OnlyFunctional == true ? "whole" : b.Level is > 0 ? "level " + b.Level : null }).ToList()
                };
                Demand(row.Out);
                foreach(var cost in row.In) Demand(cost);
                d.Offers.Add(row);
            }
            catch(Exception ex) { skipped($"offer {key}: {ex.Message}"); }
        }
    }

    static readonly HashSet<string> Brings = ["HandoverItem", "FindItem", "LeaveItemAtLocation", "PlaceBeacon", "WeaponAssembly", "SellItemToTrader", "HasItem"];
    public static int MostOfAll(IReadOnlyDictionary<MongoId, TemplateItem> items) => Math.Max(300, items.Values.Count(i => i?.Type == "Item") / 3);
    sealed class Asked(IReadOnlyDictionary<MongoId, TemplateItem> items)
    {
        internal readonly int Most = MostOfAll(items); readonly Dictionary<MongoId, List<MongoId>> below = Below(items); readonly Dictionary<MongoId, int> least = []; List<(MongoId id, string caliber)>? rounds;
        static Dictionary<MongoId, List<MongoId>> Below(IReadOnlyDictionary<MongoId, TemplateItem> items) { var d = new Dictionary<MongoId, List<MongoId>>(); foreach (var (id, i) in items) if (i != null) { if (!d.TryGetValue(i.Parent, out var l)) d[i.Parent] = l = []; l.Add(id); } return d; }
        internal List<MongoId> Real(IEnumerable<string?>? ids)
        {
            var all = new List<MongoId>(); var seen = new HashSet<MongoId>(); var open = new Queue<MongoId>((ids ?? []).Where(i => i != null && MongoId.IsValidMongoId(i)).Select(i => (MongoId)i!));
            while (open.TryDequeue(out var id)) if (seen.Add(id) && items.TryGetValue(id, out var t) && t != null) if (t.Type != "Node") all.Add(id); else foreach (var b in below.GetValueOrDefault(id) ?? []) open.Enqueue(b);
            return all;
        }
        internal bool Any(List<MongoId> ids, MongoId sort) { if (!least.TryGetValue(sort, out var n)) least[sort] = n = Math.Max(40, Real([sort.ToString()]).Count / 2); return ids.Count > n; }
        internal List<MongoId> OfCaliber(IEnumerable<string>? calibers)
        {
            if (calibers?.ToHashSet() is not { Count: > 0 } want) return []; rounds ??= items.Where(i => i.Value?.Type != "Node" && i.Value?.Properties?.Caliber is { Length: > 0 } && Under(i.Value.Parent, Rounds, items)).Select(i => (i.Key, i.Value.Properties!.Caliber!)).ToList();
            return rounds.Where(r => want.Contains(r.caliber)).Select(r => r.id).ToList();
        }
    }
    static readonly MongoId Guns = SPTarkov.Server.Core.Models.Enums.BaseClasses.WEAPON, Parts = "5448fe124bdc2da5018b4567", Gear = "543be5f84bdc2dd4348b456a";
    static Stack? Need(QuestCondition c, List<MongoId> ids, string kind, double count) => ids.Count == 0 ? null : Demand(new Stack { Id = ids[0].ToString(), Any = ids.Count > 1 ? ids.Select(i => i.ToString()).ToList() : null, Count = count > 0 ? count : 1, Kind = kind, From = c.Id.ToString() });
    static IEnumerable<Stack?> Sets(QuestCondition c, Asked asks, IEnumerable<List<string>>? sets, string kind, MongoId sort)
    {
        var all = (sets ?? []).Select(s => asks.Real(s)).Where(s => s.Count > 0).ToList(); if (all.Count == 0) yield break; var always = all[0].Where(i => all.All(s => s.Contains(i))).ToList(); foreach (var i in always) yield return Need(c, [i], kind, c.Value ?? 1);
        var other = all.SelectMany(s => s).Distinct().Except(always).ToList(); if (!asks.Any(other, sort)) yield return Need(c, other, kind, c.Value ?? 1);
    }
    static IEnumerable<Stack?> Used(QuestCondition c, Asked asks)
    {
        if (c.ConditionType == "WeaponAssembly")
        {
            foreach (var i in asks.Real(c.ContainsItems)) yield return Need(c, [i], "part", 1);
            foreach (var sort in c.HasItemFromCategory ?? []) { var ids = asks.Real([sort]); if (!asks.Any(ids, Parts)) yield return Need(c, ids, "part", 1); }
        }
        foreach (var s in c.Counter?.Conditions ?? [])
        {
            if (s == null) continue;
            if (s.ConditionType is "Kills" or "Shots")
            {
                var kind = s.ConditionType == "Kills" ? "kill" : "hit"; var guns = asks.Real(s.Weapon); if (!asks.Any(guns, Guns)) yield return Need(c, guns, kind, c.Value ?? 1);
                foreach (var p in Sets(c, asks, s.WeaponModsInclusive, "part", Parts)) yield return p; yield return Need(c, asks.OfCaliber(s.WeaponCaliber), kind, c.Value ?? 1);
            }
            else if (s.ConditionType == "Equipment") foreach (var p in Sets(c, asks, s.EquipmentInclusive, "wear", Gear)) yield return p;
        }
    }
    static LinkQuest? OfQuest(Quest q,Asked asks,Action<string> skipped)
    {
        var most = asks.Most;
        var l = new LinkQuest { Id = q.Id.ToString(), Trader = q.TraderId.ToString() };
        var seen = new Dictionary<string, Stack>();
        foreach (var c in (q.Conditions?.AvailableForFinish ?? []).Where(c=>c!=null).OrderBy(c => c.ConditionType == "FindItem"))
        try
        {
            foreach (var used in Used(c, asks)) if (used != null) l.In.Add(used);
            if (!Brings.Contains(c.ConditionType)) continue;
            var ids = (c.Target?.List ?? (c.Target?.Item is { } one ? [one] : [])).Where(MongoId.IsValidMongoId).Distinct().ToList(); if (ids.Count == 0 || ids.Count > most) continue;
            var key = string.Join(",", ids.Order());
            if (c.ConditionType == "FindItem" && seen.TryGetValue(key, out var handed)) { handed.Fir |= c.OnlyFoundInRaid == true; continue; }
            var s = new Stack { Id = ids[0], Any = ids.Count > 1 ? ids : null, Count = c.Value ?? 1, Fir = c.OnlyFoundInRaid == true, Kind = c.ConditionType switch { "LeaveItemAtLocation" or "PlaceBeacon" => "place", "WeaponAssembly" => "build", "SellItemToTrader" => "sell", "FindItem" => "find", "HasItem" => "have", _ => null }, From = c.Id.ToString() };
            if (s.Count==0 && c.ConditionType=="FindItem") s.Count=1;
            l.In.Add(Demand(s)); seen.TryAdd(key, s);
        }
        catch(Exception ex){skipped($"quest {l.Id}: {ex.Message}");}
        foreach (var (when, rewards) in q.Rewards ?? [])
            foreach (var r in rewards ?? [])
            try
            {
                if (r.Type != SPTarkov.Server.Core.Models.Enums.RewardType.Item || r.Items is not { Count: > 0 }) continue;
                var root = r.Items.FirstOrDefault(i => i!=null && i.Id.ToString() == r.Target) ?? r.Items.First(i=>i!=null);
                l.Out.Add(Demand(new Stack { Id = root.Template.ToString(), Count = r.Value ?? root.Upd?.StackObjectsCount ?? 1, Kind = when == "Started" ? "start" : when == "Fail" ? "fail" : null, Fir = r.FindInRaid == true }));
            }
            catch(Exception ex){skipped($"quest reward {l.Id}: {ex.Message}");}
        return l.In.Count + l.Out.Count > 0 ? l : null;
    }

    public static (int steps, int other, int gone, int bare) Name(LinkData d, IEnumerable<Quest> quests, IReadOnlySet<string>? vanilla, Func<string, string?> name, Func<string, string?> elsewhere)
    {
        var all = quests.Where(q => q != null).ToList(); var said = all.ToDictionary(q => q.Id.ToString(), q => name(q.Id.ToString()), StringComparer.Ordinal); if (said.Values.All(string.IsNullOrWhiteSpace)) return default;
        bool Bare(string? id) => id != null && said.TryGetValue(id, out var n) && string.IsNullOrWhiteSpace(n);
        var chapter = new Dictionary<string, Quest>(StringComparer.Ordinal);
        foreach (var q in all.Where(q => q.IsStoryQuest == true && !Bare(q.Id.ToString()))) foreach (var c in q.Conditions?.AvailableForFinish ?? []) if (c?.ConditionType == "Quest") foreach (var t in c.Target?.List ?? (c.Target?.Item is { } one ? [one] : [])) if (Bare(t)) chapter.TryAdd(t, q);
        string? Home(string? id) => id != null && chapter.TryGetValue(id, out var q) ? q.Id.ToString() : id; foreach (var c in d.Crafts) c.Quest = Home(c.Quest); foreach (var o in d.Offers) o.Quest = Home(o.Quest);
        int other = 0, gone = 0, bare = 0; foreach (var id in said.Keys.Where(k => Bare(k) && !chapter.ContainsKey(k)).ToList()) { if (elsewhere(id) is { } n && !string.IsNullOrWhiteSpace(n)) { said[id] = n; other++; foreach (var l in d.Quests.Where(l => l.Id == id)) l.Name = n; } else if (vanilla?.Contains(id) == true) gone++; else bare++; }
        var left = new List<LinkQuest>(); var books = new Dictionary<string, LinkQuest>(StringComparer.Ordinal);
        foreach (var l in d.Quests)
        {
            if (chapter.TryGetValue(l.Id, out var q))
            {
                var id = q.Id.ToString(); if (!books.TryGetValue(id, out var book)) { books[id] = book = new LinkQuest { Id = id, Name = said[id] }; left.Add(book); }
                Join(book.In, l.In); Join(book.Out, l.Out);
            }
            else if (!Bare(l.Id) || vanilla?.Contains(l.Id) != true) left.Add(l);
        }
        foreach (var b in books.Values) { var given = b.In.Where(s => s.Kind is null or "place").Select(Things).ToHashSet(); b.In.RemoveAll(s => s.Kind == "find" && given.Contains(Things(s))); }
        d.Quests = left; return (chapter.Count, other, gone, bare);
    }
    static string Things(Stack s) => string.Join(",", s.Ids().Order(StringComparer.Ordinal));
    static void Join(List<Stack> book, List<Stack> step)
    {
        foreach (var g in step.GroupBy(s => (s.Kind, Things(s))).ToList())
        {
            var s = g.First(); s.Count = g.Sum(x => x.Count); s.Fir = g.Any(x => x.Fir);
            if (book.FirstOrDefault(x => x.Kind == s.Kind && Things(x) == g.Key.Item2) is not { } had) { book.Add(s); continue; } had.Count = Math.Max(had.Count, s.Count); had.Fir |= s.Fir;
        }
    }

    const int MostParts = 3_000_000;
    static void Fits(IReadOnlyDictionary<MongoId, TemplateItem> items, LinkData d, Action<string> skipped)
    {
        var all = items.Where(i => i.Value != null).ToList(); var below = new Dictionary<MongoId, List<MongoId>>(); foreach (var (id, i) in all) { if (!below.TryGetValue(i.Parent, out var l)) below[i.Parent] = l = []; l.Add(id); }
        var number = new Dictionary<MongoId, int>(); int N(MongoId id) { if (!number.TryGetValue(id, out var n)) { number[id] = n = d.Ids.Count; d.Ids.Add(id.ToString()); } return n; }
        var known = new Dictionary<MongoId, List<int>>(); var parts = 0;
        List<int> Real(MongoId id)
        {
            if (known.TryGetValue(id, out var r)) return r; r = []; var seen = new HashSet<MongoId> { id }; var open = new Stack<MongoId>(); open.Push(id);
            while (open.TryPop(out var at))
            {
                if (!items.TryGetValue(at, out var t) || t == null) continue; if (t.Type != "Node") { r.Add(N(at)); continue; }
                if (below.TryGetValue(at, out var l)) for (var n = l.Count - 1; n >= 0; n--) if (seen.Add(l[n])) open.Push(l[n]);
            }
            return known[id] = r;
        }
        foreach (var (key, i) in all)
        {
            if (i.Type == "Node" || i.Properties is not { } p) continue;
            try
            {
                var set = new HashSet<int>();
                foreach (var s in (p.Slots ?? []).Concat(p.Chambers ?? []).Concat(p.Cartridges ?? [])) foreach (var f in s?.Properties?.Filters ?? []) foreach (var id in f?.Filter ?? []) set.UnionWith(Real(id));
                if (set.Count == 0) continue; if ((parts += set.Count) > MostParts) { skipped("too many fitting parts, the rest is left out"); return; }
                d.Fits[N(key)] = set.ToList();
                if (Under(key, SPTarkov.Server.Core.Models.Enums.BaseClasses.REVOLVER, items) && p.Slots?.FirstOrDefault(s => s?.Name == "mod_magazine")?.Properties?.Filters?.FirstOrDefault()?.Filter?.FirstOrDefault() is { } drum && items.ContainsKey(drum)) d.Cylinders[N(key)] = N(drum);
            }
            catch (Exception e) { skipped($"what fits on {key}: {e.Message}"); }
        }
    }

    public static ulong Looks(LinkData d, IReadOnlyDictionary<MongoId, TemplateItem> items)
    {
        ulong appearance=14695981039346656037UL;
        void Field(string? text)
        {
            if (text!=null) foreach(var c in text) appearance=unchecked((appearance^c)*1099511628211UL);
            appearance=unchecked((appearance^255UL)*1099511628211UL);
        }
        foreach(var (id,item) in items)
        {
            if(item==null || item.Type=="Node")continue;
            var key=id.ToString(); d.Items.TryAdd(key,new LinkItem());
            var p=item.Properties;
            if(p==null || p.StackMaxSize<=0) d.Unsafe.Add(key);
            else try { Facts(d.Items[key],id,item,p,items); } catch(Exception) { }
            if(Handless(id,p,items)) { d.Hidden.Add(key); d.Unsafe.Add(key); }
            Field(key);Field(item.Name);Field(item.Parent.ToString());
            Field(p?.Prefab?.Path);Field(p?.Prefab?.Rcid);Field(p?.Width.ToString());Field(p?.Height.ToString());
            Field(p?.StackMaxSize.ToString());Field(p?.CanSellOnRagfair.ToString());
        }
        return appearance;
    }

    internal static bool Handless(MongoId id, TemplateItemProperties? p, IReadOnlyDictionary<MongoId, TemplateItem> items) =>
        p?.ReloadMode == SPTarkov.Server.Core.Models.Enums.ReloadMode.ExternalMagazine && !(p.Slots ?? []).Any(s => s?.Name == "mod_magazine") && Under(id, SPTarkov.Server.Core.Models.Enums.BaseClasses.WEAPON, items);

    static bool Under(MongoId id, MongoId above, IReadOnlyDictionary<MongoId, TemplateItem> items)
    {
        for (var n = 0; n < 64 && !id.IsEmpty; n++) { if (id == above) return true; if (!items.TryGetValue(id, out var t) || t == null) break; id = t.Parent; }
        return false;
    }
    static readonly MongoId Rounds = "5485a8684bdc2da71d8b4567";
    static void Facts(LinkItem to, MongoId id, TemplateItem item, TemplateItemProperties p, IReadOnlyDictionary<MongoId, TemplateItem> items)
    {
        static string? Word(string? s) => string.IsNullOrWhiteSpace(s) || s.Length > 40 ? null : s;
        if (Under(item.Parent, Rounds, items)) to.Caliber = Word(p.Caliber);
        else if (Under(item.Parent, SPTarkov.Server.Core.Models.Enums.BaseClasses.WEAPON, items)) { to.Caliber = Word(p.AmmoCaliber); if (p.WeapFireType is { Count: > 0 } fire) to.Fire = Word(string.Join(" ", fire)); }
        else
        {
            var holds = (p.Cartridges ?? []).Concat(p.Chambers ?? []).SelectMany(s => s?.Properties?.Filters ?? []).Concat((p.StackSlots ?? []).SelectMany(s => s?.Properties?.Filters ?? []));
            to.Caliber = holds.SelectMany(f => f?.Filter ?? []).Take(400).Select(r => items.TryGetValue(r, out var t) && t?.Properties is { } round && Under(t.Parent, Rounds, items) ? Word(round.Caliber) : null)
                .Where(c => c != null).GroupBy(c => c).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).FirstOrDefault()?.Key;
        }
        var armor = p.ArmorClass ?? 0; foreach (var f in (p.Slots ?? []).SelectMany(s => s?.Properties?.Filters ?? [])) if (f?.Plate is { } plate && items.TryGetValue(plate, out var t)) armor = Math.Max(armor, t?.Properties?.ArmorClass ?? 0);
        if (armor is > 0 and <= 6) to.Armor = (int)armor;
    }

    public static ulong Mark(IReadOnlyDictionary<MongoId, TemplateItem> items, HandbookBase? handbook, IEnumerable<HideoutProduction>? crafts, IEnumerable<HideoutArea>? areas, IEnumerable<KeyValuePair<MongoId, Trader>> traders, IEnumerable<Quest> quests)
    {
        var h = 14695981039346656037UL; void Add(ulong v) { h = (h ^ v) * 1099511628211UL; h ^= h >> 29; } void Id(MongoId? i) { if (i is { } x) Text(x.ToString()); else Add(1); } void Text(string? s) { Add((ulong)(s?.Length ?? 0)); if (s != null) foreach (var c in s) h = (h ^ c) * 1099511628211UL; } void Num(double? v) => Add(BitConverter.DoubleToUInt64Bits(v ?? -1));
        foreach (var (id, i) in items)
        {
            Id(id); if (i == null) { Add(2); continue; } Id(i.Id); Id(i.Parent); Text(i.Type); Text(i.Name); if (i.Properties is not { } p) { Add(3); continue; }
            Num(p.Width); Num(p.Height); Num(p.StackMaxSize); Text(p.Prefab?.Path); Text(p.Prefab?.Rcid);
            Text(p.CanSellOnRagfair.ToString()); Add(p.QuestItem == true ? 1UL : 0);
            Text(p.Caliber); Text(p.AmmoCaliber); Num(p.ArmorClass); foreach (var f in p.WeapFireType ?? []) Text(f);
            foreach (var s in p.StackSlots ?? []) foreach (var f in s?.Properties?.Filters ?? []) foreach (var x in f?.Filter ?? []) Id(x);
            foreach (var s in p.Slots ?? []) foreach (var f in s?.Properties?.Filters ?? []) if (f?.Plate is { } plate) Id(plate);
            foreach (var l in new[] { p.Slots, p.Chambers, p.Cartridges }) { Add(4); foreach (var s in l ?? []) { Text(s?.Name); Add(s?.Required == true ? 1UL : 0); } }
            foreach (var s in (p.Slots ?? []).Concat(p.Chambers ?? []).Concat(p.Cartridges ?? [])) foreach (var f in s?.Properties?.Filters ?? []) if (f?.Filter is { } l) { Add((ulong)l.Count); var sum = 0UL; foreach (var x in l) sum += (ulong)x.GetHashCode() * 0x9E3779B97F4A7C15UL; Add(sum); }
        }
        foreach (var c in handbook?.Categories ?? []) { if(c==null) continue; Id(c.Id); Id(c.ParentId); } foreach (var i in handbook?.Items ?? []) { if(i==null) continue; Id(i.Id); Id(i.ParentId); Num(i.Price); }
        foreach (var c in crafts ?? []) { if(c==null) continue; Id(c.Id); Add((ulong)c.AreaType); Num(c.ProductionTime); Id(c.EndProduct); Num(c.Count); Add(c.Locked == true ? 1UL : 0); foreach (var q in c.Requirements ?? []) { if(q==null){Add(0);continue;} Text(q.AreaType?.ToString()); Text(q.Type); Text(q.TemplateId?.ToString()); Num(q.Count); Num(q.Resource); Num(q.RequiredLevel); Text(q.QuestId?.ToString()); Add(q.IsSpawnedInSession == true ? 1UL : 0); } }
        foreach (var a in areas ?? []) { if(a==null)continue; Add((ulong)a.Type); foreach (var (level, s) in a.Stages ?? []) { Text(level); Num(s?.ConstructionTime); foreach (var q in s?.Requirements ?? []) { if(q==null){Add(0);continue;} Add(q.IsSpawnedInSession==true?1UL:0); Text(q.Type); Text(q.TemplateId.ToString()); Num(q.Count); } } }
        foreach (var (id, t) in traders)
        {
            Id(id); Text(t?.Base?.Name); Text(t?.Base?.Nickname); if (t?.Assort is not { } a) continue; foreach (var i in a.Items ?? []) { if(i==null) continue; Id(i.Id); Id(i.Template); Num(i.Upd?.BuyRestrictionMax); } foreach (var (offer, level) in a.LoyalLevelItems ?? []) { Id(offer); Num(level); }
            foreach (var (offer, ways) in a.BarterScheme ?? []) { Id(offer); foreach (var way in ways ?? []) { Add(86423); foreach (var b in way ?? []) { if(b==null){Add(0);continue;} Id(b.Template); Num(b.Count); Num(b.Level); Add(b.OnlyFunctional==true ? 1UL:0); } } } foreach (var state in t.QuestAssort?.Values ?? Enumerable.Empty<Dictionary<MongoId, MongoId>>()) foreach (var (offer, quest) in state ?? []) { Id(offer); Id(quest); }
        }
        foreach (var q in quests)
        {
            if(q==null) continue; Id(q.Id); Text(q.TraderId.ToString()); foreach (var c in q.Conditions?.AvailableForFinish ?? []) { if(c==null)continue; Text(c.ConditionType); Num(c.Value); Add(c.OnlyFoundInRaid == true ? 1UL : 0); Text(c.Target?.Item); foreach (var x in c.Target?.List ?? []) Text(x); Id(c.Id); foreach (var x in c.ContainsItems ?? []) Text(x); Add(5); foreach (var x in c.HasItemFromCategory ?? []) Text(x);
                foreach (var s in c.Counter?.Conditions ?? []) { if (s == null) { Add(6); continue; } Text(s.ConditionType); foreach (var x in s.Weapon ?? []) Text(x); Add(7); foreach (var x in s.WeaponCaliber ?? []) Text(x); foreach (var sets in new[] { s.WeaponModsInclusive, s.EquipmentInclusive }) { Add(8); foreach (var set in sets ?? []) { Add(9); foreach (var x in set ?? []) Text(x); } } } }
            foreach (var (when, l) in q.Rewards ?? []) { Text(when); foreach (var r in l ?? []) { if(r==null) continue; Text(r.Type.ToString()); Add(r.FindInRaid==true?1UL:0); Text(r.Target); Num(r.Value); foreach (var i in r.Items ?? []) if(i!=null) { Id(i.Id); Id(i.Template); Num(i.Upd?.StackObjectsCount); } } }
        }
        return h;
    }
}
