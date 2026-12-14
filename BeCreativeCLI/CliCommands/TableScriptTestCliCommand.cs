// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueScript.Classes;
using BlueScript.ScriptCommands;

namespace BeCreativeCLI.CliCommands;

/// <summary>
/// Skript-Test: Zwei Zeilen-Skript-Dateien im Testmodus auf denselben Zeilen ausführen und die
/// Ergebnisse vergleichen — um vor einem Import zu erkennen, ob eine Skript-Änderung andere
/// Ergebnisse liefert. Nichts wird geschrieben, geändert oder gespeichert.
/// </summary>
public class TableScriptTestCliCommand : CliCommand {

    #region Properties

    public override string Command => "table-scripttest";

    public override string? HelpDetails =>
            "Testet zwei Zeilen-Skript-Dateien (z. B. die alte und die geänderte Fassung) auf denselben Zeilen " +
            "und vergleicht die Ergebnisse. Beide Skripte laufen im Skript-Testmodus: Es wird nichts geschrieben, " +
            "geändert oder gespeichert. " +
            "Verglichen wird je Zeile: Abbruch samt Protokolltext und alle nicht schreibgeschützten " +
            "Skript-Variablen (die Werte, die im Produktivmodus in die Zellen wandern würden). " +
            "Zeilen- und schreibende Skript-Befehle (z. B. CellSetRow, AddRow, RowDelete) sind im Testmodus " +
            "deaktiviert und brechen das Skript ab — verglichen wird dann nur der Abbruch. " +
            "Ohne Zeilenadressierung werden 10 zufällige Zeilen getestet; --rowcount <anzahl> ändert die Anzahl, " +
            "--rowkey <key[,key…]> testet bestimmte Zeilen. " +
            "--debugoutput zeigt DebugPrint-Ausgaben live auf stdout. " +
            "Exit-Code 1, wenn mindestens eine Zeile unterschiedliche Ergebnisse liefert. " +
            "Benötigt das CLI-Recht 'Execute script'.";

    public override List<string> Flags => ["debugoutput"];

    public override List<string> Options => ["rowcount", "rowkey", "password"];

    public override string Syntax => "bcr table-scripttest <tabelle> <skript-alt> <skript-neu> [--rowcount <anzahl>] [--rowkey <key[,key…]>] [--password <kennwort>] [--debugoutput]";

    #endregion

    #region Methods

    public override int DoIt(CliArgs args) {
        if (args.PositionalCount != 3) {
            return UsageError($"Erwartet werden genau 3 Positionsargumente (<tabelle> <skript-alt> <skript-neu>), erhalten: {args.PositionalCount}.");
        }

        if (args.HasOption("rowkey") && args.HasOption("rowcount")) {
            return UsageError("--rowkey und --rowcount können nicht kombiniert werden.");
        }

        var rowCount = 10;

        if (args.HasOption("rowcount")) {
            rowCount = IntParse(args.Option("rowcount") ?? string.Empty);

            if (rowCount <= 0) { return UsageError("--rowcount erwartet eine positive Zahl."); }
        }

        var textOld = ScriptTextOf(args[1] ?? string.Empty);

        if (textOld is null) { return 2; }

        var textNew = ScriptTextOf(args[2] ?? string.Empty);

        if (textNew is null) { return 2; }

        var tbl = LoadTable(args);

        if (tbl is null) { return 1; }

        var rightProblem = RightProblem(tbl, CliRights.ExecuteScript);

        if (rightProblem is not null) {
            Console.Error.WriteLine(rightProblem);
            return 1;
        }

        List<RowItem> rows;

        if (args.HasOption("rowkey")) {
            var (keyed, error) = ResolveRows(tbl, args);

            if (error is not null) {
                Console.Error.WriteLine(error);
                return 1;
            }

            rows = keyed;
        } else {
            var all = tbl.RowsInSaveOrder();

            if (all.Count == 0) {
                Console.Error.WriteLine("Die Tabelle enthält keine Zeilen.");
                return 1;
            }

            all.Shuffle();
            rows = [.. all.Take(rowCount)];
        }

        var scriptOld = new TableScriptDescription(tbl, "alt", textOld) { NeedRow = true };
        var scriptNew = new TableScriptDescription(tbl, "neu", textNew) { NeedRow = true };

        return Test(tbl, rows, scriptOld, scriptNew, args);
    }

    /// <summary>
    /// Liest eine Skript-Datei, prüft die Syntax und liefert den Text — oder null nach Fehlerausgabe.
    /// </summary>
    private static string? ScriptTextOf(string file) {
        if (!FileExists(file)) {
            Console.Error.WriteLine("Skript-Datei nicht gefunden: " + file);
            return null;
        }

        var text = ReadAllText(file);

        if (text.Length == 0) {
            Console.Error.WriteLine("Die Datei enthält keinen Skripttext: " + file);
            return null;
        }

        var precheck = ScriptPreCheck.Check(text);

        if (precheck.HasSyntaxErrors) {
            Console.Error.WriteLine("Das Skript enthält Syntax-Fehler: " + file);

            foreach (var error in precheck.SyntaxErrors) {
                Console.Error.WriteLine(error);
            }

            return null;
        }

        return text;
    }

