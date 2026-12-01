// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.Controls.ConnectedFormula;
using BlueTable.ClassesStatic;
using static BlueBasics.ClassesStatic.Develop;
using static BlueBasics.ClassesStatic.IO;

namespace BeCreative;

/// <summary>
/// Konvertiert alle Legacy-Tabellen (.bdb/.nbdb/.tblh → .btb) und Legacy-Formulare bzw.
/// -Layouts (.cfo/.bcr) eines Verzeichnisses ins neue Format. Die Tabellen erledigt
/// <see cref="TableFileConverter"/> — fortsetzbar und parallel auf mehreren Rechnern
/// ausführbar; die Formulare werden in-place konvertiert, fertige sind am Format-Stempel
/// der Kopf-Datei erkennbar.
/// </summary>
public sealed partial class TableConverter : FormWithStatusBar {

    #region Fields

    /// <summary>
    /// Die Progressbar des laufenden Konvertier-Laufs; Grundlage der Abbruch-Abfrage.
    /// </summary>
    private Progressbar? _progressbar;

    /// <summary>
    /// Suffixe der Legacy-Formular- und Legacy-Layout-Dateien.
    /// </summary>
    private static readonly string[] LegacyFormulaSuffixes = ["cfo", "bcr"];

    #endregion

    #region Constructors

    public TableConverter() : base() => InitializeComponent();

    #endregion

    #region Methods

    [StandaloneInfo("Tabellen-Konverter", ImageCode.Tabelle, "Admin", "Legacy-Tabellen (.bdb/.nbdb/.mbdb/.tblh) ins neue Format (.btb) und Formulare/Layouts (.cfo/.bcr) ins Fragment-Format konvertieren — fortsetzbar; Originale werden nach Erfolg gelöscht", 900)]
    public static System.Windows.Forms.Form Start() => new TableConverter();

    private void BtnVerzeichnis_Click(object sender, System.EventArgs e) {
        if (folderBrowserDialog.ShowDialog(this) != System.Windows.Forms.DialogResult.OK) { return; }

        txtVerzeichnis.Text = folderBrowserDialog.SelectedPath;
    }

    private void BtnStart_Click(object sender, System.EventArgs e) {
        if (!IsAdministrator()) { return; }

        var dir = txtVerzeichnis.Text.Trim();

        if (dir is not { Length: > 0 } || !DirectoryExists(dir)) {
            Notification.Show("Bitte ein gültiges Verzeichnis wählen.", ImageCode.Warnung);
            return;
        }

        btnStart.Enabled = false;
        txtLog.Text = string.Empty;

        // Die Gesamtanzahl ist vorab unbekannt — der Lauf zählt die Tabellen selbst;
        // die Progressbar dient dem Abbruch.
        var p = Progressbar.Show("Konvertiere Tabellen und Formulare...");
        p.CancelSupported = true;
        _progressbar = p;

        bool Abbruch() {
            DoEvents();
            return IsClosing || IsClosed || IstAbgebrochen();
        }

        // Der komplette Verzeichnis-Baum in einem Durchlauf: je Ordner genau ein
        // Auslesen, die Unterordner in zufälliger Reihenfolge.
        var (abgebrochen, tabellen, fehler) = TableFileConverter.ConvertFolder(dir, LogLine, Abbruch);

        // Formulare und Layouts (.cfo/.bcr) im selben Verzeichnis-Baum nachziehen.
        var formulare = 0;

        if (!abgebrochen) {
            var (formularAbgebrochen, formularAnzahl, formularFehler) = ConvertFormulaFolder(dir);

            abgebrochen = formularAbgebrochen;
            formulare = formularAnzahl;
            fehler += formularFehler;
        }

        _progressbar = null;
        p.Close();

        capStatus.Text = "Fertig: " + tabellen.ToString1() + " Tabellen, " + formulare.ToString1() + " Formulare"
            + (fehler > 0 ? ", Fehler: " + fehler.ToString1() : string.Empty)
            + (abgebrochen ? " (abgebrochen)" : string.Empty);

        btnStart.Enabled = true;
    }

