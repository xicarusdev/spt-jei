// What the panel shows and what a click does. Draws into a Canvas (boxes and zones) and never touches the game, so that all of
// it runs in the tests.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace XicarusJei;

public enum Side
{
    Get,
    Use
}

public enum Press
{
    PageUp,
    PageDown,
    Back,
    Get,
    Use,
    Star,
    Linked,
    Needed
}

public sealed class Browser
{
    // a button of the column on the left
    public sealed class Group
    {
        public string Id, Icon, Name;
        public Func<Entry, bool> Has;
    }

    sealed class Seen
    {
        public Entry Entry;
        public Side Side;
        public string Only;
        public float At;
        public bool Asked;
    }

    public readonly Catalog Catalog;
    public readonly Favorites Favorites;
    public readonly List<IAction> Actions = new();
    Links links;
    public Links Links
    {
        get => links;
        set
        {
            links = value;
            for (var scopeS = scope; scopeS != null; scopeS = scopeS.Before)
                scopeS.Fill(value);
            Touch();
        }
    }

    // from the game: words for ids ("quest:", "trader:", "area:", "item:" in front), a line for the player, a sound, seconds
    public Func<string, string> Word = s => s;
    public Action<bool, string> Say = (_, _) =>
    {
    };
    public Action<string> Sound = _ =>
    {
    };
    public Func<double> Clock = () => 0;
    public List<Group> Groups = new()
    {
        new Group
        {
            Id = "",
            Icon = "grid",
            Name = "All"
        }
    };
    // a body or container is open: its own tab comes first
    public bool Looting { get; private set; }
    // the browser is in front, not the loot
    public bool Shown { get; private set; } = true;

    string typed = "", group = "";
    int page;
    readonly List<Seen> open = new();
    public bool Dirty { get; private set; } = true;

    // off: nothing can be given in any way, a click only looks things up. The caller shuts the gate of Giving with the same
    // switch
    bool cheats = true;
    public bool Cheats
    {
        get => cheats;
        set
        {
            if (cheats == value)
                return;
            cheats = value;
            Menu = default;
            Touch();
        }
    }

    bool stash, stashTools;
    public bool StashTools
    {
        get => stashTools;
        set
        {
            if (stashTools == value)
                return;
            stashTools = value;
            Menu = default;
            Touch();
        }
    }

    bool LookupOnly => stash && !stashTools;

    public bool LookupStash
    {
        get => stash;
        set
        {
            if (stash == value)
                return;
            stash = value;
            if (!stash)
                stashTools = false;
            // what was typed, chosen and opened stays: the way to the stash and back is one key
            Loot(false);
        }
    }

    bool CanGive => !LookupOnly && cheats && Actions.Count > 0;

    // a bar at the top, over the list: so many units high, drawn by whoever wants it (canvas, x, y, width). The list has one row
    // less with it
    float barHeight;
    public float Bar => LookupOnly ? 0 : barHeight;

    Action<Canvas, float, float, float> bar;
    public void SetBar(float height, Action<Canvas, float, float, float> draw)
    {
        bar = draw;
        barHeight = draw == null ? 0 : height;
        Touch();
    }

    float Top => Look.Y + Bar;

    // what a click gives, before it is made: whoever knows more (the ammo that was chosen) writes it into the wish
    public Action<Entry, Wish> Choose = (_, _) =>
    {
    };
    // the middle button on an entry. Null: a full stack in the give mode, else what it is for
    public Action<Entry> Middle;
    public Action<Entry> MenuOpened;
    public Func<Canvas, float, Entry, float, float, List<(string icon, string name, Action run)>, bool> ExtraMenu;
    // a left click gives, else it looks up. The last choice is kept by the caller
    public bool Giving { get; private set; } = true;

    public Action<bool> GivingChanged = _ =>
    {
    };
    // every item in its real size, packed like a stash, instead of one cell each
    bool trueSizes;
    public bool TrueSizes
    {
        get => trueSizes;
        set
        {
            if (trueSizes == value)
                return;
            trueSizes = value;
            page = 0;
            Touch();
        }
    }

    // the trash: 0 at rest, 1 an item of the player is being dragged, 2 it is over the trash
    int trash;
    public int Trash
    {
        get => trash;
        set
        {
            if (trash == value)
                return;
            trash = value;
            Touch();
        }
    }

    public string Typed
    {
        get => typed;
        set
        {
            value ??= "";
            if (typed == value)
                return;
            typed = value;
            picked = -1;
            page = 0;
            open.Clear();
            Touch();
        }
    }

    public string InGroup => group;
    public int Page => open.Count > 0 ? 0 : page;
    public int PageCount => open.Count > 0 ? 1 : gridPages;
    public (Entry entry, float x, float y) Menu { get; private set; }

    public Action<Entry> Inspect;
    public Entry Open => open.Count > 0 ? open[^1].Entry : null;
    public Side OpenSide => open.Count > 0 ? open[^1].Side : Side.Get;
    // something on the page goes through several items, one a second
    public bool Turns { get; private set; }

    // how much of the picture book is made, 0 to 100. Null: all of it
    int? made;
    public int? Made
    {
        get => made;
        set
        {
            if (made == value)
                return;
            made = value;
            Touch();
        }
    }

    // the pictures wait for free memory
    bool paused;
    public bool Paused
    {
        get => paused;
        set
        {
            if (paused == value)
                return;
            paused = value;
            Touch();
        }
    }

    // no answer from the server part: only names and pictures
    bool noServer;
    public bool NoServer
    {
        get => noServer;
        set
        {
            if (noServer == value)
                return;
            noServer = value;
            Touch();
        }
    }

    public Sorting Sort { get; private set; }

    // again: back to the usual order
    public void SetSort(Sorting s)
    {
        Sort = Sort == s ? Sorting.Usual : s;
        page = 0;
        Sound("click");
        Touch();
    }

    Prices prices;
    int priced;
    public Prices Prices
    {
        get => prices;
        set
        {
            prices = value;
            Price();
            Touch();
        }
    }

    void Price()
    {
        if (prices == null)
            return;
        prices.Into(Catalog.All);
        priced++;
    }

    // somebody has the keys in the search field: then the small list after # and @ can open
    bool typing;
    public bool Typing
    {
        get => typing;
        set
        {
            if (typing == value)
                return;
            typing = value;
            picks = null;
            Touch();
        }
    }

    // what can follow after # or @. Asked again only when the text or the list is another one
    IReadOnlyList<Pick> picks;
    (string, int) picksFor;
    int picked = -1;
    public IReadOnlyList<Pick> Picks
    {
        get
        {
            if (!typing || !Shown || Menu.entry != null)
                return Array.Empty<Pick>();
            var now = (typed, Catalog.Version);
            if (picks != null && picksFor == now)
                return picks;
            picksFor = now;
            picked = -1;
            return picks = Catalog.Hints(typed);
        }
    }

    // up and down in that list. False: there is none
    public bool Move(int by)
    {
        var n = Picks.Count;
        if (n == 0)
            return false;
        picked = picked < 0 ? by > 0 ? 0 : n - 1 : (picked + by + n) % n;
        Touch();
        return true;
    }

    // takes the chosen one, or the first when none is chosen and any will do. False: nothing was there to take
    public bool Take(bool any)
    {
        var picks = Picks;
        if (picks.Count == 0 || picked < 0 && !any)
            return false;
        Typed = picks[Math.Max(0, picked)].Text;
        Sound("click");
        return true;
    }

    // where the search field sits
    public (float x, float y, float w, float h) Field { get; private set; }

    // ---- the flea market's two searches, shown in the usual list ----
    sealed class Scope
    {
        internal Entry About;
        internal bool Needed;
        internal HashSet<string> Ids;
        internal Scope Before;
        internal string Typed, Group;
        internal int Page;
        internal Sorting Sort;
        internal List<Seen> Open; // where one was
        internal void Fill(Links l) => Ids = l == null ? new() : Needed ? l.Needed(About.Id) : l.Linked(About.Id);
    }

    Scope scope;
    // what the list is about now, null: everything
    public (Entry entry, bool needed)? Searching => scope == null ? null : (scope.About, scope.Needed);

    static string Flea(bool needed) => needed ? "text:ragfair/NeededSearch" : "text:ragfair/LinkedSearch";
    // the game's own words for them
    string FleaWord(bool needed)
        => Word(Flea(needed))is { Length: > 0 } word ? word : needed ? "Required search" : "Linked search";
    int Many(Entry e, bool needed)
    {
        var n = 0;
        if (links != null)
            foreach (var id in needed ? links.Needed(e.Id) : links.Linked(e.Id))
                if (Catalog.Item(id) != null)
                    n++;
        return n;
    }

