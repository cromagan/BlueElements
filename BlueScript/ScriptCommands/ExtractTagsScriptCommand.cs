// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

namespace BlueScript.ScriptCommands;

/// <summary>
/// Extrahiert aus dem gegebenen String oder Liste die Schlagwörter und erstellt neue String-Variablen.
/// Das zweite Attribut dient als Erkennungszeichen, welche das Ende eine Schlagwortes angibt. Zuvor extrahierte Variablen werden wieder entfernt.
/// Beispiel: ExtractTags("Farbe: Blau", ":"); erstellt eine neue Variable 'extracted_farbe' mit dem Inhalt 'Blau'
/// </summary>
internal class ExtractTagsScriptCommand : ScriptCommand {

    #region Properties

    public override List<List<string>> Args => [[StringScriptVariable.ClassId, ListOfStringsScriptVariable.ClassId], [StringScriptVariable.ClassId]];
    public override string Command => "extracttags";

    public override string Syntax => "ExtractTags(String, Delemiter);";

    #endregion

    #region Methods

    public override DoItFeedback DoIt(VariableCollection varCol, SplittedAttributesFeedback attvar, ScriptProperties scp) {
        const string comment = "Mit dem Befehl 'ExtractTags' erstellt";
        varCol.RemoveByCommentText(comment);

        var tags = new List<string>();
        if (attvar.Attributes[0] is StringScriptVariable vs) {
            tags.Add(vs.ValueString);
        } else if (attvar.Attributes[0] is ListOfStringsScriptVariable vl) {
            tags.AddRange(vl.ValueList);
        }

        foreach (var thisw in tags) {
            var x = thisw.SplitBy(attvar.ValueStringGet(1));

            if (x.Length == 2) {
                var vn = x[0].ToLowerInvariant().ReduceToChars(AllowedCharsVariableName);
                var thisv = x[1].Trim();
                if (!string.IsNullOrEmpty(vn) && !string.IsNullOrEmpty(thisv)) {
                    varCol.Add(new StringScriptVariable("extracted_" + vn, thisv, true, comment));
                }
            }
        }

        return DoItFeedback.Null();
    }

    #endregion
}
