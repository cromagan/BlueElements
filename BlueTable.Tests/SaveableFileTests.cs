// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.IO;

namespace BlueTable.Tests;

/// <summary>
/// Prüft die Datei-Verwaltung SaveableFile: Kopf-Datei-Gültigkeit (HasValidHead/WriteHeadFile),
/// SaveRequired-Zyklus über MarkChanged und Save, Undo-Buchung samt Dubletten-Erkennung,
/// Fragment-Roundtrip mit Chunk-Ids und das Abweisungs-Verhalten nach dem Dispose.
/// </summary>
[TestClass]
public class SaveableFileTests {

    #region Methods

    /// <summary>
    /// Fehlende und unplausible Kopf-Inhalte werden abgelehnt; nach WriteHeadFile ist die
    /// Datei gültig und AllowLoad reserviert einen Dateinamen genau einmal.
    /// </summary>
    [TestMethod]
    public void Kopf_Gueltigkeit_Wird_Richtig_Bewertet() {
        var dir = TestDirs.NewLayoutFolder("SaveableFile");
        var mainFile = Path.Combine(dir, "sfhead" + TestSetup.RunId + ".btb");
        List<string> problems = [];

        var sf = new SaveableFile(mainFile);

        if (SaveableFile.HasValidHead(mainFile)) { problems.Add("Fehlende Kopf-Datei wird als gültig bewertet."); }

        byte[] muell = [0x13, 0x37, 0x00, 0x42];
        if (SaveableFile.HasValidHead(muell)) { problems.Add("Müll-Bytes werden als gültiger Kopf bewertet."); }

        byte[] leereBytes = [];
        if (SaveableFile.HasValidHead(leereBytes)) { problems.Add("Leere Bytes werden als gültiger Kopf bewertet."); }

        if (SaveableFile.HasValidHead(KopfDateiMitVersion("9.99"))) { problems.Add("Fremde Format-Version wird als gültig bewertet."); }

        if (SaveableFile.HasValidHead(KopfDateiOhneVersion())) { problems.Add("Kopf ohne Format-Stempel wird als gültig bewertet."); }

        if (SaveableFile.HasValidHead(DatenSatzBytes())) { problems.Add("Ein Daten-Satz wird als gültiger Kopf bewertet."); }

        sf.WriteHeadFile();

        if (!IO.FileExists(mainFile)) { problems.Add("WriteHeadFile hat keine Kopf-Datei angelegt."); }

        if (!SaveableFile.HasValidHead(mainFile)) { problems.Add("Kopf-Datei nach WriteHeadFile wird als ungültig bewertet."); }

        var gelesen = IO.ReadAllBytes(mainFile, 5);

        if (gelesen.IsFailed) {
            problems.Add("Kopf-Datei nach WriteHeadFile nicht lesbar: " + gelesen.FailedReason);
        } else if (gelesen.Value is not byte[] bytes) {
            problems.Add("Kopf-Datei nach WriteHeadFile liefert keine Bytes.");
        } else if (!SaveableFile.HasValidHead(bytes)) {
            problems.Add("Kopf-Bytes nach WriteHeadFile werden als ungültig bewertet.");
        }

        sf.WriteHeadFile();

        if (!SaveableFile.HasValidHead(mainFile)) { problems.Add("Kopf-Datei nach erneutem WriteHeadFile wird als ungültig bewertet."); }

        var sperreDatei = Path.Combine(dir, "sperre" + TestSetup.RunId + ".btb");

        if (!sf.AllowLoad(sperreDatei)) { problems.Add("Erste AllowLoad-Anfrage wurde abgelehnt."); }

        if (sf.AllowLoad(sperreDatei)) { problems.Add("Zweite AllowLoad-Anfrage auf dieselbe Datei wurde nicht abgelehnt."); }

        sf.Dispose();

        Abschluss(dir, problems);
    }

