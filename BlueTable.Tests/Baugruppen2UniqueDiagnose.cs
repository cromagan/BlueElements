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
    /// Minimale Reproduktion: frische Tabelle, Unique-Definition anlegen, speichern,
    /// nachladen — mit und ohne Chunk-Spalte. Der Kopf-Snapshot wird mitgedumpet.
    /// </summary>
    [TestMethod]
    public void UniqueAddMinimalNachladen() {
        foreach (var mitChunk in new[] { false, true }) {
            var problems = new List<string>();
            var prot = new List<string>();
            var dir = Path.Combine(Path.GetTempPath(), "BlueTableTests", "UniqueMinimal_" + DateTime.UtcNow.Ticks);
            _ = Directory.CreateDirectory(dir);
            var mainFile = Path.Combine(dir, "uminimal.btb");

            try {
                var opr = Table.Create(mainFile, null);

                if (opr.IsFailed) { Assert.Fail("Anlegen fehlgeschlagen: " + opr.FailedReason); return; }

                var tbl = TableAccess.LoadExisting(mainFile, problems);

                if (tbl is null) { Assert.Fail("Nach dem Anlegen nicht benutzbar: " + string.Join(" | ", problems)); return; }

                var name = tbl.Column.Add("name", "Name", null, string.Empty);
                var menge = tbl.Column.Add("menge", "Menge", null, string.Empty);

                if (mitChunk) {
                    var chunk = tbl.Column.Add("chunk", "Chunk", null, string.Empty);

                    if (chunk is { IsDisposed: false } cs) { cs.Value_for_Chunk = ChunkType.ByName; }
                }

                var neu = new UniqueValueDefinition(tbl, [name!, menge!]);
                prot.Add("Neue Definition: '" + neu.KeyName + "'");
                var addOk = tbl.UniqueValues.Add(neu);
                prot.Add("Add erfolgreich: " + addOk);

                BestandProtokollieren("nach Anlage", tbl, prot);

                var saveFehler = TableAccess.SaveAndWait(tbl);

                if (saveFehler is { Length: > 0 }) { problems.Add("Speichern: " + saveFehler); }

                // Der datailreiche Stand liegt im neuesten Snapshot (.snp) der Daten-Ordner;
                // die Hauptdatei trägt nur den Layout-Kopf.
                var snapshot = Directory.GetFiles(dir, "*.snp", SearchOption.AllDirectories).Order().LastOrDefault();
                SätzeDumpen(snapshot ?? mainFile, "Snapshot nach Save", prot);
                JournalDumpen(dir, prot);
                tbl.Dispose();

                var tblNeu = TableAccess.LoadExisting(mainFile, problems);

                if (tblNeu is null) {
                    problems.Add("Nachladen fehlgeschlagen");
                } else {
                    BestandProtokollieren("nach Nachladen", tblNeu, prot);

                    if (tblNeu.UniqueValues.Count != 1) { problems.Add("Definitionsanzahl nach Nachladen falsch: " + tblNeu.UniqueValues.Count + " (erwartet 1)"); }

                    tblNeu.Dispose();
                }

                foreach (var zeile in prot) { Console.WriteLine(zeile); }

                if (problems is { Count: > 0 }) { Assert.Fail((mitChunk ? "MIT" : "OHNE") + " Chunk-Spalte: " + string.Join(" | ", problems) + "\r\nOrdner: " + dir); }
            } finally {
                // Ordner bei Fehlschlag behalten (Fehleranalyse), sonst räumen.
                if (problems is { Count: > 0 }) { Console.WriteLine("ORDNER BEHALTEN: " + dir); } else { try { Directory.Delete(dir, true); } catch { } }
            }
        }
    }

    /// <summary>
    /// Reproduziert den Merge-Weg des Kopf-Editors: Update mit UserCommand kennt die
    /// Definition noch nicht, die Fabrik erzeugt einen LEER-Eintrag und das Item-Update
    /// zieht Spalten und Schlüssel nach. Nach Speichern und Neustart muss die Definition
    /// samt Spalten komplett wieder da sein.
    /// </summary>
    [TestMethod]
    public void UniqueAddViaMergeNachladen() {
        foreach (var mitChunk in new[] { false, true }) {
            var problems = new List<string>();
            var prot = new List<string>();
            var dir = Path.Combine(Path.GetTempPath(), "BlueTableTests", "UniqueMerge_" + DateTime.UtcNow.Ticks);
            _ = Directory.CreateDirectory(dir);
            var mainFile = Path.Combine(dir, "umerge.btb");

            try {
                var opr = Table.Create(mainFile, null);

                if (opr.IsFailed) { Assert.Fail("Anlegen fehlgeschlagen: " + opr.FailedReason); return; }

                var tbl = TableAccess.LoadExisting(mainFile, problems);

                if (tbl is null) { Assert.Fail("Nach dem Anlegen nicht benutzbar: " + string.Join(" | ", problems)); return; }

                var name = tbl.Column.Add("name", "Name", null, string.Empty);
                var menge = tbl.Column.Add("menge", "Menge", null, string.Empty);

                if (mitChunk) {
                    var chunk = tbl.Column.Add("chunk", "Chunk", null, string.Empty);

                    if (chunk is { IsDisposed: false } cs) { cs.Value_for_Chunk = ChunkType.ByName; }
                }

                var neu = new UniqueValueDefinition(tbl, [name!, menge!]);
                var mergeFehler = tbl.UniqueValues.Update([neu], ChangeFlags.UserCommand, "Update aus dem Kopf-Editor");

                if (mergeFehler is { Length: > 0 }) { problems.Add("Merge: " + mergeFehler); }

                var schlüssel = tbl.UniqueValues.FirstOrDefault()?.KeyName;

                BestandProtokollieren("nach Merge", tbl, prot);

                var saveFehler = TableAccess.SaveAndWait(tbl);

                if (saveFehler is { Length: > 0 }) { problems.Add("Speichern: " + saveFehler); }

                JournalDumpen(dir, prot);
                tbl.Dispose();

                var tblNeu = TableAccess.LoadExisting(mainFile, problems);

                if (tblNeu is null) {
                    problems.Add("Nachladen fehlgeschlagen");
                } else {
                    BestandProtokollieren("nach Nachladen", tblNeu, prot);

                    if (tblNeu.UniqueValues.Count != 1) { problems.Add("Definitionsanzahl nach Nachladen falsch: " + tblNeu.UniqueValues.Count + " (erwartet 1)"); }

                    var uvd = tblNeu.UniqueValues.FirstOrDefault();

                    if (uvd is null || uvd.KeyColumns.Count < 2) { problems.Add("Spalten der Definition nach Nachladen verloren"); }

                    // Der feste Schlüssel muss den Neustart unverändert überstehen.
                    if (!string.Equals(uvd?.KeyName, schlüssel, StringComparison.Ordinal)) { problems.Add("Schlüssel geändert: '" + schlüssel + "' -> '" + uvd?.KeyName + "'"); }

                    tblNeu.Dispose();
                }

                foreach (var zeile in prot) { Console.WriteLine(zeile); }

                if (problems is { Count: > 0 }) { Assert.Fail((mitChunk ? "MIT" : "OHNE") + " Chunk-Spalte: " + string.Join(" | ", problems) + "\r\nOrdner: " + dir); }
            } finally {
                // Ordner bei Fehlschlag behalten (Fehleranalyse), sonst räumen.
                if (problems is { Count: > 0 }) { Console.WriteLine("ORDNER BEHALTEN: " + dir); } else { try { Directory.Delete(dir, true); } catch { } }
            }
        }
    }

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
            if (tbl is not { } tfn) {
                problems.Add("Tabelle konnte nicht geladen werden: " + (tbl?.GetType().Name ?? "null"));
                ProtokollAusgeben(prot, problems);
                Assert.Fail("Simulation kann nicht starten: Tabelle nicht geladen");
                return;
            }

            BestandProtokollieren("nach Laden", tfn, prot);

            var bestandVorher = tfn.UniqueValues.Count;
            List<string> neueSpaltenNamen = [];

            // Neue Unique-Definition über zwei vorhandene Nicht-System-Spalten anlegen
            var spalten = tfn.Column.Where(c => c is { IsDisposed: false } && !c.IsSystemColumn() && c != tfn.Column.ChunkValueColumn).ToList();
            if (spalten.Count < 2) {
                problems.Add("Zu viele wenige Spalten für den Unique-Test: " + spalten.Count);
            } else {
                var neu = new UniqueValueDefinition(tfn, [spalten[0], spalten[1]]);
                neueSpaltenNamen = neu.KeyColumns.Select(s => s.KeyName).ToList();
                prot.Add("Neue Definition: '" + neu.KeyName + "' über [" + string.Join(";", neueSpaltenNamen) + "]");

                _ = tfn.UniqueValues.Add(neu);

                BestandProtokollieren("nach Anlage", tfn, prot);

                var saveFehler = TableAccess.SaveAndWait(tfn);
                if (saveFehler is { Length: > 0 }) { problems.Add("Speichern: " + saveFehler); }

                JournalDumpen(Path.GetDirectoryName(arbeitsKopie)!, prot);
            }

            tbl.Dispose();

            // Nachladen: Überlebt der ganze Unique-Bestand einen frischen Ladevorgang?
            var tblNeu = TableAccess.LoadExisting(arbeitsKopie, problems);
            if (tblNeu is not { } tfnNeu) {
                problems.Add("Nachladen fehlgeschlagen: " + (tblNeu?.GetType().Name ?? "null"));
            } else {
                BestandProtokollieren("nach Nachladen", tfnNeu, prot);

                // Jede Definition muss unter ihrem eigenen Schlüssel in der Ablage liegen.
                foreach (var uvd in tfnNeu.UniqueValues) {
                    if (tfnNeu.UniqueValues.GetByKey(uvd.KeyName) != uvd) {
                        problems.Add("ABLAGE VERALTET nach Nachladen: '" + uvd.KeyName + "' ist nicht unter diesem Schlüssel erreichbar");
                    }
                }

                // Die neue Definition muss überlebt haben; Repair nimmt je Definition die
                // Chunk-Spalte auf, daher relativ zum Bestand vor der Anlage prüfen.
                if (tfnNeu.UniqueValues.Count != bestandVorher + 1) { problems.Add("Definitionsanzahl nach Nachladen falsch: " + tfnNeu.UniqueValues.Count + " (erwartet " + (bestandVorher + 1) + ")"); }

                var wiederDa = neueSpaltenNamen.Count > 0 ? tfnNeu.UniqueValues.FirstOrDefault(uvd => neueSpaltenNamen.All(name => uvd.KeyColumns.Any(c => string.Equals(c.KeyName, name, StringComparison.OrdinalIgnoreCase)))) : null;
                if (wiederDa is null) { problems.Add("NEUE DEFINITION VERLOREN: Die Definition über [" + string.Join(";", neueSpaltenNamen) + "] fehlt nach dem Nachladen"); }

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
            if (tbl is not { } tfn) {
                problems.Add("Tabelle konnte nicht geladen werden");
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
            _ = tfn.UniqueValues.Add(neu);
            BestandProtokollieren("nach Anlage (ohne Save)", tfn, prot);

            // Beenden OHNE Speichern — das Journal allein trägt die Änderung.
            tbl.Dispose();

            JournalDumpen(Path.GetDirectoryName(arbeitsKopie)!, prot);

            // Neustart
            var tblNeu = TableAccess.LoadExisting(arbeitsKopie, problems);
            if (tblNeu is not { } tfnNeu) {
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
            if (tbl is not { } tfn) {
                problems.Add("Tabelle konnte nicht geladen werden: " + (tbl?.GetType().Name ?? "null"));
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

        var ordner = @"D:\01_Data\Desktop\Test - Kopie\test_baugruppen2\_Head";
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
    private static void BestandProtokollieren(string phase, Table tfn, List<string> prot) {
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
    /// Dumpet alle Journal-Dateien (*.frg) des Arbeitsordners — inklusive der
    /// Daten-Ordner, denn je Benutzer wird eine eigene Journal-Datei geführt.
    /// </summary>
    private static void JournalDumpen(string arbeitsOrdner, List<string> prot) {
        if (!Directory.Exists(arbeitsOrdner)) { return; }

        foreach (var datei in Directory.GetFiles(arbeitsOrdner, "*.frg", SearchOption.AllDirectories).Order()) {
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
