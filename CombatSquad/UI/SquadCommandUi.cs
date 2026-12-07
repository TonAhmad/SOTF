using CombatSquad.Config;
using CombatSquad.Core;
using CombatSquad.Data;
using CombatSquad.Network;
using RedLoader;
using RedLoader.Utils;
using Sons.Ai.Vail;
using Sons.Gui.Input;
using SonsSdk;
using SUI;
using TheForest.Utils;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using SUIBuilder = SUI.SUI;

namespace CombatSquad.UI;

public static class SquadCommandUi
{
    private const string MainPanelId = "CombatSquad_CommandPanel";
    private const string RecruitPanelId = "CombatSquad_RecruitChoice";
    private const float PromptScanInterval = 0.15f;
    private const float TargetMaxDistance = 4.5f;
    private const float TargetMaxAngle = 28f;
    private const int MaxRosterButtons = 9;

    // Opaque colors for HDRP linear UI rendering
    private static readonly Color BgPanel = new(0.06f, 0.08f, 0.11f, 1f);
    private static readonly Color BgSection = new(0.10f, 0.13f, 0.18f, 1f);
    private static readonly Color BtnNormal = new(0.16f, 0.21f, 0.28f, 1f);
    private static readonly Color BtnActive = new(0.16f, 0.48f, 0.28f, 1f);
    private static readonly Color BtnAccent = new(0.17f, 0.34f, 0.54f, 1f);
    private static readonly Color BtnDanger = new(0.56f, 0.16f, 0.16f, 1f);
    private static readonly Color BtnWarn = new(0.70f, 0.36f, 0.10f, 1f);
    private static readonly Color ColorLabelMuted = new(0.68f, 0.74f, 0.82f, 1f);
    private static readonly Color ColorRoleHint = new(0.45f, 0.82f, 0.92f, 1f);

    private static readonly WeaponStyle[] AllWeapons =
    {
        WeaponStyle.Rifle, WeaponStyle.Shotgun, WeaponStyle.Pistol, WeaponStyle.Crossbow, WeaponStyle.TacticalBow
    };

    private static readonly float[] BuilderRadiusPresets = { 30f, 60f, 100f, 150f };

    private static SPanelOptions _panel;
    private static bool _panelBuilt;
    private static bool _panelOpen;

    private static SPanelOptions _recruitPanel;
    private static bool _recruitPanelBuilt;
    private static bool _recruitPanelOpen;
    private static SLabelOptions _recruitTitleLabel;
    private static SLabelOptions _recruitSubLabel;
    private static int _recruitPendingUid;

    private static SLabelOptions _selectedStatusLabel;
    private static SLabelOptions _roleHintLabel;
    private static readonly List<SBgButtonOptions> RosterButtons = new();
    private static SBgButtonOptions _builderRoleBtn;
    private static SBgButtonOptions _soldierRoleBtn;
    private static SBgButtonOptions _accompanyBtn;
    private static SBgButtonOptions _stayBaseBtn;
    private static readonly List<SBgButtonOptions> WeaponButtons = new();
    private static readonly List<SBgButtonOptions> RadiusButtons = new();
    private static SBgButtonOptions _builderToggleBtn;
    private static SBgButtonOptions _dismissButton;

    private static LinkUiElement _prompt;
    private static string _lastPromptText;
    private static float _nextPromptScanTime;

    private static VailActor _hoveredActor;
    private static CompanionRecord _hoveredRecord;

    private static int _selectedUniqueId;
    private static bool _dismissArmed;

    public static void Reset()
    {
        ClosePanel();
        CloseRecruitPopup();
        HidePrompt();
        _hoveredActor = null;
        _hoveredRecord = null;
        _lastPromptText = null;
        _prompt = null;
        _selectedUniqueId = 0;
        _recruitPendingUid = 0;
        _dismissArmed = false;

        if (_panelBuilt)
        {
            try { SUIBuilder.RemovePanel(MainPanelId); } catch { }
            _panelBuilt = false;
            _panel = null;
            RosterButtons.Clear();
            WeaponButtons.Clear();
            RadiusButtons.Clear();
            _builderRoleBtn = null;
            _soldierRoleBtn = null;
            _accompanyBtn = null;
            _stayBaseBtn = null;
            _builderToggleBtn = null;
            _dismissButton = null;
            _selectedStatusLabel = null;
            _roleHintLabel = null;
        }

        if (_recruitPanelBuilt)
        {
            try { SUIBuilder.RemovePanel(RecruitPanelId); } catch { }
            _recruitPanelBuilt = false;
            _recruitPanel = null;
            _recruitTitleLabel = null;
            _recruitSubLabel = null;
        }
    }

