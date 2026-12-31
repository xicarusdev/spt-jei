// An item dropped on the trash goes through the game's own discard: the same operation that its "Discard" in the menu makes. In
// a raid the game
// itself keeps the inventory, so it is saved without the item. Outside the server is told by that operation. The game asks for
// the marks
// "cannot be removed" and "cannot be discarded" only in its menus and when something is thrown, never here.
using System;
using System.Collections;
using Comfort.Common;
using EFT;
using EFT.InventoryLogic;
using EFT.UI;
using UnityEngine;

namespace XicarusJei;

static partial class Trash
{
    static bool working;
    internal static bool Busy => working;
    static Player Raid => StashLookup.Attached ? null : GiveGame.Me(out _);

    static InventoryController Owner(out Inventory inventory)
    {
        var hands = StashLookup.Attached
            ? StashLookup.Valid() ? StashLookup.Host._inventoryController : null
            : Raid?.InventoryController;
        inventory = hands?.Inventory;
        return hands;
    }

    static Item Root(Item item)
    {
        for (var n = 0; n < 40; n++)
        {
            var up = item.CurrentAddress?.Container?.ParentItem;
            if (up == null || up.Pointer == item.Pointer)
                break;
            item = up;
        }

        return item;
    }

    static string Refuses(Item item, Inventory bag)
    {
        var root = Root(item).Pointer;
        bool Is(Item place) => place != null && place.Pointer == root;
        var own = Is(bag.Equipment) || StashLookup.Attached && (Is(bag.Stash) || Is(bag.SortingTable));
        var quest = item.QuestItem || Is(bag.QuestRaidItems) || Is(bag.QuestStashItems);
        var slot = item.CurrentAddress?.Container;
        var worn = slot?.ParentItem?.TryCast<InventoryEquipment>() != null ? slot.ID : null;
        var place = item.Pointer == root
            || worn is "SecuredContainer" or "Pockets"
            || item.TryCast<InventoryEquipment>() != null
            || item.Template?.Parent?._id.ToString()is "557596e64bdc2dc2118b4571" or "566abbb64bdc2d144c8b457d";
        var locked = false;
        foreach (var itemP in GiveGame.Parts(item))
            if (itemP.PinLockState == EItemPinLockState.Locked)
                locked = true;
            else if (itemP.QuestItem)
                quest = true;
        return TrashRules.Refuses(own || quest, quest, locked, place);
    }

    // rounds in a magazine or a box and armor that is sewn in are the item itself
    static int Inside(Item item)
    {
        var n = 0;
        foreach (var itemP in GiveGame.Parts(item))
            if (itemP.Pointer != item.Pointer
                && itemP.CurrentAddress?.Container?.TryCast<StackSlot>() == null
                && itemP.Template?.Parent?._id.ToString() != "65649eb40bf0ed77b8044453")
                n++;
        return n;
    }

    internal static void Begin(Item item)
    {
        if (working || item == null)
            return;
        if (Pointer.Blocked()is { } busy)
        {
            Controls.Tell(false, busy);
            return;
        }

        working = true;
        Runner.Start(Guard(item));
    }

    static IEnumerator Guard(Item item)
    {
        var what = "";
        string wrong = null;
        var gone = false;
        var steps = Work(item, w => what = w, () => gone = true);
        try
        {
            while (true)
            {
                try
                {
                    if (!steps.MoveNext())
                        break;
                }
                catch (Exception e)
                {
                    wrong = Reasons.Detail(e);
                    Plugin.L.LogWarning($"trash {item.TemplateId}: {e}");
                    break;
                }

                yield return null;
            }

            if (wrong != null)
                Controls.Tell(false, "Not deleted. " + wrong);
            else if (gone)
                Controls.Tell(true, "Deleted. " + what);
        }
        finally
        {
            working = false;
            B.Touch();
        }
    }

