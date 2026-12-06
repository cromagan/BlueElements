// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

namespace BlueControls.Controls.ConnectedFormula;

/// <summary>
/// Schlüsselbasierte Ablage der Seiten eines Formulars (Key = KeyName der Seite).
/// Serialisierung läuft über das Standard-ItemList-Envelope der Basis-Klasse.
/// </summary>
public sealed class PageCollection : KeyedItemCollection<CollectionPadItem> {

    #region Fields

    /// <summary>
    /// Das Formular, dem die Seiten gehören; es adoptiert jede aufgenommene Seite.
    /// </summary>
    private readonly ConnectedFormula _owner;

    #endregion

    #region Constructors

    /// <summary>
    /// Erstellt eine leere Seiten-Sammlung für das angegebene Formular; aufgenommene
    /// Seiten werden per Parent an das Formular gebunden.
    /// </summary>
    public PageCollection(ConnectedFormula owner) {
        _owner = owner;
    }

    #endregion

    #region Methods

    /// <summary>
    /// Erzeugt die Seite zum Typ-Anteil des ItemAdd-Kopfs; null, wenn der Typ keine Seite ist.
    /// </summary>
    protected override CollectionPadItem? Create(string keyName, string typeName) {
        if (ParseableItem.NewByTypeName<CollectionPadItem>(typeName) is not { } page) { return null; }

        page.KeyName = keyName;

        return page;
    }

    /// <summary>
    /// Bindet die Seite per Parent an das Formular; die Journal-Meldung macht die Basis.
    /// </summary>
    protected override void RegisterItem(CollectionPadItem item, ChangeFlags reason) => item.Parent = _owner;

    /// <summary>
    /// Löst die Bindung der Seite.
    /// </summary>
    protected override void UnregisterItem(CollectionPadItem item) => item.Parent = null;

    #endregion
}
