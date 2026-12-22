using System;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using TeamCherry.Localization;
using Silksong.DataManager;
using UnityEngine;

namespace CrestPresets;

[BepInPlugin(Id, Name, Version)]
[BepInDependency(DataManagerPlugin.Id)]
public class CrestPresetsPlugin : BaseUnityPlugin, ISaveDataMod<PresetSaveData>
{
    public const string Id = "io.github.harryliuliu.crestpresets";
    public const string Name = "CrestPresets";
    public const string Version = "0.5.1";

    private const int HotkeyCount = 3;

    internal static CrestPresetsPlugin Instance { get; private set; } = null!;
    internal static ManualLogSource Log { get; private set; } = null!;
    internal bool IncludeShared => _includeShared.Value;
    internal Platform.MenuActions PresetAction =>
        _presetButton.Value == PresetButton.Super ? Platform.MenuActions.Super : Platform.MenuActions.Extra;

    /// <summary>Deletes a preset: whichever of the two free menu buttons does not open the presets.</summary>
    internal Platform.MenuActions DeleteAction =>
        _presetButton.Value == PresetButton.Super ? Platform.MenuActions.Extra : Platform.MenuActions.Super;

    private PresetSaveData _saveData = new();

    [AllowNull]
    public PresetSaveData SaveData
    {
        get => _saveData;
        set => _saveData = value ?? new PresetSaveData();
    }

    private readonly ConfigEntry<KeyboardShortcut>[] _loadKeys = new ConfigEntry<KeyboardShortcut>[HotkeyCount];
    private readonly ConfigEntry<KeyboardShortcut>[] _saveKeys = new ConfigEntry<KeyboardShortcut>[HotkeyCount];
    private ConfigEntry<bool> _includeShared = null!;
    private ConfigEntry<PresetButton> _presetButton = null!;

    private string _toast = string.Empty;
    private float _toastUntil;
    private GUIStyle? _toastStyle;

    private void Awake()
    {
        Instance = this;
        Log = Logger;
        _presetButton = Config.Bind("Controls", "Preset button", PresetButton.Extra,
            "Button that opens a crest's presets on the crest screen (hold it to save). Uses the game's own menu " +
            "buttons, so rebinding and controller icons work automatically. Extra = keyboard dash key / controller " +
            "left face button (X, Square). Super = the change-crest key / controller top face button (Y, Triangle). " +
            "The other one of the two deletes a preset (hold).\n" +
            "换纹章界面里打开预设的按键（按住为保存）。用的是游戏自己的菜单键，改键和手柄图标会自动跟着变。" +
            "Extra = 键盘冲刺键 / 手柄左侧面键（X、□）；Super = 更换纹章键 / 手柄上方面键（Y、△）。" +
            "两个里没选的那个，在预设界面里用来删除预设（按住）。");
        _includeShared = Config.Bind("Rules", "Presets include shared slots", true,
            "If true, a preset also restores the two shared (Vesticrest) slots. " +
            "If false, shared slots are never changed and a preset tool that is already in a shared slot is left out.\n" +
            "开启时，预设也会还原两个共享槽；关闭时不改动共享槽，已经在共享槽里的工具会被跳过。");
        for (int i = 0; i < HotkeyCount; i++)
        {
            _loadKeys[i] = Config.Bind("Optional hotkeys", $"Load preset {i + 1}", KeyboardShortcut.Empty,
                $"Optional: equip preset {i + 1} of the current crest without opening the inventory (at a bench). Example: F5\n" +
                $"可选：不打开物品栏，直接装备当前纹章的预设{i + 1}（需在长椅上）。默认不绑键。");
            _saveKeys[i] = Config.Bind("Optional hotkeys", $"Save preset {i + 1}", KeyboardShortcut.Empty,
                $"Optional: save the current loadout into preset {i + 1} of the current crest. Example: F5 + LeftShift\n" +
                $"可选：把当前配装存进当前纹章的预设{i + 1}。默认不绑键。");
        }
        new Harmony(Id).PatchAll(typeof(Patches));
        Logger.LogInfo($"{Name} {Version} loaded");
    }

    private void Update()
    {
        for (int i = 0; i < HotkeyCount; i++)
        {
            if (_saveKeys[i].Value.IsDown()) { SavePreset(i); return; }
        }
        for (int i = 0; i < HotkeyCount; i++)
        {
            if (_loadKeys[i].Value.IsDown()) { LoadPreset(i); return; }
        }
    }

    private void SavePreset(int index)
    {
        string? crestId = PresetService.CurrentCrestId;
        if (string.IsNullOrEmpty(crestId) || ToolItemManager.IsCursed) return;
        var set = SaveData.GetOrCreate(crestId!);
        var snap = PresetService.Capture(crestId!);
        set.Save(index, snap);
        Logger.LogInfo($"Saved preset {index + 1} for {crestId}: [{string.Join(", ", snap.CrestTools)}]");
        WritePresetsNow();
        Toast(Text.Saved(index));
    }

    /// <summary>
    /// Writes the presets to disk right away. DataManager only writes them when the game itself saves, and the game
    /// saves when you sit down on the bench, before you change presets: quitting the application straight
    /// afterwards would lose them. Same file and format as DataManager.
    /// </summary>
    internal void WritePresetsNow()
    {
        try
        {
            var gm = GameManager.instance;
            if (gm == null || gm.profileID == 0) return;
            using var buffer = new MemoryStream();
            ((IRawSaveDataMod)this).WriteSaveData(buffer);
            string dir = DataPaths.SaveDataDir(gm.profileID);
            Directory.CreateDirectory(dir);
            File.WriteAllBytes(Path.Combine(dir, Id + ".json.dat"), buffer.ToArray());
        }
        catch (Exception e)
        {
            // Not fatal: they are still written the next time the game saves.
            Logger.LogWarning($"Could not write presets now, they will be saved with the game: {e.Message}");
        }
    }

