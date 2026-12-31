using System;
using System.Collections.Generic;
using System.Reflection;
using Comfort.Common;
using EFT;
using EFT.HealthSystem;
using EFT.InventoryLogic;
using HarmonyLib;
using SPTushonka.Reflection.Patching;
using UnityEngine;

namespace XicarusJei;

// The game's own damage settings stay untouched. This lease exists for one living solo player.
internal static class PlayerCare
{
    static IntPtr world, player, health, controller;
    static ProtectionTurn turn;
    static Defense mode => turn?.Mode ?? Defense.Vanilla;
    // what counts for a hit. The option of the flight only lies over the chosen mode and changes nothing of it
    static Defense now => WalkMode.Shielded ? Defense.God : portBlocked ? Defense.Vanilla : mode;
    internal static bool Ready => ready;

    static bool portBlocked, ready, cleanWarned, readWarned;
    static float filterAt;
    internal enum StartMode
    {
        Auto,
        Vanilla,
        God,
        OneHP
    }

    internal static BepInEx.Configuration.ConfigEntry<StartMode> Default;
    static readonly List<ModulePatch> patches = new();
    internal static string State => failed || portBlocked ? "Check log" : !ready ? "Menu" : (turn?.Seen ?? Defense.Vanilla) switch
    {
        Defense.God => "God",
        Defense.LastHit => "1 HP",
        _ => "Vanilla"
    };

    static Player Current(out IntPtr raid)
    {
        raid = IntPtr.Zero;
        if (!Singleton<GameWorld>.Instantiated)
            return null;
        var gameWorld = Singleton<GameWorld>.Instance;
        if (gameWorld == null || gameWorld.TryCast<HideoutGameWorld>() != null)
            return null;
        var player = gameWorld.MainPlayer;
        if (player == null
            || !player.IsYourPlayer
            || player.IsAI
            || player.InventoryController?.TryCast<Player.SinglePlayerInventoryController>() == null
            || player.HealthController is not { IsAlive: true }
            || player.ActiveHealthController == null)
            return null;
        raid = gameWorld.Pointer;
        return player;
    }

    const int HookCount = 8;
    static bool failed, retried, retryQueued;
    static int cleanAt = -1, lastFrame = -1;
    static double quietSince = -1, after;
    // something is left to do in a quiet moment of the main menu: the hooks come with the cheats and go with them
    internal static bool Preparing(bool wanted) => wanted ? !ready && (!failed || cleanAt >= 0 || retryQueued) : patches.Count > 0;

    static Type FindPort()
    {
        // Only a plugin that runs decides about damage too. A file or a type that is only there does not
        var loader = BepInEx.Unity.IL2CPP.IL2CPPChainloader.Instance;
        return loader != null && loader.Plugins.TryGetValue("com.hazelify.deminvincibility", out var info)
            ? info?.Instance?.GetType()
            : null;
    }

    // An ordinary ModulePatch.Enable is synchronous. Run at most one per quiet main menu
    // frame and never on the button path. The prefixes return vanilla until all are ready.
    static ModulePatch Hook(int i) => i switch
    {
        0 => new HealthHit(),
        1 => new HealthDelta(),
        2 => new LimbBreak(),
        3 => new Fracture(),
        4 => new LethalHit(),
        5 => new ArmorWear(),
        6 => new BlastWear(),
        7 => new ContactEffect(),
        _ => throw new InvalidOperationException("Invalid protection hook")};
    static void Fault(Exception e)
    {
        ready = false;
        failed = true;
        cleanAt = patches.Count - 1;
        Plugin.L?.LogWarning($"JEI protection: 0/{HookCount} active. Use jei retry in the main menu.");
        Runner.Trouble("Protection hooks", e);
    }

    internal static string Retry(bool menu)
    {
        if (!menu)
            return "Open the main menu first";
        if (ready)
            return "God mode is ready";
        if (!failed)
            return "God mode is getting ready";
        if (retried)
            return "jei retry was already used";
        retried = retryQueued = true;
        return "Trying god mode again. Close the console";
    }

