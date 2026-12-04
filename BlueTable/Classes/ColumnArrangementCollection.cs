// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.IO;

namespace BlueTable.Classes;

/// <summary>
/// Beobachtbare Sammlung der Spaltenanordnungen (Ansichten) der Tabelle. Zwei
/// Betriebsarten: Im Legacy-Format läuft jede Änderung als ganzer
/// Ansichten-Satz über den ColumnArrangements-Setter der Tabelle. Im binären
/// Fragment-Format reichen Add, Remove und granulare Ersetzungen
/// FragmentChanged mit dem fertigen ColumnArrangements-Navigationspfad bis zur
/// Tabelle durch, die sie als gezielte Änderung in die Fragmentdatei schreibt.
/// Die Reihenfolge der Ansichten führt sie selbst (_internal) — Index 0 ist die
/// Standard-Ansicht.
/// </summary>
public sealed class ColumnArrangementCollection : KeyedItemCollection<ColumnViewCollection>, IHasTable {

    /// <summary>
    /// Verständlicher Name eines Empfänger-Typs im Ansichten-Pfad: Der Listen-,
    /// Nav- oder Chunk-Satz (ItemPath, ItemList, ItemListChunk) leitet den
    /// Zahlraum der Ansicht ein, sonst eigener Raum; unbekannte Werte liefern die Zahl.
    /// </summary>
    public static string GetNameOf(ReadOnlySpan<FragmentRecord> path) {
        if (path.Length == 1) { return StageNameOf(path[0]); }

        return path[0].TagType is FragmentTagType.ItemPath or FragmentTagType.ItemList or FragmentTagType.ItemListChunk
            ? ColumnViewCollection.GetNameOf(path[1..])
            : ((FragmentTagType)path[^1].ValueId).ToString();
    }

    #region Fields

    /// <summary>
    /// Reihenfolge-Träger der Ansichten; parallel dazu liegt die
    /// Schlüssel-Ablage der Basis (Internal).
    /// </summary>
    private readonly List<ColumnViewCollection> _internal = [];

    #endregion

    #region Constructors

    /// <summary>
    /// Erstellt die Sammlung; die Tabellen-Referenz wird zum Erzeugen neuer
    /// Ansichten beim Einlesen benötigt.
    /// </summary>
    public ColumnArrangementCollection(Table? table) {
        Table = table;
    }

    #endregion

    #region Properties

    /// <summary>
    /// Die zugehörige Tabelle.
    /// </summary>
    public Table? Table { get; private set; }

    /// <summary>
    /// Die Ansicht an der gespeicherten Position; Index 0 ist die Standard-Ansicht.
    /// </summary>
    public ColumnViewCollection this[int index] => _internal[index];

    #endregion

    #region Methods

    /// <summary>
    /// Reihenfolge-Träger der Ansichten; Ordered, IndexOf, Move und Swap pflegt
    /// die Basis darüber.
    /// </summary>
    protected override List<ColumnViewCollection>? OrderedList() => _internal;

    /// <summary>
    /// Nach einer erfolgreichen Aufnahme: die Ansicht in die Eigenreihenfolge übernehmen.
    /// </summary>
    protected override void OnItemAdded(ColumnViewCollection item, ChangeFlags reason) {
        _internal.Add(item);
        base.OnItemAdded(item, reason);
    }

    /// <summary>
    /// Nach einer erfolgreichen Entfernung: die Ansicht aus der Eigenreihenfolge nehmen.
    /// </summary>
    protected override void OnItemRemoved(ColumnViewCollection item, ChangeFlags reason) {
        _ = _internal.Remove(item);
        base.OnItemRemoved(item, reason);
    }

    /// <summary>
    /// Nimmt die Ansicht an der Position auf; liegt sie bereits in der Ablage,
    /// wird sie nur neu positioniert — die Datei-Reihenfolge ist maßgeblich.
    /// </summary>
    public bool Add(ColumnViewCollection? item, int index, ChangeFlags reason) {
        if (item is null || IsDisposed) { return false; }

        if (GetByKey(item.KeyName) is { } bekannt) {
            // Bereits in der Ablage: nur fortführen, wenn es dieselbe Instanz ist (Neupositionierung beim Laden).
            if (!ReferenceEquals(bekannt, item)) { return false; }
        } else if (!Add(item, reason)) { return false; } // Standard-Aufnahme: Ablage, Verdrahtung, Journal

        // Position einhalten
        _ = _internal.Remove(item);
        _internal.Insert(Math.Min(index, _internal.Count), item);
        OnItemsChanged();

        return true;
    }

    /// <summary>
    /// Repariert die Ansichten: mindestens zwei Anordnungen sicherstellen und
    /// jede Ansicht anhand ihrer Position reparieren (Index 0 = Standard-Ansicht).
    /// </summary>
    public override void Repair() {
        if (Table is not { IsDisposed: false } tb) { return; }

        // Reparatur ist ein Systempfad: alle Ansichts-Änderungen ereignisstumm,
        // der Suppress kaskadiert über die Verdrahtung auf die Ansichten und Einträge.
        EventSuppressor.Suppress();
        try {
            while (Count < 2) { _ = Add(new ColumnViewCollection(tb), ChangeFlags.None); }

            base.Repair();
        } finally {
            _ = EventSuppressor.Resume();
        }
    }

    #endregion

    #region IFragmentStoreable

    /// <summary>
    /// Erzeugt die Ansicht zum ItemAdd-Kopf des Segment-Anfangs; liegt der
    /// Schlüssel bereits in der Ablage, wird die Instanz nur ans Ende der
    /// Eigenreihenfolge neu positioniert — die Datei-Reihenfolge ist maßgeblich.
    /// </summary>
    protected override ColumnViewCollection? CreateItem(FragmentRecord first) {
        if (Table is not { IsDisposed: false } table) { return null; }

        if (GetByKey(first.KeyNameContent) is { } existing) {
            _ = Add(existing, int.MaxValue, ChangeFlags.None); // Bekannte Instanz: nur neu positionieren
            return existing;
        }

        return new ColumnViewCollection(table, first.KeyNameContent);
    }

    /// <summary>
    /// Übernimmt ein Journal-Add-Blatt: die Ansicht wird anhand des Schlüssels
    /// (Blatt-Inhalt bzw. Nav-Schlüssel) idempotent erzeugt; ihre Einträge tragen
    /// die Property-Blätter.
    /// </summary>
    protected override bool ApplyItemAdd(string keyName, string typeName) => GetOrCreateItem(keyName) is not null;

    /// <summary>
    /// Liefert die Ansicht unter dem Schlüssel; fehlt sie, wird sie erzeugt und
    /// aufgenommen (Journal kann vor der Aufnahme eintreffen).
    /// </summary>
    protected override ColumnViewCollection? GetOrCreateItem(string keyName) {
        if (GetByKey(keyName) is { } view) { return view; }

        if (Table is not { IsDisposed: false } table) { return null; }

        var neu = new ColumnViewCollection(table, keyName);
        _ = Add(neu);
        return neu;
    }

    /// <summary>
    /// Schreibt die Ansichten als ItemList-Satz in der eigenen Reihenfolge
    /// (Index 0 = Standard-Ansicht).
    /// </summary>
    public override bool SerializeCore(Stream stream, int depth) {
        if (IsDisposed) { return true; }

        return FragmentRecord.Append(stream, depth, FragmentTagType.ItemList, _internal);
    }

    #endregion
}
