using UnityEngine;
using UnityEngine.UI;
using TMPro;

// Lives with this scene's HUD. No automatic startup and no changes to simulation time.
public sealed class IslandGuide : MonoBehaviour
{
    static IslandGuide current;
    Player_UI ui;
    TextMeshProUGUI title, body;
    int step;
    float checkAt;
    Vector3 origin;
    float zoom;
    Camera cam;
    BuildingInstance site;
    readonly System.Collections.Generic.HashSet<BuildingInstance> initial = new();

    static readonly (string title, string task)[] lessons = {
        ("Deine Insel", "Bewege die Kamera mit WASD oder den Pfeiltasten. Mit dem Mausrad zoomst du. Die Leertaste bringt dich zurück zur Heimat."),
        ("Vorkommen finden", "Öffne unten Rohstoffe. Die Symbole zeigen dir, wo du bauen kannst. Ohne Menü siehst du dort Bäume, Felder, Tiere, Sträucher und Felsen."),
        ("Erste Produktion", "Wähle die Holzhütte oder einen anderen Rohstoffbetrieb aus. Prüfe vorher oben deinen Holzbestand und die Baukosten auf der Karte."),
        ("Bauplatz wählen", "Klicke auf ein passendes freies Vorkommen. Grün bedeutet gültig. Rechtsklick oder Esc bricht die Platzierung ab. Falls nötig, wähle den Betrieb erneut."),
        ("Bauarbeiter", "Die Absperrung markiert den Bauplatz. Sobald ein Arbeiter eintrifft, steigt Baustaub auf. Warte auf die Fertigstellung. Bei Stillstand prüfe, ob ein Weg und freie Arbeiter vorhanden sind."),
        ("Betrieb prüfen", "Klicke dein fertiges Gebäude an. Prüfe Produktion und Personal. Häuser schaffen Platz für Einwohner. Fehlen Rohstoffe für die Verarbeitung, stockt die Produktion."),
        ("Bilanz prüfen", "Öffne unten Statistik. Vergleiche Vorräte und Verbrauch. Bei dauerhaft sinkenden Beständen brauchst du mehr Produktion oder Handel."),
        ("Handel", "Schließe Statistik und öffne Markt. Dort kannst du Angebote anderer Spieler kaufen oder eigene Waren gegen Gold anbieten. Ein Kauf ist für das Tutorial nicht nötig."),
        ("Stege und Küsten", "Schließe den Markt. Wähle unter Schiffe & Steg den Steg und ziehe mit gedrückter Maustaste eine Linie vom Ufer ins Wasser."),
        ("In See stechen", "Wähle ein kleines Schiff und platziere es an einem ausreichend langen, mit deiner Insel verbundenen Steg. Erkunde mit dem Schiff den Nebel. Entdeckte Inseln bleiben auf der Karte."),
        ("Verteidigung", "Baue unter Militär & Lager eine Kaserne. Im Gebäudefenster kannst du Soldaten ausbilden. Wähle anschließend einen Soldaten aus."),
        ("Befehle", "Mit Bewegen schickst du deine Truppe zum Ziel. Wähle eine defensive Haltung für den Schutz der Siedlung. Tab zeigt die Spielerübersicht. Du kannst den Rundgang jederzeit erneut starten.")
    };

    public static void Toggle(Player_UI hud)
    {
        if (current)
        {
            current.gameObject.SetActive(!current.gameObject.activeSelf);
            return;
        }
        var panel = UITheme.CreateRect("IslandGuide", hud.LayerHUD);
        panel.anchorMin = panel.anchorMax = panel.pivot = new Vector2(0,1);
        panel.anchoredPosition = new Vector2(14,-82);
        panel.sizeDelta = new Vector2(375,232);
        panel.gameObject.AddComponent<Image>().color = UITheme.PanelBgDeep;
        current = panel.gameObject.AddComponent<IslandGuide>();
        current.Build(hud);
    }

    void Build(Player_UI hud)
    {
        ui = hud;
        cam = Camera.main;
        if (cam) { origin = cam.transform.position; zoom = cam.orthographicSize; }
        title = UITheme.CreateText(transform,"Title","",18,UITheme.TextGold);
        body = UITheme.CreateText(transform,"Task","",16,UITheme.TextPrimary,TextAlignmentOptions.TopLeft);
        Place(title.rectTransform,16,8,325,32);
        Place(body.rectTransform,16,47,342,132);
        void Button(string caption,int x,int y,int width,UnityEngine.Events.UnityAction action)
        {
            var button = UITheme.CreateButton(transform,caption,caption,UITheme.ButtonNeutral,UITheme.BorderGoldSoft,13,action);
            Place((RectTransform)button.transform,x,y,width,32);
        }
        Button("X",330,8,32,()=>gameObject.SetActive(false));
        Button("Zurück",14,187,88,()=>Show(Mathf.Max(0,step-1)));
        Button("Neu starten",108,187,112,()=>Show(0));
        Button("Weiter",226,187,133,()=>Show(step+1));
        Show(0);
    }

    static void Place(RectTransform rt,int x,int y,int w,int h)
    {
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0,1);
        rt.anchoredPosition = new Vector2(x,-y);
        rt.sizeDelta = new Vector2(w,h);
    }

    void Show(int index)
    {
        if (index >= lessons.Length) { gameObject.SetActive(false); index = 0; }
        step = index;
        checkAt = Time.unscaledTime + 1.4f;
        title.text = $"{step+1}/{lessons.Length}   {lessons[step].title}";
        body.text = lessons[step].task;
        if (step <= 2)
        {
            initial.Clear();
            foreach (var b in BuildingInstance.AllBuildings) if (b) initial.Add(b);
            site = null;
        }
    }

    void Update()
    {
        if (Time.unscaledTime < checkAt) return;
        checkAt = Time.unscaledTime + .15f;
        var placement = PlacementManager.Instance;
        bool done = false;
        switch (step)
        {
            case 0: done = cam && ((origin-cam.transform.position).sqrMagnitude > 1 ||
                                 Mathf.Abs(zoom-cam.orthographicSize) > .25f); break;
            case 1: done = ui.IsSubMenuOpen; break;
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
            case 4: done = site && site.IsConstructed(); break;
            case 5: done = BuildingInfoPanel.Instance && BuildingInfoPanel.Instance.IsVisible; break;
            case 6: done = ui.StatisticsOpen; break;
            case 7: done = TradingUI.Instance && TradingUI.Instance.IsOpen; break;
            case 8: done = placement && placement.PlacedPierTiles > 0; break;
            case 9: done = Ship.ActiveShips.Exists(s => s && s.isLocal); break;
            case 10: done = SelectionManager.Instance && SelectionManager.Instance.SelectedSoldiers.Count > 0; break;
        }
        if (done) Show(step+1);
    }
}