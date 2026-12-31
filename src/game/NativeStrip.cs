using System;
using System.Collections.Generic;
using EFT.UI;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Objects = Il2CppSystem.Collections.Generic.List<UnityEngine.GameObject>;

namespace XicarusJei;

// Sample the native seven-state face once per panel. No copied scripts, listeners,
// game-owned state changes or added raycast targets. The existing sheet owns input.
internal sealed class NativeStrip
{
    // Keep donor order. A clipped stripe and its stencil form one layer.
    sealed class Piece
    {
        internal Image Art, Stencil;
        internal RawImage Raw;
        internal float X, Y;
    }

    sealed class Plate
    {
        internal readonly List<Piece> Layers = new();
        internal TextMeshProUGUI Text;
        internal Image Icon;
    }

    sealed class Skin
    {
        internal readonly Plate[] Plates = new Plate[7];
        internal Skin(ToggleEFT donor)
        {
            var sets = new[]
            {
                donor._disabledStateObjects,
                donor._offStateObjects,
                donor._offHoverStateObjects,
                donor._offPressedStateObjects,
                donor._onStateObjects,
                donor._onHoverStateObjects,
                donor._onPressedStateObjects
            };
            var states = new Dictionary<IntPtr, int>();
            for (int n = 0; n < sets.Length; n++)
            {
                Objects list = sets[n];
                for (int j = 0; list != null && j < list.Count; j++)
                {
                    var gameObjectG = list[j];
                    if (gameObjectG != null)
                        states[gameObjectG.Pointer] = states.GetValueOrDefault(gameObjectG.Pointer) | (1 << n);
                }

                Plates[n] = new Plate();
            }

            var button = donor.transform.TryCast<RectTransform>();
            Piece Sample(Image art, RawImage raw, Image stencil)
            {
                var src = stencil != null ? stencil.rectTransform : art != null ? art.rectTransform : raw.rectTransform;
                float Margin(float layer, float face)
                {
                    // The active sort tab is 120x20, with 128x28 backgrounds
                    // and a 130x30 stencil. Measure each edge independently.
                    if (face <= 0 || layer <= 0)
                        return stencil != null ? 5 : 4;
                    return Math.Clamp((layer - face) * .5f, 0, 8);
                }

                return new Piece
                {
                    Art = art,
                    Raw = raw,
                    Stencil = stencil,
                    X = Margin(src.rect.width, button == null ? 0 : button.rect.width),
                    Y = Margin(src.rect.height, button == null ? 0 : button.rect.height)
                };
            }

            void Read(Transform t, int mask, Image stencil = null)
            {
                if (states.TryGetValue(t.gameObject.Pointer, out var which))
                    mask &= which;
                else if (t != donor.transform && !t.gameObject.activeSelf)
                    return;
                if (mask == 0)
                    return;
                var text = t.GetComponent<TextMeshProUGUI>();
                var image = t.GetComponent<Image>();
                var raw = t.GetComponent<RawImage>();
                var clip = t.GetComponent<UnityEngine.UI.Mask>();
                if (clip != null && !clip.showMaskGraphic)
                {
                    // Never flatten a hidden mask, or draw its tiles unbounded.
                    // Omit an unsupported subtree instead of exposing a solid rectangle.
                    if (!clip.enabled || image == null || !image.enabled || stencil != null)
                        return;
                    for (int i = 0; i < t.childCount; i++)
                        Read(t.GetChild(i), mask, image);
                    return;
                }

                for (int i = 0; i < 7; i++)
                {
                    if ((mask & (1 << i)) == 0)
                        continue;
                    var plate = Plates[i];
                    if (text != null && text.enabled)
                        plate.Text = text;
                    if (raw != null && raw.enabled && stencil == null)
                        plate.Layers.Add(Sample(null, raw, null));
                    if (image == null || !image.enabled)
                        continue;
                    var r = image.rectTransform.rect;
                    if (stencil == null
                        && image.type == Image.Type.Simple
                        && image.sprite != null
                        && (t.name.Contains("icon", StringComparison.OrdinalIgnoreCase)
                            || (r.width >= 8 && r.width <= 24 && Mathf.Abs(r.width - r.height) < 3)))
                        plate.Icon = image;
                    else if (stencil != null || r.width > 24 || r.width <= 0 || image.type != Image.Type.Simple)
                        plate.Layers.Add(Sample(image, null, stencil));
                }

                for (int i = 0; i < t.childCount; i++)
                    Read(t.GetChild(i), mask, stencil);
            }

            Read(donor.transform, 127);
            if (states.Count == 0)
                throw new InvalidOperationException("empty button states");
            for (int i = 0; i < 7; i++)
            {
                var plate = Plates[i];
                if (plate.Text != null && plate.Layers.Count > 0)
                    continue;
                if (i == 1 || i == 4)
                    throw new InvalidOperationException("missing native label or background");
                Plates[i] = Plates[i < 4 ? 1 : 4];
            }
        }
    }

