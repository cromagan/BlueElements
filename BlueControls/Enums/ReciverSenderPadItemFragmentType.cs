// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

namespace BlueControls.Enums;

/// <summary>
/// Empfänger-Typen von ReciverSenderPadItem im Fragment-Format. Die Werte beginnen
/// über dem Maximum der Vater-Enums; 0 ist reserviert (None), ≥ 200 (FragmentTagType).
/// </summary>
internal enum ReciverSenderPadItemFragmentType : byte {
    OutputTable = 13,
    OutputTableHintPath = 14,
    OutputColorId = 15
}
