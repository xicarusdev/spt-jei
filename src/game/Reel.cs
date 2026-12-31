using System;
using System.Collections.Generic;
using System.Linq;
using EFT.UI;
using UnityEngine;
using UnityEngine.UI;

namespace XicarusJei;

// the lines of a list that scrolls. Each has its own node and is used again for the line that comes in on the other side, so a
// step of the
// wheel moves one node and paints one line
sealed class Reel
{
    sealed class Strip
    {
        internal RectTransform Root;
        internal Painter Under, Over;
        internal Views Items;
        internal Canvas Drawn;
        internal int Row = -1;
        internal float Y = float.NaN;
    }

    readonly RectTransform view, content;
    readonly RectMask2D cut;
    readonly List<Strip> strips = new();
    Sheet sheet;
    float at = float.NaN;
    (float, float) place;
    internal Reel(Transform root)
    {
        view = Panel.Node("list", root);
        cut = view.gameObject.AddComponent<RectMask2D>();
        content = Panel.Node("lines", view);
    }

    internal void Rest()
    {
        sheet = null;
        foreach (var strip in strips)
            Off(strip);
    }

    static void Off(Strip s)
    {
        if (s.Row < 0)
            return;
        s.Row = -1;
        s.Drawn = null;
        s.Under.Rest();
        s.Over.Rest();
        s.Items.Rest();
    }

    // the list of the page that is there now. Null: it has none
    internal void Take(Sheet now)
    {
        if (now == null)
        {
            Rest();
            return;
        }

        sheet = now;
        if (place != (now.Y, now.H))
        {
            place = (now.Y, now.H);
            Panel.Put(view, 0, now.Y, 669, now.H);
        }

        Move();
    }

    internal void Move()
    {
        if (sheet == null || at == sheet.At)
            return;
        at = sheet.At;
        content.anchoredPosition = new Vector2(0, at);
    }

    // paints one line that is missing or another one by now. First what is seen, then one more above and below. False: all are
    // there
    internal bool Next(NativeStrip surface, bool ahead)
    {
        if (sheet == null)
            return false;
        int a = sheet.First, b = sheet.Last;
        for (var i = a; i <= b; i++)
            if (Paint(i, a, b, surface))
                return true;
        return ahead && (b + 1 < sheet.Count && Paint(b + 1, a, b, surface) || a > 0 && b >= a && Paint(a - 1, a, b, surface));
    }

    bool Paint(int row, int a, int b, NativeStrip surface)
    {
        var canvas = sheet.Row(row);
        Strip strip = null, free = null;
        foreach (var stripO in strips)
        {
            if (stripO.Row == row)
                strip = stripO;
            else if (stripO.Row < a - 1 || stripO.Row > b + 1)
                free = free == null || stripO.Row < 0 && free.Row >= 0 ? stripO : free;
        }

        if (strip != null
            && (ReferenceEquals(strip.Drawn, canvas)
                || strip.Drawn != null && strip.Y == sheet.Top(row) && strip.Drawn.Same(canvas)))
        {
            strip.Drawn = canvas;
            return false;
        }

        if ((strip ??= free) == null)
        {
            var root = Panel.Node("line", content);
            strip = new Strip
            {
                Root = root,
                Under = new Painter(root, "under"),
                Items = new Views(root)
            };
            strip.Over = new Painter(root, "over");
            strips.Add(strip);
        }

        strip.Row = row;
        strip.Drawn = canvas;
        var y = sheet.Top(row);
        if (strip.Y != y)
        {
            strip.Y = y;
            Panel.Put(strip.Root, 0, y, 0, 0);
        }

        strip.Under.Begin();
        strip.Over.Begin();
        strip.Items.Begin();
        foreach (var box in canvas.Boxes)
            try
            {
                if (box.Shape == Shape.Item)
                    strip.Items.Want(box);
                else
                    (box.Over ? strip.Over : strip.Under).Draw(box, surface);
            }
            catch (Exception error)
            {
                Runner.Trouble("box " + box.Shape + " " + box.Id + box.Text, error);
            }

        strip.Under.End();
        strip.Over.End();
        strip.Items.Show();
        return true;
    }

    // pictures have come
    internal void Show()
    {
        foreach (var strip in strips)
            if (strip.Row >= 0)
                strip.Items.Show();
    }

    internal IEnumerable<Box> Boxes
        => strips.Where(s => s.Row >= 0)
            .SelectMany(s => s.Items.Boxes.Select(b => (s.Row, b)))
            .OrderBy(x => x.Row)
            .Select(x => x.b);
}

// the bar of the game's own lists: its two pictures and how far a step of the wheel goes there. Read from the stash once a panel
static class GameBar
{
    static Image track, handle;
    static float step;
    internal static float Step => step;

    internal static void Read(ScrollRect of)
    {
        track = handle = null;
        step = Look.Cell;
        if (of == null)
            return;
        if (of.scrollSensitivity is> 5 and < 500)
            step = of.scrollSensitivity;
        var bar = of.verticalScrollbar;
        if (bar != null)
        {
            track = bar.GetComponent<Image>();
            handle = bar.handleRect != null ? bar.handleRect.GetComponent<Image>() : null;
        }

        Plugin.L.LogInfo($"the game's list: {step:0} a step, bar {(bar == null ? "none" : $"{bar.GetComponent<RectTransform>().rect.width:0.#} wide")}, pictures {(track != null ? 1 : 0) + (handle != null ? 1 : 0)}");
    }

    // true: the picture has the game's look now. Its size stays that of the box
    internal static bool Dress(Image p, string what)
    {
        var like = what switch
        {
            "handle" => handle,
            "track" or "edge" => track,
            _ => null
        };
        if (like == null)
            return false;
        if (what == "edge" || !like.enabled)
        {
            p.color = new Color(0, 0, 0, 0);
            return true;
        }

        p.sprite = like.sprite;
        p.type = like.type;
        p.fillCenter = like.fillCenter;
        p.pixelsPerUnitMultiplier = like.pixelsPerUnitMultiplier;
        p.color = like.color;
        return true;
    }
}
