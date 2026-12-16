// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

namespace BlueTable.Enums;

/// <summary>
/// Horizontale Ausrichtung. Werte wie TextFormatFlags (WinForms), damit die
/// Persistierung zu bestehenden Tabellen identisch bleibt.
/// </summary>
[Flags]
public enum AlignmentHorizontal {

    //Keine_Präferenz = -1,
    Links = 0, // TextFormatFlags.Left

    Rechts = 2, // TextFormatFlags.Right
    Zentriert = 1 // TextFormatFlags.HorizontalCenter
}
