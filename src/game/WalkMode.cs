using System;
using System.Reflection;
using Comfort.Common;
using EFT;
using EFT.InputSystem;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using SPTushonka.Reflection.Patching;
using UnityEngine;
using V = System.Numerics.Vector3;
using Commands = Il2CppSystem.Collections.Generic.List<EFT.InputSystem.ECommand>;

namespace XicarusJei;

internal static class WalkMode
{
    static readonly WalkMotion Motion = new();
    static WalkKeys Keys => WalkSettings.Keys;

    // The gun in hand works during the flight. What of the game's commands gets through and who turns the head.
    static readonly WalkGun Gun = new(name => Enum.TryParse<ECommand>(name, out var c) ? (int)c : -1);
    static readonly WalkLook Gaze = new();
    static bool menu, shut, covering, gazed;
    static int bound = -1;
    static readonly WalkLease Lease = new();
    static readonly WalkInput InputPatch = new();
    static readonly WalkLanding LandingPatch = new();
    static readonly FallDamage FallPatch = new();
    static float retryAfter;
    static bool ready, heard, live, blocked, awaitRelease;
    // Started with the key and no inventory open: no window has to close first and no click is left over.
    static bool direct;
    static int startFrame = -1;
    static readonly WalkSwitch Switch = new(
        key => Input.GetKeyDown((KeyCode)key),
        key => key < 0 ? WalkLayout.Held(key) : Input.GetKey((KeyCode)key),
        () => Controls.KeysFree && InRaid,
        () => Read(InputManager._currentPreset),
        (key, held) => live && Keys.Uses(key.Key) || Controls.Uses(held),
        command => !live || Gun.Knows(command) && (Keys.Gun || command == (int)ECommand.ToggleInventory),
        command => ((ECommand)command).ToString().StartsWith("End", StringComparison.Ordinal),
        (int)ECommand.ToggleInventory);
    static bool InRaid
        => Raid()is { } gameWorld
            && gameWorld.TryCast<HideoutGameWorld>() == null
            && gameWorld.MainPlayer?.HealthController is { IsAlive: true };

    // The toggle key was pressed in this frame. The flight and the game's input ask, whoever comes first
    internal static bool Asked()
    {
        Switch.Key = WalkSettings.Toggle;
        return Switch.Fires(Time.frameCount, Time.unscaledTimeAsDouble);
    }

    // that press was this key, so nobody else takes it
    internal static bool Took(KeyCode key) => Switch.Took((int)key);
    // The key is kept from the game from its first press on, so this one hook has to be there before it
    internal static bool Deaf => !heard && WalkSettings.Toggle != null;

    internal static bool Listen(bool quiet)
    {
        if (!quiet && !InRaid)
            return false;
        try
        {
            Hear();
        }
        catch (Exception error)
        {
            heard = true;
            Runner.Trouble("Noclip key", error);
        }

        return true;
    }

    static void Hear()
    {
        if (heard)
            return;
        InputPatch.Enable();
        heard = true;
    }

    static Player owner;
    static GamePlayerOwner control;
    static IntPtr controller;
    static WalkWay way;
    // the kind of body and its switch, of the last flight. For the log and the tests
    internal static string Body { get; private set; } = "none";
    // the walls are off now
    internal static bool Free => Lease.Held && way?.Free == true;

    static int arrows;
    static GameWorld world;
    static Vector3 home, aboard;
    static EFT.MovingPlatforms.MovingPlatform ride;
    static Vector2 startLook;
    static int mask, consumeFrame = -1, landingFrame = -1;
    static IntPtr landingOwner;
    static float plusAt, minusAt;
    // its three hooks are in the game. They come with the first flight of a session and go when cheats are off
    internal static bool Hooked => ready || heard;
    internal static bool Active => live;
    internal static bool Capturing => live && !blocked;
    // The option "No damage while flying". It hangs on the flight itself, so it ends with it, whichever way that ends
    internal static bool Shielded => live && Lease.Held && WalkSettings.Safe;

    internal static void Init()
    {
        if (ready)
            return;
        try
        {
            Hear();
            LandingPatch.Enable();
            FallPatch.Enable();
            ready = true;
        }
        catch (Exception error)
        {
            Runner.Trouble("Walk hooks", error);
            Dispose();
        }
    }

