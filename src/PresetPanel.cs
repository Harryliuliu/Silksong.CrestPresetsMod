using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using GlobalSettings;
using HarmonyLib;
using TMProOld;
using TeamCherry.NestedFadeGroup;
using UnityEngine;

namespace CrestPresets;

/// <summary>
/// Preset browser that lives inside the game's own crest-switching screen.
/// Everything visible is the game's own objects (crest, slots, arrows, prompts, texts, audio);
/// this class only drives them.
/// </summary>
internal sealed class PresetPanel : MonoBehaviour
{
    private const float HoldToSaveSeconds = 0.9f;

    // --- reflection into the game's private members ---------------------------------------
    private static readonly Type ListType = typeof(InventoryToolCrestList);
    private static readonly FieldInfo FManager = AccessTools.Field(ListType, "manager");
    private static readonly FieldInfo FPane = AccessTools.Field(ListType, "pane");
    private static readonly FieldInfo FPaneInput = AccessTools.Field(ListType, "paneInput");
    private static readonly FieldInfo FQueuedPaneEnded = AccessTools.Field(ListType, "queuedPaneEnded");
    private static readonly FieldInfo FWaitingForApply = AccessTools.Field(ListType, "isWaitingForApply");
    private static readonly FieldInfo FChangeCrestPressed = AccessTools.Field(ListType, "wasChangeCrestButtonPressed");
    private static readonly FieldInfo FSequenceRoutine = AccessTools.Field(ListType, "crestSwitchSequenceRoutine");
    private static readonly FieldInfo FUnlockedCrests = AccessTools.Field(ListType, "unlockedCrests");
    private static readonly FieldInfo FNameDisplays = AccessTools.Field(ListType, "crestNameDisplays");
    private static readonly FieldInfo FDescription = AccessTools.Field(ListType, "crestDescriptionDisplay");
    private static readonly FieldInfo FScrollAudio = AccessTools.Field(ListType, "scrollAudio");
    private static readonly FieldInfo FEnterAudio = AccessTools.Field(ListType, "changeCrestEnterAudio");
    private static readonly FieldInfo FExitAudio = AccessTools.Field(ListType, "changeCrestExitAudio");
    private static readonly FieldInfo FLeftArrow = AccessTools.Field(ListType, "scrollLeftArrow");
    private static readonly FieldInfo FRightArrow = AccessTools.Field(ListType, "scrollRightArrow");
    private static readonly FieldInfo FLeftArrowGroup = AccessTools.Field(ListType, "scrollLeftArrowGroup");
    private static readonly FieldInfo FRightArrowGroup = AccessTools.Field(ListType, "scrollRightArrowGroup");
    private static readonly FieldInfo FArrowFadeTime = AccessTools.Field(ListType, "arrowFadeTime");
    private static readonly MethodInfo MApplyCurrentCrest = AccessTools.Method(ListType, "ApplyCurrentCrest");
    private static readonly MethodInfo MSetCurrentCrest = AccessTools.Method(ListType, "SetCurrentCrest");

    private static readonly Type ManagerType = typeof(InventoryItemToolManager);
    private static readonly FieldInfo FSelectCrestPrompt = AccessTools.Field(ManagerType, "selectCrestPrompt");
    private static readonly FieldInfo FPromptLayout = AccessTools.Field(ManagerType, "promptLayout");
    private static readonly FieldInfo FExtraSlots = AccessTools.Field(ManagerType, "extraSlots");
    private static readonly FieldInfo FFailedAudio = AccessTools.Field(ManagerType, "failedAudioTable");

    private static readonly MethodInfo MSlotPlayAnim = AccessTools.Method(typeof(InventoryToolCrestSlot), "PlayAnim");
    private static readonly FieldInfo FSlotEquipAnim = AccessTools.Field(typeof(InventoryToolCrestSlot), "_equipAnim");
    private static readonly MethodInfo MFloatingEvaluate = AccessTools.Method(typeof(InventoryFloatingToolSlots), "Evaluate");

    // --- state ------------------------------------------------------------------------------
    private InventoryToolCrestList _list = null!;
    private InventoryItemToolManager? _manager;
    private InventoryToolCrest? _crest;
    private string _crestId = string.Empty;
    private int _index;
    private bool _waitRelease;
    private float _holdTime;
    private Coroutine? _flashRoutine;

    private GameObject? _prompt;
    private List<TMP_Text> _promptTexts = new();

    public bool Active { get; private set; }

