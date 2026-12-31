using System;
using System.IO;
using System.Reflection;
using BepInEx;
using Comfort.Common;
using EFT;
using EFT.InventoryLogic;
using EFT.UI;
using EFT.UI.DragAndDrop;
using HarmonyLib;
using SPTushonka.Reflection.Patching;
using UnityEngine;

namespace XicarusJei;

// One pair of settings, shared by the console, the F12 configuration manager, input and giving.
internal static class Controls
{
    static Browser B => Data.Browser;

    static readonly FillChoices choices = new();
    internal static FillPanel Fill { get; private set; }
    static string FileName => Path.Combine(Plugin.Home, "loads.json");

    static string shown;
    internal static long Epoch { get; private set; }

    static bool walking, started, ignoreSave, suspended;
    internal static bool Enabled => started && !suspended && Plugin.On.Value;
    internal static bool Allowed => Enabled && !StashLookup.Attached && Plugin.CanGive.Value;
    static bool StashServer => Data.Gives && !B.NoServer;
    internal static bool StashAllowed => Enabled && StashLookup.Attached && Plugin.CanGive.Value && StashServer;
    internal static bool AnyGiving => Allowed || StashAllowed;
    internal static bool CanCopy
        => CheatHooks.Copies
            && NativeFirst.Copies(
                AnyGiving,
                Panel.Visible && B.Shown,
                Hand.Pending
                    || StashGrant.Carrying
                    || Panel.Typing
                    || Flip.NativeBusy
                    || ConsoleOpen
                    || SettingsOpen
                    || !Application.isFocused,
                false);

    // another mod has a console command with this name. Then that one runs
    internal static bool Taken(string command)
    {
        try
        {
            var all = ConsoleScreen.Processor?._root?.Children;
            for (var i = 0; i < (all?.Count ?? 0); i++)
                if (all[i]?.Names is { } names)
                    foreach (var name in names)
                        if (string.Equals(name, command, StringComparison.OrdinalIgnoreCase))
                            return true;
        }
        catch (Exception error)
        {
            Runner.Trouble("commands", error);
        }

        return false;
    }

    internal static bool ConsoleOpen
    {
        get
        {
            try
            {
                return MonoBehaviourSingleton<PreloaderUI>.Instance?.Console?.IsConsoleVisible == true;
            }
            catch
            {
                return false;
            }
        }
    }

    // the window of the settings (F12) is open. It draws in another way than the game, so the game does not know that something
    // is typed there
    internal static bool SettingsOpen
    {
        get
        {
            try
            {
                return (settings ??= FindSettings())();
            }
            catch
            {
                settings = () => false;
                return false;
            }
        }
    }

    static Func<bool> settings;
    // nobody types anywhere, so a key of JEI can count
    internal static bool KeysFree
        => Allowed && Application.isFocused && !ConsoleOpen && !SettingsOpen && !Panel.Typing && !Flip.Writing;

    // a key of the open browser that takes this press
    internal static bool Uses(Combo held)
    {
        if (!Panel.Visible || !B.Shown)
            return false;
        var key = (KeyCode)held.Key;
        return key == Plugin.KeyLinked.Value
            || key == Plugin.KeyNeeded.Value
            || key == Plugin.KeyGet.Value
            || key == Plugin.KeyUse.Value
            || key == Plugin.KeyStar.Value
            || key is KeyCode.PageUp or KeyCode.PageDown or KeyCode.Backspace
            || key == KeyCode.F && held.Ctrl;
    }

    // the key that opens it. Read anew, as it can be changed there
    internal static KeyCode SettingsKey
    {
        get
        {
            try
            {
                if (!BepInEx.Unity.IL2CPP.IL2CPPChainloader.Instance.Plugins.TryGetValue(
                    "com.bepis.bepinex.configurationmanager",
                    out var info)
                    || info.Instance is not { } window)
                    return KeyCode.None;
                var entry = window.GetType().GetField(
                    "_keybind",
                    BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)?.GetValue(window)
                    as BepInEx.Configuration.ConfigEntryBase;
                return entry?.BoxedValue is { } key && key.GetType().GetProperty("MainKey")?.GetValue(key)is KeyCode code
                    ? code
                    : KeyCode.None;
            }
            catch
            {
                return KeyCode.None;
            }
        }
    }

