using System.Collections.Generic;
using System.Linq;

namespace CrestPresets;

internal enum ApplyStatus { Applied, NoChange, Blocked }

internal readonly struct ApplyResult
{
    public readonly ApplyStatus Status;
    public readonly int Equipped;
    public readonly int Skipped;
    public ApplyResult(ApplyStatus status, int equipped, int skipped)
    {
        Status = status; Equipped = equipped; Skipped = skipped;
    }
}

/// <summary>
/// Reads and writes loadouts through the game's own ToolItemManager API, so the
/// game's bookkeeping (tool cache, attack bindings, HUD events) stays consistent.
/// </summary>
internal static class PresetService
{
    public static string? CurrentCrestId =>
        PlayerData.instance == null ? null : PlayerData.instance.CurrentCrestID;

    /// <summary>Same rule as the game's InventoryItemToolManager.CanChangeEquips, plus the curse.</summary>
    public static bool CanChangeEquips(out string reason)
    {
        var gm = GameManager.instance;
        var pd = PlayerData.instance;
        if (gm == null || pd == null || string.IsNullOrEmpty(pd.CurrentCrestID))
        {
            reason = "no-save";
            return false;
        }
        if (ToolItemManager.IsCursed)
        {
            reason = "cursed";
            return false;
        }
        if (!pd.atBench && !CheatManager.CanChangeEquipsAnywhere)
        {
            reason = "bench";
            return false;
        }
        if (pd.isInventoryOpen || gm.isPaused)
        {
            reason = "inventory";
            return false;
        }
        reason = string.Empty;
        return true;
    }

    public static LoadoutSnapshot Capture(string crestId)
    {
        var pd = PlayerData.instance;
        var crest = ToolItemManager.GetCrestByName(crestId);
        int slotCount = crest != null ? crest.Slots.Length : 0;
        var saved = pd.ToolEquips.GetData(crestId).Slots;

        var snap = new LoadoutSnapshot();
        for (int i = 0; i < slotCount; i++)
        {
            string tool = saved != null && i < saved.Count ? saved[i].EquippedTool : string.Empty;
            snap.CrestTools.Add(tool ?? string.Empty);
        }
        foreach (string id in pd.ExtraToolEquips.GetValidNames())
        {
            snap.SharedTools[id] = pd.ExtraToolEquips.GetData(id).EquippedTool ?? string.Empty;
        }
        return snap;
    }

    /// <summary>Hotkey path: checks the bench rule, writes, and notifies the HUD.</summary>
    public static ApplyResult Apply(string crestId, LoadoutSnapshot snap, bool includeShared)
    {
        if (!CanChangeEquips(out _)) return new ApplyResult(ApplyStatus.Blocked, 0, 0);
        var result = WriteToData(crestId, snap, includeShared);
        if (result.Status == ApplyStatus.Applied)
        {
            ToolItemManager.SendEquippedChangedEvent(force: true);
            ToolItemManager.ReportAllBoundAttackToolsUpdated();
        }
        return result;
    }

    /// <summary>
    /// Validates a snapshot and writes it as the saved loadout of <paramref name="crestId"/>
    /// (which need not be the equipped crest). Does not check the bench rule.
    /// </summary>
    public static ApplyResult WriteToData(string crestId, LoadoutSnapshot snap, bool includeShared)
    {
        var pd = PlayerData.instance;
        var crest = ToolItemManager.GetCrestByName(crestId);
        if (pd == null || crest == null) return new ApplyResult(ApplyStatus.Blocked, 0, 0);

        var slotInfos = crest.Slots;
        var saved = pd.ToolEquips.GetData(crestId).Slots;
        var used = new HashSet<string>();
        int equipped = 0, skipped = 0;

        // 1. Shared (Vesticrest) slots first: they win over crest slots, as in the game's SetEquippedCrest.
        var newShared = new Dictionary<string, string>();
        foreach (string id in pd.ExtraToolEquips.GetValidNames())
        {
            string current = pd.ExtraToolEquips.GetData(id).EquippedTool ?? string.Empty;
            string want = current;
            if (includeShared && snap.SharedTools.TryGetValue(id, out var fromPreset))
                want = fromPreset ?? string.Empty;

            if (want.Length > 0)
            {
                var tool = ToolItemManager.GetToolByName(want);
                if (tool == null || !tool.IsUnlocked || used.Contains(want))
                {
                    skipped++;
                    want = string.Empty;
                }
                else
                {
                    used.Add(want);
                    equipped++;
                }
            }
            newShared[id] = want;
        }

        // 2. Crest slots.
        var newCrest = new List<string>(slotInfos.Length);
        for (int i = 0; i < slotInfos.Length; i++)
        {
            string current = saved != null && i < saved.Count ? saved[i].EquippedTool ?? string.Empty : string.Empty;
            bool slotUnlocked = saved != null && i < saved.Count && saved[i].IsUnlocked;
            if (slotInfos[i].IsLocked && !slotUnlocked)
            {
                newCrest.Add(current); // locked slot: leave untouched (normally empty)
                continue;
            }

            string want = i < snap.CrestTools.Count ? snap.CrestTools[i] ?? string.Empty : string.Empty;
            if (want.Length > 0)
            {
                var tool = ToolItemManager.GetToolByName(want);
                if (tool == null || !tool.IsUnlocked || tool.Type != slotInfos[i].Type || used.Contains(want))
                {
                    skipped++;
                    want = string.Empty;
                }
                else
                {
                    used.Add(want);
                    equipped++;
                }
            }
            newCrest.Add(want);
        }

        bool changed = newCrest.Where((t, i) =>
                t != (saved != null && i < saved.Count ? saved[i].EquippedTool ?? string.Empty : string.Empty)).Any()
            || newShared.Any(kv => kv.Value != (pd.ExtraToolEquips.GetData(kv.Key).EquippedTool ?? string.Empty));
        if (!changed) return new ApplyResult(ApplyStatus.NoChange, equipped, skipped);

        // 3. Write through the game's API: clear first so no tool is ever in two places.
        foreach (var kv in newShared) ToolItemManager.SetExtraEquippedTool(kv.Key, string.Empty);
        ToolItemManager.SetEquippedTools(crestId, newCrest);
        foreach (var kv in newShared) ToolItemManager.SetExtraEquippedTool(kv.Key, kv.Value);

        return new ApplyResult(ApplyStatus.Applied, equipped, skipped);
    }
}
