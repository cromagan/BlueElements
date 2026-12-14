// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.Drawing;
using System.Text.Json.Nodes;

namespace CodeOptimizer.Plugins;

/// <summary>
/// Findet wiederholten Code über alle Dateien und markiert jede Fundstelle mit einem
/// BOILERPLATE-Kommentar, der alle Stellen des Blocks listet. Zur Erkennung wird jeder Quelltext
/// normalisiert: Bezeichner werden durch VAR ersetzt, Kommentare, String-Inhalte, Leerzeilen sowie
/// using- und Präprozessor-Zeilen entfernt und Mehrfach-Leerzeichen zusammengefasst. Kopien werden
/// so auch bei anderen Variablennamen erkannt. Gemeldet und markiert wird ab einer einstellbaren
/// Mindestlänge in Zeichen.
/// </summary>
public sealed partial class DuplicateCodePlugin : CodeOptimizerPlugin {

    #region Fields

    private const int RowHeight = 27;

    private const int StandardMinChars = 300;

    private const int MinMinChars = 100;

    private const int MaxMinChars = 5000;

    private const string BoilerplatePrefix = "// BOILERPLATE:";

    /// <summary>
    /// Schlüsselwörter, die als Code-Struktur erhalten bleiben; alle übrigen Bezeichner werden zu VAR.
    /// </summary>
    private static readonly HashSet<string> Keywords = new(StringComparer.Ordinal) {
        "abstract", "add", "alias", "and", "as", "async", "await", "base", "bool", "break", "byte", "case", "catch", "char", "checked", "class", "const", "continue", "decimal", "default", "delegate", "do", "double", "else", "enum", "event", "explicit", "extern", "false", "file", "finally", "fixed", "float", "for", "foreach", "get", "global", "goto", "if", "implicit", "in", "init", "int", "interface", "internal", "is", "lock", "long", "nameof", "namespace", "new", "nint", "not", "null", "nuint", "object", "operator", "or", "out", "override", "params", "partial", "private", "protected", "public", "readonly", "record", "ref", "remove", "required", "return", "sbyte", "scoped", "sealed", "set", "short", "sizeof", "stackalloc", "static", "string", "struct", "switch", "this", "throw", "true", "try", "typeof", "uint", "ulong", "unchecked", "unmanaged", "unsafe", "ushort", "value", "var", "virtual", "void", "volatile", "when", "where", "while", "yield"
    };

    private int _minChars = StandardMinChars;

    #endregion

    #region Properties

    public override string Name => "Doppelte Code-Stellen";

    public override int Order => 100;

    public override string QuickInfo => "Findet Stellen mit wiederholtem Code über alle Projekte und versieht jede Fundstelle mit dem Kommentar '// BOILERPLATE: Datei (Zeile), ...', der alle Stellen des Blocks listet. Zur Erkennung wird jeder Quelltext normalisiert: Bezeichner werden durch VAR ersetzt, Kommentare, String-Inhalte, Leerzeilen sowie using- und Präprozessor-Zeilen entfernt und Mehrfach-Leerzeichen zusammengefasst. So werden Kopien auch bei anderen Variablennamen erkannt. Über die Option wird die Mindestlänge in Zeichen angegeben, ab der ein Treffer gemeldet wird. Bereits vorhandene BOILERPLATE-Kommentare werden erkannt und nicht doppelt gesetzt; generierte Designer-Dateien bleiben außen vor.";

    public override ImageCode Symbol => ImageCode.Kopieren;

    #endregion

    #region Methods

