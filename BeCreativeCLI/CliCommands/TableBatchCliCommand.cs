// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.Text.Json;
using BatchRow = (
    BlueTable.Classes.RowItem? Row,
    System.Collections.Generic.Dictionary<BlueTable.Classes.ColumnItem, string> Cells,
    System.Collections.Generic.Dictionary<BlueTable.Classes.ColumnItem, string>? Initial);

namespace BeCreativeCLI.CliCommands;

/// <summary>Prüft oder übernimmt einzelne Zellwerte aus JSON und führt optional benannte Zeilenskripte aus.</summary>
public class TableBatchCliCommand : CliCommand {

    public override string Command => "table-batch";
    public override List<string> Flags => ["apply", "allow-add"];
    public override List<string> Options => ["password", "script"];
    public override string Syntax => "bcr table-batch <tabelle> <datei.json|-> [--allow-add] [--script <name> ...] [--apply] [--password <kennwort>]";

    public override string? HelpDetails =>
        "UTF-8-Datei oder - für stdin. Jedes Objekt im JSON-Array enthält Spaltennamen und Textwerte. " +
        "Beispiel: [{\"SYS_ROWKEY\":\"638009530362930000\",\"Preis\":\"12,50\"}]\n" +
        "Nur angegebene Zellen ändern sich. Ein leerer Text leert die Zelle. Jeder Schlüssel darf einmal vorkommen. " +
        "Nur mit --allow-add und 'Create row' legt ein Objekt ohne SYS_ROWKEY eine Zeile an. Erst-, Chunk- und Unique-Spalten mitgeben.\n" +
        "Ohne --apply nur Vorprüfung. Bei eindeutigen Schlüsseln zählt auch die Reihenfolge der Spalten im JSON.\n" +
        "Mit --apply laufen die per --script angegebenen Zeilenskripte in der angegebenen Reihenfolge " +
        "für neue und geänderte Zeilen. Dafür ist 'Execute script' nötig. Zellrechte und Sperren gelten wie bei table-import.\n" +
        "Bei Laufzeitfehlern können vorherige Änderungen im Journal stehen. Für eine separate Ausgabe zuerst table-saveas verwenden.\n" +
        "Beispiel: bcr table-batch Lager.btb preise.json --script \"Preis berechnen\" --apply";

    public override bool IsReadOnly(CliArgs args) => !args.Flag("apply");

