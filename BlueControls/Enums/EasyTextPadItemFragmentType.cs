// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

namespace BlueControls.Enums;

/// <summary>
/// Empfänger-Typen von EasyTextPadItem im Fragment-Format. Die Werte beginnen
/// über dem Maximum der Vater-Enums; 0 ist reserviert (None), ≥ 200 (FragmentTagType).
/// </summary>
internal enum EasyTextPadItemFragmentType : byte {
    Field = 13,
    Default = 14,
    FormatKey = 15,
    ReadOnly = 16,
    ButtonBar = 17,
    AutoNext = 18
}
