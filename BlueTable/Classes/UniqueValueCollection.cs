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
    public static string GetNameOf(ReadOnlySpan<FragmentRecord> path) => CollectionNameOf(path, UniqueValueDefinition.GetNameOf);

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
    /// Verwirft die Collection, wenn die gebundene Tabelle verworfen wird.
    /// </summary>
    public void TableDisposed(object? sender, System.EventArgs e) => Dispose();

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
    /// Erzeugt die Definition zum Schlüssel des Namens-Satzes. Die frische Definition
    /// trägt zunächst „LEER“ und bucht sich beim Einlesen der Spalten selbst unter
    /// dem Zielschlüssel um.
    /// </summary>
    protected override UniqueValueDefinition? Create(string keyName, string typeName) =>
        Table is { IsDisposed: false } tb ? new UniqueValueDefinition(tb, []) : null;



    #endregion
}
