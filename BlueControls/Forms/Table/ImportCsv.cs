// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueTable.ClassesStatic;
using BlueTable.Interfaces;

namespace BlueControls.BlueTableDialogs;

public sealed partial class ImportCsv : FormWithStatusBar, IHasTable {

    #region Fields

    private readonly string _originalImportText;

    #endregion

    #region Constructors

    public ImportCsv(Table? table, string importtext) : base() {
        // Dieser Aufruf ist für den Designer erforderlich.
        InitializeComponent();
        // Fügen Sie Initialisierungen nach dem InitializeComponent()-Aufruf hinzu.
        _originalImportText = importtext;
        capEinträge.Text = $"{CsvHelper.SplitCsvRecords(_originalImportText).Count - 1} zum Importieren bereit.";
        Table = table;
    }

    #endregion

    #region Properties

    public Table? Table {
        get;
        private set {
            if (IsDisposed || (value?.IsDisposed ?? true)) { value = null; }
            if (value == field) { return; }

            field?.Disposed -= _table_Disposed;
            field = value;

            field?.Disposed += _table_Disposed;
        }
    }

    #endregion

    #region Methods

    protected override void OnClosing(CancelEventArgs e) {
        Table = null;
        base.OnClosing(e);
    }

    private void _table_Disposed(object? sender, System.EventArgs e) {
        Table = null;
        Close();
    }

    private void Cancel_Click(object sender, System.EventArgs e) => Close();

    private void Fertig_Click(object sender, System.EventArgs e) {
        var tr = string.Empty;
        if (optTabStopp.Checked) {
            tr = "\t";
        } else if (optSemikolon.Checked) {
            tr = ";";
        } else if (optKomma.Checked) {
            tr = ",";
        } else if (optLeerzeichen.Checked) {
            tr = " ";
        } else if (optAndere.Checked) {
            tr = txtAndere.Text;
        }
        if (string.IsNullOrEmpty(tr)) {
            QuickNote.Show(NoteSymbols.Warning, "Eingabe nötig", txtAndere);
            return;
        }
        var m = "Tabellen-Fehler";

        if (Table is { IsDisposed: false } tb) {
            // Vor dem Import die Duplikate der Unique-Definitionen reparieren
            // (Warnung ab mehr als 5 gleichen Zeilen); bei Abbruch kein Import.
            // Trockenlauf zuerst: übergroße Duplikat-Gruppen nur nach Rückfrage reparieren.
            var fortsetzen = RowCollection.RepairUniques(tb, true, 5, true, null, null)
                || MessageBox.Show("Es wurden mehr als 5 gleiche Zeilen innerhalb einer Unique-Definition gefunden.<br>Reparatur fortsetzen?", ImageCode.Warnung, "OK", "Abbrechen") == 0;

            if (!fortsetzen) { return; }

            if (!RowCollection.RepairUniques(tb, false, 5, false, null, null)) {
                MessageBox.Show("Die Reparatur der Duplikate war nicht erfolgreich.<br>Die Zeilen verletzen weiterhin eine Unique-Definition.", ImageCode.Warnung, "OK");
                return;
            }

            // Import erzeugt viele Add- und CellSet-Aufrufe; diese laufen stumm
            // (ChangeFlags.None in CsvHelper), ReloadViews frischt die Ansichten
            // einmalig am Ende auf.
            m = tb.ImportCsv(_originalImportText, optZeilenZuorden.Checked, tr, chkDoppelteTrennzeichen.Checked, chkTrennzeichenAmAnfang.Checked);

            if (string.IsNullOrEmpty(m)) { tb.ReloadViews(); }
        }

        if (!string.IsNullOrEmpty(m)) {
            MessageBox.Show(m, ImageCode.Information, "OK");
        }
        Close();
    }

    #endregion
}