// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.Controls;
using BlueControls.ControlStrategies;
using BlueControls.PadItems.FunktionsItems_Formular.Abstract;
using BlueScript.Classes;
using BlueScript.Interfaces;
using BlueScript.ScriptVariables;
using System.IO;
using System.Windows.Forms;

namespace BlueControls.PadItems.FunktionsItems_Formular;

/// <summary>
/// Zeigt Zeilen einer zweiten Tabelle an, die zur empfangenen Zeile gehören.
/// Neue Zeilen werden dort über Skripte angelegt und über eine Kennung dauerhaft mit der empfangenen Zeile verknüpft.
/// </summary>
public class RowAdderPadItem : ReciverSenderPadItem, IItemToControl, IAutosizable, ISimpleEditor, IHasScript {

    #region Fields

    private FlexiControlForDelegate? _button;

    #endregion

    #region Constructors

    public RowAdderPadItem() : this(string.Empty, null, null) { }

    public RowAdderPadItem(string keyName, Controls.ConnectedFormula.ConnectedFormula? cformula) : this(keyName, null, cformula) { }

    public RowAdderPadItem(string keyName, Table? db, Controls.ConnectedFormula.ConnectedFormula? cformula) : base(keyName, cformula, db) { }

    #endregion

    #region Properties

    public static string ClassId => "FI-RowAdder";

    public ColumnItem? AdditionalInfoColumn {
        get {
            if (TableOutput is not { IsDisposed: false } tb) { return null; }

            var c = tb.Column[AdditionalInfoColumnKey];
            return c is not { IsDisposed: false } ? null : c;
        }
    }

