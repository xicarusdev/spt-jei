// While something is typed, the game's commands stop here. Its reading of the keys goes on, so that it sees every key come up
// again.
using System.Collections.Generic;

namespace XicarusJei;

// decides which of the game's commands get through. A command that ends something gets through only if its beginning did: so
// what was held before the
// typing is let go in the game too, and a letter in the search neither begins nor ends anything
public sealed class Keys
{
    // beginning, end. Names of the game's ECommand
    public static readonly (string begin, string end)[] Pairs =
    {
        ("ToggleShooting", "EndShooting"),
        ("ToggleAlternativeShooting", "EndAlternativeShooting"),
        ("PressAlternativeShooting", "EndAlternativeShooting"),
        ("TryHighThrow", "FinishHighThrow"),
        ("TryLowThrow", "FinishLowThrow"),
        ("BeginInteracting", "EndInteracting"),
        ("ToggleSprinting", "EndSprinting"),
        ("PressSprinting", "EndSprinting"),
        ("BeginSpecialInteracting", "EndSpecialInteracting"),
        ("ToggleAnimBlindFireAbove", "EndAnimBlindFireAbove"),
        ("ToggleAnimBlindFireRight", "EndAnimBlindFireRight"),
        ("ToggleBreathing", "EndBreathing"),
        ("ToggleWalk", "EndWalk"),
        ("Vaulting", "VaultingEnd"),
        ("ToggleDuck", "RestorePose"),
        ("ToggleLeanLeft", "EndLeanLeft"),
        ("ToggleLeanRight", "EndLeanRight"),
        ("ToggleBlindAbove", "BlindShootEnd"),
        ("ToggleBlindRight", "BlindShootEnd"),
        ("ToggleStepLeft", "ReturnFromLeftStep"),
        ("ToggleStepRight", "ReturnFromRightStep"),
        ("MumbleToggle", "MumbleEnd"),
        ("ToggleMumbleDropdown", "MumbleDropdownHide"),
        ("ToggleTalk", "StopTalk"),
        ("TogglePinMode", "ExitPinLockMode"),
        ("ToggleLockMode", "ExitPinLockMode"),
    };
    static readonly Dictionary<string, string> ends = new();
    static readonly HashSet<string> isEnd = new();
    static Keys()
    {
        foreach (var(text, textE)in Pairs)
        {
            ends[text] = textE;
            isEnd.Add(textE);
        }
    }

    readonly HashSet<string> held = new(), suppressed = new();
    public bool Passes(string command, bool typing)
    {
        if (isEnd.Contains(command))
        {
            bool blocked = suppressed.Remove(command);
            return held.Remove(command) || (!typing && !blocked);
        }

        if (ends.TryGetValue(command, out var end))
        {
            if (typing)
            {
                if (!held.Contains(end))
                    suppressed.Add(end);
                return false;
            }

            // A fresh press supersedes a release that never arrived, e.g. after Alt+Tab.
            suppressed.Remove(end);
            held.Add(end);
        }

        return !typing;
    }
}
