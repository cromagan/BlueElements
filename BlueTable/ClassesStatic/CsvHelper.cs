// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.Diagnostics;
using System.Text;

namespace BlueTable.ClassesStatic;

public static class CsvHelper {

    #region Methods

    public static string EscapeCSVField(string field, char separator) {
        if (string.IsNullOrEmpty(field)) { return string.Empty; }

        var needsQuoting = field.Contains(separator) ||
                           field.Contains('"') ||
                           field.Contains('\r') ||
                           field.Contains('\n');

        if (!needsQuoting) { return field; }

        return "\"" + field.Replace("\"", "\"\"") + "\"";
    }

    public static List<string> EscapeCSVFields(List<string> fields, char separator) =>
        fields.Select(field => EscapeCSVField(field, separator)).ToList();

    /// <summary>
    /// Serialisiert die Tabelle RFC-4180-konform: Felder mit Separator, Anführungszeichen
    /// oder Zeilenumbrüchen werden in Anführungszeichen gesetzt, sodass der Round-Trip
    /// mit SplitCsvRecords und ParseCSVLine verlustfrei ist.
    /// </summary>
    public static string ExportCsv(Table tbl, FirstRow firstRow, IEnumerable<ColumnItem>? columnList, IEnumerable<RowItem> sortedRows) {
        var columns = columnList?.ToList() ?? [.. tbl.Column.Where(c => c is not null)];

        var sb = new StringBuilder();
        switch (firstRow) {
            case FirstRow.Without:
                break;

            case FirstRow.ColumnCaption:
                AppendCsvRow(sb, columns, c => c.ReadableText());
                break;

            case FirstRow.ColumnInternalName:
                AppendCsvRow(sb, columns, c => c.KeyName);
                break;

            default:
                Develop.DebugPrint(firstRow);
                break;
        }

        foreach (var thisRow in sortedRows) {
            if (thisRow is not { IsDisposed: false }) { continue; }
            AppendCsvRow(sb, columns, c => FormatCellForCsv(thisRow, c));
        }

        return sb.ToString().TrimEnd('\r', '\n');
    }

