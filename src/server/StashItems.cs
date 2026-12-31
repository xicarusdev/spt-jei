#nullable enable
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI.Routing;
using SPTarkov.Server.Core.Extensions;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Loaders;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Request;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.ItemEvent;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Utils.Cloners;
using System.Text.Json.Serialization;

namespace XicarusJei;

internal sealed partial class StashPlan
{
    static Slot[] Safe(IEnumerable<Slot>? slots) => (slots ?? []).ToArray();
    bool Permits(IEnumerable<SlotFilter>? filters, MongoId child)
    {
        var lineage = Family(child);
        return (filters ?? []).Any(f => f?.Filter?.Overlaps(lineage) == true);
    }

    static bool RoundSlot(string? id) => id != null && id.StartsWith("camora_", StringComparison.Ordinal);

    void Configure(StashWish w)
    {
        var root = Added[0];
        var id = root.Template;
        var templateItemProperties = Props(id);
        var upd = root.Upd!;
        bool gun = Is(id, BaseClasses.WEAPON);
        bool magazine = Is(id, BaseClasses.MAGAZINE) || Is(id, BaseClasses.CYLINDER_MAGAZINE);
        if (gun || magazine)
        {
            var mag = magazine ? root : Added.SingleOrDefault(i => i.ParentId == root.Id.ToString() && i.SlotId == "mod_magazine");
            var chambers = new List<(Item holder, Slot slot)>();
            if (gun)
                chambers.AddRange(Safe(templateItemProperties.Chambers).Select(s => (root, s)));
            Slot? stack = null;
            if (mag != null)
            {
                var templateItemPropertiesMp = Props(mag.Template);
                var cylinder = Safe(templateItemPropertiesMp.Slots).Where(s => RoundSlot(s.Name)).ToArray();
                if (cylinder.Length != 0)
                    chambers.AddRange(cylinder.Select(s => (mag, s)));
                else
                    stack = Safe(templateItemPropertiesMp.Cartridges).SingleOrDefault();
            }

            if (chambers.Count != 0 || stack != null)
            {
                Fill(w, templateItemProperties, mag, stack, chambers);
                return;
            }
        }

        if (w.Round != null)
            throw Bad("No ammunition feed");
        if (Is(id, BaseClasses.AMMO_BOX))
        {
            if (w.Count != 0)
                throw Bad("You cannot change what is in this box");
            if (Added.Count == 1)
            {
                var box = templateItemProperties.StackSlots?.SingleOrDefault() ?? throw Fault("Invalid box");
                var ammo = box.Properties?.Filters?.FirstOrDefault()?.Filter?.FirstOrDefault() ?? throw Fault();
                if (!Is(ammo, BaseClasses.AMMO))
                    throw Fault();
                StackAmmo(root, box.Name!, ammo, Amount(box.MaxCount, 4096));
            }

            return;
        }

        // Built in armor, as the game fills it for an item without a standard build.
        if (Added.Count == 1)
            foreach (var slot in Safe(templateItemProperties.Slots))
            {
                var filters = (slot.Properties?.Filters ?? []).ToArray();
                if (!filters.Any(f => f?.Locked == true))
                    continue;
                if (filters.FirstOrDefault(f => f?.Plate is { IsEmpty: false })?.Plate is not { } plate)
                    continue;
                Props(plate);
                Added.Add(Make(plate, root, slot.Name));
            }

        int Units(int max) => w.Count == 0 ? max : Amount(w.Count, max);
        if (templateItemProperties.MaxHpResource is> 0)
            upd.MedKit = new()
            {
                HpResource = Units(templateItemProperties.MaxHpResource.Value)
            };
        else if (templateItemProperties.MaxRepairResource is> 0)
            upd.RepairKit = new()
            {
                Resource = Units(templateItemProperties.MaxRepairResource.Value)
            };
        else if (templateItemProperties.MaxResource is> 0)
        {
            if (Is(id, BaseClasses.FOOD_DRINK))
                upd.FoodDrink = new()
                {
                    HpPercent = Units(templateItemProperties.MaxResource.Value)
                };
            else
                upd.Resource = new()
                {
                    Value = Units(templateItemProperties.MaxResource.Value)
                };
        }
        else if (templateItemProperties.StackMaxSize > 1)
            upd.StackObjectsCount = w.Count > 0
                ? Units(templateItemProperties.StackMaxSize)
                : (w.Many || Is(id, BaseClasses.AMMO) ? templateItemProperties.StackMaxSize : 1);
        else if (w.Count != 0)
            throw Bad("This item has no adjustable amount");
    }

    void StackAmmo(Item parent, string name, MongoId ammo, int count)
    {
        var max = Props(ammo).StackMaxSize;
        for (int n = 0; count > 0; n++)
        {
            if (Added.Count >= 500)
                throw Fault("Too many cartridge stacks");
            int take = Math.Min(max, count);
            var row = Make(ammo, parent, name, take);
            if (n != 0 || count > max)
                row.Location = new ItemLocationOrIndex(n);
            Added.Add(row);
            count -= take;
        }
    }

