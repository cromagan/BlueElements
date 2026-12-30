// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.Controls;
using BlueControls.ControlStrategies;
using BlueControls.EventArgs;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Windows.Forms;

namespace BlueControls.TableElements;

/// <summary>
/// Basisklasse aller Zeilen-Elemente einer TableView. Diese Klasse ist
/// bewusst KEINE Ableitung von ListItem mehr — sie kapselt die
/// gesamte für TableView nötige Item-Plumbing (Positionierung, Zeichnen, Sortierung,
/// Disposing) selbst. Alle konkreten Zeilen-Typen leiten von TableElement ab.
/// </summary>
public abstract class TableElement : IStyleable, IComparable, IHasKeyName, IHasQuickInfo, INotifyPropertyChanged, IDisposableExtended {

    #region Fields

    /// <summary>
    /// Canvas-Pixel pro Indent-Stufe. Jede Kapitel-Ebene rückt die Spalten
    /// um diesen Wert nach rechts ein.
    /// </summary>
    public const int IndentWidth = 20;

    public static readonly Brush TableHeadOverlayBrush = new SolidBrush(Color.FromArgb(80, 200, 200, 200));
    private volatile int _isDisposedFlag;
    private Size _untrimmedCanvasSize = Size.Empty;

    #endregion

    #region Constructors

    protected TableElement(string keyname, ColumnViewCollection? arrangement, string alignsToCaption) {
        KeyName = string.IsNullOrEmpty(keyname) ? GetUniqueKey() : keyname;
        if (string.IsNullOrEmpty(KeyName)) { Develop.DebugError("Interner Name nicht vergeben."); }
        CanvasPosition = Rectangle.Empty;
        UserDefCompareKey = string.Empty;
        Arrangement = arrangement;
        AlignsToChapter = alignsToCaption;
    }

    #endregion

    #region Events

    public event EventHandler? CompareKeyChanged;

    public event EventHandler? Disposed;

    public event PropertyChangedEventHandler? PropertyChanged;

    #endregion

    #region Properties

    /// <summary>
    /// Großschreibung
    /// </summary>
    public string AlignsToChapter {
        get;
        private init => field = value.ToUpperInvariant();
    }

    public ColumnViewCollection? Arrangement {
        get;
        set {
            if (field == value) { return; }

            field = value;
            Invalidate_UntrimmedCanvasSize();
            OnPropertyChanged();
        }
    }

    public Rectangle CanvasPosition {
        get;
        set {
            if (field.Equals(value)) { return; }
            field = value;
            OnPropertyChanged();
        }
    }

    public bool IgnoreYOffset {
        get;
        set {
            if (field == value) { return; }
            field = value;
            OnPropertyChanged();
        }
    }

    public int Indent {
        get;
        set {
            if (field == value) { return; }
            field = value;
            OnPropertyChanged();
        }
    }

    public bool IsDisposed => _isDisposedFlag == 1;

    public string KeyName { get; init; }

    public EventHandler<ContextMenuEventArgs>? LeftClickExecute { get; set; }

    // Es wird mit Zeilenschlüsseln gearbeitet
    public string QuickInfo { get; } = string.Empty;

    [DefaultValue(Win11)]
    public string SheetStyle {
        get;
        set {
            if (IsDisposed) { return; }

            if (field == value) { return; }

            field = value;
            OnPropertyChanged();
        }
    } = Win11;

    public string UserDefCompareKey {
        get;
        set {
            if (field == value) { return; }
            field = value;
            OnCompareKeyChanged();
            OnPropertyChanged();
        }
    }

    public bool Visible {
        get;
        set {
            if (field == value) { return; }
            field = value;
            OnPropertyChanged();
        }
    } = true;

    /// <summary>
    /// True: Erst Non Permanent, dann Permanent
    /// False: Alle der Reihe Nach
    /// </summary>
    protected abstract bool DoSpezialOrder { get; }

    #endregion

    #region Methods

