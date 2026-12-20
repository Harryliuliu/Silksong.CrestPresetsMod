using System.Collections.Generic;

namespace CrestPresets;

/// <summary>Per-save data, stored by DataManager next to the save file.</summary>
public class PresetSaveData
{
    /// <summary>Key: crest id (PlayerData.CurrentCrestID, e.g. "Hunter", "Reaper").</summary>
    public Dictionary<string, CrestPresetSet> Crests { get; set; } = new();

    public CrestPresetSet GetOrCreate(string crestId)
    {
        if (!Crests.TryGetValue(crestId, out var set) || set == null)
        {
            set = new CrestPresetSet();
            Crests[crestId] = set;
        }
        set.Normalize();
        return set;
    }
}

public class CrestPresetSet
{
    public const int SlotCount = 3;

    /// <summary>Index of the preset last saved or applied on this crest, -1 if none.</summary>
    public int ActiveIndex { get; set; } = -1;

    public List<LoadoutSnapshot?> Presets { get; set; } = new();

    public void Normalize()
    {
        Presets ??= new List<LoadoutSnapshot?>();
        while (Presets.Count < SlotCount) Presets.Add(null);
        if (ActiveIndex >= SlotCount) ActiveIndex = -1;
    }
}

/// <summary>A full, valid loadout as it was when saved.</summary>
public class LoadoutSnapshot
{
    /// <summary>Tool name per crest slot index; empty string = empty slot. Silk skills live here too.</summary>
    public List<string> CrestTools { get; set; } = new();

    /// <summary>Shared (Vesticrest) slots: slot id -> tool name.</summary>
    public Dictionary<string, string> SharedTools { get; set; } = new();
}
