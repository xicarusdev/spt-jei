// Makes the item for a raid as a whole thing, and looks at it once more before it is given.
using System;
using System.Collections.Generic;
using System.Linq;
using Comfort.Common;
using EFT;
using EFT.InventoryLogic;

namespace XicarusJei;

sealed partial class GiveGame
{
    static ItemFactory Factory => Singleton<ItemFactory>.Instance;
    static string NewId => MongoID.Generate(false).ToString();

    // ---- a whole item: guns as the game's standard build with full magazine and chamber, magazines full, ammo by the stack,
    // boxes full, armor with its sewn in plates ----
    // the only place where an item to give is made. A copy comes with everything that is in it
    bool quick, wear;
    // a copy has what the original has, so a box does not need to be full
    bool copy;
    public Item Make(Wish w)
    {
        copy = w.Copy != null;
        var id = w.Id;
        if (Data.Hidden(id))
            throw new Exception(Reasons.Useless);
        if (string.IsNullOrWhiteSpace(id) || Data.Broken(id))
            throw new InvalidOperationException("Lookup only");
        quick = w.Quick;
        wear = w.Equip;
        if (w.BuildId != null)
            return Own(PresetFactory.Prepare(w));
        if (quick && Factory.ItemTemplates[new MongoID(id)].StackMaxSize > 1)
        {
            w.Many = true;
            w.Round = null;
            w.Count = 0;
        }

        if (w.Copy != null || w.Round != null || w.Count != 0)
            return Own(ItemOptions.Make(w));
        var item = Builds.Of(id);
        var chosen = w.Round;
        if (chosen == "")
        {
            if (item.StackMaxSize > 1)
                throw new Exception("A stack cannot be empty");
            return Own(item);
        }

        if (item.TryCast<Weapon>()is { } gun)
            Load(gun, chosen, w.Count);
        else if (item.TryCast<Magazine>()is { } m)
        {
            if (chosen != null && !Goes(m, chosen))
                throw new Exception("This round does not fit");
            var round = chosen ?? Whole.Round(Inside(m), null, Rounds(m), r => Goes(m, r), _ => true);
            if (round != null)
                Fill(m, round, w.Count);
        }
        else if (item.TryCast<AmmoBox>()is { } box)
            Fill(box);
        else if (item.StackMaxSize > 1)
        {
            if (w.Count > 0)
                item.StackObjectsCount = Math.Min(w.Count, item.StackMaxSize);
            else if (w.Many || item.TryCast<Ammo>() != null || Hand.Making && item.TryCast<Money>() != null)
                item.StackObjectsCount = item.StackMaxSize;
        }
        else if (item.TryCast<CompoundItem>()is { } whole && Parts(item).Count == 1 && whole.Slots is { Length: > 0 })
        {
            var full = Factory.CreateAndFillItem(new MongoID(id));
            if (full != null)
                item = full;
        }
        else if (ItemOptions.Resource(item)is { max: > 0 } entry && entry.value != entry.max)
        {
            entry.set(entry.max);
            if (ItemOptions.Resource(item).value != entry.max)
                throw new Exception("Could not set amount");
        }

        return Own(item);
    }

    static Item Own(Item item)
    {
        // the hands would stay stuck with it
        if (item.TryCast<Weapon>()is { } gun
            && gun.Template.ReloadMode == Weapon.EReloadMode.ExternalMagazine
            && gun.GetMagazineSlot() == null)
            throw new Exception(Reasons.Useless);
        foreach (var itemP in Parts(item))
            itemP.SpawnedInSession = false; // not found in raid
        item.CurrentAddress = new ItemController(item, item.Id, item.ShortName, false, EOwnerType.Profile).CreateItemAddress();
        return item;
    }

