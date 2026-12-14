// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace TableStress;

internal static class Program {

    #region Methods

    [STAThread]
    private static int Main(string[] args) {
        try {
            Console.OutputEncoding = new UTF8Encoding(false);
        } catch {
            // Ohne nutzbare Konsole (z. B. geerbte Handles) die Standardausgabe belassen.
        }

        // Watchdog-Modus: gleiche exe, eigener Prozess.
        if (args.Length == 3 && args[0].Equals("--watchdog", StringComparison.OrdinalIgnoreCase)) {
            return Watchdog.RunAsWatchdog(args[1], args[2]);
        }

        if (args.Length is 2 or 3 && args[0].Equals("--verify", StringComparison.OrdinalIgnoreCase)) {
            return Verify.Run(args[1].Trim(), args.Length == 3 ? args[2].Trim() : null);
        }

        // Setup-Modus: Chunk-Spalte explizit anlegen und sofort speichern — vor einer
        // Stress-Runde, damit alle Benutzer die Spalte beim Start vorfinden.
        if (args.Length == 2 && args[0].Equals("--chunksetup", StringComparison.OrdinalIgnoreCase)) {
            return ChunkSetup(args[1].Trim());
        }

        // Skript-Reparatur: Skript-Dateien (<tabelle>.<skript>.txt) im Tabellen-Ordner
        // in die Tabelle übernehmen — für Runden, deren gespeicherte Skripte nicht
        // mehr zur aktuellen Befehlssyntax passen.
        if (args.Length == 2 && args[0].Equals("--fixscripts", StringComparison.OrdinalIgnoreCase)) {
            return FixScripts(args[1].Trim());
        }

        // Skript-Freigabe: gespeicherte Fehlerstände ausdrücklich zurücksetzen.
        // Nur als Setup-Schritt auf einer Testkopie vor einer Stress-Runde erlaubt.
        if (args.Length == 2 && args[0].Equals("--resetscripts", StringComparison.OrdinalIgnoreCase)) {
            return ResetScripts(args[1].Trim());
        }

        // Formular-Modus: Stresstest auf einer .cfo/.bcr-Datei statt auf einer Tabelle.
        if (args.Length == 3 && args[0].Equals("--formula", StringComparison.OrdinalIgnoreCase)) {
            if (!int.TryParse(args[2].Trim(), out var formelUser)) {
                Console.Error.WriteLine("Benutzung: TableStress --formula <pfad-zur-formulardatei> <usernummer>");
                return 2;
            }

            return FormulaMode(args[1].Trim(), formelUser);
        }

        // Chunk-Modus: --chunk stellt sicher, dass eine Chunk-Spalte existiert,
        // --nochunk sicher, dass keine existiert; ohne Schalter bleibt die
        // Tabelle, wie sie ist.
        var chunkModus = 0;
        List<string> restliche = [];

        foreach (var a in args) {
            if (a.Equals("--chunk", StringComparison.OrdinalIgnoreCase)) {
                chunkModus = 1;
            } else if (a.Equals("--nochunk", StringComparison.OrdinalIgnoreCase)) {
                chunkModus = -1;
            } else {
                restliche.Add(a);
            }
        }

        if (restliche.Count != 2 || !int.TryParse(restliche[1], out var userNummer)) {
            Console.Error.WriteLine("Benutzung: TableStress <pfad-zur-tabelle> <usernummer> [--chunk | --nochunk]");
            return 2;
        }

        var tablePath = restliche[0].Trim();
        if (!Path.IsPathRooted(tablePath)) { tablePath = Path.GetFullPath(tablePath); }

        Develop.StartService();

        // Das von StartService in Temp gestartete Debug-Protokoll beenden.
        Develop.TraceLogging_End();

        var user = "B" + userNummer;
        Generic.UserName = user;
        RowCollection.AllowProcessingAborts = false;
        Develop.DiagFlag = true;

        // Debug-Protokoll neu starten, im Stress-Ordner des Temp-Bereichs.
        var traceName = $"Trace-{user}-{DateTime.Now:HH-mm-ss}";
        var traceFile = Path.Combine(StressOrdner(), traceName + ".html");
        if (File.Exists(traceFile)) { traceFile = Path.Combine(StressOrdner(), $"{traceName}-{DateTime.Now:fff}.html"); }
        Develop.TraceLogging_Start(traceFile);

        // Protokoll im Stress-Ordner des Temp-Bereichs anlegen: Benutzer-Uhrzeit.txt.
        using var prot = StressProtocol.Create(user);
        prot.Write("DEBUGLOG", traceFile);
        prot.Write("START", $"Benutzer={user} Tabelle={tablePath} PID={Environment.ProcessId} EXE={Environment.ProcessPath}");

        CrashDiagnosticsRegistrieren(prot);

        var watchdog = Watchdog.Start(Environment.ProcessId, prot.FullPath);
        prot.Write("START", watchdog is null ? "Watchdog konnte nicht gestartet werden" : $"Watchdog gestartet PID={watchdog.Id}");

        try {
            var tbl = Table.Get(tablePath);

            if (tbl is not { IsDisposed: false }) {
                prot.Write("FEHLER", $"Tabelle nicht gefunden oder unbrauchbar: {tablePath}");
                return 1;
            }

            if (!BeSureUpToDateMitWiederholung(tbl, 30)) {
                prot.Write("FEHLER", $"Tabelle {tbl.KeyName} konnte nicht auf den aktuellen Stand gebracht werden");
                tbl.Dispose();
                return 1;
            }

            if (tbl.Column.Count == 0) {
                prot.Write("FEHLER", $"Tabelle {tbl.KeyName} hat keine Spalten — Kopie unvollständig, Fragment-Unterordner fehlt vermutlich");
                tbl.Dispose();
                return 1;
            }

            // Chunk-Modus prüfen: Ohne Chunk-Spalte laufen alle Zeilen als
            // Kopf-Fragmente; --nochunk verlangt genau das, --chunk die
            // umgekehrte Phase mit Chunk-Spalte.
            var chunkSpalte = tbl.Column.ChunkValueColumn;
            if (chunkSpalte is not { IsDisposed: false }) { chunkSpalte = tbl.Column["CHUNK"]; }

            if (chunkModus < 0) {
                if (chunkSpalte is { IsDisposed: false } vorhanden) {
                    prot.Write("FEHLER", $"--nochunk verlangt eine Tabelle ohne Chunk-Spalte, gefunden: {vorhanden.KeyName}");
                    tbl.Dispose();
                    return 1;
                }

                prot.Write("CHUNKSPALTE", "Keine Chunk-Spalte vorhanden (--nochunk ok)");
            } else if (chunkModus > 0) {
                if (chunkSpalte is not { IsDisposed: false }) {
                    var neueSpalte = tbl.Column.Add("CHUNK", "Chunk", null, string.Empty);

                    if (neueSpalte is { IsDisposed: false } chunkSpalteNeu) {
                        chunkSpalteNeu.Value_for_Chunk = ChunkType.ByName;
                        tbl.Column.GetSystems();
                        prot.Write("CHUNKSPALTE", "Spalte CHUNK angelegt (ChunkType.ByName)");
                    } else {
                        prot.Write("FEHLER", "--chunk: Anlegen der Spalte CHUNK fehlgeschlagen");
                        tbl.Dispose();
                        return 1;
                    }
                } else {
                    prot.Write("CHUNKSPALTE", $"Chunk-Spalte vorhanden ({chunkSpalte.KeyName}) (--chunk ok)");
                }
            }

            var runner = new StressRunner(tbl, prot, user);
            return runner.Run();
        } catch (Exception ex) {
            prot.Write("FEHLER", $"Fatal Typ={ex.GetType().Name} Meldung={ex.Message} Aufrufstack={Develop.DiagStack()}");
            return 1;
        }
    }

