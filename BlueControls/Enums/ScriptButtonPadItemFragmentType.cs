// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

namespace BlueControls.Enums;

/// <summary>
/// Empfänger-Typen von ScriptButtonPadItem im Fragment-Format. Die Werte beginnen
/// über dem Maximum der Vater-Enums; 0 ist reserviert (None), ≥ 200 (FragmentTagType).
/// </summary>
internal enum ScriptButtonPadItemFragmentType : byte {
    Caption = 13,
    Image = 14,
    Script = 15,
    QuickInfo = 16,
    EnableWhenRows = 17
}
