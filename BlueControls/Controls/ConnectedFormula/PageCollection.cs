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
    protected override CollectionPadItem? CreateItem(FragmentRecord first) {
        if (ParseableItem.NewByTypeName<CollectionPadItem>(first.TypeContent) is not { } page) { return null; }

        page.KeyName = first.KeyNameContent;
        return page;
    }

    /// <summary>
    /// Übernimmt ein Journal-Add-Blatt „KeyName|TypeName“: eine fehlende Seite wird erzeugt und aufgenommen.
    /// </summary>
    protected override bool ApplyItemAdd(string keyName, string typeName) {
        if (GetByKey(keyName) is not null) { return true; }

        if (ParseableItem.NewByTypeName<CollectionPadItem>(typeName) is not { } page) { return false; }

        page.KeyName = keyName;
        return Add(page);
    }

    /// <summary>
    /// Setzt den Besitzer der aufgenommenen Seite und meldet die Aufnahme als Journal-Blatt ans Root.
    /// </summary>
    protected override void OnItemAdded(CollectionPadItem page, ChangeFlags reason) {
        page.Parent = _owner;
        base.OnItemAdded(page, reason);
    }

    #endregion
}
