// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.Controls;
using BlueControls.PadItems.Abstract;
using System.IO;
using static BlueBasics.ClassesStatic.Geometry;

namespace BlueControls.PadItems;

/// <summary>
/// Ein Bildstreifen, der zwischen zwei Punkten aufgespannt und gedreht werden kann.
/// </summary>
public class ComicCompPadItem : PadItem {

    #region Fields

    /// <summary>
    /// Die gedrehten Eckpunkte des Bildes, berechnet aus den beiden Gelenkpunkten.
    /// </summary>
    private readonly PointM _ber_Lo = new();

    private readonly PointM _ber_Lu = new();

    private readonly PointM _ber_Ro = new();

    private readonly PointM _ber_Ru = new();

    private Bitmap? _bitmap;

    /// <summary>
    /// True, während die Verbindungspunkte programmatisch neu ausgerichtet werden;
    /// verhindert, dass die Ausrichtung selbst wieder die Polar-Referenz-Werte neu rechnet.
    /// </summary>
    private bool _jointPointsAligning;

    private int _width;

    #endregion

    #region Constructors

    public ComicCompPadItem() : this(string.Empty, null) { }

    public ComicCompPadItem(string keyName, Bitmap? bitmap) : base(keyName) {
        BeginInit();

        try {
            _bitmap = bitmap;
            _width = 100;
            JointPoints = new();
            P1 = new PointM(this, "Punkt1", 0, 0);
            P2 = new PointM(this, "Punkt2", 0, 0);
            PointsForSuccessfullyMove.Add(P1);
            PointsForSuccessfullyMove.Add(P2);
            MovablePoint.Add(P1);
            MovablePoint.Add(P2);
            CalculateJointMiddle(P1, P2);
            this.Register(JointPoints);
            ImageChanged();
        } finally { EndInit(); }
    }

    #endregion

    #region Properties

    public static string ClassId => "COMIC";

    public Bitmap? Bitmap {
        get => _bitmap;
        set {
            if (_bitmap == value) { return; }
            _bitmap = value;
            ImageChanged();
        }
    }

    /// <summary>
    /// Zusätzliche Verbindungspunkte am Bild.
    /// Ihre Lage wird als Abstand und Winkel zur Bildmitte gespeichert.
    /// </summary>
    public PointMCollection JointPoints { get; }

    /// <summary>
    /// Der erste Endpunkt des Bildstreifens.
    /// </summary>
    public PointM P1 { get; }

    /// <summary>
    /// Der zweite Endpunkt des Bildstreifens.
    /// </summary>
    public PointM P2 { get; }

    /// <summary>
    /// Die Breite des Bildstreifens.
    /// </summary>
    public int Width {
        get => _width;
        set {
            if (_width == value) { return; }
            _width = value;
            ResetCanvasUsedArea();
            OnFragmentChanged(new FragmentChangedEventArgs(this, ComicCompPadItemFragmentType.Width, _width, "Breite angepasst"));
        }
    }

    protected override int SaveOrder => 999;

    private bool ShowJointPoints {
        get {
            if (Parent is CollectionPadItem { IsDisposed: false } icpi) { return icpi.ShowJointPoints; }
            return false;
        }
    }

    #endregion

    #region Methods

    public void AddJointPointAbsolute(string name, float x, float y) {
        // Die Ablage ist schlüsselbasiert: doppelte Namen erhalten einen Fortlaufenden-Zusatz.
        var key = name;
        var nr = 2;

        while (JointPoints.GetByKey(key) is not null) {
            key = name + nr;
            nr++;
        }

        var p = new PointM(this, key, x, y);
        p.Distance = GetLength(JointMiddle, p);
        p.Angle = GetAngle(JointMiddle, p) - GetAngle(P1, P2);
        _ = JointPoints.Add(p);
    }

    public override bool CanvasContains(PointF value, float zoom) {
        var ne = 6.ControlToCanvas(zoom) + 1;

        if (value.DistanzZuStrecke(P1, P2) < ne) { return true; }
        foreach (var thispoint in PointsForSuccessfullyMove) {
            if (GetLength(value, (PointF)thispoint) < ne) { return true; }
        }
        return false;
    }

    public void DoJointPoint(PointM p) {
        if (JointPoints.Contains(p)) {
            p.Distance = GetLength(JointMiddle, p);
            p.Angle = GetAngle(JointMiddle, p) - GetAngle(P1, P2);
        }
    }

    public override List<GenericControl> GetProperties(int widthOfControl) {
        List<GenericControl> result = [
            new FlexiControlForProperty<int>(() => Width),
                .. base.GetProperties(widthOfControl),
        ];
        result.Add(new FlexiControlForDelegate(Verbindungspunkt_hinzu, "Verbindungspunkt hinzu", ImageCode.PlusZeichen));
        return result;
    }

