// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.IO;
using System.Text.RegularExpressions;

namespace BeCreativeCLI.CliCommands;

/// <summary>Findet absolute Pfade und kann Verweise im Tabellen- und Spaltenkopf auf ein neues Ziel umstellen.</summary>
public partial class TablePathsCliCommand : CliCommand {

    public override string Command => "table-paths";
    public override List<string> Flags => ["apply", "links-only"];
    public override List<string> Options => ["from", "to", "password"];
    public override string Syntax => "bcr table-paths <tabelle> [--links-only] [--from <alt> --to <neu> [--apply]] [--password <kennwort>]";

    public override string? HelpDetails =>
        "Ohne Pfadangaben erscheinen Fundort und Pfad aus Kopf, Spalten, Skripten und Zellen. --links-only beschränkt die Suche auf Tabellenverknüpfungen.\n" +
        "--from und --to sind vollständige Dateinamen oder Verzeichnisse. Die Vorschau zeigt nur änderbare Verweise. " +
        "Dateien, Skripte und Zelltexte werden nie umgeschrieben. Alle neuen Ziele müssen vorhanden sein. " +
        "Zum Speichern --apply ergänzen. Je nach Treffer sind 'Edit table head' bzw. 'Edit column head' erforderlich.\n" +
        "Beispiel: bcr table-paths Lager.btb --links-only --from \"D:\\Daten alt\" --to D:\\Daten";

    public override bool IsReadOnly(CliArgs args) => !args.Flag("apply");

    public override int DoIt(CliArgs args) {
        if (args.PositionalCount != 1) { return UsageError("Genau eine Tabelle angeben."); }

        var from = args.AllOptions("from");
        var to = args.AllOptions("to");
        var audit = from.Count == 0 && to.Count == 0 && !args.Flag("apply");
        if (!audit && (from.Count != 1 || to.Count != 1 || !Path.IsPathFullyQualified(from[0]) || !Path.IsPathFullyQualified(to[0]))) {
            return UsageError("--from und --to müssen jeweils genau einen absoluten Pfad enthalten.");
        }

        var tbl = LoadTable(args);
        if (tbl is null) { return 1; }

        if (audit) {
            Audit(tbl, args.Flag("links-only"));
            return 0;
        }

        try {
            var source = Path.TrimEndingDirectorySeparator(Path.GetFullPath(from[0]));
            var target = Path.TrimEndingDirectorySeparator(Path.GetFullPath(to[0]));
            if (Path.GetRelativePath(source, target) == ".") { return UsageError("Quelle und Ziel sind identisch."); }
            return Relink(tbl, source, target, args.Flag("links-only"), args.Flag("apply"));
        } catch (Exception ex) when (ex is IOException or ArgumentException or NotSupportedException or UnauthorizedAccessException) {
            Console.Error.WriteLine("Pfadfehler: " + ex.Message);
            return 1;
        }
    }

    private static void Audit(Table tbl, bool linksOnly) {
        foreach (var (column, field, value) in References(tbl, linksOnly)) {
            Report(column?.KeyName ?? tbl.KeyName, field, value);
        }
        if (linksOnly) { return; }

        Report(tbl.KeyName, nameof(tbl.RowQuickInfo), tbl.RowQuickInfo);
        foreach (var script in tbl.EventScript) {
            Report(script.KeyName, nameof(script.Script), script.Script);
        }
        foreach (var column in tbl.Column) {
            Report(column.KeyName, nameof(column.QuickInfo), column.QuickInfo);
            Report(column.KeyName, nameof(column.AdminInfo), column.AdminInfo);
            Report(column.KeyName, nameof(column.RendererSettings), column.RendererSettings);
        }
        foreach (var row in tbl.Row) {
            foreach (var column in tbl.Column) {
                Report(row.KeyName, column.KeyName, row.CellGetStringCore(column));
            }
        }
    }

    private static void Report(string key, string field, string text) {
        foreach (Match match in AbsolutePaths().Matches(text)) {
            Out($"{key}\t{field}\t{match.Value.TrimEnd()}");
        }
    }

    [GeneratedRegex("""(?<![\w.:/\\<])(?:[a-z]:[\\/]|\\\\[^\\/\s"<>|]+[\\/]|file:/{1,3}|/(?![/\s<>]))[^\x00-\x1f"<>|*?;]*""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AbsolutePaths();

    private static IEnumerable<(ColumnItem? Column, string Field, string Value)> References(Table tbl, bool linksOnly) {
        if (!linksOnly) {
            yield return (null, nameof(tbl.AssetFolder), tbl.AssetFolder);
            yield return (null, nameof(tbl.SymbolFolder), tbl.SymbolFolder);
            yield return (null, nameof(tbl.StandardFormulaFile), tbl.StandardFormulaFile);
        }
        foreach (var column in tbl.Column) {
            yield return (column, nameof(column.LinkedTableTableName), column.LinkedTableTableName);
        }
    }

    private static bool IsOutside(string relative) =>
        Path.IsPathRooted(relative) || relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);

    private static int Relink(Table tbl, string source, string target, bool linksOnly, bool apply) {
        List<(ColumnItem? Column, string Field, string NewPath)> changes = [];
        var nestedTarget = !IsOutside(Path.GetRelativePath(source, target));

        foreach (var (column, field, value) in References(tbl, linksOnly)) {
            if (!Path.IsPathFullyQualified(value) || value.Contains('|')) { continue; }
            var relative = Path.GetRelativePath(source, value);
            if (IsOutside(relative)) { continue; }
            // Beim Verschieben in einen Unterordner bereits umgestellte Verweise überspringen.
            if (nestedTarget && !IsOutside(Path.GetRelativePath(target, value))) { continue; }

            var path = relative == "." ? target : Path.Combine(target, relative);
            var folder = field is nameof(Table.AssetFolder) or nameof(Table.SymbolFolder);
            if (folder ? !DirectoryExists(path) : !FileExists(path)) {
                Console.Error.WriteLine("Ziel fehlt: " + path);
                return 1;
            }
            if (column is not null && (!path.FileSuffix().Equals(Table.SuffixMainFile, StringComparison.OrdinalIgnoreCase) || !SaveableFile.HasValidHead(path))) {
                Console.Error.WriteLine("Ungültige Zielverknüpfung: " + path);
                return 1;
            }

            var right = column is null ? CliRights.EditTableHead : CliRights.EditColumnHead;
            if (apply && RightProblem(tbl, right) is { } denied) {
                Console.Error.WriteLine(denied);
                return 1;
            }

            Out($"{column?.KeyName ?? tbl.KeyName}\t{field}\t{value}\t{path}");
            changes.Add((column, field, path));
        }

        Out($"Verweise: {changes.Count}");
        if (!apply || changes.Count == 0) { return 0; }

        if (FragmentEditProblem(tbl) is { } fragmentError) {
            Console.Error.WriteLine(fragmentError);
            return 1;
        }

        foreach (var (column, field, path) in changes) {
            if (column is not null) {
                column.LinkedTableTableName = path;
            } else if (field == nameof(Table.AssetFolder)) {
                tbl.AssetFolder = path;
            } else if (field == nameof(Table.SymbolFolder)) {
                tbl.SymbolFolder = path;
            } else {
                tbl.StandardFormulaFile = path;
            }
        }
        return SaveTable(tbl);
    }
}