    private void LoadPreset(int index)
    {
        string? crestId = PresetService.CurrentCrestId;
        if (string.IsNullOrEmpty(crestId)) return;
        if (!PresetService.CanChangeEquips(out string reason))
        {
            Toast(Text.Blocked(reason));
            return;
        }
        var set = SaveData.GetOrCreate(crestId!);
        var snap = set.Get(index);
        if (snap == null)
        {
            Toast(Text.Empty(index));
            return;
        }
        var result = PresetService.Apply(crestId!, snap, _includeShared.Value);
        if (result.Status == ApplyStatus.Blocked) { Toast(Text.Blocked("bench")); return; }
        set.ActiveIndex = index;
        Logger.LogInfo($"Applied preset {index + 1} for {crestId}: {result.Status}, equipped {result.Equipped}, skipped {result.Skipped}");
        Toast(Text.Applied(index, result.Skipped));
    }

    private void Toast(string message)
    {
        _toast = message;
        _toastUntil = Time.unscaledTime + 2.5f;
    }

    // Temporary feedback for the hotkey prototype; replaced by the in-inventory UI later.
    private void OnGUI()
    {
        if (Time.unscaledTime > _toastUntil || _toast.Length == 0) return;
        _toastStyle ??= new GUIStyle(GUI.skin.label)
        {
            alignment = TextAnchor.MiddleCenter,
            fontSize = Mathf.Max(18, Screen.height / 40),
        };
        var rect = new Rect(0, Screen.height * 0.82f, Screen.width, Screen.height * 0.08f);
        var shadow = new Rect(rect.x + 2, rect.y + 2, rect.width, rect.height);
        var old = GUI.color;
        GUI.color = new Color(0, 0, 0, 0.8f);
        GUI.Label(shadow, _toast, _toastStyle);
        GUI.color = new Color(1f, 0.96f, 0.88f, 1f);
        GUI.Label(rect, _toast, _toastStyle);
        GUI.color = old;
    }
}

public enum PresetButton
{
    Extra,
    Super,
}

internal static class Text
{
    internal static bool Zh
    {
        get
        {
            var lang = FontManager.CurrentLanguage;
            return lang is LanguageCode.ZH or LanguageCode.ZH_CN or LanguageCode.ZH_TW or LanguageCode.ZH_HK or LanguageCode.ZH_SG;
        }
    }

    public static string Presets => Zh ? "切换预设" : "Change Preset";
    public static string HoldToSave => Zh ? "保存预设" : "Save Preset";
    public static string PickUp => Zh ? "移动预设" : "Move Preset";
    public static string PutDown => Zh ? "放下预设" : "Put Down Preset";
    public static string Carrying => Zh
        ? "左右移动，确认放下\n返回则放回原处"
        : "Left/right to move, confirm to put down\nCancel to put it back";
    public static string HoldToDelete => Zh ? "删除预设" : "Delete Preset";

    /// <param name="hasGlyph">Whether the font that will show the label has a character.</param>
    public static string PresetLabel(int i, Func<char, bool> hasGlyph)
    {
        if (!Zh) return "Preset " + (i + 1);
        string number = Number(i);
        foreach (char c in number)
        {
            if (!hasGlyph(c)) return "预设" + (i + 1);
        }
        return "预设" + number;
    }

    public static string Deleted(bool othersMoved) => othersMoved
        ? (Zh ? "已删除，后面的预设往前补了一位" : "Deleted. Later presets moved up")
        : (Zh ? "已删除" : "Deleted");

    /// <summary>Text under the crest in the preset view. Tools and shared slots are shown as icons, not text.</summary>
    public static string Summary(LoadoutSnapshot? snap, bool lastUsed)
    {
        if (snap == null)
        {
            return Zh
                ? "这个预设还是空的\n按住「保存预设」把当前配装存进来"
                : "This preset is empty\nHold \"Save Preset\" to store the current loadout";
        }
        return lastUsed ? (Zh ? "上次使用的预设" : "Last used preset") : string.Empty;
    }

    public static string Saved(int i) => Zh ? $"已保存预设{Roman(i)}" : $"Preset {Roman(i)} saved";
    public static string Empty(int i) => Zh ? $"预设{Roman(i)}还是空的" : $"Preset {Roman(i)} is empty";

    public static string Applied(int i, int skipped) => skipped == 0
        ? (Zh ? $"已切换到预设{Roman(i)}" : $"Switched to preset {Roman(i)}")
        : (Zh ? $"已切换到预设{Roman(i)}（{skipped} 个工具无法装备，已跳过）" : $"Switched to preset {Roman(i)} ({skipped} tool(s) unavailable, skipped)");

    public static string Blocked(string reason) => reason switch
    {
        "cursed" => Zh ? "被诅咒时无法更换装备" : "Cannot change equipment while cursed",
        "inventory" => Zh ? "请先关闭物品栏" : "Close the inventory first",
        "no-save" => string.Empty,
        _ => Zh ? "在长椅休息时才能更换装备" : "Change equipment while resting at a bench",
    };

    // The game font has no Roman numeral glyphs (they render as boxes), so use plain characters.
    private const string Numbers = "一二三四五六七八九十";
    private static string Number(int i) => i < Numbers.Length ? Numbers[i].ToString() : (i + 1).ToString();
    private static string Roman(int i) => Zh ? Number(i) : (i + 1).ToString();
}
