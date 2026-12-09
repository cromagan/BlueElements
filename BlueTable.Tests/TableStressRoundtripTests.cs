// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.IO;
using BlueScript.ScriptVariables;
using BlueTable.ColumnFormats;

namespace BlueTable.Tests;

/// <summary>
/// Stresstest: Eine Chunk-Tabelle im Temp-Ordner wird über mehrere Runden mit
/// zufälligen, aber protokollierten Mutationen bearbeitet (Zellen, Zeilen anlegen/
/// löschen, Stress-Spalten anlegen/löschen, Skripte anlegen/ändern/löschen, Kopf-Werte,
/// Kopf-Variable, Sortier-Definition, Ansicht). Nach jeder Runde wird gespeichert,
/// die Tabelle verworfen, neu geladen und der komplette erwartete Stand geprüft.
/// Der Zufall läuft mit festem Seed, jeder Lauf ist damit reproduzierbar.
/// </summary>
[TestClass]
public class TableStressRoundtripTests {

    #region Methods

    /// <summary>
    /// Der Stress-Ablauf: anlegen, sechs Runden mit je 24 Mutationen, nach jeder
    /// Runde Speichern-Verwerfen-Laden-Prüfen, Abschluss mit Doppel-Laden.
    /// </summary>
    [TestMethod]
    public void Stress_Mutationen_Und_Integritaet() {
        var dir = TestDirs.NewLayoutFolder("Table_Stress");
        var mainFile = Path.Combine(dir, "st" + TestSetup.RunId + ".btb");
        List<string> problems = [];

        var opr = Table.Create(mainFile, null);

        if (opr.IsFailed) {
            Assert.Fail("Anlegen fehlgeschlagen: " + opr.FailedReason + "\r\nOrdner behalten: " + dir);
            return;
        }

        var zustand = new StressZustand();

        // Jeder Lauf prüft mit anderen Werten: Der Seed ist pro Lauf neu; über die
        // Umgebungsvariable RTTEST_SEED lässt sich ein Lauf reproduzieren.
        var seedText = Environment.GetEnvironmentVariable("RTTEST_SEED");
        var seed = int.TryParse(seedText, out var vorgabe) ? vorgabe : (int)(DateTime.UtcNow.Ticks % int.MaxValue);
        zustand.Seed = seed;
        var seedKennung = "Seed=" + seed.ToString1() + " — ";
        Console.Out.WriteLine("Stress-Test " + seedKennung);

        List<string> ladefehler = [];
        var tbl = TableAccess.LoadExisting(mainFile, ladefehler);
        problems.AddRange(ladefehler);

        if (tbl is null) {
            Assert.Fail("Tabelle nach dem Anlegen nicht benutzbar: " + Join(problems) + "\r\nOrdner behalten: " + dir);
            return;
        }

        var aufbauFehler = BasisAufbau(tbl, zustand, problems);

        if (aufbauFehler is { Length: > 0 } || problems.Count > 0) {
            tbl.Dispose();
            Assert.Fail("Aufbau: " + (aufbauFehler is { Length: > 0 } ? aufbauFehler + "; " : string.Empty) + Join(problems) + "\r\nOrdner behalten: " + dir);
            return;
        }

        var random = new Random(seed);

        for (var runde = 1; runde <= 6; runde++) {
            for (var aktion = 0; aktion < 24; aktion++) {
                ZufallsAktion(tbl, zustand, random, runde, problems);
            }

            if (problems.Count > 0) {
                tbl.Dispose();
                Assert.Fail(seedKennung + "Runde " + runde.ToString1() + " / Aktionen: " + Join(problems) + "\r\nOrdner behalten: " + dir);
                return;
            }

            RowCollection.InvalidatedRowsManager.DoAllInvalidatedRows(null, true, null);

            var saveFehler = TableAccess.SaveAndWait(tbl);
            tbl.Dispose();

            if (saveFehler is { Length: > 0 }) {
                Assert.Fail(seedKennung + "Runde " + runde.ToString1() + " / Speichern: " + saveFehler + "\r\nOrdner behalten: " + dir);
                return;
            }

            problems.AddRange(ladefehler);
            ladefehler.Clear();
            var neu = TableAccess.LoadExisting(mainFile, ladefehler);
            problems.AddRange(ladefehler);

            if (neu is null) {
                Assert.Fail(seedKennung + "Runde " + runde.ToString1() + " / Laden fehlgeschlagen: " + Join(problems) + "\r\nOrdner behalten: " + dir);
                return;
            }

            zustand.Pruefen(neu, "Runde " + runde.ToString1(), problems);

            if (problems.Count > 0) {
                neu.Dispose();
                Assert.Fail(seedKennung + "Runde " + runde.ToString1() + " / Integrität: " + Join(problems) + "\r\nOrdner behalten: " + dir);
                return;
            }

            tbl = neu;
        }

        // Abschluss: Doppel-Laden muss den identischen Stand liefern.
        var snapshotA = ZustandsSnapshot(tbl, problems);
        tbl.Dispose();

        ladefehler.Clear();
        var tblB = TableAccess.LoadExisting(mainFile, ladefehler);
        problems.AddRange(ladefehler);

        if (tblB is null) {
            Assert.Fail("Abschluss-Laden fehlgeschlagen: " + Join(problems) + "\r\nOrdner behalten: " + dir);
            return;
        }

        var snapshotB = ZustandsSnapshot(tblB, problems);
        tblB.Dispose();

        foreach (var pair in snapshotA) {
            if (!snapshotB.TryGetValue(pair.Key, out var wert) || !string.Equals(wert, pair.Value, StringComparison.Ordinal)) {
                problems.Add("Abschluss-Stabilität: " + pair.Key + ": '" + wert + "', erwartet '" + pair.Value + "'");
            }
        }

        foreach (var key in snapshotB.Keys) {
            if (!snapshotA.ContainsKey(key)) { problems.Add("Abschluss-Stabilität: unerwartetes Feld: " + key); }
        }

        if (problems.Count > 0) {
            Assert.Fail(seedKennung + "Stress-Test abweichend:\r\n  - " + string.Join("\r\n  - ", problems) + "\r\nOrdner behalten: " + dir);
            return;
        }

        if (!TestDirs.KeepRequested()) { TestDirs.TryDeleteFolder(dir); }
    }

