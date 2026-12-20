using HarmonyLib;

namespace CrestPresets;

[HarmonyPatch]
internal static class Patches
{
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

    // Keep our prompt in step with the game's prompts.
    [HarmonyPostfix]
    [HarmonyPatch(typeof(InventoryItemToolManager), "UpdateButtonPrompts")]
    private static void UpdateButtonPromptsPostfix(InventoryItemToolManager __instance)
    {
        var list = AccessTools.Field(typeof(InventoryItemToolManager), "crestList").GetValue(__instance) as InventoryToolCrestList;
        if (list) PresetPanel.For(list!).RefreshPrompt();
    }
}