    internal static void Dispose()
    {
        Stop();
        TryRestore();
        ready = heard = false;
        consumeFrame = landingFrame = -1;
        landingOwner = IntPtr.Zero;
        try
        {
            InputPatch.Disable();
        }
        catch (Exception error)
        {
            Runner.Trouble("Walk input", error);
        }

        try
        {
            FallPatch.Disable();
        }
        catch (Exception error)
        {
            Runner.Trouble("Walk fall damage", error);
        }

        try
        {
            LandingPatch.Disable();
        }
        catch (Exception error)
        {
            Runner.Trouble("Walk landing", error);
        }
    }

    static GameWorld Raid() => Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
    static bool Valid(GameWorld w, Player p)
        => w != null
            && p != null
            && w.TryCast<HideoutGameWorld>() == null
            && w.MainPlayer?.Pointer == p.Pointer
            && p.IsYourPlayer
            && !p.IsAI
            && p.HealthController is { IsAlive: true }
            && p.InventoryController?.TryCast<Player.SinglePlayerInventoryController>() != null;
    static bool Same() => world != null && world.Pointer == Raid()?.Pointer && Valid(world, owner);

    // The browser calls this while its inventory is still visible. Don't consume
    // that click, the matching release or the key used to dismiss the inventory.
    internal static bool Toggle(out string message, bool key = false)
    {
        if (Active)
        {
            message = Finish(true) ? "Noclip off" : "Back at start";
            return false;
        }

        message = "Noclip needs a solo raid";
        if (Lease.Pending)
        {
            message = "Restoring collision. Wait a moment.";
            return false;
        }

        try
        {
            var gameWorld = Raid();
            var player = gameWorld != null ? gameWorld.MainPlayer : null;
            if (!Valid(gameWorld, player))
                return false;
            if (!Way(player.CharacterController).Ready(out var why))
            {
                if (why != null)
                    Runner.Trouble("Walk with " + Body, why);
                message = why != null ? "Noclip does not work with this character" : "Not possible right now";
                return false;
            }

            if (No(player)is { } no)
            {
                message = no;
                return false;
            }

            Init();
            if (!ready)
            {
                message = "Noclip does not work right now";
                return false;
            }

            world = gameWorld;
            owner = player;
            blocked = awaitRelease = menu = true;
            direct = key && !player.IsInventoryOpened;
            startFrame = Time.frameCount;
            live = true;
            shut = false;
            bound = -1;
            Bind(InputManager._currentPreset);
            message = WalkSettings.Notice(!direct);
            if (WalkSettings.Safe && !PlayerCare.Ready)
                message = (message + " No damage is not ready.").Trim();
            return true;
        }
        catch (Exception error)
        {
            Fail(error);
            message = "Noclip does not work right now";
            return false;
        }
    }

    // SimpleCharacterController, what the player has in a raid, does its own collisions in Move and throws at detectCollisions.
    // IsMoveIgnored is the game's own switch for it, used while the player sits in the BTR: Move does nothing, so no walls, no
    // gravity and no pushing out. The other kinds wrap a Unity controller or a capsule and have detectCollisions.
    static WalkWay Way(ICharacterController cc)
    {
        if (cc == null)
            throw new InvalidOperationException("No body");
        Body = cc.TryCast<Il2CppSystem.Object>()?.GetIl2CppType()?.Name ?? "unknown";
        if (cc.TryCast<SimpleCharacterController>()is { } simple)
        {
            Body += ", IsMoveIgnored";
            return new WalkWay(Body, true, () => simple.IsMoveIgnored, on =>
            {
                simple.IsMoveIgnored = on;
                // As it does not move, it keeps this answer. In a flight out of a jump the hands would stay busy with falling.
                if (on)
                {
                    simple._isGrounded = true;
                    return;
                }

                // It remembers the last free place and jumps back there when it is tight. That was before the flight.
                simple._finePositionRemembered = false;
                simple._finePositionsInARow = 0;
                simple._velocity = Vector3.zero;
                // It only looks for the ground when it moves, so without this it would go on standing where there is none.
                simple._isGrounded = false;
            });
        }

        Body += ", detectCollisions";
        return new WalkWay(Body, false, () => cc.detectCollisions, on => cc.detectCollisions = on);
    }

    // what the player has to leave first. Everything else starts: beside a wall, on stairs, lying down, in the air
    static string No(Player p)
        => p.MovementContext is not { } movementContext
            ? "Not possible right now"
            : movementContext.IsStationaryWeaponInHands ? "Leave the mounted gun first" : null;

