#nullable enable
// Reads the running server's tables, with everything every mod has put into them, and writes down what makes, sells, gives, needs
// and takes what. Changes nothing. The form it is written in is ../core/Links.cs, shared with the client.
using SPTarkov.Server.Core.Models.Common;
using Preset = SPTarkov.Server.Core.Models.Spt.Tables.Preset;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Hideout;

namespace XicarusJei;

public static class LinkBuilder
{
    public static ulong PresetMark(IEnumerable<KeyValuePair<MongoId, Preset>>? presets)
    {
        ulong key = 0;
        void Add(string? value)
        {
            if (value != null)
                foreach (var c in value)
                    key = unchecked((key ^ c) * 1099511628211UL);
            key = unchecked((key ^ 0xffUL) * 1099511628211UL);
        }

        foreach (var(id, preset)in presets ?? [])
        {
            Add(id.ToString());
            Add(preset?.Id.ToString());
            Add(preset?.Name);
            Add(preset?.Encyclopedia?.ToString());
            Add(preset?.Parent.ToString());
            foreach (var i in preset?.Items ?? [])
            {
                Add(i?.Id.ToString());
                Add(i?.Template.ToString());
                Add(i?.ParentId);
                Add(i?.SlotId);
                Add(i?.Location != null ? "at" : i?.Upd?.Dogtag != null ? "tag" : null);
            }
        }

        return key;
    }

    // Only the server's public presets. A preset root is its parent instance id, not a template id.
    static bool Weapon(MongoId id, IReadOnlyDictionary<MongoId, TemplateItem> templates)
    {
        for (int n = 0; n < 64 && !id.IsEmpty; n++)
        {
            if (id == SPTarkov.Server.Core.Models.Enums.BaseClasses.WEAPON)
                return true;
            if (!templates.TryGetValue(id, out var item) || item == null)
                break;
            id = item.Parent;
        }

        return false;
    }

    static string PresetLabel(string? value, MongoId id)
    {
        var label = string.IsNullOrWhiteSpace(value) ? id.ToString() : value.Trim();
        return label.Length > 140 ? label[..(char.IsHighSurrogate(label[139]) ? 139 : 140)] : label;
    }

    public static void Presets(
        LinkData d,
        IEnumerable<KeyValuePair<MongoId, Preset>>? presets,
        IReadOnlyDictionary<MongoId, TemplateItem> templates,
        Action<string> skipped)
    {
        foreach (var(id, p)in presets ?? [])
        {
            try
            {
                if (p?.Items is not { Count: > 0 and <= 500 } pieces)
                    throw Reasons.Broken("Empty or excessive preset");
                var map = pieces.ToDictionary(i => i.Id.ToString(), StringComparer.OrdinalIgnoreCase);
                var root = map.GetValueOrDefault(p.Parent.ToString()) ?? throw Reasons.Broken("Missing root");
                if (!string.IsNullOrEmpty(root.ParentId) && map.ContainsKey(root.ParentId))
                    throw Reasons.Broken("Nested root");
                var list = new List<string>();
                foreach (var piece in pieces)
                {
                    if (!templates.TryGetValue(piece.Template, out var templateItem)
                        || templateItem == null
                        || templateItem.Type == "Node")
                        throw new FormatException("Missing part " + piece.Template);
                    var cursor = piece;
                    for (int n = 0; cursor.Id != root.Id; n++)
                    {
                        if (n >= 30 || string.IsNullOrEmpty(cursor.ParentId) || !map.TryGetValue(cursor.ParentId, out cursor))
                            throw Reasons.Broken("Disconnected, cyclic or deep preset");
                    }

                    if (piece.Id != root.Id)
                        list.Add(piece.Template.ToString());
                }

                var label = PresetLabel(p.Name, id);
                var entry = new LinkPreset
                {
                    Id = id.ToString(),
                    Root = root.Template.ToString(),
                    Name = label,
                    Parts = list,
                    Default = p.Encyclopedia == root.Template
                };
                if (Weapon(root.Template, templates))
                {
                    try
                    {
                        if (p.Id != id)
                            throw StashRefusal.Fault("Wrong preset ID");
                        entry.Nodes = StashBuildKey.Nodes(StashBuildKey.Strip(pieces, templates));
                        entry.Parts = entry.Nodes.Skip(1).Select(n => n.Template).ToList();
                    }
                    catch (StashRefusal problem)
                    {
                        entry.Error = problem.Caption;
                        if (problem.Detail != null)
                            skipped($"preset {id}: {problem.Detail}");
                    }
                    catch (Exception other)
                    {
                        entry.Error = Reasons.Preset;
                        skipped($"preset {id}: {Reasons.Detail(other)}");
                    }
                }

                d.Presets.Add(entry);
            }
            catch (Exception error)
            {
                if (p?.Encyclopedia is { } host && !host.IsEmpty)
                    d.Unsafe.Add(host.ToString());
                if (p?.Items is { Count: > 0 and <= 500 } rejected
                    && rejected.FirstOrDefault(r => r != null && r.Id == p.Parent)is { } hostItem
                    && Weapon(hostItem.Template, templates))
                {
                    var label = PresetLabel(p.Name, id);
                    d.InvalidPresets.Add(new LinkPreset
                    {
                        Id = id.ToString(),
                        Root = hostItem.Template.ToString(),
                        Name = label,
                        Error = error is FormatException ? error.Message : Reasons.Preset
                    });
                }

                skipped($"preset {id}: {Reasons.Detail(error)}");
            }
        }
    }

