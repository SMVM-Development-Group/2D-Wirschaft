using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Full RTS Selection & Command Manager.
/// Features:
/// - Left-click select Soldier, Building, or Ship (mutual panel exclusion!)
/// - Drag-box select Soldiers (fixes isDraggingSelection ordering bug!)
/// - Shift+Click / Shift+Drag additive selection
/// - Double-click Soldier selects all visible friendly soldiers of the same type
/// - Right-click contextual Move (ground) or Focus-Attack (enemy Soldier/Ship/Building)
///   with drag-threshold so right-click camera pan never misfires commands!
/// - Hotkeys: [A] Attack-Move, [H] Hold Position, [S] Stop, [Ctrl+1..4]/[1..4] Control Groups, [Esc] Cancel
/// - Blocks all world interaction when PlacementManager, ShipSailingMode, or UI modals are active!
/// </summary>
public class SelectionManager : MonoBehaviour
{
    public static SelectionManager Instance { get; private set; }

    public Color highlightColor = new Color(0.95f, 0.85f, 0.45f, 0.25f);
    public Color dragFillColor = new Color(0.25f, 0.72f, 1f, 0.16f);
    public Color dragBorderColor = new Color(0.92f, 0.78f, 0.36f, 0.90f);

    private readonly HashSet<Soldier> selectedSet = new();
    private readonly List<Soldier> formationOrder = new();
    private readonly List<Soldier> selectedSoldiers = new List<Soldier>();
    private readonly Dictionary<int, List<Soldier>> controlGroups = new Dictionary<int, List<Soldier>>();
    private ArmyCommandMode pendingCommandMode = ArmyCommandMode.None;
    private bool waitingForObserveSecondPoint;
    private Vector2 observeFirstPoint;

    private Camera mainCam;
    private GameObject hoverQuad;
    private Material hoverMat;
    private LineRenderer observeLineRenderer;
    private Material observeLineMat;
    private Texture2D dragTexture;

    private bool isMouseDownLeft;
    private bool isDraggingSelection;
    private bool startedOnUI;
    private Vector2 dragStartScreen;
    private Vector2 dragCurrentScreen;

    private bool isMouseDownRight;
    private Vector2 rightDownScreen;

    private bool isTouchDown;
    private bool touchStartedOnUI;
    private bool touchCanceledByDragOrPinch;
    private bool touchLongPressTriggered;
    private int activeTouchId = -1;
    private Vector2 touchDownScreen;
    private float touchDownTime;

    private float lastClickTime;
    private Soldier lastClickedSoldier;
    private float lastGroupRecallTime;
    private int lastRecalledGroup = -1;

    public IReadOnlyList<Soldier> SelectedSoldiers => selectedSoldiers;
    public ArmyCommandMode PendingCommandMode => pendingCommandMode;

    private void Awake()
    {
        if (Instance == null)
        {
            Instance = this;
        }
        else
        {
            Destroy(gameObject);
            return;
        }
    }

    private void Start()
    {
        mainCam = Camera.main;
        CreateHoverVisual();
        CreateObserveLine();

        dragTexture = new Texture2D(1, 1);
        dragTexture.SetPixel(0, 0, Color.white);
        dragTexture.Apply();
    }

    private void OnDestroy()
    {
        if (hoverMat != null) Destroy(hoverMat);
        if (observeLineMat != null) Destroy(observeLineMat);
        if (dragTexture != null) Destroy(dragTexture);
        if (Instance == this) Instance = null;
    }

    private void CreateHoverVisual()
    {
        hoverQuad = GameObject.CreatePrimitive(PrimitiveType.Quad);
        hoverQuad.name = "SelectionHighlight";
        hoverQuad.transform.localScale = new Vector3(1f, 1f, 1f);
        Destroy(hoverQuad.GetComponent<MeshCollider>());
        Renderer r = hoverQuad.GetComponent<Renderer>();
        hoverMat = new Material(UITheme.FindSafeShader("Sprites/Default", "Unlit/Color"));
        hoverMat.color = highlightColor;
        r.sharedMaterial = hoverMat;
        r.sortingOrder = 14;
        hoverQuad.SetActive(false);
    }

    private void CreateObserveLine()
    {
        GameObject lineGO = new GameObject("ObserveGroupLine");
        lineGO.transform.SetParent(transform, false);
        observeLineRenderer = lineGO.AddComponent<LineRenderer>();
        observeLineMat = new Material(UITheme.FindSafeShader("Sprites/Default", "Unlit/Color"));
        observeLineRenderer.material = observeLineMat;
        observeLineRenderer.useWorldSpace = true;
        observeLineRenderer.positionCount = 2;
        observeLineRenderer.startWidth = 0.14f;
        observeLineRenderer.endWidth = 0.14f;
        observeLineRenderer.sortingOrder = 25;
        observeLineRenderer.startColor = new Color(0.32f, 0.85f, 1f, 0.85f);
        observeLineRenderer.endColor = new Color(0.32f, 0.85f, 1f, 0.85f);
        observeLineRenderer.enabled = false;
    }

