using System;
using System.Collections.Generic;

namespace XicarusJei;

public enum Shape { Fill, Frame, Text, Icon, Item, Face, Area }

public sealed class Box
{
    public Shape Shape; public float X, Y, W, H, Size; public uint Color = 0xFFFFFF; public float Alpha = 1f;
    public int Align;
    public string Text;
    public string Id;
    public bool Bold, Wrap;
    public bool Edge;
    public bool Over, Top;
    public bool Same(Box o) => o != null && Shape == o.Shape && X == o.X && Y == o.Y && W == o.W && H == o.H && Size == o.Size && Color == o.Color && Alpha == o.Alpha && Align == o.Align
        && Bold == o.Bold && Wrap == o.Wrap && Edge == o.Edge && Over == o.Over && Top == o.Top && Text == o.Text && Id == o.Id;
}
public sealed class Zone
{
    public float X, Y, W, H; public string Id, Tip; public Entry Entry; public Action Click; public bool Field; public Bar Bar;
    public bool Same(Zone o) => X == o.X && Y == o.Y && W == o.W && H == o.H && Id == o.Id && Tip == o.Tip && ReferenceEquals(Entry, o.Entry) && Field == o.Field && (Click == null) == (o.Click == null);
    public bool Has(float x, float y) => x >= X && y >= Y && x < X + W && y < Y + H;
}
public sealed class Canvas
{
    public readonly List<Box> Boxes = new(); public readonly List<Zone> Zones = new(); public Sheet List;
    public void Clear() { Boxes.Clear(); Zones.Clear(); List = null; }
    public Box Add(Shape shape, float x, float y, float w, float h, uint color = 0xFFFFFF, float alpha = 1f) { var b = new Box { Shape = shape, X = x, Y = y, W = w, H = h, Color = color, Alpha = alpha }; Boxes.Add(b); return b; }
    public void Panel(float x, float y, float w, float h, uint color, float alpha, uint line) { if (alpha > 0) Add(Shape.Fill, x, y, w, h, color, alpha); Add(Shape.Frame, x, y, w, h, line); }
    public Box Words(string s, float x, float y, float w, float h, float size, uint color, int align = 0, bool bold = false) { var b = Add(Shape.Text, x, y, w, h, color); b.Text = s ?? ""; b.Size = size; b.Align = align; b.Bold = bold; return b; }
    public Box Icon(string name, float x, float y, float w, float h, float size, uint color) { var b = Add(Shape.Icon, x + (w - size) / 2, y + (h - size) / 2, size, size, color); b.Text = name; return b; }
    public Zone Touch(string id, float x, float y, float w, float h, Action click, string tip = null, Entry entry = null) { var z = new Zone { Id = id, X = x, Y = y, W = w, H = h, Click = click, Tip = tip, Entry = entry }; Zones.Add(z); return z; }
    public void Places(Canvas o) { Zones.Clear(); Zones.AddRange(o.Zones); List = o.List; }
    public bool Same(Canvas o)
    {
        if (Boxes.Count != o.Boxes.Count || Zones.Count != o.Zones.Count || (List == null) != (o.List == null)) return false; for (var i = 0; i < Boxes.Count; i++) if (!Boxes[i].Same(o.Boxes[i])) return false;
        for (var i = 0; i < Zones.Count; i++) if (!Zones[i].Same(o.Zones[i])) return false; return List == null || List.Same(o.List);
    }
    public Zone At(float x, float y) { for (var i = Zones.Count - 1; i >= 0; i--) if (Zones[i].Has(x, y)) return Zones[i]; return List?.Under(x, y); }
    public void Slider(string id, float x, float y, float w, float h, float view, float full, float at, Action<float> to)
    {
        var b = new Bar { Y = y + 2, H = h - 4, View = view, Full = full, At = at, To = to }; Add(Shape.Fill, x, y, w, h, 0).Id = "track"; Add(Shape.Frame, x, y, w, h, 0x1B2023).Id = "edge";
        Add(Shape.Fill, x + 1, b.Top, w - 2, b.High, 0xB6C1C7).Id = "handle"; if (id != null && b.Max > 0) Touch(id, x - 2, y, w + 3, h, null).Bar = b;
    }
}

public static class Look
{
    public const float Cell = 63f, X = 37f, Y = 4f, Width = 631f, Column = 36f, Tab = 20f, Up = -18f; public const int Across = 10;
    public const float Below = 117f, FavoritesUp = 105f, SearchUp = 34f;
    public const uint Text = 0xC5CDD0, Bright = 0xE6EBEC, Pale = 0x7C868A, Off = 0x3A4448, Line = 0x585E61, Grid = 0x282B2D, Ground = 0x141617,
        On = 0xB8C5CB, Ink = 0x101416, Gold = 0xC8B568, Row = 0x15191B, RowLine = 0x2B3134, Side = 0x20272B, Button = 0x1D2427, ButtonLine = 0x4B5459, Lock = 0x7D2B22;
}
