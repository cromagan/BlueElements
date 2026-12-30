// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.ControlStrategies;
using BlueControls.Controls.ConnectedFormula;
using BlueControls.EventArgs;
using BlueTable.EventArgs;
using System.Collections.ObjectModel;

namespace BlueControls.Controls;

public partial class FlexiControlForRowSelector : GenericControlReciverSender, IHasSettings {

    #region Fields

    private readonly string _showformat;

    #endregion

    #region Constructors

    public FlexiControlForRowSelector(Table? table, string caption, string showFormat) : base(false, false, false) {
        InitializeComponent();
        f.CaptionPosition = CaptionPosition.Über_dem_Feld;
        f.ControlStrategy = ComboBoxControlStrategy.ClassId;

        f.Caption = string.IsNullOrEmpty(caption) ? "Wählen:" : caption;
        _showformat = showFormat;

        if (string.IsNullOrEmpty(_showformat) && table is { Column.Count: > 0 } && table.Column.First is { IsDisposed: false } fc) {
            _showformat = "~" + fc.KeyName + "~";
        }
    }

    #endregion

    #region Properties

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public CaptionPosition CaptionPosition { get => f.CaptionPosition; internal init => f.CaptionPosition = value; }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string ControlStrategy { get => f.ControlStrategy; internal init => f.ControlStrategy = value; }
    public List<string> Settings { get; } = [];
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool SettingsLoaded { get; set; }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string SettingsManualFilename { get; set; } = string.Empty;
    public bool UsesSettings => true;

    #endregion

    #region Methods

    protected override void Dispose(bool disposing) {
        if (disposing) {
            f.ItemRemoved -= Cb_ItemRemoved;
            Tag = null;
        }

        base.Dispose(disposing);
    }

    protected override void HandleChangesNow() {
        if (IsDisposed || Disposing || RowsInputChangedHandled && FilterInputChangedHandled) { return; }

        DoInputFilter(FilterOutput.Table, true);
        base.HandleChangesNow();
        RowsInputChangedHandled = true;

        var rows = ReadOnlyCollection<RowItem>.Empty;
        var load = FilterInput?.EnsureRowsCalculated(false, out rows);
        if (IsDisposed || Disposing || !RowsInputChangedHandled || !FilterInputChangedHandled) { return; }
        if (load is not { IsSuccessful: true }) {
            f.ListItems = [];
            f.DisabledReason = load?.FailedReason ?? "Keine Auswahl möglich.";
            f.Value = string.Empty;
            Invalidate_FilterOutput();
            return;
        }

        var items = ItemsForRows(rows);
        if (IsDisposed || Disposing || !RowsInputChangedHandled || !FilterInputChangedHandled) { return; }
        f.ListItems = items;

        #region Einzelne Zeile oder gespeicherte Auswahl übernehmen

        // Die Auswahl erst nach dem Listenwechsel ändern, damit die Anzeige nicht flackert.
        if (items.Count == 1) {
            f.Value = items[0].KeyName;
        } else if (items.Count > 1 && FilterHash() is { Length: > 0 } hash &&
                   items.GetByKey(this.GetSettings(hash)) is { } ali) {
            f.Value = ali.KeyName;
        }

        f.DisabledReason = items.Count < 2 ? "Keine Auswahl möglich." : string.Empty;

        #endregion

        #region Aktuelle Auswahl prüfen

        // Nur eine ungültig gewordene Auswahl leeren.
        if (items.GetByKey(f.Value) is null) { f.Value = string.Empty; }

        #endregion
    }

    protected override void TableInput_CellValueChanged(object? sender, CellEventArgs e) {
        if (_showformat.Contains(e.Column.KeyName, StringComparison.OrdinalIgnoreCase)) { RefreshLabels(e.Row); }
    }

    protected override void TableInput_Loaded(object? sender, System.EventArgs e) => RefreshLabels(null);