    static Stack Demand(Stack s)
    {
        if (string.IsNullOrWhiteSpace(s.Id)
            || s.Id == "000000000000000000000000"
            || !double.IsFinite(s.Count)
            || s.Count <= 0
            || s.Count > 9007199254740991d)
            throw new FormatException("Invalid item or amount");
        return s;
    }

    static double Seconds(double seconds) => double.IsFinite(seconds) && seconds >= 0 && seconds < int.MaxValue ? seconds : 0;
    static long Money(double? value) => value is> 0 and < 100000000000000 ? (long)value.Value : 0;
    public static LinkData Build(
        IReadOnlyDictionary<MongoId, TemplateItem> items,
        HandbookBase? handbook,
        IEnumerable<HideoutProduction> crafts,
        IEnumerable<HideoutArea> areas,
        IEnumerable<KeyValuePair<MongoId, Trader>> traders,
        IEnumerable<Quest> quests,
        IReadOnlyDictionary<string, string>? madeBy,
        Action<string> skipped)
    {
        var d = new LinkData
        {
            Version = LinkData.Now
        };
        // one broken entry of some mod must not cost the rest
        void Each<T>(string what, IEnumerable<T>? all, Action<T> one)
        {
            foreach (var x in all?.ToList() ?? [])
                try
                {
                    one(x);
                }
                catch (Exception error)
                {
                    skipped($"{what}: {error.Message}");
                }
        }

        var mods = new Dictionary<string, int>();
        Each(
            "handbook category",
            handbook?.Categories,
            c => d.Categories[c.Id.ToString()] = c.ParentId is { } mongoId && !mongoId.IsEmpty ? mongoId.ToString() : "");
        Each(
            "handbook item",
            handbook?.Items,
            i => d.Items[i.Id.ToString()] = new LinkItem { Category = i.ParentId.ToString(), Price = Money(i.Price) });
        foreach (var(id, mod)in madeBy ?? new Dictionary<string, string>())
        {
            if (!mods.TryGetValue(mod, out var n))
            {
                mods[mod] = n = d.Mods.Count;
                d.Mods.Add(mod);
            }

            if (!d.Items.TryGetValue(id, out var linkItem))
                d.Items[id] = linkItem = new LinkItem();
            linkItem.Mod = n;
        }

        Each("craft", crafts, c => d.Crafts.Add(Craft(c)));
        // a mod can put the same station into both lists of the server
        var stages = new HashSet<(int area, int level)>();
        Each("hideout area", areas, a => Each("upgrade", a.Stages, pair =>
        {
            if (Upgrade(a, pair.Key, pair.Value)is { } linkUpgrade && stages.Add((linkUpgrade.Area, linkUpgrade.Level)))
                d.Upgrades.Add(linkUpgrade);
        }));
        Each("trader", traders, t => Offers(t.Key.ToString(), t.Value, d, skipped));
        var asks = new Asked(items);
        Each("quest", quests, q =>
        {
            if (OfQuest(q, asks, skipped)is { } linkQuest)
                d.Quests.Add(linkQuest);
        });
        Fits(items, d, skipped);
        return d;
    }

    static LinkCraft Craft(HideoutProduction c)
    {
        var linkCraft = new LinkCraft
        {
            Id = c.Id.ToString(),
            Area = (int)c.AreaType,
            Seconds = Seconds(c.ProductionTime),
            Locked = c.Locked,
            Out = new Stack
            {
                Id = c.EndProduct.ToString(),
                Count = Math.Max(1, c.Count)
            }
        };
        foreach (var requirement in c.Requirements ?? [])
            switch (requirement.Type)
            {
                case "Item":
                    linkCraft.In.Add(new Stack
                    {
                        Id = requirement.TemplateId.ToString()!,
                        Count = requirement.Count ?? 1,
                        Fir = requirement.IsSpawnedInSession == true
                    });
                    break;
                case "Tool":
                    linkCraft.In.Add(new Stack
                    {
                        Id = requirement.TemplateId.ToString()!,
                        Count = requirement.Count ?? 1,
                        Kind = "tool"
                    });
                    break;
                case "Resource":
                    linkCraft.In.Add(new Stack
                    {
                        Id = requirement.TemplateId.ToString()!,
                        Count = requirement.Resource ?? 1,
                        Kind = "resource"
                    });
                    break;
                case "Area":
                    if (requirement.AreaType == linkCraft.Area)
                        linkCraft.Level = requirement.RequiredLevel ?? 0;
                    break;
                case "QuestComplete":
                    linkCraft.Quest = requirement.QuestId?.ToString();
                    break;
            }

        Demand(linkCraft.Out);
        foreach (var stack in linkCraft.In)
            Demand(stack);
        return linkCraft;
    }

    static LinkUpgrade? Upgrade(HideoutArea a, string level, Stage s)
    {
        var linkUpgrade = new LinkUpgrade
        {
            Area = (int)a.Type,
            Level = int.Parse(level),
            Seconds = Seconds(s.ConstructionTime)
        };
        foreach (var stageRequirement in s.Requirements ?? [])
            if (stageRequirement.Type is "Item" or "Tool")
                linkUpgrade.In.Add(new Stack
                {
                    Id = stageRequirement.TemplateId.ToString(),
                    Count = stageRequirement.Count ?? 1,
                    Fir = stageRequirement.IsSpawnedInSession == true
                });
        foreach (var part in linkUpgrade.In)
            Demand(part);
        return linkUpgrade.In.Count > 0 ? linkUpgrade : null;
    }

