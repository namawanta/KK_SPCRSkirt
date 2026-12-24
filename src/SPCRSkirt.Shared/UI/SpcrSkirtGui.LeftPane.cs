using System;
using System.Collections.Generic;
using System.Globalization;
using SPCRSkirt.Config;
using SPCRSkirt.Core;
using SPCRSkirt.Localization;
using UnityEngine;

namespace SPCRSkirt.UI
{
    /// <summary>
    /// <c>SpcrSkirtGui</c> のメインウィンドウ左側（スロット一覧）を描画する部分。
    /// グループの選択、プリセットの読み込み、スロットの所属グループと最大深さの変更を扱う。
    /// </summary>
    public partial class SpcrSkirtGui
    {
        /// <summary>左ペイン全体を描画する。上部に Edit / Assign タブ、下部に Colliders / Grab ウィンドウを開くボタンを置く。</summary>
        private void DrawLeftPane(SpcrSkirtCharaController target, SPCRSkirtConfig cfg, string selectedSlotLabel)
        {
            var slots = target.DetectedSkirtSlots;
            int unassignedCount = CountUnassignedSlots(cfg, slots);

            GUILayout.BeginVertical(GUILayout.Width(LeftPaneWidth), GUILayout.ExpandHeight(true));

            // 上部の 2 タブ切り替え: Edit | Assign (N)
            GUILayout.BeginHorizontal(_theme.TabContainerStyle);
            if (GUILayout.Button(Loc.T("tabs.edit", "Edit"), _leftTab == LeftTab.Edit ? _theme.TabActiveStyle : _theme.TabInactiveStyle))
            {
                _leftTab = LeftTab.Edit;
                _dropdown.Close();
            }
            if (GUILayout.Button(Loc.F("tabs.assign", "Assign ({0})", unassignedCount), _leftTab == LeftTab.Assign ? _theme.TabActiveStyle : _theme.TabInactiveStyle))
            {
                _leftTab = LeftTab.Assign;
                _dropdown.Close();
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(4f);

            if (_leftTab == LeftTab.Edit)
            {
                DrawLeftEditPanel(target, cfg, slots, selectedSlotLabel);
            }
            else
            {
                DrawLeftAssignPanel(target, cfg, slots);
            }

            GUILayout.Space(4f);

            // 下部に固定した 2 列のサブウィンドウ起動ボタン: Colliders | Grab
            GUILayout.BeginHorizontal();
            var colBtnStyle = _showCollidersWindow ? _theme.LauncherActiveStyle : _theme.ButtonStyle;
            if (GUILayout.Button(Loc.T("subwin.colliders", "Colliders"), colBtnStyle, GUILayout.ExpandWidth(true), GUILayout.Height(28f)))
            {
                ToggleCollidersWindow();
            }
            GUILayout.Space(4f);
            var grabBtnStyle = _showGrabWindow ? _theme.LauncherActiveStyle : _theme.ButtonStyle;
            if (GUILayout.Button(Loc.T("subwin.grab", "Grab"), grabBtnStyle, GUILayout.ExpandWidth(true), GUILayout.Height(28f)))
            {
                ToggleGrabWindow();
            }
            GUILayout.EndHorizontal();

            GUILayout.EndVertical();
        }

        /// <summary>Edit タブを描画する。グループの選択、グループへのプリセット適用、所属スロットの一覧を表示する。</summary>
        private void DrawLeftEditPanel(
            SpcrSkirtCharaController target,
            SPCRSkirtConfig cfg,
            IList<SkirtSlotInfo> slots,
            string selectedSlotLabel)
        {
            const float innerWidth = LeftPaneWidth - 20f;

            GUILayout.BeginVertical(_theme.CardStyle, GUILayout.ExpandHeight(true));

            // 1. 見出し行: Slots と編集中バッジ
            GUILayout.BeginHorizontal();
            GUILayout.Label(Loc.T("left.slots", "Slots"), _theme.SectionTitleStyle, GUILayout.ExpandWidth(false));
            GUILayout.FlexibleSpace();
            GUILayout.Label(Loc.F("left.editing", "Editing: {0}", selectedSlotLabel), _theme.BadgeStyle, GUILayout.MaxWidth(210f));
            GUILayout.EndHorizontal();

            GUILayout.Space(3f);

            // 2. グループの選択行（GuiDropdown）
            cfg.EnsureGroupsNormalized();
            int currentGroupSlotCount = CountSlotsInGroup(cfg, slots, _selectedGroupId);
            var currentGrp = cfg.FindGroup(_selectedGroupId);
            string currentGroupDisplay = FormatGroupOptionLabel(currentGrp, _selectedGroupId, currentGroupSlotCount);

            GUILayout.BeginHorizontal();
            GUILayout.Label(Loc.T("left.group", "Group"), _theme.BoldLabelStyle, GUILayout.Width(64f));
            _dropdown.DrawButton(
                "left_group_selector",
                currentGroupDisplay,
                () => BuildGroupSelectorOptions(cfg, slots),
                selectedId =>
                {
                    if (!string.Equals(_selectedGroupId, selectedId, StringComparison.Ordinal))
                    {
                        _selectedGroupId = selectedId;
                        _numericBuffers.Clear();
                        InvalidateScratchPhysics();
                        SelectFirstSlotInGroup(cfg, slots, _selectedGroupId);
                    }
                },
                width: 0f,
                buttonStyle: _theme.DropdownButtonStyle);
            GUILayout.EndHorizontal();

            GUILayout.Space(3f);

            // 3. グループ単位のプリセットバー（グループ選択の直下に置き、空のグループでも使える）
            var presets = PresetManager.GetPresetNames();
            GUILayout.BeginHorizontal();
            GUILayout.Label(Loc.T("left.preset", "Preset"), _theme.SmallMutedStyle, GUILayout.Width(64f));
            if (presets.Count > 0)
            {
                if (_selectedPresetIndex < 0 || _selectedPresetIndex >= presets.Count) _selectedPresetIndex = 0;

                if (GUILayout.Button("<", _theme.MiniButtonStyle, GUILayout.Width(22f), GUILayout.Height(22f)))
                {
                    _selectedPresetIndex = (_selectedPresetIndex - 1 + presets.Count) % presets.Count;
                }
                GUILayout.Label(PresetManager.ShortLabel(presets[_selectedPresetIndex]), _theme.PresetReadoutStyle, GUILayout.MinWidth(40f), GUILayout.ExpandWidth(true), GUILayout.Height(22f));
                if (GUILayout.Button(">", _theme.MiniButtonStyle, GUILayout.Width(22f), GUILayout.Height(22f)))
                {
                    _selectedPresetIndex = (_selectedPresetIndex + 1) % presets.Count;
                }
                if (GUILayout.Button(Loc.T("left.load", "Load"), _theme.PrimaryButtonStyle, GUILayout.Width(52f), GUILayout.Height(22f)))
                {
                    string presetName = presets[_selectedPresetIndex];
                    var loaded = PresetManager.Reload(presetName);
                    if (loaded == null)
                    {
                        _statusMessage = Loc.F("status.presetLoadFailed", "Settings unchanged. {0}", PresetManager.Label(presetName));
                    }
                    else
                    {
                        var grp = cfg.GetOrCreateGroup(_selectedGroupId);
                        grp.PresetName = presetName;
                        grp.CustomPhysics = null;
                        InvalidateScratchPhysics();
                        target.CommitManualEdit(ManualAction.LoadPreset);
                        SyncTextBuffers(target);
                        _statusMessage = Loc.F("status.presetLoaded", "Loaded preset '{0}' into group [{1}].", presetName, _selectedGroupId);
                    }
                }
            }
            else
            {
                GUILayout.Label(Loc.T("left.noPresets", "(No presets)"), _theme.SmallMutedStyle);
            }
            GUILayout.EndHorizontal();
            var active = cfg.FindGroup(_selectedGroupId);
            string source = active?.CustomPhysics != null ? Loc.T("left.physicsCustom", "Custom physics")
                : string.IsNullOrEmpty(active?.PresetName) ? Loc.T("left.physicsBase", "Character physics")
                : PresetManager.Reason(active.PresetName) == null ? active.PresetName
                : Loc.T("left.physicsBase", "Character physics") + " / " + PresetManager.Label(active.PresetName);
            GUILayout.Label(Loc.F("left.physicsSource", "Using {0}", source), _theme.SmallMutedStyle, GUILayout.MinWidth(40f), GUILayout.ExpandWidth(true));

            GUILayout.Space(4f);
            _theme.DrawDivider();
            GUILayout.Space(4f);

            // 4. 検索フィルター
            DrawSearchFilterRow(ref _editSlotFilter, "Filter slots...");
            GUILayout.Space(4f);

            // 5. 所属スロットの一覧（縦スクロール。スクロールバーは常に表示）
            Event preEditEv = Event.current;
            if (preEditEv.type != EventType.Layout)
            {
                _mouseInLeftScrollView = _leftEditScrollViewRect.width <= 0f || _leftEditScrollViewRect.Contains(preEditEv.mousePosition);
            }
            _leftEditScrollPos = GUILayout.BeginScrollView(
                _leftEditScrollPos,
                false,
                true,
                GUIStyle.none,
                GUI.skin.verticalScrollbar,
                GUIStyle.none,
                GUILayout.ExpandHeight(true));

            GUILayout.BeginVertical(GUILayout.Width(innerWidth - 14f));

            int inGroupTotal = 0;
            int matchedCount = 0;
            for (int i = 0; i < slots.Count; i++)
            {
                var slot = slots[i];
                if (!IsSlotSelectableInUi(cfg, slot)) continue;
                string gid = cfg.ResolveSlotGroupId(slot.SlotKey, slot.DefaultGroupId);
                if (!string.Equals(gid, _selectedGroupId, StringComparison.Ordinal)) continue;
                inGroupTotal++;
                if (!MatchesSlotFilter(slot, _editSlotFilter)) continue;
                matchedCount++;
                DrawAssignedSlotCard(target, cfg, slot, gid);
            }

            if (inGroupTotal == 0)
            {
                GUILayout.Label(Loc.T("left.noSlotsInGroup", "No slots assigned to this group."), _theme.MutedLabelStyle);
                GUILayout.Label(Loc.T("left.noSlotsInGroupHint", "You can still edit physics/colliders for this group, or assign slots from the Assign tab."), _theme.SmallMutedStyle);
            }
            else if (matchedCount == 0)
            {
                GUILayout.Label(Loc.T("left.noMatchingSlots", "No matching slots in this group."), _theme.MutedLabelStyle);
            }

            GUILayout.EndVertical();
            GUILayout.EndScrollView();
            Rect editScrollViewRect = GUILayoutUtility.GetLastRect();
            if (Event.current.type == EventType.Repaint)
            {
                _leftEditScrollViewRect = editScrollViewRect;
            }

            GUILayout.EndVertical();
        }

        /// <summary>Assign タブを描画する。未所属のスロットを、単独チェーンのアクセサリーとそれ以外に分けて一覧表示する。</summary>
        private void DrawLeftAssignPanel(SpcrSkirtCharaController target, SPCRSkirtConfig cfg, IList<SkirtSlotInfo> slots)
        {
            const float innerWidth = LeftPaneWidth - 20f;

            GUILayout.BeginVertical(_theme.CardStyle, GUILayout.ExpandHeight(true));

            // 1. 見出し行
            GUILayout.BeginHorizontal();
            GUILayout.Label(Loc.T("left.unassignedSlots", "Unassigned Slots"), _theme.SectionTitleStyle, GUILayout.ExpandWidth(true));
            GUILayout.Label(Loc.T("left.offToAssign", "OFF -> Assign group"), _theme.SmallMutedStyle, GUILayout.ExpandWidth(false));
            GUILayout.EndHorizontal();

            GUILayout.Space(4f);

            // 2. 検索フィルター
            DrawSearchFilterRow(ref _assignSlotFilter, "Filter unassigned...");
            GUILayout.Space(4f);

            int otherCount = 0;
            int singleChainCount = 0;
            for (int i = 0; i < slots.Count; i++)
            {
                var slot = slots[i];
                if (!IsSlotSelectableInUi(cfg, slot)) continue;
                if (!string.IsNullOrEmpty(cfg.ResolveSlotGroupId(slot.SlotKey, slot.DefaultGroupId))) continue;
                if (!MatchesSlotFilter(slot, _assignSlotFilter)) continue;
                if (IsSingleChainSlot(slot)) singleChainCount++;
                else otherCount++;
            }

            // 3. 2 区分の折りたたみ一覧
            Event preAssignEv = Event.current;
            if (preAssignEv.type != EventType.Layout)
            {
                _mouseInLeftScrollView = _leftAssignScrollViewRect.width <= 0f || _leftAssignScrollViewRect.Contains(preAssignEv.mousePosition);
            }
            _leftAssignScrollPos = GUILayout.BeginScrollView(
                _leftAssignScrollPos,
                false,
                true,
                GUIStyle.none,
                GUI.skin.verticalScrollbar,
                GUIStyle.none,
                GUILayout.ExpandHeight(true));

            GUILayout.BeginVertical(GUILayout.Width(innerWidth - 14f));

            if (otherCount == 0 && singleChainCount == 0)
            {
                GUILayout.Label(
                    string.IsNullOrEmpty(_assignSlotFilter)
                        ? Loc.T("left.allAssigned", "All detected slots are currently assigned.")
                        : Loc.T("left.noMatchingUnassigned", "No unassigned slots match the filter."),
                    _theme.MutedLabelStyle);
            }
            else
            {
                if (otherCount > 0)
                {
                    if (GUILayout.Button((_showUnassignedOther ? "▼ " : "▶ ") + Loc.F("left.otherGroups", "Other Accessory / Cloth Groups ({0})", otherCount),
                            _theme.ButtonStyle, GUILayout.ExpandWidth(true)))
                    {
                        _showUnassignedOther = !_showUnassignedOther;
                    }

                    if (_showUnassignedOther)
                    {
                        for (int i = 0; i < slots.Count; i++)
                        {
                            var slot = slots[i];
                            if (!IsSlotSelectableInUi(cfg, slot)) continue;
                            if (!string.IsNullOrEmpty(cfg.ResolveSlotGroupId(slot.SlotKey, slot.DefaultGroupId))) continue;
                            if (IsSingleChainSlot(slot)) continue;
                            if (!MatchesSlotFilter(slot, _assignSlotFilter)) continue;
                            DrawUnassignedSlotCard(target, cfg, slot);
                        }
                    }
                }

                if (singleChainCount > 0)
                {
                    GUILayout.Space(4f);
                    if (GUILayout.Button((_showUnassignedSingleChain ? "▼ " : "▶ ") + Loc.F("left.singleChainAcc", "Single-Chain Accessories ({0})", singleChainCount),
                            _theme.ButtonStyle, GUILayout.ExpandWidth(true)))
                    {
                        _showUnassignedSingleChain = !_showUnassignedSingleChain;
                    }

                    if (_showUnassignedSingleChain)
                    {
                        GUILayout.Label(
                            Loc.T("left.singleChainHint", "Single-chain slots are OFF by default. Assign one to a group to drive it explicitly."),
                            _theme.SmallMutedStyle);
                        for (int i = 0; i < slots.Count; i++)
                        {
                            var slot = slots[i];
                            if (!IsSlotSelectableInUi(cfg, slot)) continue;
                            if (!string.IsNullOrEmpty(cfg.ResolveSlotGroupId(slot.SlotKey, slot.DefaultGroupId))) continue;
                            if (!IsSingleChainSlot(slot)) continue;
                            if (!MatchesSlotFilter(slot, _assignSlotFilter)) continue;
                            DrawUnassignedSlotCard(target, cfg, slot);
                        }
                    }
                }
            }

            GUILayout.EndVertical();
            GUILayout.EndScrollView();
            Rect assignScrollViewRect = GUILayoutUtility.GetLastRect();
            if (Event.current.type == EventType.Repaint)
            {
                _leftAssignScrollViewRect = assignScrollViewRect;
            }

            GUILayout.EndVertical();
        }

        /// <summary>検索フィルターの入力行を描画する。入力がある間だけ消去ボタンを表示する。</summary>
        /// <param name="filterText">編集するフィルター文字列。</param>
        /// <param name="hintLabel">入力のヒント（現在の処理では未使用）。</param>
        private void DrawSearchFilterRow(ref string filterText, string hintLabel)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(Loc.T("left.filter", "Filter:"), _theme.SmallMutedStyle, GUILayout.Width(42f));
            filterText = GUILayout.TextField(filterText ?? string.Empty, _theme.TextFieldStyle, GUILayout.ExpandWidth(true));
            if (!string.IsNullOrEmpty(filterText))
            {
                if (GUILayout.Button("×", _theme.MiniButtonStyle, GUILayout.Width(22f), GUILayout.Height(21f)))
                {
                    filterText = string.Empty;
                    GUI.FocusControl(null);
                }
            }
            GUILayout.EndHorizontal();
        }

