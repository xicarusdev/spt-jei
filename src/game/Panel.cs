// The browser on the screen. Paints the core's boxes with the game's own font and item views and brings mouse and keys back to
// it.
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
    static Browser B => Data.Browser;

    static Canvas canvas = new(), spare = new();
    static RectTransform root, hidden;
    static Views views, menuViews;
    static Reel reel;
    static readonly BarHold pull = new();
    static float seenAt;
    static Painter under, over, top;
    static Image hover, glow;
    static IntPtr raid;
    static TMP_InputField entry;
    static RectTransform fieldBox;
    static ItemsPanel game;
    static bool on;
    static string wrote;
    static double turned;
    static Zone at;
    static Il2CppSystem.Collections.Generic.List<RaycastResult> hits;
    static readonly Cover cover = new();
    static Covered[] loot = Array.Empty<Covered>();
    static readonly List<Image> tabs = new();
    static Image sheet;
    static Held<Vector2> list;
    static Il2CppSystem.Threading.Tasks.Task showing;
    static float looked;
    internal static bool Showing => on;
    internal static bool Visible => Lives;

    internal static void ForgetGrip()
    {
        grip.Forget();
        pull.End();
    }

    internal static void Late()
    {
        if (on)
            SearchCaret.Late(Focused);
    }

    internal static bool Owns(Transform t) => root != null && t.IsChildOf(root);
    internal static ItemsPanel Host => StashLookup.Attached ? StashLookup.Host : last.panel;

    // what the page has under a point of the screen, whatever lies between
    internal static Zone ZoneAt(Vector2 p)
    {
        if (!Lives)
            return null;
        var canvasC = root.GetComponentInParent<UnityEngine.Canvas>();
        var cam = canvasC == null || canvasC.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvasC.worldCamera;
        return RectTransformUtility.ScreenPointToLocalPointInRectangle(root, p, cam, out var inside)
            ? canvas.At(inside.x - root.rect.xMin, root.rect.yMax - inside.y)
            : null;
    }

    // a place nobody sees
    internal static Transform Hidden => hidden;
    // the items that are on the page now, from the top
    internal static IReadOnlyList<string> Seen => !on || views == null ? Array.Empty<string>() : seen;

    static List<string> seen = new();
    static readonly HashSet<string> shown = new();
    static readonly Grip grip = new();
    static (ItemsPanel panel, bool looting, bool raid) last;
    static bool Lives => on && root != null && root.gameObject.activeInHierarchy;
    // the search field really has the keys: the panel is there, the field is the one the game's UI has chosen
    internal static bool Editing => Lives && (Focused || Controls.Fill?.Typing == true);
    static bool Focused
        => Lives
            && entry != null
            && entry.isActiveAndEnabled
            && entry.isFocused
            && EventSystem.current?.currentSelectedGameObject == entry.gameObject;

    // two frames longer than that: Escape and Enter take the focus away in the same frame in which the game would act on them
    static int typedAt = -9;
    internal static bool Typing => Lives && (Focused || Controls.Fill?.Typing == true || Time.frameCount - typedAt <= 2);

    // one of the game's two loot panels. Without a group of its own it is as good as one that shows and takes everything, so the
    // added one stays with exactly that
    sealed class Covered : ICovered
    {
        readonly GameObject what;
        CanvasGroup group;
        public Covered(GameObject what)
        {
            this.what = what;
            group = what.GetComponent<CanvasGroup>();
        }

        public bool There => what != null;
        public bool Active => what != null && what.activeSelf;

        public Sight Now
        {
            get => group == null ? new Sight(1, true, true) : new Sight(group.alpha, group.blocksRaycasts, group.interactable);
            set
            {
                if (group == null)
                    group = what.AddComponent<CanvasGroup>();
                group.alpha = value.Alpha;
                group.blocksRaycasts = value.Rays;
                group.interactable = value.Acts;
            }
        }
    }

    internal static RectTransform Node(string name, Transform parent)
    {
        var gameObjectG = new GameObject(name);
        gameObjectG.layer = parent.gameObject.layer;
        var rectTransform = gameObjectG.AddComponent<RectTransform>();
        rectTransform.SetParent(parent, false);
        rectTransform.anchorMin = rectTransform.anchorMax = rectTransform.pivot = new Vector2(0, 1);
        rectTransform.anchoredPosition = Vector2.zero;
        rectTransform.sizeDelta = Vector2.zero;
        return rectTransform;
    }

    static void Fill(RectTransform r)
    {
        r.anchorMin = Vector2.zero;
        r.anchorMax = Vector2.one;
        r.offsetMin = r.offsetMax = Vector2.zero;
    }

    internal static void Put(RectTransform r, float x, float y, float w, float h)
    {
        r.anchoredPosition = new Vector2(x, -y);
        r.sizeDelta = new Vector2(w, h);
    }

    internal static Color Paint(uint c, float a) => new((c >> 16 & 255) / 255f, (c >> 8 & 255) / 255f, (c & 255) / 255f, a);

    // ---- opening and closing ----
    internal static void Open(ItemsPanel panel, bool looting, bool inRaid, Il2CppSystem.Threading.Tasks.Task shows)
    {
        last = (panel, looting, inRaid);
        if (!Controls.Enabled)
        {
            Close();
            return;
        }

        if (!inRaid
            || Singleton<EFT.GameWorld>.Instantiated && Singleton<EFT.GameWorld>.Instance?.TryCast<HideoutGameWorld>() != null)
        {
            Close();
            StashLookup.Watch(panel, shows);
            return;
        }

        if (StashLookup.Attached)
            Close();
        // the screen after a raid as a Scav calls itself a raid too, but there is no world and it is another screen
        inRaid = inRaid
            && Singleton<EFT.GameWorld>.Instantiated
            && Singleton<EFT.GameWorld>.Instance.TryCast<HideoutGameWorld>() == null
            && panel.GetComponentInParent<InventoryScreen>(true) != null;
        if (!inRaid || panel._simpleStashPanel == null || Runner.Rests("panel"))
        {
            Close();
            return;
        } // rests: it has failed too often just now, the loot alone is better than a dead browser

        if (!Ready(panel))
        {
            Begin(panel);
            opening = (panel, looting, inRaid, shows);
            return;
        } // some frames later, see Tick

        var world = Singleton<EFT.GameWorld>.Instance.Pointer;
        if (world != raid)
        {
            raid = world;
            B.NewRaid();
            Data.Ask();
        }

        B.TrueSizes = Plugin.TrueSizes.Value;
        B.SetGiving(Plugin.ClickGives.Value);
        B.Loot(looting);
        InventorySymbols.Open(world);
        Data.Reopen();
        ShortcutGuard.Start();
        on = true;
        showing = shows;
        looked = 0;
        Appear();
        Behind();
        Plugin.L.LogInfo($"browser open, {(looting ? "beside the loot" : "alone")}, {B.Catalog.All.Count} entries, place {root.rect.width:0}x{root.rect.height:0}");
    }

    // the whole browser on or off, at once, also while the inventory is open. Off: the game has its place back as if this mod
    // were not there
    internal static void Switch()
    {
        if (!Plugin.On.Value)
            Close();
        else if (!on && last.panel != null && last.panel.gameObject.activeInHierarchy)
            Open(last.panel, last.looting, last.raid, null);
    }

    // the one way out, for closing, faults, another panel and the end of the mod. Can run any number of times. Keys and pointer
    // first, then the loot
    internal static void OpenLookup(ItemsPanel panel)
    {
        if (!StashLookup.Showing || !Controls.Enabled || panel == null)
            throw new InvalidOperationException("Inventory closed");
        var clock = Plugin.Clock;
        if (!Ready(panel))
        {
            Begin(panel);
            making.Step(() => true, int.MaxValue);
        }

        loot = new[]
        {
            panel._simpleStashPanel?.gameObject,
            panel._complexStashPanel?.gameObject
        }.Where(x => x != null).Select(x => new Covered(x)).ToArray();
        var scroll = panel._simpleStashPanel._stashScroll;
        if (scroll != null && scroll.content != null)
            list = new Held<Vector2>(() => scroll.content.anchoredPosition, pos => scroll.content.anchoredPosition = pos);
        if (raid != IntPtr.Zero)
        {
            raid = IntPtr.Zero;
            B.NewRaid();
        } // the first time after a raid it begins as new, from then on the way to the stash and back changes nothing

        B.LookupStash = true;
        B.StashTools = true;
        B.Cheats = Controls.StashAllowed;
        if (B.Cheats)
            B.SetGiving(Plugin.ClickGives.Value);
        B.TrueSizes = Plugin.TrueSizes.Value;
        Data.Reopen();
        ShortcutGuard.Start();
        showing = null;
        on = true;
        typedAt = -9;
        wrote = B.Typed;
        entry.SetTextWithoutNotify(wrote);
        Appear();
        Behind();
        list?.Keep();
        Plugin.Time("open", clock);
    }

    // all parts are off before it is there and come on in slices while it is painted. All at once would be one long frame
    static void Appear()
    {
        paint.Drop();
        draft.Drop();
        drafted = true;
        Rest();
        veil.alpha = 1;
        veil.blocksRaycasts = veil.interactable = true;
        root.gameObject.SetActive(true);
        root.SetAsLastSibling();
        Repaint();
        opened = Time.frameCount;
    }

    static void Rest()
    {
        under.Rest();
        over.Rest();
        top.Rest();
        views.Rest();
        menuViews.Rest();
        surface.Rest();
        reel.Rest();
    }

    static int opened;
    static CanvasGroup veil;
    // it could not be built ahead, so the opening tries it itself and says what is wrong
    internal static bool Unprepared => unprepared;

    internal static bool Ready(ItemsPanel panel)
        => root != null && !making.Busy && game == panel && root.parent == panel._simpleStashPanel.transform.parent;
    // while the stash is there and nobody has asked for JEI yet: what the first opening needs, unseen
    static bool unprepared;
    static readonly Slices making = new(), draft = new();
    static bool drafted;
    // whole: also a first page, painted unseen, so that every kind of object has been made once. True: it can be opened
    internal static bool Prepare(ItemsPanel panel, bool whole)
    {
        if (on || unprepared)
            return true;
        var clock = Plugin.Clock;
        try
        {
            if (!Ready(panel))
            {
                if (!making.Busy || game != panel)
                    Begin(panel);
                making.Step(Runner.Share(4), int.MaxValue);
                return Ready(panel);
            }

            if (!whole || drafted || B.Catalog.All.Count == 0 && !draft.Busy)
                return true;
            if (!draft.Busy)
                draft.Begin(Draft());
            if (draft.Step(Runner.Share(3), 40))
                drafted = true;
            return true;
        }
        catch (Exception error)
        {
            unprepared = true;
            Drop();
            Runner.Trouble("prepare", error);
            return true;
        } // then it is built when it is opened, as without this
        finally
        {
            Plugin.Time("stash/prepare", clock);
        }
    }

    static IEnumerator<int> Draft()
    {
        veil.alpha = 0;
        veil.blocksRaycasts = veil.interactable = false;
        root.gameObject.SetActive(true);
        yield return 0;
        var page = new Canvas();
        B.Draft(page, root.rect.height);
        yield return 0;
        Start(page);
        var steps = Paint(page);
        while (steps.MoveNext())
            yield return steps.Current;
        Rest();
        root.gameObject.SetActive(false);
        yield return 0;
        var code = Ahead.Steps(typeof(Panel), typeof(SearchCaret), typeof(Sharp), typeof(Notes));
        while (code.MoveNext())
            yield return 0;
    }

    internal static void Close()
    {
        try
        {
            CloseView();
        }
        finally
        {
            StashLookup.End();
        }
    }

    internal static void Peek(bool reveal)
    {
        if (reveal)
        {
            ForgetGrip();
            at = null;
            Tip(null);
            if (entry != null && entry.isFocused)
                entry.DeactivateInputField();
            on = false;
            root.gameObject.SetActive(false);
            cover.Free(Runner.Trouble);
            list?.Stop();
        }
        else
        {
            on = true;
            Behind();
            list?.Keep();
            Appear();
        }
    }

    internal static void CloseView()
    {
        StashLookup.ForgetPeek();
        opening = default;
        draft.Drop();
        if (making.Busy)
            Drop();
        on = false;
        showing = null;
        typedAt = -9;
        at = null;
        paint.Drop();
        B.Typing = false;
        Tidy.All(Runner.Trouble, ("cancel", Controls.Interrupt), ("caret", () => SearchCaret.Late(false)), ("lookup", () =>
        {
            if (B.LookupStash)
                B.LookupStash = false;
        }));
        Tidy.All(Runner.Trouble, ("keys", () =>
        {
            if (entry == null)
                return;
            if (entry.isFocused)
                entry.DeactivateInputField();
            var eventSystem = EventSystem.current;
            if (eventSystem != null && eventSystem.currentSelectedGameObject == entry.gameObject)
                eventSystem.SetSelectedGameObject(null);
        }), ("pointer", () =>
        {
            if (root != null)
                root.gameObject.SetActive(false);
        }), ("loot", () =>
        {
            cover.Free(Runner.Trouble);
            list?.Stop();
        }), ("tip", Notes.Drop), ("large pictures", Sharp.Clear), ("inspector", Inspector.Clear), ("lights", () =>
        {
            if (hover != null)
                hover.gameObject.SetActive(false);
            if (glow != null)
                glow.gameObject.SetActive(false);
        }));
    }

    // closes and takes away what was built, whole or not. The next opening builds it anew
    internal static void Discard()
    {
        Close();
        Drop();
    }

    static void Drop()
    {
        SearchCaret.Forget();
        paint.Drop();
        making.Drop();
        draft.Drop();
        drafted = false;
        veil = null;
        surface = null;
        menuViews = null;
        reel = null;
        pull.End();
        var old = root;
        root = null;
        game = null;
        entry = null;
        fieldBox = null;
        hover = glow = sheet = null;
        tabs.Clear();
        loot = Array.Empty<Covered>();
        list = null;
        Tidy.All(Runner.Trouble, ("views", () =>
        {
            views = null;
            hidden = null;
            Inspector.Forget();
        }), ("panel", () =>
        {
            if (old != null)
                UnityEngine.Object.Destroy(old.gameObject);
        }));
    }

    // the loot keeps running behind the browser (searching goes on), it is only not seen and not touched
    static void Behind()
    {
        if (StashLookup.Showing || B.Shown && B.Looting)
            cover.Hide(loot);
        else
        {
            cover.Free(Runner.Trouble);
            list?.Stop();
        }
    }

    // the game builds its loot side over some frames. Only then it is certain that there is one, and where its own buttons are
    static void Look4Loot()
    {
        if (showing != null)
        {
            if (!showing.IsCompleted)
                return;
            showing = null;
            root.SetAsLastSibling();
        }

        var there = loot.Any(l => l.Active);
        if (there != B.Looting)
        {
            B.Loot(there);
            Behind();
        }

        if (Time.realtimeSinceStartup < looked)
            return;
        looked = Time.realtimeSinceStartup + .5f;
        var taken = new List<(float, float)>();
        if (there)
            foreach (var component in new Component[]
            {
                game._simpleStashPanel._searchTab,
                game._simpleStashPanel._sortingTableTab,
                game._simpleStashPanel._gridSortPanel,
                game._simpleStashPanel._priorityButton,
                game._simpleStashPanel._pinModeButton,
                game._simpleStashPanel._lockModeButton,
                game._simpleStashPanel._externalObtainButton,
                game._simpleStashPanel._linesCountButton
            }

            )
            {
                if (component == null || !component.gameObject.activeInHierarchy)
                    continue;
                var rectTransform = component.transform.TryCast<RectTransform>();
                if (rectTransform == null)
                    continue;
                corners ??= new(4);
                rectTransform.GetWorldCorners(corners);
                Vector2 a = root.InverseTransformPoint(corners[0]), b = root.InverseTransformPoint(corners[2]);
                float x = a.x - root.rect.xMin, top = root.rect.yMax - b.y, bottom = root.rect.yMax - a.y;
                if (b.x - a.x > 1 && top < Look.Up + Look.Tab && bottom > Look.Up)
                    taken.Add((Mathf.Round(x), Mathf.Round(b.x - a.x)));
            }

        B.SetTaken(taken);
    }

    static Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector3> corners;

    static (ItemsPanel panel, bool looting, bool raid, Il2CppSystem.Threading.Tasks.Task shows) opening;
    // builds the panel in small steps. It is awake but not seen meanwhile, else everything in it would wake at once at the first
    // opening
    static void Begin(ItemsPanel panel)
    {
        CloseView();
        Drop();
        making.Begin(Make(panel));
        game = panel;
    }

    static IEnumerator<int> Make(ItemsPanel panel)
    {
        var made = Node("Jei", panel._simpleStashPanel.transform.parent);
        root = made;
        veil = made.gameObject.AddComponent<CanvasGroup>();
        veil.alpha = 0;
        veil.blocksRaycasts = veil.interactable = false;
        root.SetAsLastSibling();
        Fill(root);
        loot = new[]
        {
            panel._simpleStashPanel?.gameObject,
            panel._complexStashPanel?.gameObject
        }.Where(g => g != null).Select(g => new Covered(g)).ToArray();
        // Page Up and Page Down scroll the game's list by the way, seen or not: behind the browser it stays where it was
        var scroll = panel._simpleStashPanel._stashScroll;
        if (scroll != null && scroll.content != null)
            list = new Held<Vector2>(() => scroll.content.anchoredPosition, v => scroll.content.anchoredPosition = v);
        under = new Painter(root, "under");
        views = new Views(root);
        hidden = Node("hidden", root);
        var unseen = hidden.gameObject.AddComponent<CanvasGroup>();
        unseen.alpha = 0;
        unseen.blocksRaycasts = unseen.interactable = false;
        yield return 0;
        over = new Painter(root, "over");
        reel = new Reel(root);
        GameBar.Read(scroll);
        glow = Light("glow", null);
        hover = Light("hover", Pictures.Frame);
        yield return 0;
        top = new Painter(root, "top");
        menuViews = new Views(root);
        yield return 0;
        // a clear sheet over it all takes the pointer: the game's item views below only show, none of them can be dragged or
        // used. While the loot is in front only the tabs have one each
        surface = new NativeStrip(under.Skins, top.Skins);
        surface.Ready(panel._simpleStashPanel._sortingTableTab);
        yield return 0;
        sheet = Sheet("sheet");
        Fill(sheet.rectTransform);
        sheet.rectTransform.offsetMax = new Vector2(0, 24);
        for (var i = 0; i < 2; i++)
            tabs.Add(Sheet("tab" + i));
        yield return 0;
        var field = Field();
        while (field.MoveNext())
            yield return 0;
        B.Scrolled -= Moved;
        B.Scrolled += Moved;
        root.gameObject.SetActive(false);
        B.Touch();
    }

    static Image Sheet(string name)
    {
        var image = Node(name, root).gameObject.AddComponent<Image>();
        image.color = new Color(0, 0, 0, 0);
        image.raycastTarget = true;
        return image;
    }

    static Image Light(string name, Sprite s)
    {
        var i = Node(name, root).gameObject.AddComponent<Image>();
        i.sprite = s;
        i.type = s != null ? Image.Type.Sliced : Image.Type.Simple;
        i.fillCenter = s == null;
        i.raycastTarget = false;
        i.gameObject.SetActive(false);
        return i;
    }

    static IEnumerator<int> Field()
    {
        fieldBox = Node("search", root);
        fieldBox.gameObject.SetActive(false); // its parts are set before it wakes
        var back = fieldBox.gameObject.AddComponent<Image>();
        back.color = new Color(0, 0, 0, 0);
        var view = Node("view", fieldBox);
        Fill(view);
        view.gameObject.AddComponent<RectMask2D>();
        var line = Node("text", view);
        Fill(line);
        var t = Painter.Words(line, 16);
        t.color = Paint(Look.Bright, 1);
        t.overflowMode = TextOverflowModes.Overflow;
        yield return 0;
        entry = fieldBox.gameObject.AddComponent<TMP_InputField>();
        entry.textViewport = view;
        entry.textComponent = t;
        entry.fontAsset = t.font;
        entry.pointSize = 16;
        entry.lineType = TMP_InputField.LineType.SingleLine;
        entry.richText = false;
        entry.restoreOriginalTextOnEscape = false;
        entry.customCaretColor = true;
        entry.caretColor = Paint(Look.Bright, 1);
        entry.selectionColor = Paint(Look.On, .35f);
        entry.characterLimit = 100;
        SearchCaret.Attach(entry, t, view);
        wrote = "";
        yield return 0;
        fieldBox.gameObject.SetActive(true);
        yield return 0;
        fieldBox.gameObject.SetActive(false);
    }

    // ---- every frame while it is there ----
    internal static void Tick()
    {
        if (opening.panel is { } wants)
        {
            var next = opening;
            if (!making.Busy || wants == null || !wants.gameObject.activeInHierarchy)
            {
                Close();
                return;
            }

            if (making.Step(Runner.Share(Runner.Most), int.MaxValue))
            {
                opening = default;
                Open(next.panel, next.looting, next.raid, next.shows);
            }

            return;
        }

        if (!on)
            return;
        if (!Lives || game == null)
        {
            Close();
            return;
        }

        cover.Hold();
        if (cover.On)
            list?.Keep();
        if (!StashLookup.Showing)
        {
            Look4Loot();
            InventorySymbols.Tick();
        }
        else
            B.TrueSizes = Plugin.TrueSizes.Value;
        if (Controls.Fill?.Typing == true)
        {
            typedAt = Time.frameCount;
            Controls.NumberKeys();
        }

        if (Focused)
        {
            typedAt = Time.frameCount;
            if (Input.GetKeyDown(KeyCode.Escape))
                entry.DeactivateInputField();
        }

        if (entry.text != wrote)
        {
            wrote = entry.text;
            B.Typed = wrote;
        }

        Pick();
        if (B.Turns && Time.realtimeSinceStartupAsDouble - turned > 1)
        {
            turned = Time.realtimeSinceStartupAsDouble;
            B.Touch();
        }

        if (Faces.News())
            Repaint();
        B.Settle(Time.realtimeSinceStartupAsDouble);
        if (opened == Time.frameCount)
            return; // the opening has had its part of this frame
        var clock = Plugin.Clock;
        if (B.Dirty)
        {
            Redraw();
            Plugin.Time("panel/draw", clock);
            clock = Plugin.Clock;
        }

        if (paint.Busy)
        {
            Go();
            Plugin.Time("panel/paint", clock);
        }

        clock = Plugin.Clock;
        if (!paint.Busy)
        {
            Sharp.Tick();
            if (Album.News(shown) | Sharp.News())
            {
                views.Show();
                menuViews.Show();
                reel.Show();
            }
        }

        Plugin.Time("panel/pictures", clock);
        clock = Plugin.Clock;
        Mouse();
        Plugin.Time("panel/mouse", clock);
        if (Lives && !paint.Busy && !B.Dirty)
        {
            clock = Plugin.Clock;
            Roll();
            Plugin.Time("panel/scroll", clock);
        }

        if (Lives && !paint.Busy)
            surface?.Point(at, sounded);
    }

    // a list was moved: what came in is painted in the same frame, what may come next in the ones after it
    static void Roll()
    {
        if (canvas.List == null)
            return;
        reel.Move();
        var time = Runner.Share(Runner.Most);
        var idle = seenAt == 0;
        while (reel.Next(surface, idle))
            if (idle || !time())
                break;
        if (!idle && Time.realtimeSinceStartup - seenAt > .15f)
            Seeing();
    }

    static void Moved()
    {
        if (!on || canvas.List == null)
            return;
        seenAt = Time.realtimeSinceStartup;
        fresh = true;
        if (paint.Busy || B.Dirty)
        {
            B.Touch();
            return;
        }

        reel.Move();
        // the handle is the one part outside of the list that moves with it
        for (var i = canvas.Zones.Count - 1; i >= 0; i--)
            if (canvas.Zones[i] is { Id: "scroll", Bar: { } bar })
            {
                bar.At = canvas.List.At;
                foreach (var box in canvas.Boxes)
                    if (box.Id == "handle" && !box.Top)
                    {
                        box.Y = bar.Top;
                        under.Move(box);
                        break;
                    }

                break;
            }
    }

    // The small list after # and @: up and down, Tab takes one, Enter only what was chosen. The field keeps the keys and its
    // caret stays behind the last letter
    static int endUntil = -9;
    static void Pick()
    {
        B.Typing = Typing;
        if (Focused && !Controls.ConsoleOpen && !Controls.SettingsOpen && B.Picks.Count > 0)
        {
            var up = Input.GetKeyDown(KeyCode.UpArrow);
            if (up || Input.GetKeyDown(KeyCode.DownArrow))
                B.Move(up ? 1 : -1);
            if (Input.GetKey(KeyCode.UpArrow) || Input.GetKey(KeyCode.DownArrow))
                endUntil = Time.frameCount + 2;
        }

        // Enter has taken the focus away already in this frame
        if (B.Picks.Count > 0
            && Typing
            && (Input.GetKeyDown(KeyCode.Tab) && B.Take(true)
                || (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)) && B.Take(false)))
            Resume();
        if (Time.frameCount <= endUntil && entry.isFocused)
            entry.MoveTextEnd(false);
    }

    static void Resume()
    {
        wrote = B.Typed;
        entry.SetTextWithoutNotify(wrote);
        if (!entry.isFocused)
            entry.ActivateInputField();
        typedAt = Time.frameCount;
        endUntil = Time.frameCount + 3;
    }

    // Every page is painted in slices. Most of them change so little that one is enough, the first one needs about 600 new
    // objects
    static readonly Slices paint = new();
    // a page is on its way, the rest of JEI can wait for it
    internal static bool Busy => on && paint.Busy || opening.panel is not null;

    static void Go()
    {
        if (paint.Step(Runner.Share(Runner.Most), 120) && Plugin.Meter.On)
            Plugin.L.LogInfo($"page of {canvas.Boxes.Count} parts painted in {paint.Frames} frames");
    }

    // a drawing or a face has come: the page is painted again even when nothing on it has moved
    internal static void Repaint()
    {
        force = true;
        B.Touch();
    }

    static bool force = true;
    static (int, Entry, Entry, Links, BuildIndex, bool, bool, bool) known;
    static void Redraw()
    {
        B.Draw(spare, root.rect.height);
        Behind();
        if (B.Typed != wrote)
        {
            wrote = B.Typed;
            entry.SetTextWithoutNotify(wrote);
        }

        var f = B.Field;
        fieldBox.gameObject.SetActive(f.w > 0);
        if (f.w > 0)
            Put(fieldBox, f.x, f.y, f.w, f.h);
        // the same page as the one that is there or on its way: that one stays
        var knows = B.Knows;
        if (!force && B.Menu.entry == null && knows.Equals(known) && spare.Same(canvas))
        {
            canvas.Places(spare);
            reel.Take(canvas.List);
            fresh = true;
            return;
        }

        (canvas, spare) = (spare, canvas);
        known = knows;
        force = false;
        fresh = true;
        sheet.gameObject.SetActive(B.Shown);
        var strip = B.Shown
            ? new List<Zone>()
            : canvas.Zones.Where(z => z.Id.StartsWith("tab ", StringComparison.Ordinal)).ToList();
        for (var i = 0; i < tabs.Count; i++)
        {
            tabs[i].gameObject.SetActive(i < strip.Count);
            if (i < strip.Count)
                Put(tabs[i].rectTransform, strip[i].X, strip[i].Y, strip[i].W, strip[i].H);
        }

        Start(canvas);
        paint.Begin(Paint(canvas));
    }

    static void Start(Canvas page)
    {
        surface.Begin(game._simpleStashPanel?._sortingTableTab, page);
        under.Begin();
        over.Begin();
        top.Begin();
        views.Begin();
        menuViews.Begin();
    }

    static IEnumerator<int> Paint(Canvas canvas)
    {
        var made = Painter.Made;
        int New()
        {
            var n = Painter.Made - made;
            made = Painter.Made;
            return n;
        }

        while (surface.More())
            yield return New();
        for (var i = 0; i < canvas.Boxes.Count; i++)
        {
            Place(canvas.Boxes[i]);
            yield return New();
        }

        under.End();
        over.End();
        top.End();
        yield return 0;
        while (views.Grow() || menuViews.Grow())
            yield return New();
        for (var i = 0; views.Show(i); i++)
            yield return 0;
        for (var i = 0; menuViews.Show(i); i++)
            yield return 0;
        reel.Take(canvas.List);
        while (reel.Next(surface, false))
            yield return New();
        Seeing();
        at = null;
    }

    // what can be seen, for the picture book. In a list that is being moved only when it stands still
    static void Seeing()
    {
        seenAt = 0;
        seen = menuViews.Boxes
            .Concat(views.Boxes)
            .OrderBy(b => b.Y)
            .ThenBy(b => b.X)
            .Concat(reel.Boxes)
            .Select(b => b.Id)
            .Distinct()
            .ToList();
        shown.Clear();
        shown.UnionWith(seen);
    }

    // one bad picture or trader costs only itself
    static void Place(Box b)
    {
        try
        {
            if (b.Shape == Shape.Item)
                (b.Top ? menuViews : views).Want(b);
            else
                (b.Top ? top : b.Over ? over : under).Draw(b, surface);
        }
        catch (Exception error)
        {
            Runner.Trouble("box " + b.Shape + " " + b.Id + b.Text, error);
        }
    }

    static bool fresh = true, pointMine;
    static Vector2 pointAt, pointIn;
    static Zone pointZone;
    static float pointNext;
    static PointerEventData pointer;
    static IntPtr pointerOf;
    static void Mouse()
    {
        if (Controls.ConsoleOpen
            || Controls.SettingsOpen
            || !Application.isFocused
            || Hand.Pending
            || Hand.UsedButton
            || StashGrant.Carrying
            || StashGrant.UsedButton)
        {
            grip.Forget();
            if (at != null)
            {
                at = null;
                Hover();
            }

            return;
        }

        var eventSystem = EventSystem.current;
        if (eventSystem == null)
            return;
        Vector2 p = Input.mousePosition;
        // what lies under the pointer is asked when it has moved or a button is used, and ten times a second for what comes and
        // goes over the panel
        var time = Time.realtimeSinceStartup;
        var used = Input.GetMouseButton(0)
            || Input.GetMouseButton(1)
            || Input.GetMouseButton(2)
            || Input.GetMouseButtonUp(0)
            || Input.GetMouseButtonUp(1)
            || Input.GetMouseButtonUp(2)
            || Mathf.Abs(Input.mouseScrollDelta.y) > .01f;
        if (fresh || used || p != pointAt || time >= pointNext)
        {
            fresh = false;
            pointAt = p;
            pointNext = time + .1f;
            hits ??= new();
            hits.Clear();
            if (pointer == null || pointerOf != eventSystem.Pointer)
            {
                pointer = new PointerEventData(eventSystem);
                pointerOf = eventSystem.Pointer;
            }

            pointer.position = p;
            eventSystem.RaycastAll(pointer, hits);
            pointMine = hits.Count > 0 && hits[0].gameObject != null && hits[0].gameObject.transform.IsChildOf(root);
            pointZone = null;
            pointIn = default;
            var canvasC = root.GetComponentInParent<UnityEngine.Canvas>();
            var cam = canvasC == null || canvasC.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvasC.worldCamera;
            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(root, p, cam, out var inside))
            {
                pointIn = new Vector2(inside.x - root.rect.xMin, root.rect.yMax - inside.y);
                if (pointMine)
                    pointZone = canvas.At(pointIn.x, pointIn.y);
            }
        }

        var(z, l, mine) = (pointZone, pointIn, pointMine);
        if (pull.On)
        {
            if (Input.GetMouseButton(0))
            {
                pull.Move(canvas, l.y, Time.realtimeSinceStartupAsDouble);
                if (at != null)
                {
                    at = null;
                    Hover();
                }

                return;
            }

            pull.End();
        }

        if (z?.Id != at?.Id || z?.Entry != at?.Entry || z != null && (z.Y != at.Y || z.H != at.H))
        {
            at = z;
            Hover();
        }

        // with Ctrl, Alt or Shift a click means something else in the inventory: here it does nothing, so that habit never gives
        // an item
        var shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
        var ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
        var alt = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
        var held = shift || ctrl || alt;
        // pressed on an item: a drag as soon as the pointer has gone a little way, a click when it is let go before that
        if (grip.Down)
        {
            var pulled = mine ? grip.Move(l.x, l.y) : grip.Move(-9999, -9999);
            if (pulled != null)
            {
                B.Lift(pulled.Entry);
                return;
            }

            if (!Input.GetMouseButton(0))
            {
                var zone = grip.Release();
                if (zone != null)
                    Do(zone);
            }
        }

        void Do(Zone z)
        {
            if (z.Click != null)
                z.Click();
            else if (z.Entry != null)
                B.Click(z.Entry, false);
        }

        var pressed = Input.GetMouseButtonDown(0) || Input.GetMouseButtonDown(1) || Input.GetMouseButtonDown(2);
        if (pressed && Controls.Fill?.Typing == true && z?.Id != "menu quantity")
            Controls.Fill.Finish();
        if (pressed && B.Menu.entry != null && z?.Id.StartsWith("menu", StringComparison.Ordinal) != true)
        {
            B.CloseMenu();
            grip.Forget();
            if (z?.Id.StartsWith("control ", StringComparison.Ordinal) != true)
                return;
        }

        if (Input.GetMouseButtonDown(0) && !shift && ctrl != alt && z?.Entry != null && B.CanLift(z.Entry))
        {
            grip.Forget();
            if (entry.isFocused)
                entry.DeactivateInputField();
            B.Fast(z.Entry, alt);
            return;
        }
        else if (pressed && (held || z?.Id.StartsWith("menu", StringComparison.Ordinal) != true && B.CloseMenu()))
        {
        }
        else if (Input.GetMouseButtonDown(0))
        {
            if (z?.Id.StartsWith("pick", StringComparison.Ordinal) == true)
            {
                Do(z);
                Resume();
                return;
            }

            if (z == null || !z.Field)
            {
                if (entry.isFocused)
                    entry.DeactivateInputField();
            }

            if (z?.Bar != null)
                pull.Press(z, l.y, Time.realtimeSinceStartupAsDouble);
            else if (z != null)
            {
                if (z.Field)
                    entry.ActivateInputField();
                else if (z.Entry != null && B.CanLift(z.Entry))
                {
                    grip.Press(z, l.x, l.y);
                }
                else
                    Do(z);
            }
        }
        else if (Input.GetMouseButtonDown(1) && z != null)
        {
            if (z.Id == "search")
                entry.text = "";
            else if (z.Entry != null)
            {
                if (entry.isFocused)
                    entry.DeactivateInputField();
                B.ShowMenu(z.Entry, l.x, l.y);
            }
        }
        else if (Input.GetMouseButtonDown(2) && z?.Entry != null)
        {
            // Right after searching, one deliberate middle click on a result should suffice.
            if (entry.isFocused)
                entry.DeactivateInputField();
            B.Pressed(z.Entry);
        }

        var wheel = Input.mouseScrollDelta.y;
        if (B.Menu.entry != null)
        {
            if (Input.GetKeyDown(KeyCode.Escape) && !Typing)
                B.CloseMenu();
            if (mine && z?.Id.StartsWith("menu builds", StringComparison.Ordinal) == true && Mathf.Abs(wheel) > .01f)
                Controls.Fill?.RollBuilds(wheel > 0 ? -1 : 1);
            else if (mine && Controls.Fill?.Open == true && Mathf.Abs(wheel) > .01f)
            {
                if (z?.Id == "menu quantity")
                    Controls.Fill.Change((wheel > 0 ? 1 : -1) * (held ? 5 : 1));
                else
                    Controls.Fill.Roll(wheel > 0 ? -1 : 1);
            }

            return;
        }

        if (mine && B.Shown && Mathf.Abs(wheel) > .01f)
        {
            if (z?.Id.StartsWith("favorite", StringComparison.Ordinal) == true)
                B.TurnFavorites(wheel > 0 ? -1 : 1);
            else if (canvas.List != null)
                B.Scroll(-wheel * GameBar.Step);
            else
                B.Turn(wheel > 0 ? -1 : 1);
        }

        if (!B.Shown || Controls.ConsoleOpen || Controls.SettingsOpen)
            return;
        var selected = eventSystem.currentSelectedGameObject;
        if (selected != null
            && !Owns(selected.transform)
            && (selected.GetComponentInParent<TMP_InputField>() != null || selected.GetComponentInParent<InputField>() != null))
            return;
        if (!Typing
            && Input.GetKeyDown(KeyCode.F)
            && !WalkMode.Took(KeyCode.F)
            && (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)))
        {
            entry.ActivateInputField();
            return;
        }

        var typing = Typing;
        void Key(KeyCode k, Press p)
        {
            if (Input.GetKeyDown(k) && !WalkMode.Took(k))
                B.Key(p, z?.Entry, typing);
        }

        Key(KeyCode.PageUp, Press.PageUp);
        Key(KeyCode.PageDown, Press.PageDown);
        Key(KeyCode.Backspace, Press.Back);
        Key(Plugin.KeyGet.Value, Press.Get);
        Key(Plugin.KeyUse.Value, Press.Use);
        Key(Plugin.KeyStar.Value, Press.Star);
        Key(Plugin.KeyLinked.Value, Press.Linked);
        Key(Plugin.KeyNeeded.Value, Press.Needed);
    }

    // the game's own item view under the pointer, where nothing of JEI lies over it
    internal static ItemView Below()
    {
        var eventSystem = EventSystem.current;
        if (eventSystem == null)
            return null;
        hits ??= new();
        hits.Clear();
        eventSystem.RaycastAll(new PointerEventData(eventSystem) { position = (Vector2)Input.mousePosition }, hits);
        if (hits.Count == 0 || hits[0].gameObject == null)
            return null;
        var transformT = hits[0].gameObject.transform;
        return Owns(transformT) ? null : transformT.GetComponentInParent<ItemView>();
    }

    static void Hover()
    {
        var can = at != null && !surface.Owns(at) && (at.Entry != null || at.Click != null);
        hover.gameObject.SetActive(can);
        glow.gameObject.SetActive(can && at.Entry != null);
        if (can && at.Entry != null)
        {
            Put(glow.rectTransform, at.X + 1, at.Y + 1, at.W - 1, at.H - 1);
            glow.color = new Color(1, 1, 1, .3f);
        }

        if (can)
        {
            Put(hover.rectTransform, at.X, at.Y, at.W + (at.Entry != null ? 1 : 0), at.H + (at.Entry != null ? 1 : 0));
            if (at.Entry == null)
                hover.color = Paint(0xDFE7EA, .5f);
            else
                hover.color = Paint(B.Gives ? Look.Gold : 0xDFE7EA, 1);
        }

        Tip(at?.Entry is { } entry ? B.Tip(entry) : at?.Tip);
    }

    static readonly object mark = new();
    static void Tip(string text) => Notes.Set(mark, text);

    // the key, in a raid: loot and browser change places. With nothing open beside it the browser goes and comes
    internal static void Swap()
    {
        if (!Lives)
            return;
        ForgetGrip();
        if (entry.isFocused)
            entry.DeactivateInputField();
        Controls.Fill?.CancelEdit();
        B.CloseMenu();
        Tip(null);
        at = null;
        B.SetShown(!B.Shown);
    }

    // something lies over the whole inventory and keeps the pointer from it. A window over a part of it does not count
    internal static bool Buried()
    {
        var eventSystem = EventSystem.current;
        var screen = (StashLookup.Attached ? StashLookup.Host : game)?.GetComponentInParent<InventoryScreen>();
        if (eventSystem == null || screen == null)
            return false;
        hits ??= new();
        float w = Screen.width, h = Screen.height;
        foreach (var(x, y)in new[]
        {
            (.5f, .5f),
            (.12f, .3f),
            (.12f, .8f),
            (.88f, .3f),
            (.88f, .8f),
            (.5f, .12f),
            (.5f, .9f)
        }

        )
        {
            hits.Clear();
            eventSystem.RaycastAll(new PointerEventData(eventSystem) { position = new Vector2(x * w, y * h) }, hits);
            if (hits.Count == 0 || hits[0].gameObject == null || hits[0].gameObject.transform.IsChildOf(screen.transform))
                return false;
        }

        return true;
    }

    internal static bool Takes(ECommand c)
        => c == ECommand.Escape
            && (StashGrant.Escape()
                || Hand.Cancel()
                || Lives && B.Shown && (Controls.Fill?.CancelEdit() == true || B.CloseMenu() || B.Back() || StashLookup.Back()));
    internal static void Sound(string what)
    {
        sounded = Time.frameCount;
        if (Singleton<GUISounds>.Instantiated)
            Singleton<GUISounds>.Instance.PlayUISound(what switch
            {
                "back" => EUISoundType.MenuInspectorWindowClose,
                "page" => EUISoundType.ButtonOver,
                "menu" => EUISoundType.MenuContextMenu,
                _ => EUISoundType.ButtonClick
            });
    }
}
