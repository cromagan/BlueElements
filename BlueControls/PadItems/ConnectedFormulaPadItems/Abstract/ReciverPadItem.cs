// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.Controls;
using BlueControls.Controls.ConnectedFormula;
using BlueControls.PadItems.Abstract;
using System.Collections.ObjectModel;
using System.IO;

namespace BlueControls.PadItems.FunktionsItems_Formular.Abstract;

/// <summary>
/// Basis für Formularelemente, die Daten von anderen Elementen empfangen.
/// Nur Registerkarten mit einem solchen Element werden angezeigt.
/// </summary>
public abstract class ReciverPadItem : SizeableRectanglePadItem, IHasVersion, IErrorCheckable {

    #region Fields

    public static readonly BlueFont? ColumnFont = Skin.GetBlueFont(Win11, PadStyles.Emphasized);

    private static readonly BlueFont CaptionFnt = Skin.GetBlueFont(Design.Caption, States.Standard);
    private readonly List<string> _getFilterFromKeys = [];
    private ReadOnlyCollection<ReciverSenderPadItem>? _getFilterFrom;
    private List<int> _inputColorId = [];

    #endregion

    #region Constructors

    protected ReciverPadItem(string keyName, ConnectedFormula? parentFormula) : base(keyName) {
        BeginInit();

        try {
            ParentFormula = parentFormula;
            SetCoordinates(new RectangleF(0, 0, 50, 30));
        } finally { EndInit(); }

        // Die Eckpunkte wurden unterdrückt gesetzt: die abgeleiteten Punkte
        // jetzt nachziehen, damit Frisch-Anlage und Nachladen denselben Stand ergeben.
        CalculateSlavePoints();
    }

    #endregion

    #region Properties

    public abstract AllowedInputFilter AllowedInputFilter { get; }

    public List<int> InputColorId {
        get {
            if (_inputColorId.Count == 0) {
                CalculateInputColorIds();
            }

            return _inputColorId;
        }
    }

    public abstract bool InputMustBeOneRow { get; }

    public override bool MoveXByMouse => X_Position == XPosition.frei && base.MoveXByMouse;

    public abstract bool MustBeInDrawingArea { get; }

