// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

namespace BlueScript.Classes;

/// <summary>
/// Eigenständige Vorab-Prüfung eines Skript-Textes. Wird vor der
/// Test-Ausführung aufgerufen, um:
/// <list type="bullet">
///   <item>Alle <c>var</c>-Deklarationen zu ermitteln und die
///   Variablennamen zu sammeln.</item>
///   <item>Einen einfachen Syntax-Check durchzuführen: Welche
///   Befehle können nicht geparsed werden?</item>
/// </list>
/// Variablen-Deklarationen lösen niemals einen Fehler aus (nur
/// Protokoll-Einträge), da Variablen zur Laufzeit erzeugt werden
/// können (z.B. durch ImportLinked). Syntaktisch fehlerhafte
/// Methodenaufrufe verhindern die Ausführung.
/// </summary>
public static class ScriptPreCheck {

    #region Methods

    /// <summary>
    /// Prüft den übergebenen Skript-Text mit allen registrierten Methoden.
    /// </summary>
    public static ScriptPreCheckResult Check(string scriptText) => Check(scriptText, ScriptCommand.AllMethods.Instances);

    /// <summary>
    /// Prüft den übergebenen Skript-Text mit den übergebenen Methoden.
    /// </summary>
    public static ScriptPreCheckResult Check(string scriptText, IEnumerable<ScriptCommand> availableMethods) {
        var result = new ScriptPreCheckResult();

        var methodList = availableMethods as IList<ScriptCommand> ?? availableMethods.ToList();

        var lookup = new Dictionary<string, List<ScriptCommand>>(StringComparer.OrdinalIgnoreCase);
        var emptyStartMethods = new List<ScriptCommand>();
        foreach (var m in methodList) {
            if (!lookup.TryGetValue(m.Command, out var list)) {
                list = [];
                lookup[m.Command] = list;
            }
            list.Add(m);

            if (m.StartSequence == string.Empty) { emptyStartMethods.Add(m); }
        }

        var nr = Script.NormalizedText(scriptText);
        if (nr.IsFailed) {
            result.SyntaxErrors.Add(nr.FailedReason);
            return result;
        }

        var normalized = (nr.Value as string) ?? string.Empty;
        CheckInternal(normalized, lookup, emptyStartMethods, result, "Main", 0);

        return result;
    }

