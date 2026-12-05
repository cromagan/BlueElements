// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.Controls;
using BlueControls.Controls.ConnectedFormula;
using BlueControls.PadItems.FunktionsItems_Formular.Abstract;
using System.IO;
using System.Windows.Forms;

namespace BlueControls.PadItems.FunktionsItems_Formular;

/// <summary>
/// Ein Bereich, der ein weiteres Formular anzeigt.
/// Optional kann der Benutzer ihn ein- und ausklappen.
/// </summary>
public class RegionFormulaPadItem : ReciverPadItem, IItemToControl, IAutosizable {

    #region Constructors

    public RegionFormulaPadItem() : this(string.Empty, null) { }

    public RegionFormulaPadItem(string keyName, ConnectedFormula? cformula) : base(keyName, cformula) { }

    #endregion

    #region Properties

    public static string ClassId => "FI-RegionFormula";
    public override AllowedInputFilter AllowedInputFilter => AllowedInputFilter.None | AllowedInputFilter.More;

    /// <summary>
    /// Wenn gewählt, kann der Benutzer den Bereich ein- und ausklappen.
    /// </summary>
    [DefaultValue(false)]
    public bool Ausklappbar {
        get;
        set {
            if (IsDisposed) { return; }
            if (field == value) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, RegionFormulaPadItemFragmentType.Detachable, field, "Property intern geändert"));
        }
    }

    public bool AutoSizeableHeight => true;

    /// <summary>
    /// Das untergeordnete Formular, das in diesem Bereich angezeigt wird.
    /// </summary>
    public string Child {
        get;
        set {
            if (IsDisposed) { return; }
            if (field == value) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, RegionFormulaPadItemFragmentType.Child, field, "Property intern geändert"));
        }
    } = string.Empty;

    public override bool InputMustBeOneRow => true;
    public override bool MustBeInDrawingArea => true;

    /// <summary>
    /// Aussehen des Rahmens um den Bereich.
    /// </summary>
    [DefaultValue(GroupBoxStyle.Normal)]
    public GroupBoxStyle RahmenStil {
        get;
        set {
            if (IsDisposed) { return; }
            if (field == value) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, RegionFormulaPadItemFragmentType.BorderStyle, (int)field, "Property intern geändert"));
        }
    } = GroupBoxStyle.Normal;

    public override bool TableInputMustMatchOutputTable => false;
    protected override int SaveOrder => 1000;

    #endregion

    #region Methods

    public Control CreateControl(ConnectedFormulaView parent, string mode) {
        var icpi = GetChild(Child);

        var con = new ConnectedFormulaView(mode, icpi) {
            GroupBoxStyle = RahmenStil,
            Detachable = Ausklappbar
        };

        if (RahmenStil != GroupBoxStyle.Nothing) {
            con.Text = icpi?.BestCaption() ?? "?";
        }

        con.DoDefaultSettings(parent, this, mode);

        return con;
    }

    public override string ErrorReason() {
        if (string.IsNullOrEmpty(Child)) {
            return "Keine Formular gewählt.";
        }

        return base.ErrorReason();
    }

    public override List<GenericControl> GetProperties(int widthOfControl) {
        var cl = ParentFormula?.AllKnownChilds([]);

        List<GenericControl> result =
            [.. base.GetProperties(widthOfControl),
                new FlexiControl("Einstellungen:", widthOfControl, true),
                new FlexiControlForProperty<string>(() => Child, cl),

                new FlexiControlForProperty<GroupBoxStyle>(() => RahmenStil,ItemsOf(typeof(GroupBoxStyle)) ),
                new FlexiControlForProperty<bool>(() => Ausklappbar)
            ];

        return result;
    }

    public override List<string> ParseableItems() {
        if (IsDisposed) { return []; }
        List<string> result = [.. base.ParseableItems()];

        result.ParseableAdd("Child", Child);
        result.ParseableAdd("BorderStyle", RahmenStil);
        result.ParseableAdd("Detachable", Ausklappbar);
        return result;
    }

    public override bool ParseThis(string key, string value) {
        switch (key) {
            // Alte Dateien enthalten den Satz; die Eltern-Formel wird zur Laufzeit verdrahtet
            case "parent":
                return true;

            case "child":
                Child = value.FromNonCritical();
                return true;

            case "borderstyle":
                RahmenStil = (GroupBoxStyle)IntParse(value);
                return true;

            case "detachable":
                Ausklappbar = value.FromPlusMinus();
                return true;

            case "style":
                return true;
        }
        return base.ParseThis(key, value);
    }

    #region IFragmentStoreable

    /// <summary>
    /// Schreibt den eigenen Block: Basis-Daten, Kind-Formular, Rahmenstil und Ausklapp-Verhalten.
    /// </summary>
    public override bool SerializeCore(Stream stream, int depth) {
        if (IsDisposed) { return true; }

        var allok = base.SerializeCore(stream, depth);
        allok &= FragmentRecord.Append(stream, depth, RegionFormulaPadItemFragmentType.Child, Child);
        allok &= FragmentRecord.Append(stream, depth, RegionFormulaPadItemFragmentType.BorderStyle, (int)RahmenStil);
        allok &= FragmentRecord.Append(stream, depth, RegionFormulaPadItemFragmentType.Detachable, Ausklappbar);
        return allok;
    }

    /// <summary>
    /// Verarbeitet den eigenen Block; übrige Sätze gehen an die Basis.
    /// </summary>
    public override bool DeserializeThis(Stream stream, FragmentRecord record) {
        switch ((RegionFormulaPadItemFragmentType)record.LeafType) {
            case RegionFormulaPadItemFragmentType.Child:
                Child = record.StringContent;
                break;

            case RegionFormulaPadItemFragmentType.BorderStyle:
                RahmenStil = (GroupBoxStyle)record.IntContent;
                break;

            case RegionFormulaPadItemFragmentType.Detachable:
                Ausklappbar = record.BoolContent;
                break;

            default:
                return base.DeserializeThis(stream, record);
        }

        return true;
    }

    /// <summary>
    /// Übernimmt die Anzeige-Einstellungen aus der Quelle.
    /// </summary>
    public override string Update(IFragmentStoreable source, string comment) {
        var f = base.Update(source, comment);
        if (f is { Length: > 0 }) { return f; }

        if (source is not RegionFormulaPadItem src) { return "Quelltyp ungültig"; }

        Child = src.Child;
        RahmenStil = src.RahmenStil;
        Ausklappbar = src.Ausklappbar;

        return string.Empty;
    }

    #endregion

    public override string ReadableText() {
        const string txt = "Unterformular: ";

        return txt + TableInput?.Caption;
    }

    public override QuickImage SymbolForReadableText() => QuickImage.Get(ImageCode.Groupbox);

    protected override void DrawExplicit(Graphics gr, Rectangle visibleAreaControl, RectangleF positionControl, float zoom, float offsetX, float offsetY, bool forPrinting) {
        DrawColorScheme(gr, positionControl, zoom, null, false, false, false);

        base.DrawExplicit(gr, visibleAreaControl, positionControl, zoom, offsetX, offsetY, forPrinting);

        DrawArrorInput(gr, positionControl, zoom, forPrinting, InputColorId);
    }

    #endregion
}