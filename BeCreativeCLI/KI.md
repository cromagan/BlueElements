# BeCreativeCLI (bcr) — Hinweise für KI-Agenten

`bcr` ist eine Konsolen-App (steht in den Umgebungsvariablen, kein Pfad nötig).
Bei „BCR“, „ShellCommand bcr“ etc. ist IMMER diese Exe gemeint — direkt in der Shell ausführen.

## Was ist das?

Kommandozeilen-Werkzeug für BeCreative-Dateien. Tabellen (Datenbank-Formate
wie `.bdb`, `.tblh`, `.mbdb`) tragen das Präfix `table-`. Für Skripte,
Automatisierung und schnelle Änderungen ohne GUI.

## Wichtig

- Tabellenname ohne Pfad = aktuelles Arbeitsverzeichnis. Konsole also per workdir in den Tabellen-Ordner setzen.
- Exit-Codes: 0 = Erfolg, 1 = Fehler, 2 = Benutzungsfehler (`$LASTEXITCODE` prüfen).
- Daten auf stdout (CSV, UTF-8), Fehler auf stderr.
- Rechte-Modell der CLI: Die CLI ist kein regulärer Tabellen-Benutzer; erlaubte Aktionen stehen als CLI-Rechte (englische Texte) in den Tabellen-Eigenschaften (Tab 'CLI-Rechte') und werden direkt als String verglichen: `Create row` (table-addrow), `Delete row` (table-delrow), `Move rows` (table-cellset auf die Sortierindex-Spalte SYS_ROWSORTINDEX — verschiebt die Zeile), `Change all cell values` (table-cellset, table-replace, table-import — jede Spalte änderbar), `Change permitted cell values` (gleiche Befehle, aber nur Spalten, deren Spalten-Rechte die Kommandozeile wie einen Benutzer zulassen: Spalten-Recht `#CLI` für alle CLI-Prozesse — die CLI führt die Benutzergruppe `#CLI` — bzw. `#User: <CLI-Name>` wie `#User: CLI_cp33` für einen bestimmten CLI-Prozess), `Lock row` (table-lockrow --lock; auch table-cellset/table-addrow, wenn die Sperrspalte SYS_LOCKED auf gesperrt gesetzt wird), `Remove row lock` (table-lockrow --unlock; auch Zurücksetzen der Sperrspalte SYS_LOCKED auf ungesperrt), `Edit script` (table-script import), `Execute script` (table-script execute), `Add column` (table-addcolumn), `Delete column` (table-delcolumn), `Change column arrangement` (table-columnarrangement), `Edit table head` (table-head). Ohne das jeweilige Recht meldet der Befehl sofort einen Fehler. Ausnahme: `table-script export/compare/check/names` sind ohne CLI-Recht erlaubt (Skripte ansehen und fehlertesten); export meldet zusätzlich auf stdout, wenn das Recht `Edit script` für den Rückimport fehlt. Die CLI kann nie Tabellen-Administrator sein: TableAdmin-Einträge mit `#CLI`- bzw. `CLI-`-Bezug werden beim Setzen und Laden entfernt und für CLI-Prozesse zur Laufzeit ignoriert — Spalten-Freigaben gelten daher immer.
- Tabellen mit Kennwort: per `--password <kennwort>` mitgeben (gilt für alle table-Befehle, die die Tabelle laden). Ohne korrektes Kennwort sofortiger Fehler.
- Gib den Namen einer `.btb`-Tabelle mit oder ohne Endung an. Der Tabellenlader sucht den aktuellen `.btb`-Kopf. Eine historische Endung im Aufruf konvertiert keine Altdatei.
- Nicht beschreibbare Spalten: Spalten, die auf Werte einer anderen Tabelle verknüpft sind, und berechnete Spalten (`WirdGespeichert: nein`) lehnen Schreibversuche (`table-cellset`, `table-replace --column`, `table-addrow --set`) mit Fehler ab — in der GUI oder in der Quell-Tabelle ändern. `table-replace` ohne `--column` überspringt diese Spalten und nennt sie auf stderr.
- Spalten anlegen/löschen: `table-addcolumn` und `table-delcolumn` (nur mit den CLI-Rechten `Add column` bzw. `Delete column`); gültige Formate listet `table-columnformats`. Systemspalten sind geschützt.
- Skripte: `table-script <tabelle> <aktion> [<skript>]` mit aktion = import|export|compare|execute|check|names. Die Skript-Dateien liegen im Ordner der Tabelle und heißen `<tabelle>.<skript>.txt` (import liest sie, export schreibt sie — mit `--stdout` auf der Standardausgabe statt in die Datei, compare/names vergleichen). `script-syntax [filter]` listet die Syntax aller Skript-Befehle auf.
- Kapitel sind kein eigenes CLI-Konzept: Die Kapitelspalte enthält je Zeile den Text des Kapitels, zu dem die Zeile gehört, und ist mit `table-cellset` bearbeitbar wie jeder Zellwert (CLI-Recht `Change all cell values` oder Spalten-Freigabe via `Change permitted cell values` vorausgesetzt). Bei Aufgaben wie „Zeile(n) unter Kapitel X anlegen/einfügen“ gehört dazu BEIDES: Position unter der Kapitelzeile UND Kapitelspalte der neuen Zeilen mit dem Kapiteltext setzen (`table-addrow`, danach `table-cellset`). Eines allein ist unvollständig.
- Kapitel sind mehrstufig: Stufe 1\Stufe 2\Stufe 3
- Eine Zeile kann mehreren Kapiteln zugeordnet werden. Getrennt mit \r
- Zu einer `.btb`-Tabelle gehört der gleichnamige Datenordner. Die CLI kann ein geeignetes eigenes Journal fortführen.
- Datenüberprüfung: Geänderte Zeilen werden invalidiert und beim Freigeben der Tabelle geprüft — vor dem Entladen, ohne Neuladen. Row-Skripte laufen dabei; Meldungen erscheinen über das normale Meldungswesen auf stderr.
- Mehrdeutige Aufträge (z. B. „unter Kapitel X“ = nur Position oder auch Kapitelwert setzen?) niemals raten — vor der Ausführung kurz nachfragen. Betroffene Spalten/Werte explizit nennen lassen, wenn der Auftrag sie nicht nennt.

