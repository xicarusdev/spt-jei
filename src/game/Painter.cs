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

// one object of the panel and what was painted on it last. Every question to the game costs, so what is right already is not
// touched
sealed class Slot<T>
    where T : Graphic
{
    internal readonly T Of;
    internal readonly RectTransform Rect;
    bool on = true;
    internal Box Was;
    internal IntPtr Art;
    internal bool Bound;
    // the state of the button it belongs to
    internal object Style;
    internal bool Dim;
    internal Slot(T of)
    {
        Of = of;
        Rect = of.rectTransform;
    }

    internal void On(bool now)
    {
        if (on == now)
            return;
        Of.gameObject.SetActive(now);
        on = now;
    }
}

// fills and frames below, drawings above them, words on top. Every object is used again on the next page
sealed class Painter
{
    readonly RectTransform[] layer = new RectTransform[3];
    readonly List<Slot<Image>> fills = new(), icons = new();
    readonly List<Slot<TextMeshProUGUI>> words = new(), captions = new();
    int f, i, w, cap;
    internal readonly RectTransform Skins;
    public Painter(Transform root, string name)
    {
        layer[0] = Panel.Node(name + 0, root);
        Skins = Panel.Node(name + " native controls", root);
        for (var n = 1; n < 3; n++)
            layer[n] = Panel.Node(name + n, root);
    }

    public void Begin() => cap = f = i = w = 0;
    public void End()
    {
        Off(captions, cap);
        Off(fills, f);
        Off(icons, i);
        Off(words, w);
    }

    // nothing is seen of it until it is painted again
    public void Rest()
    {
        Begin();
        End();
    }

    static void Off<T>(List<Slot<T>> l, int from)
        where T : Graphic
    {
        for (var n = from; n < l.Count; n++)
            l[n].On(false);
    }

    // how much was made that was not there before, words count double
    internal static int Made;
    static Slot<T> Next<T>(List<Slot<T>> l, ref int n, Func<T> make)
        where T : Graphic
    {
        if (n == l.Count)
        {
            l.Add(new(make()));
            Made += typeof(T) == typeof(TextMeshProUGUI) ? 2 : 1;
        }

        return l[n++];
    }

    // one material for all words with a black edge
    static Material edge;
    static Material Edge(TextMeshProUGUI t)
    {
        if (edge != null)
            return edge;
        edge = new Material(t.font.material)
        {
            hideFlags = HideFlags.HideAndDontSave
        };
        edge.EnableKeyword("OUTLINE_ON");
        edge.SetFloat("_OutlineWidth", .2f);
        edge.SetColor("_OutlineColor", Color.black);
        edge.SetFloat("_FaceDilate", .1f);
        return edge;
    }

    static Image Picture(Transform t)
    {
        var image = Panel.Node("p", t).gameObject.AddComponent<Image>();
        image.raycastTarget = false;
        return image;
    }

    internal static TextMeshProUGUI Words(RectTransform r, float size)
    {
        var proUGUI = r.gameObject.AddComponent<TextMeshProUGUI>();
        var like = ItemUiContext.Instance?.Tooltip?._label;
        if (like != null)
            proUGUI.font = like.font;
        proUGUI.fontSize = size;
        proUGUI.raycastTarget = false;
        proUGUI.richText = false;
        proUGUI.alignment = TextAlignmentOptions.MidlineLeft;
        proUGUI.textWrappingMode = TextWrappingModes.NoWrap;
        return proUGUI;
    }

    // a box that is painted already is somewhere else now
    internal void Move(Box b)
    {
        foreach (var slot in fills)
            if (ReferenceEquals(slot.Was, b))
            {
                Panel.Put(slot.Rect, b.X, b.Y, b.W, b.H);
                return;
            }
    }

