// Hides the game's own panels behind the browser and gives them back exactly as they were, whatever goes wrong.
using System;
using System.Collections.Generic;

namespace XicarusJei;

public readonly record struct Sight(float Alpha, bool Rays, bool Acts);
// one panel of the game
public interface ICovered
{ /* it still exists */
    bool There { get; }

    Sight Now { get; set; }
}

public sealed class Cover
{
    static readonly Sight hidden = new(0, false, false);
    // each of the three values by itself: what is not hidden any more was set by the game and counts, the others are as they
    // were before
    static Sight Back(Sight now, Sight before) => new(
        now.Alpha != hidden.Alpha ? now.Alpha : before.Alpha,
        now.Rays || before.Rays,
        now.Acts || before.Acts);
    readonly List<(ICovered panel, Sight before)> under = new();
    public bool On => under.Count > 0;

    // hides these. Again: only what is not hidden yet, the first values stay known
    public void Hide(IEnumerable<ICovered> panels)
    {
        foreach (var p in panels)
            if (p.There && !under.Exists(u => ReferenceEquals(u.panel, p)))
            {
                under.Add((p, p.Now));
                p.Now = hidden;
            }
    }

    // every frame: what the game has set in the meantime is what it gets back, each value by itself
    public void Hold()
    {
        for (var i = 0; i < under.Count; i++)
        {
            var p = under[i].panel;
            if (!p.There)
                continue;
            var now = p.Now;
            if (now == hidden)
                continue;
            under[i] = (p, Back(now, under[i].before));
            p.Now = hidden;
        }
    }

    // gives all back. Can run any number of times; one that fails does not keep the others
    public void Free(Action<string, Exception> trouble = null)
    {
        for (var i = under.Count - 1; i >= 0; i--)
        {
            var(covered, before) = under[i];
            under.RemoveAt(i);
            try
            {
                if (!covered.There)
                    continue;
                var now = covered.Now;
                var back = Back(now, before);
                if (back != now)
                    covered.Now = back;
            }
            catch (Exception error)
            {
                trouble?.Invoke("give back", error);
            }
        }
    }
}

// keeps one value of the game as it was while the browser is in front, whoever changes it
public sealed class Held<T>
{
    readonly Func<T> get;
    readonly Action<T> set;
    T kept;
    bool on;
    public Held(Func<T> get, Action<T> set)
    {
        this.get = get;
        this.set = set;
    }

    public void Keep()
    {
        if (!on)
        {
            kept = get();
            on = true;
        }
        else if (!EqualityComparer<T>.Default.Equals(get(), kept))
            set(kept);
    }

    public void Stop() => on = false;
}

// steps that all have to be tried, in this order
public static class Tidy
{
    public static void All(Action<string, Exception> trouble, params (string what, Action step)[] steps)
    {
        foreach (var(what, step)in steps)
            try
            {
                step();
            }
            catch (Exception error)
            {
                try
                {
                    trouble?.Invoke(what, error);
                }
                catch
                {
                }
            }
    }
}

// counts what goes wrong for every job by itself: too often in a short time and this one job rests for a while, the others go on
public sealed class Faults
{
    public const int Many = 5;
    public const double Within = 10, Rest = 10;
    readonly Dictionary<string, Queue<double>> times = new();
    readonly Dictionary<string, double> until = new();
    public bool Rests(string job, double now) => until.TryGetValue(job, out var u) && now < u;
    // true: that was one too many, the job rests now
    public bool Fault(string job, double now)
    {
        if (!times.TryGetValue(job, out var q))
            times[job] = q = new();
        q.Enqueue(now);
        while (q.Peek() < now - Within)
            q.Dequeue();
        if (q.Count < Many)
            return false;
        q.Clear();
        until[job] = now + Rest;
        return true;
    }
}
