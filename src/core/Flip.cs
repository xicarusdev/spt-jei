using System;
using System.Collections.Generic;

namespace XicarusJei;

public struct FlipState
{
    public bool Typing;
    public bool Console;
    public bool Dragging;
    public bool Dialog;
    public bool Modifier;
    public readonly bool Free => !(Typing || Console || Dragging || Dialog || Modifier);
}

public static class KeyWords
{
    static readonly Dictionary<string, string> words = new(StringComparer.Ordinal)
    {
        ["BackQuote"] = "`", ["Minus"] = "-", ["Equals"] = "=", ["LeftBracket"] = "[", ["RightBracket"] = "]", ["Backslash"] = "\\", ["Semicolon"] = ";", ["Quote"] = "'", ["Comma"] = ",", ["Period"] = ".", ["Slash"] = "/",
        ["LeftShift"] = "Shift", ["RightShift"] = "Right Shift", ["LeftControl"] = "Ctrl", ["RightControl"] = "Right Ctrl", ["LeftAlt"] = "Alt", ["RightAlt"] = "Right Alt", ["CapsLock"] = "Caps Lock", ["PageUp"] = "Page Up", ["PageDown"] = "Page Down",
        ["Return"] = "Enter", ["UpArrow"] = "Up", ["DownArrow"] = "Down", ["LeftArrow"] = "Left", ["RightArrow"] = "Right",
        ["KeypadPlus"] = "Num +", ["KeypadMinus"] = "Num -", ["KeypadMultiply"] = "Num *", ["KeypadDivide"] = "Num /", ["KeypadPeriod"] = "Num .", ["KeypadEnter"] = "Num Enter",
    };
    public static string Of(string key)
    {
        if (string.IsNullOrEmpty(key) || key == "None") return null;
        if (words.TryGetValue(key, out var w)) return w;
        if (key.Length == 6 && key.StartsWith("Alpha", StringComparison.Ordinal)) return key[5..];
        if (key.Length == 7 && key.StartsWith("Keypad", StringComparison.Ordinal)) return "Num " + key[6..];
        if (key.Length == 6 && key.StartsWith("Mouse", StringComparison.Ordinal) && key[5] is >= '0' and <= '6') return "Mouse " + (key[5] - '0' + 1);
        return key;
    }
    public static string Tip(string name, string key) => string.IsNullOrEmpty(key) ? name : $"{name}  [{key}]";
}

public sealed class Hint
{
    public const double Wait = .6;
    readonly Action<string> show; readonly Action hide; object owner; string text; double at; bool up;
    public Hint(Action<string> show, Action hide) { this.show = show; this.hide = hide; }
    public void Set(object who, string words, double now)
    {
        if (words == null && who != owner) return;
        Drop(); if (words == null) return; owner = who; text = words; at = now + Wait;
    }
    public void Tick(double now) { if (text == null || now < at) return; var t = text; text = null; up = true; show(t); }
    public void Drop() { text = null; owner = null; if (!up) return; up = false; hide(); }
}
