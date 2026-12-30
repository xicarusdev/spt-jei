using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace XicarusJei;

internal static class InventorySymbols
{
    static readonly Dictionary<string,string[]> names = new(StringComparer.Ordinal)
    {
        ["god"] = new[] { "insurance_item_shield_icon" },
        ["heart"] = new[] { "health_icon", "icon_health" },
        ["heal"] = new[] { "icon_medical", "icon_itemtype_meds", "icon_medical_medkits" },
        ["feed"] = new[] { "health_icon_energy", "icon_energy" },
        ["drink"] = new[] { "health_icon_hydration", "icon_hydration" },
        ["copy"] = new[] { "CopyId" },
        ["fill"] = new[] { "LoadAmmo", "CheckMagazine" },
        ["amount"] = new[] { "UseAll" },
        ["damage"] = new[] { "icon_info_max_ammo_damage" },
        ["penetration"] = new[] { "icon_info_ammo_penetration_power" },
        ["grid"] = new[] { "icon_itemtype_all" },
        ["dots"] = new[] { "icon_itemtype_all" },
        ["book"] = new[] { "icon_itemtype_info", "icon_search" },
        ["get"] = new[] { "icon_search", "FilterSearch" },
        ["linked"] = new[] { "LinkedSearch" },
        ["needed"] = new[] { "NeededSearch" },
        ["give"] = new[] { "Open_box", "icon_add_dialogue" },
        ["minus"] = new[] { "icon_remove_dialogue", "icon_minus" },
        ["percell"] = new[] { "icon_info_moneysum" },
        ["gun"] = new[] { "icon_itemtype_weapon", "handbook_weapons_icon", "icon_weapons" },
        ["part"] = new[] { "icon_itemtype_mod", "handbook_mods_icon", "icon_type_mod_generic" },
        ["mag"] = new[] { "icon_itemtype_mags", "handbook_magazines_icon", "icon_mod_magazine" },
        ["round"] = new[] { "icon_itemtype_ammo", "handbook_ammo_icon", "icon_ammo_rounds" },
        ["nade"] = new[] { "icon_itemtype_grenade", "handbook_grenades_icon" },
        ["gear"] = new[] { "icon_itemtype_gear_armor", "handbook_gear_icon", "icon_type_mod_gear" },
        ["case"] = new[] { "icon_itemtype_cont", "handbook_containers_icon", "icon_gear_cases" },
        ["med"] = new[] { "icon_itemtype_meds", "handbook_medicines_icon", "icon_medical_medkits" },
        ["food"] = new[] { "icon_itemtype_food", "handbook_provisions_icon", "icon_provisions_food" },
        ["box"] = new[] { "icon_itemtype_barter", "handbook_barter_icon", "icon_barter" },
        ["key"] = new[] { "icon_itemtype_keys", "handbook_keys_icon" },
        ["info"] = new[] { "icon_itemtype_info", "handbook_info_icon" },
        ["search"] = new[] { "icon_search", "FilterSearch" },
        ["x"] = new[] { "close_window_x" },
        ["prev"] = new[] { "arrow_left" },
        ["next"] = new[] { "arrow_right" },
        ["back"] = new[] { "Dialog_Icons_GoBack", "left_arrow" },
        ["star"] = new[] { "icon_star", "AddToFavorites" },
        ["craft"] = new[] { "icon_tool", "icon_barter_tools" },
        ["buy"] = new[] { "icon_trade" },
        ["barter"] = new[] { "icon_currency_barter", "BarterQuestLinkIcon" },
        ["quest"] = new[] { "icon_quest", "MainQuestTabIcon" },
        ["hide"] = new[] { "icon_house", "hideout_taskbar_icon" },
        ["fits"] = new[] { "LinkedSearch" },
        ["flea"] = new[] { "icon_flea_market" },
        ["sum"] = new[] { "icon_info_moneysum" },
        ["clock"] = new[] { "icon_time", "icon_timer" },
        ["lock"] = new[] { "icon_lock", "LockedIcon" },
        ["fir"] = new[] { "icon_foundinraid_small", "icon_itemtype_foundinraid" },
        ["arrow"] = new[] { "Icon_arrow" },
        ["kg"] = new[] { "icon_weight", "health_icon_weight_white" },
        ["size"] = new[] { "icon_info_resize" },
        ["tool"] = new[] { "icon_tool", "Repair" },
        ["loot"] = new[] { "Open_box" },
        ["man"] = new[] { "icon_profile_big", "icon_mainmenu_character" },
        ["trash"] = new[] { "Discard", "icon_discard" },
        ["plus"] = new[] { "icon_add_dialogue" },
        ["check"] = new[] { "Dialog_Icons_FinishQuest", "checkmark", "check_icon" },
    };
    static readonly HashSet<string> wanted = new(StringComparer.Ordinal);
    static readonly Dictionary<string,Sprite> found = new(StringComparer.Ordinal);
    static Il2CppArrayBase<Sprite> snapshot;
    static int offset;
    static bool pending, whole, idle;
    static IntPtr world;
    static int scans;
    static float looked;
    internal static bool Ready => !pending;
    static InventorySymbols() { foreach (var list in names.Values) foreach (var n in list) wanted.Add(n); }

