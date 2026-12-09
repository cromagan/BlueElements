// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.Controls;
using BlueControls.PadItems.FunktionsItems_Formular.Abstract;
using BlueScript.Classes;
using BlueScript.Interfaces;
using BlueScript.ScriptVariables;
using System.IO;
using Button = BlueControls.Controls.Button;

namespace BlueControls.PadItems.FunktionsItems_Formular;

/// <summary>
/// Ein Knopf, den der Benutzer drücken kann. Beim Drücken wird ein Skript ausgeführt.
/// </summary>
public class ScriptButtonPadItem : ReciverPadItem, IItemToControl, IAutosizable, IErrorCheckable, IHasScript {

    #region Fields

    private FlexiControlForDelegate? _button;

    private ExtText? _eTxt;

    #endregion

    #region Constructors

    public ScriptButtonPadItem() : this(string.Empty, null) { }

    public ScriptButtonPadItem(string keyName, Controls.ConnectedFormula.ConnectedFormula? cformula) : base(keyName, cformula) { }

    #endregion

    #region Properties

    public static string ClassId => "FI-ScriptButton";

    public override AllowedInputFilter AllowedInputFilter => AllowedInputFilter.None | AllowedInputFilter.More;

    public bool AutoSizeableHeight => false;

    /// <summary>
    /// Die Beschriftung der Schaltfläche.
    /// </summary>
    public string Beschriftung {
        get;
        set {
            if (IsDisposed) { return; }
            if (field == value) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, ScriptButtonPadItemFragmentType.Caption, field, "Property intern geändert"));
        }
    } = string.Empty;

    /// <summary>
    /// Ein Bild für die Schaltfläche. Beispiel: PlusZeichen|16
    /// </summary>
    public string Bild {
        get;
        set {
            if (IsDisposed) { return; }
            if (field == value) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, ScriptButtonPadItemFragmentType.Image, field, "Property intern geändert"));
        }
    } = string.Empty;

    /// <summary>
    /// Eine Information, die dem Benutzer angezeigt wird,
    /// wenn er den Mauszeiger über die Schaltfläche bewegt.
    /// </summary>
    public string ButtonQuickInfo {
        get;
        set {
            if (IsDisposed) { return; }
            if (field == value) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, ScriptButtonPadItemFragmentType.QuickInfo, field, "Property intern geändert"));
        }
    } = string.Empty;

    /// <summary>
    /// Legt fest, wann der Knopf benutzt werden kann.
    /// </summary>
    public ButtonArgs Drückbar_wenn {
        get;
        set {
            if (IsDisposed) { return; }
            if (field == value) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, ScriptButtonPadItemFragmentType.EnableWhenRows, (int)field, "Property intern geändert"));
            OnDoUpdateSideOptionMenu();
        }
    }

    public override bool InputMustBeOneRow => false;

    public override bool MustBeInDrawingArea => true;

    /// <summary>
    /// Das Skript, das beim Anklicken des Knopfes ausgeführt wird.
    /// </summary>
    public string Script {
        get;

        set {
            if (IsDisposed) { return; }
            if (value == field) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, ScriptButtonPadItemFragmentType.Script, field, "Property intern geändert"));
        }
    } = string.Empty;

    public override bool TableInputMustMatchOutputTable => false;

    protected override int SaveOrder => 1;

    #endregion

    #region Methods

    /// <summary>
    /// Führt das Skript aus und stellt dabei alle benötigten Werte bereit.
    /// Im Testmodus werden Platzhalter-Werte verwendet, im Produktivmodus die echten Daten.
    /// </summary>
    public static ScriptEndedFeedback ExecuteScript(string scripttext, string mode, bool produktiv, RowItem? row,
                                                    Table? table, IEnumerable<FilterItem>? filterItems, IEnumerable<IHasFieldVariable>? fieldSources) {
        VariableCollection generatedVars =
        [
            new StringScriptVariable("Application", Develop.AppName(), true, "Der Name der App, die gerade geöffnet ist."),
            new StringScriptVariable("User", UserName, true, "ACHTUNG: Keinesfalls dürfen benutzerabhängig Werte verändert werden."),
            new StringScriptVariable("Usergroup", UserGroup, true, "ACHTUNG: Keinesfalls dürfen gruppenabhängig Werte verändert werden."),
            new StringScriptVariable("Mode", mode, true, "In welchem Modus die Formulare angezeigt werden."),
            new RowScriptVariable("RowEmpty", null, true, "Dummy Zeile ohne Inhalt")
        ];

        if (row?.Table is { IsDisposed: false } rowTb) {
            generatedVars.AddRange(rowTb.CreateVariableCollection(row, false, false, produktiv, true, filterItems));
        } else if (table is { IsDisposed: false }) {
            generatedVars.AddRange(table.CreateVariableCollection(null, false, false, produktiv, true, filterItems));
        }

        if (fieldSources is not null) {
            foreach (var hfv in fieldSources) {
                if (hfv.GetFieldVariable() is { } v) { generatedVars.Add(v); }
            }
        }

        var scp = new ScriptProperties("ScriptButton", ScriptCommand.AllMethods.Instances, produktiv, [], row, "ScriptButton", "ScriptButton in Formular");

        var sc = new Script(generatedVars, scp) {
            ScriptText = scripttext
        };
        return sc.Parse(0, "Main", null);
    }

    public System.Windows.Forms.Control CreateControl(ConnectedFormulaView parent, string mode) {
        var con = new ConnectedFormulaScriptButton {
            Text = Beschriftung,
            ImageCode = Bild + "|16",
            Drückbar_wenn = Drückbar_wenn,
            Script = Script,
            QuickInfo = ButtonQuickInfo
        };

        con.DoDefaultSettings(parent, this, mode);

        return con;
    }

    public override string ErrorReason() {
        if (string.IsNullOrEmpty(Script)) {
            return "Kein Skript angegeben.";
        }
        if (string.IsNullOrEmpty(ButtonQuickInfo)) {
            return "Keine Quickinfo angegeben.";
        }

        return base.ErrorReason();
    }

    /// <summary>
    /// IHasScript: Liefert das Skript des Knopfes.
    /// </summary>
    public IEnumerable<ScriptDescription> GetAllScripts() {
        if (Script is not { Length: > 0 } s) { return []; }
        return [new ScriptDescription(KeyName, s)];
    }

    public override List<GenericControl> GetProperties(int widthOfControl) {
        List<GenericControl> result = [.. base.GetProperties(widthOfControl)];

        //if (TableInput is not { IsDisposed: false }) { return result; }

        result.Add(new FlexiControl("Einstellungen:", widthOfControl, true));

        result.Add(new FlexiControlForProperty<string>(() => Beschriftung));

        var im = QuickImage.Images();

        var c = new List<ListItem>();
        foreach (var thisIm in im) {
            c.Add(ItemOf(thisIm, thisIm, QuickImage.Get(thisIm, 16)));
        }

        result.Add(new FlexiControlForProperty<string>(() => Bild, c));

        List<ListItem> za =
        [
            ItemOf("...keine Zeile gefunden wurde", ((int)ButtonArgs.Keine_Zeile).ToString1()),
            ItemOf("...genau eine Zeile gefunden wurde", ((int)ButtonArgs.Genau_eine_Zeile).ToString1()),
            ItemOf("...genau eine oder mehr Zeilen gefunden wurden",
                ((int)ButtonArgs.Eine_oder_mehr_Zeilen).ToString1()),
            ItemOf("...egal - immer", ((int)ButtonArgs.Egal).ToString1())
        ];

        result.Add(new FlexiControlForProperty<ButtonArgs>(() => Drückbar_wenn, za));

        _button = new FlexiControlForDelegate(OpenScriptEditor, "Skript Editor", ImageCode.Skript);
        result.Add(_button);
        result.Add(new FlexiControlForProperty<string>(() => Script, 3));

        result.Add(new FlexiControlForProperty<string>(() => ButtonQuickInfo, 3));

        return result;
    }

    /// <summary>
    /// Öffnet den Skript-Editor zum Bearbeiten des Skripts.
    /// </summary>
    public void OpenScriptEditor() {
        var f = _button?.ParentForm;

        f?.Opacity = 0f;

        try {
            var sd = new ScriptDescription(KeyName, Script);

            sd.ExecuteScript = ExecuteScriptTest;

            if (InputBoxEditor.Edit(sd)) {
                Script = sd.Script;
            }
        } finally {
            f?.Opacity = 1f;
        }
    }

    public override List<string> ParseableItems() {
        if (IsDisposed) { return []; }
        List<string> result = [.. base.ParseableItems()];

        result.ParseableAdd("Caption", Beschriftung);
        result.ParseableAdd("Image", Bild);
        result.ParseableAdd("Script", Script);
        result.ParseableAdd("QuickInfo", ButtonQuickInfo);
        result.ParseableAdd("EnableWhenRows", Drückbar_wenn);
        return result;
    }

    public override bool ParseThis(string key, string value) {
        switch (key) {
            case "caption":
                Beschriftung = value.FromNonCritical();
                return true;

            case "image":
                Bild = value.FromNonCritical();
                return true;

            case "version":
                Version = IntParse(value);
                return true;

            case "script":
                Script = value.FromNonCritical();
                return true;

            case "quickinfo":
                ButtonQuickInfo = value.FromNonCritical();
                return true;

            case "enablewhenrows":
                Drückbar_wenn = (ButtonArgs)IntParse(value);
                return true;

            case "style":
                return true;
        }

        return base.ParseThis(key, value);
    }

    #region IFragmentStoreable

    /// <summary>
    /// Schreibt den eigenen Block: Basis-Daten und die Knopf-Einstellungen.
    /// </summary>
    public override bool SerializeCore(Stream stream, int depth) {
        if (IsDisposed) { return true; }

        var allok = base.SerializeCore(stream, depth);
        allok &= FragmentRecord.Append(stream, depth, ScriptButtonPadItemFragmentType.Caption, Beschriftung);
        allok &= FragmentRecord.Append(stream, depth, ScriptButtonPadItemFragmentType.Image, Bild);
        allok &= FragmentRecord.Append(stream, depth, ScriptButtonPadItemFragmentType.Script, Script);
        allok &= FragmentRecord.Append(stream, depth, ScriptButtonPadItemFragmentType.QuickInfo, ButtonQuickInfo);
        allok &= FragmentRecord.Append(stream, depth, ScriptButtonPadItemFragmentType.EnableWhenRows, (int)Drückbar_wenn);
        return allok;
    }

    /// <summary>
    /// Verarbeitet den eigenen Block; übrige Sätze gehen an die Basis.
    /// </summary>
    public override bool DeserializeThis(Stream stream, FragmentRecord record) {
        switch ((ScriptButtonPadItemFragmentType)record.LeafType) {
            case ScriptButtonPadItemFragmentType.Caption:
                Beschriftung = record.StringContent;
                break;

            case ScriptButtonPadItemFragmentType.Image:
                Bild = record.StringContent;
                break;

            case ScriptButtonPadItemFragmentType.Script:
                Script = record.StringContent;
                break;

            case ScriptButtonPadItemFragmentType.QuickInfo:
                ButtonQuickInfo = record.StringContent;
                break;

            case ScriptButtonPadItemFragmentType.EnableWhenRows:
                Drückbar_wenn = (ButtonArgs)record.IntContent;
                break;

            default:
                return base.DeserializeThis(stream, record);
        }

        return true;
    }

    /// <summary>
    /// Übernimmt die Knopf-Einstellungen aus der Quelle.
    /// </summary>
    public override string Update(IFragmentStoreable source, string comment) {
        var f = base.Update(source, comment);
        if (f is { Length: > 0 }) { return f; }

        if (source is not ScriptButtonPadItem src) { return "Quelltyp ungültig"; }

        Beschriftung = src.Beschriftung;
        Bild = src.Bild;
        Script = src.Script;
        ButtonQuickInfo = src.ButtonQuickInfo;
        Drückbar_wenn = src.Drückbar_wenn;

        return string.Empty;
    }

    #endregion

    public override string ReadableText() {
        const string txt = "Knopf mit Skript: ";

        return txt + TableInput?.Caption;
    }

    public override QuickImage SymbolForReadableText() => QuickImage.Get(ImageCode.Stop, 16, Color.Transparent, Skin.IdColor(InputColorId));

    protected override void DrawExplicit(Graphics gr, Rectangle visibleAreaControl, RectangleF positionControl, float zoom, float offsetX, float offsetY, bool forPrinting) {
        _eTxt ??= new ExtText(Design.Button, States.Standard);
        Button.DrawButton(null, gr, Design.Button, States.Standard, QuickImage.Get(Bild), Alignment.Horizontal_Vertical_Center, false, _eTxt, Beschriftung, positionControl.ToRect(), false);

        if (!forPrinting) {
            DrawColorScheme(gr, positionControl, zoom, InputColorId, false, false, true);
        }

        base.DrawExplicit(gr, visibleAreaControl, positionControl, zoom, offsetX, offsetY, forPrinting);

        DrawArrorInput(gr, positionControl, zoom, forPrinting, InputColorId);
    }

    /// <summary>
    /// Führt das Skript für den Testmodus im Editor aus.
    /// Der Test läuft mit Beispiel-Werten statt mit echten Daten.
    /// Eine Beispiel-Zeile wird nur bei 'genau eine Zeile' übergeben.
    /// </summary>
    private ScriptEndedFeedback ExecuteScriptTest(string script, bool testmode) {
        RowItem? row = null;
        if (Drückbar_wenn == ButtonArgs.Genau_eine_Zeile && TableInput?.Row is { Count: > 0 } rows) {
            row = rows.First();
        }

        List<FilterItem>? fi = null;
        if (Parents.Count > 0 && TableInput is { IsDisposed: false } tbf && tbf.Column.First is { } c) {
            fi = [];
            for (var co = 0; co < Parents.Count; co++) {
                fi.Add(new FilterItem(c, FilterType.Istgleich_GroßKleinEgal, "DUMMY!"));
            }
        }

        var fieldSources = IHasFieldVariableExtension.GetFieldSources(this);

        // testmode wird bewusst ignoriert: Der Editor-Test läuft immer im Testmodus, damit Stop funktioniert.
        return ExecuteScript(script, "Testmodus", false, row, TableInput, fi, fieldSources);
    }

    #endregion
}