    void Fill(StashWish w, TemplateItemProperties p, Item? mag, Slot? stack, List<(Item holder, Slot slot)> slots)
    {
        var feeds = slots.Select(s => s.slot).ToList();
        if (stack != null)
            feeds.Add(stack);
        int max = slots.Count + (stack == null ? 0 : Amount(stack.MaxCount, 4096));
        int wanted = w.Round == "" ? 0 : w.Count == 0 ? max : Amount(w.Count, max);
        if (max > 4096 || (w.Round == "" && w.Count != 0))
            throw Fault("Invalid round count");
        var old = Added.Where(i => slots.Any(s => i.ParentId == s.holder.Id.ToString() && i.SlotId == s.slot.Name)
            || (stack != null && i.ParentId == mag!.Id.ToString() && i.SlotId == stack.Name)).ToArray();
        foreach (var row in old)
        {
            if (!Is(row.Template, BaseClasses.AMMO) || Added.Any(x => x.ParentId == row.Id.ToString()))
                throw Fault("Invalid cartridge");
            Added.Remove(row);
        }

        if (wanted == 0)
            return;
        bool Fits(MongoId candidate)
            => !candidate.IsEmpty
                && templates.TryGetValue(candidate, out var templateItem)
                && templateItem?.Type == "Item"
                && templateItem.Properties is { QuestItem: false }
                && Is(candidate, BaseClasses.AMMO)
                && feeds.All(f => Permits(f.Properties?.Filters, candidate));
        IEnumerable<MongoId> Candidates()
        {
            foreach (var row in old)
                yield return row.Template;
            if (p.DefAmmo.HasValue)
                yield return p.DefAmmo.Value;
            foreach (var feed in feeds)
                foreach (var filter in feed.Properties?.Filters ?? [])
                    foreach (var id in filter?.Filter ?? [])
                        yield return id;
        }

        var ammo = w.Round == null ? Candidates().FirstOrDefault(Fits) : Id(w.Round);
        if (!Fits(ammo))
            throw Bad("No compatible ammunition");
        Props(ammo);
        foreach (var(holder, slot)in slots)
        {
            if (wanted == 0)
                break;
            Added.Add(Make(ammo, holder, slot.Name));
            wanted--;
        }

        if (wanted > 0)
            StackAmmo(mag!, stack!.Name!, ammo, wanted);
    }

    void CheckTree()
    {
        if (Added.Count is < 1 or > 500)
            throw Fault("Invalid item count");
        var children = Added.Skip(1).ToLookup(r => r.ParentId, StringComparer.Ordinal);
        int visited = 0;
        void Check(Item row, int depth, List<Item> unit)
        {
            if (depth > 30 || ++visited > Added.Count || row.Id.IsEmpty || row.Upd?.SpawnedInSession != false)
                throw Fault("Malformed item tree");
            var p = Props(row.Template);
            int count = Count(row, p.StackMaxSize);
            var kids = children[row.Id.ToString()].ToList();
            if (count > 1 && kids.Count > 0)
                throw Fault("Stack contains parts");
            if (unit.Any(i => p.ConflictingItems?.Contains(i.Template) == true
                || templates[i.Template].Properties?.ConflictingItems?.Contains(row.Template) == true))
                throw Bad("These parts do not go together");
            unit.Add(row);
            if (Is(unit[0].Template, BaseClasses.WEAPON))
                foreach (var required in Safe(p.Slots).Where(s => s.Required && !RoundSlot(s.Name)))
                    if (!kids.Any(i => i.SlotId == required.Name))
                        throw Bad("This gun is missing parts");
            foreach (var group in kids.GroupBy(i => i.SlotId))
            {
                var name = group.Key;
                if (string.IsNullOrEmpty(name))
                    throw Fault("Missing slot");
                var grid = (p.Grids ?? []).SingleOrDefault(g => g.Name == name);
                var slot = Safe(p.Slots).Concat(Safe(p.Chambers)).SingleOrDefault(s => s.Name == name);
                var stack = Safe(p.Cartridges).SingleOrDefault(s => s.Name == name);
                var box = (p.StackSlots ?? []).SingleOrDefault(s => s.Name == name);
                if ((grid == null ? 0 : 1) + (slot == null ? 0 : 1) + (stack == null ? 0 : 1) + (box == null ? 0 : 1) != 1)
                    throw Fault("Unknown or ambiguous slot");
                if (grid?.Properties is { } gridProperties)
                {
                    var space = new Space(gridProperties.CellsH ?? 0, gridProperties.CellsV ?? 0);
                    foreach (var child in group)
                    {
                        var f = Family(child.Template);
                        if (gridProperties.Filters?.Any() == true
                            && !gridProperties.Filters.Any(r => (r.Filter is not { Count: > 0 } || r.Filter.Overlaps(f))
                                && r.ExcludedFilter?.Overlaps(f) != true))
                            throw Bad("This item does not go in there");
                        Check(child, depth + 1, []);
                        var size = sizes.Of(child.Template, child.Id, Added);
                        space.Block(child, size.Item1, size.Item2);
                    }
                }
                else if (slot != null)
                {
                    var child = group.Single();
                    if (child.Location != null || Count(child, 1) != 1 || !Permits(slot.Properties.Filters, child.Template))
                        throw Bad("Part does not fit");
                    Check(child, depth + 1, unit);
                }
                else
                {
                    int left = Amount(stack?.MaxCount ?? box?.MaxCount, 4096);
                    var places = new HashSet<int>();
                    foreach (var child in group)
                    {
                        int index = child.Location?.Value is int k ? k : child.Location == null ? 0 : -1;
                        if (index < 0 || index >= group.Count() || !places.Add(index))
                            throw Fault("Invalid cartridge order");
                        if (!Permits(stack?.Properties.Filters ?? box?.Properties?.Filters, child.Template)
                            || (stack != null && !Is(child.Template, BaseClasses.AMMO)))
                            throw Fault("Invalid stack contents");
                        left -= Count(child, Props(child.Template).StackMaxSize);
                        if (left < 0)
                            throw Fault("Overfilled stack");
                        Check(child, depth + 1, []);
                    }
                }
            }
        }

        Check(Added[0], 0, []);
        if (visited != Added.Count)
            throw Fault("Detached child");
    }
}
