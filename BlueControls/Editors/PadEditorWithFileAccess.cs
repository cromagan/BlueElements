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
    /// Lädt die erste Seite eines Layouts zum Bearbeiten.
    /// </summary>
    public void LoadFile(string fileName) {
        if (!CheckSave()) { return; }

        // Die Datei-Verwaltung läuft über die ConnectedFormula; die erste Seite
        // wird direkt bearbeitet — Änderungen laufen über das Fragment-Journal der Datei.
        var cf = FileExists(fileName) ? ConnectedFormula.Get(fileName) : null;
        if (cf is null || cf.Pages is not { Count: > 0 } pages || pages[0] is not CollectionPadItem { IsDisposed: false } page) {
            MessageBox.Show("Layout konnte nicht geladen werden: " + fileName);
            return;
        }

        // Legacy-Dateien können erst nach der Konvertierung bearbeitet werden.
        if (cf.IsNowEditable() is { Length: > 0 } reason) {
            MessageBox.Show(reason);
            return;
        }

        Pad.Enabled = true;
        Pad.Items = page;

        btnLastFiles.AddFileName(fileName, fileName.FileNameWithSuffix());
        _lastFileName = fileName;
        Pad.ZoomFit();
    }

    /// <summary>
    /// Hält das Layout bei einem Speicherfehler geöffnet.
    /// </summary>
    protected override void OnFormClosing(FormClosingEventArgs e) {
        if (!e.Cancel && !CheckSave()) { e.Cancel = true; }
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
        if (!CheckSave()) { return; }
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

    private bool CheckSave() {
        if (string.IsNullOrWhiteSpace(_lastFileName) || Pad?.Items?.GetConnectedFormula() is not { SaveRequired: true } cf) { return true; }

        var choice = MessageBox.Show("Die Änderungen sind nicht gespeichert.\r\nJetzt speichern?", ImageCode.Diskette, "Speichern", "Abbrechen", "Später");
        return choice == 2 || choice == 0 && SaveFile(cf, cf.Filename);
    }

    private static bool SaveFile(ConnectedFormula cf, string fileName) {
        var result = cf.SaveAs(fileName);
        cf.WaitDiskOperationFinished();
        if (result.IsSuccessful && !cf.SaveRequired && !cf.ReadOnly && !cf.IsDisposed) { return true; }

        MessageBox.Show(result.IsFailed ? result.FailedReason : "Speichern nicht abgeschlossen: " + fileName);
        return false;
    }

    private void LoadTab_FileOk(object sender, CancelEventArgs e) => LoadFile(LoadTab.FileName);

    private void SaveTab_FileOk(object sender, CancelEventArgs e) {
        if (Pad?.Items?.GetConnectedFormula() is not { IsDisposed: false } cf || !SaveFile(cf, SaveTab.FileName)) {
            e.Cancel = true;
            return;
        }

        btnLastFiles.AddFileName(cf.Filename, string.Empty);
        _lastFileName = cf.Filename;
    }

    #endregion
}