        /// <summary>グループに所属するスロットのカードを描画する。所属グループと最大深さ（Max Depth）を変更できる。</summary>
        private void DrawAssignedSlotCard(SpcrSkirtCharaController target, SPCRSkirtConfig cfg, SkirtSlotInfo slot, string currentGroupId)
        {
            int maxDepth = cfg.GetSlotMaxDepth(slot.SlotKey);
            bool isSelected = string.Equals(slot.SlotKey, _selectedSlotKey, StringComparison.Ordinal);

            GUILayout.BeginVertical(isSelected ? _theme.SlotSelectedStyle : _theme.SlotNormalStyle);

            // 上段: スロット名とグループのドロップダウン（OFF + 全グループ）
            GUILayout.BeginHorizontal();
            string prefix = isSelected ? "● " : "○ ";
            if (GUILayout.Button(prefix + slot.DisplayName, _theme.SlotTitleStyle, GUILayout.MinWidth(40f), GUILayout.ExpandWidth(true)))
            {
                _selectedSlotKey = slot.SlotKey;
                _numericBuffers.Clear();
            }

            string groupBtnLabel = ResolveGroupShortName(cfg, currentGroupId);
            _dropdown.DrawButton(
                "slot_grp_" + slot.SlotKey,
                groupBtnLabel,
                () => BuildSlotAssignmentOptions(cfg, currentGroupId),
                nextGroupId => AssignSlotGroup(target, cfg, slot, nextGroupId),
                width: 96f,
                buttonStyle: _theme.DropdownButtonStyle);
            GUILayout.EndHorizontal();

            // 衣装・アクセサリーのアイテム名（ある場合だけ 1 行で表示）
            if (!string.IsNullOrEmpty(slot.ItemName) &&
                !string.Equals(slot.ItemName, slot.DisplayName, StringComparison.Ordinal))
            {
                GUILayout.Label(slot.ItemName, _theme.SmallMutedClippedStyle, GUILayout.ExpandWidth(true));
            }

            // 中段: Max Depth のステッパー [Auto] [<] 値 [>]（Auto のときは構築時の実際の深さを表示）
            int builtMaxDepth = 0;
            bool hasBuiltMaxDepth = target.TryGetSlotBuiltMaxDepth(slot.SlotKey, out builtMaxDepth);
            bool depthIsAuto = maxDepth == SkirtUiStepperLogic.AutoDepth;

            GUILayout.BeginHorizontal();
            GUILayout.Label(Loc.T("left.maxDepth", "Max Depth:"), _theme.SmallMutedStyle, GUILayout.Width(64f));

            if (GUILayout.Button(Loc.T("common.auto", "Auto"),
                    depthIsAuto ? _theme.SegActiveStyle : _theme.SegInactiveStyle,
                    GUILayout.Width(46f), GUILayout.Height(22f)))
            {
                if (!depthIsAuto)
                {
                    CommitSlotMaxDepth(target, cfg, slot.SlotKey, currentGroupId, SkirtUiStepperLogic.AutoDepth);
                }
            }

            if (GUILayout.Button("<", _theme.MiniButtonStyle, GUILayout.Width(22f), GUILayout.Height(22f)))
            {
                int nextDepth = SkirtUiStepperLogic.StepMaxDepth(maxDepth, builtMaxDepth, SkirtUiStepperLogic.StepperStep.Decrement);
                if (nextDepth != maxDepth)
                {
                    CommitSlotMaxDepth(target, cfg, slot.SlotKey, currentGroupId, nextDepth);
                }
            }

            string depthDisplay = depthIsAuto
                ? ((hasBuiltMaxDepth && builtMaxDepth >= SkirtUiStepperLogic.MinManualDepth)
                    ? builtMaxDepth.ToString(CultureInfo.InvariantCulture)
                    : "-")
                : maxDepth.ToString(CultureInfo.InvariantCulture);
            Color prevDepthColor = GUI.contentColor;
            if (depthIsAuto) GUI.contentColor = new Color(1f, 1f, 1f, 0.58f);
            GUILayout.Label(depthDisplay, _theme.PresetReadoutStyle, GUILayout.Width(36f), GUILayout.Height(22f));
            GUI.contentColor = prevDepthColor;

            if (GUILayout.Button(">", _theme.MiniButtonStyle, GUILayout.Width(22f), GUILayout.Height(22f)))
            {
                int nextDepth = SkirtUiStepperLogic.StepMaxDepth(maxDepth, builtMaxDepth, SkirtUiStepperLogic.StepperStep.Increment);
                if (nextDepth != maxDepth)
                {
                    CommitSlotMaxDepth(target, cfg, slot.SlotKey, currentGroupId, nextDepth);
                }
            }

            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();

            // 下段: バッジ（ある場合のみ）
            string badges = BuildSlotBadges(slot);
            if (!string.IsNullOrEmpty(badges))
            {
                GUILayout.Label(badges, _theme.SmallMutedStyle);
            }

            GUILayout.EndVertical();

            Rect cardRect = GUILayoutUtility.GetLastRect();
            Event ev = Event.current;
            if (ev.type == EventType.MouseDown && ev.button == 0 && !_dropdown.IsOpen && _mouseInLeftScrollView && cardRect.Contains(ev.mousePosition))
            {
                _selectedSlotKey = slot.SlotKey;
                _numericBuffers.Clear();
                ev.Use();
            }
        }

