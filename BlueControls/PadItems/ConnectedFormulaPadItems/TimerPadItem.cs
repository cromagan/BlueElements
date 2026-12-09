// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.Controls;
using BlueControls.PadItems.Abstract;
using BlueScript.Classes;
using BlueScript.Interfaces;
using BlueScript.ScriptVariables;
using System.IO;
using System.Windows.Forms;

namespace BlueControls.PadItems.FunktionsItems_Formular;

/// <summary>
/// Ein Timer, der regelmäßig ein Skript ausführt – optional nur, solange der Benutzer inaktiv ist.
/// </summary>
public class TimerPadItem : SizeableRectanglePadItem, IItemToControl, IAutosizable, IHasScript {

    #region Fields

    private FlexiControlForDelegate? _button;

    #endregion

    #region Constructors

    public TimerPadItem() : this(string.Empty) { }

    public TimerPadItem(string keyName) : base(keyName) { }

    #endregion

    #region Properties

    public static string ClassId => "FI-Timer";

    public bool AutoSizeableHeight => false;

    /// <summary>
    /// Wenn gewählt, kann der Benutzer den Zeitgeber ein- und ausschalten.
    /// </summary>
    public bool Deaktivierbar {
        get;
        set {
            if (value == field) { return; }
            field = value;
            this.RaiseVersion();
            OnFragmentChanged(new FragmentChangedEventArgs(this, TimerPadItemFragmentType.Disableable, field, "Property intern geändert"));
        }
    }

    /// <summary>
    /// Führt das Skript nur aus, wenn der Benutzer diese Zeit nichts gemacht hat. Angabe in Sekunden.
    /// </summary>
    public int MindestInaktivitaet {
        get;
        set {
            if (IsDisposed) { return; }
            value = Math.Clamp(value, 0, 600);
            if (field == value) { return; }
            field = value;
            this.RaiseVersion();
            OnFragmentChanged(new FragmentChangedEventArgs(this, TimerPadItemFragmentType.MinIdle, field, "Property intern geändert"));
        }
    }

    /// <summary>
    /// Das Skript, das in regelmäßigen Abständen ausgeführt wird.
    /// </summary>
    public string Script {
        get;
        set {
            if (value == field) { return; }
            field = value;
            this.RaiseVersion();
            OnFragmentChanged(new FragmentChangedEventArgs(this, TimerPadItemFragmentType.Script, field, "Property intern geändert"));
        }
    } = string.Empty;

    /// <summary>
    /// Abstand zwischen den Ausführungen des Skripts in Sekunden.
    /// </summary>
    public int Sekunden {
        get;
        set {
            if (IsDisposed) { return; }
            value = Math.Clamp(value, 1, 600);
            if (field == value) { return; }
            field = value;
            this.RaiseVersion();
            OnFragmentChanged(new FragmentChangedEventArgs(this, TimerPadItemFragmentType.Seconds, field, "Property intern geändert"));
        }
    } = 5;

    /// <summary>
    /// Wenn gewählt, ist der Zeitgeber beim Öffnen des Formulars eingeschaltet.
    /// </summary>
    public bool StandardAktiviert {
        get;
        set {
            if (value == field) { return; }
            field = value;
            this.RaiseVersion();
            OnFragmentChanged(new FragmentChangedEventArgs(this, TimerPadItemFragmentType.Active, field, "Property intern geändert"));
        }
    } = true;

    /// <summary>
    /// Beschriftung des Ein- und Ausschalters für den Zeitgeber.
    /// </summary>
    public string Text {
        get;
        set {
            if (value == field) { return; }
            field = value;
            this.RaiseVersion();
            OnFragmentChanged(new FragmentChangedEventArgs(this, TimerPadItemFragmentType.Text, field, "Property intern geändert"));
        }
    } = string.Empty;