    public override int DoIt(CliArgs args) {
        if (args.PositionalCount != 2 || string.IsNullOrWhiteSpace(args[1])) {
            return UsageError("Tabelle und JSON-Datei oder - für stdin angeben.");
        }

        var tbl = LoadTable(args);
        if (tbl is null) { return 1; }

        List<TableScriptDescription> scripts = [];
        foreach (var name in args.AllOptions("script")) {
            if (RightProblem(tbl, CliRights.ExecuteScript) is { } denied) {
                Console.Error.WriteLine(denied);
                return 1;
            }
            if (tbl.EventScript.GetByKey(name) is not { IsDisposed: false, NeedRow: true } script) {
                return UsageError("Zeilenskript nicht gefunden: " + name);
            }
            if (scripts.Contains(script)) { return UsageError("Doppeltes Zeilenskript: " + name); }
            if (script.ErrorReason() is { Length: > 0 } reason) {
                Console.Error.WriteLine(name + ": " + reason);
                return 1;
            }
            scripts.Add(script);
        }

        var (text, error) = ReadInputText(args[1] ?? string.Empty);
        if (error is not null) {
            Console.Error.WriteLine(error);
            return 1;
        }

        List<BatchRow> edits = [];
        try {
            using var json = JsonDocument.Parse(text, new JsonDocumentOptions { AllowDuplicateProperties = false });
            if (json.RootElement.ValueKind != JsonValueKind.Array || json.RootElement.GetArrayLength() == 0) {
                return UsageError("Ein nicht leeres JSON-Array mit Zeilen angeben.");
            }

            HashSet<RowItem> seen = [];
            var index = 0;
            foreach (var item in json.RootElement.EnumerateArray()) {
                index++;
                var problem = PrepareRow(tbl, item, args.Flag("allow-add"), seen, edits);
                if (problem is not null) {
                    Console.Error.WriteLine($"Eintrag {index}: {problem}");
                    return 1;
                }
            }
        } catch (Exception ex) when (ex is JsonException or InvalidOperationException) {
            Console.Error.WriteLine("Ungültiges JSON: " + ex.Message);
            return 1;
        }

        if (edits.Count == 0) {
            Out("Keine Änderungen.");
            return 0;
        }

        HashSet<string> chunks = new(StringComparer.OrdinalIgnoreCase);
        if ((UniqueProblem(tbl, edits) ?? ChunkProblem(tbl, edits, chunks)) is { } conflict) {
            Console.Error.WriteLine(conflict);
            return 1;
        }

        var added = 0;
        foreach (var (row, cells, _) in edits) {
            if (row is null) { added++; }
            List<string> names = [];
            foreach (var column in cells.Keys) { names.Add(column.KeyName); }
            Out($"{row?.KeyName ?? "(neu)"}\t{string.Join(", ", names)}");
        }
        Out($"Änderungen: {edits.Count - added}, neue Zeilen: {added}");
        if (!args.Flag("apply")) {
            Out("Vorschau. Zum Übernehmen --apply ergänzen.");
            return 0;
        }

        foreach (var chunk in chunks) {
            if (tbl.PrepareEdit(chunk) is { Length: > 0 } reason) {
                Console.Error.WriteLine($"Datenbereich '{chunk}': {reason}");
                return 1;
            }
        }
        if (FragmentEditProblem(tbl) is { } fragmentError) {
            Console.Error.WriteLine(fragmentError);
            return 1;
        }

        foreach (var (row, cells, _) in edits) {
            var problem = ApplyRow(tbl, row, cells, scripts);
            if (problem is not null) {
                Console.Error.WriteLine("Abbruch bei " + (row?.KeyName ?? "neuer Zeile") + ": " + problem);
                return 1;
            }
        }
        return SaveTable(tbl);
    }

    private static string? PrepareRow(Table tbl, JsonElement item, bool allowAdd, HashSet<RowItem> seen, List<BatchRow> edits) {
        if (item.ValueKind != JsonValueKind.Object) { return "Jede Zeile muss ein JSON-Objekt sein."; }

        RowItem? row = null;
        Dictionary<ColumnItem, string> cells = [];
        foreach (var property in item.EnumerateObject()) {
            var name = property.Name.Trim();
            if (property.Value.ValueKind != JsonValueKind.String || property.Value.GetString() is not { } value) {
                return $"'{name}' braucht einen Textwert.";
            }

            if (name.Equals(SystemColumnKeys.RowKey, StringComparison.OrdinalIgnoreCase)) {
                if (row is not null) { return "Doppelter SYS_ROWKEY."; }
                row = tbl.Row.GetByKey(value.Trim());
                if (row is null) { return "Unbekannter Zeilen-Key: " + value; }
                if (!seen.Add(row)) { return "Doppelte Zeile: " + value; }
                continue;
            }

            if (tbl.Column[name] is not { IsDisposed: false } column) { return "Spalte nicht gefunden: " + name; }
            if (column.IsSystemColumn()) { return "Systemspalte nicht beschreibbar: " + name; }
            var problem = ColumnWriteProblem(tbl, column, value) ?? CellValueRightProblem(tbl, column);
            if (problem is not null) { return problem; }
            if (!cells.TryAdd(column, StorageTextOf(column, value))) { return "Doppelte Spalte: " + name; }
        }

        if (cells.Count == 0) { return "Keine Zellen angegeben."; }
        Dictionary<ColumnItem, string>? initial = null;
        if (row is null) {
            if (!allowAdd) { return "SYS_ROWKEY fehlt. Zum Anlegen --allow-add verwenden."; }
            if (RightProblem(tbl, CliRights.AddRow) is { } denied) { return denied; }
            // RowCollection.Add setzt die Anfangswerte in Spaltenreihenfolge und den Chunk zuletzt.
            // Filter können dabei z. B. aus einem leeren Eingabetext den Vorgabewert "0" machen.
            var unique = tbl.Column.ColumnsUsedInUniqueDefinition();
            var chunk = tbl.Column.ChunkValueColumn;
            string? chunkValue = null;
            initial = [];
            foreach (var column in tbl.Column) {
                if (!column.IsFirst && column.Value_for_Chunk == ChunkType.None && !unique.Contains(column)) { continue; }
                if (!cells.TryGetValue(column, out var input)) { return "Pflichtspalte fehlt: " + column.KeyName; }
                using var filter = new FilterItem(column, FilterType.Istgleich, input);
                if (FilterCollection.InitValue(column, true, false, filter) is not { } value) {
                    return "Ungültiger Anfangswert für " + column.KeyName;
                }
                if (column == chunk) { chunkValue = value; } else { initial[column] = value; }
            }
            if (chunk is not null && chunkValue is not null) { initial[chunk] = chunkValue; }
            if (tbl.IsNowNewRowPossible(chunkValue, false) is { Length: > 0 } reason) { return reason; }
        } else {
            foreach (var (column, value) in cells) {
                if (IsLocked(column, row)) { return $"Zeile {row.KeyName}, Spalte {column.KeyName} ist gesperrt."; }
                if (row.CellGetStringCore(column) == column.AutoCorrect(value, true)) { cells.Remove(column); }
            }
        }

        if (cells.Count > 0) { edits.Add((row, cells, initial)); }
        return null;
    }

