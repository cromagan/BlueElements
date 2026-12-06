// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.Controls;
using System.IO;

namespace BlueControls.PadItems.Abstract;

/// <summary>
/// Basis für Elemente, die in der Größe verändert und gedreht werden können.
/// </summary>
public abstract class SizeableRectanglePadItem : PadItem {

    #region Constructors

    protected SizeableRectanglePadItem(string keyName) : base(keyName) {
        BeginInit();

        try {
            Plo = new PointM(this, "LO", 0, 0);
            Pro = new PointM(this, "RO", 0, 0);
            Pru = new PointM(this, "RU", 0, 0);
            Plu = new PointM(this, "LU", 0, 0);
            Pl = new PointM(this, "L", 0, 0);
            Pr = new PointM(this, "R", 0, 0);
            Po = new PointM(this, "O", 0, 0);
            Pu = new PointM(this, "U", 0, 0);

            Po.MoveXByMouse = false;
            Pu.MoveXByMouse = false;
            Pl.MoveYByMouse = false;
            Pr.MoveYByMouse = false;

            MovablePoint.Add(Plo);
            MovablePoint.Add(Pro);
            MovablePoint.Add(Plu);
            MovablePoint.Add(Pru);
            MovablePoint.Add(Pl);
            MovablePoint.Add(Pr);
            MovablePoint.Add(Pu);
            MovablePoint.Add(Po);
            PointsForSuccessfullyMove.Add(Plo);
            PointsForSuccessfullyMove.Add(Pru);
            CalculateJointMiddle(Pl, Pr);
            Drehwinkel = 0;
        } finally { EndInit(); }
    }

    #endregion

    #region Properties

    /// <summary>
    /// Die Breite des Objekts in mm.
    /// </summary>
    public virtual float Breite {
        get => (float)Math.Round(PixelToMm(CanvasUsedArea.Width, CollectionPadItem.Dpi), 2, MidpointRounding.AwayFromZero);
        set {
            if (IsDisposed) { return; }
            if (Math.Abs(Breite - value) < DefaultTolerance) { return; }
            Pru.X = Plo.X + MmToPixel(value, CollectionPadItem.Dpi);
        }
    }

