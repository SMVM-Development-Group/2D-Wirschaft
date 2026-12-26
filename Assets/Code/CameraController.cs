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
    private Vector2 zoomAnchorScreenPos;
    private bool hasZoomAnchor;
    private Vector2 panVelocity;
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
        UpdateGridFade();
    }

    public void FocusOnWorldPosition(Vector2 worldPos)
    {
        targetPosition = new Vector3(
            Mathf.Clamp(worldPos.x, -mapClampHalf, mapClampHalf),
            Mathf.Clamp(worldPos.y, -mapClampHalf, mapClampHalf),
            transform.position.z);
        isJumpingToTarget = true;
        hasZoomAnchor = false;
        panVelocity = Vector2.zero;
    }

    private void Update()
    {
        if (Voyage.Loading) return;
        if (cam == null) return;

        // Cap deltaTime so frame spikes / GC pauses never cause camera jumps
        float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
        bool modalOpen = Player_UI.Instance != null && Player_UI.Instance.IsBlockingModalOpen;
        bool overUI = UITheme.IsPointerOverUI();

        if (isJumpingToTarget)
        {
            float jumpT = 1f - Mathf.Exp(-10f * dt);
            transform.position = Vector3.Lerp(transform.position, targetPosition, jumpT);
            if (Vector2.Distance(transform.position, targetPosition) < 0.15f)
            {
                transform.position = targetPosition;
                isJumpingToTarget = false;
            }
        }

        if (!modalOpen)
        {
            HandleKeyboardPanAndShortcuts(dt);
            HandleMouseDragPan(overUI);
            if (!overUI) HandleScrollZoom();
        }
        else
        {
            isDraggingCamera = false;
            panVelocity = Vector2.zero;
        }

        // Smooth frame-rate-independent exponential zoom with pixel-locked cursor anchor!
        // Moving the camera ONLY by the exact per-frame zoom delta eliminates ALL zoom jitter.
        float diff = Mathf.Abs(cam.orthographicSize - targetZoom);
        if (diff > 0.0005f)
        {
            bool anchorActive = hasZoomAnchor && !isDraggingCamera && !isJumpingToTarget;
            Vector3 worldBefore = anchorActive
                ? cam.ScreenToWorldPoint(new Vector3(zoomAnchorScreenPos.x, zoomAnchorScreenPos.y, 0f))
                : Vector3.zero;

            float zoomT = 1f - Mathf.Exp(-Mathf.Max(9f, zoomSmoothing) * dt);
            float nextSize = Mathf.Lerp(cam.orthographicSize, targetZoom, zoomT);
            if (Mathf.Abs(nextSize - targetZoom) < 0.002f)
            {
                nextSize = targetZoom;
                hasZoomAnchor = false;
            }
            cam.orthographicSize = nextSize;

            if (anchorActive)
            {
                Vector3 worldAfter = cam.ScreenToWorldPoint(new Vector3(zoomAnchorScreenPos.x, zoomAnchorScreenPos.y, 0f));
                Vector3 delta = worldBefore - worldAfter;
                delta.z = 0f;
                transform.position += delta;
            }

            UpdateGridFade();
        }
        else
        {
            hasZoomAnchor = false;
        }

        ClampCameraPosition();
    }

    private void HandleKeyboardPanAndShortcuts(float dt)
    {
        if (Keyboard.current == null || UITheme.IsTypingInInputField())
        {
            panVelocity = Vector2.Lerp(panVelocity, Vector2.zero, 1f - Mathf.Exp(-16f * dt));
            return;
        }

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

        Vector2 desiredVel = Vector2.zero;
        if (dx != 0f || dy != 0f)
        {
            isJumpingToTarget = false;
            hasZoomAnchor = false;
            float speed = cam.orthographicSize * 1.45f * Mathf.Max(0.6f, panSpeed);
            desiredVel = new Vector2(dx, dy).normalized * speed;
        }

        float damp = desiredVel.sqrMagnitude > 0.001f ? 14f : 18f;
        panVelocity = Vector2.Lerp(panVelocity, desiredVel, 1f - Mathf.Exp(-damp * dt));
        if (panVelocity.sqrMagnitude > 0.0004f)
        {
            transform.position += new Vector3(panVelocity.x * dt, panVelocity.y * dt, 0f);
        }
        else
        {
            panVelocity = Vector2.zero;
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
            hasZoomAnchor = false;
            panVelocity = Vector2.zero;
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
        float rawScroll = Mouse.current.scroll.ReadValue().y;
        if (Mathf.Abs(rawScroll) < 0.01f) return;

        // Normalize across ±120 mouse wheel notches (Windows New Input System) and ±1 smooth trackpads
        float notches = Mathf.Abs(rawScroll) >= 20f
            ? Mathf.Clamp(rawScroll / 120f, -2.5f, 2.5f)
            : Mathf.Clamp(rawScroll, -2.5f, 2.5f);

        float scaleFactor = Mathf.Pow(0.87f, notches);
        targetZoom = Mathf.Clamp(targetZoom * scaleFactor, Mathf.Max(4f, minZoom), effectiveMaxZoom);

        // Anchor smooth per-frame zoom to current mouse position (no instant teleport!)
        zoomAnchorScreenPos = Mouse.current.position.ReadValue();
        hasZoomAnchor = true;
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
