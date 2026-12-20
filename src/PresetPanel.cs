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
    private const float HoldToSaveSeconds = 0.9f;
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

    private static readonly Type SlotType = typeof(InventoryToolCrestSlot);
    private static readonly MethodInfo MSlotPlayAnim = AccessTools.Method(SlotType, "PlayAnim");
    private static readonly FieldInfo FSlotEquipAnim = AccessTools.Field(SlotType, "_equipAnim");
    private static readonly FieldInfo FSlotSavedEvent = AccessTools.Field(SlotType, "OnSetEquipSaved");
    private static readonly MethodInfo MSlotUpdateDisplay = AccessTools.Method(SlotType, "UpdateSlotDisplay");

    private static readonly FieldInfo FFloatingConfig = AccessTools.Field(typeof(InventoryFloatingToolSlots), "currentConfig");
    private static readonly MethodInfo MFloatingEvaluate = AccessTools.Method(typeof(InventoryFloatingToolSlots), "Evaluate");

    private static bool _loggedLayout;

    // --- state ------------------------------------------------------------------------------
    private InventoryToolCrestList _list = null!;
    private InventoryItemToolManager? _manager;
    private InventoryToolCrest? _crest;
    private string _crestId = string.Empty;
    private int _index;
    private bool _waitRelease;
    private float _holdTime;
    private Coroutine? _flashRoutine;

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

    // prompt
    private GameObject? _prompt;
    private NestedFadeGroupBase? _promptSource;
    private List<TMP_Text> _promptTexts = new();
    private SpriteRenderer? _srcIcon, _myIcon;
    private readonly List<MenuButtonIcon> _myButtons = new();
    private TMP_Text? _srcText;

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
    private static int Count => CrestPresetSet.SlotCount;
    private static Platform.MenuActions PresetAction => CrestPresetsPlugin.Instance.PresetAction;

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
            if (pressed == PresetAction && _list.CurrentCrest && !_list.CurrentCrest.IsHidden &&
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
            if (held != PresetAction) _waitRelease = false;
        }
        else if (held == PresetAction)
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
            int from = _index;
            int to = Mathf.Clamp(_index + Math.Sign(direction), 0, Count - 1);
            if (to == from) return; // same as the game at the end of the crest list
            FinishSlide();
            _index = to;

            // The thumbnail that showed the new preset now shows the one we are leaving.
            if (_thumbs.TryGetValue(to, out var thumb))
            {
                _thumbs.Remove(to);
                _thumbs[from] = thumb;
                if (thumb) FillSlots(thumb, Set.Presets[from], animate: false);
            }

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
        if (!_prompt || !_manager) return;
        bool show = _manager!.EquipState == InventoryItemToolManager.EquipStates.SwitchCrest &&
                    _promptSource && _promptSource!.gameObject.activeSelf;
        _prompt!.SetActive(show);
        if (show)
        {
            foreach (var icon in _myButtons)
            {
                // Follow the "Preset button" setting if it was changed while the game runs.
                if (!icon || icon.menuAction == PresetAction) continue;
                icon.menuAction = PresetAction;
                icon.RefreshButtonIcon();
            }
            SetPromptText(Active ? Text.HoldToSave : Text.Presets);
            LayoutPrompt();
        }
    }

    private void LateUpdate()
    {
        try
        {
            if (_prompt && _prompt!.activeSelf) LayoutPrompt();
        }
        catch (Exception e)
        {
            CrestPresetsPlugin.Log.LogError($"Preset prompt layout error: {e}");
            if (_prompt) _prompt!.SetActive(false);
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
        RefreshPrompt();
    }

    private void Exit(bool silent)
    {
        if (!Active) return;
        Active = false;
        _holdTime = 0f;
        FinishSlide();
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
        FillSlots(_crest!, snap, animate);
        FillShared(snap, animate);
        UpdateArrows();
        UpdateTexts(snap);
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

    private void UpdateTexts(LoadoutSnapshot? snap)
    {
        foreach (var t in Get<TextMeshPro[]>(FNameDisplays) ?? Array.Empty<TextMeshPro>())
        {
            if (t) t.text = Text.PresetLabel(_index);
        }
        var desc = Get<TextMeshPro>(FDescription);
        if (desc) desc.text = Text.Summary(snap, Set.ActiveIndex == _index);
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

    // --- neighbouring presets ---------------------------------------------------------------
    // The game shows the crests next to the selected one smaller and as silhouettes, and slides the row when
    // you scroll. We do the same with copies of the selected crest, one per other preset.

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
        foreach (var unused in _thumbPool)
        {
            if (unused) unused.gameObject.SetActive(false);
        }
        int next = 0;
        for (int k = 0; k < Count; k++)
        {
            if (k == _index || next >= _thumbPool.Count) continue;
            var thumb = _thumbPool[next++];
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
            FillSlots(thumb, Set.Presets[k], animate: false);
            RefreshSlotDisplay(thumb.GetSlots()); // slot colours by type, like the game's own crests
            thumb.UpdateListDisplay(isInstant: true); // the game's own "not selected" look
            _thumbs[k] = thumb;
        }
        Layout(_index, _index, 1f, 1f, includeCrest: false);
        foreach (var kv in _thumbs)
        {
            // Fade the visible neighbours in, like the game's neighbouring crests when crest mode opens.
            if (Math.Abs(kv.Key - _index) > 1 || !kv.Value) continue;
            kv.Value.Show(value: false, isInstant: true);
            kv.Value.Show(value: true, isInstant: false);
        }
    }

    private void EnsureThumbPool(InventoryToolCrest crest)
    {
        _thumbPool.RemoveAll(t => !t);
        if (_thumbRoot && _thumbPool.Count >= Count - 1) return;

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
        while (_thumbPool.Count < Count - 1) _thumbPool.Add(CopyCrest(crest, _thumbRoot.transform));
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

        for (int k = 0; k < Count; k++)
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

    // --- prompt: a clone of the game's own "select crest" prompt, one row above it, re-bound to the Extra action
    private void EnsurePrompt()
    {
        if (_prompt || !_manager) return;
        var source = FSelectCrestPrompt.GetValue(_manager) as NestedFadeGroupBase;
        if (!source) return;
        _promptSource = source;

        _prompt = Instantiate(source!.gameObject, source.transform.parent);
        _prompt.name = "CrestPresets Prompt";
        _prompt.transform.SetSiblingIndex(source.transform.GetSiblingIndex() + 1);
        // Keep the game's prompt layout exactly as it is: ours is placed by hand.
        if (_prompt.transform is RectTransform)
        {
            var element = _prompt.GetComponent<UnityEngine.UI.LayoutElement>() ?? _prompt.AddComponent<UnityEngine.UI.LayoutElement>();
            element.ignoreLayout = true;
        }

        foreach (var localized in _prompt.GetComponentsInChildren<SetTextMeshProGameText>(true))
        {
            DestroyImmediate(localized);
        }
        var iconLabels = new HashSet<TMP_Text>();
        int icons = 0;
        foreach (var icon in _prompt.GetComponentsInChildren<MenuButtonIcon>(true))
        {
            icon.menuAction = PresetAction;
            icon.RefreshButtonIcon();
            _myButtons.Add(icon);
            if (icon.label) iconLabels.Add(icon.label);
            if (!_myIcon) _myIcon = icon.GetComponent<SpriteRenderer>();
            icons++;
        }
        foreach (var icon in _prompt.GetComponentsInChildren<ActionButtonIconBase>(true))
        {
            if (icon.label) iconLabels.Add(icon.label);
        }
        _promptTexts = _prompt.GetComponentsInChildren<TMP_Text>(true).Where(t => !iconLabels.Contains(t)).ToList();

        var srcIcon = source.GetComponentInChildren<ActionButtonIconBase>(true);
        if (srcIcon) _srcIcon = srcIcon.GetComponent<SpriteRenderer>();
        var srcLabels = new HashSet<TMP_Text>(source.GetComponentsInChildren<ActionButtonIconBase>(true)
            .Where(i => i.label).Select(i => (TMP_Text)i.label));
        _srcText = source.GetComponentsInChildren<TMP_Text>(true).FirstOrDefault(t => !srcLabels.Contains(t));

        var fade = _prompt.GetComponent<NestedFadeGroupBase>();
        if (fade) fade.AlphaSelf = 1f;
        if (icons == 0) CrestPresetsPlugin.Log.LogWarning("Prompt clone has no MenuButtonIcon; button glyph may be wrong.");
        RefreshPrompt();
    }

    private void SetPromptText(string text)
    {
        foreach (var t in _promptTexts)
        {
            if (!t || t.text == text) continue;
            t.text = text;
            t.ForceMeshUpdate();
        }
        var fade = _prompt ? _prompt!.GetComponent<NestedFadeGroupBase>() : null;
        if (fade) fade!.AlphaSelf = 1f;
    }

    /// <summary>
    /// Stacks our prompt one row above the game's prompt, like the map screen's prompts: button icons in one
    /// column (right edges aligned), text the same distance from its icon. The game's prompt is never moved.
    /// </summary>
    private void LayoutPrompt()
    {
        if (!_prompt || !_promptSource) return;
        var src = _promptSource!.transform;
        var me = _prompt!.transform;

        float row = 0f;
        if (_srcIcon && _srcIcon!.sprite) row = _srcIcon.bounds.size.y * PromptRowFactor;
        if (row <= 0.0001f && _srcText) row = WorldTextBounds(_srcText!).size.y * 1.8f;
        if (row <= 0.0001f) row = 0.8f;

        me.position = src.position + Vector3.up * row;

        if (_srcIcon && _myIcon && _srcIcon!.sprite && _myIcon!.sprite)
        {
            float dx = _srcIcon.bounds.max.x - _myIcon.bounds.max.x;
            if (Mathf.Abs(dx) > 0.0001f) me.position += Vector3.right * dx;

            var srcTextBounds = _srcText ? WorldTextBounds(_srcText!) : default;
            if (_srcText && srcTextBounds.size.x > 0f && _promptTexts.Count > 0)
            {
                float srcGap = _srcIcon.bounds.min.x - srcTextBounds.max.x;
                foreach (var t in _promptTexts)
                {
                    if (!t || _myIcon.transform.IsChildOf(t.transform)) continue;
                    var b = WorldTextBounds(t);
                    if (b.size.x <= 0f) continue;
                    float d = (_myIcon.bounds.min.x - srcGap) - b.max.x;
                    if (Mathf.Abs(d) > 0.0005f) t.transform.position += Vector3.right * d;
                }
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
