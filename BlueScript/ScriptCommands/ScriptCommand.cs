// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;

namespace BlueScript.ScriptCommands;

public abstract class ScriptCommand : IReadableTextWithKey {

    #region Fields

    public static readonly AssemblyAwareCache<ScriptCommand> AllMethods = new();
    internal static readonly ConditionalWeakTable<IReadOnlyCollection<ScriptCommand>, Dictionary<string, List<ScriptCommand>>> CommandLookups = new();
    internal static readonly SearchValues<char> Separators = SearchValues.Create(NextTextSeparators.ToArray());
    private static readonly SearchValues<char> EndChars = SearchValues.Create(";\"()[]{}");
    private static readonly SearchValues<char> BracketChars = SearchValues.Create("\"()[]{}");
    private static readonly SearchValues<char> GroupChars = SearchValues.Create("()[]{}");
    private static readonly SearchValues<char> OperatorChars = SearchValues.Create("=<>!|&");
    private static readonly List<List<string>> VariableArgs = [[ScriptVariable.Any_Plain]];

    #endregion

    #region Properties

    public static Dictionary<string, List<ScriptCommand>> AllMethodByCommand =>
        CommandLookups.GetValue(AllMethods.Instances, ScriptProperties.BuildScriptCommandLookup);

    public virtual List<List<string>> Args => [];
    protected List<List<string>> ArgumentTypes => field ??= Args;
    public abstract string Command { get; }
    internal string CommandStart => field ??= Command + StartSequence;
    public virtual List<string> Constants => [];

    public string EndSequence {
        get {
            if (StartSequence == "(") {
                if (!string.IsNullOrEmpty(Returns)) { return ")"; } //  max(10,20)
                if (GetCodeBlockAfter) { return ")"; } // if
            }
            if (GetCodeBlockAfter) { return string.Empty; } // do {}
            if (StartSequence == "(") { return ");"; } // call("kk");

            return ";"; // break;
        }
    }

    public virtual bool GetCodeBlockAfter => false;

    public string KeyName => field ??= Command.ToUpperInvariant();

    /// <summary>
    /// Gibt an, ob und wie oft das letzte Argument wiederholt werden kann bzw. muss.
    /// </summary>
    public virtual LastArgMinCountTypeScriptCommand LastArgMinCount => LastArgMinCountTypeScriptCommand.ExactlyOnce;

    //TODO: 0 implementieren
    public virtual bool MustUseReturnValue => false;

    public string QuickInfo => HintText(true);
    public virtual string Returns => string.Empty;
    public virtual ScriptCommandType ScriptCommandLevel => ScriptCommandType.Standard;
    public virtual string StartSequence => "(";

    public abstract string Syntax { get; }

    public List<string> UsesInDB { get; } = [];

    #endregion

    #region Methods

    /// <summary>
    /// Prüft die Attribut-Anzahl eines Methodenaufrufs gegen die
    /// Deklaration (Args und LastArgMinCount).
    /// Gibt bei Fehler die Meldung zurück, sonst <c>null</c>.
    /// Wird sowohl von SplitAttributeToVars als auch
    /// vom ScriptPreCheck genutzt.
    /// </summary>
    /// <param name="command"></param>
    /// <param name="attributes">Die bereits via SplitAttributeToString
    /// gesplitteten Attribute oder <c>null</c>, wenn der Text leer war.</param>
    /// <param name="argCount"></param>
    /// <param name="lastArgMinCount"></param>
    /// <remarks>
    /// Die für die Fehlermeldung benötigte Syntax wird erst beim Auftreten
    /// eines Fehlers über AllMethods anhand des Befehlsnamens ermittelt.
    /// </remarks>
    public static string? CheckArgumentCount(string command, List<string>? attributes, int argCount, LastArgMinCountTypeScriptCommand lastArgMinCount) {
        string GetSyntax() => AllMethodByCommand.TryGetValue(command, out var methods) && methods.Count > 0 ? methods[0].Syntax : string.Empty;

        if (argCount == 0) {
            return attributes is { Count: > 0 }
                ? $"'{command}' erwartet keine Attribute."
                : null;
        }

        if (attributes is not { Count: > 0 }) {
            return $"Bei '{command}' wurden keine Attribute übergeben, erwartet wurden {argCount}. Beispiel: {GetSyntax()}";
        }

        if (attributes.Count < argCount && lastArgMinCount != LastArgMinCountTypeScriptCommand.Optional) {
            return $"Zu wenige Attribute bei '{command}'. Beispiel: {GetSyntax()}";
        }

        if (attributes.Count < argCount - 1) {
            return $"Zu wenige Attribute bei '{command}'. Beispiel: {GetSyntax()}";
        }

        if (lastArgMinCount == LastArgMinCountTypeScriptCommand.ExactlyOnce && attributes.Count > argCount) {
            return $"Zu viele Attribute bei '{command}'. Beispiel: {GetSyntax()}";
        }

        if (lastArgMinCount == LastArgMinCountTypeScriptCommand.MinOnce && attributes.Count < argCount) {
            return $"Zu wenige Attribute bei '{command}'. Beispiel: {GetSyntax()}";
        }

        if (lastArgMinCount == LastArgMinCountTypeScriptCommand.MinTwice && attributes.Count < argCount + 1) {
            return $"Zu wenige Attribute bei '{command}'. Beispiel: {GetSyntax()}";
        }

        return null;
    }

    /// <summary>
    /// Convenience-Überladung: Splittet den Attribut-Text und nutzt die
    /// Deklaration der übergebenen Methode.
    /// </summary>
    public static string? CheckArgumentCount(ScriptCommand thisC, string attributText) =>
        CheckArgumentCount(thisC.Command, SplitAttributeToString(attributText), thisC.ArgumentTypes.Count, thisC.LastArgMinCount);

