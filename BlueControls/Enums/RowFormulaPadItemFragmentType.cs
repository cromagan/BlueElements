// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

namespace BlueControls.Enums;

/// <summary>
/// Empfänger-Typen von RowFormulaPadItem im Fragment-Format. Die Werte beginnen
/// über dem Maximum der Vater-Enums; 0 ist reserviert (None), ≥ 200 (FragmentTagType).
/// </summary>
internal enum RowFormulaPadItemFragmentType : byte {
    LayoutFile = 10,
    Table = 11,
    Key = 12
}
