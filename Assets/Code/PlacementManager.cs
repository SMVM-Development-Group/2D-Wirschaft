using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using Photon.Pun;

/// <summary>
/// Clean, fast, bug-free Building, Pier-Line, and Ship Placement system.
/// Fixes:
/// - Blocks clicks when pointer is over UI (zero UI click-through!)
/// - O(1) island ownership check via IslandManager.GetIslandIdAt & WarehouseManager (zero 10k-cell BFS per frame!)
/// - Checks requiredResourceType across the FULL multi-tile footprint (fixes 2x2 Farm / Viehhof!)
/// - Re-verifies CanAfford at placement click time & gives audio + toast feedback
/// - Bidirectional Pier-Line dragging with pooled preview quads (zero per-frame material leak!),
///   fog & island ownership checks, and exact valid-cell network sync
/// - Ship placement works on ANY pier cell connected via pier chain to a local island, and allows
///   pier segments >= shipLength (not strictly equal!)
/// - Respects GridManager map bounds & displays live Placement Banner in Player_UI
/// </summary>
public class PlacementManager : MonoBehaviour
{
    public static PlacementManager Instance;

    private BuildingData currentBuilding;
    internal GameObject Preview => ghostParent;
    internal int PreviewWidth => currentOccupiedWidth;
    internal int PreviewDepth => currentOccupiedHeight;
    internal int PreviewAngle => currentRotationDegrees;
    internal bool PreviewValid => isValidPlacement;
    private GameObject ghostParent;
    private readonly List<Renderer> ghostCellRenderers = new List<Renderer>();
    private SpriteRenderer ghostPreviewSprite;
    private Material ghostMaterial;
    private Material ghostRangeMat;

    private bool isPlacing;
    private bool isValidPlacement;
    private string invalidReason = "";
    private int currentRotationDegrees;
    private int currentOccupiedWidth = 1;
    private int currentOccupiedHeight = 1;
    private bool shipFlip180;
    private bool isRightMouseDown;
    private Vector2 rightDownScreen;

    // Pier drag state
    private bool isDraggingPier;
    private Vector2Int pierDragStart;
    private Vector2Int pierDragEnd;
    private readonly List<GameObject> pierPreviewPool = new List<GameObject>();
    internal IReadOnlyList<GameObject> PierPreviews => pierPreviewPool;
    internal bool ValidPierPreview(Vector2Int cell) => validSet.Contains(cell);
    private Material pierValidMat;
    private Material pierInvalidMat;

    // Touch placement state
    private bool hasTouchPreview;
    private Vector2 touchPreviewCenter;
    private bool isTouchDown;
    private bool touchStartedOnUI;
    private bool touchMovedBeyondTap;
    private int activeTouchId = -1;
    private Vector2 touchDownScreen;

    private Camera mainCamera;

    public bool RepeatPlacement { get; set; }
    public bool IsPlacing => isPlacing;
    public bool IsDraggingPier => isDraggingPier;
    public BuildingData CurrentBuilding => currentBuilding;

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

