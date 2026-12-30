using System;

namespace XicarusJei;

internal static class TrashRules
{
    internal static string Refuses(bool own, bool quest, bool locked, bool place) =>
        !own ? "Only your own items" : quest ? "Quest items stay" : place ? "This cannot be deleted" : locked ? "Unlock it first" : null;
    internal static bool Asks(bool gun, int inside) => gun || inside > 0;
    internal static string Inside(int n) => n == 1 ? "1 item in it" : n + " items in it";
}

internal sealed class HandsFree
{
    internal enum Step { Wait, Ask, Forward, Renew, Free, Stuck }
    internal const double First = 1.5, Again = .5, New = 4, End = 7;
    bool asked, renewed; double next = First;
    internal Step Next(bool held, double t)
    {
        if (!held) return Step.Free;
        if (!asked) { asked = true; return Step.Ask; }
        if (t >= End) return Step.Stuck;
        if (t >= New && !renewed) { renewed = true; return Step.Renew; }
        if (renewed || t < next) return Step.Wait;
        next = t + Again; return Step.Forward;
    }
}
