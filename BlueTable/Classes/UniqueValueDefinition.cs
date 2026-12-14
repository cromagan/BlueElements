// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.IO;

namespace BlueTable.Classes;

public sealed class UniqueValueDefinition : KeyedItemCollection<ColumnItem>, IHasTable, IEditable, IEquatable<UniqueValueDefinition>, IComparable, IReadableTextWithKey, IErrorCheckable {

    #region Fields

    /// <summary>
    /// Reihenfolge-Träger der Definitionsspalten (Save-Order); die Schlüssel-Ablage
    /// liegt parallel in der Basis. Alle Zugriffe laufen über _spaltenLock, weil
    /// verwiesene Spalten aus Parallel-Threads heraus verworfen werden können.
    /// </summary>
    private readonly List<ColumnItem> _columns = [];

    /// <summary>
    /// Schützt _columns; Spalten-Dispose feuert aus Parallel-Threads der Tabellen-Spalten.
    /// </summary>
    private readonly object _spaltenLock = new();

    #endregion

    #region Constructors

    /// <summary>
    /// Erzeugt die Definition mit einem frischen festen Schlüssel.
    /// </summary>
    public UniqueValueDefinition(Table table, List<ColumnItem> columns) : this(table, GetUniqueKey(), columns) { }

    /// <summary>
    /// Erzeugt die Definition unter dem mitgegebenen festen Schlüssel; das Einlesen
    /// adoptiert damit den Schlüssel des Namens-Satzes.
    /// </summary>
    public UniqueValueDefinition(Table table, string keyName, List<ColumnItem> columns) {
        Table = table;
        KeyName = keyName;

        foreach (var thisColumn in columns) {
            if (thisColumn is { IsDisposed: false }) { _ = Add(thisColumn, ChangeFlags.None, string.Empty); }
        }
    }

    #endregion

    #region Properties

    public string CaptionForEditor => "Unique-Wert-Definition";

    public IReadOnlyList<ColumnItem> KeyColumns {
        get {
            lock (_spaltenLock) { return [.. _columns]; }
        }
    }

    /// <summary>
    /// Fester Schlüssel der Definition; er wird nie abgeleitet und nie geändert.
    /// </summary>
    public string KeyName { get; }

    /// <summary>
    /// Die Sammlung ist einsatzbereit, solange die Tabelle lebt.
    /// </summary>
    protected override bool IsUsable => Table is { IsDisposed: false };

    public string QuickInfo => string.Empty;

    public Table Table { get; }

    #endregion

    #region Methods

    public bool Equals(UniqueValueDefinition? other) {
        if (other is null) { return false; }
        return string.Equals(KeyName, other.KeyName, StringComparison.OrdinalIgnoreCase);
    }

    public override bool Equals(object? obj) => Equals(obj as UniqueValueDefinition);

    /// <summary>
    /// Sortiert Definitionen nebenwirkungsfrei nach Schlüssel.
    /// </summary>
    public int CompareTo(object? obj) {
        if (obj is UniqueValueDefinition other) {
            return string.Compare(KeyName, other.KeyName, StringComparison.OrdinalIgnoreCase);
        }

        return 0;
    }

    public string ErrorReason() {
        if (Table is not { IsDisposed: false }) { return "Tabelle verworfen"; }

        List<ColumnItem> spalten;

        lock (_spaltenLock) { spalten = [.. _columns]; }

        if (spalten.Count == 0) { return "Mindestens eine Spalte muss ausgewählt sein."; }

        var linkedColumns = spalten.Where(c => c.RelationType != RelationType.None).ToList();
        if (linkedColumns.Count > 0) {
            return "Verlinkte Spalten können nicht in einer Unique-Definition sein: " + string.Join(", ", linkedColumns.Select(c => c.KeyName));
        }

        return string.Empty;
    }

    // GetHashCode MUSS zu Equals passen: Equals vergleicht KeyName mit
    // OrdinalIgnoreCase, also muss der Hash auf der gleichen Normierung basieren.
    // Sonst kaputte Objekte in HashSet/Dictionary (CS0659).
    public override int GetHashCode() => KeyName.GetHashCode(StringComparison.OrdinalIgnoreCase);

    public override string IsNowEditable() {
        if (Table is not { IsDisposed: false } tb) { return "Tabelle verworfen."; }
        return tb.IsValueEditable(string.Empty);
    }

    public string ReadableText() {
        lock (_spaltenLock) { return _columns.Count == 0 ? "(leer)" : string.Join(";", _columns.Select(x => x.Caption)); }
    }

