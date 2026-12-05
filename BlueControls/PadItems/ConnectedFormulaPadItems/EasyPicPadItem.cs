// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.Controls;
using BlueControls.PadItems.FunktionsItems_Formular.Abstract;
using System.IO;
using System.Windows.Forms;

namespace BlueControls.PadItems.FunktionsItems_Formular;

/// <summary>
/// Ein Bild, das der Benutzer bei Bedarf selbst austauschen kann.
/// </summary>
public class EasyPicPadItem : ReciverPadItem, IItemToControl, IAutosizable {

    #region Constructors

    public EasyPicPadItem() : this(string.Empty, null) { }

    public EasyPicPadItem(string keyName, Controls.ConnectedFormula.ConnectedFormula? cformula) : base(keyName, cformula) { }

    #endregion

    #region Properties

    public static string ClassId => "FI-EasyPic";

    public override AllowedInputFilter AllowedInputFilter => AllowedInputFilter.One;
    public bool AutoSizeableHeight => true;

    /// <summary>
    /// Wenn gewählt, kann der Benutzer das Bild später ändern.
    /// </summary>
    public bool Bearbeitbar {
        get;

        set {
            if (IsDisposed) { return; }
            if (value == field) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, EasyPicPadItemFragmentType.Editable, field, "Property intern geändert"));
        }
    }

    /// <summary>
    /// Das anzuzeigende Bild. Platzhalter in der Form ~Name~ werden beim Anzeigen ersetzt.
    /// </summary>
    public string Bild_Dateiname {
        get;

        set {
            if (IsDisposed) { return; }
            if (value == field) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, EasyPicPadItemFragmentType.ImageName, field, "Property intern geändert"));
        }
    } = string.Empty;

    public override bool InputMustBeOneRow => true;
    public override bool MustBeInDrawingArea => true;
    public override bool TableInputMustMatchOutputTable => false;
    protected override int SaveOrder => 4;

    #endregion

    #region Methods

    public Control CreateControl(ConnectedFormulaView parent, string mode) {
        var con = new EasyPic {
            OriginalText = Bild_Dateiname,
            Editable = Bearbeitbar
        };

        con.DoDefaultSettings(parent, this, mode);
        return con;
    }

    public override List<GenericControl> GetProperties(int widthOfControl) {
        List<GenericControl> result =
        [
            .. base.GetProperties(widthOfControl),
            new FlexiControl("Einstellungen:", widthOfControl, true),
            new FlexiControlForProperty<string>(() => Bild_Dateiname),
            new FlexiControlForProperty<bool>(() => Bearbeitbar),

        ];
        return result;
    }

    public override List<string> ParseableItems() {
        if (IsDisposed) { return []; }
        List<string> result = [.. base.ParseableItems()];

        result.ParseableAdd("ImageName", Bild_Dateiname);
        result.ParseableAdd("Editable", Bearbeitbar);
        return result;
    }

    public override bool ParseThis(string key, string value) {
        switch (key) {
            case "imagename":
                Bild_Dateiname = value.FromNonCritical();
                return true;

            case "editable":
                Bearbeitbar = value.FromPlusMinus();
                return true;
        }

        return base.ParseThis(key, value);
    }

    #region IFragmentStoreable

    /// <summary>
    /// Schreibt den eigenen Block: Basis-Daten und die Bild-Einstellungen.
    /// </summary>
    public override bool SerializeCore(Stream stream, int depth) {
        if (IsDisposed) { return true; }

        var allok = base.SerializeCore(stream, depth);
        allok &= FragmentRecord.Append(stream, depth, EasyPicPadItemFragmentType.ImageName, Bild_Dateiname);
        allok &= FragmentRecord.Append(stream, depth, EasyPicPadItemFragmentType.Editable, Bearbeitbar);
        return allok;
    }

    /// <summary>
    /// Verarbeitet die Bild-Sätze; übrige Sätze gehen an die Basis.
    /// </summary>
    public override bool DeserializeThis(Stream stream, FragmentRecord record) {
        switch ((EasyPicPadItemFragmentType)record.LeafType) {
            case EasyPicPadItemFragmentType.ImageName:
                Bild_Dateiname = record.StringContent;
                return true;

            case EasyPicPadItemFragmentType.Editable:
                Bearbeitbar = record.BoolContent;
                return true;

            default:
                return base.DeserializeThis(stream, record);
        }
    }

    /// <summary>
    /// Übernimmt die Bild-Einstellungen aus der Quelle.
    /// </summary>
    public override string Update(IFragmentStoreable source, string comment) {
        var f = base.Update(source, comment);
        if (f is { Length: > 0 }) { return f; }

        if (source is not EasyPicPadItem ep) { return "Quelltyp ungültig"; }

        Bild_Dateiname = ep.Bild_Dateiname;
        Bearbeitbar = ep.Bearbeitbar;
        return string.Empty;
    }

    #endregion

    public override string ReadableText() {
        const string txt = "Bild-Editor: ";

        return txt + TableInput?.Caption;
    }

    public override QuickImage SymbolForReadableText() => QuickImage.Get(ImageCode.Bild, 16, Color.Transparent, Skin.IdColor(InputColorId));

    protected override void DrawExplicit(Graphics gr, Rectangle visibleAreaControl, RectangleF positionControl, float zoom, float offsetX, float offsetY, bool forPrinting) {
        //var id = GetRowFrom?.OutputColorId ?? - 1;

        if (!forPrinting) {
            DrawColorScheme(gr, positionControl, zoom, InputColorId, true, true, false);
        }

        DrawFakeControl(gr, positionControl, zoom, CaptionPosition.Über_dem_Feld, "Bilddatei");

        base.DrawExplicit(gr, visibleAreaControl, positionControl, zoom, offsetX, offsetY, forPrinting);
        DrawArrorInput(gr, positionControl, zoom, forPrinting, InputColorId);
    }

    #endregion
}