    /// <summary>
    /// Gibt den Text des Codeblocks zurück. Dabei werden die Zeilenumbrüche vor der { nicht entfernt, aber die Brackets {} selbst schon.
    /// Das muss berücksichtigt werden, um die Skript-Position richtig zu setzen!
    /// </summary>
    /// <param name="scriptText"></param>
    /// <param name="start"></param>
    /// <param name="line">Absolute Zeile des Befehls (inkl. Offset geschachtelter Blöcke), für die Fehlermeldungen.</param>
    /// <returns>Ein OperationResult, dessen OperationResult.Value bei Erfolg den Codeblock enthält.</returns>
    public static OperationResult GetCodeBlockText(string scriptText, int start, int line) {
        var maxl = scriptText.Length;

        var tmp = start;

        do {
            if (tmp >= maxl) { return OperationResult.Failed($"Keinen nachfolgenden Codeblock gefunden: Ab Zeile {line} wird '{{' erwartet, aber das Skript endet vorher."); }
            if (scriptText[tmp] == '{') { break; }
            if (scriptText[tmp] != '¶') {
                var fehlerzeile = line + scriptText.CountChar('¶', tmp) - scriptText.CountChar('¶', start);
                return OperationResult.Failed($"Keinen nachfolgenden Codeblock gefunden: Ab Zeile {fehlerzeile} wird '{{' erwartet.");
            }
            tmp++;
        } while (true);

        var (posek, _) = NextText(scriptText, start, BracketCurlyClose, false, false, Brackets);
        if (posek < start) {
            return OperationResult.Failed($"Kein Codeblock Ende gefunden: Die '{{' in Zeile {line} wird nicht durch '}}' geschlossen.");
        }

        var s = scriptText[start..tmp] + scriptText[(tmp + 1)..posek];

        return new OperationResult(s);
    }

    public static GetEndFeedback GetEnd(string scriptText, int startpos, int lengthStartSequence, string endSequence) {
        //z.B: beim Befehl DO
        if (string.IsNullOrEmpty(endSequence)) {
            return new GetEndFeedback(startpos, string.Empty);
        }

        if (startpos < 0 || startpos > scriptText.Length || lengthStartSequence < 0 || lengthStartSequence > scriptText.Length - startpos) {
            return new GetEndFeedback("Ungültige Startposition.", true);
        }

        if (endSequence == ";" && (lengthStartSequence == 0 || lengthStartSequence == 1 && startpos < scriptText.Length && scriptText[startpos] == '=')) {
            var start = startpos + lengthStartSequence;
            var end = scriptText.AsSpan(start).IndexOfAny(EndChars);
            if (end >= 0 && scriptText[start + end] == ';') {
                return new GetEndFeedback(start + end + 1, scriptText[start..(start + end)]);
            }
        } else if (lengthStartSequence == 1 && scriptText[startpos] == '(' && endSequence is ")" or ");") {
            var start = startpos + 1;
            var end = scriptText.AsSpan(start).IndexOfAny(BracketChars);
            if (end >= 0 && scriptText.AsSpan(start + end).StartsWith(endSequence, StringComparison.Ordinal)) {
                return new GetEndFeedback(start + end + endSequence.Length, scriptText[start..(start + end)]);
            }
        }

        var (pos, which) = NextText(scriptText, startpos, [endSequence], false, false, Brackets);
        if (pos < startpos + lengthStartSequence) {
            return new GetEndFeedback("Endpunkt '" + endSequence + "' nicht gefunden.", true);
        }

        var txtBtw = scriptText[(startpos + lengthStartSequence)..pos];
        return new GetEndFeedback(pos + which.Length, txtBtw);
    }

    public static List<ScriptCommand> GetMethods(ScriptCommandType maxLevel) {
        var instances = AllMethods.Instances;
        var m = new List<ScriptCommand>(instances.Count);

        foreach (var thism in instances) {
            if (thism.ScriptCommandLevel <= maxLevel) {
                m.Add(thism);
            }
        }

        return m;
    }

