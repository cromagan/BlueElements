// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.IO;

namespace BlueTable.Tests;

/// <summary>
/// Simulation auf echten Testdaten: Ändert einen Wert an einer Zeile von
/// Testxxx_Konv/test_baugruppen2.btb, speichert und prüft, ob die Änderung
/// die Chunk-Dateien und das Nachladen überlebt. Die Speicher-Blockade wird
/// per Develop.Diagnose (DiagFlag) und einem Vorher/Nachher-Datei-Inventar
/// sichtbar gemacht.
/// </summary>
[TestClass]
public class Baugruppen2ChunkSimulation {

    #region Simulation

    /// <summary>
    /// Lädt test_baugruppen2.btb, ändert einen Zellwert (eigene Diagnose-Spalte),
    /// speichert und lädt neu. Erwartet wird: Neue .frg-Journal-Datei, unveränderte
    /// .chk-Chunk-Dateien und der Wert nach dem Nachladen wieder auffindbar.
    /// </summary>
    [TestMethod]
    public void ChunkAenderungSpeichernUndNachladen() {
        Develop.DiagFlag = true;

        var problems = new List<string>();
        var prot = new List<string>();

        var mainFile = HauptDateiFinden(problems);
        if (mainFile.Length == 0) {
            ProtokollAusgeben(prot, problems);
            Assert.Fail("Simulation kann nicht starten: " + string.Join(" | ", problems));
            return;
        }

        var arbeitsOrdner = ArbeitsOrdnerVon(mainFile);
        prot.Add("Hauptdatei: " + mainFile);

        var vorher = Inventar(arbeitsOrdner);
        prot.Add("Inventar vorher: " + vorher.Count + " Dateien");

        var tbl = TableAccess.LoadExisting(mainFile, problems);
        if (tbl is not { } tfn) {
            problems.Add("Tabelle konnte nicht geladen werden: " + (tbl?.GetType().Name ?? "null"));
            ProtokollAusgeben(prot, problems);
            Assert.Fail("Simulation kann nicht starten: Tabelle nicht geladen");
            return;
        }

        ZustandProtokollieren("nach Laden", tfn, arbeitsOrdner, prot);

        // Eigenen Diagnose-Wert an der ersten Zeile setzen — unkritisch für
        // Unique-Keys und eindeutig nachweisbar.
        var zeilen = tbl.Row.ToArray();
        prot.Add("Zeilen geladen: " + zeilen.Length);
        if (zeilen.Length == 0) {
            problems.Add("Keine Zeilen geladen — Simulation ohne Änderung beendet");
            tbl.Dispose();
            ProtokollAusgeben(prot, problems);
            Assert.Fail("Simulation kann nicht starten: Keine Zeilen");
            return;
        }

        var diagSpalte = DiagSpalteBesorgen(tfn, prot);
        if (diagSpalte is not { IsDisposed: false } zielSpalte) {
            problems.Add("Diagnose-Spalte konnte nicht angelegt werden");
            tbl.Dispose();
            ProtokollAusgeben(prot, problems);
            Assert.Fail("Simulation kann nicht starten: Keine Diagnose-Spalte");
            return;
        }

        var zeile = zeilen[0];
        var zeilenKey = zeile.KeyName;
        var neuerWert = "SIMU-" + DateTime.UtcNow.Ticks.ToString1();
        var alterWert = zeile.CellGetString(zielSpalte);
        var setFehler = zeile.CellSet(zielSpalte, neuerWert, "Agent-Simulation: Chunk-Änderung");
        if (setFehler is { Length: > 0 }) { problems.Add("CellSet fehlgeschlagen: " + setFehler); }
        prot.Add($"Änderung: Zeile='{zeilenKey}' Spalte='{zielSpalte.KeyName}' alt='{alterWert}' neu='{neuerWert}'");

        ZustandProtokollieren("nach Änderung", tfn, arbeitsOrdner, prot);

        var saveFehler = TableAccess.SaveAndWait(tfn);
        if (saveFehler is { Length: > 0 }) { problems.Add("Speichern: " + saveFehler); }

        ZustandProtokollieren("nach Speichern", tfn, arbeitsOrdner, prot);

        var nachher = Inventar(arbeitsOrdner);
        InventarDiff("Speichern", vorher, nachher, prot);

        tbl.Dispose();

        // Nachladen: Überlebt die Änderung einen frischen Ladevorgang?
        var tblNeu = TableAccess.LoadExisting(mainFile, problems);
        if (tblNeu is not { } tfnNeu) {
            problems.Add("Nachladen fehlgeschlagen: " + (tblNeu?.GetType().Name ?? "null"));
        } else {
            ZustandProtokollieren("nach Nachladen", tfnNeu, arbeitsOrdner, prot);

            var zeilenNeu = tfnNeu.Row.ToArray();
            prot.Add("Zeilen nach Nachladen: " + zeilenNeu.Length);

            var spalteNeu = tfnNeu.Column["SIMU_DIAG"];
            var treffer = 0;
            var korrekt = 0;
            foreach (var dieseZeile in zeilenNeu) {
                if (!string.Equals(dieseZeile.KeyName, zeilenKey, StringComparison.OrdinalIgnoreCase)) { continue; }
                treffer++;
                if (spalteNeu is { IsDisposed: false } s2 && string.Equals(dieseZeile.CellGetString(s2), neuerWert, StringComparison.Ordinal)) { korrekt++; }
            }

            prot.Add($"Zeile '{zeilenKey}' nach Nachladen: Treffer={treffer} mit korrektem Wert={korrekt}");

            if (treffer == 0) {
                problems.Add("ÄNDERUNG VERLOREN: Zeile ist nach dem Nachladen weg (" + zeilenKey + ")");
            } else if (spalteNeu is not { IsDisposed: false }) {
                problems.Add("ÄNDERUNG VERLOREN: Spalte SIMU_DIAG ist nach dem Nachladen weg");
            } else if (korrekt == 0) {
                problems.Add("ÄNDERUNG VERLOREN: Wert '" + neuerWert + "' ist nach dem Nachladen weg (Treffer=" + treffer + ")");
            }
            if (treffer > 1) { prot.Add("HINWEIS: Zeile existiert nach Nachladen " + treffer + "× (mögliche Doppel aus Chunk- und Kopf-Bestand)"); }

            tblNeu.Dispose();
        }

        InventarDiff("Nachladen", nachher, Inventar(arbeitsOrdner), prot);

        ProtokollAusgeben(prot, problems);
        Assert.IsTrue(problems.Count == 0, "Simulation fand Probleme: " + string.Join(" | ", problems));
    }

