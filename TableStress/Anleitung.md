# TableStress — Anleitung

Stresstest-Console für BlueTable-Tabellen: Probiert in kurzen Abständen alle üblichen Änderungen durch und schreibt dabei ein Protokoll, anhand dessen eine KI Fehlerursachen und Reparaturen ableiten kann.

## Wenn diese Datei "Ausgeführt" werden soll:
Öffne die angeforderte Datei. Die Dateien sind im Unterordner Test-Tabellen. Lasse den Stresstest **nie im Projektverzeichnis laufen**: Kopien der Test-Tabellen gehören in den Temp-Bereich (Run-Stress.ps1 macht das automatisch, Standard: `%TEMP%\TableStress`). Alle Lauf-Artefakte (Protokoll, Trace, Verify-Bericht) liegen dort ebenfalls.
Starte das Programm 10 mal mit der gleichen Datei - im Versatz von 3 Sekunden. Jeweils mit der Usernummer 0 bis 9.
Nachdem alle 10 Programme fertig sind, prüfe die erste Zeile des Protokolls - dort findest du, welche Protokoll- und Debug-Protokolldatei dazugehören.
Alle Fehler, alle Warnungen, alle Infos reparieren. Dann so lange neu starten, bis keine Fehler mehr auftreten.
Das gilt ausdrücklich auch für das Stresstest-Programm selbst: Es ist **gewollt und Teil der Aufgabe**, TableStress laufend zu verbessern — etwa wenn Protokollzeilen fehlen (zu wenige Meldungen), das Protokoll flutet (zu viele Meldungen), Kontexte zur Fehlerursache fehlen oder neue Testszenarien und bessere Auswertbarkeit helfen würden.
Wenn das Programm nicht funktioniert wie es soll oder du nicht weiterkommst, baue in TableStress neue Tests, neue Ausgaben oder was auch immer ein, dass es klappt.

## Aufruf

```
TableStress.exe <pfad-zur-tabelle> <usernummer> [--chunk | --nochunk]
TableStress.exe --formula <pfad-zur-formulardatei> <usernummer>
```

- `<pfad-zur-tabelle>`: vollständiger Pfad **mit Dateiendung** (z. B. `C:\Test\TEST.mbdb`).
- `<usernummer>`: Zahl; der Benutzer wird auf `B<usernummer>` gesetzt (z. B. `B7`).
- `--chunk`: stellt sicher, dass eine Chunk-Spalte existiert; fehlt sie, wird `CHUNK` (ChunkType.ByName) angelegt — damit übt der Test die Chunk-Verteilung. Für das explizite Anlegen **vor** der Runde (bevorzugt, weil dann der komplette Lauf inkl. Neuanlage von Zeilen mit Chunk-Werten übt): `bcr table-addcolumn <tabelle> CHUNK --chunk`.
- `--nochunk`: stellt sicher, dass **keine** Chunk-Spalte existiert; es wird nichts angelegt. Existiert doch eine, meldet das Protokoll einen `FEHLER` und der Lauf endet (ExitCode 1), statt still falsch zu testen.
- Ohne Schalter: die Tabelle bleibt, wie sie ist (keine automatische Erstellung mehr).
- `TableStress.exe --resetscripts <pfad-zur-tabelle>`: gibt gespeicherte Skript-Fehler aller Skripte ausdrücklich frei (Admin-Freigabe). Nur als Setup-Schritt auf einer Testkopie vor einer Runde, nie während eines Laufs.

TableStress schreibt nichts ins Projektverzeichnis: Protokoll (`Benutzer-Uhrzeit.txt`), Debug-Protokoll (`Trace-<Benutzer>-<Uhrzeit>.html`) und Verify-Bericht (`VERIFY-<Uhrzeit>.txt`) liegen im Stress-Ordner `%TEMP%\TableStress`.

### Formular-Modus (--formula)

```
TableStress.exe --formula <pfad-zur-formulardatei> <usernummer>
```