    public string CompareKey() {
        if (!string.IsNullOrEmpty(UserDefCompareKey)) {
            if (UserDefCompareKey.Length > 0 && UserDefCompareKey[0] < 32) { Develop.DebugPrint("Sortierung inkorrekt: " + UserDefCompareKey); }

            return UserDefCompareKey;// + Constants.FirstSortChar + Parent?.IndexOf(this).ToString(Constants.Format_Integer6);
        }
        return GetCompareKey();
    }

    public int CompareTo(object? obj) {
        if (obj is TableElement tobj) {
            return string.Compare(CompareKey(), tobj.CompareKey(), StringComparison.OrdinalIgnoreCase);
        }

        Develop.DebugError("Falscher Objecttyp!");
        return 0;
    }

    /// <summary>
    /// Berechnung, die IgnoreYOffset berücksichtigt
    /// </summary>
    public Rectangle ControlPosition(float zoom, float offsetX, float offsetY) {
        if (IgnoreYOffset) { offsetY = 0; }

        return CanvasPosition.CanvasToControl(zoom, offsetX, offsetY, true);
    }

    public void Dispose() {
        Dispose(disposing: true);
        GC.SuppressFinalize(this);
    }

    public void Draw(Graphics gr, Rectangle visibleArea, float offsetX, float offsetY, Design controldesign, Design itemdesign, States state, bool drawBorderAndBack, string filterText, bool translate, Design checkboxDesign, float zoom) {
        if (itemdesign == Design.Undefined) { return; }

        var controlPos = ControlPosition(zoom, offsetX, offsetY);
        var p20 = IndentWidth.CanvasToControl(zoom) * Indent;
        var controlIndented = new Rectangle(controlPos.X + p20, controlPos.Y, controlPos.Width - p20, controlPos.Height);

        if (checkboxDesign != Design.Undefined) {
            var design = IsClickable()
                ? Skin.DesignOf(checkboxDesign, state)
                : Skin.DesignOf(checkboxDesign, States.Standard_Disabled);
            gr.DrawImageUnscaled(QuickImage.Get(design.Image, 12.CanvasToControl(zoom)), controlIndented.X + 4.CanvasToControl(zoom), controlIndented.Y + 3.CanvasToControl(zoom));
            controlIndented.X += 20.CanvasToControl(zoom);
            controlIndented.Width -= 20.CanvasToControl(zoom);
            if (state.HasFlag(States.Checked)) { state ^= States.Checked; }
        }

        if (state.HasFlag(States.Standard_Disabled)) {
            state &= ~(States.Standard_MouseOver | States.Standard_MousePressed | States.Standard_HasFocus);
        }

        DrawExplicit(gr, visibleArea, controlIndented, itemdesign, state, drawBorderAndBack, translate, offsetX, offsetY, zoom);
        if (drawBorderAndBack) {
            if (!string.IsNullOrEmpty(filterText) && !FilterMatch(filterText)) {
                var c1 = Skin.Color_Back(controldesign, States.Standard);// Standard als Notlösung, um nicht doppelt checken zu müssen
                c1 = c1.SetAlpha(160);
                var fb = BackgroundFill.GetBrush(c1);
                lock (fb) { gr.FillRectangle(fb, controlIndented); }
            }
        }
    }

    public virtual void Draw_Border(Graphics gr, ColumnViewItem viewItem, ColumnLineStyle lin, float xPos, float top, float bottom) => DrawLine(gr, lin, xPos, xPos, top, bottom);

    //      viewItem.GetRenderer(SheetStyle).Draw(gr, toDrawd, cellInThisTableRow, positionControl, cellInThisTableColumn.DoOpticalTranslation, (Alignment)cellInThisTableColumn.Alignx, _zoom);
    public virtual void Draw_ColumnBackGround(Graphics gr, ColumnViewItem viewItem, RectangleF positionControl, States state, Brush? rowcolor) {
        var brush = BackgroundFill.GetBrush(viewItem.BackColor_ColumnCell);
        lock (brush) { gr.FillRectangle(brush, positionControl); }
    }

