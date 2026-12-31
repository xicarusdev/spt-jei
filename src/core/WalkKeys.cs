using System;
using System.Collections.Generic;
using System.Linq;

namespace XicarusJei;

internal enum WalkAct
{
    Up,
    Down,
    Land,
    Return,
    Teleport,
    Faster,
    Slower
}

// Which key does what during the flight. A key is the number of its UnityEngine.KeyCode, so all of this runs without the game.
internal sealed class WalkKeys
{
    internal const int None = 0,
        Wheel = -1,
        Tab = 9,
        Enter = 13,
        Escape = 27,
        Space = 32,
        A = 97,
        D = 100,
        E = 101,
        F = 102,
        Q = 113,
        S = 115,
        W = 119,
        PadMinus = 269,
        PadPlus = 270,
        PadEnter = 271,
        ArrowUp = 273,
        ArrowDown = 274,
        ArrowRight = 275,
        ArrowLeft = 276,
        RightShift = 303,
        LeftShift = 304,
        RightControl = 305,
        LeftControl = 306,
        RightAlt = 307,
        LeftAlt = 308,
        LeftClick = 323,
        RightClick = 324,
        MiddleClick = 325;
    // in the order of WalkAct
    internal static readonly int[] Defaults =
    {
        E,
        Q,
        F,
        Escape,
        Space,
        LeftShift,
        LeftAlt
    };
    static readonly int[] Moves =
    {
        W,
        A,
        S,
        D,
        ArrowUp,
        ArrowDown,
        ArrowLeft,
        ArrowRight
    };
    static readonly int[] Others =
    {
        PadPlus,
        PadMinus,
        Wheel
    };
    internal static bool Move(int key) => Moves.Contains(key);
    readonly int[] own = (int[])Defaults.Clone();
    int[][] all;
    int[] inventory =
    {
        Tab
    };
    bool gun = true;

    // on: the clicks and the reload key belong to the gun. Off: left click lands, right click goes back
    internal bool Gun
    {
        get => gun;
        set
        {
            if (gun != value)
            {
                gun = value;
                all = null;
            }
        }
    }

    // The keys of the inventory in the game. It wins: here they do nothing
    internal void Reserve(IEnumerable<int> keys)
    {
        var now = keys.Where(k => k > None).Distinct().ToArray();
        if (now.SequenceEqual(inventory))
            return;
        inventory = now;
        all = null;
    }

    internal bool Reserved(int key) => inventory.Contains(key);
    // WASD and the arrows stay what they are, so such a key counts as a wrong one
    internal void Set(WalkAct act, int key, bool known = true)
    {
        if (!known || key < 0 || Moves.Contains(key))
            key = Defaults[(int)act];
        if (own[(int)act] == key)
            return;
        own[(int)act] = key;
        all = null;
    }

    // everything that does this now, the set key first
    internal IReadOnlyList<int> Of(WalkAct act) => (all ??= Build())[(int)act];
    int[][] Build()
    {
        var built = new int[own.Length][];
        for (int i = 0; i < own.Length; i++)
        {
            var keys = new List<int>();
            if (own[i] != None && !Reserved(own[i]))
                keys.Add(own[i]);
            // A second key works as long as it is not set for something else.
            void Also(int key)
            {
                if (Free(key))
                    keys.Add(key);
            }

            switch ((WalkAct)i)
            {
                case WalkAct.Land:
                    Also(Enter);
                    Also(PadEnter);
                    if (!gun)
                        Also(LeftClick);
                    break;
                case WalkAct.Return:
                    if (!gun)
                        Also(RightClick);
                    break;
                case WalkAct.Teleport:
                    Also(MiddleClick);
                    break;
                case WalkAct.Faster:
                    if (own[i] == LeftShift)
                        Also(RightShift);
                    break;
                case WalkAct.Slower:
                    if (own[i] == LeftAlt)
                        Also(RightAlt);
                    break;
            }

            built[i] = keys.ToArray();
        }

        return built;
    }

