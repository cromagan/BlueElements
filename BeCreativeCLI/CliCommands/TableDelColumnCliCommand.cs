// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

namespace BeCreativeCLI.CliCommands;

/// <summary>
/// Tabellen: Löscht eine Spalte permanent (nur mit dem CLI-Recht 'Delete column'); Systemspalten sind geschützt.
/// </summary>
public class TableDelColumnCliCommand : CliCommand {

    #region Properties

    public override string Command => "table-delcolumn";
    public override List<string> Options => ["password"];
    public override string Syntax => "bcr table-delcolumn <tabelle> <spaltenname> [--password <kennwort>]";

    public override string? HelpDetails => "Systemspalten (SYS_*) können nicht gelöscht werden; stdout nennt den Key der gelöschten Spalte.";

    #endregion

    #region Methods

    public override int DoIt(CliArgs args) {
        if (args.PositionalCount != 2) {
            return UsageError($"Erwartet werden 2 Positionsargumente (<tabelle> <spaltenname>), erhalten: {args.PositionalCount}.");
        }

        var name = args[1] ?? string.Empty;

        var tbl = LoadTable(args);

        if (tbl is null) { return 1; }

        // Die CLI vergleicht ausschließlich die CLI-Rechte der Tabelle.
        var rightProblem = RightProblem(tbl, CliRights.DeleteColumn);

        if (rightProblem is not null) {
            Console.Error.WriteLine(rightProblem);
            return 1;
        }

        var column = tbl.Column[name];

        if (column is not { IsDisposed: false }) {
            Console.Error.WriteLine("Spalte nicht gefunden: " + name);
            return 1;
        }

        // Headless gibt es keinen Sicherheitsdialog: Systemspalten niemals löschen.
        if (column.IsSystemColumn()) {
            Console.Error.WriteLine("Systemspalte " + column.KeyName + " kann nicht gelöscht werden.");
            return 1;
        }

        // Erst nach allen Prüfungen den Fragment-Writer öffnen: Früh gescheiterte
        // Aufrufe sollen keine leere Fortsetzung mit EOF an die Fragment-Datei hängen.
        var fragmentProblem = FragmentEditProblem(tbl);

        if (fragmentProblem is not null) {
            Console.Error.WriteLine(fragmentProblem);
            return 2;
        }

        var removeResult = tbl.Column.Remove(column);
        if (removeResult.IsFailed) {
            Console.Error.WriteLine("Spalte konnte nicht gelöscht werden: " + column.KeyName + " (" + removeResult.FailedReason + ")");
            return 1;
        }

        Console.Out.WriteLine("Spalte gelöscht: " + column.KeyName);
        return SaveTable(tbl);
    }

    #endregion
}