// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.BlueTableDialogs;
using BlueControls.ControlStrategies;
using BlueControls.Designer_Support;
using BlueControls.EventArgs;
using BlueControls.TableElements;
using BlueScript.Classes;
using BlueScript.EventArgs;
using BlueScript.ScriptVariables;
using BlueTable.ClassesStatic;
using BlueTable.ColumnFormats;
using BlueTable.EventArgs;
using BlueTable.Interfaces;
using System.Collections.ObjectModel;
using System.Text;
using System.Windows.Forms;
using static BlueBasics.ClassesStatic.IO;
using static BlueTable.Classes.Table;

namespace BlueControls.Controls;

[Designer(typeof(BasicDesigner))]
[DefaultEvent(nameof(SelectedRowChanged))]
[Browsable(false)]
[EditorBrowsable(EditorBrowsableState.Never)]
public partial class TableView : ZoomPad, IContextMenu, ITranslateable, IHasTable, IStyleable, IColumnHeadButtonHost {


    private static bool _serviceStarted;

    public static void StartGlobalService() {
        if (_serviceStarted) { return; }
        _serviceStarted = true;
        Table.Added += Table_Added;

        // Bereits geladene Tabellen nachträglich behandeln, falls sie vor
        // StartGlobalService erzeugt wurden (Added würde sie sonst verpassen).
        foreach (var tb in Table.AllInstances()) {
            Table_Added(null, new LiveInstanceEventArgs<Table>(tb));
        }
    }

    private static void Table_Added(object? sender, LiveInstanceEventArgs<Table> e) {
        var tb = e.Instance;
        tb.CanDoScript += TableView.Table_CanDoScript;
    }

    #region Fields

    private readonly Dictionary<string, TableElement> _allViewItems = [];
    private readonly HashSet<RowItem> _changedRows = [];

    /// <summary>
    /// Pro Kapitel-Header alle Block-Zeilen (auch eingeklappte) - auch zum Auf- und Zuklappen.
    /// </summary>
    private readonly Dictionary<RowCaptionTableElement, List<RowItem>> _chapterBlockRows = [];

    private readonly List<string> _collapsed = [];

    /// <summary>
    /// Wiederholte Kapitel: KeyNames der ersten Zeile je eingeklapptem Block. Erlaubt unabhängiges Auf-/Zuklappen gleicher Chapter-Texte.
    /// </summary>
    private readonly HashSet<string> _collapsedBlockFirstRowKeys = [];

    /// <summary>
    /// Lazy Cache der Inline-Edit-Strategien nach ClassId. Wird beim Dispose der TableView mit freigegeben.
    /// </summary>
    private readonly ConcurrentCache<string, ControlStrategy> _controlStrategyCache = new(16);

    private readonly object _lockUserAction = new();

    private readonly Dictionary<RowItem, RowTableElement> _rowLookup = [];

    private string _arrangement = string.Empty;
    private ColumnViewCollection? _currentArrangement;

    private AutoFilter? _autoFilter;

    private List<RowTableElement> _cachedRowViewItems = [];

    private bool _consumeNextMouseDown;

    private int _dragInsertIndex = -1;

    /// <summary>
    /// Bei MouseDown ermittelter Drag-Kandidat (ColumnViewItem); null, solange kein Drag-Vorgang ansteht.
    /// </summary>
    private object? _dragItem;

    private Point _dragMouseDown;

    /// <summary>
    /// Zeilen-Elemente, die im letzten Paint tatsächlich gezeichnet wurden (Basis für die verzögerte LinkedCell-Reparatur).
    /// </summary>
    private List<RowTableElement> _drawnRowViewItems = [];

    /// <summary>
    /// Commit-Callback des aktiven Inline-Edits; wird beim Schließen mit dem neuen Text aufgerufen, danach null.
    /// </summary>
    private Action<string>? _editCommit;

    /// <summary>
    /// Letzter über ControlStrategy.ValueChanged gemeldeter Wert des aktiven Edits —
    /// ValueChanged ist der einzige Rückschreib-Weg (feuert bei Eingaben, Dispose und Visible = false).
    /// </summary>
    private string _editValue = string.Empty;

    /// <summary>
    /// true während BeginEdit ein neues Edit aufbaut. Darin entstehende LostFocus-Events dürfen CloseAllComponents nicht auslösen.
    /// </summary>
    private bool _isBeginningEdit;

    private int _fixedItemCount;

    /// <summary>
    /// true, sobald die Maus die DragSize-Schwelle überschritten hat und der Drag tatsächlich läuft (im Gegensatz zu _dragItem, das bereits bei MouseDown gesetzt wird).
    /// </summary>
    private bool _isDragging;

    private bool _isinDoubleClick;

    private bool _isinKeyDown;

    private bool _isinMouseDown;

    private bool _isinMouseMove;

    private bool _isinSizeChanged;

    private bool _mustDoAllViewItems = true;

    private string _newRowsAllowed = string.Empty;

    private bool _pendingRowAddedRebuild;

    private bool _pendingSmoothScroll;

    private List<RowItem> _rowsVisibleUnique = new([]);

    /// <summary>
    /// KeyNames der Tabellen, für die das ShownInTableView-Skript in dieser Ansicht bereits ausgeführt wurde.
    /// Die Merkung erfolgt über den KeyName, damit auch ein Ersetzen durch eine neue
    /// Instanz derselben Tabelle nicht erneut auslöst.
    /// </summary>
    private readonly HashSet<string> _shownInTableViewExecutedFor = new(StringComparer.OrdinalIgnoreCase);

    private RowSortDefinition? _sortDefinitionTemporary;

    private List<TableElement> _sortedViewItems = [];

    private JsonObject? _storedView;

    private DateTime? _tableDrawError;

    #endregion

    #region Constructors

    public TableView() : base() {
        InitializeComponent();

        // Filter-Pipeline: Filter + FilterFix → FilterCombined
        Filter.RowsChanged += FilterAny_RowsChanged;
        Filter.FilterChanged += Filter_FilterChanged;
        // FilterCombined ist das Ergebnis, dessen Rows die angezeigten Zeilen bestimmen
        FilterCombined.RowsChanged += FilterAny_RowsChanged;
        FilterCombined.FilterChanged += FilterCombined_FilterChanged;
        // FilterFix-Änderungen lösen eine Neuberechnung von FilterCombined aus
        FilterFix.FilterChanged += FilterFix_FilterChanged;
    }

    #endregion

    #region Events

    public event EventHandler<FilterEventArgs>? AutoFilterClicked;

    public event EventHandler<CellEventArgs>? CellClicked;

    public event EventHandler? FilterCombinedChanged;

    public event EventHandler? PinnedChanged;

    public event EventHandler<CellExtEventArgs>? SelectedCellChanged;

    public event EventHandler<RowNullableEventArgs>? SelectedRowChanged;

    public event EventHandler? TableChanged;

    public event EventHandler? ViewChanged;

    public event EventHandler<JsonEventArgs>? ViewLoading;

    public event EventHandler<JsonEventArgs>? ViewSaving;

    public event EventHandler? VisibleRowsChanged;

    #endregion

    #region Properties

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Ansichtbearbeitung {
        get;
        set {
            if (field == value) { return; }
            field = value;
            InvalidateCurrentArrangement();
        }
    }

    /// <summary>
    /// Welche Spaltenanordnung angezeigt werden soll
    /// </summary>
    [DefaultValue("")]
    public string Arrangement {
        get => _arrangement;
        set {
            if (value != _arrangement) {
                _arrangement = value;

                OnViewChanged();
                CursorPos_Set(CursorPosColumn, CursorPosRow, true);

                if (CurrentArrangement is { StartCollapsed: true }) { CollapesAll(); }
            }
        }
    }

    /// <summary>
    /// Gibt an, ob Spalten per Drag/Drop verschoben werden dürfen.
    /// </summary>
    [DefaultValue(true)]
    public bool ColumnMoveAllowed { get; set; } = true;

    /// <summary>
    /// Gibt an, ob das Standard-Kontextmenu angezeigt werden soll.
    /// </summary>
    [DefaultValue(true)]
    public bool ContextMenuDefault { get; set; } = true;

    public override bool ControlMustPressedForZoomWithWheel => true;

    /// <summary>
    /// Die aktuell angezeigte Ansicht als Arbeitskopie der registrierten
    /// Ansicht: Der Getter pflegt UI-transiente Zustände (on-demand Spalten,
    /// SheetStyle, Spalten-Positionen), die nicht in die gespeicherte Ansicht
    /// gehören. Änderungen an den Ansichten laufen direkt über
    /// Table.ColumnArrangements.
    /// </summary>
    public ColumnViewCollection? CurrentArrangement {
        get {
            if (IsDisposed || Table is not { IsDisposed: false } tb) { return null; }

            if (_currentArrangement is null) {
                var quelle = tb.ColumnArrangements.GetByKey(_arrangement);
                if (quelle is null && tb.ColumnArrangements.Count > 1) { quelle = tb.ColumnArrangements[1]; }
                if (quelle is null && tb.ColumnArrangements.Count > 0) { quelle = tb.ColumnArrangements[0]; }

                if (quelle is not null) { _currentArrangement = new ColumnViewCollection(tb, quelle); }
                _pendingRowAddedRebuild = false;
            }

            // Die Ansicht kann während eines Reloads zurückgesetzt werden.
            var ca = _currentArrangement;

            if (ca is { IsDisposed: false }) {
                ca.Ansichtbearbeitung = Ansichtbearbeitung;

                // On-demand virtuelle Spalten: Hinzufügen bei Admins, Pin bei angepinnten
                // Zeilen, Ähnlichkeits-Spalte nur, wenn ein Vergleich Scores geliefert hat.
                // Pin und Ähnlichkeits-Spalte sind über die Ansicht abschaltbar.
                var needAdd = tb.IsAdministrator()
                    && (IsAnsicht0(ca) || Ansichtbearbeitung || (tb.Column.Count > 0 && ca.First() is null));
                var needPin = ca.Pin_anzeigen && PinnedRows.Count > 0;

                ca.ReconcileVirtualColumns(needPin, needAdd, ca.Ähnliche_anzeigen && SimilarityColumnItem.HasScores(tb));
            } else if (ca is { IsDisposed: true }) {
                _currentArrangement = null;
                return null;
            }

            if (ca is not null) {
                ca.SheetStyle = SheetStyle;
                // Indent-Breite abziehen, damit ScaleToFit die Spalten so
                // skaliert, dass eingerückte Zeilen vollständig sichtbar bleiben.
                var availWidth = AvailableControlPaintArea.Width - TableElement.IndentWidth.CanvasToControl(Zoom) * MaxIndentOfRows;
                ca.ComputeAllColumnPositions(Math.Max(16, availWidth), Zoom);
            }

            return ca;
        }
    }

