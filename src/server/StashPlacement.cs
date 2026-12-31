#nullable enable
using SPTarkov.Server.Core.Extensions;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;

namespace XicarusJei;

internal sealed partial class StashPlan
{
    // The client proposes one address. Never substitute a nearby cell, another stack or a different slot.
    void Exact(PmcData pmc, MongoId stash, StashWish w, List<Item> next, MongoId? target, int max)
    {
        var address = Id(w.ParentId);
        var slot = w.SlotId;
        MongoId? equipment = pmc.Inventory!.Equipment;
        if (slot is not { Length: > 0 and <= 128 } || slot.Any(char.IsControl) || !existing.TryGetValue(address, out var parent))
            throw Bad("That spot changed. Try again");
        TemplateItemProperties Of(Item item)
        {
            if (!templates.TryGetValue(item.Template, out var templateItem)
                || templateItem?.Properties is not { } templateItemProperties
                || templateItemProperties.QuestItem)
                throw Fault("Cannot verify destination");
            return templateItemProperties;
        }

        var lookup = existing.Values.ToLookup(i => i.ParentId, StringComparer.Ordinal);
        IEnumerable<Item> Contents(Item item) => lookup[item.Id.ToString()];
        bool Worn(Item item) => equipment.HasValue && item.Id == equipment.Value;
        var root = Added[0];
        var path = new HashSet<MongoId>();
        for (var at = parent;;)
        {
            if (!path.Add(at.Id) || path.Count > 30 || originals.Contains(at.Id))
                throw Fault("Invalid container chain");
            if (at.Id == stash)
                break;
            if (Worn(at))
            {
                if (!Is(at.Template, BaseClasses.INVENTORY) || !string.IsNullOrEmpty(at.ParentId))
                    throw Fault("Invalid equipment root");
                break;
            }

            if (!existing.TryGetValue(Id(at.ParentId), out var owner) || string.IsNullOrEmpty(at.SlotId))
                throw Fault("Not in owned inventory");
            var pp = Of(owner);
            if (Worn(owner))
            {
                var socket = Safe(pp.Slots).SingleOrDefault(s => s.Name == at.SlotId);
                if (socket == null
                    || !Permits(socket.Properties.Filters, at.Template)
                    || at.Location != null
                    || Contents(owner).Count(i => i.SlotId == at.SlotId) != 1)
                    throw Bad("Your gear changed. Try again");
            }
            else
            {
                var grid = (pp.Grids ?? []).SingleOrDefault(g => g.Name == at.SlotId);
                if (grid?.Properties is not { } outer
                    || outer.IsSortingTable == true
                    || at.Location?.Value is not ItemLocation { X: >= 0, Y: >= 0 } pos
                    || pos.X >= (outer.CellsH ?? 0)
                    || (owner.Id != stash && pos.Y >= (outer.CellsV ?? 0))
                    || (owner.Id == stash && at.SlotId != "hideout"))
                    throw Fault("Invalid container location");
            }

            at = owner;
        }

        var host = Of(parent);
        var cells = (host.Grids ?? []).SingleOrDefault(g => g.Name == slot);
        var socketHere = Safe(host.Slots).SingleOrDefault(s => s.Name == slot);
        if ((cells == null) == (socketHere == null))
            throw Fault("Missing or ambiguous destination");
        var inside = Contents(parent).Where(i => i.SlotId == slot).ToList();
        if (socketHere != null)
        {
            // Equipment and special pockets only. Weapon/armor assembly is a different operation.
            if (w.X.HasValue
                || w.Rotate
                || target.HasValue
                || inside.Count != 0
                || (!Worn(parent)
                    && !(Is(parent.Template, BaseClasses.POCKETS)
                        && parent.SlotId == "Pockets"
                        && parent.ParentId == equipment?.ToString()
                        && slot.StartsWith("SpecialSlot", StringComparison.Ordinal))))
                throw Bad("That slot is taken or not allowed");
            var filters = socketHere.Properties.Filters;
            if (filters == null || filters.Any(f => f.Locked == true) || !Permits(filters, root.Template) || Count(root, max) != 1)
                throw Bad("This item does not fit this slot");
            bool Blocks(Item part, string where)
                => Of(part).BlocksArmorVest == true && where == "ArmorVest"
                    || templates[part.Template].Blocks.GetValueOrDefault(where);
            IEnumerable<Item> Attachments(Item item, int depth)
            {
                if (depth > 30)
                    throw Fault("Invalid equipped item");
                yield return item;
                foreach (var child in Contents(item))
                    if (Safe(Of(item).Slots).Any(s => s.Name == child.SlotId))
                        foreach (var part in Attachments(child, depth + 1))
                            yield return part;
            }

            var fitted = new HashSet<string>
            {
                root.Id.ToString()
            };
            foreach (var item in Added.Skip(1))
                if (item.ParentId != null
                    && fitted.Contains(item.ParentId)
                    && Safe(Of(Added.Single(x => x.Id.ToString() == item.ParentId)).Slots).Any(s => s.Name == item.SlotId))
                    fitted.Add(item.Id.ToString());
            foreach (var worn in Contents(parent))
            {
                if (string.IsNullOrEmpty(worn.SlotId) || !Safe(host.Slots).Any(s => s.Name == worn.SlotId))
                    continue;
                // What a gun part excludes is about its own gun. Two guns may have any parts beside each other.
                bool apart = Is(worn.Template, BaseClasses.WEAPON) || Is(root.Template, BaseClasses.WEAPON);
                foreach (var old in Attachments(worn, 0))
                    foreach (var fresh in Added.Where(i => fitted.Contains(i.Id.ToString())))
                    {
                        if (Blocks(old, slot)
                            || Blocks(fresh, worn.SlotId)
                            || !apart
                                && (Of(old).ConflictingItems?.Contains(fresh.Template) == true
                                    || Of(fresh).ConflictingItems?.Contains(old.Template) == true))
                            throw Bad("Conflicts with gear you are wearing");
                    }
            }

            root.ParentId = address.ToString();
            root.SlotId = slot;
            root.Location = null;
            return;
        }

        if (cells?.Properties is not { } g
            || !w.X.HasValue
            || !w.Y.HasValue
            || g.IsSortingTable == true
            || Worn(parent)
            || (address == stash && slot != "hideout"))
            throw Fault("Expected a storage grid");
        var family = Family(root.Template);
        if (g.Filters?.Any() == true
            && !g.Filters.Any(f => f.Locked != true
                && (f.Filter is not { Count: > 0 } || f.Filter.Overlaps(family))
                && f.ExcludedFilter?.Overlaps(family) != true))
            throw Bad("This item does not go in there");
        if (g.MaxCount is> 0 && inside.Count + (target.HasValue ? 0 : 1) > g.MaxCount)
            throw Bad("This container cannot hold more items");
        if (g.MaxWeight is> 0)
        {
            double Weight(Item i)
                => templates.TryGetValue(i.Template, out var templateItem)
                    && templateItem?.Properties is { } templateItemProperties
                    ? Convert.ToDouble(templateItemProperties.Weight) * Math.Max(1, i.Upd?.StackObjectsCount ?? 1)
                    : 0;
            double Loaded(Item i, int depth)
                => depth > 30 ? throw Bad("This container does not work") : Weight(i) + Contents(i).Sum(c => Loaded(c, depth + 1));
            var total = inside.Sum(i => Loaded(i, 0)) + Added.Sum(Weight);
            if (!double.IsFinite(total) || total > g.MaxWeight)
                throw Bad("Too heavy for this container");
        }

        (int Width, int Height)? size = address == stash ? sizes.Stash(pmc) : null;
        var across = size?.Width ?? g.CellsH ?? 0;
        var space = new Space(across, Rows(across, size?.Height ?? g.CellsV ?? 0, inside, w));
        var inventory = existing.Values.GetInventoryItemHash();
        foreach (var item in inside)
            Occupy(space, item, inventory);
        if (target.HasValue)
        {
            var item = inside.SingleOrDefault(i => i.Id == target.Value);
            if (item?.Location?.Value is not ItemLocation position
                || position.X != w.X
                || position.Y != w.Y
                || (position.R == ItemRotation.Vertical) != w.Rotate
                || !Merge(next, address, max, target, slot, w.MergeCount, checkOnly: w.Apart))
                throw Bad("Cannot add to that stack");
            return;
        }

        var(wide, high) = sizes.Of(root.Template, root.Id, Added);
        if (!space.Fits(w.X.Value, w.Y.Value, wide, high, w.Rotate, false))
            throw Bad("No room in that spot" + space.Why);
        root.ParentId = address.ToString();
        root.SlotId = slot;
        root.Location = new ItemLocationOrIndex(new ItemLocation
        {
            X = w.X,
            Y = w.Y,
            R = w.Rotate ? ItemRotation.Vertical : ItemRotation.Horizontal,
            IsSearched = true
        });
    }
}
