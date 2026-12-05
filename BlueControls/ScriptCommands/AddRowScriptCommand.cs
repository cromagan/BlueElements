// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.Editoren;
using BlueScript.Classes;
using BlueScript.Enums;
using BlueScript.ScriptVariables;

namespace BlueScript.ScriptCommands;

/// <summary>
/// Fügt eine neue Zeile zur Tabelle hinzu.
/// Text ist die Überschrift, die dem Benutzer angezeigt wird.
/// Suggestions ist eine Liste mit Vorschlägen für den Benutzer.
/// Existiert die Zeile bereits, wird der trotzdem der Bearbeiten Dialog geöffnet
/// Die eigene Zeile kann nur bearbeitet werden, wenn das Skript ReadOnly ist - wirft aber keinen Skriptfehler.
/// </summary>
public class AddRowScriptCommand : TableGenericScriptCommand {

    #region Properties

    public override List<List<string>> Args => [[TableScriptVariable.ClassId], [StringScriptVariable.ClassId], [ListOfStringsScriptVariable.ClassId]];
    public override string Command => "addrow";

    public override LastArgMinCountTypeScriptCommand LastArgMinCount => LastArgMinCountTypeScriptCommand.MinOnce;
    public override string Returns => RowScriptVariable.ClassId;
    public override ScriptCommandType ScriptCommandLevel => ScriptCommandType.ManipulatesUser;
    public override string Syntax => "AddRow(Table, Text, Suggestions);";

    #endregion

    #region Methods

    public override DoItFeedback DoIt(VariableCollection varCol, SplittedAttributesFeedback attvar, ScriptProperties scp) {
        if (attvar.Attributes[0] is not TableScriptVariable vtb || vtb.ValueTable is not { IsDisposed: false } tb) {
            return new DoItFeedback("Tabelle nicht vorhanden", true);
        }

        var f = tb.IsGenericEditable(false);
        if (!string.IsNullOrEmpty(f)) {
            return new DoItFeedback($"Tabellensperre: {f}", true);
        }

        var text = attvar.ValueStringGet(1);
        if (string.IsNullOrEmpty(text)) { text = "Neuer Eintrag:"; }

        var suggestions = attvar.ValueListStringGet(2);

        if (tb.Column.First is not ColumnItem colFirst) {
            return new DoItFeedback($"In der Tabelle '{tb.Caption}' fehlt die Angabe der ersten Spalte.", true);
        }

        if (tb.Column.ChunkValueColumn is ColumnItem chunk && chunk != colFirst) {
            return new DoItFeedback($"In der Tabelle '{tb.Caption}' wegen Chunks nicht möglich.", true);
        }

        text += $"\r\n\r\n<b>{colFirst.Caption}:";

        // Messagebox mit Text und Suggestions anzeigen
        var gewählt = InputBoxComboStyle.Show(text, colFirst, suggestions, true);

        gewählt = colFirst.AutoCorrect(gewählt, true);

        if (string.IsNullOrEmpty(gewählt)) {
            return new DoItFeedback("Eingabe durch Benutzer abgebrochen", false);
        }

        if (!scp.ProduktivPhase) { return DoItFeedback.TestModusInaktiv(); }

        if (tb.Row.ByFirstColumn(gewählt) is RowItem existingRow) {
            if (existingRow == BlockedRow(scp)) {
                MessageBox.Show("Wert bereits vorhanden,\r\bBearbeitung aktuell nicht möglich.", ImageCode.Warnung, "OK");
            } else {
                MessageBox.Show("Wert bereits vorhanden,\r\bBearbeitungsdialog wird geöffnet.", ImageCode.Information, "OK");
                existingRow.Edit(typeof(RowEditor), true);
            }

            return RowScriptCommand.RowToObjectFeedback(existingRow);
        }

        var newRow = tb.Row.Add(gewählt, "Method_AddRow");
        if (newRow is not { IsDisposed: false }) {
            return new DoItFeedback("Zeile konnte nicht erstellt werden", true);
        }

        newRow.Edit(typeof(RowEditor), true);
        return RowScriptCommand.RowToObjectFeedback(newRow);
    }

    #endregion
}
