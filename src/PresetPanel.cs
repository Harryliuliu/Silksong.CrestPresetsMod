using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using GlobalSettings;
using HarmonyLib;
using TMProOld;
using TeamCherry.NestedFadeGroup;
using UnityEngine;

namespace CrestPresets;

/// <summary>
/// Preset browser that lives inside the game's own crest-switching screen.
/// Everything visible is the game's own objects (crest, slots, arrows, prompts, texts, audio) or copies of them;
/// this class only drives them.
/// </summary>
internal sealed class PresetPanel : MonoBehaviour
{
    private const float HoldSeconds = 0.9f;      // hold to save, hold to delete
    private const int ThumbCopies = 3;           // most neighbours on screen at once (while sliding)
    private const float PromptRowFactor = 1.35f; // row spacing of stacked prompts, relative to the button icon height
    private const float SlotScaleOther = 0.7f;   // InventoryToolCrest._slotScaleOther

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
    private static readonly FieldInfo FCrestSpacing = AccessTools.Field(ListType, "crestSpacing");
    private static readonly FieldInfo FAdjacentOffset = AccessTools.Field(ListType, "adjacentCrestOffset");
    private static readonly FieldInfo FScrollTime = AccessTools.Field(ListType, "scrollTime");
    private static readonly MethodInfo MApplyCurrentCrest = AccessTools.Method(ListType, "ApplyCurrentCrest");
    private static readonly MethodInfo MSetCurrentCrest = AccessTools.Method(ListType, "SetCurrentCrest");

    private static readonly Type CrestType = typeof(InventoryToolCrest);
    private static readonly FieldInfo FTemplateSlots = AccessTools.Field(CrestType, "templateSlots");
    private static readonly FieldInfo FSpawnedDisplay = AccessTools.Field(CrestType, "spawnedDisplayObjects");
    private static readonly FieldInfo FCrestSprite = AccessTools.Field(CrestType, "crestSprite");
    private static readonly FieldInfo FCrestSilhouette = AccessTools.Field(CrestType, "crestSilhouette");
    private static readonly FieldInfo FDeselectedScale = AccessTools.Field(CrestType, "deselectedScale");
    private static readonly FieldInfo FDefaultScale = AccessTools.Field(CrestType, "defaultScale");
    private static readonly FieldInfo FCrestLerpTime = AccessTools.Field(CrestType, "lerpTime");
    private static readonly FieldInfo FCrestIsNew = AccessTools.Field(CrestType, "isNew");

    private static readonly Type ManagerType = typeof(InventoryItemToolManager);
    private static readonly FieldInfo FSelectCrestPrompt = AccessTools.Field(ManagerType, "selectCrestPrompt");
    private static readonly FieldInfo FExtraSlots = AccessTools.Field(ManagerType, "extraSlots");
    private static readonly FieldInfo FFailedAudio = AccessTools.Field(ManagerType, "failedAudioTable");
    private static readonly FieldInfo FToolTween = AccessTools.Field(ManagerType, "tweenTool");
    private static readonly FieldInfo FUnequipAudio = AccessTools.Field(typeof(InventoryItemToolTween), "returnSound");

    private static readonly Type SlotType = typeof(InventoryToolCrestSlot);
    private static readonly MethodInfo MSlotPlayAnim = AccessTools.Method(SlotType, "PlayAnim");
    private static readonly FieldInfo FSlotEquipAnim = AccessTools.Field(SlotType, "_equipAnim");
    private static readonly FieldInfo FSlotSavedEvent = AccessTools.Field(SlotType, "OnSetEquipSaved");
    private static readonly MethodInfo MSlotUpdateDisplay = AccessTools.Method(SlotType, "UpdateSlotDisplay");

    private static readonly FieldInfo FFloatingConfig = AccessTools.Field(typeof(InventoryFloatingToolSlots), "currentConfig");
    private static readonly MethodInfo MFloatingEvaluate = AccessTools.Method(typeof(InventoryFloatingToolSlots), "Evaluate");

    private static bool _loggedLayout;

    private enum HoldAction { None, Save, Delete }

    // --- state ------------------------------------------------------------------------------
    private InventoryToolCrestList _list = null!;
    private InventoryItemToolManager? _manager;
    private InventoryToolCrest? _crest;
    private string _crestId = string.Empty;
    private int _index;
    private bool _waitRelease;
    private HoldAction _hold;
    private float _holdTime;
    private Coroutine? _feedbackRoutine; // short animation after saving or deleting

    // neighbouring presets, drawn like the game's neighbouring crests
    // Copies are made once and then only shown/hidden: destroying them leaves the game's fade groups and panes
    // holding references to dead objects (v0.3 bug: the whole tools pane stayed faint).
    private GameObject? _thumbRoot;
    private readonly List<InventoryToolCrest> _thumbPool = new();
    private readonly Dictionary<int, InventoryToolCrest> _thumbs = new();
    private Coroutine? _hideThumbsRoutine;
    private Vector3 _crestBase;
    private Coroutine? _slideRoutine;
    private int _slideFrom, _slideTo;

    // shared (Vesticrest) slots, drawn as a copy of the game's own floating slots
    private GameObject? _sharedRoot;
    private object? _sharedConfig;
    private readonly List<(InventoryToolCrestSlot Slot, string Id)> _sharedSlots = new();

