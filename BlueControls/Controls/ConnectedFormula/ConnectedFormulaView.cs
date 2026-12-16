// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.BlueTableDialogs;
using BlueControls.Controls.ConnectedFormula;
using BlueControls.Designer_Support;
using BlueControls.PadItems.FunktionsItems_Formular.Abstract;
using BlueScript.ScriptVariables;

namespace BlueControls.Controls;

[Designer(typeof(BasicDesigner))]
public partial class ConnectedFormulaView : GenericControlReciverSender, IHasFieldVariable // System.Windows.Forms.UserControl //
    {
    #region Fields

    [ThreadStatic]
    private static int _createControlDepth;

    private readonly System.Threading.Timer? _updater;
    private bool _generated;
    private bool _generating;
    private RowItem? _lastRow;

    #endregion

    #region Constructors

    public ConnectedFormulaView() : this(string.Empty, null) { }

    public ConnectedFormulaView(string mode, CollectionPadItem? page) : base(false, false, false) {
        InitializeComponent();
        IsSelectable = false;

        _updater = new System.Threading.Timer(_ => {
            if (IsHandleCreated) { BeginInvoke(new Action(Updater_Tick)); }
        }, null, System.Threading.Timeout.Infinite, System.Threading.Timeout.Infinite);

        base.Mode = mode;
        Page = page;
    }

    #endregion

    #region Properties

    [DefaultValue(false)]
    public bool Detachable { get; init; }

    public string FieldName => "Field_EntryRow";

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
            Invalidate();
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

            if (field is not null) {
                //_page.Loaded -= _cf_Loaded;
                field.FragmentChanged -= _page_FragmentChanged;

                if (field.GetRowEntryItem()?.TableOutput is { IsDisposed: false } tb) {
                    tb.Disposed -= _table_Disposed;
                }
            }
            field = value;

            FilenameForEditor = field?.GetConnectedFormula()?.Filename ?? string.Empty;

            if (field is not null) {
                //_page.Loaded += _cf_Loaded;
                field.FragmentChanged += _page_FragmentChanged;
                if (field.GetRowEntryItem()?.TableOutput is { IsDisposed: false } tb) {
                    tb.Disposed += _table_Disposed;
                }
            }

            var newFormula = field?.GetConnectedFormula();

            if (!ReferenceEquals(oldFormula, newFormula)) {
                oldFormula?.Invalidated -= Page_FormulaInvalidated;
                newFormula?.Invalidated += Page_FormulaInvalidated;
            }

            _updater?.Change(2000, 2000);

            InvalidateView();
            Invalidate_FilterOutput();
            Invalidate_RowsInput();
        }
    }

    //        _connectedFormula = value;
    public RowItem? ShowingRow {
        // Used: Only BZL
        get {
            HandleChangesNow();
            return RowSingleOrNull();
        }
    }

    #endregion

    #region Methods

    public void GenerateView() {
        if (IsDisposed) { return; }
        if (_generated) { return; }
        if (!Visible) { return; }

        if (Page is null || Width < 30 || Height < 10) {
            _generated = true;
            return;
        }

        // Nur ein tatsächlich in Bearbeitung befindliches Formular blockiert;
        // eine Seite ohne Formular-Anbindung (z. B. eigenständige Kopie) darf aufbauen.
        if (Page.GetConnectedFormula() is { } pageFormula && pageFormula.IsEditing()) { return; }

        if (_generating) { return; }
        _generating = true;

        SuspendLayout();

        try {

            #region Zuerst alle Controls als unused markieren

            var unused = new List<System.Windows.Forms.Control>();
            foreach (var thisco in Controls) {
                if (thisco is System.Windows.Forms.Control c) {
                    unused.Add(c);
                }
            }

            unused.Remove(btnScript);
            unused.Remove(btnDetach);
            unused.Remove(btnEdit);

            #endregion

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

            var l = CollectionPadItem.ResizeControls(Page, Width - x1 - x2, Height - y1 - y2, Mode);

            var posLookup = new Dictionary<IAutosizable, RectangleF>(l.Count);
            foreach (var (item, pos) in l) { posLookup[item] = pos; }

            var autoc = new List<FlexiControlForCell>();

            // Sichtbare Elemente zuerst: erst deren Controls erzeugen. CreateControl
            // lädt dabei die jeweils benötigte Tabelle — Elemente anderer Ansichten
            // dürfen hier keine Tabellen nachladen.
            foreach (var thisit in Page) {
                if (Page is null) { break; }
                if (thisit is not IItemToControl thisitco) { continue; }
                if (thisit is ReciverPadItem rp && !rp.IsVisibleForMe(Mode, true)) { continue; }

                if (SearchOrGenerate(thisitco, Mode, true) is { } con) {
                    unused.Remove(con);

                    con.Visible = true;

                    if (thisit is IAutosizable autoItem && posLookup.TryGetValue(autoItem, out var newpos)) {
                        con.Left = (int)newpos.Left + x1;
                        con.Top = (int)newpos.Top + y1;
                        con.Width = (int)newpos.Width;
                        con.Height = (int)newpos.Height;
                    }

                    if (thisit is RowEntryPadItem rep) {
                        DoDefaultSettings(null, rep, Mode);
                    }

                    if (thisit is TabFormulaPadItem tabItem) {
                        tabItem.CreateTabs((TabControl)con, this, Mode);
                    }

                    if (con.Visible && con is FlexiControlForCell fo &&
                        thisit is EditFieldPadItem {
                            AutoX: true, CaptionPosition: CaptionPosition.Links_neben_dem_Feld or
                            CaptionPosition.Links_neben_dem_Feld_unsichtbar
                        }) { autoc.Add(fo); }
                }
            }

            // Unsichtbare Elemente: vorhandene Controls weiterverwenden, aber keines
            // erzeugen — unsichtbare Elemente bleiben auch außen vor bei Filter-Übergaben.
            foreach (var thisit in Page) {
                if (Page is null) { break; }
                if (thisit is not IItemToControl thisitco) { continue; }
                if (thisit is not ReciverPadItem rp || rp.IsVisibleForMe(Mode, true)) { continue; }

                if (SearchOrGenerate(thisitco, Mode, false) is { } con) {
                    unused.Remove(con);
                    con.Visible = false;
                }
            }

            DoAutoX(autoc);

            _generated = true;

            foreach (var thisc in unused) {
                Controls.Remove(thisc);
                thisc?.Dispose();
            }

            Invalidate_RowsInput();
        } catch (Exception ex) {
            // Ein Abbruch darf nicht aus DrawControl/Updater_Tick in OnPaint
            // durchreichen — jede Meldung pro Paint koppelt über MessageDG in die
            // Statusleiste zurück (Text → OnTextChanged → Invalidate → Paint …).
            Develop.DebugPrint("Fehler beim Erzeugen der Formular-Ansicht", ex);
        } finally {
            _generating = false;
            ResumeLayout(true);
        }
    }

    public ScriptVariable? GetFieldVariable() {
        var fn = FieldName;

        if (!string.IsNullOrEmpty(fn)) {
            return new RowScriptVariable(fn, _lastRow, true, "Die Eingangszeile des Formulares");
        }

        return null;
    }

    public void GetHeadPageFrom(Table? table) {
        if (table is { IsDisposed: false }) {
            if (table.FormulaFileName() is { } filename) {
                var tmpFormula = ConnectedFormula.ConnectedFormula.Get(filename);
                if (tmpFormula is { IsDisposed: false }) {
                    Page = tmpFormula.Pages.GetByCaption("Head");
                }
                return;
            }
        }

        Page = null;
    }

    public override void Invalidate_FilterInput() {
        base.Invalidate_FilterInput();
        HandleChangesNow();
    }

    public void InvalidateView() {
        if (IsDisposed) { return; }
        _generated = false;
        Invalidate(); // Sonst wird es nie neu gezeichnet
    }

    public System.Windows.Forms.Control? SearchOrGenerate(IItemToControl? thisit, string mode, bool createIfMissing) {
        if (thisit is null) { return null; }
        if (Page is null) { return null; }

        var pageId = Page.UniqueId;

        try {
            foreach (var thisC in Controls) {
                if (thisC is System.Windows.Forms.Control { Name: { } sx } cx && sx == thisit.DefaultItemToControlName(pageId) && !cx.IsDisposed) { return cx; }
            }

            // Nur weiterverwenden, nicht erzeugen: CreateControl lädt die Tabelle
            // des Elements, was unsichtbaren Ansichten vorbehalten bleiben muss.
            if (!createIfMissing) { return null; }

            if (_createControlDepth > 10) { return null; }

            _createControlDepth++;
            System.Windows.Forms.Control? c;
            try {
                c = thisit.CreateControl(this, mode);
            } finally {
                _createControlDepth--;
            }

            // Page kann während CreateControl (z.B. durch _table_Disposed) null geworden sein
            if (Page is null) {
                c?.Dispose();
                return null;
            }

            if (c is not { Name: { } s } || s != thisit.DefaultItemToControlName(pageId)) {
                Develop.DebugPrint("Name muss intern mit Internal-Version beschrieben werden!");
                return null;
            }

            if (c is GenericControlReciver gci && gci.GeneratedFrom != thisit) {
                Develop.DebugPrint("Item muss gesetzt werden!");
                return null;
            }

            Controls.Add(c);
            return c;
        } catch {
            // Beim Beenden- Fehler beim Fenster-Handle erstellen
            return null;
        }
    }

    public override void SetToRow(RowItem? row) {
        if (row is not null && Page?.GetRowEntryItem()?.TableOutput is { IsDisposed: false } expectedTable && row.Table != expectedTable) {
            row = null;
        }

        base.SetToRow(row);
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
            _updater?.Change(2000, 2000);
            return;
        }

        base.DrawControl(gr, state);
    }

    protected override void HandleChangesNow() {
        base.HandleChangesNow();

        if (IsDisposed) { return; }
        if (RowsInputChangedHandled && FilterInputChangedHandled) { return; }

        SuspendLayout();
        BeginUpdate();

        try {
            DoInputFilter(FilterOutput.Table, false);
            RowsInputChangedHandled = true;

            _lastRow = null;

            if (RowSingleOrNull() is { IsDisposed: false } r) {
                var rowEntryTable = Page?.GetRowEntryItem()?.TableOutput;

                // Ohne konfigurierte Ausgangs-Tabelle am RowEntry wird nicht eingeschränkt
                // (die Zeile kommt über die Eltern-Kette); mit Tabelle muss sie passen.
                if (Parents.Count == 0 || rowEntryTable is null || rowEntryTable == r.Table) {
                    _lastRow = r;
                    using var nfc = new FilterCollection(r, "ConnectedFormulaView");

                    _ = FilterOutput.Update(nfc, nfc.Coment);

                    btnScript.Visible = r.Table is { IsDisposed: false } tb && tb.IsAdministrator() && string.IsNullOrEmpty(tb.IsGenericEditable(false)) && !string.IsNullOrEmpty(tb.CheckScriptError()) && !ParentHasSameTable(tb);

                    if (btnScript.Visible) { btnScript.BringToFront(); }

                    btnDetach.Visible = Detachable;
                    if (btnDetach.Visible) { btnDetach.BringToFront(); }
                } else {
                    _ = FilterOutput.Update(new FilterItem(FilterOutput.Table, FilterType.AlwaysFalse, string.Empty), string.Empty);
                }
            } else {
                FilterOutput.Clear();
            }
        } finally {
            EndUpdate();
            ResumeLayout(true);
        }

        Invalidate();
        InvalidateAllChilds();
    }

    protected override void OnSizeChanged(System.EventArgs e) {
        if (IsDisposed) { return; }
        base.OnSizeChanged(e);

        // Größe hat sich geändert — Controls immer neu positionieren,
        // solange das Formular geladen ist. GenerateView() hat alle nötigen
        // Guards (Visible, Page, Mindestgröße), ein frühes `return' dort
        // darf nicht verhindern, dass bei der nächsten Gelegenheit resized wird.
        InvalidateView();
        _updater?.Change(System.Threading.Timeout.Infinite, System.Threading.Timeout.Infinite);
    }

    protected override void OnVisibleChanged(System.EventArgs e) {
        if (Visible && !IsDisposed) {
            BeginUpdate();
            try {
                base.OnVisibleChanged(e);
                if (RowSingleOrNull() != _lastRow) {
                    RowsInputChangedHandled = false;
                    HandleChangesNow();
                }
            } finally {
                EndUpdate();
            }
        } else {
            base.OnVisibleChanged(e);
        }
    }

    protected override void TableInput_Loaded(object? sender, System.EventArgs e) => HandleTableStateChanged();

    protected override void TableInput_ScriptChanged(object? sender, System.EventArgs e) => HandleTableStateChanged();

    private static void DoAutoX(List<FlexiControlForCell> autoc) {
        if (autoc.Count == 0) { return; }

        var undone = new List<FlexiControlForCell>();
        var dohere = new List<FlexiControlForCell>();

        var left = autoc[0];

        foreach (var thisIt in autoc) {
            if (thisIt.Left < left.Left) { left = thisIt; }
        }

        var cx = -1;
        foreach (var thisIt in autoc) {
            if (thisIt.Left == left.Left && thisIt.Width == left.Width) {
                var s1 = Caption.RequiredTextSize(thisIt.Caption, Design.Caption, false, -1);
                cx = Math.Max(cx, s1.Width + 1);
                dohere.Add(thisIt);
            } else {
                undone.Add(thisIt);
            }
        }

        foreach (var thisIt in dohere) {
            thisIt.ControlX = cx;
        }

        if (undone.Count > 0) { DoAutoX(undone); }
    }

    private void _page_FragmentChanged(object? sender, FragmentChangedEventArgs e) => InvalidateView();

    private void _table_Disposed(object? sender, System.EventArgs e) => Page = null;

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
                Invoke(new Action(HandleTableStateChanged));
                return;
            } catch {
                Develop.AbortAppIfStackOverflow();
                HandleTableStateChanged();
                return;
            }
        }

        Invalidate_RowsInput();
    }

    private void InvalidateAllChilds() {
        GenerateView();
        foreach (System.Windows.Forms.Control c in Controls) {
            if (c is GenericControl gc && !gc.IsDisposed && c != btnScript && c != btnDetach && c != btnEdit) {
                gc.Invalidate();
            }
        }
    }

    private bool ParentHasSameTable(Table table) =>
        Parents.Exists(p => !p.IsDisposed && !p.FilterOutput.IsDisposed && p.FilterOutput.Table == table);

    private void Updater_Tick() {
        if (Ending || IsDisposed || Disposing) { return; }

        // Ansichtserzeugung nachholen, falls GenerateView() beim ersten Versuch
        // übersprungen hat; Fremd-Änderungen meldet die Datei-Verwaltung alle
        // 3 Minuten über Invalidated — die Ansicht erzeugt sich dann neu.
        if (!_generated) { Invalidate(); }

        _updater?.Change(2000, 2000);
    }

    /// <summary>
    /// Die Datei-Verwaltung hat frische Daten eingespielt: die Ansicht neu erzeugen.
    /// </summary>
    private void Page_FormulaInvalidated(object? sender, System.EventArgs e) {
        if (Ending || IsDisposed || Disposing) { return; }
        if (IsHandleCreated) { BeginInvoke(new Action(InvalidateView)); }
    }

    #endregion
}
