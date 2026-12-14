// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.PadItems.Abstract;

namespace BlueControls.Controls.ConnectedFormula;

/// <summary>
/// Schlüsselbasierte Ablage der Seiten eines Formulars (Key = KeyName der Seite).
/// Serialisierung läuft über das Standard-ItemList-Envelope der Basis-Klasse.
/// </summary>
public sealed class PageCollection : KeyedItemCollection<PadItem> {

    #region Fields

    /// <summary>
    /// Das Formular, dem die Seiten gehören; es adoptiert jede aufgenommene Seite.
    /// </summary>

    #endregion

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
    /// Reihenfolge der Seiten: alphabetisch nach KeyName; Indexzugriff und
    /// Serialisierung laufen darüber deterministisch. Der Aufbau liest direkt
    /// die Roh-Ablage — ToList()/Snapshot() lesen ihrerseits Order und würden
    /// sonst endlos rekursieren.
    /// </summary>
    public override IReadOnlyList<PadItem>? Order => [.. Items().OrderBy(thisItem => thisItem.KeyName, CaseSensitive ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase)];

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
    /// Liefert die erste nicht verworfene Seite zur Beschriftung (Groß-/Kleinschreibung ignoriert); null, wenn keine passt.
    /// </summary>
    public CollectionPadItem? GetByCaption(string caption) {
        foreach (var item in this) {
            if (item is CollectionPadItem { IsDisposed: false } page && string.Equals(page.Caption, caption, StringComparison.OrdinalIgnoreCase)) { return page; }
        }

        return null;
    }

    #endregion
}
