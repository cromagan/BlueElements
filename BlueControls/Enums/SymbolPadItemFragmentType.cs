// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

namespace BlueControls.Enums;

/// <summary>
/// Empfänger-Typen von SymbolPadItem im Fragment-Format. Die Werte beginnen
/// über dem Maximum der Vater-Enums; 0 ist reserviert (None), ≥ 200 (FragmentTagType).
/// </summary>
internal enum SymbolPadItemFragmentType : byte {
    Contour = 10,
    BackColor = 11,
    BorderColor = 12,
    BorderWidth = 13,
    Style = 14
}
