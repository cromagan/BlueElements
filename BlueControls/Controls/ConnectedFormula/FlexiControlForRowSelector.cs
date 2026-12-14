// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.ControlStrategies;
using BlueControls.Controls.ConnectedFormula;
using BlueControls.EventArgs;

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
        base.HandleChangesNow();
        if (IsDisposed) { return; }
        if (RowsInputChangedHandled && FilterInputChangedHandled) { return; }

        f.RemoveAllowed = true;

        DoInputFilter(FilterOutput.Table, true);
        RowsInputChangedHandled = true;

        f.ListItems ??= [];
        var ex = f.ListItems.ToList();

        #region Zeilen erzeugen

        if (FilterInput?.Rows is not { } rows) { return; }

        foreach (var thisR in rows) {
            if (f.ListItems.GetByKey(thisR.KeyName) is not { } existing) {
                var tmpQuickInfo = thisR.ReplaceVariables(_showformat, true, null);
                f.ListItems.Add(ItemOf(tmpQuickInfo, thisR.KeyName));
            } else {
                ex.Remove(existing);
            }
        }

        #endregion

        #region Veraltete Zeilen entfernen

        foreach (var thisit in ex) {
            f.ListItems.Remove(thisit);
        }

        #endregion

        #region Nur eine Zeile? auswählen!

        // nicht vorher auf null setzen, um Blinki zu vermeiden
        if (f.ListItems.Count == 1) {
            f.Value = f.ListItems[0]?.KeyName ?? string.Empty;
        } else {
            var fh = this.GetSettings(FilterHash());

            if (!string.IsNullOrEmpty(fh) && f.ListItems.GetByKey(fh) is { } ali) {
                f.Value = ali.KeyName;
            }
        }

        f.DisabledReason = f.ListItems.Count < 2 ? "Keine Auswahl möglich." : string.Empty;

        #endregion

        #region  Prüfen ob die aktuelle Auswahl passt

        // am Ende auf null setzen, um Blinki zu vermeiden

        if (f.ListItems.GetByKey(f.Value) is null) {
            f.Value = string.Empty;
        }

        #endregion
    }

    private void Cb_ItemRemoved(object? sender, ListItemEventArgs e) {
        var fh = FilterHash();
        if (f.Value == e.Item.KeyName) {
            f.Value = string.Empty;
        }
        this.SettingsRemove(fh);
        //Invalidate_FilterOutput();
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
        var fh = FilterHash();
        var row = FilterInput?.Rows.GetByKey(f.Value);
        this.SetSetting(fh, row?.KeyName ?? string.Empty);

        if (row is null) {
            Invalidate_FilterOutput();
            return;
        }
        using var nfc = new FilterCollection(row, "FlexiControlRowSelector");

        _ = FilterOutput.Update(nfc, nfc.Coment);
    }

    #endregion
}
