using System.Diagnostics.CodeAnalysis;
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
    public const string Version = "0.2.0";

    internal static CrestPresetsPlugin Instance { get; private set; } = null!;
    internal static ManualLogSource Log { get; private set; } = null!;
    internal bool IncludeShared => _includeShared.Value;

    private PresetSaveData _saveData = new();

    [AllowNull]
    public PresetSaveData SaveData
    {
        get => _saveData;
        set => _saveData = value ?? new PresetSaveData();
    }

    private readonly ConfigEntry<KeyboardShortcut>[] _loadKeys = new ConfigEntry<KeyboardShortcut>[CrestPresetSet.SlotCount];
    private readonly ConfigEntry<KeyboardShortcut>[] _saveKeys = new ConfigEntry<KeyboardShortcut>[CrestPresetSet.SlotCount];
    private ConfigEntry<bool> _includeShared = null!;

    private string _toast = string.Empty;
    private float _toastUntil;
    private GUIStyle? _toastStyle;

    private void Awake()
    {
        Instance = this;
        Log = Logger;
        for (int i = 0; i < CrestPresetSet.SlotCount; i++)
        {
            _loadKeys[i] = Config.Bind("Optional hotkeys", $"Load preset {i + 1}", KeyboardShortcut.Empty,
                $"Optional: equip preset {i + 1} of the current crest without opening the inventory (at a bench). Example: F5");
            _saveKeys[i] = Config.Bind("Optional hotkeys", $"Save preset {i + 1}", KeyboardShortcut.Empty,
                $"Optional: save the current loadout into preset {i + 1} of the current crest. Example: F5 + LeftShift");
        }
        _includeShared = Config.Bind("Rules", "Presets include shared slots", true,
            "If true, a preset also restores the two shared (Vesticrest) slots. " +
            "If false, shared slots are never changed and a preset tool that is already in a shared slot is left out.");
        new Harmony(Id).PatchAll(typeof(Patches));
        Logger.LogInfo($"{Name} {Version} loaded");
    }

    private void Update()
    {
        for (int i = 0; i < CrestPresetSet.SlotCount; i++)
        {
            if (_saveKeys[i].Value.IsDown()) { SavePreset(i); return; }
        }
        for (int i = 0; i < CrestPresetSet.SlotCount; i++)
        {
            if (_loadKeys[i].Value.IsDown()) { LoadPreset(i); return; }
        }
    }

    private void SavePreset(int index)
    {
        string? crestId = PresetService.CurrentCrestId;
        if (string.IsNullOrEmpty(crestId) || ToolItemManager.IsCursed) return;
        var set = SaveData.GetOrCreate(crestId!);
        set.Presets[index] = PresetService.Capture(crestId!);
        set.ActiveIndex = index;
        Logger.LogInfo($"Saved preset {index + 1} for {crestId}: [{string.Join(", ", set.Presets[index]!.CrestTools)}]");
        Toast(Text.Saved(index));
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
        var snap = set.Presets[index];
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

    public static string Presets => Zh ? "预设" : "Presets";
    public static string HoldToSave => Zh ? "按住保存" : "Hold to save";
    public static string PresetLabel(int i) => (Zh ? "预设 " : "Preset ") + Roman(i);

    public static string Summary(LoadoutSnapshot? snap, bool lastUsed)
    {
        if (snap == null)
        {
            return Zh
                ? "这个预设还是空的。\n按住「按住保存」对应的按键，把这个纹章当前的配装存进来。"
                : "This preset is empty.\nHold the save button to store this crest's current loadout here.";
        }
        var tools = new System.Collections.Generic.List<string>();
        foreach (var name in snap.CrestTools) if (!string.IsNullOrEmpty(name)) tools.Add(ToolName(name));
        var shared = new System.Collections.Generic.List<string>();
        foreach (var kv in snap.SharedTools) if (!string.IsNullOrEmpty(kv.Value)) shared.Add(ToolName(kv.Value));

        string sep = Zh ? "、" : ", ";
        string text = tools.Count > 0 ? string.Join(sep, tools) : (Zh ? "（纹章槽为空）" : "(no crest tools)");
        if (shared.Count > 0) text += "\n" + (Zh ? "共享槽：" : "Shared: ") + string.Join(sep, shared);
        if (lastUsed) text += "\n" + (Zh ? "上次使用的预设" : "Last used");
        return text;
    }

    private static string ToolName(string name)
    {
        var tool = ToolItemManager.GetToolByName(name);
        if (!tool) return name;
        string display = tool.DisplayName;
        if (!tool.IsUnlocked) display += Zh ? "（未获得）" : " (not obtained)";
        return display;
    }

    public static string Saved(int i) => Zh ? $"已保存预设 {Roman(i)}" : $"Preset {Roman(i)} saved";
    public static string Empty(int i) => Zh ? $"预设 {Roman(i)} 还是空的" : $"Preset {Roman(i)} is empty";

    public static string Applied(int i, int skipped) => skipped == 0
        ? (Zh ? $"已切换到预设 {Roman(i)}" : $"Switched to preset {Roman(i)}")
        : (Zh ? $"已切换到预设 {Roman(i)}（{skipped} 个工具无法装备，已跳过）" : $"Switched to preset {Roman(i)} ({skipped} tool(s) unavailable, skipped)");

    public static string Blocked(string reason) => reason switch
    {
        "cursed" => Zh ? "被诅咒时无法更换装备" : "Cannot change equipment while cursed",
        "inventory" => Zh ? "请先关闭物品栏" : "Close the inventory first",
        "no-save" => string.Empty,
        _ => Zh ? "在长椅休息时才能更换装备" : "Change equipment while resting at a bench",
    };

    private static string Roman(int i) => i switch { 0 => "Ⅰ", 1 => "Ⅱ", 2 => "Ⅲ", _ => (i + 1).ToString() };
}
