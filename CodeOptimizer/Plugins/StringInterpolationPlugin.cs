// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

namespace CodeOptimizer.Plugins;

/// <summary>
/// Wandelt einzeilige String-Konkatenationen mit '+' in interpolierte Strings um; bereits interpolierte
/// Glieder werden übernommen, sodass Mischformen wie Variable + $"..." zu einem Literal zusammenwachsen.
/// Ketten ohne Variablen-Anteil werden zu einem einzelnen Literal verschmolzen.
/// Verbatim- und Raw-Literale, komplexe Operanden (z. B. ternäre Ausdrücke) und Ketten über mehrere Zeilen bleiben unangetastet.
/// Vor const-, case- und ähnlichen konstanten Kontexten wird nicht umgebaut.
/// </summary>
public partial class StringInterpolationPlugin : CodeOptimizerPlugin {

    #region Fields

    /// <summary>
    /// Methodennamen, deren Interpolations-Argumente ohne IFormatProvider den CA1305-Fehler auslösen.
    /// </summary>
    private static readonly string[] AnalyzerSensitiveNames = ["AppendLine", "AppendFormat", "Append", "WriteLine", "Write", "Format"];

    /// <summary>
    /// Einfaches String-Literal (nicht verbatim, nicht interpoliert, kein Raw-String).
    /// </summary>
    private const string PlainLiteral = @"""(?:[^""\\\r\n]|\\.)*""";

    /// <summary>
    /// Einfaches String-Literal, das nicht direkt hinter @, $ oder einem anderen Literal steht.
    /// </summary>
    private const string GuardedLiteral = @"(?<![@$""])""(?:[^""\\\r\n]|\\.)*""";

    /// <summary>
    /// Einfaches interpoliertes Literal; Löcher mit einer Ebene Klammer-Verschachtelung und ohne Anführungszeichen.
    /// Rohe Zeilenumbrüche sind ausgeschlossen - ein "$" am Ende eines gewöhnlichen Literals bildet sonst
    /// über die Folgezeilen ein Pseudo-Literal, das echte Ketten beim Scannen verdeckt.
    /// </summary>
    private const string InterpolatedLiteral = @"(?<![@$])\$""(?:[^""{}\\\r\n]|\\.|{(?:[^{}]|{[^{}]*})*})*""";

    /// <summary>
    /// Argumentliste mit ausgeglichener Klammerung; verträgt String-Literale und eine weitere Klammer-Ebene.
    /// </summary>
    private const string BalancedArgs = @"(?:" + GuardedLiteral + @"|[^()""]|\((?:[^()]|\([^()]*\))*\))*";

    /// <summary>
    /// Einfacher Empfänger: Bezeichner-Kette mit Indexern und Null-Conditional-Zeichen.
    /// </summary>
    private const string Receiver = @"(?:[\w.\[\]]+\??\.)*[\w.\[\]]+";

    /// <summary>
    /// Aufruf-Kette: Klammern direkt oder nach Punkt bzw. Null-Conditional.
    /// </summary>
    private const string CallTail = @"(?:(?:\??\.\w+)?\(" + BalancedArgs + @"\))*";

    /// <summary>
    /// Erlaubter Operand eines Interpolationslochs: Empfänger optional mit Aufruf-Kette.
    /// </summary>
    private const string Operand = Receiver + CallTail;

    #endregion

    #region Properties

    public override string Name => "String-Interpolation";

    public override ImageCode Symbol => ImageCode.Gänsefüßchen;

    public override string QuickInfo => "Wandelt \"text \" + variable + \" text\" in $\"text {variable} text\" um; auch variable + $\"text\" wächst zu einem Literal zusammen. Reine Literal-Ketten werden verschmolzen, Ketten über mehrere Zeilen bleiben stehen.";

    public override int Order => 35;

    #endregion

    #region Methods

