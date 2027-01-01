using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using TMPro;
using Photon.Pun;
using Photon.Realtime;

/// <summary>
/// Central In-Game HUD, Layered Canvas Manager, Build Dock, Army Command Bar,
/// Interactive Minimap, Placement Banner, Statistics, Pause/Settings, Scoreboard & Match-End Modal.
/// Preserves all serialized fields bound in GameScene.unity and all public APIs.
/// </summary>
public class Player_UI : MonoBehaviour
{
    public static Player_UI Instance { get; private set; }

    [System.Serializable]
    public class ResourceDefinition
    {
        public string id;
        public string displayName;
        public Sprite icon;
        public int startValue = 0;
        public int maxValue = 999;
    }

    [System.Serializable]
    public class MenuCategory
    {
        public string id;
        public string displayName;
    }

    [System.Serializable]
    public class MenuItem
    {
        public string id;
        public string displayName;
        public Sprite icon;
        public string categoryId;
        public BuildingData buildingData;
    }

    [Header("Resources (Preserved Scene Bindings)")]
    [SerializeField] private List<ResourceDefinition> startingResources = new List<ResourceDefinition>();

    [Header("Build Menu (Preserved Scene Bindings)")]
    [SerializeField] private List<MenuCategory> menuCategories = new List<MenuCategory>();
    [SerializeField] private List<MenuItem> menuItems = new List<MenuItem>();

#pragma warning disable 0414
    [Header("Style Settings (Preserved Scene Bindings)")]
    [SerializeField] private Color barColor = new Color(0.08f, 0.10f, 0.14f, 0.95f);
    [SerializeField] private Color slotColor = new Color(0.12f, 0.15f, 0.20f, 0.94f);
    [SerializeField] private Color borderColor = new Color(0.78f, 0.63f, 0.30f, 0.90f);
    [SerializeField] private Color labelColor = new Color(0.95f, 0.82f, 0.46f, 1f);
    [SerializeField] private Color valueColor = new Color(0.96f, 0.95f, 0.91f, 1f);
    [SerializeField] private float barHeight = 58f;
    [SerializeField] private float iconSize = 26f;
    [SerializeField] private float borderWidth = 2f;
    [SerializeField] private float slotWidth = 92f;
#pragma warning restore 0414

    // Ordered Canvas Layers (created in Awake() so no other manager ever races for a Canvas!)
    public Canvas HudCanvas { get; private set; }
    public Transform LayerWorldOverlay { get; private set; }
    public Transform LayerHUD { get; private set; }
    public Transform LayerSidePanels { get; private set; }
    public Transform LayerModals { get; private set; }
    public Transform LayerTooltips { get; private set; }
    public Transform LayerToasts { get; private set; }

    public bool IsSubMenuOpen => subMenuAnimator != null ? subMenuAnimator.IsShowing : (subMenuRoot != null && subMenuRoot.activeSelf);
    public bool IsBlockingModalOpen =>
        (statsAnimator != null ? statsAnimator.IsShowing : (statisticsModal != null && statisticsModal.activeSelf)) ||
        (pauseAnimator != null ? pauseAnimator.IsShowing : (pauseMenuModal != null && pauseMenuModal.activeSelf)) ||
        (gameOverAnimator != null ? gameOverAnimator.IsShowing : (gameOverModal != null && gameOverModal.activeSelf)) ||
        (TradingUI.Instance != null && TradingUI.Instance.IsOpen) ||
        (WeaponForgeUI.Instance != null && WeaponForgeUI.Instance.IsOpen) ||
        (WorldEventSystem.Instance != null && WorldEventSystem.Instance.IsDilemmaOpen) ||
        (ShipCargoUI.Instance != null && ShipCargoUI.Instance.IsSubModalOpen);

    // Resource state
    private readonly Dictionary<string, int> values = new Dictionary<string, int>();
    private readonly Dictionary<string, int> maxValues = new Dictionary<string, int>();
    private readonly Dictionary<string, Sprite> icons = new Dictionary<string, Sprite>();
    private readonly Dictionary<string, string> displayNames = new Dictionary<string, string>();
    private readonly Dictionary<string, TextMeshProUGUI> valueTexts = new Dictionary<string, TextMeshProUGUI>();
    private readonly Dictionary<string, TextMeshProUGUI> rateTexts = new Dictionary<string, TextMeshProUGUI>();
    private readonly Dictionary<string, Image> slotIcons = new Dictionary<string, Image>();
    private readonly Dictionary<string, UIResourcePop> slotPops = new Dictionary<string, UIResourcePop>();
    private Image moodGaugeFill;

    // Cached rate calculations (updated 1Hz)
    private readonly Dictionary<string, (float prod, float cons)> cachedRates = new Dictionary<string, (float, float)>();
    private float rateUpdateTimer;

    // Build Menu UI
    private GameObject subMenuRoot;
    private UIPanelAnimator subMenuAnimator;
    private TextMeshProUGUI subMenuTitle;
    private RectTransform subMenuGridContent;
    private string activeCategoryId = "";
    private readonly Dictionary<string, Button> categoryDockButtons = new Dictionary<string, Button>();
    private readonly List<BuildCardEntry> visibleBuildCards = new List<BuildCardEntry>();

    private class BuildCardEntry
    {
        public BuildingData data;
        public Button btn, autoBtn;
        public readonly List<(string resId, int cost, TextMeshProUGUI txt)> costBadges = new List<(string, int, TextMeshProUGUI)>();
    }

    // Army Command Bar UI
    private GameObject armyPanelGO;
    private TextMeshProUGUI armyHintText;
    private TextMeshProUGUI armyCompositionText;
    private Image armySquadHpFill;
    private Button btnCmdMove;
    private Button btnCmdAttack;
    private Button btnCmdObserve;
    private Button btnStanceDef;
    private Button btnStanceAgg;
    private Button btnStanceHold;
    private Button btnSchoolModeToggle;
    private TextMeshProUGUI txtSchoolModeToggle;
    private Button btnViewModeToggle;
    private TextMeshProUGUI txtViewModeToggle;
    private GameObject compass3DPanel;
    private TextMeshProUGUI txtCompass3D;
    private RectTransform compassRose;
    private GameObject mapTitle;
    private float compassAngle = float.NaN;
    private static readonly string[] CompassDirections = { "N", "NO", "O", "SO", "S", "SW", "W", "NW" };
    private int lastSyncedViewMode = -1;

    // Placement Banner UI
    private GameObject placementBannerGO;
    private TextMeshProUGUI placementBannerTitle;
    private RectTransform placementBannerCostRow;
    private TextMeshProUGUI placementBannerHint;
    private GameObject placementRotateBtnGO;
    private GameObject placementConfirmBtnGO;

    // Tooltip UI
    private RectTransform tooltipRT;
    private TextMeshProUGUI tooltipText;
    private string hoveredTooltipResourceId;
    private float tooltipRefreshTimer;

    // Statistics Modal
    private GameObject statisticsModal;
    internal bool StatisticsOpen => statsAnimator != null ? statsAnimator.IsShowing : (statisticsModal && statisticsModal.activeSelf);
    private UIPanelAnimator statsAnimator;
    private UI_LineChart lineChart;
    private TextMeshProUGUI statsSummaryText;
    private readonly List<Button> statsTabButtons = new List<Button>();
    private int activeStatsTab = 0;
    private float statsLiveTimer;

    // Pause / Settings Modal
    private GameObject pauseMenuModal;
    private UIPanelAnimator pauseAnimator;
    private Slider masterVolSlider, ambientVolSlider, sfxVolSlider, scrollSpeedSlider;
    private Button returnMenuBtn;
    private TextMeshProUGUI returnMenuBtnLabel;
    private bool pendingReturnMenuConfirm;

    // Scoreboard Overlay
    private GameObject scoreboardPanel;
    private RectTransform scoreboardContent;
    private float scoreboardRefreshTimer;

    // Victory / Defeat Modal
    private GameObject gameOverModal;
    private UIPanelAnimator gameOverAnimator;
    private TextMeshProUGUI gameOverTitle;
    private TextMeshProUGUI gameOverBody;

    // Interactive Minimap + Combat Alert Pings
    private RawImage minimapImage;
    private Texture2D minimapTex;
    private Color32[] minimapPixels;
    private readonly Color32[] minimapTerrain = new Color32[MinimapRes * MinimapRes];
    private int terrainVersion = -1;
    private float terrainHalf;
    private RectTransform minimapRect;
    private float minimapTimer;
    private const int MinimapRes = 128;
    private readonly List<(Vector2 pos, Color color, float expiresAt)> minimapPings = new List<(Vector2, Color, float)>();

    private float buildCardAffordTimer;
    private float armyLiveRefreshTimer;
    private BuildingData activePlacementBannerData;

    private void Awake()
    {
        if (Instance == null)
        {
            Instance = this;
            FogProjector.CellDiscovered += DiscoverMinimapCell;
        }
        else
        {
            Destroy(gameObject);
            return;
        }

        EnsureEventSystemExists();
        CreateLayeredCanvas();
        InitializeDefaultData();
    }

    private void OnDestroy()
    {
        if (minimapTex != null) Destroy(minimapTex);
        FogProjector.CellDiscovered -= DiscoverMinimapCell;
        if (Instance == this) Instance = null;
    }

    private void Start()
    {
        if (FindAnyObjectByType<ResourceHistory>() == null)
        {
            gameObject.AddComponent<ResourceHistory>();
        }

        BuildTopResourceBar();
        BuildBottomDock();
        BuildSubMenu();
        BuildArmyCommandBar();
        BuildPlacementBanner();
        BuildTooltipUI();
        BuildMinimapUI();
        BuildStatisticsModal();
        BuildPauseMenuModal();
        BuildScoreboardPanel();
        BuildGameOverModal();
        if (PointerInput.Mobile) BuildTouchControls();
        else SchoolModeUI.Install(LayerHUD);

        RefreshAllSlotDisplays();
    }

    private void Update()
    {
        if (touchTools != null) UpdateTouchControls();
        if (!Voyage.Loading) HandleGlobalShortcuts();

        // 1Hz rate cache update
        rateUpdateTimer += Time.unscaledDeltaTime;
        if (rateUpdateTimer >= 1.0f)
        {
            rateUpdateTimer = 0f;
            RefreshAllResourceRates();
        }

        // 4Hz hovered tooltip refresh
        if (!string.IsNullOrEmpty(hoveredTooltipResourceId) && tooltipRT != null && tooltipRT.gameObject.activeSelf)
        {
            tooltipRefreshTimer += Time.unscaledDeltaTime;
            if (tooltipRefreshTimer >= 0.25f)
            {
                tooltipRefreshTimer = 0f;
                RefreshResourceTooltipBody(hoveredTooltipResourceId);
            }
        }

        // Live affordability tint while build submenu or placement banner is open
        if (IsSubMenuOpen || (placementBannerGO != null && placementBannerGO.activeSelf))
        {
            buildCardAffordTimer += Time.unscaledDeltaTime;
            if (buildCardAffordTimer >= 0.35f)
            {
                buildCardAffordTimer = 0f;
                if (IsSubMenuOpen) RefreshVisibleBuildCardsAffordability();
                if (placementBannerGO != null && placementBannerGO.activeSelf && activePlacementBannerData != null)
                    PopulateCostIconRow(placementBannerCostRow, activePlacementBannerData, null);
            }
        }

        // Live 4Hz Army Command Bar HP & composition refresh
        if (armyPanelGO != null && armyPanelGO.activeSelf)
        {
            armyLiveRefreshTimer += Time.unscaledDeltaTime;
            if (armyLiveRefreshTimer >= 0.25f)
            {
                armyLiveRefreshTimer = 0f;
                RefreshArmySquadLive();
            }
        }

        // Live 1.5s Statistics modal refresh while open
        if (StatisticsOpen)
        {
            statsLiveTimer += Time.unscaledDeltaTime;
            if (statsLiveTimer >= 1.5f)
            {
                statsLiveTimer = 0f;
                SelectStatsTab(activeStatsTab);
            }
        }

        // Live 1Hz Scoreboard refresh while open
        if (scoreboardPanel != null && scoreboardPanel.activeSelf)
        {
            scoreboardRefreshTimer += Time.unscaledDeltaTime;
            if (scoreboardRefreshTimer >= 1.0f)
            {
                scoreboardRefreshTimer = 0f;
                RefreshScoreboard();
            }
        }

        // The chart stays north-up. Rotate its compass with the camera, even between map redraws.
        if (lastSyncedViewMode > 0 && compassRose != null && compassAngle != IslesView.CurrentYaw)
        {
            compassAngle = IslesView.CurrentYaw;
            compassRose.localRotation = Quaternion.Euler(0, 0, compassAngle);
        }

        // 4Hz Minimap texture redraw + live 2D/3D HUD sync
        minimapTimer += Time.unscaledDeltaTime;
        if (minimapTimer >= 0.25f)
        {
            minimapTimer = 0f;
            UpdateMinimapTexture();
            RefreshViewModeHud();
        }
    }

    public void TriggerMinimapPing(Vector2 worldPos) => TriggerMinimapPing(worldPos, new Color(1f, 0.25f, 0.25f));

    public void TriggerMinimapPing(Vector2 worldPos, Color color)
    {
        minimapPings.Add((worldPos, color, Time.unscaledTime + 5.5f));
        if (minimapPings.Count > 8) minimapPings.RemoveAt(0);
    }

    private void HandleGlobalShortcuts()
    {
        if (Keyboard.current == null || UITheme.IsTypingInInputField()) return;

        // Tab toggles Scoreboard only when no blocking modal is open
        if (Keyboard.current.tabKey.wasPressedThisFrame && !IsBlockingModalOpen)
        {
            ToggleScoreboard();
        }

        // Escape layered close with centralized consumption guard (zero double-close races!)
        if (Keyboard.current.escapeKey.wasPressedThisFrame && !UITheme.WasEscapeConsumedThisFrame)
        {
            if (gameOverModal != null && gameOverModal.activeSelf) return;
            if (PlacementManager.Instance != null && PlacementManager.Instance.IsPlacing) return;
            if (ShipSailingMode.Instance != null && ShipSailingMode.Instance.IsActive()) return;
            if (SelectionManager.Instance != null && SelectionManager.Instance.PendingCommandMode != ArmyCommandMode.None) return;

            if (IsSubMenuOpen)
            {
                UITheme.ConsumeEscapeThisFrame();
                CloseSubMenu();
                return;
            }
            if (TradingUI.Instance != null && TradingUI.Instance.IsOpen)
            {
                UITheme.ConsumeEscapeThisFrame();
                TradingUI.Instance.ClosePanel();
                return;
            }
            if (WeaponForgeUI.Instance != null && WeaponForgeUI.Instance.IsOpen)
            {
                UITheme.ConsumeEscapeThisFrame();
                WeaponForgeUI.Instance.Close();
                return;
            }
            if (StatisticsOpen)
            {
                UITheme.ConsumeEscapeThisFrame();
                CloseStatistics();
                return;
            }
            if (ShipCargoUI.Instance != null && ShipCargoUI.Instance.IsSubModalOpen)
            {
                UITheme.ConsumeEscapeThisFrame();
                ShipCargoUI.Instance.CloseSubModal();
                return;
            }
            if (BuildingInfoPanel.Instance != null && BuildingInfoPanel.Instance.IsVisible) return;
            if (ShipCargoUI.Instance != null && ShipCargoUI.Instance.IsVisible) return;
            if (IslandGuide.IsOpen)
            {
                UITheme.ConsumeEscapeThisFrame();
                IslandGuide.HideIfOpen();
                return;
            }

            UITheme.ConsumeEscapeThisFrame();
            TogglePauseMenu();
        }
    }

    // ── Canvas & EventSystem Setup ───────────────────────────────────────────

    private void EnsureEventSystemExists()
    {
        if (FindAnyObjectByType<EventSystem>() != null) return;
        GameObject esGO = new GameObject("EventSystem");
        esGO.AddComponent<EventSystem>();
        esGO.AddComponent<InputSystemUIInputModule>();
    }

