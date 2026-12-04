// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueBasics.Classes;

namespace BlueBasics.Interfaces;

/// <summary>
/// Objekte, die ihre Events zählbasiert stummschalten können. Die Unterdrückung gilt
/// für Konstruktion/Initialisierung (ISupportInitialize), UI-Rückkopplungsschutz und
/// stumme Übernahmen (UpdateSilently) — nicht für Daten-Änderungen: Diese entscheiden
/// an der Schreibstelle über ChangeFlags. Container reichen die Unterdrückung über die
/// Register-Verdrahtung an ihre Kinder weiter. Die Bedienung liefern die
/// Extension-Methoden von SuppressableExtension.
/// </summary>
public interface ISuppressable {

    /// <summary>
    /// Zähler der aktiven Event-Unterdrückungen; die Register-Verdrahtung kaskadiert
    /// Suppress/Resume an die Kinder.
    /// </summary>
    EventSuppressCounter EventSuppressor { get; }
}

/// <summary>
/// Statische Erweiterungsmethoden für ISuppressable.
/// </summary>
public static class SuppressableExtension {

    #region Methods

    /// <summary>
    /// Zeigt an, ob die Events des Objekts aktuell unterdrückt sind.
    /// </summary>
    public static bool IsEventsSuppressed(this ISuppressable sender) => sender.EventSuppressor.IsSuppressed;

    /// <summary>
    /// Unterdrückt die Events des Objekts; zählbasiert, also verschachtelbar —
    /// jedes SuppressEvents braucht ein ResumeEvents. Die Register-Kinder werden nachgezogen.
    /// </summary>
    public static void SuppressEvents(this ISuppressable sender) => sender.EventSuppressor.Suppress();

    /// <summary>
    /// Hebt die Unterdrückung von SuppressEvents wieder auf.
    /// </summary>
    public static void ResumeEvents(this ISuppressable sender) => sender.EventSuppressor.Resume();

    #endregion
}