        /// <summary>未所属のスロットのカードを描画する。ドロップダウンからグループを選ぶと割り当てる。</summary>
        private void DrawUnassignedSlotCard(SpcrSkirtCharaController target, SPCRSkirtConfig cfg, SkirtSlotInfo slot)
        {
            bool isSelected = string.Equals(slot.SlotKey, _selectedSlotKey, StringComparison.Ordinal);

            GUILayout.BeginVertical(isSelected ? _theme.SlotSelectedStyle : _theme.SlotNormalStyle);

            GUILayout.BeginHorizontal();
            string prefix = isSelected ? "● " : "○ ";
            if (GUILayout.Button(prefix + slot.DisplayName, _theme.SlotTitleStyle, GUILayout.MinWidth(40f), GUILayout.ExpandWidth(true)))
            {
                _selectedSlotKey = slot.SlotKey;
                _numericBuffers.Clear();
            }
            _dropdown.DrawButton(
                "unassigned_grp_" + slot.SlotKey,
                "OFF",
                () => BuildSlotAssignmentOptions(cfg, string.Empty),
                nextGroupId =>
                {
                    if (!string.IsNullOrEmpty(nextGroupId))
                    {
                        AssignSlotGroup(target, cfg, slot, nextGroupId);
                    }
                },
                width: 96f,
                buttonStyle: _theme.DropdownButtonStyle);
            GUILayout.EndHorizontal();

            if (!string.IsNullOrEmpty(slot.ItemName) &&
                !string.Equals(slot.ItemName, slot.DisplayName, StringComparison.Ordinal))
            {
                GUILayout.Label(slot.ItemName, _theme.SmallMutedClippedStyle, GUILayout.ExpandWidth(true));
            }

            string badges = BuildSlotBadges(slot);
            if (!string.IsNullOrEmpty(badges))
            {
                GUILayout.Label(badges, _theme.SmallMutedStyle);
            }

            GUILayout.EndVertical();

            Rect cardRect = GUILayoutUtility.GetLastRect();
            Event ev = Event.current;
            if (ev.type == EventType.MouseDown && ev.button == 0 && !_dropdown.IsOpen && _mouseInLeftScrollView && cardRect.Contains(ev.mousePosition))
            {
                _selectedSlotKey = slot.SlotKey;
                _numericBuffers.Clear();
                ev.Use();
            }
        }

