// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.Editoren;
using BlueControls.EventArgs;
using BlueTable.Interfaces;

namespace BlueTable.Editoren;

public partial class FilterCollectionEditor : EditorEasy, IHasTable {

    #region Constructors

    public FilterCollectionEditor() {
        InitializeComponent();
        lstFilterItems.AddClicked += LstFilterItems_AddClicked;
    }

    #endregion

    #region Properties

    public override Type? EditorFor => typeof(FilterCollection);
    public override EditorMode SupportedModes => EditorMode.EditItem;
    public Table? Table { get; private set; }

    #endregion

    #region Methods

    protected override void OnLeave(System.EventArgs e) {
        base.OnLeave(e);

        // Beim Verlassen (z. B. Klick auf OK des Host-Dialogs) die noch nicht
        // übernommene Bearbeitung des Detail-Editors zurückschreiben.
        WriteCurrentFilterBack();
    }

    public override void Clear() {
        lstFilterItems.ItemClear();
        filterItemEditor.InputItem = null;
        Table = null;
    }

    public override object? CreateNewItem() {
        WriteCurrentFilterBack();
        return InputItem;
    }

    protected override void InitializeComponentDefaultValues() { }

    protected override void SetEnabledState(bool enabled) {
        base.SetEnabledState(enabled);
        lstFilterItems.AddAllowed = enabled ? AddType.Suggestions : AddType.None;
        lstFilterItems.RemoveAllowed = enabled;
        filterItemEditor.Mode = enabled ? EditorMode.EditCopy : EditorMode.OnlyShow;
    }

    protected override bool SetValuesToFormula(object? toEdit) {
        if (toEdit is not FilterCollection fc) { return false; }

        Table = fc.Table;
        UpdateFilterList(fc);
        return true;
    }

    private void LstFilterItems_AddClicked(object? sender, AddItemEventArgs e) {
        WriteCurrentFilterBack();
        if (InputItem is not FilterCollection fc) { return; }
        if (Table is not { IsDisposed: false } tb) { return; }

        // Immer-falsch-Platzhalter: trifft auf keine Zeile zu, bis der Detail-Editor einen echten Filter daraus macht.
        var newFi = new FilterItem(tb, "Neuer Filter");
        if (!fc.Add(newFi).IsSuccessful) { return; }

        lstFilterItems.AddAndCheck(ItemOf(newFi, newFi.KeyName));
        filterItemEditor.InputItem = newFi;
        e.Cancel = true;
    }

    private FilterItem? GetSelectedFilter() {
        if (lstFilterItems.CheckedItems.Count != 1) { return null; }
        return (lstFilterItems.CheckedItems[0] as ReadableListItem)?.Item as FilterItem;
    }

    private void lstFilterItems_ItemClicked(object sender, ListItemEventArgs e) {
        WriteCurrentFilterBack();

        filterItemEditor.InputItem = GetSelectedFilter();
    }

    private void lstFilterItems_RemoveClicked(object sender, ListItemEventArgs e) {
        if (InputItem is not FilterCollection fc) { return; }
        if (e.Item is not ReadableListItem rli) { return; }
        if (rli.Item is not FilterItem fi) { return; }

        // Den entfernten Filter aus dem Detail-Editor nehmen, sonst schreibt der Write-back ihn zurück.
        if (ReferenceEquals(filterItemEditor.InputItem, fi)) { filterItemEditor.InputItem = null; }

        _ = fc.Remove(fi);
    }

    private void SelectFilter(FilterItem? fi) {
        if (fi is null) { return; }

        for (var i = 0; i < lstFilterItems.ItemCount; i++) {
            if (lstFilterItems[i] is ReadableListItem rli && ReferenceEquals(rli.Item, fi)) {
                lstFilterItems.Check(rli.KeyName);
                return;
            }
        }
    }

    private void UpdateFilterList(FilterCollection fc) {
        lstFilterItems.ItemClear();
        var items = new List<ListItem>(fc.Count);
        foreach (var fi in fc) { items.Add(ItemOf(fi, fi.KeyName)); }
        lstFilterItems.ItemAddRange(items);
    }

    private void WriteCurrentFilterBack() {
        if (InputItem is not FilterCollection fc) { return; }
        if (filterItemEditor.InputItem is not FilterItem oldFi) { return; }
        if (((IIsEditor)filterItemEditor).OutputItem is not FilterItem editedFi) { return; }

        if (editedFi.Equals(oldFi)) { return; }

        // Erst übernehmen, dann ersetzen: Schlägt das Übernehmen fehl (Duplikat), bleibt der Bestand unverändert.
        if (!fc.Add(editedFi).IsSuccessful) { return; }
        fc.Remove(oldFi);

        UpdateFilterList(fc);
        SelectFilter(editedFi);
    }

    #endregion
}