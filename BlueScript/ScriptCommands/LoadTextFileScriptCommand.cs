// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueBasics.Enums;

using System.Text;

namespace BlueScript.ScriptCommands;

/// <summary>
/// Lädt die angegebene Textdatei aus dem Dateisystem.
/// </summary>
internal class LoadTextFileScriptCommand : ScriptCommand {

    #region Properties

    public override List<List<string>> Args => [[StringScriptVariable.ClassId], [StringScriptVariable.ClassId]];
    public override string Command => "loadtextfile";
    public override List<string> Constants => ["UTF8", "WIN1252"];
    public override bool MustUseReturnValue => true;
    public override string Returns => StringScriptVariable.ClassId;
    public override ScriptCommandType ScriptCommandLevel => ScriptCommandType.LongTime;
    public override string Syntax => "LoadTextFile(Filename, UTF8/WIN1252)";

    #endregion

    #region Methods

    public override DoItFeedback DoIt(VariableCollection varCol, SplittedAttributesFeedback attvar, ScriptProperties scp) {
        var filen = attvar.ValueStringGet(0);

        if (filen.FileType() is not FileFormat.Textdocument and not FileFormat.CSV) {
            return new DoItFeedback("Datei ist kein Textformat: " + filen, true);
        }

        var read = IO.ReadAllBytes(filen, 10);
        if (read.IsFailed || read.Value is not byte[] bytes) {
            return new DoItFeedback(read.FailedReason == IO.FileMissing
                ? "Datei nicht gefunden: " + filen
                : $"Datei konnte nicht geladen werden: {filen} ({read.FailedReason})", true);
        }

        try {
            string importText;
            switch (attvar.ValueStringGet(1).ToUpperInvariant()) {
                case "UTF8":
                    importText = IO.DecodeText(bytes, Encoding.UTF8);
                    break;

                case "WIN1252":
                    importText = IO.DecodeText(bytes, Win1252);
                    break;

                default:
                    return new DoItFeedback("Import-Format unbekannt.", true);
            }

            return new DoItFeedback(importText);
        } catch {
            return new DoItFeedback("Datei konnte nicht geladen werden: " + filen, true);
        }
    }

    #endregion
}
