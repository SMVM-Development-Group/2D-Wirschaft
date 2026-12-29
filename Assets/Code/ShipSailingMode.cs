using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Clean water-destination selector for sailing ships.
/// Fixes:
/// - Blocks clicks over UI (UITheme.IsPointerOverUI())
/// - Null-checks Camera.main & Mouse.current
/// - Disables immediately after valid click (no 0.5s double-click window!)
/// </summary>
public class ShipSailingMode : MonoBehaviour
{
    public static ShipSailingMode Instance { get; private set; }

    public Color sailIndicatorColor = new Color(0.28f, 0.84f, 1f, 0.85f);
    public float indicatorSize = 1.45f;
    public float maxClickDistance = 600f;

    private Ship targetShip;
    private bool isActive;
    public bool IsPierAttack { get; private set; }
    private GameObject indicatorObj;
    private SpriteRenderer indicatorSr;
    private LineRenderer ringLine;
    private LineRenderer previewRouteLine;
    private Material indicatorMat;

    private bool isRightMouseDown;
    private Vector2 rightDownScreen;
    private Vector2Int lastHoverRawGrid = new Vector2Int(int.MinValue, int.MinValue);
    private Vector2Int cachedSnappedWaterGrid;

    private bool isTouchDown;
    private bool touchStartedOnUI;
    private bool touchMoved;
    private int activeTouchId = -1;
    private Vector2 touchDownScreen;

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

    private void OnDestroy()
    {
        if (indicatorMat != null) Destroy(indicatorMat);
        if (Instance == this) Instance = null;
    }

    public bool IsActive() => isActive;
    public Ship GetTargetShip() => targetShip;

    public void EnableSailingMode(Ship ship, bool attackPier = false)
    {
        if (ship == null || !ship.isLocal || !ship.IsConstructed()) return;
        PlacementManager.Instance?.CancelPlacement(silent: true);

        IsPierAttack = attackPier;
        targetShip = ship;
        isActive = true;
        isRightMouseDown = false;
        lastHoverRawGrid = new Vector2Int(int.MinValue, int.MinValue);
        EnsureIndicator();
        if (indicatorObj != null) indicatorObj.SetActive(true);
        if (previewRouteLine != null) previewRouteLine.enabled = true;

        NotificationManager.Instance?.Notify("sail_mode", attackPier ? "Angriff: Sichtbaren fremden Steg antippen oder anklicken." : PointerInput.Mobile ? "Tippe zum Segeln auf Wasser." : "Segel-Modus: Linksklick auf Wasser zum Losfahren (Rechtsklick = Abbrechen).", 3f, NotificationType.Info);
    }

    public void DisableSailingMode()
    {
        IsPierAttack = false;
        isActive = false;
        isTouchDown = false;
        isRightMouseDown = false;
        targetShip = null;
        if (indicatorObj != null) indicatorObj.SetActive(false);
        if (previewRouteLine != null) previewRouteLine.enabled = false;
    }

    private void EnsureIndicator()
    {
        if (indicatorObj != null) return;
        Shader s = UITheme.FindSafeShader("Sprites/Default", "Unlit/Color");
        indicatorMat = new Material(s);

        indicatorObj = new GameObject("SailTargetIndicator");
        indicatorSr = indicatorObj.AddComponent<SpriteRenderer>();
        indicatorSr.sprite = UITheme.CircleSprite;
        indicatorSr.color = new Color(sailIndicatorColor.r, sailIndicatorColor.g, sailIndicatorColor.b, 0.28f);
        indicatorSr.sortingOrder = 35;

        GameObject ringGO = new GameObject("SailWaypointRing");
        ringGO.transform.SetParent(indicatorObj.transform, false);
        ringLine = ringGO.AddComponent<LineRenderer>();
        ringLine.useWorldSpace = false;
        ringLine.loop = true;
        ringLine.positionCount = 36;
        ringLine.startWidth = 0.14f;
        ringLine.endWidth = 0.14f;
        ringLine.sharedMaterial = indicatorMat;
        ringLine.sortingOrder = 36;
        for (int i = 0; i < 36; i++)
        {
            float a = i * Mathf.PI * 2f / 36f;
            ringLine.SetPosition(i, new Vector3(Mathf.Cos(a) * 0.72f, Mathf.Sin(a) * 0.72f, 0f));
        }

        GameObject routeGO = new GameObject("SailRoutePreview");
        routeGO.transform.SetParent(transform, false);
        previewRouteLine = routeGO.AddComponent<LineRenderer>();
        previewRouteLine.useWorldSpace = true;
        previewRouteLine.positionCount = 2;
        previewRouteLine.startWidth = 0.12f;
        previewRouteLine.endWidth = 0.12f;
        previewRouteLine.sharedMaterial = indicatorMat;
        previewRouteLine.sortingOrder = 34;
        previewRouteLine.enabled = false;
    }

