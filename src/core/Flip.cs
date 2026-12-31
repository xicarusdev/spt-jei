// The one key that changes the right side between the game's own window and the browser, and the small note under the pointer.
using System;
using System.Collections.Generic;

namespace XicarusJei;

// what goes on in the moment the key is pressed. Any of these and the key does nothing
public struct FlipState
{
    public bool Typing; // some text field has the keys, of the browser, the game or another mod
    public bool Console; // the game's console or the window with the settings is open
    public bool Dragging; // something hangs on the pointer, or a mouse button is held
    public bool Dialog; // a window or a menu lies over the inventory
    public bool Modifier; // Ctrl, Alt or Shift belong to another shortcut
    public readonly bool Free => !(Typing || Console || Dragging || Dialog || Modifier);
}

// the names of keys as they stand on a keyboard. Takes the names of Unity's KeyCode
public static class KeyWords
{
    static readonly Dictionary<string, string> words = new(StringComparer.Ordinal)
    {
        ["BackQuote"] = "`",
        ["Minus"] = "-",
        ["Equals"] = "=",
        ["LeftBracket"] = "[",
        ["RightBracket"] = "]",
        ["Backslash"] = "\\",
        ["Semicolon"] = ";",
        ["Quote"] = "'",
        ["Comma"] = ",",
        ["Period"] = ".",
        ["Slash"] = "/",
        ["LeftShift"] = "Shift",
        ["RightShift"] = "Right Shift",
        ["LeftControl"] = "Ctrl",
        ["RightControl"] = "Right Ctrl",
        ["LeftAlt"] = "Alt",
        ["RightAlt"] = "Right Alt",
        ["CapsLock"] = "Caps Lock",
        ["PageUp"] = "Page Up",
        ["PageDown"] = "Page Down",
        ["Return"] = "Enter",
        ["UpArrow"] = "Up",
        ["DownArrow"] = "Down",
        ["LeftArrow"] = "Left",
        ["RightArrow"] = "Right",
        ["KeypadPlus"] = "Num +",
        ["KeypadMinus"] = "Num -",
        ["KeypadMultiply"] = "Num *",
        ["KeypadDivide"] = "Num /",
        ["KeypadPeriod"] = "Num .",
        ["KeypadEnter"] = "Num Enter",
    };
    // null: no key
    public static string Of(string key)
    {
        if (string.IsNullOrEmpty(key) || key == "None")
            return null;
        if (words.TryGetValue(key, out var word))
            return word;
        if (key.Length == 6 && key.StartsWith("Alpha", StringComparison.Ordinal))
            return key[5..];
        if (key.Length == 7 && key.StartsWith("Keypad", StringComparison.Ordinal))
            return "Num " + key[6..];
        if (key.Length == 6 && key.StartsWith("Mouse", StringComparison.Ordinal) && key[5] is >= '0' and <= '6')
            return "Mouse " + (key[5] - '0' + 1);
        return key;
    }

    // "JEI  [Q]", without a key only the name
    public static string Tip(string name, string key) => string.IsNullOrEmpty(key) ? name : $"{name}  [{key}]";
}

// the note under the pointer. It comes after a moment, only one at a time, and only the one that is ours is ever closed
public sealed class Hint
{
    public const double Wait = .6;
    readonly Action<string> show;
    readonly Action hide;
    object owner;
    string text;
    double at;
    bool up;
    public Hint(Action<string> show, Action hide)
    {
        this.show = show;
        this.hide = hide;
    }

    // null takes the note away, but only the one of the same owner
    public void Set(object who, string words, double now)
    {
        if (words == null && who != owner)
            return;
        Drop();
        if (words == null)
            return;
        owner = who;
        text = words;
        at = now + Wait;
    }

    public void Tick(double now)
    {
        if (text == null || now < at)
            return;
        var textT = text;
        text = null;
        up = true;
        show(textT);
    }

    public void Drop()
    {
        text = null;
        owner = null;
        if (!up)
            return;
        up = false;
        hide();
    }
}
