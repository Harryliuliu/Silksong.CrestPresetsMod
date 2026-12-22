using System;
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

/// <summary>
/// The presets of one crest. The player sees them as pages: every saved preset plus one empty page at the end
/// (never fewer than <see cref="MinPages"/>). Saving on the empty page adds a preset, removing one closes the gap.
/// </summary>
public class CrestPresetSet
{
    public const int MinPages = 3;
    public const int MaxPages = 10;

    /// <summary>Index of the preset last saved or applied on this crest, -1 if none.</summary>
    public int ActiveIndex { get; set; } = -1;

    /// <summary>Saved presets; null = an empty page before a later preset. Never ends with null.</summary>
    public List<LoadoutSnapshot?> Presets { get; set; } = new();

    // Not public: the save file only needs the two properties above.
    internal int PageCount => Math.Max(MinPages, Math.Min(MaxPages, Presets.Count + 1));

    public LoadoutSnapshot? Get(int index) => index >= 0 && index < Presets.Count ? Presets[index] : null;

    public void Save(int index, LoadoutSnapshot snapshot)
    {
        if (index < 0 || index >= MaxPages) return;
        while (Presets.Count <= index) Presets.Add(null);
        Presets[index] = snapshot;
        ActiveIndex = index;
    }

    public bool CanRemove(int index) => index >= 0 && index < Presets.Count;

    /// <summary>Removes a page; later presets move up by one.</summary>
    public void Remove(int index)
    {
        if (!CanRemove(index)) return;
        Presets.RemoveAt(index);
        if (ActiveIndex == index) ActiveIndex = -1;
        else if (ActiveIndex > index) ActiveIndex--;
        Normalize();
    }

    /// <summary>Moves a preset to another place among the saved ones; those in between shift by one.</summary>
    public void Move(int from, int to)
    {
        if (from == to || !CanRemove(from) || !CanRemove(to)) return;
        var moved = Presets[from];
        Presets.RemoveAt(from);
        Presets.Insert(to, moved);
        if (ActiveIndex == from) ActiveIndex = to;
        else if (from < ActiveIndex && ActiveIndex <= to) ActiveIndex--;
        else if (to <= ActiveIndex && ActiveIndex < from) ActiveIndex++;
        Normalize();
    }

    public void Normalize()
    {
        Presets ??= new List<LoadoutSnapshot?>();
        while (Presets.Count > 0 && Presets[Presets.Count - 1] == null) Presets.RemoveAt(Presets.Count - 1);
        if (Get(ActiveIndex) == null) ActiveIndex = -1;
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
