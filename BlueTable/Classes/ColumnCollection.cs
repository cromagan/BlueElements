// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

namespace BlueTable.Classes;

public sealed class ColumnCollection : KeyedItemCollection<ColumnItem>, IHasTable {

    /// <summary>
    /// Verständlicher Name eines Empfänger-Typs im Spalten-Pfad: Der Listen-,
    /// Nav- oder Chunk-Satz (ItemPath, ItemList, ItemListChunk) leitet den
    /// Zahlraum der Spalte ein, sonst eigener Raum; unbekannte Werte liefern die Zahl.
    /// </summary>
    public static string GetNameOf(ReadOnlySpan<FragmentRecord> path) => CollectionNameOf(path, ColumnItem.GetNameOf);

    #region Constructors

    public ColumnCollection(Table table) => Table = table;

    /// <summary>
    /// Die Sammlung ist einsatzbereit, solange die Tabelle lebt.
    /// </summary>
    protected override bool IsUsable => Table is { IsDisposed: false };

    /// <summary>
    /// Spaltenschlüssel werden groß geschrieben.
    /// </summary>
    protected override string NormalizeKey(string key) => key.ToUpperInvariant();

    /// <summary>
    /// Entfernte Spalten werden verworfen.
    /// </summary>
    protected override bool DisposeOnRemove => true;

    #endregion

    #region Properties

    public ColumnItem? ChunkValueColumn { get; private set; }

    public ColumnItem? First { get; private set; }

    public ColumnItem? SysCorrect { get; private set; }

    public ColumnItem? SysLocked { get; private set; }

    /// <summary>
    /// Wichtige Spalte auch für Zeilenskripte:
    /// Vor einem Zeilenskript wird der Status der Zeile geloggt. Wird die Zeile während es Skriptes
    /// verändert, wird das Skript abgebrochen
    /// </summary>
    public ColumnItem? SysRowChangeDate { get; private set; }

    public ColumnItem? SysRowChanger { get; private set; }

    public ColumnItem? SysRowChangeComment { get; private set; }

    public ColumnItem? SysRowCreateDate { get; private set; }

    public ColumnItem? SysRowCreator { get; private set; }

    public ColumnItem? SysRowCreateComment { get; private set; }

    public ColumnItem? SysRowKey { get; private set; }

    public ColumnItem? SysRowSortIndex { get; private set; }

    public ColumnItem? SysRowState { get; private set; }

    /// <summary>
    /// Die zugehörige Tabelle.
    /// </summary>
    public Table? Table {
        get;
        private set => field = this.BindTable(field, value);
    }

    #endregion

    #region Methods

    /// <summary>
    /// Liefert alle nicht verworfenen Spalten, die in mindestens einer Unique-Definition der Tabelle enthalten sind.
    /// </summary>
    public HashSet<ColumnItem> ColumnsUsedInUniqueDefinition() {
        HashSet<ColumnItem> columns = [];
        if (IsDisposed || Table is not { IsDisposed: false } tb) { return columns; }
        foreach (var definition in tb.UniqueValues) {
            columns.UnionWith(definition);
        }
        columns.RemoveWhere(IsDiscarded);

        static bool IsDiscarded(ColumnItem column) => column.IsDisposed;
        return columns;
    }