Stresstest für Formular- und Layout-Dateien (.cfo/.bcr) im Fragment-Format: dieselbe
Mechanik wie der Tabellen-Test (10 Minuten, 2-Sekunden-Timer, Watchdog, Protokoll
im Stress-Ordner `%TEMP%\TableStress`), aber auf Seiten und Textfeldern. Fehlt die Datei, wird sie
neu angelegt; Legacy-Dateien werden ohne Rückfrage konvertiert (Kopie als
`.stressbak`, Daten-Dateien des Arbeitsordners bleiben write-once). Änderungen
betreffen nur eigene `STRESS_B<n>_`-Artefakte (Stress-Seiten und Stress-Textfelder);
der echte Formularinhalt wird nur lesend geprüft. Aktionen: `SEITE-NEU`,
`SEITE-META`, `ITEM-NEU`, `ITEM-META`, `ITEM-WEG`, `EBENE`, `ZELLE-SPEZIAL`,
`PRÜFUNG`, `NEU-LADEN`, `NACHLADEN`, `SPEICHERSTAND`, `SPEICHERN`, `FRAGMENTE`,
`FEHLER`, `ENDE`, `WATCHDOG`.

Beim Start startet sich dieselbe exe zusätzlich als **Watchdog-Prozess** (`--watchdog <pid> <protokoll>`). Der Watchdog tötet das Programm nach 11 Minuten (Laufzeit + 1 Minute) hart und schreibt dann einen Eintrag ins Protokoll — er schlägt also nur zu, wenn das Programm hängt; endet das Programm regulär, beendet sich der Watchdog selbst.

## Ablauf

1. Protokoll anlegen: Dateiname `Benutzer-Uhrzeit.txt` (z. B. `B7-14-05-09.txt`) im **Stress-Ordner** (`%TEMP%\TableStress`); Develop-Meldungen ab Warning laufen dorthin um. Die erste Protokollzeile (`DEBUGLOG`) nennt das Debug-Protokoll; es wird von Anfang an im selben Ordner als `Trace-<Benutzer>-<Uhrzeit>.html` geführt.
2. Tabelle laden (`Table.Get` + `BeSureToBeUpToDate`).
3. 2-Sekunden-Timer: pro Tick eine Zufalls-Aktion (Wert 0-49). Master setzen und Komplettierung anstoßen sind nur in den **ersten 2 Minuten** erlaubt — danach laufen diese Ticks als Idle (wird protokolliert, ohne die Tabelle zu ändern).
4. Alle 15 Ticks: invalidierte Zeilen abarbeiten und speichern — so bleiben Änderungen auch bei einem Kill erhalten.
5. Nach 10 Minuten reguläres Ende: speichern, Tabelle freigeben, ExitCode 0.

## Zufalls-Aktionen

