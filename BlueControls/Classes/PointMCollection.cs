// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

namespace BlueControls.Classes;

/// <summary>
/// Schlüsselbasierte Ablage von Punkten (Key = KeyName). Die Punkte kennen ihren
/// Besitzer über ihren Parent; Position- und Wert-Änderungen der Punkte bubble
/// über ChildFragmentChanged mit ItemPath-Navigation zum Root.
/// </summary>
public sealed class PointMCollection : KeyedItemCollection<PointM> {

    /// <summary>
    /// Erzeugt den Punkt zum Typ-Anteil des ItemAdd-Kopfs; null, wenn der Typ unbekannt ist.
    /// </summary>
    protected override PointM? Create(string keyName, string typeName) {
        if (ParseableItem.NewByTypeName<PointM>(typeName) is not { } item) { return null; }

        item.KeyName = keyName;

        return item;
    }
}
