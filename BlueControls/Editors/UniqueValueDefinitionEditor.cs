// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.Editoren;
using BlueTable.Interfaces;

namespace BlueControls.Forms;

/// <summary>
/// Editor für eine einzelne UniqueValueDefinition (EditCopy). Die
/// anzuzeigenden Elemente liefert die Backend-Collection
/// Table.UniqueValues direkt als
/// EditorForIEnumerable.InputItem. Neue Definitionen
/// erzeugt das hostende Form über das AddClicked-Event des
/// EditorForIEnumerable.
/// </summary>
public partial class UniqueValueDefinitionEditor : EditorEasy, IHasTable, INotifyPropertyChanged {

    #region Constructors

    public UniqueValueDefinitionEditor() : base() => InitializeComponent();

    #endregion

    #region Events

    public event PropertyChangedEventHandler? PropertyChanged;

    #endregion

    #region Properties

    public override Type? EditorFor => typeof(UniqueValueDefinition);
    public override EditorMode SupportedModes => EditorMode.EditCopy | EditorMode.EditItem;

    /// <summary>
    /// Die Tabelle, deren Unique-Value-Regeln bearbeitet werden. Unabhängig vom
    /// selektierten Element — wird vom Host gesetzt.
    /// </summary>
    [DefaultValue(null)]
    public Table? Table { get; set; } = null;

    #endregion

    #region Methods

    public override void Clear() => lbxKeyColumns.ItemClear();

    public override object? CreateNewItem() {
        if (InputItem is not UniqueValueDefinition { } origin || Table is not { IsDisposed: false } tb) { return null; }

        var colnam = lbxKeyColumns.CheckedItems.OfType<ReadableListItem>().Select(rli => rli.Item).OfType<ColumnItem>().ToList();

        // EditCopy behält die Identität des bearbeiteten Elements: der feste Schlüssel wird übernommen.
        return new UniqueValueDefinition(tb, origin.KeyName, colnam);
    }

    protected override void InitializeComponentDefaultValues() { }

    protected override bool SetValuesToFormula(object? toEdit) {
        if (toEdit is not UniqueValueDefinition { } uvd) { return false; }

        var items = ItemsOf(uvd.Table.Column.Where(c => c is { IsDisposed: false }));

        // Verlinkte Spalten dürfen nicht Teil einer Unique-Definition sein
        // (ErrorReason); sie bleiben sichtbar, sind aber nicht ankreuzbar.
        foreach (var item in items.OfType<ReadableListItem>()) {
            if (item.Item is ColumnItem { RelationType: not RelationType.None }) {
                item.Enabled = false;
                item.QuickInfo = "Verlinkte Spalten können nicht einzigartig sein.";
            }
        }

        lbxKeyColumns.ItemAddRange(items);

        foreach (var thisColumn in uvd.KeyColumns) {
            if (thisColumn is { IsDisposed: false }) {
                lbxKeyColumns.Check(thisColumn.KeyName);
            }
        }

        return true;
    }

    // EditorEasy.InputItem setzt field während Clear/SetValuesToFormula auf null
    // (analog zum _item = null Pattern im TableScriptEditor).
    // In dieser Phase keine Change-Events feuern.
    private void lbxKeyColumns_ItemCheckedChanged(object? sender, System.EventArgs e) {
        if (InputItem is null) { return; }

        // EditCopy-Mode: das OutputItem ändert sich, weil es aus den
        // angekreuzten Spalten neu erzeugt wird.
        OnPropertyChanged("Columns");
    }

    private void txbFilter_TextChanged(object? sender, System.EventArgs e) => lbxKeyColumns.FilterText = txbFilter.Text;

    private void OnPropertyChanged(string propertyName) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

    #endregion
}