    internal static void Warm(bool wanted, bool menu, bool quiet, int frame, double now)
    {
        if (!Preparing(wanted) || frame == lastFrame)
            return;
        lastFrame = frame;
        if (!menu
            || !quiet
            || (Singleton<GameWorld>.Instantiated && Singleton<GameWorld>.Instance?.TryCast<HideoutGameWorld>() == null))
        {
            quietSince = -1;
            return;
        }

        if (quietSince < 0)
        {
            quietSince = now;
            return;
        }

        if (now - quietSince < .45 || now < after)
            return;
        after = now + .045;
        // Rollback is also sliced, including a hook that threw halfway through Enable.
        if (cleanAt >= 0)
        {
            int i = cleanAt--;
            try
            {
                patches[i].Disable();
                patches.RemoveAt(i);
            }
            catch (Exception error)
            {
                Runner.Trouble("clear protection", error);
            }

            return;
        }

        if (!wanted)
        {
            // cheats are off: one hook less in every quiet frame, until nothing of it is left
            ready = false;
            var last = patches[^1];
            patches.RemoveAt(patches.Count - 1);
            try
            {
                last.Disable();
            }
            catch (Exception error)
            {
                Runner.Trouble("clear protection", error);
            }

            if (patches.Count == 0)
            {
                failed = false;
                Plugin.L?.LogInfo("JEI protection: all hooks removed");
            }

            return;
        }

        if (failed)
        {
            if (!retryQueued)
                return;
            retryQueued = false;
            if (patches.Count > 0)
            {
                Plugin.L?.LogWarning("JEI protection: rollback incomplete, retry canceled");
                return;
            }

            failed = false;
        }

        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        int index = patches.Count;
        string label = "create";
        try
        {
            var patch = Hook(index);
            label = patch.GetType().Name;
            patches.Add(patch);
            patch.Enable();
            if (patches.Count == HookCount)
                ready = true;
        }
        catch (Exception error)
        {
            Fault(error);
        }
        finally
        {
            var ms = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            string line = $"JEI hook {index + 1}/{HookCount} {label}: {ms:F2} ms" + (failed ? " failed" : "");
            if (ms >= 50 || failed)
                Plugin.L?.LogWarning(line);
            else
                Plugin.L?.LogInfo(line);
        }

        if (ready)
            Plugin.L?.LogInfo($"JEI protection: {HookCount}/{HookCount} hooks active");
    }

    static void Unpatch()
    {
        ready = false;
        for (var i = patches.Count - 1; i >= 0; i--)
            try
            {
                patches[i].Disable();
                patches.RemoveAt(i);
            }
            catch (Exception error)
            {
                Runner.Trouble("clear protection", error);
            }
    }

    static void Block()
    {
        // Never select Vanilla as recovery. It deliberately suppresses the other mod.
        portBlocked = true;
        try
        {
            turn?.End();
        }
        catch (Exception error)
        {
            Runner.Trouble("restore 1 HP", error);
        } // Keep the binding for Stop to retry.
    }

    static Defense? Initial() => Default?.Value switch
    {
        StartMode.Vanilla => Defense.Vanilla,
        StartMode.God => Defense.God,
        StartMode.OneHP => Defense.LastHit,
        _ => null // Auto: nothing is touched before the button is pressed
    };
    static bool Choose(Action<ProtectionTurn> how)
    {
        if (!ready || turn == null)
        {
            Block();
            return false;
        }

        try
        {
            how(turn);
            filterAt = 0;
            cleanWarned = readWarned = false;
            return true;
        }
        catch (Exception error)
        {
            Block();
            Runner.Trouble("1 HP compatibility", error);
            return false;
        }
    }

    static void Filter(ActiveHealthController h)
    {
        // Use the game's own classification. Desirable and permanent effects stay in place.
        if (mode != Defense.God || h == null || Time.unscaledTime < filterAt)
            return;
        filterAt = Time.unscaledTime + .12f;
        // when the cleaning fails once, the hits are still kept away
        try
        {
            h.RemoveNegativeEffects(EBodyPart.Common);
            cleanWarned = false;
        }
        catch (Exception error)
        {
            filterAt = Time.unscaledTime + .5f;
            if (!cleanWarned)
                Runner.Trouble("negative effects", error);
            cleanWarned = true;
        }
    }

    static bool Matches(Player p, IntPtr w)
        => p != null
            && w != IntPtr.Zero
            && w == world
            && player == p.Pointer
            && health == p.ActiveHealthController.Pointer
            && controller == p.InventoryController.Pointer;
    internal static void Tick(bool enabled, bool cheats)
    {
        if (!ready || !enabled || !cheats)
        {
            if (world != IntPtr.Zero || turn != null)
                Stop();
            return;
        }

        var playerP = Current(out var w);
        if (playerP == null)
        {
            if (world != IntPtr.Zero || turn != null)
                Stop();
            return;
        }

        if (!Matches(playerP, w))
        {
            Stop();
            world = w;
            player = playerP.Pointer;
            health = playerP.ActiveHealthController.Pointer;
            controller = playerP.InventoryController.Pointer;
            try
            {
                turn = new ProtectionTurn(FindPort());
                Choose(t => t.Start(Initial()));
            }
            catch (Exception error)
            {
                Block();
                Runner.Trouble("unsupported 1 HP port", error);
            }
        }

        Filter(playerP.ActiveHealthController);
    }