    public static void Tick()
    {
        if (LoaderEnvironment.IsDedicatedServer) return;

        if (_recruitPanelOpen)
        {
            if (LocalPlayer.Transform == null)
            {
                CloseRecruitPopup();
            }
            else if (WasKeyPressedThisFrame(KeyCode.Escape))
            {
                SubmitRecruitChoice(SquadRole.Soldier, SquadOrder.Accompany, deployToBase: false);
            }
            return;
        }

        var cmdKey = SquadConfig.GetCommandKeyCode();

        if (_panelOpen)
        {
            if (LocalPlayer.Transform == null ||
                WasKeyPressedThisFrame(cmdKey) ||
                WasKeyPressedThisFrame(KeyCode.Escape))
            {
                ClosePanel();
            }
            return;
        }

        if (!CanOpenCommandUi())
        {
            HidePrompt();
            _hoveredActor = null;
            _hoveredRecord = null;
            return;
        }

        if (Time.time >= _nextPromptScanTime)
        {
            _nextPromptScanTime = Time.time + PromptScanInterval;
            ScanHoveredSoldier();
        }

        UpdatePromptTransform();

        bool pressedHoverInteract =
            _hoveredActor != null &&
            _hoveredRecord != null &&
            !_hoveredRecord.IsPendingRescue &&
            Sons.Input.InputSystem.InputMapping.@default.Take.WasPerformedThisFrame();

        if (pressedHoverInteract || WasKeyPressedThisFrame(cmdKey))
        {
            OpenPanel();
        }
    }

    public static void LateUpdate()
    {
    }

    public static void OpenRecruitChoicePopup(int uniqueId, string callsign)
    {
        if (LoaderEnvironment.IsDedicatedServer) return;

        ClosePanel();
        EnsureRecruitPopupBuilt();
        if (!_recruitPanelBuilt || _recruitPanel == null) return;

        _recruitPendingUid = uniqueId;
        if (_recruitTitleLabel?.TextObject != null)
        {
            _recruitTitleLabel.TextObject.text = $"SURVIVOR RECRUITED — {callsign}";
        }
        if (_recruitSubLabel?.TextObject != null)
        {
            _recruitSubLabel.TextObject.text = BaseAnchorTracker.HasBase
                ? "Base ready (Last Slept Shelter). Choose their role:"
                : "No bed slept in yet (uses your current spot as base until you sleep):";
        }

        _recruitPanelOpen = true;
        SUIBuilder.TogglePanel(RecruitPanelId, true);
    }

    private static void CloseRecruitPopup()
    {
        if (!_recruitPanelOpen) return;
        _recruitPanelOpen = false;
        _recruitPendingUid = 0;

        try
        {
            SUIBuilder.TogglePanel(RecruitPanelId, false);
        }
        catch (Exception e)
        {
            RLog.Warning("[CombatSquad] Error closing recruit popup: " + e.Message);
        }
    }

    private static void SubmitRecruitChoice(SquadRole role, SquadOrder order, bool deployToBase)
    {
        int uid = _recruitPendingUid;
        CloseRecruitPopup();
        if (uid == 0) return;

        Vector3 fallbackPos = LocalPlayer.Transform != null ? LocalPlayer.Transform.position : Vector3.zero;
        SquadNet.Event.RequestRecruitChoice(uid, role, order, deployToBase, fallbackPos);
    }

