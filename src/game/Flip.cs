using System;
using EFT.UI;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace XicarusJei;

static class Flip
{
    internal static string Word => KeyWords.Of(Plugin.KeyFlip.Value.ToString());

    internal static void Tick()
    {
        if (!Controls.Enabled || !StashLookup.Attached && !Panel.Visible) return;
        Ask(Plugin.KeyGet.Value, Press.Get); Ask(Plugin.KeyUse.Value, Press.Use); Ask(Plugin.KeyLinked.Value, Press.Linked); Ask(Plugin.KeyNeeded.Value, Press.Needed);
        var key = Plugin.KeyFlip.Value; if (key == KeyCode.None || !Input.GetKeyDown(key) || WalkMode.Took(key) || !Now(key).Free) return;
        if (StashLookup.Attached) StashLookup.Press(); else Panel.Swap();
    }
    static void Ask(KeyCode key, Press what)
    {
        if (key == KeyCode.None || !Input.GetKeyDown(key) || WalkMode.Took(key) || !Now(key).Free) return;
        if (Panel.Below() is not { IsSearched: true, Item: { } item }) return; var hands = StashLookup.Attached ? StashLookup.Host._inventoryController : EFT.GamePlayerOwner.MyPlayer?.InventoryController; if (hands == null) return;
        if (!hands.Examined(item)) { Controls.Tell(false, "Examine it first"); return; } var b = Data.Browser; if (b.Catalog.Item(item.TemplateId.ToString()) is not { } entry) { Controls.Tell(false, "Not in the list"); return; }
        if (StashLookup.Attached) { if (!StashLookup.Showing) StashLookup.Press(); } else if (!b.Shown) Panel.Swap(); b.Ask(what, entry);
    }
    static FlipState Now(KeyCode key) => new()
    {
        Typing = Panel.Typing || Writing,
        Console = Controls.ConsoleOpen || Controls.SettingsOpen,
        Dragging = StashGrant.Carrying || StashGrant.UsedButton || Hand.Pending || Hand.UsedButton || Input.GetMouseButton(0) || Input.GetMouseButton(1) || Input.GetMouseButton(2),
        Modifier = key is not (KeyCode.LeftShift or KeyCode.RightShift or KeyCode.LeftControl or KeyCode.RightControl or KeyCode.LeftAlt or KeyCode.RightAlt) &&
            (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift) || Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl) || Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt)),
        Dialog = Asked || Panel.Buried(),
    };
    internal static bool NativeBusy => Writing || Asked;
    internal static bool Writing
    {
        get
        {
            var g = EventSystem.current?.currentSelectedGameObject; if (g == null) return false;
            var a = g.GetComponentInParent<TMP_InputField>(); if (a != null && a.isFocused) return true;
            var b = g.GetComponentInParent<InputField>(); return b != null && b.isFocused;
        }
    }
    static bool Asked
    {
        get
        {
            var ui = ItemUiContext.Instance; if (ui == null) return false;
            static bool Up(Component c) => c != null && c.gameObject.activeInHierarchy;
            return Up(ui._draggedItemView) || Up(ui._contextMenu) || Up(ui._splitDialog) || Up(ui._messageWindow) || Up(ui._scrolledMessageWindow) || Up(ui._itemsListWindow) || Up(ui._handoverItemsWindow) || Up(ui._handoverQuestItemsWindow);
        }
    }
}

static class Notes
{
    static readonly Hint hint = new(Show, Hide); static double Now => Time.realtimeSinceStartupAsDouble;
    static SimpleTooltip Note { get { var ui = ItemUiContext.Instance; if (ui == null) return null; var t = ui.Tooltip; return t == null ? null : t; } }
    static void Show(string text) => Note?.Show(text);
    static void Hide() => Note?.Close();
    internal static void Set(object who, string text) => hint.Set(who, text, Now);
    internal static void Tick() => hint.Tick(Now);
    internal static void Drop() => hint.Drop();
}
