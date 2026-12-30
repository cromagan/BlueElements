// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.Buffers;

namespace BlueBasics.ClassesStatic;

public static class MathFormulaParser {

    private static readonly SearchValues<char> AllowedChars = SearchValues.Create(Char_Numerals + ".,()+-/*^");

    #region Methods

    public static double? Ergebnis(string formel) {
        formel = formel.Replace(" ", string.Empty);
        return formel.Length == 0 || formel.AsSpan().ContainsAnyExcept(AllowedChars) ? null : ErgebnisCore(formel);
    }

    public static int LastMinusIndex(string formel) {
        for (var i = formel.Length - 1; i > 0; i--) {
            // Binäres Minus nach einer Ziffer oder schließenden Klammer.
            if (formel[i] == '-' && (char.IsDigit(formel[i - 1]) || formel[i - 1] == ')')) { return i; }
        }
        return -1;
    }

    private static double? ErgebnisCore(string formel) {
        while (true) {
            // Nur Klammern um den gesamten Ausdruck entfernen.
            while (formel.IsEnclosedBy('(', ')')) {
                formel = formel[1..^1];
            }

            formel = NormalisiereVorzeichen(formel);
            // Führendes + entfernen
            if (formel.StartsWith('+')) { formel = formel[1..]; }

            // Klammern von innen nach außen auflösen.
            var a = formel.LastIndexOf('(');
            if (a < 0) { break; }
            var e = formel.IndexOf(')', a);
            if (e < 0 || ErgebnisCore(formel[(a + 1)..e]) is not { } replacer) { return null; }
            // Zwischenergebnisse kulturunabhängig runden.
            var repString = replacer.ToString("0.#############################", CultureInfo.InvariantCulture);
            formel = string.Concat(formel.AsSpan(0, a), repString, formel.AsSpan(e + 1));
        }

        // Pro Priorität von links nach rechts rechnen, auch bei Potenzen.
        double? sum = null;
        double? product = null;
        double? power = null;
        var add = '+';
        var mult = '*';
        var start = 0;
        for (var i = 0; i <= formel.Length; i++) {
            var op = i == formel.Length ? '\0' : formel[i];
            // Ein negatives Zahlliteral beginnt direkt am Anfang des Operanden.
            if (char.IsAsciiDigit(op) || op is '.' or ',' || (op == '-' && i == start)) { continue; }
            if (i == start || (op == '-' && !char.IsAsciiDigit(formel[i - 1])) ||
                !DoubleTryParse(formel.AsSpan(start, i - start), out var value)) { return null; }
            start = i + 1;

            // Ebene 3: ^
            power = power is { } basis ? Math.Pow(basis, value) : value;
            if (op == '^') { continue; }

            // Ebene 2: * /
            if (product is null) {
                product = power;
            } else if (mult == '*') {
                product *= power;
            } else {
                if (power == 0) { return null; }
                product /= power;
            }
            power = null;
            if (op is '*' or '/') {
                mult = op;
                continue;
            }

            // Ebene 1: + -
            if (sum is null) {
                sum = product;
            } else if (add == '+') {
                sum += product;
            } else {
                sum -= product;
            }
            product = null;
            if (op == '\0') { return sum; }
            if (op is not ('+' or '-')) { return null; }
            add = op;
        }
        return null;
    }

    private static string NormalisiereVorzeichen(string f) {
        var first = f.AsSpan().IndexOfAny('+', '-');
        if (first < 0 || f.AsSpan(first + 1).IndexOfAny('+', '-') < 0) { return f; }
        // Wiederholen bis stabil
        while (true) {
            var alt = f;
            f = f.Replace("++", "+")
                 .Replace("--", "+")
                 .Replace("+-", "-")
                 .Replace("-+", "-");
            if (f == alt) { return f; }
        }
    }

    #endregion
}