    [DefaultValue(null)]
    [Browsable(false)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int Version { get; set; }

    protected override int SaveOrder => 1000;

    #endregion

    #region Methods

    public static ScriptEndedFeedback ExecuteScript(string scripttext, string mode, string value0, string value1, string value2, bool produktivPhase, IEnumerable<IHasFieldVariable>? fieldSources, List<string>? args) {
        //var generatedentityID = rowIn.ReplaceVariables(entitiId, true, null);

        VariableCollection vars =
        [
            new StringScriptVariable("Application", Develop.AppName(), true, "Der Name der App, die gerade geöffnet ist."),
            new StringScriptVariable("User", UserName, true,
                "ACHTUNG: Keinesfalls dürfen benutzerabhängig Werte verändert werden."),

            new StringScriptVariable("Usergroup", UserGroup, true,
                "ACHTUNG: Keinesfalls dürfen gruppenabhängig Werte verändert werden."),
            new StringScriptVariable("Mode", mode, true, "In welchem Modus die Formulare angezeigt werden."),
            new StringScriptVariable("Feedback", "Skript ausgeführt.", false, "Der Text wird im Timer Element angezeigt"),
            new StringScriptVariable("Value0", value0, false, "Diese Variable bleibt im Script erhalten uns steht beim nächsten Durchlauf wieder zur Verfügung."),
            new StringScriptVariable("Value1", value1, false, "Diese Variable bleibt im Script erhalten uns steht beim nächsten Durchlauf wieder zur Verfügung."),
            new StringScriptVariable("Value2", value2, false, "Diese Variable bleibt im Script erhalten uns steht beim nächsten Durchlauf wieder zur Verfügung."),
            new RowScriptVariable("RowEmpty", null, true, "Dummy Zeile ohne Inhalt")
        ];

        BlueScript.Classes.Script.AddAttributes(vars, args ?? []);

        if (fieldSources is not null) {
            foreach (var hfv in fieldSources) {
                if (hfv.GetFieldVariable() is { } v) { vars.Add(v); }
            }
        }

        var scp = new ScriptProperties("Timer", ScriptCommand.AllMethods.Instances, produktivPhase, [], null, "Timer", "Timer in Formular");

        var sc = new Script(vars, scp) {
            ScriptText = scripttext
        };
        return sc.Parse(0, "Main", null);
    }

    public Control CreateControl(ConnectedFormulaView parent, string mode) {
        var con = new FormulaTimer {
            Seconds = Sekunden,
            Script = Script,
            Name = this.DefaultItemToControlName(parent?.Page?.UniqueId),
            Mode = mode,
            ConnectedFormula = parent,
            Deaktivierbar = Deaktivierbar,
            ItemText = Text,
            IsActive = StandardAktiviert,
            MinIdleSekunden = MindestInaktivitaet
        };

        //con.DoDefaultSettings(parent, this, mode);

        return con;
    }

    /// <summary>
    /// IHasScript: Liefert das Timer-Skript.
    /// </summary>
    public IEnumerable<ScriptDescription> GetAllScripts() {
        if (Script is not { Length: > 0 } s) { return []; }
        return [new ScriptDescription(KeyName, s)];
    }

    public override List<GenericControl> GetProperties(int widthOfControl) {
        List<GenericControl> result = [.. base.GetProperties(widthOfControl)];

        _button = new FlexiControlForDelegate(OpenScriptEditor, "Skript Editor", ImageCode.Skript);

        result.Add(new FlexiControl("Einstellungen:", widthOfControl, true));
        result.Add(_button);
        result.Add(new FlexiControlForProperty<string>(() => Script, 3));
        result.Add(new FlexiControlForProperty<int>(() => Sekunden) { Suffix = "Sek." });
        result.Add(new FlexiControlForProperty<int>(() => MindestInaktivitaet) { Suffix = "Sek." });
        result.Add(new FlexiControlForProperty<bool>(() => StandardAktiviert));
        result.Add(new FlexiControlForProperty<bool>(() => Deaktivierbar));
        result.Add(new FlexiControlForProperty<string>(() => Text));

        return result;
    }

    public bool IsVisibleForMe(string mode, bool nowDrawing) => true;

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
        result.ParseableAdd("Script", Script);
        result.ParseableAdd("Seconds", Sekunden);
        result.ParseableAdd("MinIdle", MindestInaktivitaet);
        result.ParseableAdd("Active", StandardAktiviert);
        result.ParseableAdd("Disableable", Deaktivierbar);
        result.ParseableAdd("Text", Text);
        return result;
    }

