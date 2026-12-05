// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.Controls;
using BlueControls.ControlStrategies;
using BlueControls.PadItems.Abstract;
using BlueScript.ScriptVariables;
using static BlueBasics.ClassesStatic.IO;
using System.IO;

namespace BlueControls.PadItems;

/// <summary>
/// Ein Bild auf dem Formular. Das Bild kann auch zur Laufzeit aus Platzhaltern wie ~Bild~ eingesetzt werden.
/// </summary>
public sealed class BitmapPadItem : SizeableRectanglePadItem, ICanHaveVariables, IStyleableOne {

    #region Fields

    private Bitmap? _bitmap;

    /// <summary>
    /// Das Bild als Base64-Text für das Parseable-Format. Wird beim Parsen gelesen und
    /// erst beim Serialisieren neu erzeugt, damit Speichern und Laden ohne Veränderung gelingen.
    /// </summary>
    private string _rawImageBase64 = string.Empty;

    /// <summary>
    /// Bild, das per Platzhalter-Variable zur Laufzeit eingesetzt wurde; nur Laufzeit, bewusst nicht serialisiert.
    /// </summary>
    private Bitmap? _runtimeBitmap;

    #endregion

    #region Constructors

    public BitmapPadItem() : this(string.Empty, null, Size.Empty) { }

    public BitmapPadItem(string keyName, Bitmap? bmp, Size size) : base(keyName) {
        // Suppress-Modus whrend der Konstruktion: Property-Setter lsen keine
        // Change-Events aus. Siehe ParseableItem.ISupportInitialize.
        BeginInit();
        try {
            BitmapValue = bmp;
            SetCoordinates(new RectangleF(0, 0, size.Width, size.Height));
            Hintergrund_Weiß_Füllen = true;
            Bild_Modus = SizeModes.EmptySpace;
            Style = PadStyles.Undefined; // Kein Rahmen
        } finally {
            EndInit();
        }
    }

    #endregion

    #region Properties

    public static string ClassId => "IMAGE";

