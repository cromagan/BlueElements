// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.IO;

namespace BlueTable.Tests;

/// <summary>
/// Prüft die Kommentar-Kette bis zum Undo: Kommentare von Zeilen-Anlegen, Zell-Änderung
/// und Zeilen-Löschen müssen in der Änderungs-Historie ankommen und einen
/// Speichern-Nachladen-Roundtrip überstehen (Meta-Stempel: Benutzer, Zeitpunkt, Kommentar).
/// </summary>
[TestClass]
public class UndoCommentTests {

    #region Methods

    [TestMethod]
    public void Kommentare_Erreichen_Undo_Historie_Und_Ueberstehen_Roundtrip() {
        var dir = TestDirs.NewLayoutFolder("UndoComments");
        var mainFile = Path.Combine(dir, "rtundo" + TestSetup.RunId + ".btb");
        List<string> problems = [];

        const string kommentarAnlegen = "Kommentar-ZeilenAnlegen";
        const string kommentarZelle = "Kommentar-ZellÄnderung";
        const string kommentarLoeschen = "Kommentar-ZeilenLöschen";

        var opr = Table.Create(mainFile, null);

        if (opr.IsFailed) {
            Assert.Fail("Anlegen fehlgeschlagen: " + opr.FailedReason + "\r\nOrdner behalten: " + dir);
            return;
        }

        var tbl = TableAccess.LoadExisting(mainFile, problems);

        if (tbl is null) { Fail(dir, problems, "Tabelle nach dem Anlegen nicht benutzbar"); return; }

        var nameSpalte = tbl.Column.Add("name", "Name", null, string.Empty);

        if (nameSpalte is not { IsDisposed: false }) {
            tbl.Dispose();
            Fail(dir, problems, "Spalte 'name' konnte nicht angelegt werden");
            return;
        }

        // Zeile anlegen — der Kommentar muss in den Aufnahme-Journal-Satz
        var oprRow = tbl.Row.Add([new FilterItem(nameSpalte, FilterType.Istgleich, "wert1")], kommentarAnlegen);

        if (oprRow.IsFailed || oprRow.Value is not RowItem row) {
            tbl.Dispose();
            Fail(dir, problems, "Zeile anlegen: " + oprRow.FailedReason);
            return;
        }

        // Zelle ändern — der Kommentar muss in den Zell-Journal-Satz
        var mengeSpalte = tbl.Column.Add("menge", "Menge", null, string.Empty);
        var fehlerZelle = mengeSpalte is not { IsDisposed: false } menge ? "Spalte 'menge' fehlt" : row.CellSet(menge, "42", kommentarZelle);

        if (fehlerZelle is { Length: > 0 }) {
            tbl.Dispose();
            Fail(dir, problems, "Zelle setzen: " + fehlerZelle);
            return;
        }

        // Zeile löschen — der Kommentar muss in den Entfernungs-Journal-Satz
        var oprDel = tbl.Row.Remove(row, kommentarLoeschen);

        if (oprDel.IsFailed) {
            tbl.Dispose();
            Fail(dir, problems, "Zeile löschen: " + oprDel.FailedReason);
            return;
        }

        AssertKommentarInUndos(tbl, kommentarAnlegen, problems);
        AssertKommentarInUndos(tbl, kommentarZelle, problems);
        AssertKommentarInUndos(tbl, kommentarLoeschen, problems);

        // Roundtrip: Die Historie inkl. Meta-Stempel muss den Stand überstehen
        var error = TableAccess.SaveAndWait(tbl);
        tbl.Dispose();

        if (error is { Length: > 0 }) { Fail(dir, problems, "Speichern: " + error); return; }

        tbl = TableAccess.LoadExisting(mainFile, problems);

        if (tbl is null) { Fail(dir, problems, "Tabelle nach dem Nachladen nicht benutzbar"); return; }

        AssertKommentarInUndos(tbl, kommentarAnlegen, problems);
        AssertKommentarInUndos(tbl, kommentarZelle, problems);
        AssertKommentarInUndos(tbl, kommentarLoeschen, problems);

        tbl.Dispose();

        if (!TestDirs.KeepRequested()) { TestDirs.TryDeleteFolder(dir); }

        if (problems is { Count: > 0 }) { Assert.Fail("Kommentar-Kette fehlerhaft:\r\n  - " + string.Join("\r\n  - ", problems)); }
    }

    #endregion

    #region Helpers

    /// <summary>
    /// Prüft, dass die Änderungs-Historie mindestens einen Eintrag mit dem gesuchten Kommentar trägt.
    /// </summary>
    private static void AssertKommentarInUndos(Table tbl, string kommentar, List<string> problems) {
        var changes = FragmentChanges.Of<Table>(tbl.Undos, null);

        foreach (var eintrag in changes) {
            if (string.Equals(eintrag.Kommentar, kommentar, StringComparison.Ordinal)) { return; }
        }

        problems.Add("Kommentar fehlt in der Historie: '" + kommentar + "' (" + changes.Count + " Einträge)");
    }

    /// <summary>
    /// Versieht die Meldung mit dem Test-Ordner und verwirft die Tabelle nicht — der Aufrufer hat bereits aufgeräumt.
    /// </summary>
    private static void Fail(string dir, List<string> problems, string meldung) {
        problems.Insert(0, meldung);
        Assert.Fail(meldung + "\r\nWeitere Probleme: " + string.Join("; ", problems) + "\r\nOrdner behalten: " + dir);
    }

    #endregion
}
