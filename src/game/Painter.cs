using System;
using System.Collections.Generic;
using System.Linq;
using Comfort.Common;
using EFT;
using EFT.InventoryLogic;
using EFT.UI;
using EFT.UI.DragAndDrop;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace XicarusJei;

sealed class Slot<T> where T : Graphic
{
    internal readonly T Of; internal readonly RectTransform Rect; bool on = true; internal Box Was; internal IntPtr Art; internal bool Bound;
    internal object Style; internal bool Dim;
    internal Slot(T of) { Of = of; Rect = of.rectTransform; }
    internal void On(bool now) { if (on == now) return; Of.gameObject.SetActive(now); on = now; }
}

sealed class Painter
{
    readonly RectTransform[] layer = new RectTransform[3]; readonly List<Slot<Image>> fills = new(), icons = new(); readonly List<Slot<TextMeshProUGUI>> words = new(), captions = new(); int f, i, w, cap;
    internal readonly RectTransform Skins;
    public Painter(Transform root, string name)
    {
        layer[0] = Panel.Node(name + 0, root);
        Skins = Panel.Node(name + " native controls", root);
        for (var n = 1; n < 3; n++) layer[n] = Panel.Node(name + n, root);
    }
    public void Begin() => cap = f = i = w = 0;
    public void End() { Off(captions, cap); Off(fills, f); Off(icons, i); Off(words, w); }
    public void Rest() { Begin(); End(); }
    static void Off<T>(List<Slot<T>> l, int from) where T : Graphic { for (var n = from; n < l.Count; n++) l[n].On(false); }
    internal static int Made;
    static Slot<T> Next<T>(List<Slot<T>> l, ref int n, Func<T> make) where T : Graphic { if (n == l.Count) { l.Add(new(make())); Made += typeof(T) == typeof(TextMeshProUGUI) ? 2 : 1; } return l[n++]; }
    static Material edge; static Material Edge(TextMeshProUGUI t)
    {
        if (edge != null) return edge; edge = new Material(t.font.material) { hideFlags = HideFlags.HideAndDontSave }; edge.EnableKeyword("OUTLINE_ON"); edge.SetFloat("_OutlineWidth", .2f); edge.SetColor("_OutlineColor", Color.black); edge.SetFloat("_FaceDilate", .1f); return edge;
    }
    static Image Picture(Transform t) { var p = Panel.Node("p", t).gameObject.AddComponent<Image>(); p.raycastTarget = false; return p; }
    internal static TextMeshProUGUI Words(RectTransform r, float size)
    {
        var t = r.gameObject.AddComponent<TextMeshProUGUI>(); var like = ItemUiContext.Instance?.Tooltip?._label; if (like != null) t.font = like.font;
        t.fontSize = size; t.raycastTarget = false; t.richText = false; t.alignment = TextAlignmentOptions.MidlineLeft; t.textWrappingMode = TextWrappingModes.NoWrap; return t;
    }

    internal void Move(Box b) { foreach (var s in fills) if (ReferenceEquals(s.Was, b)) { Panel.Put(s.Rect, b.X, b.Y, b.W, b.H); return; } }
    public void Draw(Box b, NativeStrip surface)
    {
        if (surface.Replaces(b)) return;
        if (b.Shape == Shape.Text)
        {
            var s = surface.Caption(b) ? Next(captions, ref cap, () => Words(Panel.Node("caption", layer[2]), 14)) : Next(words, ref w, () => Words(Panel.Node("w", layer[2]), 14)); var fresh = !b.Same(s.Was);
            if (fresh)
            {
                s.Was = null; var t = s.Of; Panel.Put(s.Rect, b.X, b.Y, b.W, b.H); t.text = b.Text;
                t.fontSize = b.Size; t.color = Panel.Paint(b.Color, b.Alpha); t.fontStyle = b.Bold ? FontStyles.Bold : FontStyles.Normal; t.textWrappingMode = b.Wrap ? TextWrappingModes.Normal : TextWrappingModes.NoWrap; t.overflowMode = b.Edge ? TextOverflowModes.Truncate : TextOverflowModes.Ellipsis; var m = b.Edge ? Edge(t) : t.font.material; if (t.fontSharedMaterial != m) t.fontSharedMaterial = m;
                t.alignment = b.Align == 0 ? TextAlignmentOptions.MidlineLeft : b.Align == 1 ? TextAlignmentOptions.Midline : TextAlignmentOptions.MidlineRight;
            }
            surface.Bind(b, s, fresh); s.Was = b; s.On(true); return;
        }
        if (b.Shape is Shape.Fill or Shape.Frame)
        {
            var s = Next(fills, ref f, () => Picture(layer[0])); if (!b.Same(s.Was))
            {
                s.Was = null; var p = s.Of; var frame = b.Shape == Shape.Frame; p.sprite = frame ? Pictures.Frame : null; p.type = frame ? Image.Type.Sliced : Image.Type.Simple; p.fillCenter = !frame;
                p.color = Panel.Paint(b.Color, b.Alpha); if (b.Id != null) GameBar.Dress(p, b.Id); Panel.Put(s.Rect, b.X, b.Y, b.W, b.H); s.Was = b;
            }
            s.On(true); return;
        }
        var o = Next(icons, ref i, () => Picture(layer[1])); var face = b.Shape == Shape.Face ? Faces.Of(b.Id) : null; var art = face != null ? face : Pictures.Icon(b.Text); var bound = surface.Caption(b);
        var other = !b.Same(o.Was) || o.Art != art.Pointer || o.Bound != bound; if (other)
        {
            o.Was = null; o.Of.preserveAspect = true; o.Of.sprite = art; o.Of.color = face != null ? Color.white : Panel.Paint(b.Color, b.Alpha);
            if (face == null && b.Shape != Shape.Icon) Panel.Put(o.Rect, b.X + 8, b.Y + 3, b.W - 16, b.H - 16); else Panel.Put(o.Rect, b.X, b.Y, b.W, b.H);
        }
        surface.Bind(b, o, other); o.Was = b; o.Art = art.Pointer; o.Bound = bound; o.On(true);
    }
}

