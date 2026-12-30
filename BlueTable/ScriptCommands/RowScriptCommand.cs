// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueScript.Classes;
using System.Diagnostics;

namespace BlueScript.ScriptCommands;

public static class Row_Extension {

    #region Methods

    public static RowItem? ValueRowGet(this SplittedAttributesFeedback attvar, int varno) {
        if (varno < 0 || varno >= attvar.Attributes.Count) { return null; }

        return attvar.Attributes[varno] is RowScriptVariable vro ? vro.ValueRowItem : null;
    }

    #endregion
}

/// <summary>
/// Sucht eine Zeile mittels des gegebenen FilterScriptCommand.
/// Wird keine Zeile gefunden, wird eine neue Zeile erstellt.
/// Ist sie bereits mehrfach vorhanden, werden diese zusammengefasst (maximal 5!).
/// Kann keine neue Zeile erstellt werden, wird das Programm unterbrochen.
/// Mit AgeInDays kann angeben werden, ab welchem Alter eine gefundene Zeile invalidiert werden soll.
/// Ist das Skript nicht Extended, muss AgeInDays mindestens 7 sein.
/// </summary>
public class RowScriptCommand : TableGenericScriptCommand {

    #region Properties

    public override List<List<string>> Args => [[DoubleScriptVariable.ClassId], [FilterScriptVariable.ClassId]];

    public override string Command => "row";

    public override LastArgMinCountTypeScriptCommand LastArgMinCount => LastArgMinCountTypeScriptCommand.MinOnce;

    public override string Returns => RowScriptVariable.ClassId;

    // Manipulates User deswegen, weil eine neue Zeile evtl. andere Rechte hat und dann stören kann.
    public override ScriptCommandType ScriptCommandLevel => ScriptCommandType.Sub;

    public override string Syntax => "Row(AgeInDays, Filter, ...)";

    #endregion

    #region Methods

    public static DoItFeedback RowToObjectFeedback(RowItem? row) => new(new RowScriptVariable(row));

