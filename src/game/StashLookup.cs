using System;
using System.Collections.Generic;
using Comfort.Common;
using EFT.UI;
using SPTushonka.Reflection.Patching;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace XicarusJei;

internal static class StashLookup
{
    static ItemsPanel host;
    static InventoryScreen screen;
    static SimpleStashPanel stash;
    static Il2CppSystem.Threading.Tasks.Task loading;
    static RectTransform button;
    static TextMeshProUGUI label;
    static NativeTab face;
    static Sprite displayed;
    static readonly IntPtr MenuSymbols = new(-1);
    static Sprite Icon => showing
        ? InventorySymbols.Of("case") ?? InventorySymbols.Of("loot") ?? InventorySymbols.Of("back")
        : InventorySymbols.Of("grid") ?? InventorySymbols.Of("search") ?? InventorySymbols.Of("info");
    static bool showing, peeking;
    internal static ItemsPanel Host => host;
    internal static int Version => version;
    static int version;
    static int readyFrame;
    static float expires, positionAt;
    internal static bool Attached => !ReferenceEquals(host, null);
    internal static bool Showing => Attached && showing;
    internal static bool Native => Attached && (!showing || peeking);

    internal static bool Owns(InventoryScreen inventory) => Attached && inventory != null && inventory == screen;
    static bool OutsideRaid => !Singleton<EFT.GameWorld>.Instantiated ||
        Singleton<EFT.GameWorld>.Instance?.TryCast<HideoutGameWorld>() != null;

    internal static void Watch(ItemsPanel panel, Il2CppSystem.Threading.Tasks.Task task)
    {
        if (panel == null || panel._simpleStashPanel == null || !OutsideRaid || Runner.Rests("stash")) return;
        var parent = panel.GetComponentInParent<InventoryScreen>(true);
        if (parent == null || parent._itemsPanel != panel) return;
        screen = parent;
        host = panel;
        stash = panel._simpleStashPanel;
        loading = task;
        readyFrame = Time.frameCount + 3;
        expires = Time.realtimeSinceStartup + 15;
        Album.StashVisible(true);
    }

    internal static bool Valid()
    {
        if (!Controls.Enabled || host == null || stash == null || screen == null || !OutsideRaid ||
            host._wasClosed || host._currentTab != ItemsPanel.EItemsTab.Gear ||
            screen._itemsPanel != host || host._simpleStashPanel != stash ||
            !screen.gameObject.activeInHierarchy || !host.gameObject.activeInHierarchy ||
            !stash.gameObject.activeInHierarchy) return false;
        var own = host._inventory?.Stash ?? host._inventoryController?.Inventory?.Stash;
        return own != null && stash._item?.Pointer == own.Pointer;
    }

    internal static void Tick()
    {
        if (!Attached) return;
        if (host == null || screen == null || stash == null || !OutsideRaid ||
            (button == null && Time.realtimeSinceStartup > expires))
        { Panel.Close(); return; }
        if (loading != null)
        {
            if (!loading.IsCompleted) return;
            if (loading.IsFaulted || loading.IsCanceled) { Panel.Close(); return; }
            loading = null;
            readyFrame = Time.frameCount + 3;
        }
        if (!Valid())
        {
            if (button != null || Time.frameCount >= readyFrame) Panel.Close();
            return;
        }
        if (button == null)
        {
            if (showing) { Panel.Close(); return; }
            building.Begin(Make());
        }
        if (building.Busy)
        {
            var clock = Plugin.Clock;
            var done = building.Step(Runner.Share(4), int.MaxValue);
            Plugin.Time("stash/switch", clock);
            if (!done) return;
        }
        if (button.parent != stash.transform.parent) { Panel.Close(); return; }
        var since = Plugin.Clock;
        InventorySymbols.Tick();
        Plugin.Time("stash/symbols", since);
        if (face != null && !peeking)
        {
            face.Sync(showing);
            if (displayed != Icon) Paint();
        }
        Note();
        if (!showing && !peeking) { ShortcutGuard.Start(); var ready = Panel.Prepare(host, InventorySymbols.Ready && !wanted); if (wanted && ready) Toggle(version); }
        if (Time.realtimeSinceStartup >= positionAt)
        {
            positionAt = Time.realtimeSinceStartup + .5f;
            Position();
        }
    }

    static readonly object mark = new(); static string noted;
    static void Note()
    {
        var hot = !peeking && button.gameObject.activeInHierarchy && (face != null ? face.Hot : RectTransformUtility.RectangleContainsScreenPoint(button, Input.mousePosition, Eye));
        var text = hot ? KeyWords.Tip(showing ? "Stash" : "JEI", Data.Browser.FlipKey) : null;
        if (text != noted) Notes.Set(mark, noted = text);
    }
    static Camera Eye { get { var c = button.GetComponentInParent<UnityEngine.Canvas>(); return c == null || c.renderMode == RenderMode.ScreenSpaceOverlay ? null : c.worldCamera; } }
    internal static void Press() { if (button != null && !building.Busy) Toggle(version); }

