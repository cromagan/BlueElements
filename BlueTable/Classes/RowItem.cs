// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueScript.Classes;
using BlueTable.EventArgs;
using System.Collections.ObjectModel;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using static BlueTable.Classes.Table;
using Vergleichswert = (double? Zahl, System.TimeSpan? Uhrzeit, System.DateTime? Datum);

namespace BlueTable.Classes;

public sealed class RowItem : ICanBeEmpty, IDisposableExtended, IHasChunkValue, IHasVersion, IHasTable, IEditable, IReadableText, IFragmentStoreable {

    #region Fields

    /// <summary>
    /// Marker in der SysRowState-Spalte für "bereits invalidiert, nur Neuberechnung offen".
    /// </summary>
    public const string InvalidatedStateValue = "01.01.1900";

    private volatile int _isDisposedFlag;
    private int _version;
    private RowPrepareFormulaEventArgs? _lastCheckedEventArgs;
    #endregion

    #region Constructors

    public RowItem(Table table, string key) {
        Table = table;
        KeyName = key;
    }

    #endregion

    #region Destructors

    ~RowItem() => Dispose(false);

    #endregion

    #region Events

    public event EventHandler? Disposed;

    public event EventHandler<RowPrepareFormulaEventArgs>? RowChecked;

    #endregion

    #region Properties

    public string CaptionForEditor => "Zeile";

    public string ChunkValue {
        get {
            if (IsDisposed || Table is not { IsDisposed: false } tb) { return string.Empty; }

            if (tb.Column.ChunkValueColumn is { IsDisposed: false } spc) { return CellGetStringCore(spc); }
            return string.Empty;
        }
    }

    public bool IsDisposed => _isDisposedFlag == 1;

    public string KeyName { get; }

    /// <summary>Ändert sich bei Zelländerungen und beim Verwerfen der Formelprüfung.</summary>
    public int Version => Volatile.Read(ref _version);

    public Table? Table {
        get;
        private set {
            if (IsDisposed || (value?.IsDisposed ?? true)) { value = null; }
            if (value == field) { return; }

            field = value;
        }
    }

    /// <summary>
    /// Interner Zeitstempel der letzten Zelländerung der Zeile.
    /// Wird nach der LinkedCell-Reparatur auf DateTime.MinValue gesetzt (nichts mehr zu reparieren).
    /// </summary>
    internal DateTime LastLinkedCellCheck { get; set; }

    #endregion

    #region Methods

    /// <summary>
    /// Erzeugt die Skript-Variable einer Zelle. Bei ListElement-Spalten befüllen Spalten mit
    /// demselben Basisnamen (z. B. Test2, Test5) gemeinsam die Liste Test in vars, die
    /// Nummer (hier 2 und 5) ist die nullbasierte Position des Zellwerts. Die Liste ist schreibbar,
    /// wenn mindestens eine beisteuernde Spalte schreibbar ist; wird eine bereits in vars
    /// enthaltene Liste ergänzt, ist ein erneutes Add der Rückgabe wirkungslos.
    /// </summary>
    public static ScriptVariable? CellToVariable(VariableCollection vars, ColumnItem? column, RowItem? row, bool readOnly, bool virtualcolumns) {
        if (column is not { ScriptType: not (ScriptType.Nicht_vorhanden or ScriptType.undefiniert) }) { return null; }

        if (!column.SaveContent) {
            if (!virtualcolumns) { return null; }
            readOnly = false;
        }

        if (!column.CanBeChangedByRules()) { readOnly = true; }

        var value = row?.CellGetString(column) ?? string.Empty;

        if (column.ScriptType is ScriptType.ListElement) {
            if (!ColumnItem.TrySplitListElementName(column.KeyName, out var basename, out var elementNr)) {
                Develop.DebugPrint("Ungültiges ListElement-Format (NameZahl): " + column.KeyName);
                return null;
            }

            if (vars.GetByKey(basename) is not ListOfStringsScriptVariable list) {
                return new ListOfStringsScriptVariable(basename, FillListElement(null, elementNr, value), readOnly, "Liste der Spalten " + basename + "0, " + basename + "1, …");
            }

            if (list.ReadOnly && !readOnly) { list.ReadOnly = false; }

            // Die Initialisierung ist keine Skriptzuweisung und erzeugt keinen Journal-Eintrag.
            FillListElement(list.ValueList, elementNr, value);

            return list;
        }

        return CellToVariable(column.KeyName, column.ScriptType, value, readOnly, "Spalte: " + column.ReadableText());
    }

    public static ScriptVariable? CellToVariable(string varname, ScriptType scriptType, string value, bool readOnly, string coment) {
        switch (scriptType) {
            case ScriptType.Bool:
                return new BoolScriptVariable(varname, value.FromPlusMinus(), readOnly, coment);

            case ScriptType.List:
                return new ListOfStringsScriptVariable(varname, value.SplitAndCutByCr(), readOnly, coment);

            case ScriptType.ListElement:
                if (!ColumnItem.TrySplitListElementName(varname, out var basename, out var elementNr)) {
                    Develop.DebugPrint("Ungültiges ListElement-Format (NameZahl): " + varname);
                    return null;
                }
                return new ListOfStringsScriptVariable(basename, FillListElement(null, elementNr, value), readOnly, coment);

            case ScriptType.Numeral:
                return new DoubleScriptVariable(varname, DoubleParse(value), readOnly, coment);

            case ScriptType.Numeral_Readonly:
                return new DoubleScriptVariable(varname, DoubleParse(value), true, coment);

            case ScriptType.String:
                return new StringScriptVariable(varname, value, readOnly, coment);

            case ScriptType.String_Readonly:
                return new StringScriptVariable(varname, value, true, coment);

            case ScriptType.Bool_Readonly:
                return new BoolScriptVariable(varname, value.FromPlusMinus(), true, coment);

            case ScriptType.List_Readonly:
                return new ListOfStringsScriptVariable(varname, value.SplitAndCutByCr(), true, coment);

            case ScriptType.Nicht_vorhanden:
                return null;

            default:
                Develop.DebugPrint(scriptType);
                return null;
        }
    }

    public string CellFirstString() {
        if (IsDisposed || Table is not { IsDisposed: false } tb || tb.Column.First is not { IsDisposed: false } fc) { return string.Empty; }
        return CellGetString(fc);
    }

    public bool CellGetBoolean(string columnKey) => CellGetBoolean(Table?.Column[columnKey]);

    public bool CellGetBoolean(ColumnItem? column) => CellGetString(column).FromPlusMinus();

    /// <summary>
    ///
    /// </summary>
    /// <param name="columnKey"></param>
    /// <returns>DateTime.MinValue bei Fehlern</returns>
    public DateTime CellGetDateTime(string columnKey) => CellGetDateTime(Table?.Column[columnKey]);

    /// <summary>
    ///
    /// </summary>
    /// <returns>DateTime.MinValue bei Fehlern</returns>
    public DateTime CellGetDateTime(ColumnItem? column) {
        var value = CellGetString(column) ?? string.Empty;
        return DateTimeTryParse(value, out var d) ? d : DateTime.MinValue;
    }

    /// <summary>
    ///
    /// </summary>
    /// <param name="columnKey"></param>
    /// <returns>0 bei Fehlern</returns>
    public double CellGetDouble(string columnKey) => CellGetDouble(Table?.Column[columnKey]);

    /// <summary>
    ///
    /// </summary>
    /// <param name="column"></param>
    /// <returns>0 bei Fehlern</returns>
    public double CellGetDouble(ColumnItem? column) => DoubleParse(CellGetString(column));

    /// <summary>
    ///
    /// </summary>
    /// <param name="columnKey"></param>
    /// <returns>0 bei Fehlern</returns>
    public int CellGetInteger(string columnKey) => CellGetInteger(Table?.Column[columnKey]);

    /// <summary>
    ///
    /// </summary>
    /// <param name="column"></param>
    /// <returns>0 bei Fehlern</returns>
    public int CellGetInteger(ColumnItem? column) => IntParse(CellGetString(column));

    public List<string> CellGetList(ColumnItem? column) {
        if (column?.Table is not { IsDisposed: false }) { return []; }

        if (column.TextFormatingAllowed) {
            return [.. CellGetString(column).SplitAndCutBy("<br>")];
        }

        return [.. CellGetString(column).SplitAndCutByCr()];
    }

    public List<string> CellGetList(string columnKey) => CellGetList(Table?.Column[columnKey]);

    public string CellGetString(string columnKey) => CellGetString(Table?.Column[columnKey]);

    public string CellGetString(ColumnItem? column) {
        if (column is not { IsDisposed: false }) {
            if (!IsDisposed && Table is { IsDisposed: false } tb) {
                tb.DevelopWarnung("Spalte ungültig! (" + (column?.KeyName ?? "?") + ")");
            }
            return string.Empty;
        }

        // Der Zellzugriff prüft Zeile und Tabelle und lädt keine verknüpften Chunks nach.
        return CellGetStringCore(column);
    }

    public string CellGetStringCore(ColumnItem? column) => Table?.Cell[column, this]?.Value ?? string.Empty;

    public string CellSet(string columnKey, bool value, string comment) => CellSet(columnKey, value, comment, ChangeFlags.UserCommand);

    /// <summary>
    /// Setzt den Zellwert über den Spalten-Schlüssel; mit ChangeFlags.None bleibt der
    /// Schreibzugriff ohne Journal und ohne Events (Bulk-Kontexte).
    /// </summary>
    public string CellSet(string columnKey, bool value, string comment, ChangeFlags reason) => CellSet(Table?.Column[columnKey], value.ToPlusMinus(), comment, reason);

    public string CellSet(ColumnItem column, bool value, string comment) => CellSet(column, value.ToPlusMinus(), comment, ChangeFlags.UserCommand);

    public string CellSet(ColumnItem column, bool value, string comment, ChangeFlags reason) => CellSet(column, value.ToPlusMinus(), comment, reason);

    public string CellSet(string columnKey, string value, string comment) => CellSet(columnKey, value, comment, ChangeFlags.UserCommand);

    /// <summary>
    /// Setzt den Zellwert über den Spalten-Schlüssel; mit ChangeFlags.None bleibt der
    /// Schreibzugriff ohne Journal und ohne Events (Bulk-Kontexte).
    /// </summary>
    public string CellSet(string columnKey, string value, string comment, ChangeFlags reason) => CellSet(Table?.Column[columnKey], value, comment, reason);

    public string CellSet(string columnKey, double value, string comment) => CellSet(Table?.Column[columnKey], value.ToString1_5(), comment);