    public static DoItFeedback GetVariableByParsing(string txt, VariableCollection varCol, ScriptProperties scp) {
        if (string.IsNullOrEmpty(txt)) { return new DoItFeedback("Kein Wert zum Parsen angekommen.", true); }

        if (txt.Length >= 2 && txt[0] == '"' && txt[^1] == '"' && !txt.AsSpan(1, txt.Length - 2).Contains('"')) {
            return ParseLiteral(txt, scp);
        }

        if (txt.StartsWith('(')) {
            var (pose, _) = NextText(txt, 0, BracketRoundClose, false, false, Brackets);
            if (pose < txt.Length - 1 && pose > 0) {
                // Wir haben so einen Fall: (true) || (true)
                var scx = GetVariableByParsing(txt[1..pose], varCol, scp);
                if (scx.Failed) {
                    scx.ChangeFailedReason("Befehls-Berechnungsfehler in (): " + scx.FailedReason, true);
                    return scx;
                }
                if (scx.ReturnValue is null) {
                    scx.ChangeFailedReason("Allgemeiner Befehls-Berechnungsfehler", true);
                    return scx;
                }
                return GetVariableByParsing(string.Concat(scx.ReturnValue.ValueForReplace, txt.AsSpan(pose + 1)), varCol, scp);
            }
        }

        if (txt.StartsWith('[')) {
            var (pose, _) = NextText(txt, 0, BracketSquareClose, false, false, Brackets);
            if (pose == txt.Length - 1) {
                var tl = txt[1..pose];

                if (!string.IsNullOrWhiteSpace(tl)) {
                    var l = SplitAttributeToVars("?", varCol, tl, [[StringScriptVariable.ClassId]], LastArgMinCountTypeScriptCommand.MinOnce, scp);
                    if (l.Failed) {
                        return new DoItFeedback(l.FailedReason, l.NeedsScriptFix);
                    }
                    txt = "[\"" + string.Join("\",\"", l.Attributes.OfType<StringScriptVariable>().Select(vs => vs.ValueString)) + "\"]";
                }
            }
        }

        txt = txt.Trim(BracketRound);

        var uu = txt.Contains("&&", StringComparison.Ordinal) ? NextText(txt, 0, IfScriptCommand.UndUnd, false, false, Brackets).pos : -1;
        if (uu > 0) {
            var scx = GetVariableByParsing(txt[..uu], varCol, scp);
            if (scx.Failed || scx.ReturnValue is null) {
                scx.ChangeFailedReason($"Befehls-Berechnungsfehler vor &&: {txt[..uu]}", true);
                return scx;
            }

            if (scx.ReturnValue is UnknownScriptVariable) {
                scx.ChangeFailedReason($"Befehls-Berechnungsfehler vor &&: {txt[..uu]}", true);
                return scx;
            }

            if (scx.ReturnValue is BoolScriptVariable { ValueBool: false }) { return scx; }
            return GetVariableByParsing(txt[(uu + 2)..], varCol, scp);
        }

        var oo = txt.Contains("||", StringComparison.Ordinal) ? NextText(txt, 0, IfScriptCommand.OderOder, false, false, Brackets).pos : -1;
        if (oo > 0) {
            var txt1 = GetVariableByParsing(txt[..oo], varCol, scp);
            if (txt1.Failed || txt1.ReturnValue is null) {
                return new DoItFeedback($"Befehls-Berechnungsfehler vor ||: {txt[..oo]}", txt1.NeedsScriptFix);
            }

            if (txt1.ReturnValue is UnknownScriptVariable) {
                return new DoItFeedback($"Befehls-Berechnungsfehler vor ||: {txt[..oo]}", true);
            }

            if (txt1.ReturnValue is BoolScriptVariable { ValueBool: true }) { return txt1; }
            return GetVariableByParsing(txt[(oo + 2)..], varCol, scp);
        }

        // Ein einzelnes '=' ist eine Zuweisung und in einem Ausdruck nicht erlaubt.
        // Hier prüfen, damit der Ausdruck (z.B. 'b=8' in 'Exists(x) && b=8') und nicht ein Teilausdruck bemängelt wird.
        var poseq = txt.Contains('=') ? NextText(txt, 0, EqualsSign, false, false, Brackets).pos : -1;
        if (poseq > -1 && !IstVergleichsGleichzeichen(txt, poseq)) {
            return new DoItFeedback("Ungültige Zuweisung '" + txt + "'. Zum Vergleichen '==' verwenden.", true);
        }

        // Index-Zugriffe auf Listen-Variablen ersetzen (z.B. MeineListe[1]).
        // Muss vor ReplaceVariable geschehen, da der Variablenname sonst durch den kompletten Listenwert ersetzt würde.
        if (txt.Contains('[')) {
            var ti = ReplaceIndexedAccess(txt, varCol, scp);
            if (ti.Failed) { return new DoItFeedback(ti.FailedReason, ti.NeedsScriptFix); }
            if (txt != ti.NormalizedText) { return GetVariableByParsing(ti.NormalizedText, varCol, scp); }
        }

        // Klare Meldung, wenn eine Variable wie ein Befehl mit runden Klammern aufgerufen wird (z.B. Name(5) statt Name[5]).
        // Muss vor ReplaceVariable geschehen, da dort der Variablenname durch den Wert ersetzt würde.
        var posr = txt.IndexOf('(');
        if (posr > 0 && txt.AsSpan(0, posr).ContainsAny(BracketChars)) {
            posr = NextText(txt, 0, ["("], false, false, Brackets).pos;
        }
        if (posr > 0) {
            var nameEnd = posr;
            while (nameEnd > 0 && AllowedCharsVariableName.Contains(txt[nameEnd - 1])) { nameEnd--; }

            if (nameEnd < posr && varCol.GetByKey(txt.AsSpan(nameEnd, posr - nameEnd)) is { } vFalsch) {
                return new DoItFeedback("'" + vFalsch.KeyName + "' ist eine Variable und kann nicht wie ein Befehl mit ( ) aufgerufen werden. Für den Index-Zugriff eckige Klammern verwenden: " + vFalsch.KeyName + "[...]", true);
            }
        }

        // Variablen nur ersetzen, wenn Variablen auch vorhanden sind.

        var t = ReplaceVariable(txt, varCol);
        if (t.Failed) { return new DoItFeedback("Variablen-Berechnungsfehler", t.NeedsScriptFix); }
        if (t.ReturnValue is not null) { return new DoItFeedback(t.ReturnValue); }
        if (txt != t.NormalizedText) { return GetVariableByParsing(t.NormalizedText, varCol, scp); }

        if (posr >= 0 || scp.HasReturnWithoutParentheses) {
            var t2 = ReplaceCommandsAndVars(txt, varCol, scp);
            if (t2.Failed) { return new DoItFeedback(t2.FailedReason, t2.NeedsScriptFix); }
            if (t2.ReturnValue is not null) { return new DoItFeedback(t2.ReturnValue); }
            if (txt != t2.NormalizedText) { return GetVariableByParsing(t2.NormalizedText, varCol, scp); }
        }

        if (posr > -1) {
            var (pose, _) = NextText(txt, posr, BracketRoundClose, false, false, Brackets);
            if (pose <= posr) { return new DoItFeedback("Klammer-Fehler", true); }

            var tmptxt = txt[(posr + 1)..pose];
            if (!string.IsNullOrEmpty(tmptxt)) {
                var scx = GetVariableByParsing(tmptxt, varCol, scp);
                if (scx.Failed) {
                    scx.ChangeFailedReason("Befehls-Berechnungsfehler in (): " + scx.FailedReason, true);
                    return scx;
                }
                if (scx.ReturnValue is null) {
                    scx.ChangeFailedReason("Allgemeiner Berechnungsfehler in ()", true);
                    return scx;
                }
                // WICHTIG: Hier muss der neue String wieder von vorne geparsed werden
                return GetVariableByParsing(string.Concat(txt.AsSpan(0, posr), scx.ReturnValue.ValueForReplace, txt.AsSpan(pose + 1)), varCol, scp);
            }
        }

        if (ParseOperators(txt, varCol, scp) is { } b) { return new DoItFeedback(b); }

        return ParseLiteral(txt, scp);
    }

