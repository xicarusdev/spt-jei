using System;
using System.Collections.Generic;
using System.Linq;
using EFT.UI;
using UnityEngine;
using UnityEngine.UI;

namespace XicarusJei;

sealed class Reel
{
    sealed class Strip { internal RectTransform Root; internal Painter Under, Over; internal Views Items; internal Canvas Drawn; internal int Row = -1; internal float Y = float.NaN; }
    readonly RectTransform view, content; readonly RectMask2D cut; readonly List<Strip> strips = new(); Sheet sheet; float at = float.NaN; (float, float) place;
    internal Reel(Transform root) { view = Panel.Node("list", root); cut = view.gameObject.AddComponent<RectMask2D>(); content = Panel.Node("lines", view); }
    internal void Rest() { sheet = null; foreach (var s in strips) Off(s); }
    static void Off(Strip s) { if (s.Row < 0) return; s.Row = -1; s.Drawn = null; s.Under.Rest(); s.Over.Rest(); s.Items.Rest(); }
    internal void Take(Sheet now)
    {
        if (now == null) { Rest(); return; } sheet = now; if (place != (now.Y, now.H)) { place = (now.Y, now.H); Panel.Put(view, 0, now.Y, 669, now.H); } Move();
    }
    internal void Move() { if (sheet == null || at == sheet.At) return; at = sheet.At; content.anchoredPosition = new Vector2(0, at); }
    internal bool Next(NativeStrip surface, bool ahead)
    {
        if (sheet == null) return false; int a = sheet.First, b = sheet.Last; for (var i = a; i <= b; i++) if (Paint(i, a, b, surface)) return true;
        return ahead && (b + 1 < sheet.Count && Paint(b + 1, a, b, surface) || a > 0 && b >= a && Paint(a - 1, a, b, surface));
    }
    bool Paint(int row, int a, int b, NativeStrip surface)
    {
        var c = sheet.Row(row); Strip s = null, free = null; foreach (var o in strips) { if (o.Row == row) s = o; else if (o.Row < a - 1 || o.Row > b + 1) free = free == null || o.Row < 0 && free.Row >= 0 ? o : free; }
        if (s != null && (ReferenceEquals(s.Drawn, c) || s.Drawn != null && s.Y == sheet.Top(row) && s.Drawn.Same(c))) { s.Drawn = c; return false; }
        if ((s ??= free) == null) { var root = Panel.Node("line", content); s = new Strip { Root = root, Under = new Painter(root, "under"), Items = new Views(root) }; s.Over = new Painter(root, "over"); strips.Add(s); }
        s.Row = row; s.Drawn = c; var y = sheet.Top(row); if (s.Y != y) { s.Y = y; Panel.Put(s.Root, 0, y, 0, 0); }
        s.Under.Begin(); s.Over.Begin(); s.Items.Begin(); foreach (var box in c.Boxes) try { if (box.Shape == Shape.Item) s.Items.Want(box); else (box.Over ? s.Over : s.Under).Draw(box, surface); } catch (Exception e) { Runner.Trouble("box " + box.Shape + " " + box.Id + box.Text, e); }
        s.Under.End(); s.Over.End(); s.Items.Show(); return true;
    }
    internal void Show() { foreach (var s in strips) if (s.Row >= 0) s.Items.Show(); }
    internal IEnumerable<Box> Boxes => strips.Where(s => s.Row >= 0).SelectMany(s => s.Items.Boxes.Select(b => (s.Row, b))).OrderBy(x => x.Row).Select(x => x.b);
}

static class GameBar
{
    static Image track, handle; static float step;
    internal static float Step => step;
    internal static void Read(ScrollRect of)
    {
        track = handle = null; step = Look.Cell; if (of == null) return; if (of.scrollSensitivity is > 5 and < 500) step = of.scrollSensitivity;
        var bar = of.verticalScrollbar; if (bar != null) { track = bar.GetComponent<Image>(); handle = bar.handleRect != null ? bar.handleRect.GetComponent<Image>() : null; }
        Plugin.L.LogInfo($"the game's list: {step:0} a step, bar {(bar == null ? "none" : $"{bar.GetComponent<RectTransform>().rect.width:0.#} wide")}, pictures {(track != null ? 1 : 0) + (handle != null ? 1 : 0)}");
    }
    internal static bool Dress(Image p, string what)
    {
        var like = what switch { "handle" => handle, "track" or "edge" => track, _ => null }; if (like == null) return false;
        if (what == "edge" || !like.enabled) { p.color = new Color(0, 0, 0, 0); return true; }
        p.sprite = like.sprite; p.type = like.type; p.fillCenter = like.fillCenter; p.pixelsPerUnitMultiplier = like.pixelsPerUnitMultiplier; p.color = like.color; return true;
    }
}