    static void Offers(string id, Trader t, LinkData d, Action<string> skipped)
    {
        var name = t.Base?.Nickname;
        if (string.IsNullOrWhiteSpace(name))
            name = t.Base?.Name;
        d.Traders[id] = string.IsNullOrWhiteSpace(name) ? id : name;
        var traderAssort = t.Assort;
        if (traderAssort?.BarterScheme == null || traderAssort.Items == null)
            return;
        var lockedBy = new Dictionary<MongoId, string>();
        foreach (var state in t.QuestAssort?.Values ?? Enumerable.Empty<Dictionary<MongoId, MongoId>>())
            foreach (var(offer, quest)in state ?? [])
                lockedBy.TryAdd(offer, quest.ToString());
        var things = new Dictionary<MongoId, Item>();
        foreach (var i in traderAssort.Items)
            if (i != null)
                things.TryAdd(i.Id, i);
        foreach (var(key, ways)in traderAssort.BarterScheme)
        {
            if (!things.TryGetValue(key, out var what))
                continue; // an offer of nothing, the game does not show it either
            foreach (var way in ways ?? [])
                try
                {
                    if (way is not { Count: > 0 })
                        throw new FormatException("missing price");
                    var row = new LinkOffer
                    {
                        Trader = id,
                        Level = traderAssort.LoyalLevelItems != null && traderAssort.LoyalLevelItems.TryGetValue(key, out var l)
                            ? l
                            : 1,
                        Quest = lockedBy.GetValueOrDefault(key),
                        Limit = what.Upd?.BuyRestrictionMax is { } m ? (int)m : 0,
                        Out = new Stack
                        {
                            Id = what.Template.ToString()
                        },
                        In = way.Select(b => new Stack
                        {
                            Id = b.Template.ToString(),
                            Count = b.Count ?? 1,
                            Kind = b.OnlyFunctional == true ? "whole" : b.Level is> 0 ? "level " + b.Level : null
                        }).ToList()
                    };
                    Demand(row.Out);
                    foreach (var cost in row.In)
                        Demand(cost);
                    d.Offers.Add(row);
                }
                catch (Exception error)
                {
                    skipped($"offer {key}: {error.Message}");
                }
        }
    }

    // what is brought, left somewhere, sold or built for a quest
    static readonly HashSet<string> Brings =
    [
        "HandoverItem",
        "FindItem",
        "LeaveItemAtLocation",
        "PlaceBeacon",
        "WeaponAssembly",
        "SellItemToTrader",
        "HasItem"
    ];
    // "Sell any 75 items": a condition that takes more than a third of all items says nothing about one of them. The largest
    // real groups have about 170 of 5,900, the lists for anything more than 3,900
    public static int MostOfAll(IReadOnlyDictionary<MongoId, TemplateItem> items)
        => Math.Max(300, items.Values.Count(i => i?.Type == "Item") / 3);
    // what a condition names: classes become the items in them, what is not there is left out, and what takes nearly everything
    // of its sort says nothing about one item
    sealed class Asked(IReadOnlyDictionary<MongoId, TemplateItem> items)
    {
        internal readonly int Most = MostOfAll(items);
        readonly Dictionary<MongoId, List<MongoId>> below = Below(items);
        readonly Dictionary<MongoId, int> least = [];
        List<(MongoId id, string caliber)>? rounds;
        static Dictionary<MongoId, List<MongoId>> Below(IReadOnlyDictionary<MongoId, TemplateItem> items)
        {
            var lookup = new Dictionary<MongoId, List<MongoId>>();
            foreach (var(id, i)in items)
                if (i != null)
                {
                    if (!lookup.TryGetValue(i.Parent, out var mongoIds))
                        lookup[i.Parent] = mongoIds = [];
                    mongoIds.Add(id);
                }

            return lookup;
        }

        internal List<MongoId> Real(IEnumerable<string?>? ids)
        {
            var all = new List<MongoId>();
            var seen = new HashSet<MongoId>();
            var open = new Queue<MongoId>((ids ?? []).Where(i => i != null && MongoId.IsValidMongoId(i)).Select(i => (MongoId)i!));
            while (open.TryDequeue(out var id))
                if (seen.Add(id) && items.TryGetValue(id, out var templateItem) && templateItem != null)
                    if (templateItem.Type != "Node")
                        all.Add(id);
                    else
                        foreach (var mongoId in below.GetValueOrDefault(id) ?? [])
                            open.Enqueue(mongoId);
            return all;
        }

        // more than half of all guns, parts or gear: any will do. A whole class, like all assault rifles, is a third
        internal bool Any(List<MongoId> ids, MongoId sort)
        {
            if (!least.TryGetValue(sort, out var n))
                least[sort] = n = Math.Max(40, Real([sort.ToString()]).Count / 2);
            return ids.Count > n;
        }

        internal List<MongoId> OfCaliber(IEnumerable<string>? calibers)
        {
            if (calibers?.ToHashSet()is not { Count: > 0 } want)
                return[];
            rounds ??= items.Where(i => i.Value?.Type != "Node"
                && i.Value?.Properties?.Caliber is { Length: > 0 }
                && Under(i.Value.Parent, Rounds, items)).Select(i => (i.Key, i.Value.Properties!.Caliber!)).ToList();
            return rounds.Where(r => want.Contains(r.caliber)).Select(r => r.id).ToList();
        }
    }