    [DefaultValue(null)]
    [Browsable(false)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public ConnectedFormula? ParentFormula { get; set; }

    /// <summary>
    /// Die Elemente, deren Werte dieses Element als Eingabe verwendet.
    /// </summary>
    [DefaultValue(null)]
    [Browsable(false)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public ReadOnlyCollection<string> Parents {
        get => new(_getFilterFromKeys);

        set {
            if (IsDisposed) { return; }

            // Dann die Collection leeren
            _getFilterFrom = null;
            _getFilterFromKeys.Clear();

            // Die Collection befüllen
            _getFilterFromKeys.AddRange(value);

            CalculateInputColorIds();
            OnFragmentChanged(new FragmentChangedEventArgs(this, ReciverPadItemFragmentType.GetFilterFromKeys, _getFilterFromKeys, "Property intern geändert"));
            OnDoUpdateSideOptionMenu();
        }
    }

    /// <summary>
    /// Die Tabelle, aus der dieses Element seine Werte bezieht.
    /// </summary>
    /// <returns></returns>
    public Table? TableInput {
        get {
            var g = GetFilterFromGet();
            return g.Count > 0 ? g[0].TableOutput : null;
        }
    }

    public abstract bool TableInputMustMatchOutputTable { get; }

    [DefaultValue(null)]
    [Browsable(false)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int Version { get; set; }

    /// <summary>
    /// Ansichten, in denen dieses Element zu sehen ist.
    /// </summary>
    [DefaultValue(null)]
    [Browsable(false)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public ReadOnlyCollection<string> VisibleFor {
        get;
        set {
            if (IsDisposed) { return; }
            var tmp = Table.RepairUserGroups(value);
            if (!field.IsDifferentTo(tmp)) { return; }

            ConnectedFormula.Invalidate_VisibleFor_AllUsed();

            field = tmp.AsReadOnly();
            OnFragmentChanged(new FragmentChangedEventArgs(this, ReciverPadItemFragmentType.VisibleFor, field, "Property intern geändert"));
        }
    } = new([]);

    /// <summary>
    /// Die waagerechte Lage des Elements.
    /// </summary>
    public XPosition X_Position {
        get;

        set {
            if (IsDisposed) { return; }
            if (field == value) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, ReciverPadItemFragmentType.XLock, (int)field, "Property intern geändert"));

            if (field != XPosition.frei) {
                OnPointChanged(Plo);
            }
        }
    } = XPosition.frei;

    protected override int SaveOrder => 3;

    #endregion

    //public override void AddedToCollection(ItemCollection parent) {
    //    if (IsDisposed) { return; }
    //    base.AddedToCollection(parent);
    //    CalculateColorIds();
    //    OnPropertyChanged(string propertyname);
    //}

    #region Methods

    public List<int> CalculateColorIds() {
        var l = new List<int>();

        if (ParentPage is CollectionPadItem { IsDisposed: false } icpi) {
            foreach (var thisId in Parents) {
                if (icpi[thisId] is ReciverSenderPadItem i) {
                    l.Add(i.OutputColorId);
                }
            }
        }

        if (l.Count == 0) { l.Add(-1); }

        return l;
    }

    public void CalculateInputColorIds() {
        if (IsDisposed) { return; }
        var nl = CalculateColorIds();

        if (nl.IsDifferentTo(_inputColorId)) {
            _inputColorId = nl;
            //item.on;
        }
    }

    public virtual string ErrorReason() {
        if (ParentPage is not CollectionPadItem { IsDisposed: false } icpi) { return "Keiner Ansicht zugeordnet."; }

        var p = GetFilterFromGet();

        if (AllowedInputFilter == AllowedInputFilter.None) {
            if (p.Count > 0) { return "Keine Parents erlaubt."; }
        } else if (AllowedInputFilter == AllowedInputFilter.One) {
            if (p.Count == 0) { return "Ein Parent muss gewählt werden."; }
            if (p.Count != 1) { return "Zu viele Parents - es muss genau ein Parent gewählt werden."; }
        } else if (!AllowedInputFilter.HasFlag(AllowedInputFilter.None)) {
            if (p.Count == 0) { return "Parents müssen gewählt werden."; }
        }

        if (MustBeInDrawingArea) {
            if (!IsInDrawingArea(CanvasUsedArea, icpi.CanvasUsedArea.ToRect())) {
                return "Element ist nicht im Zeichenbereich."; // Invalidate löste die Berechnungen aus, muss sein, weil mehrere Filter die Berechnungen triggern
            }

            if (VisibleFor.Count == 0) {
                return "Element wird nicht angezeigt, Sichtbarkeitsrechte müssen gepflegt werden.";
            }
        }

        if (VisibleFor.Count > 1) {
            if (VisibleFor.Contains(Everybody)) {
                return "Element ist für jeden sichtbar, enthält aber weitere oboslete Angaben.";
            }
        }

        if (p.Count > 1) {
            var tb = p[0].TableOutput;
            foreach (var thisp in p) {
                if (tb != thisp.TableOutput) { return "Element wird von verschiedenen Tabellen bespeist."; }
            }
        }

        return string.Empty;
    }

    public ReadOnlyCollection<ReciverSenderPadItem> GetFilterFromGet() {
        if (ParentPage is not CollectionPadItem { IsDisposed: false } icpi) {
            return new ReadOnlyCollection<ReciverSenderPadItem>([]);
        }

        if (_getFilterFrom is null || _getFilterFrom.Count != _getFilterFromKeys.Count) {
            var l = new List<ReciverSenderPadItem>();

            foreach (var thisk in _getFilterFromKeys) {
                if (icpi[thisk] is ReciverSenderPadItem isf) {
                    l.Add(isf);
                }
            }

            _getFilterFrom = new(l);
        }

        return _getFilterFrom;
    }

    public override List<GenericControl> GetProperties(int widthOfControl) {
        List<GenericControl> result = [];

        if (ParentPage is not CollectionPadItem { IsDisposed: false } icpi) { return result; }

        if (AllowedInputFilter != AllowedInputFilter.None) {
            result.Add(new FlexiControl("Eingang:", widthOfControl, true));

            var x = new List<ListItem>();

            // Die _internal, die man noch wählen könnte
            foreach (var thisR in icpi) {
                if (thisR is ReciverSenderPadItem rfp && rfp != this) {
                    x.Add(ItemOf(rfp.ReadableText(), rfp.KeyName, rfp.SymbolForReadableText(), true, "1"));
                }
            }

            switch (AllowedInputFilter) {
                case AllowedInputFilter.One:
                    result.Add(new FlexiControlForProperty<ReadOnlyCollection<string>>(() => Parents, string.Empty, 3, x, CheckBehavior.SingleSelection, AddType.None, true));
                    break;

                case AllowedInputFilter.More:
                    result.Add(new FlexiControlForProperty<ReadOnlyCollection<string>>(() => Parents, string.Empty, 3, x, CheckBehavior.MultiSelection, AddType.None, true));
                    break;

                case AllowedInputFilter.More | AllowedInputFilter.None:
                    result.Add(new FlexiControlForProperty<ReadOnlyCollection<string>>(() => Parents, string.Empty, 3, x, CheckBehavior.MultiSelection, AddType.None, true));
                    break;

                case AllowedInputFilter.One | AllowedInputFilter.None:
                    result.Add(new FlexiControlForProperty<ReadOnlyCollection<string>>(() => Parents, string.Empty, 3, x, CheckBehavior.SingleSelection, AddType.None, true));
                    break;
            }
        }

        if (Bei_Export_sichtbar) {
            result.Add(new FlexiControl("Sichtbarkeit:", widthOfControl, true));
            result.Add(new FlexiControlForProperty<XPosition>(() => X_Position, ItemsOf(typeof(XPosition))));
            //result.Add(new FlexiControlForDelegate(Breite_berechnen, "Breite berechnen", ImageCode.Zeile));
            //result.Add(new FlexiControlForDelegate(Standardhöhe_setzen, "Standardhöhe setzen", ImageCode.Zeile));

            if (MustBeInDrawingArea) {
                var vf = new List<ListItem>();
                vf.AddRange(ItemsOf(ConnectedFormula.VisibleFor_AllUsed()));
                result.Add(new FlexiControlForProperty<ReadOnlyCollection<string>>(() => VisibleFor, "In diesen Ansichten sichtbar:", 5, vf, CheckBehavior.MultiSelection, AddType.Text, true));
            }
        }

        return result;
    }

    public bool IsVisibleForMe(string mode, bool nowDrawing) {
        //if(!Bei_Export_sichtbar ) { return false; }
        if (!MustBeInDrawingArea && !nowDrawing) { return false; } // Unwichtiges Element

        if (!MustBeInDrawingArea && VisibleFor.Count == 0) { return true; } // Unwichtiges Element

        if (VisibleFor.Count == 0) { return false; }
        if (string.IsNullOrEmpty(mode)) { return true; }

        if (VisibleFor.Contains(Everybody, StringComparer.OrdinalIgnoreCase)) { return true; }
        if (VisibleFor.Contains(mode, StringComparer.OrdinalIgnoreCase)) { return true; }
        if (string.Equals(UserGroup, Administrator, StringComparison.OrdinalIgnoreCase) &&
    VisibleFor.Contains(Administrator, StringComparer.OrdinalIgnoreCase)) { return true; }

        if (VisibleFor.Contains("#USER: " + UserName, StringComparer.OrdinalIgnoreCase)) { return true; }
        if (VisibleFor.Contains("#USER:" + UserName, StringComparer.OrdinalIgnoreCase)) { return true; }

        //if (!string.IsNullOrEmpty(modus) && Modes.Count > 0) {
        //}

        //if (string.IsNullOrEmpty(UserGroup) || string.IsNullOrEmpty(UserName)) { return true; }

        //if (UserGroup.Equals(Constants.Administrator, StringComparison.OrdinalIgnoreCase)) { return true; }

        //if (VisibleFor.Contains(UserGroup, false)) { return true; }

        //   return modes.Any(mode => VisibleFor.Any(visible => string.Equals(mode, visible, StringComparison.OrdinalIgnoreCase)));

        return false;
    }

    public override List<string> ParseableItems() {
        if (IsDisposed) { return []; }
        List<string> result = [.. base.ParseableItems()];

        if (MustBeInDrawingArea) {
            result.ParseableAdd("VisibleFor", VisibleFor, false);
        }

        result.ParseableAdd("XLock", X_Position);

        result.ParseableAdd("GetFilterFromKeys", _getFilterFromKeys, false);
        //result.ParseableAdd("GetValueFromKey", _getValueFromkey ?? string.Empty);

        return result;
    }

    public override bool ParseThis(string key, string value) {
        switch (key) {
            case "version":
                Version = IntParse(value);
                return true;

            case "visiblefor":
                value = value.Replace('\r', '|');
                var tmpv = value.FromNonCritical().SplitBy("|").ToList();
                if (tmpv.Count == 0) { tmpv.Add(Everybody); }
                VisibleFor = Table.RepairUserGroups(tmpv).AsReadOnly();
                return true;

            case "xlock":
                X_Position = (XPosition)IntParse(value);
                return true;

            case "getvaluefrom":
            case "getvaluefromkey":
            case "getfilterfromkeys":
                var tmp = value.FromNonCritical().SplitBy("|");
                _getFilterFromKeys.Clear();
                foreach (var thiss in tmp) {
                    _getFilterFromKeys.Add(thiss.FromNonCritical());
                }
                _getFilterFrom = null;
                return true;

            case "style":
                return true;
        }
        return base.ParseThis(key, value);
    }

    #region IFragmentStoreable

    /// <summary>
    /// Schreibt den eigenen Block: Basis-Daten, X-Position, Sichtbarkeit und Eingangs-Schlüssel.
    /// </summary>
    public override bool SerializeCore(Stream stream, int depth) {
        if (IsDisposed) { return true; }

        var allok = base.SerializeCore(stream, depth);
        allok &= FragmentRecord.Append(stream, depth, ReciverPadItemFragmentType.XLock, (int)X_Position);
        allok &= FragmentRecord.Append(stream, depth, ReciverPadItemFragmentType.VisibleFor, VisibleFor);

        if (_getFilterFromKeys.Count > 0) {
            allok &= FragmentRecord.Append(stream, depth, ReciverPadItemFragmentType.GetFilterFromKeys, _getFilterFromKeys);
        }

        return allok;
    }

    /// <summary>
    /// Verarbeitet den eigenen Block; übrige Sätze gehen an die Basis.
    /// </summary>
    public override bool DeserializeThis(Stream stream, FragmentRecord record) {
        switch ((ReciverPadItemFragmentType)record.LeafType) {
            case ReciverPadItemFragmentType.XLock:
                X_Position = (XPosition)record.IntContent;
                break;

            case ReciverPadItemFragmentType.VisibleFor:
                VisibleFor = record.ListContent.ToList().AsReadOnly();
                break;

            case ReciverPadItemFragmentType.GetFilterFromKeys:
                _getFilterFromKeys.Clear();
                _getFilterFromKeys.AddRange(record.ListContent);
                _getFilterFrom = null;
                break;

            default:
                return base.DeserializeThis(stream, record);
        }

        return true;
    }

    /// <summary>
    /// Übernimmt die Empfangs-Einstellungen aus der Quelle.
    /// </summary>
    public override string Update(IFragmentStoreable source, string comment) {
        var f = base.Update(source, comment);
        if (f is { Length: > 0 }) { return f; }

        if (source is not ReciverPadItem src) { return "Quelltyp ungültig"; }

        X_Position = src.X_Position;
        VisibleFor = src.VisibleFor;
        _getFilterFromKeys.Clear();
        _getFilterFromKeys.AddRange(src._getFilterFromKeys);
        _getFilterFrom = null;

        return string.Empty;
    }

    #endregion

    /// <summary>
    /// Liefert die Formulardateien (.cfo), auf die dieses Element verweist.
    /// Die Basis hat keine eigenen Referenzen; abgeleitete Klassen liefern eigene.
    /// </summary>
    internal virtual List<string> ReferencedFormulaFiles() => [];

    /// <summary>
    /// Legt die Punkte bei gesperrter X-Lage auf die Raster-Spalte der Formularseite.
    /// </summary>
    protected override void OnPointChanged(PointM point) {
        if (X_Position == XPosition.frei ||
            ParentPage is not CollectionPadItem { IsDisposed: false } icpi) {
            base.OnPointChanged(point);
            return;
        }

        var anzahlSpaltenImFormular = (int)X_Position / 100;
        var aufXPosition = (int)(X_Position - anzahlSpaltenImFormular * 100);

        var wi = (icpi.CanvasUsedArea.Width - AutosizableExtension.GridSize * (anzahlSpaltenImFormular - 1)) / anzahlSpaltenImFormular;
        var xpos = wi * (aufXPosition - 1) + AutosizableExtension.GridSize * (aufXPosition - 1);

        Plo.X = xpos;
        Pl.X = xpos;
        Plu.X = xpos;

        Pru.X = xpos + wi;
        Pr.X = xpos + wi;
        Pro.X = xpos + wi;

        base.OnPointChanged(point);
    }

    //    var he = MmToPixel(ConnectedFormula.ConnectedFormula.StandardHöhe, ItemCollection.Dpi);
    //    var he1 = MmToPixel(1, ItemCollection.Dpi);
    //    x.Height = (int)(x.Height / he) * he;
    //    x.Height = (int)((x.Height / he1) + 0.99) * he1;
    protected static void DrawArrorInput(Graphics gr, RectangleF positionControl, float zoom, bool forPrinting, List<int>? colorId) {
        if (forPrinting) { return; }

        var arrowY = 12.CanvasToControl(zoom) * 0.35f;

        var width = 25.CanvasToControl(zoom);

        colorId ??= [];

        if (colorId.Count == 0) { colorId.Add(-1); }

        var start = -((colorId.Count - 1) * width / 2);

        foreach (var thisColorId in colorId) {
            DrawArrow(gr, positionControl, zoom, thisColorId, Alignment.Top_HorizontalCenter, arrowY, start);
            start += width;
        }
    }

    //    if (x.Height < he) { x.Height = he; }
    //    SetCoordinates(x, true);
    //    OnPropertyChanged(string propertyname);
    //}
    protected static void DrawArrow(Graphics gr, RectangleF positionControl, float zoom, int colorId, Alignment al, float valueArrow, float xmod) {
        var p = positionControl.PointOf(al);
        var width = 25.CanvasToControl(zoom);
        var height = 12.CanvasToControl(zoom);
        var pa = GraphicsPaths.Arrow(new Rectangle(0, -(width / 2), height, width));

        var c = Skin.IdColor(colorId);
        var c2 = c.Darken(0.4);

        var gs = gr.Save();
        try {
            gr.TranslateTransform(p.X + xmod, p.Y - valueArrow);

            //Info: das ergibt zwei übernanderliegenede Ellipsen
            //gr.DrawEllipse(Pens.MediumSeaGreen, new Rectangle(-20,-10,40,20));
            //gr.RotateTransform(90);
            //gr.DrawEllipse(Pens.MediumSeaGreen, new Rectangle(-10, -20, 20, 40));

            gr.RotateTransform(90);

            using var brush = new SolidBrush(c);
            using var pen = new Pen(c2, 1.CanvasToControl(zoom));

            gr.FillPath(brush, pa);
            gr.DrawPath(pen, pa);
        } finally {
            gr.Restore(gs);
        }

        //var x = QuickImage.GenerateCode("Pfeil_Unten", (int)(10 * zoom), (int)(10 * zoom), ImageCodeEffect.Ohne, string.Empty, string.Empty, 100, 100, 0, 0, symbol);

        //var sy2 = QuickImage.Get(x);
        //gr.DrawImage(sy2, p.ControlX - (sy2.Width / 2) + xmod, p.Y - valueSymbol);

        //if (!string.IsNullOrEmpty(symbol)) {
        //    var co = QuickImage.GenerateCode(symbol, (int)(5 * zoom), (int)(5 * zoom), ImageCodeEffect.Ohne, string.Empty, string.Empty, 120, 120, 0, 20, string.Empty);
        //    var sy = QuickImage.Get(co);
        //    gr.DrawImage(sy, p.ControlX - (sy.Width / 2) + xmod, p.Y - valueSymbol);
        //}
    }

    //public void Standardhöhe_setzen() {
    //    var x = CanvasUsedArea;
    protected static void DrawArrowOutput(Graphics gr, RectangleF positionControl, float zoom, bool forPrinting, int colorId) {
        if (forPrinting) { return; }
        var arrowY = 12.CanvasToControl(zoom) * 0.45f;
        DrawArrow(gr, positionControl, zoom, colorId, Alignment.Bottom_HorizontalCenter, arrowY, 0);
    }

    protected static void DrawFakeControl(Graphics gr, RectangleF positionControl, float scale, CaptionPosition captionPosition, string captiontxt) {
        Point cap;
        var uc = positionControl.ToRect();

        switch (captionPosition) {
            case CaptionPosition.ohne:
                cap = new Point(-1, -1);
                break;

            case CaptionPosition.Links_neben_dem_Feld_unsichtbar:
            case CaptionPosition.Links_neben_dem_Feld:
                cap = new Point(0, 0);
                uc.X += 100.CanvasToControl(scale);
                uc.Width -= 100.CanvasToControl(scale);
                break;

            default:
                cap = new Point(0, 0);
                uc.Y += 19.CanvasToControl(scale);
                uc.Height -= 19.CanvasToControl(scale);
                break;
        }

        if (cap.X >= 0) {
            var e = new RectangleF(positionControl.Left + cap.X.CanvasToControl(scale), positionControl.Top + cap.Y.CanvasToControl(scale), positionControl.Width, 16.CanvasToControl(scale));
            Skin.Draw_FormatedText(gr, captiontxt, null, Alignment.Top_Left, e.ToRect(), CaptionFnt.Scale(scale), true);
        }

        if (uc is { Width: > 0, Height: > 0 }) {
            Skin.Draw_Back(gr, Design.TextBox, States.Standard, uc, null, false);
            Skin.Draw_Border(gr, Design.TextBox, States.Standard, uc);

            //gr.FillRectangle(Brushes.LightGray, uc);
            //gr.DrawRectangle(new Pen(Color.Black, zoom), uc);
        }
    }

    protected void DrawColorScheme(Graphics gr, RectangleF positionControl, float zoom, List<int>? id, bool drawSymbol, bool drawText, bool transparent) {
        if (!transparent) {
            gr.FillRectangle(Brushes.White, positionControl);
        }

        var w = 3.CanvasToControl(zoom);

        var tmp = positionControl;
        tmp.Inflate(-w, -w);

        var c = Skin.IdColor(id);
        var c2 = c;

        if (c.IsNearWhite(0.99)) {
            c2 = Color.Gray;
            c = Color.Transparent;
        }

        if (transparent) {
            if (c.A > 128) {
                using var p1 = new Pen(c.Brighten(0.9).MakeTransparent(128), w * 2);
                gr.DrawRectangle(p1, tmp);
            }

            using var p2 = new Pen(c2.Brighten(0.6).MakeTransparent(128), zoom);
            gr.DrawRectangle(p2, positionControl);
        } else {
            using var p3 = new Pen(c.Brighten(0.9), w * 2);
            gr.DrawRectangle(p3, tmp);
            using var p4 = new Pen(c2.Brighten(0.6), zoom);
            gr.DrawRectangle(p4, positionControl);
        }

        if (drawSymbol && drawText) {
            Skin.Draw_FormatedText(gr, ReadableText(), SymbolForReadableText()?.Scale(zoom), Alignment.Horizontal_Vertical_Center, positionControl.ToRect(), null, true, ColumnFont?.Scale(zoom), false);
        } else if (drawSymbol) {
            Skin.Draw_FormatedText(gr, string.Empty, SymbolForReadableText()?.Scale(zoom), Alignment.Horizontal_Vertical_Center, positionControl.ToRect(), null, true, ColumnFont?.Scale(zoom), false);
        } else if (drawText) {
            Skin.Draw_FormatedText(gr, ReadableText(), null, Alignment.Horizontal_Vertical_Center, positionControl.ToRect(), null, true, ColumnFont?.Scale(zoom), false);
        }
    }

    protected override void DrawExplicit(Graphics gr, Rectangle visibleAreaControl, RectangleF positionControl, float zoom, float offsetX, float offsetY, bool forPrinting) => CalculateInputColorIds();

    protected CollectionPadItem? GetChild(string nameidorfile) {
        if (nameidorfile.EndsWith(".cfo", StringComparison.OrdinalIgnoreCase)) {
            return ConnectedFormula.Get(nameidorfile)?.Pages.GetByCaption("Head");
        }

        if (ParentPage is CollectionPadItem icpi) {
            var childPage = icpi.GetConnectedFormula()?.Pages.GetByCaption(nameidorfile);

            // Gespeicherte Verweise enthalten je nach Element-Typ die Seiten-Caption
            // oder den Seiten-Schlüssel - daher mit beiden auflösen.
            childPage ??= icpi.GetConnectedFormula()?.Pages.GetByKey(nameidorfile) as CollectionPadItem;

            return childPage;
        }

        return null;
    }

    /// <summary>
    /// Löst nach jeder Fragment-Änderung die Versions-Erhöhung aus.
    /// </summary>
    public override void OnFragmentChanged(FragmentChangedEventArgs e) {
        base.OnFragmentChanged(e);
        this.RaiseVersion();
    }

    #endregion
}