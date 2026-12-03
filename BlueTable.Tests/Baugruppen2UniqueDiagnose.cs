// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.IO;

namespace BlueTable.Tests;

/// <summary>
/// Diagnose an echten Testdaten: Kopiert test_baugruppen2.btb in einen Temp-Ordner,
/// dumpet die Unique-Sätze des Kopf-Snapshots und simuliert Anlage → Speichern →
/// Nachladen einer Unique-Definition über das Fragment-Journal.
/// </summary>
[TestClass]
public class Baugruppen2UniqueDiagnose {

    #region Simulation

    /// <summary>
    /// Lädt eine Kopie von test_baugruppen2.btb, prüft den Unique-Bestand, legt eine
    /// Definition neu an, speichert und prüft nach dem Nachladen den ganzen Bestand.
    /// </summary>
    [TestMethod]
    public void UniqueDefinitionenAddSpeichernUndNachladen() {
        var problems = new List<string>();
        var prot = new List<string>();

        var quelle = QuelleFinden(problems);
        if (quelle.Length == 0) {
            Assert.Fail("Simulation kann nicht starten: " + string.Join(" | ", problems));
            return;
        }

        var arbeitsKopie = ArbeitsKopieErstellen(quelle, prot, problems);
        if (arbeitsKopie.Length == 0) {
            Assert.Fail("Simulation kann nicht starten: " + string.Join(" | ", problems));
            return;
        }

        try {
            SätzeDumpen(arbeitsKopie, "Kopf-Snapshot", prot);

            var tbl = TableAccess.LoadExisting(arbeitsKopie, problems);
            if (tbl is not TableFileNew tfn) {
                problems.Add("Tabelle ist kein TableFileNew: " + (tbl?.GetType().Name ?? "null"));
                ProtokollAusgeben(prot, problems);
                Assert.Fail("Simulation kann nicht starten: Tabelle falscher Typ");
                return;
            }

            BestandProtokollieren("nach Laden", tfn, prot);

            // Neue Unique-Definition über zwei vorhandene Nicht-System-Spalten anlegen
            var spalten = tfn.Column.Where(c => c is { IsDisposed: false } && !c.IsSystemColumn() && c != tfn.Column.ChunkValueColumn).ToList();
            if (spalten.Count < 2) {
                problems.Add("Zu viele wenige Spalten für den Unique-Test: " + spalten.Count);
            } else {
                var neu = new UniqueValueDefinition(tfn, [spalten[0], spalten[1]]);
                prot.Add("Neue Definition: '" + neu.KeyName + "' über [" + string.Join(";", spalten.Take(2).Select(s => s.KeyName)) + "]");

                tfn.UniqueValues = new UniqueValueCollection(tfn, [.. tfn.UniqueValues, neu]);

                BestandProtokollieren("nach Anlage", tfn, prot);

                var saveFehler = TableAccess.SaveAndWait(tfn);
                if (saveFehler is { Length: > 0 }) { problems.Add("Speichern: " + saveFehler); }

                JournalDumpen(Path.GetDirectoryName(arbeitsKopie)!, prot);
            }

            tbl.Dispose();

            // Nachladen: Überlebt der ganze Unique-Bestand einen frischen Ladevorgang?
            var tblNeu = TableAccess.LoadExisting(arbeitsKopie, problems);
            if (tblNeu is not TableFileNew tfnNeu) {
                problems.Add("Nachladen fehlgeschlagen: " + (tblNeu?.GetType().Name ?? "null"));
            } else {
                BestandProtokollieren("nach Nachladen", tfnNeu, prot);

                // Jede Definition muss unter ihrem eigenen Schlüssel in der Ablage liegen.
                foreach (var uvd in tfnNeu.UniqueValues) {
                    if (tfnNeu.UniqueValues.GetByKey(uvd.KeyName) != uvd) {
                        problems.Add("ABLAGE VERALTET nach Nachladen: '" + uvd.KeyName + "' ist nicht unter diesem Schlüssel erreichbar");
                    }
                }

                // Die neue Definition muss überlebt haben (nach Repair inkl. Chunk-Spalte).
                if (tfnNeu.UniqueValues.Count != 4) { problems.Add("Definitionsanzahl nach Nachladen falsch: " + tfnNeu.UniqueValues.Count + " (erwartet 4)"); }

                var wiederDa = tfnNeu.UniqueValues.FirstOrDefault(uvd => uvd.KeyColumns.Count == 3 && uvd.KeyColumns.Any(c => string.Equals(c.KeyName, "PRIO", StringComparison.OrdinalIgnoreCase)) && uvd.KeyColumns.Any(c => string.Equals(c.KeyName, "PRUEF_NOTIZ", StringComparison.OrdinalIgnoreCase)));
                if (wiederDa is null) { problems.Add("NEUE DEFINITION VERLOREN: Die Definition über PRIO/PRUEF_NOTIZ fehlt nach dem Nachladen"); }

                tfnNeu.Dispose();
            }

            ProtokollAusgeben(prot, problems);
            Assert.IsEmpty(problems, "Simulation fand Probleme: " + string.Join(" | ", problems));
        } finally {
            var arbeitsOrdner = Path.GetDirectoryName(arbeitsKopie);

            if (arbeitsOrdner is { Length: > 0 }) {
                try { Directory.Delete(arbeitsOrdner, true); } catch { }
            }
        }
    }