    static V Vec(Vector3 p) => new(p.x, p.y, p.z);
    static Vector3 Vec(V p) => new(p.X, p.Y, p.Z);
    static bool Finite(Vector3 p) => float.IsFinite(p.x) && float.IsFinite(p.y) && float.IsFinite(p.z);
    static bool Hit(Vector3 origin, float distance, out RaycastHit hit)
        => Physics.Raycast(origin, Vector3.down, out hit, distance, mask, QueryTriggerInteraction.Ignore)
            && hit.normal.y >= .7f
            && Finite(hit.point);

    // Straight down first, then around it: a chair or a bag in the way is no reason to go all the way back.
    static bool Landing(Vector3 feet, out Vector3 at)
    {
        if (Room(feet, 128f, out at))
            return true;
        for (float far = .5f; far < 1.6f; far += .5f)
            for (int i = 0; i < 8; ++i)
                if (Room(feet + Quaternion.Euler(0, i * 45, 0) * Vector3.forward * far, 128f, out at))
                    return true;
        return false;
    }

    // Conservative standing capsule, plus support at four points around the feet.
    static bool Room(Vector3 feet, float range, out Vector3 at)
    {
        at = default;
        if (!Finite(feet) || !Hit(feet + Vector3.up * .24f, range + .24f, out var hit))
            return false;
        var characterController = owner.CharacterController;
        float radius = Mathf.Clamp(characterController.radius - .03f, .27f, .55f); // leaning against something is still standing
        float height = Mathf.Max(1.82f, characterController.height);
        at = hit.point + Vector3.up * .035f;
        if (Physics.CheckCapsule(
            at + Vector3.up * (radius + .045f),
            at + Vector3.up * (height - radius),
            radius,
            mask,
            QueryTriggerInteraction.Ignore))
            return false;
        for (int i = 0; i < 4; ++i)
        {
            Vector3 d = i < 2 ? Vector3.right : Vector3.forward;
            if (!Hit(at + Vector3.up * .24f + d * ((i % 2 == 0 ? 1 : -1) * radius * .72f), .52f, out _))
                return false;
        }

        return true;
    }

    static void ClearFall(Player p, float height)
    {
        var movementContext = p.MovementContext;
        if (movementContext == null)
            return;
        movementContext._startFallingHeight = height;
        movementContext.FallHeight = 0;
        movementContext.FreefallTime = 0;
    }

    // without a look the head stays with the game
    static void Place(Player p, Vector3 at, Vector2? look)
    {
        if (!Finite(at) || look is { } l && (!float.IsFinite(l.x) || !float.IsFinite(l.y)))
            throw new InvalidOperationException("Invalid walk position");
        ClearFall(p, at.y);
        p.Move(Vector2.zero);
        p.Teleport(at, false);
        if (look is { } to)
            p.Rotation = to;
        ClearFall(p, at.y);
    }

    // It always starts. Where it started is the way back: the player stood there, so it needs no check. Only the landing looks
    // for room.
    static string Begin()
    {
        var p = owner;
        var characterController = p.CharacterController;
        var movementContext = p.MovementContext;
        mask = movementContext.GroundMask | LayerMask.GetMask(new[] { "HighPolyCollider", "LowPolyCollider", "Terrain", "Door" });
        home = p.Transform.position;
        startLook = p.Rotation;
        control = p.GetComponentInChildren<GamePlayerOwner>(true);
        if (characterController == null || control == null || !control.enabled)
            return "Not possible right now";
        if (No(p)is { } no)
            return no;
        var start = home;
        // In a jump or a fall the way back is the floor below. A ball at the feet, thinner than the body, tells it: the game's
        // own answer can be a frame old.
        if (!Physics.CheckSphere(home + Vector3.up * .15f, .3f, mask, QueryTriggerInteraction.Ignore)
            && Hit(home + Vector3.up * .24f, 128f, out var below))
            home = below.point + Vector3.up * .035f;
        ride = movementContext.Platform;
        if (ride != null)
            aboard = ride.transform.InverseTransformPoint(home);
        controller = characterController.Pointer;
        Motion.Begin(Vec(start), startLook.x, startLook.y);
        plusAt = minusAt = 0;
        Gaze.Reset();
        gazed = false;
        var mine = Way(characterController);
        if (!mine.Ready(out var why))
        {
            if (why != null)
                throw why;
            return "Not possible right now";
        }

        way = mine;
        // Release the exact acquired controller even if EFT has switched to a new one.
        Lease.Acquire(mine.Take, () =>
        {
            if (p != null)
                mine.Back();
        });
        // The keys that would end these do not reach the game during the flight.
        if (p.IsSprintEnabled)
            p.EnableSprint(false);
        if (Mathf.Abs(movementContext.Tilt) > .01f)
            movementContext.SetTilt(0f, true);
        WalkBots.Begin();
        return null;
    }