    public override void Repair() {
        if (Table is not { IsDisposed: false } tb) { return; }
        if (!string.IsNullOrEmpty(tb.IsValueEditable(string.Empty))) { return; }

        List<ColumnItem> spalten;

        lock (_spaltenLock) { spalten = [.. _columns]; }
        if (spalten.Count == 0) { return; }

        foreach (var thisColumn in spalten) {
            if (thisColumn is not { IsDisposed: false }) { _ = Remove(thisColumn.KeyName, ChangeFlags.None, string.Empty); }
        }

        // Chunk-Spalte ergänzen, falls vorhanden und nicht enthalten (Save-Order siehe ViewZeroOrder).
        var repaired = ColumnCollection.ColumnsIncludingChunk(tb, spalten);
        foreach (var thisColumn in repaired) {
            if (GetByKey(thisColumn.KeyName) is null) { _ = Add(thisColumn, ChangeFlags.None, string.Empty); }
        }

        // Muss hier gemacht werden!
        // Bei den Spaltenprüfungen hat man nur noch die Möglichkeit, die Verlinkung zu löschen.
        lock (_spaltenLock) { spalten = [.. _columns]; }
        foreach (var thisColumn in spalten) {
            if (thisColumn is not { IsDisposed: false } || thisColumn.RelationType != RelationType.None) { _ = Remove(thisColumn.KeyName, ChangeFlags.None, string.Empty); }
        }
    }

    public QuickImage? SymbolForReadableText() => QuickImage.Get(ImageCode.Schloss, 16);

    /// <summary>
    /// Die Schlüssel der Definitionsspalten als ListSet-Inhalt (SerializeCore und Journal-Blatt).
    /// </summary>
    private List<string> ColumnKeys() {
        List<string> keys = [];
        foreach (var c in KeyColumns) { keys.Add(c.KeyName); }

        return keys;
    }

    /// <summary>
    /// Sortiert die Spalten in der Reihenfolge, in der sie auch gespeichert werden
    /// (FIRST, Unique, Überschrift, Farbe; Systemspalten zuletzt). Siehe ColumnCollection.ViewZeroOrder.
    /// </summary>
    private void SortColumnsBySaveOrder() {
        if (Table is not { IsDisposed: false }) { return; }

        List<ColumnItem> saveOrder = [.. Table.Column.ViewZeroOrder];
        if (saveOrder.Count == 0) { return; }

        _columns.Sort((a, b) => saveOrder.IndexOf(a).CompareTo(saveOrder.IndexOf(b)));
    }

    #endregion

    #region KeyedItemCollection

    /// <summary>
    /// Löst die Spalte zum Schlüssel des Namens-Satzes auf; null, wenn die Spalte
    /// der Tabelle nicht (mehr) bekannt ist.
    /// </summary>
    protected override ColumnItem? Create(string keyName, string typeName) => Table.Column[keyName];

    /// <summary>
    /// Trägt die Spalte nach der Aufnahme in die Save-Order-Reihenfolge ein.
    /// </summary>
    protected override void RegisterItem(ColumnItem item, ChangeFlags reason) {
        lock (_spaltenLock) {
            if (!_columns.Contains(item)) { _columns.Add(item); }
            SortColumnsBySaveOrder();
        }
    }

    /// <summary>
    /// Nimmt die Spalte aus der Reihenfolge; die Basis meldet den Journal-Block.
    /// </summary>
    protected override void UnregisterItem(ColumnItem item) {
        lock (_spaltenLock) { _ = _columns.Remove(item); }
    }

    /// <summary>
    /// Verworfene Spalten fallen sofort aus der Reihenfolge.
    /// </summary>
    protected override void OnItemDisposed(ColumnItem item) {
        base.OnItemDisposed(item);
        lock (_spaltenLock) { _ = _columns.Remove(item); }
    }

    /// <summary>
    /// Räumt die Definition ohne die Spalten ab: Die Spalten gehören der Tabelle
    /// (Table.Column) und dürfen beim Verwerfen der Definition nie mitverworfen
    /// werden — die Basis räumt mit disposing=false ohne Item-Verwerfen.
    /// </summary>
    protected override void Dispose(bool disposing) => base.Dispose(false);

    /// <summary>
    /// Reicht Spalten-Änderungen nicht weiter: Die Spalten journalt die
    /// ColumnCollection an ihrer eigenen Stelle; die Definition hält nur Verweise.
    /// </summary>
    public override void ChildFragmentChanged(object? sender, FragmentChangedEventArgs e) {
        // Absichtlich leer: Spalten-Änderungen laufen über die ColumnCollection in deren eigenem Journal-Pfad.
    }

