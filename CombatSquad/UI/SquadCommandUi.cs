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
    private const string PanelId = "CombatSquad_CommandPanel";
    private const float PromptScanInterval = 0.15f;
    private const float TargetMaxDistance = 4.5f;
    private const float TargetMaxAngle = 28f;
    private const int MaxRosterButtons = 9;

    // Opaque colors for HDRP linear UI rendering (alpha = 1)
    private static readonly Color BgPanel = new(0.06f, 0.08f, 0.11f, 1f);
    private static readonly Color BgSection = new(0.10f, 0.13f, 0.18f, 1f);
    private static readonly Color BtnNormal = new(0.16f, 0.21f, 0.28f, 1f);
    private static readonly Color BtnActive = new(0.16f, 0.48f, 0.28f, 1f);
    private static readonly Color BtnAccent = new(0.17f, 0.34f, 0.54f, 1f);
    private static readonly Color BtnDanger = new(0.56f, 0.16f, 0.16f, 1f);
    private static readonly Color BtnWarn = new(0.70f, 0.36f, 0.10f, 1f);
    private static readonly Color ColorLabelMuted = new(0.68f, 0.74f, 0.82f, 1f);
    private static readonly Color ColorRoleHint = new(0.45f, 0.82f, 0.92f, 1f);

    private static readonly SquadRole[] AllRoles =
    {
        SquadRole.Soldier, SquadRole.Guard, SquadRole.Hunter, SquadRole.Builder,
        SquadRole.Cook, SquadRole.Gatherer, SquadRole.Medic
    };

    private static readonly SquadOrder[] AllOrders =
    {
        SquadOrder.Auto, SquadOrder.Follow, SquadOrder.GuardHere, SquadOrder.Attack, SquadOrder.Passive
    };

    private static readonly WeaponStyle[] AllWeapons =
    {
        WeaponStyle.RoleDefault, WeaponStyle.Rifle, WeaponStyle.Shotgun,
        WeaponStyle.Pistol, WeaponStyle.Crossbow, WeaponStyle.TacticalBow
    };

    private static SPanelOptions _panel;
    private static bool _panelBuilt;
    private static bool _panelOpen;

    private static SLabelOptions _selectedStatusLabel;
    private static SLabelOptions _roleHintLabel;
    private static readonly List<SBgButtonOptions> RosterButtons = new();
    private static readonly List<SBgButtonOptions> RoleButtons = new();
    private static readonly List<SBgButtonOptions> OrderButtons = new();
    private static readonly List<SBgButtonOptions> WeaponButtons = new();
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
        HidePrompt();
        _hoveredActor = null;
        _hoveredRecord = null;
        _lastPromptText = null;
        _prompt = null;
        _selectedUniqueId = 0;
        _dismissArmed = false;

        if (_panelBuilt)
        {
            try { SUIBuilder.RemovePanel(PanelId); } catch { }
            _panelBuilt = false;
            _panel = null;
            RosterButtons.Clear();
            RoleButtons.Clear();
            OrderButtons.Clear();
            WeaponButtons.Clear();
            _dismissButton = null;
            _selectedStatusLabel = null;
            _roleHintLabel = null;
        }
    }

    public static void Tick()
    {
        if (LoaderEnvironment.IsDedicatedServer) return;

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
        // SUI manages cursor & input cleanly without touching LocalPlayer.Animator.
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
        SUIBuilder.TogglePanel(PanelId, true);
    }

    private static void ClosePanel()
    {
        if (!_panelOpen) return;
        _panelOpen = false;
        _dismissArmed = false;

        try
        {
            SUIBuilder.TogglePanel(PanelId, false);
        }
        catch (Exception e)
        {
            RLog.Warning("[CombatSquad] Error closing command panel: " + e.Message);
        }
    }

    private static void EnsurePanelBuilt()
    {
        if (_panelBuilt || SUIBuilder.SUIViewport == null) return;

        try
        {
            // SUI 0.8.6 input-lock fix: register under an inactive holder first so OnEnable doesn't lock InputState.Locked
            var holder = new GameObject("CombatSquad_PanelHolder");
            holder.SetActive(false);

            try
            {
                _panel = SUIBuilder.RegisterNewPanel(PanelId, holder.transform, enableInput: true, toggleKey: null);
                _panel.Root.SetActive(false);
                _panel.Root.transform.SetParent(SUIBuilder.SUIViewport.transform, false);
            }
            finally
            {
                UnityEngine.Object.Destroy(holder);
            }

            _panel
                .OverrideSorting(120)
                .Anchor(AnchorType.MiddleCenter)
                .Size(780f, 560f)
                .Vertical(10f, "EC")
                .Padding(22f)
                .Background(BgPanel, EBackground.Round10, Image.Type.Sliced);

            // 1. Header (36px)
            var header = MakeRow(36f, 8f);
            header.Add(SUIBuilder.SLabel
                .Text("COMBAT SQUAD COMMAND")
                .FontSize(20)
                .FontStyle(FontStyles.Bold)
                .Alignment(TextAlignmentOptions.Left)
                .PHeight(36f)
                .MHeight(36f)
                .FlexWidth(1f));
            header.Add(MakeButton("Close [X]", BtnDanger, ClosePanel, fontSize: 13, fixedWidth: 96f));
            _panel.Add(header);

            // 2. Roster (18px + 42px)
            _panel.Add(MakeSectionLabel("SQUAD ROSTER (Click a soldier to manage)"));
            var rosterRow = MakeRow(42f, 6f);
            RosterButtons.Clear();
            for (int i = 0; i < MaxRosterButtons; i++)
            {
                int slotIndex = i;
                var btn = MakeButton($"#{i + 1}", BtnNormal, () => OnSelectRosterSlot(slotIndex), fontSize: 12);
                RosterButtons.Add(btn);
                rosterRow.Add(btn);
            }
            _panel.Add(rosterRow);

            // 3. Selected Soldier Status Card (54px)
            var statusCard = SUIBuilder.SContainer
                .Vertical(2f, "EC")
                .Padding(12f, 12f, 6f, 6f)
                .Background(BgSection, EBackground.Round8, Image.Type.Sliced)
                .PHeight(54f)
                .MHeight(54f)
                .FlexWidth(1f);

            _selectedStatusLabel = SUIBuilder.SLabel
                .Text("No soldier selected")
                .FontSize(14)
                .FontStyle(FontStyles.Bold)
                .Alignment(TextAlignmentOptions.Left)
                .PHeight(22f)
                .MHeight(22f);
            _roleHintLabel = SUIBuilder.SLabel
                .Text("Throw a lit Flare to recruit a tactical soldier.")
                .FontSize(12)
                .FontColor(ColorRoleHint)
                .Alignment(TextAlignmentOptions.Left)
                .PHeight(18f)
                .MHeight(18f);

            statusCard.Add(_selectedStatusLabel);
            statusCard.Add(_roleHintLabel);
            _panel.Add(statusCard);

            // 4. Assign Role (18px + 40px)
            _panel.Add(MakeSectionLabel("ASSIGN ROLE"));
            var roleRow = MakeRow(40f, 6f);
            RoleButtons.Clear();
            for (int i = 0; i < AllRoles.Length; i++)
            {
                var role = AllRoles[i];
                var btn = MakeButton(SquadRoleInfo.DisplayName(role), BtnNormal, () => OnAssignRole(role), fontSize: 13);
                RoleButtons.Add(btn);
                roleRow.Add(btn);
            }
            _panel.Add(roleRow);

            // 5. Soldier Order (18px + 40px)
            _panel.Add(MakeSectionLabel("SOLDIER ORDER"));
            var orderRow = MakeRow(40f, 6f);
            OrderButtons.Clear();
            for (int i = 0; i < AllOrders.Length; i++)
            {
                var order = AllOrders[i];
                var btn = MakeButton(SquadRoleInfo.OrderDisplayName(order), BtnNormal, () => OnSetOrder(order), fontSize: 13);
                OrderButtons.Add(btn);
                orderRow.Add(btn);
            }
            _panel.Add(orderRow);

            // 6. Weapon Loadout (18px + 40px)
            _panel.Add(MakeSectionLabel("WEAPON LOADOUT"));
            var weaponRow = MakeRow(40f, 6f);
            WeaponButtons.Clear();
            for (int i = 0; i < AllWeapons.Length; i++)
            {
                var weapon = AllWeapons[i];
                var btn = MakeButton(ShortWeaponLabel(weapon), BtnNormal, () => OnSetWeapon(weapon), fontSize: 12);
                WeaponButtons.Add(btn);
                weaponRow.Add(btn);
            }
            _panel.Add(weaponRow);

            // 7. Squad-Wide Radio Commands (18px + 42px)
            _panel.Add(MakeSectionLabel("SQUAD-WIDE RADIO COMMANDS (All Soldiers)"));
            var radioRow = MakeRow(42f, 6f);
            radioRow.Add(MakeButton("Rally All", BtnAccent, () => OnSquadOrder(SquadOrder.Follow, true), fontSize: 13));
            radioRow.Add(MakeButton("All Follow", BtnAccent, () => OnSquadOrder(SquadOrder.Follow, false), fontSize: 13));
            radioRow.Add(MakeButton("All Hold", BtnAccent, () => OnSquadOrder(SquadOrder.GuardHere, false), fontSize: 13));
            radioRow.Add(MakeButton("All Attack", BtnAccent, () => OnSquadOrder(SquadOrder.Attack, false), fontSize: 13));
            radioRow.Add(MakeButton("All Roles", BtnAccent, () => OnSquadOrder(SquadOrder.Auto, false), fontSize: 13));
            radioRow.Add(MakeButton("All Stand", BtnAccent, () => OnSquadOrder(SquadOrder.Passive, false), fontSize: 13));
            _panel.Add(radioRow);

            // 8. Footer (40px)
            var footer = MakeRow(40f, 10f);
            _dismissButton = MakeButton("Dismiss Selected", BtnDanger, OnDismissClicked, fontSize: 13);
            footer.Add(_dismissButton);
            footer.Add(MakeButton($"Close [{SquadConfig.GetCommandKeyCode()} / Esc]", BgSection, ClosePanel, fontSize: 13));
            _panel.Add(footer);

            _panelBuilt = true;
        }
        catch (Exception e)
        {
            RLog.Error("[CombatSquad] EnsurePanelBuilt failed: " + e);
            try { SUIBuilder.RemovePanel(PanelId); } catch { }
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

                string tag = r.IsPendingRescue ? "INJ" : SquadRoleInfo.Get(r.Role).ShortTag;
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
            if (selected == null)
            {
                _selectedStatusLabel.TextObject.text = "No soldiers recruited yet.";
                _roleHintLabel.TextObject.text = "Throw a lit Flare (Left Click) to call in a soldier, then help them up with E.";
            }
            else if (selected.IsPendingRescue)
            {
                _selectedStatusLabel.TextObject.text = $"{selected.Callsign}  |  Status: Injured (Awaiting Rescue)";
                _roleHintLabel.TextObject.text = "Walk up to this soldier and hold E to help them up before assigning a role.";
            }
            else
            {
                _selectedStatusLabel.TextObject.text =
                    $"{selected.Callsign}  |  Role: {SquadRoleInfo.DisplayName(selected.Role)}  |  Order: {SquadRoleInfo.OrderDisplayName(selected.Order)}  |  Weapon: {SquadRoleInfo.WeaponDisplayName(selected.Weapon)}";
                _roleHintLabel.TextObject.text = SquadRoleInfo.RoleDescription(selected.Role);
            }
        }

        for (int i = 0; i < AllRoles.Length; i++)
        {
            bool active = selected != null && selected.Role == AllRoles[i];
            SetButtonColor(RoleButtons[i], active ? BtnActive : BtnNormal);
        }

        for (int i = 0; i < AllOrders.Length; i++)
        {
            bool active = selected != null && selected.Order == AllOrders[i];
            SetButtonColor(OrderButtons[i], active ? BtnActive : BtnNormal);
        }

        for (int i = 0; i < AllWeapons.Length; i++)
        {
            bool active = selected != null && selected.Weapon == AllWeapons[i];
            SetButtonColor(WeaponButtons[i], active ? BtnActive : BtnNormal);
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
        RLog.Msg($"[CombatSquad] UI: Selected {records[slotIndex].Callsign} (UID={_selectedUniqueId})");
        RefreshPanelUi();
    }

    private static void OnAssignRole(SquadRole role)
    {
        if (_selectedUniqueId == 0) return;
        _dismissArmed = false;
        RLog.Msg($"[CombatSquad] UI: Assign Role -> {role} for UID={_selectedUniqueId}");
        Vector3 pos = LocalPlayer.Transform != null ? LocalPlayer.Transform.position : Vector3.zero;
        SquadNet.Event.RequestSetRole(_selectedUniqueId, role, pos);
        RefreshPanelUi();
    }

    private static void OnSetOrder(SquadOrder order)
    {
        if (_selectedUniqueId == 0) return;
        _dismissArmed = false;
        RLog.Msg($"[CombatSquad] UI: Set Order -> {order} for UID={_selectedUniqueId}");
        Vector3 pos = LocalPlayer.Transform != null ? LocalPlayer.Transform.position : Vector3.zero;
        SquadNet.Event.RequestSetOrder(_selectedUniqueId, order, pos);
        RefreshPanelUi();
    }

    private static void OnSetWeapon(WeaponStyle weapon)
    {
        if (_selectedUniqueId == 0) return;
        _dismissArmed = false;
        RLog.Msg($"[CombatSquad] UI: Set Weapon -> {weapon} for UID={_selectedUniqueId}");
        SquadNet.Event.RequestSetWeapon(_selectedUniqueId, weapon);
        RefreshPanelUi();
    }

    private static void OnSquadOrder(SquadOrder order, bool rallyNow)
    {
        _dismissArmed = false;
        RLog.Msg($"[CombatSquad] UI: Squad-Wide -> {order} (rally={rallyNow})");
        Vector3 pos = LocalPlayer.Transform != null ? LocalPlayer.Transform.position : Vector3.zero;
        SquadNet.Event.RequestSquadOrder(order, pos, rallyNow);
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
        RLog.Msg($"[CombatSquad] UI: Dismiss UID={targetId}");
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
        WeaponStyle.RoleDefault => "Default",
        WeaponStyle.Rifle => "Rifle",
        WeaponStyle.Shotgun => "Shotgun",
        WeaponStyle.Pistol => "Pistol",
        WeaponStyle.Crossbow => "Crossbow",
        WeaponStyle.TacticalBow => "Bow",
        _ => "Default"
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
