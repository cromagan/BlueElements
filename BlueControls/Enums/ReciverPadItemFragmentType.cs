// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

namespace BlueControls.Enums;

/// <summary>
/// Empfänger-Typen von ReciverPadItem im Fragment-Format. Die Werte beginnen
/// über dem Maximum der Vater-Enums; 0 ist reserviert (None), ≥ 200 (FragmentTagType).
/// </summary>
internal enum ReciverPadItemFragmentType : byte {
    XLock = 10,
    VisibleFor = 11,
    GetFilterFromKeys = 12
}
