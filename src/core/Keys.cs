using System.Collections.Generic;

namespace XicarusJei;

public sealed class Keys
{
    public static readonly (string begin, string end)[] Pairs =
    {
        ("ToggleShooting", "EndShooting"), ("ToggleAlternativeShooting", "EndAlternativeShooting"), ("PressAlternativeShooting", "EndAlternativeShooting"), ("TryHighThrow", "FinishHighThrow"), ("TryLowThrow", "FinishLowThrow"), ("BeginInteracting", "EndInteracting"),
        ("ToggleSprinting", "EndSprinting"), ("PressSprinting", "EndSprinting"), ("BeginSpecialInteracting", "EndSpecialInteracting"), ("ToggleAnimBlindFireAbove", "EndAnimBlindFireAbove"), ("ToggleAnimBlindFireRight", "EndAnimBlindFireRight"), ("ToggleBreathing", "EndBreathing"), ("ToggleWalk", "EndWalk"), ("Vaulting", "VaultingEnd"), ("ToggleDuck", "RestorePose"), ("ToggleLeanLeft", "EndLeanLeft"), ("ToggleLeanRight", "EndLeanRight"),
        ("ToggleBlindAbove", "BlindShootEnd"), ("ToggleBlindRight", "BlindShootEnd"), ("ToggleStepLeft", "ReturnFromLeftStep"), ("ToggleStepRight", "ReturnFromRightStep"), ("MumbleToggle", "MumbleEnd"), ("ToggleMumbleDropdown", "MumbleDropdownHide"),
        ("ToggleTalk", "StopTalk"), ("TogglePinMode", "ExitPinLockMode"), ("ToggleLockMode", "ExitPinLockMode"),
    };
    static readonly Dictionary<string, string> ends = new(); static readonly HashSet<string> isEnd = new();
    static Keys() { foreach (var (b, e) in Pairs) { ends[b] = e; isEnd.Add(e); } }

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
                if (!held.Contains(end)) suppressed.Add(end);
                return false;
            }
            suppressed.Remove(end);
            held.Add(end);
        }
        return !typing;
    }
}