    private void Update()
    {
        if (Voyage.Loading) return;
        if (mainCam == null) mainCam = Camera.main;
        if (mainCam == null) return;
        if (Mouse.current == null && Touchscreen.current == null) return;

        PruneSelectedSoldiers();

        bool blockedByMode =
            (PlacementManager.Instance != null && PlacementManager.Instance.IsPlacing) ||
            (ShipSailingMode.Instance != null && ShipSailingMode.Instance.IsActive()) ||
            (Player_UI.Instance != null && Player_UI.Instance.IsBlockingModalOpen);

        if (blockedByMode)
        {
            if (hoverQuad != null) hoverQuad.SetActive(false);
            isMouseDownLeft = false;
            TouchBox = TouchAdd = false;
            isDraggingSelection = false;
            isTouchDown = false;
            touchCanceledByDragOrPinch = true;
            return;
        }

        HandleHotkeys();

        if (HandleTouchInput())
        {
            if (hoverQuad != null) hoverQuad.SetActive(false);
            return;
        }

        if (PointerInput.Mobile || Mouse.current == null)
        {
            if (hoverQuad != null) hoverQuad.SetActive(false);
            return;
        }

        bool overUI = UITheme.IsPointerOverUI();
        Vector2 mouseScreen = Mouse.current.position.ReadValue();
        Vector3 mouseWorld3 = IslesView.Pointer(mainCam, mouseScreen);
        Vector2 mouseWorld = new Vector2(mouseWorld3.x, mouseWorld3.y);

        // Update tile hover highlight cleanly (skip impassable lakes, tint by active command!)
        if (hoverQuad != null)
        {
            Vector2Int g = BuildingManager.ToGrid(mouseWorld);
            bool walkableTile = (IslandManager.IsLand(g) && !IslandManager.IsTerrainBlocked(g)) || BuildingManager.IsStegAt(g);
            bool showHover = !overUI && FogProjector.IsExplored(g) && walkableTile;
            hoverQuad.SetActive(showHover);
            if (showHover)
            {
                hoverQuad.transform.position = new Vector3(g.x, g.y, -0.18f);
                if (hoverMat != null)
                {
                    if (pendingCommandMode == ArmyCommandMode.AttackMove)
                        hoverMat.color = new Color(0.95f, 0.28f, 0.25f, 0.36f);
                    else if (pendingCommandMode == ArmyCommandMode.Move)
                        hoverMat.color = new Color(0.28f, 0.90f, 0.48f, 0.34f);
                    else if (pendingCommandMode == ArmyCommandMode.Observe)
                        hoverMat.color = new Color(0.32f, 0.85f, 1.00f, 0.36f);
                    else
                        hoverMat.color = highlightColor;
                }
            }
        }

        // Live preview line when selecting the 2nd patrol point
        if (observeLineRenderer != null && pendingCommandMode == ArmyCommandMode.Observe && waitingForObserveSecondPoint)
        {
            observeLineRenderer.enabled = true;
            observeLineRenderer.SetPosition(0, new Vector3(observeFirstPoint.x, observeFirstPoint.y, -0.15f));
            observeLineRenderer.SetPosition(1, new Vector3(mouseWorld.x, mouseWorld.y, -0.15f));
        }

        HandleLeftMouse(mouseScreen, mouseWorld, overUI);
        HandleRightMouse(mouseScreen, mouseWorld, overUI);
    }

    public bool TouchBox { get; private set; }
    public bool TouchAdd { get; set; }

    public void ToggleTouchBox()
    {
        CancelTouchCommand();
        TouchBox = !TouchBox;
    }

    public void CancelTouchCommand()
    {
        pendingCommandMode = ArmyCommandMode.None;
        waitingForObserveSecondPoint = false;
        if (observeLineRenderer != null) observeLineRenderer.enabled = false;
        UpdateCommandHUD();
    }

    public void ResetTouchSelection()
    {
        TouchBox = TouchAdd = isDraggingSelection = isTouchDown = false;
        ClearSoldierSelection();
    }

