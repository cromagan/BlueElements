// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

namespace BlueBasics.Enums;

/// <summary>
/// Globales Content-Enum (valueId) des binären Fragment-Formats „Typ + Key“.
/// Beschreibt, wie der Content eines Daten-Satzes zu interpretieren ist.
/// Steuer-Sätze (valueId ≥ 200) liegen im separaten FragmentTagType bzw. als
/// klasseneigene Steuer-Werte und werden vom Reader abgefangen, bevor der
/// Satz an eine Klasse gereicht wird.
/// </summary>
public enum FragmentDataType : byte {
    None = 0,

    Bool = 1,

    String = 2,

    /// <summary>
    /// 32-Bit-Ganzzahl; Content als 4 Little-Endian-Bytes.
    /// </summary>
    Int = 3,

    /// <summary>
    /// 32-Bit-IEEE-754-Float; Content als 4 Little-Endian-Bytes.
    /// </summary>
    Float = 4,

    /// <summary>
    /// Zeit; Content als 8 Tick-Bytes (Little-Endian).
    /// </summary>
    DateTime = 5,

    /// <summary>
    /// Farbe; Content als 4 ARGB-Bytes (Little-Endian).
    /// </summary>
    Color = 6,

    /// <summary>
    /// JSON-Knoten; Content als ToJsonString-Text.
    /// </summary>
    Json = 7,

    /// <summary>
    /// Komplette String-Liste als ListSet-Satz: Content enthält je Eintrag
    /// 2 Längenbytes und Inhalt.
    /// </summary>
    ListSet = 10,

    ListKeyObject = 11,

    /// <summary>
    /// 64-Bit-Ganzzahl; Content als 8 Little-Endian-Bytes.
    /// </summary>
    Long = 12,

    /// <summary>
    /// 64-Bit-IEEE-754-Double; Content als 8 Little-Endian-Bytes.
    /// </summary>
    Double = 13,

    /// <summary>
    /// 128-Bit-Decimal; Content als 16 Little-Endian-Bytes (GetBits: Lo, Mid, Hi, Flags).
    /// </summary>
    Decimal = 14,

    /// <summary>
    /// Schlüssel-Objekt-Aufnahme; Content als UTF-8-Text „KeyName|TypeName“ — der |
    /// trennt den Schlüssel vom Typen, damit der Empfänger beim Einlesen sofort
    /// den richtigen Typ erzeugen kann (z. B. Variablen).
    /// </summary>
    KeyNameType = 15,

    /// <summary>
    /// Content als 4 Little-Endian-Bytes (uint).
    /// </summary>
    UInt = 16,

    /// <summary>
    /// Bild; Content als PNG-Bytes, leerer Content steht für null.
    /// </summary>
    Bitmap = 17,

    /// <summary>
    /// Padding; Content als 16 Little-Endian-Bytes (Left, Top, Right, Bottom).
    /// </summary>
    Padding = 18,

    /// <summary>
    /// SizeF; Content als 8 Little-Endian-Bytes (Width, Height).
    /// </summary>
    SizeF = 19

    // 20 - 230 frei für künftige Typen
}