    /// <summary>
    /// Läuft den Verzeichnis-Baum einmal durch und konvertiert jede gefundene
    /// Legacy-Formular- oder Legacy-Layout-Datei (.cfo/.bcr). Bereits konvertierte
    /// Dateien (gültiger Kopf) werden übersprungen — der Lauf ist damit fortsetzbar.
    /// Liefert Abbruch, Formular- und Fehleranzahl.
    /// </summary>
    private (bool Abgebrochen, int Formulare, int Fehler) ConvertFormulaFolder(string folder) {
        if (!DirectoryExists(folder)) { return (false, 0, 0); }

        var formulare = 0;
        var fehler = 0;

        foreach (var file in GetFiles(folder)) {
            if (IstAbgebrochen()) { return (true, formulare, fehler); }

            if (!LegacyFormulaSuffixes.Contains(file.FileSuffix(), StringComparer.OrdinalIgnoreCase)) { continue; }

            // Schon im Fragment-Format (gültiger Kopf) — nichts zu tun.
            if (SaveableFile.HasValidHead(file)) { continue; }

            formulare++;

            bool ok;

            try {
                ok = ConvertFormulaFile(file);
            } catch (Exception ex) {
                LogLine(file.FileNameWithSuffix() + ": Fehler — " + ex.Message);
                fehler++;
                continue;
            }

            if (ok) {
                LogLine(file.FileNameWithSuffix() + ": OK — konvertiert.");
            } else {
                LogLine(file.FileNameWithSuffix() + ": Fehler — Konvertierung fehlgeschlagen.");
                fehler++;
            }
        }

        foreach (var sub in GetDirectories(folder)) {
            if (IstAbgebrochen()) { return (true, formulare, fehler); }

            var (subAbgebrochen, subFormulare, subFehler) = ConvertFormulaFolder(sub);

            formulare += subFormulare;
            fehler += subFehler;

            if (subAbgebrochen) { return (true, formulare, fehler); }
        }

        return (false, formulare, fehler);
    }

    /// <summary>
    /// Konvertiert eine Legacy-Formular- oder Legacy-Layout-Datei (.cfo/.bcr) in-place
    /// ins Fragment-Format: Das Laden mit eingeschalteter Automatik schreibt Kopf-Datei
    /// und Erstanlage-Snapshot und hinterlässt den alten Stand als .bak — diese wird
    /// nach verifiziert gültiger Kopf-Datei gelöscht. Liefert true bei Erfolg.
    /// </summary>
    private static bool ConvertFormulaFile(string file) {
        var previous = ConnectedFormula.ConvertLegacyAutomatically;
        ConnectedFormula.ConvertLegacyAutomatically = true;

        ConnectedFormula? cf = null;

        try {
            cf = ConnectedFormula.Get(file);
        } finally {
            ConnectedFormula.ConvertLegacyAutomatically = previous;
        }

        try {
            // Erfolg verifizieren: Die Kopf-Datei muss jetzt im Fragment-Format vorliegen.
            if (!SaveableFile.HasValidHead(file)) { return false; }

            _ = DeleteFile(file + ".bak", 10);

            return true;
        } finally {
            cf?.Dispose();
        }
    }

    /// <summary>
    /// True, sobald der Benutzer den Abbrechen-Button der Progressbar geklickt hat.
    /// </summary>
    private bool IstAbgebrochen() => _progressbar?.IsCancelRequested == true;

    /// <summary>
    /// Schreibt eine Zeile oben in das Protokoll (neueste zuerst); auf 400 Zeilen begrenzt.
    /// </summary>
    private void LogLine(string text) {
        if (IsDisposed || IsClosing) { return; }

        var lines = txtLog.Text is { Length: > 0 } t ? t.Split("\r\n").ToList() : [];

        lines.Insert(0, text);
        txtLog.Text = string.Join("\r\n", lines.Take(400));
        txtLog.Refresh();
    }

    #endregion
}