    public virtual void Draw_ColumnContent(Graphics gr, ColumnViewItem viewItem, RectangleF positionControl, float scale, TranslationType translate, float offsetX, float offsetY, States state) { }

    public virtual void Draw_ColumnOverlay(Graphics gr, ColumnViewItem viewItem, RectangleF positionControl, States state) { }

    public virtual void Draw_LowerLine(Graphics gr, ColumnViewItem viewItem, ColumnLineStyle lin, float left, float right, float bottom) => DrawLine(gr, lin, left, right, bottom, bottom);

    public virtual void Draw_UpperLine(Graphics gr, ColumnLineStyle lin, float left, float right, float bottom) => DrawLine(gr, lin, left, right, bottom, bottom);

    public void DrawLine(Graphics gr, ColumnLineStyle lin, float left, float right, float top, float bottom) {
        if (IsDisposed) { return; }

        try {
            switch (lin) {
                case ColumnLineStyle.Ohne:
                    break;

                case ColumnLineStyle.Dünn:
                    gr.DrawLine(Skin.PenLinieDünn, left, top, right, bottom);
                    break;

                case ColumnLineStyle.Kräftig:
                    gr.DrawLine(Skin.PenLinieKräftig, left, top, right, bottom);
                    break;

                case ColumnLineStyle.Dick:
                    gr.DrawLine(Skin.PenLinieDick, left, top, right, bottom);
                    break;

                case ColumnLineStyle.ShadowRight:
                    var c = Skin.Color_Border(Design.Table_Lines_Thick, States.Standard);
                    gr.DrawLine(Skin.PenLinieKräftig, left, top, right, bottom);
                    var sp1 = BorderDraw.GetPen(Color.FromArgb(80, c.R, c.G, c.B), 1);
                    var sp2 = BorderDraw.GetPen(Color.FromArgb(60, c.R, c.G, c.B), 1);
                    var sp3 = BorderDraw.GetPen(Color.FromArgb(40, c.R, c.G, c.B), 1);
                    var sp4 = BorderDraw.GetPen(Color.FromArgb(20, c.R, c.G, c.B), 1);
                    lock (sp1) { gr.DrawLine(sp1, left + 1, top, right + 1, bottom); }
                    lock (sp2) { gr.DrawLine(sp2, left + 2, top, right + 2, bottom); }
                    lock (sp3) { gr.DrawLine(sp3, left + 3, top, right + 3, bottom); }
                    lock (sp4) { gr.DrawLine(sp4, left + 4, top, right + 4, bottom); }
                    break;

                default:
                    Develop.DebugPrint(lin);
                    break;
            }
        } catch { }
    }