    /// <summary>
    /// Führt beide Skripte je Zeile im Testmodus aus, meldet die Unterschiede je Zeile
    /// und liefert den Exit-Code: 0 = alle identisch, 1 = Unterschiede gefunden.
    /// </summary>
    private static int Test(Table tbl, List<RowItem> rows, TableScriptDescription scriptOld, TableScriptDescription scriptNew, CliArgs args) {
        var debugOutput = args.Flag("debugoutput");

        if (debugOutput) { DebugPrintScriptCommand.LineAdded += TableScriptCliCommand.DebugPrint_LineAdded; }

        var identisch = 0;
        var unterschiedlich = 0;

        try {
            foreach (var row in rows) {
                var feedbackOld = tbl.ExecuteScript(scriptOld, false, row, null, true, true, false, null);
                var feedbackNew = tbl.ExecuteScript(scriptNew, false, row, null, true, true, false, null);

                var diffs = ResultDifferences(feedbackOld, feedbackNew);

                if (diffs.Count == 0) {
                    identisch++;
                    Console.Out.WriteLine("Zeile " + row.KeyName + ": Identisch");
                } else {
                    unterschiedlich++;
                    Console.Out.WriteLine("Zeile " + row.KeyName + ": Unterschiedlich");

                    foreach (var diff in diffs) {
                        Console.Out.WriteLine("  " + diff);
                    }
                }
            }
        } finally {
            if (debugOutput) { DebugPrintScriptCommand.LineAdded -= TableScriptCliCommand.DebugPrint_LineAdded; }
        }

        Console.Out.WriteLine(string.Empty);
        Console.Out.WriteLine("Geprüfte Zeilen: " + rows.Count.ToString1() + (args.HasOption("rowkey") ? " (Zeilen-Keys)" : " (Zufallsauswahl)"));
        Console.Out.WriteLine("Identische Ergebnisse: " + identisch.ToString1());
        Console.Out.WriteLine("Unterschiedliche Ergebnisse: " + unterschiedlich.ToString1());

        return unterschiedlich == 0 ? 0 : 1;
    }

    /// <summary>
    /// Vergleicht die beiden Testläufe: Abbruch samt Protokoll und die schreibbaren Variablen.
    /// </summary>
    private static List<string> ResultDifferences(ScriptEndedFeedback feedbackOld, ScriptEndedFeedback feedbackNew) {
        List<string> diffs = [];

        if (feedbackOld.Failed != feedbackNew.Failed) {
            diffs.Add("Skript alt: " + StateOf(feedbackOld));
            diffs.Add("Skript neu: " + StateOf(feedbackNew));
            return diffs;
        }

        if (feedbackOld.Failed && feedbackOld.ProtocolText != feedbackNew.ProtocolText) {
            diffs.Add("Beide abgebrochen, aber unterschiedlich:");
            diffs.Add("  alt: " + feedbackOld.ProtocolText);
            diffs.Add("  neu: " + feedbackNew.ProtocolText);
            return diffs;
        }

        if (!feedbackOld.Failed) { diffs.AddRange(VariableDifferences(feedbackOld, feedbackNew)); }

        return diffs;
    }

    /// <summary>
    /// Liefert den Zustand eines Testlaufs als Kurztext (OK oder Abbruch mit Protokoll).
    /// </summary>
    private static string StateOf(ScriptEndedFeedback feedback) =>
        feedback.Failed ? "abgebrochen — " + feedback.ProtocolText : "OK";

    /// <summary>
    /// Vergleicht die schreibbaren Variablen beider Läufe; schreibgeschützte
    /// Systemvariablen (Zeit, Zeilen-Identität, Diagnose) bleiben außen vor.
    /// </summary>
    private static List<string> VariableDifferences(ScriptEndedFeedback feedbackOld, ScriptEndedFeedback feedbackNew) {
        List<string> diffs = [];

        if (feedbackOld.Variables is not { } oldVars || feedbackNew.Variables is not { } newVars) {
            diffs.Add("Kein Variablen-Stand zum Vergleich vorhanden.");
            return diffs;
        }

        foreach (var variable in oldVars) {
            if (variable.ReadOnly) { continue; }

            var other = newVars.GetByKey(variable.KeyName);

            if (other is null) {
                diffs.Add(variable.KeyName + ": nur im Skript alt vorhanden (" + variable.ValueForReplace + ")");
            } else if (other.ValueForReplace != variable.ValueForReplace) {
                diffs.Add(variable.KeyName + ": alt='" + variable.ValueForReplace + "' / neu='" + other.ValueForReplace + "'");
            }
        }

        foreach (var variable in newVars) {
            if (variable.ReadOnly) { continue; }

            if (oldVars.GetByKey(variable.KeyName) is null) {
                diffs.Add(variable.KeyName + ": nur im Skript neu vorhanden (" + variable.ValueForReplace + ")");
            }
        }

        return diffs;
    }

    #endregion
}