    private void CreateLayeredCanvas()
    {
        GameObject cgo = new GameObject("PlayerHUD_Canvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        HudCanvas = cgo.GetComponent<Canvas>();
        HudCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        HudCanvas.sortingOrder = 10;

        CanvasScaler scaler = cgo.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1680f, 945f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;

        LayerWorldOverlay = CreateFullscreenLayer("Layer_WorldOverlay", cgo.transform);
        LayerHUD          = CreateFullscreenLayer("Layer_HUD", cgo.transform);
        LayerSidePanels   = CreateFullscreenLayer("Layer_SidePanels", cgo.transform);
        LayerModals       = CreateFullscreenLayer("Layer_Modals", cgo.transform);
        LayerTooltips     = CreateFullscreenLayer("Layer_Tooltips", cgo.transform);
        LayerToasts       = CreateFullscreenLayer("Layer_Toasts", cgo.transform);
    }

    private static Transform CreateFullscreenLayer(string name, Transform parent)
    {
        RectTransform rt = UITheme.CreateRect(name, parent);
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
        return rt;
    }

    // ── Resource & Build Menu Data Initialization ────────────────────────────

    private void InitializeDefaultData()
    {
        // Load scene-configured starting resources first
        foreach (var def in startingResources)
        {
            if (def == null || string.IsNullOrEmpty(def.id)) continue;
            values[def.id] = def.startValue;
            maxValues[def.id] = def.maxValue > 0 ? def.maxValue : 999;
            displayNames[def.id] = string.IsNullOrEmpty(def.displayName) ? def.id : def.displayName;
            if (def.icon != null) icons[def.id] = def.icon;
        }

        // Guarantee all core resources & counters exist
        EnsureResourceKey("holz", "Holz", 25, 999);
        EnsureResourceKey("stein", "Stein", 15, 999);
        EnsureResourceKey("eisen", "Eisen", 5, 999);
        EnsureResourceKey("gold", "Gold", 10, 999);
        EnsureResourceKey("weizen", "Weizen", 25, 999);
        EnsureResourceKey("fleisch", "Fleisch", 10, 999);
        EnsureResourceKey("wüstenfrucht", "Frucht", 10, 999);
        EnsureResourceKey("bevolkerung", "Bewohner", 0, 0);
        EnsureResourceKey("dorfbewohner", "Freie Bürger", 0, 999);
        EnsureResourceKey("arbeiter", "Bauarbeiter", 0, 999);
        EnsureResourceKey("soldaten", "Soldaten", 0, 10);
        EnsureResourceKey("stimmung", "Stimmung", 65, 100);

        // Ensure categories & normalize clean German display names (even if scene had old "Andere")
        EnsureCategory("ressourcen", "Rohstoffe");
        EnsureCategory("hauser", "Häuser");
        EnsureCategory("wasser", "Schiffe & Steg");
        EnsureCategory("andere", "Militär & Lager");

        foreach (var c in menuCategories)
        {
            if (c == null) continue;
            if (c.id == "ressourcen") c.displayName = "Rohstoffe";
            else if (c.id == "hauser") c.displayName = "Häuser";
            else if (c.id == "wasser") c.displayName = "Schiffe & Steg";
            else if (c.id == "andere") c.displayName = "Militär & Lager";
        }

        // Upgrade legacy scene ship assets ("Big Ship" / "Normal Ship" / "Small Ship") to canonical Resources ship assets
        // so there are ZERO duplicate ship cards and LargeShip is always a real Level-3 Warship!
        BuildingData resSmallShip = Resources.Load<BuildingData>("BuildingData/SmallShip");
        BuildingData resMedShip   = Resources.Load<BuildingData>("BuildingData/MediumShip");
        BuildingData resLargeShip = Resources.Load<BuildingData>("BuildingData/LargeShip");

        for (int i = menuItems.Count - 1; i >= 0; i--)
        {
            var item = menuItems[i];
            if (item == null || item.buildingData == null) continue;
            if (item.buildingData.placementRule == PlacementRule.Ship)
            {
                string bn = (item.buildingData.buildingName ?? "").ToLowerInvariant();
                if ((bn.Contains("big") || bn.Contains("large")) && resLargeShip != null)
                {
                    item.buildingData = resLargeShip;
                    item.displayName = "Kriegsschiff";
                }
                else if ((bn.Contains("medium") || bn.Contains("normal")) && resMedShip != null)
                {
                    item.buildingData = resMedShip;
                    item.displayName = "Mittleres Schiff";
                }
                else if (bn.Contains("small") && resSmallShip != null)
                {
                    item.buildingData = resSmallShip;
                    item.displayName = "Kleines Schiff";
                }
                item.categoryId = "wasser";
            }
            else if (item.buildingData.placementRule == PlacementRule.Pier)
            {
                item.categoryId = "wasser";
            }
            else if (item.buildingData.isWarehouseType || item.buildingData.isBarracks || item.buildingData.isDefenseTower)
            {
                item.categoryId = "andere";
            }
            else if (!string.IsNullOrEmpty(item.buildingData.productionResourceId) && item.buildingData.productionAmount > 0 && !item.buildingData.producesVillagers)
            {
                // Ensures Viehhof (Meat production) always appears in "Rohstoffe" instead of "Militär & Lager"!
                item.categoryId = "ressourcen";
                item.displayName = UITheme.GetLocalizedBuildingName(item.buildingData);
            }
            else
            {
                item.displayName = UITheme.GetLocalizedBuildingName(item.buildingData);
            }
        }

        // Deduplicate menu items pointing to the exact same BuildingData
        HashSet<BuildingData> seenData = new HashSet<BuildingData>();
        for (int i = menuItems.Count - 1; i >= 0; i--)
        {
            var m = menuItems[i];
            if (m == null || m.buildingData == null) continue;
            if (!seenData.Add(m.buildingData)) menuItems.RemoveAt(i);
        }

        // Ensure critical runtime / Resources buildings exist and are properly categorized
        EnsureBuildingMenuItem("lagerhaus_runtime", "Lagerhaus", "andere", BuildingManager.GetOrCreateColonyWarehouseData(), "warehouse_texture");
        EnsureBuildingMenuItem("turm_runtime", "Wachturm", "andere", Resources.Load<BuildingData>("BuildingData/Turm"), "Textures/turm");
        EnsureBuildingMenuItem("smallship_runtime", "Kleines Schiff", "wasser", resSmallShip, null);
        EnsureBuildingMenuItem("mediumship_runtime", "Mittleres Schiff", "wasser", resMedShip, null);
        EnsureBuildingMenuItem("largeship_runtime", "Kriegsschiff", "wasser", resLargeShip, null);
    }

    private void EnsureResourceKey(string id, string label, int defVal, int defMax)
    {
        if (!values.ContainsKey(id)) values[id] = defVal;
        if (!maxValues.ContainsKey(id) || maxValues[id] <= 0) maxValues[id] = defMax;
        if (!displayNames.ContainsKey(id)) displayNames[id] = label;
    }

    private void EnsureCategory(string id, string label)
    {
        if (menuCategories.Exists(c => c != null && c.id == id)) return;
        menuCategories.Add(new MenuCategory { id = id, displayName = label });
    }

    private void EnsureBuildingMenuItem(string id, string label, string categoryId, BuildingData data, string fallbackIconPath)
    {
        if (data == null) return;
        // Dedupe by BuildingData reference or normalized buildingName
        string norm = (data.buildingName ?? "").Trim().ToLowerInvariant();
        for (int i = 0; i < menuItems.Count; i++)
        {
            var m = menuItems[i];
            if (m == null) continue;
            if (m.buildingData == data) return;
            if (m.buildingData != null && (m.buildingData.buildingName ?? "").Trim().ToLowerInvariant() == norm) return;
        }

        Sprite spr = !string.IsNullOrEmpty(fallbackIconPath) ? UITheme.LoadCachedSprite(fallbackIconPath) : null;
        if (spr == null && data.prefab != null)
        {
            SpriteRenderer sr = data.prefab.GetComponentInChildren<SpriteRenderer>();
            if (sr != null) spr = sr.sprite;
        }

        menuItems.Add(new MenuItem
        {
            id = id,
            displayName = label,
            icon = spr,
            categoryId = categoryId,
            buildingData = data
        });
    }

    // ── Public Resource API (Preserved Contracts) ────────────────────────────

    internal List<LocalSave.Amount> CaptureLocalResources() => LocalSave.Amounts(values);

    public void SetResource(string id, int val)
    {
        if (string.IsNullOrEmpty(id)) return;
        int clamped = Mathf.Max(0, val);
        int oldVal = values.TryGetValue(id, out int existing) ? existing : clamped;
        if (oldVal == clamped && values.ContainsKey(id)) return;
        values[id] = clamped;
        UpdateSlotDisplay(id);

        int delta = clamped - oldVal;
        if (delta != 0 && id != "stimmung" && id != "bevolkerung" && id != "dorfbewohner" && id != "arbeiter")
        {
            if (slotPops.TryGetValue(id, out UIResourcePop pop) && pop != null)
            {
                pop.TriggerDelta(delta);
            }
        }
    }

    public void DebugFillResources(int amount)
    {
        string[] ids = { "holz", "stein", "eisen", "gold", "weizen", "fleisch", "wüstenfrucht" };
        for (int i = 0; i < ids.Length; i++)
        {
            SetResource(ids[i], amount);
        }
    }

    public void AddResource(string id, int delta)
    {
        if (string.IsNullOrEmpty(id) || delta == 0) return;
        SetResource(id, GetResource(id) + delta);
    }

    public int GetResource(string id) => !string.IsNullOrEmpty(id) && values.TryGetValue(id, out int v) ? v : 0;
    public int GetMaxResource(string id) => id == "bevolkerung" ? GetMaxPopulation() :
        !string.IsNullOrEmpty(id) && maxValues.TryGetValue(id, out int v) ? v : 999;
    public int GetMaxPopulation() => VillagerManager.Instance != null ? VillagerManager.Instance.GetTotalLocalBeds() : 0;

    public void SetMaxResource(string id, int max)
    {
        if (string.IsNullOrEmpty(id)) return;
        maxValues[id] = Mathf.Max(1, max);
        UpdateSlotDisplay(id);
    }

    public Sprite GetIcon(string id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        return ResolveResourceIcon(id);
    }

    // ── Top Resource Bar ─────────────────────────────────────────────────────

    private static RectTransform HudGroup(RectTransform row, string name, float width, float weight, int padding)
    {
        var group = UITheme.CreateRect(name, row);
        UITheme.ApplyHudStyle(group.gameObject);
        var size = group.gameObject.AddComponent<LayoutElement>();
        size.preferredWidth = width;
        size.flexibleWidth = weight;
        var layout = group.gameObject.AddComponent<HorizontalLayoutGroup>();
        layout.padding = new RectOffset(padding, padding, 5, 5);
        layout.spacing = 3;
        layout.childControlWidth = layout.childControlHeight = true;
        layout.childForceExpandWidth = layout.childForceExpandHeight = true;
        layout.childAlignment = TextAnchor.MiddleCenter;
        return group;
    }

    private void BuildTopResourceBar()
    {
        var bar = UITheme.CreateRect("TopResourceBar", LayerHUD);
        bar.anchorMin = new Vector2(0f, 1f);
        bar.anchorMax = new Vector2(1f, 1f);
        bar.pivot = new Vector2(0.5f, 1f);
        bar.anchoredPosition = new Vector2(0, -8);
        bar.sizeDelta = new Vector2(-24, 58);

        var layout = bar.gameObject.AddComponent<HorizontalLayoutGroup>();
        layout.spacing = 10;
        layout.childControlWidth = layout.childControlHeight = true;
        layout.childForceExpandWidth = false;
        layout.childForceExpandHeight = true;

        // Distribute extra width per resource while keeping the four commands together.
        var stock = HudGroup(bar, "Stock", 684, 7, 9);
        var population = HudGroup(bar, "Population", 337, 3, 9);
        var tools = HudGroup(bar, "Controls", PointerInput.Mobile ? 344 : 392, 0, 6);
        foreach (string id in new[] { "holz", "stein", "eisen", "gold", "weizen", "fleisch", "wüstenfrucht" })
            CreateTopBarSlot(stock, id);
        foreach (string id in new[] { "bevolkerung", "soldaten", "stimmung" })
            CreateTopBarSlot(population, id);

        void ConfigureTopBtn(Button b, float minW, float prefW)
        {
            var le = b.gameObject.AddComponent<LayoutElement>();
            le.minWidth = minW;
            le.preferredWidth = prefW;
            var lbl = b.GetComponentInChildren<TextMeshProUGUI>();
            if (lbl != null)
            {
                lbl.enableAutoSizing = true;
                lbl.fontSizeMin = 12f;
                lbl.fontSizeMax = PointerInput.Mobile ? 16f : 14f;
                lbl.textWrappingMode = TextWrappingModes.NoWrap;
            }
        }

        // Instant One-Click 2D / 3D Switcher
        btnViewModeToggle = UITheme.CreateButton(tools, "ViewModeBtn", ViewModeLabel(false), UITheme.ButtonNeutral,
            UITheme.BorderGoldSoft, 11.5f, () =>
            {
                IslesView.QuickToggleMode();
                RefreshViewModeHud();
            });
        ConfigureTopBtn(btnViewModeToggle, 56f, PointerInput.Mobile ? 62f : 70f);
        txtViewModeToggle = btnViewModeToggle.GetComponentInChildren<TextMeshProUGUI>();

        var guide = UITheme.CreateButton(tools, "TutorialBtn", "Tutorial", Color.clear,
            UITheme.BorderGoldSoft, 11.5f, () => IslandGuide.Toggle(this));
        ConfigureTopBtn(guide, 72f, 85f);

        // Scoreboard button
        Button sbBtn = UITheme.CreateButton(tools, "ScoreboardBtn", ShortcutLabel("Spieler", "Tab"), Color.clear, UITheme.BorderGoldSoft, 11.5f, ToggleScoreboard);
        ConfigureTopBtn(sbBtn, 82f, PointerInput.Mobile ? 86f : 111f);

        // Pause / Menu button
        Button menuBtn = UITheme.CreateButton(tools, "MenuBtn", ShortcutLabel("Menü", "Esc"), Color.clear, UITheme.BorderGoldSoft, 11.5f, TogglePauseMenu);
        ConfigureTopBtn(menuBtn, 74f, PointerInput.Mobile ? 78f : 100f);
    }

    private static string ShortcutLabel(string title, string key) =>
        PointerInput.Mobile ? title : $"{title}  <size=82%><color=#C3D7D5>[{key}]</color></size>";

    private static string ViewModeLabel(bool is3D) => ShortcutLabel(is3D ? "3D" : "2D", "V");

    private void CreateTopBarSlot(Transform parent, string resId)
    {
        RectTransform slot = UITheme.CreateRect("Slot_" + resId, parent);
        LayoutElement le = slot.gameObject.AddComponent<LayoutElement>();
        le.preferredWidth = (resId == "bevolkerung" || resId == "soldaten") ? 102f : 92f;
        le.minWidth = 64f;
        le.flexibleWidth = 0.25f;

        // Keep the entire slot interactive, even where the background is transparent.
        UITheme.ApplyPanelStyle(slot.gameObject, Color.clear, smallRadius: true);

        // Tooltip hover trigger
        ResourceSlotHoverTrigger trigger = slot.gameObject.AddComponent<ResourceSlotHoverTrigger>();
        trigger.resourceId = resId;

        HorizontalLayoutGroup hlg = slot.gameObject.AddComponent<HorizontalLayoutGroup>();
        hlg.padding = new RectOffset(5, 3, 1, 1);
        hlg.spacing = 6f;
        hlg.childAlignment = TextAnchor.MiddleLeft;
        hlg.childControlWidth = true;
        hlg.childControlHeight = true;
        hlg.childForceExpandWidth = false;

        // Icon or short colored badge
        RectTransform icoRT = UITheme.CreateRect("Icon", slot);
        LayoutElement icoLe = icoRT.gameObject.AddComponent<LayoutElement>();
        icoLe.minWidth = 18f;
        icoLe.preferredWidth = 32f;
        icoLe.preferredHeight = 32f;
        Image icoImg = icoRT.gameObject.AddComponent<Image>();
        icoImg.raycastTarget = false;
        icoImg.preserveAspect = true;

        Sprite spr = ResolveResourceIcon(resId);
        if (spr != null)
        {
            icoImg.sprite = spr;
            icoImg.color = Color.white;
        }
        else
        {
            icoImg.sprite = UITheme.CircleSprite;
            icoImg.color = GetFallbackResourceColor(resId);
        }
        slotIcons[resId] = icoImg;

        // Value + compact Rate column
        RectTransform col = UITheme.CreateRect("ValCol", slot);
        col.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
        VerticalLayoutGroup vlg = col.gameObject.AddComponent<VerticalLayoutGroup>();
        vlg.childControlWidth = true;
        vlg.childControlHeight = true;
        vlg.spacing = 0f;

        TextMeshProUGUI valTxt = UITheme.CreateText(col, "Val", "0", 18f, UITheme.TextPrimary, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
        valTxt.enableAutoSizing = true;
        valTxt.fontSizeMin = 12f;
        valTxt.fontSizeMax = PointerInput.Mobile ? 20f : 18f;
        valTxt.textWrappingMode = TextWrappingModes.NoWrap;
        valueTexts[resId] = valTxt;

        UIResourcePop pop = slot.gameObject.AddComponent<UIResourcePop>();
        pop.Configure(valTxt, LayerTooltips);
        slotPops[resId] = pop;

        if (resId == "stimmung")
        {
            RectTransform gaugeBg = UITheme.CreateRect("MoodGaugeBG", col);
            vlg.childForceExpandHeight = false;
            vlg.childAlignment = TextAnchor.MiddleLeft;
            vlg.spacing = 4f;
            gaugeBg.gameObject.AddComponent<LayoutElement>().preferredHeight = 5f;
            Image gbg = gaugeBg.gameObject.AddComponent<Image>();
            gbg.sprite = UITheme.RoundedSmallSprite;
            gbg.type = Image.Type.Sliced;
            gbg.color = UITheme.ButtonNeutral;
            gbg.raycastTarget = false;

            RectTransform gFillRT = UITheme.CreateRect("Fill", gaugeBg);
            gFillRT.anchorMin = Vector2.zero; gFillRT.anchorMax = Vector2.one;
            gFillRT.offsetMin = Vector2.zero; gFillRT.offsetMax = Vector2.zero;
            moodGaugeFill = gFillRT.gameObject.AddComponent<Image>();
            moodGaugeFill.sprite = UITheme.GlossyBarSprite;
            moodGaugeFill.type = Image.Type.Filled;
            moodGaugeFill.fillMethod = Image.FillMethod.Horizontal;
            moodGaugeFill.color = UITheme.AccentGreenHi;
            moodGaugeFill.raycastTarget = false;
        }
        else
        {
            TextMeshProUGUI rateTxt = UITheme.CreateText(col, "Rate", GetShortLabel(resId), 13.5f, UITheme.TextSecondary, TextAlignmentOptions.MidlineLeft);
            rateTxt.enableAutoSizing = true;
            rateTxt.fontSizeMin = 11f;
            rateTxt.fontSizeMax = PointerInput.Mobile ? 16f : 13.5f;
            rateTxt.textWrappingMode = TextWrappingModes.NoWrap;
            rateTxt.overflowMode = TextOverflowModes.Ellipsis;
            rateTexts[resId] = rateTxt;
        }
    }

    private Sprite ResolveResourceIcon(string id)
    {
        // Prefer our unified HD Isles-of-Wealth icons first!
        Sprite hd = UITheme.GetResourceIcon(id);
        if (hd != null) return hd;
        if (icons.TryGetValue(id, out Sprite s) && s != null) return s;
        return null;
    }

    private static Color GetFallbackResourceColor(string id)
    {
        switch (id)
        {
            case "holz":         return new Color(0.65f, 0.42f, 0.22f);
            case "stein":        return new Color(0.68f, 0.70f, 0.75f);
            case "eisen":        return new Color(0.62f, 0.72f, 0.88f);
            case "gold":         return new Color(0.98f, 0.82f, 0.22f);
            case "weizen":       return new Color(0.94f, 0.80f, 0.30f);
            case "fleisch":      return new Color(0.88f, 0.38f, 0.36f);
            case "wüstenfrucht": return new Color(0.86f, 0.38f, 0.68f);
            case "soldaten":     return new Color(0.92f, 0.42f, 0.36f);
            case "bevolkerung":  return new Color(0.42f, 0.84f, 0.96f);
            default:             return UITheme.AccentGold;
        }
    }

    private static string GetShortLabel(string id)
    {
        switch (id)
        {
            case "holz":         return "Holz";
            case "stein":        return "Stein";
            case "eisen":        return "Eisen";
            case "gold":         return "Gold";
            case "weizen":       return "Weizen";
            case "fleisch":      return "Fleisch";
            case "wüstenfrucht": return "Frucht";
            case "bevolkerung":  return "Bewohner";
            case "soldaten":     return "Armee";
            case "stimmung":     return "Stimmung";
            default:             return id;
        }
    }

    private void RefreshAllSlotDisplays()
    {
        foreach (string id in new List<string>(valueTexts.Keys))
        {
            UpdateSlotDisplay(id);
        }
    }

    private void UpdateSlotDisplay(string id)
    {
        if (!valueTexts.TryGetValue(id, out TextMeshProUGUI valTxt) || valTxt == null) return;
        int cur = GetResource(id);

        if (id == "bevolkerung" || id == "soldaten")
        {
            int max = GetMaxResource(id);
            valTxt.text = $"{cur}/{max}";
            valTxt.color = cur >= max ? UITheme.TextWarning : UITheme.TextPrimary;
        }
        else if (id == "stimmung")
        {
            valTxt.text = $"{cur}%";
            Color moodCol = cur >= 60 ? UITheme.TextPositive : (cur >= 35 ? UITheme.TextWarning : UITheme.TextNegative);
            valTxt.color = moodCol;
            if (moodGaugeFill != null)
            {
                moodGaugeFill.fillAmount = Mathf.Clamp01(cur / 100f);
                moodGaugeFill.color = moodCol;
            }
            if (slotIcons.TryGetValue("stimmung", out Image moodImg) && moodImg != null)
            {
                Sprite mSpr = UITheme.GetMoodIcon(cur);
                if (mSpr != null) moodImg.sprite = mSpr;
            }
        }
        else
        {
            valTxt.text = UITheme.FormatCompact(cur);
            valTxt.color = UITheme.TextPrimary;
        }
    }

    private void RefreshAllResourceRates()
    {
        string[] rateIds = { "holz", "stein", "eisen", "gold", "weizen", "fleisch", "wüstenfrucht" };
        for (int i = 0; i < rateIds.Length; i++)
        {
            string id = rateIds[i];
            CalculateResourceRates(id, out float prod, out float cons, null);
            cachedRates[id] = (prod, cons);

            if (rateTexts.TryGetValue(id, out TextMeshProUGUI rTxt) && rTxt != null)
            {
                float net = prod - cons;
                if (Mathf.Abs(net) < 0.05f)
                {
                    rTxt.text = GetShortLabel(id);
                    rTxt.color = UITheme.TextSecondary;
                }
                else if (net > 0f)
                {
                    rTxt.text = $"+{net:0.#}/m";
                    rTxt.color = UITheme.TextPositive;
                }
                else
                {
                    rTxt.text = $"{net:0.#}/m";
                    rTxt.color = UITheme.TextNegative;
                }
            }
        }

        // Update Population sub-label with free workers/beds
        if (rateTexts.TryGetValue("bevolkerung", out TextMeshProUGUI popSub) && popSub != null && VillagerManager.Instance != null)
        {
            UpdateSlotDisplay("bevolkerung");
            int beds = GetMaxPopulation();
            popSub.text = $"Betten: {beds}";
            popSub.color = beds < GetResource("bevolkerung") ? UITheme.TextNegative : UITheme.TextSecondary;
        }
    }

    public void CalculateResourceRates(string resourceId, out float prodPerMin, out float consPerMin, List<string> breakdown)
    {
        prodPerMin = 0f;
        consPerMin = 0f;

        // Iterate static BuildingInstance.AllBuildings (accounts for DayOnly night pause & missing inputs!)
        for (int i = 0; i < BuildingInstance.AllBuildings.Count; i++)
        {
            BuildingInstance b = BuildingInstance.AllBuildings[i];
            if (b == null || !b.isLocal || !b.IsConstructed() || b.IsProductionPaused || b.data == null) continue;
            if (b.IsHouse || b.data.isBarracks) continue;
            if (b.GetOperatingWorkerCount() < b.data.workersNeeded) continue;
            if (!b.IsCurrentlyWorkTime()) continue;
            if (!string.IsNullOrEmpty(b.data.consumedResourceId) && b.data.consumedAmount > 0 &&
                GetResource(b.data.consumedResourceId) < b.data.consumedAmount) continue;

            float cyclesPerMin = 60f / Mathf.Max(2f, b.data.productionInterval);
            if (b.data.productionResourceId == resourceId && b.data.productionAmount > 0)
            {
                float amt = b.data.productionAmount * b.GetMoodEfficiency() * cyclesPerMin;
                prodPerMin += amt;
                breakdown?.Add($"<color=#6FE38B>+{amt:0.0}/m</color> {b.GetDisplayName()}");
            }
            if (b.data.consumedResourceId == resourceId && b.data.consumedAmount > 0)
            {
                float amt = b.data.consumedAmount * cyclesPerMin;
                consPerMin += amt;
                breakdown?.Add($"<color=#F56B6B>-{amt:0.0}/m</color> {b.GetDisplayName()}");
            }
        }

        // Local citizen food & luxury consumption (matches VillagerManager accurately!)
        if (VillagerManager.Instance != null)
        {
            int localPop = VillagerManager.Instance.GetLocalVillagerCount();
            if (localPop > 0)
            {
                if (resourceId == "weizen")
                {
                    float foodCons = localPop * 0.18f;
                    consPerMin += foodCons;
                    breakdown?.Add($"<color=#F56B6B>-{foodCons:0.0}/m</color> Ernährung ({localPop} Bürger)");
                }
                else if (resourceId == "fleisch" || resourceId == "wüstenfrucht")
                {
                    int meat = GetResource("fleisch");
                    int fruit = GetResource("wüstenfrucht");
                    bool activeLux = (resourceId == "fleisch" && meat > 0 && meat >= fruit) ||
                                     (resourceId == "wüstenfrucht" && fruit > 0 && fruit > meat);
                    if (activeLux)
                    {
                        float luxCons = Mathf.Max(1f, Mathf.Ceil(localPop * 0.12f)) * (60f / 40f);
                        consPerMin += luxCons;
                        breakdown?.Add($"<color=#F56B6B>-{luxCons:0.0}/m</color> Luxus-Bedarf (+Stimmung)");
                    }
                }
            }
        }
    }

    // ── Bottom Command Dock & Build SubMenu ──────────────────────────────────

    private Button touchTools, touchRepeat, touchBox, touchAdd, touchSave;
    private RectTransform touchRow;
    private bool savingGroup;
    private Rect lastSafeArea;
    private Vector2Int lastScreen;

    private void FitTouchHUD()
    {
        Rect safe = Screen.safeArea;
        var screen = new Vector2Int(Screen.width, Screen.height);
        if (safe.width <= 0 || safe.height <= 0 || (safe == lastSafeArea && screen == lastScreen)) return;
        lastSafeArea = safe;
        lastScreen = screen;
        var scaler = HudCanvas.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
        scaler.scaleFactor = Mathf.Min(safe.width / 1540f, safe.height / 820f);
        foreach (RectTransform layer in new[] { LayerHUD, LayerSidePanels, LayerModals, LayerTooltips, LayerToasts })
        {
            layer.anchorMin = new Vector2(safe.xMin / screen.x, safe.yMin / screen.y);
            layer.anchorMax = new Vector2(safe.xMax / screen.x, safe.yMax / screen.y);
        }
    }

    private void BuildTouchControls()
    {
        FitTouchHUD();
        touchRow = UITheme.CreateRect("TouchGroups", LayerHUD);
        touchRow.anchorMin = touchRow.anchorMax = touchRow.pivot = new Vector2(.5f, 0);
        touchRow.sizeDelta = new Vector2(844, 58);
        var layout = touchRow.gameObject.AddComponent<HorizontalLayoutGroup>();
        layout.spacing = 6;
        layout.childControlWidth = layout.childControlHeight = true;
        layout.childForceExpandWidth = layout.childForceExpandHeight = true;
        Button Tool(Transform parent, string label, UnityEngine.Events.UnityAction click)
            => UITheme.CreateButton(parent, label, label, UITheme.ButtonNeutral, UITheme.BorderGoldSoft, 16, click);

        touchBox = Tool(touchRow, "Rahmen", () => SelectionManager.Instance?.ToggleTouchBox());
        touchAdd = Tool(touchRow, "Erweitern", () =>
        {
            var sm = SelectionManager.Instance;
            if (sm != null) sm.TouchAdd = !sm.TouchAdd;
        });
        touchSave = Tool(touchRow, "Speichern", () => savingGroup = !savingGroup);
        for (int i = 1; i <= 4; i++)
        {
            int group = i;
            Tool(touchRow, i.ToString(), () =>
            {
                var sm = SelectionManager.Instance;
                if (sm == null) return;
                if (savingGroup) sm.SaveControlGroup(group);
                else sm.RecallControlGroup(group);
                savingGroup = false;
            });
        }
        Tool(touchRow, "Abwahl", () => SelectionManager.Instance?.ResetTouchSelection());
        touchRow.gameObject.SetActive(false);

        touchTools = Tool(LayerHUD, "Truppen", () =>
        {
            var sm = SelectionManager.Instance;
            if (ShipSailingMode.Instance != null && ShipSailingMode.Instance.IsActive())
                ShipSailingMode.Instance.DisableSailingMode();
            else if (sm != null && sm.PendingCommandMode != ArmyCommandMode.None)
                sm.CancelTouchCommand();
            else
            {
                if (IsSubMenuOpen) CloseSubMenu();
                touchRow.gameObject.SetActive(!touchRow.gameObject.activeSelf);
                if (!touchRow.gameObject.activeSelf) CloseTouchTools();
            }
        });
        touchRepeat = Tool(LayerHUD, "Mehrfachbau", () =>
        {
            var pm = PlacementManager.Instance;
            if (pm != null) pm.RepeatPlacement = !pm.RepeatPlacement;
        });
        foreach (Button button in new[] { touchTools, touchRepeat })
        {
            var rt = (RectTransform)button.transform;
            rt.anchorMin = rt.anchorMax = rt.pivot = Vector2.zero;
            rt.sizeDelta = new Vector2(166, 58);
            rt.anchoredPosition = new Vector2(138, 14);
        }
        UpdateTouchControls();
    }

    private void CloseTouchTools()
    {
        touchRow.gameObject.SetActive(false);
        savingGroup = false;
        var sm = SelectionManager.Instance;
        if (sm == null) return;
        if (sm.TouchBox) sm.ToggleTouchBox();
        sm.TouchAdd = false;
    }

    private void UpdateTouchControls()
    {
        FitTouchHUD();
        var sm = SelectionManager.Instance;
        var pm = PlacementManager.Instance;
        bool placing = pm != null && pm.IsPlacing;
        bool sail = ShipSailingMode.Instance != null && ShipSailingMode.Instance.IsActive();
        bool order = sm != null && sm.PendingCommandMode != ArmyCommandMode.None;
        bool selected = sm != null && sm.SelectedSoldiers.Count > 0;
        if (touchRow.gameObject.activeSelf && (placing || sail || order || IsSubMenuOpen || IsBlockingModalOpen))
            CloseTouchTools();
        touchTools.gameObject.SetActive(!placing);
        touchRepeat.gameObject.SetActive(placing && pm.CurrentBuilding.placementRule != PlacementRule.Pier);
        touchTools.GetComponentInChildren<TextMeshProUGUI>().text = sail || order ? "Abbruch" :
            touchRow.gameObject.activeSelf ? "Schließen" : "Truppen";
        if (placing) UITheme.SetButtonBaseColor(touchRepeat, pm.RepeatPlacement ? UITheme.ButtonGold : UITheme.ButtonNeutral);
        if (!touchRow.gameObject.activeSelf || sm == null) return;
        touchRow.anchoredPosition = new Vector2(0, selected ? 276 : 86);
        touchSave.interactable = selected;
        if (!selected) savingGroup = false;
        UITheme.SetButtonBaseColor(touchSave, savingGroup ? UITheme.ButtonGold : UITheme.ButtonNeutral);
        UITheme.SetButtonBaseColor(touchBox, sm.TouchBox ? UITheme.ButtonGold : UITheme.ButtonNeutral);
        UITheme.SetButtonBaseColor(touchAdd, sm.TouchAdd ? UITheme.ButtonGold : UITheme.ButtonNeutral);
    }

    private void BuildBottomDock()
    {
        RectTransform dock = UITheme.CreateRect("BottomCommandDock", LayerHUD);
        dock.anchorMin = new Vector2(0.5f, 0f);
        dock.anchorMax = new Vector2(0.5f, 0f);
        dock.pivot = new Vector2(0.5f, 0f);
        dock.anchoredPosition = new Vector2(0, 8);
        dock.sizeDelta = new Vector2(844, 72);
        var layout = dock.gameObject.AddComponent<HorizontalLayoutGroup>();
        layout.spacing = 12;
        layout.childControlWidth = layout.childControlHeight = true;
        layout.childForceExpandWidth = false;
        layout.childForceExpandHeight = true;

        var construction = HudGroup(dock, "Construction", 526, 0, 6);
        var navigation = HudGroup(dock, "Navigation", 306, 0, 6);

        categoryDockButtons.Clear();
        foreach (var cat in menuCategories)
        {
            if (cat == null || string.IsNullOrEmpty(cat.id)) continue;
            string catId = cat.id;
            string label = string.IsNullOrEmpty(cat.displayName) ? cat.id : cat.displayName;
            Sprite catIcon = catId switch
            {
                "ressourcen" => UITheme.GetUiIcon("icon_wood"),
                "hauser"     => UITheme.GetUiIcon("icon_house"),
                "wasser"     => UITheme.GetUiIcon("icon_anchor"),
                _            => UITheme.GetUiIcon("icon_military")
            };
            Button btn = CreateDockIconButton(construction, "Cat_" + catId, label, catIcon, () => ToggleBuildCategory(catId));
            categoryDockButtons[catId] = btn;
        }

        // Utility buttons with crisp maritime icons
        CreateDockIconButton(navigation, "MarketBtn", "Markt", UITheme.GetUiIcon("icon_market"), () => TradingUI.Instance?.TogglePanel());
        CreateDockIconButton(navigation, "StatsBtn", "Statistik", UITheme.GetUiIcon("icon_stats"), ToggleStatistics);
        CreateDockIconButton(navigation, "HomeBtn", "Heimat", UITheme.GetUiIcon("icon_home"), () =>
        {
            if (CameraController.Instance != null && GameManager.Instance != null)
                CameraController.Instance.FocusOnWorldPosition(GameManager.Instance.LocalHomeIslandPos);
        });
    }

    private Button CreateDockIconButton(Transform parent, string name, string label, Sprite icon, UnityEngine.Events.UnityAction onClick)
    {
        var btn = UITheme.CreateButton(parent, name, "", Color.clear, onClick: onClick);
        var size = btn.gameObject.AddComponent<LayoutElement>();
        size.preferredWidth = 0;
        size.flexibleWidth = 1;

        if (icon != null)
        {
            var art = UITheme.CreateIcon(btn.transform, "Icon", icon, 36f);
            var rect = art.rectTransform;
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, 1f);
            rect.anchoredPosition = new Vector2(0, -2f);
        }

        var txt = UITheme.CreateText(btn.transform, "Lbl", label, 14f, UITheme.TextPrimary,
            TextAlignmentOptions.Center, FontStyles.Bold);
        var title = txt.rectTransform;
        title.anchorMin = Vector2.zero;
        title.anchorMax = Vector2.right;
        title.offsetMin = new Vector2(3, 2);
        title.offsetMax = new Vector2(-3, icon != null ? 24 : 60);
        txt.enableAutoSizing = true;
        txt.fontSizeMin = 12f;
        txt.fontSizeMax = PointerInput.Mobile ? 16f : 14f;
        txt.textWrappingMode = TextWrappingModes.NoWrap;
        return btn;
    }

    private void BuildSubMenu()
    {
        RectTransform root = UITheme.CreateRect("BuildSubMenu", LayerHUD);
        subMenuRoot = root.gameObject;
        root.anchorMin = new Vector2(0.5f, 0f);
        root.anchorMax = new Vector2(0.5f, 0f);
        root.pivot = new Vector2(0.5f, 0f);
        root.anchoredPosition = new Vector2(0f, 88f);
        root.sizeDelta = new Vector2(844f, 304f);
        UITheme.ApplyHudStyle(root.gameObject);
        subMenuAnimator = subMenuRoot.AddComponent<UIPanelAnimator>();

        // Header
        subMenuTitle = UITheme.CreateText(root, "SubMenuTitle", "Baumenü", 19f, UITheme.TextGold, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
        subMenuTitle.rectTransform.anchorMin = new Vector2(0f, 1f);
        subMenuTitle.rectTransform.anchorMax = new Vector2(1f, 1f);
        subMenuTitle.rectTransform.pivot = new Vector2(0.5f, 1f);
        subMenuTitle.rectTransform.anchoredPosition = new Vector2(0f, -10f);
        subMenuTitle.rectTransform.sizeDelta = new Vector2(-36f, 26f);

        Button closeBtn = UITheme.CreateButton(root, "CloseSubMenu", "×", UITheme.ButtonNeutral, UITheme.BorderSubtle, 19f, CloseSubMenu);
        RectTransform cRT = closeBtn.GetComponent<RectTransform>();
        cRT.anchorMin = new Vector2(1f, 1f);
        cRT.anchorMax = new Vector2(1f, 1f);
        cRT.pivot = new Vector2(1f, 1f);
        cRT.anchoredPosition = new Vector2(-10f, -8f);
        cRT.sizeDelta = new Vector2(28f, 28f);

        // Four columns with a scrollbar when another row is available.
        RectTransform scrollRT = UITheme.CreateRect("BuildScroll", root);
        scrollRT.anchorMin = Vector2.zero;
        scrollRT.anchorMax = Vector2.one;
        scrollRT.offsetMin = new Vector2(14f, 12f);
        scrollRT.offsetMax = new Vector2(-26f, -44f);
        UITheme.ApplyPanelStyle(scrollRT.gameObject, UITheme.PanelBgDeep, UITheme.BorderSubtle, true);
        scrollRT.gameObject.AddComponent<RectMask2D>();

        ScrollRect sr = scrollRT.gameObject.AddComponent<ScrollRect>();
        UITheme.ConfigureScrollRect(sr);

        RectTransform sbRT = UITheme.CreateRect("BuildScrollbar", root);
        sbRT.anchorMin = new Vector2(1f, 0f);
        sbRT.anchorMax = new Vector2(1f, 1f);
        sbRT.offsetMin = new Vector2(-20f, 14f);
        sbRT.offsetMax = new Vector2(-10f, -46f);
        Image sbBg = sbRT.gameObject.AddComponent<Image>();
        sbBg.color = new Color(0.05f, 0.08f, 0.12f, 0.85f);
        Scrollbar sb = sbRT.gameObject.AddComponent<Scrollbar>();
        sb.direction = Scrollbar.Direction.BottomToTop;
        RectTransform handleArea = UITheme.CreateRect("SlidingArea", sbRT);
        handleArea.anchorMin = Vector2.zero; handleArea.anchorMax = Vector2.one;
        handleArea.offsetMin = Vector2.zero; handleArea.offsetMax = Vector2.zero;
        RectTransform handle = UITheme.CreateRect("Handle", handleArea);
        handle.anchorMin = Vector2.zero; handle.anchorMax = Vector2.one;
        handle.offsetMin = Vector2.zero; handle.offsetMax = Vector2.zero;
        Image hImg = handle.gameObject.AddComponent<Image>();
        hImg.sprite = UITheme.RoundedSmallSprite;
        hImg.type = Image.Type.Sliced;
        hImg.color = UITheme.TextMuted;
        sb.handleRect = handle;
        sb.targetGraphic = hImg;
        sr.verticalScrollbar = sb;
        sr.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;

        subMenuGridContent = UITheme.CreateRect("GridContent", scrollRT);
        subMenuGridContent.anchorMin = new Vector2(0f, 1f);
        subMenuGridContent.anchorMax = new Vector2(1f, 1f);
        subMenuGridContent.pivot = new Vector2(0.5f, 1f);
        subMenuGridContent.anchoredPosition = Vector2.zero;
        subMenuGridContent.sizeDelta = Vector2.zero;

        GridLayoutGroup glg = subMenuGridContent.gameObject.AddComponent<GridLayoutGroup>();
        glg.cellSize = new Vector2(184f, 224f);
        glg.spacing = new Vector2(12f, 12f);
        glg.padding = new RectOffset(14, 14, 12, 12);
        glg.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
        glg.constraintCount = 4;

        subMenuGridContent.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        sr.viewport = scrollRT;
        sr.content = subMenuGridContent;

        subMenuRoot.SetActive(false);
    }

    private void ToggleBuildCategory(string categoryId)
    {
        if (IsSubMenuOpen && activeCategoryId == categoryId)
        {
            CloseSubMenu();
            return;
        }

        // Prevent BuildSubMenu and ArmyCommandBar from ever stacking on top of each other!
        if (armyPanelGO != null && armyPanelGO.activeSelf)
            armyPanelGO.SetActive(false);

        activeCategoryId = categoryId;
        PopulateBuildCards(categoryId);
        if (subMenuAnimator != null) subMenuAnimator.ShowAnimated();
        else subMenuRoot.SetActive(true);

        RefreshDockSelection();
    }

    public void CloseSubMenu()
    {
        if (subMenuRoot != null && subMenuRoot.activeSelf)
        {
            if (subMenuAnimator != null) subMenuAnimator.HideAnimated();
            else subMenuRoot.SetActive(false);
        }
        activeCategoryId = "";
        RefreshDockSelection();
    }

    private void RefreshDockSelection()
    {
        foreach (var pair in categoryDockButtons)
        {
            bool selected = pair.Key == activeCategoryId;
            UITheme.SetButtonBaseColor(pair.Value, selected ? UITheme.AccentGold : Color.clear);
            var label = pair.Value.GetComponentInChildren<TextMeshProUGUI>();
            if (label != null) label.color = selected ? UITheme.PanelBgDeep : UITheme.TextPrimary;
        }
    }

    private void PopulateBuildCards(string categoryId)
    {
        visibleBuildCards.Clear();
        for (int i = subMenuGridContent.childCount - 1; i >= 0; i--)
        {
            Destroy(subMenuGridContent.GetChild(i).gameObject);
        }

        MenuCategory cat = menuCategories.Find(c => c != null && c.id == categoryId);
        subMenuTitle.text = cat != null ? cat.displayName : "Baumenü";

        foreach (var item in menuItems)
        {
            if (item == null || item.categoryId != categoryId || item.buildingData == null) continue;
            CreateBuildCard(item);
        }
        RefreshVisibleBuildCardsAffordability();
    }

    private void CreateBuildCard(MenuItem item)
    {
        BuildingData d = item.buildingData;
        Button cardBtn = UITheme.CreateButton(subMenuGridContent, "Card_" + item.id, "", UITheme.CardBg, UITheme.BorderGoldSoft, 13f, () =>
        {
            if (PlacementManager.Instance != null)
            {
                CloseSubMenu();
                PlacementManager.Instance.StartPlacement(d);
            }
        });

        VerticalLayoutGroup vlg = cardBtn.gameObject.AddComponent<VerticalLayoutGroup>();
        vlg.padding = new RectOffset(8, 8, 8, 8);
        vlg.spacing = 4f;
        vlg.childAlignment = TextAnchor.UpperCenter;
        vlg.childControlWidth = true;
        vlg.childControlHeight = true;
        vlg.childForceExpandWidth = true;
        vlg.childForceExpandHeight = false;

        // Icon Pedestal Frame
        RectTransform pedestal = UITheme.CreateRect("IconPedestal", cardBtn.transform);
        pedestal.gameObject.AddComponent<LayoutElement>().preferredHeight = 78f;
        Image pedImg = UITheme.ApplyPanelStyle(pedestal.gameObject, UITheme.PanelBgDeep, UITheme.BorderSubtle, true);
        pedImg.raycastTarget = false;

        RectTransform icoRT = UITheme.CreateRect("Icon", pedestal);
        icoRT.anchorMin = Vector2.zero; icoRT.anchorMax = Vector2.one;
        icoRT.offsetMin = new Vector2(8f, 6f); icoRT.offsetMax = new Vector2(-8f, -6f);
        Image icoImg = icoRT.gameObject.AddComponent<Image>();
        icoImg.preserveAspect = true;
        icoImg.raycastTarget = false;
        Sprite spr = SettlementArt.For(d);
        if (!spr) spr = item.icon;
        if (spr == null && d.prefab != null)
        {
            SpriteRenderer sr = d.prefab.GetComponentInChildren<SpriteRenderer>();
            if (sr != null) spr = sr.sprite;
        }
        if (spr != null) icoImg.sprite = spr;
        else { icoImg.sprite = UITheme.RoundedSmallSprite; icoImg.color = UITheme.TextMuted; }

        // Name
        string title = string.IsNullOrEmpty(item.displayName) ? d.buildingName : item.displayName;
        TextMeshProUGUI nameTxt = UITheme.CreateText(cardBtn.transform, "Name", title, 15f, UITheme.TextPrimary, TextAlignmentOptions.Center, FontStyles.Bold);
        nameTxt.enableAutoSizing = true;
        nameTxt.fontSizeMin = 12f;
        nameTxt.fontSizeMax = 15f;
        nameTxt.textWrappingMode = TextWrappingModes.NoWrap;
        nameTxt.gameObject.AddComponent<LayoutElement>().preferredHeight = 20f;

        // Short role hint
        string hint = GetBuildingShortRoleHint(d);
        TextMeshProUGUI hintTxt = UITheme.CreateText(cardBtn.transform, "Hint", hint, 12.5f, UITheme.TextSecondary, TextAlignmentOptions.Center);
        hintTxt.gameObject.AddComponent<LayoutElement>().preferredHeight = 16f;

        // Cost icon row: shows "10 [Holz-Icon]  5 [Stein-Icon]" instead of "10H 5S"!
        RectTransform costRow = UITheme.CreateRect("CostRow", cardBtn.transform);
        costRow.gameObject.AddComponent<LayoutElement>().preferredHeight = 28f;

        Button autoBtn = UITheme.CreateButton(cardBtn.transform, "Auto", "Auto", UITheme.ButtonNeutral,
            UITheme.BorderGold, 14f, () => PlacementManager.Instance?.TryAutoBuild(d));
        autoBtn.gameObject.AddComponent<LayoutElement>().preferredHeight = 38f;
        BuildCardEntry entry = new BuildCardEntry { data = d, btn = cardBtn, autoBtn = autoBtn };
        PopulateCostIconRow(costRow, d, entry.costBadges);
        visibleBuildCards.Add(entry);
    }

    private void PopulateCostIconRow(Transform rowParent, BuildingData d, List<(string resId, int cost, TextMeshProUGUI txt)> outBadges)
    {
        for (int i = rowParent.childCount - 1; i >= 0; i--)
        {
            Destroy(rowParent.GetChild(i).gameObject);
        }

        HorizontalLayoutGroup chlg = UITheme.GetOrAdd<HorizontalLayoutGroup>(rowParent.gameObject);
        chlg.spacing = 8f;
        chlg.childAlignment = TextAnchor.MiddleCenter;
        chlg.childControlWidth = true;
        chlg.childControlHeight = true;
        chlg.childForceExpandWidth = false;
        chlg.childForceExpandHeight = false;

        int added = 0;
        void AddBadge(int cost, string resId)
        {
            if (cost <= 0) return;
            added++;

            RectTransform badge = UITheme.CreateRect("Cost_" + resId, rowParent);
            HorizontalLayoutGroup bhlg = badge.gameObject.AddComponent<HorizontalLayoutGroup>();
            bhlg.spacing = 3f;
            bhlg.childAlignment = TextAnchor.MiddleCenter;
            bhlg.childControlWidth = true;
            bhlg.childControlHeight = true;
            bhlg.childForceExpandWidth = false;
            bhlg.childForceExpandHeight = false;

            bool ok = GetResource(resId) >= cost;
            TextMeshProUGUI numTxt = UITheme.CreateText(badge, "Val", cost.ToString(), 13f, ok ? UITheme.TextPositive : UITheme.TextNegative, TextAlignmentOptions.MidlineRight, FontStyles.Bold);
            numTxt.textWrappingMode = TextWrappingModes.NoWrap;

            RectTransform icoRT = UITheme.CreateRect("Ico", badge);
            LayoutElement icoLe = icoRT.gameObject.AddComponent<LayoutElement>();
            icoLe.preferredWidth = 18f;
            icoLe.preferredHeight = 18f;
            Image icoImg = icoRT.gameObject.AddComponent<Image>();
            icoImg.preserveAspect = true;
            icoImg.raycastTarget = false;
            Sprite spr = ResolveResourceIcon(resId);
            if (spr != null)
            {
                icoImg.sprite = spr;
                icoImg.color = Color.white;
            }
            else
            {
                icoImg.sprite = UITheme.CircleSprite;
                icoImg.color = GetFallbackResourceColor(resId);
            }

            outBadges?.Add((resId, cost, numTxt));
        }

        AddBadge(d.woodCost, "holz");
        AddBadge(d.stoneCost, "stein");
        AddBadge(d.ironCost, "eisen");
        AddBadge(d.goldCost, "gold");

        if (added == 0)
        {
            TextMeshProUGUI freeTxt = UITheme.CreateText(rowParent, "Free", "Kostenlos", 12f, UITheme.TextPositive, TextAlignmentOptions.Center, FontStyles.Bold);
            freeTxt.textWrappingMode = TextWrappingModes.NoWrap;
        }
    }

    private void RefreshVisibleBuildCardsAffordability()
    {
        if (ResourceManager.Instance == null) return;
        foreach (var entry in visibleBuildCards)
        {
            if (entry.btn == null || entry.data == null) continue;
            bool afford = ResourceManager.Instance.CanAfford(entry.data.woodCost, entry.data.stoneCost, entry.data.ironCost, entry.data.goldCost);
            UITheme.SetButtonBaseColor(entry.btn, afford ? UITheme.CardBg : UITheme.ButtonDisabled);
            if (entry.autoBtn != null)
            {
                entry.autoBtn.interactable = afford;
                UITheme.SetButtonBaseColor(entry.autoBtn, afford ? UITheme.ButtonNeutral : UITheme.ButtonDisabled);
            }
            for (int i = 0; i < entry.costBadges.Count; i++)
            {
                var badge = entry.costBadges[i];
                if (badge.txt != null)
                {
                    badge.txt.color = GetResource(badge.resId) >= badge.cost ? UITheme.TextPositive : UITheme.TextNegative;
                }
            }
        }
    }

    private static string GetBuildingShortRoleHint(BuildingData d)
    {
        if (d.isWarehouseType) return "Lager und Inselkontrolle";
        if (d.isBarracks) return "Soldaten ausbilden";
        if (d.isDefenseTower) return $"{d.towerDamage} Schaden pro Treffer";
        if (d.placementRule == PlacementRule.Ship) return d.shipData != null && d.shipData.shipType == ShipType.Military ? "Kriegsschiff mit Kanonen" : "Transport und Handel";
        if (d.placementRule == PlacementRule.Pier) return "Im Wasser ziehen";
        if (d.sleepCapacity > 0 || d.producesVillagers) return $"+{Mathf.Max(2, d.sleepCapacity)} Betten & Zuwachs";
        if (!string.IsNullOrEmpty(d.productionResourceId)) return $"+{d.productionAmount} {UITheme.GetResourceDisplayName(d.productionResourceId)} / {d.productionInterval:0}s";
        return $"{d.width}x{d.height}";
    }

    // ── Army Command Bar (Clean RTS Tactical Controls) ───────────────────────

    private void BuildArmyCommandBar()
    {
        RectTransform panel = UITheme.CreateRect("ArmyCommandBar", LayerHUD);
        armyPanelGO = panel.gameObject;
        panel.anchorMin = new Vector2(0.5f, 0f);
        panel.anchorMax = new Vector2(0.5f, 0f);
        panel.pivot = new Vector2(0.5f, 0f);
        panel.anchoredPosition = new Vector2(0f, 88f);
        panel.sizeDelta = PointerInput.Mobile ? new Vector2(824, 180) : new Vector2(720f, 138f);
        UITheme.ApplyHudStyle(armyPanelGO);

        VerticalLayoutGroup vlg = armyPanelGO.AddComponent<VerticalLayoutGroup>();
        vlg.padding = new RectOffset(14, 14, 8, 8);
        vlg.spacing = 6f;
        vlg.childControlWidth = true;
        vlg.childControlHeight = true;
        vlg.childForceExpandWidth = true;

        // Top Squad Summary + Glossy Squad HP Bar
        RectTransform topRow = UITheme.CreateRect("SquadTopRow", panel);
        topRow.gameObject.AddComponent<LayoutElement>().preferredHeight = 22f;
        HorizontalLayoutGroup topHlg = topRow.gameObject.AddComponent<HorizontalLayoutGroup>();
        topHlg.spacing = 12f;
        topHlg.childAlignment = TextAnchor.MiddleLeft;
        topHlg.childControlWidth = true;
        topHlg.childControlHeight = true;

        armyCompositionText = UITheme.CreateText(topRow, "Composition", "Trupp", 12f, UITheme.TextPrimary, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
        armyCompositionText.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

        RectTransform hpBarBg = UITheme.CreateRect("SquadHPBG", topRow);
        LayoutElement hpLe = hpBarBg.gameObject.AddComponent<LayoutElement>();
        hpLe.preferredWidth = 150f; hpLe.preferredHeight = 12f;
        UITheme.ApplyPanelStyle(hpBarBg.gameObject, UITheme.PanelBgDeep, UITheme.BorderSubtle, true);

        RectTransform hpFillRT = UITheme.CreateRect("Fill", hpBarBg);
        hpFillRT.anchorMin = Vector2.zero; hpFillRT.anchorMax = Vector2.one;
        hpFillRT.offsetMin = new Vector2(1f, 1f); hpFillRT.offsetMax = new Vector2(-1f, -1f);
        armySquadHpFill = hpFillRT.gameObject.AddComponent<Image>();
        armySquadHpFill.sprite = UITheme.GlossyBarSprite;
        armySquadHpFill.type = Image.Type.Filled;
        armySquadHpFill.fillMethod = Image.FillMethod.Horizontal;
        armySquadHpFill.color = UITheme.AccentGreenHi;
        armySquadHpFill.raycastTarget = false;

        armyHintText = UITheme.CreateText(panel, "ArmyHint", "Einheiten gewählt", 12f, UITheme.TextGold, TextAlignmentOptions.Center, FontStyles.Bold);
        armyHintText.gameObject.AddComponent<LayoutElement>().preferredHeight = 18f;

        // Command Row
        RectTransform cmdRow = UITheme.CreateRect("CmdRow", panel);
        cmdRow.gameObject.AddComponent<LayoutElement>().preferredHeight = 36f;
        HorizontalLayoutGroup chlg = cmdRow.gameObject.AddComponent<HorizontalLayoutGroup>();
        chlg.spacing = 8f;
        chlg.childControlWidth = true;
        chlg.childControlHeight = true;
        chlg.childForceExpandWidth = true;

        btnCmdMove = UITheme.CreateButton(cmdRow, "CmdMove", "Bewegen", UITheme.ButtonNeutral, UITheme.BorderGoldSoft, 12f, () => SelectionManager.Instance?.BeginMoveCommand());
        btnCmdAttack = UITheme.CreateButton(cmdRow, "CmdAttack", PointerInput.Mobile ? "Angriff" : "Angriff [F]", UITheme.ButtonDanger, UITheme.BorderGoldSoft, 12f, () => SelectionManager.Instance?.BeginAttackCommand());
        btnCmdObserve = UITheme.CreateButton(cmdRow, "CmdObserve", "Patrouille", UITheme.ButtonNeutral, UITheme.BorderGoldSoft, 12f, () => SelectionManager.Instance?.BeginObserveCommand());
        Button btnCmdStop = UITheme.CreateButton(cmdRow, "CmdStop", PointerInput.Mobile ? "Stopp" : "Stopp [X]", UITheme.ButtonNeutral, UITheme.BorderSubtle, 12f, () => SelectionManager.Instance?.StopSelectedSoldiers());
        Button btnCmdForge = UITheme.CreateButton(cmdRow, "CmdForge", "Schmiede", UITheme.ButtonGold, UITheme.BorderGold, 12f, () =>
        {
            SoldierType initial = SoldierType.Bow;
            if (SelectionManager.Instance != null && SelectionManager.Instance.SelectedSoldiers.Count > 0 && SelectionManager.Instance.SelectedSoldiers[0] != null)
                initial = SelectionManager.Instance.SelectedSoldiers[0].soldierType;
            WeaponForgeUI.Instance?.Open(initial);
        });
        foreach (Button cb in new[] { btnCmdMove, btnCmdAttack, btnCmdObserve, btnCmdStop, btnCmdForge })
        {
            var t = cb.GetComponentInChildren<TextMeshProUGUI>();
            if (t != null) { t.enableAutoSizing = true; t.fontSizeMin = 9f; t.fontSizeMax = 12f; t.textWrappingMode = TextWrappingModes.NoWrap; }
        }

        // Stance Row
        RectTransform stRow = UITheme.CreateRect("StanceRow", panel);
        stRow.gameObject.AddComponent<LayoutElement>().preferredHeight = 30f;
        HorizontalLayoutGroup shlg = stRow.gameObject.AddComponent<HorizontalLayoutGroup>();
        shlg.spacing = 8f;
        shlg.childControlWidth = true;
        shlg.childControlHeight = true;
        shlg.childForceExpandWidth = true;

        UITheme.CreateText(stRow, "StLbl", "Haltung", 12f, UITheme.TextMuted, TextAlignmentOptions.MidlineRight, FontStyles.Bold)
            .gameObject.AddComponent<LayoutElement>().preferredWidth = 74f;
        btnStanceDef = UITheme.CreateButton(stRow, "StDef", "Defensiv", UITheme.ButtonGold, UITheme.BorderSubtle, 11f, () => SelectionManager.Instance?.SetSelectedSoldiersStance(SoldierStance.Defensive));
        btnStanceAgg = UITheme.CreateButton(stRow, "StAgg", "Aggressiv", UITheme.ButtonNeutral, UITheme.BorderSubtle, 11f, () => SelectionManager.Instance?.SetSelectedSoldiersStance(SoldierStance.Aggressive));
        btnStanceHold = UITheme.CreateButton(stRow, "StHold", PointerInput.Mobile ? "Position halten" : "Position halten [H]", UITheme.ButtonNeutral, UITheme.BorderSubtle, 11f, () => SelectionManager.Instance?.SetSelectedSoldiersStance(SoldierStance.HoldPosition));

        armyPanelGO.SetActive(false);
    }

    public void SetSoldierCommandState(bool hasSelection, ArmyCommandMode mode, bool waitingSecondObserve, string hint)
    {
        if (armyPanelGO == null) return;
        if (hasSelection && IsSubMenuOpen) CloseSubMenu();

        armyPanelGO.SetActive(hasSelection);
        if (!hasSelection) return;

        if (armyHintText != null) armyHintText.text = hint;

        UITheme.SetButtonBaseColor(btnCmdMove, mode == ArmyCommandMode.Move ? UITheme.ButtonGold : UITheme.ButtonNeutral);
        UITheme.SetButtonBaseColor(btnCmdAttack, mode == ArmyCommandMode.AttackMove ? UITheme.AccentRedHi : UITheme.ButtonDanger);
        UITheme.SetButtonBaseColor(btnCmdObserve, mode == ArmyCommandMode.Observe ? UITheme.ButtonPrimary : UITheme.ButtonNeutral);

        RefreshArmySquadLive();
    }

    private void RefreshArmySquadLive()
    {
        if (SelectionManager.Instance == null || SelectionManager.Instance.SelectedSoldiers.Count == 0)
        {
            if (armyPanelGO != null && armyPanelGO.activeSelf) armyPanelGO.SetActive(false);
            return;
        }

        var sel = SelectionManager.Instance.SelectedSoldiers;
        Soldier firstValid = null;
        int spear = 0, shield = 0, sword = 0, bow = 0;
        float hpSum = 0f, maxHpSum = 0f;
        bool allSameStance = true;

        for (int i = 0; i < sel.Count; i++)
        {
            Soldier s = sel[i];
            if (s == null || s.IsDead) continue;
            if (firstValid == null) firstValid = s;
            else if (s.stance != firstValid.stance) allSameStance = false;

            switch (s.soldierType)
            {
                case SoldierType.Spear: spear++; break;
                case SoldierType.Shield: shield++; break;
                case SoldierType.Sword: sword++; break;
                case SoldierType.Bow: bow++; break;
            }
            hpSum += s.currentHealth;
            maxHpSum += s.maxHealth;
        }

        if (firstValid == null)
        {
            if (armyPanelGO != null) armyPanelGO.SetActive(false);
            return;
        }

        SoldierStance st = firstValid.stance;
        UITheme.SetButtonBaseColor(btnStanceDef, allSameStance && st == SoldierStance.Defensive ? UITheme.ButtonGold : UITheme.ButtonNeutral);
        UITheme.SetButtonBaseColor(btnStanceAgg, allSameStance && st == SoldierStance.Aggressive ? UITheme.ButtonGold : UITheme.ButtonNeutral);
        UITheme.SetButtonBaseColor(btnStanceHold, allSameStance && st == SoldierStance.HoldPosition ? UITheme.ButtonGold : UITheme.ButtonNeutral);

        List<string> comp = new List<string>();
        if (spear > 0) comp.Add($"<color=#F2C25C>Speer</color> x{spear}");
        if (shield > 0) comp.Add($"<color=#64B5F6>Schild</color> x{shield}");
        if (sword > 0) comp.Add($"<color=#F56B6B>Schwert</color> x{sword}");
        if (bow > 0) comp.Add($"<color=#6FE38B>Bogen</color> x{bow}");
        if (armyCompositionText != null) armyCompositionText.text = string.Join("   ·   ", comp);

        if (armySquadHpFill != null)
        {
            float avgPct = maxHpSum > 0f ? Mathf.Clamp01(hpSum / maxHpSum) : 1f;
            armySquadHpFill.fillAmount = avgPct;
            armySquadHpFill.color = Color.Lerp(UITheme.AccentRedHi, UITheme.AccentGreenHi, avgPct);
        }
    }

    // ── Placement Mode Banner ────────────────────────────────────────────────

    private void BuildPlacementBanner()
    {
        RectTransform rt = UITheme.CreateRect("PlacementBanner", LayerHUD);
        placementBannerGO = rt.gameObject;
        rt.anchorMin = new Vector2(0.5f, 1f);
        rt.anchorMax = new Vector2(0.5f, 1f);
        rt.pivot = new Vector2(0.5f, 1f);
        rt.anchoredPosition = new Vector2(0f, -72f);
        rt.sizeDelta = PointerInput.Mobile ? new Vector2(1020, 64) : new Vector2(920f, 48f);
        Image bg = UITheme.ApplyPanelStyle(placementBannerGO, UITheme.PanelBg, UITheme.BorderGold, true);
        bg.raycastTarget = true;

        HorizontalLayoutGroup hlg = placementBannerGO.AddComponent<HorizontalLayoutGroup>();
        hlg.padding = new RectOffset(14, 14, 4, 4);
        hlg.spacing = 10f;
        hlg.childAlignment = TextAnchor.MiddleCenter;
        hlg.childControlWidth = true;
        hlg.childControlHeight = true;
        hlg.childForceExpandWidth = false;

        placementBannerTitle = UITheme.CreateText(rt, "Title", "", 14f, UITheme.TextGold, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
        placementBannerTitle.textWrappingMode = TextWrappingModes.NoWrap;

        placementBannerCostRow = UITheme.CreateRect("CostRow", rt);
        placementBannerCostRow.gameObject.AddComponent<LayoutElement>().minHeight = 24f;

        placementBannerHint = UITheme.CreateText(rt, "Hint", "", 12f, UITheme.TextSecondary, TextAlignmentOptions.MidlineRight);
        placementBannerHint.textWrappingMode = TextWrappingModes.NoWrap;

        Button rotateBtn = UITheme.CreateButton(rt, "RotateBtn", "Drehen", UITheme.ButtonNeutral, UITheme.BorderGoldSoft, 12f,
            () => PlacementManager.Instance?.RotateOrFlipCurrent());
        placementRotateBtnGO = rotateBtn.gameObject;
        LayoutElement rotLe = placementRotateBtnGO.AddComponent<LayoutElement>();
        rotLe.preferredWidth = 76f;
        rotLe.preferredHeight = 32f;

        Button confirmBtn = UITheme.CreateButton(rt, "ConfirmBtn", "Bauen", UITheme.ButtonPrimary, UITheme.BorderGold, 12f,
            () => PlacementManager.Instance?.ConfirmCurrentPlacement());
        placementConfirmBtnGO = confirmBtn.gameObject;
        LayoutElement confLe = placementConfirmBtnGO.AddComponent<LayoutElement>();
        confLe.preferredWidth = 76f;
        confLe.preferredHeight = 32f;

        Button cancelBtn = UITheme.CreateButton(rt, "CancelBtn", "Abbruch", UITheme.ButtonDanger, UITheme.BorderGoldSoft, 12f,
            () => PlacementManager.Instance?.CancelPlacement());
        LayoutElement canLe = cancelBtn.gameObject.AddComponent<LayoutElement>();
        canLe.preferredWidth = 78f;
        canLe.preferredHeight = 32f;

        placementBannerGO.SetActive(false);
    }

    public void ShowPlacementBanner(BuildingData data)
    {
        if (placementBannerGO == null || data == null) return;
        activePlacementBannerData = data;
        placementBannerTitle.text = $"Bauen: {UITheme.GetLocalizedBuildingName(data)}";
        PopulateCostIconRow(placementBannerCostRow, data, null);
        bool isPier = data.placementRule == PlacementRule.Pier;
        placementBannerHint.text = PointerInput.Mobile
            ? (isPier ? "Vom Ufer ins Wasser ziehen" : "Bauplatz antippen, dann Bauen")
            : isPier
            ? "·  Im Wasser ziehen (Rechtsklick-Ziehen = Kamera)"
            : "·  LMB: Bauen  ·  [R] Drehen  ·  Rechtsklick = Abbruch";
        if (placementRotateBtnGO != null) placementRotateBtnGO.SetActive(!isPier);
        if (placementConfirmBtnGO != null) placementConfirmBtnGO.SetActive(!isPier);
        placementBannerGO.SetActive(true);
    }

    public void HidePlacementBanner()
    {
        activePlacementBannerData = null;
        if (placementBannerGO != null) placementBannerGO.SetActive(false);
    }

    // ── Tooltip System ───────────────────────────────────────────────────────

    private void BuildTooltipUI()
    {
        tooltipRT = UITheme.CreateRect("ResourceTooltip", LayerTooltips);
        tooltipRT.pivot = new Vector2(0f, 1f);
        tooltipRT.sizeDelta = new Vector2(310f, 100f);
        Image bg = UITheme.ApplyPanelStyle(tooltipRT.gameObject, UITheme.PanelBgDeep, UITheme.BorderGold, true);
        bg.raycastTarget = false;

        VerticalLayoutGroup vlg = tooltipRT.gameObject.AddComponent<VerticalLayoutGroup>();
        vlg.padding = new RectOffset(12, 12, 10, 10);
        tooltipRT.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        tooltipText = UITheme.CreateText(tooltipRT, "TooltipText", "", 13f, UITheme.TextPrimary, TextAlignmentOptions.TopLeft);
        tooltipRT.gameObject.SetActive(false);
    }

    public void ShowTooltip(string resourceId, Vector2 screenPos)
    {
        if (tooltipRT == null) return;
        hoveredTooltipResourceId = resourceId;
        tooltipRefreshTimer = 0f;
        RefreshResourceTooltipBody(resourceId);
        tooltipRT.gameObject.SetActive(true);
        UpdateTooltipHoverPosition(screenPos);
    }

    public void UpdateTooltipHoverPosition(Vector2 screenPos)
    {
        if (tooltipRT == null || !tooltipRT.gameObject.activeSelf) return;
        RectTransform layerRT = LayerTooltips as RectTransform;
        if (layerRT == null) return;

        if (RectTransformUtility.ScreenPointToLocalPointInRectangle(layerRT, screenPos, null, out Vector2 localPt))
        {
            Rect r = layerRT.rect;
            float tipW = tooltipRT.rect.width > 10f ? tooltipRT.rect.width : 310f;
            float tipH = tooltipRT.rect.height > 10f ? tooltipRT.rect.height : 120f;
            float x = Mathf.Clamp(localPt.x + 16f, r.xMin + 10f, r.xMax - tipW - 10f);
            float y = Mathf.Clamp(localPt.y - 16f, r.yMin + tipH + 10f, r.yMax - 68f);
            tooltipRT.anchoredPosition = new Vector2(x, y);
        }
    }

    public void HideTooltip()
    {
        hoveredTooltipResourceId = null;
        if (tooltipRT != null) tooltipRT.gameObject.SetActive(false);
    }

    private void RefreshResourceTooltipBody(string resourceId)
    {
        if (tooltipText == null) return;
        string name = displayNames.TryGetValue(resourceId, out string dn) ? dn : resourceId;
        List<string> lines = new List<string>();

        if (resourceId == "stimmung")
        {
            lines.Add($"<b><color=#F2C25C>Stimmung: {GetResource("stimmung")}%</color></b>");
            VillagerManager.Instance?.AppendMoodTooltipBreakdown(lines);
        }
        else if (resourceId == "bevolkerung")
        {
            int total = GetResource("bevolkerung");
            int max = GetMaxPopulation();
            int free = GetResource("dorfbewohner");
            int workers = GetResource("arbeiter");
            int beds = VillagerManager.Instance != null ? VillagerManager.Instance.GetTotalLocalBeds() : 0;
            lines.Add($"<b><color=#F2C25C>Bevölkerung: {total} / {max}</color></b>");
            lines.Add($"Freie Bürger: {free}   |   Freie Bauarbeiter: {workers}");
            lines.Add($"Verfügbare Schlafplätze: {beds}");
            lines.Add("<color=#94A3B8>Baue & verbessere Häuser für mehr Betten und Wachstum.</color>");
        }
        else if (resourceId == "soldaten")
        {
            bool hasFruit = GetResource("wüstenfrucht") > 0;
            lines.Add($"<b><color=#F2C25C>Armee: {GetResource("soldaten")} / {GetMaxResource("soldaten")}</color></b>");
            lines.Add("Speer > Schild | Schwert > Speer & Gebäude");
            lines.Add("Schild blockt Pfeile | Bogen > Schwert");
            lines.Add(hasFruit
                ? "<color=#FF8FCC>Frucht-Heilboost AKTIV:</color> 10 HP/s außer Kampf!"
                : "<color=#6FE38B>Regeneration:</color> 3.5 HP/s (mit Früchten: 10 HP/s!)");
        }
        else
        {
            List<string> breakdown = new List<string>();
            CalculateResourceRates(resourceId, out float prod, out float cons, breakdown);
            float net = prod - cons;
            string netCol = net >= 0f ? "#6FE38B" : "#F56B6B";
            lines.Add($"<b><color=#F2C25C>{name}: {GetResource(resourceId)}</color></b>");
            lines.Add($"Bilanz: <color={netCol}>{(net >= 0f ? "+" : "")}{net:0.0}/Min</color>");
            if (resourceId == "wüstenfrucht")
            {
                lines.Add("<color=#FF8FCC>Armee-Bonus:</color> Boostet Soldaten-Heilung auf 10 HP/s!");
            }
            if (breakdown.Count > 0)
            {
                lines.AddRange(breakdown);
            }
            else
            {
                lines.Add("<color=#94A3B8>Keine aktiven Produzenten.</color>");
            }
        }

        tooltipText.text = string.Join("\n", lines);
    }

    // ── Interactive Minimap (Bottom-Right) ───────────────────────────────────

    private void BuildMinimapUI()
    {
        RectTransform frame = UITheme.CreateRect("MinimapFrame", LayerHUD);
        frame.anchorMin = new Vector2(1f, 0f);
        frame.anchorMax = new Vector2(1f, 0f);
        frame.pivot = new Vector2(1f, 0f);
        // Keep the entire chart and its controls below the side panels at y = 232.
        bool touch = PointerInput.Mobile;
        frame.anchoredPosition = new Vector2(-12, 8);
        frame.sizeDelta = new Vector2(touch ? 216 : 184, 216);
        UITheme.ApplyHudStyle(frame.gameObject);

        RectTransform controls = frame;
        if (touch)
        {
            controls = UITheme.CreateRect("MapTools", frame);
            controls.anchorMin = controls.anchorMax = new Vector2(0, 1);
            controls.pivot = Vector2.one;
            controls.anchoredPosition = new Vector2(-6, 0);
            controls.sizeDelta = new Vector2(104, 56);
            UITheme.ApplyHudStyle(controls.gameObject);
        }

        compassRose = UITheme.CreateIcon(controls, "Compass", UITheme.GetUiIcon("icon_compass"), touch ? 44 : 32).rectTransform;
        compassRose.anchorMin = compassRose.anchorMax = new Vector2(0, 1);
        compassRose.anchoredPosition = touch ? new Vector2(28, -28) : new Vector2(22, -20);

        if (!touch)
        {
            var title = UITheme.CreateText(frame, "MiniTitle", "Weltkarte", 14f, UITheme.TextGold,
                TextAlignmentOptions.Center, FontStyles.Bold);
            mapTitle = title.gameObject;
            title.rectTransform.anchorMin = title.rectTransform.anchorMax = new Vector2(.5f, 1);
            title.rectTransform.sizeDelta = new Vector2(100, 32);
            title.rectTransform.anchoredPosition = new Vector2(0, -20);
        }

        Button miniHome = UITheme.CreateButton(controls, "MiniHome", "", Color.clear, onClick: () =>
        {
            if (CameraController.Instance != null && GameManager.Instance != null)
                CameraController.Instance.FocusOnWorldPosition(GameManager.Instance.LocalHomeIslandPos);
        });
        var home = (RectTransform)miniHome.transform;
        home.anchorMin = home.anchorMax = Vector2.one;
        home.anchoredPosition = touch ? new Vector2(-28, -28) : new Vector2(-22, -20);
        home.sizeDelta = Vector2.one * (touch ? 46 : 34);
        UITheme.CreateIcon(home, "Home", UITheme.GetUiIcon("icon_home"), touch ? 42 : 30);

        minimapRect = UITheme.CreateRect("MinimapSurface", frame);
        minimapRect.anchorMin = Vector2.zero; minimapRect.anchorMax = Vector2.one;
        minimapRect.offsetMin = new Vector2(8, 8);
        minimapRect.offsetMax = new Vector2(-8, touch ? -8 : -40);

        minimapTex = new Texture2D(MinimapRes, MinimapRes, TextureFormat.RGBA32, false);
        minimapTex.filterMode = FilterMode.Point;
        minimapPixels = new Color32[MinimapRes * MinimapRes];

        minimapImage = minimapRect.gameObject.AddComponent<RawImage>();
        minimapImage.texture = minimapTex;

        MinimapClickHandler clickHandler = minimapRect.gameObject.AddComponent<MinimapClickHandler>();
        clickHandler.minimapRect = minimapRect;

        var comp = UITheme.CreateRect(touch ? "Mobile3DControls" : "Compass3DBar", controls);
        compass3DPanel = comp.gameObject;
        comp.anchorMin = comp.anchorMax = new Vector2(.5f, 1);
        comp.pivot = new Vector2(.5f, 1);
        comp.anchoredPosition = new Vector2(0, touch ? -62 : -5);
        comp.sizeDelta = touch ? new Vector2(104, 154) : new Vector2(100, 30);

        Button OrbitButton(string name, string label, Vector2 delta, float x, float y, float width, bool reset = false)
        {
            var button = UITheme.CreateButton(comp, name, label, reset ? UITheme.ButtonGold : UITheme.ButtonNeutral,
                fontSize: touch ? 19 : 14, onClick: () =>
                {
                    if (Camera.main != null) IslesView.Orbit(Camera.main, delta, reset);
                    RefreshViewModeHud();
                });
            var rect = (RectTransform)button.transform;
            rect.anchorMin = rect.anchorMax = new Vector2(.5f, 1);
            rect.pivot = new Vector2(.5f, 1);
            rect.sizeDelta = new Vector2(width, touch ? 48 : 30);
            rect.anchoredPosition = new Vector2(x, -y);
            return button;
        }

        float offset = touch ? 27 : 36;
        float turnWidth = touch ? 50 : 28;
        OrbitButton(touch ? "TurnLeft" : "OrbitLeft", "<", new Vector2(-180, 0), -offset, 0, turnWidth);
        txtCompass3D = OrbitButton(touch ? "North" : "OrbitReset", "N", Vector2.zero, 0, touch ? 53 : 0,
            touch ? 104 : 36, true).GetComponentInChildren<TextMeshProUGUI>();
        OrbitButton(touch ? "TurnRight" : "OrbitRight", ">", new Vector2(180, 0), offset, 0, turnWidth);
        if (touch)
        {
            OrbitButton("TiltUp", "+", new Vector2(0, -75), -27, 106, 50);
            OrbitButton("TiltDown", "-", new Vector2(0, 75), 27, 106, 50);
        }
        RefreshViewModeHud();
    }

    private void RefreshViewModeHud()
    {
        int curMode = IslesView.CurrentMode;
        bool is3D = curMode > 0;
        if (curMode != lastSyncedViewMode)
        {
            lastSyncedViewMode = curMode;
            if (mapTitle != null) mapTitle.SetActive(!is3D);
            if (!is3D && compassRose != null)
            {
                compassAngle = 0;
                compassRose.localRotation = Quaternion.identity;
            }
            if (txtViewModeToggle != null)
            {
                txtViewModeToggle.text = ViewModeLabel(is3D);
            }
            if (btnViewModeToggle != null)
            {
                UITheme.SetButtonBaseColor(btnViewModeToggle, is3D ? UITheme.ButtonPrimary : UITheme.ButtonNeutral);
            }
        }
        if (compass3DPanel != null)
        {
            if (compass3DPanel.activeSelf != is3D) compass3DPanel.SetActive(is3D);
            if (is3D && txtCompass3D != null)
            {
                float yaw = Mathf.Repeat(IslesView.CurrentYaw, 360f);
                txtCompass3D.text = CompassDirections[Mathf.RoundToInt(yaw / 45f) % 8];
            }
        }
    }

    private readonly List<Vector3> minimapVision = new();
    private int minimapVersion = -1;
    private static Vector2 MinimapPoint(int x, int y, float half) =>
        new Vector2(Mathf.Lerp(-half, half, (float)x / (MinimapRes - 1)),
                    Mathf.Lerp(-half, half, (float)y / (MinimapRes - 1)));

    private static Color32 TerrainColor(Vector2 point)
    {
        if (IslandManager.IsLake(point)) return new Color32(34, 112, 146, 255);
        if (IslandManager.IsLand(point)) return new Color32(78, 126, 72, 255);
        return new Color32(20, 48, 82, 255);
    }

    private void DiscoverMinimapCell(Vector2Int cell)
    {
        // Fall back to the full pass after generation, a reset or any missed notification.
        if (terrainVersion < 0 || terrainVersion + 1 != FogProjector.ExplorationVersion ||
            terrainHalf * 2 < MinimapRes || !IslandManager.Instance || !IslandManager.Instance.IsGenerated) return;
        terrainVersion++;
        int x = Mathf.RoundToInt(Mathf.InverseLerp(-terrainHalf, terrainHalf, cell.x) * (MinimapRes - 1));
        int y = Mathf.RoundToInt(Mathf.InverseLerp(-terrainHalf, terrainHalf, cell.y) * (MinimapRes - 1));
        var point = MinimapPoint(x, y, terrainHalf);
        if (Vector2Int.RoundToInt(point) == cell) minimapTerrain[y * MinimapRes + x] = TerrainColor(point);
    }

    private void UpdateMinimapTexture()
    {
        if (minimapTex == null || minimapPixels == null) return;
        float gridSize = GridManager.Instance != null ? GridManager.Instance.GetGridSize() : 700f;
        float half = gridSize * 0.5f;

        // Terrain and exploration are static between discoveries. Repaint units and camera separately.
        if (terrainVersion != FogProjector.ExplorationVersion || half != terrainHalf)
        {
            terrainVersion = IslandManager.Instance && IslandManager.Instance.IsGenerated ?
                FogProjector.ExplorationVersion : -1;
            terrainHalf = half;
            for (int y = 0; y < MinimapRes; y++)
            for (int x = 0; x < MinimapRes; x++)
            {
                var point = MinimapPoint(x, y, half);
                minimapTerrain[y * MinimapRes + x] = FogProjector.IsExplored(point)
                    ? TerrainColor(point) : new Color32(13, 19, 29, 255);
            }
        }
        FogProjector.VisionChanged(minimapVision, ref minimapVersion);
        System.Array.Copy(minimapTerrain, minimapPixels, minimapTerrain.Length);

        // Draw Buildings (enemy buildings respect live FogProjector.IsVisible so no fog leak!)
        for (int i = 0; i < BuildingInstance.AllBuildings.Count; i++)
        {
            BuildingInstance b = BuildingInstance.AllBuildings[i];
            if (b == null) continue;
            if (!b.isLocal && !FogProjector.VisibleIn(minimapVision, b.transform.position)) continue;

            Color c = PlayerColorUtility.GetColorForActor(b.ownerActorNumber, b.isLocal);
            int rad = (b.data != null && b.data.isWarehouseType) ? 2 : 1;
            PlotMinimapDot(b.transform.position, half, c, rad);
        }

        // Draw Ships (friendly + visible enemy fleets!)
        for (int i = 0; i < Ship.ActiveShips.Count; i++)
        {
            Ship ship = Ship.ActiveShips[i];
            if (ship == null || ship.currentHP <= 0) continue;
            if (!ship.isLocal && !FogProjector.VisibleIn(minimapVision, ship.transform.position)) continue;
            Color sc = ship.isLocal ? new Color(0.98f, 0.86f, 0.36f) : new Color(1f, 0.38f, 0.28f);
            PlotMinimapDot(ship.transform.position, half, sc, ship.shipLevel >= 3 ? 2 : 1);
        }

        // Draw Soldiers (skip embarked invisible units & enemy soldiers outside live sight!)
        for (int i = 0; i < Soldier.ActiveSoldiers.Count; i++)
        {
            Soldier s = Soldier.ActiveSoldiers[i];
            if (s == null || s.IsDead || s.isEmbarked) continue;
            if (!s.IsOwnedByLocalPlayer && !FogProjector.VisibleIn(minimapVision, s.Position2D)) continue;
            PlotMinimapDot(s.Position2D, half, s.IsOwnedByLocalPlayer ? Color.white : Color.red, 1);
        }

        // Draw pulsing combat alert pings!
        float now = Time.unscaledTime;
        for (int i = minimapPings.Count - 1; i >= 0; i--)
        {
            if (now >= minimapPings[i].expiresAt) { minimapPings.RemoveAt(i); continue; }
            bool bright = Mathf.FloorToInt(now * 5f) % 2 == 0;
            if (bright) PlotMinimapDot(minimapPings[i].pos, half, minimapPings[i].color, 3);
        }

        if (IslesView.Is3D(Camera.main))
        {
            Camera cam=Camera.main;
            Vector2 center=cam.transform.position;
            Vector2 right=IslesView.GroundDelta(cam,Vector2.right*cam.orthographicSize*cam.aspect);
            Vector2 up=IslesView.GroundDelta(cam,Vector2.up*cam.orthographicSize);
            void Edge(Vector2 a,Vector2 b)
            {
                int steps=Mathf.Clamp(Mathf.CeilToInt((a-b).magnitude*MinimapRes/half),1,MinimapRes*4);
                for(int i=0;i<=steps;i++){
                    Vector2 p=Vector2.Lerp(a,b,i/(float)steps);
                    if(Mathf.Abs(p.x)<=half&&Mathf.Abs(p.y)<=half)
                        PlotMinimapDot(p,half,new Color32(250,220,120,255),1);
                }
            }
            Edge(center-right-up,center+right-up);
            Edge(center-right+up,center+right+up);
            Edge(center-right-up,center-right+up);
            Edge(center+right-up,center+right+up);
        }
        else if (Camera.main != null)
        {
            Camera cam = Camera.main;
            float camHalfH = cam.orthographicSize;
            float camHalfW = camHalfH * cam.aspect;
            Vector3 cp = cam.transform.position;

            int x0 = Mathf.Clamp(Mathf.RoundToInt(Mathf.InverseLerp(-half, half, cp.x - camHalfW) * (MinimapRes - 1)), 0, MinimapRes - 2);
            int x1 = Mathf.Clamp(Mathf.RoundToInt(Mathf.InverseLerp(-half, half, cp.x + camHalfW) * (MinimapRes - 1)), 1, MinimapRes - 1);
            int y0 = Mathf.Clamp(Mathf.RoundToInt(Mathf.InverseLerp(-half, half, cp.y - camHalfH) * (MinimapRes - 1)), 0, MinimapRes - 2);
            int y1 = Mathf.Clamp(Mathf.RoundToInt(Mathf.InverseLerp(-half, half, cp.y + camHalfH) * (MinimapRes - 1)), 1, MinimapRes - 1);
            Color32 vpCol = new Color32(250, 220, 120, 255);

            // 2-texel frame so all 4 edges ALWAYS stay razor-sharp at every resolution!
            for (int x = x0; x <= x1; x++)
            {
                minimapPixels[y0 * MinimapRes + x] = vpCol;
                minimapPixels[(y0 + 1) * MinimapRes + x] = vpCol;
                minimapPixels[y1 * MinimapRes + x] = vpCol;
                minimapPixels[(y1 - 1) * MinimapRes + x] = vpCol;
            }
            for (int y = y0; y <= y1; y++)
            {
                minimapPixels[y * MinimapRes + x0] = vpCol;
                minimapPixels[y * MinimapRes + (x0 + 1)] = vpCol;
                minimapPixels[y * MinimapRes + x1] = vpCol;
                minimapPixels[y * MinimapRes + (x1 - 1)] = vpCol;
            }
        }

        minimapTex.SetPixels32(minimapPixels);
        minimapTex.Apply(false);
    }

    private void PlotMinimapDot(Vector2 worldPos, float half, Color color, int radius)
    {
        int px = Mathf.RoundToInt(Mathf.InverseLerp(-half, half, worldPos.x) * (MinimapRes - 1));
        int py = Mathf.RoundToInt(Mathf.InverseLerp(-half, half, worldPos.y) * (MinimapRes - 1));
        Color32 c32 = color;
        for (int dy = -radius; dy <= radius; dy++)
        {
            int y = py + dy;
            if (y < 0 || y >= MinimapRes) continue;
            for (int dx = -radius; dx <= radius; dx++)
            {
                int x = px + dx;
                if (x < 0 || x >= MinimapRes) continue;
                minimapPixels[y * MinimapRes + x] = c32;
            }
        }
    }

    // ── Statistics Modal ─────────────────────────────────────────────────────

    private void BuildStatisticsModal()
    {
        RectTransform root = UITheme.CreateRect("StatisticsModal", LayerModals);
        statisticsModal = root.gameObject;
        root.anchorMin = Vector2.zero;
        root.anchorMax = Vector2.one;
        root.offsetMin = Vector2.zero;
        root.offsetMax = Vector2.zero;

        Image dim = statisticsModal.AddComponent<Image>();
        dim.color = UITheme.BackdropDim;
        Button bgBtn = statisticsModal.AddComponent<Button>();
        bgBtn.transition = Selectable.Transition.None;
        bgBtn.onClick.AddListener(CloseStatistics);
        statsAnimator = statisticsModal.AddComponent<UIPanelAnimator>();

        RectTransform win = UITheme.CreateRect("StatsWindow", root);
        win.anchorMin = new Vector2(0.5f, 0.5f);
        win.anchorMax = new Vector2(0.5f, 0.5f);
        win.pivot = new Vector2(0.5f, 0.5f);
        win.sizeDelta = new Vector2(1060f, 660f);
        Image winImg = UITheme.ApplyPanelStyle(win.gameObject, UITheme.PanelBg, UITheme.BorderGold);
        winImg.raycastTarget = true;
        statsAnimator.windowTarget = win;

        Image statsIco = UITheme.CreateIcon(win, "StatsIco", UITheme.GetUiIcon("icon_stats"), 30f);
        statsIco.rectTransform.anchorMin = new Vector2(0f, 1f); statsIco.rectTransform.anchorMax = new Vector2(0f, 1f);
        statsIco.rectTransform.pivot = new Vector2(0f, 1f); statsIco.rectTransform.anchoredPosition = new Vector2(24f, -18f);

        TextMeshProUGUI title = UITheme.CreateText(win, "Title", "Statistik", 23f, UITheme.TextGold, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
        title.rectTransform.anchorMin = new Vector2(0f, 1f);
        title.rectTransform.anchorMax = new Vector2(0.8f, 1f);
        title.rectTransform.pivot = new Vector2(0f, 1f);
        title.rectTransform.anchoredPosition = new Vector2(64f, -16f);
        title.rectTransform.sizeDelta = new Vector2(560f, 36f);

        Button closeBtn = UITheme.CreateButton(win, "CloseStats", "×", UITheme.ButtonNeutral, UITheme.BorderGoldSoft, 15f, CloseStatistics);
        RectTransform cRT = closeBtn.GetComponent<RectTransform>();
        cRT.anchorMin = new Vector2(1f, 1f);
        cRT.anchorMax = new Vector2(1f, 1f);
        cRT.pivot = new Vector2(1f, 1f);
        cRT.anchoredPosition = new Vector2(-18f, -16f);
        cRT.sizeDelta = new Vector2(36f, 36f);

        // Tabs row (includes Food income charts too!)
        RectTransform tabRow = UITheme.CreateRect("StatsTabs", win);
        tabRow.anchorMin = new Vector2(0f, 1f);
        tabRow.anchorMax = new Vector2(1f, 1f);
        tabRow.pivot = new Vector2(0.5f, 1f);
        tabRow.anchoredPosition = new Vector2(0f, -66f);
        tabRow.sizeDelta = new Vector2(-48f, 38f);
        HorizontalLayoutGroup thlg = tabRow.gameObject.AddComponent<HorizontalLayoutGroup>();
        thlg.spacing = 6f;
        thlg.childControlWidth = true;
        thlg.childControlHeight = true;
        thlg.childForceExpandWidth = true;

        string[] tabs = { "Bewohner", "Stimmung", "Armee", "Holz/m", "Stein/m", "Eisen/m", "Gold/m", "Weizen/m", "Fleisch/m", "Frucht/m" };
        statsTabButtons.Clear();
        for (int i = 0; i < tabs.Length; i++)
        {
            int idx = i;
            Button tb = UITheme.CreateButton(tabRow, "Tab_" + idx, tabs[idx], idx == 0 ? UITheme.ButtonGold : UITheme.ButtonNeutral, UITheme.BorderSubtle, 11.5f, () => SelectStatsTab(idx));
            statsTabButtons.Add(tb);
        }

        // Left summary column
        RectTransform leftCard = UITheme.CreateRect("SummaryCard", win);
        leftCard.anchorMin = new Vector2(0f, 0f);
        leftCard.anchorMax = new Vector2(0.30f, 1f);
        leftCard.offsetMin = new Vector2(26f, 24f);
        leftCard.offsetMax = new Vector2(-8f, -120f);
        UITheme.ApplyPanelStyle(leftCard.gameObject, UITheme.CardBg, UITheme.BorderSubtle, true);

        statsSummaryText = UITheme.CreateText(leftCard, "SummaryText", "", 14f, UITheme.TextPrimary, TextAlignmentOptions.TopLeft);
        statsSummaryText.rectTransform.anchorMin = Vector2.zero;
        statsSummaryText.rectTransform.anchorMax = Vector2.one;
        statsSummaryText.rectTransform.offsetMin = new Vector2(14f, 14f);
        statsSummaryText.rectTransform.offsetMax = new Vector2(-14f, -14f);

        // Right graph card
        RectTransform graphCard = UITheme.CreateRect("GraphCard", win);
        graphCard.anchorMin = new Vector2(0.30f, 0f);
        graphCard.anchorMax = new Vector2(1f, 1f);
        graphCard.offsetMin = new Vector2(8f, 24f);
        graphCard.offsetMax = new Vector2(-26f, -120f);
        UITheme.ApplyPanelStyle(graphCard.gameObject, UITheme.PanelBgDeep, UITheme.BorderSubtle, true);

        lineChart = graphCard.gameObject.AddComponent<UI_LineChart>();

        statisticsModal.SetActive(false);
    }

    public void ToggleStatistics()
    {
        if (statisticsModal == null) return;
        if (statisticsModal.activeSelf) CloseStatistics();
        else
        {
            CloseAllModalsExcept("stats");
            statsAnimator.ShowAnimated();
            SelectStatsTab(activeStatsTab);
        }
    }

    public void CloseStatistics()
    {
        if (statisticsModal != null && statisticsModal.activeSelf)
            statsAnimator.HideAnimated();
    }

    private void SelectStatsTab(int idx)
    {
        activeStatsTab = idx;
        for (int i = 0; i < statsTabButtons.Count; i++)
            UITheme.SetButtonBaseColor(statsTabButtons[i], i == idx ? UITheme.ButtonGold : UITheme.ButtonNeutral);

        if (statsSummaryText != null)
        {
            int buildings = 0;
            foreach (var b in BuildingInstance.AllBuildings) if (b != null && b.isLocal) buildings++;
            int beds = VillagerManager.Instance != null ? VillagerManager.Instance.GetTotalLocalBeds() : 0;
            statsSummaryText.text =
                $"<color=#F2C25C><b>ÜBERSICHT</b></color>\n\n" +
                $"Tag: <b>{(DayNightManager.Instance != null ? DayNightManager.Instance.currentDay : 1)}</b>\n" +
                $"Bewohner: <b>{GetResource("bevolkerung")}/{GetMaxPopulation()}</b>\n" +
                $"Schlafplätze: <b>{beds}</b>\n" +
                $"Stimmung: <b>{GetResource("stimmung")}%</b>\n" +
                $"Armee: <b>{GetResource("soldaten")}/{GetMaxResource("soldaten")}</b>\n" +
                $"Eigene Gebäude: <b>{buildings}</b>\n" +
                $"Eigene Lagerhäuser: <b>{(WarehouseManager.Instance != null ? WarehouseManager.Instance.GetLocalWarehouseCount() : 0)}</b>";
        }

        if (ResourceHistory.Instance == null || lineChart == null) return;
        var d = ResourceHistory.Instance.data;
        List<float> series = idx switch
        {
            0 => d.popHistory,
            1 => d.moodHistory,
            2 => d.soldierHistory,
            3 => d.woodIncomeHistory,
            4 => d.stoneIncomeHistory,
            5 => d.ironIncomeHistory,
            6 => d.goldIncomeHistory,
            7 => d.wheatIncomeHistory,
            8 => d.meatIncomeHistory,
            _ => d.fruitIncomeHistory
        };
        Color col = idx switch
        {
            0 => UITheme.AccentBlueHi,
            1 => UITheme.AccentGreenHi,
            2 => UITheme.AccentRedHi,
            7 => new Color(0.96f, 0.84f, 0.32f),
            8 => new Color(0.95f, 0.48f, 0.44f),
            9 => new Color(0.94f, 0.48f, 0.78f),
            _ => UITheme.AccentGold
        };
        lineChart.ShowGraph(series, col);
    }

    // ── Pause / Settings / Help Modal ────────────────────────────────────────

    private System.Action refreshSettings, refreshSliderLabels;
    private Button pauseSaveButton, pauseExportButton;
    private TextMeshProUGUI pauseSaveStatus;
    private bool pauseSaveBusy;

    private void BuildPauseMenuModal()
    {
        RectTransform root = UITheme.CreateRect("PauseMenuModal", LayerModals);
        pauseMenuModal = root.gameObject;
        root.anchorMin = Vector2.zero; root.anchorMax = Vector2.one;
        root.offsetMin = root.offsetMax = Vector2.zero;
        root.gameObject.AddComponent<Image>().color = new Color32(3, 14, 21, 135);
        pauseAnimator = root.gameObject.AddComponent<UIPanelAnimator>();

        var fit = UITheme.CreateRect("SettingsBounds", root);
        fit.anchorMin = fit.anchorMax = fit.pivot = Vector2.one * .5f;
        fit.sizeDelta = new Vector2(840, 590);
        fit.gameObject.AddComponent<SettingsFit>();
        RectTransform win = UITheme.CreateRect("PauseWindow", fit);
        win.anchorMin = win.anchorMax = win.pivot = Vector2.one * .5f;
        win.sizeDelta = new Vector2(840, 590);
        UITheme.ApplyHudStyle(win.gameObject); // same nine-sliced maritime glass and brass frame as the HUD
        pauseAnimator.windowTarget = win;
        // Fixed outer regions keep the content independent of sprite layout preferences.
        void Region(RectTransform rect, bool bottom, float inset, float height)
        {
            rect.anchorMin = new Vector2(0, bottom ? 0 : 1);
            rect.anchorMax = new Vector2(1, bottom ? 0 : 1);
            rect.offsetMin = new Vector2(22, bottom ? inset : -inset - height);
            rect.offsetMax = new Vector2(-22, bottom ? inset + height : -inset);
        }
        void FixedHeight(GameObject go, float height)
        {
            var le = UITheme.GetOrAdd<LayoutElement>(go);
            le.minHeight = le.preferredHeight = height;
            le.flexibleHeight = 0;
            le.layoutPriority = 10;
        }

        RectTransform Row(Transform parent, string name, float height, bool equal = false)
        {
            var line = UITheme.CreateRect(name, parent);
            FixedHeight(line.gameObject, height);
            var flow = line.gameObject.AddComponent<HorizontalLayoutGroup>();
            flow.spacing = 10;
            flow.childAlignment = TextAnchor.MiddleLeft;
            flow.childControlWidth = flow.childControlHeight = true;
            flow.childForceExpandWidth = equal;
            flow.childForceExpandHeight = true;
            return line;
        }
        refreshSliderLabels = null;
        var header = Row(win, "Header", 48);
        Region(header, false, 18, 48);
        UITheme.CreateIcon(header, "Compass", UITheme.GetUiIcon("icon_compass"), 40);
        UITheme.CreateText(header, "Title", "SPIELMENÜ", 23, UITheme.TextGold,
            TextAlignmentOptions.MidlineLeft, FontStyles.Bold).gameObject.AddComponent<LayoutElement>().flexibleWidth = 1;
        var close = UITheme.CreateButton(header, "Close", PointerInput.Mobile ? "×" : "Esc", Color.clear,
            UITheme.BorderGoldSoft, PointerInput.Mobile ? 24 : 14, TogglePauseMenu);
        var closeSize = close.gameObject.AddComponent<LayoutElement>();
        closeSize.minWidth = closeSize.preferredWidth = 52;
        closeSize.minHeight = closeSize.preferredHeight = 36;
        closeSize.flexibleWidth = closeSize.flexibleHeight = 0;
        closeSize.layoutPriority = 10;

        // The narrow settings navigation mirrors the compact command dock.
        // Leave the actual world visible behind a single cohesive HUD frame.
        var tabs = UITheme.CreateRect("Tabs", win);
        tabs.anchorMin = new Vector2(0, 0); tabs.anchorMax = new Vector2(0, 1);
        tabs.offsetMin = new Vector2(22, 105); tabs.offsetMax = new Vector2(186, -80);
        UITheme.ApplyPanelStyle(tabs.gameObject, new Color32(6, 25, 35, 205), smallRadius: true);
        var tabLayout = tabs.gameObject.AddComponent<VerticalLayoutGroup>();
        tabLayout.padding = new RectOffset(8, 8, 10, 10);
        tabLayout.spacing = 6;
        tabLayout.childControlWidth = tabLayout.childControlHeight = true;
        tabLayout.childForceExpandWidth = true;
        tabLayout.childForceExpandHeight = false;

        var body = UITheme.CreateRect("Content", win);
        body.anchorMin = Vector2.zero; body.anchorMax = Vector2.one;
        body.offsetMin = new Vector2(198, 105);
        body.offsetMax = new Vector2(-22, -80);
        UITheme.ApplyPanelStyle(body.gameObject, new Color32(6, 25, 35, 188), smallRadius: true);
        var pages = new List<RectTransform>();
        var tabButtons = new List<Button>();
        void ShowPage(int index)
        {
            for (int i = 0; i < pages.Count; i++)
            {
                pages[i].gameObject.SetActive(i == index);
                UITheme.SetButtonBaseColor(tabButtons[i], i == index ? UITheme.ButtonPrimary : Color.clear);
                tabButtons[i].GetComponentInChildren<TextMeshProUGUI>().color = i == index ? UITheme.TextGold : UITheme.TextSecondary;
            }
        }
        RectTransform Page(string name)
        {
            int index = pages.Count;
            var tab = UITheme.CreateButton(tabs, "Tab_" + name, name, Color.clear,
                UITheme.BorderGoldSoft, 16, () => ShowPage(index));
            FixedHeight(tab.gameObject, 44);
            var tabSize = tab.GetComponent<LayoutElement>();
            tabSize.minWidth = tabSize.preferredWidth = 0;
            tabSize.flexibleWidth = 1;
            var tabLabel = tab.GetComponentInChildren<TextMeshProUGUI>();
            tabLabel.alignment = TextAlignmentOptions.MidlineLeft;
            tabLabel.rectTransform.offsetMin = new Vector2(15, 2);
            tabLabel.rectTransform.offsetMax = new Vector2(-10, -2);
            tabLabel.textWrappingMode = TextWrappingModes.NoWrap;
            tabButtons.Add(tab);
            var page = UITheme.CreateRect(name, body);
            page.anchorMin = Vector2.zero; page.anchorMax = Vector2.one;
            page.offsetMin = new Vector2(8, 8); page.offsetMax = new Vector2(-8, -8);
            var viewport = UITheme.CreateRect("Viewport", page);
            viewport.anchorMin = Vector2.zero; viewport.anchorMax = Vector2.one;
            viewport.offsetMin = Vector2.zero; viewport.offsetMax = new Vector2(-10, 0);
            viewport.gameObject.AddComponent<Image>().color = Color.clear;
            viewport.gameObject.AddComponent<RectMask2D>();
            var content = UITheme.CreateRect("Rows", viewport);
            content.anchorMin = new Vector2(0, 1); content.anchorMax = new Vector2(1, 1);
            content.pivot = new Vector2(.5f, 1);
            content.anchoredPosition = Vector2.zero; content.sizeDelta = Vector2.zero;
            var group = content.gameObject.AddComponent<VerticalLayoutGroup>();
            group.padding = new RectOffset(14, 12, 8, 10);
            group.spacing = 8;
            group.childControlWidth = group.childControlHeight = true;
            group.childForceExpandWidth = true; group.childForceExpandHeight = false;
            var fitter = content.gameObject.AddComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            var scroll = page.gameObject.AddComponent<ScrollRect>();
            scroll.viewport = viewport; scroll.content = content;
            scroll.horizontal = false; scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 30;
            // Small auto-hiding sea-glass scroll thumb for longer pages.
            var bar = UITheme.CreateRect("Scrollbar", page);
            bar.anchorMin = new Vector2(1, 0); bar.anchorMax = new Vector2(1, 1);
            bar.offsetMin = new Vector2(-7, 8); bar.offsetMax = new Vector2(-2, -8);
            UITheme.ApplyPanelStyle(bar.gameObject, UITheme.InputBg, smallRadius: true);
            var thumbArea = UITheme.CreateRect("SlidingArea", bar);
            thumbArea.anchorMin = Vector2.zero; thumbArea.anchorMax = Vector2.one;
            thumbArea.offsetMin = thumbArea.offsetMax = Vector2.zero;
            var thumb = UITheme.CreateRect("Handle", thumbArea);
            thumb.anchorMin = Vector2.zero; thumb.anchorMax = Vector2.one;
            thumb.offsetMin = thumb.offsetMax = Vector2.zero;
            var thumbImage = UITheme.ApplyPanelStyle(thumb.gameObject, UITheme.TextMuted, smallRadius: true);
            var scrollbar = bar.gameObject.AddComponent<Scrollbar>();
            scrollbar.direction = Scrollbar.Direction.BottomToTop;
            scrollbar.handleRect = thumb;
            scrollbar.targetGraphic = thumbImage;
            scroll.verticalScrollbar = scrollbar;
            scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
            pages.Add(page);
            return content;
        }
        void Heading(Transform parent, string title, string description)
        {
            var heading = UITheme.CreateText(parent, "Heading", title, 21, UITheme.TextGold, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            FixedHeight(heading.gameObject, 28);
            var descriptionText = UITheme.CreateText(parent, "Description", description, 14, UITheme.TextMuted, TextAlignmentOptions.TopLeft);
            FixedHeight(descriptionText.gameObject, 30);
        }
        Button Action(Transform parent, string label, UnityEngine.Events.UnityAction action, Color color, float height = 40)
        {
            var button = UITheme.CreateButton(parent, label, label, color, UITheme.BorderGoldSoft, 15, action);
            FixedHeight(button.gameObject, height);
            return button;
        }
        System.Action<bool, bool> Switch(Transform parent, string title, UnityEngine.Events.UnityAction click)
        {
            var button = Action(parent, title, click, Color.Lerp(UITheme.PanelBgDeep, UITheme.CardBg, .45f), 44);
            var label = button.GetComponentInChildren<TextMeshProUGUI>();
            label.alignment = TextAlignmentOptions.MidlineLeft;
            label.rectTransform.offsetMin = new Vector2(16, 0);
            label.rectTransform.offsetMax = new Vector2(-110, 0);
            var track = UITheme.CreateRect("Track", button.transform);
            track.anchorMin = track.anchorMax = new Vector2(1, .5f);
            track.anchoredPosition = new Vector2(-40, 0);
            track.sizeDelta = new Vector2(46, 26);
            var rail = track.gameObject.AddComponent<Image>();
            rail.sprite = UITheme.RoundedSmallSprite;
            rail.type = Image.Type.Sliced;
            rail.raycastTarget = false;
            var knob = UITheme.CreateIcon(track, "Thumb", UITheme.CircleSprite, 20);
            var status = UITheme.CreateText(button.transform, "State", "", 14, UITheme.TextSecondary, TextAlignmentOptions.MidlineRight);
            status.rectTransform.anchorMin = status.rectTransform.anchorMax = new Vector2(1, .5f);
            status.rectTransform.anchoredPosition = new Vector2(-91, 0);
            status.rectTransform.sizeDelta = new Vector2(40, 30);
            return (enabled, available) =>
            {
                button.interactable = available;
                status.text = enabled ? "An" : "Aus";
                rail.color = enabled ? UITheme.ButtonPrimary : UITheme.InputBg;
                knob.rectTransform.anchoredPosition = new Vector2(enabled ? 10 : -10, 0);
            };
        }
        RectTransform audio = Page("Audio");
        Heading(audio, "Klang & Atmosphäre", "Alle Regler wirken sofort und werden dauerhaft gespeichert.");
        masterVolSlider = CreateSettingsSliderRow(audio, "Gesamtlautstärke", AudioManager.Instance?.MasterVolume ?? .85f,
            v => AudioManager.Instance?.SetVolumes(v, AudioManager.Instance.AmbientVolume, AudioManager.Instance.SfxVolume));
        ambientVolSlider = CreateSettingsSliderRow(audio, "Umgebung / Natur", AudioManager.Instance?.AmbientVolume ?? .65f,
            v => AudioManager.Instance?.SetVolumes(AudioManager.Instance.MasterVolume, v, AudioManager.Instance.SfxVolume));
        sfxVolSlider = CreateSettingsSliderRow(audio, "Soundeffekte", AudioManager.Instance?.SfxVolume ?? .90f,
            v => AudioManager.Instance?.SetVolumes(AudioManager.Instance.MasterVolume, AudioManager.Instance.AmbientVolume, v));
        var soundActions = Row(audio, "SoundActions", 46, true);
        Action(soundActions, "Tonprobe abspielen", () => AudioManager.Instance?.PlaySelectSound(), UITheme.ButtonPrimary);
        Action(soundActions, "Audio zurücksetzen", () => { masterVolSlider.value = .85f; ambientVolSlider.value = .65f; sfxVolSlider.value = .90f; }, UITheme.ButtonNeutral);

        RectTransform graphics = Page("Grafik");
        Heading(graphics, "Ansicht & Leistung", "Wähle die Kartenansicht und den Detailgrad der Spielwelt.");
        var strip = Row(graphics, "Qualität", 44, true);
        var choices = new List<Button>();
        var names = new[] { "2D", "3D  Niedrig", "3D  Normal", "3D  Hoch" };
        var tips = new[] { "Flache Kartenansicht mit animierten Figuren.", "Reduzierte Details für mobile Geräte.",
            "Ausgewogene Details und Beleuchtung.", "Volle Details, weiche Schatten und zusätzliche Lichtquellen." };
        var detail = UITheme.CreateText(graphics, "Profil", "", 15, UITheme.TextSecondary, TextAlignmentOptions.MidlineLeft);
        detail.gameObject.AddComponent<LayoutElement>().preferredHeight = 30;
        var limits = new[] { 0, 30, 60 };
        var fpsButtons = new List<Button>();
        System.Action<bool, bool> rays = null;
        TextMeshProUGUI rayHint = null;
        void RefreshGraphics()
        {
            int mode = IslesView.CurrentMode;
            for (int i = 0; i < choices.Count; i++)
                UITheme.SetButtonBaseColor(choices[i], i == mode ? UITheme.ButtonPrimary : new Color32(9, 36, 47, 220));
            detail.text = tips[mode];
            int fps = PlayerPrefs.GetInt("Graphics.FPS", 0);
            for (int i = 0; i < limits.Length; i++)
                UITheme.SetButtonBaseColor(fpsButtons[i], fps == limits[i] ? UITheme.ButtonPrimary : new Color32(9, 36, 47, 220));
            bool available = IslesView.RaysSupported;
            bool on = available && IslesView.RaysRequested && mode == 3;
            rays(on, available && mode == 3);
            rayHint.text = !available ? "Erfordert DirectX 12 und kompatible Hardware."
                : mode != 3 ? "Wähle für Raytracing das Profil 3D Hoch." : "Realistischere Schatten und Reflexionen können die Bildrate senken.";
        }
        for (int i = 0; i < names.Length; i++)
        {
            int selected = i;
            var choice = Action(strip, names[i], () => { IslesView.SetMode(selected); RefreshGraphics(); RefreshViewModeHud(); }, UITheme.ButtonNeutral, 44);
            var choiceSize = choice.GetComponent<LayoutElement>();
            choiceSize.minWidth = choiceSize.preferredWidth = 0;
            choiceSize.flexibleWidth = 1;
            choices.Add(choice);
        }
        var fpsRow = Row(graphics, "FrameRate", 48);
        UITheme.CreateText(fpsRow, "Label", "Bildrate", 17, UITheme.TextPrimary, TextAlignmentOptions.MidlineLeft, FontStyles.Bold)
            .gameObject.AddComponent<LayoutElement>().flexibleWidth = 1;
        foreach (int limit in limits)
        {
            var option = Action(fpsRow, limit == 0 ? "Automatisch" : limit + " FPS", () =>
            {
                PlayerPrefs.SetInt("Graphics.FPS", limit);
                PlayerPrefs.Save();
                ApplyFrameLimit();
                RefreshGraphics();
            }, UITheme.CardBg);
            var fpsSize = option.GetComponent<LayoutElement>();
            fpsSize.minWidth = fpsSize.preferredWidth = 104;
            fpsSize.flexibleWidth = 0;
            fpsButtons.Add(option);
        }
        rays = Switch(graphics, "Raytracing (RTX)", () => { IslesView.SetRays(!IslesView.RaysRequested); RefreshGraphics(); });
        rayHint = UITheme.CreateText(graphics, "Hint", "", 15, UITheme.TextSecondary, TextAlignmentOptions.MidlineLeft);
        rayHint.gameObject.AddComponent<LayoutElement>().preferredHeight = 32;

        RectTransform controls = Page("Steuerung");
        Heading(controls, "Kamera & Bedienung", PointerInput.Mobile ? "Ziehen, zoomen und in 3D mit zwei Fingern drehen." : "WASD, Mausrad und rechte Maustaste bewegen die Kamera.");
        scrollSpeedSlider = CreateScrollSpeedSliderRow(controls);
        CreateSettingsSliderRow(controls, "Kamera / Zoom", (CameraController.CameraSpeed - .5f) / 1.5f,
            v => { PlayerPrefs.SetFloat("Camera.Speed", .5f + v * 1.5f); PlayerPrefs.Save(); },
            v => $"{.5f + v * 1.5f:0.0}x");
        System.Action<bool, bool> shake = null, twist = null;
        void RefreshControls()
        {
            shake(CameraController.ShakeEnabled, true);
            twist?.Invoke(CameraController.TouchOrbitEnabled, true);
        }
        shake = Switch(controls, "Kamerawackeln", () =>
        {
            PlayerPrefs.SetInt("Camera.Shake", CameraController.ShakeEnabled ? 0 : 1);
            PlayerPrefs.Save(); RefreshControls();
        });
        if (PointerInput.Mobile)
            twist = Switch(controls, "3D-Drehgeste", () =>
            {
                PlayerPrefs.SetInt("Camera.TouchOrbit", CameraController.TouchOrbitEnabled ? 0 : 1);
                PlayerPrefs.Save(); RefreshControls();
            });
        else
        {
            btnSchoolModeToggle = Action(controls, "Schulmodus", () =>
            {
                SchoolModeUI.Instance?.Toggle(); RefreshSchoolModeButtonLabel();
            }, UITheme.ButtonNeutral);
            txtSchoolModeToggle = btnSchoolModeToggle.GetComponentInChildren<TextMeshProUGUI>();
        }
        Action(controls, "Kamera auf Norden ausrichten", () => IslesView.Orbit(Camera.main, Vector2.zero, true), UITheme.ButtonNeutral);

        RectTransform help = Page("Hilfe");
        Heading(help, "Kurzreferenz", "Die Steuerung gilt in 2D und 3D.");
        void HelpRow(string topic, string desktop, string mobile)
        {
            var line = Row(help, topic, 56);
            UITheme.ApplyPanelStyle(line.gameObject, Color.Lerp(UITheme.PanelBgDeep, UITheme.CardBg, .40f), smallRadius: true);
            line.GetComponent<HorizontalLayoutGroup>().padding = new RectOffset(16, 16, 0, 0);
            UITheme.CreateText(line, "Topic", topic, 16, UITheme.TextGold, TextAlignmentOptions.MidlineLeft, FontStyles.Bold)
                .gameObject.AddComponent<LayoutElement>().preferredWidth = 88;
            var hint = UITheme.CreateText(line, "Hint", PointerInput.Mobile ? mobile : desktop, 15, UITheme.TextPrimary);
            var sizing = hint.gameObject.AddComponent<LayoutElement>();
            sizing.minWidth = sizing.preferredWidth = 0;
            sizing.flexibleWidth = 1;
            sizing.minHeight = sizing.preferredHeight = 48;
            hint.alignment = TextAlignmentOptions.MidlineLeft;
        }
        HelpRow("Kamera", "Mit WASD oder gedrückter rechter Maustaste bewegen. Mit dem Mausrad zoomen.",
            "Karte mit einem Finger verschieben und mit zwei Fingern zoomen.");
        HelpRow("3D", "V wechselt die Ansicht. Mit Q/E oder der mittleren Maustaste drehen. Ende richtet die Karte nach Norden aus.",
            "Mit zwei Fingern drehen oder die Pfeile über der Minikarte zum Drehen und Neigen nutzen.");
        HelpRow("Bauen", "R dreht das Gebäude. Umschalt für Mehrfachbau halten. Auto wählt den Bauplatz.",
            "Gebäude antippen und platzieren. Auto wählt einen Bauplatz auf deiner Insel.");
        HelpRow("Truppen", "Mit Linksklick oder Rahmen auswählen. Rechtsklick gibt Befehle. F für Angriffsmarsch, H für Halten, X für Stopp.",
            "Rahmen aktivieren und ziehen. Ziel gedrückt halten oder die Minikarte nutzen.");

        // Save is a small, direct action, not an extra settings category.
        pauseSaveStatus = UITheme.CreateText(win, "SaveStatus", "", 14, UITheme.TextSecondary, TextAlignmentOptions.MidlineLeft);
        Region(pauseSaveStatus.rectTransform, true, 72, 24);
        pauseSaveStatus.overflowMode = TextOverflowModes.Ellipsis;
        var footer = UITheme.CreateRect("Actions", win);
        Region(footer, true, 20, 42);
        UITheme.ApplyPanelStyle(footer.gameObject, new Color32(6, 25, 35, 188), smallRadius: true);
        var footerLayout = footer.gameObject.AddComponent<HorizontalLayoutGroup>();
        footerLayout.padding = new RectOffset(5, 5, 4, 4);
        footerLayout.spacing = 5; footerLayout.childControlWidth = footerLayout.childControlHeight = true; footerLayout.childForceExpandWidth = true; footerLayout.childForceExpandHeight = true;
        Button FooterAction(string name, string label, Color bg, UnityEngine.Events.UnityAction click)
        {
            var btn = UITheme.CreateButton(footer, name, label, bg, UITheme.BorderGoldSoft, 15, click);
            var le = btn.gameObject.AddComponent<LayoutElement>();
            le.minWidth = le.preferredWidth = 0;
            le.flexibleWidth = 1;
            return btn;
        }
        var resume = FooterAction("ResumeBtn", "Weiterspielen", UITheme.ButtonPrimary, TogglePauseMenu);
        resume.GetComponent<LayoutElement>().flexibleWidth = 1.35f;
        pauseSaveButton = FooterAction("SaveBtn", "Spiel speichern", Color.clear, () =>
        {
            pauseSaveStatus.text = LocalSave.Save(false);
            if (pauseSaveStatus.text == "Speichern ...")
            {
                pauseSaveBusy = true;
                StartCoroutine(RefreshLocalSaveStatus(pauseSaveStatus));
            }
            RefreshPauseSaveActions(false);
        });
        pauseExportButton = FooterAction("ExportBtn", "Exportieren", Color.clear, () =>
        {
            pauseSaveStatus.text = LocalSave.Export(!LocalSave.HasSave(false));
        });
        if (!PointerInput.Mobile && ParallelGameWindow.IsSupported)
        {
            Button open = null;
            open = Action(controls, "Neues Spielfenster", () =>
            {
                string error = ParallelGameWindow.Open();
                open.GetComponentInChildren<TextMeshProUGUI>().text = error ?? "Neues Spielfenster";
            }, UITheme.CardBg);
        }
        returnMenuBtn = FooterAction("ReturnMenuBtn", "Hauptmenü", Color.clear, () =>
        {
            if (!pendingReturnMenuConfirm)
            {
                pendingReturnMenuConfirm = true;
                returnMenuBtnLabel.text = "Partie verlassen?";
                returnMenuBtnLabel.color = UITheme.TextPrimary;
                UITheme.SetButtonBaseColor(returnMenuBtn, UITheme.AccentRed);
                return;
            }
            GameManager.Instance?.ReturnToMenu();
        });
        returnMenuBtnLabel = returnMenuBtn.GetComponentInChildren<TextMeshProUGUI>();
        returnMenuBtnLabel.color = UITheme.TextSecondary;
        refreshSettings = () => { RefreshGraphics(); RefreshControls(); RefreshSchoolModeButtonLabel(); RefreshPauseSaveActions(true); };
        refreshSettings();
        ShowPage(1);
        pauseMenuModal.SetActive(false);
    }

    private static int originalVSync, originalFrameRate;
    private static bool originalFrameSettingsKnown;
    private void RefreshPauseSaveActions(bool refreshText)
    {
        if (!pauseSaveButton || !pauseExportButton || !pauseSaveStatus) return;
        bool local = LocalSave.IsLocalSession;
        pauseSaveButton.interactable = local && LocalSave.Available &&
            GameManager.Instance != null && !GameManager.Instance.IsMatchEnded && !pauseSaveBusy;
        pauseExportButton.gameObject.SetActive(local);
        pauseExportButton.interactable = local && !pauseSaveBusy && (LocalSave.HasSave(false) || LocalSave.HasSave(true));
        if (refreshText && !pauseSaveBusy)
            pauseSaveStatus.text = !local ? "Speichern nur im Einzelspieler verfügbar."
                : LocalSave.HasSave(false) ? "Letzte lokale Sicherung: " + LocalSave.Describe(false)
                : LocalSave.HasSave(true) ? "Letzter Autosave: " + LocalSave.Describe(true)
                : "Lokaler Spielstand · Autosave alle 5 Minuten";
    }
    private System.Collections.IEnumerator RefreshLocalSaveStatus(TextMeshProUGUI label)
    {
        float deadline = Time.realtimeSinceStartup + 20f;
        while (label && LocalSave.SyncStatus == "Speichern ..." && Time.realtimeSinceStartup < deadline) yield return new WaitForSecondsRealtime(.25f);
        if (label) label.text = LocalSave.SyncStatus == "Speichern ..." ? "Speichern dauert länger ..." : LocalSave.SyncStatus;
        pauseSaveBusy = false;
        RefreshPauseSaveActions(false);
    }
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    internal static void ApplyFrameLimit()
    {
        if (!originalFrameSettingsKnown)
        {
            originalVSync = QualitySettings.vSyncCount;
            originalFrameRate = Application.targetFrameRate;
            originalFrameSettingsKnown = true;
        }
        int fps = PlayerPrefs.GetInt("Graphics.FPS", 0);
        QualitySettings.vSyncCount = fps == 0 ? originalVSync : 0;
        Application.targetFrameRate = fps == 0 ? originalFrameRate : fps == 30 ? 30 : 60;
    }
    private Slider CreateSettingsSliderRow(Transform parent, string label, float initialVal, System.Action<float> onChanged,
        System.Func<float, string> format = null, float min = 0f, float max = 1f)
    {
        RectTransform row = UITheme.CreateRect("Slider_" + label, parent);
        var rowSize = UITheme.GetOrAdd<LayoutElement>(row.gameObject);
        rowSize.minHeight = rowSize.preferredHeight = 48f;
        rowSize.flexibleHeight = 0; rowSize.layoutPriority = 10;
        UITheme.ApplyPanelStyle(row.gameObject, new Color32(9, 36, 47, 220), UITheme.BorderSubtle, true);
        HorizontalLayoutGroup hlg = row.gameObject.AddComponent<HorizontalLayoutGroup>();
        hlg.spacing = 12f;
        hlg.padding = new RectOffset(16, 16, 0, 0);
        hlg.childForceExpandWidth = false;
        hlg.childAlignment = TextAnchor.MiddleLeft;
        hlg.childControlWidth = true;
        hlg.childControlHeight = true;

        TextMeshProUGUI lbl = UITheme.CreateText(row, "Lbl", label, 16f, UITheme.TextPrimary, TextAlignmentOptions.MidlineLeft);
        lbl.gameObject.AddComponent<LayoutElement>().preferredWidth = 152f;

        RectTransform sliderRT = UITheme.CreateRect("SliderObj", row);
        LayoutElement sle = sliderRT.gameObject.AddComponent<LayoutElement>();
        sle.flexibleWidth = 1f;
        sle.preferredHeight = 28f;

        sliderRT.gameObject.AddComponent<Image>().color = Color.clear;
        Slider slider = sliderRT.gameObject.AddComponent<Slider>();
        slider.minValue = min;
        slider.maxValue = max;
        slider.value = initialVal;

        RectTransform bg = UITheme.CreateRect("BG", sliderRT);
        bg.anchorMin = new Vector2(0f, 0.425f); bg.anchorMax = new Vector2(1f, 0.575f);
        bg.offsetMin = Vector2.zero; bg.offsetMax = Vector2.zero;
        UITheme.ApplyPanelStyle(bg.gameObject, UITheme.InputBg, UITheme.BorderSubtle, true);

        RectTransform fillArea = UITheme.CreateRect("FillArea", sliderRT);
        fillArea.anchorMin = new Vector2(0f, 0.425f); fillArea.anchorMax = new Vector2(1f, 0.575f);
        fillArea.offsetMin = Vector2.zero; fillArea.offsetMax = Vector2.zero;
        RectTransform fill = UITheme.CreateRect("Fill", fillArea);
        fill.anchorMin = Vector2.zero; fill.anchorMax = Vector2.one;
        fill.offsetMin = Vector2.zero; fill.offsetMax = Vector2.zero;
        Image fillImg = fill.gameObject.AddComponent<Image>();
        fillImg.sprite = UITheme.RoundedSmallSprite;
        fillImg.type = Image.Type.Sliced;
        fillImg.color = UITheme.AccentBlueHi;

        RectTransform handleArea = UITheme.CreateRect("HandleArea", sliderRT);
        handleArea.anchorMin = new Vector2(0, .5f); handleArea.anchorMax = new Vector2(1, .5f);
        handleArea.offsetMin = new Vector2(10f, -10f); handleArea.offsetMax = new Vector2(-10f, 10f);
        RectTransform handle = UITheme.CreateRect("Handle", handleArea);
        handle.sizeDelta = new Vector2(20f, 0f);
        Image handleImg = handle.gameObject.AddComponent<Image>();
        handleImg.sprite = UITheme.CircleSprite;
        handleImg.color = UITheme.TextPrimary;

        slider.fillRect = fill;
        slider.handleRect = handle;
        slider.targetGraphic = handleImg;

        string Display(float value) => format != null ? format(value) : $"{Mathf.RoundToInt(value * 100f)}%";
        TextMeshProUGUI pctTxt = UITheme.CreateText(row, "Pct", Display(initialVal), 16f, UITheme.TextGold, TextAlignmentOptions.MidlineRight, FontStyles.Bold);
        pctTxt.gameObject.AddComponent<LayoutElement>().preferredWidth = 56f;

        refreshSliderLabels += () => pctTxt.text = Display(slider.value);
        slider.onValueChanged.AddListener(v =>
        {
            pctTxt.text = Display(v);
            onChanged?.Invoke(v);
        });
        return slider;
    }

    private Slider CreateScrollSpeedSliderRow(Transform parent)
    {
        return CreateSettingsSliderRow(parent, "Scrolltempo", UITheme.ScrollSensitivity,
            value => UITheme.SetScrollSensitivity(value), value => $"{value:0.0}x",
            UITheme.MinScrollSensitivity, UITheme.MaxScrollSensitivity);
    }

    public void TogglePauseMenu()
    {
        if (pauseMenuModal == null) return;
        bool open = pauseAnimator != null ? pauseAnimator.IsShowing : pauseMenuModal.activeSelf;
        if (open) pauseAnimator.HideAnimated();
        else
        {
            CloseAllModalsExcept("pause");
            pendingReturnMenuConfirm = false;
            if (returnMenuBtnLabel != null) { returnMenuBtnLabel.text = "Hauptmenü"; returnMenuBtnLabel.color = UITheme.TextSecondary; }
            if (returnMenuBtn != null) UITheme.SetButtonBaseColor(returnMenuBtn, Color.clear);
            if (AudioManager.Instance != null)
            {
                if (masterVolSlider != null) masterVolSlider.SetValueWithoutNotify(AudioManager.Instance.MasterVolume);
                if (ambientVolSlider != null) ambientVolSlider.SetValueWithoutNotify(AudioManager.Instance.AmbientVolume);
                if (sfxVolSlider != null) sfxVolSlider.SetValueWithoutNotify(AudioManager.Instance.SfxVolume);
            }
            if (scrollSpeedSlider != null) scrollSpeedSlider.SetValueWithoutNotify(UITheme.ScrollSensitivity);
            refreshSliderLabels?.Invoke();
            refreshSettings?.Invoke();
            pauseAnimator.ShowAnimated();
        }
    }

    private void RefreshSchoolModeButtonLabel()
    {
        bool on = SchoolModeUI.Instance != null && SchoolModeUI.Instance.IsEnabled;
        if (txtSchoolModeToggle != null)
            txtSchoolModeToggle.text = on ? "Schulmodus (Auto-Klick bei Stillstand): AN" : "Schulmodus (Auto-Klick bei Stillstand): AUS";
        if (btnSchoolModeToggle != null)
            UITheme.SetButtonBaseColor(btnSchoolModeToggle, on ? UITheme.ButtonGold : UITheme.ButtonNeutral);
    }

    // ── Multiplayer Scoreboard Panel ─────────────────────────────────────────

    private void BuildScoreboardPanel()
    {
        RectTransform panel = UITheme.CreateRect("ScoreboardPanel", LayerHUD);
        scoreboardPanel = panel.gameObject;
        panel.anchorMin = new Vector2(1f, 1f);
        panel.anchorMax = new Vector2(1f, 1f);
        panel.pivot = new Vector2(1f, 1f);
        panel.anchoredPosition = new Vector2(-16f, -150f);
        panel.sizeDelta = new Vector2(296f, 270f);
        UITheme.ApplyPanelStyle(scoreboardPanel, UITheme.PanelBg, UITheme.BorderGold, true);

        VerticalLayoutGroup vlg = scoreboardPanel.AddComponent<VerticalLayoutGroup>();
        vlg.padding = new RectOffset(12, 12, 10, 10);
        vlg.spacing = 6f;
        vlg.childControlWidth = true;
        vlg.childControlHeight = true;
        vlg.childForceExpandWidth = true;
        vlg.childForceExpandHeight = false;

        RectTransform hdrRow = UITheme.CreateRect("SBHeader", panel);
        hdrRow.gameObject.AddComponent<LayoutElement>().preferredHeight = 26f;
        HorizontalLayoutGroup hlg = hdrRow.gameObject.AddComponent<HorizontalLayoutGroup>();
        hlg.childControlWidth = true;
        hlg.childControlHeight = true;

        UITheme.CreateText(hdrRow, "Title", "Spieler", 13.5f, UITheme.TextGold, TextAlignmentOptions.MidlineLeft, FontStyles.Bold)
            .gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
        Button closeSB = UITheme.CreateButton(hdrRow, "CloseSB", "×", UITheme.ButtonNeutral, UITheme.BorderSubtle, 16f, ToggleScoreboard);
        closeSB.gameObject.AddComponent<LayoutElement>().preferredWidth = 24f;

        RectTransform scrollRT = UITheme.CreateRect("SBScroll", panel);
        scrollRT.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;
        scrollRT.gameObject.AddComponent<RectMask2D>();
        ScrollRect sr = scrollRT.gameObject.AddComponent<ScrollRect>();
        UITheme.ConfigureScrollRect(sr);

        scoreboardContent = UITheme.CreateRect("Content", scrollRT);
        scoreboardContent.anchorMin = new Vector2(0f, 1f);
        scoreboardContent.anchorMax = new Vector2(1f, 1f);
        scoreboardContent.pivot = new Vector2(0.5f, 1f);
        scoreboardContent.anchoredPosition = Vector2.zero;
        scoreboardContent.sizeDelta = Vector2.zero;
        VerticalLayoutGroup cvlg = scoreboardContent.gameObject.AddComponent<VerticalLayoutGroup>();
        cvlg.spacing = 5f;
        cvlg.childControlWidth = true;
        cvlg.childControlHeight = true;
        cvlg.childForceExpandWidth = true;
        scoreboardContent.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        sr.viewport = scrollRT;
        sr.content = scoreboardContent;

        scoreboardPanel.SetActive(false);
    }

    public void ToggleScoreboard()
    {
        if (scoreboardPanel == null) return;
        bool show = !scoreboardPanel.activeSelf;
        scoreboardPanel.SetActive(show);
        if (show) RefreshScoreboard();
    }

    public void RefreshScoreboard()
    {
        if (scoreboardContent == null) return;
        for (int i = scoreboardContent.childCount - 1; i >= 0; i--)
            Destroy(scoreboardContent.GetChild(i).gameObject);

        if (PhotonNetwork.InRoom && !PhotonNetwork.OfflineMode)
        {
            foreach (Player p in PhotonNetwork.PlayerList)
            {
                int whCount = CountWarehousesForActor(p.ActorNumber);
                AddScoreboardRow(p.NickName, p.ActorNumber, p.IsLocal, p.IsMasterClient, whCount);
            }
            for (int slot = 0; slot < IslandWarlordAI.ConfiguredMatchAICount; slot++)
            {
                int aiActor = IslandWarlordAI.GetActorForSlot(slot);
                int whCount = CountWarehousesForActor(aiActor);
                AddScoreboardRow(IslandWarlordAI.GetNameForActor(aiActor) + " [KI]", aiActor, false, false, whCount);
            }
        }
        else
        {
            AddScoreboardRow(string.IsNullOrEmpty(PhotonNetwork.NickName) ? "Du" : PhotonNetwork.NickName, 1, true, true, CountWarehousesForActor(1));
            int aiSlots = Mathf.Max(1, IslandWarlordAI.ConfiguredMatchAICount);
            for (int slot = 0; slot < aiSlots; slot++)
            {
                int aiActor = IslandWarlordAI.GetActorForSlot(slot);
                int enemyCount = CountWarehousesForActor(aiActor);
                if (enemyCount > 0) AddScoreboardRow(IslandWarlordAI.GetNameForActor(aiActor) + " [KI]", aiActor, false, false, enemyCount);
            }
        }
    }

    private int CountWarehousesForActor(int actor)
    {
        if (WarehouseManager.Instance == null) return 0;
        int c = 0;
        foreach (var w in WarehouseManager.Instance.GetAllWarehouses())
            if (w != null && w.ownerActorNumber == actor) c++;
        return c;
    }

    private void AddScoreboardRow(string nick, int actor, bool isLocal, bool isHost, int warehouses)
    {
        RectTransform row = UITheme.CreateRect("SB_" + actor, scoreboardContent);
        row.gameObject.AddComponent<LayoutElement>().preferredHeight = 40f;
        UITheme.ApplyPanelStyle(row.gameObject, UITheme.CardBg, isLocal ? UITheme.BorderGold : UITheme.BorderSubtle, true);

        HorizontalLayoutGroup hlg = row.gameObject.AddComponent<HorizontalLayoutGroup>();
        hlg.padding = new RectOffset(8, 8, 4, 4);
        hlg.spacing = 8f;
        hlg.childAlignment = TextAnchor.MiddleLeft;
        hlg.childControlWidth = true;
        hlg.childControlHeight = true;

        RectTransform dot = UITheme.CreateRect("Dot", row);
        LayoutElement dle = dot.gameObject.AddComponent<LayoutElement>();
        dle.preferredWidth = 14f; dle.preferredHeight = 14f;
        Image dImg = dot.gameObject.AddComponent<Image>();
        dImg.sprite = UITheme.CircleSprite;
        dImg.color = PlayerColorUtility.GetColorForActor(actor, isLocal);

        string tag = isHost ? " [H]" : "";
        TextMeshProUGUI nameT = UITheme.CreateText(row, "N", nick + tag, 13f, UITheme.TextPrimary, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
        nameT.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

        TextMeshProUGUI st = UITheme.CreateText(row, "W", warehouses > 0 ? $"{warehouses} Ins." : "Besiegt", 12f, warehouses > 0 ? UITheme.TextPositive : UITheme.TextNegative, TextAlignmentOptions.MidlineRight, FontStyles.Bold);
        st.gameObject.AddComponent<LayoutElement>().preferredWidth = 60f;
    }

    // ── Victory / Defeat Modal ───────────────────────────────────────────────

    private void BuildGameOverModal()
    {
        RectTransform root = UITheme.CreateRect("GameOverModal", LayerModals);
        gameOverModal = root.gameObject;
        root.anchorMin = Vector2.zero;
        root.anchorMax = Vector2.one;
        root.offsetMin = Vector2.zero;
        root.offsetMax = Vector2.zero;
        root.gameObject.AddComponent<Image>().color = new Color(0.02f, 0.03f, 0.06f, 0.86f);
        gameOverAnimator = gameOverModal.AddComponent<UIPanelAnimator>();

        RectTransform card = UITheme.CreateRect("Card", root);
        card.anchorMin = new Vector2(0.5f, 0.5f);
        card.anchorMax = new Vector2(0.5f, 0.5f);
        card.pivot = new Vector2(0.5f, 0.5f);
        card.sizeDelta = new Vector2(580f, 390f);
        UITheme.ApplyPanelStyle(card.gameObject, UITheme.PanelBg, UITheme.BorderGold);
        gameOverAnimator.windowTarget = card;

        VerticalLayoutGroup vlg = card.gameObject.AddComponent<VerticalLayoutGroup>();
        vlg.padding = new RectOffset(32, 32, 26, 26);
        vlg.spacing = 14f;
        vlg.childControlWidth = true;
        vlg.childControlHeight = true;
        vlg.childForceExpandWidth = true;

        gameOverTitle = UITheme.CreateText(card, "Title", "Sieg!", 42f, UITheme.TextGold, TextAlignmentOptions.Center, FontStyles.Bold);
        gameOverTitle.gameObject.AddComponent<LayoutElement>().preferredHeight = 56f;

        UITheme.CreateDivider(card);

        gameOverBody = UITheme.CreateText(card, "Body", "", 16f, UITheme.TextPrimary, TextAlignmentOptions.Center);
        gameOverBody.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;

        RectTransform btnRow = UITheme.CreateRect("GameOverBtns", card);
        btnRow.gameObject.AddComponent<LayoutElement>().preferredHeight = 48f;
        HorizontalLayoutGroup bhlg = btnRow.gameObject.AddComponent<HorizontalLayoutGroup>();
        bhlg.spacing = 12f;
        bhlg.childControlWidth = true;
        bhlg.childControlHeight = true;
        bhlg.childForceExpandWidth = true;

        UITheme.CreateButton(btnRow, "ContinueBtn", "Weiterspielen oder zuschauen", UITheme.ButtonNeutral, UITheme.BorderGoldSoft, 14f, () =>
        {
            if (gameOverAnimator != null) gameOverAnimator.HideAnimated();
            else gameOverModal.SetActive(false);
        });

        UITheme.CreateButton(btnRow, "LeaveBtn", "Hauptmenü", UITheme.ButtonGold, UITheme.BorderGold, 15f, () =>
        {
            GameManager.Instance?.ReturnToMenu();
        });

        gameOverModal.SetActive(false);
    }

    public void ShowGameOverModal(bool victory, string reason)
    {
        if (gameOverModal == null) return;
        CloseAllModalsExcept("gameover");

        int buildings = 0;
        foreach (var b in BuildingInstance.AllBuildings) if (b != null && b.isLocal) buildings++;
        int ships = 0;
        foreach (var s in Ship.ActiveShips) if (s != null && s.isLocal) ships++;
        int islands = WarehouseManager.Instance != null ? WarehouseManager.Instance.GetLocalWarehouseCount() : 0;

        gameOverTitle.text = victory ? "Sieg!" : "Niederlage";
        gameOverTitle.color = victory ? UITheme.TextGold : UITheme.AccentRedHi;
        gameOverBody.text =
            $"{reason}\n\n" +
            $"<color=#C4CBD7>Tag:</color> <b>{(DayNightManager.Instance != null ? DayNightManager.Instance.currentDay : 1)}</b>   ·   " +
            $"<color=#C4CBD7>Bewohner:</color> <b>{GetResource("bevolkerung")}</b>   ·   " +
            $"<color=#C4CBD7>Armee:</color> <b>{GetResource("soldaten")}</b>\n" +
            $"<color=#C4CBD7>Gebäude:</color> <b>{buildings}</b>   ·   " +
            $"<color=#C4CBD7>Schiffe:</color> <b>{ships}</b>   ·   " +
            $"<color=#C4CBD7>Inseln:</color> <b>{islands}</b>";
        if (gameOverAnimator != null) gameOverAnimator.ShowAnimated();
        else gameOverModal.SetActive(true);
    }

    public void CloseAllModalsExcept(string keep)
    {
        HideTooltip();
        if (keep != "submenu") CloseSubMenu();
        if (keep != "trading") TradingUI.Instance?.ClosePanel();
        if (keep != "forge") WeaponForgeUI.Instance?.Close();
        if (keep != "stats") CloseStatistics();
        if (keep != "shipsub") ShipCargoUI.Instance?.CloseSubModal();
        if (keep != "pause" && pauseMenuModal != null && (pauseAnimator != null ? pauseAnimator.IsShowing : pauseMenuModal.activeSelf))
            pauseAnimator.HideAnimated();
    }
}

/// <summary>
/// Hover trigger attached to each top-bar resource pill.
/// </summary>
public class ResourceSlotHoverTrigger : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerMoveHandler
{
    public string resourceId;
    private Image bgImage;

    private void Awake()
    {
        bgImage = GetComponent<Image>();
    }

    public void OnPointerEnter(PointerEventData eventData)
    {
        if (bgImage != null) bgImage.color = UITheme.CardBgHover;
        Player_UI.Instance?.ShowTooltip(resourceId, eventData.position);
    }

    public void OnPointerMove(PointerEventData eventData)
    {
        Player_UI.Instance?.UpdateTooltipHoverPosition(eventData.position);
    }

    public void OnPointerExit(PointerEventData eventData)
    {
        if (bgImage != null) bgImage.color = Color.clear;
        Player_UI.Instance?.HideTooltip();
    }
}

/// <summary>
/// Left-click/drag on Minimap pans camera smoothly; Right-click sends selected soldiers or ship directly!
/// </summary>
public class MinimapClickHandler : MonoBehaviour, IPointerDownHandler, IDragHandler, IPointerClickHandler
{
    public RectTransform minimapRect;

    public void OnPointerDown(PointerEventData eventData)
    {
        if (!TryGetWorldPos(eventData, out Vector2 worldPos)) return;

        if (PointerInput.Mobile && HasTouchOrder()) return;
        if (eventData.button == PointerEventData.InputButton.Right)
        {
            if (SelectionManager.Instance != null && SelectionManager.Instance.SelectedSoldiers.Count > 0)
            {
                SelectionManager.Instance.IssueMinimapOrder(worldPos);
                AudioManager.Instance?.PlaySelectSound();
                return;
            }
            if (ShipSailingMode.Instance != null && ShipSailingMode.Instance.IsActive())
            {
                if (ShipSailingMode.Instance.IsPierAttack)
                {
                    ShipSailingMode.Instance.TryTouchDestination(worldPos);
                    return;
                }
                Ship target = ShipSailingMode.Instance.GetTargetShip();
                if (target != null)
                {
                    Vector2Int cell = BuildingManager.FindNearestWaterCell(BuildingManager.ToGrid(worldPos), 25);
                    if (BuildingManager.IsNavigableWater(cell))
                    {
                        target.MoveTo(new Vector3(cell.x, cell.y, target.transform.position.z));
                        ShipSailingMode.Instance.DisableSailingMode();
                        AudioManager.Instance?.PlaySelectSound();
                    }
                }
                return;
            }
        }

        CameraController.Instance?.FocusOnWorldPosition(worldPos);
    }

    private static bool HasTouchOrder() =>
        (ShipSailingMode.Instance != null && ShipSailingMode.Instance.IsActive()) ||
        (SelectionManager.Instance != null && SelectionManager.Instance.PendingCommandMode != ArmyCommandMode.None);

    public void OnPointerClick(PointerEventData eventData)
    {
        if (!PointerInput.Mobile || !HasTouchOrder() || eventData.dragging ||
            Vector2.Distance(eventData.pressPosition, eventData.position) >= PointerInput.TapMoveThresholdPx ||
            !TryGetWorldPos(eventData, out Vector2 world)) return;
        var sail = ShipSailingMode.Instance;
        if (sail != null && sail.IsActive()) sail.TryTouchDestination(world);
        else SelectionManager.Instance?.IssueMinimapOrder(world);
    }

    public void OnDrag(PointerEventData eventData)
    {
        if (PointerInput.Mobile && HasTouchOrder()) return;
        if (eventData.button == PointerEventData.InputButton.Right) return;
        if (TryGetWorldPos(eventData, out Vector2 worldPos))
            CameraController.Instance?.FocusOnWorldPosition(worldPos);
    }

    private bool TryGetWorldPos(PointerEventData eventData, out Vector2 worldPos)
    {
        worldPos = Vector2.zero;
        if (minimapRect == null) return false;
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(minimapRect, eventData.position, eventData.pressEventCamera, out Vector2 localPt))
            return false;

        Rect r = minimapRect.rect;
        float u = Mathf.Clamp01((localPt.x - r.xMin) / Mathf.Max(1f, r.width));
        float v = Mathf.Clamp01((localPt.y - r.yMin) / Mathf.Max(1f, r.height));

        float half = GridManager.Instance != null ? GridManager.Instance.HalfGridSize : 350f;
        worldPos = new Vector2(Mathf.Lerp(-half, half, u), Mathf.Lerp(-half, half, v));
        return true;
    }
}
