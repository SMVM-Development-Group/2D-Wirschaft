# Prüfstand und Grenzen

Projektzweig dev-franzose, Unity 6000.4.7f1, URP 17.4.0, Input System 1.19.0. Der geöffnete Editor blieb auf der Startszene. Die Prüfungen liefen mit einer getrennten Kopie von Assets, Packages und ProjectSettings in Builds/IslesCheck. Die Bilder sind Kamerarenderings ohne Overlay-UI.

## Umfang

- 26 Szenen exportiert, davon 14 mit Aufbau. 61 FBX einschließlich 26 separater Tätigkeiten, sechs Figuren und drei Schiffen sowie 89 Texturen. Imported.txt nennt die tatsächlich importierten Clips. Zusätzliche nummerierte Varianten einzelner NLA-Strips werden nicht als neue Tätigkeiten gezählt.
- IslesPreview stellt vier Gebäude und drei Schiffe auf einer synthetischen Testinsel auf. Die Nachtansicht verwendet dieselbe Geometrie, eine abgedunkelte Sonne und die lokalen Lichtquellen. Dies ist kein vollständiger Test des Tag-Nacht-Ablaufs.
- IslesPlayCheck startet die tatsächliche GameScene lokal ohne Lobby. Der Test wechselt drei Qualitätsstufen mit 2D ab. Die Kameraansichten werden direkt aufgenommen. Die Speicherwerte aus Profiler.GetTotalAllocatedMemoryLong enthalten Editoranteile und eignen sich nicht als GPU- oder Spielerbenchmark.
- Der Windows-Entwicklungsbuild verwendet nur die GameScene. Für den Test wurden EditorProbe.cs.txt und IslesPlayerProbe.cs.txt unter Weglassen von .txt ausschließlich in die Testkopie nach Assets kopiert. Der Einstieg EditorProbe.Build erzeugt Probe/Isles.exe. Das Programm läuft mit -batchmode mit Grafikgerät und beendet sich nach dem Test. Diese beiden Skripte gehören nicht in die veröffentlichte Version.

## Einschränkungen

- Keine komplette Partie bis zum Sieg, keine Netzwerkabnahme für Host, Client oder Wiedereintritt. Der Darstellungswechsel schreibt keine Photon-Ereignisse. Handel, Gefecht, Landung, Bau, Kolonie, Reparatur und Abriss sind nicht als vollständige Szenarien abgenommen. Mobile und WebGL sind ungeprüft.
- Kein neuer 3D-Menühintergrund. Gebäudezuordnung über den vorhandenen Tile-Katalog. Keine eigenen Modelle für eventuell später aktivierte Mauern und Tore. 3D-Namensschilder, Lebensbalken, alle VFX und das Gedächtnis für zuletzt gesehene Gegner sind nicht vollständig übertragen.
- Die Fundamentprüfung prüft die rechnerische Höhe. Ein automatischer Test des sichtbaren Meshkontakts, der Türen oder einer Treppengeometrie an jeder Kante fehlt. Sockel sind rechteckig, die Küste bleibt stellenweise rasterförmig. Das Relief verwendet keine vollständig modellierten Klippen oder triplanaren Felsen. Stege verwenden das gelieferte Modell ohne individuellen Pfahlzuschnitt.
- Das erste aktive Besatzungsmitglied am Arbeitsplatz erhält die Jobsequenz. Zusätzliche Beschäftigte verwenden reguläre Figurenclips. Keine IK-Abnahme, kein kompletter Export beweglicher Arbeitsmaschinen. Die Figuren verwenden die Stoffkarten des Pakets, die Blender-Materialgraphen sind nicht vollständig gebacken. Segel setzen, Reffen und Breitseite sind im FBX enthalten, im Spiel werden Liegen, Fahrt und Untergang angesteuert.
- Keine vollständige Preset- oder Performanceabnahme. Insbesondere fehlen belastbare Messungen mit dichter Bebauung, separate GPU-Zeiten, durchgängige Mesh-LODs, hochwertige Reflexionen, Kielwasser, SSAO, Bloom und Hardware-Raytracing. Kein separater DXR-Build. Ladestottern beim ersten Umschalten und zusätzlicher Speicherbedarf durch Resources sind möglich.

## Ergebnisse der Testläufe

Die Editor-Testszene hat 400 rechnerische Kombinationen aus den gefundenen BuildingData-Einträgen, Rotationen und Profilen geprüft. Varianten und doppelte Definitionen sind mitgezählt. Sieben sichtbare Objekte blieben in zehn isolierten Neuaufbauten erhalten.

Im Play-Modus meldete die GameScene bei allen 21 Stichproben drei Gebäude mit unveränderten IDs und Trefferpunkten. Nach jedem Rückwechsel entsprach die Culling-Maske der Ausgangskamera. Die Prüfung rief die Schaltflächen für Ansicht, Qualität und Abbrechen im Dialog per UnityEvent auf. Sie prüfte den unveränderten lokalen Wert nach Abbrechen. Es gab keine automatischen OS-Mausklicks auf den Hauptmenüeintrag.

Der Editor meldete bei der Indizierung eine ArgumentOutOfRangeException in UnityEditor.Search.SearchDatabase. Die Spieltests liefen weiter. Beim ersten Windows-Build fehlte der Unlit-Shader für die Markierungen. Eigene Materialreferenzen in Resources beheben das. Ein weiterer Durchlauf zeigte eine unzulässige MaterialPropertyBlock-Initialisierung im Konstruktor. Sie wurde in Open verschoben.

Die Ergebniszeilen der Prüfungen sind in Results.txt zusammengefasst. Match0.png und Match1.png zeigen den 2D- und 3D-Kamerainhalt derselben lokalen Partie. Crew.png zeigt eine Nahaufnahme. Island.png und Night.png stammen aus der separaten Testszene, Player.png aus dem Windows-Player.
Der abschließende Windows-Testbuild nach der Korrektur lief mit Exitcode 0 und ohne protokollierte Exception. Die sieben letzten Zeilen in Results.txt zeigen den abschließenden Lauf von 2D über Low, Normal und Expensive mit jeweiliger Rückkehr zu 2D. Die Editor-Bilder stammen vom vorherigen Durchlauf.