    private bool HandleTouchInput()
    {
        if (Touchscreen.current == null) return false;

        if (PointerInput.MultiTouchThisFrame())
        {
            // Multi-touch (pinch/zoom): cancel any pending tap or long-press
            isDraggingSelection = false;
            isTouchDown = false;
            touchCanceledByDragOrPinch = true;
            return true;
        }

        if (!PointerInput.TryGetPrimaryTouch(
                out int touchId,
                out Vector2 touchPos,
                out bool began,
                out bool held,
                out bool ended,
                out bool canceled))
        {
            return false;
        }

        bool overUI = PointerInput.TouchBlockedByUI(touchPos, touchId, began);

        if (began)
        {
            isTouchDown = true;
            activeTouchId = touchId;
            touchStartedOnUI = overUI;
            touchCanceledByDragOrPinch = overUI;
            touchLongPressTriggered = false;
            touchDownScreen = Touchscreen.current.primaryTouch.startPosition.ReadValue();
            touchDownTime = Time.unscaledTime;
            if (TouchBox && !overUI) dragStartScreen = dragCurrentScreen = touchPos;
            if (!ended && !canceled) return true;
        }

        if (isTouchDown && touchId == activeTouchId)
        {
            if (TouchBox && !touchStartedOnUI)
            {
                dragCurrentScreen = touchPos;
                isDraggingSelection |= Vector2.Distance(dragStartScreen, touchPos) >= PointerInput.TapMoveThresholdPx;
                if (ended || canceled)
                {
                    if (ended && isDraggingSelection && !overUI)
                        SelectSoldiersInBox(dragStartScreen, touchPos, TouchAdd);
                    TouchBox = isDraggingSelection = isTouchDown = false;
                }
                return true;
            }

            if (Vector2.Distance(touchDownScreen, touchPos) >= PointerInput.TapMoveThresholdPx)
            {
                // User is dragging to pan the camera
                touchCanceledByDragOrPinch = true;
            }

            if (held && !overUI && pendingCommandMode == ArmyCommandMode.None && !touchCanceledByDragOrPinch && !touchLongPressTriggered &&
                selectedSoldiers.Count > 0 &&
                Time.unscaledTime - touchDownTime >= PointerInput.LongPressDurationSec)
            {
                touchLongPressTriggered = true;
                Vector3 w3 = IslesView.Pointer(mainCam, touchPos);
                IssueContextualRightClickOrder(new Vector2(w3.x, w3.y));
            }

            if (ended || canceled)
            {
                bool validTap = ended && !touchStartedOnUI && !overUI && !touchCanceledByDragOrPinch && !touchLongPressTriggered;
                isTouchDown = false;
                activeTouchId = -1;

                if (validTap)
                {
                    Vector3 w3 = IslesView.Pointer(mainCam, touchPos);
                    Vector2 worldPos = new Vector2(w3.x, w3.y);

                    if (pendingCommandMode != ArmyCommandMode.None && selectedSoldiers.Count > 0)
                    {
                        ExecutePendingCommandAt(worldPos);
                    }
                    else if (selectedSoldiers.Count > 0 && IsEnemyAt(worldPos))
                    {
                        IssueContextualRightClickOrder(worldPos);
                    }
                    else
                    {
                        HandleSingleLeftClick(worldPos, TouchAdd);
                    }
                }
            }
        }

        return true;
    }

    private static bool IsEnemyAt(Vector2 worldPos)
    {
        if (!FogProjector.IsVisible(worldPos)) return false;
        Collider2D[] hits = Physics2D.OverlapPointAll(worldPos);
        int localActor = NetEvents.LocalActorNumber;

        for (int i = 0; i < hits.Length; i++)
        {
            Soldier s = hits[i].GetComponentInParent<Soldier>();
            if (s != null && !s.IsDead && !s.isEmbarked && s.ownerActorNumber != localActor && FogProjector.IsVisible(s.transform.position)) return true;

            Ship ship = hits[i].GetComponentInParent<Ship>();
            if (ship != null && ship.ownerActorNumber != localActor && FogProjector.IsVisible(ship.transform.position)) return true;

            BuildingInstance bld = hits[i].GetComponentInParent<BuildingInstance>();
            if (bld != null && bld.ownerActorNumber != localActor && FogProjector.IsVisible(bld.transform.position)) return true;
        }
        return VillagerManager.Instance?.FindEnemyNear(worldPos, 0.48f, localActor) != null;
    }

    private void HandleHotkeys()
    {
        if (Keyboard.current == null || UITheme.IsTypingInInputField()) return;

        // Escape cancels pending command first, else clears active army selection
        if (!UITheme.WasEscapeConsumedThisFrame && Keyboard.current.escapeKey.wasPressedThisFrame)
        {
            if (pendingCommandMode != ArmyCommandMode.None)
            {
                UITheme.ConsumeEscapeThisFrame();
                pendingCommandMode = ArmyCommandMode.None;
                waitingForObserveSecondPoint = false;
                if (observeLineRenderer != null) observeLineRenderer.enabled = false;
                UpdateCommandHUD();
                return;
            }
            if (selectedSoldiers.Count > 0)
            {
                UITheme.ConsumeEscapeThisFrame();
                ClearSoldierSelection();
                return;
            }
        }

        if (selectedSoldiers.Count > 0)
        {
            // Rebound off WASD camera keys: [F] Attack-Move, [H] Hold Position, [X] Stop
            if (Keyboard.current.fKey.wasPressedThisFrame)
            {
                BeginAttackCommand();
            }
            else if (Keyboard.current.hKey.wasPressedThisFrame)
            {
                SetSelectedSoldiersStance(SoldierStance.HoldPosition);
                NotificationManager.Instance?.Notify("stance_hold", "Einheiten halten Position.", 2f, NotificationType.Info);
            }
            else if (Keyboard.current.xKey.wasPressedThisFrame)
            {
                StopSelectedSoldiers();
            }
        }

        // Control Groups 1..4 (Ctrl+Digit = Save, Digit = Recall)
        bool ctrl = Keyboard.current.leftCtrlKey.isPressed || Keyboard.current.rightCtrlKey.isPressed;
        Key[] groupKeys = { Key.Digit1, Key.Digit2, Key.Digit3, Key.Digit4 };
        for (int i = 0; i < groupKeys.Length; i++)
        {
            if (Keyboard.current[groupKeys[i]].wasPressedThisFrame)
            {
                int groupIdx = i + 1;
                if (ctrl) SaveControlGroup(groupIdx);
                else RecallControlGroup(groupIdx);
            }
        }
    }

