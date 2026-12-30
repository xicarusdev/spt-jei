using System;
using System.Collections.Generic;

namespace XicarusJei;

public readonly record struct Sight(float Alpha, bool Rays, bool Acts);
public interface ICovered {  bool There { get; } Sight Now { get; set; } }

public sealed class Cover
{
    static readonly Sight hidden = new(0, false, false);
    static Sight Back(Sight now, Sight before) => new(now.Alpha != hidden.Alpha ? now.Alpha : before.Alpha, now.Rays || before.Rays, now.Acts || before.Acts);
    readonly List<(ICovered panel, Sight before)> under = new();
    public bool On => under.Count > 0;

    public void Hide(IEnumerable<ICovered> panels)
    {
        foreach (var p in panels) if (p.There && !under.Exists(u => ReferenceEquals(u.panel, p))) { under.Add((p, p.Now)); p.Now = hidden; }
    }
    public void Hold()
    {
        for (var i = 0; i < under.Count; i++) { var p = under[i].panel; if (!p.There) continue; var now = p.Now; if (now == hidden) continue; under[i] = (p, Back(now, under[i].before)); p.Now = hidden; }
    }
    public void Free(Action<string, Exception> trouble = null)
    {
        for (var i = under.Count - 1; i >= 0; i--)
        {
            var (p, before) = under[i]; under.RemoveAt(i);
            try { if (!p.There) continue; var now = p.Now; var back = Back(now, before); if (back != now) p.Now = back; } catch (Exception e) { trouble?.Invoke("give back", e); }
        }
    }
}

public sealed class Held<T>
{
    readonly Func<T> get; readonly Action<T> set; T kept; bool on; public Held(Func<T> get, Action<T> set) { this.get = get; this.set = set; }
    public void Keep() { if (!on) { kept = get(); on = true; } else if (!EqualityComparer<T>.Default.Equals(get(), kept)) set(kept); }
    public void Stop() => on = false;
}

public static class Tidy
{
    public static void All(Action<string, Exception> trouble, params (string what, Action step)[] steps)
    {
        foreach (var (what, step) in steps) try { step(); } catch (Exception e) { try { trouble?.Invoke(what, e); } catch { } }
    }
}

public sealed class Faults
{
    public const int Many = 5; public const double Within = 10, Rest = 10;
    readonly Dictionary<string, Queue<double>> times = new(); readonly Dictionary<string, double> until = new();
    public bool Rests(string job, double now) => until.TryGetValue(job, out var u) && now < u;
    public bool Fault(string job, double now)
    {
        if (!times.TryGetValue(job, out var q)) times[job] = q = new(); q.Enqueue(now); while (q.Peek() < now - Within) q.Dequeue();
        if (q.Count < Many) return false; q.Clear(); until[job] = now + Rest; return true;
    }
}
