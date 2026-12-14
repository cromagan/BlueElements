// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

namespace CodeOptimizer.Classes;

/// <summary>
/// Liefert .cs-Dateien: alle eines Ordners oder nur die, die über .sln-Dateien mit Projekten verbunden sind.
/// </summary>
public static partial class SourceFiles {

    #region Methods

    public static List<string> Enumerate(string rootPath) {
        if (!Directory.Exists(rootPath)) { return []; }

        var result = new List<string>();

        foreach (var file in Directory.EnumerateFiles(rootPath, "*.cs", SearchOption.AllDirectories)) {
            if (IsBuildOutput(file)) { continue; }
            result.Add(file);
        }

        return result;
    }

    /// <summary>
    /// Liefert alle .cs-Dateien der Projekte, die über .sln-Dateien (im Verzeichnis und darunter) verbunden sind.
    /// Ohne gefundene .sln-Datei wird der komplette Ordner enumeriert.
    /// </summary>
    public static List<string> EnumerateConnected(string rootPath) {
        if (!Directory.Exists(rootPath)) { return []; }

        var solutions = new List<string>();

        foreach (var sln in Directory.EnumerateFiles(rootPath, "*.sln", SearchOption.AllDirectories)) {
            if (sln.EndsWith(".sln", StringComparison.OrdinalIgnoreCase) && !IsBuildOutput(sln)) { solutions.Add(sln); }
        }

        if (solutions.Count == 0) { return Enumerate(rootPath); }

        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var sln in solutions) {
            var slnDir = Path.GetDirectoryName(sln) ?? rootPath;

            foreach (var line in File.ReadAllLines(sln)) {
                var m = ProjectLineRegex().Match(line);

                if (!m.Success) { continue; }

                var rel = m.Groups[1].Value;

                if (!rel.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)) { continue; }

                foreach (var file in ProjectSourceFiles(Path.GetFullPath(Path.Combine(slnDir, rel)))) {
                    result.Add(file);
                }
            }
        }

        return [.. result.OrderBy(f => f, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>
    /// Liefert true, wenn der Pfad in einem Build-Ausgabeordner (bin oder obj) liegt.
    /// </summary>
    private static bool IsBuildOutput(string file) => file.Contains("\\obj\\", StringComparison.OrdinalIgnoreCase) || file.Contains("\\bin\\", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Liefert alle .cs-Dateien, die ein Projekt kompiliert: SDK-Projekte über den Standard-Glob,
    /// erweitert um explizite Compile-Include- und reduziert um Compile-Remove-Einträge.
    /// </summary>
    private static HashSet<string> ProjectSourceFiles(string projectFile) {
        if (!File.Exists(projectFile)) { return []; }

        var projectDir = Path.GetDirectoryName(projectFile) ?? string.Empty;
        var content = IO.ReadAllText(projectFile);
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (SdkStyleRegex().IsMatch(content)) {
            foreach (var file in Directory.EnumerateFiles(projectDir, "*.cs", SearchOption.AllDirectories)) {
                if (!IsBuildOutput(file)) { files.Add(file); }
            }
        }

        foreach (Match m in CompileIncludeRegex().Matches(content)) {
            foreach (var pattern in CompilePatterns(m.Groups[1].Value)) {
                foreach (var file in ExpandPattern(projectDir, pattern)) { files.Add(file); }
            }
        }

        foreach (Match m in CompileRemoveRegex().Matches(content)) {
            foreach (var pattern in CompilePatterns(m.Groups[1].Value)) {
                foreach (var file in ExpandPattern(projectDir, pattern)) { files.Remove(file); }
            }
        }

        return files;
    }

    /// <summary>
    /// Zerlegt eine Compile-Auflistung (Semikolon-getrennt) in einzelne Muster.
    /// </summary>
    private static List<string> CompilePatterns(string value) {
        var result = new List<string>();

        foreach (var p in value.Split(';')) {
            var pattern = p.Trim().Replace('/', '\\');
            if (pattern.Length > 0) { result.Add(pattern); }
        }

        return result;
    }

    /// <summary>
    /// Löst ein MSBuild-Glob-Muster relativ zum Projektordner auf; '**' sucht rekursiv ab dem festen Wurzelordner.
    /// </summary>
    private static IEnumerable<string> ExpandPattern(string projectDir, string pattern) {
        var rooted = Path.Combine(projectDir, pattern);

        if (!rooted.Contains('*', StringComparison.Ordinal)) {
            if (File.Exists(rooted)) { yield return Path.GetFullPath(rooted); }
            yield break;
        }

        var rootDir = rooted[..rooted.IndexOf('*')].TrimEnd('\\');
        var namePattern = rooted[(rooted.LastIndexOf('\\') + 1)..];

        if (rootDir.Length == 0) { rootDir = projectDir; }

        if (!Directory.Exists(rootDir)) { yield break; }

        foreach (var file in Directory.EnumerateFiles(rootDir, namePattern, SearchOption.AllDirectories)) {
            if (!IsBuildOutput(file)) { yield return Path.GetFullPath(file); }
        }
    }

    [GeneratedRegex(@"^\s*Project\(.*?\) = "".*?"", ""(.*?)"", "".*?""\)?\s*$")]
    private static partial Regex ProjectLineRegex();

    [GeneratedRegex(@"<Project\b[^>]*\bSdk\s*=\s*""", RegexOptions.IgnoreCase)]
    private static partial Regex SdkStyleRegex();

    [GeneratedRegex(@"<Compile\b[^>]*\bInclude\s*=\s*""([^""]+)""", RegexOptions.IgnoreCase)]
    private static partial Regex CompileIncludeRegex();

    [GeneratedRegex(@"<Compile\b[^>]*\bRemove\s*=\s*""([^""]+)""", RegexOptions.IgnoreCase)]
    private static partial Regex CompileRemoveRegex();

    /// <summary>
    /// Liefert true, wenn die Datei gültiges UTF-8 enthält (mit oder ohne BOM).
    /// </summary>
    public static bool IsUtf8(string file) => IsValidUtf8(File.ReadAllBytes(file));

    /// <summary>
    /// Liefert true, wenn die Datei mit einem UTF-8-BOM beginnt.
    /// </summary>
    public static bool HasUtf8Bom(string file) {
        using var fs = File.OpenRead(file);
        var b = new byte[3];
        var read = 0;

        while (read < 3) {
            var n = fs.Read(b, read, 3 - read);
            if (n == 0) { break; }
            read += n;
        }

        return read == 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF;
    }

    /// <summary>
    /// Liefert true, wenn die Bytes gültiges UTF-8 sind; der UTF-8-BOM ist dabei erlaubt.
    /// NUL-Bytes (z. B. UTF-16 ohne BOM oder Binärdaten) führen zu false, damit solche Dateien nicht als Text umgeschrieben werden.
    /// </summary>
    public static bool IsValidUtf8(byte[] bytes) {
        if (bytes.AsSpan().IndexOf((byte)0) >= 0) { return false; }

        var i = 0;

        while (i < bytes.Length) {
            var b = bytes[i];

            if (b <= 0x7F) {
                i++;
            } else if (b is >= 0xC2 and <= 0xDF && i + 1 < bytes.Length && bytes[i + 1] is >= 0x80 and <= 0xBF) {
                i += 2;
            } else if (b is >= 0xE0 and <= 0xEF && i + 2 < bytes.Length && bytes[i + 1] is >= 0x80 and <= 0xBF && bytes[i + 2] is >= 0x80 and <= 0xBF) {
                i += 3;
            } else if (b is >= 0xF0 and <= 0xF4 && i + 3 < bytes.Length && bytes[i + 1] is >= 0x80 and <= 0xBF && bytes[i + 2] is >= 0x80 and <= 0xBF && bytes[i + 3] is >= 0x80 and <= 0xBF) {
                i += 4;
            } else {
                return false;
            }
        }

        return true;
    }

    #endregion
}