    private static void CheckInternal(string text, Dictionary<string, List<ScriptCommand>> lookup, List<ScriptCommand> emptyStartMethods, ScriptPreCheckResult result, string context, int lineOffset) {
        var pos = 0;
        var line = lineOffset + 1;
        var methodsByName = lookup.GetAlternateLookup<ReadOnlySpan<char>>();

        while (pos < text.Length) {
            if (text[pos] == '¶') {
                line++;
                pos++;
                continue;
            }

            if (text[pos] == ';') {
                pos++;
                continue;
            }

            var previousPos = pos;

            // Bezeichner an aktueller Position extrahieren
            var idEnd = pos;
            while (idEnd < text.Length && AllowedCharsVariableName.Contains(text[idEnd])) {
                idEnd++;
            }

            var name = text.AsSpan(pos, idEnd - pos);

            var needsScriptFixFromPhase2 = string.Empty;
            var matched = false;
            var newPos = pos;

            #region Phase 1: Methoden-Lookup über den exakten Bezeichner

            if (idEnd > pos && methodsByName.TryGetValue(name, out var matchingMethods)) {
                foreach (var thisC in matchingMethods) {
                    var f = thisC.CanDo(text, pos, false, context, line);

                    // Phase 1: Exakter Command-Match → NeedsScriptFix ist ein echter Fehler
                    if (f.NeedsScriptFix) {
                        result.SyntaxErrors.Add($"[{context}, Zeile: {line}] {f.FailedReason}");
                        return;
                    }

                    if (!string.IsNullOrEmpty(f.FailedReason)) { continue; }

                    ProcessMatchedMethod(thisC, f, result, lookup, emptyStartMethods, context, line, text, pos);
                    newPos = f.ContinueOrErrorPosition;
                    matched = true;
                    break;
                }
            }

            #endregion

            #region Phase 2: Methoden mit leerer StartSequence (z.B. var, do)

            if (!matched) {
                foreach (var thisC in emptyStartMethods) {
                    // Bereits in Phase 1 geprüft → überspringen
                    if (idEnd > pos && name.Equals(thisC.Command, StringComparison.OrdinalIgnoreCase)) { continue; }

                    var f = thisC.CanDo(text, pos, false, context, line);

                    if (f.NeedsScriptFix) {
                        // Phase 2: Prefix-Match → könnte ein False Positive sein
                        // (z.B. "document" beginnt mit "do"). Merken, aber nicht
                        // sofort als Fehler behandeln — zuerst Variablen-Zuweisung prüfen.
                        needsScriptFixFromPhase2 = f.FailedReason;
                        continue;
                    }

                    if (!string.IsNullOrEmpty(f.FailedReason)) { continue; }

                    ProcessMatchedMethod(thisC, f, result, lookup, emptyStartMethods, context, line, text, pos);
                    newPos = f.ContinueOrErrorPosition;
                    matched = true;
                    break;
                }
            }

            #endregion

            #region Phase 3: Variablen-Zuweisung (NAME = Wert; bzw. NAME[INDEX] = Wert;)

            // Unbekannte Variablen sind erlaubt — sie können zur Laufzeit
            // erzeugt werden (z.B. ImportLinked). Nur Command-Namen werden
            // ausgeschlossen, da diese keine Variablen sein können.
            if (!matched && idEnd > pos && idEnd < text.Length) {
                var assignPos = -1;

                if (text[idEnd] == '=') {
                    assignPos = idEnd;
                } else if (text[idEnd] == '[') {
                    var (pose, _) = NextText(text, idEnd, BracketSquareClose, false, false, Brackets);
                    if (pose > idEnd && pose + 1 < text.Length && text[pose + 1] == '=') {
                        assignPos = pose + 1;
                    }
                }

                if (assignPos > 0 && !methodsByName.ContainsKey(name)) {
                    var f = ScriptCommand.GetEnd(text, assignPos, 1, ";");
                    if (!f.Failed) {
                        newPos = f.ContinuePosition;
                        matched = true;
                    }
                }
            }

            #endregion

            if (!matched) {
                // Wenn Phase 2 einen NeedsScriptFix gemerkt hat, diesen melden
                // (z.B. "do" ohne Codeblock). Sonst: nicht parsebar.
                var bef = (text[pos..] + "¶").SplitBy("¶");
                var msg = string.IsNullOrEmpty(needsScriptFixFromPhase2)
                    ? "Kann nicht geparsed werden: " + bef[0]
                    : needsScriptFixFromPhase2;
                result.SyntaxErrors.Add($"[{context}, Zeile: {line}] {msg}");
                return;
            }

            // Sicherheits-Check: Position muss vorwärts wandern.
            if (newPos <= previousPos) {
                result.SyntaxErrors.Add($"[{context}, Zeile: {line}] Interner Fehler: Position wurde nicht vorwärts bewegt.");
                return;
            }

            line += text.AsSpan(pos, newPos - pos).Count('¶');
            pos = newPos;

            if (result.HasSyntaxErrors) { return; }
        }
    }

    /// <summary>
    /// Extrahiert den Variablennamen aus dem AttributText einer
    /// <c>var</c>-Deklaration. Der AttributText hat die Form
    /// <c>Name=Wert</c>. Der Name ist alles vor dem ersten <c>=</c>.
    /// </summary>
    private static string ExtractVarName(string attributText) {
        if (string.IsNullOrEmpty(attributText)) { return string.Empty; }

        var (eqPos, _) = NextText(attributText, 0, EqualsSign, false, false, null);
        if (eqPos < 1) { return string.Empty; }

        return attributText[..eqPos];
    }

