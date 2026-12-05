// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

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
    /// Reihenfolge-Träger der Ansichten; Ordered, IndexOf, Move und Swap pflegt
    /// die Basis darüber.
    /// </summary>
    protected override List<ColumnViewCollection>? OrderedList() => _internal;

    /// <summary>
    /// Nimmt die Ansicht in die Eigenreihenfolge auf; die Journal-Meldung macht die Basis.
    /// </summary>
    protected override void RegisterItem(ColumnViewCollection item, ChangeFlags reason) => _internal.Add(item);

    /// <summary>
    /// Nimmt die Ansicht aus der Eigenreihenfolge.
    /// </summary>
    protected override void UnregisterItem(ColumnViewCollection item) => _ = _internal.Remove(item);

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
    /// jede Ansicht anhand ihrer Position reparieren
    /// Die Ereignis-Unterdrückung übernimmt der Aufrufer (Table.Repair) über die Kaskade.
    /// </summary>
    public override void Repair() {
        if (Table is not { IsDisposed: false } tb) { return; }

        // Neue Ansichten brauchen vorab einen eindeutigen Namen: Das Add legt
        // am KeyName ab und nimmt keine zweite Ansicht mit gleichem Key auf.
        while (Count < 2) {
            var view = new ColumnViewCollection(tb);
            var num = Count;
            do {
                num++;
                if (num == 1) { view.KeyName = "Alle Spalten"; }
                else if (num == 2) { view.KeyName = "Standard"; }
                else { view.KeyName = "Ansicht " + num; }
            } while (Contains(view.KeyName));

            _ = Add(view, ChangeFlags.None);
        }

        base.Repair();
    }

    private void _table_Disposed(object? sender, System.EventArgs e) => Dispose();

    /// <summary>
    /// Löst die Tabelle; die Ansichten und Events übernimmt die Basis.
    /// </summary>
    protected override void OnDisposing(bool disposing) {
        if (disposing) {
            Table = null;
        }
    }

    #endregion

    #region IFragmentStoreable

    /// <summary>
    /// Erzeugt die Ansicht zum Schlüssel des ItemAdd-Kopfs; liegt der
    /// Schlüssel bereits in der Ablage, wird die Instanz nur ans Ende der
    /// Eigenreihenfolge neu positioniert — die Datei-Reihenfolge ist maßgeblich.
    /// </summary>
    protected override ColumnViewCollection? CreateItem(string keyName, string typeName) {
        if (Table is not { IsDisposed: false } table) { return null; }

        if (GetByKey(keyName) is { } existing) {
            _ = Add(existing, int.MaxValue, ChangeFlags.None); // Bekannte Instanz: nur neu positionieren
            return existing;
        }

        return new ColumnViewCollection(table, keyName);
    }

    /// <summary>
    /// Schreibt die Ansichten in der eigenen Reihenfolge
    /// (Index 0 = Standard-Ansicht); das Envelope übernimmt die Basis.
    /// </summary>
    protected override List<ColumnViewCollection> SaveOrder() => [.. _internal];

    #endregion
}
