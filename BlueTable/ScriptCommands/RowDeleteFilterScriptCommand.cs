// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueScript.Classes;

namespace BlueScript.ScriptCommands;

/// <summary>
/// Löscht die gefilterten Zeilen und meldet Fehler.
/// </summary>
public class RowDeleteFilterScriptCommand : TableGenericScriptCommand {

    #region Properties

    public override List<List<string>> Args => [[FilterScriptVariable.ClassId]];

    public override string Command => "rowdeletefilter";

    public override LastArgMinCountTypeScriptCommand LastArgMinCount => LastArgMinCountTypeScriptCommand.MinOnce;

    public override string Returns => BoolScriptVariable.ClassId;
    public override ScriptCommandType ScriptCommandLevel => ScriptCommandType.LongTime;
    public override string Syntax => "RowDeleteFilter(Filter, ...)";

    #endregion

    #region Methods

    public override DoItFeedback DoIt(VariableCollection varCol, SplittedAttributesFeedback attvar, ScriptProperties scp) {
        var (filters, failedReason, needsScriptFix) = FilterScriptCommand.ObjectToFilter(attvar.Attributes, 0, MyTable(scp), scp.ScriptName, true);
        if (filters is null) { return new DoItFeedback($"Filter-Fehler: {failedReason}", needsScriptFix); }

        using (filters) {
            if (filters.Table is not { IsDisposed: false } tb) { return new DoItFeedback("Tabelle verworfen", false); }
            if (tb != MyTable(scp)) { return new DoItFeedback("Der Löschfilter gehört zu einer anderen Tabelle.", true); }
            if (!scp.ProduktivPhase) { return DoItFeedback.TestModusInaktiv(); }

            var load = filters.EnsureRowsCalculated(false, out var rows);
            if (load.IsFailed) { return new DoItFeedback($"Filter-Fehler: {load.FailedReason}", false); }
            if (BlockedRow(scp) is { } mr && rows.Contains(mr)) {
                return new DoItFeedback("Der Löschen-Befehl würde die eigene Zeile löschen. Evtl. RowDelete benutzen", false);
            }

            return new DoItFeedback(tb.Row.RemoveMatchingRows(rows, [.. filters], filters, "Script Command: RowDelete").FailedReason);
        }
    }

    #endregion
}
