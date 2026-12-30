// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.Text;
using static BlueBasics.ClassesStatic.IO;

namespace BlueScript.ScriptCommands;

/// <summary>
/// Speichert den Text auf die Festplatte
/// </summary>
internal class SaveTextScriptCommand : ScriptCommand {

    #region Properties

    public override List<List<string>> Args => [[StringScriptVariable.ClassId], [StringScriptVariable.ClassId], [StringScriptVariable.ClassId]];
    public override string Command => "savetext";
    public override List<string> Constants => ["UTF8", "WIN1252"];
    public override ScriptCommandType ScriptCommandLevel => ScriptCommandType.LongTime;
    public override string Syntax => "SaveText(Filename, UTF8/WIN1252, Text);";

    #endregion

    #region Methods

    public override DoItFeedback DoIt(VariableCollection varCol, SplittedAttributesFeedback attvar, ScriptProperties scp) {

        #region  Dateinamen ermitteln (filn)

        var filn = attvar.ValueStringGet(0);
        var opr = CanCreateFile(filn);
        if (opr.IsFailed) { return new DoItFeedback(opr.FailedReason, true); }

        #endregion

        // UTF-8 enthält die Dateikennung, Windows-1252 keine.

        Encoding encoding;
        switch (attvar.ValueStringGet(1).ToUpperInvariant()) {
            case "UTF8":
                encoding = Encoding.UTF8;
                break;

            case "WIN1252":
                encoding = Win1252;
                break;

            default:
                return new DoItFeedback("Export-Format unbekannt.", true);
        }

        var result = WriteNewFile(filn, attvar.ValueStringGet(2), encoding);
        return result.IsFailed ? new DoItFeedback(result.FailedReason, true) : DoItFeedback.Null();
    }

    #endregion
}