    /// <summary>
    /// MarkChanged setzt SaveRequired; Save mit anschließendem Warten räumt den Bedarf ab.
    /// </summary>
    [TestMethod]
    public void SaveRequired_Zyklus_Ueber_MarkChanged_Und_Save() {
        var dir = TestDirs.NewLayoutFolder("SaveableFile");
        var mainFile = Path.Combine(dir, "rtsreq" + TestSetup.RunId + ".btb");
        List<string> problems = [];

        var opr = Table.Create(mainFile, null);

        if (opr.IsFailed) {
            Assert.Fail("Anlegen fehlgeschlagen: " + opr.FailedReason + "\r\nOrdner behalten: " + dir);
            return;
        }

        var tbl = TableAccess.LoadExisting(mainFile, problems);

        if (tbl is null) { Fail(dir, problems, "Tabelle nach dem Anlegen nicht benutzbar"); return; }

        var error = TableAccess.SaveAndWait(tbl);

        if (error is { Length: > 0 }) {
            tbl.Dispose();
            Fail(dir, problems, "Erstes Speichern: " + error);
            return;
        }

        tbl.MarkChanged();

        if (!tbl.SaveRequired) {
            tbl.Dispose();
            Fail(dir, problems, "MarkChanged setzt SaveRequired nicht.");
            return;
        }

        error = TableAccess.SaveAndWait(tbl);

        if (error is { Length: > 0 }) {
            tbl.Dispose();
            Fail(dir, problems, "Zweites Speichern: " + error);
            return;
        }

        if (tbl.SaveRequired) { problems.Add("SaveRequired bleibt nach dem abgeschlossenen Speichern aktiv."); }

        tbl.Dispose();

        Abschluss(dir, problems);
    }

    /// <summary>
    /// Sofortiges Nachladen direkt nach dem Speichern darf nicht an der Frische-Prüfung
    /// scheitern: Journale des eigenen Benutzer-/Rechner-Präfix zählen als eigene Dateien.
    /// </summary>
    [TestMethod]
    public void Sofortiges_Nachladen_Nach_Speichern_Blockiert_Nicht() {
        var dir = TestDirs.NewLayoutFolder("SaveableFile");
        var mainFile = Path.Combine(dir, "sfreload" + TestSetup.RunId + ".btb");
        List<string> problems = [];

        var opr = Table.Create(mainFile, null);

        if (opr.IsFailed) {
            Assert.Fail("Anlegen fehlgeschlagen: " + opr.FailedReason + "\r\nOrdner behalten: " + dir);
            return;
        }

        var tbl = TableAccess.LoadExisting(mainFile, problems);

        if (tbl is null) { Fail(dir, problems, "Tabelle nach dem Anlegen nicht benutzbar"); return; }

        var error = TableAccess.SaveAndWait(tbl);
        tbl.Dispose();

        if (error is { Length: > 0 }) { Fail(dir, problems, "Speichern: " + error); return; }

        var tbl2 = TableAccess.LoadExisting(mainFile, problems);

        if (tbl2 is null) { Fail(dir, problems, "Sofortiges Nachladen nach dem Speichern fehlgeschlagen"); return; }

        tbl2.Dispose();

        Abschluss(dir, problems);
    }

    /// <summary>
    /// LogUndoEntry bucht einen Eintrag samt Kommentar in die Historie, verwirft die Dublette
    /// desselben Eintrags; ClearUndos leert und AdoptUndos stellt wieder her.
    /// </summary>
    [TestMethod]
    public void Undo_Historie_Buchung_Dedup_Leeren_Und_Adoptieren() {
        var dir = TestDirs.NewLayoutFolder("SaveableFile");
        var basisName = "sfundo" + TestSetup.RunId;
        var mainFile = Path.Combine(dir, basisName + ".btb");
        List<string> problems = [];

        var sf = new SaveableFile(mainFile);
        var tbl = new Table(basisName, sf);

        sf.WriteHeadFile();
        var opr = sf.Save();
        sf.WaitDiskOperationFinished();

        if (opr.IsFailed) { tbl.Dispose(); Fail(dir, problems, "Erstanlage fehlgeschlagen: " + opr.FailedReason); return; }

        if (sf.ReadOnly) { tbl.Dispose(); Fail(dir, problems, "Verwaltung nach der Erstanlage schreibgeschützt"); return; }

        if (sf.InitialSavePending) { tbl.Dispose(); Fail(dir, problems, "Erstanlage nicht abgeschlossen: InitialSavePending bleibt aktiv"); return; }

        var arbeitsOrdner = Path.Combine(dir, basisName);

        var headOrdner = Path.Combine(arbeitsOrdner, "_Head");

        if (IO.GetFiles(headOrdner, "*.snp", SearchOption.TopDirectoryOnly).Length == 0) { problems.Add("Erstanlage hat keinen Snapshot (.snp) geschrieben."); }

        var satz = FragmentRecord.Create(5, FragmentDataType.String, Encoding.UTF8.GetBytes("Undo-Testwert"), Generic.UserName, DateTime.UtcNow, "Journal-Kommentar");
        List<FragmentRecord> eintrag = [satz];

        var buchungen = 0;

        for (var versuch = 0; versuch < 10 && buchungen == 0; versuch++) {
            sf.WaitDiskOperationFinished();
            sf.LogUndoEntry(eintrag);
            buchungen = sf.Undos.Count;
        }

        if (buchungen == 0) { tbl.Dispose(); Fail(dir, problems, "LogUndoEntry hat den Eintrag nicht in die Historie gebucht."); return; }

        if (sf.Undos[buchungen - 1].Comment != "Journal-Kommentar") { problems.Add("Der gebuchte Eintrag trägt nicht den erwarteten Kommentar."); }

        sf.LogUndoEntry(eintrag);

        if (sf.Undos.Count != buchungen) { problems.Add("Der zweite LogUndoEntry mit demselben Eintrag hat eine Dublette erzeugt."); }

        sf.ClearUndos();

        if (sf.Undos.Count != 0) { problems.Add("ClearUndos hat die Historie nicht geleert."); }

        sf.AdoptUndos(eintrag);

        if (sf.Undos.Count != buchungen) {
            problems.Add("AdoptUndos hat die Historie nicht wiederhergestellt (" + sf.Undos.Count + " statt " + buchungen + ").");
        } else if (sf.Undos[^1].Comment != "Journal-Kommentar") {
            problems.Add("Der adoptierte Eintrag trägt nicht den erwarteten Kommentar.");
        }

        tbl.Dispose();

        Abschluss(dir, problems);
    }

