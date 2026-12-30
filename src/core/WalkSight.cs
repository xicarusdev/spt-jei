using System;
using System.Collections.Generic;

namespace XicarusJei;

internal interface ISightWorld
{
    bool Alive { get; }
    bool Baked { get; set; }
    IEnumerable<(long id, object bot)> Bots();
    bool Reads(object bot);
    void Write(object bot, bool baked);
}

internal sealed class WalkSight
{
    ISightWorld world;
    bool before;
    int had, lost;
    readonly Dictionary<long, (object bot, bool baked)> old = new();
    internal bool Held => world != null;
    static string Name(bool baked) => baked ? "baked" : "camera";
    static int Count(ISightWorld w) { int n = 0; foreach (var (_, bot) in w.Bots()) try { if (w.Reads(bot)) n++; } catch { } return n; }

    internal void Begin(ISightWorld now)
    {
        if (Held) throw new InvalidOperationException("The last flight has not given it back");
        old.Clear(); lost = 0;
        before = now.Baked;
        foreach (var (id, bot) in now.Bots()) old[id] = (bot, now.Reads(bot));
        had = Count(now);
        world = now;
        try
        {
            if (before) now.Baked = false;
            foreach (var (bot, baked) in old.Values) if (baked) now.Write(bot, false);
            if (now.Baked) throw new InvalidOperationException("It does not switch");
        }
        catch
        {
            try { Back(); } catch { }
            throw;
        }
    }
    internal string End()
    {
        if (!Held) return null;
        if (!world.Alive) { Forget(); return $"bot culling {Name(before)}, gone with the raid"; }
        var during = world.Baked; var few = Count(world);
        int came = Back();
        var line = $"bot culling {Name(before)} > {Name(during)} > {Name(world.Baked)}, bots on baked data {had} > {few} > {Count(world)}, {came} new" + (lost > 0 ? $", {lost} not readable" : "");
        Forget();
        return line;
    }
    int Back()
    {
        if (before && !world.Baked) world.Baked = true;
        bool rest = world.Baked;
        int came = 0; lost = 0;
        foreach (var (id, bot) in world.Bots())
        {
            bool known = old.TryGetValue(id, out var was), wanted = known ? was.baked : rest;
            if (!known) came++;
            try { if (wanted && !world.Reads(bot)) world.Write(bot, true); }
            catch { lost++; }
        }
        return came;
    }
    internal void Forget() { world = null; old.Clear(); }
}