    static Func<bool> FindSettings()
    {
        if (BepInEx.Unity.IL2CPP.IL2CPPChainloader.Instance.Plugins.TryGetValue(
            "com.bepis.bepinex.configurationmanager",
            out var info)
            && info.Instance is { } window
            && window.GetType().GetProperty("DisplayingWindow")?.GetMethod is { } get
            && get.ReturnType == typeof(bool))
            return get.CreateDelegate<Func<bool>>(window);
        return () => false;
    }

    static void Save()
    {
        if (ignoreSave)
            return;
        try
        {
            var path = FileName;
            Directory.CreateDirectory(Plugin.Home);
            File.WriteAllText(path + ".new", choices.Serialize());
            File.Move(path + ".new", path, true);
        }
        catch (Exception error)
        {
            ignoreSave = true;
            Runner.Trouble("persist loadouts", error);
            B.Say(false, "Load choices will last for this session only");
        }
    }

    internal static void Start()
    {
        if (started)
            return;
        try
        {
            if (File.Exists(FileName))
                choices.Read(File.ReadAllText(FileName));
        }
        catch (Exception error)
        {
            ignoreSave = true;
            Runner.Trouble("read loadouts", error);
        }

        Fill = new FillPanel(B, ItemOptions.For, choices, Save);
        Fill.Variant = e =>
        {
            try
            {
                return ItemOptions.ForPreset(PresetFactory.Bare(e, false));
            }
            catch (Exception x)
            {
                Runner.Trouble("build feed", x);
                return null;
            }
        };
        B.AskBuilds = PresetLibrary.Ask;
        B.MenuOpened = Fill.Prepare;
        B.ExtraMenu = Fill.Draw;
        B.Choose = Fill.Pick;
        B.Middle = Middle;
        B.SetBar(ControlStrip.Height, Draw);
        B.FlipKey = Flip.Word;
        Plugin.KeyFlip.SettingChanged += FlipKey;
        Pictures.Source = InventorySymbols.Of;
        ControlStrip.Native = key => InventorySymbols.Of(key) != null;
        Plugin.On.SettingChanged += Settings;
        Plugin.CanGive.SettingChanged += Settings;
        started = true;
        suspended = false;
        B.Cheats = AnyGiving;
    }

    // the main menu with no window open
    internal static bool MainMenu()
    {
        if (StashLookup.Attached || Panel.Showing)
            return false;
        if (Singleton<GameWorld>.Instantiated && Singleton<GameWorld>.Instance?.TryCast<HideoutGameWorld>() == null)
            return false;
        var common = MonoBehaviourSingleton<CommonUI>.Instance;
        if (common == null || common.MenuScreen == null)
            return false;
        var screen = common.MenuScreen;
        // MenuScreen also hosts reconnect and raid screens.
        return screen.isActiveAndEnabled
            && screen.gameObject.activeInHierarchy
            && screen.ScreenController?.TryCast<MenuScreen.MainMenuScreenController>() != null;
    }

    internal static string Retry() => PlayerCare.Retry(Enabled && MainMenu());
    internal static void Warmup()
    {
        bool wanted = Plugin.On.Value && Plugin.CanGive.Value;
        // Switched off and on again within a few seconds: the hooks stay and nothing stutters. They let everything through
        // meanwhile.
        if (wanted)
            offSince = -1;
        else if (offSince < 0)
            offSince = Time.realtimeSinceStartupAsDouble;
        if (!wanted && Time.realtimeSinceStartupAsDouble - offSince < 5)
            return;
        bool deaf = wanted && WalkMode.Deaf;
        bool hooks = CheatHooks.Waits(wanted), walk = !wanted && WalkMode.Hooked;
        if (!deaf && !hooks && !walk && !PlayerCare.Preparing(wanted))
            return;
        bool menu = MainMenu();
        bool quiet = menu && !ConsoleOpen && !SettingsOpen && !Input.anyKey && Time.unscaledDeltaTime < .125f;
        if (deaf && WalkMode.Listen(quiet))
            return;
        if (hooks && (wanted || quiet))
        {
            CheatHooks.Step(wanted, quiet);
            return;
        }

        if (walk && quiet)
        {
            WalkMode.Dispose();
            return;
        }

        PlayerCare.Warm(wanted, menu, quiet, Time.frameCount, Time.realtimeSinceStartupAsDouble);
    }

