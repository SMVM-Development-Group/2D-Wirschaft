using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using TouchPhase = UnityEngine.InputSystem.TouchPhase;

/// <summary>
/// Unified PC (Mouse/Keyboard) + Mobile (Touch) input helper built on Unity's Input System.
/// Keeps mouse behavior 100% intact while cleanly exposing active touch counts,
/// primary touch lifecycle, and pointer-over-UI checks for touchscreens.
/// </summary>
public static class PointerInput
{
    public const float TapMoveThresholdPx = 14f;
    public const float LongPressDurationSec = 0.45f;

    /// <summary>True if the current frame has any pressed touch on a Touchscreen.</summary>
    public static bool HasActiveTouch => GetActiveTouchCount() > 0;

    /// <summary>Returns the number of currently active (Began/Moved/Stationary) touches.</summary>
    public static int GetActiveTouchCount()
    {
        Touchscreen ts = Touchscreen.current;
        if (ts == null) return 0;

        int count = 0;
        var touches = ts.touches;
        for (int i = 0; i < touches.Count; i++)
        {
            if (touches[i].press.isPressed) count++;
        }
        return count;
    }

    /// <summary>
    /// Fills up to two currently pressed touches. Returns the total count of active touches found.
    /// </summary>
    public static int GetActiveTouches(out TouchControl first, out TouchControl second)
    {
        first = null;
        second = null;

        Touchscreen ts = Touchscreen.current;
        if (ts == null) return 0;

        int count = 0;
        var touches = ts.touches;
        for (int i = 0; i < touches.Count; i++)
        {
            TouchControl t = touches[i];
            if (!t.press.isPressed) continue;

            if (count == 0) first = t;
            else if (count == 1) second = t;
            count++;
        }
        return count;
    }

    /// <summary>
    /// Returns the primary touch if it is pressed, was pressed this frame, or was released this frame.
    /// </summary>
    public static bool TryGetPrimaryTouch(
        out int touchId,
        out Vector2 position,
        out bool began,
        out bool held,
        out bool ended,
        out bool canceled)
    {
        touchId = -1;
        position = Vector2.zero;
        began = false;
        held = false;
        ended = false;
        canceled = false;

        Touchscreen ts = Touchscreen.current;
        if (ts == null) return false;

        TouchControl t = ts.primaryTouch;
        TouchPhase phase = t.phase.ReadValue();
        bool pressedThisFrame = t.press.wasPressedThisFrame;
        bool releasedThisFrame = t.press.wasReleasedThisFrame;
        bool isPressed = t.press.isPressed;

        if (!pressedThisFrame && !releasedThisFrame && !isPressed)
            return false;

        touchId = t.touchId.ReadValue();
        position = t.position.ReadValue();
        began = pressedThisFrame;
        held = isPressed;
        ended = releasedThisFrame && phase != TouchPhase.Canceled;
        canceled = releasedThisFrame && phase == TouchPhase.Canceled;
        return true;
    }

    /// <summary>
    /// Checks whether a specific touch ID is over a uGUI element.
    /// Falls back to screen-space mouse check when pointerId &lt; 0.
    /// </summary>
    public static bool IsTouchOverUI(int touchId)
    {
        if (EventSystem.current == null) return false;
        if (touchId >= 0 && EventSystem.current.IsPointerOverGameObject(touchId))
            return true;
        return EventSystem.current.IsPointerOverGameObject();
    }

    /// <summary>
    /// True if ANY active/just-started touch is over a uGUI element, or if the mouse pointer is over UI.
    /// </summary>
    public static bool IsAnyPointerOverUI()
    {
        if (EventSystem.current == null) return false;

        Touchscreen ts = Touchscreen.current;
        if (ts != null)
        {
            bool anyTouchEvent = false;
            var touches = ts.touches;
            for (int i = 0; i < touches.Count; i++)
            {
                TouchControl t = touches[i];
                if (t.press.isPressed || t.press.wasPressedThisFrame || t.press.wasReleasedThisFrame)
                {
                    anyTouchEvent = true;
                    if (EventSystem.current.IsPointerOverGameObject(t.touchId.ReadValue()))
                        return true;
                }
            }

            if (anyTouchEvent) return false;
        }

        return EventSystem.current.IsPointerOverGameObject();
    }

    /// <summary>Returns the current screen position from active touch or mouse.</summary>
    public static Vector2 GetPointerScreenPosition(Vector2 fallback)
    {
        if (TryGetPrimaryTouch(out _, out Vector2 touchPos, out _, out _, out _, out _))
            return touchPos;

        if (Mouse.current != null)
            return Mouse.current.position.ReadValue();

        return fallback;
    }

    /// <summary>True on a tap or left mouse click this frame (ignoring UI check).</summary>
    public static bool WasPrimaryPressedThisFrame()
    {
        if (Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame)
            return true;
        if (Touchscreen.current != null && Touchscreen.current.primaryTouch.press.wasPressedThisFrame)
            return true;
        return false;
    }
}