static class Pictures
{
    internal static Func<string, Sprite> Source = null;
    static readonly Dictionary<string, Sprite> made = new(); static Sprite frame;
    internal static Sprite Icon(string name) { if (Source?.Invoke(name) is { } other && other != null) return other; if (made.TryGetValue(name, out var s) && s != null) return s; const int n = 64; return made[name] = Make(Icons.Paint(name, n), n, 0); }
    internal static Sprite Frame { get { if (frame != null) return frame; var a = new byte[64]; for (var y = 0; y < 8; y++) for (var x = 0; x < 8; x++) if (x is 0 or 7 || y is 0 or 7) a[y * 8 + x] = 255; return frame = Make(a, 8, 1); } }
    static Sprite Make(byte[] alpha, int n, float border)
    {
        var t = new Texture2D(n, n, TextureFormat.RGBA32, border == 0, false) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp, filterMode = border == 0 ? FilterMode.Trilinear : FilterMode.Point };
        var c = new Color32[n * n]; for (var y = 0; y < n; y++) for (var x = 0; x < n; x++) c[(n - 1 - y) * n + x] = new Color32(255, 255, 255, alpha[y * n + x]);
        t.SetPixels32(c); t.Apply(border == 0, true);
        var s = Sprite.Create(t, new Rect(0, 0, n, n), new Vector2(.5f, .5f), 100, 0, SpriteMeshType.FullRect, new Vector4(border, border, border, border)); s.hideFlags = HideFlags.HideAndDontSave; return s;
    }
}

static class Faces
{
    static readonly Dictionary<string, Image> asked = new(); static Transform home; static int waiting; static float next;
    internal static Sprite Of(string trader)
    {
        if (asked.TryGetValue(trader, out var i)) return i != null ? i.sprite : null;
        if (home == null) { var g = new GameObject("JeiFace"); g.SetActive(false); UnityEngine.Object.DontDestroyOnLoad(g); home = g.transform; }
        i = Panel.Node(trader, home).gameObject.AddComponent<Image>(); asked[trader] = i;
        try { if (Singleton<GlobalConfiguration>.Instance.TradersSettings.TryGetValue(new MongoID(trader), out var s) && s != null) { s.GetAndAssignAvatar(i, Il2CppSystem.Threading.CancellationToken.None); waiting = 40; } } catch (Exception e) { Runner.Trouble("face", e); }
        return i.sprite;
    }
    static int seen;
    internal static bool News()
    {
        if (waiting <= 0 || Time.realtimeSinceStartup < next) return false; next = Time.realtimeSinceStartup + .25f; waiting--; var n = asked.Values.Count(i => i != null && i.sprite != null); if (n == seen) return false; seen = n; return true;
    }
}

