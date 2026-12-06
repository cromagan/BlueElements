// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

namespace BlueBasics.Enums;

/// <summary>
/// Standardisierte Tags (valueId ≥ 200) des binären Fragment-Formats. Der gesamte
/// Bereich ab 200 ist geschützt: Klasseneigene Enums dürfen dort keine Werte
/// definieren und teilen sich die Bytes mit diesem Enum.
/// 200–229: standardisierte Empfänger-Tags der Sammlungen — werden an die
/// Empfänger-Klasse gereicht und dort über TagType geroutet (Ausnahmen:
/// UndoHistory, Password und VersionTag — der Reader reicht sie an das
/// Saveable des Empfängers).
/// 231–255: Steuer-Sätze auf Datei-Ebene ohne Empfänger-Typ: genau 1 Tab, nie Meta,
/// werden vom Reader abgefangen, bevor der Satz an eine Klasse gereicht wird.
/// </summary>
public enum FragmentTagType : byte {
    None = 0,

    /// <summary>
    /// Navigation in einen Eintrag (Key = KeyName des Eintrags).
    /// </summary>
    ItemPath = 200,

    /// <summary>
    /// ListKeyObject-Satz: je Item folgt ein ItemAdd-Kopf eine Ebene tiefer,
    /// darunter der Item-Block.
    /// </summary>
    ItemList = 201,

    /// <summary>
    /// Blatt-Satz: übernimmt einen neuen Eintrag (Content = „KeyName|TypeName“).
    /// Geht nur an Item-Sammlungen; der Item-Block folgt eine Ebene darunter.
    /// </summary>
    ItemAdd = 202,

    /// <summary>
    /// Blatt-Satz: entfernt den Eintrag des Journal-Blocks (Nav-Schlüssel).
    /// Rein dem Undo-Journal vorbehalten — die Voll-Speicherung schreibt ihn nie.
    /// </summary>
    ItemRemove = 203,

    /// <summary>
    /// ListKeyObject-Satz eines Teil-Bestands (Content = Chunk-ID): liest wie
    /// ItemList; das Angleichen entfernt aber nur Bestand des eigenen Chunks
    /// (Items mit Chunk-Wert, die dem Content entsprechen).
    /// </summary>
    ItemListChunk = 204,

    /// <summary>
    /// Nav-Satz je Undo-Eintrag (Content leer); der Block des Eintrags —
    /// klassischer Satz oder Sub*-Block — folgt eine Ebene tiefer. Der Reader
    /// reicht ihn an das Saveable des Empfängers, nicht in den Klassen-Switch.
    /// </summary>
    UndoHistory = 205,

    /// <summary>
    /// Globales Kennwort des Inhalts; ist es gesetzt, wird das Objekt erst nach
    /// Passwort-Eingabe freigegeben. Empfänger ist die Datei-Verwaltung des
    /// Wurzel-Objekts (SaveableFile.Password).
    /// </summary>
    Password = 206,

    /// <summary>
    /// Versionskennung des erzeugenden Objekt-Typs (Pendant zur SerializerVersion
    /// der Datei-Ebene); fehlt der Satz, gilt die aktuelle Version des eigenen
    /// Typs als angenommen. Empfänger ist die Datei-Verwaltung des Wurzel-Objekts
    /// (SaveableFile.LoadedVersionTag).
    /// </summary>
    VersionTag = 207,

    // 208 - 230 frei für künftige standardisierte Empfänger-Tags

    /// <summary>
    /// Kommentar, der in die Datei geschrieben wurde.
    /// </summary>
    Comment = 231,

    /// <summary>
    /// Version am Datei-Kopf; Content = Versionskennung der Fragment-Datei.
    /// </summary>
    SerializerVersion = 232,

    /// <summary>
    /// Benutzer, der die Datei zuletzt gespeichert hat.
    /// </summary>
    FileSaveUser = 233,

    /// <summary>
    /// UTC-Zeitpunkt der letzten Speicherung der Datei (ToString9).
    /// </summary>
    FileSaveTimeUtc = 234,

    /// <summary>
    /// Rechner, der die Binärdatei zuletzt gespeichert hat.
    /// </summary>
    Machine = 235,

    /// <summary>
    /// Copyright-Info der Datei.
    /// </summary>
    CopyrightInfo = 236,

    Type = 237,

    /// <summary>
    /// UTC-Zeitpunkt, bis zu dem der eingetragene temporäre Master erwartet wird.
    /// </summary>
    MasterTimeUtc = 238,

    /// <summary>
    /// Benutzer des aktuell eingetragenen temporären Masters.
    /// </summary>
    MasterUser = 239,

    /// <summary>
    /// Rechner des aktuell eingetragenen temporären Masters.
    /// </summary>
    MasterMachine = 240,

    /// <summary>
    /// Anwendung des aktuell eingetragenen temporären Masters.
    /// </summary>
    MasterApp = 241,

    /// <summary>
    /// Instanz-Kennung des aktuell eingetragenen temporären Masters.
    /// </summary>
    MasterId = 242,

    /// <summary>
    /// Benutzer, der die Datei erzeugt hat; bleibt über weitere Speicherungen erhalten.
    /// </summary>
    FileCreateUser = 243,

    /// <summary>
    /// UTC-Zeitpunkt der Erzeugung der Datei (ToString9); bleibt über weitere Speicherungen erhalten.
    /// </summary>
    FileCreateTimeUtc = 244,



    // 245 - 253 frei für künftige Typen

    /// <summary>
    /// Marker „Datei wird von einem anderen Prozess fortgeführt“; ersetzt den
    /// Textmarker „- CONTINUED“. Eine Datei, die darauf endet, ist in Bearbeitung.
    /// </summary>
    ContinueEof = 254,

    /// <summary>
    /// Marker „Datei sauber abgeschlossen“; ersetzt den Textmarker „- EOF“.
    /// </summary>
    Eof = 255
}
