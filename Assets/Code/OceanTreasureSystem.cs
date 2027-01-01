using System.Collections.Generic;
using UnityEngine;
using Photon.Pun;

public enum OceanTreasureKind
{
    GoldChest,
    WarSupply,
    ExoticCargo,
    AncientRelic
}

/// <summary>
/// Drifting Ocean Treasure Wrecks & Floating Supply Crates across the archipelago sea!
/// - Deterministic placement across open navigable ocean tiles between islands (100% synced across MP!)
/// - Hidden under Fog of War until scouted by a Ship -> gives real excitement to early naval exploration!
/// - Crisp animated 2D bobbing crate + golden wave shimmer AND native 3D chest/ring rendering via IslesCombat3D!
/// - Auto-salvaged when any local Ship sails within 4.6 tiles with rich resource bursts + Photon sync.
/// </summary>
public class OceanTreasureSystem : MonoBehaviour
{
    public static OceanTreasureSystem Instance { get; private set; }

    public class TreasureNode
    {
        public int id;
        public Vector2 pos;
        public OceanTreasureKind kind;
        public bool claimed;
        public float phase;
        public GameObject visualGO;
        public SpriteRenderer chestSR;
        public SpriteRenderer ringSR;
    }

    public static readonly List<TreasureNode> ActiveTreasures = new List<TreasureNode>();
    public static int TreasuresClaimedByLocal { get; private set; }

    private static Sprite cachedChestSprite;
    private static Sprite cachedRingSprite;

    private bool spawned;
    private float fogCheckTimer;
    private float respawnTimer = 150f;
    private int nextDynamicId = 1000;

    private void Awake()
    {
        if (Instance == null) Instance = this;
        else { Destroy(gameObject); return; }
        ActiveTreasures.Clear();
        TreasuresClaimedByLocal = 0;
    }

    private void OnDestroy()
    {
        if (Instance == this)
        {
            ActiveTreasures.Clear();
            Instance = null;
        }
    }

    internal void CaptureLocalState(LocalSave.Snapshot s)
    {
        s.treasureCount= TreasuresClaimedByLocal; s.treasureSequence=nextDynamicId; s.treasureTimer=respawnTimer; s.treasureSpawned=spawned;
        foreach(var n in ActiveTreasures) if(n!=null && !n.claimed) s.treasures.Add(new LocalSave.TreasureState{id=n.id,kind=(int)n.kind,pos=n.pos,phase=n.phase});
    }
    internal void RestoreLocalState(LocalSave.Snapshot s)
    {
        foreach(var n in ActiveTreasures) if(n!=null && n.visualGO)Destroy(n.visualGO);
        ActiveTreasures.Clear(); TreasuresClaimedByLocal=s.treasureCount; nextDynamicId=Mathf.Max(1000,s.treasureSequence); respawnTimer=s.treasureTimer; spawned=s.treasureSpawned;
        EnsureSprites();
        if(s.treasures!=null)foreach(var n in s.treasures)if(n!=null)CreateTreasureNode(n.id,n.pos,(OceanTreasureKind)n.kind,n.phase);
    }
    private void Update()
    {
        if (Voyage.Loading) return;
        if (!spawned && IslandManager.Instance != null && IslandManager.Instance.IsGenerated)
        {
            spawned = true;
            SpawnInitialTreasures();
        }

        if (!spawned) return;

        float t = Time.time;
        bool checkFog = false;
        fogCheckTimer -= Time.deltaTime;
        if (fogCheckTimer <= 0f)
        {
            fogCheckTimer = 0.35f;
            checkFog = true;
        }

        for (int i = 0; i < ActiveTreasures.Count; i++)
        {
            TreasureNode n = ActiveTreasures[i];
            if (n == null || n.claimed || n.visualGO == null) continue;

            if (checkFog)
            {
                bool visible = FogProjector.IsExplored(n.pos);
                if (n.visualGO.activeSelf != visible) n.visualGO.SetActive(visible);
            }

            if (n.visualGO.activeSelf)
            {
                float bob = Mathf.Sin(t * 2.4f + n.phase) * 0.08f;
                float sway = Mathf.Sin(t * 1.7f + n.phase * 1.3f) * 6.5f;
                n.visualGO.transform.position = new Vector3(n.pos.x, n.pos.y + bob, -0.18f);
                if (n.chestSR != null) n.chestSR.transform.localRotation = Quaternion.Euler(0f, 0f, sway);
                if (n.ringSR != null)
                {
                    float pulse = 0.88f + 0.22f * Mathf.Sin(t * 3.1f + n.phase);
                    n.ringSR.transform.localScale = new Vector3(1.15f * pulse, 0.72f * pulse, 1f);
                }
            }
        }

        // Occasionally drift a fresh wreck into open sea in Solo mode so sea control stays lucrative
        if (!PhotonNetwork.InRoom || PhotonNetwork.OfflineMode)
        {
            respawnTimer -= Time.deltaTime;
            if (respawnTimer <= 0f)
            {
                respawnTimer = 135f;
                int alive = 0;
                for (int i = 0; i < ActiveTreasures.Count; i++) if (!ActiveTreasures[i].claimed) alive++;
                if (alive < 8) TrySpawnSingleDynamicTreasure();
            }
        }
    }