    private static void EnsureRecruitPopupBuilt()
    {
        if (_recruitPanelBuilt || SUIBuilder.SUIViewport == null) return;

        try
        {
            _recruitPanel = CreateInactiveRegisteredPanel(RecruitPanelId);
            _recruitPanel
                .OverrideSorting(130)
                .Anchor(AnchorType.MiddleCenter)
                .Size(500f, 275f)
                .Vertical(10f, "EC")
                .Padding(20f)
                .Background(BgPanel, EBackground.Round10, Image.Type.Sliced);

            _recruitTitleLabel = SUIBuilder.SLabel
                .Text("SURVIVOR RECRUITED")
                .FontSize(18)
                .FontStyle(FontStyles.Bold)
                .Alignment(TextAlignmentOptions.Center)
                .PHeight(28f)
                .MHeight(28f);
            _recruitPanel.Add(_recruitTitleLabel);

            _recruitSubLabel = SUIBuilder.SLabel
                .Text("Choose where to deploy your new teammate:")
                .FontSize(12)
                .FontColor(ColorRoleHint)
                .Alignment(TextAlignmentOptions.Center)
                .PHeight(22f)
                .MHeight(22f);
            _recruitPanel.Add(_recruitSubLabel);

            var b1 = MakeButton("Builder -> Deploy to Base (Peaceful, Unkillable)", BtnActive,
                () => SubmitRecruitChoice(SquadRole.Builder, SquadOrder.StayAtBase, true), fontSize: 13)
                .PHeight(44f).MHeight(44f);
            var b2 = MakeButton("Soldier -> Deploy to Base (Defends Base Perimeter)", BtnAccent,
                () => SubmitRecruitChoice(SquadRole.Soldier, SquadOrder.StayAtBase, true), fontSize: 13)
                .PHeight(44f).MHeight(44f);
            var b3 = MakeButton("Soldier -> Accompany Me (Follows & Fights With You)", BtnNormal,
                () => SubmitRecruitChoice(SquadRole.Soldier, SquadOrder.Accompany, false), fontSize: 13)
                .PHeight(44f).MHeight(44f);

            _recruitPanel.Add(b1);
            _recruitPanel.Add(b2);
            _recruitPanel.Add(b3);

            _recruitPanelBuilt = true;
        }
        catch (Exception e)
        {
            RLog.Error("[CombatSquad] EnsureRecruitPopupBuilt failed: " + e);
            try { SUIBuilder.RemovePanel(RecruitPanelId); } catch { }
            _recruitPanelBuilt = false;
            _recruitPanel = null;
        }
    }

    private static bool WasKeyPressedThisFrame(KeyCode kc)
    {
        try
        {
            var kb = Keyboard.current;
            if (kb != null && Enum.TryParse<Key>(kc.ToString(), true, out var mappedKey) && mappedKey != Key.None)
            {
                var ctrl = kb[mappedKey];
                if (ctrl != null) return ctrl.wasPressedThisFrame;
            }
        }
        catch
        {
        }

        return Sons.Input.InputSystem.GetKeyDown(kc);
    }

    private static bool CanOpenCommandUi()
    {
        if (!LocalPlayer.IsInWorld || LocalPlayer.Transform == null) return false;
        if (LocalPlayer.IsInInventory || LocalPlayer.IsInMidAction || LocalPlayer.BlockFullBodyInteraction) return false;

        try
        {
            if (LocalPlayer.CarryBody != null && LocalPlayer.CarryBody.IsCarryingBody()) return false;
        }
        catch
        {
        }

        if (Sons.Input.InputSystem.GetState(InputState.Menu) ||
            Sons.Input.InputSystem.GetState(InputState.Console) ||
            Sons.Input.InputSystem.GetState(InputState.Chat) ||
            Sons.Input.InputSystem.GetState(InputState.Inventory) ||
            Sons.Input.InputSystem.GetState(InputState.Book) ||
            Sons.Input.InputSystem.GetState(InputState.GrabBag) ||
            Sons.Input.InputSystem.GetState(InputState.Vehicle) ||
            Sons.Input.InputSystem.GetState(InputState.StructureCrafting) ||
            Sons.Input.InputSystem.GetState(InputState.ModalDialog))
        {
            return false;
        }

        return true;
    }

    private static void OpenPanel()
    {
        EnsurePanelBuilt();
        if (!_panelBuilt || _panel == null) return;

        HidePrompt();
        _dismissArmed = false;

        if (_hoveredRecord != null && !_hoveredRecord.IsPendingRescue)
        {
            _selectedUniqueId = _hoveredRecord.UniqueId;
        }
        else
        {
            var all = SquadManager.GetAllDisplayRecords();
            if (all.Count > 0 && !HasRecord(_selectedUniqueId, all))
            {
                _selectedUniqueId = all[0].UniqueId;
            }
            else if (all.Count == 0)
            {
                _selectedUniqueId = 0;
            }
        }

        RefreshPanelUi();
        _panelOpen = true;
        SUIBuilder.TogglePanel(MainPanelId, true);
    }

