// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

namespace BlueControls.Enums;

/// <summary>
/// Empfänger-Typen von OutputFilterPadItem im Fragment-Format. Die Werte beginnen
/// über dem Maximum der Vater-Enums; 0 ist reserviert (None), ≥ 200 (FragmentTagType).
/// </summary>
internal enum OutputFilterPadItemFragmentType : byte {
    Column = 15,
    Caption = 16,
    DefaultEmpty = 17,
    DefaultText = 18,
    Snap = 19,
    AutoNext = 20
}