    /// <summary>
    /// Simuliert exakt den App-Ablauf: Definition anlegen, OHNE zu speichern beenden
    /// (das Journal trägt die Änderung allein) und neu laden.
    /// </summary>
    [TestMethod]
    public void UniqueAddOhneSpeichernUndNachladen() {
        var problems = new List<string>();
        var prot = new List<string>();

        var quelle = QuelleFinden(problems);
        if (quelle.Length == 0) {
            Assert.Fail("Simulation kann nicht starten: " + string.Join(" | ", problems));
            return;
        }

        var arbeitsKopie = ArbeitsKopieErstellen(quelle, prot, problems);
        if (arbeitsKopie.Length == 0) {
            Assert.Fail("Simulation kann nicht starten: " + string.Join(" | ", problems));
            return;
        }

        try {
            var tbl = TableAccess.LoadExisting(arbeitsKopie, problems);
            if (tbl is not TableFileNew tfn) {
                problems.Add("Tabelle ist kein TableFileNew");
                ProtokollAusgeben(prot, problems);
                Assert.Fail("Simulation kann nicht starten");
                return;
            }

            var haupt = tfn.Column["HAUPT"];
            if (haupt is not { IsDisposed: false }) {
                problems.Add("Spalte HAUPT fehlt");
                ProtokollAusgeben(prot, problems);
                Assert.Fail("Simulation kann nicht starten");
                return;
            }

            var neu = new UniqueValueDefinition(tfn, [haupt]);
            prot.Add("Neue Definition: '" + neu.KeyName + "'");
            tfn.UniqueValues = new UniqueValueCollection(tfn, [.. tfn.UniqueValues, neu]);
            BestandProtokollieren("nach Anlage (ohne Save)", tfn, prot);

            // Beenden OHNE Speichern — das Journal allein trägt die Änderung.
            tbl.Dispose();

            JournalDumpen(Path.GetDirectoryName(arbeitsKopie)!, prot);

            // Neustart
            var tblNeu = TableAccess.LoadExisting(arbeitsKopie, problems);
            if (tblNeu is not TableFileNew tfnNeu) {
                problems.Add("Neustart fehlgeschlagen: " + (tblNeu?.GetType().Name ?? "null"));
            } else {
                BestandProtokollieren("nach Neustart", tfnNeu, prot);

                if (tfnNeu.UniqueValues.Count == 0) { problems.Add("DEFINITION VERLOREN nach Neustart ohne Speichern"); }

                tfnNeu.Dispose();
            }

            ProtokollAusgeben(prot, problems);
            Assert.IsEmpty(problems, "Simulation fand Probleme: " + string.Join(" | ", problems));
        } finally {
            var arbeitsOrdner = Path.GetDirectoryName(arbeitsKopie);

            if (arbeitsOrdner is { Length: > 0 }) {
                try { Directory.Delete(arbeitsOrdner, true); } catch { }
            }
        }
    }

    #endregion

