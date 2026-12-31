using System;
using System.Collections.Generic;
using System.Linq;
using Comfort.Common;
using EFT;
using EFT.InventoryLogic;

namespace XicarusJei;

internal static class ItemOptions
{
    static ItemFactory Factory => Singleton<ItemFactory>.Instance;

    static string Next() => MongoID.Generate(false).ToString();

    // Main thread. Only create a disposable build when a menu actually opens.
    internal static FillMenu For(string id)
    {
        try
        {
            var item = Builds.Of(id);
            if (item.QuestItem)
                return null;
            var loader = Feed.Of(item);
            if (loader != null)
                return loader.Menu();
            var resource = Resource(item);
            if (resource.max <= 1)
                return null;
            return new FillMenu
            {
                Key = "resource:" + id,
                Unit = resource.unit,
                Max = resource.max
            };
        }
        catch (Exception error)
        {
            Runner.Trouble("fill choices " + id, error);
            return null;
        }
    }

    // Called inside Giving after its gates. GiveGame.Own assigns the temporary owner.
    internal static FillMenu ForPreset(Item built)
    {
        var gun = built?.TryCast<Weapon>() ?? throw new InvalidOperationException("Not a weapon");
        if (gun.GetCurrentMagazine() == null && (gun.Chambers == null || gun.Chambers.Length == 0))
            return null;
        return Feed.Of(built)?.Menu();
    }

    internal static void LoadPreset(Item built, Wish w)
    {
        var gun = built?.TryCast<Weapon>() ?? throw new InvalidOperationException("Not a weapon");
        if (gun.GetCurrentMagazine() == null && (gun.Chambers == null || gun.Chambers.Length == 0))
        {
            if (!string.IsNullOrEmpty(w.Round) || w.Count != 0)
                throw new InvalidOperationException("No ammunition feed");
            w.Round = null;
            return;
        }

        var loader = Feed.Of(built);
        // Pass an explicit selection to the stash server, including the local default.
        w.Round ??= loader.Menu()?.DefaultRound ?? throw new InvalidOperationException("No compatible ammunition");
        loader.Apply(w.Round, w.Count);
    }

    internal static Item Make(Wish w)
    {
        if (w.Copy != null)
        {
            if (w.Copy is not Item original
                || original.CurrentAddress == null
                || original.TemplateId.ToString() != w.Id
                || w.Round != null
                || w.Count != 0)
                throw new InvalidOperationException("Cannot copy that item");
            return ItemCopy.Full(original);
        }

        var item = Builds.Of(w.Id);
        if (item.QuestItem || item.TemplateId.ToString() != w.Id)
            throw new InvalidOperationException("Unsupported item");
        var loader = Feed.Of(item);
        if (loader != null)
            loader.Apply(w.Round, w.Count);
        else if (w.Round != null)
            throw new InvalidOperationException("This item takes no ammunition");
        else if (Resource(item)is var resource && resource.max > 1)
        {
            int amount = FillRules.Amount(w.Count, resource.max);
            resource.set(amount);
            if (Resource(item).value != amount)
                throw new InvalidOperationException("Could not set amount");
        }
        else if (item.StackMaxSize > 1)
            item.StackObjectsCount = FillRules.Amount(w.Count, item.StackMaxSize);
        else
            throw new InvalidOperationException("This item has no adjustable amount");
        return item;
    }

    // HpPercent is in game units. For example a 60-unit drink at half has HpPercent 30.
    internal static (int max, string unit, float value, Action<int> set) Resource(Item item)
    {
        static int Max(float n) => n > 0 && n < int.MaxValue && n == MathF.Truncate(n) ? (int)n : 0;
        if (item.GetItemComponent<MedKitComponent>()is { } m)
            return (m.MaxHpResource, "HP", m.HpResource, n => m.HpResource = n);
        if (item.GetItemComponent<FoodDrinkComponent>()is { } f)
            return (Max(f.MaxResource), "units", f.HpPercent, n => f.HpPercent = n);
        if (item.GetItemComponent<RepairKitComponent>()is { } k)
            return (k._template.MaxRepairResource, "RP", k.Resource, n => k.Resource = n);
        if (item.GetItemComponent<ResourceComponent>()is { } r)
            return (Max(r.MaxResource), "units", r.Value, n => r.Value = n);
        return default;
    }

    sealed class Feed
    {
        readonly List<Slot> slots = new();
        readonly StackSlot stack;
        readonly string usual;
        readonly int max;

        internal static Feed Of(Item item)
        {
            var gun = item.TryCast<Weapon>();
            var mag = gun == null ? item.TryCast<Magazine>() : gun.GetCurrentMagazine();
            if (gun == null && mag == null)
                return null;
            return new Feed(gun, mag);
        }

        Feed(Weapon gun, Magazine mag)
        {
            // One total. Fill the chamber(s) first, then the magazine. Do not include a grenade launcher or a spare magazine.
            void Add(Slot s)
            {
                if (s == null)
                    throw new InvalidOperationException("A chamber is missing");
                if (slots.All(x => x.Pointer != s.Pointer))
                    slots.Add(s);
            }

            if (gun != null)
            {
                usual = gun.Template.defAmmo;
                if (gun.Chambers != null)
                    foreach (var chamber in gun.Chambers)
                        Add(chamber);
            }

            if (mag?.TryCast<CylinderMagazine>()is { } cylinder)
            {
                foreach (var chamber in cylinder.Camoras)
                    Add(chamber);
            }
            else if (mag != null)
                stack = mag.Cartridges ?? throw new InvalidOperationException("Missing magazine feed");
            max = checked(slots.Count + (stack?.MaxCount ?? 0));
            if (max is < 1 or > 4096)
                throw new InvalidOperationException("No supported ammunition feed");
        }