    static readonly Slices building = new();
    static bool wanted;
    static IEnumerator<int> Make()
    {
        button = Panel.Node("JEI stash switch", stash.transform.parent);
        button.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
        button.gameObject.SetActive(false);
        InventorySymbols.Open(MenuSymbols);
        var image = button.gameObject.AddComponent<Image>();
        image.color = Color.clear;
        yield return 0;
        var copy = NativeTab.Begin(stash._sortingTableTab, button, true);
        while (copy != null && copy.Step()) yield return 0;
        yield return 0;
        face = copy is { Good: true } ? copy : null;
        image.raycastTarget = true;
        var hit = button.gameObject.AddComponent<Button>();
        hit.targetGraphic = image;
        hit.transition = Selectable.Transition.None;
        var nav = hit.navigation;
        nav.mode = Navigation.Mode.None;
        hit.navigation = nav;
        var stamp = ++version;
        hit.onClick.AddListener((Action)(() => Toggle(stamp)));
        if (face == null)
        {
            image.color = Panel.Paint(0x212529, 1);
            hit.transition = Selectable.Transition.ColorTint;
            label = Painter.Words(Panel.Node("label", button), 14);
            label.alignment = TextAlignmentOptions.Midline;
        }
        Paint();
    }

    static Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector3> corners;
    static Vector4 Box(RectTransform of, RectTransform parent)
    {
        corners ??= new(4); of.GetWorldCorners(corners); var area = parent.rect;
        Vector2 low = parent.InverseTransformPoint(corners[0]), high = parent.InverseTransformPoint(corners[2]);
        return new(low.x - area.xMin, area.yMax - high.y, high.x - area.xMin, area.yMax - low.y);
    }
    sealed class Lent { internal LayoutElement Size; internal float Min, Want, Full; internal TextMeshProUGUI Word; }
    static readonly List<Lent> lent = new();
    static void Lend(ToggleEFT tab)
    {
        if (tab == null || !tab.gameObject.activeSelf || lent.Exists(l => l.Size != null && l.Size.gameObject == tab.gameObject)) return;
        var size = tab.GetComponent<LayoutElement>(); if (size == null || size.ignoreLayout || size.preferredWidth is < 60 or > 260) return;
        lent.Add(new Lent { Size = size, Min = size.minWidth, Want = size.preferredWidth, Full = size.preferredWidth });
    }
    static void Set(Lent l, float width) { if (l.Size == null || Mathf.Abs(l.Size.preferredWidth - width) < .5f) return; l.Size.minWidth = width; l.Size.preferredWidth = width; }
    static void GiveBack() { foreach (var l in lent) if (l.Size != null) { l.Size.minWidth = l.Min; l.Size.preferredWidth = l.Want; } lent.Clear(); }

