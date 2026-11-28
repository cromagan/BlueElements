// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

namespace BlueControls.Enums;

/// <summary>
/// Empfänger-Typen von TableViewPadItem im Fragment-Format. Die Werte beginnen
/// über dem Maximum der Vater-Enums; 0 ist reserviert (None), ≥ 200 (FragmentTagType).
/// </summary>
internal enum TableViewPadItemFragmentType : byte {
    DefaultArrangement = 15,
    BorderStyle = 16,
    DoubleclickScript = 17
}
