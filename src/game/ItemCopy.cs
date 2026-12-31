using System;
using System.Collections.Generic;
using Comfort.Common;
using EFT;
using EFT.InventoryLogic;

namespace XicarusJei;

// Use EFT's own save data, as CloneItem does. Give grids private locations and check every child insertion.
// Never remove from, attach to or set a property on the source. A failed tree is discarded as a whole.
internal sealed class ItemCopy
{
    readonly CopyIds ids = new();
    readonly HashSet<IntPtr> nodes = new();
    static InvalidOperationException Bad(string why) => new("Cannot duplicate item. " + why);

    internal static CopyOrigin Origin(Item source)
    {
        if (source == null)
            return null;
        var origin = new CopyOrigin();
        foreach (var part in GiveGame.Parts(source))
            origin.Add(part.Id);
        return origin;
    }

    internal static Item Full(Item source)
    {
        var copy = new ItemCopy();
        var root = copy.Build(source, 0);
        if (root.CurrentAddress != null)
            throw Bad("Unexpected owner");
        if (root.StackMaxSize > 1)
            root.StackObjectsCount = root.StackMaxSize;
        var parts = GiveGame.Parts(root);
        if (parts.Count * 2 != copy.nodes.Count)
            throw Bad("Incomplete copy");
        foreach (var item in parts)
            if (item.SpawnedInSession)
                throw Bad("Unexpected raid status");
        return root;
    }

    Item Build(Item source, int depth)
    {
        if (source == null || !nodes.Add(source.Pointer))
            throw Bad("Missing or repeated item");
        ids.Add(source.Id, depth);
        if (source.TryCast<UnknownItem>() != null
            || source.TryCast<InventoryEquipment>() != null
            || source.QuestItem
            || source.UnlimitedCount
            || source.GetItemComponent<DogtagComponent>() != null)
            throw Bad("Unsupported or unidentified item");
        var count = source.StackObjectsCount;
        if (count < 1 || count > Math.Max(1, source.StackMaxSize))
            throw Bad("Invalid stack");
        var factory = Singleton<ItemFactory>.Instance;
        var id = MongoID.Generate(false).ToString();
        ids.Add(id, depth);
        var template = source.TemplateId.ToString();
        var ammo = source.TryCast<Ammo>();
        var twin = ammo == null ? factory.CreateItem(id, template, factory.GetDiff(source)) : ammo.Clone(id);
        if (twin == null
            || !nodes.Add(twin.Pointer)
            || twin.Id != id
            || twin.TemplateId.ToString() != template
            || twin.CurrentAddress != null
            || twin.StackMaxSize != source.StackMaxSize)
            throw Bad("Failed to make an independent item");
        twin.StackObjectsCount = count;
        twin.SpawnedInSession = false;
        if (twin.StackObjectsCount != count || twin.SpawnedInSession)
            throw Bad("Invalid copied state");

        if (source.TryCast<ContainerCollection>()is { } owner)
        {
            var target = twin.TryCast<ContainerCollection>() ?? throw Bad("Missing containers");
            var containers = owner.Containers.GetEnumerator();
            var step = containers.Cast<Il2CppSystem.Collections.IEnumerator>();
            while (step.MoveNext())
            {
                var from = containers.Current ?? throw Bad("Unknown container");
                var enumerator = from.Items.GetEnumerator();
                var next = enumerator.Cast<Il2CppSystem.Collections.IEnumerator>();
                while (next.MoveNext())
                {
                    var child = enumerator.Current;
                    var into = target.GetContainer(from.ID);
                    if (child == null
                        || child.Parent?.Container?.Pointer != from.Pointer
                        || into == null
                        || from.Pointer == into.Pointer
                        || into.ParentItem?.Pointer != twin.Pointer)
                        throw Bad("Container changed");
                    var added = Build(child, depth + 1);
                    if (from.TryCast<Slot>() != null && into.TryCast<Slot>()is { } slot)
                    {
                        if (slot.ContainedItem != null || slot.AddWithoutRestrictions(added).Failed)
                            throw Bad("Attachment missing");
                    }
                    else if (from.TryCast<StackSlot>() != null && into.TryCast<StackSlot>()is { } stack)
                    {
                        if (stack.Add(added, false).Failed || stack.Last?.Id != added.Id)
                            throw Bad("Magazine contents changed");
                    }
                    else if (from.TryCast<Grid>() != null
                        && into.TryCast<Grid>()is { } grid
                        && child.Parent?.TryCast<GridItemAddress>()?.LocationInGrid is { } pos)
                    {
                        var fresh = pos.Clone();
                        if (fresh == null
                            || fresh.Pointer == pos.Pointer
                            || grid.AddItemWithoutRestrictions(added, fresh).Failed
                            || added.Parent?.TryCast<GridItemAddress>()?.LocationInGrid is not { } where
                            || where.Pointer == pos.Pointer
                            || where.x != pos.x
                            || where.y != pos.y
                            || where.r != pos.r)
                            throw Bad("Grid contents changed");
                    }
                    else
                        throw Bad("Unsupported container");
                    if (added.Parent?.Container?.Pointer != into.Pointer || added.StackObjectsCount != child.StackObjectsCount)
                        throw Bad("Incomplete contents");
                }
            }
        }

        Verify(source, twin);
        return twin;
    }

    static void Verify(Item source, Item twin)
    {
        var repairableComponent = source.GetItemComponent<RepairableComponent>();
        var repairableComponentB = twin.GetItemComponent<RepairableComponent>();
        if (repairableComponent?.Durability != repairableComponentB?.Durability
            || repairableComponent?.MaxDurability != repairableComponentB?.MaxDurability
            || source.GetItemComponent<KeyComponent>()?.NumberOfUsages != twin.GetItemComponent<KeyComponent>()?.NumberOfUsages
            || source.TryCast<Ammo>()?.IsUsed != twin.TryCast<Ammo>()?.IsUsed
            || source.TryCast<Magazine>()?.Count != twin.TryCast<Magazine>()?.Count
            || ItemOptions.Resource(source).value != ItemOptions.Resource(twin).value)
            throw Bad("Wear or contents changed");
    }
}
