// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.Controls;
using BlueControls.ControlStrategies;
using BlueControls.PadItems.FunktionsItems_Formular.Abstract;
using System.IO;
using System.Windows.Forms;

namespace BlueControls.PadItems.FunktionsItems_Formular;

/// <summary>
/// Ein Auswahlmenü, aus dem der Benutzer eine Zeile auswählen kann.
/// Welche Zeilen zur Wahl stehen, bestimmen die empfangenen Filter.
/// </summary>
public class DropDownSelectRowPadItem : ReciverSenderPadItem, IItemToControl, IAutosizable {

    #region Fields

    private string _controlStrategy = ComboBoxControlStrategy.ClassId;

    #endregion

    #region Constructors

    public DropDownSelectRowPadItem() : this(string.Empty, null, null) { }

    public DropDownSelectRowPadItem(string keyName, Controls.ConnectedFormula.ConnectedFormula? cformula) : this(keyName, null, cformula) { }

    public DropDownSelectRowPadItem(string keyName, Table? db, Controls.ConnectedFormula.ConnectedFormula? cformula) : base(keyName, cformula, db) { }

    #endregion

    #region Properties

    public static string ClassId => "FI-SelectRowWithDropDownMenu";

    public override AllowedInputFilter AllowedInputFilter => AllowedInputFilter.More;

