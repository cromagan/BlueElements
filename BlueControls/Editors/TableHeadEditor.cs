// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.Controls;
using BlueControls.Editoren;
using BlueControls.EventArgs;
using BlueScript.ScriptVariables;
using BlueTable.ClassesStatic;
using BlueTable.EventArgs;
using BlueTable.Interfaces;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using SpellDictionary = BlueControls.ClassesStatic.Dictionary;

namespace BlueControls.BlueTableDialogs;

public sealed partial class TableHeadEditor : FormWithStatusBar, IHasTable, IIsEditor {

    #region Fields

    private bool _frmHeadEditorFormClosingIsin;

    /// <summary>
    /// Übernommener Schlüssel der Chunk-Spalte (leer = 'Ohne').
    /// </summary>
    private string _chunkSpalteAktuell = string.Empty;

    private bool _writeAccessLost;

    /// <summary>
    /// Schutz gegen Re-Entrancy: Der Aufräumen-Lauf pumpt die Meldungsschleife und könnte
    /// sonst verschachtelt ein zweites Mal gestartet werden.
    /// </summary>
    private bool _uniqueCleanupRunning;

    #endregion

    #region Constructors

    public TableHeadEditor() {
        // Dieser Aufruf ist für den Windows Form-Designer erforderlich.
        InitializeComponent();
        Table = null;
    }

    #endregion

    #region Properties