    static bool Row(RectTransform parent, out float x, out float y)
    {
        x = y = 0;
        if (stash._sortingTableTab?.transform.parent?.TryCast<RectTransform>() is not { } tabs || !tabs.gameObject.activeInHierarchy) return false;
        var row = Box(tabs, parent); if (row.w - row.y is < 10 or > 44 || row.x < -4 || row.z > parent.rect.width) return false;
        float next = parent.rect.width;
        if (stash._moneyCountPanel is { } money && money.gameObject.activeInHierarchy)
            for (var i = 0; i < money.transform.childCount; i++)
                if (money.transform.GetChild(i).TryCast<RectTransform>() is { } sum && sum.gameObject.activeSelf) { var b = Box(sum, parent); if (b.z > b.x + 1) next = Mathf.Min(next, b.x); }
        Lend(stash._searchTab); Lend(stash._sortingTableTab); lent.RemoveAll(l => l.Size == null || !l.Size.gameObject.activeSelf);
        float end = row.x, others = 0;
        for (var i = 0; i < tabs.childCount; i++)
        {
            if (tabs.GetChild(i).TryCast<RectTransform>() is not { } tab || !tab.gameObject.activeSelf) continue;
            var b = Box(tab, parent); if (b.x < row.x - 1 || b.z - b.x < 12) continue;
            end = Mathf.Max(end, b.z); if (!lent.Exists(l => l.Size.gameObject == tab.gameObject)) others += b.z - b.x + SwitchPlace.Apart;
        }
        if (lent.Count > 0)
        {
            var full = new float[lent.Count]; var words = new float[lent.Count];
            for (var i = 0; i < full.Length; i++)
            {
                var l = lent[i]; full[i] = l.Full;
                if (l.Word == null || !l.Word.gameObject.activeInHierarchy) { l.Word = null; foreach (var t in l.Size.GetComponentsInChildren<TextMeshProUGUI>(false)) { l.Word = t; break; } }
                words[i] = Mathf.Min(l.Full, SwitchPlace.Word + (l.Word != null ? l.Word.preferredWidth : l.Full) + SwitchPlace.End);
            }
            var wide = SwitchPlace.Tabs(full, words, Own("JEI"), next - row.x - others);
            end = row.x + others - SwitchPlace.Apart; for (var i = 0; i < wide.Length; i++) { Set(lent[i], wide[i]); end += wide[i] + SwitchPlace.Apart; }
        }
        x = end + SwitchPlace.Apart; y = Mathf.Round((row.y + row.w) / 2); return true;
    }
    static float Own(string caption) => face != null ? SwitchPlace.Word + face.Wide(caption) + SwitchPlace.End : SwitchPlace.Width / 2;
    static void Position()
    {
        if (button.parent.TryCast<RectTransform>() is not { } parent) return;
        float height = SwitchPlace.Height, width = Own(showing ? "STASH" : "JEI");
        var (x, y) = SwitchPlace.At(parent.rect.height);
        if (Row(parent, out var left, out var middle)) { x = left; y = middle - height / 2; }
        Panel.Put(button, x, y, width, height);
        if (label != null) Panel.Put(label.rectTransform, 0, 0, width, height);
        if (!peeking && !button.gameObject.activeSelf) button.gameObject.SetActive(true);
    }
    static void Paint()
    {
        var caption = showing ? "STASH" : "JEI";
        if (face != null) face.Paint(caption, displayed = Icon, showing);
        else { label.text = caption; label.color = Panel.Paint(Look.Text, 1); }
        Position();
        button.SetAsLastSibling();
    }

    internal static void Reveal()
    {
        if (!Showing) return;
        peeking=true;
        Album.StashVisible(true);
        Panel.Peek(true);
        if (button!=null) button.gameObject.SetActive(false);
    }
    internal static void ForgetPeek() => peeking=false;
    internal static void Recover(int stamp)
    {
        if (!peeking || stamp!=version) return;
        peeking=false;
        try
        {
            if (!Showing || !Valid()) { Panel.Close();return; }
            Album.StashVisible(false);
            Panel.Peek(false);
            button.gameObject.SetActive(true);
            Paint();
        }
        catch(Exception e) { Panel.Close(); Runner.Trouble("stash restore",e); }
    }

    static void Toggle(int stamp)
    {
        if (stamp != version || Controls.ConsoleOpen || !Attached || StashGrant.Carrying || StashGrant.UsedButton) return;
        try
        {
            if (!Valid()) { Panel.Close(); return; }
            if (showing) { Back(); return; }
            wanted = !Panel.Ready(host) && !Panel.Unprepared;
            if (wanted) return;
            showing = true;
            Album.StashVisible(false);
            Panel.OpenLookup(host);
            Paint();
            Panel.Sound("tab");
        }
        catch (Exception ex) { Panel.Close(); Runner.Trouble("stash", ex); }
    }

    internal static bool Back()
    {
        if (!Showing) return false;
        try
        {
            Panel.CloseView();
            showing = false;
            Album.StashVisible(true);
            Paint();
            Panel.Sound("tab");
        }
        catch (Exception ex) { Panel.Close(); Runner.Trouble("stash",ex); }
        return true;
    }

    internal static void End()
    {
        if (!Attached) return;
        ++version;
        var old = button;
        building.Drop(); wanted = false;
        GiveBack();
        host = null; screen = null; stash = null; loading = null;
        Notes.Set(mark, null); noted = null;
        button = null; label = null; face = null; displayed = null; showing = peeking = false; positionAt = 0;
        Tidy.All(Runner.Trouble,
            ("switch", () => { if (old != null) { old.gameObject.SetActive(false); UnityEngine.Object.Destroy(old.gameObject); } }),
            ("symbols", InventorySymbols.Rest),
            ("pictures", () => Album.StashVisible(false)));
    }
}

sealed class StashClosePatch : SPTushonka.Reflection.Patching.ModulePatch
{
    protected override System.Reflection.MethodBase GetTargetMethod() =>
        HarmonyLib.AccessTools.DeclaredMethod(typeof(InventoryScreen), nameof(InventoryScreen.Close));

    [PatchPrefix]
    static void Prefix(InventoryScreen __instance)
    {
        if (!StashLookup.Owns(__instance)) return;
        try { Panel.Close(); }
        catch (Exception ex) { Runner.Trouble("stash close", ex); }
    }
}