    static readonly MongoId Guns = SPTarkov.Server.Core.Models.Enums.BaseClasses.WEAPON,
        Parts = "5448fe124bdc2da5018b4567",
        Gear = "543be5f84bdc2dd4348b456a";
    static Stack? Need(QuestCondition c, List<MongoId> ids, string kind, double count)
        => ids.Count == 0
            ? null
            : Demand(new Stack
            {
                Id = ids[0].ToString(),
                Any = ids.Count > 1 ? ids.Select(i => i.ToString()).ToList() : null,
                Count = count > 0 ? count : 1,
                Kind = kind,
                From = c.Id.ToString()
            });
    // one of these sets, each of them whole. What is in all of them is needed in any case
    static IEnumerable<Stack?> Sets(QuestCondition c, Asked asks, IEnumerable<List<string>>? sets, string kind, MongoId sort)
    {
        var all = (sets ?? []).Select(s => asks.Real(s)).Where(s => s.Count > 0).ToList();
        if (all.Count == 0)
            yield break;
        var always = all[0].Where(i => all.All(s => s.Contains(i))).ToList();
        foreach (var i in always)
            yield return Need(c, [i], kind, c.Value ?? 1);
        var other = all.SelectMany(s => s).Distinct().Except(always).ToList();
        if (!asks.Any(other, sort))
            yield return Need(c, other, kind, c.Value ?? 1);
    }

    // what is used or worn while something is done, and what a gun that is built must have on it
    static IEnumerable<Stack?> Used(QuestCondition c, Asked asks)
    {
        if (c.ConditionType == "WeaponAssembly")
        {
            foreach (var i in asks.Real(c.ContainsItems))
                yield return Need(c, [i], "part", 1);
            foreach (var sort in c.HasItemFromCategory ?? [])
            {
                var ids = asks.Real([sort]);
                if (!asks.Any(ids, Parts))
                    yield return Need(c, ids, "part", 1);
            }
        }

        foreach (var s in c.Counter?.Conditions ?? [])
        {
            if (s == null)
                continue;
            if (s.ConditionType is "Kills" or "Shots")
            {
                var kind = s.ConditionType == "Kills" ? "kill" : "hit";
                var guns = asks.Real(s.Weapon);
                if (!asks.Any(guns, Guns))
                    yield return Need(c, guns, kind, c.Value ?? 1);
                foreach (var p in Sets(c, asks, s.WeaponModsInclusive, "part", Parts))
                    yield return p;
                yield return Need(c, asks.OfCaliber(s.WeaponCaliber), kind, c.Value ?? 1);
            }
            else if (s.ConditionType == "Equipment")
                foreach (var p in Sets(c, asks, s.EquipmentInclusive, "wear", Gear))
                    yield return p;
        }
    }

    static LinkQuest? OfQuest(Quest q, Asked asks, Action<string> skipped)
    {
        var most = asks.Most;
        var linkQuest = new LinkQuest
        {
            Id = q.Id.ToString(),
            Trader = q.TraderId.ToString()
        };
        var seen = new Dictionary<string, Stack>();
        foreach (var questCondition in (q.Conditions?.AvailableForFinish ?? []).Where(c => c != null).OrderBy(c => c.ConditionType
            == "FindItem"))
            try
            {
                foreach (var used in Used(questCondition, asks))
                    if (used != null)
                        linkQuest.In.Add(used);
                if (!Brings.Contains(questCondition.ConditionType))
                    continue;
                var ids = (questCondition.Target?.List ?? (questCondition.Target?.Item is { } one ? [one] : []))
                    .Where(MongoId.IsValidMongoId)
                    .Distinct()
                    .ToList();
                if (ids.Count == 0 || ids.Count > most)
                    continue;
                var key = string.Join(",", ids.Order());
                if (questCondition.ConditionType == "FindItem" && seen.TryGetValue(key, out var handed))
                {
                    handed.Fir |= questCondition.OnlyFoundInRaid == true;
                    continue;
                } // "find" goes before "hand over" of the same thing

                var stack = new Stack
                {
                    Id = ids[0],
                    Any = ids.Count > 1 ? ids : null,
                    Count = questCondition.Value ?? 1,
                    Fir = questCondition.OnlyFoundInRaid == true,
                    Kind = questCondition.ConditionType switch
                    {
                        "LeaveItemAtLocation" or "PlaceBeacon" => "place",
                        "WeaponAssembly" => "build",
                        "SellItemToTrader" => "sell",
                        "FindItem" => "find",
                        "HasItem" => "have",
                        _ => null
                    },
                    From = questCondition.Id.ToString()
                };
                if (stack.Count == 0 && questCondition.ConditionType == "FindItem")
                    stack.Count = 1;
                linkQuest.In.Add(Demand(stack));
                seen.TryAdd(key, stack);
            }
            catch (Exception error)
            {
                skipped($"quest {linkQuest.Id}: {error.Message}");
            }

        foreach (var(when, rewards)in q.Rewards ?? [])
            foreach (var r in rewards ?? [])
                try
                {
                    if (r.Type != SPTarkov.Server.Core.Models.Enums.RewardType.Item || r.Items is not { Count: > 0 })
                        continue;
                    var root = r.Items.FirstOrDefault(i => i != null && i.Id.ToString() == r.Target)
                        ?? r.Items.First(i => i != null);
                    linkQuest.Out.Add(Demand(new Stack
                    {
                        Id = root.Template.ToString(),
                        Count = r.Value ?? root.Upd?.StackObjectsCount ?? 1,
                        Kind = when == "Started" ? "start" : when == "Fail" ? "fail" : null,
                        Fir = r.FindInRaid == true
                    }));
                }
                catch (Exception error)
                {
                    skipped($"quest reward {linkQuest.Id}: {error.Message}");
                }

        return linkQuest.In.Count + linkQuest.Out.Count > 0 ? linkQuest : null;
    }