        /// <summary>スロットの所属グループを変更し、物理を再構築する。割り当てた場合は、そのグループとスロットを選択状態にする。</summary>
        /// <param name="groupId">割り当て先のグループ ID。空なら OFF（未所属）にする。</param>
        private void AssignSlotGroup(SpcrSkirtCharaController target, SPCRSkirtConfig cfg, SkirtSlotInfo slot, string groupId)
        {
            if (slot == null || cfg == null) return;
            var assignment = cfg.GetOrCreateSlotAssignment(slot.SlotKey);
            if (assignment == null) return;

            string nextId = groupId ?? string.Empty;
            assignment.GroupId = nextId;
            if (!string.IsNullOrEmpty(nextId))
            {
                _selectedGroupId = nextId;
                _selectedSlotKey = slot.SlotKey;
            }
            else if (string.Equals(_selectedSlotKey, slot.SlotKey, StringComparison.Ordinal))
            {
                _selectedSlotKey = string.Empty;
            }

            _numericBuffers.Clear();
            InvalidateScratchPhysics();
            target.RebuildManualEdit(cfg, rescanSlotsWhenDisabled: false);
            _statusMessage = string.IsNullOrEmpty(nextId)
                ? Loc.F("status.slotUnassigned", "Unassigned '{0}' (OFF).", slot.DisplayName)
                : Loc.F("status.slotAssigned", "Assigned '{0}' to group [{1}].", slot.DisplayName, nextId);
        }

