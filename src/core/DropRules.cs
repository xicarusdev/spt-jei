using System;

namespace XicarusJei;

// Exact identity at mouse-up. The UI component may stay alive when the actual container changes.
internal readonly record struct DropAddress(
    IntPtr Container,
    string Parent,
    string Occupant,
    IntPtr Target,
    string TargetId,
    IntPtr TargetAddress,
    int X,
    int Y,
    int Rotation)
{
    internal bool Same(DropAddress later) => Container != IntPtr.Zero && TargetId != null && this == later;
}

internal static class DropRules
{
    internal static bool Safe(bool canAccept, bool succeeded, bool swap, bool destroys)
        => canAccept && succeeded && !swap && !destroys;

    internal static bool Arrived(IntPtr previous, IntPtr current, int had, int left)
        => current != IntPtr.Zero && previous != current || left >= 0 && left < had;

    internal static Answer Result(bool fault, bool over, bool moved, double sinceEnd, bool asks, bool ammo)
    {
        if (fault)
            return Answer.No;
        if (!over || asks)
            return Answer.Open;
        if (moved)
            return Answer.Yes;
        // Native ammo loading can complete its outer task before the first round moves.
        return sinceEnd > (ammo ? 5 : .5) ? Answer.No : Answer.Open;
    }

    internal static bool Tile(int page, int x, int y, int w, int h, int stageW, int stageH, int length)
        => page >= 0
            && x >= 0
            && y >= 0
            && w > 0
            && h > 0
            && ((x | y | w | h) & 3) == 0
            && w == stageW
            && h == stageH
            && w <= Cut.Side
            && h <= Cut.Side
            && x <= Cut.Side - w
            && y <= Cut.Side - h
            && length == Bc7.Size(w, h);
}
