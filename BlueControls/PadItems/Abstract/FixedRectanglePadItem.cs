// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.Controls;
using System.IO;

namespace BlueControls.PadItems.Abstract;

/// <summary>
/// Basis für Elemente mit fester Größe, die nur verschoben, nicht in der Größe verändert werden können.
/// </summary>
public abstract class FixedRectanglePadItem : PadItem {

    #region Fields

    private readonly PointM _pl;

    /// <summary>
    /// Der Hauptpunkt links oben. Alle übrigen Punkte richten sich nach ihm.
    /// </summary>
    private readonly PointM _pLo;

    private readonly PointM _pLu;

    private readonly PointM _po;

    private readonly PointM _pr;

    private readonly PointM _pRo;

    private readonly PointM _pRu;

    private readonly PointM _pu;

    /// <summary>
    /// Die feste Größe des Objekts.
    /// </summary>
    private SizeF _canvassize = SizeF.Empty;

    #endregion

    #region Constructors

    protected FixedRectanglePadItem(string keyName) : base(keyName) {
        BeginInit();

        try {
            _pLo = new PointM("LO", 0, 0);
            _pRo = new PointM("RO", 0, 0);
            _pRu = new PointM("RU", 0, 0);
            _pLu = new PointM("LU", 0, 0);
            _pl = new PointM("L", 0, 0);
            _pr = new PointM("R", 0, 0);
            _po = new PointM("O", 0, 0);
            _pu = new PointM("U", 0, 0);

            _po.MoveXByMouse = false;
            _pu.MoveXByMouse = false;
            _pl.MoveYByMouse = false;
            _pr.MoveYByMouse = false;

            MovablePoint.Add(_pLo, ChangeFlags.None);
            MovablePoint.Add(_pRo, ChangeFlags.None);
            MovablePoint.Add(_pLu, ChangeFlags.None);
            MovablePoint.Add(_pRu, ChangeFlags.None);
            MovablePoint.Add(_pl, ChangeFlags.None);
            MovablePoint.Add(_pr, ChangeFlags.None);
            MovablePoint.Add(_pu, ChangeFlags.None);
            MovablePoint.Add(_po, ChangeFlags.None);
            PointsForSuccessfullyMove.Add(_pLo);
        } finally { EndInit(); }
    }

    #endregion

    #region Properties

    /// <summary>
    /// Die Breite des Objekts in mm.
    /// </summary>
    public float Breite {
        get => (float)Math.Round(PixelToMm(_canvassize.Width, CollectionPadItem.Dpi), 2, MidpointRounding.AwayFromZero);
        set {
            if (IsDisposed) { return; }
            if (Math.Abs(Breite - value) < DefaultTolerance) { return; }
            CanvasSize = _canvassize with { Width = MmToPixel(value, CollectionPadItem.Dpi) };
        }
    }

    /// <summary>
    /// Die feste Größe des Objekts in Pixeln.
    /// </summary>
    public SizeF CanvasSize {
        get => _canvassize;
        set {
            if (Math.Abs(_canvassize.Width - value.Width) < DefaultTolerance && Math.Abs(_canvassize.Height - value.Height) < DefaultTolerance) { return; }
            _canvassize = value;
            OnPointChanged(_pLo);
            OnFragmentChanged(new FragmentChangedEventArgs(this, FixedRectanglePadItemFragmentType.CanvasSize, _canvassize, "Leinwandgröße angepasst"));
        }
    }

    /// <summary>
    /// Die Höhe des Objekts in mm.
    /// </summary>
    public float Höhe {
        get => (float)Math.Round(PixelToMm(_canvassize.Height, CollectionPadItem.Dpi), 2, MidpointRounding.AwayFromZero);
        set {
            if (IsDisposed) { return; }
            if (Math.Abs(Höhe - value) < DefaultTolerance) { return; }
            CanvasSize = _canvassize with { Height = MmToPixel(value, CollectionPadItem.Dpi) };
        }
    }

    #endregion

    #region Methods

    public override List<GenericControl> GetProperties(int widthOfControl) {
        List<GenericControl> result =
        [   .. base.GetProperties(widthOfControl),
            new FlexiControl(),
            new FlexiControlForProperty<float>(() => Breite) { Suffix = "mm" },
            new FlexiControlForProperty<float>(() => Höhe) { Suffix = "mm" },

        ];
        return result;
    }