    private static void ClosePanel()
    {
        if (!_panelOpen) return;
        _panelOpen = false;
        _dismissArmed = false;

        try
        {
            SUIBuilder.TogglePanel(MainPanelId, false);
        }
        catch (Exception e)
        {
            RLog.Warning("[CombatSquad] Error closing command panel: " + e.Message);
        }
    }

    private static SPanelOptions CreateInactiveRegisteredPanel(string id)
    {
        var holder = new GameObject("CombatSquad_PanelHolder");
        holder.SetActive(false);

        try
        {
            var panel = SUIBuilder.RegisterNewPanel(id, holder.transform, enableInput: true, toggleKey: null);
            panel.Root.SetActive(false);
            panel.Root.transform.SetParent(SUIBuilder.SUIViewport.transform, false);
            return panel;
        }
        finally
        {
            UnityEngine.Object.Destroy(holder);
        }
    }

    private static void EnsurePanelBuilt()
    {
        if (_panelBuilt || SUIBuilder.SUIViewport == null) return;

        try
        {
            _panel = CreateInactiveRegisteredPanel(MainPanelId);
            _panel
                .OverrideSorting(120)
                .Anchor(AnchorType.MiddleCenter)
                .Size(720f, 610f)
                .Vertical(8f, "EC")
                .Padding(18f)
                .Background(BgPanel, EBackground.Round10, Image.Type.Sliced);

            // 1. Header (34px)
            var header = MakeRow(34f, 8f);
            header.Add(SUIBuilder.SLabel
                .Text("COMBAT SQUAD COMMAND")
                .FontSize(20)
                .FontStyle(FontStyles.Bold)
                .Alignment(TextAlignmentOptions.Left)
                .PHeight(34f)
                .MHeight(34f)
                .FlexWidth(1f));
            header.Add(MakeButton("Close [X]", BtnDanger, ClosePanel, fontSize: 13, fixedWidth: 96f));
            _panel.Add(header);

            // 2. Roster (18px + 40px)
            _panel.Add(MakeSectionLabel("SQUAD ROSTER (Click a member to manage)"));
            var rosterRow = MakeRow(40f, 6f);
            RosterButtons.Clear();
            for (int i = 0; i < MaxRosterButtons; i++)
            {
                int slotIndex = i;
                var btn = MakeButton($"#{i + 1}", BtnNormal, () => OnSelectRosterSlot(slotIndex), fontSize: 12);
                RosterButtons.Add(btn);
                rosterRow.Add(btn);
            }
            _panel.Add(rosterRow);

            // 3. Selected Status Card (52px)
            var statusCard = SUIBuilder.SContainer
                .Vertical(2f, "EC")
                .Padding(12f, 12f, 6f, 6f)
                .Background(BgSection, EBackground.Round8, Image.Type.Sliced)
                .PHeight(52f)
                .MHeight(52f)
                .FlexWidth(1f);

            _selectedStatusLabel = SUIBuilder.SLabel
                .Text("No squad members recruited yet.")
                .FontSize(14)
                .FontStyle(FontStyles.Bold)
                .Alignment(TextAlignmentOptions.Left)
                .PHeight(22f)
                .MHeight(22f);
            _roleHintLabel = SUIBuilder.SLabel
                .Text("Explore abandoned camps to rescue & recruit survivors.")
                .FontSize(12)
                .FontColor(ColorRoleHint)
                .Alignment(TextAlignmentOptions.Left)
                .PHeight(18f)
                .MHeight(18f);

            statusCard.Add(_selectedStatusLabel);
            statusCard.Add(_roleHintLabel);
            _panel.Add(statusCard);

            // 4. Role (18px + 38px)
            _panel.Add(MakeSectionLabel("ASSIGN ROLE"));
            var roleRow = MakeRow(38f, 8f);
            _builderRoleBtn = MakeButton("Builder (Base Only)", BtnNormal, () => OnAssignRole(SquadRole.Builder), fontSize: 13);
            _soldierRoleBtn = MakeButton("Soldier (Combat)", BtnNormal, () => OnAssignRole(SquadRole.Soldier), fontSize: 13);
            roleRow.Add(_builderRoleBtn);
            roleRow.Add(_soldierRoleBtn);
            _panel.Add(roleRow);

            // 5. Deployment Mode & Base (18px + 38px)
            _panel.Add(MakeSectionLabel("SOLDIER DEPLOYMENT & BASE"));
            var orderRow = MakeRow(38f, 8f);
            _accompanyBtn = MakeButton("Accompany Me", BtnNormal, () => OnSetOrder(SquadOrder.Accompany), fontSize: 13);
            _stayBaseBtn = MakeButton("Stay at Base", BtnNormal, () => OnSetOrder(SquadOrder.StayAtBase), fontSize: 13);
            orderRow.Add(_accompanyBtn);
            orderRow.Add(_stayBaseBtn);
            orderRow.Add(MakeButton("Set Base Here", BtnAccent, OnSetBaseHere, fontSize: 13));
            _panel.Add(orderRow);

            // 6. Weapon Loadout (18px + 38px)
            _panel.Add(MakeSectionLabel("SOLDIER WEAPON LOADOUT"));
            var weaponRow = MakeRow(38f, 6f);
            WeaponButtons.Clear();
            for (int i = 0; i < AllWeapons.Length; i++)
            {
                var weapon = AllWeapons[i];
                var btn = MakeButton(ShortWeaponLabel(weapon), BtnNormal, () => OnSetWeapon(weapon), fontSize: 12);
                WeaponButtons.Add(btn);
                weaponRow.Add(btn);
            }
            _panel.Add(weaponRow);

            // 7. Builder Controls & Work Radius (18px + 38px)
            _panel.Add(MakeSectionLabel("BUILDER CONTROLS & WORK RADIUS (From Base Anchor)"));
            var radiusRow = MakeRow(38f, 8f);
            _builderToggleBtn = MakeButton("Auto-Build: ON", BtnActive, OnToggleBuilderAutoBuild, fontSize: 12, fixedWidth: 138f);
            radiusRow.Add(_builderToggleBtn);
            RadiusButtons.Clear();
            for (int i = 0; i < BuilderRadiusPresets.Length; i++)
            {
                float rad = BuilderRadiusPresets[i];
                var btn = MakeButton($"{rad:F0}m", BtnNormal, () => OnSetBuilderRadius(rad), fontSize: 13);
                RadiusButtons.Add(btn);
                radiusRow.Add(btn);
            }
            _panel.Add(radiusRow);

            // 8. Squad Quick Commands (18px + 38px)
            _panel.Add(MakeSectionLabel("ALL SOLDIERS QUICK COMMANDS"));
            var quickRow = MakeRow(38f, 8f);
            quickRow.Add(MakeButton("All Soldiers Accompany", BtnAccent, () => OnAllSoldiersOrder(SquadOrder.Accompany), fontSize: 13));
            quickRow.Add(MakeButton("All Soldiers to Base", BtnAccent, () => OnAllSoldiersOrder(SquadOrder.StayAtBase), fontSize: 13));
            quickRow.Add(MakeButton("Update Base Here", BtnAccent, OnSetBaseHere, fontSize: 13));
            _panel.Add(quickRow);

            // 9. Footer (38px)
            var footer = MakeRow(38f, 10f);
            _dismissButton = MakeButton("Dismiss Selected", BtnDanger, OnDismissClicked, fontSize: 13);
            footer.Add(_dismissButton);
            footer.Add(MakeButton($"Close [{SquadConfig.GetCommandKeyCode()} / Esc]", BgSection, ClosePanel, fontSize: 13));
            _panel.Add(footer);

            _panelBuilt = true;
        }
        catch (Exception e)
        {
            RLog.Error("[CombatSquad] EnsurePanelBuilt failed: " + e);
            try { SUIBuilder.RemovePanel(MainPanelId); } catch { }
            _panelBuilt = false;
            _panel = null;
        }
    }

