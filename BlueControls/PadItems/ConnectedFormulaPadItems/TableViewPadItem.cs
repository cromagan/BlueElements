// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.Controls;
using BlueControls.PadItems.FunktionsItems_Formular.Abstract;
using System.IO;
using System.Windows.Forms;

namespace BlueControls.PadItems.FunktionsItems_Formular;

/// <summary>
/// Eine Tabelle, die der Benutzer ansehen, filtern und bearbeiten kann.
/// Empfangene Filter begrenzen die angezeigten Zeilen.
/// Wählt der Benutzer eine Zeile aus, wird diese an die folgenden Elemente weitergegeben.
/// </summary>
public class TableViewPadItem : ReciverSenderPadItem, IItemToControl, IAutosizable {

    #region Constructors

    public TableViewPadItem() : this(string.Empty, null, null) { }

    public TableViewPadItem(string keyName, Controls.ConnectedFormula.ConnectedFormula? cformula) : this(keyName, null, cformula) { }

    public TableViewPadItem(string keyName, Table? tb, Controls.ConnectedFormula.ConnectedFormula? cformula) : base(keyName, cformula, tb) { }

    #endregion

    #region Properties

    public static string ClassId => "FI-TableView";

    public override AllowedInputFilter AllowedInputFilter => AllowedInputFilter.None | AllowedInputFilter.More;

    public bool AutoSizeableHeight => true;