    private static DoItFeedback ParseLiteral(string txt, ScriptProperties scp) {
        // CheckOrder stellt den Auffangtyp UnknownScriptVariable ans Ende.
        foreach (var thisVt in scp.SortedVarTypes) {
            if (thisVt.TryParse(txt, out var v) && v is not null) {
                return new DoItFeedback(v);
            }
        }

        return new DoItFeedback("Wert kann nicht geparsed werden: " + txt, true);
    }

    public static GetEndFeedback ReplaceCommandsAndVars(string txt, VariableCollection varCol, ScriptProperties scp) {

        // Zuweisungen sind in Ausdrücken bereits ausgeschlossen.
        List<string>? toSearch = null;
        var posc = 0;
        do {
            var pos = -1;
            if (toSearch is null && !scp.HasReturnWithoutParentheses) {
                var open = txt.IndexOf('(', posc);
                if (open < 0) { return new GetEndFeedback(0, txt); }
                if (open > posc && (posc == 0 || Separators.Contains(txt[posc - 1])) &&
                    scp.MethodLookup.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(txt.AsSpan(posc, open - posc), out var methods)) {
                    foreach (var method in methods) {
                        if (method.StartSequence == "(" && method.Returns.Length > 0) { pos = posc; break; }
                    }
                }
            }

            if (pos < 0) {
                toSearch ??= scp.MethodsWithReturnSearch;
                (pos, _) = NextText(txt, posc, toSearch, true, false, Brackets);
                if (pos < 0) { return new GetEndFeedback(0, txt); }
            }

            // Befehle ohne Rückgabewert (z.B. if/do) scheitern hier bereits an CanDo,
            // daher werden Subname/Line des Feedbacks in diesem Pfad nie benötigt.
            var scx = Script.CommandOrVarOnPosition(varCol, scp, txt, pos, true, scp.ScriptName, 0);
            if (scx.Failed) {
                Develop.Message(BlueBasics.Enums.ErrorType.DevelopInfo, null, BlueBasics.Enums.ImageCode.Kritisch, "Skript-Fehler: " + scx.FailedReason);
                return new GetEndFeedback(scx.FailedReason, scx.NeedsScriptFix);
            }

            if (pos == 0 && txt.Length == scx.Position) { return new GetEndFeedback(scx.ReturnValue); }
            if (scx.ReturnValue is null) { return new GetEndFeedback("Variablenfehler", true); }

            txt = string.Concat(txt.AsSpan(0, pos), scx.ReturnValue.ValueForReplace, txt.AsSpan(scx.Position));
            posc = pos;
        } while (true);
    }

    /// <summary>
    /// Ersetzt Index-Zugriffe auf Listen-Variablen (Muster: Name[Index-Ausdruck])
    /// durch den Wert des Elements. Stellen ohne vorhandene Variablen davor bleiben unverändert.
    /// </summary>
    public static GetEndFeedback ReplaceIndexedAccess(string txt, VariableCollection varCol, ScriptProperties scp) {
        var posc = 0;
        do {
            var (posb, _) = NextText(txt, posc, BracketSquareOpen, false, false, null);
            if (posb < 0) { return new GetEndFeedback(0, txt); }

            // Bezeichner unmittelbar vor der [ ermitteln
            var nameStart = posb;
            while (nameStart > 0 && AllowedCharsVariableName.Contains(txt[nameStart - 1])) { nameStart--; }

            var thisV = nameStart < posb ? varCol.GetByKey(txt.AsSpan(nameStart, posb - nameStart)) : null;

            if (thisV is null) {
                posc = posb + 1;
                continue;
            }

            var (pose, _) = NextText(txt, posb, BracketSquareClose, false, false, Brackets);
            if (pose < 0) { return new GetEndFeedback("Schließende ] für '" + thisV.KeyName + "[...' nicht gefunden.", true); }

            var f = IndexedAccess(thisV, txt[(posb + 1)..pose], varCol, scp);
            if (f.Failed) { return new GetEndFeedback(f.FailedReason, f.NeedsScriptFix); }
            if (f.ReturnValue is null) { return new GetEndFeedback("Interner Fehler bei Index-Zugriff.", true); }

            var replacement = f.ReturnValue.ValueForReplace;
            txt = string.Concat(txt.AsSpan(0, nameStart), replacement, txt.AsSpan(pose + 1));
            posc = nameStart + replacement.Length;
        } while (true);
    }

