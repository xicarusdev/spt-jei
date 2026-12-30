using System;
using System.Collections.Generic;
using System.Linq;
using Comfort.Common;
using EFT.InputSystem;
using EFT.UI;
using EFT.UI.DragAndDrop;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace XicarusJei;

static class Panel
{
    static NativeStrip surface;
    static int sounded = -1;
    static Browser B => Data.Browser; static Canvas canvas = new(), spare = new();
    static RectTransform root, hidden; static Views views, menuViews; static Reel reel; static readonly BarHold pull = new(); static float seenAt; static Painter under, over, top; static Image hover, glow; static IntPtr raid; static TMP_InputField entry; static RectTransform fieldBox; static ItemsPanel game; static bool on;
    static string wrote; static double turned; static Zone at;
    static Il2CppSystem.Collections.Generic.List<RaycastResult> hits;
    static readonly Cover cover = new(); static Covered[] loot = Array.Empty<Covered>(); static readonly List<Image> tabs = new(); static Image sheet; static Held<Vector2> list; static Il2CppSystem.Threading.Tasks.Task showing; static float looked;
    internal static bool Showing => on;
    internal static bool Visible => Lives;
    internal static void ForgetGrip() { grip.Forget(); pull.End(); }
    internal static void Late() { if (on) SearchCaret.Late(Focused); }
    internal static bool Owns(Transform t) => root != null && t.IsChildOf(root);
    internal static ItemsPanel Host => StashLookup.Attached ? StashLookup.Host : last.panel;
    internal static Zone ZoneAt(Vector2 p)
    {
        if (!Lives) return null; var c = root.GetComponentInParent<UnityEngine.Canvas>(); var cam = c == null || c.renderMode == RenderMode.ScreenSpaceOverlay ? null : c.worldCamera;
        return RectTransformUtility.ScreenPointToLocalPointInRectangle(root, p, cam, out var inside) ? canvas.At(inside.x - root.rect.xMin, root.rect.yMax - inside.y) : null;
    }
    internal static Transform Hidden => hidden;
    internal static IReadOnlyList<string> Seen => !on || views == null ? Array.Empty<string>() : seen; static List<string> seen = new(); static readonly HashSet<string> shown = new();
    static readonly Grip grip = new();  static (ItemsPanel panel, bool looting, bool raid) last;
    static bool Lives => on && root != null && root.gameObject.activeInHierarchy;
    internal static bool Editing => Lives && (Focused || Controls.Fill?.Typing==true);
    static bool Focused => Lives && entry != null && entry.isActiveAndEnabled && entry.isFocused && EventSystem.current?.currentSelectedGameObject == entry.gameObject;
    static int typedAt = -9; internal static bool Typing => Lives && (Focused || Controls.Fill?.Typing == true || Time.frameCount - typedAt <= 2);
    sealed class Covered : ICovered
    {
        readonly GameObject what; CanvasGroup group; public Covered(GameObject what) { this.what = what; group = what.GetComponent<CanvasGroup>(); }
        public bool There => what != null; public bool Active => what != null && what.activeSelf;
        public Sight Now
        {
            get => group == null ? new Sight(1, true, true) : new Sight(group.alpha, group.blocksRaycasts, group.interactable);
            set { if (group == null) group = what.AddComponent<CanvasGroup>(); group.alpha = value.Alpha; group.blocksRaycasts = value.Rays; group.interactable = value.Acts; }
        }
    }

    internal static RectTransform Node(string name, Transform parent)
    {
        var g = new GameObject(name); g.layer = parent.gameObject.layer; var r = g.AddComponent<RectTransform>(); r.SetParent(parent, false);
        r.anchorMin = r.anchorMax = r.pivot = new Vector2(0, 1); r.anchoredPosition = Vector2.zero; r.sizeDelta = Vector2.zero; return r;
    }
    static void Fill(RectTransform r) { r.anchorMin = Vector2.zero; r.anchorMax = Vector2.one; r.offsetMin = r.offsetMax = Vector2.zero; }
    internal static void Put(RectTransform r, float x, float y, float w, float h) { r.anchoredPosition = new Vector2(x, -y); r.sizeDelta = new Vector2(w, h); }
    internal static Color Paint(uint c, float a) => new((c >> 16 & 255) / 255f, (c >> 8 & 255) / 255f, (c & 255) / 255f, a);