    // Group by draw order, not graphic type. Reusing a tile across hover,
    // pressed and disabled states must not move the overlay below its stripes.
    sealed class Surface
    {
        readonly RectTransform root;
        Image plain, clip, stripe;
        RawImage raw;
        internal Surface(RectTransform parent)
        {
            root = Stretch("skin", parent);
        }

        static RectTransform Stretch(string name, RectTransform parent)
        {
            var rectTransform = Panel.Node(name, parent);
            rectTransform.anchorMin = Vector2.zero;
            rectTransform.anchorMax = Vector2.one;
            rectTransform.offsetMin = rectTransform.offsetMax = Vector2.zero;
            return rectTransform;
        }

        static void Copy(Image src, Image dst)
        {
            dst.raycastTarget = false;
            dst.sprite = src.overrideSprite ?? src.sprite;
            dst.type = src.type;
            dst.preserveAspect = src.preserveAspect;
            dst.fillCenter = src.fillCenter;
            dst.pixelsPerUnitMultiplier = src.pixelsPerUnitMultiplier;
            dst.color = src.color;
            dst.material = src.material;
        }

        internal void Hide() => root.gameObject.SetActive(false);
        internal void Show(Piece layer)
        {
            root.offsetMin = new Vector2(-layer.X, -layer.Y);
            root.offsetMax = new Vector2(layer.X, layer.Y);
            bool masked = layer.Stencil != null;
            if (clip != null)
                clip.gameObject.SetActive(masked);
            if (plain != null)
                plain.gameObject.SetActive(!masked && layer.Art != null);
            if (raw != null)
                raw.gameObject.SetActive(layer.Raw != null);
            if (masked)
            {
                if (clip == null)
                {
                    var holder = Stretch("stripe mask", root);
                    holder.gameObject.SetActive(false);
                    clip = holder.gameObject.AddComponent<Image>();
                    clip.raycastTarget = false;
                    var stencil = holder.gameObject.AddComponent<UnityEngine.UI.Mask>();
                    stencil.showMaskGraphic = false;
                    stripe = Stretch("stripes", holder).gameObject.AddComponent<Image>();
                    stripe.maskable = true;
                }

                Copy(layer.Stencil, clip);
                Copy(layer.Art, stripe);
                clip.gameObject.SetActive(true);
            }
            else if (layer.Art != null)
            {
                if (plain == null)
                    plain = Stretch("face", root).gameObject.AddComponent<Image>();
                Copy(layer.Art, plain);
            }
            else
            {
                if (raw == null)
                    raw = Stretch("texture", root).gameObject.AddComponent<RawImage>();
                raw.raycastTarget = false;
                raw.texture = layer.Raw.texture;
                raw.material = layer.Raw.material;
                raw.uvRect = layer.Raw.uvRect;
                raw.color = layer.Raw.color;
            }

            root.gameObject.SetActive(true);
        }
    }

    sealed class Tile
    {
        internal readonly RectTransform Root;
        internal readonly List<Slot<Image>> Icons = new();
        internal readonly List<Slot<TextMeshProUGUI>> Words = new();
        readonly List<Surface> layers = new();
        internal ControlFaces.Face Face;
        internal Plate Current;
        bool dim, on = true;
        float x = float.NaN, y, wide, high;
        internal Tile(Transform parent)
        {
            Root = Panel.Node("control", parent);
        }

        internal void On(bool now)
        {
            if (on == now)
                return;
            Root.gameObject.SetActive(now);
            on = now;
        }

        internal void Put(Zone z)
        {
            if (x == z.X && y == z.Y && wide == z.W && high == z.H)
                return;
            (x, y, wide, high) = (z.X, z.Y, z.W, z.H);
            Panel.Put(Root, x, y, wide, high);
        }

        // it has the look of this state already
        internal bool Has(object style, bool wasDim) => ReferenceEquals(style, Current) && wasDim == dim;
        internal void Draw(Skin skin, bool hover, bool down)
        {
            var plate = skin.Plates[Face.Disabled ? 0 : (Face.Lit ? 4 : 1) + (down ? 2 : hover ? 1 : 0)];
            if (Current == plate && dim == Face.Disabled)
                return;
            dim = Face.Disabled;
            Current = plate;
            int i = 0;
            foreach (var layer in plate.Layers)
            {
                if (i == layers.Count)
                    layers.Add(new Surface(Root));
                layers[i++].Show(layer);
            }

            for (; i < layers.Count; i++)
                layers[i].Hide();
            foreach (var slot in Icons)
                Tint(slot);
            foreach (var slotT in Words)
                Style(slotT);
        }

        Color Ink(Color ink)
        {
            // Native disabled labels already have a quarter alpha.
            if (dim)
                ink.a = Math.Min(ink.a, .25f);
            return ink;
        }

        internal void Tint(Slot<Image> g)
        {
            g.Of.color = Ink(Current.Icon != null ? Current.Icon.color : Current.Text.color);
            g.Style = Current;
            g.Dim = dim;
        }

