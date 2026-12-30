// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.Diagnostics;
using System.Text;

namespace BlueTable.ClassesStatic;

public static class CsvHelper {

    #region Methods

    public static string EscapeCSVField(string field, char separator) {
        if (string.IsNullOrEmpty(field)) { return string.Empty; }

        var needsQuoting = field.Contains(separator) || field.AsSpan().ContainsAny('"', '\r', '\n');

        if (!needsQuoting) { return field; }

        return "\"" + field.Replace("\"", "\"\"") + "\"";
    }

    /// <summary>
    /// Exportiert die ausgewählten Zeilen als CSV mit formatierten Zellwerten und optionaler Kopfzeile.
    /// </summary>
    public static string ExportCsv(Table tbl, FirstRow firstRow, IEnumerable<ColumnItem>? columnList, IEnumerable<RowItem> sortedRows) {
        var columns = columnList?.ToList() ?? [.. tbl.Column.Where(c => c is not null)];

        var sb = new StringBuilder();
        switch (firstRow) {
            case FirstRow.Without:
                break;

            case FirstRow.ColumnCaption:
            case FirstRow.ColumnInternalName:
                AppendCsvRow(sb, columns, ';', firstRow, null, true);
                break;

            default:
                Develop.DebugPrint(firstRow);
                break;
        }

        foreach (var thisRow in sortedRows) {
            if (thisRow is not { IsDisposed: false }) { continue; }
            AppendCsvRow(sb, columns, ';', FirstRow.Without, thisRow, true);
        }

        while (sb.Length > 0 && sb[^1] is '\r' or '\n') { sb.Length--; }
        return sb.ToString();
    }

    /// <summary>
    /// Exportiert gespeicherte Spalten in Ansicht 0 und die Zeilen in Speicherreihenfolge.
    /// Der CSV-Text enthält auf Wunsch die Spaltenschlüssel in der ersten Zeile.
    /// </summary>
    public static string ExportCSV(Table table, char separator, bool firstLineIsHeader) {
        var sb = new StringBuilder();

        var columns = table.Column.ViewZeroOrder
            .Where(col => col.SaveContent)
            .ToList();

        if (columns.Count == 0) { return string.Empty; }

        if (firstLineIsHeader) {
            AppendCsvRow(sb, columns, separator, FirstRow.ColumnInternalName, null, false);
        }

        foreach (var row in table.RowsInSaveOrder()) {
            AppendCsvRow(sb, columns, separator, FirstRow.Without, row, false);
        }

        return sb.ToString();
    }

    public static string ImportCsv(Table table, string importText, bool zeileZuordnen, string splitChar, bool eliminateMultipleSplitter, bool eliminateSplitterAtStart) => ImportCsv(table, importText, zeileZuordnen, splitChar.Length > 0 ? splitChar[0] : ';', eliminateMultipleSplitter, eliminateSplitterAtStart);

