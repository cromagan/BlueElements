// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.Controls;
using BlueControls.PadItems.FunktionsItems_Formular.Abstract;
using BlueScript.ScriptVariables;
using System.IO;
using System.Windows.Forms;

namespace BlueControls.PadItems.FunktionsItems_Formular;

/// <summary>
/// Ein Auswahlfeld, mit dem der Benutzer einen Filter selbst einstellt.
/// Empfangene Filter können die zur Auswahl stehenden Werte einschränken.
/// Die Auswahl wird an die folgenden Elemente weitergegeben.
/// </summary>
public class OutputFilterPadItem : ReciverSenderPadItem, IItemToControl, IAutosizable, IHasFieldVariable {

    #region Constructors

    public OutputFilterPadItem() : this(string.Empty, null, null) { }

    public OutputFilterPadItem(string keyName, Controls.ConnectedFormula.ConnectedFormula? cformula) : this(keyName, null, cformula) { }

    public OutputFilterPadItem(string keyName, Table? db, Controls.ConnectedFormula.ConnectedFormula? cformula) : base(keyName, cformula, db) { }

    #endregion

    #region Properties

    public static string ClassId => "FI-InputOutputElement";
    public override AllowedInputFilter AllowedInputFilter => AllowedInputFilter.None | AllowedInputFilter.More;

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
            OnFragmentChanged(new FragmentChangedEventArgs(this, OutputFilterPadItemFragmentType.AutoNext, field, "Property intern geändert"));
        }
    }

    public bool AutoSizeableHeight => false;

    /// <summary>
    /// Position der Beschriftung: neben oder über dem Feld.
    /// </summary>
    public CaptionPosition CaptionPosition {
        get;
        set {
            if (IsDisposed) { return; }
            if (field == value) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, OutputFilterPadItemFragmentType.Caption, (int)field, "Property intern geändert"));
        }
    } = CaptionPosition.Über_dem_Feld;

    public ColumnItem? Column {
        get {
            var c = TableOutput?.Column[ColumnKey];
            return c is not { IsDisposed: false } ? null : c;
        }
    }

    /// <summary>
    /// Die Spalte, ohne dass die Ausgangs-Tabelle nachgeladen wird; null, wenn sie
    /// (noch) nicht aufgelöst ist.
    /// </summary>
    public ColumnItem? Column_WhenLoaded {
        get {
            var c = TableOutput_WhenLoaded?.Column[ColumnKey];
            return c is { IsDisposed: false } ? c : null;
        }
    }

    /// <summary>
    /// Die Spalte, die dieser Filter einschränkt.
    /// </summary>
    public string ColumnKey {
        get;
        set {
            if (IsDisposed) { return; }
            if (field == value) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, OutputFilterPadItemFragmentType.Column, field, "Property intern geändert"));
            OnDoUpdateSideOptionMenu();
        }
    } = string.Empty;

    /// <summary>
    /// Wann das Textfeld zu einem Knopf einschnappt.
    /// </summary>
    public SnapFilterMode Einschnappen {
        get;
        set {
            if (IsDisposed) { return; }
            if (field == value) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, OutputFilterPadItemFragmentType.Snap, (int)field, "Property intern geändert"));
        }
    } = SnapFilterMode.Wenn_Vorhanden;

    public string FieldName {
        get {
            // Passiv: Ein Feld ohne geladene Ausgangs-Tabelle trägt keinen Namen,
            // damit Sammlungen (z. B. Timer-Skripte) keine Tabellen nachladen.
            if (Column_WhenLoaded is not { IsDisposed: false } c || c.Table is not { IsDisposed: false } tb) { return string.Empty; }
            return $"FIELD_{tb.KeyName}_{c.KeyName}";
        }
    }

    /// <summary>
    /// Wie ein eingegebener Text mit den Werten verglichen wird.
    /// </summary>
    public FlexiFilterDefaultFilter Filterart_bei_Texteingabe {
        get;
        set {
            if (IsDisposed) { return; }
            if (field == value) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, OutputFilterPadItemFragmentType.DefaultText, (int)field, "Property intern geändert"));
        }
    } = FlexiFilterDefaultFilter.Textteil;

    public override bool InputMustBeOneRow => false;
    public override bool MustBeInDrawingArea => true;

    /// <summary>
    /// Legt fest, was angezeigt wird, solange keine Eingabe gemacht wurde.
    /// </summary>
    public FlexiFilterDefaultOutput Standard_bei_keiner_Eingabe {
        get;
        set {
            if (IsDisposed) { return; }
            if (field == value) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, OutputFilterPadItemFragmentType.DefaultEmpty, (int)field, "Property intern geändert"));
        }
    } = FlexiFilterDefaultOutput.Alles_Anzeigen;

    public override bool TableInputMustMatchOutputTable => true;
    protected override int SaveOrder => 1;

    #endregion

    #region Methods

    public Control CreateControl(ConnectedFormulaView parent, string mode) {
        var con = new FlexiControlForFilter(Column, CaptionPosition, Standard_bei_keiner_Eingabe, Filterart_bei_Texteingabe, Einschnappen, true) {
            AutoNext = AutoNext,
            SavesSettings = true
        };

        con.DoDefaultSettings(parent, this, mode);

        return con;
    }

    public override string ErrorReason() {
        if (Column is not { IsDisposed: false }) {
            return "Spalte fehlt";
        }

        return base.ErrorReason();
    }

    /// <summary>
    /// Grund, warum die Spalte nicht auflösbar ist; leer bei Erfolg. Rein passiv,
    /// keine Ladezugriffe.
    /// </summary>
    public string ColumnFehler() {
        if (string.IsNullOrEmpty(ColumnKey)) { return "Keine Spalte gewählt."; }

        var tb = TableOutput_WhenLoaded;

        if (tb is null) {
            return string.IsNullOrEmpty(TableOutputName)
                ? "Keine Ausgangs-Tabelle angegeben."
                : $"Ausgangs-Tabelle '{TableOutputName}' ist nicht geladen.";
        }

        return tb.Column[ColumnKey] is { IsDisposed: false } ? string.Empty : $"Spalte '{ColumnKey}' fehlt in Tabelle '{tb.KeyName}'.";
    }

    public ScriptVariable? GetFieldVariable() {
        var fn = FieldName;
        if (!string.IsNullOrEmpty(fn) && Column_WhenLoaded is { IsDisposed: false } c) {
            return RowItem.CellToVariable(fn, c.ScriptType, c.MostUsedValue, false, "Feld im Formular");
        }
        return null;
    }

    public override List<GenericControl> GetProperties(int widthOfControl) {
        List<GenericControl> result =
        [
            .. base.GetProperties(widthOfControl),
            new FlexiControl("Einstellungen:", widthOfControl, true)
        ];

        if (TableOutput is { IsDisposed: false } tb) {
            result.Add(new FlexiControlForProperty<string>(() => ColumnKey, ItemsOf(tb.Column)));
        }

        result.Add(new FlexiControlForProperty<CaptionPosition>(() => CaptionPosition, ItemsOf(typeof(CaptionPosition))));
        result.Add(new FlexiControlForProperty<FlexiFilterDefaultOutput>(() => Standard_bei_keiner_Eingabe, ItemsOf(typeof(FlexiFilterDefaultOutput))));
        result.Add(new FlexiControlForProperty<FlexiFilterDefaultFilter>(() => Filterart_bei_Texteingabe, ItemsOf(typeof(FlexiFilterDefaultFilter))));
        result.Add(new FlexiControlForProperty<SnapFilterMode>(() => Einschnappen, ItemsOf(typeof(SnapFilterMode))));
        result.Add(new FlexiControlForProperty<bool>(() => AutoNext));

        return result;
    }

    public override List<string> ParseableItems() {
        if (IsDisposed) { return []; }
        List<string> result = [.. base.ParseableItems()];

        result.ParseableAdd("ColumnName", ColumnKey);
        //result.ParseableAdd("CaptionText", _überschrift);
        //result.ParseableAdd("ShowFormat", _anzeige);
        result.ParseableAdd("Caption", CaptionPosition);
        result.ParseableAdd("DefaultEmptyFilter", Standard_bei_keiner_Eingabe);
        result.ParseableAdd("DefaultTextFilter", Filterart_bei_Texteingabe);
        result.ParseableAdd("SnapFilter", Einschnappen);
        result.ParseableAdd("AutoNext", AutoNext);

        return result;
    }

    public override bool ParseThis(string key, string value) {
        switch (key) {
            case "id":
            case "style":
                return true;

            case "autonext":
                AutoNext = value.FromPlusMinus();
                return true;

            case "caption":
                CaptionPosition = (CaptionPosition)IntParse(value);
                return true;

            case "column":
            case "columnkey":
            case "columnname":
                ColumnKey = value;
                return true;

            case "defaultemptyfilter":
                Standard_bei_keiner_Eingabe = (FlexiFilterDefaultOutput)IntParse(value);
                return true;

            case "defaulttextfilter":
                Filterart_bei_Texteingabe = (FlexiFilterDefaultFilter)IntParse(value);
                return true;

            case "snapfilter":
                if (value is "+" or "-") {
                    // Legacy: Plus/Minus-Schreibweise
                    Einschnappen = value == "+" ? SnapFilterMode.Wenn_Vorhanden : SnapFilterMode.Niemals;
                } else {
                    Einschnappen = (SnapFilterMode)IntParse(value);
                }
                return true;

                //case "captiontext":
                //    _überschrift = value.FromNonCritical();
                //    return true;

                //case "showformat":
                //    _anzeige = value.FromNonCritical();
                //    return true;
        }
        return base.ParseThis(key, value);
    }

    public override string ReadableText() {
        const string txt = "Filter-Auswahl: ";

        return txt + TableOutput?.Caption;
    }

    public void SetValueFromVariable(ScriptVariable v) { }

    public override QuickImage SymbolForReadableText() => QuickImage.Get(ImageCode.Trichter, 16, Skin.IdColor(OutputColorId), Color.Transparent); //  QuickImage.Get(ImageCode.Trichter, 16);

    protected override void DrawExplicit(Graphics gr, Rectangle visibleAreaControl, RectangleF positionControl, float zoom, float offsetX, float offsetY, bool forPrinting) {
        if (!forPrinting) {
            DrawArrowOutput(gr, positionControl, zoom, forPrinting, OutputColorId);
            DrawColorScheme(gr, positionControl, zoom, InputColorId, true, true, false);
        }

        base.DrawExplicit(gr, visibleAreaControl, positionControl, zoom, offsetX, offsetY, forPrinting);
        DrawArrorInput(gr, positionControl, zoom, forPrinting, InputColorId);
    }

    #region IFragmentStoreable

    /// <summary>
    /// Schreibt die Filter-Einstellungen des Auswahlfeldes.
    /// </summary>
    public override bool SerializeCore(Stream stream, int depth) {
        if (IsDisposed) { return true; }

        var allok = base.SerializeCore(stream, depth);
        allok &= FragmentRecord.Append(stream, depth, OutputFilterPadItemFragmentType.Column, ColumnKey);
        allok &= FragmentRecord.Append(stream, depth, OutputFilterPadItemFragmentType.Caption, (int)CaptionPosition);
        allok &= FragmentRecord.Append(stream, depth, OutputFilterPadItemFragmentType.DefaultEmpty, (int)Standard_bei_keiner_Eingabe);
        allok &= FragmentRecord.Append(stream, depth, OutputFilterPadItemFragmentType.DefaultText, (int)Filterart_bei_Texteingabe);
        allok &= FragmentRecord.Append(stream, depth, OutputFilterPadItemFragmentType.Snap, (int)Einschnappen);
        allok &= FragmentRecord.Append(stream, depth, OutputFilterPadItemFragmentType.AutoNext, AutoNext);
        return allok;
    }

    /// <summary>
    /// Verarbeitet den eigenen Block; übrige Sätze gehen an die Basis.
    /// </summary>
    public override bool DeserializeThis(Stream stream, FragmentRecord record) {
        switch ((OutputFilterPadItemFragmentType)record.LeafType) {
            case OutputFilterPadItemFragmentType.Column:
                ColumnKey = record.StringContent;
                return true;

            case OutputFilterPadItemFragmentType.Caption:
                CaptionPosition = (CaptionPosition)record.IntContent;
                return true;

            case OutputFilterPadItemFragmentType.DefaultEmpty:
                Standard_bei_keiner_Eingabe = (FlexiFilterDefaultOutput)record.IntContent;
                return true;

            case OutputFilterPadItemFragmentType.DefaultText:
                Filterart_bei_Texteingabe = (FlexiFilterDefaultFilter)record.IntContent;
                return true;

            case OutputFilterPadItemFragmentType.Snap:
                Einschnappen = (SnapFilterMode)record.IntContent;
                return true;

            case OutputFilterPadItemFragmentType.AutoNext:
                AutoNext = record.BoolContent;
                return true;

            default:
                return base.DeserializeThis(stream, record);
        }
    }

    /// <summary>
    /// Übernimmt die Filter-Einstellungen aus der Quelle.
    /// </summary>
    public override string Update(IFragmentStoreable source, string comment) {
        var f = base.Update(source, comment);
        if (f is { Length: > 0 }) { return f; }

        if (source is not OutputFilterPadItem src) { return "Quelltyp ungültig"; }

        ColumnKey = src.ColumnKey;
        CaptionPosition = src.CaptionPosition;
        Standard_bei_keiner_Eingabe = src.Standard_bei_keiner_Eingabe;
        Filterart_bei_Texteingabe = src.Filterart_bei_Texteingabe;
        Einschnappen = src.Einschnappen;
        AutoNext = src.AutoNext;
        return string.Empty;
    }

    #endregion

    #endregion
}