    /// <summary>
    /// Legt die Chunk-Spalte CHUNK (ChunkType.ByName) an und speichert sofort;
    /// existiert sie bereits, wird das gemeldet. Rückgabe ist der Exit-Code.
    /// </summary>
    private static int ChunkSetup(string tablePath) {
        if (!Path.IsPathRooted(tablePath)) { tablePath = Path.GetFullPath(tablePath); }

        Develop.StartService();
        Generic.UserName = "SETUP";
        RowCollection.AllowProcessingAborts = false;

        try {
            var tbl = Table.Get(tablePath);

            if (tbl is not { IsDisposed: false }) {
                Console.Error.WriteLine("Tabelle nicht gefunden oder unbrauchbar: " + tablePath);
                return 1;
            }

            if (!BeSureUpToDateMitWiederholung(tbl, 30)) {
                Console.Error.WriteLine("Tabelle konnte nicht auf den aktuellen Stand gebracht werden: " + tablePath);
                tbl.Dispose();
                return 1;
            }

            _ = tbl.LoadTableRows(false, -1);

            var chunkSpalte = tbl.Column.ChunkValueColumn;

            if (chunkSpalte is not { IsDisposed: false }) { chunkSpalte = tbl.Column["CHUNK"]; }

            if (chunkSpalte is { IsDisposed: false } vorhanden) {
                Console.Out.WriteLine($"Chunk-Spalte vorhanden: {vorhanden.KeyName} (Value_for_Chunk={vorhanden.Value_for_Chunk})");
            } else {
                var neueSpalte = tbl.Column.Add("CHUNK", "Chunk", null, string.Empty);

                if (neueSpalte is not { IsDisposed: false } cvc) {
                    Console.Error.WriteLine("Anlegen der Spalte CHUNK fehlgeschlagen");
                    tbl.Dispose();
                    return 1;
                }

                cvc.Value_for_Chunk = ChunkType.ByName;
                tbl.Column.GetSystems();
                Console.Out.WriteLine("Spalte CHUNK angelegt (ChunkType.ByName)");
            }

            RowCollection.InvalidatedRowsManager.DoAllInvalidatedRows(null, true, null);

            // Nur dateibasierte Tabellen werden gespeichert; Dummy-Instanzen melden Erfolg.
            var opr = tbl.Save();

            // Hintergrund-Speicher-Task abschließen und dessen Ergebnis ableiten:
            // Bleibt SaveRequired aktiv, konnten (Teil-)Daten nicht gesichert werden.
            tbl.WaitDiskOperationFinished();

            if (opr.IsSuccessful && tbl.SaveRequired) {
                // Fremde Edit-Sperren (z. B. frische Chunk-Dateien der Vorrunde)
                // halten das Chunk-Speichern bewusst offen — die Änderungen
                // liegen sicher im Kopf-Journal und werden später nachgezogen.
                var sperren = StressRunner.ForeignLockedChunkIds(tbl.Filename, Generic.UserName);

                if (sperren.Count > 0) {
                    Console.Out.WriteLine($"SaveRequired bleibt aktiv (fremde Edit-Sperre: {string.Join(",", sperren)}) — ok, Daten im Kopf-Journal");
                } else {
                    opr = OperationResult.Failed("Speichern unvollständig: Es bleiben Änderungen ausständig");
                }
            }

            if (opr.IsFailed) {
                Console.Error.WriteLine("Speichern fehlgeschlagen: " + opr.FailedReason);
                tbl.Dispose();
                return 1;
            }

            Console.Out.WriteLine($"Gespeichert: Zeilen={tbl.Row.Count} Spalten={tbl.Column.Count}");
            tbl.Dispose();
            return 0;
        } catch (Exception ex) {
            Console.Error.WriteLine($"ChunkSetup fehlgeschlagen: {ex.GetType().Name} {ex.Message}");
            return 1;
        }
    }