    public static PresetPanel For(InventoryToolCrestList list)
    {
        var panel = list.GetComponent<PresetPanel>();
        if (!panel)
        {
            panel = list.gameObject.AddComponent<PresetPanel>();
            panel._list = list;
        }
        return panel;
    }

    private InventoryItemToolManager Manager => _manager ??= (InventoryItemToolManager)FManager.GetValue(_list);
    private CrestPresetSet Set => CrestPresetsPlugin.Instance.SaveData.GetOrCreate(_crestId);
    private T Get<T>(FieldInfo f) => (T)f.GetValue(_list);

    // --- called from the Update prefix: returns true when the game's own Update must be skipped
    public bool Tick()
    {
        try
        {
            return TickInner();
        }
        catch (Exception e)
        {
            CrestPresetsPlugin.Log.LogError($"Preset panel error, closing it: {e}");
            ForceClose();
            return false;
        }
    }

    private bool TickInner()
    {
        var manager = Manager;
        if (!manager) return false;
        EnsurePrompt();

        bool inSwitchMode = manager.EquipState == InventoryItemToolManager.EquipStates.SwitchCrest;
        if (Active && (Get<bool>(FQueuedPaneEnded) || !inSwitchMode))
        {
            Exit(silent: true); // inventory closed or state changed under us: let the game handle the rest
            return false;
        }
        if (!inSwitchMode) return false;

        var pane = Get<InventoryPaneBase>(FPane);
        var paneInput = Get<InventoryPaneInput>(FPaneInput);
        if (_list.IsBlocked || manager.IsActionsBlocked || Get<bool>(FWaitingForApply) ||
            !paneInput || !paneInput.enabled || !pane || !pane.IsPaneActive ||
            Get<Coroutine>(FSequenceRoutine) != null)
        {
            return Active;
        }

        var actions = ManagerSingleton<InputHandler>.Instance.inputActions;
        var pressed = Platform.Current.GetMenuAction(actions);
        var held = Platform.Current.GetMenuAction(actions, ignoreAttack: false, isContinuous: true);

        if (!Active)
        {
            if (pressed == Platform.MenuActions.Extra && _list.CurrentCrest && !_list.CurrentCrest.IsHidden &&
                !ToolItemManager.IsCursed)
            {
                Enter();
                FChangeCrestPressed.SetValue(_list, false);
                return true;
            }
            return false;
        }

        // Hold the "extra" button to save the current loadout into the selected preset.
        if (_waitRelease)
        {
            if (held != Platform.MenuActions.Extra) _waitRelease = false;
        }
        else if (held == Platform.MenuActions.Extra)
        {
            _holdTime += Time.unscaledDeltaTime;
            SetSlotFlash(Mathf.Clamp01(_holdTime / HoldToSaveSeconds) * 0.7f);
            if (_holdTime >= HoldToSaveSeconds)
            {
                SaveIntoSelected();
                _waitRelease = true;
                _holdTime = 0f;
            }
            return true;
        }
        if (_holdTime > 0f)
        {
            _holdTime = 0f;
            SetSlotFlash(0f);
        }

        if (pressed == Platform.MenuActions.Cancel)
        {
            Exit(silent: false);
        }
        else if (pressed == Platform.MenuActions.Submit)
        {
            ApplySelected();
        }
        return true;
    }

    // --- called from the SwitchSelectedCrest prefix ----------------------------------------
    public void Move(int direction)
    {
        if (!Active || direction == 0) return;
        try
        {
            int next = Mathf.Clamp(_index + Math.Sign(direction), 0, CrestPresetSet.SlotCount - 1);
            if (next == _index) return; // same as the game at the end of the crest list
            _index = next;
            var arrow = Get<BaseAnimator>(direction > 0 ? FRightArrow : FLeftArrow);
            if (arrow) arrow.StartAnimation();
            PlayAudio(FScrollAudio);
            ShowSelectedPreset(animate: true);
        }
        catch (Exception e)
        {
            CrestPresetsPlugin.Log.LogError($"Preset panel move error: {e}");
            ForceClose();
        }
    }

    public void RefreshPrompt()
    {
        if (!_prompt || !_manager) return;
        bool show = _manager!.EquipState == InventoryItemToolManager.EquipStates.SwitchCrest;
        _prompt!.SetActive(show);
        if (show) SetPromptText(Active ? Text.HoldToSave : Text.Presets);
        var layout = FPromptLayout.GetValue(_manager);
        if (layout != null) Traverse.Create(layout).Method("ForceUpdateLayoutNoCanvas").GetValue();
    }

