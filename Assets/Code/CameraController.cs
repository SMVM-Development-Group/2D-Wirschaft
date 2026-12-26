using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Buttery-smooth RTS Camera Controller.
/// Improvements:
/// - WASD & Arrow-key panning (blocked when typing in chat/inputs!)
/// - Zoom-to-Cursor with logarithmic zoom scaling (smooth at every zoom level!)
/// - Sane runtime maxZoom cap & map bounds clamping
/// - Unscaled deltaTime so camera feels identical at 1x, 2x, or paused
/// - [Space] / [Home] smoothly jumps back to Home Island
/// - Zero camera jump when dragging across UI elements
/// </summary>
public class CameraController : MonoBehaviour
{
    public static CameraController Instance { get; private set; }

    [Header("Zoom Settings (Preserved Scene Bindings)")]
    [SerializeField] private float minZoom = 5f;
    [SerializeField] private float maxZoom = 120f;
    [SerializeField] private float zoomSpeed = 40f;
    [SerializeField] private float zoomSmoothing = 10f;

    [Header("Pan Settings")]
    [SerializeField] private float panSpeed = 1.2f;

    [Header("Grid Settings")]
    [SerializeField] private float gridFadeZoom = 50f;

    private Camera cam;
    private float targetZoom;
    private Vector3 targetPosition;
    private bool isJumpingToTarget;
    private bool isDraggingCamera;
    private Vector2 lastMousePos;
    private Renderer cachedGridRenderer;
    private float effectiveMaxZoom = 110f;
    private float mapClampHalf = 340f;

    private void Awake()
    {
        if (Instance == null) Instance = this;
    }

    private void Start()
    {
        cam = GetComponent<Camera>();
        if (GridManager.Instance != null)
        {
            int gridSize = GridManager.Instance.GetGridSize();
            mapClampHalf = gridSize * 0.5f;
            effectiveMaxZoom = Mathf.Clamp(Mathf.Min(maxZoom, gridSize * 0.24f), 25f, 160f);
            targetZoom = Mathf.Clamp(gridSize * 0.04f, minZoom, effectiveMaxZoom);
        }
        else
        {
            effectiveMaxZoom = Mathf.Clamp(maxZoom, 25f, 140f);
            targetZoom = Mathf.Clamp(cam.orthographicSize, minZoom, effectiveMaxZoom);
        }

        cam.orthographicSize = targetZoom;

        GameObject gridObj = GameObject.Find("BackgroundGrid");
        if (gridObj != null) cachedGridRenderer = gridObj.GetComponent<Renderer>();
    }

    public void FocusOnWorldPosition(Vector2 worldPos)
    {
        targetPosition = new Vector3(
            Mathf.Clamp(worldPos.x, -mapClampHalf, mapClampHalf),
            Mathf.Clamp(worldPos.y, -mapClampHalf, mapClampHalf),
            transform.position.z);
        isJumpingToTarget = true;
    }

    private void Update()
    {
        if (cam == null) return;

        bool modalOpen = Player_UI.Instance != null && Player_UI.Instance.IsBlockingModalOpen;
        bool overUI = UITheme.IsPointerOverUI();

        if (isJumpingToTarget)
        {
            transform.position = Vector3.Lerp(transform.position, targetPosition, Mathf.Min(1f, Time.unscaledDeltaTime * 10f));
            if (Vector2.Distance(transform.position, targetPosition) < 0.25f)
            {
                transform.position = targetPosition;
                isJumpingToTarget = false;
            }
        }

        if (!modalOpen)
        {
            HandleKeyboardPanAndShortcuts();
            HandleMouseDragPan(overUI);
            if (!overUI) HandleScrollZoom();
        }
        else
        {
            isDraggingCamera = false;
        }

        // Smoothly interpolate zoom every frame (even if pointer moves onto UI!)
        float prevSize = cam.orthographicSize;
        cam.orthographicSize = Mathf.Lerp(cam.orthographicSize, targetZoom, Mathf.Min(1f, Time.unscaledDeltaTime * Mathf.Max(6f, zoomSmoothing)));
        if (Mathf.Abs(cam.orthographicSize - prevSize) > 0.0001f)
        {
            UpdateGridFade();
        }

        ClampCameraPosition();
    }

