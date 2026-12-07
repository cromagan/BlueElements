// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.IO;
using System.Threading;

namespace BlueTable.Tests;

/// <summary>
/// Datensicherheit beim Laden mehrerer Quellen: Eine Chunk-Datei mit Altstand
/// (Zeilen-Datum älter als der konsolidierte Kopf-Stand) darf den frischeren
/// Stand nicht überschreiben — sonst belebt der Reload überholte Werte.
/// </summary>
[TestClass]
public class ChunkAltstandTests {

    #region Methods

    /// <summary>
    /// Sitzung A speichert den Wert X; Sitzung B ändert auf Y (frischerer Zeilen-Stempel).
    /// Danach hält der `_`-Chunk-Ordner nur noch den X-Altstand unter neuestem Datei-Namen.
    /// Sitzung C muss Y laden — der Altstand darf nicht siegen.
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

            // Manipulation — der träge Chunk-Schreiber: Der Speicherstand der Sitzung B
            // erreichte die Platte nie; der `_`-Ordner hält nur den Altstand von A unter
            // seinem echten (älteren) Datei-Namen. Genau dieser Fall belebte im Stresslauf
            // überholte Zellwerte beim Reload.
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

            var geladen = ZeileMitNotiz(tbl, notizC, "X") is { IsDisposed: false }
                ? "X"
                : ZeileMitNotiz(tbl, notizC, "Y") is { IsDisposed: false } ? "Y" : string.Empty;

            tbl.Dispose();

            if (!string.Equals(geladen, "Y", StringComparison.Ordinal)) {
                Assert.Fail("Der geladene Stand ist '" + (geladen is { Length: > 0 } ? geladen : "LEER") + "' statt 'Y'" + (geladen is { Length: > 0 } ? " — der Chunk-Altstand hat den frischeren Kopf-Stand überschrieben." : string.Empty) + "\r\nOrdner behalten: " + dir);
            }
        } finally {
            if (!TestDirs.KeepRequested()) { TestDirs.TryDeleteFolder(dir); }
        }
    }

    #endregion

    #region Helpers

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
        if (!Directory.Exists(chunkOrdner)) { return null; }

        return Directory.GetFiles(chunkOrdner, "*.chk").OrderByDescending(f => f).FirstOrDefault();
    }

    /// <summary>
    /// Baut den Meldungstext mit Problem-Liste und behaltenem Ordner.
    /// </summary>
    private static string FailText(string dir, string phase, List<string> problems) => phase + " fehlgeschlagen:\r\n  - " + string.Join("\r\n  - ", problems) + "\r\nOrdner behalten: " + dir;

    #endregion
}
