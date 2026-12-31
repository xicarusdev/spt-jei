using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;

namespace XicarusJei;

internal enum ControlName
{
    None,
    Browser,
    Cheats
}

internal readonly record struct ToggleCommand(ControlName Name, bool? Value, bool Long = false)
{
    public string Word => Name == ControlName.Browser ? "jei" : Long ? "jei cheats" : "cheats";

    public static ToggleCommand Parse(string input)
    {
        if (string.IsNullOrWhiteSpace(input))
            return default;
        var parts = input.Trim().TrimStart('!').Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
            return default;
        var kind = parts[0].ToLowerInvariant() switch
        {
            "jei" => ControlName.Browser,
            "cheats" => ControlName.Cheats,
            _ => ControlName.None
        };
        if (kind == ControlName.None)
            return default;
        // The long form always reaches JEI, also when another mod has a "cheats" of its own.
        var far = kind == ControlName.Browser && parts.Length > 1 && parts[1].Equals("cheats", StringComparison.OrdinalIgnoreCase);
        if (far)
        {
            kind = ControlName.Cheats;
            parts = parts[1..];
        }

        return new(kind, parts.Length == 2 ? parts[1] switch
        {
            "1" => true,
            "0" => false,
            _ => null
        } : null, far);
    }
}

// where JEI takes over a click or a command of the game
internal static class NativeFirst
{
    // true: the game does its own. Whatever goes wrong here, the game's own action is never lost
    internal static bool Runs(Func<bool> mine, Action<Exception> trouble)
    {
        try
        {
            return !mine();
        }
        catch (Exception error)
        {
            trouble(error);
            return true;
        }
    }

    // the middle button copies only while the list of JEI is open, everywhere else it is the game's
    internal static bool Copies(bool giving, bool list, bool busy, bool shift) => giving && list && !busy && !shift;
}

internal static class ControlStrip
{
    internal const int Height = 49;
    internal static void Stash(
        Canvas c,
        float x,
        float y,
        float width,
        bool cheats,
        bool clickGives,
        Action toggle,
        string lookupReason = null)
    {
        const int h = 42, w = 142;
        if (!string.IsNullOrWhiteSpace(lookupReason))
        {
            // Server policy wins. Keep the local preference for the next eligible session.
            c.Words("LOOKUP ONLY", x + 8, y, w - 8, h, 15, Look.Text, 0, true);
            c.Words(lookupReason, x + w + 12, y, Math.Max(1f, width - w - 14f), h, 14, Look.Text, 0, true);
            return;
        }

        c.Panel(x, y, w, h, cheats ? Look.On : Look.Button, 1, cheats ? Look.Bright : Look.ButtonLine);
        bool icon = Native("tool");
        if (icon)
            c.Icon("tool", x + 8, y, 22, h, 20, cheats ? Look.Ink : Look.Text);
        c.Words(
            cheats ? "CHEATS ON" : "CHEATS OFF",
            x + (icon ? 35 : 2),
            y,
            w - (icon ? 39 : 4),
            h,
            15,
            cheats ? Look.Ink : Look.Text,
            icon ? 0 : 1,
            true);
        c.Touch("control cheats", x, y, w, h, toggle, cheats ? "Switch to lookup only" : "Allow giving and copying");
        string tip = cheats
            ? (clickGives ? "Click to add" : "Click to look up") + "   /   Drag to place   /   Right-click for options"
            : "Look up items, recipes and prices";
        c.Words(tip, x + w + 12, y, Math.Max(1f, width - w - 14f), h, 14, Look.Text, 0, true);
    }