    static bool changing;
    static double offSince = -1;
    static void Timed(long started, string source)
    {
        double ms = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        string message = $"JEI cheats {(Plugin.CanGive.Value ? 1 : 0)} {source}: {ms:F2} ms";
        if (ms >= 5)
            Plugin.L?.LogWarning(message);
        else
            Plugin.L?.LogInfo(message);
    }

    internal static void SetCheats(bool value)
    {
        if (changing || value == Plugin.CanGive.Value)
            return;
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        changing = true;
        try
        {
            Plugin.CanGive.Value = value;
        }
        finally
        {
            changing = false;
            Timed(started, "toggle");
        }
    }

    static void FlipKey(object sender, EventArgs e) => B.FlipKey = Flip.Word;
    static void Settings(object sender, EventArgs e)
    {
        bool measure = !changing && ReferenceEquals(sender, Plugin.CanGive);
        long start = measure ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
        try
        {
            B.Cheats = AnyGiving;
            if (!Allowed)
            {
                Interrupt();
                try
                {
                    WalkMode.Stop();
                }
                catch (Exception x)
                {
                    Runner.Trouble("end walk", x);
                }
            }

            if (!Enabled)
                Album.Pause();
            if (ReferenceEquals(sender, Plugin.On) || !Enabled)
                Panel.Switch();
            if (AnyGiving)
                B.SetGiving(Plugin.ClickGives.Value);
            B.Touch();
            PlayerCare.Tick(Enabled, Allowed);
        }
        catch (Exception x)
        {
            if (!Allowed)
                PlayerCare.Stop();
            Runner.Trouble("mode switch", x);
            if (!Enabled)
                Panel.Close();
        }
        finally
        {
            if (measure)
                Timed(start, "setting callback");
        }
    }

    internal static void Interrupt()
    {
        Epoch++;
        StashGrant.Cancel();
        Pointer.Cancel();
        Panel.ForgetGrip();
        B.CloseMenu();
        Fill?.Clear();
    }

    internal static void Suspend()
    {
        suspended = true;
        B.Cheats = false;
        Tidy.All(
            Runner.Trouble,
            ("stop giving", Interrupt),
            ("pause pictures", Album.Pause),
            ("end flight", WalkMode.Stop),
            ("end protection", PlayerCare.Stop),
            ("trash", Trash.End),
            ("close browser", Panel.Close),
            ("icons", InventorySymbols.Clear));
    }

    internal static void Dispose()
    {
        if (!started)
            return;
        Plugin.KeyFlip.SettingChanged -= FlipKey;
        Plugin.On.SettingChanged -= Settings;
        Plugin.CanGive.SettingChanged -= Settings;
        Suspend();
        started = false;
        Pictures.Source = null;
        ControlStrip.Native = _ => false;
        Tidy.All(
            Runner.Trouble,
            ("shortcuts", ShortcutGuard.End),
            ("walk", WalkMode.Dispose),
            ("protection", PlayerCare.Dispose),
            ("caret", SearchCaret.Forget),
            ("remove browser", Panel.Discard));
    }

    internal static void Resume()
    {
        if (!started || !suspended)
            return;
        suspended = false;
        Settings(Plugin.On, EventArgs.Empty);
    }

    internal static void Tick()
    {
        if (!started || suspended)
            return;
        Hand.TrackButtons();
        StashGrant.Tick();
        Trash.Tick();
        if (B.Cheats != AnyGiving)
        {
            if (StashLookup.Attached && !StashServer)
                Interrupt();
            B.Cheats = AnyGiving;
            if (StashAllowed)
                B.SetGiving(Plugin.ClickGives.Value);
        }

        try
        {
            if (WalkMode.Asked())
                Run("Noclip", WalkKey, Tell);
        }
        catch (Exception error)
        {
            Runner.Trouble("noclip key", error);
        }

        bool walkingBefore = WalkMode.Active;
        try
        {
            WalkMode.Tick(
                Allowed,
                walkingBefore && (Panel.Visible || ConsoleOpen || !Application.isFocused),
                walkingBefore && SettingsOpen);
        }
        catch (Exception error)
        {
            Runner.Trouble("walk", error);
            WalkMode.Stop();
        }

        try
        {
            PlayerCare.Tick(Enabled, Allowed);
        }
        catch (Exception error)
        {
            Runner.Trouble("protection", error);
            PlayerCare.Stop();
        }

        if (walking != WalkMode.Active || shown != PlayerCare.State)
        {
            walking = WalkMode.Active;
            shown = PlayerCare.State;
            B.Touch();
        }
    }

