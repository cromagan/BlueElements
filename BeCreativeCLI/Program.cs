// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

namespace BeCreativeCLI;

internal static class Program {

    #region Methods

    [STAThread]
    private static int Main(string[] args) {
        // UTF-8 ohne BOM, damit Ausgaben in Pipes und Dateien sauber ankommen.
        try {
            Console.OutputEncoding = new UTF8Encoding(false);
        } catch {
            // Ohne nutzbare Konsole (z. B. geerbte Handles) die Standardausgabe belassen.
        }

        // Befehle mit Standardeingabe lesen UTF-8 direkt aus dem Eingabestrom.

        StartService();
        // Diagnose bei Bedarf per Umgebungsvariable zuschalten (Set BCR_DIAG=1);
        // die Ausgaben landen in Diagnose.txt neben der Exe.
        if (Environment.GetEnvironmentVariable("BCR_DIAG") is not null) { BlueBasics.ClassesStatic.Develop.DiagFlag = true; }
        // Die CLI ist kein regulärer Tabellen-Benutzer: Erlaubte Aktionen stehen als
        // CLI-Rechte (Texte) in der Tabelle und werden direkt als String verglichen.
        // Nur 'Change permitted cell values' wendet die Spalten-Rechte wie für einen
        // Benutzer an (#CLI bzw. #User: <CLI-Name>). Der Namenspräfix dient der
        // Zuordnung von Fragment-Dateien; als Benutzergruppe trägt die CLI '#CLI'.
        UserName = "CLI_" + UserName;
        UserGroup = Cli;
        MessageDG += Program_MessageDG;
        // Headless: Die CLI bearbeitet in jedem Fall alle Zeilen — kein Abbruch durch Benutzeraktivität oder Zeitlimit.
        RowCollection.AllowProcessingAborts = false;

        if (args.Length == 0) {
            Console.Error.WriteLine("BeCreative (bcr) — © 2026 Christian Peter, cp33@gmx.de");
            Console.Error.WriteLine("Kommandozeilen-Werkzeug für BeCreative-Dateien (Befehlspräfix: table-).");
            Console.Error.WriteLine();
            Console.Error.WriteLine("Benutzung: bcr <befehl> [optionen]");
            Console.Error.WriteLine("  bcr help              Listet alle verfügbaren Befehle auf.");
            Console.Error.WriteLine("  bcr help <befehl>     Zeigt Syntax, Beschreibung, Schalter und Beispiele eines Befehls.");
            Console.Error.WriteLine();
            Console.Error.WriteLine("Quellcode und Lizenz (AGPL-3.0): https://github.com/cromagan/BlueElements");
            return 2;
        }

        // Interne Befehle (Hidden) verhalten sich gesperrt wie unbekannte Befehle.
        // Die Prüfung läuft vor dem CliArgs-Parsing, damit nicht einmal ein
        // ParseError die Existenz dieser Befehle verrät.
        var devRequested = Array.Exists(args, a => a.Equals("--dev", StringComparison.OrdinalIgnoreCase));

        var cmd = CliCommand.ByName(args[0]);

        if (cmd is null || (cmd.Hidden && !devRequested)) {
            Console.Error.WriteLine($"Unbekannter Befehl: '{args[0]}' — 'bcr help' listet alle Befehle.");
            return 2;
        }

        var cliArgs = new CliArgs(args.Skip(1), cmd.Flags, cmd.Options);

        if (cliArgs.ParseError is { Length: > 0 } parseError) {
            Console.Error.WriteLine(cmd.Syntax);
            Console.Error.WriteLine(parseError);
            return 2;
        }

        // Der Prozess führt genau einen Befehl aus. Auch automatische Nacharbeiten beachten den Schreibschutz.
        if (cmd.IsReadOnly(cliArgs)) { AllReadOnly = true; }
        try {
            return cmd.DoIt(cliArgs);
        } finally {
            ReleaseTables();
        }
    }

    private static void ReleaseTables() {
        // Offene Tabellen freigeben: Der Fragment-Writer schreibt dabei den
        // EOF-Marker. Ohne diesen Schritt bleiben Fragment-Dateien ohne Abschluss
        // liegen (z. B. nach gescheitertem table-script execute), werden nie
        // fortgeführt und verhindern das Bündeln folgender Änderungen.
        if (!AllReadOnly) { RowCollection.InvalidatedRowsManager.DoAllInvalidatedRows(null, true, null); }

        foreach (var tbl in Table.AllInstances()) {
            if (tbl is not { IsDisposed: false }) { continue; }
            tbl.WaitDiskOperationFinished();
            tbl.Dispose();
        }
    }

    private static void Program_MessageDG(ErrorType type, object? reference, ImageCode symbol, string message) {
        // Info und DevelopInfo unterdrücken, nur echte Probleme auf stderr ausgeben.
        if (type > ErrorType.Warning) { return; }

        Console.Error.WriteLine(type + ": " + message);
    }

    #endregion
}