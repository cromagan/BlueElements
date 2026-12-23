// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.IO;

namespace BeCreativeCLI.CliCommands;

/// <summary>
/// Speichert die vollständige Tabelle als neue .btb-Datei mit eigenem Datenordner.
/// </summary>
public class TableSaveAsCliCommand : CliCommand {

    #region Properties

    public override string Command => "table-saveas";

    public override string? HelpDetails =>
            "Zieldatei und zugehöriger Datenordner müssen neu sein. Die Kopie braucht einen anderen Tabellennamen. " +
            "Die Kopie lässt sich anschließend mit table-batch bearbeiten. " +
            "Beispiel: bcr table-saveas Lager.btb LagerNeu.btb";

    public override List<string> Options => ["password"];
    public override string Syntax => "bcr table-saveas <tabelle> <zieldatei> [--password <kennwort>]";

    #endregion

    #region Methods

    public override int DoIt(CliArgs args) {
        if (args.PositionalCount != 2) {
            return UsageError($"Erwartet werden 2 Positionsargumente (<tabelle> <zieldatei>), erhalten: {args.PositionalCount}.");
        }

        var targetPath = args[1] ?? string.Empty;
        if (!targetPath.FileSuffix().Equals(Table.SuffixMainFile, StringComparison.OrdinalIgnoreCase) ||
            !Table.IsValidTableName(targetPath.FileNameWithoutSuffix())) {
            return UsageError("Als Ziel einen gültigen Tabellennamen mit der Endung ." + Table.SuffixMainFile + " angeben.");
        }

        // Relative Ziele vor der Prüfung von Datei und Datenordner auflösen.
        try {
            targetPath = Path.GetFullPath(targetPath);
        } catch (Exception ex) when (ex is IOException or ArgumentException or NotSupportedException) {
            return UsageError("Zieldatei ungültig: " + ex.Message);
        }

        var tbl = LoadTable(args);
        if (tbl is null) { return 1; }

        var folder = Path.ChangeExtension(targetPath, null);
        if (FileExists(targetPath) || DirectoryExists(targetPath) || FileExists(folder) || DirectoryExists(folder)) {
            Console.Error.WriteLine("Zieldatei oder Datenordner bereits vorhanden: " + targetPath);
            return 1;
        }

        var opr = Table.Create(targetPath, tbl);

        if (opr.IsFailed) {
            Console.Error.WriteLine("Speichern unter fehlgeschlagen: " + opr.FailedReason);
            return 1;
        }

        Console.Out.WriteLine("Gespeichert als: " + targetPath.NormalizeFile());
        return 0;
    }

    #endregion
}