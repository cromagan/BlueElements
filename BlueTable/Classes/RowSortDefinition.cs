// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.IO;

namespace BlueTable.Classes;

public sealed class RowSortDefinition : KeyedItemCollection<ColumnViewItem>, IHasTable, IEditable, IEquatable<RowSortDefinition> {

    #region Enums

    /// <summary>
    /// Fragment-Typen der Sortier-Definition im binären Fragment-Format.
    /// Nur der Definition selbst bekannt.
    /// </summary>
    private enum SortDefinitionFragmentType : byte {

        /// <summary>
        /// Key-Name einer Sortier-Spalte (Blatt-Wert; die Spalte wird nur
        /// aufgelöst, nicht neu angelegt). Nur noch Alt-Dateien.
        /// </summary>
        [Obsolete] // 13.12.2026
        ColumnKeyName = 1,

        /// <summary>
        /// Absteigend sortieren.
        /// </summary>
        Reverse = 2,

        /// <summary>
        /// Reihenfolge der Sortier-Spalten als komplette Liste (ListSet;
        /// Einträge = Spalten-Schlüssel in Zielreihenfolge). Nur Journal-Satz —
        /// die Voll-Speicherung trägt die Reihenfolge über die Schreib-
        /// Reihenfolge des ItemList-Satzes.
        /// </summary>
        ColumnsList = 3
    }

    #endregion

    #region Fields

    /// <summary>
    /// Reihenfolge-Träger der Sortier-Spalten; Enumeration, IndexOf, Move
    /// und Swap pflegen die Basis darüber. Alle Zugriffe laufen über
    /// _orderLock, weil die Spalten-Einträge aus Parallel-Threads heraus
    /// verworfen werden können (Dispose der Ansichts-Sammlungen).
    /// </summary>
    private readonly List<ColumnViewItem> _order = [];

    /// <summary>
    /// Schützt _order gegen parallele Zugriffe.
    /// </summary>
    private readonly object _orderLock = new();

    #endregion

    #region Constructors

    public RowSortDefinition(Table table, JsonObject toParse) {
        Table = table;
        Reverse = toParse.GetBool("Reverse");

        foreach (var thisc in toParse.GetStringList("Columns")) {
            if (SortedColumnByName(thisc) is { } c) { _ = Add(c, ChangeFlags.None, string.Empty); }
        }
    }

    public RowSortDefinition(Table table, ColumnViewItem? colum, bool reverse) {
        Table = table;
        Reverse = reverse;

        if (colum is { IsDisposed: false }) { _ = Add(colum, ChangeFlags.None, string.Empty); }
    }

    public RowSortDefinition(Table table, ColumnItem? colum, bool reverse) : this(table, colum is { IsDisposed: false } ? new ColumnViewItem(colum) : null, reverse) { }

    public RowSortDefinition(Table table, List<ColumnItem> column, bool reverse) {
        Table = table;
        Reverse = reverse;

        foreach (var thisColumn in column) {
            if (thisColumn is { IsDisposed: false } c) { _ = Add(new ColumnViewItem(c), ChangeFlags.None, string.Empty); }
        }
    }

    #endregion

    #region Properties

    public string CaptionForEditor => "Sortierung";

