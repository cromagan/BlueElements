// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.Controls;
using BlueControls.Controls.ConnectedFormula;
using BlueControls.PadItems.Abstract;
using BlueControls.PadItems.FunktionsItems_Formular.Abstract;
using BlueScript.Classes;
using BlueScript.ScriptVariables;
using System.Collections;
using System.IO;
using System.Windows.Forms;

namespace BlueControls.PadItems;

/// <summary>
/// Eine Seite, auf der mehrere Elemente gemeinsam angeordnet werden — zum Beispiel ein Formular.
/// </summary>
public sealed class CollectionPadItem : SizeableRectanglePadItem, IEnumerable<PadItem>, IReadableTextWithKey, IParseable, ICanHaveVariables, IStyleable {

    #region Fields

    public const int Dpi = 300;

    /// <summary>
    /// Abstand zwischen benachbarten Z-Order-Werten.
    /// </summary>
    internal const long ZOrderGap = 100;

    private static readonly Pen GridPen = new(Color.FromArgb(10, 0, 0, 0));
    private readonly PadItemCollection _internal;

    private List<ScriptVariable>? _cachedExportVariables;
    private Table? _cachedExportVariablesTable;
    private RectangleF _cachedUsedAreaOfItems;
    private Table? _referenceTable;
    private string _referenceTableHintPath = string.Empty;
    private string _referenceTableName = string.Empty;
    private bool _referenceTableTried;
    private bool _usedAreaOfItemsDirty = true;

    #endregion

    #region Constructors

    public CollectionPadItem() : base(string.Empty) {
        // Suppress-Modus whrend der Konstruktion: Property-Setter (Breite, Hhe,
        // Endless) lsen keine Change-Events aus. Siehe ParseableItem.ISupportInitialize.
        Table.Added += ReferenceTable_Added;
        _internal = new(this);
        this.Register(_internal);

        BeginInit();
        try {
            Breite = 10;
            Höhe = 10;
            Endless = false;
        } finally {
            EndInit();
        }

        IsSaved = true;
    }

    public CollectionPadItem(string layoutFileName) : this() {
        if (!layoutFileName.IsValidFilepathAndName()) { return; }

        // Die Datei-Verwaltung (Speicherformat, Konvertierung, Multi-User) läuft
        // über die ConnectedFormula; der Inhalt der ersten Seite wird als Kopie
        // übernommen, damit jeder Aufrufer ein eigenes, unabhängiges Element erhält.
        var f = ConnectedFormula.Get(layoutFileName);

        if (f?.Pages is not { Count: > 0 } pages || pages[0] is not { IsDisposed: false } page) { return; }

        using var ms = new MemoryStream();

        if (!page.Serialize(ms, 0)) { return; }

        ms.Position = 0;

        BeginInit();
        try {
            _ = this.Deserialize(ms, 0);
        } finally {
            EndInit();
        }

        IsSaved = true;
    }

    #endregion

    #region Destructors

    ~CollectionPadItem() {
        Dispose(false);
    }

    #endregion

    #region Events

    public event EventHandler<System.EventArgs>? ItemAdded;

    public event EventHandler? ItemRemoved;

    public event EventHandler? StyleChanged;

    #endregion

    #region Properties

    public static string ClassId => "ITEMCOLLECTION";

