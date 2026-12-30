// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.IO;
using System.Threading;

namespace BlueTable.Tests;

/// <summary>
/// Prüft, dass ältere Chunk-Dateien neuere Journaländerungen mit und ohne Zeilenstempel erhalten.
/// </summary>
[TestClass]
public class ChunkAltstandTests {

    #region Methods

    /// <summary>
    /// Der ältere Haupt-Chunk mit X darf den jüngeren, mit Y gestempelten Wert nicht überschreiben.
    /// </summary>
    [TestMethod]
    public void Chunk_Altstand_Ueberschreibt_Nicht_Frischeren_Kopfstand() {
        var dir = TestDirs.NewLayoutFolder("ChunkAltstand");
        var mainFile = Path.Combine(dir, "ca.btb");
        var chunkOrdner = Path.Combine(dir, "ca", "_");
        List<string> problems = [];

        try {
            // Sitzung A: Tabelle anlegen, Zeile mit Zellwert X, speichern.
            var opr = Table.Create(mainFile, null);

            if (opr.IsFailed) { Assert.Fail("Anlegen fehlgeschlagen: " + opr.FailedReason + "\r\nOrdner behalten: " + dir); }

            var tbl = TableAccess.LoadExisting(mainFile, problems);

            if (tbl is null) { Assert.Fail(FailText(dir, "Laden A", problems)); }

            var notizSpalte = tbl.Column.Add("notiz", "Notiz", TableFactory.TextOneLineFormat(), string.Empty);
            var chunkSpalte = tbl.Column.Add("chunk", "Chunk", TableFactory.TextOneLineFormat(), string.Empty);

            if (notizSpalte is null || chunkSpalte is null) {
                tbl.Dispose();
                Assert.Fail("Spalten konnten nicht angelegt werden.");
            }

            if (chunkSpalte is { IsDisposed: false } cvc) { cvc.Value_for_Chunk = ChunkType.ByName; }

            // Die Systemspalten (SysRowChangeDate) sind Basis des Altstand-Schutzes.
            tbl.EnableScript();
            tbl.Column.GetSystems();

            // Die Zeile startet mit Chunk-Wert (Muss-Spalte beim Anlegen) und die
            // Chunk-Zelle wird danach geleert: Sie gehört damit zum Haupt-Daten-Chunk
            // `_` und liegt zugleich im Kopf-Snapshot.
            var oprZeile = tbl.Row.Add([new FilterItem(chunkSpalte, FilterType.Istgleich, chunkSpalte.AutoCorrect("Alpha", true))], "ChunkAltstand Aufbau");

            if (oprZeile.IsFailed || oprZeile.Value is not RowItem zeileA) {
                tbl.Dispose();
                Assert.Fail("Zeile konnte nicht angelegt werden: " + oprZeile.FailedReason);
                return;
            }

            var xFehler = zeileA.CellSet(notizSpalte, "X", "ChunkAltstand A");

            if (xFehler is { Length: > 0 }) {
                tbl.Dispose();
                Assert.Fail("Zellwert X: " + xFehler);
            }

            var saveA = TableAccess.SaveAndWait(tbl);

            if (saveA is { Length: > 0 }) {
                tbl.Dispose();
                Assert.Fail("Speichern A: " + saveA);
            }

            var leerFehler = zeileA.CellSet(chunkSpalte, string.Empty, "ChunkAltstand A Chunk leer");

            if (leerFehler is { Length: > 0 }) {
                tbl.Dispose();
                Assert.Fail("Chunk-Zelle leeren: " + leerFehler);
            }

            var saveA2 = TableAccess.SaveAndWait(tbl);

            if (saveA2 is { Length: > 0 }) {
                tbl.Dispose();
                Assert.Fail("Speichern A2: " + saveA2);
            }

            // Den Platten-Altstand der `_`-Chunk-Dateien für die spätere Manipulation merken.
            tbl.Dispose();
            var altDatei = NeuesteChunkDatei(chunkOrdner) ?? throw new AssertFailedException("Keine `_`-Chunk-Datei nach Sitzung A. Ordner behalten: " + dir);
            var altBytes = File.ReadAllBytes(altDatei);
            var altName = Path.GetFileName(altDatei);

            // Sitzung B: Laden, Zellwert Y (frischerer Zeilen-Stempel), speichern.
            tbl = TableAccess.LoadExisting(mainFile, problems);

            if (tbl is null) { Assert.Fail(FailText(dir, "Laden B", problems)); }

            var notizB = tbl.Column["notiz"];

            if (notizB is not { IsDisposed: false }) {
                tbl.Dispose();
                Assert.Fail("Spalte notiz nach Laden B nicht gefunden.\r\nOrdner behalten: " + dir);
                return;
            }

            var zeileB = ZeileMitNotiz(tbl, notizB, "X");

            if (zeileB is not { IsDisposed: false }) {
                tbl.Dispose();
                Assert.Fail("Zeile nach Laden B nicht gefunden.\r\nOrdner behalten: " + dir);
                return;
            }

            // Die Zeilen-Stempel tragen Sekunden-Präzision; der Abstand zur A-Sitzung
            // muss deshalb eine Sekunde überschreiten, sonst ist der Frische-Vergleich
            // des Altstand-Schutzes nicht eindeutig.
            Thread.Sleep(1100);

            var yFehler = zeileB.CellSet(notizB, "Y", "ChunkAltstand B");

            if (yFehler is { Length: > 0 }) {
                tbl.Dispose();
                Assert.Fail("Zellwert Y: " + yFehler);
            }

            var saveB = TableAccess.SaveAndWait(tbl);

            if (saveB is { Length: > 0 }) {
                tbl.Dispose();
                Assert.Fail("Speichern B: " + saveB);
            }

            tbl.Dispose();

            // Nur der Stand von A liegt im Haupt-Chunk. Das Journal enthält bereits die Änderung von B.
            foreach (var datei in Directory.GetFiles(chunkOrdner, "*.chk")) { File.Delete(datei); }

            File.WriteAllBytes(Path.Combine(chunkOrdner, altName), altBytes);

            // Sitzung C: Laden — der Altstand darf den frischeren Kopf-Stand nicht zurückholen.
            tbl = TableAccess.LoadExisting(mainFile, problems);

            if (tbl is null) { Assert.Fail(FailText(dir, "Laden C", problems)); }

            var notizC = tbl.Column["notiz"];

            if (notizC is not { IsDisposed: false }) {
                tbl.Dispose();
                Assert.Fail("Spalte notiz nach Laden C nicht gefunden.\r\nOrdner behalten: " + dir);
                return;
            }

            var geladen = string.Empty;
            if (ZeileMitNotiz(tbl, notizC, "X") is { IsDisposed: false }) {
                geladen = "X";
            } else if (ZeileMitNotiz(tbl, notizC, "Y") is { IsDisposed: false }) {
                geladen = "Y";
            }

            tbl.Dispose();

            if (!string.Equals(geladen, "Y", StringComparison.Ordinal)) {
                Assert.Fail("Der geladene Stand ist '" + (geladen is { Length: > 0 } ? geladen : "LEER") + "' statt 'Y'" + (geladen is { Length: > 0 } ? " — der Chunk-Altstand hat den frischeren Kopf-Stand überschrieben." : string.Empty) + "\r\nOrdner behalten: " + dir);
            }
        } finally {
            if (!TestDirs.KeepRequested()) { TestDirs.TryDeleteFolder(dir); }
        }
    }

