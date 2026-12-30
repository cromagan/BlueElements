// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.PadItems.Abstract;
using BlueControls.PadItems.FunktionsItems_Formular.Abstract;
using BlueTable.EventArgs;

namespace BlueControls.Controls.ConnectedFormula;

public class GenericControlReciver : GenericControl, IBackgroundNone {

    #region Fields

    protected const string _outputf = "FilterOutput";

    [ThreadStatic]
    private static int _suppressUpdates;

    private readonly object _filterInputLock = new();

    // Ein privates Objekt zum Sperren für die Thread-Sicherheit
    private readonly object _lockObject = new();

    private string? _cachedFilterHash;
    private FilterCollection? _filterInput;
    private bool _borrowedFilterInput;
    private bool _filterInputChangedHandling;

    #endregion

    #region Constructors

    public GenericControlReciver() : base(false, false, false) { }

    public GenericControlReciver(bool doubleBuffer, bool useBackgroundBitmap, bool mouseHighlight) : base(doubleBuffer, useBackgroundBitmap, mouseHighlight) { }

    #endregion

    #region Properties

    public static bool IsUpdating => _suppressUpdates > 0;

    [Browsable(false)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public PadItem? GeneratedFrom { get; set; }

    [Browsable(false)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public virtual string Mode {
        get;
        set {
            if (field == value) { return; }
            field = value;
            _cachedFilterHash = null;
            Invalidate_RowsInput();
        }
    } = string.Empty;

    public List<GenericControlReciverSender> Parents { get; } = [];

    public override string QuickInfo {
        get => base.QuickInfo;
        set {
            base.QuickInfo = value;

            foreach (var thisC in Controls) {
                if (thisC is GenericControl gc) { gc.QuickInfo = value; }
            }
        }
    }

    [Browsable(false)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Table? TableInput {
        get;

        private set {
            // Wichtig! Darf nur von HandelChangesNow befüllt werden!
            // Grund: Es wird hier nichts invalidiert!

            if (value is { IsDisposed: true }) { value = null; }

            if (value == field) { return; }

            // Thread-Sicherheit: Sperren Sie den Zugriff auf _tableInput
            lock (_lockObject) {
                if (field is not null) {
                    field.CellValueChanged -= TableInput_CellValueChanged;
                    field.Column.FragmentChanged -= TableInput_ColumnFragmentChanged;
                    field.Row.RowChecked -= TableInput_RowChecked;
                    field.Loaded -= TableInput_Loaded;
                    field.ScriptChanged -= TableInput_ScriptChanged;
                    field.Disposed -= TableInput_Disposed;
                }

                field = value;

                if (field is { IsDisposed: false }) {
                    field.CellValueChanged += TableInput_CellValueChanged;
                    field.Column.FragmentChanged += TableInput_ColumnFragmentChanged;
                    field.Row.RowChecked += TableInput_RowChecked;
                    field.Loaded += TableInput_Loaded;
                    field.ScriptChanged += TableInput_ScriptChanged;
                    field.Disposed += TableInput_Disposed;
                }
            }
        }
    }

    /// <summary>
    /// Aggregierter Filter aus allen Parent-Controls (FilterOutput der Parents).
    /// Wird durch DoInputFilter() aus den FilterOutputs aller Parents zusammengeführt.
    /// Ist null wenn keine Parents vorhanden sind oder alle FilterOutputs leer sind.
    /// </summary>
    [DefaultValue(null)]
    [Browsable(false)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    protected FilterCollection? FilterInput {
        get => _filterInput;
        private set {
            if (_filterInput == value) { return; }
            UnRegisterFilterInputAndDispose();
            _filterInput = value;
            _borrowedFilterInput = value is not null && Parents.Count == 1 && Parents[0].FilterOutput == value;
            _cachedFilterHash = null; // Filter gewechselt
            RegisterEvents();
        }
    }

    [Browsable(false)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    protected bool FilterInputChangedHandled { get; private set; }

    [Browsable(false)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    protected bool RowsInputChangedHandled { get; set; }

    #endregion

    #region Methods

    public static void BeginUpdate() => _suppressUpdates++;

    public static void EndUpdate() {
        if (_suppressUpdates > 0) { _suppressUpdates--; }
    }

    /// <summary>
    /// Nachdem das Control erzeugt wurde, werden hiermit die Einstellungen vom ReciverControlPadItem übernommen.
    /// </summary>
    /// <param name="parentFormula"></param>
    /// <param name="source"></param>
    /// <param name="mode"></param>
    public void DoDefaultSettings(ConnectedFormulaView? parentFormula, ReciverPadItem source, string mode) {
        Name = source.DefaultItemToControlName(parentFormula?.PageNameHash);
        Mode = mode;
        if (source is PadItem ali) { GeneratedFrom = ali; }

        if (this is IHasSettings ihs) {
            ihs.SettingsManualFilename = $"%appdocumentpath%\\{source.KeyName}.ini".NormalizeFile();
        }

        if (parentFormula is null) { return; }

        if (source.ParentPage is CollectionPadItem { IsDisposed: false } icpi) {
            foreach (var thisKey in source.Parents) {
                var it = icpi[thisKey];

                if (it is IItemToControl itc) {
                    // Eingänge eines erzeugten Controls werden stets benötigt,
                    // auch wenn deren Element in dieser Ansicht unsichtbar ist.
                    var parentCon = parentFormula.SearchOrGenerate(itc, mode, true);
                    if (parentCon is GenericControlReciverSender parentConSender) {
                        parentConSender.ChildIsBorn(this);
                    }
                } else if (it is RowEntryPadItem) {
                    parentFormula.ChildIsBorn(this);
                }
            }
        } else {
            Develop.DebugPrint("Source hat keinen Parent!");
        }
    }

    /// <summary>
    /// Markiert den Eingangsfilter für die Neuberechnung.
    /// </summary>
    public virtual void Invalidate_FilterInput() {
        if (IsDisposed) { return; }

        if (Parents.Count != 0) {
            // Parents vorhanden - FilterInput muss neu aus FilterOutputs berechnet werden
            lock (_filterInputLock) {
                _cachedFilterHash = null;
                if (!FilterInputChangedHandled) { return; }
                FilterInputChangedHandled = false;
            }
        }
        RowsInputChangedHandled = false;
        if (!IsUpdating) { Invalidate(); }
    }

    public RowItem? RowSingleOrNull() {
        if (IsDisposed || Disposing || DesignMode || !FilterInputChangedHandled) { return null; }
        if (FilterInput?.RowSingleOrNull is not { IsDisposed: false } row) { return null; }
        row.CheckRow();
        return IsDisposed || Disposing || row.IsDisposed || !FilterInputChangedHandled || FilterInput?.RowSingleOrNull != row ? null : row;
    }

    public virtual void SetToRow(RowItem? row) {
        if (IsDisposed) { return; }

        // Wenn Parents existieren, diese entfernen
        if (Parents.Count > 0) {
            foreach (var parent in Parents) {
                parent.Childs.Remove(this);
            }
            Parents.Clear();
        }

        // Eine feste Eingangstabelle muss zur Zeile passen.
        if (row is not null && !CanUseRow(row)) { row = null; }

        if (row is { IsDisposed: false, Table: { IsDisposed: false } tb2 }) {
            // Angezeigte Zeilen halten ihren Chunk im Refresh-Fenster.
            tb2.TouchChunk(row.ChunkValue);
            // Den Eingangsfilter direkt setzen, Skripte außerhalb der Sperre ausführen.
            lock (_filterInputLock) {
                if (_borrowedFilterInput || FilterInput is null || !FilterInput.IsForRow(row)) {
                    FilterInput = new FilterCollection(row, "SetToRow Filter");
                }
                FilterInputChangedHandled = true;
            }
            row.CheckRow();
        } else {
            FilterInput = null;
            FilterInputChangedHandled = true;
        }

        Invalidate_FilterInput();
    }

    protected virtual bool CanUseRow(RowItem row) => TableInput is not { IsDisposed: false } tb || row.Table == tb;

    protected override void Dispose(bool disposing) {
        base.Dispose(disposing);

        if (disposing) {
            TableInput = null;
            UnRegisterFilterInputAndDispose();

            foreach (var thisParent in Parents) {
                thisParent.Childs.Remove(this);
            }

            Parent?.Controls.Remove(this);
            Parents.Clear();
        }
    }

    /// <summary>
    /// Verwirft den aktuellen InputFilter und erstellt einen neuen von allen Parents
    /// </summary>
    /// <param name="mustbeTable"></param>
    /// <param name="doEmptyFilterToo"></param>
    protected void DoInputFilter(Table? mustbeTable, bool doEmptyFilterToo) {
        if (IsDisposed) { return; }

        lock (_filterInputLock) {
            if (FilterInputChangedHandled) { return; }

            if (_filterInputChangedHandling) {
                // Bereits in Berechnung - nach Abschluss erneut prüfen
                FilterInputChangedHandled = false;
                return;
            }

            _filterInputChangedHandling = true;
            FilterInputChangedHandled = true;
        }

        try {
            FilterInput = GetInputFilter(mustbeTable, doEmptyFilterToo);

            if (FilterInput is { Table: null }) {
                FilterInput = new FilterCollection(mustbeTable, "Fehlerhafter Filter") {
                new FilterItem(mustbeTable, string.Empty)
            };
            }

            Invalidate_RowsInput();
        } catch {
            throw Develop.DebugError("Unerwartet bei DoInputFilter");
        } finally {
            lock (_filterInputLock) {
                _filterInputChangedHandling = false;
            }

            // Eine zwischenzeitliche Änderung erst im nächsten UI-Durchlauf verarbeiten.
            if (!FilterInputChangedHandled && IsHandleCreated && !Disposing && !IsDisposed) {
                try {
                    BeginInvoke(new Action(Invalidate_FilterInput));
                } catch (InvalidOperationException) when (!IsHandleCreated || Disposing || IsDisposed) { }
            }
        }
    }

    protected override void DrawControl(Graphics gr, States state) {
        if (IsDisposed) { return; }
        base.DrawControl(gr, state);
        HandleChangesNow();
    }

    protected string FilterHash() {
        if (_cachedFilterHash is not null) { return _cachedFilterHash; }

        if (FilterInput is not { IsDisposed: false, Count: not 0 } fc) {
            _cachedFilterHash = ("NoFilter|" + Mode).GetMD5Hash();
            return _cachedFilterHash;
        }

        if (!fc.IsOk()) {
            _cachedFilterHash = string.Empty;
            return _cachedFilterHash;
        }

        if (fc.HasAlwaysFalse()) {
            _cachedFilterHash = ("FALSE|" + Mode).GetMD5Hash();
            return _cachedFilterHash;
        }

        using var fn = fc.Normalized();
        _cachedFilterHash = ("F" + fn.ToJson().ToJsonString() + Mode).GetSHA256HashString();
        return _cachedFilterHash;
    }

    /// <summary>
    /// Setzt den Fokus auf das eigentliche Eingabe-Element des Controls.
    /// Standard ist das Control selbst; Ableitungen reichen den Fokus an ein
    /// eingebettetes Eingabe-Control weiter.
    /// </summary>
    protected virtual void FocusInput() => Focus();

    protected bool MoveEditPanel(GroupBox panel, ref int direction, System.Timers.Timer timer) {
        if (Ending || IsDisposed || Disposing || !IsHandleCreated || InvokeRequired || !Visible || !Enabled) { return false; }
        if (direction == 0 && !panel.Visible) { return false; }

        // Auch die Maus über einem untergeordneten Eingabefeld zählt.
        if (direction >= 0 && !ClientRectangle.Contains(PointToClient(MousePosition))) { direction = -1; }
        var moving = direction != 0;
        if (direction > 0) {
            if (!panel.Visible) {
                panel.Top = -panel.Height;
                panel.Visible = true;
            } else {
                panel.Top = Math.Min(0, panel.Top + 12);
                if (panel.Top == 0) { direction = 0; }
            }
        } else if (direction < 0) {
            panel.Top -= 12;
            if (panel.Top <= -panel.Height) {
                direction = 0;
                panel.Visible = false;
                return true;
            }
        }

        if (!IsDisposed && !Disposing && panel.Visible) {
            var interval = direction == 0 ? 100 : 15;
            if ((int)timer.Interval != interval) { timer.Interval = interval; }
            timer.Start();
        }
        return moving;
    }

    /// <summary>
    /// Befüllt TableInput. Der Wert wird aus FilterInput generiert.
    /// </summary>
    protected virtual void HandleChangesNow() {
        if (IsDisposed) {
            TableInput = null;
        } else if (FilterInput is { IsDisposed: false } fc) {
            TableInput = fc.Table;
        } else {
            TableInput = null;
        }
    }

    protected void Invalidate_RowsInput() {
        if (IsDisposed || !RowsInputChangedHandled) { return; }
        RowsInputChangedHandled = false;
        if (!IsUpdating) { Invalidate(); }
    }

    protected void NextControl(NavigationDirection direction) {
        if (IsDisposed || Parent is null) { return; }

        var siblings = new List<GenericControlReciver>();
        foreach (System.Windows.Forms.Control c in Parent.Controls) {
            if (c is GenericControlReciver gcr && gcr.Visible && gcr.Enabled && !gcr.IsDisposed && gcr.IsSelectable) {
                siblings.Add(gcr);
            }
        }

        if (siblings.Count == 0) { return; }

        siblings.Sort((a, b) => {
            var cmp = a.Top.CompareTo(b.Top);
            return cmp != 0 ? cmp : a.Left.CompareTo(b.Left);
        });

        var index = -1;
        for (var i = 0; i < siblings.Count; i++) {
            if (siblings[i] == this) {
                index = i;
                break;
            }
        }

        if (index < 0) {
            for (var i = 0; i < siblings.Count; i++) {
                if (IsToTheRightOrBelow(this, siblings[i])) {
                    index = i;
                    break;
                }
            }
            if (index < 0) { index = 0; }
        }

        if (direction == NavigationDirection.Previous) {
            if (index <= 0) { return; }
            index--;
        } else if (index < siblings.Count - 1) {
            index++;
        } else {
            // An den Rändern stoppen, kein Sprung zum jeweils anderen Ende.
            return;
        }

        var target = siblings[index];
        target.FocusInput();
    }



    protected override void OnVisibleChanged(System.EventArgs e) {
        base.OnVisibleChanged(e);
        if (IsDisposed || Disposing || !Visible) { return; }

        // Unsichtbare Eltern aktualisieren ihre Ausgangsfilter erst beim erneuten Anzeigen.
        Invalidate_FilterInput();
    }

    protected virtual void TableInput_CellValueChanged(object? sender, CellEventArgs e) { }

    protected virtual void TableInput_ColumnFragmentChanged(object? sender, FragmentChangedEventArgs e) { }

    protected void TableInput_Disposed(object? sender, System.EventArgs e) => TableInput = null;

    protected virtual void TableInput_Loaded(object? sender, System.EventArgs e) { }

    protected virtual void TableInput_RowChecked(object? sender, RowPrepareFormulaEventArgs e) { }

    protected virtual void TableInput_ScriptChanged(object? sender, System.EventArgs e) { }

    private static bool IsToTheRightOrBelow(System.Windows.Forms.Control current, System.Windows.Forms.Control candidate) {
        if (candidate.Top > current.Top) { return true; }
        if (candidate.Top == current.Top && candidate.Left > current.Left) { return true; }
        return false;
    }

    private void FilterInput_Disposed(object? sender, System.EventArgs e) {
        if (sender != _filterInput) { return; }
        UnRegisterFilterInputAndDispose();
        Invalidate_RowsInput();
    }

    private void FilterInput_RowsChanged(object? sender, System.EventArgs e) => Invalidate_RowsInput();

    private FilterCollection? GetInputFilter(Table? mustbeTable, bool doEmptyFilterToo) {
        if (Parents.Count == 0) {
            return doEmptyFilterToo && mustbeTable is not null ? new FilterCollection(mustbeTable, "Empty Input Filter") : null;
        }

        if (Parents.Count == 1) {
            var parent = Parents[0];
            if (parent.IsDisposed || parent.FilterOutput.IsDisposed) {
                return null;
            }

            var fc2 = parent.FilterOutput;
            if (fc2.Count == 0) { return null; }

            if (mustbeTable is not null && fc2.Table != mustbeTable) {
                return new FilterCollection(new FilterItem(mustbeTable, "Tabellen inkonsistent 1"), "Tabellen inkonsistent");
            }

            return fc2;
        }

        FilterCollection? fc = null;

        foreach (var thiss in Parents) {
            if (thiss is { IsDisposed: false, FilterOutput: { IsDisposed: false } fi }) {
                if (mustbeTable is not null && fi.Table != mustbeTable) {
                    fc?.Dispose();
                    return new FilterCollection(new FilterItem(mustbeTable, "Tabellen inkonsistent 2"), "Tabellen inkonsistent");
                }

                fc ??= new FilterCollection(fi.Table, "filterofsender");

                foreach (var thifi in fi) {
                    var added = fc.Add(new FilterItem(null, thifi), BlueBasics.Enums.ChangeFlags.None);
                    if (added.IsFailed) {
                        fc.Dispose();
                        return new FilterCollection(new FilterItem(mustbeTable, "Fehlerhafter Eingangsfilter"), "Fehlerhafter Eingangsfilter");
                    }
                }
            }
        }

        return fc;
    }

    private void RegisterEvents() {
        if (_filterInput is not { IsDisposed: false }) { return; }
        _filterInput.RowsChanged += FilterInput_RowsChanged;
        _filterInput.Disposed += FilterInput_Disposed;
    }

    private void UnRegisterFilterInputAndDispose() {
        if (_filterInput is not { } filterToDispose) { return; }

        // Zuerst die Referenz und die Ereignisverbindungen lösen.
        _filterInput = null;
        _cachedFilterHash = null;
        filterToDispose.RowsChanged -= FilterInput_RowsChanged;
        filterToDispose.Disposed -= FilterInput_Disposed;

        // Den Ausgangsfilter eines einzelnen Parents nur ausleihen.
        if (!_borrowedFilterInput && !filterToDispose.IsDisposed) {
            filterToDispose.Dispose();
        }
        _borrowedFilterInput = false;
    }

    #endregion
}