    /// <summary>
    /// Dreht das Objekt. Die Angabe erfolgt in Grad.
    /// </summary>
    public int Drehwinkel {
        get;
        set {
            if (IsDisposed) { return; }
            if (field == value) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, SizeableRectanglePadItemFragmentType.Rotation, field, "Objekt gedreht"));
        }
    }

    /// <summary>
    /// Die Höhe des Objekts in mm.
    /// </summary>
    public virtual float Höhe {
        get => (float)Math.Round(PixelToMm(CanvasUsedArea.Height, CollectionPadItem.Dpi), 2, MidpointRounding.AwayFromZero);
        set {
            if (IsDisposed) { return; }
            if (Math.Abs(Höhe - value) < DefaultTolerance) { return; }
            Pru.Y = Plo.Y + MmToPixel(value, CollectionPadItem.Dpi);
        }
    }

    protected PointM Pl { get; }
    protected PointM Plo { get; }
    protected PointM Plu { get; }
    protected PointM Po { get; }
    protected PointM Pr { get; }
    protected PointM Pro { get; }
    protected PointM Pru { get; }
    protected PointM Pu { get; }

    #endregion

    #region Methods

    public override List<GenericControl> GetProperties(int widthOfControl) {
        List<GenericControl> result =
        [   .. base.GetProperties(widthOfControl),
            new FlexiControl(),
            new FlexiControlForProperty<float>(() => Breite) { Suffix = "mm" },
            new FlexiControlForProperty<float>(() => Höhe) { Suffix = "mm" },
            new FlexiControlForProperty<int>(() => Drehwinkel) { Suffix = "°" },

        ];
        return result;
    }

    public override void InitialPosition(int x, int y, int width, int height) => SetCoordinates(new RectangleF(x, y, width, height));

    public override List<string> ParseableItems() {
        if (IsDisposed) { return []; }
        List<string> result = [.. base.ParseableItems()];
        result.ParseableAdd("Rotation", Drehwinkel);
        return result;
    }

    public override bool ParseFinished() {
       var t = base.ParseFinished();
        CalculateSlavePoints();
        return t;
    }

    public override bool ParseThis(string key, string value) {
        switch (key) {
            case "fixsize": // TODO: Entfernt am 24.05.2021
                //_größe_fixiert = value.FromPlusMinus();
                return true;

            case "rotation":
                Drehwinkel = IntParse(value);
                return true;
        }
        return base.ParseThis(key, value);
    }

    #region IFragmentStoreable

    /// <summary>
    /// Schreibt den eigenen Block: Basis-Daten und den Drehwinkel.
    /// </summary>
    public override bool SerializeCore(Stream stream, int depth) {
        if (IsDisposed) { return true; }

        var allok = base.SerializeCore(stream, depth);
        allok &= FragmentRecord.Append(stream, depth, SizeableRectanglePadItemFragmentType.Rotation, Drehwinkel);
        return allok;
    }

    /// <summary>
    /// Verarbeitet den eigenen Block; übrige Sätze gehen an die Basis.
    /// </summary>
    public override bool DeserializeThis(Stream stream, FragmentRecord record) {
        switch ((SizeableRectanglePadItemFragmentType)record.LeafType) {
            case SizeableRectanglePadItemFragmentType.Rotation:
                Drehwinkel = record.IntContent;
                return true;

            default:
                return base.DeserializeThis(stream, record);
        }
    }

    /// <summary>
    /// Übernimmt den Drehwinkel aus der Quelle.
    /// </summary>
    public override string Update(IFragmentStoreable source, string comment) {
        var f = base.Update(source, comment);
        if (f is { Length: > 0 }) { return f; }

        if (source is not SizeableRectanglePadItem srp) { return "Quelltyp ungültig"; }

        Drehwinkel = srp.Drehwinkel;
        return string.Empty;
    }

    #endregion

    /// <summary>
    /// Koppelt die Eck- und Kantenpunkte an den bewegten Punkt und rechnet die
    /// Kantenpunkte sowie die Mitte neu.
    /// </summary>
    protected override void OnPointChanged(PointM point) {
        var x = point.X;
        var y = point.Y;

        if (point == Plo) {
            Po.Y = y;
            Pl.X = x;
        }

        if (point == Pro) {
            Po.Y = y;
            Pr.X = x;
        }

        if (point == Plu) {
            Pl.X = x;
            Pu.Y = y;
        }

        if (point == Pru) {
            Pr.X = x;
            Pu.Y = y;
        }

        if (point == Po) {
            Plo.Y = y;
            Pro.Y = y;
        }

        if (point == Pu) {
            Plu.Y = y;
            Pru.Y = y;
        }

        if (point == Pl) {
            Plo.X = x;
            Plu.X = x;
        }

        if (point == Pr) {
            Pro.X = x;
            Pru.X = x;
        }

        CalculateSlavePoints();
    }

    public void SetCoordinates(RectangleF r) {
        Plo.SetTo(r.PointOf(Alignment.Top_Left), false);
        Pru.SetTo(r.PointOf(Alignment.Bottom_Right), false);
    }

    protected override RectangleF CalculateCanvasUsedArea() => new(Math.Min(Plo.X, Pru.X),
                                                               Math.Min(Plo.Y, Pru.Y),
                                                               Math.Abs(Pru.X - Plo.X),
                                                               Math.Abs(Pru.Y - Plo.Y));

    protected void CalculateSlavePoints() {
        // Punkte immer komplett setzen. Um eventuelle Parsing-Fehler auszugleichen
        Pl.SetTo(Plo.X, Plo.Y + (Plu.Y - Plo.Y) / 2, false);
        Pr.SetTo(Pro.X, Plo.Y + (Plu.Y - Plo.Y) / 2, false);
        Pu.SetTo(Plo.X + (Pro.X - Plo.X) / 2, Pru.Y, false);
        Po.SetTo(Plo.X + (Pro.X - Plo.X) / 2, Pro.Y, false);
        CalculateJointMiddle(Pl, Pr);
    }

    #endregion
}