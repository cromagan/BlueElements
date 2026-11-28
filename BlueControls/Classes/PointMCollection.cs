// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.PadItems.Abstract;

namespace BlueControls.Classes;

/// <summary>
/// Schlüsselbasierte Ablage von Punkten (Key = KeyName). Aufnahme und Entfernung
/// melden die Journal-Sätze (ItemAdd/ItemRemove), Änderungen der Punkte bubble
/// über ChildFragmentChanged mit ItemPath-Navigation zum Root.
/// </summary>
public sealed class PointMCollection : KeyedItemCollection<PointM> {

    #region Fields

    /// <summary>
    /// Besitzer der Sammlung; null, wenn aufgenommene Punkte keinen Besitzer haben.
    /// </summary>
    private readonly PadItem? _owner;

    #endregion

    #region Constructors

    /// <summary>
    /// Erstellt eine leere Sammlung ohne Besitzer; aufgenommene Punkte werden nicht verdrahtet.
    /// </summary>
    public PointMCollection() { }

    /// <summary>
    /// Erstellt eine leere Sammlung mit Besitzer; aufgenommene Punkte erhalten diesen
    /// als Parent und werden auf Bewegungen überwacht.
    /// </summary>
    public PointMCollection(PadItem owner) => _owner = owner;

    #endregion

    #region Methods

    /// <summary>
    /// True, wenn die Instanz in der Ablage liegt.
    /// </summary>
    public bool Contains(PointM item) => Items().Contains(item);

    /// <summary>
    /// Erzeugt den Punkt zum ItemAdd-Kopf („KeyName|TypeName“); null, wenn der Typ unbekannt ist.
    /// </summary>
    protected override PointM? CreateItem(FragmentRecord first) {
        if (ParseableItem.NewByTypeName<PointM>(first.TypeContent) is not { } item) { return null; }

        item.KeyName = first.KeyNameContent;
        return item;
    }

    /// <summary>
    /// Übernimmt ein Journal-Add-Blatt „KeyName|TypeName“: ein fehlender Punkt
    /// wird erzeugt und aufgenommen, ein bestehender behält seine Identität.
    /// </summary>
    protected override bool ApplyItemAdd(string keyName, string typeName) {
        if (GetByKey(keyName) is not null) { return true; }

        if (ParseableItem.NewByTypeName<PointM>(typeName) is not { } item) { return false; }

        item.KeyName = keyName;
        return Add(item);
    }

    /// <summary>
    /// Setzt bei Besitzer-Sammlungen den Parent des Punktes und überwacht seine Bewegungen;
    /// die Basis meldet die Aufnahme als Journal-Blatt ans Root.
    /// </summary>
    protected override void OnItemAdded(PointM item) {
        if (_owner is not null) {
            item.Parent = _owner;
            item.Moved += _owner.PointMoved;
        }

        base.OnItemAdded(item);
    }

    /// <summary>
    /// Löst bei Besitzer-Sammlungen die Bewegungs-Überwachung des Punktes;
    /// die Basis meldet die Entfernung als Journal-Blatt ans Root.
    /// </summary>
    protected override void OnItemRemoved(PointM item) {
        if (_owner is not null) {
            item.Moved -= _owner.PointMoved;
        }

        base.OnItemRemoved(item);
    }

    #endregion
}