    private static SContainerOptions MakeRow(float height, float spacing)
    {
        return SUIBuilder.SContainer
            .Horizontal(spacing, "EE")
            .PHeight(height)
            .MHeight(height)
            .FlexWidth(1f);
    }

    private static SLabelOptions MakeSectionLabel(string text)
    {
        return SUIBuilder.SLabel
            .Text(text)
            .FontSize(12)
            .FontColor(ColorLabelMuted)
            .Alignment(TextAlignmentOptions.Left)
            .PHeight(18f)
            .MHeight(18f);
    }

    private static SBgButtonOptions MakeButton(
        string text,
        Color color,
        Action onClick,
        int fontSize = 13,
        float? fixedWidth = null)
    {
        var btn = SUIBuilder.SBgButton
            .Text(text)
            .FontSize(fontSize)
            .Background(EBackground.Round8)
            .Color(color)
            .Notify(onClick);

        if (fixedWidth.HasValue)
        {
            btn.PWidth(fixedWidth.Value).MWidth(fixedWidth.Value);
        }
        else
        {
            btn.FlexWidth(1f);
        }

        if (btn.ImageObject != null)
        {
            btn.ImageObject.color = Color.white;
            btn.ImageObject.raycastTarget = true;
        }
        if (btn.ButtonObject != null)
        {
            btn.ButtonObject.interactable = true;
            if (btn.ImageObject != null) btn.ButtonObject.targetGraphic = btn.ImageObject;
        }
        if (btn.TextObject != null)
        {
            btn.TextObject.raycastTarget = false;
        }

        return btn;
    }