    public string CellSet(ColumnItem column, double value, string comment) => CellSet(column, value.ToString1_5(), comment);

    public string CellSet(string columnKey, int value, string comment) => CellSet(Table?.Column[columnKey], value.ToString1(), comment);

    public string CellSet(ColumnItem column, int value, string comment) => CellSet(column, value.ToString1(), comment);

    /// <summary>
    /// Setzt den Zellwert über den Spalten-Schlüssel; mit ChangeFlags.None bleibt der
    /// Schreibzugriff ohne Journal und ohne Events (Bulk-Kontexte).
    /// </summary>
    public string CellSet(string columnKey, int value, string comment, ChangeFlags reason) => CellSet(Table?.Column[columnKey], value.ToString1(), comment, reason);

    /// <summary>
    /// Setzt den Zellwert; mit ChangeFlags.None bleibt der Schreibzugriff ohne Journal
    /// und ohne Events (Bulk-Kontexte).
    /// </summary>
    public string CellSet(ColumnItem column, int value, string comment, ChangeFlags reason) => CellSet(column, value.ToString1(), comment, reason);

    public string CellSet(string columnKey, IEnumerable<string>? value, string comment) => CellSet(Table?.Column[columnKey], value is not null ? string.Join('\r', value) : string.Empty, comment);

    public string CellSet(ColumnItem column, IEnumerable<string>? value, string comment) => CellSet(column, value is not null ? string.Join('\r', value) : string.Empty, comment);

    public string CellSet(string columnKey, DateTime value, string comment) => CellSet(Table?.Column[columnKey], value.ToString5(), comment);

    public string CellSet(ColumnItem column, DateTime value, string comment) => CellSet(column, value.ToString5(), comment);

    /// <summary>
    /// Setzt den Zellwert über den Spalten-Schlüssel; mit ChangeFlags.None bleibt der
    /// Schreibzugriff ohne Journal und ohne Events (Bulk-Kontexte).
    /// </summary>
    public string CellSet(string columnKey, DateTime value, string comment, ChangeFlags reason) => CellSet(Table?.Column[columnKey], value.ToString5(), comment, reason);

    /// <summary>
    /// Lenkt den Wert evtl. auf die verlinkte Zelle um
    /// </summary>
    /// <param name="column"></param>
    /// <param name="value"></param>
    /// <param name="comment"></param>
    /// <returns></returns>
    public string CellSet(ColumnItem? column, string value, string comment) => CellSet(column, value, comment, ChangeFlags.UserCommand);

    /// <summary>
    /// Sichert die aktuellen Zellwerte aller Skript-relevanten Spalten, um beim Zurückschreiben von
    /// Skript-Variablen konkurrierende Änderungen spaltengenau zu erkennen. Von den Systemspalten nur
    /// die fremd änderbaren (RowKey, Correct, Locked); Changer, DateChanged und RowState
    /// pflegt die eigene Schreib-Pipeline und sind kein Konkurrenz-Hinweis.
    /// </summary>
    public Dictionary<ColumnItem, string> CellStartValues() {
        var result = new Dictionary<ColumnItem, string>();
        if (IsDisposed || Table is not { IsDisposed: false } tb) { return result; }

        result.EnsureCapacity(tb.Column.Count);
        foreach (var column in tb.Column) {
            if (column is not { IsDisposed: false } col) { continue; }

            // Von den Systemspalten nur die fremd änderbaren (RowKey, Correct, Locked);
            // Changer, DateChanged und RowState pflegt die eigene Schreib-Pipeline und sind kein Konkurrenz-Hinweis.
            // RowKey ist nach dem Anlegen unveränderlich (KeyName get-only) und kann nie ein falscher Konkurrenz-Hinweis sein.
            if (col.IsSystemColumn() && col != tb.Column.SysRowKey && col != tb.Column.SysCorrect && col != tb.Column.SysLocked) { continue; }

            if (col.ScriptType is ScriptType.Nicht_vorhanden or ScriptType.undefiniert) { continue; }

            result.Add(col, CellGetStringCore(col));
        }

        return result;
    }

    public RowPrepareFormulaEventArgs CheckRow() {
        if (Volatile.Read(ref _lastCheckedEventArgs) is { } cached &&
            (cached.PrepareFormulaFeedback.NeedsScriptFix || !cached.PrepareFormulaFeedback.Failed)) { return cached; }

        var version = Version;
        RowPrepareFormulaEventArgs CacheResult(RowPrepareFormulaEventArgs result) {
            // Ein parallel nachgeladener Wert darf kein veraltetes Ergebnis im Cache hinterlassen.
            if (version == Version) {
                Volatile.Write(ref _lastCheckedEventArgs, result);
                if (version != Version) {
                    Interlocked.CompareExchange(ref _lastCheckedEventArgs, null, result);
                }
            }
            return result;
        }

        var sef = Table?.ExecuteScript(ScriptEventTypes.prepare_formula, string.Empty, true, this, null, true, false, 0) ?? new ScriptEndedFeedback("Tabelle verworfen", false, false, "Allgemein");

        if (sef.Failed) {
            return CacheResult(new RowPrepareFormulaEventArgs(this, null, sef, $"Das Skript konnte die Zeile nicht durchrechnen: {sef.FailedReason}", null));
        }

        // RowColor setzt das prepare_formula-Skript als Hex-Code (RGB/ARGB, mit oder ohne #).
        Color? b = null;
        if (sef.Variables?.GetByKey("RowColor") is StringScriptVariable vs && vs.ValueString is { Length: > 0 } hex && ColorTryParse(hex, out var c)) { b = c; }
        if (RowCollection.TryGetFailedReason(this, out var reason)) {
            return CacheResult(new RowPrepareFormulaEventArgs(this, null, sef, reason, b));
        }

        List<string> cols = [];
        var m = "Diese Zeile ist fehlerfrei.";
        if (sef.Variables?.GetList("ErrorColumns") is { Count: > 0 } tmp) {
            var sb = new StringBuilder();
            foreach (var thiss in tmp) {
                cols.AddIfNotExists(thiss);
                var sep = thiss.IndexOf('|');
                if (sep > 0 && Table?.Column.GetByKey(thiss.AsSpan(0, sep)) is { IsDisposed: false } thisc) {
                    sb.Append("<b>").Append(thisc.ReadableText()).Append(":</b> ");
                    sb.Append(thiss.AsSpan(sep + 1)).Append("<br><hr><br>");
                }
            }
            m = sb.ToString();
        }

        if (Table?.Column.SysCorrect is { IsDisposed: false } sc) {
            if (cols.Count == 0 != CellGetBoolean(sc)) {
                if (string.IsNullOrEmpty(Table.IsValueEditable(ChunkValue))) {
                    CellSet(sc, cols.Count == 0, "Fehlerprüfung");
                }
            }
        }

        var result = CacheResult(new RowPrepareFormulaEventArgs(this, cols, sef, m, b));
        OnRowChecked(result);
        return result;
    }

 
    /// <summary>
    /// Sortierschlüssel über die angegebenen Spalten. Echte und virtuelle
    /// Spalten liefern ihren Zellwert einheitlich über CellGetString.
    /// </summary>
    public string CompareKey(IEnumerable<ColumnViewItem>? columns) {
        if (columns is null or IReadOnlyCollection<ColumnViewItem> { Count: 0 }) { return $"{SecondSortChar}{KeyName}"; }
        if (columns is IReadOnlyList<ColumnViewItem> { Count: 1 } order) {
            var column = order[0];
            return $"{column.CellGetString(this, false).CompareKey(column.SortType)}{FirstSortChar}{SecondSortChar}{KeyName}";
        }

        var key = new StringBuilder();
        foreach (var thisColumn in columns) {
            key.Append(thisColumn.CellGetString(this, false).CompareKey(thisColumn.SortType)).Append(FirstSortChar);
        }

        return key.Append(SecondSortChar).Append(KeyName).ToString();
    }


    /// <summary>
    /// Übernimmt gespeicherte Zellwerte, ohne verknüpfte Tabellen zu verändern. Leere Quellzellen ersetzen keine gefüllten Werte.
    /// </summary>
    public string Update(IFragmentStoreable source, string comment) {
        if (IsDisposed || Table is not { IsDisposed: false } tb) { return "Zeile/Tabelle ungültig"; }
        if (source is not RowItem sourceRow) { return "Quelltyp ungültig"; }
        if (sourceRow.IsDisposed || sourceRow.Table is not { IsDisposed: false } qt) { return "Quellzeile ungültig"; }
        if (ReferenceEquals(this, sourceRow)) { return string.Empty; }
        foreach (var sourceColumn in qt.Column) {
            if (sourceColumn is not { IsDisposed: false }) { return "Quellspalte ungültig"; }
            var quellWert = sourceRow.CellGetStringCore(sourceColumn);
            if (quellWert.Length == 0) { continue; }
            if (tb.Column[sourceColumn.KeyName] is not { IsDisposed: false } targetColumn) { return "Zielspalte fehlt: " + sourceColumn.KeyName; }

            // Konflikte an den Aufrufer melden, damit keine unvollständige Kopie gespeichert wird.
            if (CellSetInMemory(targetColumn, quellWert, comment, ChangeFlags.None) is { Length: > 0 } error) { return error; }
        }

        return string.Empty;
    }