        /// <summary>スロットの最大深さを変更し、物理を再構築する。</summary>
        /// <param name="currentGroupId">現在の所属グループ。割り当て情報を新しく作る場合に引き継ぐ。</param>
        /// <param name="newDepth">新しい最大深さ。自動にする場合は <c>SkirtUiStepperLogic.AutoDepth</c>。</param>
        private void CommitSlotMaxDepth(
            SpcrSkirtCharaController target,
            SPCRSkirtConfig cfg,
            string slotKey,
            string currentGroupId,
            int newDepth)
        {
            // SlotAssignments の項目を初めて作るときは、解決済みの GroupId を引き継ぐ。
            // MaxDepth の変更だけで GroupId = ""（OFF）に落ちるのを防ぐため。
            bool wasUnassignedEntry = cfg.FindSlotAssignment(slotKey) == null;
            var assignment = cfg.GetOrCreateSlotAssignment(slotKey);
            if (assignment == null) return;
            if (wasUnassignedEntry)
            {
                assignment.GroupId = currentGroupId ?? string.Empty;
            }
            assignment.MaxDepth = newDepth;
            target.RebuildManualEdit(cfg, rescanSlotsWhenDisabled: false);
        }

        /// <summary>グループ選択用に、所属スロット数付きの全グループの選択肢を作る。</summary>
        private List<DropdownOption> BuildGroupSelectorOptions(SPCRSkirtConfig cfg, IList<SkirtSlotInfo> slots)
        {
            cfg.EnsureGroupsNormalized();
            var list = new List<DropdownOption>(cfg.Groups.Count);
            for (int i = 0; i < cfg.Groups.Count; i++)
            {
                var g = cfg.Groups[i];
                if (g == null || string.IsNullOrEmpty(g.GroupId)) continue;
                int count = CountSlotsInGroup(cfg, slots, g.GroupId);
                string label = FormatGroupOptionLabel(g, g.GroupId, count);
                bool selected = string.Equals(g.GroupId, _selectedGroupId, StringComparison.Ordinal);
                list.Add(new DropdownOption(g.GroupId, label, selected));
            }
            return list;
        }