    private void RefreshLabels(RowItem? changed) {
        if (Disposing || IsDisposed || changed is { IsDisposed: true }) { return; }
        if (InvokeRequired) {
            try {
                BeginInvoke(new Action<RowItem?>(RefreshLabels), changed);
            } catch (InvalidOperationException) when (!IsHandleCreated || Disposing || IsDisposed) { }
            return;
        }
        if (TableInput is not { IsDisposed: false } tb || f.ListItems is not { Count: > 0 } items) { return; }
        if (changed is not null && changed.Table != tb) { return; }

        List<ListItem>? updated = null;
        for (var i = 0; i < items.Count; i++) {
            var item = items[i];
            if (changed is not null && changed.KeyName != item.KeyName) { continue; }
            var row = changed ?? tb.Row.GetByKey(item.KeyName);
            if (row is not { IsDisposed: false }) { continue; }
            var text = row.ReplaceVariables(_showformat, true, null);
            if (item is not TextListItem current || current.Text != text) {
                updated ??= [.. items];
                updated[i] = ItemOf(text, item.KeyName);
            }
            if (changed is not null) { break; }
        }
        if (updated is not null && !Disposing && !IsDisposed && TableInput == tb && f.ListItems == items) { f.ListItems = updated; }
    }

    private List<ListItem> ItemsForRows(ReadOnlyCollection<RowItem> rows) {
        if (f.ListItems is { } current && current.Count == rows.Count) {
            var i = 0;
            while (i < rows.Count && current[i].KeyName == rows[i].KeyName) { i++; }
            if (i == rows.Count) { return current; }
        }

        var items = new List<ListItem>(rows.Count);
        if (rows.Count == 0) { return items; }
        HashSet<string>? missing = null;
        if (f.ListItems is { Count: > 0 } existing) {
            // Vorhandene Einträge in ihrer Reihenfolge behalten und veraltete auslassen.
            missing = new HashSet<string>(rows.Count, StringComparer.Ordinal);
            for (var i = 0; i < rows.Count; i++) { missing.Add(rows[i].KeyName); }
            for (var i = 0; i < existing.Count; i++) {
                if (missing.Remove(existing[i].KeyName)) { items.Add(existing[i]); }
            }
            if (missing.Count == 0 && items.Count == existing.Count) { return existing; }
        }

        foreach (var row in rows) {
            if (missing is not null && !missing.Contains(row.KeyName)) { continue; }
            items.Add(ItemOf(row.ReplaceVariables(_showformat, true, null), row.KeyName));
        }
        return items;
    }

    private void Cb_ItemRemoved(object? sender, ListItemEventArgs e) {
        var fh = FilterHash();
        if (f.Value == e.Item.KeyName) {
            f.Value = string.Empty;
        }
        if (fh.Length > 0) { this.SettingsRemove(fh); }
        // Der Wertwechsel aktualisiert den Ausgangsfilter.
    }

    private void F_NavigateToNext(object? sender, NavigationDirectionEventArgs e) => NextControl(e.Direction);

    /// <summary>
    /// Reicht den Fokus an das werttragende Control der Strategie weiter.
    /// </summary>
    protected override void FocusInput() {
        if (f.Strategy.Control is { CanFocus: true }) {
            f.Strategy.Focus();
            return;
        }
        base.FocusInput();
    }

    private void F_ValueChanged(object sender, System.EventArgs e) {
        if (f.ListItems is not { Count: > 0 } || !FilterInputChangedHandled || !RowsInputChangedHandled ||
            FilterInput is not { IsDisposed: false } input || input.EnsureRowsCalculated(false, out var rows).IsFailed) {
            Invalidate_FilterOutput();
            return;
        }

        var row = rows.GetByKey(f.Value);
        var fh = FilterHash();
        var key = row?.KeyName ?? string.Empty;
        if (fh.Length > 0 && this.GetSettings(fh) != key) { this.SetSetting(fh, key); }

        if (row is not { IsDisposed: false } || f.Value != key || FilterInput != input ||
            !FilterInputChangedHandled || !RowsInputChangedHandled || !ReferenceEquals(rows, input.Rows)) {
            Invalidate_FilterOutput();
            return;
        }
        if (FilterOutput.IsForRow(row)) { return; }

        using var nfc = new FilterCollection(row, "FlexiControlRowSelector");
        if (FilterOutput.Update(nfc, nfc.Coment).Length > 0) { Invalidate_FilterOutput(); }
    }

    #endregion
}