    private void HandleLeftMouse(Vector2 mouseScreen, Vector2 mouseWorld, bool overUI)
    {
        if (Mouse.current.leftButton.wasPressedThisFrame)
        {
            startedOnUI = overUI;
            if (!startedOnUI)
            {
                isMouseDownLeft = true;
                isDraggingSelection = false;
                dragStartScreen = mouseScreen;
                dragCurrentScreen = mouseScreen;
            }
        }

        if (isMouseDownLeft && Mouse.current.leftButton.isPressed)
        {
            dragCurrentScreen = mouseScreen;
            if (Vector2.Distance(dragStartScreen, dragCurrentScreen) >= 12f)
            {
                isDraggingSelection = true;
            }
        }

        if (isMouseDownLeft && Mouse.current.leftButton.wasReleasedThisFrame)
        {
            bool wasDragging = isDraggingSelection; // Capture BEFORE resetting!
            isMouseDownLeft = false;
            isDraggingSelection = false;

            if (startedOnUI || overUI) return;

            bool additive = Keyboard.current != null &&
                            (Keyboard.current.leftShiftKey.isPressed || Keyboard.current.rightShiftKey.isPressed);

            if (wasDragging)
            {
                SelectSoldiersInBox(dragStartScreen, dragCurrentScreen, additive);
                return;
            }

            if (pendingCommandMode != ArmyCommandMode.None && selectedSoldiers.Count > 0)
            {
                ExecutePendingCommandAt(mouseWorld);
                return;
            }

            HandleSingleLeftClick(mouseWorld, additive);
        }
    }

    private void HandleRightMouse(Vector2 mouseScreen, Vector2 mouseWorld, bool overUI)
    {
        if (Mouse.current.rightButton.wasPressedThisFrame)
        {
            if (!overUI)
            {
                isMouseDownRight = true;
                rightDownScreen = mouseScreen;
            }
        }

        if (isMouseDownRight && Mouse.current.rightButton.wasReleasedThisFrame)
        {
            isMouseDownRight = false;
            // Ignore if user dragged camera (> 8px)
            if (overUI || Vector2.Distance(rightDownScreen, mouseScreen) > 8f) return;

            if (pendingCommandMode != ArmyCommandMode.None)
            {
                pendingCommandMode = ArmyCommandMode.None;
                waitingForObserveSecondPoint = false;
                if (observeLineRenderer != null) observeLineRenderer.enabled = false;
                UpdateCommandHUD();
                return;
            }

            if (selectedSoldiers.Count > 0)
            {
                IssueContextualRightClickOrder(mouseWorld);
            }
        }
    }

    private void HandleSingleLeftClick(Vector2 worldPos, bool additive)
    {
        Collider2D[] hits = Physics2D.OverlapPointAll(worldPos);

        // 1. Check for local Soldier
        for (int i = 0; i < hits.Length; i++)
        {
            Soldier s = hits[i].GetComponentInParent<Soldier>();
            if (s != null && s.IsOwnedByLocalPlayer && !s.IsDead)
            {
                BuildingInfoPanel.Instance?.Hide();
                ShipCargoUI.Instance?.HideShipUI();

                // Double-click selects all visible friendly soldiers of the same type!
                if (s == lastClickedSoldier && Time.unscaledTime - lastClickTime < 0.35f)
                {
                    SelectAllVisibleOfType(s.soldierType);
                    lastClickedSoldier = null;
                    return;
                }

                lastClickedSoldier = s;
                lastClickTime = Time.unscaledTime;

                if (!additive) ClearSoldierSelection();
                AddSoldierToSelection(s);
                AudioManager.Instance?.PlaySelectSound();
                UpdateCommandHUD();
                return;
            }
        }

        // 2. Check for local Ship (must be constructed!)
        for (int i = 0; i < hits.Length; i++)
        {
            Ship ship = hits[i].GetComponentInParent<Ship>();
            if (ship != null && ship.isLocal)
            {
                if (!ship.IsConstructed())
                {
                    BuildingInstance bi = ship.GetComponent<BuildingInstance>();
                    if (bi != null)
                    {
                        ClearSoldierSelection();
                        ShipCargoUI.Instance?.HideShipUI();
                        BuildingInfoPanel.Instance?.Show(bi);
                        AudioManager.Instance?.PlaySelectSound();
                    }
                    return;
                }

                ClearSoldierSelection();
                BuildingInfoPanel.Instance?.Hide();
                ShipCargoUI.Instance?.ShowShipUI(ship);
                AudioManager.Instance?.PlaySelectSound();
                return;
            }
        }

        // 3. Check for local Building
        for (int i = 0; i < hits.Length; i++)
        {
            BuildingInstance b = hits[i].GetComponentInParent<BuildingInstance>();
            if (b != null && b.isLocal && b.GetComponent<Ship>() == null)
            {
                ClearSoldierSelection();
                ShipCargoUI.Instance?.HideShipUI();
                BuildingInfoPanel.Instance?.Show(b);
                AudioManager.Instance?.PlaySelectSound();
                return;
            }
        }

        // 4. Clicked empty ground -> clear selection & hide side panels
        if (!additive) ClearSoldierSelection();
        BuildingInfoPanel.Instance?.Hide();
        ShipCargoUI.Instance?.HideShipUI();
    }

