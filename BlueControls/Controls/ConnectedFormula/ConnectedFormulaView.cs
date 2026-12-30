// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.BlueTableDialogs;
using BlueControls.Controls.ConnectedFormula;
using BlueControls.Designer_Support;
using BlueControls.PadItems.FunktionsItems_Formular.Abstract;
using BlueScript.ScriptVariables;

namespace BlueControls.Controls;

[Designer(typeof(BasicDesigner))]
public partial class ConnectedFormulaView : GenericControlReciverSender, IHasFieldVariable {
    #region Fields

    [ThreadStatic]
    private static int _createControlDepth;

    private System.Timers.Timer? _updater;
    private Dictionary<string, System.Windows.Forms.Control?>? _controlsByName;
    private int _viewVersion;
    private bool _generated;
    private bool _generating;
    private RowItem? _lastRow;
    private (string File, string Assets)? _headPageSource;
    private (string Chunk, string Reason, long CheckedAt)? _displayLock;

    #endregion

    #region Constructors

    public ConnectedFormulaView() : this(string.Empty, null) { }

    public ConnectedFormulaView(string mode, CollectionPadItem? page) : base(true, false, false) {
        InitializeComponent();
        IsSelectable = false;

        base.Mode = mode;
        Page = page;
    }

    #endregion

    #region Properties

    [DefaultValue(false)]
    public bool Detachable { get; init; }

    public string FieldName => "Field_EntryRow";

    internal string? PageNameHash { get => field ?? Page?.UniqueId.GetMD5Hash(); private set; }

    [DefaultValue("")]
    public string FilenameForEditor {
        get;
        set {
            field = value;
            btnEdit.Visible = IsAdministrator() && !string.IsNullOrEmpty(field);
            btnEdit.BringToFront();
        }
    } = string.Empty;

    [DefaultValue(GroupBoxStyle.Normal)]
    public GroupBoxStyle GroupBoxStyle {
        get;
        set {
            if (field == value) { return; }
            field = value;
            InvalidateView();
        }
    } = GroupBoxStyle.Normal;

