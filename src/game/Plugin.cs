// JEI for SPT 5.0: every item the running game knows, how to get it, what it is for, and (a switch) give it.
// Sits in the place on the right of the raid's inventory where a body or a container opens. Knows no other mod.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Unity.IL2CPP;
using SPTushonka.Reflection.Patching;
using UnityEngine;

namespace XicarusJei;

[BepInPlugin(Id, About.Client, About.Version)]
public class Plugin : BasePlugin
{
    public const string Id = About.Id;
    internal static BepInEx.Logging.ManualLogSource L;
    internal static ConfigEntry<bool> On, FillNow, Everything, TrueSizes, CanGive, ClickGives, Ground;
    internal static ConfigEntry<KeyCode> KeyGet, KeyUse, KeyStar, KeyFlip, KeyLinked, KeyNeeded;
    internal static ConfigEntry<float> Budget;
    // favorites, chosen loads and pictures. Not in the folder of the mod, so that an update never takes them away
    internal static string Home => Path.Combine(BepInEx.Paths.ConfigPath, "xicarus-jei");

    readonly List<ModulePatch> patches = new();
    internal static readonly Meter Meter = new(() => Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency);
    internal static double Clock => Meter.Now;

    internal static void Time(string what, double since)
    {
        if (Meter.On)
            Meter.Add(UnityEngine.Time.frameCount, what, since);
    }

    public override void Load()
    {
        L = Log;
        OwnBuilds.BindMainThread();
        // Without these there is no JEI. If one of them does not fit this game, all are taken back and nothing of it runs.
        try
        {
            foreach (var modulePatch in new ModulePatch[]
            {
                new PanelPatch(),
                new EscapePatch(),
                new CommandsPatch()
            }

            )
            {
                modulePatch.Enable();
                patches.Add(modulePatch);
            }
        }
        catch (Exception error)
        {
            foreach (var modulePatch in patches)
                try
                {
                    modulePatch.Disable();
                }
                catch
                {
                }

            patches.Clear();
            L.LogError($"JEI {About.Version} does not fit this version of the game and stays off: {Reading.Short(error.GetBaseException())}");
            return;
        }

        On = Config.Bind(
            "General",
            "Enabled",
            true,
            "Show JEI in raids and add the JEI stash switch. Changes immediately. Console command jei 1 or jei 0.");
        FillNow = Config.Bind(
            "Speed",
            "AllPicturesNow",
            false,
            "Draws all missing pictures at full speed in the menu, then turns itself off. They also come on their own, just slower");
        Everything = Config.Bind("List", "Everything", false, "Also show items that have no price");
        TrueSizes = Config.Bind(
            "List",
            "TrueSizes",
            false,
            "Off: one cell for every item. On: every item in its real size, packed like a stash");
        CanGive = Config.Bind(
            "General",
            "Cheats",
            true,
            "Give, duplicate and use player controls. Off keeps lookups only. Console command cheats 1 or cheats 0.");
        ClickGives = Config.Bind(
            "Give",
            "LeftClickGives",
            true,
            "On: a left click gives the item. Off: it shows how to get it. The switch in the panel changes this, so the last choice is remembered");
        Ground = Config.Bind(
            "Give",
            "NoRoomOnTheGround",
            true,
            "On: what does not fit into the bags lies in front of the player. Off: only a notice");
        KeyFlip = Config.Bind(
            "Keys",
            "StashOrJei",
            KeyCode.Q,
            "Inventory open: changes the right side between stash or loot and JEI. None turns the key off");
        KeyGet = Config.Bind(
            "Keys",
            "HowToGet",
            KeyCode.G,
            "Pointer on an item: how to get it. Also works on items in the inventory");
        KeyUse = Config.Bind(
            "Keys",
            "UsedFor",
            KeyCode.U,
            "Pointer on an item: what it is for. Also works on items in the inventory");
        KeyStar = Config.Bind("Keys", "Favorite", KeyCode.B, "Pointer on an item: favorite on or off");
        KeyLinked = Config.Bind(
            "Keys",
            "LinkedSearch",
            KeyCode.None,
            "Pointer on an item: everything that fits on it, and everything it fits on");
        KeyNeeded = Config.Bind("Keys", "RequiredSearch", KeyCode.None, "Pointer on an item: everything it can be bartered for");
        Budget = Config.Bind(
            "Speed",
            "MillisecondsPerFrame",
            2.5f,
            new ConfigDescription(
                "Time the browser may take in one frame while it loads",
                new AcceptableValueRange<float>(.5f, 10f)));
        PlayerCare.Default = Config.Bind(
            "General",
            "Starting protection",
            PlayerCare.StartMode.Auto,
            "God mode setting at the start of a solo raid or when cheats turn back on. Auto changes nothing until you press the button. The button only counts for this session. No other mod is needed.");
        WalkSettings.Bind(Config);
        var slow = Config.Bind(
            "Debug",
            "SlowFrames",
            false,
            "Logs every frame over 20 ms and what JEI did in it. Only for bug hunting");
        Meter.On = slow.Value;
        slow.SettingChanged += (_, _) => Meter.On = slow.Value;
        Ahead.Start();
        Controls.Start();
        foreach (var extra in new ModulePatch[]
        {
            new StashClosePatch(),
            new BrowserCommandPatch()
        }

        )
        {
            try
            {
                extra.Enable();
                patches.Add(extra);
            }
            catch (Exception error)
            {
                Runner.Trouble(extra.GetType().Name, error);
            }
        }

        if (CanGive.Value && On.Value)
            CheatHooks.Start();
        AddComponent<Runner>();
    }