    private void SelectSoldiersInBox(Vector2 screenA, Vector2 screenB, bool additive)
    {
        if (!additive) ClearSoldierSelection();

        bool three = IslesView.Is3D(mainCam);
        Vector3 wA = three ? mainCam.ScreenToViewportPoint(screenA) : IslesView.Pointer(mainCam, screenA);
        Vector3 wB = three ? mainCam.ScreenToViewportPoint(screenB) : IslesView.Pointer(mainCam, screenB);
        float minX = Mathf.Min(wA.x, wB.x);
        float maxX = Mathf.Max(wA.x, wB.x);
        float minY = Mathf.Min(wA.y, wB.y);
        float maxY = Mathf.Max(wA.y, wB.y);

        int count = 0;
        for (int i = 0; i < Soldier.ActiveSoldiers.Count; i++)
        {
            Soldier s = Soldier.ActiveSoldiers[i];
            if (s == null || s.IsDead || !s.IsOwnedByLocalPlayer || !s.gameObject.activeInHierarchy) continue;
            Vector2 p = three ? (Vector2)IslesView.Viewport(mainCam,s.Position2D) : s.Position2D;
            if (p.x >= minX && p.x <= maxX && p.y >= minY && p.y <= maxY)
            {
                AddSoldierToSelection(s);
                count++;
            }
        }

        if (count > 0)
        {
            BuildingInfoPanel.Instance?.Hide();
            ShipCargoUI.Instance?.HideShipUI();
            AudioManager.Instance?.PlaySelectSound();
        }
        UpdateCommandHUD();
    }

    private void SelectAllVisibleOfType(SoldierType type)
    {
        ClearSoldierSelection();
        for (int i = 0; i < Soldier.ActiveSoldiers.Count; i++)
        {
            Soldier s = Soldier.ActiveSoldiers[i];
            if (s == null || s.IsDead || !s.IsOwnedByLocalPlayer || s.soldierType != type || !s.gameObject.activeInHierarchy) continue;
            Vector3 vp = IslesView.Viewport(mainCam,s.transform.position);
            if (vp.x >= 0f && vp.x <= 1f && vp.y >= 0f && vp.y <= 1f)
            {
                AddSoldierToSelection(s);
            }
        }
        AudioManager.Instance?.PlaySelectSound();
        UpdateCommandHUD();
    }

    // ── Contextual Right-Click & Command Execution ───────────────────────────

    private void IssueContextualRightClickOrder(Vector2 worldPos)
    {
        Collider2D[] hits = Physics2D.OverlapPointAll(worldPos);
        int localActor = NetEvents.LocalActorNumber;

        // Check friendly constructed ship -> march soldiers to dock & auto-board on arrival!
        for (int i = 0; i < hits.Length; i++)
        {
            Ship friendlyShip = hits[i].GetComponentInParent<Ship>();
            if (friendlyShip != null && friendlyShip.isLocal && friendlyShip.IsConstructed())
            {
                if (!friendlyShip.HasFreeSlot())
                {
                    NotificationManager.Instance?.Notify("ship_full", "Dieses Schiff ist bereits voll beladen!", 2.5f, NotificationType.Warning);
                    AudioManager.Instance?.PlayErrorSound();
                    return;
                }

                friendlyShip.autoBoardNearbySoldiers = true;
                BuildingInstance shipBi = friendlyShip.GetComponent<BuildingInstance>();
                Vector2 dockPoint = shipBi != null
                    ? shipBi.GetNearestWalkableAccessPoint(worldPos)
                    : (Vector2)friendlyShip.transform.position;

                IssueFormationMove(dockPoint, attackMove: false);
                IslesView.SpawnOrderPing3D(friendlyShip.transform.position, UITheme.AccentGold, false);
                FloatingCombatText.Spawn(friendlyShip.transform.position + Vector3.up * 0.9f, "EINSCHIFFEN!", UITheme.TextGold);
                AudioManager.Instance?.PlaySelectSound();
                return;
            }
        }

        // Check enemy targets ONLY when currently visible in Fog of War (zero fog-click leak!)
        if (FogProjector.IsVisible(worldPos))
        {
            // Check enemy soldier
            for (int i = 0; i < hits.Length; i++)
            {
                Soldier enemy = hits[i].GetComponentInParent<Soldier>();
                if (enemy != null && !enemy.IsDead && !enemy.isEmbarked && enemy.ownerActorNumber != localActor && FogProjector.IsVisible(enemy.transform.position))
                {
                    if (observeLineRenderer != null) observeLineRenderer.enabled = false;
                    foreach (Soldier s in selectedSoldiers) s.IssueFocusAttackSoldier(enemy);
                    IslesView.SpawnOrderPing3D(enemy.transform.position, UITheme.AccentRedHi, true);
                    FloatingCombatText.Spawn(enemy.transform.position + Vector3.up * 0.5f, "ANGRIFF!", UITheme.AccentRedHi, 0.10f);
                    AudioManager.Instance?.PlaySelectSound();
                    return;
                }
            }

            // Check enemy ship
            for (int i = 0; i < hits.Length; i++)
            {
                Ship enemyShip = hits[i].GetComponentInParent<Ship>();
                if (enemyShip != null && enemyShip.ownerActorNumber != localActor && FogProjector.IsVisible(enemyShip.transform.position))
                {
                    if (observeLineRenderer != null) observeLineRenderer.enabled = false;
                    foreach (Soldier s in selectedSoldiers) s.IssueFocusAttackShip(enemyShip);
                    IslesView.SpawnOrderPing3D(enemyShip.transform.position, UITheme.AccentRedHi, true);
                    FloatingCombatText.Spawn(enemyShip.transform.position + Vector3.up * 0.5f, "ANGRIFF!", UITheme.AccentRedHi, 0.10f);
                    AudioManager.Instance?.PlaySelectSound();
                    return;
                }
            }

            // Residents can overlap a workplace and may have no collider.
            Villager resident = VillagerManager.Instance?.FindEnemyNear(worldPos, 0.48f, localActor);
            if (resident != null)
            {
                if (observeLineRenderer != null) observeLineRenderer.enabled = false;
                foreach (Soldier s in selectedSoldiers) s.IssueFocusAttackVillager(resident);
                IslesView.SpawnOrderPing3D(resident.transform.position, UITheme.AccentRedHi, true);
                FloatingCombatText.Spawn(resident.transform.position + Vector3.up * 0.6f, "ANGRIFF!", UITheme.AccentRedHi, 0.10f);
                AudioManager.Instance?.PlaySelectSound();
                return;
            }

            // Check enemy building
            for (int i = 0; i < hits.Length; i++)
            {
                BuildingInstance enemyBld = hits[i].GetComponentInParent<BuildingInstance>();
                if (enemyBld != null && enemyBld.ownerActorNumber != localActor && FogProjector.IsVisible(enemyBld.transform.position))
                {
                    if (observeLineRenderer != null) observeLineRenderer.enabled = false;
                    foreach (Soldier s in selectedSoldiers) s.IssueFocusAttackBuilding(enemyBld);
                    IslesView.SpawnOrderPing3D(enemyBld.transform.position, UITheme.AccentRedHi, true);
                    FloatingCombatText.Spawn(enemyBld.transform.position + Vector3.up * 0.6f, "BELAGERN!", UITheme.AccentRedHi, 0.10f);
                    AudioManager.Instance?.PlaySelectSound();
                    return;
                }
            }
        }

        // Otherwise move in neat role-sorted formation
        if (observeLineRenderer != null) observeLineRenderer.enabled = false;
        Vector2 safeDest = SnapToNearestWalkable(worldPos, 5);
        IssueFormationMove(safeDest, attackMove: false);
        IslesView.SpawnOrderPing3D(safeDest, UITheme.AccentGreenHi, false);
        FloatingCombatText.Spawn(new Vector3(safeDest.x, safeDest.y, 0f), ">>", UITheme.AccentGold, 0.10f);
        AudioManager.Instance?.PlaySelectSound();
    }

