// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

namespace BlueControls.Enums;

/// <summary>
/// Empfänger-Typen von TimerPadItem im Fragment-Format. Die Werte beginnen
/// über dem Maximum der Vater-Enums; 0 ist reserviert (None), ≥ 200 (FragmentTagType).
/// </summary>
internal enum TimerPadItemFragmentType : byte {
    Script = 10,
    Seconds = 11,
    MinIdle = 12,
    Active = 13,
    Disableable = 14,
    Text = 15
}
