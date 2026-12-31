using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using BepInEx.Configuration;
using UnityEngine;

namespace XicarusJei;

// The keyboard that is in use, asked of Windows: "!" is Shift and 1 on many keyboards and somewhere else on others.
internal static class WalkLayout
{
    [DllImport("user32.dll")]
    static extern IntPtr GetKeyboardLayout(uint thread);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern short VkKeyScanExW(char c, IntPtr layout);
    [DllImport("user32.dll")]
    static extern short GetKeyState(int key);
    static bool silent;
    // changes when the player takes another keyboard
    internal static IntPtr Current
    {
        get
        {
            if (silent)
                return IntPtr.Zero;
            try
            {
                return GetKeyboardLayout(0);
            }
            catch
            {
                silent = true;
                return IntPtr.Zero;
            }
        }
    }

    internal static readonly CharKey Where = c =>
    {
        if (silent)
            return ComboText.Usual(c);
        try
        {
            return ComboText.FromScan(VkKeyScanExW(c, GetKeyboardLayout(0)));
        }
        catch
        {
            silent = true;
            return ComboText.Usual(c);
        }
    };
    // a key that Unity has no name for
    internal static bool Held(int key)
    {
        if (silent)
            return false;
        try
        {
            return GetKeyState(-1000 - key) < 0;
        }
        catch
        {
            silent = true;
            return false;
        }
    }

    internal static int Code(string name)
        => Enum.TryParse<KeyCode>(name, true, out var key) && Enum.IsDefined(key) ? (int)key : -1;
    internal static string Name(int key) => ((KeyCode)key).ToString();
}

// The field of the toggle key in the settings window. The key that is asked for goes in as it is typed.
internal static class WalkKeyField
{
    static int[] keys;
    static readonly Func<int, bool> Down = key => Input.GetKeyDown((KeyCode)key), Held = key => Input.GetKey((KeyCode)key);
    static GUILayoutOption[] Wide(bool all) => new[]
    {
        GUILayout.ExpandWidth(all)
    };
    // asks: true keeps the window from clearing the keys, as with its own fields for keys
    internal static void Draw(ConfigEntryBase setting, ref bool asks)
    {
        if (asks)
        {
            GUILayout.Label("Press any key", Wide(true));
            GUIUtility.keyboardControl = -1;
            keys ??= Enum.GetValues<KeyCode>()
                .Select(k => (int)k)
                .Where(k => k > 0 && k < (int)KeyCode.JoystickButton0)
                .Distinct()
                .ToArray();
            var text = ComboText.Listen(keys, Down, Held, Input.inputString, WalkLayout.Where, WalkLayout.Name);
            if (text != null)
            {
                if (text.Length > 0)
                    setting.BoxedValue = text;
                asks = false;
            }

            if (GUILayout.Button("Cancel", Wide(false)))
                asks = false;
            return;
        }

        if (GUILayout.Button(WalkSettings.ToggleText, Wide(true)))
            asks = true;
        if (GUILayout.Button("Clear", Wide(false)))
            setting.BoxedValue = "None";
    }
}