    /// <summary>
    /// Nach dem Speichern existieren Journal- und Snapshot-Dateien samt Chunk-Ordnern,
    /// die Kopf-Datei bleibt gültig und KnownChunkIds liefert die drei verteilten Chunks
    /// auch nach dem Nachladen.
    /// </summary>
    [TestMethod]
    public void Save_Roundtrip_Fragmente_Und_Chunk_Ids() {
        var dir = TestDirs.NewLayoutFolder("SaveableFile");
        var basisName = "sfrtrip" + TestSetup.RunId;
        var mainFile = Path.Combine(dir, basisName + ".btb");
        List<string> problems = [];
        List<string> erwartet = ["cb0", "cb1", "cb2"];

        var opr = Table.Create(mainFile, null);

        if (opr.IsFailed) {
            Assert.Fail("Anlegen fehlgeschlagen: " + opr.FailedReason + "\r\nOrdner behalten: " + dir);
            return;
        }

        var tbl = TableAccess.LoadExisting(mainFile, problems);

        if (tbl is null) { Fail(dir, problems, "Tabelle nach dem Anlegen nicht benutzbar"); return; }

        var fuellFehler = TableFactory.Fill(tbl, 6, true);

        if (fuellFehler is { Length: > 0 }) {
            tbl.Dispose();
            Fail(dir, problems, "Befüllen: " + fuellFehler);
            return;
        }

        var error = TableAccess.SaveAndWait(tbl);

        if (error is { Length: > 0 }) {
            tbl.Dispose();
            Fail(dir, problems, "Speichern: " + error);
            return;
        }

        var arbeitsOrdner = Path.Combine(dir, basisName);

        if (!IO.DirectoryExists(arbeitsOrdner)) {
            problems.Add("Arbeitsordner wurde nicht angelegt: " + arbeitsOrdner);
        } else {
            var headOrdner = Path.Combine(arbeitsOrdner, "_Head");

            if (IO.GetFiles(headOrdner, "*.frg", SearchOption.TopDirectoryOnly).Length == 0) { problems.Add("Keine Journal-Datei (*.frg) nach dem Speichern."); }

            if (IO.GetFiles(headOrdner, "*.snp", SearchOption.TopDirectoryOnly).Length == 0) { problems.Add("Kein Snapshot (*.snp) nach dem Speichern."); }

            var alleDateien = IO.GetFiles(arbeitsOrdner, "*", SearchOption.AllDirectories);

            foreach (var id in erwartet) {
                var gefunden = false;

                foreach (var datei in alleDateien) {
                    if (datei.Contains("\\" + id + "\\", StringComparison.OrdinalIgnoreCase)) { gefunden = true; break; }
                }

                if (!gefunden) { problems.Add("Chunk-Dateien im Ordner '" + id + "' fehlen."); }
            }
        }

        CollectionAssert.AreEquivalent(erwartet, tbl.KnownChunkIds());

        if (!SaveableFile.HasValidHead(mainFile)) { problems.Add("Kopf-Datei nach dem Speichern wird als ungültig bewertet."); }

        tbl.Dispose();

        var tbl2 = TableAccess.LoadExisting(mainFile, problems);

        if (tbl2 is null) { Fail(dir, problems, "Tabelle nach dem Nachladen nicht benutzbar"); return; }

        CollectionAssert.AreEquivalent(erwartet, tbl2.KnownChunkIds());

        tbl2.Dispose();

        Abschluss(dir, problems);
    }