    private static void RefreshPanelUi()
    {
        if (!_panelBuilt) return;

        var records = SquadManager.GetAllDisplayRecords();
        CompanionRecord selected = null;

        for (int i = 0; i < MaxRosterButtons; i++)
        {
            var btn = RosterButtons[i];
            if (i < records.Count)
            {
                var r = records[i];
                bool isSel = r.UniqueId == _selectedUniqueId;
                if (isSel) selected = r;

                string tag = r.IsPendingRescue ? "INJ" : SquadRoleInfo.ShortTag(r.Role);
                SetButtonLabelAndColor(btn, $"{r.Callsign} [{tag}]", isSel ? BtnActive : BtnNormal);
                btn.Root.SetActive(true);
            }
            else
            {
                btn.Root.SetActive(false);
            }
        }

        if (selected == null && records.Count > 0)
        {
            selected = records[0];
            _selectedUniqueId = selected.UniqueId;
            SetButtonColor(RosterButtons[0], BtnActive);
        }

        if (_selectedStatusLabel?.TextObject != null && _roleHintLabel?.TextObject != null)
        {
            string baseInfo = BaseAnchorTracker.HasBase ? "Last Slept Base: Set" : "Base: Not slept yet";
            if (selected == null)
            {
                _selectedStatusLabel.TextObject.text = $"No squad members yet  |  {baseInfo}";
                _roleHintLabel.TextObject.text = "Explore abandoned camps & village outskirts, then press [E] on injured survivors.";
            }
            else if (selected.IsPendingRescue)
            {
                _selectedStatusLabel.TextObject.text = $"{selected.Callsign}  |  Status: Injured at Camp  |  {baseInfo}";
                _roleHintLabel.TextObject.text = "Walk up to this survivor and hold [E] to rescue & recruit them.";
            }
            else if (selected.Role == SquadRole.Builder)
            {
                _selectedStatusLabel.TextObject.text = $"{selected.Callsign}  |  Role: Builder  |  Radius: {SquadConfig.GetBuilderBaseRadius():F0}m  |  {baseInfo}";
                _roleHintLabel.TextObject.text = SquadRoleInfo.RoleDescription(SquadRole.Builder);
            }
            else
            {
                _selectedStatusLabel.TextObject.text =
                    $"{selected.Callsign}  |  Soldier ({SquadRoleInfo.OrderDisplayName(selected.Order)})  |  {SquadRoleInfo.WeaponDisplayName(selected.Weapon)}  |  {baseInfo}";
                _roleHintLabel.TextObject.text = SquadRoleInfo.RoleDescription(SquadRole.Soldier);
            }
        }

        SetButtonColor(_builderRoleBtn, selected != null && selected.Role == SquadRole.Builder ? BtnActive : BtnNormal);
        SetButtonColor(_soldierRoleBtn, selected != null && selected.Role == SquadRole.Soldier ? BtnActive : BtnNormal);

        bool isSoldier = selected != null && selected.Role == SquadRole.Soldier;
        SetButtonColor(_accompanyBtn, isSoldier && selected.Order == SquadOrder.Accompany ? BtnActive : BtnNormal);
        SetButtonColor(_stayBaseBtn, (selected != null && selected.Role == SquadRole.Builder) || (isSoldier && selected.Order == SquadOrder.StayAtBase) ? BtnActive : BtnNormal);

        var activeWeapon = selected != null ? SquadRoleInfo.ResolveWeaponStyle(selected.Weapon, selected.Role) : WeaponStyle.Rifle;
        for (int i = 0; i < AllWeapons.Length; i++)
        {
            bool active = isSoldier && activeWeapon == AllWeapons[i];
            SetButtonColor(WeaponButtons[i], active ? BtnActive : BtnNormal);
        }

        bool autoBuild = SquadConfig.IsBuilderAutoBuildEnabled();
        if (_builderToggleBtn != null)
        {
            SetButtonLabelAndColor(
                _builderToggleBtn,
                autoBuild ? "Auto-Build: ON" : "Auto-Build: OFF",
                autoBuild ? BtnActive : BtnDanger);
        }

        float currentRadius = SquadConfig.GetBuilderBaseRadius();
        for (int i = 0; i < BuilderRadiusPresets.Length && i < RadiusButtons.Count; i++)
        {
            bool active = Mathf.Abs(currentRadius - BuilderRadiusPresets[i]) < 5f;
            SetButtonColor(RadiusButtons[i], active ? BtnActive : BtnNormal);
        }

        if (_dismissButton != null)
        {
            string label = _dismissArmed && selected != null
                ? $"Confirm Dismiss {selected.Callsign}?"
                : "Dismiss Selected";
            SetButtonLabelAndColor(_dismissButton, label, _dismissArmed ? BtnWarn : BtnDanger);
        }
    }