    public override string Execute(string rootPath) {
        var skipped = new List<string>();
        var generated = 0;
        var files = new List<(string File, List<string> Lines, string Newline, List<(string Norm, int Line)> Norms)>();

        // Pass 1: Dateien laden und normalisierte Zeilen sammeln
        foreach (var file in SourceFiles.EnumerateConnected(rootPath)) {
            if (!SourceFiles.IsUtf8(file)) {
                skipped.Add(file);
                continue;
            }

            // Designer-Dateien sind generiert und würden das Ergebnis mit Wiederholungen fluten
            if (file.EndsWith(".Designer.cs", StringComparison.OrdinalIgnoreCase)) {
                generated++;
                continue;
            }

            var content = IO.ReadAllText(file);
            var newline = NewlineOf(content);
            var lines = content.Split(["\r\n", "\n"], StringSplitOptions.None).ToList();
            var clean = new CsSanitizer().SanitizeLines(lines);
            var norms = new List<(string Norm, int Line)>();

            for (var i = 0; i < clean.Count; i++) {
                var n = NormalizeLine(clean[i]);
                if (n is not null) { norms.Add((n, i + 1)); }
            }

            if (norms.Count > 0) { files.Add((file, lines, newline, norms)); }
        }

        // Normalisierte Zeilen aller Dateien zu einem Text verbinden; Zeilenstarts und Herkunft merken
        var sb = new StringBuilder();
        var lineStarts = new List<int>();
        var lineMeta = new List<(int Entry, int Line)>();

        for (var f = 0; f < files.Count; f++) {
            // Trenner mit Dateiindex vor jeder weiteren Datei, damit Fenster nicht über Dateigrenzen passen
            if (f > 0) { sb.Append('\u0001').Append(f).Append('\u0001'); }

            foreach (var (norm, line) in files[f].Norms) {
                lineStarts.Add(sb.Length);
                lineMeta.Add((f, line));
                sb.Append(norm).Append('\n');
            }
        }

        // Pass 2: Doppelte Blöcke finden
        var text = sb.ToString();
        var w = Math.Clamp(_minChars, MinMinChars, MaxMinChars);
        var groups = FindDuplicates(text, lineStarts, w);

        // Pass 3: BOILERPLATE-Kommentare erzeugen und einfügen
        var insertsByEntry = new Dictionary<int, List<(int Index, string Text)>>();

        foreach (var (positions, _) in groups) {
            var places = new List<string>();

            foreach (var pi in positions) {
                var (entryIdx, line) = lineMeta[pi];
                places.Add(Path.GetFileName(files[entryIdx].File) + " (" + line.ToString(CultureInfo.InvariantCulture) + ")");
            }

            var comment = BoilerplatePrefix + " " + string.Join(", ", places);

            foreach (var pi in positions) {
                var entryIdx = lineMeta[pi].Entry;

                if (!insertsByEntry.TryGetValue(entryIdx, out var list)) {
                    list = [];
                    insertsByEntry.Add(entryIdx, list);
                }

                list.Add((lineMeta[pi].Line - 1, comment));
            }
        }

        var commentCount = 0;
        var filesChanged = 0;

        foreach (var (entryIdx, inserts) in insertsByEntry) {
            var (file, lines, newline, _) = files[entryIdx];
            var original = string.Join(newline, lines);
            var pending = new List<(int Target, string Text)>();

            // Zielpositionen auf dem unveränderten Stand bestimmen; Kommentare bleiben an ihren Membern
            foreach (var (idx, commentText) in inserts) {
                var target = InsertIndex(lines, idx);

                if (lines[target].TrimStart().StartsWith(BoilerplatePrefix, StringComparison.Ordinal)) { continue; }

                var indent = lines[idx][..(lines[idx].Length - lines[idx].TrimStart().Length)];
                pending.Add((target, indent + commentText));
            }

            var added = 0;

            foreach (var (target, commentText) in pending.OrderByDescending(p => p.Target)) {
                lines.Insert(target, commentText);
                added++;
            }

            if (added > 0 && WriteIfReallyChanged(file, original, string.Join(newline, lines))) {
                filesChanged++;
                commentCount += added;
            }
        }

        // Pass 4: Bericht
        var report = new StringBuilder();
        report.AppendLine("=== Doppelte Code-Stellen ===");
        report.AppendLine(CultureInfo.InvariantCulture, $"Mindestlänge:            {w} Zeichen");
        report.AppendLine(CultureInfo.InvariantCulture, $"Dateien geprüft:         {files.Count}");
        report.AppendLine(CultureInfo.InvariantCulture, $"Designer übersprungen:   {generated}");
        report.AppendLine(CultureInfo.InvariantCulture, $"Doppelte Blöcke:         {groups.Count}");
        report.AppendLine(CultureInfo.InvariantCulture, $"BOILERPLATE-Markierungen: {commentCount}");
        report.AppendLine(CultureInfo.InvariantCulture, $"Dateien geändert:         {filesChanged}");

        foreach (var (positions, length) in groups.OrderByDescending(g => g.Length)) {
            report.AppendLine(CultureInfo.InvariantCulture, $"  Block: {positions.Count} Stellen, je {length} Zeichen");

            foreach (var pi in positions) {
                var last = pi;

                while (last + 1 < lineStarts.Count && lineStarts[last + 1] < lineStarts[pi] + length) { last++; }

                var (entry, firstLine) = lineMeta[pi];
                var lastLine = lineMeta[last].Line;
                var rel = Path.GetRelativePath(rootPath, files[entry].File);
                report.AppendLine(CultureInfo.InvariantCulture, $"    {rel}, Zeile {firstLine}-{lastLine} ({lastLine - firstLine + 1} Zeilen)");
            }
        }

        AppendSkipped(report, skipped);
        return report.ToString();
    }

