// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueScript.Classes;

namespace BlueScript.ScriptCommands;

/// <summary>
/// Importiert den Inhalt, der als CSV vorliegen muss, in die Tabelle.
/// </summary>
internal class ImportCsvScriptCommand : TableGenericScriptCommand {

    #region Properties

    public override List<List<string>> Args => [[StringScriptVariable.ClassId], [StringScriptVariable.ClassId]];
    public override string Command => "importcsv";
    public override ScriptCommandType ScriptCommandLevel => ScriptCommandType.LongTime;
    public override string Syntax => "ImportCSV(CSVText, Separator);";

    #endregion

    #region Methods

    public override DoItFeedback DoIt(VariableCollection varCol, SplittedAttributesFeedback attvar, ScriptProperties scp) {
        if (MyTable(scp) is not { IsDisposed: false } tb) { return new DoItFeedback($"Import nur aus einer Datenbank heraus möglich.", true); }

        if (BlockedRow(scp) is not null) { return new DoItFeedback($"Import in einem Zeilenskript nicht möglich.", false); }

        var txt = attvar.ValueStringGet(0);
        var sep = attvar.ValueStringGet(1);

        var f = tb.IsGenericEditable(false);
        if (!string.IsNullOrEmpty(f)) { return new DoItFeedback($"Tabellensperre: {f}", false); }

        if (!scp.ProduktivPhase) { return DoItFeedback.TestModusInaktiv(); }

        // Vor dem Import die Duplikate der Unique-Definitionen reparieren;
        // ohne Rückfrage wird bei mehr als 5 gleichen Zeilen abgebrochen.
        if (!RowCollection.RepairUniques(tb, true, 5, false, null, null)) {
            return new DoItFeedback("Import abgebrochen: Die Zeilen verletzen eine Unique-Definition und konnten nicht automatisch repariert werden.", false);
        }

        // Import erzeugt viele Add- und CellSet-Aufrufe; jede Änderung wird
        // journiert (ChangeFlags.UserCommand in CsvHelper), ReloadViews frischt
        // die Ansichten einmalig am Ende auf.
        string sx;
        sx = tb.ImportCsv(txt, true, sep, false, false);

        if (string.IsNullOrEmpty(sx)) { tb.ReloadViews(); }

        return string.IsNullOrEmpty(sx) ? DoItFeedback.Null() : new DoItFeedback(sx, true);
    }

    #endregion
}