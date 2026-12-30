// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.Controls.ConnectedFormula;
using BlueControls.ControlStrategies;
using BlueControls.Designer_Support;
using BlueControls.EventArgs;
using BlueControls.Renderer;
using BlueControls.TableElements;
using BlueTable.EventArgs;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace BlueControls.Controls;

[Designer(typeof(BasicDesigner))]
public partial class FlexiControlForCell : GenericControlReciver, IAutoNext {

    #region Fields

    private ColumnItem? _column;
    private (ColumnItem? Column, bool Admin, bool TableAdmin) _style;

    private string _columnKey;
    private RowItem? _lastrow;
    private int _readingCell;
    private string _displayedValue = string.Empty;
    private CancellationTokenSource? _markerCancellation;

    #endregion

    #region Constructors

    /// <summary>
    /// Für den Designer
    /// </summary>
    public FlexiControlForCell() : this(string.Empty, CaptionPosition.Über_dem_Feld, NoneControlStrategy.ClassId) { }

    public FlexiControlForCell(string columnKey, CaptionPosition captionPosition, string strategy) : base(false, false, false) {
        // Dieser Aufruf ist für den Designer erforderlich.
        InitializeComponent();
        // Spalte und Eingabestrategie des Feldes vorbereiten.
        Size = new Size(300, 300);
        f.ShowInfoWhenDisabled = true;
        f.CaptionPosition = captionPosition;
        f.ControlStrategy = strategy;
        _columnKey = columnKey;
    }

    #endregion

    #region Properties

    [DefaultValue(false)]
    public bool AutoNext { get; init; }

    public string Caption {
        get {
            if (Column is { } column) {
                return column.ReadableText() + ":";
            }

            if (!string.IsNullOrEmpty(_columnKey)) {
                return _columnKey + ":";
            }

            return "[?]";
        }
    }

    [DefaultValue(CaptionPosition.Über_dem_Feld)]
    public CaptionPosition CaptionPosition { get => f?.CaptionPosition ?? CaptionPosition.Über_dem_Feld; set => f?.CaptionPosition = value; }

    public ColumnItem? Column {
        get {
            if (TableInput is not { IsDisposed: false } tb) { return null; }
            if (_column is not { IsDisposed: false } || _column.Table != tb) { _column = tb.Column[_columnKey]; }
            return _column;
        }
    }

    [DefaultValue("")]
    public string ColumnKey {
        get => _columnKey;
        set {
            if (_columnKey == value) { return; }
            _columnKey = value;
            Invalidate_CachedColumn();
            Invalidate_RowsInput();
        }
    }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string ControlStrategy { get => f.ControlStrategy; set => f.ControlStrategy = value; }

    /// <summary>
    /// Parameter der strategie-spezifischen Werte der ControlStrategie als Json.
    /// </summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public JsonObject ControlStrategyParameter { get => f.ControlStrategyParameter; set => f.ControlStrategyParameter = value; }

    [DefaultValue(-1)]
    public int ControlX {
        get => f.ControlX;
        set => f.ControlX = value;
    }

    public string Value => f.Value;

    #endregion

    #region Methods

    internal static void UpdateVisibleFields(ConnectedFormulaView view) {
        foreach (var child in view.Childs.ToArray()) {
            if (view.IsDisposed || view.Disposing || !view.Visible) { return; }
            if (child is FlexiControlForCell { IsDisposed: false, Disposing: false, Visible: true, IsHandleCreated: true } field &&
                field.Parent == view && field._readingCell == 0 && field.Parents.Count == 1 && field.Parents[0] == view) {
                field.HandleChangesNow();
            }
        }
    }