    private void Update()
    {
        if (Voyage.Loading || (Player_UI.Instance != null && Player_UI.Instance.IsBlockingModalOpen))
        {
            isTouchDown = false;
            return;
        }
        if (!isActive) return;

        if (targetShip == null || !targetShip.gameObject.activeInHierarchy)
        {
            DisableSailingMode();
            return;
        }

        if (Camera.main == null) return;
        if (Mouse.current == null && Touchscreen.current == null) return;

        // Escape cancels sailing mode cleanly (consuming Escape so Pause doesn't also open!)
        if (!UITheme.WasEscapeConsumedThisFrame && Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame)
        {
            UITheme.ConsumeEscapeThisFrame();
            DisableSailingMode();
            return;
        }

        // Right-click cancels ONLY on a clean click (<= 8px drag) so right-drag camera panning works!
        if (Mouse.current != null)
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
                    DisableSailingMode();
                    return;
                }
            }
        }

        if (HandleTouchSailing()) return;
        if (PointerInput.Mobile || Mouse.current == null) return;

        bool overUI = UITheme.IsPointerOverUI();
        if (indicatorObj != null) indicatorObj.SetActive(!overUI);
        if (previewRouteLine != null) previewRouteLine.enabled = !overUI;
        if (overUI) return;

        Vector3 mouseWorld = IslesView.Pointer(Camera.main, Mouse.current.position.ReadValue());
        mouseWorld.z = -0.3f;
        Vector2Int rawGrid = BuildingManager.ToGrid(mouseWorld);
        if (rawGrid != lastHoverRawGrid)
        {
            lastHoverRawGrid = rawGrid;
            cachedSnappedWaterGrid = IsPierAttack || BuildingManager.IsNavigableWater(rawGrid)
                ? rawGrid
                : BuildingManager.FindNearestWaterCell(rawGrid, 25);
        }
        Vector2Int grid = cachedSnappedWaterGrid;

        bool validWater = IsPierAttack ? targetShip.CanAttackPier(BuildingManager.PierAt(grid)) :
            BuildingManager.IsNavigableWater(grid) && Vector2.Distance(targetShip.transform.position, grid) <= maxClickDistance;
        float pulse = 1.0f + 0.14f * Mathf.Sin(Time.unscaledTime * 5.5f);
        Color col = IsPierAttack ? (validWater ? Color.red : Color.gray) :
            validWater ? sailIndicatorColor : new Color(0.95f, 0.28f, 0.26f, 0.80f);

        if (indicatorObj != null)
        {
            indicatorObj.transform.position = new Vector3(grid.x, grid.y, -0.3f);
            indicatorObj.transform.localScale = Vector3.one * (indicatorSize * pulse);
            if (indicatorSr != null) indicatorSr.color = new Color(col.r, col.g, col.b, 0.28f);
            if (ringLine != null)
            {
                ringLine.startColor = col;
                ringLine.endColor = col;
            }
        }
        if (previewRouteLine != null)
        {
            previewRouteLine.SetPosition(0, new Vector3(targetShip.transform.position.x, targetShip.transform.position.y, -0.28f));
            previewRouteLine.SetPosition(1, new Vector3(grid.x, grid.y, -0.28f));
            Color lineCol = new Color(col.r, col.g, col.b, 0.55f);
            previewRouteLine.startColor = lineCol;
            previewRouteLine.endColor = lineCol;
        }

        if (Mouse.current.leftButton.wasPressedThisFrame) TryTouchDestination(grid);
    }

    public void TryTouchDestination(Vector2 world)
    {
        if (!isActive || targetShip == null) return;
        Vector2Int grid = BuildingManager.ToGrid(world);
        if (IsPierAttack)
        {
            if (!targetShip.AttackPier(BuildingManager.PierAt(grid)))
            {
                AudioManager.Instance?.PlayErrorSound();
                return;
            }
            IslesView.SpawnOrderPing3D(grid, Color.red, true);
            AudioManager.Instance?.PlaySelectSound();
            DisableSailingMode();
            return;
        }
        if (!BuildingManager.IsNavigableWater(grid))
            grid = BuildingManager.FindNearestWaterCell(grid, 25);

        bool validWater = BuildingManager.IsNavigableWater(grid) &&
                          Vector2.Distance(targetShip.transform.position, grid) <= maxClickDistance;

        if (validWater)
        {
            targetShip.MoveTo(new Vector3(grid.x, grid.y, targetShip.transform.position.z));
            IslesView.SpawnOrderPing3D(new Vector2(grid.x, grid.y), sailIndicatorColor, false);
            AudioManager.Instance?.PlaySelectSound();
            DisableSailingMode();
        }
        else
        {
            AudioManager.Instance?.PlayErrorSound();
        }
    }

    private bool HandleTouchSailing()
    {
        if (Touchscreen.current == null) return false;

        if (PointerInput.MultiTouchThisFrame())
        {
            isTouchDown = false;
            touchMoved = true;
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
            touchMoved = overUI;
            touchDownScreen = Touchscreen.current.primaryTouch.startPosition.ReadValue();
            if (!ended && !canceled) return true;
        }

        if (isTouchDown && touchId == activeTouchId)
        {
            if (Vector2.Distance(touchDownScreen, touchPos) >= PointerInput.TapMoveThresholdPx)
                touchMoved = true;

            if (ended || canceled)
            {
                bool validTap = ended && !touchStartedOnUI && !overUI && !touchMoved;
                isTouchDown = false;
                activeTouchId = -1;

                if (validTap)
                {
                    Vector3 world = IslesView.Pointer(Camera.main, touchPos);
                    TryTouchDestination(world);
                }
            }
        }

        return true;
    }
}
