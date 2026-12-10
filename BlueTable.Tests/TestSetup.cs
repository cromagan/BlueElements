// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.Globalization;
using System.IO;

[assembly: DoNotParallelize]

namespace BlueTable.Tests;

/// <summary>
/// Initialisiert die Test-Umgebung einmal pro Assembly: Debug-Service, Benutzer und Abbruch-Regeln.
/// </summary>
[TestClass]
public static class TestSetup {

    #region Properties

    /// <summary>
    /// Eindeutiger Lauf-Kenner; Tabellen-Basisnamen tragen ihn, damit sich Läufe im Temp-Ordner nicht in die Quere kommen.
    /// </summary>
    public static string RunId { get; private set; } = string.Empty;

    #endregion

    #region Methods

    [AssemblyInitialize]
    public static void AssemblyInit(TestContext context) {
        _ = context;
        RunId = DateTime.UtcNow.ToString("HHmmssfff", CultureInfo.InvariantCulture);
        Develop.StartService();
        Develop.TraceLogging_End();
        Generic.UserName = "RTTEST";
        RowCollection.AllowProcessingAborts = false;

        // Alle Develop-Meldungen in eine Datei führen: Ein Error-Level beendet den
        // Testhost (Debugger.Break/AbortExe), bevor vstest etwas melden kann — die
        // Datei ist dann die einzige Quelle für Meldungstext und Aufrufstack.
        Develop.MessageDG += DevelopMeldungEmpfangen;

        // Edit-Sperre aus: Der Test lädt und speichert sofort in derselben Datei
        // weiter; die Multi-User-Sperre würde Row-Chunks als fremd einstufen.
        SaveableFile.EditLockSeconds = 0;
    }

    /// <summary>
    /// Schreibt eine Develop-Meldung mit Zeitstempel in die Lauf-Datei
    /// Develop-Meldungen-&lt;RunId&gt;.log im Temp-Ordner; den Stack nur ab Warnung,
    /// damit die vielen Info-Meldungen die Datei nicht fluten.
    /// </summary>
    private static void DevelopMeldungEmpfangen(ErrorType type, object? reference, ImageCode symbol, string message) {
        _ = reference;
        _ = symbol;

        try {
            var zeile = DateTime.UtcNow.ToString1() + " UTC " + type + ": " + message.Replace("\r\n", " | ").Replace("\r", " | ").Replace("\n", " | ") + Environment.NewLine;

            if (type is not ErrorType.Info and not ErrorType.DevelopInfo) {
                zeile += "    Stack: " + Environment.StackTrace.Replace("\r\n", " | ").Replace("\r", " | ").Replace("\n", " | ") + Environment.NewLine;
            }

            File.AppendAllText(Path.Combine(Path.GetTempPath(), "Develop-Meldungen-" + RunId + ".log"), zeile);
        } catch {
            // Die Protokollierung darf niemals selbst stören.
        }
    }

    #endregion
}
