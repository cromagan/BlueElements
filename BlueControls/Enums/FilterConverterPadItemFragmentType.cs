// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

namespace BlueControls.Enums;

/// <summary>
/// Empfänger-Typen von FilterConverterPadItem im Fragment-Format. Die Werte beginnen
/// über dem Maximum der Vater-Enums; 0 ist reserviert (None), ≥ 200 (FragmentTagType).
/// </summary>
internal enum FilterConverterPadItemFragmentType : byte {
    Value = 15,
    Column = 16,
    Filter = 17,
    ErrorText = 18,
    RepairUniqueRows = 19
}