    public override List<GenericControl> GetOptions(int widthOfControl) {
        var result = new List<GenericControl> {
            new FlexiControl("Optionen:", widthOfControl, true),
            new FlexiControl(QuickInfo, widthOfControl, false),
            new FlexiControl("Mindestlänge eines Treffers in Zeichen:", widthOfControl, true)
        };

        var pnl = new ScrollPanel {
            Size = new Size(widthOfControl, RowHeight)
        };

        var txbMin = new TextBox {
            Location = new Point(0, 0),
            Size = new Size(widthOfControl, RowHeight),
            Text = _minChars.ToString1()
        };
        txbMin.TextChanged += MinChars_TextChanged;
        pnl.Controls.Add(txbMin);

        result.Add(pnl);
        return result;
    }

    public override JsonObject SaveSettings() {
        var json = new JsonObject();
        json.Set("MinChars", _minChars);
        return json;
    }

    public override void LoadSettings(JsonObject settings) {
        _minChars = Math.Clamp(settings.GetInt("MinChars", StandardMinChars), MinMinChars, MaxMinChars);
    }

    /// <summary>
    /// Findet Gruppen gleichartiger Stellen: Seed-Fenster ab Zeilenstart, Erweiterung um die
    /// tatsächlich übereinstimmende Länge; überlappende Fenster im eigenen Block und belegte
    /// Stellen gelten nicht als Fundstellen.
    /// </summary>
    private static List<(List<int> Positions, int Length)> FindDuplicates(string text, List<int> lineStarts, int w) {
        var groups = new List<(List<int> Positions, int Length)>();

        if (lineStarts.Count == 0 || w > text.Length) { return groups; }

        var lineCount = lineStarts.Count;
        var hashes = new ulong[lineCount];
        var consumed = new bool[lineCount];
        var byHash = new Dictionary<ulong, List<int>>();

        for (var pi = 0; pi < lineCount; pi++) {
            var start = lineStarts[pi];
            if (start + w > text.Length) { break; } // Zeilenstarts sind aufsteigend

            hashes[pi] = WindowHash(text, start, w);

            // Folgezeilen eines Blocks identischer Zeilen (z. B. Enum-Einträge) sind dieselbe Stelle, keine neuen Fundstellen
            if (pi > 0) {
                var lenPrev = start - lineStarts[pi - 1];
                var lenThis = (pi + 1 < lineCount ? lineStarts[pi + 1] : text.Length) - start;

                if (lenPrev == lenThis && text.AsSpan(start - lenPrev, lenPrev).SequenceEqual(text.AsSpan(start, lenThis))) {
                    consumed[pi] = true;
                }
            }

            if (!byHash.TryGetValue(hashes[pi], out var list)) {
                list = [];
                byHash.Add(hashes[pi], list);
            }

            list.Add(pi);
        }

        for (var pi = 0; pi < lineCount; pi++) {
            if (consumed[pi]) { continue; }

            var start = lineStarts[pi];
            if (start + w > text.Length) { break; }

            if (!byHash.TryGetValue(hashes[pi], out var cands)) { continue; }

            var partners = new List<int>();

            foreach (var pj in cands) {
                if (pj <= pi || consumed[pj]) { continue; }

                // Inhaltlich prüfen, damit Hash-Kollisionen nicht als Treffer durchgehen
                if (!text.AsSpan(start, w).SequenceEqual(text.AsSpan(lineStarts[pj], w))) { continue; }

                partners.Add(pj);
            }

            if (partners.Count == 0) { continue; }

            var length = int.MaxValue;

            foreach (var pj in partners) {
                length = Math.Min(length, CommonLength(text, start, lineStarts[pj]));
            }

            // Überlappende Fenster im eigenen Block sind keine weiteren Fundstellen
            for (var i = partners.Count - 1; i >= 0; i--) {
                if (lineStarts[partners[i]] < start + length) { partners.RemoveAt(i); }
            }

            if (partners.Count == 0) { continue; }

            var positions = new List<int> { pi };
            positions.AddRange(partners);
            groups.Add((positions, length));

            foreach (var p in positions) {
                MarkConsumed(consumed, lineStarts, lineStarts[p], lineStarts[p] + length);
            }
        }

        return groups;
    }

