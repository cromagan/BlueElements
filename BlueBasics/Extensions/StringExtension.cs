// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace BlueBasics;

public static partial class Extensions {

    #region Methods

    /// <summary>
    /// Gibt eine Liste aller erkannten Wörter des Textes zurück.
    /// Mit Doppeleten und unsortiert.
    /// </summary>
    /// <param name="input"></param>
    /// <returns></returns>
    public static IEnumerable<string> AllWords(this string input) {
        input = " " + input + " ";
        var position = 0;
        var lastSeperator = 0;
        while (true) {
            position++;
            if (position >= input.Length) { yield break; }

            if (!WordSeparators.Contains(input[position])) { continue; }

            if (position > lastSeperator + 1) {
                yield return input[(lastSeperator + 1)..position];
            }
            lastSeperator = position;
        }
    }

    public static string CompareKey(this string isValue, SortierTyp sortType) {
        switch (sortType) {
            case SortierTyp.ZahlenwertInt:
                if (string.IsNullOrEmpty(isValue)) { return $"{SecondSortChar}AA0000000000"; }
                if (int.TryParse(isValue, out var w)) {
                    if (w >= 0) { return $"{SecondSortChar}XA{w.ToString10()}"; }

                    // Negative Werte: Ziffern 9-komplementieren, damit der Textvergleich aufsteigend bleibt.
                    var t = w.ToString10();
                    Span<char> chars = stackalloc char[t.Length - 1];
                    for (var i = 0; i < chars.Length; i++) {
                        chars[i] = (char)('0' + ('9' - t[i + 1]));
                    }

                    return $"{SecondSortChar}X-{chars}";
                }

                return $"{SecondSortChar}A{isValue}";

            case SortierTyp.Original_String:
                return $"{SecondSortChar}{isValue}";

            case SortierTyp.Sprachneutral_String:

                if (string.IsNullOrEmpty(isValue)) { return string.Empty; }

                return $"{SecondSortChar}{isValue.Sprachneutral()}";

            case SortierTyp.ZahlenwertFloat:
                if (DoubleTryParse(isValue, out var dw)) {
                    var t = dw.ToString10_3();
                    if (!t.Contains(',')) { t += ",000"; }

                    if (dw < 0) {
                        // Transformiere negative Werte, damit größere Beträge (stärker negativ) lexikographisch zuerst kommen.
                        // Vorgehen: Ziffern (ohne Komma) 9-komplementieren.
                        // t Format: -dddddddddd,ddd (Länge 15), bereits 10 Stellen vor Komma + 3 Nachkommastellen.
                        if (t.Length >= 15 && t[0] == '-') {
                            var core = t.AsSpan(1);
                            Span<char> chars = stackalloc char[core.Length];
                            core.CopyTo(chars);
                            for (var i = 0; i < chars.Length; i++) {
                                var c = chars[i];
                                if (c is >= '0' and <= '9') { chars[i] = (char)('0' + ('9' - c)); }
                            }
                            t = $"-{chars}";
                        }
                    } else {
                        t = $"A{t}"; // positives Kennzeichen
                    }

                    t = t.PadRight(15, '0');
                    return $"{SecondSortChar}X{t}";
                }

                return $"{SecondSortChar}A{isValue}";

            case SortierTyp.Datum_Uhrzeit:
                return DateTimeTryParse(isValue, out var d) ? $"{SecondSortChar}A{d.ToString1()}" : $"{SecondSortChar}A{isValue}";

            default:
                Develop.DebugPrint(sortType);
                return $"{SecondSortChar}{isValue}";
        }
    }

    public static bool ContainsOnlyChars(this string tXt, string chars) {
        var charSet = chars.AsSpan();
        for (var i = 0; i < tXt.Length; i++) {
            var found = false;
            for (var j = 0; j < charSet.Length; j++) {
                if (tXt[i] == charSet[j]) { found = true; break; }
            }
            if (!found) { return false; }
        }
        return true;
    }

    public static string ConvertFromHtmlToRich(this string txt) {
        if (string.IsNullOrEmpty(txt)) { return string.Empty; }

        if (!txt.AsSpan().ContainsAny('<', '\r')) { return txt; }

        // Platz für mögliche Ersetzungen.
        var sb = new StringBuilder(txt.Length + (txt.Length / 10));

        // Einmaliger Durchlauf durch den String
        for (var i = 0; i < txt.Length; i++) {
            if (txt[i] == '\r' && i + 1 < txt.Length && txt[i + 1] == '\n') {
                sb.Append("<br>");
                i++; // Überspringe das \n
            } else if (txt[i] == '<' && i + 1 < txt.Length && txt[i + 1] == '<' && i + 2 < txt.Length && txt[i + 2] == '>') {
                sb.Append("&lt;");
                i += 2; // Überspringe die restlichen Zeichen
            } else if (txt[i] == '<' && i + 1 < txt.Length && txt[i + 1] == '>' && i + 2 < txt.Length && txt[i + 2] == '>') {
                sb.Append("&gt;");
                i += 2; // Überspringe die restlichen Zeichen
            } else {
                sb.Append(txt[i]);
            }
        }

        return sb.ToString();
    }

    /// <summary>
    /// Zählt, wie oft ein einzelnes Zeichen bis zu einer bestimmten Position vorkommt
    /// </summary>
    public static int CountChar(this string text, char character, int? maxPosition = null) {
        if (string.IsNullOrEmpty(text)) { return 0; }

        var endPos = maxPosition.HasValue ? Math.Min(maxPosition.Value, text.Length) : text.Length;
        if (endPos <= 0) {
            return 0;
        }

        return text.AsSpan(0, endPos).Count(character);
    }

    /// <summary>
    /// Zählt, wie oft ein String-Wert im gesamten Text vorkommt
    /// </summary>
    public static int CountString(this string text, string value) {
        if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(value)) {
            return 0;
        }

        var count = 0;
        var index = 0;

        while ((index = text.IndexOf(value, index, StringComparison.Ordinal)) != -1) {
            count++;
            index += value.Length;
        }

