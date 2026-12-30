// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueScript.Classes;
using BlueScript.Enums;
using BlueScript.ScriptVariables;
using BlueTable.ClassesStatic;
using static BlueBasics.ClassesStatic.IO;

namespace BlueScript.ScriptCommands;

/// <summary>
/// Exportiert die Tabelle im angegeben Format.
/// </summary>
internal class ExportScriptCommandsScriptCommand : TableGenericScriptCommand {

    #region Properties

    public override List<List<string>> Args => [[StringScriptVariable.ClassId], [StringScriptVariable.ClassId], [StringScriptVariable.ClassId], [FilterScriptVariable.ClassId]];

    public override string Command => "export";

    public override List<string> Constants => ["CSV"];

    public override LastArgMinCountTypeScriptCommand LastArgMinCount => LastArgMinCountTypeScriptCommand.MinOnce;

    public override ScriptCommandType ScriptCommandLevel => ScriptCommandType.LongTime;

    public override string Syntax => "Export(Filename, CSV/BDB, AnsichtName, Filter, ...);";

    #endregion

    #region Methods

    public override DoItFeedback DoIt(VariableCollection varCol, SplittedAttributesFeedback attvar, ScriptProperties scp) {
        if (MyTable(scp) is not { IsDisposed: false } myTb) { return DoItFeedback.InternerFehler(); }

        #region  Filter ermitteln (allfi)

        var filter = FilterScriptCommand.ObjectToFilter(attvar.Attributes, 3, myTb, scp.ScriptName, true);
        using var allFi = filter.allFi;
        if (allFi is null) { return new DoItFeedback($"Filter-Fehler: {filter.failedReason}", filter.needsScriptFix); }

        #endregion

        #region  Tabelle prüfen

        if (allFi.Table != myTb) { return new DoItFeedback("Tabellenfehler!", true); }
        if (!myTb.LoadTableRows(false, -1)) {
            return new DoItFeedback("Tabelle konnte nicht aktualisiert werden.", true);
        }

        var load = allFi.EnsureRowsCalculated(false, out var r);
        if (load.IsFailed) { return new DoItFeedback(load.FailedReason, false); }

        #endregion

        #region  Ansicht ermitteln (cu)

        var cu = myTb.ColumnArrangements.GetByKey(attvar.ValueStringGet(2));
        if (cu is null && myTb.ColumnArrangements.Count > 0) { cu = myTb.ColumnArrangements[0]; }

        if (cu is null) { return new DoItFeedback("Ansicht-Fehler!", true); }

        #endregion

        #region  Dateinamen ermitteln (filn)

        var filn = attvar.ValueStringGet(0);
        var opr = CanCreateFile(filn);
        if (opr.IsFailed) { return new DoItFeedback(opr.FailedReason, true); }

        #endregion

        if (!scp.ProduktivPhase) { return DoItFeedback.TestModusInaktiv(); }

        try {
            switch (attvar.ValueStringGet(1).ToUpperInvariant()) {
                case "CSV":
                    var t = CsvHelper.ExportCsv(myTb, FirstRow.ColumnInternalName, cu.ListOfUsedColumn(), r);
                    if (string.IsNullOrEmpty(t)) { return new DoItFeedback("Fehler beim Erzeugen der Daten.", true); }
                    if (allFi.EnsureRowsCalculated(false, out var current).IsFailed || !ReferenceEquals(current, r)) {
                        return new DoItFeedback("Die Zeilenauswahl wurde während des Exports geändert.", false);
                    }
                    var result = WriteNewFile(filn, t, Win1252);
                    if (result.IsFailed) { return new DoItFeedback(result.FailedReason, true); }
                    break;

                //case "HTML":
                //case "HTM":
                //    if (!db.Export_HTML(filn, cu, r, false)) { return new DoItFeedback(ld, "Fehler beim Erzeugen der Datei."); }
                //    break;

                default:
                    return new DoItFeedback("Export-Format unbekannt.", true);
            }
        } catch {
            return new DoItFeedback("Allgemeiner Fehler beim Erzeugen der Daten.", true);
        }

        return DoItFeedback.Null();
    }

    #endregion
}
