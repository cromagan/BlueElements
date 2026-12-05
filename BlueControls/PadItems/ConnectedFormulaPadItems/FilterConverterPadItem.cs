// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.Controls;
using BlueControls.Controls.ConnectedFormula;
using BlueControls.ControlStrategies;
using BlueControls.PadItems.FunktionsItems_Formular.Abstract;
using System.IO;
using System.Windows.Forms;

namespace BlueControls.PadItems.FunktionsItems_Formular;

/// <summary>
/// Filtert Zeilen nach einer Bedingung, deren Wert aus den Variablen der eingehenden Zeile berechnet werden kann.
/// Zur Kontrolle zeigt das Element an, mit welchem Wert gerade gefiltert wird.
/// </summary>
public class FilterConverterPadItem : ReciverSenderPadItem, IItemToControl, IAutosizable {

    #region Constructors

    public FilterConverterPadItem() : this(string.Empty, null, null) { }

    public FilterConverterPadItem(string keyName, ConnectedFormula? cformula) : this(keyName, null, cformula) { }

    public FilterConverterPadItem(string keyName, Table? db, ConnectedFormula? cformula) : base(keyName, cformula, db) { }

    #endregion

    #region Properties

    public static string ClassId => "FI-FilterConverterElement";
    public override AllowedInputFilter AllowedInputFilter => AllowedInputFilter.None | AllowedInputFilter.More;
    public bool AutoSizeableHeight => false;