    [TestMethod]
    public void Fremdes_Journal_Bleibt_Beim_Chunkladen_Ohne_Aenderungsdatum_Erhalten() {
        var dir = TestDirs.NewLayoutFolder("ChunkJournal");
        var quelle = Path.Combine(dir, "journaltest.btb");
        var kopie = string.Empty;
        var benutzer = Generic.UserName;
        List<string> probleme = [];

        try {
            Assert.IsTrue(Table.Create(quelle, null).IsSuccessful);
            string geändert;
            string gelöscht;
            using (var basis = TableAccess.LoadExisting(quelle, probleme)) {
                Assert.IsNotNull(basis);
                Assert.AreEqual(string.Empty, TableFactory.Fill(basis, 4, true));
                Assert.IsNull(basis.Column.SysRowChangeDate);
                var name = basis.Column["name"];
                var zusatz = basis.Column.Add("zusatz", "Zusatz", TableFactory.TextOneLineFormat(), string.Empty);
                Assert.IsNotNull(name);
                Assert.IsNotNull(zusatz);
                var erste = TableFactory.FindRow(basis, name, "wert1", "cb1");
                var letzte = TableFactory.FindRow(basis, name, "wert4", "cb1");
                Assert.IsNotNull(erste);
                Assert.IsNotNull(letzte);
                geändert = erste.KeyName;
                gelöscht = letzte.KeyName;

                // Dieser Wert steht nur im Chunk. Das Journal allein kann die Zeile nicht rekonstruieren.
                Assert.AreEqual(string.Empty, erste.CellSet(zusatz, "Basis", "Import", ChangeFlags.None));
                basis.MarkChanged();
                Assert.AreEqual(string.Empty, TableAccess.SaveAndWait(basis));
            }

            kopie = TestDirs.ArbeitsKopieErstellen(quelle, [], probleme);
            Assert.IsGreaterThan(0, kopie.Length, FailText(dir, "Arbeitskopie", probleme));
            var daten = Path.Combine(kopie.FilePath(), kopie.FileNameWithoutSuffix());
            var kopf = Path.Combine(dir, quelle.FileNameWithoutSuffix(), "_Head");
            var vorhanden = new HashSet<string>(IO.GetFiles(kopf, "*.frg", SearchOption.TopDirectoryOnly), StringComparer.OrdinalIgnoreCase);
            Assert.IsNotNull(NeuesteChunkDatei(Path.Combine(daten, "cb1")));

            Generic.UserName = "FREMD";
            string angelegt;
            using (var autor = TableAccess.LoadExisting(quelle, probleme)) {
                Assert.IsNotNull(autor);
                var erste = autor.Row.GetByKey(geändert);
                var letzte = autor.Row.GetByKey(gelöscht);
                var name = autor.Column["name"];
                var chunk = autor.Column.ChunkValueColumn;
                var zusatz = autor.Column["zusatz"];
                Assert.IsNotNull(erste);
                Assert.IsNotNull(letzte);
                Assert.IsNotNull(name);
                Assert.IsNotNull(chunk);
                Assert.IsNotNull(zusatz);
                Assert.AreEqual("Basis", erste.CellGetStringCore(zusatz));
                Assert.AreEqual(string.Empty, erste.CellSet("notiz", "Aktuell", "Fremde Änderung"));
                Assert.IsTrue(autor.Row.Remove(letzte, "Fremde Löschung").IsSuccessful);
                var add = autor.Row.Add([new FilterItem(name, FilterType.Istgleich, "Neu"),
                    new FilterItem(chunk, FilterType.Istgleich, "cb1")], "Fremde Anlage");
                var neu = add.Value as RowItem;
                Assert.IsNotNull(neu, add.FailedReason);
                angelegt = neu.KeyName;
                Assert.IsTrue(autor.SaveRequired);
            }
            Generic.UserName = benutzer;

            // Die Kopie erhält nur die abgeschlossenen neuen Journale. Ihr Chunk bleibt auf dem Basisstand.
            var kopiert = 0;
            foreach (var journal in IO.GetFiles(kopf, "*.frg", SearchOption.TopDirectoryOnly)) {
                if (vorhanden.Contains(journal)) { continue; }
                Assert.IsTrue(IO.FileCopy(journal, Path.Combine(daten, "_Head", journal.FileNameWithSuffix()), false));
                kopiert++;
            }
            Assert.IsGreaterThan(0, kopiert);
            var chunks = IO.GetFiles(daten, "*.chk", SearchOption.AllDirectories);
            using (var leser = Table.Get(kopie)) {
                Assert.IsNotNull(leser);
                Assert.IsTrue(leser.BeSureToBeUpToDate(false));
                Assert.IsTrue(leser.LoadTableRows(false, -1));
                PrüfeJournalstand(leser, geändert, gelöscht, angelegt);

                // Eine reine Kopfänderung darf die fremden Zeilen nicht als eigene Chunk-Datei veröffentlichen.
                leser.Caption = "Neuer Tabellenkopf";
                Assert.IsTrue(leser.SaveRequired);
                Assert.AreEqual(string.Empty, TableAccess.SaveAndWait(leser));
            }
            CollectionAssert.AreEquivalent(chunks, IO.GetFiles(daten, "*.chk", SearchOption.AllDirectories));

            using (var erneut = TableAccess.LoadExisting(kopie, probleme)) {
                Assert.IsNotNull(erneut);
                Assert.AreEqual("Neuer Tabellenkopf", erneut.Caption);
                PrüfeJournalstand(erneut, geändert, gelöscht, angelegt);
            }
        } finally {
            Generic.UserName = benutzer;
            if (!TestDirs.KeepRequested()) {
                if (Path.GetDirectoryName(kopie) is { Length: > 0 } arbeitsordner) { TestDirs.TryDeleteFolder(arbeitsordner); }
                TestDirs.TryDeleteFolder(dir);
            }
        }
    }