    #endregion

    #region private Methoden

    /// <summary>
    /// Legt Basis-Spalten, Chunk-Spalte, Zeilen, Skript, Variable und Ansicht an.
    /// </summary>
    private static string BasisAufbau(Table tbl, StressZustand zustand, List<string> problems) {
        var format = FormatOf("TextOneLine");

        if (format is null) { return "Format 'TextOneLine' nicht gefunden."; }

        if (tbl.Column.Add("name", "Name", format, string.Empty) is null ||
            tbl.Column.Add("menge", "Menge", format, string.Empty) is null ||
            tbl.Column.Add("notiz", "Notiz", format, string.Empty) is null) {
            return "Basis-Spalten konnten nicht angelegt werden.";
        }

        if (tbl.Column.Add("chunk", "Chunk", format, string.Empty) is not { IsDisposed: false } chunkSpalte) {
            return "Chunk-Spalte konnte nicht angelegt werden.";
        }

        chunkSpalte.Value_for_Chunk = ChunkType.ByName;
        tbl.Column.GetSystems();

        if (tbl.Column["name"] is not { IsDisposed: false } name ||
            tbl.Column["menge"] is not { IsDisposed: false } menge ||
            tbl.Column["chunk"] is not { IsDisposed: false } chunk) {
            return "Basis-Spalten nach dem Anlegen nicht gefunden.";
        }

        for (var i = 1; i <= 30; i++) {
            var chunkWert = "cb" + (i % 3).ToString1();
            var key = ZeileAnlegen(tbl, name, menge, chunk, "basis_" + i.ToString1(), (100 + i + (zustand.Seed % 89)).ToString1(), "Basiszeile " + i.ToString1() + " ÄÖÜ " + zustand.Seed, chunkWert, zustand, problems);
            _ = key;
        }

        var e1 = TableFactory.AddScript(tbl, "stress_skript", "DebugPrint(\"Stress\");");

        if (e1 is { Length: > 0 }) { return "Skript anlegen: " + e1; }

        zustand.Skripte["stress_skript"] = "DebugPrint(\"Stress\");";
        zustand.SkriptGui["stress_skript"] = false;

        if (tbl.EventScript.GetByKey("stress_skript") is not { IsDisposed: false } skript) {
            return "Skript stress_skript nach der Aufnahme nicht gefunden.";
        }

        // Skript-Variable (Subbaum des Skripts): erst die leere Variable aufnehmen,
        // dann den Wert über die beobachtete Instanz setzen.
        if (skript.SavedVariables.Add(new StringScriptVariable("stress_sv")).IsFailed) { return "Skript-Variable stress_sv konnte nicht aufgenommen werden."; }

        if (skript.SavedVariables.GetByKey("stress_sv") is not { IsDisposed: false } sv) {
            return "Skript-Variable stress_sv nach der Aufnahme nicht gefunden.";
        }

        var svWert = "\"Stress-SV Runde 0\"";
        sv.ValueForReplace = svWert;
        zustand.SkriptVarWert = svWert;

        var variableWert = "\"Stress-Wert 1\"";
        _ = tbl.Variables.Add(new StringScriptVariable("stress_var"));

        if (tbl.Variables.GetByKey("stress_var") is not { IsDisposed: false } variable) {
            return "Variable stress_var nach der Aufnahme nicht gefunden.";
        }

        variable.ValueForReplace = variableWert;
        zustand.VariableWert = variableWert;

        var view = new ColumnViewCollection(tbl, "stress_ansicht");

        if (tbl.ColumnArrangements.Add(view).IsFailed) { return "Ansicht konnte nicht aufgenommen werden."; }

        if (tbl.ColumnArrangements.GetByKey("stress_ansicht") is not { IsDisposed: false } ansicht) {
            return "Ansicht nach der Aufnahme nicht gefunden.";
        }

        _ = ansicht.Add(new ColumnViewItem(name));
        ansicht.ShowHead = true;
        ansicht.FilterRows = 3;
        zustand.AnsichtShowHead = true;
        zustand.AnsichtFilterRows = 3;

        // Persistente Pin-Spalte: erst aufnehmen, dann die Eigenschaften über die
        // beobachtete Instanz setzen (Werte vor der Aufnahme landen nicht im Journal).
        if (ansicht.Add(new PinColumnItem()).IsFailed) { return "Pin-Eintrag konnte nicht aufgenommen werden."; }

        if (ansicht.GetByKey(PinColumnItem.ClassId) is not { IsDisposed: false } pin) {
            return "Pin-Eintrag nach der Aufnahme nicht gefunden.";
        }

        pin.Permanent = true;
        pin.Horizontal = false;
        zustand.PinPermanent = true;
        zustand.PinHorizontal = false;

        _ = tbl.SortDefinition.Update(new RowSortDefinition(tbl, [name], false), "Sortierung für Testlauf gesetzt");
        zustand.SortierungSpalten = "NAME";
        zustand.SortierungReverse = false;

        tbl.Caption = "Stress-Tabelle";
        zustand.Caption = "Stress-Tabelle";

        tbl.EventScript.EventScriptVersion = new DateTime(2026, 11, 5, 10, 0, 0, DateTimeKind.Utc);
        zustand.EventScriptVersion = tbl.EventScript.EventScriptVersion;

        return string.Empty;
    }