    internal static bool Cycle(out string message)
    {
        if (!ready)
        {
            message = failed
                ? "God mode does not work right now. Type jei retry in the console at the main menu"
                : "God mode is getting ready. Wait at the main menu";
            return false;
        }

        message = "God mode needs a solo raid";
        if (!Controls.Allowed || Current(out var w)is not { } player)
            return false;
        Tick(true, true);
        if (w != world || health == IntPtr.Zero)
            return false;
        if (portBlocked || !Choose(t => t.Next()))
        {
            message = "God mode does not work right now. Check the log";
            return false;
        }

        Filter(player.ActiveHealthController);
        message = mode == Defense.God ? "God mode on" : mode == Defense.LastHit ? "1 HP mode on" : "Vanilla damage";
        return true;
    }

    internal static bool Refill(bool water, out string message)
    {
        var player = Current(out _);
        message = "Available in a solo raid";
        if (!Controls.Allowed || player == null)
            return false;
        var activeHealthController = player.ActiveHealthController;
        var before = water ? activeHealthController.Hydration : activeHealthController.Energy;
        var add = ProtectionRules.Missing(before.Current, before.Maximum);
        if (add > 0)
        {
            if (water)
                activeHealthController.ChangeHydration(add, null);
            else
                activeHealthController.ChangeEnergy(add, null);
        }

        var after = water ? activeHealthController.Hydration : activeHealthController.Energy;
        message = (water ? "Hydration " : "Energy ") + $"{after.Current:0.#} / {after.Maximum:0.#}";
        return after.Maximum > 0 && after.Current >= after.Maximum - .01f;
    }

    const int Parts = 7; // head to right leg, without Common
    internal static bool Heal(out string message)
    {
        var player = Current(out _);
        message = "Available in a solo raid";
        if (!Controls.Allowed || player == null)
            return false;
        var activeHealthController = player.ActiveHealthController;
        for (var i = 0; i < Parts; i++)
        {
            var part = (EBodyPart)i;
            // The game's own way back for a lost limb. 1: without the loss of an operation. Then it has 1 HP.
            if (activeHealthController.IsBodyPartDestroyed(part) && !activeHealthController.RestoreBodyPart(part, 1f))
                activeHealthController.FullRestoreBodyPart(part);
        }

        Mend(activeHealthController);
        for (var i = 0; i < Parts; i++)
        {
            var part = (EBodyPart)i;
            var valueStruct = activeHealthController.GetBodyPartHealth(part, false);
            var add = ProtectionRules.Missing(valueStruct.Current, valueStruct.Maximum);
            if (add > 0)
                activeHealthController.ChangeHealth(part, add, DamageHelper.UndefinedDamage);
        }

        var all = activeHealthController.GetBodyPartHealth(EBodyPart.Common, false);
        message = $"Health {all.Current:0.#} / {all.Maximum:0.#}";
        return all.Maximum > 0 && all.Current >= all.Maximum - .01f;
    }

    // Like the game's RemoveNegativeEffects, but hunger, thirst and weight stay: they are not wounds, and at zero energy the
    // game would not notice again.
    static void Mend(ActiveHealthController h)
    {
        var all = h._effects;
        for (var i = (all?.Count ?? 0) - 1; i >= 0; i--)
        {
            if (i >= all.Count)
                continue; // one can take others with it
            var effect = all[i];
            if (effect == null
                || !effect.Existing
                || !ProtectionRules.Wound(effect.GetIl2CppType()?.Name)
                || effect.TryCast<IDesirable>() != null
                || effect.TryCast<IPermanent>() != null)
                continue;
            effect.ForceResidue();
        }
    }

    internal static void Stop()
    {
        portBlocked = false;
        world = player = health = controller = IntPtr.Zero;
        filterAt = 0;
        if (turn != null)
        {
            turn.End();
            turn = null;
        }
    }

    internal static void Dispose()
    {
        try
        {
            Stop();
        }
        finally
        {
            Unpatch();
            retried = retryQueued = false;
            failed = patches.Count > 0;
            quietSince = -1;
            after = 0;
            lastFrame = cleanAt = -1;
        }
    }

