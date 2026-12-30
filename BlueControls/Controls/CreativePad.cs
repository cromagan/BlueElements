// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.Designer_Support;
using BlueControls.EventArgs;
using BlueControls.PadItems.Abstract;
using BlueBasics.Structs;
using System.Collections.ObjectModel;
using System.Drawing.Printing;
using System.Runtime.CompilerServices;
using Cursors = System.Windows.Forms.Cursors;

namespace BlueControls.Controls;

[Designer(typeof(BasicDesigner))]
[DefaultEvent(nameof(Click))]
public partial class CreativePad : ZoomPad, IContextMenu, INotifyPropertyChanged {

    #region Fields

    private readonly List<IMoveable> _itemsToMove = [];
    private CollectionPadItem? _items;
    private PointF? _dragOrigin;
    private PadItem? _hoverItem;
    private string? _hoverQuickInfo;
    private bool _movingItems;
    private bool _repairPrinterDataPrepaired;

    /// <summary>
    /// Element, das nach dem Ziehen eines einzelnen Griffs wieder ausgewählt wird.
    /// </summary>
    private PadItem? _singlePointOwner;

    #endregion

    #region Constructors

    public CreativePad(CollectionPadItem page, RowItem? row) : this() {
        Items = page;
        Unselect();

        if (row is not null) {
            Items.ResetVariables();
            Items.ReplaceVariables(row);
        }
    }

    public CreativePad() : base() {
        // Dieser Aufruf ist für den Windows Form-Designer erforderlich.
        InitializeComponent();
        // Initialisierungen nach dem Aufruf InitializeComponent() hinzufügen
        Items = [];
    }

    #endregion

    #region Events

    public event PrintEventHandler? BeginnPrint;

    public event EventHandler? ClickedItemChanged;

    public event EventHandler? ClickedItemChanging;

    public event EventHandler? DrawModeChanged;

    public event EventHandler? GotNewItemCollection;

    public event EventHandler<System.EventArgs>? ItemRemoved;

    public event PrintPageEventHandler? PrintPage;

    public event PropertyChangedEventHandler? PropertyChanged;

    #endregion

    #region Properties

    [DefaultValue(100)]
    public int CanvasMargin {
        get;
        set {
            if (value == field) { return; }
            field = value;
            OnPropertyChanged();
        }
    } = 100;

    [DefaultValue(true)]
    public bool ContextMenuDefault { get; set; } = true;

    public override bool ControlMustPressedForZoomWithWheel => false;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal bool ZoomToolActive { get; set; }

    [DefaultValue(null)]
    public ReadOnlyCollection<ListItem>? CustomContextMenuItems { get; set; }