    /// <summary>
    /// Normalisiert eine bereinigte Zeile: Bezeichner zu VAR (Schlüsselwörter bleiben), Mehrfach-Leerzeichen
    /// zusammenfassen. Liefert null für Zeilen ohne Aussagekraft (Leerzeilen, using, Präprozessor).
    /// </summary>
    private static string? NormalizeLine(string line) {
        var t = line.Trim();
        if (t.Length == 0) { return null; }

        if (t[0] == '#') { return null; }

        if (t.StartsWith("using ", StringComparison.Ordinal)) { return null; }

        var replaced = IdentifierRegex().Replace(t, m => Keywords.Contains(m.Value) ? m.Value : "VAR");
        return WhitespaceRegex().Replace(replaced, " ");
    }

    /// <summary>
    /// Liefert die Einfügeposition: über unmittelbar darüberliegende Kommentarzeilen nach oben,
    /// damit Doc-Kommentare beim zugehörigen Code bleiben.
    /// </summary>
    private static int InsertIndex(List<string> lines, int idx) {
        while (idx > 0 && lines[idx - 1].TrimStart().StartsWith("//", StringComparison.Ordinal)) { idx--; }

        return idx;
    }

    /// <summary>
    /// Liefert die Länge der übereinstimmenden Textabschnitte ab den beiden Positionen.
    /// </summary>
    private static int CommonLength(string text, int a, int b) {
        var max = Math.Min(text.Length - a, text.Length - b);
        var l = 0;

        while (l < max && text[a + l] == text[b + l]) { l++; }

        return l;
    }

    private static ulong WindowHash(string text, int start, int length) {
        const ulong prime = 1099511628211;
        ulong h = 14695981039346656037;

        for (var i = start; i < start + length; i++) {
            h ^= text[i];
            h *= prime;
        }

        return h;
    }

    private static void MarkConsumed(bool[] consumed, List<int> lineStarts, int from, int to) {
        var idx = lineStarts.BinarySearch(from);
        if (idx < 0) { idx = ~idx; }

        while (idx < lineStarts.Count && lineStarts[idx] < to) {
            consumed[idx] = true;
            idx++;
        }
    }

    private void MinChars_TextChanged(object? sender, EventArgs e) {
        if (sender is TextBox txb) {
            _minChars = Math.Clamp(Converter.IntParse(txb.Text), MinMinChars, MaxMinChars);
        }
    }

    [GeneratedRegex(@"[\p{L}_]\w*")]
    private static partial Regex IdentifierRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();

    #endregion
}
