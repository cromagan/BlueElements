// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

namespace BlueBasics.Enums;

/// <summary>
/// Flags, die steuern, wie eine Änderung angewendet wird (Pipeline, Events, Systempflege, Ausnahmen).
/// Implementierer von IFragmentStoreable werten None und UserCommand aus; die übrigen
/// Flags sind tabellenspezifisch und werden nur von der Table-Pipeline gelesen.
/// </summary>
[Flags]
public enum ChangeFlags : byte {

    /// <summary>
    /// Kein Sonderverhalten: Nur-Speicher-Schreibzugriff ohne Pipeline-Log, Events oder Systempflege.
    /// </summary>
    None = 0,

    /// <summary>
    /// In InvalidateRowState: Der Schreibzugriff läuft über die Änderungs-Pipeline
    /// (Festplatte/Server, inkl. Undo-Eintrag) statt nur im Speicher.
    /// </summary>
    LogUndo = 1,

    /// <summary>
    /// Vollständiger benutzerinitiierter Schreibzugriff: feuert die Change-Events und das
    /// FragmentChanged-Bubbling, pflegt die Systemspalten und führt Ereignis-Skripte (z. B. row_deleting) aus.
    /// </summary>
    UserCommand = 2,

    /// <summary>
    /// Umgeht die Freeze-Prüfung, z. B. beim Laden oder bei Bulk-Vorgängen. Tabellenspezifisch:
    /// Wird von den Sammlungs-Befehlen ausgewertet; die öffentlichen Einstiege CellSet und die
    /// Head-Setter sperren bei Freeze stets.
    /// </summary>
    IgnoreFreeze = 8,

    /// <summary>
    /// Unterdrückt die Systemspalten-Pflege (DoSystemColumns) für diesen Schreibzugriff. Tabellenspezifisch.
    /// </summary>
    IgnoreSystemColumns = 16,
}