    /// <summary>
    /// Übernimmt Skript-Dateien (<tabelle>.<skript>.txt) aus dem Ordner der Tabelle
    /// in die gespeicherten Skripte — nur wenn sich der Text unterscheidet. Rückgabe
    /// ist der Exit-Code.
    /// </summary>
    private static int FixScripts(string tablePath) {
        if (!Path.IsPathRooted(tablePath)) { tablePath = Path.GetFullPath(tablePath); }

        Develop.StartService();
        Generic.UserName = "SETUP";
        RowCollection.AllowProcessingAborts = false;

        try {
            var tbl = Table.Get(tablePath);

            if (tbl is not { IsDisposed: false }) {
                Console.Error.WriteLine("Tabelle nicht gefunden oder unbrauchbar: " + tablePath);
                return 1;
            }

            if (!BeSureUpToDateMitWiederholung(tbl, 30)) {
                Console.Error.WriteLine("Tabelle konnte nicht auf den aktuellen Stand gebracht werden: " + tablePath);
                tbl.Dispose();
                return 1;
            }

            var ordner = tbl.Filename.FilePath();
            var basis = tbl.Filename.FileNameWithoutSuffix();
            var übernommen = 0;

            foreach (var script in tbl.EventScript.ToList()) {
                if (script is not { IsDisposed: false }) { continue; }

                var datei = Path.Combine(ordner, basis + "." + script.KeyName.ToNonCritical() + ".txt");

                if (!IO.FileExists(datei)) { continue; }

                var text = IO.ReadAllText(datei);
                var neu = text.Replace("\r\n", "\r").TrimEnd();
                var alt = script.Script.Replace("\r\n", "\r").TrimEnd();

                if (neu == alt) { continue; }

                script.Script = text;
                übernommen++;
                Console.Out.WriteLine("Übernommen: " + script.KeyName);
            }

            if (übernommen == 0) {
                Console.Out.WriteLine("Keine Änderungen gefunden.");
                tbl.Dispose();
                return 0;
            }

            var opr = tbl.Save();
            tbl.WaitDiskOperationFinished();

            if (opr.IsFailed || tbl.SaveRequired) {
                Console.Error.WriteLine("Speichern fehlgeschlagen: " + opr.FailedReason);
                tbl.Dispose();
                return 1;
            }

            Console.Out.WriteLine($"Gespeichert: {übernommen} Skripte übernommen, Zeilen={tbl.Row.Count} Spalten={tbl.Column.Count}");
            tbl.Dispose();
            return 0;
        } catch (Exception ex) {
            Console.Error.WriteLine($"FixScripts fehlgeschlagen: {ex.GetType().Name} {ex.Message}");
            return 1;
        }
    }