    private static void ProcessMatchedMethod(ScriptCommand thisC, CanDoFeedback f, ScriptPreCheckResult result, Dictionary<string, List<ScriptCommand>> lookup, List<ScriptCommand> emptyStartScriptCommand, string context, int line, string text, int pos) {
        // var-Deklaration: Variablennamen sammeln — KEINE Attribut-Prüfung,
        // da var VariablenBerechnung nutzt, nicht SplitAttributeToVars.
        if (string.Equals(thisC.Command, VarScriptCommand.CommandText, StringComparison.OrdinalIgnoreCase)) {
            var varName = ExtractVarName(f.AttributText);
            if (varName is { Length: > 0 } && ScriptVariable.IsValidName(varName)) {
                result.VariableNames.Add(varName);
            } else {
                result.Protocol.Add($"[{context}, Zeile: {line}] Var-Deklaration konnte nicht aufgelöst werden: {f.AttributText}");
            }
        } else {
            // Alle anderen Methoden: Attribut-Anzahl prüfen.
            var countError = ScriptCommand.CheckArgumentCount(thisC, f.AttributText);
            if (countError is { Length: > 0 }) {
                result.SyntaxErrors.Add($"[{context}, Zeile: {line}] {countError}");
                return;
            }
        }

        // Attribut-Text nach verschachtelten Methodenaufrufen durchsuchen.
        // Methoden können als Attribute anderer Methoden oder als Wert
        // einer var-Deklaration verwendet werden (z.B. Calculate("x")).
        // Diese müssen ebenfalls auf korrekte Attribut-Anzahl geprüft werden.
        if (f.AttributText is { Length: > 0 }) {
            ScanExpressionForMethodCalls(f.AttributText, lookup, result, context, line);
            if (result.HasSyntaxErrors) { return; }
        }

        // Code-Block (if, foreach, do) rekursiv prüfen
        if (!string.IsNullOrEmpty(f.CodeBlockAfterText)) {
            var blockText = f.CodeBlockAfterText;
            // '{' liegt exakt Blocktext-Länge + 2 vor der Position nach '}'.
            // Damit ist die echte Zeile des Blockbeginns berechenbar - unabhängig
            // von Umbrüchen zwischen ')' und '{' sowie hinter '{'.
            var blockStart = f.ContinueOrErrorPosition - blockText.Length - 2;
            var blockStartLine = line + text.AsSpan(pos, blockStart - pos).Count('¶');
            CheckInternal(blockText, lookup, emptyStartScriptCommand, result, context + "/" + thisC.Command, blockStartLine - 1);
        }
    }

    /// <summary>
    /// Durchsucht einen Ausdrucks-Text nach Methodenaufrufen
    /// (Muster: <c>Bezeichner(...)</c>) und prüft deren Attribut-Anzahl.
    /// String-Literale werden dabei übersprungen. Verschachtelte Aufrufe
    /// wie <c>ToUpper(Calculate("1+1",0))</c> werden vollständig erfasst.
    /// </summary>
    private static void ScanExpressionForMethodCalls(string text, Dictionary<string, List<ScriptCommand>> lookup, ScriptPreCheckResult result, string context, int line) {
        var pos = 0;
        var inString = false;

        while (pos < text.Length) {
            var ch = text[pos];

            // String-Literale verfolgen
            if (ch == '"') {
                inString = !inString;
                pos++;
                continue;
            }

            if (inString) {
                pos++;
                continue;
            }

            // Bezeichner suchen
            if (!AllowedCharsVariableName.Contains(ch)) {
                pos++;
                continue;
            }

            var idEnd = pos;
            while (idEnd < text.Length && AllowedCharsVariableName.Contains(text[idEnd])) {
                idEnd++;
            }

            // Nur Bezeichner gefolgt von "(" sind Methodenaufrufe
            if (idEnd < text.Length && text[idEnd] == '(' && lookup.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(text.AsSpan(pos, idEnd - pos), out var methods)) {
                foreach (var m in methods) {
                    if (m.StartSequence != "(") { continue; }

                    // Matching ")" finden und Argumente extrahieren
                    var f = ScriptCommand.GetEnd(text, idEnd, 1, ")");
                    if (f.Failed) { break; }

                    var countError = ScriptCommand.CheckArgumentCount(m, f.NormalizedText);
                    if (countError is { Length: > 0 }) {
                        result.SyntaxErrors.Add($"[{context}, Zeile: {line}] {countError}");
                        return;
                    }
                    break;
                }
            }

            pos = idEnd;
        }
    }

    #endregion
}