    // Some of the game's quests have no name. Most of them are steps of a story chapter, and the player only ever sees the
    // chapter:
    // they become one line of it. What the game never shows is left out. A mod's quest always stays
    // vanilla: the ids that the game itself has, null: not known. Says how many became a chapter's, got a name from another
    // language, were left out and stay without one
    public static (int steps, int other, int gone, int bare) Name(
        LinkData d,
        IEnumerable<Quest> quests,
        IReadOnlySet<string>? vanilla,
        Func<string, string?> name,
        Func<string, string?> elsewhere)
    {
        var all = quests.Where(q => q != null).ToList();
        var said = all.ToDictionary(q => q.Id.ToString(), q => name(q.Id.ToString()), StringComparer.Ordinal);
        if (said.Values.All(string.IsNullOrWhiteSpace))
            return default; // no words at all: nothing can be told
        bool Bare(string? id) => id != null && said.TryGetValue(id, out var nameN) && string.IsNullOrWhiteSpace(nameN);
        var chapter = new Dictionary<string, Quest>(StringComparer.Ordinal);
        foreach (var quest in all.Where(q => q.IsStoryQuest == true && !Bare(q.Id.ToString())))
            foreach (var questCondition in quest.Conditions?.AvailableForFinish ?? [])
                if (questCondition?.ConditionType == "Quest")
                    foreach (var text in questCondition.Target?.List ?? (questCondition.Target?.Item is { } one ? [one] : []))
                        if (Bare(text))
                            chapter.TryAdd(text, quest);
        string? Home(string? id) => id != null && chapter.TryGetValue(id, out var quest) ? quest.Id.ToString() : id;
        foreach (var linkCraft in d.Crafts)
            linkCraft.Quest = Home(linkCraft.Quest);
        foreach (var linkOffer in d.Offers)
            linkOffer.Quest = Home(linkOffer.Quest);
        int other = 0, gone = 0, bare = 0;
        foreach (var id in said.Keys.Where(k => Bare(k) && !chapter.ContainsKey(k)).ToList())
        {
            if (elsewhere(id)is { } nameN && !string.IsNullOrWhiteSpace(nameN))
            {
                said[id] = nameN;
                other++;
                foreach (var linkQuest in d.Quests.Where(l => l.Id == id))
                    linkQuest.Name = nameN;
            }
            else if (vanilla?.Contains(id) == true)
                gone++;
            else
                bare++;
        }

        var left = new List<LinkQuest>();
        var books = new Dictionary<string, LinkQuest>(StringComparer.Ordinal);
        foreach (var linkQuest in d.Quests)
        {
            if (chapter.TryGetValue(linkQuest.Id, out var quest))
            {
                var id = quest.Id.ToString();
                if (!books.TryGetValue(id, out var book))
                {
                    books[id] = book = new LinkQuest
                    {
                        Id = id,
                        Name = said[id]
                    };
                    left.Add(book);
                }

                Join(book.In, linkQuest.In);
                Join(book.Out, linkQuest.Out);
            }
            else if (!Bare(linkQuest.Id) || vanilla?.Contains(linkQuest.Id) != true)
                left.Add(linkQuest);
        }

        foreach (var linkQuestB in books.Values)
        {
            var given = linkQuestB.In.Where(s => s.Kind is null or "place").Select(Things).ToHashSet();
            linkQuestB.In.RemoveAll(s => s.Kind == "find" && given.Contains(Things(s)));
        }

        d.Quests = left;
        return (chapter.Count, other, gone, bare);
    }

    static string Things(Stack s) => string.Join(",", s.Ids().Order(StringComparer.Ordinal));
    // the ways through a chapter ask for the same things: the most that one step wants, not the sum of all
    static void Join(List<Stack> book, List<Stack> step)
    {
        foreach (var g in step.GroupBy(s => (s.Kind, Things(s))).ToList())
        {
            var s = g.First();
            s.Count = g.Sum(x => x.Count);
            s.Fir = g.Any(x => x.Fir);
            if (book.FirstOrDefault(x => x.Kind == s.Kind && Things(x) == g.Key.Item2)is not { } had)
            {
                book.Add(s);
                continue;
            }

            had.Count = Math.Max(had.Count, s.Count);
            had.Fir |= s.Fir;
        }
    }

