// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.Controls;
using BlueControls.ControlStrategies;
using BlueControls.Editoren;
using BlueControls.Renderer;
using BlueTable.ColumnFormats;
using BlueTable.EventArgs;
using BlueTable.Interfaces;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using static BlueTable.Classes.ColumnErrorConstants;

namespace BlueControls.BlueTableDialogs;

internal sealed partial class ColumnEditor : IIsEditor, IHasTable {

    #region Fields

    private readonly TableView? _table;
    private Renderer.Renderer? _renderer;
    private ControlStrategy? _strategyOptions;
    private bool _writeAccessLost;

    #endregion

    #region Constructors

    public ColumnEditor() : this(null, null) { }

    public ColumnEditor(ColumnItem? column, TableView? table) : base() {
        // Dieser Aufruf ist für den Windows Form-Designer erforderlich.
        InitializeComponent();
        _table = table;

        cbxRelationType.ItemAddRange(ItemsOf(typeof(RelationType)));
        cbxRandLinks.ItemAddRange(ItemsOf(typeof(ColumnLineStyle)));
        cbxRandRechts.ItemAddRange(ItemsOf(typeof(ColumnLineStyle)));
        cbxBackground.ItemAddRange(ItemsOf(typeof(ColumnBackgroundStyle)));
        cbxAlign.ItemAddRange(ItemsOf(typeof(AlignmentHorizontal)));
        cbxAdditionalCheck.ItemAddRange(ItemsOf(typeof(AdditionalCheck)));
        cbxScriptType.ItemAddRange(ItemsOf(typeof(ScriptType)));
        cbxTranslate.ItemAddRange(ItemsOf(typeof(TranslationType)));

        foreach (var thisr in Renderer.Renderer.AllRenderers.Instances) {
            cbxRenderer.ItemAdd(ItemOf(thisr, thisr.MyClassId));
        }

        cbxSort.ItemAddRange(ItemsOf(typeof(SortierTyp)));

        foreach (var thisItem in ColumnFormat.AllFormats.Instances) {
            var bli = new BitmapListItem(thisItem.SymbolForReadableText() is { } s ? (Bitmap)s : null, thisItem.KeyName, thisItem.ReadableText(), thisItem.QuickInfo) {
                Padding = 5,
                QuickInfo = thisItem.QuickInfo
            };
            lstStyles.ItemAdd(bli);
        }

        InputItem = column;
    }

    #endregion

    #region Properties