    public static void CheckShipPickup(Ship ship)
    {
        if (Instance == null || ship == null || !ship.isLocal || ship.currentHP <= 0) return;
        Vector2 sp = ship.transform.position;
        const float pickupRadSqr = 4.6f * 4.6f;

        for (int i = 0; i < ActiveTreasures.Count; i++)
        {
            TreasureNode n = ActiveTreasures[i];
            if (n == null || n.claimed) continue;
            if ((n.pos - sp).sqrMagnitude <= pickupRadSqr)
            {
                Instance.ClaimTreasureLocal(n);
            }
        }
    }

    public static void ReceiveNetworkClaim(int treasureId)
    {
        if (Instance == null) return;
        for (int i = 0; i < ActiveTreasures.Count; i++)
        {
            TreasureNode n = ActiveTreasures[i];
            if (n != null && n.id == treasureId && !n.claimed)
            {
                n.claimed = true;
                if (n.visualGO != null) Destroy(n.visualGO);
                return;
            }
        }
    }

    public static bool RevealAndPingRandomTreasure(out Vector2 revealedPos)
    {
        revealedPos = Vector2.zero;
        if (Instance == null) return false;
        Vector2 home = GameManager.Instance != null ? GameManager.Instance.LocalHomeIslandPos : Vector2.zero;
        TreasureNode best = null;
        float bestDist = float.MaxValue;
        for (int i = 0; i < ActiveTreasures.Count; i++)
        {
            TreasureNode n = ActiveTreasures[i];
            if (n == null || n.claimed) continue;
            float d = Vector2.Distance(home, n.pos);
            if (d < bestDist)
            {
                bestDist = d;
                best = n;
            }
        }
        if (best == null) return false;
        FogProjector.RegisterExploration(best.pos, 7f);
        if (best.visualGO != null) best.visualGO.SetActive(true);
        Player_UI.Instance?.TriggerMinimapPing(best.pos, UITheme.AccentGold);
        revealedPos = best.pos;
        return true;
    }

    public static Color GetKindColor(OceanTreasureKind kind)
    {
        return kind switch
        {
            OceanTreasureKind.GoldChest    => new Color(1.00f, 0.84f, 0.24f, 1f),
            OceanTreasureKind.WarSupply    => new Color(0.72f, 0.84f, 0.98f, 1f),
            OceanTreasureKind.ExoticCargo  => new Color(0.96f, 0.48f, 0.80f, 1f),
            OceanTreasureKind.AncientRelic => new Color(0.38f, 0.94f, 0.86f, 1f),
            _                              => UITheme.AccentGold
        };
    }

