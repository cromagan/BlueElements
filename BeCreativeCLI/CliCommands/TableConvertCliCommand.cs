// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

namespace BeCreativeCLI.CliCommands;

/// <summary>
/// Tabellen: Konvertiert Legacy-Tabellen (.bdb/.nbdb/.mbdb/.tblh) ins neue Format (.btb) —
/// eine einzelne Datei oder alle in einem Verzeichnis (rekursiv).
/// </summary>
public class TableConvertCliCommand : CliCommand {

    #region Properties

    public override string Command => "table-convert";

    public override string? HelpDetails =>
            "Konvertiert direkt an den Pfaden: der Verzeichnis-Baum läuft in einem einzigen " +
            "Durchlauf — je Ordner genau ein Auslesen, die Unterordner in zufälliger Reihenfolge; " +
            "bereits vorhandene Zieldateien werden übersprungen — der Lauf ist fortsetzbar. " +
            "Erfolgreich konvertierte Original-Dateien werden gelöscht. " +
            "Beispiel: bcr table-convert C:\\Tabellen";

    public override string Syntax => "bcr table-convert <tabelle-oder-verzeichnis>";

    #endregion

    #region Methods

    public override int DoIt(CliArgs args) {
        if (args.PositionalCount != 1) {
            return UsageError($"Erwartet wird 1 Positionsargument (<tabelle-oder-verzeichnis>), erhalten: {args.PositionalCount}.");
        }

        var path = args[0] ?? string.Empty;

        var fehler = 0;
        var tabellen = 0;

        if (FileExists(path)) {
            if (!TableFileConverter.LegacySuffixes.Contains(path.FileSuffix(), StringComparer.OrdinalIgnoreCase)) {
                Console.Error.WriteLine("Keine Legacy-Tabelle (Endung '" + path.FileSuffix() + "'): " + path);
                return 2;
            }

            tabellen = 1;

            // Einzelne Tabelle: Kopf, Chunk-Ordner und Abschluss direkt nacheinander.
            var result = TableFileConverter.ConvertTableHead(path);
            Console.Out.WriteLine(path.FileNameWithSuffix() + ": " + result);

            if (result.StartsWith("Fehler", StringComparison.Ordinal)) {
                fehler = 1;
            } else {
                var (_, chunkFehler) = TableFileConverter.ConvertTableChunks(path, l => Console.Out.WriteLine("  " + l), null, null);

                if (chunkFehler) {
                    fehler = 1;
                } else if (FileExists(path)) {
                    _ = TableFileConverter.TryFinishTable(path, l => Console.Out.WriteLine("  " + l));
                }
            }
        } else if (DirectoryExists(path)) {
            // Kompletter Verzeichnis-Baum in einem Durchlauf: je Ordner genau ein
            // Auslesen, die Unterordner in zufälliger Reihenfolge.
            var (_, laufTabellen, laufFehler) = TableFileConverter.ConvertFolder(path, l => Console.Out.WriteLine(l), null, null);
            tabellen = laufTabellen;
            fehler = laufFehler;
        } else {
            Console.Error.WriteLine("Pfad nicht gefunden: " + path);
            return 2;
        }

        if (fehler > 0) {
            Console.Error.WriteLine("Konvertierung mit Fehlern: " + fehler.ToString1() + " Fehler in " + tabellen.ToString1() + " Tabellen");
            return 1;
        }

        Console.Out.WriteLine("Konvertiert: " + tabellen.ToString1() + " Tabellen");
        return 0;
    }

    #endregion
}