    public void Search(Entry e, bool needed)
    {
        if (e == null)
            return;
        Menu = default;
        if (links == null || Many(e, needed) == 0)
        {
            Say(false, "Nothing found");
            Touch();
            return;
        }

        if (scope != null && open.Count == 0 && scope.About == e && scope.Needed == needed)
        {
            Touch();
            return;
        }

        var scopeS = new Scope
        {
            About = e,
            Needed = needed,
            Before = scope,
            Typed = typed,
            Group = group,
            Page = page,
            Sort = Sort,
            Open = new(open)
        };
        scopeS.Fill(links);
        scope = scopeS;
        var deep = 0;
        for (var at = scopeS; at != null; at = at.Before)
            if (++deep == 20)
                at.Before = null;
        typed = "";
        group = "";
        page = 0;
        open.Clear();
        Sound("click");
        Touch();
    }

    // the whole list again
    public void EndSearch()
    {
        if (scope == null)
            return;
        scope = null;
        page = 0;
        Sound("click");
        Touch();
    }

    void Leave()
    {
        var scopeS = scope;
        scope = scopeS.Before;
        typed = scopeS.Typed;
        group = scopeS.Group;
        page = scopeS.Page;
        Sort = scopeS.Sort;
        open.Clear();
        open.AddRange(scopeS.Open);
    }

    // the entries are new ones: what is gone is gone here too
    void Known(Func<Entry, Entry> now)
    {
        open.RemoveAll(s => (s.Entry = now(s.Entry)) == null);
        for (Scope scopeS = scope, after = null; scopeS != null; scopeS = scopeS.Before)
        {
            scopeS.Open.RemoveAll(o => (o.Entry = now(o.Entry)) == null);
            scopeS.About = now(scopeS.About);
            if (scopeS.About != null)
            {
                after = scopeS;
                continue;
            }

            if (after == null)
                scope = scopeS.Before;
            else
                after.Before = scopeS.Before;
        }
    }

    // beside the search field: back, what is shown, and away with it
    void Chip(Canvas c, float x, float y, float w)
    {
        c.Panel(x, y, w, 34, Look.Side, 1, Look.On);
        c.Icon("back", x + 1, y, 27, 34, 15, Look.Text);
        c.Touch("chip back", x, y, 28, 34, () => Back(), "Back");
        c.Icon(scope.Needed ? "needed" : "linked", x + 28, y, 22, 34, 16, Look.On);
        c.Words(scope.About.Short, x + 51, y, w - 77, 34, 14, Look.Bright, 0, true);
        c.Touch("chip", x + 28, y, w - 54, 34, null, FleaWord(scope.Needed) + "\n" + Text.Bare(scope.About.Name));
        c.Icon("x", x + w - 27, y, 26, 34, 13, Look.Text);
        c.Touch("chip clear", x + w - 26, y, 26, 34, EndSearch, "All items");
    }

    public Browser(Catalog catalog, Favorites favorites)
    {
        Catalog = catalog;
        Favorites = favorites;
    }

    public void Touch() => Dirty = true;

    // ---- doing ----
    public void Loot(bool looting)
    {
        Looting = looting;
        Shown = !looting;
        Menu = default;
        Touch();
    }

    // everything as at the first time, only the choice between looking up and giving stays
    public void NewRaid()
    {
        scope = null;
        typed = "";
        group = "";
        page = 0;
        favoritesFrom = 0;
        open.Clear();
        Menu = default;
        Touch();
    }

    // the catalog is a new one: what is open is looked up in it again, what is gone closes
    internal BuildIndex BuildTiles { get; set; }
    internal Action AskBuilds { get; set; }
    internal string BuildStatus { get; set; }

    internal void SizesChanged()
    {
        packedFrom = null;
        Touch();
    }

    // what is known about one entry is another thing now. Only a page that shows it is drawn again
    internal void Changed(Entry e)
    {
        if (e != null && here.Contains(e.Image))
            Touch();
    }

    readonly HashSet<string> here = new(StringComparer.Ordinal);
    // one entry has another size. In real sizes that moves everything after it, so they are packed again together, once a second
    // at most
    internal void SizeChanged(Entry e)
    {
        if (TrueSizes)
            grown = true;
        else
            Changed(e);
    }

    bool grown;
    double grownAt = double.NegativeInfinity;
    internal void Settle(double now)
    {
        if (!grown || now - grownAt < 1)
            return;
        grown = false;
        grownAt = now;
        SizesChanged();
    }

    // what the places of a page know beside what is seen of them
    internal (int, Entry, Entry, Links, BuildIndex, bool, bool, bool) Knows
        => (Catalog.Version, Open, Menu.entry, links, BuildTiles, Giving, cheats, stash);

    internal void RosterChanged()
    {
        Price();
        var current = Menu;
        if (current.entry?.BuildId != null)
        {
            var now = Catalog.Get(current.entry.Key);
            if (now == null || now.Broken || now.BuildKey != current.entry.BuildKey)
                CloseMenu();
        }

        Known(e => Catalog.Get(e.Key));
        SizesChanged();
    }

    void Mine(Canvas c, float x, float y, float width)
    {
        bool active = group == BuildIndex.Mine && open.Count == 0;
        c.Panel(x, y, width, 34, active ? Look.On : Look.Button, 1, active ? Look.Bright : Look.ButtonLine);
        c.Icon("gun", x + 4, y, 26, 34, 18, active ? Look.Ink : Look.Text);
        c.Words("My builds", x + 31, y, width - 34, 34, 14, active ? Look.Ink : Look.Text, 0, true);
        c.Touch("my builds", x, y, width, 34, () =>
        {
            if (!active)
            {
                Typed = "";
                AskBuilds?.Invoke();
            }

            SetGroup(active ? "" : BuildIndex.Mine);
        }, active ? "All items" : "Saved weapon builds");
    }

    public void Renew()
    {
        Price();
        Menu = default;
        Known(o => Catalog.All.FirstOrDefault(e => e.Key == o.Key));
        Touch();
    }

    // where in the row of the tabs the game shows buttons of its own (search, sorting table). A tab never lies on one of them
    public void SetTaken(IReadOnlyList<(float x, float w)> now)
    {
        if (taken.SequenceEqual(now))
            return;
        taken = now.OrderBy(t => t.x).ToList();
        Touch();
    }

    IReadOnlyList<(float x, float w)> taken = Array.Empty<(float, float)>();
    float Free(float x, float w)
    {
        foreach (var t in taken)
            if (x < t.x + t.w && t.x < x + w)
                x = t.x + t.w + 2;
        return x;
    }

    // the key that changes between loot and browser, for the notes on the two tabs. Null: none
    string flipKey;
    public string FlipKey
    {
        get => flipKey;
        set
        {
            if (flipKey == value)
                return;
            flipKey = value;
            Touch();
        }
    }

    public void SetShown(bool on)
    {
        if (Shown == on)
            return;
        Shown = on;
        Sound("tab");
        Touch();
    }

    IAction Giver(Entry e)
        => LookupOnly || !cheats || e.Broken || (e.BuildId != null && BuildTiles?.Find(e) == null)
            ? null
            : Actions.FirstOrDefault(a => a.Takes(e));
    public void SetGiving(bool on)
    {
        if (on == Giving || on && !CanGive)
            return;
        Giving = on;
        GivingChanged(on);
        Sound("click");
        Touch();
    }

    public void SetGroup(string id)
    {
        group = id ?? "";
        page = 0;
        open.Clear();
        Sound("click");
        Touch();
    }

    public void Turn(int by)
    {
        if (open.Count > 0)
        {
            Scroll(by * (list?.H - Look.Cell ?? 0));
            return;
        }

        var n = Pages.Turn(page, by, gridPages);
        if (n == page)
            return;
        page = n;
        Sound("page");
        Touch();
    }

    // the ways of the open entry are one list. It is moved without a new drawing of the page
    Sheet list;
    internal event Action Scrolled;
    public void Scroll(float by)
    {
        if (list != null)
            ScrollTo(list.At + by);
    }

    public void ScrollTo(float at)
    {
        if (list?.To(at) == true)
            Scrolled?.Invoke();
    }

    // a key was pressed, the pointer is on this entry or on none. While something is typed no key does anything here
    public void Key(Press key, Entry at, bool typing)
    {
        if (typing || !Shown)
            return;
        switch (key)
        {
            case Press.PageUp:
                Turn(-1);
                break;
            case Press.PageDown:
                Turn(1);
                break;
            case Press.Back:
                Back();
                break;
            case Press.Get:
                Show(at, Side.Get);
                break;
            case Press.Use:
                Show(at, Side.Use);
                break;
            case Press.Star:
                Star(at);
                break;
            case Press.Linked:
                Search(at, false);
                break;
            case Press.Needed:
                Search(at, true);
                break;
        }
    }

