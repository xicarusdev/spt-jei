using System;
using System.Collections.Generic;

namespace XicarusJei;

// a line of a list that scrolls. H: how far down the next one begins, Tall: how much of it is drawn. It draws itself from 0 down
public sealed class Line
{
    public float H, Tall;
    public Action<Canvas> Draw;
}

// a list that goes on below its place. Only what is seen of it is drawn, a line once. Moving it draws nothing but the lines that
// come in
public sealed class Sheet
{
    const int Spare = 24; // so many lines above and below stay drawn
    readonly List<Line> lines;
    readonly float[] tops;
    readonly Canvas[] drawn;
    readonly Action<float> moved;
    readonly Action<Canvas> drew;
    int low, high = -1;
    public readonly float Y, H, Full;
    public float At { get; private set; }

    // at: where it was the last time, moved: told where it is now
    public Sheet(List<Line> lines, float y, float h, float at, Action<float> moved, Action<Canvas> drew)
    {
        this.lines = lines;
        this.moved = moved;
        this.drew = drew;
        Y = y;
        H = h;
        tops = new float[lines.Count];
        drawn = new Canvas[lines.Count];
        var top = 0f;
        for (var i = 0; i < lines.Count; i++)
        {
            tops[i] = top;
            Full = top + lines[i].Tall;
            top += lines[i].H;
        }

        To(at);
    }

    public int Count => lines.Count;
    public float Max => Math.Max(0, Full - H);

    public float Top(int i) => tops[i];
    // the lines that are seen, whole or in part. Last is before First when there are none
    public int First
    {
        get
        {
            int a = 0, b = Count;
            while (a < b)
            {
                var m = (a + b) / 2;
                if (tops[m] + lines[m].Tall > At)
                    b = m;
                else
                    a = m + 1;
            }

            return a;
        }
    }

    public int Last
    {
        get
        {
            int a = 0, b = Count;
            while (a < b)
            {
                var m = (a + b) / 2;
                if (tops[m] < At + H)
                    a = m + 1;
                else
                    b = m;
            }

            return a - 1;
        }
    }

    // false: it is there already
    public bool To(float at)
    {
        at = float.IsFinite(at) ? Math.Clamp((float)Math.Round(at), 0, Max) : 0;
        moved?.Invoke(at);
        if (at == At)
            return false;
        At = at;
        return true;
    }

    public Canvas Row(int i)
    {
        if (drawn[i] is { } there)
            return there;
        var canvas = new Canvas();
        lines[i].Draw(canvas);
        var tag = "#" + i;
        foreach (var z in canvas.Zones)
            z.Id += tag;
        drawn[i] = canvas;
        drew?.Invoke(canvas);
        if (high < low)
            low = high = i;
        else
        {
            low = Math.Min(low, i);
            high = Math.Max(high, i);
            while (low < i - Spare)
                drawn[low++] = null;
            while (high > i + Spare)
                drawn[high--] = null;
        }

        return canvas;
    }

    // what is under the pointer, only as far as it can be seen
    Zone last;
    (int, int, float) lastFor;
    public Zone Under(float x, float y)
    {
        if (y < Y || y >= Y + H)
            return null;
        var inside = y - Y + At;
        for (int i = First, n = Last; i <= n; i++)
        {
            var at = inside - tops[i];
            if (at < 0 || at >= lines[i].Tall)
                continue;
            var zones = Row(i).Zones;
            for (var k = zones.Count - 1; k >= 0; k--)
                if (zones[k].Has(x, at))
                {
                    if (last != null
                        && lastFor == (i, k, At)
                        && last.Id == zones[k].Id
                        && ReferenceEquals(last.Entry, zones[k].Entry))
                    {
                        last.Click = zones[k].Click;
                        return last;
                    }

                    var z = zones[k];
                    var top = Y - At + tops[i] + z.Y;
                    float a = Math.Max(Y, top), b = Math.Min(Y + H, top + z.H);
                    lastFor = (i, k, At);
                    return last = new Zone
                    {
                        Id = z.Id,
                        Tip = z.Tip,
                        Entry = z.Entry,
                        Click = z.Click,
                        Field = z.Field,
                        X = z.X,
                        Y = a,
                        W = z.W,
                        H = b - a
                    };
                }

            return null;
        }

        return null;
    }

    public bool Same(Sheet o)
    {
        if (o == null || Y != o.Y || H != o.H || Full != o.Full || At != o.At || Count != o.Count)
            return false;
        for (int i = First, n = Last; i <= n; i++)
            if (tops[i] != o.tops[i] || !Row(i).Same(o.Row(i)))
                return false;
        return true;
    }
}

// the bar beside a list. View of Full is seen, beginning at At. Lines, units or whatever the list counts in
public sealed class Bar
{
    public const float Least = 24;
    public float Y, H, View, Full, At;
    public Action<float> To;
    public float Max => Math.Max(0, Full - View);
    public float High => Full <= View ? H : Math.Max(Math.Min(Least, H), H * View / Full);
    public float Top => Max <= 0 ? Y : Y + (H - High) * Math.Clamp(At / Max, 0, 1);
}

// the pointer has the bar. On the handle: the list follows it. Beside it: a view at a time towards the pointer, again and again
// while it is held
public sealed class BarHold
{
    public const double Again = .06, First = .35;
    string id;
    float by;
    bool handle;
    double next;
    public bool On => id != null;

    public void Press(Zone z, float y, double now)
    {
        id = z.Id;
        var bar = z.Bar;
        handle = y >= bar.Top && y < bar.Top + bar.High;
        by = y - bar.Top;
        if (!handle)
        {
            Page(bar, y);
            next = now + First;
        }
    }

    // c: the page as it is now, the bar may be a new one
    public void Move(Canvas c, float y, double now)
    {
        Bar bar = null;
        foreach (var z in c.Zones)
            if (z.Id == id)
                bar = z.Bar;
        if (bar == null)
        {
            End();
            return;
        }

        if (handle)
        {
            var way = bar.H - bar.High;
            if (way > 0)
                bar.To((y - by - bar.Y) / way * bar.Max);
            return;
        }

        if (now < next)
            return;
        next = now + Again;
        Page(bar, y);
    }

    static void Page(Bar b, float y)
    {
        if (y < b.Top)
            b.To(Math.Max(0, b.At - b.View));
        else if (y >= b.Top + b.High)
            b.To(Math.Min(b.Max, b.At + b.View));
    }

    public void End() => id = null;
}
