// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.IO;

namespace BlueTable.Tests;

/// <summary>
/// Diagnose auf echten Testdaten: Volltext der Unique-Verweigerung beim Zeilen-Anlegen
/// mit Chunk- und Unique-Spalte — AutoCorrect-Verhalten der Muss-Spalten sichtbar machen.
/// </summary>
[TestClass]
public class NeueZeileUniqueDiagnose {

    #region Methods

    /// <summary>
    /// Legt Zeilen mit Chunk- und Unique-Filter an und protokolliert jede Verweigerung im Volltext.
    /// </summary>
    [TestMethod]
    public void GenerateAndAddVolltextDiagnose() {
        var problems = new List<string>();
        var prot = new List<string>();

        var mainFile = HauptDateiFinden(problems);
        if (mainFile.Length == 0) {
            Assert.Fail("Diagnose kann nicht starten: " + string.Join(" | ", problems));
            return;
        }

        var tbl = TableAccess.LoadExisting(mainFile, problems);

        if (tbl is not TableFileNew tfn) {
            Assert.Fail("Tabelle ist kein TableFileNew");
            return;
        }

        try {
            var chunkSpalte = tfn.Column.ChunkValueColumn ?? tfn.Column["LAENGE"];
            var konfSpalte = tfn.Column["KONFIGURATION"];

            if (chunkSpalte is not { IsDisposed: false } || konfSpalte is not { IsDisposed: false } konf) {
                Assert.Fail("Chunk- oder Konfigurations-Spalte fehlt");
                return;
            }

            // AutoCorrect-Verhalten der Unique-Spalte sichtbar machen.
            var kandidat = "RTTEST-120000.000-1234";
            var korrigiert = konf.AutoCorrect(kandidat, true);
            prot.Add($"AutoCorrect('{kandidat}') → '{korrigiert}' (Länge {korrigiert.Length})");

            // Bestand einer Pool-Chunks ansehen: Welche KONFIGURATION-Werte liegen vor?
            var zeilen = tfn.Row.ToArray();
            var poolZeilen = zeilen.Where(r => !r.IsDisposed && string.Equals(r.CellGetString(chunkSpalte), "delta", StringComparison.OrdinalIgnoreCase)).ToList();
            prot.Add($"Zeilen gesamt={zeilen.Length} in Chunk delta={poolZeilen.Count}");

            foreach (var r in poolZeilen.Take(5)) {
                prot.Add($"  Key={r.KeyName} KONFIGURATION='{r.CellGetString(konf)}'");
            }

            // Der Stresstest-Pfad: GenerateAndAdd mit Chunk- und Unique-Filter.
            for (var i = 0; i < 3; i++) {
                var filter = new List<FilterItem> {
                    new(chunkSpalte, FilterType.Istgleich, "delta"),
                    new(konf, FilterType.Istgleich, korrigiert)
                };
                var opr = tfn.Row.GenerateAndAdd([.. filter], "Diagnose NeueZeile");

                if (opr.IsFailed) {
                    prot.Add($"Anlage {i + 1} FEHLGESCHLAGEN (Retryable={opr.IsRetryable}): {opr.FailedReason}");
                } else {
                    var neu = opr.Value as RowItem;
                    prot.Add($"Anlage {i + 1} ok: Key={neu?.KeyName} KONFIGURATION='{(neu is null ? "?" : neu.CellGetString(konf))}'");
                }
            }

            ProtokollAusgeben(prot, problems);

            // Die Diagnose ist grün, solange der Volltext sichtbar ist; echte
            // Bewertungen treffen die üblichen Roundtrip- und Simulationstests.
            Assert.IsEmpty(problems, "Diagnose fand Probleme: " + string.Join(" | ", problems));
        } finally {
            tfn.Dispose();
        }
    }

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
    /// Gibt das Protokoll und die Probleme auf der Test-Ausgabe aus.
    /// </summary>
    private static void ProtokollAusgeben(List<string> prot, List<string> problems) {
        Console.Out.WriteLine("=== Diagnose-Protokoll ===");

        foreach (var p in prot) { Console.Out.WriteLine(p); }

        if (problems.Count > 0) {
            Console.Out.WriteLine("=== Probleme ===");

            foreach (var p in problems) { Console.Out.WriteLine(p); }
        }
    }

    #endregion
}
