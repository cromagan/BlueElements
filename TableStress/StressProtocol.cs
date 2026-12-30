// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.IO;
using System.Threading;

namespace TableStress;

/// <summary>
/// Protokolliert je Benutzer die Aktionen, Warnungen und Fehler im temporären Stress-Ordner.
/// </summary>
public sealed class StressProtocol : IDisposable {

    #region Fields

    private static readonly UTF8Encoding Utf8Bom = new(true);

    private readonly object locker = new();

    private readonly StreamWriter writer;

    private string lastMeldung = string.Empty;

    private int meldungRepeat;

    #endregion

    #region Constructors

    private StressProtocol(string fullPath) {
        FullPath = fullPath;

        // Freigabe für gleichzeitige Leser und den Watchdog-Anhang: Die Datei bleibt
        // für den ganzen Lauf offen, der Watchdog hängt seine Zeile per eigenem Handle an.
        var stream = new FileStream(fullPath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        writer = new StreamWriter(stream, Utf8Bom) { AutoFlush = true };
    }

    #endregion

    #region Properties

    public string FullPath { get; }

    public bool HasErrors { get; private set; }

    public string Name => Path.GetFileName(FullPath);

    #endregion

    #region Methods

    /// <summary>
    /// Hängt eine Watchdog-Zeile an, ohne das Protokoll offen zu halten. Die Datei
    /// wird mit Freigabe für gleichzeitige Leser/Schreiber geöffnet — der Stresstest
    /// hält sie während des gesamten Laufs offen, ein normales Append würde sonst
    /// an der Freigabe-Sperre scheitern und die Zeile verlieren.
    /// </summary>
    public static void AppendWatchdog(string protocolFile, string detail) {
        var line = $"{Path.GetFileName(protocolFile)}|{DateTime.Now:HH:mm:ss.fff}|WATCHDOG|{detail}";

        for (var attempt = 0; attempt < 5; attempt++) {
            try {
                using var stream = new FileStream(protocolFile, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                using var zeile = new StreamWriter(stream, Utf8Bom) { AutoFlush = true };
                zeile.Write(line + "\r\n");
                return;
            } catch (IOException) {
                // Der Stresstest schreibt noch — kurz warten und erneut versuchen.
                Thread.Sleep(250);
            } catch {
                // Ein gesperrtes Protokoll darf den Watchdog nicht abbrechen.
                return;
            }
        }
    }

    /// <summary>
    /// Erstellt das Protokoll im Stress-Ordner des Temp-Bereichs und leitet die Develop-Meldungen dorthin um.
    /// </summary>
    public static StressProtocol Create(string user) {
        var dir = Program.StressOrdner();
        var name = $"{user}-{DateTime.Now:HH-mm-ss}";
        if (IO.FileExists(Path.Combine(dir, name + ".txt")) || IO.FileExists(Path.Combine(dir, $"Trace-{name}.html"))) {
            name += $"-{DateTime.Now:fff}";
        }

        var p = new StressProtocol(Path.Combine(dir, name + ".txt"));
        var traceFile = Path.Combine(dir, $"Trace-{name}.html");
        // Das Startprotokoll beenden und auch einen fehlerfreien Lauf vollständig dokumentieren.
        Develop.TraceLogging_Start(traceFile, false);
        p.Write("DEBUGLOG", traceFile);
        Develop.MessageDG += p.OnDevelopMessage;
        return p;
    }

    public void Dispose() {
        Develop.MessageDG -= OnDevelopMessage;
        lock (locker) {
            FlushRepeatedMeldung();
            writer.Dispose();
        }
        Develop.TraceLogging_End();
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Schreibt die Anzahl der unterdrückten Wiederholungen der letzten Meldung.
    /// </summary>
    private void FlushRepeatedMeldung() {
        if (meldungRepeat <= 0) { return; }
        Write("MELDUNG", $"{lastMeldung} — weitere identische Meldungen unterdrückt: {meldungRepeat}");
        meldungRepeat = 0;
    }

    /// <summary>
    /// Erkennt auch als Info gemeldete Fehler der Komplettierung und der Skriptausführung.
    /// </summary>
    internal static bool IstProblem(ErrorType type, string message) =>
        type <= ErrorType.Warning || type == ErrorType.Info && (
            message.StartsWith("Komplettierung fehlgeschlagen:", StringComparison.Ordinal) ||
            message.StartsWith("Skript-Fehler:", StringComparison.Ordinal) ||
            message.StartsWith("Tabelle ", StringComparison.Ordinal) && message.Contains(" wird eingefroren:", StringComparison.Ordinal));

    /// <summary>
    /// Protokolliert Probleme und fasst direkt aufeinanderfolgende Wiederholungen zusammen.
    /// </summary>
    private void OnDevelopMessage(ErrorType type, object? reference, ImageCode symbol, string message) {
        _ = reference;
        _ = symbol;
        if (!IstProblem(type, message)) { return; }

        lock (locker) {
            var text = $"{type}: {OneLine(message)}";

            if (text == lastMeldung) {
                meldungRepeat++;
                return;
            }

            FlushRepeatedMeldung();
            lastMeldung = text;
            Write("MELDUNG", text);
        }
    }

    /// <summary>
    /// Ersetzt Zeilenumbrüche, damit eine Meldung eine Protokollzeile bleibt.
    /// </summary>
    internal static string OneLine(string text) => text.Replace("\r\n", " / ").Replace('\r', ' ').Replace('\n', ' ');

    /// <summary>
    /// Schreibt eine Aktions-Zeile: Protokollname|Uhrzeit|Aktion|Detail. Zeilenumbrüche
    /// im Detail werden ersetzt, damit jede Protokollzeile dem Format entspricht.
    /// </summary>
    public void Write(string aktion, string detail) {
        var line = $"{Name}|{DateTime.Now:HH:mm:ss.fff}|{aktion}|{OneLine(detail)}";

        lock (locker) {
            if (aktion is "FEHLER" or "MELDUNG" or "UNBEKANNT" || detail.Contains("FEHLER:", StringComparison.Ordinal)) {
                HasErrors = true;
            }

            try {
                writer.WriteLine(line);
            } catch (Exception ex) {
                HasErrors = true;
                // Ein volles oder gesperrtes Protokoll darf den Stresstest nicht abbrechen —
                // der Schreibfehler wird aber sichtbar gemacht und per Direktzugriff umgangen.
                try {
                    File.AppendAllText(FullPath, line + "\r\n", Utf8Bom);
                    Console.Error.WriteLine($"Protokoll umgeleitet: {ex.GetType().Name} {ex.Message}");
                } catch (Exception ex2) {
                    Console.Error.WriteLine($"Protokoll-Schreibfehler: {ex.GetType().Name} {ex.Message} / Fallback: {ex2.GetType().Name} {ex2.Message}");
                }
            }
        }

        Console.Out.WriteLine(line);
    }

    #endregion
}
