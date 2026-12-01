// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueScript.Classes;
using System.Diagnostics;

namespace BlueScript.ScriptCommands;

/// <summary>
/// Ruft eine Subroutine auf.
/// Variablen aus der Hauptroutine können in der Subroutine geändert werden und werden zurück gegeben.
/// </summary>
internal class CallScriptCommand : TableGenericScriptCommand {

    #region Properties

    public override List<List<string>> Args => [[StringScriptVariable.ClassId], [StringScriptVariable.ClassId]];

    public override string Command => "call";

    public override LastArgMinCountTypeScriptCommand LastArgMinCount => LastArgMinCountTypeScriptCommand.Optional;

    public override string Returns => StringScriptVariable.ClassId;

    public override string Syntax => "Call(SubName, Attribut0, ...);";

    #endregion

    #region Methods

    public override DoItFeedback DoIt(VariableCollection varCol, SplittedAttributesFeedback attvar, ScriptProperties scp) {
        if (MyTable(scp) is not { IsDisposed: false } myTb) { return DoItFeedback.InternerFehler(); }

        var vs = attvar.ValueStringGet(0);

        var script = myTb.EventScript.GetByKey(vs, StringComparison.OrdinalIgnoreCase);
        if (script is null) { return new DoItFeedback("Skript nicht vorhanden: " + vs, true); }

        var newat = script.Attributes();
        foreach (var thisAt in scp.ScriptAttributes) {
            if (!newat.Contains(thisAt)) {
                return new DoItFeedback("Aufzurufendes Skript hat andere Bedingungen, " + thisAt + " fehlt.", true);
            }
        }

        var nr = Script.NormalizedText(script.Script);
        if (nr.IsFailed) {
            return new DoItFeedback("Fehler in Unter-Skript " + vs + ": " + nr.FailedReason, true);
        }
        var f = nr.Value as string ?? string.Empty;

        #region Attributliste erzeugen

        var a = new List<string>();
        for (var z = 1; z < attvar.Attributes.Count; z++) {
            if (attvar.Attributes[z] is StringScriptVariable vs1) { a.Add(vs1.ValueString); }
        }

        #endregion

        //Diese Routine kann nicht benutzt werden, weil sie die Zeilenvariableen neu erstellt
        //        var scx = myDb.ExecuteScript(null, vs, scp.ProduktivPhase, null, a, true, true);

        var sw = Stopwatch.StartNew();

        var scx = CallByFilenameScriptCommand.CallSub(varCol, scp, f, 0, vs, null, a, vs);
        myTb.UpdateScript(script, scx, scp.DebugOutput, sw, null, scx.Variables?.GetBoolean(KeyExtendend) ?? false, scp.ProduktivPhase, !scp.ProduktivPhase, scp.InvalidierteZeilen);
        scx.ConsumeBreakAndReturn();// Aus der Subroutine heraus dürden keine Breaks/Return erhalten bleiben
        if (scx.NeedsScriptFix) {
            return new DoItFeedback($"Unterskript '{script.KeyName}':\r\n{scx.ProtocolText}", true);
        }
        return scx;
    }

    #endregion
}
