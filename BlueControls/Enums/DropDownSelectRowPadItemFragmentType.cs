// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

namespace BlueControls.Enums;

/// <summary>
/// Empfänger-Typen von DropDownSelectRowPadItem im Fragment-Format. Die Werte beginnen
/// über dem Maximum der Vater-Enums; 0 ist reserviert (None), ≥ 200 (FragmentTagType).
/// </summary>
internal enum DropDownSelectRowPadItemFragmentType : byte {
    Caption = 15,
    ShowFormat = 16,
    Strategy = 17,
    CaptionPosition = 18
}
