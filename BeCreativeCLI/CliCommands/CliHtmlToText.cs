// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueScript.Classes;
using BlueScript.ScriptCommands;
using BlueScript.ScriptVariables;

namespace BeCreativeCLI.CliCommands;

/// <summary>Wandelt formatierten Zelltext für Skripte ohne grafische Oberfläche in Klartext um.</summary>
internal sealed class CliHtmlToText : ScriptCommand {

    public override List<List<string>> Args => [[StringScriptVariable.ClassId]];
    public override string Command => "stringhtmltoascii";
    public override bool MustUseReturnValue => true;
    public override string Returns => StringScriptVariable.ClassId;
    public override string Syntax => "StringHTMLToAscii(String)";

    public override DoItFeedback DoIt(VariableCollection varCol, SplittedAttributesFeedback attvar, ScriptProperties scp) {
        var text = attvar.ValueStringGet(0).Replace("<sk>", ";", StringComparison.OrdinalIgnoreCase);
        // Vergleiche wie 2 < 3 und 4 > 1 erhalten. Kodierte Zeichen erst nach den Tags auflösen.
        text = HtmlBareLowerThanRegex().Replace(text, "&lt;");
        text = HtmlBreakTagRegex().Replace(text, "\r").RemoveXmlTags();
        return new(System.Net.WebUtility.HtmlDecode(text).ReplaceLineEndings("\r"));
    }
}
