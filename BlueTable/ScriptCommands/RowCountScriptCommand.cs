// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueScript.Classes;

namespace BlueScript.ScriptCommands;

/// <summary>
/// Zählt die Zeilen, die mit dem gegebenen Filter gefunden werden.
/// </summary>
public class RowCountScriptCommand : TableGenericScriptCommand {

    #region Properties

    public override List<List<string>> Args => [[FilterScriptVariable.ClassId]];
    public override string Command => "rowcount";
    public override LastArgMinCountTypeScriptCommand LastArgMinCount => LastArgMinCountTypeScriptCommand.MinOnce;
    public override bool MustUseReturnValue => true;
    public override string Returns => DoubleScriptVariable.ClassId;
    public override ScriptCommandType ScriptCommandLevel => ScriptCommandType.Standard;
    public override string Syntax => "RowCount(Filter, ...)";

    #endregion

    #region Methods

    public override DoItFeedback DoIt(VariableCollection varCol, SplittedAttributesFeedback attvar, ScriptProperties scp) {
        var (r, _, error) = FilterScriptCommand.FilterRows(attvar, 0, scp);
        if (error is not null) { return error; }

        return new DoItFeedback(r.Count);
    }

    #endregion
}
