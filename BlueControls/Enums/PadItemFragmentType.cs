// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

namespace BlueControls.Enums;

/// <summary>
/// Empfänger-Typen des PadItem-Baumes im Fragment-Format. Jede Klasse nummeriert
/// ihre Werte über dem Maximum der Vater-Enums; die DeserializeThis-Ketten reichen
/// unbekannte Werte an die Basis weiter. 0 ist reserviert (None), Werte ≥ 200
/// sind für FragmentTagType reserviert.
/// </summary>
internal enum PadItemFragmentType : byte {
    KeyName = 1,
    Enabled = 2,
    Print = 3,
    QuickInfo = 4,
    Page = 5,
    Tags = 6,

    /// <summary>
    /// Navigation in die MovablePoints: Content = KeyName des Punktes
    /// (Voll-Speicherung) oder leer (Segmenteintritt der Sammlung im Journal).
    /// </summary>
    Points = 7,

    /// <summary>
    /// Reihenfolge des Elements auf der Seite (klein = hinten); die enthaltende
    /// Sammlung verwaltet die Werte mit Lücken.
    /// </summary>
    ZOrder = 8
}
