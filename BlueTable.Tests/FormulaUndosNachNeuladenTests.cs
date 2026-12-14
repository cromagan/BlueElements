// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.IO;

namespace BlueTable.Tests;

/// <summary>
/// Formular-Datei (.cfo): Formular anlegen und befüllen, Änderungen machen, die Undo-Historie
/// merken, die Datei verwerfen, neu laden und prüfen, ob die Undo-Historie eintrags- und
/// satzweise identisch wiederhergestellt wurde.
/// </summary>
[TestClass]
public class FormulaUndosNachNeuladenTests {

    #region Methods

    /// <summary>
    /// Anlegen und befüllen, speichern, Änderungen machen, Historie merken, verwerfen,
    /// neu laden, Historie satzweise gleichen.
    /// </summary>
    [TestMethod]
    public void Formula_Undos_Werden_Nach_Verwerfen_Und_Neuladen_Exakt_Wiederhergestellt() {
        var dir = TestDirs.NewLayoutFolder("FormulaUndoNachladen");
        var mainFile = Path.Combine(dir, "fu" + TestSetup.RunId + ".cfo");
        List<string> problems = [];

        // Formular neu anlegen, befüllen und speichern: die Basis, auf der die Änderungen laufen.
        var cf = FormulaAccess.LoadExisting(mainFile, problems);

        if (cf is null) {
            Assert.Fail(ChunkUndosNachNeuladenTests.FailText(dir, "Anlegen", problems));
            return;
        }

        var error = FormulaRoundtripTestBase.Befuellen(cf);

        if (error is { Length: > 0 }) {
            cf.Dispose();
            Assert.Fail("Befüllen: " + error + "\r\nOrdner behalten: " + dir);
            return;
        }

        error = FormulaAccess.SaveAndWait(cf);

        if (error is { Length: > 0 }) {
            cf.Dispose();
            Assert.Fail("Erste Speicherung: " + error + "\r\nOrdner behalten: " + dir);
            return;
        }

        // Einige Änderungen: Standardwert ändern, Textfeld neu, Seite neu.
        error = VeraenderungenMachen(cf);

        if (error is { Length: > 0 }) {
            cf.Dispose();
            Assert.Fail("Änderungen: " + error + "\r\nOrdner behalten: " + dir);
            return;
        }

        error = FormulaAccess.SaveAndWait(cf);

        if (error is { Length: > 0 }) {
            cf.Dispose();
            Assert.Fail("Zweite Speicherung: " + error + "\r\nOrdner behalten: " + dir);
            return;
        }

        // Die Undos merken: je Eintrag ein Fingerabdruck über alle seine Sätze.
        var merken = ChunkUndosNachNeuladenTests.UndoFingerprints(cf.Undos);
        cf.Dispose();

        if (merken.Count == 0) {
            Assert.Fail("Das Formular hat keine Undo-Historie aufgebaut — die Wiederherstellung kann nicht geprüft werden.\r\nOrdner behalten: " + dir);
            return;
        }

        // Verwerfen war das Dispose; jetzt neu laden.
        var neu = FormulaAccess.LoadExisting(mainFile, problems);

        if (neu is null) {
            Assert.Fail(ChunkUndosNachNeuladenTests.FailText(dir, "Neu laden", problems));
            return;
        }

        // Prüfen: Die Undo-Historie muss eintrags- und satzweise identisch sein.
        var geladen = ChunkUndosNachNeuladenTests.UndoFingerprints(neu.Undos);

        var speichern = FormulaAccess.SaveAndWait(neu);

        if (speichern is { Length: > 0 }) { problems.Add("Speichern nach dem Neuladen: " + speichern); }

        neu.Dispose();

        if (geladen.Count != merken.Count) {
            problems.Add("Eintrag-Anzahl der Historie: " + geladen.Count + ", erwartet " + merken.Count);
        }

        for (var i = 0; i < Math.Min(merken.Count, geladen.Count); i++) {
            if (string.Equals(merken[i], geladen[i], StringComparison.Ordinal)) { continue; }

            problems.Add("Eintrag " + i.ToString1() + " weicht ab:\r\n  gemerkt: " + merken[i] + "\r\n  geladen: " + geladen[i]);
            break;
        }

        if (!TestDirs.KeepRequested()) { TestDirs.TryDeleteFolder(dir); }

        if (problems.Count > 0) {
            Assert.Fail(ChunkUndosNachNeuladenTests.FailText(dir, "Undo-Historie nach dem Neuladen", problems));
        }
    }

    #endregion

    #region Helpers

    /// <summary>
    /// Macht einige Änderungen am Formular: Standardwert eines Textfelds ändern, ein neues
    /// Textfeld und eine neue Seite anlegen. Liefert leer bei Erfolg, sonst den Fehlertext.
    /// </summary>
    private static string VeraenderungenMachen(ConnectedFormula cf) {
        try {
            var item = FormulaRoundtripTestBase.FindeTextfeld(cf, "Feld_A");

            if (item is null) { return "Feld 'Feld_A' nicht gefunden."; }

            item.DefaultValue = "Undo-Test ÄÖÜ ✓ \"Zitat\" " + TestSetup.RunId;

            var page = cf.Pages.GetByCaption("Seite_Eins");

            if (page is not { IsDisposed: false }) { return "Seite 'Seite_Eins' nicht gefunden."; }

            var error = FormulaRoundtripTestBase.TextfeldAnlegen(page, "Feld_C", "feld_c", "Zusatzwert", "Info C");

            if (error is { Length: > 0 }) { return error; }

            _ = cf.AddPage("Seite_Zwei");

            return string.Empty;
        } catch (Exception ex) {
            return "Änderungen: " + ex.GetType().Name + " " + ex.Message;
        }
    }

    #endregion
}
