// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.Text;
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
    /// Ordner, in dem die Einstellungsdatei liegt.
    /// </summary>
    private static readonly string SettingsFolder = AppPath() + "Settings\\";

    /// <summary>
    /// Die Einstellungsdatei mit dem zuletzt verwendeten Verzeichnis.
    /// </summary>
    private static readonly string SettingsFile = SettingsFolder + "TableConverter.json";

    /// <summary>
    /// True, während ein Konvertier-Lauf läuft; der Start-Knopf dient dann als Abbrechen.
    /// </summary>
    private bool _laufLaeuft;

    /// <summary>
    /// Vom Benutzer während des Laufs per Knopf angeforderter Abbruch.
    /// </summary>
    private bool _cancelRequested;

    /// <summary>
    /// Suffixe der Legacy-Formular- und Legacy-Layout-Dateien.
    /// </summary>
    private static readonly string[] LegacyFormulaSuffixes = ["cfo", "bcr"];

    #endregion

    #region Constructors

    public TableConverter() : base() {
        InitializeComponent();
        LoadSettings();
    }

    #endregion

    #region Methods

    [StandaloneInfo("Tabellen-Konverter", ImageCode.Tabelle, "Admin", "Legacy-Tabellen (.bdb/.nbdb/.mbdb/.tblh) ins neue Format (.btb) und Formulare/Layouts (.cfo/.bcr) ins Fragment-Format konvertieren — fortsetzbar; Originale werden nach Erfolg gelöscht", 900, EigenerThread = true)]
    public static System.Windows.Forms.Form Start() => new TableConverter();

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
            bool Abbruch() {
                DoEvents();
                return IsClosing || IsClosed || _cancelRequested;
            }

            // Der komplette Verzeichnis-Baum in einem Durchlauf: je Ordner genau ein
            // Auslesen, die Unterordner in zufälliger Reihenfolge.
            var (abgebrochen, tabellen, fehler) = TableFileConverter.ConvertFolder(dir, LogLine, Abbruch, Fortschritt);

            // Formulare und Layouts (.cfo/.bcr) im selben Verzeichnis-Baum nachziehen.
            var formulare = 0;

            if (!abgebrochen) {
                var (formularAbgebrochen, formularAnzahl, formularFehler) = ConvertFormulaFolder(dir);

                abgebrochen = formularAbgebrochen;
                formulare = formularAnzahl;
                fehler += formularFehler;
            }

            capStatus.Text = "Fertig: " + tabellen.ToString1() + " Tabellen, " + formulare.ToString1() + " Formulare"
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
    /// Zeigt im Status, welche Chunk-Datei des Ordners gerade konvertiert wird.
    /// </summary>
    private void Fortschritt(int datei, int gesamt) {
        if (IsDisposed || IsClosing) { return; }

        capStatus.Text = "Datei " + datei.ToString1() + " von " + gesamt.ToString1();
        capStatus.Refresh();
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
    /// Liefert Abbruch, Formular- und Fehleranzahl.
    /// </summary>
    private (bool Abgebrochen, int Formulare, int Fehler) ConvertFormulaFolder(string folder) {
        if (!DirectoryExists(folder)) { return (false, 0, 0); }

        var formulare = 0;
        var fehler = 0;

        foreach (var file in GetFiles(folder)) {
            if (_cancelRequested) { return (true, formulare, fehler); }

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
