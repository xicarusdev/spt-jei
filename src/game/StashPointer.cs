#nullable disable
using System;
using EFT.InventoryLogic;
using EFT.UI;
using EFT.UI.DragAndDrop;
using UnityEngine;
using UnityEngine.EventSystems;
using Place = XicarusJei.StashTicket.Destination;

namespace XicarusJei;

// The native drag is a preview over a detached, disposable item. We never call
// AcceptItem, run a network transaction here, or place this object into inventory.
internal static class StashPointer
{
    static DraggedItemView view;
    static Il2CppSystem.Collections.Generic.List<RaycastResult> hits;
    static Item preview;

    // Only this server-created item may count as examined during its follow-up move.
    // Do not teach the profile about a canceled grant.
    internal static Item InTransit;
    internal static bool Knows(Item item)
        => item != null && (preview?.Pointer == item.Pointer || InTransit?.Pointer == item.Pointer);

    internal static void Begin(Item item)
    {
        Clear();
        preview = item;
        var itemUiContext = ItemUiContext.Instance ?? throw new InvalidOperationException("Inventory closed");
        view = DraggedItemView.Create(
            new DefaultItemContext(item, EItemViewType.Inventory),
            ItemRotation.Horizontal,
            Color.white,
            itemUiContext);
        // Own the rotation key ourselves. Calling both Update and RotateItem would rotate twice.
        view.enabled = false;
    }

    internal static void Clear()
    {
        if (tint != null)
        {
            tint.gameObject.SetActive(false);
            UnityEngine.Object.Destroy(tint.gameObject);
        }

        tint = null;
        var old = view;
        view = null;
        preview = null;
        if (old != null)
        {
            var context = old.ItemContext?.Pointer;
            old.enabled = true;
            old.Kill();
            if (old != null && context.HasValue && old.ItemContext?.Pointer == context && old.gameObject.activeSelf)
                old.gameObject.SetActive(false);
        }
    }

    internal static Item Locate(Inventory inventory, string id)
    {
        if (inventory == null || !StashTicket.Id(id))
            return null;
        if (inventory.Stash != null && inventory.Stash.TryFindItem(id, out var item) && item?.Id == id)
            return item;
        return inventory.Equipment != null && inventory.Equipment.TryFindItem(id, out item) && item?.Id == id ? item : null;
    }

    static bool Owned(Inventory inv, Item parent)
    {
        if (inv == null || parent == null || parent.QuestItem)
            return false;
        return parent.Pointer == inv.Stash?.Pointer
            || parent.Pointer == inv.Equipment?.Pointer
            || parent.CurrentAddress != null && Locate(inv, parent.Id)?.Pointer == parent.Pointer;
    }

    internal static Place? Address(Inventory inv, ItemAddress address, Item merge = null)
    {
        if (address?.TryCast<GridItemAddress>()is { } grid)
        {
            var parent = grid.Grid?.ParentItem;
            var locationInGrid = grid.LocationInGrid;
            if (locationInGrid == null
                || locationInGrid.x < 0
                || locationInGrid.y < 0
                || !Owned(inv, parent)
                || locationInGrid.r is not (ItemRotation.Horizontal or ItemRotation.Vertical))
                return null;
            return new(
                locationInGrid.x,
                locationInGrid.y,
                locationInGrid.r == ItemRotation.Vertical,
                merge?.Id,
                parent.Id,
                grid.Grid.ID,
                merge?.StackObjectsCount);
        }

        if (merge != null || address?.TryCast<SlotItemAddress>()?.Slot is not { } slot || inv?.Equipment == null)
            return null;
        var owner = slot.ParentItem;
        if (owner == null
            || owner.Pointer != inv.Equipment.Pointer
                && (slot.ID?.StartsWith("SpecialSlot", StringComparison.Ordinal) != true
                    || owner.Pointer != inv.Equipment.GetSlot(EquipmentSlot.Pockets)?.ContainedItem?.Pointer))
            return null;
        return new(null, null, false, null, owner.Id, slot.ID);
    }

