// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueTable.ClassesStatic;
using static BlueBasics.ClassesStatic.Develop;
using static BlueBasics.ClassesStatic.IO;

namespace BeCreative;

/// <summary>
/// Konvertiert alle Legacy-Tabellen eines Verzeichnisses in das neue Tabellen-Format (.btb):
/// der Verzeichnis-Baum läuft in einem einzigen Durchlauf — je Ordner genau ein Auslesen,
/// die Unterordner in zufälliger Reihenfolge. Die Konvertierung selbst erledigt
/// <see cref="TableFileConverter"/> — fortsetzbar und parallel auf mehreren Rechnern ausführbar.
/// </summary>
public sealed partial class TableConverter : FormWithStatusBar {

    #region Fields

    /// <summary>
    /// Die Progressbar des laufenden Konvertier-Laufs; Grundlage der Abbruch-Abfrage.
    /// </summary>
    private Progressbar? _progressbar;

    #endregion

    #region Constructors

    public TableConverter() : base() => InitializeComponent();

    #endregion

    #region Methods

    [StandaloneInfo("Tabellen-Konverter", ImageCode.Tabelle, "Admin", "Legacy-Tabellen (.bdb/.nbdb/.mbdb/.tblh) ins neue Format (.btb) konvertieren — fortsetzbar; Originale werden nach Erfolg gelöscht", 900)]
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
        var p = Progressbar.Show("Konvertiere Tabellen...");
        p.CancelSupported = true;
        _progressbar = p;

        bool Abbruch() {
            DoEvents();
            return IsClosing || IsClosed || IstAbgebrochen();
        }

        // Der komplette Verzeichnis-Baum in einem Durchlauf: je Ordner genau ein
        // Auslesen, die Unterordner in zufälliger Reihenfolge.
        var (abgebrochen, tabellen, fehler) = TableFileConverter.ConvertFolder(dir, LogLine, Abbruch);

        _progressbar = null;
        p.Close();

        capStatus.Text = "Fertig: " + tabellen.ToString1() + " Tabellen"
            + (fehler > 0 ? ", Fehler: " + fehler.ToString1() : string.Empty)
            + (abgebrochen ? " (abgebrochen)" : string.Empty);

        btnStart.Enabled = true;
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
