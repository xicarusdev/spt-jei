using System;
using System.Collections.Generic;

namespace XicarusJei;

// what the game asks before it draws a bot
internal interface ISightWorld
{
    // it is still there. A raid takes it along when it ends
    bool Alive { get; }

    // true: a bot far away is only drawn when the baked data says so. False: always when the camera has it in view
    bool Baked { get; set; }

    // all bots of this moment, each with the number of its object
    IEnumerable<(long id, object bot)> Bots();
    bool Reads(object bot);
    void Write(object bot, bool baked);
}

// The baked data knows the places where somebody can stand. Inside a wall or outside of the map its answer is wrong, and bots
// that see and shoot
// are not drawn. So a flight uses the way the game has for maps without such data, and gives back what was there.
internal sealed class WalkSight
{
    ISightWorld world;
    bool before;
    int had, lost;
    // the object is kept too, so that its number is not used again while this counts
    readonly Dictionary<long, (object bot, bool baked)> old = new();
    internal bool Held => world != null;

    static string Name(bool baked) => baked ? "baked" : "camera";
    static int Count(ISightWorld w)
    {
        int n = 0;
        foreach (var(_, bot)in w.Bots())
            try
            {
                if (w.Reads(bot))
                    n++;
            }
            catch
            {
            }

        return n;
    }

    // throws when it does not work. Then everything is as before
    internal void Begin(ISightWorld now)
    {
        if (Held)
            throw new InvalidOperationException("The last flight has not given it back");
        old.Clear();
        lost = 0;
        before = now.Baked;
        foreach (var(id, bot)in now.Bots())
            old[id] = (bot, now.Reads(bot));
        had = Count(now);
        world = now;
        try
        {
            // the one for all first: a bot that comes from now on takes it from there
            if (before)
                now.Baked = false;
            foreach (var(bot, baked)in old.Values)
                if (baked)
                    now.Write(bot, false);
            if (now.Baked)
                throw new InvalidOperationException("It does not switch");
        }
        catch
        {
            try
            {
                Back();
            }
            catch
            {
            }

            throw;
        }
    }

    // The line for the log, or null without a flight. What does not work stays held for another try
    internal string End()
    {
        if (!Held)
            return null;
        if (!world.Alive)
        {
            Forget();
            return $"bot culling {Name(before)}, gone with the raid";
        }

        var during = world.Baked;
        var few = Count(world);
        int came = Back();
        var line = $"bot culling {Name(before)} > {Name(during)} > {Name(world.Baked)}, bots on baked data {had} > {few} > {Count(world)}, {came} new"
            + (lost > 0 ? $", {lost} not readable" : "");
        Forget();
        return line;
    }

    int Back()
    {
        // If somebody has switched it on meanwhile, it stays on.
        if (before && !world.Baked)
            world.Baked = true;
        bool rest = world.Baked;
        int came = 0;
        lost = 0;
        foreach (var(id, bot)in world.Bots())
        {
            // A bot that came during the flight gets what it would have got without one.
            bool known = old.TryGetValue(id, out var was), wanted = known ? was.baked : rest;
            if (!known)
                came++;
            try
            {
                if (wanted && !world.Reads(bot))
                    world.Write(bot, true);
            }
            catch
            {
                lost++;
            }
        }

        return came;
    }

    internal void Forget()
    {
        world = null;
        old.Clear();
    }
}
