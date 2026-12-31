using System;
using BepInEx.Configuration;
using UnityEngine;

namespace XicarusJei;

// The section "Noclip" of the settings (F12). Everything counts at once, also during a flight.
internal static class WalkSettings
{
    internal const string Section = "Noclip";
    static ConfigEntry<bool> gun, safe;
    static ConfigEntry<string> toggle;
    static ConfigEntry<KeyCode>[] keys;
    static ConfigEntry<float> start, faster, slower, sense;
    internal static WalkKeys Keys { get; } = new();
    // one more with every change
    internal static int Version { get; private set; }
    // no damage during the flight, whatever god mode says
    internal static bool Safe => safe?.Value == true;

    static float pace = WalkMotion.StartSpeed;

    internal static void Bind(ConfigFile file)
    {
        int order = 100;
        // the settings window sorts by name without this
        object Next() => new ConfigurationManagerAttributes
        {
            Order = --order
        };
        ConfigEntry<T> Add<T>(string name, T normal, string what, AcceptableValueBase limits = null)
        {
            var entry = file.Bind(Section, name, normal, new ConfigDescription(what, limits, Next()));
            entry.SettingChanged += Changed;
            return entry;
        }

        toggle = file.Bind(
            Section,
            "Toggle key",
            "None",
            new ConfigDescription(
                "Turns noclip on and off",
                null,
                new ConfigurationManagerAttributes { Order = --order, CustomHotkeyDrawer = WalkKeyField.Draw }));
        gun = Add(
            "Gun in noclip",
            true,
            "On: left click shoots, right click aims, R reloads. Off: left click lands, right click goes back to start");
        string[] names =
        {
            "Up",
            "Down",
            "Land",
            "Back to start",
            "Teleport",
            "Faster",
            "Slower"
        };
        string[] whats =
        {
            "Fly up",
            "Fly down",
            "Land here. Enter works too",
            "Go back to where the flight began",
            "Go to the point in view. Middle click works too",
            "Hold to fly faster",
            "Hold to fly slower"
        };
        keys = new ConfigEntry<KeyCode>[names.Length];
        for (int i = 0; i < names.Length; i++)
            keys[i] = Add(names[i], (KeyCode)WalkKeys.Defaults[i], whats[i]);
        start = Add(
            "Start speed",
            WalkMotion.StartSpeed,
            "Meters per second. The mouse wheel changes it during the flight",
            new Limits(.1f, 50f, WalkMotion.StartSpeed));
        faster = Add("Faster multiplier", WalkMotion.FastBy, "Speed with the faster key", new Limits(1f, 20f, WalkMotion.FastBy));
        slower = Add("Slower multiplier", WalkMotion.SlowBy, "Speed with the slower key", new Limits(.01f, 1f, WalkMotion.SlowBy));
        sense = Add("Mouse look sensitivity", 1f, "Aiming uses the setting of the game", new Limits(.1f, 5f, 1f));
        safe = Add("No damage while flying", false, "Only during the flight. God mode stays as it is");
        Read();
    }

    static void Changed(object sender, EventArgs e) => Read();
    static float Of(ConfigEntry<float> entry)
    {
        var limits = (Limits)entry.Description.AcceptableValues;
        return WalkKeys.Number(entry.Value, limits.MinValue, limits.MaxValue, limits.Normal);
    }

    static void Read()
    {
        if (safe == null)
            return;
        Keys.Gun = gun.Value;
        for (int i = 0; i < keys.Length; i++)
            Keys.Set((WalkAct)i, (int)keys[i].Value, Enum.IsDefined(keys[i].Value));
        Version++;
    }

    // The speed of the wheel stays from flight to flight. Only a new start speed replaces it
    internal static void Apply(WalkMotion motion)
    {
        if (safe == null)
            return;
        motion.Fast = Of(faster);
        motion.Slow = Of(slower);
        motion.Sense = Of(sense);
        var wanted = Of(start);
        if (wanted != pace)
        {
            pace = wanted;
            motion.Pace(wanted);
        }
    }

    static Combo? combo;
    static string known;
    static IntPtr layout;
    // The key that turns noclip on and off, on the keyboard that is in use now. null: none
    internal static Combo? Toggle
    {
        get
        {
            var now = WalkLayout.Current;
            var text = toggle?.Value ?? "";
            if (known == text && layout == now)
                return combo;
            known = text;
            layout = now;
            combo = ComboText.Parse(text, WalkLayout.Where, WalkLayout.Code);
            if (combo == null && !ComboText.None(text))
                Plugin.L.LogWarning("JEI noclip: this keyboard has no key \"" + text + "\" that can be used");
            return combo;
        }
    }

    internal static string ToggleText
        => ComboText.Show(toggle?.Value, KeyWords.Of) + (Toggle == null && !ComboText.None(toggle?.Value) ? " (no such key)" : "");

    static string Tip(string text) => KeyWords.Tip(text, Toggle == null ? null : ToggleText);
    static string Name(int key) => ((KeyCode)key).ToString();
    internal static string Notice(bool open) => Keys.Notice(Name, open);
    internal static string TipOn => Tip(Keys.TipOn(Name));
    internal static string TipOff => Tip(Keys.TipOff(Name));

    // too much is the limit, no number at all is the default
    sealed class Limits : AcceptableValueRange<float>
    {
        internal readonly float Normal;
        internal Limits(float least, float most, float normal) : base(least, most) => Normal = normal;
        public override object Clamp(object value)
            => WalkKeys.Number(value is float f ? f : float.NaN, MinValue, MaxValue, Normal);
        public override bool IsValid(object value) => value is float f && float.IsFinite(f) && f >= MinValue && f <= MaxValue;
    }
}

// the settings window looks for a class of this name and reads its fields
internal sealed class ConfigurationManagerAttributes
{
    public int? Order;
    public CustomHotkeyDrawerFunc CustomHotkeyDrawer;
    public delegate void CustomHotkeyDrawerFunc(ConfigEntryBase setting, ref bool isCurrentlyAcceptingInput);
}