    internal static Sprite Of(string key)
    {
        if (key == null || !names.TryGetValue(key, out var choices)) return null;
        foreach (var name in choices)
            if (found.TryGetValue(name, out var sprite) && sprite != null) return sprite;
        return null;
    }

    internal static void Open(IntPtr raid)
    {
        if (world == raid && world != IntPtr.Zero) return;
        Rest();
        opened = true;
        world = raid;
        if (Alive()) return;
        Clear();
        world = raid;
        pending = true;
    }
    static bool Alive()
    {
        if (!whole) return false;
        foreach (var s in found.Values) if (s == null) return false;
        return true;
    }
    internal static void Rest()
    {
        if (pending) Clear();
        world = IntPtr.Zero;
    }
    internal static void Idle()
    {
        if (idle)
        {
            if (Controls.MainMenu()) Tick(); else if (pending) Clear();
            idle = pending;
            return;
        }
        if (pending || scans > 6 || Time.realtimeSinceStartup < looked) return;
        looked = Time.realtimeSinceStartup + 1;
        if (Input.anyKey || !Controls.MainMenu() || Alive() && (scans > 1 || !opened || Missing == 0)) return;
        var before = scans;
        Clear();
        scans = before + 1;
        pending = idle = true;
    }
    static bool opened;
    static int Missing { get { var n = 0; foreach (var key in names.Keys) if (Of(key) == null) n++; return n; } }

    internal static void Clear()
    {
        found.Clear();
        snapshot = null;
        offset = 0;
        pending = whole = idle = false;
        world = IntPtr.Zero;
    }

    internal static void Tick()
    {
        if (!pending) return;
        try
        {
            if (snapshot == null)
            {
                snapshot = Resources.FindObjectsOfTypeAll<Sprite>();
                return;
            }
            var more = Runner.Share(Math.Min(.45f, Plugin.Budget.Value * .2f));
            do
            {
                if (offset == snapshot.Length)
                {
                    snapshot = null;
                    pending = false;
                    whole = true;
                    if (idle) opened = false;
                    Panel.Repaint();
                    foreach(var key in new[]{"feed","drink","heart","god","fill","amount","damage","penetration"})
                        Plugin.L.LogInfo($"JEI icon {key} = {Of(key)?.name??"label only"}");
                    Plugin.L.LogInfo($"JEI found {found.Count} of {wanted.Count} requested UI sprite names, {Missing} of {names.Count} drawings are JEI's own");
                    return;
                }
                var s = snapshot[offset++];
                if (s == null) continue;
                var n = s.name;
                if (n != null && wanted.Contains(n) && s.rect.width > 0 && s.rect.height > 0)
                    found.TryAdd(n, s);
            }
            while (more());
        }
        catch (Exception e)
        {
            snapshot = null;
            pending = false;
            Runner.Trouble("inventory icons", e);
        }
    }
}
