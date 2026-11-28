// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

namespace BlueControls.Enums;

/// <summary>
/// Empfänger-Typen von DimensionPadItem im Fragment-Format. Die Werte beginnen
/// über dem Maximum der Vater-Enums; 0 ist reserviert (None), ≥ 200 (FragmentTagType).
/// </summary>
internal enum DimensionPadItemFragmentType : byte {
    TextTop = 9,
    TextBottom = 10,
    Decimal = 11,
    Prefix = 12,
    Suffix = 13,
    Scale = 14,
    Style = 15
}