    /// <summary>
    /// Legt eine Zeile mit den Initialwerten an, setzt die übrigen Zellen über die
    /// Schreib-Pipeline, trägt sie in den Zustand ein und liefert den Schlüssel.
    /// </summary>
    private static string ZeileAnlegen(Table tbl, ColumnItem name, ColumnItem menge, ColumnItem chunk, string nameWert, string mengeWert, string notizWert, string chunkWert, StressZustand zustand, List<string> problems) {
        List<FilterItem> filters =
        [
            new(name, FilterType.Istgleich, name.AutoCorrect(nameWert, true)),
            new(menge, FilterType.Istgleich, menge.AutoCorrect(mengeWert, true)),
            new(chunk, FilterType.Istgleich, chunkWert)
        ];

        var opr = tbl.Row.Add([.. filters], "Stresstest Zeile anlegen");

        if (opr.IsFailed || opr.Value is not RowItem row) {
            problems.Add("Zeile '" + nameWert + "': " + opr.FailedReason);
            return string.Empty;
        }

        var key = row.KeyName;
        var erwartung = new Dictionary<string, string>(StringComparer.Ordinal) {
            ["name"] = nameWert,
            ["menge"] = mengeWert,
            ["notiz"] = notizWert,
            ["chunk"] = chunkWert
        };

        var notizSpalte = tbl.Column["notiz"];

        if (notizSpalte is not { IsDisposed: false } notiz) {
            problems.Add("Spalte 'notiz' fehlt (Zeile '" + nameWert + "').");
            return key;
        }

        var fehler = row.CellSet(notiz, notizWert, "Stresstest Zeile anlegen");

        if (fehler is { Length: > 0 }) { problems.Add("notiz, Zeile '" + nameWert + "': " + fehler); }

        foreach (var stressSpalte in zustand.StressSpalten.Keys) {
            var spalte = tbl.Column[stressSpalte];

            if (spalte is not { IsDisposed: false } c) { continue; }

            fehler = row.CellSet(c, zustand.StressSpalten[stressSpalte].Standardwert, "Stresstest Zeile anlegen");

            if (fehler is { Length: > 0 }) { problems.Add(stressSpalte + ", Zeile '" + nameWert + "': " + fehler); }

            erwartung[stressSpalte] = zustand.StressSpalten[stressSpalte].Standardwert;
        }

        zustand.Zeilen[key] = erwartung;
        return key;
    }