    private void ExecutePendingCommandAt(Vector2 worldPos)
    {
        Vector2 safePos = SnapToNearestWalkable(worldPos, 5);
        if (pendingCommandMode == ArmyCommandMode.Move)
        {
            if (observeLineRenderer != null) observeLineRenderer.enabled = false;
            IssueFormationMove(safePos, attackMove: false);
            IslesView.SpawnOrderPing3D(safePos, UITheme.AccentGreenHi, false);
            pendingCommandMode = ArmyCommandMode.None;
            AudioManager.Instance?.PlaySelectSound();
        }
        else if (pendingCommandMode == ArmyCommandMode.AttackMove)
        {
            if (observeLineRenderer != null) observeLineRenderer.enabled = false;
            IssueFormationMove(safePos, attackMove: true);
            IslesView.SpawnOrderPing3D(safePos, UITheme.AccentRedHi, true);
            FloatingCombatText.Spawn(new Vector3(safePos.x, safePos.y, 0f), "ANGRIFF!", UITheme.AccentRedHi, 0.10f);
            pendingCommandMode = ArmyCommandMode.None;
            AudioManager.Instance?.PlaySelectSound();
        }
        else if (pendingCommandMode == ArmyCommandMode.Observe)
        {
            if (!waitingForObserveSecondPoint)
            {
                observeFirstPoint = safePos;
                waitingForObserveSecondPoint = true;
            }
            else
            {
                IssueFormationObserve(observeFirstPoint, safePos);
                if (observeLineRenderer != null)
                {
                    observeLineRenderer.SetPosition(0, new Vector3(observeFirstPoint.x, observeFirstPoint.y, -0.15f));
                    observeLineRenderer.SetPosition(1, new Vector3(safePos.x, safePos.y, -0.15f));
                    observeLineRenderer.enabled = true;
                }
                waitingForObserveSecondPoint = false;
                pendingCommandMode = ArmyCommandMode.None;
                AudioManager.Instance?.PlaySelectSound();
            }
        }
        UpdateCommandHUD();
    }

    public void IssueMinimapOrder(Vector2 worldPos)
    {
        if (PointerInput.Mobile && pendingCommandMode != ArmyCommandMode.None && selectedSoldiers.Count > 0)
        {
            ExecutePendingCommandAt(worldPos);
            return;
        }
        if (selectedSoldiers.Count == 0) return;
        if (observeLineRenderer != null) observeLineRenderer.enabled = false;
        Vector2 snapped = SnapToNearestWalkable(worldPos, 8);
        IssueFormationMove(snapped, attackMove: false);
        FloatingCombatText.Spawn(new Vector3(snapped.x, snapped.y, 0f), ">>", UITheme.AccentGold, 0.10f);
        AudioManager.Instance?.PlaySelectSound();
    }

