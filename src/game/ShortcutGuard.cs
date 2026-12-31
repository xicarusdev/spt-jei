using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using SPTushonka.Reflection.Patching;
using UnityEngine;

namespace XicarusJei;

internal static class ShortcutGuard
{
    const string Owner = Plugin.Id + ".shortcuts.";
    static readonly List<ModulePatch> installed = new();
    static bool tried;
    static readonly Queue<Action> todo = new();
    static PropertyInfo graphicsKey;
    static bool InUse
    {
        get
        {
            try
            {
                return Controls.Enabled && (Panel.Editing || WalkMode.Capturing) && !Settings;
            }
            catch
            {
                return false;
            }
        }
    }

    // The key of the settings window (F12) still works in a flight and while something is typed, unless it is a key for that
    // itself.
    static bool Settings
    {
        get
        {
            if (Time.frameCount == frame)
                return settings;
            frame = Time.frameCount;
            settings = Input.anyKeyDown
                && Controls.SettingsKey is var key
                && key != KeyCode.None
                && Input.GetKeyDown(key)
                && (Panel.Editing ? key is >= KeyCode.F1 and <= KeyCode.F15 : !WalkSettings.Keys.Uses((int)key));
            return settings;
        }
    }

    static int frame = -1;
    static bool settings;
    internal static void Start()
    {
        if (tried || !Controls.Enabled)
            return;
        tried = true;
        const BindingFlags flags = BindingFlags.DeclaredOnly
            | BindingFlags.NonPublic
            | BindingFlags.Public
            | BindingFlags.Instance
            | BindingFlags.Static;
        void Try(string name, Type result, params string[] allowed) => todo.Enqueue(() => Find(name, result, allowed));
        void Find(string name, Type result, string[] allowed)
        {
            foreach (var assemblyValue in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type type;
                try
                {
                    type = assemblyValue.GetType(name, false);
                }
                catch
                {
                    continue;
                }

                if (type == null)
                    continue;
                if (name == "AmandsGraphics.AmandsGraphicsClass")
                    graphicsKey = assemblyValue.GetType("AmandsGraphics.AmandsGraphicsPlugin", false)?.GetProperty(
                        "GraphicsToggle",
                        flags);
                foreach (var method in type.GetMethods(flags))
                {
                    if (!allowed.Contains(method.Name)
                        || method.IsAbstract
                        || method.IsGenericMethod
                        || method.ReturnType != result)
                        continue;
                    todo.Enqueue(() =>
                    {
                        try
                        {
                            if (method.GetMethodBody() == null)
                                return;
                            ModulePatch patch = result == typeof(bool)
                                ? new FlagGuard(method)
                                : name == "AmandsGraphics.AmandsGraphicsClass"
                                    ? new GraphicsGuard(method)
                                    : new EditorGuard(method);
                            patch.Enable();
                            installed.Add(patch);
                        }
                        catch (Exception error)
                        {
                            Runner.Trouble("shortcut " + name + "." + method.Name, error);
                        }
                    });
                }
            }
        }

        // Keep key-up unmodified so a shortcut held before the field opened can still release.
        Try("BepInEx.Configuration.KeyboardShortcut", typeof(bool), "IsDown", "IsPressed");
        Try("BepInEx.Unity.IL2CPP.Configuration.KeyboardShortcut", typeof(bool), "IsDown", "IsPressed");
        Try("DynamicMaps.Utils.UIUtils", typeof(bool), "BetterIsDown", "BetterIsPressed");
        // Shift and M by hand. It does nothing else, so it can rest while somebody types
        Try("DynamicMaps.PlayerDotSpawner", typeof(void), "Update");
        Try("WTTClientCommonLib.Helpers.KeyboardShortcutExtensions", typeof(bool), "BetterIsDown", "BetterIsPressed");
        Try("SevenBoldPencil.EquipmentStickers.Plugin", typeof(void), "CheckCamoEditorKeybinds");
        Try("SevenBoldPencil.WeaponCamoAndStickers.Plugin", typeof(void), "CheckCamoEditorKeybinds");
        // Never suppress a graphics update. Only its two explicit toggle actions can conflict.
        Try("AmandsGraphics.AmandsGraphicsClass", typeof(void), "SetGraphicsMode", "ToggleDebugFeature");
        todo.Enqueue(() =>
        {
            if (todo.Count > 0)
                todo.Enqueue(Told);
            else
                Told();
        });
    }

    static void Told() => Plugin.L.LogInfo($"JEI shortcut guards: {installed.Count}");
    // one hook in a frame. All of them together were a jolt at the first opening
    internal static void Step()
    {
        if (todo.Count > 0)
            todo.Dequeue()();
    }

    sealed class FlagGuard(MethodBase method) : ModulePatch(Owner + method.DeclaringType.FullName + method.MetadataToken)
    {
        protected override MethodBase GetTargetMethod() => method;
        [PatchPrefix]
        static bool Prefix(ref bool __result)
        {
            if (!InUse)
                return true;
            __result = false;
            return false;
        }
    }

    sealed class EditorGuard(MethodBase method) : ModulePatch(Owner + method.DeclaringType.FullName + method.MetadataToken)
    {
        protected override MethodBase GetTargetMethod() => method;
        [PatchPrefix]
        static bool Prefix() => !InUse;
    }

    sealed class GraphicsGuard(MethodBase method) : ModulePatch(Owner + method.DeclaringType.FullName + method.MetadataToken)
    {
        protected override MethodBase GetTargetMethod() => method;
        [PatchPrefix]
        static bool Prefix()
        {
            if (!InUse)
                return true;
            try
            {
                var setting = graphicsKey?.GetValue(null);
                var key = setting?.GetType().GetProperty("Value")?.GetValue(setting);
                return key?.GetType().GetProperty("MainKey")?.GetValue(key)is not KeyCode code
                    || code == KeyCode.None
                    || !Input.GetKeyDown(code);
            }
            catch
            {
                return true;
            }
        }
    }

    internal static void End()
    {
        foreach (var patch in installed)
            try
            {
                patch.Disable();
            }
            catch (Exception error)
            {
                Runner.Trouble("release shortcuts", error);
            }

        graphicsKey = null;
        todo.Clear();
        tried = false;
        installed.Clear();
    }
}