    internal static void Open(ItemsPanel panel, bool looting, bool inRaid, Il2CppSystem.Threading.Tasks.Task shows)
    {
        last = (panel, looting, inRaid); if (!Controls.Enabled) { Close(); return; }
        if (!inRaid || Singleton<EFT.GameWorld>.Instantiated && Singleton<EFT.GameWorld>.Instance?.TryCast<HideoutGameWorld>() != null)
        {
            Close();
            StashLookup.Watch(panel, shows);
            return;
        }
        if (StashLookup.Attached) Close();
        inRaid = inRaid && Singleton<EFT.GameWorld>.Instantiated && Singleton<EFT.GameWorld>.Instance.TryCast<HideoutGameWorld>() == null && panel.GetComponentInParent<InventoryScreen>(true) != null;
        if (!inRaid || panel._simpleStashPanel == null || Runner.Rests("panel")) { Close(); return; }
        if (!Ready(panel)) { Begin(panel); opening = (panel, looting, inRaid, shows); return; }
        var world = Singleton<EFT.GameWorld>.Instance.Pointer; if (world != raid) { raid = world; B.NewRaid(); Data.Ask(); } B.TrueSizes = Plugin.TrueSizes.Value; B.SetGiving(Plugin.ClickGives.Value); B.Loot(looting); InventorySymbols.Open(world); Data.Reopen(); ShortcutGuard.Start();
        on = true; showing = shows; looked = 0; Appear(); Behind();
        Plugin.L.LogInfo($"browser open, {(looting ? "beside the loot" : "alone")}, {B.Catalog.All.Count} entries, place {root.rect.width:0}x{root.rect.height:0}");
    }
    internal static void Switch() { if (!Plugin.On.Value) Close(); else if (!on && last.panel != null && last.panel.gameObject.activeInHierarchy) Open(last.panel, last.looting, last.raid, null); }
    internal static void OpenLookup(ItemsPanel panel)
    {
        if (!StashLookup.Showing || !Controls.Enabled || panel == null) throw new InvalidOperationException("Inventory closed");
        var clock = Plugin.Clock;
        if (!Ready(panel)) { Begin(panel); making.Step(() => true, int.MaxValue); }
        loot = new[] { panel._simpleStashPanel?.gameObject, panel._complexStashPanel?.gameObject }
            .Where(x => x != null).Select(x => new Covered(x)).ToArray();
        var scroll = panel._simpleStashPanel._stashScroll;
        if (scroll != null && scroll.content != null)
            list = new Held<Vector2>(() => scroll.content.anchoredPosition, pos => scroll.content.anchoredPosition = pos);
        if (raid != IntPtr.Zero) { raid = IntPtr.Zero; B.NewRaid(); }
        B.LookupStash = true;
        B.StashTools = true;
        B.Cheats = Controls.StashAllowed;
        if (B.Cheats) B.SetGiving(Plugin.ClickGives.Value);
        B.TrueSizes = Plugin.TrueSizes.Value;
        Data.Reopen(); ShortcutGuard.Start();
        showing = null; on = true; typedAt = -9; wrote = B.Typed;
        entry.SetTextWithoutNotify(wrote);
        Appear();
        Behind();
        list?.Keep();
        Plugin.Time("open", clock);
    }
    static void Appear()
    {
        paint.Drop(); draft.Drop(); drafted = true; Rest(); veil.alpha = 1; veil.blocksRaycasts = veil.interactable = true;
        root.gameObject.SetActive(true); root.SetAsLastSibling(); Repaint(); opened = Time.frameCount;
    }
    static void Rest() { under.Rest(); over.Rest(); top.Rest(); views.Rest(); menuViews.Rest(); surface.Rest(); reel.Rest(); }
    static int opened; static CanvasGroup veil;
    internal static bool Unprepared => unprepared;
    internal static bool Ready(ItemsPanel panel) => root != null && !making.Busy && game == panel && root.parent == panel._simpleStashPanel.transform.parent;
    static bool unprepared; static readonly Slices making = new(), draft = new(); static bool drafted;
    internal static bool Prepare(ItemsPanel panel, bool whole)
    {
        if (on || unprepared) return true; var clock = Plugin.Clock;
        try
        {
            if (!Ready(panel))
            {
                if (!making.Busy || game != panel) Begin(panel); making.Step(Runner.Share(4), int.MaxValue); return Ready(panel);
            }
            if (!whole || drafted || B.Catalog.All.Count == 0 && !draft.Busy) return true;
            if (!draft.Busy) draft.Begin(Draft()); if (draft.Step(Runner.Share(3), 40)) drafted = true; return true;
        }
        catch (Exception e) { unprepared = true; Drop(); Runner.Trouble("prepare", e); return true; }
        finally { Plugin.Time("stash/prepare", clock); }
    }
    static IEnumerator<int> Draft()
    {
        veil.alpha = 0; veil.blocksRaycasts = veil.interactable = false; root.gameObject.SetActive(true); yield return 0;
        var page = new Canvas(); B.Draft(page, root.rect.height); yield return 0;
        Start(page); var steps = Paint(page); while (steps.MoveNext()) yield return steps.Current;
        Rest(); root.gameObject.SetActive(false); yield return 0;
        var code = Ahead.Steps(typeof(Panel), typeof(SearchCaret), typeof(Sharp), typeof(Notes)); while (code.MoveNext()) yield return 0;
    }
    internal static void Close()
    {
        try { CloseView(); }
        finally { StashLookup.End(); }
    }
    internal static void Peek(bool reveal)
    {
        if (reveal)
        {
            ForgetGrip(); at=null; Tip(null);
            if (entry!=null && entry.isFocused) entry.DeactivateInputField();
            on=false;
            root.gameObject.SetActive(false);
            cover.Free(Runner.Trouble);
            list?.Stop();
        }
        else
        {
            on=true;
            Behind(); list?.Keep();
            Appear();
        }
    }

