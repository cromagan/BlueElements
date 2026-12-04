// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueScript.Classes;
using BlueTable.EventArgs;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace BlueTable.Classes;

public sealed class RowCollection : KeyedItemCollection<RowItem>, IHasTable {
    /// <summary>
    /// Fehlergrund einer fehlgeschlagenen Zeile samt Zeitpunkt des Fehlschlags.
    /// </summary>
    public readonly record struct FailedRowEntry(string Reason, DateTime FailedUtc);

    /// <summary>
    /// Verständlicher Name eines Empfänger-Typs im Zeilen-Pfad: Der Listen-,
    /// Nav- oder Chunk-Satz (ItemPath, ItemList, ItemListChunk) leitet den
    /// Zahlraum der Zeile ein, sonst eigener Raum; unbekannte Werte liefern die Zahl.
    /// </summary>
    public static string GetNameOf(ReadOnlySpan<FragmentRecord> path) {
        if (path.Length == 1) { return StageNameOf(path[0]); }

        return path[0].TagType is FragmentTagType.ItemPath or FragmentTagType.ItemList or FragmentTagType.ItemListChunk
            ? RowItem.GetNameOf(path[1..])
            : ((FragmentTagType)path[^1].ValueId).ToString();
    }

    #region Fields

    /// <summary> Minuten-Fenster der Stufe 1: frisch geänderte eigene Zeilen werden vorrangig nachgeführt. </summary>
    private const double QuickUpdateMinutes = 0.5;

    public static readonly ConcurrentDictionary<RowItem, FailedRowEntry> FailedRows = [];

    public static readonly InvalidatedRowsManager InvalidatedRowsManager = new();

    private static readonly List<BackgroundWorker> Pendingworker = [];

    private static int _executingchangedrows;

    #endregion

    #region Constructors

    /// <summary>
    /// Erstellt die Zeilen-Sammlung einer Tabelle; Zeilen-Keys sind groß-/kleinschreibungssensitiv.
    /// </summary>
    public RowCollection(Table table) => Table = table;

    /// <summary>
    /// Zeilen-Keys werden groß-/kleinschreibungssensitiv abgelegt und gesucht.
    /// </summary>
    protected override bool CaseSensitive => true;

    #endregion

    #region Destructors

    ~RowCollection() {
        Dispose(false);
    }

    #endregion

    #region Events

    public event EventHandler<RowEventArgs>? RowAdded;

    public event EventHandler<RowPrepareFormulaEventArgs>? RowChecked;

    public event EventHandler<RowEventArgs>? RowRemoved;

    public event EventHandler<RowEventArgs>? RowRemoving;

    #endregion

    #region Properties

    /// <summary>
    /// True: Die Hintergrund-Verarbeitung darf vorzeitig abbrechen — bei Benutzeraktivität oder nach Zeitlimit (Schutz für die GUI).
    /// Headless-Anwendungen (z. B. CLI) setzen dies auf false, damit in jedem Fall alle Zeilen bearbeitet werden.
    /// </summary>
    public static bool AllowProcessingAborts { get; set; } = true;

    /// <summary>
    /// Wert in Minuten. Nach dieser Zeit wird eine Zeile aus FailedRows entfernt und neu geprüft.
    /// </summary>
    public static double FailedRowExpireMinutes { get; set; } = 45;

    /// <summary>
    /// Wert in Minuten.
    /// Gibt an, wieviel Minuten maximal vergangen sein dürfen, um eine Zeile direkt zu INITIALISIEREN
    /// </summary>
    public static double NewRowTolerance { get; set; } = 1;

    public static int WaitDelay { get; set; }

    public Table? Table {
        get;
        private set {
            if (IsDisposed || (value?.IsDisposed ?? true)) { value = null; }
            if (value == field) { return; }

            field?.Disposed -= _table_Disposed;
            field = value;

            field?.Disposed += _table_Disposed;
        }
    }

    #endregion

    #region Indexers

    /// <summary>
    /// Durchsucht die erste (interne) Spalte der Tabelle nach dem hier angegebenen Primärschlüssel.
    /// </summary>
    /// <returns>Die Zeile, dessen erste Spalte den Primärschlüssel enthält oder - falls nicht gefunden - NULL.</returns>
    public new RowItem? this[string primärSchlüssel] {
        get {
            if (primärSchlüssel is not { Length: > 0 }) { return null; }
            if (Table is not { IsDisposed: false }) { return null; }
            if (Table.Column.First is not { IsDisposed: false } c) { return null; }

            if (c.Value_for_Chunk != ChunkType.None) {
                if (Table.BeSureRowIsLoaded(primärSchlüssel, false).IsFailed) { return null; }
            }

            foreach (var thisRow in this) {
                if (thisRow is null) { continue; }
                var cellValue = thisRow.CellGetStringCore(c);
                if (string.Equals(cellValue, primärSchlüssel, StringComparison.OrdinalIgnoreCase)) {
                    return thisRow;
                }
            }
            return null;
        }
    }

    public RowItem? this[params FilterItem[] filter] {
        get {
            var f = FilterCollection.CalculateFilteredRows(Table, false, filter);

            //var parallelQuery = _internal.Values.AsParallel()
            //                                    .Where(thisRow => thisRow is not null)
            //                                    .FirstOrDefault(thisRow => thisRow.MatchesTo(filter));

            //return parallelQuery;
            return f.Count == 0 ? null : f[0];
        }
    }

    #endregion

    #region Methods

    /// <summary>
    /// Durchsucht  Tabelle mit dem angegeben Filter..
    /// </summary>
    /// <returns>Die Zeile, dessen Filter zutrifft - falls nicht gefunden - NULL.</returns>
    public static void AddBackgroundWorker(RowItem row) {
        if (row.IsDisposed || row.Table is not { IsDisposed: false } tb) { return; }
        if (!tb.IsThisScriptOk(ScriptEventTypes.value_changed_extra_thread, false)) { return; }
        if (!tb.IsRowScriptPossible()) { return; }
        var l = new BackgroundWorker {
            WorkerReportsProgress = true
        };
        l.RunWorkerCompleted += PendingWorker_RunWorkerCompleted;
        l.DoWork += PendingWorker_DoWork;

        Pendingworker.Add(l);
        l.RunWorkerAsync(row);

        Develop.Message(ErrorType.Info, tb, ImageCode.Blitz, "Hintergrund-Skript wird ausgeführt: " + row.ReadableText());
    }

