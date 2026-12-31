using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace XicarusJei;

internal sealed partial class FillPanel
{
    readonly Browser browser;
    readonly Func<string, FillMenu> get;
    readonly FillChoices preferences;
    readonly Action changed;
    Entry active;
    FillMenu menu;
    FillChoices.Choice choice;
    int first, seenRows = Rows;
    string digits;
    const int Rows = 5;
    int selectedOnOpen = -1;
    internal bool Open
        => browser.Cheats && active != null && menu != null && active == browser.Menu.entry && browser.CanLift(active);
    internal bool Typing => Open && digits != null;

    internal FillPanel(Browser b, Func<string, FillMenu> catalog, FillChoices choices, Action save)
    {
        browser = b;
        get = catalog;
        preferences = choices;
        changed = save;
    }

    internal void Clear()
    {
        active = null;
        menu = null;
        digits = null;
        first = 0;
        buildFirst = buildRows = 0;
        selectedOnOpen = -1;
    }

    internal void Prepare(Entry e)
    {
        Clear();
        if (e == null || e.Kind != "item" || e.Broken || !browser.Cheats || !browser.CanLift(e))
            return;
        var spec = e.BuildId == null ? get(e.Id) : Variant?.Invoke(e);
        if (spec == null || spec.Max < 1 || spec.IsAmmo && spec.Rounds.Count == 0)
            return;
        active = e;
        menu = spec;
        choice = preferences.Get(spec);
        var selected = spec.Rounds.FindIndex(x => x.Id == (choice.Round ?? spec.DefaultRound));
        selectedOnOpen = selected;
    }

    internal void Pick(Entry e, Wish wish)
    {
        if (!browser.Cheats || wish.Copy != null || e.Kind != "item")
            return;
        ReadSelection(e, wish);
        if (!preferences.Any)
            return;
        if (active == e && menu != null)
            preferences.Apply(menu, wish);
        else
            preferences.Apply(e.BuildId == null ? get(e.Id) : Variant?.Invoke(e), wish);
    }

    internal void Roll(int step) => RollTo(first + step);
    void RollTo(float to)
    {
        if (!Open)
            return;
        int n = (int)Math.Clamp(MathF.Round(to), 0, Math.Max(0, menu.Rounds.Count - seenRows));
        if (n == first)
            return;
        first = n;
        browser.Touch();
    }

    internal void Edit(string input, bool back, bool done)
    {
        if (!Typing)
            return;
        if (back && digits.Length > 0)
            digits = digits[..^1];
        if (input != null)
            foreach (var ch in input)
                if (ch >= '0' && ch <= '9' && digits.Length < 10)
                    digits += ch;
        if (done)
            Finish();
        browser.Touch();
    }

    internal bool CancelEdit()
    {
        if (!Typing)
            return false;
        digits = null;
        browser.Touch();
        return true;
    }

