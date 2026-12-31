// The key that turns noclip on and off: its text, the keys behind it on this keyboard, and when it counts. All of it runs
// without the game.
using System;
using System.Collections.Generic;
using System.Linq;

namespace XicarusJei;

// one key with what has to be held for it. A key is the number of its UnityEngine.KeyCode. Below -1000 it is a key that Unity
// has no name for, as Windows counts it
internal readonly record struct Combo(int Key, bool Shift = false, bool Ctrl = false, bool Alt = false)
{
    internal int Count => (Shift ? 1 : 0) + (Ctrl ? 1 : 0) + (Alt ? 1 : 0);

    // what is held of this keyboard now
    internal static Combo Now(Func<int, bool> held) => new(
        0,
        held(WalkKeys.LeftShift) || held(WalkKeys.RightShift),
        held(WalkKeys.LeftControl) || held(WalkKeys.RightControl) || held(AltGr),
        held(WalkKeys.LeftAlt) || held(WalkKeys.RightAlt) || held(AltGr));
    internal bool In(Combo now) => (!Shift || now.Shift) && (!Ctrl || now.Ctrl) && (!Alt || now.Alt);
    internal const int AltGr = 313;
    internal static readonly int[] Modifiers =
    {
        WalkKeys.RightShift,
        WalkKeys.LeftShift,
        WalkKeys.RightControl,
        WalkKeys.LeftControl,
        WalkKeys.RightAlt,
        WalkKeys.LeftAlt,
        AltGr
    };
    internal static bool Modifier(int key) => Array.IndexOf(Modifiers, key) >= 0;
    // the keys of a command of the game
    internal static Combo Of(IReadOnlyCollection<int> keys, int main) => new(
        main,
        keys.Any(k => k is WalkKeys.LeftShift or WalkKeys.RightShift),
        keys.Any(k => k is WalkKeys.LeftControl or WalkKeys.RightControl),
        keys.Any(k => k is WalkKeys.LeftAlt or WalkKeys.RightAlt or AltGr));
}

// where a character is on the keyboard that is in use. null: nowhere
internal delegate Combo? CharKey(char c);

// "!", "N", "Shift + 1", "Ctrl + F5". A character is what is typed for it, wherever that is on this keyboard.
internal static class ComboText
{
    // the number of the key as Windows counts it, for Unity. Unity reads these the same way on every keyboard
    internal static int FromWindows(int key) => key switch
    {
        >= 0x30 and <= 0x39 => key,
        >= 0x41 and <= 0x5A => key + 32,
        0x20 => WalkKeys.Space,
        0xBA => ';',
        0xBB => '=',
        0xBC => ',',
        0xBD => '-',
        0xBE => '.',
        0xBF => '/',
        0xC0 => '`',
        0xDB => '[',
        0xDC => '\\',
        0xDD => ']',
        0xDE => '\'',
        _ => -1000 - key
    };
    // what VkKeyScanEx says: the key below, Shift, Ctrl and Alt above
    internal static Combo? FromScan(short scan)
        => scan == -1 || (scan & 0xFF) == 0xFF
            ? null
            : new Combo(FromWindows(scan & 0xFF), (scan & 0x100) != 0, (scan & 0x200) != 0, (scan & 0x400) != 0);
    const string Plain = "`1234567890-=[]\\;',./", Shifted = "~!@#$%^&*()_+{}|:\"<>?";
    // a US keyboard, when Windows does not answer
    internal static Combo? Usual(char c)
        => Plain.IndexOf(c) >= 0 ? new Combo(c) : Shifted.IndexOf(c)is >= 0 and var i ? new Combo(Plain[i], true) : null;

    static string[] Split(string text)
    {
        var parts = new List<string>();
        var from = 0;
        // the last plus can be the key itself
        for (var i = 0; i < text.Length - 1; i++)
            if (text[i] == '+' && text[from..i].Trim().Length > 0 && text[(i + 1)..].Trim().Length > 0)
            {
                parts.Add(text[from..i].Trim());
                from = i + 1;
            }

        parts.Add(text[from..].Trim());
        return parts.ToArray();
    }