    // a filter may name a whole class. Broken mods can put classes into themselves or into each other: every class is looked at
    // once
    const int MostParts = 3_000_000;
    static void Fits(IReadOnlyDictionary<MongoId, TemplateItem> items, LinkData d, Action<string> skipped)
    {
        var all = items.Where(i => i.Value != null).ToList();
        var below = new Dictionary<MongoId, List<MongoId>>();
        foreach (var(id, i)in all)
        {
            if (!below.TryGetValue(i.Parent, out var mongoIds))
                below[i.Parent] = mongoIds = [];
            mongoIds.Add(id);
        }

        var number = new Dictionary<MongoId, int>();
        int N(MongoId id)
        {
            if (!number.TryGetValue(id, out var n))
            {
                number[id] = n = d.Ids.Count;
                d.Ids.Add(id.ToString());
            }

            return n;
        }

        var known = new Dictionary<MongoId, List<int>>();
        var parts = 0;
        List<int> Real(MongoId id)
        {
            if (known.TryGetValue(id, out var r))
                return r;
            r = [];
            var seen = new HashSet<MongoId>
            {
                id
            };
            var open = new Stack<MongoId>();
            open.Push(id);
            while (open.TryPop(out var at))
            {
                if (!items.TryGetValue(at, out var templateItem) || templateItem == null)
                    continue;
                if (templateItem.Type != "Node")
                {
                    r.Add(N(at));
                    continue;
                }

                if (below.TryGetValue(at, out var mongoIds))
                    for (var n = mongoIds.Count - 1; n >= 0; n--)
                        if (seen.Add(mongoIds[n]))
                            open.Push(mongoIds[n]);
            }

            return known[id] = r;
        }

        foreach (var(key, i)in all)
        {
            if (i.Type == "Node" || i.Properties is not { } templateItemProperties)
                continue;
            try
            {
                var set = new HashSet<int>();
                foreach (var slot in (templateItemProperties.Slots ?? []).Concat(templateItemProperties.Chambers ?? []).Concat(templateItemProperties.Cartridges
                    ?? []))
                    foreach (var slotFilter in slot?.Properties?.Filters ?? [])
                        foreach (var id in slotFilter?.Filter ?? [])
                            set.UnionWith(Real(id));
                if (set.Count == 0)
                    continue;
                if ((parts += set.Count) > MostParts)
                {
                    skipped("too many fitting parts, the rest is left out");
                    return;
                }

                d.Fits[N(key)] = set.ToList();
                if (Under(key, SPTarkov.Server.Core.Models.Enums.BaseClasses.REVOLVER, items)
                    && templateItemProperties.Slots?.FirstOrDefault(s => s?.Name == "mod_magazine")?.Properties?.Filters?.FirstOrDefault()?.Filter?.FirstOrDefault()is { } drum
                    && items.ContainsKey(drum))
                    d.Cylinders[N(key)] = N(drum);
            }
            catch (Exception error)
            {
                skipped($"what fits on {key}: {error.Message}");
            }
        }
    }

    // what the client needs to know about every item's looks. Returns a number for all of them
    public static ulong Looks(LinkData d, IReadOnlyDictionary<MongoId, TemplateItem> items)
    {
        ulong appearance = 14695981039346656037UL;
        void Field(string? text)
        {
            if (text != null)
                foreach (var c in text)
                    appearance = unchecked((appearance ^ c) * 1099511628211UL);
            appearance = unchecked((appearance ^ 255UL) * 1099511628211UL);
        }

        foreach (var(id, item)in items)
        {
            if (item == null || item.Type == "Node")
                continue;
            var key = id.ToString();
            d.Items.TryAdd(key, new LinkItem());
            var templateItemProperties = item.Properties;
            if (templateItemProperties == null || templateItemProperties.StackMaxSize <= 0)
                d.Unsafe.Add(key);
            else
                try
                {
                    Facts(d.Items[key], id, item, templateItemProperties, items);
                }
                catch (Exception)
                {
                } // only tags are missing then

            if (Handless(id, templateItemProperties, items))
            {
                d.Hidden.Add(key);
                d.Unsafe.Add(key);
            }

            Field(key);
            Field(item.Name);
            Field(item.Parent.ToString());
            Field(templateItemProperties?.Prefab?.Path);
            Field(templateItemProperties?.Prefab?.Rcid);
            Field(templateItemProperties?.Width.ToString());
            Field(templateItemProperties?.Height.ToString());
            Field(templateItemProperties?.StackMaxSize.ToString());
            Field(templateItemProperties?.CanSellOnRagfair.ToString());
        }

        return appearance;
    }

    // A gun that loads magazines and has no place for one. The game's test item with this has no setup for the hands, so the
    // player stays stuck with it
    internal static bool Handless(MongoId id, TemplateItemProperties? p, IReadOnlyDictionary<MongoId, TemplateItem> items)
        => p?.ReloadMode == SPTarkov.Server.Core.Models.Enums.ReloadMode.ExternalMagazine
            && !(p.Slots ?? []).Any(s => s?.Name == "mod_magazine")
            && Under(id, SPTarkov.Server.Core.Models.Enums.BaseClasses.WEAPON, items);

    static bool Under(MongoId id, MongoId above, IReadOnlyDictionary<MongoId, TemplateItem> items)
    {
        for (var n = 0; n < 64 && !id.IsEmpty; n++)
        {
            if (id == above)
                return true;
            if (!items.TryGetValue(id, out var templateItem) || templateItem == null)
                break;
            id = templateItem.Parent;
        }

        return false;
    }