        /// <summary>スロットの割り当て先として、先頭の OFF（未所属）と全グループの選択肢を作る。</summary>
        private static List<DropdownOption> BuildSlotAssignmentOptions(SPCRSkirtConfig cfg, string currentGroupId)
        {
            cfg.EnsureGroupsNormalized();
            var list = new List<DropdownOption>(cfg.Groups.Count + 1);
            list.Add(new DropdownOption(string.Empty, Loc.T("left.offUnassigned", "OFF (Unassigned)"), string.IsNullOrEmpty(currentGroupId)));
            for (int i = 0; i < cfg.Groups.Count; i++)
            {
                var g = cfg.Groups[i];
                if (g == null || string.IsNullOrEmpty(g.GroupId)) continue;
                string name = string.IsNullOrEmpty(g.DisplayName) ? g.GroupId : g.DisplayName;
                string label = string.Equals(name, g.GroupId, StringComparison.Ordinal) ? name : $"{name} [{g.GroupId}]";
                bool selected = string.Equals(g.GroupId, currentGroupId, StringComparison.Ordinal);
                list.Add(new DropdownOption(g.GroupId, label, selected));
            }
            return list;
        }

        /// <summary>グループの表示名（なければ ID）と所属スロット数をつなげた文字列を作る。</summary>
        private static string FormatGroupOptionLabel(PhysicsGroupConfig grp, string groupId, int slotCount)
        {
            string name = (grp != null && !string.IsNullOrEmpty(grp.DisplayName)) ? grp.DisplayName : groupId;
            return $"{name} ({slotCount})";
        }