    public void StyleFromColumn(ColumnItem? frontcolumn, ColumnItem? backcolumn) {
        _style = default;
        f.BeginUpdate();
        try {
            if (backcolumn is { IsDisposed: false } && frontcolumn is { IsDisposed: false }) {
                // Front Column
                f.QuickInfo = RowTableElement.QuickInfoText(frontcolumn, string.Empty);
                f.CustomVocabulary = frontcolumn.Table?.DictionaryWordSet;

                var r = TableView.RendererOf(frontcolumn, Win11);
                f.Suffix = r switch {
                    TextOneLineRenderer rol => rol.Suffix,
                    NumberRenderer rn => rn.Suffix,
                    _ => string.Empty
                };
                f.OpticalReplace = r switch {
                    ImageAndTextRenderer iat => iat.Text_ersetzen,
                    _ => System.Collections.ObjectModel.ReadOnlyCollection<string>.Empty
                };

                // Back Column
                f.ListItems = ItemsOf(backcolumn, null, 10000, r);
                f.TextInputAllowed = backcolumn.EditableWithTextInput;
                f.RaiseChangeDelay = backcolumn.HasAutoRepair ? 10 : 1;
                f.GetStyleFrom(backcolumn);

                // Mehrfachauswahl erzeugt CR-getrennte Werte — nur erlaubt,
                // wenn die Spalte mehrzeilige Werte fassen kann.
                f.CheckBehavior = backcolumn.MultiLine ? CheckBehavior.MultiSelection : CheckBehavior.SingleSelection;

                // Undo-Historie existiert nur, wenn der Zellinhalt gespeichert wird.
                // CanBeChangedByRules regelt nur Skripte/Regeln und ist hier kein Kriterium.
                List<ListItem>? contextMenu = null;
                if (backcolumn.SaveContent && IsAdministrator()) {
                    (contextMenu ??= []).Add(ItemOf("Vorherigen Inhalt wiederherstellen", QuickImage.Get(ImageCode.Undo, IContextMenu.IconSize), Contextmenu_RestorePreviousContent, true, string.Empty));
                }

                if (backcolumn.Table is { IsDisposed: false } tbl && tbl.IsAdministrator()) {
                    (contextMenu ??= []).Add(ItemOf("Spalteneigenschaften bearbeiten", QuickImage.Get(ImageCode.Spalte, IContextMenu.IconSize, ImageCode.Stift), Contextmenu_EditColumnProperties, true));
                }

                f.CustomContextMenuItems = contextMenu?.AsReadOnly();
            } else {
                f.ListItems = null;
                f.RaiseChangeDelay = 1;
            }

            f.Caption = Caption;
        } finally {
            f.EndUpdate();
        }
    }

    /// <summary>
    /// Verwendete Ressourcen bereinigen.
    /// </summary>
    /// <param name="disposing">True, wenn verwaltete Ressourcen gelöscht werden sollen; andernfalls False.</param>
    protected override void Dispose(bool disposing) {
        if (disposing) {
            Interlocked.Exchange(ref _markerCancellation, null)?.Cancel();
            f.Dispose();
            components?.Dispose();
            // Der Marker bleibt beim Verwerfen beendet.
        }

        base.Dispose(disposing);
    }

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

    protected override void HandleChangesNow() {
        if (IsDisposed) { return; }
        if (RowsInputChangedHandled && FilterInputChangedHandled) { return; }

        DoInputFilter(null, false);
        base.HandleChangesNow(); // Erst nach DoInputFilter - so kann die InputTabelle befüllt werden.
        RowsInputChangedHandled = true;
        _readingCell++;
        try {
            _lastrow = RowSingleOrNull();
            _column = Column;

            if (_lastrow is not null) { StyleFromColumn(_column, _lastrow); }
            SetValueFromCell(_column, _lastrow);
            CheckEnabledState(_column, _lastrow);
            if (!f.Allinitialized && f.Visible && f.IsHandleCreated) { f.CreateSubControls(); }
        } finally {
            _readingCell--;
        }

        RestartMarker();
        if (_lastrow?.CheckRow() is { } rce) {
            TableInput_RowChecked(this, rce);
        }
    }

    protected override void OnVisibleChanged(System.EventArgs e) {
        base.OnVisibleChanged(e);
        if (IsHandleCreated && Visible && !IsDisposed && !Disposing && Parent is ConnectedFormulaView { FilterOutput.Count: > 0 }) {
            HandleChangesNow();
        }
    }

