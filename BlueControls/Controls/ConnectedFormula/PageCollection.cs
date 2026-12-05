// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

namespace BlueControls.Controls.ConnectedFormula;

/// <summary>
/// Schlüsselbasierte Ablage der Seiten eines Formulars (Key = KeyName der Seite).
/// Serialisierung läuft über das Standard-ItemList-Envelope der Basis-Klasse.
/// </summary>
public sealed class PageCollection : KeyedItemCollection<CollectionPadItem> {

    #region Fields

    /// <summary>
    /// Das Formular, dem die Seiten gehören.
    /// </summary>
    private readonly ConnectedFormula _owner;

    #endregion

    #region Constructors

    /// <summary>
    /// Erstellt eine leere Seiten-Sammlung für das angegebene Formular.
    /// </summary>
    public PageCollection(ConnectedFormula owner) => _owner = owner;

    #endregion

    #region Methods

    /// <summary>
    /// Erzeugt die Seite zum ItemAdd-Kopf („KeyName|TypeName“); null, wenn der Typ keine Seite ist.
    /// </summary>
    protected override CollectionPadItem? CreateItem(string keyName, string typeName) {
        if (ParseableItem.NewByTypeName<CollectionPadItem>(typeName) is not { } page) { return null; }

        page.KeyName = keyName;
        return page;
    }

    /// <summary>
    /// Setzt den Besitzer der aufgenommenen Seite; die Journal-Meldung macht die Basis.
    /// </summary>
    protected override void RegisterItem(CollectionPadItem page, ChangeFlags reason) => page.Parent = _owner;

    /// <summary>
    /// Löst den Besitzer der entfernten Seite.
    /// </summary>
    protected override void UnregisterItem(CollectionPadItem page) => page.Parent = null;

    #endregion
}