    /// <summary>
    /// Führt eine zufällige Mutation aus und pflegt den erwarteten Zustand.
    /// </summary>
    private static void ZufallsAktion(Table tbl, StressZustand zustand, Random random, int runde, List<string> problems) {
        switch (random.Next(10)) {
            case 0 or 1:
                ZelleAendern(tbl, zustand, random, problems);
                break;

            case 2:
                ZeileNeu(tbl, zustand, random, runde, problems);
                break;

            case 3:
                ZeileWeg(tbl, zustand, random, problems);
                break;

            case 4:
                SpalteNeuOderWeg(tbl, zustand, runde, random, problems);
                break;

            case 5:
                SkriptAktion(tbl, zustand, runde, random, problems);
                break;

            case 6:
                tbl.Caption = "Stress-Runde " + runde.ToString1();
                zustand.Caption = tbl.Caption;
                tbl.EventScript.EventScriptVersion = new DateTime(2026, 11, 5, 10, Math.Min(runde, 59), 0, DateTimeKind.Utc);
                zustand.EventScriptVersion = tbl.EventScript.EventScriptVersion;
                break;

            case 7:
                if (tbl.Variables.GetByKey("stress_var") is { IsDisposed: false } variable) {
                    variable.ValueForReplace = "\"Stress-Wert " + runde.ToString1() + "\"";
                    zustand.VariableWert = variable.ValueForReplace;
                } else {
                    problems.Add("Variable stress_var nicht gefunden.");
                }

                if (tbl.EventScript.GetByKey("stress_skript") is { IsDisposed: false } skript && skript.SavedVariables.GetByKey("stress_sv") is { IsDisposed: false } sv) {
                    sv.ValueForReplace = "\"Stress-SV Runde " + runde.ToString1() + "\"";
                    zustand.SkriptVarWert = sv.ValueForReplace;
                } else {
                    problems.Add("Skript-Variable stress_sv nicht gefunden.");
                }

                break;

            case 8:
                if (tbl.Column["name"] is { IsDisposed: false } name && tbl.Column["menge"] is { IsDisposed: false } menge) {
                    var reverse = runde % 2 == 0;
                    _ = tbl.SortDefinition.Update(new RowSortDefinition(tbl, reverse ? [menge, name] : [name], reverse), "Sortierung für Testrunde gesetzt");
                    zustand.SortierungSpalten = reverse ? "MENGE|NAME" : "NAME";
                    zustand.SortierungReverse = reverse;
                }

                break;

            default:
                if (tbl.ColumnArrangements.GetByKey("stress_ansicht") is { IsDisposed: false } ansicht) {
                    ansicht.ShowHead = runde % 2 == 0;
                    ansicht.FilterRows = runde;
                    zustand.AnsichtShowHead = ansicht.ShowHead;
                    zustand.AnsichtFilterRows = runde;

                    // Pin-Eigenschaften mitführen
                    if (ansicht.GetByKey(PinColumnItem.ClassId) is { IsDisposed: false } pin) {
                        pin.Permanent = runde % 2 == 0;
                        pin.Horizontal = runde % 3 == 0;
                        zustand.PinPermanent = pin.Permanent;
                        zustand.PinHorizontal = pin.Horizontal;
                    } else {
                        problems.Add("Pin-Eintrag in stress_ansicht nicht gefunden.");
                    }
                } else {
                    problems.Add("Ansicht stress_ansicht nicht gefunden.");
                }

                break;
        }
    }

    /// <summary>
    /// Ändert den menge- oder notiz-Wert einer Zufallszeile.
    /// </summary>
    private static void ZelleAendern(Table tbl, StressZustand zustand, Random random, List<string> problems) {
        if (zustand.Zeilen.Count == 0) { return; }

        var key = ZufallsKey(zustand, random);
        var row = tbl.Row.GetByKey(key);

        if (row is not { IsDisposed: false } r) { problems.Add("Zeile '" + key + "' zum Ändern nicht gefunden."); return; }

        var spaltenKey = random.Next(2) == 0 ? "menge" : "notiz";
        var spalte = tbl.Column[spaltenKey];

        if (spalte is not { IsDisposed: false } c) { problems.Add("Spalte '" + spaltenKey + "' fehlt."); return; }

        var neu = spaltenKey == "menge"
            ? (1000 + random.Next(9000)).ToString1()
            : "Notiz " + random.Next(100).ToString1() + " ✓ \"Zitat\"";

        var error = r.CellSet(c, neu, "Stresstest Zelländerung");

        if (error is { Length: > 0 }) { problems.Add("Zelle " + key + "/" + spaltenKey + ": " + error); return; }

        zustand.Zeilen[key][spaltenKey] = neu;
    }

    /// <summary>
    /// Legt eine neue Zeile über einen freien Chunk-Wert an.
    /// </summary>
    private static void ZeileNeu(Table tbl, StressZustand zustand, Random random, int runde, List<string> problems) {
        if (tbl.Column["name"] is not { IsDisposed: false } name ||
            tbl.Column["menge"] is not { IsDisposed: false } menge ||
            tbl.Column["chunk"] is not { IsDisposed: false } chunk) {
            problems.Add("Zeile neu: Basis-Spalten fehlen.");
            return;
        }

        zustand.ZeilenZähler++;
        var chunkWert = "cb" + random.Next(3).ToString1();
        ZeileAnlegen(tbl, name, menge, chunk, "stress_" + runde.ToString1() + "_" + zustand.ZeilenZähler.ToString1(), (500 + random.Next(500)).ToString1(), "Stresszeile " + zustand.ZeilenZähler.ToString1(), chunkWert, zustand, problems);
    }

