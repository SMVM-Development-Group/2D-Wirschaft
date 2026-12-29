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

#pragma warning disable 0414
    [Header("Zoom Settings (Preserved Scene Bindings)")]
    [SerializeField] private float minZoom = 5f;
    [SerializeField] private float maxZoom = 120f;
    [SerializeField] private float zoomSpeed = 40f;
    [SerializeField] private float zoomSmoothing = 10f;
#pragma warning restore 0414

    [Header("Pan Settings")]
    [SerializeField] private float panSpeed = 1.2f;

    [Header("Grid Settings")]
    [SerializeField] private float gridFadeZoom = 50f;

    private Camera cam;
    private float targetZoom;
    private Vector3 targetPosition;
    private bool isJumpingToTarget;
    private bool isDraggingCamera;
    private bool orbiting;
    private Vector2 lastMousePos;
    private bool isTouchPanning;
    private bool touchPanStartedOnUI;
    private bool touchPanMoved;
    private int touchPanId = -1;
    private Vector2 lastTouchPanPos;
    private int pinchId0, pinchId1;
    private bool isPinching;
    private bool pinchStartedOnUI;
    private float lastPinchDistance;
    private Vector2 lastPinchCenter;
    private float lastPinchAngle;
    public static bool TouchOrbitEnabled => PlayerPrefs.GetInt("Camera.TouchOrbit", 1) != 0;
    public static bool ShakeEnabled => PlayerPrefs.GetInt("Camera.Shake", 1) != 0;
    public static float CameraSpeed => Mathf.Clamp(PlayerPrefs.GetFloat("Camera.Speed", 1f), .5f, 2f);
    private Vector2 zoomAnchorScreenPos;
    private bool hasZoomAnchor;
    private Vector2 panVelocity;
    private Renderer cachedGridRenderer;
    private float effectiveMaxZoom = 110f;
    private float mapClampHalf = 340f;

    // Micro camera shake for cannon explosions, collapses & island captures
    private float shakeDuration;
    private float shakeTimer;
    private float shakeIntensity;
    private Vector3 appliedShakeOffset;

    private void Awake()
    {
        if (Instance == null) Instance = this;
        else if (Instance != this) { Destroy(this); return; }
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    public void AddShake(float intensity, float duration = 0.25f)
    {
        if (!ShakeEnabled || intensity <= 0f || duration <= 0f) return;
        shakeIntensity = Mathf.Max(shakeIntensity, Mathf.Clamp(intensity, 0.05f, 0.9f));
        shakeDuration = Mathf.Max(shakeDuration, duration);
        shakeTimer = Mathf.Max(shakeTimer, duration);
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

        // Undo previous frame's visual shake before camera math so shake never drifts position!
        if (appliedShakeOffset.sqrMagnitude > 0f)
        {
            transform.position -= appliedShakeOffset;
            appliedShakeOffset = Vector3.zero;
        }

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
            bool touchHandled = HandleTouchPanAndZoom(overUI);
            if (!touchHandled && !PointerInput.Mobile)
            {
                HandleMouseDragPan(overUI);
                if (!overUI) HandleScrollZoom();
            }
        }
        else
        {
            isDraggingCamera = false;
            orbiting = false;
            isTouchPanning = false;
            isPinching = false;
            panVelocity = Vector2.zero;
        }

        // Smooth frame-rate-independent exponential zoom with pixel-locked cursor anchor!
        // Moving the camera ONLY by the exact per-frame zoom delta eliminates ALL zoom jitter.
        float diff = Mathf.Abs(cam.orthographicSize - targetZoom);
        if (diff > 0.0005f)
        {
            bool anchorActive = hasZoomAnchor && !isDraggingCamera && !isJumpingToTarget;
            Vector3 worldBefore = anchorActive
                ? IslesView.Pointer(cam, new Vector3(zoomAnchorScreenPos.x, zoomAnchorScreenPos.y, 0f))
                : Vector3.zero;

            // Finger distance already supplies continuous zoom. Extra smoothing causes drift on release.
            float zoomT = isPinching && !pinchStartedOnUI ? 1f : 1f - Mathf.Exp(-Mathf.Max(9f, zoomSmoothing) * dt);
            float nextSize = Mathf.Lerp(cam.orthographicSize, targetZoom, zoomT);
            if (Mathf.Abs(nextSize - targetZoom) < 0.002f)
            {
                nextSize = targetZoom;
                hasZoomAnchor = false;
            }
            cam.orthographicSize = nextSize;

            if (anchorActive)
            {
                Vector3 worldAfter = IslesView.Pointer(cam, new Vector3(zoomAnchorScreenPos.x, zoomAnchorScreenPos.y, 0f));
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

        // Apply subtle decaying impact camera shake
        if (!ShakeEnabled) shakeTimer = 0f;
        if (shakeTimer > 0f)
        {
            shakeTimer -= dt;
            float norm = shakeDuration > 0f ? Mathf.Clamp01(shakeTimer / shakeDuration) : 0f;
            float mag = shakeIntensity * norm * norm * Mathf.Clamp(cam.orthographicSize / 24f, 0.45f, 1.35f);
            appliedShakeOffset = new Vector3(
                (Mathf.PerlinNoise(Time.unscaledTime * 38f, 0.5f) - 0.5f) * 2f * mag,
                (Mathf.PerlinNoise(0.5f, Time.unscaledTime * 38f) - 0.5f) * 2f * mag,
                0f);
            transform.position += appliedShakeOffset;
            if (shakeTimer <= 0f)
            {
                shakeIntensity = 0f;
                shakeDuration = 0f;
            }
        }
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

        // [V] instant 2D <-> 3D camera toggle!
        if (Keyboard.current.vKey.wasPressedThisFrame)
        {
            IslesView.QuickToggleMode();
            AudioManager.Instance?.PlaySelectSound();
            return;
        }

        // [Q] / [E] smooth 3D camera orbit (huge QoL for trackpad & laptop players!)
        if (IslesView.Is3D(cam))
        {
            float orbitDir = 0f;
            if (Keyboard.current.qKey.isPressed) orbitDir -= 1f;
            if (Keyboard.current.eKey.isPressed) orbitDir += 1f;
            if (orbitDir != 0f)
            {
                IslesView.Orbit(cam, new Vector2(orbitDir * 320f * dt, 0f));
                hasZoomAnchor = false;
            }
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
            float shiftBoost = (Keyboard.current.leftShiftKey.isPressed || Keyboard.current.rightShiftKey.isPressed) ? 1.85f : 1f;
            float speed = cam.orthographicSize * 1.45f * Mathf.Max(0.6f, panSpeed) * shiftBoost * CameraSpeed;
            desiredVel = IslesView.GroundDelta(cam,new Vector2(dx, dy)).normalized * speed;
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

    private bool HandleTouchPanAndZoom(bool overUI)
    {
        if (Touchscreen.current == null) return false;

        int activeCount = PointerInput.GetActiveTouches(
            out UnityEngine.InputSystem.Controls.TouchControl t0,
            out UnityEngine.InputSystem.Controls.TouchControl t1);

        if (activeCount == 0)
        {
            pinchStartedOnUI = touchPanStartedOnUI = false;
            isTouchPanning = false;
            touchPanId = -1;
            isPinching = false;
            return false;
        }

        // 2+ fingers: Pinch-to-Zoom + two-finger pan
        if (activeCount >= 2 && t0 != null && t1 != null)
        {
            isTouchPanning = false;
            touchPanId = -1;

            Vector2 p0 = t0.position.ReadValue();
            Vector2 p1 = t1.position.ReadValue();
            Vector2 center = (p0 + p1) * 0.5f;
            float dist = Vector2.Distance(p0, p1);
            float angle = Mathf.Atan2(p1.y - p0.y, p1.x - p0.x) * Mathf.Rad2Deg;

            // Rebase when a third finger replaces either tracked contact.
            int first = t0.touchId.ReadValue();
            int second = t1.touchId.ReadValue();
            if (!isPinching || pinchId0 != first || pinchId1 != second)
            {
                pinchId0 = first;
                pinchId1 = second;
                isPinching = true;
                pinchStartedOnUI = touchPanStartedOnUI || overUI ||
                    PointerInput.IsOverUI(t0.startPosition.ReadValue(), first) ||
                    PointerInput.IsOverUI(t1.startPosition.ReadValue(), second);
                if (pinchStartedOnUI) return true;
                targetZoom = cam.orthographicSize;
                lastPinchDistance = dist;
                lastPinchCenter = center;
                lastPinchAngle = angle;
                isJumpingToTarget = false;
                panVelocity = Vector2.zero;
                return true;
            }

            if (!pinchStartedOnUI && lastPinchDistance > 1f && dist > 1f)
            {
                // Natural two-finger twist in 3D while preserving pinch and pan.
                if (TouchOrbitEnabled && IslesView.Is3D(cam) && Mathf.Min(dist, lastPinchDistance) > 24f)
                {
                    float turn = Mathf.DeltaAngle(lastPinchAngle, angle);
                    if (Mathf.Abs(turn) > .3f && Mathf.Abs(turn) < 45f)
                        IslesView.Orbit(cam, new Vector2(-turn * 4f, 0f));
                }
                // Pan camera with midpoint movement
                Vector2 centerDelta = center - lastPinchCenter;
                if (centerDelta.sqrMagnitude > 0.01f)
                {
                    float unitsPerPixel = (cam.orthographicSize * 2f) / Mathf.Max(1f, Screen.height);
                    transform.position -= (Vector3)IslesView.GroundDelta(cam,centerDelta)*unitsPerPixel;
                }

                // Pinch zoom anchored to the pinch midpoint
                float ratio = lastPinchDistance / dist;
                float clampedMin = Mathf.Max(4f, minZoom);
                targetZoom = Mathf.Clamp(targetZoom * Mathf.Pow(ratio, CameraSpeed), clampedMin, effectiveMaxZoom);
                zoomAnchorScreenPos = center;
                hasZoomAnchor = true;
                isJumpingToTarget = false;
            }

            lastPinchDistance = dist;
            lastPinchCenter = center;
            lastPinchAngle = angle;
            return true;
        }

        // 1 finger: drag to pan (unless user is dragging a pier line!)
        isPinching = false;

        bool draggingPier = PlacementManager.Instance != null && PlacementManager.Instance.IsDraggingPier;
        if (draggingPier || (SelectionManager.Instance != null && SelectionManager.Instance.TouchBox))
        {
            isTouchPanning = false;
            touchPanId = -1;
            return true;
        }

        if (t0 != null)
        {
            int id = t0.touchId.ReadValue();
            Vector2 pos = t0.position.ReadValue();

            if (!isTouchPanning || touchPanId != id)
            {
                isTouchPanning = true;
                touchPanId = id;
                // A UI drag stays captured after a second finger lifts.
                touchPanStartedOnUI = pinchStartedOnUI || PointerInput.IsOverUI(t0.startPosition.ReadValue(), id);
                pinchStartedOnUI = false;
                touchPanMoved = false;
                lastTouchPanPos = pos;
                return true;
            }

            if (!touchPanStartedOnUI)
            {
                Vector2 delta = pos - lastTouchPanPos;
                if (!touchPanMoved && delta.magnitude < PointerInput.TapMoveThresholdPx) return true;
                touchPanMoved = true;
                if (delta.sqrMagnitude > 0.01f)
                {
                    isJumpingToTarget = false;
                    hasZoomAnchor = false;
                    panVelocity = Vector2.zero;
                    float unitsPerPixel = (cam.orthographicSize * 2f) / Mathf.Max(1f, Screen.height);
                    transform.position -= (Vector3)IslesView.GroundDelta(cam,delta)*unitsPerPixel;
                }
            }

            lastTouchPanPos = pos;
            return true;
        }

        return false;
    }

    private void HandleMouseDragPan(bool overUI)
    {
        if (Mouse.current == null) return;

        bool three = IslesView.Is3D(cam);
        var middle = Mouse.current.middleButton;
        if (!three || !middle.isPressed || !Application.isFocused) orbiting = false;
        if (three && Keyboard.current != null && Keyboard.current.endKey.wasPressedThisFrame && !UITheme.IsTypingInInputField())
        {
            IslesView.Orbit(cam,Vector2.zero,true);
            orbiting = hasZoomAnchor = false;
        }
        if (three && middle.wasPressedThisFrame && !overUI)
        {
            orbiting = true;
            isDraggingCamera = isJumpingToTarget = hasZoomAnchor = false;
            panVelocity = Vector2.zero;
            lastMousePos = Mouse.current.position.ReadValue();
        }
        if (orbiting)
        {
            Vector2 current = Mouse.current.position.ReadValue();
            IslesView.Orbit(cam,current-lastMousePos);
            lastMousePos = current;
            return;
        }
        bool startDrag = !overUI && ((!three && middle.wasPressedThisFrame) || Mouse.current.rightButton.wasPressedThisFrame);
        if (startDrag)
        {
            isDraggingCamera = true;
            isJumpingToTarget = false;
            hasZoomAnchor = false;
            panVelocity = Vector2.zero;
            lastMousePos = Mouse.current.position.ReadValue();
        }

        bool stillHolding = (!three && middle.isPressed) || Mouse.current.rightButton.isPressed;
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
                transform.position -= (Vector3)IslesView.GroundDelta(cam,delta)*unitsPerPixel;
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

        float scaleFactor = Mathf.Pow(0.87f, notches * CameraSpeed);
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
