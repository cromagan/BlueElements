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

    private string _columnKey;
    private RowItem? _lastrow;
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
        // Fügen Sie Initialisierungen nach dem InitializeComponent()-Aufruf hinzu.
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
            _column ??= Column;

            if (_column is not null) {
                return _column.ReadableText() + ":";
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
            try {
                return _column ??= TableInput is { IsDisposed: false } tb ? tb.Column[_columnKey] : null;
            } catch {
                // Multitasking sei dank kann _table trotzem null sein...
                Develop.AbortAppIfStackOverflow();
                return Column;
            }
        }
    }

    [DefaultValue("")]
    public string ColumnKey {
        get => _columnKey;
        set {
            if (_columnKey == value) { return; }
            _columnKey = value;
            Invalidate_CachedColumn();
            Invalidate();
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

    public void StyleFromColumn(ColumnItem? frontcolumn, ColumnItem? backcolumn) {
        f.BeginUpdate();
        try {
            if (backcolumn is { IsDisposed: false } && frontcolumn is { IsDisposed: false }) {
                // Front Column
                f.QuickInfo = RowTableElement.QuickInfoText(frontcolumn, string.Empty);
                f.CustomVocabulary = frontcolumn.Table is { IsDisposed: false } tb ? new HashSet<string>(tb.DictionaryWords) : null;

                var r = TableView.RendererOf(frontcolumn, Win11);
                f.Suffix = r switch {
                    TextOneLineRenderer rol => rol.Suffix,
                    NumberRenderer rn => rn.Suffix,
                    _ => string.Empty
                };
                f.OpticalReplace = r switch {
                    ImageAndTextRenderer iat => iat.Text_ersetzen,
                    _ => new([])
                };

                // Back Column
                f.ListItems = ItemsOf(backcolumn, null, 10000, r).ToList();
                f.TextInputAllowed = backcolumn.EditableWithTextInput;
                f.RaiseChangeDelay = backcolumn.HasAutoRepair ? 10 : 1;
                f.GetStyleFrom(backcolumn);

                // Mehrfachauswahl erzeugt CR-getrennte Werte — nur erlaubt,
                // wenn die Spalte mehrzeilige Werte fassen kann.
                f.CheckBehavior = backcolumn.MultiLine ? CheckBehavior.MultiSelection : CheckBehavior.SingleSelection;

                // Undo-Historie existiert nur, wenn der Zellinhalt gespeichert wird.
                // CanBeChangedByRules regelt nur Skripte/Regeln und ist hier kein Kriterium.
                List<ListItem> contextMenu = [];
                if (backcolumn.SaveContent && IsAdministrator()) {
                    contextMenu.Add(ItemOf("Vorherigen Inhalt wiederherstellen", QuickImage.Get(ImageCode.Undo, IContextMenu.IconSize), Contextmenu_RestorePreviousContent, true, string.Empty));
                }

                if (backcolumn.Table is { IsDisposed: false } tbl && tbl.IsAdministrator()) {
                    contextMenu.Add(ItemOf("Spalteneigenschaften bearbeiten", QuickImage.Get(ImageCode.Spalte, IContextMenu.IconSize, ImageCode.Stift), Contextmenu_EditColumnProperties, true));
                }

                f.CustomContextMenuItems = contextMenu.Count > 0 ? new([.. contextMenu]) : null;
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
            _markerCancellation?.Cancel();
            _markerCancellation?.Dispose();
            f.Dispose();
            components?.Dispose();
            RestartMarker(); // Restart beendet den Marker und starten ihn bei Bedarf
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

        if (!f.Allinitialized) { return; }

        DoInputFilter(null, false);
        base.HandleChangesNow(); // Erst nach DoInputFilter - so kann die InputTabelle befüllt werden.
        RowsInputChangedHandled = true;
        _lastrow = RowSingleOrNull();
        _column ??= Column;

        if (_lastrow is not null) { StyleFromColumn(_column, _lastrow); }
        SetValueFromCell(_column, _lastrow);
        CheckEnabledState(_column, _lastrow);

        if (_lastrow?.CheckRow() is { } rce) {
            TableInput_RowChecked(this, rce);
        }
    }

    protected override void TableInput_CellValueChanged(object? sender, CellEventArgs e) {
        try {
            if (InvokeRequired) {
                Invoke(new Action(() => TableInput_CellValueChanged(sender, e)));
                return;
            }

            if (e.Row != _lastrow) { return; }
            if (e.Column == _column) {
                SetValueFromCell(_column, e.Row);
            }

            if (e.Column == _column || e.Column == e.Column.Table?.Column.SysLocked) {
                CheckEnabledState(_column, e.Row);
            }
        } catch {
            // Invoke: auf das verworfene Ojekt blah blah
            if (!IsDisposed) {
                Develop.AbortAppIfStackOverflow();
                TableInput_CellValueChanged(sender, e);
            }
        }
    }

    protected override void TableInput_ColumnFragmentChanged(object? sender, FragmentChangedEventArgs e) {
        if (e.SourceKey == _column?.KeyName) {
            Invalidate_FilterInput();
        }
    }

    protected override void TableInput_Loaded(object? sender, System.EventArgs e) {
        if (Disposing || IsDisposed) { return; }

        if (InvokeRequired) {
            try {
                Invoke(new Action(() => TableInput_Loaded(sender, e)));
                return;
            } catch {
                // Kann dank Multitasking disposed sein
                Develop.AbortAppIfStackOverflow();
                TableInput_Loaded(sender, e); // am Anfang der Routine wird auf disposed geprüft
                return;
            }
        }

        Invalidate_CachedColumn();
    }

    protected override void TableInput_RowChecked(object? sender, RowPrepareFormulaEventArgs e) {
        if (!FilterInputChangedHandled || !RowsInputChangedHandled) { return; }

        if (e.Row != _lastrow) { return; }
        if (e.ColumnsWithErrors is null) {
            f.InfoText = string.Empty;
            return;
        }

        var sb = new System.Text.StringBuilder();
        foreach (var thisString in e.ColumnsWithErrors) {
            var x = thisString.SplitAndCutBy("|");
            if (_column is not null && string.Equals(x[0], _column.KeyName, StringComparison.OrdinalIgnoreCase)) {
                if (!string.IsNullOrEmpty(f.InfoText)) { f.InfoText += "<br><hr><br>"; }
                sb.Append(x[1]);
            }
        }
        f.InfoText = sb.ToString();
    }

    private async Task ActivateMarker() {
        if (IsDisposed) { return; }
        if (!f.Strategy.SupportsWordHighlighting) { return; }
        if (!FilterInputChangedHandled || !RowsInputChangedHandled) { return; }
        if (string.IsNullOrEmpty(f.Value)) { return; }
        if (_column is not { IsDisposed: false }) { return; }
        if (!_column.Relationship_to_First) { return; }
        if (TableInput is not { IsDisposed: false } tb) { return; }
        if (_lastrow is not { IsDisposed: false }) { return; }

        var col = tb.Column.First;
        if (col is null) { return; }

        var names = col.GetCellContentsSortedByLength().Select(x => x.value).ToList();
        if (names.Count == 0) { return; }

        var ownWord = _lastrow.CellFirstString();
        if (string.IsNullOrEmpty(ownWord)) { return; }

        // Alten Task abbrechen. Tausch zuerst, damit parallele Läufe nie dieselbe CTS Canceln/Disposen
        var cts = new CancellationTokenSource();
        var oldCts = Interlocked.Exchange(ref _markerCancellation, cts);
        if (oldCts is not null) {
            oldCts.Cancel();
            oldCts.Dispose();
        }

        try {
            await f.HighlightWordsAsync(names, ownWord, cts.Token);
        } catch (OperationCanceledException) {
            // Normal bei Cancel
        } catch (Exception ex) {
            Develop.DebugPrint("Marker Fehler: " + ex.Message);
        }
    }

    private void CheckEnabledState(ColumnItem? column, RowItem? row) {
        if (Parent is null) {
            f.DisabledReason = "Kein Bezug zu einem Formular.";
            return;
        }

        if (!Parent.Enabled) {
            f.DisabledReason = "Übergeordnetes Formular deaktiviert.";
            return;
        }

        if (column is null) {
            f.DisabledReason = "Kein Bezug zu einer Spalte.";
            return;
        }

        if (row is null) {
            f.DisabledReason = "Kein Bezug zu einer Zelle.";
            return;
        }

        if (row.Table != column.Table) {
            f.DisabledReason = "Interner Fehler. Admin verständigen.";
            return;
        }

        // PowerEdit umgeht Zell- und Zeilensperren.
        f.DisabledReason = column.Table is { PowerEdit: true } ? string.Empty : TableView.IsCellEditable(column, row, row.ChunkValue); // Rechteverwaltung einfliesen lassen.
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
        Invalidate_RowsInput();
        if (!IsUpdating) { Invalidate(); }
    }

    private void F_ControlRemoved(object? sender, ControlEventArgs e) {
        if (e.Control is TextBox textBox) {
            textBox.TextChanged -= TextBox_TextChanged;
        }
    }

    private void F_EnabledChanged(object? sender, System.EventArgs e) {
        if (Visible && Enabled) { RestartMarker(); }
    }

    private void F_NavigateToNext(object? sender, NavigationDirectionEventArgs e) {
        if (AutoNext) { NextControl(e.Direction); }
    }

    private void F_ValueChanged(object? sender, System.EventArgs e) => ValueToCell();

    private void F_VisibleChanged(object? sender, System.EventArgs e) {
        if (Visible && Enabled) { RestartMarker(); }
    }

    private void Invalidate_CachedColumn() => _column = null;

    private void RestartMarker() {
        if (!f.Strategy.SupportsWordHighlighting) { return; }
        // Visible/Enabled nur am UI-Thread lesen — der Getter des Hintergrundtasks wirft sonst NRE bei parallelem Dispose
        try {
            if (IsDisposed || Disposing || !Visible || !Enabled) { return; }
        } catch {
            // Kann dank Multitasking disposed sein
            return;
        }
        // Fire-and-forget Pattern für Event-Handler
        Task.Run(async () => {
            try {
                await ActivateMarker();
            } catch (Exception ex) {
                Develop.DebugPrint("RestartMarker Fehler: " + ex.Message);
            }
        });
    }

    private void SetValueFromCell(ColumnItem? column, RowItem? row) {
        if (IsDisposed) { return; }

        if (column is null || row is null) {
            f.Value = string.Empty;
            f.InfoText = string.Empty;
            return;
        }

        f.Value = row.CellGetString(column);
    }

    private void StyleFromColumn(ColumnItem? column, RowItem row) {
        var realColumn = column;

        if (column?.RelationType == RelationType.CellValues) {
            (realColumn, _, _, _) = row.LinkedCellData(column, true, false, false);
        }

        StyleFromColumn(column, realColumn);
    }

    private void TextBox_TextChanged(object? sender, System.EventArgs e) => RestartMarker();

    private void ValueToCell() {
        if (!f.Enabled) { return; } // Versuch. Eigentlich darf das Steuerelement dann nur empfangen und nix ändern.

        if (_column is not { IsDisposed: false }) { return; }

        if (!FilterInputChangedHandled || !RowsInputChangedHandled) { return; }

        if (_lastrow is not { IsDisposed: false } row) { return; }

        var oldVal = row.CellGetString(_column);
        var newValue = _column.AutoCorrect(f.Value, true);

        if (oldVal == newValue) { return; }

        var cellResult = row.CellSet(_column, newValue, "Über Formular bearbeitet (FlexiControl)");
        if (!string.IsNullOrEmpty(cellResult)) {
            QuickNote.Show(NoteSymbols.Critical, "Fehler");
            return;
        }
        row.CheckRow();
    }

    #endregion
}
