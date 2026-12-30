// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.Diagnostics;

namespace TableStress;

/// <summary>
/// Beendet einen hängenden Stresstest nach elf Minuten und protokolliert den Abbruch.
/// </summary>
internal static class Watchdog {

    #region Methods

    /// <summary>
    /// Wartet bis zu elf Minuten auf das reguläre Ende des überwachten Prozesses.
    /// </summary>
    public static int RunAsWatchdog(string parentPidText, string protocolFile) {
        if (!int.TryParse(parentPidText, out var pid)) { return 2; }

        Process? parent;
        try {
            parent = Process.GetProcessById(pid);
        } catch (ArgumentException) {
            // Der Eltern-Prozess existiert nicht mehr.
            return 0;
        }

        using (parent) {
            try {
                // Eine nach dem Start des Watchdogs neu vergebene PID gehört nicht zu diesem Lauf.
                using var watchdog = Process.GetCurrentProcess();
                if (parent.HasExited || parent.StartTime > watchdog.StartTime) { return 0; }

                // Zehn Minuten Laufzeit und eine Minute Spielraum für Laden und Speichern.
                if (parent.WaitForExit(TimeSpan.FromMinutes(11))) { return 0; }

                // Der Watchdog ist selbst ein Kind des Zielprozesses und muss den Abbruch protokollieren können.
                parent.Kill(false);
                var beendet = parent.WaitForExit(TimeSpan.FromSeconds(10));
                StressProtocol.AppendWatchdog(protocolFile, beendet
                    ? $"Prozess {pid} nach 11 Minuten beendet."
                    : $"Prozess {pid} reagiert nach 11 Minuten auch auf den Abbruch nicht.");
            } catch (Exception ex) {
                StressProtocol.AppendWatchdog(protocolFile, $"Überwachung von Prozess {pid} fehlgeschlagen: {ex.GetType().Name} {ex.Message}");
            }

            return 1;
        }
    }

    /// <summary>
    /// Startet die eigene exe als Watchdog-Prozess für den gegebenen Eltern-Prozess.
    /// </summary>
    public static Process? Start(int parentPid, string protocolFile) {
        var exe = Environment.ProcessPath;
        if (exe is not { Length: > 0 }) { return null; }

        var pi = new ProcessStartInfo {
            FileName = exe,
            Arguments = $"--watchdog {parentPid} \"{protocolFile}\"",
            UseShellExecute = false,
            CreateNoWindow = true
        };

        try {
            return Process.Start(pi);
        } catch (Exception ex) {
            Console.Error.WriteLine("Watchdog konnte nicht gestartet werden: " + ex.Message);
            return null;
        }
    }

    #endregion
}