    public void Dispose() {
        // Do not change this code. Put cleanup code in 'Dispose(bool disposing)' method
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Liefert die erste Spalte, deren Zellwert vom gesicherten Startwert abweicht (null = keine Änderung).
    /// </summary>
    public ColumnItem? FirstChangedCell(Dictionary<ColumnItem, string> startValues) {
        if (IsDisposed || Table is not { IsDisposed: false }) { return null; }

        foreach (var (column, startValue) in startValues) {
            if (column.IsDisposed || column.Table != Table || CellGetStringCore(column) != startValue) { return column; }
        }

        return null;
    }

    public string GetQuickInfo() {
        if (IsDisposed || Table is not { IsDisposed: false }) { return string.Empty; }
        return ReplaceVariables(Table.RowQuickInfo, false, null);
    }

    public void InvalidateCheckData() {
        RowCollection.FailedRows.TryRemove(this, out _);
        InvalidateFormula();
    }

    private void InvalidateFormula() {
        Interlocked.Increment(ref _version);
        Volatile.Write(ref _lastCheckedEventArgs, null);
    }

    /// <summary>
    /// Zentrale Invalidierung des Zeilenstatus. Mit ChangeFlags.LogUndo läuft der Schreibzugriff durch die
    /// Änderungs-Pipeline, ansonsten wird nur im Speicher gesetzt (Automatik während laufender Zelländerungen).
    /// SysRowChanger und SysRowChangeDate werden als Paar mit dem übergebenen Benutzer und dem Zeitstempel gesetzt.
    /// Schlüsselspalten und zeilenweite Invalidierung erzwingen die Neuinitialisierung (leerer Status),
    /// Änderungen in Skript-Spalten nur die Neuberechnung. Meldungen erscheinen nur bei LogUndo.
    /// </summary>
    /// <param name="sourceColumn">Spalte, die die Invalidierung auslöst; null bei zeilenweiter Invalidierung.</param>
    /// <param name="comment">Grund der Invalidierung für Log/Meldungen.</param>
    /// <param name="datetimeutc">Zeitstempel für die Änderungs-Spalte.</param>
    /// <param name="user">Benutzer, der als Änderer gestempelt wird; bei Nachladungen der Original-Autor.</param>
    /// <param name="changeFlags">LogUndo = geloggt über die Änderungs-Pipeline, ansonsten nur im Speicher.</param>
    public void InvalidateRowState(ColumnItem? sourceColumn, string comment, DateTime datetimeutc, string user, ChangeFlags changeFlags) {
        if (IsDisposed || Table is not { IsDisposed: false } tb) { return; }

        if (tb.Column.SysRowState is not { IsDisposed: false } srs) { return; }
        if (tb.Column.SysRowChangeDate is not { IsDisposed: false } scd) { return; }

        // Die Status-Spalte selbst löst keine eigene Invalidierung aus
        if (sourceColumn == srs) { return; }

        // Nur Änderungen in gespeicherten Skriptspalten erfordern eine Neuberechnung der Zeile:
        // Spalten ohne Skript können keine anderen Spalten beeinflussen, weil sie nicht im Skript vorkommen.
        // Nicht gespeicherte Spalten dürfen das Skript ebenfalls nicht beeinflussen, weil sie
        // benutzerdefiniert immer anders sein können — das wäre inkonsistent.
        if (sourceColumn is { SaveContent: false } or { ScriptType: ScriptType.Nicht_vorhanden }) { return; }

        if (tb.HasValueChangedScript || tb.EventScript.HasPrepareFormulaScript) {
            InvalidateCheckData();
            RowCollection.WaitDelay = 0;
        }

        // Frisch erstellte, bereits invalidierte Zeile nicht erneut stempeln
        var currentState = CellGetStringCore(srs);
        if (string.IsNullOrEmpty(currentState)) {
            if (changeFlags.HasFlag(ChangeFlags.LogUndo) && tb.DropMessages) { Develop.Message(ErrorType.Info, this, ImageCode.Zeile, $"Zeile {CellFirstString()} ist bereits invalidiert"); }
            return;
        }

        // Neuinitialisierung (leerer Status) oder nur Neuberechnung (Status unter die Skript-Version setzen)
        var newState = sourceColumn is null or { IsKeyColumn: true } ? string.Empty : InvalidatedStateValue;

        // Eine bereits komplett invalidierte Zeile nicht auf "nur Neuberechnung" herunterstufen
        if (newState == currentState) {
            if (changeFlags.HasFlag(ChangeFlags.LogUndo) && tb.DropMessages) { Develop.Message(ErrorType.Info, this, ImageCode.Zeile, $"Zeile {CellFirstString()} ist bereits invalidiert"); }
            return;
        }

        if (changeFlags.HasFlag(ChangeFlags.LogUndo)) {
            var writeReason = ChangeFlags.UserCommand | ChangeFlags.IgnoreSystemColumns;
            if (tb.Column.SysRowChanger is { IsDisposed: false } src && src != sourceColumn) { CellSet(src, user, comment, writeReason); }
            CellSet(srs, newState, comment, writeReason);
            CellSet(scd, datetimeutc, comment, writeReason);
        } else {
            if (tb.Column.SysRowChanger is { IsDisposed: false } src && src != sourceColumn) { CellSetInMemory(src, user, string.Empty, ChangeFlags.None); }
            CellSetInMemory(srs, newState, string.Empty, ChangeFlags.None);
            CellSetInMemory(scd, datetimeutc.ToString5(), string.Empty, ChangeFlags.None);
        }

        // Erst stempeln, dann einreihen — der Manager prüft den Status über NeedsRowUpdate()
        RowCollection.InvalidatedRowsManager.AddInvalidatedRow(this);

        if (changeFlags.HasFlag(ChangeFlags.LogUndo) && tb.DropMessages) { Develop.Message(ErrorType.Info, this, ImageCode.Zeile, $"Zeile {CellFirstString()} invalidiert"); }
    }

    string IEditable.IsNowEditable() {
        if (IsDisposed) { return "Zeile verworfen"; }
        if (Table is not { IsDisposed: false } tb) { return "Tabelle verworfen"; }
        return tb.IsValueEditable(ChunkValue);
    }

    public bool IsNullOrEmpty() => IsDisposed || Table is not { IsDisposed: false } tb ||
                                           tb.Column.All(thisColumnItem => thisColumnItem is not null && string.IsNullOrEmpty(CellGetStringCore(thisColumnItem)));

    public string LastFailedReason() {
        if (IsDisposed || !RowCollection.TryGetFailedReason(this, out var txt)) { return string.Empty; }

        return txt;
    }

    public (ColumnItem? column, RowItem? row, string info, bool canrepair) LinkedCellData(ColumnItem? inputColumn, bool repairallowed, bool addRowIfNotExists, bool trustProcessedFile) {
        if (inputColumn?.Table is not { IsDisposed: false } tb) { return (null, null, "Eigene Tabelle verworfen.", false); }
        if (inputColumn.RelationType != RelationType.CellValues) { return (null, null, "Spalte ist nicht verlinkt.", false); }
        if (inputColumn.Value_for_Chunk != ChunkType.None) { return (null, null, "Verlinkte Spalte darf keine ChunkValue-Spalte sein.", false); }
        if (inputColumn.LinkedTable is not { IsDisposed: false } linkedTable) { return (null, null, "Verknüpfte Tabelle verworfen.", false); }
        if (IsDisposed || Table != tb) { return (null, null, "Keine passende Zeile für die verknüpfte Spalte.", false); }

        if (linkedTable.Column[inputColumn.ColumnKeyOfLinkedTable] is not { IsDisposed: false } targetColumn) { return (null, null, "Die Spalte ist in der Zieltabelle nicht vorhanden.", false); }
        if (targetColumn.Value_for_Chunk != ChunkType.None) { return (null, null, "Verlinkungen auf Chunk-Spalten nicht möglich.", false); }

        if (inputColumn.ErrorReason() is { Length: > 0 } inputError) { return (null, null, inputError, false); }
        if (targetColumn.ErrorReason() is { Length: > 0 } targetError) { return (targetColumn, null, targetError, false); }

        var result = CellCollection.GetFilterFromLinkedCellData(linkedTable, inputColumn, this, null);
        using var fc = result.Value as FilterCollection;
        if (result.IsFailed || fc is null) { return (targetColumn, null, result.FailedReason, false); }
        if (fc is not { Count: not 0 }) { return (targetColumn, null, "Filter konnten nicht generiert werden", false); }

        if (!repairallowed && !linkedTable.ChunkIsLoaded(fc.ChunkVal)) {
            return (targetColumn, null, "Chunk nicht geladen", true);
        }

        RowItem? targetRow = null;
        var load = fc.EnsureRowsCalculated(trustProcessedFile, out var rows);
        if (load.IsFailed) { return (targetColumn, null, load.FailedReason, false); }
        switch (rows.Count) {
            case > 1:
                return (targetColumn, null, "Suchergebnis liefert mehrere Ergebnisse.", false);

            case 1:
                targetRow = rows[0];
                break;

            default: {
                    if (addRowIfNotExists) {
                        if (!linkedTable.HasCompleteData || linkedTable.IsDataReloading || linkedTable.ReadOnly || linkedTable.IsFreezed) {
                            return (targetColumn, null, "Stand der verknüpften Tabelle ist nicht gesichert.", false);
                        }
                        var r = linkedTable.Row.Add([.. fc], $"LinkedCell der Spalte '{inputColumn.KeyName}' aus '{tb.KeyName}'");
                        if (r.Value is not RowItem newrow) { return (targetColumn, null, r.FailedReason, r.IsRetryable); }
                        targetRow = newrow;
                    }
                    break;
                }
        }

        // Nur ein vollständig geladener Stand darf den lokalen Wert ersetzen oder leeren.
        if (linkedTable.IsDisposed || targetColumn.IsDisposed || targetRow is { IsDisposed: true } ||
            linkedTable.IsDataReloading || linkedTable.IsFreezed || (linkedTable.ReadOnly && targetRow is null) ||
            (repairallowed && !linkedTable.HasCompleteData)) {
            return (targetColumn, null, "Stand der verknüpften Tabelle ist nicht gesichert.", false);
        }
        if (repairallowed && (targetRow is not null || linkedTable.ChunkIsLoaded(fc.ChunkVal))) {
            var oldvalue = CellGetStringCore(inputColumn);
            var newvalue = targetRow?.CellGetString(targetColumn) ?? string.Empty;

            if (oldvalue != newvalue) {
                if (IsCellEditable(inputColumn, this, ChunkValue, true) is { Length: > 0 } f) { return (targetColumn, targetRow, f, false); }

                // Nur den lokalen Wert aktualisieren.
                var comment = targetRow is null ? "Ziel-Zeile nicht mehr vorhanden" : "Automatische Reparatur";
                if (CellSetDirect(inputColumn, newvalue, comment, ChangeFlags.UserCommand, UserName, DateTime.UtcNow, oldvalue) is { Length: > 0 } fehler) { return (targetColumn, targetRow, fehler, false); }
            }
        }

        if (targetRow is not null) { targetColumn.AddSystemInfo("Links to me", tb, inputColumn.KeyName); }

        return (targetColumn, targetRow, string.Empty, true);
    }

    public bool MatchesTo(FilterItem fi) {
        if (IsDisposed || Table is not { IsDisposed: false } tb) { return false; }

        if (fi.Table != tb) { return false; }

        if (fi.FilterType == FilterType.AlwaysFalse) { return false; }

        if (!fi.IsOk()) { return false; }

        if (fi.FilterType == FilterType.RowKey) {
            if (fi.SearchValue.Count != 1) { return false; }
            return KeyName == fi.SearchValue[0];
        }

        var column = fi.Column;
        return MatchesTo(column, fi.FilterType, FilterItem.ResolveVariables(fi.SearchValue, column is null), null);
    }

    public bool MatchesTo(params FilterItem[]? filter) {
        if (IsDisposed || Table is not { IsDisposed: false } tb) { return false; }

        if (filter is not { Length: not 0 }) { return Table.Column.ChunkValueColumn is null || tb.PowerEdit; }

        if (Table.Column.ChunkValueColumn is { IsDisposed: false } cvc && !Table.PowerEdit) {
            var found = false;
            foreach (var thisF in filter) {
                if (thisF.Column == cvc) { found = true; break; }
            }
            if (!found) { return false; }
        }

        if (filter.Length == 1) { return MatchesTo(filter[0]); }

        // Sequenziell mit Early-Exit: Sobald ein Filter nicht passt, sofort raus.
        // Schneller als Parallel.ForEach, da Filter-Anzahl klein ist und
        // die äußere Schleife (pro Zeile) bereits parallelisiert.
        foreach (var thisFilter in filter) {
            if (!MatchesTo(thisFilter)) { return false; }
        }

        return true;
    }

    /// <summary>
    /// Gibt true zurück, wenn eine Zeile initialisiert werden muss.
    /// Achtung: KURZE ValueChanged Skripte werden wie ein Update behandelt
    /// </summary>
    /// <returns></returns>
    public bool NeedsRowInitialization() {
        if (IsDisposed || Table is not { IsDisposed: false } tb) { return false; }

        if (!tb.ChangedScriptMayAffectUser) { return NeedsRowUpdate(); }

        if (!tb.HasValueChangedScript) { return false; }

        return IsNewRow();
    }

    /// <summary>
    /// True, solange die Zeile noch nie initialisiert wurde (SysRowState leer oder 0).
    /// </summary>
    private bool IsNewRow() {
        if (Table is not { IsDisposed: false } tb) { return false; }

        if (tb.Column.SysRowState is not { IsDisposed: false } srs) { return false; }

        return CellGetStringCore(srs) is "" or "0";
    }

    /// <summary>
    /// Gibt true zurück, wenn eine Zeile aktualisiert oder initialisiert werden muss.
    /// </summary>
    /// <returns></returns>
    public bool NeedsRowUpdate() {
        if (IsDisposed || Table is not { IsDisposed: false } tb) { return false; }

        if (!tb.HasValueChangedScript && !tb.EventScript.HasPrepareFormulaScript) { return false; }

        if (tb.Column.SysRowState is not { IsDisposed: false } srs) { return false; }

        // Leer oder ohne gültigen Zeitstempel: noch nie berechnet, sofort aktualisieren
        if (CellGetStringCore(srs) is not { Length: > 0 } dts || !DateTimeTryParse(dts, out var dt)) { return true; }

        return dt < tb.EventScript.EventScriptVersion;
    }

    /// <summary>
    /// Liefert einen lesbaren Text für die Zeile. Versucht die Quellen in dieser Reihenfolge:
    /// 1. ZeilenInfo (RowQuickInfo)
    /// 2. Größte Unique-Definition
    /// 3. CellFirstString (Fallback)
    /// </summary>
    public string ReadableText() {
        if (IsDisposed || Table is not { IsDisposed: false } tb) { return string.Empty; }

        // 1. ZeilenInfo
        if (tb.RowQuickInfo is { Length: > 0 } && GetQuickInfo() is { Length: > 0 } qi) { return qi; }

        // 2. Größte Unique-Definition
        if (tb.UniqueValues is { Count: > 0 }) {
            IReadOnlyList<ColumnItem>? cols = null;
            foreach (var definition in tb.UniqueValues) {
                if (!definition.IsDisposed && definition.KeyColumns is { Count: > 0 } keys && keys.Count > (cols?.Count ?? 0)) {
                    cols = keys;
                }
            }

            if (cols is not null) {
                var txt = ColumnCollection.ValuesKey(this, cols, ' ').TrimEnd(' ');
                if (txt.Length > 0) { return txt; }
            }
        }

        // 3. CellFirstString
        return CellFirstString();
    }

    /// <summary>
    /// Repariert alle LinkedCells der Zeile.
    /// </summary>
    /// <returns>Empty, wenn alles in Ordung ist. Ansonten ein Grund.</returns>
    public string RepairAllLinks(bool trustProcessedFile) {
        if (IsDisposed || Table is not { IsDisposed: false } tb) { return "Tabelle verworfen"; }

        foreach (var thisColumn in tb.Column) {
            if (thisColumn.RelationType == RelationType.CellValues) {
                // Unvollständige Reparaturen nicht als erfolgreich geprüfte Zeile markieren.
                var (_, _, info, _) = LinkedCellData(thisColumn, true, false, trustProcessedFile);
                if (info.Length > 0) { return info; }
            }
        }
        return string.Empty;
    }

    /// <summary>
    /// Ersetzt ~Name~ durch den Skriptwert oder den unveränderten Inhalt einer unverknüpften Spalte.
    /// </summary>
    public string ReplaceVariables(string txt, bool removeLineBreaks, VariableCollection? varcol) {
        if (IsDisposed || Table is not { IsDisposed: false } tb) { return txt; }

        StringBuilder? erg = null;
        var last = 0;
        var start = txt.IndexOf('~');
        while (start >= 0) {
            var end = txt.IndexOf('~', start + 1);
            if (end < 0) { break; }

            // Variablen haben Vorrang. Eingesetzte Werte sind keine weiteren Platzhalter.
            var name = txt.AsSpan(start + 1, end - start - 1);
            var replacewith = varcol?.GetByKey(name)?.ValueForCell;
            if (replacewith is null && tb.Column.GetByKey(name) is { RelationType: not RelationType.CellValues } column) {
                replacewith = CellGetString(column);
            }

            if (replacewith is null) {
                start = end;
                continue;
            }

            if (removeLineBreaks && replacewith.Contains('\r')) {
                replacewith = replacewith.Replace("\r\n", " ").Replace('\r', ' ');
            }
            if (start == 0 && end == txt.Length - 1) { return replacewith; }

            erg ??= new StringBuilder(txt.Length);
            erg.Append(txt.AsSpan(last, start - last)).Append(replacewith);
            last = end + 1;
            start = txt.IndexOf('~', last);
        }
        return erg is null ? txt : erg.Append(txt.AsSpan(last)).ToString();
    }

    /// <summary>
    /// Erstellt einen eindeutigen String-Stempel für die aktuelle Zeile durch Verkettung aller relevanten Spaltenwerte.
    /// Ignoriert dabei System-Spalten und Spalten mit ungültigen ScriptTypes.
    /// </summary>
    /// <returns>
    /// Ein String mit allen Spaltenwerten, oder ein leerer String wenn die Zeile oder Tabelle disposed ist.
    /// </returns>
    public string RowStamp() {
        if (IsDisposed || Table is not { IsDisposed: false } tb) { return string.Empty; }
        return ColumnCollection.ValuesKey(this, tb.Column.Where(column => column is { IsDisposed: false }
            && column.ScriptType is not (ScriptType.Nicht_vorhanden or ScriptType.undefiniert)
            && column != tb.Column.SysRowState), KeySeparator);
    }

    public QuickImage? SymbolForReadableText() => QuickImage.Get(ImageCode.Zeile, 16);

    public ScriptEndedFeedback UpdateRow(bool extendedAllowed, string reason) {
        if (IsDisposed || Table is not { IsDisposed: false } tb) { return new ScriptEndedFeedback("Tabelle verworfen", false, false, "Allgemein"); }

        if (!tb.CanDoValueChangedScript(true)) { return new ScriptEndedFeedback("Skripte fehlerhaft!", false, true, "Allgemein"); }

        WaitScriptsDone();

        if (tb.Column.SysRowState is not { IsDisposed: false } srs) {
            return new ScriptEndedFeedback([], RepairAllLinks(false));
        }

        var mustBeExtended = NeedsRowInitialization();

        if (!extendedAllowed && mustBeExtended) { return new ScriptEndedFeedback("Interner Fehler", false, false, "Allgemein"); }

        try {
            if (tb.DropMessages) { Develop.Message(ErrorType.Info, this, ImageCode.Zeile, $"Aktualisiere Zeile: {CellFirstString()} der Tabelle {tb.Caption} ({reason})"); }

            if (extendedAllowed) {
                // Immer entfernen, um endlos Berechungen zu verhindern
                RowCollection.InvalidatedRowsManager.MarkAsProcessed(this);
            }
            var ok = tb.ExecuteScript(ScriptEventTypes.value_changed, string.Empty, true, this, null, true, mustBeExtended, 2);

            if (ok.Failed) { return ok; }

            var reas = RepairAllLinks(false);

            if (!string.IsNullOrEmpty(reas)) {
                return new ScriptEndedFeedback([], reas);
            }

            // Wie InvalidateRowState: Der Status-Refresh ist kein Inhaltswechsel und darf
            // Änderer/Änder-Datum nicht überschreiben; geloggt wird er trotzdem.
            if (CellSet(srs, DateTime.UtcNow, "Erfolgreiche Datenüberprüfung", ChangeFlags.UserCommand | ChangeFlags.IgnoreSystemColumns) is { Length: > 0 } error) {
                return new ScriptEndedFeedback([], error);
            }

            InvalidateCheckData();

            // Nach der Datenüberprüfung das Formular vorbereiten, um die Fehlerfreiheit der Zeile zu bestimmen
            if (tb.EventScript.HasPrepareFormulaScript) { CheckRow(); }

            RowCollection.AddBackgroundWorker(this);
            tb.OnInvalidateView();
            return ok;
        } catch {
            return new ScriptEndedFeedback("Interner Fehler", false, true, "Allgemein");
        }
    }

    /// <summary>
    /// Schreibt eine Skript-Variable zurück in die Zelle.
    /// Meldet konkurrierende Änderungen und Schreibfehler.
    /// </summary>
    public string VariableToCell(ColumnItem? column, VariableCollection vars, string scriptname, Dictionary<ColumnItem, string> startValues, ref (string? Chunk, DateTime Until) prepared) {
        if (IsDisposed || Table is not { IsDisposed: false } tb) { return "Zeile oder Tabelle verworfen."; }
        if (column is null || column.ScriptType is ScriptType.Nicht_vorhanden or ScriptType.undefiniert || !column.CanBeChangedByRules()) { return string.Empty; }

        // Bei ListElement-Spalten zeigt varname auf die Liste (z. B. Spalte Test5 → Liste Test, Position 5)
        var varname = column.KeyName;
        var elementNr = 0;
        if (column.ScriptType is ScriptType.ListElement && !ColumnItem.TrySplitListElementName(column.KeyName, out varname, out elementNr)) { return string.Empty; }

        if (vars.GetByKey(varname) is not { ReadOnly: false, ValueAssigned: true } columnVar) { return string.Empty; }

        string value;
        if (column.ScriptType is ScriptType.ListElement) {
            if (columnVar is not ListOfStringsScriptVariable list) { return string.Empty; }
            value = list.ValueList.Count > elementNr ? list.ValueList[elementNr] : string.Empty;
        } else {
            value = columnVar.ValueForCell;
        }

        // Die Anzeige eines Skriptwerts kann vom gespeicherten Text abweichen.
        var current = CellGetStringCore(column);
        if (startValues.TryGetValue(column, out var startValue) && current != startValue) { return "Zeile wurde während des Skriptes verändert."; }
        if (current == value) { return string.Empty; }
        if (tb.IsGenericEditable(false) is { Length: > 0 } error) { return error; }

        var chunk = ChunkValue;
        if (column.SaveContent && tb.IsChunked && (chunk != prepared.Chunk || DateTime.UtcNow >= prepared.Until)) {
            var until = DateTime.UtcNow.AddSeconds(SaveableFile.EditLockSeconds);
            if (tb.PrepareEdit(chunk) is { Length: > 0 } reason) { return reason; }
            if (IsDisposed || chunk != ChunkValue || FirstChangedCell(startValues) is not null) { return "Zeile wurde während des Skriptes verändert."; }
            prepared = (chunk, until);
        }
        if (column.IsDisposed || column.Table != tb || !column.CanBeChangedByRules()) { return "Spalte wurde während des Skriptes verändert."; }
        return CellSet(column, value, $"Skript '{scriptname}'", ChangeFlags.UserCommand, UserName, DateTime.UtcNow, current);
    }

    internal static bool CompareValues(string istValue, string filterValue, FilterType typ) {
        var comparisonType = typ.HasFlag(FilterType.GroßKleinEgal) ? StringComparison.OrdinalIgnoreCase
                                                                   : StringComparison.Ordinal;

        // Steuer-Flags sind für den eigentlichen Vergleich bedeutungslos; das Strippen
        // hier macht den Vergleich robust, auch wenn der Aufrufer sie noch enthält.
        typ &= ~(FilterType.GroßKleinEgal | FilterType.UND | FilterType.ODER | FilterType.MultiRowIgnorieren);

        switch (typ) {
            case FilterType.Istgleich:
                return string.Equals(istValue, filterValue, comparisonType);

            case (FilterType)2: // Ungleich
                return !string.Equals(istValue, filterValue, comparisonType);

            case FilterType.Instr:
                return istValue.Contains(filterValue, comparisonType);

            case FilterType.Between:
            case FilterType.GrößerAls:
            case FilterType.KleinerAls:
                return PrepareComparison(typ, filterValue)(istValue);

            case FilterType.BeginntMit:
                return istValue.StartsWith(filterValue, comparisonType);

            case FilterType.AlwaysFalse:
                return false;

            default:
                Develop.DebugPrint(typ);
                return false;
        }
    }

    /// <summary>
    /// True, wenn der Text als Zahl, Uhrzeit oder Datum interpretiert werden kann — also als Vergleichswert taugt.
    /// </summary>
    internal static bool IstVergleichbarerWert(string value) => ParseComparable(value) != default;

    /// <summary>
    /// Bereitet die Vergleichsgrenzen für alle Zeilen desselben Filters vor.
    /// </summary>
    internal static Predicate<string> PrepareComparison(FilterType typ, string value) {
        Vergleichswert grenze;
        Vergleichswert obergrenze = default;
        if (typ == FilterType.Between) {
            var rangeParts = value.Split('|', StringSplitOptions.RemoveEmptyEntries);
            grenze = rangeParts.Length == 2 ? ParseComparable(rangeParts[0]) : default;
            if (rangeParts.Length == 2) { obergrenze = ParseComparable(rangeParts[1]); }
        } else {
            grenze = ParseComparable(value);
        }

        if (grenze.Zahl is { } zahl && (typ != FilterType.Between || obergrenze.Zahl.HasValue)) {
            var max = obergrenze.Zahl.GetValueOrDefault();

            bool MatchesNumber(string text) {
                if (!DoubleTryParse(text, out var number)) { return false; }
                var vergleich = number.CompareTo(zahl);
                if (typ == FilterType.Between) { return vergleich >= 0 && number.CompareTo(max) <= 0; }
                return typ == FilterType.GrößerAls ? vergleich > 0 : vergleich < 0;
            }

            return MatchesNumber;
        }

        bool Matches(string text) {
            var ist = ParseComparable(text);
            if (CompareComparable(ist, grenze) is not { } vergleich) { return false; }
            if (typ == FilterType.Between) { return vergleich >= 0 && CompareComparable(ist, obergrenze) <= 0; }
            return typ == FilterType.GrößerAls ? vergleich > 0 : vergleich < 0;
        }

        return Matches;
    }

    private static Vergleichswert ParseComparable(string value) {
        if (TryParseTimeOfDay(value, out var time)) { return (null, time, null); }
        if (DoubleTryParse(value, out var number)) { return (number, null, null); }
        if (DateTimeTryParse(value, out var date)) { return (null, null, date); }
        return default;
    }

    /// <summary>
    /// Bei einer Uhrzeit als Grenze zählt nur die Tageszeit des Datums.
    /// </summary>
    private static int? CompareComparable(in Vergleichswert istValue, in Vergleichswert filterValue) {
        if (filterValue.Uhrzeit is { } time) { return (istValue.Uhrzeit ?? istValue.Datum?.TimeOfDay)?.CompareTo(time); }
        if (filterValue.Zahl is { } number) { return istValue.Zahl?.CompareTo(number); }
        if (filterValue.Datum is { } date) { return istValue.Datum?.CompareTo(date); }
        return null;
    }

    /// <summary>
    /// Erkennt reine Uhrzeit-Angaben wie 8:15, 14:05:30 oder 9:00 Uhr.
    /// </summary>
    private static bool TryParseTimeOfDay(string value, out TimeSpan result) {
        result = default;
        if (value is not { Length: > 0 } || !value.Contains(':')) { return false; }

        var text = value.TrimEnd(" Uhr").AsSpan().Trim();
        if (text.Contains('\0')) { return false; }
        Span<Range> teile = stackalloc Range[4];
        var count = text.Split(teile, ':');
        if (count is not (2 or 3)) { return false; }

        // Stunden und Sekunden mit ein bis zwei Ziffern, Minuten mit genau zwei.
        var sekunde = 0;
        if (text[teile[0]].Length is not (1 or 2) || text[teile[1]].Length != 2 ||
            !int.TryParse(text[teile[0]], NumberStyles.None, CultureInfo.InvariantCulture, out var stunde) ||
            !int.TryParse(text[teile[1]], NumberStyles.None, CultureInfo.InvariantCulture, out var minute)) { return false; }
        if (count == 3 && (text[teile[2]].Length is not (1 or 2) ||
            !int.TryParse(text[teile[2]], NumberStyles.None, CultureInfo.InvariantCulture, out sekunde))) { return false; }
        if (stunde > 23 || minute > 59 || sekunde > 59) { return false; }

        result = new TimeSpan(0, stunde, minute, sekunde);
        return true;
    }

    internal string CellSet(ColumnItem column, DateTime value, string comment, ChangeFlags reason) => CellSet(column, value.ToString5(), comment, reason);

    /// <summary>
    /// Setzt den Zellwert; mit ChangeFlags.None bleibt der Schreibzugriff ohne Journal
    /// und ohne Events (Bulk-Kontexte).
    /// </summary>
    public string CellSet(ColumnItem? column, string value, string comment, ChangeFlags reason) => CellSet(column, value, comment, reason, UserName, DateTime.UtcNow);

    /// <summary>
    /// Setzt den Zellwert dauerhaft (Speicher + Fragment-Journal) und pflegt die Systemspalten
    /// mit dem übergebenen Benutzer und Zeitstempel. IgnoreSystemColumns hält die Pflege fern.
    /// </summary>
    public string CellSet(ColumnItem? column, string value, string comment, ChangeFlags reason, string user, DateTime datetimeutc) {
        if (column is not { IsDisposed: false } || column.Table != Table) { return "Spalte ungültig!"; }

        return CellSet(column, value, comment, reason, user, datetimeutc, CellGetStringCore(column));
    }

    /// <summary>
    /// Schreibt nur, wenn der angezeigte Ausgangswert noch aktuell ist.
    /// </summary>
    public string CellSet(ColumnItem column, string value, string comment, ChangeFlags reason, string user, DateTime datetimeutc, string oldValue) {
        if (IsDisposed) { return "Zeile verworfen"; }
        if (Table is not { IsDisposed: false } tb) { return "Tabelle ungültig!"; }

        if (tb.IsFreezed) { return "Tabelle eingefroren!"; }
        if (tb.ReadOnly && reason.HasFlag(ChangeFlags.UserCommand)) { return "Die Datei ist schreibgeschützt."; }

        if (column is not { IsDisposed: false }) { return "Spalte ungültig!"; }

        if (tb != Table || tb != column.Table) { return "Tabelle ungültig!"; }

        if (column.RelationType == RelationType.CellValues) {
            if (oldValue != CellGetStringCore(column)) { return "Die Zelle wurde während der Bearbeitung geändert."; }
            var (lcolumn, lrow, info, _) = LinkedCellData(column, true, !string.IsNullOrEmpty(value), false);
            if (info.Length > 0) { return info; }

            // Fehlt die Zielzelle, ist ein Leerschreiben erfolgreich (Zustand erreicht), ein Wert-Schreiben ein stiller Verlust.
            if (lcolumn is not { IsDisposed: false } || lrow is not { IsDisposed: false }) {
                if (string.IsNullOrEmpty(value)) { return string.Empty; }

                return "Verknüpfte Zelle nicht erreichbar: " + column.KeyName;
            }

            var previous = lrow.CellGetStringCore(lcolumn);
            if (reason.HasFlag(ChangeFlags.UserCommand)) {
                if (lrow.Table is not { IsDisposed: false } linkedTable) { return "Verknüpfte Tabelle verworfen."; }
                var chunk = lrow.ChunkValue;
                if (linkedTable.PrepareEdit(chunk) is { Length: > 0 } error) { return error; }
                if (lrow.IsDisposed || lcolumn.IsDisposed || chunk != lrow.ChunkValue || previous != lrow.CellGetStringCore(lcolumn) ||
                    previous != CellGetStringCore(column) || (oldValue != previous && previous != value)) {
                    return "Die verknüpfte Zelle wurde während der Bearbeitung geändert.";
                }
            }

            var linkComment = "Verlinkung der Tabelle " + tb.Caption + " (" + comment + ")";
            var result = lrow.CellSet(lcolumn, value, linkComment, reason, user, datetimeutc, previous);
            if (result.Length > 0) { return result; }
            if (lrow.IsDisposed || lcolumn.IsDisposed) { return "Die verknüpfte Zelle wurde verworfen."; }

            // Den tatsächlich gespeicherten Wert der Zielspalte ins Formular übernehmen.
            return CellSetDirect(column, lrow.CellGetStringCore(lcolumn), comment, reason, user, datetimeutc, previous);
        }

        value = column.AutoCorrect(value, true);
        if (reason.HasFlag(ChangeFlags.UserCommand) && column.SaveContent && tb.IsChunked && value != oldValue) {
            if (oldValue != CellGetStringCore(column)) { return "Die Zelle wurde während der Bearbeitung geändert."; }

            // Ein Wechsel benötigt Schreibrechte für den bisherigen und den neuen Chunk.
            var chunk = ChunkValue;
            if (tb.PrepareEdit(chunk) is { Length: > 0 } sourceError) { return sourceError; }
            if (column == tb.Column.ChunkValueColumn && IHasChunkValueExtension.ChunkId(value) != IHasChunkValueExtension.ChunkId(chunk) &&
                tb.PrepareEdit(value) is { Length: > 0 } targetError) { return targetError; }

            if (IsDisposed || Table != tb || tb.Row.GetByKey(KeyName) != this || chunk != ChunkValue) {
                return "Die Zeile wurde während der Bearbeitung geändert.";
            }
        }

        return CellSetDirect(column, value, comment, reason, user, datetimeutc, oldValue);
    }

    /// <summary>
    /// Speichert einen bereits korrigierten Wert, pflegt Systemspalten und meldet die Änderung.
    /// </summary>
    internal string CellSetDirect(ColumnItem column, string value, string comment, ChangeFlags reason, string user, DateTime datetimeutc, string oldValue) {
        if (Table is not { IsDisposed: false } tb) { return "Tabelle ungültig!"; }

        // Fremde Daten werden gerade eingespielt: Ein Schreibzugriff in diesem
        // Fenster würde still unterschlagen (kein MarkChanged, kein Journal-Satz)
        // und beim Neuladen verloren gehen. Kurz abwarten; läuft das Einspielen
        // weiter, sichtbar verweigern — der Aufrufer kann wiederholen.
        if (reason.HasFlag(ChangeFlags.UserCommand) && tb.IsDataReloading) {
            for (var warte = 0; warte < 25 && tb.IsDataReloading; warte++) { Thread.Sleep(20); }

            if (tb.IsDataReloading) { return "Tabelle spielt gerade fremde Daten ein — Schreibzugriff abgelehnt."; }
        }

        if (value == oldValue && value == CellGetStringCore(column)) { return string.Empty; }

        // Eindeutigkeit und Eintrag gehören zusammen. Währenddessen keine fremden Daten einspielen.
        lock (tb.EventSuppressor) {
            if (IsDisposed || column.IsDisposed || Table != tb || column.Table != tb || tb.IsDisposed) { return "Tabelle ungültig"; }
            if (tb.IsFreezed || (tb.ReadOnly && reason.HasFlag(ChangeFlags.UserCommand))) { return "Tabelle ist schreibgeschützt."; }
            if (oldValue != CellGetStringCore(column)) { return "Die Zelle wurde während der Bearbeitung geändert."; }
            if (CheckUniqueValueConstraint(column, value) is { Length: > 0 } uniqueError) { return uniqueError; }
            if (reason.HasFlag(ChangeFlags.UserCommand) && !tb.Row.Contains(this)) { return "Zeile wurde während der Bearbeitung entfernt."; }

            column.UcaseNamesSortedByLength = null;
            if (CellSetInMemory(column, value, comment, reason) is { Length: > 0 } writeError) { return writeError; }
            if (!column.SaveContent) { return string.Empty; }

            // Systemspalten erst nach erfolgreichem Schreiben pflegen.
            DoSystemColumns(column, user, datetimeutc, comment, reason);
            if (reason.HasFlag(ChangeFlags.UserCommand) && tb.IsFreezed) { return tb.FreezedReason; }
        }

        if (reason.HasFlag(ChangeFlags.UserCommand)) {
            tb.OnCellValueChanged(column, this, oldValue, value);
        }

        var checkValue = CellGetStringCore(column);
        if (value != checkValue) {
            // Nach dem erfolgreichen Schreiben kann ein paralleler Schreiber (z. B. Skript-WriteBack)
            // die Zelle bereits geändert haben. Nur wenn noch der alte Wert steht, ist der
            // eigene Schreibvorgang verloren gegangen.
            if (checkValue == oldValue) {
                return "Nachprüfung fehlgeschlagen";
            }
        }

        // SYS_ROWSORTINDEX: die Nummern bleiben lückenlos. Erst NACH dem Schreiben auslösen,
        // damit die Kettenreaktion der Rückungen jeweils ins freigewordene Feld läuft.
        // Nur benutzerinitiierte Schreibzugriffe lösen die Kette aus — die Rückungen selbst
        // laufen mit ChangeFlags.None (Aufrufer schreiben vollständige Nummern oder
        // regeln die Lücken explizit).
        if (column == tb.Column.SysRowSortIndex && reason.HasFlag(ChangeFlags.UserCommand)) {
            tb.NormalizeSortIndexRows(this, oldValue, value, comment);
        }

        return string.Empty;
    }

    /// <summary>
    /// Setzt den Wert ohne Undo, Events und Reparaturen. Benutzeränderungen werden mit ihrem Kommentar als Fragment gemeldet.
    /// </summary>
    /// <param name="column">Zielspalte.</param>
    /// <param name="value">Neuer Zellwert.</param>
    /// <param name="comment">Kommentar zur Änderung.</param>
    /// <param name="reason">Kennzeichnet unter anderem Benutzeränderungen.</param>
    internal string CellSetInMemory(ColumnItem column, string value, string comment, ChangeFlags reason) {
        if (IsDisposed || Table is not { IsDisposed: false } tb || column.Table != tb || column.IsDisposed) { return "Tabelle ungültig"; }

        for (var tries = 0; tries < 100; tries++) {
            var cell = CellCreateOrGet(tb, column, value.Length > 0);
            if (cell is null) {
                if (value.Length == 0) { return string.Empty; }
                continue;
            }

            // Leeren und Ersetzen derselben Zelle dürfen einander nicht überholen.
            lock (cell) {
                if (!tb.Cell.TryGetCell(column, this, out var current) || !ReferenceEquals(current, cell)) { continue; }
                if (IsDisposed || column.IsDisposed || tb.IsDisposed) { return "Tabelle ungültig"; }
                if (reason.HasFlag(ChangeFlags.UserCommand)) {
                    if (tb.IsFreezed) { return tb.FreezedReason; }
                    if (tb.ReadOnly) { return "Die Datei ist schreibgeschützt."; }
                    if (tb.IsDataReloading) { return "Tabelle spielt gerade fremde Daten ein — Schreibzugriff abgelehnt."; }
                }

                // Auch das Leeren muss vor dem Abmelden ins Journal gelangen.
                if (cell.Value != value) {
                    cell.SetValue(value, comment, reason);
                    InvalidateFormula();
                }
                if (value.Length == 0 && cell.Value.Length == 0 && tb.Cell.TryRemove(column, this, cell)) {
                    this.Unregister(cell);
                }
                return tb.IsFreezed && reason.HasFlag(ChangeFlags.UserCommand) ? tb.FreezedReason : string.Empty;
            }
        }
        return "Timeout: Wert konnte nicht gesetzt werden.";
    }

    internal bool CompareValues(ColumnItem column, string filterValue, FilterType typ) => CompareValues(CellGetStringCore(column) ?? string.Empty, filterValue, typ);

    /// <summary>
    /// Pflegt nach einer Zelländerung die Systemspalten: Änderer/Änderungsdatum/Änder-Kommentar
    /// werden gesetzt, der Zeilenstatus bei Neuberechnungs-Spalten über
    /// InvalidateRowState(ColumnItem?, string, DateTime, string, ChangeFlags) invalidiert.
    /// </summary>
    internal void DoSystemColumns(ColumnItem column, string user, DateTime datetimeutc, string comment, ChangeFlags reason) {
        if (!reason.HasFlag(ChangeFlags.UserCommand)) { return; }
        if (reason.HasFlag(ChangeFlags.IgnoreSystemColumns)) { return; }

        if (column.RelationType == RelationType.CellValues) { return; }

        if (IsDisposed || column.Table is not { IsDisposed: false } tb) { return; }

        if (tb.Column.SysRowChanger is { IsDisposed: false } src && src != column) { CellSetInMemory(src, user, string.Empty, reason); }
        if (tb.Column.SysRowChangeDate is { IsDisposed: false } scd && scd != column) { CellSetInMemory(scd, datetimeutc.ToString5(), string.Empty, reason); }
        if (tb.Column.SysRowChangeComment is { IsDisposed: false } scc && scc != column) { CellSetInMemory(scc, comment, string.Empty, reason); }

        // user durchreichen: Bei nachgeladenen Fragmenten ist das der Original-Autor,
        // nicht der lokale Benutzer. Sonst würde der Stempel den Autor überschreiben.
        InvalidateRowState(column, comment, datetimeutc, user, ChangeFlags.None);
    }

    /// <summary>
    /// Sekunden, die eine neue Zeile ohne Zeitsperre sofort initialisiert werden darf.
    /// </summary>
    private const double NewRowGraceSeconds = 20;

    /// <summary>
    /// True, wenn diese Instanz die Zeile jetzt berechnen darf: innerhalb des Zeitfensters nach der letzten Änderung.
    /// masterToo: Ein Master darf verwaiste Zeilen (älter als MyRowLost) unabhängig vom letzten Benutzer übernehmen.
    /// </summary>
    internal bool IsMyRow(double maxMinutes, bool masterToo) {
        if (IsDisposed || Table is not { IsDisposed: false } tb) { return false; }

        // Ohne Changer und DateChanged gibt es keinen Besitz und keine Zeitsperre;
        // solche Zeilen wählt der Row-Manager bewusst nicht.
        if (tb.Column.SysRowChanger is not { IsDisposed: false } src) { return false; }
        if (tb.Column.SysRowChangeDate is not { IsDisposed: false } srcd) { return false; }

        if (IsDisposed) { return false; } // Zeile kann seit dem Eingangscheck zwischendurch disposed worden sein

        var t = DateTime.UtcNow.Subtract(CellGetDateTime(srcd));

        // Verwaiste Zeilen: Bei gechunkten Tabellen ist der Chunk-Master der, der die
        // Schreibrechte am Chunk der Zeile hält; sonst der registrierte Master.
        if (masterToo && t.TotalMinutes > MyRowLost) {
            if (tb.IsChunked) {
                if (tb.HasChunkWriteRights(ChunkValue)) { return true; }
            } else if (tb.AmITemporaryMaster(MasterTry, MasterUntil)) { return true; }
        }

        if (IsDisposed) { return false; } // Zweite Prüfung, da weiterer Zellzugriff folgt

        if (!string.Equals(CellGetString(src), UserName, StringComparison.OrdinalIgnoreCase)) { return false; }

        // Neue Zeilen ausnehmen: Eine frisch angelegte, noch nicht initialisierte Zeile darf ihr
        // Erzeuger sofort aufbauen, statt die Zeitsperren abzuwarten.
        if (IsNewRow() && t.TotalSeconds < NewRowGraceSeconds) { return true; }

        // Zeitsperre: Zu frisch nicht anfassen (direkt nach der Änderung laufen noch Prüf-Routinen),
        // zu alt ist die Zeile nicht mehr im eigenen Fenster
        return t.TotalSeconds > 3 && t.TotalMinutes < maxMinutes;
    }

    internal void RelationTextNameChanged(ColumnItem columnToRepair, string rowKey, string oldValue, string newValue) {
        if (IsDisposed || Table is not { IsDisposed: false } tb) { return; }

        if (string.IsNullOrEmpty(newValue)) { return; }
        foreach (var thisRowItem in tb.Row) {
            var t = thisRowItem.CellGetString(columnToRepair);
            if (!string.IsNullOrEmpty(t)) {
                if (!string.IsNullOrEmpty(oldValue) && t.Contains(oldValue, StringComparison.OrdinalIgnoreCase)) {
                    t = ChangeTextToRowId(t, oldValue, newValue, rowKey);
                    t = ChangeTextFromRowId(t);
                    var t2 = t.SplitAndCutByCr().SortedDistinctList();
                    thisRowItem.CellSet(columnToRepair, t2, "Automatische Beziehungen, Namensänderung: " + oldValue + " -> " + newValue);
                }
                if (t.Contains(newValue, StringComparison.OrdinalIgnoreCase)) {
                    MakeNewRelations(columnToRepair, thisRowItem, [], [.. t.SplitAndCutByCr()]);
                }
            }
        }
    }

    public void Repair() {
        if (IsDisposed || Table is not { IsDisposed: false } tb) { return; }

        if (tb.Column.SysCorrect is { IsDisposed: false } sc) {
            if (string.IsNullOrEmpty(CellGetStringCore(sc))) {
                CellSetInMemory(sc, true.ToPlusMinus(), string.Empty, ChangeFlags.None);
            }
        }

        if (tb.Column.SysLocked is { IsDisposed: false } sl) {
            if (string.IsNullOrEmpty(CellGetStringCore(sl))) {
                CellSetInMemory(sl, false.ToPlusMinus(), string.Empty, ChangeFlags.None);
            }
        }

        if (tb.Column.SysRowKey is { IsDisposed: false } srk) {
            if (string.IsNullOrEmpty(CellGetStringCore(srk))) {
                CellSetInMemory(srk, KeyName, string.Empty, ChangeFlags.None);
            }
        }
    }

    internal void RepairRelationText(ColumnItem column, string previewsValue) {
        var currentString = CellGetString(column);
        currentString = ChangeTextToRowId(currentString, string.Empty, string.Empty, string.Empty);
        currentString = ChangeTextFromRowId(currentString);
        if (currentString != CellGetString(column)) {
            CellSet(column, currentString, "Bezugstextänderung");
            return;
        }
        var oldBz = new List<string>(previewsValue.SplitAndCutByCr()).SortedDistinctList();
        var newBz = new List<string>(currentString.SplitAndCutByCr()).SortedDistinctList();
        // Zuerst Beziehungen LÖSCHEN
        foreach (var t in oldBz) {
            if (!newBz.Contains(t)) {
                var x = ConnectedRowsOfRelations(t, this);
                foreach (var thisRow in x) {
                    if (thisRow != this) {
                        var ex = thisRow.CellGetList(column);
                        _ = x.Contains(this)
                            ? ex.Remove(t)
                            : ex.Remove(t.ReplaceWord(thisRow.CellFirstString(), CellFirstString(), RegexOptions.IgnoreCase));
                        thisRow.CellSet(column, ex.SortedDistinctList(), "Bezugstextänderung / Löschung");
                    }
                }
            }
        }
        MakeNewRelations(column, this, oldBz, newBz);
    }

    private static List<RowItem> ConnectedRowsOfRelations(string completeRelationText, RowItem? row) {
        List<RowItem> allRows = [];
        if (row?.Table?.Column.First is null || row.Table.IsDisposed) { return allRows; }

        var searchData = row.Table.Column.First?.GetCellContentsSortedByLength();
        if (searchData is null || searchData.Count == 0) { return allRows; }

        var relationTextLine = completeRelationText.ToUpperInvariant().SplitAndCutByCr();

        foreach (var thisTextLine in relationTextLine) {
            var tmp = thisTextLine;
            List<RowItem> rows = [];

            foreach (var (name, foundRow) in searchData) {
                if (tmp.IndexOfWord(name, 0, RegexOptions.IgnoreCase) > -1) {
                    rows.Add(foundRow);
                    tmp = tmp.Replace(name, string.Empty);
                }
            }

            if (rows.Count == 1 || rows.Contains(row)) {
                allRows.AddIfNotExists(rows);
            }
        }

        return allRows;
    }

    /// <summary>
    /// Liefert die Liste mit dem Wert an der Elementposition (nullbasiert); fehlende Positionen werden mit Leertexten aufgefüllt.
    /// </summary>
    private static List<string> FillListElement(List<string>? list, int elementNr, string value) {
        list ??= [];
        while (list.Count <= elementNr) { list.Add(string.Empty); }
        list[elementNr] = value;
        return list;
    }

    private static void MakeNewRelations(ColumnItem? column, RowItem? row, List<string> oldBz, IEnumerable<string> newBz) {
        if (row is not { IsDisposed: false }) { return; }
        if (column is not { IsDisposed: false }) { return; }

        //// Dann die neuen Erstellen
        foreach (var t in newBz) {
            if (!oldBz.Contains(t)) {
                var x = ConnectedRowsOfRelations(t, row);
                foreach (var thisRow in x) {
                    if (thisRow is not null && thisRow != row) {
                        var ex = thisRow.CellGetList(column);
                        if (x.Contains(row)) {
                            ex.Add(t);
                        } else {
                            ex.Add(t.ReplaceWord(thisRow.CellFirstString(), row.CellFirstString(), RegexOptions.IgnoreCase));
                        }
                        thisRow.CellSet(column, ex.SortedDistinctList(), "Automatische Beziehungen von '" + row.CellFirstString() + "'");
                    }
                }
            }
        }
    }

    private string ChangeTextFromRowId(string completeRelationText) {
        if (IsDisposed || Table is not { IsDisposed: false } tb) { return completeRelationText; }

        foreach (var rowItem in tb.Row) {
            if (rowItem is not null) {
                completeRelationText = completeRelationText.Replace("/@X" + rowItem.KeyName + "X@/", rowItem.CellFirstString());
            }
        }
        return completeRelationText;
    }

    private string ChangeTextToRowId(string completeRelationText, string oldValue, string newValue, string keyOfCHangedRow) {
        if (IsDisposed || Table is not { IsDisposed: false } tb) { return completeRelationText; }

        var c = tb.Column.First;
        if (c is null) { return completeRelationText; }

        var searchData = c.GetCellContentsSortedByLength();
        var didOld = false;
        var didNew = false;

        for (var z = searchData.Count - 1; z > -1; z--) {
            if (!didOld && searchData[z].value.Length <= oldValue.Length) {
                didOld = true;
                DoReplace(oldValue, keyOfCHangedRow);
            }
            if (!didNew && searchData[z].value.Length <= newValue.Length) {
                didNew = true;
                DoReplace(newValue, keyOfCHangedRow);
            }
            if (completeRelationText.Contains(searchData[z].value, StringComparison.OrdinalIgnoreCase)) {
                var r = searchData[z].row;
                if (r is { IsDisposed: false }) {
                    DoReplace(searchData[z].value, r.KeyName);
                }
            }
        }
        if (string.IsNullOrEmpty(newValue)) { return completeRelationText; }
        // Nochmal am Schluss, wenn die Wörter alle lang sind, und die nicht mehr zum ZUg kommen.
        if (oldValue.Length > newValue.Length) {
            DoReplace(oldValue, keyOfCHangedRow);
            DoReplace(newValue, keyOfCHangedRow);
        } else {
            DoReplace(newValue, keyOfCHangedRow);
            DoReplace(oldValue, keyOfCHangedRow);
        }
        return completeRelationText;
        void DoReplace(string name, string key) {
            if (!string.IsNullOrEmpty(name)) {
                completeRelationText = completeRelationText.Replace(name, "/@X" + key + "X@/", RegexOptions.IgnoreCase);
            }
        }
    }

    /// <summary>
    /// Prüft, ob das Schreiben von newValue eine Unique-Definition verletzen würde.
    /// Nutzt dasselbe Wert-Matching wie RowCollection.DuplicateGroups; die Zeilen
    /// werden parallel geprüft, mit Abbruch beim ersten Treffer.
    /// </summary>
    private string CheckUniqueValueConstraint(ColumnItem column, string newValue) {
        if (IsDisposed || Table is not { IsDisposed: false } tb) { return string.Empty; }

        foreach (var uvd in tb.UniqueValues) {
            var fehler = UniqueViolationReason(tb, uvd, column, newValue);
            if (fehler.Length > 0) { return fehler; }
        }
        return string.Empty;
    }

    private void Dispose(bool disposing) {
        if (Interlocked.CompareExchange(ref _isDisposedFlag, 1, 0) != 0) { return; }

        InvalidateCheckData();

        if (disposing) {
            OnDisposed();
            Disposed = null;
            Table = null;
            RowChecked = null;
        }
    }

    internal bool MatchesTo(ColumnItem? column, FilterType filtertyp, ReadOnlyCollection<string> searchvalue, Predicate<string>[]? compare) {
        if (column is null) {
            if (IsDisposed || Table is not { IsDisposed: false } tb) { return false; }
            for (var i = 0; i < searchvalue.Count; i++) {
                if (!tb.Column.RowFilterMatch(this, searchvalue[i])) { return false; }
            }
            return true;
        }

        try {
            if (!column.SaveContent) { CheckRow(); }

            var txt = CellGetStringCore(column);
            if (filtertyp.HasFlag(FilterType.Instr) && LanguageTool.Translation is not null) {
                txt = LanguageTool.PrepaireText(txt, ShortenStyle.Both, string.Empty, string.Empty, column.DoOpticalTranslation, null);
            }

            // Bei einem Eintrag kann die Zelle unabhängig vom Spaltentyp direkt verglichen werden.
            var tmpMultiLine = column.MultiLine && !filtertyp.HasFlag(FilterType.MultiRowIgnorieren) && txt.Contains('\r');
            if (!tmpMultiLine && searchvalue.Count == 1) { return compare?[0].Invoke(txt) ?? CompareValues(txt, searchvalue[0], filtertyp); }

            // Bei ODER genügt ein Suchwert, bei UND müssen alle in der Zelle vorkommen.
            var oder = searchvalue.Count < 2 || filtertyp.HasFlag(FilterType.ODER);
            var und = searchvalue.Count > 1 && filtertyp.HasFlag(FilterType.UND);
            if (!tmpMultiLine) {
                var bedingungErfüllt = false;
                for (var i = 0; i < searchvalue.Count; i++) {
                    bedingungErfüllt = compare?[i].Invoke(txt) ?? CompareValues(txt, searchvalue[i], filtertyp);
                    if (oder && bedingungErfüllt) { return true; }
                    if (und && !bedingungErfüllt) { return false; } // UND erfordert alle Treffer.
                }
                return bedingungErfüllt;
            }
            var vorhandenWerte = txt.SplitAndCutByCr();
            if (vorhandenWerte.Length == 0) { vorhandenWerte = [string.Empty]; } // Auch leere Zellen sind filterbar.

            // Bei UND braucht jeder Suchwert mindestens einen passenden Eintrag.
            for (var i = 0; i < searchvalue.Count; i++) {
                var bedingungErfüllt = false;
                foreach (var t in vorhandenWerte) {
                    bedingungErfüllt = compare?[i].Invoke(t) ?? CompareValues(t, searchvalue[i], filtertyp);
                    if (oder && bedingungErfüllt) { return true; } // Ein Treffer genügt.
                    if (und && bedingungErfüllt) { break; } // Nächsten Suchwert prüfen.
                }
                if (und && !bedingungErfüllt) { return false; }
            }
            return und;
        } catch (Exception ex) {
            Develop.DebugPrint("Unerwarteter Filter-Fehler", ex);
            throw;
        }
    }

    private void OnDisposed() => Disposed?.Invoke(this, System.EventArgs.Empty);

    private void OnRowChecked(RowPrepareFormulaEventArgs e) => RowChecked?.Invoke(this, e);


    /// <summary>
    /// Liefert den Fehlertext, wenn eine andere Zeile bereits die Wertekombination der Definition hat.
    /// </summary>
    private string UniqueViolationReason(Table tb, UniqueValueDefinition uvd, ColumnItem column, string newValue) {
        var keys = uvd.KeyColumns;
        if (column != tb.Column.ChunkValueColumn && !keys.Contains(column)) { return string.Empty; }

        var cols = ColumnCollection.ColumnsIncludingChunk(tb, keys);
        var thisRowValues = new List<string>(cols.Count);
        foreach (var thisc in cols) {
            thisRowValues.Add(thisc == column ? newValue : CellGetStringCore(thisc));
        }

        // Für kleine Tabellen ist ein direkter Durchlauf schneller.
        bool Matches(RowItem otherRow) => otherRow != this && !otherRow.IsDisposed && RowCollection.RowMatchesValues(otherRow, cols, thisRowValues, true);
        var hasViolation = tb.Row.Count < 256 ? tb.Row.Any(Matches) : tb.Row.AsParallel().AsUnordered().Any(Matches);

        if (!hasViolation) { return string.Empty; }

        var valuePairs = new List<string>(keys.Count);
        for (var i = 0; i < cols.Count; i++) {
            if (keys.Contains(cols[i])) { valuePairs.Add($"{cols[i].Caption}='{thisRowValues[i]}'"); }
        }
        return $"Unique-Wert-Verletzung in Tabelle '{tb.Caption}': Die Kombination aus [{string.Join(", ", valuePairs)}] muss einzigartig sein.";
    }

    #region IFragmentStoreable

    /// <summary>
    /// Pfad-Typen der Zeile im binären Fragment-Format; intern sichtbar, damit
    /// der Änderungspfad der Undo-Einträge lesbar gebaut werden kann.
    /// </summary>
    internal enum RowNavigationType : byte {

        /// <summary>
        /// Blatt-Satz: benennt die Zeile (Content = RowKey); er öffnet den
        /// Zeilen-Block in Listen.
        /// </summary>
        RowKey = 20,

        /// <summary>
        /// Navigation in eine Zelle der Zeile (Key = Spalten-Key).
        /// </summary>
        ColumnKey = 21
    }

    /// <summary>
    /// Bubbling-Event für Fragment-Änderungen (Pendant zu PropertyChanged).
    /// </summary>
    public event EventHandler<FragmentChangedEventArgs>? FragmentChanged;

    /// <summary>
    /// Zähler der aktiven Event-Unterdrückungen; die Register-Verdrahtung kaskadiert Suppress/Resume.
    /// </summary>
    public EventSuppressCounter EventSuppressor { get; } = new();

    /// <summary>
    /// Schreibt den RowKey und danach die Zellen der Zeile: SaveContent-Spalten
    /// mit nicht-leerem Inhalt als Cell-Satz (Key = ColumnKey) mit Zell-Block eine
    /// Ebene tiefer, in der Speicherreihenfolge der Spalten. Die Zeile selbst legt
    /// der ItemAdd-Kopf der Zeilen-Liste an.
    /// </summary>
    public bool SerializeCore(Stream stream, int depth) {
        if (IsDisposed) { return true; }
        if (Table is not { IsDisposed: false } tb) { return true; }

        var allok = FragmentRecord.Append(stream, depth, RowNavigationType.RowKey, KeyName);

        foreach (var column in tb.Column.ViewZeroOrder) {
            if (column is not { IsDisposed: false } || !column.SaveContent) { continue; }

            if (!tb.Cell.TryGetCell(column, this, out var cell) || cell?.Value is not { Length: > 0 }) { continue; }

            allok &= FragmentRecord.Append(stream, depth, RowNavigationType.ColumnKey, column.KeyName, cell);
        }

        return allok;
    }

    /// <summary>
    /// Verständlicher Name eines Empfänger-Typs im Zeilen-Pfad: Der Cell-Satz
    /// leitet den Zahlraum der Zelle ein, sonst eigener Raum; unbekannte Werte
    /// liefern die Zahl.
    /// </summary>
    public static string GetNameOf(ReadOnlySpan<FragmentRecord> path) {
        if (path.Length == 1 || path[0].LeafType != (byte)RowNavigationType.ColumnKey) {
            return ((RowNavigationType)path[^1].LeafType).ToString();
        }

        return CellItem.GetNameOf(path[1..]);
    }

    /// <summary>
    /// Verarbeitet den Zeilen-Block: Der RowKey-Satz ist mit dem Anlegen der Zeile
    /// abgehakt, Zellen über den Cell-Satz (Key = ColumnKey) suchen bzw. anlegen
    /// und deren Block eine Ebene tiefer lesen.
    /// </summary>
    public bool DeserializeThis(Stream stream, FragmentRecord record) {
        switch ((RowNavigationType)record.LeafType) {
            case RowNavigationType.RowKey:
                // Der RowKey hat den Empfänger bereits benannt (Create über den ItemAdd-Kopf)
                return true;

            case RowNavigationType.ColumnKey:
                if (Table is not { IsDisposed: false } tb || tb.Column[record.StringContent] is not { IsDisposed: false } column) {
                    // Eine parallel entfernte Spalte überspringen, den nächsten Zellblock stehen lassen.
                    stream.SkipBlock(record.Depth);
                    return true;
                }

                // Bei einer parallelen Entfernung den Zellblock nicht als erfolgreich geladen melden.
                if (CellCreateOrGet(tb, column, true) is not { } cell || !cell.Deserialize(stream, record.Depth + 1)) { return false; }
                InvalidateFormula();
                return true;

            default:
                // Unbekannter Blatt-Typ — Satz überspringen
                return true;
        }
    }

    /// <summary>
    /// Liefert die Zelle und verdrahtet neue Zellen vor dem Eintragen.
    /// </summary>
    private CellItem? CellCreateOrGet(Table tb, ColumnItem column, bool create) {
        if (tb.Cell.TryGetCell(column, this, out var cell) || !create) { return cell; }

        var newCell = new CellItem { Column = column };
        this.Register(newCell);
        if (tb.Cell.TryAddCell(column, this, newCell)) { return newCell; }

        this.Unregister(newCell);
        return tb.Cell.TryGetCell(column, this, out cell) ? cell : null;
    }

    /// <summary>
    /// Ergänzt die Zelländerung um den aktuellen Spaltenschlüssel.
    /// </summary>
    public void ChildFragmentChanged(object? sender, FragmentChangedEventArgs e) {
        if (sender is not CellItem { Column: { IsDisposed: false } column } cell) { return; }
        if (IsDisposed || Table is not { IsDisposed: false } tb) { return; }

        if (tb.Cell.TryGetCell(column, this, out var c) && ReferenceEquals(c, cell)) {
            OnFragmentChanged(e.WithNavigation(RowNavigationType.ColumnKey, column.KeyName));
        }
    }

    /// <summary>
    /// Löst das FragmentChanged-Event mit den fertigen Argumenten aus (Pendant zu PropertyChanged); während einer Unterdrückung ist die Methode eine No-Op.
    /// </summary>
    public void OnFragmentChanged(FragmentChangedEventArgs e) {
        if (IsDisposed || EventSuppressor.IsSuppressed) { return; }

        FragmentChanged?.Invoke(this, e);
    }

    #endregion

    #endregion
}
