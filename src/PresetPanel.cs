using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using GlobalEnums;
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

    // A preset that has been picked up floats slightly (local units; the crests are 4.5 apart) and its neighbours
    // darken, like slots that don't matter while the game has a tool picked up (InventoryToolCrestSlot: 0.3).
    // It keeps its size: any larger and it runs into the arrows and the title.
    private const float LiftHeight = 0.12f;
    private const float LiftTime = 0.12f;
    private const float CarryNeighbourAlpha = 0.3f;
    private const float GlowAlpha = 0.35f; // soft light behind it
    private const float GlowScale = 1f / 0.35f; // the game's glow pictures are drawn at 35% of the size of their crest
    private const float BeastGlowScale = GlowScale * 1.25f; // spread out behind the claws, looks better on this one
    private const string BeastCrest = "Warrior";
    // On these crests the glow picture is not drawn in the same place as the crest: what moves it there, in the crest's units.
    private static readonly Dictionary<string, Vector3> GlowShift = new()
    {
        ["Spell"] = new Vector3(0.09f, -0.06f),
        ["Wanderer"] = new Vector3(0.02f, -0.06f),
    };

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
    private static readonly FieldInfo FCrestGlow = AccessTools.Field(CrestType, "crestGlowSprite");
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
    private static readonly FieldInfo FEquipAudio = AccessTools.Field(typeof(InventoryItemToolTween), "placeSound");

    private static readonly Type SlotType = typeof(InventoryToolCrestSlot);
    private static readonly MethodInfo MSlotPlayAnim = AccessTools.Method(SlotType, "PlayAnim");
    private static readonly FieldInfo FSlotEquipAnim = AccessTools.Field(SlotType, "_equipAnim");
    private static readonly FieldInfo FSlotSavedEvent = AccessTools.Field(SlotType, "OnSetEquipSaved");
    private static readonly MethodInfo MSlotUpdateDisplay = AccessTools.Method(SlotType, "UpdateSlotDisplay");
    private static readonly FieldInfo FSlotLastUpdate = AccessTools.Field(SlotType, "lastUpdate");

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

    // moving a preset: picked up, carried left/right, put down
    private bool _carrying;
    private bool _verticalHeld;
    private float _lift; // 0 = in the row, 1 = floating above it
    private int _carryFrom, _carryActive;
    private List<LoadoutSnapshot?> _carryOrder = new(); // order before it was picked up, for cancel
    private SpriteRenderer? _glow;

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
    private PromptRow? _presetPrompt, _deletePrompt, _movePrompt;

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
    private int LastIndex => (_carrying ? Set.Presets.Count : Count) - 1; // the empty last page stays last
    private bool CanPickUp => Set.Presets.Count > 1 && Set.Get(_index) != null;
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

        bool verticalPressed = CheckVerticalPress(actions);
        if (_carrying)
        {
            if (pressed == Platform.MenuActions.Cancel) PutDown(keep: false);
            else if (pressed == Platform.MenuActions.Submit || verticalPressed) PutDown(keep: true);
            return true;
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
            if (hold != HoldAction.None)
            {
                StopFeedback();
                SettleLift();
            }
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
        else if (verticalPressed && actions.Up.Value > actions.Down.Value && CanPickUp)
        {
            PickUp();
        }
        return true;
    }

    /// <summary>
    /// True once per deliberate press of up or down. A stick pushed sideways is never perfectly level, and that must
    /// not pick up or put down a preset.
    /// </summary>
    private bool CheckVerticalPress(HeroActions actions)
    {
        float vertical = Mathf.Max(actions.Up.Value, actions.Down.Value);
        float sideways = Mathf.Max(actions.Left.Value, actions.Right.Value);
        if (vertical < 0.4f) _verticalHeld = false;
        if (_verticalHeld || vertical < 0.6f || sideways > 0.4f) return false;
        _verticalHeld = true;
        return true;
    }

    // --- called from the SwitchSelectedCrest prefix ----------------------------------------
    public void Move(int direction)
    {
        if (!Active || direction == 0) return;
        try
        {
            int from = _index;
            int to = Mathf.Clamp(_index + Math.Sign(direction), 0, LastIndex);
            if (to == from) return; // same as the game at the end of the crest list
            CancelHold(); // never save or delete a preset other than the one the button was pressed on
            _waitRelease = true;
            StopFeedback();
            FinishSlide();
            if (_carrying) Set.Move(from, to);
            else SettleLift();
            _index = to;

            // The thumbnail that showed the new preset now shows the one we are leaving. While carrying a preset it
            // keeps its content: the two change places.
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
            if (_carrying) UpdateInfo();
            else ShowSelectedPreset(animate: false);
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
        if (_presetPrompt == null || _deletePrompt == null || _movePrompt == null || !_manager) return;
        bool show = _manager!.EquipState == InventoryItemToolManager.EquipStates.SwitchCrest &&
                    _promptSource && _promptSource!.gameObject.activeSelf;
        _presetPrompt.Show(show && !_carrying, Active ? Text.HoldToSave : Text.Presets, PresetAction);
        _deletePrompt.Show(show && Active && !_carrying && Set.CanRemove(_index), Text.HoldToDelete, DeleteAction);
        _movePrompt.Show(show && Active && (_carrying || CanPickUp), _carrying ? Text.PutDown : Text.PickUp);
        LayoutPrompts();
    }

    private void LateUpdate()
    {
        try
        {
            AnimateLift();
            UpdateGlow();
            LayoutPrompts();
        }
        catch (Exception e)
        {
            CrestPresetsPlugin.Log.LogError($"Preset layout error: {e}");
            _presetPrompt?.Hide();
            _deletePrompt?.Hide();
            _movePrompt?.Hide();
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
        _carrying = false;
        _verticalHeld = true; // up has to be released first if it is already held
        _lift = 0f;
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
        if (_carrying)
        {
            RestoreCarryOrder(); // closed while carrying: as if it had not been picked up
            _carrying = false;
        }
        SettleLift();
        Active = false;
        SetSlotFlash(0f);
        HideShared();
        if (_crest)
        {
            _crest!.GetEquippedForSlots(); // back to the crest's real loadout
            if (_crest.gameObject.activeInHierarchy) RefreshSlotDisplay(_crest.GetSlots()); // otherwise the game does it on opening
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
        catch { Active = _carrying = false; }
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
        SettleLift();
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
        PlayToolSound(FUnequipAudio);
        _feedbackRoutine = StartCoroutine(NextPresetAppears());
    }

    private void CancelHold()
    {
        if (_hold == HoldAction.Save) SetSlotFlash(0f);
        else if (_hold == HoldAction.Delete) RestoreSelectedLook();
        _hold = HoldAction.None;
        _holdTime = 0f;
    }

    // --- moving a preset ----------------------------------------------------------------------
    // Works like picking up a tool on the tools screen: the preset floats in the middle while the row slides
    // underneath, and takes the place it is put down on.

    private void PickUp()
    {
        StopFeedback();
        FinishSlide();
        var set = Set;
        _carryFrom = _index;
        _carryActive = set.ActiveIndex;
        _carryOrder = set.Presets.ToList();
        _carrying = true;
        PlayToolSound(FUnequipAudio);
        UpdateInfo();
    }

    private void PutDown(bool keep)
    {
        FinishSlide();
        bool moved = _index != _carryFrom;
        if (moved && !keep) RestoreCarryOrder();
        _carrying = false;
        _waitRelease = true;
        if (moved && keep)
        {
            CrestPresetsPlugin.Log.LogInfo($"Moved preset {_carryFrom + 1} to {_index + 1} on {_crestId}");
            CrestPresetsPlugin.Instance.WritePresetsNow();
        }
        else if (moved)
        {
            RefreshThumbs();
        }
        PlayToolSound(FEquipAudio);
        UpdateInfo();
    }

    private void RestoreCarryOrder()
    {
        var set = Set;
        set.Presets = _carryOrder.ToList();
        set.ActiveIndex = _carryActive;
        _index = _carryFrom;
    }

    private void AnimateLift()
    {
        float target = _carrying ? 1f : 0f;
        if (!Active || _lift == target) return;
        _lift = Mathf.MoveTowards(_lift, target, Time.unscaledDeltaTime / LiftTime);
        ApplyLift();
    }

    /// <summary>Puts the crest back into the row at once, before something else moves it.</summary>
    private void SettleLift()
    {
        if (_lift == 0f) return;
        _lift = 0f;
        ApplyLift();
        UpdateGlow();
    }

    private void ApplyLift()
    {
        if (!_crest) return;
        _crest!.transform.localPosition = _crestBase + Vector3.up * (LiftHeight * Mathf.SmoothStep(0f, 1f, _lift));
        if (_slideRoutine == null) LayoutCarried(_index, _index, 1f); // while sliding, the slide does it
    }

    /// <summary>
    /// The picture the game flashes when a crest is equipped, shown faintly behind the carried preset. It has its own
    /// renderer because the game's one belongs to the equip animation.
    /// </summary>
    private void UpdateGlow()
    {
        var picture = _crest && _crest!.CrestData ? _crest.CrestData.CrestGlow : null;
        if (_lift <= 0f || !picture || FCrestSprite.GetValue(_crest) is not NestedFadeGroupSpriteRenderer crestSprite || !crestSprite)
        {
            if (_glow && _glow!.gameObject.activeSelf) _glow.gameObject.SetActive(false);
            return;
        }
        var parent = _crest!.transform.parent;
        if (!_glow)
        {
            var holder = new GameObject("CrestPresets Glow") { layer = _crest.gameObject.layer };
            holder.transform.SetParent(parent, worldPositionStays: false);
            _glow = holder.AddComponent<SpriteRenderer>();
        }
        if (_glow!.sprite != picture || !_glow.gameObject.activeSelf)
        {
            _glow.sprite = picture;
            var gameGlow = FCrestGlow?.GetValue(_crest) as SpriteRenderer;
            if (gameGlow) _glow.sharedMaterial = gameGlow!.sharedMaterial;
            var front = crestSprite.GetComponent<SpriteRenderer>();
            _glow.sortingLayerID = front.sortingLayerID;
            _glow.sortingOrder = front.sortingOrder;
            _glow.gameObject.SetActive(true);
        }

        var crest = crestSprite.transform;
        var (crestScale, parentScale) = (crest.lossyScale, parent.lossyScale);
        float fit = _crestId == BeastCrest ? BeastGlowScale : GlowScale;
        GlowShift.TryGetValue(_crestId, out var shift); // zero for the others
        _glow.transform.SetPositionAndRotation(
            crest.position + crest.TransformVector(shift) + Vector3.forward * 0.01f, crest.rotation); // just behind the crest
        _glow.transform.localScale = new Vector3(
            parentScale.x != 0f ? crestScale.x / parentScale.x * fit : fit,
            parentScale.y != 0f ? crestScale.y / parentScale.y * fit : fit, 1f);

        // The crest's alpha includes every fade of the pane around it, so the light leaves together with the inventory.
        _glow.color = new Color(1f, 1f, 1f, GlowAlpha * Mathf.SmoothStep(0f, 1f, _lift) * crestSprite.Color.a);
    }

    // --- display ----------------------------------------------------------------------------
    private void ShowSelectedPreset(bool animate, string? notice = null)
    {
        if (!_crest) return;
        var snap = Set.Get(_index);
        FillSlots(_crest!, snap, animate);
        FillShared(snap, animate);
        RefreshSlotDisplay(_crest!.GetSlots());
        RefreshSlotDisplay(_sharedSlots.Select(p => p.Slot));
        UpdateInfo(notice);
    }

    /// <summary>Everything around the crest: arrows, name, description, prompts.</summary>
    private void UpdateInfo(string? notice = null)
    {
        UpdateArrows();
        UpdateTexts(Set.Get(_index), notice ?? (_carrying ? Text.Carrying : null));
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

    /// <summary>
    /// SetEquipped only changes a slot's icon. The rest that depends on the tool (how many are left, poison tint) and
    /// the colour of the slot type are set in the game's UpdateSlotDisplay. Call this once all slots are filled.
    /// </summary>
    private static void RefreshSlotDisplay(IEnumerable<InventoryToolCrestSlot> slots)
    {
        if (MSlotUpdateDisplay == null) return;
        foreach (var slot in slots)
        {
            if (!slot) continue;
            FSlotLastUpdate?.SetValue(slot, -1); // it skips a second call in the same frame, but the tool may have changed since
            MSlotUpdateDisplay.Invoke(slot, new object[] { true });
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
        if (right) right.FadeTo(_index < LastIndex ? 1 : 0, fade, null, isRealtime: true);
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

    /// <summary>The game's sounds of a tool leaving its slot or being put into one.</summary>
    private void PlayToolSound(FieldInfo? sound)
    {
        var tween = FToolTween?.GetValue(Manager) as InventoryItemToolTween;
        if (!tween || sound == null) return;
        var audio = (AudioEvent)sound.GetValue(tween);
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
        RefreshSlotDisplay(thumb.GetSlots());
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
            if (_carrying) LayoutCarried(from, to, Mathf.Clamp01(t / scroll));
            else Layout(from, to, Mathf.Clamp01(t / scroll), Mathf.Clamp01(t / look), includeCrest: true);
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
        if (_carrying)
        {
            LayoutCarried(_slideTo, _slideTo, 1f); // the crest itself keeps floating
            return;
        }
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
        float view = Mathf.Lerp(spacing * from, spacing * to, scrollBlend);

        for (int k = 0, count = Count; k < count; k++)
        {
            InventoryToolCrest? obj = k == to ? (includeCrest ? _crest : null) : _thumbs.TryGetValue(k, out var t) ? t : null;
            if (!obj) continue;
            float x = _crestBase.x + spacing * k + Mathf.Lerp(AdjacentOffset(k - from), AdjacentOffset(k - to), scrollBlend) - view;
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

    /// <summary>
    /// The row while a preset is carried from <paramref name="from"/> to <paramref name="to"/>: the carried one stays
    /// in the middle, the neighbour it changes places with passes underneath, the others move up by one.
    /// </summary>
    private void LayoutCarried(int from, int to, float blend)
    {
        float spacing = Get<float>(FCrestSpacing);
        float light = Mathf.Lerp(1f, CarryNeighbourAlpha, _lift);
        foreach (var kv in _thumbs)
        {
            if (!kv.Value) continue;
            int before = (kv.Key == from ? to : kv.Key) - from; // places away from the middle
            int after = kv.Key - to;
            float place = Mathf.Lerp(before, after, blend);
            float x = _crestBase.x + spacing * place + Mathf.Lerp(AdjacentOffset(before), AdjacentOffset(after), blend);
            kv.Value.transform.localPosition = new Vector3(x, _crestBase.y, _crestBase.z);
            SetLook(kv.Value, 0f);
            // Same fading as in Layout, and out of sight while passing under the carried crest.
            float distance = Mathf.Abs(place);
            var group = kv.Value.GetComponent<NestedFadeGroupBase>();
            if (group) group.FadeTo(Mathf.Clamp01(2f - distance) * Mathf.Clamp01(distance) * light, 0f, null, isRealtime: true);
        }
    }

    /// <summary>The game moves the crests directly next to the selected one a bit further out.</summary>
    private float AdjacentOffset(int places)
    {
        float offset = Get<float>(FAdjacentOffset);
        return places == 1 ? offset : places == -1 ? -offset : 0f;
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

        _presetPrompt = new PromptRow(source, "CrestPresets Prompt");
        _deletePrompt = new PromptRow(source, "CrestPresets Delete Prompt");
        _movePrompt = new PromptRow(source, "CrestPresets Move Prompt", HeroActionButton.UP);
        RefreshPrompt();
    }

    /// <summary>
    /// Stacks our prompts above the game's prompt, like the map screen's prompts: button icons in one column
    /// (right edges aligned), text the same distance from its icon. The game's prompt is never moved.
    /// </summary>
    private void LayoutPrompts()
    {
        if (!_promptSource) return;
        var visible = new[] { _presetPrompt, _deletePrompt, _movePrompt }.Where(p => p is { Visible: true }).ToList();
        if (visible.Count == 0) return;
        float row = 0f;
        if (_srcIcon && _srcIcon!.sprite) row = _srcIcon.bounds.size.y * PromptRowFactor;
        if (row <= 0.0001f && _srcText) row = WorldTextBounds(_srcText!).size.y * 1.8f;
        if (row <= 0.0001f) row = 0.8f;

        for (int i = 0; i < visible.Count; i++)
        {
            visible[i]!.Place(_promptSource!.transform, _srcIcon, _srcText, row * (i + 1));
        }
    }

    private sealed class PromptRow
    {
        private readonly GameObject _object;
        private readonly NestedFadeGroupBase? _fade;
        private readonly List<TMP_Text> _texts;
        private readonly List<MenuButtonIcon> _buttons = new();
        private readonly SpriteRenderer? _icon;

        /// <param name="button">For a button that is not one of the four menu actions; those are set in Show.</param>
        public PromptRow(NestedFadeGroupBase source, string name, HeroActionButton? button = null)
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
                if (!_icon) _icon = icon.GetComponent<SpriteRenderer>();
                if (button.HasValue) ReplaceIcon(icon, button.Value);
                else _buttons.Add(icon);
            }
            foreach (var icon in _object.GetComponentsInChildren<ActionButtonIconBase>(true))
            {
                if (icon.label) iconLabels.Add(icon.label);
            }
            _texts = _object.GetComponentsInChildren<TMP_Text>(true).Where(t => !iconLabels.Contains(t)).ToList();
            _fade = _object.GetComponent<NestedFadeGroupBase>();
            if (!_icon) CrestPresetsPlugin.Log.LogWarning("Prompt clone has no MenuButtonIcon; button glyph may be wrong.");
        }

        /// <summary>MenuButtonIcon only knows the menu actions; ActionButtonIcon is the game's version for any button.</summary>
        private static void ReplaceIcon(MenuButtonIcon old, HeroActionButton button)
        {
            var owner = old.gameObject;
            var (label, container, live) = (old.label, old.textContainer, old.liveUpdate);
            DestroyImmediate(old);
            var icon = owner.AddComponent<ActionButtonIcon>();
            (icon.label, icon.textContainer, icon.liveUpdate) = (label, container, live);
            icon.SetAction(button);
        }

        public bool Exists => _object;
        public bool Visible => _object && _object.activeSelf;

        public void Hide()
        {
            if (_object) _object.SetActive(false);
        }

        public void Show(bool show, string text, Platform.MenuActions action = Platform.MenuActions.None)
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
            void Picture(string label, Sprite? sprite) => sb.AppendLine(sprite
                ? $"  {label}: {sprite!.rect.size} px, {sprite.pixelsPerUnit} per unit, pivot {sprite.pivot}, bounds {sprite.bounds}"
                : $"  {label}: <none>");
            void Renderer(string label, SpriteRenderer? r)
            {
                Line(label, r ? r!.transform : null);
                if (r) sb.AppendLine($"    colour {r!.color} layer {r.sortingLayerName} order {r.sortingOrder} material {r.sharedMaterial?.name} shader {r.sharedMaterial?.shader?.name}");
            }
            if (_crest && _crest!.CrestData)
            {
                Picture("crest picture", _crest.CrestData.CrestSprite);
                Picture("glow picture", _crest.CrestData.CrestGlow);
                Renderer("crest renderer", (FCrestSprite.GetValue(_crest) as Component)?.GetComponent<SpriteRenderer>());
                Renderer("glow renderer (game)", FCrestGlow?.GetValue(_crest) as SpriteRenderer);
            }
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