    public override bool ParseThis(string key, string value) {
        switch (key) {
            case "version":
                Version = IntParse(value);
                return true;

            case "script":
                Script = value.FromNonCritical();
                return true;

            case "seconds":
                Sekunden = IntParse(value.FromNonCritical());
                return true;

            case "minidle":
                MindestInaktivitaet = IntParse(value.FromNonCritical());
                return true;

            case "active":
                StandardAktiviert = value == "+";
                return true;

            case "disableable":
                Deaktivierbar = value == "+";
                return true;

            case "text":
                Text = value.FromNonCritical();
                return true;
        }
        return base.ParseThis(key, value);
    }

    #region IFragmentStoreable

    /// <summary>
    /// Schreibt den eigenen Block: Basis-Daten und die Timer-Einstellungen.
    /// </summary>
    public override bool SerializeCore(Stream stream, int depth) {
        if (IsDisposed) { return true; }

        var allok = base.SerializeCore(stream, depth);
        allok &= FragmentRecord.Append(stream, depth, TimerPadItemFragmentType.Script, Script);
        allok &= FragmentRecord.Append(stream, depth, TimerPadItemFragmentType.Seconds, Sekunden);
        allok &= FragmentRecord.Append(stream, depth, TimerPadItemFragmentType.MinIdle, MindestInaktivitaet);
        allok &= FragmentRecord.Append(stream, depth, TimerPadItemFragmentType.Active, StandardAktiviert);
        allok &= FragmentRecord.Append(stream, depth, TimerPadItemFragmentType.Disableable, Deaktivierbar);
        allok &= FragmentRecord.Append(stream, depth, TimerPadItemFragmentType.Text, Text);
        return allok;
    }

    /// <summary>
    /// Verarbeitet die Timer-Sätze; übrige Sätze gehen an die Basis.
    /// </summary>
    public override bool DeserializeThis(Stream stream, FragmentRecord record) {
        switch ((TimerPadItemFragmentType)record.LeafType) {
            case TimerPadItemFragmentType.Script:
                Script = record.StringContent;
                return true;

            case TimerPadItemFragmentType.Seconds:
                Sekunden = record.IntContent;
                return true;

            case TimerPadItemFragmentType.MinIdle:
                MindestInaktivitaet = record.IntContent;
                return true;

            case TimerPadItemFragmentType.Active:
                StandardAktiviert = record.BoolContent;
                return true;

            case TimerPadItemFragmentType.Disableable:
                Deaktivierbar = record.BoolContent;
                return true;

            case TimerPadItemFragmentType.Text:
                Text = record.StringContent;
                return true;

            default:
                return base.DeserializeThis(stream, record);
        }
    }

    /// <summary>
    /// Übernimmt die Timer-Einstellungen aus der Quelle.
    /// </summary>
    public override string Update(IFragmentStoreable source, string comment) {
        var f = base.Update(source, comment);
        if (f is { Length: > 0 }) { return f; }

        if (source is not TimerPadItem tp) { return "Quelltyp ungültig"; }

        Script = tp.Script;
        Sekunden = tp.Sekunden;
        MindestInaktivitaet = tp.MindestInaktivitaet;
        StandardAktiviert = tp.StandardAktiviert;
        Deaktivierbar = tp.Deaktivierbar;
        Text = tp.Text;
        return string.Empty;
    }

    #endregion

    public override string ReadableText() => "Timer";

    public override QuickImage SymbolForReadableText() => QuickImage.Get(ImageCode.Uhr, 16);

    protected override void DrawExplicit(Graphics gr, Rectangle visibleAreaControl, RectangleF positionControl, float zoom, float offsetX, float offsetY, bool forPrinting) =>
            gr.DrawImage(SymbolForReadableText(), positionControl);

    /// <summary>
    /// Führt das Skript für den Testmodus im Editor aus.
    /// </summary>
    private ScriptEndedFeedback ExecuteScriptTest(string script, bool testmode) {
        var fieldSources = IHasFieldVariableExtension.GetFieldSources(this);
        return ExecuteScript(script, "Testmodus", string.Empty, string.Empty, string.Empty, false, fieldSources, null);
    }

    #endregion
}