    public Type? EditorFor => null;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public object? InputItem {
        get => Table;
        set => Table = value as Table;
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public EditorMode Mode { get; set; } = EditorMode.EditItem;
    public EditorMode SupportedModes => EditorMode.EditItem;

    public Table? Table {
        get;
        private set {
            if (IsDisposed || (value?.IsDisposed ?? true)) { value = null; }
            if (value == field) { return; }

            field?.Disposed -= _table_Disposed;
            field?.WriteAccessChanged -= _table_WriteAccessChanged;
            field = value;

            field?.Disposed += _table_Disposed;
            field?.WriteAccessChanged += _table_WriteAccessChanged;
        }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool UndoDone { get; set; }

    #endregion

    #region Methods

    public object? CreateNewItem() => null;

    protected override void OnFormClosing(FormClosingEventArgs e) {
        if (_frmHeadEditorFormClosingIsin) { e.Cancel = true; return; }
        _frmHeadEditorFormClosingIsin = true;
        try {
            base.OnFormClosing(e);
            if (e.Cancel || IsDisposed || Table is not { IsDisposed: false }) { return; }
            if (!_writeAccessLost && !WriteInfosBack()) {
                e.Cancel = !_writeAccessLost && Table is { IsDisposed: false, ReadOnly: false, IsFreezed: false };
                if (e.Cancel) { return; }
            }
            Table = null;
        } finally {
            _frmHeadEditorFormClosingIsin = false;
        }
    }

    protected override void OnLoad(System.EventArgs e) {
        base.OnLoad(e);

        if (IsDisposed || Table is not { IsDisposed: false } tb) { return; }

        PermissionGroups_NewRow.ItemClear();
        PermissionGroups_NewRow.Suggestions.Clear();
        PermissionGroups_NewRow.ItemAddRange(TableView.Permission_AllUsed(false));
        PermissionGroups_NewRow.Check(tb.PermissionGroupsNewRow, true);

        lbxTableAdmin.ItemClear();

        // GlobalShowPass lebt in der Datei-Verwaltung (standardisierter Kopf-Wert Password).
        txbKennwort.Set(tb.GlobalShowPass, () => tb.GlobalShowPass);

        FillChunkSpalten(tb);
        _chunkSpalteAktuell = tb.Column.ChunkValueColumn?.KeyName ?? string.Empty;
        cbxChunkSpalte.Text = _chunkSpalteAktuell;

        rowSortDefinitionEditor.InputItem = tb.SortDefinition;

        txbTags.Set(string.Join('\r', tb.Tags), () => tb.Tags);

        txbCaption.Set(() => tb.Caption);
        txbAssetFolder.Set(() => tb.AssetFolder);
        txbSymbolFolder.Set(() => tb.SymbolFolder);
        txbStandardFormulaFile.Set(() => tb.StandardFormulaFile);
        txbZeilenQuickInfo.Set(tb.RowQuickInfo.Replace("<br>", "\r"), () => tb.RowQuickInfo);
        txbZeilenQuickInfo.SuggestionPosition = SuggestionPosition.ContextMenuOnly;
        txbZeilenQuickInfo.Suggestions = tb.Column.Where(c => !c.IsDisposed).Select(c => $"~{c.KeyName}~").ToList().AsReadOnly();

        lbxTableAdmin.Suggestions.Clear();
        lbxTableAdmin.ItemAddRange(TableView.Permission_AllUsed(false));
        lbxTableAdmin.Check(tb.TableAdmin, true);

        lbxCliRights.ItemClear();
        lbxCliRights.ItemAddRange(
        [
            ItemOf("Zeile erstellen", CliRights.AddRow, false, "Zeile erstellen"),
            ItemOf("Zeile löschen", CliRights.DeleteRow, false, "Zeile löschen"),
            ItemOf("Zeilen verschieben", CliRights.MoveRows, false, "Zeilen verschieben"),
            ItemOf("Alle Zellwerte ändern", CliRights.ChangeAllCellValues, false, "Jede Spalte ist per Kommandozeile änderbar"),
            ItemOf("Freigegebene Zellwerte ändern", CliRights.ChangePermittedCellValues, false, "Nur Spalten, die die Kommandozeile per Spalten-Recht (#CLI oder #User: <CLI-Name>) freigeben"),
            ItemOf("Zeilenlock setzen", CliRights.LockRow, false, "Zeilenlock setzen"),
            ItemOf("Zeilenlock entfernen", CliRights.RemoveRowLock, false, "Zeilenlock entfernen"),
            ItemOf("Skript ändern", CliRights.EditScript, false, "Skript ändern"),
            ItemOf("Skript ausführen", CliRights.ExecuteScript, false, "Skript ausführen"),
            ItemOf("Spalte erstellen", CliRights.AddColumn, false, "Spalte erstellen"),
            ItemOf("Spalte löschen", CliRights.DeleteColumn, false, "Spalte löschen"),
            ItemOf("Spaltenanordnung ändern", CliRights.ChangeColumnArrangement, false, "Spaltenanordnung ändern"),
            ItemOf("Tabellenkopf ändern", CliRights.EditTableHead, false, "Tabellenkopf ändern"),
            ItemOf("Spaltenkopf ändern", CliRights.EditColumnHead, false, "Spaltenkopf ändern (QuickInfo, Admin-Info)")
        ]);
        lbxCliRights.Check(tb.CliRights, true);

        variableEditor.InputItem = Table?.Variables;

        uniqueValueDefinitionEditor.Table = Table;
        lstUniqueValues.Editor = uniqueValueDefinitionEditor;
        lstUniqueValues.InputItem = Table?.UniqueValues;

        rowAutoDeleteEditor.InputItem = tb.RowAutoDelete;

        txbDictionary.Set(string.Join('\r', tb.DictionaryWords), () => tb.DictionaryWords);

        GenerateInfoText();
    }

    private static List<string> ExtractWordsFromTable(Table tb) {
        var words = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var row in tb.Row) {
            if (row.IsDisposed) { continue; }
            foreach (var column in tb.Column) {
                if (column.IsDisposed || !column.SpellCheckingEnabled) { continue; }
                var cellText = row.CellGetString(column);
                if (string.IsNullOrEmpty(cellText)) { continue; }

                var plainText = column.TextFormatingAllowed ? cellText.HtmlToPlain() : cellText;

                foreach (Match match in WordPatternRegex().Matches(plainText)) {
                    if (match.Length > 1 && !SpellDictionary.ContainsWord(match.Value)) {
                        words.Add(match.Value);
                    }
                }
            }
        }

        return UnknownWords([.. words]);
    }

    /// <summary>
    /// Vergleicht die bestehenden Unique-Definitionen mit der neuen Arbeitskopie.
    /// </summary>
    private static bool UniquesChanged(IEnumerable<UniqueValueDefinition> oldDefinitions, List<UniqueValueDefinition> newDefinitions) {
        HashSet<string> oldKeys = [.. oldDefinitions.Select(x => x.KeyName)];
        HashSet<string> newKeys = [.. newDefinitions.Select(x => x.KeyName)];
        return !oldKeys.SetEquals(newKeys);
    }

    private static List<string> UnknownWords(IEnumerable<string> words) {
        var result = words.Where(w => !SpellDictionary.ContainsWord(w)).ToList();
        result.Sort(StringComparer.OrdinalIgnoreCase);
        return result;
    }

    private void _table_Disposed(object? sender, System.EventArgs e) {
        Table = null;
        Close();
    }

    private void _table_WriteAccessChanged(object? sender, WriteAccessChangedEventArgs e) {
        if (e.IsEditable || _writeAccessLost || IsDisposed) { return; }
        _writeAccessLost = true;
        Notification.Show("Tabellen-Einstellungen werden geschlossen:<br>Schreibrechte fehlen (" + e.Reason + ")", ImageCode.Warnung);
        Close();
    }

    private void btnExtractWords_Click(object sender, System.EventArgs e) {
        if (IsDisposed || Table is not { IsDisposed: false } tb) { return; }

        txbDictionary.Text = string.Join('\r', ExtractWordsFromTable(tb));
    }

    private void btnFormularBearbeiten_Click(object sender, System.EventArgs e) {
        if (IsDisposed || Table is not { IsDisposed: false } tb) { return; }

        if (string.IsNullOrWhiteSpace(txbStandardFormulaFile.Text)) {
            var newFormulaFile = IO.TempFile(tb.AssetFolderWhole(), tb.KeyName, "cfo");
            IO.WriteAllText(newFormulaFile, string.Empty, Win1252, false);
            txbStandardFormulaFile.Text = newFormulaFile;
        }

        using var x = new ConnectedFormulaEditor(txbStandardFormulaFile.Text);

        if (x.IsClosed || x.IsDisposed) { return; }

        x.ShowDialog();
    }

    private void btnLoadAll_Click(object sender, System.EventArgs e) {
        if (Table is not { IsDisposed: false }) { return; }
        Table.LoadTableRows(false, -1);
    }

    private void btnMasterMe_Click(object sender, System.EventArgs e) {
        if (IsDisposed || Table is not { IsDisposed: false } tb) { return; }

        tb.BeSureToBeUpToDate(false);
        tb.MasterMe();
        tb.BeSureToBeUpToDate(false);
        Close();
    }

    private void btnOptimize_Click(object sender, System.EventArgs e) => Table?.Optimize();

    private void btnSkripte_Click(object sender, System.EventArgs e) {
        if (IsDisposed || Table is not { IsDisposed: false } tb) { return; }

        IUniqueWindowExtension.ShowOrCreate<TableScriptEditorForm>(tb);
        //var se = new_TableScriptEditor(db);
        //_ = se.ShowDialog();
    }

    private void btnSpaltenuebersicht_Click(object sender, System.EventArgs e) {
        if (IsDisposed || Table is not { IsDisposed: false } tb) { return; }

        IUniqueWindowExtension.ShowOrCreate<ColumnOverview>(tb);
    }

    private void btnTabellenAnsicht_Click(object sender, System.EventArgs e) {
        if (IsDisposed || Table is not { IsDisposed: false } tb) { return; }

        var c = new TableViewForm(tb, false, true);
        c.ShowDialog();
    }

    private void btnUniqueAufräumen_Click(object sender, System.EventArgs e) {
        if (_uniqueCleanupRunning) { return; }
        if (IsDisposed || Table is not { IsDisposed: false } tb) { return; }

        tb.LoadTableRows(false, -1);

        // Die Arbeitskopie zuerst ins Backend zurückschreiben, damit die
        // Duplikat-Suche die aktuellen (ggf. im Dialog geänderten) Definitionen nutzt.
        // UserCommand (nicht None): Die stumme Variante hinterlässt weder Journal-Satz
        // noch Speicher-Markierung — der bereinigte Stand würde den Neustart nicht
        // überleben.
        _ = tb.UniqueValues.Update(WorkingCopyUniques(), ChangeFlags.UserCommand, "Update aus dem Kopf-Editor");

        // Fortschritt und Abbrechen: Nur dort kann die Reparatur durch
        // Chunk-Zugriffe spürbar dauern.
        var _uniqueProgressbar = Progressbar.Show("Unique-Definitionen aufräumen", tb.Row.Count);
        _uniqueProgressbar?.CancelSupported = true;

        _uniqueCleanupRunning = true;
        try {
            // Trockenlauf zuerst: übergroße Duplikat-Gruppen nur nach Rückfrage reparieren.
            var fortsetzen = RowCollection.RepairUniques(tb, true, 5, true, UniqueRepairProgress, _uniqueProgressbar);

            if (_uniqueProgressbar is { IsCancelRequested: true }) {
                QuickNote.Show(NoteSymbols.Critical, "Abbruch durch Benutzer");
                return;
            }

            if (!fortsetzen) {
                fortsetzen = Forms.MessageBox.Show("Es wurden mehr als 5 gleiche Zeilen innerhalb einer Unique-Definition gefunden.<br>Reparatur fortsetzen?", ImageCode.Warnung, "OK", "Abbrechen") == 0;
            }

            if (fortsetzen) {
                var ok = RowCollection.RepairUniques(tb, false, 5, false, UniqueRepairProgress, _uniqueProgressbar);

                if (_uniqueProgressbar is { IsCancelRequested: true }) {
                    QuickNote.Show(NoteSymbols.Critical, "Abbruch durch Benutzer");
                } else if (!ok) {
                    Forms.MessageBox.Show("Die Reparatur der Duplikate war nicht erfolgreich.<br>Die Zeilen verletzen weiterhin eine Unique-Definition.", ImageCode.Warnung, "OK");
                }
            }
        } finally {
            _uniqueCleanupRunning = false;
            _uniqueProgressbar?.Close();
        }
    }

    /// <summary>
    /// Meldet den Reparatur-Fortschritt an die als Objekt mitgegebene Progressbar;
    /// true = Abbrechen gewählt.
    /// </summary>
    private static bool UniqueRepairProgress(object? state, int processed, int total) {
        if (state is not Progressbar { IsDisposed: false } pg) { return false; }
        pg.Update(processed);
        return pg.IsCancelRequested;
    }

    private void btnUnMaster_Click(object sender, System.EventArgs e) {
        if (IsDisposed || Table is not { IsDisposed: false } tb) { return; }

        tb.BeSureToBeUpToDate(false);
        tb.UnMasterMe();
        tb.BeSureToBeUpToDate(false);
    }

    private void butSystemspaltenErstellen_Click(object sender, System.EventArgs e) {
        if (IsDisposed || Table is not { IsDisposed: false } tb) { return; }

        tb.Column.AddSystem();
        tb.Repair();
    }

    private void cbxChunkSpalte_TextChanged(object sender, System.EventArgs e) {
        if (Table is not { IsDisposed: false }) { return; }
        if (cbxChunkSpalte.Text == _chunkSpalteAktuell) { return; }

        if (Forms.MessageBox.Show(
                "<b><u>Chunk-Spalte ändern?</u></b><br><br>"
                + "Der Wechsel erfolgt zweistufig: Die bisherige Chunk-Spalte wird zuerst auf 'Ohne' gesetzt, wodurch alle Chunks aufgelöst und aufgeräumt werden. "
                + "Erst danach wird die neue Chunk-Spalte gesetzt und alle Zeilen werden neu auf Chunks verteilt.<br><br>"
                + "Die neue Chunk-Spalte wird automatisch angepasst: Mehrzeilig aus, Skript-Typ nur lesend, keine Verknüpfungen, keine Erst- oder Schlüsselspalte, kein Joker, nur einfacher Text-AutoFilter, bei Zeilenfiltern ignorieren, Inhalt speichern.",
                ImageCode.Warnung, "Übernehmen", "Abbrechen") == 0) {
            _chunkSpalteAktuell = cbxChunkSpalte.Text;
            return;
        }

        // Abgebrochen: Die alte Auswahl wiederherstellen (die Rücksetzung löst kein erneutes Nachfragen aus).
        cbxChunkSpalte.Text = _chunkSpalteAktuell;
    }

    /// <summary>
    /// Füllt das Chunk-Spalten-Dropdown: 'Ohne' plus alle Spalten, die als
    /// Chunk-Spalte dienen können. Die erste, verlinkte und System-Spalten
    /// sind nicht wählbar; die aktuelle Chunk-Spalte bleibt im Angebot.
    /// </summary>
    private void FillChunkSpalten(Table tb) {
        cbxChunkSpalte.ItemClear();
        cbxChunkSpalte.ItemAdd(ItemOf("Ohne", string.Empty, null, false, true, string.Empty));

        var chunkColumn = tb.Column.ChunkValueColumn;

        foreach (var column in tb.Column) {
            if (column is not { IsDisposed: false }) { continue; }
            if (column != chunkColumn && (column.IsFirst || column.IsSystemColumn() || column.RelationType != RelationType.None)) { continue; }
            cbxChunkSpalte.ItemAdd(ItemOf(column));
        }
    }

    private void GenerateInfoText() {
        if (IsDisposed || Table is not { IsDisposed: false } tbl) {
            capInfo.Text = "Tabellen-Fehler";
            return;
        }

        var t = "<b>Tabelle:</b> <tab>" + tbl.KeyName + "<br>";
        t += "<b>Zeilen:</b> <tab>" + (tbl.Row.Count - 1) + "<br>";

        // Die Meister-Registrierung führt die Datei-Verwaltung (Journal-Anspruch)
        var masterZeit = tbl.MasterTimeUtc != DateTime.MinValue ? tbl.MasterTimeUtc.ToString5() : string.Empty;
        t += $"<b>Temporärer Master:</b>  <tab>{masterZeit} {tbl.MasterUser} {tbl.MasterMachine}<br>";

        t += "<b>Letzte Speicherung der Hauptdatei:</b> <tab>" + tbl.LastSaveMainFileUtcDate.ToString7() + " UTC<br>";

        capInfo.Text = t.TrimEnd("<br>");
    }

    private void GlobalTab_SelectedIndexChanged(object sender, System.EventArgs e) {
        if (GlobalTab.SelectedTab == tabUndo && !UndoDone) {
            UndoDone = true;
            if (Table is { IsDisposed: false } tb) {
                fragmentUndo.InputItem = tb.Undos;
            }
        }
    }

    private void lstUniqueValues_AddClicked(object? sender, AddItemEventArgs e) {
        // Das Form erzeugt das neue Element und übergibt es über Add direkt
        // an den Sender (den EditorForIEnumerable). Dieser übernimmt das
        // Hinzufügen zur Arbeitskopie, die Aktualisierung der Anzeige und die
        // Selektion. Das Backend wird beim Schließen über WriteInfosBack aus
        // der Arbeitskopie aktualisiert.
        if (Table is not { IsDisposed: false } tb) { return; }
        if (sender is not EditorForIEnumerable lst) { return; }

        lst.Add(new UniqueValueDefinition(tb, []));
    }

    private void OkBut_Click(object sender, System.EventArgs e) => Close();

    /// <summary>
    /// Liefert die bereinigte Arbeitskopie der Unique-Definitionen aus dem Editor.
    /// </summary>
    private List<UniqueValueDefinition> WorkingCopyUniques() => (lstUniqueValues.OutputItem ?? [])
        .Cast<UniqueValueDefinition>()
        .Where(x => x.KeyColumns.Count > 0)
        .ToList();

    private bool WriteInfosBack() {
        if (TableViewForm.EditableErrorMessage(Table, null) || Table is not { IsDisposed: false }) { return false; }

        // Die Daten erst zusammenführen, dann auf die gewählte Chunk-Spalte verteilen.
        if (cbxChunkSpalte.Enabled) {
            var chunkZiel = cbxChunkSpalte.Text is { Length: > 0 } chunkKey ? Table.Column[chunkKey] : null;
            if (cbxChunkSpalte.Text.Length > 0 && chunkZiel is null) {
                Forms.MessageBox.Show("Die gewählte Chunk-Spalte ist nicht mehr verfügbar.", ImageCode.Warnung, "OK");
                return false;
            }
            if (!ReferenceEquals(Table.Column.ChunkValueColumn, chunkZiel) && Table.SetChunkColumn(chunkZiel) is { Length: > 0 } error) {
                Forms.MessageBox.Show(error, ImageCode.Warnung, "OK");
                return false;
            }
            if (_writeAccessLost || Table is not { IsDisposed: false }) { return false; }
        }

        //eventScriptEditor.WriteScriptBack();
        Table.GlobalShowPass = txbKennwort.Text;
        Table.Caption = txbCaption.Text;
        //Table.UndoCount = txbUndoAnzahl.Text.IsLong() ? Math.Max(IntParse(txbUndoAnzahl.Text), 5) : 5;
        //if (txbGlobalScale.Text.IsDouble()) {
        //    Table.GlobalScale = Math.Min(FloatParse(txbGlobalScale.Text), 5);
        //    Table.GlobalScale = Math.Max(0.5f, Table.GlobalScale);
        //}
        Table.AssetFolder = txbAssetFolder.Text;
        Table.SymbolFolder = txbSymbolFolder.Text;
        Table.StandardFormulaFile = txbStandardFormulaFile.Text;
        Table.RowQuickInfo = txbZeilenQuickInfo.Text.Replace("\r", "<br>");

        Table.Tags = new(txbTags.Text.SplitAndCutByCr());

        Table.TableAdmin = new(lbxTableAdmin.Checked);

        Table.CliRights = new(lbxCliRights.Checked);

        var tmp = PermissionGroups_NewRow.Checked.ToList();
        tmp.Remove(Administrator);
        Table.PermissionGroupsNewRow = new(tmp);

        Table.SortDefinition?.Update(((IIsEditor)rowSortDefinitionEditor).OutputItem as RowSortDefinition ?? new RowSortDefinition(Table, null as ColumnItem, false), "Übernahme aus dem Tabellenkopf-Editor");

        #region UniqueValues aufräumen

        // Arbeitskopie (OutputItem) ins Backend übernehmen. Definitionen
        // ohne Schlüsselspalten werden herausgefiltert.
        var neueDefinitions = WorkingCopyUniques();

        var uniquesChanged = UniquesChanged(Table.UniqueValues, neueDefinitions);

        // UserCommand (nicht None): Die stumme Variante erzeugt keinen Journal-Satz
        // und markiert den Speicherstand nicht — die Änderungen wären nach einem
        // Neustart verloren.
        _ = Table.UniqueValues.Update(neueDefinitions, ChangeFlags.UserCommand, "Update aus dem Kopf-Editor");

        // Hat der Benutzer die Unique-Definitionen verändert, werden die
        // Zeilen-Duplikate aller Definitionen repariert (Warnung ab mehr als 5 gleichen Zeilen).
        if (uniquesChanged) {
            // Trockenlauf zuerst: übergroße Duplikat-Gruppen nur nach Rückfrage reparieren.
            var fortsetzen = RowCollection.RepairUniques(Table, true, 5, true, null, null)
                || Forms.MessageBox.Show("Es wurden mehr als 5 gleiche Zeilen innerhalb einer Unique-Definition gefunden.<br>Reparatur fortsetzen?", ImageCode.Warnung, "OK", "Abbrechen") == 0;

            if (fortsetzen) {
                var ok = RowCollection.RepairUniques(Table, false, 5, false, null, null);

                if (!ok) {
                    Forms.MessageBox.Show("Die Reparatur der Duplikate war nicht erfolgreich.<br>Die Zeilen verletzen weiterhin eine Unique-Definition.", ImageCode.Warnung, "OK");
                }
            }
        }

        #endregion

        #region Wörterbuch

        var dictWords = UnknownWords(txbDictionary.Text.SplitAndCutByCr());
        Table.DictionaryWords = new(dictWords);

        #endregion

        #region Variablen

        // Die Arbeitskopie der Tabellenvariablen beim Schließen übernehmen.
        if (((IIsEditor)variableEditor).OutputItem is VariableCollection vl) {
            var headVariables = vl.ToList();
            foreach (var thisv in headVariables) {
                thisv.ReadOnly = true;
            }

            // UserCommand (nicht None): Ohne Journal-Satz und Speicher-Markierung
            // wären die Variablen nach einem Neustart verloren.
            _ = Table.Variables.Update(headVariables, ChangeFlags.UserCommand, "Update aus dem Kopf-Editor");
        }

        #endregion

        return true;
    }

    #endregion
}