    [DefaultValue(true)]
    public bool AutoZoomFit {
        get;
        set {
            if (field == value) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, CollectionPadItemFragmentType.AutoZoomFit, field, "Property intern geändert"));
        }
    } = true;

    public Color BackColor {
        get;
        set {
            if (field == value) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, CollectionPadItemFragmentType.BackColor, field, "Property intern geändert"));
        }
    } = Color.White;

    public override float Breite {
        get => base.Breite;
        set {
            base.Breite = value;
            if (Breite > 0) { Endless = false; }
        }
    }

    [DefaultValue(false)]
    public string Caption {
        get;
        set {
            if (field == value) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, CollectionPadItemFragmentType.Caption, field, "Property intern geändert"));
        }
    } = string.Empty;

    public EditMode EditMode {
        get {
            if (Parent is CollectionPadItem { IsDisposed: false } icpi) {
                return (EditMode)Math.Min((int)icpi.EditMode, (int)field);
            }
            return field;
        }
        set {
            if (value == field) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, CollectionPadItemFragmentType.EditMode, (int)field, "Property intern geändert"));
        }
    } = EditMode.Editable;

    public bool Endless {
        get => Parent is null && field;
        set {
            if (Parent is not null) { value = false; }
            if (value == field) { return; }

            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, CollectionPadItemFragmentType.Endless, field, "Property intern geändert"));
        }
    }

    /// <summary>
    /// Abstand des Rasters in Millimetern.
    /// </summary>
    [DefaultValue(10.0)]
    public float GridShow {
        get;
        set {
            if (IsDisposed) { return; }
            if (Math.Abs(field - value) < DefaultTolerance) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, CollectionPadItemFragmentType.GridShow, field, "Property intern geändert"));
        }
    } = 10f;

    /// <summary>
    /// Abstand, an dem Elemente am Raster einrasten, in Millimetern.
    /// </summary>
    [DefaultValue(10.0)]
    public float GridSnap {
        get;
        set {
            if (IsDisposed) { return; }
            if (Math.Abs(field - value) < DefaultTolerance) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, CollectionPadItemFragmentType.GridSnap, field, "Property intern geändert"));
        }
    } = 10f;

    /// <summary>
    /// Zeigt an, ob die Seite Elemente enthält.
    /// Eine Seite mit dem Namen "Head" gilt immer als gefüllt.
    /// </summary>
    public bool HasItems {
        get {
            if (string.Equals(Caption, "Head", StringComparison.OrdinalIgnoreCase)) { return true; }

            return _internal.Count > 0;
        }
    }

    public override float Höhe {
        get => base.Höhe;
        set {
            base.Höhe = value;
            if (Höhe > 0) { Endless = false; }
        }
    }

    [DefaultValue(true)]
    public bool IsSaved { get; set; }

    public Padding RandinMm {
        get;
        set {
            var v = new Padding(Math.Max(0, value.Left), Math.Max(0, value.Top), Math.Max(0, value.Right), Math.Max(0, value.Bottom));
            if (field == v) { return; }
            field = v;
            OnFragmentChanged(new FragmentChangedEventArgs(this, CollectionPadItemFragmentType.PrintArea, field, "Property intern geändert"));
        }
    } = Padding.Empty;

    /// <summary>
    /// Die Tabelle, deren Werte in den Formularelementen zur Verfügung stehen.
    /// Nur die oberste Seite berücksichtigt diese Angabe.
    /// </summary>
    public Table? ReferenceTable {
        get {
            if (_referenceTableTried) { return _referenceTable; }
            _referenceTableTried = true;
            _referenceTable = Table.Get(_referenceTableName);

            // Fallback: Wenn die Tabelle namentlich nicht gefunden wurde
            // (z. B. weil noch keine andere Tabelle geladen ist und der
            // Name kein Dateipfad ist), versuche es mit dem HintPath.
            if (_referenceTable is null && _referenceTableHintPath is { Length: > 0 }) {
                _referenceTable = Table.Get(_referenceTableHintPath);
            }

            // HintPath aus der gefundenen Tabelle aktualisieren, damit er
            // beim nächsten Speichern aktuell ist — auch wenn die Tabelle
            // über den Namen (ohne HintPath) gefunden wurde.
            if (_referenceTable is { Filename: { Length: > 0 } fn }) {
                _referenceTableHintPath = fn;
            }

            return _referenceTable;
        }
        set {
            if (IsDisposed) { return; }
            if (value == _referenceTable && _referenceTableTried) { return; }

            _referenceTable = value;
            _referenceTableName = value?.KeyName ?? string.Empty;
            _referenceTableHintPath = value?.Filename ?? string.Empty;
            _referenceTableTried = true;

            OnDoUpdateSideOptionMenu();
            OnFragmentChanged(new FragmentChangedEventArgs(this, CollectionPadItemFragmentType.ReferenceTable, _referenceTableName, "Property intern geändert"));
        }
    }

    public string SheetStyle {
        get => Parent is IStyleable ist ? ist.SheetStyle : field;
        set {
            if (IsDisposed) { return; }

            if (Parent is IStyleable ist) { value = ist.SheetStyle; }

            if (field == value) { return; }
            field = value;
            OnStyleChanged();
            OnFragmentChanged(new FragmentChangedEventArgs(this, CollectionPadItemFragmentType.SheetStyle, field, "Property intern geändert"));
        }
    } = string.Empty;

    [DefaultValue(true)]
    public new bool ShowAlways {
        get;
        set {
            if (field == value) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, CollectionPadItemFragmentType.ShowAlways, field, "Property intern geändert"));
        }
    } = true;

    public bool ShowJointPoints {
        get;
        set {
            if (field == value) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, CollectionPadItemFragmentType.ShowJointPoints, field, "Property intern geändert"));
        }
    }

    /// <summary>
    /// Elemente werden beim Verschieben am Raster ausgerichtet.
    /// </summary>
    [DefaultValue(false)]
    public SnapMode SnapMode {
        get;
        set {
            if (IsDisposed) { return; }
            if (field == value) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, CollectionPadItemFragmentType.SnapMode, (int)field, "Property intern geändert"));
        }
    } = SnapMode.SnapToGrid;

    public string UniqueId {
        get {
            if (Parent is CollectionPadItem icpi) {
                return "C" + (icpi.UniqueId + "|" + KeyName).GetMD5Hash();
            }

            return "S" + KeyName.GetMD5Hash();
        }
    }

    protected override int SaveOrder => 1000;

    #endregion

    #region Indexers

    public PadItem? this[string keyName] => _internal.GetByKey(keyName);
    #endregion

    #region Methods

    public static (float scale, float offsetX, float offsetY) AlterView(RectangleF positionControl, float scale, float offsetX, float offsetY, bool autoZoomFit, RectangleF usedArea) {
        var newX = offsetX;
        var newY = offsetY;
        var newS = scale;

        if (autoZoomFit) {
            newS = ZoomFitValue(usedArea, positionControl.ToRect().Size);

            // Berechne den Mittelpunkt der 'usedArea' im unskalierten Koordinatensystem
            var usedAreaCenterX = usedArea.X + usedArea.Width / 2f;
            var usedAreaCenterY = usedArea.Y + usedArea.Height / 2f;

            // Berechne den Mittelpunkt der 'positionControl' (der Anzeigebereich)
            var positionControlCenterX = positionControl.X + positionControl.Width / 2f;
            var positionControlCenterY = positionControl.Y + positionControl.Height / 2f;

            // Der neue Offset sollte den Mittelpunkt der usedArea auf den Mittelpunkt von positionControl verschieben,
            // unter Berücksichtigung des neuen Skalierungsfaktors.
            newX = -usedAreaCenterX * newS + positionControlCenterX;
            newY = -usedAreaCenterY * newS + positionControlCenterY;
        }

        return (newS, newX, newY);
    }

    /// <summary>
    /// Berechnet den Abstand zum Rand, damit alle Elemente mittig im sichtbaren Bereich erscheinen.
    /// </summary>
    /// <param name="canvasUsedArea"></param>
    /// <param name="controlArea"></param>
    /// <param name="zoom"></param>
    /// <returns></returns>
    public static Point FreiraumControl(RectangleF canvasUsedArea, Size controlArea, float zoom) {
        var offsetX = canvasUsedArea.X.CanvasToControl(zoom);
        var offsetY = canvasUsedArea.Y.CanvasToControl(zoom);

        var w = controlArea.Width - canvasUsedArea.Width.CanvasToControl(zoom) - offsetX;
        var h = controlArea.Height - canvasUsedArea.Height.CanvasToControl(zoom) - offsetY;

        return new Point(w, h);
    }

    public static List<RectangleF> ResizeControls(List<IAutosizable> its, float newWidth, float newHeight, float currentWidth, float currentHeight) {
        var scaleY = newHeight / currentHeight;
        var scaleX = newWidth / currentWidth;

        #region Alle Items an die neue gedachte Y-Position schieben (newY), neue bevorzugte Höhe berechnen (newH), und auch newX und newW

        List<float> newX = [];
        List<float> newW = [];
        List<float> newY = [];
        List<float> newH = [];
        foreach (var thisIt in its) {

            #region  newY und newH

            // Kanten statt Position und Breite separat skalieren: Bei bündigen Items
            // (Bottom == Top bzw. Right == Left) wird derselbe float-Wert gerundet,
            // dadurch bleiben die Kanten exakt gleich und keine Pseudo-Überlappung
            // durch Rundungsfehler entsteht.

            var ny = thisIt.CanvasUsedArea.Y.CanvasToControl(scaleY);
            var nb = thisIt.CanvasUsedArea.Bottom.CanvasToControl(scaleY);
            newY.Add(ny);

            var nh = nb - ny;

            if (thisIt.AutoSizeableHeight) {
                if (!thisIt.CanChangeHeightTo(nh)) {
                    nh = (int)AutosizableExtension.MinHeigthCapAndBox;
                }
            } else {
                nh = (int)thisIt.CanvasUsedArea.Height;
            }

            newH.Add(nh);

            #endregion

            #region  newX und newW

            var nx = thisIt.CanvasUsedArea.X.CanvasToControl(scaleX);
            var nr = thisIt.CanvasUsedArea.Right.CanvasToControl(scaleX);
            newX.Add(nx);
            newW.Add(nr - nx);

            #endregion
        }

        #endregion

        #region  Alle Items von unten nach oben auf Überlappungen (auch dem Rand) prüfen.

        // Alle prüfen

        for (var tocheck = its.Count - 1; tocheck >= 0; tocheck--) {
            var pos = PositioOf(tocheck);

            #region Unterer Rand

            if (pos.Bottom > newHeight) {
                newY[tocheck] = newHeight - pos.Height;
                pos = PositioOf(tocheck);
            }

            #endregion

            for (var coll = its.Count - 1; coll > tocheck; coll--) {
                var poscoll = PositioOf(coll);
                if (pos.IntersectsWith(poscoll)) {
                    newY[tocheck] = poscoll.Top - pos.Height;
                    pos = PositioOf(tocheck);
                }
            }
        }

        #endregion

        #region  Alle UNveränderlichen Items von oben nach unten auf Überlappungen (auch dem Rand) prüfen.

        // Und von oben nach unten muss sein, weil man ja oben bündig haben will
        // Wichtig, das CanScaleHeightTo nochmal geprüft wird.
        // Nur so kann festgestellt werden, ob es eigentlich veränerlich wäre, aber durch die Mini-Größe doch als unveränderlich gilt

        for (var tocheck = 0; tocheck < its.Count; tocheck++) {
            if (!its[tocheck].CanScaleHeightTo(scaleY)) {
                var pos = PositioOf(tocheck);

                #region Oberer Rand

                if (pos.Y < 0) {
                    newY[tocheck] = 0;
                    pos = PositioOf(tocheck);
                }

                #endregion

                for (var coll = 0; coll < tocheck; coll++) {
                    if (!its[tocheck].CanScaleHeightTo(scaleY)) {
                        var poscoll = PositioOf(coll);
                        if (pos.IntersectsWith(poscoll)) {
                            newY[tocheck] = poscoll.Top + poscoll.Height;
                            pos = PositioOf(tocheck);
                        }
                    }
                }
            }
        }

        #endregion

        #region Alle Items, den Abstand stutzen, wenn der vorgänger unveränderlich ist - nur bei ScaleY >1

        if (scaleY > 1) {
            for (var tocheck = 0; tocheck < its.Count; tocheck++) {
                if (!its[tocheck].CanScaleHeightTo(scaleY)) {
                    //var pos = PositioOf(tocheck);

                    // Nur der unmittelbare Nachfolger in derselben Spalte wird angezogen.
                    // Weitere Items behalten ihre skalierte Position, sonst werden sie
                    // auf unskalierte Editor-Koordinaten zurückgesetzt.
                    var follower = -1;

                    for (var coll = tocheck + 1; coll < its.Count; coll++) {
                        //var poscoll = PositioOf(coll);

                        if (its[coll].CanvasUsedArea.Y >= its[tocheck].CanvasUsedArea.Bottom && its[coll].CanvasUsedArea.IntersectsVericalyWith(its[tocheck].CanvasUsedArea)) {
                            if (follower < 0 || its[coll].CanvasUsedArea.Y < its[follower].CanvasUsedArea.Y) {
                                follower = coll;
                            }
                        }
                    }

                    if (follower >= 0) {
                        var neuerY = newY[tocheck] + newH[tocheck] + its[follower].CanvasUsedArea.Top - its[tocheck].CanvasUsedArea.Bottom;

                        // Die komplette Editor-Zeile des Nachfolgers mitziehen,
                        // damit Zeilen nicht auseinanderreißen, wenn nur ein
                        // Teil der Zeile unter fixen Items liegt.
                        for (var coll = tocheck + 1; coll < its.Count; coll++) {
                            if (Math.Abs(its[coll].CanvasUsedArea.Y - its[follower].CanvasUsedArea.Y) < 1) {
                                newY[coll] = neuerY;
                            }
                        }

                        //pos = PositioOf(tocheck);
                    }
                }
            }
        }

        #endregion

        #region  Alle veränderlichen Items von oben nach unten auf Überlappungen (auch dem Rand) prüfen - nur den Y-Wert.

        for (var tocheck = 0; tocheck < its.Count; tocheck++) {
            if (its[tocheck].CanScaleHeightTo(scaleY)) {
                var pos = PositioOf(tocheck);

                #region Oberer Rand

                if (pos.Y < 0) {
                    newY[tocheck] = 0;
                    pos = PositioOf(tocheck);
                }

                #endregion

                for (var coll = 0; coll < tocheck; coll++) {
                    var poscoll = PositioOf(coll);
                    if (pos.IntersectsWith(poscoll)) {
                        newY[tocheck] = poscoll.Top + poscoll.Height;
                        pos = PositioOf(tocheck);
                    }
                }
            }
        }

        #endregion

        #region  Alle veränderlichen Items von oben nach unten auf Überlappungen (auch dem Rand) prüfen - nur den Height-Wert stutzen.

        for (var tocheck = 0; tocheck < its.Count; tocheck++) {
            if (its[tocheck].CanScaleHeightTo(scaleY)) {
                var pos = PositioOf(tocheck);

                #region  Unterer Rand

                if (pos.Bottom > newHeight) {
                    newH[tocheck] = newHeight - pos.Y;
                    pos = PositioOf(tocheck);
                }

                #endregion

                #region  Alle Items stimmen mit dem Y-Wert, also ALLE prüfen, NACH dem Item

                for (var coll = tocheck + 1; coll < its.Count; coll++) {
                    var poscoll = PositioOf(coll);
                    if (pos.IntersectsWith(poscoll)) {
                        newH[tocheck] = poscoll.Top - pos.Top;
                        pos = PositioOf(tocheck);
                    }
                }

                #endregion
            }
        }

        #endregion

        #region Alle veränderlichen Items ausdehnen, um freien Platz nach unten zu füllen

        // Fehlerfall: veränderliche Items wurden durch Verschiebung (z.B. gap-stutzen) nach oben
        // geschoben, haben aber ihre Höhe nicht angepasst. Dadurch bleibt Leerraum unterhalb.
        for (var tocheck = 0; tocheck < its.Count; tocheck++) {
            if (its[tocheck].CanScaleHeightTo(scaleY)) {
                var pos = PositioOf(tocheck);
                var availableBottom = newHeight;

                for (var coll = tocheck + 1; coll < its.Count; coll++) {
                    // Nur Items in der gleichen Spalte (X-Überlappung) berücksichtigen
                    if (its[coll].CanvasUsedArea.IntersectsVericalyWith(its[tocheck].CanvasUsedArea)) {
                        availableBottom = Math.Min(availableBottom, PositioOf(coll).Top);
                    }
                }

                if (pos.Bottom < availableBottom) {
                    newH[tocheck] = availableBottom - pos.Top;
                }
            }
        }

        #endregion

        #region Feedback-Liste erstellen (p)

        var p = new List<RectangleF>();
        for (var ite = 0; ite < its.Count; ite++) {
            p.Add(PositioOf(ite));
        }

        #endregion

        return p;

        RectangleF PositioOf(int no) => new(newX[no], newY[no], newW[no], newH[no]);
    }

    public static List<(IAutosizable item, RectangleF newpos)> ResizeControls(CollectionPadItem padData, float newWidthPixel, float newhHeightPixel, string mode) {

        #region Items und Daten in einer sortierene Liste ermitteln, die es betrifft (its)

        List<IAutosizable> its = [];
        List<IAutosizable> outsideItems = [];

        foreach (var thisc in padData._internal) {
            if (thisc is not IAutosizable aas || !aas.IsVisibleForMe(mode, true)) { continue; }

            if (IsInDrawingArea(thisc.CanvasUsedArea, padData.CanvasUsedArea.ToRect())) {
                its.Add(aas);
            } else if (thisc is ReciverPadItem { MustBeInDrawingArea: false }) {
                outsideItems.Add(aas);
            }
        }

        its.Sort((it1, it2) => it1.CanvasUsedArea.Y.CompareTo(it2.CanvasUsedArea.Y));

        #endregion

        var p = ResizeControls(its, newWidthPixel, newhHeightPixel, padData.CanvasUsedArea.Width, padData.CanvasUsedArea.Height);

        var erg = new List<(IAutosizable item, RectangleF newpos)>();

        for (var x = 0; x < its.Count; x++) {
            erg.Add((its[x], p[x]));
        }

        foreach (var thiso in outsideItems) {
            var ua = thiso.CanvasUsedArea;
            erg.Add((thiso, new RectangleF(-ua.Width, -ua.Height, ua.Width, ua.Height)));
        }

        return erg;
    }

    public static float ZoomFitValue(RectangleF canvasBounds, Size controlSize) => canvasBounds.IsEmpty
            ? 1f
            : Math.Min(controlSize.Width / canvasBounds.Width,
            controlSize.Height / canvasBounds.Height);

    /// <summary>
    /// Nimmt ein Element auf; es erhält den höchsten Z-Order-Wert plus Lücke.
    /// </summary>
    public void Add(PadItem? item) {
        if (item is null) { Develop.DebugError("Item ist null"); return; }
        if (_internal.Contains(item)) { Develop.DebugError("Bereits vorhanden!"); return; }
        if (this[item.KeyName] is not null) { Develop.DebugPrint("Name bereits vorhanden: " + item.KeyName); return; }

        if (string.IsNullOrEmpty(item.KeyName)) { throw Develop.DebugError("Item ohne Namen!"); }

        // Die Z-Order vor der Aufnahme setzen: Der Journal-Block der Aufnahme
        // serialisiert das Item samt Z-Order — eine nachgelagerte, ereignisstumme
        // Zuweisung würde den Wert nur im Speicher haben und beim Laden verloren gehen.
        item.BeginInit();

        item.ZOrder = NextZOrder();

        item.EndInit();

        if (_internal.Add(item).IsFailed) { return; }

    }

    /// <summary>
    /// Liefert den nächsten freien Z-Order-Wert über dem höchsten bestehenden Element.
    /// </summary>
    private long NextZOrder() {
        var max = long.MinValue;
        foreach (var item in _internal) {
            if (item is not { IsDisposed: false }) { continue; }
            if (item.ZOrder > max) { max = item.ZOrder; }
        }

        return max == long.MinValue ? 0 : max + ZOrderGap;
    }

    /// <summary>
    /// Verteilt die Z-Order-Werte neu, wenn eine Lücke zu klein geworden ist; sonst bleibt alles unverändert.
    /// </summary>
    private void RepairZOrderGap(long newValue, long neighborValue) {
        if (Math.Abs(newValue - neighborValue) >= 2) { return; }

        var z = 0L;
        foreach (var item in _internal) {
            item.ZOrder = z;
            z += ZOrderGap;
        }
    }

    public void BringToFront(PadItem thisItem) {
        List<PadItem> sorted = [.. _internal.Order];
        if (sorted.Count == 0 || ReferenceEquals(sorted[^1], thisItem)) { return; }

        thisItem.ZOrder = sorted[^1].ZOrder + ZOrderGap;
    }

    public void Clear() => _ = _internal.Clear("Element entfernt");

    public bool Contains(PadItem item) => _internal.Contains(item);

    public void EineEbeneNachHinten(PadItem bpi) {
        List<PadItem> sorted = [.. _internal.Order];
        var i = sorted.IndexOf(bpi);
        if (i <= 0) { return; }

        var below = sorted[i - 1].ZOrder;
        bpi.ZOrder = i >= 2 ? (below + sorted[i - 2].ZOrder) / 2 : below - ZOrderGap;

        RepairZOrderGap(bpi.ZOrder, below);
    }

    public void EineEbeneNachVorne(PadItem bpi) {
        List<PadItem> sorted = [.. _internal.Order];
        var i = sorted.IndexOf(bpi);
        if (i < 0 || i >= sorted.Count - 1) { return; }

        var above = sorted[i + 1].ZOrder;
        bpi.ZOrder = i < sorted.Count - 2 ? (above + sorted[i + 2].ZOrder) / 2 : above + ZOrderGap;

        RepairZOrderGap(bpi.ZOrder, above);
    }

    /// <summary>
    /// Erzeugt ein Vorschaubild der Seite, auf dem alle Elemente vollständig und randlos zu sehen sind.
    /// </summary>
    public Bitmap? GeneratePreviewBitmap(int maxSize) {
        var usedArea = UsedAreaOfItems();
        if (usedArea.Width <= 0 || usedArea.Height <= 0) { return null; }

        var zoom = Math.Min(maxSize / usedArea.Width, maxSize / usedArea.Height);
        zoom = Math.Min(1, zoom);

        var bmpW = (int)Math.Round(usedArea.Width * zoom);
        var bmpH = (int)Math.Round(usedArea.Height * zoom);
        if (bmpW <= 0 || bmpH <= 0) { return null; }

        var bmp = new Bitmap(bmpW, bmpH);
        using var gr = Graphics.FromImage(bmp);

        var offsetX = -usedArea.Left * zoom;
        var offsetY = -usedArea.Top * zoom;
        var visibleArea = new Rectangle(0, 0, bmpW, bmpH);

        DrawItems(gr, visibleArea, visibleArea, zoom, offsetX, offsetY, false, false);
        return bmp;
    }

    public IEnumerator<PadItem> GetEnumerator() => _internal.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>
    /// Berechnet über das Export-Skript der Stammtabelle die dort erzeugten Variablen.
    /// Das Ergebnis wird zwischengespeichert, bis eine andere Tabelle verwendet wird.
    /// </summary>
    public List<ScriptVariable> GetExportVariables() {
        if (ReferenceTable is not { IsDisposed: false } tb) {
            _cachedExportVariables = null;
            _cachedExportVariablesTable = null;
            return [];
        }

        if (_cachedExportVariablesTable == tb && _cachedExportVariables is not null) {
            return _cachedExportVariables;
        }

        var row = tb.Row.FirstOrDefault();
        var feedback = tb.ExecuteScript(ScriptEventTypes.export, string.Empty, true, row, null, true, false, 0);

        _cachedExportVariables = feedback.Variables is { Count: > 0 } vars ? vars.ToList() : [];
        _cachedExportVariablesTable = tb;

        return _cachedExportVariables;
    }

    /// <summary>
    /// Erklärt in lesbarem Text, woher die Tabellen-Variablen kommen oder warum keine verfügbar sind.
    /// Wird an die übergebene Basis-QuickInfo angehängt.
    /// </summary>
    /// <param name="baseQuickInfo">Die vorhandene QuickInfo (z. B. aus der Description des Properties).</param>
    /// <param name="applicableVariableCount">Anzahl der für das jeweilige Steuerelement verwendbaren Variablen.</param>
    public string GetExportVariablesInfo(string baseQuickInfo, int applicableVariableCount) {
        string status;

        if (ReferenceTable is not { IsDisposed: false } tb) {
            status = "Keine Tabelle geladen.<br>Es können keine Variablen über das Kontextmenü eingefügt werden.";
        } else if (applicableVariableCount > 0) {
            status = $"Variablen der Tabelle <b>{tb.KeyName}</b> können über das Kontextmenü hinzugefügt werden.";
        } else {
            var exportScripts = tb.EventScript.Get(ScriptEventTypes.export);

            if (exportScripts.Count == 0) {
                status = $"Die Tabelle <b>{tb.KeyName}</b> hat kein Export-Skript.<br>Daher stehen keine Variablen zur Verfügung.";
            } else {
                var broken = exportScripts.FirstOrDefault(s => !s.IsOk());
                status = broken is not null
                    ? $"Das Export-Skript <b>{broken.KeyName}</b> der Tabelle <b>{tb.KeyName}</b> ist fehlerhaft und liefert keine Variablen."
                    : $"Das Export-Skript der Tabelle <b>{tb.KeyName}</b> liefert keine verwendbaren Variablen.";
            }
        }

        return string.IsNullOrEmpty(baseQuickInfo) ? status : baseQuickInfo + "<br><hr><br>" + status;
    }

    public override List<GenericControl> GetProperties(int widthOfControl) {
        List<GenericControl> result = [];
        result.AddRange(base.GetProperties(widthOfControl));

        if (Parent is null) {
            result.Add(new FlexiControl());
            result.Add(new FlexiControl("Referenztabelle:", widthOfControl, true));

            var tables = AllAvailableTables();
            result.Add(new FlexiControlForProperty<Table?>(() => ReferenceTable, tables));

            if (ReferenceTable is { IsDisposed: false } tb) {
                result.Add(new FlexiControlForDelegate(tb));
                result.Add(new FlexiControlForDelegate(OpenReferenceTablePreview, "Vorschau anzeigen", ImageCode.Auge));
            }
        }

        return result;
    }

    public RowEntryPadItem? GetRowEntryItem() {
        foreach (var thisit in this) {
            if (thisit is RowEntryPadItem repi) {
                return repi;
            }
        }

        return null;
    }

    public PadItem? HotItem(Point controlPoint, bool topLevel, bool mustEnabled, float zoom, float offsetX, float offsetY) {
        if (EditMode == EditMode.Locked && mustEnabled) { return null; }

        var canvasPoint = controlPoint.ControlToCanvas(zoom, offsetX, offsetY);

        //CreativePad.MouseCoords = canvasPoint.ToString();

        //// Prüfe die Grenzen nur, wenn nicht endlos
        //if (!_endless && !CanvasUsedArea.CanvasContainsx(canvasPoint)) { return null; }

        // Finde alle Items, die den Punkt enthalten
        PadItem? smallestHotItem = null;
        var smallestArea = float.MaxValue;

        foreach (var item in _internal) {
            if (item is not { IsDisposed: false }) { continue; }
            if (mustEnabled && !item.Enabled) { continue; }
            if (!item.CanvasContains(canvasPoint, zoom)) { continue; }
            var area = item.CanvasUsedArea.Width * item.CanvasUsedArea.Height;
            if (area < smallestArea) {
                smallestArea = area;
                smallestHotItem = item;
            }
        }

        // Nehme das kleinste Item (das oberste in der Z-Reihenfolge bei gleicher Größe)
        if (smallestHotItem is null) { return null; }
        // Wenn topLevel true ist, geben wir das gefundene Item zurück ohne tiefer zu gehen

        // Wenn topLevel true ist, geben wir das gefundene Item zurück ohne tiefer zu gehen
        if (topLevel) { return smallestHotItem; }

        // Wenn das kleinste Item eine ItemCollection ist, gehen wir tiefer
        if (smallestHotItem is CollectionPadItem { IsDisposed: false } icpi) {
            var alteredUsedArea = icpi.CanvasUsedArea.CanvasToControl(zoom, offsetX, offsetY, false);
            var (childScale, childOffsetX, childOffsetY) = AlterView(alteredUsedArea, zoom, offsetX, offsetY, icpi.AutoZoomFit, icpi.UsedAreaOfItems());

            var childHotItem = icpi.HotItem(controlPoint, false, mustEnabled, childScale, childOffsetX, childOffsetY);
            if (childHotItem is not null) { return childHotItem; }
        }

        return smallestHotItem;
    }

    public void OnStyleChanged() => StyleChanged?.Invoke(this, System.EventArgs.Empty);

    /// <summary>
    /// Öffnet ein Vorschau-Fenster, das für jede Zeile der Stammtabelle
    /// eine Live-Vorschau des Formulars samt berechneter Werte zeigt.
    /// </summary>
    public void OpenReferenceTablePreview() {
        if (ReferenceTable is not { IsDisposed: false } tb) { return; }
        using var f = new ReferenceTablePreviewForm(this, tb);
        f.ShowDialog();
    }

    public override List<string> ParseableItems() {
        if (IsDisposed) { return []; }

        if (!HasItems) { return []; }

        List<string> result = [.. base.ParseableItems()];

        result.ParseableAdd("Caption", Caption);

        result.ParseableAdd("Style", SheetStyle);

        result.ParseableAdd("BackColor", BackColor.ToArgb());

        result.ParseableAdd("PrintArea", RandinMm.ToString());

        result.ParseableAdd("Endless", Endless);

        result.ParseableAdd("Item", _internal);

        result.ParseableAdd("SnapMode", SnapMode);
        result.ParseableAdd("GridShow", GridShow);
        result.ParseableAdd("GridSnap", GridSnap);
        result.ParseableAdd("EditMode", (int)EditMode);
        result.ParseableAdd("ReferenceTable", _referenceTableName);
        result.ParseableAdd("ReferenceTableHintPath", _referenceTableHintPath);

        return result;
    }

    #region IFragmentStoreable

    /// <summary>
    /// Stellt die Konsistenz der Seite her: gültige Raster-Werte sicherstellen, die
    /// Head-Seite mit einem RowEntry-Empfänger sichern und die enthaltenen Elemente
    /// per Kette reparieren.
    /// </summary>
    public override void Repair() {
        if (IsDisposed) { return; }

        var gridMm = PixelToMm(AutosizableExtension.GridSize, CollectionPadItem.Dpi);

        // Nur ungültige Werte ersetzen: eingestellte Raster bleiben unangetastet,
        // damit Laden und Speichern denselben Inhalt erzeugen.
        if (GridShow <= 0) { GridShow = gridMm; }
        if (GridSnap <= 0) { GridSnap = gridMm; }

        // Der RowEntry-Empfänger gehört auf die Head-Seite; Layout-Seiten werden
        // nicht verändert, sonst würde der Roundtrip Inhalte ergänzen.
        if (IsHead() && _internal.Count > 0) {
            var found = GetRowEntryItem();

            if (found is null) {
                found = new RowEntryPadItem();
                Add(found);

                // Nur bei Neuanlage platzieren und einstellen: Ein geladener
                // RowEntry trägt seine gespeicherte Position, sonst verschiebt
                // der Reload den Inhalt und der Roundtrip bricht.
                found.SetCoordinates(new RectangleF(CanvasUsedArea.Width / 2 - 150, -30, 300, 30));
                found.Bei_Export_sichtbar = false;
            }
        }

        _internal.Repair();
    }

    /// <summary>
    /// Reicht eine Kind-Änderung weiter: ItemAdd/ItemRemove der Element-Sammlung
    /// bedienen die Seiten-Ereignisse; die Änderungen bekommen den Items-Segmenteintrag
    /// vorangestellt, den ItemPath-Satz mit dem Element-Schlüssel stellt die Sammlung
    /// selbst. Übrige Kinder erhalten den ItemPath-Satz mit deren Schlüssel,
    /// Punkt-Änderungen laufen über die Basis (Points-Navigationssatz).
    /// </summary>
    public override void ChildFragmentChanged(object? sender, FragmentChangedEventArgs e) {
        var fromItems = ReferenceEquals(sender, _internal);

        if (fromItems) {
            // Struktur-Änderungen der Element-Sammlung bedienen die Seiten-Ereignisse;
            // deren Cache-Invalidierung läuft UNABHÄNGIG vom Suppress-Modus (wie bei
            // PadItem.OnFragmentChanged), damit nach einem Parse kein veralteter Cache steht.
            switch ((FragmentTagType)e.TypeSelector) {
                case FragmentTagType.ItemAdd:
                    OnItemAdded();
                    break;

                case FragmentTagType.ItemRemove:
                    OnItemRemoved();
                    break;
            }
        }

        if (IsDisposed || IsEventsSuppressed) { return; }

        // Jede Element-Änderung kann die Belegung der Seite verändern.
        _usedAreaOfItemsDirty = true;

        if (fromItems) {
            OnFragmentChanged(e.WithNavigation(CollectionPadItemFragmentType.Items, string.Empty));
            return;
        }

        // Punkt-Änderungen kommen über die verdrahtete Punkt-Sammlung (oder direkt
        // vom Punkt); die Basis koppelt die Geometrie und schreibt den Points-Nav-Satz,
        // den die Leser-Seite der Punkt-Sammlung zuordnet.
        if (sender is not PointM && sender is not PointMCollection) {
            OnFragmentChanged(e.WithNavigation(FragmentTagType.ItemPath, FragmentChangedEventArgs.SenderKey(sender)));
            return;
        }

        base.ChildFragmentChanged(sender, e);
    }

    /// <summary>
    /// Schreibt den eigenen Block: Basis-Daten, die Seiten-Eigenschaften und die
    /// enthaltenen Elemente als Sub*-Satz.
    /// </summary>
    public override bool SerializeCore(Stream stream, int depth) {
        if (IsDisposed) { return true; }

        var allok = base.SerializeCore(stream, depth);
        allok &= FragmentRecord.Append(stream, depth, CollectionPadItemFragmentType.Caption, Caption);
        allok &= FragmentRecord.Append(stream, depth, CollectionPadItemFragmentType.SheetStyle, SheetStyle);
        allok &= FragmentRecord.Append(stream, depth, CollectionPadItemFragmentType.BackColor, BackColor);
        allok &= FragmentRecord.Append(stream, depth, CollectionPadItemFragmentType.PrintArea, RandinMm);
        allok &= FragmentRecord.Append(stream, depth, CollectionPadItemFragmentType.Endless, Endless);
        allok &= FragmentRecord.Append(stream, depth, CollectionPadItemFragmentType.AutoZoomFit, AutoZoomFit);
        allok &= FragmentRecord.Append(stream, depth, CollectionPadItemFragmentType.ShowAlways, ShowAlways);
        allok &= FragmentRecord.Append(stream, depth, CollectionPadItemFragmentType.ShowJointPoints, ShowJointPoints);
        allok &= FragmentRecord.Append(stream, depth, CollectionPadItemFragmentType.SnapMode, (int)SnapMode);
        allok &= FragmentRecord.Append(stream, depth, CollectionPadItemFragmentType.GridShow, GridShow);
        allok &= FragmentRecord.Append(stream, depth, CollectionPadItemFragmentType.GridSnap, GridSnap);
        allok &= FragmentRecord.Append(stream, depth, CollectionPadItemFragmentType.EditMode, (int)EditMode);
        allok &= FragmentRecord.Append(stream, depth, CollectionPadItemFragmentType.ReferenceTable, _referenceTableName);
        allok &= FragmentRecord.Append(stream, depth, CollectionPadItemFragmentType.ReferenceTableHintPath, _referenceTableHintPath);

        if (ReferenceTable is { Filename: { Length: > 0 } fn }) {
            _referenceTableHintPath = fn;
        }

        allok &= FragmentRecord.Append(stream, depth, CollectionPadItemFragmentType.Items, _internal);

        return allok;
    }

    /// <summary>
    /// Verarbeitet den eigenen Block; der Items-Segmenteintrag geht an die
    /// Element-Sammlung, die Seiten-Eigenschaften kommen im Switch, übrige
    /// Sätze an die Basis.
    /// </summary>
    public override bool DeserializeThis(Stream stream, FragmentRecord record) {
        switch ((CollectionPadItemFragmentType)record.LeafType) {
            case CollectionPadItemFragmentType.Items:
                return _internal.Deserialize(stream, record.Depth + 1);

            case CollectionPadItemFragmentType.Caption:
                Caption = record.StringContent;
                return true;

            case CollectionPadItemFragmentType.SheetStyle:
                SheetStyle = record.StringContent;
                return true;

            case CollectionPadItemFragmentType.BackColor:
                BackColor = record.ColorContent;
                return true;

            case CollectionPadItemFragmentType.PrintArea:
                RandinMm = record.PaddingContent;
                return true;

            case CollectionPadItemFragmentType.Endless:
                Endless = record.BoolContent;
                return true;

            case CollectionPadItemFragmentType.AutoZoomFit:
                AutoZoomFit = record.BoolContent;
                return true;

            case CollectionPadItemFragmentType.ShowAlways:
                ShowAlways = record.BoolContent;
                return true;

            case CollectionPadItemFragmentType.ShowJointPoints:
                ShowJointPoints = record.BoolContent;
                return true;

            case CollectionPadItemFragmentType.SnapMode:
                SnapMode = (SnapMode)record.IntContent;
                return true;

            case CollectionPadItemFragmentType.GridShow:
                GridShow = record.FloatContent;
                return true;

            case CollectionPadItemFragmentType.GridSnap:
                GridSnap = record.FloatContent;
                return true;

            case CollectionPadItemFragmentType.EditMode:
                EditMode = (EditMode)record.IntContent;
                return true;

            case CollectionPadItemFragmentType.ReferenceTable:
                _referenceTableName = record.StringContent;
                _referenceTableTried = false;
                return true;

            case CollectionPadItemFragmentType.ReferenceTableHintPath:
                _referenceTableHintPath = record.StringContent;
                _referenceTableTried = false;
                return true;

            default:
                return base.DeserializeThis(stream, record);
        }
    }

    /// <summary>
    /// Übernimmt die Seiten-Eigenschaften aus der Quelle; die Elemente werden
    /// über die ItemList-Journale abgeglichen.
    /// </summary>
    public override string Update(IFragmentStoreable source, string comment) {
        var f = base.Update(source, comment);
        if (f is { Length: > 0 }) { return f; }

        if (source is not CollectionPadItem scp) { return "Quelltyp ungültig"; }

        Caption = scp.Caption;
        SheetStyle = scp.SheetStyle;
        BackColor = scp.BackColor;
        RandinMm = scp.RandinMm;
        Endless = scp.Endless;
        AutoZoomFit = scp.AutoZoomFit;
        ShowAlways = scp.ShowAlways;
        ShowJointPoints = scp.ShowJointPoints;
        SnapMode = scp.SnapMode;
        GridShow = scp.GridShow;
        GridSnap = scp.GridSnap;
        EditMode = scp.EditMode;
        _referenceTableName = scp._referenceTableName;
        _referenceTableHintPath = scp._referenceTableHintPath;
        _referenceTableTried = false;

        return string.Empty;
    }

    #endregion

    public override bool ParseThis(string key, string value) {
        switch (key) {
            case "sheetsize":
                var _sheetSizeInMm = value.SizeFParse();
                Breite = _sheetSizeInMm.Width;
                Höhe = _sheetSizeInMm.Height;
                return true;

            case "printarea":
                RandinMm = value.PaddingParse();
                return true;

            case "caption":
                Caption = value.FromNonCritical();
                return true;

            case "backcolor":
                BackColor = Color.FromArgb(IntParse(value));
                return true;

            case "style":
                SheetStyle = value;
                return true;

            case "fontscale":
                return true;

            case "snapmode":
                SnapMode = (SnapMode)IntParse(value);
                return true;

            case "gridshow":
                GridShow = FloatParse(value);
                return true;

            case "gridsnap":
                GridSnap = FloatParse(value);
                return true;

            case "editmode":
                EditMode = (EditMode)IntParse(value);
                return true;

            case "referencetable":
                _referenceTableName = value.FromNonCritical();
                _referenceTableTried = false;
                return true;

            case "referencetablehintpath":
                _referenceTableHintPath = value.FromNonCritical();
                return true;

            case "items":
                if (!CreateItems(value)) { return false; }  // im ersten Step nur die items erzeugen....
                if (!ParseItems(value)) { return false; }// ...im zweiten können nun auch Beziehungen erstellt werden!
                return true;

            case "item":
                var i = NewByParsing<PadItem>(value.FromNonCritical());
                if (i is not null) { Add(i); }
                return true;

            case "connection":
                return true;

            case "dpi":
                if (IntParse(value) != Dpi) {
                    Develop.DebugPrint("Dpi Unterschied: " + Dpi + " <> " + value);
                }
                return true;

            case "sheetstyle":
                SheetStyle = value;
                return true;

            case "sheetstylescale":
                return true;

            case "endless":
                Endless = value.FromPlusMinus();
                return true;
        }

        return base.ParseThis(key, value);
    }

    public override string ReadableText() => BestCaption();

    public void Remove(PadItem? item) {
        if (IsDisposed) { return; }
        if (item is null || !_internal.Contains(item)) { return; }

        _ = _internal.Remove(item.KeyName);
    }

    public void RemoveRange(List<PadItem> remove) {
        foreach (var thisItem in remove) {
            Remove(thisItem);
        }
    }

    //Used: Only BZL
    public bool ReplaceVariable(string name, string wert) => ReplaceVariable(new StringScriptVariable(name, wert));

    public bool ReplaceVariable(ScriptVariable variable) {
        var did = false;
        foreach (var thisItem in _internal) {
            if (thisItem is ICanHaveVariables variables) {
                if (variables.ReplaceVariable(variable)) { did = true; }
            }
        }
        return did;
    }

    public ScriptEndedFeedback ReplaceVariables(RowItem? row) {
        if (row?.Table is not { IsDisposed: false } tb) { return new ScriptEndedFeedback("Keine Zeile angekommen", false, false, "Export"); }

        var script = tb.ExecuteScript(ScriptEventTypes.export, string.Empty, true, row, null, true, false, 0);
        if (script.Failed) { return script; }

        this.ParseVariables(script.Variables);

        return script;
    }

    public ScriptEndedFeedback ReplaceVariables(Table table, string rowkey) => ReplaceVariables(table.Row.GetByKey(rowkey));

    public bool ResetVariables() {
        if (IsDisposed) { return false; }
        var did = false;
        foreach (var thisItem in _internal) {
            if (thisItem is ICanHaveVariables variables) {
                if (variables.ResetVariables()) { did = true; }
            }
        }
        return did;
    }

    public void SaveAsBitmap(string filename) {
        var i = ToBitmap(1);
        if (i is null) { return; }

        switch (filename.FileSuffix().ToUpperInvariant()) {
            case "JPG":
            case "JPEG":
                i.Save(filename, ImageFormat.Jpeg);
                break;

            case "PNG":
                i.Save(filename, ImageFormat.Png);
                break;

            case "BMP":
                i.Save(filename, ImageFormat.Bmp);
                break;

            default:
                Forms.MessageBox.Show("Dateiformat unbekannt: " + filename.FileSuffix().ToUpperInvariant(), ImageCode.Warnung, "OK");
                return;
        }
    }

    public void SendToBack(PadItem thisItem) {
        List<PadItem> sorted = [.. _internal.Order];
        if (sorted.Count == 0 || ReferenceEquals(sorted[0], thisItem)) { return; }

        thisItem.ZOrder = sorted[0].ZOrder - ZOrderGap;
    }

    public void Swap(int index1, int index2) {
        if (IsDisposed) { return; }
        if (index1 == index2) { return; }

        List<PadItem> sorted = [.. _internal.Order];
        (sorted[index1].ZOrder, sorted[index2].ZOrder) = (sorted[index2].ZOrder, sorted[index1].ZOrder);
    }

    public override QuickImage SymbolForReadableText() => IsHead() ? QuickImage.Get(ImageCode.Diskette) : QuickImage.Get(ImageCode.Gruppe);

    public List<string> VisibleFor_AllUsed() {
        var l = new List<string>();

        foreach (var thisIt in _internal) {
            if (thisIt is ReciverPadItem csi) {
                l.AddRange(csi.VisibleFor);
            }

            if (thisIt is CollectionPadItem { IsDisposed: false } icpi) {
                l.AddRange(icpi.VisibleFor_AllUsed());
            }
        }

        l.Add(Administrator);
        l.Add(Everybody);
        l.Add("#User: " + UserName);

        l.AddRange(TableView.Permission_AllUsed(false));

        return Table.RepairUserGroups(l);
    }

    internal string BestCaption() {
        if (IsHead() && GetConnectedFormula() is { IsDisposed: false } cf) {
            return cf.Filename.FileNameWithoutSuffix();
        }

        if (string.IsNullOrEmpty(Caption)) { return "?"; }

        return Caption;
    }

    internal ConnectedFormula? GetConnectedFormula() {
        if (Parent is ConnectedFormula cf) { return cf; }

        if (Parent is CollectionPadItem icpi) { return icpi.GetConnectedFormula(); }
        return null;
    }

    /// <inheritdoc />
    /// <remarks>
    /// Vergibt für diese Seite und alle enthaltenen Elemente neue eindeutige Bezeichner.
    /// So entstehen z. B. beim Duplizieren keine doppelten Namen.
    /// </remarks>
    internal override void GetNewIdsForEverything() {
        base.GetNewIdsForEverything();
        foreach (var child in _internal) {
            var oldKey = child.KeyName;
            child.GetNewIdsForEverything();

            if (string.Equals(oldKey, child.KeyName, StringComparison.Ordinal)) { continue; }

            var f = _internal.ChangeKey(oldKey, child.KeyName);
            if (f is { Length: > 0 }) { Develop.DebugPrint("Umbenennen fehlgeschlagen: " + f); }
        }
    }

    /// <summary>
    /// Prüft, ob das Formular sichtbare Elemente enthält.
    /// Zeilenauswahlfelder zählen nicht mit.
    /// </summary>
    /// <returns></returns>
    internal bool HasVisibleItemsForMe(string mode) {
        if (IsDisposed) { return false; }

        foreach (var thisItem in this) {
            if (thisItem is ReciverPadItem { MustBeInDrawingArea: true } cspi) {
                if (cspi.IsVisibleForMe(mode, false)) { return true; }
            }
        }

        return false;
    }

    internal bool IsHead() => string.Equals(Caption, "Head", StringComparison.OrdinalIgnoreCase);

    internal PadItem? Next(PadItem bpi) {
        List<PadItem> sorted = [.. _internal.Order];
        var itemCount = sorted.IndexOf(bpi);
        if (itemCount < 0) { Develop.DebugError("Item im SortDefinition nicht enthalten"); }

        return itemCount >= 0 && itemCount < sorted.Count - 1 ? sorted[itemCount + 1] : null;
    }

    internal PadItem? Previous(PadItem bpi) {
        List<PadItem> sorted = [.. _internal.Order];
        var itemCount = sorted.IndexOf(bpi);
        if (itemCount < 0) { Develop.DebugError("Item im SortDefinition nicht enthalten"); }

        return itemCount > 0 ? sorted[itemCount - 1] : null;
    }

    internal void Resize(float newWidthPixel, float newhHeightPixel, bool changeControls, string mode) {
        if (_internal.Count == 0) { return; }

        if (changeControls) {
            var x = ResizeControls(this, newWidthPixel, newhHeightPixel, mode);

            #region Die neue Position in die Items schreiben

            foreach (var (item, newpos) in x) {
                item.SetCoordinates(newpos);
            }

            #endregion
        }

        Breite = PixelToMm(newWidthPixel, Dpi);
        Höhe = PixelToMm(newhHeightPixel, Dpi);
    }

    internal RectangleF UsedAreaOfItems() {
        if (!_usedAreaOfItemsDirty) { return _cachedUsedAreaOfItems; }

        _usedAreaOfItemsDirty = false;
        var x1 = float.MaxValue;
        var y1 = float.MaxValue;
        var x2 = float.MinValue;
        var y2 = float.MinValue;
        var done = false;
        foreach (var thisItem in _internal) {
            if (thisItem is not { IsDisposed: false }) { continue; }
            var ua = thisItem.CanvasUsedArea;
            if (ua.Width <= 0 || ua.Height <= 0) { continue; }
            if (!float.IsFinite(ua.Left) || !float.IsFinite(ua.Top) || !float.IsFinite(ua.Right) || !float.IsFinite(ua.Bottom)) { continue; }
            x1 = Math.Min(x1, ua.Left);
            y1 = Math.Min(y1, ua.Top);
            x2 = Math.Max(x2, ua.Right);
            y2 = Math.Max(y2, ua.Bottom);
            done = true;
        }

        _cachedUsedAreaOfItems = !done ? new RectangleF(-5, -5, 10, 10) : new RectangleF(x1, y1, x2 - x1, y2 - y1);
        return _cachedUsedAreaOfItems;
    }

    protected override RectangleF CalculateCanvasUsedArea() {
        if (!Endless) { return base.CalculateCanvasUsedArea(); }

        var f = UsedAreaOfItems();
        return new RectangleF(f.X + Plo.X, f.Y + Plo.Y, f.Width, f.Height);
    }

    protected override void Dispose(bool disposing) {
        base.Dispose(disposing);

        if (disposing) {
            Table.Added -= ReferenceTable_Added;

            foreach (var thisIt in _internal) {
                thisIt.Dispose();
            }

            this.Unregister(_internal);
            _internal.Dispose();
            UnRegisterEvents();

            ItemAdded = null;
            ItemRemoved = null;
            StyleChanged = null;
        } else {
            _internal.Clear("Pad verworfen");
        }
    }

    protected override void DrawExplicit(Graphics gr, Rectangle visibleAreaControl, RectangleF positionControl, float zoom, float offsetX, float offsetY, bool forPrinting) => DrawItems(gr, visibleAreaControl, positionControl, zoom, offsetX, offsetY, forPrinting, AutoZoomFit);

    protected override void OnParentChanged() {
        base.OnParentChanged();

        if (Parent is CollectionPadItem icpi) {
            icpi.StyleChanged += Icpi_StyleChanged;
        }

        Icpi_StyleChanged(Parent, System.EventArgs.Empty);
    }

    protected override void OnParentChanging() {
        base.OnParentChanging();
        UnRegisterEvents();
    }

    public override void OnFragmentChanged(FragmentChangedEventArgs e) {
        // IsSaved = false nur, wenn nicht gerade geparsed/initialisiert wird.
        // Während des Ladens gilt das Item als gespeichert (es kommt ja gerade
        // aus dem Speicher). Cache-Invalidierung passiert in der Basis.
        if (!IsEventsSuppressed) { IsSaved = false; }
        base.OnFragmentChanged(e);
    }

    private bool CreateItems(string toParse) {
        if (toParse.GetAllTags() is not { } x) { return false; }

        foreach (var pair in x) {
            switch (pair.Key.ToLowerInvariant()) {
                case "dpi":
                case "sheetstylescale":
                case "sheetstyle":
                    break;

                case "item":
                    var i = NewByParsing<PadItem>(pair.Value);
                    if (i is not null) { Add(i); }
                    break;

                default:
                    Develop.DebugPrint("Tag unbekannt: " + pair.Key);
                    break;
            }
        }
        return true;
    }

    private void DrawItems(Graphics gr, Rectangle visibleAreaControl, RectangleF positionControl, float zoom, float offsetX, float offsetY, bool forPrinting, bool autoZoomFit) {
        gr.PixelOffsetMode = PixelOffsetMode.None;

        var d = !Endless ? CanvasUsedArea.CanvasToControl(zoom, offsetX, offsetY, false) : visibleAreaControl;
        var ds = !Endless ? positionControl : visibleAreaControl;

        if (BackColor.A > 0) {
            var bb = BackgroundFill.GetBrush(BackColor);
            lock (bb) { gr.FillRectangle(bb, d); }
        }

        #region Grid

        if (GridShow > 0.1) {
            var tmpgrid = GridShow;

            while (MmToPixel(tmpgrid, Dpi).CanvasToControl(zoom) < 5) { tmpgrid *= 2; }

            var p = GridPen;
            float ex = 0;

            var po = new PointM(0, 0).CanvasToControl(zoom, offsetX, offsetY);
            float dxp, dyp, dxm, dym;

            lock (p) {
                do {
                    var mo = MmToPixel(ex * tmpgrid, Dpi).CanvasToControl(zoom);

                    dxp = po.X + mo;
                    dxm = po.X - mo;
                    dyp = po.Y + mo;
                    dym = po.Y - mo;

                    if (dxp > ds.Left && dxp < ds.Right) { gr.DrawLine(p, dxp, ds.Top, dxp, ds.Bottom); }
                    if (dyp > ds.Top && dyp < ds.Bottom) { gr.DrawLine(p, ds.Left, dyp, ds.Right, dyp); }

                    if (ex > 0) {
                        // erste Linie nicht doppelt zeichnen
                        if (dxm > ds.Left && dxm < ds.Right) { gr.DrawLine(p, dxm, ds.Top, dxm, ds.Bottom); }
                        if (dym > ds.Top && dym < ds.Bottom) { gr.DrawLine(p, ds.Left, dym, ds.Right, dym); }
                    }

                    ex++;
                } while (!(dxm < ds.Left &&
                        dym < ds.Top &&
                        dxp > ds.Right &&
                        dyp > ds.Bottom));
            }
        }

        #endregion

        #region Items selbst

        var (childScale, childOffsetX, childOffsetY) = AlterView(positionControl, zoom, offsetX, offsetY, autoZoomFit, UsedAreaOfItems());

        foreach (var thisItem in _internal) {
            gr.PixelOffsetMode = PixelOffsetMode.None;
            thisItem.Draw(gr, positionControl.ToRect(), childScale, childOffsetX, childOffsetY, forPrinting);
        }

        #endregion
    }

    private void Icpi_StyleChanged(object? sender, System.EventArgs e) {
        if (sender is IStyleable ist) {
            SheetStyle = ist.SheetStyle;
        }
    }

    /// <summary>
    /// Löst das Seiten-Ereignis für eine Element-Aufnahme aus.
    /// </summary>
    private void OnItemAdded() {
        // Cache-Invalidierung UNABHÄNGIG vom Suppress-Modus (wie bei
        // PadItem.OnFragmentChanged), damit nach einem Parse kein
        // veralteter Cache steht. Events erst außerhalb des Suppress-Modus.
        _usedAreaOfItemsDirty = true;
        if (IsDisposed || IsEventsSuppressed) { return; }
        ItemAdded?.Invoke(this, System.EventArgs.Empty);
    }

    private void OnItemRemoved() {
        _usedAreaOfItemsDirty = true;
        if (IsDisposed || IsEventsSuppressed) { return; }
        ItemRemoved?.Invoke(this, System.EventArgs.Empty);
    }

    private bool ParseItems(string toParse) {
        if (toParse.GetAllTags() is not { } xa) { return false; }

        foreach (var pair in xa) {
            switch (pair.Key.ToLowerInvariant()) {
                case "dpi":
                case "sheetstyle":
                case "sheetstylescale":
                    break;

                case "item":
                    var t = pair.Value;
                    if (t.StartsWith("[I]", StringComparison.Ordinal)) { t = t.FromNonCritical(); }
                    if (t.GetAllTags() is not { } xi) { return false; }

                    foreach (var thisIt in xi) {
                        switch (thisIt.Key) {
                            case "internalname":
                            case "keyname":
                                var it = this[thisIt.Value];
                                it?.Parse(t);
                                break;
                        }
                    }
                    break;

                default:
                    Develop.DebugPrint("Tag unbekannt: " + pair.Key);
                    break;
            }
        }
        return true;
    }

    /// <summary>
    /// Wird ausgelöst, wenn eine neue Tabelle hinzugefügt wurde.
    /// Passt Name oder Dateipfad zur gesuchten Stammtabelle, wird der Zugriff erneut versucht.
    /// </summary>
    private void ReferenceTable_Added(object? sender, LiveInstanceEventArgs<Table> e) {
        if (IsDisposed) { return; }
        if (_referenceTableTried && _referenceTable is not null) { return; }
        var tb = e.Instance;

        var matches = string.Equals(tb.KeyName, _referenceTableName, StringComparison.OrdinalIgnoreCase);
        if (!matches && tb is { Filename: { Length: > 0 } fn }) {
            matches = string.Equals(fn, _referenceTableHintPath, StringComparison.OrdinalIgnoreCase);
        }

        if (!matches) { return; }

        _referenceTableTried = false;
        OnDoUpdateSideOptionMenu();
    }

    private void UnRegisterEvents() {
        if (Parent is CollectionPadItem icpi) {
            icpi.StyleChanged -= Icpi_StyleChanged;
        }
    }

    #endregion
}