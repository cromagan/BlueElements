// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.IO;

namespace BlueTable.Tests;

/// <summary>
/// Prüft Laden und Speichern von Tabellen ohne Chunk-Spalte sowie das Zusammenführen ihrer Journale.
/// </summary>
[TestClass]
public class TableOhneChunkTests : RoundtripTestBase {

    #region Properties

    protected override string LayoutName => "Table_btb_ohne_Chunk";

    protected override string Suffix => "btb";

    protected override bool WithChunkColumn => false;

    // Das Suffix .snp ist in SaveableFile eine private Konstante und wird hier layoutkonform geführt.
    protected override string[] AreaFileSuffixes => ["snp"];

    protected override string[] IgnoredFileSuffixes => [SaveableFile.SuffixOfFragments];

    protected override string[] IgnoredFolderMarkers => [];

    protected override bool StripFragmentHead => true;

    #endregion

    #region Methods

    [TestMethod]
    public void Verspaetete_Aenderungen_Beleben_Geloeschte_Zeile_Und_Spalte_Nicht_Wieder() {
        var dir = TestDirs.NewLayoutFolder(LayoutName);
        var datei = Path.Combine(dir, "journalzeilen.btb");
        var kopie = string.Empty;
        var benutzer = Generic.UserName;
        List<string> probleme = [];

        try {
            Generic.UserName = "LOKAL";
            Assert.IsTrue(Table.Create(datei, null).IsSuccessful);
            string key;
            using (var basis = TableAccess.LoadExisting(datei, probleme)) {
                Assert.IsNotNull(basis);
                Assert.AreEqual(string.Empty, TableFactory.Fill(basis, 3, false));
                Assert.IsNotNull(basis.Column.Add("ENTFERNT", "Zusatz", null, string.Empty));
                Assert.AreEqual(string.Empty, TableAccess.SaveAndWait(basis));
                var name = basis.Column["name"];
                Assert.IsNotNull(name);
                var mitte = TableFactory.FindRow(basis, name, "wert2", null);
                Assert.IsNotNull(mitte);
                key = mitte.KeyName;
            }

            // Beide Benutzer kennen diese Änderung. Nur der erste sieht anschließend die Löschung.
            Generic.UserName = "FREMD";
            using (var fremd = TableAccess.LoadExisting(datei, probleme)) {
                Assert.IsNotNull(fremd);
                var mitte = fremd.Row.GetByKey(key);
                Assert.IsNotNull(mitte);
                Assert.AreEqual(string.Empty, mitte.CellSet("notiz", "Vorher", "Fremde Änderung"));
                Assert.AreEqual(string.Empty, TableAccess.SaveAndWait(fremd));
            }
            kopie = TestDirs.ArbeitsKopieErstellen(datei, [], probleme);
            Assert.IsGreaterThan(0, kopie.Length, string.Join(" / ", probleme));
            var fremderKopf = Path.Combine(kopie.FilePath(), kopie.FileNameWithoutSuffix(), "_Head");
            var vorhanden = new HashSet<string>(IO.GetFiles(fremderKopf, "*.frg", SearchOption.TopDirectoryOnly), StringComparer.OrdinalIgnoreCase);

            Generic.UserName = "LOKAL";
            using (var lokal = TableAccess.LoadExisting(datei, probleme)) {
                Assert.IsNotNull(lokal);
                var mitte = lokal.Row.GetByKey(key);
                var notiz = lokal.Column["notiz"];
                Assert.IsNotNull(mitte);
                Assert.IsNotNull(notiz);
                Assert.AreEqual("Vorher", mitte.CellGetStringCore(notiz));
                var entfernt = lokal.Row.Remove(mitte, "Lokale Löschung");
                Assert.IsTrue(entfernt.IsSuccessful, entfernt.FailedReason);
                Assert.IsNull(lokal.Row.GetByKey(key));
                var zusatz = lokal.Column["ENTFERNT"];
                Assert.IsNotNull(zusatz);
                var spalteEntfernt = lokal.Column.Remove(zusatz);
                Assert.IsTrue(spalteEntfernt.IsSuccessful, spalteEntfernt.FailedReason);
                Assert.AreEqual(string.Empty, TableAccess.SaveAndWait(lokal));
            }

            // Die gültigen Änderungen vor und nach dem veralteten Zellpfad müssen beide ankommen.
            Generic.UserName = "FREMD";
            using (var veraltet = TableAccess.LoadExisting(kopie, probleme)) {
                Assert.IsNotNull(veraltet);
                var name = veraltet.Column["name"];
                Assert.IsNotNull(name);
                var links = TableFactory.FindRow(veraltet, name, "wert1", null);
                var mitte = veraltet.Row.GetByKey(key);
                var rechts = TableFactory.FindRow(veraltet, name, "wert3", null);
                Assert.IsNotNull(links);
                Assert.IsNotNull(mitte);
                Assert.IsNotNull(rechts);
                Assert.AreEqual(string.Empty, links.CellSet("menge", "11", "Davor"));
                Assert.AreEqual(string.Empty, mitte.CellSet("notiz", "Verspätet", "Veralteter Zellpfad"));
                var zusatz = veraltet.Column["ENTFERNT"];
                Assert.IsNotNull(zusatz);
                zusatz.Caption = "Verspätete Überschrift";
                Assert.AreEqual(string.Empty, rechts.CellSet("menge", "33", "Danach"));
                Assert.AreEqual(string.Empty, TableAccess.SaveAndWait(veraltet));
            }

            Generic.UserName = "LOKAL";
            using (var lokal = TableAccess.LoadExisting(datei, probleme)) {
                Assert.IsNotNull(lokal);
                Assert.IsNull(lokal.Row.GetByKey(key));
                Assert.IsNull(lokal.Column["ENTFERNT"]);
                foreach (var journal in IO.GetFiles(fremderKopf, "*.frg", SearchOption.TopDirectoryOnly)) {
                    if (vorhanden.Contains(journal)) { continue; }
                    Assert.IsTrue(IO.FileCopy(journal, Path.Combine(dir, datei.FileNameWithoutSuffix(), "_Head", journal.FileNameWithSuffix()), false));
                }
                Assert.IsTrue(lokal.BeSureToBeUpToDate(false));
                PrüfeLöschung(lokal, key);
            }

            using (var neustart = TableAccess.LoadExisting(datei, probleme)) {
                Assert.IsNotNull(neustart);
                PrüfeLöschung(neustart, key);

                // Ein ausdrücklicher ItemAdd darf denselben Schlüssel mit neuen Werten wieder anlegen.
                var neu = neustart.Row.GetOrCreateAndAdd(key, string.Empty, ChangeFlags.UserCommand, "Echte Neuaufnahme");
                Assert.IsNotNull(neu);
                Assert.AreEqual(string.Empty, neu.CellSet("name", "Neu", "Neuer Name"));
                Assert.AreEqual(string.Empty, TableAccess.SaveAndWait(neustart));
            }

            using (var geladen = TableAccess.LoadExisting(datei, probleme)) {
                Assert.IsNotNull(geladen);
                var neu = geladen.Row.GetByKey(key);
                var name = geladen.Column["name"];
                var notiz = geladen.Column["notiz"];
                Assert.IsNotNull(neu);
                Assert.IsNotNull(name);
                Assert.IsNotNull(notiz);
                Assert.AreEqual(3, geladen.Row.Count);
                Assert.AreEqual("Neu", neu.CellGetStringCore(name));
                Assert.AreEqual(string.Empty, neu.CellGetStringCore(notiz));
            }
        } finally {
            Generic.UserName = benutzer;
            if (!TestDirs.KeepRequested()) {
                if (Path.GetDirectoryName(kopie) is { Length: > 0 } ordner) { TestDirs.TryDeleteFolder(ordner); }
                TestDirs.TryDeleteFolder(dir);
            }
        }
    }

    private static void PrüfeLöschung(Table tbl, string key) {
        Assert.IsFalse(tbl.IsChunked);
        Assert.IsFalse(tbl.ReadOnly);
        Assert.IsFalse(tbl.IsFreezed);
        var name = tbl.Column["name"];
        var menge = tbl.Column["menge"];
        Assert.IsNotNull(name);
        Assert.IsNotNull(menge);
        var links = TableFactory.FindRow(tbl, name, "wert1", null);
        var rechts = TableFactory.FindRow(tbl, name, "wert3", null);
        Assert.IsNotNull(links);
        Assert.IsNotNull(rechts);
        Assert.AreEqual("11", links.CellGetStringCore(menge));
        Assert.AreEqual("33", rechts.CellGetStringCore(menge));
        Assert.IsNull(tbl.Row.GetByKey(key), $"Ein verspäteter Zellpfad hat die gelöschte Zeile '{key}' wiederhergestellt.");
        Assert.IsNull(tbl.Column["ENTFERNT"], "Eine verspätete Überschrift hat die gelöschte Spalte wiederhergestellt.");
        Assert.AreEqual(2, tbl.Row.Count);
    }

    #endregion
}
