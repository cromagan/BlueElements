// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueScript.Classes;

namespace BlueScript.ScriptCommands;

/// <summary>
/// Lädt alle verlinkte Zellen mit dem aktuellsten Wert in den Variablen-Speicher.
/// Vorherige Variablen, die über den Befehl geladen wurden, werden gelöscht.
/// </summary>
public class ImportLinkedScriptCommand : TableGenericScriptCommand {

    #region Properties

    public override string Command => "importlinked";
    public override ScriptCommandType ScriptCommandLevel => ScriptCommandType.LongTime;
    public override string Syntax => "ImportLinked();";

    #endregion

    #region Methods

    public override DoItFeedback DoIt(VariableCollection varCol, SplittedAttributesFeedback attvar, ScriptProperties scp) {
        var t = "Befehl: ImportLinked";

        varCol.RemoveByCommentText(t);

        #region  Meine Zeile ermitteln (r)

        var r = BlockedRow(scp);
        if (r?.Table is not { IsDisposed: false } tb) { return new DoItFeedback("Zeilenfehler!", true); }

        #endregion

        foreach (var thisColumn in tb.Column) {
            if (thisColumn.IsDisposed) { continue; }

            if (thisColumn.RelationType != RelationType.CellValues) { continue; }

            var linkedTable = thisColumn.LinkedTable;
            if (linkedTable is not { IsDisposed: false }) { return new DoItFeedback($"Verlinkte Tabelle in der Spalte '{thisColumn.KeyName}' nicht vorhanden", true); }

            //if (!linkedTable.AreScriptsExecutable()) { return new DoItFeedback("In der Tabelle '" + linkedTable.Caption + "' sind die Skripte defekt", false); }

            var targetColumn = linkedTable.Column[thisColumn.ColumnKeyOfLinkedTable];
            if (targetColumn is null) { return new DoItFeedback($"Die verlinkte Spalte {thisColumn.ColumnKeyOfLinkedTable} ist in der Zieltabelle {linkedTable.Caption} nicht vorhanden. Auslösende Spalte: {thisColumn.KeyName}", true); }

            var result = CellCollection.GetFilterFromLinkedCellData(linkedTable, thisColumn, r, varCol);
            using var fc = result.Value as FilterCollection;
            if (result.IsFailed || fc is null) { return new DoItFeedback($"Berechnungsfehler im Tabellekopf von '{tb.Caption}' der verlinkten Zellen: {result.FailedReason}", true); }

            // LastUsed-Stempel: Lange Importläufe dürfen den Ziel-Chunk nicht aus
            // dem 2-Minuten-Refresh-Fenster von RefreshLoadedChunks fallen lassen.
            linkedTable.TouchChunk(fc.ChunkVal);

            var load = fc.EnsureRowsCalculated(false, out var rows);
            if (load.IsFailed) { return new DoItFeedback(load.FailedReason, false); }
            if (rows.Count is > 1 and < 6) {
                // Mehrere Treffer sind Zeilen-Duplikate. Wie im Zeilenbereinigungs-Dialog
                // (RowCleanUp) leere Zellen füllen und die Gruppe auf eine Zeile
                // reduzieren — ohne Rückfragen. Danach das Ergebnis neu prüfen.
                var combined = linkedTable.Row.Combine(rows, ChangeFlags.UserCommand);
                if (combined.IsFailed) { return new DoItFeedback(combined.FailedReason, false); }
                var removed = linkedTable.Row.RemoveYoungest(rows, true, ChangeFlags.UserCommand, "Zeilen-Duplikate beim LinkedCell-Import reduziert");
                if (removed.IsFailed) { return new DoItFeedback(removed.FailedReason, false); }

                fc.Invalidate_FilteredRows();
                load = fc.EnsureRowsCalculated(false, out rows);
                if (load.IsFailed) { return new DoItFeedback(load.FailedReason, false); }
                if (rows.Count > 1) { return new DoItFeedback($"Suchergebnis der Spalte '{thisColumn.KeyName}' der Tabelle '{linkedTable.Caption}' liefert weiterhin mehrere Ergebnisse.", false); }
            }

            var v = RowItem.CellToVariable([], targetColumn, rows.Count == 1 ? rows[0] : null, true, false);
            v ??= new UnknownScriptVariable("xxx");
            v.KeyName = "Linked_" + thisColumn.KeyName;
            v.Comment = t;
            varCol.Add(v, ChangeFlags.None);
        }

        return DoItFeedback.Null();
    }

    #endregion
}