| Wert | Aktion |
|------|--------|
| 0-3 | Neue Zeile anlegen (Muss-Spalten: Erstspalte, Chunk und Unique werden — falls vorhanden — mit Werten gefüllt; die Chunk-Spalte erhält einen Pool-Wert, die übrigen Zufallswerte) |
| 4 | Zufällige Zeile löschen |
| 5-20 | Zufälligen Zellwert einer zufälligen Zeile ändern (Systemspalten `SYS_*` ausgenommen; trifft die Änderung die Chunk-Spalte, erhält sie einen Pool-Wert — die Zeile wechselt den Chunk-Ordner) |
| 21 | Master-User setzen (`MasterMe()`) — nur in den ersten 2 Minuten, danach Idle |
| 22 | Komplettierung anstoßen (Master + Refresh-Zyklus; ein neuer Snapshot entsteht nur, wenn der letzte > 60 min alt ist) — nur in den ersten 2 Minuten, danach Idle |
| 23 | Table-Script erstellen (Syntax vorab per `ScriptPreCheck` geprüft) |
| 24-26 | Alle Daten laden (`LoadTableRows(false, -1)`) |
| 27-28 | Stress-Spalte anlegen (`STRESS_<user>_<nr>`); ab 25 Stress-Spalten wird die älteste vorher entfernt |
| 29 | Älteste Stress-Spalte löschen |
| 30 | Zelle mit kritischen Sonderzeichen füllen (Umbruch, Pipe, Anführungszeichen, Unicode, Tabs, leer, sehr lang) |
| 31 | Zeile duplizieren (alle Werte einer Zufallszeile; Unique-Spalten und die Chunk-Spalte erhalten neue Werte — die Chunk-Spalte einen Pool-Wert) |
| 32 | Caption und QuickInfo einer Stress-Spalte ändern |
| 33 | Sortierung einer Zufallsspalte lesen (`RowSortDefinition`, ohne Änderung) |
| 34 | Duplikat-Suche auf einer Zufallsspalte (`RowCollection.DuplicateGroups`, ohne Änderung) |
| 35 | Eigenes Stress-Script löschen |
| 36 | In-Memory-Konsistenz: doppelte Zeilen-Keys, leere Chunk-Ids (nur mit Chunk-Spalte; ohne Chunk-Spalte sind leere Chunk-Ids korrekt), leere Spalten-Keys (ohne Änderung); protokolliert auch die Zahl der bekannten Chunk-Ids |
| 37 | CSV-Export ausführen (Zeichen- und Zeilenzahl im Protokoll, ohne Änderung) |
| 38-39 | Chunk-Wechsel: CHUNK-Zelle einer Zufallszeile auf einen anderen Pool-Wert setzen — die Zeile wandert beim Speichern in einen anderen Chunk-Ordner (ohne Chunk-Spalte: Idle-Meldung) |
| 40 | Schreib-Stichprobe – Den ersten Schreibzugriff mit dem von `AutoCorrect` erwarteten Wert vergleichen. Bei gespeicherten Zellen muss die Historie wachsen. Ist `SaveRequired` bereits wieder aus, wird die Zelle nach einem Neustart nochmals geprüft. Bleiben alle Kandidaten unverändert, ist die Stichprobe neutral. |
| 41 | Unique-Verletzung versuchen – Zwei Zeilen desselben Chunks sollen denselben eindeutigen Wert erhalten. Bei einer Kollision muss die Tabelle den zweiten Wert ablehnen und den alten erhalten. Eine fremde Sperre zählt als neutraler Versuch. |
| 42-43 | Filter-Stichprobe: `CalculateFilteredRows` mit Istgleich auf den Wert einer Zufallszelle (mit Chunk-Filter, wenn eine Chunk-Spalte vorhanden ist); die Quellzeile muss im Ergebnis sein und kein Treffer darf den Filter verletzen |
| 44 | Zeilen-Schub: vier Zeilen anlegen und sofort wieder löschen — die Journal-Sätze entstehen, ohne dass die Zeilen je einen gespeicherten Datenstand erreichen |
| 45-46 | Komplette Zufallszeile zweimal lesen (Lesepfade mit kritischen Werten abrauchen; Zellen, die sich zwischen zwei Lesevorgängen ändern, sind ein FEHLER) |
| 47 | Tabelle neu laden: speichern, freigeben, `Table.Get` + `LoadTableRows` mitten im Lauf; Zeilen-/Spaltenzahlen dürfen sich durch fremde Änderungen verschieben; nach dem Speichern darf `SaveRequired` nicht aktiv bleiben; scheitert das Neuladen dauerhaft, läuft der Restlauf ohne Aktionen weiter (ENDE mit ExitCode 1) |
| 48 | Eigenes Stress-Script ausführen (`ExecuteScript`, produktiv, Fehler unterdrückt und als FEHLER protokolliert) |
| 49 | Speicher-Stand: Managed Memory (mit erzwungener Sammlung), Working Set, Zeilen-/Spalten-/Script-Zahl — Leak-Beobachtung über mehrere Läufe |

Laufzeit gesamt: **10 Minuten**.

Die Benutzer wählen aus `Alpha`, `Beta`, `Gamma`, `Delta`, `Epsilon` und `Zeta`. Sind Zielordner durch andere Benutzer gesperrt, stehen pro Sitzung zwei eigene Chunk-Werte bereit. So kommen neben Zugriffskonflikten auch erfolgreiche Schreibzugriffe und Wechsel vor. Aktion 30 prüft die Normalisierung von Sonderzeichen in Chunk-IDs (Kleinschreibung, maximal 12 Zeichen).

Alle neuen Werte tragen den Benutzernamen (`B<n>-Zeit-Zufall`); Zeilen-Ersteller und Zellen-Änderer setzt das System ohnehin auf den aktuellen Benutzer.

## Protokollformat

Jede Zeile: `Protokolldateiname|Uhrzeit|AKTION|Detail`