    public Bitmap GetTransformedBitmap() {
        //USED: BZL
        var r = CanvasUsedArea;
        var bmp = new Bitmap((int)r.Width, (int)r.Height);
        using var gr = Graphics.FromImage(bmp);
        gr.Clear(Color.White);
        var p = new PointF[4];
        p[0] = (PointF)_ber_Lo;
        p[1] = (PointF)_ber_Ro;
        p[2] = (PointF)_ber_Lu;
        p[3] = (PointF)_ber_Ru;
        var minX = float.MaxValue;
        var minY = float.MaxValue;
        for (var z = 0; z <= 3; z++) {
            minX = Math.Min(p[z].X, minX);
            minY = Math.Min(p[z].Y, minY);
        }
        for (var z = 0; z <= 3; z++) {
            p[z].X -= minX;
            p[z].Y -= minY;
        }
        PointF[] destPara2 = [p[0], p[1], p[2]]; //LO,RO,RU
        if (_bitmap is not null) {
            gr.DrawImage(_bitmap, destPara2, new RectangleF(0, 0, _bitmap.Width, _bitmap.Height), GraphicsUnit.Pixel);
        }
        return bmp;
    }

    public override void InitialPosition(int x, int y, int width, int height) {
        P1.SetTo(x + width / 2, y, false);
        P2.SetTo(x + width / 2, y + height, false);
    }

    public override List<string> ParseableItems() => [];

    public override bool ParseThis(string key, string value) {
        Develop.DebugPrint_NichtImplementiert(true);
        return true;
    }

    /// <summary>
    /// Baut nach dem Laden die abgeleiteten Werte neu auf; die Punkte kommen ohne Moved-Events aus dem Stream.
    /// </summary>
    public override bool ParseFinished() {
        var t = base.ParseFinished();
        CalculateJointMiddle(P1, P2);
        return t;
    }

    #region IFragmentStoreable

    // Update-Override: Bild und Streifenbreite sind eigene Skalar-Felder; die
    // JointPoints laufen über ItemAdd/ItemRemove-Journale.

    /// <summary>
    /// Reicht eine Kind-Änderung weiter; Änderungen der Verbindungspunkte bekommen
    /// den JointPoints-Segmenteintrag vorangestellt, den Item-Nav-Satz mit dem
    /// Punkt-Schlüssel stellt die Sammlung selbst. Ein direkt verschobener
    /// Verbindungspunkt bekommt seine Polar-Referenz-Werte (Distance/Angle) neu.
    /// </summary>
    public override void ChildFragmentChanged(object? sender, FragmentChangedEventArgs e) {
        if (IsDisposed || IsEventsSuppressed) { return; }

        if (ReferenceEquals(sender, JointPoints)) {
            if (!_jointPointsAligning && JointPoints.GetByKey(e.SourceKey) is { } point) {
                DoJointPoint(point);
            }

            OnFragmentChanged(e.WithNavigation(ComicCompPadItemFragmentType.JointPoints, string.Empty));
            return;
        }

        base.ChildFragmentChanged(sender, e);
    }

    /// <summary>
    /// Schreibt den eigenen Block: Basis-Daten, Bild, Streifenbreite und die Verbindungspunkte als Sub*-Satz.
    /// </summary>
    public override bool SerializeCore(Stream stream, int depth) {
        if (IsDisposed) { return true; }

        var allok = base.SerializeCore(stream, depth);
        allok &= FragmentRecord.Append(stream, depth, ComicCompPadItemFragmentType.Bitmap, _bitmap);
        allok &= FragmentRecord.Append(stream, depth, ComicCompPadItemFragmentType.Width, _width);
        allok &= FragmentRecord.Append(stream, depth, ComicCompPadItemFragmentType.JointPoints, JointPoints);

        return allok;
    }

    /// <summary>
    /// Verarbeitet den eigenen Block; Bild, Streifenbreite und der JointPoints-Segmenteintrag
    /// gehen an die eigenen Felder bzw. an die Verbindungspunkte, übrige Sätze an die Basis.
    /// </summary>
    public override bool DeserializeThis(Stream stream, FragmentRecord record) {
        switch ((ComicCompPadItemFragmentType)record.LeafType) {
            case ComicCompPadItemFragmentType.Bitmap:
                _bitmap = record.BitmapContent;
                return true;

            case ComicCompPadItemFragmentType.Width:
                _width = record.IntContent;
                return true;

            case ComicCompPadItemFragmentType.JointPoints:
                return JointPoints.Deserialize(stream, record.Depth + 1);

            default:
                return base.DeserializeThis(stream, record);
        }
    }

    /// <summary>
    /// Übernimmt Bild und Streifenbreite aus der Quelle; die Property-Setter melden die Änderungen selbst.
    /// </summary>
    public override string Update(IFragmentStoreable source, string comment) {
        var f = base.Update(source, comment);
        if (f is { Length: > 0 }) { return f; }

        if (source is not ComicCompPadItem src) { return "Quelltyp ungültig"; }

        Bitmap = src.Bitmap;
        Width = src.Width;
        return string.Empty;
    }

    #endregion

