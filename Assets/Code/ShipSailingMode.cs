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

    public Color sailIndicatorColor = new Color(0.25f, 0.78f, 1f, 0.7f);
    public float indicatorSize = 1.15f;
    public float maxClickDistance = 200f;

    private Ship targetShip;
    private bool isActive;
    private GameObject indicatorObj;
    private Renderer indicatorRenderer;
    private Material indicatorMat;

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

    public void EnableSailingMode(Ship ship)
    {
        if (ship == null || !ship.isLocal || !ship.IsConstructed()) return;
        PlacementManager.Instance?.CancelPlacement(silent: true);

        targetShip = ship;
        isActive = true;
        EnsureIndicator();
        if (indicatorObj != null) indicatorObj.SetActive(true);

        NotificationManager.Instance?.Notify("sail_mode", "Segel-Modus: Linksklick auf Wasser zum Losfahren (Rechtsklick = Abbrechen).", 3f, NotificationType.Info);
    }

    public void DisableSailingMode()
    {
        isActive = false;
        targetShip = null;
        if (indicatorObj != null) indicatorObj.SetActive(false);
    }

    private void EnsureIndicator()
    {
        if (indicatorObj != null) return;
        indicatorObj = GameObject.CreatePrimitive(PrimitiveType.Quad);
        indicatorObj.name = "SailTargetIndicator";
        indicatorObj.transform.localScale = new Vector3(indicatorSize, indicatorSize, 1f);
        Destroy(indicatorObj.GetComponent<MeshCollider>());
        indicatorRenderer = indicatorObj.GetComponent<Renderer>();
        indicatorMat = new Material(Shader.Find("Sprites/Default"));
        indicatorMat.color = sailIndicatorColor;
        indicatorRenderer.sharedMaterial = indicatorMat;
        indicatorRenderer.sortingOrder = 36;
    }

    private void Update()
    {
        if (Voyage.Loading) return;
        if (!isActive) return;

        if (targetShip == null || !targetShip.gameObject.activeInHierarchy)
        {
            DisableSailingMode();
            return;
        }

        if (Camera.main == null) return;
        if (Mouse.current == null && Touchscreen.current == null) return;

        if ((Mouse.current != null && Mouse.current.rightButton.wasPressedThisFrame) ||
            (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame))
        {
            DisableSailingMode();
            return;
        }

        if (HandleTouchSailing()) return;
        if (Mouse.current == null) return;

        bool overUI = UITheme.IsPointerOverUI();
        if (indicatorObj != null) indicatorObj.SetActive(!overUI);
        if (overUI) return;

        Vector3 mouseWorld = Camera.main.ScreenToWorldPoint(Mouse.current.position.ReadValue());
        mouseWorld.z = -0.3f;
        Vector2Int grid = BuildingManager.ToGrid(mouseWorld);
        if (!BuildingManager.IsNavigableWater(grid))
        {
            grid = BuildingManager.FindNearestWaterCell(grid, 25);
        }

        bool validWater = BuildingManager.IsNavigableWater(grid) && Vector2.Distance(targetShip.transform.position, grid) <= maxClickDistance;
        if (indicatorObj != null)
        {
            indicatorObj.transform.position = new Vector3(grid.x, grid.y, -0.3f);
            indicatorMat.color = validWater ? sailIndicatorColor : new Color(0.95f, 0.25f, 0.25f, 0.65f);
        }

        if (Mouse.current.leftButton.wasPressedThisFrame)
        {
            if (validWater)
            {
                targetShip.MoveTo(new Vector3(grid.x, grid.y, targetShip.transform.position.z));
                AudioManager.Instance?.PlaySelectSound();
                DisableSailingMode();
            }
            else
            {
                AudioManager.Instance?.PlayErrorSound();
            }
        }
    }

    private bool HandleTouchSailing()
    {
        if (Touchscreen.current == null) return false;

        if (PointerInput.GetActiveTouchCount() >= 2)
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

        bool overUI = PointerInput.IsTouchOverUI(touchId);

        if (began)
        {
            isTouchDown = true;
            activeTouchId = touchId;
            touchStartedOnUI = overUI;
            touchMoved = overUI;
            touchDownScreen = touchPos;
            return true;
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
                    Vector3 world = Camera.main.ScreenToWorldPoint(touchPos);
                    world.z = -0.3f;
                    Vector2Int grid = BuildingManager.ToGrid(world);
                    if (!BuildingManager.IsNavigableWater(grid))
                        grid = BuildingManager.FindNearestWaterCell(grid, 25);

                    bool validWater = BuildingManager.IsNavigableWater(grid) &&
                                      Vector2.Distance(targetShip.transform.position, grid) <= maxClickDistance;

                    if (validWater)
                    {
                        targetShip.MoveTo(new Vector3(grid.x, grid.y, targetShip.transform.position.z));
                        AudioManager.Instance?.PlaySelectSound();
                        DisableSailingMode();
                    }
                    else
                    {
                        AudioManager.Instance?.PlayErrorSound();
                    }
                }
            }
        }

        return true;
    }
}