    private void SpawnInitialTreasures()
    {
        if (IslandManager.Instance == null) return;
        EnsureSprites();

        int seed = IslandManager.Instance.VisualSeed ^ 0x5A3F19;
        var rng = new System.Random(seed);
        float half = GridManager.Instance != null ? GridManager.Instance.HalfGridSize * 0.78f : 240f;
        int targetCount = Mathf.Clamp(IslandManager.Instance.IslandCount + 2, 10, 14);

        var placed = new List<Vector2>();
        int idCounter = 1;

        for (int attempt = 0; attempt < 360 && placed.Count < targetCount; attempt++)
        {
            float rx = (float)(rng.NextDouble() * 2.0 - 1.0) * half;
            float ry = (float)(rng.NextDouble() * 2.0 - 1.0) * half;
            Vector2Int cell = new Vector2Int(Mathf.RoundToInt(rx), Mathf.RoundToInt(ry));

            // Must be navigable open water (not land, not pier, not too close to another treasure)
            if (!BuildingManager.IsNavigableWater(cell)) continue;
            if (IslandManager.IsLand(cell + Vector2Int.right * 3) || IslandManager.IsLand(cell + Vector2Int.left * 3) ||
                IslandManager.IsLand(cell + Vector2Int.up * 3) || IslandManager.IsLand(cell + Vector2Int.down * 3))
                continue;

            Vector2 cand = new Vector2(cell.x, cell.y);
            bool tooClose = false;
            for (int j = 0; j < placed.Count; j++)
            {
                if (Vector2.Distance(placed[j], cand) < 28f) { tooClose = true; break; }
            }
            if (tooClose) continue;

            placed.Add(cand);
            OceanTreasureKind kind = (OceanTreasureKind)(idCounter % 4);
            CreateTreasureNode(idCounter++, cand, kind, (float)(rng.NextDouble() * 6.28));
        }
    }

    private void TrySpawnSingleDynamicTreasure()
    {
        EnsureSprites();
        float half = GridManager.Instance != null ? GridManager.Instance.HalfGridSize * 0.72f : 220f;
        for (int attempt = 0; attempt < 40; attempt++)
        {
            Vector2Int cell = new Vector2Int(Mathf.RoundToInt(Random.Range(-half, half)), Mathf.RoundToInt(Random.Range(-half, half)));
            if (!BuildingManager.IsNavigableWater(cell)) continue;
            Vector2 cand = new Vector2(cell.x, cell.y);
            bool close = false;
            for (int i = 0; i < ActiveTreasures.Count; i++)
                if (!ActiveTreasures[i].claimed && Vector2.Distance(ActiveTreasures[i].pos, cand) < 26f) { close = true; break; }
            if (close) continue;

            CreateTreasureNode(nextDynamicId++, cand, (OceanTreasureKind)Random.Range(0, 4), Random.Range(0f, 6.28f));
            return;
        }
    }

    private void CreateTreasureNode(int id, Vector2 pos, OceanTreasureKind kind, float phase)
    {
        Color accent = GetKindColor(kind);

        GameObject go = new GameObject($"OceanTreasure_{id}_{kind}");
        go.transform.SetParent(transform, false);
        go.transform.position = new Vector3(pos.x, pos.y, -0.18f);

        GameObject ringGO = new GameObject("ShimmerRing");
        ringGO.transform.SetParent(go.transform, false);
        ringGO.transform.localPosition = new Vector3(0f, -0.16f, 0.02f);
        SpriteRenderer ringSR = ringGO.AddComponent<SpriteRenderer>();
        ringSR.sprite = cachedRingSprite;
        ringSR.color = new Color(accent.r, accent.g, accent.b, 0.68f);
        ringSR.sortingOrder = 16;

        GameObject chestGO = new GameObject("Chest");
        chestGO.transform.SetParent(go.transform, false);
        chestGO.transform.localScale = new Vector3(0.92f, 0.92f, 1f);
        SpriteRenderer chestSR = chestGO.AddComponent<SpriteRenderer>();
        chestSR.sprite = cachedChestSprite;
        chestSR.color = Color.Lerp(Color.white, accent, 0.28f);
        chestSR.sortingOrder = 18;

        go.SetActive(FogProjector.IsExplored(pos));

        ActiveTreasures.Add(new TreasureNode
        {
            id = id,
            pos = pos,
            kind = kind,
            claimed = false,
            phase = phase,
            visualGO = go,
            chestSR = chestSR,
            ringSR = ringSR
        });
    }