    // prompts: copies of the game's "select crest" prompt, stacked above it
    private NestedFadeGroupBase? _promptSource;
    private SpriteRenderer? _srcIcon;
    private TMP_Text? _srcText;
    private PromptRow? _presetPrompt, _deletePrompt;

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
    private int Count => Set.PageCount;
    private static Platform.MenuActions PresetAction => CrestPresetsPlugin.Instance.PresetAction;
    private static Platform.MenuActions DeleteAction => CrestPresetsPlugin.Instance.DeleteAction;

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
        EnsurePrompts();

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
            if (pressed == PresetAction && _list.CurrentCrest && !_list.CurrentCrest.IsHidden &&
                !ToolItemManager.IsCursed)
            {
                Enter();
                FChangeCrestPressed.SetValue(_list, false);
                return true;
            }
            return false;
        }

        // Hold the preset button to save the current loadout into the selected preset, the other one to delete it.
        var hold = HoldAction.None;
        if (_waitRelease)
        {
            if (held != PresetAction && held != DeleteAction) _waitRelease = false;
        }
        else if (held == PresetAction)
        {
            hold = HoldAction.Save;
        }
        else if (held == DeleteAction && Set.CanRemove(_index))
        {
            hold = HoldAction.Delete;
        }
        if (hold != _hold)
        {
            CancelHold();
            if (hold != HoldAction.None) StopFeedback();
            if (hold == HoldAction.Delete) FinishSlide();
            _hold = hold;
        }
        if (_hold != HoldAction.None)
        {
            _holdTime += Time.unscaledDeltaTime;
            float progress = Mathf.Clamp01(_holdTime / HoldSeconds);
            if (_hold == HoldAction.Save) SetSlotFlash(progress * 0.7f);
            else SetSelectedLook(1f - progress);
            if (progress >= 1f)
            {
                _hold = HoldAction.None;
                _holdTime = 0f;
                _waitRelease = true;
                if (hold == HoldAction.Save) SaveIntoSelected();
                else DeleteSelected();
            }
            return true;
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
            int from = _index;
            int to = Mathf.Clamp(_index + Math.Sign(direction), 0, Count - 1);
            if (to == from) return; // same as the game at the end of the crest list
            CancelHold(); // never save or delete a preset other than the one the button was pressed on
            _waitRelease = true;
            StopFeedback();
            FinishSlide();
            _index = to;

            // The thumbnail that showed the new preset now shows the one we are leaving.
            if (_thumbs.TryGetValue(to, out var thumb))
            {
                _thumbs.Remove(to);
                _thumbs[from] = thumb;
                if (thumb) FillThumb(thumb, from);
            }
            AssignThumbs(Math.Min(from, to) - 1, Math.Max(from, to) + 1);

            var arrow = Get<BaseAnimator>(direction > 0 ? FRightArrow : FLeftArrow);
            if (arrow) arrow.StartAnimation();
            PlayAudio(FScrollAudio);
            ShowSelectedPreset(animate: false);
            if (_crest && isActiveAndEnabled) _slideRoutine = StartCoroutine(Slide(from, to));
        }
        catch (Exception e)
        {
            CrestPresetsPlugin.Log.LogError($"Preset panel move error: {e}");
            ForceClose();
        }
    }

    public void RefreshPrompt()
    {
        if (_presetPrompt == null || _deletePrompt == null || !_manager) return;
        bool show = _manager!.EquipState == InventoryItemToolManager.EquipStates.SwitchCrest &&
                    _promptSource && _promptSource!.gameObject.activeSelf;
        _presetPrompt.Show(show, PresetAction, Active ? Text.HoldToSave : Text.Presets);
        _deletePrompt.Show(show && Active && Set.CanRemove(_index), DeleteAction, Text.HoldToDelete);
        LayoutPrompts();
    }

    private void LateUpdate()
    {
        try
        {
            LayoutPrompts();
        }
        catch (Exception e)
        {
            CrestPresetsPlugin.Log.LogError($"Preset prompt layout error: {e}");
            _presetPrompt?.Hide();
            _deletePrompt?.Hide();
        }
    }

    private void OnDisable()
    {
        // The inventory was closed or destroyed while the preset view was open.
        if (Active) ForceClose();
        HideCopies();
    }

    // --- enter / leave ----------------------------------------------------------------------
    private void Enter()
    {
        _crest = _list.CurrentCrest;
        _crestId = _crest.gameObject.name;
        _index = Set.ActiveIndex >= 0 ? Set.ActiveIndex : 0;
        _waitRelease = true;
        _hold = HoldAction.None;
        _holdTime = 0f;
        Active = true;
        _crestBase = HomeLocalPosition(_crest);

        foreach (var other in Get<List<InventoryToolCrest>>(FUnlockedCrests))
        {
            if (other && other != _crest) other.Show(value: false, isInstant: false);
        }

        try { ShowThumbs(); }
        catch (Exception e)
        {
            CrestPresetsPlugin.Log.LogError($"Could not show preset thumbnails: {e}");
            HideThumbs(0f);
        }
        try { ShowShared(); }
        catch (Exception e)
        {
            CrestPresetsPlugin.Log.LogError($"Could not show shared slot icons: {e}");
            HideShared();
        }
        LogLayoutOnce();

        PlayAudio(FEnterAudio);
        ShowSelectedPreset(animate: true);
    }

    private void Exit(bool silent)
    {
        if (!Active) return;
        CancelHold();
        StopFeedback();
        FinishSlide();
        Active = false;
        SetSlotFlash(0f);
        HideShared();
        if (_crest)
        {
            _crest!.GetEquippedForSlots(); // back to the crest's real loadout
            if (!silent)
            {
                foreach (var other in Get<List<InventoryToolCrest>>(FUnlockedCrests))
                {
                    if (other && other != _crest) other.Show(value: true, isInstant: false);
                }
                HideThumbs(FadeOutThumbs());
                // Restores the crest name, description, arrows and position exactly as the game sets them.
                MSetCurrentCrest.Invoke(_list, new object[] { _crest, false, false });
                PlayAudio(FExitAudio);
            }
            else
            {
                HideThumbs(0f);
                _crest!.transform.localPosition = _crestBase;
            }
        }
        else
        {
            HideThumbs(0f);
        }
        RefreshPrompt();
    }

    private void ForceClose()
    {
        try { Exit(silent: true); }
        catch { Active = false; }
        try { HideCopies(); }
        catch { /* best effort */ }
    }

    // --- actions ----------------------------------------------------------------------------
    private void ApplySelected()
    {
        var manager = Manager;
        var snap = Set.Get(_index);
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

        StopFeedback();
        FinishSlide();
        Active = false;
        SetSlotFlash(0f);
        RefreshPrompt();

        // Hand over to the game's own "equip crest" sequence: burst animation, sound, return to tools.
        FWaitingForApply.SetValue(_list, true);
        var crest = _crest!;
        crest.DoEquip(() =>
        {
            // The neighbouring presets leave the same way the game's neighbouring crests do.
            HideShared();
            HideThumbs(FadeOutThumbs());
            MApplyCurrentCrest.Invoke(_list, null);
            RefreshSharedSlots();
        });
    }

    private void SaveIntoSelected()
    {
        var snap = PresetService.Capture(_crestId);
        Set.Save(_index, snap);
        CrestPresetsPlugin.Log.LogInfo($"Saved preset {_index + 1} on {_crestId}: [{string.Join(", ", snap.CrestTools)}]");
        CrestPresetsPlugin.Instance.WritePresetsNow();
        ShowSelectedPreset(animate: true);
        RefreshThumbs(); // saving on the last page adds a new empty one after it
        PlayAudio(FExitAudio);
        _feedbackRoutine = StartCoroutine(SavedFlash());
    }

    private void DeleteSelected()
    {
        var set = Set;
        bool othersMoved = _index < set.Presets.Count - 1;
        set.Remove(_index);
        CrestPresetsPlugin.Log.LogInfo($"Deleted preset {_index + 1} on {_crestId}, {set.Presets.Count} left");
        CrestPresetsPlugin.Instance.WritePresetsNow();
        _index = Mathf.Min(_index, set.PageCount - 1);
        ShowSelectedPreset(animate: false, Text.Deleted(othersMoved));
        RefreshThumbs();
        PlayUnequipSound();
        _feedbackRoutine = StartCoroutine(NextPresetAppears());
    }

    private void CancelHold()
    {
        if (_hold == HoldAction.Save) SetSlotFlash(0f);
        else if (_hold == HoldAction.Delete) RestoreSelectedLook();
        _hold = HoldAction.None;
        _holdTime = 0f;
    }

    // --- display ----------------------------------------------------------------------------
    private void ShowSelectedPreset(bool animate, string? notice = null)
    {
        if (!_crest) return;
        var snap = Set.Get(_index);
        FillSlots(_crest!, snap, animate);
        FillShared(snap, animate);
        UpdateArrows();
        UpdateTexts(snap, notice);
        RefreshPrompt();
    }

    private static void FillSlots(InventoryToolCrest crest, LoadoutSnapshot? snap, bool animate)
    {
        var slots = crest.GetSlots().ToList();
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
    }

    /// <summary>The game colours each slot by its type in UpdateSlotDisplay; copies need one call to get it.</summary>
    private static void RefreshSlotDisplay(IEnumerable<InventoryToolCrestSlot> slots)
    {
        if (MSlotUpdateDisplay == null) return;
        foreach (var slot in slots)
        {
            if (slot) MSlotUpdateDisplay.Invoke(slot, new object[] { true });
        }
    }

    private void FillShared(LoadoutSnapshot? snap, bool animate)
    {
        object? equipAnim = FSlotEquipAnim?.GetValue(null);
        foreach (var (slot, id) in _sharedSlots)
        {
            if (!slot) continue;
            ToolItem? tool = null;
            if (snap != null && snap.SharedTools.TryGetValue(id, out var name) && !string.IsNullOrEmpty(name))
            {
                tool = ToolItemManager.GetToolByName(name);
                if (tool && !tool!.IsUnlocked) tool = null;
            }
            bool changed = slot.EquippedItem != tool;
            slot.SetEquipped(tool, isManual: false, refreshTools: false);
            if ((animate || changed) && tool && equipAnim != null && MSlotPlayAnim != null)
            {
                MSlotPlayAnim.Invoke(slot, new[] { equipAnim });
            }
        }
    }

    private void UpdateArrows()
    {
        float fade = Get<float>(FArrowFadeTime);
        var left = Get<NestedFadeGroupBase>(FLeftArrowGroup);
        var right = Get<NestedFadeGroupBase>(FRightArrowGroup);
        if (left) left.FadeTo(_index > 0 ? 1 : 0, fade, null, isRealtime: true);
        if (right) right.FadeTo(_index < Count - 1 ? 1 : 0, fade, null, isRealtime: true);
    }

    private void UpdateTexts(LoadoutSnapshot? snap, string? notice)
    {
        foreach (var t in Get<TextMeshPro[]>(FNameDisplays) ?? Array.Empty<TextMeshPro>())
        {
            if (t) t.text = Text.PresetLabel(_index, c => HasGlyph(t.font, c));
        }
        var desc = Get<TextMeshPro>(FDescription);
        if (desc) desc.text = notice ?? Text.Summary(snap, Set.ActiveIndex == _index);
    }

    private static bool HasGlyph(TMP_FontAsset? font, char c)
    {
        // Reading characterDictionary makes the font load its table if it has not been used yet.
        return font && font!.characterDictionary != null && font.HasCharacter(c, searchFallbacks: true);
    }

    private void SetSlotFlash(float amount)
    {
        if (!_crest) return;
        foreach (var slot in _crest!.GetSlots()) slot.ItemFlashAmount = amount;
        foreach (var (slot, _) in _sharedSlots)
        {
            if (slot) slot.ItemFlashAmount = amount;
        }
    }

    /// <summary>
    /// 1 = the game's "selected" look, 0 = the small silhouette of its unselected crests. Holding delete fades the
    /// preset from one to the other, so letting go early visibly brings it back.
    /// </summary>
    private void SetSelectedLook(float selected)
    {
        if (!_crest) return;
        SetLook(_crest!, selected);
        foreach (var (slot, _) in _sharedSlots)
        {
            if (slot) slot.ItemFlashAmount = 1f - selected;
        }
    }

    private void RestoreSelectedLook()
    {
        SetSelectedLook(1f);
        if (_crest) _crest!.UpdateListDisplay(isInstant: true); // the game's own "selected" state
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
        _feedbackRoutine = null;
    }

    /// <summary>After a delete: whatever took the place of the preset comes up like a newly selected crest.</summary>
    private IEnumerator NextPresetAppears()
    {
        float time = Mathf.Max(0.01f, _crest ? (float)FCrestLerpTime.GetValue(_crest) : 0.2f);
        for (float t = 0f; t < time; t += Time.unscaledDeltaTime)
        {
            SetSelectedLook(t / time);
            yield return null;
        }
        RestoreSelectedLook();
        _feedbackRoutine = null;
    }

    private void StopFeedback()
    {
        if (_feedbackRoutine == null) return;
        StopCoroutine(_feedbackRoutine);
        _feedbackRoutine = null;
        RestoreSelectedLook();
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

    private void PlayUnequipSound()
    {
        // The sound of a tool leaving its slot.
        var tween = FToolTween?.GetValue(Manager) as InventoryItemToolTween;
        if (!tween || FUnequipAudio == null) return;
        var audio = (AudioEvent)FUnequipAudio.GetValue(tween);
        audio.SpawnAndPlayOneShot(Audio.DefaultUIAudioSourcePrefab, _list.transform.position);
    }

    private void PlayFailed()
    {
        var table = FFailedAudio.GetValue(Manager) as RandomAudioClipTable;
        if (table) table!.SpawnAndPlayOneShot(Audio.DefaultUIAudioSourcePrefab, _list.transform.position);
    }

    // --- neighbouring presets ---------------------------------------------------------------
    // The game shows the crests next to the selected one smaller and as silhouettes, and slides the row when
    // you scroll. We do the same with a few copies of the selected crest, re-used for whichever presets are near.

    private Vector3 HomeLocalPosition(InventoryToolCrest crest)
    {
        // Where InventoryToolCrestList.UpdateCrestPositions puts the selected crest once a scroll has finished.
        var pos = crest.transform.localPosition;
        int i = Get<List<InventoryToolCrest>>(FUnlockedCrests).IndexOf(crest);
        if (i < 0 || !crest.CrestData) return pos;
        var offset = crest.CrestData.InvOffset;
        return new Vector3(offset.x + Get<float>(FCrestSpacing) * i, offset.y, pos.z);
    }

    private void ShowThumbs()
    {
        var crest = _crest!;
        StopHidingThumbs();
        EnsureThumbPool(crest);
        _thumbRoot!.SetActive(true);
        _thumbs.Clear();

        var defaultScale = (Vector2)FDefaultScale.GetValue(crest);
        foreach (var thumb in _thumbPool)
        {
            if (!thumb) continue;
            thumb.gameObject.SetActive(true);
            thumb.Setup(crest.CrestData); // the game re-uses crest objects the same way (slots are pooled by type)
            foreach (var slot in thumb.GetComponentsInChildren<InventoryToolCrestSlot>(true))
            {
                FSlotSavedEvent?.SetValue(slot, null); // never let a copy write to the save
                slot.SetIsVisible(false);
            }
            FCrestIsNew?.SetValue(thumb, false);
            thumb.transform.localScale = new Vector3(defaultScale.x, defaultScale.y, 1f);
            thumb.UpdateListDisplay(isInstant: true); // the game's own "not selected" look
            thumb.Show(value: false, isInstant: true);
        }
        RefreshThumbs();
    }

    /// <summary>Shows the presets next to the selected one with their current content; new ones fade in.</summary>
    private void RefreshThumbs()
    {
        var shown = new HashSet<InventoryToolCrest>(_thumbs.Values);
        AssignThumbs(_index - 1, _index + 1);
        foreach (var kv in _thumbs) FillThumb(kv.Value, kv.Key);
        Layout(_index, _index, 1f, 1f, includeCrest: false);
        foreach (var thumb in _thumbs.Values)
        {
            // Fade in like the game's neighbouring crests when crest mode opens.
            if (shown.Contains(thumb)) continue;
            thumb.Show(value: false, isInstant: true);
            thumb.Show(value: true, isInstant: false);
        }
    }

    /// <summary>
    /// Gives every page from <paramref name="first"/> to <paramref name="last"/> a copy, except the selected page
    /// (that is the real crest). Copies of pages outside the range are freed for re-use and fade out.
    /// </summary>
    private void AssignThumbs(int first, int last)
    {
        first = Math.Max(first, 0);
        last = Math.Min(last, Count - 1);
        foreach (int k in _thumbs.Keys.ToList())
        {
            if (k < first || k > last || k == _index || !_thumbs[k]) _thumbs.Remove(k);
        }
        for (int k = first; k <= last; k++)
        {
            if (k == _index || _thumbs.ContainsKey(k)) continue;
            var spare = _thumbPool.FirstOrDefault(t => t && !_thumbs.ContainsValue(t));
            if (!spare) break;
            FillThumb(spare!, k);
            _thumbs[k] = spare!;
        }
        foreach (var thumb in _thumbPool)
        {
            if (thumb && !_thumbs.ContainsValue(thumb)) thumb.Show(value: false, isInstant: false);
        }
    }

    private void FillThumb(InventoryToolCrest thumb, int page)
    {
        FillSlots(thumb, Set.Get(page), animate: false);
        RefreshSlotDisplay(thumb.GetSlots()); // slot colours by type, like the game's own crests
    }

    private void EnsureThumbPool(InventoryToolCrest crest)
    {
        _thumbPool.RemoveAll(t => !t);
        if (_thumbRoot && _thumbPool.Count >= ThumbCopies) return;

        if (!_thumbRoot)
        {
            var holder = new GameObject("CrestPresets Thumbs");
            holder.SetActive(false);
            holder.layer = crest.gameObject.layer;
            holder.transform.SetParent(crest.transform.parent, worldPositionStays: false);
            holder.transform.localPosition = Vector3.zero;
            holder.transform.localRotation = Quaternion.identity;
            holder.transform.localScale = Vector3.one;
            _thumbRoot = holder;
        }

        // Copies made under an inactive parent don't run any of their scripts until we have cleaned them up.
        bool wasActive = _thumbRoot!.activeSelf;
        _thumbRoot.SetActive(false);
        while (_thumbPool.Count < ThumbCopies) _thumbPool.Add(CopyCrest(crest, _thumbRoot.transform));
        _thumbRoot.SetActive(wasActive);
    }

    private static InventoryToolCrest CopyCrest(InventoryToolCrest crest, Transform parent)
    {
        var go = Instantiate(crest.gameObject, parent);
        var copy = go.GetComponent<InventoryToolCrest>();

        // The copy carries the slots and display object the original spawned for itself; Setup on the copy
        // spawns its own, so remove these first.
        var templates = FTemplateSlots.GetValue(copy) as InventoryToolCrestSlot[] ?? Array.Empty<InventoryToolCrestSlot>();
        var doomed = new List<GameObject>();
        foreach (var slot in go.GetComponentsInChildren<InventoryToolCrestSlot>(true))
        {
            if (Array.IndexOf(templates, slot) < 0) doomed.Add(slot.gameObject);
        }
        if (FSpawnedDisplay.GetValue(crest) is Dictionary<GameObject, GameObject> displays)
        {
            foreach (var shown in displays.Values)
            {
                var twin = shown ? FindCopy(crest.transform, go.transform, shown.transform) : null;
                if (twin) doomed.Add(twin!.gameObject);
            }
        }
        foreach (var obj in doomed)
        {
            if (obj) DestroyImmediate(obj);
        }
        return copy;
    }

    /// <summary>Finds the object in a copied hierarchy that corresponds to <paramref name="target"/> in the original.</summary>
    private static Transform? FindCopy(Transform originalRoot, Transform copyRoot, Transform target)
    {
        var path = new List<int>();
        for (var t = target; t != originalRoot; t = t.parent)
        {
            if (!t) return null;
            path.Add(t.GetSiblingIndex());
        }
        var result = copyRoot;
        for (int i = path.Count - 1; i >= 0; i--)
        {
            if (path[i] >= result.childCount) return null;
            result = result.GetChild(path[i]);
        }
        return result;
    }

    private IEnumerator Slide(int from, int to)
    {
        _slideFrom = from;
        _slideTo = to;
        float scroll = Mathf.Max(0.01f, Get<float>(FScrollTime));
        float look = Mathf.Max(0.01f, _crest ? (float)FCrestLerpTime.GetValue(_crest) : 0.2f);
        float total = Mathf.Max(scroll, look);
        for (float t = 0f; t < total; t += Time.unscaledDeltaTime)
        {
            Layout(from, to, Mathf.Clamp01(t / scroll), Mathf.Clamp01(t / look), includeCrest: true);
            yield return null;
        }
        _slideRoutine = null;
        EndSlide();
    }

    private void FinishSlide()
    {
        if (_slideRoutine == null) return;
        StopCoroutine(_slideRoutine);
        _slideRoutine = null;
        EndSlide();
    }

    private void EndSlide()
    {
        Layout(_slideTo, _slideTo, 1f, 1f, includeCrest: true);
        if (_crest)
        {
            _crest!.transform.localPosition = _crestBase;
            _crest.UpdateListDisplay(isInstant: true); // back to the game's own "selected" state
        }
    }

    /// <summary>
    /// Positions like InventoryToolCrestList.ScrollToCrestRoutine/UpdateCrestPositions, and the selected/unselected
    /// look like InventoryToolCrest.TransitionDisplayState, blended from preset <paramref name="from"/> to <paramref name="to"/>.
    /// </summary>
    private void Layout(int from, int to, float scrollBlend, float lookBlend, bool includeCrest)
    {
        if (!_crest) return;
        float spacing = Get<float>(FCrestSpacing);
        float adjacent = Get<float>(FAdjacentOffset);
        float Adj(int d) => d == 1 ? adjacent : d == -1 ? -adjacent : 0f;
        float view = Mathf.Lerp(spacing * from, spacing * to, scrollBlend);

        for (int k = 0, count = Count; k < count; k++)
        {
            InventoryToolCrest? obj = k == to ? (includeCrest ? _crest : null) : _thumbs.TryGetValue(k, out var t) ? t : null;
            if (!obj) continue;
            float x = _crestBase.x + spacing * k + Mathf.Lerp(Adj(k - from), Adj(k - to), scrollBlend) - view;
            obj!.transform.localPosition = new Vector3(x, _crestBase.y, _crestBase.z);
            SetLook(obj, Mathf.Lerp(k == from ? 1f : 0f, k == to ? 1f : 0f, lookBlend));
            if (obj != _crest)
            {
                // Only the presets right next to the selected one are shown; ones further away fade out while
                // scrolling. Keeps the left edge free for the shared slots however many presets there are.
                float distance = Mathf.Abs(k - Mathf.Lerp(from, to, scrollBlend));
                var group = obj.GetComponent<NestedFadeGroupBase>();
                if (group) group.FadeTo(Mathf.Clamp01(2f - distance), 0f, null, isRealtime: true);
            }
        }
    }

    private void SetLook(InventoryToolCrest crest, float selected)
    {
        var source = _crest ? _crest! : crest;
        var defaultScale = (Vector2)FDefaultScale.GetValue(source);
        var deselectedScale = (Vector2)FDeselectedScale.GetValue(source);
        if (defaultScale == Vector2.zero) defaultScale = Vector2.one;

        float flash = 1f - selected;
        if (FCrestSprite.GetValue(crest) is NestedFadeGroupSpriteRenderer sprite && sprite)
        {
            var color = Color.Lerp(InventoryToolCrest.DeselectedColor, Color.white, selected);
            color.a = selected;
            sprite.Color = color;
        }
        if (FCrestSilhouette.GetValue(crest) is NestedFadeGroupSpriteRenderer silhouette && silhouette)
        {
            silhouette.AlphaSelf = flash;
        }
        var scale = Vector2.Lerp(deselectedScale, defaultScale, selected);
        crest.transform.localScale = new Vector3(scale.x, scale.y, 1f);
        float slotScale = Mathf.Lerp(SlotScaleOther, 1f, selected);
        foreach (var slot in crest.GetSlots())
        {
            slot.ItemFlashAmount = flash;
            slot.transform.localScale = new Vector3(slotScale, slotScale, 1f);
        }
    }

    private float FadeOutThumbs()
    {
        float time = 0f;
        foreach (var thumb in _thumbs.Values)
        {
            if (thumb) time = Mathf.Max(time, thumb.Show(value: false, isInstant: false));
        }
        return time;
    }

    private void HideThumbs(float delay)
    {
        _thumbs.Clear();
        StopHidingThumbs();
        if (!_thumbRoot) return;
        if (delay > 0f && isActiveAndEnabled) _hideThumbsRoutine = StartCoroutine(HideThumbsLater(delay));
        else DeactivateThumbs();
    }

    private void DeactivateThumbs()
    {
        // Deactivate each copy itself (not just the holder), the same way the game parks unused crests, so the
        // game's fade groups skip them.
        foreach (var thumb in _thumbPool)
        {
            if (thumb) thumb.gameObject.SetActive(false);
        }
        if (_thumbRoot) _thumbRoot!.SetActive(false);
    }

    private IEnumerator HideThumbsLater(float delay)
    {
        yield return new WaitForSecondsRealtime(delay);
        _hideThumbsRoutine = null;
        if (!Active) DeactivateThumbs();
    }

    private void StopHidingThumbs()
    {
        if (_hideThumbsRoutine == null) return;
        StopCoroutine(_hideThumbsRoutine);
        _hideThumbsRoutine = null;
    }

    // --- shared slots -----------------------------------------------------------------------
    // A copy of the game's own floating Vesticrest slots (slots + brackets), at the same place on screen as on the
    // normal tools screen.

    private void ShowShared()
    {
        _sharedSlots.Clear();
        if (!CrestPresetsPlugin.Instance.IncludeShared) return;
        var extra = FExtraSlots.GetValue(Manager) as InventoryFloatingToolSlots;
        if (!extra || !extra!.gameObject.activeSelf) return;
        var config = FFloatingConfig.GetValue(extra);
        if (config == null || Traverse.Create(config).Field("Slots").GetValue() is not Array slots) return;

        if (_sharedRoot && ReferenceEquals(config, _sharedConfig))
        {
            _sharedRoot!.SetActive(true);
            if (_sharedRoot.transform.childCount > 0) _sharedRoot.transform.GetChild(0).gameObject.SetActive(true);
        }
        else
        {
            // First time, or the game switched to another shared-slot layout (e.g. a second slot unlocked):
            // retire the old copy (hidden, never destroyed) and make a new one.
            HideShared();
            _sharedRoot = null;
            BuildShared(extra, config, slots);
            _sharedConfig = config;
        }
        if (!_sharedRoot || _sharedRoot!.transform.childCount == 0) return;

        // Same place on screen as the game's own shared slots on the tools screen.
        var copy = _sharedRoot.transform.GetChild(0);
        copy.position = extra.transform.position;

        foreach (var entry in slots)
        {
            var tr = Traverse.Create(entry);
            var original = tr.Field("SlotObject").GetValue<InventoryToolCrestSlot>();
            var id = tr.Field("Id").GetValue<string>();
            if (!original || string.IsNullOrEmpty(id)) continue;
            var twinT = FindCopy(extra.transform, copy, original.transform);
            var twin = twinT ? twinT!.GetComponent<InventoryToolCrestSlot>() : null;
            if (!twin) continue;
            twin!.SetIsVisible(false);
            twin.SlotInfo = original.SlotInfo;
            twin.SetCrestInfo(null, -1, () => default, _ => { });
            FSlotSavedEvent?.SetValue(twin, null);
            twin.ItemFlashAmount = 0f;
            _sharedSlots.Add((twin, id));
        }
        RefreshSlotDisplay(_sharedSlots.Select(p => p.Slot));
    }

    private void BuildShared(InventoryFloatingToolSlots extra, object config, Array slots)
    {
        var holder = new GameObject("CrestPresets Shared");
        holder.SetActive(false);
        holder.layer = extra.gameObject.layer;
        holder.transform.SetParent(_list.transform, worldPositionStays: false);
        holder.transform.localPosition = Vector3.zero;
        holder.transform.localRotation = Quaternion.identity;
        holder.transform.localScale = Vector3.one;

        var copy = Instantiate(extra.gameObject, holder.transform, true); // keep its world position
        copy.name = "CrestPresets Shared Slots";
        foreach (var script in copy.GetComponents<InventoryFloatingToolSlots>()) DestroyImmediate(script);

        holder.SetActive(true);
        _sharedRoot = holder;

        // Fade groups that point at a group outside the copy (e.g. the hidden tools group) would keep it invisible.
        // Only touch groups that are awake: re-parenting a sleeping one registers it without ever unregistering.
        foreach (var group in copy.GetComponentsInChildren<NestedFadeGroupBase>(true))
        {
            if (!group.isActiveAndEnabled) continue;
            var over = group.ParentOverride;
            if (over != null && over.IsEnabled && over.Value && !over.Value.transform.IsChildOf(copy.transform))
            {
                group.ParentOverride = new OverrideNestedFadeGroup();
            }
        }
    }

    private void HideShared()
    {
        _sharedSlots.Clear();
        if (!_sharedRoot) return;
        if (_sharedRoot!.transform.childCount > 0) _sharedRoot.transform.GetChild(0).gameObject.SetActive(false);
        _sharedRoot.SetActive(false);
    }

    private void HideCopies()
    {
        HideShared();
        HideThumbs(0f);
    }

    // --- prompts: clones of the game's own "select crest" prompt, stacked in rows above it -----------------
    private void EnsurePrompts()
    {
        if (_presetPrompt is { Exists: true } || !_manager) return;
        var source = FSelectCrestPrompt.GetValue(_manager) as NestedFadeGroupBase;
        if (!source) return;
        _promptSource = source;

        var srcIcon = source!.GetComponentInChildren<ActionButtonIconBase>(true);
        if (srcIcon) _srcIcon = srcIcon.GetComponent<SpriteRenderer>();
        var srcLabels = new HashSet<TMP_Text>(source.GetComponentsInChildren<ActionButtonIconBase>(true)
            .Where(i => i.label).Select(i => (TMP_Text)i.label));
        _srcText = source.GetComponentsInChildren<TMP_Text>(true).FirstOrDefault(t => !srcLabels.Contains(t));

        _presetPrompt = new PromptRow(source, "CrestPresets Prompt", PresetAction);
        _deletePrompt = new PromptRow(source, "CrestPresets Delete Prompt", DeleteAction);
        RefreshPrompt();
    }

    /// <summary>
    /// Stacks our prompts above the game's prompt, like the map screen's prompts: button icons in one column
    /// (right edges aligned), text the same distance from its icon. The game's prompt is never moved.
    /// </summary>
    private void LayoutPrompts()
    {
        if (!_promptSource || (_presetPrompt is not { Visible: true } && _deletePrompt is not { Visible: true })) return;
        float row = 0f;
        if (_srcIcon && _srcIcon!.sprite) row = _srcIcon.bounds.size.y * PromptRowFactor;
        if (row <= 0.0001f && _srcText) row = WorldTextBounds(_srcText!).size.y * 1.8f;
        if (row <= 0.0001f) row = 0.8f;

        _presetPrompt?.Place(_promptSource!.transform, _srcIcon, _srcText, row);
        _deletePrompt?.Place(_promptSource!.transform, _srcIcon, _srcText, row * 2f);
    }

    private sealed class PromptRow
    {
        private readonly GameObject _object;
        private readonly NestedFadeGroupBase? _fade;
        private readonly List<TMP_Text> _texts;
        private readonly List<MenuButtonIcon> _buttons = new();
        private readonly SpriteRenderer? _icon;

        public PromptRow(NestedFadeGroupBase source, string name, Platform.MenuActions action)
        {
            _object = Instantiate(source.gameObject, source.transform.parent);
            _object.name = name;
            _object.transform.SetSiblingIndex(source.transform.GetSiblingIndex() + 1);
            // Keep the game's prompt layout exactly as it is: ours is placed by hand.
            if (_object.transform is RectTransform)
            {
                var element = _object.GetComponent<UnityEngine.UI.LayoutElement>();
                if (!element) element = _object.AddComponent<UnityEngine.UI.LayoutElement>();
                element.ignoreLayout = true;
            }

            foreach (var localized in _object.GetComponentsInChildren<SetTextMeshProGameText>(true))
            {
                DestroyImmediate(localized);
            }
            var iconLabels = new HashSet<TMP_Text>();
            foreach (var icon in _object.GetComponentsInChildren<MenuButtonIcon>(true))
            {
                icon.menuAction = action;
                icon.RefreshButtonIcon();
                _buttons.Add(icon);
                if (!_icon) _icon = icon.GetComponent<SpriteRenderer>();
            }
            foreach (var icon in _object.GetComponentsInChildren<ActionButtonIconBase>(true))
            {
                if (icon.label) iconLabels.Add(icon.label);
            }
            _texts = _object.GetComponentsInChildren<TMP_Text>(true).Where(t => !iconLabels.Contains(t)).ToList();
            _fade = _object.GetComponent<NestedFadeGroupBase>();
            if (_buttons.Count == 0) CrestPresetsPlugin.Log.LogWarning("Prompt clone has no MenuButtonIcon; button glyph may be wrong.");
        }

        public bool Exists => _object;
        public bool Visible => _object && _object.activeSelf;

        public void Hide()
        {
            if (_object) _object.SetActive(false);
        }

        public void Show(bool show, Platform.MenuActions action, string text)
        {
            if (!_object) return;
            _object.SetActive(show);
            if (!show) return;
            foreach (var button in _buttons)
            {
                // Follow the "Preset button" setting if it was changed while the game runs.
                if (!button || button.menuAction == action) continue;
                button.menuAction = action;
                button.RefreshButtonIcon();
            }
            foreach (var t in _texts)
            {
                if (!t || t.text == text) continue;
                t.text = text;
                t.ForceMeshUpdate();
            }
            if (_fade) _fade!.AlphaSelf = 1f;
        }

        public void Place(Transform source, SpriteRenderer? srcIcon, TMP_Text? srcText, float height)
        {
            if (!Visible) return;
            var me = _object.transform;
            me.position = source.position + Vector3.up * height;
            if (!srcIcon || !_icon || !srcIcon!.sprite || !_icon!.sprite) return;

            float dx = srcIcon.bounds.max.x - _icon.bounds.max.x;
            if (Mathf.Abs(dx) > 0.0001f) me.position += Vector3.right * dx;

            var srcTextBounds = srcText ? WorldTextBounds(srcText!) : default;
            if (srcTextBounds.size.x <= 0f) return;
            float gap = srcIcon.bounds.min.x - srcTextBounds.max.x;
            foreach (var t in _texts)
            {
                if (!t || _icon.transform.IsChildOf(t.transform)) continue;
                var b = WorldTextBounds(t);
                if (b.size.x <= 0f) continue;
                float d = _icon.bounds.min.x - gap - b.max.x;
                if (Mathf.Abs(d) > 0.0005f) t.transform.position += Vector3.right * d;
            }
        }
    }

    private static Bounds WorldTextBounds(TMP_Text t)
    {
        var local = t.textBounds;
        if (local.size == Vector3.zero) return new Bounds(t.transform.position, Vector3.zero);
        var min = t.transform.TransformPoint(local.min);
        var max = t.transform.TransformPoint(local.max);
        var b = new Bounds(min, Vector3.zero);
        b.Encapsulate(max);
        return b;
    }

    // --- one-time layout log, to help fix positions from a single test run ---------------
    private void LogLayoutOnce()
    {
        if (_loggedLayout) return;
        _loggedLayout = true;
        try
        {
            var sb = new StringBuilder("Layout info (for tuning positions):\n");
            void Line(string label, Transform? t)
            {
                if (!t) { sb.AppendLine($"  {label}: <none>"); return; }
                sb.AppendLine($"  {label}: world {t!.position} local {t.localPosition} lossyScale {t.lossyScale} path {Path(t)}");
            }
            Line("crest list", _list.transform);
            Line("crest", _crest ? _crest!.transform : null);
            foreach (var kv in _thumbs) Line($"thumb {kv.Key + 1}", kv.Value ? kv.Value.transform : null);
            var extra = FExtraSlots.GetValue(Manager) as InventoryFloatingToolSlots;
            Line("shared slots (game)", extra ? extra!.transform : null);
            Line("shared slots (copy)", _sharedRoot && _sharedRoot!.transform.childCount > 0 ? _sharedRoot.transform.GetChild(0) : null);
            var desc = Get<TextMeshPro>(FDescription);
            Line("description", desc ? desc.transform : null);
            Line("select prompt", _promptSource ? _promptSource!.transform : null);
            if (_promptSource)
            {
                for (var p = _promptSource!.transform.parent; p; p = p.parent)
                {
                    var comps = string.Join(",", p.GetComponents<Component>().Select(c => c ? c.GetType().Name : "?"));
                    sb.AppendLine($"    parent {p.name} [{comps}] local {p.localPosition}");
                    if (p == Manager.transform) break;
                }
            }
            CrestPresetsPlugin.Log.LogInfo(sb.ToString());
        }
        catch (Exception e)
        {
            CrestPresetsPlugin.Log.LogWarning($"Layout info failed: {e.Message}");
        }
    }

    private static string Path(Transform t)
    {
        var parts = new List<string>();
        for (var p = t; p && parts.Count < 8; p = p.parent) parts.Add(p.name);
        parts.Reverse();
        return string.Join("/", parts);
    }
}