## Struktur erkunden — NUR table-info verwenden (kein export, kein help nötig)

`bcr table-info <tabelle>` kennt alle Anzeige-Modi:

| Befehl | Liefert |
|---|---|
| `bcr table-info <tabelle>` | Übersicht: Name, Typ, Datei, Zeilen-/Spaltenzahl |
| `bcr table-info <tabelle> --columnnames` | Alle Spaltennamen mit Beschriftung; Funktion markiert: `Erstspalte`, `Chunkspalte`, `Kapitelspalte` |
| `bcr table-info <tabelle> --rowkeys` | Nur die Zeilen-Keys |
| `bcr table-info <tabelle> --rows [--max <n>]` | Alle Zeilen: Key + FirstValue (Wert der Erstspalte) |
| `bcr table-info <tabelle> --firstvalues [--max <n>]` | Nur die Erstwerte |
| `bcr table-info <tabelle> --column <spalte>` | Spaltenmetadaten: KeyName, Bezeichnung, Mehrzeilig, ErsteSpalte, Schluesselspalte, Kapitelspalte, WirdGespeichert, AdminInfo, QuickInfo |
| `bcr table-info <tabelle> --rowvalues` + Zeilenadressierung `[--max <n>] [--columns <spalten>] [--withrowkey]` | Tab-getrennte Werte der adressierten Zeilen, mit Spaltennamen-Kopfzeile; `--columns` wählt Komma-getrennt eigene Spalten in der angegebenen Reihenfolge (auch Systemspalten), statt aller Spalten; `--withrowkey` stellt den Zeilen-Key als erste Spalte voran (Spaltenname `SYS_ROWKEY`) |

Wichtige Stolperfalle:
- **FirstValue = Wert der Erstspalte (Primärschlüssel), NICHT die erste Spalte eines CSV-Exports** — der Export nutzt die Speicherreihenfolge und lässt Spalten mit `WirdGespeichert: nein` weg.
- Die Systemspalte `SYS_ROWSORTINDEX` hält die Sortiernummern der Zeilen lückenlos: Werte werden beim Anlegen neuer Zeilen aufgefüllt und beim Setzen verschoben. Sie ist eine ganz normale Spalte (in `--columnnames` sichtbar, per `--column` abfragbar, mit im Export) und existiert nur, wenn sie angelegt wurde. Ändern ihres Werts braucht das CLI-Recht `Move rows`; sie sortiert die Ansicht NICHT automatisch.
- Zeilen-Keys sind Zeitstempel-artige Longs, sie ändern sich nie — nach einmaligem Ermitteln wiederverwendbar.