    public static string ImportCsv(Table table, string importText, bool zeileZuordnen, char separator = ';', bool eliminateMultipleSplitter = false, bool eliminateSplitterAtStart = false) {
        var f = table.IsGenericEditable(false);

        if (!string.IsNullOrEmpty(f)) {
            Develop.Message(ErrorType.Warning, table, ImageCode.Tabelle, $"Abbruch, {f}");
            return $"Abbruch, {f}";
        }

        #region Die Zeilen (zeil) vorbereiten

        List<List<string>> zeil = [];
        var neuZ = 0;
        foreach (var record in SplitCsvRecords(importText)) {
            var line = record;
            if (eliminateMultipleSplitter) {
                line = line.Replace(separator.ToString() + separator.ToString(), separator.ToString());
            }
            if (eliminateSplitterAtStart) {
                line = line.TrimStart(separator);
            }
            line = line.TrimEnd(separator);
            zeil.Add([.. ParseCSVLine(line, separator)]);
        }

        if (zeil.Count == 0) {
            Develop.Message(ErrorType.Warning, table, ImageCode.Tabelle, "Abbruch, keine Zeilen zum Importieren erkannt.");
            return "Abbruch, keine Zeilen zum Importieren erkannt.";
        }

        #endregion

        #region Spaltenreihenfolge (columns) ermitteln

        List<ColumnItem> columns = [];
        var startZ = 1;

        for (var spaltNo = 0; spaltNo < zeil[0].Count; spaltNo++) {
            if (string.IsNullOrEmpty(zeil[0][spaltNo])) {
                Develop.Message(ErrorType.Warning, table, ImageCode.Tabelle, "Abbruch, leerer Spaltenname.");
                return "Abbruch,<br>leerer Spaltenname.";
            }
            zeil[0][spaltNo] = BlueBasics.Classes.Formats.SystemNameFormat.MakeValid(zeil[0][spaltNo]);

            var col = table.Column[zeil[0][spaltNo]];
            if (col is null) {
                if (!ColumnItem.IsValidColumnKey(zeil[0][spaltNo])) {
                    Develop.Message(ErrorType.Warning, table, ImageCode.Tabelle, "Abbruch, ungültiger Spaltenname.");
                    return "Abbruch,<br>ungültiger Spaltenname.";
                }

                col = table.Column.Add(zeil[0][spaltNo], string.Empty, null, string.Empty, ChangeFlags.UserCommand);
                col?.Caption = zeil[0][spaltNo];
            }

            if (col is null) {
                Develop.Message(ErrorType.Warning, table, ImageCode.Tabelle, "Abbruch, Spaltenfehler.");
                return "Abbruch,<br>Spaltenfehler.";
            }

            columns.Add(col);
        }

        // Die System-Spaltenzeiger nach den Spalten-Neuaufnahmen einmalig neu bilden.
        table.Column.GetSystems();

        #endregion

        #region Neue Werte in ein Dictionary schreiben (dictNeu)

        var dictNeu = new Dictionary<string, int>(zeil.Count - startZ);

        for (var rowNo = startZ; rowNo < zeil.Count; rowNo++) {
            if (zeileZuordnen) {
                if (zeil[rowNo].Count > 0 && zeil[rowNo][0] is { Length: > 0 } key) {
                    dictNeu.TryAdd(key.ToUpperInvariant(), rowNo);
                }
            } else {
                dictNeu.Add(rowNo.ToString1(), rowNo);
            }
        }

        #endregion

        #region Zeilen, die BEACHTET werden sollen, in ein Dictionary schreiben (dictVorhanden)

        var dictVorhanden = new Dictionary<string, RowItem>(zeileZuordnen ? table.Row.Count : 0);

        if (zeileZuordnen) {
            foreach (var thisR in table.Row) {
                var cv = thisR.CellFirstString().ToUpperInvariant();
                if (!dictVorhanden.TryAdd(cv, thisR)) {
                    Develop.Message(ErrorType.Warning, table, ImageCode.Tabelle, "Abbruch, vorhandene Zeilen der Tabelle '" + table.Caption + "' sind nicht eindeutig.");
                    return "Abbruch, vorhandene Zeilen sind nicht eindeutig.";
                }
            }
        }

        #endregion

        #region Der eigentliche Import

        var progressSw = Stopwatch.StartNew();

        var no = 0;
        foreach (var thisD in dictNeu) {
            no++;

            #region Spaltenanzahl zum Import ermitteln (maxColCount)

            var values = zeil[thisD.Value];
            var maxColCount = Math.Min(values.Count, columns.Count);

            if (maxColCount == 0) {
                Develop.Message(ErrorType.Warning, table, ImageCode.Tabelle, "Abbruch, Leere Zeile im Import.");
                return "Abbruch, Leere Zeile im Import.";
            }

            #endregion

            #region Row zum schreiben ermitteln (row)

            // Bereits zugeordnete Zeilen werden nicht erneut gesucht.
            if (!dictVorhanden.Remove(thisD.Key, out var row)) {
                neuZ++;
                row = table.Row.Add(values[0], "Import, fehlende Zeile", ChangeFlags.UserCommand);
            }

            if (row is null) {
                Develop.Message(ErrorType.Warning, table, ImageCode.Tabelle, "Abbruch, Import-Fehler.");
                return "Abbruch, Import-Fehler.";
            }

            #endregion

            #region Werte in die Spalten schreiben

            for (var colNo = 0; colNo < maxColCount; colNo++) {
                if (row.CellSet(columns[colNo], values[colNo], "CSV-Import", ChangeFlags.UserCommand) is { Length: > 0 } error) {
                    var message = $"CSV-Import bei Datensatz {thisD.Value + 1}, Spalte '{columns[colNo].KeyName}' abgebrochen. {error}";
                    Develop.Message(ErrorType.Warning, table, ImageCode.Tabelle, message);
                    return message;
                }
            }

            #endregion

            #region Speichern und Ausgabe

            if (progressSw.Elapsed.TotalSeconds > 4.5) {
                Develop.Message(ErrorType.Info, table, ImageCode.Tabelle, $"Import: Zeile {no} von {zeil.Count}");
                progressSw.Restart();
            }

            #endregion
        }

        #endregion

        Develop.Message(ErrorType.Info, table, ImageCode.Tabelle, "<b>Import abgeschlossen.</b>\r\n" + neuZ + " neue Zeilen erstellt.");
        return string.Empty;
    }