    internal static List<Item> Parts(Item i)
    {
        // Check before descending. A malformed attachment graph must not recurse inside the game.
        var parts = new List<Item>();
        var seen = new HashSet<IntPtr>();
        void Visit(Item item, int depth)
        {
            if (item == null || depth > 30 || parts.Count >= 1000 || !seen.Add(item.Pointer))
                throw new InvalidOperationException("This build is broken");
            parts.Add(item);
            if (item.TryCast<ContainerCollection>()is not { } owner)
                return;
            var set = owner.Containers.GetEnumerator();
            var cursor = set.Cast<Il2CppSystem.Collections.IEnumerator>();
            int containers = 0;
            while (cursor.MoveNext())
            {
                if (++containers > 1000 || set.Current == null)
                    throw new InvalidOperationException("This container does not work");
                var iter = set.Current.Items.GetEnumerator();
                var children = iter.Cast<Il2CppSystem.Collections.IEnumerator>();
                while (children.MoveNext())
                    Visit(iter.Current, depth + 1);
            }
        }

        Visit(i, 0);
        return parts;
    }

    // the build may bring a magazine that already has rounds in it, or a barrel for another caliber than the gun's own template
    // says
    static void Load(Weapon gun, string chosen, int count)
    {
        var mag = gun.GetCurrentMagazine();
        var chambers = (gun.Chambers ?? Array.Empty<Slot>()).Where(s => s != null).ToList();
        var inside = chambers.Select(s => s.ContainedItem?.TemplateId.ToString())
            .Concat(mag == null ? Array.Empty<string>() : Inside(mag))
            .Where(r => r != null)
            .Distinct()
            .ToList();
        bool Chamber(string r) => chambers.All(s => s.CheckCompatibility(Ammo(r)));
        var round = Whole.Round(
            inside,
            gun.Template.defAmmo,
            mag != null ? Rounds(mag) : chambers.Count > 0 ? Rounds(chambers[0].Filters) : Array.Empty<string>(),
            r => Ammo(r) != null && (mag == null || Goes(mag, r)),
            Chamber);
        if (chosen != null)
        {
            if (!Chamber(chosen) || mag != null && !Goes(mag, chosen))
                throw new Exception("This round does not fit");
            round = chosen;
        }

        if (round == null)
            return; // nothing fits both: it comes as it was built
        if (mag != null)
            Fill(mag, round, count);
        foreach (var slot in chambers)
            if (slot.ContainedItem == null)
                Put(slot, round);
    }

    static Item Ammo(string id)
    {
        try
        {
            return string.IsNullOrEmpty(id) || !Factory.ItemTemplates.ContainsKey(new MongoID(id))
                ? null
                : Factory.CreateItem(NewId, id, null)?.TryCast<Ammo>();
        }
        catch (Exception error)
        {
            Runner.Trouble("round " + id, error);
            return null;
        }
    }

    static bool Goes(Magazine m, string round)
    {
        var a = Ammo(round);
        if (a == null)
            return false;
        return m.TryCast<CylinderMagazine>()is { } cylinderMagazine
            ? cylinderMagazine.Camoras.All(s => s.CheckCompatibility(a))
            : m.Cartridges.CheckCompatibility(a);
    }

    static IEnumerable<string> Inside(Magazine m)
        => Parts(m).Where(p => p.TryCast<Ammo>() != null).Select(p => p.TemplateId.ToString()).Distinct().ToList();
    static IEnumerable<string> Rounds(Magazine m)
        => Rounds(m.TryCast<CylinderMagazine>()is { } cylinderMagazine
            ? cylinderMagazine.Camoras.FirstOrDefault()?.Filters
            : m.Cartridges?.Filters);
    static IEnumerable<string> Rounds(IEnumerable<ItemFilter> filters)
    {
        if (filters == null)
            yield break;
        foreach (var f in filters)
            if (f?.Filter != null)
                foreach (var id in f.Filter)
                    yield return id.ToString();
    }

    static void Fill(Magazine m, string round, int count)
    {
        var most = count > 0 ? Math.Min(count, m.MaxCount) : m.MaxCount;
        if (m.TryCast<CylinderMagazine>()is { } cylinderMagazine)
        {
            foreach (var slot in cylinderMagazine.Camoras)
                if (slot.ContainedItem == null && most-- > 0)
                    Put(slot, round);
            return;
        }

        Fill(m.Cartridges, round, most, "magazine");
    }