    /// <summary>
    /// Eine Spalte in der Ziel-Tabelle.
    /// In diese wird eine Zusatzinfo gespeichert.
    /// Diese wird automatisch generiert - es muss nur eine Spalte zur Verfügung gestellt werden.
    /// </summary>
    public string AdditionalInfoColumnKey {
        get;
        set {
            if (IsDisposed) { return; }
            if (field == value) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, RowAdderPadItemFragmentType.AdditionalColumn, field, "Property intern geändert"));
        }
    } = string.Empty;

    public override AllowedInputFilter AllowedInputFilter => AllowedInputFilter.One;
    public bool AutoSizeableHeight => true;

    /// <summary>
    /// Eine eindeutige ID, die aus der eingehenen Zeile mit Variablen generiert wird.
    /// Dadurch können verschiedene Datensätze gespeichert werden.
    /// Beispiele: Rezeptname, Personenname, Beleg-Nummer
    /// </summary>
    public string EntityID {
        get;
        set {
            if (IsDisposed) { return; }
            if (field == value) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, RowAdderPadItemFragmentType.EntityId, field, "Property intern geändert"));
        }
    } = string.Empty;

    public override bool InputMustBeOneRow => true;

    /// <summary>
    /// Letzter Skript-Fehlertext, der beim Testen aufgetreten ist.
    /// Wird im Editor über "anzeigen" wieder sichtbar gemacht.
    /// </summary>
    public string LastFailedReason {
        get;
        set {
            if (IsDisposed) { return; }
            if (value == field) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, RowAdderPadItemFragmentType.LastFailedReason, field, "Zeilen-Ergänzer fehlgeschlagen"));
        }
    } = string.Empty;

    /// <summary>
    /// Variablen zum Zeitpunkt des letzten Fehlers.
    /// </summary>
    public List<ScriptVariable>? LastSavedVariables {
        get;
        set {
            if (IsDisposed) { return; }
            if (value == field) { return; }
            field = value;
        }
    }

    public override bool MustBeInDrawingArea => true;

    /// <summary>
    /// Die Spalte in der Zieltabelle, in der die automatisch erzeugte Kennung des gewählten Eintrags gespeichert wird.
    /// </summary>
    public ColumnItem? OriginIDColumn {
        get {
            if (TableOutput is not { IsDisposed: false } tb) { return null; }

            var c = tb.Column[OriginIDColumnKey];
            return c is not { IsDisposed: false } ? null : c;
        }
    }

    /// <summary>
    /// Der Name der Spalte in der Zieltabelle, in der die automatisch erzeugte Kennung des gewählten Eintrags gespeichert wird.
    /// Beispiel: Zutaten#Vegetarisch/Mehl#3FFDKKJ34fJ4#1
    /// </summary>
    public string OriginIDColumnKey {
        get;
        set {
            if (IsDisposed) { return; }
            if (field == value) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, RowAdderPadItemFragmentType.OriginColumn, field, "Property intern geändert"));
        }
    } = string.Empty;

    /// <summary>
    /// Das Skript, das die Auswahlliste erzeugt.
    /// Jeder Eintrag legt bei Auswahl eine neue Zeile in der Zieltabelle an.
    /// </summary>
    public string Script {
        get;

        set {
            if (IsDisposed) { return; }
            if (value == field) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, RowAdderPadItemFragmentType.Script, field, "Property intern geändert"));
        }
    } = string.Empty;

    public override bool TableInputMustMatchOutputTable => false;

    #endregion

    #region Methods

    /// <summary>
    /// IHasScript: Liefert das RowAdder-Skript.
    /// </summary>
    public IEnumerable<ScriptDescription> GetAllScripts() {
        if (Script is not { Length: > 0 } s) { return []; }
        return [new ScriptDescription(KeyName, s)];
    }

    /// <summary>
    /// IHasScript: Setzt das RowAdder-Skript.
    /// </summary>
    public bool SetScript(ScriptDescription script, string newScript) {
        if (KeyName != script.KeyName) { return false; }
        Script = newScript;
        return true;
    }

    public Control CreateControl(ConnectedFormulaView parent, string mode) {
        var con = new RowAdder {
            EntityID = EntityID,
            OriginIDColumn = OriginIDColumn,
            AdditionalInfoColumn = AdditionalInfoColumn,
            Script = Script,
        };

        con.DoDefaultSettings(parent, this, mode);

        return con;
    }

    public override string ErrorReason() {
        if (string.IsNullOrEmpty(EntityID)) { return "Id-Generierung fehlt"; }
        if (!EntityID.Contains('~')) { return "ID-Generierung muss mit Variablen definiert werden."; }

        if (OriginIDColumn is not { IsDisposed: false } oic) {
            return "Spalte, in der die Herkunft-ID geschrieben werden soll, fehlt";
        }

        if (oic is { IsKeyColumn: false, IsFirst: false }) {
            return $"Die Herkunft-ID-Spalte '{oic.Caption}' muss eine Schlüsselspalte oder die erste Spalte sein.";
        }

        if (AdditionalInfoColumn is not { IsDisposed: false } aci) {
            return "Spalte, in der die Zusatzinfo geschrieben werden soll, fehlt";
        }

        if (aci is { IsKeyColumn: false, IsFirst: false }) {
            return $"Die Zusatzinfo-Spalte '{aci.Caption}' muss eine Schlüsselspalte oder die erste Spalte sein.";
        }

        if (string.IsNullOrEmpty(Script)) {
            return "Kein Skript für die Menugenerierung definiert.";
        }

        return base.ErrorReason();
    }

    public override List<GenericControl> GetProperties(int widthOfControl) {
        List<GenericControl> result =
        [
            .. base.GetProperties(widthOfControl),
            new FlexiControl("Einstellungen:", widthOfControl, true)
        ];

        var inr = GetFilterFromGet();
        if (inr.Count > 0 && inr[0].TableOutput is { IsDisposed: false } inTable) {
            var entityFlex = new FlexiControlForProperty<string>(() => EntityID);
            entityFlex.ControlStrategy = TextBoxSuggestionsControlStrategy.ClassId;
            entityFlex.ListItems = [.. inTable.Column.Where(c => !c.IsDisposed).Select(c => ItemOf($"~{c.KeyName}~"))];
            entityFlex.Height = 24;

            if (entityFlex.Strategy is TextBoxSuggestionsControlStrategy tbs) {
                tbs.SuggestionPosition = SuggestionPosition.ContextMenuOnly;
            }

            result.Add(entityFlex);
            _button = new FlexiControlForDelegate(OpenScriptEditor, "Skript Editor", ImageCode.Skript);
            result.Add(_button);
        }

        if (TableOutput is { IsDisposed: false } tb) {
            var lst = ItemsOf(tb.Column);
            result.Add(new FlexiControlForProperty<string>(() => OriginIDColumnKey, lst));
            result.Add(new FlexiControlForProperty<string>(() => AdditionalInfoColumnKey, lst));
        }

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
        result.ParseableAdd("EntityID", EntityID);
        result.ParseableAdd("OriginIDColumnName", OriginIDColumnKey);
        result.ParseableAdd("AdditionalInfoColumnName", AdditionalInfoColumnKey);
        result.ParseableAdd("ScriptMenu", Script);
        result.ParseableAdd("LastFailedReason", LastFailedReason);
        result.ParseableAdd("LastSavedVariables", LastSavedVariables?.SortByKeyName().ToString(true) ?? string.Empty);
        return result;
    }

    public override bool ParseThis(string key, string value) {
        switch (key) {
            case "entityid":
                EntityID = value.FromNonCritical();
                return true;

            case "originidcolum":
            case "originidcolumkey":
            case "originidcolumnname":
                OriginIDColumnKey = value.FromNonCritical();
                return true;

            case "additionalinfocolumn":
            case "additionalinfocolumnkey":
            case "additionalinfocolumnname":
                AdditionalInfoColumnKey = value.FromNonCritical();
                return true;

            case "script":
            case "scriptmenu":
                Script = value.FromNonCritical();
                return true;

            case "scriptbefore":
                return true;

            case "scriptafter":
                return true;

            case "lastfailedreason":
                LastFailedReason = value.FromNonCritical();
                return true;

            case "lastsavedvariables":
                LastSavedVariables = VariableCollection.ParseVariable(value.FromNonCritical(), true);
                return true;
        }
        return base.ParseThis(key, value);
    }

    public override string ReadableText() {
        const string txt = "Zeilengenerator: ";

        return txt + TableOutput?.Caption;
    }

    public override QuickImage SymbolForReadableText() => QuickImage.Get(ImageCode.Kreis, 16, Color.Transparent, Skin.IdColor(OutputColorId));

    protected override void DrawExplicit(Graphics gr, Rectangle visibleAreaControl, RectangleF positionControl, float zoom, float offsetX, float offsetY, bool forPrinting) {
        DrawArrowOutput(gr, positionControl, zoom, forPrinting, OutputColorId);

        if (!forPrinting) {
            DrawColorScheme(gr, positionControl, zoom, InputColorId, true, true, false);
        }

        //if (Column is null || Column .IsDisposed) {
        //    Skin.Draw_FormatedText(gr, "Spalte fehlt", QuickImage.Get(ImageCode.Warnung, (int)(16 * zoom)), Alignment.Horizontal_Vertical_Center, positionControl.ToRect(), CaptionFnt.Scale(zoom), true);
        //} else {
        //DrawFakeControl(gr, positionControl, zoom, CaptionPosition, Column?.ReadableText() + ":");
        //}

        if (!forPrinting) {
            DrawColorScheme(gr, positionControl, zoom, InputColorId, true, true, true);
        }

        base.DrawExplicit(gr, visibleAreaControl, positionControl, zoom, offsetX, offsetY, forPrinting);

        DrawArrorInput(gr, positionControl, zoom, forPrinting, InputColorId);
    }

    /// <summary>
    /// Führt das Skript für den Testmodus im Editor aus.
    /// Für den Test wird eine Eingangs-Zeile benötigt, aus der die Kennung erzeugt werden kann.
    /// </summary>
    private ScriptEndedFeedback ExecuteScriptTest(string script, bool testmode) {
        var row = TableInput?.Row.FirstOrDefault();
        if (row is not { IsDisposed: false }) {
            return new ScriptEndedFeedback("Keine Eingangs-Zeile zum Testen vorhanden.", false, false, "Allgemein");
        }

        // testmode wird bewusst ignoriert: Der Editor-Test läuft immer im Testmodus, damit Stop funktioniert.
        return RowAdder.ExecuteScript(script, false, "Testmodus", EntityID, row, true);
    }

    #region IFragmentStoreable

    /// <summary>
    /// Schreibt die RowAdder-Daten; die Variablen des letzten Fehlers als Sammlungs-Block.
    /// </summary>
    public override bool SerializeCore(Stream stream, int depth) {
        if (IsDisposed) { return true; }

        var allok = base.SerializeCore(stream, depth);
        allok &= FragmentRecord.Append(stream, depth, RowAdderPadItemFragmentType.EntityId, EntityID);
        allok &= FragmentRecord.Append(stream, depth, RowAdderPadItemFragmentType.OriginColumn, OriginIDColumnKey);
        allok &= FragmentRecord.Append(stream, depth, RowAdderPadItemFragmentType.AdditionalColumn, AdditionalInfoColumnKey);
        allok &= FragmentRecord.Append(stream, depth, RowAdderPadItemFragmentType.Script, Script);
        allok &= FragmentRecord.Append(stream, depth, RowAdderPadItemFragmentType.LastFailedReason, LastFailedReason);

        if (LastSavedVariables is { Count: > 0 } savedVariables) {
            allok &= FragmentRecord.Append(stream, depth, FragmentTagType.ItemList, savedVariables);
        }

        return allok;
    }

    /// <summary>
    /// Verarbeitet den eigenen Block; der ItemList-Satz übernimmt die Variablen-Liste,
    /// übrige Sätze gehen an die Basis.
    /// </summary>
    public override bool DeserializeThis(Stream stream, FragmentRecord record) {
        if (record.IsTag) {
            switch (record.TagType) {
                case FragmentTagType.ItemList:
                    // Konstruktoren erzeugen Variablen schreibgeschützt — zum Einlesen freigeben
                    if (FragmentStoreableExtension.DeserializeList<ScriptVariable>(stream, record.Depth, first => {
                        if (ParseableItem.NewByTypeName<ScriptVariable>(first.TypeContent) is not { } newVar) { return null; }

                        newVar.ReadOnly = false;
                        newVar.KeyName = first.KeyNameContent;
                        return newVar;
                    }) is not { } items) { return false; }

                    LastSavedVariables = items.ToList();
                    return true;

                default:
                    // Unbekannte (künftige) Tags überspringen.
                    return true;
            }
        }

        switch ((RowAdderPadItemFragmentType)record.LeafType) {
            case RowAdderPadItemFragmentType.EntityId:
                EntityID = record.StringContent;
                return true;

            case RowAdderPadItemFragmentType.OriginColumn:
                OriginIDColumnKey = record.StringContent;
                return true;

            case RowAdderPadItemFragmentType.AdditionalColumn:
                AdditionalInfoColumnKey = record.StringContent;
                return true;

            case RowAdderPadItemFragmentType.Script:
                Script = record.StringContent;
                return true;

            case RowAdderPadItemFragmentType.LastFailedReason:
                LastFailedReason = record.StringContent;
                return true;

            default:
                return base.DeserializeThis(stream, record);
        }
    }

    /// <summary>
    /// Übernimmt die RowAdder-Daten aus der Quelle.
    /// </summary>
    public override string Update(IFragmentStoreable source, string comment) {
        var f = base.Update(source, comment);
        if (f is { Length: > 0 }) { return f; }

        if (source is not RowAdderPadItem src) { return "Quelltyp ungültig"; }

        EntityID = src.EntityID;
        OriginIDColumnKey = src.OriginIDColumnKey;
        AdditionalInfoColumnKey = src.AdditionalInfoColumnKey;
        Script = src.Script;
        LastFailedReason = src.LastFailedReason;
        LastSavedVariables = src.LastSavedVariables;
        return string.Empty;
    }

    #endregion

    #endregion
}