    static char Held(string word) => word.Replace(" ", "").ToLowerInvariant() switch
    {
        "shift" or "leftshift" or "rightshift" => 's',
        "ctrl" or "control" or "leftcontrol" or "rightcontrol" or "leftctrl" or "rightctrl" => 'c',
        "alt" or "leftalt" or "rightalt" => 'a',
        "altgr" => 'g',
        _ => ' '
    };
    internal static bool None(string text)
        => string.IsNullOrWhiteSpace(text) || text.Trim().Equals("None", StringComparison.OrdinalIgnoreCase);
    // null: no key, or none that can be used. name: the number of a KeyCode by its name, below 0 when there is none
    internal static Combo? Parse(string text, CharKey where, Func<string, int> name)
    {
        if (None(text))
            return null;
        var parts = Split(text.Trim());
        Combo? main = null;
        bool shift = false, ctrl = false, alt = false;
        foreach (var part in parts)
        {
            var held = Held(part);
            if (held == 's')
                shift = true;
            else if (held == 'c')
                ctrl = true;
            else if (held == 'a')
                alt = true;
            else if (held == 'g')
                ctrl = alt = true;
            else if (main != null || (main = Key(part, where, name)) == null)
                return null;
        }

        if (main is not { } key)
            return null;
        key = key with
        {
            Shift = key.Shift || shift,
            Ctrl = key.Ctrl || ctrl,
            Alt = key.Alt || alt
        };
        return Usable(key) ? key : null;
    }

    static Combo? Key(string word, CharKey where, Func<string, int> name)
    {
        // letters and digits are keys, not what they type
        if (word.Length == 1)
            return char.IsAsciiLetterOrDigit(word[0]) ? new Combo(char.ToLowerInvariant(word[0])) : where(word[0]);
        if (word.Length == 0 || char.IsDigit(word[0]))
            return null;
        var key = name(word);
        if (key <= 0)
            return null;
        // Exclaim, At and so on never arrive from a keyboard. Their number is the character
        return key < 127 && Shifted.IndexOf((char)key) >= 0 ? where((char)key) : new Combo(key);
    }

    // Esc and the clicks are needed for everything else, and alone the keys that move cannot do two things
    internal static bool Usable(Combo c)
        => c.Key is not (0 or WalkKeys.Escape or WalkKeys.LeftClick or WalkKeys.RightClick)
            && !Combo.Modifier(c.Key)
            && !(c.Count == 0 && WalkKeys.Move(c.Key));

    // The text of a key that was just pressed. typed: the character that came with it. It is used where it says the same
    internal static string Write(Combo c, char typed, CharKey where, Func<int, string> name)
    {
        if (typed > ' ' && typed != 127 && !char.IsAsciiLetterOrDigit(typed) && where(typed)is { } at && at == c)
            return typed.ToString();
        if (c.Key < 0)
            return null;
        var word = c.Key is >= 'a' and <= 'z'
            ? char.ToUpperInvariant((char)c.Key).ToString()
            : c.Key is >= '0' and <= '9' ? ((char)c.Key).ToString() : name(c.Key);
        return (c.Ctrl ? "Ctrl + " : "") + (c.Alt ? "Alt + " : "") + (c.Shift ? "Shift + " : "") + word;
    }

    // for the player: "Num 1" and not "Keypad1"
    internal static string Show(string text, Func<string, string> word)
        => None(text) ? "None" : string.Join(" + ", Split(text.Trim()).Select(p => Held(p) switch
    {
        's' => "Shift",
        'c' => "Ctrl",
        'a' => "Alt",
        'g' => "Alt Gr",
        _ => p.Length == 1 ? p.ToUpperInvariant() : word(p)}));

    // While a key is asked for in the settings. null: still waiting. "": given up with Esc
    internal static string Listen(
        IEnumerable<int> keys,
        Func<int, bool> down,
        Func<int, bool> held,
        string typed,
        CharKey where,
        Func<int, string> name)
    {
        if (down(WalkKeys.Escape))
            return "";
        var c = typed is { Length: 1 } ? typed[0] : '\0';
        var now = Combo.Now(held);
        foreach (var key in keys)
        {
            if (key <= 0 || key < 127 && Shifted.IndexOf((char)key) >= 0 || !down(key))
                continue;
            var pressed = now with
            {
                Key = key
            };
            if (Usable(pressed))
                return Write(pressed, c, where, name);
        }

        // a key that Unity has no name for
        return c > ' ' && c != 127 && !char.IsAsciiLetterOrDigit(c) && where(c)is { } at && at.Key < 0 && Usable(at)
            ? c.ToString()
            : null;
    }
}

