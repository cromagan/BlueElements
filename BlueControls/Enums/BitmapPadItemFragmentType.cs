// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

namespace BlueControls.Enums;

/// <summary>
/// Empfänger-Typen von BitmapPadItem im Fragment-Format. Die Werte beginnen
/// über dem Maximum der Vater-Enums; 0 ist reserviert (None), ≥ 200 (FragmentTagType).
/// </summary>
internal enum BitmapPadItemFragmentType : byte {
    Modus = 10,
    Placeholder = 11,
    PixelPerfect = 12,
    WhiteBack = 13,
    RawImage = 14,
    Style = 15
}