    [Browsable(false)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public ColumnViewItem? CursorPosColumn { get; private set; }

    [Browsable(false)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public RowTableElement? CursorPosRow { get; private set; }

    [DefaultValue(null)]
    public ReadOnlyCollection<ListItem>? CustomContextMenuItems { get; set; }

    /// <summary>
    /// KeyName eines EventScripts, das beim Doppelklick auf eine Zelle statt der Bearbeitung ausgeführt wird. Leer = Standardbearbeitung.
    /// </summary>
    [DefaultValue("")]
    public string DoubleClickScript { get; set; } = string.Empty;

    [DefaultValue(false)]
    public bool EditButton {
        get;
        set {
            if (field == value) { return; }
            field = value;
            btnEdit.Visible = field;
        }
    }

    /// <summary>
    /// Zusammengeführtes Ergebnis aus Filter und FilterFix. Bestimmt die angezeigten Zeilen.
    /// </summary>
    public FilterCollection FilterCombined { get; } = new("TableFilterCombined");

    /// <summary>
    /// Fixfilter von übergeordneten Elementen (ConnectedFormula), nicht vom Benutzer änderbar.
    /// </summary>
    public FilterCollection FilterFix { get; } = new("FilterFix");

    [Browsable(false)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public List<RowItem> PinnedRows { get; } = [];

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool PowerEdit {
        get => Table?.PowerEdit ?? false;
        set {
            if (IsDisposed || Table is not { IsDisposed: false }) { return; }
            Table.PowerEdit = value;
        }
    }

    public List<RowTableElement> RowViewItems => [.. _cachedRowViewItems];

    [DefaultValue(Win11)]
    public string SheetStyle {
        get;
        set {
            if (IsDisposed) { return; }
            if (field == value) { return; }
            field = value;
            InvalidateCurrentArrangement();
            Invalidate();
        }
    } = Win11;

    [Browsable(false)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool ShowWaitScreen { get; set; } = true;

    [Browsable(false)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public RowSortDefinition? SortDefinitionTemporary {
        get => _sortDefinitionTemporary;
        set {
            if (_sortDefinitionTemporary is not null && value is not null && _sortDefinitionTemporary.ParseableItems().FinishParseable() == value.ParseableItems().FinishParseable()) { return; }
            if (_sortDefinitionTemporary == value) { return; }
            _sortDefinitionTemporary = value;
            _Table_SortParameterChanged(this, System.EventArgs.Empty);
        }
    }

    /// <summary>
    /// Aktuell zugewiesene Tabelle. Events werden beim Setzen angebunden/abgemeldet.
    /// </summary>
    [Browsable(false)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Table? Table {
        get;
        set {
            if (field == value) { return; }

            // Bei verschlüsselten Tabellen wird das Passwort erst bei der Anzeige angefordert. Bei falschem Passwort bleibt die alte Anzeige aktiv.
            if (value is { IsDisposed: false, Unlocked: false } tbLocked) {
                var pwd = Table_NeedPassword();
                if (!string.IsNullOrEmpty(pwd) &&
                    string.Equals(pwd, tbLocked.GlobalShowPass, StringComparison.Ordinal)) {
                    tbLocked.Unlocked = true;
                } else {
                    return;
                }
            }

            CloseAllComponents();

            if (field is { IsDisposed: false } tb1) {
                tb1.CellValueChanged -= Cell_CellValueChanged;
                tb1.Loaded -= _Table_TableLoaded;
                tb1.Loading -= _Table_StoreView;
                tb1.ViewChanged -= _Table_ViewChanged;
                tb1.SortParameterChanged -= _Table_SortParameterChanged;
                tb1.Row.ItemRemoving -= Row_ItemRemoving;
                tb1.Row.ItemRemoved -= Row_ItemRemoved;
                tb1.Row.ItemAdded -= Row_ItemAdded;
                tb1.Column.FragmentChanged -= Column_FragmentChanged;
                tb1.Disposed -= _table_Disposed;
                tb1.InvalidateView -= Table_InvalidateView;
                SaveAll();
            }
            ShowWaitScreen = true;
            Refresh();
            _storedView = null;
            _collapsedBlockFirstRowKeys.Clear();
            field = value;
            InvalidateCurrentArrangement();
            Invalidate_AllViewItems(true);
            // Unterdrückung statt Abmeldung: Die Verdrahtung bleibt bestehen,
            // die Kaskade (inkl. FilterItems) ist während des Tabellenwechsels stumm.
            Filter.SuppressEvents();
            FilterFix.SuppressEvents();
            try {
                Filter.Table = value;
                FilterFix.Table = value;
                FilterCombined.Table = value;
            } finally {
                FilterFix.ResumeEvents();
                Filter.ResumeEvents();
            }
            DoFilterCombined();

            _tableDrawError = null;
            if (field is { IsDisposed: false } tb2) {
                tb2.CellValueChanged += Cell_CellValueChanged;
                tb2.Loaded += _Table_TableLoaded;
                tb2.Loading += _Table_StoreView;
                tb2.ViewChanged += _Table_ViewChanged;
                tb2.SortParameterChanged += _Table_SortParameterChanged;
                tb2.Row.ItemRemoving += Row_ItemRemoving;
                tb2.Row.ItemRemoved += Row_ItemRemoved;
                tb2.Row.ItemAdded += Row_ItemAdded;
                tb2.Column.FragmentChanged += Column_FragmentChanged;
                tb2.Disposed += _table_Disposed;
                tb2.InvalidateView += Table_InvalidateView;
            }

            ShowWaitScreen = false;

            OnEnabledChanged(System.EventArgs.Empty);

            OnTableChanged();

            ExecuteShownInTableViewScripts();
        }
    }

    [DefaultValue(true)]
    public bool Translate { get; set; } = true;

    /// <summary>
    /// Benutzerfilter (AutoFilter, Textsuche). Werden mit FilterFix in FilterCombined zusammengeführt.
    /// </summary>
    internal FilterCollection Filter { get; } = new("DefaultTableFilter");

    /// <summary>
    /// Maximaler Indent aller sichtbaren Zeilen, für Breiten- und Höhenberechnung.
    /// </summary>
    internal int MaxIndentOfRows { get; private set; }

    /// <summary>
    /// Alle sortierten View-Items (Spaltenköpfe, Zeilen, Fußelemente). Löst
    /// bei Bedarf den Neuaufbau aus.
    /// </summary>
    internal List<TableElement> SortedViewItems {
        get {
            _ = AllViewItems;
            return _sortedViewItems;
        }
    }

    protected override bool ShowSliderX => true;

    protected override int SmallChangeY => 10;

    /// <summary>
    /// Aktive Inline-Edit-Strategie (Control sichtbar und nicht disposet), sonst null.
    /// </summary>
    private ControlStrategy? ActiveControlStrategy {
        get {
            if (_controlStrategyCache.IsDisposed) { return null; }
            foreach (var strategy in _controlStrategyCache.Values) {
                if (strategy.Visible) { return strategy; }
            }
            return null;
        }
    }

    private Dictionary<string, TableElement>? AllViewItems {
        get {
            if (IsDisposed) { return null; }
            if (!_mustDoAllViewItems) { return _allViewItems; }

            // Während des Reloads sind die Daten inkonsistent — Recalc aufschieben.
            // _mustDoAllViewItems bleibt gesetzt; der Neuaufbau erfolgt nach dem Loaded-Event.
            if (Table is { IsDisposed: false } tbr && tbr.IsDataReloading) { return _allViewItems; }

            try {
                _mustDoAllViewItems = false;
                RemoveRowItems();
                CalculateAllViewItems(_allViewItems);

                OnVisibleRowsChanged();
                return _allViewItems;
            } catch {
                // Cooldown aktivieren (DrawControl zeigt 5s Wait-Screen),
                // aber KEIN Invalidate_AllViewItems — sonst entsteht eine
                // Dauerschleife: Exception → Recalc → gleiche Exception → ...
                // _mustDoAllViewItems bleibt false; der Retry erfolgt nach
                // Ablauf der Cooldown (siehe DrawControl).
                _tableDrawError = DateTime.UtcNow;
                return _allViewItems;
            }
        }
    }

    #endregion

    #region Methods

    public static void ContextMenu_DataValidation(object? sender, ContextMenuEventArgs e) {
        var (_, row, rows, _, _) = GetContextData(e.HotItem);
        DoScript(RowsFromContext(row, rows), true, null, "Datenüberprüfung");
    }

    public static void ContextMenu_DeleteRow(object? sender, ContextMenuEventArgs e) {
        var (_, row, rows, _, _) = GetContextData(e.HotItem);
        var r = RowsFromContext(row, rows);

        if (r.Count == 0) {
            Forms.MessageBox.Show("Keine Zeilen zum Löschen vorhanden.", ImageCode.Kreuz, "OK");
            return;
        }

        if (r[0].Table is not { IsDisposed: false } tb || !tb.IsAdministrator()) { return; }

        if (r.Count == 1) {
            if (Forms.MessageBox.Show($"Zeile wirklich löschen? (<b>{r[0].ReadableText()}</b>)", ImageCode.Frage, "Löschen", "Abbruch") != 0) { return; }
        } else {
            if (Forms.MessageBox.Show($"{r.Count} Zeilen wirklich löschen?", ImageCode.Frage, "Löschen", "Abbruch") != 0) { return; }
        }

        var m = tb.Row.RemoveRange(r, "Benutzer: löschen Befehl");

        if (m.IsFailed) {
            NotEditableInfo(m.FailedReason);
        }
    }

    public static void ContextMenu_EditColumnProperties(object? sender, ContextMenuEventArgs e) {
        var (column, row, _, tableView, _) = GetContextData(e.HotItem);
        EditColumnProperties(column, row, tableView);
    }

    public static void ContextMenu_ExecuteScript(object? sender, ContextMenuEventArgs e) {
        var (_, row, rows, tableView, _) = GetContextData(e.HotItem);

        if (tableView?.Table is not { IsDisposed: false } tb) { return; }

        var sc = tb.EventScript.GetByKey(e.Item.KeyName);
        if (sc is null || sc.Table is not { IsDisposed: false }) {
            QuickNote.Show(NoteSymbols.Critical, "Fehler");
            return;
        }

        if (sc.NeedRow) {
            DoScript(RowsFromContext(row, rows), false, sc, sc.KeyName);
            return;
        }
        if (TableViewForm.EditableErrorMessage(sc.Table, null)) { return; }

        var s = tb.ExecuteScript(sc, !sc.ValuesReadOnly, null, null, true, true, false, null);

        if (!s.Failed) {
            SuccessMessage(s);
        } else {
            Forms.MessageBox.Show("Skript abgebrochen:\r\n" + s.ProtocolText, ImageCode.Kreuz, "OK");
        }
    }

    /// <summary>
    /// Erzeugt den Kontext für ein Rechtsklick-Menü. Für virtuelle Spalten wird das ViewItem gesetzt, sonst das ColumnItem.
    /// </summary>
    public static object ContextMenuItemGenerate(TableView tableView, ColumnViewItem? viewItem, ColumnItem? column, RowItem? row, IReadOnlyList<RowItem>? visibleRows) => new { Column = column, Row = row, VisibleRows = visibleRows, TableView = tableView, ViewItem = viewItem };

    public static string? CopyToClipboard(ColumnItem? column, RowItem? row, bool meldung, Point cellScreen = default) {
        if (row is not { IsDisposed: false } || column is not { IsDisposed: false, Table: { IsDisposed: false } tb } || row.Table != tb) {
            if (meldung) { QuickNote.Show(NoteSymbols.Warning, "Nicht möglich", cellScreen.X + 5, cellScreen.Y); }
            return null;
        }

        // Klartext mit Windows-Zeilenumbrüchen für externe Anwendungen.
        var value = row.CellGetString(column);
        if (!CopytoClipboard(value.Replace("\r\n", "\r").Replace("\r", "\r\n"))) {
            if (meldung) { QuickNote.Show(NoteSymbols.Critical, "Fehler beim Kopieren", cellScreen.X + 5, cellScreen.Y); }
            return null;
        }

        if (meldung) { QuickNote.Show(NoteSymbols.Ok, "Kopiert", cellScreen.X + 5, cellScreen.Y); }
        return value;
    }

    public static void DoUndo(ColumnItem? column, RowItem? row) {
        if (column is not { IsDisposed: false }) { return; }
        if (row is not { IsDisposed: false }) { return; }
        if (!column.SaveContent) { return; }

        if (column.RelationType == RelationType.CellValues) {
            var (lcolumn, lrow, _, _) = row.LinkedCellData(column, true, false, false);
            if (lcolumn is not null && lrow is not null) { DoUndo(lcolumn, lrow); }
            return;
        }

        // Nur das Fragment-Format führt eine auswertbare Änderungs-Historie.
        if (column.Table is not { IsDisposed: false } ctb) { return; }

        // Zell-Kette des Pfades: Zeile [RowKey] -> Spalte [ColumnKey]; das
        // Blatt liefert Wert und Meta. Neueste Einträge zuerst.
        List<(string Typ, string Key)> kette = [
            ("Rows", string.Empty),
            ("Row", row.KeyName),
            ("ColumnKey", column.KeyName)
        ];
        var changes = FragmentChanges.Of<Table>(ctb.Undos, kette);
        changes.Reverse();

        if (changes.Count == 0) {
            Forms.MessageBox.Show("Keine vorherigen Inhalte<br>(mehr) vorhanden.", ImageCode.Information, "OK");
            return;
        }

        var tb = Get();
        var colFirst = tb.Column.Add("ID", "ID", TextOneLineColumnFormat.Instance);
        var colDate = tb.Column.Add("Aenderdatum", "Änder-\rdatum", DateTimeColumnFormat.Instance);
        var colAnderer = tb.Column.Add("Aenderer", "Änderer", TextOneLineColumnFormat.Instance);
        var colComment = tb.Column.Add("Kommentar", "Kommentar", TextOneLineColumnFormat.Instance);
        var colText = tb.Column.Add("VorherigerText", "Geändert zu", column);

        if (colText is { IsDisposed: false }) {
            colText.DefaultRenderer = column.DefaultRenderer;
            colText.RendererSettings = column.RendererSettings;
            colText.MultiLine = column.MultiLine;
            colText.ScriptType = ScriptType.Nicht_vorhanden;
        }

        if (colFirst is { IsDisposed: false }) {
            colFirst.IsFirst = true;
        }

        tb.Column.DisableAllEditing();

        var co = 0;
        foreach (var eintrag in changes) {
            co++;
            var r = tb.Row.Add("UndoRow_" + co, string.Empty);
            if (r is not { IsDisposed: false }) { continue; }
            if (colDate is { IsDisposed: false }) { r.CellSet(colDate, eintrag.ZeitUtc, string.Empty); }
            if (colAnderer is { IsDisposed: false }) { r.CellSet(colAnderer, eintrag.Benutzer, string.Empty); }
            if (colComment is { IsDisposed: false }) { r.CellSet(colComment, eintrag.Kommentar, string.Empty); }
            if (colText is { IsDisposed: false }) { r.CellSet(colText, eintrag.Wert, string.Empty); }
        }

        tb.Repair();

        tb.ColumnArrangements.EventSuppressor.Suppress();
        try {
            if (tb.ColumnArrangements.Count > 1 && tb.ColumnArrangements[1] is { } ansicht1) {
                ansicht1.ShowColumns("Aenderdatum", "Aenderer", "Kommentar", "VorherigerText");
                ansicht1.ScaleToFit = ScaleToFitMode.Aggressiv;
            }
        } finally {
            _ = tb.ColumnArrangements.EventSuppressor.Resume();
        }

        tb.SortDefinition?.Update(new RowSortDefinition(tb, colDate, true), "Rückholung eines vorherigen Eintrags");

        var selected = InputBoxTableSelect.Show("Vorherigen Eintrag wählen:", tb);

        if (selected is not { IsDisposed: false }) {
            tb.Dispose();
            return;
        }

        var chosenValue = selected.CellGetString(colText);

        // Der Kommentar des gewählten Eintrags wandert in den Undo-Journal-Satz —
        // die Historie bleibt damit nachvollziehbar (WO/WARUM die Rückholung geschah).
        var chosenComment = colComment is { IsDisposed: false } cc ? selected.CellGetString(cc) : string.Empty;
        row.CellSet(column, chosenValue, "Undo-Befehl: " + chosenComment);
        tb.Dispose();
    }

    /// <summary>
    /// Öffnet den Spalten-Editor; bei verlinkten Zellspalten wird vorab geklärt, welche Spalte bearbeitet wird.
    /// </summary>
    public static void EditColumnProperties(ColumnItem? column, RowItem? row, TableView? tableView) {
        if (column is not { IsDisposed: false }) { return; }

        if (TableViewForm.EditableErrorMessage(column.Table, null)) { return; }

        ColumnItem? columnLinked = null;
        var posError = false;

        if (column.RelationType == RelationType.CellValues && row is not null) {
            (columnLinked, _, _, _) = row.LinkedCellData(column, true, false, false);
            posError = true;
        }

        var bearbColumn = column;
        if (columnLinked is not null) {
            columnLinked.Repair();
            if (!columnLinked.IsOk()) {
                bearbColumn = columnLinked;
                Forms.MessageBox.Show("Zuerst muss die verlinkte Spalte\rrepariert werden.", ImageCode.Information, "Ok");
            } else if (Forms.MessageBox.Show("Welche Spalte bearbeiten?", ImageCode.Frage, "Spalte in dieser Tabelle", "Verlinkte Spalte") == 1) {
                bearbColumn = columnLinked;
            }
        } else {
            if (posError) {
                Notification.Show(
                    "Keine aktive Verlinkung.<br>Spalte in dieser Tabelle wird angezeigt.<br><br>Ist die Ziel-Zelle in der Ziel-Tabelle vorhanden?",
                    ImageCode.Information);
            }
        }

        column.Repair();

        using var w = new ColumnEditor(bearbColumn, tableView);
        w.ShowDialog();

        bearbColumn.Repair();
    }

    public static (ColumnItem? column, RowItem? row, IReadOnlyList<RowItem> rows, TableView? tableView, ColumnViewItem? viewItem) GetContextData(object? context) {
        if (context is null) { return (null, null, [], null, null); }
        dynamic ctx = context;
        ColumnItem? column = ctx.Column;
        RowItem? row = ctx.Row;
        var visibleRows = (IReadOnlyList<RowItem>?)ctx.VisibleRows;
        var rows = visibleRows ?? [];
        TableView tableView = ctx.TableView;
        ColumnViewItem? viewItem = ctx.ViewItem;
        return (column, row, rows, tableView, viewItem);
    }

    public static void ImportCsv(Table table, string csvtxt) {
        using ImportCsv x = new(table, csvtxt);
        x.ShowDialog();
    }

    /// <summary>
    /// Prüft Rechte, Sperren und verknüpfte Zellen vor einer Bearbeitung.
    /// </summary>
    public static string IsCellEditable(ColumnItem? column, RowItem? row, string? newChunkValue) {
        HashSet<(ColumnItem Column, RowItem Row)>? visited = null;
        while (true) {
            if (column is not { IsDisposed: false, Table: { IsDisposed: false } tb }) { return "Es ist keine Spalte ausgewählt."; }
            var error = CellPermissionError(tb, column, row, newChunkValue);
            if (error.Length > 0) { return visited is null ? error : "Die verlinkte Zelle kann nicht bearbeitet werden: " + error; }

            if (column.RelationType != RelationType.CellValues) {
                // Bei einer neuen Zeile kann der Ziel-Chunk noch unbekannt sein.
                if (row?.ChunkValue is { } oldChunk && oldChunk != newChunkValue && tb.IsValueEditable(oldChunk) is { Length: > 0 } oldError) { return oldError; }
                error = tb.IsValueEditable(newChunkValue);
                return visited is not null && error.Length > 0 ? "Die verlinkte Zelle kann nicht bearbeitet werden: " + error : error;
            }

            if (tb.IsGenericEditable(false) is { Length: > 0 } f) { return $"Tabellensperre: {f}"; }
            if (row is null) { return "Verlinkungs-Fehler"; }
            if (!(visited ??= []).Add((column, row))) { return "Zyklische Zellverknüpfung."; }

            var (lcolumn, lrow, info, canrepair) = row.LinkedCellData(column, false, false, false);
            if (!string.IsNullOrEmpty(info) && !canrepair) { return info; }
            if (lcolumn?.Table is not { IsDisposed: false }) { return "Verknüpfte Tabelle verworfen."; }
            if (lrow is null) { return canrepair ? string.Empty : "Allgemeiner Fehler."; }

            column = lcolumn;
            row = lrow;
            newChunkValue = lrow.ChunkValue;
        }
    }

    /// <summary>
    /// Prüft die Berechtigungen der Zeile und Spalte ohne Zugriff auf den Chunk-Ordner.
    /// </summary>
    internal static string CellPermissionError(Table tb, ColumnItem column, RowItem? row, string? newChunkValue) {
        if (row is { IsDisposed: true }) { return "Die Zeile wurde verworfen."; }
        if (row is not null && row.Table != tb) { return "Die Zeile gehört zu einer anderen Tabelle."; }

        var strategy = ControlStrategy.Cached(column.ControlStrategy);
        if (!strategy.SupportsValueChange && !tb.PowerEdit) { return strategy.NotEditableReason; }

        if (row is null) {
            if (tb.Column.First is not { IsDisposed: false } firstcol || firstcol != column) {
                return "Neue Zeilen müssen mit der ersten Spalte beginnen.";
            }

            if (!tb.PermissionCheck(tb.PermissionGroupsNewRow, null, true)) {
                return "Sie haben nicht die nötigen Rechte, um neue Zeilen anzulegen.";
            }

            if (tb.Column.ChunkValueColumn is { } cvc && cvc != firstcol && newChunkValue is { Length: 0 }) { return "Chunk-Wert fehlt."; }
        } else if (!tb.PowerEdit && !column.EditAllowedDespiteLock && tb.Column.SysLocked is { } locked && column != locked && row.CellGetBoolean(locked)) {
            return "Da die Zeile als abgeschlossen markiert ist, kann die Zelle nicht bearbeitet werden.";
        }

        if (!tb.PermissionCheck(column.PermissionGroupsChangeCell, row, true)) {
            return "Sie haben nicht die nötigen Rechte, um diesen Wert zu ändern.";
        }

        return string.Empty;
    }

    public static List<string> Permission_AllUsed(bool mitRowCreator) {
        var l = new List<string>();

        foreach (var thisTb in Table.AllInstances()) {
            if (!thisTb.IsDisposed) {
                l.AddRange(Permission_AllUsedInThisTable(thisTb, mitRowCreator));
            }
        }

        return RepairUserGroups(l);
    }

    public static List<string> Permission_AllUsedInThisTable(Table tb, bool mitRowCreator) {
        List<string> e = [];
        foreach (var thisColumnItem in tb.Column) {
            if (thisColumnItem is not null) {
                e.AddRange(thisColumnItem.PermissionGroupsChangeCell);
            }
        }
        e.AddRange(tb.PermissionGroupsNewRow);
        e.AddRange(tb.TableAdmin);

        foreach (var thisArrangement in tb.ColumnArrangements) {
            e.AddRange(thisArrangement.PermissionGroups_Show);
        }

        foreach (var thisEv in tb.EventScript) {
            e.AddRange(thisEv.UserGroups);
        }

        e.Add(Everybody);
        e.Add("#User: " + UserName);

        // Die Gruppe der Kommandozeilen-Prozesse.
        e.Add(Cli);

        if (mitRowCreator) {
            e.Add("#RowCreator");
        } else {
            e.RemoveString("#RowCreator", false);
        }
        e.Add(UserGroup);
        e.RemoveString(Administrator, false);

        return RepairUserGroups(e);
    }

    public static Renderer.Renderer RendererOf(ColumnItem? column, string style) {
        if (column is null || string.IsNullOrEmpty(column.DefaultRenderer)) { return Renderer.Renderer.Default; }
        return RendererOf(column.DefaultRenderer, column.RendererSettings, style);
    }

    /// <summary>
    /// Erzeugt einen Renderer aus Typname und Einstellungen. Für virtuelle Spalten ohne ColumnItem. Fallback: Standard-Renderer.
    /// </summary>
    public static Renderer.Renderer RendererOf(string? rendererString, string rendererSettings, string style) {
        if (string.IsNullOrEmpty(rendererString)) { return Renderer.Renderer.Default; }

        var renderer = ParseableItem.NewByTypeName<Renderer.Renderer>(rendererString);
        if (renderer is null) { return Renderer.Renderer.Default; }

        if (!renderer.Parse(rendererSettings)) { return Renderer.Renderer.Default; }
        renderer.SheetStyle = style;

        return renderer;
    }

    public static void SearchNextText(string searchTxt, TableView tableView, ColumnViewItem? column, RowTableElement? row, out ColumnViewItem? foundColumn, out RowTableElement? foundRow, bool vereinfachteSuche) {
        // Standard-Rückgabe: nichts gefunden
        foundColumn = null;
        foundRow = null;

        if (tableView.Table is not { IsDisposed: false } tb) {
            QuickNote.Show(NoteSymbols.Critical, "Tabellen-Fehler");
            return;
        }

        searchTxt = searchTxt.Trim();
        if (tableView.CurrentArrangement is not { IsDisposed: false } ca) {
            QuickNote.Show(NoteSymbols.Critical, "Ansichts-Fehler");
            return;
        }

        row ??= tableView.View_RowLast();
        column ??= ca.Last();

        if (string.IsNullOrEmpty(searchTxt)) {
            var cp = tableView.CursorPosRow?.ControlPosition(tableView.Zoom, tableView.OffsetX, tableView.OffsetY) ?? Rectangle.Empty;
            var sp = tableView.PointToScreen(new Point(tableView.CursorPosColumn?.ControlColumnRight(tableView.OffsetX) ?? 0, cp.Y));
            QuickNote.Show(NoteSymbols.Warning, "Eingabe nötig", sp.X + 5, sp.Y);
            return;
        }

        // Für vereinfachte Suche vorberechnen (unveränderlich innerhalb der Schleife)
        var searchTxtVereinfacht = vereinfachteSuche ? searchTxt.StarkeVereinfachung(" ,", true) : string.Empty;

        var rowsChecked = 0;
        do {
            column = ca.NextVisible(column);

            var renderer = column?.GetRenderer(tableView.SheetStyle);

            if (column is null) {
                column = ca.First();
                if (rowsChecked > tb.Row.Count + 1) { return; }
                rowsChecked++;
                row = tableView.View_NextRow(row) ?? tableView.View_RowFirst();
            }

            var tmprow = row?.Row;
            //if (column?.Column is { Function: ColumnFunction.Verknüpfung_zu_anderer_Tabellex } cv) {
            //    var (contentHolderCellColumn, contentHolderCellRow, _, _) = CellCollection.LinkedCellData(cv, tmprow, false, false);

            //    if (contentHolderCellColumn is not null && contentHolderCellRow is not null) {
            //        ist1 = contentHolderCellRow.CellGetString(contentHolderCellColumn);
            //        if (renderer is not null) {
            //            ist2 = renderer.ValueReadable(contentHolderCellRow.CellGetString(contentHolderCellColumn),
            //                ShortenStyle.Both, contentHolderCellColumn.DoOpticalTranslation);
            //        }
            //    }
            //} else {
            if (tmprow is null || column?.Column is not { IsDisposed: false } c) { continue; }

            var ist1 = tmprow.CellGetString(c);
            var ist2 = renderer?.ValueReadable(ist1, ShortenStyle.Both, c.DoOpticalTranslation) ?? string.Empty;

            // Bei formatierten Spalten den Klartext für die Suche verwenden
            if (c.TextFormatingAllowed) {
                var l = new ExtText(Design.TextBox, States.Standard) {
                    HtmlText = ist1
                };
                ist1 = l.PlainText;
            }

            // Allgemeine Prüfung und Prüfung mit Ersetzungen / Prefix / Suffix
            var comparison = StringComparison.OrdinalIgnoreCase;
            if (ist1.Contains(searchTxt, comparison) || ist2.Contains(searchTxt, comparison)) {
                foundColumn = column;
                foundRow = row;
                return;
            }

            // Prüfung mit starker Vereinfachung
            if (vereinfachteSuche && !string.IsNullOrEmpty(searchTxtVereinfacht) &&
                ist2.StarkeVereinfachung(" ,", true).Contains(searchTxtVereinfacht, comparison)) {
                foundColumn = column;
                foundRow = row;
                return;
            }
            //}
        } while (true);
    }

    //    return renderer.GetSizeOfCellContent(column, row.CellGetString(column), Design.Table_Cell, States.Standard,
    //        column.BehaviorOfImageAndText, column.DoOpticalTranslation, column.OpticalReplace, tb.GlobalScale, column.ConstantHeightOfImageCode);
    //}
    public static void Table_CanDoScript(object? sender, CanDoScriptEventArgs e) {
        if (!string.IsNullOrEmpty(e.CancelReason)) { return; }

        if (sender is not Table tbl) { return; }
        if (!FormManager.Running) { e.CancelReason = "Programm wird beendet"; return; }

        // prepare_formula (Zeilenvalidierung) darf auch bei geöffneten Editoren laufen.
        if (e.ScriptType == ScriptEventTypes.prepare_formula) { return; }

        foreach (var thisf in FormManager.Forms) {
            if (thisf is TableHeadEditor) { e.CancelReason = "Head Editor geöffnet"; return; }
            if (thisf is TableScriptEditorForm tsf && tsf.Object != tbl) { e.CancelReason = "Fremder Skript Editor geöffnet"; return; }
        }
    }

    //    if (column.Function == ColumnFunction.Verknüpfung_zu_anderer_Tabellex) {
    //        var (lcolumn, lrow, _, _) = CellCollection.LinkedCellData(column, row, false, false);
    //        return lcolumn is not null && lrow is not null ? ContentSize(lcolumn, lrow, renderer)
    //            : new CanvasSize(16, 16);
    //    }
    public static string Table_NeedPassword() => InputBox.Show("Bitte geben sie das Passwort ein,<br>um Zugriff auf diese Tabelle<br>zu erhalten:", string.Empty, BlueBasics.Classes.Formats.TextFormat.Instance);

    public static void WriteColumnArrangementsInto(ComboBox? columnArrangementSelector, Table? table, string showingKey) {
        if (columnArrangementSelector is not { IsDisposed: false }) { return; }

        columnArrangementSelector.AutoSort = false;

        columnArrangementSelector.ItemClear();
        columnArrangementSelector.DropDownStyle = DropDownMode.DropDownList;

        if (table is { IsDisposed: false } tb) {
            foreach (var thisArrangement in tb.ColumnArrangements) {
                if (tb.PermissionCheck(thisArrangement.PermissionGroups_Show, null, true)) {
                    var item = ItemOf(thisArrangement as IReadableTextWithKey);

                    // Ansicht 0 bleibt an ihrer Position; ab Ansicht 1 darf umgeordnet
                    // werden. Entfernen bleibt für die Ansichten 0 und 1 gesperrt.
                    switch (tb.ColumnArrangements.IndexOf(thisArrangement)) {
                        case 0:
                            item.MoveLocked = true;
                            item.RemoveLocked = true;
                            break;

                        case 1:
                            item.RemoveLocked = true;
                            break;
                    }

                    columnArrangementSelector.ItemAdd(item);
                }
            }
        }

        columnArrangementSelector.Enabled = columnArrangementSelector.ItemCount > 1;

        if (columnArrangementSelector[showingKey] is null) {
            showingKey = columnArrangementSelector.ItemCount > 1 && columnArrangementSelector[1] is { } second ? second.KeyName ?? string.Empty : string.Empty;
        }

        columnArrangementSelector.Text = showingKey;
    }

    public (ColumnViewItem? column, TableElement? row) CellOnLastMouseDown() {
        var row = RowItemAtPosition(MouseDownData?.ControlY ?? 0);
        return (ColumnOnCoordinate(CurrentArrangement, MouseDownData, row), row);
    }

    /// <summary>
    /// Liefert das Bildschirm-Rechteck der Zelle, wenn Spalte und Zeile aktuell angezeigt werden, sonst null.
    /// </summary>
    public Rectangle? CellScreenRectangle(ColumnItem column, RowItem row) {
        Develop.DebugPrint_InvokeRequired(InvokeRequired, false);
        if (!Visible || IsDisposed || Table is not { IsDisposed: false } tb || row.Table != tb || column.Table != tb) { return null; }
        if (CurrentArrangement is not { IsDisposed: false } ca) { return null; }

        var vi = ca[column];
        if (vi is not { IsDisposed: false }) { return null; }

        if (GetRow(row, null) is not { Visible: true } rli) { return null; }

        var rowPos = rli.ControlPosition(Zoom, OffsetX, OffsetY);
        var cell = new Rectangle(vi.ControlColumnLeft(OffsetX), rowPos.Y, vi.ControlColumnWidth(), rowPos.Height);
        if (!cell.IntersectsWith(ClientRectangle)) { return null; }

        return RectangleToScreen(cell);
    }

    public void CheckView() {
        var tb = Table;
        if (CursorPosColumn?.Column?.Table != tb) { CursorPosColumn = null; }
        if (CursorPosRow?.Row.Table != tb) { CursorPosRow = null; }

        if (CurrentArrangement is { IsDisposed: false } ca && tb is not null) {
            if (!tb.PermissionCheck(ca.PermissionGroups_Show, null, true)) { Arrangement = string.Empty; }
        } else {
            Arrangement = string.Empty;
        }
    }

    public void CollapesAll() {
        var did = false;

        if (AllViewItems is not { } avi) { return; }

        // Wiederholte Kapitel: alle sichtbaren Block-Header einklappen. Der Zustand
        // wird pro Block in _collapsedBlockFirstRowKeys gespeichert.
        if (CurrentArrangement is { ChaptersUnique: false }) {
            foreach (var thisItem in _sortedViewItems) {
                if (thisItem is RowCaptionTableElement { IsDisposed: false } rcli
                    && GetChapterBlockRows(rcli) is { Count: > 0 } blockRows
                    && blockRows[0] is { IsDisposed: false } firstRow) {
                    did |= _collapsedBlockFirstRowKeys.Add(firstRow.KeyName);
                }
            }
        } else {
            foreach (var thisItem in avi.Values) {
                if (thisItem is RowCaptionTableElement { IsDisposed: false, IsExpanded: true } rcli) { rcli.IsExpanded = false; did = true; }
            }
        }

        if (did) { Invalidate_AllViewItems(false); }
    }

    public void CursorPos_Set(ColumnViewItem? column, TableElement? row, bool ensureVisible) {
        if (IsDisposed || Table is not { IsDisposed: false } || row is null || column is null ||
            CurrentArrangement is not { IsDisposed: false } ca2 || !ca2.Contains(column) ||
            AllViewItems is not { } avi || !avi.TryGetValue(row.KeyName, out var current) || current != row) {
            // Verwaiste Referenzen über die stabile RowItem-/ColumnItem-Identität migrieren.
            var oldRli = row as RowTableElement;
            var colItem = column?.Column;
            var rowItem = oldRli?.Row;
            var chapter = oldRli?.AlignsToChapter;
            var ca = CurrentArrangement;
            var freshCol = colItem is { IsDisposed: false } && ca is { IsDisposed: false } ? ca[colItem] : null;
            // _rowLookup umgehen: bei mehrfacher Anzeige einer Row würde sonst das falsche Kapitel geliefert.
            var freshRow = rowItem is { IsDisposed: false } ? GetRow(rowItem, chapter) : null;

            if (freshCol is not null && freshRow is not null
                && ca is { IsDisposed: false } && ca.Contains(freshCol)
                && AllViewItems is { } avi2 && avi2.TryGetValue(freshRow.KeyName, out var refreshed) && refreshed == freshRow) {
                column = freshCol;
                row = freshRow;
            } else {
                column = null;
                row = null;
            }
        }

        var sameRow = CursorPosRow == row;

        if (CursorPosColumn == column && CursorPosRow == row) { return; }
        QuickInfo = string.Empty;
        CursorPosColumn = column;
        CursorPosRow = row as RowTableElement;

        //if (CursorPosColumn != column) { return; }

        if (IsDisposed || Table is not { IsDisposed: false }) { return; }

        DoCursorPos();

        if (ensureVisible) {
            EnsureVisible(CursorPosColumn, CursorPosRow);
        }
        Invalidate();

        OnSelectedCellChanged(new CellExtEventArgs(CursorPosColumn, CursorPosRow));

        if (!sameRow) {
            OnSelectedRowChanged(new RowNullableEventArgs(CursorPosRow?.Row));
        }
    }

    /// <summary>
    /// Repariert die Spalte und öffnet den Spalten-Editor.
    /// </summary>
    public void EditColumn(ColumnItem column) {
        column.Repair();
        using var editor = new ColumnEditor(column, this);
        editor.ShowDialog();
        column.Repair();
        InvalidateCurrentArrangement();
    }

    public bool EnsureVisible(ColumnViewItem? viewItem, TableElement? row) => EnsureVisible(viewItem) && EnsureVisible(row);

    public void ExpandAll() {
        var did = false;

        if (AllViewItems is not { } avi) { return; }

        // Wiederholte Kapitel: alle Block-Zustände verwerfen, damit jeder Block
        // ausgeklappt wird.
        if (CurrentArrangement is { ChaptersUnique: false }) {
            did = _collapsedBlockFirstRowKeys.Count > 0;
            _collapsedBlockFirstRowKeys.Clear();
        } else {
            foreach (var thisItem in avi.Values) {
                if (thisItem is RowCaptionTableElement { IsDisposed: false, IsExpanded: false } rcli) { rcli.IsExpanded = true; did = true; }
            }
        }

        if (did) {
            CursorPos_Reset(); // Wenn eine Zeile markiert ist, man scrollt und expandiert, springt der Screen zurück, was sehr irriteiert

            Invalidate_AllViewItems(false);
        }
    }

    public string Export_CSV(FirstRow firstRow) => Table is null ? string.Empty : CsvHelper.ExportCsv(Table, firstRow, CurrentArrangement?.ListOfUsedColumn(), RowsVisibleUnique());

    public string Export_CSV(FirstRow firstRow, ColumnItem onlyColumn) {
        if (IsDisposed || Table is not { IsDisposed: false }) { return string.Empty; }
        List<ColumnItem> l = [onlyColumn];
        return CsvHelper.ExportCsv(Table, firstRow, l, RowsVisibleUnique());
    }

    public void Export_HTML(string filename = "", bool execute = true) {
        if (IsDisposed || Table is not { IsDisposed: false } tb) { return; }
        if (CurrentArrangement is not { IsDisposed: false } ca) { return; }

        if (string.IsNullOrEmpty(filename)) { filename = TempFile(string.Empty, string.Empty, "html"); }

        if (string.IsNullOrEmpty(filename)) {
            filename = TempFile(string.Empty, "Export", "html");
        }

        var da = new Html(tb.KeyName.FileNameWithoutSuffix());
        da.AddCaption(tb.Caption);
        da.TableBeginn();

        #region Spaltenköpfe

        da.RowBeginn();
        foreach (var thisColumn in ca) {
            if (thisColumn.Column is not null) {
                da.CellAdd(thisColumn.Column.ReadableText().Replace(";", "<br>"), thisColumn.Column.BackColor);
            }
        }

        da.RowEnd();

        #endregion

        #region Zeilen

        if (AllViewItems is { } avi) {
            foreach (var thisItem in avi.Values) {
                if (thisItem is RowTableElement { IsDisposed: false } rdli && rdli.Visible) {
                    da.RowBeginn();
                    foreach (var thisColumn in ca) {
                        // Column ist bei virtuellen Spalten (Pin, Nummer) null.
                        if (thisColumn.Column is { IsDisposed: false } col) {
                            da.CellAdd(string.Join("<br>", rdli.Row.CellGetList(col)), col.BackColor);
                        }
                    }

                    da.RowEnd();
                }
            }
        }

        #endregion

        da.TableEnd();
        da.AddFoot();
        da.Save(filename, execute);
    }

    /// <summary>
    /// Setzt den Fokus auf die TableView.
    /// </summary>
    public new void Focus() {
        if (Focused) { return; }
        base.Focus();
    }

    public List<ListItem>? GetContextMenuItems(object? hotItem) {
        List<ListItem> contextMenu = [];

        if (ContextMenuDefault && Table is { IsDisposed: false } tb) {
            var (column, row, _, _, viewItem) = GetContextData(hotItem);

            if (CurrentArrangement is not { } ca) { return contextMenu; }

            if (ca.Kontextmenu_Skripte.Count > 0) {
                // Benutzermenü aktiv: ausschließlich dessen Skripte anbieten —
                // und nur auf Zeilen. An allen anderen Positionen (z. B.
                // Spaltenkopf) wird kein Kontextmenü geöffnet.
                if (row is not null) {
                    foreach (var thisString in ca.Kontextmenu_Skripte) {
                        if (tb.EventScript.GetByKey(thisString, StringComparison.OrdinalIgnoreCase) is { } thiss) {
                            var enabled = thiss is { UserGroups.Count: > 0 } && tb.PermissionCheck(thiss.UserGroups, null, true) && thiss.NeedRow && thiss.IsOk();

                            contextMenu.Add(ItemOf(thiss.ReadableText(), thiss.SymbolForReadableText(), thiss.KeyName, ContextMenu_ExecuteScript, enabled, thiss.QuickInfo));
                        }
                    }
                }
                return contextMenu;
            }

            #region Pinnen

            if (row is not null) {
                contextMenu.Add(ItemOf("Anheften", true));
                if (PinnedRows.Contains(row)) {
                    contextMenu.Add(ItemOf("Zeile nicht mehr pinnen", QuickImage.Get(ImageCode.Pinnadel, IContextMenu.IconSize, ImageCode.Kreuz), ContextMenu_Unpin, true));
                } else {
                    contextMenu.Add(ItemOf("Zeile anpinnen", QuickImage.Get(ImageCode.Pinnadel, IContextMenu.IconSize, ImageCode.Häkchen), ContextMenu_Pin, true));
                }
            }

            #endregion

            #region Sortierung

            if (column is not null) {
                contextMenu.Add(ItemOf("Sortierung", true));
                contextMenu.Add(ItemOf("Sortierung zurückstetzen", QuickImage.Get("AZ|16|8|1"), ContextMenu_ResetSort, true, string.Empty));
                contextMenu.Add(ItemOf("Nach dieser Spalte aufsteigend sortieren", QuickImage.Get("AZ|16|8"), ContextMenu_SortAZ, true, string.Empty));
                contextMenu.Add(ItemOf("Nach dieser Spalte absteigend sortieren", QuickImage.Get("ZA|16|8"), ContextMenu_SortZA, true, string.Empty));
            }

            #endregion

            #region Zelle

            if (column is not null && row is not null) {
                // Editierbar im Sinne des Benutzers: IsCellEditable deckt Rechte,
                // Zeilensperren und verknüpfte Zellen ab — auch Chunk-Spalten sind
                // damit erfasst. CanBeChangedByRules regelt nur Skripte/Regeln und
                // ist hier bewusst nicht das Kriterium. Mit PowerEdit geht alles.
                var editable = tb.PowerEdit || string.IsNullOrEmpty(IsCellEditable(column, row, row.ChunkValue));

                contextMenu.Add(ItemOf("Zelle", true));

                contextMenu.Add(ItemOf("Inhalt kopieren", ImageCode.Kopieren, ContextMenu_ContentCopy, column.CanBeChangedByRules()));
                contextMenu.Add(ItemOf("Mit Textfeld bearbeiten", ImageCode.Stift, ContextMenu_ContentEditWithTextfield, editable));
                contextMenu.Add(ItemOf("Inhalt einfügen", ImageCode.Clipboard, ContextMenu_ContentPaste, editable));
                contextMenu.Add(ItemOf("Inhalt löschen", ImageCode.Radiergummi, ContextMenu_ContentDelete, editable));
                contextMenu.Add(ItemOf("Vorherigen Inhalt wiederherstellen", QuickImage.Get(ImageCode.Undo, IContextMenu.IconSize), ContextMenu_RestorePreviousContent, editable && column.SaveContent, string.Empty));
                contextMenu.Add(ItemOf("Suchen und ersetzen", QuickImage.Get(ImageCode.Lupe, IContextMenu.IconSize), ContextMenu_SearchAndReplace, tb.IsAdministrator(), string.Empty));
                contextMenu.Add(ItemOf("Zeilenschlüssel kopieren", ImageCode.Schlüssel, ContextMenu_KeyCopy, tb.IsAdministrator()));
            }

            #endregion

            #region Spalte

            if (column is not null || viewItem?.StorageKey is not null) {
                contextMenu.Add(ItemOf("Spalte", true));

                if (viewItem?.StorageKey is not null) {
                    // Virtuelle Spalten (Pin, Hinzufügen) haben kein
                    // ColumnItem. Sie können nur aus der aktuellen Anordnung
                    // ausgeblendet werden; permanente Operationen, Eigenschaften,
                    // Kopieren, Statistik etc. sind nicht möglich.
                    contextMenu.Add(ItemOf("Spalte ausblenden", QuickImage.Get(ImageCode.Spalte, IContextMenu.IconSize, ImageCode.Kreuz), ContextMenu_HideOrDeleteColumn, tb.IsAdministrator()));
                } else {
                    contextMenu.Add(ItemOf("Spalteneigenschaften bearbeiten", QuickImage.Get(ImageCode.Spalte, IContextMenu.IconSize, ImageCode.Stift), ContextMenu_EditColumnProperties, tb.IsAdministrator()));

                    if (IsAnsicht0(ca)) {
                        contextMenu.Add(ItemOf("Spalte permanent löschen", ImageCode.Papierkorb, ContextMenu_HideOrDeleteColumn, tb.IsAdministrator()));
                    } else {
                        contextMenu.Add(ItemOf("Spalte ausblenden", QuickImage.Get(ImageCode.Spalte, IContextMenu.IconSize, ImageCode.Kreuz), ContextMenu_HideOrDeleteColumn, tb.IsAdministrator()));
                    }

                    contextMenu.Add(ItemOf("Spalte erstellen / einblenden", ImageCode.PlusZeichen, ContextMenu_NewColumn, tb.IsAdministrator()));
                    contextMenu.Add(ItemOf("Spalteninhalt anzeigen", ImageCode.Lupe, ContextMenu_ShowAll, tb.IsAdministrator()));
                    contextMenu.Add(ItemOf("Statistik", QuickImage.Get(ImageCode.Balken, IContextMenu.IconSize), ContextMenu_Statistics, tb.IsAdministrator(), string.Empty));
                    contextMenu.Add(ItemOf("Summe", ImageCode.Summe, ContextMenu_Sum, tb.IsAdministrator()));
                }
            }

            #endregion

            if (row is not null) {
                contextMenu.Add(ItemOf("Zeile", true));

                contextMenu.Add(ItemOf("Zeile löschen", QuickImage.Get(ImageCode.Zeile, IContextMenu.IconSize, ImageCode.Kreuz), ContextMenu_DeleteRow, tb.IsAdministrator() && tb.IsThisScriptOk(ScriptEventTypes.row_deleting, true), string.Empty));
                contextMenu.Add(ItemOf("Komplette Datenüberprüfung", QuickImage.Get(ImageCode.HäkchenDoppelt, IContextMenu.IconSize), ContextMenu_DataValidation, tb.CanDoValueChangedScript(true), string.Empty));

                var didmenu = false;
                foreach (var thiss in tb.EventScript) {
                    if (thiss is { UserGroups.Count: > 0 } && tb.PermissionCheck(thiss.UserGroups, null, true) && thiss.NeedRow && thiss.IsOk()) {
                        if (!didmenu) {
                            contextMenu.Add(ItemOf("Skripte", true));
                            didmenu = true;
                        }
                        var enabled = thiss is { UserGroups.Count: > 0 } && tb.PermissionCheck(thiss.UserGroups, null, true) && thiss.NeedRow && thiss.IsOk();
                        contextMenu.Add(ItemOf("Skript: " + thiss.ReadableText(), thiss.SymbolForReadableText(), thiss.KeyName, ContextMenu_ExecuteScript, enabled, thiss.QuickInfo));
                    }
                }
            }
        }

        return contextMenu;
    }

    public void ImportClipboard() {
        Develop.DebugPrint_InvokeRequired(InvokeRequired, false);
        if (!Clipboard.ContainsText()) {
            QuickNote.Show(NoteSymbols.Warning, "Kein Text");
            return;
        }

        var nt = Clipboard.GetText();
        ImportCsv(nt);
    }

    public void ImportCsv(string csvtxt) {
        if (IsDisposed || Table is not { IsDisposed: false } tb) { return; }
        ImportCsv(tb, csvtxt);
    }

    public void InvalidateCurrentArrangement() {
        _currentArrangement = null;
        Invalidate_AllViewItems(false); // Spaltenbreite, Slider
        Invalidate();
    }

    /// <summary>
    /// Prüft die Editierbarkeit auf Tabellen-Ebene und zusätzlich, ob die Zelle
    /// in der aktuellen Ansicht liegt und sichtbar ist. Mit maychangeview wird
    /// die Zelle vorher ggf. sichtbar gescrollt.
    /// Gibt einen Fehlergrund oder einen leeren String zurück.
    /// </summary>
    public string IsCellEditableInView(ColumnViewItem? cellInThisTableColumn, RowTableElement? cellInThisTableRow, string? newChunkVal, bool maychangeview) {
        if (IsCellEditable(cellInThisTableColumn?.Column, cellInThisTableRow?.Row, newChunkVal) is { Length: > 0 } f) { return f; }

        // Chunk-Ladevorgang kann Invalidate_CurrentArrangement auslösen, danach ColumnViewItem neu auflösen.
        if (cellInThisTableColumn?.Column is { IsDisposed: false } col) {
            cellInThisTableColumn = CurrentArrangement?[col];
        }

        if (cellInThisTableColumn is null) {
            return "Keine Spalte angekommen.";
        }

        if (CurrentArrangement is not { IsDisposed: false } ca || !ca.Contains(cellInThisTableColumn)) {
            return "Ansicht veraltet";
        }

        //var visCanvasArea = AvailableControlPaintArea.ControlToCanvas(Zoom, OffsetX, OffsetY).ToRect();

        if (cellInThisTableRow is not null) {
            if (maychangeview && !EnsureVisible(cellInThisTableColumn, cellInThisTableRow)) {
                return "Zelle konnte nicht angezeigt werden.";
            }

            //var realHead = cellInThisTableColumn.RealHead(Zoom, OffsetX);
            //if (realHead.Right < 0 || realHead.Left > DisplayRectangle.Width) {
            //    return "Spalte konnte nicht angezeigt werden.";
            //}

            if (!cellInThisTableRow.IsVisible(AvailableControlPaintArea, Zoom, OffsetX, OffsetY)) {
                return "Die Zeile wird nicht angezeigt.";
            }
        } else {
            if (maychangeview && !EnsureVisible(cellInThisTableColumn)) {
                return "Zelle konnte nicht angezeigt werden.";
            }
        }

        return string.Empty;
    }

    public void OpenSearchAndReplaceInCells() {
        if (Table is not { IsDisposed: false } tb || !string.IsNullOrEmpty(tb.IsGenericEditable(false))) { return; }

        if (!Table.IsAdministrator()) { return; }

        IUniqueWindowExtension.ShowOrCreate<SearchAndReplaceInCells>(this);
    }

    public void OpenSearchAndReplaceInTbScripts() {
        // Öffnen und Suchen immer erlauben; das Schreiben (Ersetzen/Fehler bereinigen)
        // prüft die Editierbarkeit pro Tabelle im Dialog selbst.
        if (!IsAdministrator()) { return; }

        IUniqueWindowExtension.ShowOrCreate<SearchAndReplaceInTbScripts>(null);
    }

    public void OpenSearchInCells() => IUniqueWindowExtension.ShowOrCreate<OpenSearchInCells>(this);

    public void Pin(IReadOnlyList<RowItem>? rows) {
        // Arbeitet mit Rows, weil nur eine Anpinngug möglich ist
        rows ??= [];

        rows = [.. rows.Distinct()];
        if (!rows.IsDifferentTo(PinnedRows)) { return; }

        PinnedRows.Clear();
        PinnedRows.AddRange(rows);
        Invalidate_AllViewItems(false);
        OnPinnedChanged();
    }

    public void PinAdd(RowItem? row) {
        if (row is not { IsDisposed: false }) { return; }
        if (PinnedRows.Contains(row)) { return; }
        PinnedRows.Add(row);
        Invalidate_AllViewItems(false);
        OnPinnedChanged();
    }

    public void PinRemove(RowItem? row) {
        if (row is not { IsDisposed: false }) { return; }
        if (!PinnedRows.Contains(row)) { return; }
        PinnedRows.Remove(row);
        Invalidate_AllViewItems(false);
        OnPinnedChanged();
    }

    public void ResetView() {
        CancelSmoothScroll();
        _pendingSmoothScroll = false;
        Filter.Clear();
        // FilterCombined wird automatisch durch Filter.Clear() → FragmentChanged → DoFilterCombined() neu berechnet.

        PinnedRows.Clear();
        _collapsedBlockFirstRowKeys.Clear();

        Invalidate_AllViewItems(true);

        QuickInfo = string.Empty;
        SimilarityColumnItem.Reset();
        _sortDefinitionTemporary = null;
        CursorPosColumn = null;
        CursorPosRow = null;
        _arrangement = string.Empty;
        Zoom = 1f;
        OffsetX = 0;
        OffsetY = 0;

        OnViewChanged();
    }

    public IReadOnlyList<RowItem> RowsVisibleUnique() => _rowsVisibleUnique;

    public void SetView(JsonObject? view) {
        ResetView();

        if (IsDisposed || Table is not { IsDisposed: false } tb || view is null) { return; }

        var e = new JsonEventArgs(string.Empty, view);
        OnViewLoading(e);

        Arrangement = view.GetString("Arrangement");

        Filter.SuppressEvents();
        try {
            Filter.Table = Table;
            Filter.Clear();
            Filter.Parse(view.GetJson("Filters"));
        } finally {
            Filter.ResumeEvents();
        }
        DoFilterCombined();

        tb.Cell.DataOfCellKey(view.GetString("CursorPos"), out var column, out var row);
        CursorPos_Set(CurrentArrangement?[column], GetRow(row, null), false);


        _sortDefinitionTemporary = view.GetJson("TempSort") is JsonObject tempSort ? new RowSortDefinition(Table, tempSort) : null;


        foreach (var thisk in view.GetStringList("Pin")) {
            var r = tb.Row.GetByKey(thisk);
            if (r is { IsDisposed: false }) { PinnedRows.Add(r); }
        }

        CollapseThis([.. view.GetStringList("Collapsed")]);

        foreach (var thisk in view.GetStringList("CollapsedBlocks")) {
            _collapsedBlockFirstRowKeys.Add(thisk);
        }

        CurrentArrangement?.Reduce([.. view.GetStringList("Reduced")]);

        base.ParseView(view);

        CheckView();
    }

    /// <summary>
    /// Ähnlichkeits-Suche: vergleicht alle Zeilen mit der Referenzzeile,
    /// blendet die Score-Spalte ein und sortiert absteigend nach Score.
    /// </summary>
    public void SimilarRows(RowItem? referenceRow) {
        if (Table is not { IsDisposed: false } tb || referenceRow is null) { return; }

        var (scores, cellScores) = RowSimilarity.Scores(tb, referenceRow);
        SimilarityColumnItem.SetScores(tb, scores, cellScores);

        // Die Score-Spalte wird wie eine normale Spalte sortiert.
        if (CurrentArrangement?[SimilarityColumnItem.ClassId] is not { IsDisposed: false } scoreColumn) { return; }

        // Bei erneutem Aufruf bleibt die Sortierdefinition gleich, nur die Scores
        // ändern sich — die alte Definition verwerfen, damit neu sortiert wird.
        SortDefinitionTemporary = null;
        SortDefinitionTemporary = new RowSortDefinition(tb, scoreColumn, true);
    }

    /// <summary>
    /// Klappt alle Kapitel zu, falls eines ausgeklappt ist; sonst alle auf.
    /// </summary>
    public void ToggleAllChapters() {
        if (AllViewItems is not { } avi) { return; }

        var anyExpanded = false;

        if (CurrentArrangement is { ChaptersUnique: false }) {
            // Wiederholte Kapitel: ein Block ist ausgeklappt, wenn sein FirstRow-Key
            // nicht in _collapsedBlockFirstRowKeys verzeichnet ist.
            foreach (var thisItem in _sortedViewItems) {
                if (thisItem is RowCaptionTableElement { IsDisposed: false } rcli
                    && GetChapterBlockRows(rcli) is { Count: > 0 } blockRows
                    && blockRows[0] is { IsDisposed: false } firstRow
                    && !_collapsedBlockFirstRowKeys.Contains(firstRow.KeyName)) {
                    anyExpanded = true;
                    break;
                }
            }
        } else {
            foreach (var thisItem in avi.Values) {
                if (thisItem is RowCaptionTableElement { IsDisposed: false, IsExpanded: true }) {
                    anyExpanded = true;
                    break;
                }
            }
        }

        if (anyExpanded) {
            CollapesAll();
        } else {
            ExpandAll();
        }
    }

    public ColumnViewItem? View_ColumnFirst() => IsDisposed || Table is not { IsDisposed: false } ? null : CurrentArrangement is { Count: not 0 } ca ? ca[0] : null;

    public RowTableElement? View_NextRow(RowTableElement? row) {
        if (IsDisposed || Table is not { IsDisposed: false } || row is not { IsDisposed: false }) { return null; }
        _ = AllViewItems;
        var idx = _sortedViewItems.IndexOf(row);
        // Verwaiste Instanz über RowItem-Identität + Kapitel-Caption auflösen.
        if (idx < 0) {
            var fresh = GetRow(row.Row, row.AlignsToChapter);
            if (fresh is not null) {
                row = fresh;
                idx = _sortedViewItems.IndexOf(row);
            }
        }
        return idx < 0 ? null : FindVisibleRowListItem(idx + 1, 1);
    }

    public RowTableElement? View_PreviousRow(RowTableElement? row) {
        if (IsDisposed || Table is not { IsDisposed: false } || row is not { IsDisposed: false }) { return null; }
        _ = AllViewItems;
        var idx = _sortedViewItems.IndexOf(row);
        // Siehe View_NextRow.
        if (idx < 0) {
            var fresh = GetRow(row.Row, row.AlignsToChapter);
            if (fresh is not null) {
                row = fresh;
                idx = _sortedViewItems.IndexOf(row);
            }
        }
        return idx < 0 ? null : FindVisibleRowListItem(idx - 1, -1);
    }

    public RowTableElement? View_RowFirst() {
        if (IsDisposed || Table is not { IsDisposed: false }) { return null; }
        _ = AllViewItems;
        return FindVisibleRowListItem(0, 1);
    }

    public RowTableElement? View_RowLast() {
        if (IsDisposed || Table is not { IsDisposed: false }) { return null; }
        _ = AllViewItems;
        return FindVisibleRowListItem(_sortedViewItems.Count - 1, -1);
    }

    public override JsonObject ViewToJson() {
        var result = base.ViewToJson();

        result.Set("Arrangement", _arrangement);
        result.Set("Filters", Filter.ToJson());
        result.Set("Pin", PinnedRows.ToListOfString());
        result.Set("Collapsed", _collapsed);
        result.Set("CollapsedBlocks", _collapsedBlockFirstRowKeys);
        result.Set("Reduced", CurrentArrangement?.ReducedColumns().ToListOfString() ?? []);
        result.Set("TempSort", _sortDefinitionTemporary?.ToJson());
        result.Set("CursorPos", CellCollection.KeyOfCell(CursorPosColumn?.Column, CursorPosRow?.Row));

        OnViewSaving(new JsonEventArgs(string.Empty, result));

        return result;
    }

    /// <summary>
    /// Führt ein Zeilenskript für die übergebenen Zeilen aus und meldet Erfolg bzw. Fehler.
    /// </summary>
    internal static void DoScript(List<RowItem> rows, bool generic, TableScriptDescription? sc, string info) {
        var info2 = $"<b><u>{info}:</b></u>\r\n\r\n";

        if (rows.Count == 0) {
            Forms.MessageBox.Show($"{info2}Keine Zeilen zum Abarbeiten vorhanden.", ImageCode.Kreuz, "OK");
            return;
        }

        if (rows[0]?.Table is not { IsDisposed: false } tb) {
            Forms.MessageBox.Show($"{info2}Tabelle verworfen", ImageCode.Kreuz, "OK");
            return;
        }

        var f = tb.IsGenericEditable(false);
        if (!string.IsNullOrEmpty(f)) {
            Forms.MessageBox.Show($"{info2}{f}", ImageCode.Kreuz, "OK");
            RowCollection.InvalidatedRowsManager.DoAllInvalidatedRows(null, true, null);
            return;
        }

        if (!generic && sc is null) {
            Forms.MessageBox.Show($"{info2}Interner Programmfehler,\r\nkein Skript angekommen.", ImageCode.Kreuz, "OK");
            return;
        }
        foreach (var row in rows) {
            if (row.Table != tb) {
                Forms.MessageBox.Show($"{info2}Interner Programmfehler\r\nZeilen aus unterschiedlichen Datenbanken.", ImageCode.Kreuz, "OK");
                return;
            }
        }

        if (rows.Count > 1) {
            var t = string.Empty;

            var tmpsc = sc;

            if (generic) {
                var l = tb.EventScript.Get(ScriptEventTypes.value_changed);

                if (l.Count == 1) { tmpsc = l[0]; }
            }

            if (tmpsc is not null && tmpsc.StoppedTimeCount > 20) {
                var tm = Math.Round(tmpsc.AverageRunTime / 1000f * rows.Count / 60f, 1);
                t = $"\r\n<i>(geschätzte Dauer: {tm} Minuten)<i>";
            }

            if (Forms.MessageBox.Show($"<b>{info}</b>\r\nfür {rows.Count} Zeilen ausführen?{t}", ImageCode.Information, "Ja", "Nein") != 0) {
                //Forms.MessageBox.Show($"{info2}Abbruch durch Benutzer.", ImageCode.Information, "OK");
                QuickNote.Show(NoteSymbols.Critical, "Abbruch durch Benutzer");
                RowCollection.InvalidatedRowsManager.DoAllInvalidatedRows(null, true, null);
                return;
            }
        }

        var fehler = new List<ScriptEndedFeedback>();
        ScriptEndedFeedback? erfolg = null;
        Progressbar? _pg = null;

        if (rows.Count > 3) {
            _pg = Progressbar.Show(info, rows.Count);
            _pg.CancelSupported = true;
        }

        var firstRow = rows[0];
        var all = rows.Count;
        var c = 0;
        while (rows.Count > 0) {
            Develop.Message(ErrorType.Info, tb, ImageCode.Skript, $"{info}: {rows[0].ReadableText()}");

            _pg?.Update(c++);
            if (_pg is null) {
                // Ohne Progressbar die Meldungsschleife selbst pumpen, damit die Oberfläche nicht einfriert
                Develop.DoEvents();
            }

            if (_pg is { IsCancelRequested: true }) {
                _pg.Close();
                QuickNote.Show(NoteSymbols.Critical, "Abbruch durch Benutzer");
                RowCollection.InvalidatedRowsManager.DoAllInvalidatedRows(null, true, null);
                return;
            }

            if (!tb.CanDoValueChangedScript(true)) {
                _pg?.Close();
                Forms.MessageBox.Show($"{info2}Abbruch, Skriptfehler sind aufgetreten.", ImageCode.Warnung, "OK");
                RowCollection.InvalidatedRowsManager.DoAllInvalidatedRows(null, true, null);
                return;
            }

            rows[0].InvalidateCheckData();

            ScriptEndedFeedback? fb;
            if (generic) {
                rows[0].InvalidateRowState(null, $"TableView, Kontextmenü, {info}", DateTime.UtcNow, UserName, ChangeFlags.LogUndo);
                fb = rows[0].UpdateRow(true, $"TableView, Kontextmenü, {info}");
            } else {
                fb = rows[0].Table?.ExecuteScript(null, sc?.KeyName ?? string.Empty, true, rows[0], null, true, true, 0);
            }

            if (fb?.Failed == true) {
                fehler.Add(fb);
            } else {
                erfolg = fb;
            }

            rows.RemoveAt(0);
        }

        _pg?.Close();

        if (all == 1) {
            if (fehler.Count == 1) {
                Forms.MessageBox.Show($"{info2}<b>Es ist ein Skript-Fehler aufgetreten.</b>\r\n\r\n{fehler[0].ProtocolText}", ImageCode.Warnung, "Ok");
            } else {
                if (generic) {
                    Forms.MessageBox.Show($"{info2}{firstRow.CheckRow().Message}", ImageCode.HäkchenDoppelt, "Ok");
                } else {
                    SuccessMessage(erfolg);
                }
            }
        } else {
            if (fehler.Count > 0) {
                Forms.MessageBox.Show($"{info2}Alle {all} Zeilen abgearbeitet.\r\nEs sind in {fehler.Count} Zeile(n) Skript-Fehler aufgetreten", ImageCode.Warnung, "OK");
            } else {
                Forms.MessageBox.Show($"{info2}Alle {all} Zeilen erfolgreich abgearbeitet.", ImageCode.HäkchenDoppelt, "OK");
            }
        }
    }

    internal static void NotEditableInfo(string reason) {
        if (string.IsNullOrEmpty(reason)) { return; }
        Notification.Show(LanguageTool.DoTranslate(reason), ImageCode.Kreuz);
        QuickNote.Show(NoteSymbols.Critical, "Nicht möglich");
    }

    internal static string UserEdited(TableView table, string newValue, ColumnViewItem? cellInThisTableColumn, RowTableElement? cellInThisTableRow,
        (RowItem Row, ColumnItem Column, string Value)? initial) {
        if (cellInThisTableColumn?.Column is not { IsDisposed: false } contentHolderCellColumn) { return "Spalte nicht vorhanden"; } // Zugehörigkeit prüfen.
        if (table.Table is not { IsDisposed: false } source || contentHolderCellColumn.Table != source ||
            cellInThisTableRow is not null && cellInThisTableRow.Row.Table != source) { return "Tabelle verworfen."; }

        #region Den wahren Zellkern finden contentHolderCellColumn, contentHolderCellRow

        var contentHolderCellRow = cellInThisTableRow?.Row;
        if (contentHolderCellRow is { IsDisposed: false } cellRow && contentHolderCellColumn.RelationType == RelationType.CellValues) {
            var addRow = newValue.Length > 0 && (initial is null || initial.Value.Column == contentHolderCellColumn);
            (contentHolderCellColumn, contentHolderCellRow, var info, _) = cellRow.LinkedCellData(contentHolderCellColumn, true, addRow, false);
            if (info.Length > 0) { return info; }
            if (contentHolderCellColumn is null || contentHolderCellRow is null) { return "Spalte/Zeile nicht vorhanden"; } // Verknüpfungsziel prüfen.
        }

        #endregion

        if (contentHolderCellRow is null && string.IsNullOrEmpty(newValue)) {
            return "Abbruch";
        }

        var oldval = contentHolderCellRow?.CellGetString(contentHolderCellColumn);
        if (initial is { } start && (start.Value != oldval ||
            (start.Row != contentHolderCellRow || start.Column != contentHolderCellColumn) &&
            (start.Row != cellInThisTableRow?.Row || start.Column != cellInThisTableColumn.Column))) {
            return "Die Zelle wurde während der Bearbeitung geändert.";
        }
        if (newValue == oldval) { return string.Empty; }

        #region Format prüfen

        var formatReason = newValue.IsFormat(contentHolderCellColumn, contentHolderCellColumn.MultiLine);
        if (formatReason is { Length: > 0 }) {
            if (Forms.MessageBox.Show("Ihre Eingabe entspricht<br><u>nicht</u> dem erwarteten Format:<br><b>" + formatReason + "</b><br><br>Trotzdem übernehmen?", ImageCode.Information, "Ja", "Nein") != 0) {
                return "Abbruch, da das erwartete Format nicht eingehalten wurde: " + formatReason;
            }
        }

        #endregion

        #region Info über Abwandlungen

        var tmpnewValue = contentHolderCellColumn.AutoCorrect(newValue, false);

        if (tmpnewValue != newValue.Replace("\r\n", "\r")) {
            QuickNote.Show(NoteSymbols.Pencil, "Eingabe automatisch korrigiert");
        }

        #endregion

        #region neue Zeile anlegen? (Das ist niemals in der ein LinkedCell-Tabelle)

        if (cellInThisTableRow is null) {
            if (string.IsNullOrEmpty(tmpnewValue)) { return string.Empty; }
            if (cellInThisTableColumn.Column?.Table is not { IsDisposed: false } tb) { return "Tabelle verworfen"; }
            if (table.Table?.Column.First is not { IsDisposed: false } colfirst) { return "Keine Erstspalte definiert."; }

            using var filterColNewRow = new FilterCollection(table.Table, "Edit-Filter");
            filterColNewRow.AddIfNotExists(table.FilterCombined);
            filterColNewRow.RemoveOtherAndAdd(new FilterItem(colfirst, FilterType.Istgleich, newValue));

            var newChunkVal = filterColNewRow.ChunkVal;
            var fe = table.IsCellEditableInView(cellInThisTableColumn, null, newChunkVal, true);
            if (fe.Length > 0) { return fe; }

            var nr = tb.Row.Add([.. filterColNewRow], "Neue Zeile über Tabellen-Ansicht");

            if (nr.IsFailed || nr.Value is not RowItem newRow) { return nr.FailedReason; }

            if (!table.FilterCombined.Rows.Contains(newRow)) {
                if (Forms.MessageBox.Show("Die neue Zeile ist ausgeblendet.<br>Soll sie <b>angepinnt</b> werden?", ImageCode.Pinnadel, "anpinnen", "abbrechen") == 0) {
                    table.PinAdd(newRow);
                }
            }

            var rd = table.GetRow(newRow, null);
            table.CursorPos_Set(table.View_ColumnFirst(), rd, true);

            return string.Empty;
        }

        #endregion

        if (contentHolderCellRow is not null && oldval is not null) {
            if (tmpnewValue == oldval) { return string.Empty; }

            var chunk = contentHolderCellRow.ChunkValue;
            var newChunkVal = cellInThisTableRow.Row.ChunkValue;
            if (cellInThisTableColumn.Column == cellInThisTableColumn.Column.Table?.Column.ChunkValueColumn) {
                newChunkVal = tmpnewValue;
            }

            var check1 = table.IsCellEditableInView(cellInThisTableColumn, cellInThisTableRow, newChunkVal, true);
            if (check1.Length > 0) { return check1; }
            if (contentHolderCellRow != cellInThisTableRow.Row && source.IsValueEditable(newChunkVal) is { Length: > 0 } sourceError) { return sourceError; }

            if (contentHolderCellRow.Table is not { IsDisposed: false } holder) { return "Tabelle verworfen."; }
            if (holder.PrepareEdit(chunk) is { Length: > 0 } error) { return error; }
            if (chunk != newChunkVal && contentHolderCellColumn == holder.Column.ChunkValueColumn &&
                holder.PrepareEdit(newChunkVal) is { Length: > 0 } targetError) { return targetError; }
            if (chunk != contentHolderCellRow.ChunkValue) { return "Die Zeile wurde während der Bearbeitung geändert."; }

            // SYS_ROWSORTINDEX: Das Nachschieben der Nachbar-Nummern übernimmt der Tabellen-Kern.
            var value = contentHolderCellColumn.RelationType == RelationType.None ? newValue : tmpnewValue;
            var cellResult = contentHolderCellRow.CellSet(contentHolderCellColumn, value, "Benutzerbearbeitung in Tabellenansicht", ChangeFlags.UserCommand, UserName, DateTime.UtcNow, oldval);
            if (!string.IsNullOrEmpty(cellResult)) { return cellResult; }

            if (contentHolderCellColumn.SaveContent) {
                contentHolderCellRow.UpdateRow(true, "Nach Benutzereingabe");
            } else {
                // Nicht gespeicherte Werte brauchen nur die schnelle Zeilenprüfung.
                contentHolderCellRow.InvalidateCheckData();
                contentHolderCellRow.CheckRow();
            }

            if (cellInThisTableColumn is { } citc && table.Table == citc.Column?.Table) { table.CursorPos_Set(citc, cellInThisTableRow, false); }
        }

        return string.Empty;
    }

    internal void AutoFilter_Show(ColumnViewCollection ca, ColumnViewItem columnviewitem, int screenx, int screeny, int bottom) {
        if (columnviewitem.Column is null) { return; }
        if (!ca.ShowHead) { return; }
        if (!columnviewitem.AutoFilterSymbolPossible) { return; }
        if (IsDisposed || Table is not { IsDisposed: false }) { return; }

        if (FilterCombined.HasAlwaysFalse()) {
            Forms.MessageBox.Show("Ein Filter, der nie ein Ergebnis zurückgibt,\r\nverhindert aktuell Filterungen.", ImageCode.Information, "OK");
            return;
        }

        var sb = new StringBuilder();
        foreach (var thisFilter in Filter) {
            if (thisFilter is not null && thisFilter.Column == columnviewitem.Column && !string.IsNullOrEmpty(thisFilter.Origin)) {
                sb.AppendLine(thisFilter.Origin);
            }
        }

        if (FilterFix is { IsDisposed: false }) {
            foreach (var thisFilter in FilterFix) {
                if (thisFilter is not null && thisFilter.Column == columnviewitem.Column) {
                    var o = thisFilter.Origin;
                    if (string.IsNullOrEmpty(o)) { o = "Ein fix gesetzer Filter"; }
                    sb.AppendLine(o);
                }
            }
        }

        var t = sb.ToString();

        if (!string.IsNullOrEmpty(t)) {
            Forms.MessageBox.Show($"<b>Dieser Filter wurde automatisch gesetzt:</b>\r\n{t}", ImageCode.Information, "OK");
            return;
        }

        var headX = columnviewitem.ControlColumnLeft(OffsetX);
        //headX = headX.CanvasToControl(Zoom, OffsetX);// ControlToCanvasX((columnviewitem.ControlX ?? 0), Zoom) - OffsetX;

        // Altes AutoFilter schließen (verhindert Event-Subscription-Leak).
        AutoFilter_Close();

        _autoFilter = new AutoFilter(columnviewitem.Column, FilterCombined, PinnedRows, columnviewitem.CanvasContentWidth(SheetStyle), columnviewitem.GetRenderer(SheetStyle));
        _autoFilter.Position_LocateToPosition(new Point(screenx + headX, screeny + bottom));
        _autoFilter.Show();
        _autoFilter.FilterCommand += AutoFilter_FilterCommand;
    }

    /// <summary>
    /// Universeller Einstieg für alle Inline-Edits: wählt die Strategie, konfiguriert das Control und aktiviert es.
    /// Der Editor-Zoom wird aus <paramref name="displayFont" /> und der TextBox-Skin-Font berechnet,
    /// damit der Edit-Text dieselbe Größe hat wie der angezeigte Inhalt.
    /// </summary>
    internal void BeginEdit(
        string editStrategyKey,
        Rectangle bounds,
        string value,
        Action<string> commit,
        IColumnInputFormat? styleSource,
        ColumnItem? contentColumn,
        RowItem? contentRow,
        List<ListItem>? listItems,
        CellExtEventArgs? cellInfo,
        BlueFont? displayFont) {
        if (IsDisposed) { return; }

        // LostFocus während des Aufbaus ignorieren (Abbau/Fokus-Übergabe).
        _isBeginningEdit = true;
        try {
            HideAllEditControls();

            var strategyParameter = styleSource?.ControlStrategyParameter ?? new JsonObject();
            var strategy = GetOrCreateControlStrategy(editStrategyKey, strategyParameter);

            if (strategy.NotEditableReason is { Length: > 0 } notEditableReason) {
                NotEditableInfo(notEditableReason);
                return;
            }

            if (strategy.Control is not Control c) { return; }

            // Vorschläge ermitteln, falls keine Items übergeben wurden.
            var items = listItems;
            if (strategy.SupportsSuggestions && items is not { Count: > 0 }) {
                items = CollectEditItems(contentColumn, styleSource as ColumnItem, contentRow, cellInfo);
            }

            // Auswahl-Strategie ohne Items und ohne Text-Fähigkeit: auf Textfeld zurückfallen.
            if (strategy.SupportsSuggestions && items is not { Count: > 0 } && !strategy.SupportsTextEdit) {
                strategy = GetOrCreateControlStrategy(TextBoxControlStrategy.ClassId, strategyParameter);
                if (strategy.Control is not Control fallbackControl) { return; }
                c = fallbackControl;
            }

            // Wert-State der wiederverwendeten Strategie leeren: Das Control trägt
            // noch den checked-Zustand der vorherigen Zelle. ApplyStyle würde diesen
            // sonst als Geister-Items in die neue Auswahlliste übernehmen.
            strategy.Value = string.Empty;

            // Style, MultiLine und QuickInfo aus der Style-Quelle ableiten.
            strategy.BeginInit();
            if (styleSource is not null) { strategy.GetStyleFrom(styleSource); }
            strategy.TextInputAllowed = styleSource?.EditableWithTextInput ?? false;
            strategy.AutoSort = styleSource?.AfterEditQuickSortRemoveDouble ?? false;

            if (displayFont is not null
                && Skin.GetBlueFont(Design.TextBox, States.Standard) is { } editorFont
                && editorFont.Size > 0) {
                strategy.Zoom = Zoom * (displayFont.Size / editorFont.Size);
            } else {
                strategy.Zoom = Zoom;
            }

            strategy.QuickInfo = styleSource?.QuickInfo ?? string.Empty;
            strategy.ParentHeight = bounds.Height;
            if (items is { Count: > 0 }) { strategy.ListItems = items; }

            // Dropdown: Mehrfachauswahl und Auto-Sortierung aktivieren.
            // Spalten, deren Zelle nur ein Einzelzeichen fassen kann (z. B. Bool),
            // bleiben bei Einzelauswahl, sonst entstehen Mischwerte wie «+-».
            // Ohne Multiline kann die Zelle mehrere Werte (CR-getrennt) nicht
            // fassen — daher ebenfalls nur Einzelauswahl.
            if (strategy.SupportsSuggestions && contentColumn is { } cc && cc.MayHaveDropDown() && cc.MaxTextLineLength > 1 && cc.MultiLine) {
                strategy.CheckBehavior = CheckBehavior.MultiSelection;
                strategy.AutoSort = true;
            } else if (strategy.SupportsSuggestions) {
                strategy.CheckBehavior = CheckBehavior.SingleSelection;
            }

            strategy.EndInit();

            // Defaultzustand der wiederverwendeten Strategie wiederherstellen,
            // z. B. Scroll-Position oder Zeilen der vorherigen Anzeige.
            strategy.Reset();

            // Wert VOR der Bereichsberechnung setzen: Strategien wie die
            // Tabellenansicht berechnen ihren benötigten Bereich aus dem Inhalt.
            strategy.Value = value;

            // Strategie-spezifischer Bereich, ggf. über der Zelllinie beginnend.
            // Der sichtbare Bereich fließt ein, damit Strategien z. B. Platz für
            // einen Scrollbalken außerhalb der Zelle einplanen können.
            var area = AvailableControlPaintArea;
            var required = strategy.CalculateRequiredBounds(bounds, area);

            // TableView hat das letzte Wort: das Control darf nicht über den
            // sichtbaren Bereich hinausragen — nie weiter oben als der
            // sichtbare Bereich.
            var top = Math.Max(area.Top, required.Y);

            c.Bounds = new Rectangle(required.X, top,
                Math.Min(required.Width, Math.Max(area.Right - required.X, 1)),
                Math.Min(required.Height, Math.Max(area.Bottom - top, 1)));

            _editCommit = commit;

            c.Visible = true;
            c.BringToFront();
            strategy.Focus();
        } finally {
            _isBeginningEdit = false;
        }
    }

    internal void BeginSmoothScrollToColumn(int targetX, int targetY) {
        var savedOX = OffsetX;
        var savedOY = OffsetY;
        InvalidateCurrentArrangement();
        UpdateSliderBounds();
        if (OffsetX != savedOX) { OffsetX = savedOX; }
        if (OffsetY != savedOY) { OffsetY = savedOY; }
        _pendingSmoothScroll = false;
        Invalidate();
        SmoothScrollTo(targetX, targetY);
    }

    internal void ContextMenu_ContentPaste(object? sender, ContextMenuEventArgs? e) {
        if (CursorPosColumn?.Column is not { IsDisposed: false } column || CursorPosRow?.Row is not { IsDisposed: false } row) {
            NotEditableInfo("Interner Fehler.");
            return;
        }

        if (!Clipboard.ContainsText()) {
            NotEditableInfo("Kein Text in der Zwischenablage.");
            return;
        }
        var oldval = row.CellGetString(column);
        var ntxt = Clipboard.GetText();
        if (oldval == ntxt) { return; }
        NotEditableInfo(UserEdited(this, ntxt, CursorPosColumn, CursorPosRow, (row, column, oldval)));
    }

    internal void CursorPos_Reset() => CursorPos_Set(null, null, false);

    internal void EnsureVisibleX(int controlX) {
        if (CurrentArrangement is not { } ca) { return; }

        var controlLeft = ca.ControlColumnsPermanentWidth();
        var controlWidth = AvailableControlPaintArea.Right; // Bottom = Height

        if (controlX < controlLeft) {
            OffsetX = OffsetX - controlX + controlLeft;
        } else if (controlX > controlWidth) {
            OffsetX = OffsetX - controlX + controlWidth;
        }
    }

    internal void EnsureVisibleY(int controlY) {
        if (IsDisposed || Table is not { IsDisposed: false }) { return; }

        _ = AllViewItems;

        var controlTop = RowsAreaTop();

        var controlHeight = AvailableControlPaintArea.Bottom; // Bottom = Height

        if (controlY < controlTop) {
            OffsetY = OffsetY - controlY + controlTop;
        } else if (controlY > controlHeight) {
            OffsetY = OffsetY - controlY + controlHeight;
        }
    }

    /// <summary>
    /// Liefert alle Zeilen des Kapitel-Blocks unter dem Header — auch eingeklappte. Fallback: Suche in _sortedViewItems bis zum nächsten Header.
    /// </summary>
    internal List<RowItem>? GetChapterBlockRows(RowCaptionTableElement header) {
        if (_chapterBlockRows.TryGetValue(header, out var mapped) && mapped is not null) {
            return mapped;
        }

        var rows = new List<RowItem>();
        var found = false;

        foreach (var item in _sortedViewItems) {
            if (!found) {
                if (ReferenceEquals(item, header)) { found = true; }
                continue;
            }

            // Der nächste Kapitel-Header beendet den Block.
            if (item is RowCaptionTableElement) { break; }

            if (item is RowTableElement rli && rli.Row is { IsDisposed: false } row) {
                rows.Add(row);
            }
        }

        return found ? rows : null;
    }

    internal void Invalidate_AllViewItems(bool andclear) {
        _mustDoAllViewItems = true;

        // Während eines Daten-Reloads bleibt der aufgebaute Stand erhalten —
        // er wird eingefroren weitergezeichnet, bis das Loaded-Event den
        // Neuaufbau auslöst. Sonst bricht die Ansicht je Lade-Batch zusammen.
        if (Table is { IsDisposed: false } tbr && tbr.IsDataReloading) {
            Invalidate_MaxBounds();
            return;
        }

        _sortedViewItems = [];
        _fixedItemCount = 0;
        MaxIndentOfRows = 0;
        _cachedRowViewItems = [];
        _drawnRowViewItems = [];
        _rowLookup.Clear();
        if (andclear) {
            _allViewItems.Clear();
            _changedRows.Clear();
        }
        Invalidate_MaxBounds();
    }

    /// <summary>
    /// Prüft, ob das Arrangement die Ansicht 0 ("Alle Spalten") ist, in der keine Reihenfolgeänderung erlaubt ist.
    /// </summary>
    internal bool IsAnsicht0(ColumnViewCollection ca) {
        if (Table is not { IsDisposed: false } tb) { return false; }
        if (tb.ColumnArrangements.Count <= 0) { return false; }
        return tb.ColumnArrangements[0] is { } view0 && string.Equals(view0.KeyName, ca.KeyName, StringComparison.OrdinalIgnoreCase);
    }

    internal void OnCellClicked(CellEventArgs e) => CellClicked?.Invoke(this, e);

    internal void RowCleanUp() {
        if (IsDisposed || Table is not { IsDisposed: false }) { return; }
        var l = new RowCleanUp(this);
        l.Show();
    }

    /// <summary>
    /// Y-Koordinate, an der der Zeilenbereich beginnt (Unterkante aller IgnoreYOffset-Elemente).
    /// </summary>
    internal int RowsAreaTop() {
        _ = AllViewItems; // _sortedViewItems sicherstellen, falls invalidated wurde

        var items = _sortedViewItems;
        if (_fixedItemCount == 0) { return 0; }
        if (_fixedItemCount > 0 && _fixedItemCount <= items.Count) {
            return items[_fixedItemCount - 1].CanvasPosition.Bottom.CanvasToControl(Zoom);
        }

        var maxBottom = 0;
        foreach (var thisItem in items) {
            if (thisItem.IgnoreYOffset) { maxBottom = Math.Max(thisItem.CanvasPosition.Bottom, maxBottom); }
        }
        return maxBottom.CanvasToControl(Zoom);
    }

    internal void SetPendingSmoothScroll() {
        _pendingSmoothScroll = true;
        _mustDoAllViewItems = true;
    }

    /// <summary>
    /// Schaltet den Auf-/Zuklapp-Zustand eines Kapitel-Headers um.
    /// </summary>
    internal void ToggleChapterExpanded(RowCaptionTableElement rcli) => SetChapterExpanded(rcli, IsChapterCollapsed(rcli));

    protected override RectangleF CalculateCanvasMaxBounds() {
        var x = AvailableControlPaintArea.Width;
        var y = AvailableControlPaintArea.Height;

        // WICHTIG: CurrentArrangement VOR AllViewItems abfragen — sonst wird mit veralteter Spaltenbreite gerechnet.
        if (CurrentArrangement is { } ca) {
            // Indent in die Canvas-Breite einfließen, sonst werden eingerückte Spalten abgeschnitten.
            x = (int)ca.ControlColumnsWidth().ControlToCanvas(Zoom) + TableElement.IndentWidth * MaxIndentOfRows;
        }

        // _sortedViewItems sicherstellen.
        _ = AllViewItems;

        if (_sortedViewItems is { Count: > 0 }) {
            // Höhe aus den mit korrektem Zoom berechneten CanvasPosition-Werten.
            y = _fixedItemCount < 0 ? _sortedViewItems.Max(i => i.CanvasPosition.Bottom) : _sortedViewItems[^1].CanvasPosition.Bottom;
        }

        return new RectangleF(0, 0, x + 8, y + 8);
    }

    protected override void Dispose(bool disposing) {
        try {
            if (disposing) {
                AutoFilterClicked = null;
                CellClicked = null;
                FilterCombinedChanged = null;
                PinnedChanged = null;
                SelectedCellChanged = null;
                SelectedRowChanged = null;
                TableChanged = null;
                ViewChanged = null;
                ViewLoading = null;
                ViewSaving = null;
                VisibleRowsChanged = null;

                AutoFilter_Close();

                FilterCombined.Dispose();
                FilterFix.Dispose();
                Filter.Dispose();

                HideAllEditControls();
                _editCommit = null;
                _controlStrategyCache.Dispose();

                Table = null; // Wichtig um Events zu lösen
            }
        } finally {
            base.Dispose(disposing);
        }
    }

    protected override void DrawControl(Graphics gr, States state) {
        if (IsDisposed) { return; }
        if (_pendingSmoothScroll) { return; }

        // Ein Paint-Zyklus beginnt: das Batching-Flag für RowAdded kann zurückgesetzt
        // werden, sodass der nächste Bulk-Block wieder eine Invalidierung auslöst.
        _pendingRowAddedRebuild = false;

        if (InvokeRequired) {
            Invoke(new Action(() => DrawControl(gr, state)));
            return;
        }
        base.DrawControl(gr, state);

        // Haupthintergrund der gesamten Tabelle zeichnen
        Skin.Draw_Back(gr, Design.Table_And_Pad, state, base.DisplayRectangle, this, true);

        if (_tableDrawError is { } dt) {
            if (DateTime.UtcNow.Subtract(dt).TotalSeconds < 5) {
                DrawWaitScreen(gr, LanguageTool.DoTranslate("5 Sekunden Sperre"));
                return;
            }
            _tableDrawError = null;
            Invalidate_AllViewItems(true);// Nach Cooldown: Recalc erzwingen, damit der Retry echte Daten liefert
        }

        //// Listboxen bekommen keinen Focus, also Tabellen auch nicht. Basta.
        //if (state.HasFlag(States.Standard_HasFocus)) {
        //    state ^= States.Standard_HasFocus;
        //}

        if (Table is not { IsDisposed: false } tb) {
            DrawWaitScreen(gr, LanguageTool.DoTranslate("Keine Tabelle geladen."));
            return;
        }

        tb.LastUsedDate = DateTime.UtcNow;

        // Während des Nachladens (Reload) werden ViewItems nicht neu berechnet —
        // konsistent sind die Daten erst nach dem Loaded-Event. Ein bereits
        // aufgebauter Stand bleibt eingefroren stehen, damit die Ansicht nicht
        // bei jedem Lade-Batch zwischen Wartescreen und Tabelle wechselt.
        if (tb.IsDataReloading && _sortedViewItems is not { Count: > 0 }) {
            DrawWaitScreen(gr, LanguageTool.DoTranslate("Daten werden geladen."));
            return;
        }

        if (DesignMode || ShowWaitScreen) {
            DrawWaitScreen(gr, string.Empty);
            return;
        }

        try {
            if (CurrentArrangement is not { IsDisposed: false } ca) {
                DrawWaitScreen(gr, LanguageTool.DoTranslate("Ansicht nicht definiert"));
                return;
            }

            if (!ca.RenderingItems.Any()) {
                if (tb.Column.Count > 0) {
                    DrawWaitScreen(gr, LanguageTool.DoTranslate("Ansicht nicht definiert"));
                    return;
                }
                DrawWaitScreen(gr, LanguageTool.DoTranslate("Keine Spalten vorhanden"));
                return;
            }

            if (!FilterCombined.IsOk()) {
                DrawWaitScreen(gr, FilterCombined.ErrorReason());
                return;
            }

            if (FilterCombined.Table is not null && Table != FilterCombined.Table) {
                DrawWaitScreen(gr, LanguageTool.DoTranslate("Filter fremder Tabelle: {0}", true, FilterCombined.Table.Caption));
                return;
            }

            if (AllViewItems is not { } avi) {
                DrawWaitScreen(gr, LanguageTool.DoTranslate("Fehler der angezeigten Zeilen"));
                return;
            }

            avi.TryGetValue(TableEndTableElement.Identifier, out var teli);

            if (teli is not TableEndTableElement || !teli.Visible) {
                DrawWaitScreen(gr, LanguageTool.DoTranslate("Fehler in der Zeilenberechung"));
                _tableDrawError = DateTime.UtcNow; // Cooldown aktivieren statt Invalidate-Loop
                return;
            }

            if (ca.ShowHead) {
                avi.TryGetValue(ColumnsHeadTableElement.Identifier, out var rcli);

                if (rcli is not ColumnsHeadTableElement rowcap || !rowcap.IsVisible(AvailableControlPaintArea, Zoom, OffsetX, OffsetY)) {
                    DrawWaitScreen(gr, LanguageTool.DoTranslate("Fehler in der Zeilenberechung"));
                    _tableDrawError = DateTime.UtcNow; // Cooldown aktivieren statt Invalidate-Loop
                    return;
                }
            }

            if (state.HasFlag(States.Standard_Disabled)) { CursorPos_Reset(); }

            ca.SheetStyle = SheetStyle;
            // Indent-Breite abziehen, damit eingerückte Zeilen sichtbar bleiben.
            var availWidth = AvailableControlPaintArea.Width - TableElement.IndentWidth.CanvasToControl(Zoom) * MaxIndentOfRows;
            ca.ComputeAllColumnPositions(Math.Max(16, availWidth), Zoom);

            // Sichtbare Zeilen zeichnen, dann Kopfzeilen darüber.
            var rowsTop = RowsAreaTop();
            var drawList = _sortedViewItems;
            var area = AvailableControlPaintArea;
            var rows = ItemRange(drawList, false, Math.Max(area.Top, rowsTop), area.Bottom);
            var head = ItemRange(drawList, true, area.Top, area.Bottom);
            _drawnRowViewItems.Clear();
            DrawItems(drawList, rows, false, gr, area, OffsetX, OffsetY, state, Design.Table_And_Pad, Design.Item_ListBox, Zoom, rowsTop);
            DrawItems(drawList, head, true, gr, area, OffsetX, OffsetY, state, Design.Table_And_Pad, Design.Item_ListBox, Zoom, 0);

            if (!string.IsNullOrEmpty(Table.FreezedReason)) {
                var i = QuickImage.Get(ImageCode.Schloss, 48);
                gr.DrawImageUnscaled(i, 10, 10);
                var fa = BlueFont.DefaultFont.Scale(2.5f);
                fa.DrawString(gr, Table.FreezedReason, 60, 15);
            }

            // Einfüge-Indikator für Spalten-Drag/Drop zeichnen
            if (_isDragging && _dragInsertIndex >= 0 && _dragItem is ColumnViewItem) {
                DrawColumnSortInsertIndicator(gr, ca);
            }

            // Rahmen um die gesamte Tabelle zeichnen
            Skin.Draw_Border(gr, Design.Table_And_Pad, state, base.DisplayRectangle);

            // Verzögerte LinkedCell-Reparatur: gezeichnete Zeilen nach Ablauf der Frist reparieren
            RepairVisibleRowsAfterDraw();
        } catch {
            _tableDrawError = DateTime.UtcNow;
            DrawWaitScreen(gr, string.Empty);
        }
    }

    protected override bool IsInputKey(Keys keyData) {
        // Ganz wichtig diese Routine!
        // Wenn diese NICHT ist, geht der Fokus weg, sobald der cursor gedrückt wird.
        switch (keyData) {
            case Keys.Up or Keys.Down or Keys.Left or Keys.Right:
            case Keys.W or Keys.A or Keys.S or Keys.D: // WASD-Navigation
                return true;

            default:
                return false;
        }
    }

    protected override void OnDoubleClick(System.EventArgs e) {
        if (IsDisposed || Table is not { IsDisposed: false }) { return; }

        lock (_lockUserAction) {
            if (_isinDoubleClick) { return; }
            _isinDoubleClick = true;
            try {
                var (_mouseOverColumn, _mouseOverRow) = CellOnLastMouseDown();

                // Wenn ein DoubleClickScript definiert ist, wird bei Doppelklick
                // auf eine Datenzeile das Script ausgeführt statt bearbeitet.
                if (DoubleClickScript is { Length: > 0 } scriptKey
                    && _mouseOverRow is RowTableElement dclRli) {
                    ContextMenu_ExecuteScript(this, new ContextMenuEventArgs(
                        ItemOf(scriptKey),
                        ContextMenuItemGenerate(this, null, null, dclRli.Row, RowsVisibleUnique())));
                    return;
                }

                _mouseOverRow?.HandleDoubleClick(_mouseOverColumn, this);
            } finally {
                _isinDoubleClick = false;
            }
        }
    }

    protected override void OnKeyDown(KeyEventArgs e) {
        base.OnKeyDown(e);

        if (IsDisposed
            || Table is not { IsDisposed: false }
            || CurrentArrangement is not { IsDisposed: false }
            || CursorPosColumn?.Column is not { IsDisposed: false }
            || CursorPosRow?.Row is not { IsDisposed: false }) { return; }

        lock (_lockUserAction) {
            if (_isinKeyDown) { return; }
            _isinKeyDown = true;
            try {
                switch (e.KeyCode) {
                    case Keys.Left:
                    case Keys.A: // WASD
                        Cursor_Move(Direction.Links);
                        break;

                    case Keys.Right:
                    case Keys.D:
                        Cursor_Move(Direction.Rechts);
                        break;

                    case Keys.Up:
                    case Keys.W:
                        Cursor_Move(Direction.Oben);
                        break;

                    case Keys.Down:
                    case Keys.S:
                        Cursor_Move(Direction.Unten);
                        break;

                    case Keys.PageDown:
                    case Keys.PageUp: //Bildab
                    case Keys.Home:
                    case Keys.End:
                        CursorPos_Reset();
                        break;

                    case Keys.F:
                        if (e.Modifiers == Keys.Control) {
                            OpenSearchInCells();
                        }
                        break;
                }

                // Zell-Aktionen (Ausschneiden, Kopieren, Einfügen, Editieren
                // via F2, Löschen) werden — analog zum Doppelklick — an das
                // unter dem Cursor liegende Row-Item delegiert. Die TableView
                // behält nur die Navigations-Tasten oben selbst.
                CursorPosRow?.HandleKeyDown(CursorPosColumn, this, e);
            } finally {
                _isinKeyDown = false;
            }
        }
    }

    protected override void OnMouseDown(CanvasMouseEventArgs e) {
        base.OnMouseDown(e);
        if (IsDisposed || Table is not { IsDisposed: false }) { return; }

        if (CurrentArrangement is not { IsDisposed: false } ca) { return; }

        // Edit wurde durch Klick geschlossen → Klick nur konsumieren, Aktion beim nächsten Klick.
        // Die Drag-Vorbereitung läuft dennoch, damit eine Spalte in derselben Geste gezogen werden kann.
        if (_consumeNextMouseDown) {
            _consumeNextMouseDown = false;
            var (consumeColumn, consumeRow) = CellOnCoordinate(ca, e);
            PrepareDragItem(ca, e, consumeColumn, consumeRow);
            return;
        }

        lock (_lockUserAction) {
            if (_isinMouseDown) { return; }
            _isinMouseDown = true;
            try {
                var (_mouseOverColumn, _mouseOverRow) = CellOnCoordinate(ca, e);

                // Item-Aktionen (inkl. Cursor-Setzen/Sichtbarkeit) laufen — analog
                // zum Doppelklick — im Element; nur das Drag/Drop (übergreifend) bleibt hier.
                _mouseOverRow?.HandleMouseDown(_mouseOverColumn, this, e);

                PrepareDragItem(ca, e, _mouseOverColumn, _mouseOverRow);
            } finally {
                _isinMouseDown = false;
            }
        }
    }

    protected override void OnMouseMove(CanvasMouseEventArgs e) {
        base.OnMouseMove(e);

        lock (_lockUserAction) {
            if (IsDisposed || Table is not { IsDisposed: false }) { return; }
            if (CurrentArrangement is not { IsDisposed: false } ca) { return; }

            if (_isinMouseMove) { return; }

            _isinMouseMove = true;
            try {
                // Spalten-Drag/Drop: Drag starten und Einfüge-Position berechnen
                if (_dragItem is ColumnViewItem && e.Button == MouseButtons.Left) {
                    if (!_isDragging) {
                        var dx = Math.Abs(e.ControlX - _dragMouseDown.X);
                        var dy = Math.Abs(e.ControlY - _dragMouseDown.Y);
                        if (dx > SystemInformation.DragSize.Width / 2 || dy > SystemInformation.DragSize.Height / 2) {
                            _isDragging = true;
                            CloseAllComponents();
                        }
                    }
                    if (_isDragging) {
                        // Außerhalb des Zeichenbereichs: Markierung ausblenden.
                        // Beim Wiedereintritt wird sie in der nächsten OnMouseMove
                        // neu berechnet. AutoScroll weiterhin aktiv, damit der
                        // Benutzer zurückscrollen kann.
                        var inside = AvailableControlPaintArea.Contains(e.ControlX, e.ControlY);
                        _dragInsertIndex = inside ? CalculateColumnSortInsertIndex(e.ControlX) : -1;
                        AutoScrollDuringDrag(e.ControlX);
                        Invalidate();
                        return;
                    }
                }

                var (_mouseOverColumn, _mouseOverRowItem) = CellOnCoordinate(ca, e);

                // Hover-Aktionen (z. B. QuickInfo) laufen — analog zum Doppelklick —
                // im Element selbst; dort lässt sich gezielt ausbauen.
                if (_mouseOverRowItem is { } mouseOverItem) {
                    mouseOverItem.HandleMouseMove(_mouseOverColumn, this, e);
                } else {
                    QuickInfo = string.Empty;
                }
            } finally {
                _isinMouseMove = false;
            }
        }
    }

    protected override void OnMouseUp(CanvasMouseEventArgs e) {
        if (IsDisposed) { return; }
        base.OnMouseUp(e);

        lock (_lockUserAction) {
            // Drag/Drop abschließen
            if (_isDragging) {
                // Außerhalb des Zeichenbereichs losgelassen → Drag abbrechen,
                // kein Reorder durchführen.
                if (AvailableControlPaintArea.Contains(e.ControlX, e.ControlY)) {
                    FinishDrag();
                } else {
                    _isDragging = false;
                    _dragItem = null;
                    _dragInsertIndex = -1;
                    Invalidate();
                }
                return;
            }
            _dragItem = null;

            if (Table is not { IsDisposed: false } || CurrentArrangement is not { IsDisposed: false } ca) { return; }

            var (_mouseOverColumn, _mouseOverRowItem) = CellOnCoordinate(ca, e);
            var _mouseOverRow = _mouseOverRowItem as RowTableElement;

            // TXTBox_Close() NICHT! Weil sonst nach dem Öffnen sofort wieder gschlossen wird
            // AutoFilter_Close() NICHT! Weil sonst nach dem Öffnen sofort wieder geschlossen wird
            FloatingForm.Close(this, Design.Form_ContextMenu);

            if (_mouseOverColumn is not { IsDisposed: false }) { return; }

            if (e.Button == MouseButtons.Left) {
                // Item-Klick-Aktionen — inkl. CellClicked-Event, Invalidate und
                // Mini-Toolbar — werden im Element selbst ausgelöst.
                _mouseOverRowItem?.HandleMouseUp(_mouseOverColumn, this, e);
            }

            // Das Kontextmenü ist elementübergreifend und bleibt deshalb hier.
            if (e.Button == MouseButtons.Right) {
                ((IContextMenu)this).ContextMenuShow(ContextMenuItemGenerate(this, _mouseOverColumn, _mouseOverColumn.Column, _mouseOverRow?.Row, RowsVisibleUnique()));
            }
        }
    }

    protected override void OnOffsetXChanged() {
        base.OnOffsetXChanged();

        //Invalidate_CurrentArrangement();

        CloseAllComponents();
    }

    protected override void OnOffsetYChanged() {
        base.OnOffsetYChanged();

        CloseAllComponents();
    }

    protected override void OnSizeChanged(System.EventArgs e) {
        base.OnSizeChanged(e);
        if (IsDisposed || Table is not { IsDisposed: false }) { return; }
        lock (_lockUserAction) {
            if (_isinSizeChanged) { return; }
            _isinSizeChanged = true;

            try {
                InvalidateCurrentArrangement();
            } finally {
                _isinSizeChanged = false;
            }
        }
    }

    protected override void OnSliderVisibilityChanged() {
        // Wenn ein Slider ein-/ausgeblendet wird, ändert sich die
        // AvailableControlPaintArea-Breite. Die View-Items werden beim nächsten
        // Zugriff neu aufgebaut, damit CanvasPosition.Width jeder Zeile mit der
        // nun gültigen ControlColumnsWidth berechnet wird. Der bisherige Stand
        // bleibt bis dahin eingefroren stehen; nur am Rand zum Slider kann
        // kurzzeitig mit Hintergrundfarbe übermalt sein.
        _mustDoAllViewItems = true;
    }

    protected void OnViewLoading(JsonEventArgs e) => ViewLoading?.Invoke(this, e);

    protected void OnViewSaving(JsonEventArgs e) => ViewSaving?.Invoke(this, e);

    protected override void OnVisibleChanged(System.EventArgs e) {
        base.OnVisibleChanged(e);

        // Wird die Ansicht unsichtbar, müssen alle offenen Bearbeitungs-Fenster
        // schließen und ihre Werte committen.
        if (!Visible) {
            CloseAllComponents();
            return;
        }

        ExecuteShownInTableViewScripts();
    }

    protected override void OnZoomChanged() {
        InvalidateCurrentArrangement();
        base.OnZoomChanged();
    }

    protected override void WndProc(ref Message m) {
        const int WM_MOUSEWHEEL = 0x020A;
        if (m.Msg == WM_MOUSEWHEEL && ActiveControlStrategy is not null) { return; }
        base.WndProc(ref m);
    }

    private static void CalculateAllViewItems_AddCaptions(Dictionary<string, TableElement> allItems, ColumnViewCollection arrangement, List<RowItem> filteredRows) {
        if (arrangement.ColumnForChapter is not { IsDisposed: false } cap) { return; }
        HashSet<string> allCaps = [];

        // Einheitliche Behandlung: Kapitel-Pfade werden immer hierarchisch
        // ausgewertet — der Kapitel-Trenner '\' wird nie ignoriert. Aus jedem
        // Kapitel-Wert werden alle Vorfahren-Pfade abgeleitet, sodass für
        // "A\B\C" die Header "A", "A\B" und "A\B\C" erzeugt werden.
        foreach (var capValue in cap.Contents(filteredRows)) {
            allCaps.UnionWith(capValue.ChapterPathHierarchy());
        }

        foreach (var thisCap in allCaps) {
            var capId = RowCaptionTableElement.Identifier(thisCap);
            if (allItems.TryGetValue(capId, out var existingCap) && existingCap is RowCaptionTableElement existingRcli) {
                existingRcli.Arrangement = arrangement;
            } else {
                var capi = new RowCaptionTableElement(thisCap, arrangement);
                allItems[capi.KeyName] = capi;
            }
        }
    }

    private static List<RowTableElement> CalculateAllViewItems_Rows(Dictionary<string, TableElement> allItems, ColumnViewCollection arrangement, List<RowItem> allrows, List<RowItem> pinnedRows, RowSortDefinition sortused, List<RowItem> filteredRows) {
        var visibleRowListItems = new List<RowTableElement>(allrows.Count);
        var pinnedSet = pinnedRows.Count == 0 ? null : new HashSet<RowItem>(pinnedRows);
        var filteredSet = pinnedRows.Count == 0 ? null : new HashSet<RowItem>(filteredRows);

        // Kapitel einzigartig: Kapitel-Pfad als primären Sortierschlüssel voranstellen,
        // sodass alle Zeilen eines Kapitels (und ihrer Hierarchie) beieinander liegen.
        // Sonst erscheinen die Zeilen in der Reihenfolge der aktuellen Sortierung
        // und Kapitelüberschriften können sich wiederholen.
        var order = sortused.Order;
        List<string>? noChapter = arrangement.ColumnForChapter is { IsDisposed: false } ? null : [string.Empty];
        var chapterPrefix = noChapter is null && arrangement.ChaptersUnique && (order is null || order.All(thisColumn => thisColumn.Column is not null));
        var sortByKey = noChapter is not null && order is not { Count: > 0 };
        foreach (var thisRow in allrows) {
            var isPinned = pinnedSet?.Contains(thisRow) == true;
            var isFiltered = !isPinned || filteredSet?.Contains(thisRow) == true;

            // Virtuelle Spalten liefern ihren Sortierwert über CellGetString.
            var rowKey = sortByKey ? string.Empty : thisRow.CompareKey(order);
            foreach (var thisCap in noChapter ?? CapsOfRow(thisRow, isFiltered, isPinned, arrangement)) {
                var id = RowTableElement.Identifier(thisRow, thisCap);

                if (!allItems.TryGetValue(id, out var it2) || it2 is not RowTableElement { IsDisposed: false } rowListItem || rowListItem.Row != thisRow) {
                    rowListItem = new RowTableElement(thisRow, thisCap, arrangement);
                    allItems[rowListItem.KeyName] = rowListItem;
                }
                rowListItem.Arrangement = arrangement;

                // Kapitel-Gruppierung entfällt bei wiederholten Kapiteln und wenn die
                // Sortierung virtuelle Spalten enthält — deren Werte sind nicht
                // kapitelgebunden, der Sortierwert muss dominieren.
                rowListItem.UserDefCompareKey = chapterPrefix
                    ? thisCap.ChapterPathSortKey() + FirstSortChar + rowKey
                    : rowKey;
                rowListItem.MarkYellow = isPinned;
                visibleRowListItems.Add(rowListItem);
            }
        }

        return sortused.Reverse
              ? visibleRowListItems.OrderByDescending(item => item.CompareKey(), StringComparer.OrdinalIgnoreCase).ToList()
              : visibleRowListItems.OrderBy(item => item.CompareKey(), StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// Kapitel-Zuordnungen einer Zeile. Angepinnte Zeilen erhalten zusätzlich einen leeren Marker für die Darstellung ganz oben.
    /// </summary>
    private static List<string> CapsOfRow(RowItem row, bool isfiltered, bool isPinned, ColumnViewCollection arrangement) {
        List<string> capsOfRow = [];

        if (isfiltered) {
            capsOfRow = arrangement.ColumnForChapter is { IsDisposed: false } sc ? row.CellGetList(sc) : [];
            capsOfRow.Remove(string.Empty);
        }

        // Angepinnte Zeilen erscheinen doppelt: ganz oben (über den leeren
        // Marker, der via MarkYellow als "Angepinnt" erkannt wird) UND an
        // ihrem regulären Platz. Beide Male gelb markiert.
        // Ist die reguläre Position bereits der leere String (z. B. bei
        // gefilterten Zeilen ohne Kapitel), keinen weiteren Eintrag ergänzen —
        // derselbe Eintrag wird sonst zweimal angezeigt.
        if (isPinned) {
            if (capsOfRow.Count == 0 && isfiltered) { capsOfRow.Add(string.Empty); }
            if (!capsOfRow.Contains(string.Empty)) { capsOfRow.Add(string.Empty); }
        }

        if (capsOfRow.Count == 0) { capsOfRow.Add(string.Empty); }

        return capsOfRow;
    }

    /// <summary>
    /// Erzeugt die Strategie zum übergebenen Strategy-Key (ClassId).
    /// </summary>
    private static ControlStrategy CreateControlStrategy(string editStrategyKey) => ControlStrategy.CreateNew(editStrategyKey);

    /// <summary>
    /// Zeichnet ein halbtransparentes Rechteck als Drag/Drop-Einfüge-Indikator.
    /// </summary>
    private static void DrawInsertIndicatorRect(Graphics gr, Rectangle rect) {
        using var brush = new SolidBrush(Color.FromArgb(40, 0, 120, 215));
        gr.FillRectangle(brush, rect);
        using var pen = new Pen(Color.FromArgb(200, 0, 120, 215), 2);
        gr.DrawRectangle(pen, rect);
    }

    /// <summary>
    /// Holt ein Kopf-Element aus allItems oder legt es neu an. IgnoreYOffset wird zentral auf true gesetzt.
    /// </summary>
    private static T GetOrCreateHeadItem<T>(Dictionary<string, TableElement> allItems, string identifier, ColumnViewCollection arrangement, Func<T> factory) where T : TableElement {
        if (allItems.TryGetValue(identifier, out var existing) && existing is T typed) {
            typed.Arrangement = arrangement;
            typed.IgnoreYOffset = true;
            return typed;
        }
        var item = factory();
        allItems.Add(item.KeyName, item);
        item.IgnoreYOffset = true;
        return item;
    }

    /// <summary>
    /// Prüft, ob ein Vorgänger-Pfad von chapterText in collapsedParents enthalten ist.
    /// </summary>
    private static bool HasCollapsedAncestor(string chapterText, HashSet<string> collapsedParents) {
        var pos = chapterText.IndexOf(RowCaptionTableElement.Kapiteltrenner);
        while (pos >= 0) {
            if (collapsedParents.Contains(chapterText[..pos])) { return true; }
            pos = chapterText.IndexOf(RowCaptionTableElement.Kapiteltrenner, pos + 1);
        }
        return false;
    }

    /// <summary>
    /// Einzelelement-Liste bei gesetzter row, sonst Kopie aller rows.
    /// </summary>
    private static List<RowItem> RowsFromContext(RowItem? row, IReadOnlyList<RowItem> rows)
        => row is not null ? [row] : [.. rows];

    /// <summary>
    /// Zeigt die Meldung aus der Skript-Variable ShortSuccessMessage an:
    /// bis drei Wörter als QuickNote am Mauszeiger, längere Texte als MessageBox.
    /// Gibt true zurück, wenn eine Meldung angezeigt wurde.
    /// </summary>
    private static void SuccessMessage(ScriptEndedFeedback? feedback) {
        if (feedback?.Variables?.GetByKey(KeyShortSuccessMessage) is not StringScriptVariable sm) {
            QuickNote.Show(NoteSymbols.Ok, "Skript erfolgreich ausgeführt");
            return;
        }

        var txt = sm.ValueString;
        if (string.IsNullOrWhiteSpace(txt)) {
            QuickNote.Show(NoteSymbols.Ok, "Skript erfolgreich ausgeführt");
            return;
        }

        var words = txt.Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        if (words.Length <= 3) {
            QuickNote.Show(NoteSymbols.Ok, txt);
        } else {
            Forms.MessageBox.Show(txt, ImageCode.HäkchenDoppelt, "OK");
        }
    }

    private void _table_Disposed(object? sender, System.EventArgs e) {
        Table = null;
    }

    private void _Table_SortParameterChanged(object? sender, System.EventArgs e) => Invalidate_AllViewItems(false);

    private void _Table_StoreView(object? sender, System.EventArgs e) => _storedView = ViewToJson();

    private void _Table_TableLoaded(object? sender, FirstEventArgs e) {
        if (IsDisposed) { return; }

        // Das Loaded-Event kann vom Background-Thread kommen (TableUpdater-Timer stößt
        // Reloads an). WinForms-Zugriffe gehören auf den UI-Thread.
        if (InvokeRequired) {
            try {
                Invoke(new Action(() => _Table_TableLoaded(sender, e)));
            } catch { }
            return;
        }

        if (e.IsFirst) {
            if (_storedView is not null) {
                SetView(_storedView);
                _storedView = null;
            } else {
                ResetView();
            }
        } else {
            _storedView = null;
            Invalidate_AllViewItems(true); // Reload hat Daten ersetzt — View auf den neuen Daten neu aufbauen
        }

        InvalidateCurrentArrangement(); // Spaltenbreite, Slider
        CheckView();

        // Sofort neu aufbauen, solange kein Reload läuft. Zwischen zwei Lade-Batches
        // steht dann immer ein fertiger Stand bereit, und ein Paint während des
        // nächsten Batches zeigt den eingefrorenen Stand statt eines Wartescreens.
        if (Table is { IsDisposed: false } tbr && !tbr.IsDataReloading) {
            _ = AllViewItems;
        }

        ExecuteShownInTableViewScripts();
    }

    /// <summary>
    /// Führt beim ersten Anzeigen einer Tabelle in dieser Ansicht deren ShownInTableView-Skripte aus.
    /// Pro Tabelle (KeyName) wird nur einmal ausgelöst, ein Tabellenwechsel löst für eine
    /// neue Tabelle erneut aus.
    /// Die Tags des Fensters kommen als ReadOnly-Variable FormTags ins Skript.
    /// </summary>
    private void ExecuteShownInTableViewScripts() {
        if (!Visible || !IsHandleCreated) { return; }
        if (Table is not { IsDisposed: false, IsDataReloading: false } tb) { return; }
        if (!_shownInTableViewExecutedFor.Add(tb.KeyName)) { return; }

        var formTags = new VariableCollection();
        if (FindForm() is Forms.Form { IsDisposed: false } f && f.Tags is { Count: > 0 } tags) {
            formTags.Add(new ListOfStringsScriptVariable("FormTags", tags, true, "Die Tags des Fensters, in dem die Tabelle angezeigt wird."));
        }

        foreach (var script in tb.EventScript.Get(ScriptEventTypes.ShownInTableView)) {
            var feedback = tb.ExecuteScript(script, !script.ValuesReadOnly, null, null, true, true, false, formTags);

            if (feedback.Failed) {
                Forms.MessageBox.Show("Skript abgebrochen:\r\n" + feedback.ProtocolText, ImageCode.Kreuz, "OK");
            }
        }
    }

    private void _Table_ViewChanged(object? sender, System.EventArgs e) {
        if (IsDisposed) { return; }

        if (_pendingSmoothScroll) {
            _mustDoAllViewItems = true;
            return;
        }

        var savedOX = OffsetX;
        var savedOY = OffsetY;

        OnViewChanged();
        UpdateSliderBounds();

        if (savedOX != OffsetX) { OffsetX = savedOX; }
        if (savedOY != OffsetY) { OffsetY = savedOY; }

        CursorPos_Set(CursorPosColumn, CursorPosRow, false);
    }

    private void AutoFilter_Close() {
        if (_autoFilter is not null) {
            _autoFilter.FilterCommand -= AutoFilter_FilterCommand;
            _autoFilter.Dispose();
            _autoFilter = null;
        }
    }

    private void AutoFilter_FilterCommand(object? sender, FilterCommandEventArgs e) {
        if (IsDisposed || Table is not { IsDisposed: false }) { return; }

        switch (e.Command.ToLowerInvariant()) {
            case "":
                break;

            case "filter":
                Filter.RemoveOtherAndAdd(e.Filter);
                //Filter.Remove(e.Column);
                //Filter.Add(e.Filter);
                break;

            case "filterdelete":
                Filter.Remove(e.Column);
                break;

            case "doeinzigartig":
                Filter.Remove(e.Column);
                RowCollection.GetUniques(e.Column, _rowsVisibleUnique, out var einzigartig, out _);
                if (einzigartig.Count > 0) {
                    Filter.Add(new FilterItem(e.Column, FilterType.Istgleich_ODER_GroßKleinEgal, einzigartig));
                    Notification.Show("Die aktuell einzigartigen Einträge wurden berechnet<br>und als <b>ODER-Filter</b> gespeichert.", ImageCode.Trichter);
                } else {
                    Notification.Show("Filterung dieser Spalte gelöscht,<br>da <b>alle Einträge</b> mehrfach vorhanden sind.", ImageCode.Trichter);
                }
                break;

            case "donichteinzigartig":
                Filter.Remove(e.Column);
                RowCollection.GetUniques(e.Column, _rowsVisibleUnique, out _, out var xNichtEinzigartig);
                if (xNichtEinzigartig.Count > 0) {
                    Filter.Add(new FilterItem(e.Column, FilterType.Istgleich_ODER_GroßKleinEgal, xNichtEinzigartig));
                    Notification.Show("Die aktuell <b>nicht</b> einzigartigen Einträge wurden berechnet<br>und als <b>ODER-Filter</b> gespeichert.", ImageCode.Trichter);
                } else {
                    Notification.Show("Filterung dieser Spalte gelöscht,<br>da <b>alle Einträge</b> einzigartig sind.", ImageCode.Trichter);
                }
                break;

            //case "dospaltenvergleich": {
            //        List<RowItem> ro = new();
            //        ro.AddRange(VisibleUniqueRows());

            //        ItemCollectionList ic = new();
            //        foreach (var thisColumnItem in e.Column.Table.Column) {
            //            if (thisColumnItem is not null && thisColumnItem != e.Column) { ic.Add(thisColumnItem); }
            //        }
            //        ic.Sort();

            //        var r = InputBoxListBoxStyle.Show("Mit welcher Spalte vergleichen?", ic, AddType.None, true);
            //        if (r is null || r.Count == 0) { return; }

            //        var c = e.Column.Table.Column[r[0]);

            //        List<string> d = new();
            //        foreach (var thisR in ro) {
            //            if (thisR.CellGetString(e.Column) != thisR.CellGetString(c)) { d.Add(thisR.CellFirstString()); }
            //        }
            //        if (d.Count > 0) {
            //            Filter.Add(new FilterItem(e.Column.Table.Column.First, FilterType.Istgleich_ODER_GroßKleinEgal, d));
            //            Notification.Show("Die aktuell <b>unterschiedlichen</b> Einträge wurden berechnet<br>und als <b>ODER-Filter</b> in der <b>ersten Spalte</b> gespeichert.", ImageCode.Trichter);
            //        } else {
            //            Notification.Show("Keine Filter verändert,<br>da <b>alle Einträge</b> identisch sind.", ImageCode.Trichter);
            //        }
            //        break;
            //    }

            case "doclipboard": {
                    var clipTmp = Clipboard.GetText().Replace('\n', '\r').RemoveChars(Char_NotFromClip).TrimEnd('\r', '\n');
                    Filter.Remove(e.Column);

                    var searchValue = new List<string>(clipTmp.SplitAndCutByCr()).SortedDistinctList();

                    if (searchValue.Count > 0) {
                        Filter.Add(new FilterItem(e.Column, FilterType.Istgleich_ODER_GroßKleinEgal, searchValue));
                    }
                    break;
                }

            case "donotclipboard": {
                    var clipTmp = Clipboard.GetText().RemoveChars(Char_NotFromClip).TrimEnd('\r', '\n');
                    Filter.Remove(e.Column);

                    var searchValue = e.Column.Contents();//  tb.Export_CSV(FirstRow.Without, e.Column, null).SplitAndCutByCr().SortedDistinctList();
                    searchValue.RemoveString(clipTmp.SplitAndCutByCr().SortedDistinctList(), false);

                    if (searchValue.Count > 0) {
                        Filter.Add(new FilterItem(e.Column, FilterType.Istgleich_ODER_GroßKleinEgal, searchValue));
                    }
                    break;
                }
            default:
                Develop.DebugPrint("Unbekannter Command: " + e.Command);
                break;
        }

        if (e.Filter?.Column is { IsDisposed: false } col) {
            col.AddSystemInfo("Filter Clicked", UserName);
        }

        OnAutoFilterClicked(new FilterEventArgs(e.Filter));
    }

    private void AutoScrollDuringDrag(int controlX) {
        var area = AvailableControlPaintArea;
        var threshold = 20.CanvasToControl(Zoom);

        if (controlX < area.Left + threshold) {
            OffsetX += 20;
        } else if (controlX > area.Right - threshold) {
            OffsetX -= 20;
        }
    }

    private void btnEdit_Click(object sender, System.EventArgs e) {
        if (IsDisposed || Table is not { IsDisposed: false } tb) { return; }
        tb.Edit();
    }

    private void CalculateAllViewItems(Dictionary<string, TableElement> allItems) {
        if (IsDisposed || Table is not { IsDisposed: false } tb
            || allItems is null
            || CurrentArrangement is not { } arrangement) {
            _rowsVisibleUnique = new([]);
            // Bestehenden Stand einfrieren statt leeren: Eine kurze Abmeldephase
            // (Tab-Wechsel, Instanztausch beim Reload) darf die Ansicht nicht ins
            // Leere laufen lassen. Der Neuaufbau erfolgt, sobald Table und
            // Arrangement wieder gültig sind.
            _mustDoAllViewItems = true;
            return;
        }

        // SortUsed() ist null bei Tabellen ohne echte Spalten. Leere Sortierung lässt die Pipeline vollständig durchlaufen.
        var sortused = SortUsed() ?? new RowSortDefinition(tb, (ColumnItem?)null, false);

        if (arrangement.ControlColumnsWidth() <= 0 && arrangement.Count > 0) {
            arrangement.Invalidated = true;
            var availWidth = AvailableControlPaintArea.Width - TableElement.IndentWidth.CanvasToControl(Zoom) * MaxIndentOfRows;
            arrangement.ComputeAllColumnPositions(Math.Max(16, availWidth), Zoom);
        }

        _newRowsAllowed = UserEdit_NewRowAllowed();

        List<RowItem> pinnedRows = [.. PinnedRows];
        // filteredRows wird nur iterativ konsumiert; die echte Sortierung passiert später über UserDefCompareKey.
        List<RowItem> filteredRows = [.. FilterCombined.Rows];

        var allrows = pinnedRows.Count == 0 ? filteredRows : pinnedRows.Union(filteredRows).ToList();

        var sortedItems = new List<TableElement>(allrows.Count + 8);

        CalculateAllViewItems_AddHeadElements(allItems, arrangement, sortedItems, FilterCombined, sortused);

        CalculateAllViewItems_NewRow(allItems, arrangement, _newRowsAllowed, true, sortedItems);

        CalculateAllViewItems_AddCaptions(allItems, arrangement, filteredRows);

        var visibleRowListItems = CalculateAllViewItems_Rows(allItems, arrangement, allrows, pinnedRows, sortused, filteredRows);

        CalculateAllViewItems_Collapsed(allItems);

        CalculateAllViewItems_HildeAllItems(allItems, arrangement);

        CalculateAllViewItems_AddCaptionsAndRows(allItems, arrangement, sortedItems, visibleRowListItems);

        CalculateAllViewItems_NewRow(allItems, arrangement, _newRowsAllowed, false, sortedItems);
        CalculateAllViewItems_AddFootElements(allItems, arrangement, sortedItems);

        CalculateAllViewItems_CalculateYPosition(sortedItems, arrangement);

        // Über FilterCombined.Rows kann mitten im Aufbau ein Chunk nachgeladen
        // werden. Das Loaded-Event tauscht daraufhin CurrentArrangement aus und
        // stößt verschachtelt einen Neuaufbau an. Dieser Durchlauf arbeitet mit
        // dem alten Arrangement (inkl. alter gecachter Spaltenbreiten) weiter
        // und würde das korrekte Ergebnis überbügeln — deshalb verwerfen und
        // über das Flag neu aufbauen.
        if (!ReferenceEquals(arrangement, CurrentArrangement)) {
            _mustDoAllViewItems = true;
            return;
        }

        _rowsVisibleUnique = allrows;
        _cachedRowViewItems = new List<RowTableElement>(visibleRowListItems.Count);
        _rowLookup.Clear();
        var fixedItemCount = 0;
        var maxIndent = 0;
        var bottom = 0;
        for (var i = 0; i < sortedItems.Count; i++) {
            var item = sortedItems[i];
            maxIndent = Math.Max(maxIndent, item.Indent);
            // Bei überlappenden Kapitelköpfen bleibt die vollständige Suche nötig.
            if (item.CanvasPosition.Y < bottom || item.CanvasPosition.Height < 0) { fixedItemCount = -1; }
            if (item.IgnoreYOffset && fixedItemCount >= 0) {
                fixedItemCount = i == fixedItemCount ? fixedItemCount + 1 : -1;
            }
            bottom = item.CanvasPosition.Bottom;
            if (item is RowTableElement rli) {
                _cachedRowViewItems.Add(rli);
                _rowLookup.TryAdd(rli.Row, rli);
            }
        }
        _fixedItemCount = fixedItemCount;
        MaxIndentOfRows = maxIndent;
        _sortedViewItems = sortedItems;

        // ERST nach _cachedRowViewItems/_rowLookup: DoCursorPos benötigt die
        // aktuellen Collections, um verwaiste CursorPosRow-/CursorPosColumn-
        // Referenzen auf die neuen Instanzen migrieren zu können.
        DoCursorPos();
    }

    /// <summary>
    /// Einheitlicher Caption- und Zeilen-Aufbau. Fügt bei jedem Kapitel-Wechsel die benötigten Header inkl. Hierarchie ein.
    /// </summary>
    private void CalculateAllViewItems_AddCaptionsAndRows(Dictionary<string, TableElement> allItems, ColumnViewCollection arrangement, List<TableElement> sortedItems, List<RowTableElement> sortedRows) {
        _chapterBlockRows.Clear();

        // Wiederholte Kapitel: jeder Kapitel-Wechsel erzeugt einen eigenen Block-Header,
        // derselbe Header kann mehrfach auftreten.
        var repeatChapters = !arrangement.ChaptersUnique;

        // Wiederholte Kapitel ohne einziges echtes Kapitel: gar keine Header anzeigen — auch nicht das leere, als "-" dargestellte.
        if (repeatChapters && sortedRows.TrueForAll(rli => string.IsNullOrEmpty(rli.AlignsToChapter))) {
            repeatChapters = false;
        }

        // Angepinnte Zeilen ganz oben — ohne Kapitel-Header (MarkYellow + leer).
        foreach (var rli in sortedRows) {
            if (rli.MarkYellow && string.IsNullOrEmpty(rli.AlignsToChapter)) {
                sortedItems.Add(rli);
            }
        }

        // _collapsed enthält nur direkt eingeklappte Kapitel; Nachfahren über HasCollapsedAncestor verbergen.
        var collapsedSet = new HashSet<string>(_collapsed, StringComparer.OrdinalIgnoreCase);

        string? lastChapter = null;
        List<RowItem>? currentBlockRows = null;
        var blockCollapsed = false;

        // Wiederholte Kapitel: eingeklapptes Vorfahr-Kapitel, dessen Nachfahren ebenfalls verbergen werden.
        string? collapsedAncestor = null;

        foreach (var rli in sortedRows) {
            if (rli.MarkYellow && string.IsNullOrEmpty(rli.AlignsToChapter)) { continue; }

            var chapter = rli.AlignsToChapter;

            if (string.IsNullOrEmpty(chapter)) {
                // Wiederholte Kapitel: leerer Kapitel-Wert wird als eigener Block behandelt. Sonst: Zeile ohne Header.
                if (!repeatChapters || rli.Arrangement?.ColumnForChapter is not { IsDisposed: false }) {
                    sortedItems.Add(rli);
                    lastChapter = null;
                    currentBlockRows = null;
                    blockCollapsed = false;
                    collapsedAncestor = null;
                    continue;
                }
            }

            // Wiederholte Kapitel: Zeile unter eingeklapptem Vorfahr verbergen, aber in den Block aufnehmen.
            if (repeatChapters && collapsedAncestor is { Length: > 0 } anc
                && chapter.StartsWith(anc + RowCaptionTableElement.Kapiteltrenner, StringComparison.OrdinalIgnoreCase)) {
                if (currentBlockRows is not null && rli.Row is { IsDisposed: false } descRow) {
                    currentBlockRows.Add(descRow);
                }
                lastChapter = chapter;
                continue;
            }

            // Kapitel-Wechsel? Header einfügen.
            if (!string.Equals(chapter, lastChapter, StringComparison.OrdinalIgnoreCase)) {
                var hierarchy = chapter.ChapterPathHierarchy();
                if (hierarchy.Count == 0) {
                    // Leeres Kapitel (nur bei wiederholten Kapiteln): einzelner Header auf Ebene 0.
                    hierarchy = [string.Empty];
                }
                var lastHierarchy = string.IsNullOrEmpty(lastChapter) ? [] : lastChapter.ChapterPathHierarchy();

                // LCP-Tiefe (Longest Common Prefix) der beiden Hierarchien.
                var lcpDepth = 0;
                while (lcpDepth < hierarchy.Count && lcpDepth < lastHierarchy.Count
                       && string.Equals(hierarchy[lcpDepth], lastHierarchy[lcpDepth], StringComparison.OrdinalIgnoreCase)) {
                    lcpDepth++;
                }

                // Bei Rückkehr an einen Vorfahr den Leaf-Header erneut anzeigen.
                var startDepth = lcpDepth == hierarchy.Count ? Math.Max(0, hierarchy.Count - 1) : lcpDepth;

                for (var i = startDepth; i < hierarchy.Count; i++) {
                    var headerChapter = hierarchy[i];

                    // Bei wiederholten Kapiteln kein Vorfahr-Verstecken — Header und Zeilen bleiben sichtbar.
                    if (!repeatChapters && HasCollapsedAncestor(headerChapter, collapsedSet)) {
                        blockCollapsed = true;
                        break;
                    }

                    // Original-Schreibweise aus dem gecachten Canonical-Item holen,
                    // da AlignsToChapter upper-cased ist.
                    if (rli.Arrangement is not { } rliArr) {
                        blockCollapsed = true;
                        break;
                    }

                    RowCaptionTableElement headerItem;
                    if (allItems.TryGetValue(RowCaptionTableElement.Identifier(headerChapter), out var capItem) && capItem is RowCaptionTableElement rcli) {
                        // Wiederholte Kapitel: neue Instanz pro Block. Kapitel einzigartig: Original wiederverwenden (IsExpanded erhalten).
                        headerItem = repeatChapters
                            ? new RowCaptionTableElement(rcli.ChapterText, rliArr)
                            : rcli;
                    } else {
                        headerItem = new RowCaptionTableElement(headerChapter, rliArr);
                    }

                    if (i == hierarchy.Count - 1) {
                        // Leaf: Collapse-Zustand bestimmen.
                        if (repeatChapters) {
                            // Wiederholte Kapitel: pro Block anhand der ersten Zeile.
                            blockCollapsed = rli.Row is { IsDisposed: false } firstRow
                                             && _collapsedBlockFirstRowKeys.Contains(firstRow.KeyName);
                        } else {
                            // Kapitel einzigartig: pro Kapitel anhand des Chapter-Texts.
                            blockCollapsed = collapsedSet.Contains(headerChapter);
                        }
                        headerItem.IsExpanded = !blockCollapsed;
                        currentBlockRows = [];
                        _chapterBlockRows[headerItem] = currentBlockRows;
                    } else {
                        // Vorfahr-Header: nur optische Gliederung. Wiederholte Kapitel: immer expanded.
                        headerItem.IsExpanded = repeatChapters || !collapsedSet.Contains(headerChapter);
                    }

                    sortedItems.Add(headerItem);
                }

                lastChapter = chapter;
            }

            // Zeile nur anzeigen, wenn der Block nicht eingeklappt ist.
            if (!blockCollapsed) {
                sortedItems.Add(rli);
            }

            // Block-Zeilen immer sammeln (auch eingeklappte).
            if (currentBlockRows is not null && rli.Row is { IsDisposed: false } blockRow) {
                currentBlockRows.Add(blockRow);
            }

            // Wiederholte Kapitel: eingeklappte Blöcke als Vorfahr merken, nicht eingeklappte setzen zurück.
            if (repeatChapters) {
                collapsedAncestor = blockCollapsed ? chapter : null;
            }
        }
    }

    private void CalculateAllViewItems_AddFootElements(Dictionary<string, TableElement> allItems, ColumnViewCollection arrangement, List<TableElement> sortedItems) {
        allItems.TryGetValue(TableEndTableElement.Identifier, out var teli);
        if (teli is not TableEndTableElement tableEnd) {
            tableEnd = new TableEndTableElement(arrangement);
            allItems.Add(tableEnd.KeyName, tableEnd);
        }
        tableEnd.Visible = arrangement.ShowHead;
        tableEnd.IgnoreYOffset = false;
        sortedItems.Add(tableEnd);
    }

    private void CalculateAllViewItems_AddHeadElements(Dictionary<string, TableElement> allItems, ColumnViewCollection arrangement, List<TableElement> sortedItems, FilterCollection filterCombined, RowSortDefinition sortused) {
        if (!arrangement.ShowHead) { return; }

        // Spaltenbuchstaben-Leiste (A, B, C, ...) ganz oben.
        // Bei ColumnHeaderMode.Ohne wird die Leiste gar nicht erst zu sortedItems hinzugefügt,
        // da CalculateAllViewItems_CalculateYPosition die Sichtbarkeit aller Items pauschal auf true setzt.
        if (arrangement.ColumnHeaderMode != ColumnHeaderMode.Ohne) {
            var columnHeaderBar = GetOrCreateHeadItem(allItems, ColumnHeaderBarTableElement.Identifier, arrangement, () => new ColumnHeaderBarTableElement(arrangement));
            columnHeaderBar.Visible = true;
            columnHeaderBar.SheetStyle = SheetStyle;
            columnHeaderBar.Mode = arrangement.ColumnHeaderMode;
            sortedItems.Add(columnHeaderBar);
        }

        for (var z = 0; z < 3; z++) {
            var add = Ansichtbearbeitung;
            if (!add) {
                foreach (var thisColumn in arrangement) {
                    if (thisColumn.Column is { IsDisposed: false } c && !string.IsNullOrEmpty(c.CaptionGroup(z))) { add = true; break; }
                }
            }

            // Caption 1 bis 3 Expand Button
            if (add) {
                var captionBar = GetOrCreateHeadItem(allItems, CaptionBarListItemTableElement.Identifier(z), arrangement, () => new CaptionBarListItemTableElement(arrangement, z));
                captionBar.Visible = arrangement.ShowHead;
                sortedItems.Add(captionBar);
            }
        }

        // Grüner Expand Button
        var collapseBar = GetOrCreateHeadItem(allItems, CollapesBarTableElement.Identifier, arrangement, () => new CollapesBarTableElement(arrangement));
        collapseBar.Visible = arrangement.ShowHead;
        sortedItems.Add(collapseBar);

        // Spaltenköpfe direkt
        var columnHead = GetOrCreateHeadItem(allItems, ColumnsHeadTableElement.Identifier, arrangement, () => new ColumnsHeadTableElement(arrangement));
        columnHead.Visible = arrangement.ShowHead;
        sortedItems.Add(columnHead);

        //// Die Infos
        //allItems.TryGetValue(RowInfoListItem.Identifier, out var itemAdmin);
        //if (itemAdmin is not RowInfoListItem itemHeadx) {
        //    itemHeadx = new RowInfoListItem(arrangement);
        //    allItems.Add(itemHeadx.KeyName, itemHeadx);
        //}
        //itemHeadx.Visible = arrangement.ShowHead;
        //sortedItems.Add(itemHeadx);

        // Die Sortierung
        var sortAnzeige = GetOrCreateHeadItem(allItems, SortBarTableElement.Identifier, arrangement, () => new SortBarTableElement(arrangement));
        sortAnzeige.Visible = arrangement.ShowHead;
        sortAnzeige.FilterCombined = filterCombined;
        sortAnzeige.Sort = sortused;
        sortedItems.Add(sortAnzeige);

        // Filterleiste — nur, wenn mindestens eine Spalte gefiltert werden
        // kann oder bereits Filter aktiv sind.
        var columnFilter = GetOrCreateHeadItem(allItems, FilterBarTableElement.Identifier, arrangement, () => new FilterBarTableElement(arrangement));
        columnFilter.Visible = arrangement.ShowHead
            && (filterCombined.Count > 0 || arrangement.RenderingItems.Any(c => c.AutoFilterSymbolPossible));

        if (columnFilter.Visible) {
            columnFilter.FilterCombined = filterCombined;
            columnFilter.RowsFilteredCount = filterCombined.Rows.Count;
            sortedItems.Add(columnFilter);
        }

        // Ansichtbearbeitung-Leiste
        if (Ansichtbearbeitung) {
            var editBar = GetOrCreateHeadItem(allItems, EditBarTableElement.Identifier, arrangement, () => new EditBarTableElement(arrangement));
            editBar.Visible = true;
            sortedItems.Add(editBar);
        }
    }

    private void CalculateAllViewItems_CalculateYPosition(List<TableElement> sortedItems, ColumnViewCollection arrangement) {
        var columnsWidth = (int)arrangement.ControlColumnsWidth().ControlToCanvas(Zoom);
        var key = RowTableElement.BuildColumnWidthsKey(arrangement, columnsWidth);

        var y = 0;

        foreach (var thisItem in sortedItems) {
            thisItem.Visible = true;
            // Indent zur Spaltenbreite addieren: Beim Zeichnen werden die Spalten
            // um IndentWidth * Indent nach rechts verschoben. Die CanvasPosition-
            // Breite muss das abdecken, sonst wird die Zeile zu früh abgeschnitten.
            var wi = columnsWidth + TableElement.IndentWidth * thisItem.Indent;
            var height = thisItem is RowTableElement row
                ? row.HeightInControl(columnsWidth, key)
                : thisItem.HeightInControl(ListBoxAppearance.Listbox, columnsWidth, Design.Item_ListBox);
            thisItem.CanvasPosition = new Rectangle(0, y, wi, height);
            y = thisItem.CanvasPosition.Bottom;
        }
    }

    /// <summary>
    /// Befüllt _collapsed mit den direkt eingeklappten Kapiteln (als Großschreibung).
    /// </summary>
    private void CalculateAllViewItems_Collapsed(Dictionary<string, TableElement> allItems) {
        _collapsed.Clear();

        foreach (var thisR in allItems.Values) {
            if (thisR is RowCaptionTableElement { IsDisposed: false, IsExpanded: false } rcli) {
                _collapsed.Add(rcli.ChapterText.ToUpperInvariant());
            }
        }
    }

    private void CalculateAllViewItems_HildeAllItems(Dictionary<string, TableElement> allItems, ColumnViewCollection arrangement) {
        var columnsWidth = (int)arrangement.ControlColumnsWidth().ControlToCanvas(Zoom);

        foreach (var thisItem in allItems.Values) {
            thisItem?.Visible = false;

            if (thisItem is TableElement rbli) {
                rbli.Arrangement = arrangement;
                var wi = columnsWidth + TableElement.IndentWidth * rbli.Indent;
                rbli.CanvasPosition = rbli.CanvasPosition with { Width = wi };
            }
        }
    }

    private void CalculateAllViewItems_NewRow(Dictionary<string, TableElement> allItems, ColumnViewCollection arrangement, string newRowsAllowed, bool headPosition, List<TableElement> sortedItems) {
        if (!string.IsNullOrEmpty(newRowsAllowed)) { return; }

        // Kapitel einzigartig: Neue-Zeile-Element im Kopf; bei wiederholten Kapiteln unten.
        if (arrangement.ChaptersUnique != headPosition) { return; }

        allItems.TryGetValue(NewRowTableElement.Identifier, out var nri);
        if (nri is not NewRowTableElement newRow) {
            newRow = new NewRowTableElement(arrangement);
            allItems.Add(newRow.KeyName, newRow);
        }
        newRow.IgnoreYOffset = headPosition;
        newRow.Visible = true;
        newRow.FilterCombined = FilterCombined;

        sortedItems.Add(newRow);
    }

    /// <summary>
    /// Einfüge-Index für Spalten-Drag/Drop anhand der Maus-X-Position.
    /// </summary>
    private int CalculateColumnSortInsertIndex(int controlX) {
        if (CurrentArrangement is not { IsDisposed: false } ca) { return -1; }

        for (var i = 0; i < ca.Count; i++) {
            if (ca[i] is not { } cvi) { continue; }
            if (cvi.Column is null && cvi.FixedWidth == 0) { continue; }

            var left = cvi.ControlColumnLeft(OffsetX);
            var right = cvi.ControlColumnRight(OffsetX);

            if (controlX < left) { return i; }
            if (controlX <= right) {
                return controlX < left + (right - left) / 2 ? i : i + 1;
            }
        }

        return ca.Count;
    }

    private void Cell_CellValueChanged(object? sender, CellEventArgs e) {
        // Skripte können Zelländerungen außerhalb des UI-Threads auslösen.
        if (IsDisposed || Disposing) { return; }
        if (InvokeRequired) {
            BeginInvoke(new Action(() => Cell_CellValueChanged(sender, e)));
            return;
        }
        if (e.Row.IsDisposed || e.Column.IsDisposed || e.Row.Table != Table) { return; }

        if (_allViewItems.Count > 0) { _changedRows.Add(e.Row); }
        var ca = _currentArrangement;
        if (ca is { IsDisposed: false } && ca[e.Column] is { IsDisposed: false } cv) {
            cv.Invalidate_CanvasContentWidth();
        }

        // Änderungen der Kapitelspalte können die gesamte Hierarchie verschieben.
        Invalidate_AllViewItems(ca is not { IsDisposed: false } || e.Column == ca.ColumnForChapter);
    }

    private (ColumnViewItem?, TableElement?) CellOnCoordinate(ColumnViewCollection? ca, CanvasMouseEventArgs e) {
        var row = RowItemAtPosition(e.ControlY);
        return (ColumnOnCoordinate(ca, e, row), row);
    }

    private void CloseAllComponents() {
        if (InvokeRequired) {
            Invoke(new Action(CloseAllComponents));
            return;
        }
        if (IsDisposed) { return; }

        Edit_Close();
        AutoFilter_Close();

        if (Table is not { IsDisposed: false }) { return; }
        FloatingForm.Close(this);
        Forms.QuickInfo.Close();
    }

    private void CollapseThis(string[] t) {
        if (AllViewItems is not { } avi) { return; }
        var did = false;
        var tSet = new HashSet<string>(t);

        foreach (var thisItem in avi.Values) {
            if (thisItem is RowCaptionTableElement { IsDisposed: false } rcli) {
                if (rcli.IsExpanded == tSet.Contains(rcli.ChapterText)) {
                    rcli.IsExpanded = !rcli.IsExpanded;
                    did = true;
                }
            }
        }

        if (did) { Invalidate_AllViewItems(false); }
    }

    /// <summary>
    /// Auswahlliste für eine Strategie mit Suggestions. Content-Spalte hat Vorrang vor Style-Spalte.
    /// </summary>
    private List<ListItem> CollectEditItems(ColumnItem? contentColumn, ColumnItem? styleColumn, RowItem? contentRow, CellExtEventArgs? cellInfo) {
        var column = contentColumn ?? styleColumn;
        if (column is not { IsDisposed: false } col) { return []; }

        var renderer = cellInfo?.ColumnView is { IsDisposed: false } cv
            ? cv.GetRenderer(SheetStyle)
            : RendererOf(col, SheetStyle);

        return ItemsOf(col, contentRow, 1000, renderer);
    }

    /// <summary>
    /// Meldet Aufnahme oder Entfernung einer Spalte: die Ansicht folgt sofort
    /// der neuen Spaltenlage; beim Entfernen der Cursor-Spalte wird der Cursor zurückgesetzt.
    /// </summary>
    private void Column_FragmentChanged(object? sender, FragmentChangedEventArgs e) {
        switch ((FragmentTagType)e.TypeSelector) {
            case FragmentTagType.ItemAdd:
                _Table_ViewChanged(sender, System.EventArgs.Empty);
                break;

            case FragmentTagType.ItemRemove:
                if (CursorPosColumn?.Column?.KeyName == e.SourceKey) { CursorPos_Reset(); }
                _Table_ViewChanged(sender, System.EventArgs.Empty);
                break;
        }
    }

    private ColumnViewItem? ColumnOnCoordinate(ColumnViewCollection? ca, CanvasMouseEventArgs? e, TableElement? row = null) {
        if (ca is not { IsDisposed: false } || e is null) { return null; }

        // Eingerückte Zeilen verschieben alle Spalten beim Zeichnen nach
        // rechts (RowBackground.DrawExplicit: indentOffset). Die Hit-Detection
        // muss denselben Versatz berücksichtigen, sonst wird der Klick der
        // falschen Spalte zugeordnet — z.B. trifft ein Klick auf den visuell
        // verschobenen Pin-Button eine andere Spalte, während ein Klick in
        // den leeren Indent-Bereich fälschlich als Pin-Klick gewertet wird.
        var indentOffset = row is null ? 0 : TableElement.IndentWidth.CanvasToControl(Zoom) * row.Indent;

        foreach (var thisViewItem in ca.RenderingItems) {
            if (e.ControlX >= thisViewItem.ControlColumnLeft(OffsetX) + indentOffset && e.ControlX <= thisViewItem.ControlColumnRight(OffsetX) + indentOffset) { return thisViewItem; }
        }

        return null;
    }

    private void ContextMenu_ContentCopy(object? sender, ContextMenuEventArgs e) {
        var (column, row, _, _, _) = GetContextData(e.HotItem);
        var rli = GetRow(row, null);
        var cp = rli?.ControlPosition(Zoom, OffsetX, OffsetY) ?? Rectangle.Empty;
        var vi = CurrentArrangement?[column];
        CopyToClipboard(column, row, true, PointToScreen(new Point(vi?.ControlColumnRight(OffsetX) ?? 0, cp.Y)));
    }

    private void ContextMenu_ContentDelete(object? sender, ContextMenuEventArgs e) {
        var (column, row, _, _, _) = GetContextData(e.HotItem);

        if (TableViewForm.EditableErrorMessage(row?.Table, row)) { return; }
        row?.CellSet(column, string.Empty, "Inhalt Löschen Kontextmenü");
    }

    private void ContextMenu_ContentEditWithTextfield(object? sender, ContextMenuEventArgs e) {
        var (column, row, _, _, viewItem) = GetContextData(e.HotItem);

        if (column is null || row is null || viewItem is null) { return; }
        if (TableViewForm.EditableErrorMessage(row.Table, row)) { return; }
        if (GetRow(row, null) is not { } rli) { return; }

        var oldval = row.CellGetString(column);
        var ntxt = Forms.InputBox.Show("Inhalt der Spalte <b>" + column.ReadableText() + "</b> bearbeiten:", oldval, column, column.MultiLine);

        // InputBox liefert bei Abbruch leer; eine Zelle wird über "Inhalt löschen" geleert.
        if (ntxt is not { Length: > 0 } neuerText || neuerText == oldval) { return; }
        NotEditableInfo(UserEdited(this, neuerText, viewItem, rli, (row, column, oldval)));
    }

    private void ContextMenu_HideOrDeleteColumn(object? sender, ContextMenuEventArgs e) {
        var (column, _, _, _, viewItem) = GetContextData(e.HotItem);
        if (Table is not { IsDisposed: false } tb) { return; }
        if (CurrentArrangement is not { } ca) { return; }

        // Defensive Admin-Prüfung (Enabled-Zustand im Kontextmenü ist nur UI).
        if (!tb.IsAdministrator()) { return; }

        if (TableViewForm.EditableErrorMessage(tb, null)) { return; }

        // Die registrierte Ansicht zur angezeigten Arbeitskopie — Änderungen
        // laufen direkt in die Sammlung, die Arbeitskopie wird neu aufgebaut.
        if (tb.ColumnArrangements.GetByKey(ca.KeyName) is not { IsDisposed: false } registered) { return; }

        // Virtuelle Spalte (kein ColumnItem) nur ausblenden. Echte Spalten weiter unten behandeln.
        if (column is null) {
            if (viewItem?.StorageKey is { } sk && registered.FirstOrDefault(x => x.StorageKey == sk) is { } vItem) {
                _ = registered.Remove(vItem, ChangeFlags.None);
            }
            return;
        }

        if (IsAnsicht0(ca)) {
            if (Forms.MessageBox.Show($"Spalte <b>{column.Caption}</b> wirklich löschen?", ImageCode.Frage, "Löschen", "Abbrechen") != 0) { return; }

            tb.Column.Remove(column);
            foreach (var arr in tb.ColumnArrangements) {
                if (arr[column] is { } vi) { _ = arr.Remove(vi, ChangeFlags.None); }
            }
        } else {
            if (registered[column] is { } parsedViewItem) { _ = registered.Remove(parsedViewItem, ChangeFlags.None); }
        }

        InvalidateCurrentArrangement();
    }

    private void ContextMenu_KeyCopy(object? sender, ContextMenuEventArgs e) {
        var (_, row, _, _, _) = GetContextData(e.HotItem);
        if (row is null) { return; }

        if (CopytoClipboard(row.KeyName)) {
            QuickNote.Show(NoteSymbols.Ok, LanguageTool.DoTranslate("Kopiert.", true));
        } else {
            QuickNote.Show(NoteSymbols.Critical, "Fehlgeschlagen");
        }
    }

    private void ContextMenu_NewColumn(object? sender, ContextMenuEventArgs e) {
        if (Table is not { IsDisposed: false } tb) { return; }
        if (CurrentArrangement is not { } ca) { return; }

        if (TableViewForm.EditableErrorMessage(tb, null)) { return; }

        var (column, _, _, _, _) = GetContextData(e.HotItem);
        ColumnsHeadTableElement.ShowDummyColumnDropDown(ca, this, column);
    }

    private void ContextMenu_Pin(object? sender, ContextMenuEventArgs e) {
        var (_, row, _, _, _) = GetContextData(e.HotItem);

        PinAdd(row);
    }

    private void ContextMenu_ResetSort(object? sender, ContextMenuEventArgs e) {
        SimilarityColumnItem.Reset();
        SortDefinitionTemporary = null;
    }

    private void ContextMenu_RestorePreviousContent(object? sender, ContextMenuEventArgs e) {
        var (column, row, _, _, _) = GetContextData(e.HotItem);

        if (TableViewForm.EditableErrorMessage(row?.Table, row)) { return; }
        DoUndo(column, row);
    }

    private void ContextMenu_SearchAndReplace(object? sender, ContextMenuEventArgs e) {
        if (Table is not { IsDisposed: false } tb || !tb.IsAdministrator()) { return; }
        OpenSearchAndReplaceInCells();
    }

    private void ContextMenu_ShowAll(object? sender, ContextMenuEventArgs e) {
        var (column, _, _, _, _) = GetContextData(e.HotItem);
        if (column is null) { return; }

        var sb = new StringBuilder();
        foreach (var t in column.Contents(FilterCombined, PinnedRows)) {
            sb.AppendLine((column.TextFormatingAllowed ? t.HtmlToPlain() : t));
        }

        var tv = new Forms.TextView(sb.ToString(), column.Caption);
        tv.Show();
    }

    private void ContextMenu_SortAZ(object? sender, ContextMenuEventArgs e) {
        var (column, _, _, _, _) = GetContextData(e.HotItem);
        if (Table is not { IsDisposed: false } tb) { return; }

        SortDefinitionTemporary = new RowSortDefinition(tb, column, false);
    }

    private void ContextMenu_SortZA(object? sender, ContextMenuEventArgs e) {
        var (column, _, _, _, _) = GetContextData(e.HotItem);
        if (Table is not { IsDisposed: false } tb) { return; }

        SortDefinitionTemporary = new RowSortDefinition(tb, column, true);
    }

    private void ContextMenu_Statistics(object? sender, ContextMenuEventArgs e) {
        var (column, _, _, _, _) = GetContextData(e.HotItem);
        if (column is null) { return; }

        var split = false;
        if (column.MultiLine) {
            split = Forms.MessageBox.Show("Zeilen als Ganzes oder aufsplitten?", ImageCode.Frage, "Ganzes", "Splitten") != 0;
        }

        var txt = column.Statistik(_rowsVisibleUnique, !split);
        if (string.IsNullOrEmpty(txt)) { return; }

        var tv = new Forms.TextView(txt, "Statistik");
        tv.Show();
    }

    private void ContextMenu_Sum(object? sender, ContextMenuEventArgs e) {
        var (column, _, _, _, _) = GetContextData(e.HotItem);
        if (column is null) { return; }

        var summe = column.Summe(FilterCombined);
        if (!summe.HasValue) {
            QuickNote.Show(NoteSymbols.Critical, "Summe fehlgeschlagen");
        } else {
            Forms.MessageBox.Show("Summe dieser Spalte, nur angezeigte Zeilen: <br><b>" + summe, ImageCode.Summe, "OK");
        }
    }

    private void ContextMenu_Unpin(object? sender, ContextMenuEventArgs e) {
        var (_, row, _, _, _) = GetContextData(e.HotItem);

        PinRemove(row);
    }

    private void Cursor_Move(Direction direction) {
        if (IsDisposed || Table is not { IsDisposed: false }) { return; }

        if (CurrentArrangement is not { IsDisposed: false } ca) {
            CursorPos_Set(null, null, false);
            return;
        }

        if (direction == Direction.None) { return; }

        var newColumn = CursorPosColumn;
        var newRow = CursorPosRow;

        if (newColumn is not null) {
            if (direction.HasFlag(Direction.Links)) {
                if (ca.PreviousVisible(newColumn) is { } c) { newColumn = c; }
            }
            if (direction.HasFlag(Direction.Rechts)) {
                if (ca.NextVisible(newColumn) is { } c) { newColumn = c; }
            }
        }

        if (newRow is not null) {
            if (direction.HasFlag(Direction.Oben)) {
                var prev = View_PreviousRow(newRow);
                if (prev is not null) { newRow = prev; }
            }
            if (direction.HasFlag(Direction.Unten)) {
                var next = View_NextRow(newRow);
                if (next is not null) { newRow = next; }
            }
        }

        CursorPos_Set(newColumn, newRow, true);
    }

    private void DoColumnSortReorder(ColumnViewItem sourceCvi, int insertIndex) {
        if (Table is not { IsDisposed: false } tb) { return; }
        if (CurrentArrangement is not { IsDisposed: false } ca) { return; }
        if (!tb.IsAdministrator()) { return; }
        if (!ColumnMoveAllowed) { return; }

        var editable = ca.IsNowEditable();
        if (!string.IsNullOrEmpty(editable)) {
            NotEditableInfo(editable);
            return;
        }

        // Die gezogene Instanz kann beim Neuaufbau der Ansicht veraltet sein —
        // der Eintrag wird deshalb über den Schlüssel in der registrierten
        // Ansicht gesucht; die Verschiebung läuft direkt in die Sammlung.
        if (tb.ColumnArrangements.GetByKey(ca.KeyName) is not { IsDisposed: false } registered
            || registered[sourceCvi.KeyName] is not { IsDisposed: false } movedCvi) { return; }

        registered.Move(registered.IndexOf(movedCvi), insertIndex);

        var newIndex = registered.IndexOf(movedCvi);

        var hasPermanentAfter = false;
        for (var i = newIndex + 1; i < registered.Count; i++) {
            if (registered[i] is { Permanent: true }) {
                hasPermanentAfter = true;
                break;
            }
        }

        if (hasPermanentAfter) {
            movedCvi.Permanent = true;
        } else if (movedCvi.Permanent) {
            var hasNonPermanentBefore = false;
            for (var i = 0; i < newIndex; i++) {
                if (registered[i] is { Permanent: false }) {
                    hasNonPermanentBefore = true;
                    break;
                }
            }
            if (hasNonPermanentBefore) {
                movedCvi.Permanent = false;
            }
        }

        InvalidateCurrentArrangement();
    }

    private void DoCursorPos() {
        // Verwaiste CursorPosRow-/CursorPosColumn-Instanzen nach einem Neuaufbau migrieren.
        if (CursorPosRow is { Row: { IsDisposed: false } cursorRow } oldRli) {
            // Über RowItem-Identität + Kapitel-Caption migrieren, nicht über _rowLookup.
            var freshRli = GetRow(cursorRow, oldRli.AlignsToChapter);
            if (freshRli is not null && !ReferenceEquals(freshRli, oldRli)) {
                CursorPosRow = freshRli;
            }
        }

        if (CursorPosColumn is { Column: { IsDisposed: false } cursorCol } oldCvi
            && CurrentArrangement is { IsDisposed: false } ca
            && ca[cursorCol] is { } freshCvi && !ReferenceEquals(freshCvi, oldCvi)) {
            CursorPosColumn = freshCvi;
        }

        foreach (var rdli in _cachedRowViewItems) {
            rdli.Column = ReferenceEquals(CursorPosRow, rdli) ? CursorPosColumn?.Column : null;
        }
    }

    /// <summary>
    /// Führt Filter und FilterFix zusammen und schreibt das Ergebnis in FilterCombined.
    /// </summary>
    private void DoFilterCombined() {
        var filterEmpty = Filter.Count == 0;
        var fixEmpty = FilterFix is not { IsDisposed: false, Count: > 0 };

        if (filterEmpty && fixEmpty) {
            if (FilterCombined.Table != Filter.Table) {
                _ = FilterCombined.Update(new FilterCollection(Filter.Table, "EmptyCombined"), string.Empty);
            } else {
                FilterCombined.Clear();
            }
        } else {
            using var nfc = new FilterCollection(Filter.Table, "TmpFilterCombined");

            nfc.Table = Filter.Table;
            nfc.RemoveOtherAndAdd(Filter, null);
            nfc.RemoveOtherAndAdd(FilterFix, "Filter aus übergeordneten Element");

            _ = FilterCombined.Update(nfc, nfc.Coment);
        }

        Invalidate_AllViewItems(false);
    }

    /// <summary>
    /// Zeichnet den Einfüge-Indikator (16px breit) für das Spalten-Drag/Drop.
    /// </summary>
    private void DrawColumnSortInsertIndicator(Graphics gr, ColumnViewCollection ca) {
        var area = AvailableControlPaintArea;

        // Entspricht die Einfüge-Position der aktuellen Position, die eigene Spalte markieren
        if (_dragItem is ColumnViewItem srcCol && srcCol.IsOk()) {
            var sourceIdx = ca.IndexOf(srcCol);
            if (sourceIdx >= 0 && (_dragInsertIndex == sourceIdx || _dragInsertIndex == sourceIdx + 1)) {
                var left = srcCol.ControlColumnLeft(OffsetX);
                var width = srcCol.ControlColumnWidth();
                DrawInsertIndicatorRect(gr, new Rectangle(left, area.Top, width, area.Height));
                return;
            }
        }

        // 16-Pixel-Indikator an der Einfüge-Position
        const int indicatorHalf = 8;
        int indicatorX;

        // Die Spalte finden, vor der eingefügt wird
        ColumnViewItem? targetCvi = null;
        for (var i = 0; i < ca.Count; i++) {
            if (ca[i] is { } cvi && cvi.IsOk() && i >= _dragInsertIndex) {
                targetCvi = cvi;
                break;
            }
        }

        if (targetCvi is { IsDisposed: false }) {
            var left = targetCvi.ControlColumnLeft(OffsetX);
            indicatorX = left - indicatorHalf;
        } else {
            // Am Ende: nach der letzten sichtbaren Spalte
            ColumnViewItem? lastCvi = null;
            for (var i = ca.Count - 1; i >= 0; i--) {
                if (ca[i] is { } cvi && cvi.IsOk()) {
                    lastCvi = cvi;
                    break;
                }
            }
            if (lastCvi is not { IsDisposed: false }) { return; }
            var right = lastCvi.ControlColumnRight(OffsetX);
            indicatorX = right - indicatorHalf;
        }

        DrawInsertIndicatorRect(gr, new Rectangle(indicatorX, area.Top, indicatorHalf * 2, area.Height));
    }

    /// <summary>
    /// Zeichnet die sichtbaren Elemente und sammelt gezeichnete Zeilen für RepairVisibleRowsAfterDraw.
    /// </summary>
    private void DrawItems(List<TableElement> list, (int Start, int End) range, bool ignoreYOffset, Graphics gr, Rectangle visControlArea, int offsetX, int offsetY, States controlState, Design controlDesign, Design itemDesign, float zoom, int clipTop) {
        try {
            for (var i = range.Start; i < range.End; i++) {
                var thisItem = list[i];
                // Im eingefrorenen Reload-Stand können bereits verworfene Zeilen stehen.
                if (thisItem.IgnoreYOffset != ignoreYOffset || thisItem is RowTableElement { Row.IsDisposed: true }) { continue; }
                if (!thisItem.IsVisible(visControlArea, zoom, offsetX, offsetY)) { continue; }

                if (clipTop > 0 && thisItem.ControlPosition(zoom, offsetX, offsetY).Bottom <= clipTop) { continue; }

                var itemState = controlState;

                if (controlState.HasFlag(States.Standard_Disabled)) { itemState = States.Standard_Disabled; }

                thisItem.Draw(gr, visControlArea, offsetX, offsetY, controlDesign, itemDesign, itemState, true, string.Empty, false, Design.Undefined, zoom);

                if (thisItem is RowTableElement drawnRow) {
                    _drawnRowViewItems.Add(drawnRow);

                    // LastUsed-Stempel: Angezeigte Zeilen halten ihren Chunk im Refresh-Fenster.
                    if (drawnRow.Row is { IsDisposed: false } drawnRowItem) {
                        drawnRow.Row.Table?.TouchChunk(drawnRowItem.ChunkValue);
                    }
                }
            }
        } catch { }
    }

    /// <summary>
    /// Schließt das aktive Edit und committet den Wert über _editCommit. Ohne aktives Edit nur EndEdit.
    /// </summary>
    private void Edit_Close() {
        if (IsDisposed || ActiveControlStrategy is null) { return; }

        if (Table is not { IsDisposed: false } || _editCommit is not { } commit) {
            EndEdit();
            return;
        }

        // Das Verstecken in EndEdit löst synchron LostFocus aus und damit rekursiv Edit_Close.
        // Deshalb die Commit-Referenz vorher abziehen, damit genau einmal committet wird.
        _editCommit = null;

        // EndEdit versteckt das Edit → ForceWriteBackValue → ValueChanged → _editValue.
        EndEdit();
        commit(_editValue);
        Focus();
    }

    private void Edit_EnterKey(object? sender, System.EventArgs e) {
        if (sender is ControlStrategy { MultiLine: true }) { return; }
        CloseAllComponents();
    }

    private void Edit_EscKey(object? sender, System.EventArgs e) {
        // Commit-Referenz vor EndEdit verwerfen, damit kein Commit ausgelöst wird.
        _editCommit = null;
        EndEdit();
        CloseAllComponents();
    }

    private void Edit_LostFocus(object? sender, System.EventArgs e) {
        // Während BeginEdit ignorieren (Abbau/Fokus-Übergabe).
        if (_isBeginningEdit) { return; }

        var active = ActiveControlStrategy;

        // Veraltete Meldungen ignorieren: nur das aktuell sichtbare Edit reagiert auf Fokusverlust.
        if (active is not null && sender is not null && !ReferenceEquals(sender, active)) { return; }

        if (active?.Control is { } activeControl) {
            if (FloatingForm.IsShowing(activeControl)) { return; }

            // Fokus an ein Kind-Control übergeben (z. B. Inline-Edit einer eingebetteten Tabelle).
            if (activeControl.ContainsFocus) { return; }

            // Noch sichtbares Control: Fokusverlust durch Tabellenklick → nächsten MouseDown konsumieren.
            if (activeControl.Visible) {
                _consumeNextMouseDown = true;
            }
        }

        CloseAllComponents();
    }

    private void Edit_TabKey(object? sender, System.EventArgs e) => CloseAllComponents();

    private void Edit_ValueChanged(object? sender, TextEventArgs e) => _editValue = e.Text;

    /// <summary>
    /// Beendet das aktive Edit ohne Commit.
    /// </summary>
    private void EndEdit() {
        HideAllEditControls();
        _editCommit = null;
    }

    private bool EnsureVisible(TableElement? rowdata) {
        if (rowdata is not RowTableElement rli) { return false; }

        var p = rli.ControlPosition(Zoom, OffsetX, OffsetY);
        EnsureVisibleY(p.Bottom);
        EnsureVisibleY(p.Top);
        return true;
    }

    private bool EnsureVisible(ColumnViewItem? viewItem) {
        if (IsDisposed) { return false; }
        if (viewItem?.Column is not { IsDisposed: false }) { return false; }
        if (viewItem.Permanent) { return true; }
        //var dispR = DisplayRectangleWithoutSlider();

        //if (CurrentArrangement is not { IsDisposed: false } cax) { return false; }

        //var realhead = viewItem.RealHead(Zoom, OffsetX); // Filterleiste kann ignoriert werden, da nur ControlX-Koordinaten berechnet werden.

        //if (viewItem.Permanent) {
        //    return realhead.Right <= dispR.Width;
        //}

        //if (realhead.Left < ControlToCanvasX(cax.WiederHolungsSpaltenWidth, Zoom)) {
        //    OffsetX = OffsetX + realhead.ControlX - ControlToCanvasX(cax.WiederHolungsSpaltenWidth, Zoom);
        //} else if (realhead.Right > dispR.Width) {
        //    OffsetX = OffsetX + realhead.Right - dispR.Width;
        //}

        EnsureVisibleX(viewItem.ControlColumnRight(OffsetX));
        EnsureVisibleX(viewItem.ControlColumnLeft(OffsetX));

        return true;
    }

    private void Filter_FilterChanged(object? sender, System.EventArgs e) => DoFilterCombined();

    private void FilterAny_RowsChanged(object? sender, System.EventArgs e) {
        if (IsDisposed || Table is not { IsDisposed: false }) { return; }
        if (CurrentArrangement is { IsDisposed: false } ca) {
            foreach (var thisColumn in ca) {
                thisColumn.TmpIfFilterRemoved = null;
            }
        }

        Invalidate_AllViewItems(false);
    }

    private void FilterCombined_FilterChanged(object? sender, System.EventArgs e) => OnFilterCombinedChanged();

    private void FilterFix_FilterChanged(object? sender, System.EventArgs e) => DoFilterCombined();

    /// <summary>
    /// Erstes sichtbares RowListItem ab startIndex mit der Schrittweite step.
    /// </summary>
    private RowTableElement? FindVisibleRowListItem(int startIndex, int step) {
        // Snapshot wie ItemAtPosition: Das Feld kann mitten im Durchlauf ersetzt werden.
        List<TableElement> items = _sortedViewItems;
        for (var i = startIndex; i >= 0 && i < items.Count; i += step) {
            if (items[i] is RowTableElement rli && rli.Visible) { return rli; }
        }
        return null;
    }

    private void FinishDrag() {
        var item = _dragItem;
        var insertIndex = _dragInsertIndex;

        _isDragging = false;
        _dragItem = null;
        _dragInsertIndex = -1;

        if (insertIndex >= 0 && item is ColumnViewItem cvi && cvi.IsOk()) {
            DoColumnSortReorder(cvi, insertIndex);
        }

        Invalidate();
    }

    /// <summary>
    /// Holt eine gecachte Strategie oder erzeugt sie. Verdrahtet die Event-Handler beim erstmaligen Anlegen.
    /// Der Parameter gehört zum Cache-Schlüssel, damit Instanzen keine Werte
    /// einer anderen Konfiguration übernehmen.
    /// </summary>
    private ControlStrategy GetOrCreateControlStrategy(string editStrategyKey, JsonObject strategyParameter) {
        var cacheKey = strategyParameter.Count > 0 ? editStrategyKey + "|" + strategyParameter.ToJsonString() : editStrategyKey;
        var strategy = _controlStrategyCache.GetOrAdd(cacheKey, _ => CreateControlStrategy(editStrategyKey));

        // Parameter vor dem Erzeugen setzen — Border bestimmt, welches Control erzeugt und verwaltet wird.
        strategy.ControlStrategyParameter = strategyParameter;

        if (strategy.Control is null) {
            strategy.CreateControl();
            if (strategy.Control is Control c) {
                c.Visible = false;
                Controls.Add(c);
            }

            strategy.EnterKey += Edit_EnterKey;
            strategy.EscKey += Edit_EscKey;
            strategy.TabKey += Edit_TabKey;
            strategy.LostFocus += Edit_LostFocus;
            strategy.ValueChanged += Edit_ValueChanged;
        }

        return strategy;
    }

    /// <summary>
    /// Liefert das RowListItem für eine Row. Bei gesetztem chapter die exakte Kombination, sonst das erste gefundene.
    /// </summary>
    private RowTableElement? GetRow(RowItem? row, string? chapter) {
        if (row is not { IsDisposed: false }) { return null; }

        _ = AllViewItems;

        if (chapter is null) {
            return _rowLookup.TryGetValue(row, out var firstRli) ? firstRli : null;
        }

        var id = RowTableElement.Identifier(row, chapter);
        return _allViewItems.TryGetValue(id, out var rb) && rb is RowTableElement rli && !rli.IsDisposed ? rli : null;
    }

    /// <summary>
    /// Macht alle Inline-Edit-Controls unsichtbar. Läuft über strategy.Visible,
    /// sodass jede Strategie ihren Wert über ValueChanged zurückschreibt.
    /// </summary>
    private void HideAllEditControls() {
        if (_controlStrategyCache.IsDisposed) { return; }

        foreach (var strategy in _controlStrategyCache.Values) {
            if (strategy.Visible) { strategy.Visible = false; }
        }
    }

    /// <summary>
    /// true, wenn der Block unter dem Header eingeklappt ist.
    /// </summary>
    private bool IsChapterCollapsed(RowCaptionTableElement rcli) {
        if (CurrentArrangement is { ChaptersUnique: false }) {
            var blockRows = GetChapterBlockRows(rcli);
            return blockRows is { Count: > 0 } && blockRows[0] is { IsDisposed: false } firstRow
                && _collapsedBlockFirstRowKeys.Contains(firstRow.KeyName);
        }
        return !rcli.IsExpanded;
    }

    private (int Start, int End) ItemRange(List<TableElement> items, bool ignoreYOffset, int top, int bottom) {
        if (_fixedItemCount < 0 || _fixedItemCount > items.Count) { return (0, items.Count); }
        if (ignoreYOffset) { return (0, _fixedItemCount); }
        return VisibleRange(items, _fixedItemCount, top, bottom, static item => item.CanvasPosition);
    }

    private TableElement? ItemAtPosition(int controlY, bool ignoreYOffset) {
        // Snapshot: Das Feld wird beim Neuaufbau als neue Liste eingesetzt und kann
        // zwischen den Zugriffen kleiner werden — der Index muss gegen eine feste Instanz laufen.
        List<TableElement> items = _sortedViewItems;
        var (start, end) = ItemRange(items, ignoreYOffset, controlY, controlY + 1);
        for (var i = end - 1; i >= start; i--) {
            var thisItem = items[i];
            if (thisItem is { Visible: true } && thisItem.IgnoreYOffset == ignoreYOffset &&
                thisItem.ControlPosition(Zoom, OffsetX, OffsetY).Contains(1, controlY)) {
                return thisItem;
            }
        }
        return null;
    }

    private void OnAutoFilterClicked(FilterEventArgs e) => AutoFilterClicked?.Invoke(this, e);

    private void OnFilterCombinedChanged() =>
                                            // Bestehenden Code belassen
                                            FilterCombinedChanged?.Invoke(this, System.EventArgs.Empty);

    private void OnPinnedChanged() {
        // Pin-Spalte erscheint/verschwindet abhängig davon, ob Zeilen angepinnt
        // sind — ReconcileVirtualColumns erledigt das beim nächsten Zugriff auf
        // CurrentArrangement auf der laufenden Instanz. Diese darf nicht verworfen
        // werden, sonst gehen Laufzeitspalten-Zustände (z. B. eingeklappte Spalten) verloren.
        Invalidate_AllViewItems(false);
        PinnedChanged?.Invoke(this, System.EventArgs.Empty);
    }

    //DoFilterAndPinButtons(); // Die Flexs reagiren nur auf FilterOutput der Table
    private void OnSelectedCellChanged(CellExtEventArgs e) => SelectedCellChanged?.Invoke(this, e);

    private void OnSelectedRowChanged(RowNullableEventArgs e) => SelectedRowChanged?.Invoke(this, e);

    private void OnTableChanged() => TableChanged?.Invoke(this, System.EventArgs.Empty);

    private void OnViewChanged() {
        InvalidateCurrentArrangement();
        Filter.Invalidate_FilteredRows(); // Split-Spalten-Filter
        FilterCombined.Invalidate_FilteredRows();
        Invalidate_MaxBounds();
        ViewChanged?.Invoke(this, System.EventArgs.Empty);
    }

    private void OnVisibleRowsChanged() => VisibleRowsChanged?.Invoke(this, System.EventArgs.Empty);

    /// <summary>
    /// Ermittelt den Spalten-Drag-Kandidaten für die aktuelle Mausposition. Der eigentliche
    /// Drag startet in OnMouseMove, sobald die Bewegungsschwelle überschritten ist.
    /// </summary>
    private void PrepareDragItem(ColumnViewCollection ca, CanvasMouseEventArgs e, ColumnViewItem? mouseOverColumn, TableElement? mouseOverRow) {
        _dragItem = null;

        if (e.Button != MouseButtons.Left || IsAnsicht0(ca)) { return; }
        if (Table is not { IsDisposed: false } tb) { return; }
        if (mouseOverColumn is not { IsDisposed: false } dragCvi || !dragCvi.IsOk()) { return; }

        if (ColumnMoveAllowed
            && mouseOverRow is TableElement { IgnoreYOffset: true } and not NewRowTableElement
            && tb.IsAdministrator()) {
            _dragItem = dragCvi;
        }

        if (_dragItem is not null) {
            _dragMouseDown = new Point(e.ControlX, e.ControlY);
        }
    }

    private void RemoveRowItems() {
        try {
            foreach (var (key, item) in _allViewItems) {
                if (item.IsDisposed || item is RowTableElement rli && (rli.Row.IsDisposed || _changedRows.Contains(rli.Row))) {
                    _allViewItems.Remove(key);
                }
            }
        } catch (InvalidOperationException) {
            _allViewItems.Clear(); // Bei gleichzeitigen Änderungen vollständig neu aufbauen.
        }
        _changedRows.Clear();
    }

    /// <summary>
    /// Repariert nach dem Zeichnen die LinkedCells der gezeichneten (bildschirmsichtbaren) Zeilen,
    /// wenn ihre letzte Änderung die Frist überschritten hat. Die Reihenfolge wird gemischt und
    /// nur das Zeitbudget abgearbeitet; der Rest kommt beim nächsten Aufbau dran.
    /// </summary>
    private void RepairVisibleRowsAfterDraw() {
        // Kopie: Die Reparatur kann Zelländerungen mit synchronem Rebuild auslösen, die _drawnRowViewItems während der Enumeration ändern.
        List<RowTableElement> toRepair = [.. _drawnRowViewItems];
        toRepair.Shuffle();
        var start = DateTime.UtcNow;

        foreach (var rowElement in toRepair) {
            if (rowElement is not { IsDisposed: false, Visible: true }) { continue; }
            CellCollection.RepairLinkedCellIfDue(rowElement.Row, true);
            if (DateTime.UtcNow.Subtract(start) > CellCollection.LinkedCellRepairTimeBudget) { return; }
        }
    }

    private void Row_ItemAdded(object? sender, RowItem e) {
        // Bulk-Batching: Invalidate_CurrentArrangement nur beim ersten Event pro Paint-Zyklus, Rest setzt _mustDoAllViewItems.
        if (_pendingRowAddedRebuild) {
            _mustDoAllViewItems = true;
            return;
        }
        _pendingRowAddedRebuild = true;
        InvalidateCurrentArrangement();
    }

    private void Row_ItemRemoved(object? sender, RowItem e) {
        // Die Zeile ist zum Event-Zeitpunkt bereits disposed — eine Abfrage über
        // GetRow scheitert immer. _rowLookup führt noch auf ihr Anzeige-Element
        // und verrät, ob sie überhaupt sichtbar war.
        if (_mustDoAllViewItems) { return; }
        if (_rowLookup.ContainsKey(e)) {
            Invalidate_AllViewItems(false);
        }
    }

    // im Gegensatz zu Filter.RowsChanged - da sind nur die vorhandenen Zeilen geändert worden
    private void Row_ItemRemoving(object? sender, RowItem e) {
        if (IsDisposed) { return; }
        if (e == CursorPosRow?.Row) { CursorPos_Reset(); }
        if (PinnedRows.Remove(e)) {
            // Pin-Spalte ist von PinnedRows.Count abhängig. Ohne
            // OnPinnedChanged bleibt die virtuelle Pin-Spalte sichtbar,
            // bis ein anderes Invalidate_CurrentArrangement erfolgt.
            OnPinnedChanged();
        }
        // Veraltete Block-Zustände der entfernten Zeile verwerfen, damit
        // keine "Geister-Zustände" bei wiederholten Kapiteln übrig bleiben.
        _collapsedBlockFirstRowKeys.Remove(e.KeyName);
    }

    /// <summary>
    /// Zeilen-Element an der Control-Y-Position. IgnoreYOffset-Elemente (Spaltenkopf etc.) werden bevorzugt.
    /// </summary>
    private TableElement? RowItemAtPosition(int controlY) {
        if (_sortedViewItems is not { Count: > 0 }) {
            _ = AllViewItems; // _sortedViewItems sicherstellen, falls invalidated wurde
            if (_sortedViewItems is not { Count: > 0 }) { return null; }
        }

        // 1. IgnoreYOffset-Elemente (Kopf/Filterleiste) - liegen visuell oben.
        // 2. Normale Zeilen (ohne IgnoreYOffset) - darunter.
        // Reihenfolge ist wichtig, da die IgnoreYOffset-Elemente beim Zeichnen
        // über den normalen Zeilen liegen und Klicks deshalb abfangen müssen.
        return ItemAtPosition(controlY, true) ?? ItemAtPosition(controlY, false);
    }

    /// <summary>
    /// Setzt den Auf-/Zuklapp-Zustand eines Kapitel-Headers. Bei wiederholten Kapiteln pro Block über _collapsedBlockFirstRowKeys; sonst am Original-Caption.
    /// </summary>
    private void SetChapterExpanded(RowCaptionTableElement rcli, bool expanded) {
        if (CurrentArrangement is { ChaptersUnique: false }) {
            var blockRows = GetChapterBlockRows(rcli);
            if (blockRows is { Count: > 0 } && blockRows[0] is { IsDisposed: false } firstRow) {
                if (expanded) {
                    _collapsedBlockFirstRowKeys.Remove(firstRow.KeyName);
                } else {
                    _collapsedBlockFirstRowKeys.Add(firstRow.KeyName);
                }
            }
            return;
        }

        rcli.IsExpanded = expanded;
        if (_allViewItems.TryGetValue(RowCaptionTableElement.Identifier(rcli.ChapterText), out var cached)
            && cached is RowCaptionTableElement cachedRcli
            && cachedRcli != rcli) {
            cachedRcli.IsExpanded = expanded;
        }
    }

    private RowSortDefinition? SortUsed() {
        // Temporäre Sortierung (Spalten-Sortierung, Ähnliche Zeilen) hat Vorrang.
        if (_sortDefinitionTemporary is not null) { return _sortDefinitionTemporary; }
        return Table?.SortDefinition;
    }

    private void Table_InvalidateView(object? sender, System.EventArgs e) {
        if (IsDisposed) { return; }

        if (InvokeRequired) {
            BeginInvoke(new Action(() => Table_InvalidateView(sender, e)));
            return;
        }

        // Nachgeladene Daten (z. B. ein Chunk) können breitere Zellinhalte bringen:
        // Gemessene Spaltenbreiten verwerfen, damit beim nächsten Zeichnen neu berechnet wird.
        if (CurrentArrangement is { IsDisposed: false } ca) {
            foreach (var item in ca) { item.Invalidate_CanvasContentWidth(); }
        }

        Invalidate();
    }

    private string UserEdit_NewRowAllowed() {
        if (IsDisposed || Table is not { IsDisposed: false } tb) { return "Tabelle verworfen"; }

        if (tb.Column.First is not { IsDisposed: false } fc) { return "Erste Spalte nicht definiert"; }

        if (CurrentArrangement?[fc] is not { IsDisposed: false }) { return "Erste Spalte nicht sichtbar"; }

        if (!tb.PermissionCheck(tb.PermissionGroupsNewRow, null, true)) {
            return "Sie haben nicht die nötigen Rechte, um neue Zeilen anzulegen.";
        }

        string? chunkValue = null;

        if (fc != tb.Column.ChunkValueColumn) {
            chunkValue = FilterCombined.ChunkVal;
        }

        return tb.IsNowNewRowPossible(chunkValue, true);
    }

    #endregion
}