    /// <summary>
    /// Ersetzt vollständige Variablennamen außerhalb von Zeichenketten und Klammern.
    /// </summary>
    /// <param name="txt"></param>
    /// <param name="varCol"></param>
    /// <returns></returns>
    public static GetEndFeedback ReplaceVariable(string txt, VariableCollection? varCol) {
        if (varCol is null) { return new GetEndFeedback("Interner Variablen-Fehler", true); }

        var posc = 0;

        do {
            int pos;
            int endz;
            ScriptVariable? thisV = null;
            if (!varCol.HasNamesWithSeparators && !txt.AsSpan(posc).ContainsAny(GroupChars)) {
                // Einfache Ausdrücke direkt über die Variablennamen nachschlagen.
                endz = posc;
                do {
                    while (endz < txt.Length && Separators.Contains(txt[endz])) {
                        if (txt[endz] == '"') {
                            endz = txt.IndexOf('"', endz + 1);
                            if (endz < 0) { return new GetEndFeedback(0, txt); }
                        }
                        endz++;
                    }
                    if (endz == txt.Length) { return new GetEndFeedback(0, txt); }
                    pos = endz;
                    while (endz < txt.Length && !Separators.Contains(txt[endz])) { endz++; }
                    thisV = varCol.GetByKey(txt.AsSpan(pos, endz - pos));
                } while (thisV is null);
            } else {
                var found = NextText(txt, posc, varCol.AllStringableNames(), true, true, Brackets);
                if (found.pos < 0) { return new GetEndFeedback(0, txt); }
                pos = found.pos;
                endz = pos + found.which.Length;
                thisV = varCol.GetByKey(found.which);
                if (thisV is null) { return new GetEndFeedback("Variablen-Fehler " + found.which, true); }
            }

            var replacement = thisV.ValueForReplace;
            if (txt.AsSpan(pos, endz - pos).Equals(replacement, StringComparison.OrdinalIgnoreCase)) {
                return new GetEndFeedback("Selbstbezug der Variable " + thisV.KeyName, true);
            }
            txt = string.Concat(txt.AsSpan(0, pos), replacement, txt.AsSpan(endz));
            posc = thisV.GetType() == typeof(StringScriptVariable) ? pos + replacement.Length : pos;
        } while (true);
    }

    /// <summary>
    /// Splittet den AttributText an Kommas auf Top-Level (Klammern werden respektiert).
    /// </summary>
    public static List<string>? SplitAttributeToString(string attributtext) {
        if (string.IsNullOrWhiteSpace(attributtext)) { return null; }

        if (!attributtext.Contains(',')) { return [attributtext.Trim(BracketRound)]; }
        List<string> attributes = [];

        var posc = 0;
        do {
            var (pos, _) = NextText(attributtext, posc, Comma, false, false, Brackets);
            if (pos < 0) {
                attributes.Add(attributtext[posc..].Trim(BracketRound));
                break;
            }
            attributes.Add(attributtext[posc..pos].Trim(BracketRound));
            posc = pos + 1;
        } while (true);

        return attributes;
    }

    /// <summary>
    /// Zerlegt den Attribut-Text eines Befehls in einzelne, typgeprüfte Variablen.
    /// Ist ein Attribut exakt ein vorhandener Variablenname, wird die Instanz direkt übergeben;
    /// alles andere (Literale, Ausdrücke, noch nicht vorhandene Namen) wird neu berechnet.
    /// </summary>
    /// <param name="command">Befehlsname, nur für Fehlermeldungen.</param>
    /// <param name="varcol">Aktuelle Variablen-Sammlung.</param>
    /// <param name="attributText">Der rohe Attribut-Text zwischen den Klammern.</param>
    /// <param name="types">Erwarteter Typ je Argument; der letzte Eintrag gilt für Endlos-Argumente.</param>
    /// <param name="lastArgMinCount">Wiederholbarkeit des letzten Arguments.</param>
    /// <param name="scp">Skript-Eigenschaften zum Auflösen von Ausdrücken und Befehlen.</param>
    public static SplittedAttributesFeedback SplitAttributeToVars(string command, VariableCollection? varcol, string attributText, List<List<string>> types, LastArgMinCountTypeScriptCommand lastArgMinCount, ScriptProperties? scp) {
        var attributes = SplitAttributeToString(attributText);

        var countError = CheckArgumentCount(command, attributes, types.Count, lastArgMinCount);
        if (countError is { Length: > 0 }) { return new SplittedAttributesFeedback(ScriptIssueType.AttributAnzahl, countError, true); }

        if (types.Count == 0) { return new SplittedAttributesFeedback([]); }

        if (attributes is null) { return new SplittedAttributesFeedback(ScriptIssueType.BerechnungFehlgeschlagen, "Keine Attribute trotz geforderter Argumente.", true); }

        //  Variablen und Routinen ersetzen
        var feedbackVariables = new List<ScriptVariable>(attributes.Count);
        for (var n = 0; n < attributes.Count; n++) {
            var (v, error, needsScriptFix) = ResolveArgument(command, varcol, attributes[n], scp);
            if (v is null) { return new SplittedAttributesFeedback(ScriptIssueType.BerechnungFehlgeschlagen, error, needsScriptFix); }

            // Für wiederholte Argumente gilt der letzte Typ.
            var exceptetType = n < types.Count ? types[n] : types[^1];
            var ok = false;

            foreach (var thisAt in exceptetType) {
                if (thisAt == ScriptVariable.Any_Plain || thisAt == v.MyClassId) { ok = true; break; }
            }

            if (!ok) {
                if (v is UnknownScriptVariable ukn) {
                    return new SplittedAttributesFeedback(ScriptIssueType.FalscherDatentyp, $"Bei '{command}' konnte das Attribut '{n + 1}' nicht aufgelöst werden: {ukn.Value}", true);
                }

                return new SplittedAttributesFeedback(ScriptIssueType.FalscherDatentyp, $"Bei '{command}' ist das Attribut '{n + 1}' nicht einer der erwarteten Typen '{string.Join("' oder '", exceptetType)}', sondern {v.MyClassId}", true);
            }

            feedbackVariables.Add(v);
        }
        return new SplittedAttributesFeedback(feedbackVariables);
    }