    public void Draw(Box b, NativeStrip surface)
    {
        if (surface.Replaces(b))
            return;
        if (b.Shape == Shape.Text)
        {
            var slot = surface.Caption(b)
                ? Next(captions, ref cap, () => Words(Panel.Node("caption", layer[2]), 14))
                : Next(words, ref w, () => Words(Panel.Node("w", layer[2]), 14));
            var fresh = !b.Same(slot.Was);
            if (fresh)
            {
                slot.Was = null;
                var proUGUI = slot.Of;
                Panel.Put(slot.Rect, b.X, b.Y, b.W, b.H);
                proUGUI.text = b.Text;
                proUGUI.fontSize = b.Size;
                proUGUI.color = Panel.Paint(b.Color, b.Alpha);
                proUGUI.fontStyle = b.Bold ? FontStyles.Bold : FontStyles.Normal;
                proUGUI.textWrappingMode = b.Wrap ? TextWrappingModes.Normal : TextWrappingModes.NoWrap;
                proUGUI.overflowMode = b.Edge ? TextOverflowModes.Truncate : TextOverflowModes.Ellipsis;
                var materialM = b.Edge ? Edge(proUGUI) : proUGUI.font.material;
                if (proUGUI.fontSharedMaterial != materialM)
                    proUGUI.fontSharedMaterial = materialM;
                proUGUI.alignment = b.Align == 0
                    ? TextAlignmentOptions.MidlineLeft
                    : b.Align == 1 ? TextAlignmentOptions.Midline : TextAlignmentOptions.MidlineRight;
            }

            surface.Bind(b, slot, fresh);
            slot.Was = b;
            slot.On(true);
            return;
        }

        if (b.Shape is Shape.Fill or Shape.Frame)
        {
            var slotS = Next(fills, ref f, () => Picture(layer[0]));
            if (!b.Same(slotS.Was))
            {
                slotS.Was = null;
                var image = slotS.Of;
                var frame = b.Shape == Shape.Frame;
                image.sprite = frame ? Pictures.Frame : null;
                image.type = frame ? Image.Type.Sliced : Image.Type.Simple;
                image.fillCenter = !frame;
                image.color = Panel.Paint(b.Color, b.Alpha);
                if (b.Id != null)
                    GameBar.Dress(image, b.Id);
                Panel.Put(slotS.Rect, b.X, b.Y, b.W, b.H);
                slotS.Was = b;
            }

            slotS.On(true);
            return;
        }

        var slotO = Next(icons, ref i, () => Picture(layer[1]));
        var face = b.Shape == Shape.Face ? Faces.Of(b.Id) : null;
        var art = face != null ? face : Pictures.Icon(b.Text);
        var bound = surface.Caption(b);
        // the game's own drawing or a trader's face may have come since
        var other = !b.Same(slotO.Was) || slotO.Art != art.Pointer || slotO.Bound != bound;
        if (other)
        {
            slotO.Was = null;
            slotO.Of.preserveAspect = true;
            slotO.Of.sprite = art;
            slotO.Of.color = face != null ? Color.white : Panel.Paint(b.Color, b.Alpha);
            if (face == null && b.Shape != Shape.Icon)
                Panel.Put(slotO.Rect, b.X + 8, b.Y + 3, b.W - 16, b.H - 16);
            else
                Panel.Put(slotO.Rect, b.X, b.Y, b.W, b.H);
        }

        surface.Bind(b, slotO, other);
        slotO.Was = b;
        slotO.Art = art.Pointer;
        slotO.Bound = bound;
        slotO.On(true);
    }
}

// every small drawing in the panel comes from here by its name, nowhere else
static class Pictures
{
    // another source for the drawings (the game's own ones). Null for a name: ours
    internal static Func<string, Sprite> Source = null;
    static readonly Dictionary<string, Sprite> made = new();
    static Sprite frame;
    internal static Sprite Icon(string name)
    {
        if (Source?.Invoke(name)is { } other && other != null)
            return other;
        if (made.TryGetValue(name, out var sprite) && sprite != null)
            return sprite;
        const int n = 64;
        return made[name] = Make(Icons.Paint(name, n), n, 0);
    }

    internal static Sprite Frame
    {
        get
        {
            if (frame != null)
                return frame;
            var a = new byte[64];
            for (var y = 0; y < 8; y++)
                for (var x = 0; x < 8; x++)
                    if (x is 0 or 7 || y is 0 or 7)
                        a[y * 8 + x] = 255;
            return frame = Make(a, 8, 1);
        }
    }

    static Sprite Make(byte[] alpha, int n, float border)
    {
        var texture2D = new Texture2D(n, n, TextureFormat.RGBA32, border == 0, false)
        {
            hideFlags = HideFlags.HideAndDontSave,
            wrapMode = TextureWrapMode.Clamp,
            filterMode = border == 0 ? FilterMode.Trilinear : FilterMode.Point
        };
        var c = new Color32[n * n];
        for (var y = 0; y < n; y++)
            for (var x = 0; x < n; x++)
                c[(n - 1 - y) * n + x] = new Color32(255, 255, 255, alpha[y * n + x]);
        texture2D.SetPixels32(c);
        texture2D.Apply(border == 0, true);
        var sprite = Sprite.Create(
            texture2D,
            new Rect(0, 0, n, n),
            new Vector2(.5f, .5f),
            100,
            0,
            SpriteMeshType.FullRect,
            new Vector4(border, border, border, border));
        sprite.hideFlags = HideFlags.HideAndDontSave;
        return sprite;
    }
}