    [TestMethod]
    public void Verschieben_Und_Loeschen_Bereinigen_Die_Gespeicherten_Chunks() {
        var dir = TestDirs.NewLayoutFolder("ChunkWechsel");
        var datei = Path.Combine(dir, "verschieben.btb");
        var basis = Path.Combine(dir, "verschieben");
        var quelle = Path.Combine(basis, "cb1");
        var ziel = Path.Combine(basis, "cb2");
        var dritter = Path.Combine(basis, "cb0");
        List<string> probleme = [];
        Assert.IsTrue(Table.Create(datei, null).IsSuccessful);
        using (var tbl = TableAccess.LoadExisting(datei, probleme)) {
            Assert.IsNotNull(tbl);
            Assert.AreEqual(string.Empty, TableFactory.Fill(tbl, 3, true));
            Assert.AreEqual(string.Empty, TableAccess.SaveAndWait(tbl));
        }

        using (var tbl = TableAccess.LoadExisting(datei, probleme)) {
            Assert.IsNotNull(tbl);
            var name = tbl.Column["name"];
            var chunk = tbl.Column.ChunkValueColumn;
            Assert.IsNotNull(name);
            Assert.IsNotNull(chunk);
            var a = TableFactory.FindRow(tbl, name, "wert1", "cb1");
            var b = TableFactory.FindRow(tbl, name, "wert2", "cb2");
            var c = TableFactory.FindRow(tbl, name, "wert3", "cb0");
            Assert.IsNotNull(a);
            Assert.IsNotNull(b);
            Assert.IsNotNull(c);
            var unverändert = NeuesteChunkDatei(dritter);
            Assert.IsNotNull(unverändert);
            PrüfeChunkSchlüssel(quelle, [a.KeyName]);
            PrüfeChunkSchlüssel(ziel, [b.KeyName]);

            Assert.AreEqual(string.Empty, a.CellSet(chunk, "cb2", "Zeile verschieben"));
            Assert.AreEqual(string.Empty, TableAccess.SaveAndWait(tbl));
            PrüfeChunkSchlüssel(quelle, []);
            PrüfeChunkSchlüssel(ziel, [a.KeyName, b.KeyName]);
            Assert.AreEqual(unverändert, NeuesteChunkDatei(dritter));

            Assert.IsTrue(tbl.Row.Remove(a, "Verschobene Zeile löschen").IsSuccessful);
            Assert.AreEqual(string.Empty, b.CellSet(chunk, string.Empty, "Leerer Chunk-Wert"));
            Assert.AreEqual(string.Empty, TableAccess.SaveAndWait(tbl));
            PrüfeChunkSchlüssel(quelle, []);
            PrüfeChunkSchlüssel(ziel, []);
            PrüfeChunkSchlüssel(Path.Combine(basis, "_"), [b.KeyName]);
            PrüfeChunkSchlüssel(dritter, [c.KeyName]);
            Assert.AreEqual(unverändert, NeuesteChunkDatei(dritter));
        }

        using (var erneut = TableAccess.LoadExisting(datei, probleme)) {
            Assert.IsNotNull(erneut);
            Assert.AreEqual(2, erneut.Row.Count);
            var name = erneut.Column["name"];
            Assert.IsNotNull(name);
            Assert.IsNotNull(TableFactory.FindRow(erneut, name, "wert2", string.Empty));
            Assert.IsNotNull(TableFactory.FindRow(erneut, name, "wert3", "cb0"));
        }
        Assert.IsEmpty(probleme, FailText(dir, "Chunkwechsel", probleme));
        if (!TestDirs.KeepRequested()) { TestDirs.TryDeleteFolder(dir); }
    }