    public override string Mode {
        get => base.Mode;
        set {
            if (base.Mode == value) { return; }
            base.Mode = value;
            InvalidateView();
        }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public CollectionPadItem? Page {
        get;
        set {
            if (value == field) { return; }

            var oldFormula = field?.GetConnectedFormula();

            // Änderungen der bisherigen Seite abmelden.
            field?.FragmentChanged -= _page_FragmentChanged;
            field = value;
            _headPageSource = null;
            PageNameHash = null;

            var newFormula = field?.GetConnectedFormula();
            FilenameForEditor = newFormula?.Filename ?? string.Empty;

            // Neue Seite und ihre Eingangstabelle beobachten.
            field?.FragmentChanged += _page_FragmentChanged;
            PageTable = field?.GetRowEntryItem()?.TableOutput;

            if (!ReferenceEquals(oldFormula, newFormula)) {
                oldFormula?.Invalidated -= Page_FormulaInvalidated;
                newFormula?.Invalidated += Page_FormulaInvalidated;
            }

            InvalidateView();
            Invalidate_FilterOutput();
        }
    }

    private Table? PageTable {
        get;
        set {
            if (value == field) { return; }
            field?.Disposed -= _table_Disposed;
            field = value;
            field?.Disposed += _table_Disposed;
        }
    }

    // Die Eingangszeile des Formulars.
    public RowItem? ShowingRow {
        // Used: Only BZL
        get {
            HandleChangesNow();
            return _lastRow is not null && RowSingleOrNull() is { } row && row == _lastRow ? row : null;
        }
    }

    #endregion

    #region Methods

    public void GenerateView() {
        if (IsDisposed || Disposing || _generated || _generating || !Visible) { return; }
        var page = Page;
        var version = _viewVersion;
        if (page is { IsDisposed: false }) {
            if (Width < 30 || Height < 10) {
                _generated = true;
                return;
            }

            // Eine eigenständige Seite darf auch ohne Formular aufgebaut werden.
            if (page.GetConnectedFormula() is { } pageFormula && pageFormula.IsEditing()) { return; }
        }

        _generating = true;
        var redrawHandle = IntPtr.Zero;

        void SuspendDrawing() {
            if (redrawHandle != IntPtr.Zero || !IsHandleCreated || !Visible) { return; }
            redrawHandle = Handle;
            var suspend = System.Windows.Forms.Message.Create(redrawHandle, (int)Enums.WndProc.WM_SETREDRAW, IntPtr.Zero, IntPtr.Zero);
            DefWndProc(ref suspend);
        }

        SuspendLayout();

        try {

            #region Zuerst alle Controls als unused markieren

            var unused = new HashSet<System.Windows.Forms.Control>(Controls.Count);
            _controlsByName = new(Controls.Count, StringComparer.Ordinal);
            foreach (System.Windows.Forms.Control c in Controls) {
                if (c == btnScript || c == btnDetach || c == btnEdit) { continue; }
                unused.Add(c);
                if (!c.IsDisposed && c.Name is { Length: > 0 } name) { _controlsByName.TryAdd(name, c); }
            }

            if (page is not { IsDisposed: false }) {
                foreach (var c in unused) { c.Dispose(); }
                _generated = true;
                return;
            }

            #endregion

            // Neue Felder brauchen den aktuellen Ausgangsfilter vor dem ersten Einblenden.
            HandleChangesNow();
            if (version != _viewVersion || page != Page || page.IsDisposed || IsDisposed || Disposing) { return; }

            var x1 = 0;
            var x2 = 0;
            var y1 = 0;
            var y2 = 0;

            if (GroupBoxStyle != GroupBoxStyle.Nothing) {
                x1 = Skin.Padding;
                x2 = Skin.Padding;
                y1 = Skin.Padding * 3;
                y2 = Skin.Padding;
            }

            PageNameHash = page.UniqueId.GetMD5Hash();
            var l = CollectionPadItem.ResizeControls(page, Width - x1 - x2, Height - y1 - y2, Mode);

            var posLookup = new Dictionary<IAutosizable, RectangleF>(l.Count);
            foreach (var (item, pos) in l) { posLookup[item] = pos; }

            if (l.Count > 0 && _controlsByName.Count == 0) { SuspendDrawing(); }

            var autoc = new List<FlexiControlForCell>();
            List<IItemToControl>? hidden = null;
            List<FlexiControlForCell>? show = null;

            // Nur sichtbare Elemente dürfen beim Erzeugen ihrer Controls Tabellen nachladen.
            foreach (var thisit in page) {
                if (page != Page || page.IsDisposed) { return; }
                if (thisit is not IItemToControl thisitco) { continue; }
                var newpos = RectangleF.Empty;
                var positioned = thisit is IAutosizable autoItem && posLookup.TryGetValue(autoItem, out newpos);
                if (!positioned && thisit is ReciverPadItem rp && !rp.IsVisibleForMe(Mode, true)) {
                    (hidden ??= []).Add(thisitco);
                    continue;
                }

                if (SearchOrGenerate(thisitco, Mode, true) is { } con) {
                    unused.Remove(con);

                    if (con is GenericControlReciver receiver) { receiver.Mode = Mode; }
                    if (con is FormulaTimer timer) { timer.Mode = Mode; }
                    if (positioned) {
                        var bounds = new Rectangle((int)newpos.Left + x1, (int)newpos.Top + y1, (int)newpos.Width, (int)newpos.Height);
                        if (con.Bounds != bounds) {
                            if (con.IsHandleCreated) { SuspendDrawing(); }
                            con.Bounds = bounds;
                        }
                    }

                    if (!con.Visible) {
                        if (con is FlexiControlForCell field) {
                            (show ??= []).Add(field);
                        } else {
                            con.Visible = true;
                        }
                    }

                    if (thisit is TabFormulaPadItem tabItem) {
                        tabItem.CreateTabs((TabControl)con, this, Mode);
                    }

                    if (con is FlexiControlForCell fo &&
                        thisit is EditFieldPadItem {
                            AutoX: true, CaptionPosition: CaptionPosition.Links_neben_dem_Feld or
                            CaptionPosition.Links_neben_dem_Feld_unsichtbar
                        }) { autoc.Add(fo); }
                }
            }

            // Unsichtbare Elemente nur ausblenden. Als Eingänge können sie beim Aufbau entstanden sein.
            if (hidden is not null) {
                foreach (var thisitco in hidden) {
                    if (page != Page || page.IsDisposed) { return; }
                    if (SearchOrGenerate(thisitco, Mode, false) is { } con) {
                        unused.Remove(con);
                        if (con.Visible) { con.Visible = false; }
                    }
                }
            }

            DoAutoX(autoc);
            // Überlappungen vermeiden und die Felder erst an der endgültigen Position einblenden.
            if (show is not null) {
                SuspendDrawing();
                BeginUpdate();
                try {
                    foreach (var field in show) {
                        if (version != _viewVersion || IsDisposed || Disposing) { return; }
                        if (!field.IsDisposed && field.Parent == this) { field.Visible = true; }
                    }
                } finally {
                    EndUpdate();
                }
            }

            if (page != Page || page.IsDisposed || version != _viewVersion) { return; }

            _generated = true;

            foreach (var thisc in unused) {
                Controls.Remove(thisc);
                thisc.Dispose();
            }
        } catch (Exception ex) {
            // Fehler dürfen keine neue Zeichenschleife über die Statusleiste auslösen.
            Develop.DebugPrint("Fehler beim Erzeugen der Formular-Ansicht", ex);
        } finally {
            _controlsByName = null;
            PageNameHash = null;
            _generating = false;
            if (redrawHandle != IntPtr.Zero && !IsDisposed && !Disposing && IsHandleCreated && Handle == redrawHandle) {
                var resume = System.Windows.Forms.Message.Create(redrawHandle, (int)Enums.WndProc.WM_SETREDRAW, new IntPtr(1), IntPtr.Zero);
                DefWndProc(ref resume);
                if (!Visible) { UpdateStyles(); }
                Invalidate(true);
            }
            ResumeLayout(true);
        }
    }

    public ScriptVariable? GetFieldVariable() => new RowScriptVariable(FieldName, ShowingRow, true, "Die Eingangszeile des Formulares");

    public void GetHeadPageFrom(Table? table) {
        if (table is not { IsDisposed: false, StandardFormulaFile.Length: > 0 }) {
            Page = null;
            return;
        }

        var source = (table.StandardFormulaFile, table.AssetFolderWhole());
        if (table == TableInput && _headPageSource == source && Page is { IsDisposed: false } &&
            Page.GetConnectedFormula() is { IsDisposed: false } current && current.Filename == FilenameForEditor &&
            current.Pages.GetByCaption("Head") == Page) { return; }

        Page = table.FormulaFileName() is { Length: > 0 } filename &&
               ConnectedFormula.ConnectedFormula.Get(filename) is { IsDisposed: false } formula
            ? formula.Pages.GetByCaption("Head")
            : null;
        if (Page is not null) { _headPageSource = source; }
    }

    public override void Invalidate_FilterInput() {
        if (Parents.Count == 0 && _generated && !IsUpdating && Visible && !InvokeRequired) {
            RowsInputChangedHandled = false;
        } else {
            base.Invalidate_FilterInput();
            if (Parents.Count == 0) { return; }
        }
        HandleChangesNow();
    }

    public void InvalidateView() {
        if (IsDisposed) { return; }
        _viewVersion++;
        _generated = false;
        Invalidate_RowsInput();
        Invalidate(); // Neuaufbau beim nächsten Zeichnen.
    }

    public System.Windows.Forms.Control? SearchOrGenerate(IItemToControl? thisit, string mode, bool createIfMissing) {
        if (thisit is null || Page is not { IsDisposed: false } page) { return null; }

        try {
            var version = thisit.Version;
            var name = thisit.DefaultItemToControlName(PageNameHash);
            if (_controlsByName is { } controls) {
                if (controls.TryGetValue(name, out var cx)) {
                    // Ein noch nicht fertig erzeugtes Element darf sich nicht selbst anfordern.
                    if (cx is null) { return null; }
                    if (!cx.IsDisposed && cx.Parent == this && (cx is not GenericControlReciver receiver || receiver.GeneratedFrom == thisit)) { return cx; }
                }
            } else {
                foreach (System.Windows.Forms.Control cx in Controls) {
                    if (cx.Name == name && !cx.IsDisposed &&
                        (cx is not GenericControlReciver receiver || receiver.GeneratedFrom == thisit)) { return cx; }
                }
            }

            // Unsichtbare Elemente dürfen beim Suchen keine Tabellen nachladen.
            if (!createIfMissing) { return null; }

            if (_createControlDepth > 10) { return null; }

            _controlsByName?[name] = null;
            _createControlDepth++;
            System.Windows.Forms.Control? c;
            try {
                c = thisit.CreateControl(this, mode);
            } finally {
                _createControlDepth--;
                _controlsByName?.Remove(name);
            }

            // Die Seite kann während der Erzeugung gewechselt haben.
            if (page != Page || page.IsDisposed || IsDisposed || thisit.Version != version) {
                c?.Dispose();
                return null;
            }

            if (c is not { Name: { } s } || s != name) {
                c?.Dispose();
                Develop.DebugPrint("Name muss intern mit Internal-Version beschrieben werden!");
                return null;
            }

            if (c is GenericControlReciver gci && gci.GeneratedFrom != thisit) {
                c.Dispose();
                Develop.DebugPrint("Item muss gesetzt werden!");
                return null;
            }

            // Ohne Fensterhandle würde das Wiedereinblenden vorzeitig native Fenster erzeugen.
            if (_generating && IsHandleCreated && c is FlexiControlForCell) { c.Visible = false; }
            Controls.Add(c);
            if (_controlsByName is { } lookup) { lookup[s] = c; }
            return c;
        } catch {
            // Beim Beenden- Fehler beim Fenster-Handle erstellen
            return null;
        }
    }

    protected override bool CanUseRow(RowItem row) {
        var entry = Page?.GetRowEntryItem();
        PageTable = entry?.TableOutput;
        return PageTable is { IsDisposed: false } expected ? row.Table == expected : entry is not { HasTableOutputReference: true };
    }

    /// <summary>
    /// Teilt die Ordnerabfrage kurz zwischen den Anzeigefeldern derselben Zeile.
    /// </summary>
    internal string ChunkErrorForDisplay(Table table, RowItem row, string chunk) {
        if (row != _lastRow) { return table.IsValueEditable(chunk); }
        if (_displayLock is { } cached && cached.Chunk == chunk && Environment.TickCount64 - cached.CheckedAt < 200) {
            return table.IsGenericEditable(false) is { Length: > 0 } error ? error : cached.Reason;
        }

        var reason = table.IsValueEditable(chunk);
        if (row == _lastRow) { _displayLock = (chunk, reason, Environment.TickCount64); }
        return reason;
    }

    public void SetValueFromVariable(ScriptVariable v) { }

    internal ConnectedFormula.ConnectedFormula? GetConnectedFormula() => Page?.GetConnectedFormula();

    /// <summary>
    /// Verwendete Ressourcen bereinigen.
    /// </summary>
    /// <param name="disposing">True, wenn verwaltete Ressourcen gelöscht werden sollen; andernfalls False.</param>
    protected override void Dispose(bool disposing) {
        if (disposing) {
            Page = null;
            components?.Dispose();
            _updater?.Dispose();
        }
        base.Dispose(disposing);
    }

    protected override void DrawControl(Graphics gr, States state) {
        if (IsDisposed) { return; }

        var s = States.Standard;

        if (!Enabled) { s = States.Standard_Disabled; }
        GroupBox.DrawGroupBox(this, gr, s, GroupBoxStyle, Text);

        GenerateView();

        if (!_generated) {
            _updater ??= CreateTimer(2000, Updater_Tick);
            _updater.Start();
            return;
        }

        _updater?.Stop();
        base.DrawControl(gr, state);
    }

    protected override void HandleChangesNow() {
        if (IsDisposed || Disposing || FilterOutput.IsDisposed) { return; }
        if (RowsInputChangedHandled && FilterInputChangedHandled) { return; }

        SuspendLayout();
        BeginUpdate();

        try {
            DoInputFilter(FilterOutput.Table, false);
            base.HandleChangesNow();
            RowsInputChangedHandled = true;

            _lastRow = null;
            _displayLock = null;

            if (RowSingleOrNull() is { IsDisposed: false } r) {
                // Die Zeile erst nach erfolgreicher Übergabe an die Felder freigeben.
                if (CanUseRow(r)) {
                    var error = string.Empty;
                    if (!FilterOutput.IsForRow(r)) {
                        if (FilterInput is { } input && input.IsForRow(r)) {
                            error = FilterOutput.Update(input, "ConnectedFormulaView");
                        } else {
                            using var nfc = new FilterCollection(r, "ConnectedFormulaView");
                            error = FilterOutput.Update(nfc, nfc.Coment);
                        }
                    }
                    if (error.Length == 0 && !r.IsDisposed && FilterInputChangedHandled && RowsInputChangedHandled) { _lastRow = r; }
                }

                if (_lastRow is null) {
                    using var blocked = new FilterItem(FilterOutput.Table, FilterType.AlwaysFalse, string.Empty);
                    if (FilterOutput.Update(blocked, string.Empty) is { Length: > 0 }) { FilterOutput.Clear(); }
                }
            } else {
                FilterOutput.Clear();
            }

            btnScript.Visible = _lastRow?.Table is { IsDisposed: false } tb && !ParentHasSameTable(tb) && tb.IsAdministrator() &&
                                string.IsNullOrEmpty(tb.IsGenericEditable(false)) && !string.IsNullOrEmpty(tb.CheckScriptError());
            if (btnScript.Visible) { btnScript.BringToFront(); }

            btnDetach.Visible = _lastRow is not null && Detachable;
            if (btnDetach.Visible) { btnDetach.BringToFront(); }
        } finally {
            EndUpdate();
            ResumeLayout(true);
        }

        if (_generated && !IsUpdating && IsHandleCreated && Visible && !InvokeRequired) {
            FlexiControlForCell.UpdateVisibleFields(this);
        } else if (_lastRow is not null) {
            GenerateView();
        }
    }

    protected override void OnSizeChanged(System.EventArgs e) {
        if (IsDisposed) { return; }
        // Die nächste sichtbare Ansicht braucht die aktuellen Maße.
        _viewVersion++;
        _generated = false;
        base.OnSizeChanged(e);
    }

    protected override void OnVisibleChanged(System.EventArgs e) {
        if (IsDisposed || Disposing || !Visible || FilterOutput.IsDisposed) {
            base.OnVisibleChanged(e);
            return;
        }

        BeginUpdate();
        try {
            base.OnVisibleChanged(e);
            if (IsDisposed || Disposing || !Visible || FilterOutput.IsDisposed) { return; }
            if (!FilterInputChangedHandled || FilterInput?.RowSingleOrNull != _lastRow) {
                RowsInputChangedHandled = false;
                HandleChangesNow();
            }
            if (IsHandleCreated && Page is { IsDisposed: false } page && page.GetRowEntryItem() is null) { GenerateView(); }
        } finally {
            EndUpdate();
        }
    }

    protected override void TableInput_Loaded(object? sender, System.EventArgs e) => HandleTableStateChanged();

    protected override void TableInput_ScriptChanged(object? sender, System.EventArgs e) => HandleTableStateChanged();

    private static void DoAutoX(List<FlexiControlForCell> autoc) {
        if (autoc.Count == 0) { return; }

        var widths = new Dictionary<(int Left, int Width), int>();
        foreach (var thisIt in autoc) {
            var key = (thisIt.Left, thisIt.Width);
            var s1 = Caption.RequiredTextSize(thisIt.Caption, Design.Caption, false, -1);
            widths[key] = Math.Max(widths.GetValueOrDefault(key), s1.Width + 1);
        }

        foreach (var thisIt in autoc) {
            thisIt.ControlX = widths[(thisIt.Left, thisIt.Width)];
        }
    }

    private void _page_FragmentChanged(object? sender, FragmentChangedEventArgs e) => InvalidateView();

    private void _table_Disposed(object? sender, System.EventArgs e) {
        if (sender != PageTable) { return; }
        if (Page?.GetRowEntryItem()?.TableOutput_WhenLoaded is { } current && current != sender) {
            PageTable = current;
        } else {
            Page = null;
        }
    }

    private void btnAufklappen_Click(object sender, System.EventArgs e) {
        if (IsDisposed) { return; }

        ConnectedFormulaViewFloatingForm.ShowFor(this);
    }

    private void btnEdit_Click(object sender, System.EventArgs e) {
        if (!IsAdministrator()) {
            btnEdit.Visible = false;
            return;
        }

        if (ParentForm is not { } fr) { return; }
        var op = fr.Opacity;
        fr.Opacity = 0;

        var f = new ConnectedFormulaEditor(FilenameForEditor);
        f.ShowDialog();
        fr.Opacity = op;
        InvalidateView();
    }

    private void btnSkript_Click(object sender, System.EventArgs e) {
        if (IsAdministrator()) {
            if (IsDisposed || RowSingleOrNull()?.Table is not { IsDisposed: false } tb) { return; }

            if (TableViewForm.EditableErrorMessage(tb, null)) { return; }

            IUniqueWindowExtension.ShowOrCreate<TableScriptEditorForm>(tb);
        } else {
            MessageBox.Show("Die Skripte sind fehlerhaft.\r\nVerständigen sie einen Administrator", ImageCode.Kritisch, "Ok");
        }
        Invalidate_FilterInput();
    }

    private void HandleTableStateChanged() {
        if (Disposing || IsDisposed) { return; }

        if (InvokeRequired) {
            try {
                BeginInvoke(new Action(HandleTableStateChanged));
            } catch (InvalidOperationException) when (!IsHandleCreated || Disposing || IsDisposed) { }
            return;
        }

        Invalidate_RowsInput();
    }

    private bool ParentHasSameTable(Table table) {
        foreach (var parent in Parents) {
            if (!parent.IsDisposed && !parent.FilterOutput.IsDisposed && parent.FilterOutput.Table == table) { return true; }
        }
        return false;
    }

    private void Updater_Tick(object? sender, System.EventArgs e) {
        if (Ending || IsDisposed || Disposing || !IsHandleCreated || InvokeRequired || !Visible) { return; }

        // Einen aufgeschobenen Aufbau beim nächsten Zeichnen nachholen.
        if (!_generated) { Invalidate(); }
    }

    /// <summary>
    /// Baut die Ansicht nach dem Nachladen neu auf.
    /// </summary>
    private void Page_FormulaInvalidated(object? sender, System.EventArgs e) {
        if (Ending || IsDisposed || Disposing) { return; }
        if (!IsHandleCreated) { return; }
        try {
            BeginInvoke(new Action(InvalidateView));
        } catch (InvalidOperationException) when (!IsHandleCreated || Disposing || IsDisposed) { }
    }

    #endregion
}
