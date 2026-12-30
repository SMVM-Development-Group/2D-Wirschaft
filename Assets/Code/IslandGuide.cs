using UnityEngine;
using UnityEngine.UI;
using TMPro;

/// <summary>
/// Polished interactive 12-step Island Guide docked Top-Left (never overlapped by toasts!).
/// Fixes:
/// - Full UITheme.ApplyPanelStyle + gold trim + step progress bar + UIPanelAnimator
/// - Eliminates title/[X] overlap and multi-line text clipping into buttons
/// - Snapshots baselines on restart (pier tiles, ships) so steps don't auto-skip
/// - Guards against Voyage.Loading & re-fetches Camera.main cleanly
/// - Green celebration flash + chime on step completion & proper "Fertig" final button
/// </summary>
public sealed class IslandGuide : MonoBehaviour
{
    static IslandGuide current;
    Player_UI ui;
    UIPanelAnimator panelAnim;
    TextMeshProUGUI title, body, nextBtnLabel;
    Image progressFill, flashBorder;
    Button prevBtn;
    int step;
    float checkAt;
    float flashTimer;
    Vector3 origin;
    float zoom;
    Camera cam;
    BuildingInstance site;
    int basePierTiles;
    int baseShipCount;
    readonly System.Collections.Generic.HashSet<BuildingInstance> initial = new();

    public static bool IsOpen => current != null && current.panelAnim != null && current.panelAnim.IsShowing;

    static readonly (string title, string task)[] lessons = {
        ("Deine Insel", "Bewege die Kamera mit WASD oder den Pfeiltasten. Mit dem Mausrad zoomst du. Die Leertaste bringt dich zurück zur Heimat."),
        ("Vorkommen finden", "Öffne unten „Rohstoffe“. Die Symbole zeigen dir, wo du bauen kannst. Ohne Menü siehst du dort Bäume, Felder, Tiere, Sträucher und Felsen."),
        ("Erste Produktion", "Wähle die Holzhütte oder einen anderen Rohstoffbetrieb aus. Prüfe oben deinen Holzbestand und die Baukosten auf der Karte."),
        ("Bauplatz wählen", "Klicke auf ein passendes freies Vorkommen. Grün bedeutet gültig. Rechtsklick oder Esc bricht die Platzierung ab."),
        ("Bauarbeiter", "Die Absperrung markiert den Bauplatz. Sobald ein Arbeiter eintrifft, steigt Baustaub auf. Warte kurz auf die Fertigstellung."),
        ("Betrieb prüfen", "Klicke dein fertiges Gebäude an. Prüfe Produktion und Personal. Häuser schaffen Schlafplätze und erhöhen dein Bevölkerungslimit."),
        ("Bilanz prüfen", "Öffne unten „Statistik“. Vergleiche Vorräte und Netto-Raten. Bei sinkenden Beständen brauchst du mehr Betriebe oder Handel."),
        ("Handel", "Schließe die Statistik und öffne „Markt“. Dort kannst du Angebote anderer Spieler kaufen oder eigene Waren gegen Gold anbieten."),
        ("Stege und Küsten", "Schließe den Markt. Wähle unter „Schiffe & Steg“ den Steg und ziehe mit gedrückter Maustaste eine Linie vom Ufer ins Wasser."),
        ("In See stechen", "Wähle ein kleines Schiff und platziere es an einem mit deiner Insel verbundenen Steg. Erkunde damit den Nebel des Krieges!"),
        ("Verteidigung", "Baue unter „Militär & Lager“ eine Kaserne. Im Gebäudefenster kannst du Soldaten ausbilden. Wähle anschließend einen Soldaten aus."),
        ("Befehle", "Mit Bewegen oder Rechtsklick führst du deine Truppe. Wähle eine Haltung zum Schutz deiner Insel. Tab öffnet die Spielerübersicht.")
    };

    public static void Toggle(Player_UI hud)
    {
        if (hud == null) return;
        if (current)
        {
            if (current.panelAnim != null)
            {
                if (current.panelAnim.IsShowing) current.panelAnim.HideAnimated();
                else current.panelAnim.ShowAnimated();
            }
            else
            {
                current.gameObject.SetActive(!current.gameObject.activeSelf);
            }
            return;
        }
        var panel = UITheme.CreateRect("IslandGuide", hud.LayerHUD);
        panel.anchorMin = panel.anchorMax = panel.pivot = new Vector2(0, 1);
        panel.anchoredPosition = new Vector2(16, -76);
        panel.sizeDelta = new Vector2(396, 268);
        UITheme.ApplyPanelStyle(panel.gameObject, UITheme.PanelBg, UITheme.BorderGold, false);
        current = panel.gameObject.AddComponent<IslandGuide>();
        current.Build(hud);
    }