    // the start place, also when the train under it has moved on
    static Vector3 Home => ride != null ? ride.transform.TransformPoint(aboard) : home;

    static bool Key(KeyCode key) => Input.GetKey(key);
    static bool Moves(KeyCode key) => Input.GetKey(key) && !Keys.Reserved((int)key) && !Switch.Rests((int)key);
    static readonly Func<int, bool> IsHeld = key => key > 0 && Input.GetKey((KeyCode)key) && !Switch.Rests(key);
    static readonly Func<int, bool> IsDown = key => key > 0 && Input.GetKeyDown((KeyCode)key);
    static readonly Func<int, bool> IsTouched = key => key == WalkKeys.Wheel
        ? Input.mouseScrollDelta.y != 0
        : key > 0 && (Input.GetKey((KeyCode)key) || Input.GetKeyUp((KeyCode)key));
    static bool Held(WalkAct act) => Keys.Any(act, IsHeld);
    static bool Hit(WalkAct act) => Keys.Any(act, IsDown);
    static readonly Func<bool> Aims = () => owner?.HandsController?.IsAiming == true;
    static int Axis(bool positive, bool negative) => (positive ? 1 : 0) - (negative ? 1 : 0);
    static bool Arrow(KeyCode key, int bit, bool plain)
    {
        if (!Moves(key))
            arrows &= ~bit;
        else if (plain && Input.GetKeyDown(key))
            arrows |= bit;
        return (arrows & bit) != 0;
    }

    static int Repeat(KeyCode key, ref float at)
    {
        // it rests when it is set for something else
        if (!Key(key) || !Keys.Free((int)key))
        {
            at = 0;
            return 0;
        }

        float now = Time.unscaledTime;
        if (at > now)
            return 0;
        at = now + (at == 0 ? .35f : .04f);
        return 1;
    }

    // While the sight is up the game turns the head, as it knows the sensitivity of the sight. What it did is taken over, so
    // nothing jumps.
    static bool Turned()
    {
        bool now = Gaze.Game(Time.frameCount, Aims);
        if (now || gazed)
        {
            var r = owner.Rotation;
            Motion.Turn(r.x, r.y);
        }

        gazed = now;
        return now;
    }

    static Vector2 Looks => new(Motion.Yaw, Motion.Pitch);

    static void TryRestore()
    {
        if (!Lease.Pending)
            return;
        try
        {
            Lease.Retry();
        }
        catch (Exception error)
        {
            retryAfter = Time.unscaledTime + .25f;
            Runner.Trouble("Walk collision retry", error);
        }
    }