    public virtual bool FilterMatch(string filterText) => KeyName.Contains(filterText, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Wird bei einem Doppelklick auf die Zeile aufgerufen. Die konkrete
    /// Zeilen-Implementierung übernimmt alle Prüfungen (Berechtigung,
    /// Spaltenzustand etc.) und fordert — wenn nötig — die <paramref name="tableView"/>
    /// auf, die eigentliche Editier-UI zu starten. Rückgabe <c>true</c>, wenn
    /// der Doppelklick verarbeitet wurde und die TableView keine weitere
    /// Standard-Aktion mehr ausführen soll.
    /// </summary>
    public virtual bool HandleDoubleClick(ColumnViewItem? mouseOverColumn, TableView tableView) => false;

    /// <summary>
    /// Wird bei einem Tastendruck aufgerufen, während diese Zeile unter dem
    /// Cursor liegt. Die konkrete Zeilen-Implementierung übernimmt die
    /// Zell-Aktionen (Ausschneiden, Kopieren, Einfügen, Editieren via F2,
    /// Löschen) — analog zu HandleDoubleClick, das von der
    /// TableView bei einem Doppelklick dispatcht wird.
    /// Die TableView behält dagegen die reinen Navigations-
    /// Tasten (Pfeile, Bild-Auf/Ab, Strg+F) selbst.
    /// </summary>
    public virtual void HandleKeyDown(ColumnViewItem? cursorColumn, TableView tableView, KeyEventArgs e) { }

    /// <summary>
    /// Wird bei MouseDown auf die Zeile aufgerufen. Die Basis setzt die
    /// Zelle als Cursor-Position und scrollt sie sichtbar. Überschreibungen
    /// ergänzen ihre eigenen Aktionen und rufen dabei — analog zu
    /// HandleDoubleClick — Routinen der
    /// <paramref name="tableView" /> direkt auf.
    /// </summary>
    public virtual void HandleMouseDown(ColumnViewItem? mouseOverColumn, TableView tableView, CanvasMouseEventArgs e) {
        tableView.EnsureVisible(mouseOverColumn, this);
        tableView.CursorPos_Set(mouseOverColumn, this, false);
    }

    /// <summary>
    /// Wird bei MouseMove ausgeführt, während diese Zeile unter dem Cursor
    /// liegt. Die Basis leert die QuickInfo; konkrete Elemente überschreiben
    /// sie und setzen ihre QuickInfo direkt auf <c>tableView.QuickInfo</c>
    /// (Zell-Koordinaten bei Bedarf über MousePositionInColumn).
    /// </summary>
    public virtual void HandleMouseMove(ColumnViewItem? mouseOverColumn, TableView tableView, CanvasMouseEventArgs e) {
        tableView.QuickInfo = string.Empty;
    }

    /// <summary>
    /// Wird bei einem Mausklick (MouseUp, linke Taste) auf die Zeile
    /// aufgerufen und ist das Gegenstück zu HandleDoubleClick.
    /// Die konkrete Implementierung übernimmt alle Prüfungen und Aktionen —
    /// inklusive Event und Invalidierung — selbst und ruft dafür Routinen
    /// der <paramref name="tableView" /> direkt auf.
    /// </summary>
    public virtual void HandleMouseUp(ColumnViewItem? mouseOverColumn, TableView tableView, CanvasMouseEventArgs e) { }

    public abstract int HeightInControl(ListBoxAppearance style, int columnWidth, Design itemdesign);

    public virtual bool IsClickable() => true;

    public void OnCompareKeyChanged() {
        if (IsDisposed) { return; }
        CompareKeyChanged?.Invoke(this, System.EventArgs.Empty);
    }

    public Size UntrimmedCanvasSize(Design itemdesign) {
        if (_untrimmedCanvasSize.IsEmpty) {
            _untrimmedCanvasSize = ComputeUntrimmedCanvasSize(itemdesign);
        }
        return _untrimmedCanvasSize;
    }

    internal bool IsVisible(Rectangle controlArea, float zoom, float offsetX, float offsetY) => Visible && ControlPosition(zoom, offsetX, offsetY).IntersectsWith(controlArea);

    /// <summary>
    /// Öffnet die Zelle nach Prüfung der Rechte und der verknüpften Zielzelle zur Bearbeitung.
    /// </summary>
    protected internal bool BeginCellEdit(TableView tableView, ColumnViewItem? viewItem, TableElement rowContainer, RowItem? row, string? chunkValue) {
        var notEditableReason = tableView.IsCellEditableInView(viewItem, rowContainer as RowTableElement, chunkValue, true);
        if (notEditableReason is { Length: > 0 } f) {
            TableView.NotEditableInfo(f);
            return true;
        }

        if (viewItem?.Column is not { IsDisposed: false } originalColumn) {
            TableView.NotEditableInfo("Keine Spalte angeklickt.");
            return true;
        }

        // Position und Stil stammen aus der sichtbaren Spalte, Werte und Strategie aus der Zielzelle.
        var contentHolderCellColumn = originalColumn;
        var contentHolderCellRow = row;
        if (contentHolderCellRow is { IsDisposed: false } cr && originalColumn.RelationType == RelationType.CellValues) {
            (contentHolderCellColumn, contentHolderCellRow, var linkedCellInfo, _) = cr.LinkedCellData(contentHolderCellColumn, true, true, false);
            if (linkedCellInfo.Length > 0) {
                TableView.NotEditableInfo(linkedCellInfo);
                return true;
            }
        }

        if (contentHolderCellColumn is not { IsDisposed: false }) {
            TableView.NotEditableInfo("Keine Spalte angeklickt.");
            return true;
        }

        var dia = contentHolderCellColumn.ControlStrategy;
        var strategy = ControlStrategy.Cached(dia);

        // Instant-Action-Strategien zeigen nichts an und reagieren nur auf den
        // einfachen Klick; ein Edit (Doppelklick, F2) bleibt wirkungslos.
        if (strategy.IsInstantAction) { return true; }

        if (strategy.NotEditableReason is { Length: > 0 } strategyReason) {
            TableView.NotEditableInfo(strategyReason);
            return true;
        }

        // Die Zielzeile während der Eingabe gegen fremde Schreibzugriffe sperren.
        if (contentHolderCellRow is { IsDisposed: false, Table: { } editTable } editRow) {
            var claimError = editTable.PrepareEdit(editRow.ChunkValue);

            if (claimError is { Length: > 0 }) {
                TableView.NotEditableInfo(claimError);
                return true;
            }
        }

        if (row is not null && (row.IsDisposed || contentHolderCellColumn.IsDisposed || contentHolderCellRow is not { IsDisposed: false })) {
            TableView.NotEditableInfo("Die Zelle wurde während des Ladens verworfen.");
            return true;
        }

        var cellText = contentHolderCellRow?.CellGetString(contentHolderCellColumn) ?? string.Empty;

        // Zellwert und Bearbeitungsziel bis zur Übernahme festhalten.
        void ApplyCellValue(string value) {
            var target = rowContainer as RowTableElement;
            if (target?.Row != row || viewItem.Column != originalColumn) {
                TableView.NotEditableInfo("Das Bearbeitungsziel wurde geändert.");
                return;
            }

            TableView.NotEditableInfo(TableView.UserEdited(tableView, value, viewItem, target,
                contentHolderCellRow is null ? null : (contentHolderCellRow, contentHolderCellColumn, cellText)));
        }

        if (strategy.SupportsSuggestions && !strategy.SupportsTextEdit) {
            // Dropdown benötigt ein echtes RowListItem als Container.
            if (rowContainer is not RowTableElement rli) { return true; }

            // Ein Dropdown für eine verknüpfte Spalte benötigt die aufgelöste Zielzeile.
            contentHolderCellColumn.AddSystemInfo("Edit in Table", UserName);

            // Aktuell ausgewählte Werte der Zelle als Startwert für das
            // Dropdown. Die Auswahlliste ermittelt TableView über
            // NeedsSuggestions einheitlich in BeginEdit.
            var ddValue = contentHolderCellRow is { IsDisposed: false } cr2
                ? string.Join('\r', cr2.CellGetList(contentHolderCellColumn))
                : string.Empty;

            // Position / Größe der Zelle berechnen, damit die
            // FlexiListBox an der richtigen Stelle
            // erscheint. Die tatsächliche Größe (größer als die Zelle)
            // wird in TableView.BeginEdit berechnet.
            var ddZoom = tableView.Zoom;
            var ddOffsetX = tableView.OffsetX;
            var ddOffsetY = tableView.OffsetY;
            var ddControlPos = rowContainer.ControlPosition(ddZoom, ddOffsetX, ddOffsetY);
            var ddIndentOffset = IndentWidth.CanvasToControl(ddZoom) * rowContainer.Indent;
            var ddLocation = new Point(viewItem.ControlColumnLeft(ddOffsetX) + ddIndentOffset, ddControlPos.Y);
            var ddSize = new Size(viewItem.ControlColumnWidth(), ddControlPos.Height);

            tableView.BeginEdit(
                dia,
                new Rectangle(ddLocation, ddSize),
                ddValue,
                ApplyCellValue,
                originalColumn,
                contentHolderCellColumn,
                contentHolderCellRow,
                null,
                new CellExtEventArgs(viewItem, rli),
                Skin.GetBlueFont(SheetStyle, PadStyles.Standard));
            return true;
        }

        contentHolderCellColumn.AddSystemInfo("Edit in Table", UserName);

        // Position und Größe des Eingabefelds.
        var zoom = tableView.Zoom;
        var offsetX = tableView.OffsetX;
        var offsetY = tableView.OffsetY;

        var controlPos = rowContainer.ControlPosition(zoom, offsetX, offsetY);

        // Spalte erlaubt Mehrzeiler, wird aber einzeilig angezeigt ->
        // Edit-Feld vergrößern, damit mehrzeilig getippt werden kann.
        if (originalColumn.MultiLine && controlPos.Height <= 30) {
            var lineCount = Math.Clamp(cellText.CountChar('\r') + 1, 3, 6);
            controlPos.Height = controlPos.Height * lineCount;
        }

        var indentOffset = IndentWidth.CanvasToControl(zoom) * rowContainer.Indent;
        var location = new Point(viewItem.ControlColumnLeft(offsetX) + indentOffset, controlPos.Y);
        var size = new Size(viewItem.ControlColumnWidth(), controlPos.Height);

        // Für ComboBox / Suggestions die Items vorab besorgen. Fallbacks
        // (z. B. Auswahl ohne Items) macht TableView.BeginEdit zentral.
        List<ListItem>? items = null;
        var renderer = viewItem.GetRenderer(rowContainer.SheetStyle);

        if (strategy.SupportsSuggestions) {
            items = ItemsOf(originalColumn, contentHolderCellRow, 1000, renderer);
        }

        tableView.BeginEdit(
            dia,
            new Rectangle(location, size),
            cellText,
            ApplyCellValue,
            originalColumn,
            null,
            null,
            items,
            null,
            Skin.GetBlueFont(SheetStyle, PadStyles.Standard));
        return true;
    }

    protected abstract Size ComputeUntrimmedCanvasSize(Design itemdesign);

    protected virtual void Dispose(bool disposing) {
        if (Interlocked.CompareExchange(ref _isDisposedFlag, 1, 0) != 0) { return; }
        OnDisposed();

        if (disposing) {
            Arrangement = null;
            PropertyChanged = null;
            CompareKeyChanged = null;
            LeftClickExecute = null;
            Disposed = null;
        }
    }

    protected virtual void DrawExplicit(Graphics gr, Rectangle visibleAreaControl, RectangleF positionControl, Design itemdesign, States state, bool drawBorderAndBack, bool translate, float offsetX, float offsetY, float zoom) {
        if (Arrangement is null) { return; }

        // Indent auf die Spalten-Position anwenden — sonst würde der in Draw
        // berechnete controlIndented-Bereich für die Spalten ignoriert.
        var indentOffset = IndentWidth.CanvasToControl(zoom) * Indent;
        var items = Arrangement.RenderingItems;
        using var backcolor = this is RowTableElement { Row: { IsDisposed: false, Table.ChangesRowColor: true } r } && r.CheckRow().RowColor is { } rowColor
            ? new SolidBrush(rowColor)
            : null;

        for (var du = 0; du < 2; du++) {
            foreach (var viewItem in items) {
                if (DoSpezialOrder && (viewItem.Permanent && du == 0 || !viewItem.Permanent && du == 1)) { continue; }
                if (!viewItem.IsOk()) { continue; }

                var left = viewItem.ControlColumnLeft((int)offsetX) + indentOffset;

                if (left > visibleAreaControl.Width) { continue; }
                var width = viewItem.ControlColumnWidth();
                if (left + width < 0) { continue; }

                var area = new Rectangle(left, (int)positionControl.Top, width, (int)positionControl.Height);
                var t = translate && viewItem.Column is { } column ? column.DoOpticalTranslation : TranslationType.Original_Anzeigen;

                if (!DoSpezialOrder) {
                    if (!viewItem.Permanent) {
                        area.X = Math.Max(area.X, Arrangement.ControlColumnsPermanentWidth() + indentOffset);
                    }
                }

                gr.SmoothingMode = SmoothingMode.None;
                Draw_ColumnBackGround(gr, viewItem, area, state, backcolor);
                Draw_Border(gr, viewItem, viewItem.LineLeft, area.Left, area.Top, area.Bottom);
                Draw_Border(gr, viewItem, viewItem.LineRight, area.Right, area.Top, area.Bottom);
                Draw_UpperLine(gr, ColumnLineStyle.Ohne, area.Right, area.Left, area.Top);
                Draw_LowerLine(gr, viewItem, ColumnLineStyle.Dünn, area.Right, area.Left, area.Bottom - 1);
                Draw_ColumnContent(gr, viewItem, area, zoom, t, offsetX, offsetY, state);
                Draw_ColumnOverlay(gr, viewItem, area, state);
            }

            if (!DoSpezialOrder) { break; }
        }

        // Bereich VOR dem Indent mit der Control-Backcolor ausfüllen — NACH
        // dem Zeichnen der Spalten, damit nicht-permanente Spalten, die beim
        // Scrollen in den Indent-Bereich rutschen, verdeckt werden.
        // Die Indent-Fläche ist an den permanenten Spalten ausgerichtet und
        // scrollt NICHT mit dem Inhalt. Daher muss der effektive offsetX
        // abgezogen werden, damit die Füllung immer am fixen linken Rand liegt.
        if (indentOffset > 0) {
            var effectiveOffsetX = (int)offsetX;
            var fillX = positionControl.X - indentOffset - effectiveOffsetX;
            var fb = BackgroundFill.GetBrush(Skin.Color_Back(Design.Table_And_Pad, States.Standard));
            lock (fb) { gr.FillRectangle(fb, fillX, positionControl.Y, indentOffset, positionControl.Height); }
        }

        // Bereich RECHTS neben den Spalten mit der Control-Backcolor füllen
        // — analog zum Indent-Fill links. HeadItems (Indent=0) erhalten in
        // CalculateAllViewItems_CalculateYPosition keinen Indent-Zuschlag
        // für die CanvasPosition-Breite und sind dadurch schmaler als
        // eingerückte Body-Zeilen. Der Spalt auf der rechten Seite wird
        // hier gefüllt.
        if (positionControl.Right < visibleAreaControl.Right) {
            var fb = BackgroundFill.GetBrush(Skin.Color_Back(Design.Table_And_Pad, States.Standard));
            lock (fb) { gr.FillRectangle(fb, positionControl.Right, positionControl.Y, visibleAreaControl.Right - positionControl.Right, positionControl.Height); }
        }
    }

    protected virtual string GetCompareKey() => KeyName;

    protected void Invalidate_UntrimmedCanvasSize() => _untrimmedCanvasSize = Size.Empty;

    /// <summary>
    /// Mausposition relativ zur linken oberen Ecke der Zelle
    /// (Spaltenstart, Indent bereits abgezogen).
    /// </summary>
    protected Point MousePositionInColumn(ColumnViewItem viewItem, TableView tableView, CanvasMouseEventArgs e) {
        var indentOffset = IndentWidth.CanvasToControl(tableView.Zoom) * Indent;
        return new Point(
            e.ControlX - viewItem.ControlColumnLeft(tableView.OffsetX) - indentOffset,
            e.ControlY - ControlPosition(tableView.Zoom, tableView.OffsetX, tableView.OffsetY).Top);
    }

    protected void OnPropertyChanged([CallerMemberName] string propertyName = "unknown") => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

    private void OnDisposed() => Disposed?.Invoke(this, System.EventArgs.Empty);

    #endregion
}
