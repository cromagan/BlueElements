// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.ControlStrategies;
using BlueControls.Editoren;
using BlueScript.ScriptVariables;
using BlueTable.ColumnFormats;
using BlueTable.EventArgs;

namespace BlueControls;

public partial class VariableEditor : EditorEasy {

    #region Constructors

    public VariableEditor() : base() => InitializeComponent();

    #endregion

    #region Properties

    public override Type? EditorFor => typeof(VariableCollection);

    #endregion

    #region Methods

    public override void Clear() => tableVariablen.Table?.Row.Clear("Variablen gelöscht");

    public override object? CreateNewItem() {
        if (InputItem is null || IsDisposed || !IsModeSupported()) { return null; }

        var list = new VariableCollection();
        if (tableVariablen.Table is not { IsDisposed: false } tb) { return list; }

        foreach (var thisr in tb.Row) {
            var name = thisr.CellGetString("Name");
            if (string.IsNullOrEmpty(name)) { continue; }

            var typId = thisr.CellGetString("Typ");
            var inhalt = thisr.CellGetString("Inhalt");
            var kommentar = thisr.CellGetString("Kommentar");

            var v = ParseableItem.NewByTypeName<ScriptVariable>(typId);
            if (v is null) {
                Develop.DebugPrint($"Unbekannter Variablentyp '{typId}' – erzeuge String.");
                v = new StringScriptVariable(name, inhalt, false, kommentar);
            } else {
                v.KeyName = name;
                v.Comment = kommentar;
                v.ReadOnly = false; // notwendig, damit ValueForCell den Wert übernehmen darf
                v.ValueForCell = inhalt;
            }

            list.Add(v);
        }

        return list;
    }

    public RowItem? RowOfVariable(string variable) => tableVariablen?.Table is not { IsDisposed: false } tb ? null : tb.Row.ByFirstColumn(variable);

    public RowItem? RowOfVariable(ScriptVariable variable) => IsDisposed || tableVariablen?.Table is not { IsDisposed: false } tb ? null : tb.Row.ByFirstColumn(variable.KeyName);

    protected override void InitializeComponentDefaultValues() {
        var tb = Table.Get();
        var na = tb.Column.Add("Name", "N", SystemnameColumnFormat.Instance, "Variablenname");
        if (na is { IsDisposed: false }) { na.IsFirst = true; }
        tb.Column.Add("Typ", "T", TextOneLineColumnFormat.Instance, "Variablentyp");
        var ro = tb.Column.Add("RO", "R", BitColumnFormat.Instance, "Readonly, Schreibgeschützt");
        if (ro is { IsDisposed: false }) {
            // Schloss statt Häkchen; ohne Read-Only bleibt die Zelle leer
            ro.RendererSettings = "{ClassId=\"Bool\", SymbolTrue=\"Schloss\", SymbolFalse=\"\"}";
        }
        var inh = tb.Column.Add("Inhalt", "I", TextMultilineColumnFormat.Instance, "Inhalt");
        var kom = tb.Column.Add("Kommentar", "K", TextMultilineColumnFormat.Instance, "Kommentar");

        tb.Column.DisableAllEditing();

        tb.Column.AddSystem();

        if (Mode != EditorMode.OnlyShow) {
            List<ColumnItem?> l = [na, inh, kom];

            foreach (var thisColumn2 in l) {
                if (thisColumn2 is not null) {
                    thisColumn2.EditableWithTextInput = true;
                    thisColumn2.ControlStrategy = TextBoxControlStrategy.ClassId;
                    thisColumn2.PermissionGroupsChangeCell = new([Everybody]);
                }
            }

            if (na is { IsDisposed: false }) { na.Caption = "Variablen-\rName"; }
            if (inh is { IsDisposed: false }) { inh.Caption = "Inhalt"; }
            if (kom is { IsDisposed: false }) { kom.Caption = "Kommentar"; }

            tb.PermissionGroupsNewRow = new([Everybody]);
        }

        tb.Repair();

        // Systempfad (Aufbau der Variablen-Tabelle): ereignisstumm.
        tb.ColumnArrangements.EventSuppressor.Suppress();
        try {
            //if (car is not null) {
            var view0 = tb.ColumnArrangements.Count > 0 ? tb.ColumnArrangements[0] : null;
            var view1 = tb.ColumnArrangements.Count > 1 ? tb.ColumnArrangements[1] : null;

            if (Mode != EditorMode.OnlyShow) {
                view0?.ShowColumns("Name", "Inhalt", "Kommentar");
                view1?.ShowColumns("Name", "Inhalt", "Kommentar");
            } else {
                view0?.ShowColumns("Name", "Typ", "RO", "System", "Inhalt", "Kommentar");
                view1?.ShowColumns("Name", "Typ", "RO", "System", "Inhalt", "Kommentar");
            }
        } finally {
            _ = tb.ColumnArrangements.EventSuppressor.Resume();
        }

        tb.SortDefinition?.Update(new RowSortDefinition(tb, na, false), "Sortierung für die Variablen-Verwaltung");

        tableVariablen.Table = tb;
        tableVariablen.ContextMenuDefault = false;

        tb.CellValueChanged += TableVariablen_CellValueChanged;
    }

    protected override void SetEnabledState(bool enabled) {
        // Niemals das gesamte Control disabled setzen - Filter müssen bedienbar bleiben.
        // Die Zellbearbeitung ist im OnlyShow-Modus bereits durch DisableAllEditing() gesperrt.
    }

    protected override bool SetValuesToFormula(object? toEdit) {
        if (IsDisposed || tableVariablen?.Table is not { IsDisposed: false } tb) { return false; }
        if (toEdit is not VariableCollection vc) { return false; }

        // Die Anzeige-Zeilen laufen stumm (ChangeFlags.None), ReloadViews frischt
        // die Ansichten einmalig am Ende auf.
        foreach (var thisv in vc) {
            var ro = RowOfVariable(thisv) ?? tb.Row.Add(thisv.KeyName, "Neue Variable", ChangeFlags.None);

            if (ro is not null) {
                ro.CellSet("Typ", thisv.MyClassId, string.Empty, ChangeFlags.None);
                ro.CellSet("RO", thisv.ReadOnly, string.Empty, ChangeFlags.None);

                var tmpi = thisv.ValueForCell;
                if (Mode == EditorMode.OnlyShow && tmpi.Length > 3990) {
                    tmpi = tmpi[..3990] + "...";
                }

                ro.CellSet("Inhalt", tmpi, string.Empty, ChangeFlags.None);
                ro.CellSet("Kommentar", thisv.Comment, string.Empty, ChangeFlags.None);
            }
        }

        tb.ReloadViews();

        return true;
    }

    private void TableVariablen_CellValueChanged(object? sender, CellEventArgs e) {
        var c = tableVariablen.Table?.Column.First;
        if (e.Column != c) { return; }

        if (string.IsNullOrEmpty(e.Row.CellGetString(c))) {
            e.Row.Table?.Row.Remove(e.Row, "Variable gelöscht");
            return;
        }

        // Neue Variablen erhalten beim Anlegen direkt den Typ String, damit der Fallback in CreateNewItem nicht greift
        if (string.IsNullOrEmpty(e.Row.CellGetString("Typ"))) {
            e.Row.CellSet("Typ", StringScriptVariable.ClassId, string.Empty);
        }
    }

    #endregion
}