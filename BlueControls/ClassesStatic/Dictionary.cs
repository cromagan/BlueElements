// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.IO;
using System.Reflection;

namespace BlueControls.ClassesStatic;

internal static class Dictionary {

    #region Fields

    internal static readonly object _lockSpellChecking = new();
    private static volatile Dictionary<string, string>? _dictWords;
    private static volatile bool _initFailed;

    #endregion

    #region Methods

    public static bool DictionaryRunning(bool trytoinit) {
        if (trytoinit && _dictWords is null && !_initFailed) {
            lock (_lockSpellChecking) {
                if (_dictWords is null && !_initFailed) { Init(); }
            }
        }
        return _dictWords is not null;
    }

    /// <summary>
    /// Prüft, ob ein Wort korrekt geschrieben ist.
    /// </summary>
    public static bool IsWordOk(string word, IReadOnlySet<string>? additionalWords) {
        // Einzelzeichen und Zahlen wie 00 oder 1b brauchen keine Prüfung.
        if (_dictWords is not { } words || word is not { Length: > 1 } || Char_Numerals.Contains(word[0])) { return true; }

        if (words.TryGetValue(word, out var stored)) {
            // Großgeschriebene Wörter müssen genau mit dem Wörterbuch übereinstimmen.
#pragma warning disable CA1862 // Die Kleinschreibung des Wörterbucheintrags ist hier entscheidend.
            return stored == word || stored == stored.ToLowerInvariant();
#pragma warning restore CA1862
        }

        if (additionalWords is not null) {
            return additionalWords.Contains(word) || additionalWords.Contains(word.ToLowerInvariant());
        }

        return false;
    }

    public static bool ContainsWord(string word) {
        if (!DictionaryRunning(true) || _dictWords is null) { return false; }
        if (string.IsNullOrEmpty(word)) { return false; }
        return _dictWords.ContainsKey(word) || _dictWords.ContainsKey(word.ToLowerInvariant());
    }

    public static List<string>? SimilarTo(string word, IReadOnlySet<string>? additionalWords) {
        if (IsWordOk(word, additionalWords)) { return null; }

        List<string> l = [];
        var wordLow = word.ToLowerInvariant();

        if (_dictWords is not null) {
            foreach (var w in _dictWords.Values) {
                var di = LevenshteinDistance(wordLow, w.ToLowerInvariant());
                if (di < word.Length / 2.0 || di < w.Length / 2.0) {
                    l.Add(di.ToString5() + w);
                }
            }
        }

        if (additionalWords is not null) {
            foreach (var w in additionalWords) {
                var di = LevenshteinDistance(wordLow, w.ToLowerInvariant());
                if (di < word.Length / 2.0 || di < w.Length / 2.0) {
                    l.Add(di.ToString5() + w);
                }
            }
        }

        if (l.Count == 0) { return null; }
        l.Sort();
        List<string> l2 = [];
        foreach (var thisstring in l) {
            l2.Add(thisstring[5..]);
            if (l2.Count == 10) { return l2; }
        }
        return l2;
    }

    private static void Init() {
        try {
            var assembly = Assembly.GetAssembly(typeof(Dictionary));
            if (assembly is null) {
                _initFailed = true;
                return;
            }

            using var stream = GetEmmbedResource(assembly, "Deutsch.bin");
            if (stream is null) {
                _initFailed = true;
                return;
            }
            using var ms = new MemoryStream();
            stream.CopyTo(ms);
            var data = ms.ToArray();
            var unzipped = data.UnzipIt();
            if (unzipped is null) {
                _initFailed = true;
                return;
            }

            var words = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            // Wir arbeiten direkt auf dem byte-Array (Span)
            ReadOnlySpan<byte> span = unzipped;
            var start = 0;

            for (var i = 0; i <= span.Length; i++) {
                // Prüfe auf Zeilenumbruch (13 = \r, 10 = \n) oder Ende des Arrays
                if (i == span.Length || span[i] == 13 || span[i] == 10) {
                    var length = i - start;
                    if (length > 0) {
                        var word = System.Text.Encoding.UTF8.GetString(span.Slice(start, length));

                        words[word] = word;
                    }
                    start = i + 1;
                }
            }
            _dictWords = words;
        } catch {
            _initFailed = true;
        }
    }

    #endregion
}