## Rechte, Pfade und JSON-Änderungen

Alle vier Befehle verwenden den Tabellenlader von BCR und akzeptieren `--password <kennwort>`. Die Beispiele verwenden eine frei gewählte Lagertabelle. Tabellen, Spalten und Skripte richten sich nach dem jeweils geöffneten Bestand.

### Freigaben abfragen

`bcr table-cli-rights Lager.btb list` gibt die eingetragenen Rechte mit `|` getrennt aus. Ohne Aktion gilt ebenfalls `list`. Mit `bcr table-cli-rights Lager.btb check "Create row" "Change permitted cell values"` prüfst du, ob **beide** Rechte gesetzt sind. Fehlende Rechte ergeben Exit 1, unbekannte Namen Exit 2. `bcr help table-cli-rights` zeigt alle gültigen Namen. Freigaben vergibst du in BeCreative unter **Tabelleneigenschaften → CLI-Rechte**. Beim Schreiben gelten zusätzlich die jeweiligen Spaltenfreigaben und Zeilensperren.

### Änderungen als JSON vorbereiten

`bcr table-batch <tabelle> <datei.json|-> [--allow-add] [--script <name> ...] [--apply]` liest eine UTF-8-Datei oder mit `-` die umgeleitete Standardeingabe. Beispiel für `preise.json` mit einer bestehenden Zeile und einer neuen Zeile

```json
[
  { "SYS_ROWKEY": "638009530362930000", "PREIS": "12,50" },
  { "ARTIKEL": "A620", "NAME": "Schraube", "PREIS": "0,25" }
]
```

- Alle Werte einschließlich der Schlüssel sind Texte. `""` leert eine Zelle. Nicht genannte Spalten behalten ihren Wert. Unbekannte oder doppelte Zeilenschlüssel, doppelte Spalten, Systemspalten als Ziel, gesperrte Zellen und fehlende Rechte brechen die Vorprüfung ab.
- Nur mit `--allow-add` und `Create row` werden Einträge **ohne** `SYS_ROWKEY` neu angelegt. Erstspalte, Chunk-Spalte und alle Spalten eindeutiger Schlüssel müssen enthalten sein. Ein unbekannter oder leerer Schlüssel legt nie eine Zeile an.
- BCR prüft eindeutige Schlüssel auch nach den einzelnen Schreibschritten. Bei bestehenden Zeilen gilt die Reihenfolge der Felder im JSON. Falls eine Zwischenkombination schon vergeben ist, ändere die Reihenfolge. Bei neuen Zeilen setzt die Tabelle zuerst ihre Anfangswerte und dabei den Datenbereich zuletzt.
- Für Zellen gelten `Change all cell values` oder `Change permitted cell values` mit passender Spaltenfreigabe. Für jedes zusätzliche Zeilenskript `--script` wiederholen. Die Skripte benötigen `Execute script` und laufen in der angegebenen Reihenfolge nur für neue oder geänderte Zeilen. Die automatischen Tabellenregeln gelten weiterhin.

```powershell
bcr table-batch Lager.btb preise.json --allow-add --script "Preis berechnen"
bcr table-batch Lager.btb preise.json --allow-add --script "Preis berechnen" --apply
```

Ohne `--apply` zeigt BCR eine Vorschau. Dabei werden keine Zeilen angelegt und keine Zeilenskripte ausgeführt. Die Übernahme schreibt fortlaufend ins Journal. Bei einem Laufzeitfehler können frühere Änderungen bereits wirksam sein. Für eine getrennte Ausgabe zuerst `bcr table-saveas Lager.btb LagerNeu.btb` aufrufen und nach Erfolg die Kopie als Ziel für `table-batch` verwenden.

### Verweise prüfen und umstellen

`bcr table-paths Lager.btb` sucht absolute Pfade in Tabellenfeldern, Spalten, Skripten und gespeicherten Zellen. Die Textsuche liefert Hinweise. Umstellen lassen sich die Verzeichnisse für Dateien und Symbole sowie die Standardformulardatei mit `Edit table head` und Tabellenverknüpfungen mit `Edit column head`. `--links-only` beschränkt den Befehl auf Tabellenverknüpfungen.

