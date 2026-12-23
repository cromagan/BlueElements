// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

namespace BeCreativeCLI.CliCommands;

/// <summary>Prüft den aktuellen Skripttext unabhängig von einer gespeicherten Fehlermeldung.</summary>
public class TableRecheckCliCommand : CliCommand {

    public override string Command => "table-recheck";
    public override List<string> Options => ["password"];
    public override string Syntax => "bcr table-recheck <tabelle> <skript> [refresh|stdin] [--password <kennwort>]";

    public override string? HelpDetails =>
        "Ohne Zusatz wird nur geprüft. refresh hebt nach erfolgreicher Prüfung die gespeicherte Fehlermarkierung auf. " +
        "stdin ersetzt den Text durch die geprüfte UTF-8-Eingabe. Beide Änderungen verlangen 'Edit script'. " +
        "Zum Ausführen danach table-script <tabelle> execute <skript> verwenden.\n" +
        "Beispiel: bcr table-recheck Lager.btb \"Preis berechnen\"";

    public override bool IsReadOnly(CliArgs args) => args.PositionalCount == 2;

    public override int DoIt(CliArgs args) {
        var action = args[2]?.ToUpperInvariant();
        if (args.PositionalCount is < 2 or > 3 || string.IsNullOrWhiteSpace(args[1]) || action is not (null or "REFRESH" or "STDIN")) {
            return UsageError("Tabelle und Skript angeben. Zulässige Zusätze sind refresh und stdin.");
        }

        var tbl = LoadTable(args);
        if (tbl is null) { return 1; }

        if (action is not null && RightProblem(tbl, CliRights.EditScript) is { } denied) {
            Console.Error.WriteLine(denied);
            return 1;
        }

        if (tbl.EventScript.GetByKey(args[1]) is not { IsDisposed: false } script) {
            Console.Error.WriteLine("Skript nicht gefunden: " + args[1]);
            return 1;
        }

        if (script.FailedReason is { Length: > 0 } previous) {
            Out("Gespeicherter Fehler: " + previous);
        }

        var text = script.Script;
        if (action == "STDIN") {
            var (input, error) = ReadInputText("-");
            if (error is not null) { return UsageError(error); }
            text = input.ReplaceLineEndings("\r").TrimEnd();
        }

        if (string.IsNullOrWhiteSpace(text)) {
            Console.Error.WriteLine("Leerer Skripttext.");
            return 1;
        }

        // Nur die Kopie wird ohne gespeicherten Fehler geprüft. Auslöser und Zeilenbezug bleiben erhalten.
        using var candidate = new TableScriptDescription(tbl);
        if (candidate.Update(script, "Skriptprüfung") is { Length: > 0 } copyError) {
            Console.Error.WriteLine(copyError);
            return 1;
        }
        candidate.Script = text;
        candidate.FailedReason = string.Empty;
        if (candidate.ErrorReason() is { Length: > 0 } reason) {
            Console.Error.WriteLine(script.KeyName + ": " + reason);
            return 1;
        }

        Out("Prüfung bestanden: " + script.KeyName);
        if (action is null || (script.Script == text && script.FailedReason.Length == 0)) { return 0; }

        if (FragmentEditProblem(tbl) is { } fragmentError) {
            Console.Error.WriteLine(fragmentError);
            return 1;
        }

        script.Script = text;
        script.FailedReason = string.Empty;
        if (SaveTable(tbl) != 0) { return 1; }
        Out("Skript gespeichert: " + args[1]);
        return 0;
    }
}
