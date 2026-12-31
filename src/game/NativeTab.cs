using System;
using System.Collections.Generic;
using EFT.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Objects = Il2CppSystem.Collections.Generic.List<UnityEngine.GameObject>;

namespace XicarusJei;

// Use fresh controls, never Instantiate a donor with subscriptions/group links or
// serialized persistent callbacks. Only graphics and local state references cross.
internal sealed class NativeTab
{
    readonly List<TextMeshProUGUI> labels = new();
    readonly List<Image> icons = new();
    readonly Dictionary<IntPtr, GameObject> copies = new();
    ToggleEFT tab;
    bool interactive;
    string caption;
    Sprite symbol;
    int state = -1;
    bool hovered;
    internal bool Hot => hovered;

    readonly Dictionary<string, float> wide = new();
    // how much room a word takes in it
    internal float Wide(string text)
    {
        if (wide.TryGetValue(text, out var w))
            return w;
        if (labels.Count == 0)
            return 45;
        w = Mathf.Ceil(labels[0].GetPreferredValues(text).x);
        if (w is < 8 or > 120)
            return 45;
        return wide[text] = w;
    }

    ToggleEFT source;
    RectTransform target, layer;
    IEnumerator<int> steps;
    // one object of it in every Step. Null: there is none to copy
    internal static NativeTab Begin(ToggleEFT source, RectTransform target, bool interactive = false)
    {
        if (source == null || target == null)
            return null;
        var layer = Panel.Node("native face", target);
        layer.gameObject.SetActive(false);
        layer.anchorMin = Vector2.zero;
        layer.anchorMax = Vector2.one;
        layer.offsetMin = layer.offsetMax = Vector2.zero;
        var result = new NativeTab
        {
            interactive = interactive,
            source = source,
            target = target,
            layer = layer
        };
        result.steps = result.CopyTree(source.transform, layer);
        return result;
    }

    // true: there is more to do. Good says how it ended
    internal bool Good { get; private set; }

    internal bool Step()
    {
        if (steps == null)
            return false;
        try
        {
            if (steps.MoveNext())
                return true;
            steps = null;
            var result = this;
            if (result.labels.Count == 0)
                throw new InvalidOperationException("tab has no TMP label");
            // Resolve every state locally before a component is activated.
            var off = result.Local(source._offStateObjects);
            var on = result.Local(source._onStateObjects);
            var offHover = result.Local(source._offHoverStateObjects);
            var onHover = result.Local(source._onHoverStateObjects);
            var offPressed = result.Local(source._offPressedStateObjects);
            var onPressed = result.Local(source._onPressedStateObjects);
            var disabled = result.Local(source._disabledStateObjects);
            if (on.Count == 0 || off.Count == 0)
                throw new InvalidOperationException("missing tab states");
            var toggleEFT = result.tab = (interactive ? target : layer).gameObject.AddComponent<ToggleEFT>();
            toggleEFT._toggleGroup = null;
            toggleEFT._offStateObjects = off;
            toggleEFT._onStateObjects = on;
            toggleEFT._offHoverStateObjects = offHover.Count == 0 ? off : offHover;
            toggleEFT._onHoverStateObjects = onHover.Count == 0 ? on : onHover;
            toggleEFT._offPressedStateObjects = offPressed.Count == 0 ? toggleEFT._offHoverStateObjects : offPressed;
            toggleEFT._onPressedStateObjects = onPressed.Count == 0 ? toggleEFT._onHoverStateObjects : onPressed;
            toggleEFT._disabledStateObjects = disabled.Count == 0 ? off : disabled;
            toggleEFT._states = null;
            result.copies.Clear();
            toggleEFT._enabled = interactive;
            toggleEFT.enabled = interactive;
            layer.gameObject.SetActive(true);
            Good = true;
            return false;
        }
        catch (Exception error)
        {
            steps = null;
            if (layer != null)
            {
                layer.gameObject.SetActive(false);
                UnityEngine.Object.Destroy(layer.gameObject);
            }

            Plugin.L.LogWarning("JEI native tab unavailable: " + error.Message);
            return false;
        }
    }

    Objects Local(Objects incoming)
    {
        var list = new Objects();
        if (incoming != null)
            for (int i = 0; i < incoming.Count; i++)
            {
                var obj = incoming[i];
                if (obj == null)
                    continue;
                if (!copies.TryGetValue(obj.Pointer, out var clone))
                    throw new InvalidOperationException("non-local state");
                list.Add(clone);
            }

        return list;
    }

