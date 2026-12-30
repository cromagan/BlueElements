// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueBasics.Enums;
using BlueScript.ClassesStatic;
using System.Diagnostics;
using System.Text.RegularExpressions;

namespace BlueScript.Classes;

public class Script {

    #region Constructors

    public Script(VariableCollection? variablen, ScriptProperties scp) {
        NormalizedScriptText = string.Empty;

        Variables = variablen ?? [];

        //foreach (var thism in scp.AllowedMethods) {
        //    if (thism.Constants.Count > 0) {
        //        foreach (var thisValue in thism.Constants) {
        //            var varname = "c_" + thisValue.ToUpper().Replace(".", "_").Replace(" ", "_").Replace(":", "_").Replace("/", "_").Replace("\\", "_");

        //            var comment = string.Empty;
        //            if (Variables.Get(varname) is { IsDisposed: false } tmpvar) {
        //                comment = tmpvar.Comment;
        //                Variables.Remove(tmpvar);
        //            }
        //            if (!string.IsNullOrEmpty(comment)) { comment = comment + "\r\n"; }
        //            comment = comment + "Konstante aus " + thism.KeyName.ToUpper();

        //            Variables.Add(new String(varname, thisValue, true, comment));
        //        }
        //    }
        //}

        Properties = scp;
    }

    #endregion

    #region Delegates

    public delegate string AbortReason();

    #endregion

    #region Properties

    /// <summary>
    /// Globale, nicht persistierte Maximaldauer eines Skripts in Millisekunden.
    /// Skripte, deren geschätzte Dauer darüber liegt, werden in der Produktivphase nicht gestartet. 0 = unbegrenzt.
    /// </summary>
    public static long MaxDurationMs { get; set; } = 20 * 1000;

    public string NormalizedScriptText { get; private set; }
    public ScriptProperties Properties { get; }
    public string ScriptText { get; init; } = string.Empty;

    public VariableCollection Variables { get; }

    #endregion

    #region Methods

    /// <summary>
    /// Entfernt die Variablen Attribut0-9 und fügt diese mit neuen Werten hinzu.
    /// Wenn NULL übergeben wird, werden die vorhanden Variabelen NICHT verändert, aber auf 9 ergänzt
    /// </summary>
    /// <param name="vars"></param>
    /// <param name="args"></param>
    public static void AddAttributes(VariableCollection vars, List<string>? args) {
        if (args is not null) {
            // Attribute nur löschen, wenn neue vorhanden sind.
            // Ansonsten werden bei Try / If / For diese gelöscht
            vars.RemoveByCommentText("Attribut");
            for (var z = 0; z < args.Count; z++) {
                vars.Add(new StringScriptVariable("Attribut" + z, args[z], true, "Attribut"), ChangeFlags.None);
            }
        }

        if (args is { Count: >= 10 }) { return; }
        Span<char> nam = stackalloc char[9];
        "ATTRIBUT".AsSpan().CopyTo(nam);
        for (var z = args?.Count ?? 0; z < 10; z++) {
            nam[^1] = (char)('0' + z);
            if (vars.GetByKey(nam) is null) {
                vars.Add(new StringScriptVariable(nam.ToString(), string.Empty, true, "Attribut"), ChangeFlags.None);
            }
        }
    }