    private static (ScriptVariable? Variable, string Error, bool NeedsScriptFix) ResolveArgument(string command, VariableCollection? varcol, string attribute, ScriptProperties? scp) {
        // Zeilenzähler entfernen und vorhandene Variablen direkt übergeben.
        if (attribute.Contains('¶')) { attribute = attribute.RemoveChars("¶"); }
        if (varcol?.GetByKey(attribute) is { } vorhandene && ScriptVariable.IsValidName(attribute)) {
            return (vorhandene, string.Empty, false);
        }
        if (varcol is null || scp is null) { return (null, "Interner Fehler: Null-Parameter", true); }

        var tmp2 = GetVariableByParsing(attribute, varcol, scp);
        if (tmp2.Failed) { return (null, tmp2.FailedReason, tmp2.NeedsScriptFix); }
        if (tmp2.ReturnValue is null) { return (null, "Interner Fehler", true); }

        if (tmp2.ReturnValue is UnknownScriptVariable vukn) {
            foreach (var thisC in AllMethods.Instances) {
                if (!attribute.StartsWith(thisC.Command, StringComparison.OrdinalIgnoreCase)) { continue; }
                // Auch Befehle mit vorgeschriebenem Rückgabewert prüfen.
                var f = thisC.CanDo(attribute, 0, true, string.Empty, 0);
                // Nur Befehle melden, die den gesamten Ausdruck abdecken.
                if (string.IsNullOrEmpty(f.FailedReason) && f.ContinueOrErrorPosition >= attribute.Length) {
                    if (string.Equals(command, VarScriptCommand.CommandText, StringComparison.OrdinalIgnoreCase)) {
                        return (null, $"Die Variable konnte nicht berechnet werden, dafür verwendete Befehle sind in diesem Skript nicht erlaubt: '{vukn.Value}'", true);
                    }
                    return (null, $"Der Befehl '{thisC.Syntax}' ist in diesem Skript nicht erlaubt.", true);
                }
            }
        }
        return (tmp2.ReturnValue, string.Empty, false);
    }

    /// <summary>
    /// Berechnet den Wert einer neuen oder vorhandenen Variable.
    /// </summary>
    public static DoItFeedback VariablenBerechnung(VariableCollection varCol, ScriptProperties scp, string varnam, string value, bool generateVariable) {

        #region Index-Zuweisung NAME[INDEX] = WERT erkennen

        var indexTxt = string.Empty;

        if (varnam.EndsWith(']')) {
            var posb = varnam.IndexOf('[');
            if (posb < 1) { return new DoItFeedback("Fehlerhafte [ ]-Klammer bei '" + varnam + "'", true); }

            indexTxt = varnam[(posb + 1)..^1];
            varnam = varnam[..posb];

            if (generateVariable) { return new DoItFeedback("Mit 'var' kann kein Index-Zugriff verwendet werden: " + varnam + "[" + indexTxt + "]", true); }
            if (indexTxt is not { Length: > 0 }) { return new DoItFeedback("Es wurde kein Index angegeben: " + varnam + "[ ]", true); }
        }

        #endregion

        if (!ScriptVariable.IsValidName(varnam)) { return new DoItFeedback(varnam + " ist kein gültiger Variablen-Name", true); }

        var vari = varCol.GetByKey(varnam);
        if (generateVariable && vari is not null) {
            return new DoItFeedback("Variable " + varnam + " ist bereits vorhanden.", true);
        }
        if (!generateVariable && vari is null) {
            return new DoItFeedback("Variable " + varnam + " nicht vorhanden.", true);
        }

        ScriptVariable vQuelle;
        if (!string.IsNullOrWhiteSpace(value) && !value.Contains(',')) {
            var (quelle, error, needsScriptFix) = ResolveArgument("var", varCol, value.Trim(BracketRound), scp);
            if (quelle is null) { return new DoItFeedback(error, needsScriptFix); }
            vQuelle = quelle;
        } else {
            var attvar = SplitAttributeToVars("var", varCol, value, VariableArgs, LastArgMinCountTypeScriptCommand.Optional, scp);
            if (attvar.Failed) { return new DoItFeedback(attvar.FailedReason, attvar.NeedsScriptFix); }
            vQuelle = attvar.Attributes[0];
        }

        if (vQuelle is UnknownScriptVariable) {
            return new DoItFeedback("Der Wert '" + value + "' für Variable '" + varnam + "' konnte nicht aufgelöst werden (unbekannte Methode oder Variable im Ausdruck).", true);
        }

        ScriptVariable v;
        if (!generateVariable && indexTxt.Length == 0 &&
            (vari is StringScriptVariable && vQuelle.GetType() == typeof(StringScriptVariable) ||
             vari is BoolScriptVariable && vQuelle.GetType() == typeof(BoolScriptVariable))) {
            v = vQuelle;
        } else if (varCol.GetByKey(vQuelle.KeyName) == vQuelle) {
            // Neue Variablen und veränderliche Inhalte brauchen eine unabhängige Kopie.
            var kopie = GetVariableByParsing(vQuelle.ValueForReplace, varCol, scp);
            if (kopie.Failed || kopie.ReturnValue is not { } kopieVar) {
                return new DoItFeedback($"Der Wert der Variable '{vQuelle.KeyName}' konnte nicht kopiert werden: {kopie.FailedReason}", kopie.NeedsScriptFix);
            }
            v = kopieVar;
        } else {
            v = vQuelle; // Frisch berechnete Instanz, kein Alias-Risiko
        }

        if (generateVariable) {
            if (vari is UnknownScriptVariable) { varCol.Remove(vari.KeyName); }
            v.KeyName = varnam;
            v.ReadOnly = false;
            varCol.Add(v);
            return new DoItFeedback(v);
        }

        if (vari is null) {
            // es sollte generateVariable greifen, und hier gar nimmer ankommen. Aber um die IDE zu befriedigen
            return DoItFeedback.InternerFehler();
        }

        if (indexTxt is { Length: > 0 }) {
            var idx = GetVariableByParsing(indexTxt, varCol, scp);
            if (idx.Failed || idx.ReturnValue is null) {
                idx.ChangeFailedReason("Der Index von '" + varnam + "[...]' konnte nicht berechnet werden: " + idx.FailedReason, true);
                return idx;
            }

            var fi = vari.SetValueByIndex(idx.ReturnValue, v);
            return new DoItFeedback(fi, fi is { Length: > 0 });
        }

        var f = vari.GetValueFrom(v);
        return new DoItFeedback(f, !string.IsNullOrWhiteSpace(f));
    }

