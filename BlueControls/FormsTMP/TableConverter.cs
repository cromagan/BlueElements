// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueBasics;
using BlueBasics.Enums;
using BlueControls.Classes;
using BlueControls.Forms;
using BlueTable.ClassesStatic;
using System.Linq;
using static BlueBasics.ClassesStatic.Develop;
using static BlueBasics.ClassesStatic.IO;

namespace BeCreative;

/// <summary>
/// Konvertiert alle Legacy-Tabellen eines Verzeichnisses in das neue Tabellen-Format (.btb):
/// erst alle Kopf-Dateien, danach die offenen Chunk-Ordner verzeichnisweit in zufälliger
/// Reihenfolge, je Ordner komplett. Die Konvertierung selbst erledigt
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
        if(!IsAdministrator()) {  return; }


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

        // Erst alle Tabellen-Köpfe, danach die offenen Chunk-Ordner verzeichnisweit
        // in zufälliger Reihenfolge — jeder gefasste Ordner wird komplett fertiggestellt.
        var chunks = TableFileConverter.PendingChunkFolders(heads);
        var total = heads.Count + chunks.Count;

        var p = Progressbar.Show("Konvertiere Tabellen...", total);
        p.CancelSupported = true;
        _progressbar = p;

        var done = 0;
        var fehler = 0;

        // Je bearbeiteter Datei: Fortschritt melden und Meldungen verarbeiten,
        // damit Prozentanzeige und Abbrechen zwischen den Schritten reagieren.
        void SchrittFertig() {
            done++;
            p.Update(done);
            DoEvents();
        }

        // Phase 1: Alle Kopf-Dateien.
        foreach (var head in heads) {
            if (IsClosing || IsClosed || IstAbgebrochen()) { break; }

            capStatus.Text = head.FileNameWithSuffix();
            DoEvents();

            var result = TableFileConverter.ConvertTableHead(head);

            if (result.StartsWith("Fehler", StringComparison.Ordinal)) { fehler++; }

            LogLine(head.FileNameWithSuffix() + ": " + result);
            SchrittFertig();
        }

        // Phase 2: Die offenen Row-Chunk-Ordner — zufällige Reihenfolge.
        foreach (var (head, folder) in chunks) {
            if (IsClosing || IsClosed || IstAbgebrochen()) { break; }

            capStatus.Text = folder.FileNameWithSuffix() + " — " + head.FileNameWithSuffix();
            DoEvents();

            if (!TableFileConverter.ConvertChunkFolder(head, folder, LogLine)) { fehler++; }

            SchrittFertig();
        }

        _progressbar = null;
        p.Close();

        capStatus.Text = "Fertig: " + done.ToString1() + " von " + total.ToString1() + " Dateien in " + heads.Count.ToString1() + " Tabellen"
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