    /// <summary>
    /// Es wird absteigend sortiert, der größte Wert kommt zuerst.
    /// </summary>
    public bool Reverse {
        get => _reverse;
        private set {
            if (_reverse == value) { return; }
            _reverse = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, SortDefinitionFragmentType.Reverse, value, "Property intern geändert"));
        }
    }

    private bool _reverse;

    public Table Table { get; }

    /// <summary>
    /// Die Sammlung ist einsatzbereit, solange die Tabelle lebt.
    /// </summary>
    protected override bool IsUsable => Table is { IsDisposed: false };


    /// <summary>
    /// Reihenfolge-Träger der Sortier-Spalten; das Schreiben übernimmt die
    /// übergebene Reihenfolge (bekannte Einträge vorab, Rest hinten) und meldet
    /// die neue Reihenfolge als Journal-Satz (ColumnsList); Laden, Journal-Nachspiel
    /// und Reparatur sind über die Ereignis-Guards stumm.
    /// </summary>
    public override IReadOnlyList<ColumnViewItem>? Order {
        get {
            lock (_orderLock) { return [.. _order]; }
        }

        set {
            if (value is not { } reihenfolge) { return; }

            List<ColumnViewItem> geordnet = [];
            var geaendert = false;
            List<string> neueNamen = [];

            lock (_orderLock) {
                foreach (var thisViewItem in reihenfolge) {
                    if (ReferenceEquals(GetByKey(thisViewItem.KeyName), thisViewItem) && !geordnet.Contains(thisViewItem)) { geordnet.Add(thisViewItem); }
                }

                foreach (var thisViewItem in _order) {
                    if (!geordnet.Contains(thisViewItem)) { geordnet.Add(thisViewItem); }
                }

                if (geordnet.IsDifferentTo(_order)) {
                    _order.Clear();
                    _order.AddRange(geordnet);
                    neueNamen = geordnet.Select(thisColumn => thisColumn.KeyName).ToList();
                    geaendert = true;
                }
            }

            if (geaendert) { OnFragmentChanged(new FragmentChangedEventArgs(this, SortDefinitionFragmentType.ColumnsList, neueNamen, "Sortierreihenfolge geändert")); }
        }
    }

    #endregion

    #region Methods

    public bool Equals(RowSortDefinition? other) {
        if (other is null) { return false; }

        List<string> eigene;
        List<string> fremde;

        lock (_orderLock) { eigene = [.. _order.Select(x => x.ColumnName ?? string.Empty)]; }
        lock (other._orderLock) { fremde = [.. other._order.Select(x => x.ColumnName ?? string.Empty)]; }

        return Reverse == other.Reverse && !eigene.IsDifferentTo(fremde);
    }

    public override bool Equals(object? obj) => Equals(obj as RowSortDefinition);

    public override int GetHashCode() {
        List<string> namen;

        lock (_orderLock) { namen = [.. _order.Select(x => x.ColumnName ?? string.Empty)]; }

        var hash = new HashCode();
        hash.Add(Reverse);
        foreach (var item in namen) {
            hash.Add(item);
        }
        return hash.ToHashCode();
    }

    /// <summary>
    /// Schreibt die Sortierung als JSON-Objekt mit Reverse und Columns.
    /// </summary>
    public JsonObject ToJson() {
        JsonObject result = new();
        result.Set("Reverse", Reverse);

        lock (_orderLock) { result.Set("Columns", _order.Select(thisColumn => thisColumn.ColumnName ?? string.Empty)); }

        return result;
    }

    public List<string> ParseableItems() {
        List<string> result = [];
        result.ParseableAdd("Reverse", Reverse);

        lock (_orderLock) { result.ParseableAdd("Columns", _order.Select(thisColumn => thisColumn.ColumnName ?? string.Empty), true); }

        return result;
    }

    public override void Repair() {
        List<ColumnViewItem> bestand;

        lock (_orderLock) { bestand = [.. _order]; }
        if (bestand.Count == 0) { return; }
        if (Table is not { IsDisposed: false } tb) { return; }
        if (!string.IsNullOrEmpty(tb.IsValueEditable(string.Empty))) { return; }

        foreach (var thisColumn in bestand) {
            if (IsSortColumnInvalid(thisColumn)) { _ = Remove(thisColumn.KeyName, ChangeFlags.None, string.Empty); }
        }
    }

    public List<RowItem> SortedRows(IEnumerable<RowItem> rows) {
        var order = Order;
        var reverse = Reverse;
        var sortedList = rows.OrderBy(item => item.CompareKey(order)).ToList();

        if (reverse) { sortedList.Reverse(); }
        return sortedList;
    }

    public override string ToString() => ParseableItems().FinishParseable();

    /// <summary>
    /// True, wenn die Spalte an der Sortierung beteiligt ist. Echte Spalten
    /// werden über ihre ColumnItem-Referenz erkannt, virtuelle über ihren Namen.
    /// </summary>
    public bool UsedForRowSort(ColumnItem? column) {
        List<ColumnViewItem> bestand;

        lock (_orderLock) { bestand = [.. _order]; }
        return bestand.Count != 0 && column is not null && bestand.Exists(thisColumn => thisColumn.Column == column);
    }

    /// <summary>
    /// True, wenn die Spalte an der Sortierung beteiligt ist.
    /// </summary>
    public bool UsedForRowSort(ColumnViewItem? column) {
        List<ColumnViewItem> bestand;

        lock (_orderLock) { bestand = [.. _order]; }
        return bestand.Count != 0 && column is not null && bestand.Exists(thisColumn => SameSortColumn(thisColumn, column));
    }

    private static bool IsSortColumnInvalid(ColumnViewItem c) =>
        c is not { IsDisposed: false }
        || c.Column is { IsDisposed: true }
        || (c.Column is null && string.IsNullOrEmpty(c.StorageKey));

    private static bool SameSortColumn(ColumnViewItem? a, ColumnViewItem? b) {
        if (a is null || b is null) { return false; }
        if (a.Column is not null || b.Column is not null) { return a.Column == b.Column; }
        return string.Equals(a.ColumnName, b.ColumnName, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Löst einen Spaltennamen zur Sortierspalte auf. Virtuelle Spalten
    /// (VIR_-Präfix) werden generisch über ihren Typnamen erzeugt — derselbe
    /// Mechanismus wie in ColumnViewItem.Create.
    /// </summary>
    private ColumnViewItem? SortedColumnByName(string name) {
        if (string.IsNullOrEmpty(name)) { return null; }

        if (name.StartsWith("VIR_", StringComparison.OrdinalIgnoreCase)) { return ParseableItem.NewByTypeName<ColumnViewItem>(name); }

        if (Table.Column[name] is not { IsDisposed: false } c) { return null; }
        return new ColumnViewItem(c);
    }

    #endregion

    #region KeyedItemCollection

    /// <summary>
    /// Erzeugt den Sortier-Eintrag zum Schlüssel des ItemAdd-Kopfs: virtueller
    /// Subtyp oder echte Spalte; null, wenn der Schlüssel zu keiner Spalte gehört.
    /// </summary>
    protected override ColumnViewItem? Create(string keyName, string typeName) => SortedColumnByName(keyName);

    /// <summary>
    /// Trägt den Eintrag nach der Aufnahme in die Eigenreihenfolge ein.
    /// </summary>
    protected override void RegisterItem(ColumnViewItem item, ChangeFlags reason) {
        lock (_orderLock) {
            if (!_order.Contains(item)) { _order.Add(item); }
        }
    }

    /// <summary>
    /// Nimmt den Eintrag aus der Eigenreihenfolge; die Basis meldet den Journal-Block.
    /// </summary>
    protected override void UnregisterItem(ColumnViewItem item) {
        lock (_orderLock) { _ = _order.Remove(item); }
    }

    /// <summary>
    /// Verworfene Einträge fallen sofort aus der Eigenreihenfolge.
    /// </summary>
    protected override void OnItemDisposed(ColumnViewItem item) {
        base.OnItemDisposed(item);
        lock (_orderLock) { _ = _order.Remove(item); }
    }

    #endregion

    #region IFragmentStoreable

    /// <summary>
    /// Verständlicher Name eines Empfänger-Typs im Sortier-Pfad: Der Listen-,
    /// Nav- oder Chunk-Satz leitet den Zahlraum des Eintrags ein, sonst eigener
    /// Raum; unbekannte Werte liefern die Zahl.
    /// </summary>
    public static string GetNameOf(ReadOnlySpan<FragmentRecord> path) {
        if (path.Length == 0) { return string.Empty; }

        if (path.Length == 1 && path[0].TagType == FragmentTagType.None) { return ((SortDefinitionFragmentType)path[0].LeafType).ToString(); }

        return path[0].TagType is FragmentTagType.ItemPath or FragmentTagType.ItemList or FragmentTagType.ItemListChunk
            ? ColumnViewItem.GetNameOf(path[1..])
            : ((SortDefinitionFragmentType)path[^1].LeafType).ToString();
    }

    /// <summary>
    /// Schreibt die Sortier-Definition: Reverse-Blatt, danach die Sortier-Spalten
    /// als ItemList-Satz in Eigenreihenfolge (Gerüst der Basis).
    /// </summary>
    public override bool SerializeCore(Stream stream, int depth) {
        if (IsDisposed) { return true; }

        var allok = FragmentRecord.Append(stream, depth, SortDefinitionFragmentType.Reverse, Reverse);

        allok &= base.SerializeCore(stream, depth);

        return allok;
    }

    /// <summary>
    /// Verarbeitet die eigenen Blätter im Switch; Nav-, Listen- und Journal-Sätze
    /// übernimmt das Gerüst der Basis. Reverse wird stumm angewendet — das
    /// Bubbling wäre beim Laden/Replay ein Echo ins Journal.
    /// </summary>
    public override bool DeserializeThis(Stream stream, FragmentRecord record) {
        switch ((SortDefinitionFragmentType)record.LeafType) {
            case SortDefinitionFragmentType.Reverse:
                _reverse = record.BoolContent;
                return true;

            case SortDefinitionFragmentType.ColumnKeyName:
                // Nur noch Alt-Dateien (vor dem ColumnsList-Blatt). Dopplungen
                // übersprungen, damit das mehrfache Einlesen eines kompletten
                // Blocks (Chunk-Format) nicht akkumuliert.
                if (SortedColumnByName(record.StringContent) is { } target && GetByKey(target.KeyName) is null) { _ = Add(target, ChangeFlags.None, string.Empty); }

                return true;

            case SortDefinitionFragmentType.ColumnsList:
                // Vorab leeren, dann die Namen still aufnehmen — akkumulationsfrei
                // beim mehrfachen Einlesen (Chunk-Format) und im Journal-Nachspiel.
                List<ColumnViewItem> bestand;

                lock (_orderLock) { bestand = [.. _order]; }

                foreach (var thisColumn in bestand) { _ = Remove(thisColumn.KeyName, ChangeFlags.None, string.Empty); }

                foreach (var thisName in record.ListContent) {
                    if (SortedColumnByName(thisName) is { } newTarget) { _ = Add(newTarget, ChangeFlags.None, string.Empty); }
                }

                return true;

            default:
                // Nav-, Listen- und übrige Sätze: das Gerüst der Basis
                return base.DeserializeThis(stream, record);
        }
    }

    /// <summary>
    /// Übernimmt Richtung und Sortier-Spalten aus der Quelle; die Spalten werden
    /// in der eigenen Tabelle aufgelöst — fehlende werden übersprungen, nicht neu
    /// angelegt. Der Umbau läuft ereignisstumm; die komplette Änderung meldet ein
    /// einziges ColumnsList-Blatt, Reverse ihr eigenes.
    /// </summary>
    public override string Update(IFragmentStoreable source, string comment) {
        if (source is not RowSortDefinition sourceDefinition) { return "Quelltyp ungültig"; }
        if (Equals(sourceDefinition)) { return string.Empty; } // Kein Journal-Echo bei identischer Definition

        Reverse = sourceDefinition.Reverse;

        List<string> zielNamen = (sourceDefinition.Order ?? []).Select(thisColumn => thisColumn.ColumnName ?? string.Empty).ToList();

        if (!zielNamen.IsDifferentTo(Keys())) { return string.Empty; }

        List<ColumnViewItem> bestand;

        lock (_orderLock) { bestand = [.. _order]; }

        foreach (var thisColumn in bestand) { _ = Remove(thisColumn.KeyName, ChangeFlags.None, string.Empty); }

        foreach (var thisName in zielNamen) {
            if (SortedColumnByName(thisName) is { } target) { _ = Add(target, ChangeFlags.None, string.Empty); }
        }

        OnFragmentChanged(new FragmentChangedEventArgs(this, SortDefinitionFragmentType.ColumnsList, zielNamen, comment));

        return string.Empty;
    }

    #endregion
}
