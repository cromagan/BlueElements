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
    /// Reihenfolge der Ansichten; Index 0 ist die Standard-Ansicht. Die Liste
    /// wird bei jeder Änderung gepflegt — Aufnahme hinten, Austrag bei
    /// Entfernung und Verwerfen, Zusammensetzung über den Setter — und enthält
    /// stets genau die abgelegten, lebenden Ansichten. Jede Neuordnung —
    /// direkte Zuweisung wie Move, Swap und InsertAt der Basis — läuft über
    /// den Setter und wird als Journal-Satz (ViewOrder) gemeldet.
    /// </summary>
    public override IReadOnlyList<ColumnViewCollection> Order {
        get => _order;
        set {
            if (value is not { } reihenfolge) { return; }

            // Nur abgelegte, lebende Instanzen übernehmen; Dubletten auslassen.
            List<ColumnViewCollection> neu = [];

            foreach (var view in reihenfolge) {
                if (view is { IsDisposed: false } && ReferenceEquals(GetByKey(view.KeyName), view) && !neu.Contains(view)) { neu.Add(view); }
            }

            // Fehlende Ansichten der Ablage rücken hinten nach — die Mitgliedschaft führt die Ablage.
            foreach (var view in Internal.Values) {
                if (view is { IsDisposed: false } && !neu.Contains(view)) { neu.Add(view); }
            }

            // "Alle Spalten" immer an Position 0
            if (GetByKey("Alle Spalten") is { IsDisposed: false } alleSpalten && neu.Remove(alleSpalten)) { neu.Insert(0, alleSpalten); }

            if (neu.IsDifferentTo(_order)) {
                _order = neu;
                OnFragmentChanged(new FragmentChangedEventArgs(this, ArrangementFragmentType.ViewOrder, _order.ToListOfString(), "Reihenfolge der Ansichten geändert"));
            }
        }
    }

    #endregion

    #region Methods

    /// <summary>
    /// Nimmt neue Ansichten hinten in die Eigenreihenfolge auf — die Ablage-Mitgliedschaft
    /// bleibt beim Basis-Add; die Reihenfolge entspricht danach der Aufnahme-/Datei-Reihenfolge.
    /// </summary>
    protected override void OnItemAdded(ColumnViewCollection item, ChangeFlags reason, string comment) {
        base.OnItemAdded(item, reason, comment);

        if (item is { IsDisposed: false } && !_order.Contains(item)) { _order.Add(item); }
    }

    /// <summary>
    /// Trägt entfernte Ansichten aus der Eigenreihenfolge aus.
    /// </summary>
    protected override void OnItemRemoved(ColumnViewCollection item, ChangeFlags reason, string comment) {
        base.OnItemRemoved(item, reason, comment);
        _ = _order.Remove(item);
    }

    /// <summary>
    /// Verworfene Ansichten fallen sofort aus der Eigenreihenfolge.
    /// </summary>
    protected override void OnItemDisposed(ColumnViewCollection item) {
        base.OnItemDisposed(item);
        _ = _order.Remove(item);
    }

    /// <summary>
    /// Repariert die Ansichten: Die beiden Standard-Ansichten ("Alle Spalten" an
    /// Position 0, "Standard" an Position 1) sicherstellen und jede Ansicht anhand
    /// ihrer Position reparieren. Die Ereignis-Unterdrückung übernimmt der Aufrufer
    /// (Table.Repair) über die Kaskade.
    /// </summary>
    public override void Repair() {
        if (Table is not { IsDisposed: false }) { return; }

        // Die beiden Standard-Ansichten sind Pflicht: Die Index-basierte Ansichts-
        // Reparatur (Ansicht 0 zeigt alle Spalten) baut auf ihre Positionen auf.
        AnsichtSicherstellen("Alle Spalten");
        AnsichtSicherstellen("Standard");
        StandardAnsichtenVorne();

        base.Repair();
    }

    /// <summary>
    /// Legt die Standard-Ansicht zum Namen an, wenn sie fehlt; bestehende bleiben unangetastet.
    /// </summary>
    private void AnsichtSicherstellen(string keyName) {
        if (GetByKey(keyName) is { IsDisposed: false }) { return; }

        var view = new ColumnViewCollection(Table) { KeyName = keyName };
        _ = Add(view, ChangeFlags.None);
    }

    /// <summary>
    /// Zieht "Alle Spalten" an Position 0 und "Standard" an Position 1; alle
    /// übrigen Ansichten folgen in ihrer geführten Reihenfolge.
    /// </summary>
    private void StandardAnsichtenVorne() {
        List<ColumnViewCollection> geordnet = [];

        if (GetByKey("Alle Spalten") is { IsDisposed: false } alleSpalten) { geordnet.Add(alleSpalten); }

        if (GetByKey("Standard") is { IsDisposed: false } standard && !geordnet.Contains(standard)) { geordnet.Add(standard); }

        foreach (var view in Order) {
            if (!geordnet.Contains(view)) { geordnet.Add(view); }
        }

        if (geordnet.IsDifferentTo(Order)) { Order = geordnet; }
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
            _order.Clear();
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