    // covered: the inventory or the console has the keys. settings: the settings window is open
    internal static void Tick(bool allowed, bool covered, bool settings)
    {
        if (Lease.Pending && Time.unscaledTime >= retryAfter)
            TryRestore();
        if (!live)
        {
            WalkBots.Rest();
            return;
        }

        try
        {
            if (!allowed || !Application.isFocused || !Same())
            {
                Stop();
                return;
            }

            covering = covered;
            shut = settings;
            menu = covered || owner.IsInventoryOpened;
            blocked = menu || settings;
            if (Lease.Held && (control == null || !control.enabled || controller != owner.CharacterController?.Pointer))
            {
                Stop();
                return;
            }

            if (blocked)
                direct = false;
            if (blocked || awaitRelease && (Time.frameCount == startFrame || !direct && Keys.Waits(IsHeld)))
            {
                arrows = 0;
                awaitRelease = true;
                if (Lease.Held)
                    Place(owner, Vec(Motion.Feet), Turned() ? null : Looks);
                return;
            }

            if (awaitRelease)
            {
                awaitRelease = false;
                string no = null;
                try
                {
                    if (!Lease.Held)
                        no = Begin();
                }
                catch (Exception error)
                {
                    Fail(error);
                    EFT.Communications.NotificationManager.DisplayWarningNotification("Noclip does not work right now.");
                    return;
                }

                if (no != null)
                {
                    Stop();
                    EFT.Communications.NotificationManager.DisplayWarningNotification(no);
                    return;
                }
            }

            WalkSettings.Apply(Motion);
            bool gazes = Turned();
            if (Hit(WalkAct.Return))
            {
                Stop();
                return;
            }

            if (Hit(WalkAct.Land))
            {
                if (!Finish(true))
                    EFT.Communications.NotificationManager.DisplayWarningNotification("No safe landing. Returned to start.");
                return;
            }

            bool fast = Held(WalkAct.Faster), slow = Held(WalkAct.Slower);
            bool plain = !(fast || slow || Key(KeyCode.LeftControl) || Key(KeyCode.RightControl));
            int wheel = Mathf.RoundToInt(Input.mouseScrollDelta.y);
            Motion.Adjust(wheel + Repeat(KeyCode.KeypadPlus, ref plusAt) - Repeat(KeyCode.KeypadMinus, ref minusAt), slow);
            if (!gazes)
                Motion.Look(Input.GetAxisRaw("Mouse X") * 10, Input.GetAxisRaw("Mouse Y") * 10);
            if (Hit(WalkAct.Teleport)
                && Physics.Raycast(
                    Vec(Motion.Feet) + Vector3.up * WalkMotion.Eye,
                    Vec(Motion.Forward),
                    out var hit,
                    1000f,
                    mask,
                    QueryTriggerInteraction.Ignore))
                Motion.Warp(Vec(hit.point), Vec(hit.normal));
            Motion.Step(
                Time.unscaledDeltaTime,
                Axis(
                    Arrow(KeyCode.RightArrow, 1, plain) || Moves(KeyCode.D),
                    Arrow(KeyCode.LeftArrow, 2, plain) || Moves(KeyCode.A)),
                Axis(Arrow(KeyCode.UpArrow, 4, plain) || Moves(KeyCode.W), Arrow(KeyCode.DownArrow, 8, plain) || Moves(KeyCode.S)),
                Axis(Held(WalkAct.Up), Held(WalkAct.Down)),
                fast,
                slow);
            Place(owner, Vec(Motion.Feet), gazes ? null : Looks);
        }
        catch (Exception error)
        {
            Fail(error);
        }
    }

    static void Fail(Exception ex)
    {
        Stop();
        Runner.Trouble("Walk with " + Body, ex);
    }

    internal static void Stop() => Finish(false);
    static bool Finish(bool confirm)
    {
        if (!live)
            return false;
        bool held = Lease.Held;
        live = false;
        try
        {
            if (!held || !Same())
                return false;
            consumeFrame = Time.frameCount;
            landingFrame = consumeFrame + 2;
            landingOwner = owner.Pointer;
            if (confirm && Landing(Vec(Motion.Feet), out var at))
            {
                Place(owner, at, Turned() ? null : Looks);
                if ((owner.Transform.position - at).sqrMagnitude < .25f)
                    return true;
            }

            Place(owner, Home, startLook);
        }
        catch (Exception error)
        {
            Runner.Trouble("Walk landing", error);
            try
            {
                if (held && Same())
                    owner.Teleport(Home, false);
            }
            catch (Exception lost)
            {
                Runner.Trouble("Walk return", lost);
            }
        }
        finally
        {
            try
            {
                Lease.Release();
            }
            catch (Exception error)
            {
                Runner.Trouble("Walk collision reset", error);
            }

            WalkBots.End();
            arrows = 0;
            control = null;
            controller = IntPtr.Zero;
            owner = null;
            ride = null;
            world = null;
            blocked = awaitRelease = menu = shut = covering = gazed = direct = false;
            Gaze.Reset();
        }

        return false;
    }

    // The inventory may have been opened or closed in this very frame, so it is asked here again.
    static WalkPhase Phase()
    {
        if (!live)
            return WalkPhase.Shut;
        if (covering || owner.IsInventoryOpened)
            return WalkPhase.Menu;
        return shut ? WalkPhase.Shut : blocked || awaitRelease ? WalkPhase.Wait : WalkPhase.Fly;
    }

    // Which keys the game has for the gun and the inventory, from its own list. Read before a flight and after a change of the
    // settings.
    static void Bind(InputPreset preset)
    {
        if (preset == null || bound == WalkSettings.Version)
            return;
        bound = WalkSettings.Version;
        try
        {
            Gun.Bind(Read(preset), Keys);
        }
        catch (Exception error)
        {
            Runner.Trouble("Walk keys of the gun", error);
        }
    }

