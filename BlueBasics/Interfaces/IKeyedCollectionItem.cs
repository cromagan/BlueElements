// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

namespace BlueBasics.Interfaces;

/// <summary>
/// Rück-Verdrahtung eines Items auf seine Ablage; die KeyedItemCollection setzt sie bei der
/// Aufnahme und löst sie bei der Entfernung. Lesend ist Collection frei verfügbar; der Setter
/// gehört ausschließlich der Ablage selbst.
/// </summary>
public interface IKeyedCollectionItem<TItem> where TItem : class, IHasKeyName, IFragmentStoreable, IDisposableExtended {

    #region Properties

    /// <summary>
    /// Die Ablage, in der das Item aktuell abgelegt ist; null, solange es nicht aufgenommen ist.
    /// Der Setter gehört ausschließlich der Ablage selbst.
    /// </summary>
    KeyedItemCollection<TItem>? Collection { get; set; }

    #endregion
}
