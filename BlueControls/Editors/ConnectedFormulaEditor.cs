// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueBasics.EventArgs;
using BlueControls.Controls.ConnectedFormula;
using BlueControls.Editoren;
using BlueControls.EventArgs;
using BlueControls.PadItems.Abstract;
using BlueControls.PadItems.FunktionsItems_Formular.Abstract;
using System.Windows.Forms;
using static BlueBasics.ClassesStatic.IO;

namespace BlueControls.Forms;

public partial class ConnectedFormulaEditor : PadEditor, IIsEditor {

    #region Constructors

    public ConnectedFormulaEditor(string? filename) {
        InitializeComponent();

        using (var item = new EditFieldPadItem()) { btnFeldHinzu.SetFormulaButtonInfo(item); }
        using (var item = new ScriptButtonPadItem()) { btnButton.SetFormulaButtonInfo(item); }
        using (var item = new RegionFormulaPadItem()) { btnRegionAdd.SetFormulaButtonInfo(item); }
        using (var item = new FileExplorerPadItem()) { btnFileExplorer.SetFormulaButtonInfo(item); }
        using (var item = new EasyPicPadItem()) { btnBild.SetFormulaButtonInfo(item); }
        using (var item = new EasyTextPadItem()) { btnTextfeld.SetFormulaButtonInfo(item); }
        using (var item = new TableViewPadItem()) { btnTable.SetFormulaButtonInfo(item); }
        using (var item = new DropDownSelectRowPadItem()) { btnDropdownmenu.SetFormulaButtonInfo(item); }
        using (var item = new FilterConverterPadItem()) { btnFilterConverter.SetFormulaButtonInfo(item); }
        using (var item = new TabFormulaPadItem()) { btnTabControlAdd.SetFormulaButtonInfo(item); }
        using (var item = new OutputFilterPadItem()) { btnBenutzerFilterWahl.SetFormulaButtonInfo(item); }

        FormulaSet(filename);

        //MultiUserFile.SaveAll(false);
        //Table.ForceSaveAll();
    }

    public ConnectedFormulaEditor() : this(string.Empty) { }

    #endregion

    #region Properties

    public virtual Type? EditorFor => typeof(ConnectedFormula);