    /// <summary>
    /// Serialisiert die Tabelle zu einem CSV-String. Spalten- und Zeilenauswahl
    /// erfolgen einheitlich über ColumnCollection.ViewZeroOrder bzw.
    /// Table.RowsInSaveOrder; Spalten mit
    /// ColumnItem.SaveContent == false werden ausgelassen.
    /// Felder werden escapet (in Anführungszeichen gesetzt, wenn sie Separator,
    /// ", \r oder \n enthalten), sodass der Round-Trip mit
    /// SplitCsvRecords und ParseCSVLine verlustfrei ist.
    /// Zeilentrenner ist Environment.NewLine.
    /// </summary>
    /// <param name="firstLineIsHeader">Wenn true, wird als erste Zeile ein Header
    /// mit den KeyName-Werten der Spalten geschrieben.</param>
    public static string ExportCSV(Table table, char separator, bool firstLineIsHeader) {
        var sb = new StringBuilder();

        var columns = table.Column.ViewZeroOrder
            .Where(col => col.SaveContent)
            .ToList();

        if (columns.Count == 0) { return string.Empty; }

        if (firstLineIsHeader) {
            var headerFields = columns.Select(col => EscapeCSVField(col.KeyName, separator));
            sb.AppendJoin(separator, headerFields).AppendLine();
        }

        foreach (var row in table.RowsInSaveOrder()) {
            var escapedFields = EscapeCSVFields(columns.Select(row.CellGetString).ToList(), separator);
            sb.AppendJoin(separator, escapedFields).AppendLine();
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

        var dictNeu = new Dictionary<string, List<string>>();

        for (var rowNo = startZ; rowNo < zeil.Count; rowNo++) {
            if (zeileZuordnen) {
                if (zeil[rowNo].Count > 0 && !string.IsNullOrEmpty(zeil[rowNo][0]) && !dictNeu.ContainsKey(zeil[rowNo][0].ToUpperInvariant())) {
                    dictNeu.Add(zeil[rowNo][0].ToUpperInvariant(), zeil[rowNo]);
                }
            } else {
                dictNeu.Add(rowNo.ToString1(), zeil[rowNo]);
            }
        }

        #endregion

        #region Zeilen, die BEACHTET werden sollen, in ein Dictionary schreiben (dictVorhanden)

        var dictVorhanden = new Dictionary<string, RowItem>();

        if (zeileZuordnen) {
            foreach (var thisR in table.Row) {
                var cv = thisR.CellFirstString().ToUpperInvariant();
                if (!string.IsNullOrEmpty(cv) && !dictVorhanden.ContainsKey(cv)) {
                    dictVorhanden.Add(cv, thisR);
                } else {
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

            var maxColCount = Math.Min(thisD.Value.Count, columns.Count);

            if (maxColCount == 0) {
                Develop.Message(ErrorType.Warning, table, ImageCode.Tabelle, "Abbruch, Leere Zeile im Import.");
                return "Abbruch, Leere Zeile im Import.";
            }

            #endregion

            #region Row zum schreiben ermitteln (row)

            if (!dictVorhanden.TryGetValue(thisD.Key, out var row)) {
                neuZ++;
                row = table.Row.Add(thisD.Value[0], "Import, fehlende Zeile", ChangeFlags.UserCommand);
            } else {
                dictVorhanden.Remove(thisD.Key); // Speedup
            }

            if (row is null) {
                Develop.Message(ErrorType.Warning, table, ImageCode.Tabelle, "Abbruch, Import-Fehler.");
                return "Abbruch, Import-Fehler.";
            }

            #endregion

            #region Werte in die Spalten schreiben

            for (var colNo = 0; colNo < maxColCount; colNo++) {
                row.CellSet(columns[colNo], thisD.Value[colNo], "CSV-Import", ChangeFlags.UserCommand);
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
    /// Teilt einen CSV-Text in Datensätze auf; Zeilentrenner sind \r, \n oder \r\n.
    /// Zeilenumbrüche innerhalb von Anführungszeichen bleiben erhalten (RFC 4180).
    /// </summary>
    public static List<string> SplitCsvRecords(string text) {
        List<string> records = [];
        var current = new StringBuilder();
        var inQuotes = false;

        for (var i = 0; i < text.Length; i++) {
            var c = text[i];

            if (inQuotes) {
                current.Append(c);
                if (c == '"') {
                    if (i + 1 < text.Length && text[i + 1] == '"') {
                        current.Append('"');
                        i++;
                    } else {
                        inQuotes = false;
                    }
                }
            } else if (c == '"') {
                inQuotes = true;
                current.Append(c);
            } else if (c is '\r' or '\n') {
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') { i++; }
                records.Add(current.ToString());
                current.Clear();
            } else {
                current.Append(c);
            }
        }

        if (current.Length > 0 || records.Count == 0) { records.Add(current.ToString()); }

        return records;
    }

    public static IEnumerable<string> ParseCSVLine(string line, char separator) {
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

    private static void AppendCsvRow(StringBuilder sb, List<ColumnItem> columns, Func<ColumnItem, string> formatter) {
        for (var colNr = 0; colNr < columns.Count; colNr++) {
            if (columns[colNr] is { } col) {
                sb.Append(EscapeCSVField(formatter(col), ';'));
                if (colNr < columns.Count - 1) { sb.Append(';'); }
            }
        }
        sb.Append("\r\n");
    }

    private static string FormatCellForCsv(RowItem row, ColumnItem column) {
        var tmp = row.CellGetString(column);

        if (column.TextFormatingAllowed) {
            tmp = tmp.HtmlToPlain();
        }

        return tmp;
    }

    #endregion
}