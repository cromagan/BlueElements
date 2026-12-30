// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

namespace BlueScript.ScriptCommands;

/// <summary>
/// Erstellt eine neue Variable, der Typ wird automatisch bestimmt.
/// </summary>
internal class VarScriptCommand : ScriptCommand {

    #region Fields

    public const string CommandText = "var";

    #endregion

    #region Properties

    public override List<List<string>> Args => [[ScriptVariable.Any_Plain]];
    public override string Command => "var";
    public override string StartSequence => string.Empty;
    public override string Syntax => "var VariablenName = Wert;";

    #endregion

    #region Methods

    public override DoItFeedback DoIt(VariableCollection varCol, CanDoFeedback infos, ScriptProperties scp) {
        if (string.IsNullOrEmpty(infos.AttributText)) { return new DoItFeedback("Kein Text angekommen.", true); }

        var pos = infos.AttributText.IndexOf('=');
        if (pos < 1) { return new DoItFeedback("Fehler mit = - Zeichen", true); }
        return VariablenBerechnung(varCol, scp, infos.AttributText[..pos], infos.AttributText[(pos + 1)..], true);
    }

    public override DoItFeedback DoIt(VariableCollection varCol, SplittedAttributesFeedback attvar, ScriptProperties scp) {
        // Dummy überschreibung.
        // Wird niemals aufgerufen, weil die andere DoIt Routine überschrieben wurde.

        Develop.DebugPrint_NichtImplementiert(true);
        return DoItFeedback.Falsch();
    }

    #endregion
}