    #endregion

    #region IFragmentStoreable

    /// <summary>
    /// Empfänger-Typen der Unique-Wert-Definition im binären Fragment-Format.
    /// Nur der Definition selbst bekannt.
    /// </summary>
    private enum UniqueFragmentType : byte {

        /// <summary>
        /// Spalten der Definition; Content = ColumnKeys als ListSet.
        /// </summary>
        Columns = 1
    }

    /// <summary>
    /// Verständlicher Name eines Empfänger-Typs im eigenen Zahlraum: Der Listen-,
    /// Nav- oder Chunk-Satz leitet den Zahlraum der Spalte ein, sonst eigener
    /// Raum; unbekannte Werte liefern die Zahl.
    /// </summary>
    public static string GetNameOf(ReadOnlySpan<FragmentRecord> path) {
        if (path.Length == 0) { return string.Empty; }

        if (path.Length == 1 && path[0].TagType == FragmentTagType.None) { return ((UniqueFragmentType)path[0].LeafType).ToString(); }

        return path[0].TagType is FragmentTagType.ItemPath or FragmentTagType.ItemList or FragmentTagType.ItemListChunk
            ? ColumnItem.GetNameOf(path[1..])
            : ((UniqueFragmentType)path[^1].LeafType).ToString();
    }

    /// <summary>
    /// Schreibt die Definition: die Spalten-Schlüssel als Columns-Satz in
    /// Save-Order. Eine Unique-Wert-Definition hat keine Sub-Items.
    /// </summary>
    public override bool SerializeCore(Stream stream, int depth) {
        if (KeyColumns.Count == 0) { return true; }

        return FragmentRecord.Append(stream, depth, UniqueFragmentType.Columns, ColumnKeys());
    }

    /// <summary>
    /// Verarbeitet den Definitions-Block; der Content der Spalten enthält die
    /// ColumnKeys als ListSet-Einträge. Der eigene Schlüssel bleibt fest — er kommt
    /// aus dem Namens-Satz und wird nicht aus den Spalten abgeleitet.
    /// </summary>
    public override bool DeserializeThis(Stream stream, FragmentRecord record) {
        switch ((UniqueFragmentType)record.LeafType) {
            case UniqueFragmentType.Columns:
                // Erst leeren: Ein wiederverwendetes Objekt bleibt damit beim
                // Wieder-Einspielen des Blocks idempotent.
                List<ColumnItem> bestand;

                lock (_spaltenLock) { bestand = [.. _columns]; }

                foreach (var thisColumn in bestand) { _ = Remove(thisColumn.KeyName, ChangeFlags.None, string.Empty); }

                foreach (var thisc in record.ListContent) {
                    if (Table.Column[thisc] is { IsDisposed: false } c) { _ = Add(c, ChangeFlags.None, string.Empty); }
                }

                return true;

            default:
                // Unbekannte Blätter und Nav-/Listen-/Journal-Sätze: das Gerüst der Basis
                return base.DeserializeThis(stream, record);
        }
    }

    /// <summary>
    /// Übernimmt die Spalten der Quelle (in der eigenen Tabelle aufgelöst); die
    /// komplette Änderung meldet ein einziges Columns-Blatt. Der eigene Schlüssel
    /// bleibt fest, Aufnahme und Entfernung meldet die Sammlung.
    /// </summary>
    public override string Update(IFragmentStoreable source, string comment) {
        if (source is not UniqueValueDefinition sourceDefinition) { return "Quelltyp ungültig"; }

        List<string> neueKeys = sourceDefinition.KeyColumns.Select(c => c.KeyName).ToList();

        if (!neueKeys.IsDifferentTo(ColumnKeys())) { return string.Empty; }

        List<ColumnItem> bestand;

        lock (_spaltenLock) { bestand = [.. _columns]; }

        foreach (var thisColumn in bestand) { _ = Remove(thisColumn.KeyName, ChangeFlags.None, string.Empty); }

        foreach (var thisColumn in sourceDefinition.KeyColumns) {
            if (Table.Column[thisColumn.KeyName] is { IsDisposed: false } c) { _ = Add(c, ChangeFlags.None, string.Empty); }
        }

        OnFragmentChanged(new FragmentChangedEventArgs(this, UniqueFragmentType.Columns, ColumnKeys(), comment));

        return string.Empty;
    }

    #endregion
}