    IEnumerator<int> CopyTree(Transform src, RectTransform dst)
    {
        if (copies.Count >= 160)
            throw new InvalidOperationException("unexpected tab tree");
        copies.Add(src.gameObject.Pointer, dst.gameObject);
        var source = src.GetComponent<Image>();
        if (source != null)
        {
            var img = dst.gameObject.AddComponent<Image>();
            img.raycastTarget = false;
            img.sprite = source.overrideSprite ?? source.sprite;
            img.color = source.color;
            img.material = source.material;
            img.type = source.type;
            img.fillCenter = source.fillCenter;
            img.preserveAspect = source.preserveAspect;
            img.pixelsPerUnitMultiplier = source.pixelsPerUnitMultiplier;
            img.enabled = source.enabled;
            var r = source.rectTransform.rect;
            if (source.type == Image.Type.Simple
                && img.sprite != null
                && (src.name.Contains("icon", StringComparison.OrdinalIgnoreCase)
                    || (r.width >= 8 && r.width <= 23 && Mathf.Abs(r.width - r.height) < 3)))
            {
                // Leave the donor grid in place until the requested live sprite resolves.
                // The donor's layout only sized the active sprite. Reuse the fixed
                // icon parent for all states so the selected icon cannot collapse.
                if (src.parent != null && string.Equals(src.parent.name, "Icon", StringComparison.OrdinalIgnoreCase))
                {
                    dst.anchorMin = Vector2.zero;
                    dst.anchorMax = Vector2.one;
                    dst.offsetMin = dst.offsetMax = Vector2.zero;
                }

                icons.Add(img);
            }
        }

        var raw = src.GetComponent<RawImage>();
        if (raw != null && source == null)
        {
            var copy = dst.gameObject.AddComponent<RawImage>();
            copy.raycastTarget = false;
            copy.material = raw.material;
            copy.texture = raw.texture;
            copy.uvRect = raw.uvRect;
            copy.color = raw.color;
            copy.enabled = raw.enabled;
        }

        // A stripe mask writes stencil data. Drawing its white sprite without
        // the Mask component would cover the normal, selected and disabled faces.
        var stencil = src.GetComponent<UnityEngine.UI.Mask>();
        if (stencil != null)
        {
            if (source == null && raw == null)
                throw new InvalidOperationException("mask without a graphic");
            var local = dst.gameObject.AddComponent<UnityEngine.UI.Mask>();
            local.showMaskGraphic = stencil.showMaskGraphic;
            local.enabled = stencil.enabled;
        }

        var label = src.GetComponent<TextMeshProUGUI>();
        if (label != null)
        {
            var t = dst.gameObject.AddComponent<TextMeshProUGUI>();
            t.raycastTarget = false;
            t.richText = false;
            t.font = label.font;
            t.fontSharedMaterial = label.fontSharedMaterial;
            t.fontSize = label.fontSize;
            t.fontStyle = label.fontStyle;
            t.fontWeight = label.fontWeight;
            t.characterSpacing = label.characterSpacing;
            t.wordSpacing = label.wordSpacing;
            t.color = label.color;
            t.alignment = label.alignment;
            t.margin = label.margin;
            t.textWrappingMode = TextWrappingModes.NoWrap;
            t.overflowMode = TextOverflowModes.Truncate;
            labels.Add(t);
        }

        yield return 0;
        for (int i = 0; i < src.childCount; i++)
        {
            var child = src.GetChild(i).TryCast<RectTransform>();
            if (child == null || child.GetComponent<TMP_SubMeshUI>() != null)
                continue;
            var node = Panel.Node(child.name, dst);
            node.anchorMin = child.anchorMin;
            node.anchorMax = child.anchorMax;
            node.pivot = child.pivot;
            node.sizeDelta = child.sizeDelta;
            node.anchoredPosition = child.anchoredPosition;
            node.localScale = child.localScale;
            node.localRotation = child.localRotation;
            node.gameObject.SetActive(child.gameObject.activeSelf);
            var below = CopyTree(child, node);
            while (below.MoveNext())
                yield return 0;
        }
    }

    internal void Paint(string text, Sprite icon, bool lit, bool hover = false, bool down = false, bool enabled = true)
    {
        if (tab == null)
            return;
        if (caption != text)
        {
            caption = text;
            foreach (var proUGUI in labels)
                proUGUI.text = text;
        }

        if (symbol != icon)
        {
            symbol = icon;
            foreach (var i in icons)
            {
                i.sprite = icon;
                i.preserveAspect = true;
                i.enabled = icon != null;
            }
        }

        if (interactive)
        {
            tab._isOn = lit;
            tab._enabled = enabled;
            tab.UpdateState();
            return;
        }

        var kind = !enabled
            ? ToggleEFT.EToggleInternalState.Disabled
            : lit
                ? (down
                    ? ToggleEFT.EToggleInternalState.OnPressed
                    : hover ? ToggleEFT.EToggleInternalState.OnHover : ToggleEFT.EToggleInternalState.On)
                : (down
                    ? ToggleEFT.EToggleInternalState.OffPressed
                    : hover ? ToggleEFT.EToggleInternalState.OffHover : ToggleEFT.EToggleInternalState.Off);
        int next = (int)kind;
        if (state == next)
            return;
        state = next;
        tab.CurrentState = kind;
    }

    // Native handlers own hover and press. Only an accepted left click changes the page.
    internal void Sync(bool lit)
    {
        if (tab == null)
            return;
        if (tab._isOn != lit)
        {
            tab._isOn = lit;
            tab.UpdateState();
        }

        var hot = tab._hover;
        if (hot && !hovered)
            Panel.Sound("page");
        hovered = hot;
    }
}