    protected override void TableInput_CellValueChanged(object? sender, CellEventArgs e) {
        if (Disposing || IsDisposed || e.Row != _lastrow) { return; }
        if (e.Column != _column && e.Column != e.Column.Table?.Column.SysLocked) { return; }

        if (InvokeRequired) {
            // Der schreibende Thread darf beim Schließen nicht auf das Fenster warten.
            try {
                BeginInvoke(new EventHandler<CellEventArgs>(TableInput_CellValueChanged), sender, e);
            } catch (InvalidOperationException) when (!IsHandleCreated || Disposing || IsDisposed) { }
            return;
        }

        if (e.Column == _column) {
            SetValueFromCell(_column, e.Row);
            RestartMarker();
        }
        CheckEnabledState(_column, e.Row);
    }

    protected override void TableInput_ColumnFragmentChanged(object? sender, FragmentChangedEventArgs e) {
        if (IsDisposed || Disposing || e.SourceKey != _column?.KeyName && !string.Equals(e.SourceKey, _columnKey, StringComparison.OrdinalIgnoreCase)) { return; }
        if (InvokeRequired) {
            try {
                BeginInvoke(new EventHandler<FragmentChangedEventArgs>(TableInput_ColumnFragmentChanged), sender, e);
            } catch (InvalidOperationException) when (!IsHandleCreated || Disposing || IsDisposed) { }
            return;
        }

        Invalidate_CachedColumn();
        Invalidate_FilterInput();
    }

    protected override void TableInput_Loaded(object? sender, System.EventArgs e) {
        if (Disposing || IsDisposed) { return; }
        if (InvokeRequired) {
            try {
                BeginInvoke(new EventHandler(TableInput_Loaded), sender, e);
            } catch (InvalidOperationException) when (!IsHandleCreated || Disposing || IsDisposed) { }
            return;
        }

        Invalidate_CachedColumn();
        Invalidate_RowsInput();
    }

    protected override void TableInput_RowChecked(object? sender, RowPrepareFormulaEventArgs e) {
        if (Disposing || IsDisposed || !FilterInputChangedHandled || !RowsInputChangedHandled || e.Row != _lastrow) { return; }

        if (InvokeRequired) {
            try {
                BeginInvoke(new EventHandler<RowPrepareFormulaEventArgs>(TableInput_RowChecked), sender, e);
            } catch (InvalidOperationException) when (!IsHandleCreated || Disposing || IsDisposed) { }
            return;
        }

        if (e.ColumnsWithErrors is not { Count: > 0 } errors || _column is null) {
            f.InfoText = string.Empty;
            return;
        }

        System.Text.StringBuilder? sb = null;
        foreach (var thisString in errors) {
            var sep = thisString.IndexOf('|');
            if (sep < 0 || !thisString.AsSpan(0, sep).Equals(_column.KeyName, StringComparison.OrdinalIgnoreCase)) { continue; }
            sb ??= new System.Text.StringBuilder();
            if (sb.Length > 0) { sb.Append("<br><hr><br>"); }
            sb.Append(thisString.AsSpan(sep + 1));
        }
        f.InfoText = sb?.ToString() ?? string.Empty;
    }

    private async Task ActivateMarker(RowItem row, ColumnItem col) {
        // Nur der zugehörige Lauf gibt seine Abbruchquelle frei.
        using var cts = new CancellationTokenSource();
        _markerCancellation = cts;
        try {
            // Änderungen derselben UI-Aktualisierung zusammenfassen.
            await Task.Yield();
            cts.Token.ThrowIfCancellationRequested();
            var ownWord = row.CellFirstString();
            if (ownWord.Length == 0 || f.Value.Length == 0) {
                await f.HighlightWordsAsync([], string.Empty, cts.Token);
                return;
            }

            List<string> ReadNames() {
                var entries = col.GetCellContentsSortedByLength();
                cts.Token.ThrowIfCancellationRequested();
                var names = new List<string>(entries.Count);
                foreach (var entry in entries) { names.Add(entry.value); }
                return names;
            }

            var names = await Task.Run(ReadNames, cts.Token);
            if (cts.IsCancellationRequested || IsDisposed || row != _lastrow || row.IsDisposed || col.IsDisposed) { return; }
            await f.HighlightWordsAsync(names, ownWord, cts.Token);
        } catch (OperationCanceledException) when (cts.IsCancellationRequested) {
            // Ein neuer Text oder eine andere Zeile hat Vorrang.
        } catch (Exception ex) {
            Develop.DebugPrint("Marker Fehler: " + ex.Message);
        } finally {
            Interlocked.CompareExchange(ref _markerCancellation, null, cts);
        }
    }

