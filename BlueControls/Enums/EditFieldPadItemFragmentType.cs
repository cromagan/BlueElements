// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

namespace BlueControls.Enums;

/// <summary>
/// Empfänger-Typen von EditFieldPadItem im Fragment-Format. Die Werte beginnen
/// über dem Maximum der Vater-Enums; 0 ist reserviert (None), ≥ 200 (FragmentTagType).
/// </summary>
internal enum EditFieldPadItemFragmentType : byte {
    Column = 13,
    Strategy = 14,
    StrategyParameter = 15,
    Caption = 16,
    AutoX = 17,
    AutoNext = 18
}