    // the same for an item that is not in the list but in the inventory
    public void Ask(Press what, Entry e)
    {
        switch (what)
        {
            case Press.Get:
                Show(e, Side.Get);
                break;
            case Press.Use:
                Show(e, Side.Use);
                break;
            case Press.Linked:
                Search(e, false);
                break;
            case Press.Needed:
                Search(e, true);
                break;
        }
    }

    public void Show(Entry e, Side side)
    {
        if (e == null)
            return;
        Menu = default;
        if (open.Count > 0 && open[^1].Entry == e)
        {
            var seen = open[^1];
            if (seen.Side == side && seen.Only == null)
                return;
            seen.Asked = seen.Side == side;
            seen.Side = side;
            seen.Only = null;
            seen.At = 0;
        }
        else
        {
            open.Add(new Seen { Entry = e, Side = side });
            if (open.Count > 50)
                open.RemoveAt(0);
        }

        Sound("click");
        Touch();
    }

    // the menu of the right button. x and y: where the pointer is
    public void ShowMenu(Entry e, float x, float y)
    {
        Menu = (e, x, y);
        if (e.Group == "gun" && BuildTiles != null)
            AskBuilds?.Invoke();
        if ((!LookupOnly && cheats) || (e.Group == "gun" && BuildTiles != null))
            MenuOpened?.Invoke(e);
        Sound("menu");
        Touch();
    }

    public bool CloseMenu()
    {
        if (Menu.entry == null)
            return false;
        Menu = default;
        Touch();
        return true;
    }

    // the next ten favorites
    public void TurnFavorites(int by)
    {
        var n = Pages.Count(Favorites.In(Catalog).Count, Look.Across);
        var to = Pages.Turn(favoritesFrom, by, n);
        if (to == favoritesFrom)
            return;
        favoritesFrom = to;
        Sound("page");
        Touch();
    }

    int favoritesFrom;
    void Only(string kind)
    {
        var seen = open[^1];
        seen.Only = seen.Only == kind ? null : kind;
        seen.At = 0;
        Sound("click");
        Touch();
    }

    // false: nothing was open
    public bool Back()
    {
        if (open.Count > 0)
            open.RemoveAt(open.Count - 1);
        else if (scope != null)
            Leave();
        else
            return false;
        Sound("back");
        Touch();
        return true;
    }

    public void Star(Entry e)
    {
        if (e == null)
            return;
        Favorites.Toggle(e);
        if (Favorites.Trouble != null)
            Say(false, Favorites.Trouble);
        Sound("click");
        Touch();
    }

    public void Give(Entry e, bool many) => Hand(e, many, false);
    // hangs it on the pointer. Money and ammo as a full stack, else one
    public void Lift(Entry e) => Hand(e, false, true);
    public bool CanLift(Entry e) => e != null && Giver(e) != null;
    public void Fast(Entry e, bool equip)
    {
        if (e?.Kind != "item" || !CanLift(e))
            return;
        Hand(e, true, false, true, equip);
    }

    void Hand(Entry e, bool many, bool drag, bool quick = false, bool equip = false)
    {
        var action = e == null ? null : Giver(e);
        if (action == null)
            return;
        var why = action.Blocked();
        if (why != null)
        {
            Say(false, why);
            return;
        }

        var wish = new Wish
        {
            Id = e.Id,
            Name = e.Short,
            Many = many,
            Quick = quick,
            Equip = equip,
            BuildId = e.BuildId,
            BuildKey = e.BuildKey,
            OwnBuild = e.OwnBuild
        };
        Choose(e, wish);
        void Done(Outcome o)
        {
            if (o.Text != null)
                Say(o.Ok, o.Text);
        }

        if (drag)
        {
            CloseMenu();
            action.Drag(wish, Done);
        }
        else
            action.Run(wish, Done);
    }

    public void Pressed(Entry e)
    {
        if (e == null)
            return;
        if (LookupOnly || !cheats)
            Show(e, Side.Use);
        else if (Middle != null)
            Middle(e);
        else if (Gives)
            Give(e, true);
        else
            Show(e, Side.Use);
    }

    // a click on an entry of the list gives now
    public bool Gives => Giving && CanGive && open.Count == 0;

    // on an entry in a list: gives in the give mode, else looks up
    internal void ClickBuild(Entry e)
    {
        if (e == null)
            return;
        if (e.Broken)
        {
            Say(false, e.Reason ?? "Build unavailable");
            return;
        }

        if (BuildTiles?.Find(e) == null)
        {
            Say(false, "Build changed");
            return;
        }

        if (Giving && CanLift(e))
            Give(e, false);
        else
            Show(e, Side.Get);
    }

    public void Click(Entry e, bool many)
    {
        if (e == null)
            return;
        if (Gives && Giver(e) != null)
            Give(e, many);
        else
            Show(e, Side.Get);
    }

    // ---- the list, made again only when something it depends on changed ----
    List<Entry> found;
    (string, string, int, int, Links, Sorting, int, Scope) foundFor;
    int gridPages = 1;
    public IReadOnlyList<Entry> Found()
    {
        var now = (typed, group, Catalog.Version, group == "*" ? Favorites.Version : 0, links, Sort, priced, scope);
        if (found != null && foundFor == now)
            return found;
        foundFor = now;
        if (group == "*")
        {
            var mine = Favorites.In(Catalog);
            if (!Query.Parse(typed).Empty)
            {
                var fit = Catalog.Find(typed, new HashSet<Entry>(mine).Contains).ToHashSet();
                mine = mine.Where(fit.Contains).ToList();
            }

            if (scope != null)
                mine = mine.Where(e => scope.Ids.Contains(e.Id)).ToList();
            found = mine;
        }
        else if (group == BuildIndex.Mine)
            found = Catalog.Find(typed, e => e.OwnBuild);
        else
        {
            var filter = Groups.FirstOrDefault(g => g.Id == group)?.Has;
            bool hideBuilds = BuildTiles != null && Query.Parse(typed).Empty;
            if (scope != null)
            {
                var ids = scope.Ids;
                var kind = filter;
                filter = e => ids.Contains(e.Id) && (kind == null || kind(e));
            }

            found = Catalog.Find(typed, hideBuilds ? e => e.BuildId == null && (filter == null || filter(e)) : filter);
        }

        // the dearest first, what has no price at the end
        if (Sort != Sorting.Usual)
            found = found.OrderByDescending(e => Sort == Sorting.Price ? e.Flea : e.PerCell).ToList();
        return found;
    }

    // ---- drawing ----
    public static int Rows(float height) => Math.Max(2, (int)((height - Look.Below + .5f) / Look.Cell));
    public static int PageSize(float height) => Rows(height) * Look.Across;

    // the page as it will be beside the stash, while nobody has asked for it yet. Nothing here is another one afterwards
    internal void Draft(Canvas c, float height)
    {
        var(a, b, d, e, f, g, h) = (stash, stashTools, Shown, Looting, Menu, Field, Turns);
        try
        {
            stash = stashTools = Shown = true;
            Looting = false;
            Menu = default;
            Draw(c, height);
        }
        finally
        {
            (stash, stashTools, Shown, Looting, Menu, Field, Turns) = (a, b, d, e, f, g, h);
            Dirty = true;
        }
    }

    public void Draw(Canvas c, float height)
    {
        c.Clear();
        Dirty = false;
        Turns = false;
        Field = default;
        list = null;
        here.Clear();
        if (stash)
            tabbed = 0;
        else
            Tabs(c);
        if (!Shown)
            return;
        var rows = Rows(height - Bar);
        if (!LookupOnly)
            bar?.Invoke(c, 0, Look.Y, Look.X + Look.Width);
        Column(c);
        if (open.Count > 0)
            Detail(c, open[^1], Top + rows * Look.Cell);
        else
        {
            var entries = Found();
            var size = rows * Look.Across;
            Grid(c, Look.X, Top, Look.Across, rows);
            if (TrueSizes)
            {
                var all = Packed(entries, rows);
                gridPages = all.Count;
                page = Pages.Clamp(page, gridPages);
                var i = 0;
                foreach (var(entryE, x, y, w, h)in all[page])
                    Cell(c, entryE, Look.X + x * Look.Cell, Top + y * Look.Cell, "cell" + i++, false, "", wide: w, high: h);
            }
            else
            {
                gridPages = Pages.Count(entries.Count, size);
                page = Pages.Clamp(page, gridPages);
                for (var i = 0; i < size && page * size + i < entries.Count; i++)
                    Cell(
                        c,
                        entries[page * size + i],
                        Look.X + i % Look.Across * Look.Cell,
                        Top + i / Look.Across * Look.Cell,
                        "cell" + i,
                        false);
            }

            Priorities(entries, rows);
            if (entries.Count == 0 && group == BuildIndex.Mine && !string.IsNullOrWhiteSpace(BuildStatus))
                c.Words(BuildStatus, Look.X, Top, Look.Width, rows * Look.Cell, 17, Look.Pale, 1);
            else if (entries.Count == 0)
                c.Icon(Catalog.All.Count == 0 ? "clock" : "search", Look.X, Top, Look.Width, rows * Look.Cell, 64, Look.Off);
        }

        Above(c);
        Foot(c, height);
        if (open.Count == 0)
            Pager(c, page, Found().Count == 0 ? 0 : gridPages, rows * Look.Cell + 1);
        DrawPicks(c);
        if (Menu.entry != null)
            DrawMenu(c, height);
        Known(c);
    }