    static System.Collections.Generic.List<(int command, int[] keys)> Read(InputPreset preset)
    {
        var found = new System.Collections.Generic.List<(int, int[])>();
        var all = preset?._workingKeyCombinations;
        for (int i = 0; i < (all?.Length ?? 0); i++)
        {
            if (all[i]?.TryCast<InputKeyCombination>()is not { } one || one.InputKeys is not { Length: > 0 } pressed)
                continue;
            int first = (int)one._defaultCommand, held = (int)one._continuousCommand;
            if (first == 0)
                first = (int)one.Command;
            var keys = new int[pressed.Length];
            for (int k = 0; k < keys.Length; k++)
                keys[k] = pressed[k]?.TryCast<InputKey>()is { } key ? (int)key.Key : WalkKeys.Wheel;
            found.Add((first, keys));
            if (held != first)
                found.Add((held, keys));
        }

        return found;
    }

    sealed class WalkInput : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
            => AccessTools.DeclaredMethod(typeof(InputPreset), nameof(InputPreset.UpdateInput));
        [PatchPostfix]
        static void Postfix(InputPreset __instance, Commands __0, Il2CppStructArray<float> __1)
        {
            try
            {
                Asked();
            }
            catch (Exception error)
            {
                Runner.Trouble("Noclip key", error);
            }

            bool mine = live || consumeFrame >= 0 && Time.frameCount == consumeFrame;
            if (!mine && !Switch.Owns)
                return;
            try
            {
                if (Switch.Owns)
                    for (int i = __0.Count - 1; i >= 0; --i)
                        if (Switch.Drops((int)__0[i]))
                            __0.RemoveAt(i);
                if (!mine)
                    return;
                var phase = Phase();
                if (phase == WalkPhase.Fly)
                {
                    Bind(__instance);
                    Gun.Watch(IsTouched);
                }

                for (int i = __0.Count - 1; i >= 0; --i)
                {
                    int asked = (int)__0[i], passed = Gun.Pass(asked, phase, Keys.Gun);
                    if (passed == 0)
                        __0.RemoveAt(i);
                    else if (passed != asked)
                        __0[i] = (ECommand)passed;
                }

                if (__1 == null || phase == WalkPhase.Menu)
                    return;
                // 2 and 3 turn the head
                bool gazes = phase == WalkPhase.Fly && Gaze.Game(Time.frameCount, Aims);
                for (int i = 0; i < __1.Length; i++)
                    if (!gazes || i != 2 && i != 3)
                        __1[i] = 0;
            }
            catch (Exception error)
            {
                Fail(error);
            }
        }
    }

    // Some controller versions do not call the grounded event before applying fall damage.
    // Only ignore a fall of our own body while it is displaced or in the two settling frames.
    sealed class FallDamage : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
            => AccessTools.Method(
                typeof(EFT.HealthSystem.ActiveHealthController),
                nameof(EFT.HealthSystem.ActiveHealthController.ApplyDamage));
        [PatchPrefix]
        static bool Prefix(EFT.HealthSystem.ActiveHealthController __instance, EFT.Ballistics.DamageInfo __2, ref float __result)
        {
            if ((!live || !Lease.Held) && (landingFrame < 0 || Time.frameCount > landingFrame))
                return true;
            try
            {
                var player = Raid()?.MainPlayer;
                if (__2.DamageType != EDamageType.Fall
                    || player == null
                    || player.ActiveHealthController?.Pointer != __instance.Pointer
                    || !((live && Lease.Held && player.Pointer == owner?.Pointer)
                        || (landingFrame >= Time.frameCount && player.Pointer == landingOwner)))
                    return true;
                __result = 0;
                return false;
            }
            catch (Exception error)
            {
                Runner.Trouble("Walk fall", error);
                return true;
            }
        }
    }

    sealed class WalkLanding : ModulePatch
    {
        protected override MethodBase GetTargetMethod() => AccessTools.DeclaredMethod(typeof(Player), "GroundedStateHandler");
        [PatchPrefix]
        static void Prefix(Player __instance, ref float __0)
        {
            if ((live && Lease.Held && __instance.Pointer == owner?.Pointer)
                || (landingFrame >= Time.frameCount && __instance.Pointer == landingOwner))
                __0 = 0;
        }
    }
}