    static readonly MongoId Rounds = "5485a8684bdc2da71d8b4567";
    // what the search has tags for. Magazines, barrels, receivers and boxes have the caliber of most of the rounds that go in
    static void Facts(
        LinkItem to,
        MongoId id,
        TemplateItem item,
        TemplateItemProperties p,
        IReadOnlyDictionary<MongoId, TemplateItem> items)
    {
        static string? Word(string? s) => string.IsNullOrWhiteSpace(s) || s.Length > 40 ? null : s;
        if (Under(item.Parent, Rounds, items))
            to.Caliber = Word(p.Caliber);
        else if (Under(item.Parent, SPTarkov.Server.Core.Models.Enums.BaseClasses.WEAPON, items))
        {
            to.Caliber = Word(p.AmmoCaliber);
            if (p.WeapFireType is { Count: > 0 } fire)
                to.Fire = Word(string.Join(" ", fire));
        }
        else
        {
            var holds = (p.Cartridges ?? [])
                .Concat(p.Chambers ?? [])
                .SelectMany(s => s?.Properties?.Filters ?? [])
                .Concat((p.StackSlots ?? []).SelectMany(s => s?.Properties?.Filters ?? []));
            to.Caliber = holds.SelectMany(f => f?.Filter ?? [])
                .Take(400)
                .Select(r => items.TryGetValue(r, out var templateItem)
                    && templateItem?.Properties is { } round
                    && Under(templateItem.Parent, Rounds, items)
                    ? Word(round.Caliber)
                    : null)
                .Where(c => c != null)
                .GroupBy(c => c)
                .OrderByDescending(g => g.Count())
                .ThenBy(g => g.Key, StringComparer.Ordinal)
                .FirstOrDefault()?.Key;
        }

        // a vest is worth what its best plate or sewn in part is
        var armor = p.ArmorClass ?? 0;
        foreach (var slotFilter in (p.Slots ?? []).SelectMany(s => s?.Properties?.Filters ?? []))
            if (slotFilter?.Plate is { } plate && items.TryGetValue(plate, out var templateItem))
                armor = Math.Max(armor, templateItem?.Properties?.ArmorClass ?? 0);
        if (armor is> 0 and <= 6)
            to.Armor = (int)armor;
    }

