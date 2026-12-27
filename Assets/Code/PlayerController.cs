using UnityEngine;
using Photon.Pun;
using UnityEngine.InputSystem;

public class PlayerController : MonoBehaviourPun
{
    [SerializeField] private float moveSpeed = 5f;

    private void Awake()
    {
        if (GetComponent<PlayerCombatHealth>() == null)
        {
            gameObject.AddComponent<PlayerCombatHealth>();
        }
    }

    private void Update()
    {
        if (Voyage.Loading) return;
        if (photonView != null && !photonView.IsMine) return;
        if (gameObject.name.Contains("Dummy")) return;
        if (UITheme.IsTypingInInputField()) return;
        if (Player_UI.Instance != null && (Player_UI.Instance.IsSubMenuOpen || Player_UI.Instance.IsBlockingModalOpen)) return;
        if (UITheme.IsPointerOverUI()) return;
        if (Keyboard.current == null) return;

        float moveX = 0f;
        float moveY = 0f;

        if (Keyboard.current.wKey.isPressed || Keyboard.current.upArrowKey.isPressed) moveY = 1f;
        if (Keyboard.current.sKey.isPressed || Keyboard.current.downArrowKey.isPressed) moveY = -1f;
        if (Keyboard.current.aKey.isPressed || Keyboard.current.leftArrowKey.isPressed) moveX = -1f;
        if (Keyboard.current.dKey.isPressed || Keyboard.current.rightArrowKey.isPressed) moveX = 1f;

        Vector3 move = new Vector3(moveX, moveY, 0f).normalized;
        transform.position += move * moveSpeed * Time.deltaTime;
    }
}
