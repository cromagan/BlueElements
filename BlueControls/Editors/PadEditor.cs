// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.EventArgs;
using System.Windows.Forms;

namespace BlueControls.Forms;

public partial class PadEditor : FormWithStatusBar {

    #region Fields

    private CollectionPadItem? _currentItemsForSideMenu;

    #endregion

    #region Constructors

    public PadEditor() : base() {
        // Dieser Aufruf ist für den Designer erforderlich.
        InitializeComponent();
        // Die Lupe ändert nur den Bildausschnitt.
        btnZoomIn.CheckedChanged += ZoomTool_CheckedChanged;
        btnZoomOut.CheckedChanged += ZoomTool_CheckedChanged;

        PadDesign.ItemClear();
        PadDesign.ItemAddRange(ItemsOf(Skin.AllStyles()));
        PadDesign.Text = PadDesign[0]?.KeyName ?? string.Empty;

        if (Pad?.Items is not null && Skin.HasStyles) {
            Pad.Items.SheetStyle = PadDesign.Text;
        }
    }

    #endregion

    #region Properties

    /// <summary>
    /// Ungleich leer: Das Pad ist schreibgeschützt und der Text wird als
    /// Hinweis über allen Items im CreativePad eingeblendet.
    /// Jegliche Bearbeitung wird unterbunden. Zoom und Verschieben bleiben möglich.
    /// </summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string NotEditableReason {
        get;
        set {
            value ??= string.Empty;
            if (field == value) { return; }
            field = value;
            if (Pad is { IsDisposed: false }) { Pad.NotEditableReason = value; }
            OnNotEditableReasonChanged();
        }
    } = string.Empty;

    #endregion

    #region Methods

    /// <summary>
    /// Passt die Bearbeitungswerkzeuge an den Schreibschutz der aktuellen Seite an.
    /// </summary>
    protected virtual void OnNotEditableReasonChanged() {
        var editable = Pad.CanEditItems;
        ckbRaster.Enabled = editable;
        txbRasterAnzeige.Enabled = editable;
        txbRasterFangen.Enabled = editable;
        grpDesign.Enabled = editable;
        tabElementEigenschaftenPanel.Enabled = editable;
    }

    protected override void Dispose(bool disposing) {
        if (disposing) {
            _currentItemsForSideMenu?.DoUpdateSideOptionMenu -= LastClickedItem_DoUpdateSideOptionMenu;
            Pad?.LastClickedItem?.DoUpdateSideOptionMenu -= LastClickedItem_DoUpdateSideOptionMenu;
            _currentItemsForSideMenu = null;
        }
        base.Dispose(disposing);
    }

    /// <summary>
    /// Wenn true, werden bei nicht angewähltem Item die Eigenschaften des
    /// Pads (ItemCollection) in der Seitenleiste angezeigt — z.B. um
    /// eine Referenztabelle auszuwählen. Der ConnectedFormulaEditor
    /// überschreibt dies mit false.
    /// </summary>
    protected virtual bool ShowPadPropertiesWhenNoItemSelected => true;

    protected virtual void Pad_ClickedItemChanged(object sender, System.EventArgs e) {
        Pad.LastClickedItem?.DoUpdateSideOptionMenu += LastClickedItem_DoUpdateSideOptionMenu;
        if (_currentItemsForSideMenu == Pad.Items) { LastClickedItem_DoUpdateSideOptionMenu(this, System.EventArgs.Empty); }
    }

    protected virtual void Pad_GotNewItemCollection(object sender, System.EventArgs e) {
        btnVorschauModus.SetChecked(() => Pad.ShowInPrintMode);

        OnNotEditableReasonChanged();

        if (Pad.Items is not null) {
            ckbRaster.SetChecked(() => Pad.Items.SnapMode == SnapMode.SnapToGrid);
            txbRasterAnzeige.Text = Pad.Items.GridShow.ToString1_2();
            txbRasterFangen.Text = Pad.Items.GridSnap.ToString1_2();
            PadDesign.Text = Pad.Items.SheetStyle;
        }

        SubscribeItemsForSideMenu();
    }

    private void btnAlsBildSpeichern_Click(object sender, System.EventArgs e) => Pad.OpenSaveDialog(string.Empty);

    private void btnArbeitsbreichSetup_Click(object sender, System.EventArgs e) => Pad.ShowWorkingAreaSetup();

    private void btnDruckerDialog_Click(object sender, System.EventArgs e) => Pad.Print();

    private void btnHintergrundFarbe_Click(object sender, System.EventArgs e) {
        if (!Pad.CanEditItems || Pad.Items is not { } page) { return; }

        ColorDia.Color = page.BackColor;
        if (ColorDia.ShowDialog() != DialogResult.OK || !Pad.CanEditItems || Pad.Items != page) { return; }
        page.BackColor = ColorDia.Color;
        Pad.Invalidate();
    }

    private void btnKeinHintergrund_Click(object sender, System.EventArgs e) {
        if (!Pad.CanEditItems || Pad.Items is null) { return; }

        Pad.Items.BackColor = Color.Transparent;
        Pad.Invalidate();
    }

    private void btnNoArea_Click(object sender, System.EventArgs e) {
        if (!Pad.CanEditItems || Pad.Items is null) { return; }

        Pad.Items.Endless = true;
        Pad.Invalidate();
    }

    private void btnPageSetup_Click(object sender, System.EventArgs e) => Pad.ShowPrinterPageSetup();

    private void btnVorschau_Click(object sender, System.EventArgs e) => Pad.ShowPrintPreview();

    private void btnVorschauModus_CheckedChanged(object sender, System.EventArgs e) => Pad.ShowInPrintMode = btnVorschauModus.Checked;

    private void btnZoom11_Click(object sender, System.EventArgs e) => Pad.Zoom = 1f;

    private void btnZoomFit_Click(object sender, System.EventArgs e) => Pad.ZoomFit();

    private void ckbRaster_CheckedChanged(object sender, System.EventArgs e) {
        if (!Pad.CanEditItems || Pad.Items is null || Pad.Items != _currentItemsForSideMenu) { return; }
        Pad.Items.SnapMode = ckbRaster.Checked ? SnapMode.SnapToGrid : SnapMode.Ohne;
    }

    private void LastClickedItem_DoUpdateSideOptionMenu(object? sender, System.EventArgs e) {
        if (Pad.LastClickedItem is { IsDisposed: false } item) {
            item.DoForm(tabElementEigenschaftenPanel);
            return;
        }

        if (ShowPadPropertiesWhenNoItemSelected) {
            Pad.Items?.DoForm(tabElementEigenschaftenPanel);
        } else {
            ((ISimpleEditor?)null).DoForm(tabElementEigenschaftenPanel);
        }
    }

    private void Pad_ClickedItemChanging(object sender, System.EventArgs e) => Pad.LastClickedItem?.DoUpdateSideOptionMenu -= LastClickedItem_DoUpdateSideOptionMenu;

    /// <summary>
    /// Aktualisiert die Seitenleiste bei Änderungen der aktiven Seite.
    /// </summary>
    private void SubscribeItemsForSideMenu() {
        if (ReferenceEquals(_currentItemsForSideMenu, Pad.Items)) { return; }
        if (_currentItemsForSideMenu is { IsDisposed: false } old) {
            old.DoUpdateSideOptionMenu -= LastClickedItem_DoUpdateSideOptionMenu;
        }

        _currentItemsForSideMenu = Pad.Items;

        if (_currentItemsForSideMenu is { IsDisposed: false } icpi) {
            icpi.DoUpdateSideOptionMenu += LastClickedItem_DoUpdateSideOptionMenu;
        }

        LastClickedItem_DoUpdateSideOptionMenu(this, System.EventArgs.Empty);
    }

    private void Pad_DrawModChanged(object sender, System.EventArgs e) => btnVorschauModus.SetChecked(() => Pad.ShowInPrintMode);

    private void ZoomTool_CheckedChanged(object? sender, System.EventArgs e) {
        Pad.ZoomToolActive = btnZoomIn.Checked || btnZoomOut.Checked;
        Pad.Cursor = Pad.ZoomToolActive ? Cursors.Cross : Cursors.Default;
    }

    private void Pad_MouseUp(object sender, MouseEventArgs e) {
        if (e.Button != MouseButtons.Left) { return; }
        if (btnZoomIn.Checked) { Pad.ZoomIn(e); } else if (btnZoomOut.Checked) { Pad.ZoomOut(e); }
    }

    private void PadDesign_ItemClicked(object sender, ListItemEventArgs e) {
        if (Pad.CanEditItems && Pad.Items is not null && Skin.HasStyles) {
            Pad.Items.SheetStyle = e.Item.KeyName;
        }
    }

    private void txbRasterAnzeige_TextChanged(object sender, System.EventArgs e) {
        if (!Pad.CanEditItems || Pad.Items is null || Pad.Items != _currentItemsForSideMenu || !txbRasterAnzeige.Visible || !txbRasterAnzeige.Text.IsNumeral()) { return; }
        var grid = FloatParse(txbRasterAnzeige.Text);
        if (float.IsFinite(grid) && grid >= 0) { Pad.Items.GridShow = grid; }
    }

    private void txbRasterFangen_TextChanged(object sender, System.EventArgs e) {
        if (!Pad.CanEditItems || Pad.Items is null || Pad.Items != _currentItemsForSideMenu || !txbRasterFangen.Visible || !txbRasterFangen.Text.IsNumeral()) { return; }
        var grid = FloatParse(txbRasterFangen.Text);
        if (float.IsFinite(grid) && grid > 0) { Pad.Items.GridSnap = grid; }
    }

    #endregion

}