    /// <summary>
    /// Gibt die gespeicherten Fehlerstände aller Skripte einer Tabelle frei. Der
    /// Fehlerstand blockiert Skripte absichtlich, bis ein Admin ihn zurücksetzt;
    /// dieser Setup-Schritt gehört deshalb ausdrücklich vor eine Stress-Runde.
    /// Rückgabe ist der Exit-Code.
    /// </summary>
    private static int ResetScripts(string tablePath) {
        if (!Path.IsPathRooted(tablePath)) { tablePath = Path.GetFullPath(tablePath); }

        Develop.StartService();
        Generic.UserName = "SETUP";
        RowCollection.AllowProcessingAborts = false;

        try {
            var tbl = Table.Get(tablePath);

            if (tbl is not { IsDisposed: false }) {
                Console.Error.WriteLine("Tabelle nicht gefunden oder unbrauchbar: " + tablePath);
                return 1;
            }

            if (!BeSureUpToDateMitWiederholung(tbl, 30)) {
                Console.Error.WriteLine("Tabelle konnte nicht auf den aktuellen Stand gebracht werden: " + tablePath);
                tbl.Dispose();
                return 1;
            }

            var freigegeben = 0;

            foreach (var script in tbl.EventScript.ToList()) {
                if (script is not { IsDisposed: false } || string.IsNullOrEmpty(script.FailedReason)) { continue; }

                script.FailedReason = string.Empty;
                freigegeben++;
                Console.Out.WriteLine("Freigegeben: " + script.KeyName);
            }

            if (freigegeben == 0) {
                Console.Out.WriteLine("Keine gespeicherten Skript-Fehler gefunden.");
                tbl.Dispose();
                return 0;
            }

            var opr = tbl.Save();
            tbl.WaitDiskOperationFinished();

            // Rest-Speicherbedarf durch nachlaufende Fremd-Journale ist unkritisch:
            // Die Freigaben liegen im Kopf-Journal und werden vom nächsten
            // Speicherlauf nachgezogen. Maßgeblich ist allein, dass kein Skript
            // mehr einen Fehlerstand trägt.
            if (tbl.EventScript.ToList().Exists(s => s is { IsDisposed: false } && !string.IsNullOrEmpty(s.FailedReason))) {
                Console.Error.WriteLine("Freigabe unvollständig: Mindestens ein Skript trägt weiterhin einen Fehlerstand.");
                tbl.Dispose();
                return 1;
            }

            if (opr.IsFailed) {
                Console.Error.WriteLine("Speichern fehlgeschlagen: " + opr.FailedReason);
                tbl.Dispose();
                return 1;
            }

            Console.Out.WriteLine($"Gespeichert: {freigegeben} Skripte freigegeben, Zeilen={tbl.Row.Count} Spalten={tbl.Column.Count}, Rest-Speicherbedarf={(tbl.SaveRequired ? "ja (Fremd-Nachlauf)" : "nein")}");
            tbl.Dispose();
            return 0;
        } catch (Exception ex) {
            Console.Error.WriteLine($"ResetScripts fehlgeschlagen: {ex.GetType().Name} {ex.Message}");
            return 1;
        }
    }

