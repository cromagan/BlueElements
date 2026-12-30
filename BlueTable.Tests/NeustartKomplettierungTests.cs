// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.IO;

namespace BlueTable.Tests;

/// <summary>
/// Reproduktion des 1-KB-Snapshot-Problems: Nach einem Neustart muss die Änderungs-Historie
/// aus dem Kopf-Snapshot wiederhergestellt sein und die nächste Komplettierung muss sie
/// vollständig in den neuen Snapshot übernehmen — der Kopf bleibt komplett (Undos,
/// Arrangements, Skripte), statt praktisch leer zu entstehen.
/// </summary>
[TestClass]
public class NeustartKomplettierungTests {

    #region Methods

    /// <summary>
    /// Anlegen und Befüllen, Neustart mit Historie-Prüfung, Komplettierung erzwingen und
    /// Undo-Blöcke des neuen Snapshots gegen die Historie vor der Komplettierung gleichen.
    /// </summary>
    [TestMethod]
    public void Neustart_Komplettierung_Erhaelt_UndoHistorie() {
        var dir = TestDirs.NewLayoutFolder("NeustartKomplettierung");
        var mainFile = Path.Combine(dir, "nk.btb");

        List<string> problems = [];

        // Sitzung 1: Anlegen, Befüllen, Skript ergänzen, speichern.
        var opr = Table.Create(mainFile, null);

        if (opr.IsFailed) { Assert.Fail("Anlegen fehlgeschlagen: " + opr.FailedReason + "\r\nOrdner behalten: " + dir); }

        var tbl = TableAccess.LoadExisting(mainFile, problems);

        if (tbl is null) { Assert.Fail(FailText(dir, "Laden nach dem Anlegen", problems)); }

        var error = TableFactory.Fill(tbl, 6, true);

        if (error is { Length: > 0 }) {
            tbl.Dispose();
            Assert.Fail("Befüllen: " + error + "\r\nOrdner behalten: " + dir);
        }

        error = TableFactory.AddScript(tbl, "nk_script", "DebugPrint(\"Neustart-Komplettierung-Test\");");

        if (error is { Length: > 0 }) {
            tbl.Dispose();
            Assert.Fail("Skript anlegen: " + error + "\r\nOrdner behalten: " + dir);
        }

        error = TableAccess.SaveAndWait(tbl);

        if (error is { Length: > 0 }) {
            tbl.Dispose();
            Assert.Fail("Erste Speicherung: " + error + "\r\nOrdner behalten: " + dir);
        }

        tbl.Dispose();

        // Sitzung 2 (Neustart): Die Historie muss aus dem Snapshot bzw. den Journalen
        // wiederhergestellt sein; die Komplettierung schreibt daraus den neuen Kopf.
        tbl = TableAccess.LoadExisting(mainFile, problems);

        if (tbl is null) { Assert.Fail(FailText(dir, "Neustart: Laden", problems)); }

        var historieVorKomplettierung = CountUndoEntries(tbl.Undos);
        var snapshotsVorher = SnapshotAnzahl(dir, mainFile);

        var reorganizeFehler = tbl.ReorganizeChunks();
        tbl.WaitDiskOperationFinished();

        var snapshotsNachher = SnapshotAnzahl(dir, mainFile);
        var undoBloeckeImNeuenSnapshot = UndoHistoryCountOfNewestSnapshot(dir, mainFile);

        tbl.Dispose();

        if (!TestDirs.KeepRequested()) { TestDirs.TryDeleteFolder(dir); }

        if (historieVorKomplettierung <= 0) {
            Assert.Fail("Nach dem Neustart ist die Änderungs-Historie leer — die Wiederherstellung aus dem Kopf-Snapshot fehlt.\r\nOrdner behalten: " + dir);
        }

        if (snapshotsNachher <= snapshotsVorher) {
            Assert.Fail("Die Komplettierung hat keinen neuen Snapshot geschrieben — Reorganize: "
                + (reorganizeFehler is { Length: > 0 } ? reorganizeFehler : "ohne Fehlermeldung abgebrochen")
                + "\r\nOrdner behalten: " + dir);
        }

        if (undoBloeckeImNeuenSnapshot < historieVorKomplettierung) {
            Assert.Fail("Der Komplett-Snapshot verwirft die Änderungs-Historie: " + undoBloeckeImNeuenSnapshot + " Undo-Blöcke statt mindestens " + historieVorKomplettierung + "\r\nOrdner behalten: " + dir);
        }
    }