    public override string Execute(string rootPath) {
        var interpolated = 0;
        var merged = 0;
        var totalFiles = 0;
        var skipped = new List<string>();

        foreach (var file in SourceFiles.Enumerate(rootPath)) {
            // Dateien ohne gültiges UTF-8 dürfen nicht umgeschrieben werden - das übernimmt das Encoding-Modul
            if (!SourceFiles.IsUtf8(file)) {
                skipped.Add(file);
                continue;
            }

            var content = IO.ReadAllText(file);
            var original = content;
            var kinds = new CsSanitizer().SanitizeKinds(content);

            // Lambda nötig: der Evaluator braucht Zugriff auf kinds und die Zähler
            content = ChainRegex().Replace(content, m => {
                if (!CsSanitizer.IsCodeWithLiteral(kinds, m)) { return m.Value; }

                // Trenner-Plus müssen echter Code sein; ein Plus aus einem String-Inhalt ist ein Pseudo-Treffer
                foreach (Capture p in m.Groups["plus"].Captures) {
                    if (kinds[p.Index] != CsSanitizer.KindCode) { return m.Value; }
                }

                // Ketten über mehrere Zeilen bleiben stehen
                if (m.Value.Contains('\n') || m.Value.Contains('\r')) { return m.Value; }

                // Analyzer-sensible Aufrufe (AppendLine, Write, ...) bleiben Konkatenation, sonst löst CA1305 aus
                if (IsAnalyzerSensitiveCall(content, kinds, m.Index)) { return m.Value; }

                var replacement = Fold(m);

                if (replacement == m.Value) { return m.Value; }

                if (replacement[0] == '$') { interpolated++; } else { merged++; }

                return replacement;
            });

            if (!WriteIfReallyChanged(file, original, content)) { continue; }
            totalFiles++;
        }

        var report = new StringBuilder();
        report.AppendLine("=== String-Interpolation ===");
        report.AppendLine(CultureInfo.InvariantCulture, $"Konkatenationen interpoliert: {interpolated}");
        report.AppendLine(CultureInfo.InvariantCulture, $"Literale verschmolzen:        {merged}");
        report.AppendLine(CultureInfo.InvariantCulture, $"Dateien geändert:             {totalFiles}");
        AppendSkipped(report, skipped);
        return report.ToString();
    }

    /// <summary>
    /// Baut den Ersatz für eine Konkatenations-Kette: interpoliertes Literal bei Variablen- oder Interpolations-Anteil,
    /// sonst ein verschmolzenes reines Literal. Ketten ohne Literal-Anteil bleiben unverändert.
    /// </summary>
    private static string Fold(Match m) {
        var first = m.Groups["first"].Value;
        var parts = m.Groups["part"].Captures;

        var firstIsLiteral = first[0] is '"' or '$';
        var hasOperand = !firstIsLiteral;
        var hasInterpolated = first[0] == '$';

        for (var i = 0; i < parts.Count; i++) {
            var c = parts[i].Value[0];
            if (c == '"') { continue; }
            if (c == '$') { hasInterpolated = true; } else { hasOperand = true; }
        }

        // Beginnt die Kette nicht mit einem Literal, ist der Ergebnistyp nur gesichert, wenn das zweite
        // Glied ein String-Glied ist; sonst kann vor dem ersten String-Glied numerisch addiert werden
        if (!firstIsLiteral && parts.Count > 0 && parts[0].Value[0] is not '"' and not '$') { return m.Value; }

        // Beginnt die Kette nicht mit einem Literal, ist der Ergebnistyp nicht gesichert (z. B. numerische Addition);
        // nur ein interpolierter Teil macht die Umwandlung sicher
        if (!firstIsLiteral && !hasInterpolated) { return m.Value; }

        // Reine Literal-Ketten werden zu einem einzelnen Literal verschmolzen
        if (firstIsLiteral && !hasOperand && !hasInterpolated) {
            var plain = new StringBuilder(first[1..^1]);

            for (var i = 0; i < parts.Count; i++) {
                plain.Append(parts[i].Value[1..^1]);
            }

            return plain.Insert(0, "\"").Append('"').ToString();
        }

        // Operanden vorab prüfen, damit nichts halb ersetzt wird
        if (!firstIsLiteral && !IsSafeOperand(first)) { return m.Value; }

        for (var i = 0; i < parts.Count; i++) {
            var piece = parts[i].Value;
            if (piece[0] != '"' && piece[0] != '$' && !IsSafeOperand(piece)) { return m.Value; }
        }

        var result = new StringBuilder("$\"");
        AppendPiece(result, first);

        for (var i = 0; i < parts.Count; i++) {
            AppendPiece(result, parts[i].Value);
        }

        return result.Append('"').ToString();
    }