    /// <summary>
    /// Führt den Formular-Stresstest auf einer .cfo/.bcr-Datei aus: Protokoll und
    /// Watchdog wie beim Tabellen-Modus, danach zehn Minuten Zufalls-Aktionen.
    /// Rückgabe ist der Exit-Code.
    /// </summary>
    private static int FormulaMode(string formularPath, int userNummer) {
        var path = Path.IsPathRooted(formularPath) ? formularPath : Path.GetFullPath(formularPath);

        Develop.StartService();

        // Das von StartService in Temp gestartete Debug-Protokoll beenden.
        Develop.TraceLogging_End();

        var user = "B" + userNummer;
        Generic.UserName = user;
        Develop.DiagFlag = true;

        // Legacy-Dateien (.cfo/.bcr) ohne Rückfrage ins Fragment-Format übernehmen.
        ConnectedFormula.ConvertLegacyAutomatically = true;

        // Debug-Protokoll neu starten, im Stress-Ordner des Temp-Bereichs.
        var traceName = $"Trace-{user}-{DateTime.Now:HH-mm-ss}";
        var traceFile = Path.Combine(StressOrdner(), traceName + ".html");
        if (File.Exists(traceFile)) { traceFile = Path.Combine(StressOrdner(), $"{traceName}-{DateTime.Now:fff}.html"); }
        Develop.TraceLogging_Start(traceFile);

        // Protokoll im Stress-Ordner des Temp-Bereichs anlegen.
        using var prot = StressProtocol.Create(user);
        prot.Write("DEBUGLOG", traceFile);
        prot.Write("START", $"Benutzer={user} Formular={path} PID={Environment.ProcessId} EXE={Environment.ProcessPath}");

        CrashDiagnosticsRegistrieren(prot);

        var watchdog = Watchdog.Start(Environment.ProcessId, prot.FullPath);
        prot.Write("START", watchdog is null ? "Watchdog konnte nicht gestartet werden" : $"Watchdog gestartet PID={watchdog.Id}");

        try {
            // Sicherungskopie der Kopf-Datei; die Daten-Dateien des Arbeitsordners sind
            // write-once, damit bleibt der bisherige Stand rekonstruierbar.
            if (File.Exists(path)) { _ = FileCopy(path, path + ".stressbak", true); }

            var cf = ConnectedFormula.Get(path);

            if (cf is not { IsDisposed: false }) {
                prot.Write("FEHLER", $"Formular nicht ladbar: {path}");
                return 1;
            }

            if (cf.IsReadOnly) {
                prot.Write("FEHLER", $"Formular {cf.KeyName} hat keine Datei-Verwaltung (Legacy nicht konvertierbar)");
                cf.Dispose();
                return 1;
            }

            var runner = new FormulaStressRunner(cf, prot, user);
            return runner.Run();
        } catch (Exception ex) {
            prot.Write("FEHLER", $"Fatal Typ={ex.GetType().Name} Meldung={ex.Message} Aufrufstack={Develop.DiagStack()}");
            return 1;
        }
    }