    public CanDoFeedback CanDo(string scriptText, int pos, bool expectedvariablefeedback, string subname, int line) {
        if (!expectedvariablefeedback && !string.IsNullOrEmpty(Returns) && MustUseReturnValue) {
            return new CanDoFeedback(pos, "Befehl '" + Syntax + "' an dieser Stelle nicht möglich", false, subname, line);
        }
        if (expectedvariablefeedback && string.IsNullOrEmpty(Returns)) {
            return new CanDoFeedback(pos, "Befehl '" + Syntax + "' an dieser Stelle nicht möglich", false, subname, line);
        }
        var maxl = scriptText.Length;

        var commandtext = CommandStart;
        var l = commandtext.Length;
        if (pos + l < maxl) {
            if (scriptText.AsSpan(pos, l).Equals(commandtext.AsSpan(), StringComparison.OrdinalIgnoreCase)) {
                // Befehle ohne Start-Klammer brauchen eine Wortgrenze, damit sie nicht als
                // Präfix eines Variablennamens erkannt werden (z.B. 'do' in 'doit' oder 'stop' in 'stoppbandgeschwindigkeit').
                // Befehle mit Attributen (z.B. var, return) sind ausgenommen, da die Normalisierung
                // Leerzeichen entfernt ('var t="x"' → 'vart="x"').
                if (StartSequence.Length == 0 && ArgumentTypes.Count == 0 && AllowedCharsVariableName.Contains(scriptText[pos + l])) {
                    return new CanDoFeedback(pos, "Kann nicht geparst werden", false, subname, line);
                }

                var f = GetEnd(scriptText, pos + Command.Length, StartSequence.Length, EndSequence);
                if (f.Failed) {
                    return new CanDoFeedback(f.ContinuePosition, "Fehler bei " + commandtext, true, subname, line);
                }
                var cont = f.ContinuePosition;
                var codebltxt = string.Empty;
                if (GetCodeBlockAfter) {
                    var cbr = GetCodeBlockText(scriptText, cont, line);
                    if (cbr.IsFailed) { return new CanDoFeedback(f.ContinuePosition, "Fehler bei '" + commandtext + "': " + cbr.FailedReason, true, subname, line); }
                    codebltxt = cbr.Value as string ?? string.Empty;
                    cont = cont + codebltxt.Length + 2;
                }

                //if (!scp.AllowedMethods.HasFlag(MethodType)) {
                //    return new CanDoFeedback(pos, "Befehl '" + Syntax + "' kann in diesem Skript an der aktuellen Position nicht benutzt werden.", true, subname, line);
                //}

                return new CanDoFeedback(cont, f.NormalizedText, codebltxt, subname, line);
            }
        }

        return new CanDoFeedback(pos, "Kann nicht geparst werden", false, subname, line);
    }

    public virtual DoItFeedback DoIt(VariableCollection varCol, CanDoFeedback infos, ScriptProperties scp) {
        try {
            var attvar = SplitAttributeToVars(Command, varCol, infos.AttributText, ArgumentTypes, LastArgMinCount, scp);
            return attvar.Failed
                ? DoItFeedback.AttributFehler(attvar)
                : DoIt(varCol, attvar, scp);
        } catch (Exception ex) {
            return new DoItFeedback("Interner Programmfehler: " + ex.Message, false);
        }
    }

    public abstract DoItFeedback DoIt(VariableCollection varCol, SplittedAttributesFeedback attvar, ScriptProperties scp);

    //        feedbackVariables.Add(v);
    public string HintText(bool mitVerwendung) {
        var co = new StringBuilder("Syntax:\r\n~~~~~~\r\n");
        co.Append(Syntax).Append("\r\n\r\nArgumente:\r\n~~~~~~~~~~\r\n");
        var args = Args;
        for (var z = 0; z < args.Count; z++) {
            co.Append("  - Argument ").Append(z + 1).Append(": ").AppendJoin(", ", args[z]);
            if (z == args.Count - 1) {
                switch (LastArgMinCount) {
                    case LastArgMinCountTypeScriptCommand.ExactlyOnce:
                        break;

                    case LastArgMinCountTypeScriptCommand.Optional:
                        co.Append(" (darf fehlen; darf mehrfach wiederholt werden)");
                        break;

                    case LastArgMinCountTypeScriptCommand.MinOnce:
                        co.Append(" (muss angegeben werden; darf mehrfach wiederholt werden)");
                        break;

                    case LastArgMinCountTypeScriptCommand.MinTwice:
                        co.Append(" (muss mindestens 2x wiederholt werden)");
                        break;
                }
            }
            co.Append("\r\n");
        }

        co.Append("\r\nRückgabe:\r\n~~~~~~~~\r\n  - Rückgabetyp: ");
        if (Returns is { Length: > 0 } returns) {
            co.Append(returns).Append(MustUseReturnValue ? "(muss verwendet werden)\r\n" : " (darf verworfen werden)\r\n");
        } else {
            co.Append("-\r\n");
        }
        co.Append("\r\nBeschreibung:\r\n~~~~~~~~~~~\r\n").Append(Summary(GetType())).Append("\r\n");

        if (Constants is { Count: > 0 } constants) {
            co.Append("\r\nKonstanten:\r\n~~~~~~~~~~~~\r\n").AppendJoin('\r', constants).Append("\r\n");
        }

        // Der Hinweis für per Knopfdruck ausführbare Methoden bleibt ausgeblendet.
        if (mitVerwendung && UsesInDB.Count > 0) {
            co.Append("\r\nAktuelle Verwendung in TABELLEN-Skripten:\r\n~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~\r\n");
            co.AppendJoin('\r', UsesInDB);
        }

        return co.ToString();
    }