    internal void Finish()
    {
        if (!Typing)
            return;
        var text = digits;
        digits = null;
        if (text.Length > 0 && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var n))
            SetQuantity(n);
        else
            browser.Touch();
    }

    int Amount => choice.Round == "" ? 0 : choice.Count == 0 ? menu.Max : choice.Count;

    string Default => menu.DefaultRound ?? menu.Rounds.FirstOrDefault()?.Id;

    void Select(string id)
    {
        digits = null;
        Save(new(id, id == "" ? 0 : choice.Count));
    }

    internal void Change(int step)
    {
        if (!Open)
            return;
        Finish();
        SetQuantity((int)Math.Clamp((long)Amount + step, 0L, (long)menu.Max));
    }

    void SetQuantity(int n)
    {
        digits = null;
        n = Math.Clamp(n, menu.IsAmmo ? 0 : 1, menu.Max);
        var round = menu.IsAmmo ? n == 0 ? "" : choice.Round == "" ? Default : choice.Round : null;
        Save(new(round, n == menu.Max ? 0 : n));
    }

    void Save(FillChoices.Choice next)
    {
        if (!Open)
            return;
        preferences.Store(menu, next);
        choice = next;
        changed();
        browser.Touch();
    }

    internal bool Draw(Canvas c, float height, Entry e, float mx, float my, List<(string icon, string name, Action run)> actions)
    {
        bool hasBuilds = e.Group == "gun" && browser.BuildTiles?.For(e.Id).Count > 0;
        const int W = 432, Gap = 4, Step = 38;
        int Side = hasBuilds ? 222 : 174;
        if (!Open || active != e)
        {
            if (!hasBuilds)
                return false;
            float minY = Look.Y + browser.Bar, maxY = height - Look.SearchUp - 7;
            float h1 = Math.Clamp(maxY - minY, 132, 396);
            var before = c.Boxes.Count;
            BuildList(
                c,
                e,
                Math.Clamp(mx - Side, 5, 668 - Side),
                Math.Clamp(my - 22, minY, Math.Max(minY, maxY - h1)),
                Side,
                h1,
                actions);
            for (int i = before; i < c.Boxes.Count; i++)
                c.Boxes[i].Top = true;
            return true;
        }

        const int fixedHeight = 198;
        var top = Look.Y + browser.Bar;
        var space = height - top - Look.SearchUp - 9;
        var capacity = Math.Clamp((int)((space - fixedHeight) / Step), 1, Rows);
        var rows = menu.IsAmmo ? Math.Min(capacity, menu.Rounds.Count) : 0;
        if (selectedOnOpen >= 0)
        {
            first = selectedOnOpen - capacity / 2;
            selectedOnOpen = -1;
        }

        seenRows = capacity;
        first = Math.Clamp(first, 0, Math.Max(0, menu.Rounds.Count - capacity));
        bool longer = menu.Rounds.Count > capacity;
        int body = menu.IsAmmo ? fixedHeight + rows * Step : 174;
        int actionHeight = 4 + actions.Count * 30;
        float h = Math.Max(body, actionHeight);
        float x = Math.Clamp(mx - W, 5, 668 - W - Gap - Side);
        float y = Math.Clamp(my - 22, top, Math.Max(top, height - Look.SearchUp - 7 - h));
        float side = x + W + Gap;
        var start = c.Boxes.Count;
        c.Panel(x, y, W, body, 0x0B0E10, 1, Look.Line);
        c.Touch("menu fill", x, y, W, body, () => Finish());
        c.Add(Shape.Fill, x + 1, y + 1, W - 2, 38, Look.Side);
        var glyph = menu.IsAmmo ? "fill" : "amount";
        bool titleIcon = ControlStrip.Native(glyph);
        if (titleIcon)
            c.Icon(glyph, x + 6, y + 1, 32, 38, 21, Look.On);
        c.Words(menu.IsAmmo ? "LOAD AMMO" : "SET AMOUNT", x + (titleIcon ? 43 : 12), y + 1, 125, 38, 15, Look.Bright, 0, true);
        c.Words(e.Short, x + 168, y + 1, W - 215, 38, 15, Look.Text, 2);
        c.Icon("x", x + W - 37, y + 1, 36, 38, 17, Look.Text);
        c.Touch("menu close", x + W - 37, y + 1, 36, 38, () => browser.CloseMenu(), "Close");
        float sy = y + 43;
        const int left = 12;
        void Button(
            string id,
            string word,
            float dx,
            float by,
            float w,
            Action go,
            bool selected = false,
            string tip = null,
            string icon = null)
        {
            c.Panel(x + dx, by, w, 30, selected ? Look.On : Look.Button, 1, selected ? Look.On : Look.ButtonLine);
            if (icon == null)
                c.Words(word, x + dx + 2, by, w - 4, 30, 14, selected ? Look.Ink : Look.Bright, 1, selected);
            else
                c.Icon(icon, x + dx, by, w, 30, 17, selected ? Look.Ink : Look.Text);
            c.Touch("menu " + id, x + dx, by, w, 30, () =>
            {
                if (!Open)
                    return;
                go();
            }, tip);
        }

        if (menu.IsAmmo)
        {
            c.Words("ROUND", x + left, sy, 168, 25, 13, Look.Pale);
            if (ControlStrip.Native("damage"))
                c.Icon("damage", x + 228, sy, 21, 25, 16, Look.On);
            c.Words("DMG", x + 246, sy, 52, 25, 13, Look.Text);
            if (ControlStrip.Native("penetration"))
                c.Icon("penetration", x + 303, sy, 21, 25, 16, Look.On);
            c.Words("PEN", x + 324, sy, 64, 25, 13, Look.Text);
            sy += 26;
            for (int i = 0; i < rows && first + i < menu.Rounds.Count; i++)
            {
                var r = menu.Rounds[first + i];
                bool selected = (choice.Round ?? Default) == r.Id;
                float line = sy + i * Step;
                c.Panel(
                    x + 8,
                    line,
                    W - 16 - (longer ? 14 : 0),
                    Step - 2,
                    selected ? 0x302D20u : Look.Row,
                    1,
                    selected ? Look.Gold : Look.RowLine);
                var image = c.Add(Shape.Item, x + 13, line + 2, 42, 32, Look.Text);
                image.Text = "round";
                image.Id = r.Id;
                c.Words(r.Name, x + 62, line, 160, Step - 2, 16, selected ? Look.Gold : Look.Bright, 0, selected);
                c.Words(r.Damage.ToString(CultureInfo.InvariantCulture), x + 223, line, 72, Step - 2, 16, Look.Text, 1);
                c.Words(r.Penetration.ToString(CultureInfo.InvariantCulture), x + 302, line, 66, Step - 2, 16, Look.Text, 1);
                if (selected)
                    c.Icon("check", x + (longer ? 369 : 379), line, 34, Step - 2, 20, Look.Gold);
                c.Touch(
                    "menu round " + r.Id,
                    x + 8,
                    line,
                    W - 16 - (longer ? 14 : 0),
                    Step - 2,
                    () => Select(r.Id),
                    r.Name + "   /   " + r.Damage + " damage   /   " + r.Penetration + " penetration");
            }

            if (longer)
                c.Slider("menu rounds", x + W - 18, sy, 10, rows * Step - 2, rows, menu.Rounds.Count, first, RollTo);
            sy += rows * Step + 4;
            Button("empty", "EMPTY", left, sy, 80, () => Select(""), choice.Round == "");
            Button("default", "DEFAULT", 97, sy, 92, () => Save(default), false, "Use the default round and full capacity");
            sy += 38;
        }
        else
        {
            c.Words("Remaining " + menu.Unit, x + left, sy, W - 24, 33, 16, Look.Text);
            sy += 40;
        }

        var max = menu.Max.ToString(CultureInfo.InvariantCulture);
        Button("minus", "", left, sy, 32, () => Change(-1), false, "Subtract one", "minus");
        string word = Typing ? (digits.Length == 0 ? "_" : digits + "_") : Amount + " / " + max;
        Button("quantity", word, 47, sy, 109, () =>
        {
            digits = "";
            browser.Touch();
        }, Typing, "Type the exact amount, or use the wheel. Enter to apply");
        Button("plus", "", 159, sy, 32, () => Change(1), false, "Add one", "plus");
        foreach (var(pct, dx)in new[]
        {
            (25, 199),
            (50, 252),
            (75, 305)
        }

        )
        {
            int units = Math.Max(1, (int)((long)menu.Max * pct / 100));
            Button("pct" + pct, pct + "%", dx, sy, 50, () => SetQuantity(units));
        }

        Button("full", "FULL", 358, sy, 62, () => SetQuantity(menu.Max), Amount == menu.Max);
        sy += 39;
        Button("confirm", "USE", left, sy, W - 2 * left, () =>
        {
            Finish();
            browser.CloseMenu();
        }, true, menu.IsAmmo ? "Remember this load for compatible magazines and weapons" : "Remember this amount for this item");
        if (hasBuilds)
        {
            BuildList(c, e, side, y, Side, body, actions);
            for (int i = start; i < c.Boxes.Count; i++)
                c.Boxes[i].Top = true;
            return true;
        }

        c.Panel(side, y, Side, actionHeight, 0x0B0E10, 1, Look.Line);
        for (int i = 0; i < actions.Count; i++)
        {
            var a = actions[i];
            float line = y + 2 + i * 30;
            c.Icon(a.icon, side + 5, line, 26, 30, 17, Look.Text);
            c.Words(a.name, side + 36, line, Side - 39, 30, 15, Look.Text);
            c.Touch("menu shortcut " + i, side + 1, line, Side - 2, 30, () =>
            {
                if (!Open)
                    return;
                Finish();
                browser.CloseMenu();
                a.run();
            });
        }

        for (int i = start; i < c.Boxes.Count; i++)
            c.Boxes[i].Top = true;
        return true;
    }
}
