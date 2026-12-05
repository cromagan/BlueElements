// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

namespace BlueTable.Classes;

/// <summary>
/// Beobachtbare Sammlung der Unique-Wert-Definitionen der Tabelle. Zwei
/// Betriebsarten: Im Legacy-Format läuft jede Änderung als ganzer
/// Definitions-Satz über den UniqueValues-Setter der Tabelle. Im binären
/// Fragment-Format reichen Add, Remove und granulare Ersetzungen
/// FragmentChanged mit dem fertigen Uniques-Navigationspfad bis zur Tabelle durch,
/// die sie als gezielte Änderung in die Fragmentdatei schreibt.
/// </summary>
public sealed class UniqueValueCollection : KeyedItemCollection<UniqueValueDefinition>, IHasTable {

    /// <summary>
    /// Verständlicher Name eines Empfänger-Typs im Unique-Pfad: Der Listen-,
    /// Nav- oder Chunk-Satz (ItemPath, ItemList, ItemListChunk) leitet den
    /// Zahlraum der Definition ein, sonst eigener Raum; unbekannte Werte
    /// liefern die Zahl.
    /// </summary>
    public static string GetNameOf(ReadOnlySpan<FragmentRecord> path) {
        if (path.Length == 1) { return StageNameOf(path[0]); }

        return path[0].TagType is FragmentTagType.ItemPath or FragmentTagType.ItemList or FragmentTagType.ItemListChunk
            ? UniqueValueDefinition.GetNameOf(path[1..])
            : ((FragmentTagType)path[^1].ValueId).ToString();
    }

    #region Constructors

    /// <summary>
    /// Erstellt die Sammlung; die Tabellen-Referenz wird zum Erzeugen neuer
    /// Definitionen beim Einlesen benötigt.
    /// </summary>
    public UniqueValueCollection(Table? table) {
        Table = table;
    }

    /// <summary>
    /// Erstellt die Sammlung mit Startbestand; gleichnamige Doppel werden verworfen.
    /// </summary>
    public UniqueValueCollection(Table? table, IEnumerable<UniqueValueDefinition> uniques) {
        Table = table;
        _ = AddRange(uniques);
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
    /// Liefert die Definition unter dem Schlüssel; fehlt sie, wird sie erzeugt
    /// und aufgenommen (Journal kann vor der Aufnahme eintreffen). Die leere
    /// Definition trägt zunächst „LEER“ und wird sofort unter dem Ziel-Schlüssel
    /// gebucht, damit nachfolgende Blätter sie unter diesem finden.
    /// </summary>
    protected override UniqueValueDefinition? GetOrCreateItem(string keyName) {
        if (GetByKey(keyName) is { } unique) { return unique; }

        if (CreateItem(keyName, string.Empty) is not { } neu) { return null; }

        if (Add(neu, ChangeFlags.None)) {
            _ = RenameKey(neu.KeyName, keyName);
        }

        return neu;
    }

    /// <summary>
    /// Bucht eine Definition, deren Schlüssel sich außerhalb der Ablage geändert
    /// hat (Repair ergänzt z. B. die Chunk-Spalte), unter dem neuen Schlüssel neu
    /// ein — ohne Journal-Satz.
    /// </summary>
    internal void RefreshKey(string oldKey, UniqueValueDefinition item) {
        if (IsDisposed || oldKey is not { Length: > 0 }) { return; }

        if (GetByKey(item.KeyName) == item) { return; }

        _ = RenameKey(oldKey, item.KeyName);
    }

    private void _table_Disposed(object? sender, System.EventArgs e) => Dispose();

    /// <summary>
    /// Löst die Tabelle; die Definitionen und Events übernimmt die Basis.
    /// </summary>
    protected override void OnDisposing(bool disposing) {
        if (disposing) {
            Table = null;
        }
    }

    #endregion

    #region IFragmentStoreable

    /// <summary>
    /// Erzeugt die Definition zum Schlüssel des Namens-Satzes; den Inhalt
    /// (Spalten) liefert der Block der Definition, die Übernahme in die Sammlung
    /// macht die Basis (bestehende Instanzen behalten ihre Identität).
    /// </summary>
    protected override UniqueValueDefinition? CreateItem(string keyName, string typeName) {
        if (Table is not { IsDisposed: false } tb) { return null; }

        return new(tb, []);
    }



    #endregion
}
