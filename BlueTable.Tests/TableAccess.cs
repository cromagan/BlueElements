// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

namespace BlueTable.Tests;

/// <summary>
/// Einheitlicher Zugriff auf Laden, erzwungenes Speichern und Speichern-mit-Warten für alle Tabellen-Typen.
/// </summary>
public static class TableAccess {

    #region Methods

    /// <summary>
    /// Lädt eine bestehende Tabelle inkl. aller Zeilen und prüft Freezes; bei Problemen wird aufgeräumt und die Liste gefüllt.
    /// </summary>
    public static Table? LoadExisting(string path, List<string> problems) {
        Table? tbl;

        try {
            tbl = Table.Get(path);
        } catch (Exception ex) {
            problems.Add("Laden fehlgeschlagen: " + ex.GetType().Name + " " + ex.Message);
            return null;
        }

        if (tbl is not { IsDisposed: false }) {
            problems.Add("Tabelle nicht geladen: " + path);
            return null;
        }

        if (tbl.IsFreezed) {
            problems.Add("Tabelle eingefroren: " + tbl.FreezedReason);
            tbl.Dispose();
            return null;
        }

        if (tbl.ReadOnly) {
            problems.Add("Datei-Verwaltung schreibgeschützt");
            tbl.Dispose();
            return null;
        }

        // Hintergrund-Operationen der Erstanlage abwarten: Läuft noch der initiale
        // Save aus Table.Create, meldet BeSureToBeUpToDate 'Tabelle wird gerade gespeichert'.
        tbl.WaitDiskOperationFinished();

        if (!tbl.BeSureToBeUpToDate(false)) {
            problems.Add("BeSureToBeUpToDate fehlgeschlagen: " + path);
            tbl.Dispose();
            return null;
        }

        tbl.WaitDiskOperationFinished();
        if (!tbl.LoadTableRows(false, -1) || tbl.IsFreezed || tbl.ReadOnly) {
            problems.Add($"Tabellenzeilen nicht vollständig geladen oder schreibgeschützt: {path} {tbl.FreezedReason}");
            tbl.Dispose();
            return null;
        }
        return tbl;
    }

    /// <summary>
    /// Erzwingt die nächste Speicherung über die Datei-Verwaltung.
    /// </summary>
    public static void ForceSaveRequired(Table tbl) {
        if (tbl.Filename is not { Length: > 0 }) { throw new InvalidOperationException("ForceSaveRequired unterstützt nur Tabellen mit Datei-Verwaltung, nicht " + tbl.GetType().Name); }

        tbl.MarkChanged();
    }

    /// <summary>
    /// Speichert und wartet auf den Hintergrund-Task; liefert leer bei Erfolg, sonst den Fehlertext inkl. unvollständiger Speicherung.
    /// </summary>
    public static string SaveAndWait(Table tbl) {
        if (tbl.Filename is not { Length: > 0 }) { return "Tabelle ist nicht dateibasiert: " + tbl.GetType().Name; }

        var opr = tbl.Save();

        if (opr.IsFailed) { return "Speichern fehlgeschlagen: " + opr.FailedReason; }

        tbl.WaitDiskOperationFinished();

        if (tbl.ReadOnly) { return "Datei-Verwaltung nach dem Speichern schreibgeschützt"; }

        if (tbl.SaveRequired) { return "Speichern unvollständig: Es bleiben Änderungen ausständig"; }

        return string.Empty;
    }

    #endregion
}
