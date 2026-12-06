// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

namespace BlueTable.Tests;

/// <summary>
/// Einheitlicher Zugriff auf Laden, erzwungenes Speichern und Speichern-mit-Warten für Formular- und Layout-Dateien (.cfo/.bcr).
/// </summary>
public static class FormulaAccess {

    #region Methods

    /// <summary>
    /// Lädt eine bestehende Formular- oder Layout-Datei und prüft die Brauchbarkeit; bei Problemen wird aufgeräumt und die Liste gefüllt.
    /// </summary>
    public static ConnectedFormula? LoadExisting(string path, List<string> problems) {
        ConnectedFormula? cf;

        try {
            cf = ConnectedFormula.Get(path);
        } catch (Exception ex) {
            problems.Add("Laden fehlgeschlagen: " + ex.GetType().Name + " " + ex.Message);
            return null;
        }

        if (cf is not { IsDisposed: false }) {
            problems.Add("Formular nicht geladen: " + path);
            return null;
        }

        if (cf.IsReadOnly) {
            problems.Add("Keine Datei-Verwaltung — Legacy nicht konvertierbar: " + path);
            cf.Dispose();
            return null;
        }

        cf.WaitDiskOperationFinished();
        return cf;
    }

    /// <summary>
    /// Erzwingt die nächste Speicherung über die Datei-Verwaltung.
    /// </summary>
    public static void ForceSaveRequired(ConnectedFormula cf) => cf.MarkChanged();

    /// <summary>
    /// Speichert und wartet auf den Hintergrund-Task; liefert leer bei Erfolg, sonst den Fehlertext inkl. unvollständiger Speicherung.
    /// </summary>
    public static string SaveAndWait(ConnectedFormula cf) {
        var opr = cf.Save();

        if (opr.IsFailed) { return "Speichern fehlgeschlagen: " + opr.FailedReason; }

        cf.WaitDiskOperationFinished();

        if (cf.IsDisposed) { return "Formular wurde während des Speicherns verworfen"; }

        if (cf.SaveRequired) { return "Speichern unvollständig: Es bleiben Änderungen ausständig"; }

        return string.Empty;
    }

    #endregion
}