    // --- enter / leave ----------------------------------------------------------------------
    private void Enter()
    {
        _crest = _list.CurrentCrest;
        _crestId = _crest.gameObject.name;
        _index = Set.ActiveIndex >= 0 ? Set.ActiveIndex : 0;
        _waitRelease = true;
        _holdTime = 0f;
        Active = true;

        foreach (var other in Get<List<InventoryToolCrest>>(FUnlockedCrests))
        {
            if (other && other != _crest) other.Show(value: false, isInstant: false);
        }
        PlayAudio(FEnterAudio);
        ShowSelectedPreset(animate: true);
        RefreshPrompt();
    }

    private void Exit(bool silent)
    {
        if (!Active) return;
        Active = false;
        _holdTime = 0f;
        SetSlotFlash(0f);
        if (_crest)
        {
            _crest!.GetEquippedForSlots(); // back to the crest's real loadout
            if (!silent)
            {
                foreach (var other in Get<List<InventoryToolCrest>>(FUnlockedCrests))
                {
                    if (other && other != _crest) other.Show(value: true, isInstant: false);
                }
                // Restores the crest name, description, arrows and combo prompt exactly as the game sets them.
                MSetCurrentCrest.Invoke(_list, new object[] { _crest, false, false });
                PlayAudio(FExitAudio);
            }
        }
        RefreshPrompt();
    }

    private void ForceClose()
    {
        try { Exit(silent: true); }
        catch { Active = false; }
    }

    // --- actions ----------------------------------------------------------------------------
    private void ApplySelected()
    {
        var manager = Manager;
        var snap = Set.Presets[_index];
        if (snap == null)
        {
            PlayFailed();
            return;
        }
        if (ToolItemManager.IsCursed)
        {
            manager.ShowCursedMsg(isCrestEquip: true, ToolItemType.Red);
            return;
        }
        if (!manager.CanChangeEquips())
        {
            // Same feedback as the game when equipping a crest away from a bench.
            if (manager.ShowingCrestMsg) manager.HideCrestEquipMsg();
            else manager.ShowCrestEquipMsg();
            return;
        }

        var result = PresetService.WriteToData(_crestId, snap, CrestPresetsPlugin.Instance.IncludeShared);
        if (result.Status == ApplyStatus.Blocked)
        {
            PlayFailed();
            return;
        }
        Set.ActiveIndex = _index;
        CrestPresetsPlugin.Log.LogInfo($"Equipped preset {_index + 1} on {_crestId}: equipped {result.Equipped}, skipped {result.Skipped}");

        Active = false;
        SetSlotFlash(0f);
        RefreshPrompt();

        // Hand over to the game's own "equip crest" sequence: burst animation, sound, return to tools.
        FWaitingForApply.SetValue(_list, true);
        var crest = _crest!;
        crest.DoEquip(() =>
        {
            MApplyCurrentCrest.Invoke(_list, null);
            RefreshSharedSlots();
        });
    }

    private void SaveIntoSelected()
    {
        var snap = PresetService.Capture(_crestId);
        var set = Set;
        set.Presets[_index] = snap;
        set.ActiveIndex = _index;
        CrestPresetsPlugin.Log.LogInfo($"Saved preset {_index + 1} on {_crestId}: [{string.Join(", ", snap.CrestTools)}]");
        ShowSelectedPreset(animate: true);
        PlayAudio(FExitAudio);
        if (_flashRoutine != null) StopCoroutine(_flashRoutine);
        _flashRoutine = StartCoroutine(SavedFlash());
    }

    // --- display ----------------------------------------------------------------------------
    private void ShowSelectedPreset(bool animate)
    {
        if (!_crest) return;
        var snap = Set.Presets[_index];
        var slots = _crest!.GetSlots().ToList();
        object? equipAnim = FSlotEquipAnim?.GetValue(null);
        for (int i = 0; i < slots.Count; i++)
        {
            ToolItem? tool = null;
            if (snap != null && i < snap.CrestTools.Count && !string.IsNullOrEmpty(snap.CrestTools[i]))
            {
                tool = ToolItemManager.GetToolByName(snap.CrestTools[i]);
                if (tool && !tool!.IsUnlocked) tool = null;
            }
            slots[i].SetEquipped(tool, isManual: false, refreshTools: false);
            if (animate && tool && equipAnim != null && MSlotPlayAnim != null)
            {
                MSlotPlayAnim.Invoke(slots[i], new[] { equipAnim });
            }
        }
        UpdateArrows();
        UpdateTexts(snap);
    }