    static void Draw(Canvas c, float x, float y, float width)
    {
        if (StashLookup.Attached)
        {
            ControlStrip.Stash(c, x, y, width, StashAllowed, B.Giving, () =>
            {
                if (Enabled && StashServer)
                    SetCheats(!Plugin.CanGive.Value);
            }, B.NoServer ? "JEI server unavailable" : !Data.Gives ? "Giving is off on this server" : null);
            return;
        }

        ControlStrip.Draw(
            c,
            x,
            y,
            width,
            Allowed,
            PlayerCare.State,
            WalkMode.Active,
            WalkMode.Active ? WalkSettings.TipOn : WalkSettings.TipOff,
            () =>
        {
            if (Enabled)
                SetCheats(!Plugin.CanGive.Value);
        }, () => Run("God mode", PlayerCare.Cycle), () => Run("Noclip", ToggleWalk), () => Run(
            "Energy",
            (out string message) => PlayerCare.Refill(false, out message)), () => Run(
                "Hydration",
                (out string message) => PlayerCare.Refill(true, out message)), () => Run("Health", PlayerCare.Heal));
    }

    delegate bool Click(out string message);
    static bool ToggleWalk(out string message) => Walk(false, out message);
    static bool WalkKey(out string message) => Walk(!Panel.Visible, out message);
    static bool Walk(bool key, out string message)
    {
        var was = WalkMode.Active;
        var now = WalkMode.Toggle(out message, key);
        if (now)
            message = ("Noclip on. " + message).Trim();
        return was != now;
    }

    // the same words as after the button, also when the browser is not there to say them
    internal static void Tell(bool ok, string text)
    {
        if (Panel.Visible && B.Shown)
            B.Say(ok, text);
        else if (ok)
            EFT.Communications.NotificationManager.DisplayMessageNotification(text);
        else
            EFT.Communications.NotificationManager.DisplayWarningNotification(text);
    }

    static void Run(string what, Click act, Action<bool, string> say = null)
    {
        if (!Allowed)
            return;
        say ??= B.Say;
        try
        {
            var ok = act(out var msg);
            B.Touch();
            if (!string.IsNullOrEmpty(msg))
                say(ok, msg);
        }
        catch (Exception error)
        {
            Runner.Trouble(what, error);
            say(false, what + " does not work right now");
        }
    }

    internal static void NumberKeys()
    {
        if (!AnyGiving || Fill?.Typing != true || ConsoleOpen || SettingsOpen || !Application.isFocused)
            return;
        if (Input.GetKeyDown(KeyCode.Escape))
        {
            Fill.CancelEdit();
            return;
        }

        var text = Input.inputString;
        var back = Input.GetKeyDown(KeyCode.Backspace);
        var done = Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter);
        if (back || done || !string.IsNullOrEmpty(text))
            Fill.Edit(text, back, done);
    }

    static void Middle(Entry entry)
    {
        if (!AnyGiving)
        {
            B.Show(entry, Side.Use);
            return;
        }

        if (!B.CanLift(entry) || entry.Kind != "item" || !Panel.Visible)
            return;
        var wish = new Wish
        {
            Id = entry.Id,
            Name = entry.Short,
            Many = true,
            Placed = true
        };
        Fill.Pick(entry, wish);
        Copy(wish);
    }

    // true: something hangs on the pointer now
    internal static bool Copy(Wish wish)
    {
        if (!CanCopy)
            return false;
        // refused for an item of the game's own list: the click is the game's
        if (Pointer.Blocked()is { } reason)
        {
            if (wish.Copy == null)
                B.Say(false, reason);
            return false;
        }

        B.CloseMenu();
        Panel.ForgetGrip();
        Pointer.Start(wish, r =>
        {
            if (!string.IsNullOrEmpty(r.Text))
                B.Say(r.Ok, r.Text);
        });
        return Hand.Pending || StashGrant.Carrying;
    }
}