    // a number for everything the links are made of. Another number: something is really different. Takes a few milliseconds,
    // the links themselves far more
    public static ulong Mark(
        IReadOnlyDictionary<MongoId, TemplateItem> items,
        HandbookBase? handbook,
        IEnumerable<HideoutProduction>? crafts,
        IEnumerable<HideoutArea>? areas,
        IEnumerable<KeyValuePair<MongoId, Trader>> traders,
        IEnumerable<Quest> quests)
    {
        var h = 14695981039346656037UL;
        void Add(ulong v)
        {
            h = (h ^ v) * 1099511628211UL;
            h ^= h >> 29;
        }

        void Id(MongoId? i)
        {
            if (i is { } x)
                Text(x.ToString());
            else
                Add(1);
        }

        void Text(string? s)
        {
            Add((ulong)(s?.Length ?? 0));
            if (s != null)
                foreach (var c in s)
                    h = (h ^ c) * 1099511628211UL;
        }

        void Num(double? v) => Add(BitConverter.DoubleToUInt64Bits(v ?? -1));
        foreach (var(id, i)in items)
        {
            Id(id);
            if (i == null)
            {
                Add(2);
                continue;
            }

            Id(i.Id);
            Id(i.Parent);
            Text(i.Type);
            Text(i.Name);
            if (i.Properties is not { } templateItemProperties)
            {
                Add(3);
                continue;
            }

            Num(templateItemProperties.Width);
            Num(templateItemProperties.Height);
            Num(templateItemProperties.StackMaxSize);
            Text(templateItemProperties.Prefab?.Path);
            Text(templateItemProperties.Prefab?.Rcid);
            Text(templateItemProperties.CanSellOnRagfair.ToString());
            Add(templateItemProperties.QuestItem == true ? 1UL : 0);
            Text(templateItemProperties.Caliber);
            Text(templateItemProperties.AmmoCaliber);
            Num(templateItemProperties.ArmorClass);
            foreach (var text in templateItemProperties.WeapFireType ?? [])
                Text(text);
            foreach (var stackSlot in templateItemProperties.StackSlots ?? [])
                foreach (var slotFilter in stackSlot?.Properties?.Filters ?? [])
                    foreach (var x in slotFilter?.Filter ?? [])
                        Id(x);
            foreach (var slot in templateItemProperties.Slots ?? [])
                foreach (var slotFilter in slot?.Properties?.Filters ?? [])
                    if (slotFilter?.Plate is { } plate)
                        Id(plate);
            // the names and what must be there decide whether a build is a good one
            foreach (var slots in new[]
            {
                templateItemProperties.Slots,
                templateItemProperties.Chambers,
                templateItemProperties.Cartridges
            }

            )
            {
                Add(4);
                foreach (var slot in slots ?? [])
                {
                    Text(slot?.Name);
                    Add(slot?.Required == true ? 1UL : 0);
                }
            }

            foreach (var slot in (templateItemProperties.Slots ?? []).Concat(templateItemProperties.Chambers ?? []).Concat(templateItemProperties.Cartridges
                ?? []))
                foreach (var slotFilter in slot?.Properties?.Filters ?? [])
                    if (slotFilter?.Filter is { } mongoIds)
                    {
                        Add((ulong)mongoIds.Count);
                        var sum = 0UL;
                        foreach (var x in mongoIds)
                            sum += (ulong)x.GetHashCode() * 0x9E3779B97F4A7C15UL;
                        Add(sum);
                    }
        }

        foreach (var handbookCategory in handbook?.Categories ?? [])
        {
            if (handbookCategory == null)
                continue;
            Id(handbookCategory.Id);
            Id(handbookCategory.ParentId);
        }

        foreach (var i in handbook?.Items ?? [])
        {
            if (i == null)
                continue;
            Id(i.Id);
            Id(i.ParentId);
            Num(i.Price);
        }

        foreach (var hideoutProduction in crafts ?? [])
        {
            if (hideoutProduction == null)
                continue;
            Id(hideoutProduction.Id);
            Add((ulong)hideoutProduction.AreaType);
            Num(hideoutProduction.ProductionTime);
            Id(hideoutProduction.EndProduct);
            Num(hideoutProduction.Count);
            Add(hideoutProduction.Locked == true ? 1UL : 0);
            foreach (var requirement in hideoutProduction.Requirements ?? [])
            {
                if (requirement == null)
                {
                    Add(0);
                    continue;
                }

                Text(requirement.AreaType?.ToString());
                Text(requirement.Type);
                Text(requirement.TemplateId?.ToString());
                Num(requirement.Count);
                Num(requirement.Resource);
                Num(requirement.RequiredLevel);
                Text(requirement.QuestId?.ToString());
                Add(requirement.IsSpawnedInSession == true ? 1UL : 0);
            }
        }

        foreach (var hideoutArea in areas ?? [])
        {
            if (hideoutArea == null)
                continue;
            Add((ulong)hideoutArea.Type);
            foreach (var(level, stage)in hideoutArea.Stages ?? [])
            {
                Text(level);
                Num(stage?.ConstructionTime);
                foreach (var stageRequirement in stage?.Requirements ?? [])
                {
                    if (stageRequirement == null)
                    {
                        Add(0);
                        continue;
                    }

                    Add(stageRequirement.IsSpawnedInSession == true ? 1UL : 0);
                    Text(stageRequirement.Type);
                    Text(stageRequirement.TemplateId.ToString());
                    Num(stageRequirement.Count);
                }
            }
        }

        foreach (var(id, trader)in traders)
        {
            Id(id);
            Text(trader?.Base?.Name);
            Text(trader?.Base?.Nickname);
            if (trader?.Assort is not { } traderAssort)
                continue;
            foreach (var i in traderAssort.Items ?? [])
            {
                if (i == null)
                    continue;
                Id(i.Id);
                Id(i.Template);
                Num(i.Upd?.BuyRestrictionMax);
            }

            foreach (var(offer, level)in traderAssort.LoyalLevelItems ?? [])
            {
                Id(offer);
                Num(level);
            }

            foreach (var(offer, ways)in traderAssort.BarterScheme ?? [])
            {
                Id(offer);
                foreach (var way in ways ?? [])
                {
                    Add(86423);
                    foreach (var barterScheme in way ?? [])
                    {
                        if (barterScheme == null)
                        {
                            Add(0);
                            continue;
                        }

                        Id(barterScheme.Template);
                        Num(barterScheme.Count);
                        Num(barterScheme.Level);
                        Add(barterScheme.OnlyFunctional == true ? 1UL : 0);
                    }
                }
            }

            foreach (var state in trader.QuestAssort?.Values ?? Enumerable.Empty<Dictionary<MongoId, MongoId>>())
                foreach (var(offer, quest)in state ?? [])
                {
                    Id(offer);
                    Id(quest);
                }
        }

        foreach (var questQ in quests)
        {
            if (questQ == null)
                continue;
            Id(questQ.Id);
            Text(questQ.TraderId.ToString());
            foreach (var questCondition in questQ.Conditions?.AvailableForFinish ?? [])
            {
                if (questCondition == null)
                    continue;
                Text(questCondition.ConditionType);
                Num(questCondition.Value);
                Add(questCondition.OnlyFoundInRaid == true ? 1UL : 0);
                Text(questCondition.Target?.Item);
                foreach (var x in questCondition.Target?.List ?? [])
                    Text(x);
                Id(questCondition.Id);
                foreach (var x in questCondition.ContainsItems ?? [])
                    Text(x);
                Add(5);
                foreach (var x in questCondition.HasItemFromCategory ?? [])
                    Text(x);
                foreach (var counterCondition in questCondition.Counter?.Conditions ?? [])
                {
                    if (counterCondition == null)
                    {
                        Add(6);
                        continue;
                    }

                    Text(counterCondition.ConditionType);
                    foreach (var x in counterCondition.Weapon ?? [])
                        Text(x);
                    Add(7);
                    foreach (var x in counterCondition.WeaponCaliber ?? [])
                        Text(x);
                    foreach (var sets in new[]
                    {
                        counterCondition.WeaponModsInclusive,
                        counterCondition.EquipmentInclusive
                    }

                    )
                    {
                        Add(8);
                        foreach (var set in sets ?? [])
                        {
                            Add(9);
                            foreach (var x in set ?? [])
                                Text(x);
                        }
                    }
                }
            }

            foreach (var(when, rewards)in questQ.Rewards ?? [])
            {
                Text(when);
                foreach (var reward in rewards ?? [])
                {
                    if (reward == null)
                        continue;
                    Text(reward.Type.ToString());
                    Add(reward.FindInRaid == true ? 1UL : 0);
                    Text(reward.Target);
                    Num(reward.Value);
                    foreach (var i in reward.Items ?? [])
                        if (i != null)
                        {
                            Id(i.Id);
                            Id(i.Template);
                            Num(i.Upd?.StackObjectsCount);
                        }
                }
            }
        }

        return h;
    }
}
