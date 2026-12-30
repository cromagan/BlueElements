// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueScript.Classes;

namespace BlueScript.ScriptCommands;

/// <summary>
/// Erstellt für jeden KeyValue eine neue Zeile, sofern der Wert noch nicht in der ersten Spalte vorhanden ist.
/// Bereits vorhandene Zeilen werden zusammengefasst (maximal 5) und bei veraltetem AgeInDays invalidiert.
/// Die Werte des Filters werden zusätzlich gesetzt, leere KeyValues werden übersprungen.
/// </summary>
public class AddRowsScriptCommand : TableGenericScriptCommand {

    #region Properties

    public override List<List<string>> Args => [[TableScriptVariable.ClassId], [DoubleScriptVariable.ClassId], [ListOfStringsScriptVariable.ClassId], [FilterScriptVariable.ClassId]];
    public override string Command => "addrows";

    public override LastArgMinCountTypeScriptCommand LastArgMinCount => LastArgMinCountTypeScriptCommand.Optional;

    public override string Syntax => "AddRows(Table, AgeInDays, KeyValues, Filter, ...);";

    #endregion

    #region Methods

    public override DoItFeedback DoIt(VariableCollection varCol, SplittedAttributesFeedback attvar, ScriptProperties scp) {
        if (attvar.Attributes[0] is not TableScriptVariable vtb || vtb.ValueTable is not { IsDisposed: false } tb) { return new DoItFeedback("Tabelle nicht vorhanden", true); }

        var f = tb.IsGenericEditable(false);
        if (!string.IsNullOrEmpty(f)) { return new DoItFeedback($"Tabellensperre: {f}", false); }

        if (tb.Column.First is not { IsDisposed: false } c) { return new DoItFeedback("Erste Spalte nicht vorhanden", true); }

        if (!scp.ProduktivPhase) { return DoItFeedback.TestModusInaktiv(); }

        var myTb = MyTable(scp);
        var cap = myTb?.Caption ?? "Unbekannt";
        var d = attvar.ValueNumGet(1);
        var keys = attvar.ValueListStringGet(2).SortedDistinctList();

        if (keys.Count == 0) { return DoItFeedback.Null(); }
        var (filters, failedReason, needsScriptFix) = FilterScriptCommand.ObjectToFilter(attvar.Attributes, 3, myTb, scp.ScriptName, false);
        if (failedReason.Length > 0) { return new DoItFeedback($"Filter-Fehler: {failedReason}", needsScriptFix); }

        using var allFi = filters ?? new FilterCollection(tb, "AddRows");
        if (allFi.Table != tb) { return new DoItFeedback("Der Filter gehört zu einer anderen Tabelle.", true); }
        if (allFi[c] is not null) { return new DoItFeedback("Initialwert doppelt belegt", true); }

        var comment = $"Skript-Befehl: 'AddRows' der Tabelle {cap}, Skript {scp.ScriptName}";
        foreach (var thisKey in keys) {
            using var filter = new FilterItem(c, FilterType.Istgleich_GroßKleinEgal, thisKey);
            var added = allFi.Add(filter, ChangeFlags.None);
            if (added.IsFailed) { return new DoItFeedback(added.FailedReason, false); }

            var scx = RowScriptCommand.UniqueRow(allFi, d, comment, scp);
            if (scx.Failed) { return scx; }

            var removed = allFi.Remove(filter, ChangeFlags.None);
            if (removed.IsFailed) { return new DoItFeedback(removed.FailedReason, false); }
        }

        return DoItFeedback.Null();
    }

    #endregion
}