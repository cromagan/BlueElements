// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.PadItems.Abstract;
using BlueControls.PadItems.FunktionsItems_Formular.Abstract;

namespace BlueControls.PadItems;

/// <summary>
/// Schlüsselbasierte Ablage der Elemente einer Seite (Key = KeyName). Die Z-Order
/// steckt als Wert in jedem Element; alle Reihenfolge-Sichten liefern sortiert
/// nach ZOrder, bei Gleichstand entscheidet der KeyName.
/// </summary>
public sealed class PadItemCollection : KeyedItemCollection<PadItem> {

    #region Constructors

    /// <summary>
    /// Erstellt eine leere Element-Sammlung für die angegebene Seite.
    /// </summary>
    public PadItemCollection(CollectionPadItem owner) {
        Owner = owner;
    }

    #endregion

    #region Properties

    /// <summary>
    /// Die Seite, der die Elemente gehören; sie adoptiert jedes aufgenommene Element.
    /// </summary>
    public CollectionPadItem Owner { get; }

    /// <summary>
    /// Reihenfolge der Elemente: sortiert nach ZOrder; Gleichstand entscheidet der KeyName.
    /// </summary>
    public override IReadOnlyList<PadItem> Order {
        get {
            var l = Items();
            l.Sort(ByZOrder);
            return l;
        }
    }

    #endregion

    #region Methods

    /// <summary>
    /// Erzeugt das Element zum Typ-Anteil des ItemAdd-Kopfs; null, wenn der Typ unbekannt ist.
    /// </summary>
    protected override PadItem? Create(string keyName, string typeName) {
        if (ParseableItem.NewByTypeName<PadItem>(typeName) is not { } item) { return null; }

        item.KeyName = keyName;

        return item;
    }

    /// <summary>
    /// Verdrahtet das Item nach der Aufnahme; die Basis bindet die Ablage,
    /// Formular-Elemente erhalten zusätzlich eine freie Ausgangs-Farbe.
    /// </summary>
    protected override void RegisterItem(PadItem item, ChangeFlags reason) {
        base.RegisterItem(item, reason);

        if (item is ReciverSenderPadItem rspi) { rspi.UpdateOutputColorId(); }
    }

    private static int ByZOrder(PadItem x, PadItem y) {
        var c = x.ZOrder.CompareTo(y.ZOrder);
        return c != 0 ? c : string.Compare(x.KeyName, y.KeyName, StringComparison.Ordinal);
    }

    #endregion
}
