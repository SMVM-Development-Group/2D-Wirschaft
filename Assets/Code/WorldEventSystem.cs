using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Photon.Pun;

/// <summary>
/// Dynamic Maritime World Events & Interactive Royal Dilemmas:
/// - Gives every in-game day real drama, strategic trade-offs, and world buffs!
/// - Non-intrusive Event Pill docked cleanly to the LEFT of ClockPanel (zero overlap with SidePanels!)
/// - Interactive Dilemma Cards (A/B strategic choices) that NEVER interrupt while another modal is open
/// - Live world multipliers hooked directly into Ship speed, Building production, Soldier damage & healing!
/// </summary>
public class WorldEventSystem : MonoBehaviour
{
    public static WorldEventSystem Instance { get; private set; }

    public enum ActiveBuffKind
    {
        None,
        TradeWinds,      // +35% Ship Speed
        GoldenHarvest,   // +35% Resource Production
        WarFever,        // +20% Player Combat Damage
        HealingBreeze,   // 2.0x Soldier Regeneration
        MasterBlacksmith // +35% Barracks Training Speed & +15% Combat Damage
    }

    private ActiveBuffKind activeBuff = ActiveBuffKind.None;
    private float buffRemainingSeconds;
    private string activeBuffLabel = "";
    private Color activeBuffColor = UITheme.AccentGold;

    private float nextEventTimer = 78f;
    private int eventCycleIndex;
    private bool pendingDilemmaReady;
    private int pendingDilemmaId;

    // HUD Buff Pill (docked cleanly left of ClockPanel)
    private GameObject buffPillGO;
    private TextMeshProUGUI buffPillTitle;
    private TextMeshProUGUI buffPillTimer;
    private Image buffPillBorder;

    // Interactive Dilemma Modal
    private GameObject dilemmaRoot;
    private UIPanelAnimator dilemmaAnimator;
    private TextMeshProUGUI dilemmaTitle;
    private TextMeshProUGUI dilemmaBody;
    private Button choiceABtn, choiceBBtn;
    private TextMeshProUGUI choiceALbl, choiceBLbl;
    private System.Action onChoiceA, onChoiceB;

    public bool IsDilemmaOpen => dilemmaAnimator != null ? dilemmaAnimator.IsShowing : (dilemmaRoot != null && dilemmaRoot.activeSelf);

    // ── Global Gameplay Multipliers (Zero-Cost Static Accessors) ─────────────

    public static float GetShipSpeedMultiplier()
    {
        if (Instance == null || Instance.buffRemainingSeconds <= 0f) return 1f;
        return Instance.activeBuff == ActiveBuffKind.TradeWinds ? 1.35f : 1f;
    }

    public static float GetProductionMultiplier()
    {
        if (Instance == null || Instance.buffRemainingSeconds <= 0f) return 1f;
        return Instance.activeBuff == ActiveBuffKind.GoldenHarvest ? 1.35f : 1f;
    }

    public static float GetDamageMultiplier(bool isLocalPlayer)
    {
        if (!isLocalPlayer || Instance == null || Instance.buffRemainingSeconds <= 0f) return 1f;
        if (Instance.activeBuff == ActiveBuffKind.WarFever) return 1.22f;
        if (Instance.activeBuff == ActiveBuffKind.MasterBlacksmith) return 1.15f;
        return 1f;
    }

    public static float GetHealMultiplier()
    {
        if (Instance == null || Instance.buffRemainingSeconds <= 0f) return 1f;
        return Instance.activeBuff == ActiveBuffKind.HealingBreeze ? 2.0f : 1f;
    }

    public static float GetTrainingSpeedMultiplier()
    {
        if (Instance == null || Instance.buffRemainingSeconds <= 0f) return 1f;
        return Instance.activeBuff == ActiveBuffKind.MasterBlacksmith ? 1.35f : 1f;
    }

