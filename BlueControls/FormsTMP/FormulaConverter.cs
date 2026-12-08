// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.Text;
using BlueControls.Controls.ConnectedFormula;
using static BlueBasics.ClassesStatic.Develop;
using static BlueBasics.ClassesStatic.IO;

namespace BeCreative;

/// <summary>
/// Konvertiert Legacy-Formulare bzw. -Layouts (.cfo/.bcr) eines Verzeichnisses
/// ins Fragment-Format und übernimmt lose Kopf-Snapshots und -Journale alter
/// Stände in den Unterordner _Head. Fertige sind am Format-Stempel der
/// Kopf-Datei erkennbar.
/// </summary>
public sealed partial class FormulaConverter : FormWithStatusBar {

    #region Fields

    /// <summary>
    /// Ordner, in dem die Einstellungsdatei liegt.
    /// </summary>
    private static readonly string SettingsFolder = AppPath() + "Settings\\";

    /// <summary>
    /// Die Einstellungsdatei mit dem zuletzt verwendeten Verzeichnis.
    /// </summary>
    private static readonly string SettingsFile = SettingsFolder + "FormulaConverter.json";

    /// <summary>
    /// True, während ein Konvertier-Lauf läuft; der Start-Knopf dient dann als Abbrechen.
    /// </summary>
    private bool _laufLaeuft;

    /// <summary>
    /// Vom Benutzer während des Laufs per Knopf angeforderter Abbruch.
    /// </summary>
    private bool _cancelRequested;

    /// <summary>
    /// Suffixe der Tabellen-, Formular- und Layout-Hauptdateien.
    /// </summary>
    private static readonly string[] LegacyFormulaSuffixes = ["btb", "cfo", "bcr"];

    #endregion

    #region Constructors

    public FormulaConverter() : base() {
        InitializeComponent();
        LoadSettings();
    }

    #endregion

    #region Methods

    [StandaloneInfo("Formular-Konverter", ImageCode.Formel, "Admin", "Legacy-Dateien (.cfo/.bcr) ins Fragment-Format konvertieren und Kopf-Dateien nach _Head verschieben — fortsetzbar; Originale werden nach Erfolg gelöscht", 900, EigenerThread = true)]
    public static System.Windows.Forms.Form Start() => new FormulaConverter();

    private void BtnVerzeichnis_Click(object sender, System.EventArgs e) {
        if (folderBrowserDialog.ShowDialog(this) != System.Windows.Forms.DialogResult.OK) { return; }

        txtVerzeichnis.Text = folderBrowserDialog.SelectedPath;
    }

    private void BtnStart_Click(object sender, System.EventArgs e) {
        // Zweiter Klick während des Laufs: Abbruch anfordern.
        if (_laufLaeuft) {
            _cancelRequested = true;
            return;
        }

        if (!IsAdministrator()) { return; }

        var dir = txtVerzeichnis.Text.Trim();

        if (dir is not { Length: > 0 } || !DirectoryExists(dir)) {
            Notification.Show("Bitte ein gültiges Verzeichnis wählen.", ImageCode.Warnung);
            return;
        }

        SaveSettings(dir);

        // Lauf starten: Verzeichnis-Eingaben sperren, den Knopf zum Abbrechen umschalten.
        _laufLaeuft = true;
        _cancelRequested = false;
        btnVerzeichnis.Enabled = false;
        txtVerzeichnis.Enabled = false;
        btnStart.Text = "Abbrechen";
        txtLog.Text = string.Empty;

        // Während des Laufs die Maus im Minuten-Abstand bewegen, damit der Rechner nicht in den Idle-Modus geht.
        var jiggler = new MouseJiggler();
        jiggler.Start();

        try {
            var (abgebrochen, formulare, fehler) = ConvertFormulaFolder(dir);

            capStatus.Text = "Fertig: " + formulare.ToString1() + " Formulare"
                + (fehler > 0 ? ", Fehler: " + fehler.ToString1() : string.Empty)
                + (abgebrochen ? " (abgebrochen)" : string.Empty);
        } finally {
            jiggler.Stop();

            // Lauf beendet: Eingaben wieder freigeben, den Knopf zum Starten zurückschalten.
            _laufLaeuft = false;
            _cancelRequested = false;
            btnVerzeichnis.Enabled = true;
            txtVerzeichnis.Enabled = true;
            btnStart.Text = "Konvertieren";
        }
    }