    /// <summary>
    /// Teilt CSV-Daten an Zeilenumbrüchen außerhalb von Anführungszeichen.
    /// </summary>
    public static List<string> SplitCsvRecords(string text) {
        List<string> records = [];
        var start = 0;
        var inQuotes = false;
        for (var i = 0; i < text.Length; i++) {
            var c = text[i];
            if (c == '"') {
                if (inQuotes && i + 1 < text.Length && text[i + 1] == '"') {
                    i++;
                } else {
                    inQuotes = !inQuotes;
                }
            } else if (!inQuotes && c is '\r' or '\n') {
                records.Add(text[start..i]);
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') { i++; }
                start = i + 1;
            }
        }

        if (start < text.Length || records.Count == 0) { records.Add(text[start..]); }
        return records;
    }

    public static IEnumerable<string> ParseCSVLine(string line, char separator) {
        if (!line.Contains('"')) {
            var start = 0;
            for (var end = line.IndexOf(separator); end >= 0; end = line.IndexOf(separator, start)) {
                yield return line[start..end];
                start = end + 1;
            }
            yield return line[start..];
            yield break;
        }

        var currentField = new StringBuilder();
        var inQuotes = false;

        for (var i = 0; i < line.Length; i++) {
            var c = line[i];

            if (inQuotes) {
                if (c == '"') {
                    if (i + 1 < line.Length && line[i + 1] == '"') {
                        currentField.Append('"');
                        i++;
                    } else {
                        inQuotes = false;
                    }
                } else {
                    currentField.Append(c);
                }
            } else {
                if (c == '"') {
                    inQuotes = true;
                } else if (c == separator) {
                    yield return currentField.ToString();
                    currentField.Clear();
                } else {
                    currentField.Append(c);
                }
            }
        }

        yield return currentField.ToString();
    }

    private static void AppendCsvRow(StringBuilder sb, List<ColumnItem> columns, char separator, FirstRow firstRow, RowItem? row, bool plainText) {
        for (var colNr = 0; colNr < columns.Count; colNr++) {
            if (columns[colNr] is not { } col) { continue; }
            string value;
            if (row is null) {
                value = firstRow == FirstRow.ColumnCaption ? col.ReadableText() : col.KeyName;
            } else {
                value = row.CellGetString(col);
                if (plainText && col.TextFormatingAllowed) { value = value.HtmlToPlain(); }
            }

            sb.Append(EscapeCSVField(value, separator));
            if (colNr < columns.Count - 1) { sb.Append(separator); }
        }
        sb.Append(plainText ? "\r\n" : Environment.NewLine);
    }

    #endregion
}