    public string ReadableText() => Syntax;

    public QuickImage? SymbolForReadableText() => null;

    /// <summary>
    /// Wertet den Index-Ausdruck aus und liefert das Element an dieser Position.
    /// </summary>
    private static DoItFeedback IndexedAccess(ScriptVariable variable, string indexTxt, VariableCollection varCol, ScriptProperties scp) {
        var idx = GetVariableByParsing(indexTxt, varCol, scp);
        if (idx.Failed || idx.ReturnValue is null) {
            idx.ChangeFailedReason("Der Index von '" + variable.KeyName + "[...]' konnte nicht berechnet werden: " + idx.FailedReason, true);
            return idx;
        }

        return variable.GetValueByIndex(idx.ReturnValue);
    }

    /// <summary>
    /// Prüft, ob das Gleichheitszeichen Teil eines Vergleichsoperators ist.
    /// </summary>
    private static bool IstVergleichsGleichzeichen(string txt, int poseq) =>
        (poseq > 0 && txt[poseq - 1] is '=' or '!' or '>' or '<') || (poseq + 1 < txt.Length && txt[poseq + 1] == '=');

    private static bool? ParseOperators(string txt, VariableCollection varCol, ScriptProperties scp) {
        if (ScriptVariable.TryParseValue<BoolScriptVariable>(txt, out var result) && result is bool b) { return b; }

        #region Auf Restliche Boolsche Operationen testen

        // Vergleichsoperatoren nur außerhalb von Zeichenketten und Klammern suchen.
        if (!txt.AsSpan().ContainsAny(OperatorChars)) { return null; }
        var (i, check) = NextText(txt, 0, IfScriptCommand.VergleichsOperatoren, false, false, Brackets);
        if (i > -1) {
            if (i < 1 && check != "!") { return null; } // <1, weil ja mindestens ein Zeichen vorher sein MUSS!

            if (i >= txt.Length - 1) { return null; } // siehe oben

            #region Die Werte vor und nach dem Trennzeichen in den Variablen v1 und v2 ablegen

            #region Ersten Wert als s1 ermitteln

            var s1 = txt[..i];
            ScriptVariable? v1 = null;
            if (!string.IsNullOrEmpty(s1)) {
                var tmp1 = GetVariableByParsing(s1, varCol, scp);
                if (tmp1.Failed) { return null; }
                v1 = tmp1.ReturnValue;
            } else {
                if (check != "!") { return null; }
            }

            #endregion

            #region Zweiten Wert als s2 ermitteln

            var s2 = txt[(i + check.Length)..];
            if (string.IsNullOrEmpty(s2)) { return null; }

            var tmp2 = GetVariableByParsing(s2, varCol, scp);
            if (tmp2.Failed) { return null; }

            var v2 = tmp2.ReturnValue;

            #endregion

            // V2 braucht nicht peprüft werden, muss ja eh der gleiche TYpe wie V1 sein
            if (v1 is not null) {
                if (v1.MyClassId != v2?.MyClassId) { return null; }
            } else {
                if (v2 is not BoolScriptVariable) { return null; }
            }

            #endregion

            switch (check) {
                case "==": {
                        if (v1 is null) { return null; }
                        return v1.ValueForReplace == v2.ValueForReplace;
                    }

                case "!=": {
                        if (v1 is null) { return null; }
                        return v1.ValueForReplace != v2.ValueForReplace;
                    }

                case ">=": {
                        if (v1 is not DoubleScriptVariable v1Fl) { return null; }
                        if (v2 is not DoubleScriptVariable v2Fl) { return null; }
                        return v1Fl.ValueNum >= v2Fl.ValueNum;
                    }

                case "<=": {
                        if (v1 is not DoubleScriptVariable v1Fl) { return null; }
                        if (v2 is not DoubleScriptVariable v2Fl) { return null; }
                        return v1Fl.ValueNum <= v2Fl.ValueNum;
                    }

                case "<": {
                        if (v1 is not DoubleScriptVariable v1Fl) { return null; }
                        if (v2 is not DoubleScriptVariable v2Fl) { return null; }
                        return v1Fl.ValueNum < v2Fl.ValueNum;
                    }

                case ">": {
                        if (v1 is not DoubleScriptVariable v1Fl) { return null; }
                        if (v2 is not DoubleScriptVariable v2Fl) { return null; }
                        return v1Fl.ValueNum > v2Fl.ValueNum;
                    }

                case "||": {
                        if (v1 is not BoolScriptVariable v1Bo) { return null; }
                        if (v2 is not BoolScriptVariable v2Bo) { return null; }
                        return v1Bo.ValueBool || v2Bo.ValueBool;
                    }

                case "&&": {
                        if (v1 is not BoolScriptVariable v1Bo) { return null; }
                        if (v2 is not BoolScriptVariable v2Bo) { return null; }
                        return v1Bo.ValueBool && v2Bo.ValueBool;
                    }

                case "!": {
                        // S1 dürfte eigentlich nie was sein: !False||!false
                        // entweder ist es ganz am anfang, oder direkt nach einem Trenneichen
                        if (v2 is not BoolScriptVariable v2Bo) { return null; }
                        return !v2Bo.ValueBool;
                    }
            }
        }

        #endregion

        return null;
    }

    #endregion
}
