// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.PadItems.Abstract;

namespace BlueControls.PadItems;

/// <summary>
/// Schlüsselbasierte Ablage der Elemente einer Seite (Key = KeyName). Die Z-Order
/// steckt als Wert in jedem Element; alle Reihenfolge-Sichten liefern sortiert
/// nach ZOrder, bei Gleichstand entscheidet der KeyName.
/// </summary>
public sealed class PadItemCollection : KeyedItemCollection<PadItem> {

    #region Fields

    /// <summary>
    /// Die Seite, der die Elemente gehören; sie adoptiert jedes aufgenommene Element.
    /// </summary>
    private readonly CollectionPadItem _owner;

    #endregion

    #region Constructors

    /// <summary>
    /// Erstellt eine leere Element-Sammlung für die angegebene Seite; aufgenommene
    /// Elemente werden über die Basis-Events ItemAdded/ItemRemoved bei der Seite adoptiert.
    /// </summary>
    public PadItemCollection(CollectionPadItem owner) {
        _owner = owner;
    }

    #endregion

    #region Methods

    /// <summary>
    /// Liefert eine flache Kopie der Elemente, sortiert nach ZOrder; Gleichstand entscheidet der KeyName.
    /// </summary>
    public List<PadItem> Sorted() {
        var l = Items();
        l.Sort(ByZOrder);
        return l;
    }

    /// <summary>
    /// Enumeriert die Elemente sortiert nach ZOrder.
    /// </summary>
    public override IEnumerator<PadItem> GetEnumerator() => Sorted().GetEnumerator();

    /// <summary>
    /// Schreibt die Elemente sortiert nach ZOrder, ohne verworfene Elemente;
    /// das Envelope übernimmt die Basis.
    /// </summary>
    protected override List<PadItem> SaveOrder() {
        var items = Sorted();
        items.RemoveAll(item => item is not { IsDisposed: false });
        return items;
    }

    /// <summary>
    /// Erzeugt das Element zum ItemAdd-Kopf („KeyName|TypeName“); null, wenn der Typ unbekannt ist.
    /// </summary>
    protected override PadItem? CreateItem(string keyName, string typeName) {
        if (ParseableItem.NewByTypeName<PadItem>(typeName) is not { } item) { return null; }

        item.KeyName = keyName;
        return item;
    }

    /// <summary>
    /// Adoptiert das Element per AddedToCollection; die Journal-Meldung macht die Basis.
    /// </summary>
    protected override void RegisterItem(PadItem item, ChangeFlags reason) => item.AddedToCollection(_owner);

    /// <summary>
    /// Löst die Adoption des Elements.
    /// </summary>
    protected override void UnregisterItem(PadItem item) => item.Parent = null;

    private static int ByZOrder(PadItem x, PadItem y) {
        var c = x.ZOrder.CompareTo(y.ZOrder);
        return c != 0 ? c : string.Compare(x.KeyName, y.KeyName, StringComparison.Ordinal);
    }

    #endregion
}
