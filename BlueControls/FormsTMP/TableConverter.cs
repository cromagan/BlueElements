// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueTable.ClassesStatic;
using static BlueBasics.ClassesStatic.Develop;
using static BlueBasics.ClassesStatic.IO;

namespace BeCreative;

/// <summary>
/// Konvertiert alle Legacy-Tabellen eines Verzeichnisses in das neue Tabellen-Format (.btb):
/// je Tabelle erst den Kopf, danach deren offene Chunk-Ordner Stufe für Stufe — je Schritt
/// ein zufällig gewählter Ordner, jeder einzeln abgearbeitet. Die Konvertierung selbst erledigt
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

        var heads = TableFileConverter.FindLegacyTables(dir);

        if (heads.Count == 0) {
            capStatus.Text = "Keine Legacy-Tabellen gefunden.";
            return;
        }

        btnStart.Enabled = false;
        txtLog.Text = string.Empty;

        // Die Chunk-Ordner werden je Schritt einzeln angefragt — die Gesamtanzahl
        // ist vorab unbekannt, die Progressbar läuft tabellenweise.
        var p = Progressbar.Show("Konvertiere Tabellen...", heads.Count);
        p.CancelSupported = true;
        _progressbar = p;

        var fehler = 0;

        bool Abbruch() {
            DoEvents();
            return IsClosing || IsClosed || IstAbgebrochen();
        }

        // Je Tabelle: erst der Kopf, danach das Arbeitsverzeichnis rekursiv —
        // je Ordner zuerst dessen eigene Chunk-Dateien, dann dessen Unterordner
        // in zufälliger Reihenfolge, Stufe für Stufe tiefer.
        for (var nr = 0; nr < heads.Count; nr++) {
            var head = heads[nr];

            capStatus.Text = head.FileNameWithSuffix();
            DoEvents();

            var result = TableFileConverter.ConvertTableHead(head);

            LogLine(head.FileNameWithSuffix() + ": " + result);

            // Ohne konvertierten Kopf keine Chunk-Ordner anfassen; ein Fehler im
            // Arbeitsverzeichnis zählt als Tabellen-Fehler.
            var fehlerImLauf = result.StartsWith("Fehler", StringComparison.Ordinal)
                || !TableFileConverter.ConvertWorkFolder(head, LogLine, Abbruch);

            if (fehlerImLauf && !Abbruch()) { fehler++; }

            if (!fehlerImLauf && !Abbruch()) { TableFileConverter.TryFinishTable(head, LogLine); }

            p.Update(nr + 1);

            if (Abbruch()) { break; }
        }

        _progressbar = null;
        p.Close();

        capStatus.Text = "Fertig: " + heads.Count.ToString1() + " Tabellen"
            + (fehler > 0 ? ", Fehler: " + fehler.ToString1() : string.Empty)
            + (p.IsCancelRequested ? " (abgebrochen)" : string.Empty);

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
