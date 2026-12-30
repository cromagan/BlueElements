// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.PadItems.FunktionsItems_Formular.Abstract;
using BlueScript.ScriptVariables;

namespace BlueControls.PadItems.FunktionsItems_Formular;

/// <summary>
/// Liefert die aktuelle Zeile aus der im Formular gewählten Tabelle.
/// </summary>
public class RowEntryPadItem : ReciverSenderPadItem, IReadableText, IHasFieldVariable {

    #region Constructors

    public RowEntryPadItem() : this(string.Empty, null, null) { }

    public RowEntryPadItem(string keyName, Table? db, Controls.ConnectedFormula.ConnectedFormula? cformula) : base(keyName, cformula, db) { }

    #endregion

    #region Properties

    public static string ClassId => "FI-RowEntryElement";

    public override AllowedInputFilter AllowedInputFilter => AllowedInputFilter.None;

    public string FieldName => "Field_EntryRow";

    public new List<int> InputColorId => [OutputColorId];

    public override bool InputMustBeOneRow => false;

    public override bool MustBeInDrawingArea => false;

    public override bool TableInputMustMatchOutputTable => false;

    protected override int SaveOrder => 1;

    #endregion

    #region Methods

    public ScriptVariable? GetFieldVariable() {
        // Nur eine bereits geladene Tabelle verwenden.
        if (TableOutput_WhenLoaded?.Row.First() is { } r) {
            return new RowScriptVariable(FieldName, r, true, "Die Eingangszeile des Formulares");
        }

        return null;
    }

    public override bool ParseThis(string key, string value) {
        switch (key) {
            case "style":
            case "id": // Die ID wird nicht ausgewertet.
                return true;
        }
        return base.ParseThis(key, value);
    }

    public override string ReadableText() {
        const string txt = "Eingangs-Zeile: ";

        return txt + TableOutput?.Caption;
    }

    public void SetValueFromVariable(ScriptVariable v) { }

    public override QuickImage SymbolForReadableText() => QuickImage.Get(ImageCode.Kreis, 16, Color.Transparent, Skin.IdColor(OutputColorId));

    protected override void DrawExplicit(Graphics gr, Rectangle visibleAreaControl, RectangleF positionControl, float zoom, float offsetX, float offsetY, bool forPrinting) {
        // Die vom Formular übergebene Zeile behält am Ausgang dieselbe Farbe.

        if (!forPrinting) {
            DrawArrowOutput(gr, positionControl, zoom, forPrinting, OutputColorId);
            DrawColorScheme(gr, positionControl, zoom, InputColorId, true, true, false);
        }

        base.DrawExplicit(gr, visibleAreaControl, positionControl, zoom, offsetX, offsetY, forPrinting);

        DrawArrorInput(gr, positionControl, zoom, forPrinting, InputColorId);
    }

    #endregion
}