    static IEnumerator Work(Item item, Action<string> name, Action gone)
    {
        yield return null; // the game ends the drag first
        var hands = Owner(out var bag);
        if (hands == null)
            throw new Exception("Only in a raid alone or with your stash");
        if (Refuses(item, bag)is { } no)
            throw new Exception(no);
        var id = item.Id;
        var title = hands.Examined(item) ? Words.Plain(item.TemplateId + " ShortName") : Words.Plain("Unknown item");
        name(title);
        var inside = Inside(item);
        if (TrashRules.Asks(item.TryCast<Weapon>() != null, inside))
        {
            bool? yes = null;
            var text = string.Format(Words.Plain("Are you sure you want to destroy {0}?"), title);
            if (inside > 0)
                text += "\n" + TrashRules.Inside(inside);
            ItemUiContext.Instance.ShowMessageWindow(text, (Action)(() => yes = true), (Action)(() => yes = false));
            while (yes == null)
            {
                if (!Can
                    || Owner(out _)?.Pointer != hands.Pointer
                    || Panel.Host is not { } open
                    || open == null
                    || !open.gameObject.activeInHierarchy)
                    yield break;
                yield return null;
            }

            if (yes == false)
                yield break;
            // it can be another one by now
            if (!Can || Owner(out bag)?.Pointer != hands.Pointer || item.Id != id || item.CurrentAddress == null)
                throw new Exception("Try again");
            if (Refuses(item, bag)is { } now)
                throw new Exception(now);
        }

        var me = Raid;
        var emptied = false;
        if (me != null)
        {
            var maker = me.InventoryController.TryCast<Player.PlayerInventoryController>();
            if (maker != null)
                foreach (var p in GiveGame.Parts(item))
                {
                    if (p.TryCast<Magazine>()is { } m)
                    {
                        maker.TryStopCheckProcess(m);
                        maker.TryStopLoadProcess(m);
                    }
                    else if (p.TryCast<Ammo>() != null)
                        maker.TryStopLoadProcess(p);
                }

            var free = new HandsFree();
            var from = Time.realtimeSinceStartupAsDouble;
            while (true)
            {
                if (Raid?.Pointer != me.Pointer)
                    throw new Exception("Try again");
                var step = free.Next(Holds(me, item), Time.realtimeSinceStartupAsDouble - from);
                if (step == HandsFree.Step.Free)
                    break;
                if (step == HandsFree.Step.Stuck)
                    throw new Exception("Your hands are busy");
                emptied = true;
                if (step == HandsFree.Step.Ask)
                    me.SetEmptyHands(null);
                else if (step == HandsFree.Step.Forward)
                    me.FastForwardCurrentOperations();
                else if (step == HandsFree.Step.Renew)
                {
                    Plugin.L.LogInfo($"trash {item.TemplateId}: the hands are stuck with it, they are made anew");
                    if (me.HandsController != null)
                        me.DestroyController();
                    me.ScheduledProcess = null;
                    me.ProcessStatus = Player.EProcessStatus.None;
                    me.SetEmptyHands(null);
                }

                yield return null;
            }
        }

        var plan = ItemManipulator.Discard(item, hands, true);
        if (!plan.Succeeded)
            throw new Exception(Why(plan.Error));
        var move = plan.Value.Cast<IOperationResult>();
        if (!hands.CanExecute(move))
            throw new Exception("Your inventory is busy. Try again");
        IResult said = null;
        var answered = false;
        hands.RunNetworkTransaction(move, (Callback)(Action<IResult>)(r =>
        {
            said = r;
            answered = true;
        }));
        var until = Time.realtimeSinceStartupAsDouble + 15;
        while (!answered)
        {
            if (Time.realtimeSinceStartupAsDouble > until)
                throw new Exception("No answer from the game");
            yield return null;
        }

        if (said is { Failed: true })
            throw new Exception(string.IsNullOrWhiteSpace(said.Error) ? "The game says no" : said.Error);
        if (item.CurrentAddress != null && Refuses(item, bag) == null)
            throw new Exception("It is still there");
        Plugin.L.LogInfo($"trash {item.TemplateId} {title}: deleted{(inside > 0 ? $", with {inside} in it" : "")}{(me == null ? ", in the stash" : "")}");
        gone();
        if (emptied && me != null && Raid?.Pointer == me.Pointer)
            me.TrySetLastEquippedWeapon(true, (Callback)(Action<IResult>)(_ =>
            {
            }));
    }

    // the item itself, something in it, or the gun it hangs on
    static bool Holds(Player me, Item item)
    {
        var held = me.HandsController != null ? me.HandsController.Item : null;
        if (held == null)
            return false;
        for (var(at, n) = (held, 0); at != null && n < 40; n++)
        {
            if (at.Pointer == item.Pointer)
                return true;
            var up = at.CurrentAddress?.Container?.ParentItem;
            if (up == null || up.Pointer == at.Pointer)
                break;
            at = up;
        }

        if (held.TryCast<Weapon>() == null)
            return false;
        for (var(at, n) = (item, 0); at != null && n < 40; n++)
        {
            if (at.Pointer == held.Pointer)
                return true;
            var up = at.CurrentAddress?.Container?.ParentItem;
            if (up == null || up.Pointer == at.Pointer)
                break;
            at = up;
        }

        return false;
    }

    static string Why(Diz.LanguageExtensions.Error e)
    {
        var text = e?.TryCast<LocalizedError>()?.GetLocalizedDescription() ?? e?.ToString();
        return string.IsNullOrWhiteSpace(text) ? "The game says no" : Text.Bare(text);
    }
}
