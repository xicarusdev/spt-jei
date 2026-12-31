using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;

namespace XicarusJei;

// one job in small steps, over as many frames as it needs. A step says how much it has made that was not there before
internal sealed class Slices
{
    IEnumerator<int> run;
    public bool Busy => run != null;
    public int Frames { get; private set; }

    // a job that is not finished yet is dropped, the new one begins at its first step
    public void Begin(IEnumerator<int> steps)
    {
        run = steps;
        Frames = 0;
    }

    public void Drop() => run = null;
    // left: is there time, most: so much may be made at once. At least one step is done. True: finished
    public bool Step(Func<bool> left, int most)
    {
        if (run == null)
            return true;
        Frames++;
        var made = 0;
        var now = run;
        try
        {
            while (now.MoveNext())
            {
                if (run != now)
                    return run == null;
                made += now.Current;
                if (made >= most || !left())
                    return false;
            }
        }
        catch
        {
            if (run == now)
                run = null;
            throw;
        }

        if (run == now)
            run = null;
        return run == null;
    }
}

// the first call of a method makes the runtime translate it, together about 10 ms for the first page. Done beside the game,
// right after the start
internal static class Ahead
{
    static readonly Type[] mine =
    {
        typeof(Browser),
        typeof(Canvas),
        typeof(ControlStrip),
        typeof(ControlFaces),
        typeof(Catalog),
        typeof(Items),
        typeof(Text),
        typeof(Favorites),
        typeof(Pages),
        typeof(Links),
        typeof(BuildIndex),
        typeof(KeyWords)
    };
    internal static int Run()
    {
        var n = 0;
        const BindingFlags all = BindingFlags.DeclaredOnly
            | BindingFlags.Public
            | BindingFlags.NonPublic
            | BindingFlags.Static
            | BindingFlags.Instance;
        foreach (var typeValue in mine)
            foreach (var methodBase in typeValue.GetMethods(all).Cast<MethodBase>().Concat(typeValue.GetConstructors(all)))
                if (!methodBase.IsAbstract && !methodBase.ContainsGenericParameters)
                    try
                    {
                        RuntimeHelpers.PrepareMethod(methodBase.MethodHandle);
                        n++;
                    }
                    catch
                    {
                    } // then at its first call, as ever

        return n;
    }

    // the same for classes that work with the game, on the game's own thread: one method in a step
    internal static IEnumerator<int> Steps(params Type[] types)
    {
        const BindingFlags all = BindingFlags.DeclaredOnly
            | BindingFlags.Public
            | BindingFlags.NonPublic
            | BindingFlags.Static
            | BindingFlags.Instance;
        foreach (var t in types)
            foreach (var m in t.GetMethods(all))
                if (!m.IsAbstract && !m.ContainsGenericParameters)
                {
                    try
                    {
                        RuntimeHelpers.PrepareMethod(m.MethodHandle);
                    }
                    catch
                    {
                    }

                    yield return 0;
                }
    }

    internal static void Start() => new Thread(() => Run())
    {
        IsBackground = true,
        Priority = ThreadPriority.BelowNormal,
        Name = "JEI start"
    }.Start();
}

// where the time of a long frame went. Off: one question, nothing else
internal sealed class Meter
{
    internal const double Long = 20, Own = 6; // a frame, and what JEI may take of one
    readonly Func<double> clock;
    readonly List<(int frame, string what, double ms)> parts = new();
    double late;
    int collected;
    internal bool On { get; set; }

    internal Meter(Func<double> clock) => this.clock = clock; // ms
    internal double Now => On ? clock() : 0;

    internal void Add(int frame, string what, double since)
    {
        if (!On)
            return;
        var ms = clock() - since;
        if (ms >= .2 && parts.Count < 200)
            parts.Add((frame, what, ms));
    }

    // the scripts of this frame are through, what follows is the layout, the letters and the graphics card
    internal void Late()
    {
        if (On)
            late = clock();
    }

    // at the beginning of a frame: what there is to say about the one before, or null
    internal string Begin(int frame, double ms, int collections)
    {
        if (!On)
        {
            if (parts.Count > 0)
                parts.Clear();
            late = 0;
            return null;
        }

        var entries = parts.Where(p => p.frame < frame).ToList();
        parts.RemoveAll(p => p.frame < frame);
        var after = late > 0 ? clock() - late : 0;
        late = 0;
        var gc = collections - collected;
        collected = collections;
        // "panel/paint" is a part of "panel", so it does not count again
        var sum = entries.Where(p => !p.what.Contains('/')).Sum(p => p.ms);
        if (ms < Long && sum <= Own)
            return null;
        var own = string.Join(
            ", ",
            entries.GroupBy(p => p.what)
                .Select(g => (what: g.Key, ms: g.Sum(p => p.ms)))
                .OrderByDescending(p => p.ms)
                .Select(p => FormattableString.Invariant($"{p.what} {p.ms:0.0}")));
        return FormattableString.Invariant($"frame {ms:0} ms. JEI {sum:0.0}: {(own.Length > 0 ? own : "nothing")}. After the scripts {after:0}{(gc > 0 ? $", {gc} collections" : "")}");
    }
}

// the switch between stash and JEI: in the game's own row, right of its tabs and only as wide as its word. When a long sum of
// money leaves too little, the game's tabs give up what is empty in them.
// Only where that row is missing it is under the grid, right of the quick slots
internal static class SwitchPlace
{
    internal const float X = 180, Gap = 3, Width = 120, Height = 20, Apart = 5, Money = 8, Icon = 28, Word = 26, End = 4;
    // how wide the game's tabs may be so that own fits between them and what comes next. full: as the game has them, words: what
    // they need for icon and word.
    // First the empty part goes, the same share from each, then the words from the last tab on
    internal static float[] Tabs(float[] full, float[] words, float own, float free)
    {
        var w = (float[])full.Clone();
        var over = -free;
        foreach (var f in full)
            over += f + Apart;
        over += own + Money;
        if (!(over > 0))
            return w;
        float spare = 0;
        for (var i = 0; i < w.Length; i++)
            spare += Math.Max(0, full[i] - words[i]);
        var part = spare > 0 ? Math.Min(1, over / spare) : 0;
        for (var i = 0; i < w.Length; i++)
            w[i] -= Math.Max(0, full[i] - words[i]) * part;
        over -= spare;
        for (var i = w.Length - 1; i >= 0 && over > .01f; i--)
            if (w[i] > Icon)
            {
                over -= w[i] - Icon;
                w[i] = Icon;
            }

        return w;
    }

    internal static (float x, float y) At(float panelHeight) => (X, (panelHeight > 1 ? panelHeight : 873) + Gap);
}