    static Place? Planned(Inventory inv, Item item, IOperationResult plan)
    {
        if (!QuickMoves.Safe(plan, item))
            return null;
        if (plan.TryCast<MoveResult>()is { } move)
        {
            var to = move.To;
            if (to?.TryCast<SlotItemAddress>()?.Slot?.ContainedItem != null)
                return null;
            return Address(inv, to);
        }

        var target = plan.TryCast<MergeResult>()?.TargetItem ?? plan.TryCast<TransferResult>()?.TargetItem;
        return target == null ? null : Address(inv, target.CurrentAddress, target);
    }

    // in a bag, a rig, the pockets, a case: everything but the stash itself and the worn slots. The game's updater puts nothing
    // new in there
    internal static bool Deep(Inventory inv, Place p) => p.Exact && p.Parent != inv?.Stash?.Id && p.Parent != inv?.Equipment?.Id;
    // the game's own move of an item it has already, only planned
    internal static IOperationResult Step(InventoryController to, Item item, Place p)
    {
        var inv = to?.Inventory;
        if (inv == null || item == null)
            return null;
        if (p.Merge != null)
        {
            var stack = Locate(inv, p.Merge);
            if (stack == null || Address(inv, stack.CurrentAddress, stack) != p || !QuickMoves.Fits(stack, item))
                return null;
            var merge = ItemManipulator.Merge(item, stack, to, true);
            var both = merge.Succeeded && merge.Value != null ? merge.Value.Cast<IOperationResult>() : null;
            return Planned(inv, item, both) == p ? both : null;
        }

        var box = Locate(inv, p.Parent)?.TryCast<ContainerCollection>()?.GetContainer(p.Slot);
        ItemAddress at = null;
        if (p.X is { } x && p.Y is { } y)
            at = box?.TryCast<EFT.InventoryLogic.Grid>()?.CreateItemAddress(new LocationInGrid(
                x,
                y,
                p.Rotate ? ItemRotation.Vertical : ItemRotation.Horizontal));
        else if (box?.TryCast<Slot>()is { ContainedItem: null } slot)
            at = slot.CreateItemAddress();
        if (at == null)
            return null;
        var move = ItemManipulator.Move(item, at, to, true);
        var plan = move.Succeeded && move.Value != null ? move.Value.Cast<IOperationResult>() : null;
        return Planned(inv, item, plan) == p ? plan : null;
    }

    internal static Place? Quick(InventoryController controller, Item item, bool wear)
        => Planned(controller.Inventory, item, QuickMoves.Gear(controller, item, wear));