    /// <summary>
    /// Lädt das zuletzt verwendete Verzeichnis; ohne Datei bleibt das Feld leer.
    /// </summary>
    private void LoadSettings() {
        if (IO.FileExists(SettingsFile)) {
            txtVerzeichnis.Text = IO.ReadAllText(SettingsFile).ParseAsJsonObject().GetString("Verzeichnis");
        }
    }

    /// <summary>
    /// Schreibt das aktuelle Verzeichnis in die Einstellungsdatei.
    /// </summary>
    private static void SaveSettings(string verzeichnis) {
        var json = new JsonObject();
        json.Set("Verzeichnis", verzeichnis);

        var options = new JsonSerializerOptions { WriteIndented = true };
        IO.CreateDirectory(SettingsFolder);
        _ = IO.WriteAllText(SettingsFile, json.ToJsonString(options), new UTF8Encoding(true), false);
    }

    /// <summary>
    /// Läuft den Verzeichnis-Baum einmal durch und konvertiert jede gefundene
    /// Legacy-Formular- oder Legacy-Layout-Datei (.cfo/.bcr). Bereits konvertierte
    /// Dateien (gültiger Kopf) werden übersprungen — der Lauf ist damit fortsetzbar.
    /// Je Hauptdatei (.btb/.cfo/.bcr) werden zusätzlich lose Kopf-Snapshots und
    /// -Journale des Arbeitsordners in den Unterordner _Head verschoben.
    /// Liefert Abbruch, Formular- und Fehleranzahl.
    /// </summary>
    private (bool Abgebrochen, int Formulare, int Fehler) ConvertFormulaFolder(string folder) {
        if (!DirectoryExists(folder)) { return (false, 0, 0); }

        var formulare = 0;
        var fehler = 0;

        foreach (var file in GetFiles(folder)) {
            if (_cancelRequested) { return (true, formulare, fehler); }

            if (!LegacyFormulaSuffixes.Contains(file.FileSuffix(), StringComparer.OrdinalIgnoreCase)) { continue; }

            // Schon im Fragment-Format (gültiger Kopf) — nur der Arbeitsordner wird aufgeräumt.
            if (!SaveableFile.HasValidHead(file)) {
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

            fehler += HeadDateienVerschieben(file);
        }

        foreach (var sub in GetDirectories(folder)) {
            if (_cancelRequested) { return (true, formulare, fehler); }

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
    /// Verschiebt lose Kopf-Snapshots und -Journale des Arbeitsordners der
    /// Hauptdatei in den Unterordner _Head; die SaveableFile liest und
    /// schreibt ausschließlich dort. Liefert die Fehleranzahl.
    /// </summary>
    private int HeadDateienVerschieben(string file) {
        var arbeitsOrdner = file.FilePath() + file.FileNameWithoutSuffix() + "\\";

        if (!DirectoryExists(arbeitsOrdner)) { return 0; }

        var loseDateien = GetFiles(arbeitsOrdner);

        if (loseDateien.Length == 0) { return 0; }

        var headOrdner = arbeitsOrdner + "_Head\\";
        _ = CreateDirectory(headOrdner);

        var fehler = 0;

        foreach (var loseDatei in loseDateien) {
            var ziel = headOrdner + loseDatei.FileNameWithSuffix();

            if (FileExists(ziel)) {
                LogLine(loseDatei.FileNameWithSuffix() + ": übersprungen — liegt bereits in _Head.");
                continue;
            }

            if (MoveFile(loseDatei, ziel, false)) {
                LogLine(loseDatei.FileNameWithSuffix() + ": nach _Head verschoben.");
            } else {
                LogLine(loseDatei.FileNameWithSuffix() + ": Fehler — Verschieben nach _Head fehlgeschlagen.");
                fehler++;
            }
        }

        return fehler;
    }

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
