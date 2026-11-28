// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

namespace BlueControls.Enums;

/// <summary>
/// Empfänger-Typen von FixedRectanglePadItem im Fragment-Format. Die Werte beginnen
/// über dem Maximum der Vater-Enums; 0 ist reserviert (None), ≥ 200 (FragmentTagType).
/// </summary>
internal enum FixedRectanglePadItemFragmentType : byte {

    /// <summary>
    /// Feste Größe des Elements als ein SizeF-Satz.
    /// </summary>
    CanvasSize = 9
}
