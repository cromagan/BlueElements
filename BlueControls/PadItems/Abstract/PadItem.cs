// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.Controls;
using BlueControls.EventArgs;
using System.IO;

namespace BlueControls.PadItems.Abstract;

/// <summary>
/// Basis für alle Elemente, die auf einer Seite platziert werden können.
/// </summary>
public abstract class PadItem : ParseableItem, IReadableTextWithKey, IMoveable, IComparable, ISimpleEditor, IFragmentStoreable {

    #region Fields

    public static readonly AssemblyAwareCache<PadItem> AllPadItems = new();

    public static readonly HatchBrush RedStripesBrush = new HatchBrush(HatchStyle.BackwardDiagonal, Color.FromArgb(200, 255, 0, 0), Color.Transparent);

    private static readonly Pen TinyItemPen = new(Color.Gray, 3);

    private RectangleF _canvasUsedArea;

    /// <summary>
    /// Fester Bezugspunkt, aus dem zusammen mit dem zweiten Punkt die Mitte des Objekts berechnet wird.
    /// </summary>
    private PointM? _jointReferenceFirst;

    /// <summary>
    /// Fester Bezugspunkt, aus dem zusammen mit dem ersten Punkt die Mitte des Objekts berechnet wird.
    /// </summary>
    private PointM? _jointReferenceSecond;

    #endregion

    #region Constructors

    protected PadItem(string keyName) : base() {
        BeginInit();

        try {
            KeyName = keyName;
            if (string.IsNullOrEmpty(KeyName)) { KeyName = GetUniqueKey(); }

            JointMiddle = new PointM(nameof(JointMiddle), 0, 0);

            MovablePoint = new(this);
            this.Register(MovablePoint);
        } finally { EndInit(); }
    }

    #endregion

    #region Events

    public event EventHandler? DoUpdateSideOptionMenu;

    public event EventHandler? ParentChanged;

    public event EventHandler? ParentChanging;

    /// <summary>
    /// Bubbling-Event für Fragment-Änderungen; Container reichen Änderungen
    /// ihrer Kinder per ChildFragmentChanged mit Navigationssatz zum Root weiter.
    /// </summary>
    public event EventHandler<FragmentChangedEventArgs>? FragmentChanged;

    #endregion

    #region Properties