    /// <summary>Prüft bei einem Bereichswechsel sowohl den bisherigen als auch den neuen Chunk.</summary>
    private static string? ChunkProblem(Table tbl, List<BatchRow> edits, HashSet<string> chunks) {
        if (tbl.Column.ChunkValueColumn is not { IsDisposed: false } column) { return null; }

        foreach (var (row, cells, initial) in edits) {
            if (row?.ChunkValue is { Length: > 0 } current) { chunks.Add(current); }
            if (initial?.GetValueOrDefault(column) is { Length: > 0 } first) { chunks.Add(first); }
            if (cells.TryGetValue(column, out var input) && column.AutoCorrect(input, true) is { Length: > 0 } target) {
                chunks.Add(target);
            }
        }

        foreach (var chunk in chunks) {
            if (tbl.IsValueEditable(chunk) is { Length: > 0 } reason) { return $"Datenbereich '{chunk}': {reason}"; }
        }
        return null;
    }

    /// <summary>Prüft nur die betroffenen eindeutigen Wertekombinationen einschließlich der Chunk-Spalte.</summary>
    private static string? UniqueProblem(Table tbl, List<BatchRow> edits) {
        if (tbl.UniqueValues.Count == 0) { return null; }
        HashSet<ColumnItem> changed = [];
        foreach (var (_, cells, _) in edits) { changed.UnionWith(cells.Keys); }

        foreach (var definition in tbl.UniqueValues) {
            List<ColumnItem> columns = [.. definition.KeyColumns];
            if (tbl.Column.ChunkValueColumn is { } chunk) { columns.AddIfNotExists(chunk); }
            if (!changed.Overlaps(columns)) { continue; }

            Dictionary<string, int> counts = new(StringComparer.OrdinalIgnoreCase);
            foreach (var existing in tbl.Row) {
                var key = ValuesKey(columns, existing, null);
                counts[key] = counts.GetValueOrDefault(key) + 1;
            }

            foreach (var (row, cells, initial) in edits) {
                // CellSet prüft nach jeder einzelnen Änderung, auch wenn erst die nächste
                // Spalte den endgültigen Schlüssel ergibt. Die eigene Zeile zählt nicht mit.
                var previous = row is null ? null : ValuesKey(columns, row, null);
                Dictionary<ColumnItem, string> projected = [];
                var next = previous;
                var steps = initial is null ? cells : initial.Concat(cells);
                foreach (var (column, input) in steps) {
                    if (!columns.Contains(column)) { continue; }
                    var value = column.AutoCorrect(input, true);
                    var current = projected.GetValueOrDefault(column) ?? row?.CellGetStringCore(column) ?? string.Empty;
                    if (value == current) { continue; }
                    projected[column] = value;
                    next = ValuesKey(columns, row, projected);
                    var own = next.Equals(previous, StringComparison.OrdinalIgnoreCase) ? 1 : 0;
                    if (counts.GetValueOrDefault(next) > own) {
                        return $"Zeile {row?.KeyName ?? "(neu)"}, Spalte {column.KeyName}: Werte für {definition.ReadableText()} sind bereits vergeben.";
                    }
                }

                if (row is not null && previous is not null) {
                    if (string.Equals(next, previous, StringComparison.OrdinalIgnoreCase)) { continue; }
                    if (!counts.TryGetValue(previous, out var count) || count == 0) { return "Zeile inzwischen geändert: " + row.KeyName; }
                    counts[previous] = count - 1;
                }
                // Auch eine neue Zeile mit durchgehend leerem Schlüssel belegt eine Kombination.
                if (next is null) {
                    next = ValuesKey(columns, null, null);
                    if (counts.GetValueOrDefault(next) > 0) { return $"Leere Werte für {definition.ReadableText()} sind bereits vergeben."; }
                }
                counts[next] = 1;
            }
        }
        return null;
    }

