using System.Reflection;
using HarmonyLib;

namespace CrestPresets;

[HarmonyPatch]
internal static class Patches
{
    private static readonly FieldInfo CrestListField = AccessTools.Field(typeof(InventoryItemToolManager), "crestList");

    // The preset browser runs inside the crest list's own Update, before the game's logic.
    [HarmonyPrefix]
    [HarmonyPatch(typeof(InventoryToolCrestList), "Update")]
    private static bool CrestListUpdatePrefix(InventoryToolCrestList __instance)
    {
        return !PresetPanel.For(__instance).Tick();
    }

    // Left/right selects presets instead of crests while the browser is open.
    [HarmonyPrefix]
    [HarmonyPatch(typeof(InventoryToolCrestList), "SwitchSelectedCrest")]
    private static bool SwitchSelectedCrestPrefix(InventoryToolCrestList __instance, int direction)
    {
        var panel = PresetPanel.For(__instance);
        if (!panel.Active) return true;
        panel.Move(direction);
        return false;
    }

    // Up picks a preset up in the browser; it must not also move the (hidden) selection on the tools screen.
    [HarmonyPrefix]
    [HarmonyPatch(typeof(InventoryItemToolManager), "MoveSelection")]
    private static bool MoveSelectionPrefix(InventoryItemToolManager __instance,
        InventoryItemManager.SelectionDirection direction, ref bool __result)
    {
        if (direction != InventoryItemManager.SelectionDirection.Up &&
            direction != InventoryItemManager.SelectionDirection.Down) return true;
        if (__instance.EquipState != InventoryItemToolManager.EquipStates.SwitchCrest) return true;
        var list = CrestListField.GetValue(__instance) as InventoryToolCrestList;
        if (!list || !PresetPanel.For(list!).Active) return true;
        __result = true; // handled, same as the game's answer while actions are blocked
        return false;
    }

    // Keep our prompt in step with the game's prompts.
    [HarmonyPostfix]
    [HarmonyPatch(typeof(InventoryItemToolManager), "UpdateButtonPrompts")]
    private static void UpdateButtonPromptsPostfix(InventoryItemToolManager __instance)
    {
        var list = CrestListField.GetValue(__instance) as InventoryToolCrestList;
        if (list) PresetPanel.For(list!).RefreshPrompt();
    }
}