    private void Awake()
    {
        if (Instance == null) Instance = this;
        else { Destroy(gameObject); return; }
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    private void Start()
    {
        BuildUI();
    }

    internal void CaptureLocalState(LocalSave.Snapshot s)
    {
        s.eventCycle=eventCycleIndex; s.eventTimer=nextEventTimer; s.eventPending=pendingDilemmaReady||IsDilemmaOpen; s.eventDilemma=pendingDilemmaId;
        s.eventBuff=(int)activeBuff; s.eventRemaining=buffRemainingSeconds; s.eventLabel=activeBuffLabel; s.eventColor=activeBuffColor;
        s.eventTitle=buffPillTitle ? buffPillTitle.text : "Weltereignis";
    }
    internal void RestoreLocalState(LocalSave.Snapshot s)
    {
        eventCycleIndex=s.eventCycle; nextEventTimer=s.eventTimer; pendingDilemmaReady=s.eventPending; pendingDilemmaId=s.eventDilemma;
        if(s.eventRemaining>0f)ActivateBuff((ActiveBuffKind)s.eventBuff,s.eventTitle,s.eventLabel,s.eventRemaining,s.eventColor);
    }
    private void Update()
    {
        if (Voyage.Loading) return;
        if (GameManager.Instance != null && GameManager.Instance.IsMatchEnded) return;
        if (buffPillGO == null) BuildUI();

        // Tick active world buff
        if (buffRemainingSeconds > 0f)
        {
            buffRemainingSeconds -= Time.deltaTime;
            if (buffRemainingSeconds <= 0f)
            {
                buffRemainingSeconds = 0f;
                activeBuff = ActiveBuffKind.None;
                if (buffPillGO != null) buffPillGO.SetActive(false);
            }
            else if (buffPillTimer != null)
            {
                int sec = Mathf.CeilToInt(buffRemainingSeconds);
                buffPillTimer.text = $"{activeBuffLabel}  ({sec}s)";
            }
        }

        // Wait until no other modal is open before popping a pending dilemma
        if (pendingDilemmaReady && !IsDilemmaOpen && CanOpenDilemmaNow())
        {
            pendingDilemmaReady = false;
            ShowDilemmaById(pendingDilemmaId);
            return;
        }

        if (IsDilemmaOpen) return;

        nextEventTimer -= Time.deltaTime;
        if (nextEventTimer <= 0f)
        {
            nextEventTimer = 105f;
            TriggerNextWorldEvent();
        }
    }

    private bool CanOpenDilemmaNow()
    {
        if (Player_UI.Instance != null && Player_UI.Instance.IsBlockingModalOpen) return false;
        if (PlacementManager.Instance != null && PlacementManager.Instance.IsPlacing) return false;
        if (ShipSailingMode.Instance != null && ShipSailingMode.Instance.IsActive()) return false;
        return true;
    }

    private void TriggerNextWorldEvent()
    {
        int step = eventCycleIndex++;
        // Alternate between automatic world conditions (wind/harvest/breeze) and interactive Royal Dilemmas!
        if (step % 2 == 0)
        {
            int wPick = (step / 2) % 3;
            if (wPick == 0)
            {
                ActivateBuff(ActiveBuffKind.TradeWinds, "PASSATWINDE", "+35% Schiffstempo", 75f, new Color(0.36f, 0.86f, 1f));
                NotificationManager.Instance?.Notify("evt_winds", "Günstige Passatwinde! Alle deine Schiffe segeln +35% schneller!", 6f, NotificationType.Info);
            }
            else if (wPick == 1)
            {
                ActivateBuff(ActiveBuffKind.GoldenHarvest, "GOLDENE ERNTE", "+35% Produktion", 75f, UITheme.AccentGold);
                NotificationManager.Instance?.Notify("evt_harvest", "Goldene Ernte! Alle Produktionsgebäude liefern +35% mehr Ertrag!", 6f, NotificationType.Success);
            }
            else
            {
                ActivateBuff(ActiveBuffKind.HealingBreeze, "HEILBRISE", "2x Armee-Heilung", 70f, UITheme.TextPositive);
                NotificationManager.Instance?.Notify("evt_breeze", "Heilende Meeresbrise! Deine Truppen regenerieren doppelt so schnell!", 6f, NotificationType.Success);
            }
        }
        else
        {
            bool soloAI = IslandWarlordAI.Instance != null && IslandWarlordAI.Instance.IsActive;
            int totalDilemmas = soloAI ? 4 : 3;
            pendingDilemmaId = ((step - 1) / 2) % totalDilemmas;
            pendingDilemmaReady = true;
        }
    }

    public void ActivateBuff(ActiveBuffKind kind, string title, string shortDesc, float durationSec, Color accent)
    {
        activeBuff = kind;
        activeBuffLabel = shortDesc;
        activeBuffColor = accent;
        buffRemainingSeconds = durationSec;

        if (buffPillGO != null)
        {
            buffPillGO.SetActive(true);
            if (buffPillTitle != null) { buffPillTitle.text = title; buffPillTitle.color = accent; }
            if (buffPillTimer != null) buffPillTimer.text = $"{shortDesc}  ({Mathf.CeilToInt(durationSec)}s)";
            if (buffPillBorder != null)
            {
                var ol = buffPillBorder.GetComponent<Outline>();
                if (ol != null) ol.effectColor = accent;
            }
        }
    }

    private void ShowDilemmaById(int id)
    {
        if (dilemmaRoot == null) BuildUI();
        if (dilemmaRoot == null) return;

        int wood = Player_UI.Instance != null ? Player_UI.Instance.GetResource("holz") : 0;
        int gold = Player_UI.Instance != null ? Player_UI.Instance.GetResource("gold") : 0;
        int wheat = Player_UI.Instance != null ? Player_UI.Instance.GetResource("weizen") : 0;

        switch (id)
        {
            case 0: // Gestrandeter Handelskonvoi
                PresentDilemma(
                    "GESTRANDETER HANDELSKONVOI",
                    "Ein verbündetes Handelsschiff ist an einem Riff nahe deiner Gewässer aufgelaufen. Die Kapitänin bittet um Reparaturholz — oder du könntest die kostbare Fracht selbst bergen.",
                    "A) KONVOI RETTEN (-25 Holz)\n<size=11><color=#6FE38B>+110 Gold · +10% Stimmung · Deckt 1 Meeresschatz auf!</color></size>",
                    wood >= 25,
                    () =>
                    {
                        ResourceManager.Instance?.SpendResource("holz", 25);
                        ResourceManager.Instance?.AddResource("gold", 110);
                        AddMood(10);
                        if (OceanTreasureSystem.RevealAndPingRandomTreasure(out Vector2 pos))
                            NotificationManager.Instance?.NotifyAt("dilemma_convoy", "Konvoi gerettet! +110 Gold & Schatzposition auf Seekarte markiert!", pos, 6f, NotificationType.Success);
                        else
                            NotificationManager.Instance?.Notify("dilemma_convoy", "Konvoi gerettet! +110 Gold & +10% Stimmung!", 5f, NotificationType.Success);
                    },
                    "B) FRACHT BERGEN (Kostenlos)\n<size=11><color=#F7D77F>+55 Eisen · +45 Holz</color> · <color=#F87171>-8% Stimmung</color></size>",
                    true,
                    () =>
                    {
                        ResourceManager.Instance?.AddResource("eisen", 55);
                        ResourceManager.Instance?.AddResource("holz", 45);
                        AddMood(-8);
                        IslandWarlordAI.BoostAggression();
                        NotificationManager.Instance?.Notify("dilemma_loot", "Wrack geplündert: +55 Eisen, +45 Holz!", 5f, NotificationType.Warning);
                    });
                break;

            case 1: // Wandernder Waffenschmied-Meister
                PresentDilemma(
                    "WANDERNDER WAFFENSCHMIED-MEISTER",
                    "Ein legendärer Waffenschmied ankert an deiner Küste. Er bietet an, deine Kasernen mit geheimen Schmiedetechniken zu segnen — oder dir seine seltenen Barren zu überlassen.",
                    "A) MEISTER ANHEUERN (-75 Gold)\n<size=11><color=#6FE38B>+35% Kasernen-Tempo & +15% Armee-Schaden (100s)</color></size>",
                    gold >= 75,
                    () =>
                    {
                        ResourceManager.Instance?.SpendResource("gold", 75);
                        ActivateBuff(ActiveBuffKind.MasterBlacksmith, "MEISTER-SCHMIEDE", "+35% Rekrut. · +15% Dmg", 100f, new Color(1f, 0.56f, 0.18f));
                        NotificationManager.Instance?.Notify("dilemma_smith", "Meisterschmied aktiv! Kasernen +35% schneller & Armee +15% stärker!", 6f, NotificationType.Success);
                    },
                    "B) SCHMIEDEGUT ANNEHMEN (Kostenlos)\n<size=11><color=#6FE38B>+40 Eisen · +40 Stein für deine Waffenschmiede</color></size>",
                    true,
                    () =>
                    {
                        ResourceManager.Instance?.AddResource("eisen", 40);
                        ResourceManager.Instance?.AddResource("stein", 40);
                        NotificationManager.Instance?.Notify("dilemma_ore", "Handel abgeschlossen: +40 Eisen & +40 Stein!", 5f, NotificationType.Success);
                    });
                break;

            case 2: // Großes Inselfest
                PresentDilemma(
                    "ERNTEDANK & INSELFEST",
                    "Deine Bürger wünschen sich ein großes Inselfest am Hafen. Ein Fest stärkt Moral und Arbeitsfreude enorm — doch Vorräte könnten bald im Krieg gebraucht werden.",
                    "A) INSELFEST AUSRICHTEN (-20 Weizen)\n<size=11><color=#6FE38B>+18% Stimmung & Goldene Ernte (+35% Prod. / 85s)</color></size>",
                    wheat >= 20,
                    () =>
                    {
                        ResourceManager.Instance?.SpendResource("weizen", 20);
                        AddMood(18);
                        ActivateBuff(ActiveBuffKind.GoldenHarvest, "INSELFEST", "+35% Produktion", 85f, UITheme.AccentGold);
                        NotificationManager.Instance?.Notify("dilemma_fest", "Inselfest gefeiert! +18% Stimmung & +35% Produktion!", 6f, NotificationType.Success);
                    },
                    "B) KRIEGSVORRÄTE ANLEGEN (Kostenlos)\n<size=11><color=#6FE38B>+35 Weizen · +25 Fleisch · +15 Frucht</color></size>",
                    true,
                    () =>
                    {
                        ResourceManager.Instance?.AddResource("weizen", 35);
                        ResourceManager.Instance?.AddResource("fleisch", 25);
                        ResourceManager.Instance?.AddResource("wüstenfrucht", 15);
                        NotificationManager.Instance?.Notify("dilemma_stock", "Kriegsvorräte eingelagert: +35 Weizen, +25 Fleisch, +15 Frucht!", 5f, NotificationType.Info);
                    });
                break;

            default: // Korsaren-Tributforderung (Solo AI!)
                PresentDilemma(
                    "KORSAREN-ULTIMATUM",
                    $"{IslandWarlordAI.WarlordName} schickt einen schwarzen Boten: Zahle Gold-Tribut für freien Frieden auf See — oder fordere seine Flotte offen zum Kampf heraus!",
                    "A) TRIBUT ZAHLEN (-70 Gold)\n<size=11><color=#F7D77F>Verzögert den nächsten Korsaren-Überfall deutlich (+120s)</color></size>",
                    gold >= 70,
                    () =>
                    {
                        ResourceManager.Instance?.SpendResource("gold", 70);
                        IslandWarlordAI.DelayNextRaid(120f);
                        NotificationManager.Instance?.Notify("dilemma_tribute", "Tribut gezahlt — die Korsaren-Flotte zieht vorerst ab.", 5f, NotificationType.Info);
                    },
                    "B) KAMPFANSAGE! (Kostenlos)\n<size=11><color=#FF8866>Kriegsfieber: +22% Kampfschaden (95s) & +50 Gold Beutebonus!</color></size>",
                    true,
                    () =>
                    {
                        ResourceManager.Instance?.AddResource("gold", 50);
                        ActivateBuff(ActiveBuffKind.WarFever, "KRIEGSFIEBER", "+22% Kampfschaden", 95f, UITheme.AccentRedHi);
                        IslandWarlordAI.BoostAggression();
                        NotificationManager.Instance?.Notify("dilemma_defy", "Kriegsfieber! Deine Soldaten teilen +22% mehr Schaden aus!", 6f, NotificationType.Combat);
                    });
                break;
        }
    }

    private void PresentDilemma(string title, string body, string aText, bool aEnabled, System.Action aAct, string bText, bool bEnabled, System.Action bAct)
    {
        dilemmaTitle.text = title;
        dilemmaBody.text = body;
        choiceALbl.text = aText;
        choiceBLbl.text = bText;
        choiceABtn.interactable = aEnabled;
        choiceBBtn.interactable = bEnabled;
        UITheme.SetButtonBaseColor(choiceABtn, aEnabled ? UITheme.ButtonGold : UITheme.ButtonDisabled);
        UITheme.SetButtonBaseColor(choiceBBtn, bEnabled ? UITheme.AccentBlue : UITheme.ButtonDisabled);
        onChoiceA = aAct;
        onChoiceB = bAct;

        if (dilemmaAnimator != null) dilemmaAnimator.ShowAnimated();
        else dilemmaRoot.SetActive(true);
        AudioManager.Instance?.PlaySelectSound();
    }

    private void CloseDilemma()
    {
        if (dilemmaAnimator != null) dilemmaAnimator.HideAnimated();
        else if (dilemmaRoot != null) dilemmaRoot.SetActive(false);
    }

    private static void AddMood(int delta)
    {
        if (Player_UI.Instance == null) return;
        int cur = Player_UI.Instance.GetResource("stimmung");
        Player_UI.Instance.SetResource("stimmung", Mathf.Clamp(cur + delta, 5, 100));
    }

    private void BuildUI()
    {
        if (Player_UI.Instance == null || Player_UI.Instance.LayerHUD == null || Player_UI.Instance.LayerModals == null) return;

        // 1. Sleek World Buff Pill docked cleanly LEFT of ClockPanel (zero overlap with SidePanels!)
        if (buffPillGO == null)
        {
            RectTransform pill = UITheme.CreateRect("WorldEventBuffPill", Player_UI.Instance.LayerHUD);
            buffPillGO = pill.gameObject;
            pill.anchorMin = new Vector2(1f, 1f);
            pill.anchorMax = new Vector2(1f, 1f);
            pill.pivot = new Vector2(1f, 1f);
            pill.anchoredPosition = new Vector2(-222f, -74f);
            pill.sizeDelta = new Vector2(216f, 48f);

            buffPillBorder = UITheme.ApplyPanelStyle(buffPillGO, UITheme.PanelBg, UITheme.BorderGold, true);
            buffPillBorder.raycastTarget = false;

            VerticalLayoutGroup pvlg = buffPillGO.AddComponent<VerticalLayoutGroup>();
            pvlg.padding = new RectOffset(10, 10, 5, 5);
            pvlg.spacing = 1f;
            pvlg.childControlWidth = true;
            pvlg.childControlHeight = true;
            pvlg.childForceExpandWidth = true;
            pvlg.childForceExpandHeight = false;

            buffPillTitle = UITheme.CreateText(pill, "BuffTitle", "WELTEREIGNIS", 11.5f, UITheme.TextGold, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            buffPillTitle.gameObject.AddComponent<LayoutElement>().preferredHeight = 18f;
            buffPillTimer = UITheme.CreateText(pill, "BuffDesc", "+35% Bonus", 11f, UITheme.TextPrimary, TextAlignmentOptions.MidlineLeft);
            buffPillTimer.gameObject.AddComponent<LayoutElement>().preferredHeight = 16f;
            buffPillTimer.enableAutoSizing = true;
            buffPillTimer.fontSizeMin = 9f;
            buffPillTimer.fontSizeMax = 11f;

            buffPillGO.SetActive(false);
        }

        // 2. Royal Dilemma Choice Modal
        if (dilemmaRoot == null)
        {
            RectTransform root = UITheme.CreateRect("RoyalDilemmaModal", Player_UI.Instance.LayerModals);
            dilemmaRoot = root.gameObject;
            root.anchorMin = Vector2.zero;
            root.anchorMax = Vector2.one;
            root.offsetMin = Vector2.zero;
            root.offsetMax = Vector2.zero;

            Image dim = dilemmaRoot.AddComponent<Image>();
            dim.color = new Color(0.02f, 0.04f, 0.08f, 0.62f);
            dilemmaAnimator = dilemmaRoot.AddComponent<UIPanelAnimator>();

            RectTransform win = UITheme.CreateRect("DilemmaWindow", root);
            win.anchorMin = new Vector2(0.5f, 0.5f);
            win.anchorMax = new Vector2(0.5f, 0.5f);
            win.pivot = new Vector2(0.5f, 0.5f);
            win.sizeDelta = new Vector2(580f, 355f);
            Image wImg = UITheme.ApplyPanelStyle(win.gameObject, UITheme.PanelBg, UITheme.BorderGold);
            wImg.raycastTarget = true;
            dilemmaAnimator.windowTarget = win;

            VerticalLayoutGroup vlg = win.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(24, 24, 18, 18);
            vlg.spacing = 10f;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            TextMeshProUGUI tag = UITheme.CreateText(win, "Tag", "REICHS-ENTSCHEIDUNG", 11f, UITheme.TextSecondary, TextAlignmentOptions.Center, FontStyles.Bold);
            tag.gameObject.AddComponent<LayoutElement>().preferredHeight = 16f;

            dilemmaTitle = UITheme.CreateText(win, "Title", "EREIGNIS", 21f, UITheme.TextGold, TextAlignmentOptions.Center, FontStyles.Bold);
            dilemmaTitle.gameObject.AddComponent<LayoutElement>().preferredHeight = 30f;

            GameObject div = UITheme.CreateDivider(win);
            var divLe = UITheme.GetOrAdd<LayoutElement>(div);
            divLe.minHeight = 2f; divLe.preferredHeight = 2f;

            dilemmaBody = UITheme.CreateText(win, "Body", "", 13.5f, UITheme.TextPrimary, TextAlignmentOptions.Center);
            var bodyLe = dilemmaBody.gameObject.AddComponent<LayoutElement>();
            bodyLe.minHeight = 68f;
            bodyLe.flexibleHeight = 1f;

            choiceABtn = UITheme.CreateButton(win, "ChoiceA", "Option A", UITheme.ButtonGold, UITheme.BorderGold, 13f, () =>
            {
                var act = onChoiceA;
                CloseDilemma();
                act?.Invoke();
                AudioManager.Instance?.PlayCompleteSound(Vector3.zero);
            });
            choiceABtn.gameObject.AddComponent<LayoutElement>().preferredHeight = 56f;
            choiceALbl = choiceABtn.GetComponentInChildren<TextMeshProUGUI>();
            choiceALbl.enableAutoSizing = true; choiceALbl.fontSizeMin = 10f; choiceALbl.fontSizeMax = 13f;

            choiceBBtn = UITheme.CreateButton(win, "ChoiceB", "Option B", UITheme.AccentBlue, UITheme.BorderGoldSoft, 13f, () =>
            {
                var act = onChoiceB;
                CloseDilemma();
                act?.Invoke();
                AudioManager.Instance?.PlaySelectSound();
            });
            choiceBBtn.gameObject.AddComponent<LayoutElement>().preferredHeight = 56f;
            choiceBLbl = choiceBBtn.GetComponentInChildren<TextMeshProUGUI>();
            choiceBLbl.enableAutoSizing = true; choiceBLbl.fontSizeMin = 10f; choiceBLbl.fontSizeMax = 13f;

            dilemmaRoot.SetActive(false);
        }
    }
}
