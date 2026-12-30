// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.Editoren;
using BlueTable.Interfaces;

namespace BlueControls.Forms;

public partial class RowSortDefinitionEditor : EditorEasy, IHasTable {

    #region Constructors

    public RowSortDefinitionEditor() : base() => InitializeComponent();

    #endregion

    #region Properties

    public override Type? EditorFor => typeof(RowSortDefinition);

    public override EditorMode SupportedModes => EditorMode.EditCopy;

    public Table? Table => InputItem is RowSortDefinition r ? r.Table : null;

    #endregion

    #region Methods

    public override void Clear() {
        lbxSortierSpalten.ItemClear();
        lbxSortierSpalten.Suggestions.Clear();
    }

    public override object? CreateNewItem() {
        if (Table is not { IsDisposed: false } tb) { return null; }

        var colnam = lbxSortierSpalten.Items
            .OfType<ReadableListItem>()
            .Select(thisk => thisk.Item)
            .OfType<ColumnItem>()
            .ToList();
        return new RowSortDefinition(tb, colnam, btnSortRichtung.Checked);
    }

    protected override void InitializeComponentDefaultValues() { }

    protected override void SetEnabledState(bool enabled) {
        base.SetEnabledState(enabled);
        btnSortRichtung.Enabled = enabled;
        lbxSortierSpalten.AddAllowed = enabled ? AddType.Suggestions : AddType.None;
        lbxSortierSpalten.RemoveAllowed = enabled;
        lbxSortierSpalten.MoveAllowed = enabled;
    }

    protected override bool SetValuesToFormula(object? toEdit) {
        if (toEdit is not RowSortDefinition { } rsd) { return false; }

        btnSortRichtung.SetChecked(() => rsd.Reverse);

        foreach (var thisColumn in rsd.Order ?? []) {
            if (thisColumn is { IsDisposed: false, Column: { IsDisposed: false } column }) {
                lbxSortierSpalten.AddAndCheck(ItemOf(column));
            }
        }

        lbxSortierSpalten.Suggestions.AddRange(ItemsOf(rsd.Table.Column));

        return true;
    }

    #endregion
}