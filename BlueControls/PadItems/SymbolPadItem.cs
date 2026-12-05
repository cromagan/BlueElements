// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.Controls;
using BlueControls.PadItems.Abstract;
using System.IO;

namespace BlueControls.PadItems;

/// <summary>
/// Ein Symbol in wählbarer Form und Farbe, zum Beispiel ein Pfeil.
/// </summary>
public class SymbolPadItem : SizeableRectanglePadItem, IStyleableOne {

    #region Constructors

    public SymbolPadItem() : base(string.Empty) {
        // Suppress-Modus whrend der Konstruktion: Property-Setter lsen keine
        // Change-Events aus. Siehe ParseableItem.ISupportInitialize.
        BeginInit();
        try {
            Symbol = Contour.Arrow;
            Hintergrundfarbe = Color.White;
            Randfarbe = Color.Black;
            Randdicke = 1;
        } finally {
            EndInit();
        }
    }

    #endregion

    #region Properties

    public static string ClassId => "Symbol";

    public BlueFont? Font { get; set; }

    /// <summary>
    /// Farbe der Fläche hinter dem Symbol.
    /// </summary>
    public Color Hintergrundfarbe {
        get;
        set {
            if (field == value) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, SymbolPadItemFragmentType.BackColor, field, "Property intern geändert"));
        }
    }

    /// <summary>
    /// Stärke des Randes.
    /// </summary>
    public float Randdicke {
        get;
        set {
            if (Math.Abs(field - value) < DefaultTolerance) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, SymbolPadItemFragmentType.BorderWidth, field, "Property intern geändert"));
        }
    }

    /// <summary>
    /// Farbe des Randes.
    /// </summary>
    public Color Randfarbe {
        get;
        set {
            if (field == value) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, SymbolPadItemFragmentType.BorderColor, field, "Property intern geändert"));
        }
    }

    public string SheetStyle => Parent is IStyleable ist ? ist.SheetStyle : string.Empty;

    /// <summary>
    /// Aussehen des Rahmens um das Symbol.
    /// </summary>
    public PadStyles Style {
        get;
        set {
            if (field == value) { return; }
            field = value;
            this.InvalidateFont();
            OnFragmentChanged(new FragmentChangedEventArgs(this, SymbolPadItemFragmentType.Style, (int)field, "Property intern geändert"));
        }
    } = PadStyles.Standard;

    /// <summary>
    /// Die Form des Symbols.
    /// </summary>
    public Contour Symbol {
        get;
        set {
            if (field == value) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, SymbolPadItemFragmentType.Contour, (int)field, "Property intern geändert"));
        }
    }

    protected override int SaveOrder => 999;

    #endregion

    #region Methods

    public override List<GenericControl> GetProperties(int widthOfControl) {
        List<GenericControl> result =
        [
            new FlexiControlForProperty<Contour>(() => Symbol, ItemsOf(typeof(Contour))),
            new FlexiControlForProperty<float>(() => Randdicke ){ Suffix = "Pixel" },
            new FlexiControlForProperty<Color>(() => Randfarbe),
            new FlexiControlForProperty<Color>(() => Hintergrundfarbe),
            .. base.GetProperties(widthOfControl),
        ];
        return result;
    }

    public override List<string> ParseableItems() {
        if (IsDisposed) { return []; }
        List<string> result = [.. base.ParseableItems()];
        result.ParseableAdd("Contour", Symbol);
        result.ParseableAdd("Backcolor", Hintergrundfarbe.ToArgb());
        result.ParseableAdd("BorderColor", Randfarbe.ToArgb());
        result.ParseableAdd("BorderWidth", Randdicke);
        result.ParseableAdd("Style", Style);
        return result;
    }

    public override bool ParseThis(string key, string value) {
        switch (key) {
            case "symbol":
            case "contour":
                Symbol = (Contour)IntParse(value);
                return true;

            case "backcolor":
                Hintergrundfarbe = ColorParse(value);
                return true;

            case "bordercolor":
                Randfarbe = ColorParse(value);
                return true;

            case "borderwidth":
                FloatTryParse(value.FromNonCritical(), out var tRanddicke);
                Randdicke = tRanddicke;
                return true;

            case "style":
                Style = (PadStyles)IntParse(value);
                return true;

            case "fill": // alt: 28.11.2019
            case "whiteback": // alt: 28.11.2019
                return true;
        }
        return base.ParseThis(key, value);
    }

    public override string ReadableText() => "Symbol";

    public override QuickImage SymbolForReadableText() => QuickImage.Get(ImageCode.Stern, 16);

    protected override void Dispose(bool disposing) {
        base.Dispose(disposing);
        UnRegisterEvents();
    }

    protected override void DrawExplicit(Graphics gr, Rectangle visibleAreaControl, RectangleF positionControl, float zoom, float offsetX, float offsetY, bool forPrinting) {
        if (Symbol is Contour.None or Contour.Undefined) { return; }

        var trp = positionControl.PointOf(Alignment.Horizontal_Vertical_Center);
        var w = (int)positionControl.Width;
        var h = (int)positionControl.Height;
        var p = GraphicsPaths.GetContour(Symbol, w, h);

        if (p is not null && Parent is not null) {
            gr.TranslateTransform(trp.X, trp.Y);
            gr.RotateTransform(-Drehwinkel);
            gr.TranslateTransform(-w / 2f, -h / 2f);
            gr.FillPath(new SolidBrush(Hintergrundfarbe), p);
            gr.DrawPath(new Pen(Randfarbe, Randdicke.CanvasToControl(zoom)), p);
            gr.ResetTransform();
        }
    }

    protected override void OnParentChanged() {
        base.OnParentChanged();
        this.InvalidateFont();
        if (Parent is CollectionPadItem icpi) {
            icpi.StyleChanged += Icpi_StyleChanged;
        }
    }

    protected override void OnParentChanging() {
        base.OnParentChanging();
        UnRegisterEvents();
    }

    private void Icpi_StyleChanged(object? sender, System.EventArgs e) => this.InvalidateFont();

    private void UnRegisterEvents() {
        if (Parent is CollectionPadItem icpi) {
            icpi.StyleChanged -= Icpi_StyleChanged;
        }
    }

    #endregion

    #region IFragmentStoreable

    /// <summary>
    /// Schreibt den eigenen Block: Basis-Daten, Geometrie und Symbol-Eigenschaften.
    /// </summary>
    public override bool SerializeCore(Stream stream, int depth) {
        if (IsDisposed) { return true; }

        var allok = base.SerializeCore(stream, depth);
        allok &= FragmentRecord.Append(stream, depth, SymbolPadItemFragmentType.Contour, (int)Symbol);
        allok &= FragmentRecord.Append(stream, depth, SymbolPadItemFragmentType.BackColor, Hintergrundfarbe);
        allok &= FragmentRecord.Append(stream, depth, SymbolPadItemFragmentType.BorderColor, Randfarbe);
        allok &= FragmentRecord.Append(stream, depth, SymbolPadItemFragmentType.BorderWidth, Randdicke);
        allok &= FragmentRecord.Append(stream, depth, SymbolPadItemFragmentType.Style, (int)Style);
        return allok;
    }

    /// <summary>
    /// Verarbeitet die Symbol-Eigenschaften; übrige Sätze gehen an die Basis.
    /// </summary>
    public override bool DeserializeThis(Stream stream, FragmentRecord record) {
        switch ((SymbolPadItemFragmentType)record.LeafType) {
            case SymbolPadItemFragmentType.Contour:
                Symbol = (Contour)record.IntContent;
                return true;

            case SymbolPadItemFragmentType.BackColor:
                Hintergrundfarbe = record.ColorContent;
                return true;

            case SymbolPadItemFragmentType.BorderColor:
                Randfarbe = record.ColorContent;
                return true;

            case SymbolPadItemFragmentType.BorderWidth:
                Randdicke = record.FloatContent;
                return true;

            case SymbolPadItemFragmentType.Style:
                Style = (PadStyles)record.IntContent;
                return true;

            default:
                return base.DeserializeThis(stream, record);
        }
    }

    /// <summary>
    /// Übernimmt die Symbol-Eigenschaften aus der Quelle; die Property-Setter melden die Änderungen selbst.
    /// </summary>
    public override string Update(IFragmentStoreable source, string comment) {
        var f = base.Update(source, comment);
        if (f is { Length: > 0 }) { return f; }

        if (source is not SymbolPadItem src) { return "Quelltyp ungültig"; }

        Symbol = src.Symbol;
        Hintergrundfarbe = src.Hintergrundfarbe;
        Randfarbe = src.Randfarbe;
        Randdicke = src.Randdicke;
        Style = src.Style;
        return string.Empty;
    }

    #endregion
}