    /// <summary>
    /// Hängt ein Kettenglied an den Inhalt eines interpolierten Literals: Literaltext mit verdoppelten geschweiften
    /// Klammern, vorhandene Interpolation unverändert oder den Operanden als Loch.
    /// </summary>
    private static void AppendPiece(StringBuilder result, string piece) {
        if (piece[0] == '"') {
            result.Append(EscapeBraces(piece[1..^1]));
            return;
        }

        if (piece[0] == '$') {
            result.Append(piece[2..^1]);
            return;
        }

        result.Append('{').Append(piece).Append('}');
    }

    /// <summary>
    /// Verdoppelt geschweifte Klammern im Textanteil eines interpolierten Literals.
    /// </summary>
    private static string EscapeBraces(string text) => text.Replace("{", "{{").Replace("}", "}}");

    /// <summary>
    /// Liefert true, wenn der Treffer direkt Argument eines Analyzer-sensiblen Aufrufs ist;
    /// dort bleibt die Konkatenation stehen, damit CA1305 nicht auslöst.
    /// </summary>
    private static bool IsAnalyzerSensitiveCall(string content, string kinds, int index) {
        var b = index - 1;
        while (b >= 0 && char.IsWhiteSpace(content[b])) { b--; }

        foreach (var name in AnalyzerSensitiveNames) {
            var start = b - name.Length;

            if (start < 0 || content[start..b] != name) { continue; }
            if (kinds[start] != CsSanitizer.KindCode) { continue; }
            if (start > 0 && IsWordChar(content[start - 1])) { continue; }

            return true;
        }

        return false;
    }

    /// <summary>
    /// Liefert true, wenn das Zeichen ein Wortzeichen (Buchstabe, Ziffer, Unterstrich) ist.
    /// </summary>
    private static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c == '_';

    /// <summary>
    /// Liefert true, wenn der Operand in einem Interpolationsloch stehen darf: ausgeglichene Klammern und
    /// kein top-level Doppelpunkt (wäre als Format gelesen).
    /// </summary>
    private static bool IsSafeOperand(string operand) {
        var depth = 0;
        var inString = false;
        var i = 0;

        while (i < operand.Length) {
            var c = operand[i];
            i++;

            if (inString) {
                if (c == '\\') { i++; } else if (c == '"') { inString = false; }
                continue;
            }

            switch (c) {
                case '"':
                    inString = true;
                    break;
                case '(' or '[':
                    depth++;
                    break;
                case ')' or ']':
                    depth--;
                    if (depth < 0) { return false; }
                    break;
                case '{' or '}' or ';':
                    return false;
                case ':' when depth == 0:
                    return false;
            }
        }

        return depth == 0;
    }

    [GeneratedRegex(@"(?<!\bconst[ \t\r\n]+[\w.]+[ \t\r\n]+\w+[ \t\r\n]*=[ \t\r\n]*)(?<!case[ \t\r\n]+)(?<![@$""])(?<!\+[ \t\r\n]*)(?<first>" + PlainLiteral + @"|" + InterpolatedLiteral + @"|" + Operand + @")(?:[ \t\r\n]*(?<plus>\+)[ \t\r\n]*(?>(?<part>" + GuardedLiteral + @"|" + InterpolatedLiteral + @"|" + Operand + @")))+(?!\+\+)(?!--)(?![ \t\r\n]*\+)(?![ \t\r\n]*[.\[<(?])(?![ \t\r\n]*!(?!=))")]
    private static partial Regex ChainRegex();

    #endregion
}