    public static void HideIfOpen()
    {
        if (current != null && current.panelAnim != null && current.panelAnim.IsShowing)
            current.panelAnim.HideAnimated();
    }

    void Build(Player_UI hud)
    {
        ui = hud;
        panelAnim = gameObject.AddComponent<UIPanelAnimator>();
        cam = Camera.main;
        if (cam) { origin = cam.transform.position; zoom = cam.orthographicSize; }

        // Header icon + title (cleanly stops at x = 342 before the [X] button at x = 352!)
        Image compassIcon = UITheme.CreateIcon(transform, "GuideIcon", UITheme.GetUiIcon("icon_compass"), 24f);
        Place(compassIcon.rectTransform, 14, 12, 24, 24);

        title = UITheme.CreateText(transform, "Title", "", 16.5f, UITheme.TextGold, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
        Place(title.rectTransform, 46, 8, 294, 32);

        Button closeBtn = UITheme.CreateButton(transform, "Close", "×", UITheme.ButtonNeutral, UITheme.BorderGoldSoft, 18, () => panelAnim.HideAnimated());
        Place((RectTransform)closeBtn.transform, 352, 9, 30, 30);

        // Progress bar under header
        RectTransform barBg = UITheme.CreateRect("ProgressBg", transform);
        Place(barBg, 14, 46, 368, 7);
        Image barBgImg = barBg.gameObject.AddComponent<Image>();
        barBgImg.color = new Color(0.04f, 0.06f, 0.10f, 0.9f);
        barBgImg.raycastTarget = false;

        RectTransform barFillRT = UITheme.CreateRect("ProgressFill", barBg);
        barFillRT.anchorMin = Vector2.zero;
        barFillRT.anchorMax = Vector2.one;
        barFillRT.offsetMin = Vector2.zero;
        barFillRT.offsetMax = Vector2.zero;
        progressFill = barFillRT.gameObject.AddComponent<Image>();
        progressFill.sprite = UITheme.GlossyBarSprite;
        progressFill.type = Image.Type.Filled;
        progressFill.fillMethod = Image.FillMethod.Horizontal;
        progressFill.color = UITheme.AccentGold;
        progressFill.raycastTarget = false;

        // Body text with ample breathing room above buttons
        body = UITheme.CreateText(transform, "Task", "", 14.5f, UITheme.TextPrimary, TextAlignmentOptions.TopLeft);
        Place(body.rectTransform, 16, 62, 364, 146);

        // Footer buttons
        prevBtn = UITheme.CreateButton(transform, "Zurück", "Zurück", UITheme.ButtonNeutral, UITheme.BorderGoldSoft, 13, () => Show(Mathf.Max(0, step - 1)));
        Place((RectTransform)prevBtn.transform, 14, 220, 96, 34);

        Button restartBtn = UITheme.CreateButton(transform, "Neustart", "Neu starten", UITheme.ButtonNeutral, UITheme.BorderGoldSoft, 13, () => Show(0, resetBaselines: true));
        Place((RectTransform)restartBtn.transform, 118, 220, 116, 34);

        Button nextBtn = UITheme.CreateButton(transform, "Weiter", "Weiter", UITheme.ButtonPrimary, UITheme.BorderGold, 13, () => Show(step + 1));
        Place((RectTransform)nextBtn.transform, 242, 220, 140, 34);
        nextBtnLabel = nextBtn.GetComponentInChildren<TextMeshProUGUI>();

        flashBorder = GetComponent<Image>();
        Show(0, resetBaselines: true);
        panelAnim.ShowAnimated();
    }

    static void Place(RectTransform rt, int x, int y, int w, int h)
    {
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0, 1);
        rt.anchoredPosition = new Vector2(x, -y);
        rt.sizeDelta = new Vector2(w, h);
    }