    /// <summary>
    /// Ein Skript, das beim Doppelklick auf eine Zelle ausgeführt wird, statt die Bearbeitung zu öffnen.
    /// </summary>
    [DefaultValue("")]
    public string Doppelklick_Skript {
        get;
        set {
            if (IsDisposed) { return; }
            if (field == value) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, TableViewPadItemFragmentType.DoubleclickScript, field, "Property intern geändert"));
        }
    } = string.Empty;

    public override bool InputMustBeOneRow => false;

    public override bool MustBeInDrawingArea => true;

    /// <summary>
    /// Aussehen des Rahmens um die Tabelle.
    /// </summary>
    [DefaultValue(GroupBoxStyle.Normal)]
    public GroupBoxStyle RahmenStil {
        get;
        set {
            if (IsDisposed) { return; }
            if (field == value) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, TableViewPadItemFragmentType.BorderStyle, (int)field, "Property intern geändert"));
        }
    } = GroupBoxStyle.Nothing;

    /// <summary>
    /// Die Spaltenanordnung, die beim Öffnen der Tabelle verwendet wird.
    /// </summary>
    [DefaultValue("")]
    public string Standard_Ansicht {
        get;
        set {
            if (IsDisposed) { return; }
            if (field == value) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, TableViewPadItemFragmentType.DefaultArrangement, field, "Property intern geändert"));
        }
    } = string.Empty;

    public override bool TableInputMustMatchOutputTable => true;

    protected override int SaveOrder => 1;

    #endregion

    #region Methods

    public static List<ListItem> AllAvailableColumArrangemengts(Table db) {
        var u2 = new List<ListItem>();
        foreach (var thisC in db.ColumnArrangements) {
            u2.Add(ItemOf(thisC as IReadableTextWithKey));
        }
        return u2;
    }

    public static List<ListItem> AllAvailableRowScripts(Table db) {
        var u = new List<ListItem>();
        u.Add(ItemOf("Keins", string.Empty));
        foreach (var thisS in db.EventScript) {
            if (thisS is { IsDisposed: false } && thisS.IsOk() && thisS.NeedRow) {
                u.Add(ItemOf(thisS));
            }
        }
        return u;
    }

    public Control CreateControl(ConnectedFormulaView parent, string mode) {
        var con = new TableViewWithFilters();
        con.Table = TableOutput;
        con.DoDefaultSettings(parent, this, mode);
        con.Arrangement = Standard_Ansicht;
        con.DoubleClickScript = Doppelklick_Skript;
        con.EditButton = string.Equals(UserGroup, Administrator, StringComparison.OrdinalIgnoreCase);
        con.GroupBoxStyle = RahmenStil;
        return con;
    }

    public override List<GenericControl> GetProperties(int widthOfControl) {
        List<GenericControl> result =
        [
            .. base.GetProperties(widthOfControl),
            new FlexiControl("Einstellungen:", widthOfControl, true),
            new FlexiControlForProperty<GroupBoxStyle>(() => RahmenStil,ItemsOf(typeof(GroupBoxStyle)) )
        ];

        if (TableOutput is { IsDisposed: false } tb) {
            result.Add(new FlexiControlForProperty<string>(() => Standard_Ansicht, AllAvailableColumArrangemengts(tb)));
            result.Add(new FlexiControlForProperty<string>(() => Doppelklick_Skript, AllAvailableRowScripts(tb)));
        }

        //if (TableOutput is { IsDisposed: false }) {
        //    var u = new List<ListItem>();
        //    u.AddRange(ItemsOf(typeof(Filterausgabe)));
        //    result.Add(new FlexiControlForProperty<Filterausgabe>(() => FilterOutputType, u));
        //}
        return result;
    }

    public override List<string> ParseableItems() {
        if (IsDisposed) { return []; }
        List<string> result = [.. base.ParseableItems()];
        result.ParseableAdd("DefaultArrangement", Standard_Ansicht);
        result.ParseableAdd("BorderStyle", RahmenStil);
        if (!string.IsNullOrEmpty(Doppelklick_Skript)) {
            result.ParseableAdd("DoubleClickScript", Doppelklick_Skript);
        }
        return result;
    }

    public override bool ParseThis(string key, string value) {
        switch (key) {
            case "id":
                return true;

            case "defaultarrangement":
                Standard_Ansicht = value.FromNonCritical();
                return true;

            case "borderstyle":
                RahmenStil = (GroupBoxStyle)IntParse(value);
                return true;

            case "doubleclickscript":
                Doppelklick_Skript = value.FromNonCritical();
                return true;
        }
        return base.ParseThis(key, value);
    }

    public override string ReadableText() {
        const string txt = "Bearbeitbare Tabelle: ";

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
    /// Schreibt die Tabellen-Einstellungen: Standard-Ansicht, Rahmen-Stil und Doppelklick-Skript.
    /// </summary>
    public override bool SerializeCore(Stream stream, int depth) {
        if (IsDisposed) { return true; }

        var allok = base.SerializeCore(stream, depth);
        allok &= FragmentRecord.Append(stream, depth, TableViewPadItemFragmentType.DefaultArrangement, Standard_Ansicht);
        allok &= FragmentRecord.Append(stream, depth, TableViewPadItemFragmentType.BorderStyle, (int)RahmenStil);
        allok &= FragmentRecord.Append(stream, depth, TableViewPadItemFragmentType.DoubleclickScript, Doppelklick_Skript);
        return allok;
    }

    /// <summary>
    /// Verarbeitet den eigenen Block; übrige Sätze gehen an die Basis.
    /// </summary>
    public override bool DeserializeThis(Stream stream, FragmentRecord record) {
        switch ((TableViewPadItemFragmentType)record.LeafType) {
            case TableViewPadItemFragmentType.DefaultArrangement:
                Standard_Ansicht = record.StringContent;
                return true;

            case TableViewPadItemFragmentType.BorderStyle:
                RahmenStil = (GroupBoxStyle)record.IntContent;
                return true;

            case TableViewPadItemFragmentType.DoubleclickScript:
                Doppelklick_Skript = record.StringContent;
                return true;

            default:
                return base.DeserializeThis(stream, record);
        }
    }

    /// <summary>
    /// Übernimmt die Tabellen-Einstellungen aus der Quelle.
    /// </summary>
    public override string Update(IFragmentStoreable source, string comment) {
        var f = base.Update(source, comment);
        if (f is { Length: > 0 }) { return f; }

        if (source is not TableViewPadItem src) { return "Quelltyp ungültig"; }

        Standard_Ansicht = src.Standard_Ansicht;
        RahmenStil = src.RahmenStil;
        Doppelklick_Skript = src.Doppelklick_Skript;
        return string.Empty;
    }

    #endregion

    #endregion
}