    public override void InitialPosition(int x, int y, int width, int height) {
        var ua = CanvasUsedArea;
        SetLeftTopPoint(x - ua.Width / 2f + width / 2f, y - ua.Height / 2f + height / 2f);
    }

    public override List<string> ParseableItems() {
        if (IsDisposed) { return []; }
        List<string> result = [.. base.ParseableItems()];
        result.ParseableAdd("Size", _canvassize);

        return result;
    }

    public override bool ParseFinished() {
        var t = base.ParseFinished();
        SizeChanged();
        return t;
    }

    public override bool ParseThis(string key, string value) {
        switch (key) {
            case "size":
                _canvassize = value.SizeParse();
                return true;
        }

        return base.ParseThis(key, value);
    }

    #region IFragmentStoreable

    /// <summary>
    /// Schreibt den eigenen Block: Basis-Daten und die feste Größe in Pixeln.
    /// </summary>
    public override bool SerializeCore(Stream stream, int depth) {
        if (IsDisposed) { return true; }

        var allok = base.SerializeCore(stream, depth);
        allok &= FragmentRecord.Append(stream, depth, FixedRectanglePadItemFragmentType.CanvasSize, _canvassize);
        return allok;
    }

    /// <summary>
    /// Verarbeitet den eigenen Block; die Größe wird direkt übernommen, die
    /// Punkte kommen als eigene Sub*-Sätze. Übrige Sätze gehen an die Basis.
    /// </summary>
    public override bool DeserializeThis(Stream stream, FragmentRecord record) {
        switch ((FixedRectanglePadItemFragmentType)record.LeafType) {
            case FixedRectanglePadItemFragmentType.CanvasSize:
                _canvassize = record.SizeFContent;
                return true;

            default:
                return base.DeserializeThis(stream, record);
        }
    }

    /// <summary>
    /// Übernimmt die feste Größe aus der Quelle; die Punkte-Angleichung läuft
    /// über die Basis.
    /// </summary>
    public override string Update(IFragmentStoreable source, string comment) {
        var f = base.Update(source, comment);
        if (f is { Length: > 0 }) { return f; }

        if (source is not FixedRectanglePadItem frp) { return "Quelltyp ungültig"; }

        CanvasSize = frp.CanvasSize;
        return string.Empty;
    }

    #endregion

    /// <summary>
    /// Richtet das Rechteck am verschobenen Griff aus und erhält seine feste Größe.
    /// </summary>
    protected override void OnPointChanged(PointM point) {
        if (point == _pl || point == _pLu) { _pLo.X = point.X; }
        if (point == _po || point == _pRo) { _pLo.Y = point.Y; }
        if (point == _pr || point == _pRo || point == _pRu) { _pLo.X = point.X - _canvassize.Width; }
        if (point == _pu || point == _pLu || point == _pRu) { _pLo.Y = point.Y - _canvassize.Height; }

        _pRu.SetTo(_pLo.X + _canvassize.Width, _pLo.Y + _canvassize.Height, false);
        _pRo.SetTo(_pRu.X, _pLo.Y, false);
        _pLu.SetTo(_pLo.X, _pRu.Y, false);
        SizeChanged();
    }

    public void SetLeftTopPoint(float x, float y) => _pLo.SetTo(x, y, false);

    public void SizeChanged() {
        // Punkte immer komplett setzen. Um eventuelle Parsing-Fehler auszugleichen
        _pl.SetTo(_pLo.X, _pLo.Y + (_pLu.Y - _pLo.Y) / 2, false);
        _pr.SetTo(_pRo.X, _pLo.Y + (_pLu.Y - _pLo.Y) / 2, false);
        _pu.SetTo(_pLo.X + (_pRo.X - _pLo.X) / 2, _pRu.Y, false);
        _po.SetTo(_pLo.X + (_pRo.X - _pLo.X) / 2, _pRo.Y, false);
        CalculateJointMiddle(_pl, _pr);
    }

    protected override RectangleF CalculateCanvasUsedArea() => new(_pLo.X, _pLo.Y, CanvasSize.Width, CanvasSize.Height);

    #endregion
}