```powershell
bcr table-paths Lager.btb --links-only --from "D:\Daten alt" --to D:\Daten
bcr table-paths Lager.btb --links-only --from "D:\Daten alt" --to D:\Daten --apply
```

Quelle und Ziel sind absolute Pfade im Format des Betriebssystems. Möglich sind einzelne Dateien oder Verzeichnisse mitsamt Unterverzeichnissen. Die Ziele müssen bereits existieren. BCR verschiebt keine Dateien. Skripttexte und Zellinhalte bleiben beim Umstellen unverändert.

### Skriptfehler erneut prüfen

`bcr table-recheck Lager.btb "Preis berechnen"` zeigt eine gespeicherte Fehlermeldung und prüft den aktuellen Quelltext auf einer Kopie. Exit 0 bestätigt die aktuelle Prüfung. Eine gespeicherte Sperre bleibt bestehen. Mit `refresh` wird die Fehlermarkierung nach erfolgreicher Prüfung entfernt. Mit `stdin` lässt sich geprüfter UTF-8-Text aus der Standardeingabe übernehmen. Beide Aktionen erfordern `Edit script`. Für die Ausführung dient `table-script <tabelle> execute <skript>` mit `Execute script` und bei Zeilenskripten einer Zeilenadressierung.

## Kurzbefehle (Tabellen)

