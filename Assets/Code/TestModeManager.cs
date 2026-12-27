using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using TMPro;
using Photon.Pun;

/// <summary>
/// Test Mode Manager & Bot Bootstrap (from dev-franzose), cleanly migrated to UITheme
/// and Player_UI canvas layers with zero HUD overlap!
/// Toggle debug status box with [F8].
/// </summary>
public static class TestModeManager
{
    public const int CheatResourceAmount = 9999;
    public static bool Active;

    public static readonly Vector2[] TestIslandLayout =
    {
        new Vector2(0f, 0f),
        new Vector2(65f, 0f)
    };

    public static bool IsTestRoom()
    {
        return PhotonNetwork.InRoom &&
               PhotonNetwork.CurrentRoom != null &&
               PhotonNetwork.CurrentRoom.CustomProperties != null &&
               PhotonNetwork.CurrentRoom.CustomProperties.TryGetValue("TestMode", out object v) &&
               v is bool b && b;
    }
}

public class TestModeBootstrap : MonoBehaviour
{
    public static TestModeBootstrap Instance { get; private set; }

    private TestBotClient botClient;
    private GameObject overlayGO;
    private TextMeshProUGUI overlayText;
    private bool overlayVisible = true;
    private float statusTimer;

    public static void Create()
    {
        if (Instance != null) return;
        GameObject go = new GameObject("TestModeBootstrap");
        go.AddComponent<TestModeBootstrap>();
    }

    private void Awake()
    {
        if (Instance == null) Instance = this;
        else { Destroy(gameObject); return; }
        TestModeManager.Active = true;
    }

    private void Start()
    {
        Player_UI.Instance?.DebugFillResources(TestModeManager.CheatResourceAmount);

        if (PhotonNetwork.InRoom && !PhotonNetwork.OfflineMode)
        {
            botClient = gameObject.AddComponent<TestBotClient>();
        }

        BuildOverlay();
    }

    private void OnDestroy()
    {
        if (botClient != null) botClient.Shutdown();
        if (overlayGO != null) Destroy(overlayGO);
        TestModeManager.Active = false;
        if (Instance == this) Instance = null;
    }

    private void BuildOverlay()
    {
        Transform parent = Player_UI.Instance != null ? Player_UI.Instance.LayerHUD : null;
        if (parent == null) return;

        RectTransform rt = UITheme.CreateRect("TestModeStatusBox", parent);
        overlayGO = rt.gameObject;
        rt.anchorMin = new Vector2(0f, 0f);
        rt.anchorMax = new Vector2(0f, 0f);
        rt.pivot = new Vector2(0f, 0f);
        rt.anchoredPosition = new Vector2(16f, 348f);
        rt.sizeDelta = new Vector2(310f, 78f);

        Image bg = UITheme.ApplyPanelStyle(overlayGO, UITheme.PanelBg, UITheme.BorderGoldSoft, true);
        bg.raycastTarget = false;

        overlayText = UITheme.CreateText(rt, "StatusText", "TESTMODUS AKTIV [F8]", 12f, UITheme.TextSecondary, TextAlignmentOptions.TopLeft);
        overlayText.rectTransform.anchorMin = Vector2.zero;
        overlayText.rectTransform.anchorMax = Vector2.one;
        overlayText.rectTransform.offsetMin = new Vector2(10f, 8f);
        overlayText.rectTransform.offsetMax = new Vector2(-10f, -8f);
    }

    private void Update()
    {
        if (Keyboard.current != null && Keyboard.current.f8Key.wasPressedThisFrame && !UITheme.IsTypingInInputField())
        {
            overlayVisible = !overlayVisible;
            if (overlayGO != null) overlayGO.SetActive(overlayVisible);
        }

        if (!overlayVisible || overlayText == null) return;

        statusTimer += Time.unscaledDeltaTime;
        if (statusTimer < 0.5f) return;
        statusTimer = 0f;

        string botLine = botClient != null ? botClient.GetStatusLine() : "Solo-Dummy aktiv";
        overlayText.text =
            $"<color=#F2C25C><b>TESTMODUS [F8]</b></color>\n" +
            $"Bot: {botLine}\n" +
            $"Gebäude: {BuildingInstance.AllBuildings.Count}  |  Soldaten: {Soldier.ActiveSoldiers.Count}";
    }
}