    private static Vector2 SnapToNearestWalkable(Vector2 pos, int maxRadius)
    {
        if (BuildingManager.IsWalkable(pos)) return pos;
        Vector2Int origin = BuildingManager.ToGrid(pos);
        for (int r = 1; r <= maxRadius; r++)
        {
            for (int dx = -r; dx <= r; dx++)
            {
                for (int dy = -r; dy <= r; dy++)
                {
                    if (Mathf.Abs(dx) != r && Mathf.Abs(dy) != r) continue;
                    Vector2 candidate = new Vector2(origin.x + dx, origin.y + dy);
                    if (BuildingManager.IsWalkable(candidate)) return candidate;
                }
            }
        }
        return pos;
    }

    private static int GetFormationRank(SoldierType t)
    {
        switch (t)
        {
            case SoldierType.Shield: return 0; // Front line
            case SoldierType.Sword:  return 1; // Vanguard
            case SoldierType.Spear:  return 2; // Mid line
            default:                 return 3; // Bow in back!
        }
    }

    private void IssueFormationMove(Vector2 center, bool attackMove)
    {
        int count = selectedSoldiers.Count;
        if (count == 0) return;

        // Sort so Shields stand front, Swords/Spears mid, Bows back
        var ordered = formationOrder;
        ordered.Clear();
        ordered.AddRange(selectedSoldiers);
        ordered.Sort((a, b) => GetFormationRank(a.soldierType).CompareTo(GetFormationRank(b.soldierType)));

        Vector2 centroid = Vector2.zero;
        for (int i = 0; i < count; i++) centroid += ordered[i].Position2D;
        centroid /= count;
        Vector2 forward = (center - centroid).sqrMagnitude > 0.25f ? (center - centroid).normalized : Vector2.up;
        Vector2 right = new Vector2(forward.y, -forward.x);

        int cols = Mathf.CeilToInt(Mathf.Sqrt(count));
        int rows = Mathf.CeilToInt((float)count / cols);
        const float spacing = 1.35f;

        for (int i = 0; i < count; i++)
        {
            int r = i / cols;
            int c = i % cols;
            float rightOff = (c - (cols - 1) * 0.5f) * spacing;
            float fwdOff = ((rows - 1) * 0.5f - r) * spacing;
            Vector2 slot = center + right * rightOff + forward * fwdOff;
            if (!BuildingManager.IsWalkable(slot)) slot = SnapToNearestWalkable(slot, 2);
            if (!BuildingManager.IsWalkable(slot)) slot = center;

            if (attackMove) ordered[i].IssueAttackMoveOrder(slot);
            else ordered[i].IssueMoveOrder(slot);
        }
    }

    private void IssueFormationObserve(Vector2 pA, Vector2 pB)
    {
        int count = selectedSoldiers.Count;
        int cols = Mathf.CeilToInt(Mathf.Sqrt(count));
        const float spacing = 1.25f;

        for (int i = 0; i < count; i++)
        {
            int r = i / cols;
            int c = i % cols;
            Vector2 offset = new Vector2((c - (cols - 1) * 0.5f) * spacing, (r - ((count - 1) / cols) * 0.5f) * spacing);
            Vector2 a = BuildingManager.IsWalkable(pA + offset) ? (pA + offset) : pA;
            Vector2 b = BuildingManager.IsWalkable(pB + offset) ? (pB + offset) : pB;
            selectedSoldiers[i].IssueObserveOrder(a, b);
        }
    }

    // ── Public Command API (Called by Player_UI Buttons) ─────────────────────

    public void BeginMoveCommand()
    {
        TouchBox = false;
        if (selectedSoldiers.Count == 0) return;
        pendingCommandMode = ArmyCommandMode.Move;
        waitingForObserveSecondPoint = false;
        UpdateCommandHUD();
    }

    public void BeginAttackCommand()
    {
        TouchBox = false;
        if (selectedSoldiers.Count == 0) return;
        pendingCommandMode = ArmyCommandMode.AttackMove;
        waitingForObserveSecondPoint = false;
        UpdateCommandHUD();
    }

    public void BeginObserveCommand()
    {
        TouchBox = false;
        if (selectedSoldiers.Count == 0) return;
        pendingCommandMode = ArmyCommandMode.Observe;
        waitingForObserveSecondPoint = false;
        UpdateCommandHUD();
    }

    public void SetSelectedSoldiersStance(SoldierStance stance)
    {
        foreach (Soldier s in selectedSoldiers)
        {
            if (s != null) s.SetStance(stance);
        }
        UpdateCommandHUD();
    }

    public void StopSelectedSoldiers()
    {
        foreach (Soldier s in selectedSoldiers)
        {
            if (s != null) s.StopOrders();
        }
        pendingCommandMode = ArmyCommandMode.None;
        waitingForObserveSecondPoint = false;
        if (observeLineRenderer != null) observeLineRenderer.enabled = false;
        UpdateCommandHUD();
    }

    public void NotifySoldierDestroyed(Soldier s)
    {
        if (selectedSet.Remove(s) && selectedSoldiers.Remove(s))
        {
            UpdateCommandHUD();
        }
    }

