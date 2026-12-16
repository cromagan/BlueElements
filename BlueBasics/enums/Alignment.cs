// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

namespace BlueBasics.Enums;

/// <summary>
/// Horizontale/vertikale Ausrichtung. Werte wie TextFormatFlags (WinForms), damit die
/// Persistierung zu bestehenden Tabellen identisch bleibt.
/// </summary>
[Flags]
public enum Alignment {

    // Undefiniert = CByte(TextFormatFlags.none)
    Left = 0, // TextFormatFlags.Left

    Right = 2, // TextFormatFlags.Right
    HorizontalCenter = 1, // TextFormatFlags.HorizontalCenter
    Top = 0, // TextFormatFlags.Top
    Bottom = 8, // TextFormatFlags.Bottom
    VerticalCenter = 4, // TextFormatFlags.VerticalCenter

    // DehnenLR = 64
    // DehnenOU = 128
    // DehnenLROU = DehnenLR Or DehnenOU
    Top_Left = Left | Top,

    Top_HorizontalCenter = HorizontalCenter | Top,
    Top_Right = Right | Top,
    Bottom_Left = Left | Bottom,
    Bottom_HorizontalCenter = HorizontalCenter | Bottom,
    Bottom_Right = Right | Bottom,
    VerticalCenter_Left = Left | VerticalCenter,
    Horizontal_Vertical_Center = HorizontalCenter | VerticalCenter,
    VerticalCenter_Right = Right | VerticalCenter
}