    private static void OnSelectRosterSlot(int slotIndex)
    {
        var records = SquadManager.GetAllDisplayRecords();
        if (slotIndex < 0 || slotIndex >= records.Count) return;

        _selectedUniqueId = records[slotIndex].UniqueId;
        _dismissArmed = false;
        RefreshPanelUi();
    }

    private static void OnAssignRole(SquadRole role)
    {
        if (_selectedUniqueId == 0) return;
        _dismissArmed = false;
        Vector3 pos = LocalPlayer.Transform != null ? LocalPlayer.Transform.position : Vector3.zero;
        SquadNet.Event.RequestSetRole(_selectedUniqueId, role, pos);
        RefreshPanelUi();
    }

    private static void OnSetOrder(SquadOrder order)
    {
        if (_selectedUniqueId == 0) return;
        _dismissArmed = false;
        Vector3 pos = LocalPlayer.Transform != null ? LocalPlayer.Transform.position : Vector3.zero;
        SquadNet.Event.RequestSetOrder(_selectedUniqueId, order, pos);
        RefreshPanelUi();
    }

    private static void OnSetWeapon(WeaponStyle weapon)
    {
        if (_selectedUniqueId == 0) return;
        _dismissArmed = false;
        SquadNet.Event.RequestSetWeapon(_selectedUniqueId, weapon);
        RefreshPanelUi();
    }

    private static void OnSetBaseHere()
    {
        _dismissArmed = false;
        Vector3 pos = LocalPlayer.Transform != null ? LocalPlayer.Transform.position : Vector3.zero;
        SquadNet.Event.RequestSetSquadBase(pos);
        RefreshPanelUi();
    }

    private static void OnAllSoldiersOrder(SquadOrder order)
    {
        _dismissArmed = false;
        Vector3 pos = LocalPlayer.Transform != null ? LocalPlayer.Transform.position : Vector3.zero;
        SquadNet.Event.RequestSetAllSoldiersOrder(order, pos);
        RefreshPanelUi();
    }

    private static void OnSetBuilderRadius(float meters)
    {
        _dismissArmed = false;
        SquadNet.Event.RequestSetBuilderRadius(meters);
        RefreshPanelUi();
    }

    private static void OnToggleBuilderAutoBuild()
    {
        _dismissArmed = false;
        SquadNet.Event.RequestSetBuilderAutoBuild(!SquadConfig.IsBuilderAutoBuildEnabled());
        RefreshPanelUi();
    }

    private static void OnDismissClicked()
    {
        if (_selectedUniqueId == 0) return;
        if (!_dismissArmed)
        {
            _dismissArmed = true;
            RefreshPanelUi();
            return;
        }

        _dismissArmed = false;
        int targetId = _selectedUniqueId;
        _selectedUniqueId = 0;
        SquadNet.Event.RequestDismiss(targetId);
        RefreshPanelUi();
    }