    /// <summary>
    /// Nach dem Dispose ist IsDisposed gesetzt, ein zweites Dispose bleibt ohne Ausnahme,
    /// SetPassword wird abgewiesen und Save räumt den Speicher-Bedarf nicht ab, ohne Dateien anzulegen.
    /// </summary>
    [TestMethod]
    public void Dispose_Nach_Freigabe_Lehnt_Weiternutzung_Ab() {
        var dir = TestDirs.NewLayoutFolder("SaveableFile");
        var mainFile = Path.Combine(dir, "sfdispose" + TestSetup.RunId + ".btb");
        List<string> problems = [];

        var sf = new SaveableFile(mainFile);
        sf.MarkChanged();

        if (!sf.SaveRequired) { problems.Add("MarkChanged setzt SaveRequired nicht."); }

        sf.Dispose();

        if (!sf.IsDisposed) { problems.Add("IsDisposed ist nach Dispose nicht gesetzt."); }

        sf.Dispose(); // zweiter Dispose: muss idempotent und ohne Ausnahme sein

        sf.SetPassword("geheim", "Passwort-Nach-Dem-Dispose");

        if (sf.Password is { Length: > 0 }) { problems.Add("SetPassword wurde nach dem Dispose noch ausgeführt."); }

        if (sf.Undos.Count != 0) { problems.Add("SetPassword hat nach dem Dispose doch gebucht."); }

        _ = sf.Save();
        sf.WaitDiskOperationFinished();

        if (!sf.SaveRequired) { problems.Add("Ein Save nach dem Dispose hat den Speicher-Bedarf wider Besseres abgeräumt."); }

        if (IO.FileExists(mainFile)) { problems.Add("Ein Save nach dem Dispose hat doch Dateien angelegt."); }

        Abschluss(dir, problems);
    }

    #endregion

    #region Helpers

    /// <summary>
    /// Räumt den Test-Ordner auf (außer bei RTTEST_KEEP) und meldet gesammelte Probleme.
    /// </summary>
    private static void Abschluss(string dir, List<string> problems) {
        if (!TestDirs.KeepRequested()) { TestDirs.TryDeleteFolder(dir); }

        if (problems is { Count: > 0 }) { Assert.Fail("Probleme in der SaveableFile-Verwaltung:\r\n  - " + string.Join("\r\n  - ", problems)); }
    }

    /// <summary>
    /// Versieht die Meldung mit dem Test-Ordner; der Aufrufer hat die Tabelle bereits freigegeben.
    /// </summary>
    private static void Fail(string dir, List<string> problems, string meldung) {
        problems.Insert(0, meldung);
        Assert.Fail(meldung + "\r\nWeitere Probleme: " + string.Join("; ", problems) + "\r\nOrdner behalten: " + dir);
    }

    /// <summary>
    /// Kopf-Bytes mit abweichender Format-Version; der Gültigkeits-Check muss sie ablehnen.
    /// </summary>
    private static byte[] KopfDateiMitVersion(string version) {
        using var ms = new MemoryStream();
        _ = FragmentRecord.Append(ms, 0, FragmentTagType.SerializerVersion, version);
        _ = FragmentRecord.Append(ms, 0, FragmentTagType.Eof, string.Empty);
        return ms.ToArray();
    }

    /// <summary>
    /// Kopf-Bytes ohne Format-Stempel; der Gültigkeits-Check muss sie ablehnen.
    /// </summary>
    private static byte[] KopfDateiOhneVersion() {
        using var ms = new MemoryStream();
        _ = FragmentRecord.Append(ms, 0, FragmentTagType.CopyrightInfo, "File format specification (c) Christian Peter - see License for details.");
        _ = FragmentRecord.Append(ms, 0, FragmentTagType.Eof, string.Empty);
        return ms.ToArray();
    }

    /// <summary>
    /// Bytes eines Daten-Satzes (kein Datei-Steuer-Satz); er gehört nicht in eine Kopf-Datei.
    /// </summary>
    private static byte[] DatenSatzBytes() {
        var satz = FragmentRecord.Create(5, FragmentDataType.String, Encoding.UTF8.GetBytes("Datenblatt"), Generic.UserName, DateTime.UtcNow, "Kein Kopf");

        using var ms = new MemoryStream();
        _ = satz.Append(ms, 0);
        return ms.ToArray();
    }

    #endregion
}