    /// <summary>
    /// Die Spalten in der Reihenfolge der Ansicht 0 und des Speicherns:
    /// Mit FIRST markierte Spalten, dann die Unique-Spalten, dann Spalten
    /// mit Überschrift, dann Spalten mit Farbe — jeweils nach Überschrift,
    /// Farbe, Beschriftung und Schlüssel geordnet. Die Systemspalten bleiben
    /// unabhängig von Überschrift und Farbe immer ganz am Ende, in der festen
    /// Reihenfolge SystemColumnKeys.Order.
    /// </summary>
    public IReadOnlyList<ColumnItem> ViewZeroOrder {
        get {
            var uniques = ColumnsUsedInUniqueDefinition();

            return this
                .Where(c => c is { IsDisposed: false } && c.KeyName.Length > 0)
                .OrderBy(c => c.SaveOrderRank(uniques))
                .ThenBy(c => c.CaptionsCombined, StringComparer.OrdinalIgnoreCase)
                .ThenBy(c => c.BackColor.ToArgb())
                .ThenBy(c => c.ForeColor.ToArgb())
                .ThenBy(c => c.Caption, StringComparer.OrdinalIgnoreCase)
                .ThenBy(c => c.KeyName, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
    }

    internal bool RowFilterMatch(RowItem row, string searchText) {
        if (string.IsNullOrEmpty(searchText)) { return true; }
        var columns = Snapshot(useOrder: false);
        for (var i = 0; i < columns.Count; i++) {
            var thisColumnItem = columns[i];
            if (thisColumnItem.IgnoreAtRowFilter || thisColumnItem.IsDisposed) { continue; }
            var txt = row.CellGetStringCore(thisColumnItem);
            if (LanguageTool.Translation is not null) {
                txt = LanguageTool.PrepaireText(txt, ShortenStyle.Both, string.Empty, string.Empty, thisColumnItem.DoOpticalTranslation, null);
            }
            if (txt.Contains(searchText, StringComparison.OrdinalIgnoreCase)) { return true; }
        }
        return false;
    }

    /// <summary>
    /// Erzeugt die Spalte zum ColumnKey des ItemAdd-Kopfs.
    /// </summary>
    protected override ColumnItem? Create(string keyName, string typeName) {
        if (!ColumnItem.IsValidColumnKey(keyName)) { return null; }

        return Table is { IsDisposed: false } tb ? new ColumnItem(tb, keyName) : null;
    }

    /// <summary>
    /// Bildet bei Benutzer-Änderungen die System-Spaltenzeiger neu — vor dem base-Aufruf,
    /// damit die Pflege auch im Suppress-Modus läuft.
    /// </summary>
    public override void OnFragmentChanged(FragmentChangedEventArgs e) {
        GetSystems();
        base.OnFragmentChanged(e);
    }

    /// <summary>
    /// Bildet nach einer stummen Übernahme (Laden, Abgleich) die System-Spaltenzeiger neu.
    /// </summary>
    protected override void OnUpdateCompleted(ChangeFlags reason) => GetSystems();

    protected override string OnItemRemoving(ColumnItem item, ChangeFlags reason) {
        if (reason.HasFlag(ChangeFlags.UserCommand) && !EventSuppressor.IsSuppressed &&
            Table is { IsDisposed: false, IsInitializing: false, IsChunked: true } tb) {
            if (ReferenceEquals(item, ChunkValueColumn)) {
                if (tb.SetChunkColumn(null) is { Length: > 0 } error) { return error; }
            } else if (item.SaveContent) {
                // Das Entfernen der Spalte ändert alle Chunks mit gespeicherten Zellen.
                if (!tb.LoadTableRows(false, -1)) { return "Die Daten der Spalte konnten nicht vollständig geladen werden."; }
                var chunks = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var row in tb.Row) {
                    if (row.IsDisposed || !tb.Cell.TryGetCell(item, row, out _) || !chunks.Add(row.ChunkId())) { continue; }
                    if (tb.PrepareEdit(row.ChunkValue) is { Length: > 0 } lockError) { return lockError; }
                }
            }
        }
        return base.OnItemRemoving(item, reason);
    }

    protected override void OnItemRemoved(ColumnItem item, ChangeFlags reason, string comment) {
        if (reason.HasFlag(ChangeFlags.UserCommand) && !EventSuppressor.IsSuppressed && item.SaveContent &&
            Table is { IsDisposed: false, IsInitializing: false, IsChunked: true, Saveable: { } file } tb) {
            List<string> keys = [];
            foreach (var row in tb.Row) {
                if (!row.IsDisposed && tb.Cell.TryGetCell(item, row, out _)) { keys.Add(row.KeyName); }
            }
            if (keys.Count > 0) { file.MarkChunkItemsChanged(keys); }
        }
        base.OnItemRemoved(item, reason, comment);
    }

    public void DisableAllEditing() {
        if (Table is not { IsDisposed: false } tb) { return; }
        foreach (var thisColumn in tb.Column) {
            thisColumn.DisableAllEditing();
        }
    }

    public ColumnItem? Add(string keyName, string caption, IColumnInputFormat format) => Add(keyName, caption, format, string.Empty);

    public ColumnItem? Add(string keyName) => Add(keyName, string.Empty, null, string.Empty);

    public ColumnItem? Add() => Add(Freename(string.Empty), string.Empty, null, string.Empty);

    public ColumnItem? Add(string keyName, string caption, IColumnInputFormat? format, string quickinfo) => Add(keyName, caption, format, quickinfo, ChangeFlags.UserCommand);

    /// <summary>
    /// Nimmt eine Spalte auf. Mit ChangeFlags.None bleibt die Aufnahme ohne Journal
    /// (Bulk-Import, Laden). Ohne IgnoreFreeze läuft vorab die Schreib-Prüfung;
    /// die Aufnahme übernimmt die KeyedItemCollection (OnItemAdded).
    /// </summary>
    public ColumnItem? Add(string keyName, string caption, IColumnInputFormat? format, string quickinfo, ChangeFlags reason) {
        if (!ColumnItem.IsValidColumnKey(keyName)) {
            Develop.DebugError($"Spaltenname (Schlüssel) nicht erlaubt: '{keyName}'");
            return null;
        }

        if (IsDisposed || Table is not { IsDisposed: false } tb) { return null; }

        if (!reason.HasFlag(ChangeFlags.IgnoreFreeze) && tb.IsValueEditable(string.Empty) is { Length: > 0 }) { return null; }

        if (this[keyName] is not { IsDisposed: false } item) {
            item = new ColumnItem(tb, keyName);

            if (Add(item, reason).IsFailed) {
                Develop.DebugError($"Erstellung fehlgeschlagen: '{keyName}'");
                return null;
            }
        }

        item.KeyName = keyName;
        item.Caption = caption;

        item.GetStyleFrom(format);
        item.QuickInfo = quickinfo;
        return item;
    }

    public void AddSystem() => AddSystem(SystemColumnKeys.Order);

    public void AddSystem(params string[] sysnames) {
        foreach (var thisstring in sysnames) {
            if (this[thisstring] is null) {
                AddSystem(thisstring);
            }
        }
    }

    public void GetSystems() {
        SysLocked = null;
        SysRowCreateDate = null;
        SysRowCreator = null;
        SysRowCreateComment = null;
        SysCorrect = null;
        SysRowChanger = null;
        SysRowChangeDate = null;
        SysRowChangeComment = null;
        SysRowKey = null;
        SysRowSortIndex = null;
        SysRowState = null;
        ChunkValueColumn = null;
        First = null;

        foreach (var thisColumnItem in this) {
            if (thisColumnItem is not null) {
                if (thisColumnItem.Value_for_Chunk != ChunkType.None) { ChunkValueColumn = thisColumnItem; }
                if (thisColumnItem.IsFirst) { First = thisColumnItem; }

                if (thisColumnItem.IsSystemColumn()) {
                    switch (thisColumnItem.KeyName.ToUpperInvariant()) {

                        case SystemColumnKeys.Locked:
                            SysLocked = thisColumnItem;
                            break;

                        case SystemColumnKeys.Creator:
                            SysRowCreator = thisColumnItem;
                            break;

                        case SystemColumnKeys.Changer:
                            SysRowChanger = thisColumnItem;
                            break;

                        case SystemColumnKeys.DateCreated:
                            SysRowCreateDate = thisColumnItem;
                            break;

                        case SystemColumnKeys.CreateComment:
                            SysRowCreateComment = thisColumnItem;
                            break;

                        case SystemColumnKeys.Correct:
                            SysCorrect = thisColumnItem;
                            break;

                        case SystemColumnKeys.DateChanged:
                            SysRowChangeDate = thisColumnItem;
                            break;

                        case SystemColumnKeys.ChangeComment:
                            SysRowChangeComment = thisColumnItem;
                            break;

                        case SystemColumnKeys.Chapter_Obsolete: // TODO: Entfernen, 09.01.2026
                            break;

                        case SystemColumnKeys.RowState:
                            SysRowState = thisColumnItem;
                            break;

                        case SystemColumnKeys.RowKey:
                            SysRowKey = thisColumnItem;
                            break;

                        case SystemColumnKeys.RowSortIndex:
                            SysRowSortIndex = thisColumnItem;
                            break;

                        default:

                            Develop.DebugError("Unbekannte Kennung: " + thisColumnItem.KeyName);
                            break;
                    }
                }
            }
        }
    }

    /// <summary>
    /// Stellt die Konsistenz der Spalten her: Systemspalten sicherstellen und
    /// den Bestand per Basis reparieren.
    /// </summary>
    public override void Repair() {
        if (Table is not { IsDisposed: false } tb) { return; }
        if (!string.IsNullOrEmpty(tb.IsValueEditable(string.Empty))) { return; }

        GetSystems();

        base.Repair();
    }

    /// <summary>
    /// Ergänzt die Chunk-Spalte zur Spaltenliste, falls vorhanden und nicht enthalten.
    /// Ohne die Chunk-Spalte liefern Duplikat-/Unique-Suchen bei gechunkten Tabellen keine Treffer.
    /// </summary>
    internal static List<ColumnItem> ColumnsIncludingChunk(Table tb, IEnumerable<ColumnItem> columns) {
        if (tb.Column.ChunkValueColumn is { IsDisposed: false } chk && !columns.Contains(chk)) {
            return [.. columns, chk];
        }
        return columns.ToList();
    }

    /// <summary>
    /// Verkettet die Zellwerte einer Zeile über alle gegebenen Spalten mit dem gegebenen Trennzeichen.
    /// </summary>
    internal static string ValuesKey(RowItem row, IEnumerable<ColumnItem> columns, char separator) {
        var sb = new System.Text.StringBuilder();
        foreach (var column in columns) {
            sb.Append(row.CellGetStringCore(column)).Append(separator);
        }
        return sb.ToString();
    }

    /// <summary>
    /// Benennt eine Spalte um und zieht Ansichten und Sortierdefinition nach; eine belegte
    /// Zielspalte macht die Umbenennung idempotent (Wiedereinspiel-Artefakt wird entfernt).
    /// </summary>
    public override string ChangeKey(string oldKey, string newKey) {
        if (NormalizeKey(oldKey) == NormalizeKey(newKey)) { return string.Empty; }
        if (IsDisposed || Table is not { IsDisposed: false } tb) { return "Tabelle verworfen"; }

        // Zielspalte existiert bereits: Beim Nachspielen von Fragmenten möglich, wenn
        // der Hauptfile-Stand die Umbenennung schon enthält, das Fragment die Kette
        // inklusive Neu-Anlage der Quellspalte aber erneut abspielt. Die bestehende
        // Zielspalte ist die gültige; die Quellspalte ist ein leeres
        // Wiedereinspiel-Artefakt (Zelldaten liegen in den Zeilen, nicht in der
        // Spalte) und wird entfernt. Damit ist die Umbenennung idempotent.
        if (this[newKey] is { IsDisposed: false }) {
            _ = Remove(oldKey);
        } else if (base.ChangeKey(oldKey, newKey) is { Length: > 0 } fehler) {
            return fehler;
        }

        // Ansichten und Sortierdefinition auf den neuen Schlüssel nachziehen.
        foreach (var view in tb.ColumnArrangements.ToList()) {
            if (view.GetByKey(oldKey) is { IsDisposed: false }) { _ = view.ChangeKey(oldKey, newKey); }
        }

        _ = tb.SortDefinition.ChangeKey(oldKey, newKey);

        return string.Empty;
    }

    /// <summary>
    /// Verwirft die Collection, wenn die gebundene Tabelle verworfen wird.
    /// </summary>
    public void TableDisposed(object? sender, System.EventArgs e) => Dispose();

    /// <summary>
    /// Löst die Tabelle; die Items und Events übernimmt die Basis.
    /// </summary>
    protected override void OnDisposing(bool disposing) {
        if (disposing) {
            Table = null;
        }
    }

    private string Freename(string preferedName) {
        preferedName = preferedName.ReduceToChars(AllowedCharsVariableName);
        if (string.IsNullOrEmpty(preferedName)) { preferedName = "NewColumn"; }

        if (this[preferedName] is null) { return preferedName; }

        string testName;
        var nr = 0;
        do {
            nr++;
            testName = preferedName + "_" + nr;
        } while (this[testName] is not null);
        return testName;
    }

    private void AddSystem(string sysname) {
        var c = this[sysname];

        if (sysname == SystemColumnKeys.DateChanged && c is null) { c = this[SystemColumnKeys.ChangeDate_Alt]; }
        if (sysname == SystemColumnKeys.DateCreated && c is null) { c = this[SystemColumnKeys.CreateDate_Alt]; }

        if (c is { IsDisposed: false }) {
            c.KeyName = sysname; // Wegen der Namensverbiegung oben...
            c.ResetSystemToDefault(false);
            return;
        }

        c = Add(sysname.ToUpperInvariant());
        c?.ResetSystemToDefault(true);
    }

    #endregion
}