    /// <summary>
    /// Lädt eine Kopie der Desktop-Testdaten und protokolliert den Unique-Bestand
    /// nach Snapshot + Journal-Replay (nur lesend am Original).
    /// </summary>
    [TestMethod]
    public void DesktopKopieNachstellen() {
        var problems = new List<string>();
        var prot = new List<string>();

        const string quelle = @"D:\01_Data\Desktop\Test - Kopie\test_baugruppen2.btb";

        if (!File.Exists(quelle)) {
            Assert.Fail("Desktop-Daten nicht gefunden: " + quelle);
            return;
        }

        var arbeitsKopie = ArbeitsKopieErstellen(quelle, prot, problems);
        if (arbeitsKopie.Length == 0) {
            Assert.Fail("Kopie fehlgeschlagen: " + string.Join(" | ", problems));
            return;
        }

        try {
            var tbl = TableAccess.LoadExisting(arbeitsKopie, problems);
            if (tbl is not TableFileNew tfn) {
                problems.Add("Tabelle ist kein TableFileNew: " + (tbl?.GetType().Name ?? "null"));
            } else {
                BestandProtokollieren("Desktop-Kopie nach Laden", tfn, prot);
                tbl.Dispose();
            }

            Console.WriteLine("==== Desktop-Kopie ====");
            foreach (var zeile in prot) { Console.WriteLine(zeile); }
            foreach (var problem in problems) { Console.WriteLine("PROBLEM: " + problem); }
            Assert.IsEmpty(problems, "Probleme: " + string.Join(" | ", problems));
        } finally {
            var arbeitsOrdner = Path.GetDirectoryName(arbeitsKopie);

            if (arbeitsOrdner is { Length: > 0 }) {
                try { Directory.Delete(arbeitsOrdner, true); } catch { }
            }
        }
    }

    /// <summary>
    /// Dumpet Snapshots und Journale einer Tabellen-Arbeitskopie (nur lesend).
    /// </summary>
    [TestMethod]
    public void FremdBestandDumpen() {
        var prot = new List<string>();

        var ordner = @"D:\01_Data\Desktop\Test - Kopie\test_baugruppen2";
        if (Directory.Exists(ordner)) {
            foreach (var datei in Directory.GetFiles(ordner, "*.frg", SearchOption.TopDirectoryOnly).Order()) {
                SätzeDumpen(datei, "Desktop-Journal", prot);
            }
        }

        Console.WriteLine("==== Desktop-Dump ====");
        foreach (var zeile in prot) { Console.WriteLine(zeile); }
    }

    #region Protokoll-Helfer

