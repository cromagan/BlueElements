// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

namespace BlueBasics.Interfaces;

/// <summary>
/// Event-Argumente für SaveableFile.Freeze: Meldet, dass das Objekt wegen eines
/// kritischen Fehlers endgültig eingefroren wird.
/// </summary>
/// <param name="reason">Der Freeze-Grund.</param>
public class SaveableFileFreezeEventArgs(string reason) : System.EventArgs {

    #region Properties

    /// <summary>
    /// Der Freeze-Grund.
    /// </summary>
    public string Reason { get; } = reason;

    #endregion
}
