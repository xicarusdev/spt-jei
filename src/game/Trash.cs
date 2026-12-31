// The trash: where an item of the player can be dropped. What happens to it then is in TrashItem.cs.
using System;
using System.Reflection;
using EFT.InventoryLogic;
using EFT.UI;
using EFT.UI.DragAndDrop;
using HarmonyLib;
using SPTushonka.Reflection.Patching;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace XicarusJei;

static partial class Trash
{
    static Browser B => Data.Browser;

    static ItemView dragged;
    static RectTransform spot;
    static Image back;
    static IntPtr spotAt;
    static bool Can => Controls.AnyGiving && Data.Gives && !Controls.ConsoleOpen && !Controls.SettingsOpen;
    static bool InPanel => Panel.Visible && B.Shown;

    // ---- the drag ----
    internal static void Lifted(ItemView view)
    {
        dragged = Can && view != null && view.DraggedItemView != null && Owner(out _) != null ? view : null;
    }

    internal static void Tick()
    {
        if (dragged is not null && (dragged == null || dragged.DraggedItemView == null))
            dragged = null;
        var on = dragged is not null && Can;
        B.Trash = !on ? 0 : Over() ? 2 : 1;
        if (on && !InPanel)
            Show();
        else if (spot != null && spot.gameObject.activeSelf)
            spot.gameObject.SetActive(false);
    }

    static bool Over()
        => InPanel
            ? Panel.ZoneAt(Input.mousePosition)?.Id == "trash"
            : spot != null
                && spot.gameObject.activeInHierarchy
                && RectTransformUtility.RectangleContainsScreenPoint(spot, Input.mousePosition, Eye);
    static Camera Eye
    {
        get
        {
            var canvas = spot.GetComponentInParent<UnityEngine.Canvas>();
            return canvas == null || canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
        }
    }

    // the item that is let go over the trash, else null
    internal static Item Dropped(ItemView view)
        => dragged is not null && view != null && dragged.Pointer == view.Pointer && view.DraggedItemView != null && Can && Over()
            ? view.Item
            : null;

    // While the stash or the loot is in front the panel is not there. Then a place of its own comes below it as long as
    // something is dragged
    static void Show()
    {
        var parent = Panel.Host?._simpleStashPanel?.transform.parent?.TryCast<RectTransform>();
        if (parent == null)
            return;
        if (spot == null || spotAt != parent.Pointer)
        {
            if (spot != null)
                UnityEngine.Object.Destroy(spot.gameObject);
            spot = Panel.Node("JEI trash", parent);
            spotAt = parent.Pointer;
            spot.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            back = spot.gameObject.AddComponent<Image>();
            back.raycastTarget = true;
            var icon = Panel.Node("icon", spot).gameObject.AddComponent<Image>();
            icon.raycastTarget = false;
            icon.preserveAspect = true;
            icon.sprite = Pictures.Icon("trash");
            icon.color = Panel.Paint(Look.Bright, 1);
            Panel.Put(icon.rectTransform, 46, 6, 28, 28);
        }

        var(x, y) = SwitchPlace.At(parent.rect.height);
        Panel.Put(spot, x + 180, y, 120, 40);
        back.color = Panel.Paint(B.Trash == 2 ? Look.Lock : Look.Button, 1);
        if (!spot.gameObject.activeSelf)
        {
            spot.gameObject.SetActive(true);
            spot.SetAsLastSibling();
        }
    }

    internal static void End()
    {
        dragged = null;
        var old = spot;
        spot = null;
        back = null;
        if (old != null)
            UnityEngine.Object.Destroy(old.gameObject);
    }
}

sealed class TrashLift : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(ItemView), nameof(ItemView.OnBeginDrag));
    [PatchPostfix]
    static void Postfix(ItemView __instance)
    {
        try
        {
            Trash.Lifted(__instance);
        }
        catch (Exception error)
        {
            Runner.Trouble("trash lift", error);
        }
    }
}

// the game ends the drag as over any place that takes nothing. After that the item goes
sealed class TrashDrop : ModulePatch
{
    static Item item;
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(ItemView), nameof(ItemView.OnEndDrag));
    [PatchPrefix]
    static void Prefix(ItemView __instance, PointerEventData __0)
    {
        try
        {
            item = __0 != null && __0.button == PointerEventData.InputButton.Left ? Trash.Dropped(__instance) : null;
        }
        catch (Exception error)
        {
            item = null;
            Runner.Trouble("trash drop", error);
        }
    }

    [PatchPostfix]
    static void Postfix()
    {
        var itemIt = item;
        item = null;
        if (itemIt == null)
            return;
        try
        {
            Trash.Begin(itemIt);
        }
        catch (Exception error)
        {
            Runner.Trouble("trash", error);
        }
    }
}