    #endregion

    #region Protokoll-Helfer

    /// <summary>
    /// Sucht die Testdaten-Hauptdatei über die Repo-Wurzel; der Umgebungspfad TESTXXX_KONV geht vor.
    /// Fehlen die lokalen Testdaten, wird der Diagnose-Test als inkonklusiv gemeldet statt als Fehler.
    /// </summary>
    private static string HauptDateiFinden(List<string> problems) {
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
    /// Ermittelt den Arbeitsordner (Chunk-Ordner) zur Hauptdatei.
    /// </summary>
    private static string ArbeitsOrdnerVon(string mainFile) {
        var dir = Path.GetDirectoryName(mainFile);
        if (dir is not { Length: > 0 }) { return string.Empty; }
        return Path.Combine(dir, Path.GetFileNameWithoutExtension(mainFile));
    }

    /// <summary>
    /// Legt die Diagnose-Spalte an bzw. holt sie, wenn sie existiert.
    /// </summary>
    private static ColumnItem? DiagSpalteBesorgen(Table tfn, List<string> prot) {
        var spalte = tfn.Column["SIMU_DIAG"];
        if (spalte is { IsDisposed: false }) { return spalte; }

        spalte = tfn.Column.Add("SIMU_DIAG", "Simu Diag", null, string.Empty);
        if (spalte is { IsDisposed: false }) { prot.Add("Spalte SIMU_DIAG neu angelegt"); }
        return spalte;
    }

    /// <summary>
    /// Schreibt den Speicherzustand der Datei-Verwaltung ins Protokoll.
    /// </summary>
    private static void ZustandProtokollieren(string phase, Table tfn, string arbeitsOrdner, List<string> prot) {
        var frg = Directory.Exists(arbeitsOrdner) ? Directory.GetFiles(arbeitsOrdner, "*.frg", SearchOption.TopDirectoryOnly).Length : 0;
        var snp = Directory.Exists(arbeitsOrdner) ? Directory.GetFiles(arbeitsOrdner, "*.snp", SearchOption.TopDirectoryOnly).Length : 0;
        var chunkSpalte = tfn.Column.ChunkValueColumn;

        prot.Add($"Zustand {phase}: SaveRequired={tfn.Saveable?.SaveRequired ?? false} InitialSavePending={tfn.Saveable?.InitialSavePending ?? false}"
            + $" MainLoadDone={tfn.Saveable?.MainLoadDone ?? false} ChunkPathCount={tfn.Saveable?.ChunkPath.Count ?? 0}"
            + $" ChunkSpalte={(chunkSpalte is { IsDisposed: false } cs ? cs.KeyName : "KEINE")} Journal(frg)={frg} Snapshots(snp)={snp}"
            + (tfn.Saveable?.FrozenReason is { Length: > 0 } frozen ? " FREEZE=" + frozen : string.Empty));
    }

    /// <summary>
    /// Liefert Einträge "Relativpfad|Größe|LastWriteTimeUtc" aller Dateien unter dem Ordner.
    /// </summary>
    private static List<string> Inventar(string ordner) {
        var liste = new List<string>();
        if (ordner is not { Length: > 0 } basis || !Directory.Exists(basis)) { return liste; }

        foreach (var datei in Directory.GetFiles(basis, "*", SearchOption.AllDirectories)) {
            var info = new FileInfo(datei);
            liste.Add(info.FullName[basis.Length..].ToLowerInvariant() + "|" + info.Length + "|" + info.LastWriteTimeUtc.Ticks);
        }

        liste.Sort(StringComparer.Ordinal);
        return liste;
    }

    /// <summary>
    /// Vergleicht zwei Inventare und schreibt Neu/Geändert/Weg ins Protokoll.
    /// </summary>
    private static void InventarDiff(string phase, List<string> vorher, List<string> nachher, List<string> prot) {
        var alt = InventarMap(vorher);
        var neu = InventarMap(nachher);
        var neuDazu = 0;
        var geaendert = 0;
        var chkGeaendert = 0;
        var weg = 0;
        var detailCount = 0;

        foreach (var paar in neu) {
            if (!alt.TryGetValue(paar.Key, out var alterEintrag)) {
                neuDazu++;
                if (detailCount++ < 12) { prot.Add("  NEU " + paar.Key + " -> " + paar.Value); }
            } else if (!string.Equals(alterEintrag, paar.Value, StringComparison.Ordinal)) {
                geaendert++;
                if (paar.Key.EndsWith(".chk", StringComparison.Ordinal)) { chkGeaendert++; }
                if (detailCount++ < 24) { prot.Add("  GEAENDERT " + paar.Key); }
            }
        }

        foreach (var schlüssel in alt.Keys) {
            if (!neu.ContainsKey(schlüssel)) { weg++; }
        }

        prot.Add($"Inventar {phase}: neu={neuDazu} geändert={geaendert} (davon .chk={chkGeaendert}) weg={weg}");
    }

    /// <summary>
    /// Gruppiert Inventar-Einträge nach Relativpfad.
    /// </summary>
    private static Dictionary<string, string> InventarMap(List<string> inventar) {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var eintrag in inventar) {
            var trenner = eintrag.IndexOf('|', StringComparison.Ordinal);
            if (trenner > 0) { map[eintrag[..trenner]] = eintrag; }
        }
        return map;
    }

    /// <summary>
    /// Gibt das Protokoll auf die Test-Ausgabe und in die Diagnose-Datei aus.
    /// </summary>
    private static void ProtokollAusgeben(List<string> prot, List<string> problems) {
        Console.WriteLine("==== Baugruppen2-Simulation ====");
        foreach (var zeile in prot) { Console.WriteLine(zeile); }
        foreach (var problem in problems) { Console.WriteLine("PROBLEM: " + problem); }

        Develop.Diagnose("Baugruppen2Simu", "Protokoll: " + string.Join(" ;; ", prot));
        if (problems.Count > 0) {
            Develop.Diagnose("Baugruppen2Simu", "Probleme: " + string.Join(" ;; ", problems));
        }
    }

    #endregion
}