    static bool Vital(EBodyPart part) => part == EBodyPart.Head || part == EBodyPart.Chest;
    static Defense For(ActiveHealthController h)
    {
        if (!ready || now == Defense.Vanilla || !Controls.Allowed || health == IntPtr.Zero || h == null || health != h.Pointer)
            return Defense.Vanilla;
        try
        {
            var player = Current(out var w);
            return ProtectionRules.Effective(now, Matches(player, w), Controls.Allowed);
        }
        catch
        {
            return Defense.Vanilla;
        }
    }

    static bool Protect(ActiveHealthController h) => For(h) == Defense.God;
    static bool Worn(ArmorComponent armor)
    {
        if (!ready || now != Defense.God || !Controls.Allowed || controller == IntPtr.Zero)
            return false;
        try
        {
            return armor?.Item?.Parent?.GetOwner()?.Pointer == controller && Matches(Current(out var w), w);
        }
        catch
        {
            return false;
        }
    }

    // Without knowing the health nothing can be left of a hit but nothing: it is kept away
    static bool ReadVital(ActiveHealthController h, EBodyPart part, out float value)
    {
        try
        {
            value = h.GetBodyPartHealth(part, false).Current;
            return float.IsFinite(value);
        }
        catch (Exception error)
        {
            if (!readWarned)
                Runner.Trouble("health not readable, hit kept away", error);
            readWarned = true;
            value = 0;
            return false;
        }
    }

    sealed class HealthHit : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
            => AccessTools.Method(typeof(ActiveHealthController), nameof(ActiveHealthController.ApplyDamage));
        [PatchPrefix]
        static bool Prefix(ActiveHealthController __instance, EBodyPart __0, ref float __1, ref float __result)
        {
            var state = For(__instance);
            if (state == Defense.Vanilla)
                return true;
            if (state == Defense.God)
            {
                __result = 0;
                return false;
            }

            if (Vital(__0))
            {
                if (!ReadVital(__instance, __0, out var hp))
                {
                    __result = 0;
                    return false;
                }

                __1 = ProtectionRules.MaxDamage(state, true, hp, __1);
            }

            return true;
        }
    }

    // Bleeding, overdamage and negative metabolic ticks can bypass the outer hit calculation.
    sealed class HealthDelta : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
            => AccessTools.Method(typeof(ActiveHealthController), nameof(ActiveHealthController.ChangeHealth));
        [PatchPrefix]
        static bool Prefix(ActiveHealthController __instance, EBodyPart __0, ref float __1)
        {
            if (__1 >= 0)
                return true;
            var state = For(__instance);
            if (ProtectionRules.CanLose(state, Vital(__0)))
                return true;
            if (state == Defense.God)
                return false;
            if (!ReadVital(__instance, __0, out var hp))
                return false;
            __1 = ProtectionRules.Delta(state, true, hp, __1);
            return __1 < 0;
        }
    }

    sealed class LimbBreak : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
            => AccessTools.Method(typeof(ActiveHealthController), nameof(ActiveHealthController.DestroyBodyPart));
        [PatchPrefix]
        static bool Prefix(ActiveHealthController __instance, EBodyPart __0)
            => ProtectionRules.CanLose(For(__instance), Vital(__0));
    }

    sealed class ContactEffect : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
            => AccessTools.Method(typeof(ActiveHealthController), nameof(ActiveHealthController.TryApplySideEffects));
        [PatchPrefix]
        static bool Prefix(ActiveHealthController __instance, ref bool __result, ref SideEffectComponent __2)
        {
            if (!Protect(__instance))
                return true;
            __result = false;
            __2 = null;
            return false;
        }
    }

    sealed class Fracture : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
            => AccessTools.Method(typeof(ActiveHealthController), nameof(ActiveHealthController.DoFracture));
        [PatchPrefix]
        static bool Prefix(ActiveHealthController __instance) => !Protect(__instance);
    }

    sealed class LethalHit : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
            => AccessTools.Method(typeof(ActiveHealthController), nameof(ActiveHealthController.Kill));
        [PatchPrefix]
        static bool Prefix(ActiveHealthController __instance, EDamageType __0)
            => ProtectionRules.CanDie(For(__instance), __0 == EDamageType.Undefined);
    }

    sealed class ArmorWear : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
            => AccessTools.Method(typeof(ArmorComponent), nameof(ArmorComponent.ApplyDurabilityDamage));
        [PatchPrefix]
        static bool Prefix(ArmorComponent __instance) => !Worn(__instance);
    }

    sealed class BlastWear : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
            => AccessTools.Method(typeof(ArmorComponent), nameof(ArmorComponent.ApplyExplosionDurabilityDamage));
        [PatchPrefix]
        static bool Prefix(ArmorComponent __instance, ref float __result)
        {
            if (!Worn(__instance))
                return true;
            __result = 0;
            return false;
        }
    }
}
