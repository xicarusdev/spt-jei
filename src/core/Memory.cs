using System;

namespace XicarusJei;

internal sealed class Memory
{
    internal const long Floor = 2048, InRaid = 1024;
    internal const long Back = 384;
    internal const int Sweep = 400;
    internal const double Settle = 60, Ready = 10;
    internal static long Growth(long total) => Math.Clamp(total / 8, 1024, 4096);

    internal bool Low { get; private set; }
    internal bool Full { get; private set; }
    long first; double settled; int place; bool wish, begun;

    internal bool Look(double now, long total, long free, long set, bool raid, bool hideout, bool idle, int drawn, bool finished)
    {
        var here = raid ? 2 : hideout ? 1 : 0; if (here != place) { place = here; settled = now + Settle; }
        if (idle && !begun) { begun = true; settled = now + Ready; }
        if (raid || !begun || now < settled) first = 0; else if (first == 0) first = set;
        var low = free - (Low ? Back : 0) < (raid ? InRaid : Floor); var full = first > 0 && set - first + (Full ? Back : 0) > Growth(total);
        if ((low && !Low || full && !Full) && !raid) wish = true; Low = low; Full = full;
        if (raid || !idle || !(wish || drawn > 0 && (finished || drawn >= Sweep))) return false;
        wish = false; return true;
    }
}