    /// <summary>
    /// Löscht eine Zufallszeile, solange pro Chunk mindestens zwei Zeilen bleiben.
    /// </summary>
    private static void ZeileWeg(Table tbl, StressZustand zustand, Random random, List<string> problems) {
        var chunkBestand = zustand.Zeilen.Values.GroupBy(z => z["chunk"]).ToDictionary(g => g.Key, g => g.Count());

        string? zielKey = null;
        var keys = zustand.Zeilen.Keys.ToList();

        foreach (var key in keys) {
            var chunkWert = zustand.Zeilen[key]["chunk"];

            if (chunkBestand.TryGetValue(chunkWert, out var bestand) && bestand > 2) { zielKey = key; break; }
        }

        if (zielKey is null) { return; }

        var row = tbl.Row.GetByKey(zielKey);

        if (row is not { IsDisposed: false } r) { problems.Add("Zeile '" + zielKey + "' zum Löschen nicht gefunden."); return; }

        var opr = tbl.Row.Remove(r, "Stresstest Zeile löschen");

        if (opr.IsFailed) { problems.Add("Zeile löschen '" + zielKey + "': " + opr.FailedReason); return; }

        var chunkWert2 = zustand.Zeilen[zielKey]["chunk"];
        zustand.ChunkAderlaenge[chunkWert2] = zustand.ChunkAderlaenge.GetValueOrDefault(chunkWert2) - 1;
        _ = zustand.Zeilen.Remove(zielKey);
    }

    /// <summary>
    /// Legt eine Stress-Spalte an oder entfernt die älteste, ab sechs Spalten.
    /// </summary>
    private static void SpalteNeuOderWeg(Table tbl, StressZustand zustand, int runde, Random random, List<string> problems) {
        if (zustand.StressSpalten.Count >= 6) {
            var aelteste = zustand.StressSpalten.Keys.First();

            if (tbl.Column[aelteste] is not { IsDisposed: false } spalte) {
                problems.Add("Stress-Spalte '" + aelteste + "' zum Entfernen nicht gefunden.");
                return;
            }

            if (tbl.Column.Remove(spalte).IsFailed) {
                problems.Add("Stress-Spalte '" + aelteste + "' konnte nicht entfernt werden.");
                return;
            }

            _ = zustand.StressSpalten.Remove(aelteste);
            foreach (var zeile in zustand.Zeilen.Values) { _ = zeile.Remove(aelteste); }

            return;
        }

        var format = FormatOf("TextOneLine");
        var neuKey = "STRESS_R" + runde.ToString1() + "_" + zustand.SpaltenZähler.ToString1();
        zustand.SpaltenZähler++;

        if (tbl.Column.Add(neuKey, "Stress " + zustand.SpaltenZähler.ToString1(), format, string.Empty) is null) {
            problems.Add("Stress-Spalte '" + neuKey + "' konnte nicht angelegt werden.");
            return;
        }

        // Distinktive Spalten-Eigenschaften setzen und erwarten; die Werte laufen
        // über den Spalten-Zähler, sodass je Spalte eine andere Kombination gilt.
        // Die ControlStrategy bekommt immer einen echten Wert: Die Ladereparatur
        // berechnet fehlende (leere) Strategien selbst (z. B. 'Textbox').
        var ignoreRowFilter = zustand.SpaltenZähler % 2 == 0;
        var showOtherValues = zustand.SpaltenZähler % 3 == 0;
        var strategie = (zustand.SpaltenZähler % 3) switch {
            0 => "Combobox",
            1 => "Listbox",
            _ => "Textbox"
        };

        if (tbl.Column[neuKey] is not { IsDisposed: false } neueSpalte) {
            problems.Add("Stress-Spalte '" + neuKey + "' nach dem Anlegen nicht gefunden.");
            return;
        }

        neueSpalte.IgnoreAtRowFilter = ignoreRowFilter;
        neueSpalte.ShowValuesOfOtherCellsInDropdown = showOtherValues;
        neueSpalte.ControlStrategy = strategie;

        zustand.StressSpalten[neuKey] = new StressSpaltenErwartung {
            Standardwert = "W" + random.Next(10).ToString1(),
            IgnoreAtRowFilter = ignoreRowFilter,
            ShowValuesOfOtherCellsInDropdown = showOtherValues,
            ControlStrategy = strategie
        };

        var standard = zustand.StressSpalten[neuKey].Standardwert;

        foreach (var key in zustand.Zeilen.Keys) {
            var row = tbl.Row.GetByKey(key);

            if (row is not { IsDisposed: false } r) { continue; }

            var spalte = tbl.Column[neuKey];

            if (spalte is not { IsDisposed: false } c) { continue; }

            var error = r.CellSet(c, standard, "Stresstest Spalte befüllen");

            if (error is { Length: > 0 }) { problems.Add("Stress-Spalte '" + neuKey + "', Zeile '" + key + "': " + error); return; }

            zustand.Zeilen[key][neuKey] = standard;
        }
    }

