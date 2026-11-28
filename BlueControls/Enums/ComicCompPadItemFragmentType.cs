// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

namespace BlueControls.Enums;

/// <summary>
/// Empfänger-Typen von ComicCompPadItem im Fragment-Format. Die Werte beginnen
/// über dem Maximum der Vater-Enums (PadItemFragmentType); 0 ist reserviert (None),
/// ≥ 200 (FragmentTagType).
/// </summary>
internal enum ComicCompPadItemFragmentType : byte {

    /// <summary>
    /// Segmenteintrag der Verbindungspunkte (Content = KeyName des Punktes).
    /// </summary>
    JointPoints = 9,

    /// <summary>
    /// Segmenteintrag des Bildes (Content = PNG-Bytes).
    /// </summary>
    Bitmap = 10,

    /// <summary>
    /// Segmenteintrag der Streifenbreite (Content = Pixel).
    /// </summary>
    Width = 11
}
