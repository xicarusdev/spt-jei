using System;
using System.Collections.Generic;

namespace XicarusJei;

public sealed class Line { public float H, Tall; public Action<Canvas> Draw; }

public sealed class Sheet
{
    const int Spare = 24;
    readonly List<Line> lines; readonly float[] tops; readonly Canvas[] drawn; readonly Action<float> moved; readonly Action<Canvas> drew; int low, high = -1;
    public readonly float Y, H, Full; public float At { get; private set; }
    public Sheet(List<Line> lines, float y, float h, float at, Action<float> moved, Action<Canvas> drew)
    {
        this.lines = lines; this.moved = moved; this.drew = drew; Y = y; H = h; tops = new float[lines.Count]; drawn = new Canvas[lines.Count];
        var top = 0f; for (var i = 0; i < lines.Count; i++) { tops[i] = top; Full = top + lines[i].Tall; top += lines[i].H; } To(at);
    }
    public int Count => lines.Count;
    public float Max => Math.Max(0, Full - H);
    public float Top(int i) => tops[i];
    public int First { get { int a = 0, b = Count; while (a < b) { var m = (a + b) / 2; if (tops[m] + lines[m].Tall > At) b = m; else a = m + 1; } return a; } }
    public int Last { get { int a = 0, b = Count; while (a < b) { var m = (a + b) / 2; if (tops[m] < At + H) a = m + 1; else b = m; } return a - 1; } }
    public bool To(float at) { at = float.IsFinite(at) ? Math.Clamp((float)Math.Round(at), 0, Max) : 0; moved?.Invoke(at); if (at == At) return false; At = at; return true; }
    public Canvas Row(int i)
    {
        if (drawn[i] is { } there) return there; var c = new Canvas(); lines[i].Draw(c); var tag = "#" + i; foreach (var z in c.Zones) z.Id += tag; drawn[i] = c; drew?.Invoke(c);
        if (high < low) low = high = i; else { low = Math.Min(low, i); high = Math.Max(high, i); while (low < i - Spare) drawn[low++] = null; while (high > i + Spare) drawn[high--] = null; } return c;
    }
    Zone last; (int, int, float) lastFor;
    public Zone Under(float x, float y)
    {
        if (y < Y || y >= Y + H) return null; var inside = y - Y + At; for (int i = First, n = Last; i <= n; i++)
        {
            var at = inside - tops[i]; if (at < 0 || at >= lines[i].Tall) continue; var zones = Row(i).Zones;
            for (var k = zones.Count - 1; k >= 0; k--) if (zones[k].Has(x, at))
            {
                if (last != null && lastFor == (i, k, At) && last.Id == zones[k].Id && ReferenceEquals(last.Entry, zones[k].Entry)) { last.Click = zones[k].Click; return last; } var z = zones[k]; var top = Y - At + tops[i] + z.Y; float a = Math.Max(Y, top), b = Math.Min(Y + H, top + z.H);
                lastFor = (i, k, At); return last = new Zone { Id = z.Id, Tip = z.Tip, Entry = z.Entry, Click = z.Click, Field = z.Field, X = z.X, Y = a, W = z.W, H = b - a };
            }
            return null;
        }
        return null;
    }
    public bool Same(Sheet o)
    {
        if (o == null || Y != o.Y || H != o.H || Full != o.Full || At != o.At || Count != o.Count) return false; for (int i = First, n = Last; i <= n; i++) if (tops[i] != o.tops[i] || !Row(i).Same(o.Row(i))) return false; return true;
    }
}

public sealed class Bar
{
    public const float Least = 24;
    public float Y, H, View, Full, At; public Action<float> To;
    public float Max => Math.Max(0, Full - View);
    public float High => Full <= View ? H : Math.Max(Math.Min(Least, H), H * View / Full);
    public float Top => Max <= 0 ? Y : Y + (H - High) * Math.Clamp(At / Max, 0, 1);
}

public sealed class BarHold
{
    public const double Again = .06, First = .35; string id; float by; bool handle; double next;
    public bool On => id != null;
    public void Press(Zone z, float y, double now) { id = z.Id; var b = z.Bar; handle = y >= b.Top && y < b.Top + b.High; by = y - b.Top; if (!handle) { Page(b, y); next = now + First; } }
    public void Move(Canvas c, float y, double now)
    {
        Bar b = null; foreach (var z in c.Zones) if (z.Id == id) b = z.Bar; if (b == null) { End(); return; }
        if (handle) { var way = b.H - b.High; if (way > 0) b.To((y - by - b.Y) / way * b.Max); return; }
        if (now < next) return; next = now + Again; Page(b, y);
    }
    static void Page(Bar b, float y) { if (y < b.Top) b.To(Math.Max(0, b.At - b.View)); else if (y >= b.Top + b.High) b.To(Math.Min(b.Max, b.At + b.View)); }
    public void End() => id = null;
}
