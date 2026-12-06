// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.IO;
using BlueTable.ColumnFormats;

namespace BlueTable.Tests;

/// <summary>
/// Chunk-Tabelle: Chunks erzeugen und einige Änderungen machen, die Undo-Historie
/// merken, die Tabelle verwerfen, neu laden samt aller Chunks und prüfen, ob die
/// Undo-Historie eintrags- und satzweise identisch wiederhergestellt wurde.
/// </summary>
[TestClass]
public class ChunkUndosNachNeuladenTests {

    #region Methods

    /// <summary>
    /// Anlegen mit Chunk-Spalte, speichern (die Chunks entstehen), Änderungen machen,
    /// Historie merken, verwerfen, neu laden, alle Chunks laden, Historie satzweise gleichen.
    /// </summary>
    [TestMethod]
    public void Chunk_Undos_Werden_Nach_Verwerfen_Und_Neuladen_Exakt_Wiederhergestellt() {
        var dir = TestDirs.NewLayoutFolder("ChunkUndoNachladen");
        var mainFile = Path.Combine(dir, "cu.btb");
        List<string> problems = [];
        string[] chunkWerte = ["cb0", "cb1", "cb2"];

        // Chunk-Tabelle anlegen und befüllen: Die Zeilen verteilen sich auf die Chunk-Werte.
        var opr = Table.Create(mainFile, null);

        if (opr.IsFailed) {
            Assert.Fail("Anlegen fehlgeschlagen: " + opr.FailedReason + "\r\nOrdner behalten: " + dir);
            return;
        }

        var tbl = TableAccess.LoadExisting(mainFile, problems);

        if (tbl is null) {
            Assert.Fail(FailText(dir, "Laden nach dem Anlegen", problems));
            return;
        }

        var error = TableFactory.Fill(tbl, 6, true);

        if (error is { Length: > 0 }) {
            tbl.Dispose();
            Assert.Fail("Befüllen: " + error + "\r\nOrdner behalten: " + dir);
            return;
        }

        // Erste Speicherung: Die Chunk-Dateien je Chunk-Wert entstehen.
        error = TableAccess.SaveAndWait(tbl);

        if (error is { Length: > 0 }) {
            tbl.Dispose();
            Assert.Fail("Erste Speicherung: " + error + "\r\nOrdner behalten: " + dir);
            return;
        }

        foreach (var chunkWert in chunkWerte) {
            var chunkOrdner = Path.Combine(dir, Path.GetFileNameWithoutExtension(mainFile), chunkWert);

            if (!Directory.Exists(chunkOrdner)) { problems.Add("Chunk-Ordner fehlt nach der ersten Speicherung: " + chunkOrdner); }
        }

        // Einige Änderungen: zwei Zell-Änderungen in verschiedenen Chunks und eine neue Zeile.
        error = VeraenderungenMachen(tbl);

        if (error is { Length: > 0 }) {
            tbl.Dispose();
            Assert.Fail("Änderungen: " + error + "\r\nOrdner behalten: " + dir);
            return;
        }

        error = TableAccess.SaveAndWait(tbl);

        if (error is { Length: > 0 }) {
            tbl.Dispose();
            Assert.Fail("Zweite Speicherung: " + error + "\r\nOrdner behalten: " + dir);
            return;
        }

        // Die Undos merken: je Eintrag ein Fingerabdruck über alle seine Sätze.
        var merken = UndoFingerprints(tbl.Undos);
        tbl.Dispose();

        if (merken.Count == 0) {
            Assert.Fail("Die Tabelle hat keine Undo-Historie aufgebaut — die Wiederherstellung kann nicht geprüft werden.\r\nOrdner behalten: " + dir);
            return;
        }

        // Verwerfen war das Dispose; jetzt neu laden und alle Chunks laden.
        var neu = TableAccess.LoadExisting(mainFile, problems);

        if (neu is null) {
            Assert.Fail(FailText(dir, "Neu laden", problems));
            return;
        }

        if (!neu.LoadTableRows(false, -1)) { problems.Add("LoadTableRows meldete einen Fehler beim Laden aller Chunks."); }

        neu.WaitDiskOperationFinished();

        foreach (var chunkWert in chunkWerte) {
            if (!neu.ChunkIsLoaded(chunkWert)) { problems.Add("Chunk '" + chunkWert + "' ist nach dem Laden aller Chunks nicht geladen."); }
        }

        // Prüfen: Die Undo-Historie muss eintrags- und satzweise identisch sein.
        var geladen = UndoFingerprints(neu.Undos);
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
            Assert.Fail(FailText(dir, "Undo-Historie nach dem Neuladen", problems));
        }
    }

    #endregion

    #region Helpers

    /// <summary>
    /// Macht einige Änderungen an der Chunk-Tabelle: zwei Zell-Änderungen in verschiedenen
    /// Chunks und eine neue Zeile. Liefert leer bei Erfolg, sonst den Fehlertext.
    /// </summary>
    private static string VeraenderungenMachen(Table tbl) {
        if (tbl.Column["name"] is not { IsDisposed: false } name) { return "Spalte 'name' nicht gefunden."; }
        if (tbl.Column["menge"] is not { IsDisposed: false } menge) { return "Spalte 'menge' nicht gefunden."; }
        if (tbl.Column["notiz"] is not { IsDisposed: false } notiz) { return "Spalte 'notiz' nicht gefunden."; }
        if (tbl.Column["chunk"] is not { IsDisposed: false } chunk) { return "Chunk-Spalte nicht gefunden."; }

        var grund = "bluetable.tests undo-nachladen";

        var zeile1 = TableFactory.FindRow(tbl, name, "wert1", TableFactory.ChunkValue(1));

        if (zeile1 is null) { return "Zeile 'wert1' nicht gefunden."; }

        var e1 = zeile1.CellSet(menge, "777", grund);

        if (e1 is { Length: > 0 }) { return "menge, Zeile 'wert1': " + e1; }

        var zeile2 = TableFactory.FindRow(tbl, name, "wert2", TableFactory.ChunkValue(2));

        if (zeile2 is null) { return "Zeile 'wert2' nicht gefunden."; }

        var e2 = zeile2.CellSet(notiz, "Geändert ÄÖÜ ✓ \"Zitat\"", grund);

        if (e2 is { Length: > 0 }) { return "notiz, Zeile 'wert2': " + e2; }

        List<FilterItem> filters =
        [
            new(name, FilterType.Istgleich, name.AutoCorrect("wert_extra", true)),
            new(chunk, FilterType.Istgleich, TableFactory.ChunkValue(3))
        ];

        var opr = tbl.Row.Add([.. filters], grund);

        if (opr.IsFailed || opr.Value is not RowItem neueZeile) { return "Neue Zeile: " + opr.FailedReason; }

        var e3 = neueZeile.CellSet(menge, "42", grund);

        if (e3 is { Length: > 0 }) { return "menge, neue Zeile: " + e3; }

        RowCollection.InvalidatedRowsManager.DoAllInvalidatedRows(null, true, null);
        return string.Empty;
    }

    /// <summary>
    /// Baut je Undo-Eintrag (der Satz mit Tiefe 0 beginnt einen Eintrag) einen Fingerabdruck
    /// über Tiefe, Empfänger-Typ, Content-Typ, Content und Meta-Stempel (Benutzer, Zeit, Kommentar).
    /// </summary>
    internal static List<string> UndoFingerprints(IReadOnlyList<FragmentRecord> undos) {
        List<string> eintraege = [];
        var sb = new StringBuilder();

        foreach (var record in undos) {
            if (record.Depth == 0 && sb.Length > 0) {
                eintraege.Add(sb.ToString());
                sb.Clear();
            }

            _ = sb.Append(record.Depth).Append(':')
                  .Append(record.ValueId).Append(':')
                  .Append((int)record.DataType).Append(':')
                  .Append(Convert.ToBase64String(record.ByteContent)).Append(':')
                  .Append(record.User).Append(':')
                  .Append(record.DateTimeUtc.Ticks).Append(':')
                  .Append(record.Comment).Append('#')
                  .Append(record.HasMeta).Append('|');
        }

        if (sb.Length > 0) { eintraege.Add(sb.ToString()); }

        return eintraege;
    }

    /// <summary>
    /// Baut den Meldungstext mit Problem-Liste und behaltenem Ordner.
    /// </summary>
    internal static string FailText(string dir, string phase, List<string> problems) => phase + " fehlgeschlagen:\r\n  - " + string.Join("\r\n  - ", problems) + "\r\nOrdner behalten: " + dir;

    #endregion
}
