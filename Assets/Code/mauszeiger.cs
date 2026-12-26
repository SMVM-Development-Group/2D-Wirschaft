using UnityEngine;

/// <summary>
/// Clean custom cursor initializer preserving scene serialized fields.
/// </summary>
public class mauszeiger : MonoBehaviour
{
    public Texture2D cursorTexture;
    public Vector2 hotSpot = Vector2.zero;

    private void Start()
    {
        // Keep crisp native OS cursor for maximum responsiveness and zero hardware-cursor blur
        Cursor.SetCursor(null, Vector2.zero, CursorMode.Auto);
    }
}
