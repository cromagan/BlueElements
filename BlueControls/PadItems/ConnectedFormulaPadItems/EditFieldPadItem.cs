// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.Controls;
using BlueControls.ControlStrategies;
using BlueControls.PadItems.FunktionsItems_Formular.Abstract;
using System.IO;
using System.Windows.Forms;

namespace BlueControls.PadItems.FunktionsItems_Formular;

/// <summary>
/// Ein Eingabefeld, in dem der Benutzer den Wert einer Zelle bearbeiten kann.
/// </summary>
public class EditFieldPadItem : ReciverPadItem, IItemToControl, IAutosizable {

    #region Fields

    private ControlStrategies.ControlStrategy? _strategyOptions;

    #endregion

    #region Constructors

    public EditFieldPadItem() : this(string.Empty, null) { }

    public EditFieldPadItem(string keyName, Controls.ConnectedFormula.ConnectedFormula? cformula) : base(keyName, cformula) { }

    #endregion

    #region Properties

    public static string ClassId => "FI-EditField";

    public override AllowedInputFilter AllowedInputFilter => AllowedInputFilter.One;

    /// <summary>
    /// Wenn gewählt, springt der Cursor zum nächsten Eingabefeld, wenn am Ende des Textes die Nach-rechts-Taste gedrückt wird.
    /// </summary>
    [DefaultValue(false)]
    public bool AutoNext {
        get;
        set {
            if (IsDisposed) { return; }
            if (field == value) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, EditFieldPadItemFragmentType.AutoNext, field, "Property intern geändert"));
        }
    }

    public bool AutoSizeableHeight {
        get {
            if (ControlStrategies.ControlStrategy.Cached(ControlStrategy).IsSpecial) {
                return (int)CanvasUsedArea.Height > AutosizableExtension.MinHeigthCaption;
            }

            if (CaptionPosition is CaptionPosition.Links_neben_dem_Feld or CaptionPosition.ohne) {
                return (int)CanvasUsedArea.Height > AutosizableExtension.MinHeigthTextBox;
            }

            return (int)CanvasUsedArea.Height > AutosizableExtension.MinHeigthCapAndBox;
        }
    }

    /// <summary>
    /// Wenn gewählt, werden alle Felder einer Zeile an der längsten Beschriftung ausgerichtet.
    /// </summary>
    [DefaultValue(true)]
    public bool AutoX {
        get;
        set {
            if (IsDisposed) { return; }
            if (field == value) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, EditFieldPadItemFragmentType.AutoX, field, "Property intern geändert"));
        }
    } = true;

    /// <summary>
    /// Position der Beschriftung: neben oder über dem Feld.
    /// </summary>
    public CaptionPosition CaptionPosition {
        get;
        set {
            if (IsDisposed) { return; }
            if (field == value) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, EditFieldPadItemFragmentType.Caption, (int)field, "Property intern geändert"));
        }
    } = CaptionPosition.Über_dem_Feld;

    public ColumnItem? Column {
        get {
            var c = TableInput?.Column[ColumnKey];
            return c is not { IsDisposed: false } ? null : c;
        }
    }

    /// <summary>
    /// Die Spalte der Tabelle, die in diesem Feld bearbeitet wird.
    /// </summary>
    public string ColumnKey {
        get;
        set {
            if (IsDisposed) { return; }
            if (field == value) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, EditFieldPadItemFragmentType.Column, field, "Property intern geändert"));
            OnDoUpdateSideOptionMenu();
        }
    } = string.Empty;

    /// <summary>
    /// Die Art des Eingabefeldes.
    /// </summary>
    public string ControlStrategy {
        get;
        set {
            if (IsDisposed) { return; }
            if (field == value) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, EditFieldPadItemFragmentType.Strategy, field, "Property intern geändert"));
            OnDoUpdateSideOptionMenu();
        }
    } = TextBoxControlStrategy.ClassId;

    /// <summary>
    /// Weitere Einstellungen des Eingabefeldes.
    /// </summary>
    public JsonObject ControlStrategyParameter {
        get;
        set {
            if (IsDisposed) { return; }
            if (field.ToJsonString() == value.ToJsonString()) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, EditFieldPadItemFragmentType.StrategyParameter, field, "Property intern geändert"));
        }
    } = new();

    public override bool InputMustBeOneRow => true;
    public override bool MustBeInDrawingArea => true;
    public override bool TableInputMustMatchOutputTable => false;

    #endregion

    #region Methods

    /// <summary>
    /// Alle Eingabefeld-Arten, die zur gewählten Spalte passen — etwa Texteingabe oder Auswahlliste.
    /// </summary>
    public static List<ListItem> GetAllowedControlStrategys(bool textEditable, bool mayHaveDropdownItems) {
        var l = new List<ListItem>();

        foreach (var thisStrategy in ControlStrategies.ControlStrategy.AllStrategies.Instances) {
            if (thisStrategy.IsAllowed(textEditable, mayHaveDropdownItems)) {
                // Prototypen sind nie konfiguriert — deren Konfigurationsfehler gehören nicht in die Auswahlliste.
                l.Add(new ReadableListItem(thisStrategy, true, string.Empty) { ShowError = false });
            }
        }
        return l;
    }

    public Control CreateControl(ConnectedFormulaView parent, string mode) {
        //var ff = parent.SearchOrGenerate(rfw2);

        var con = new FlexiControlForCell {
            ColumnKey = ColumnKey,
            ControlStrategy = ControlStrategy,
            ControlStrategyParameter = ControlStrategyParameter,
            CaptionPosition = CaptionPosition,
            AutoNext = AutoNext
        };

        con.DoDefaultSettings(parent, this, mode);

        return con;
    }

    public override string ErrorReason() {
        if (base.ErrorReason() is { Length: > 0 } f) { return f; }

        if (Column is not { IsDisposed: false }) { return "Spaltenangabe fehlt"; }

        return string.Empty;
    }

    public override List<GenericControl> GetProperties(int widthOfControl) {
        List<GenericControl> result = [.. base.GetProperties(widthOfControl)];

        if (TableInput is not { IsDisposed: false } tb) { return result; }

        result.Add(new FlexiControl("Einstellungen:", widthOfControl, true));

        var lst = new List<ListItem>();
        lst.AddRange(ItemsOf(tb.Column));

        result.Add(new FlexiControlForProperty<string>(() => ColumnKey, lst));

        if (Column is not { IsDisposed: false } col) { return result; }

        result.Add(new FlexiControlForProperty<CaptionPosition>(() => CaptionPosition, ItemsOf(typeof(CaptionPosition))));
        result.Add(new FlexiControlForProperty<bool>(() => AutoX));
        result.Add(new FlexiControlForProperty<bool>(() => AutoNext));
        result.Add(new FlexiControlForProperty<string>(() => ControlStrategy, GetAllowedControlStrategys(col.EditableWithTextInput, col.MayHaveDropDown())));

        result.AddRange(GetOrCreateStrategyOptions().GetProperties(widthOfControl));

        return result;
    }

    public override List<string> ParseableItems() {
        if (IsDisposed) { return []; }
        List<string> result = [.. base.ParseableItems()];

        result.ParseableAdd("ColumnName", ColumnKey);
        result.ParseableAdd("EditType", ControlStrategy);
        result.ParseableAdd("EditTypeParameter", ControlStrategyParameter.ToJsonString());
        result.ParseableAdd("Caption", CaptionPosition);
        result.ParseableAdd("AutoDistance", AutoX);
        result.ParseableAdd("AutoNext", AutoNext);
        return result;
    }

    public override bool ParseThis(string key, string value) {
        switch (key) {
            case "column":
            case "columnkey":
            case "columnname":
                ColumnKey = value;
                return true;

            case "fieldid":
                return true;

            case "edittype":
                ControlStrategy = ControlStrategies.ControlStrategy.ClassIdFromLegacyControlStrategy(value);
                return true;

            case "edittypeparameter":
                // Der Wert ist beim Verschachteln einmal ToNonCritical-kodiert
                // (Json enthält { } ") und muss vor dem Parsen dekodiert werden.
                ControlStrategyParameter = value.FromNonCritical().ParseAsJsonObject();
                return true;

            case "caption":
                CaptionPosition = (CaptionPosition)IntParse(value);
                return true;

            case "autodistance":
                AutoX = value.FromPlusMinus();
                return true;

            case "autonext":
                AutoNext = value.FromPlusMinus();
                return true;

            case "nosave":
                return true;

            case "style":
                return true;
        }
        return base.ParseThis(key, value);
    }

    public override string ReadableText() {
        const string txt = "Zelle: ";

        return txt + Column?.Caption;
    }

    public override QuickImage SymbolForReadableText() => QuickImage.Get(ImageCode.Stift, 16);

    protected override void Dispose(bool disposing) {
        base.Dispose(disposing);

        if (disposing) { DisposeStrategyOptions(); }
    }

    protected override void DrawExplicit(Graphics gr, Rectangle visibleAreaControl, RectangleF positionControl, float zoom, float offsetX, float offsetY, bool forPrinting) {
        if (!forPrinting) {
            DrawColorScheme(gr, positionControl, zoom, InputColorId, true, true, false);
        }

        //if (Column is null || Column .IsDisposed) {
        //    Skin.Draw_FormatedText(gr, "Spalte fehlt", QuickImage.Get(ImageCode.Warnung, (int)(16 * zoom)), Alignment.Horizontal_Vertical_Center, positionControl.ToRect(), CaptionFnt.Scale(zoom), true);
        //} else {
        DrawFakeControl(gr, positionControl, zoom, CaptionPosition, Column?.ReadableText() + ":");
        //}

        if (!forPrinting) {
            DrawColorScheme(gr, positionControl, zoom, InputColorId, true, true, true);
        }

        base.DrawExplicit(gr, visibleAreaControl, positionControl, zoom, offsetX, offsetY, forPrinting);

        DrawArrorInput(gr, positionControl, zoom, forPrinting, InputColorId);
    }

    private void DisposeStrategyOptions() {
        if (_strategyOptions is not { IsDisposed: false } s) {
            _strategyOptions = null;
            return;
        }
        s.DoUpdateSideOptionMenu -= StrategyOptions_DoUpdateSideOptionMenu;
        s.Dispose();
        _strategyOptions = null;
    }

    /// <summary>
    /// Liefert die Einstellungen des aktuellen Eingabefeldes für das Seitenmenü.
    /// Änderungen werden sofort übernommen.
    /// </summary>
    private ControlStrategies.ControlStrategy GetOrCreateStrategyOptions() {
        if (_strategyOptions is { IsDisposed: false } s && s.KeyName == ControlStrategy) { return _strategyOptions; }

        DisposeStrategyOptions();

        _strategyOptions = ControlStrategies.ControlStrategy.CreateNew(ControlStrategy);
        _strategyOptions.ControlStrategyParameter = ControlStrategyParameter;
        _strategyOptions.DoUpdateSideOptionMenu += StrategyOptions_DoUpdateSideOptionMenu;
        return _strategyOptions;
    }

    private void StrategyOptions_DoUpdateSideOptionMenu(object? sender, System.EventArgs e) {
        if (_strategyOptions is not { IsDisposed: false } s) { return; }
        ControlStrategyParameter = s.ControlStrategyParameter.DeepClone().AsObject();
    }

    #region IFragmentStoreable

    /// <summary>
    /// Schreibt die Eingabefeld-Einstellungen; die Strategie-Parameter nur bei Inhalt.
    /// </summary>
    public override bool SerializeCore(Stream stream, int depth) {
        if (IsDisposed) { return true; }

        var allok = base.SerializeCore(stream, depth);
        allok &= FragmentRecord.Append(stream, depth, EditFieldPadItemFragmentType.Column, ColumnKey);
        allok &= FragmentRecord.Append(stream, depth, EditFieldPadItemFragmentType.Strategy, ControlStrategy);

        allok &= FragmentRecord.Append(stream, depth, EditFieldPadItemFragmentType.StrategyParameter, ControlStrategyParameter);


        allok &= FragmentRecord.Append(stream, depth, EditFieldPadItemFragmentType.Caption, (int)CaptionPosition);
        allok &= FragmentRecord.Append(stream, depth, EditFieldPadItemFragmentType.AutoX, AutoX);
        allok &= FragmentRecord.Append(stream, depth, EditFieldPadItemFragmentType.AutoNext, AutoNext);
        return allok;
    }

    /// <summary>
    /// Verarbeitet den eigenen Block; die Strategie-Options bauen sich beim nächsten
    /// Zugriff neu auf, übrige Sätze gehen an die Basis.
    /// </summary>
    public override bool DeserializeThis(Stream stream, FragmentRecord record) {
        switch ((EditFieldPadItemFragmentType)record.LeafType) {
            case EditFieldPadItemFragmentType.Column:
                ColumnKey = record.StringContent;
                return true;

            case EditFieldPadItemFragmentType.Strategy:
                ControlStrategy = record.StringContent;
                return true;

            case EditFieldPadItemFragmentType.StrategyParameter:
                if (record.JsonContent is JsonObject jo) { ControlStrategyParameter = jo; }
                return true;

            case EditFieldPadItemFragmentType.Caption:
                CaptionPosition = (CaptionPosition)record.IntContent;
                return true;

            case EditFieldPadItemFragmentType.AutoX:
                AutoX = record.BoolContent;
                return true;

            case EditFieldPadItemFragmentType.AutoNext:
                AutoNext = record.BoolContent;
                return true;

            default:
                return base.DeserializeThis(stream, record);
        }
    }

    /// <summary>
    /// Übernimmt die Eingabefeld-Einstellungen aus der Quelle.
    /// </summary>
    public override string Update(IFragmentStoreable source, string comment) {
        var f = base.Update(source, comment);
        if (f is { Length: > 0 }) { return f; }

        if (source is not EditFieldPadItem src) { return "Quelltyp ungültig"; }

        ColumnKey = src.ColumnKey;
        ControlStrategy = src.ControlStrategy;
        ControlStrategyParameter = src.ControlStrategyParameter.DeepClone().AsObject();
        CaptionPosition = src.CaptionPosition;
        AutoX = src.AutoX;
        AutoNext = src.AutoNext;
        return string.Empty;
    }

    #endregion

    #endregion
}