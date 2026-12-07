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
/// Die Reihenfolge der Ansichten führt sie selbst (Order) — Index 0 ist die
/// Standard-Ansicht.
/// </summary>
public sealed class ColumnArrangementCollection : KeyedItemCollection<ColumnViewCollection>, IHasTable {

    /// <summary>
    /// Verständlicher Name eines Empfänger-Typs im Ansichten-Pfad: Der Listen-,
    /// Nav- oder Chunk-Satz (ItemPath, ItemList, ItemListChunk) leitet den
    /// Zahlraum der Ansicht ein, sonst eigener Raum; unbekannte Werte liefern die Zahl.
    /// </summary>
    public static string GetNameOf(ReadOnlySpan<FragmentRecord> path) => CollectionNameOf(path, ColumnViewCollection.GetNameOf);

    #region Enums

    /// <summary>
    /// Empfänger-Typen der Sammlung im binären Fragment-Format; die Ansichten
    /// selbst laufen als ItemList-/ItemAdd-Sätze des Basis-Gerüsts.
    /// </summary>
    private enum ArrangementFragmentType : byte {

        /// <summary>
        /// Reihenfolge der Ansichten; Content = Schlüssel-Liste in Zielreihenfolge.
        /// </summary>
        ViewOrder = 21
    }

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
        private set => field = this.BindTable(field, value);
    }

    private List<ColumnViewCollection> _order = [];

    /// <summary>
    /// Reihenfolge der Ansichten; Index 0 ist die Standard-Ansicht. Die
    /// Mitgliedschaft führt die Ablage — die Eigenliste liefert nur die
    /// Abfolge: Fehlende Ansichten rücken hinten nach, entfernte fallen
    /// heraus. Jede Neuordnung — direkte Zuweisung wie Move, Swap und
    /// InsertAt der Basis — läuft über den Setter und wird als Journal-Satz
    /// (ViewOrder) gemeldet.
    /// </summary>
    public override IReadOnlyList<ColumnViewCollection> Order {
        get {
            return  _order;
        }
        set {
            if (value is not { } reihenfolge) { return; }

            // "Alle Spalten" immer an Position 0
            List<ColumnViewCollection> neu = [.. reihenfolge];
            if (neu.FirstOrDefault(v => string.Equals(v.KeyName, "Alle Spalten", StringComparison.OrdinalIgnoreCase)) is { } alleSpalten) {
                _ = neu.Remove(alleSpalten);
                neu.Insert(0, alleSpalten);
            }

            if (neu.IsDifferentTo(Order)) {
                _order = neu;
                OnFragmentChanged(new FragmentChangedEventArgs(this, ArrangementFragmentType.ViewOrder, _order.ToListOfString(), "Reihenfolge der Ansichten geändert"));
            }
        }
    }

    #endregion

    #region Methods

    /// <summary>
    /// Nimmt die Ansicht an der Position auf; liegt sie bereits in der Ablage,
    /// wird sie nur neu positioniert — die Datei-Reihenfolge ist maßgeblich.
    /// </summary>
    public bool Add(ColumnViewCollection? item, int index, ChangeFlags reason) {
        if (item is null || IsDisposed) { return false; }

        if (GetByKey(item.KeyName) is { } bekannt) {
            // Bereits in der Ablage: nur fortführen, wenn es dieselbe Instanz ist (Neupositionierung beim Laden).
            if (!ReferenceEquals(bekannt, item)) { return false; }
        } else if (Add(item, reason).IsFailed) { return false; } // Standard-Aufnahme: Ablage, Verdrahtung, Journal

        // Position einhalten
        _ = _order.Remove(item);
        _order.Insert(Math.Min(index, _order.Count), item);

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

    /// <summary>
    /// Verwirft die Collection, wenn die gebundene Tabelle verworfen wird.
    /// </summary>
    public void TableDisposed(object? sender, System.EventArgs e) => Dispose();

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
    /// Erzeugt eine neue Ansicht zum Schlüssel des ItemAdd-Kopfs; die Reihenfolge
    /// richtet das Update per ReorderTo aus (die Datei-Reihenfolge ist maßgeblich).
    /// </summary>
    protected override ColumnViewCollection? Create(string keyName, string typeName) =>
        Table is { IsDisposed: false } table ? new ColumnViewCollection(table, keyName) : null;

    /// <summary>
    /// Verarbeitet die eigenen Blätter: ViewOrder übernimmt die Reihenfolge der
    /// Ansichten (fehlerhafte Schlüssel werden übersprungen); Nav-, Listen- und
    /// Journal-Sätze übernimmt das Gerüst der Basis.
    /// </summary>
    public override bool DeserializeThis(Stream stream, FragmentRecord record) {
        if ((ArrangementFragmentType)record.LeafType == ArrangementFragmentType.ViewOrder) {
            Order = Order.Reorder(record.ListContent.ToList());
            return true;
        }

        return base.DeserializeThis(stream, record);
    }

    #endregion
}
