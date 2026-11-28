// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.PadItems.Abstract;
using System.Collections;
using System.IO;

namespace BlueControls.PadItems;

/// <summary>
/// Schlüsselbasierte Ablage der Elemente einer Seite (Key = KeyName). Die Z-Order
/// steckt als Wert in jedem Element; alle Reihenfolge-Sichten liefern sortiert
/// nach ZOrder, bei Gleichstand entscheidet der KeyName.
/// </summary>
public sealed class PadItemCollection : KeyedItemCollection<PadItem>, IEnumerable {

    #region Fields

    /// <summary>
    /// Die Seite, der die Elemente gehören; sie adoptiert jedes aufgenommene Element.
    /// </summary>
    private readonly CollectionPadItem _owner;

    #endregion

    #region Constructors

    /// <summary>
    /// Erstellt eine leere Element-Sammlung für die angegebene Seite.
    /// </summary>
    public PadItemCollection(CollectionPadItem owner) => _owner = owner;

    #endregion

    #region Events

    /// <summary>
    /// Wird nach einer erfolgreichen Aufnahme ausgelöst; das Element liegt bereits in der Ablage.
    /// </summary>
    public event EventHandler<PadItem>? ItemAdded;

    /// <summary>
    /// Wird nach einer erfolgreichen Entfernung ausgelöst; das Element liegt nicht mehr in der Ablage.
    /// </summary>
    public event EventHandler<PadItem>? ItemRemoved;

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
    /// True, wenn die Instanz in der Ablage liegt.
    /// </summary>
    public bool Contains(PadItem item) => Items().Contains(item);

    /// <summary>
    /// Enumeriert die Elemente sortiert nach ZOrder.
    /// </summary>
    public override IEnumerator<PadItem> GetEnumerator() => Sorted().GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>
    /// Schreibt die Elemente als ItemList, sortiert nach ZOrder; verworfene Elemente bleiben außen vor.
    /// </summary>
    public override bool SerializeCore(Stream stream, int depth) {
        if (IsDisposed) { return true; }

        var items = Sorted();
        items.RemoveAll(item => item is not { IsDisposed: false });

        return FragmentRecord.Append(stream, depth, FragmentTagType.ItemList, items);
    }

    /// <summary>
    /// Erzeugt das Element zum ItemAdd-Kopf („KeyName|TypeName“); null, wenn der Typ unbekannt ist.
    /// </summary>
    protected override PadItem? CreateItem(FragmentRecord first) {
        if (ParseableItem.NewByTypeName<PadItem>(first.TypeContent) is not { } item) { return null; }

        item.KeyName = first.KeyNameContent;
        return item;
    }

    /// <summary>
    /// Übernimmt ein Journal-Add-Blatt „KeyName|TypeName“: ein fehlendes Element
    /// wird erzeugt und aufgenommen, ein bestehendes behält seine Identität.
    /// </summary>
    protected override bool ApplyItemAdd(string keyName, string typeName) {
        if (GetByKey(keyName) is not null) { return true; }

        if (ParseableItem.NewByTypeName<PadItem>(typeName) is not { } item) { return false; }

        item.KeyName = keyName;
        return Add(item);
    }

    /// <summary>
    /// Adoptiert das Element per AddedToCollection, meldet die Aufnahme
    /// zuerst dem Besitzer-Ereignis, danach als Journal-Blatt ans Root.
    /// </summary>
    protected override void OnItemAdded(PadItem item) {
        item.AddedToCollection(_owner);
        ItemAdded?.Invoke(this, item);
        base.OnItemAdded(item);
    }

    /// <summary>
    /// Löst die Adoption des Elements, meldet die Entfernung
    /// zuerst dem Besitzer-Ereignis, danach als Journal-Blatt ans Root.
    /// </summary>
    protected override void OnItemRemoved(PadItem item) {
        item.Parent = null;
        ItemRemoved?.Invoke(this, item);
        base.OnItemRemoved(item);
    }

    private static int ByZOrder(PadItem x, PadItem y) {
        var c = x.ZOrder.CompareTo(y.ZOrder);
        return c != 0 ? c : string.Compare(x.KeyName, y.KeyName, StringComparison.Ordinal);
    }

    #endregion
}
