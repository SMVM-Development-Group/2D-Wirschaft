# Isles of Wealth · lokale 3D-Ansicht

Im 3D-Modus das Mausrad gedrückt halten und seitlich ziehen, um die Kamera zu drehen. Vertikales Ziehen verändert die Neigung zwischen 30 und 82 Grad. Die Taste **Ende** stellt die Nordausrichtung mit 49 Grad Neigung wieder her. Scrollen zoomt, Rechtsziehen und WASD verschieben den Ausschnitt in Blickrichtung. In 2D verschiebt auch das gedrückte Mausrad die Karte.

Im Startmenü Einstellungen oder im Spiel das Spielmenü öffnen. Unter **Darstellung / View** zwischen 2D und 3D wechseln. In 3D über Qualität zwischen Normal, Expensive und Low wechseln. Übernehmen schreibt den lokalen PlayerPrefs-Wert Isles.View. Abbrechen verwirft den Entwurf. Ohne gesetzten Wert startet das Spiel in 2D.

Die Kamera nutzt den Mittelpunkt und die sichtbare Breite der bisherigen Kamera. Die logischen Spielobjekte und Photon-IDs bleiben bestehen. Die 3D-Darstellung lebt im Objekt Island display auf Ebene 30. Das Spiel nutzt weiterhin seine 2D-Collider. Die 3D-Mausposition kommt aus einem Strahl auf das Terrain oder die Wasserebene. Der Menü- und Lobbyhintergrund bleibt in 2D.

## Quellen und Zuordnung

Die mitgelieferte ZIP in Temp/IslesPack entpacken und Tools/Isles3D/export.py mit Blender 5.3 im Hintergrund aus dem Projektstamm ausführen. Unity kann Temp leeren. Die ZIP liegt weiterhin im Downloadordner. Die FBX-Dateien und PNGs in Assets/Resources/Isles3D sind unabhängig von Blender einsetzbar. Die drei Schiffs-FBX aus Fleet3D nach Änderungen erneut in dieses Verzeichnis kopieren. Die originalen GLBs werden nicht parallel geladen.

Die Auflösung der Gebäude erfolgt über SettlementArt.For und den Tile-Wert. Jede der ersten 14 Zeilen nutzt den Bauclip aus Aufbau und eine separate Arbeitssequenz mit dem Präfix Job_. Ein Arbeitseinsatz setzt eine tatsächlich zugewiesene Figur am Arbeitsplatz voraus.

| Tile | Modell | Tätigkeit |
|---|---|---|
| Cottage | Kleines_Haus | Reparieren |
| House | Grosses_Haus | Gartenpflege |
| Store | Lagerhaus | Kiste bewegen |
| Hall | Hauptlager | Kontrolle |
| Forester | Holzhuette | Holz spalten |
| Wheat | Farm | Ernten |
| Pasture | Viehhof | Füttern |
| Orchard | Wuestenfruchtfarm | Pflücken |
| Quarry | Steinwerk | Stein bearbeiten |
| Iron | Eisenmine | Erz abbauen |
| Gold | Goldmine | Erz abbauen |
| Barracks | Kaserne | Training |
| Tower | Turm | Wache |
| Pier | Steg | Planken bearbeiten |
| Sloop | SmallShip | Liegen, Fahrt, Untergang |
| Brig | MediumShip | Liegen, Fahrt, Untergang |
| Flagship | LargeShip | Liegen, Fahrt, Untergang |

| Typ | Modell oder Clips |
|---|---|
| Holz | Laubbaum und Nadelbaum |
| Stein / Eisen / Gold | Steinhaufen / Felsen_Eisen / Felsen_Gold |
| Tier / Obst / Weizen | Kuehe / Obstbaum / Weizenfeld |
| Villager | Idle, Walk, Gather, Death |
| Worker | Idle, Walk, Build, Chop, Mine, Harvest, Death |
| Archer | Idle, Walk, Shoot, Death |
| Shieldbearer | Idle, Walk, Guard, Bash, Death |
| Spearman | Idle, Walk, Thrust, Death |
| Swordsman | Idle, Walk, Slash, Death |

Die drei JSON-Dateien in Assets/Resources/Isles3D steuern Lichtanzahl, angeforderte Schattenauflösung, Wasserdetails und Dekoration. URP rasterisiert alle Stufen. Die Pipeline kann Schattenauflösungen begrenzen. Es gibt keinen validierten Raytracing-Pass.

## Prüfablauf in einer isolierten Projektkopie

Unity 6000.4.7f1 mit -batchmode, -projectPath und -executeMethod aufrufen. IslesImport.Check listet die FBX-Importe auf. IslesPreview.Check rendert Island.png und Night.png mit sieben Objekten und prüft das Erzeugen und Abbauen der Ansicht. Für beide -quit angeben. IslesPlayCheck.Start öffnet die GameScene im Play-Modus, durchläuft zehn 2D–3D–2D-Zyklen und beendet den Editor selbst. Hier -quit weglassen. Die Testbilder der einzelnen Kameras enthalten kein Overlay-HUD.

Die Bildprüfung und die Abdeckungslücken sind in TESTS.md dokumentiert.
