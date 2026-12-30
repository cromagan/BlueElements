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

    [TestMethod]
    public void Gesperrtes_Layout_Wird_Nicht_Als_Leeres_Formular_Konvertiert() {
        var dir = TestDirs.NewLayoutFolder(LayoutName);
        var file = Path.Combine(dir, "Gesperrt.bcr");
        Assert.AreEqual(string.Empty, DateiAnlegen(file));
        var bytes = IO.ReadAllBytes(file, 1).Value as byte[];
        Assert.IsNotNull(bytes);
        using (var sperre = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None)) {
            Assert.IsNull(ConnectedFormula.Get(file));
        }
        CollectionAssert.AreEqual(bytes, IO.ReadAllBytes(file, 1).Value as byte[]);
        Assert.IsFalse(IO.FileExists(file + ".bak"));
        Assert.IsFalse(IO.DirectoryExists(Path.ChangeExtension(file, null)));

        using (var cf = ConnectedFormula.Get(file)) {
            Assert.IsNotNull(cf);
            Assert.IsFalse(cf.IsReadOnly);
            Assert.IsTrue(cf.Pages.Count > 0);
        }
        CollectionAssert.AreEqual(bytes, IO.ReadAllBytes(file + ".bak", 1).Value as byte[]);
        if (!TestDirs.KeepRequested()) { TestDirs.TryDeleteFolder(dir); }
    }

    [TestMethod]
    public void Speichern_Unter_Erhaelt_Die_Quelle_Bei_Zielkonflikt() {
        var dir = TestDirs.NewLayoutFolder(LayoutName);
        var file = Path.Combine(dir, "Quelle.bcr");
        var ziel = Path.Combine(dir, "Kopie.bcr");
        var belegt = Path.Combine(dir, "Belegt.bcr");
        Assert.AreEqual(string.Empty, DateiAnlegen(file));
        byte[] daten = [0, 1, 2, 255];
        Assert.IsTrue(IO.WriteAllBytes(belegt, daten).IsSuccessful);
        using (var cf = ConnectedFormula.Get(file)) {
            Assert.IsNotNull(cf);
            var original = cf.Filename;
            Assert.IsTrue(cf.SaveAs(belegt).IsFailed);
            Assert.AreEqual(original, cf.Filename);
            CollectionAssert.AreEqual(daten, IO.ReadAllBytes(belegt, 1).Value as byte[]);
            var result = cf.SaveAs(ziel);
            Assert.IsTrue(result.IsSuccessful, result.FailedReason);
            Assert.IsFalse(cf.SaveRequired);
        }

        using (var quelle = ConnectedFormula.Get(file)) {
            using var kopie = ConnectedFormula.Get(ziel);
            Assert.IsNotNull(quelle);
            Assert.IsNotNull(kopie);
            Assert.IsTrue(quelle.Pages.Count > 0);
            Assert.AreEqual(quelle.Pages.Count, kopie.Pages.Count);
            CollectionAssert.AreEqual(quelle.ParseableItems(), kopie.ParseableItems());
        }
        if (!TestDirs.KeepRequested()) { TestDirs.TryDeleteFolder(dir); }
    }

    /// <summary>
    /// Schreibt ein Legacy-Layout mit einem Textfeld als .bcr-Datei.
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