        /// <summary>グループの表示名（なければ ID）を返す。未所属なら「OFF」。</summary>
        private static string ResolveGroupShortName(SPCRSkirtConfig cfg, string groupId)
        {
            if (string.IsNullOrEmpty(groupId)) return "OFF";
            var grp = cfg != null ? cfg.FindGroup(groupId) : null;
            if (grp != null && !string.IsNullOrEmpty(grp.DisplayName)) return grp.DisplayName;
            return groupId;
        }

        /// <summary>B1: Include OFF 対象を所属中・再割当可能と誤表示しないための UI ゲート。</summary>
        private static bool IsSlotSelectableInUi(SPCRSkirtConfig cfg, SkirtSlotInfo slot)
        {
            if (cfg == null || slot == null) return false;
            var flags = new SkirtIncludeFlags(cfg.IncludeTopClothes, cfg.IncludeBotClothes, cfg.IncludeAccessorySkirts);
            return SkirtDetectionMergeLogic.IsSlotActiveInUi(slot.Owner, slot.SlotKey, flags, slot.ExcludedByInclude);
        }

        /// <summary>グループ内で最初に見つかった、UI で選択可能なスロットを選択する。なければ選択を解除する。</summary>
        private void SelectFirstSlotInGroup(SPCRSkirtConfig cfg, IList<SkirtSlotInfo> slots, string groupId)
        {
            if (slots != null)
            {
                for (int i = 0; i < slots.Count; i++)
                {
                    if (!IsSlotSelectableInUi(cfg, slots[i])) continue;
                    if (string.Equals(cfg.ResolveSlotGroupId(slots[i].SlotKey, slots[i].DefaultGroupId), groupId, StringComparison.Ordinal))
                    {
                        _selectedSlotKey = slots[i].SlotKey;
                        return;
                    }
                }
            }
            _selectedSlotKey = string.Empty;
        }