    void Known(Canvas c)
    {
        foreach (var box in c.Boxes)
            if (box.Shape == Shape.Item)
                here.Add(box.Id);
    }

    internal IReadOnlyList<string> NextPictures { get; private set; } = Array.Empty<string>();
    internal IReadOnlyList<string> SearchPictures { get; private set; } = Array.Empty<string>();

    IReadOnlyList<Entry> lastPictureList;
    int picturePage = -1, pictureRows;
    bool pictureSize;
    void Priorities(IReadOnlyList<Entry> list, int rows)
    {
        if (ReferenceEquals(lastPictureList, list) && page == picturePage && rows == pictureRows && pictureSize == TrueSizes)
            return;
        if (!ReferenceEquals(lastPictureList, list))
            SearchPictures = string.IsNullOrWhiteSpace(typed)
                ? Array.Empty<string>()
                : list.Where(e => !e.Broken).Select(e => e.Image).ToArray();
        lastPictureList = list;
        picturePage = page;
        pictureRows = rows;
        pictureSize = TrueSizes;
        int count = rows * Look.Across;
        if (page + 1 >= gridPages)
            NextPictures = Array.Empty<string>();
        else if (TrueSizes)
            NextPictures = Packed(list, rows)[page + 1].Where(p => !p.e.Broken).Select(p => p.e.Image).ToArray();
        else
            NextPictures = list.Skip((page + 1) * count).Take(count).Where(e => !e.Broken).Select(e => e.Image).ToArray();
    }

    void DrawMenu(Canvas c, float height)
    {
        var(e, mx, my) = Menu;
        var entries = new List<(string icon, string name, Action run)>
        {
            ("get", "How to get", () => Show(e, Side.Get)),
            ("use", "Used for", () => Show(e, Side.Use))
        };
        if (Many(e, false) > 0)
            entries.Add(("linked", FleaWord(false), () => Search(e, false)));
        if (Many(e, true) > 0)
            entries.Add(("needed", FleaWord(true), () => Search(e, true)));
        if (Giver(e) != null)
        {
            entries.Add(("give", "Give 1", () => Give(e, false)));
            entries.Add(("give", "Give stack", () => Give(e, true)));
        }

        entries.Add(("star", Favorites.Has(e) ? "Unfavorite" : "Favorite", () => Star(e)));
        if (Inspect != null)
            entries.Add(("search", "Inspect", () => Inspect(e)));
        if ((Giver(e) != null || e.Group == "gun" && BuildTiles?.For(e.Id).Count > 0)
            && ExtraMenu?.Invoke(c, height, e, mx, my, entries) == true)
            return;
        const float w = 150, h = 26;
        float x = Math.Min(mx, 676 - w), y = Math.Max(0, Math.Min(my, height - entries.Count * h - 2));
        var from = c.Boxes.Count;
        c.Panel(x, y, w, entries.Count * h + 2, 0x0B0E10, 1, Look.Line);
        for (var i = 0; i < entries.Count; i++)
        {
            var run = entries[i].run;
            var ly = y + 1 + i * h;
            c.Icon(entries[i].icon, x + 4, ly, 24, h, 15, Look.Text);
            c.Words(entries[i].name, x + 34, ly, w - 38, h, 14, Look.Text);
            c.Touch("menu" + i, x, ly, w, h, () =>
            {
                CloseMenu();
                run();
            });
        }

        for (var i = from; i < c.Boxes.Count; i++)
            c.Boxes[i].Top = true;
    }

    // in the order of the list, each into the first place it fits; what does not fit any more begins the next page
    List<List<(Entry e, int x, int y, int w, int h)>> packed;
    IReadOnlyList<Entry> packedFrom;
    int packedRows;
    List<List<(Entry e, int x, int y, int w, int h)>> Packed(IReadOnlyList<Entry> l, int rows)
    {
        if (packed != null && ReferenceEquals(packedFrom, l) && packedRows == rows)
            return packed;
        packedFrom = l;
        packedRows = rows;
        packed = new()
        {
            new()
        };
        var full = new int[rows];
        foreach (var e in l)
        {
            int w = Math.Clamp(e.Wide, 1, Look.Across), h = Math.Clamp(e.High, 1, rows);
            if (!Fits(out var x, out var y))
            {
                packed.Add(new());
                Array.Clear(full);
                Fits(out x, out y);
            }

            for (var j = 0; j < h; j++)
                full[y + j] |= ((1 << w) - 1) << x;
            packed[^1].Add((e, x, y, w, h));
            bool Fits(out int fx, out int fy)
            {
                for (fy = 0; fy + h <= rows; fy++)
                    for (fx = 0; fx + w <= Look.Across; fx++)
                    {
                        var free = true;
                        for (var j = 0; free && j < h; j++)
                            free = (full[fy + j] & ((1 << w) - 1) << fx) == 0;
                        if (free)
                            return true;
                    }

                fx = fy = 0;
                return false;
            }
        }

        return packed;
    }

    void Tabs(Canvas c)
    {
        void Tab(string id, string icon, string name, float x, float w, bool on, bool to)
        {
            tabbed = x + w;
            c.Add(Shape.Fill, x, Look.Up, w, Look.Tab, on ? 0x9AA8AEu : 0x242B2Fu);
            c.Icon(icon, x + 5, Look.Up, 18, Look.Tab, 14, on ? Look.Ink : Look.Text);
            c.Words(name, x + 28, Look.Up, w - 30, Look.Tab, 14, on ? Look.Ink : Look.Text, 0, on);
            c.Touch(id, x, Look.Up, w, Look.Tab, () => SetShown(to), KeyWords.Tip(to ? "JEI" : "Loot", FlipKey));
        }

        // over the game's own LOOT header, that is at 0 for a body and at 37 for a container. Beside it the game has places for
        // its search (162) and sorting table (287):
        // it shows neither for a body or a container in a raid, but if something does, the tabs go behind them
        const float w = 120, end = 523;
        var x = 0f;
        if (Looting)
        {
            x = Free(0, w);
            Tab("tab loot", "loot", "LOOT", x, w, !Shown, false);
            x += w;
            if (Free(x + 2, w) == x + 2)
                c.Add(Shape.Fill, x, Look.Up, 2, Look.Tab, Look.Ground);
            x += 2;
        }

        x = Looting ? Free(x, 60) : 0;
        Tab("tab items", "dots", "ITEMS", x, Math.Clamp(Next(x) - x, 60, w), Shown, true);
        float Next(float from)
        {
            var to = end;
            foreach (var t in taken)
                if (Looting && t.x >= from)
                    to = Math.Min(to, t.x - 2);
            return to;
        }
    }

    // between the tabs and the arrows: how far the pictures are, and the two orders by price
    float tabbed;
    void Above(Canvas c)
    {
        if (tabbed > 400)
            return;
        if (NoServer)
        {
            c.Icon("x", 404, -20, 14, 22, 11, Look.Gold);
            c.Words("No server part", 421, -20, 100, 22, 12, Look.Gold);
            c.Touch(
                "no server",
                404,
                -20,
                117,
                22,
                null,
                "The server part of JEI does not answer.\nNo recipes, no prices, nothing for the stash.");
            return;
        }

        if (Made is { } done)
        {
            c.Icon("clock", 404, -20, 14, 22, 12, Look.Pale);
            c.Words(Paused ? "paused" : $"{done}%", 420, -20, 39, 22, Paused ? 11 : 12, Look.Pale);
            if (Paused)
                c.Touch("paused", 404, -20, 54, 22, null, "Pictures wait for free memory");
        }

        if (prices == null || open.Count > 0)
            return;
        Button(
            c,
            "sort price",
            460,
            -20,
            30,
            22,
            "flea",
            14,
            true,
            Sort == Sorting.Price,
            () => SetSort(Sorting.Price),
            "Sort by flea price");
        Button(
            c,
            "sort cell",
            492,
            -20,
            30,
            22,
            "percell",
            14,
            true,
            Sort == Sorting.PerCell,
            () => SetSort(Sorting.PerCell),
            "Sort by price per cell");
    }