    private void ClaimTreasureLocal(TreasureNode n)
    {
        n.claimed = true;
        TreasuresClaimedByLocal++;

        string rewardText;
        switch (n.kind)
        {
            case OceanTreasureKind.GoldChest:
                int goldAmt = 125;
                ResourceManager.Instance?.AddResource("gold", goldAmt);
                rewardText = $"Schatztruhe geborgen! +{goldAmt} Gold";
                break;

            case OceanTreasureKind.WarSupply:
                ResourceManager.Instance?.AddResource("eisen", 40);
                ResourceManager.Instance?.AddResource("holz", 35);
                rewardText = "Waffen-Wrack geborgen! +40 Eisen, +35 Holz";
                break;

            case OceanTreasureKind.ExoticCargo:
                ResourceManager.Instance?.AddResource("wüstenfrucht", 30);
                ResourceManager.Instance?.AddResource("weizen", 25);
                if (Player_UI.Instance != null)
                    Player_UI.Instance.SetResource("stimmung", Mathf.Min(100, Player_UI.Instance.GetResource("stimmung") + 8));
                rewardText = "Gewürz-Ladung geborgen! +30 Frucht, +25 Weizen, +8% Stimmung";
                break;

            default:
                ResourceManager.Instance?.AddResource("gold", 85);
                ResourceManager.Instance?.AddResource("eisen", 50);
                rewardText = "Uralte Schmiederune geborgen! +85 Gold, +50 Eisen";
                break;
        }

        Color col = GetKindColor(n.kind);
        CombatVFX.SpawnWaterSplash(n.pos, 1.25f);
        CombatVFX.SpawnHealSparkles(n.pos, true);
        FloatingCombatText.Spawn(new Vector3(n.pos.x, n.pos.y + 0.8f, 0f), rewardText, col, 0.14f);
        AudioManager.Instance?.PlayCompleteSound(n.pos);
        NotificationManager.Instance?.NotifyAt("treasure_" + n.id, rewardText, n.pos, 2f, NotificationType.Success);

        if (n.visualGO != null) Destroy(n.visualGO);

        if (PhotonNetwork.InRoom && !PhotonNetwork.OfflineMode)
        {
            NetEvents.RaiseReliable(NetEvents.TreasureClaim, new object[] { n.id });
        }
    }

    private static void EnsureSprites()
    {
        if (cachedChestSprite != null) return;
        cachedChestSprite = BuildChestSprite();
        cachedRingSprite = SoldierSkin2D.GetRuneRingSprite();
    }

    private static Sprite BuildChestSprite()
    {
        const int sz = 96;
        Color[] px = new Color[sz * sz];
        Color woodDark  = new Color(0.42f, 0.24f, 0.11f, 1f);
        Color woodLight = new Color(0.62f, 0.38f, 0.18f, 1f);
        Color goldTrim  = new Color(0.98f, 0.80f, 0.24f, 1f);
        Color ink       = new Color(0.11f, 0.08f, 0.09f, 1f);

        for (int y = 0; y < sz; y++)
        for (int x = 0; x < sz; x++)
        {
            float u = (x / (float)(sz - 1)) * 2f - 1f;
            float v = (y / (float)(sz - 1)) * 2f - 1f;

            // Stylized maritime treasure chest with arched lid + gold bands + lock clasp
            bool inBox = Mathf.Abs(u) <= 0.68f && v >= -0.46f && v <= 0.12f;
            bool inLid = Mathf.Abs(u) <= 0.68f && v > 0.12f && v <= 0.44f - (u * u) * 0.26f;
            if (!inBox && !inLid) continue;

            bool border = Mathf.Abs(u) >= 0.60f || v <= -0.38f || (inLid && v >= 0.36f - (u * u) * 0.26f);
            bool goldBand = Mathf.Abs(Mathf.Abs(u) - 0.34f) <= 0.09f || Mathf.Abs(v - 0.11f) <= 0.06f;
            bool lockClasp = Mathf.Abs(u) <= 0.12f && v >= -0.04f && v <= 0.20f;

            if (border) px[y * sz + x] = ink;
            else if (lockClasp || goldBand) px[y * sz + x] = goldTrim;
            else px[y * sz + x] = inLid ? woodLight : woodDark;
        }

        Texture2D tex = new Texture2D(sz, sz, TextureFormat.RGBA32, false)
        {
            name = "OceanTreasureChest2D",
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp
        };
        tex.SetPixels(px);
        tex.Apply(false, true);
        return Sprite.Create(tex, new Rect(0, 0, sz, sz), new Vector2(0.5f, 0.5f), sz);
    }
}
