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

    [TestMethod]
    public void Defekte_Satzlaenge_Trotz_Eof_Wird_Abgewiesen() {
        var bytes = KopfDateiMitVersion(FragmentRecord.SerializerVersionCurrent);
        Assert.IsTrue(SaveableFile.HasValidHead(bytes));
        bytes[2] = 255;
        bytes[3] = 255;
        bytes[4] = 255;
        bytes[5] = 127;
        Assert.IsFalse(FragmentRecord.HasValidEofMarker(bytes));
        Assert.IsFalse(SaveableFile.HasValidHead(bytes));
        Assert.IsFalse(FragmentRecord.TryParse(bytes, 0, out _, out _, false));
        using var ms = new MemoryStream(bytes);
        Assert.IsNull(FragmentRecord.TryReadNext(ms, null));
        Assert.AreEqual(0L, ms.Position);
    }

    [TestMethod]
    public void Dateistand_Bei_Gleicher_Laenge_Und_Zeit_Wird_Neu_Gelesen() {
        var dir = TestDirs.NewLayoutFolder("SaveableFile");
        var path = Path.Combine(dir, "stand.bin");
        byte[] alt = [0, 1, 2, 255];
        byte[] neu = [255, 0, 1, 2];

        Assert.IsTrue(IO.WriteAllBytes(path, alt).IsSuccessful);
        var zeit = File.GetLastWriteTimeUtc(path);
        CollectionAssert.AreEqual(alt, IO.ReadAllBytes(path, 1).Value as byte[]);
        Assert.IsTrue(IO.WriteAllBytes(path, neu, false, false).IsFailed);
        CollectionAssert.AreEqual(alt, IO.ReadAllBytes(path, 1).Value as byte[]);

        File.WriteAllBytes(path, neu);
        File.SetLastWriteTimeUtc(path, zeit);
        CollectionAssert.AreEqual(neu, IO.ReadAllBytes(path, 1).Value as byte[]);
        Abschluss(dir, []);
    }

    [TestMethod]
    public void Gesperrte_Einstellungen_Verwerfen_Keine_Eintraege() {
        var dir = TestDirs.NewLayoutFolder("Einstellungen");
        var path = Path.Combine(dir, "liste.ini");
        using var tbl = Table.Get();
        Assert.AreEqual(string.Empty, TableFactory.Fill(tbl, 0, true));
        IHasSettings? settings = tbl.Column["chunk"];
        Assert.IsNotNull(settings);
        settings.SettingsManualFilename = path;
        settings.SettingsAdd("Vorher ✓");
        Assert.IsTrue(settings.SettingsLoaded);

        using (var sperre = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None)) {
            settings.LoadSettingsFromDisk(true);
            Assert.IsFalse(settings.SettingsLoaded);
            settings.SettingsAdd("Gesperrt");
            Assert.IsFalse(settings.SettingsLoaded);
        }

        Assert.AreEqual("Vorher ✓", IO.ReadAllText(path, Encoding.UTF8));
        settings.SettingsAdd("Nachher ä");
        Assert.AreEqual("Vorher ✓\r\nNachher ä", IO.ReadAllText(path, Encoding.UTF8));
        settings.SettingsAdd("Vorher ✓");
        Assert.AreEqual("Nachher ä\r\nVorher ✓", IO.ReadAllText(path, Encoding.UTF8));
        Abschluss(dir, []);
    }

    [TestMethod]
    public void Gesperrte_Datei_Behaelt_Den_Letzten_Stand() {
        var dir = TestDirs.NewLayoutFolder("SaveableFile");
        var path = Path.Combine(dir, "stand.bin");
        byte[] alt = [1, 2, 3];
        byte[] neu = [4, 5, 6, 7];

        Assert.IsTrue(IO.WriteAllBytes(path, alt).IsSuccessful);
        using (var sperre = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None)) {
            Assert.IsTrue(IO.WriteAllBytes(path, neu).IsFailed);
        }

        CollectionAssert.AreEqual(alt, IO.ReadAllBytes(path, 1).Value as byte[]);
        Assert.AreEqual(0, IO.GetFiles(dir, "*.tmp", SearchOption.TopDirectoryOnly).Length);
        Assert.IsTrue(IO.WriteAllBytes(path, neu).IsSuccessful);
        CollectionAssert.AreEqual(neu, IO.ReadAllBytes(path, 1).Value as byte[]);
        Abschluss(dir, []);
    }

    [TestMethod]
    public void Gesperrter_Chunk_Bleibt_Bis_Zum_Naechsten_Speichern_Offen() {
        var dir = TestDirs.NewLayoutFolder("SaveableFile");
        var mainFile = Path.Combine(dir, "sfsperre" + TestSetup.RunId + ".btb");
        List<string> problems = [];
        Assert.IsTrue(Table.Create(mainFile, null).IsSuccessful);
        using (var tbl = TableAccess.LoadExisting(mainFile, problems)) {
            Assert.IsNotNull(tbl);
            Assert.AreEqual(string.Empty, TableFactory.Fill(tbl, 6, true));
            Assert.AreEqual(string.Empty, TableAccess.SaveAndWait(tbl));
            var name = tbl.Column["name"];
            var notiz = tbl.Column["notiz"];
            Assert.IsNotNull(name);
            Assert.IsNotNull(notiz);
            var row = TableFactory.FindRow(tbl, name, "wert1", "cb1");
            Assert.IsNotNull(row);
            Assert.AreEqual(string.Empty, row.CellSet(notiz, "Änderung ✓", "Sperrtest"));

            var folder = Path.Combine(dir, Path.GetFileNameWithoutExtension(mainFile), "cb1");
            var sperre = Path.Combine(folder, $"{DateTime.UtcNow.AddSeconds(1):yyyy-MM-dd-HH-mm-ss-fff}_fremd-12345678.chk");
            var alt = IO.GetFiles(folder, "*.chk", SearchOption.TopDirectoryOnly);
            var gespeichert = IO.ReadAllBytes(alt[0], 1).Value as byte[];
            Assert.IsNotNull(gespeichert);
            var inhalt = gespeichert.UnzipIt();
            Assert.IsNotNull(inhalt);
            var unvollstaendig = inhalt[..^1].ZipIt();
            Assert.IsNotNull(unvollstaendig);
            Assert.IsTrue(IO.WriteAllBytes(sperre, unvollstaendig, false, false).IsSuccessful);
            Assert.IsFalse(tbl.LoadTableRows(false, -1));
            var kopie = Path.Combine(dir, "sfkopie" + TestSetup.RunId + ".btb");
            Assert.IsTrue(Table.Create(kopie, tbl).IsFailed);
            Assert.IsFalse(IO.FileExists(kopie));
            Assert.IsTrue(IO.DeleteFile(sperre, false));
            Assert.IsTrue(IO.FileCopy(alt[0], sperre, false));
            Assert.IsFalse(tbl.LoadTableRows(false, -1));
            TableFactory.CompareCell(row, notiz, "Änderung ✓", "notiz", "wert1", problems);
            tbl.MarkChanged();
            Assert.IsTrue(tbl.Save().IsSuccessful);
            tbl.WaitDiskOperationFinished();
            Assert.IsTrue(tbl.SaveRequired);
            Assert.IsFalse(tbl.ReadOnly);
            Assert.IsTrue(IO.DeleteFile(sperre, false));
            CollectionAssert.AreEquivalent(alt, IO.GetFiles(folder, "*.chk", SearchOption.TopDirectoryOnly));

            var parallel = Path.Combine(folder, ".BlueElements.tmp");
            using (new FileStream(parallel, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose)) {
                Assert.IsTrue(tbl.Save().IsSuccessful);
                tbl.WaitDiskOperationFinished();
                Assert.IsTrue(tbl.SaveRequired);
                CollectionAssert.AreEquivalent(alt, IO.GetFiles(folder, "*.chk", SearchOption.TopDirectoryOnly));
            }

            Assert.AreEqual(string.Empty, TableAccess.SaveAndWait(tbl));
            Assert.IsFalse(IO.FileExists(parallel));
            Assert.IsTrue(IO.GetFiles(folder, "*.chk", SearchOption.TopDirectoryOnly).Length > alt.Length);
        }

        using (var tbl = TableAccess.LoadExisting(mainFile, problems)) {
            Assert.IsNotNull(tbl);
            var name = tbl.Column["name"];
            var notiz = tbl.Column["notiz"];
            Assert.IsNotNull(name);
            Assert.IsNotNull(notiz);
            var row = TableFactory.FindRow(tbl, name, "wert1", "cb1");
            Assert.IsNotNull(row);
            TableFactory.CompareCell(row, notiz, "Änderung ✓", "notiz", "wert1", problems);
        }
        Abschluss(dir, problems);
    }

    [TestMethod]
    public void Reorganisieren_Erhaelt_Fremde_Dateien_Und_Alle_Zeilen() {
        var dir = TestDirs.NewLayoutFolder("SaveableFile");
        var mainFile = Path.Combine(dir, "sfablage" + TestSetup.RunId + ".btb");
        var basis = Path.Combine(dir, Path.GetFileNameWithoutExtension(mainFile));
        var notiz = Path.Combine(basis, "cb1", "Notiz.txt");
        var anlage = Path.Combine(basis, "Anlagen", "Rechnung", "Bild.png");
        byte[] daten = [0, 1, 128, 255];
        List<string> problems = [];
        Assert.IsTrue(Table.Create(mainFile, null).IsSuccessful);
        using (var tbl = TableAccess.LoadExisting(mainFile, problems)) {
            Assert.IsNotNull(tbl);
            Assert.AreEqual(string.Empty, TableFactory.Fill(tbl, 6, true));
            Assert.AreEqual(string.Empty, TableAccess.SaveAndWait(tbl));
            Assert.IsTrue(IO.WriteAllBytes(notiz, daten).IsSuccessful);
            Assert.IsTrue(IO.WriteAllBytes(anlage, daten).IsSuccessful);
            tbl.SetChunkColumn(null);
            Assert.AreEqual(string.Empty, tbl.ReorganizeChunks());
            Assert.AreEqual(string.Empty, TableAccess.SaveAndWait(tbl));
            Assert.IsFalse(tbl.IsChunked);
            Assert.AreEqual(0, IO.GetFiles(Path.Combine(basis, "cb1"), "*.chk", SearchOption.TopDirectoryOnly).Length);
        }

        CollectionAssert.AreEqual(daten, IO.ReadAllBytes(notiz, 1).Value as byte[]);
        CollectionAssert.AreEqual(daten, IO.ReadAllBytes(anlage, 1).Value as byte[]);
        using (var tbl = TableAccess.LoadExisting(mainFile, problems)) {
            Assert.IsNotNull(tbl);
            Assert.IsFalse(tbl.IsChunked);
            var name = tbl.Column["name"];
            Assert.IsNotNull(name);
            for (var i = 1; i <= 6; i++) {
                Assert.IsNotNull(TableFactory.FindRow(tbl, name, "wert" + i.ToString1(), null));
            }
        }
        Abschluss(dir, problems);
    }

    [TestMethod]
    public void Fremder_Chunk_Im_Falschen_Ordner_Wird_Nicht_Eingespielt() {
        var dir = TestDirs.NewLayoutFolder("SaveableFile");
        var name = "sffremd" + TestSetup.RunId;
        var mainFile = Path.Combine(dir, name + ".btb");
        var stamp = DateTime.UtcNow.AddMinutes(1).ToString("yyyy-MM-dd-HH-mm-ss-fff", System.Globalization.CultureInfo.InvariantCulture);
        var ziel = Path.Combine(dir, name, "cb1", stamp + "_fremd-123.chk");
        List<string> problems = [];
        Assert.IsTrue(Table.Create(mainFile, null).IsSuccessful);
        using (var tbl = TableAccess.LoadExisting(mainFile, problems)) {
            Assert.IsNotNull(tbl);
            Assert.AreEqual(string.Empty, TableFactory.Fill(tbl, 6, true));
            Assert.AreEqual(string.Empty, TableAccess.SaveAndWait(tbl));
            var quelle = IO.GetFiles(Path.Combine(dir, name, "cb2"), "*.chk", SearchOption.TopDirectoryOnly);
            Assert.IsTrue(quelle.Length > 0);
            Assert.IsTrue(IO.FileCopy(quelle[0], ziel, false));
            Assert.IsFalse(tbl.LoadTableRows(false, -1));
            Assert.AreEqual(6, tbl.Row.Count);
            Assert.IsTrue(IO.DeleteFile(ziel, false));
            Assert.IsTrue(tbl.LoadTableRows(false, -1));

            var zweitesZiel = Path.Combine(dir, name, "cb1", stamp + "_zweiter-987.chk");
            var datei = IO.GetFiles(Path.Combine(dir, name, "cb1"), "*.chk", SearchOption.TopDirectoryOnly)[0];
            Assert.IsTrue(IO.FileCopy(datei, ziel, false));
            Assert.IsTrue(IO.FileCopy(datei, zweitesZiel, false));
            Assert.IsFalse(tbl.LoadTableRows(false, -1));
            Assert.IsTrue(tbl.PrepareEdit("cb1").Length > 0);
        }
        Abschluss(dir, problems);
    }

    [TestMethod]
    public void Neuer_Chunk_Wird_Vor_Der_Ersten_Aenderung_Reserviert() {
        var dir = TestDirs.NewLayoutFolder("SaveableFile");
        var name = "sfneu" + TestSetup.RunId;
        var mainFile = Path.Combine(dir, name + ".btb");
        var folder = Path.Combine(dir, name, "neu");
        List<string> problems = [];
        Assert.IsTrue(Table.Create(mainFile, null).IsSuccessful);
        using (var tbl = TableAccess.LoadExisting(mainFile, problems)) {
            Assert.IsNotNull(tbl);
            Assert.AreEqual(string.Empty, TableFactory.Fill(tbl, 3, true));
            Assert.AreEqual(string.Empty, TableAccess.SaveAndWait(tbl));
            var originalLock = SaveableFile.EditLockSeconds;
            try {
                SaveableFile.EditLockSeconds = 300;
                Assert.AreEqual(string.Empty, tbl.PrepareEdit("neu"));
                Assert.AreEqual(string.Empty, tbl.PrepareEdit("neu"));
                Assert.AreEqual(1, IO.GetFiles(folder, "*.chk", SearchOption.TopDirectoryOnly).Length);
            } finally {
                SaveableFile.EditLockSeconds = originalLock;
            }
        }

        using (var tbl = TableAccess.LoadExisting(mainFile, problems)) {
            Assert.IsNotNull(tbl);
            Assert.IsTrue(tbl.LoadTableRows(false, -1));
            Assert.IsTrue(tbl.ChunkIsLoaded("neu"));
            Assert.AreEqual(3, tbl.Row.Count);
        }
        Abschluss(dir, problems);
    }

    [TestMethod]
    public void Neuer_Chunk_Behaelt_Lokale_Zeile_Bis_Zur_Freigabe() {
        var dir = TestDirs.NewLayoutFolder("SaveableFile");
        var name = "sfbeide" + TestSetup.RunId;
        var mainFile = Path.Combine(dir, name + ".btb");
        var quelle = Path.Combine(dir, name + "a.btb");
        var folder = Path.Combine(dir, name, "cb1");
        List<string> problems = [];
        Assert.IsTrue(Table.Create(quelle, null).IsSuccessful);
        using (var tbl = TableAccess.LoadExisting(quelle, problems)) {
            Assert.IsNotNull(tbl);
            Assert.AreEqual(string.Empty, TableFactory.Fill(tbl, 1, true));
            Assert.AreEqual(string.Empty, TableAccess.SaveAndWait(tbl));
        }

        var datei = IO.GetFiles(Path.Combine(dir, name + "a", "cb1"), "*.chk", SearchOption.TopDirectoryOnly).Single();
        var fremd = Path.Combine(folder, $"{DateTime.UtcNow:yyyy-MM-dd-HH-mm-ss-fff}_fremd-12345678.chk");
        var frei = Path.Combine(folder, $"{DateTime.UtcNow.AddDays(-1):yyyy-MM-dd-HH-mm-ss-fff}_fremd-12345678.chk");
        Assert.IsTrue(Table.Create(mainFile, null).IsSuccessful);
        using (var tbl = TableAccess.LoadExisting(mainFile, problems)) {
            Assert.IsNotNull(tbl);
            Assert.AreEqual(string.Empty, TableFactory.Fill(tbl, 1, true));
            var spalte = tbl.Column["name"];
            Assert.IsNotNull(spalte);
            var row = TableFactory.FindRow(tbl, spalte, "wert1", "cb1");
            Assert.IsNotNull(row);
            Assert.AreEqual(string.Empty, row.CellSet(spalte, "Lokal", "Test"));
            Assert.IsTrue(IO.CreateDirectory(folder).IsSuccessful);
            Assert.IsTrue(IO.FileCopy(datei, fremd, false));
            tbl.MarkChanged();
            var originalLock = SaveableFile.EditLockSeconds;
            try {
                SaveableFile.EditLockSeconds = 300;
                Assert.IsTrue(TableAccess.SaveAndWait(tbl).Length > 0);
                Assert.IsTrue(tbl.SaveRequired);
                Assert.IsTrue(tbl.BeSureRowIsLoaded("cb1", false).IsFailed);
                Assert.AreSame(row, tbl.Row[row.KeyName]);
                Assert.AreEqual(spalte.AutoCorrect("Lokal", true), row.CellGetStringCore(spalte));

                Assert.IsTrue(IO.MoveFile(fremd, frei, false));
                Assert.AreEqual(string.Empty, TableAccess.SaveAndWait(tbl));
            } finally {
                SaveableFile.EditLockSeconds = originalLock;
            }
        }

        using (var tbl = TableAccess.LoadExisting(mainFile, problems)) {
            Assert.IsNotNull(tbl);
            var spalte = tbl.Column["name"];
            Assert.IsNotNull(spalte);
            Assert.AreEqual(2, tbl.Row.Count);
            Assert.IsNotNull(TableFactory.FindRow(tbl, spalte, "Lokal", "cb1"));
            Assert.IsNotNull(TableFactory.FindRow(tbl, spalte, "wert1", "cb1"));
        }
        Abschluss(dir, problems);
    }

    [TestMethod]
    public void Fehlender_Neuster_Chunk_Spielt_Keinen_Alten_Stand_Ein() {
        var dir = TestDirs.NewLayoutFolder("SaveableFile");
        var mainFile = Path.Combine(dir, "sfstand" + TestSetup.RunId + ".btb");
        var folder = Path.Combine(dir, Path.GetFileNameWithoutExtension(mainFile), "cb1");
        List<string> problems = [];
        Assert.IsTrue(Table.Create(mainFile, null).IsSuccessful);
        using (var tbl = TableAccess.LoadExisting(mainFile, problems)) {
            Assert.IsNotNull(tbl);
            Assert.AreEqual(string.Empty, TableFactory.Fill(tbl, 6, true));
            Assert.AreEqual(string.Empty, TableAccess.SaveAndWait(tbl));
            var name = tbl.Column["name"];
            var notiz = tbl.Column["notiz"];
            Assert.IsNotNull(name);
            Assert.IsNotNull(notiz);
            var row = TableFactory.FindRow(tbl, name, "wert1", "cb1");
            Assert.IsNotNull(row);
            Assert.AreEqual(string.Empty, row.CellSet(notiz, "Neuer Wert", "Ausfall"));
            Assert.AreEqual(string.Empty, TableAccess.SaveAndWait(tbl));
            var files = IO.GetFiles(folder, "*.chk", SearchOption.TopDirectoryOnly);
            Assert.IsTrue(files.Length >= 2);
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            var neu = files[^1];
            Assert.IsTrue(IO.MoveFile(neu, neu + ".offline", false));
            Assert.IsFalse(tbl.LoadTableRows(false, -1));
            Assert.IsTrue(tbl.PrepareEdit("cb1").Length > 0);
            tbl.MarkChanged();
            Assert.IsTrue(tbl.Save().IsSuccessful);
            tbl.WaitDiskOperationFinished();
            Assert.IsTrue(tbl.SaveRequired);
            TableFactory.CompareCell(row, notiz, "Neuer Wert", "notiz", "wert1", problems);
            Assert.IsTrue(IO.MoveFile(neu + ".offline", neu, false));
            Assert.IsTrue(tbl.LoadTableRows(false, -1));
            Assert.AreEqual(string.Empty, TableAccess.SaveAndWait(tbl));
            TableFactory.CompareCell(row, notiz, "Neuer Wert", "notiz", "wert1", problems);
        }
        Abschluss(dir, problems);
    }

    [TestMethod]
    public void Fremde_Reservierung_Blockiert_Zellwert_Chunkwechsel_Und_Loeschen_Ohne_Undo() {
        var dir = TestDirs.NewLayoutFolder("SaveableFile");
        var name = "sfschutz" + TestSetup.RunId;
        var mainFile = Path.Combine(dir, name + ".btb");
        List<string> problems = [];
        Assert.IsTrue(Table.Create(mainFile, null).IsSuccessful);
        using (var tbl = TableAccess.LoadExisting(mainFile, problems)) {
            Assert.IsNotNull(tbl);
            Assert.AreEqual(string.Empty, TableFactory.Fill(tbl, 3, true));
            Assert.AreEqual(string.Empty, TableAccess.SaveAndWait(tbl));
            var spalte = tbl.Column["name"];
            var notiz = tbl.Column["notiz"];
            var chunk = tbl.Column.ChunkValueColumn;
            Assert.IsNotNull(spalte);
            Assert.IsNotNull(notiz);
            Assert.IsNotNull(chunk);
            var row = TableFactory.FindRow(tbl, spalte, "wert1", "cb1");
            Assert.IsNotNull(row);
            var vorher = row.CellGetStringCore(notiz);
            var historie = tbl.Undos.ToArray();
            var originalLock = SaveableFile.EditLockSeconds;
            try {
                SaveableFile.EditLockSeconds = 300;
                // Nur der Ziel-Chunk ist gesperrt. Der Quell-Chunk ist noch frei.
                _ = FremdenChunkReservieren(Path.Combine(dir, name, "cb2"));
                StringAssert.Contains(row.CellSet(chunk, "cb2", "Gesperrtes Ziel"), "cb2");
                Assert.AreEqual("cb1", row.ChunkValue);

                // Die Quellsperre muss auch einen Wechsel in den freien Chunk verhindern.
                _ = FremdenChunkReservieren(Path.Combine(dir, name, "cb1"));
                StringAssert.Contains(row.CellSet(notiz, "Gesperrt", "Zelländerung"), "cb1");
                StringAssert.Contains(row.CellSet(chunk, "cb0", "Gesperrte Quelle"), "cb1");
                var entfernt = tbl.Row.Remove(row, "Gesperrte Zeile löschen");
                Assert.IsTrue(entfernt.IsFailed);
                StringAssert.Contains(entfernt.FailedReason, "cb1");
                var spalteEntfernt = tbl.Column.Remove(notiz);
                Assert.IsTrue(spalteEntfernt.IsFailed);
                StringAssert.Contains(spalteEntfernt.FailedReason, "Der Chunk '");
                Assert.AreSame(notiz, tbl.Column["notiz"]);
                Assert.AreSame(row, tbl.Row.GetByKey(row.KeyName));
                Assert.AreEqual(3, tbl.Row.Count);
                Assert.AreEqual("cb1", row.ChunkValue);
                Assert.AreEqual(vorher, row.CellGetStringCore(notiz));
                CollectionAssert.AreEqual(historie, tbl.Undos.ToArray());
                Assert.IsFalse(tbl.SaveRequired);
            } finally {
                SaveableFile.EditLockSeconds = originalLock;
            }
        }
        Abschluss(dir, problems);
    }

    [TestMethod]
    public void Unveraenderter_Fremder_Chunk_Erlaubt_Nachladen_Und_Speichern_Des_Eigenen_Chunks() {
        var dir = TestDirs.NewLayoutFolder("SaveableFile");
        var name = "sfgetrennt" + TestSetup.RunId;
        var mainFile = Path.Combine(dir, name + ".btb");
        var eigenerOrdner = Path.Combine(dir, name, "cb1");
        var fremderOrdner = Path.Combine(dir, name, "cb2");
        List<string> problems = [];
        Assert.IsTrue(Table.Create(mainFile, null).IsSuccessful);
        using (var tbl = TableAccess.LoadExisting(mainFile, problems)) {
            Assert.IsNotNull(tbl);
            Assert.AreEqual(string.Empty, TableFactory.Fill(tbl, 2, true));
            Assert.AreEqual(string.Empty, TableAccess.SaveAndWait(tbl));
            var spalte = tbl.Column["name"];
            var notiz = tbl.Column["notiz"];
            Assert.IsNotNull(spalte);
            Assert.IsNotNull(notiz);
            var row = TableFactory.FindRow(tbl, spalte, "wert1", "cb1");
            Assert.IsNotNull(row);
            var originalLock = SaveableFile.EditLockSeconds;
            try {
                SaveableFile.EditLockSeconds = 300;
                Assert.AreEqual(string.Empty, row.CellSet(notiz, "Lokal geändert", "Eigener Chunk"));
                Assert.IsTrue(tbl.SaveRequired);
                var anzahl = IO.GetFiles(eigenerOrdner, "*.chk", SearchOption.TopDirectoryOnly).Length;
                var fremdeDateien = FremdenChunkReservieren(fremderOrdner);
                var laden = tbl.BeSureRowIsLoaded("cb2", false);
                Assert.IsTrue(laden.IsSuccessful, laden.FailedReason);
                Assert.IsTrue(tbl.SaveRequired);
                Assert.AreEqual(string.Empty, TableAccess.SaveAndWait(tbl));
                Assert.IsGreaterThan(anzahl, IO.GetFiles(eigenerOrdner, "*.chk", SearchOption.TopDirectoryOnly).Length);
                CollectionAssert.AreEquivalent(fremdeDateien, IO.GetFiles(fremderOrdner, "*.chk", SearchOption.TopDirectoryOnly));
            } finally {
                SaveableFile.EditLockSeconds = originalLock;
            }
        }

        using (var tbl = TableAccess.LoadExisting(mainFile, problems)) {
            Assert.IsNotNull(tbl);
            var spalte = tbl.Column["name"];
            var notiz = tbl.Column["notiz"];
            Assert.IsNotNull(spalte);
            Assert.IsNotNull(notiz);
            Assert.AreEqual(2, tbl.Row.Count);
            var lokal = TableFactory.FindRow(tbl, spalte, "wert1", "cb1");
            var fremd = TableFactory.FindRow(tbl, spalte, "wert2", "cb2");
            Assert.IsNotNull(lokal);
            Assert.IsNotNull(fremd);
            TableFactory.CompareCell(lokal, notiz, "Lokal geändert", "notiz", "wert1", problems);
            TableFactory.CompareCell(fremd, notiz, TableFactory.NotizValue(2, 2), "notiz", "wert2", problems);
        }
        Abschluss(dir, problems);
    }

    private static string[] FremdenChunkReservieren(string ordner) {
        var dateien = IO.GetFiles(ordner, "*.chk", SearchOption.TopDirectoryOnly);
        Assert.IsNotEmpty(dateien);
        Array.Sort(dateien, StringComparer.OrdinalIgnoreCase);
        var sperre = Path.Combine(ordner, $"{DateTime.UtcNow.AddSeconds(1):yyyy-MM-dd-HH-mm-ss-fff}_fremd-123.chk");
        Assert.IsGreaterThan(0, StringComparer.OrdinalIgnoreCase.Compare(sperre, dateien[^1]));
        Assert.IsTrue(IO.FileCopy(dateien[^1], sperre, false));
        return [.. dateien, sperre];
    }

    [TestMethod]
    public void Defekter_Neuester_Snapshot_Erlaubt_Nur_Lesenden_Zugriff() {
        var dir = TestDirs.NewLayoutFolder("SaveableFile");
        var name = "sfdefekt" + TestSetup.RunId;
        var mainFile = Path.Combine(dir, name + ".btb");
        var folder = Path.Combine(dir, name, "_Head");
        List<string> problems = [];
        Assert.IsTrue(Table.Create(mainFile, null).IsSuccessful);
        using (var tbl = TableAccess.LoadExisting(mainFile, problems)) {
            Assert.IsNotNull(tbl);
        }

        var path = Path.Combine(folder, DateTime.UtcNow.AddMinutes(2).ToString("yyyy-MM-dd-HH-mm-ss-fff", System.Globalization.CultureInfo.InvariantCulture) + "_defekt.snp");
        byte[] daten = [1, 2, 3];
        Assert.IsTrue(IO.WriteAllBytes(path, daten).IsSuccessful);
        using (var tbl = Table.Get(mainFile)) {
            Assert.IsNotNull(tbl);
            Assert.IsTrue(tbl.ReadOnly);
            tbl.MarkChanged();
            _ = tbl.Save();
            tbl.WaitDiskOperationFinished();
            Assert.IsTrue(tbl.SaveRequired);
        }

        CollectionAssert.AreEqual(daten, IO.ReadAllBytes(path, 1).Value as byte[]);
        Assert.AreEqual(2, IO.GetFiles(folder, "*.snp", SearchOption.TopDirectoryOnly).Length);
        Abschluss(dir, problems);
    }

    [TestMethod]
    public void Fehlender_Datenordner_Wird_Beim_Laden_Nicht_Neu_Angelegt() {
        var dir = TestDirs.NewLayoutFolder("SaveableFile");
        var name = "sfoffline" + TestSetup.RunId;
        var mainFile = Path.Combine(dir, name + ".btb");
        var folder = Path.Combine(dir, name);
        List<string> problems = [];
        Assert.IsTrue(Table.Create(mainFile, null).IsSuccessful);
        using (var tbl = TableAccess.LoadExisting(mainFile, problems)) {
            Assert.IsNotNull(tbl);
            Assert.AreEqual(string.Empty, TableFactory.Fill(tbl, 6, true));
            Assert.AreEqual(string.Empty, TableAccess.SaveAndWait(tbl));
        }

        var bytes = IO.ReadAllBytes(mainFile, 1).Value as byte[];
        Assert.IsNotNull(bytes);
        Assert.IsTrue(IO.DirectoryMove(folder, folder + ".offline", false));
        Assert.IsNull(Table.Get(mainFile));
        Assert.IsFalse(IO.DirectoryExists(folder));
        CollectionAssert.AreEqual(bytes, IO.ReadAllBytes(mainFile, 1).Value as byte[]);
        Assert.IsTrue(IO.DirectoryMove(folder + ".offline", folder, false));

        using (var tbl = TableAccess.LoadExisting(mainFile, problems)) {
            Assert.IsNotNull(tbl);
            Assert.AreEqual(6, tbl.Row.Count);
        }
        Abschluss(dir, problems);
    }

    [TestMethod]
    public void Neue_Tabelle_Ueberschreibt_Weder_Datei_Noch_Datenordner() {
        var dir = TestDirs.NewLayoutFolder("SaveableFile");
        var name = "sfbelegt" + TestSetup.RunId;
        var mainFile = Path.Combine(dir, name + ".btb");
        var anlage = Path.Combine(dir, name, "Anlage.dat");
        byte[] daten = [0, 3, 10, 128, 255];

        Assert.IsTrue(IO.WriteAllBytes(mainFile, daten).IsSuccessful);
        Assert.IsTrue(Table.Create(mainFile, null).IsFailed);
        CollectionAssert.AreEqual(daten, IO.ReadAllBytes(mainFile, 1).Value as byte[]);
        Assert.IsTrue(IO.DeleteFile(mainFile, false));
        Assert.IsTrue(IO.WriteAllBytes(anlage, daten).IsSuccessful);
        Assert.IsTrue(Table.Create(mainFile, null).IsFailed);
        Assert.IsFalse(IO.FileExists(mainFile));
        CollectionAssert.AreEqual(daten, IO.ReadAllBytes(anlage, 1).Value as byte[]);
        Abschluss(dir, []);
    }

    [TestMethod]
    public void Schreibpruefung_Erkennt_Erreichbaren_Ordner_Sofort() {
        var dir = TestDirs.NewLayoutFolder("SaveableFile");
        var ziel = Path.Combine(dir, "Verbindung");
        Assert.IsTrue(IO.CanWriteInDirectory(ziel).IsFailed);
        Assert.IsTrue(IO.CreateDirectory(ziel).IsSuccessful);
        Assert.IsTrue(IO.CanWriteInDirectory(ziel).IsSuccessful);

        var text = "ÄÖÜ\r\nText ✓\n\0";
        var datei = Path.Combine(ziel, "Text.txt");
        var encoding = new System.Text.UTF8Encoding(true);
        Assert.IsTrue(IO.WriteAllText(datei, text, encoding, false).IsSuccessful);
        byte[] erwartet = [.. encoding.GetPreamble(), .. encoding.GetBytes(text)];
        CollectionAssert.AreEqual(erwartet, IO.ReadAllBytes(datei, 1).Value as byte[]);
        Assert.AreEqual(text, IO.ReadAllText(datei, encoding));
        Assert.IsFalse(IO.DeleteEmptyDir(ziel));
        CollectionAssert.AreEqual(erwartet, IO.ReadAllBytes(datei, 1).Value as byte[]);
        Abschluss(dir, []);
    }

    [TestMethod]
    public void Unvollstaendiges_Journal_Blockiert_Kopie_Und_Aufraeumen() {
        var dir = TestDirs.NewLayoutFolder("SaveableFile");
        var name = "sfjournal" + TestSetup.RunId;
        var mainFile = Path.Combine(dir, name + ".btb");
        var journal = Path.Combine(dir, name, "_Head", "fremd.frg");
        var kopie = Path.Combine(dir, "sfziel" + TestSetup.RunId + ".btb");
        List<string> problems = [];
        Assert.IsTrue(Table.Create(mainFile, null).IsSuccessful);
        using (var tbl = TableAccess.LoadExisting(mainFile, problems)) {
            Assert.IsNotNull(tbl);
            Assert.AreEqual(string.Empty, TableFactory.Fill(tbl, 6, false));
            Assert.AreEqual(string.Empty, TableAccess.SaveAndWait(tbl));
            byte[] rest = [FragmentRecord.StandardStorageType, 0, 0xFE];
            Assert.IsTrue(IO.WriteAllBytes(journal, rest).IsSuccessful);
            Assert.IsFalse(tbl.BeSureToBeUpToDate(false));
            Assert.IsTrue(tbl.ReorganizeChunks().Length > 0);
            Assert.IsTrue(Table.Create(kopie, tbl).IsFailed);
            Assert.IsFalse(IO.FileExists(kopie));
            CollectionAssert.AreEqual(rest, IO.ReadAllBytes(journal, 1).Value as byte[]);
            Assert.IsTrue(IO.DeleteFile(journal, false));
            Assert.IsTrue(tbl.BeSureToBeUpToDate(false));
            Assert.AreEqual(string.Empty, tbl.ReorganizeChunks());
        }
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