        return count;
    }

    /// <summary>
    /// Primitive Methode. Ersetzt nur Umlaute und \r
    /// Besser: Siehe StringAsciiToHTML
    /// </summary>
    /// <param name="text"></param>
    /// <returns></returns>
    public static string CreateHtmlCodes(this string text) {
        if (string.IsNullOrEmpty(text)) { return string.Empty; }

        var result = new StringBuilder(text.Length * 2);
        var matches = HtmlTagRegex().Matches(text);
        var lastIndex = 0;

        foreach (Match match in matches) {
            if (match.Index > lastIndex) {
                var segment = text[lastIndex..match.Index];
                segment = System.Net.WebUtility.HtmlDecode(segment);
                segment = System.Net.WebUtility.HtmlEncode(segment).Replace("\r\n", "<br>").Replace("\r", "<br>").Replace("\n", "<br>");
                result.Append(segment);
            }

            result.Append(match.Value);
            lastIndex = match.Index + match.Length;
        }

        if (lastIndex < text.Length) {
            var segment = text[lastIndex..];
            segment = System.Net.WebUtility.HtmlDecode(segment);
            segment = System.Net.WebUtility.HtmlEncode(segment).Replace("\r\n", "<br>").Replace("\n", "<br>");
            result.Append(segment);
        }

        return result.ToString();
    }

    public static string CutToUtf8Length(this string str, int byteLength) {
        var byteArray = Encoding.UTF8.GetBytes(str);

        if (byteArray.Length <= byteLength) { return str; }

        var bytePointer = byteLength;

        // Check high bit to see if we're [potentially] in the middle of a multi-byte char
        if (bytePointer >= 0
            && (byteArray[bytePointer] & Convert.ToByte("10000000", 2)) > 0) {
            // If so, keep walking back until we have a byte starting with `11`,
            // which means the first byte of a multi-byte UTF8 character.
            while (bytePointer >= 0
                && Convert.ToByte("11000000", 2) != (byteArray[bytePointer] & Convert.ToByte("11000000", 2))) {
                bytePointer--;
            }
        }

        return bytePointer > 0 ? Encoding.UTF8.GetString(byteArray, 0, bytePointer) : string.Empty;
    }

    /// <summary>
    /// Löst Escape-Sequenzen (z.B. die Zeichenfolge Backslash-r) in die
    /// tatsächlichen Steuerzeichen auf. Unterstützt: \r, \n, \t, \0.
    /// </summary>
    public static string DecodeControlChars(this string s) {
        if (string.IsNullOrEmpty(s) || !s.Contains('\\')) { return s; }
        return s.Replace("\\r", "\r").Replace("\\n", "\n").Replace("\\t", "\t").Replace("\\0", "\0");
    }

    public static string? Decrypt(this string cipherText, string key) {
        key += "!äQsWERadf§$%öü,";
        var keyBytes = new Rfc2898DeriveBytes(key, new byte[8], 1000);

        try {
            var buffer = Convert.FromBase64String(cipherText);

            //key = (key + "!äQsWERadf§$%öü,").Substring(0, 16);

            using var aes = Aes.Create();
            aes.KeySize = 128;
            aes.BlockSize = 128;
            aes.Mode = CipherMode.CBC;
            aes.Padding = PaddingMode.PKCS7;
            aes.Key = keyBytes.GetBytes(aes.KeySize / 8);
            aes.IV = new byte[aes.BlockSize / 8];
            var decryptor = aes.CreateDecryptor(aes.Key, aes.IV);

            using var memoryStream = new System.IO.MemoryStream(buffer);
            using var cryptoStream = new CryptoStream(memoryStream, decryptor, CryptoStreamMode.Read);
            using var streamReader = new System.IO.StreamReader(cryptoStream);
            return streamReader.ReadToEnd();
        } catch { return null; }
    }

    /// <summary>
    /// Entfernt alle doppelten Zeichen (zeichenweise, nicht nur aufeinanderfolgende)
    /// und sortiert die verbleibenden nach OrdinalIgnoreCase.
    /// </summary>
    public static string DistinctCharsSorted(this string input) {
        if (string.IsNullOrEmpty(input)) { return string.Empty; }
        return string.Concat(input.Distinct().OrderBy(c => c.ToString(), StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Inverse zu DecodeControlChars: Wandelt tatsächliche
    /// Steuerzeichen (\r, \n, \t, \0) in ihre Escape-Sequenz-Darstellung um.
    /// </summary>
    public static string EncodeControlChars(this string s) {
        if (string.IsNullOrEmpty(s)) { return s; }
        return s.Replace("\r", "\\r").Replace("\n", "\\n").Replace("\t", "\\t").Replace("\0", "\\0");
    }

    public static string? Encrypt(this string plainText, string key) {
        try {
            byte[] array;

            key += "!äQsWERadf§$%öü,";
            var keyBytes = new Rfc2898DeriveBytes(key, new byte[8], 1000);

            using var aes = Aes.Create();
            aes.KeySize = 128;
            aes.BlockSize = 128;
            aes.Mode = CipherMode.CBC;
            aes.Padding = PaddingMode.PKCS7;
            aes.Key = keyBytes.GetBytes(aes.KeySize / 8);
            aes.IV = new byte[aes.BlockSize / 8];

            var encryptor = aes.CreateEncryptor(aes.Key, aes.IV);

            using var memoryStream = new System.IO.MemoryStream();
            using var cryptoStream = new CryptoStream(memoryStream, encryptor, CryptoStreamMode.Write);
            using var streamWriter = new System.IO.StreamWriter(cryptoStream);
            streamWriter.Write(plainText);
            streamWriter.Dispose();

            array = memoryStream.ToArray();

            return Convert.ToBase64String(array);
        } catch { return null; }
    }

    public static string EscapeUnicode(this string input) {
        if (string.IsNullOrEmpty(input)) { return string.Empty; }

        try {
            var result = new StringBuilder(input.Length);
            foreach (var c in input) {
                if (c > 127) { // Nicht-ASCII Zeichen
                    result.Append("\\u");
                    result.Append(((int)c).ToString("X4", CultureInfo.InvariantCulture));
                } else {
                    result.Append(c);
                }
            }
            return result.ToString();
        } catch (Exception ex) {
            Develop.DebugPrint("Fehler beim Konvertieren", ex);
            return input;
        }
    }

    public static string FromNonCritical(this string txt) {
        if (string.IsNullOrEmpty(txt)) { return string.Empty; }
        if (txt.Length < 3) { return txt; }

        // Quick check - wenn keine codierten Zeichen vorhanden, direkt zurückgeben
        if (!txt.Contains('[')) { return txt; }

        var result = new StringBuilder(txt.Length);

        for (var i = 0; i < txt.Length; i++) {
            // Prüfe auf Pattern [X]
            if (i <= txt.Length - 3 && txt[i] == '[' && txt[i + 2] == ']') {
                var patternChar = txt[i + 1];

                switch (patternChar) {
                    case 'A':
                        result.Append(';');
                        break;

                    case 'B':
                        result.Append('<');
                        break;

                    case 'C':
                        result.Append('>');
                        break;

                    case 'D':
                        result.Append("\r\n");
                        break;

                    case 'E':
                        result.Append('\r');
                        break;

                    case 'F':
                        result.Append('\n');
                        break;

                    case 'G':
                        result.Append('|');
                        break;

                    case 'H':
                        result.Append('}');
                        break;

                    case 'I':
                        result.Append('{');
                        break;

                    case 'J':
                        result.Append('=');
                        break;

                    case 'K':
                        result.Append(',');
                        break;

                    case 'L':
                        result.Append('&');
                        break;

                    case 'M':
                        result.Append('/');
                        break;

                    case 'N':
                        result.Append('"');
                        break;

                    case 'Z':
                        result.Append('[');
                        break;

                    default:
                        result.Append(txt[i]);
                        continue; // i wird nicht um 2 erhöht
                }

                i += 2;
            } else {
                result.Append(txt[i]);
            }
        }

        return result.ToString();
    }

    public static bool FromPlusMinus(this string value) {
        if (string.IsNullOrEmpty(value)) { return false; }
        switch (value.ToLowerInvariant()) {
            case "+":
            case "wahr":
            case "true":
                return true;

            case "-":
            case "falsch":
            case "false":
            case "":
                return false;

            default:
                //Develop.DebugPrint($"'{value}' unbekannt!");
                return false;
        }
    }

    /// <summary>
    /// Teilt einen String, der geparsed werden kann in seine Bestandteile auf.
    /// </summary>
    /// <param name="value">Ein String, der mit { beginnt. Z.B. {Wert=100, Wert2=150}</param>
    /// <param name="bracketOpen">Das öffnende Klammerzeichen.</param>
    /// <param name="bracketClose">Das schließende Klammerzeichen.</param>
    /// <param name="separator">Das Trennzeichen zwischen den Schlüssel-Wert-Paaren.</param>
    /// <returns>Gibt immer eine List zurück.</returns>
    public static List<KeyValuePair<string, string>>? GetAllTags(this string value, char bracketOpen = '{', char bracketClose = '}', char separator = ',') {
        if (string.IsNullOrEmpty(value)) { return null; }

        Dictionary<char, char>? brackets = null;
        var start = 0;
        var hasBrackets = bracketOpen != '\0';

        if (hasBrackets) {
            if (value.Length < 2) { return null; }
            if (value.Length == 2) { return []; }

            if (value[0] != bracketOpen) { return null; }
            if (value[^1] != bracketClose) { return null; }
            brackets = new() { { bracketOpen, bracketClose } };
            start = 1;
        }

        List<KeyValuePair<string, string>> result = [];

        var noarunde = true;
        do {
            var (gleichpos, _) = NextText(value, start, EqualsSign, false, false, brackets);
            if (gleichpos < 0) {
                Develop.DebugPrint($"Parsen nicht möglich:{value}");
                return null;
            }

            var tag = value[start..gleichpos].Trim().ToLowerInvariant();
            tag = tag.Trim(' ');
            tag = tag.Trim(separator);
            tag = tag.Trim(' ');
            if (string.IsNullOrEmpty(tag)) {
                Develop.DebugPrint($"Parsen nicht möglich:{value}");
                return null;
            }

            var (kommapos, _) = NextText(value, gleichpos, [separator.ToString()], false, hasBrackets, brackets);

            string tagval;
            if (kommapos < 0) {
                tagval = hasBrackets
                    ? value[(gleichpos + 1)..^1].Trim()
                    : value[(gleichpos + 1)..].Trim();
                noarunde = false;
            } else {
                tagval = value[(gleichpos + 1)..kommapos].Trim();

                if (hasBrackets) {
                    var test = value[kommapos..];
                    if (test == $"{separator}{bracketClose}" || test == $"{separator} {bracketClose}" || test == $"{separator} {separator} {bracketClose}" || test == $"{separator}{separator}{bracketClose}" || test == $"{separator} {separator}{bracketClose}") { noarunde = false; }
                }
            }

            if (tagval.IsEnclosedBy('"', '"')) {
                tagval = tagval[1..^1];
            }

            result.Add(new KeyValuePair<string, string>(tag, tagval));
            start = kommapos + 1;
        }
        while (noarunde);
        return result;
    }

    /// <summary>
    /// Wandelt HTML in reinen Text um: loest Entities auf, wandelt Umbruch-Tags
    /// in Zeilenumbrüche und entfernt alle übrigen Tags.
    /// </summary>
    public static string HtmlToPlain(this string text) {
        if (string.IsNullOrEmpty(text)) { return string.Empty; }
        var decoded = System.Net.WebUtility.HtmlDecode(text);
        return HtmlBreakTagRegex().Replace(decoded, "\r\n").RemoveXmlTags();
    }

    public static int IndexOfWord(this string input, string value, int startIndex, RegexOptions options) {
        if (string.IsNullOrEmpty(input) || string.IsNullOrEmpty(value)) { return -1; }

        // Im Latin-1-Bereich gibt es keine kombinierenden Zeichen. Die Wortgrenzen sind dort direkt prüfbar.
        if (options is RegexOptions.None or RegexOptions.IgnoreCase &&
            !input.AsSpan().ContainsAnyExceptInRange('\0', '\u00ff') && !value.AsSpan().ContainsAnyExceptInRange('\0', '\u00ff')) {
            var comparison = options == RegexOptions.None ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
            var index = startIndex;
            while ((index = input.IndexOf(value, index, comparison)) >= 0) {
                var end = index + value.Length;
                if ((index == 0 || !char.IsLetter(input[index - 1]) && !char.IsNumber(input[index - 1])) &&
                    (end == input.Length || !char.IsLetter(input[end]) && !char.IsNumber(input[end]))) { return index; }
                index++;
            }
            return -1;
        }

        // Unicode-Wortgrenzen definieren: Buchstaben und Zahlen gelten als Wortzeichen
        // \p{L} - alle Buchstaben (Letter)
        // \p{N} - alle Ziffern (Number)
        // \p{M} - alle Markierungen/Akzente (Mark)

        var pattern = $@"(?<![\p{{L}}\p{{N}}\p{{M}}]){Regex.Escape(value)}(?![\p{{L}}\p{{N}}\p{{M}}])";

        // IgnoreCase-Option, falls benötigt
        var actualOptions = options;
        if ((options & RegexOptions.IgnoreCase) != 0) {
            // CultureInvariant für bessere Handhabung internationaler Zeichen
            actualOptions |= RegexOptions.CultureInvariant;
        }

        var regex = new Regex(pattern, actualOptions);
        var match = regex.Match(input, startIndex);

        return match.Success ? match.Index : -1;
    }

    public static string Insert(this string tXt, char insertTxt, char afterTxt, string whenNotContais) {
        if (string.IsNullOrEmpty(tXt)) { return string.Empty; }

        // StringBuilder ist bei vielen Manipulationen deutlich schneller als String-Konkatenation
        var sb = new StringBuilder(tXt.Length + 10); // Puffer für neue Zeichen einplanen

        for (var i = 0; i < tXt.Length; i++) {
            var currentChar = tXt[i];
            sb.Append(currentChar);

            if (currentChar == afterTxt) {
                var nextIdx = i + 1;
                // Prüfen, ob wir am Ende sind oder das nächste Zeichen NICHT in der Verbotsliste steht
                if (nextIdx == tXt.Length || !whenNotContais.Contains(tXt[nextIdx])) {
                    sb.Append(insertTxt);
                    // Keine manuelle Index-Verschiebung nötig, da wir den Original-String durchlaufen
                }
            }
        }

        return sb.ToString();
    }

    public static bool IsDateTime(this string? txt) => txt is not null && DateTimeTryParse(txt, out _);

    public static bool IsDouble(this string? txt) => txt is not null && DoubleTryParse(txt, out _);

    public static bool IsEnclosedBy(this string f, char charStart, char charEnd) {
        if (string.IsNullOrEmpty(f) || f.Length < 2) { return false; }
        if (f[0] != charStart || f[^1] != charEnd) { return false; }

        // Sonderfall: Start- und Endzeichen sind identisch (z.B. Anführungszeichen)
        if (charStart == charEnd) {
            var (p1, _) = NextText(f, 1, [charStart.ToString()], false, false, null);
            return p1 == f.Length - 1;
        }
        // Standardfall: Unterschiedliche Klammern (z.B. '(' und ')')
        var (pose, _) = NextText(f, 0, [charEnd.ToString()], false, false, Brackets);
        return pose == f.Length - 1;
    }

    public static bool IsLong(this string? txt) => txt is not null && long.TryParse(txt, out _);

    public static bool IsNumeral(this string? txt) => txt is not null && (txt.IsLong() || txt.IsDouble());

    public static string Left(this string value, int length) {
        if (string.IsNullOrEmpty(value) || length <= 0) {
            return string.Empty;
        }

        return length < value.Length ? value[..length] : value;
    }

    public static (int pos, string which) NextText(string txt, int startpos, List<string> searchfor, bool checkforSeparatorbefore, bool checkforSeparatorafter, Dictionary<char, char>? brackets) {
        var gans = false;
        var pos = startpos;
        var maxl = txt.Length;

        // Die üblichen Klammern verwenden die vorbereiteten Tabellen.
        var standard = ReferenceEquals(brackets, Brackets);
        Dictionary<char, char>? closeToOpen = null;
        HashSet<char>? openChars = null;
        if (brackets is not null) {
            if (standard) {
                closeToOpen = BracketsCloseToOpen;
                openChars = BracketsOpen;
            } else {
                closeToOpen = new Dictionary<char, char>(brackets.Count);
                openChars = new HashSet<char>(brackets.Count);
                foreach (var kvp in brackets) {
                    closeToOpen[kvp.Value] = kvp.Key;
                    openChars.Add(kvp.Key);
                }
            }
        }

        Span<char> historie = stackalloc char[16];
        var tiefe = 0;
        var einzelzeichen = searchfor.Count == 1 && searchfor[0].Length == 1 && char.IsAscii(searchfor[0][0]) && !char.IsAsciiLetter(searchfor[0][0]);

        do {
            if (pos >= maxl) { return (-1, string.Empty); }

            var ch = txt[pos];

            var machtezu = false;

            #region Gänsefüßchen und Klammern zu machen

            if (gans) {
                // Innerhalb eines Texts zählen nur die Anführungszeichen.
                pos = txt.IndexOf('"', pos);
                if (pos < 0) { return (-1, string.Empty); }
                ch = '"';
                gans = false;
                machtezu = true;
            } else if (closeToOpen is not null && (!standard || ch is ')' or ']' or '}') && closeToOpen.TryGetValue(ch, out var openChar)) {
                if (tiefe == 0 || historie[tiefe - 1] != openChar) {
                    return (-1, string.Empty);
                }

                tiefe--;
                machtezu = true;
            }

            #endregion

            #region Den Text suchen

            if (!gans && tiefe == 0 && (!einzelzeichen || ch == searchfor[0][0])) {
                if (!checkforSeparatorbefore || pos == 0 || NextTextSeparators.Contains(txt[pos - 1])) {
                    foreach (var thisEnd in searchfor) {
                        if (pos + thisEnd.Length > maxl) { continue; }

                        if (txt.AsSpan(pos, thisEnd.Length).Equals(thisEnd.AsSpan(), StringComparison.OrdinalIgnoreCase)) {
                            if (!checkforSeparatorafter || pos + thisEnd.Length >= maxl || NextTextSeparators.Contains(txt[pos + thisEnd.Length])) {
                                return (pos, thisEnd);
                            }
                        }
                    }
                }
            }

            #endregion

            #region Gänsefüßchen und Klammern aufmachen

            if (!gans && !machtezu) {
                if (ch == '"') {
                    gans = true;  // Ab hier folgt ein String
                } else if (openChars is not null && (!standard || ch is '(' or '[' or '{') && openChars.Contains(ch)) {
                    if (tiefe == historie.Length) {
                        var mehr = new char[tiefe * 2];
                        historie.CopyTo(mehr);
                        historie = mehr;
                    }
                    historie[tiefe++] = ch;
                }
            }

            #endregion

            pos++;
        } while (true);
    }

    /// <summary>
    /// Normalisiert den Text: entfernt Kommentare, normalisiert Whitespace und ersetzt Zeilenumbrüche.
    /// Gibt ein OperationResult zurück, dessen OperationResult.Value
    /// bei Erfolg den normalisierten Text enthält. Schlägt die Normalisierung fehl (z. B. wegen
    /// fehlerhafter Anführungszeichen), ist das Ergebnis fehlerhaft und OperationResult.FailedReason
    /// beschreibt den Grund.
    /// </summary>
    public static OperationResult NormalizedText(this string txt, bool convertToUpperCase, bool supportDoubleQuotes, bool supportSingleQuotes, bool removesallpace, char lineBreakReplacement) {
        if (string.IsNullOrEmpty(txt)) { return new OperationResult(string.Empty); }

        var result = new StringBuilder(txt.Length);
        var inQuotes = false;
        var quoteChar = '\0';
        var comment = false;

        for (var pos = 0; pos < txt.Length; pos++) {
            var currentChar = txt[pos];
            var addChar = true;

            if (inQuotes) {
                // Innerhalb von Anführungszeichen
                if (currentChar == quoteChar) {
                    // Ende von Anführungszeichen
                    inQuotes = false;
                } else if (currentChar == '\r') {
                    // Zeilenumbruch innerhalb von Anführungszeichen ist ein Fehler
                    var errorText = result.ToString();
                    return OperationResult.Failed($"Fehler mit Anführungszeichen in Zeile {errorText.CountChar('¶', pos) + 1}");
                }
            } else {
                // Außerhalb von Anführungszeichen
                if ((supportDoubleQuotes && currentChar == '"') || (supportSingleQuotes && currentChar == '\'')) {
                    // Start von Anführungszeichen
                    if (!comment) {
                        inQuotes = true;
                        quoteChar = currentChar;
                    }
                } else if (currentChar == '/' && pos < txt.Length - 1 && txt[pos + 1] == '/') {
                    // Kommentar beginnt
                    comment = true;
                } else if (currentChar == '\r') {
                    // Zeilenumbruch

                    result.Append(lineBreakReplacement);

                    comment = false;
                    addChar = false;
                } else if (currentChar == '\n') {
                    // \n ebenfalls als Zeilenende behandeln: Sonst überlebt ein
                    // Kommentar bei LF-only-Texten bis zum Dateiende und verschluckt
                    // den restlichen Skripttext. Der Marker wird nur gesetzt, wenn
                    // nicht bereits einer endet (bei \r\n nicht doppelt zählen).
                    if (result.Length == 0 || result[^1] != lineBreakReplacement) {
                        result.Append(lineBreakReplacement);
                    }

                    comment = false;
                    addChar = false;
                } else if (currentChar is ' ' or '\t') {
                    // Leerzeichen und Tabs normalisieren, mehrfache Leerzeichen vermeiden

                    if (!removesallpace) {
                        if (result.Length > 0 &&
                          result[result.Length - 1] != ' ' &&
                          result[result.Length - 1] != lineBreakReplacement) {
                            result.Append(' ');
                        }
                    }
                    addChar = false;
                }
            }
            if (!comment && addChar) {
                var charToAdd = convertToUpperCase && !inQuotes ? char.ToUpperInvariant(currentChar) : currentChar;
                result.Append(charToAdd);
            }
        }

        if (inQuotes) {
            var errorText = result.ToString();
            return OperationResult.Failed($"Nicht geschlossene Anführungszeichen in Zeile {errorText.CountChar('¶', txt.Length - 1) + 1}");
        }

        return new OperationResult(result.ToString().Trim());
    }

    /// <summary>
    /// Löscht alle Zeichen - außder dem erlaubten - aus dem String. Gross- und Kleinschreibung wird unterschieden.
    /// "RemoveChars" macht das Gegenteil
    /// </summary>
    /// <param name="tXt">Der zu bereinigende Text</param>
    /// <param name="chars">Die noch erlaubten Zeichen</param>
    /// <returns>Der bereinigte Text mit nur noch den erlaubten Zeichen</returns>
    /// <remarks></remarks>
    public static string ReduceToChars(this string tXt, string chars) {
        if (string.IsNullOrEmpty(tXt) || string.IsNullOrEmpty(chars)) { return string.Empty; }

        var source = tXt.AsSpan();
        var searchSpace = chars.AsSpan();

        // Benutze einen ValueStringBuilder oder schätze die Kapazität
        var sb = new StringBuilder(tXt.Length);

        int pos;
        while ((pos = source.IndexOfAny(searchSpace)) != -1) {
            sb.Append(source[pos]);
            source = source.Slice(pos + 1);
        }

        return sb.ToString();
    }

    public static bool RegexMatch(this string txt, string regex) {
        try {
            return string.IsNullOrEmpty(regex) || new Regex(regex).IsMatch(txt);
        } catch {
            return false;
        }
    }

    /// <summary>
    /// Löscht alle angegebnen Zeichen aus dem String. Gross- und Kleinschreibung wird unterschieden.
    /// "ReduceToChars" macht das Gegenteil
    /// </summary>
    /// <param name="tXt">Der zu bereinigende Text</param>
    /// <param name="chars">Die zu entfernenden Zeichen</param>
    /// <returns>der bereinigte Text ohne die unerwünschten Zeichen</returns>
    /// <remarks></remarks>
    public static string RemoveChars(this string tXt, string chars) {
        if (string.IsNullOrEmpty(tXt) || string.IsNullOrEmpty(chars)) { return tXt; }

        var source = tXt.AsSpan();
        var searchSpace = chars.AsSpan();
        var sb = new StringBuilder(tXt.Length);

        int pos;
        // IndexOfAnyExcept findet das erste Zeichen, das NICHT in chars vorkommt
        while ((pos = source.IndexOfAnyExcept(searchSpace)) != -1) {
            sb.Append(source[pos]);
            source = source.Slice(pos + 1);
        }

        return sb.ToString();
    }

    public static string RemoveDuplicateChars(this string input) {
        if (string.IsNullOrEmpty(input)) {
            return string.Empty;
        }

        var result = new StringBuilder();
        char? previousChar = null;

        foreach (var currentChar in input) {
            if (previousChar != currentChar) {
                result.Append(currentChar);
                previousChar = currentChar;
            }
        }

        return result.ToString();
    }

    /// <summary>
    /// Entfernt alle unsichtbaren Zeichen: Steuer-, Format- (z. B. Zero-Width-Space, BOM),
    /// Kombinierende Zeichen, Surrogate und andere Leerzeichen-Varianten.
    /// Nur das normale Leerzeichen (U+0020) bleibt erhalten.
    /// </summary>
    public static string RemoveInvisibleChars(this string txt) {
        if (string.IsNullOrEmpty(txt)) { return string.Empty; }

        var sb = new StringBuilder(txt.Length);
        foreach (var c in txt) {
            if (c != ' '
                && (char.IsControl(c) || char.IsWhiteSpace(c)
                    || char.GetUnicodeCategory(c) is UnicodeCategory.Format
                        or UnicodeCategory.Surrogate
                        or UnicodeCategory.PrivateUse
                        or UnicodeCategory.NonSpacingMark
                        or UnicodeCategory.EnclosingMark
                        or UnicodeCategory.OtherNotAssigned)) { continue; }

            sb.Append(c);
        }
        return sb.ToString();
    }

    /// <summary>
    /// Entfernt alle Größer/Kleiner-Zeichen aus dem gegebenen Text.
    /// </summary>
    /// <param name="text"></param>
    /// <returns></returns>
    public static string RemoveXmlTags(this string text) => HtmlTagRegex().Replace(text, string.Empty);

    public static string Replace(this string txt, string alt, string neu, RegexOptions options) {
        if (string.IsNullOrEmpty(txt) || string.IsNullOrEmpty(alt)) { return txt; }
        return Regex.Replace(txt, Regex.Escape(alt), neu, options);
    }

    public static string ReplaceWord(this string input, string alt, string replacement, RegexOptions options) {
        if (string.IsNullOrEmpty(input) || string.IsNullOrEmpty(alt)) { return input; }

        // Exakt dasselbe Pattern wie in IndexOfWord
        var pattern = $@"(?<![\p{{L}}\p{{N}}\p{{M}}]){Regex.Escape(alt)}(?![\p{{L}}\p{{N}}\p{{M}}])";

        //var actualOptions = options;
        //if ((options & RegexOptions.IgnoreCase) != 0) {
        //    actualOptions |= RegexOptions.CultureInvariant;
        //}

        return Regex.Replace(input, pattern, replacement, options);
    }

    public static string Reverse(this string tXt) => string.Create(tXt.Length, tXt, (span, s) => {
        for (var i = 0; i < s.Length; i++) { span[i] = s[s.Length - 1 - i]; }
    });

    public static string Right(this string value, int length) {
        if (string.IsNullOrEmpty(value) || length <= 0) {
            return string.Empty;
        }

        return length < value.Length ? value[^length..] : value;
    }

    /// <summary>
    /// Trennt den Text mittels dem Trennzeichen. Sind ein oder mehrere Trennzeichen am Ende, werden die leeren Felder nicht zurückgegeben.
    /// </summary>
    public static string[] SplitAndCutBy(this string textToSplit, string trennzeichen) {
        if (string.IsNullOrEmpty(textToSplit)) { return []; }

        // Wir splitten und entfernen ALLE leeren Einträge.
        // Wenn du NUR die am Ende entfernen willst, ist die Logik etwas anders.
        var parts = textToSplit.Split(new[] { trennzeichen }, StringSplitOptions.None);

        // Wir finden den Index des letzten Elements, das nicht leer ist.
        var lastIndex = parts.Length - 1;
        while (lastIndex >= 0 && string.IsNullOrEmpty(parts[lastIndex])) {
            lastIndex--;
        }

        if (lastIndex < 0) { return []; }

        // Wenn das letzte nicht-leere Element das Ende ist, gib das Original zurück.
        if (lastIndex == parts.Length - 1) { return parts; }

        // Erstelle ein neues Array mit der richtigen Größe (Slicing).
        return parts[..(lastIndex + 1)];
    }

    /// <summary>
    /// Erstellt eine Liste aus dem String, wobei als Trenner \r\n, \r oder \n benutzt werden. Leere Einträge am Ende werden gelöscht.
    /// </summary>
    public static string[] SplitAndCutByCr(this string textToSplit) {
        if (string.IsNullOrEmpty(textToSplit)) { return []; }

        var first = textToSplit.AsSpan().IndexOfAny('\r', '\n');
        if (first < 0) { return [textToSplit]; }

        // Gemischte Umbrüche trennen, CRLF zählt als ein Zeilenumbruch.
        var separator = textToSplit[first];
        var other = separator == '\r' ? '\n' : '\r';
        var parts = textToSplit.AsSpan(first + 1).Contains(other)
            ? textToSplit.Split(["\r\n", "\r", "\n"], StringSplitOptions.None)
            : textToSplit.Split(separator);

        // Leere Einträge am Ende abschneiden.
        var lastNonEmpty = parts.Length - 1;
        while (lastNonEmpty >= 0 && string.IsNullOrEmpty(parts[lastNonEmpty])) {
            lastNonEmpty--;
        }

        if (lastNonEmpty < 0) { return []; }
        if (lastNonEmpty == parts.Length - 1) { return parts; }

        return parts[..(lastNonEmpty + 1)];
    }

    public static string[] SplitAndCutByCrAndBr(this string textToSplit) {
        textToSplit = textToSplit.Replace("<br>", "\r", RegexOptions.IgnoreCase);
        return textToSplit.SplitAndCutByCr();
    }

    /// <summary>
    /// Splittet den String, ohne etwas zu kürzen.
    /// </summary>
    /// <param name="textToSplit"></param>
    /// <param name="trennzeichen"></param>
    /// <returns></returns>
    public static string[] SplitBy(this string textToSplit, string trennzeichen) => textToSplit.Split([trennzeichen], StringSplitOptions.None);

    /// <summary>
    /// Splittet den String, ohne etwas zu kürzen. Zeilenumrüche werden aber vereinfach (\r\n => \r).
    /// </summary>
    /// <param name="textToSplit"></param>
    /// <returns></returns>
    public static string[] SplitByCr(this string textToSplit) => textToSplit.Replace("\r\n", "\r").Replace("\n", "\r").SplitBy("\r");

    public static string Sprachneutral(this string isValue) {
        if (string.IsNullOrEmpty(isValue)) { return string.Empty; }

        var result = new char[isValue.Length];
        var writeIndex = 0;

        // Normalisierung in einem Durchgang
        for (var i = 0; i < isValue.Length; i++) {
            var c = char.ToLowerInvariant(isValue[i]);

            result[writeIndex++] = c switch {
                'ä' or 'á' or 'à' or 'â' => 'a',
                'ö' or 'ó' or 'ò' or 'ô' => 'o',
                'ü' or 'ú' or 'ù' or 'û' => 'u',
                'í' or 'ì' or 'î' => 'i',
                'é' or 'è' or 'ê' => 'e',
                'ž' => 'z',
                'ß' => 's',
                _ => c
            };
        }

        // Trimming vom Anfang
        var startIndex = 0;
        while (startIndex < writeIndex) {
            var c = result[startIndex];
            if (c is '"' or '\'' or ' ') {
                startIndex++;
            } else {
                break;
            }
        }

        return startIndex >= writeIndex ? string.Empty : new string(result, startIndex, writeIndex - startIndex);
    }

    //public static string ParseTag(this string tXT, int startIndex) {
    //    var IG = tXT.IndexOf("=", startIndex);
    //    if (IG < 1) { return string.Empty; }
    //    var BG = IG - 1;
    //    while (BG >= 1) {
    //        if (" ,{".Contains(tXT.Substring(BG, 1))) { break; }
    //        BG--;
    //    }
    //    return tXT.Substring(BG + 1, IG - BG - 1).ToLowerInvariant();
    //}
    //public static string ParseValue(this string tXT, string offTag, int startIndex) {
    //    if (string.IsNullOrEmpty(tXT)) { return string.Empty; }
    //    if (string.IsNullOrEmpty(offTag)) { return string.Empty; }
    //    var FirstCharAfterEquals = tXT.ToLowerInvariant().IndexOf(offTag.ToLowerInvariant() + "=", startIndex);
    //    if (FirstCharAfterEquals < 0) { return string.Empty; }
    //    FirstCharAfterEquals = FirstCharAfterEquals + offTag.Length + 1;
    //    // while (TXT.Substring(FirstCharAfterEquals, 1) == " ")
    //    // {
    //    //    FirstCharAfterEquals++;
    //    // }
    //    var OpenBraketCount = 0;
    //    var CurrentChar = FirstCharAfterEquals - 1; // Wird im ersten Step wieder erhöht
    //    var ExitDo = false;
    //    while (!ExitDo && CurrentChar < tXT.Length - 1) {
    //        CurrentChar++;
    //        switch (tXT.Substring(CurrentChar, 1)) {
    //            case ",":
    //                if (OpenBraketCount == 0) {
    //                    if (CurrentChar < tXT.Length - 2) {
    //                        if (!Constants.Char_Numerals.Contains(tXT.Substring(CurrentChar + 1, 1))) {
    //                            CurrentChar -= 1;
    //                            ExitDo = true;
    //                        }
    //                    } else {
    //                        Develop.DebugPrint("Unerlaubtes Zeichen nach Komma: " + tXT);
    //                    }
    //                }
    //                break;
    //            case " ":
    //                if (tXT.Substring(CurrentChar - 1, 1) == "," && OpenBraketCount == 0) {
    //                    CurrentChar -= 2;
    //                    ExitDo = true;
    //                }
    //                break;
    //            case "{":
    //                OpenBraketCount++;
    //                break;
    //            case "}":
    //                if (OpenBraketCount == 0) {
    //                    CurrentChar--;
    //                    ExitDo = true;
    //                } else {
    //                    OpenBraketCount--;
    //                }
    //                break;
    //        }
    //    }
    //    if (OpenBraketCount != 0) { Develop.DebugError("Parse Fehler: " + tXT); }
    //    return tXT.Substring(FirstCharAfterEquals, CurrentChar - FirstCharAfterEquals + 1);
    //}
    /// <summary>
    /// Reduziert den Text auf Kleinbuchstaben und Zahlen. Umlaute zu ae.
    /// additinalAllowed gibgt an welche Zeichen noch erlaubt sein sollen. Z.B. Leerzeichen und ,
    /// Aber auch diese nur einmal und nicht doppelt hinereinandwer
    /// </summary>
    /// <param name="tXt"></param>
    /// <param name="additinalAllowed"></param>
    /// <param name="removedupes"></param>
    /// <returns></returns>
    public static string StarkeVereinfachung(this string tXt, string additinalAllowed, bool removedupes) {
        tXt = tXt.ToLowerInvariant().ReduceToChars(Char_Numerals + Char_Buchstaben + additinalAllowed);
        foreach (var replacement in Replacements) {
            tXt = tXt.Replace(replacement.Key, replacement.Value);
        }

        return !removedupes ? tXt : tXt.RemoveDuplicateChars();
    }

    /// <summary>
    /// Gibt eine Liste der KeyNamen zurück
    /// </summary>
    public static List<string> ToListOfString(this IEnumerable<IHasKeyName?>? items) {
        if (items is null) { return []; }

        return items
            .OfType<IHasKeyName>()
            .Where(thisItem => thisItem.KeyName is { Length: > 0 })
            .Select(thisItem => thisItem.KeyName)
            .ToList();
    }

    /// <summary>
    /// Ordnet die Items nach der Schlüssel-Reihenfolge: Treffer zuerst,
    /// alle übrigen Items hängen in bisheriger Reihenfolge hinten an.
    /// </summary>
    public static IReadOnlyList<T> Reorder<T>(this IEnumerable<T?>? items, List<string> order) where T : IHasKeyName {
        List<T> geordnet = [];
        if (items is null) { return geordnet; }

        var verbleibend = items.OfType<T>().ToList();

        foreach (var thisKey in order) {
            if (thisKey is not { Length: > 0 } || verbleibend.Find(thisItem => string.Equals(thisItem.KeyName, thisKey, StringComparison.OrdinalIgnoreCase)) is not { } item) { continue; }
            _ = verbleibend.Remove(item);
            geordnet.Add(item);
        }

        geordnet.AddRange(verbleibend);
        return geordnet;
    }

    public static string ToNonCritical(this string txt) {
        if (string.IsNullOrEmpty(txt)) {
            return string.Empty;
        }

        var result = new StringBuilder(txt.Length * 2);

        for (var i = 0; i < txt.Length; i++) {
            var c = txt[i];

            // Handle \r\n first (multi-character)
            if (c == '\r' && i < txt.Length - 1 && txt[i + 1] == '\n') {
                result.Append("[D]");
                i++;
                continue;
            }

            switch (c) {
                case '[':
                    result.Append("[Z]");
                    break;

                case ';':
                    result.Append("[A]");
                    break;

                case '<':
                    result.Append("[B]");
                    break;

                case '>':
                    result.Append("[C]");
                    break;

                case '\r':
                    result.Append("[E]");
                    break;

                case '\n':
                    result.Append("[F]");
                    break;

                case '|':
                    result.Append("[G]");
                    break;

                case '}':
                    result.Append("[H]");
                    break;

                case '{':
                    result.Append("[I]");
                    break;

                case '=':
                    result.Append("[J]");
                    break;

                case ',':
                    result.Append("[K]");
                    break;

                case '&':
                    result.Append("[L]");
                    break;

                case '/':
                    result.Append("[M]");
                    break;

                case '"':
                    result.Append("[N]");
                    break;

                default:
                    result.Append(c);
                    break;
            }
        }

        return result.ToString();
    }

    public static string ToTitleCase(this string text) {
        // Suchwort: #Camelcase
        text = text.ToLowerInvariant().Replace('_', ' ');
        var info = CultureInfo.InvariantCulture.TextInfo;
        return info.ToTitleCase(text);
    }

    public static string Trim(this string txt, Dictionary<char, char> brackets) {
        var again = true;
        while (again) {
            again = false;
            txt = txt.Trim();

            foreach (var kvp in brackets) {
                if (txt.IsEnclosedBy(kvp.Key, kvp.Value)) {
                    txt = txt[1..^1];
                    again = true;
                }
            }
        }

        return txt;
    }

    public static string Trim(this string tXt, string was) {
        if (string.IsNullOrEmpty(tXt) || string.IsNullOrEmpty(was)) { return tXt ?? string.Empty; }

        var span = tXt.AsSpan();

        // Am Anfang entfernen
        while (span.StartsWith(was, StringComparison.Ordinal)) {
            span = span.Slice(was.Length);
        }

        // Am Ende entfernen
        while (span.EndsWith(was, StringComparison.Ordinal)) {
            span = span.Slice(0, span.Length - was.Length);
        }

        return span.Length == tXt.Length ? tXt : span.ToString();
    }

    /// <summary>
    ///  Entfernt den angegebenen Text am Ende des Strings. Wenn mehrfach vorgandenn, wird er mehrfach entfernt.
    ///  Groß/Kleinschreibung wird ignoriert.
    /// </summary>
    /// <param name="tXt"></param>
    /// <param name="was"></param>
    /// <returns></returns>
    public static string TrimEnd(this string tXt, string was) {
        if (string.IsNullOrEmpty(tXt)) { return string.Empty; }
        if (string.IsNullOrEmpty(was)) { Develop.DebugError("Trimmen nicht möglich mit: " + was); return tXt; }

        var span = tXt.AsSpan();
        while (span.EndsWith(was, StringComparison.OrdinalIgnoreCase)) {
            span = span.Slice(0, span.Length - was.Length);
        }

        return span.Length == tXt.Length ? tXt : span.ToString();
    }

    /// <summary>
    ///  Entfernt den angegebenen Text am Anfang des Strings. Wenn mehrfach vorgandenn, wird er mehrfach entfernt.
    ///  Groß/Kleinschreibung wird ignoriert.
    /// </summary>
    /// <param name="tXt"></param>
    /// <param name="was"></param>
    /// <returns></returns>
    public static string TrimStart(this string tXt, string was) {
        if (string.IsNullOrEmpty(tXt)) { return string.Empty; }
        if (string.IsNullOrEmpty(was)) { Develop.DebugError("Trimmen nicht möglich mit: " + was); return tXt; }

        var span = tXt.AsSpan();
        while (span.StartsWith(was, StringComparison.OrdinalIgnoreCase)) {
            span = span.Slice(was.Length);
        }

        return span.Length == tXt.Length ? tXt : span.ToString();
    }

    public static string UnEscapeUnicode(this string input) {
        if (string.IsNullOrEmpty(input)) { return input; }

        try {
            var result = new StringBuilder();
            for (var i = 0; i < input.Length; i++) {
                if (i <= input.Length - 6 && input[i] == '\\' && input[i + 1] == 'u') {
                    var hexSpan = input.AsSpan(i + 2, 4);
                    if (int.TryParse(hexSpan, NumberStyles.HexNumber, null, out var unicodeValue)) {
                        result.Append((char)unicodeValue);
                        i += 5; // Überspringe die nächsten 5 Zeichen (\u + 4 Hex-Zeichen)
                    } else {
                        result.Append(input[i]);
                    }
                } else {
                    result.Append(input[i]);
                }
            }
            return result.ToString();
        } catch (Exception ex) {
            Develop.DebugPrint("Fehler beim Rückkonvertieren", ex);
            return input;
        }
    }

    #endregion
}