    /// <summary>
    /// Sucht die Testdaten-Hauptdatei über die Repo-Wurzel; der Umgebungspfad TESTXXX_KONV geht vor.
    /// Fehlen die lokalen Testdaten, wird der Diagnose-Test als inkonklusiv gemeldet statt als Fehler.
    /// </summary>
    private static string QuelleFinden(List<string> problems) {
        var umgebungsPfad = Environment.GetEnvironmentVariable("TESTXXX_KONV");

        if (umgebungsPfad is { Length: > 0 } && File.Exists(umgebungsPfad)) { return umgebungsPfad; }

        var dir = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);

        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "Testxxx_Konv"))) { dir = dir.Parent; }

        if (dir is null) {
            Assert.Inconclusive("Lokale Testdaten fehlen: Repo-Wurzel mit Testxxx_Konv nicht gefunden (Start: " + AppDomain.CurrentDomain.BaseDirectory + "). Umgebungsvariable TESTXXX_KONV setzt einen direkten Pfad.");
            return string.Empty;
        }

        var pfad = Path.Combine(dir.FullName, "Testxxx_Konv", "test_baugruppen2.btb");
        if (!File.Exists(pfad)) {
            problems.Add("Hauptdatei fehlt: " + pfad);
            return string.Empty;
        }

        return pfad;
    }

    /// <summary>
    /// Kopiert Hauptdatei und Chunk-Ordner in eine frische Arbeitskopie im Temp-Ordner.
    /// </summary>
    private static string ArbeitsKopieErstellen(string quelle, List<string> prot, List<string> problems) {
        var zielOrdner = Path.Combine(Path.GetTempPath(), "BlueTableTests", "Baugruppen2_" + DateTime.UtcNow.Ticks);
        var zielDatei = Path.Combine(zielOrdner, Path.GetFileName(quelle));

        try {
            Directory.CreateDirectory(zielOrdner);
            File.Copy(quelle, zielDatei);

            var quellOrdner = Path.Combine(Path.GetDirectoryName(quelle)!, Path.GetFileNameWithoutExtension(quelle));
            if (Directory.Exists(quellOrdner)) {
                foreach (var datei in Directory.GetFiles(quellOrdner, "*", SearchOption.AllDirectories)) {
                    var relativ = datei[quellOrdner.Length..].TrimStart(Path.DirectorySeparatorChar);
                    var ziel = Path.Combine(zielOrdner, Path.GetFileNameWithoutExtension(quelle), relativ);
                    Directory.CreateDirectory(Path.GetDirectoryName(ziel)!);
                    File.Copy(datei, ziel);
                }
            }
        } catch (Exception ex) {
            problems.Add("Arbeitskopie fehlgeschlagen: " + ex.Message);
            return string.Empty;
        }

        prot.Add("Arbeitskopie: " + zielOrdner);
        return zielDatei;
    }

    /// <summary>
    /// Protokolliert den Unique-Bestand samt Ablage-Konsistenz (GetByKey je KeyName).
    /// </summary>
    private static void BestandProtokollieren(string phase, TableFileNew tfn, List<string> prot) {
        prot.Add("Unique-Bestand " + phase + ": " + tfn.UniqueValues.Count + " Definitionen");

        foreach (var uvd in tfn.UniqueValues) {
            var gefunden = tfn.UniqueValues.GetByKey(uvd.KeyName);
            var konsistent = ReferenceEquals(gefunden, uvd) ? "ok" : "Ablage-VERALTET";
            prot.Add("  '" + uvd.KeyName + "' Spalten=[" + string.Join(";", uvd.KeyColumns.Select(c => c is { IsDisposed: false } ? c.KeyName : "!disposed")) + "] Ablage=" + konsistent);
        }

        var chunkSpalte = tfn.Column.ChunkValueColumn;
        prot.Add("  Chunk-Spalte: " + (chunkSpalte is { IsDisposed: false } cs ? cs.KeyName : "KEINE"));
    }

    /// <summary>
    /// Dumpet alle Fragment-Sätze einer Datei lesbar (Hauptdatei oder Journal).
    /// </summary>
    private static void SätzeDumpen(string datei, string überschrift, List<string> prot) {
        if (!File.Exists(datei)) { prot.Add("==== " + überschrift + ": fehlt (" + datei + ")"); return; }

        if (ReadAllBytes(datei, 5).Value is not byte[] raw || raw.Length == 0) {
            prot.Add("==== " + überschrift + ": unlesbar (" + datei + ")");
            return;
        }

        if (raw.IsZipped()) { raw = raw.UnzipIt() ?? []; }

        prot.Add("==== " + überschrift + " (" + Path.GetFileName(datei) + ", " + raw.Length + " Bytes) ====");

        var pos = 0;
        var count = 0;

        while (FragmentRecord.TryParse(raw, pos, out var record, out pos) && record is not null) {
            count++;
            var inhalt = record.ReadableContent().Replace("\r", " ").Replace("\n", " ").Left(90);
            var tag = record.IsTag ? "/" + record.TagType : string.Empty;
            prot.Add("  T" + record.Depth + " V" + record.ValueId + tag + " '" + inhalt + "'");
        }

        prot.Add("  (" + count + " Sätze)");
    }

    /// <summary>
    /// Dumpet alle Journal-Dateien (*.frg) des Arbeitsordners.
    /// </summary>
    private static void JournalDumpen(string arbeitsOrdner, List<string> prot) {
        if (!Directory.Exists(arbeitsOrdner)) { return; }

        foreach (var datei in Directory.GetFiles(arbeitsOrdner, "*.frg", SearchOption.TopDirectoryOnly).Order()) {
            SätzeDumpen(datei, "Journal", prot);
        }
    }

    /// <summary>
    /// Gibt das Protokoll auf die Test-Ausgabe aus.
    /// </summary>
    private static void ProtokollAusgeben(List<string> prot, List<string> problems) {
        Console.WriteLine("==== Baugruppen2-Unique-Diagnose ====");
        foreach (var zeile in prot) { Console.WriteLine(zeile); }
        foreach (var problem in problems) { Console.WriteLine("PROBLEM: " + problem); }
    }

    #endregion
}
