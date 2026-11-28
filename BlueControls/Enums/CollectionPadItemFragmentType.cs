// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

namespace BlueControls.Enums;

/// <summary>
/// Empfänger-Typen von CollectionPadItem im Fragment-Format. Die Werte beginnen
/// über dem Maximum der Vater-Enums; 0 ist reserviert (None), ≥ 200 (FragmentTagType).
/// </summary>
internal enum CollectionPadItemFragmentType : byte {
    Caption = 10,
    SheetStyle = 11,
    BackColor = 12,

    /// <summary>
    /// Druckbereich-Rand der Seite als ein Padding-Satz.
    /// </summary>
    PrintArea = 13,
    Endless = 14,
    AutoZoomFit = 15,
    ShowAlways = 16,
    ShowJointPoints = 17,
    SnapMode = 18,
    GridShow = 19,
    GridSnap = 20,
    EditMode = 21,
    ReferenceTable = 22,
    ReferenceTableHintPath = 23,

    /// <summary>
    /// Segmenteintrag der enthaltenen Elemente (Content = KeyName des Elements).
    /// </summary>
    Items = 24
}