    internal static Func<string, bool> Native = _ => false;
    internal static void Draw(
        Canvas c,
        float x,
        float y,
        float width,
        bool cheats,
        string health,
        bool walk,
        string walkTip,
        Action toggle,
        Action cycle,
        Action fly,
        Action feed,
        Action drink,
        Action heal)
    {
        const int h = 42;
        void Button(
            string id,
            string icon,
            string title,
            int dx,
            int w,
            Action click,
            string tip,
            bool lit = false,
            bool key = false)
        {
            var left = x + dx;
            var fg = key ? Look.Ink : lit ? Look.Bright : Look.Text;
            c.Panel(left, y, w, h, key ? Look.On : Look.Button, 1, key ? Look.Bright : lit ? Look.On : Look.ButtonLine);
            if (lit)
                c.Add(Shape.Fill, left + 1, y + h - 3, w - 2, 2, Look.On);
            // Only actual Tarkov symbols on the bar. Text stays centered before they load.
            if (icon != null && Native(icon))
            {
                var inset = Math.Max(6, (w - 29 - title.Length * 8.1f) * .5f);
                c.Icon(icon, left + inset, y, 22, h, 22, fg);
                c.Words(title, left + inset + 29, y, w - inset - 31, h, 15, fg, 0, true);
            }
            else
                c.Words(title, left + 2, y, w - 4, h, 15, fg, 1, true);
            c.Touch("control " + id, left, y, w, h, click, tip);
        }

        Button(
            "cheats",
            "tool",
            cheats ? "CHEATS ON" : "CHEATS OFF",
            0,
            133,
            toggle,
            cheats ? "Turn cheats off" : "Enable item and player controls",
            key: cheats);
        if (!cheats)
            return;
        var god = health == "God";
        var one = health == "1 HP";
        if (health == "Menu")
            Button("protection", "heart", "NOT READY", 136, 129, cycle, "God mode is getting ready. Wait at the main menu");
        else if (health == "Check log")
            Button(
                "protection",
                "heart",
                "CHECK LOG",
                136,
                129,
                cycle,
                "God mode does not work right now. Type jei retry in the console at the main menu");
        else
            Button(
                "protection",
                god ? "god" : one ? "heart" : "man",
                god ? "GOD MODE" : one ? "1 HP" : "VANILLA",
                136,
                129,
                cycle,
                god
                    ? "No damage. Click for 1 HP"
                    : one ? "Head and chest stay at 1 HP or higher. Click for vanilla" : "Normal damage. Click for god mode",
                god || one);
        Button("walk", "man", walk ? "NOCLIP ON" : "NOCLIP OFF", 268, 134, fly, walkTip, walk);
        Button("feed", "feed", "FEED", 405, 83, feed, "Restore energy to full");
        Button("drink", "drink", "DRINK", 491, 91, drink, "Restore hydration to full");
        Button("heal", "heal", "HEAL", 585, 83, heal, "Restore health to full");
    }
}

internal sealed class FillChoices
{
    internal readonly record struct Choice(string Round, int Count);
    readonly Dictionary<string, Choice> saved = new(StringComparer.Ordinal);
    internal bool Any => saved.Count > 0;

    internal string Serialize() => JsonSerializer.Serialize(saved);
    internal void Read(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            saved.Clear();
            return;
        }

        if (text.Length > 262144)
            throw new FormatException("Choice list too large");
        var parsed = JsonSerializer.Deserialize<Dictionary<string, Choice>>(text);
        saved.Clear();
        if (parsed == null)
            return;
        foreach (var(key, choice)in parsed)
        {
            if (saved.Count >= 1500)
                break;
            if (key.Length > 150 || choice.Round?.Length > 100 || choice.Count < 0)
                continue;
            if (!key.StartsWith("ammo:", StringComparison.Ordinal) && !key.StartsWith("resource:", StringComparison.Ordinal))
                continue;
            saved[key] = choice;
        }
    }

    static bool Fits(FillMenu m, string id) => m.Rounds.Any(r => r.Id == id);
    internal Choice Get(FillMenu m)
    {
        if (m == null || m.Max <= 0 || string.IsNullOrEmpty(m.Key))
            return default;
        // A caliber alone never authorizes an incompatible round.
        if (!saved.TryGetValue(m.Key, out var choice) && m.IsAmmo)
        {
            foreach (var roundOption in m.Rounds)
                if (saved.TryGetValue("ammo:" + roundOption.Caliber, out var candidate) && candidate.Round == roundOption.Id)
                {
                    choice = candidate;
                    break;
                }
        }

        if (!m.IsAmmo)
            return new(null, Math.Clamp(choice.Count, 0, m.Max));
        if (choice.Round == "")
            return new("", 0);
        if (choice.Round != null && !Fits(m, choice.Round))
            return default;
        return new(choice.Round, Math.Clamp(choice.Count, 0, m.Max));
    }

    internal void Store(FillMenu menu, Choice choice)
    {
        if (menu == null || string.IsNullOrEmpty(menu.Key) || menu.Max < 1 || choice.Count < 0 || choice.Count > menu.Max)
            throw new ArgumentException("Invalid quantity");
        if (menu.IsAmmo && choice.Round == "" && choice.Count != 0)
            throw new ArgumentException("Invalid empty load");
        if (choice.Round != null && (!menu.IsAmmo || choice.Round != "" && !Fits(menu, choice.Round)))
            throw new ArgumentException("Round does not fit");
        void Put(string key)
        {
            if (choice == default && !(menu.IsAmmo && menu.Rounds.Select(r => r.Caliber).Distinct().Skip(1).Any()))
                saved.Remove(key);
            else
                saved[key] = choice;
        }

        Put(menu.Key);
        var selected = menu.Rounds.FirstOrDefault(r => r.Id == choice.Round);
        if (selected != null && !string.IsNullOrWhiteSpace(selected.Caliber))
            Put("ammo:" + selected.Caliber);
    }

    internal void Apply(FillMenu menu, Wish wish)
    {
        if (wish.Copy != null || menu == null)
            return;
        var choice = Get(menu);
        wish.Round = choice.Round;
        wish.Count = choice.Count;
    }
}