    void Show(int index, bool resetBaselines = false, bool celebrate = false)
    {
        if (index >= lessons.Length)
        {
            if (panelAnim != null) panelAnim.HideAnimated();
            else gameObject.SetActive(false);
            step = 0;
            return;
        }
        step = index;
        checkAt = Time.unscaledTime + 1.1f;
        title.text = $"{step + 1}/{lessons.Length}  ·  {lessons[step].title}";
        body.text = PointerInput.Mobile ? step switch
        {
            0 => "Ziehe mit einem Finger die Karte. Mit zwei Fingern zoomst du. Heim bringt dich zurück zur Insel.",
            3 => "Tippe ein freies Vorkommen an. Bei grüner Vorschau bestätigst du mit Bauen. Abbruch beendet die Platzierung.",
            5 => "Tippe dein fertiges Gebäude an. Prüfe Produktion und Personal. Häuser erhöhen dein Bevölkerungslimit.",
            8 => "Schließe den Markt. Wähle unter Schiffe & Steg den Steg. Ziehe vom Ufer ins Wasser. Zwei Finger bewegen die Karte.",
            11 => "Öffne Truppen und wähle Rahmen. Ziehe über deine Soldaten. Wähle Bewegen und tippe ein Ziel an.",
            _ => lessons[step].task
        } : lessons[step].task;
        if (progressFill != null) progressFill.fillAmount = (float)(step + 1) / lessons.Length;
        if (prevBtn != null) prevBtn.interactable = step > 0;
        if (nextBtnLabel != null) nextBtnLabel.text = step == lessons.Length - 1 ? "Fertig" : "Weiter";

        if (celebrate)
        {
            flashTimer = 0.45f;
            AudioManager.Instance?.PlaySelectSound();
        }

        if (resetBaselines || step == 0)
        {
            cam = Camera.main;
            if (cam) { origin = cam.transform.position; zoom = cam.orthographicSize; }
            basePierTiles = PlacementManager.Instance != null ? PlacementManager.Instance.PlacedPierTiles : 0;
            baseShipCount = 0;
            foreach (var s in Ship.ActiveShips) if (s && s.isLocal) baseShipCount++;
        }

        if (step <= 2 || resetBaselines)
        {
            initial.Clear();
            foreach (var b in BuildingInstance.AllBuildings) if (b) initial.Add(b);
            site = null;
        }
    }

    void Update()
    {
        if (Voyage.Loading) return;

        if (flashTimer > 0f && progressFill != null)
        {
            flashTimer -= Time.unscaledDeltaTime;
            progressFill.color = Color.Lerp(UITheme.AccentGold, UITheme.AccentGreenHi, Mathf.Clamp01(flashTimer / 0.45f));
        }

        if (Time.unscaledTime < checkAt) return;
        checkAt = Time.unscaledTime + .18f;
        if (cam == null) cam = Camera.main;

        var placement = PlacementManager.Instance;
        bool done = false;
        switch (step)
        {
            case 0:
                done = cam && ((origin - cam.transform.position).sqrMagnitude > 1f ||
                               Mathf.Abs(zoom - cam.orthographicSize) > .25f);
                break;
            case 1:
                done = ui != null && ui.IsSubMenuOpen;
                break;
            case 2:
                done = placement && placement.IsPlacing;
                if (!done)
                    foreach (var b in BuildingInstance.AllBuildings)
                        if (b && b.isLocal && !initial.Contains(b)) { done = true; break; }
                break;
            case 3:
                foreach (var b in BuildingInstance.AllBuildings)
                    if (b && b.isLocal && !initial.Contains(b)) { site = b; done = true; break; }
                break;
            case 4:
                if (site != null) done = site.IsConstructed();
                else
                {
                    foreach (var b in BuildingInstance.AllBuildings)
                        if (b && b.isLocal && !initial.Contains(b) && b.IsConstructed()) { done = true; break; }
                }
                break;
            case 5:
                done = BuildingInfoPanel.Instance && BuildingInfoPanel.Instance.IsVisible;
                break;
            case 6:
                done = ui != null && ui.StatisticsOpen;
                break;
            case 7:
                done = TradingUI.Instance && TradingUI.Instance.IsOpen;
                break;
            case 8:
                done = placement && placement.PlacedPierTiles > basePierTiles;
                break;
            case 9:
                int curShips = 0;
                foreach (var s in Ship.ActiveShips) if (s && s.isLocal) curShips++;
                done = curShips > baseShipCount;
                break;
            case 10:
                done = SelectionManager.Instance && SelectionManager.Instance.SelectedSoldiers.Count > 0;
                break;
        }
        if (done) Show(step + 1, celebrate: true);
    }
}