    #endregion

    #region Helpers

    /// <summary>
    /// Vergleicht den tatsächlichen Dateiinhalt ohne Einspielen der Journale.
    /// </summary>
    private static void PrüfeChunkSchlüssel(string ordner, string[] erwartet) {
        var datei = NeuesteChunkDatei(ordner);
        Assert.IsNotNull(datei, ordner);
        var bytes = IO.ReadAllBytes(datei, 1).Value as byte[];
        Assert.IsNotNull(bytes);
        var inhalt = bytes.IsZipped() ? bytes.UnzipIt() : bytes;
        Assert.IsNotNull(inhalt);
        Assert.IsTrue(FragmentRecord.HasValidEofMarker(inhalt));
        using var stream = new MemoryStream(inhalt, false);
        List<string> gefunden = [];
        while (FragmentRecord.TryReadNext(stream, null) is { } satz) {
            if (satz is { Depth: 2, TagType: FragmentTagType.ItemAdd }) { gefunden.Add(satz.KeyNameContent); }
        }
        Assert.AreEqual(stream.Length, stream.Position);
        CollectionAssert.AreEquivalent(erwartet, gefunden, datei);
    }

    private static void PrüfeJournalstand(Table tbl, string geändert, string gelöscht, string angelegt) {
        Assert.IsNull(tbl.Column.SysRowChangeDate);
        Assert.IsTrue(tbl.ChunkIsLoaded("cb1"));
        var notiz = tbl.Column["notiz"];
        var zusatz = tbl.Column["zusatz"];
        var name = tbl.Column["name"];
        Assert.IsNotNull(notiz);
        Assert.IsNotNull(zusatz);
        Assert.IsNotNull(name);
        var erste = tbl.Row.GetByKey(geändert);
        var neu = tbl.Row.GetByKey(angelegt);
        Assert.IsNotNull(erste);
        Assert.AreEqual("Aktuell", erste.CellGetStringCore(notiz), "Der Chunk hat die Journaländerung überschrieben.");
        Assert.AreEqual("Basis", erste.CellGetStringCore(zusatz), "Der unveränderte Wert aus dem Chunk fehlt.");
        Assert.IsNull(tbl.Row.GetByKey(gelöscht), "Die gelöschte Zeile ist wieder erschienen.");
        Assert.IsNotNull(neu, "Die neue Zeile fehlt nach dem Chunk-Laden.");
        Assert.AreEqual("Neu", neu.CellGetStringCore(name));
        Assert.AreEqual("cb1", neu.ChunkValue);
        Assert.AreEqual(4, tbl.Row.Count);
    }

