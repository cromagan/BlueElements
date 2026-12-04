// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.Renderer;
using BlueTable.ColumnFormats;
using BlueTable.EventArgs;

namespace BlueControls.Forms;

public sealed partial class InputBoxTableSelect : DialogWithOkAndCancel {

    #region Fields

    private readonly ColumnItem? _choose;
    private RowItem? _selectedRow;

    #endregion

    #region Constructors

    private InputBoxTableSelect(string txt, Table? tb) : base(true, true) {
        InitializeComponent();
        Text = txt;

        if (tb is null) { return; }

        _choose = tb.Column.Add("btn_waehlen", "Wählen", TextOneLineColumnFormat.Instance);

        if (_choose is { IsDisposed: false }) {
            var btn = new ButtonRenderer {
                PictureFalse = "Pfeil_Rechts_Scrollbar|16"
            };
            _choose.FixedColumnWidth = 32;
            _choose.DefaultRenderer = ButtonRenderer.ClassId;
            _choose.RendererSettings = btn.ParseableItems().FinishParseable();
        }

        foreach (var thisRow in tb.Row) {
            thisRow.CellSet(_choose, "-", string.Empty);
        }

        tb.RepairAfterParse();
        tb.Column.DisableAllEditing();

        // Systempfad (Aufbau des Auswahldialogs): ereignisstumm.
        tb.ColumnArrangements.EventSuppressor.Suppress();
        try {
            foreach (var cv in tb.ColumnArrangements) {
                cv.ShowColumns(_choose?.KeyName ?? string.Empty);
            }
        } finally {
            _ = tb.ColumnArrangements.EventSuppressor.Resume();
        }

        _tableView.Table = tb;
        _tableView.ContextMenuDefault = false;
        _tableView.EditButton = false;
        Setup(txt, _tableView, 700);
    }

    #endregion

    #region Methods

    public static RowItem? Show(string txt, Table table) {
        if (table is null or { IsDisposed: true }) { return null; }

        var x = new InputBoxTableSelect(txt, table);
        x.ShowDialog();
        var result = x._selectedRow;
        x.Dispose();
        return result;
    }

    protected override void OnShown(System.EventArgs e) {
        base.OnShown(e);

        if (_tableView.Table is null) {
            MessageBox.Show("Ungültige Tabelle!");
            Cancel();
        }
    }

    protected override bool SetValue() {
        _selectedRow = Canceled ? null : _tableView.CursorPosRow?.Row;
        return true;
    }

    private void _tableView_CellClicked(object sender, CellEventArgs e) {
        if (e.Column == _choose) {
            Ok();
        }
    }

    #endregion
}