    public static DoItFeedback UniqueRow(FilterCollection fic, double invalidateinDays, string coment, ScriptProperties scp) {
        if (invalidateinDays < 0.04) { return new DoItFeedback("Intervall zu kurz, 0.04 ist erlaubt.", true); }

        if (fic.Table is not { IsDisposed: false } tb) { return new DoItFeedback("Fehler in der Filter", true); }
        if (tb.Column.SysRowState is not { IsDisposed: false } srs) { return new DoItFeedback($"Zeilen-Status-Spalte in '{tb.KeyName}' nicht gefunden", true); }

        FilterItem[] filter = [.. fic];
        foreach (var thisFi in filter) {
            if (thisFi.Column is not { IsDisposed: false } c) {
                return new DoItFeedback("Fehler im Filter, Spalte ungültig", true);
            }

            //if (thisFi.FilterType is not FilterType.Istgleich and not FilterType.Istgleich_GroßKleinEgal) {
            //    return new DoItFeedback("Fehler im Filter, nur 'is' ist erlaubt", true);
            //}

            //if (thisFi.SearchValue.Count != 1) {
            //    return new DoItFeedback("Fehler im Filter, ein einzelner Suchwert wird benötigt", true);
            //}

            if (FilterCollection.InitValue(c, true, false, filter) is not { } l) {
                return new DoItFeedback("Fehler im Filter, dieser Filtertyp kann nicht initialisiert werden.", true);
            }

            if (thisFi.SearchValue[0] != l) {
                return new DoItFeedback($"Fehler im Filter:\r\nWert '{thisFi.SearchValue[0]}' kann nicht gesetzt werden.\r\nVorgeschlager Wert: '{l}'\r\nSpalte: {thisFi.Column.Caption}", true);
            }
        }

        Develop.Message(ErrorType.DevelopInfo, null, ImageCode.Skript, $"Parsen: {scp.Chain}\\RowScriptCommand-Befehl: {fic.ReadableText()}");

        RowItem? newrow = null;
        var zeilenVorher = 0;

        if (scp.ProduktivPhase) {
            var t = Stopwatch.StartNew();
            string message;
            do {
                var nr = fic.EnsureRowsCalculated(false, out var rows);
                if (nr.IsSuccessful) {
                    zeilenVorher = rows.Count;
                    nr = RowCollection.UniqueRow(fic, coment);
                }
                message = nr.FailedReason;
                newrow = nr.Value as RowItem;
                if (!nr.IsRetryable) { break; }
                if (t.Elapsed.TotalMinutes > 5) { break; }

                Pause(5, false);
            } while (true);

            t.Stop();
            if (!string.IsNullOrEmpty(message)) { return new DoItFeedback(message, false); }
        } else {
            var load = fic.EnsureRowsCalculated(false, out var rows);
            if (load.IsFailed) { return new DoItFeedback($"Filter-Fehler: {load.FailedReason}", false); }
            if (rows.Count != 1) { return DoItFeedback.TestModusInaktiv(); }
            newrow = rows[0];
        }

        if (newrow is { IsDisposed: false } r) {
            // Neu erstellte (zeilenVorher == 0) oder zusammengeführte Zeilen (zeilenVorher > 1)
            // sind mit dem Abruf bereits invalidiert; eine gefundene, schon vorher
            // invalidierte Zeile (zeilenVorher == 1) zählt nicht.
            if (scp.ProduktivPhase && zeilenVorher != 1) { scp.ZeileInvalidiert(); }

            var currentState = r.CellGetString(srs);
            if (!DateTimeTryParse(currentState, out var v)) { v = DateTime.MinValue; }
            if (string.IsNullOrEmpty(currentState)) {
                //Develop.Message(ErrorType.DevelopInfo, null, scp.MainInfo, ImageCode.Skript, $"Parsen: {scp.Chain}\\Kein Zeilenupdate ({r.ReadableText()}, {r.Table?.Caption ?? "?"}), da Zeile bereits invalidiert ist.", scp.Stufe);
            } else if (DateTime.UtcNow.Subtract(v).TotalDays >= invalidateinDays) {
                if (!scp.ProduktivPhase) { return DoItFeedback.TestModusInaktiv(); }
                var f = Table.IsCellEditable(srs, r, fic.ChunkVal, false);
                if (!string.IsNullOrEmpty(f)) { return new DoItFeedback($"Tabellensperre: {f}", false); }
                r.InvalidateRowState(null, coment, DateTime.UtcNow, UserName, ChangeFlags.LogUndo);
                scp.ZeileInvalidiert();
            } else {
                Develop.Message(ErrorType.DevelopInfo, null, ImageCode.Skript, $"Parsen: {scp.Chain}\\Kein Zeilenupdate ({r.ReadableText()}, {r.Table?.Caption ?? "?"}), da Zeile aktuell ist.");
            }
        } else {
            return new DoItFeedback("Zeile konnte nicht angelegt werden", false);
        }

        return RowToObjectFeedback(newrow);
    }

    public override DoItFeedback DoIt(VariableCollection varCol, SplittedAttributesFeedback attvar, ScriptProperties scp) {
        var myTb = MyTable(scp);
        var cap = myTb?.Caption ?? "Unbekannt";

        var (allFi, failedReason, needsScriptFix) = FilterScriptCommand.ObjectToFilter(attvar.Attributes, 1, myTb, scp.ScriptName, true);
        if (allFi is null || !string.IsNullOrEmpty(failedReason)) { return new DoItFeedback($"Filter-Fehler: {failedReason}", needsScriptFix); }

        using (allFi) {
            var d = attvar.ValueNumGet(0);
            if (d < 7 && varCol.GetBoolean(KeyExtendend) == false) {
                return new DoItFeedback("Row() mit einem Intervall unter 7 Tagen ist nur mit Extended-Skripten erlaubt.", true);
            }

            return UniqueRow(allFi, d, $"Skript-Befehl: 'Row' der Tabelle {cap}, Skript {scp.ScriptName}", scp);
        }
    }

    #endregion
}