    /// <summary>
    /// Kopie über Table.Create mit Quelle: Der Erstanlage-Snapshot der Kopie muss die
    /// Änderungs-Historie der Quelle enthalten, sonst entsteht ein praktisch leerer Kopf.
    /// </summary>
    [TestMethod]
    public void Kopie_Erhaelt_UndoHistorie() {
        var dir = TestDirs.NewLayoutFolder("NeustartKomplettierung");
        var quelldatei = Path.Combine(dir, "quelle.btb");
        var kopiedatei = Path.Combine(dir, "kopie.btb");

        // Quelle anlegen, befüllen, speichern — die Historie entsteht.
        var opr = Table.Create(quelldatei, null);

        if (opr.IsFailed) { Assert.Fail("Anlegen fehlgeschlagen: " + opr.FailedReason + "\r\nOrdner behalten: " + dir); }

        List<string> problems = [];
        var quelle = TableAccess.LoadExisting(quelldatei, problems);

        if (quelle is null) { Assert.Fail(FailText(dir, "Laden der Quelle", problems)); }

        var error = TableFactory.Fill(quelle, 6, true);

        if (error is { Length: > 0 }) {
            quelle.Dispose();
            Assert.Fail("Befüllen: " + error + "\r\nOrdner behalten: " + dir);
        }

        error = TableAccess.SaveAndWait(quelle);

        if (error is { Length: > 0 }) {
            quelle.Dispose();
            Assert.Fail("Speichern der Quelle: " + error + "\r\nOrdner behalten: " + dir);
        }

        var historieDerQuelle = CountUndoEntries(quelle.Undos);

        // Kopie mit Quellen-Übernahme: die Historie muss in den Erstanlage-Snapshot wandern.
        var oprK = Table.Create(kopiedatei, quelle);

        quelle.Dispose();

        if (oprK.IsFailed) { Assert.Fail("Kopie fehlgeschlagen: " + oprK.FailedReason + "\r\nOrdner behalten: " + dir); }

        var undoBloeckeImKopfSnapshot = UndoHistoryCountOfNewestSnapshot(dir, kopiedatei);

        if (!TestDirs.KeepRequested()) { TestDirs.TryDeleteFolder(dir); }

        if (historieDerQuelle <= 0) {
            Assert.Fail("Die Quelle hat keine Änderungs-Historie aufgebaut — Test kann den Übernahme-Pfad nicht prüfen.\r\nOrdner behalten: " + dir);
        }

        if (undoBloeckeImKopfSnapshot < historieDerQuelle) {
            Assert.Fail("Der Erstanlage-Snapshot der Kopie verwirft die Änderungs-Historie: " + undoBloeckeImKopfSnapshot + " Undo-Blöcke statt mindestens " + historieDerQuelle + "\r\nOrdner behalten: " + dir);
        }
    }

    #endregion

    #region Helpers

    /// <summary>
    /// Zählt die Einträge der Änderungs-Historie; je Eintrag trägt genau ein Satz die Basis-Tiefe 0.
    /// </summary>
    private static int CountUndoEntries(IReadOnlyList<FragmentRecord> undos) {
        var count = 0;

        foreach (var record in undos) {
            if (record.Depth == 0) { count++; }
        }

        return count;
    }

    /// <summary>
    /// Zählt die Kopf-Snapshots des Arbeitsverzeichnisses.
    /// </summary>
    private static int SnapshotAnzahl(string dir, string mainFile) {
        var folder = Path.Combine(dir, Path.GetFileNameWithoutExtension(mainFile), "_Head");

        return Directory.Exists(folder) ? Directory.GetFiles(folder, "*.snp", SearchOption.TopDirectoryOnly).Length : 0;
    }

    /// <summary>
    /// Entpackt den neuesten Kopf-Snapshot des Arbeitsverzeichnisses und zählt dessen
    /// Undo-History-Steuer-Sätze; -1 bei fehlendem oder unlesbarem Snapshot.
    /// </summary>
    private static int UndoHistoryCountOfNewestSnapshot(string dir, string mainFile) {
        var folder = Path.Combine(dir, Path.GetFileNameWithoutExtension(mainFile), "_Head");

        if (!Directory.Exists(folder)) { return -1; }

        var snapshot = Directory.GetFiles(folder, "*.snp", SearchOption.TopDirectoryOnly)
            .OrderByDescending(f => f)
            .FirstOrDefault();

        if (snapshot is null) { return -1; }

        if (IO.ReadAllBytes(snapshot, 5).Value is not byte[] { Length: > 0 } rawBytes) { return -1; }

        var content = rawBytes.IsZipped() ? rawBytes.UnzipIt() : rawBytes;

        if (content is not { Length: > 0 }) { return -1; }

        var count = 0;
        using var ms = new MemoryStream(content);

        while (FragmentRecord.TryReadNext(ms, null) is { } record) {
            if (record.TagType == FragmentTagType.UndoHistory) { count++; }
        }

        return count;
    }

    /// <summary>
    /// Baut den Meldungstext mit Problem-Liste und behaltenem Ordner.
    /// </summary>
    private static string FailText(string dir, string phase, List<string> problems) => phase + " fehlgeschlagen:\r\n  - " + string.Join("\r\n  - ", problems) + "\r\nOrdner behalten: " + dir;

    #endregion
}
