// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

namespace TableStress;

/// <summary>
/// Zufalls-Aktionen des Formular-Stresstests; der Wert markiert den Beginn des zugehörigen Zufallsbereichs.
/// </summary>
public enum FormulaAction {
    TextfeldAnlegen = 0,    // 0-2: Textfeld auf einer Zufallsseite anlegen
    SeiteAnlegen = 3,       // 3: Stress-Seite anlegen (begrenzte Zahl)
    SeiteMetadaten = 4,     // 4: Caption/Raster einer Stress-Seite ändern
    TextfeldAendern = 5,    // 5-7: Eigenschaften eines eigenen Textfelds ändern
    Sonderwerte = 8,        // 8: Kritische Sonderzeichen im Standardwert
    ItemVerschieben = 9,    // 9: Eigenes Textfeld verschieben
    ItemSkalieren = 10,     // 10: Eigenes Textfeld skalieren
    ItemDrehen = 11,        // 11: Drehwinkel eines eigenen Textfelds ändern
    EbeneAendern = 12,      // 12: Z-Order eines eigenen Textfelds ändern
    ItemLoeschen = 13,      // 13: Eigenes Textfeld löschen
    KonsistenzPruefen = 14, // 14: In-Memory-Konsistenz prüfen
    FormularNeuLaden = 15,  // 15: Speichern, freigeben und mitten im Lauf neu laden
    SpeicherStand = 16,     // 16: Managed Memory und Working Set protokollieren
    Nachladen = 17,         // 17: Änderungen anderer Benutzer nachladen
    Idle = 18,              // 18-29: Herzschlag ohne Aktion
}