    private void CheckEnabledState(ColumnItem? column, RowItem? row) {
        if (Parent is null) {
            f.DisabledReason = "Kein Bezug zu einem Formular.";
            return;
        }

        if (column is not { IsDisposed: false, Table: { IsDisposed: false } table }) {
            f.DisabledReason = "Kein Bezug zu einer Spalte.";
            return;
        }

        if (row is not { IsDisposed: false }) {
            f.DisabledReason = "Kein Bezug zu einer Zelle.";
            return;
        }

        if (row.Table != table) {
            f.DisabledReason = "Interner Fehler. Admin verständigen.";
            return;
        }

        // PowerEdit umgeht Zell- und Zeilensperren, die Tabellensperre bleibt wirksam.
        if (table.PowerEdit) {
            f.DisabledReason = table.IsGenericEditable(false);
            return;
        }

        var chunk = row.ChunkValue;
        if (chunk is { Length: > 0 } && column.RelationType != RelationType.CellValues && Parent is ConnectedFormulaView view) {
            var reason = TableView.CellPermissionError(table, column, row, chunk);
            f.DisabledReason = reason.Length > 0 ? reason : view.ChunkErrorForDisplay(table, row, chunk);
        } else {
            f.DisabledReason = TableView.IsCellEditable(column, row, chunk);
        }
    }

    private void Contextmenu_RestorePreviousContent(object? sender, ContextMenuEventArgs e) {
        if (_column is not { IsDisposed: false } column) { return; }
        if (_lastrow is not { IsDisposed: false } row) { return; }
        if (TableViewForm.EditableErrorMessage(row.Table, row)) { return; }
        TableView.DoUndo(column, row);
    }

    private void Contextmenu_EditColumnProperties(object? sender, ContextMenuEventArgs e) {
        if (_column is not { IsDisposed: false } column) { return; }
        TableView.EditColumnProperties(column, _lastrow is { IsDisposed: false } row ? row : null, null);
    }

    private void F_ControlAdded(object? sender, ControlEventArgs e) {
        if (e.Control is TextBox textBox) {
            textBox.TextChanged += TextBox_TextChanged;
        }
        if (_readingCell > 0) { return; }
        RowsInputChangedHandled = false;
        if (!IsUpdating) { Invalidate(); }
    }

    private void F_ControlRemoved(object? sender, ControlEventArgs e) {
        if (e.Control is TextBox textBox) {
            textBox.TextChanged -= TextBox_TextChanged;
        }
    }

    private void F_EnabledChanged(object? sender, System.EventArgs e) {
        RestartMarker();
    }

    private void F_NavigateToNext(object? sender, NavigationDirectionEventArgs e) {
        if (AutoNext) { NextControl(e.Direction); }
    }

    private void F_ValueChanged(object? sender, System.EventArgs e) => ValueToCell();

    private void F_VisibleChanged(object? sender, System.EventArgs e) {
        RestartMarker();
    }

    private void Invalidate_CachedColumn() {
        _column = null;
        _style = default;
    }

    private void RestartMarker() {
        // Steuerelemente nur auf dem UI-Thread lesen.
        Interlocked.Exchange(ref _markerCancellation, null)?.Cancel();
        if (IsDisposed || Disposing || _readingCell > 0 || !Visible || !Enabled) { return; }
        if (!FilterInputChangedHandled || !RowsInputChangedHandled) { return; }
        if (_column is not { IsDisposed: false, Relationship_to_First: true } || !f.Strategy.SupportsWordHighlighting) { return; }
        if (_lastrow is not { IsDisposed: false } row || TableInput?.Column.First is not { IsDisposed: false } col) { return; }
        _ = ActivateMarker(row, col);
    }