        internal void Style(Slot<TextMeshProUGUI> slot)
        {
            slot.Style = null;
            var proUGUI = slot.Of;
            var label = Current.Text;
            proUGUI.font = label.font;
            proUGUI.fontSharedMaterial = label.fontSharedMaterial;
            proUGUI.fontStyle = label.fontStyle;
            proUGUI.fontWeight = label.fontWeight;
            proUGUI.characterSpacing = label.characterSpacing;
            proUGUI.color = Ink(label.color);
            slot.Style = Current;
            slot.Dim = dim;
        }
    }

    readonly ControlFaces map = new();
    readonly Dictionary<ControlFaces.Face, Tile> active = new();
    readonly List<Tile> normal = new(), menus = new();
    readonly RectTransform below, above;
    Skin skin;
    bool tried;
    string last, pressed;
    Tile current;
    internal NativeStrip(RectTransform below, RectTransform above)
    {
        this.below = below;
        this.above = above;
    }

    // First Begin, then More until it says no: one control at a time.
    List<ControlFaces.Face> order;
    int next, a, b;
    internal void Begin(ToggleEFT donor, Canvas canvas)
    {
        order = null;
        if (donor == null || tried && skin == null)
        {
            Hide();
            return;
        }

        try
        {
            tried = true;
            skin ??= new Skin(donor);
            map.Read(canvas);
            active.Clear();
            current = null;
            next = a = b = 0;
            order = map.All;
        }
        catch (Exception error)
        {
            Fallback(error);
        }
    }

    internal bool More()
    {
        if (order == null)
            return false;
        try
        {
            if (next == order.Count)
            {
                Off(normal, a);
                Off(menus, b);
                order = null;
                return false;
            }

            var face = order[next++];
            var list = face.Top ? menus : normal;
            var n = face.Top ? b++ : a++;
            if (list.Count == n)
            {
                list.Add(new Tile(face.Top ? above : below));
                Painter.Made += 6;
            }

            var tile = list[n];
            tile.Face = face;
            tile.Icons.Clear();
            tile.Words.Clear();
            tile.Put(face.Hit);
            tile.On(true);
            tile.Draw(skin, false, false);
            active.Add(face, tile);
            return true;
        }
        catch (Exception error)
        {
            Fallback(error);
            return false;
        }
    }

    static void Off(List<Tile> slots, int start)
    {
        for (int i = start; i < slots.Count; i++)
            slots[i].On(false);
    }

    // before the first page: the game's button is looked at
    internal void Ready(ToggleEFT donor)
    {
        if (donor == null || tried)
            return;
        try
        {
            tried = true;
            skin = new Skin(donor);
        }
        catch (Exception error)
        {
            Fallback(error);
        }
    }

    internal void Rest()
    {
        order = null;
        Hide();
    }

    void Hide()
    {
        active.Clear();
        current = null;
        last = pressed = null;
        Off(normal, 0);
        Off(menus, 0);
    }

    void Fallback(Exception e)
    {
        skin = null;
        tried = true;
        order = null;
        Hide();
        Plugin.L.LogWarning("JEI keeping browser fallback controls: " + e.Message);
    }

    bool For(Box box, out Tile tile)
    {
        tile = null;
        return active.Count > 0 && map.ByPart.TryGetValue(box, out var face) && active.TryGetValue(face, out tile);
    }

    internal bool Owns(Zone hit) => hit != null && active.Count > 0 && map.ByZone.ContainsKey(hit);
    internal bool Caption(Box box) => For(box, out _);
    internal bool Replaces(Box box) => box.Shape is Shape.Fill or Shape.Frame && For(box, out _);
    // fresh: it was painted just now, so the button's look has to come over it again
    internal void Bind(Box box, Slot<Image> icon, bool fresh)
    {
        if (!For(box, out var tile))
            return;
        tile.Icons.Add(icon);
        if (fresh || !tile.Has(icon.Style, icon.Dim))
            tile.Tint(icon);
    }

    internal void Bind(Box box, Slot<TextMeshProUGUI> slot, bool fresh)
    {
        if (!For(box, out var tile))
            return;
        tile.Words.Add(slot);
        if (fresh || !tile.Has(slot.Style, slot.Dim))
            tile.Style(slot);
        if (!fresh)
            return;
        var label = slot.Of;
        label.fontSizeMax = Math.Min(box.Size, box.H - 3);
        label.fontSizeMin = Math.Min(11, label.fontSizeMax);
        label.enableAutoSizing = true;
    }

    internal void Point(Zone at, int sounded)
    {
        if (active.Count == 0)
            return;
        try
        {
            var tile = Owns(at) ? active[map.ByZone[at]] : null;
            string id = tile?.Face.Hit.Id;
            if (current != null && current != tile)
                current.Draw(skin, false, false);
            if (!Input.GetMouseButton(0))
                pressed = null;
            bool click = Input.GetMouseButtonDown(0) && id != null;
            if (click)
                pressed = id;
            if (tile != null)
            {
                tile.Draw(skin, true, pressed == id);
                if (sounded != Time.frameCount && (click || last != id))
                    Panel.Sound(click ? "click" : "page");
            }

            last = id;
            current = tile;
        }
        catch (Exception error)
        {
            Fallback(error);
            Panel.Repaint();
        }
    }
}
