using System;

namespace XicarusJei;

// how much memory drawing pictures may use, and when what is left of it is cleaned up. In MB
internal sealed class Memory
{
    // in the menu: never below this, what is left belongs to Windows and the game
    internal const long Floor = 2048, InRaid = 1024;
    // a pause ends only with this much more than it began, else it would flicker
    internal const long Back = 384;
    // models that were only drawn stay in memory until the game cleans up, and that stops everything for a moment. So only in
    // the main menu with nothing open, after so many or at the end
    internal const int Sweep = 400;
    // after a change between menu, hideout and raid the game loads or cleans up for a while, that is not from the pictures
    internal const double Settle = 60, Ready = 10;
    // pictures may let the game grow by an eighth of what is built in: 2 GB of 16, 4 GB of 32 and more
    internal static long Growth(long total) => Math.Clamp(total / 8, 1024, 4096);

    // too little is free: nothing is drawn. Grown too far: only what somebody is looking at
    internal bool Low { get; private set; }
    internal bool Full { get; private set; }

    long first;
    double settled;
    int place;
    bool wish, begun;

    // set: what the game has now. raid: only what is free counts, the game grows by itself there
    // idle: the main menu with no window open. True: clean up now
    internal bool Look(double now, long total, long free, long set, bool raid, bool hideout, bool idle, int drawn, bool finished)
    {
        var here = raid ? 2 : hideout ? 1 : 0;
        if (here != place)
        {
            place = here;
            settled = now + Settle;
        }

        // until the main menu was there once the game itself is loading
        if (idle && !begun)
        {
            begun = true;
            settled = now + Ready;
        }

        if (raid || !begun || now < settled)
            first = 0;
        else if (first == 0)
            first = set;
        var low = free - (Low ? Back : 0) < (raid ? InRaid : Floor);
        var full = first > 0 && set - first + (Full ? Back : 0) > Growth(total);
        // short of memory: cleaned up at the next chance, once for each time it becomes short
        if ((low && !Low || full && !Full) && !raid)
            wish = true;
        Low = low;
        Full = full;
        if (raid || !idle || !(wish || drawn > 0 && (finished || drawn >= Sweep)))
            return false;
        wish = false;
        return true;
    }
}