    private void SetValueFromCell(ColumnItem? column, RowItem? row) {
        if (IsDisposed || Disposing) { return; }

        // Das Befüllen löst ValueChanged aus und darf nie in die Tabelle zurückschreiben.
        _readingCell++;
        try {
            if (column is not { IsDisposed: false } || row is not { IsDisposed: false }) {
                _displayedValue = string.Empty;
                f.Value = string.Empty;
                f.InfoText = string.Empty;
                return;
            }

            _displayedValue = row.CellGetString(column);
            f.Value = _displayedValue;
        } finally {
            _readingCell--;
        }
    }

    private void StyleFromColumn(ColumnItem? column, RowItem row) {
        if (column is { IsDisposed: false, RelationType: RelationType.None, ShowValuesOfOtherCellsInDropdown: false, Table: { IsDisposed: false } tb }) {
            var style = (column, IsAdministrator(), tb.IsAdministrator());
            if (_style == style) {
                f.CustomVocabulary = tb.DictionaryWordSet;
                return;
            }

            StyleFromColumn(column, column);
            _style = style;
            return;
        }

        var realColumn = column;

        if (column?.RelationType == RelationType.CellValues) {
            (realColumn, _, _, _) = row.LinkedCellData(column, true, false, false);
        }

        StyleFromColumn(column, realColumn);
    }

    private void TextBox_TextChanged(object? sender, System.EventArgs e) => RestartMarker();

    private void ValueToCell() {
        if (_readingCell != 0 || IsDisposed || Disposing || !f.Enabled) { return; } // Gesperrte Felder nur anzeigen.

        if (_column is not { IsDisposed: false, Table: { IsDisposed: false } tb } column) { return; }
        if (!FilterInputChangedHandled || !RowsInputChangedHandled) { return; }
        if (_lastrow is not { IsDisposed: false } row || row.Table != tb || row != FilterInput?.RowSingleOrNull) { return; }

        var oldVal = _displayedValue;
        var newValue = f.Value;
        if (oldVal == newValue) { return; }
        var view = Parent as ConnectedFormulaView;
        if (view is not null && Parents.Contains(view) && view.ShowingRow != row) {
            TableView.NotEditableInfo("Die Eingangszeile wurde gewechselt. Eingabe nicht gespeichert.");
            return;
        }

        // Rechte und Chunk-Sperren können sich seit der Anzeige geändert haben.
        var chunk = row.ChunkValue;
        var target = column == tb.Column.ChunkValueColumn ? column.AutoCorrect(newValue, true) : chunk;
        var error = tb.PowerEdit ? tb.IsGenericEditable(false) : TableView.IsCellEditable(column, row, target);
        if (error.Length == 0) { error = tb.PrepareEdit(chunk); }
        if (error.Length == 0 && target != chunk) { error = tb.PrepareEdit(target); }
        if (error.Length > 0) {
            TableView.NotEditableInfo(error);
            return;
        }

        if (IsDisposed || Disposing || row.IsDisposed || column.IsDisposed || _column != column || _lastrow != row ||
            (view is not null && (Parent != view || (Parents.Contains(view) && view.ShowingRow != row))) ||
            !FilterInputChangedHandled || !RowsInputChangedHandled || row != FilterInput?.RowSingleOrNull ||
            !f.Enabled || f.Value != newValue || _displayedValue != oldVal || chunk != row.ChunkValue) {
            TableView.NotEditableInfo("Die Zelle wurde zwischenzeitlich geändert. Eingabe nicht gespeichert.");
            return;
        }

        var cellResult = row.CellSet(column, newValue, "Über Formular bearbeitet (FlexiControl)", BlueBasics.Enums.ChangeFlags.UserCommand, UserName, DateTime.UtcNow, oldVal);
        if (cellResult.Length > 0) {
            TableView.NotEditableInfo(cellResult);
            return;
        }
        row.CheckRow();
    }

    #endregion
}
