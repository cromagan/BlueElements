// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.Controls;
using BlueControls.Editoren;
using BlueControls.Enums;
using BlueControls.EventArgs;
using System;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using Button = BlueControls.Controls.Button;
using ComboBox = BlueControls.Controls.ComboBox;
using GroupBox = BlueControls.Controls.GroupBox;
using ListBox = BlueControls.Controls.ListBox;
using TabControl = BlueControls.Controls.TabControl;
using TabPage = System.Windows.Forms.TabPage;
using TextBox = BlueControls.Controls.TextBox;
using Caption = BlueControls.Controls.Caption;

namespace BlueControls.BlueTableDialogs {
    public sealed partial class TableHeadEditor {
        //Hinweis: Die folgende Prozedur ist für den Windows Form-Designer erforderlich.
        //Das Bearbeiten ist mit dem Windows Form-Designer möglich.  
        //Das Bearbeiten mit dem Code-Editor ist nicht möglich.
        [DebuggerStepThrough()]
        private void InitializeComponent() {
            var resources = new ComponentResourceManager(typeof(TableHeadEditor));
            grpBenutzergruppen = new GroupBox();
            btnDummyAdmin = new Button();
            PermissionGroups_NewRow = new ListBox();
            capNeueZeilenInfo = new Caption();
            capTableAdmins = new Caption();
            lbxTableAdmin = new ListBox();
            capNeueZeilen = new Caption();
            grpKennwort = new GroupBox();
            capKennwort = new Caption();
            txbKennwort = new TextBox();
            btnOk = new Button();
            txbTags = new TextBox();
            txbCaption = new TextBox();
            capCaption = new Caption();
            capTags = new Caption();
            capInfo = new Caption();
            GlobalTab = new TabControl();
            tabAllgemein = new TabPage();
            cbxChunkSpalte = new ComboBox();
            txbZeilenQuickInfo = new TextBoxSuggestions();
            txbSymbolFolder = new TextBox();
            capZeilenQuickInfo = new Caption();
            capChunkSpalte = new Caption();
            txbAssetFolder = new TextBox();
            capSymbolFolder = new Caption();
            txbStandardFormulaFile = new TextBox();
            btnFormularBearbeiten = new Button();
            btnLoadAll = new Button();
            btnMasterMe = new Button();
            btnUnMaster = new Button();
            btnTabellenAnsicht = new Button();
            btnSkripte = new Button();
            butSystemspaltenErstellen = new Button();
            btnOptimize = new Button();
            capStandardFormulaFile = new Caption();
            capAdditional = new Caption();
            btnSpaltenuebersicht = new Button();
            tabRechte = new TabPage();
            grpCLI = new GroupBox();
            lbxCliRights = new ListBox();
            capCliRights = new Caption();
            tabSortierung = new TabPage();
            rowSortDefinitionEditor = new RowSortDefinitionEditor();
            tabUniqueValues = new TabPage();
            capUniqueInfo = new Caption();
            uniqueValueDefinitionEditor = new UniqueValueDefinitionEditor();
            lstUniqueValues = new EditorForIEnumerable();
            btnUniqueAufräumen = new Button();
            tabRowAutoDelete = new TabPage();
            capRowAutoDeleteInfo = new Caption();
            rowAutoDeleteEditor = new BlueTable.Editoren.FilterCollectionEditor();
            tabVariablen = new TabPage();
            variableEditor = new VariableEditor();
            tabDictionary = new TabPage();
            btnExtractWords = new Button();
            txbDictionary = new TextBox();
            capDictionary = new Caption();
            tabUndo = new TabPage();
            fragmentUndo = new FragmentEditor();
            pnlStatusBar.SuspendLayout();
            grpBenutzergruppen.SuspendLayout();
            grpKennwort.SuspendLayout();
            GlobalTab.SuspendLayout();
            tabAllgemein.SuspendLayout();
            tabRechte.SuspendLayout();
            grpCLI.SuspendLayout();
            tabSortierung.SuspendLayout();
            tabUniqueValues.SuspendLayout();
            tabRowAutoDelete.SuspendLayout();
            tabVariablen.SuspendLayout();
            tabDictionary.SuspendLayout();
            tabUndo.SuspendLayout();
            SuspendLayout();
            // 
            // capStatusBar
            // 
            capStatusBar.Size = new Size(1189, 24);
            // 
            // pnlStatusBar
            // 
            pnlStatusBar.Location = new Point(0, 732);
            pnlStatusBar.Size = new Size(1189, 24);
            // 
            // grpBenutzergruppen
            // 
            grpBenutzergruppen.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            grpBenutzergruppen.BackColor = Color.FromArgb(255, 255, 255);
            grpBenutzergruppen.CausesValidation = false;
            grpBenutzergruppen.Controls.Add(btnDummyAdmin);
            grpBenutzergruppen.Controls.Add(PermissionGroups_NewRow);
            grpBenutzergruppen.Controls.Add(capNeueZeilenInfo);
            grpBenutzergruppen.Controls.Add(capTableAdmins);
            grpBenutzergruppen.Controls.Add(lbxTableAdmin);
            grpBenutzergruppen.Controls.Add(capNeueZeilen);
            grpBenutzergruppen.Location = new Point(8, 8);
            grpBenutzergruppen.Name = "grpBenutzergruppen";
            grpBenutzergruppen.Size = new Size(408, 652);
            grpBenutzergruppen.TabIndex = 2;
            grpBenutzergruppen.TabStop = false;
            grpBenutzergruppen.Text = "Benutzergruppen:";
            // 
            // btnDummyAdmin
            // 
            btnDummyAdmin.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            btnDummyAdmin.ButtonStyle = ButtonStyle.Checkbox_Text;
            btnDummyAdmin.Checked = true;
            btnDummyAdmin.Enabled = false;
            btnDummyAdmin.Location = new Point(192, 48);
            btnDummyAdmin.Name = "btnDummyAdmin";
            btnDummyAdmin.Size = new Size(208, 16);
            btnDummyAdmin.TabIndex = 17;
            btnDummyAdmin.Text = "#Administrator";
            // 
            // PermissionGroups_NewRow
            // 
            PermissionGroups_NewRow.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            PermissionGroups_NewRow.Appearance = ListBoxAppearance.Listbox_Boxes;
            PermissionGroups_NewRow.CheckBehavior = CheckBehavior.MultiSelection;
            PermissionGroups_NewRow.FilterText = null;
            PermissionGroups_NewRow.Location = new Point(192, 64);
            PermissionGroups_NewRow.Name = "PermissionGroups_NewRow";
            PermissionGroups_NewRow.RemoveAllowed = true;
            PermissionGroups_NewRow.Size = new Size(208, 540);
            PermissionGroups_NewRow.TabIndex = 4;
            PermissionGroups_NewRow.Translate = false;
            // 
            // capNeueZeilenInfo
            // 
            capNeueZeilenInfo.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            capNeueZeilenInfo.CausesValidation = false;
            capNeueZeilenInfo.Location = new Point(192, 604);
            capNeueZeilenInfo.Name = "capNeueZeilenInfo";
            capNeueZeilenInfo.Size = new Size(208, 40);
            capNeueZeilenInfo.Text = "<i>Die erste Spalte muss eine Bearbeitung zulassen";
            // 
            // capTableAdmins
            // 
            capTableAdmins.CausesValidation = false;
            capTableAdmins.Location = new Point(8, 24);
            capTableAdmins.Name = "capTableAdmins";
            capTableAdmins.Size = new Size(176, 22);
            capTableAdmins.Text = "Tabellen-Administratoren:";
            // 
            // lbxTableAdmin
            // 
            lbxTableAdmin.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left;
            lbxTableAdmin.Appearance = ListBoxAppearance.Listbox_Boxes;
            lbxTableAdmin.CheckBehavior = CheckBehavior.MultiSelection;
            lbxTableAdmin.FilterText = null;
            lbxTableAdmin.Location = new Point(8, 46);
            lbxTableAdmin.Name = "lbxTableAdmin";
            lbxTableAdmin.Size = new Size(176, 598);
            lbxTableAdmin.TabIndex = 4;
            lbxTableAdmin.Translate = false;
            // 
            // capNeueZeilen
            // 
            capNeueZeilen.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            capNeueZeilen.CausesValidation = false;
            capNeueZeilen.Location = new Point(192, 24);
            capNeueZeilen.Name = "capNeueZeilen";
            capNeueZeilen.Size = new Size(208, 24);
            capNeueZeilen.Text = "Neue Zeilen anlegen:";
            // 
            // grpKennwort
            // 
            grpKennwort.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            grpKennwort.BackColor = Color.FromArgb(255, 255, 255);
            grpKennwort.CausesValidation = false;
            grpKennwort.Controls.Add(capKennwort);
            grpKennwort.Controls.Add(txbKennwort);
            grpKennwort.Location = new Point(424, 8);
            grpKennwort.Name = "grpKennwort";
            grpKennwort.Size = new Size(232, 96);
            grpKennwort.TabIndex = 1;
            grpKennwort.TabStop = false;
            grpKennwort.Text = "Kennwort:";
            // 
            // capKennwort
            // 
            capKennwort.CausesValidation = false;
            capKennwort.Location = new Point(8, 24);
            capKennwort.Name = "capKennwort";
            capKennwort.Size = new Size(216, 22);
            capKennwort.Text = "Zum Öffnen der Tabelle:";
            // 
            // txbKennwort
            // 
            txbKennwort.Cursor = Cursors.IBeam;
            txbKennwort.Location = new Point(8, 56);
            txbKennwort.Name = "txbKennwort";
            txbKennwort.Size = new Size(216, 22);
            txbKennwort.TabIndex = 4;
            // 
            // btnOk
            // 
            btnOk.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
            btnOk.ImageCode = "Häkchen|24";
            btnOk.Location = new Point(1089, 715);
            btnOk.Name = "btnOk";
            btnOk.QuickInfo = "Schließt den Editor. Änderungen werden direkt in der Tabelle gespeichert.";
            btnOk.Size = new Size(88, 32);
            btnOk.TabIndex = 11;
            btnOk.Text = "OK";
            btnOk.Click += OkBut_Click;
            // 
            // txbTags
            // 
            txbTags.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            txbTags.Cursor = Cursors.IBeam;
            txbTags.Location = new Point(632, 24);
            txbTags.MultiLine = true;
            txbTags.Name = "txbTags";
            txbTags.Size = new Size(536, 639);
            txbTags.TabIndex = 26;
            txbTags.Verhalten = SteuerelementVerhalten.Scrollen_mit_Textumbruch;
            // 
            // txbCaption
            // 
            txbCaption.Cursor = Cursors.IBeam;
            txbCaption.Location = new Point(8, 24);
            txbCaption.Name = "txbCaption";
            txbCaption.Size = new Size(616, 24);
            txbCaption.TabIndex = 24;
            // 
            // capCaption
            // 
            capCaption.CausesValidation = false;
            capCaption.Location = new Point(8, 8);
            capCaption.Name = "capCaption";
            capCaption.Size = new Size(137, 16);
            capCaption.Text = "Überschrift bzw. Titel:";
            // 
            // capTags
            // 
            capTags.CausesValidation = false;
            capTags.Location = new Point(632, 8);
            capTags.Name = "capTags";
            capTags.QuickInfo = "Tags / Eigenschaften, die von einem";
            capTags.Size = new Size(152, 16);
            capTags.Text = "Tags:";
            // 
            // capInfo
            // 
            capInfo.CausesValidation = false;
            capInfo.Location = new Point(8, 56);
            capInfo.Name = "capInfo";
            capInfo.Size = new Size(616, 136);
            // 
            // GlobalTab
            // 
            GlobalTab.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            GlobalTab.Controls.Add(tabAllgemein);
            GlobalTab.Controls.Add(tabRechte);
            GlobalTab.Controls.Add(tabSortierung);
            GlobalTab.Controls.Add(tabUniqueValues);
            GlobalTab.Controls.Add(tabRowAutoDelete);
            GlobalTab.Controls.Add(tabVariablen);
            GlobalTab.Controls.Add(tabDictionary);
            GlobalTab.Controls.Add(tabUndo);
            GlobalTab.HotTrack = true;
            GlobalTab.Location = new Point(0, 0);
            GlobalTab.Name = "GlobalTab";
            GlobalTab.SelectedIndex = 0;
            GlobalTab.Size = new Size(1186, 707);
            GlobalTab.TabIndex = 21;
            GlobalTab.SelectedIndexChanged += GlobalTab_SelectedIndexChanged;
            // 
            // tabAllgemein
            // 
            tabAllgemein.BackColor = Color.FromArgb(255, 255, 255);
            tabAllgemein.Controls.Add(cbxChunkSpalte);
            tabAllgemein.Controls.Add(txbZeilenQuickInfo);
            tabAllgemein.Controls.Add(txbSymbolFolder);
            tabAllgemein.Controls.Add(capZeilenQuickInfo);
            tabAllgemein.Controls.Add(capChunkSpalte);
            tabAllgemein.Controls.Add(txbAssetFolder);
            tabAllgemein.Controls.Add(capSymbolFolder);
            tabAllgemein.Controls.Add(txbStandardFormulaFile);
            tabAllgemein.Controls.Add(btnFormularBearbeiten);
            tabAllgemein.Controls.Add(btnLoadAll);
            tabAllgemein.Controls.Add(btnMasterMe);
            tabAllgemein.Controls.Add(btnUnMaster);
            tabAllgemein.Controls.Add(btnTabellenAnsicht);
            tabAllgemein.Controls.Add(btnSkripte);
            tabAllgemein.Controls.Add(butSystemspaltenErstellen);
            tabAllgemein.Controls.Add(btnOptimize);
            tabAllgemein.Controls.Add(capStandardFormulaFile);
            tabAllgemein.Controls.Add(capAdditional);
            tabAllgemein.Controls.Add(txbTags);
            tabAllgemein.Controls.Add(btnSpaltenuebersicht);
            tabAllgemein.Controls.Add(capInfo);
            tabAllgemein.Controls.Add(capTags);
            tabAllgemein.Controls.Add(txbCaption);
            tabAllgemein.Controls.Add(capCaption);
            tabAllgemein.Location = new Point(4, 29);
            tabAllgemein.Name = "tabAllgemein";
            tabAllgemein.Padding = new Padding(3);
            tabAllgemein.Size = new Size(1178, 674);
            tabAllgemein.TabIndex = 1;
            tabAllgemein.Text = "Allgemein";
            // 
            // cbxChunkSpalte
            // 
            cbxChunkSpalte.Cursor = Cursors.IBeam;
            cbxChunkSpalte.DropDownStyle = DropDownMode.DropDownList;
            cbxChunkSpalte.Enabled = false;
            cbxChunkSpalte.Location = new Point(8, 344);
            cbxChunkSpalte.Name = "cbxChunkSpalte";
            cbxChunkSpalte.Size = new Size(616, 24);
            cbxChunkSpalte.TabIndex = 59;
            cbxChunkSpalte.TextChanged += cbxChunkSpalte_TextChanged;
            // 
            // txbZeilenQuickInfo
            // 
            txbZeilenQuickInfo.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left;
            txbZeilenQuickInfo.Cursor = Cursors.IBeam;
            txbZeilenQuickInfo.Location = new Point(8, 216);
            txbZeilenQuickInfo.MultiLine = true;
            txbZeilenQuickInfo.Name = "txbZeilenQuickInfo";
            txbZeilenQuickInfo.Size = new Size(616, 100);
            txbZeilenQuickInfo.Verhalten = SteuerelementVerhalten.Scrollen_mit_Textumbruch;
            // 
            // txbSymbolFolder
            // 
            txbSymbolFolder.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            txbSymbolFolder.Cursor = Cursors.IBeam;
            txbSymbolFolder.Location = new Point(8, 388);
            txbSymbolFolder.Name = "txbSymbolFolder";
            txbSymbolFolder.Size = new Size(616, 24);
            txbSymbolFolder.TabIndex = 46;
            txbSymbolFolder.Verhalten = SteuerelementVerhalten.Scrollen_mit_Textumbruch;
            // 
            // capZeilenQuickInfo
            // 
            capZeilenQuickInfo.CausesValidation = false;
            capZeilenQuickInfo.Location = new Point(8, 200);
            capZeilenQuickInfo.Name = "capZeilenQuickInfo";
            capZeilenQuickInfo.Size = new Size(152, 18);
            capZeilenQuickInfo.Text = "Zeilen-Quick-Info: ";
            // 
            // capChunkSpalte
            // 
            capChunkSpalte.CausesValidation = false;
            capChunkSpalte.Enabled = false;
            capChunkSpalte.Location = new Point(8, 328);
            capChunkSpalte.Name = "capChunkSpalte";
            capChunkSpalte.Size = new Size(152, 18);
            capChunkSpalte.Text = "Chunk-Spalte:";
            // 
            // txbAssetFolder
            // 
            txbAssetFolder.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            txbAssetFolder.Cursor = Cursors.IBeam;
            txbAssetFolder.Location = new Point(8, 436);
            txbAssetFolder.Name = "txbAssetFolder";
            txbAssetFolder.Size = new Size(616, 24);
            txbAssetFolder.TabIndex = 45;
            txbAssetFolder.Verhalten = SteuerelementVerhalten.Scrollen_mit_Textumbruch;
            // 
            // capSymbolFolder
            // 
            capSymbolFolder.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            capSymbolFolder.CausesValidation = false;
            capSymbolFolder.Location = new Point(8, 372);
            capSymbolFolder.Name = "capSymbolFolder";
            capSymbolFolder.Size = new Size(152, 18);
            capSymbolFolder.Text = "Symbol-Ordner:";
            // 
            // txbStandardFormulaFile
            // 
            txbStandardFormulaFile.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            txbStandardFormulaFile.Cursor = Cursors.IBeam;
            txbStandardFormulaFile.Location = new Point(8, 484);
            txbStandardFormulaFile.Name = "txbStandardFormulaFile";
            txbStandardFormulaFile.Size = new Size(520, 24);
            txbStandardFormulaFile.TabIndex = 47;
            txbStandardFormulaFile.Verhalten = SteuerelementVerhalten.Scrollen_mit_Textumbruch;
            // 
            // btnFormularBearbeiten
            // 
            btnFormularBearbeiten.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            btnFormularBearbeiten.ImageCode = "Anwendung|16|||||||||Stift";
            btnFormularBearbeiten.Location = new Point(536, 484);
            btnFormularBearbeiten.Name = "btnFormularBearbeiten";
            btnFormularBearbeiten.QuickInfo = "Öffnet die Standard-Formular-Datei im Formular-Editor.";
            btnFormularBearbeiten.Size = new Size(88, 24);
            btnFormularBearbeiten.TabIndex = 58;
            btnFormularBearbeiten.Text = "bearbeiten";
            btnFormularBearbeiten.Click += btnFormularBearbeiten_Click;
            // 
            // btnLoadAll
            // 
            btnLoadAll.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            btnLoadAll.ImageCode = "Ordner|16";
            btnLoadAll.Location = new Point(424, 628);
            btnLoadAll.Name = "btnLoadAll";
            btnLoadAll.QuickInfo = "Lädt alle Zeilen der Tabelle vollständig nach.";
            btnLoadAll.Size = new Size(200, 32);
            btnLoadAll.TabIndex = 56;
            btnLoadAll.Text = "Alle Daten laden";
            btnLoadAll.Click += btnLoadAll_Click;
            // 
            // btnMasterMe
            // 
            btnMasterMe.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            btnMasterMe.ImageCode = "Stern|16|";
            btnMasterMe.Location = new Point(424, 548);
            btnMasterMe.Name = "btnMasterMe";
            btnMasterMe.QuickInfo = "Übernimmt die temporäre Master-Rolle für diese Tabelle.";
            btnMasterMe.Size = new Size(200, 32);
            btnMasterMe.TabIndex = 55;
            btnMasterMe.Text = "Master me!";
            btnMasterMe.Click += btnMasterMe_Click;
            // 
            // btnUnMaster
            // 
            btnUnMaster.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            btnUnMaster.ImageCode = "Stern|16|||||||||Kreuz";
            btnUnMaster.Location = new Point(424, 588);
            btnUnMaster.Name = "btnUnMaster";
            btnUnMaster.QuickInfo = "Gibt die temporäre Master-Rolle dieser Tabelle wieder ab.";
            btnUnMaster.Size = new Size(200, 32);
            btnUnMaster.TabIndex = 54;
            btnUnMaster.Text = "Unmaster me!";
            btnUnMaster.Click += btnUnMaster_Click;
            // 
            // btnTabellenAnsicht
            // 
            btnTabellenAnsicht.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            btnTabellenAnsicht.ImageCode = "Tabelle|16";
            btnTabellenAnsicht.Location = new Point(216, 548);
            btnTabellenAnsicht.Name = "btnTabellenAnsicht";
            btnTabellenAnsicht.QuickInfo = "Zeigt die Tabelle im Ansichtsfenster an.";
            btnTabellenAnsicht.Size = new Size(200, 32);
            btnTabellenAnsicht.TabIndex = 53;
            btnTabellenAnsicht.Text = "Tabellenansicht";
            btnTabellenAnsicht.Click += btnTabellenAnsicht_Click;
            // 
            // btnSkripte
            // 
            btnSkripte.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            btnSkripte.ImageCode = "Skript|16";
            btnSkripte.Location = new Point(216, 628);
            btnSkripte.Name = "btnSkripte";
            btnSkripte.QuickInfo = "Öffnet den Skript-Editor dieser Tabelle.";
            btnSkripte.Size = new Size(200, 32);
            btnSkripte.TabIndex = 52;
            btnSkripte.Text = "Skripte";
            btnSkripte.Click += btnSkripte_Click;
            // 
            // butSystemspaltenErstellen
            // 
            butSystemspaltenErstellen.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            butSystemspaltenErstellen.ImageCode = "Spalte|16";
            butSystemspaltenErstellen.Location = new Point(8, 628);
            butSystemspaltenErstellen.Name = "butSystemspaltenErstellen";
            butSystemspaltenErstellen.QuickInfo = "Erstellt alle noch fehlenden Systemspalten.";
            butSystemspaltenErstellen.Size = new Size(200, 32);
            butSystemspaltenErstellen.TabIndex = 49;
            butSystemspaltenErstellen.Text = "Alle Systemspalten erstellen";
            butSystemspaltenErstellen.Click += butSystemspaltenErstellen_Click;
            // 
            // btnOptimize
            // 
            btnOptimize.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            btnOptimize.ImageCode = "Blitz|16";
            btnOptimize.Location = new Point(8, 588);
            btnOptimize.Name = "btnOptimize";
            btnOptimize.QuickInfo = "Passt die Zellen-Kapazitäten an den tatsächlichen Bedarf an,\r\nentfernt unnötige Skript-Typen und leere Spalten.";
            btnOptimize.Size = new Size(200, 32);
            btnOptimize.TabIndex = 48;
            btnOptimize.Text = "Tabelle optimieren";
            btnOptimize.Click += btnOptimize_Click;
            // 
            // capStandardFormulaFile
            // 
            capStandardFormulaFile.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            capStandardFormulaFile.CausesValidation = false;
            capStandardFormulaFile.Location = new Point(8, 468);
            capStandardFormulaFile.Name = "capStandardFormulaFile";
            capStandardFormulaFile.Size = new Size(152, 18);
            capStandardFormulaFile.Text = "Standard-Formular-Datei:";
            // 
            // capAdditional
            // 
            capAdditional.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            capAdditional.CausesValidation = false;
            capAdditional.Location = new Point(8, 420);
            capAdditional.Name = "capAdditional";
            capAdditional.Size = new Size(152, 18);
            capAdditional.Text = "Zugehörige-Dateien-Pfad:";
            // 
            // btnSpaltenuebersicht
            // 
            btnSpaltenuebersicht.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            btnSpaltenuebersicht.ImageCode = "Spalte|16";
            btnSpaltenuebersicht.Location = new Point(8, 548);
            btnSpaltenuebersicht.Name = "btnSpaltenuebersicht";
            btnSpaltenuebersicht.QuickInfo = "Erzeugt eine Übersicht aller Spalten mit deren Einstellungen.";
            btnSpaltenuebersicht.Size = new Size(200, 32);
            btnSpaltenuebersicht.TabIndex = 35;
            btnSpaltenuebersicht.Text = "Spaltenübersicht";
            btnSpaltenuebersicht.Click += btnSpaltenuebersicht_Click;
            // 
            // tabRechte
            // 
            tabRechte.BackColor = Color.FromArgb(255, 255, 255);
            tabRechte.Controls.Add(grpCLI);
            tabRechte.Controls.Add(grpKennwort);
            tabRechte.Controls.Add(grpBenutzergruppen);
            tabRechte.Location = new Point(4, 29);
            tabRechte.Name = "tabRechte";
            tabRechte.Padding = new Padding(3);
            tabRechte.Size = new Size(1178, 674);
            tabRechte.TabIndex = 4;
            tabRechte.Text = "Rechte";
            // 
            // grpCLI
            // 
            grpCLI.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            grpCLI.BackColor = Color.FromArgb(255, 255, 255);
            grpCLI.CausesValidation = false;
            grpCLI.Controls.Add(lbxCliRights);
            grpCLI.Controls.Add(capCliRights);
            grpCLI.Location = new Point(664, 8);
            grpCLI.Name = "grpCLI";
            grpCLI.Size = new Size(320, 664);
            grpCLI.TabIndex = 3;
            grpCLI.TabStop = false;
            grpCLI.Text = "CLI-Rechte:";
            // 
            // lbxCliRights
            // 
            lbxCliRights.AddAllowed = AddType.None;
            lbxCliRights.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            lbxCliRights.Appearance = ListBoxAppearance.Listbox_Boxes;
            lbxCliRights.CheckBehavior = CheckBehavior.MultiSelection;
            lbxCliRights.FilterText = null;
            lbxCliRights.Location = new Point(8, 48);
            lbxCliRights.Name = "lbxCliRights";
            lbxCliRights.Size = new Size(304, 608);
            lbxCliRights.TabIndex = 1;
            lbxCliRights.Translate = false;
            // 
            // capCliRights
            // 
            capCliRights.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            capCliRights.CausesValidation = false;
            capCliRights.Location = new Point(8, 24);
            capCliRights.Name = "capCliRights";
            capCliRights.Size = new Size(304, 20);
            capCliRights.Text = "Der Kommandozeile (CLI) erlaubte Aktionen:";
            // 
            // tabSortierung
            // 
            tabSortierung.BackColor = Color.FromArgb(255, 255, 255);
            tabSortierung.Controls.Add(rowSortDefinitionEditor);
            tabSortierung.Location = new Point(4, 29);
            tabSortierung.Name = "tabSortierung";
            tabSortierung.Padding = new Padding(3);
            tabSortierung.Size = new Size(1178, 674);
            tabSortierung.TabIndex = 2;
            tabSortierung.Text = "Sortierung";
            // 
            // rowSortDefinitionEditor
            // 
            rowSortDefinitionEditor.Location = new Point(8, 8);
            rowSortDefinitionEditor.Mode = EditorMode.EditCopy;
            rowSortDefinitionEditor.Name = "rowSortDefinitionEditor";
            rowSortDefinitionEditor.Size = new Size(392, 664);
            rowSortDefinitionEditor.TabIndex = 0;
            // 
            // tabUniqueValues
            // 
            tabUniqueValues.BackColor = Color.FromArgb(255, 255, 255);
            tabUniqueValues.Controls.Add(capUniqueInfo);
            tabUniqueValues.Controls.Add(uniqueValueDefinitionEditor);
            tabUniqueValues.Controls.Add(lstUniqueValues);
            tabUniqueValues.Controls.Add(btnUniqueAufräumen);
            tabUniqueValues.Location = new Point(4, 29);
            tabUniqueValues.Name = "tabUniqueValues";
            tabUniqueValues.Padding = new Padding(3);
            tabUniqueValues.Size = new Size(1178, 674);
            tabUniqueValues.TabIndex = 8;
            tabUniqueValues.Text = "Einzigartig";
            // 
            // capUniqueInfo
            // 
            capUniqueInfo.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            capUniqueInfo.CausesValidation = false;
            capUniqueInfo.Location = new Point(8, 8);
            capUniqueInfo.Name = "capUniqueInfo";
            capUniqueInfo.Size = new Size(696, 72);
            capUniqueInfo.Text = resources.GetString("capUniqueInfo.Text");
            // 
            // uniqueValueDefinitionEditor
            // 
            uniqueValueDefinitionEditor.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Right;
            uniqueValueDefinitionEditor.Location = new Point(720, 8);
            uniqueValueDefinitionEditor.Mode = EditorMode.EditCopy;
            uniqueValueDefinitionEditor.Name = "uniqueValueDefinitionEditor";
            uniqueValueDefinitionEditor.Size = new Size(452, 620);
            uniqueValueDefinitionEditor.TabIndex = 1;
            // 
            // lstUniqueValues
            // 
            lstUniqueValues.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            lstUniqueValues.FilterText = null;
            lstUniqueValues.Location = new Point(8, 80);
            lstUniqueValues.Name = "lstUniqueValues";
            lstUniqueValues.Size = new Size(696, 588);
            lstUniqueValues.TabIndex = 0;
            lstUniqueValues.AddClicked += lstUniqueValues_AddClicked;
            // 
            // btnUniqueAufräumen
            // 
            btnUniqueAufräumen.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
            btnUniqueAufräumen.ImageCode = "Zeile||||||||||Pinsel";
            btnUniqueAufräumen.Location = new Point(720, 636);
            btnUniqueAufräumen.Name = "btnUniqueAufräumen";
            btnUniqueAufräumen.QuickInfo = "Bereinigt Zeilen-Duplikate gemäß den Unique-Definitionen.\r\nLeere Zellen werden gefüllt, von jeder Gruppe bleibt die älteste Zeile übrig.\r\nBei mehr als 3 gleichen Zeilen wird nachgefragt.";
            btnUniqueAufräumen.Size = new Size(452, 32);
            btnUniqueAufräumen.TabIndex = 2;
            btnUniqueAufräumen.Text = "Duplikate aufräumen";
            btnUniqueAufräumen.Click += btnUniqueAufräumen_Click;
            // 
            // tabRowAutoDelete
            // 
            tabRowAutoDelete.BackColor = Color.FromArgb(255, 255, 255);
            tabRowAutoDelete.Controls.Add(rowAutoDeleteEditor);
            tabRowAutoDelete.Controls.Add(capRowAutoDeleteInfo);
            tabRowAutoDelete.Location = new Point(4, 29);
            tabRowAutoDelete.Name = "tabRowAutoDelete";
            tabRowAutoDelete.Padding = new Padding(3);
            tabRowAutoDelete.Size = new Size(1178, 674);
            tabRowAutoDelete.TabIndex = 10;
            tabRowAutoDelete.Text = "Auto-Löschen";
            // 
            // capRowAutoDeleteInfo
            // 
            capRowAutoDeleteInfo.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            capRowAutoDeleteInfo.CausesValidation = false;
            capRowAutoDeleteInfo.Location = new Point(8, 8);
            capRowAutoDeleteInfo.Name = "capRowAutoDeleteInfo";
            capRowAutoDeleteInfo.Size = new Size(1162, 28);
            capRowAutoDeleteInfo.Text = "<b>Zeilen automatisch löschen:</b> Eine geladene Zeile wird entfernt, wenn alle Filter dieser Sammlung zutreffen. Geprüft wird nach dem Laden der Tabelle oder eines Chunks, ohne Rückfrage.";
            // 
            // rowAutoDeleteEditor
            // 
            rowAutoDeleteEditor.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            rowAutoDeleteEditor.Location = new Point(8, 44);
            rowAutoDeleteEditor.Mode = EditorMode.EditItem;
            rowAutoDeleteEditor.Name = "rowAutoDeleteEditor";
            rowAutoDeleteEditor.Size = new Size(1162, 622);
            rowAutoDeleteEditor.TabIndex = 0;
            // 
            // tabVariablen
            // 
            tabVariablen.BackColor = Color.FromArgb(255, 255, 255);
            tabVariablen.Controls.Add(variableEditor);
            tabVariablen.Location = new Point(4, 29);
            tabVariablen.Name = "tabVariablen";
            tabVariablen.Padding = new Padding(3);
            tabVariablen.Size = new Size(1178, 674);
            tabVariablen.TabIndex = 7;
            tabVariablen.Text = "Variablen";
            // 
            // variableEditor
            // 
            variableEditor.Dock = DockStyle.Fill;
            variableEditor.Location = new Point(3, 3);
            variableEditor.Mode = EditorMode.EditCopy;
            variableEditor.Name = "variableEditor";
            variableEditor.Size = new Size(1172, 668);
            variableEditor.TabIndex = 1;
            // 
            // tabDictionary
            // 
            tabDictionary.BackColor = Color.FromArgb(255, 255, 255);
            tabDictionary.Controls.Add(btnExtractWords);
            tabDictionary.Controls.Add(txbDictionary);
            tabDictionary.Controls.Add(capDictionary);
            tabDictionary.Location = new Point(4, 29);
            tabDictionary.Name = "tabDictionary";
            tabDictionary.Padding = new Padding(3);
            tabDictionary.Size = new Size(1178, 674);
            tabDictionary.TabIndex = 9;
            tabDictionary.Text = "Wörterbuch";
            // 
            // btnExtractWords
            // 
            btnExtractWords.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            btnExtractWords.ImageCode = "Tabelle|16";
            btnExtractWords.Location = new Point(968, 8);
            btnExtractWords.Name = "btnExtractWords";
            btnExtractWords.QuickInfo = "Überschreibt die Wortliste mit Werten aus Zellen";
            btnExtractWords.Size = new Size(202, 32);
            btnExtractWords.TabIndex = 2;
            btnExtractWords.Text = "Wörter aus Zellen lesen";
            btnExtractWords.Click += btnExtractWords_Click;
            // 
            // txbDictionary
            // 
            txbDictionary.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            txbDictionary.Location = new Point(8, 72);
            txbDictionary.Name = "txbDictionary";
            txbDictionary.Size = new Size(1162, 594);
            txbDictionary.TabIndex = 1;
            // 
            // capDictionary
            // 
            capDictionary.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            capDictionary.CausesValidation = false;
            capDictionary.Location = new Point(8, 8);
            capDictionary.Name = "capDictionary";
            capDictionary.Size = new Size(848, 56);
            capDictionary.Text = resources.GetString("capDictionary.Text");
            // 
            // tabUndo
            // 
            tabUndo.BackColor = Color.FromArgb(255, 255, 255);
            tabUndo.Controls.Add(fragmentUndo);
            tabUndo.Location = new Point(4, 29);
            tabUndo.Name = "tabUndo";
            tabUndo.Size = new Size(1178, 674);
            tabUndo.TabIndex = 6;
            tabUndo.Text = "Undo";
            // 
            // fragmentUndo
            // 
            fragmentUndo.Dock = DockStyle.Fill;
            fragmentUndo.Location = new Point(0, 0);
            fragmentUndo.Name = "fragmentUndo";
            fragmentUndo.Size = new Size(1178, 674);
            fragmentUndo.TabIndex = 0;
            // 
            // TableHeadEditor
            // 
            AutoScaleMode = AutoScaleMode.None;
            ClientSize = new Size(1189, 756);
            Controls.Add(btnOk);
            Controls.Add(GlobalTab);
            GlobalMenuHeight = 0;
            MinimizeBox = false;
            Name = "TableHeadEditor";
            ShowInTaskbar = false;
            Text = "Tabellen-Eigenschaften";
            Controls.SetChildIndex(GlobalTab, 0);
            Controls.SetChildIndex(pnlStatusBar, 0);
            Controls.SetChildIndex(btnOk, 0);
            pnlStatusBar.ResumeLayout(false);
            grpBenutzergruppen.ResumeLayout(false);
            grpKennwort.ResumeLayout(false);
            GlobalTab.ResumeLayout(false);
            tabAllgemein.ResumeLayout(false);
            tabRechte.ResumeLayout(false);
            grpCLI.ResumeLayout(false);
            tabSortierung.ResumeLayout(false);
            tabUniqueValues.ResumeLayout(false);
            tabRowAutoDelete.ResumeLayout(false);
            tabVariablen.ResumeLayout(false);
            tabDictionary.ResumeLayout(false);
            tabUndo.ResumeLayout(false);
            ResumeLayout(false);

        }
        private Caption capInfo;
        private Button btnOk;
        private TextBox txbKennwort;
        private Caption capNeueZeilen;
        private ListBox PermissionGroups_NewRow;
        private Caption capTags;
        private Caption capCaption;
        private TextBox txbCaption;
        private TextBox txbTags;
        private Caption capTableAdmins;
        private ListBox lbxTableAdmin;
        private TabPage tabAllgemein;
        private TabPage tabSortierung;
        private TabPage tabRechte;
        private ListBox lbxCliRights;
        private Caption capCliRights;
        private GroupBox grpKennwort;
        private GroupBox grpBenutzergruppen;
        private TabPage tabUndo;
        private Caption capKennwort;
        private Button btnSpaltenuebersicht;
        private FragmentEditor fragmentUndo;
        private Caption capNeueZeilenInfo;
        private TabControl GlobalTab;
        private TextBoxSuggestions txbZeilenQuickInfo;
        private Caption capZeilenQuickInfo;
        private Caption capChunkSpalte;
        private ComboBox cbxChunkSpalte;
        private TextBox txbAssetFolder;
        private Caption capSymbolFolder;
        private TextBox txbSymbolFolder;
        private Caption capAdditional;
        private TextBox txbStandardFormulaFile;
        private Caption capStandardFormulaFile;
        private Button btnOptimize;
        private Button butSystemspaltenErstellen;
        private TabPage tabVariablen;
        private VariableEditor variableEditor;
        private Button btnDummyAdmin;
        private Button btnSkripte;
        private Button btnTabellenAnsicht;
        private Button btnUnMaster;
        private Button btnMasterMe;
        private Button btnLoadAll;
        private Forms.RowSortDefinitionEditor rowSortDefinitionEditor;
        private TabPage tabUniqueValues;
        private EditorForIEnumerable lstUniqueValues;
        private Forms.UniqueValueDefinitionEditor uniqueValueDefinitionEditor;
        private Caption capUniqueInfo;
        private Button btnUniqueAufräumen;
        private TabPage tabDictionary;
        private TextBox txbDictionary;
        private Caption capDictionary;
        private Button btnExtractWords;
        private Button btnFormularBearbeiten;
        private GroupBox grpCLI;
        private TabPage tabRowAutoDelete;
        private Caption capRowAutoDeleteInfo;
        private BlueTable.Editoren.FilterCollectionEditor rowAutoDeleteEditor;
    }
}
