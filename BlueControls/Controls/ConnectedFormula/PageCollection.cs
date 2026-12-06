// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

namespace BlueControls.Controls.ConnectedFormula;

/// <summary>
/// Schlüsselbasierte Ablage der Seiten eines Formulars (Key = KeyName der Seite).
/// Serialisierung läuft über das Standard-ItemList-Envelope der Basis-Klasse.
/// </summary>
public sealed class PageCollection : KeyedItemCollection<CollectionPadItem> {

    #region Methods

    /// <summary>
    /// Erzeugt die Seite zum Typ-Anteil des ItemAdd-Kopfs; null, wenn der Typ keine Seite ist.
    /// </summary>
    protected override CollectionPadItem? Create(string keyName, string typeName) {
        if (ParseableItem.NewByTypeName<CollectionPadItem>(typeName) is not { } page) { return null; }

        page.KeyName = keyName;

        return page;
    }


    #endregion
}