    private static void SetButtonLabelAndColor(SBgButtonOptions btn, string text, Color color)
    {
        if (btn == null) return;
        if (btn.TextObject != null) btn.TextObject.text = text;
        SetButtonColor(btn, color);
    }

    private static void SetButtonColor(SBgButtonOptions btn, Color color)
    {
        if (btn == null) return;
        btn.Color(color);
        if (btn.ImageObject != null)
        {
            btn.ImageObject.color = Color.white;
        }
    }

    private static string ShortWeaponLabel(WeaponStyle style) => style switch
    {
        WeaponStyle.Rifle => "Rifle",
        WeaponStyle.Shotgun => "Shotgun",
        WeaponStyle.Pistol => "Pistol",
        WeaponStyle.Crossbow => "Crossbow",
        WeaponStyle.TacticalBow => "Bow",
        _ => "Rifle"
    };

    private static bool HasRecord(int uid, List<CompanionRecord> records)
    {
        for (int i = 0; i < records.Count; i++)
        {
            if (records[i].UniqueId == uid) return true;
        }
        return false;
    }

    private static void ScanHoveredSoldier()
    {
        var cam = LocalPlayer.MainCamTr;
        if (cam == null)
        {
            _hoveredActor = null;
            _hoveredRecord = null;
            HidePrompt();
            return;
        }

        var active = VailActorManager.GetActiveActors();
        if (active == null)
        {
            _hoveredActor = null;
            _hoveredRecord = null;
            HidePrompt();
            return;
        }

        VailActor bestActor = null;
        CompanionRecord bestRec = null;
        float bestDist = TargetMaxDistance;

        Vector3 camPos = cam.position;
        Vector3 camFwd = cam.forward;

        for (int i = 0; i < active.Length; i++)
        {
            var a = active[i];
            if (a == null || a.IsDead()) continue;
            if (a.TypeId != VailActorTypeId.Robby && a.TypeId != VailActorTypeId.PlayerRobby) continue;

            if (!SquadManager.TryGetDisplayRecord(a.UniqueId, out var rec) || rec.IsPendingRescue) continue;

            Vector3 targetPos = a.Position() + Vector3.up * 1.4f;
            Vector3 toTarget = targetPos - camPos;
            float dist = toTarget.magnitude;
            if (dist > bestDist || dist < 0.2f) continue;

            float angle = Vector3.Angle(camFwd, toTarget / dist);
            if (angle > TargetMaxAngle) continue;

            bestDist = dist;
            bestActor = a;
            bestRec = rec;
        }

        _hoveredActor = bestActor;
        _hoveredRecord = bestRec;

        if (_hoveredActor != null && _hoveredRecord != null)
        {
            ShowPromptFor(_hoveredActor, _hoveredRecord);
        }
        else
        {
            HidePrompt();
        }
    }

    private static void ShowPromptFor(VailActor actor, CompanionRecord rec)
    {
        EnsurePromptCreated();
        if (_prompt == null) return;

        string key = SquadConfig.GetCommandKeyCode().ToString().ToUpperInvariant();
        string text = $"{rec.Callsign} [{SquadRoleInfo.DisplayName(rec.Role)}]  ({key} Squad)";

        _prompt.transform.position = actor.Position() + Vector3.up * 2.05f;
        if (_lastPromptText != text || !_prompt.gameObject.activeSelf)
        {
            _lastPromptText = text;
            _prompt.gameObject.SetActive(false);
            _prompt._applyText = true;
            _prompt.SetText(text);
            _prompt.gameObject.SetActive(true);
        }
    }

    private static void UpdatePromptTransform()
    {
        if (_prompt == null || !_prompt.gameObject.activeSelf || _hoveredActor == null) return;
        _prompt.transform.position = _hoveredActor.Position() + Vector3.up * 2.05f;
    }

    private static void EnsurePromptCreated()
    {
        if (_prompt != null) return;
        var tr = SonsUiTools.CreateLinkUi(null, "screen.take", 6f, true);
        if (tr == null) return;
        _prompt = tr.GetComponent<LinkUiElement>();
        tr.gameObject.SetActive(false);
    }

    private static void HidePrompt()
    {
        if (_prompt != null && _prompt.gameObject.activeSelf)
        {
            _prompt.gameObject.SetActive(false);
        }
    }
}
