// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

namespace BlueTable.Interfaces;

public interface IHasTable {

    #region Properties

    Table? Table { get; }

    #endregion

    #region Methods

    /// <summary>
    /// Reaktion auf das Verwerfen der gebundenen Tabelle; wird von BindTable
    /// an das Disposed-Ereignis der Tabelle geklemmt. Standardmäßig ohne Reaktion.
    /// </summary>
    /// <param name="sender">Die verworfene Tabelle.</param>
    /// <param name="e">Die Ereignisdaten.</param>
    void TableDisposed(object? sender, System.EventArgs e) { }

    #endregion
}

/// <summary>
/// Statische Erweiterungsmethoden für IHasTable.
/// </summary>
public static class IHasTableExtension {

    #region Methods

    /// <summary>
    /// Verdrahtet die Tabellen-Referenz eines Besitzers neu: Verworfene Tabellen werden
    /// zu null, bei Wechsel wird TableDisposed umgeklemmt.
    /// Liefert die zu übernehmende Referenz (bei Gleichheit die bisherige).
    /// </summary>
    /// <param name="owner">Der Besitzer der Referenz; seine Verwerfung beendet die Verdrahtung.</param>
    /// <param name="current">Die bisherige Tabellen-Referenz.</param>
    /// <param name="value">Die neue Tabellen-Referenz.</param>
    public static Table? BindTable<T>(this T owner, Table? current, Table? value) where T : IHasTable, BlueBasics.Interfaces.IDisposableExtended {
        if (owner.IsDisposed || (value?.IsDisposed ?? true)) { value = null; }
        if (value == current) { return current; }

        current?.Disposed -= owner.TableDisposed;
        value?.Disposed += owner.TableDisposed;

        return value;
    }

    #endregion
}