    /// <summary>
    /// Legt ein Stress-Skript an, ändert oder entfernt es.
    /// </summary>
    private static void SkriptAktion(Table tbl, StressZustand zustand, int runde, Random random, List<string> problems) {
        var name = "stress_skript";

        if (random.Next(3) == 0 && zustand.Skripte.Count > 1) {
            var wegName = zustand.Skripte.Keys.First();

            if (tbl.EventScript.Remove(wegName).IsFailed) {
                problems.Add("Skript '" + wegName + "' konnte nicht entfernt werden.");
                return;
            }

            _ = zustand.Skripte.Remove(wegName);
            _ = zustand.SkriptGui.Remove(wegName);
            return;
        }

        if (zustand.Skripte.ContainsKey(name)) {
            // Text mit und ohne GUI-Befehl abwechseln: UsesGuiCommands leitet sich
            // aus dem Text ab und muss dennoch als Blatt stabil bleiben.
            var gui = runde % 2 == 0;
            var neuText = gui
                ? "Execute(\"Stress " + runde.ToString1() + "\", \"\");"
                : "DebugPrint(\"Stress Runde " + runde.ToString1() + "\");";
            var script = tbl.EventScript.GetByKey(name);

            if (script is not { IsDisposed: false } s) { problems.Add("Skript '" + name + "' zum Ändern nicht gefunden."); return; }

            s.Script = neuText;
            zustand.Skripte[name] = neuText;
            zustand.SkriptGui[name] = gui;
            return;
        }

        var e = TableFactory.AddScript(tbl, name, "DebugPrint(\"Stress neu\");");

        if (e is { Length: > 0 }) { problems.Add("Skript anlegen: " + e); return; }

        zustand.Skripte[name] = "DebugPrint(\"Stress neu\");";
        zustand.SkriptGui[name] = false;
    }