    /// <summary>
    /// Wie die Auswahlzeilen angezeigt werden. Spaltennamen können in der Form ~Spaltenname~ eingefügt werden.
    /// </summary>
    public string Anzeige {
        get;
        set {
            if (IsDisposed) { return; }
            if (field == value) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, DropDownSelectRowPadItemFragmentType.ShowFormat, field, "Property intern geändert"));
        }
    } = string.Empty;

    public bool AutoSizeableHeight => false;

    /// <summary>
    /// Beschriftung, die neben bzw. über dem Auswahlfeld steht.
    /// </summary>
    public string Caption {
        get;
        set {
            if (IsDisposed) { return; }
            if (field == value) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, DropDownSelectRowPadItemFragmentType.Caption, field, "Property intern geändert"));
        }
    } = string.Empty;

    /// <summary>
    /// Position der Beschriftung: neben oder über dem Feld.
    /// </summary>
    public CaptionPosition CaptionPosition {
        get;
        set {
            if (IsDisposed) { return; }
            if (field == value) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, DropDownSelectRowPadItemFragmentType.CaptionPosition, (int)field, "Property intern geändert"));
        }
    } = CaptionPosition.Über_dem_Feld;

    public override bool InputMustBeOneRow => false;
    public override bool MustBeInDrawingArea => true;
    public override bool TableInputMustMatchOutputTable => true;
    protected override int SaveOrder => 1;

    #endregion

    #region Methods

    public Control CreateControl(ConnectedFormulaView parent, string mode) {
        var con = new FlexiControlForRowSelector(TableOutput, Caption, Anzeige) {
            ControlStrategy = _controlStrategy,
            CaptionPosition = CaptionPosition
        };

        con.DoDefaultSettings(parent, this, mode);

        return con;
    }

    public override List<GenericControl> GetProperties(int widthOfControl) {
        List<GenericControl> result =
        [
            .. base.GetProperties(widthOfControl),
            new FlexiControl("Einstellungen:", -1, true),
            new FlexiControlForProperty<string>(() => Caption),
            new FlexiControlForProperty<string>(() => Anzeige),
        ];

        result.Add(new FlexiControlForProperty<CaptionPosition>(() => CaptionPosition, ItemsOf(typeof(CaptionPosition))));

        return result;
    }

    public override List<string> ParseableItems() {
        if (IsDisposed) { return []; }
        List<string> result = [.. base.ParseableItems()];

        result.ParseableAdd("CaptionText", Caption);
        result.ParseableAdd("ShowFormat", Anzeige);
        result.ParseableAdd("EditType", _controlStrategy);
        result.ParseableAdd("Caption", CaptionPosition);
        //result.ParseableAdd("ID", ColorId);

        return result;
    }

    public override bool ParseThis(string key, string value) {
        switch (key) {
            case "id":
            case "style":
                return true;

            case "edittype":
                _controlStrategy = ControlStrategy.ClassIdFromLegacyControlStrategy(value) ?? ComboBoxControlStrategy.ClassId;

                return true;

            case "caption":
                CaptionPosition = (CaptionPosition)IntParse(value);
                return true;

            case "captiontext":
                Caption = value.FromNonCritical();
                return true;

            case "showformat":
                Anzeige = value.FromNonCritical();
                return true;
        }
        return base.ParseThis(key, value);
    }

    public override string ReadableText() {
        const string txt = "Zeilenauswahl: ";

        return txt + TableOutput?.Caption;
    }

    public override QuickImage SymbolForReadableText() => QuickImage.Get(ImageCode.Kreis, 16, Color.Transparent, Skin.IdColor(OutputColorId));

    protected override void DrawExplicit(Graphics gr, Rectangle visibleAreaControl, RectangleF positionControl, float zoom, float offsetX, float offsetY, bool forPrinting) {
        if (!forPrinting) {
            DrawArrowOutput(gr, positionControl, zoom, forPrinting, OutputColorId);
            DrawFakeControl(gr, positionControl, zoom, CaptionPosition, Caption);
            DrawColorScheme(gr, positionControl, zoom, null, true, true, true);
        } else {
            DrawFakeControl(gr, positionControl, zoom, CaptionPosition, Caption);
        }

        base.DrawExplicit(gr, visibleAreaControl, positionControl, zoom, offsetX, offsetY, forPrinting);
        DrawArrorInput(gr, positionControl, zoom, forPrinting, InputColorId);
    }

    #region IFragmentStoreable

    /// <summary>
    /// Schreibt die Auswahl-Einstellungen; die Strategie direkt aus dem Feld.
    /// </summary>
    public override bool SerializeCore(Stream stream, int depth) {
        if (IsDisposed) { return true; }

        var allok = base.SerializeCore(stream, depth);
        allok &= FragmentRecord.Append(stream, depth, DropDownSelectRowPadItemFragmentType.Caption, Caption);
        allok &= FragmentRecord.Append(stream, depth, DropDownSelectRowPadItemFragmentType.ShowFormat, Anzeige);
        allok &= FragmentRecord.Append(stream, depth, DropDownSelectRowPadItemFragmentType.Strategy, _controlStrategy);
        allok &= FragmentRecord.Append(stream, depth, DropDownSelectRowPadItemFragmentType.CaptionPosition, (int)CaptionPosition);
        return allok;
    }

    /// <summary>
    /// Verarbeitet den eigenen Block; übrige Sätze gehen an die Basis.
    /// </summary>
    public override bool DeserializeThis(Stream stream, FragmentRecord record) {
        switch ((DropDownSelectRowPadItemFragmentType)record.LeafType) {
            case DropDownSelectRowPadItemFragmentType.Caption:
                Caption = record.StringContent;
                return true;

            case DropDownSelectRowPadItemFragmentType.ShowFormat:
                Anzeige = record.StringContent;
                return true;

            case DropDownSelectRowPadItemFragmentType.Strategy:
                _controlStrategy = record.StringContent;
                return true;

            case DropDownSelectRowPadItemFragmentType.CaptionPosition:
                CaptionPosition = (CaptionPosition)record.IntContent;
                return true;

            default:
                return base.DeserializeThis(stream, record);
        }
    }

    /// <summary>
    /// Übernimmt die Auswahl-Einstellungen aus der Quelle.
    /// </summary>
    public override string Update(IFragmentStoreable source, string comment) {
        var f = base.Update(source, comment);
        if (f is { Length: > 0 }) { return f; }

        if (source is not DropDownSelectRowPadItem src) { return "Quelltyp ungültig"; }

        Caption = src.Caption;
        Anzeige = src.Anzeige;
        _controlStrategy = src._controlStrategy;
        CaptionPosition = src.CaptionPosition;
        return string.Empty;
    }

    #endregion

    #endregion
}