    void Column(Canvas c)
    {
        var y = Top + 1;
        foreach (var groupValue in Groups)
        {
            var on = groupValue.Id == group && open.Count == 0;
            c.Add(Shape.Fill, 0, y, Look.Column, 32, on ? 0x718087u : Look.Side);
            c.Icon(groupValue.Icon, 0, y, Look.Column, 32, 20, on ? Look.Bright : Look.Text);
            var id = groupValue.Id;
            c.Touch("group" + id, 0, y, Look.Column, 33, () => SetGroup(id), groupValue.Name);
            y += 34;
        }
    }

    void Pager(Canvas c, int at, int count, float h)
    {
        const float y = -20;
        Button(c, "previous", 525, y, 30, 22, "prev", 14, count > 1, false, () => Turn(-1));
        Button(c, "next", 638, y, 30, 22, "next", 14, count > 1, false, () => Turn(1));
        c.Words(count == 0 ? "0 / 0" : $"{at + 1} / {count}", 555, y, 83, 22, 15, Look.Bright, 1);
        // the bar on the right shows where in the list this page is
        if (count > 0)
            c.Slider(null, 669, Top, 10, h, 1, count, at, null);
    }

    static void Button(
        Canvas c,
        string id,
        float x,
        float y,
        float w,
        float h,
        string icon,
        float size,
        bool can,
        bool on,
        Action click,
        string tip = null,
        uint lit = Look.On)
    {
        c.Panel(x, y, w, h, on ? lit : can ? Look.Button : 0x12171Au, 1, on ? Look.Bright : can ? Look.ButtonLine : 0x262D30u);
        c.Icon(icon, x, y, w, h, size, on ? Look.Ink : can ? Look.Text : Look.Off);
        if (can)
            c.Touch(id, x, y, w, h, click, tip);
    }

    static void Grid(Canvas c, float x, float y, int across, int down)
    {
        float w = across * Look.Cell + 1, h = down * Look.Cell + 1;
        c.Add(Shape.Fill, x, y, w, h, Look.Ground);
        for (var i = 1; i < across; i++)
            c.Add(Shape.Fill, x + i * Look.Cell, y, 1, h, Look.Grid);
        for (var i = 1; i < down; i++)
            c.Add(Shape.Fill, x, y + i * Look.Cell, w, 1, Look.Grid);
        c.Add(Shape.Frame, x, y, w, h, Look.Line);
    }

    void Foot(Canvas c, float height)
    {
        // the favorites, always at hand
        var y = height - Look.FavoritesUp;
        var all = group == "*" && open.Count == 0;
        c.Add(Shape.Fill, 0, y, Look.Column, 64, all ? 0x718087u : Look.Side);
        c.Icon("star", 0, y, Look.Column, 64, 22, Look.Gold);
        c.Touch("group*", 0, y, Look.Column, 64, () => SetGroup(all ? "" : "*"), "Favorites");
        Grid(c, Look.X, y, Look.Across, 1);
        var mine = Favorites.In(Catalog);
        favoritesFrom = Pages.Clamp(favoritesFrom, Pages.Count(mine.Count, Look.Across));
        for (var n = 0; n < Look.Across && favoritesFrom * Look.Across + n < mine.Count; n++)
            Cell(c, mine[favoritesFrom * Look.Across + n], Look.X + n * Look.Cell, y, "favorite" + n, false, star: false);
        // the search
        y = height - Look.SearchUp;
        var w = (CanGive ? 436f : Look.Width) - (scope != null ? 154f : BuildTiles == null ? 0f : 114f);
        if (scope != null)
            Chip(c, Look.X + w + 4, y, 150);
        else if (BuildTiles != null)
            Mine(c, Look.X + w + 4, y, 110);
        c.Add(Shape.Fill, 0, y, Look.Column, 34, Look.Side);
        c.Icon("search", 0, y, Look.Column, 34, 20, Look.Text);
        c.Panel(Look.X, y, w, 34, 0x0B0E10, 1, Look.ButtonLine);
        Field = (Look.X + 10, y, w - 130, 34);
        c.Touch("search", Look.X, y, w - 34, 34, null).Field = true;
        c.Words(Text.Number(Found().Count), Look.X + w - 150, y, 112, 34, 14, Look.Pale, 2);
        if (typed.Length > 0)
        {
            c.Icon("x", Look.X + w - 34, y, 34, 34, 13, Look.Text);
            c.Touch("clear", Look.X + w - 34, y, 34, 34, () => Typed = "");
        }

        if (!CanGive)
            return;
        c.Panel(Look.X + 441, y, 42, 34, trash == 2 ? Look.Lock : Look.Button, 1, trash > 0 ? Look.Bright : Look.ButtonLine);
        c.Icon("trash", Look.X + 441, y, 42, 34, 20, trash > 0 ? Look.Bright : Look.Text);
        c.Touch("trash", Look.X + 441, y, 42, 34, null, "Drop an item here to delete it");
        // plain to see which of the two it is: the book looks things up, the other one gives and is golden
        Button(c, "look", Look.X + 487, y, 71, 34, "book", 22, true, !Giving, () => SetGiving(false), "Look up");
        Button(c, "give", Look.X + 560, y, 71, 34, "give", 22, true, Giving, () => SetGiving(true), "Give", Look.Gold);
    }

    // over the search field, the likeliest one lowest and next to what is typed
    void DrawPicks(Canvas c)
    {
        var picks = Picks;
        if (picks.Count == 0)
            return;
        const float w = 300, h = 26;
        var from = c.Boxes.Count;
        var bottom = Field.y - 2;
        var high = picks.Count * h + 2;
        var y = bottom - high;
        c.Panel(Look.X, y, w, high, 0x0B0E10, 1, Look.Line);
        for (var i = 0; i < picks.Count; i++)
        {
            var ly = bottom - 1 - (i + 1) * h;
            var on = i == picked;
            var n = i;
            if (on)
                c.Add(Shape.Fill, Look.X + 1, ly, w - 2, h, Look.On);
            c.Words(picks[i].Show, Look.X + 10, ly, w - 80, h, 14, on ? Look.Ink : Look.Text, 0, on);
            c.Words(Text.Number(picks[i].Count), Look.X + w - 70, ly, 60, h, 13, on ? Look.Ink : Look.Pale, 2);
            c.Touch("pick" + i, Look.X, ly, w, h, () =>
            {
                if (n < Picks.Count)
                {
                    picked = n;
                    Take(false);
                }
            });
        }

        for (var i = from; i < c.Boxes.Count; i++)
            c.Boxes[i].Top = true;
    }

    void Cell(
        Canvas c,
        Entry e,
        float x,
        float y,
        string id,
        bool look,
        string number = null,
        bool star = true,
        bool me = false,
        int wide = 1,
        int high = 1)
    {
        float w = wide * Look.Cell + 1, h = high * Look.Cell + 1;
        var marked = number == null ? e.Wide > 1 || e.High > 1 : number.Length > 0;
        c.Add(Shape.Fill, x, y, w, h, Mix(Look.Ground, e.Tint, 77 / 255f));
        c.Add(Shape.Frame, x, y, w, h, Look.Line);
        // the drawing of its kind stands there until its picture is ready
        var box = c.Add(Shape.Item, x + 5, y + 12, w - 11, h - (marked ? 22 : 17), Look.Off);
        box.Id = e.Image;
        box.Text = Items.IconOf(e.Group);
        if (e.Broken)
            box.Alpha = .3f;
        var name = c.Words(
            e.Short,
            x + 3,
            y + 1,
            w - 6,
            15,
            e.Short.Length > 9 * wide ? 10 : 12.5f,
            e.Broken ? Look.Pale : e.OwnBuild ? Look.Gold : e.BuildId != null ? Look.On : 0xC9D1D4,
            2);
        name.Over = name.Edge = true;
        if (e.Broken)
            c.Icon("x", x, y, w, h, 20, Look.Pale).Over = true;
        if (me)
            c.Add(Shape.Frame, x, y, 64, 64, Look.Gold).Over = true;
        if (star && Favorites.Has(e))
            c.Icon("star", x + 2, y + 2, 12, 12, 11, Look.Gold).Over = true;
        if (number != null)
        {
            if (number.Length > 0)
                c.Words(number, x + 2, y + 46, 59, 17, 13, 0xDFE2D2, 2).Over = true;
        }
        else if (e.Wide > 1 || e.High > 1)
            c.Words($"{e.Wide}×{e.High}", x + 3, y + 49, 40, 14, 11, Look.Pale).Over = true;
        var z = c.Touch(id, x, y, wide * Look.Cell, high * Look.Cell, null, null, e);
        if (look)
            z.Click = () => Show(e, Side.Get);
    }