    internal static Place? Follow(ItemsPanel host, Item item, bool rotate, CopyOrigin origin)
    {
        if (view == null
            || !Knows(item)
            || host == null
            || !host.gameObject.activeInHierarchy
            || host._inventoryController?.Inventory is not { } inventory)
            throw new InvalidOperationException("Inventory closed");
        var eventSystem = EventSystem.current ?? throw new InvalidOperationException("Pointer lost");
        Vector2 pos = Input.mousePosition;
        var pointerEventData = new PointerEventData(eventSystem)
        {
            position = pos
        };
        hits ??= new();
        hits.Clear();
        if (pos.x >= 0 && pos.y >= 0 && pos.x < Screen.width && pos.y < Screen.height)
            eventSystem.RaycastAll(pointerEventData, hits);
        if (hits.Count != 0)
            pointerEventData.pointerCurrentRaycast = hits[0];
        var rotation = rotate ? ItemRotation.Vertical : ItemRotation.Horizontal;
        if (view.ItemContext.ItemRotation != rotation)
            view.RotateItem(rotation);
        view.OnDrag(pointerEventData);
        var top = hits.Count != 0 ? hits[0].gameObject : null;
        if (top == null || !top.activeInHierarchy || Panel.Owns(top.transform))
            return Outside();
        var grid = top.GetComponentInParent<GridView>();
        var slot = top.GetComponentInParent<SlotView>();
        if (grid != null && slot != null)
        {
            if (grid.transform.IsChildOf(slot.transform))
                slot = null;
            else
                grid = null;
        }

        if (grid == null && slot == null
            || grid != null && (!grid.isActiveAndEnabled || !Owned(inventory, grid.Grid?.ParentItem))
            || slot != null && (!slot.isActiveAndEnabled || !Owned(inventory, slot.Slot?.ParentItem)))
            return Outside();
        var under = top.GetComponentInParent<ItemView>();
        ItemContext target = null;
        if (under != null && under.transform.IsChildOf(grid != null ? grid.transform : slot.transform))
        {
            target = under.ItemContext;
            if (!under.isActiveAndEnabled || target?.Item == null || !target.Searched || target.Item.CurrentAddress == null)
                return Outside();
        }

        view.UpdateScroll();
        if (origin?.Conflicts(grid != null ? grid.Grid.ParentItem.Id : slot.Slot.ParentItem.Id, target?.Item?.Id) == true
            || slot != null && (slot.Slot.ContainedItem != null || target != null)
            || target != null && !QuickMoves.Fits(target.Item, item))
        {
            Mark(grid, slot, false);
            return null;
        }

        var drag = view.ItemContext;
        var ok = grid != null ? grid.CanAccept(drag, target, out var plan) : slot.CanAccept(drag, target, out plan);
        var place = ok && plan.Succeeded ? Planned(inventory, item, plan.Value) : null;
        if (place.HasValue)
        {
            var destination = place.Value;
            if (grid != null)
            {
                var loc = grid.CalculateItemLocation(drag);
                if (destination.Slot != grid.Grid.ID
                    || destination.Parent != grid.Grid.ParentItem.Id
                    || (target != null
                        ? destination.Merge != target.Item.Id || destination.Merge == null
                        : destination.Merge != null
                            || loc == null
                            || destination.X != loc.x
                            || destination.Y != loc.y
                            || destination.Rotate != (loc.r == ItemRotation.Vertical)))
                    place = null;
            }
            else if (slot.Slot.ContainedItem != null
                || destination.X != null
                || destination.Parent != slot.Slot.ParentItem.Id
                || destination.Slot != slot.Slot.ID)
                place = null;
        }

        Mark(grid, slot, place.HasValue);
        return place;
    }

    // A dedicated, non-interactive Image borrows the installed grid/slot artwork and colors.
    // Native hover can examine a magazine or chamber and paint unrelated controls.
    // Do not call it, overwrite the real border, run a drop, or clone any listeners.
    static UnityEngine.UI.Image tint;
    static void Mark(GridView grid, SlotView slot, bool valid)
    {
        var layer = grid != null ? grid.transform : slot.transform;
        if (tint == null)
        {
            tint = Panel.Node("JEI placement", layer).gameObject.AddComponent<UnityEngine.UI.Image>();
            tint.raycastTarget = false;
        }

        var rect = tint.rectTransform;
        if (rect.parent != layer)
            rect.SetParent(layer, false);
        tint.gameObject.SetActive(true);
        var source = grid != null ? grid._highlightPanel : slot._emptyBorder;
        tint.sprite = source != null ? source.sprite : null;
        tint.type = source != null ? source.type : UnityEngine.UI.Image.Type.Simple;
        if (grid != null)
        {
            tint.color = valid ? GridView.ValidMoveColor : GridView.InvalidOperationColor;
            var pos = grid.CalculateItemLocation(view.ItemContext);
            if (pos == null)
            {
                tint.gameObject.SetActive(false);
                return;
            }

            var size = preview.CalculateCellSize();
            bool turn = view.ItemContext.ItemRotation == ItemRotation.Vertical;
            int x0 = Math.Max(0, pos.x), y0 = Math.Max(0, pos.y);
            int x1 = Math.Min(grid.Grid.GridWidth, pos.x + (turn ? size.Y : size.X));
            int y1 = Math.Min(grid.Grid.GridHeight, pos.y + (turn ? size.X : size.Y));
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
            Panel.Put(rect, x0 * 63, y0 * 63, Math.Max(0, x1 - x0) * 63, Math.Max(0, y1 - y0) * 63);
        }
        else
        {
            tint.color = valid ? SlotView._validMoveColor : SlotView._invalidOperationColor;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }
    }

    static Place? Outside()
    {
        if (tint != null)
            tint.gameObject.SetActive(false);
        return null;
    }
}