        static Ammo Cartridge(string id)
        {
            if (string.IsNullOrEmpty(id)
                || !Factory.ItemTemplates.TryGetValue(new MongoID(id), out var template)
                || template?.TryCast<AmmoTemplate>() == null
                || template.QuestItem)
                return null;
            var ammo = Factory.CreateItem(Next(), id, null)?.TryCast<Ammo>();
            if (ammo == null || ammo.IsUsed || ammo.TemplateId.ToString() != id)
                return null;
            return ammo;
        }

        bool Fits(Ammo a)
            => a != null && (stack == null || stack.CheckCompatibility(a)) && slots.All(s => s.CheckCompatibility(a));

        IEnumerable<string> Candidates()
        {
            foreach (var s in slots)
                if (s.ContainedItem != null)
                    yield return s.ContainedItem.TemplateId.ToString();
            if (stack != null)
            {
                var e = stack.Items.GetEnumerator();
                var it = e.Cast<Il2CppSystem.Collections.IEnumerator>();
                while (it.MoveNext())
                    yield return e.Current.TemplateId.ToString();
            }

            yield return usual;
            // Prefer the direct filters. Expand parent categories only when the first feed actually contains one.
            var filters = stack != null ? stack.Filters : slots[0].Filters;
            bool expand = filters == null || filters.Length == 0;
            if (filters != null)
            {
                foreach (var filter in filters)
                {
                    if (filter?.Filter == null)
                    {
                        expand = true;
                        continue;
                    }

                    foreach (var id in filter.Filter)
                    {
                        string key = id.ToString();
                        if (Factory.ItemTemplates.TryGetValue(new MongoID(key), out var t)
                            && t != null
                            && t.TryCast<AmmoTemplate>() == null)
                            expand = true;
                        yield return key;
                    }
                }
            }

            if (expand)
                foreach (var pair in Factory.ItemTemplates)
                    if (pair.Value?.TryCast<AmmoTemplate>() != null)
                        yield return pair.Key.ToString();
        }

        internal FillMenu Menu()
        {
            var menu = new FillMenu
            {
                Max = max,
                IsAmmo = true,
                Unit = "rounds"
            };
            foreach (var id in Candidates().Where(k => !string.IsNullOrEmpty(k)).Distinct(StringComparer.Ordinal))
            {
                try
                {
                    var ammo = Cartridge(id);
                    if (!Fits(ammo))
                        continue;
                    var ammoTemplate = ammo.AmmoTemplate;
                    var name = Words.Plain(id + " ShortName");
                    menu.Rounds.Add(new RoundOption
                    {
                        Id = id,
                        Name = string.IsNullOrEmpty(name) || name == id + " ShortName" ? ammoTemplate._name : name,
                        Caliber = ammoTemplate.Caliber,
                        Damage = ammoTemplate.Damage,
                        Penetration = ammoTemplate.PenetrationPower
                    });
                }
                catch (Exception error)
                {
                    Runner.Trouble("round choice " + id, error);
                }
            }

            if (menu.Rounds.Count == 0)
                return null;
            menu.Finish();
            return menu;
        }

        internal void Apply(string round, int count)
        {
            int wanted = FillRules.Load(round, count, max);
            Ammo probe = null;
            if (wanted != 0)
            {
                round ??= Menu()?.DefaultRound;
                probe = Cartridge(round);
                if (!Fits(probe))
                    throw new InvalidOperationException("This round does not fit");
            }

            // This build is detached. Remove its factory rounds (including mixed loads) before replaying the exact choice.
            foreach (var slot in slots)
            {
                if (slot.ContainedItem == null)
                    continue;
                if (slot.ContainedItem.TryCast<Ammo>() == null
                    || slot.RemoveItemWithoutRestrictions().Failed
                    || slot.ContainedItem != null)
                    throw new InvalidOperationException("Cannot empty a chamber");
            }

            if (stack != null)
            {
                int limit = max;
                while (stack.Last is { } old)
                    if (--limit < 0 || old.TryCast<Ammo>() == null || stack.Remove(old, false).Failed)
                        throw new InvalidOperationException("Cannot empty magazine");
                if (stack.Count != 0)
                    throw new InvalidOperationException("Incomplete unload");
            }

            int chambered = Math.Min(wanted, slots.Count);
            for (int i = 0; i < chambered; i++)
            {
                var ammo = Cartridge(round) ?? throw new InvalidOperationException("Missing round");
                ammo.StackObjectsCount = 1;
                if (slots[i].Add(ammo, false).Failed || slots[i].ContainedItem?.Id != ammo.Id)
                    throw new InvalidOperationException("Cannot load a chamber");
            }

            if (stack != null)
            {
                foreach (int n in FillRules.Stacks(wanted - chambered, probe?.StackMaxSize ?? 1))
                {
                    var ammo = Cartridge(round) ?? throw new InvalidOperationException("Missing round");
                    ammo.StackObjectsCount = n;
                    if (stack.Add(ammo, false).Failed)
                        throw new InvalidOperationException("Cannot load magazine");
                }

                if (stack.Count != wanted - chambered)
                    throw new InvalidOperationException("Incomplete load");
            }
        }
    }
}
