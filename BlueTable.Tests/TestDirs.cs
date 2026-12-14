// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.Globalization;
using System.IO;

namespace BlueTable.Tests;

/// <summary>
/// Verwaltet die Test-Ordner unter Windows-Temp; je Lauf und Layout ein eigener Unterordner.
/// </summary>
public static class TestDirs {

    #region Methods

    /// <summary>
    /// Legt einen neuen, eindeutigen Test-Ordner unter Windows-Temp an.
    /// </summary>
    public static string NewLayoutFolder(string layoutName) {
        var root = Path.Combine(Path.GetTempPath(), "BlueTableRoundtripTests");
        _ = Directory.CreateDirectory(root);

        var dir = Path.Combine(root, layoutName + "_" + DateTime.UtcNow.ToString("yyyy-MM-dd_HH-mm-ss-fff", CultureInfo.InvariantCulture));
        _ = Directory.CreateDirectory(dir);
        return dir;
    }

    /// <summary>
    /// Sucht die Testdaten-Hauptdatei über die Repo-Wurzel; der Umgebungspfad TESTXXX_KONV geht vor.
    /// Fehlen die lokalen Testdaten, wird der Test als inkonklusiv gemeldet und leer geliefert.
    /// </summary>
    public static string HauptDateiFinden(List<string> problems) {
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
    /// Kopiert eine Testdaten-Hauptdatei samt Daten-Ordner in eine frische Arbeitskopie im Temp-Ordner;
    /// liefert den Pfad der Kopie oder leer bei Fehlschlag. Tests arbeiten nie direkt auf den Originalen.
    /// </summary>
    public static string ArbeitsKopieErstellen(string quelle, List<string> prot, List<string> problems) {
        var zielOrdner = Path.Combine(Path.GetTempPath(), "BlueTableTests", "Testdaten_" + DateTime.UtcNow.Ticks);
        var zielDatei = Path.Combine(zielOrdner, Path.GetFileName(quelle));

        try {
            _ = Directory.CreateDirectory(zielOrdner);
            File.Copy(quelle, zielDatei);

            var quellVerz = Path.GetDirectoryName(quelle);

            if (quellVerz is { Length: > 0 }) {
                var quellOrdner = Path.Combine(quellVerz, Path.GetFileNameWithoutExtension(quelle));

                if (Directory.Exists(quellOrdner)) {
                    foreach (var datei in Directory.GetFiles(quellOrdner, "*", SearchOption.AllDirectories)) {
                        var relativ = datei[quellOrdner.Length..].TrimStart(Path.DirectorySeparatorChar);
                        var ziel = Path.Combine(zielOrdner, Path.GetFileNameWithoutExtension(quelle), relativ);
                        var zielVerz = Path.GetDirectoryName(ziel);

                        if (zielVerz is { Length: > 0 }) { _ = Directory.CreateDirectory(zielVerz); }

                        File.Copy(datei, ziel);
                    }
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
    /// True, wenn die Test-Ordner behalten werden sollen (Umgebungsvariable RTTEST_KEEP gesetzt).
    /// </summary>
    public static bool KeepRequested() {
        var value = Environment.GetEnvironmentVariable("RTTEST_KEEP");
        return value is { Length: > 0 };
    }

    /// <summary>
    /// Löscht den Test-Ordner; ein Fehlschlag wird ignoriert, weil Temp-Daten den Test nicht scheitern lassen dürfen.
    /// </summary>
    public static void TryDeleteFolder(string dir) {
        try {
            _ = IO.DeleteDir(dir, false);
        } catch {
            // Temp-Daten: Das Löschen darf den Test nicht scheitern lassen.
        }
    }

    #endregion
}
