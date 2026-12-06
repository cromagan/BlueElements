// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.IO;

namespace BlueTable.Tests;

/// <summary>
/// Roundtrip-Test für Layout-Dateien (.bcr) wie BeCreative sie hinterlässt: Die Ausgangsdatei
/// ist ein Legacy-Text (ITEMCOLLECTION-Root), der beim Laden automatisch ins Fragment-Format
/// konvertiert wird. Danach derselbe Ablauf wie bei Formularen: speichern, verwerfen, neu
/// laden und vergleichen — byte-weise und inhaltlich.
/// </summary>
[TestClass]
public class BeCreativeBcrTests : FormulaRoundtripTestBase {

    #region Properties

    protected override string LayoutName => "Layout_bcr";

    protected override string Suffix => "bcr";

    #endregion

    #region Methods

    /// <summary>
    /// Schreibt ein Legacy-Layout (eine Seite mit Textfeld) als .bcr-Text; die Konvertierung übernimmt das Laden.
    /// </summary>
    protected override string DateiAnlegen(string mainFile) {
        try {
            var page = new CollectionPadItem {
                Caption = "Layout_Quelle",
                GridShow = 5f,
                GridSnap = 5f
            };

            var error = TextfeldAnlegen(page, "Quellfeld", "quelle", "ÄÖÜ Layout ✓ \"Zitat\"", "Info Quelle");

            if (error is { Length: > 0 }) { return error; }

            var opr = WriteAllText(mainFile, page.ParseableItems().FinishParseable(), Win1252, false);

            if (opr.IsFailed) { return "Legacy-Datei schreiben: " + opr.FailedReason; }

            // Statischer Schalter für Nicht-UI-Hosts: Legacy ohne Rückfrage übernehmen.
            ConnectedFormula.ConvertLegacyAutomatically = true;

            return string.Empty;
        } catch (Exception ex) {
            return "Legacy-Datei anlegen: " + ex.GetType().Name + " " + ex.Message;
        }
    }

    #endregion
}
