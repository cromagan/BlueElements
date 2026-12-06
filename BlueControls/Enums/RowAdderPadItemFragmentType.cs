// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

namespace BlueControls.Enums;

/// <summary>
/// Empfänger-Typen von RowAdderPadItem im Fragment-Format. Die Werte beginnen
/// über dem Maximum der Vater-Enums; 0 ist reserviert (None), ≥ 200 (FragmentTagType).
/// </summary>
internal enum RowAdderPadItemFragmentType : byte {
    EntityId = 15,
    OriginColumn = 16,
    AdditionalColumn = 17,
    Script = 18,
    LastFailedReason = 19,
    LastSavedVariables = 20
}