    static uint Mix(uint a, uint b, float t)
    {
        uint r = 0;
        for (var s = 0; s <= 16; s += 8)
            r |= (uint)((a >> s & 255) * (1 - t) + (b >> s & 255) * t + .5f) << s;
        return r;
    }

    // what the pointer says about an entry: here the numbers are exact
    public string Tip(Entry e)
    {
        const string end = "</color>", pale = "\n<color=#9aa5a9>";
        var text = Text.Bare(e.Name);
        if (e.Mod.Length > 0)
            text += "\n<color=#6fa9c4>" + Text.Bare(e.Mod) + end;
        text += pale + e.Weight.ToString("0.0##", CultureInfo.InvariantCulture) + $" kg   {e.Wide}×{e.High}" + end;
        if (e.Broken)
            text += pale + Text.Bare(e.Reason ?? "Lookup only. Model or preset unavailable") + end;
        else if (e.BuildId != null)
            text += pale + (e.OwnBuild ? "My build" : "Preset") + end;
        if (e.Flea > 0)
            text += $"\n<color=#c8b568>Flea   {Text.Number(e.Flea)} ₽{(e.Sum ? $"   {e.Parts.Length} parts" : "")}{(e.Cells > 1 ? $"   {Text.Number(e.PerCell)} ₽ / cell" : "")}"
                + end;
        if (e.Sell > 0)
            text += pale + $"{Text.Bare(Word("trader:" + e.Buyer))}   {Text.Number(e.Sell)} ₽" + end;
        if (prices != null && !e.CanSell)
            text += pale + "Cannot be sold on the flea market" + end;
        return text;
    }

    // ---- one entry: how to get it, what it is for ----
    static readonly (string kind, string icon)[] ToGet =
    {
        ("craft", "craft"),
        ("print", "print"),
        ("buy", "buy"),
        ("flea", "flea"),
        ("barter", "barter"),
        ("quest", "quest"),
        ("preset", "gear")
    }, ToUse =
    {
        ("quest", "quest"),
        ("craft", "craft"),
        ("barter", "barter"),
        ("hide", "hide"),
        ("fits", "fits"),
        ("preset", "gear")
    };
    // a hideout area that says in its name that it prints. The server knows the English name, in another language the player's
    // word does not say it
    bool Prints(int area)
        => links?.Data.Printers?.Contains(area) == true
            || (Word("area:" + area) ?? "").Contains("3D Printer", StringComparison.OrdinalIgnoreCase);
    public bool Printed(Entry e) => links != null && links.Get(e.Id).Any(r => r.Way == Way.Craft && Prints(r.Area));
    string Kind(Recipe r, Side side) => r.Way switch
    {
        Way.Craft => side == Side.Get && Prints(r.Area) ? "print" : "craft",
        Way.Offer => "buy",
        Way.Barter => "barter",
        Way.Quest => "quest",
        Way.Upgrade => "hide",
        Way.Preset => "preset",
        _ => "fits"
    };
    static bool Wide(Recipe r) => r.Way is Way.Craft or Way.Barter;

    void Detail(Canvas c, Seen o, float bottom)
    {
        var e = o.Entry;
        const float x = Look.X, w = Look.Width;
        var top = Top;
        // head
        c.Panel(x, top, w, 84, 0x06090B, .82f, Look.Line);
        Button(c, "back", x, top, 30, 84, "back", 18, true, false, () => Back());
        var cells = Math.Clamp(e.Wide, 1, 3);
        Grid(c, x + 40, top + 10, cells, 1);
        Cell(c, e, x + 40, top + 10, "it", false, "", star: false, wide: cells);
        var name = x + 40 + cells * Look.Cell + 14;
        var room = x + w - 146 - name;
        c.Words(e.Name, name, top + 4, room, 40, 17, Look.Bright).Wrap = true;
        c.Words(
            string.Join(
                "   ",
                new[]
                {
                    e.Weight > 0 ? e.Weight.ToString("0.0##", CultureInfo.InvariantCulture) + " kg" : null,
                    e.Wide > 0 ? $"{e.Wide}×{e.High}" : null,
                    e.Mod.Length > 0 ? e.Mod : null
                }.Where(s => s != null)),
            name,
            top + 45,
            room,
            16,
            12.5f,
            0x9AA5A9);
        Worth(c, e, name, top + 62, room);
        Button(c, "star", x + w - 136, top + 22, 40, 40, "star", 22, true, false, () => Star(e));
        c.Icon("star", x + w - 136, top + 22, 40, 40, 22, Favorites.Has(e) ? Look.Gold : 0x4A5357);
        if (Giver(e) != null)
        {
            c.Panel(x + w - 90, top + 22, 80, 40, Look.Gold, 1, Look.Bright);
            c.Icon("give", x + w - 82, top + 22, 36, 40, 24, Look.Ink);
            c.Words("1", x + w - 46, top + 22, 30, 40, 20, Look.Ink, 1, true);
            c.Touch("give one", x + w - 90, top + 22, 80, 40, () => Give(e, false), "Give 1");
        }

        // the two sides, then the kinds
        var get = links?.Get(e.Id) ?? Array.Empty<Recipe>();
        var use = links?.Use(e.Id) ?? Array.Empty<Recipe>();
        var fits = (links?.Hosts(e.Id) ?? Array.Empty<string>()).Select(Catalog.Item).Where(h => h != null).ToList();
        var y = top + 90;
        for (var i = 0; i < 2; i++)
        {
            var side = (Side)i;
            var on = o.Side == side;
            var at = x + i * 92;
            var n = side == Side.Get ? get.Count : use.Count + fits.Count;
            c.Panel(at, y, 90, 36, on ? Look.On : Look.Button, 1, on ? Look.Bright : Look.ButtonLine);
            c.Icon(side == Side.Get ? "get" : "use", at + 8, y, 30, 36, 22, on ? Look.Ink : Look.Text);
            c.Words(N(n), at + 40, y, 48, 36, 18, on ? Look.Ink : Look.Text, 1, true);
            c.Touch("side" + i, at, y, 90, 36, () => Show(e, side), side == Side.Get ? "How to get it" : "What it is for");
        }

        // what an item is for: its quests are what is asked for most, so they are open at first when there are any
        if (!o.Asked && links != null)
        {
            o.Asked = true;
            if (o.Side == Side.Use && use.Any(r => r.Way == Way.Quest))
                o.Only = "quest";
        }

        var ways = o.Side == Side.Get ? get : use;
        var kinds = o.Side == Side.Get ? ToGet : ToUse;
        var wide = 427f / kinds.Length;
        for (var i = 0; i < kinds.Length; i++)
        {
            var(kind, icon) = kinds[i];
            var n = kind == "fits" ? fits.Count : kind == "flea" ? e.Offered ? 1 : 0 : ways.Count(r => Kind(r, o.Side) == kind);
            var on = o.Only == kind;
            var at = x + 206 + i * wide;
            c.Panel(
                at,
                y,
                wide - 2.4f,
                36,
                on ? Look.On : n > 0 ? Look.Button : 0x12171Au,
                1,
                on ? Look.Bright : n > 0 ? Look.ButtonLine : 0x262D30u);
            c.Icon(icon, at + 5, y, 28, 36, 20, on ? Look.Ink : n > 0 ? Look.Text : Look.Off);
            if (n > 0)
            {
                c.Words(N(n), at + 32, y, wide - 37, 36, 17, on ? Look.Ink : Look.Text, 1);
                c.Touch("kind " + kind, at, y, wide - 2.4f, 36, () => Only(kind));
            }
        }

        y += 44;
        // the lines: whole ones for crafts and barters, two beside each other for the rest, the hosts as a grid
        var lines = new List<Line>();
        var shown = ways.Where(r => o.Only == null || Kind(r, o.Side) == o.Only).ToList();
        void Pairs(List<Recipe> l)
        {
            for (var i = 0; i < l.Count; i += 2)
            {
                var a = l[i];
                var b = i + 1 < l.Count ? l[i + 1] : null;
                lines.Add(new Line { H = 66, Tall = 62, Draw = k =>
                {
                    Half(k, a, e, o.Side, x, 0);
                    if (b != null)
                        Half(k, b, e, o.Side, x + 318, 0);
                } });
            }
        }

        if (o.Side == Side.Use)
            Pairs(shown.Where(r => r.Way == Way.Quest).ToList());
        foreach (var recipe in shown.Where(Wide))
            lines.Add(Whole(recipe, e, o.Side));
        if (o.Side == Side.Get && e.Offered && o.Only is null or "flea")
            lines.Add(new Line { H = 66, Tall = 62, Draw = k => Market(k, e, x, 0) });
        foreach (var part in shown.Where(r => !Wide(r) && (o.Side == Side.Get || r.Way != Way.Quest)).GroupBy(r => r.Way))
        {
            var recipes = part.ToList();
            if (part.Key == Way.Preset)
            {
                foreach (var build in recipes)
                {
                    int total = Math.Max(1, (build.In.Count + 6) / 7);
                    for (int page = 0; page < total; page++)
                        lines.Add(PresetLine(build, e, page, total));
                }

                continue;
            }

            Pairs(recipes);
        }

        if (o.Side == Side.Use && o.Only is null or "fits")
            for (var i = 0; i < fits.Count; i += Look.Across)
            {
                var first = i;
                lines.Add(new Line { H = Look.Cell, Tall = Look.Cell + 1, Draw = k =>
                {
                    const float ly = 0;
                    Grid(k, x, ly, Look.Across, 1);
                    for (var j = 0; j < Look.Across && first + j < fits.Count; j++)
                        Cell(k, fits[first + j], x + j * Look.Cell, ly, "fit" + (first + j), true);
                } });
            }

        if (lines.Count == 0)
            c.Icon(links == null ? "clock" : "x", x, y, w, 120, 32, Look.Off);
        list = c.List = new Sheet(lines, y, bottom + 1 - y, o.At, at => o.At = at, Known);
        for (int i = list.First, n = list.Last; i <= n; i++)
            list.Row(i);
        if (list.Max > 0)
        {
            var now = list;
            c.Slider("scroll", 669, y, 10, now.H, now.H, now.Full, now.At, ScrollTo);
        }
    }