    [Browsable(false)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public CollectionPadItem? Items {
        get => _items;
        set {
            if (_items == value) { return; }

            Unselect();

            UnRegisterEvents();

            _items = value;
            _hoverItem = null;
            LastClickedItem = null;

            // Anzeigeoptionen gehören zur Ansicht. Die gespeicherten Seiteneinstellungen bleiben erhalten.
            _repairPrinterDataPrepaired = false;

            RegisterEvents();
            Invalidate_MaxBounds();
            ZoomFit();
            Invalidate();
            OnGotNewItemCollection();
            OnPropertyChanged();
        }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public PadItem? LastClickedItem {
        get;
        set {
            if (field == value) { return; }
            OnClickedItemChanging();
            field = value;
            OnClickedItemChanged();
        }
    }

    internal bool CanEditItems => NotEditableReason.Length == 0 && _items is { CanEditItems: true };

    /// <summary>
    /// Sperrt die Bearbeitung und zeigt den Grund an. Die Ansicht bleibt bedienbar.
    /// </summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string NotEditableReason {
        get;
        set {
            value ??= string.Empty;
            if (field == value) { return; }
            field = value;
            if (value.Length > 0) {
                Unselect();
                LastClickedItem = null;
            }
            Invalidate();
        }
    } = string.Empty;

    /// <summary>
    /// Zeigt den Arbeitsbereich so an, wie er später gedruckt wird.
    /// </summary>
    [DefaultValue(false)]
    public bool ShowInPrintMode {
        get;
        set {
            if (field == value) { return; }
            field = value;
            OnDrawModeChanged();
            Unselect();
            OnPropertyChanged();
        }
    } = false;

    [DefaultValue(false)]
    public bool ShowJointPoint {
        get;
        set {
            if (field == value) { return; }
            field = value;
            OnDrawModeChanged();
            Unselect();
            OnPropertyChanged();
        }
    }

    protected override bool ShowSliderX => true;
    protected override int SmallChangeY => 5;

    #endregion

    #region Methods

    public static void DrawNotEditableOverlay(Graphics gr, Rectangle drawArea, ImageCode imageCode, string text, States state) {
        // Halbtransparenter Schleier signalisiert die Schreibsperre,
        // lässt die Items darunter aber erkennbar.
        using var veil = new SolidBrush(Color.FromArgb(210, 255, 255, 255));
        gr.FillRectangle(veil, drawArea);

        var maxWidth = Math.Max(50, Math.Min(drawArea.Width - 20, 600) - (2 * Skin.Padding));

        using var extText = new ExtText(Design.Badge_Warning, state) {
            Ausrichtung = Alignment.Top_Left,
            TextDimensions = new Size(maxWidth, 500),
            HtmlText = $"<Imagecode={imageCode}> " + text
        };

        var bannerRect = new Rectangle(
            drawArea.X + ((drawArea.Width - extText.WidthControl - (2 * Skin.Padding)) / 2),
            drawArea.Y + (3 * Skin.Padding),
            extText.WidthControl + (2 * Skin.Padding),
            extText.HeightControl + (2 * Skin.Padding));

        Skin.Draw_Back(gr, Design.Badge_Warning, state, bannerRect, null, false);
        extText.Draw(gr, 1, bannerRect.X + Skin.Padding, bannerRect.Y + Skin.Padding);
        Skin.Draw_Border(gr, Design.Badge_Warning, state, bannerRect);
    }

    public void CopyPrinterSettingsToWorkingArea() {
        if (!CanEditItems || _items is null) { return; }
        if (DruckerDokument.DefaultPageSettings.Landscape) {
            _items.Breite = PixelToMm(DruckerDokument.DefaultPageSettings.PaperSize.Height, 100);
            _items.Höhe = PixelToMm(DruckerDokument.DefaultPageSettings.PaperSize.Width, 100);
            _items.RandinMm = new Padding((int)Math.Round(PixelToMm(DruckerDokument.DefaultPageSettings.Margins.Left, 100)), (int)Math.Round(PixelToMm(DruckerDokument.DefaultPageSettings.Margins.Top, 100)), (int)Math.Round(PixelToMm(DruckerDokument.DefaultPageSettings.Margins.Right, 100)), (int)Math.Round(PixelToMm(DruckerDokument.DefaultPageSettings.Margins.Bottom, 100)));
        } else {
            // Hochformat
            _items.Breite = PixelToMm(DruckerDokument.DefaultPageSettings.PaperSize.Width, 100);
            _items.Höhe = PixelToMm(DruckerDokument.DefaultPageSettings.PaperSize.Height, 100);
            _items.RandinMm = new Padding((int)Math.Round(PixelToMm(DruckerDokument.DefaultPageSettings.Margins.Left, 100)), (int)Math.Round(PixelToMm(DruckerDokument.DefaultPageSettings.Margins.Top, 100)), (int)Math.Round(PixelToMm(DruckerDokument.DefaultPageSettings.Margins.Right, 100)), (int)Math.Round(PixelToMm(DruckerDokument.DefaultPageSettings.Margins.Bottom, 100)));
        }
    }

    public List<ListItem>? GetContextMenuItems(object? hotItem) {
        if (!CanEditItems || hotItem is PadItem { ParentPage.CanEditItems: false }) { return null; }

        List<ListItem> contextMenu = [];

        if (hotItem is PadItem bpi) {
            LastClickedItem = bpi;
            contextMenu.Add(ItemOf("Allgemeine Element-Aktionen", true));
            contextMenu.Add(ItemOf("Objekt duplizieren", ImageCode.Kopieren, ContextMenu_Duplicate, hotItem is ICloneable));
            //contextMenu.Add(ItemOf("Objekt auf anderes Blatt verschieben", ImageCode.Datei, ContextMenu_Page, ContextMenuHotItem is IStringable));
            //contextMenu.Add(ItemOf("Objekt mit Punkten automatisch verbinden", ImageCode.HäkchenDoppelt, ContextMenu_Connect, hotItem is IStringable));
            contextMenu.Add(Separator());
            contextMenu.Add(ItemOf("In den Vordergrund", ImageCode.InDenVordergrund, ContextMenu_Vordergrund, true));
            contextMenu.Add(ItemOf("In den Hintergrund", ImageCode.InDenHintergrund, ContextMenu_Hintergrund, true));
            contextMenu.Add(ItemOf("Eine Ebene nach vorne", ImageCode.EbeneNachVorne, ContextMenu_Vorne, true));
            contextMenu.Add(ItemOf("Eine Ebene nach hinten", ImageCode.EbeneNachHinten, ContextMenu_Hinten, true));

            return contextMenu;
        }

        LastClickedItem = null;

        //if (hotItem is PointM) {
        //    contextMenu.Add(ItemOf("Umbenennen", QuickImage.Get(ImageCode.Stift), ContextMenu_Umbenennen, true, string.Empty));
        //    contextMenu.Add(ItemOf("Verschieben", QuickImage.Get(ImageCode.Mauspfeil), ContextMenu_Verschieben, true, string.Empty));
        //    contextMenu.Add(ItemOf("Löschen", QuickImage.Get(ImageCode.Kreuz), ContextMenu_Löschen, true, string.Empty));
        //}

        return contextMenu;
    }

    public void OnItemRemoved() => ItemRemoved?.Invoke(this, System.EventArgs.Empty);

    public void OpenSaveDialog(string title) {
        title = title.RemoveChars(Char_DateiSonderZeichen);
        PicsSave.FileName = title + ".png";
        PicsSave.ShowDialog();
    }

    //public void OnItemInternalChanged(ListEventArgs e) => ItemInternalChanged?.Invoke(this, e);
    public void Print() {
        DruckerDokument.DefaultPageSettings.Margins = new Margins(0, 0, 0, 0);
        if (PrintDialog1.ShowDialog() == System.Windows.Forms.DialogResult.OK) {
            PrintDialog1.Document?.Print();
        }
        RepairPrinterData();
    }

    public void SelectItem(IMoveable? item, bool additional) {
        if (!additional) { _itemsToMove.Clear(); }
        if (item is not null && !_itemsToMove.Contains(item)) { _itemsToMove.Add(item); }

        Invalidate();
    }

    public void ShowPrinterPageSetup() {
        RepairPrinterData();
        var data = PageSetupData.FromPrintDocument(DruckerDokument);
        if (!InputBoxEditor.Edit(data)) { return; }
        data.ApplyTo(DruckerDokument);
    }

    public void ShowPrintPreview() {
        DruckerDokument.DefaultPageSettings.Margins = new Margins(0, 0, 0, 0);
        PrintPreviewDialog1.ShowDialog();
        RepairPrinterData();
    }

    public void ShowWorkingAreaSetup() {
        if (!CanEditItems || _items is not { } page) { return; }

        var oriD = new PageSetupData {
            BreiteMm = page.Breite,
            HöheMm = page.Höhe,
            RandObenMm = page.RandinMm.Top,
            RandUntenMm = page.RandinMm.Bottom,
            RandLinksMm = page.RandinMm.Left,
            RandRechtsMm = page.RandinMm.Right
        };

        if (!InputBoxEditor.Edit(oriD) || !CanEditItems || _items != page) { return; }

        page.Breite = oriD.BreiteMm;
        page.Höhe = oriD.HöheMm;
        page.RandinMm = new Padding(
            (int)Math.Round(oriD.RandLinksMm),
            (int)Math.Round(oriD.RandObenMm),
            (int)Math.Round(oriD.RandRechtsMm),
            (int)Math.Round(oriD.RandUntenMm));

        Invalidate_MaxBounds();
    }

    public void Unselect() {
        _dragOrigin = null;
        _singlePointOwner = null;
        _itemsToMove.Clear();
        Invalidate();
    }

    internal void AddCentered(PadItem it) {
        if (!CanEditItems || _items is null) { return; }
        var pos = MiddleOfVisiblesScreen();
        var wid = Math.Clamp((int)((Width + Zoom) * 0.8), 10, 200);
        var he = Math.Clamp((int)((Height + Zoom) * 0.8), 10, 200);

        it.InitialPosition(pos.X - (wid / 2), pos.Y - (he / 2), wid, he);

        _items.Add(it);
        if (it.ParentPage == _items) {
            SelectItem(it, false);
            LastClickedItem = it;
        }
    }

    internal Point MiddleOfVisiblesScreen() => new(
        (int)(((float)Width / 2 - OffsetX) / Zoom),
        (int)(((float)Height / 2 - OffsetY) / Zoom)
    );

    protected override RectangleF CalculateCanvasMaxBounds() {
        if (_items?.CanvasUsedArea is not { } a) { return new RectangleF(0, 0, 0, 0); }

        return new RectangleF(a.Left - CanvasMargin, a.Top - CanvasMargin, a.Width + (CanvasMargin * 2), a.Height + (CanvasMargin * 2));
    }

    protected override void Dispose(bool disposing) {
        if (disposing) {
            BeginnPrint = null;
            ClickedItemChanged = null;
            ClickedItemChanging = null;
            DrawModeChanged = null;
            GotNewItemCollection = null;
            ItemRemoved = null;
            PrintPage = null;
            PropertyChanged = null;
        }

        UnRegisterEvents();
        _items = null;
        base.Dispose(disposing);
    }

    protected virtual void DrawBackground(Graphics gr, Rectangle drawArea) {
        if (ShowInPrintMode) {
            gr.FillRectangle(Brushes.White, drawArea);
            return;
        }
        using var lgb = new LinearGradientBrush(drawArea, Color.White, Color.LightGray, LinearGradientMode.Vertical);
        gr.FillRectangle(lgb, drawArea);
    }

    protected override void DrawControl(Graphics gr, States state) {
        if (IsDisposed) { return; }

        base.DrawControl(gr, state);

        var controla = AvailableControlPaintArea;

        DrawBackground(gr, controla);

        DrawCreativePadItems(gr, controla);

        Skin.Draw_Border(gr, Design.Table_And_Pad, state, DisplayRectangle);

        if (!string.IsNullOrEmpty(NotEditableReason)) {
            DrawNotEditableOverlay(gr, controla, ImageCode.Warnung, "Schreibgeschützt: " + NotEditableReason, States.Standard);
        }
    }

    protected virtual void DrawCreativePadItems(Graphics gr, Rectangle drawArea) {
        if (_items is not { IsDisposed: false } || !float.IsFinite(Zoom) || Zoom < 0.00001f) { return; }

        var position = _items.CanvasUsedArea.CanvasToControl(Zoom, OffsetX, OffsetY, false);
        _items.DrawItems(gr, drawArea, position, Zoom, OffsetX, OffsetY, ShowInPrintMode, false, ShowJointPoint);
        if (!ShowInPrintMode) { _items.DrawFrame(gr, position, Zoom); }

        #region Dann die selektierten Punkte

        foreach (var thisItem in _itemsToMove) {
            // Punkte und Auswahlrahmen verwenden dieselbe Ansicht wie die Trefferprüfung.
            var bpi = thisItem as PadItem ?? _singlePointOwner;
            if (bpi is not { IsDisposed: false, Enabled: true }) { continue; }

            var (ez, ex, ey) = GetEffectiveViewForItem(bpi);
            var radius = 4;
            if (bpi is SizeableRectanglePadItem or FixedRectanglePadItem) {
                var area = bpi.CanvasUsedArea;
                radius = Math.Clamp((int)(Math.Min(area.Width, area.Height) * ez / 5), 1, 4);
            }

            // Die Gelenkpunkte der Comics liegen bereits auf der Seite.
            var design = thisItem is PointM ? Design.HandlePoint_Ghost : Design.HandlePoint;
            PadItem.DrawPoints(gr, bpi.MovablePoint, ez, ex, ey, design, States.Standard, false, radius);
            if (thisItem is PointM p2) {
                p2.Draw(gr, ez, ex, ey, Design.HandlePoint, States.Standard, radius);
            }
        }

        #endregion
    }

    protected IMoveable? GetHotItem(CanvasMouseEventArgs? e, bool topLevel, bool mustEnabled) {
        if (e is null || Items is null) { return null; }

        return Items.HotItem(e.ControlPoint, topLevel, mustEnabled, Zoom, OffsetX, OffsetY);
    }

    protected override bool IsInputKey(System.Windows.Forms.Keys keyData) =>
            // http://technet.microsoft.com/de-de/subscriptions/control.isinputkey%28v=vs.100%29
            // Wenn diese NICHT ist, geht der Fokus weg, sobald der cursor gedrückt wird.
            // Ganz wichtig diese Routine!
            keyData is System.Windows.Forms.Keys.Up or
                       System.Windows.Forms.Keys.Down or
                       System.Windows.Forms.Keys.Left or
                       System.Windows.Forms.Keys.Right;

    protected override void OnKeyUp(System.Windows.Forms.KeyEventArgs e) {
        // Ganz seltsam: Wird BAse.OnKeyUp IMMER ausgelöst, passiert folgendes:
        // Wird ein Objekt gelöscht, wird anschließend das OnKeyUp Ereignis nicht mehr ausgelöst.
        base.OnKeyUp(e);
        if (!CanEditItems) { return; }

        var parentCollection = ParentCollectionOfSelectedItems();
        if (parentCollection is not { CanEditItems: true }) { return; }

        var multi = 1f;
        if (parentCollection.SnapMode == SnapMode.SnapToGrid && float.IsFinite(parentCollection.GridSnap)) {
            multi = MmToPixel(parentCollection.GridSnap, CollectionPadItem.Dpi);
        }
        if (multi < 1) { multi = 1f; }
        switch (e.KeyCode) {
            case System.Windows.Forms.Keys.Delete:

            case System.Windows.Forms.Keys.Back: {
                    var itemsDoDelete = _itemsToMove.OfType<PadItem>().ToList();
                    Unselect();
                    foreach (var bi in itemsDoDelete) {
                        if (bi.ParentPage is CollectionPadItem { IsDisposed: false } p) {
                            p.Remove(bi);
                        }
                    }
                    break;
                }

            case System.Windows.Forms.Keys.Up:
                MoveItems(0, -multi, false, parentCollection);
                break;

            case System.Windows.Forms.Keys.Down:
                MoveItems(0, multi, false, parentCollection);
                break;

            case System.Windows.Forms.Keys.Left:
                MoveItems(-multi, 0, false, parentCollection);
                break;

            case System.Windows.Forms.Keys.Right:
                MoveItems(multi, 0, false, parentCollection);
                break;
        }
    }

    protected override void OnMouseDown(CanvasMouseEventArgs e) {
        base.OnMouseDown(e);

        if (ZoomToolActive || !CanEditItems) { return; }

        _hoverItem = null;
        QuickInfo = string.Empty;
        if (e.Button != System.Windows.Forms.MouseButtons.Left) { return; }

        _dragOrigin = null;
        _singlePointOwner = null;
        // Sichtbare Griffe in Bildschirmkoordinaten vor den Boxen prüfen.
        var (owner, point) = GetHotPoint(e.ControlPoint);
        if (owner is not null && point is not null) {
            _singlePointOwner = owner;
            SelectItem(point, false);
            _dragOrigin = e.ControlPoint;
            LastClickedItem = owner;
            return;
        }

        if (GetHotItem(e, false, true) is not PadItem { ParentPage: { CanEditItems: true } parent } item) {
            Unselect();
            LastClickedItem = null;
            return;
        }

        var additional = ModifierKeys.HasFlag(System.Windows.Forms.Keys.Control);
        if (additional && _itemsToMove.Remove(item)) {
            LastClickedItem = _itemsToMove.Count > 0 ? _itemsToMove[^1] as PadItem : null;
            Invalidate();
            return;
        }
        if (!_itemsToMove.Contains(item)) {
            SelectItem(item, additional && ParentCollectionOfSelectedItems() == parent);
        }
        _dragOrigin = e.ControlPoint;
        LastClickedItem = item;
    }

    protected override void OnMouseMove(CanvasMouseEventArgs e) {
        base.OnMouseMove(e);

        if (ZoomToolActive || !CanEditItems) { return; }
        if (e.Button == System.Windows.Forms.MouseButtons.Left) {
            DragItems(e.ControlPoint);
            return;
        }
        if (e.Button != System.Windows.Forms.MouseButtons.None) { return; }

        var (owner, point) = GetHotPoint(e.ControlPoint);
        var it = owner ?? GetHotItem(e, false, true) as PadItem;
        if (point is not null && owner is not null) {
            if (!point.MoveXByMouse || !owner.MoveXByMouse) {
                Cursor = Cursors.SizeNS;
            } else if (!point.MoveYByMouse || !owner.MoveYByMouse) {
                Cursor = Cursors.SizeWE;
            } else if (owner is SizeableRectanglePadItem) {
                Cursor = (point.X < owner.JointMiddle.X) == (point.Y < owner.JointMiddle.Y) ? Cursors.SizeNWSE : Cursors.SizeNESW;
            } else {
                Cursor = Cursors.SizeAll;
            }
        } else if (it is not null && _itemsToMove.Contains(it) && it.ParentPage is { CanEditItems: true }) {
            if (!it.MoveXByMouse) {
                Cursor = it.MoveYByMouse ? Cursors.SizeNS : Cursors.Default;
            } else {
                Cursor = it.MoveYByMouse ? Cursors.SizeAll : Cursors.SizeWE;
            }
        } else if (Cursor == Cursors.SizeNS || Cursor == Cursors.SizeWE || Cursor == Cursors.SizeNWSE || Cursor == Cursors.SizeNESW || Cursor == Cursors.SizeAll) {
            Cursor = Cursors.Default;
        }

        var info = it?.QuickInfo;
        if (_hoverItem == it && _hoverQuickInfo == info) { return; }
        _hoverItem = it;
        _hoverQuickInfo = info;
        if (it is not null) {
            var summary = Summary(it.GetType());
            QuickInfo = !string.IsNullOrEmpty(info) ? info + "<br><hr><br>" + summary : summary;
        } else {
            QuickInfo = string.Empty;
        }
    }

    protected override void OnMouseUp(CanvasMouseEventArgs e) {
        base.OnMouseUp(e);
        if (ZoomToolActive || !CanEditItems) { EndDrag(); return; }

        switch (e.Button) {
            case System.Windows.Forms.MouseButtons.Left:
                DragItems(e.ControlPoint);
                EndDrag();
                break;

            case System.Windows.Forms.MouseButtons.Right:
                ((IContextMenu)this).ContextMenuShow(GetHotItem(e, false, true));
                break;
        }
        Invalidate();
    }

    protected override void OnMouseCaptureChanged(System.EventArgs e) {
        base.OnMouseCaptureChanged(e);
        if (!Capture) { EndDrag(); }
    }

    protected override void OnSizeChanged(System.EventArgs e) {
        Unselect();
        base.OnSizeChanged(e);
    }

    private void _Items_FragmentChanged(object? sender, FragmentChangedEventArgs e) {
        if (IsDisposed) { return; }

        // Struktur-Änderungen der Elemente kommen als ItemAdd/ItemRemove-Journal-Sätze.
        if ((FragmentTagType)e.TypeSelector is FragmentTagType.ItemAdd or FragmentTagType.ItemRemove) {
            OnPropertyChanged(nameof(Items));
        }

        if ((FragmentTagType)e.TypeSelector == FragmentTagType.ItemRemove) {
            Unselect();
            LastClickedItem = null;
            _hoverItem = null;
            OnItemRemoved();
        }

        if (_movingItems) { return; }
        Invalidate_MaxBounds();
        // Beim Ziehen über den Rand muss der Zoom stabil bleiben.
        if (_items is null || !_items.Any() || Fitting && !MousePressing) {
            ZoomFit();
        }
    }

    //private void ContextMenu_Connect(object? sender, ContextMenuEventArgs e) {
    //    if (e.HotItem is not PadItem item) { return; }
    //    if (item is not ComicCompPadItem ccpi) { return; }
    //    foreach (var pt in ccpi.JointPoints) {
    //        var p = Items?.GetJointPoint(pt.KeyName, item);
    //        if (p is not null) {
    //            ccpi.ConnectJointPoint(pt, p);
    //            return;
    //        }
    //    }
    //}

    private void ContextMenu_Duplicate(object? sender, ContextMenuEventArgs e) {
        if (!CanEditItems || e.HotItem is not PadItem { IsDisposed: false, ParentPage: { CanEditItems: true } parent } item) { return; }
        if (item.Clone() is not PadItem clonedapi) { return; }
        clonedapi.GetNewIdsForEverything();
        var delta = parent.SnapMode == SnapMode.SnapToGrid ? MmToPixel(parent.GridSnap, CollectionPadItem.Dpi) : 0f;
        if (!float.IsFinite(delta) || delta <= 0) { delta = 12f / GetEffectiveViewForItem(item).zoom; }
        if (float.IsFinite(delta)) { clonedapi.Move(delta, delta, false); }
        parent.Add(clonedapi);
        if (clonedapi.ParentPage == parent) {
            SelectItem(clonedapi, false);
            LastClickedItem = clonedapi;
        }
    }

    //private void ContextMenu_Page(object sender, ListItemEventArgs e) {
    //    if (e.Data is not PadItem item) { return; }
    //    item.Pagex = InputBox.Show("Seite:", item.Pagex, BlueBasics.FormatSystemname.Instance);
    //    Unselect();
    //}

    private void ContextMenu_Hinten(object? sender, ContextMenuEventArgs e) {
        if (!CanEditItems || e.HotItem is not PadItem { IsDisposed: false, ParentPage: { CanEditItems: true } icpi } item) { return; }
        icpi.EineEbeneNachHinten(item);
    }

    private void ContextMenu_Hintergrund(object? sender, ContextMenuEventArgs e) {
        if (!CanEditItems || e.HotItem is not PadItem { IsDisposed: false, ParentPage: { CanEditItems: true } icpi } item) { return; }
        icpi.SendToBack(item);
    }

    //private void ContextMenu_Löschen(object? sender, ContextMenuEventArgs e) {
    //    if (e.HotItem is not PointM pm) { return; }
    //    if (pm.Parent is ComicCompPadItem ccpi) {
    //        ccpi.JointPoints.Remove(pm);
    //    }
    //}

    //private void ContextMenu_Umbenennen(object? sender, ContextMenuEventArgs e) {
    //    if (e.HotItem is not PointM pm) { return; }
    //    var t = InputBox.Show("Neuer Name:", pm.KeyName, SystemName.Instance);
    //    if (!string.IsNullOrEmpty(t)) {
    //        pm.KeyName = t;
    //    }
    //}

    //private void ContextMenu_Verschieben(object? sender, ContextMenuEventArgs e) {
    //    if (e.HotItem is not PointM pm) { return; }
    //    var tn = InputBox.Show("Zu welchem Punkt:", pm.KeyName, SystemName.Instance);
    //    if (!string.IsNullOrEmpty(tn)) {
    //        if (pm.Parent is PadItem api2) {
    //            var p = Items?.GetJointPoint(tn, api2);
    //            if (p is not null) {
    //                pm.SetTo(p.X, p.Y, true);
    //            }
    //        }
    //    }
    //}

    private void ContextMenu_Vordergrund(object? sender, ContextMenuEventArgs e) {
        if (!CanEditItems || e.HotItem is not PadItem { IsDisposed: false, ParentPage: { CanEditItems: true } icpi } item) { return; }
        icpi.BringToFront(item);
    }

    private void ContextMenu_Vorne(object? sender, ContextMenuEventArgs e) {
        if (!CanEditItems || e.HotItem is not PadItem { IsDisposed: false, ParentPage: { CanEditItems: true } icpi } item) { return; }
        icpi.EineEbeneNachVorne(item);
    }

    private void DruckerDokument_BeginPrint(object? sender, PrintEventArgs e) => OnBeginnPrint(e);

    private void DruckerDokument_PrintPage(object? sender, PrintPageEventArgs e) {
        e.HasMorePages = false;
        OnPrintPage(e);
        using var i = _items?.ToBitmap(3);
        if (i is null || e.Graphics is not { } g) { return; }
        g.DrawImageInRectAspectRatio(i, 0, 0, e.PageBounds.Width, e.PageBounds.Height);
    }

    private (float zoom, float offsetX, float offsetY) GetEffectiveViewForItem(PadItem item) {
        if (item.ParentPage is not { } parentIcpi || parentIcpi == _items) {
            return (Zoom, OffsetX, OffsetY);
        }

        var (pz, px, py) = GetEffectiveViewForItem(parentIcpi);
        if (!parentIcpi.AutoZoomFit) { return (pz, px, py); }
        var positionControl = parentIcpi.CanvasUsedArea.CanvasToControl(pz, px, py, false);
        return CollectionPadItem.AlterView(positionControl, pz, px, py, true, parentIcpi.UsedAreaOfItems());
    }

    private (PadItem? owner, PointM? point) GetHotPoint(Point location) {
        PadItem? owner = null;
        PointM? hit = null;
        var nearest = float.MaxValue;
        for (var i = _itemsToMove.Count - 1; i >= 0; i--) {
            if (_itemsToMove[i] is not PadItem { IsDisposed: false, Enabled: true, ParentPage: { CanEditItems: true } parent } item) { continue; }
            var (zoom, x, y) = GetEffectiveViewForItem(item);
            if (item is SizeableRectanglePadItem) {
                var bounds = item.CanvasUsedArea.CanvasToControl(zoom, x, y, false);
                // Bei überlappenden Griffen bleibt die Mitte zum Verschieben frei.
                if (bounds.Width >= 3 && bounds.Height >= 3 && (bounds.Width < 20 || bounds.Height < 20) &&
                    Math.Abs(location.X - bounds.Left - bounds.Width / 2) < bounds.Width / 4 &&
                    Math.Abs(location.Y - bounds.Top - bounds.Height / 2) < bounds.Height / 4) { continue; }
            }
            CheckPoints(item.MovablePoint);
            if (!ShowInPrintMode && (parent == _items ? ShowJointPoint : parent.ShowJointPoints) && item is ComicCompPadItem comic) {
                CheckPoints(comic.JointPoints);
            }

            void CheckPoints(PointMCollection points) {
                foreach (var point in points) {
                    if (point.IsDisposed || !(item.MoveXByMouse && point.MoveXByMouse || item.MoveYByMouse && point.MoveYByMouse)) { continue; }
                    var p = point.CanvasToControl(zoom, x, y);
                    var dx = (float)p.X - location.X;
                    var dy = (float)p.Y - location.Y;
                    // Der ganze quadratische Griff ist greifbar, bei Überlappung zählt die nächste Mitte.
                    if (Math.Abs(dx) > 5 || Math.Abs(dy) > 5) { continue; }
                    var distance = dx * dx + dy * dy;
                    if (distance >= nearest) { continue; }
                    nearest = distance;
                    owner = item;
                    hit = point;
                }
            }
        }
        return (owner, hit);
    }

    private void DragItems(Point location) {
        if (_dragOrigin is not { } origin || _itemsToMove.Count == 0 || _movingItems) { return; }
        if (ParentCollectionOfSelectedItems() is not { CanEditItems: true } parent) { return; }
        var item = _singlePointOwner ?? _itemsToMove[0] as PadItem;
        if (item is null) { return; }
        var zoom = GetEffectiveViewForItem(item).zoom;
        if (!float.IsFinite(zoom) || zoom <= 0) { return; }

        var delta = MoveItems((location.X - origin.X) / zoom, (location.Y - origin.Y) / zoom, true, parent);
        if (_dragOrigin is null || delta.IsEmpty) { return; }
        // Nur den tatsächlich verschobenen Anteil verrechnen, der Rasterrest bleibt erhalten.
        _dragOrigin = new PointF(origin.X + delta.X * zoom, origin.Y + delta.Y * zoom);
    }

    private void EndDrag() {
        _dragOrigin = null;
        // Nach einem einzelnen Griff wieder das ganze Element auswählen.
        if (_singlePointOwner is not { } item) { return; }
        _singlePointOwner = null;
        SelectItem(item is { IsDisposed: false, Enabled: true, ParentPage.IsDisposed: false } ? item : null, false);
    }

    private PointF MoveItems(float canvasX, float canvasY, bool doSnap, CollectionPadItem parentCollection) {
        if (_itemsToMove.Count == 0 || _movingItems || !float.IsFinite(canvasX) || !float.IsFinite(canvasY)) { return PointF.Empty; }
        if (_singlePointOwner is { MoveXByMouse: false }) { canvasX = 0f; }
        if (_singlePointOwner is { MoveYByMouse: false }) { canvasY = 0f; }
        PointM? pointToMove = null;
        foreach (var thisIt in _itemsToMove) {
            if (!thisIt.MoveXByMouse) { canvasX = 0f; }
            if (!thisIt.MoveYByMouse) { canvasY = 0f; }
            if (thisIt is PointM p) { pointToMove = p; }
            if (pointToMove is null && thisIt is PadItem { PointsForSuccessfullyMove.Count: > 0 } bpi) {
                pointToMove = bpi.PointsForSuccessfullyMove[0];
            }
        }

        if (doSnap && pointToMove is not null && parentCollection.SnapMode == SnapMode.SnapToGrid && parentCollection.GridSnap >= 0.001f) {
            var multi = MmToPixel(parentCollection.GridSnap, CollectionPadItem.Dpi);
            if (multi > 0 && float.IsFinite(multi)) {
                if (canvasX != 0f) { canvasX = SnapToGrid(pointToMove.X, canvasX, multi); }
                if (canvasY != 0f) { canvasY = SnapToGrid(pointToMove.Y, canvasY, multi); }
            }
        }

        if (!float.IsFinite(canvasX) || !float.IsFinite(canvasY) || canvasX == 0f && canvasY == 0f) { return PointF.Empty; }
        _movingItems = true;
        try {
            for (var i = 0; i < _itemsToMove.Count; i++) {
                _itemsToMove[i].Move(canvasX, canvasY, doSnap);
            }
        } finally {
            _movingItems = false;
            Invalidate_MaxBounds();
        }
        return new PointF(canvasX, canvasY);
    }

    private void OnBeginnPrint(PrintEventArgs e) => BeginnPrint?.Invoke(this, e);

    private void OnClickedItemChanged() => ClickedItemChanged?.Invoke(this, System.EventArgs.Empty);

    private void OnClickedItemChanging() => ClickedItemChanging?.Invoke(this, System.EventArgs.Empty);

    private void OnDrawModeChanged() => DrawModeChanged?.Invoke(this, System.EventArgs.Empty);

    private void OnGotNewItemCollection() => GotNewItemCollection?.Invoke(this, System.EventArgs.Empty);

    private void OnPrintPage(PrintPageEventArgs e) => PrintPage?.Invoke(this, e);

    private void OnPropertyChanged([CallerMemberName] string propertyName = "unknown") => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

    private CollectionPadItem? ParentCollectionOfSelectedItems() {
        if (_items is not { IsDisposed: false }) { return null; }

        CollectionPadItem? first = null;
        foreach (var thisIt in _itemsToMove) {
            // Der Griff gehört zur selben Sammlung wie sein Besitzer.
            var item = thisIt is PointM { IsDisposed: false } ? _singlePointOwner : thisIt as PadItem;
            if (item is not { IsDisposed: false, Enabled: true, ParentPage: { IsDisposed: false } parent }) { return null; }
            first ??= parent;
            if (first != parent) { return null; }
        }
        return first ?? _items;
    }

    private void PicsSave_FileOk(object? sender, CancelEventArgs e) {
        if (e.Cancel || _items is null) { return; }
        _items.SaveAsBitmap(PicsSave.FileName);
    }

    private void RegisterEvents() {
        _items?.FragmentChanged += _Items_FragmentChanged;
    }

    private void RepairPrinterData() {
        if (_repairPrinterDataPrepaired || _items is null) { return; }
        _repairPrinterDataPrepaired = true;
        DruckerDokument.DocumentName = _items.Caption;
        var done = false;
        foreach (PaperSize ps in DruckerDokument.PrinterSettings.PaperSizes) {
            if (ps.Width == (int)Math.Round(MmToPixel(_items.Breite, 100)) && ps.Height == (int)Math.Round(MmToPixel(_items.Höhe, 100))) {
                done = true;
                DruckerDokument.DefaultPageSettings.PaperSize = ps;
                break;
            }
        }
        if (!done) {
            DruckerDokument.DefaultPageSettings.PaperSize = new PaperSize("Custom", (int)Math.Round(MmToPixel(_items.Breite, 100)), (int)Math.Round(MmToPixel(_items.Höhe, 100)));
        }
        DruckerDokument.DefaultPageSettings.PrinterResolution = DruckerDokument.DefaultPageSettings.PrinterSettings.PrinterResolutions[0];
        DruckerDokument.OriginAtMargins = true;
        DruckerDokument.DefaultPageSettings.Margins = new Margins((int)Math.Round(MmToPixel(_items.RandinMm.Left, 100)), (int)Math.Round(MmToPixel(_items.RandinMm.Right, 100)), (int)Math.Round(MmToPixel(_items.RandinMm.Top, 100)), (int)Math.Round(MmToPixel(_items.RandinMm.Bottom, 100)));
    }

    private static float SnapToGrid(float origin, float mouseMovedTo, float multi) =>
        MathF.Round((origin + mouseMovedTo) / multi, MidpointRounding.AwayFromZero) * multi - origin;

    private void UnRegisterEvents() {
        _items?.FragmentChanged -= _Items_FragmentChanged;
    }

    #endregion
}