    /// <summary>
    /// Legt fest, wie das Bild in den Rahmen passt.
    /// </summary>
    public SizeModes Bild_Modus {
        get;
        set {
            if (field == value) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, BitmapPadItemFragmentType.Modus, (int)field, "Property intern geändert"));
        }
    } = SizeModes.EmptySpace;

    public Bitmap? BitmapValue {
        get {
            if (_bitmap is null && _rawImageBase64 is { Length: > 0 } raw) {
                _bitmap = Base64ToBitmap(raw);
            }
            return _bitmap;
        }
        set {
            if (_bitmap == value) { return; }
            _rawImageBase64 = string.Empty; // Wird erst beim Serialisieren aus dem aktuellen Bild erzeugt
            _bitmap = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, BitmapPadItemFragmentType.RawImage, value, "Property intern geändert"));
        }
    }

    /// <summary>
    /// Das anzuzeigende Bild: das per Variable eingesetzte Laufzeit-Bild, sonst das gespeicherte.
    /// </summary>
    private Bitmap? AnzeigeBitmap => _runtimeBitmap ?? BitmapValue;

    public BlueFont? Font { get; set; }

    /// <summary>
    /// Wenn gewählt, wird der Hintergrund hinter dem Bild mit Weiß gefüllt, z. B. bei durchsichtigen Bildern.
    /// </summary>
    public bool Hintergrund_Weiß_Füllen {
        get;
        set {
            if (field == value) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, BitmapPadItemFragmentType.WhiteBack, field, "Property intern geändert"));
        }
    }

    /// <summary>
    /// Wenn gewählt, wird das Bild punkgenau und ohne Glättung angezeigt.
    /// </summary>
    public bool PixelGenau {
        get;
        set {
            if (field == value) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, BitmapPadItemFragmentType.PixelPerfect, field, "Property intern geändert"));
        }
    }

    /// <summary>
    /// Platzhalter für ein Bild, das beim Anzeigen automatisch eingesetzt wird. Beispiel: ~Bild~
    /// </summary>
    public string Platzhalter_Für_Layout {
        get;
        set {
            if (field == value) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, BitmapPadItemFragmentType.Placeholder, field, "Property intern geändert"));
        }
    } = string.Empty;

    public string SheetStyle => Parent is IStyleable ist ? ist.SheetStyle : string.Empty;

    /// <summary>
    /// Aussehen des Rahmens um das Bild.
    /// </summary>
    public PadStyles Style {
        get;
        set {
            if (field == value) { return; }
            field = value;
            this.InvalidateFont();
            OnFragmentChanged(new FragmentChangedEventArgs(this, BitmapPadItemFragmentType.Style, (int)field, "Property intern geändert"));
        }
    }

    protected override int SaveOrder => 999;

    #endregion

    #region Methods

    public void Bildschirmbereich_wählen() {
        if (BitmapValue is not null) {
            if (MessageBox.Show("Vorhandenes Bild überschreiben?", ImageCode.Warnung, "Ja", "Nein") != 0) { return; }
        }
        BitmapValue = ScreenShot.GrabArea(null).Area;
    }

    public void Datei_laden() {
        if (BitmapValue is not null) {
            if (MessageBox.Show("Vorhandenes Bild überschreiben?", ImageCode.Warnung, "Ja", "Nein") != 0) { return; }
        }
        var e = new System.Windows.Forms.OpenFileDialog() {
            CheckFileExists = true,
            Multiselect = false,
            Title = "Bild wählen:",
            Filter = "PNG Portable Network Graphics|*.png|JPG Jpeg Interchange|*.jpg|Bmp Windows Bitmap|*.bmp"
        };
        e.ShowDialog();

        if (!FileExists(e.FileName)) { return; }
        BitmapValue = (Bitmap?)Image_FromFile(e.FileName);
    }

    public override List<GenericControl> GetProperties(int widthOfControl) {
        List<ListItem> comms =
        [
            ItemOf(SizeModes.BildAbschneiden),
            ItemOf(SizeModes.Verzerren),
            ItemOf(SizeModes.EmptySpace)
        ];

        var platzhalterFlex = new FlexiControlForProperty<string>(() => Platzhalter_Für_Layout, 2);

        if (Parent is CollectionPadItem icpi) {
            var vars = icpi.GetExportVariables();
            var bitmapVars = vars.Where(v => v is BitmapScriptVariable or StringScriptVariable).ToList();

            platzhalterFlex.QuickInfo = icpi.GetExportVariablesInfo(platzhalterFlex.QuickInfo, bitmapVars.Count);

            if (bitmapVars.Count > 0) {
                platzhalterFlex.ControlStrategy = TextBoxSuggestionsControlStrategy.ClassId;
                platzhalterFlex.ListItems = [.. bitmapVars.Select(v => ItemOf($"~{v.KeyName}~"))];

                if (platzhalterFlex.Strategy is TextBoxSuggestionsControlStrategy tbs) {
                    tbs.SuggestionPosition = SuggestionPosition.ContextMenuOnly;
                }
            }
        }

        List<GenericControl> result =
        [
            new FlexiControlForDelegate(Bildschirmbereich_wählen, "Bildschirmbereich wählen", ImageCode.Bild),

            new FlexiControlForDelegate(Datei_laden, "Bild laden", ImageCode.Ordner),

            new FlexiControl(),

            platzhalterFlex,

            new FlexiControl(),
            new FlexiControlForProperty<SizeModes>(() => Bild_Modus, comms),
            new FlexiControl(),
            new FlexiControlForProperty<PadStyles>(() => Style, Skin.GetRahmenArt(SheetStyle, true)),
            new FlexiControlForProperty<bool>(() => Hintergrund_Weiß_Füllen),
            new FlexiControlForProperty<bool>(() => PixelGenau),
            new FlexiControl(),
            ..base.GetProperties(widthOfControl)
        ];

        return result;
    }

    /// <summary>
    /// Liefert das Bild als Base64-Text und erzeugt diesen bei Bedarf aus dem aktuellen Bild.
    /// </summary>
    private string RawImageBase64() {
        if (_rawImageBase64 is { Length: > 0 }) { return _rawImageBase64; }
        if (BitmapValue is not { } bmp) { return string.Empty; }
        _rawImageBase64 = BitmapToBase64(bmp, ImageFormat.Png);
        return _rawImageBase64;
    }

    public override List<string> ParseableItems() {
        if (IsDisposed) { return []; }
        List<string> result = [.. base.ParseableItems()];

        result.ParseableAdd("Modus", Bild_Modus);
        result.ParseableAdd("Placeholder", Platzhalter_Für_Layout);

        // Nur Nicht-Standardwerte schreiben, damit das Legacy-Format unverändert bleibt.
        if (PixelGenau) { result.ParseableAdd("PixelPerfect", PixelGenau); }

        result.ParseableAdd("WhiteBack", Hintergrund_Weiß_Füllen);

        // Base64 ohne Quoting/Ersetzungen schreiben (wie das Legacy-Format):
        // Innerhalb des kodierten Item-Blob reicht die eine Ebene des Blobs.
        var raw = RawImageBase64();

        if (raw is { Length: > 0 }) { result.Add("Image=" + raw); }

        result.ParseableAdd("Style", Style);

        return result;
    }

    public override bool ParseThis(string key, string value) {
        switch (key) {
            case "modus":
                Bild_Modus = (SizeModes)IntParse(value);
                return true;

            case "whiteback":
                Hintergrund_Weiß_Füllen = value.FromPlusMinus();
                return true;

            case "pixelperfect":
                PixelGenau = value.FromPlusMinus();
                return true;

            case "padding":
                //_padding = IntParse(value);
                return true;

            case "image":
                _rawImageBase64 = value.FromNonCritical();
                _bitmap = null;
                return true;

            case "placeholder":
                Platzhalter_Für_Layout = value.FromNonCritical();
                return true;

            case "style":
                Style = (PadStyles)IntParse(value);
                return true;
        }
        return base.ParseThis(key, value);
    }

    public override string ReadableText() => "Bild";

    /// <summary>
    /// Setzt das Bild der Variable in den Laufzeit-Slot ein, ohne das Dokument als geändert zu markieren.
    /// </summary>
    public bool ReplaceVariable(ScriptVariable variable) {
        if (IsDisposed) { return false; }
        if (string.IsNullOrEmpty(Platzhalter_Für_Layout)) { return false; }
        if (!("~" + variable.KeyName + "~").Equals(Platzhalter_Für_Layout, StringComparison.OrdinalIgnoreCase)) { return false; }

        switch (variable) {
            case BitmapScriptVariable vbmp:
                if (vbmp.ValueBitmap is { } bmp1) {
                    _runtimeBitmap = bmp1;
                    return true;
                }
                return false;

            case StringScriptVariable filn:
                if (FileExists(filn.ValueString) && Image_FromFile(filn.ValueString) is Bitmap bmp2) {
                    _runtimeBitmap = bmp2;
                    return true;
                }
                return false;

            default:
                return false;
        }
    }

    /// <summary>
    /// Räumt den Laufzeit-Slot auf; das gespeicherte Bild bleibt unverändert.
    /// </summary>
    public bool ResetVariables() {
        if (IsDisposed) { return false; }
        if (!string.IsNullOrEmpty(Platzhalter_Für_Layout) && _runtimeBitmap is not null) {
            _runtimeBitmap = null;
            return true;
        }
        return false;
    }

    public override QuickImage SymbolForReadableText() => QuickImage.Get(ImageCode.Bild, 16);

    protected override void Dispose(bool disposing) {
        base.Dispose(disposing);
        UnRegisterEvents();
        if (!IsDisposed) {
            if (disposing) {
                // TODO: Verwalteten Zustand (verwaltete Objekte) bereinigen
            }

            // TODO: Nicht verwaltete Ressourcen (nicht verwaltete Objekte) freigeben und Finalizer überschreiben
            // TODO: Große Felder auf NULL setzen
            _rawImageBase64 = string.Empty;
            _bitmap?.Dispose();
            _bitmap = null;

            //IsDisposed = true;
        }
    }

    protected override void DrawExplicit(Graphics gr, Rectangle visibleAreaControl, RectangleF positionControl, float zoom, float offsetX, float offsetY, bool forPrinting) {
        //positionControl.Inflate(-_padding, -_padding);
        //RectangleF r1 = new(positionControl.Left , positionControl.Top , positionControl.Width , positionControl.Height );
        var r2 = new RectangleF();
        var r3 = new RectangleF();
        var tmpPixelPerfekt = PixelGenau;
        var bmp = AnzeigeBitmap;

        if (bmp is not null) {
            r3 = new RectangleF(0, 0, bmp.Width, bmp.Height);
            switch (Bild_Modus) {
                case SizeModes.Verzerren: {
                        r2 = positionControl;
                        tmpPixelPerfekt = tmpPixelPerfekt && r2.Width > r3.Width;
                        break;
                    }

                case SizeModes.BildAbschneiden: {
                        var scale2 = Math.Max(positionControl.Width / bmp.Width, positionControl.Height / bmp.Height);
                        var tmpw = positionControl.Width / scale2;
                        var tmph = positionControl.Height / scale2;
                        r3 = new RectangleF((bmp.Width - tmpw) / 2, (bmp.Height - tmph) / 2, tmpw, tmph);
                        r2 = positionControl;
                        tmpPixelPerfekt = tmpPixelPerfekt && scale2 > 1f;
                        break;
                    }
                default: // Is = enSizeModes.WeißerRand
                {
                        var scale2 = Math.Min(positionControl.Width / bmp.Width, positionControl.Height / bmp.Height);
                        r2 = new RectangleF((positionControl.Width - bmp.Width.CanvasToControl(scale2)) / 2 + positionControl.Left, (positionControl.Height - bmp.Height.CanvasToControl(scale2)) / 2 + positionControl.Top, bmp.Width.CanvasToControl(scale2), bmp.Height.CanvasToControl(scale2));
                        tmpPixelPerfekt = tmpPixelPerfekt && scale2 > 1f;
                        break;
                    }
            }
        }
        var trp = positionControl.PointOf(Alignment.Horizontal_Vertical_Center);
        gr.TranslateTransform(trp.X, trp.Y);
        gr.RotateTransform(-Drehwinkel);
        var r1 = positionControl with { X = positionControl.Left - trp.X, Y = positionControl.Top - trp.Y };
        r2 = r2 with { X = r2.Left - trp.X, Y = r2.Top - trp.Y };
        if (Hintergrund_Weiß_Füllen) {
            gr.FillRectangle(Brushes.White, r1);
        }
        try {
            if (bmp is not null) {
                if (tmpPixelPerfekt) {
                    gr.InterpolationMode = InterpolationMode.NearestNeighbor;
                    gr.PixelOffsetMode = PixelOffsetMode.Half;
                } else if (forPrinting) {
                    gr.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    gr.PixelOffsetMode = PixelOffsetMode.HighQuality;
                } else {
                    gr.InterpolationMode = InterpolationMode.Low;
                    gr.PixelOffsetMode = PixelOffsetMode.HighSpeed;
                }
                gr.DrawImage(bmp, r2, r3, GraphicsUnit.Pixel);
            }
        } catch {
            CollectGarbage();
        }
        if (Style != PadStyles.Undefined) {
            gr.DrawRectangle(this.GetFont().Pen(zoom), r1);
        }

        gr.TranslateTransform(-trp.X, -trp.Y);
        gr.ResetTransform();
        if (!forPrinting) {
            if (!string.IsNullOrEmpty(Platzhalter_Für_Layout)) {
                BlueFont.Get("Arial", 8, false, false, false, false, Color.Black, Color.Transparent, Color.Transparent).DrawString(gr, Platzhalter_Für_Layout, positionControl.Left, positionControl.Top);
            }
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
    /// Schreibt den eigenen Block: Basis-Daten, Geometrie und Bild-Eigenschaften.
    /// </summary>
    public override bool SerializeCore(Stream stream, int depth) {
        if (IsDisposed) { return true; }

        var allok = base.SerializeCore(stream, depth);
        allok &= FragmentRecord.Append(stream, depth, BitmapPadItemFragmentType.Modus, (int)Bild_Modus);
        allok &= FragmentRecord.Append(stream, depth, BitmapPadItemFragmentType.Placeholder, Platzhalter_Für_Layout);
        allok &= FragmentRecord.Append(stream, depth, BitmapPadItemFragmentType.PixelPerfect, PixelGenau);
        allok &= FragmentRecord.Append(stream, depth, BitmapPadItemFragmentType.WhiteBack, Hintergrund_Weiß_Füllen);

        allok &= FragmentRecord.Append(stream, depth, BitmapPadItemFragmentType.RawImage, BitmapValue);

        allok &= FragmentRecord.Append(stream, depth, BitmapPadItemFragmentType.Style, (int)Style);
        return allok;
    }

    /// <summary>
    /// Verarbeitet die Bild-Eigenschaften; übrige Sätze gehen an die Basis.
    /// </summary>
    public override bool DeserializeThis(Stream stream, FragmentRecord record) {
        switch ((BitmapPadItemFragmentType)record.LeafType) {
            case BitmapPadItemFragmentType.Modus:
                Bild_Modus = (SizeModes)record.IntContent;
                return true;

            case BitmapPadItemFragmentType.Placeholder:
                Platzhalter_Für_Layout = record.StringContent;
                return true;

            case BitmapPadItemFragmentType.PixelPerfect:
                PixelGenau = record.BoolContent;
                return true;

            case BitmapPadItemFragmentType.WhiteBack:
                Hintergrund_Weiß_Füllen = record.BoolContent;
                return true;

            case BitmapPadItemFragmentType.RawImage:
                _bitmap = record.BitmapContent;
                return true;

            case BitmapPadItemFragmentType.Style:
                Style = (PadStyles)record.IntContent;
                return true;

            default:
                return base.DeserializeThis(stream, record);
        }
    }

    /// <summary>
    /// Übernimmt die Bild-Eigenschaften samt Bild aus der Quelle; die Property-Setter melden die Änderungen selbst.
    /// </summary>
    public override string Update(IFragmentStoreable source, string comment) {
        var f = base.Update(source, comment);
        if (f is { Length: > 0 }) { return f; }

        if (source is not BitmapPadItem src) { return "Quelltyp ungültig"; }

        Bild_Modus = src.Bild_Modus;
        Platzhalter_Für_Layout = src.Platzhalter_Für_Layout;
        PixelGenau = src.PixelGenau;
        Hintergrund_Weiß_Füllen = src.Hintergrund_Weiß_Füllen;
        BitmapValue = src.BitmapValue;
        Style = src.Style;
        return string.Empty;
    }

    #endregion
}