    static readonly string[] Roman =
    {
        "",
        "I",
        "II",
        "III",
        "IV",
        "V",
        "VI"
    };
    static string N(int n) => n.ToString(CultureInfo.InvariantCulture);
    // a mod's quest without a name goes by its trader
    string Title(Recipe r)
        => Word("quest:" + r.Quest)is { Length: > 0 } name && !string.IsNullOrWhiteSpace(name)
            ? name
            : !string.IsNullOrWhiteSpace(r.Called) ? r.Called : r.Trader != null ? Word("trader:" + r.Trader) : "";
    // who gives or makes it: a trader with the loyalty level, or a place in the hideout with its level
    void Who(Canvas c, Recipe r, float x, float y, string id)
    {
        if (r.Way == Way.Quest && r.Trader == null)
        {
            c.Panel(x, y, 48, 48, 0x2A3135, 1, 0x4A5357);
            c.Icon("book", x, y, 48, 48, 26, Look.Text);
            c.Touch("who " + id, x, y, 48, 48, null, "Story");
            return;
        } // a chapter has no trader

        var trader = r.Trader != null;
        var tip = Word(trader ? "trader:" + r.Trader : "area:" + r.Area);
        if (r.Lock != null)
            tip += "\n" + (Word("quest:" + r.Lock)is { Length: > 0 } line ? line : "Locked by a quest");
        var below = !trader && r.Way != Way.Upgrade; // a station has its level under the picture, a trader on it
        c.Panel(x, y, 48, 48, 0x2A3135, 1, 0x4A5357);
        if (below)
            c.Panel(x, y + 47, 48, 16, 0x0A0D0F, 1, 0x4A5357);
        var box = c.Add(trader ? Shape.Face : Shape.Area, x + 1, y + 1, 46, 46, Look.Text);
        box.Id = r.Trader ?? N(r.Area);
        box.Text = trader ? "man" : Prints(r.Area) ? "printer" : "hide";
        if (below)
            c.Words(r.Level > 0 ? N(r.Level) : "", x, y + 47, 48, 16, 12.5f, Look.Bright, 1, true);
        else if (r.Level > 0 && r.Way != Way.Upgrade)
        {
            c.Add(Shape.Fill, x + 1, y + 33, 46, 14, 0, .75f).Over = true;
            c.Words(trader && r.Level < Roman.Length ? Roman[r.Level] : N(r.Level), x, y + 33, 48, 14, 12, Look.Bright, 1, true).Over = true;
        }

        if (r.Lock != null || r.Locked)
        {
            c.Add(Shape.Fill, x, y, 18, 18, Look.Lock).Over = true;
            c.Icon("lock", x, y, 18, 18, 12, 0xFFFFFF).Over = true;
        }

        c.Touch("who " + id, x, y, 48, below ? 63 : 48, null, tip);
    }

    void Base(Canvas c, string icon, float x, float y, float w, float h)
    {
        c.Panel(x, y, w, h, Look.Row, 1, Look.RowLine);
        c.Add(Shape.Fill, x + 1, y + 1, 25, h - 2, Look.Side);
        c.Icon(icon, x, y, 26, h, 17, 0x9AA5A9);
    }

    Line PresetLine(Recipe r, Entry about, int page, int total)
    {
        return new Line
        {
            H = 98,
            Tall = 94,
            Draw = c =>
            {
                const float x = Look.X, y = 0;
                Base(c, "gear", x, y, Look.Width, 94);
                var title = "PRESET   /   " + r.Preset + (total > 1 ? $"   ({page + 1}/{total})" : "");
                c.Words(title, x + 34, y, Look.Width - 44, 25, 14, Look.On, 0, true);
                c.Touch("preset " + y, x + 30, y, Look.Width - 32, 25, null, title);
                var end = Math.Min(r.In.Count, page * 7 + 7);
                for (int i = page * 7; i < end; i++)
                    Some(c, r.In[i], about, x + 33 + i % 7 * Look.Cell, y + 26, "part" + i + "/" + y);
                c.Icon("arrow", x + 482, y + 26, 65, 63, 23, Look.Pale);
                var tile = BuildTiles?.Tile(r.BuildId, false);
                if (tile == null)
                    Some(c, r.Out[0], about, x + 553, y + 26, "preset item/" + y);
                else
                {
                    Cell(c, tile, x + 553, y + 26, "preset item/" + y, false);
                    c.Zones[^1].Click = () => ClickBuild(tile);
                }
            }
        };
    }

    Line Whole(Recipe r, Entry about, Side side)
    {
        const int across = 6;
        var deep = Math.Max(1, (r.In.Count + across - 1) / across);
        var h = deep * Look.Cell + 7;
        return new Line
        {
            H = h + 4,
            Tall = h,
            Draw = c =>
            {
                const float x = Look.X, y = 0;
                var id = "/" + (int)y;
                Base(c, Kind(r, Side.Get), x, y, Look.Width, h);
                Who(c, r, x + 34, y + (r.Trader != null ? 11 : 4), id);
                for (var i = 0; i < r.In.Count; i++)
                    Some(c, r.In[i], about, x + 88 + i % across * Look.Cell, y + 3 + i / across * Look.Cell, "in" + i + id);
                var ox = x + Look.Width - 68;
                var ax = x + 88 + across * Look.Cell;
                c.Icon("arrow", ax, y, ox - ax, r.Seconds > 0 ? h - 18 : h, 26, 0x8D999D);
                if (r.Seconds > 0)
                    c.Words(Text.Time(r.Seconds), ax, y + h / 2 + 8, ox - ax, 18, 13, Look.Text, 1);
                if (r.Limit > 0)
                    c.Words(N(r.Limit), x + 28, y + h - 13, 58, 12, 11, Look.Pale, 1);
                Some(c, r.Out[0], about, ox, y + 3 + (h - 7 - Look.Cell) / 2, "out" + id);
            }
        };
    }

    // flea price, price per cell, and who of the traders pays the most
    void Worth(Canvas c, Entry e, float x, float y, float room)
    {
        if (prices == null)
            return;
        var from = x;
        var end = x + room;
        void Num(string id, string text, uint color, string tip)
        {
            var w = text.Length * 7.6f + 3;
            c.Words(text, x, y, w, 18, 14, color);
            c.Touch(id, from, y, x + w - from, 18, null, tip);
            from = x += w + 7;
        }

        void Sign(string icon, uint color)
        {
            c.Icon(icon, x, y, 16, 18, 15, color);
            x += 19;
        }

        Sign("flea", e.CanSell ? Look.Gold : Look.Off);
        if (!e.CanSell)
            Sign("lock", Look.Pale);
        if (e.Sum)
            Sign("sum", Look.Pale);
        Num(
            "flea",
            e.Flea > 0 ? Text.Brief(e.Flea) : "?",
            e.Flea > 0 ? Look.Bright : Look.Pale,
            $"Flea   {Text.Number(e.Flea)} ₽{(e.Sum ? $"   {e.Parts.Length} parts" : "")}{(e.CanSell ? "" : "\nCannot be sold there")}\n{When()}");
        if (e.Flea > 0 && e.Cells > 1)
        {
            Sign("percell", Look.Pale);
            Num("flea cell", Text.Brief(e.PerCell), Look.Text, $"{Text.Number(e.PerCell)} ₽ / cell");
        }

        if (e.Sell <= 0 || x + 60 > end)
            return;
        var box = c.Add(Shape.Face, x, y, 18, 18, Look.Text);
        box.Id = e.Buyer;
        box.Text = "man";
        x += 21;
        Num("sell", Text.Brief(e.Sell), Look.Text, $"{Word("trader:" + e.Buyer)}   {Text.Number(e.Sell)} ₽");
    }

