// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.Controls.ConnectedFormula;
using BlueControls.EventArgs;
using BlueControls.PadItems.Abstract;
using System.Windows.Forms;
using static BlueBasics.ClassesStatic.IO;

namespace BlueControls.Forms;

public partial class PadEditorWithFileAccess : PadEditor {

    #region Fields

    private string _lastFileName = string.Empty;

    #endregion

    #region Constructors

    public PadEditorWithFileAccess() : base() {
        InitializeComponent();

        btnAddDimension.SetAddButtonInfo<DimensionPadItem>();
        btnAddImage.SetAddButtonInfo<BitmapPadItem>();
        btnAddLine.SetAddButtonInfo<LinePadItem>();
        btnAddSymbol.SetAddButtonInfo<SymbolPadItem>();
        btnAddText.SetAddButtonInfo<TextPadItem>();
        btnAddUnterStufe.SetAddButtonInfo<CollectionPadItem>();
    }

    #endregion

    #region Methods

    [StandaloneInfo("Layout-Editor", "Layout|32|||||||||Stift", "Admin", "Allgemeiner Layout-Editor (für Exporte von Zeilen)", 900)]
    public static System.Windows.Forms.Form Start() => new PadEditorWithFileAccess();

    /// <summary>
    ///
    /// </summary>
    /// <param name="fileName"></param>
    public void LoadFile(string fileName) {
        CheckSave();
        Pad.Enabled = true;

        // Die Datei-Verwaltung läuft über die ConnectedFormula; die erste Seite
        // wird direkt bearbeitet — Änderungen laufen über das Fragment-Journal der Datei.
        var cf = ConnectedFormula.Get(fileName);

        if (cf is null || cf.IsReadOnly) {
            // Legacy-Datei ohne Konvertierung: nur lesen, keine Bearbeitung.
            Pad.Items = null;
            _lastFileName = string.Empty;
            Pad.ZoomFit();
            _ = MessageBox.Show("Die Datei liegt im Legacy-Format vor und wird nur gelesen.\r\nZum Bearbeiten im Formular-Editor öffnen und konvertieren.", ImageCode.Warnung, "Nur Lesen", "OK");
            return;
        }

        Pad.Items = cf.Pages is { Count: > 0 } pages && pages[0] is CollectionPadItem { IsDisposed: false } page ? page : null;

        btnLastFiles.AddFileName(fileName, fileName.FileNameWithSuffix());
        _lastFileName = fileName;
        Pad.ZoomFit();
    }

    /// <summary>
    /// löscht den kompletten Inhalt des Pads auch die ID und setzt es auf Disabled
    /// </summary>
    protected override void OnFormClosing(FormClosingEventArgs e) {
        CheckSave();
        base.OnFormClosing(e);
    }

    private void btnAddDimension_Click(object sender, System.EventArgs e) {
        var b = new DimensionPadItem(new PointF(300, 300), new PointF(400, 300), 30);
        Pad.AddCentered(b);
    }

    private void btnAddImage_Click(object sender, System.EventArgs e) {
        var b = new BitmapPadItem(string.Empty, QuickImage.Get(ImageCode.Fragezeichen), new Size(1000, 1000));
        Pad.AddCentered(b);
    }

    private void btnAddLine_Click(object sender, System.EventArgs e) {
        var p = Pad.MiddleOfVisiblesScreen();
        var w = (int)(300 / Pad.Zoom);
        var b = new LinePadItem(PadStyles.Standard, p with { X = p.X - w }, p with { X = p.X + w });
        Pad.AddCentered(b);
    }

    private void btnAddSymbol_Click(object sender, System.EventArgs e) {
        var b = new SymbolPadItem();
        b.SetCoordinates(new RectangleF(100, 100, 300, 300));
        Pad.AddCentered(b);
    }

    private void btnAddText_Click(object sender, System.EventArgs e) {
        var b = new TextPadItem() {
            TextValue = string.Empty,
            Style = PadStyles.Standard
        };
        Pad.AddCentered(b);
        b.SetCoordinates(new RectangleF(10, 10, 200, 200));
    }

    private void btnAddUnterStufe_Click(object sender, System.EventArgs e) {
        CollectionPadItem b = [];
        Pad.AddCentered(b);
        b.SetCoordinates(new RectangleF(10, 10, 200, 200));
    }

    private void btnLastFiles_ItemClicked(object sender, ListItemEventArgs e) => LoadFile(e.Item.KeyName);

    private void btnNeu_Click(object sender, System.EventArgs e) {
        CheckSave();
        _lastFileName = string.Empty;
        Pad?.Items = null;
        Pad?.ZoomFit();
    }

    private void btnOeffnen_Click(object sender, System.EventArgs e) {
        LoadTab.Tag = sender;
        LoadTab.ShowDialog();
    }

    private void btnSpeichern_Click(object sender, System.EventArgs e) => SaveTab.ShowDialog();

    private void btnWeitereAllItem_Click(object sender, System.EventArgs e) {
        var l = GetInstanceOfType<PadItem>();

        if (!l.Any()) { return; }

        var i = new List<ListItem>();

        foreach (var thisl in l) {
            i.Add(ItemOf(thisl));
        }

        var x = InputBoxListBoxStyle.Show("Hinzufügen:", i, CheckBehavior.SingleSelection, null, AddType.None);

        if (x is not { Count: 1 }) { return; }
        if (x[0] is not ReadableListItem { Item: PadItem api }) { return; }
        Pad.AddCentered(api);
    }

    private void CheckSave() {
        if (string.IsNullOrWhiteSpace(_lastFileName)) { return; }

        var cf = ConnectedFormula.Get(_lastFileName);

        if (cf is not { SaveRequired: true }) { return; }

        if (MessageBox.Show("Die Änderungen sind nicht gespeichert.\r\nJetzt speichern?", ImageCode.Diskette, "Speichern", "Verwerfen") != 0) { return; }

        _ = cf.Save();
        cf.WaitDiskOperationFinished();
    }

    private void LoadTab_FileOk(object sender, CancelEventArgs e) => LoadFile(LoadTab.FileName);

    private void SaveTab_FileOk(object sender, CancelEventArgs e) {
        if (Pad?.Items?.GetConnectedFormula() is not { IsDisposed: false } cf) { return; }

        if (string.Equals(cf.Filename, SaveTab.FileName, StringComparison.OrdinalIgnoreCase)) {
            _ = cf.Save();
        } else {
            _ = cf.SaveAs(SaveTab.FileName);
        }

        cf.WaitDiskOperationFinished();

        btnLastFiles.AddFileName(cf.Filename, string.Empty);
        _lastFileName = cf.Filename;
    }

    #endregion
}