    public ConnectedFormula? Formula {
        get;
        private set {
            if (!IsAdministrator()) { value = null; }

            if (field == value) { return; }

            if (field is not null) {
                field.Editing -= _cFormula_Editing;
                field.Invalidated -= Formula_Invalidated;
            }

            field = value;

            if (field is not null) {
                field.Editing += _cFormula_Editing;
                field.Invalidated += Formula_Invalidated;
            }

            UpdateFromFormula();
        }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public object? InputItem {
        get;
        set {
            if (field == value) { return; }
            if (IsDisposed) { return; }
            field = value;
            if (value is ConnectedFormula cf) {
                FormulaSet(cf);
            } else {
                FormulaSet(null as ConnectedFormula);
            }
        }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public EditorMode Mode { get; set; } = EditorMode.EditItem;

    public virtual EditorMode SupportedModes => EditorMode.EditItem;

    /// <summary>
    /// Im ConnectedFormulaEditor werden die Pad-Eigenschaften (insbesondere
    /// die Referenztabelle) nicht in der Seitenleiste angeboten, da hier die
    /// Formular-Logik über die ConnectedFormula läuft.
    /// </summary>
    protected override bool ShowPadPropertiesWhenNoItemSelected => false;

    #endregion

    #region Methods

    // EditNew/EditCopy nicht möglich: Komplexer Formular-Editor mit Datei-I/O
    [StandaloneInfo("Formular-Editor", "Anwendung|32|||||||||Stift", "Admin", "Allgemeiner Formular-Editor (für Tabellen Eingaben)", 900)]
    public static System.Windows.Forms.Form Start() => new ConnectedFormulaEditor();

    public object? CreateNewItem() => null;

    /// <summary>
    /// Clean up any resources being used.
    /// </summary>
    /// <param name="disposing">true if managed resources should be disposed; otherwise, false.</param>
    protected override void Dispose(bool disposing) {
        if (disposing) {
            FormulaSet(null as ConnectedFormula);
            components?.Dispose();
        }
        base.Dispose(disposing);
    }

    protected override void OnFormClosing(FormClosingEventArgs e) {
        base.OnFormClosing(e);
        if (!e.Cancel) { FormulaSet(null as ConnectedFormula); }
    }

    /// <summary>
    /// Setzt beim Schreibschutz alle Bearbeitungs-Controls (Komponenten hinzufügen,
    /// Arbeitsbereich etc.) außer Kraft. Datei- und Ansichts-Aktionen bleiben aktiv.
    /// </summary>
    protected override void OnNotEditableReasonChanged() {
        base.OnNotEditableReasonChanged();
        var editable = Formula is { IsDisposed: false } && Pad.CanEditItems;
        grpFelder.Enabled = editable;
        grpOptik.Enabled = editable;
        groupBox1.Enabled = editable;
        grpAllgemein.Enabled = editable;
    }

    protected override void Pad_GotNewItemCollection(object sender, System.EventArgs e) {
        base.Pad_GotNewItemCollection(sender, e);
        DoPages();
    }

    private void _cFormula_Editing(object? sender, EditingEventArgs e) {
        if (IsDisposed) { return; }
        if (!Visible) { return; }
        e.Editing = true;
    }

    private void AddCentered(PadItem x) {
        if (Formula is not { IsDisposed: false } || !Pad.CanEditItems) { return; }
        var l = Pad.LastClickedItem;

        Pad.AddCentered(x);

        //if (l is ReciverSenderControlPadItem isr && x is ReciverControlPadItem iar) {
        //    iar.GetRowFrom = isr;
        //}

        // Elemente ohne Eingang (AllowedInputFilter.None) dürfen keine Parents bekommen,
        // sie könnten sonst nicht mehr aus dem Fehlerzustand befreit werden.
        if (l is ReciverSenderPadItem && x is ReciverPadItem { AllowedInputFilter: not AllowedInputFilter.None } iaf) {
            iaf.Parents = new List<string> { l.KeyName }.AsReadOnly();
        }

        //if (x is ReciverSenderControlPadItem isr2) {
        //    isr2.Tabelle_wählen();
        //}

        //if (x is ReciverSenderControlPadItem isf2) {
        //    isf2.Tabelle_wählen();
        //}

        //if (x is ReciverControlPadItem iaf2 && iaf2.Parents.Count == 0) {
        //    iaf2.Datenquellen_bearbeiten();
        //}
    }

    private void btnArbeitsbereich_Click(object sender, System.EventArgs e) {
        if (!Pad.CanEditItems || Pad.Items is not { } pi) { return; }

        var oldw = pi.CanvasUsedArea.Width / AutosizableExtension.GridSize;

        var wi = InputBox.Show("Breite in Kästchen:", oldw.ToString1_1(), BlueBasics.Classes.Formats.LongOnlyPositiveFormat.Instance);

        if (string.IsNullOrEmpty(wi)) { return; }

        var oldh = pi.CanvasUsedArea.Height / AutosizableExtension.GridSize;

        var he = InputBox.Show("Höhe in Kästchen:", oldh.ToString1_1(), BlueBasics.Classes.Formats.LongOnlyPositiveFormat.Instance);

        if (string.IsNullOrEmpty(he)) { return; }

        var op = MessageBox.Show("Vorhandene Steuerelemente", ImageCode.Textfeld2, "Anpassen", "Unverändert lassen", "Abbruch");

        if (op is not (0 or 1) || !Pad.CanEditItems || Pad.Items != pi) { return; }

        pi.Resize(FloatParse(wi) * AutosizableExtension.GridSize, FloatParse(he) * AutosizableExtension.GridSize, op == 0, string.Empty);
    }

    private void btnBenutzerFilterWahl_Click(object sender, System.EventArgs e) {
        var x = new OutputFilterPadItem();
        AddCentered(x);
    }

    private void btnBild_Click(object sender, System.EventArgs e) {
        var x = new EasyPicPadItem();
        AddCentered(x);
    }

    private void btnButton_Click(object sender, System.EventArgs e) {
        var x = new ScriptButtonPadItem();
        AddCentered(x);
    }

    private void btnTextfeld_Click(object sender, System.EventArgs e) {
        var x = new EasyTextPadItem();
        AddCentered(x);
    }

    private void btnDropdownmenu_Click(object sender, System.EventArgs e) {
        var x = new DropDownSelectRowPadItem();
        AddCentered(x);
    }

    private void btnFeldHinzu_Click(object sender, System.EventArgs e) {
        var x = new EditFieldPadItem();
        AddCentered(x);
    }

    private void btnFilterConverter_Click(object sender, System.EventArgs e) {
        var x = new FilterConverterPadItem();
        AddCentered(x);
    }

    private void btnLetzteDateien_ItemClicked(object sender, ListItemEventArgs e) {
        FormManager.SaveAllFiles();
        FormulaSet(e.Item.KeyName);
    }

    private void btnNeuDB_SaveAs_Click(object sender, System.EventArgs e) {
        FormManager.SaveAllFiles();

        if (sender == btnSaveAs) {
            // Bestehendes Formular unter neuem Namen speichern
            if (Formula is null) {
                MessageBox.Show("Kein Formular zum Speichern vorhanden");
                return;
            }

            if (SaveTab.ShowDialog() != System.Windows.Forms.DialogResult.OK || string.IsNullOrEmpty(SaveTab.FileName)) { return; }

            var result = Formula.SaveAs(SaveTab.FileName);
            if (result.IsFailed) {
                MessageBox.Show(result.FailedReason);
                return;
            }
            FormulaSet(SaveTab.FileName);
            return;
        }

        if (sender == btnNeuDB) {
            // Neues leeres Formular anlegen
            if (SaveTab.ShowDialog() != System.Windows.Forms.DialogResult.OK || string.IsNullOrEmpty(SaveTab.FileName)) { return; }

            if (FileExists(SaveTab.FileName) || DirectoryExists(System.IO.Path.ChangeExtension(SaveTab.FileName, null))) {
                MessageBox.Show("Zieldatei oder Datenordner bereits vorhanden: " + SaveTab.FileName);
                return;
            }
            if (ConnectedFormula.Get(SaveTab.FileName) is null) {
                MessageBox.Show("Formular konnte nicht angelegt werden: " + SaveTab.FileName);
                return;
            }

            FormulaSet(SaveTab.FileName);
        }
    }

    private void btnOeffnen_Click(object sender, System.EventArgs e) {
        FormManager.SaveAllFiles();
        LoadTab.ShowDialog();
    }

    private void btnPfeileAusblenden_CheckedChanged(object sender, System.EventArgs e) => btnVorschauModus.Checked = btnPfeileAusblenden.Checked;

    private void btnRegionAdd_Click(object sender, System.EventArgs e) {
        if (Formula is null) { return; }

        var x = new RegionFormulaPadItem(string.Empty, Formula) {
            Bei_Export_sichtbar = true
        };
        AddCentered(x);
    }

    private void btnRegisterKarte_Click(object sender, System.EventArgs e) {
        if (!Pad.CanEditItems || Formula is not { IsDisposed: false } cf) { return; }

        var n = InputBox.Show("Formular-Name:");
        if (string.IsNullOrWhiteSpace(n) || !Pad.CanEditItems || Formula != cf || cf.IsDisposed) { return; }

        var p = cf.AddPage(n);
        Pad.Items = p;
    }

    private void btnSpeichern_Click(object sender, System.EventArgs e) => FormManager.SaveAllFiles();

    private void btnTabControlAdd_Click(object sender, System.EventArgs e) {
        if (Formula is null) { return; }

        var x = new TabFormulaPadItem(string.Empty, Formula) {
            Bei_Export_sichtbar = true
        };
        AddCentered(x);
    }

    private void btnTable_Click(object sender, System.EventArgs e) {
        var x = new TableViewPadItem();
        AddCentered(x);
    }

    private void btnVorschauModus_CheckedChanged(object sender, System.EventArgs e) => btnPfeileAusblenden.Checked = btnVorschauModus.Checked;

    private void btnWeitereCF_Click(object sender, System.EventArgs e) {
        if (Formula is null) { return; }

        var l = GetInstanceOfType<IItemToControl>(string.Empty, Formula);

        if (!l.Any()) { return; }

        var i = new List<ListItem>();

        foreach (var thisl in l) {
            i.Add(ItemOf(thisl));
        }

        var x = InputBoxListBoxStyle.Show("Hinzufügen:", i, CheckBehavior.SingleSelection, null, AddType.None);
        if (x is not { Count: 1 }) { return; }
        if (x[0] is not ReadableListItem { Item: PadItem api }) { return; }
        AddCentered(api);
    }

    private void DoPages() {
        if (IsDisposed || lstPages.IsDisposed) { return; }
        if (InvokeRequired) {
            BeginInvoke(new Action(DoPages));
            return;
        }

        var pages = new List<ListItem>();
        if (Formula is { IsDisposed: false } cf) {
            foreach (var item in cf.Pages) {
                if (item is not CollectionPadItem { IsDisposed: false } page) { continue; }
                if (lstPages[page.KeyName] is LayoutPreviewListItem preview && preview.Page == page && preview.Caption == page.Caption) {
                    pages.Add(preview);
                } else {
                    pages.Add(new LayoutPreviewListItem(page));
                }
            }
        }

        if (!lstPages.Items.SequenceEqual(pages, ReferenceEqualityComparer.Instance)) {
            var previous = new List<ListItem>(lstPages.Items);
            lstPages.ItemClear();
            lstPages.ItemAddRange(pages);
            for (var i = 0; i < previous.Count; i++) {
                if (!ReferenceEquals(lstPages[previous[i].KeyName], previous[i])) { previous[i].Dispose(); }
            }
        }
        if (Pad.Items is { IsDisposed: false } current) { lstPages.Check(current.KeyName); }
        lstPages.Invalidate();
    }

    /// <summary>
    /// Aktualisiert nach dem Laden die Bearbeitbarkeit und die angezeigte Seite.
    /// </summary>
    private void Formula_Invalidated(object? sender, System.EventArgs e) {
        if (IsDisposed || Disposing || !IsHandleCreated || sender != Formula) { return; }
        try {
            BeginInvoke(new Action(OnInvalidated));
        } catch (InvalidOperationException) when (IsDisposed || Disposing || !IsHandleCreated) {
            // Der Editor wurde während der Benachrichtigung geschlossen.
        }
    }

    private bool FormulaSet(string? filename) {
        if (!IsAdministrator()) { return false; }

        if (filename is null || !FileExists(filename)) {
            //CheckButtons();
            return false;
        }

        var tmpFormula = ConnectedFormula.Get(filename);
        if (tmpFormula is null) { return false; }

        btnLetzteFormulare.AddFileName(filename, string.Empty);
        LoadTab.FileName = filename;
        FormulaSet(tmpFormula);

        return true;
    }

    private void FormulaSet(ConnectedFormula? formular) => Formula = formular;

    private void grpFileExplorer_Click(object sender, System.EventArgs e) {
        var x = new FileExplorerPadItem();

        AddCentered(x);
    }

    private void LoadTab_FileOk(object sender, CancelEventArgs e) {
        if (FormulaSet(LoadTab.FileName)) { return; }
        e.Cancel = true;
        MessageBox.Show("Formular konnte nicht geladen werden: " + LoadTab.FileName);
    }

    private void lstPages_AddClicked(object sender, AddItemEventArgs e) {
        // Auto-Erstellung eines TextItem unterbinden - die Page wird hier angelegt.
        e.Cancel = true;

        if (!string.IsNullOrEmpty(NotEditableReason)) { return; }
        if (Formula is not { IsDisposed: false } cf) { return; }

        if (string.IsNullOrWhiteSpace(e.Text)) { return; }

        var p = cf.AddPage(e.Text);
        Pad.Items = p; // triggert Pad_GotNewItemCollection -> DoPages
    }

    private void lstPages_ItemClicked(object sender, ListItemEventArgs e) {
        if (Formula is not { IsDisposed: false }) {
            Pad.Items = null;
            return;
        }

        if (Formula.Pages.GetByKey(e.Item.KeyName) is CollectionPadItem { IsDisposed: false } page) {
            Pad.Items = page;
        }
    }

    private void OnInvalidated() {
        if (Ending || IsDisposed || Disposing) { return; }
        if (Formula is not { IsDisposed: false } cf) { return; }

        // Schreibrechte und Sperren können sich während der Bearbeitung ändern.
        NotEditableReason = cf.IsNowEditable();
        if (NotEditableReason.Length == 0) { return; }

        foreach (var item in lstPages.Items) {
            if (item is LayoutPreviewListItem preview) { preview.RemovePic(); }
        }
        var current = Pad.Items;
        ShowPage(current?.Caption);
        if (current == Pad.Items) {
            DoPages();
            Pad.Invalidate();
        }
    }

    /// <summary>
    /// Zeigt die gewünschte Seite im Pad an. Ist <paramref name="preferredCaption"/>
    /// leer oder nicht vorhanden, wird die Head-Seite gewählt.
    /// </summary>
    private void ShowPage(string? preferredCaption) {
        if (Formula is { IsDisposed: false }) {
            var page = Formula.Pages.GetByCaption(preferredCaption ?? string.Empty) ?? Formula.Pages.GetByCaption("Head");

            if (page is not null) {
                Pad.Items = page;
                return;
            }
        }

        Pad.Items = null;
    }

    private void UpdateFromFormula() {
        if (Formula is not { IsDisposed: false }) {
            Pad.Items = null;
            NotEditableReason = string.Empty;
            return;
        }

        // Gesperrte und ältere Formulare werden schreibgeschützt angezeigt.
        NotEditableReason = Formula.IsNowEditable();
        ShowPage(null);
    }

    #endregion
}