    internal static void CloseView()
    {
        StashLookup.ForgetPeek(); opening = default; draft.Drop(); if (making.Busy) Drop();
        on = false; showing = null; typedAt = -9; at = null; paint.Drop(); B.Typing = false;
        Tidy.All(Runner.Trouble, ("cancel", Controls.Interrupt), ("caret", () => SearchCaret.Late(false)),
            ("lookup", () => { if (B.LookupStash) B.LookupStash = false; }));
        Tidy.All(Runner.Trouble,
            ("keys", () => { if (entry == null) return; if (entry.isFocused) entry.DeactivateInputField(); var es = EventSystem.current; if (es != null && es.currentSelectedGameObject == entry.gameObject) es.SetSelectedGameObject(null); }),
            ("pointer", () => { if (root != null) root.gameObject.SetActive(false); }),
            ("loot", () => { cover.Free(Runner.Trouble); list?.Stop(); }),
            ("tip", Notes.Drop), ("large pictures", Sharp.Clear), ("inspector", Inspector.Clear),
            ("lights", () => { if (hover != null) hover.gameObject.SetActive(false); if (glow != null) glow.gameObject.SetActive(false); }));
    }
    internal static void Discard()
    {
        Close(); Drop();
    }
    static void Drop()
    {
        SearchCaret.Forget(); paint.Drop(); making.Drop(); draft.Drop(); drafted = false; veil = null; surface=null; menuViews=null; reel=null; pull.End(); var old = root; root = null; game = null; entry = null; fieldBox = null; hover = glow = sheet = null; tabs.Clear(); loot = Array.Empty<Covered>(); list = null;
        Tidy.All(Runner.Trouble, ("views", () => { views = null; hidden = null; Inspector.Forget(); }), ("panel", () => { if (old != null) UnityEngine.Object.Destroy(old.gameObject); }));
    }
    static void Behind() { if (StashLookup.Showing || B.Shown && B.Looting) cover.Hide(loot); else { cover.Free(Runner.Trouble); list?.Stop(); } }

    static void Look4Loot()
    {
        if (showing != null) { if (!showing.IsCompleted) return; showing = null; root.SetAsLastSibling(); }
        var there = loot.Any(l => l.Active); if (there != B.Looting) { B.Loot(there); Behind(); }
        if (Time.realtimeSinceStartup < looked) return; looked = Time.realtimeSinceStartup + .5f; var taken = new List<(float, float)>();
        if (there) foreach (var c in new Component[] { game._simpleStashPanel._searchTab, game._simpleStashPanel._sortingTableTab, game._simpleStashPanel._gridSortPanel, game._simpleStashPanel._priorityButton, game._simpleStashPanel._pinModeButton, game._simpleStashPanel._lockModeButton, game._simpleStashPanel._externalObtainButton, game._simpleStashPanel._linesCountButton })
        {
            if (c == null || !c.gameObject.activeInHierarchy) continue; var r = c.transform.TryCast<RectTransform>(); if (r == null) continue; corners ??= new(4); r.GetWorldCorners(corners); Vector2 a = root.InverseTransformPoint(corners[0]), b = root.InverseTransformPoint(corners[2]);
            float x = a.x - root.rect.xMin, top = root.rect.yMax - b.y, bottom = root.rect.yMax - a.y; if (b.x - a.x > 1 && top < Look.Up + Look.Tab && bottom > Look.Up) taken.Add((Mathf.Round(x), Mathf.Round(b.x - a.x)));
        }
        B.SetTaken(taken);
    }
    static Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector3> corners;