    internal bool Any(WalkAct act, Func<int, bool> read)
    {
        foreach (var key in (all ??= Build())[(int)act])
            if (read(key))
                return true;
        return false;
    }

    // a key that is not in the settings gives way to one that is
    internal bool Free(int key) => !own.Contains(key) && !Reserved(key);
    // the flight does something with it
    internal bool Uses(int key)
        => key != None
            && !Reserved(key)
            && (Moves.Contains(key) || Others.Contains(key) || (all ??= Build()).Any(k => k.Contains(key)));
    // a click or a key that closed a window. The flight goes on when it is up again
    internal bool Waits(Func<int, bool> held)
        => held(LeftClick)
            || held(RightClick)
            || held(MiddleClick)
            || held(Escape)
            || held(Enter)
            || held(PadEnter)
            || inventory.Any(held)
            || Any(WalkAct.Land, held)
            || Any(WalkAct.Return, held)
            || Any(WalkAct.Teleport, held);

    internal static string Label(string name) => name switch
    {
        "Escape" => "Esc",
        "Return" => "Enter",
        "Mouse0" => "Left click",
        "Mouse1" => "Right click",
        "Mouse2" => "Middle click",
        _ => name.StartsWith("Alpha", StringComparison.Ordinal)
            ? name[5..]
            : string.Concat(name.Select((c, i) => i > 0 && char.IsUpper(c) && char.IsLower(name[i - 1]) ? " " + c : c.ToString()))};
    string First(WalkAct act, Func<int, string> name) => Of(act)is { Count: > 0 } keys ? Label(name(keys[0])) : null;
    // the texts name the keys that are set. Without a key the sentence is left out
    static string Join(string between, params string[] parts) => string.Join(between, parts.Where(p => p != null));
    string Lands(Func<int, string> name) => First(WalkAct.Land, name)is { } key ? key + " lands" : null;
    string Returns(Func<int, string> name, string where = "")
        => First(WalkAct.Return, name)is { } key ? key + " returns" + where : null;
    internal string Notice(Func<int, string> name, bool open = true)
        => Join(
            " ",
            open ? "Close inventory to fly." : null,
            Join(", ", Lands(name), Returns(name))is { Length: > 0 } keys ? keys + "." : null);
    internal string TipOn(Func<int, string> name) => Join(". ", Lands(name), Returns(name, " to the start"));
    internal string TipOff(Func<int, string> name) => Join(". ", "Close inventory, then use WASD", Returns(name, " to the start"));

    // a number out of the settings file
    internal static float Number(float value, float least, float most, float normal)
        => float.IsFinite(value) ? Math.Clamp(value, least, most) : normal;
}

internal enum WalkPhase
{
    // the inventory or the console is open: the game has its keys, only the clicks do not reach the gun
    Menu,
    // the settings are open, or the flight has just ended
    Shut,
    // a key from before is still down
    Wait,
    Fly
}

// What reaches the game during the flight: the gun in hand and the key of the inventory, nothing else. By the names of the
// game's ECommand, whose numbers change.
internal sealed class WalkGun
{
    internal const string Console = "ShowConsole", Inventory = "ToggleInventory", Reload = "ReloadWeapon";
    // These may always pass. Without them a gun would go on firing after the flight
    internal static readonly string[] Ends =
    {
        "EndShooting",
        "EndAlternativeShooting"
    };
    internal static readonly string[] Clicks =
    {
        "ToggleShooting",
        "ToggleAlternativeShooting",
        "PressAlternativeShooting"
    };
    internal static readonly string[] Begins =
    {
        "ToggleShooting",
        "ToggleAlternativeShooting",
        "PressAlternativeShooting",
        Reload,
        "QuickReloadWeapon",
        "CheckAmmo",
        "CheckChamber",
        "ChangeWeaponMode",
        "ForceAutoWeaponMode",
        "CheckFireMode",
        "SelectFirstPrimaryWeapon",
        "SelectSecondPrimaryWeapon",
        "SelectSecondaryWeapon",
        "QuickSelectSecondaryWeapon"
    };
    // Alt and R. With Alt for slow flight it is still a reload
    internal static readonly string[] Unloads =
    {
        "UnloadMagazine",
        "ChamberUnload"
    };
    readonly HashSet<int> begins, ends, clicks, unloads;
    readonly int console, inventory, reload;
    readonly Dictionary<int, List<(int[] main, bool taken)>> ways = new();
    readonly HashSet<int> slowed = new(), last = new();