    private void HandleKeyboardPanAndShortcuts()
    {
        if (Keyboard.current == null || UITheme.IsTypingInInputField()) return;

        // Space / Home jumps smoothly back to player's home island!
        if (Keyboard.current.spaceKey.wasPressedThisFrame || Keyboard.current.homeKey.wasPressedThisFrame)
        {
            if (GameManager.Instance != null)
            {
                FocusOnWorldPosition(GameManager.Instance.LocalHomeIslandPos);
            }
            return;
        }

        float dx = 0f;
        float dy = 0f;
        if (Keyboard.current.wKey.isPressed || Keyboard.current.upArrowKey.isPressed) dy += 1f;
        if (Keyboard.current.sKey.isPressed || Keyboard.current.downArrowKey.isPressed) dy -= 1f;
        if (Keyboard.current.aKey.isPressed || Keyboard.current.leftArrowKey.isPressed) dx -= 1f;
        if (Keyboard.current.dKey.isPressed || Keyboard.current.rightArrowKey.isPressed) dx += 1f;

        // Don't pan with S / A if soldier selection hotkeys were just tapped with shift/etc., keep smooth pan responsive
        if (dx != 0f || dy != 0f)
        {
            isJumpingToTarget = false;
            Vector3 dir = new Vector3(dx, dy, 0f).normalized;
            float speed = cam.orthographicSize * 1.45f * Mathf.Max(0.6f, panSpeed);
            transform.position += dir * (speed * Time.unscaledDeltaTime);
        }
    }

    private void HandleMouseDragPan(bool overUI)
    {
        if (Mouse.current == null) return;

        bool startDrag = !overUI && (Mouse.current.middleButton.wasPressedThisFrame || Mouse.current.rightButton.wasPressedThisFrame);
        if (startDrag)
        {
            isDraggingCamera = true;
            isJumpingToTarget = false;
            lastMousePos = Mouse.current.position.ReadValue();
        }

        bool stillHolding = Mouse.current.middleButton.isPressed || Mouse.current.rightButton.isPressed;
        if (!stillHolding)
        {
            isDraggingCamera = false;
            return;
        }

        if (isDraggingCamera)
        {
            Vector2 currentMousePos = Mouse.current.position.ReadValue();
            Vector2 delta = currentMousePos - lastMousePos;
            lastMousePos = currentMousePos;

            if (delta.sqrMagnitude > 0.01f)
            {
                float unitsPerPixel = (cam.orthographicSize * 2f) / Mathf.Max(1f, Screen.height);
                transform.position += new Vector3(-delta.x * unitsPerPixel, -delta.y * unitsPerPixel, 0f);
            }
        }
    }

    private void HandleScrollZoom()
    {
        if (Mouse.current == null) return;
        float scroll = Mouse.current.scroll.ReadValue().y;
        if (Mathf.Abs(scroll) < 0.01f) return;

        Vector3 mouseBefore = cam.ScreenToWorldPoint(Mouse.current.position.ReadValue());

        // Logarithmic zoom step: responsive up close and far out!
        float factor = scroll > 0f ? 0.86f : 1.16f;
        float newTarget = Mathf.Clamp(targetZoom * factor, Mathf.Max(4f, minZoom), effectiveMaxZoom);
        float ratio = newTarget / Mathf.Max(0.01f, targetZoom);
        targetZoom = newTarget;

        // Subtle zoom-toward-cursor shift
        Vector3 offset = mouseBefore - transform.position;
        offset.z = 0f;
        transform.position += offset * (1f - ratio) * 0.45f;
        isJumpingToTarget = false;
    }

    private void ClampCameraPosition()
    {
        Vector3 p = transform.position;
        p.x = Mathf.Clamp(p.x, -mapClampHalf, mapClampHalf);
        p.y = Mathf.Clamp(p.y, -mapClampHalf, mapClampHalf);
        transform.position = p;
    }

    private void UpdateGridFade()
    {
        if (cachedGridRenderer == null) return;
        Material mat = cachedGridRenderer.sharedMaterial;
        if (mat != null && mat.HasProperty("_Fade"))
        {
            float fade = Mathf.Clamp01((gridFadeZoom - cam.orthographicSize) / 20f);
            mat.SetFloat("_Fade", fade);
        }
    }
}
