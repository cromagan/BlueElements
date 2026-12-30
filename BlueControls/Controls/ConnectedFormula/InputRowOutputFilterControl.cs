// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.EventArgs;
using BlueTable.EventArgs;
using System.Collections.ObjectModel;
using System.Windows.Forms;

namespace BlueControls.Controls.ConnectedFormula;

internal class InputRowOutputFilterControl : GenericControlReciverSender, IContextMenu {

    #region Fields

    /// <summary>
    /// Obergrenze für die automatische Dubletten-Reparatur, wie bei RowCollection.UniqueRow.
    /// </summary>
    private const int MaxRepairRows = 10;

    private readonly bool _doppelteReparieren;
    private readonly string _filterwert;
    private readonly ColumnItem? _outputcolumn;
    private readonly FilterTypeRowInputItem _type;

    #endregion

    #region Constructors

    public InputRowOutputFilterControl(string filterwert, ColumnItem? outputcolumn, FilterTypeRowInputItem type, bool doppelteReparieren) : base(false, false, false) {
        _filterwert = filterwert;
        _outputcolumn = outputcolumn;
        _type = type;
        _doppelteReparieren = doppelteReparieren;
    }

    #endregion

    #region Properties

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool ContextMenuDefault { get; set; } = true;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public ReadOnlyCollection<ListItem>? CustomContextMenuItems { get; set; }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string ErrorText { get; init; } = string.Empty;

    #endregion

    #region Methods

    public List<ListItem>? GetContextMenuItems(object? hotItem) {
        var items = new List<ListItem>();

        var filterText = hotItem as string ?? string.Empty;

        if (_outputcolumn is not null) {
            items.Add(ItemOf("Filterwert kopieren", "Filterwert kopieren", ContextMenu_Copy, !string.IsNullOrEmpty(filterText)));
        }
        return items;
    }

    public override void Invalidate_FilterInput() {
        base.Invalidate_FilterInput();
        HandleChangesNow();
    }

    protected override void DrawControl(Graphics gr, States state) {
        if (IsDisposed) { return; }
        base.DrawControl(gr, state);

        string txt;

        var qi = QuickImage.Get(ImageCode.Trichter);

        if (FilterOutput.Count == 0) {
            txt = string.IsNullOrEmpty(ErrorText) ? "Kein Filter" : ErrorText;

            qi = null;
        } else if (!FilterOutput.IsOk()) {
            txt = FilterOutput.ErrorReason();

            qi = QuickImage.Get(ImageCode.Warnung);
        } else {
            if (!string.IsNullOrEmpty(ErrorText) && FilterOutput.HasAlwaysFalse()) {
                txt = ErrorText;
                qi = null;
            } else {
                txt = FilterOutput.ReadableText();
            }
        }

        Skin.Draw_Back_Transparent(gr, DisplayRectangle, this);
        Skin.Draw_FormatedText(gr, txt, qi, Alignment.Top_Left, DisplayRectangle, Design.Caption, States.Standard, null, false, false);
    }

