// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.Controls;
using BlueControls.ControlStrategies;
using BlueControls.PadItems.Abstract;
using BlueScript.ScriptVariables;
using System.Globalization;
using System.IO;

namespace BlueControls.PadItems;

/// <summary>
/// Ein Text, der auf dem Formular angezeigt wird. Platzhalter wie ~Name~ werden beim Anzeigen mit Werten gefüllt.
/// </summary>
public class TextPadItem : SizeableRectanglePadItem, ICanHaveVariables, IStyleableOne, ISupportsTextScale {

    #region Fields

    /// <summary>
    /// Der Text mit den bereits eingesetzten Werten der Platzhalter.
    /// </summary>
    private string _textReplaced;

    /// <summary>
    /// Der fertig aufbereitete Text, wie er tatsächlich angezeigt wird — wird bei jeder Änderung neu erzeugt.
    /// </summary>
    private ExtText? _txt;

    /// <summary>
    /// Das Seiten-Design, für das _txt zuletzt aufgebaut wurde; weicht es ab, wird der Text neu aufgebaut.
    /// </summary>
    private string _txtOfSheetStyle = string.Empty;

    /// <summary>
    /// Die Schrift, die zuletzt für das aktuelle Seiten-Design gebaut wurde; weicht es ab, wird sie neu gebaut.
    /// </summary>
    private string _fontOfSheetStyle = string.Empty;

    #endregion

    #region Constructors

    public TextPadItem() : this(string.Empty, string.Empty) { }

    public TextPadItem(string keyName, string visibleText) : base(keyName) {
        // Suppress-Modus whrend der Konstruktion: Property-Setter (Text,
        // Ausrichtung) lsen keine Change-Events aus.
        // Siehe ParseableItem.ISupportInitialize.
        BeginInit();
        try {
            _textReplaced = visibleText;
            TextValue = visibleText;
            Ausrichtung = Alignment.Top_Left;
        } finally {
            EndInit();
        }
        InvalidateText();
    }

    #endregion

    #region Properties

    public static string ClassId => "TEXT";

    /// <summary>
    /// Ausrichtung des Textes: linksbündig, mittig oder rechtsbündig.
    /// </summary>
    public Alignment Ausrichtung {
        get;
        set {
            if (IsDisposed) { return; }
            if (field == value) { return; }
            field = value;
            InvalidateText();
            OnFragmentChanged(new FragmentChangedEventArgs(this, TextPadItemFragmentType.Alignment, (int)field, "Property intern geändert"));
        }
    } = Alignment.Top_Left;

    /// <summary>
    /// Schriftart nach (SheetStyle, Style); eine beim Zugriff ungültige Schrift wird neu gebaut.
    /// </summary>
    public BlueFont? Font {
        get {
            if (field is not { } font || _fontOfSheetStyle != SheetStyle) {
                font = Skin.GetBlueFont(SheetStyle, Style);
                _fontOfSheetStyle = SheetStyle;
                field = font;
            }
            return font;
        }
        set => field = value;
    }

    public string SheetStyle => ParentPage is IStyleable ist ? ist.SheetStyle : string.Empty;

    /// <summary>
    /// Aussehen des Rahmens hinter dem Text.
    /// </summary>
    public PadStyles Style {
        get;
        set {
            if (field == value) { return; }
            field = value;
            InvalidateText();
            OnFragmentChanged(new FragmentChangedEventArgs(this, TextPadItemFragmentType.Style, (int)field, "Property intern geändert"));
        }
    } = PadStyles.Standard;

    /// <summary>
    /// Die Größe des Textes. 1 = Standard.
    /// </summary>
    public float TextScale {
        get;
        set {
            value = Math.Clamp(value, 0.01f, 20);
            if (Math.Abs(value - field) < DefaultTolerance) { return; }
            field = value;
            InvalidateText();
            OnFragmentChanged(new FragmentChangedEventArgs(this, TextPadItemFragmentType.Scale, field, "Property intern geändert"));
        }
    } = 1f;

    /// <summary>
    /// Der anzuzeigende Text. Platzhalter in der Form ~Name~ werden beim Anzeigen ersetzt.
    /// </summary>
    public string TextValue {
        get;
        set {
            if (IsDisposed) { return; }
            if (value == field) { return; }
            field = value;
            _textReplaced = value;
            InvalidateText();
            //CalculateSlavePoints();
            OnFragmentChanged(new FragmentChangedEventArgs(this, TextPadItemFragmentType.Value, field, "Property intern geändert"));
        }
    } = string.Empty;

