// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.PadItems.Abstract;

namespace BlueControls.Controls.ConnectedFormula;

/// <summary>
/// Schlüsselbasierte Ablage der Seiten eines Formulars (Key = KeyName der Seite).
/// Serialisierung läuft über das Standard-ItemList-Envelope der Basis-Klasse.
/// </summary>
public sealed class PageCollection : KeyedItemCollection<PadItem> {

    #region Constructors

    /// <summary>
    /// Erstellt eine leere Seiten-Sammlung für das angegebene Formular; aufgenommene
    /// Seiten werden über die Collection-Rück-Verdrahtung an das Formular gebunden.
    /// </summary>
    public PageCollection(ConnectedFormula owner) {
        Owner = owner;
    }

    #endregion

    #region Properties

    /// <summary>
    /// Das Formular, dem die Seiten gehören; es adoptiert jede aufgenommene Seite.
    /// </summary>
    public ConnectedFormula Owner { get; }

    /// <summary>
    /// Liefert die Seiten für Indexzugriff und Serialisierung in Schlüsselreihenfolge.
    /// </summary>
    public override IReadOnlyList<PadItem> Order {
        get {
            var items = Items();
            items.Sort(CompareKeys);
            return items;
        }
    }

    public override IEnumerator<PadItem> GetEnumerator() => Order.GetEnumerator();

    #endregion

    #region Methods

    /// <summary>
    /// Erzeugt die Seite zum Typ-Anteil des ItemAdd-Kopfs; null, wenn der Typ keine Seite ist.
    /// </summary>
    protected override PadItem? Create(string keyName, string typeName) {
        if (ParseableItem.NewByTypeName<CollectionPadItem>(typeName) is not { } page) { return null; }

        page.KeyName = keyName;

        return page;
    }

    /// <summary>
    /// Stellt sicher, dass nur Seiten aufgenommen werden; die Collection-Rück-Verdrahtung
    /// macht die Basis. Einträge, die keine Seiten sind, werden laut gemeldet und
    /// nicht adoptiert.
    /// </summary>
    protected override void RegisterItem(PadItem item, ChangeFlags reason) {
        if (item is not CollectionPadItem) {
            Develop.DebugPrint("Seiten-Sammlung nimmt nur Seiten (CollectionPadItem) auf: " + item.KeyName);
            return;
        }

        base.RegisterItem(item, reason);
    }

    /// <summary>
    /// Liefert die aktive Seite mit passender Beschriftung und kleinstem Schlüssel oder null.
    /// Die Groß- und Kleinschreibung der Beschriftung spielt keine Rolle.
    /// </summary>
    public CollectionPadItem? GetByCaption(string caption) {
        CollectionPadItem? first = null;
        var items = Snapshot(useOrder: false);
        for (var i = 0; i < items.Count; i++) {
            if (items[i] is CollectionPadItem { IsDisposed: false } page && string.Equals(page.Caption, caption, StringComparison.OrdinalIgnoreCase) &&
                (first is null || CompareKeys(page, first) < 0)) { first = page; }
        }

        return first;
    }

    #endregion
}