    string When()
        => prices.Data.At > 0
            ? DateTimeOffset.FromUnixTimeSeconds(prices.Data.At).ToLocalTime().ToString(
                "MMM d, HH:mm",
                CultureInfo.InvariantCulture)
            : "";
    void Market(Canvas c, Entry e, float x, float y)
    {
        const float w = 313, h = 62;
        Base(c, "flea", x, y, w, h);
        if (e.Sum)
            c.Icon("sum", x + 38, y, 18, h, 16, Look.Pale);
        c.Words(Text.Number(e.Flea) + " ₽", x + 60, y + (e.Cells > 1 ? 6 : 0), w - 110, e.Cells > 1 ? 28 : h, 20, Look.Bright);
        if (e.Cells > 1)
        {
            c.Icon("percell", x + 60, y + 36, 14, 18, 13, Look.Pale);
            c.Words(Text.Number(e.PerCell) + " ₽", x + 80, y + 36, w - 130, 18, 14, Look.Text);
        }

        if (!e.CanSell)
            c.Icon("lock", x + w - 40, y, 30, h, 18, Look.Pale);
        c.Touch("market", x, y, w, h, null, e.CanSell ? When() : "Cannot be sold there\n" + When());
    }

    void Half(Canvas c, Recipe r, Entry about, Side side, float x, float y)
    {
        const float w = 313, h = 62;
        var id = "/" + (int)x + "," + (int)y;
        Base(c, Kind(r, side), x, y, w, h);
        Who(c, r, x + 33, y + 7, id);
        if (r.Way == Way.Offer)
        {
            c.Words(
                string.Join("  ", r.In.Select(s => Currency(s.Id) + " " + Text.Number((long)Math.Ceiling(s.Count)))),
                x + 92,
                y,
                w - 100,
                h,
                20,
                Look.Bright);
            if (r.Limit > 0)
                c.Words("max " + N(r.Limit), x + w - 78, y, 68, h, 13, Look.Pale, 2);
            return;
        }

        if (r.Way == Way.Upgrade)
        {
            c.Words(N(r.Level - 1), x + 88, y, 30, h, 20, 0x9AA5A9, 1);
            c.Icon("arrow", x + 118, y, 22, h, 18, 0x8D999D);
            c.Words(N(r.Level), x + 140, y, 30, h, 20, Look.Bright, 1);
        }
        else
            c.Words(Title(r), x + 90, y + 2, w - 90 - 66, h - 4, 14, Look.Bright).Wrap = true;
        if (r.Way == Way.Quest && side == Side.Use)
        {
            Asks(c, r, about, x, y, w, h, id);
            return;
        }

        var stacks = (side == Side.Get ? r.Out : r.In).Where(s => s.Ids().Contains(about.Id)).ToList();
        var fir = stacks.Any(s => s.Fir);
        c.Words(
            "×" + Text.Number((long)Math.Ceiling(stacks.Sum(s => s.Count))),
            x + w - 70,
            y,
            60,
            fir ? 40 : h,
            20,
            Look.Bright,
            2,
            true);
        if (fir)
        {
            c.Icon("fir", x + w - 30, y + 35, 20, 20, 16, Look.Text);
            c.Touch("fir " + id, x + w - 34, y + 32, 28, 26, null, "Found in raid");
        }
    }

    // what a quest does with an item: the sign, and the word for it when the game has no text for the objective
    static (string icon, string word) Deed(string kind) => kind switch
    {
        "find" => ("search", "Find"),
        "have" => ("man", "Have"),
        "place" => ("get", "Place"),
        "sell" => ("flea", "Sell"),
        "build" => ("tool", "Build"),
        "part" => ("part", "On the gun"),
        "kill" => ("penetration", "Kills"),
        "hit" => ("penetration", "Hits"),
        "wear" => ("gear", "Wear"),
        _ => ("hand", "Hand over")};
    // one quest is one line. How often and with what sign, a stack of layers: any of a group will do
    void Asks(Canvas c, Recipe r, Entry about, float x, float y, float w, float h, string id)
    {
        var all = r.In.Where(s => s.Ids().Contains(about.Id)).ToList();
        var tip = new List<string>
        {
            Text.Bare(Title(r))
        };
        foreach (var grouping in all.GroupBy(s => s.From ?? s.Kind + s.Count))
        {
            var stack = grouping.First();
            var text = stack.From == null ? null : Word("ask:" + stack.From);
            var name = Text.Number((long)Math.Ceiling(stack.Count));
            if (!string.IsNullOrWhiteSpace(text))
                tip.Add(Text.Bare(text) + (stack.Count > 1 && !text.Contains(name) ? "   " + name : ""));
            else
                tip.Add(Deed(stack.Kind).word + " " + name + (stack.Any != null ? $"   any of {stack.Any.Count}" : ""));
        }

        c.Touch("asks " + id, x + 84, y, w - 84, h, null, string.Join("\n", tip.Count > 9 ? tip.Take(9).Append("...") : tip));
        var rows = all.GroupBy(s => (s.Kind, any: s.Any != null)).Take(3).ToList();
        var high = rows.Count == 1 ? 40 : (h - 4) / rows.Count;
        for (var i = 0; i < rows.Count; i++)
        {
            var(kind, any) = rows[i].Key;
            var ly = y + (rows.Count == 1 ? 0 : 2 + i * high);
            var big = rows.Count == 1;
            var name = Text.Number((long)Math.Ceiling(rows[i].Sum(s => s.Count)));
            var fir = rows[i].Any(s => s.Fir);
            if (big)
            {
                c.Words(any ? name : "×" + name, x + w - 70, ly, 60, high, 20, Look.Bright, 2, true);
                var ix = x + w - 28;
                void Sign(string icon)
                {
                    c.Icon(icon, ix, y + 36, 18, 20, 15, Look.Text);
                    ix -= 20;
                }

                if (fir)
                {
                    Sign("fir");
                    c.Touch("fir " + id, x + w - 32, y + 32, 26, 26, null, "Found in raid");
                }

                if (any)
                    Sign("fill");
                Sign(Deed(kind).icon);
            }
            else
            {
                c.Words(any ? name : "×" + name, x + w - 46, ly, 36, high, 14, Look.Bright, 2, true);
                c.Icon(Deed(kind).icon, x + w - 66, ly, 16, high, 14, Look.Text);
                if (any)
                    c.Icon("fill", x + w - 82, ly, 16, high, 13, Look.Text);
            }
        }
    }

    static string Currency(string id) => id switch
    {
        "5696686a4bdc2da3298b456a" => "$",
        "569668774bdc2da2298b4568" => "€",
        _ => "₽"
    };

    // an item with its number. One of many: goes through them, the asked one first
    void Some(Canvas c, Stack s, Entry about, float x, float y, string id)
    {
        var known = s.Ids().Select(Catalog.Item).Where(e => e != null).ToList();
        var name = s.Kind != "tool" && s.Count != 1 ? Text.Number((long)Math.Ceiling(s.Count)) : null;
        if (known.Count == 0)
        {
            c.Add(Shape.Frame, x, y, 64, 64, Look.Line);
            c.Words("?", x, y, 64, 64, 18, Look.Pale, 1);
            c.Touch(id, x, y, Look.Cell, Look.Cell, null, Word("item:" + s.Id));
            return;
        }

        var entry = known[0];
        if (known.Count > 1)
        {
            if (known.Contains(about))
                entry = about;
            else
            {
                Turns = true;
                entry = known[(int)(Clock() % known.Count)];
            }
        }

        Cell(c, entry, x, y, id, true, name ?? "", false, entry == about);
        if (s.Kind == "tool")
        {
            c.Add(Shape.Fill, x + 3, y + 46, 15, 15, 0x3F6F86).Over = true;
            c.Icon("tool", x + 3, y + 46, 15, 15, 11, 0xDFEEF5).Over = true;
        }
        else if (s.Fir)
            c.Icon("fir", x + 3, y + 46, 15, 15, 14, Look.Text).Over = true;
    }
}
