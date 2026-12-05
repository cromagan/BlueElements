// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.Globalization;
using System.IO;

namespace BlueTable.Tests;

/// <summary>
/// Regression zum Zurückkopieren eines älteren Snapshots: Wird der erste Snapshot unter
/// neuerem Datum ins Arbeitsverzeichnis gelegt, muss das Laden genau diesen Stand als
/// Basis nehmen und alle danach geschriebenen Fragment-Journale einbuchen — keine der
/// Änderungen darf verloren gehen, auch nicht die vor der letzten Komplettierung.
/// </summary>
[TestClass]
public class SnapshotRueckkopierungTests {

    #region Methods

    /// <summary>
    /// Anlegen und befüllen, Zelländerung, Komplettierung, zweite Zelländerung; danach
    /// den ersten Snapshot unter neuerem Datum zurückkopieren und neu laden. Gefordert:
    /// Die Kopie ist die Ladegrundlage, und alle Journale (Aufbau, erste und zweite
    /// Änderung) sind eingebucht.
    /// </summary>
    [TestMethod]
    public void Rueckkopierter_Erster_Snapshot_Laedt_Und_Bucht_Fragmente_Ein() {
        var dir = TestDirs.NewLayoutFolder("SnapshotRueckkopierung");
        var mainFile = Path.Combine(dir, "sr.btb");

        // Sitzung 1: Anlegen, befüllen, speichern.
        var opr = Table.Create(mainFile, null);

        if (opr.IsFailed) { Assert.Fail("Anlegen fehlgeschlagen: " + opr.FailedReason + "\r\nOrdner behalten: " + dir); }

        List<string> problems = [];
        var tbl = TableAccess.LoadExisting(mainFile, problems);

        if (tbl is null) { Assert.Fail(FailText(dir, "Laden nach dem Anlegen", problems)); }

        var error = TableFactory.Fill(tbl, 6, false);

        if (error is { Length: > 0 }) { FailMitDispose(dir, tbl, "Befüllen", error); }

        error = TableAccess.SaveAndWait(tbl);

        if (error is { Length: > 0 }) { FailMitDispose(dir, tbl, "Speichern des Aufbaus", error); }

        // Änderung 1 vor der Komplettierung: landet im Journal und im späteren Komplettstand.
        error = MengeSetzen(tbl, "wert2", "1111");

        if (error is { Length: > 0 }) { FailMitDispose(dir, tbl, "Änderung 1", error); }

        error = TableAccess.SaveAndWait(tbl);

        if (error is { Length: > 0 }) { FailMitDispose(dir, tbl, "Speichern der Änderung 1", error); }

        // Komplettierung: zweiter Snapshot; die Journale bleiben als Nachbuch-Quelle liegen.
        tbl.ReorganizeChunks();
        tbl.WaitDiskOperationFinished();

        if (tbl.Saveable?.FrozenReason is { Length: > 0 } freeze) { FailMitDispose(dir, tbl, "Komplettierung", freeze); }

        // Änderung 2 nach der Komplettierung: liegt nur im jüngsten Journal.
        error = MengeSetzen(tbl, "wert3", "2222");

        if (error is { Length: > 0 }) { FailMitDispose(dir, tbl, "Änderung 2", error); }

        error = TableAccess.SaveAndWait(tbl);
        tbl.Dispose();

        if (error is { Length: > 0 }) { Assert.Fail("Speichern der Änderung 2: " + error + "\r\nOrdner behalten: " + dir); }

        // Ersten (ältesten) Snapshot unter neuerem Datum zurückkopieren: Die Kopie
        // überholt den Komplettstand und wird damit die Ladegrundlage. Ihr Datum bleibt
        // innerhalb der Journal-Toleranz, damit die Einträge nicht als 'im Stand
        // enthalten' übersprungen werden.
        var folder = Path.Combine(dir, "sr");
        var ersterSnapshot = Directory.GetFiles(folder, "*.snp", SearchOption.TopDirectoryOnly).OrderBy(f => f).FirstOrDefault();

        if (ersterSnapshot is null) { Assert.Fail("Kein Snapshot im Arbeitsverzeichnis vorhanden.\r\nOrdner behalten: " + dir); }

        var kopieDatum = DateTime.UtcNow.AddSeconds(15);
        var kopieName = kopieDatum.ToString("yyyy-MM-dd-HH-mm-ss-fff", CultureInfo.InvariantCulture) + "_rueckkopie.snp";
        File.Copy(ersterSnapshot, Path.Combine(folder, kopieName));

        // Sitzung 2 (Neustart): Die Kopie muss als Basis dienen, alle Journale müssen eingebucht werden.
        problems.Clear();
        tbl = TableAccess.LoadExisting(mainFile, problems);

        if (tbl is null) { Assert.Fail(FailText(dir, "Neustart: Laden", problems)); }

        var basisDatum = tbl.LastSaveMainFileUtcDate;
        var fehlerNachLaden = InhaltePruefen(tbl);

        tbl.Dispose();

        if (!TestDirs.KeepRequested()) { TestDirs.TryDeleteFolder(dir); }

        if (Math.Abs((basisDatum - kopieDatum).TotalSeconds) > 2) {
            Assert.Fail("Der zurückkopierte erste Snapshot ist nicht die Ladegrundlage: Basis-Datum " + basisDatum.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture) + ", erwartet " + kopieDatum.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture) + "\r\nOrdner behalten: " + dir);
        }

        if (fehlerNachLaden is { Length: > 0 }) {
            Assert.Fail("Die Fragment-Journale wurden nicht vollständig eingebucht:\r\n" + fehlerNachLaden + "\r\nOrdner behalten: " + dir);
        }
    }

    #endregion

    #region Helpers

    /// <summary>
    /// Setzt den Menge-Wert einer Zeile über die Namens-Spalte; liefert leer bei Erfolg.
    /// </summary>
    private static string MengeSetzen(Table tbl, string rowName, string value) {
        var c1 = tbl.Column["name"];
        var c2 = tbl.Column["menge"];

        if (c1 is not { IsDisposed: false } nameSpalte || c2 is not { IsDisposed: false } mengeSpalte) { return "Spalten 'name' oder 'menge' fehlen."; }

        var row = TableFactory.FindRow(tbl, nameSpalte, rowName, null);

        if (row is not { IsDisposed: false } ziel) { return "Zeile nicht gefunden: " + rowName; }

        var e = ziel.CellSet(mengeSpalte, value, "bluetable.tests Rückkopie");

        if (e is { Length: > 0 }) { return e; }

        RowCollection.InvalidatedRowsManager.DoAllInvalidatedRows(null, true, null);
        return string.Empty;
    }

    /// <summary>
    /// Prüft Aufbau und beide Änderungen nach dem Neustart; liefert eine Sammel-Fehlermeldung oder leer.
    /// </summary>
    private static string InhaltePruefen(Table tbl) {
        List<string> problems = [];

        var c1 = tbl.Column["name"];
        var c2 = tbl.Column["menge"];

        if (c1 is not { IsDisposed: false } nameSpalte || c2 is not { IsDisposed: false } mengeSpalte) { return "Spalten 'name' oder 'menge' fehlen nach dem Neustart."; }

        // Der Aufbau muss aus den Journalen nachgebucht sein; die beiden Änderungen
        // stammen aus dem Journal vor bzw. nach der Komplettierung.
        for (var i = 1; i <= 6; i++) {
            var rowName = "wert" + i.ToString1();
            var row = TableFactory.FindRow(tbl, nameSpalte, rowName, null);

            if (row is not { IsDisposed: false } ziel) {
                problems.Add("Zeile fehlt: " + rowName);
                continue;
            }

            var erwartet = (i * 10).ToString1();

            switch (rowName) {
                case "wert2": erwartet = "1111"; break;
                case "wert3": erwartet = "2222"; break;
            }

            TableFactory.CompareCell(ziel, mengeSpalte, erwartet, "menge", rowName, problems);
        }

        return problems.Count == 0 ? string.Empty : "  - " + string.Join("\r\n  - ", problems);
    }

    /// <summary>
    /// Gibt die Tabelle frei und bricht den Test mit Phase, Fehlertext und behaltenem Ordner ab.
    /// </summary>
    private static void FailMitDispose(string dir, Table tbl, string phase, string error) {
        tbl.Dispose();
        Assert.Fail(phase + ": " + error + "\r\nOrdner behalten: " + dir);
    }

    /// <summary>
    /// Baut den Meldungstext mit Problem-Liste und behaltenem Ordner.
    /// </summary>
    private static string FailText(string dir, string phase, List<string> problems) => phase + " fehlgeschlagen:\r\n  - " + string.Join("\r\n  - ", problems) + "\r\nOrdner behalten: " + dir;

    #endregion
}