    public static DoItWithEndedPosFeedback CommandOrVarOnPosition(VariableCollection varCol, ScriptProperties scp, string scriptText, int pos, bool expectedvariablefeedback, string subname, int line) {

        #region  Einfaches Semikolon prüfen. Kann übrig bleiben, wenn eine Variable berechnet wurde, aber nicht verwendet wurde

        if (scriptText.Length > pos && scriptText[pos] == ';') {
            return new DoItWithEndedPosFeedback(false, pos + 1, false, false, string.Empty, null);
        }

        #endregion

        #region Bezeichner an Position extrahieren

        var idEnd = pos;
        while (idEnd < scriptText.Length && (char.IsAsciiLetterOrDigit(scriptText[idEnd]) || scriptText[idEnd] == '_')) {
            idEnd++;
        }

        #endregion
        #region Befehle prüfen und den ersten erfolgreichen Kandidaten ausführen

        DoItWithEndedPosFeedback? TryCommands(List<ScriptCommand> methods, bool checkPrefix) {
            DoItWithEndedPosFeedback? firstResult = null;
            foreach (var thisC in methods) {
                if (checkPrefix && !scriptText.AsSpan(pos).StartsWith(thisC.Command, StringComparison.OrdinalIgnoreCase)) { continue; }
                var f = thisC.CanDo(scriptText, pos, expectedvariablefeedback, subname, line);
                if (f.NeedsScriptFix) { return new DoItWithEndedPosFeedback(f.FailedReason, true); }
                if (!string.IsNullOrEmpty(f.FailedReason)) { continue; }

                // Passende Befehle sofort ausführen, bei Fehlern das erste Ergebnis behalten.
                var scx = thisC.DoIt(varCol, f, scp);
                if (!scx.NeedsScriptFix && string.IsNullOrEmpty(scx.FailedReason)) {
                    return new DoItWithEndedPosFeedback(scx, f.ContinueOrErrorPosition);
                }
                firstResult ??= new DoItWithEndedPosFeedback(scx, f.ContinueOrErrorPosition);
            }
            return firstResult;
        }

        List<ScriptCommand>? matchingMethods = null;
        if (idEnd > pos && scp.MethodLookup.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(scriptText.AsSpan(pos, idEnd - pos), out matchingMethods) &&
            TryCommands(matchingMethods, false) is { } result) { return result; }

        // Die Normalisierung verbindet z. B. „var“ direkt mit dem Variablennamen.
        if (TryCommands(scp.EmptyStartMethods, true) is { } prefixResult) { return prefixResult; }

        #endregion

        #region Variablen prüfen per Dictionary-Lookup

        if (!expectedvariablefeedback && idEnd > pos && idEnd + 1 < scriptText.Length) {
            var assignPos = -1;

            if (scriptText[idEnd] == '=') {
                assignPos = idEnd;
            } else if (scriptText[idEnd] == '[') {
                // Index-Zuweisung: NAME[INDEX] = WERT
                var (pose, _) = NextText(scriptText, idEnd, BracketSquareClose, false, false, Brackets);
                if (pose > idEnd && pose + 1 < scriptText.Length && scriptText[pose + 1] == '=') {
                    assignPos = pose + 1;
                }
            }

            if (assignPos > 0 && varCol.GetByKey(scriptText.AsSpan(pos, idEnd - pos)) is { } thisV) {
                var f = ScriptCommand.GetEnd(scriptText, assignPos, 1, ";");
                if (f.Failed) {
                    return new DoItWithEndedPosFeedback("Ende der Variableberechnung von '" + thisV.KeyName + "' nicht gefunden.", true);
                }

                var scx = ScriptCommand.VariablenBerechnung(varCol, scp, idEnd == assignPos ? thisV.KeyName : scriptText[pos..assignPos], f.NormalizedText, false);
                return new DoItWithEndedPosFeedback(scx, f.ContinuePosition);
            }
        }

        #endregion

        #region Prüfen für bessere Fehlermeldung, ob der Rückgabetyp falsch gesetzt wurde

        if (matchingMethods is not null) {
            foreach (var thisC in matchingMethods) {
                var f = thisC.CanDo(scriptText, pos, !expectedvariablefeedback, subname, line);
                if (f.NeedsScriptFix) {
                    return new DoItWithEndedPosFeedback(f.FailedReason, true);
                }

                if (string.IsNullOrEmpty(f.FailedReason)) {
                    if (expectedvariablefeedback) {
                        return new DoItWithEndedPosFeedback("Dieser Befehl hat keinen Rückgabewert: " + scriptText[pos..], true);
                    }

                    return new DoItWithEndedPosFeedback("Dieser Befehl hat einen Rückgabewert, der nicht verwendet wird: " + scriptText[pos..], true);
                }
            }
        }

        #endregion

        #region Prüfen für bessere Fehlermeldung, alle Befehle prüfen

        if (idEnd > pos && ScriptCommand.AllMethodByCommand.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(scriptText.AsSpan(pos, idEnd - pos), out var allCandidates)) {
            foreach (var thisC in allCandidates) {
                var f = thisC.CanDo(scriptText, pos, expectedvariablefeedback, subname, line);
                if (string.IsNullOrEmpty(f.FailedReason)) {
                    return new DoItWithEndedPosFeedback("Dieser Befehl kann in diesen Skript nicht verwendet werden.", true);
                }
            }
        }

        #endregion

        var bef = (scriptText[pos..] + "¶").SplitBy("¶");

        return new DoItWithEndedPosFeedback("Kann nicht geparsed werden: " + bef[0], true);
    }

    /// <summary>
    /// Normalisiert den übergebenen Skript-Text. Das OperationResult.Value
    /// enthält bei Erfolg den normalisierten Text, andernfalls wird in
    /// OperationResult.FailedReason der Grund angegeben.
    /// </summary>
    public static OperationResult NormalizedText(string script) => script.RemoveEscape().NormalizedText(false, true, false, true, '¶');

    /// <summary>
    /// Liefert True, wenn der Skript-Text einen Befehl benutzt, der den Benutzer stört
    /// (Skript-Stufen ManipulatesUser und GUI). Der Text wird vor der Prüfung
    /// normalisiert; ein Treffer im Text-Literal kann fälschlich zählen.
    /// </summary>
    public static bool HasGuiCommands(string scriptText) {
        var nr = NormalizedText(scriptText);
        if (nr.IsFailed) { return false; }

        var normalized = nr.Value as string ?? string.Empty;
        if (normalized.Length == 0) { return false; }

        foreach (var thisC in ScriptCommand.AllMethods.Instances) {
            // Special (break/return) stört nicht und zählt nicht mit.
            if (thisC.ScriptCommandLevel is not (ScriptCommandType.ManipulatesUser or ScriptCommandType.GUI)) { continue; }

            if (normalized.IndexOfWord(thisC.CommandStart, 0, RegexOptions.IgnoreCase) >= 0) { return true; }
        }

        return false;
    }

