// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueBasics.Enums;
using System.Text;
using static BlueBasics.ClassesStatic.IO;

namespace BlueScript.ScriptCommands;

/// <summary>
/// Ruft eine Subroutine auf. Diese muss auf der Festplatte im UTF8-Format gespeichert sein.
/// Variablen aus der Hauptroutine können in der Subroutine geändert werden und werden zurück gegeben.
/// Das Unter-Skript wird eine Skript-Stufe tiefer ausgeführt (Verschachtelungslimit: 10).
/// </summary>
public class CallByFilenameScriptCommand : ScriptCommand {

    #region Properties

    public override List<List<string>> Args => [[StringScriptVariable.ClassId], [StringScriptVariable.ClassId]];
    public override string Command => "callbyfilename";

    public override LastArgMinCountTypeScriptCommand LastArgMinCount => LastArgMinCountTypeScriptCommand.Optional;

    public override string Returns => StringScriptVariable.ClassId;
    public override ScriptCommandType ScriptCommandLevel => ScriptCommandType.Sub;
    public override string Syntax => "CallByFilename(Filename, Attribute0, ...);";

    #endregion

    #region Methods

    /// <summary>
    ///
    /// </summary>
    /// <param name="scp"></param>
    /// <param name="normalizedscripttext">Der Scripttext, der ausgeführt werden soll. Bereits standardisiert</param>
    /// <param name="lineadd">Zb. bei einer Do Schleife, die Zeile, in der das Do steht. Bei Scripten aus dem Dateisytem 0</param>
    /// <param name="subname">Zb. bei einer Do Schleife, der Subname des äußeren Skripts. Bei Scripten aus dem Dateisystem dessen Name</param>
    /// <param name="addMe"></param>
    /// <param name="varCol"></param>
    /// <param name="args"></param>
    /// <param name="chainlog"></param>
    /// <returns></returns>
    public static ScriptEndedFeedback CallSub(VariableCollection varCol, ScriptProperties scp, string normalizedscripttext, int lineadd, string subname, List<ScriptVariable>? addMe, List<string>? args, string chainlog) {
        if (scp.Stufe > 10) {
            return new ScriptEndedFeedback("'" + subname + "' kann nicht aufgerufen werden: Die maximale Skript-Stufe von 10 ist erreicht. Eine Skript-Stufe ist jede Verschachtelungsebene, z.B. ein If- oder ForEach-Block bzw. ein Unter-Skript-Aufruf.", false, true, subname);
        }

        var scp2 = new ScriptProperties(scp, scp.AllowedMethods, scp.Stufe + 1, $"{scp.Chain}\\[{lineadd + 1}] {chainlog}");

        var tmpv = new VariableCollection(varCol, (addMe?.Count ?? 0) + (args?.Count ?? 0));
        if (addMe is not null) {
            foreach (var thisV in addMe) {
                if (tmpv.Contains(thisV.KeyName)) { tmpv.Remove(thisV.KeyName, ChangeFlags.None, string.Empty); }
                tmpv.Add(thisV, ChangeFlags.None);
            }
        }
        Script.AddAttributes(tmpv, args); // Args übergeben, weil es auch keine neuen sein dürfen

        var scx = Script.Parse(tmpv, scp2, normalizedscripttext, lineadd, subname, null);

        if (scx.Failed) {
            // Beim Abbruch sollen die aktuellen Variablen angezeigt werden
            varCol.Clear("Variablen nach Skript-Abbruch wiederhergestellt");
            varCol.AddRange(tmpv);
        } else {

            #region Kritische Variablen Disposen

            foreach (var thisVar in tmpv) {
                if (thisVar.Collection == tmpv && varCol.GetByKey(thisVar.KeyName) is null) {
                    thisVar.DisposeContent();
                }
            }

            #endregion
        }

        return scx;
    }

    public override DoItFeedback DoIt(VariableCollection varCol, SplittedAttributesFeedback attvar, ScriptProperties scp) {
        var file = attvar.ValueStringGet(0);

        if (!file.IsValidFilepathAndName()) {
            file = varCol.GetString("AssetFolder") + file;
        }

        if (!file.IsValidFilepathAndName()) {
            return new DoItFeedback($"Nicht als Datei erkannt: {file} ", true);
        }

        var read = ReadAllBytes(file, 10);
        if (read.IsFailed || read.Value is not byte[] bytes) {
            return new DoItFeedback(read.FailedReason == FileMissing
                ? $"Datei nicht gefunden: {file}"
                : $"Fehler beim Lesen der Datei {file}: {read.FailedReason}", true);
        }

        var nr = Script.NormalizedText(DecodeText(bytes, Encoding.UTF8));
        if (nr.IsFailed) {
            return new DoItFeedback($"Fehler in Datei {file}: {nr.FailedReason}", true);
        }
        var scripttxt = nr.Value as string ?? string.Empty;
        var name = file.FileNameWithSuffix();
        var scx = CallSub(varCol, scp, scripttxt, 0, name, null, attvar.StringArguments(1), name);
        scx.ConsumeBreakAndReturn();// Aus der Subroutine heraus dürden keine Breaks/Return erhalten bleiben
        if (scx.NeedsScriptFix) {
            return new DoItFeedback($"Unterskript '{name}':\r\n{scx.ProtocolText}", true);
        }
        return scx;
    }

    #endregion
}