    /// <summary>
    /// Prüft den erwarteten Stand gegen die geladene Tabelle.
    /// </summary>
    private static void ZustandPruefenIn(StressZustand zustand, Table tbl, string phase, List<string> problems) {
        if (!string.Equals(tbl.Caption, zustand.Caption, StringComparison.Ordinal)) {
            problems.Add(phase + ": Caption abweichend: '" + tbl.Caption + "', erwartet '" + zustand.Caption + "'");
        }

        foreach (var pair in zustand.Skripte) {
            var script = tbl.EventScript.GetByKey(pair.Key);

            if (script is not { IsDisposed: false }) {
                problems.Add(phase + ": Skript fehlt: " + pair.Key);
                continue;
            }

            if (!string.Equals(Normalize(script.Script), Normalize(pair.Value), StringComparison.Ordinal)) {
                problems.Add(phase + ": Skript '" + pair.Key + "' abweichend: '" + script.Script + "', erwartet '" + pair.Value + "'");
            }
        }

        foreach (var script in tbl.EventScript) {
            if (script is { IsDisposed: false } s && !zustand.Skripte.ContainsKey(s.KeyName)) {
                problems.Add(phase + ": Skript unerwartet vorhanden: " + s.KeyName);
                continue;
            }

            if (script is { IsDisposed: false } ok && ok.UsesGuiCommands != zustand.SkriptGui.GetValueOrDefault(ok.KeyName)) {
                problems.Add(phase + ": Skript '" + ok.KeyName + "' UsesGuiCommands abweichend: " + ok.UsesGuiCommands + ", erwartet " + zustand.SkriptGui.GetValueOrDefault(ok.KeyName));
            }
        }

        if (tbl.EventScript.GetByKey("stress_skript") is { IsDisposed: false } skriptCheck) {
            if (skriptCheck.SavedVariables.GetByKey("stress_sv") is not { IsDisposed: false } svCheck) {
                problems.Add(phase + ": Skript-Variable stress_sv fehlt.");
            } else if (!string.Equals(svCheck.ValueForReplace, zustand.SkriptVarWert, StringComparison.Ordinal)) {
                problems.Add(phase + ": Skript-Variable stress_sv abweichend: '" + svCheck.ValueForReplace + "', erwartet '" + zustand.SkriptVarWert + "'");
            }
        }

        if (tbl.Variables.GetByKey("stress_var") is not { IsDisposed: false } variable) {
            problems.Add(phase + ": Variable stress_var fehlt.");
        } else if (!string.Equals(variable.ValueForReplace, zustand.VariableWert, StringComparison.Ordinal)) {
            problems.Add(phase + ": Variable stress_var abweichend: '" + variable.ValueForReplace + "', erwartet '" + zustand.VariableWert + "'");
        }

        if (tbl.ColumnArrangements.GetByKey("stress_ansicht") is not { IsDisposed: false } ansicht) {
            problems.Add(phase + ": Ansicht stress_ansicht fehlt.");
        } else {
            if (ansicht.ShowHead != zustand.AnsichtShowHead) { problems.Add(phase + ": Ansicht ShowHead abweichend: " + ansicht.ShowHead); }
            if (ansicht.FilterRows != zustand.AnsichtFilterRows) { problems.Add(phase + ": Ansicht FilterRows abweichend: " + ansicht.FilterRows.ToString1()); }
        }

        if (!string.Equals(tbl.SortDefinition.Reverse.ToString(), zustand.SortierungReverse.ToString(), StringComparison.Ordinal) ||
            !string.Equals(Join(tbl.SortDefinition.UsedColumns.Select(c => c.KeyName)), zustand.SortierungSpalten, StringComparison.Ordinal)) {
            problems.Add(phase + ": Sortierung abweichend: Reverse=" + tbl.SortDefinition.Reverse + ", Spalten=" + Join(tbl.SortDefinition.UsedColumns.Select(c => c.KeyName)) + ", erwartet Reverse=" + zustand.SortierungReverse + ", Spalten=" + zustand.SortierungSpalten);
        }

        foreach (var stressSpalte in zustand.StressSpalten.Keys) {
            if (tbl.Column[stressSpalte] is not { IsDisposed: false }) { problems.Add(phase + ": Stress-Spalte fehlt: " + stressSpalte); }
        }

        foreach (var column in tbl.Column) {
            if (column is not { IsDisposed: false } c) { continue; }

            if (c.KeyName.StartsWith("STRESS_", StringComparison.OrdinalIgnoreCase)) {
                if (!zustand.StressSpalten.ContainsKey(c.KeyName)) {
                    problems.Add(phase + ": Stress-Spalte unerwartet vorhanden: " + c.KeyName);
                    continue;
                }

                var soll = zustand.StressSpalten[c.KeyName];

                if (c.IgnoreAtRowFilter != soll.IgnoreAtRowFilter) { problems.Add(phase + ": Stress-Spalte '" + c.KeyName + "' IgnoreAtRowFilter abweichend: " + c.IgnoreAtRowFilter); }

                if (c.ShowValuesOfOtherCellsInDropdown != soll.ShowValuesOfOtherCellsInDropdown) { problems.Add(phase + ": Stress-Spalte '" + c.KeyName + "' ShowValuesOfOtherCellsInDropdown abweichend: " + c.ShowValuesOfOtherCellsInDropdown); }

                if (!string.Equals(c.ControlStrategy, soll.ControlStrategy, StringComparison.Ordinal)) { problems.Add(phase + ": Stress-Spalte '" + c.KeyName + "' ControlStrategy abweichend: '" + c.ControlStrategy + "', erwartet '" + soll.ControlStrategy + "'"); }
            }
        }

        if (tbl.EventScript.EventScriptVersion != zustand.EventScriptVersion) {
            problems.Add(phase + ": EventScriptVersion abweichend: " + tbl.EventScript.EventScriptVersion.ToString1() + ", erwartet " + zustand.EventScriptVersion.ToString1());
        }

        if (tbl.ColumnArrangements.GetByKey("stress_ansicht") is { IsDisposed: false } ansichtPin) {
            if (ansichtPin.GetByKey(PinColumnItem.ClassId) is not PinColumnItem pinItem) {
                problems.Add(phase + ": Pin-Eintrag fehlt oder hat den falschen Typ.");
            } else if (pinItem is { IsDisposed: false } pinOk) {
                if (pinOk.Permanent != zustand.PinPermanent) { problems.Add(phase + ": Pin Permanent abweichend: " + pinOk.Permanent); }
                if (pinOk.Horizontal != zustand.PinHorizontal) { problems.Add(phase + ": Pin Horizontal abweichend: " + pinOk.Horizontal); }
            }
        }

        foreach (var pair in zustand.Zeilen) {
            var row = tbl.Row.GetByKey(pair.Key);

            if (row is not { IsDisposed: false } r) {
                problems.Add(phase + ": Zeile fehlt: " + pair.Key);
                continue;
            }

            foreach (var zelle in pair.Value) {
                var spalte = tbl.Column[zelle.Key];

                if (spalte is not { IsDisposed: false } c) {
                    problems.Add(phase + ": Spalte '" + zelle.Key + "' fehlt (Zeile " + pair.Key + ").");
                    continue;
                }

                var ist = r.CellGetStringCore(c);
                var soll = c.AutoCorrect(zelle.Value, true);

                if (!string.Equals(ist, soll, StringComparison.Ordinal)) {
                    problems.Add(phase + ": Zeile '" + pair.Key + "', Spalte '" + zelle.Key + "': '" + ist + "', erwartet '" + soll + "'");
                }
            }
        }

        foreach (var row in tbl.RowsInSaveOrder()) {
            if (row is { IsDisposed: false } r && !zustand.Zeilen.ContainsKey(r.KeyName)) {
                problems.Add(phase + ": Zeile unerwartet vorhanden: " + r.KeyName);
            }
        }
    }

