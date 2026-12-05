// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.PadItems.Abstract;

namespace BlueControls.Classes;

/// <summary>
/// Schlüsselbasierte Ablage von Punkten (Key = KeyName). Aufnahme und Entfernung
/// melden die Journal-Sätze (ItemAdd/ItemRemove); die Basis-Events ItemAdded/ItemRemoved
/// verdrahten die Punkte mit dem Besitzer. Änderungen der Punkte bubble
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
    /// Erzeugt den Punkt zum ItemAdd-Kopf („KeyName|TypeName“); null, wenn der Typ unbekannt ist.
    /// </summary>
    protected override PointM? CreateItem(string keyName, string typeName) {
        if (ParseableItem.NewByTypeName<PointM>(typeName) is not { } item) { return null; }

        item.KeyName = keyName;
        return item;
    }

    /// <summary>
    /// Setzt bei Besitzer-Sammlungen den Parent des Punktes und überwacht seine Bewegungen.
    /// </summary>
    protected override void RegisterItem(PointM item, ChangeFlags reason) {
        if (_owner is null) { return; }

        item.Parent = _owner;
        item.Moved += _owner.PointMoved;
    }

    /// <summary>
    /// Löst bei Besitzer-Sammlungen die Bewegungs-Überwachung des Punktes.
    /// </summary>
    protected override void UnregisterItem(PointM item) {
        if (_owner is null) { return; }

        item.Moved -= _owner.PointMoved;
    }

    #endregion
}