Aktionen: `DEBUGLOG` (erste Zeile: Pfad des Debug-Protokolls im Stress-Ordner), `START`, `MASTER`, `KOMPLETTIERUNG`, `ZELLE`, `NEUEZEILE`, `LÖSCHEN`, `SCRIPT`, `SCRIPT-WEG`, `SCRIPT-AUS` (Skript-Ausführung), `SPALTE-NEU`, `SPALTE-WEG`, `SPALTE-META`, `ZELLE-SPEZIAL`, `ZEILE-DUP`, `CHUNK-WECHSEL`, `SORTIERUNG`, `DUPLIKATE`, `PRÜFUNG`, `CSV`, `DATENLADEN`, `SPEICHERN`, `SCHREIB` (Schreib-Pipeline-Stichprobe), `UNIQUE-NEG` (Unique-Verweigerung), `FILTER` (Filter-Engine), `ZEILEN-SCHUB` (anlegen+löschen im Rutsch), `ZEILE-LESEN` (Zeilenspiegel), `NEU-LADEN` (Reload-Rundtrip), `SPEICHERSTAND` (Speicher-Telemetrie), `MELDUNG` (Develop ab Warning), `WIEDERHOLUNG` (erneute Zeilenanlage nach Abgleich oder Unique-Konflikt), `SCHLUSSDRITTEL` (Ladeaktionen, deren gemessene Dauer die verbleibende Zeit einschließlich 30 Sekunden Reserve übersteigt), `FRAGMENTE` (Datei-Zähler der Chunk-Ordner vor dem Ende, nur bei dateibasierten Tabellen — System-Ordner und Daten-Ordner je mit Datei-Zahl, darin ist die Chunk-Verteilung nachweisbar), `FEHLER`, `ENDE`, `WATCHDOG`.

`ZELLE` und `ZELLE-SPEZIAL` zeigen den übernommenen Wert und seine Länge. Bei einer Formatkorrektur steht die Eingabe separat daneben. Lange Werte werden für das Protokoll gekürzt.

`FEHLER`-Zeilen enthalten Aktion, Exception-Typ, Meldung und `Develop.DiagStack()` — genug Kontext zur Reparatur, aber bewusst keine kompletten Stacktraces oder Zellinhalte.

## Auswertung durch eine KI

- Zeilen mit `FEHLER` zuerst prüfen; dazu die umliegenden `SPEICHERN`/`ZELLE`/`NEUEZEILE`-Zeilen (Key + Spalte sind immer mitgeloggt).
- `SPEICHERN … FEHLER:` deutet auf Fragment-/Dateiprobleme hin; betroffene Zeilen-Keys stehen in den vorherigen Aktions-Zeilen.
- ExitCodes: `0` reguläres Ende, `1` Fehler beim Laden/Lauf, `2` falsche Argumente, Watchdog-Kill → Protokoll endet ohne `ENDE`; das Debug-Protokoll liegt trotzdem im Stress-Ordner.
- Der Test **verändert die Tabelle** — immer nur gegen Kopien laufen lassen.

## Projektstruktur

- `Program.cs` — Einstieg, Argumente, Watchdog-Start; Chunk-Modus per `--chunk` (Chunk-Spalte sicherstellen) oder `--nochunk` (FEHLER bei vorhandener Chunk-Spalte); ohne Schalter keine automatische Spalten-Erstellung; Formular-Modus per `--formula`; Stress-Ordner im Temp-Bereich
- `StressRunner.cs` — Timer, Zufalls-Aktionen, Speichern
- `FormulaStressRunner.cs` — Formular-Stresstest (.cfo/.bcr) mit denselben Mechaniken
- `FormulaAction.cs` — Enum der Formular-Aktionen
- `StressProtocol.cs` — Protokolldatei im Stress-Ordner, Develop-Umleitung, Watchdog-Anhang
- `Watchdog.cs` — eigener Prozess derselben exe
- `StressAction.cs` — Enum der Aktionen
- `Verify.cs` — prüft Verzeichnisse, Chunks und Historie, speichert den geprüften Stand und vergleicht ihn nach dem Neuladen
- `Run-Stress.ps1` — kopiert die Test-Tabelle in einen frischen Ordner im Temp-Bereich (Standard `%TEMP%\TableStress\Run-<Zeit>`, Ziel-Ordner optional überschreibbar) und startet 10 Instanzen (B0..B9) im Versatz
- `FragmentDump.ps1` — parst eine Fragment-Datei (.chk/.snp/.frg oder Legacy .tblc/.tbls/.tblf) und listet die Sätze
- `ProtokollAuswertung.ps1` — fasst Stress-Protokolle zusammen (FEHLER, Warnungen, Aktionen, FRAGMENTE)

## Prüf-Lauf (--verify)

```
TableStress --verify <pfad-zur-tabelle> [dump-datei]
```

