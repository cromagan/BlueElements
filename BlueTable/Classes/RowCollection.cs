// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueScript.Classes;
using BlueTable.EventArgs;
using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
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
    public static string GetNameOf(ReadOnlySpan<FragmentRecord> path) => CollectionNameOf(path, RowItem.GetNameOf);

    #region Fields

    /// <summary>
    /// Minuten-Fenster der Stufe 1: frisch geänderte eigene Zeilen werden vorrangig nachgeführt.
    /// </summary>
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

    /// <summary>
    /// Die Sammlung ist einsatzbereit, solange die Tabelle lebt.
    /// </summary>
    protected override bool IsUsable => Table is { IsDisposed: false };

    /// <summary>
    /// Entfernte Zeilen werden verworfen.
    /// </summary>
    protected override bool DisposeOnRemove => true;

    #endregion

    #region Events

    public event EventHandler<RowPrepareFormulaEventArgs>? RowChecked;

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

    /// <summary>
    /// Die zugehörige Tabelle.
    /// </summary>
    public Table? Table {
        get;
        private set => field = this.BindTable(field, value);
    }

    internal List<RowItem> MatchingRows(FilterItem[] filter, bool firstOnly) {
        if (Table is not { IsDisposed: false } tb) { return []; }
        if (filter.Length == 0) {
            if (!firstOnly) { return Items(); }
            return Snapshot(useOrder: true) is [var first, ..] ? [first] : [];
        }

        foreach (var fi in filter) {
            if (fi.FilterType == FilterType.AlwaysFalse) { return []; }
            if (fi.FilterType != FilterType.RowKey) { continue; }

            // Der Schlüssel grenzt nur die Kandidaten ein. Alle Filter gelten weiterhin.
            if (fi.SearchValue.Count != 1 || GetByKey(fi.SearchValue[0]) is not { } row) { return []; }
            return row.MatchesTo(filter) ? [row] : [];
        }

        var prepared = new (ColumnItem? Column, FilterType Type, ReadOnlyCollection<string> Values, Predicate<string>[]? Compare)[filter.Length];
        for (var i = 0; i < filter.Length; i++) {
            var fi = filter[i];
            if (fi.Table != tb || !fi.IsOk()) { return []; }
            var column = fi.Column;
            if (column is { IsDisposed: true }) { return []; }
            var values = FilterItem.ResolveVariables(fi.SearchValue, column is null);
            var typ = fi.FilterType & ~(FilterType.GroßKleinEgal | FilterType.UND | FilterType.ODER | FilterType.MultiRowIgnorieren);
            Predicate<string>[]? compare = null;
            if (typ is FilterType.Between or FilterType.GrößerAls or FilterType.KleinerAls) {
                compare = new Predicate<string>[values.Count];
                for (var j = 0; j < values.Count; j++) { compare[j] = RowItem.PrepareComparison(typ, values[j]); }
            }
            prepared[i] = (column, fi.FilterType, values, compare);
        }

        bool Matches(RowItem row) {
            if (row.IsDisposed || row.Table != tb) { return false; }
            for (var i = 0; i < prepared.Length; i++) {
                ref readonly var fi = ref prepared[i];
                if (fi.Column is { IsDisposed: true } || !row.MatchesTo(fi.Column, fi.Type, fi.Values, fi.Compare)) {
                    return false;
                }
            }
            return true;
        }

        var items = Snapshot(useOrder: true);
        if (!firstOnly) {
            if (items.Count >= 4096) { return items.AsParallel().AsUnordered().Where(Matches).ToList(); }
            return items.Where(Matches).ToList();
        }

        for (var i = 0; i < items.Count; i++) {
            var row = items[i];
            if (Matches(row)) { return [row]; }
        }
        return [];
    }

    #endregion

    #region Indexers

    /// <summary>
    /// Durchsucht die erste (interne) Spalte der Tabelle nach dem hier angegebenen Primärschlüssel.
    /// </summary>
    /// <returns>Die Zeile, dessen erste Spalte den Primärschlüssel enthält oder - falls nicht gefunden - NULL.</returns>
    public RowItem? ByFirstColumn(string primärSchlüssel) {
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

    /// <summary>
    /// Liefert die erste Zeile, auf die der Filter zutrifft.
    /// </summary>
    public RowItem? ByFilter(params FilterItem[] filter) {
        if (Table is not { IsDisposed: false } tb || FilterCollection.LoadFilterChunk(tb, false, filter).IsFailed) { return null; }
        return MatchingRows(filter, true).FirstOrDefault();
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
    /// Gruppiert gleiche Werte einschließlich leerer Zellen und der Chunk-Spalte.
    /// Die erste Zeile jeder Gruppe bestimmt die Reihenfolge, rows begrenzt die Ausgabe.
    /// ignoreCase erlaubt unterschiedliche Groß- und Kleinschreibung.
    /// </summary>
    public static IEnumerable<List<RowItem>> DuplicateGroups(Table? table, List<ColumnItem> columns, IEnumerable<RowItem>? rows, bool ignoreCase) {
        if (table is not { IsDisposed: false } tb) { yield break; }

        var cols = columns.Where(c => c is { IsDisposed: false }).ToList();
        if (cols.Count == 0) { yield break; }
        cols = ColumnCollection.ColumnsIncludingChunk(tb, cols);

        var allowed = rows?.ToHashSet();
        if (allowed is { Count: < 2 }) { yield break; }

        // Die erste Zeile bestimmt die Reihenfolge, die zweite benötigt eine Liste.
        var groups = new Dictionary<string, (RowItem? First, List<RowItem>? Rows)>(ignoreCase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        var builder = cols.Count > 1 ? new StringBuilder() : null;
        foreach (var thisR in tb.Row) {
            if (thisR.IsDisposed) { continue; }

            string key;
            if (builder is null) {
                key = thisR.CellGetStringCore(cols[0]);
            } else {
                // Längen trennen die Werte auch dann eindeutig, wenn sie das Trennzeichen enthalten.
                builder.Clear();
                foreach (var column in cols) {
                    var value = thisR.CellGetStringCore(column);
                    builder.Append(value.Length).Append(KeySeparator).Append(value);
                }
                key = builder.ToString();
            }

            ref var group = ref CollectionsMarshal.GetValueRefOrAddDefault(groups, key, out _);
            if (allowed is not null && !allowed.Contains(thisR)) { continue; }
            if (group.First is null) {
                group.First = thisR;
            } else {
                (group.Rows ??= [group.First]).Add(thisR);
            }
        }

        foreach (var group in groups.Values) {
            if (group.Rows is { } duplicates) { yield return duplicates; }
        }
    }

    /// <summary>
    /// Chunk-Wert einer nicht durchgerechneten Zeile, die nur an fehlenden
    /// Chunk-Schreibrechten scheitert; leer, wenn keine vorliegt. Der gemerkte
    /// Wert verfällt, sobald die Rechte gehalten werden, und wird neu gesucht.
    /// </summary>
    public string ChunkNeedingWriteRights {
        get {
            if (field is { Length: > 0 } gemerkt && Table is { IsDisposed: false } t && t.HasChunkWriteRights(gemerkt)) {
                field = string.Empty;
            }

            if (field is { Length: > 0 }) { return field; }

            field = FindChunkNeedingWriteRights();
            return field;
        }
    } = string.Empty;

    /// <summary>
    /// Sucht den Chunk-Wert der ersten nicht durchgerechneten Zeile, deren Chunk
    /// keine Schreibrechte hält. Liefert leer, wenn keine vorliegt oder die Tabelle
    /// nicht gechunkt ist.
    /// </summary>
    private string FindChunkNeedingWriteRights() {
        if (IsDisposed || Table is not { IsDisposed: false } tb || !tb.IsChunked) { return string.Empty; }

        if (tb.Column.ChunkValueColumn is not { IsDisposed: false } chunkSpalte) { return string.Empty; }

        foreach (var row in this) {
            if (row is not { IsDisposed: false } || !row.NeedsRowUpdate()) { continue; }

            // Zu lang laufende Skripte werden nie automatisch verarbeitet —
            // für ihre Chunks dürfen keine Rechte angefordert werden.
            if (WouldRunExtendedScript(row)) { continue; }

            var chunkWert = row.CellGetString(chunkSpalte);

            if (!tb.HasChunkWriteRights(chunkWert)) { return chunkWert; }
        }

        return string.Empty;
    }

    /// <summary>
    /// Arbeitet zentral alle veralteten Zeilen aller Tabellen ab (SYS_ROWSTATE älter als die Skript-Version):
    /// Pro Zeile läuft die komplette Datenüberprüfung inkl. Fehlerprüfung (UpdateRow).
    /// Bricht bei Benutzeraktivität oder nach Zeitlimit ab, solange AllowProcessingAborts true ist.
    /// </summary>
    public static void ExecuteValueChangedEvent() {
        // Lock-freie Implementierung mit Interlocked für bessere Performance und Deadlock-Vermeidung
        if (Interlocked.CompareExchange(ref _executingchangedrows, 1, 0) != 0) {
            return; // Bereits in Ausführung
        }

        try {
            var l = GetTablesByLastUse();

            if (l.Count == 0) { return; }
            var tim = Stopwatch.StartNew();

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

                if (!tbl.CanDoValueChangedScript(true)) { break; }

                var f = tbl.ExternalAbortScriptReasonExtended();

                if (!string.IsNullOrEmpty(f)) { break; }

                if (Table.ExecutingScriptThreadsAnyTable.Count > 0) { break; }

                // Andere Threads (z. B. InvalidatedRowsManager) können die Zeile inzwischen bereits abgearbeitet haben
                if (!row.NeedsRowUpdate()) { continue; }

                var feedback = row.UpdateRow(true, "Allgemeines Update (User Idle)");

                if (feedback.Failed) {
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
            List<Table> allfiles = Table.AllInstances();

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
                        if (!tb.CanDoValueChangedScript(false)) { continue; }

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

                // Sammel-Reparatur: Jeder Schritt läuft über die volle Pipeline
                // (Journal-Sätze, Events, Systemspalten) — nur so landet der
                // reparierte Stand als Fragment auf der Platte. Mit ChangeFlags.None
                // gäbe es keine Journal-Sätze und der reparierte Stand wäre bei
                // Tabellen ohne Chunks nach dem Neustart verloren. Die Ansichten
                // frischen die Ereignisse je Schritt selbst auf.
                var error = tb.Row.Combine(rows, ChangeFlags.UserCommand).FailedReason;
                if (string.IsNullOrEmpty(error)) { error = tb.Row.RemoveYoungest(rows, true, ChangeFlags.UserCommand, "Duplikate bereinigt").FailedReason; }

                if (!string.IsNullOrEmpty(error)) { return false; }
            }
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
                var row = thisfile.Row.ByFirstColumn(unique);
                if (row is { IsDisposed: false }) { ok = false; break; }
            }

            if (ok) { return unique; }
        } while (true);
    }

    public static OperationResult UniqueRow(FilterCollection filter, string coment) {
        if (filter.Table is not { IsDisposed: false } tb) { return OperationResult.Failed("Tabelle verworfen"); }

        if (filter.Count < 1) { return OperationResult.Failed("Kein Filter angekommen."); }

        if (filter.HasAlwaysFalse() || !filter.IsOk()) { return OperationResult.Failed("Ungültiger Filter für RowUnique."); }
        var load = filter.EnsureRowsCalculated(false, out var r);
        if (load.IsFailed) { return load; }

        if (r.Count > 10) {
            return OperationResult.Failed($"RowUnique gescheitert, da bereits zu viele Zeilen vorhanden sind: {filter.ReadableText()}");
        }

        if (r.Count == 0) {
            if (!tb.IsThisScriptOk(ScriptEventTypes.InitialValues, true)) { return OperationResult.Failed($"In der Tabelle '{tb.Caption}' sind die Skripte defekt"); }

            if (filter.HasFilterToLinkedCell()) { return OperationResult.Failed($"Es kann keine neue Zeile mit einen Zeiger auf LinkedCell erstellt werden."); }
        }

        if (r.Count > 1) {
            if (!tb.IsThisScriptOk(ScriptEventTypes.row_deleting, true)) { return OperationResult.Failed($"In der Tabelle '{tb.Caption}' sind die Skripte defekt"); }

            var combined = tb.Row.Combine(r, ChangeFlags.UserCommand);
            if (combined.IsFailed) { return combined; }
            load = filter.EnsureRowsCalculated(false, out var current);
            if (load.IsFailed) { return load; }
            if (filter.Table != tb || !ReferenceEquals(current, r)) { return OperationResult.FailedRetryable("Die gefilterten Zeilen wurden geändert."); }
            var removed = tb.Row.RemoveYoungest(r, true, ChangeFlags.UserCommand, coment);
            if (removed.IsFailed) { return removed; }

            load = filter.EnsureRowsCalculated(false, out r);
            if (load.IsFailed) { return load; }
            if (r.Count != 1) {
                return OperationResult.FailedRetryable($"RowUnique gescheitert, da bereits zu viele Zeilen vorhanden sind: {filter.ReadableText()}");
            }
            if (tb.Column.SysRowState is { IsDisposed: false } srs) {
                if (r[0].CellSet(srs, string.Empty, "'UniqueRow' Aufräumen mehrerer Zeilen.") is { Length: > 0 } error) {
                    return OperationResult.Failed(error);
                }
            }
        }

        RowItem? myRow;

        if (r.Count == 0) {
            FilterItem[] criteria = [.. filter];
            if (criteria.Length == 0) { return OperationResult.Failed("Kein Filter angekommen."); }
            if (filter.Table != tb || !ReferenceEquals(filter.Rows, r)) { return OperationResult.FailedRetryable("Die gefilterten Zeilen wurden geändert."); }
            var rg = tb.Row.Add(criteria, coment);
            if (rg.Value is not RowItem ngr) { return rg; }
            if (!ngr.MatchesTo(criteria)) { return OperationResult.Failed("RowUnique: InitialValues-Skript hat Zeile verändert, Filter passt nicht mehr"); }
            myRow = ngr;
        } else {
            myRow = r[0];
        }

        return new OperationResult(myRow);
    }

    /// <summary>
    /// Füllt leere Zellen mit dem ersten vorhandenen Wert und meldet Schreibfehler.
    /// </summary>
    public OperationResult Combine(ICollection<RowItem> rows, ChangeFlags reason) {
        if (rows.Count < 2) { return OperationResult.SuccessFalse; }
        if (Table is not { IsDisposed: false } tb) { return OperationResult.Failed("Tabelle verworfen"); }

        var chunks = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in rows) {
            if (row.Table != tb || row.IsDisposed || !Contains(row)) { return OperationResult.Failed("Tabellen inkonsistent"); }
            if (reason.HasFlag(ChangeFlags.UserCommand) && chunks.Add(row.ChunkValue) && tb.IsValueEditable(row.ChunkValue) is { Length: > 0 } error) {
                return OperationResult.Failed(error);
            }
        }

        #region Leere Werte befüllen

        foreach (var thisC in tb.Column) {
            if (thisC.IsDisposed || thisC.IsSystemColumn()) { continue; }

            #region Ersten vorhandenen Wert ermitteln

            var wert = string.Empty;
            var hasEmpty = false;
            foreach (var thisR2 in rows) {
                var value = thisR2.CellGetStringCore(thisC);
                if (value.Length == 0) { hasEmpty = true; }
                if (wert.Length == 0) { wert = value; }
                if (hasEmpty && wert.Length > 0) { break; }
            }

            #endregion

            if (!hasEmpty || wert.Length == 0) { continue; }

            #region Wert in leere Zellen schreiben

            foreach (var thisR2 in rows) {
                if (thisR2.CellGetStringCore(thisC).Length > 0) { continue; }
                if (thisR2.CellSet(thisC, wert, "Zeilenbereinigungs-Dialog", reason, UserName, DateTime.UtcNow, string.Empty) is { Length: > 0 } error) {
                    return OperationResult.Failed(error);
                }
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
    /// und ohne Fragment-Meldung (Bulk-Import).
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

        // Initialwerte ermitteln, die Chunk-Spalte zuerst prüfen und zuletzt schreiben.
        var cvc = tb.Column.ChunkValueColumn;
        var chunkval = string.Empty;
        if (cvc is not null) {
            if (FilterCollection.InitValue(cvc, true, false, filter) is not { } chunk) {
                return OperationResult.Failed($"Filter der Spalte '{cvc.KeyName}' der Tabelle '{tb.KeyName}' fehlt.");
            }
            chunkval = chunk;
        }

        // Erste Spalte, Chunk und Spalten der Unique-Definitionen benötigen einen Filter. Leerwerte sind erlaubt.
        var uniqueColumns = tb.Column.ColumnsUsedInUniqueDefinition();
        var initValues = new List<(ColumnItem Column, string Value)>(filter.Length);
        foreach (var thisColumn in tb.Column) {
            if (thisColumn.IsDisposed || thisColumn == cvc) { continue; }
            if (FilterCollection.InitValue(thisColumn, true, false, filter) is { } val) {
                if (thisColumn.Value_for_Chunk == ChunkType.None) { initValues.Add((thisColumn, val)); }
            } else if (thisColumn.IsFirst || thisColumn.Value_for_Chunk != ChunkType.None || uniqueColumns.Contains(thisColumn)) {
                return OperationResult.Failed($"Filter der Spalte '{thisColumn.KeyName}' der Tabelle '{tb.KeyName}' fehlt.");
            }
        }

        if (cvc is not null) {
            if (uniqueColumns.Count > 0) { uniqueColumns.Add(cvc); }
            initValues.Add((cvc, chunkval));

            var loadResult = tb.BeSureRowIsLoaded(chunkval, false);
            if (loadResult.IsFailed) {
                return OperationResult.FailedRetryable($"Chunk '{chunkval}' der Spalte '{cvc.KeyName}' der Tabelle '{tb.KeyName}' konnte nicht geladen werden:\r\n{loadResult.FailedReason}");
            }

            var f = reason.HasFlag(ChangeFlags.UserCommand) ? tb.IsGenericEditable(false) : tb.IsValueEditable(chunkval);
            if (f.Length > 0) { return OperationResult.Failed($"Neue Zeilen nicht möglich: {f}"); }
            if (reason.HasFlag(ChangeFlags.UserCommand) && tb.PrepareEdit(chunkval) is { Length: > 0 } error) {
                return OperationResult.FailedRetryable(error);
            }
        }

        var m = tb.IsNowNewRowPossible(chunkval, false);
        if (!string.IsNullOrEmpty(m)) { return OperationResult.Failed($"In der Tabelle sind keine neuen Zeilen möglich: {m}"); }

        // Bei einem eindeutigen Treffer die vorhandene Zeile zurückgeben.
        if (uniqueColumns.Count > 0) {
            using var uniqueFilter = new FilterCollection(tb, "Unique Get-or-Create");
            foreach (var (thisColumn, fv) in initValues) {
                if (!uniqueColumns.Contains(thisColumn)) { continue; }
                var added = uniqueFilter.Add(new FilterItem(thisColumn, FilterType.Istgleich, fv), ChangeFlags.None);
                if (added.IsFailed) { return added; }
            }
            if (uniqueFilter.Count != uniqueColumns.Count) { return OperationResult.Failed("Eindeutiger Schlüssel ist unvollständig."); }
            var load = uniqueFilter.EnsureRowsCalculated(false, out var matches);
            if (load.IsFailed) { return load; }
            if (matches.Count > 1) { return OperationResult.Failed("Mehrere Zeilen mit demselben eindeutigen Schlüssel."); }
            if (matches.Count == 1) { return new OperationResult(matches[0]); }
        }

        if (cvc != tb.Column.ChunkValueColumn || cvc is { IsDisposed: true }) {
            return OperationResult.FailedRetryable("Die Chunk-Spalte wurde während des Ladens geändert.");
        }

        // Fehler vor der Zuweisung der Initialwerte abfangen.
        var s = tb.NextRowKey();
        if (s.Length == 0) { return OperationResult.FailedRetryable("Fehler beim Erstellen des Zeilenschlüssels."); }
        var u = UserName;
        var d = DateTime.UtcNow;
        var createResult = Add(s, reason, u, d, comment);
        if (createResult.IsFailed) { return createResult; }
        if (createResult.Value is not RowItem { IsDisposed: false } nRow || !Contains(nRow)) {
            return OperationResult.FailedRetryable($"Erstellung fehlgeschlagen, Zeile nicht mehr verfügbar: {s}");
        }

        // Erst die Unique-Spalten befüllen, damit der Chunk nicht mit leeren Schlüsseln kollidiert.
        foreach (var (thisColumn, val) in initValues) {
            if (thisColumn.IsDisposed || thisColumn.Table != tb) {
                return CancelNewRow(nRow, reason, initValues, "Initialspalte wurde entfernt.");
            }
            string cellResult;
            try {
                var oldValue = nRow.CellGetStringCore(thisColumn);
                if (oldValue.Length > 0 && oldValue != val && !thisColumn.IsSystemColumn()) {
                    return OperationResult.Failed($"Zeile '{s}' bleibt erhalten. Spalte '{thisColumn.KeyName}' wurde während der Aufnahme geändert.");
                }
                cellResult = thisColumn.RelationType == RelationType.CellValues
                    ? nRow.CellSet(thisColumn, val, "Initialwert neuer Zeile", reason)
                    : nRow.CellSetDirect(thisColumn, val, "Initialwert neuer Zeile", reason, u, d, oldValue);
            } catch (Exception ex) {
                cellResult = ex.Message is { Length: > 0 } message ? message : ex.GetType().Name;
            }
            if (cellResult.Length > 0) {
                return CancelNewRow(nRow, reason, initValues, $"Spalte {thisColumn.KeyName}: {cellResult}");
            }
        }

        // Benutzerdefinierte Sortierung: neue Zeile erhält höchste Nummer
        if (tb.Column.SysRowSortIndex is { IsDisposed: false } sortCol) {
            var maxIndex = 0;
            foreach (var thisRow in this) {
                if (thisRow is null || thisRow.IsDisposed || thisRow == nRow) { continue; }
                var v = thisRow.CellGetStringCore(sortCol);
                if (int.TryParse(v, out var iv) && iv > maxIndex) { maxIndex = iv; }
            }
            if (maxIndex == int.MaxValue) { return CancelNewRow(nRow, reason, initValues, "Sortierindex ausgeschöpft."); }
            if (nRow.CellSet(sortCol, maxIndex + 1, "SortIndex neue Zeile", reason) is { Length: > 0 } error) {
                return CancelNewRow(nRow, reason, initValues, error);
            }
        }

        Develop.Message(ErrorType.DevelopInfo, tb, ImageCode.PlusZeichen, $"Neue Zeile erstellt: {tb.Caption}\\{nRow.ReadableText()}");

        if (tb.EventScript.CountFor(ScriptEventTypes.InitialValues, out _) > 0) {
            var result = tb.ExecuteScript(ScriptEventTypes.InitialValues, string.Empty, true, nRow, null, true, false, 0.1f);
            if (nRow.IsDisposed || !Contains(nRow)) { return OperationResult.Failed($"Zeile '{s}' ist nach dem Initialwerte-Skript nicht mehr verfügbar."); }
            if (result.Failed) {
                createResult = OperationResult.Failed($"Zeile '{s}' angelegt. Initialwerte-Skript fehlgeschlagen: {result.FailedReason}");
            }
        }

        InvalidatedRowsManager.AddInvalidatedRow(nRow);
        return createResult;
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
        if (tb.EventScript.CountFor(ScriptEventTypes.value_changed, out var sc) != 1 || sc is not { IsDisposed: false }) { return false; }

        // MaxDurationMs = 0 bedeutet unbegrenzt
        if (Script.MaxDurationMs == 0 || sc.StoppedTimeCount <= 20 || sc.AverageRunTime <= Script.MaxDurationMs) { return false; }

        // Gleiche Extended-Entscheidung wie RowItem.UpdateRow -> Table.ExecuteScript in der Produktivphase
        return row.NeedsRowInitialization() || !sc.MayAffectUser;
    }

    public OperationResult Remove(FilterItem fi, string comment) {
        if (Table is not { IsDisposed: false } tb || fi.Table != tb) { return OperationResult.Failed("Ungültige Tabelle für den Löschfilter."); }
        using var copy = new FilterItem(null, fi);
        FilterItem[] filter = [copy];
        var load = FilterCollection.LoadFilterChunk(tb, false, filter);
        return load.IsFailed ? load : RemoveMatchingRows(MatchingRows(filter, false), filter, fi, comment);
    }

    internal OperationResult RemoveMatchingRows(IReadOnlyCollection<RowItem> rows, FilterItem[] filter, IHasTable source, string comment) {
        if (filter.Length == 0) { return OperationResult.Failed("Löschfilter fehlt."); }
        if (rows.Count == 0) { return OperationResult.SuccessFalse; }

        string CheckFilter(RowItem row) {
            if (source.Table != Table || source is FilterCollection fc && (!fc.HasFilters(filter) || !fc.IsOk()) ||
                source is FilterItem fi && (!fi.Equals(filter[0]) || !fi.IsOk())) {
                return "Der Löschfilter wurde geändert.";
            }
            return row.MatchesTo(filter) ? string.Empty : "Die Zeile passt nicht mehr zum Löschfilter.";
        }

        foreach (var row in rows) {
            if (CheckFilter(row) is { Length: > 0 } error) { return OperationResult.Failed(error); }
            var result = Remove(row.KeyName, row, ChangeFlags.UserCommand, comment, CheckFilter, null);
            if (result.IsFailed) { return result; }
        }
        return OperationResult.SuccessTrue;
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
    /// Entfernt die jüngste Zeile oder bereinigt die Gruppe bis auf eine Zeile.
    /// </summary>
    /// <param name="rows"></param>
    /// <param name="reduceToOne"></param>
    /// <param name="reason"></param>
    /// <param name="comment">Kommentar für den Journal-Satz der Entfernung.</param>
    public OperationResult RemoveYoungest(ICollection<RowItem> rows, bool reduceToOne, ChangeFlags reason, string comment) {
        if (Table is not { IsDisposed: false } tb) { return OperationResult.Failed("Tabelle verworfen"); }

        var l = rows.Distinct().ToList();
        if (l.Count < 2) { return OperationResult.SuccessFalse; }

        #region Jüngste löschen

        // Die jüngste Zeile hat das höchste Erstelldatum. Bei Gleichstand gilt die Eingangsreihenfolge.
        if (tb.Column.SysRowCreateDate is { IsDisposed: false } srcd) {
            DateTime Created(RowItem row) => row.CellGetDateTime(srcd);
            l = l.OrderByDescending(Created).ToList();
        }

        var remaining = l[^1];

        string CheckRemaining(RowItem row) {
            if (remaining.IsDisposed || !Contains(remaining)) { return "Verbleibende Zeile wurde entfernt."; }
            if (!reduceToOne) { return string.Empty; }

            // Automatische Bereinigung nur, wenn die verbleibende Zeile alle Nutzdaten enthält.
            var version = remaining.Version;
            var rowVersion = row.Version;
            foreach (var column in tb.Column) {
                if (column.IsDisposed || column.IsSystemColumn() || !column.SaveContent) { continue; }
                if (row.CellGetStringCore(column) is { Length: > 0 } value && value != remaining.CellGetStringCore(column)) {
                    return $"Abweichende Werte in Spalte '{column.KeyName}' – Duplikate bleiben erhalten.";
                }
            }
            return row.IsDisposed || remaining.IsDisposed || version != remaining.Version || rowVersion != row.Version
                ? "Die Zeilen wurden während der Bereinigung geändert."
                : string.Empty;
        }

        // Vor der ersten Löschung die ganze Gruppe prüfen, nach dem Nachladen das jeweilige Paar erneut.
        var count = reduceToOne ? l.Count - 1 : 1;
        for (var i = 0; i < count; i++) {
            if (CheckRemaining(l[i]) is { Length: > 0 } error) { return OperationResult.Failed(error); }
        }
        for (var i = 0; i < count; i++) {
            var removeResult = Remove(l[i].KeyName, l[i], reason, comment, CheckRemaining, (remaining, remaining.Version));
            if (removeResult.IsFailed) { return removeResult; }
            if (tb.IsFreezed) { return OperationResult.Failed(tb.FreezedReason); }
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

    /// <summary>
    /// Legt die Zeile mit ihren Systemspalten an.
    /// </summary>
    internal OperationResult Add(string rowkey, ChangeFlags reason, string? user, DateTime? datetimeutc, string comment) {
        if (IsDisposed || Table is not { IsDisposed: false } tb) { return OperationResult.Failed("Tabelle verworfen"); }

        var row = new RowItem(tb, rowkey);

        // Der Kommentar geht in den Meta-Stempel des Aufnahme-Journal-Satzes ein.
        var addResult = Add(row, reason, comment);
        if (addResult.IsFailed) {
            row.Dispose();
            return OperationResult.FailedRetryable($"Erstellung fehlgeschlagen: {addResult.FailedReason}");
        }
        if (row.IsDisposed || !Contains(row)) { return OperationResult.Failed("Zeile wurde während der Aufnahme entfernt."); }

        if (user is not null && datetimeutc is { } dt && reason.HasFlag(ChangeFlags.UserCommand)) {
            var error = string.Empty;
            if (tb.Column.SysRowCreator is { IsDisposed: false } src) { error = row.CellSetInMemory(src, user, string.Empty, reason); }
            if (error.Length == 0 && tb.Column.SysRowCreateDate is { IsDisposed: false } scd) { error = row.CellSetInMemory(scd, dt.ToString5(), string.Empty, reason); }
            if (error.Length == 0 && tb.Column.SysRowCreateComment is { IsDisposed: false } srcc) { error = row.CellSetInMemory(srcc, comment, string.Empty, reason); }
            if (error.Length == 0 && tb.Column.SysLocked is { IsDisposed: false } sl) { error = row.CellSetInMemory(sl, false.ToPlusMinus(), string.Empty, reason); }
            if (error.Length == 0 && tb.Column.SysCorrect is { IsDisposed: false } sc) { error = row.CellSetInMemory(sc, true.ToPlusMinus(), string.Empty, reason); }
            if (error.Length == 0 && tb.Column.SysRowKey is { IsDisposed: false } srk) { error = row.CellSetInMemory(srk, rowkey, string.Empty, reason); }
            if (error.Length > 0) { return CancelNewRow(row, reason, [], error); }
        }

        return new OperationResult(row);
    }

    // Nur Zeilen ohne zwischenzeitlich eingetragene Nutzdaten zurücknehmen.
    private OperationResult CancelNewRow(RowItem row, ChangeFlags reason, List<(ColumnItem Column, string Value)> initValues, string error) {
        string CheckValues(RowItem item) {
            if (item.Table is not { IsDisposed: false } tb || tb != Table || item.IsDisposed) { return "Tabelle oder Zeile verworfen."; }
            var version = item.Version;
            foreach (var column in tb.Column) {
                if (column.IsDisposed || column.IsSystemColumn() || !column.SaveContent) { continue; }
                if (item.CellGetStringCore(column) is { Length: > 0 } value && !initValues.Contains((column, value))) {
                    return $"Spalte '{column.KeyName}' wurde zwischenzeitlich geändert.";
                }
            }
            return !item.IsDisposed && !tb.IsDisposed && item.Version == version ? string.Empty : "Zeile wurde während der Rücknahme geändert.";
        }

        var conflict = CheckValues(row);
        if (conflict.Length == 0) {
            conflict = Remove(row.KeyName, row, reason, "Initialwert-Fehler, Zeile zurückgenommen", CheckValues, null).FailedReason;
        }
        return conflict.Length == 0
            ? OperationResult.FailedRetryable($"Initialwert-Fehler: {error}")
            : OperationResult.Failed($"Initialwert-Fehler: {error} Rücknahme der Zeile '{row.KeyName}' fehlgeschlagen: {conflict}");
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

    /// <summary>
    /// Verwirft die Collection, wenn die gebundene Tabelle verworfen wird.
    /// </summary>
    public void TableDisposed(object? sender, System.EventArgs e) => Dispose();

    /// <summary>
    /// Löst die Tabelle und die RowChecked-Verdrahtung; die Items und Events übernimmt die Basis.
    /// </summary>
    protected override void OnDisposing(bool disposing) {
        if (disposing) {
            Table = null;
            RowChecked = null;
        }
    }

    /// <summary>
    /// Löst das RowChecked-Event aus; nach dem Verwerfen wird nicht mehr versendet.
    /// </summary>
    private void OnRowChecked(object? sender, RowPrepareFormulaEventArgs e) {
        if (IsDisposed) { return; }

        RowChecked?.Invoke(this, e);
    }

    #endregion

    #region FragmentChanged


    /// <summary>
    /// Schützt jüngere Zeilen und noch ungespeicherte Einträge beim ersten Laden eines Chunks.
    /// </summary>
    protected override bool IstBlockZuÜberspringen(string keyName, bool fehltImChunk) {
        if (Table is not { IsDisposed: false } tb) { return false; }

        var ladeStand = tb.DateOfCurrentChunkLoadUtc;

        if (ladeStand == DateTime.MinValue) { return false; }

        if (tb.Saveable?.PreserveChunkItem(keyName, fehltImChunk) == true) { return true; }
        if (GetByKey(keyName) is not { IsDisposed: false } existing) { return false; }
        if (tb.Column.SysRowChangeDate is not { IsDisposed: false } scd) { return false; }

        return existing.CellGetDateTime(scd) > ladeStand;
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
    /// Markiert den Chunk als verwendet und meldet auch Prüfungen geladener Zeilen an die Formulare.
    /// </summary>
    protected override void RegisterItem(RowItem item, ChangeFlags reason) {
        if (Table is { IsDisposed: false } tb && !item.IsDisposed) { tb.TouchChunk(item.ChunkValue); }
        item.RowChecked += OnRowChecked;
    }

    /// <summary>
    /// Löst die RowChecked-Verdrahtung der Zeile.
    /// </summary>
    protected override void UnregisterItem(RowItem item) => item.RowChecked -= OnRowChecked;

    protected override bool RemoveStoredItem(string keyName, RowItem expected, int? version, (RowItem Item, int Version)? keep) {
        if (version is null) { return base.RemoveStoredItem(keyName, expected, null, keep); }
        if (Table is not { IsDisposed: false } tb) { return false; }

        // Nur den letzten Versionsabgleich und die Entnahme mit Zellschreibvorgängen synchronisieren.
        lock (tb.EventSuppressor) {
            return !tb.IsDisposed && !tb.IsFreezed && !tb.ReadOnly && !tb.IsDataReloading && expected.Table == tb &&
                   base.RemoveStoredItem(keyName, expected, version, keep);
        }
    }

    /// <summary>
    /// Prüft den Schreibzugriff und führt das Löschskript vor dem Entfernen aus.
    /// </summary>
    protected override string OnItemRemoving(RowItem item, ChangeFlags reason) {
        if (reason.HasFlag(ChangeFlags.UserCommand) && !EventSuppressor.IsSuppressed && !item.IsDisposed) {
            if (Table is not { IsDisposed: false } tb) { return "Tabelle verworfen"; }
            if (tb.IsGenericEditable(false) is { Length: > 0 } error) { return error; }
            var chunk = item.ChunkValue;
            var version = item.Version;
            if (tb.PrepareEdit(chunk) is { Length: > 0 } lockError) { return lockError; }
            if (item.IsDisposed || item.Version != version || GetByKey(item.KeyName) != item || item.ChunkValue != chunk) {
                return "Die Zeile wurde während der Bearbeitung geändert.";
            }
            if (tb.EventScript.CountFor(ScriptEventTypes.row_deleting, out _) > 0) {
                var result = tb.ExecuteScript(ScriptEventTypes.row_deleting, string.Empty, true, item, null, true, false, 3);
                if (result.Failed) { return result.ProtocolText is { Length: > 0 } text ? text : "Löschskript fehlgeschlagen."; }
            }
        }

        return base.OnItemRemoving(item, reason);
    }

    /// <summary>
    /// Räumt nur die tatsächlich entfernte Zeile und schließt bei Benutzeränderungen die Sortierlücke.
    /// </summary>
    protected override void OnItemRemoved(RowItem item, ChangeFlags reason, string comment) {
        // Der Sortier-Index gehört zur tatsächlich entfernten Zeile.
        var sortOld = Table?.Column.SysRowSortIndex is { IsDisposed: false } sortCol
            ? item.CellGetStringCore(sortCol)
            : string.Empty;

        // Das Journal enthält die Entfernung als Ganzes. Einzelne Löschungen könnten eine halbleere Zeile hinterlassen.
        if (Table is { IsDisposed: false } tb) {
            foreach (var column in tb.Column) {
                item.CellSetInMemory(column, string.Empty, string.Empty, ChangeFlags.None);
            }
        }

        base.OnItemRemoved(item, reason, comment);

        if (sortOld.Length > 0 && reason.HasFlag(ChangeFlags.UserCommand) && !EventSuppressor.IsSuppressed && Table is { IsDisposed: false } table) {
            table.NormalizeSortIndexRows(null, sortOld, string.Empty, "Zeile gelöscht");
        }
    }

    /// <summary>
    /// Nach der Übernahme: die Ansichten frischen einmalig auf — auch bei Teilfehlern.
    /// </summary>
    protected override void OnUpdateCompleted(ChangeFlags reason) {
        if (Table is { IsDisposed: false } tb) { tb.ReloadViews(); }
    }

    /// <summary>
    /// Erzeugt eine leere Zeile zum RowKey des ItemAdd-Kopfs einer Zeilen-Liste.
    /// </summary>
    protected override RowItem? Create(string keyName, string typeName) =>
        Table is { IsDisposed: false } tb ? new RowItem(tb, keyName) : null;

    #endregion
}