    public static ScriptEndedFeedback Parse(VariableCollection varCol, ScriptProperties scp, string normalizedScriptText, int lineadd, string subname, AbortReason? abort) {
        var ifFound = scp.MethodLookup.ContainsKey("if");
        var stringFound = varCol.GetByKey("Attribut0") is StringScriptVariable || varCol.Any(thisV => thisV is StringScriptVariable);

        if (!ifFound || !stringFound) {
            return new ScriptEndedFeedback("Interner Fehler: Programm nicht korrekt gestartet, bitte neu starten!", false, false, scp.ScriptName);
        }

        var pos = 0;
        var line = lineadd + 1;

        Develop.Message(ErrorType.DevelopInfo, null, ImageCode.Skript, $"Parsen: {scp.Chain} START");

        var start = abort is null ? 0 : Stopwatch.GetTimestamp();

        do {
            if (pos >= normalizedScriptText.Length) {
                Develop.Message(ErrorType.DevelopInfo, null, ImageCode.Skript, $"Parsen: {scp.Chain}\\[{pos + 1}] ENDE (Regulär)");

                return new ScriptEndedFeedback(varCol, subname, line, false, false, false, string.Empty, null);
            }

            if (normalizedScriptText[pos] == '¶') {
                pos++;
                line++;
            } else {
                var previousPos = pos; // Beginn des aktuellen Befehls
                var scx = CommandOrVarOnPosition(varCol, scp, normalizedScriptText, pos, false, subname, line);
                if (scx.Failed) {
                    // Echte Ausführung: Bei jedem Fehler stoppen.
                    // Kommt der Fehler aus einem verschachtelten Block (if/foreach/do),
                    // hat scx bereits die korrekte innere Zeile — diese hat Vorrang
                    // vor der Zeile des äußeren Befehls (z.B. des if-Schlüsselworts).
                    var errorLine = scx.Line > 0 ? scx.Line : line;
                    Develop.Message(ErrorType.DevelopInfo, null, ImageCode.Skript, $"Parsen: {scp.Chain}\\[{pos + 1}] ENDE, da nicht erfolgreich {scx.FailedReason}");
                    return new ScriptEndedFeedback(varCol, subname, errorLine, scx.NeedsScriptFix, false, false, scx.FailedReason, null);
                }

                pos = scx.Position;

                // Jeder Befehl muss den Parser voranbringen.
                if (pos <= previousPos || pos > normalizedScriptText.Length) {
                    Develop.Message(ErrorType.DevelopInfo, null, ImageCode.Skript, $"Parsen: {scp.Chain}\\[{pos + 1}] FEHLER - Ungültige Parsing-Position");
                    return new ScriptEndedFeedback(varCol, subname, line, true, false, false, "Parsing-Fehler: Ungültige Position", null);
                }

                line += normalizedScriptText.AsSpan(previousPos, pos - previousPos).Count('¶');
                if (scx.BreakFired) {
                    Develop.Message(ErrorType.DevelopInfo, null, ImageCode.Skript, $"Parsen: {scp.Chain}\\[{pos + 1}] BREAK");
                    return new ScriptEndedFeedback(varCol, subname, line, false, true, false, string.Empty, null);
                }

                if (scx.ReturnFired) {
                    Develop.Message(ErrorType.DevelopInfo, null, ImageCode.Skript, $"Parsen: {scp.Chain}\\[{pos + 1}] RETURN");
                    return new ScriptEndedFeedback(varCol, subname, line, false, false, true, string.Empty, scx.ReturnValue);
                }
            }

            if (abort is not null && Stopwatch.GetElapsedTime(start).TotalMilliseconds > 2000) {
                start = Stopwatch.GetTimestamp();
                var f = abort();

                if (!string.IsNullOrEmpty(f)) {
                    Develop.Message(ErrorType.DevelopInfo, null, ImageCode.Skript, $"Parsen: {scp.Chain}\\[{pos + 1}] Abbruch: {f}");
                    return new ScriptEndedFeedback(varCol, subname, line, false, false, false, f, null);
                }
            }
        } while (true);
    }

    public ScriptEndedFeedback Parse(int lineadd, string subname, AbortReason? abort) {
        if (NormalizedScriptText.Length == 0 && ScriptText.Length != 0) {
            var nr = NormalizedText(ScriptText);
            if (nr.IsFailed) { return new ScriptEndedFeedback(nr.FailedReason, false, true, subname); }
            NormalizedScriptText = nr.Value as string ?? string.Empty;
        }
        return Parse(Variables, Properties, NormalizedScriptText, lineadd, subname, abort);
    }

    #endregion
}