    /// <summary>
    /// Hinweistext, der erscheint, wenn keine Filterbedingung erzeugt werden kann.
    /// </summary>
    [DefaultValue("")]
    public string Fehler_Text {
        get;
        set {
            if (IsDisposed) { return; }
            if (field == value) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, FilterConverterPadItemFragmentType.ErrorText, field, "Filter-Konvertierung fehlgeschlagen"));
        }
    } = string.Empty;

    //[DefaultValue("")]
    //public string Eingangs_Wert_Spalte {
    //    get => _eingangsWertSpalte;
    //    set {
    //        if (IsDisposed) { return; }
    //        if (value == _eingangsWertSpalte) { return; }
    //        _eingangsWertSpalte = value;
    //        this.DoChilds();
    //        OnPropertyChanged(string propertyname);
    //    }
    //}
    /// <summary>
    /// Die Art des Vergleichs.
    /// </summary>
    [DefaultValue(FilterTypeRowInputItem.Ist_schreibungsneutral)]
    public FilterTypeRowInputItem Filter {
        get;
        set {
            if (IsDisposed) { return; }
            if (field == value) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, FilterConverterPadItemFragmentType.Filter, (int)field, "Property intern geändert"));
        }
    } = FilterTypeRowInputItem.Ist_schreibungsneutral;

    /// <summary>
    /// Die Spalte, nach der gefiltert wird.
    /// </summary>
    [DefaultValue("")]
    public string Filter_Spalte {
        get;
        set {
            if (IsDisposed) { return; }
            if (field == value) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, FilterConverterPadItemFragmentType.Column, field, "Property intern geändert"));
        }
    } = string.Empty;

    /// <summary>
    /// Der Wert, mit dem verglichen wird. Platzhalter in der Form ~Name~ werden beim Anzeigen ersetzt.
    /// </summary>
    [DefaultValue("")]
    public string Filter_Wert {
        get;
        set {
            if (IsDisposed) { return; }
            if (field == value) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, FilterConverterPadItemFragmentType.Value, field, "Property intern geändert"));
        }
    } = string.Empty;

    /// <summary>
    /// Findet der erzeugte Ausgangsfilter bis zu 10 gleiche Zeilen, werden diese Dubletten
    /// automatisch zusammengeführt: Leere Zellen werden gefüllt, die älteste Zeile bleibt übrig.
    /// </summary>
    [DefaultValue(false)]
    public bool Doppelte_Reparieren {
        get;
        set {
            if (IsDisposed) { return; }
            if (field == value) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, FilterConverterPadItemFragmentType.RepairUniqueRows, field, "Property intern geändert"));
        }
    }

    public override bool InputMustBeOneRow => false;
    public override bool MustBeInDrawingArea => false;
    public override bool TableInputMustMatchOutputTable => false;
    //public FlexiFilterDefaultOutput Standard_bei_keiner_Eingabe {
    //    get => _standard_bei_keiner_Eingabe;
    //    set {
    //        if (IsDisposed) { return; }
    //        if (_standard_bei_keiner_Eingabe == value) { return; }
    //        _standard_bei_keiner_Eingabe = value;
    //        OnPropertyChanged(string propertyname);
    //    }
    //}

    protected override int SaveOrder => 1;

    #endregion

    #region Methods

    public Control CreateControl(ConnectedFormulaView parent, string mode) {
        var o = TableOutput?.Column[Filter_Spalte];
        var con = new InputRowOutputFilterControl(Filter_Wert, o, Filter, Doppelte_Reparieren) {
            ErrorText = Fehler_Text
        };
        con.DoDefaultSettings(parent, this, mode);

        return con;
    }

    public override string ErrorReason() {
        if (base.ErrorReason() is { Length: > 0 } f) { return f; }

        if (TableOutput?.Column[Filter_Spalte] is null) {
            return "Die Spalte, in der gefiltert werden soll, fehlt.";
        }

        return string.Empty;
    }

    public override List<GenericControl> GetProperties(int widthOfControl) {
        List<GenericControl> result =
        [
            .. base.GetProperties(widthOfControl),
            new FlexiControl("Einstellungen:", widthOfControl, true)
        ];

        //if (TableInput is Table dbin && !dbin.IsDisposed) {
        //    var u2 = new List<ListItem>();
        //    u2.AddRange(ItemsOf(typeof(FlexiFilterDefaultOutput)));
        //    l.Add(new FlexiControlForProperty<FlexiFilterDefaultOutput>(() => Standard_bei_keiner_Eingabe, u2));
        //}

        if (TableOutput is { IsDisposed: false } tb) {
            result.Add(new FlexiControlForProperty<string>(() => Filter_Spalte, ItemsOf(tb.Column)));
            result.Add(new FlexiControlForProperty<FilterTypeRowInputItem>(() => Filter, ItemsOf(typeof(FilterTypeRowInputItem))));

            var filterWertFlex = new FlexiControlForProperty<string>(() => Filter_Wert);
            filterWertFlex.ControlStrategy = TextBoxSuggestionsControlStrategy.ClassId;
            filterWertFlex.Height = 24;

            if (filterWertFlex.Strategy is TextBoxSuggestionsControlStrategy tbs) {
                tbs.SuggestionPosition = SuggestionPosition.ContextMenuOnly;
            }

            var inr = GetFilterFromGet();
            if (inr.Count > 0 && inr[0].TableOutput is { IsDisposed: false } inTable) {
                filterWertFlex.ListItems = [.. inTable.Column.Where(c => !c.IsDisposed).Select(c => ItemOf($"~{c.KeyName}~"))];
            }

            result.Add(filterWertFlex);
            result.Add(new FlexiControlForProperty<string>(() => Fehler_Text));
        }

        result.Add(new FlexiControlForProperty<bool>(() => Doppelte_Reparieren));

        return result;
    }

    public override List<string> ParseableItems() {
        if (IsDisposed) { return []; }
        List<string> result = [.. base.ParseableItems()];

        result.ParseableAdd("Value", Filter_Wert);
        //result.ParseableAdd("InputColumn", _eingangsWertSpalte);
        result.ParseableAdd("OutputColumn", Filter_Spalte);
        result.ParseableAdd("Filter", Filter);
        result.ParseableAdd("errortext", Fehler_Text);
        result.ParseableAdd("DoppelteReparieren", Doppelte_Reparieren);

        //if (TableInput is not Table dbin || dbin.IsDisposed) {
        //    _standard_bei_keiner_Eingabe = FlexiFilterDefaultOutput.Alles_Anzeigen;
        //}

        //result.ParseableAdd("DefaultEmptyFilter", _standard_bei_keiner_Eingabe);

        return result;
    }

    public override bool ParseThis(string key, string value) {
        switch (key) {
            case "id":
                //ColorId = IntParse(value);
                return true;

            case "errortext":
                Fehler_Text = value.FromNonCritical();
                return true;

            case "value":
                Filter_Wert = value.FromNonCritical();
                return true;

            case "inputcolumn":
                Filter_Wert = "~" + value.FromNonCritical() + "~";
                return true;

            case "outputcolumn":
                Filter_Spalte = value;
                return true;

            case "filter":
                Filter = (FilterTypeRowInputItem)IntParse(value);
                return true;

            case "doppeltereparieren":
                Doppelte_Reparieren = value.FromPlusMinus();
                return true;

            case "defaultemptyfilter":
                //_standard_bei_keiner_Eingabe = (FlexiFilterDefaultOutput)IntParse(value);
                return true;
        }
        return base.ParseThis(key, value);
    }

    public override string ReadableText() {
        const string txt = "Filter-Generator: ";

        return txt + TableOutput?.Caption;
    }

    public override QuickImage SymbolForReadableText() => QuickImage.Get(ImageCode.Kreis, 16, Color.Transparent, Skin.IdColor(OutputColorId));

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
    /// Schreibt die Filter-Bedingung des Elementes.
    /// </summary>
    public override bool SerializeCore(Stream stream, int depth) {
        if (IsDisposed) { return true; }

        var allok = base.SerializeCore(stream, depth);
        allok &= FragmentRecord.Append(stream, depth, FilterConverterPadItemFragmentType.Value, Filter_Wert);
        allok &= FragmentRecord.Append(stream, depth, FilterConverterPadItemFragmentType.Column, Filter_Spalte);
        allok &= FragmentRecord.Append(stream, depth, FilterConverterPadItemFragmentType.Filter, (int)Filter);
        allok &= FragmentRecord.Append(stream, depth, FilterConverterPadItemFragmentType.ErrorText, Fehler_Text);
        allok &= FragmentRecord.Append(stream, depth, FilterConverterPadItemFragmentType.RepairUniqueRows, Doppelte_Reparieren);
        return allok;
    }

    /// <summary>
    /// Verarbeitet den eigenen Block; übrige Sätze gehen an die Basis.
    /// </summary>
    public override bool DeserializeThis(Stream stream, FragmentRecord record) {
        switch ((FilterConverterPadItemFragmentType)record.LeafType) {
            case FilterConverterPadItemFragmentType.Value:
                Filter_Wert = record.StringContent;
                return true;

            case FilterConverterPadItemFragmentType.Column:
                Filter_Spalte = record.StringContent;
                return true;

            case FilterConverterPadItemFragmentType.Filter:
                Filter = (FilterTypeRowInputItem)record.IntContent;
                return true;

            case FilterConverterPadItemFragmentType.ErrorText:
                Fehler_Text = record.StringContent;
                return true;

            case FilterConverterPadItemFragmentType.RepairUniqueRows:
                Doppelte_Reparieren = record.BoolContent;
                return true;

            default:
                return base.DeserializeThis(stream, record);
        }
    }

    /// <summary>
    /// Übernimmt die Filter-Bedingung aus der Quelle.
    /// </summary>
    public override string Update(IFragmentStoreable source, string comment) {
        var f = base.Update(source, comment);
        if (f is { Length: > 0 }) { return f; }

        if (source is not FilterConverterPadItem src) { return "Quelltyp ungültig"; }

        Filter_Wert = src.Filter_Wert;
        Filter_Spalte = src.Filter_Spalte;
        Filter = src.Filter;
        Fehler_Text = src.Fehler_Text;
        Doppelte_Reparieren = src.Doppelte_Reparieren;
        return string.Empty;
    }

    #endregion

    #endregion
}