    /// <summary>
    /// Rechnet die Mitte und die Lage der Verbindungspunkte neu, wenn sich die
    /// Endpunkte der Aufspannung geändert haben.
    /// </summary>
    protected override void OnPointChanged(PointM point) {
        CalculateJointMiddle(P1, P2);
        PositionJointPoints();
    }

    public override string ReadableText() => "Bewegliches Element";

    public void SetCoordinates(Rectangle r) {
        _width = r.Width;
        P1.SetTo(r.PointOf(Alignment.Top_HorizontalCenter), false);
        P2.SetTo(r.PointOf(Alignment.Bottom_HorizontalCenter), false);
    }

    public override QuickImage SymbolForReadableText() => QuickImage.Get(ImageCode.Verschieben, 16);

    public void Verbindungspunkt_hinzu() => AddJointPointAbsolute("Neuer Verbindungspunkt", JointMiddle.X, JointMiddle.Y);
    protected override RectangleF CalculateCanvasUsedArea() {
        //var wp12 = AngleOfMiddleLine();
        var angleOfMiddleLine = GetAngle(P1, JointMiddle);

        _ber_Lo.SetTo(P1, _width / 2f, angleOfMiddleLine - 90, false);
        _ber_Ro.SetTo(P1, _width / 2f, angleOfMiddleLine + 90, false);
        _ber_Lu.SetTo(P2, _width / 2f, angleOfMiddleLine - 90, false);
        _ber_Ru.SetTo(P2, _width / 2f, angleOfMiddleLine + 90, false);
        List<PointM> x =
        [
            P1,
            P2,
            _ber_Lo,
            _ber_Ro,
            _ber_Lu,
            _ber_Ru
        ];
        var x1 = float.MaxValue;
        var y1 = float.MaxValue;
        var x2 = float.MinValue;
        var y2 = float.MinValue;
        foreach (var thisPoint in x) {
            x1 = Math.Min(thisPoint.X, x1);
            y1 = Math.Min(thisPoint.Y, y1);
            x2 = Math.Max(thisPoint.X, x2);
            y2 = Math.Max(thisPoint.Y, y2);
        }
        return new RectangleF(x1, y1, x2 - x1, y2 - y1);
    }

    protected override void Dispose(bool disposing) {
        if (disposing) {
            JointPoints.Dispose();
        }
        base.Dispose(disposing);
    }

    protected override void DrawExplicit(Graphics gr, Rectangle visibleAreaControl, RectangleF positionControl, float zoom, float offsetX, float offsetY, bool forPrinting) {
        var lOt = _ber_Lo.CanvasToControl(zoom, offsetX, offsetY);
        var rOt = _ber_Ro.CanvasToControl(zoom, offsetX, offsetY);
        var rUt = _ber_Ru.CanvasToControl(zoom, offsetX, offsetY);
        var lUt = _ber_Lu.CanvasToControl(zoom, offsetX, offsetY);
        PointF[] destPara2 = [lOt, rOt, lUt];
        if (_bitmap is not null) {
            gr.DrawImage(_bitmap, destPara2, new RectangleF(0, 0, _bitmap.Width, _bitmap.Height), GraphicsUnit.Pixel);
        }
        if (_bitmap is null || !forPrinting) {
            gr.DrawLine(ZoomPad.PenGray, lOt, rOt);
            gr.DrawLine(ZoomPad.PenGray, rOt, rUt);
            gr.DrawLine(ZoomPad.PenGray, rUt, lUt);
            gr.DrawLine(ZoomPad.PenGray, lUt, lOt);
            gr.DrawLine(ZoomPad.PenGray, P1.CanvasToControl(zoom, offsetX, offsetY), P2.CanvasToControl(zoom, offsetX, offsetY));
        }

        if (!forPrinting && ShowJointPoints) {
            DrawPoints(gr, JointPoints, zoom, offsetX, offsetY, Design.HandlePoint_Joint, States.Standard, true);
        }
    }

    /// <summary>
    /// Setzt die Aufspannung auf die Bildmaße neu und meldet das Bild als Fragment-Änderung.
    /// </summary>
    private void ImageChanged() {
        P1.X = 0f;
        P1.Y = 0f;
        if (_bitmap is null) {
            P2.X = 100f;
            P2.Y = 100f;
        } else {
            P2.X = _bitmap.Width;
            P2.Y = _bitmap.Height;
        }
        OnFragmentChanged(new FragmentChangedEventArgs(this, ComicCompPadItemFragmentType.Bitmap, _bitmap, "Bild ausgetauscht"));
    }

    /// <summary>
    /// Richtet die Verbindungspunkte an der aktuellen Aufspannung aus; ihre
    /// Polar-Referenz-Werte (Distance/Angle) bleiben erhalten.
    /// </summary>
    private void PositionJointPoints() {
        if (JointPoints.Count == 0) { return; }

        _jointPointsAligning = true;
        try {
            var angle = GetAngle(P1, P2);
            foreach (var thispoint in JointPoints) {
                thispoint.SetTo(JointMiddle, thispoint.Distance, thispoint.Angle + angle, false);
            }
        } finally {
            _jointPointsAligning = false;
        }
    }

    #endregion
}