    protected override void HandleChangesNow() {
        if (IsDisposed || Disposing) { return; }
        if (RowsInputChangedHandled && FilterInputChangedHandled) { return; }
        if (InvokeRequired) {
            try {
                BeginInvoke(new Action(HandleChangesNow));
            } catch (InvalidOperationException) when (!IsHandleCreated || Disposing || IsDisposed) { }
            return;
        }

        DoInputFilter(null, false);
        base.HandleChangesNow();
        RowsInputChangedHandled = true;

        //if (FilterInput is null) { return; }

        var lastInputRow = FilterInput?.RowSingleOrNull;

        if (_outputcolumn is null) {
            //if (_standard_bei_keiner_Eingabe == FlexiFilterDefaultOutput.Nichts_Anzeigen) {
            _ = FilterOutput.Update(new FilterItem(FilterInput?.Table, "IO"), string.Empty);
            //} else {
            //    this.Invalidate_FilterOutput();
            //}
            return;
        }

        string? va;
        if (lastInputRow is not null) {
            var feedback = lastInputRow.CheckRow().PrepareFormulaFeedback;
            if (feedback.Failed || lastInputRow.IsDisposed || FilterInput?.RowSingleOrNull != lastInputRow) {
                _ = FilterOutput.Update(new FilterItem(_outputcolumn.Table, "IO"), string.Empty);
                return;
            }
            va = lastInputRow.ReplaceVariables(_filterwert, true, feedback.Variables);
        } else {
            if (FilterInput is not null) {
                _ = FilterOutput.Update(new FilterItem(_outputcolumn.Table, "IO"), string.Empty);
                return;
            }
            va = _filterwert;
        }

        if (va.Contains('~')) {
            _ = FilterOutput.Update(new FilterItem(_outputcolumn.Table, "IO2"), string.Empty);
            return;
        }

        //if (string.IsNullOrEmpty(va) && _standard_bei_keiner_Eingabe == FlexiFilterDefaultOutput.Nichts_Anzeigen) {
        //    _ = FilterOutput.Update(new FilterItem(_outputcolumn?.Table, "IO2"), string.Empty);
        //    return;
        //}

        FilterItem? f;

        switch (_type) {
            case FilterTypeRowInputItem.Ist_schreibungsneutral:
                f = new FilterItem(_outputcolumn, FilterType.Istgleich_GroßKleinEgal, va);
                break;

            case FilterTypeRowInputItem.Ist_genau:
                f = new FilterItem(_outputcolumn, FilterType.Istgleich, va);
                break;

            case FilterTypeRowInputItem.Ist_eines_der_Wörter_schreibungsneutral:
                var list = va.AllWords().SortedDistinctList();
                f = new FilterItem(_outputcolumn, FilterType.Istgleich_ODER_GroßKleinEgal, list);
                break;

            case FilterTypeRowInputItem.Ist_nicht:
                f = new FilterItem(_outputcolumn, FilterType.Ungleich_MultiRowIgnorieren, va);
                break;

            default:
                f = new FilterItem(_outputcolumn.Table, "IO3");
                break;
        }

        if (FilterOutput.Update(f, string.Empty).Length != 0 || !_doppelteReparieren) { return; }

        if (_type is not (FilterTypeRowInputItem.Ist_schreibungsneutral or FilterTypeRowInputItem.Ist_genau)) { return; }

        if (_outputcolumn?.Table is not { IsDisposed: false } tb) { return; }
        if (FilterOutput.Table != tb || !FilterOutput.IsOk()) { return; }

        if (FilterOutput.EnsureRowsCalculated(false, out var rows).IsFailed || rows.Count is < 2 or > MaxRepairRows) { return; }

        bool StillCurrent() => !IsDisposed && !Disposing && FilterInputChangedHandled && RowsInputChangedHandled &&
                               (lastInputRow is null ? FilterInput is null : !lastInputRow.IsDisposed && FilterInput?.RowSingleOrNull == lastInputRow) &&
                               FilterOutput.Table == tb && FilterOutput.Count == 1 && FilterOutput.Exists(f) && ReferenceEquals(rows, FilterOutput.Rows);

        if (!StillCurrent() || tb.Row.Combine(rows, ChangeFlags.UserCommand).IsFailed || !StillCurrent()) { return; }
        if (tb.Row.RemoveYoungest(rows, true, ChangeFlags.UserCommand, "Duplikate der Ausgabe-Spalte reduziert").IsFailed) { return; }

        if (FilterOutput.EnsureRowsCalculated(false, out var remaining).IsFailed || remaining.Count >= rows.Count) { return; }

        // Zeilen haben sich geändert: Filterinhalt neu melden, damit die
        // Kind-Controls ihre Eingangs-Zeile neu auflösen.
        Invalidate_FilterOutput();
        _ = FilterOutput.Update(f, string.Empty);
    }

    protected override void OnCreateControl() {
        base.OnCreateControl();
        HandleChangesNow(); // Wenn keine Input-Rows da sind
    }

    protected override void OnMouseDown(MouseEventArgs e) {
        base.OnMouseDown(e);
        Text = FilterOutput.ReadableText();
    }

    protected override void OnMouseUp(MouseEventArgs e) {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Right) {
            if (_outputcolumn is null) { return; }
            var filterText = FilterCollection.InitValue(_outputcolumn, true, true, [.. FilterOutput]);

            ((IContextMenu)this).ContextMenuShow(filterText);
        }
    }

    protected override void TableInput_CellValueChanged(object? sender, CellEventArgs e) {
        if (FilterInput?.RowSingleOrNull == e.Row) {
            Invalidate_FilterInput();
        }
    }

    protected override void TableInput_RowChecked(object? sender, RowPrepareFormulaEventArgs e) {
        if (FilterInput?.RowSingleOrNull == e.Row) {
            Invalidate_FilterInput();
        }
    }

    private void ContextMenu_Copy(object? sender, ContextMenuEventArgs e) {
        var filterText = e.HotItem as string ?? string.Empty;

        if (string.IsNullOrEmpty(filterText)) {
            QuickNote.Show(NoteSymbols.Critical, "Fehlgeschlagen");
        } else if (CopytoClipboard(filterText)) {
            QuickNote.Show(NoteSymbols.Ok, "Kopiert");
        } else {
            QuickNote.Show(NoteSymbols.Critical, "Fehlgeschlagen");
        }
    }

    #endregion
}