    public Type? EditorFor => typeof(ColumnItem);

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public object? InputItem {
        get;
        set {
            if (value == field) { return; }
            if (IsDisposed) { return; }

            if (tblFilterliste.Table is { IsDisposed: false } tb) {
                tb.Dispose();
            }

            if (field is ColumnItem { IsDisposed: false } oldCol && oldCol.Table is { IsDisposed: false } oldTb) {
                oldTb.WriteAccessChanged -= _table_WriteAccessChanged;
            }

            if (value is not ColumnItem) { return; }

            if (field is ColumnItem { IsDisposed: false }) {
                if (!AllOk()) { return; }
            }

            field = value;

            if (field is ColumnItem { IsDisposed: false } newCol && newCol.Table is { IsDisposed: false } newTb) {
                newTb.WriteAccessChanged += _table_WriteAccessChanged;
            }

            Column_DatenAuslesen();
        }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public EditorMode Mode { get; set; } = EditorMode.EditItem;
    public EditorMode SupportedModes => EditorMode.EditItem; // EditCopy nicht möglich: Spalte wird inline in Tabelle bearbeitet
    public Table? Table => (InputItem as ColumnItem)?.Table;

    #endregion

    #region Methods

    public object? CreateNewItem() => null;

    protected override void OnFormClosing(FormClosingEventArgs e) {
        var freezed = false;

        if (Table is { IsDisposed: false } closingTb) {
            freezed = closingTb.IsFreezed;
            closingTb.WriteAccessChanged -= _table_WriteAccessChanged;
        }

        // AllOk vor base.OnFormClosing: Der Basis-Aufruf setzt IsClosed,
        // und Column_DatenZurückschreiben darf nicht mehr abbrechen, bevor geschrieben wurde.
        if (_writeAccessLost || freezed) {
            base.OnFormClosing(e);
            return;
        }

        if (!AllOk()) {
            e.Cancel = true;
            return;
        }

        InputItem = null;
        base.OnFormClosing(e);
    }

    private static string ColumnUsage(ColumnItem? column) {
        if (column?.Table is not { IsDisposed: false } tb) { return string.Empty; }

        var t = $"<b><u>Infos zu '{column.ReadableText()}'</b></u>\r";

        if (column.LinkedTable is { } tb2) {
            t += GenQIText("Tabelle", ImageCode.Tabelle, tb2.Caption);
        } else {
            t += GenQIText("Tabelle", ImageCode.Tabelle, tb.Caption);
        }

        if (!column.IsSystemColumn()) {
            t += GenQIText("Typ", column.SymbolForReadableText(), "Normale Spalte");
        } else {
            t += GenQIText("Typ", column.SymbolForReadableText(), "System Spalte");
        }

        //var editable = string.IsNullOrEmpty(CellCollection.IsCellEditable(column, tb.Row.First(), "dummy"));
        //t += GenQIText("Admin bearbeitbar", ImageCode.Stift, editable);

        t += GenQIText("Für Sortierung", ImageCode.AZ, tb.SortDefinition?.UsedColumns.Contains(column) ?? false);

        var cola = new List<string>();
        foreach (var thisView in tb.ColumnArrangements) {
            if (thisView[column] is not null) { cola.Add(thisView.KeyName); }
        }
        t += GenQIText("In Spalten-Anord.", ImageCode.Spalte, cola);
        t += GenQIText("In intern. Skripten", ImageCode.Skript, column.UsedInScript());
        t += GenQIText("In Zeilen-Quick-Info", ImageCode.Zeile, tb.RowQuickInfo.Contains(column.KeyName, StringComparison.OrdinalIgnoreCase));
        t += GenQIText("Schlüssel für", ImageCode.Schlüssel, column.Am_A_Key_For);

        var uniqueDefs = tb.UniqueValues.Where(uv => uv.KeyColumns.Contains(column)).Select(uv => uv.ReadableText()).ToList();
        t += GenQIText("Für Unique-Werte", ImageCode.Eins, uniqueDefs);

        if (column.SaveContent) {
            var l = column.Contents();
            t += GenQIText("Verschiedene Werte", ImageCode.Textfeld, l.Count.ToString1());
        } else {
            t += GenQIText("Verschiedene Werte", ImageCode.Textfeld, "[wird nicht gespeichert]");
        }

        if (!string.IsNullOrEmpty(column.ColumnSystemInfo)) {
            t += "\r\r<b><u>Ermittelt:</b></u>\r";
            t += GenQIText("Seit UTC", ImageCode.Uhr, "Seit UTC", column.ColumnSystemInfo);
            t += GenQIText("Bearbeitet in Tab.", ImageCode.Stift, "Edit in Table", column.ColumnSystemInfo);
            t += GenQIText("Gefiltert in Tab.", ImageCode.Trichter, "Filter Clicked", column.ColumnSystemInfo);
            t += GenQIText("Gibt Werte an", ImageCode.Tabelle, "Links to me", column.ColumnSystemInfo);
            t += GenQIText("Ext. Skript-'Filter'", ImageCode.Skript, "Filter in Script", column.ColumnSystemInfo);
            t += GenQIText("Ext. Skript-'Get'", ImageCode.Skript, "Value used in Script", column.ColumnSystemInfo);
            t += GenQIText("Ext. Skript-'Set'", ImageCode.Skript, "Edit with Script", column.ColumnSystemInfo);
            //t += column.ColumnSystemInfo;
        }

        return t;
    }

    private static TabPage? FindParentTabPage(Control? control) {
        while (control is not null) {
            if (control is TabPage tabPage) { return tabPage; }
            control = control.Parent;
        }
        return null;
    }

    private static string GenQIText(string name, QuickImage? quickImage, string text) => $"<b>{quickImage?.HTMLCode} {name}:</b><tab>{text}\r";

    private static string GenQIText(string name, ImageCode img, string text) => GenQIText(name, QuickImage.Get(img, 16), text);

    private static string GenQIText(string name, ImageCode img, bool state) {
        if (state) {
            return $"<b>{QuickImage.Get(img, 16).HTMLCode} {name}:</b><tab>{QuickImage.Get(ImageCode.Häkchen, 16).HTMLCode}\r";
        } else {
            return $"<b>{QuickImage.Get(img, 16).HTMLCode} {name}:</b><tab>{QuickImage.Get(ImageCode.Kreuz, 16).HTMLCode}\r";
        }
    }

    private static string GenQIText(string name, ImageCode img, string suchwert, string columnSystemInfo) {
        var t = columnSystemInfo.SplitAndCutByCrAndBr().SortedDistinctList();

        var l = t.TagGetAll(suchwert).ToList();

        return GenQIText(name, img, l);
    }

    private static string GenQIText(string name, ImageCode img, List<string> werte) {
        string t2;

        if (werte.Count == 0) {
            t2 = "-";
        } else if (werte.Count < 4) {
            t2 = string.Join("; ", werte);
        } else {
            t2 = string.Join("; ", werte.Take(4)) + "; ...";
        }

        return $"<b>{QuickImage.Get(img, 16).HTMLCode} {name} </b><i>({werte.Count})</i><b>:</b><tab>{t2}\r";
    }

    private void _renderer_DoUpdateSideOptionMenu(object? sender, System.EventArgs e) => _renderer.DoForm(RendererEditor);

    private void _strategyOptions_DoUpdateSideOptionMenu(object? sender, System.EventArgs e) => _strategyOptions.DoForm(StrategyEditor);

    private void _table_WriteAccessChanged(object? sender, WriteAccessChangedEventArgs e) {
        if (e.IsEditable || _writeAccessLost || IsDisposed) { return; }
        _writeAccessLost = true;
        Notification.Show("Spalten-Editor wird geschlossen:<br>Schreibrechte fehlen (" + e.Reason + ")", ImageCode.Warnung);
        Close();
    }

    private bool AllOk() {
        var feh = string.Empty;

        if (InputItem is not ColumnItem { IsDisposed: false } column) {
            feh = "Spalte verworfen!";
        } else {
            if (!txbName.Text.StartsWith("SYS_", StringComparison.OrdinalIgnoreCase)) {
                if (!column.ColumNameAllowed(txbName.Text)) { feh = "Spaltenname nicht erlaubt!"; }
            }
        }

        if (string.IsNullOrEmpty(feh)) {
            var grund = Column_DatenZurückschreiben();

            if (!string.IsNullOrEmpty(grund)) {
                if (Forms.MessageBox.Show($"<b><u>Zurückschreiben nicht möglich:</u></b><br>{grund}<br><br>Sollen die Änderungen verworfen werden?", ImageCode.Warnung, "Verwerfen", "Abbruch") != 0) { return false; }
                return true;
            }

            if (InputItem is ColumnItem { IsDisposed: false } col2) {
                feh = col2.ErrorReason();

                if (string.IsNullOrEmpty(feh) && _strategyOptions is { IsDisposed: false } strat) {
                    feh = strat.ErrorReason(col2.MayHaveDropDown(), col2.MultiLine);
                }
            }
        }

        if (!string.IsNullOrEmpty(feh)) {
            var solutions = GenerateSolutions(feh);

            if (solutions.Count == 0) {
                Forms.MessageBox.Show($"<b><u>Bitte korrigieren sie zuerst folgenden Fehler:</u></b><br>{feh}", ImageCode.Warnung, "Ok");
            } else {
                InputBoxListBoxStyle.Show($"<b><u>Bitte korrigieren sie zuerst folgenden Fehler:</u></b><br>{feh}", solutions, true);
            }

            return false;
        }

        (InputItem as ColumnItem)?.Repair();
        return true;
    }

    private void btnBackColor_Click(object sender, System.EventArgs e) {
        ColorDia.Color = QuickImage.Get(btnBackColor.ImageCode).ChangeGreenTo ?? Color.White;
        ColorDia.CustomColors = CustomColors(true);
        ColorDia.ShowDialog();
        btnBackColor.ImageCode = QuickImage.Get(ImageCode.Kreis, 16, Color.Transparent, ColorDia.Color).KeyName;
    }

    private void btnCalculateMaxCellLength_Click(object sender, System.EventArgs e) {
        if (InputItem is not ColumnItem c) { return; }

        tbxMaxTextLength.Text = c.CalculatePreveredMaxCellLength(1.2f).ToString1();
    }

    private void btnMaxTextLength_Click(object sender, System.EventArgs e) {
        if (InputItem is not ColumnItem c) { return; }
        tbxMaxTextLineLength.Text = c.CalculatePreveredMaxTextLength(1.2f).ToString1();
    }

    private void btnOk_Click(object sender, System.EventArgs e) {
        if (!AllOk()) { return; }
        Close();
    }

    private void btnQI_Vorschau_Click(object sender, System.EventArgs e) => Notification.Show(txbQuickinfo.Text.Replace("\r", "<br>") + "<br><br><br>" + txbAdminInfo.Text.Replace("\r", "<br>"));

    private void btnSpaltenkopf_Click(object sender, System.EventArgs e) {
        if (IsDisposed || (InputItem as ColumnItem)?.Table is not { IsDisposed: false } tb) { return; }
        if (TableViewForm.EditableErrorMessage(tb, null)) { return; }

        tb.Edit();
    }

    private void btnAbhängigkeiten_Click(object sender, System.EventArgs e) {
        if (IsDisposed || InputItem is not ColumnItem { IsDisposed: false } col) { return; }

        IUniqueWindowExtension.ShowOrCreate<DependencyOverviewForm>(col);
    }

    private void btnStandard_Click(object sender, System.EventArgs e) {
        if (IsDisposed || InputItem is not ColumnItem { IsDisposed: false } c) { return; }
        if (!AllOk()) { return; }
        c.ResetSystemToDefault(true);
        Column_DatenAuslesen();
    }

    private void btnSystemInfo_Click(object sender, System.EventArgs e) {
        if (IsDisposed || (InputItem as ColumnItem)?.Table is not { IsDisposed: false } tb) { return; }

        foreach (var item in tb.Column) {
            item.SystemInfoReset(true);
        }

        capInfos.Text = ColumnUsage(InputItem as ColumnItem);
    }

    private void btnTextColor_Click(object sender, System.EventArgs e) {
        ColorDia.Color = QuickImage.Get(btnTextColor.ImageCode).ChangeGreenTo ?? Color.White;
        ColorDia.CustomColors = CustomColors(false);
        ColorDia.ShowDialog();
        btnTextColor.ImageCode = QuickImage.Get(ImageCode.Kreis, 16, Color.Transparent, ColorDia.Color).KeyName;
    }

    private void butAktuellVor_Click(object sender, System.EventArgs e) {
        if (InputItem is not ColumnItem { IsDisposed: false } c) { return; }

        if (IsDisposed || c.Table is not { IsDisposed: false }) { return; }
        if (!AllOk()) { return; }
        var cu = _table?.CurrentArrangement?[c];
        InputItem = _table?.CurrentArrangement?.NextVisible(cu)?.Column ?? c;
        Column_DatenAuslesen();
    }

    private void butAktuellZurueck_Click(object sender, System.EventArgs e) {
        if (InputItem is not ColumnItem { IsDisposed: false } c) { return; }

        if (IsDisposed || c.Table is not { IsDisposed: false }) { return; }
        if (!AllOk()) { return; }
        var cu = _table?.CurrentArrangement?[c];
        InputItem = _table?.CurrentArrangement?.PreviousVisible(cu)?.Column ?? c;
        Column_DatenAuslesen();
    }

    private void cbxControlStrategy_TextChanged(object? sender, System.EventArgs e) {
        if (_strategyOptions is { IsDisposed: false } old) { old.Dispose(); }
        _strategyOptions = null;

        if (InputItem is ColumnItem { IsDisposed: false } c) {
            _strategyOptions = ControlStrategy.CreateNew(cbxControlStrategy.Text);
            _strategyOptions.ControlStrategyParameter = c.ControlStrategyParameter;
        }

        _strategyOptions?.DoForm(StrategyEditor);

        _strategyOptions?.DoUpdateSideOptionMenu += _strategyOptions_DoUpdateSideOptionMenu;
    }

    private void cbxLinkedTable_TextChanged(object sender, System.EventArgs e) {
        if (InputItem is not ColumnItem { IsDisposed: false } c) { return; }

        c.LinkedTableTableName = cbxLinkedTable.Text;

        cbxTargetColumn.ItemClear();

        if (c.LinkedTable is not null) {
            foreach (var thisLinkedColumn in c.LinkedTable.Column) {
                if (thisLinkedColumn.CanBeCheckedByRules() && thisLinkedColumn.RelationType == RelationType.None) {
                    cbxTargetColumn.ItemAdd(ItemOf(thisLinkedColumn));
                }
            }
        }
        cbxTargetColumn.Text = c.ColumnKeyOfLinkedTable;
        //SetKeyTo(cbxTargetColumn, _column.LinkedCell_ColumnKeyOfLinkedTable);
        cbxTargetColumn.Enabled = cbxTargetColumn.ItemCount > 0;
        capTargetColumn.Enabled = cbxTargetColumn.Enabled;
        if (!cbxTargetColumn.Enabled) {
            cbxTargetColumn.Text = string.Empty;
        }

        GeneratFilterListe();
    }

    private void cbxRenderer_TextChanged(object sender, System.EventArgs e) {
        _renderer?.DoUpdateSideOptionMenu -= _renderer_DoUpdateSideOptionMenu;

        if (InputItem is ColumnItem c && !string.IsNullOrEmpty(cbxRenderer.Text)) {
            _renderer = ParseableItem.NewByTypeName<Renderer.Renderer>(cbxRenderer.Text);
            _renderer?.Parse(c.RendererSettings);
        } else {
            _renderer = null;
        }

        _renderer_DoUpdateSideOptionMenu(_renderer, System.EventArgs.Empty);

        _renderer?.DoUpdateSideOptionMenu += _renderer_DoUpdateSideOptionMenu;
    }

    private void cbxTargetColumn_TextChanged(object sender, System.EventArgs e) => GeneratFilterListe();

    private void Column_DatenAuslesen() {
        if (InputItem is not ColumnItem { IsDisposed: false } c) { return; }

        capTabellenname.Text = LanguageTool.DoTranslate("<b>Tabellenname: </b>{0}", true, c.Table?.KeyName);

        cbxLinkedTable.ItemClear();

        lbxCellEditor.Suggestions.Clear();

        lbxCellEditor.ItemAddRange(TableView.Permission_AllUsed(true));

        if (_table?.CurrentArrangement is { IsDisposed: false } cu) {
            var cvi = cu[c];
            butAktuellZurueck.Enabled = cu.PreviousVisible(cvi) is not null;
            butAktuellVor.Enabled = cu.NextVisible(cvi) is not null;
        } else {
            butAktuellVor.Enabled = false;
            butAktuellZurueck.Enabled = false;
        }

        if (!c.IsSystemColumn()) {
            btnStandard.Enabled = false;
            capInfo.Text = c.SymbolForReadableText()?.HTMLCode + " Normale Spalte";
        } else {
            btnStandard.Enabled = true;
            capInfo.Text = c.SymbolForReadableText()?.HTMLCode + " System Spalte";
        }

        txbName.Set(() => c.KeyName);
        txbName.Enabled = !c.KeyName.StartsWith("SYS_", StringComparison.Ordinal);

        txbName.AllowedChars = AllowedCharsVariableName;
        txbCaption.Set(() => c.Caption);
        btnBackColor.ImageCode = QuickImage.Get(ImageCode.Kreis, 16, Color.Transparent, c.BackColor).KeyName;
        btnTextColor.ImageCode = QuickImage.Get(ImageCode.Kreis, 16, Color.Transparent, c.ForeColor).KeyName;
        chkMultiline.SetChecked(() => c.MultiLine);
        chkIsFirst.SetChecked(() => c.IsFirst);
        chkIsKeyColumn.SetChecked(() => c.IsKeyColumn);
        chkRelation.SetChecked(() => c.Relationship_to_First);
        cbxRelationType.Set(((int)c.RelationType).ToString1(), () => c.RelationType);
        cbxRandLinks.Set(((int)c.LineStyleLeft).ToString1(), () => c.LineStyleLeft);
        cbxRandRechts.Set(((int)c.LineStyleRight).ToString1(), () => c.LineStyleRight);
        cbxAlign.Set(((int)c.Align).ToString1(), () => c.Align);
        cbxBackground.Set(((long)c.BackgroundStyle).ToString1(), () => c.BackgroundStyle);
        cbxAdditionalCheck.Set(((int)c.AdditionalFormatCheck).ToString1(), () => c.AdditionalFormatCheck);
        cbxScriptType.Set(((int)c.ScriptType).ToString1(), () => c.ScriptType);
        cbxTranslate.Set(((int)c.DoOpticalTranslation).ToString1(), () => c.DoOpticalTranslation);
        cbxRenderer.Set(() => c.DefaultRenderer);
        cbxRenderer_TextChanged(cbxRenderer, System.EventArgs.Empty);
        cbxSort.Set(((int)c.SortType).ToString1(), () => c.SortType);
        btnAutoFilterMoeglich.SetChecked(() => c.FilterOptions.HasFlag(FilterOptions.Enabled));
        btnAutoFilterTXTErlaubt.SetChecked(() => c.FilterOptions.HasFlag(FilterOptions.TextFilterEnabled));
        btnAutoFilterErweitertErlaubt.SetChecked(() => c.FilterOptions.HasFlag(FilterOptions.ExtendedFilterEnabled));
        chkFilterOnlyOr.SetChecked(() => c.FilterOptions.HasFlag(FilterOptions.OnlyOrAllowed));
        chkFilterOnlyAND.SetChecked(() => c.FilterOptions.HasFlag(FilterOptions.OnlyAndAllowed));
        btnZeilenFilterIgnorieren.SetChecked(() => c.IgnoreAtRowFilter);
        cbxControlStrategy.Set(() => c.ControlStrategy);
        cbxControlStrategy_TextChanged(cbxControlStrategy, System.EventArgs.Empty);
        btnEditableStandard.SetChecked(() => c.EditableWithTextInput);
        tbxMinTextLength.Set(() => c.MinTextLength);
        txbSimilarityWeight.Set(c.SimilarityWeight.ToString1_5(), () => c.SimilarityWeight);
        btnAutoEditAutoSort.SetChecked(() => c.AfterEditQuickSortRemoveDouble);
        txbRunden.Set(c.AfterEditRound is > -1 and < 7 ? c.AfterEditRound.ToString1() : string.Empty, () => c.AfterEditRound);
        txbFixedColumnWidth.Set(c.FixedColumnWidth > 0 ? c.FixedColumnWidth.ToString1() : string.Empty, () => c.FixedColumnWidth);
        btnAutoEditToUpper.SetChecked(() => c.AfterEditDoUCase);
        btnAutoEditKleineFehler.SetChecked(() => c.AfterEditAutoCorrect);
        txbJoker.Set(() => c.AutoFilterJoker);
        txbUeberschift1.Set(() => c.CaptionGroup1);
        txbUeberschift2.Set(() => c.CaptionGroup2);
        txbUeberschift3.Set(() => c.CaptionGroup3);
        txbSpaltenbild.Set(() => c.CaptionBitmapCode);
        chkSaveContent.SetChecked(() => c.SaveContent);
        txbAuswaehlbareWerte.Set(string.Join('\r', c.DropDownItems), () => c.DropDownItems);
        txbAutoReplace.Set(string.Join('\r', c.AfterEditAutoReplace), () => c.AfterEditAutoReplace);
        txbRegex.Set(() => c.RegexCheck);
        txbTags.Set(string.Join('\r', c.ColumnTags), () => c.ColumnTags);
        lbxCellEditor.Check(c.PermissionGroupsChangeCell, true);
        txbAllowedChars.Set(c.AllowedChars.EncodeControlChars(), () => c.AllowedChars);
        tbxMaxTextLineLength.Set(() => c.MaxTextLineLength);
        tbxMaxTextLength.Set(() => c.MaxTextLength);
        btnOtherValuesToo.SetChecked(() => c.ShowValuesOfOtherCellsInDropdown);
        btnIgnoreLock.SetChecked(() => c.EditAllowedDespiteLock);
        txbAdminInfo.Set(c.AdminInfo.Replace("<br>", "\r", RegexOptions.IgnoreCase), () => c.AdminInfo);
        txbQuickinfo.Set(c.QuickInfo.Replace("<br>", "\r", RegexOptions.IgnoreCase), () => c.QuickInfo);
        cbxLinkedTable.Set(() => c.LinkedTableTableName);
        txbAutoRemove.Set(c.ForbiddenChars.EncodeControlChars(), () => c.ForbiddenChars);
        cbxLinkedTable_TextChanged(cbxLinkedTable, System.EventArgs.Empty);
        RefillControlStrategyItems();
        capInfos.Text = ColumnUsage(c);
    }

    /// <summary>
    /// Schreibt die Dialogwerte zurück in die Spalte.
    /// Liefert leer bei Erfolg, sonst den Grund, warum das Zurückschreiben nicht möglich war.
    /// </summary>
    private string Column_DatenZurückschreiben() {
        if (TableViewForm.EditableErrorMessage((InputItem as ColumnItem)?.Table, null)) { return "Die Tabelle ist momentan nicht editierbar."; }

        if (InputItem is not ColumnItem { IsDisposed: false } c) { return "Die Spalte wurde verworfen."; }
        if (IsClosed) { return "Das Fenster wurde bereits geschlossen."; }

        if (c.ColumNameAllowed(txbName.Text)) {
            c.KeyName = txbName.Text;
        }

        c.Caption = txbCaption.Text.Replace("\r\n", "\r").Trim().Trim("\r").Trim();
        c.QuickInfo = txbQuickinfo.Text.Replace("\r", "<br>");
        c.AdminInfo = txbAdminInfo.Text.Replace("\r", "<br>");
        c.BackColor = QuickImage.Get(btnBackColor.ImageCode).ChangeGreenTo ?? Color.White;
        c.ForeColor = QuickImage.Get(btnTextColor.ImageCode).ChangeGreenTo ?? Color.White;
        c.LineStyleLeft = (ColumnLineStyle)IntParse(cbxRandLinks.Text);
        c.LineStyleRight = (ColumnLineStyle)IntParse(cbxRandRechts.Text);
        c.RelationType = (RelationType)IntParse(cbxRelationType.Text);
        c.MultiLine = chkMultiline.Checked;
        c.IsFirst = chkIsFirst.Checked;
        c.IsKeyColumn = chkIsKeyColumn.Checked;
        c.Relationship_to_First = chkRelation.Checked;
        c.AfterEditQuickSortRemoveDouble = btnAutoEditAutoSort.Checked;
        if (txbRunden.Text.IsLong()) {
            var zahl = Math.Clamp(IntParse(txbRunden.Text), -1, 7);
            c.AfterEditRound = zahl;
        } else {
            c.AfterEditRound = -1;
        }

        if (txbFixedColumnWidth.Text.IsLong()) {
            var zahl = Math.Max(IntParse(txbFixedColumnWidth.Text), 0);
            c.FixedColumnWidth = zahl;
        } else {
            c.FixedColumnWidth = 0;
        }

        c.AfterEditDoUCase = btnAutoEditToUpper.Checked;
        c.AfterEditAutoCorrect = btnAutoEditKleineFehler.Checked;
        c.SaveContent = chkSaveContent.Checked;
        var tmpf = FilterOptions.None;
        if (btnAutoFilterMoeglich.Checked) { tmpf |= FilterOptions.Enabled; }
        if (btnAutoFilterTXTErlaubt.Checked) { tmpf |= FilterOptions.TextFilterEnabled; }
        if (btnAutoFilterErweitertErlaubt.Checked) { tmpf |= FilterOptions.ExtendedFilterEnabled; }
        if (chkFilterOnlyOr.Checked) { tmpf |= FilterOptions.OnlyOrAllowed; }
        if (chkFilterOnlyAND.Checked) { tmpf |= FilterOptions.OnlyAndAllowed; }
        c.FilterOptions = tmpf;
        c.IgnoreAtRowFilter = btnZeilenFilterIgnorieren.Checked;
        c.PermissionGroupsChangeCell = new(lbxCellEditor.Checked);
        c.DropDownItems = txbAuswaehlbareWerte.Text.SplitAndCutByCr().SortedDistinctList().AsReadOnly();
        c.AfterEditAutoReplace = new(txbAutoReplace.Text.SplitAndCutByCr());

        c.AutoFilterJoker = txbJoker.Text;
        c.CaptionGroup1 = txbUeberschift1.Text;
        c.CaptionGroup2 = txbUeberschift2.Text;
        c.CaptionGroup3 = txbUeberschift3.Text;
        c.CaptionBitmapCode = txbSpaltenbild.Text;
        c.ColumnTags = txbTags.Text;
        c.RegexCheck = txbRegex.Text;
        c.ControlStrategy = cbxControlStrategy.Text;
        c.ControlStrategyParameter = _strategyOptions?.ControlStrategyParameter ?? new JsonObject();
        c.EditableWithTextInput = btnEditableStandard.Checked;
        c.MinTextLength = Math.Max(0, IntParse(tbxMinTextLength.Text));
        c.SimilarityWeight = txbSimilarityWeight.Text.IsDouble() ? Math.Clamp(FloatParse(txbSimilarityWeight.Text), 0f, 2f) : 1f;
        c.ShowValuesOfOtherCellsInDropdown = btnOtherValuesToo.Checked;
        c.EditAllowedDespiteLock = btnIgnoreLock.Checked;
        c.AllowedChars = txbAllowedChars.Text.DecodeControlChars();
        c.MaxTextLineLength = IntParse(tbxMaxTextLineLength.Text);
        c.MaxTextLength = IntParse(tbxMaxTextLength.Text);
        c.LinkedTableTableName = cbxLinkedTable.Text;
        c.ColumnKeyOfLinkedTable = cbxTargetColumn.Text;
        c.Align = (AlignmentHorizontal)IntParse(cbxAlign.Text);
        c.BackgroundStyle = (ColumnBackgroundStyle)LongParse(cbxBackground.Text);
        c.AdditionalFormatCheck = (AdditionalCheck)IntParse(cbxAdditionalCheck.Text);
        c.ScriptType = (ScriptType)IntParse(cbxScriptType.Text);
        c.DoOpticalTranslation = (TranslationType)IntParse(cbxTranslate.Text);
        c.DefaultRenderer = cbxRenderer.Text;
        c.RendererSettings = _renderer?.ParseableItems().FinishParseable() ?? string.Empty;
        c.SortType = (SortierTyp)IntParse(cbxSort.Text);
        c.ForbiddenChars = txbAutoRemove.Text.DecodeControlChars();

        if (c.RelationType == RelationType.None) {
            c.LinkedTableTableName = string.Empty;
            c.ColumnKeyOfLinkedTable = string.Empty;
        }

        c.Invalidate_ColumAndContent(true);
        GetLinkedCellFilter();

        c.Repair();

        //cbxRenderer.Text = string.Empty;
        return string.Empty;
    }

    private TextListItem CreateSolution(string text, Action action, params Control[]? focusControls) {
        var item = ItemOf(text, text, QuickImage.Get(ImageCode.Häkchen, 16), false, true, string.Empty);

        Action combinedAction = () => {
            action.Invoke();
            if (focusControls is not null && focusControls.Length > 0) {
                OpenTabAndFocusControl(focusControls[0]);
            }
        };

        item.LeftClickExecute = (sender, e) => combinedAction();

        return item;
    }

    /// <summary>
    /// Baut die benutzerdefinierten Farben des Farbauswahl-Dialogs neu:
    /// Bei jedem Öffnen werden die Hintergrund- bzw. Textfarben aller Nicht-Systemspalten
    /// der Tabelle frisch aufgenommen; alte Einträge werden verworfen.
    /// Format: COLORREF (0x00BBGGRR), maximal 16 Einträge (Dialog-Grenze).
    /// </summary>
    private int[] CustomColors(bool hintergrundFarben) {
        List<int> ergebnis = [];

        if (InputItem is ColumnItem { IsDisposed: false } c && c.Table is { IsDisposed: false } tb) {
            foreach (var thisColumn in tb.Column) {
                if (!thisColumn.IsSystemColumn()) {
                    var farbe = hintergrundFarben ? thisColumn.BackColor : thisColumn.ForeColor;

                    if (farbe.IsEmpty) { continue; }

                    var cr = farbe.R | (farbe.G << 8) | (farbe.B << 16);
                    if (!ergebnis.Contains(cr)) { ergebnis.Add(cr); }
                }
            }
        }

        return [.. ergebnis.Take(16)];
    }

    private List<ListItem> GenerateSolutions(string fehler) {
        var solutions = new List<ListItem>();

        //if (fehler == ColumnKeyInvalid) {
        //    solutions.Add(CreateSolution("Anderen Spaltennamen (Schlüssel) eingeben", () => txbName.Text = (InputItem as ColumnItem)?.KeyName ?? string.Empty, txbName));
        //}

        if (fehler == CellSizeTooSmall) {
            solutions.Add(CreateSolution("Zellengröße anpassen", () => tbxMaxTextLength.Text = ((InputItem as ColumnItem)?.MaxTextLineLength ?? 64).ToString(CultureInfo.InvariantCulture), tbxMaxTextLength));
        }

        if (fehler == ChapterColumnMultilineWithRepeat) {
            solutions.Add(CreateSolution("Mehrzeilig deaktivieren", () => chkMultiline.Checked = false, chkMultiline));
        }

        if (fehler == CellSizeTooLarge) {
            solutions.Add(CreateSolution("Zellengröße auf 4000 setzen", () => tbxMaxTextLength.Text = "4000", tbxMaxTextLength));
        }

        if (fehler == MaxLengthTooLarge) {
            solutions.Add(CreateSolution("Maximallänge auf 4000 setzen", () => tbxMaxTextLineLength.Text = "4000", tbxMaxTextLineLength));
        }

        if (fehler == MinLengthGreaterThanMax) {
            solutions.Add(CreateSolution("Minimallänge auf 0 setzen", () => tbxMinTextLength.Text = "0", tbxMinTextLength));
            solutions.Add(CreateSolution("Maximallänge auf 4000 setzen", () => tbxMaxTextLineLength.Text = "4000", tbxMaxTextLineLength));
        }

        //if (fehler == CaptionMissing) {
        //    solutions.Add(CreateSolution("Beschriftung eingeben", () => txbCaption.Text = Column?.Caption ?? string.Empty, txbCaption));
        //}

        if (fehler is ScriptTypeUndefined or LinkedCellScriptInvalid or ListElementNameInvalid or ListElementNameLeadingZero or ListElementNameAlreadyUsed) {
            solutions.Add(CreateSolution("Skript-Typ auf 'Nicht vorhanden' setzen", () => cbxScriptType.Text = ((int)ScriptType.Nicht_vorhanden).ToString1(), cbxScriptType));
        }

        if (fehler is KeyColumnScriptReadonly or
                      ChunkScriptReadonly or
                      UniqueColumnScriptReadonly) {
            solutions.Add(CreateSolution("Skript-Typ auf 'String Readonly' setzen", () => cbxScriptType.Text = ((int)ScriptType.String_Readonly).ToString1(), cbxScriptType));
        }

        if (fehler == RendererMissing) {
            solutions.Add(CreateSolution("Einzeiligen-Renderer setzen", () => cbxRenderer.Text = TextOneLineRenderer.ClassId, cbxRenderer));
            solutions.Add(CreateSolution("Mehrzeiligen-Renderer setzen", () => cbxRenderer.Text = ImageAndTextRenderer.ClassId, cbxRenderer));
        }

        if (fehler is LinkedTableMissing
                   or CircularReference
                   or LinkedCellScriptInvalid
                   or ChunkNoRelation
                   or FirstColumnNoRelation
                   or KeyColumnNoRowRelation) {
            solutions.Add(CreateSolution("Verbindung zu anderer Tabelle entfernen", () => { cbxLinkedTable.Text = string.Empty; cbxRelationType.Text = ((int)RelationType.None).ToString1(); }, cbxLinkedTable));
        }

        if (fehler == LinkedKeyColumnMissing) {
            solutions.Add(CreateSolution("Verknüpfte Spalte auswählen", () => { }, cbxTargetColumn));
        }

        if (fehler == NoLinkedFilterDefined) {
            solutions.Add(CreateSolution("Filter definieren", () => { }, tblFilterliste));
        }

        if (fehler == LinkedCellCombinationNeedsUniqueDefinition) {
            solutions.Add(CreateSolution("Fehlende Unique-Definition im Tabellenkopf anlegen", () => (InputItem as ColumnItem)?.CreateLinkedCellUniqueDefinition()));
        }

        if (fehler is RelationRequiresMultiline or SortOnlyMultiline) {
            solutions.Add(CreateSolution("Mehrzeilig aktivieren", () => chkMultiline.Checked = true, chkMultiline));
        }

        if (fehler == SortOnlyMultiline) {
            solutions.Add(CreateSolution("'Mehrzeilige Einträge sortieren' deaktivieren", () => btnAutoEditAutoSort.Checked = false, btnAutoEditAutoSort));
        }

        if (fehler == RelationRequiresMultiline) {
            solutions.Add(CreateSolution("'Mit erster Spalte abgleichen' deaktivieren", () => chkRelation.Checked = false, chkRelation));
        }

        if (fehler == SingleLineNeedsCrLfForbidden) {
            solutions.Add(CreateSolution("Zeilenumbrüche zu verbotenen Zeichen hinzufügen", () => txbAutoRemove.Text += "\\r\\n", txbAutoRemove));
            solutions.Add(CreateSolution("Mehrzeilig aktivieren", () => chkMultiline.Checked = true, chkMultiline));
        }

        if (fehler == MultilineButCrForbidden) {
            solutions.Add(CreateSolution("\\r aus verbotenen Zeichen entfernen", () => txbAutoRemove.Text = txbAutoRemove.Text.DecodeControlChars().Replace("\r", string.Empty).EncodeControlChars(), txbAutoRemove));
        }

        if (fehler is MultilineButCrForbidden or NoMultilineAllowed or UniqueColumnNoMultiline) {
            solutions.Add(CreateSolution("Mehrzeilig deaktivieren", () => chkMultiline.Checked = false, chkMultiline));
        }

        if (fehler == NoMultilineAllowed) {
            // Alle mehrzeiligen Strategien, die laut IsAllowed zur aktuellen Konfiguration passen.
            var textEditable = btnEditableStandard.Checked;
            var mayHave = MayHaveDropdownItems();

            foreach (var thiss in ControlStrategy.AllStrategies.Instances.Where(s => s.SupportsMultiline && s.IsAllowed(textEditable, mayHave)).OrderBy(s => s.ReadableText())) {
                var strategy = thiss;
                solutions.Add(CreateSolution(strategy.ReadableText() + " wählen", () => cbxControlStrategy.Text = strategy.KeyName, cbxControlStrategy));
            }
        }

        if (fehler == FixedWidthRequired) {
            solutions.Add(CreateSolution("Feste Spaltenbreite setzen", () => txbFixedColumnWidth.Text = "100", txbFixedColumnWidth));
        }

        if (fehler is MustIgnoreRowFilter
                   or ChunkMustIgnoreRowFilter) {
            solutions.Add(CreateSolution("Bei Zeilenfiltern ignorieren", () => btnZeilenFilterIgnorieren.Checked = true, btnZeilenFilterIgnorieren));
        }

        if (fehler is ChunkMustSaveContent
                   or FirstColumnMustSaveContent
                   or KeyColumnMustSaveContent
                   or RelationMustSaveContent) {
            solutions.Add(CreateSolution("Inhalt speichern aktivieren", () => chkSaveContent.Checked = true, chkSaveContent));
        }

        if (fehler == ChunkExtendedFilterInvalid) {
            solutions.Add(CreateSolution("Erweiterte AutoFilter deaktivieren", () => btnAutoFilterErweitertErlaubt.Checked = false, btnAutoFilterErweitertErlaubt));
        }

        if (fehler == NoDropdownItems) {
            solutions.Add(CreateSolution("Werte anderer Zellen anzeigen", () => btnOtherValuesToo.Checked = true, btnOtherValuesToo));
        }

        if (fehler is DropdownNotSelectedAddAll
                   or DropdownNotSelectedItems) {
            // Alle Strategien mit Auswahlliste, die laut IsAllowed zur aktuellen Konfiguration passen.
            var textEditable = btnEditableStandard.Checked;
            var mayHave = MayHaveDropdownItems();

            foreach (var thiss in ControlStrategy.AllStrategies.Instances.Where(s => s.SupportsSuggestions && s.IsAllowed(textEditable, mayHave)).OrderBy(s => s.ReadableText())) {
                var strategy = thiss;
                solutions.Add(CreateSolution(strategy.ReadableText() + " wählen", () => cbxControlStrategy.Text = strategy.KeyName, cbxControlStrategy));
            }

            solutions.Add(CreateSolution("Dropdown-Einstellungen zurücksetzen", () => {
                btnOtherValuesToo.Checked = false;
                tbxMinTextLength.Text = "0";
                txbAuswaehlbareWerte.Text = string.Empty;
            }, txbAuswaehlbareWerte));
        }

        if (fehler == RemoveEditPermissions) {
            solutions.Add(CreateSolution("Berechtigungen entfernen", lbxCellEditor.UncheckAll, lbxCellEditor));
        }

        if (fehler == NewValuesNeedMethod) {
            solutions.Add(CreateSolution("Eingabe neuer Werte deaktivieren", () => btnEditableStandard.Checked = false, btnEditableStandard));
            solutions.Add(CreateSolution("Textfeld als Bearbeitungsmethode wählen", () => cbxControlStrategy.Text = TextBoxControlStrategy.ClassId, cbxControlStrategy));
        }

        if (fehler == FilterCombinationInvalid) {
            solutions.Add(CreateSolution("Filter zurücksetzen", () => {
                btnAutoFilterMoeglich.Checked = true;
                btnAutoFilterTXTErlaubt.Checked = true;
                btnAutoFilterErweitertErlaubt.Checked = true;
                chkFilterOnlyOr.Checked = false;
                chkFilterOnlyAND.Checked = false;
            }, btnAutoFilterMoeglich));
        }

        if (fehler is FirstColumnNoRelation
                   or ValueRequiredMissingFirst
                   or EmptyNotAllowed) {
            solutions.Add(CreateSolution("Nicht als 'Erste Spalte' markieren", () => chkIsFirst.Checked = false, chkIsFirst));
        }

        if (fehler == KeyColumnScriptReadonly) {
            solutions.Add(CreateSolution("Nicht als 'Schlüsselspalte' markieren", () => chkIsKeyColumn.Checked = false, chkIsKeyColumn));
        }

        if (fehler is ValueRequiredMissingFirst
                   or ValueRequiredMissingScript) {
            solutions.Add(CreateSolution("Wert erforderlich aktivieren (mind. 1 Zeichen)", () => tbxMinTextLength.Text = "1", tbxMinTextLength));
        }

        if (fehler == ValueRequiredMissingScript) {
            solutions.Add(CreateSolution("Skript-Typ auf 'String' ändern", () => cbxScriptType.Text = ((int)ScriptType.String).ToString1(), cbxScriptType));
        }

        if (fehler == EmptyNotAllowed) {
            solutions.Add(CreateSolution("'Wert erforderlich' deaktivieren (0 Zeichen)", () => tbxMinTextLength.Text = "0", tbxMinTextLength));
        }

        if (fehler == AllowedAndForbiddenOverlap) {
            solutions.Add(CreateSolution("Konfliktzeichen aus Erlaubt entfernen", () => {
                var conflict = string.Concat(txbAllowedChars.Text.Intersect(txbAutoRemove.Text));
                if (conflict is { Length: > 0 }) { txbAllowedChars.Text = txbAllowedChars.Text.RemoveChars(conflict); }
            }, txbAllowedChars));
            solutions.Add(CreateSolution("Konfliktzeichen aus Verboten entfernen", () => {
                var conflict = string.Concat(txbAllowedChars.Text.Intersect(txbAutoRemove.Text));
                if (conflict is { Length: > 0 }) { txbAutoRemove.Text = txbAutoRemove.Text.RemoveChars(conflict); }
            }, txbAutoRemove));
        }

        return solutions;
    }

    private void GeneratFilterListe() {
        if (InputItem is not ColumnItem c) { return; }
        if (IsDisposed || c.Table is not { IsDisposed: false } tb2) { return; }

        c.LinkedTableTableName = cbxLinkedTable.Text;

        var linkedTb = c.LinkedTable;

        if (linkedTb is null || tblFilterliste.Table is not null) { tblFilterliste.Table = null; }

        if (tblFilterliste.Table is not null &&
            !string.Equals(tblFilterliste.Table.Tags.TagGet("Filename").FileNameWithoutSuffix(), linkedTb?.KeyName, StringComparison.OrdinalIgnoreCase)) {
            tblFilterliste.Table = null;
        }

        if (linkedTb is null) { return; }

        if (tblFilterliste.Table is null) {
            var tb = Table.Get();
            //tb.Column.Add("count", "count", ColumnFormat.IntegerPositive);
            var spn = tb.Column.Add("SpalteName", "Spalte-Name", TextOneLineColumnFormat.Instance);
            if (spn is not { IsDisposed: false }) { return; }
            spn.IsFirst = true;
            var vis = tb.Column.Add("visible", "visible", BitColumnFormat.Instance);
            if (vis is not { IsDisposed: false }) { return; }
            var sp = tb.Column.Add("Spalte", "Spalte", SystemnameColumnFormat.Instance);
            if (sp is not { IsDisposed: false }) { return; }

            var info = tb.Column.Add("info", "Info", ImageAndTextColumnFormat.Instance);
            if (info is not { IsDisposed: false }) { return; }

            sp.Align = AlignmentHorizontal.Rechts;

            var b = tb.Column.Add("Such", "Suchtext", TextOneLineColumnFormat.Instance);
            if (b is not { IsDisposed: false }) { return; }

            // Nur die Such-Spalte bleibt editierbar; alle anderen Spalten sind reine Anzeigen.
            tb.Column.DisableAllEditing();

            b.QuickInfo = "<b>Entweder</b> ~Spaltenname~<br><b>oder</b> fester Text zum Suchen<br>Mischen wird nicht unterstützt.";
            b.MultiLine = false;
            b.EditableWithTextInput = true;
            b.ControlStrategy = ComboBoxControlStrategy.ClassId;
            b.PermissionGroupsChangeCell = new([Everybody]);
            b.MinTextLength = 1;

            var dd = b.DropDownItems.Clone();
            var or = new List<string>();

            foreach (var thisColumn in tb2.Column) {
                if (thisColumn.CanBeCheckedByRules() && !thisColumn.MultiLine) {
                    dd.Add("~" + thisColumn.KeyName.ToUpperInvariant() + "~");
                    or.Add("~" + thisColumn.KeyName.ToUpperInvariant() + "~|[Spalte: " + thisColumn.ReadableText() + "]");
                }
            }

            b.DropDownItems = dd.AsReadOnly();

            b.DefaultRenderer = ImageAndTextRenderer.ClassId;

            var s = new ImageAndTextRenderer {
                Text_ersetzen = new(or)
            };
            b.RendererSettings = s.ReadableText();

            tb.Repair();

            // Systempfad (Neuaufbau der Verknüpfungs-Tabelle): ereignisstumm.
            tb.ColumnArrangements.EventSuppressor.Suppress();
            try {
                if (tb.ColumnArrangements.Count > 1 && tb.ColumnArrangements[1] is { } ansicht1) {
                    ansicht1.Add(new ColumnViewItem(sp), null, ChangeFlags.None);
                    ansicht1.Add(new ColumnViewItem(b), null, ChangeFlags.None);
                    ansicht1.Add(new ColumnViewItem(info), null, ChangeFlags.None);
                }
            } finally {
                _ = tb.ColumnArrangements.EventSuppressor.Resume();
            }

            tb.SortDefinition?.Update(new RowSortDefinition(tb, sp, false), "Sortierung nach der verknüpften Spalte");
            tblFilterliste.Table = tb;
            //tblFilterliste.Arrangement = 1;

            var t = tb.Tags.Clone();
            t.TagSet("Filename", linkedTb.KeyName);
            tb.Tags = t.AsReadOnly();

            tblFilterliste.FilterFix.Add(new FilterItem(vis, FilterType.Istgleich, "+"));
        }

        linkedTb.Repair(); // Dass ja die 0 Ansicht stimmt

        var columnFromLinkedTb = linkedTb.Column[cbxTargetColumn.Text];

        foreach (var col in linkedTb.Column) {
            var r = tblFilterliste.Table?.Row.ByFirstColumn(col.KeyName) ?? tblFilterliste.Table?.Row.Add(col.KeyName, "Neue Spalte");

            if (r is not null) {
                r.CellSet("Spalte", col.ReadableText() + " = ", string.Empty);
                r.CellSet("SpalteName", col.KeyName, string.Empty);

                if (col != columnFromLinkedTb && col.RelationType == RelationType.None && !col.IsSystemColumn()) {
                    r.CellSet("visible", true, string.Empty);
                } else {
                    r.CellSet("visible", false, string.Empty);
                }

                if (col == col.Table?.Column.ChunkValueColumn || col.IsInUniqueDefinition) {
                    r.CellSet("info", "Warnung", string.Empty);
                } else {
                    r.CellSet("info", string.Empty, string.Empty);
                }
            }
        }

        SetLinkedCellFilter();
    }

    /// <summary>
    /// Holt die Werte aus tblFilterliste und schreibt sie in _Column.LinkedCellFilter
    /// Hat tblFilterliste keine Tabelle, bleibt die Variable _Column.LinkedCellFilter unverändert
    /// </summary>
    private void GetLinkedCellFilter() {
        if (IsDisposed || tblFilterliste.Table is not { IsDisposed: false } tb) { return; }
        if (InputItem is not ColumnItem c) { return; }
        if (c.Table is not { IsDisposed: false }) { return; }

        var nf = new List<string>();
        foreach (var thisr in tb.Row) {
            if (thisr.CellGetBoolean("visible") && !string.IsNullOrEmpty(thisr.CellGetString("such"))) {
                nf.Add(thisr.CellGetString("spaltename") + "|=|" + thisr.CellGetString("Such").ToNonCritical());
            }
        }

        c.LinkedCellFilter = nf.AsReadOnly();
    }

    /// <summary>
    /// Holt die Werte aus _Column.LinkedCellFilter und schreibt sie in tblFilterliste
    ///Leer evtl. Werte aus tblFilterliste
    /// </summary>
    private void lstStyles_ItemClicked(object sender, EventArgs.ListItemEventArgs e) {
        var chf = ColumnFormat.AllFormats.Instances.FirstOrDefault(f => f.KeyName == e.Item.KeyName);
        if (chf is null) { return; }

        if (!AllOk()) { return; }
        if (InputItem is not ColumnItem c) { return; }
        c.GetStyleFrom(chf);
        Column_DatenAuslesen();
    }

    /// <summary>
    /// True, wenn die Spalte aktuell Dropdown-Items haben kann: explizite Items,
    /// Werte anderer Zellen oder eine verknüpfte Tabelle mit Dropdown-Werten.
    /// </summary>
    private bool MayHaveDropdownItems() {
        if (cbxRelationType.Text == ((int)RelationType.DropDownValues).ToString1()) { return true; }
        if (btnOtherValuesToo.Checked) { return true; }

        foreach (var thisItem in txbAuswaehlbareWerte.Text.SplitAndCutByCr()) {
            if (!string.IsNullOrWhiteSpace(thisItem)) { return true; }
        }
        return false;
    }

    private void OpenTabAndFocusControl(Control? control) {
        if (control is null) { return; }

        var parentTab = FindParentTabPage(control);
        if (parentTab is not null) {
            tabControl.SelectedTab = parentTab;
        }
        control.Focus();
    }

    /// <summary>
    /// Baut die Items der Strategy-ComboBox neu. Bei mehrzeiligen Spalten
    /// werden nur Strategien angeboten, die Multiline unterstützen.
    /// Der aktuelle Text bleibt erhalten.
    /// </summary>
    private void RefillControlStrategyItems() {
        cbxControlStrategy.ItemClear();

        var multiline = InputItem is ColumnItem { IsDisposed: false, MultiLine: true };

        foreach (var thiss in ControlStrategy.AllStrategies.Instances.Where(s => !s.IsSpecial && !s.IsCommandButton && (!multiline || s.SupportsMultiline))) {
            // Prototypen sind nie konfiguriert — deren Konfigurationsfehler gehören nicht in die Auswahlliste.
            cbxControlStrategy.ItemAdd(new ReadableListItem(thiss, true, string.Empty) { ShowError = false });
        }
    }

    private void SetLinkedCellFilter() {
        if (IsDisposed || tblFilterliste.Table is not { IsDisposed: false } tb) { return; }
        if (InputItem is not ColumnItem { IsDisposed: false } c) { return; }

        foreach (var thisr in tb.Row) {
            thisr.CellSet("Such", string.Empty, string.Empty);
        }

        if (tb.Column["SpalteName"] is not { IsDisposed: false } sc) { return; }

        foreach (var thisFi in c.LinkedCellFilter) {
            var x = thisFi.SplitBy("|");

            if (x.Length == 3) {
                var r = tb.Row.ByFilter(new FilterItem(sc, FilterType.Istgleich_GroßKleinEgal, x[0]));

                if (r?.CellGetBoolean("Visible") == true) {
                    r.CellSet("Such", x[2].FromNonCritical(), string.Empty);
                }
            }
        }
    }

    private void tabControl_SelectedIndexChanged(object sender, System.EventArgs e) {
        if (IsDisposed || (InputItem as ColumnItem)?.Table is not { IsDisposed: false } tb) { return; }

        if (tabControl.SelectedTab == tabSpaltenVerlinkung && cbxLinkedTable.ItemCount == 0) {
            var l = Table.AllAvailableTables();

            foreach (var thisString in l) {
                if (!string.Equals(thisString.FileNameWithoutSuffix(), tb.KeyName, StringComparison.OrdinalIgnoreCase)) { cbxLinkedTable.ItemAdd(ItemOf(thisString.FileNameWithoutSuffix(), thisString)); }
            }
        }
    }

    #endregion
}