// Asked by the flight and by the game's input in every frame, in either order, with one answer. It also keeps the press from the
// game.
internal sealed class WalkSwitch
{
    // so long after the key is up the game can still make a command of it, when it waits for a double press
    internal const double Tail = .6;
    readonly Func<int, bool> down, held;
    readonly Func<bool> open;
    readonly Func<IReadOnlyCollection<(int command, int[] keys)>> game;
    readonly Func<Combo, Combo, bool> other;
    readonly Func<int, bool> counts, stays;
    readonly int inventory;
    readonly HashSet<int> rest = new();
    readonly Dictionary<int, List<int[]>> kept = new();
    Combo? key;
    int frame = -1, main;
    double seen;
    bool fired, owns, before;

    // open: no text field, no settings, alive in a raid. other: a key of JEI or of the flight that takes this press, for the
    // toggle key and all that is held.
    // counts: this command of the game gets through now. stays: this one may never be held back
    internal WalkSwitch(
        Func<int, bool> down,
        Func<int, bool> held,
        Func<bool> open,
        Func<IReadOnlyCollection<(int, int[])>> game,
        Func<Combo, Combo, bool> other,
        Func<int, bool> counts,
        Func<int, bool> stays,
        int inventory)
    {
        this.down = down;
        this.held = held;
        this.open = open;
        this.game = game;
        this.other = other;
        this.counts = counts;
        this.stays = stays;
        this.inventory = inventory;
    }

    internal Combo? Key
    {
        get => key;
        set
        {
            if (key == value)
                return;
            key = value;
            before = true;
        }
    }

    // true in the one frame of the press
    internal bool Fires(int now, double time)
    {
        if (now == frame)
            return fired;
        frame = now;
        fired = false;
        rest.RemoveWhere(k => !held(k));
        if (owns)
        {
            if (held(main))
                seen = time;
            else if (time - seen > Tail)
                owns = false;
        }

        if (key is not { } k)
            return false;
        bool pressed;
        if (k.Key < 0)
        {
            var up = !before;
            before = held(k.Key);
            pressed = up && before;
        }
        else
            pressed = down(k.Key);
        if (!pressed)
            return false;
        if (k.Key == main)
            owns = false; // a new press
        var with = Combo.Now(held);
        if (!k.In(with) || !open())
            return false;
        with = with with
        {
            Key = k.Key
        };
        var list = game();
        foreach (var(command, keys)in list)
        {
            if (!keys.Contains(k.Key) || !counts(command))
                continue;
            var its = Combo.Of(keys, k.Key);
            // the inventory wins on the same keys. Of the rest only what asks for more of the keys that are held
            if (its.In(with) && (command == inventory ? its.Count >= k.Count : its.Count > k.Count))
                return false;
        }

        if (with != k && other(k, with))
            return false;
        fired = owns = true;
        main = k.Key;
        seen = time;
        rest.Clear();
        rest.Add(main);
        foreach (var m in Combo.Modifiers)
            if (held(m))
                rest.Add(m);
        kept.Clear();
        foreach (var(command, keys)in list)
            if (keys.Length > 0 && !stays(command))
            {
                if (!kept.TryGetValue(command, out var ways))
                    kept[command] = ways = new();
                ways.Add(keys);
            }

        return true;
    }

    internal bool Owns => owns || rest.Count > 0;

    // held since the press, so the flight does nothing with it until it is up
    internal bool Rests(int k) => rest.Count > 0 && rest.Contains(k);
    // the toggle key took this press. For the other keys of JEI
    internal bool Took(int k) => fired && k == main;
    // this command of the game comes from the press
    internal bool Drops(int command)
        => Owns
            && kept.TryGetValue(command, out var ways)
            && ways.Any(keys => owns && keys.Contains(main) || keys.All(rest.Contains));
}