// Patch only the string overload. Unknown game commands go through unchanged.
sealed class BrowserCommandPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
        => AccessTools.Method(typeof(ConsoleScreen), nameof(ConsoleScreen.TryCommand), new[] { typeof(string) });
    [PatchPrefix]
    static bool Prefix(ConsoleScreen __instance, string __0)
    {
        var command = ToggleCommand.Parse(__0);
        if (command.Name == ControlName.None || command.Name == ControlName.Cheats && !command.Long && Controls.Taken("cheats"))
            return true;
        try
        {
            var setting = command.Name == ControlName.Browser ? Plugin.On : Plugin.CanGive;
            if (command.Name == ControlName.Browser
                && string.Equals(__0?.Trim().TrimStart('!'), "jei retry", StringComparison.OrdinalIgnoreCase))
            {
                ConsoleScreen.Log(Controls.Retry());
            }
            else if (command.Value is bool value)
            {
                if (command.Name == ControlName.Cheats)
                    Controls.SetCheats(value);
                else
                    setting.Value = value;
                ConsoleScreen.Log(command.Word
                    + " "
                    + (setting.Value ? "1" : "0")
                    + (command.Name == ControlName.Cheats && !Plugin.On.Value ? " (JEI is disabled)" : ""));
            }
            else
                ConsoleScreen.Log(command.Word + " 1 / " + command.Word + " 0");
            var history = __instance._inputs;
            if (history != null
                && (history.Count == 0 || !string.Equals(history[history.Count - 1], __0, StringComparison.OrdinalIgnoreCase)))
                history.Add(__0);
            var input = __instance._enterCommandField;
            if (input != null && __instance.IsConsoleVisible)
            {
                input.text = "";
                input.ActivateInputField();
                input.Select();
                __instance.HideAutoComplete();
            }
        }
        catch (Exception error)
        {
            Runner.Trouble("console", error);
        }

        return false;
    }
}

// Called for a searched inventory view after Tarkov has determined this is the middle button.
// Returning true to the caller prevents the original Fold/Examine/CheckMagazine actions.
sealed class BrowserCopyPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(ItemView), nameof(ItemView.ExecuteMiddleClick));
    [PatchPrefix]
    static bool Prefix(ItemView __instance, ref bool __result)
    {
        if (!NativeFirst.Runs(() => Take(__instance), e => Runner.Trouble("duplicate", e)))
        {
            __result = true;
            return false;
        }

        return true;
    }

    static bool Take(ItemView view)
    {
        if (!Controls.CanCopy || Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift))
            return false;
        if (view == null
            || !view.IsSearched
            || !view.gameObject.activeInHierarchy
            || Panel.Owns(view.transform)
            || view.Item is not { } source
            || source.CurrentAddress == null)
            return false;
        if (view.GetComponentInParent<GridView>() == null && view.GetComponentInParent<SlotView>() == null)
            return false;
        // quest items, dogtags and what is not looked at yet cannot be made again
        if (source.QuestItem
            || source.UnlimitedCount
            || source.TryCast<UnknownItem>() != null
            || source.TryCast<InventoryEquipment>() != null
            || source.GetItemComponent<DogtagComponent>() != null)
            return false;
        if (StashLookup.Attached && !StashGrant.OnPanel(view))
            return false;
        var id = source.TemplateId.ToString();
        return !Data.Broken(id)
            && Controls.Copy(new Wish { Id = id, Name = Words.Of("item:" + id), Copy = source, Many = true, Placed = true });
    }
}

// Consume only the mouse press which placed or canceled a pending creative copy.
// The release must not quick-equip, move or reopen a context menu on the original.
sealed class PlacementClick : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(ItemView), nameof(ItemView.OnClick));
    [PatchPrefix]
    static bool Prefix(UnityEngine.EventSystems.PointerEventData.InputButton __0)
    {
        try
        {
            return !StashGrant.Owns((int)__0) && !Hand.Owns((int)__0);
        }
        catch (Exception error)
        {
            Runner.Trouble("placement click", error);
            return true;
        }
    }
}

sealed class PlacementDrag : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(ItemView), nameof(ItemView.OnBeginDrag));
    [PatchPrefix]
    static bool Prefix(UnityEngine.EventSystems.PointerEventData __0)
    {
        try
        {
            return __0 == null || !StashGrant.Owns((int)__0.button) && !Hand.Owns((int)__0.button);
        }
        catch (Exception error)
        {
            Runner.Trouble("placement drag", error);
            return true;
        }
    }
}