        /// <summary>UI で選択可能なスロットのうち、指定したグループに所属する数を数える。</summary>
        private static int CountSlotsInGroup(SPCRSkirtConfig cfg, IList<SkirtSlotInfo> slots, string groupId)
        {
            if (cfg == null || slots == null) return 0;
            int count = 0;
            for (int i = 0; i < slots.Count; i++)
            {
                if (!IsSlotSelectableInUi(cfg, slots[i])) continue;
                if (string.Equals(cfg.ResolveSlotGroupId(slots[i].SlotKey, slots[i].DefaultGroupId), groupId, StringComparison.Ordinal))
                {
                    count++;
                }
            }
            return count;
        }

        /// <summary>UI で選択可能なスロットのうち、どのグループにも所属しない数を数える。</summary>
        private static int CountUnassignedSlots(SPCRSkirtConfig cfg, IList<SkirtSlotInfo> slots)
        {
            if (cfg == null || slots == null) return 0;
            int count = 0;
            for (int i = 0; i < slots.Count; i++)
            {
                if (!IsSlotSelectableInUi(cfg, slots[i])) continue;
                if (string.IsNullOrEmpty(cfg.ResolveSlotGroupId(slots[i].SlotKey, slots[i].DefaultGroupId)))
                {
                    count++;
                }
            }
            return count;
        }

        /// <summary>表示名・スロットキー・アイテム名のいずれかがフィルターに部分一致するか（大文字・小文字は区別しない）。空のフィルターはすべてに一致する。</summary>
        private static bool MatchesSlotFilter(SkirtSlotInfo slot, string filter)
        {
            if (slot == null) return false;
            if (string.IsNullOrEmpty(filter)) return true;
            string trimmed = filter.Trim();
            if (trimmed.Length == 0) return true;

            if (!string.IsNullOrEmpty(slot.DisplayName) &&
                slot.DisplayName.IndexOf(trimmed, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }
            if (!string.IsNullOrEmpty(slot.SlotKey) &&
                slot.SlotKey.IndexOf(trimmed, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }
            if (!string.IsNullOrEmpty(slot.ItemName) &&
                slot.ItemName.IndexOf(trimmed, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }
            return false;
        }

        /// <summary>単独チェーンのアクセサリーとして分類するスロットか。</summary>
        private static bool IsSingleChainSlot(SkirtSlotInfo slot)
        {
            return slot != null && SkirtDetectionMergeLogic.IsSingleChainUiSlot(slot.IsIndependent, slot.ChainCount);
        }

        /// <summary>独立スロットの取り付け部位・OpenSheet・無効状態を示すバッジ文字列を作る。独立スロットでなければ空文字列。</summary>
        private static string BuildSlotBadges(SkirtSlotInfo slot)
        {
            if (slot == null || !slot.IsIndependent) return string.Empty;
            var parts = new List<string>(4);
            if (slot.AttachRegion == SkirtAttachRegion.Head) parts.Add(Loc.T("left.badge.head", "[Head]"));
            else if (slot.AttachRegion == SkirtAttachRegion.UpperBody) parts.Add(Loc.T("left.badge.upper", "[Upper]"));
            if (slot.Topology == SkirtChainTopology.OpenSheet) parts.Add(Loc.T("left.badge.openSheet", "[OpenSheet]"));
            if (!slot.DbEnabled) parts.Add(Loc.T("left.badge.disabled", "[Disabled]"));
            return parts.Count == 0 ? string.Empty : string.Join(" ", parts.ToArray());
        }
    }
}
