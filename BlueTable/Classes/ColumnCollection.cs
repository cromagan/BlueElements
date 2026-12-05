// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

namespace BlueTable.Classes;

public sealed class ColumnCollection : KeyedItemCollection<ColumnItem>, IHasTable {

    /// <summary>
    /// Verständlicher Name eines Empfänger-Typs im Spalten-Pfad: Der Listen-,
    /// Nav- oder Chunk-Satz (ItemPath, ItemList, ItemListChunk) leitet den
    /// Zahlraum der Spalte ein, sonst eigener Raum; unbekannte Werte liefern die Zahl.
    /// </summary>
    public static string GetNameOf(ReadOnlySpan<FragmentRecord> path) {
        if (path.Length == 1) { return StageNameOf(path[0]); }

        return path[0].TagType is FragmentTagType.ItemPath or FragmentTagType.ItemList or FragmentTagType.ItemListChunk
            ? ColumnItem.GetNameOf(path[1..])
            : ((FragmentTagType)path[^1].ValueId).ToString();
    }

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

    #region Methods

    /// <summary>
    /// Liefert alle nicht verworfenen Spalten, die in mindestens einer Unique-Definition der Tabelle enthalten sind.
    /// </summary>
    public HashSet<ColumnItem> ColumnsUsedInUniqueDefinition() {
        if (IsDisposed || Table is not { IsDisposed: false } tb) { return []; }
        return [.. tb.UniqueValues.SelectMany(uvd => uvd.KeyColumns).Where(kc => kc is { IsDisposed: false })];
    }

    /// <summary>
    /// Liefert die Spalte zum ColumnKey des ItemAdd-Kopfs; fehlende Spalten
    /// werden erzeugt und sofort angehängt (Journal kann vor der Aufnahme eintreffen).
    /// </summary>
    protected override ColumnItem? CreateItem(string keyName, string typeName) {
        if (!ColumnItem.IsValidColumnKey(keyName)) { return null; }

        if (this[keyName] is { IsDisposed: false } column) { return column; }

        _ = Add(keyName, ChangeFlags.IgnoreFreeze);
        return this[keyName];
    }

    /// <summary>
    /// Spalten sind tabellengebunden: die Übernahme (Update) fabriziert je fehlender
    /// Quellspalte eine eigene Instanz; die Werte übernimmt die Basis per Item-Update.
    /// </summary>
    protected override ColumnItem? CreateOwnItem(ColumnItem sourceItem) =>
        Table is { IsDisposed: false } tb ? new ColumnItem(tb, sourceItem.KeyName) : null;

    /// <summary>
    /// Bildet nach jeder Aufnahme oder Entfernung die System-Spaltenzeiger neu.
    /// </summary>
    protected override void OnItemsChanged() {
        GetSystems();
        base.OnItemsChanged();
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
    /// (Bulk-Import, Laden).
    /// </summary>
    public ColumnItem? Add(string keyName, string caption, IColumnInputFormat? format, string quickinfo, ChangeFlags reason) {
        if (!ColumnItem.IsValidColumnKey(keyName)) {
            Develop.DebugError($"Spaltenname (Schlüssel) nicht erlaubt: '{keyName}'");
            return null;
        }

        if (IsDisposed || Table is not { IsDisposed: false }) { return null; }

        if (Add(keyName, reason) is { Length: > 0 }) { return null; }

        var item = this[keyName];
        if (item is null) {
            Develop.DebugError($"Erstellung fehlgeschlagen: '{keyName}'");
            return null;
        }

        item.KeyName = keyName;
        item.Caption = caption;

        item.GetStyleFrom(format);
        item.QuickInfo = quickinfo;
        return item;
    }

    public void AddSystem() {
        string[] w = [
            SystemColumnKeys.RowKey,
            SystemColumnKeys.RowState,
            SystemColumnKeys.DateChanged,
            SystemColumnKeys.Changer,
            SystemColumnKeys.ChangeComment,
            SystemColumnKeys.DateCreated,
            SystemColumnKeys.Creator,
            SystemColumnKeys.CreateComment,
            SystemColumnKeys.Correct,
            SystemColumnKeys.Locked
        ];
        AddSystem(w);
    }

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
                if (thisColumnItem.Value_for_Chunk != ChunkType.None && Table is { Saveable: not null }) { ChunkValueColumn = thisColumnItem; }
                if (thisColumnItem.IsFirst) { First = thisColumnItem; }

                if (thisColumnItem.IsSystemColumn()) {
                    switch (thisColumnItem.KeyName.ToUpperInvariant()) {
                        case SystemColumnKeys.RowColor_Obsolete: // TODO: Entfernen, 12.01.2026
                            break;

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
    /// Schreibt alle Spalten in der Speicherreihenfolge (Classic-Reihenfolge: Ansicht 1,
    /// danach alphabetisch) — das Envelope übernimmt die Basis.
    /// </summary>
    protected override List<ColumnItem> SaveOrder() {
        // SaveOrder statt Collection-Enumeration: Die Enumerationsordnung des
        // ConcurrentDictionary ist hash-basiert und instabil.
        var saveColumns = Table is { IsDisposed: false } st ? st.ColumnsInSaveOrder() : [.. this];
        saveColumns.RemoveAll(column => column is not { IsDisposed: false });
        return saveColumns;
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

    public override string ChangeKey(string oldKey, string newKey) {
        if (NormalizeKey(oldKey) == NormalizeKey(newKey)) { return string.Empty; }
        if (IsDisposed || Table is not { IsDisposed: false }) { return "Tabelle verworfen"; }

        // Zielspalte existiert bereits: Beim Nachspielen von Fragmenten möglich, wenn
        // der Hauptfile-Stand die Umbenennung schon enthält, das Fragment die Kette
        // inklusive Neu-Anlage der Quellspalte aber erneut abspielt. Die bestehende
        // Zielspalte ist die gültige; die Quellspalte ist ein leeres
        // Wiedereinspiel-Artefakt (Zelldaten liegen in den Zeilen, nicht in der
        // Spalte) und wird entfernt. Damit ist die Umbenennung idempotent.
        if (this[newKey] is { IsDisposed: false }) {
            _ = Remove(oldKey);
            return string.Empty;
        }

        return base.ChangeKey(oldKey, newKey);
    }

    /// <summary>
    /// Fügt eine Spalte mit dem Namen hinzu: Erzeugung und Systemzeiger neu bilden.
    /// Ohne IgnoreFreeze läuft vorab die Schreib-Prüfung; die Aufnahme übernimmt
    /// die KeyedItemCollection (OnItemAdded).
    /// </summary>
    internal string Add(string name, ChangeFlags reason) {
        if (IsDisposed || Table is not { IsDisposed: false } tb) { return "Tabelle verworfen!"; }

        if (!reason.HasFlag(ChangeFlags.IgnoreFreeze)) {
            if (tb.IsValueEditable(string.Empty) is { Length: > 0 } f) { return f; }
        }

        if (this[name] is { IsDisposed: false }) { return string.Empty; }

        var column = new ColumnItem(Table, name);
        return Add(column, reason) ? string.Empty : "Hinzufügen fehlgeschlagen.";
    }

    private void _table_Disposed(object? sender, System.EventArgs e) => Dispose();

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