        Shader s = UITheme.FindSafeShader("Sprites/Default", "Unlit/Texture");
        ghostMaterial = new Material(s);
        ghostRangeMat = new Material(s);
        pierValidMat = new Material(s) { color = new Color(0.25f, 0.92f, 0.45f, 0.55f) };
        pierInvalidMat = new Material(s) { color = new Color(0.95f, 0.28f, 0.28f, 0.55f) };
    }

    private void Start()
    {
        mainCamera = Camera.main;
    }

    private void OnDestroy()
    {
        if (ghostMaterial != null) Destroy(ghostMaterial);
        if (ghostRangeMat != null) Destroy(ghostRangeMat);
        if (pierValidMat != null) Destroy(pierValidMat);
        if (pierInvalidMat != null) Destroy(pierInvalidMat);
        if (Instance == this) Instance = null;
    }

    // Auto builds exactly one object through the normal construction/network pipeline.
    // Only islands with a completed, registered local warehouse are searched.
    public bool TryAutoBuild(BuildingData data)
    {
        if (data == null || WarehouseManager.Instance == null || ResourceManager.Instance == null ||
            BuildingManager.Instance == null) return false;
        if (data.isWarehouseType)
            return AutoBuildFailed("Neue Inseln müssen per Lagerhaus manuell erschlossen werden.");
        if (!ResourceManager.Instance.CanAfford(data.woodCost, data.stoneCost, data.ironCost, data.goldCost))
            return AutoBuildFailed("Nicht genug Rohstoffe.");

        if (ShipSailingMode.Instance != null && ShipSailingMode.Instance.IsActive())
            ShipSailingMode.Instance.DisableSailingMode();
        CancelPlacement(silent: true);
        currentBuilding = data;
        Vector2 focus = mainCamera != null ? (Vector2)mainCamera.transform.position : Vector2.zero;
        float bestScore = float.PositiveInfinity;
        Vector2 best = Vector2.zero;
        int bestW = Mathf.Max(1, data.width), bestH = Mathf.Max(1, data.height), bestRot = 0;
        var owned = new Dictionary<int, Vector2>();
        foreach (var warehouse in WarehouseManager.Instance.LocalWarehouses)
        {
            if (!warehouse || !warehouse.isLocal) continue;
            int island = IslandManager.GetIslandIdAt(warehouse.transform.position);
            if (island >= 0) owned[island] = warehouse.transform.position;
        }
        int focusIsland = IslandManager.GetIslandIdAt(focus);
        float IslandPenalty(int island) => owned.ContainsKey(focusIsland) && island != focusIsland ? 10000f : 0f;
        void Consider(Vector2 center, int w, int h, int rotation, float score)
        {
            if (score > bestScore || (score == bestScore &&
                (center.x > best.x || (center.x == best.x && center.y >= best.y)))) return;
            bestScore = score; best = center; bestW = w; bestH = h; bestRot = rotation;
        }
        if (data.placementRule == PlacementRule.Ship)
        {
            int length = Mathf.Max(data.width, data.height), width = Mathf.Max(1, Mathf.Min(data.width, data.height));
            foreach (var pier in BuildingManager.GetStegPositions())
            {
                int island = BuildingManager.GetPierConnectedIslandId(pier);
                if (!owned.ContainsKey(island)) continue;
                if (TryFindBestShipPlacement(pier, length, width, out Vector2 center, out int rot, out int w, out int h))
                    Consider(center, w, h, rot, IslandPenalty(island) + Vector2.Distance(center, focus) -
                        CountBroadsidePierContacts(center, w, h) * 2f);
            }
        }
        else if (data.placementRule == PlacementRule.Pier)
        {
            // Make a single pier tile; prefer extending an existing owned pier.
            var tested = new HashSet<Vector2Int>();
            void TestPier(Vector2Int cell, int island, bool extension)
            {
                if (!tested.Add(cell)) return;
                if (EvaluatePierLine(new List<Vector2Int> { cell }).Count == 0) return;
                Consider(cell, 1, 1, 0, IslandPenalty(island) + Vector2.Distance(cell, focus) +
                    Vector2.Distance(cell, owned[island]) * .25f - (extension ? 12f : 0f));
            }
            foreach (var pier in BuildingManager.GetStegPositions())
            {
                int island = BuildingManager.GetPierConnectedIslandId(pier);
                if (!owned.ContainsKey(island)) continue;
                foreach (var dir in directions) TestPier(pier + dir, island, true);
            }
            foreach (var pair in owned)
            {
                var cells = IslandManager.GetIslandCells(pair.Key);
                if (cells == null) continue;
                foreach (var cell in cells)
                    foreach (var dir in directions)
                        if (!IslandManager.IsLand(cell + dir)) TestPier(cell + dir, pair.Key, false);
            }
        }
        else if (data.placementRule == PlacementRule.LandOnly)
        {
            foreach (var pair in owned)
            {
                var cells = IslandManager.GetIslandCells(pair.Key);
                if (cells == null) continue;
                foreach (var cell in cells)
                {
                    if (BuildingManager.IsOccupied(cell) || !FogProjector.IsExplored(cell)) continue;
                    for (int orientation = 0; orientation < (data.width == data.height ? 1 : 2); orientation++)
                    {
                        int w = Mathf.Max(1, orientation == 0 ? data.width : data.height);
                        int h = Mathf.Max(1, orientation == 0 ? data.height : data.width);
                        Vector2 center = (Vector2)cell + new Vector2((w - 1) * .5f, (h - 1) * .5f);
                        if (!ValidateStandardPlacement(center, w, h, out _)) continue;
                        int matching = 0, unrelated = 0, freeAccess = 0, coast = 0;
                        bool sameIsland = true;
                        for (int x = -1; x <= w; x++)
                        for (int y = -1; y <= h; y++)
                        {
                            Vector2Int tile = cell + new Vector2Int(x, y);
                            bool inside = x >= 0 && x < w && y >= 0 && y < h;
                            if (inside)
                            {
                                if (IslandManager.GetIslandIdAt(tile) != pair.Key) sameIsland = false;
                                ResourceType res = IslandManager.GetResourceType(tile);
                                if (res != ResourceType.None)
                                {
                                    if (res == data.requiredResourceType) matching++;
                                    else unrelated++;
                                }
                            }
                            else if ((x >= 0 && x < w) || (y >= 0 && y < h))
                            {
                                if (BuildingManager.IsStegAt(tile)) freeAccess++;
                                else if (!IslandManager.IsLand(tile)) coast++;
                                else if (!BuildingManager.IsOccupied(tile)) freeAccess++;
                            }
                        }
                        if (!sameIsland || freeAccess == 0) continue;
                        float score = IslandPenalty(pair.Key) + Vector2.Distance(center, pair.Value) * .9f +
                            Vector2.Distance(center, focus) * .20f + unrelated * 100f - matching * 10f +
                            coast * 2f - Mathf.Min(freeAccess, 4) * 1.5f;
                        Consider(center, w, h, orientation * 90, score);
                    }
                }
            }
        }
        if (float.IsPositiveInfinity(bestScore))
        {
            CancelPlacement(silent: true);
            return AutoBuildFailed("Kein geeigneter erkundeter Bauplatz auf einer eigenen Insel gefunden.");
        }

        // Final validation and commit happen synchronously, with normal costs and network events.
        currentOccupiedWidth = bestW; currentOccupiedHeight = bestH; currentRotationDegrees = bestRot;
        if (data.placementRule == PlacementRule.Pier)
        {
            int before = PlacedPierTiles;
            BuildPierLine(EvaluatePierLine(new List<Vector2Int> { BuildingManager.ToGrid(best) }));
            CancelPlacement(silent: true);
            if (PlacedPierTiles == before) return AutoBuildFailed("Steg konnte nicht gebaut werden.");
        }
        else
        {
            bool valid = data.placementRule == PlacementRule.Ship
                ? IsValidShipFootprint(best, bestW, bestH)
                : ValidateStandardPlacement(best, bestW, bestH, out _);
            if (!valid)
            {
                CancelPlacement(silent: true);
                return AutoBuildFailed("Der Bauplatz ist nicht mehr frei.");
            }
            bool built = ConfirmStandardBuildingPlacement(best);
            CancelPlacement(silent: true);
            if (!built) return AutoBuildFailed("Gebäude konnte nicht gebaut werden.");
        }
        if (mainCamera != null)
        {
            Vector3 viewport = IslesView.Viewport(mainCamera, best);
            if (viewport.x < 0f || viewport.x > 1f || viewport.y < 0f || viewport.y > 1f)
                NotificationManager.Instance?.NotifyAt("auto_build_" + data.buildingName,
                    UITheme.GetLocalizedBuildingName(data) + ": Bau gestartet. Antippen zum Bauplatz.",
                    best, 2f, NotificationType.Success);
        }
        return true;
    }

    private bool AutoBuildFailed(string reason)
    {
        NotificationManager.Instance?.Notify("auto_build_failed", reason, 3f, NotificationType.Warning);
        AudioManager.Instance?.PlayErrorSound();
        return false;
    }

    public void StartPlacement(BuildingData data)
    {
        if (data == null) return;

        if (ResourceManager.Instance != null &&
            !ResourceManager.Instance.CanAfford(data.woodCost, data.stoneCost, data.ironCost, data.goldCost))
        {
            NotificationManager.Instance?.Notify(
                "cant_afford",
                $"Nicht genug Rohstoffe für {UITheme.GetLocalizedBuildingName(data)}!",
                3f,
                NotificationType.Warning);
            AudioManager.Instance?.PlayErrorSound();
            return;
        }

        // Cancel any active sailing mode or command mode cleanly
        if (ShipSailingMode.Instance != null && ShipSailingMode.Instance.IsActive())
            ShipSailingMode.Instance.DisableSailingMode();

        CancelPlacement(silent: true);

        currentBuilding = data;
        isPlacing = true;
        currentRotationDegrees = 0;
        shipFlip180 = false;
        hasTouchPreview = false;
        isTouchDown = false;
        touchMovedBeyondTap = false;
        if (data.placementRule == PlacementRule.Ship)
        {
            // Ship sprites are vertical (+Y bow), so start vertically aligned (shipWid x shipLen, 0 deg)
            currentOccupiedWidth = Mathf.Max(1, Mathf.Min(data.width, data.height));
            currentOccupiedHeight = Mathf.Max(1, Mathf.Max(data.width, data.height));
        }
        else
        {
            currentOccupiedWidth = Mathf.Max(1, data.width);
            currentOccupiedHeight = Mathf.Max(1, data.height);
        }

        if (data.placementRule != PlacementRule.Pier)
        {
            CreateGhostVisual(currentOccupiedWidth, currentOccupiedHeight);
            if (PointerInput.Mobile && !hasTouchPreview && ghostParent != null) ghostParent.SetActive(false);
        }

        Player_UI.Instance?.ShowPlacementBanner(data);
        AudioManager.Instance?.PlaySelectSound();
    }

    public void CancelPlacement(bool silent = false)
    {
        isPlacing = false;
        RepeatPlacement = false;
        currentBuilding = null;
        isDraggingPier = false;
        isRightMouseDown = false;
        hasTouchPreview = false;
        isTouchDown = false;
        activeTouchId = -1;
        HidePierPreview();

        if (ghostParent != null)
        {
            Destroy(ghostParent);
            ghostParent = null;
        }
        ghostPreviewSprite = null;
        ghostCellRenderers.Clear();

        Player_UI.Instance?.HidePlacementBanner();
        if (!silent) AudioManager.Instance?.PlaySelectSound();
    }

    public void RotateOrFlipCurrent()
    {
        if (!isPlacing || currentBuilding == null || currentBuilding.placementRule == PlacementRule.Pier) return;

        if (currentBuilding.placementRule == PlacementRule.Ship)
        {
            shipFlip180 = !shipFlip180;
            if (hasTouchPreview && mainCamera != null)
            {
                UpdateShipPreviewAt(touchPreviewCenter);
            }
        }
        else
        {
            currentRotationDegrees = (currentRotationDegrees + 90) % 360;
            int tmp = currentOccupiedWidth;
            currentOccupiedWidth = currentOccupiedHeight;
            currentOccupiedHeight = tmp;
            CreateGhostVisual(currentOccupiedWidth, currentOccupiedHeight);
            if (PointerInput.Mobile && !hasTouchPreview && ghostParent != null) ghostParent.SetActive(false);
            if (hasTouchPreview)
            {
                touchPreviewCenter = SnapCenter(touchPreviewCenter, currentOccupiedWidth, currentOccupiedHeight);
                if (ghostParent != null)
                    ghostParent.transform.position = new Vector3(touchPreviewCenter.x, touchPreviewCenter.y, -0.3f);
                isValidPlacement = ValidateStandardPlacement(touchPreviewCenter, currentOccupiedWidth, currentOccupiedHeight, out invalidReason);
                UpdateGhostColor(isValidPlacement);
            }
        }
    }

    public void ConfirmCurrentPlacement()
    {
        if (!isPlacing || currentBuilding == null || currentBuilding.placementRule == PlacementRule.Pier) return;
        if (!hasTouchPreview && PointerInput.Mobile)
        {
            NotificationManager.Instance?.Notify("place_first", "Tippe zuerst einen Bauplatz an.", 2f, NotificationType.Info);
            return;
        }
        if (!hasTouchPreview && mainCamera != null)
        {
            Vector3 centerWorld = mainCamera.transform.position;
            centerWorld.z = 0f;
            touchPreviewCenter = currentBuilding.placementRule == PlacementRule.Ship
                ? (Vector2)centerWorld
                : SnapCenter(centerWorld, currentOccupiedWidth, currentOccupiedHeight);
            hasTouchPreview = true;
        }

        if (currentBuilding.placementRule == PlacementRule.Ship)
        {
            UpdateShipPreviewAt(touchPreviewCenter);
            if (isValidPlacement) ConfirmStandardBuildingPlacement(touchPreviewCenter);
            else
            {
                NotificationManager.Instance?.Notify("ship_invalid", invalidReason, 3f, NotificationType.Warning);
                AudioManager.Instance?.PlayErrorSound();
            }
        }
        else
        {
            isValidPlacement = ValidateStandardPlacement(touchPreviewCenter, currentOccupiedWidth, currentOccupiedHeight, out invalidReason);
            if (isValidPlacement) ConfirmStandardBuildingPlacement(touchPreviewCenter);
            else
            {
                NotificationManager.Instance?.Notify("invalid_place", string.IsNullOrEmpty(invalidReason) ? "Hier kann nicht gebaut werden." : invalidReason, 2.5f, NotificationType.Warning);
                AudioManager.Instance?.PlayErrorSound();
            }
        }
    }

    private void Update()
    {
        if (Voyage.Loading || (Player_UI.Instance != null && Player_UI.Instance.IsBlockingModalOpen))
        {
            isTouchDown = false;
            if (isDraggingPier) { isDraggingPier = false; HidePierPreview(); }
            return;
        }
        if (!isPlacing || currentBuilding == null) return;
        if (Mouse.current == null && Touchscreen.current == null) return;
        if (mainCamera == null) mainCamera = Camera.main;
        if (mainCamera == null) return;

        // Escape cancels placement immediately (consuming Escape so Pause doesn't also open)
        if (!UITheme.WasEscapeConsumedThisFrame && Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame)
        {
            UITheme.ConsumeEscapeThisFrame();
            CancelPlacement();
            return;
        }

        // Right-click cancels placement ONLY on a clean click (<= 8px drag) so right-drag camera pan works!
        if (Mouse.current != null && !PointerInput.Mobile)
        {
            if (Mouse.current.rightButton.wasPressedThisFrame)
            {
                isRightMouseDown = true;
                rightDownScreen = Mouse.current.position.ReadValue();
            }
            else if (isRightMouseDown && Mouse.current.rightButton.wasReleasedThisFrame)
            {
                isRightMouseDown = false;
                if (Vector2.Distance(rightDownScreen, Mouse.current.position.ReadValue()) <= 8f)
                {
                    CancelPlacement();
                    return;
                }
            }

            // On touchscreen laptops, moving the mouse immediately hands control back from touch preview
            if (hasTouchPreview && Mouse.current.delta.ReadValue().sqrMagnitude > 2f)
            {
                hasTouchPreview = false;
            }
        }

        // Rotate normal buildings with R (or flip ship bow 180 deg with R!)
        if (currentBuilding.placementRule != PlacementRule.Pier &&
            Keyboard.current != null && Keyboard.current.rKey.wasPressedThisFrame &&
            !UITheme.IsTypingInInputField())
        {
            RotateOrFlipCurrent();
        }

        if (HandleTouchPlacement()) return;
        if (PointerInput.Mobile || Mouse.current == null) return;

        // Hide ghost & skip world clicks while pointer is over UI!
        bool overUI = UITheme.IsPointerOverUI();
        if (ghostParent != null) ghostParent.SetActive(!overUI);
        if (overUI) return;

        Vector3 mouseWorld = IslesView.Pointer(mainCamera, Mouse.current.position.ReadValue());
        mouseWorld.z = 0f;

        if (currentBuilding.placementRule == PlacementRule.Pier)
        {
            HandlePierPlacement(mouseWorld);
            return;
        }

        if (currentBuilding.placementRule == PlacementRule.Ship)
        {
            HandleShipPlacement(mouseWorld);
            return;
        }

        // Standard Land/Water building placement
        Vector2 snapped = SnapCenter(mouseWorld, currentOccupiedWidth, currentOccupiedHeight);
        if (ghostParent != null)
        {
            ghostParent.transform.position = new Vector3(snapped.x, snapped.y, -0.3f);
        }

        isValidPlacement = ValidateStandardPlacement(snapped, currentOccupiedWidth, currentOccupiedHeight, out invalidReason);
        UpdateGhostColor(isValidPlacement);

        if (Mouse.current.leftButton.wasPressedThisFrame)
        {
            if (isValidPlacement)
            {
                ConfirmStandardBuildingPlacement(snapped);
            }
            else
            {
                NotificationManager.Instance?.Notify("invalid_place", string.IsNullOrEmpty(invalidReason) ? "Hier kann nicht gebaut werden." : invalidReason, 2.5f, NotificationType.Warning);
                AudioManager.Instance?.PlayErrorSound();
            }
        }
    }

    private bool HandleTouchPlacement()
    {
        if (Touchscreen.current == null) return false;

        if (PointerInput.MultiTouchThisFrame())
        {
            // Multi-touch pinch: cancel active pier drag or pending tap
            isDraggingPier = false;
            HidePierPreview();
            isTouchDown = false;
            touchMovedBeyondTap = true;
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
            return hasTouchPreview;
        }

        bool overUI = PointerInput.TouchBlockedByUI(touchPos, touchId, began);
        Vector3 touchWorld = IslesView.Pointer(mainCamera, touchPos);
        touchWorld.z = 0f;

        if (currentBuilding.placementRule == PlacementRule.Pier)
        {
            Vector2Int hovered = BuildingManager.ToGrid(touchWorld);

            if (began && !overUI)
            {
                isDraggingPier = true;
                pierDragStart = hovered;
                pierDragEnd = hovered;
                if (!ended && !canceled) return true;
            }

            if (isDraggingPier)
            {
                pierDragEnd = hovered;
                List<Vector2Int> line = GetStraightOrBresenhamLine(pierDragStart, pierDragEnd);
                List<Vector2Int> validCells = EvaluatePierLine(line);
                RenderPierPreview(line, validCells);

                if (ended || canceled)
                {
                    isDraggingPier = false;
                    HidePierPreview();
                    if (ended && !overUI) BuildPierLine(validCells);
                }
            }
            return true;
        }

        // Standard building or Ship: tap to position preview; tap valid preview again (or tap "Bauen" button) to build!
        if (began)
        {
            isTouchDown = true;
            activeTouchId = touchId;
            touchStartedOnUI = overUI;
            touchMovedBeyondTap = overUI;
            touchDownScreen = Touchscreen.current.primaryTouch.startPosition.ReadValue();
            if (!ended && !canceled) return true;
        }

        if (isTouchDown && touchId == activeTouchId)
        {
            if (Vector2.Distance(touchDownScreen, touchPos) >= PointerInput.TapMoveThresholdPx)
                touchMovedBeyondTap = true;

            if (ended || canceled)
            {
                bool validTap = ended && !touchStartedOnUI && !overUI && !touchMovedBeyondTap;
                isTouchDown = false;
                activeTouchId = -1;

                if (validTap)
                {
                    if (currentBuilding.placementRule == PlacementRule.Ship)
                    {
                        Vector2 prevCenter = touchPreviewCenter;
                        bool wasValid = hasTouchPreview && isValidPlacement;
                        UpdateShipPreviewAt(touchWorld);
                        if (wasValid && isValidPlacement && Vector2.Distance(prevCenter, touchPreviewCenter) < 1.5f)
                        {
                            ConfirmStandardBuildingPlacement(touchPreviewCenter);
                        }
                    }
                    else
                    {
                        Vector2 snapped = SnapCenter(touchWorld, currentOccupiedWidth, currentOccupiedHeight);
                        bool sameSpot = hasTouchPreview && Vector2.Distance(touchPreviewCenter, snapped) < 0.6f;
                        touchPreviewCenter = snapped;
                        hasTouchPreview = true;
                        if (ghostParent != null)
                        {
                            ghostParent.SetActive(true);
                            ghostParent.transform.position = new Vector3(snapped.x, snapped.y, -0.3f);
                        }
                        isValidPlacement = ValidateStandardPlacement(snapped, currentOccupiedWidth, currentOccupiedHeight, out invalidReason);
                        UpdateGhostColor(isValidPlacement);

                        if (sameSpot)
                        {
                            if (isValidPlacement) ConfirmStandardBuildingPlacement(snapped);
                            else
                            {
                                NotificationManager.Instance?.Notify("invalid_place", string.IsNullOrEmpty(invalidReason) ? "Hier kann nicht gebaut werden." : invalidReason, 2.5f, NotificationType.Warning);
                                AudioManager.Instance?.PlayErrorSound();
                            }
                        }
                    }
                }
            }
        }

        return true;
    }

    private void UpdateShipPreviewAt(Vector3 worldPos)
    {
        int shipLen = Mathf.Max(currentBuilding.width, currentBuilding.height);
        int shipWid = Mathf.Min(currentBuilding.width, currentBuilding.height);
        Vector2Int hovered = BuildingManager.ToGrid(worldPos);

        bool found = TryFindBestShipPlacement(hovered, shipLen, shipWid, out Vector2 bestCenter, out int bestRot, out int bestW, out int bestH);
        if (!found)
        {
            bestW = shipWid;
            bestH = shipLen;
            bestRot = shipFlip180 ? 180 : 0;
            bestCenter = SnapCenter(worldPos, bestW, bestH);
            invalidReason = "Schiffe müssen im Wasser direkt neben einem eigenen Steg gebaut werden!";
        }
        else
        {
            if (shipFlip180) bestRot = (bestRot + 180) % 360;
            invalidReason = "";
        }

        if (bestW != currentOccupiedWidth || bestH != currentOccupiedHeight || bestRot != currentRotationDegrees)
        {
            currentOccupiedWidth = bestW;
            currentOccupiedHeight = bestH;
            currentRotationDegrees = bestRot;
            CreateGhostVisual(currentOccupiedWidth, currentOccupiedHeight);
            if (PointerInput.Mobile && !hasTouchPreview && ghostParent != null) ghostParent.SetActive(false);
        }

        if (ghostParent != null)
        {
            ghostParent.SetActive(true);
            ghostParent.transform.position = new Vector3(bestCenter.x, bestCenter.y, -0.3f);
        }

        touchPreviewCenter = bestCenter;
        hasTouchPreview = true;
        isValidPlacement = found;
        UpdateGhostColor(isValidPlacement);
    }

    // ── Standard Building Validation & Confirm ───────────────────────────────

    private bool ValidateStandardPlacement(Vector2 center, int width, int height, out string reason)
    {
        reason = "";
        float halfMap = GridManager.Instance != null ? GridManager.Instance.HalfGridSize - 4f : 340f;

        bool requiresResource = currentBuilding.requiredResourceType != ResourceType.None;
        bool foundRequiredResource = !requiresResource;

        float startX = -(width - 1) / 2f;
        float startY = -(height - 1) / 2f;
        int targetIslandId = -1;

        for (int x = 0; x < width; x++)
        {
            for (int y = 0; y < height; y++)
            {
                Vector2 cell = center + new Vector2(startX + x, startY + y);
                Vector2Int grid = BuildingManager.ToGrid(cell);

                if (Mathf.Abs(grid.x) > halfMap || Mathf.Abs(grid.y) > halfMap)
                {
                    reason = "Außerhalb der Kartenbegrenzung.";
                    return false;
                }

                if (!FogProjector.IsExplored(grid))
                {
                    reason = "Gebiet muss zuerst erkundet werden.";
                    return false;
                }

                if (IslandManager.IsTerrainBlocked(grid))
                {
                    reason = "Auf Seen kann nicht gebaut werden.";
                    return false;
                }
                if (BuildingManager.IsOccupied(grid))
                {
                    reason = "Feld ist bereits belegt.";
                    return false;
                }

                bool isLand = IslandManager.IsLand(grid);
                if (currentBuilding.placementRule == PlacementRule.LandOnly && !isLand)
                {
                    reason = "Muss vollständig auf Land gebaut werden.";
                    return false;
                }
                if (currentBuilding.placementRule == PlacementRule.WaterOnly && isLand)
                {
                    reason = "Muss auf Wasser gebaut werden.";
                    return false;
                }

                if (isLand)
                {
                    int islandId = IslandManager.GetIslandIdAt(grid);
                    if (targetIslandId < 0) targetIslandId = islandId;
                }

                if (currentBuilding.isWarehouseType && IslandManager.GetResourceType(grid) != ResourceType.None)
                {
                    reason = "Lagerhaus kann nicht auf Rohstoffvorkommen gebaut werden.";
                    return false;
                }

                if (requiresResource && IslandManager.GetResourceType(grid) == currentBuilding.requiredResourceType)
                {
                    foundRequiredResource = true;
                }
            }
        }

        if (!foundRequiredResource)
        {
            reason = $"Benötigt Rohstoffvorkommen ({currentBuilding.requiredResourceType}) unter dem Gebäude!";
            return false;
        }

        // Island ownership check (fast O(1) lookup!)
        if (currentBuilding.placementRule == PlacementRule.LandOnly && WarehouseManager.Instance != null)
        {
            bool ownedByLocal = WarehouseManager.Instance.IsIslandOwnedByLocal(targetIslandId);
            bool ownedByEnemy = WarehouseManager.Instance.IsIslandOwnedByEnemy(targetIslandId);

            if (currentBuilding.isWarehouseType)
            {
                if (ownedByLocal)
                {
                    reason = "Du besitzt auf dieser Insel bereits ein Lagerhaus.";
                    return false;
                }
                if (ownedByEnemy)
                {
                    reason = "Diese Insel gehört einem Gegner — erobere zuerst sein Lagerhaus!";
                    return false;
                }
            }
            else if (!currentBuilding.canBuildOnOtherIslands)
            {
                if (!ownedByLocal)
                {
                    reason = "Du kannst nur auf eigenen Inseln bauen (errichte zuerst ein Lagerhaus).";
                    return false;
                }
            }
        }

        return true;
    }

    private bool ConfirmStandardBuildingPlacement(Vector2 center)
    {
        if (ResourceManager.Instance == null || BuildingManager.Instance == null || currentBuilding == null) return false;

        if (!ResourceManager.Instance.CanAfford(currentBuilding.woodCost, currentBuilding.stoneCost, currentBuilding.ironCost, currentBuilding.goldCost))
        {
            NotificationManager.Instance?.Notify("cant_afford", "Nicht genug Rohstoffe!", 2.5f, NotificationType.Warning);
            AudioManager.Instance?.PlayErrorSound();
            return false;
        }

        int owner = NetEvents.LocalActorNumber;
        int netId = NetEvents.AllocateNetId();

        var spawned = BuildingManager.Instance.SpawnBuilding(
            currentBuilding, center, true, currentRotationDegrees, currentOccupiedWidth, currentOccupiedHeight, owner, netId, false);
        if (!spawned) return false;
        ResourceManager.Instance.SpendResources(currentBuilding.woodCost, currentBuilding.stoneCost, currentBuilding.ironCost, currentBuilding.goldCost);

        if (PhotonNetwork.InRoom)
        {
            NetEvents.RaiseReliable(NetEvents.BuildingSpawn, new object[]
            {
                currentBuilding.buildingName, center, currentRotationDegrees, currentOccupiedWidth, currentOccupiedHeight, owner, netId,
                true // owner sends construction start and finish
            });
        }

        // Hide resource nodes under the blueprint until construction completes
        // (cancelling a 0% blueprint restores the deposit; completing permanently removes & syncs it!)
        float startX = -(currentOccupiedWidth - 1) / 2f;
        float startY = -(currentOccupiedHeight - 1) / 2f;
        for (int x = 0; x < currentOccupiedWidth; x++)
        {
            for (int y = 0; y < currentOccupiedHeight; y++)
            {
                IslandManager.SetResourceNodeHidden(center + new Vector2(startX + x, startY + y), true);
            }
        }

        AudioManager.Instance?.PlayPlacementSound(center);

        // Keep placing if Shift is held and player can still afford it; otherwise exit cleanly
        bool shiftHeld = Keyboard.current != null && (Keyboard.current.leftShiftKey.isPressed || Keyboard.current.rightShiftKey.isPressed);
        if ((!shiftHeld && !RepeatPlacement) || !ResourceManager.Instance.CanAfford(currentBuilding.woodCost, currentBuilding.stoneCost, currentBuilding.ironCost, currentBuilding.goldCost))
        {
            CancelPlacement(silent: true);
        }
        else if (hasTouchPreview)
        {
            hasTouchPreview = false;
            if (ghostParent != null) ghostParent.SetActive(false);
        }
        return true;
    }

    // ── Pier Line Drag Placement ─────────────────────────────────────────────

    private void HandlePierPlacement(Vector3 mouseWorld)
    {
        Vector2Int hovered = BuildingManager.ToGrid(mouseWorld);

        if (Mouse.current.leftButton.wasPressedThisFrame)
        {
            isDraggingPier = true;
            pierDragStart = hovered;
            pierDragEnd = hovered;
        }

        if (isDraggingPier)
        {
            pierDragEnd = hovered;
            List<Vector2Int> line = GetStraightOrBresenhamLine(pierDragStart, pierDragEnd);
            List<Vector2Int> validCells = EvaluatePierLine(line);
            RenderPierPreview(line, validCells);

            if (Mouse.current.leftButton.wasReleasedThisFrame)
            {
                isDraggingPier = false;
                HidePierPreview();
                BuildPierLine(validCells);
            }
        }
        else
        {
            // Show single-cell hover preview before drag starts
            var single = GetStraightOrBresenhamLine(hovered, hovered);
            List<Vector2Int> valid = EvaluatePierLine(single);
            RenderPierPreview(single, valid);
        }
    }

    // Both touch and mouse finish using the preview buffers within the current frame.
    private readonly List<Vector2Int> pierCells = new(60), forwardCells = new(60), backwardCells = new(60);
    private readonly HashSet<Vector2Int> virtualStegs = new(), validSet = new();
    private static readonly Vector2Int[] directions = { Vector2Int.right, Vector2Int.left, Vector2Int.up, Vector2Int.down };
    internal int PlacedPierTiles { get; private set; }

    private List<Vector2Int> EvaluatePierLine(List<Vector2Int> rawCells)
    {
        SimulatePierBuildOrder(rawCells, forwardCells, false);
        if (rawCells.Count == 1 || forwardCells.Count == rawCells.Count) return forwardCells;
        SimulatePierBuildOrder(rawCells, backwardCells, true);
        return backwardCells.Count > forwardCells.Count ? backwardCells : forwardCells;
    }

    private void SimulatePierBuildOrder(List<Vector2Int> ordered, List<Vector2Int> built, bool reverse)
    {
        built.Clear();
        virtualStegs.Clear();
        int woodPerCell = currentBuilding != null ? Mathf.Max(1, currentBuilding.woodCost) : 1;
        int availableWood = Player_UI.Instance != null ? Player_UI.Instance.GetResource("holz") : 0;
        float halfMap = GridManager.Instance != null ? GridManager.Instance.HalfGridSize - 4f : 340f;

        for (int i = 0; i < ordered.Count; i++)
        {
            Vector2Int g = ordered[reverse ? ordered.Count - i - 1 : i];
            if (Mathf.Abs(g.x) > halfMap || Mathf.Abs(g.y) > halfMap) continue;
            if (IslandManager.IsLand(g) || BuildingManager.IsOccupied(g) || virtualStegs.Contains(g)) continue;
            if (!FogProjector.IsExplored(g)) continue;
            if (IsActiveShipBlockingCell(g)) continue;

            bool adjLand = BuildingManager.HasLandAdjacency(g);
            bool adjExistingPier = BuildingManager.HasPierAdjacency(g);
            bool adjVirtual = virtualStegs.Contains(g + Vector2Int.right) || virtualStegs.Contains(g + Vector2Int.left) ||
                              virtualStegs.Contains(g + Vector2Int.up) || virtualStegs.Contains(g + Vector2Int.down);

            if (!adjLand && !adjExistingPier && !adjVirtual) continue;

            // Verify island ownership on anchor cell
            if (adjLand && WarehouseManager.Instance != null)
            {
                bool touchesOwnIsland = false;
                var dirs = directions;
                for (int d = 0; d < 4; d++)
                {
                    int islandId = IslandManager.GetIslandIdAt(g + dirs[d]);
                    if (islandId >= 0 && WarehouseManager.Instance.IsIslandOwnedByLocal(islandId))
                    {
                        touchesOwnIsland = true;
                        break;
                    }
                }
                if (!touchesOwnIsland && !adjExistingPier && !adjVirtual) continue;
            }
            else if (adjExistingPier && !adjVirtual && WarehouseManager.Instance != null)
            {
                int connectedIsland = BuildingManager.GetPierConnectedIslandId(g);
                if (connectedIsland >= 0 && !WarehouseManager.Instance.IsIslandOwnedByLocal(connectedIsland)) continue;
            }

            if ((built.Count + 1) * woodPerCell > availableWood) break;

            virtualStegs.Add(g);
            built.Add(g);
        }

    }

    private void BuildPierLine(List<Vector2Int> validCells)
    {
        if (validCells == null || validCells.Count == 0 || BuildingManager.Instance == null || ResourceManager.Instance == null)
        {
            NotificationManager.Instance?.Notify("pier_invalid", "Steg muss an eigenes Land oder bestehenden Steg angrenzen!", 3f, NotificationType.Warning);
            AudioManager.Instance?.PlayErrorSound();
            return;
        }

        int woodCostPerTile = Mathf.Max(1, currentBuilding.woodCost);
        List<object> syncPayload = new List<object> { NetEvents.LocalActorNumber };
        int placed = 0;

        foreach (Vector2Int cell in validCells)
        {
            if (!ResourceManager.Instance.HasResource("holz", woodCostPerTile)) break;
            if (BuildingManager.Instance.PlaceStegAt(new Vector2(cell.x, cell.y), true, false))
            {
                ResourceManager.Instance.SpendResource("holz", woodCostPerTile);
                syncPayload.Add(cell.x);
                syncPayload.Add(cell.y);
                placed++;
            }
        }

        if (placed > 0)
        {
            PlacedPierTiles += placed;
            AudioManager.Instance?.PlayPlacementSound(new Vector3(validCells[0].x, validCells[0].y, 0f));
            if (PhotonNetwork.InRoom)
            {
                NetEvents.RaiseReliable(NetEvents.PierLine, syncPayload.ToArray());
            }
        }
    }

    private void RenderPierPreview(List<Vector2Int> allCells, List<Vector2Int> validCells)
    {
        validSet.Clear();
        foreach (var cell in validCells) validSet.Add(cell);
        while (pierPreviewPool.Count < allCells.Count)
        {
            GameObject q = new GameObject("PierPreview");
            q.transform.SetParent(transform);
            SpriteRenderer r = q.AddComponent<SpriteRenderer>();
            r.sortingOrder = 32;
            pierPreviewPool.Add(q);
        }

        for (int i = 0; i < pierPreviewPool.Count; i++)
        {
            bool active = i < allCells.Count;
            pierPreviewPool[i].SetActive(active);
            if (!active) continue;

            Vector2Int g = allCells[i];
            pierPreviewPool[i].transform.position = new Vector3(g.x, g.y, -0.32f);
            bool valid = validSet.Contains(g);
            SpriteRenderer renderer = pierPreviewPool[i].GetComponent<SpriteRenderer>();
            renderer.sprite = PierArt.ForCell(g, cell => valid &&
                (validSet.Contains(cell) || BuildingManager.JoinsPierDeck(cell)));
            renderer.color = valid ? pierValidMat.color : pierInvalidMat.color;
        }
    }

    private void HidePierPreview()
    {
        validSet.Clear();
        for (int i = 0; i < pierPreviewPool.Count; i++)
        {
            if (pierPreviewPool[i] != null) pierPreviewPool[i].SetActive(false);
        }
    }

    // ── Ship Placement (Works Along Full Pier Chains & Any Length >= ShipLength) ──

    private void HandleShipPlacement(Vector3 mouseWorld)
    {
        int shipLen = Mathf.Max(currentBuilding.width, currentBuilding.height);
        int shipWid = Mathf.Min(currentBuilding.width, currentBuilding.height);

        // Try horizontal (90 deg) and vertical (0 deg) aligned next to any local pier
        Vector2Int hovered = BuildingManager.ToGrid(mouseWorld);

        bool found = TryFindBestShipPlacement(hovered, shipLen, shipWid, out Vector2 bestCenter, out int bestRot, out int bestW, out int bestH);
        if (!found)
        {
            bestW = shipWid;
            bestH = shipLen;
            bestRot = shipFlip180 ? 180 : 0;
            bestCenter = SnapCenter(mouseWorld, bestW, bestH);
            invalidReason = "Schiffe müssen im Wasser direkt neben einem eigenen Steg gebaut werden!";
        }
        else
        {
            if (shipFlip180) bestRot = (bestRot + 180) % 360;
            invalidReason = "";
        }

        // CRITICAL: set currentRotationDegrees BEFORE CreateGhostVisual AND rebuild whenever rotation OR size changes!
        if (bestW != currentOccupiedWidth || bestH != currentOccupiedHeight || bestRot != currentRotationDegrees)
        {
            currentOccupiedWidth = bestW;
            currentOccupiedHeight = bestH;
            currentRotationDegrees = bestRot;
            CreateGhostVisual(currentOccupiedWidth, currentOccupiedHeight);
            if (PointerInput.Mobile && !hasTouchPreview && ghostParent != null) ghostParent.SetActive(false);
        }

        if (ghostParent != null)
            ghostParent.transform.position = new Vector3(bestCenter.x, bestCenter.y, -0.3f);

        isValidPlacement = found;
        UpdateGhostColor(isValidPlacement);

        if (Mouse.current.leftButton.wasPressedThisFrame)
        {
            if (isValidPlacement)
            {
                ConfirmStandardBuildingPlacement(bestCenter);
            }
            else
            {
                NotificationManager.Instance?.Notify("ship_invalid", invalidReason, 3f, NotificationType.Warning);
                AudioManager.Instance?.PlayErrorSound();
            }
        }
    }

    private bool TryFindBestShipPlacement(Vector2Int nearGrid, int shipLen, int shipWid, out Vector2 bestCenter, out int bestRot, out int bestW, out int bestH)
    {
        bestCenter = Vector2.zero;
        bestRot = 0;
        bestW = shipWid;
        bestH = shipLen;
        float bestScore = float.MaxValue;
        bool found = false;

        // Vertical (w=shipWid, h=shipLen, rot=0/180) and Horizontal (w=shipLen, h=shipWid, rot=90/270)
        (int w, int h, int baseRot)[] configs =
        {
            (shipWid, shipLen, 0),
            (shipLen, shipWid, 90)
        };

        for (int dx = -2; dx <= 2; dx++)
        {
            for (int dy = -2; dy <= 2; dy++)
            {
                Vector2Int anchor = nearGrid + new Vector2Int(dx, dy);
                foreach (var cfg in configs)
                {
                    Vector2 center = SnapCenter(new Vector2(anchor.x, anchor.y), cfg.w, cfg.h);
                    if (!IsValidShipFootprint(center, cfg.w, cfg.h)) continue;

                    // Prefer broadside docking parallel to the pier!
                    int broadsideContacts = CountBroadsidePierContacts(center, cfg.w, cfg.h);
                    float dist = Vector2.Distance(center, nearGrid);
                    float score = dist - broadsideContacts * 0.65f;
                    if (score < bestScore)
                    {
                        bestScore = score;
                        bestCenter = center;
                        bestRot = ChooseOpenWaterBowRotation(center, cfg.w, cfg.h, cfg.baseRot);
                        bestW = cfg.w;
                        bestH = cfg.h;
                        found = true;
                    }
                }
            }
        }

        return found;
    }

    private int CountBroadsidePierContacts(Vector2 center, int w, int h)
    {
        float startX = -(w - 1) / 2f;
        float startY = -(h - 1) / 2f;
        int contacts = 0;
        bool horizontal = w > h;

        for (int x = 0; x < w; x++)
        {
            for (int y = 0; y < h; y++)
            {
                Vector2Int g = BuildingManager.ToGrid(center + new Vector2(startX + x, startY + y));
                if (horizontal)
                {
                    if (BuildingManager.IsStegAt(g + Vector2Int.up) || BuildingManager.IsStegAt(g + Vector2Int.down)) contacts++;
                }
                else
                {
                    if (BuildingManager.IsStegAt(g + Vector2Int.left) || BuildingManager.IsStegAt(g + Vector2Int.right)) contacts++;
                }
            }
        }
        return contacts;
    }

    /// <summary>
    /// Automatically points the ship's bow (+Y at 0 deg) toward open water rather than into land!
    /// </summary>
    private int ChooseOpenWaterBowRotation(Vector2 center, int w, int h, int baseRot)
    {
        int rotA = baseRot;
        int rotB = (baseRot + 180) % 360;

        Vector2 dirA = rotA == 0 ? Vector2.up : (rotA == 90 ? Vector2.left : (rotA == 180 ? Vector2.down : Vector2.right));
        Vector2 dirB = -dirA;

        int waterA = 0, waterB = 0;
        float probeStart = Mathf.Max(w, h) * 0.5f + 1f;
        for (int step = 0; step < 5; step++)
        {
            Vector2 pA = center + dirA * (probeStart + step);
            Vector2 pB = center + dirB * (probeStart + step);
            if (!IslandManager.IsLand(pA) && !BuildingManager.IsOccupied(pA)) waterA++;
            if (!IslandManager.IsLand(pB) && !BuildingManager.IsOccupied(pB)) waterB++;
        }

        return waterB > waterA ? rotB : rotA;
    }

    private static bool IsActiveShipBlockingCell(Vector2Int cell)
    {
        Vector2 p = new Vector2(cell.x, cell.y);
        for (int i = 0; i < Ship.ActiveShips.Count; i++)
        {
            Ship sh = Ship.ActiveShips[i];
            if (sh == null || !sh.HasLeftDock) continue;
            if (Vector2.SqrMagnitude((Vector2)sh.transform.position - p) < 2.25f) return true;
        }
        return false;
    }

    private bool IsValidShipFootprint(Vector2 center, int w, int h)
    {
        float halfMap = GridManager.Instance != null ? GridManager.Instance.HalfGridSize - 4f : 340f;
        float startX = -(w - 1) / 2f;
        float startY = -(h - 1) / 2f;
        bool adjacentToOwnPier = false;
        var dirs = directions;

        for (int x = 0; x < w; x++)
        {
            for (int y = 0; y < h; y++)
            {
                Vector2Int g = BuildingManager.ToGrid(center + new Vector2(startX + x, startY + y));
                if (Mathf.Abs(g.x) > halfMap || Mathf.Abs(g.y) > halfMap) return false;
                if (!FogProjector.IsExplored(g)) return false;
                if (IslandManager.IsLand(g) || BuildingManager.IsOccupied(g)) return false;
                if (IsActiveShipBlockingCell(g)) return false;

                if (!adjacentToOwnPier)
                {
                    for (int d = 0; d < 4; d++)
                    {
                        Vector2Int n = g + dirs[d];
                        if (BuildingManager.IsStegAt(n))
                        {
                            int islandId = BuildingManager.GetPierConnectedIslandId(n);
                            if (islandId >= 0 && (WarehouseManager.Instance == null || WarehouseManager.Instance.IsIslandOwnedByLocal(islandId)))
                            {
                                adjacentToOwnPier = true;
                                break;
                            }
                        }
                    }
                }
            }
        }

        return adjacentToOwnPier;
    }

    // ── Helpers ──────────────────────────────────────────────────────────────

    private Vector2 SnapCenter(Vector2 worldPos, int w, int h)
    {
        float x = (w % 2 == 0) ? (Mathf.Floor(worldPos.x) + 0.5f) : Mathf.Round(worldPos.x);
        float y = (h % 2 == 0) ? (Mathf.Floor(worldPos.y) + 0.5f) : Mathf.Round(worldPos.y);
        return new Vector2(x, y);
    }

    private void CreateGhostVisual(int w, int h)
    {
        if (ghostParent != null) Destroy(ghostParent);
        ghostCellRenderers.Clear();
        ghostPreviewSprite = null;

        ghostParent = new GameObject("PlacementGhost");
        float startX = -(w - 1) / 2f;
        float startY = -(h - 1) / 2f;

        for (int x = 0; x < w; x++)
        {
            for (int y = 0; y < h; y++)
            {
                GameObject quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
                quad.transform.SetParent(ghostParent.transform, false);
                quad.transform.localPosition = new Vector3(startX + x, startY + y, 0f);
                quad.transform.localScale = new Vector3(0.95f, 0.95f, 1f);
                Destroy(quad.GetComponent<MeshCollider>());
                Renderer r = quad.GetComponent<Renderer>();
                r.sharedMaterial = ghostMaterial;
                r.sortingOrder = 35;
                ghostCellRenderers.Add(r);
            }
        }

        // Aspect-preserving translucent sprite preview centered on footprint!
        Sprite previewSpr = ResolvePreviewSprite(currentBuilding);
        if (previewSpr != null)
        {
            GameObject previewObj = new GameObject("GhostSpritePreview");
            previewObj.transform.SetParent(ghostParent.transform, false);
            previewObj.transform.localPosition = new Vector3(0f, 0f, -0.02f);
            previewObj.transform.localRotation = Quaternion.Euler(0f, 0f, currentRotationDegrees);

            ghostPreviewSprite = previewObj.AddComponent<SpriteRenderer>();
            ghostPreviewSprite.sprite = previewSpr;
            ghostPreviewSprite.sortingOrder = 36;

            // Use the EXACT same unrotated footprint formula as BuildingManager.SpawnBuilding
            // so vertical ship sprites fit 100% identically in preview and when placed!
            int rot = Mathf.RoundToInt(Mathf.Repeat(currentRotationDegrees, 360f));
            float unrotW = (rot == 90 || rot == 270) ? h : w;
            float unrotH = (rot == 90 || rot == 270) ? w : h;
            Vector2 sz = previewSpr.bounds.size;
            float uni = Mathf.Min(
                sz.x > 0.01f ? unrotW / sz.x : 1f,
                sz.y > 0.01f ? unrotH / sz.y : 1f);
            previewObj.transform.localScale = new Vector3(uni, uni, 1f);
        }

        // Defense Tower live attack range preview ring!
        if (currentBuilding != null && currentBuilding.isDefenseTower)
        {
            float range = currentBuilding.towerRange > 0f ? currentBuilding.towerRange : 9.5f;
            GameObject ringGO = new GameObject("TowerRangePreview");
            ringGO.transform.SetParent(ghostParent.transform, false);
            ringGO.transform.localPosition = new Vector3(0f, 0f, -0.01f);
            LineRenderer lr = ringGO.AddComponent<LineRenderer>();
            lr.useWorldSpace = false;
            lr.loop = true;
            const int segs = 56;
            lr.positionCount = segs;
            lr.startWidth = 0.14f;
            lr.endWidth = 0.14f;
            lr.sharedMaterial = ghostRangeMat;
            lr.startColor = new Color(0.95f, 0.78f, 0.30f, 0.65f);
            lr.endColor = new Color(0.95f, 0.78f, 0.30f, 0.65f);
            lr.sortingOrder = 34;
            for (int i = 0; i < segs; i++)
            {
                float a = (i / (float)segs) * Mathf.PI * 2f;
                lr.SetPosition(i, new Vector3(Mathf.Cos(a) * range, Mathf.Sin(a) * range, 0f));
            }
        }
    }

    private static Sprite ResolvePreviewSprite(BuildingData data)
    {
        if (data == null) return null;
        Sprite art = SettlementArt.For(data);
        if (art) return art;
        if (data.isWarehouseType)
        {
            Sprite wh = UITheme.LoadCachedSprite("warehouse_texture");
            if (wh != null) return wh;
        }
        if (data.prefab != null)
        {
            SpriteRenderer sr = data.prefab.GetComponentInChildren<SpriteRenderer>();
            if (sr != null && sr.sprite != null) return sr.sprite;
        }
        return null;
    }

    private void UpdateGhostColor(bool valid)
    {
        float pulse = 0.90f + 0.10f * Mathf.Sin(Time.unscaledTime * 5.2f);
        if (ghostMaterial != null)
        {
            ghostMaterial.color = valid
                ? new Color(0.22f, 0.92f, 0.45f, 0.42f * pulse)
                : new Color(0.95f, 0.25f, 0.25f, 0.48f * pulse);
        }
        if (ghostRangeMat != null)
        {
            ghostRangeMat.color = valid
                ? new Color(0.96f, 0.80f, 0.32f, 0.68f * pulse)
                : new Color(0.96f, 0.30f, 0.30f, 0.55f);
        }
        if (ghostPreviewSprite != null)
        {
            ghostPreviewSprite.color = valid
                ? new Color(0.84f, 1.00f, 0.88f, 0.74f)
                : new Color(1.00f, 0.55f, 0.55f, 0.65f);
        }
    }

    private List<Vector2Int> GetStraightOrBresenhamLine(Vector2Int start, Vector2Int end)
    {
        var cells = pierCells;
        cells.Clear();
        int dx = end.x - start.x;
        int dy = end.y - start.y;

        // Snap pier lines to cardinal axes (cleaner & more intuitive for docks!)
        if (Mathf.Abs(dx) >= Mathf.Abs(dy)) end.y = start.y;
        else end.x = start.x;

        int x = start.x, y = start.y;
        int sx = x < end.x ? 1 : -1;
        int sy = y < end.y ? 1 : -1;
        int safety = 0;

        while (safety++ < 60)
        {
            cells.Add(new Vector2Int(x, y));
            if (x == end.x && y == end.y) break;
            if (x != end.x) x += sx;
            else if (y != end.y) y += sy;
        }
        return cells;
    }
}