    static (ItemsPanel panel, bool looting, bool raid, Il2CppSystem.Threading.Tasks.Task shows) opening;
    static void Begin(ItemsPanel panel) { CloseView(); Drop(); making.Begin(Make(panel)); game = panel; }
    static IEnumerator<int> Make(ItemsPanel panel)
    {
        var made = Node("Jei", panel._simpleStashPanel.transform.parent); root = made; veil = made.gameObject.AddComponent<CanvasGroup>(); veil.alpha = 0; veil.blocksRaycasts = veil.interactable = false; root.SetAsLastSibling(); Fill(root);
        loot = new[] { panel._simpleStashPanel?.gameObject, panel._complexStashPanel?.gameObject }.Where(g => g != null).Select(g => new Covered(g)).ToArray();
        var scroll = panel._simpleStashPanel._stashScroll; if (scroll != null && scroll.content != null) list = new Held<Vector2>(() => scroll.content.anchoredPosition, v => scroll.content.anchoredPosition = v);
        under = new Painter(root, "under"); views = new Views(root); hidden = Node("hidden", root); var unseen = hidden.gameObject.AddComponent<CanvasGroup>(); unseen.alpha = 0; unseen.blocksRaycasts = unseen.interactable = false; yield return 0; over = new Painter(root, "over"); reel = new Reel(root); GameBar.Read(scroll); glow = Light("glow", null); hover = Light("hover", Pictures.Frame); yield return 0; top = new Painter(root, "top"); menuViews = new Views(root); yield return 0;
        surface = new NativeStrip(under.Skins,top.Skins); surface.Ready(panel._simpleStashPanel._sortingTableTab); yield return 0;
        sheet = Sheet("sheet"); Fill(sheet.rectTransform); sheet.rectTransform.offsetMax = new Vector2(0, 24); for (var i = 0; i < 2; i++) tabs.Add(Sheet("tab" + i)); yield return 0;
        var field = Field(); while (field.MoveNext()) yield return 0;
        B.Scrolled -= Moved; B.Scrolled += Moved; root.gameObject.SetActive(false); B.Touch();
    }
    static Image Sheet(string name) { var s = Node(name, root).gameObject.AddComponent<Image>(); s.color = new Color(0, 0, 0, 0); s.raycastTarget = true; return s; }
    static Image Light(string name, Sprite s) { var i = Node(name, root).gameObject.AddComponent<Image>(); i.sprite = s; i.type = s != null ? Image.Type.Sliced : Image.Type.Simple; i.fillCenter = s == null; i.raycastTarget = false; i.gameObject.SetActive(false); return i; }
    static IEnumerator<int> Field()
    {
        fieldBox = Node("search", root); fieldBox.gameObject.SetActive(false);
        var back = fieldBox.gameObject.AddComponent<Image>(); back.color = new Color(0, 0, 0, 0);
        var view = Node("view", fieldBox); Fill(view); view.gameObject.AddComponent<RectMask2D>(); var line = Node("text", view); Fill(line); var t = Painter.Words(line, 16); t.color = Paint(Look.Bright, 1); t.overflowMode = TextOverflowModes.Overflow; yield return 0;
        entry = fieldBox.gameObject.AddComponent<TMP_InputField>(); entry.textViewport = view; entry.textComponent = t; entry.fontAsset = t.font; entry.pointSize = 16; entry.lineType = TMP_InputField.LineType.SingleLine; entry.richText = false; entry.restoreOriginalTextOnEscape = false;
        entry.customCaretColor = true; entry.caretColor = Paint(Look.Bright, 1); entry.selectionColor = Paint(Look.On, .35f); entry.characterLimit = 100; SearchCaret.Attach(entry,t,view); wrote = ""; yield return 0;
        fieldBox.gameObject.SetActive(true); yield return 0; fieldBox.gameObject.SetActive(false);
    }