    /// <summary>
    /// Wenn gewählt, ist dieses Element beim Ausdrucken oder Exportieren sichtbar.
    /// </summary>
    public bool Bei_Export_sichtbar {
        get;
        set {
            if (IsDisposed) { return; }
            if (field == value) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, PadItemFragmentType.Print, field));
        }
    } = true;

    /// <summary>
    /// Der Bereich, den das Objekt auf der Seite einnimmt, unabhängig von der aktuellen Ansicht.
    /// Verbindungslinien zu anderen Objekten zählen nicht mit.
    /// </summary>
    /// <remarks></remarks>
    public RectangleF CanvasUsedArea {
        get {
            if (_canvasUsedArea.IsEmpty) {
                _canvasUsedArea = CalculateCanvasUsedArea();
                //if (_canvasUsedArea.Width < 1 || _canvasUsedArea.Height < 1) {
                //    throw Develop.DebugError("Ungültige Abmaße!");
                //}
            }
            return _canvasUsedArea;
        }
    }

    /// <summary>
    /// Gibt an, ob das Element interaktiv ist (auswählbar, verschiebbar, Kontextmenü).
    /// </summary>
    public bool Enabled {
        get;
        set {
            if (IsDisposed) { return; }
            if (field == value) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, PadItemFragmentType.Enabled, field));
        }
    } = true;

    /// <summary>
    /// Die Mitte des Objekts, berechnet aus zwei festen Bezugspunkten.
    /// </summary>
    public PointM JointMiddle { get; }

    public string KeyName {
        get;
        set {
            if (field == value) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, PadItemFragmentType.KeyName, field));
        }
    }

    /// <summary>
    /// Die verschiebbaren Punkte des Objekts. Ihre Position wird mitgespeichert.
    /// </summary>
    public PointMCollection MovablePoint { get; }

    public virtual bool MoveXByMouse => true;
    public virtual bool MoveYByMouse => true;

    public string Page {
        get;
        set {
            if (field == value) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, PadItemFragmentType.Page, field));
        }
    } = string.Empty;

    // // TODO: Finalizer nur überschreiben, wenn "Dispose(bool disposing)" Code für die Freigabe nicht verwalteter Ressourcen enthält
    // ~PadItem()
    // {
    //     // Ändern Sie diesen Code nicht. Fügen Sie Bereinigungscode in der Methode "Dispose(bool disposing)" ein.
    //     Dispose(disposing: false);
    // }
    public object? Parent {
        get;
        set {
            if (value == field) { return; }

            OnParentChanging();
            field = value;
            OnParentChanged();
        }
    }

    /// <summary>
    /// Diese Punkte müssen gleichzeitig bewegt werden,
    /// wenn das ganze Objekt verschoben werden muss.
    /// </summary>
    public List<PointM> PointsForSuccessfullyMove { get; } = [];

    public virtual string QuickInfo {
        get;
        set {
            if (field == value) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, PadItemFragmentType.QuickInfo, field));
        }
    } = string.Empty;

    public bool ShowAlways {
        get {
            if (Parent is CollectionPadItem { IsDisposed: false } icpi) { return icpi.ShowAlways; }
            return this is CollectionPadItem { IsDisposed: false, ShowAlways: true }; // Wichtig, wegen NEW!
        }
    }

    public List<string> Tags { get; } = [];
    protected abstract int SaveOrder { get; }

    /// <summary>
    /// Reihenfolge des Elements auf der Seite (Z-Order); klein = hinten.
    /// Die enthaltende Sammlung vergibt die Werte mit Lücken.
    /// </summary>
    public long ZOrder {
        get;
        set {
            if (IsDisposed) { return; }
            if (field == value) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, PadItemFragmentType.ZOrder, field));
        }
    }

    #endregion

    #region IFragmentStoreable

    /// <summary>
    /// Stabiler Typ-Bezeichner für ItemAdd-Köpfe und den Typ-Satz des Standard-Kopfes;
    /// die ClassId (z. B. „TEXT“) bleibt über Namensänderungen hinweg lesbar und ist
    /// über NewByTypeName auflösbar.
    /// </summary>
    public virtual string TypeName => MyClassId;

    /// <summary>
    /// Unterdrückt Fragment- und Änderungs-Events über den Zähler der Basis (BeginInit/EndInit),
    /// damit Parse- und Fragment-Unterdrückung zusammenlaufen.
    /// </summary>
    void IFragmentStoreable.SuppressEvents() => BeginInit();

    /// <summary>
    /// Hebt die Unterdrückung von SuppressEvents wieder auf.
    /// </summary>
    void IFragmentStoreable.ResumeEvents() => EndInit();

    /// <summary>
    /// Löst das FragmentChanged-Event aus; unterdrückt im Suppress-Zustand und nach dem Verwerfen.
    /// Der Bereichs-Cache fällt dabei stets weg — auch beim Laden, damit nach einem Parse
    /// kein veralteter CanvasUsedArea steht.
    /// </summary>
    public virtual void OnFragmentChanged(FragmentChangedEventArgs e) {
        _canvasUsedArea = default;
        if (IsDisposed || IsEventsSuppressed) { return; }
        FragmentChanged?.Invoke(this, e);
    }

    /// <summary>
    /// Reicht eine Kind-Änderung an die übergeordneten Stufen weiter; Änderungen der
    /// Punkte bekommen den Points-Segmenteintrag vorangestellt, den Item-Nav-Satz
    /// mit dem Punkt-Schlüssel stellt die Sammlung selbst.
    /// </summary>
    public virtual void ChildFragmentChanged(object? sender, FragmentChangedEventArgs e) {
        if (IsDisposed || IsEventsSuppressed) { return; }

        // Nur MovablePoint ist als Fragment-Kind verdrahtet; den Item-Nav-Satz
        // mit dem Punkt-Schlüssel stellt die Sammlung selbst.
        OnFragmentChanged(e.WithNavigation(PadItemFragmentType.Points, string.Empty));
    }

    /// <summary>
    /// Schreibt die Grunddaten des Elements; Unterklassen rufen diese Methode auf
    /// und ergänzen ihre eigenen Daten. Je Feld ein Blatt-Satz, die Punkte als
    /// Sub*-Sätze mit dem Punkt-Schlüssel.
    /// </summary>
    public virtual bool SerializeCore(Stream stream, int depth) {
        if (IsDisposed) { return true; }

        var allok = true;
        allok &= FragmentRecord.Append(stream, depth, PadItemFragmentType.KeyName, KeyName);
        allok &= FragmentRecord.Append(stream, depth, PadItemFragmentType.Enabled, Enabled);
        allok &= FragmentRecord.Append(stream, depth, PadItemFragmentType.Print, Bei_Export_sichtbar);
        allok &= FragmentRecord.Append(stream, depth, PadItemFragmentType.QuickInfo, QuickInfo);
        allok &= FragmentRecord.Append(stream, depth, PadItemFragmentType.Page, Page);
        allok &= FragmentRecord.Append(stream, depth, PadItemFragmentType.Tags, Tags);
        allok &= FragmentRecord.Append(stream, depth, PadItemFragmentType.ZOrder, ZOrder);

        foreach (var thisPoint in MovablePoint) {
            allok &= FragmentRecord.Append(stream, depth, PadItemFragmentType.Points, thisPoint.KeyName, thisPoint);
        }

        return allok;
    }

    /// <summary>
    /// Lädt die Grunddaten des Elements; den Points-Segmenteintrag reicht die Basis
    /// an die Punkt-Sammlung weiter, Unterklassen verarbeiten zuerst ihre eigenen
    /// Daten und reichen übrige Sätze an diese Basis weiter.
    /// </summary>
    public virtual bool DeserializeThis(Stream stream, FragmentRecord record) {
        switch ((PadItemFragmentType)record.LeafType) {
            case PadItemFragmentType.KeyName:
                KeyName = record.StringContent;
                break;

            case PadItemFragmentType.Enabled:
                Enabled = record.BoolContent;
                break;

            case PadItemFragmentType.Print:
                Bei_Export_sichtbar = record.BoolContent;
                break;

            case PadItemFragmentType.QuickInfo:
                QuickInfo = record.StringContent;
                break;

            case PadItemFragmentType.Page:
                Page = record.StringContent;
                break;

            case PadItemFragmentType.Tags:
                Tags.Clear();
                Tags.AddRange(record.ListContent);
                break;

            case PadItemFragmentType.ZOrder:
                ZOrder = record.LongContent;
                break;

            case PadItemFragmentType.Points:
                if (record.StringContent is { Length: > 0 } pointKey) {
                    if (MovablePoint.GetByKey(pointKey) is not { } point) {
                        // Punkt unbekannt: den Block dennoch konsumieren, damit der
                        // Stream vor dem nächsten Satz der eigenen Ebene steht.
                        SkipBlock(stream, record.Depth);
                        return true;
                    }

                    return point.Deserialize(stream, record.Depth + 1);
                }

                // Journal-Nav ohne Punkt-Schlüssel: die Folge-Sätze gehören der
                // Punkt-Sammlung (ItemPath/ItemAdd/ItemRemove der Punkte).
                return MovablePoint.Deserialize(stream, record.Depth + 1);

            default:
                // Unbekannter Blatt-Typ — Satz überspringen
                break;
        }

        return true;
    }

    /// <summary>
    /// Übernimmt die Grunddaten aus der Quelle; die Property-Setter melden die
    /// Änderungen selbst. Punkte werden schlüsselweise abgeglichen.
    /// </summary>
    public virtual string Update(IFragmentStoreable source) {
        if (source is not PadItem sp || sp.MyClassId != MyClassId) { return "Quelltyp ungültig"; }

        KeyName = sp.KeyName;
        Enabled = sp.Enabled;
        Bei_Export_sichtbar = sp.Bei_Export_sichtbar;
        QuickInfo = sp.QuickInfo;
        Page = sp.Page;
        ZOrder = sp.ZOrder;
        Tags.Clear();
        Tags.AddRange(sp.Tags);

        foreach (var thisPoint in sp.MovablePoint) {
            if (MovablePoint.GetByKey(thisPoint.KeyName) is not { } point) { continue; }
            point.Update(thisPoint);
        }

        return string.Empty;
    }

    /// <summary>
    /// Konsumiert alle Sätze tiefer als die angegebene Ebene; der Stream bleibt
    /// vor dem nächsten Satz der eigenen Ebene stehen.
    /// </summary>
    protected static void SkipBlock(Stream stream, int depth) {
        while (true) {
            var pos = stream.Position;

            if (FragmentRecord.TryReadNext(stream) is not { } skip) { stream.Position = pos; break; }

            if (skip.Depth <= depth) { stream.Position = pos; break; }
        }
    }

    #endregion

    #region Methods

    public static void DrawPoints(Graphics gr, IEnumerable<PointM> points, float zoom, float offsetX, float offsetY, Design design, States state, bool showName) {
        foreach (var p in points) {
            p.Draw(gr, zoom, offsetX, offsetY, design, state);

            if (showName) {
                var t = p.CanvasToControl(zoom, offsetX, offsetY);
                var r = new Rectangle(t.X + 5, t.Y + 0, 200, 200);
                Skin.Draw_FormatedText(gr, p.KeyName, null, Alignment.Top_Left, r, design, state, null, false, false);
            }
        }
    }

    public static bool IsInDrawingArea(RectangleF drawingKoordinates, Rectangle visibleArea) => visibleArea.IsEmpty || drawingKoordinates.IntersectsWith(visibleArea);

    public virtual void AddedToCollection(CollectionPadItem parent) {
        if (IsDisposed) { return; }
        Parent = parent;
    }

    /// <summary>
    /// Prüft, ob sich der angegebene Punkt auf dem Element befindet.
    /// Der Zoomfaktor sorgt dafür, dass auch winzige Objekte wie Punkte oder Linien sicher getroffen werden.
    /// </summary>
    /// <remarks></remarks>
    public virtual bool CanvasContains(PointF value, float zoom) {
        var tmp = CanvasUsedArea; // Umwandlung, um den Bezug zur Klasse zu zerstören

        var ne = 6.ControlToCanvas(zoom) + 1;
        tmp.Inflate(ne, ne);
        return tmp.Contains(value);
    }

    public int CompareTo(object? obj) {
        if (obj is PadItem v) {
            return SaveOrder.CompareTo(v.SaveOrder);
        }

        Develop.DebugError("Falscher Objecttyp!");
        return 0;
    }

    public void Draw(Graphics gr, Rectangle visibleAreaControl, float zoom, float offsetX, float offsetY, bool forPrinting) {
        if (forPrinting && !Bei_Export_sichtbar && !ShowAlways || zoom < 0.00001) { return; }

        var positionControl = CanvasUsedArea.CanvasToControl(zoom, offsetX, offsetY, false);

        // Linien genau Waagerecht oder Senkrecht
        //if (positionControl.Width < 1 || positionControl.Height < 1) { return; }

        if (ShowAlways || IsInDrawingArea(positionControl, visibleAreaControl)) {
            DrawExplicit(gr, visibleAreaControl, positionControl, zoom, offsetX, offsetY, forPrinting);

            if (!forPrinting) {
                if (zoom > 1) {
                    var bp = BorderDraw.GetPen(Color.Gray, zoom);
                    lock (bp) { gr.DrawRectangle(bp, positionControl); }
                } else {
                    lock (ZoomPad.PenGray) { gr.DrawRectangle(ZoomPad.PenGray, positionControl); }
                }

                if (positionControl is { Width: < 1, Height: < 1 }) {
                    lock (TinyItemPen) { gr.DrawEllipse(TinyItemPen, positionControl.Left - 5, positionControl.Top - 5, 10, 10); }
                    lock (ZoomPad.PenGray) { gr.DrawLine(ZoomPad.PenGray, positionControl.PointOf(Alignment.Top_Left), positionControl.PointOf(Alignment.Bottom_Right)); }
                }

                if (!Bei_Export_sichtbar) {
                    var q = QuickImage.Get("Drucker|16||1");
                    var qBmp = (Bitmap)q;
                    lock (qBmp) { gr.DrawImageUnscaled(qBmp, positionControl.X, positionControl.Y); }
                }

                if (this is IErrorCheckable iec) {
                    var r = iec.ErrorReason();

                    if (!string.IsNullOrEmpty(r)) {
                        lock (RedStripesBrush) { gr.FillRectangle(RedStripesBrush, positionControl); }
                        var q = QuickImage.Get("Kritisch|32||1");
                        var qBmp = (Bitmap)q;
                        lock (qBmp) { gr.DrawImageUnscaled(qBmp, positionControl.X, positionControl.Y); }
                    }
                }
                //if (CreativePad.Highlight == this) { gr.DrawRectangle(new Pen(Color.Red, 5), positionControl); }
            }
        }
    }

    public void DrawToBitmap(Bitmap? bmp, float scale, float offsetX, float offsetY, bool forPrinting) {
        if (bmp is null) { return; }
        using var gr = Graphics.FromImage(bmp);
        var positionControl = CanvasUsedArea.CanvasToControl(scale, offsetX, offsetY, false);
        DrawExplicit(gr, new Rectangle(0, 0, bmp.Width, bmp.Height), positionControl, scale, offsetX, offsetY, forPrinting);
    }

    /// <summary>
    /// Liefert die Einstellungen des Elements für das Seitenmenü.
    /// Alle Steuerlemente werden neu erzeugt und automatisch wieder freigegeben.
    /// </summary>
    /// <returns></returns>
    public virtual List<GenericControl> GetProperties(int widthOfControl) {
        List<GenericControl> result = [];
        if (Parent is not null) {
            result.Add(new FlexiControl("Allgemein:", widthOfControl, true));
            result.Add(new FlexiControlForProperty<bool>(() => Bei_Export_sichtbar));
        }
        return result;
    }

    /// <summary>
    /// Setzt die Startposition, damit ein neues Element mittig im Editor erscheint.
    /// </summary>
    /// <param name="x"></param>
    /// <param name="y"></param>
    /// <param name="width"></param>
    /// <param name="height"></param>
    public abstract void InitialPosition(int x, int y, int width, int height);

    public void Move(float x, float y, bool isMouse) {
        if (x == 0 && y == 0) { return; }
        foreach (var t in PointsForSuccessfullyMove) {
            t.Move(x, y, isMouse);
        }
        // JointPoint werden bewegt, wenn der JointParentPoint angesprochen wird
    }

    //}

    public override List<string> ParseableItems() {
        if (IsDisposed) { return []; }
        List<string> result = [.. base.ParseableItems()];
        result.ParseableAdd("Key", KeyName);
        result.ParseableAdd("Enabled", Enabled);
        result.ParseableAdd("Print", Bei_Export_sichtbar);
        result.ParseableAdd("QuickInfo", QuickInfo);
        result.ParseableAdd("ZOrder", ZOrder);
        //result.ParseableAdd("ZoomPadding", _zoomPadding);

        foreach (var thisPoint in MovablePoint) {
            result.ParseableAdd("Point", thisPoint as IStringable);
        }

        result.ParseableAdd("Tags", Tags, false);

        return result;
    }

    public override bool ParseThis(string key, string value) {
        switch (key) {
            case "type":
            case "classid": // Wurde bereits abgefragt, dadurch ist erst die Routine aufgerufen worden
                return value.ToNonCritical() == MyClassId;

            case "enabled":
                Enabled = value.FromPlusMinus();
                return true;

            case "checked":
                return true;

            case "tag":
                //Tags.Add(value.FromNonCritical());
                return true;

            case "print":
                Bei_Export_sichtbar = value.FromPlusMinus();
                return true;

            case "point":
                if (value.StartsWith("[I]", StringComparison.Ordinal)) { value = value.FromNonCritical(); }

                foreach (var thisPoint in MovablePoint) {
                    if (value.Contains("Name=" + thisPoint.KeyName + ",")) {
                        thisPoint.Parse(value);
                    }
                    if (value.Contains("Name=\"" + thisPoint.KeyName + "\",")) {
                        thisPoint.Parse(value);
                    }
                }

                return true;

            case "removetoo": // TODO: Alt, löschen, 02.03.2020
                //RemoveToo.AddRange(value.FromNonCritical().SplitAndCutByCr());
                return true;

            case "removetoogroup":// TODO: Alt, löschen, 30.09.2024
                return true;

            case "key":
            case "keyname":
            case "internalname":
                KeyName = value;
                return true;

            case "zoompadding":
                //_zoomPadding = IntParse(value);
                return true;

            case "quickinfo":
                QuickInfo = value.FromNonCritical();
                return true;

            case "page":
                Page = value.FromNonCritical();
                return true;

            case "zorder":
                ZOrder = LongParse(value);
                return true;

            case "tags":
                Tags.Clear();
                Tags.AddRange(value.SplitBy("|").FromNonCritical());
                return true;
        }

        return false;
    }

    //    ParseFinished(parsestring);
    //}
    public virtual void PointMoved(object? sender, MoveEventArgs e) {
        // Bewusst leer: die Punkte melden ihre Änderungen selbst per FragmentChanged.
    }

    public abstract string ReadableText();

    public abstract QuickImage? SymbolForReadableText();

    public Bitmap? ToBitmap(float scale) {
        var r = CanvasUsedArea;
        if (r.Width == 0) { return null; }

        CollectGarbage();

        do {
            if (r.Width.CanvasToControl(scale) > 15000) {
                scale *= 0.8f;
            } else if (r.Height.CanvasToControl(scale) > 15000) {
                scale *= 0.8f;
            } else if (r.Width.CanvasToControl(scale) * r.Height.CanvasToControl(scale) > 90000000) {
                scale *= 0.8f;
            } else {
                break;
            }
        } while (true);

        var bmp = new Bitmap(r.Width.CanvasToControl(scale), r.Height.CanvasToControl(scale));

        DrawToBitmap(bmp, scale, -r.Left.CanvasToControl(scale), -r.Top.CanvasToControl(scale), true);

        //using var gr = Graphics.FromImage(I);
        //gr.Clear(BackColor);
        //if (!DrawToBitmap(gr, r.Left.CanvasToControl(scale), r.Top.CanvasToControl(scale), I.CanvasSize, true, false, States.Standard)) {
        //    return ToBitmap(scale);
        //}

        return bmp;
    }

    internal virtual void GetNewIdsForEverything() => KeyName = GetUniqueKey();

    protected abstract RectangleF CalculateCanvasUsedArea();

    /// <summary>
    /// Verwirft den zwischengespeicherten Bereich; die nächste Abfrage von CanvasUsedArea berechnet ihn neu.
    /// </summary>
    protected void ResetCanvasUsedArea() => _canvasUsedArea = default;

    protected void CalculateJointMiddle(PointM firstPoint, PointM secondPoint) {
        _jointReferenceFirst ??= firstPoint;
        _jointReferenceSecond ??= secondPoint;

        if (firstPoint != _jointReferenceFirst) {
            Develop.DebugError("Refernz-Punkt falsch!");
            return;
        }

        if (_jointReferenceSecond != secondPoint) {
            Develop.DebugError("Refernz-Punkt falsch!");
            return;
        }

        JointMiddle.SetTo((firstPoint.X + secondPoint.X) / 2, (firstPoint.Y + secondPoint.Y) / 2, false);
    }

    protected override void Dispose(bool disposing) {
        // base.Dispose FIRST: setzt _isDisposedFlag und verhindert doppelten Cleanup.
        base.Dispose(disposing);

        if (disposing) {
            DoUpdateSideOptionMenu = null;
            ParentChanged = null;
            ParentChanging = null;
            FragmentChanged = null;

            JointMiddle.Dispose();
            MovablePoint.Dispose();
        }
    }

    protected abstract void DrawExplicit(Graphics gr, Rectangle visibleAreaControl, RectangleF positionControl, float zoom, float offsetX, float offsetY, bool forPrinting);

    protected void OnDoUpdateSideOptionMenu() {
        if (IsDisposed || IsEventsSuppressed) { return; }
        DoUpdateSideOptionMenu?.Invoke(this, System.EventArgs.Empty);
    }

    protected virtual void OnParentChanged() {
        if (IsDisposed || IsEventsSuppressed) { return; }
        ParentChanged?.Invoke(this, System.EventArgs.Empty);
    }

    protected virtual void OnParentChanging() {
        if (IsDisposed || IsEventsSuppressed) { return; }
        ParentChanging?.Invoke(this, System.EventArgs.Empty);
    }

    #endregion
}