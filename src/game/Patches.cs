using System;
using EFT.InputSystem;
using EFT.InventoryLogic;
using EFT.UI;
using HarmonyLib;
using SPTushonka.Reflection.Patching;

namespace XicarusJei;

// the inventory opens: in a raid the browser goes into the place on the right. The game still builds its loot side for some
// frames after this, the task ends with it
sealed class PanelPatch : ModulePatch
{
    protected override System.Reflection.MethodBase GetTargetMethod()
        => AccessTools.Method(typeof(ItemsPanel), nameof(ItemsPanel.Show));
    [PatchPostfix]
    static void Postfix(ItemsPanel __instance, CompoundItem lootItem, bool inRaid, Il2CppSystem.Threading.Tasks.Task __result)
    {
        try
        {
            Panel.Open(__instance, lootItem != null, inRaid, __result);
        }
        catch (Exception error)
        {
            Runner.Trouble("open", error);
            Panel.Discard();
        }
    }
}

// Escape first closes the menu, then the open item, then the inventory
sealed class EscapePatch : ModulePatch
{
    protected override System.Reflection.MethodBase GetTargetMethod()
        => AccessTools.Method(typeof(InventoryScreen), nameof(InventoryScreen.TranslateCommand));
    [PatchPrefix]
    static bool Prefix(ECommand __0, ref InputNode.ETranslateResult __result)
    {
        try
        {
            if (!Panel.Takes(__0))
                return true;
        }
        catch (Exception error)
        {
            Runner.Trouble("escape", error);
            return true;
        }

        __result = InputNode.ETranslateResult.BlockAll;
        return false;
    }
}

// the game puts nothing into a slot that the character does not know yet. The one item that is just being dragged out of the
// browser counts as known, it is learned when it has arrived
sealed class KnownPatch : ModulePatch
{
    protected override System.Reflection.MethodBase GetTargetMethod()
        => AccessTools.Method(typeof(InventoryController), nameof(InventoryController.Examined), new[] { typeof(Item) });
    [PatchPostfix]
    static void Postfix(Item __0, ref bool __result)
    {
        if (!__result)
            try
            {
                __result = Hand.Knows(__0) || StashPointer.Knows(__0);
            }
            catch (Exception error)
            {
                Runner.Trouble("known", error);
            }
    }
}

// while something is typed into the search the game gets no command from the keys. It still reads them, so that a key held
// before is let go, and axes and pointer go on as always
sealed class CommandsPatch : ModulePatch
{
    static readonly Keys keys = new();
    static readonly System.Collections.Generic.Dictionary<ECommand, string> names = new();
    protected override System.Reflection.MethodBase GetTargetMethod()
        => AccessTools.Method(typeof(InputPreset), nameof(InputPreset.UpdateInput));
    [PatchPostfix]
    static void Postfix(Il2CppSystem.Collections.Generic.List<ECommand> __0)
    {
        try
        {
            if (__0.Count == 0)
                return;
            var typing = Panel.Typing;
            for (var i = 0; i < __0.Count;)
            {
                var c = __0[i];
                if (!names.TryGetValue(c, out var name))
                    names[c] = name = c.ToString();
                if (keys.Passes(name, typing))
                    i++;
                else
                    __0.RemoveAt(i);
            }
        }
        catch (Exception error)
        {
            Runner.Trouble("commands", error);
        }
    }
}