    /// <summary>
    /// Sucht die erste Zeile mit dem genauen Notiz-Wert, ohne die Filter-Engine.
    /// </summary>
    private static RowItem? ZeileMitNotiz(Table tbl, ColumnItem notizSpalte, string wert) {
        foreach (var row in tbl.Row) {
            if (row is { IsDisposed: false } && string.Equals(row.CellGetString(notizSpalte), wert, StringComparison.Ordinal)) { return row; }
        }

        return null;
    }

    /// <summary>
    /// Liefert den Pfad der neuesten Chunk-Datei des Ordners (Zeitstempel im Datei-Namen), oder null.
    /// </summary>
    private static string? NeuesteChunkDatei(string chunkOrdner) {
        var dateien = IO.GetFiles(chunkOrdner, "*.chk", SearchOption.TopDirectoryOnly);
        Array.Sort(dateien, StringComparer.OrdinalIgnoreCase);
        return dateien.LastOrDefault();
    }

    /// <summary>
    /// Baut den Meldungstext mit Problem-Liste und behaltenem Ordner.
    /// </summary>
    private static string FailText(string dir, string phase, List<string> problems) => phase + " fehlgeschlagen:\r\n  - " + string.Join("\r\n  - ", problems) + "\r\nOrdner behalten: " + dir;

    #endregion
}