    /// <summary>
    /// Nimmt Zellen, Skripte und Kopf-Werte als Schlüssel-Wert-Paare auf.
    /// </summary>
    private static Dictionary<string, string> ZustandsSnapshot(Table tbl, List<string> problems) {
        Dictionary<string, string> result = [];

        foreach (var row in tbl.RowsInSaveOrder()) {
            if (row is not { IsDisposed: false } r) { continue; }

            foreach (var column in tbl.Column) {
                if (column is not { IsDisposed: false } c) { continue; }

                result["Zeile|" + r.KeyName + "|" + c.KeyName] = r.CellGetStringCore(c);
            }
        }

        foreach (var script in tbl.EventScript) {
            if (script is { IsDisposed: false } s) { result["Skript|" + s.KeyName] = Normalize(s.Script); }
        }

        result["Kopf|Caption"] = tbl.Caption;
        result["Kopf|Zeilen"] = tbl.Row.Count.ToString1();
        result["Kopf|Spalten"] = Join(tbl.Column.ViewZeroOrder.Select(c => c.KeyName));

        return result;
    }

    /// <summary>
    /// Sucht das Spalten-Format über den Instanzen-Cache.
    /// </summary>
    private static ColumnFormat? FormatOf(string keyName) {
        foreach (var format in ColumnFormat.AllFormats.Instances) {
            if (string.Equals(format.KeyName, keyName, StringComparison.OrdinalIgnoreCase)) { return format; }
        }

        return null;
    }

    private static string ZufallsKey(StressZustand zustand, Random random) {
        var keys = zustand.Zeilen.Keys.ToList();
        return keys[random.Next(keys.Count)];
    }

    private static string Normalize(string text) => text.Replace("\r\n", "\n").Replace('\r', '\n');

    private static string Join(IEnumerable<string?>? liste) => liste is null ? string.Empty : string.Join("|", liste);

    private static string Join(List<string> problems) => problems is { Count: > 0 } ? string.Join("; ", problems) : string.Empty;

    #endregion

    #region Helper-Typen

    /// <summary>
    /// Erwarteter Stand der Stress-Tabelle; wird von jeder Mutation mitgepflegt.
    /// </summary>
    private sealed class StressZustand {

        #region Properties

        public string Caption { get; set; } = string.Empty;

        public int SpaltenZähler { get; set; }

        public string SortierungSpalten { get; set; } = string.Empty;

        public bool SortierungReverse { get; set; }

        public bool AnsichtShowHead { get; set; }

        public int AnsichtFilterRows { get; set; }

        public string VariableWert { get; set; } = string.Empty;

        public string SkriptVarWert { get; set; } = string.Empty;

        public bool PinPermanent { get; set; }

        public bool PinHorizontal { get; set; }

        public DateTime EventScriptVersion { get; set; } = DateTime.MinValue;

        public int ZeilenZähler { get; set; }

        /// <summary>
        /// Zeilen-Schlüssel → Spalten-Schlüssel → erwarteter Rohwert.
        /// </summary>
        public Dictionary<string, Dictionary<string, string>> Zeilen { get; } = new(StringComparer.Ordinal);

        /// <summary>
        /// Stress-Spalten-Schlüssel → erwartete Spalten-Eigenschaften.
        /// </summary>
        public Dictionary<string, StressSpaltenErwartung> StressSpalten { get; } = new(StringComparer.Ordinal);

        /// <summary>
        /// Skript-Schlüssel → erwarteter Text.
        /// </summary>
        public Dictionary<string, string> Skripte { get; } = new(StringComparer.Ordinal);

        /// <summary>
        /// Skript-Schlüssel → erwartete GUI-Kennung (leitet sich aus dem Text ab, Blatt wird separat persistiert).
        /// </summary>
        public Dictionary<string, bool> SkriptGui { get; } = new(StringComparer.Ordinal);

        /// <summary>
        /// Chunk-Wert → erwarteter Restbestand (nur für Abgleich beim Löschen).
        /// </summary>
        public Dictionary<string, int> ChunkAderlaenge { get; } = new(StringComparer.Ordinal);

        /// <summary>
        /// Zufalls-Seed des Laufs; steckt in den Basis-Werten und macht Läufe reproduzierbar.
        /// </summary>
        public int Seed { get; set; }

        #endregion

        #region Methods

        /// <summary>
        /// Prüft den kompletten erwarteten Stand gegen die geladene Tabelle.
        /// </summary>
        public void Pruefen(Table tbl, string phase, List<string> problems) => ZustandPruefenIn(this, tbl, phase, problems);

        #endregion
    }

    /// <summary>
    /// Erwartete Eigenschaften einer Stress-Spalte (Standardwert plus distinktive Flags).
    /// </summary>
    private sealed class StressSpaltenErwartung {

        #region Properties

        public string Standardwert { get; init; } = string.Empty;

        public bool IgnoreAtRowFilter { get; init; }

        public bool ShowValuesOfOtherCellsInDropdown { get; init; }

        public string ControlStrategy { get; init; } = string.Empty;

        #endregion
    }

    #endregion
}