    public override bool Unload()
    {
        Tidy.All(
            Runner.Trouble,
            ("controls", Controls.Dispose),
            ("close", Panel.Close),
            ("pictures", Album.End),
            ("giving", CheatHooks.End),
            ("patches", () =>
        {
            foreach (var modulePatch in patches)
                modulePatch.Disable();
        }));
        return base.Unload();
    }
}

// the one thing that runs every frame
public class Runner : MonoBehaviour
{
    public Runner(IntPtr p) : base(p)
    {
    }

    static readonly List<IEnumerator> jobs = new();
    static readonly Faults faults = new();
    static readonly Dictionary<string, int> told = new();
    static double Now => Time.realtimeSinceStartupAsDouble;

    internal static void Start(IEnumerator job) => jobs.Add(job);
    internal static Func<bool> Clock(float ms)
    {
        var t = Stopwatch.GetTimestamp();
        var end = t + (long)(ms * Stopwatch.Frequency / 1000);
        return () => Stopwatch.GetTimestamp() < end;
    }

    // all parts of JEI together may take this much of one frame. Whoever comes late gets what is left, one step at least
    internal const float Most = 5;
    static long began;
    internal static Func<bool> Share(float ms)
    {
        var now = Stopwatch.GetTimestamp();
        var end = Math.Min(now + (long)(ms * Stopwatch.Frequency / 1000), began + (long)(Most * Stopwatch.Frequency / 1000));
        return () => Stopwatch.GetTimestamp() < end;
    }

    // into the log, the first few of every kind. Never stops anything
    internal static void Trouble(string where, Exception e) => Trouble(where, e?.ToString());
    internal static void Trouble(string where, string why)
    {
        var kind = where.Split(' ')[0];
        var n = told[kind] = told.GetValueOrDefault(kind) + 1;
        if (n <= 5)
            Plugin.L.LogWarning($"{where}: {why}");
        if (n == 5)
            Plugin.L.LogWarning($"{kind}: more of these are not logged, there may be many");
    }

    internal static bool Rests(string job) => faults.Rests(job, Now);
    // a job that fails again and again rests for a while and is tidied up, the others go on
    static void Do(string job, Action run, Action tidy)
    {
        if (faults.Rests(job, Now))
            return;
        var clock = Plugin.Clock;
        try
        {
            run();
            Plugin.Time(job, clock);
        }
        catch (Exception error)
        {
            Trouble(job, error);
            if (!faults.Fault(job, Now))
                return;
            Plugin.L.LogWarning($"{job}: too many faults, rests for {Faults.Rest} s");
            tidy?.Invoke();
        }
    }

    void Update()
    {
        began = Stopwatch.GetTimestamp();
        if (Plugin.Meter.Begin(Time.frameCount, Time.unscaledDeltaTime * 1000, Plugin.Meter.On ? GC.CollectionCount(0) : 0)is { } line)
            Plugin.L.LogInfo(line);
        Do("controls", Controls.Tick, Controls.Suspend);
        Do("flip", Flip.Tick, null);
        Do("protection warmup", Controls.Warmup, null);
        if (Controls.Enabled)
        {
            Do("shortcuts", ShortcutGuard.Step, null);
            if (StashLookup.Attached)
            {
                var clock = Plugin.Clock;
                try
                {
                    StashLookup.Tick();
                }
                catch (Exception error)
                {
                    Panel.Close();
                    Trouble("stash", error);
                }

                Plugin.Time("stash", clock);
            }

            Do("symbols", InventorySymbols.Idle, null);
            Do("data", Data.Tick, null);
            Do("preset list", PresetLibrary.Tick, null);
            if (!StashLookup.Native)
                Do("pictures", Album.Tick, Album.Pause);
        }

        for (var i = jobs.Count - 1; i >= 0; i--)
        {
            var go = false;
            try
            {
                go = jobs[i].MoveNext();
            }
            catch (Exception errorE)
            {
                Trouble("job", errorE);
            }

            if (!go)
                jobs.RemoveAt(i);
        }

        if (Controls.Enabled)
        {
            Do("panel", Panel.Tick, Panel.Close);
            Do("note", Notes.Tick, Notes.Drop);
        }
    }

    void LateUpdate()
    {
        if (Controls.Enabled && Panel.Showing)
            Do("caret", Panel.Late, null);
        Plugin.Meter.Late();
    }

    void OnEnable() => Controls.Resume();
    void OnDisable() => Controls.Suspend();
}
