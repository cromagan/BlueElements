// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.EventArgs;
using BlueTable.Interfaces;

namespace BlueControls.BlueTableDialogs;

public sealed partial class RowCleanUp : FormWithStatusBar, IHasTable {

    #region Constructors

    public RowCleanUp(Controls.TableView table) {
        // Dieser Aufruf ist für den Designer erforderlich.
        InitializeComponent();
        // Fügen Sie Initialisierungen nach dem InitializeComponent()-Aufruf hinzu.
        TableView = table.IsDisposed ? null : table;

        //_table.SelectedCellChanged += SelectedCellChanged;
        //SelectedCellChanged(_table, new CellExtEventArgs(_table.CursorPosColumn, _table.CursorPosRow));

        // Fügen Sie Initialisierungen nach dem InitializeComponent()-Aufruf hinzu.
        //_originalImportText = importtext.Replace("\r\n", "\r").Trim("\r");
        //var ein = _originalImportText.SplitAndCutByCrToList();
        //Eintr.Text = ein.Count + " zum Importieren bereit.";
        //Table = table;

        if (Table is { IsDisposed: false } tb) {
            //var lst =  List<ListItem>();
            lstColumns.ItemAddRange(ItemsOf(tb.Column));
            //cbxColDateiname.Item = lst;
        }

        CheckButtons();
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

    public Controls.TableView? TableView {
        get;
        private set {
            if (IsDisposed || (value?.IsDisposed ?? true)) { value = null; }
            if (value == field) { return; }

            field?.VisibleRowsChanged -= _table_VisibleRowsChanged;
            field = value;

            field?.VisibleRowsChanged += _table_VisibleRowsChanged;
            Table = value?.Table;
        }
    }

    #endregion

    #region Methods

    protected override void Dispose(bool disposing) {
        if (disposing) { TableView = null; }
        base.Dispose(disposing);
    }

    protected override void OnClosing(CancelEventArgs e) {
        TableView = null;
        base.OnClosing(e);
    }

    private void _table_Disposed(object? sender, System.EventArgs e) {
        Table = null;
        Close();
    }

    private void _table_VisibleRowsChanged(object? sender, System.EventArgs e) => CheckButtons();

    private void Cancel_Click(object sender, System.EventArgs e) => Close();

    private void CheckButtons() {
        if (Table is null || TableView is null) {
            txtInfo.Text = "Keine Tabelle gewählt.";
            btnExecute.Enabled = false;
            return;
        }

        var r = TableView.RowsVisibleUnique().Count;

        if (r == 0) {
            txtInfo.Text = "Keine Zeilen angezeigt.";
            btnExecute.Enabled = false;
            return;
        }

        if (lstColumns.Checked.Count == 0) {
            txtInfo.Text = "Keine Spalten gewählt.";
            btnExecute.Enabled = false;
            return;
        }

        //if (_table.Column[cbxColDateiname.Text] is null) {
        //    txtInfo.Text = "Keine Spalte für Dateinahmen gewählt.";
        //    btnImport.Enabled = false;
        //    return;
        //}

        btnExecute.Enabled = true;

        //if (_files.Count == 1) {
        //    txtInfo.Text = _files[0];
        //    return;
        //}

        txtInfo.Text = r + " angepinnte und gefilterte Zeilen werden berücksichtigt.";
    }

    private void Fertig_Click(object sender, System.EventArgs e) {
        var r = TableView?.RowsVisibleUnique();

        if (r is not { Count: not 0 }) {
            MessageBox.Show("Keine Zeilen gewählt.", ImageCode.Information, "OK");
            return;
        }

        if (Table is not { IsDisposed: false } tb) { return; }
        var columns = new List<ColumnItem>();
        foreach (var column in lstColumns.Checked) {
            if (tb.Column[column] is { IsDisposed: false } c) {
                columns.Add(c);
            }
        }

        if (tb.Column.ChunkValueColumn is { } chk && !columns.Contains(chk)) {
            MessageBox.Show($"Chunk-Spalte '{chk.Caption}' muss mit gewählt werden.", ImageCode.Information, "OK");
            return;
        }

        // Modus vorab prüfen: Ein unbekannter Modus fasst die Tabelle nicht an.
        if (!optFülle.Checked && !optLöschen.Checked) {
            MessageBox.Show("Modus unbekannt.", ImageCode.Information, "OK");
            return;
        }

        // Combine/RemoveYoungest feuern pro Duplikat-Gruppe mehrere Events
        // (CellSet + Remove). Bei vielen Gruppen baut sich die UI wiederholt
        // auf. ChangeFlags.None hält die Einzel-Schritte stumm, ReloadViews
        // frischt die Ansichten einmalig am Ende auf.
        try {
            foreach (var rows in RowCollection.DuplicateGroups(tb, columns, r, chkGroßKlein.Checked)) {
                string error;
                if (optFülle.Checked) {
                    error = tb.Row.Combine(rows, ChangeFlags.None).FailedReason;
                } else {
                    error = tb.Row.RemoveYoungest(rows, false, ChangeFlags.None, "Duplikat im Zeilenbereinigungs-Dialog entfernt").FailedReason;
                }

                if (!string.IsNullOrEmpty(error)) {
                    MessageBox.Show($"Abbruch:\r\n{error}", ImageCode.Information, "OK");
                    return;
                }
            }
        } finally {
            // Auch nach Abbruch: bereits abgeschlossene Gruppen sind reale Änderungen.
            if (tb is { IsDisposed: false }) { tb.ReloadViews(); }
        }
    }

    private void lstColumns_ItemClicked(object sender, ListItemEventArgs e) => CheckButtons();

    #endregion
}