    internal WalkGun(Func<string, int> number)
    {
        begins = Begins.Select(number).ToHashSet();
        ends = Ends.Select(number).ToHashSet();
        clicks = Clicks.Select(number).ToHashSet();
        unloads = Unloads.Select(number).ToHashSet();
        console = number(Console);
        inventory = number(Inventory);
        reload = number(Reload);
    }

    internal bool Knows(int command) => begins.Contains(command) || unloads.Contains(command) || command == inventory;

    static bool Modifier(int key) => key is >= WalkKeys.RightShift and <= WalkKeys.LeftAlt;
    static int[] NoModifiers(int[] pressed) => pressed.Where(k => !Modifier(k)).ToArray()is { Length: > 0 } main ? main : pressed;
    // which keys the game has for the gun. A key of the flight is not one of them
    internal void Bind(IReadOnlyCollection<(int command, int[] keys)> game, WalkKeys keys)
    {
        ways.Clear();
        slowed.Clear();
        last.Clear();
        keys.Reserve(game.Where(g => g.command == inventory).SelectMany(g => NoModifiers(g.keys)));
        foreach (var(command, pressed)in game)
        {
            if (!Knows(command) || command == inventory || pressed.Length == 0)
                continue;
            // Shift and T: the flight has Shift, but it is T that does it.
            var main = NoModifiers(pressed);
            if (main != pressed && unloads.Contains(command) && pressed.Where(Modifier).All(keys.Uses))
                slowed.Add(command);
            if (!ways.TryGetValue(command, out var list))
                ways[command] = list = new();
            list.Add((main, main.Any(keys.Uses)));
        }
    }

    // The same command can be on two keys, of which the flight has one. It may come after its key is up again, so the last one
    // touched counts
    internal void Watch(Func<int, bool> touched)
    {
        foreach (var(command, list)in ways)
        {
            if (list.Count < 2)
                continue;
            foreach (var(main, taken)in list)
                if (main.All(touched))
                {
                    if (taken)
                        last.Add(command);
                    else
                        last.Remove(command);
                    break;
                }
        }
    }

    bool Taken(int command)
        => ways.TryGetValue(command, out var list) && (list.All(w => w.taken) || list.Any(w => w.taken) && last.Contains(command));

    // the command that goes on to the game, or 0
    internal int Pass(int command, WalkPhase phase, bool gun)
    {
        if (command == console || ends.Contains(command))
            return command;
        if (phase == WalkPhase.Menu)
            return clicks.Contains(command) ? 0 : command;
        if (command == inventory)
            return phase == WalkPhase.Shut ? 0 : command;
        if (phase != WalkPhase.Fly || !gun || Taken(command))
            return 0;
        if (unloads.Contains(command))
            return slowed.Contains(command) && reload > 0 ? reload : 0;
        return begins.Contains(command) ? command : 0;
    }
}

// Who turns the head in this frame. Asked by the flight and by the game's input, in either order, with one answer.
internal sealed class WalkLook
{
    int frame = -1;
    bool game;
    // true: the game does it, with its own sensitivity for the sight
    internal bool Game(int now, Func<bool> aiming)
    {
        if (frame == now)
            return game;
        frame = now;
        return game = aiming();
    }

    internal void Reset()
    {
        frame = -1;
        game = false;
    }
}