    /// <summary>
    /// Liefert die Duplikat-Gruppen der Spalten: Zeilen mit gleichen Werten
    /// in allen Spalten ("Dupe Suche" wie im RowCleanUp), leere Werte
    /// zählen als Treffer. Die Chunk-Spalte wird automatisch ergänzt.
    /// Jede Gruppe wird nur einmal geliefert, in der Reihenfolge ihrer ersten Zeile.
    /// rows begrenzt die gelieferten Zeilen auf diese Auswahl; null = alle Zeilen.
    /// ignoreCase: Vergleich ohne Groß-/Kleinschreibung.
    /// </summary>
    public static IEnumerable<List<RowItem>> DuplicateGroups(Table? table, List<ColumnItem> columns, IEnumerable<RowItem>? rows, bool ignoreCase) {
        if (table is not { IsDisposed: false } tb) { yield break; }

        var cols = columns.Where(c => c is { IsDisposed: false }).ToList();
        if (cols.Count == 0) { yield break; }
        cols = ColumnCollection.ColumnsIncludingChunk(tb, cols);

        HashSet<RowItem>? allowed = null;
        if (rows is not null) {
            allowed = [];
            foreach (var thisRow in rows) {
                _ = allowed.Add(thisRow);
            }
        }

        // Ein Durchlauf: Wertekombination je Zeile als Join-Key; Gruppen entstehen in der Reihenfolge ihres ersten Mitglieds.
        var groups = new Dictionary<string, List<RowItem>>(ignoreCase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

        foreach (var thisR in tb.Row) {
            if (thisR.IsDisposed) { continue; }

            var key = ColumnCollection.ValuesKey(thisR, cols, KeySeparator);
            if (!groups.TryGetValue(key, out var group)) {
                group = [];
                groups.Add(key, group);
            }
            group.Add(thisR);
        }

        foreach (var group in groups.Values) {
            var deliver = allowed is null ? group : [.. group.Where(allowed.Contains)];
            if (deliver.Count > 1) { yield return deliver; }
        }
    }

    /// <summary>
    /// Arbeitet zentral alle veralteten Zeilen aller Tabellen ab (SYS_ROWSTATE älter als die Skript-Version):
    /// Pro Zeile läuft die komplette Datenüberprüfung inkl. Fehlerprüfung (UpdateRow).
    /// Bricht bei Benutzeraktivität oder nach Zeitlimit ab, solange AllowProcessingAborts true ist.
    /// </summary>
    public static void ExecuteValueChangedEvent() {
        Develop.Diagnose("ExecuteValueChangedEvent", "Aufgerufen");
        // Lock-freie Implementierung mit Interlocked für bessere Performance und Deadlock-Vermeidung
        if (Interlocked.CompareExchange(ref _executingchangedrows, 1, 0) != 0) {
            Develop.Diagnose("ExecuteValueChangedEvent", "Bereits in Ausführung - Abbruch.");
            return; // Bereits in Ausführung
        }

        try {
            var l = GetTablesByLastUse();

            if (l.Count == 0) { Develop.Diagnose("ExecuteValueChangedEvent", "Keine Tabellen in GetTablesByLastUse."); return; }
            var tim = Stopwatch.StartNew();

            var abgearbeitet = 0;

            while (NextCheckableRowOfAllTables() is { IsDisposed: false } row) {
                if (row.IsDisposed || row.Table is not { IsDisposed: false } tbl) { break; }

                if (AllowProcessingAborts && tbl.ChangedScriptMayAffectUser) {
                    if (l.Count > 0 && row.Table == l[0]) {
                        if (Develop.GetUserIdleSeconds() < 1) { break; }
                    } else {
                        if (Develop.GetUserIdleSeconds() < 10) { break; }
                    }
                }

                WaitDelay = Pendingworker.Count * 5;
                if (Pendingworker.Count > 2) { break; }

                if (!tbl.CanDoValueChangedScript(true)) { Develop.Diagnose("ExecuteValueChangedEvent", "CanDoValueChangedScript false."); break; }

                var f = tbl.ExternalAbortScriptReasonExtended();

                if (!string.IsNullOrEmpty(f)) { Develop.Diagnose("ExecuteValueChangedEvent", "ExternalAbort: " + f); break; }

                if (Table.ExecutingScriptThreadsAnyTable.Count > 0) { Develop.Diagnose("ExecuteValueChangedEvent", "ExecutingScriptThreadsAnyTable=" + Table.ExecutingScriptThreadsAnyTable.Count); break; }

                // Andere Threads (z. B. InvalidatedRowsManager) können die Zeile inzwischen bereits abgearbeitet haben
                if (!row.NeedsRowUpdate()) { continue; }

                var feedback = row.UpdateRow(true, "Allgemeines Update (User Idle)");

                abgearbeitet++;

                if (feedback.Failed) {
                    Develop.Diagnose("ExecuteValueChangedEvent", $"UpdateRow fehlgeschlagen: {feedback.FailedReason} GiveItAnotherTry={feedback.GiveItAnotherTry}");

                    // Fehlschlag ohne Wiedervorlage-Merkmal: Zeile sperren, damit der Row-Manager
                    // nicht im Kreis dreht; nach der Sperrzeit wird sie automatisch erneut versucht.
                    if (!feedback.GiveItAnotherTry && !row.IsDisposed) {
                        FailedRows[row] = new(feedback.FailedReason is { Length: > 0 } grund ? grund : "Zeilenprüfung fehlgeschlagen", DateTime.UtcNow);
                    }

                    break;
                }

                if (AllowProcessingAborts) {
                    if (Develop.GetUserIdleSeconds() < 1) { break; }
                    if (tim.ElapsedMilliseconds > 30 * 1000) { break; }
                }
            }

            Develop.Diagnose("ExecuteValueChangedEvent", "Ende. Abgearbeitet=" + abgearbeitet.ToString1());

            WaitDelay = Math.Min(WaitDelay + 5, 100);
        } finally {
            // Garantierte Freigabe des Flags auch bei Exceptions
            Interlocked.Exchange(ref _executingchangedrows, 0);
        }
    }

    /// <summary>
    /// Sucht dopplete Einträge in der angegebenen Spalte. Dabei werden Multiline-Einträge auggesplittet.
    /// </summary>
    /// <param name="column"></param>
    /// <param name="rows"></param>
    /// <param name="unique"></param>
    /// <param name="notUnique"></param>
    public static void GetUniques(ColumnItem column, ICollection<RowItem> rows, out List<string> unique, out List<string> notUnique) {
        unique = [];
        notUnique = [];
        HashSet<string> uniqueSet = [];

        foreach (var thisRow in rows) {
            if (thisRow is { IsDisposed: false }) {
                var values = column.MultiLine ? thisRow.CellGetList(column) : [thisRow.CellGetString(column)];
                foreach (var value in values) {
                    if (!uniqueSet.Add(value)) {
                        notUnique.AddIfNotExists(value);
                    } else {
                        unique.Add(value);
                    }
                }
            }
        }
        unique = [.. unique.Except(notUnique)];
    }

    /// <summary>
    /// Prüft alle Tabellen im Speicher und gibt die dringenste Update-Aufgabe aller Tabellen zurück.
    /// </summary>
    /// <returns></returns>
    public static RowItem? NextCheckableRowOfAllTables() {
        try {
            List<Table> allfiles = [.. Table.AllInstances()];

            if (allfiles.Count == 0) { return null; }

            if (GlobalRnd.Next(10) == 1) {
                allfiles.Shuffle();
            } else {
                try {
                    allfiles = [.. allfiles.OrderByDescending(eintrag => eintrag?.LastUsedDate ?? DateTime.MinValue)];
                } catch {
                    return null;
                }
            }

            foreach (var thisTb in allfiles) {
                if (thisTb is { IsDisposed: false } tb) {
                    try {
                        if (!tb.CanDoValueChangedScript(false)) { Develop.Diagnose("NextCheckableRow", "Tabelle " + tb.KeyName + ": CanDoValueChangedScript(false) false."); continue; }

                        var rowToCheck = tb.Row?.NextRowToCheck(false);
                        if (rowToCheck is not null) { return rowToCheck; }
                    } catch (ObjectDisposedException) {
                        // Table disposed während Verwendung - skip
                        continue;
                    }
                }
            }
        } catch { /* NextCheckableRowOfAllTables: Fehler beim Abrufen der nächsten Zeile wird ignoriert */ }

        return null;
    }

    public static OperationResult Remove(ICollection<RowItem>? rows, string comment) {
        if (rows is null || rows.Count == 0) { return OperationResult.SuccessFalse; }

        var did = false;

        Table? tb = null;

        rows = [.. rows.Distinct()];

        foreach (var thisr in rows) {
            tb ??= thisr.Table;

            if (tb != thisr.Table) {
                Develop.DebugError("Tabellen inkonsitent");
                return OperationResult.Failed("Tabellen inkonsitent");
            }
        }

        foreach (var thisRow in rows) {
            var f = Remove(thisRow, comment);
            if (f.IsFailed) { return f; }

            did = did || f.ValueTrue;
        }
        return new OperationResult(did);
    }

    public static OperationResult Remove(RowItem? row) => Remove(row, string.Empty);

    public static OperationResult Remove(RowItem? row, string comment) {
        if (row is not { IsDisposed: false } r) {
            return OperationResult.SuccessFalse;
        }

        if (r.Table is not { } tb) { return OperationResult.SuccessFalse; }

        // Leitet über die Key-Variante (Remove) zur KeyedItemCollection.
        return tb.Row.Remove(r.KeyName, ChangeFlags.UserCommand);
    }

    /// <summary>
    /// Entfernt FailedRows-Einträge, deren Sperrzeit abgelaufen ist.
    /// </summary>
    public static void RemoveExpiredFailedRows() {
        var limit = DateTime.UtcNow.AddMinutes(-FailedRowExpireMinutes);
        foreach (var kvp in FailedRows.ToArray()) {
            if (kvp.Value.FailedUtc < limit) {
                FailedRows.TryRemove(kvp.Key, out _);
            }
        }
    }

    /// <summary>
    /// Räumt die Duplikate aller Unique-Definitionen auf: Dupe-Suche per
    /// RowCollection.DuplicateGroups, dann Combine + RemoveYoungest.
    /// Mit dryRun wird nichts geändert. false bedeutet: Tabelle ungültig,
    /// Abbruch über progress, eine Gruppe überschreitet maxRows, oder die
    /// Reparatur schlug fehl — die Zeilen verletzen die Definition dann weiterhin.
    /// progress meldet den Bearbeitungsstand (Zeilen, Gesamtzeilen) und
    /// liefert true für Abbruch; state wird dabei als Objekt durchgereicht.
    /// true bei erfolgreicher bzw. für möglich befundener Reparatur.
    /// </summary>
    public static bool RepairUniques(Table? table, bool abortIfToMany, int maxRows, bool dryRun, ProgressDelegate? progress, object? state) {
        if (table is not { IsDisposed: false } tb) { return false; }

        var gesamt = tb.Row.Count;
        var bearbeitet = 0;
        if (progress?.Invoke(state, bearbeitet, gesamt) == true) { return false; }

        var repariert = false;
        try {
            foreach (var thisDef in tb.UniqueValues) {
                // Spalten der Definition; die Chunk-Spalte ergänzt DuplicateGroups selbst.
                var keyColumns = thisDef.KeyColumns.Where(c => c is { IsDisposed: false }).ToList();
                if (keyColumns.Count == 0) { continue; }

                foreach (var rows in DuplicateGroups(tb, keyColumns, null, true)) {
                    bearbeitet += rows.Count;
                    if (progress?.Invoke(state, Math.Min(bearbeitet, gesamt), gesamt) == true) { return false; }

                    if (rows.Count > maxRows) {
                        // Trockenlauf: abbrechen, damit der Aufrufer die Rückfrage stellen kann.
                        if (dryRun || abortIfToMany) { return false; }
                    }

                    if (dryRun) { continue; }

                    // Sammel-Reparatur: ChangeFlags.None hält jeden Einzel-Schritt ohne
                    // Journal und ohne Events; die Ansichten frischt ReloadViews einmalig auf.
                    repariert = true;
                    var error = tb.Row.Combine(rows, ChangeFlags.None).FailedReason;
                    if (string.IsNullOrEmpty(error)) { error = tb.Row.RemoveYoungest(rows, true, ChangeFlags.None).FailedReason; }

                    if (!string.IsNullOrEmpty(error)) { return false; }
                }
            }
        } finally {
            // Auch bei Abbruch oder Fehler: bereits ausgeführte Reparaturen sind
            // reale Änderungen; die Ansichten müssen den geänderten Stand zeigen.
            if (repariert) { tb.ReloadViews(); }
        }

        return true;
    }

    /// <summary>
    /// Liefert den Fehlergrund der Zeile; nach Ablauf der Sperrzeit wird der Eintrag entfernt.
    /// </summary>
    public static bool TryGetFailedReason(RowItem row, out string reason) {
        if (FailedRows.TryGetValue(row, out var entry)) {
            if (DateTime.UtcNow - entry.FailedUtc < TimeSpan.FromMinutes(FailedRowExpireMinutes)) {
                reason = entry.Reason;
                return true;
            }

            FailedRows.TryRemove(row, out _);
        }

        reason = string.Empty;
        return false;
    }

    public static string UniqueKeyValue() {
        var x = 9999;
        do {
            x += 1;
            if (x > 99999) { Develop.DebugError("Unique ID konnte nicht erzeugt werden"); }

            var unique = ("X" + DateTime.UtcNow.ToString("mm.fff", CultureInfo.InvariantCulture) + x.ToString5()).RemoveChars(Char_DateiSonderZeichen + ".");
            var ok = true;

            foreach (var thisfile in Table.AllInstances()) {
                var row = thisfile.Row[unique];
                if (row is { IsDisposed: false }) { ok = false; break; }
            }

            if (ok) { return unique; }
        } while (true);
    }

    public static OperationResult UniqueRow(FilterCollection filter, string coment) {
        if (filter.Table is not { IsDisposed: false } tb) { return OperationResult.Failed("Tabelle verworfen"); }

        if (filter.Count < 1) { return OperationResult.Failed("Kein Filter angekommen."); }

        var r = filter.Rows;

        if (r.Count > 10) {
            return OperationResult.Failed($"RowUnique gescheitert, da bereits zu viele Zeilen vorhanden sind: {filter.ReadableText()}");
        }

        if (r.Count == 0) {
            if (!tb.IsThisScriptOk(ScriptEventTypes.InitialValues, true)) { return OperationResult.Failed($"In der Tabelle '{tb.Caption}' sind die Skripte defekt"); }

            if (filter.HasFilterToLinkedCell()) { return OperationResult.Failed($"Es kann keine neue Zeile mit einen Zeiger auf LinkedCell erstellt werden."); }
        }

        if (r.Count > 1) {
            if (!tb.IsThisScriptOk(ScriptEventTypes.row_deleting, true)) { return OperationResult.Failed($"In der Tabelle '{tb.Caption}' sind die Skripte defekt"); }

            tb.Row.Combine(r, ChangeFlags.UserCommand);
            tb.Row.RemoveYoungest(r, true, ChangeFlags.UserCommand);

            r = filter.Rows;
            if (r.Count != 1) {
                return OperationResult.FailedRetryable($"RowUnique gescheitert, da bereits zu viele Zeilen vorhanden sind: {filter.ReadableText()}");
            }
            if (tb.Column.SysRowState is { IsDisposed: false } srs) {
                r[0].CellSet(srs, string.Empty, "'UniqueRow' Aufräumen mehrerer Zeilen.");
            }
        }

        RowItem? myRow;

        if (r.Count == 0) {
            if (filter.HasFilterToLinkedCell()) { return OperationResult.Failed($"Es kann keine neue Zeile mit einen Zeiger auf LinkedCell erstellt werden."); }
            var rg = tb.Row.Add([.. filter], coment);
            if (rg.Value is not RowItem ngr) { return rg; }
            if (!ngr.MatchesTo([.. filter])) { return OperationResult.Failed("RowUnique: InitialValues-Skript hat Zeile verändert, Filter passt nicht mehr"); }
            myRow = ngr;
        } else {
            myRow = r[0];
        }

        return new OperationResult(myRow);
    }

    public OperationResult Clear(string comment) {
        using var fc = new FilterCollection(Table, "rowcol clear");
        return Remove(fc.Rows, comment);
    }

    /// <summary>
    /// Alle Angegebenen Zeilen werden die gleichen Werte erhalten. Mit ChangeFlags.UserCommand
    /// erzeugen die Zellschreibzugriffe Journal-Einträge und Events.
    /// </summary>
    public OperationResult Combine(ICollection<RowItem> rows, ChangeFlags reason) {
        if (rows.Count < 2) { return OperationResult.SuccessFalse; }

        if (Table is not { IsDisposed: false } tb) { return OperationResult.Failed("Tabelle verworfen"); }

        #region Leere Werte befüllen

        foreach (var thisC in tb.Column) {

            #region neuen Wert zum Reinschreiben ermitteln (Wert)

            var wert = string.Empty;
            foreach (var thisR2 in rows) {
                if (thisR2.Table != tb) { return OperationResult.Failed("Tabellen inkonsistent"); }

                if (string.IsNullOrEmpty(wert)) { wert = thisR2.CellGetString(thisC); }
            }

            #endregion

            #region Wert in leere Zellen reinscheiben

            foreach (var thisR2 in rows) {
                if (string.IsNullOrEmpty(thisR2.CellGetString(thisC))) { thisR2.CellSet(thisC, wert, "Zeilenbereinigungs-Dialog", reason); }
            }

            #endregion
        }

        #endregion

        return OperationResult.SuccessTrue;
    }

    public RowItem? First() => this.FirstOrDefault(thisRowItem => thisRowItem is { IsDisposed: false });

    /// <summary>
    /// Erstellt eine neue Zeile inkl. Initialwerten aus den Filterkriterien. Nur IstGleich-Filter werden unterstützt.
    /// Kollidiert die Kombination mit einer Unique-Definition, wird die vorhandene Zeile zurückgegeben (Get-or-Create).
    /// Muss-Spalten (erste Spalte, Chunk- und Unique-Spalten) müssen per Filter gesetzt sein; leere Filterwerte sind erlaubt.
    /// </summary>
    public OperationResult Add(FilterItem[] filter, string comment) => Add(filter, comment, ChangeFlags.UserCommand);

    /// <summary>
    /// Nimmt eine Zeile auf; mit ChangeFlags.None bleibt die Aufnahme ohne Journal
    /// und ohne RowAdded-Event (Bulk-Import).
    /// </summary>
    public OperationResult Add(FilterItem[] filter, string comment, ChangeFlags reason) {
        if (IsDisposed || Table is not { IsDisposed: false } tb) { return OperationResult.Failed("Tabellen verworfen"); }

        foreach (var thisfi in filter) {
            if (thisfi.Table is not { IsDisposed: false } fiTb || fiTb != tb) {
                return OperationResult.Failed("Tabelle eines Filters stimmt nicht mit der aktuellen Tabelle überein.");
            }

            if (thisfi.Column?.Table is { IsDisposed: false } colTb && colTb != tb) {
                return OperationResult.Failed($"Spalte '{thisfi.Column.KeyName}' des Filters gehört zu einer anderen Tabelle.");
            }
        }

        var s = tb.NextRowKey();
        if (string.IsNullOrEmpty(s)) { return OperationResult.FailedRetryable("Fehler beim Zeilenschlüssel erstellen, Systeminterner Fehler"); }
        if (GetByKey(s) is not null) { return OperationResult.Failed("Schlüssel bereits belegt!"); }

        // Initialwerte aller Spalten einmalig ermitteln, Chunk-Spalte zuerst
        List<ColumnItem> orderedColumns = [.. tb.Column];
        if (tb.Column.ChunkValueColumn is { IsDisposed: false } spc) {
            orderedColumns.Remove(spc);
            orderedColumns.Insert(0, spc);
        }

        // Alle Spalten der Unique-Definitionen
        HashSet<ColumnItem> uniqueColumns = tb.Column.ColumnsUsedInUniqueDefinition();

        // Muss-Spalten: Erste Spalte, Chunk-Spalten und alle Spalten der Unique-Definitionen
        // müssen per Filter gesetzt sein, sonst kann die neue Zeile mit einer vorhandenen kollidieren.
        HashSet<ColumnItem> mustFilterColumns = [];
        foreach (var thisColumn in orderedColumns) {
            if (thisColumn is not { IsDisposed: false }) { continue; }
            if (thisColumn.IsFirst || thisColumn.Value_for_Chunk != ChunkType.None || uniqueColumns.Contains(thisColumn)) { mustFilterColumns.Add(thisColumn); }
        }

        Dictionary<ColumnItem, string?> initValues = new();
        foreach (var thisColumn in orderedColumns) {
            if (thisColumn is not { IsDisposed: false }) { continue; }
            initValues.Add(thisColumn, FilterCollection.InitValue(thisColumn, true, false, filter));
        }

        // Einmalige Prüfung: Der Filter muss gesetzt sein (null = Filter fehlt), leere Werte sind erlaubt.
        foreach (var thisColumn in mustFilterColumns) {
            if (initValues[thisColumn] is null) {
                return OperationResult.Failed($"Filter der Spalte '{thisColumn.KeyName}' der Tabelle '{tb.KeyName}' fehlt.");
            }
        }

        var chunkval = string.Empty;
        if (tb.Column.ChunkValueColumn is { IsDisposed: false } cvc) {
            chunkval = initValues[cvc] ?? string.Empty;

            var loadResult = tb.BeSureRowIsLoaded(chunkval, false);
            if (loadResult.IsFailed) {
                return OperationResult.FailedRetryable($"Chunk '{chunkval}' der Spalte '{cvc.KeyName}' der Tabelle '{tb.KeyName}' konnte nicht geladen werden:\r\n{loadResult.FailedReason}");
            }

            var f = tb.IsValueEditable(chunkval);
            if (!string.IsNullOrEmpty(f)) { return OperationResult.Failed($"Neue Zeilen nicht möglich: {f}"); }
        }

        var m = tb.IsNowNewRowPossible(chunkval, false);
        if (!string.IsNullOrEmpty(m)) { return OperationResult.Failed($"In der Tabelle sind keine neuen Zeilen möglich: {m}"); }

        var u = UserName;
        var d = DateTime.UtcNow;

        // Get-or-create: Kollidiert die neue Zeile mit einer Unique-Definition,
        // wird die vorhandene Zeile verwendet statt sie zu erzeugen und wieder zu entfernen.
        using var uniqueFilter = new FilterCollection(tb, "Unique Get-or-Create");
        foreach (var thisColumn in orderedColumns) {
            if (thisColumn is not { IsDisposed: false } || !uniqueColumns.Contains(thisColumn) ||
                initValues[thisColumn] is not { } fv) { continue; }
            uniqueFilter.Add(new FilterItem(thisColumn, FilterType.Istgleich, fv));
        }

        if (uniqueFilter.Count > 0 && uniqueFilter.Rows.Count > 0) {
            var existingRow = uniqueFilter.Rows[0];
            uniqueFilter.Dispose();
            return new OperationResult(existingRow);
        }
        uniqueFilter.Dispose();

        // Fehlerbehandlung für Zeilen-Erstellung
        var createResult = tb.Row.Add(s, reason, u, d, comment);
        if (createResult.IsFailed) { return OperationResult.FailedRetryable($"Erstellung fehlgeschlagen: {createResult.FailedReason}"); }

        if (GetByKey(s) is not { } nRow) { return OperationResult.FailedRetryable($"Erstellung fehlgeschlagen, Zeile nicht gefunden: {s}"); }

        // Sichere Setzung der Initial-Werte mit Fehlerbehandlung.
        // Die Chunk-Spalte zuletzt: Sie ist per ColumnsIncludingChunk in jeder
        // Unique-Definition — ein Chunk-Set mit noch leeren Unique-Spalten würde
        // fälschlich gegen bestehende Zeilen mit eben solchen Leer-Werten laufen.
        List<ColumnItem> setOrder = [.. orderedColumns.Where(c => c.Value_for_Chunk == ChunkType.None)];

        if (tb.Column.ChunkValueColumn is { IsDisposed: false } setChunkLast) { setOrder.Add(setChunkLast); }

        var initErrors = new List<string>();

        foreach (var thisColumn in setOrder) {
            if (thisColumn is not { IsDisposed: false } || initValues[thisColumn] is not { } val) { continue; }
            try {
                var cellResult = nRow.CellSet(thisColumn, val, "Initialwert neuer Zeile", reason);
                if (!string.IsNullOrEmpty(cellResult)) {
                    initErrors.Add($"Spalte {thisColumn.KeyName}: {cellResult}");
                }
            } catch (Exception ex) {
                initErrors.Add($"Spalte {thisColumn.KeyName}: Exception - {ex.Message}");
            }
        }

        // Bei kritischen Initialwert-Fehlern Zeile wieder löschen
        if (initErrors.Count > 0) {
            _ = Remove(nRow.KeyName, reason);
            return OperationResult.FailedRetryable($"Initialwert-Fehler: {string.Join("; ", initErrors)}");
        }

        // Benutzerdefinierte Sortierung: neue Zeile erhält höchste Nummer
        if (tb.Column.SysRowSortIndex is { IsDisposed: false } sortCol) {
            var maxIndex = 0;
            foreach (var thisRow in this) {
                if (thisRow is null || thisRow.IsDisposed || thisRow == nRow) { continue; }
                var v = thisRow.CellGetStringCore(sortCol);
                if (int.TryParse(v, out var iv) && iv > maxIndex) { maxIndex = iv; }
            }
            nRow.CellSet(sortCol, maxIndex + 1, "SortIndex neue Zeile", reason);
        }

        Develop.Message(ErrorType.DevelopInfo, tb, ImageCode.PlusZeichen, $"Neue Zeile erstellt: {tb.Caption}\\{nRow.ReadableText()}");

        tb.ExecuteScript(ScriptEventTypes.InitialValues, string.Empty, true, nRow, null, true, false, 0.1f);

        InvalidatedRowsManager.AddInvalidatedRow(nRow);

        return new OperationResult(nRow);
    }

    public RowItem? Add(string valueOfCellInFirstColumn, string comment) => Add(valueOfCellInFirstColumn, comment, ChangeFlags.UserCommand);

    /// <summary>
    /// Nimmt eine Zeile über den Wert der ersten Spalte auf; mit ChangeFlags.None bleibt
    /// die Aufnahme ohne Journal und ohne Events (Bulk-Import).
    /// </summary>
    public RowItem? Add(string valueOfCellInFirstColumn, string comment, ChangeFlags reason) {
        if (IsDisposed || Table is not { IsDisposed: false } tb) { return null; }

        if (tb.Column.First is not { IsDisposed: false } cf) { return null; }

        return Add([new FilterItem(cf, FilterType.Istgleich, valueOfCellInFirstColumn)], comment, reason).Value as RowItem;
    }

    public override RowItem? GetByKey(string? keyName) {
        if (Table is not { IsDisposed: false }) { return null; }

        return base.GetByKey(keyName);
    }

    public void InvalidateAllCheckData() {
        try {
            Parallel.ForEach(this, row => row.InvalidateCheckData());
        } catch {
            Develop.AbortAppIfStackOverflow();
            InvalidateAllCheckData();
        }

        // Thread-sicherer Ansatz: Snapshot erstellen und dann versuchen zu entfernen
        // ToArray() erstellt eine Kopie zum Zeitpunkt des Aufrufs
        // TryRemove ist atomar und gibt einfach false zurück wenn Key nicht mehr existiert
        foreach (var kvp in FailedRows.ToArray()) {
            if (kvp.Key.IsDisposed || kvp.Key.Table is null || kvp.Key.Table == Table) {
                FailedRows.TryRemove(kvp.Key, out _);
            }
        }
    }

    /// <summary>
    /// Liefert die nächste Zeile, die von dieser Instanz geprüft werden darf (aktualisieren oder initialisieren).
    /// Dringlichkeit zuerst: frisch geänderte Zeilen, dann neue Zeilen, dann übrige Aktualisierungen.
    /// Mit oldestTo wird danach die älteste fällige Zeile gesucht (Master darf übernehmen).
    /// </summary>
    /// <param name="oldestTo">True: Zusätzlich die älteste fällige Zeile zurückgeben, wenn keine dringende gefunden wurde.</param>
    public RowItem? NextRowToCheck(bool oldestTo) {
        if (Table is not { IsDisposed: false } tb) { return null; }

        if (!tb.CanDoValueChangedScript(false)) { return null; }

        RemoveExpiredFailedRows();

        var rowToCheck = FindQuickUpdate() ?? FindNewRow() ?? FindPendingUpdate();
        if (rowToCheck is not null) { return rowToCheck; }

        if (!oldestTo) { return null; }

        return FindOldestUpdate();
    }

    /// <summary>
    /// Stufe 1: Eigene, frisch geänderte Zeilen sofort nachführen — nichts hat Vorrang davor.
    /// </summary>
    private RowItem? FindQuickUpdate() {
        foreach (var thisRow in this) {
            if (thisRow is { IsDisposed: false } && thisRow.NeedsRowUpdate() && IsCheckable(thisRow, QuickUpdateMinutes, false, false)) { return thisRow; }
        }

        return null;
    }

    /// <summary>
    /// Stufe 2: Neue Zeilen initialisieren — eigene frische Zeilen sofort (Grace in IsMyRow), verwaiste übernimmt der Master.
    /// </summary>
    private RowItem? FindNewRow() {
        foreach (var thisRow in this) {
            if (thisRow is { IsDisposed: false } && thisRow.NeedsRowInitialization() && IsCheckable(thisRow, NewRowTolerance, true, false)) { return thisRow; }
        }

        return null;
    }

    /// <summary>
    /// Stufe 3: Übrige eigene Aktualisierungen; bei benutzerwirksamen Skripten sind Initialisierungs-Kandidaten ausgeschlossen.
    /// Das Fenster endet bewusst vor der Master-Übernahme (MyRowLost), damit Besitzer und Master sich nicht in die Quere kommen.
    /// </summary>
    private RowItem? FindPendingUpdate() {
        if (Table is not { IsDisposed: false } tb) { return null; }

        foreach (var thisRow in this) {
            if (thisRow is { IsDisposed: false } && thisRow.NeedsRowUpdate() && (!tb.ChangedScriptMayAffectUser || !thisRow.NeedsRowInitialization()) && IsCheckable(thisRow, Table.MyRowLost - 3, true, false)) { return thisRow; }
        }

        return null;
    }

    /// <summary>
    /// Stufe 4 (oldestTo): Die älteste fällige Zeile, benutzerunabhängig — Master übernimmt verwaiste Zeilen.
    /// Als einzige Stufe auch zu lang laufende Extended-Skripte (Ausnahme der Dauerbegrenzung).
    /// </summary>
    private RowItem? FindOldestUpdate() {
        if (Table is not { IsDisposed: false } tb) { return null; }

        if (tb.Column.SysRowState is not { IsDisposed: false } srs) { return null; }

        RowItem? foundRow = null;
        var oldest = new DateTime(2100, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        foreach (var thisRow in this) {
            if (thisRow is not { IsDisposed: false }) { continue; }

            // Älteste fällige Zeile suchen: Zustandsdatum vergleichen, Kriterien wie in Stufe 3, aber mit Extended-Erlaubnis
            var dateOfState = thisRow.CellGetDateTime(srs);
            if (dateOfState < oldest && thisRow.NeedsRowUpdate() && IsCheckable(thisRow, Table.MyRowLost - 3, true, true)) {
                oldest = dateOfState;
                foundRow = thisRow;
            }
        }

        return foundRow;
    }

    /// <summary>
    /// Gemeinsame Kriterien aller Stufen: keine Fehlersperre, Besitz und Zeitfenster passen, Skript wäre nicht zu lang.
    /// allowExtended: Nur Stufe 4 (oldestTo) darf zu lang laufende Extended-Skripte ausführen.
    /// </summary>
    private static bool IsCheckable(RowItem row, double maxMinutes, bool masterToo, bool allowExtended) {
        return !FailedRows.ContainsKey(row) && row.IsMyRow(maxMinutes, masterToo) && (allowExtended || !WouldRunExtendedScript(row));
    }

    /// <summary>
    /// True, wenn die Zeile das value_changed-Skript im erweiterten Modus ausführen würde —
    /// für automatische Verarbeitung zu lang. NextRowToCheck und InvalidatedRowsManager überspringen diese Zeilen.
    /// </summary>
    internal static bool WouldRunExtendedScript(RowItem row) {
        if (row.Table is not { IsDisposed: false } tb) { return false; }

        // Nur ein einziges value_changed-Skript kann bewertet werden; sonst gilt als unkritisch
        var valueChanged = tb.EventScript.Get(ScriptEventTypes.value_changed);
        if (valueChanged.Count != 1 || valueChanged[0] is not { IsDisposed: false } sc) { return false; }

        // MaxDurationMs = 0 bedeutet unbegrenzt
        if (Script.MaxDurationMs == 0 || sc.StoppedTimeCount <= 20 || sc.AverageRunTime <= Script.MaxDurationMs) { return false; }

        // Gleiche Extended-Entscheidung wie RowItem.UpdateRow -> Table.ExecuteScript in der Produktivphase
        return row.NeedsRowInitialization() || !sc.MayAffectUser;
    }

    public OperationResult Remove(FilterItem fi, string comment) => Remove(FilterCollection.CalculateFilteredRows(Table, false, fi), comment);

    public OperationResult RemoveObsoleteRows(IEnumerable<RowItem> posssibleObsoelte, HashSet<string> stillused) {
        if (IsDisposed || Table is not { IsDisposed: false } tb) { return OperationResult.Failed("Tabelle verworfen"); }

        var rowsToRemove = posssibleObsoelte.Where(r => !r.IsDisposed && !stillused.Contains(r.KeyName)).ToList();
        if (rowsToRemove.Count > 0) {
            foreach (var row in rowsToRemove) {
                Remove(row.KeyName, ChangeFlags.IgnoreFreeze);
            }

            tb.Cell.RemoveOrphans();
        }

        return OperationResult.Success;
    }

    //    var x = (from thisrowitem in _internal.Values where thisrowitem is not null let d = thisrowitem.CellGetDateTime(src) where DateTime.UtcNow.Subtract(d).TotalHours > inHours select thisrowitem).ToList();
    //    //foreach (var thisrowitem in _Internal.Values)
    //    //{
    //    //    if (thisrowitem is not null)
    //    //    {
    //    //        var D = thisrowitem.CellGetDateTime(table.Column.SysRowCreateDate());
    //    //        if (DateTime.UtcNow.Subtract(D).TotalHours > InHours) { x.Add(thisrowitem.KeyName); }
    //    //    }
    //    //}
    //    if (x.Count == 0) { return false; }
    //    foreach (var thisKey in x) {
    //        Remove(thisKey, comment);
    //    }
    //    return true;
    //}
    /// <summary>
    /// Löscht die Jüngste Zeile
    /// </summary>
    /// <param name="rows"></param>
    /// <param name="reduceToOne"></param>
    public OperationResult RemoveYoungest(ICollection<RowItem> rows, bool reduceToOne, ChangeFlags reason) {
        if (Table is not { IsDisposed: false } tb) { return OperationResult.Failed("Tabelle verworfen"); }

        var l = rows.Distinct().ToList();

        if (l.Count < 2) { return OperationResult.SuccessFalse; }

        #region Jüngste löschen

        var toDel = l[0];

        if (tb.Column.SysRowCreateDate is { } srcd) {
            foreach (var thisR2 in l) {
                // Jüngste Zeile = höchstes Erstelldatum. Subtrahieren wir toDel von thisR2
                // und das Ergebnis ist > 0, ist thisR2 jünger und wird zur neuen Lösch-Zeile.
                if (thisR2.CellGetDateTime(srcd).Subtract(toDel.CellGetDateTime(srcd)).TotalDays > 0) {
                    toDel = thisR2;
                }
            }
        }

        var f = tb.Row.Remove(toDel.KeyName, reason);
        if (f.IsFailed) { return f; }

        if (reduceToOne) {
            l.Remove(toDel);
            if (l.Count > 1) { RemoveYoungest(l, true, reason); }
        }

        return OperationResult.SuccessTrue;

        #endregion
    }

    public OperationResult UniqueRow(string value, string comment) {
        if (string.IsNullOrWhiteSpace(value)) { return OperationResult.Failed("Kein Initialwert angekommen"); }

        if (Table is not { IsDisposed: false } tb) { return OperationResult.Failed("Tabelle verworfen"); }

        if (tb.Column.First is not { IsDisposed: false } co) { return OperationResult.Failed("Spalte nicht vorhanden"); }

        using var fic = new FilterCollection(tb, "UnqiueRow");

        var fi = new FilterItem(co, FilterType.Istgleich_GroßKleinEgal, value);

        fic.Add(fi);

        return UniqueRow(fic, comment);
    }

    /// <summary>
    /// Prüft, ob die Zeile in allen Spalten exakt die gegebenen Werte hat;
    /// leere Werte zählen als Treffer.
    /// </summary>
    internal static bool RowMatchesValues(RowItem row, List<ColumnItem> columns, List<string> values, bool ignoreCase) {
        var comparison = ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        for (var i = 0; i < columns.Count; i++) {
            if (!string.Equals(row.CellGetStringCore(columns[i]), values[i], comparison)) { return false; }
        }
        return true;
    }

    internal void CopyTo(RowCollection target) {
        if (target.Table is not { IsDisposed: false } tb) { return; }
        if (ReferenceEquals(this, target)) { return; }

        // Bulk-Vorgang: Keine SortIndex-Rückungen und keine Events pro Einzelzeile —
        // ohne das wäre jede Löschung eine O(n)-Rückung und jede Rückung eine
        // O(n)-Kettenreaktion (bei großen Tabellen Stunden). Die Quelle liefert
        // vollständige Nummern und wird zellenweise im Speicher übernommen.
        foreach (var oldRow in target.ToList()) {
            if (oldRow is { IsDisposed: false }) { _ = target.Remove(oldRow.KeyName, ChangeFlags.None); }
        }

        try {
            foreach (var sourceRow in this) {
                if (sourceRow is not { IsDisposed: false }) { continue; }

                // Original-Key übernehmen: Die Ziel-Collection ist zuvor geleert worden,
                // neue Timestamp-Keys würden die Row-Reihenfolge und die RowKey-Bezüge
                // der Undo-History verfälschen.
                var targetRow = new RowItem(tb, sourceRow.KeyName);
                if (!target.Add(targetRow, ChangeFlags.None)) {
                    targetRow.Dispose();
                    continue;
                }

                sourceRow.CopyTo(targetRow, tb.Column);
            }
        } finally {
            tb.ReloadViews();
        }
    }

    /// <summary>
    /// Fügt eine neue Zeile mit dem Schlüssel hinzu: Fragment-Journal der Zeile,
    /// Systemspalten-Pflege und Events (UserCommand).
    /// </summary>
    internal OperationResult Add(string rowkey, ChangeFlags reason, string? user, DateTime? datetimeutc, string comment) {
        if (IsDisposed || Table is not { IsDisposed: false } tb) { return OperationResult.Failed("Tabelle verworfen"); }

        var row = GetByKey(rowkey);

        if (row is { IsDisposed: false }) { return OperationResult.SuccessFalse; }

        row = new RowItem(tb, rowkey);

        if (!Add(row, reason)) { return OperationResult.Failed("Hinzufügen fehlgeschlagen."); }

        if (reason.HasFlag(ChangeFlags.UserCommand)) {
            OnRowAdded(new RowEventArgs(row));
        }

        if (user is not null && datetimeutc is { } dt && reason.HasFlag(ChangeFlags.UserCommand)) {
            if (tb.Column.SysRowCreator is { IsDisposed: false } src) { row.CellSetInMemory(src, user, string.Empty, reason); }
            if (tb.Column.SysRowCreateDate is { IsDisposed: false } scd) { row.CellSetInMemory(scd, dt.ToString5(), string.Empty, reason); }
            if (tb.Column.SysRowCreateComment is { IsDisposed: false } srcc) { row.CellSetInMemory(srcc, comment, string.Empty, reason); }
            if (tb.Column.SysLocked is { IsDisposed: false } sl) { row.CellSetInMemory(sl, false.ToPlusMinus(), string.Empty, reason); }
            if (tb.Column.SysCorrect is { IsDisposed: false } sc) { row.CellSetInMemory(sc, true.ToPlusMinus(), string.Empty, reason); }
            if (tb.Column.SysRowKey is { IsDisposed: false } srk) { row.CellSetInMemory(srk, rowkey, string.Empty, reason); }
        }

        return OperationResult.SuccessTrue;
    }

    /// <summary>
    /// Entfernt die Zeile mit dem Schlüssel: Zellen leeren, row_deleting-Skript,
    /// Events (UserCommand) und Sortier-Lücke schließen.
    /// </summary>
    internal OperationResult Remove(string rowkey, ChangeFlags reason) {
        if (IsDisposed || Table is not { IsDisposed: false } tb) { return OperationResult.Failed("Tabelle verworfen"); }

        var row = GetByKey(rowkey);
        if (row is null) { return OperationResult.Failed("Zeile nicht gefunden!"); }

        var sortOld = tb.Column.SysRowSortIndex is { IsDisposed: false } sortCol
            ? row.CellGetStringCore(sortCol)
            : string.Empty;

        if (reason.HasFlag(ChangeFlags.UserCommand)) { OnRowRemoving(new RowEventArgs(row)); }

        if (reason.HasFlag(ChangeFlags.UserCommand)) {
            tb.ExecuteScript(ScriptEventTypes.row_deleting, string.Empty, true, row, null, true, false, 3);
        }

        foreach (var thisColumn in tb.Column) {
            if (thisColumn is not null) {
                row.CellSetInMemory(thisColumn, string.Empty, string.Empty, reason);
            }
        }

        // Das Entfernen übernimmt die KeyedItemCollection.
        if (!base.Remove(row.KeyName, reason)) { return OperationResult.Failed("Löschen nicht erfolgreich"); }

        row.Dispose();

        // Benutzerdefinierte Sortierung: die Lücke der gelöschten Zeile schließen.
        // Nur benutzerinitiierte Entfernungen rücken nach — bei Bulk-Vorgängen
        // (ChangeFlags.None) entfällt die Rückung, der Aufrufer übernimmt die
        // vollständigen Nummern der Quelle.
        if (!string.IsNullOrEmpty(sortOld) && reason.HasFlag(ChangeFlags.UserCommand)) {
            tb.NormalizeSortIndexRows(null, sortOld, string.Empty, "Zeile gelöscht");
        }

        if (reason.HasFlag(ChangeFlags.UserCommand)) { OnRowRemoved(new RowEventArgs(row)); }
        return OperationResult.SuccessTrue;
    }

    /// <summary>
    /// Liefert alle aktiven Tabellen absteigend nach LastUsedDate. Wird die Instanz-Liste
    /// während des Kopierens geändert, wird der Vorgang maximal dreimal wiederholt.
    /// </summary>
    private static List<Table> GetTablesByLastUse() {
        for (var attempt = 0; attempt < 3; attempt++) {
            try {
                return Table.AllInstances().Where(x => x is not null).OrderByDescending(eintrag => eintrag.LastUsedDate).ToList();
            } catch {
                // Liste wurde während des Kopierens modifiziert — erneuter Versuch
            }
        }
        return [];
    }

    private static void PendingWorker_DoWork(object? sender, DoWorkEventArgs e) {
        if (e.Argument is not RowItem { IsDisposed: false } r) { return; }
        if (Table.ExecutingScriptThreadsAnyTable.Count > 0) { return; }

        r.Table?.ExecuteScript(ScriptEventTypes.value_changed_extra_thread, string.Empty, true, r, null, true, false, 10);
    }

    private static void PendingWorker_RunWorkerCompleted(object? sender, RunWorkerCompletedEventArgs e) {
        if (sender is BackgroundWorker bw) { Pendingworker.Remove(bw); }
    }

    private void _table_Disposed(object? sender, System.EventArgs e) => Dispose();

    protected override void Dispose(bool disposing) {
        if (IsDisposed) { return; }

        if (disposing) {
            Table = null;
            RowAdded = null;
            RowChecked = null;
            RowRemoved = null;
            RowRemoving = null;
        }

        base.Dispose(disposing);
    }

    private void OnRowAdded(RowEventArgs e) {
        e.Row.RowChecked += OnRowChecked;
        RowAdded?.Invoke(this, e);
    }

    private void OnRowChecked(object? sender, RowPrepareFormulaEventArgs e) => RowChecked?.Invoke(this, e);

    private void OnRowRemoved(RowEventArgs e) => RowRemoved?.Invoke(this, e);

    private void OnRowRemoving(RowEventArgs e) {
        e.Row.RowChecked -= OnRowChecked;
        RowRemoving?.Invoke(this, e);
    }

    #endregion

    #region FragmentChanged

    /// <summary>
    /// Schreibt alle Zeilen als Liste nach RowKey sortiert: ein ItemList-Satz,
    /// darunter je Zeile ein ItemAdd-Kopf („KeyName|TypeName“) und der
    /// Zeilen-Block (RowKey zuerst).
    /// </summary>
    public override bool SerializeCore(Stream stream, int depth) {
        if (IsDisposed) { return true; }

        List<RowItem> saveRows = ToList();
        saveRows.RemoveAll(row => row is not { IsDisposed: false });

        return FragmentRecord.Append(stream, depth, FragmentTagType.ItemList, saveRows);
    }

    /// <summary>
    /// Reicht eine Zeilen-Änderung eine Ebene höher und stempelt zuvor den Chunk
    /// der betroffenen Zeile als zuletzt verwendet.
    /// </summary>
    public override void ChildFragmentChanged(object? sender, FragmentChangedEventArgs e) {
        if (IsDisposed) { return; }

        if (Table is { IsDisposed: false } tb && GetByKey(FragmentChangedEventArgs.SenderKey(sender)) is { IsDisposed: false } row) {
            tb.TouchChunk(row.ChunkValue);
        }

        base.ChildFragmentChanged(sender, e);
    }

    /// <summary>
    /// Stempelt den Chunk der neuen Zeile als zuletzt verwendet und reicht die
    /// Aufnahme eine Ebene höher.
    /// </summary>
    protected override void OnItemAdded(RowItem item, ChangeFlags reason) {
        if (Table is { IsDisposed: false } tb && item is { IsDisposed: false }) { tb.TouchChunk(item.ChunkValue); }

        base.OnItemAdded(item, reason);
    }

    /// <summary>
    /// Liefert die Zeile des benannten RowKeys; fehlende Zeilen werden angelegt.
    /// </summary>
    public RowItem? RowCreateOrGet(string keyName) {
        if (Table is not { IsDisposed: false } tb) { return null; }

        if (GetByKey(keyName) is { IsDisposed: false } row) { return row; }

        return tb.Row.Add(keyName, ChangeFlags.IgnoreFreeze, null, null, string.Empty).IsFailed
            ? null
            : GetByKey(keyName);
    }

    /// <summary>
    /// Übernimmt ein Journal-Add-Blatt: die Zeile wird anhand des Schlüssels
    /// (Blatt-Inhalt bzw. Nav-Schlüssel) still angelegt; ihre Zellen tragen die
    /// Property-Blätter.
    /// </summary>
    protected override bool ApplyItemAdd(string keyName, string typeName) {
        if (RowCreateOrGet(keyName) is not null) { return true; }

        // Zeile momentan nicht anlegbar (z. B. Rest-Item mit gleichem Schlüssel oder
        // laufender Umbau): den Add-Blattkopf konsumieren statt den Replay abzubrechen —
        // die Zell-Blätter laufen über ihre Nav-Schlüssel und werden mit diesen mitgeskippt;
        // der nächste Refresh-Zyklus spielt den Eintrag erneut ein (idempotent).
        Develop.Diagnose("RowApplyItemAdd", $"Zeile '{keyName}' nicht anlegbar — Add-Blatt übersprungen. Stack: {Develop.DiagStack()}");
        return true;
    }

    /// <summary>
    /// Übernimmt den Quell-Stand einer Zeile nur zellweise, ohne neuere Eigenwerte
    /// durch ältere Quellwerte zu ersetzen: Eine veraltete Chunk-Datei (z. B. der
    /// leere Erstanlage-Stand) darf Zellwerte, die nach ihrem Schreiben über das
    /// Journal eingespielt wurden, nicht löschen. Leere Quellzellen überschreiben
    /// deshalb keine gefüllten Eigenzellen; ein Voll-Snapshot ohne Wert kann nicht
    /// zwischen „geleert" und „noch nie geschrieben" unterscheiden.
    /// </summary>
    protected override string UpdateExistingItem(RowItem existing, RowItem quelle) {
        if (Table is not { IsDisposed: false } tb || quelle.Table is not { IsDisposed: false } qt) { return existing.Update(quelle); }

        foreach (var sourceColumn in qt.Column) {
            if (sourceColumn is not { IsDisposed: false } || tb.Column[sourceColumn.KeyName] is not { IsDisposed: false } targetColumn) { continue; }

            var quellWert = quelle.CellGetString(sourceColumn);

            if (quellWert is not { Length: > 0 } && existing.CellGetStringCore(targetColumn) is { Length: > 0 }) {
                Develop.Diagnose("UpdateExistingItem", $"Zeile {existing.KeyName}, Spalte {targetColumn.KeyName}: Quellwert leer, Eigenwert behalten.");
                continue;
            }

            var error = existing.CellSet(targetColumn, quellWert, "Update aus Chunk-Datei");

            if (error is { Length: > 0 }) {
                // Konflikt beim Einspielen (z. B. Unique-Konflikt, zwischenzeitlich
                // gelöschte Spalte): Eigenwert behalten und den Merge fortsetzen — ein
                // Abbruch würde den kompletten Chunk-Merge verwerfen; der nächste
                // Snapshot gleicht den Stand erneut ab.
                Develop.Diagnose("UpdateExistingItem", $"Zeile {existing.KeyName}, Spalte {targetColumn.KeyName}: Quellwert nicht übernehmbar ({error}).");
            }
        }

        return string.Empty;
    }

    /// <summary>
    /// Liefert die Zeile zum RowKey des ItemAdd-Kopfs einer Zeilen-Liste;
    /// fehlende Zeilen werden angelegt.
    /// </summary>
    protected override RowItem? CreateItem(FragmentRecord first) => RowCreateOrGet(first.KeyNameContent);

    #endregion
}