sealed class Views
{
    sealed class Place { internal Slot<RawImage> Raw; internal Slot<Image> Dim; internal IntPtr Page; internal Rect Part, At; internal float Alpha = -1; }
    readonly RectTransform layer; readonly List<Box> boxes = new(); readonly List<Place> made = new(); public Views(Transform root) => layer = Panel.Node("items", root);
    public void Begin() => boxes.Clear();
    public void Want(Box b) => boxes.Add(b);
    public bool Grow() { if (made.Count >= boxes.Count) return false; Add(); Painter.Made += 2; return true; }
    void Add() { var r = Panel.Node("i", layer).gameObject.AddComponent<RawImage>(); r.raycastTarget = false; var d = Panel.Node("d", layer).gameObject.AddComponent<Image>(); d.raycastTarget = false; d.preserveAspect = true; var p = new Place { Raw = new(r), Dim = new(d) }; p.Raw.On(false); p.Dim.On(false); made.Add(p); }
    public void Rest() { foreach (var p in made) { p.Raw.On(false); p.Dim.On(false); } }
    public void Show() { for (var n = 0; Show(n); n++) { } }
    public bool Show(int n)
    {
        if (n >= boxes.Count && n >= made.Count) return false; if (n == made.Count) Add();
        var place = made[n]; if (n >= boxes.Count) { place.Raw.On(false); place.Dim.On(false); return true; } var b = boxes[n];
        Texture page = null; Rect part = default; float w = 1, h = 1; var has = !Data.Broken(b.Id) && (b.W > Look.Cell || b.H > Look.Cell || b.Text=="box" || Album.FailedIcon(b.Id)) ? Sharp.Of(b.Id, out page, out part, out w, out h) : false; if (!has && Album.Of(b.Id, out var p, out part, out w, out h)) { has = true; page = p; }
        var alpha = b.Alpha;
        if (!has && b.Top && b.Text=="round")
        {
            if (Data.Broken(b.Id) || !Sharp.Of(b.Id,out page,out part,out w,out h) || w<=0 || h<=0) { place.Raw.On(false); place.Dim.On(false); return true; }
            has = true; alpha = 1;
        }
        if (!has)
        {
            var art = Pictures.Icon(b.Text); var s = place.Dim; if (!b.Same(s.Was) || s.Art != art.Pointer)
            {
                s.Was = null; s.Of.sprite = art; s.Of.color = Panel.Paint(b.Color, b.Alpha); var size = Math.Min(26, Math.Min(b.W, b.H)); Panel.Put(s.Rect, b.X + (b.W - size) / 2, b.Y + (b.H - size) / 2, size, size); s.Was = b; s.Art = art.Pointer;
            }
            place.Raw.On(false); s.On(true); return true;
        }
        var k = Math.Min(b.W / w, b.H / h); var at = new Rect(b.X + (b.W - w * k) / 2, b.Y + (b.H - h * k) / 2, w * k, h * k);
        if (place.Page != page.Pointer || place.Part != part || place.At != at || place.Alpha != alpha)
        {
            place.Alpha = -1; var raw = place.Raw.Of; raw.texture = page; raw.uvRect = part; raw.color = new Color(1, 1, 1, alpha); Panel.Put(place.Raw.Rect, at.x, at.y, at.width, at.height); (place.Page, place.Part, place.At, place.Alpha) = (page.Pointer, part, at, alpha);
        }
        place.Dim.On(false); place.Raw.On(true); return true;
    }
    public IReadOnlyList<Box> Boxes => boxes;
}

static class Sharp
{
    static readonly Dictionary<string, ItemIcon> icons = new(); static readonly Queue<string> open = new(); static float next; static int seen;
    internal static bool Of(string id, out Texture page, out Rect part, out float w, out float h)
    {
        page = null; part = default; w = h = 1; if (!icons.TryGetValue(id, out var i)) { icons[id] = null; open.Enqueue(id); return false; } var s = i?.Sprite; if (s == null) return false;
        var t = s.texture; var r = s.textureRect; page = t; w = r.width; h = r.height; part = new Rect(r.x / t.width, r.y / t.height, w / t.width, h / t.height); return true;
    }
    internal static void Tick() { if (open.Count == 0) return; var id = open.Dequeue(); if (!icons.ContainsKey(id)) return; try { icons[id] = ItemViewFactory.LoadItemIcon(Shown.Of(id)); } catch (Exception e) { Runner.Trouble("large picture " + id, e); } }
    internal static bool News() { if (icons.Count == 0 || Time.realtimeSinceStartup < next) return false; next = Time.realtimeSinceStartup + .2f; var n = icons.Values.Count(i => i?.Sprite != null); if (n == seen) return false; seen = n; return true; }
    internal static void Clear() { icons.Clear(); open.Clear(); seen = 0; }
}

static class Inspector
{
    static HideoutItemView view;
    internal static void Open(Entry e)
    {
        Clear(); if (e.Broken || Data.Broken(e.Image)) { Data.Browser.Say(false,"Lookup only"); return; } var item = Shown.Of(e.Image); var ui = ItemUiContext.Instance; view = HideoutItemView.Create(item, new DefaultItemContext(item, EItemViewType.Hideout), ItemRotation.Horizontal, item.Parent.GetOwner().Cast<ItemController>(), ui, ui._insuranceCompany, ui.WishlistManager, true);
        view.transform.SetParent(Panel.Hidden, false); view.NewContextInteractions.ExecuteInteraction(EItemInfoButton.Inspect);
    }
    internal static void Clear() { var v = view; view = null; if (v != null) v.Kill(); }
    internal static void Forget() => view = null;
}
