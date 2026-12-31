// The key that changes the right side between stash or loot and the browser, and the notes under the pointer.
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

    // costs one question about a key, and only while an inventory with the browser is open
    internal static void Tick()
    {
        if (!Controls.Enabled || !StashLookup.Attached && !Panel.Visible)
            return;
        Ask(Plugin.KeyGet.Value, Press.Get);
        Ask(Plugin.KeyUse.Value, Press.Use);
        Ask(Plugin.KeyLinked.Value, Press.Linked);
        Ask(Plugin.KeyNeeded.Value, Press.Needed);
        var key = Plugin.KeyFlip.Value;
        if (key == KeyCode.None || !Input.GetKeyDown(key) || WalkMode.Took(key) || !Now(key).Free)
            return;
        if (StashLookup.Attached)
            StashLookup.Press();
        else
            Panel.Swap();
    }

    // the lookup keys also work on an item that the player has: in a bag, worn, or on a gun in the inspect window. JEI comes to
    // the front with it
    static void Ask(KeyCode key, Press what)
    {
        if (key == KeyCode.None || !Input.GetKeyDown(key) || WalkMode.Took(key) || !Now(key).Free)
            return;
        if (Panel.Below()is not { IsSearched: true, Item: { } item })
            return;
        var hands = StashLookup.Attached
            ? StashLookup.Host._inventoryController
            : EFT.GamePlayerOwner.MyPlayer?.InventoryController;
        if (hands == null)
            return;
        if (!hands.Examined(item))
        {
            Controls.Tell(false, "Examine it first");
            return;
        }

        var browser = Data.Browser;
        if (browser.Catalog.Item(item.TemplateId.ToString())is not { } entry)
        {
            Controls.Tell(false, "Not in the list");
            return;
        }

        if (StashLookup.Attached)
        {
            if (!StashLookup.Showing)
                StashLookup.Press();
        }
        else if (!browser.Shown)
            Panel.Swap();
        browser.Ask(what, entry);
    }

    static FlipState Now(KeyCode key) => new()
    {
        Typing = Panel.Typing || Writing,
        Console = Controls.ConsoleOpen || Controls.SettingsOpen,
        Dragging = StashGrant.Carrying
            || StashGrant.UsedButton
            || Hand.Pending
            || Hand.UsedButton
            || Input.GetMouseButton(0)
            || Input.GetMouseButton(1)
            || Input.GetMouseButton(2),
        Modifier = key is not (KeyCode.LeftShift or KeyCode.RightShift or KeyCode.LeftControl or KeyCode.RightControl or KeyCode.LeftAlt or KeyCode.RightAlt)
            && (Input.GetKey(KeyCode.LeftShift)
                || Input.GetKey(KeyCode.RightShift)
                || Input.GetKey(KeyCode.LeftControl)
                || Input.GetKey(KeyCode.RightControl)
                || Input.GetKey(KeyCode.LeftAlt)
                || Input.GetKey(KeyCode.RightAlt)),
        Dialog = Asked || Panel.Buried(),
    };
    internal static bool NativeBusy => Writing || Asked;

    // a text field of the game or of another mod has the keys
    internal static bool Writing
    {
        get
        {
            var gameObject = EventSystem.current?.currentSelectedGameObject;
            if (gameObject == null)
                return false;
            var tmpInputField = gameObject.GetComponentInParent<TMP_InputField>();
            if (tmpInputField != null && tmpInputField.isFocused)
                return true;
            var inputField = gameObject.GetComponentInParent<InputField>();
            return inputField != null && inputField.isFocused;
        }
    }

    // the game waits for an answer: a menu, the split window, a message, or an item hangs on the pointer
    static bool Asked
    {
        get
        {
            var itemUiContext = ItemUiContext.Instance;
            if (itemUiContext == null)
                return false;
            static bool Up(Component c) => c != null && c.gameObject.activeInHierarchy;
            return Up(itemUiContext._draggedItemView)
                || Up(itemUiContext._contextMenu)
                || Up(itemUiContext._splitDialog)
                || Up(itemUiContext._messageWindow)
                || Up(itemUiContext._scrolledMessageWindow)
                || Up(itemUiContext._itemsListWindow)
                || Up(itemUiContext._handoverItemsWindow)
                || Up(itemUiContext._handoverQuestItemsWindow);
        }
    }
}

// the game's own small note. While the game closes, its parts are gone before this mod is told
static class Notes
{
    static readonly Hint hint = new(Show, Hide);
    static double Now => Time.realtimeSinceStartupAsDouble;

    static SimpleTooltip Note
    {
        get
        {
            var itemUiContext = ItemUiContext.Instance;
            if (itemUiContext == null)
                return null;
            var simpleTooltip = itemUiContext.Tooltip;
            return simpleTooltip == null ? null : simpleTooltip;
        }
    }

    static void Show(string text) => Note?.Show(text);
    static void Hide() => Note?.Close();
    internal static void Set(object who, string text) => hint.Set(who, text, Now);
    internal static void Tick() => hint.Tick(Now);
    internal static void Drop() => hint.Drop();
}