// the traders' pictures, loaded by the game itself
static class Faces
{
    static readonly Dictionary<string, Image> asked = new();
    static Transform home;
    static int waiting;
    static float next;
    internal static Sprite Of(string trader)
    {
        if (asked.TryGetValue(trader, out var i))
            return i != null ? i.sprite : null;
        if (home == null)
        {
            var gameObjectG = new GameObject("JeiFace");
            gameObjectG.SetActive(false);
            UnityEngine.Object.DontDestroyOnLoad(gameObjectG);
            home = gameObjectG.transform;
        }

        i = Panel.Node(trader, home).gameObject.AddComponent<Image>();
        asked[trader] = i;
        try
        {
            if (Singleton<GlobalConfiguration>.Instance.TradersSettings.TryGetValue(new MongoID(trader), out var traderSettings)
                && traderSettings != null)
            {
                traderSettings.GetAndAssignAvatar(i, Il2CppSystem.Threading.CancellationToken.None);
                waiting = 40;
            }
        }
        catch (Exception error)
        {
            Runner.Trouble("face", error);
        }

        return i.sprite;
    }

    static int seen;
    // true: a picture has come since the last time
    internal static bool News()
    {
        if (waiting <= 0 || Time.realtimeSinceStartup < next)
            return false;
        next = Time.realtimeSinceStartup + .25f;
        waiting--;
        var n = asked.Values.Count(i => i != null && i.sprite != null);
        if (n == seen)
            return false;
        seen = n;
        return true;
    }
}

// the items of the page: pieces of the picture book, or the drawing of their kind until there is one. Nothing is loaded for it,
// so a page is there in the frame in which it is turned
sealed class Views
{
    // raw: a picture, dim: the drawing of the kind. What was painted last stands beside it
    sealed class Place
    {
        internal Slot<RawImage> Raw;
        internal Slot<Image> Dim;
        internal IntPtr Page;
        internal Rect Part, At;
        internal float Alpha = -1;
    }

    readonly RectTransform layer;
    readonly List<Box> boxes = new();
    readonly List<Place> made = new();
    public Views(Transform root) => layer = Panel.Node("items", root);
    public void Begin() => boxes.Clear();
    public void Want(Box b) => boxes.Add(b);
    // makes one place more if there are too few, unseen until Show. False: enough
    public bool Grow()
    {
        if (made.Count >= boxes.Count)
            return false;
        Add();
        Painter.Made += 2;
        return true;
    }

    void Add()
    {
        var rawImage = Panel.Node("i", layer).gameObject.AddComponent<RawImage>();
        rawImage.raycastTarget = false;
        var image = Panel.Node("d", layer).gameObject.AddComponent<Image>();
        image.raycastTarget = false;
        image.preserveAspect = true;
        var place = new Place
        {
            Raw = new(rawImage),
            Dim = new(image)
        };
        place.Raw.On(false);
        place.Dim.On(false);
        made.Add(place);
    }

    public void Rest()
    {
        foreach (var place in made)
        {
            place.Raw.On(false);
            place.Dim.On(false);
        }
    }

    // all of them again. What is right already is not touched
    public void Show()
    {
        for (var n = 0; Show(n); n++)
        {
        }
    }