    internal static void Tick()
    {
        if (opening.panel is { } wants)
        {
            var next = opening; if (!making.Busy || wants == null || !wants.gameObject.activeInHierarchy) { Close(); return; }
            if (making.Step(Runner.Share(Runner.Most), int.MaxValue)) { opening = default; Open(next.panel, next.looting, next.raid, next.shows); } return;
        }
        if (!on) return; if (!Lives || game == null) { Close(); return; }
        cover.Hold(); if (cover.On) list?.Keep();
        if (!StashLookup.Showing) { Look4Loot(); InventorySymbols.Tick(); }
        else B.TrueSizes = Plugin.TrueSizes.Value;
        if (Controls.Fill?.Typing == true) { typedAt=Time.frameCount; Controls.NumberKeys(); }
        if (Focused) { typedAt = Time.frameCount; if (Input.GetKeyDown(KeyCode.Escape)) entry.DeactivateInputField(); }
        if (entry.text != wrote) { wrote = entry.text; B.Typed = wrote; }
        Pick();
        if (B.Turns && Time.realtimeSinceStartupAsDouble - turned > 1) { turned = Time.realtimeSinceStartupAsDouble; B.Touch(); }
        if (Faces.News()) Repaint(); B.Settle(Time.realtimeSinceStartupAsDouble);
        if (opened == Time.frameCount) return;
        var clock = Plugin.Clock; if (B.Dirty) { Redraw(); Plugin.Time("panel/draw", clock); clock = Plugin.Clock; } if (paint.Busy) { Go(); Plugin.Time("panel/paint", clock); }
        clock = Plugin.Clock; if (!paint.Busy) { Sharp.Tick(); if (Album.News(shown) | Sharp.News()) { views.Show(); menuViews.Show(); reel.Show(); } } Plugin.Time("panel/pictures", clock); clock = Plugin.Clock; Mouse(); Plugin.Time("panel/mouse", clock);
        if (Lives && !paint.Busy && !B.Dirty) { clock = Plugin.Clock; Roll(); Plugin.Time("panel/scroll", clock); }
        if (Lives && !paint.Busy) surface?.Point(at,sounded);
    }
    static void Roll()
    {
        if (canvas.List == null) return; reel.Move(); var time = Runner.Share(Runner.Most); var idle = seenAt == 0; while (reel.Next(surface, idle)) if (idle || !time()) break;
        if (!idle && Time.realtimeSinceStartup - seenAt > .15f) Seeing();
    }
    static void Moved()
    {
        if (!on || canvas.List == null) return; seenAt = Time.realtimeSinceStartup; fresh = true; if (paint.Busy || B.Dirty) { B.Touch(); return; } reel.Move();
        for (var i = canvas.Zones.Count - 1; i >= 0; i--) if (canvas.Zones[i] is { Id: "scroll", Bar: { } bar }) { bar.At = canvas.List.At; foreach (var b in canvas.Boxes) if (b.Id == "handle" && !b.Top) { b.Y = bar.Top; under.Move(b); break; } break; }
    }
    static int endUntil = -9;
    static void Pick()
    {
        B.Typing = Typing;
        if (Focused && !Controls.ConsoleOpen && !Controls.SettingsOpen && B.Picks.Count > 0)
        {
            var up = Input.GetKeyDown(KeyCode.UpArrow); if (up || Input.GetKeyDown(KeyCode.DownArrow)) B.Move(up ? 1 : -1);
            if (Input.GetKey(KeyCode.UpArrow) || Input.GetKey(KeyCode.DownArrow)) endUntil = Time.frameCount + 2;
        }
        if (B.Picks.Count > 0 && Typing && (Input.GetKeyDown(KeyCode.Tab) && B.Take(true) || (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)) && B.Take(false))) Resume();
        if (Time.frameCount <= endUntil && entry.isFocused) entry.MoveTextEnd(false);
    }
    static void Resume() { wrote = B.Typed; entry.SetTextWithoutNotify(wrote); if (!entry.isFocused) entry.ActivateInputField(); typedAt = Time.frameCount; endUntil = Time.frameCount + 3; }
    static readonly Slices paint = new();
    internal static bool Busy => on && paint.Busy || opening.panel is not null;
    static void Go() { if (paint.Step(Runner.Share(Runner.Most), 120) && Plugin.Meter.On) Plugin.L.LogInfo($"page of {canvas.Boxes.Count} parts painted in {paint.Frames} frames"); }
    internal static void Repaint() { force = true; B.Touch(); }
    static bool force = true; static (int, Entry, Entry, Links, BuildIndex, bool, bool, bool) known;
    static void Redraw()
    {
        B.Draw(spare, root.rect.height); Behind();
        if (B.Typed != wrote) { wrote = B.Typed; entry.SetTextWithoutNotify(wrote); }
        var f = B.Field; fieldBox.gameObject.SetActive(f.w > 0); if (f.w > 0) Put(fieldBox, f.x, f.y, f.w, f.h);
        var knows = B.Knows; if (!force && B.Menu.entry == null && knows.Equals(known) && spare.Same(canvas)) { canvas.Places(spare); reel.Take(canvas.List); fresh = true; return; }
        (canvas, spare) = (spare, canvas); known = knows; force = false; fresh = true;
        sheet.gameObject.SetActive(B.Shown); var strip = B.Shown ? new List<Zone>() : canvas.Zones.Where(z => z.Id.StartsWith("tab ", StringComparison.Ordinal)).ToList();
        for (var i = 0; i < tabs.Count; i++) { tabs[i].gameObject.SetActive(i < strip.Count); if (i < strip.Count) Put(tabs[i].rectTransform, strip[i].X, strip[i].Y, strip[i].W, strip[i].H); }
        Start(canvas); paint.Begin(Paint(canvas));
    }
    static void Start(Canvas page) { surface.Begin(game._simpleStashPanel?._sortingTableTab,page); under.Begin(); over.Begin(); top.Begin(); views.Begin(); menuViews.Begin(); }
    static IEnumerator<int> Paint(Canvas canvas)
    {
        var made = Painter.Made; int New() { var n = Painter.Made - made; made = Painter.Made; return n; }
        while (surface.More()) yield return New();
        for (var i = 0; i < canvas.Boxes.Count; i++) { Place(canvas.Boxes[i]); yield return New(); }
        under.End(); over.End(); top.End(); yield return 0; while (views.Grow() || menuViews.Grow()) yield return New();
        for (var i = 0; views.Show(i); i++) yield return 0; for (var i = 0; menuViews.Show(i); i++) yield return 0;
        reel.Take(canvas.List); while (reel.Next(surface, false)) yield return New(); Seeing(); at = null;
    }
    static void Seeing()
    {
        seenAt = 0; seen = menuViews.Boxes.Concat(views.Boxes).OrderBy(b => b.Y).ThenBy(b => b.X).Concat(reel.Boxes).Select(b => b.Id).Distinct().ToList(); shown.Clear(); shown.UnionWith(seen);
    }
    static void Place(Box b)
    {
        try { if (b.Shape == Shape.Item) (b.Top ? menuViews : views).Want(b); else (b.Top ? top : b.Over ? over : under).Draw(b,surface); } catch (Exception e) { Runner.Trouble("box " + b.Shape + " " + b.Id + b.Text, e); }
    }

    static bool fresh = true, pointMine; static Vector2 pointAt, pointIn; static Zone pointZone; static float pointNext; static PointerEventData pointer; static IntPtr pointerOf;
    static void Mouse()
    {
        if (Controls.ConsoleOpen || Controls.SettingsOpen || !Application.isFocused || Hand.Pending || Hand.UsedButton || StashGrant.Carrying || StashGrant.UsedButton) { grip.Forget(); if (at != null) { at = null; Hover(); } return; }
        var es = EventSystem.current; if (es == null) return; Vector2 p = Input.mousePosition;
        var time = Time.realtimeSinceStartup; var used = Input.GetMouseButton(0) || Input.GetMouseButton(1) || Input.GetMouseButton(2) || Input.GetMouseButtonUp(0) || Input.GetMouseButtonUp(1) || Input.GetMouseButtonUp(2) || Mathf.Abs(Input.mouseScrollDelta.y) > .01f;
        if (fresh || used || p != pointAt || time >= pointNext)
        {
            fresh = false; pointAt = p; pointNext = time + .1f; hits ??= new(); hits.Clear(); if (pointer == null || pointerOf != es.Pointer) { pointer = new PointerEventData(es); pointerOf = es.Pointer; } pointer.position = p; es.RaycastAll(pointer, hits);
            pointMine = hits.Count > 0 && hits[0].gameObject != null && hits[0].gameObject.transform.IsChildOf(root); pointZone = null; pointIn = default;
            var c = root.GetComponentInParent<UnityEngine.Canvas>(); var cam = c == null || c.renderMode == RenderMode.ScreenSpaceOverlay ? null : c.worldCamera;
            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(root, p, cam, out var inside)) { pointIn = new Vector2(inside.x - root.rect.xMin, root.rect.yMax - inside.y); if (pointMine) pointZone = canvas.At(pointIn.x, pointIn.y); }
        }
        var (z, l, mine) = (pointZone, pointIn, pointMine);
        if (pull.On) { if (Input.GetMouseButton(0)) { pull.Move(canvas, l.y, Time.realtimeSinceStartupAsDouble); if (at != null) { at = null; Hover(); } return; } pull.End(); }
        if (z?.Id != at?.Id || z?.Entry != at?.Entry || z != null && (z.Y != at.Y || z.H != at.H)) { at = z; Hover(); }
        var shift=Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
        var ctrl=Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
        var alt=Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
        var held = shift || ctrl || alt;
        if (grip.Down) { var pulled = mine ? grip.Move(l.x, l.y) : grip.Move(-9999, -9999); if (pulled != null) { B.Lift(pulled.Entry); return; } if (!Input.GetMouseButton(0)) { var z0 = grip.Release(); if (z0 != null) Do(z0); } }
        void Do(Zone z) { if (z.Click != null) z.Click(); else if (z.Entry != null) B.Click(z.Entry, false); }
        var pressed = Input.GetMouseButtonDown(0) || Input.GetMouseButtonDown(1) || Input.GetMouseButtonDown(2);
        if (pressed && Controls.Fill?.Typing == true && z?.Id!="menu quantity") Controls.Fill.Finish();
        if (pressed && B.Menu.entry!=null && z?.Id.StartsWith("menu",StringComparison.Ordinal)!=true)
        {
            B.CloseMenu(); grip.Forget();
            if (z?.Id.StartsWith("control ",StringComparison.Ordinal)!=true) return;
        }
        if (Input.GetMouseButtonDown(0) && !shift && ctrl!=alt && z?.Entry != null && B.CanLift(z.Entry))
        {
            grip.Forget();
            if(entry.isFocused)entry.DeactivateInputField();
            B.Fast(z.Entry,alt);
            return;
        }
        else if (pressed && (held || z?.Id.StartsWith("menu", StringComparison.Ordinal) != true && B.CloseMenu())) { }
        else if (Input.GetMouseButtonDown(0))
        {
            if (z?.Id.StartsWith("pick", StringComparison.Ordinal) == true) { Do(z); Resume(); return; }
            if (z == null || !z.Field) { if (entry.isFocused) entry.DeactivateInputField(); }
            if (z?.Bar != null) pull.Press(z, l.y, Time.realtimeSinceStartupAsDouble); else if (z != null) { if (z.Field) entry.ActivateInputField(); else if (z.Entry != null && B.CanLift(z.Entry)) { grip.Press(z, l.x, l.y); } else Do(z); }
        }
        else if (Input.GetMouseButtonDown(1) && z != null)
        {
            if (z.Id == "search") entry.text = ""; else if (z.Entry != null) { if (entry.isFocused) entry.DeactivateInputField(); B.ShowMenu(z.Entry, l.x, l.y); }
        }
        else if (Input.GetMouseButtonDown(2) && z?.Entry != null)
        {
            if (entry.isFocused) entry.DeactivateInputField();
            B.Pressed(z.Entry);
        }
        var wheel = Input.mouseScrollDelta.y;
        if (B.Menu.entry!=null)
        {
            if (Input.GetKeyDown(KeyCode.Escape) && !Typing) B.CloseMenu();
            if (mine && z?.Id.StartsWith("menu builds",StringComparison.Ordinal)==true && Mathf.Abs(wheel)>.01f)
                Controls.Fill?.RollBuilds(wheel>0?-1:1);
            else if (mine && Controls.Fill?.Open==true && Mathf.Abs(wheel)>.01f)
            {
                if (z?.Id=="menu quantity") Controls.Fill.Change((wheel>0 ? 1 : -1)*(held?5:1));
                else Controls.Fill.Roll(wheel>0?-1:1);
            }
            return;
        }
        if (mine && B.Shown && Mathf.Abs(wheel) > .01f) { if (z?.Id.StartsWith("favorite", StringComparison.Ordinal) == true) B.TurnFavorites(wheel > 0 ? -1 : 1); else if (canvas.List != null) B.Scroll(-wheel * GameBar.Step); else B.Turn(wheel > 0 ? -1 : 1); }
        if (!B.Shown || Controls.ConsoleOpen || Controls.SettingsOpen) return;
        var selected=es.currentSelectedGameObject;
        if (selected!=null && !Owns(selected.transform) &&
            (selected.GetComponentInParent<TMP_InputField>()!=null || selected.GetComponentInParent<InputField>()!=null)) return;
        if (!Typing && Input.GetKeyDown(KeyCode.F) && !WalkMode.Took(KeyCode.F) && (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl))) { entry.ActivateInputField(); return; }
        var typing = Typing; void Key(KeyCode k, Press p) { if (Input.GetKeyDown(k) && !WalkMode.Took(k)) B.Key(p, z?.Entry, typing); }
        Key(KeyCode.PageUp, Press.PageUp); Key(KeyCode.PageDown, Press.PageDown); Key(KeyCode.Backspace, Press.Back); Key(Plugin.KeyGet.Value, Press.Get); Key(Plugin.KeyUse.Value, Press.Use); Key(Plugin.KeyStar.Value, Press.Star); Key(Plugin.KeyLinked.Value, Press.Linked); Key(Plugin.KeyNeeded.Value, Press.Needed);
    }
    internal static ItemView Below()
    {
        var es = EventSystem.current; if (es == null) return null; hits ??= new(); hits.Clear(); es.RaycastAll(new PointerEventData(es) { position = (Vector2)Input.mousePosition }, hits); if (hits.Count == 0 || hits[0].gameObject == null) return null;
        var t = hits[0].gameObject.transform; return Owns(t) ? null : t.GetComponentInParent<ItemView>();
    }
    static void Hover()
    {
        var can = at != null && !surface.Owns(at) && (at.Entry != null || at.Click != null); hover.gameObject.SetActive(can); glow.gameObject.SetActive(can && at.Entry != null); if (can && at.Entry != null) { Put(glow.rectTransform, at.X + 1, at.Y + 1, at.W - 1, at.H - 1); glow.color = new Color(1, 1, 1, .3f); } if (can) { Put(hover.rectTransform, at.X, at.Y, at.W + (at.Entry != null ? 1 : 0), at.H + (at.Entry != null ? 1 : 0)); if (at.Entry == null) hover.color = Paint(0xDFE7EA, .5f); else hover.color = Paint(B.Gives ? Look.Gold : 0xDFE7EA, 1); }
        Tip(at?.Entry is { } e ? B.Tip(e) : at?.Tip);
    }
    static readonly object mark = new();
    static void Tip(string text) => Notes.Set(mark, text);

    internal static void Swap() { if (!Lives) return; ForgetGrip(); if (entry.isFocused) entry.DeactivateInputField(); Controls.Fill?.CancelEdit(); B.CloseMenu(); Tip(null); at = null; B.SetShown(!B.Shown); }
    internal static bool Buried()
    {
        var es = EventSystem.current; var screen = (StashLookup.Attached ? StashLookup.Host : game)?.GetComponentInParent<InventoryScreen>(); if (es == null || screen == null) return false;
        hits ??= new(); float w = Screen.width, h = Screen.height;
        foreach (var (x, y) in new[] { (.5f, .5f), (.12f, .3f), (.12f, .8f), (.88f, .3f), (.88f, .8f), (.5f, .12f), (.5f, .9f) })
        {
            hits.Clear(); es.RaycastAll(new PointerEventData(es) { position = new Vector2(x * w, y * h) }, hits);
            if (hits.Count == 0 || hits[0].gameObject == null || hits[0].gameObject.transform.IsChildOf(screen.transform)) return false;
        }
        return true;
    }

    internal static bool Takes(ECommand c) => c == ECommand.Escape && (StashGrant.Escape() || Hand.Cancel() || Lives && B.Shown && (Controls.Fill?.CancelEdit()==true || B.CloseMenu() || B.Back() || StashLookup.Back()));
    internal static void Sound(string what)
    {
        sounded = Time.frameCount;
        if (Singleton<GUISounds>.Instantiated) Singleton<GUISounds>.Instance.PlayUISound(what switch { "back" => EUISoundType.MenuInspectorWindowClose, "page" => EUISoundType.ButtonOver, "menu" => EUISoundType.MenuContextMenu, _ => EUISoundType.ButtonClick });
    }
}
