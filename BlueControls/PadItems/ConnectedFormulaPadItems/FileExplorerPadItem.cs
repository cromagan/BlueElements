// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.Controls;
using BlueControls.PadItems.FunktionsItems_Formular.Abstract;
using System.IO;
using System.Windows.Forms;

namespace BlueControls.PadItems.FunktionsItems_Formular;

/// <summary>
/// Ein Datei-Browser, in dem der Benutzer Ordner und Dateien durchsehen kann.
/// </summary>
public class FileExplorerPadItem : ReciverPadItem, IItemToControl, IAutosizable {

    #region Constructors

    public FileExplorerPadItem() : this(string.Empty, null) { }

    public FileExplorerPadItem(string keyName, Controls.ConnectedFormula.ConnectedFormula? cformula) : base(keyName, cformula) { }

    #endregion

    #region Properties

    public static string ClassId => "FI-FileExplorer";
    public override AllowedInputFilter AllowedInputFilter => AllowedInputFilter.None | AllowedInputFilter.One;
    public bool AutoSizeableHeight => true;

    /// <summary>
    /// Wenn gewählt, wird der Ordner automatisch angelegt, wenn er noch nicht vorhanden ist.
    /// </summary>
    public bool Bei_Bedarf_erzeugen {
        get;

        set {
            if (IsDisposed) { return; }
            if (value == field) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, FileExplorerPadItemFragmentType.CreateDir, field, "Property intern geändert"));
        }
    }

    /// <summary>
    /// Beschränkt die Anzeige auf bestimmte Dateitypen, z. B. alle Bilder.
    /// </summary>
    public string Filter {
        get;

        set {
            if (IsDisposed) { return; }
            if (value == field) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, FileExplorerPadItemFragmentType.Filter, field, "Property intern geändert"));
        }
    } = string.Empty;

    public override bool InputMustBeOneRow => true;

    /// <summary>
    /// Wenn gewählt, wird der Ordner automatisch entfernt, sobald er leer ist.
    /// </summary>
    public bool Leere_Ordner_löschen {
        get;

        set {
            if (IsDisposed) { return; }
            if (value == field) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, FileExplorerPadItemFragmentType.DeleteEmptyDir, field, "Property intern geändert"));
        }
    }

    /// <summary>
    /// Der oberste Ordner, bis zu dem zurückgewechselt werden darf.
    /// Platzhalter in der Form ~Name~ werden beim Anzeigen ersetzt.
    /// </summary>
    public string Mindest_Pfad {
        get;

        set {
            if (IsDisposed) { return; }
            if (value == field) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, FileExplorerPadItemFragmentType.PathMin, field, "Property intern geändert"));
        }
    } = string.Empty;

    public override bool MustBeInDrawingArea => true;

    /// <summary>
    /// Der Ordner, dessen Dateien angezeigt werden.
    /// Platzhalter in der Form ~Name~ werden beim Anzeigen ersetzt.
    /// </summary>
    public string Pfad {
        get;

        set {
            if (IsDisposed) { return; }
            if (value == field) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, FileExplorerPadItemFragmentType.Path, field, "Property intern geändert"));
        }
    } = string.Empty;

    public override bool TableInputMustMatchOutputTable => false;
    protected override int SaveOrder => 4;

    #endregion

    #region Methods

    public Control CreateControl(ConnectedFormulaView parent, string mode) {
        var con = new FileExplorer {
            Var_Directory = Pfad,
            Var_DirectoryMin = Mindest_Pfad,
            Filter = Filter,
            CreateDir = Bei_Bedarf_erzeugen,
            DeleteDir = Leere_Ordner_löschen
        };
        con.DoDefaultSettings(parent, this, mode);

        return con;
    }

    public override List<GenericControl> GetProperties(int widthOfControl) {
        List<GenericControl> result =
        [
            .. base.GetProperties(widthOfControl),
            new FlexiControl("Einstellungen:", widthOfControl, true),
            new FlexiControlForProperty<string>(() => Pfad),
            new FlexiControlForProperty<string>(() => Mindest_Pfad),
            new FlexiControlForProperty<string>(() => Filter),
            new FlexiControlForProperty<bool>(() => Bei_Bedarf_erzeugen),
            new FlexiControlForProperty<bool>(() => Leere_Ordner_löschen),
        ];
        return result;
    }

    public override List<string> ParseableItems() {
        if (IsDisposed) { return []; }
        List<string> result = [.. base.ParseableItems()];

        result.ParseableAdd("Path", Pfad);
        result.ParseableAdd("PathMin", Mindest_Pfad);
        result.ParseableAdd("Filter", Filter);
        result.ParseableAdd("CreateDir", Bei_Bedarf_erzeugen);
        result.ParseableAdd("DeleteDir", Leere_Ordner_löschen);
        return result;
    }

    public override bool ParseThis(string key, string value) {
        switch (key) {
            case "path":
            case "pfad":
                Pfad = value.FromNonCritical();
                return true;

            case "filter":
                Filter = value.FromNonCritical();
                return true;

            case "pathmin":
                Mindest_Pfad = value.FromNonCritical();
                return true;

            case "createdir":
                Bei_Bedarf_erzeugen = value.FromPlusMinus();
                return true;

            case "deletedir":
                Leere_Ordner_löschen = value.FromPlusMinus();
                return true;
        }

        return base.ParseThis(key, value);
    }

    public override string ReadableText() {
        const string txt = "Dateisystem: ";

        return txt + TableInput?.Caption;
    }

    public override QuickImage SymbolForReadableText() => QuickImage.Get(ImageCode.Ordner, 16, Color.Transparent, Skin.IdColor(InputColorId));

    protected override void DrawExplicit(Graphics gr, Rectangle visibleAreaControl, RectangleF positionControl, float zoom, float offsetX, float offsetY, bool forPrinting) {
        //var id = GetRowFrom?.OutputColorId ?? -1;

        if (!forPrinting) {
            DrawColorScheme(gr, positionControl, zoom, InputColorId, true, true, false);
        }

        DrawFakeControl(gr, positionControl, zoom, CaptionPosition.Über_dem_Feld, "C:\\");

        if (!forPrinting) {
            DrawColorScheme(gr, positionControl, zoom, InputColorId, true, true, true);
        }

        base.DrawExplicit(gr, visibleAreaControl, positionControl, zoom, offsetX, offsetY, forPrinting);
        DrawArrorInput(gr, positionControl, zoom, forPrinting, InputColorId);
    }

    #region IFragmentStoreable

    /// <summary>
    /// Schreibt die Ordner-Einstellungen des Datei-Browsers.
    /// </summary>
    public override bool SerializeCore(Stream stream, int depth) {
        if (IsDisposed) { return true; }

        var allok = base.SerializeCore(stream, depth);
        allok &= FragmentRecord.Append(stream, depth, FileExplorerPadItemFragmentType.Path, Pfad);
        allok &= FragmentRecord.Append(stream, depth, FileExplorerPadItemFragmentType.PathMin, Mindest_Pfad);
        allok &= FragmentRecord.Append(stream, depth, FileExplorerPadItemFragmentType.Filter, Filter);
        allok &= FragmentRecord.Append(stream, depth, FileExplorerPadItemFragmentType.CreateDir, Bei_Bedarf_erzeugen);
        allok &= FragmentRecord.Append(stream, depth, FileExplorerPadItemFragmentType.DeleteEmptyDir, Leere_Ordner_löschen);
        return allok;
    }

    /// <summary>
    /// Verarbeitet den eigenen Block; übrige Sätze gehen an die Basis.
    /// </summary>
    public override bool DeserializeThis(Stream stream, FragmentRecord record) {
        switch ((FileExplorerPadItemFragmentType)record.LeafType) {
            case FileExplorerPadItemFragmentType.Path:
                Pfad = record.StringContent;
                return true;

            case FileExplorerPadItemFragmentType.PathMin:
                Mindest_Pfad = record.StringContent;
                return true;

            case FileExplorerPadItemFragmentType.Filter:
                Filter = record.StringContent;
                return true;

            case FileExplorerPadItemFragmentType.CreateDir:
                Bei_Bedarf_erzeugen = record.BoolContent;
                return true;

            case FileExplorerPadItemFragmentType.DeleteEmptyDir:
                Leere_Ordner_löschen = record.BoolContent;
                return true;

            default:
                return base.DeserializeThis(stream, record);
        }
    }

    /// <summary>
    /// Übernimmt die Ordner-Einstellungen aus der Quelle.
    /// </summary>
    public override string Update(IFragmentStoreable source, string comment) {
        var f = base.Update(source, comment);
        if (f is { Length: > 0 }) { return f; }

        if (source is not FileExplorerPadItem src) { return "Quelltyp ungültig"; }

        Pfad = src.Pfad;
        Mindest_Pfad = src.Mindest_Pfad;
        Filter = src.Filter;
        Bei_Bedarf_erzeugen = src.Bei_Bedarf_erzeugen;
        Leere_Ordner_löschen = src.Leere_Ordner_löschen;
        return string.Empty;
    }

    #endregion

    #endregion
}