    // one of them. False: there are no more
    public bool Show(int n)
    {
        if (n >= boxes.Count && n >= made.Count)
            return false;
        if (n == made.Count)
            Add();
        var place = made[n];
        if (n >= boxes.Count)
        {
            place.Raw.On(false);
            place.Dim.On(false);
            return true;
        }

        var box = boxes[n];
        // larger than a cell: the game's own large picture, when it has come
        Texture page = null;
        Rect part = default;
        float w = 1, h = 1;
        var has = !Data.Broken(box.Id)
            && (box.W > Look.Cell || box.H > Look.Cell || box.Text == "box" || Album.FailedIcon(box.Id))
            ? Sharp.Of(box.Id, out page, out part, out w, out h)
            : false;
        if (!has && Album.Of(box.Id, out var textureP, out part, out w, out h))
        {
            has = true;
            page = textureP;
        }

        var alpha = box.Alpha;
        if (!has && box.Top && box.Text == "round")
        {
            // A known round is represented exclusively by its own game picture.
            if (Data.Broken(box.Id) || !Sharp.Of(box.Id, out page, out part, out w, out h) || w <= 0 || h <= 0)
            {
                place.Raw.On(false);
                place.Dim.On(false);
                return true;
            }

            has = true;
            alpha = 1;
        }

        if (!has)
        {
            var art = Pictures.Icon(box.Text);
            var slot = place.Dim;
            if (!box.Same(slot.Was) || slot.Art != art.Pointer)
            {
                slot.Was = null;
                slot.Of.sprite = art;
                slot.Of.color = Panel.Paint(box.Color, box.Alpha);
                var size = Math.Min(26, Math.Min(box.W, box.H));
                Panel.Put(slot.Rect, box.X + (box.W - size) / 2, box.Y + (box.H - size) / 2, size, size);
                slot.Was = box;
                slot.Art = art.Pointer;
            }

            place.Raw.On(false);
            slot.On(true);
            return true;
        }

        var k = Math.Min(box.W / w, box.H / h);
        var at = new Rect(box.X + (box.W - w * k) / 2, box.Y + (box.H - h * k) / 2, w * k, h * k);
        if (place.Page != page.Pointer || place.Part != part || place.At != at || place.Alpha != alpha)
        {
            place.Alpha = -1;
            var raw = place.Raw.Of;
            raw.texture = page;
            raw.uvRect = part;
            raw.color = new Color(1, 1, 1, alpha);
            Panel.Put(place.Raw.Rect, at.x, at.y, at.width, at.height);
            (place.Page, place.Part, place.At, place.Alpha) = (page.Pointer, part, at, alpha);
        }

        place.Dim.On(false);
        place.Raw.On(true);
        return true;
    }

    public IReadOnlyList<Box> Boxes => boxes;
}

// the game's own large pictures, for the opened item and the real sizes. Asked for one a frame, only what is seen
static class Sharp
{
    static readonly Dictionary<string, ItemIcon> icons = new();
    static readonly Queue<string> open = new();
    static float next;
    static int seen;
    internal static bool Of(string id, out Texture page, out Rect part, out float w, out float h)
    {
        page = null;
        part = default;
        w = h = 1;
        if (!icons.TryGetValue(id, out var i))
        {
            icons[id] = null;
            open.Enqueue(id);
            return false;
        }

        var sprite = i?.Sprite;
        if (sprite == null)
            return false;
        var texture2D = sprite.texture;
        var r = sprite.textureRect;
        page = texture2D;
        w = r.width;
        h = r.height;
        part = new Rect(r.x / texture2D.width, r.y / texture2D.height, w / texture2D.width, h / texture2D.height);
        return true;
    }

    internal static void Tick()
    {
        if (open.Count == 0)
            return;
        var id = open.Dequeue();
        if (!icons.ContainsKey(id))
            return;
        try
        {
            icons[id] = ItemViewFactory.LoadItemIcon(Shown.Of(id));
        }
        catch (Exception error)
        {
            Runner.Trouble("large picture " + id, error);
        }
    }

    internal static bool News()
    {
        if (icons.Count == 0 || Time.realtimeSinceStartup < next)
            return false;
        next = Time.realtimeSinceStartup + .2f;
        var n = icons.Values.Count(i => i?.Sprite != null);
        if (n == seen)
            return false;
        seen = n;
        return true;
    }

    internal static void Clear()
    {
        icons.Clear();
        open.Clear();
        seen = 0;
    }
}

// the game's own window with the item in 3D. It opens from an item view, so one is made for just that, out of sight
static class Inspector
{
    static HideoutItemView view;
    internal static void Open(Entry e)
    {
        Clear();
        if (e.Broken || Data.Broken(e.Image))
        {
            Data.Browser.Say(false, "Lookup only");
            return;
        }

        var item = Shown.Of(e.Image);
        var itemUiContext = ItemUiContext.Instance;
        view = HideoutItemView.Create(
            item,
            new DefaultItemContext(item, EItemViewType.Hideout),
            ItemRotation.Horizontal,
            item.Parent.GetOwner().Cast<ItemController>(),
            itemUiContext,
            itemUiContext._insuranceCompany,
            itemUiContext.WishlistManager,
            true);
        view.transform.SetParent(Panel.Hidden, false);
        view.NewContextInteractions.ExecuteInteraction(EItemInfoButton.Inspect);
    }

    internal static void Clear()
    {
        var hideoutItemView = view;
        view = null;
        if (hideoutItemView != null)
            hideoutItemView.Kill();
    }

    internal static void Forget() => view = null;
}
