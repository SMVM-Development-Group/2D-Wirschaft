# Flotte für den 3D-Umstieg

Vorlage ist Assets/Resources/Fleet.png mit der Zuordnung aus SettlementArt.cs. Die Seitenansichten und Unterwasserrümpfe sind eigene Ergänzungen. Die Dateien liegen separat vom aktiven Unity-Projektinhalt.

| Datei | Schiff | Ausstattung |
| --- | --- | --- |
| SmallShip | Schaluppe | Ein Mast, offener Frachtraum, Fässer und Kisten |
| MediumShip | Brigg | Zwei Masten, Gitterluke und Decksladung |
| LargeShip | Flaggschiff | Drei Masten, Sonnensegel, Heckgalerie, sechs Kanonen und Wimpel |

## Vorschau in Blender 5.3

Die .blend-Datei öffnen und mit der Leertaste starten. Der Vorschaubereich spielt zunächst Sail. Mit Alt+P in der Zeitleiste den Vorschaubereich aufheben. Mit P einen neuen Bereich ziehen. Die Marker kennzeichnen jeweils den Anfang. Die türkise Wasserfläche gehört nur zu den PNG-Vorschaubildern.

## Animation bei 25 Bildern pro Sekunde

| Clip | Blender-Bilder | Zeit ab Beginn der Aufnahme | Wiedergabe |
| --- | --- | --- | --- |
| Idle | 1–101 | 0–4 s | Schleife |
| Sail | 111–211 | 4,4–8,4 s | Schleife |
| Broadside | 221–246 | 8,8–9,8 s | einmalig, nur Flaggschiff |
| Sink | 256–276 | 10,2–11 s | einmalig |
| Furl | 286–336 | 11,4–13,4 s | Segel einholen |
| Moored | 336–436 | 13,4–17,4 s | Schleife mit eingeholten Segeln |
| Unfurl | 436–486 | 17,4–19,4 s | Segel setzen |

Für Moored ebenfalls Loop Time aktivieren. Die Shape Keys Boe_0 bis Boe_3 bewegen den Segelsaum zeitversetzt. Reffen zieht Tuch und Schoten gemeinsam hoch.

Die FBX enthält je Schiff eine durchgehende Aufnahme. Im Unity-Importer Generic und Import BlendShapes verwenden. Im Tab Animation die Bereiche als einzelne Clips anlegen. Wenn die Aufnahme bei Bild 0 beginnt, von beiden Blender-Bildnummern jeweils 1 abziehen. Loop Time für Idle und Sail aktivieren. Das Ende jeder Schleife entspricht dem Anfang. Die Zwischenräume sind keine eigenen Clips.

Der Ursprung liegt mittig auf der Wasserlinie. Der Bug zeigt in Blender nach +Y, die Höhe entlang +Z. Die Rumpflängen betragen ungefähr 7,1 / 9 / 10,8 Blender-Einheiten. Die Skalierung zum Spielraster ist noch offen. Das Spiel bewegt den Elternknoten. Motion übernimmt Wellenbewegung und Untergang. Wind ist ein Shape Key für den Stoff. Team steuert das Blau der Segelstreifen und des Galeriedachs. Die Farben stammen aus Materialien ohne externe Texturen.

## Neu erzeugen

build_fleet.py nur in einer separaten Blender-Sitzung ausführen. Es setzt die Szene zurück und überschreibt die generierten Dateien im selben Ordner.

    blender -b --factory-startup --python-exit-code 1 -P Fleet3D/build_fleet.py
