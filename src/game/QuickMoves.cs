#nullable disable
using System;
using EFT.InventoryLogic;
using Order = EFT.InventoryLogic.ItemManipulator.EMoveItemOrder;
using Targets = Il2CppSystem.Collections.Generic.IEnumerable<EFT.InventoryLogic.CompoundItem>;

namespace XicarusJei;

// Both paths ask the engine for the same simulated move. This method never executes one.
// In particular, a cursor item has a private owner, so ItemUiContext's left/right test
// would incorrectly choose the stash first. Give the normal priority walker the gear root.
internal static class QuickMoves
{
    internal static IOperationResult Gear(InventoryController controller, Item item, bool wear)
    {
        var gear = controller?.Inventory?.Equipment;
        if (gear == null || item == null)
            return null;
        if (wear)
        {
            var target = InventoryExtension.FindSlotToPickUp(gear, item);
            var slot = target?.TryCast<SlotItemAddress>()?.Slot;
            if (slot == null || slot.ContainedItem != null || slot.ParentItem?.Pointer != gear.Pointer)
                return null;
            var plan = ItemManipulator.Move(item, target, controller, true);
            return plan.Succeeded && plan.Value != null && !plan.Value.ItemsDestroyRequired && !plan.Value.DestroysMainItem
                ? plan.Value.Cast<IOperationResult>()
                : null;
        }

        var roots = new Il2CppSystem.Collections.Generic.List<CompoundItem>();
        roots.Add(gear);
        var targets = roots.Cast<Targets>();
        IOperationResult Choose(Order order)
        {
            var pick = ItemManipulator.QuickFindAppropriatePlace(item, controller, targets, order | Order.IgnoreItemParent, true);
            return pick.Succeeded && pick.Value != null ? pick.Value.Cast<IOperationResult>() : null;
        }

        var choice = Choose(Order.MoveToAnotherSide);
        // A partial transfer would leave a remainder on a temporary owner.
        if (choice != null && !Safe(choice, item))
            choice = Choose(Order.TryMerge | Order.PrioritizeTargetsOrder);
        return Safe(choice, item) ? choice : null;
    }

    internal static bool Safe(IOperationResult plan, Item item)
    {
        if (plan == null || item == null)
            return false;
        if (plan.TryCast<MoveResult>()is { } move)
            return move.Item?.Pointer == item.Pointer && move.To != null && !move.ItemsDestroyRequired && !move.DestroysMainItem;
        if (plan.TryCast<MergeResult>()is { } merge)
            return merge.Item?.Pointer == item.Pointer && Fits(merge.TargetItem, item);
        if (plan.TryCast<TransferResult>()is { } split)
            return split.Item?.Pointer == item.Pointer && split.Count == item.StackObjectsCount && Fits(split.TargetItem, item);
        return false;
    }

    internal static bool Fits(Item target, Item item)
        => target != null
            && target.Pointer != item.Pointer
            && target.TemplateId.ToString() == item.TemplateId.ToString()
            && target.StackObjectsCount >= 1
            && item.StackObjectsCount > 0
            && target.StackMaxSize - target.StackObjectsCount >= item.StackObjectsCount;
}