    private void UpdateArrows()
    {
        float fade = Get<float>(FArrowFadeTime);
        var left = Get<NestedFadeGroupBase>(FLeftArrowGroup);
        var right = Get<NestedFadeGroupBase>(FRightArrowGroup);
        if (left) left.FadeTo(_index > 0 ? 1 : 0, fade, null, isRealtime: true);
        if (right) right.FadeTo(_index < CrestPresetSet.SlotCount - 1 ? 1 : 0, fade, null, isRealtime: true);
    }

    private void UpdateTexts(LoadoutSnapshot? snap)
    {
        string crestName = _crest ? (string)_crest!.DisplayName : string.Empty;
        foreach (var t in Get<TextMeshPro[]>(FNameDisplays) ?? Array.Empty<TextMeshPro>())
        {
            if (t) t.text = $"{crestName}  ·  {Text.PresetLabel(_index)}";
        }
        var desc = Get<TextMeshPro>(FDescription);
        if (desc) desc.text = Text.Summary(snap, Set.ActiveIndex == _index);
    }

    private void SetSlotFlash(float amount)
    {
        if (!_crest) return;
        foreach (var slot in _crest!.GetSlots()) slot.ItemFlashAmount = amount;
    }

    private IEnumerator SavedFlash()
    {
        const float time = 0.35f;
        for (float t = 0f; t < time; t += Time.unscaledDeltaTime)
        {
            SetSlotFlash(Mathf.Lerp(1f, 0f, t / time));
            yield return null;
        }
        SetSlotFlash(0f);
        _flashRoutine = null;
    }

    private void RefreshSharedSlots()
    {
        // The shared-slot UI caches its tools; re-read them so manual edits afterwards stay correct.
        var extra = FExtraSlots.GetValue(Manager) as InventoryFloatingToolSlots;
        if (extra && MFloatingEvaluate != null) MFloatingEvaluate.Invoke(extra, null);
    }

    private void PlayAudio(FieldInfo field)
    {
        var audio = (AudioEvent)field.GetValue(_list);
        audio.SpawnAndPlayOneShot(Audio.DefaultUIAudioSourcePrefab, _list.transform.position);
    }

    private void PlayFailed()
    {
        var table = FFailedAudio.GetValue(Manager) as RandomAudioClipTable;
        if (table) table!.SpawnAndPlayOneShot(Audio.DefaultUIAudioSourcePrefab, _list.transform.position);
    }

    // --- prompt: a clone of the game's own "select crest" prompt, re-bound to the Extra action
    private void EnsurePrompt()
    {
        if (_prompt || !_manager) return;
        var source = FSelectCrestPrompt.GetValue(_manager) as NestedFadeGroupBase;
        if (!source) return;

        _prompt = Instantiate(source!.gameObject, source.transform.parent);
        _prompt.name = "CrestPresets Prompt";
        _prompt.transform.SetSiblingIndex(source.transform.GetSiblingIndex() + 1);

        foreach (var localized in _prompt.GetComponentsInChildren<SetTextMeshProGameText>(true))
        {
            DestroyImmediate(localized);
        }
        var iconLabels = new HashSet<TMP_Text>();
        int icons = 0;
        foreach (var icon in _prompt.GetComponentsInChildren<MenuButtonIcon>(true))
        {
            icon.menuAction = Platform.MenuActions.Extra;
            icon.RefreshButtonIcon();
            if (icon.label) iconLabels.Add(icon.label);
            icons++;
        }
        foreach (var icon in _prompt.GetComponentsInChildren<ActionButtonIconBase>(true))
        {
            if (icon.label) iconLabels.Add(icon.label);
        }
        _promptTexts = _prompt.GetComponentsInChildren<TMP_Text>(true).Where(t => !iconLabels.Contains(t)).ToList();
        var fade = _prompt.GetComponent<NestedFadeGroupBase>();
        if (fade) fade.AlphaSelf = 1f;
        if (icons == 0) CrestPresetsPlugin.Log.LogWarning("Prompt clone has no MenuButtonIcon; button glyph may be wrong.");
        RefreshPrompt();
    }

    private void SetPromptText(string text)
    {
        foreach (var t in _promptTexts)
        {
            if (t) t.text = text;
        }
        var fade = _prompt ? _prompt!.GetComponent<NestedFadeGroupBase>() : null;
        if (fade) fade!.AlphaSelf = 1f;
    }
}