    private static string ValuesKey(List<ColumnItem> columns, RowItem? row, Dictionary<ColumnItem, string>? cells) {
        var key = new StringBuilder();
        foreach (var column in columns) {
            var value = cells is not null && cells.TryGetValue(column, out var input)
                ? input
                : row?.CellGetStringCore(column) ?? string.Empty;
            key.Append(value.Length.ToString1()).Append(':').Append(value);
        }
        return key.ToString();
    }

    private static string? ApplyRow(Table tbl, RowItem? row, Dictionary<ColumnItem, string> cells, List<TableScriptDescription> scripts) {
        if (row is not null && !tbl.Row.Contains(row)) { return "Zeile nicht mehr vorhanden."; }
        foreach (var (column, value) in cells) {
            if (!tbl.Column.Contains(column)) { return "Spalte nicht mehr vorhanden: " + column.KeyName; }
            var problem = ColumnWriteProblem(tbl, column, value) ?? CellValueRightProblem(tbl, column);
            if (problem is not null) { return problem; }
            if (row is not null && IsLocked(column, row)) { return "Zelle inzwischen gesperrt: " + column.KeyName; }
        }

        if (row is null) {
            if (RightProblem(tbl, CliRights.AddRow) is { } denied) { return denied; }

            List<FilterItem> filter = [];
            try {
                foreach (var (column, value) in cells) {
                    filter.Add(new FilterItem(column, FilterType.Istgleich, value));
                }
                // Add kann bei übereinstimmenden Unique-Werten eine bestehende Zeile zurückgeben.
                var before = tbl.Row.Count;
                var result = tbl.Row.Add([.. filter], "bcr table-batch");
                if (result.IsFailed || result.Value is not RowItem created) { return "Anlegen fehlgeschlagen: " + result.FailedReason; }
                if (tbl.Row.Count <= before) { return "Die Zeile existiert bereits: " + created.KeyName; }
                row = created;
            } finally {
                foreach (var item in filter) { item.Dispose(); }
            }
        }

        foreach (var (column, value) in cells) {
            var expected = column.AutoCorrect(value, true);
            if (row.CellGetStringCore(column) == expected) { continue; }
            if (IsLocked(column, row)) { return "Zelle inzwischen gesperrt: " + column.KeyName; }
            var error = row.CellSet(column, value, "bcr table-batch");
            if (error.Length > 0) { return column.KeyName + ": " + error; }
            if (row.CellGetStringCore(column) != expected) { return "Wert nicht übernommen: " + column.KeyName; }
        }

        foreach (var script in scripts) {
            if (RightProblem(tbl, CliRights.ExecuteScript) is { } denied) { return denied; }
            if (!tbl.EventScript.Contains(script) || !script.NeedRow) { return "Zeilenskript inzwischen geändert: " + script.KeyName; }
            var result = tbl.ExecuteScript(script, !script.ValuesReadOnly, row, null, true, true, false, null);
            if (result.Failed) { return script.KeyName + ": " + result.ProtocolText; }
        }

        Out("Übernommen: " + row.KeyName);
        return null;
    }
}