    /// <summary>
    /// Liefert den Stress-Ordner im Temp-Bereich und legt ihn an: Alle Lauf-Artefakte
    /// (Protokoll, Trace, Verify-Bericht) landen dort, damit das Projektverzeichnis
    /// frei von Test-Ausgaben bleibt.
    /// </summary>
    internal static string StressOrdner() {
        var ordner = Path.Combine(Path.GetTempPath(), "TableStress");
        _ = Directory.CreateDirectory(ordner);
        return ordner;
    }

    /// <summary>
    /// Bringt die Tabelle mit Wiederholungen auf den aktuellen Stand: Ein
    /// Aussetzen wegen frisch veränderter fremder Fragmente ist transient
    /// (Skip-Fenster wenige Sekunden) und kein Fehler — erst ein dauerhaftes
    /// Scheitern meldet false.
    /// </summary>
    internal static bool BeSureUpToDateMitWiederholung(Table tbl, int maxSeconds) {
        var bis = DateTime.UtcNow.AddSeconds(maxSeconds);

        while (true) {
            if (tbl.BeSureToBeUpToDate(false)) { return true; }

            if (tbl.IsDisposed || DateTime.UtcNow >= bis) { return false; }

            Thread.Sleep(1000);
        }
    }

    /// <summary>
    /// Registriert die Todesursachen-Diagnostik: Ein hartes Prozess-Ende durch eine
    /// unbehandelte Thread-Exception schreibt Ursache und Stack ins Protokoll, bevor
    /// der Prozess endet; unbeobachtete Task-Fehler werden gemeldet und als beobachtet
    /// markiert, damit sie den Lauf nicht zusätzlich destabilisieren.
    /// </summary>
    private static void CrashDiagnosticsRegistrieren(StressProtocol prot) {
        AppDomain.CurrentDomain.UnhandledException += (_, e) => {
            var text = e.ExceptionObject is Exception ex
                ? $"Typ={ex.GetType().FullName} Meldung={ex.Message} Stack={ex.StackTrace}"
                : e.ExceptionObject?.ToString() ?? "unbekannt";
            prot.Write("FEHLER", $"Unhandled-Exception (IsTerminating={e.IsTerminating}): {text}");
        };

        TaskScheduler.UnobservedTaskException += (_, e) => {
            var basis = e.Exception.GetBaseException();
            prot.Write("MELDUNG", $"Warning: UnobservedTaskException: Typ={basis.GetType().Name} Meldung={basis.Message} Stack={basis.StackTrace}");
            e.SetObserved();
        };
    }

    #endregion
}