    // its own round, as the server does it for the stash
    static void Fill(AmmoBox box)
    {
        var inside = box.Cartridges ?? throw new Exception("The box has no place for rounds");
        var round = Rounds(inside.Filters).FirstOrDefault() ?? throw new Exception("The box has no round");
        Fill(inside, round, inside.MaxCount, "box");
    }

    static void Fill(StackSlot into, string round, int most, string what)
    {
        for (var n = 0; n < 200 && into.Count < most; n++)
        {
            var item = Ammo(round) ?? throw new Exception("Round not found " + round);
            item.StackObjectsCount = Math.Min(most - into.Count, Math.Max(1, item.StackMaxSize));
            var put = into.Add(item, false);
            if (put.Failed)
                throw new Exception($"The {what} takes no more. " + put.Error);
        }

        if (into.Count < most)
            throw new Exception($"The {what} is not full");
    }

    static void Put(Slot s, string round)
    {
        var item = Ammo(round) ?? throw new Exception("Round not found " + round);
        item.StackObjectsCount = 1;
        var put = s.Add(item, false);
        if (put.Failed)
            throw new Exception($"{s.ID} takes no round. {put.Error}");
    }

    // ---- the finished item, as the core looks at it ----
    public string Wrong(Item item) => Whole.Wrong(See(item, 0));
    Part See(Item i, int deep)
    {
        if (i == null)
            return null;
        if (deep > 30)
            throw new Exception("Too many parts");
        var p = new Part
        {
            Id = i.Id,
            Template = i.TemplateId.ToString(),
            Name = Words.Plain(i.ShortName),
            Count = i.StackObjectsCount,
            Gun = i.TryCast<Weapon>() != null
        };
        if (i.ConflictingItems is { } never)
            p.Never = never.Select(n => n.ToString()).ToArray();
        void One(Slot s)
        {
            if (s == null || p.Holes.Any(h => h.Name == s.ID))
                return;
            var hole = new Hole
            {
                Name = s.ID,
                Needed = s.Required
            };
            if (s.ContainedItem is { } item)
                hole.In.Add((See(item, deep + 1), s.CheckCompatibility(item)));
            p.Holes.Add(hole);
        }

        if (i.TryCast<CompoundItem>()is { } whole && whole.Slots != null)
            foreach (var slot in whole.Slots)
                One(slot);
        if (i.TryCast<Weapon>()is { } gun && gun.Chambers != null)
            foreach (var slot in gun.Chambers)
                One(slot);
        var box = i.TryCast<AmmoBox>();
        if ((box != null
            ? box.Cartridges
            : i.TryCast<Magazine>()is { } magazine && magazine.TryCast<CylinderMagazine>() == null ? magazine.Cartridges : null)is { } inside)
        {
            var hole = new Hole
            {
                Name = inside.ID,
                Max = inside.MaxCount,
                Least = box != null && !copy ? inside.MaxCount : 0
            };
            var enumerator = inside.Items.GetEnumerator();
            var step = enumerator.Cast<Il2CppSystem.Collections.IEnumerator>();
            while (step.MoveNext())
                hole.In.Add((See(enumerator.Current, deep + 1), inside.CheckCompatibility(enumerator.Current)));
            p.Holes.Add(hole);
        }

        return p;
    }

    // ---- searched, by the game's own list of what this player has searched ----
    // UncoverContent and DiscoverItem are what the game does with everything the player brings into the raid. They tell nobody,
    // so there is
    // no sound and no experience. As the item is on that list before it moves, the game does not count it as found when it
    // arrives.
    static void Search(ActiveSearchController search, Item item)
    {
        if (search == null)
            throw new Exception("The game has no list of searched items. The item may need a search");
        search.UncoverContent(item);
        search.DiscoverItem(item);
    }

    // Its new place, and what the game put into it on the way. Gone into a stack that was there: nothing to do
    static void Settle(ActiveSearchController search, Item item)
    {
        if (item.CurrentAddress == null || search == null)
            return;
        if (!search.IsItemKnown(item, null))
            search.SetItemAsKnown(item, false);
        search.UncoverContent(item);
        item.RaiseRefreshEvent(true, true);
    }
}
