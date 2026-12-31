using System;
using SPTushonka.Reflection.Patching;

namespace XicarusJei;

// Each step visits one slot. Remember unsuccessful attempts as well as installed patches.
// Install the middle-click handler last and remove it first, so it never owns a click alone.
static class CheatHooks
{
    static readonly Func<ModulePatch>[] all =
    {
        () => new TrashLift(),
        () => new TrashDrop(),
        () => new KnownPatch(),
        () => new PlacementClick(),
        () => new PlacementDrag(),
        () => new BrowserCopyPatch()
    };
    static readonly ModulePatch[] on = new ModulePatch[all.Length];
    static readonly bool[] enabled = new bool[all.Length];
    static int next;
    internal static bool Copies => next == all.Length && Array.TrueForAll(enabled, ok => ok);

    internal static bool Waits(bool wanted) => wanted ? next < all.Length : next > 0;
    internal static void Start()
    {
        while (Waits(true))
            Add();
    }

    static void Add()
    {
        if (!Waits(true))
            return;
        int i = next++;
        // If a previous disable failed, never register a second copy. Retry cleanup on the next stop.
        if (on[i] != null)
            return;
        try
        {
            on[i] = all[i]();
            on[i].Enable();
            enabled[i] = true;
        }
        catch (Exception error)
        {
            Runner.Trouble("give hook " + i, error);
            Clear(i);
        }
    }

    static void Clear(int i)
    {
        enabled[i] = false;
        try
        {
            on[i]?.Disable();
            on[i] = null;
        }
        catch (Exception error)
        {
            Runner.Trouble("clear give hook " + i, error);
        }
    }

    // Removal happens only in a quiet menu. Reversing direction resumes at the first missing slot.
    internal static void Step(bool wanted, bool quiet)
    {
        if (wanted)
            Add();
        else if (quiet && next > 0)
            Clear(--next);
    }

    internal static void End()
    {
        next = 0;
        for (int i = on.Length - 1; i >= 0; --i)
            Clear(i);
    }
}
