// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.PadItems.Abstract;
using BlueControls.PadItems.FunktionsItems_Formular.Abstract;
using System.Collections.ObjectModel;
using System.Threading;

namespace BlueControls.PadItems;

/// <summary>
/// Schlüsselbasierte Ablage der Elemente einer Seite (Key = KeyName). Die Z-Order
/// steckt als Wert in jedem Element; alle Reihenfolge-Sichten liefern sortiert
/// nach ZOrder, bei Gleichstand entscheidet der KeyName.
/// </summary>
public sealed class PadItemCollection : KeyedItemCollection<PadItem> {

    private readonly Lock _orderLock = new();
    private ReadOnlyCollection<PadItem>? _order;
    private long? _maxZOrder;
    private int _nextOutputColor;
    private SortedSet<int>? _freeOutputColors;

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
            lock (_orderLock) {
                if (IsDisposed) { return []; }
                if (_order is not null && _order.Count == Count) { return _order; }
                var l = Items();
                l.Sort(ByZOrder);
                _maxZOrder = l.Count == 0 ? null : l[^1].ZOrder;
                return _order = l.AsReadOnly();
            }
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
    /// Bindet das Element und vergibt die kleinste freie Ausgangsfarbe.
    /// </summary>
    protected override void RegisterItem(PadItem item, ChangeFlags reason) {
        var colorId = -1;
        lock (_orderLock) {
            _order = null;
            if (Count == 1) {
                _maxZOrder = item.ZOrder;
            } else if (_maxZOrder is { } max) {
                _maxZOrder = Math.Max(max, item.ZOrder);
            }
            if (item is ReciverSenderPadItem) {
                if (_freeOutputColors is { Count: > 0 } free) {
                    colorId = free.Min;
                    free.Remove(colorId);
                } else if (_nextOutputColor < 9999) {
                    colorId = _nextOutputColor++;
                }
            }
        }
        base.RegisterItem(item, reason);
        if (item is ReciverSenderPadItem rspi) { rspi.UpdateOutputColorId(colorId); }
    }

    protected override void UnregisterItem(PadItem item) {
        lock (_orderLock) {
            _order = null;
            _maxZOrder = null;
            if (item is ReciverSenderPadItem { OutputColorId: >= 0 } sender) {
                (_freeOutputColors ??= []).Add(sender.OutputColorId);
            }
        }
        base.UnregisterItem(item);
    }

    protected override void OnDisposing(bool disposing) {
        InvalidateOrder();
        base.OnDisposing(disposing);
    }

    internal void InvalidateOrder() {
        lock (_orderLock) {
            _order = null;
            _maxZOrder = null;
        }
    }

    public override IEnumerator<PadItem> GetEnumerator() => Order.GetEnumerator();

    /// <summary>
    /// Liefert den nächsten freien Z-Order-Wert über dem höchsten bestehenden Element.
    /// </summary>
    internal long NextZOrder(long gap) {
        lock (_orderLock) {
            if (_maxZOrder is { } max) { return max + gap; }
            foreach (var item in Items()) {
                if (!item.IsDisposed && (_maxZOrder is null || item.ZOrder > _maxZOrder)) { _maxZOrder = item.ZOrder; }
            }
            return _maxZOrder + gap ?? 0;
        }
    }

    private static int ByZOrder(PadItem x, PadItem y) {
        var c = x.ZOrder.CompareTo(y.ZOrder);
        return c != 0 ? c : string.Compare(x.KeyName, y.KeyName, StringComparison.Ordinal);
    }

    #endregion
}