Der Prüfer lädt ohne automatische Komplettierung und kontrolliert Kopfdatei, Ordner,
Dateinamen und EOF-Marker. Er gleicht die Zeilenschlüssel der aktuellen vollständigen
Chunk-Dateien mit dem geladenen Bestand ab. Für die Historie berücksichtigt er
auch die älteren Dateien, Snapshots und Journale. `CHUNK-VERTEILUNG` nennt die
Zeilen- und Dateizahl pro Chunk.

Erst nach erfolgreicher Prüfung speichert der Prüfer die Testkopie. Nach dem
Neuladen müssen Spalten, Zeilen, Zellwerte und Historie vollständig übereinstimmen.
Der Bericht `VERIFY-*.txt` liegt in `%TEMP%\TableStress`. Exitcode 0 bedeutet Erfolg,
1 meldet Fehler oder Warnungen, 2 ungültige Argumente und 3 einen Abbruch.


## Bereits abgeklärte Konventionen

Entscheidungen aus bisherigen Läufen — nicht neu diskutieren, sondern beachten:

- Die `_000`-Prüfung in den `StartWriter`-Routinen (BlueBasics/BlueTable) **muss bleiben**: Ein Zähler-Anhang macht den Namen unbrauchbar, weil die Aufräumarbeit den Zeitstempel aus den letzten 19 Zeichen des Namens liest. Namen mit `_000` führen bewusst zum Freeze mit klarer Ursache.
- Undo-Einträge für Zeilen **ohne Chunk-Wert liegen im Haupt-Daten-Chunk `_`**, nicht im Kopf: `ChunkId()` normiert den leeren Chunk-Wert zu `_`, und die SaveableFile-Verteilung nutzt genau diese IDs. Die Kopf-Snapshots/Journale halten nur die Nicht-Chunk-Bereiche. Prüfungen auf Undo-Historie müssen deshalb je Chunk-Ordner die Union **aller** Chunk-Dateien lesen (`.chk` neues Format, `.tblc` Legacy; der Ordner hält je Benutzer eine write-once Datei), nicht nur die neueste.
- TableStress prüft **beide Fragment-Layouts**: neues Format (`.snp`/`.frg`/`.chk`) und Legacy (`.tbls`/`.tblf`/`.tblc`) — je Datei erkannt, nicht je Tabelle.
- **Legacy-Chunks (.tblc) sind Sitzungs-Journale**: Der Bestand eines Chunk-Ordners ergibt sich aus der Union aller Dateien von der ältesten zur neuesten — niemals nur die neueste Datei lesen. Das neue Format (.chk) schreibt je Datei den vollständigen Chunk; die Reihenfolge endet dort ebenfalls auf dem neuesten Stand.
- **Verify speichert nur bei lesbarem Stand**: Eine Tabelle ohne geladene Spalten wird nicht gesichert — ein Save würde einen leeren Snapshot schreiben und den Inhalt auf der Platte überdecken.
- **Die Chunk-Spalte ist zugleich Unique-Spalte:** `UniqueValueDefinition.Repair()` nimmt sie per `ColumnsIncludingChunk` in jede Unique-Definition auf (Unique gilt je Chunk). Code, der Muss-Spalten füllt, muss die Chunk-Spalte deshalb **vor** den Unique-Spalten prüfen — sonst erhält sie Zufallswerte statt Pool-Werte (sichtbar an Einzel-Chunks wie `b0_174747`).
- **Gespeicherte Skript-Fehler blockieren absichtlich, bis ein Admin freigibt:** Ein Skript mit gespeichertem `FailedReason` läuft nicht und blockiert abhängige Aktionen (z. B. `NEUEZEILE` mit „Skripte nicht ausführbar"). Das ist gewollt — der Admin soll die Fehlerquelle sehen; erfolgreiche Läufe dürfen den Fehlerstand **nicht** zurücksetzen. Bei Protokoll-Zeilen wie `NEUEZEILE|Fehlgeschlagen: … Skripte nicht ausführbar` müssen der Test repariert werden und die Script zurückgesetzt werden.

## WICHTIG
Bereits abgeklärte Konventionen nur nach Anweisung ergänzen.
Niemals Rückfragen machen, der Stresstest und deine Auswertung laufen ohne Aufsicht.
Formate, die mit BTB enden (Fragment-Format), dürfen intern verändert werden. Diese Formate sind noch nicht aktiv.
Andere Formate dürfen nicht verändert werden. (TableFile)
Wiederhole den Stresstest, bis alles wie gewünscht funktioniert.