    protected override int SaveOrder => 999;

    #endregion

    #region Methods

    public override List<GenericControl> GetProperties(int widthOfControl) {
        List<ListItem> aursicht =
        [
            ItemOf("Linksbündig ausrichten", ((int)Alignment.Top_Left).ToString1(), ImageCode.Linksbündig),
            ItemOf("Zentrieren", ((int)Alignment.Top_HorizontalCenter).ToString1(), ImageCode.Zentrieren),
            ItemOf("Rechtsbündig ausrichten", ((int)Alignment.Top_Right).ToString1(), ImageCode.Rechtsbündig)
        ];

        var textFlex = new FlexiControlForProperty<string>(() => TextValue, 5);

        if (ParentPage is CollectionPadItem icpi) {
            var vars = icpi.GetExportVariables();
            var applicableVars = vars.ToList();

            textFlex.QuickInfo = icpi.GetExportVariablesInfo(textFlex.QuickInfo, applicableVars.Count);

            if (applicableVars.Count > 0) {
                textFlex.ControlStrategy = TextBoxSuggestionsControlStrategy.ClassId;
                textFlex.ListItems = [.. applicableVars.Select(v => ItemOf($"~{v.KeyName}~"))];

                if (textFlex.Strategy is TextBoxSuggestionsControlStrategy tbs) {
                    tbs.SuggestionPosition = SuggestionPosition.ContextMenuOnly;
                }
            }
        }

        List<GenericControl> result =
        [
            textFlex,
            new FlexiControlForProperty<Alignment>(() => Ausrichtung, aursicht),
            new FlexiControlForProperty<float>(() => TextScale),
            new FlexiControlForProperty<PadStyles>(() => Style, Skin.GetRahmenArt(SheetStyle, true))
        ];
        result.AddRange(base.GetProperties(widthOfControl));
        return result;
    }

    public override List<string> ParseableItems() {
        if (IsDisposed) { return []; }
        List<string> result = [.. base.ParseableItems()];
        result.ParseableAdd("ReadableText", TextValue.EscapeUnicode());
        result.ParseableAdd("Alignment", Ausrichtung);
        result.ParseableAdd("TextScale", TextScale);
        result.ParseableAdd("Style", Style);
        return result;
    }

    public override bool ParseFinished() {
        var t = base.ParseFinished();
        InvalidateText();
        return t;
    }

    public override bool ParseThis(string key, string value) {
        switch (key) {
            case "readabletext":
                TextValue = value.FromNonCritical().UnEscapeUnicode();
                return true;

            case "alignment":
                Ausrichtung = (Alignment)byte.Parse(value, CultureInfo.InvariantCulture);
                return true;

            case "style":
                Style = (PadStyles)IntParse(value);
                return true;

            case "additionalscale": // TODO: Alt, Wert war absolut (Standard 3,07)
                TextScale = FloatParse(value.FromNonCritical()) / ISupportsTextScale.LegacyScale;
                return true;

            case "textscale":
                TextScale = FloatParse(value.FromNonCritical());
                return true;
        }
        return base.ParseThis(key, value);
    }

    /// <summary>
    /// Baut den angezeigten Text bei geänderten Punkten neu auf.
    /// </summary>
    protected override void OnPointChanged(PointM point) {
        base.OnPointChanged(point);
        InvalidateText();
    }

    public override string ReadableText() => "Text";

    /// <summary>
    /// Setzt den aktuellen Wert der Variablen in den Text ein, sofern er dort vorkommt.
    /// </summary>
    /// <param name="variable"></param>
    /// <returns></returns>
    public bool ReplaceVariable(ScriptVariable variable) {
        if (IsDisposed) { return false; }
        var nt = variable.ReplaceInText(_textReplaced);

        if (nt == _textReplaced) { return false; }
        _textReplaced = nt;
        InvalidateText();
        return true;
    }

    public bool ResetVariables() {
        if (IsDisposed) { return false; }
        if (TextValue == _textReplaced) { return false; }
        _textReplaced = TextValue;
        InvalidateText();
        return true;
    }

    public override QuickImage SymbolForReadableText() => QuickImage.Get(ImageCode.Textfeld2, 16);