- `bcr table-addrow <tabelle> [--set <spalte>=<wert>]` — Zeile anlegen (CLI-Recht `Create row`); `--set` ist wiederholbar, setzt Spalten direkt beim Anlegen (auch die Erstspalte) und dient zugleich als Anlege-Filter (speichert); die `--set`-Spalten brauchen zusätzlich das Zellwerte-Recht (`Change all cell values` oder `Change permitted cell values` mit Spalten-Freigabe, Systemspalten je eigenem Recht wie bei `table-cellset`)
- `bcr table-cellget <tabelle> --column <c> [--decode]` + Zeilenadressierung — Zelle lesen (Zeile muss eindeutig adressiert sein); `--decode` gibt echte Umlaute statt `&#228;`-Entities aus
- `bcr table-rowget <tabelle>` + Zeilenadressierung `[--columns <a,b,c>]` — ganze Zeile lesbar: je Spalte eine Zeile `SPALTENNAME: Wert` (dekodiert, mehrzeilige Zellen mit echten Zeilenumbrüchen); Adressierung muss genau eine Zeile liefern; ohne `--columns` alle gespeicherten Spalten ohne Systemspalten, mit `--columns` Komma-getrennt eigene Auswahl in der angegebenen Reihenfolge (auch Systemspalten)
- `bcr table-cellset <tabelle> --set <spalte>=<wert> [--set <spalte>=<wert> ...]` + Zeilenadressierung — setzen (speichert); `--set` ist wiederholbar und ändert auch eine oder mehrere Spalten in einem Aufruf: `--set BEISPIEL=Wert` oder `--set KATEGORIE=Regeln --set ANLEITUNG="Text"`; `--dry-run` zeigt nur die betroffenen Zeilen-Keys und Spalten; mit SYS_ROWSORTINDEX als Zielspalte wird die Sortiernummer gesetzt und Nachbarzeilen werden lückenlos verschoben (CLI-Recht `Move rows`)
- `bcr table-import <tabelle> <datei> [--sep <t>] [--noheader] [--unescape] [--dry-run]` — CSV importieren und bestehende Zeilen überschreiben (alles-oder-nichts, speichert einmal): erste CSV-Spalte ist IMMER der Zeilen-Key; mit Kopfzeile muss sie `SYS_ROWKEY` heißen (Gegenstück: `table-export --withrowkey`); die Kopfzeile enthält die übrigen Spaltennamen (wie table-export), leere Zelle = Spalte leeren; unbekannte/doppelte/Systemspalten (außer der Key-Position), nicht beschreibbare Spalten, nicht gefundene Zeilen-Keys, doppelte Keys in der CSV und abgeschlossene Zellen (SYS_LOCKED) brechen VORAB ab — nichts wird geändert (Exit 1); `--noheader` ordnet positionsgleich zu: erste Spalte Key, dann Speicherreihenfolge ohne Systemspalten; `--unescape` ist das Gegenstück zu `table-export --escape` (Literal `\n` → Zeilenumbruch, `\\` → `\`); `--dry-run` prüft alles und listet die betroffenen Zeilen-Keys, ohne zu speichern; stdout je Zeile `Zeile <key> übernommen (n Zelle(n))`; CLI-Rechte `Change all cell values` oder `Change permitted cell values` (nur per Spalten-Recht `#CLI` freigegebene Spalten); Beispiel: `bcr table-export Karten.tblh --withrowkey --no-system-columns > x.csv`, dann `bcr table-import Karten.tblh x.csv`
- `bcr table-replace <tabelle> --find <text> --replace <ersatz> [--column <c>] [+ Zeilenadressierung]` — Suchen & Ersetzen über Zellen, entity-bewusst (Suche auf dekodiertem Text: 'gewürfelten' trifft auch gew&#252;rfelten); `--dry-run` zeigt Fundstellen ohne zu ändern (speichert)
- `bcr table-delrow <tabelle>` + Zeilenadressierung — Zeilen löschen (speichert); `--dry-run` zeigt nur die Keys
- `bcr table-lockrow <tabelle> --lock | --unlock` + Zeilenadressierung — Zeilen über die Systemspalte SYS_LOCKED sperren bzw. entsperren (speichert); genau einer der Schalter `--lock`/`--unlock` ist Pflicht; `--lock` braucht das CLI-Recht `Lock row`, `--unlock` `Remove row lock`; Zeilen im Zielzustand werden übersprungen; `--dry-run` zeigt nur die betroffenen Keys; fehlt die Sperrspalte SYS_LOCKED, bricht der Befehl ab; Beispiel: `bcr table-lockrow Karten.tblh --rowkey 1728364829 --lock`
- `bcr table-renumber <tabelle> --column <nummernspalte> --sortcolumn <sortierspalte> [--start <n>] [--step <n>] [+ Zeilenadressierung] [--dry-run]` — fortlaufende Nummern aufsteigend zur Sortier-Spalte neu vergeben (speichert); Zwei-Phasen-Vergabe (Temp-Nummern → Endnummern) vermeidet Kollisionen bei Unique-Constraints; Werte werden numerisch verglichen, wenn beide Seiten Zahlen sind, sonst alphabetisch; meldet je Zeile `key: alt → neu`; CLI-Rechte wie table-cellset (`Change all cell values` oder `Change permitted cell values`, für SYS_ROWSORTINDEX `Move rows`)
- `bcr table-count <tabelle> --value <w> [--column <c>] [+ Zeilenadressierung] [--decode]` — Anzahl der Trefferzeilen auf stdout (dekorierter Text, ohne Zeilenliste): `N Trefferzeile(n) enthalten '<w>' in Spalte <c>|über alle Spalten (F Fundstelle(n), D Zeilen durchsucht)`; gezählt werden Zeilen, nicht Fundstellen — mehrere Treffer in einer Zeile zählen einmal; Suche wie table-search auf dekodiertem Text, Groß-/Kleinschreibung egal; die Zeilenadressierung begrenzt die durchsuchten Zeilen; bei 0 Treffern `0` auf stdout mit Exit 0 (gültiges Ergebnis, kein Fehler); kein CLI-Recht nötig
- `bcr table-search <tabelle> --value <w> [--column <c>] [--filtercolumn <spalte> --filtervalue <wert> [--filtertype <typ>]] [--max <n>] [--context <zeichen>] [--contextcolumn <spalte>] [--rowkeys-only] [--decode]` — Suche auf dekodiertem Text (Umlaut-Entities werden mitgefunden, Groß-/Kleinschreibung egal); Ausgabe pro Treffer: `Spalte <c> Zeile <key>: <treffer>` — zeichenbasierter Kontext (Standard 40 Zeichen je Seite, reißt nicht mitten im Wort ab); Key direkt als `--rowkey` verwendbar; `--filtercolumn` mit `--filtervalue` (optional `--filtertype`) durchsucht nur die getroffenen Zeilen — „Zeilen der Kategorie X mit Token Y" ist dann `--filtercolumn KATEGORIE --filtervalue X --value Y` (zweiter Filter ohne Kontextspalten-Schneiderei); `--column` wählt demgegenüber nur die zu durchsuchende Spalte; `--contextcolumn <spalte>` blendet je Treffer den Wert dieser Spalte derselben Zeile ein (`Spalte <c> Zeile <key> [<spalte>=<wert>]: <treffer>`) — Titel sind mehrfach vergeben, so bleibt der Treffer der Ziel-Kategorie zuordenbar; `--rowkeys-only` gibt nur die Zeilen-Keys der Treffer aus (einer je Zeile) — direkt gegen die Key-Liste einer Ziel-Kategorie schneidbar; beide Optionen nicht kombinierbar; `--decode` dekodiert Zelltext und Kontextspalte vollständig vor der Suche und in der Ausgabe (echte Umlaute statt Entities, wie `table-export --decode`)
- `bcr table-columncontent <tabelle> --column <c> [--max <n>]` — alle Werte einer Spalte
- `bcr table-export <tabelle> [--sep <trennzeichen>] [--no-system-columns] [--withrowkey] [--columns <spalten>] [--decode] [--escape] [+ Zeilenadressierung]` — CSV auf stdout, immer mit Kopfzeile; `--withrowkey` stellt den Zeilen-Key als erste CSV-Spalte (SYS_ROWKEY); `--columns <spalten>` wählt Komma-getrennte Spalten in der angegebenen Reihenfolge (kompakte Analysedumps, auch Systemspalten; Doppel-Nennungen bleiben erhalten; unbekannte oder leere Namen = Fehler Exit 1); `--no-system-columns` entfernt Systemspalten — auch aus einer `--columns`-Auswahl (z. B. `--columns SYS_ROWKEY,TITEL --no-system-columns`); ist `SYS_ROWKEY` zusätzlich in `--columns` genannt und `--withrowkey` gesetzt, wird sie aus der Auswahl entfernt, damit der Key nicht doppelt erscheint; `--decode` gibt echte Umlaute statt Entities aus (gut für Diffs/Reviews, nicht für Rückverarbeitung); mehrzeilige Zellen werden standardmäßig RFC-4180-konform gequotet (Anführungszeichen, CRLF); `--escape` hält den Output zeilenstabil: echte Zeilenumbrüche in Zellen werden als Literal `\n` ausgegeben, Backslashes dazu verdoppelt (`\` → `\\`, damit `\n` eindeutig rückführbar bleibt) — ideal für Verarbeitung Zeile für Zeile in Shell-Schleifen; Zellen mit Trennzeichen/Quotes bleiben auch dann gequotet, aber einzeilig; das Gegenstück `--unescape` steckt im Import (`table-import --unescape`); Zeilenadressierung begrenzt die Auswahl
- `bcr table-head <tabelle> tags <tags mit | getrennt>` — Tags des Tabellenkopfs setzen (leerer Wert entfernt alle; speichert). NUR mit dem CLI-Recht `Edit table head`.
- `bcr table-addcolumn <tabelle> <spaltenname> [--caption <text>] [--format <formatkey>] [--quickinfo <text>]` — Spalte anlegen (NUR mit dem CLI-Recht `Add column`; Standardformat TextOneLine; speichert)
- `bcr table-delcolumn <tabelle> <spaltenname>` — Spalte löschen (NUR mit dem CLI-Recht `Delete column`; Systemspalten sind geschützt; speichert)
- `bcr table-columnarrangement <tabelle> [<ansicht> [<spalten, mit | getrennt>]]` — Ansichten lesen oder setzen. Lesen (kein CLI-Recht nötig): ohne `<ansicht>` alle Ansichten als `Nr<TAB>Name<TAB>spalte1|spalte2|...` auflisten; mit `<ansicht>` nur die Spaltenliste dieser Ansicht als `spalte1|spalte2|...` ausgeben — direkt als `<spalten>`-Argument wiederverwendbar. Setzen (NUR mit dem CLI-Recht `Change column arrangement`; speichert): mit `<spalten>` die Spalten einer bestehenden Spaltenanordnung setzen, Reihenfolge = Reihenfolge der Angabe; nicht genannte Spalten werden ausgeblendet. `<ansicht>` = Nummer (ab 1, beim Lesen auch 0) oder Name; Ansicht 0 (alle Spalten) ist unveränderlich, neue Ansichten sind per CLI nicht möglich; Doppel-Eintragungen werden abgelehnt, Systemspalten sind erlaubt (Bestandsansichten enthalten sie häufig, z. B. SYS_ROWSORTINDEX)
- `bcr table-script <tabelle> execute <skript> [--rowkey <key> | --filtercolumn <spalte> --filtervalue <wert> [--filtertype <typ>]] [--debugoutput]` — Tabellen-Skript ausführen (NUR mit dem CLI-Recht `Execute script`; Zeilen-Skripte brauchen eine Zeilenadressierung: `--rowkey` für den Einzellauf oder `--filtercolumn`/`--filtervalue` für den Batch — das Skript läuft dann je getroffener Zeile, Fehler werden gemeldet und die folgenden Zeilen laufen weiter; Exit 1 nur, wenn kein Lauf erfolgreich war, gespeichert wird einmal am Ende, wenn mindestens ein Lauf erfolgreich war; Tabellen-Skripte lehnen Zeilenadressierung als Benutzungsfehler ab). Mit `--debugoutput` erscheinen die `DebugPrint(...)`-Ausgaben des Skripts live als `DebugPrint: <text>` auf stdout — nützlich zur Fehlersuche in Skripten
- `bcr table-script <tabelle> import <skript>` — Inhalt der Datei `<tabelle>.<skript>.txt` aus dem Tabellen-Ordner in das Skript übernehmen (NUR mit dem CLI-Recht `Edit script`; legt das Skript an, falls neu; bei Syntax-Fehlern nichts ändernd)
- `bcr table-script <tabelle> export <skript> [--stdout]` — Skripttext in die Datei `<tabelle>.<skript>.txt` schreiben; mit `--stdout` erscheint der Text auf der Standardausgabe statt in einer Datei (keine .txt-Reste im Tabellen-Ordner, auch für nicht dateibasierte Tabellen; Umleitung `> datei.txt` nach Bedarf; ohne CLI-Recht erlaubt; die Datei-Variante meldet auf stdout, wenn `Edit script` für den Rückimport fehlt)
- `bcr table-script <tabelle> compare <skript>` — Datei und Skript vergleichen; meldet `Identisch`/`Nicht identisch`, Exit-Code 1 bei Abweichung (ohne CLI-Recht erlaubt)
- `bcr table-script <tabelle> check <skript>` — Fehlerprüfung des Skripts in der Tabelle; Exit-Code 1 bei Fehlern (ohne CLI-Recht erlaubt)
- `bcr table-script <tabelle> names` — alle Skripte mit Compare-Ergebnis auflisten (ohne CLI-Recht erlaubt)
- `bcr script-syntax [filter]` — Syntax aller Skript-Befehle auflisten, optional gefiltert
- `bcr table-rowerrors <tabelle>` + Zeilenadressierung — Datenüberprüfung adressierter Zeilen per prepare_formula-Skript; Exit-Code 1 bei Fehlern oder Skriptversagen; Standard: nur Zeilen mit Meldungen ausgeben (fehlerhafte Spalten samt Fehlermeldung); mit `--allrows` zusätzlich fehlerfreie Zeilen (`Fehlerfrei`), mit `--nodetails` ohne die Spalten-Meldungen (nur die betroffenen Zeilen-Keys); Exit-Code bleibt gleich; jeder Fehlerfund wird vor der Meldung per kompletter Datenüberprüfung bestätigt
- `bcr table-saveas <tabelle> <zieldatei.btb>` speichert eine vollständige Kopie unter einem neuen Tabellennamen. Die Zieldatei und der gleichnamige Datenordner müssen neu sein. Beispiel mit `bcr table-saveas Lager.btb LagerNeu.btb`.
- `bcr table-columnformats` — alle Spaltenformate auflisten, die `table-addcolumn --format` akzeptiert (je Zeile der Format-Key, mit Quickinfo nach einem Doppelpunkt)

Zeilenadressierung: `--rowkey <key>` ODER `--filtercolumn <c> --filtervalue <w>` (optional `--filtertype equals|exact|contains|startswith`). Der Zeilen-Key ist numerisch (Zeitstempel-artiger Long) und gehört in `--rowkey` — nicht als Positionsargument oder als `KEY=Wert` — Beispiele: `bcr help table-info`.

## Fragment-Tabellen bearbeiten (.btb)

Die Bearbeitungsbefehle nutzen die Journalverwaltung der Tabelle.

- Das System erkennt selbst, ob eine geeignete Fragment-Datei fortgeführt werden kann: Die letzte sauber geschlossene Fragment-Datei des eigenen Benutzers (jünger als 5 Minuten, endend mit `- EOF`) wird wiederaufgenommen: Der Writer wird direkt im Append-Modus auf diese Datei geöffnet und die neuen Änderungen werden angehängt. Damit bleiben alle Änderungen einer Aufgabenkette in EINER Fragment-Datei gebündelt.
- Gibt es keine geeignete Fragment-Datei (zu alt, kein EOF, fremder Benutzer), legt der Befehl beim ersten Schreiben selbst eine neue Fragment-Datei an.
- `--dry-run` öffnet den Fragment-Writer nicht und lässt die Dateien unangetastet; wird ein Befehl nach der Fortführung abgebrochen, erhält die Datei lediglich einen frischen `- EOF`-Marker.
- Auch bei Fragment-Tabellen gilt: Die CLI-Rechte der Tabelle werden als String verglichen und erzwingen dieselben Grenzen wie bei normalen Tabellen.

## Standard-Rezept für Aufgaben

1. `table-info <tabelle>` — gibt es die Tabelle, wie groß?
2. `table-info <tabelle> --columnnames` — welche Spalten, wo ist die Erstspalte?
3. `table-search <tabelle> --value <gesuchter Wert>` oder `table-info <tabelle> --rows` — Zeile(n) + Key(s) ermitteln; bei mehrfach vergebenen Titeln mit `--contextcolumn <spalte>` (z. B. KATEGORIE) arbeiten, mit `--rowkeys-only` gegen die Key-Liste der Ziel-Kategorie schneiden oder die Suche direkt eingrenzen: `--filtercolumn KATEGORIE --filtervalue X`
4. `table-rowget <tabelle> --rowkey <key>` — Ist-Zustand der Zeile lesbar prüfen (dekodiert, je Spalte eine Zeile); tab-getrennt mit `table-info <tabelle> --rowvalues --rowkey <key>` oder spaltensparend mit `--columns <a,b,c>`
5. Ändern: `table-cellset` (mehrere Spalten mit `--set`) / `table-addrow` (mit `--set`) / `table-replace` / `table-delrow` / `table-import` (Zellen aus CSV überschreiben, Zeilen-Keys Pflicht) — bei Unsicherheit vorher mit `--dry-run` prüfen; bei `.btb` (Fragment-Tabelle) wird eine geeignete Fragment-Datei automatisch fortgeführt bzw. neu angelegt
6. Schritte 3–4 zur Kontrolle wiederholen, `$LASTEXITCODE` prüfen

## Linux-Build (Ubuntu)

Die CLI ist plattformneutral (`net10.0`): Standard-Build = self-contained win-x64 (Windows), Linux-Build = framework-dependent linux-x64.

- Build (Windows-Rechner): `dotnet publish BeCreativeCLI\BeCreativeCLI.csproj -r linux-x64`
- Ergebnis: `BeCreativeCLI\bin\Release\net10.0\linux-x64\publish\` — kompletter Ordner nach Ubuntu kopieren, `chmod +x bcr`, dann `./bcr <befehl>`
- Voraussetzung auf Ubuntu: .NET-10-Runtime (z. B. `sudo apt install dotnet-runtime-10.0` oder das Microsoft-Paketfeed)
- Die Tabelle per workdir in ihren Ordner setzen (wie unter Windows); Fragment-Dateien tragen den Linux-Benutzernamen (`CLI_<user>`)
- Einschränkungen unter Linux: der Skriptbefehl `SaveImage` (wie alle Bild-Skriptbefehle) und GDI-Zeichnen laufen nur unter Windows — die CLI selbst ruft sie nie auf; unter Linux würfen sie eine Plattform-Ausnahme, falls ein Skript sie doch verwendet
- Architektur: BlueBasics/BlueScript/BlueTable sind plattformneutral (`net10.0` + System.Drawing.Common, kein WinForms); GDI-Typen (QuickImage, Bitmap …) kompilieren überall und laufen nur unter Windows — die GUI-Projekte (BlueControls, BeCreative, BluePaint) bleiben `net10.0-windows`; Windows-Spezifisches (Clipboard, Screen, Message-Pump, Idle-Erkennung) ist per `OperatingSystem.IsWindows()` abgesichert bzw. liegt in BlueControls