    public void SaveControlGroup(int groupIdx)
    {
        if (selectedSoldiers.Count == 0) return;
        controlGroups[groupIdx] = new List<Soldier>(selectedSoldiers);
        NotificationManager.Instance?.Notify($"cg_{groupIdx}", $"Gruppe {groupIdx} gespeichert ({selectedSoldiers.Count} Soldaten).", 2f, NotificationType.Info);
    }

    public void RecallControlGroup(int groupIdx)
    {
        if (!controlGroups.TryGetValue(groupIdx, out List<Soldier> list) || list == null) return;
        list.RemoveAll(s => s == null || s.IsDead || s.isEmbarked || !s.isActiveAndEnabled);
        if (list.Count == 0) return;

        bool doubleTap = lastRecalledGroup == groupIdx && (Time.unscaledTime - lastGroupRecallTime) < 0.42f;
        lastRecalledGroup = groupIdx;
        lastGroupRecallTime = Time.unscaledTime;

        ClearSoldierSelection();
        Vector2 centroid = Vector2.zero;
        foreach (Soldier s in list)
        {
            AddSoldierToSelection(s);
            centroid += s.Position2D;
        }
        centroid /= list.Count;

        if (doubleTap && CameraController.Instance != null)
        {
            CameraController.Instance.FocusOnWorldPosition(centroid);
        }
        AudioManager.Instance?.PlaySelectSound();
        UpdateCommandHUD();
    }

    private void AddSoldierToSelection(Soldier s)
    {
        if (s == null || !selectedSet.Add(s)) return;
        selectedSoldiers.Add(s);
        s.SetSelected(true);
    }

    private void ClearSoldierSelection()
    {
        for (int i = 0; i < selectedSoldiers.Count; i++)
        {
            if (selectedSoldiers[i] != null) selectedSoldiers[i].SetSelected(false);
        }
        selectedSoldiers.Clear();
        selectedSet.Clear();
        formationOrder.Clear();
        pendingCommandMode = ArmyCommandMode.None;
        waitingForObserveSecondPoint = false;
        if (observeLineRenderer != null) observeLineRenderer.enabled = false;
        UpdateCommandHUD();
    }

    private void PruneSelectedSoldiers()
    {
        int before = selectedSoldiers.Count;
        selectedSoldiers.RemoveAll(s => s == null || s.IsDead || !s.gameObject.activeInHierarchy);
        if (before != selectedSoldiers.Count)
        {
            selectedSet.Clear();
            selectedSet.UnionWith(selectedSoldiers);
            UpdateCommandHUD();
        }
    }

    private void UpdateCommandHUD()
    {
        if (Player_UI.Instance == null) return;
        string hint = "";
        if (pendingCommandMode == ArmyCommandMode.Move) hint = "Linksklick auf Zielposition (Bewegen)";
        else if (pendingCommandMode == ArmyCommandMode.AttackMove) hint = "Linksklick auf Zielgebiet (Angriffsmarsch)";
        else if (pendingCommandMode == ArmyCommandMode.Observe) hint = waitingForObserveSecondPoint ? "Linksklick für 2. Patrouillenpunkt" : "Linksklick für 1. Patrouillenpunkt";
        else if (selectedSoldiers.Count > 0) hint = $"{selectedSoldiers.Count} Einheiten gewählt  |  Rechtsklick / Gedrückt halten: Befehl";

        if (PointerInput.Mobile)
            hint = pendingCommandMode switch
            {
                ArmyCommandMode.Move => "Ziel antippen",
                ArmyCommandMode.AttackMove => "Angriffsziel antippen",
                ArmyCommandMode.Observe => waitingForObserveSecondPoint ? "Zweiten Punkt antippen" : "Ersten Punkt antippen",
                _ => "Ziel halten für Befehl"
            };
        Player_UI.Instance.SetSoldierCommandState(selectedSoldiers.Count > 0, pendingCommandMode, waitingForObserveSecondPoint, hint);
    }

    // ── Selection Box Visual ─────────────────────────────────────────────────

    private void OnGUI()
    {
        if (!isDraggingSelection || dragTexture == null) return;

        float x = Mathf.Min(dragStartScreen.x, dragCurrentScreen.x);
        float y = Mathf.Min(Screen.height - dragStartScreen.y, Screen.height - dragCurrentScreen.y);
        float w = Mathf.Abs(dragCurrentScreen.x - dragStartScreen.x);
        float h = Mathf.Abs(dragCurrentScreen.y - dragStartScreen.y);

        Rect rect = new Rect(x, y, w, h);
        Color prev = GUI.color;

        GUI.color = dragFillColor;
        GUI.DrawTexture(rect, dragTexture);

        GUI.color = dragBorderColor;
        GUI.DrawTexture(new Rect(rect.x, rect.y, rect.width, 2f), dragTexture);
        GUI.DrawTexture(new Rect(rect.x, rect.yMax - 2f, rect.width, 2f), dragTexture);
        GUI.DrawTexture(new Rect(rect.x, rect.y, 2f, rect.height), dragTexture);
        GUI.DrawTexture(new Rect(rect.xMax - 2f, rect.y, 2f, rect.height), dragTexture);

        GUI.color = prev;
    }
}