    //public override void CalculateSlavePoints() {
    //    base.CalculateSlavePoints();
    //    InvalidateText();
    //}
    protected override void DrawExplicit(Graphics gr, Rectangle visibleAreaControl, RectangleF positionControl, float zoom, float offsetX, float offsetY, bool forPrinting) {
        if (Style != PadStyles.Undefined) {
            gr.SetClip(positionControl);
            var trp = positionControl.PointOf(Alignment.Horizontal_Vertical_Center);
            gr.TranslateTransform(trp.X, trp.Y);
            gr.RotateTransform(-Drehwinkel);

            if (_txt is null || _txtOfSheetStyle != SheetStyle) { MakeNewETxt(); }

            if (_txt is not null && ParentPage is not null) {
                var offsetX2 = (int)(positionControl.Left - trp.X);
                var offsetY2 = (int)(positionControl.Top - trp.Y);

                _txt.AreaControl = Rectangle.Empty; // new Rectangle(drawingCoordinates.Left, drawingCoordinates.Top, drawingCoordinates.Width, drawingCoordinates.Height);
                if (!string.IsNullOrEmpty(_textReplaced) || !forPrinting) {
                    _txt.Draw(gr, zoom * TextScale * ISupportsTextScale.LegacyScale, offsetX2, offsetY2);
                }
            }
            gr.TranslateTransform(-trp.X, -trp.Y);
            gr.ResetTransform();
            gr.ResetClip();
        }
    }

    private void InvalidateText() {
        this.InvalidateFont();
        _txt = null;
    }

    private void MakeNewETxt() {
        _txt = null;
        if (Style != PadStyles.Undefined) {
            if (ParentPage is null) {
                Develop.DebugError("ParentPage is null, wurde das Objekt zu einer Collection hinzugefügt?");
                return;
            }

            _txt = new ExtText(SheetStyle, Style) {
                HtmlText = !string.IsNullOrEmpty(_textReplaced) ? _textReplaced : "{Text}",
                //// da die Font 1:1 berechnet wird, aber bei der Ausgabe evtl. skaliert,
                //// muss etxt vorgegaukelt werden, daß der Drawberehich xxx% größer ist
                //etxt.DrawingArea = new Rectangle((int)CanvasUsedArea().Left, (int)CanvasUsedArea().Top, (int)(CanvasUsedArea().Width / AdditionalScale / SheetStyleScale), -1);
                //etxt.LineBreakWidth = etxt.DrawingArea.Width;
                TextDimensions = new Size((int)(CanvasUsedArea.Width / (TextScale * ISupportsTextScale.LegacyScale)), -1),
                Ausrichtung = Ausrichtung
            };
            _txtOfSheetStyle = SheetStyle;
        }
    }

    #endregion

    #region IFragmentStoreable

    /// <summary>
    /// Schreibt den eigenen Block: Basis-Daten, Geometrie und Text-Eigenschaften.
    /// </summary>
    public override bool SerializeCore(Stream stream, int depth) {
        if (IsDisposed) { return true; }

        var allok = base.SerializeCore(stream, depth);
        allok &= FragmentRecord.Append(stream, depth, TextPadItemFragmentType.Value, TextValue);
        allok &= FragmentRecord.Append(stream, depth, TextPadItemFragmentType.Alignment, (int)Ausrichtung);
        allok &= FragmentRecord.Append(stream, depth, TextPadItemFragmentType.Scale, TextScale);
        allok &= FragmentRecord.Append(stream, depth, TextPadItemFragmentType.Style, (int)Style);
        return allok;
    }

    /// <summary>
    /// Verarbeitet die Text-Eigenschaften; übrige Sätze gehen an die Basis.
    /// </summary>
    public override bool DeserializeThis(Stream stream, FragmentRecord record) {
        switch ((TextPadItemFragmentType)record.LeafType) {
            case TextPadItemFragmentType.Value:
                TextValue = record.StringContent;
                return true;

            case TextPadItemFragmentType.Alignment:
                Ausrichtung = (Alignment)record.IntContent;
                return true;

            case TextPadItemFragmentType.Scale:
                TextScale = record.FloatContent;
                return true;

            case TextPadItemFragmentType.Style:
                Style = (PadStyles)record.IntContent;
                return true;

            default:
                return base.DeserializeThis(stream, record);
        }
    }

    /// <summary>
    /// Übernimmt die Text-Eigenschaften aus der Quelle; die Property-Setter melden die Änderungen selbst.
    /// </summary>
    public override string Update(IFragmentStoreable source, string comment) {
        var f = base.Update(source, comment);
        if (f is { Length: > 0 }) { return f; }

        if (source is not TextPadItem src) { return "Quelltyp ungültig"; }

        TextValue = src.TextValue;
        Ausrichtung = src.Ausrichtung;
        TextScale = src.TextScale;
        Style = src.Style;
        return string.Empty;
    }

    #endregion
}
