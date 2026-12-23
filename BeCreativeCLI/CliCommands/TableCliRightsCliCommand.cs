// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

namespace BeCreativeCLI.CliCommands;

/// <summary>Zeigt die CLI-Rechte einer Tabelle oder prüft die für einen Aufruf benötigten Rechte.</summary>
public class TableCliRightsCliCommand : CliCommand {

    public override string Command => "table-cli-rights";
    public override List<string> Options => ["password"];
    public override string Syntax => "bcr table-cli-rights <tabelle> [list | check <recht> ...] [--password <kennwort>]";

    public override string? HelpDetails =>
        "list gibt die gesetzten Rechte mit | getrennt aus. check prüft alle genannten Rechte (Exit 1 bei fehlender Freigabe). " +
        "Spaltenrechte und Zeilensperren werden erst beim jeweiligen Schreibbefehl geprüft. " +
        "Freigaben lassen sich in den Tabelleneigenschaften ändern.\n" +
        "Beispiel: bcr table-cli-rights Lager.btb check \"Create row\" \"Change permitted cell values\"\n" +
        "Gültige Namen: " + string.Join(" | ", CliRights.AllRights);

    public override bool IsReadOnly(CliArgs args) => true;

    public override int DoIt(CliArgs args) {
        var action = (args[1] ?? "list").ToUpperInvariant();
        if (args.PositionalCount == 0 || (action == "LIST" && args.PositionalCount > 2) ||
            (action == "CHECK" && args.PositionalCount < 3) || action is not ("LIST" or "CHECK")) {
            return UsageError("Eine Tabelle und optional list oder check mit mindestens einem Recht angeben.");
        }

        List<string> rights = [];
        for (var i = 2; i < args.PositionalCount; i++) {
            var name = args[i]?.Trim() ?? string.Empty;
            if (CliRights.Repair([name]) is not [var right]) {
                return UsageError("Unbekanntes CLI-Recht: " + name + ". Gültig: " + string.Join(" | ", CliRights.AllRights));
            }
            rights.AddIfNotExists(right);
        }

        var tbl = LoadTable(args);
        if (tbl is null) { return 1; }

        if (action == "LIST") {
            Out(string.Join("|", tbl.CliRights));
            return 0;
        }

        var result = 0;
        foreach (var right in rights) {
            if (RightProblem(tbl, right) is { } problem) {
                Console.Error.WriteLine(problem);
                result = 1;
            } else {
                Out(right);
            }
        }

        return result;
    }
}
