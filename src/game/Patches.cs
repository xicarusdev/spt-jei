using System;
using EFT.InputSystem;
using EFT.InventoryLogic;
using EFT.UI;
using HarmonyLib;
using SPTushonka.Reflection.Patching;

namespace XicarusJei;

sealed class PanelPatch : ModulePatch
{
    protected override System.Reflection.MethodBase GetTargetMethod() => AccessTools.Method(typeof(ItemsPanel), nameof(ItemsPanel.Show));
    [PatchPostfix]
    static void Postfix(ItemsPanel __instance, CompoundItem lootItem, bool inRaid, Il2CppSystem.Threading.Tasks.Task __result) { try { Panel.Open(__instance, lootItem != null, inRaid, __result); } catch (Exception e) { Runner.Trouble("open", e); Panel.Discard(); } }
}

sealed class EscapePatch : ModulePatch
{
    protected override System.Reflection.MethodBase GetTargetMethod() => AccessTools.Method(typeof(InventoryScreen), nameof(InventoryScreen.TranslateCommand));
    [PatchPrefix]
    static bool Prefix(ECommand __0, ref InputNode.ETranslateResult __result) { try { if (!Panel.Takes(__0)) return true; } catch (Exception e) { Runner.Trouble("escape", e); return true; } __result = InputNode.ETranslateResult.BlockAll; return false; }
}

sealed class KnownPatch : ModulePatch
{
    protected override System.Reflection.MethodBase GetTargetMethod() => AccessTools.Method(typeof(InventoryController), nameof(InventoryController.Examined), new[] { typeof(Item) });
    [PatchPostfix]
    static void Postfix(Item __0, ref bool __result) { if (!__result) try { __result = Hand.Knows(__0) || StashPointer.Knows(__0); } catch (Exception e) { Runner.Trouble("known", e); } }
}

sealed class CommandsPatch : ModulePatch
{
    static readonly Keys keys = new(); static readonly System.Collections.Generic.Dictionary<ECommand, string> names = new();
    protected override System.Reflection.MethodBase GetTargetMethod() => AccessTools.Method(typeof(InputPreset), nameof(InputPreset.UpdateInput));
    [PatchPostfix]
    static void Postfix(Il2CppSystem.Collections.Generic.List<ECommand> __0)
    {
        try
        {
            if (__0.Count == 0) return; var typing = Panel.Typing;
            for (var i = 0; i < __0.Count;) { var c = __0[i]; if (!names.TryGetValue(c, out var n)) names[c] = n = c.ToString(); if (keys.Passes(n, typing)) i++; else __0.RemoveAt(i); }
        }
        catch (Exception e) { Runner.Trouble("commands", e); }
    }
}
