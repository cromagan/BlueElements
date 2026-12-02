// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueBasics.Formats;
using BlueTable.ColumnFormats;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Threading;
using static BlueTable.Classes.ColumnErrorConstants;
using static BlueTable.Classes.Table;
using Formats = BlueBasics.Classes.Formats;

namespace BlueTable.Classes;

public sealed class ColumnItem : IReadableTextWithKey, IColumnInputFormat, IErrorCheckable, IHasTable, IDisposableExtended, IEditable, IHasSettings, IFragmentStoreable {

    #region Enums

    /// <summary>
    /// Empfänger-Typen der Spalte im binären Fragment-Format; spiegelt die Spalten-Werte
    /// von TableDataType (100-199) mit Versatz -100, Lücken entsprechen dessen Reserveplätzen.
    /// Intern sichtbar, damit Area-Regeln des Chunk-Layouts Pfade auf den Zahlraum bauen.
    /// </summary>
    internal enum ColumnFragmentType : byte {
        // 0 ist reserviert (None); Empfänger-Typen müssen ≥ 1 sein.
        ColumnKey = 1,

        ColumnCaption = 2,

        MultiLine = 3,

        ForeColor = 4,

        BackColor = 5,

        AdditionalFormatCheck = 6,

        ScriptType = 7,

        LinkedCellFilter = 8,

        SaveContent = 9,

        LineStyleLeft = 10,

        LineStyleRight = 11,

        IsKeyColumn = 12,

        ColumnQuickInfo = 13,

        MaxTextLineLength = 14,

        MaxTextLength = 15,

        FixedColumnWidth = 16,

        DropDownItems = 17,

        /// <summary>
        /// Gewicht der Spalte bei der Ähnlichkeits-Suche (Float 0-1).
        /// </summary>
        SimilarityWeight = 18,

        IsFirst = 19,

        Relationship_to_First = 20,

        DefaultRenderer = 21,

        RendererSettings = 22,

        RelationType = 23,

        Value_for_Chunk = 24,

        PermissionGroupsChangeCell = 25,

        ColumnTags = 26,

        BackgroundStyle = 27,

        AllowedChars = 35,

        ColumnAdminInfo = 37,

        ColumnSystemInfo = 38,

        EditableWithTextInput = 41,

        ShowValuesOfOtherCellsInDropdown = 44,

        SortAndRemoveDoubleAfterEdit = 45,

        IgnoreAtRowFilter = 46,

        MinTextLength = 47,

        ControlStrategy = 48,

        ControlStrategyParameter = 49,

        EditAllowedDespiteLock = 54,

        DoUcaseAfterEdit = 61,

        AutoCorrectAfterEdit = 62,

        AutoFilterJoker = 63,

        AfterEditRound = 64,

        LinkedTableTableName = 66,

        CaptionGroup1 = 74,

        CaptionGroup2 = 75,

        CaptionGroup3 = 76,

        ColumnKeyOfLinkedTable = 80,

        ColumnAlign = 86,

        RegexCheck = 87,

        SortType = 88,

        ForbiddenChars = 90,

        AutoReplaceAfterEdit = 95,

        FilterOptions = 96,

        CaptionBitmapCode = 97,

        DoOpticalTranslation = 98
    }

    #endregion

    #region Fields

    internal List<string>? UcaseNamesSortedByLength;

    private const string TmpNewDummy = "TMPNEWDUMMY";

    private readonly List<string> _afterEditAutoReplace = [];

    private readonly List<string> _dropDownItems = [];
    private readonly List<string> _linkedCellFilter = [];
    private readonly object _linkedTableLock = new();

    private readonly List<string> _permissionGroupsChangeCell = [];

    private AdditionalCheck _additionalFormatCheck;

    private string _adminInfo;

    private bool _afterEditAutoCorrect;

    private bool _afterEditDoUCase;

    private bool _afterEditQuickSortRemoveDouble;

    private int _afterEditRound;

    private AlignmentHorizontal _align;

    private string _allowedChars;

    private string _autoFilterJoker;

    private System.Drawing.Color _backColor;

    private ColumnBackgroundStyle _backgroundStyle;

    private string _caption;

    private string _captionBitmapCode;

    private string _captionGroup1;

    private string _captionGroup2;

    private string _captionGroup3;

    /// <summary>
    /// Die Quell-Spalte (aus der verlinkten Tabelle) ist immer
    /// </summary>
    private string _columnKeyOfLinkedTable;

    private string _columnSystemInfo;
    private string _columnTags;

    private string _controlStrategy = string.Empty;
    private JsonObject _controlStrategyParameter = new();
    private string _defaultRenderer;

    private TranslationType _doOpticalTranslation;

    private bool _editableWithTextInput;
    private bool _editAllowedDespiteLock;
    private FilterOptions _filterOptions;
    private int _fixedColumnWidth;
    private string _forbiddenChars;
    private System.Drawing.Color _foreColor;
    private bool _ignoreAtRowFilter;
    private volatile int _isDisposedFlag;
    private bool _isFirst;
    private bool _isKeyColumn;
    private string _keyName;
    private ColumnLineStyle _lineStyleLeft;
    private ColumnLineStyle _lineStyleRight;

    /// <summary>
    /// Diese Variable ist der temporäre Wert und wird von _linkedTableFile abgeleitet.
    /// </summary>
    private Table? _linkedTable;

    private string _linkedTableTableName;
    private int _maxTextLength;
    private int _maxTextLineLength;
    private int _minTextLength;
    private bool _multiLine;
    private string _quickInfo;
    private string _regexCheck = string.Empty;
    private bool _relationship_to_First;
    private RelationType _relationType;
    private string _rendererSettings;
    private bool _saveContent;
    private ScriptType _scriptType;
    private bool _showValuesOfOtherCellsInDropdown;

    private float _similarityWeight;

    private SortierTyp _sortType;
    private ChunkType _value_for_Chunk;

    #endregion

    #region Constructors

    public ColumnItem(Table table, string name) {
        if (!IsValidColumnKey(name)) {
            Develop.DebugError("Spaltenname nicht erlaubt!");
        }

        Table = table;

        var ex = table.Column[name];
        if (ex is not null) {
            Develop.DebugError("Key existiert bereits");
        }

        #region Standard-Werte

        _keyName = name.ToUpperInvariant();
        _caption = string.Empty;
        _lineStyleLeft = ColumnLineStyle.Dünn;
        _lineStyleRight = ColumnLineStyle.Ohne;
        _multiLine = false;
        _isKeyColumn = false;
        _relationship_to_First = false;
        _relationType = RelationType.None;
        _value_for_Chunk = ChunkType.None;
        _isFirst = false;
        _quickInfo = string.Empty;
        _captionGroup1 = string.Empty;
        _captionGroup2 = string.Empty;
        _captionGroup3 = string.Empty;
        //_Intelligenter_Multifilter = string.Empty;
        _foreColor = System.Drawing.Color.Black;
        _backColor = System.Drawing.Color.White;
        //_cellInitValue = string.Empty;
        //_linkedCellRowKeyIsInColumn = -1;
        _columnKeyOfLinkedTable = string.Empty;
        _sortType = SortierTyp.Original_String;
        //_ZellenZusammenfassen = false;
        //_dropDownKey = -1;
        //_vorschlagsColumn = -1;
        _align = AlignmentHorizontal.Links;
        _backgroundStyle = ColumnBackgroundStyle.None;
        //_keyColumnKey = -1;
        _allowedChars = string.Empty;
        _adminInfo = string.Empty;
        _columnSystemInfo = string.Empty;
        _columnTags = string.Empty;
        _defaultRenderer = string.Empty;
        _rendererSettings = string.Empty;
        _maxTextLineLength = 4000;
        _minTextLength = 0;
        _maxTextLength = 4000;
        //ContentWidthIsValid = false;
        _captionBitmapCode = string.Empty;
        _filterOptions = FilterOptions.Enabled | FilterOptions.TextFilterEnabled | FilterOptions.ExtendedFilterEnabled;
        //_AutofilterErlaubt = true;
        //_AutofilterTextFilterErlaubt = true;
        //_AutoFilterErweitertErlaubt = true;
        _ignoreAtRowFilter = false;
        _controlStrategy = string.Empty;
        _editableWithTextInput = false;
        _showValuesOfOtherCellsInDropdown = false;
        _afterEditQuickSortRemoveDouble = false;
        _afterEditRound = -1;
        _fixedColumnWidth = 0;
        _afterEditAutoCorrect = false;
        _afterEditDoUCase = false;
        _additionalFormatCheck = AdditionalCheck.None;
        _scriptType = ScriptType.undefiniert;
        _forbiddenChars = string.Empty;
        _autoFilterJoker = string.Empty;
        _saveContent = true;
        _similarityWeight = 1f;
        //_AutoFilter_Dauerfilter = enDauerfilter.ohne;
        //_CompactView = true;
        _doOpticalTranslation = TranslationType.Original_Anzeigen;
        _editAllowedDespiteLock = false;
        _linkedTableTableName = string.Empty;
        UcaseNamesSortedByLength = null;
        Am_A_Key_For.Clear();

        #endregion

        Invalidate_LinkedTable();
    }

    #endregion

    #region Destructors

    ~ColumnItem() {
        // Ändern Sie diesen Code nicht. Fügen Sie Bereinigungscode in der Methode "Dispose(bool disposing)" ein.
        Dispose(false);
    }

    #endregion

    #region Events

    public event EventHandler? Disposed;

    public event PropertyChangedEventHandler? PropertyChanged;

    #endregion

    #region Properties

    /// <summary>
    /// Zusätzliche Prüfung, mit welcher anderen Spalte die Zellinhalte zusammenpassen müssen.
    /// </summary>
    public AdditionalCheck AdditionalFormatCheck {
        get => _additionalFormatCheck;
        set {
            if (IsDisposed) { return; }
            if (_additionalFormatCheck == value) { return; }

            Table?.ChangeData(TableDataType.AdditionalFormatCheck, this, ((int)_additionalFormatCheck).ToString1(), ((int)value).ToString1());
            OnFragmentChanged(new FragmentChangedEventArgs(this, ColumnFragmentType.AdditionalFormatCheck, (int)_additionalFormatCheck));
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Freier Informationstext für Administratoren; wird als QuickInfo am Spaltenkopf angezeigt.
    /// </summary>
    public string AdminInfo {
        get => _adminInfo;
        set {
            if (IsDisposed) { return; }
            if (_adminInfo == value) { return; }

            Table?.ChangeData(TableDataType.ColumnAdminInfo, this, _adminInfo, value);
            OnFragmentChanged(new FragmentChangedEventArgs(this, ColumnFragmentType.ColumnAdminInfo, _adminInfo));
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Kleine Eingabefehler werden nach dem Eintragen automatisch verbessert.
    /// </summary>
    public bool AfterEditAutoCorrect {
        get => _afterEditAutoCorrect;
        set {
            if (IsDisposed) { return; }
            if (_afterEditAutoCorrect == value) { return; }

            Table?.ChangeData(TableDataType.AutoCorrectAfterEdit, this, _afterEditAutoCorrect.ToPlusMinus(), value.ToPlusMinus());
            OnFragmentChanged(new FragmentChangedEventArgs(this, ColumnFragmentType.AutoCorrectAfterEdit, _afterEditAutoCorrect));
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Textersetzungen, die nach der Eingabe automatisch ausgeführt werden; längster Suchtext zuerst.
    /// </summary>
    public ReadOnlyCollection<string> AfterEditAutoReplace {
        get => new(_afterEditAutoReplace);
        set {
            if (IsDisposed) { return; }
            var v = LanguageTool.SortReplaceRules(value);
            if (!_afterEditAutoReplace.IsDifferentTo(v)) { return; }

            Table?.ChangeData(TableDataType.AutoReplaceAfterEdit, this, string.Join('\r', _afterEditAutoReplace), string.Join('\r', v));
            OnFragmentChanged(new FragmentChangedEventArgs(this, ColumnFragmentType.AutoReplaceAfterEdit, _afterEditAutoReplace));
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Alle Buchstaben werden nach der Eingabe automatisch in Großbuchstaben umgewandelt.
    /// </summary>
    public bool AfterEditDoUCase {
        get => _afterEditDoUCase;
        set {
            if (IsDisposed) { return; }
            if (_afterEditDoUCase == value) { return; }

            Table?.ChangeData(TableDataType.DoUcaseAfterEdit, this, _afterEditDoUCase.ToPlusMinus(), value.ToPlusMinus());
            OnFragmentChanged(new FragmentChangedEventArgs(this, ColumnFragmentType.DoUcaseAfterEdit, _afterEditDoUCase));
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Einträge werden nach der Eingabe automatisch sortiert; doppelte Einträge werden entfernt.
    /// </summary>
    public bool AfterEditQuickSortRemoveDouble {
        get => _multiLine && _afterEditQuickSortRemoveDouble;
        set {
            if (IsDisposed) { return; }
            if (_afterEditQuickSortRemoveDouble == value) { return; }

            Table?.ChangeData(TableDataType.SortAndRemoveDoubleAfterEdit, this, _afterEditQuickSortRemoveDouble.ToPlusMinus(), value.ToPlusMinus());
            OnFragmentChanged(new FragmentChangedEventArgs(this, ColumnFragmentType.SortAndRemoveDoubleAfterEdit, _afterEditQuickSortRemoveDouble));
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Nachkommastellen, auf die nach der Eingabe gerundet wird (-1 = nicht runden).
    /// </summary>
    public int AfterEditRound {
        get => _afterEditRound;
        set {
            if (IsDisposed) { return; }
            if (_afterEditRound == value) { return; }

            Table?.ChangeData(TableDataType.AfterEditRound, this, _afterEditRound.ToString1(), value.ToString1());
            OnFragmentChanged(new FragmentChangedEventArgs(this, ColumnFragmentType.AfterEditRound, _afterEditRound));
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Horizontale Ausrichtung des Zellinhalts.
    /// </summary>
    public AlignmentHorizontal Align {
        get => _align;
        set {
            if (IsDisposed) { return; }
            if (_align == value) { return; }

            Table?.ChangeData(TableDataType.ColumnAlign, this, ((int)_align).ToString1(), ((int)value).ToString1());
            OnFragmentChanged(new FragmentChangedEventArgs(this, ColumnFragmentType.ColumnAlign, (int)_align));
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Zeichen, die bei Zelleingaben erlaubt sind.
    /// </summary>
    public string AllowedChars {
        get => _allowedChars;
        set {
            if (IsDisposed) { return; }
            if (_allowedChars == value) { return; }

            Table?.ChangeData(TableDataType.AllowedChars, this, _allowedChars, value);
            OnFragmentChanged(new FragmentChangedEventArgs(this, ColumnFragmentType.AllowedChars, _allowedChars));
            OnPropertyChanged();
        }
    }

    public List<string> Am_A_Key_For { get; } = [];

    /// <summary>
    /// Zusätzlicher fester Wert, den der Autofilter mit anbietet.
    /// </summary>
    public string AutoFilterJoker {
        get => _autoFilterJoker;
        set {
            if (IsDisposed) { return; }
            if (_autoFilterJoker == value) { return; }

            Table?.ChangeData(TableDataType.AutoFilterJoker, this, _autoFilterJoker, value);
            OnFragmentChanged(new FragmentChangedEventArgs(this, ColumnFragmentType.AutoFilterJoker, _autoFilterJoker));
            OnPropertyChanged();
        }
    }

    public System.Drawing.Color BackColor {
        get => _backColor;
        set {
            if (IsDisposed) { return; }
            if (_backColor.ToArgb() == value.ToArgb()) { return; }

            Table?.ChangeData(TableDataType.BackColor, this, _backColor.ToArgb().ToString1(), value.ToArgb().ToString1());
            OnFragmentChanged(new FragmentChangedEventArgs(this, ColumnFragmentType.BackColor, _backColor));
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Hintergrundstil der Zellen der Spalte.
    /// </summary>
    public ColumnBackgroundStyle BackgroundStyle {
        get => _backgroundStyle;
        set {
            if (IsDisposed) { return; }
            if (_backgroundStyle == value) { return; }

            Table?.ChangeData(TableDataType.BackgroundStyle, this, ((long)_backgroundStyle).ToString1(), ((long)value).ToString1());
            OnFragmentChanged(new FragmentChangedEventArgs(this, ColumnFragmentType.BackgroundStyle, (long)_backgroundStyle));
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Angezeigter Name der Spalte im Spaltenkopf.
    /// </summary>
    public string Caption {
        get => _caption;
        set {
            if (IsDisposed) { return; }
            value = value.Replace("<br>", "\r", RegexOptions.IgnoreCase);
            if (_caption == value) { return; }

            Table?.ChangeData(TableDataType.ColumnCaption, this, _caption, value);
            OnFragmentChanged(new FragmentChangedEventArgs(this, ColumnFragmentType.ColumnCaption, _caption));
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Bild, das im Spaltenkopf angezeigt wird.
    /// </summary>
    public string CaptionBitmapCode {
        get => _captionBitmapCode;
        set {
            if (IsDisposed) { return; }
            if (_captionBitmapCode == value) { return; }

            Table?.ChangeData(TableDataType.CaptionBitmapCode, this, _captionBitmapCode, value);
            _captionBitmapCode = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, ColumnFragmentType.CaptionBitmapCode, _captionBitmapCode));
            OnPropertyChanged();
        }
    }

    public string CaptionForEditor => "Spalte";

    /// <summary>
    /// Erste Gruppierungs-Überschrift über dem Spaltenkopf.
    /// </summary>
    public string CaptionGroup1 {
        get => _captionGroup1;
        set {
            if (IsDisposed) { return; }
            value = value.RemoveChars("\r\n").Trim();
            if (_captionGroup1 == value) { return; }

            Table?.ChangeData(TableDataType.CaptionGroup1, this, _captionGroup1, value);
            OnFragmentChanged(new FragmentChangedEventArgs(this, ColumnFragmentType.CaptionGroup1, _captionGroup1));
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Zweite Gruppierungs-Überschrift über dem Spaltenkopf.
    /// </summary>
    public string CaptionGroup2 {
        get => _captionGroup2;
        set {
            if (IsDisposed) { return; }
            value = value.RemoveChars("\r\n").Trim();
            if (_captionGroup2 == value) { return; }

            Table?.ChangeData(TableDataType.CaptionGroup2, this, _captionGroup2, value);
            OnFragmentChanged(new FragmentChangedEventArgs(this, ColumnFragmentType.CaptionGroup2, _captionGroup2));
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Dritte Gruppierungs-Überschrift über dem Spaltenkopf.
    /// </summary>
    public string CaptionGroup3 {
        get => _captionGroup3;
        set {
            if (IsDisposed) { return; }
            value = value.RemoveChars("\r\n").Trim();
            if (_captionGroup3 == value) { return; }

            Table?.ChangeData(TableDataType.CaptionGroup3, this, _captionGroup3, value);
            OnFragmentChanged(new FragmentChangedEventArgs(this, ColumnFragmentType.CaptionGroup3, _captionGroup3));
            OnPropertyChanged();
        }
    }

    public string CaptionsCombined {
        get {
            var txt = _captionGroup1 + "/" + _captionGroup2 + "/" + _captionGroup3;
            return txt == "//" ? "###" : txt.TrimEnd('/');
        }
    }

    public string ColumnKeyOfLinkedTable {
        get => _columnKeyOfLinkedTable;
        set {
            if (IsDisposed) { return; }
            if (value == "-1") { value = string.Empty; }

            if (_columnKeyOfLinkedTable == value) { return; }

            Table?.ChangeData(TableDataType.ColumnKeyOfLinkedTable, this, _columnKeyOfLinkedTable, value);
            Invalidate_ColumAndContent();
            OnFragmentChanged(new FragmentChangedEventArgs(this, ColumnFragmentType.ColumnKeyOfLinkedTable, _columnKeyOfLinkedTable));
            OnPropertyChanged();
        }
    }

    public string ColumnSystemInfo {
        get => _columnSystemInfo;
        private set {
            if (IsDisposed) { return; }
            if (_columnSystemInfo == value) { return; }

            Table?.ChangeData(TableDataType.ColumnSystemInfo, this, _columnSystemInfo, value);
            OnFragmentChanged(new FragmentChangedEventArgs(this, ColumnFragmentType.ColumnSystemInfo, _columnSystemInfo));
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Schlagwörter der Spalte, z. B. für Skripte und Ansichten.
    /// </summary>
    public string ColumnTags {
        get => _columnTags;
        set {
            if (IsDisposed) { return; }
            if (!_columnTags.IsDifferentTo(value)) { return; }

            Table?.ChangeData(TableDataType.ColumnTags, this, _columnTags, value);
            OnFragmentChanged(new FragmentChangedEventArgs(this, ColumnFragmentType.ColumnTags, _columnTags));
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Wie der Inhalt der Zellen bearbeitet wird (z. B. als Textfeld oder Auswahlliste).
    /// </summary>
    public string ControlStrategy {
        get => _controlStrategy;
        set {
            if (IsDisposed) { return; }
            if (_controlStrategy == value) { return; }

            Table?.ChangeData(TableDataType.ControlStrategy, this, _controlStrategy, value);
            OnFragmentChanged(new FragmentChangedEventArgs(this, ColumnFragmentType.ControlStrategy, _controlStrategy));
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Zusatz-Parameter zur Bearbeitungs-Strategie (z. B. die Spaltenköpfe der Tabellen-Strategie).
    /// </summary>
    public JsonObject ControlStrategyParameter {
        get => _controlStrategyParameter;
        set {
            if (IsDisposed) { return; }
            if (_controlStrategyParameter.ToJsonString() == value.ToJsonString()) { return; }

            Table?.ChangeData(TableDataType.ControlStrategyParameter, this, _controlStrategyParameter.ToJsonString(), value.ToJsonString());
            OnFragmentChanged(new FragmentChangedEventArgs(this, ColumnFragmentType.ControlStrategyParameter, _controlStrategyParameter));
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Wie der Zellinhalt dargestellt wird (z. B. als Text oder Bild).
    /// </summary>
    public string DefaultRenderer {
        get => _defaultRenderer;
        set {
            if (IsDisposed) { return; }
            if (_defaultRenderer == value) { return; }

            Table?.ChangeData(TableDataType.DefaultRenderer, this, _defaultRenderer, value);
            OnFragmentChanged(new FragmentChangedEventArgs(this, ColumnFragmentType.DefaultRenderer, _defaultRenderer));
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Ob Zellinhalte beim Anzeigen automatisch übersetzt werden.
    /// </summary>
    public TranslationType DoOpticalTranslation {
        get => _doOpticalTranslation;
        set {
            if (IsDisposed) { return; }
            if (_doOpticalTranslation == value) { return; }

            Table?.ChangeData(TableDataType.DoOpticalTranslation, this, ((int)_doOpticalTranslation).ToString1(), ((int)value).ToString1());
            OnFragmentChanged(new FragmentChangedEventArgs(this, ColumnFragmentType.DoOpticalTranslation, (int)_doOpticalTranslation));
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Vordefinierte Werte, die in den Zellen auswählbar sind.
    /// </summary>
    public ReadOnlyCollection<string> DropDownItems {
        get => new(_dropDownItems);
        set {
            if (IsDisposed) { return; }
            if (!_dropDownItems.IsDifferentTo(value)) { return; }

            Table?.ChangeData(TableDataType.DropDownItems, this, string.Join('\r', _dropDownItems), string.Join('\r', value));
            OnFragmentChanged(new FragmentChangedEventArgs(this, ColumnFragmentType.DropDownItems, _dropDownItems));
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Der Inhalt der Zellen kann direkt eingetippt werden.
    /// </summary>
    public bool EditableWithTextInput {
        get => _editableWithTextInput;
        set {
            if (IsDisposed) { return; }
            if (_editableWithTextInput == value) { return; }

            Table?.ChangeData(TableDataType.EditableWithTextInput, this, _editableWithTextInput.ToPlusMinus(), value.ToPlusMinus());
            OnFragmentChanged(new FragmentChangedEventArgs(this, ColumnFragmentType.EditableWithTextInput, _editableWithTextInput));
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Die Zellen bleiben bearbeitbar, obwohl die Tabelle gesperrt ist.
    /// </summary>
    public bool EditAllowedDespiteLock {
        get => _editAllowedDespiteLock;
        set {
            if (IsDisposed) { return; }
            if (_editAllowedDespiteLock == value) { return; }

            Table?.ChangeData(TableDataType.EditAllowedDespiteLock, this, _editAllowedDespiteLock.ToPlusMinus(), value.ToPlusMinus());
            OnFragmentChanged(new FragmentChangedEventArgs(this, ColumnFragmentType.EditAllowedDespiteLock, _editAllowedDespiteLock));
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Welche Filtermöglichkeiten für diese Spalte angeboten werden.
    /// </summary>
    public FilterOptions FilterOptions {
        get => _filterOptions;
        set {
            if (IsDisposed) { return; }
            if (_filterOptions == value) { return; }

            Table?.ChangeData(TableDataType.FilterOptions, this, ((int)_filterOptions).ToString1(), ((int)value).ToString1());
            OnFragmentChanged(new FragmentChangedEventArgs(this, ColumnFragmentType.FilterOptions, (int)_filterOptions));
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Feste Spaltenbreite in Pixeln (0 = automatisch).
    /// </summary>
    public int FixedColumnWidth {
        get => _fixedColumnWidth;
        set {
            if (IsDisposed) { return; }
            if (_fixedColumnWidth == value) { return; }
            Table?.ChangeData(TableDataType.FixedColumnWidth, this, _fixedColumnWidth.ToString1(), value.ToString1());
            OnFragmentChanged(new FragmentChangedEventArgs(this, ColumnFragmentType.FixedColumnWidth, _fixedColumnWidth));
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Zeichen, die in Zellinhalten nicht erlaubt sind.
    /// </summary>
    public string ForbiddenChars {
        get => _forbiddenChars;
        set {
            if (IsDisposed) { return; }
            if (_forbiddenChars == value) { return; }

            Table?.ChangeData(TableDataType.ForbiddenChars, this, _forbiddenChars, value);
            OnFragmentChanged(new FragmentChangedEventArgs(this, ColumnFragmentType.ForbiddenChars, _forbiddenChars));
            OnPropertyChanged();
        }
    }

    public System.Drawing.Color ForeColor {
        get => _foreColor;
        set {
            if (IsDisposed) { return; }
            if (_foreColor.ToArgb() == value.ToArgb()) { return; }

            Table?.ChangeData(TableDataType.ForeColor, this, _foreColor.ToArgb().ToString1(), value.ToArgb().ToString1());
            OnFragmentChanged(new FragmentChangedEventArgs(this, ColumnFragmentType.ForeColor, _foreColor));
            OnPropertyChanged();
        }
    }

    public bool HasAutoRepair {
        get {
            if (_afterEditQuickSortRemoveDouble) { return true; }
            if (_afterEditAutoCorrect) { return true; }
            if (_afterEditAutoReplace.Count > 0) { return true; }
            if (_afterEditDoUCase) { return true; }
            if (_forbiddenChars is { Length: > 0 }) { return true; }
            if (_afterEditRound > -1) { return true; }
            if (TextFormatingAllowed) { return true; }

            // _maxCellLength wird absichtlich ignoriert

            return false;
        }
    }

    /// <summary>
    /// Diese Spalte wird beim Filtern der Zeilen nicht berücksichtigt.
    /// </summary>
    public bool IgnoreAtRowFilter {
        get => _ignoreAtRowFilter;
        set {
            if (IsDisposed) { return; }
            if (_ignoreAtRowFilter == value) { return; }

            Table?.ChangeData(TableDataType.IgnoreAtRowFilter, this, _ignoreAtRowFilter.ToPlusMinus(), value.ToPlusMinus());
            OnFragmentChanged(new FragmentChangedEventArgs(this, ColumnFragmentType.IgnoreAtRowFilter, _ignoreAtRowFilter));
            OnPropertyChanged();
        }
    }

    public bool IsDisposed => _isDisposedFlag == 1;

    /// <summary>
    /// Zeigt an, dass diese Spalte als erste Spalte der Tabelle verwendet wird.
    /// </summary>
    public bool IsFirst {
        get => _isFirst;
        set {
            if (IsDisposed) { return; }

            if (_isFirst == value) { return; }

            Table?.ChangeData(TableDataType.IsFirst, this, _isFirst.ToPlusMinus(), value.ToPlusMinus());
            OnFragmentChanged(new FragmentChangedEventArgs(this, ColumnFragmentType.IsFirst, _isFirst));
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Gibt an, ob diese Spalte in mindestens einer Unique-Definition ihrer Tabelle enthalten ist.
    /// </summary>
    public bool IsInUniqueDefinition => Table is { IsDisposed: false } tb && tb.Column.ColumnsUsedInUniqueDefinition().Contains(this);

    /// <summary>
    /// Zeigt an, dass die Werte dieser Spalte jede Zeile eindeutig kennzeichnen.
    /// </summary>
    public bool IsKeyColumn {
        get => _isKeyColumn;
        set {
            if (IsDisposed) { return; }

            if (_isKeyColumn == value) { return; }

            Table?.ChangeData(TableDataType.IsKeyColumn, this, _isKeyColumn.ToPlusMinus(), value.ToPlusMinus());
            OnFragmentChanged(new FragmentChangedEventArgs(this, ColumnFragmentType.IsKeyColumn, _isKeyColumn));
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Eindeutiger Name der Spalte.
    /// </summary>
    public string KeyName {
        get => _keyName;
        set {
            if (IsDisposed) { return; }
            value = value.ToUpperInvariant();
            if (string.Equals(value, _keyName, StringComparison.OrdinalIgnoreCase)) { return; }

            if (!ColumNameAllowed(value)) {
                Develop.DebugPrint("Spaltenname nicht erlaubt: " + _keyName);
                return;
            }

            if (Table?.Column[value] is not null) {
                Develop.DebugPrint("Name existiert bereits!");
                return;
            }

            Table?.ChangeData(TableDataType.ColumnKey, this, _keyName, value);
            OnFragmentChanged(new FragmentChangedEventArgs(this, ColumnFragmentType.ColumnKey, _keyName));
            OnPropertyChanged();
            CheckIfIAmAKeyColumn();
        }
    }

    /// <summary>
    /// Linienstil an der linken Begrenzungslinie der Spalte.
    /// </summary>
    public ColumnLineStyle LineStyleLeft {
        get => _lineStyleLeft;
        set {
            if (IsDisposed) { return; }
            if (_lineStyleLeft == value) { return; }

            Table?.ChangeData(TableDataType.LineStyleLeft, this, ((int)_lineStyleLeft).ToString1(), ((int)value).ToString1());
            OnFragmentChanged(new FragmentChangedEventArgs(this, ColumnFragmentType.LineStyleLeft, (int)_lineStyleLeft));
            OnPropertyChanged();
        }
    }

    //        var c = Table?.Column.SearchByKey(_keyColumnKey);
    //        c?.CheckIfIAmAKeyColumn();
    //        Table?.ChangeData(TableDataType.KeyColumnKey, _name, null, _keyColumnKey.ToString(false), value.ToString(false), string.Empty);
    //        c = Table?.Column.SearchByKey(_keyColumnKey);
    //        c?.CheckIfIAmAKeyColumn();
    //        OnPropertyChanged(string propertyname);
    //    }
    //}
    /// <summary>
    /// Linienstil an der rechten Begrenzungslinie der Spalte.
    /// </summary>
    public ColumnLineStyle LineStyleRight {
        get => _lineStyleRight;
        set {
            if (IsDisposed) { return; }
            if (_lineStyleRight == value) { return; }

            Table?.ChangeData(TableDataType.LineStyleRight, this, ((int)_lineStyleRight).ToString1(), ((int)value).ToString1());
            OnFragmentChanged(new FragmentChangedEventArgs(this, ColumnFragmentType.LineStyleRight, (int)_lineStyleRight));
            OnPropertyChanged();
        }
    }

    public ReadOnlyCollection<string> LinkedCellFilter {
        get => new(_linkedCellFilter);
        set {
            if (IsDisposed || Table is not { IsDisposed: false } tb) { return; }
            List<string> l = value?.SortedDistinctList().ToList() ?? [];
            if (!_linkedCellFilter.IsDifferentTo(l)) { return; }

            Table?.ChangeData(TableDataType.LinkedCellFilter, this, string.Join('\r', _linkedCellFilter), string.Join('\r', l));
            OnFragmentChanged(new FragmentChangedEventArgs(this, ColumnFragmentType.LinkedCellFilter, _linkedCellFilter));
            OnPropertyChanged();
            foreach (var thisColumn in tb.Column) {
                thisColumn.CheckIfIAmAKeyColumn();
            }
        }
    }

    public Table? LinkedTable {
        get {
            if (IsDisposed || Table is not { IsDisposed: false }) { return null; }
            if (string.IsNullOrEmpty(_linkedTableTableName)) { return null; }

            lock (_linkedTableLock) {
                if (_linkedTable is { IsDisposed: false }) { return _linkedTable; }
            }

            // Außerhalb des Locks um Deadlock zu vermeiden

            Invalidate_LinkedTable(); // Events sicher abmelden

            var newTable = Get(_linkedTableTableName);

            if (newTable is not null) {
                SubscribeLinkedTableEvents(newTable);
            }

            lock (_linkedTableLock) {
                _linkedTable = newTable; // Atomic assignment
                return _linkedTable; // Final read mit Lock
            }
        }
    }

    /// <summary>
    /// Name der Tabelle, mit der die Spalte verknüpft ist (leer = keine Verknüpfung).
    /// </summary>
    public string LinkedTableTableName {
        get => _linkedTableTableName;
        set {
            if (IsDisposed) { return; }
            if (_linkedTableTableName == value) { return; }

            Table?.ChangeData(TableDataType.LinkedTableTableName, this, _linkedTableTableName, value);
            Invalidate_LinkedTable();
            OnFragmentChanged(new FragmentChangedEventArgs(this, ColumnFragmentType.LinkedTableTableName, _linkedTableTableName));
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Maximale Gesamtlänge aller Einträge einer Zelle.
    /// </summary>
    public int MaxTextLength {
        get => _maxTextLength;
        set {
            if (IsDisposed) { return; }
            if (_maxTextLength == value) { return; }
            Table?.ChangeData(TableDataType.MaxTextLength, this, _maxTextLength.ToString1(), value.ToString1());
            OnFragmentChanged(new FragmentChangedEventArgs(this, ColumnFragmentType.MaxTextLength, _maxTextLength));
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Maximale Länge eines einzelnen Eintrags in der Zelle.
    /// </summary>
    public int MaxTextLineLength {
        get => _maxTextLineLength;
        set {
            if (IsDisposed) { return; }
            if (_maxTextLineLength == value) { return; }
            Table?.ChangeData(TableDataType.MaxTextLineLength, this, _maxTextLineLength.ToString1(), value.ToString1());
            OnFragmentChanged(new FragmentChangedEventArgs(this, ColumnFragmentType.MaxTextLineLength, _maxTextLineLength));
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Minimal erforderliche Länge eines Zell-Eintrags.
    /// </summary>
    public int MinTextLength {
        get => _minTextLength;
        set {
            if (IsDisposed) { return; }
            if (_minTextLength == value) { return; }

            Table?.ChangeData(TableDataType.MinTextLength, this, _minTextLength.ToString1(), value.ToString1());
            OnFragmentChanged(new FragmentChangedEventArgs(this, ColumnFragmentType.MinTextLength, _minTextLength));
            OnPropertyChanged();
        }
    }

    public string MostUsedValue {
        get {
            var liste = Contents();

            Dictionary<string, int> zähler = [];

            foreach (var wert in liste) {
                if (!string.IsNullOrEmpty(wert)) {
                    zähler.TryGetValue(wert, out var count);
                    zähler[wert] = count + 1;
                }
            }

            if (zähler.Count == 0) { return string.Empty; }

            return zähler.OrderByDescending(kvp => kvp.Value).FirstOrDefault().Key;
        }
    }

    /// <summary>
    /// Zellen dieser Spalte können mehrere Zeilen Text enthalten.
    /// </summary>
    public bool MultiLine {
        get => _multiLine;
        set {
            if (IsDisposed) { return; }
            if (!MultilinePossible()) { value = false; }

            if (_multiLine == value) { return; }

            Table?.ChangeData(TableDataType.MultiLine, this, _multiLine.ToPlusMinus(), value.ToPlusMinus());
            Invalidate_ColumAndContent();
            OnFragmentChanged(new FragmentChangedEventArgs(this, ColumnFragmentType.MultiLine, _multiLine));
            OnPropertyChanged();
        }
    }

    string IHasSettings.Name => "Chunk_" + (Table?.KeyName ?? KeyName) + "_" + KeyName;

    public ReadOnlyCollection<string> PermissionGroupsChangeCell {
        get => new(_permissionGroupsChangeCell);
        set {
            if (IsDisposed) { return; }
            var repaired = RepairUserGroups(value).AsReadOnly();
            if (!_permissionGroupsChangeCell.IsDifferentTo(repaired)) { return; }

            Table?.ChangeData(TableDataType.PermissionGroupsChangeCell, this, string.Join('\r', _permissionGroupsChangeCell), string.Join('\r', repaired));
            OnFragmentChanged(new FragmentChangedEventArgs(this, ColumnFragmentType.PermissionGroupsChangeCell, _permissionGroupsChangeCell));
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Schnellinfo-Text der Spalte für den Benutzer.
    /// </summary>
    public string QuickInfo {
        get => _quickInfo;
        set {
            if (IsDisposed) { return; }
            if (_quickInfo == value) { return; }

            Table?.ChangeData(TableDataType.ColumnQuickInfo, this, _quickInfo, value);
            OnFragmentChanged(new FragmentChangedEventArgs(this, ColumnFragmentType.ColumnQuickInfo, _quickInfo));
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Eingaben werden anhand eines Suchmusters geprüft (Regex).
    /// </summary>
    public string RegexCheck {
        get => _regexCheck;
        set {
            if (IsDisposed) { return; }
            if (_regexCheck == value) { return; }

            Table?.ChangeData(TableDataType.RegexCheck, this, _regexCheck, value);
            OnFragmentChanged(new FragmentChangedEventArgs(this, ColumnFragmentType.RegexCheck, _regexCheck));
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Die Werte werden beim Bearbeiten mit der ersten Spalte der Tabelle abgeglichen.
    /// </summary>
    public bool Relationship_to_First {
        get => _relationship_to_First;
        set {
            if (IsDisposed) { return; }

            if (_relationship_to_First == value) { return; }

            Table?.ChangeData(TableDataType.Relationship_to_First, this, _relationship_to_First.ToPlusMinus(), value.ToPlusMinus());
            OnFragmentChanged(new FragmentChangedEventArgs(this, ColumnFragmentType.Relationship_to_First, _relationship_to_First));
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Art der Beziehung zu einer verknüpften Tabelle.
    /// </summary>
    public RelationType RelationType {
        get => _relationType;
        set {
            if (IsDisposed) { return; }
            if (_relationType == value) { return; }

            Table?.ChangeData(TableDataType.RelationType, this, ((int)_relationType).ToString1(), ((int)value).ToString1());
            Invalidate_ColumAndContent();

            OnFragmentChanged(new FragmentChangedEventArgs(this, ColumnFragmentType.RelationType, (int)_relationType));
            OnPropertyChanged();
        }
    }

    public string RendererSettings {
        get => _rendererSettings;
        set {
            if (IsDisposed) { return; }
            if (_rendererSettings == value) { return; }

            Table?.ChangeData(TableDataType.RendererSettings, this, _rendererSettings, value);
            OnFragmentChanged(new FragmentChangedEventArgs(this, ColumnFragmentType.RendererSettings, _rendererSettings));
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Der Inhalt der Zellen wird mit der Tabelle gespeichert.
    /// </summary>
    public bool SaveContent {
        get => _saveContent;
        set {
            if (IsDisposed) { return; }
            if (_saveContent == value) { return; }
            Table?.ChangeData(TableDataType.SaveContent, this, _saveContent.ToPlusMinus(), value.ToPlusMinus());
            OnFragmentChanged(new FragmentChangedEventArgs(this, ColumnFragmentType.SaveContent, _saveContent));
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Datentyp der Spalte innerhalb von Skripten.
    /// </summary>
    public ScriptType ScriptType {
        get => _scriptType;
        set {
            if (IsDisposed) { return; }
            if (_scriptType == value) { return; }

            Table?.ChangeData(TableDataType.ScriptType, this, ((int)_scriptType).ToString1(), ((int)value).ToString1());
            OnFragmentChanged(new FragmentChangedEventArgs(this, ColumnFragmentType.ScriptType, (int)_scriptType));
            OnPropertyChanged();
        }
    }

    List<string> IHasSettings.Settings { get; } = [];

    bool IHasSettings.SettingsLoaded { get; set; }

    string IHasSettings.SettingsManualFilename { get; set; } = string.Empty;

    /// <summary>
    /// Die Auswahlliste zeigt zusätzlich die Werte an, die bereits in anderen Zellen stehen.
    /// </summary>
    public bool ShowValuesOfOtherCellsInDropdown {
        get => _showValuesOfOtherCellsInDropdown;
        set {
            if (IsDisposed) { return; }
            if (_showValuesOfOtherCellsInDropdown == value) { return; }

            Table?.ChangeData(TableDataType.ShowValuesOfOtherCellsInDropdown, this, _showValuesOfOtherCellsInDropdown.ToPlusMinus(), value.ToPlusMinus());
            OnFragmentChanged(new FragmentChangedEventArgs(this, ColumnFragmentType.ShowValuesOfOtherCellsInDropdown, _showValuesOfOtherCellsInDropdown));
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Gewicht dieser Spalte bei der Ähnlichkeits-Suche (0–1).
    /// 0 ignoriert die Spalte, 1 ist volles Gewicht.
    /// </summary>
    public float SimilarityWeight {
        get => _similarityWeight;
        set {
            if (IsDisposed) { return; }
            value = Math.Clamp(value, 0f, 2f);
            if (_similarityWeight == value) { return; }

            Table?.ChangeData(TableDataType.SimilarityWeight, this, _similarityWeight.ToString1_5(), value.ToString1_5());
            OnFragmentChanged(new FragmentChangedEventArgs(this, ColumnFragmentType.SimilarityWeight, _similarityWeight));
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Art, wie die Spalte sortiert wird.
    /// </summary>
    public SortierTyp SortType {
        get => _sortType;
        set {
            if (IsDisposed) { return; }
            if (_sortType == value) { return; }

            Table?.ChangeData(TableDataType.SortType, this, ((int)_sortType).ToString1(), ((int)value).ToString1());
            OnFragmentChanged(new FragmentChangedEventArgs(this, ColumnFragmentType.SortType, (int)_sortType));
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Rechtschreibprüfung der Bearbeitungs-Strategie. Wird automatisch aus dem
    /// ControlStrategyParameter ("spellcheckingenabled") übernommen.
    /// </summary>
    public bool SpellCheckingEnabled { get; private set; }

    public Table? Table {
        get;
        private set {
            if (IsDisposed || (value?.IsDisposed ?? true)) { value = null; }
            if (value == field) { return; }

            field = value;
        }
    }

    /// <summary>
    /// Erlaubte Text-Formatierung (Fett, Kursiv etc.) der Bearbeitungs-Strategie.
    /// Wird automatisch aus dem ControlStrategyParameter ("textformatingallowed") übernommen.
    /// </summary>
    public bool TextFormatingAllowed { get; private set; }

    bool IHasSettings.UsesSettings => _value_for_Chunk != ChunkType.None;

    /// <summary>
    /// Wie der Zellinhalt beim Aufteilen der Tabelle in Chunks berücksichtigt wird.
    /// </summary>
    public ChunkType Value_for_Chunk {
        get => _value_for_Chunk;
        set {
            if (IsDisposed) { return; }

            if (!IsTableChunk(Table)) { value = ChunkType.None; }

            if (_value_for_Chunk == value) { return; }

            var oldd = _value_for_Chunk;

            Table?.ChangeData(TableDataType.Value_for_Chunk, this, ((int)_value_for_Chunk).ToString1(), ((int)value).ToString1());
            Invalidate_ColumAndContent();

            OnFragmentChanged(new FragmentChangedEventArgs(this, ColumnFragmentType.Value_for_Chunk, (int)_value_for_Chunk));

            if (oldd != _value_for_Chunk) {
                Table?.ReorganizeChunks();
            }

            OnPropertyChanged();
        }
    }

    #endregion

    #region Methods

    public static bool IsValidColumnKey(string name) {
        if (string.IsNullOrWhiteSpace(name)) { return false; }

        if (!name.ContainsOnlyChars(AllowedCharsVariableName)) { return false; }

        if (!Char_AZ.Contains(char.ToUpperInvariant(name[0]))) { return false; }
        if (name.Length > 128) { return false; }

        // Illegale Namen definieren (nur Oracle + SQL Server relevante Wörter)
        string[] illegalNames = [
        // SQL Standard Schlüsselwörter (beide Systeme)
        //"SELECT", "INSERT", "UPDATE", "DELETE", "FROM", "WHERE", "JOIN", "INNER", "LEFT", "RIGHT", "FULL", "OUTER",
        //"ON", "AS", "AND", "OR", "NOT", "NULL", "IS", "IN", "EXISTS", "BETWEEN", "LIKE", "ORDER", "BY", "GROUP",
        //"HAVING", "UNION", "ALL", "DISTINCT", "COUNT", "SUM", "AVG", "MIN", "MAX", "CASE", "WHEN", "THEN", "ELSE",
        //"END", "IF", "CREATE", "ALTER", "DROP", "TABLE", "VIEW", "INDEX", "DATABASE", "SCHEMA", "CONSTRAINT",
        //"PRIMARY", "FOREIGN", "KEY", "REFERENCES", "CHECK", "UNIQUE", "DEFAULT", "AUTO_INCREMENT", "IDENTITY",

        // SQL Datentypen (beide Systeme)
        "INT", "INTEGER", "BIGINT", "SMALLINT", "TINYINT", "DECIMAL", "NUMERIC", "FLOAT", "REAL", "DOUBLE",
        "CHAR", "VARCHAR", "NCHAR", "NVARCHAR", "DATE", "TIME", "DATETIME", "TIMESTAMP",
        "YEAR", "BINARY", "VARBINARY", "BLOB", "CLOB", "BOOLEAN", "BIT", "MONEY", "SMALLMONEY", "GUID",

        // Oracle spezifische Datentypen
        "VARCHAR2", "NUMBER", "ROWID", "MLSLABEL", "RAW", "LONG",

        // SQL Server spezifische Datentypen
        "NTEXT", "IMAGE", "UNIQUEIDENTIFIER",

        // SQL Funktionen (beide Systeme)
        "ABS", "CEIL", "FLOOR", "ROUND", "SQRT", "POWER", "EXP", "LOG", "SIN", "COS", "TAN", "UPPER", "LOWER",
        "TRIM", "LTRIM", "RTRIM", "LENGTH", "SUBSTRING", "REPLACE", "CONCAT", "GETDATE", "DATEADD",
        "DATEDIFF", "CAST", "CONVERT", "ISNULL", "COALESCE",

        // System-Namen (beide Systeme)
        "USER", "COMMENT", "TABLE_NAME", "COLUMN_NAME", "OWNER", "DATA_TYPE", "DATA_LENGTH", "OFFLINE", "ONLINE",
        "SYSTEM", "ADMIN", "MASTER", "TEMP", "TEMPORARY", "LOG", "AUDIT", "BACKUP", "RESTORE", "TRANSACTION",
        "COMMIT", "ROLLBACK", "SAVEPOINT", "LOCK", "UNLOCK", "GRANT", "REVOKE", "PRIVILEGE", "PERMISSION",
        "ROLE", "LOGIN", "PASSWORD", "SESSION", "CONNECTION", "CATALOG", "SEQUENCE",

        // Oracle spezifische Systemnamen
        "ROWNUM", "SYSDATE", "DUAL", "SYS", "SYSTEM_USER", "SESSION_USER", "CURRENT_USER", "CURRENT_DATE",
        "CURRENT_TIME", "CURRENT_TIMESTAMP",

        // SQL Server spezifische Systemnamen
        "ROWCOUNT", "IDENTITY_INSERT", "IDENTITYCOL", "ROWGUIDCOL", "TEXTSIZE", "CURSOR", "PROC", "PROCEDURE",

        // BlueTable spezifisch
        TmpNewDummy
    ];

        // Prüfen ob Name in der Liste der illegalen Namen steht
        return !illegalNames.Contains(name, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Zerlegt einen ListElement-Spaltennamen im Format NameZahl (z. B. Test5) in den
    /// Basisnamen der Skript-Liste (Test) und die Elementposition (5).
    /// Die Nummer ist die nullbasierte Position in der Liste (Test0 ist das erste Element),
    /// der Basisname ein erlaubter Skript-Variablenname.
    /// </summary>
    public static bool TrySplitListElementName(string keyName, out string basename, out int elementNr) {
        basename = string.Empty;
        elementNr = 0;

        if (string.IsNullOrEmpty(keyName)) { return false; }

        var z = keyName.Length;
        while (z > 0 && char.IsAsciiDigit(keyName[z - 1])) { z--; }

        if (z == keyName.Length) { return false; }
        if (!int.TryParse(keyName[z..], out elementNr) || elementNr < 0) { return false; }

        basename = keyName[..z];
        return ScriptVariable.IsValidName(basename);
    }

    public void AddSystemInfo(string type, string user) {
        var t = ColumnSystemInfo.SplitAndCutByCr().ToList();
        t.Add(type + ": " + user);

        //t.TagSet(type, user);
        ColumnSystemInfo = string.Join('\r', t.SortedDistinctList());
    }

    public void AddSystemInfo(string type, Table sourcetable, string user) => AddSystemInfo(type, sourcetable.Caption + " -> " + user);

    public string AutoCorrect(string value, bool exitifLinkedFormat) {
        if (IsDisposed || Table is not { IsDisposed: false }) { return value; }

        if (IsSystemColumn()) { return value; }
        //if (Function == ColumnFunction.Virtelle_Spalte) { return value; }

        if (exitifLinkedFormat && _relationType != RelationType.None) { return value; }

        if (_afterEditDoUCase) { value = value.ToUpperInvariant(); }

        if (_forbiddenChars is { Length: > 0 }) { value = value.RemoveChars(_forbiddenChars); }

        if (TextFormatingAllowed) { value = value.CreateHtmlCodes(); }

        if (_afterEditAutoReplace.Count > 0) {
            List<string> l = [.. value.SplitAndCutByCr()];
            foreach (var thisar in _afterEditAutoReplace) {
                var rep = thisar.SplitAndCutBy("|");
                for (var z = 0; z < l.Count; z++) {
                    var r = string.Empty;
                    if (rep.Length > 1) { r = rep[1].Replace(";cr;", "\r"); }
                    var op = string.Empty;
                    if (rep.Length > 2) { op = rep[2].ToLowerInvariant(); }
                    if (op == "casesensitive") {
                        if (l[z] == rep[0]) { l[z] = r; }
                    } else if (op == "instr") {
                        l[z] = l[z].Replace(rep[0], r, RegexOptions.IgnoreCase);
                        //if (l[z].ToLowerInvariant() == rep[0].ToLowerInvariant()) { l[z] = r; }
                    } else {
                        if (string.Equals(l[z], rep[0], StringComparison.OrdinalIgnoreCase)) { l[z] = r; }
                    }
                }
            }
            value = string.Join('\r', l);
        }

        if (_afterEditAutoCorrect) { value = KleineFehlerCorrect(value); }

        if (_afterEditRound > -1 && DoubleTryParse(value, out var erg)) {
            erg = Math.Round(erg, _afterEditRound, MidpointRounding.AwayFromZero);
            value = erg.ToString1_X();
        }

        if (_afterEditQuickSortRemoveDouble) {
            var l = new List<string>(value.SplitAndCutByCr()).SortedDistinctList();
            value = string.Join('\r', l);
        }

        return value.CutToUtf8Length(_maxTextLength);
    }

    public bool AutoFilterSymbolPossible() => FilterOptions.HasFlag(FilterOptions.Enabled);

    public int CalculatePreveredMaxCellLength(double prozentZuschlag) {
        if (IsDisposed || Table is not { IsDisposed: false }) { return 0; }

        //if (Format == DataFormat.Verknüpfung_zu_anderer_Tabellex) { return 35; }
        //if (Format == DataFormat.Werte_aus_anderer_Tabelle_als_DropDownItemsx) { return 15; }
        var m = Table.Row.AsParallel()
            .Select(row => row.CellGetString(this).StringtoUtf8().Length)
            .DefaultIfEmpty(0)
            .Max();

        if (m <= 0) { return 8; }
        if (m == 1) { return 1; }
        return Math.Clamp((int)(m * prozentZuschlag) + 1, _maxTextLineLength, 3999);
    }

    public int CalculatePreveredMaxTextLength(double prozentZuschlag) {
        if (IsDisposed || Table is not { IsDisposed: false }) { return 0; }

        ////if (Format == DataFormat.Verknüpfung_zu_anderer_Tabellex) { return 35; }
        ////if (Format == DataFormat.Werte_aus_anderer_Tabelle_als_DropDownItemsx) { return 15; }
        var m = 0;

        var l = Contents();

        foreach (var thiss in l) {
            m = Math.Max(m, thiss.Length);
        }

        if (m <= 0) { return 8; }
        if (m == 1) { return 1; }
        return Math.Min((int)(m * prozentZuschlag) + 1, 1000);
    }

    public bool CanBeChangedByRules() {
        if (_value_for_Chunk != ChunkType.None) { return false; }
        if (_relationType == RelationType.CellValues) { return false; }
        return true;
    }

    public bool CanBeCheckedByRules() => true;

    /// <summary>
    /// Liefert den Gruppen-Überschriftentext der angegebenen Ebene (nullbasiert).
    /// </summary>
    /// <param name="number">Muss 0, 1 oder 2 sein (0 = CaptionGroup1, 1 = CaptionGroup2, 2 = CaptionGroup3).</param>
    /// <returns></returns>
    public string CaptionGroup(int number) {
        switch (number) {
            case 0:
                return _captionGroup1;

            case 1:
                return _captionGroup2;

            case 2:
                return _captionGroup3;

            default:
                Develop.DebugPrint("Nummer " + number + " nicht erlaubt.");
                return string.Empty;
        }
    }

    public bool ColumNameAllowed(string nameToTest) {
        if (!IsValidColumnKey(nameToTest)) { return false; }

        if (string.Equals(nameToTest, _keyName, StringComparison.OrdinalIgnoreCase)) { return true; }
        if (Table?.Column[nameToTest] is not null) { return false; }

        return true;
    }

    public List<string> Contents() => Contents(Table?.Row.ToList());

    public List<string> Contents(FilterCollection fc, List<RowItem>? pinned) {
        if (IsDisposed || Table is not { IsDisposed: false }) { return []; }
        var r = fc.Rows;

        var r2 = new List<RowItem>();
        r2.AddRange(r);

        if (pinned is not null) { r2.AddIfNotExists(pinned); }

        return Contents(r2);
    }

    public List<string> Contents(ICollection<RowItem>? rows) {
        if (rows is null || rows.Count == 0) { return []; }

        var list = new List<string>();
        foreach (var thisRowItem in rows) {
            if (thisRowItem is not null) {
                if (!_saveContent) { thisRowItem.CheckRow(); }

                var t = thisRowItem.CellGetStringCore(this);

                if (!string.IsNullOrWhiteSpace(t)) {
                    if (_multiLine) {
                        list.AddRange(t.SplitByCr());
                    } else {
                        list.Add(t);
                    }
                }
            }
        }

        return list.SortedDistinctList();
    }

    /// <summary>
    /// Übernimmt alle Spalten-Werte der Quellspalte inklusive Schlüssel; die
    /// Property-Setter melden die Änderungen selbst.
    /// </summary>
    public string Update(IFragmentStoreable source) {
        if (source is not ColumnItem sourceColumn) { return "Quelltyp ungültig"; }
        if (Table is not { IsDisposed: false } tb) { return "Tabelle ungültig"; }

        var error = tb.IsValueEditable(TableDataType.ColumnKey, TableChunk.Chunk_Master);
        if (!string.IsNullOrEmpty(error)) { return error; }

        if (sourceColumn.Table is not null) { sourceColumn.Repair(); }

        KeyName = sourceColumn.KeyName;
        Caption = sourceColumn.Caption;
        IsKeyColumn = sourceColumn.IsKeyColumn;
        RelationType = sourceColumn.RelationType;
        Relationship_to_First = sourceColumn.Relationship_to_First;
        Value_for_Chunk = sourceColumn.Value_for_Chunk;
        IsFirst = sourceColumn.IsFirst;
        SimilarityWeight = sourceColumn.SimilarityWeight;
        CaptionBitmapCode = sourceColumn.CaptionBitmapCode;
        LineStyleLeft = sourceColumn.LineStyleLeft;
        LineStyleRight = sourceColumn.LineStyleRight;
        BackgroundStyle = sourceColumn.BackgroundStyle;
        QuickInfo = sourceColumn.QuickInfo;
        ForeColor = sourceColumn.ForeColor;
        BackColor = sourceColumn.BackColor;
        EditAllowedDespiteLock = sourceColumn.EditAllowedDespiteLock;
        PermissionGroupsChangeCell = sourceColumn.PermissionGroupsChangeCell;
        ColumnTags = sourceColumn.ColumnTags;
        AdminInfo = sourceColumn.AdminInfo;
        ColumnSystemInfo = sourceColumn.ColumnSystemInfo;
        FilterOptions = sourceColumn.FilterOptions;
        IgnoreAtRowFilter = sourceColumn.IgnoreAtRowFilter;
        FixedColumnWidth = sourceColumn.FixedColumnWidth;
        AfterEditAutoCorrect = sourceColumn.AfterEditAutoCorrect;
        AutoFilterJoker = sourceColumn.AutoFilterJoker;
        ColumnKeyOfLinkedTable = sourceColumn.ColumnKeyOfLinkedTable;
        LinkedCellFilter = sourceColumn.LinkedCellFilter;
        AfterEditAutoReplace = sourceColumn.AfterEditAutoReplace;
        this.GetStyleFrom(sourceColumn);
        SaveContent = sourceColumn.SaveContent;
        CaptionGroup1 = sourceColumn.CaptionGroup1;
        CaptionGroup2 = sourceColumn.CaptionGroup2;
        CaptionGroup3 = sourceColumn.CaptionGroup3;
        LinkedTableTableName = sourceColumn.LinkedTableTableName;
        return string.Empty;
    }

    /// <summary>
    /// Legt die fehlende Unique-Definition für die im Zell-Filter gefilterten
    /// Spalten im Tabellenkopf der Ziel-Tabelle an. Liefert true, wenn eine
    /// Definition neu angelegt wurde.
    /// </summary>
    public bool CreateLinkedCellUniqueDefinition() {
        if (LinkedTable is not { IsDisposed: false } l_tb) { return false; }
        if (!string.IsNullOrEmpty(l_tb.IsValueEditable(TableDataType.UniqueValues, TableChunk.Chunk_Master))) { return false; }

        var keys = LinkedCellFilterTargetColumnNames(l_tb);
        if (keys.Count == 0) { return false; }
        if (l_tb.UniqueValues.Any(uvd => UniqueDefinitionMatchesKeys(uvd, keys))) { return false; }

        // Chunk-Spalte analog UniqueValueDefinition.Repair aufnehmen, damit die
        // Definition bei nachfolgenden Reparaturen stabil bleibt
        var cols = l_tb.Column.Where(cc => cc is { IsDisposed: false } occ && keys.Contains(occ._keyName)).ToList();
        if (l_tb.Column.ChunkValueColumn is { IsDisposed: false } cvc && !cols.Contains(cvc)) { cols.Add(cvc); }

        var neu = new UniqueValueDefinition(l_tb, cols);

        // Formatgerechte Aufnahme: Legacy überschreibt den ganzen Satz,
        // binär läuft die Aufnahme granular je Definition.
        l_tb.UniqueValues = new UniqueValueCollection(l_tb, [.. l_tb.UniqueValues, neu]);

        return true;
    }

    public string DefaultValueForColumn() {
        if (ScriptType is ScriptType.Numeral or ScriptType.Numeral_Readonly) { return "0"; }

        if (ScriptType is ScriptType.Bool or ScriptType.Bool_Readonly) { return "-"; }

        if (SortType is SortierTyp.ZahlenwertInt or SortierTyp.ZahlenwertFloat) { return "0"; }

        if (SortType is SortierTyp.Datum_Uhrzeit) { return "01.01.1900 00:00:00"; }

        if (_minTextLength < 1) { return string.Empty; }

        return "-";
    }

    public void DisableAllEditing() {
        _controlStrategy = "None";
        _editableWithTextInput = false;
        _editAllowedDespiteLock = false;
        _showValuesOfOtherCellsInDropdown = false;
        _permissionGroupsChangeCell.Clear();
        _dropDownItems.Clear();
    }

    public void Dispose() {
        // Ändern Sie diesen Code nicht. Fügen Sie Bereinigungscode in der Methode "Dispose(bool disposing)" ein.
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    public bool DropdownItemsOfOtherCellsAllowed() {
        if (_relationType == RelationType.DropDownValues) { return false; }
        return true;
    }

    public bool EmptyPossible() {
        if (_isFirst) { return false; }

        return true;
    }

    public string ErrorReason() {
        if (IsDisposed || Table is not { IsDisposed: false } tb) { return TableDisposed; }
        return ErrorReason_KeyAndSizes(tb)
            ?? ErrorReason_ScriptType(tb)
            ?? ErrorReason_Relations(tb)
            ?? ErrorReason_Filters()
            ?? ErrorReason_NoSaveContent()
            ?? ErrorReason_SpecialColumns()
            ?? ErrorReason_RelationshipToFirst(tb)
            ?? ErrorReason_Multiline()
            ?? ErrorReason_Editing()
            ?? ErrorReason_PostChecks()
            ?? ErrorReason_ChapterColumn()
            ?? string.Empty;
    }

    public List<(string value, RowItem row)> GetCellContentsSortedByLength() {
        if (IsDisposed || Table is not { IsDisposed: false } tb) { return []; }

        var dict = new Dictionary<string, RowItem>(StringComparer.OrdinalIgnoreCase);

        foreach (var row in tb.Row) {
            var cellValue = row.CellGetString(this);
            if (string.IsNullOrWhiteSpace(cellValue)) { continue; }

            dict[cellValue] = row;
        }

        var result = dict.Select(kvp => (kvp.Key, kvp.Value)).ToList();
        result.Sort((a, b) => b.Key.Length.CompareTo(a.Key.Length));

        return result;
    }

    public void Invalidate_ColumAndContent() {
        if (IsDisposed || Table is not { IsDisposed: false }) { return; }
        Invalidate_LinkedTable();
        Table.OnViewChanged();
    }

    /// <summary>
    /// Gibt an, ob diese Spalte in mindestens einer Spaltenanordnung als Kapitel-Spalte
    /// (ColumnViewCollection.ColumnForChapter) verwendet wird.
    /// </summary>
    public bool IsChapterColumn() {
        if (Table is not { IsDisposed: false } tb) { return false; }
        foreach (var ca in tb.ColumnArrangements) {
            if (ca.ColumnForChapter == this) { return true; }
        }
        return false;
    }

    string IEditable.IsNowEditable() {
        if (Table is not { IsDisposed: false } tb) { return "Tabelle verworfen"; }
        return tb.IsValueEditable(TableDataType.ColumnKey, string.Empty);
    }

    public bool IsSystemColumn() =>
        _keyName is SystemColumnKeys.Correct or
            SystemColumnKeys.Changer or
            SystemColumnKeys.Creator or
            SystemColumnKeys.DateCreated or
            SystemColumnKeys.DateChanged or
            SystemColumnKeys.Locked or
            SystemColumnKeys.RowState or
            SystemColumnKeys.RowKey or
            SystemColumnKeys.RowSortIndex or
            SystemColumnKeys.CreateComment or
            SystemColumnKeys.ChangeComment;

    public bool MayHaveDropDown() {
        return _relationType == RelationType.DropDownValues
            || _showValuesOfOtherCellsInDropdown
            || _dropDownItems.Count > 0;
    }

    public bool MultilinePossible() {
        if (_value_for_Chunk != ChunkType.None) { return false; }
        if (_relationType == RelationType.DropDownValues) { return false; }
        return true;
    }

    public string ReadableText() {
        if (IsDisposed || Table is not { IsDisposed: false }) { return string.Empty; }

        var ret = _caption;
        if (Table.Column.Any(thisColumnItem => thisColumnItem is not null && thisColumnItem != this && string.Equals(thisColumnItem.Caption, _caption, StringComparison.OrdinalIgnoreCase))) {
            if (!string.IsNullOrEmpty(_captionGroup3)) {
                ret = _captionGroup3 + "/" + ret;
            }
            if (!string.IsNullOrEmpty(_captionGroup2)) {
                ret = _captionGroup2 + "/" + ret;
            }
            if (!string.IsNullOrEmpty(_captionGroup1)) {
                ret = _captionGroup1 + "/" + ret;
            }
        }
        ret = ret.Replace('\n', '\r').Replace("\r\r", "\r");
        var i = ret.IndexOf("-\r", StringComparison.Ordinal);
        if (i > 0 && i < ret.Length - 2) {
            var tzei = ret[i + 2];
            if (char.IsLetter(tzei)) {
                ret = ret[..i] + ret[(i + 2)..];
            }
        }
        return ret.Replace('\r', ' ').Replace("  ", " ").TrimEnd(':');
    }

    public void Repair() {
        if (Table is not { IsDisposed: false } tb) { return; }
        if (!string.IsNullOrEmpty(tb.IsValueEditable(TableDataType.ColumnKey, TableChunk.Chunk_Master))) { return; }

        if (!Enum.IsDefined(typeof(ScriptType), _scriptType)) { ScriptType = ScriptType.Nicht_vorhanden; }

        // Chunk-Spalte: Alles Zurücksetzen, was mit dem Chunking unvereinbar
        // oder unnötig ist, damit gültige Chunk-Werte geliefert werden.
        if (_value_for_Chunk != ChunkType.None) {
            MultiLine = false;
            IsFirst = false;
            IsKeyColumn = false;
            Relationship_to_First = false;
            RelationType = RelationType.None;
            LinkedTableTableName = string.Empty;
            ColumnKeyOfLinkedTable = string.Empty;
            _linkedCellFilter.Clear();
            AutoFilterJoker = string.Empty;
            IgnoreAtRowFilter = true;
            FilterOptions = FilterOptions.Enabled | FilterOptions.TextFilterEnabled;
            SaveContent = true;

            if (_scriptType is not ScriptType.String_Readonly and not ScriptType.Bool_Readonly and not ScriptType.List_Readonly and not ScriptType.Numeral_Readonly and not ScriptType.Nicht_vorhanden) {
                ScriptType = ScriptType.String_Readonly;
            }
        }

        if (MaxTextLength < MaxTextLineLength) { MaxTextLength = MaxTextLineLength; }

        // Bei einzeiligen Spalten Zeilenumbrüche automatisch verbieten
        if (!_multiLine) {
            _forbiddenChars = (_forbiddenChars + "\r\n").DistinctCharsSorted();
        }

        PermissionGroupsChangeCell = RepairUserGroups(PermissionGroupsChangeCell).AsReadOnly();

        // Systemspalten nicht anfassen: ResetSystemToDefault setzt deren Wert,
        // ein Reset auf 0 hier würde über die Property ein unnötiges ChangeData auslösen
        if (!IsSystemColumn()) {
            _minTextLength = 0;

            if (_scriptType is ScriptType.Bool or ScriptType.Numeral) {
                _minTextLength = 1;
            }

            if (_isFirst) { _minTextLength = 1; }
        }

        // Ähnlichkeits-Gewichtung: First-, Chunk- und Unique-Spalten fließen nie
        // in die Ähnlichkeits-Suche ein; Systemspalten setzt ResetSystemToDefault auf 0
        if (_isFirst || _value_for_Chunk != ChunkType.None || tb.UniqueValues.Any(uvd => uvd.KeyColumns.Contains(this))) {
            _similarityWeight = 0f;
        }

        RepairControlStrategy();

        ResetSystemToDefault(false);

        //if (_controlStrategy == "None") { DisableAllEditing(); }

        CheckIfIAmAKeyColumn();

        SystemInfoReset(false);
    }

    public void ResetSystemToDefault(bool allDefaultValues) {
        if (!IsSystemColumn()) { return; }
        // ACHTUNG: Die setOpticalToo Befehle OHNE _, die müssen geloggt werden.
        if (allDefaultValues) {
            LineStyleLeft = ColumnLineStyle.Dünn;
            LineStyleRight = ColumnLineStyle.Ohne;
            ForeColor = System.Drawing.Color.FromArgb(0, 0, 0);
            //CaptionBitmapCode = null;
        }

        _saveContent = true;
        _similarityWeight = 0f; // Systemspalten zählen nie zur Ähnlichkeits-Suche

        //_relationType = RelationType.None;

        switch (_keyName) {
            case SystemColumnKeys.Creator:
                _minTextLength = 1;
                _isFirst = false;
                _maxTextLineLength = 20;
                _maxTextLength = 20;
                if (allDefaultValues) {
                    this.GetStyleFrom(TextOneLineColumnFormat.Instance); // HIer ColumnFormat
                    Caption = "Ersteller";
                    ShowValuesOfOtherCellsInDropdown = true;
                    ForeColor = System.Drawing.Color.FromArgb(0, 0, 128);
                    BackColor = System.Drawing.Color.FromArgb(185, 186, 255);
                }

                break;

            case SystemColumnKeys.CreateComment:
                _relationship_to_First = false;
                _relationType = RelationType.None;
                _value_for_Chunk = ChunkType.None;
                _isKeyColumn = false;
                _isFirst = false;
                _ignoreAtRowFilter = true;
                if (_scriptType is not ScriptType.String_Readonly and not ScriptType.List_Readonly) {
                    _scriptType = ScriptType.Nicht_vorhanden;  // um Script-Prüfung zu reduzieren
                }
                _maxTextLineLength = 500;
                _maxTextLength = 500;
                if (allDefaultValues) {
                    this.GetStyleFrom(TextOneLineColumnFormat.Instance);
                    Caption = "Erstell-Kommentar";
                    ForeColor = System.Drawing.Color.FromArgb(0, 0, 128);
                    BackColor = System.Drawing.Color.FromArgb(185, 185, 255);
                }
                DisableAllEditing();
                break;

            case SystemColumnKeys.Changer:
                _minTextLength = 1;
                _relationship_to_First = false;
                _relationType = RelationType.None;
                _value_for_Chunk = ChunkType.None;
                _isKeyColumn = false;
                _isFirst = false;
                _ignoreAtRowFilter = true;
                _scriptType = ScriptType.Nicht_vorhanden;  // um Script-Prüfung zu reduzieren
                _maxTextLineLength = 20;
                _maxTextLength = 20;
                if (allDefaultValues) {
                    this.GetStyleFrom(TextOneLineColumnFormat.Instance); // HIer ColumnFormat
                    Caption = "Änderer";
                    ForeColor = System.Drawing.Color.FromArgb(0, 128, 0);
                    BackColor = System.Drawing.Color.FromArgb(185, 255, 185);
                }
                DisableAllEditing();
                break;

            case SystemColumnKeys.ChangeComment:
                _relationship_to_First = false;
                _relationType = RelationType.None;
                _value_for_Chunk = ChunkType.None;
                _isKeyColumn = false;
                _isFirst = false;
                _ignoreAtRowFilter = true;
                if (_scriptType is not ScriptType.String_Readonly and not ScriptType.List_Readonly) {
                    _scriptType = ScriptType.Nicht_vorhanden;  // um Script-Prüfung zu reduzieren
                }
                _maxTextLineLength = 500;
                _maxTextLength = 500;
                if (allDefaultValues) {
                    this.GetStyleFrom(TextOneLineColumnFormat.Instance);
                    Caption = "Änder-Kommentar";
                    ForeColor = System.Drawing.Color.FromArgb(0, 128, 0);
                    BackColor = System.Drawing.Color.FromArgb(185, 255, 185);
                }
                DisableAllEditing();
                break;

            case SystemColumnKeys.Chapter_Obsolete:
                KeyName = "CHAPTER";
                break;

            case SystemColumnKeys.DateCreated:
                _ignoreAtRowFilter = true;
                this.GetStyleFrom(Formats.DateTimeFormat.Instance); // Ja, Format, da wird der Script-Type nicht verändert
                if (allDefaultValues) {
                    this.GetStyleFrom(DateTimeColumnFormat.Instance); // HIer ColumnFormat
                    Caption = "Erstell-Datum";
                    ForeColor = System.Drawing.Color.FromArgb(0, 0, 128);
                    BackColor = System.Drawing.Color.FromArgb(185, 185, 255);
                    LineStyleLeft = ColumnLineStyle.Dick;
                }

                break;

            case SystemColumnKeys.RowKey:
                _minTextLength = 5;
                _ignoreAtRowFilter = true;
                if (_scriptType is not ScriptType.String_Readonly and not ScriptType.List_Readonly) {
                    _scriptType = ScriptType.Nicht_vorhanden; // Wichtig! Weil eine Routine ErrorCol !=0 den Wert setzt und evtl. eine Endlosschleife auslöst
                }
                _maxTextLineLength = 50;
                _maxTextLength = 50;
                if (allDefaultValues) {
                    this.GetStyleFrom(TextOneLineColumnFormat.Instance);
                    Caption = "Zeilen-Schlüssel";
                    ForeColor = System.Drawing.Color.FromArgb(0, 0, 128);
                    BackColor = System.Drawing.Color.FromArgb(185, 185, 255);
                }
                DisableAllEditing();
                break;

            case SystemColumnKeys.RowState:
                _isKeyColumn = false;
                _isFirst = false;
                _relationship_to_First = false;
                _relationType = RelationType.None;
                _value_for_Chunk = ChunkType.None;
                _ignoreAtRowFilter = true;
                this.GetStyleFrom(Formats.DateTimeFormat.Instance); // Ja, Format, da wird der Script-Type nicht verändert
                if (allDefaultValues) {
                    this.GetStyleFrom(DateTimeColumnFormat.Instance); // HIer ColumnFormat
                    Caption = "Zeilen-Status";
                    ForeColor = System.Drawing.Color.FromArgb(128, 0, 0);
                    BackColor = System.Drawing.Color.FromArgb(255, 185, 185);
                    //LineLeft = ColumnLineStyle.Dick;
                }
                _scriptType = ScriptType.Nicht_vorhanden;  // um Script-Prüfung zu reduzieren

                break;

            case SystemColumnKeys.RowColor_Obsolete:
                KeyName = "ROWCOLOROLD";
                Caption = "LÖSCHEN";
                AdminInfo = "Früher mal Zeilenfarbe, wird nun im Skript 'Vorbereiten' gesetzt.";
                break;

            case SystemColumnKeys.DateChanged:
                _isKeyColumn = false;
                _isFirst = false;
                _relationship_to_First = false;
                _relationType = RelationType.None;
                _value_for_Chunk = ChunkType.None;
                _ignoreAtRowFilter = true;

                this.GetStyleFrom(Formats.DateTimeWithMilliSecondsFormat.Instance); // Ja, Format, da wird der Script-Type nicht verändert
                _scriptType = ScriptType.Nicht_vorhanden; // um Script-Prüfung zu reduzieren
                _permissionGroupsChangeCell.Clear();

                if (allDefaultValues) {
                    this.GetStyleFrom(DateTimeColumnFormat.Instance); // HIer ColumnFormat
                    Caption = "Änder-Datum";
                    ForeColor = System.Drawing.Color.FromArgb(0, 128, 0);
                    BackColor = System.Drawing.Color.FromArgb(185, 255, 185);
                    LineStyleLeft = ColumnLineStyle.Dick;
                }
                DisableAllEditing();
                break;

            case SystemColumnKeys.Correct:
                _minTextLength = 1;
                _isFirst = false;
                _relationship_to_First = false;
                _relationType = RelationType.None;
                _value_for_Chunk = ChunkType.None;
                _autoFilterJoker = string.Empty;

                if (_scriptType is not ScriptType.String_Readonly and not ScriptType.Bool_Readonly and not ScriptType.List_Readonly) {
                    _scriptType = ScriptType.Nicht_vorhanden; // Wichtig! Weil eine Routine ErrorCol !=0 den Wert setzt und evtl. eine Endlosschleife auslöst
                }

                _linkedCellFilter.Clear();
                _maxTextLineLength = 1;
                _maxTextLength = 1;

                if (allDefaultValues) {
                    AdminInfo = "Diese Spalte kann nur über ein Skript bearbeitet<br>werden, mit dem Befehl 'SetError'";
                    Caption = "Fehlerfrei";
                    FilterOptions = FilterOptions.Enabled;
                    IgnoreAtRowFilter = true;
                    Align = AlignmentHorizontal.Rechts;
                    this.GetStyleFrom(BitColumnFormat.Instance); // HIer ColumnFormat
                    ForeColor = System.Drawing.Color.FromArgb(128, 0, 0);
                    BackColor = System.Drawing.Color.FromArgb(255, 185, 185);
                    LineStyleLeft = ColumnLineStyle.Dick;
                }
                DisableAllEditing();
                break;

            case SystemColumnKeys.Locked:
                _minTextLength = 1;
                _isFirst = false;
                _relationship_to_First = false;
                _relationType = RelationType.None;
                _value_for_Chunk = ChunkType.None;
                _filterOptions = FilterOptions.Enabled;
                _autoFilterJoker = string.Empty;
                _ignoreAtRowFilter = true;
                _align = AlignmentHorizontal.Zentriert;
                _maxTextLineLength = 1;
                _maxTextLength = 1;
                _editableWithTextInput = false;

                if (allDefaultValues) {
                    this.GetStyleFrom(BitColumnFormat.Instance); // HIer ColumnFormat
                    _quickInfo = "Eine abgeschlossene Zeile kann<br>nicht mehr bearbeitet werden.";
                    _controlStrategy = "Listbox";
                    _editAllowedDespiteLock = true;
                    _dropDownItems.AddIfNotExists("+");
                    _dropDownItems.AddIfNotExists("-");

                    Caption = "Abgeschlossen";
                    ForeColor = System.Drawing.Color.FromArgb(128, 0, 0);
                    BackColor = System.Drawing.Color.FromArgb(255, 185, 185);
                }
                break;

            case SystemColumnKeys.RowSortIndex:
                _minTextLength = 1;
                _isFirst = false;
                _isKeyColumn = false;
                _relationship_to_First = false;
                _relationType = RelationType.None;
                _value_for_Chunk = ChunkType.None;
                _maxTextLineLength = 19;
                _maxTextLength = 19;
                _sortType = SortierTyp.ZahlenwertInt;
                _ignoreAtRowFilter = true;
                _scriptType = ScriptType.Nicht_vorhanden; // Keine Änderungen an der Zeile erkennen

                this.GetStyleFrom(Formats.LongOnlyPositiveFormat.Instance);
                if (allDefaultValues) {
                    _permissionGroupsChangeCell.Clear(); // Nur bei Neuanlage leeren — konfigurierte Rechte bleiben über Load/Repair erhalten
                    Align = AlignmentHorizontal.Rechts;
                    Caption = "Zeile";
                    DefaultRenderer = "Button";
                    RendererSettings = "{ClassId=\"Button\", ShowCellValue=+, Padding={-4, -2}}";
                    ForeColor = System.Drawing.Color.FromArgb(0, 0, 0);
                    BackColor = System.Drawing.Color.FromArgb(255, 255, 255);
                }
                break;

            default:
                Develop.DebugPrint("Unbekannte Kennung: " + _keyName);
                break;
        }
    }

    public bool SpellCheckingPossible() {
        if (_relationType == RelationType.DropDownValues) { return false; }
        if (_value_for_Chunk != ChunkType.None) { return false; }

        return true;
    }

    /// <summary>
    /// Erstellt einen Statistikbericht der vorkommenden Werte dieser Spalte,
    /// absteigend sortiert nach Häufigkeit.
    /// </summary>
    public string Statistik(ICollection<RowItem> rows, bool ignoreMultiLine) {
        if (IsDisposed || Table is not { IsDisposed: false }) { return string.Empty; }

        if (rows.Count < 1) { return string.Empty; }

        var d = new Dictionary<string, int>();

        var values = new List<string>();

        foreach (var thisRow in rows) {
            if (ignoreMultiLine) {
                var keyValue = thisRow.CellGetString(this);
                if (string.IsNullOrEmpty(keyValue)) { values.Add("[empty]"); } else {
                    values.Add(keyValue.Replace('\r', ';'));
                }
            } else {
                var keyValue = thisRow.CellGetList(this);
                if (keyValue.Count == 0) { values.Add("[empty]"); } else {
                    values.AddRange(keyValue);
                }
            }
        }

        foreach (var keyValue in values) {
            if (d.TryGetValue(keyValue, out var existingCount)) {
                d.Remove(keyValue);
            }
            d.Add(keyValue, existingCount + 1);
        }

        List<string> l =
        [
            "Statistik der vorkommenden Werte der Spalte: " + ReadableText(),
            " - nur aktuell angezeigte Zeilen",
            ignoreMultiLine ? " - Zelleninhalte werden als ganzes behandelt" : " - Zelleninhalte werden gesplittet",
            " "
        ];

        do {
            var maxCount = 0;
            var keyValue = string.Empty;

            foreach (var thisKey in d) {
                if (thisKey.Value > maxCount) {
                    keyValue = thisKey.Key;
                    maxCount = thisKey.Value;
                }
            }

            d.Remove(keyValue);
            l.Add(maxCount + " - " + keyValue);
        } while (d.Count > 0);

        return string.Join("\r\n", l);
    }

    public double? Summe(FilterCollection fc) => Summe(fc.Rows);

    public double? Summe(IEnumerable<RowItem>? rows) {
        if (rows is null) { return null; }

        double summ = 0;
        foreach (var thisrow in rows) {
            var val = thisrow.CellGetString(this);
            if (!val.IsNumeral()) { return null; }
            summ += DoubleParse(val);
        }
        return summ;
    }

    public QuickImage? SymbolForReadableText() {
        if (IsDisposed) { return QuickImage.Get(ImageCode.Warnung); }
        if (IsDisposed || Table is not { IsDisposed: false } tb) { return QuickImage.Get(ImageCode.Warnung); }

        if (this == tb.Column.SysRowChanger) { return QuickImage.Get(ImageCode.Person); }
        if (this == tb.Column.SysRowCreator) { return QuickImage.Get(ImageCode.Person); }
        if (this == tb.Column.SysRowCreateDate) { return QuickImage.Get(ImageCode.Uhr); }
        if (this == tb.Column.SysRowChangeDate) { return QuickImage.Get(ImageCode.Uhr); }

        if (this == tb.Column.SysLocked) { return QuickImage.Get(ImageCode.Schloss); }

        if (this == tb.Column.SysCorrect) { return QuickImage.Get(ImageCode.Warnung); }

        if (_isFirst) { return QuickImage.Get(ImageCode.Stern, 16); }
        if (_isKeyColumn) { return QuickImage.Get(ImageCode.Schlüssel, 16); }

        if (_value_for_Chunk != ChunkType.None) { return QuickImage.Get(ImageCode.Diskette, 16); }

        if (_relationship_to_First) { return QuickImage.Get(ImageCode.Herz, 16); }

        if (_relationType == RelationType.CellValues) { return QuickImage.Get(ImageCode.Fernglas, 16); }

        if (!_saveContent) { return QuickImage.Get(ImageCode.Tabelle, 16); }

        var match = Format.AllFormats.Instances.FirstOrDefault(f => f.IsFormatIdenticalSoft(this));
        if (match is not null) { return match.SymbolForReadableText(); }

        if (MayHaveDropDown() && !_editableWithTextInput) {
            return QuickImage.Get("Pfeil_Unten_Scrollbar|14|||||0");
        }

        return _multiLine ? QuickImage.Get(ImageCode.Textfeld, 16, System.Drawing.Color.Red, System.Drawing.Color.Transparent) :
                       QuickImage.Get(ImageCode.Textfeld);
    }

    public void SystemInfoReset(bool always) {
        if (always || string.IsNullOrEmpty(ColumnSystemInfo)) {
            ColumnSystemInfo = "Seit UTC: " + DateTime.UtcNow.ToString5();
        }
    }

    public override string ToString() => IsDisposed ? string.Empty : _keyName + " -> " + Caption;

    /// <summary>
    /// CallByFileName Aufrufe werden nicht geprüft
    /// </summary>
    /// <returns></returns>
    public bool UsedInScript() {
        if (IsDisposed || Table is not { IsDisposed: false }) { return false; }

        foreach (var thiss in Table.EventScript) {
            if (thiss.Script.IndexOfWord(_keyName, 0, RegexOptions.IgnoreCase) >= 0) { return true; }
        }

        return false;
    }

    internal void Optimize() {
        if (!IsSystemColumn()) {
            // Maximale Text-Länge beeinflusst stark die Ladezeit vom Server
            var l = CalculatePreveredMaxCellLength(1.2f);
            if (l < MaxTextLength) { MaxTextLength = l; }

            if (MaxTextLineLength > MaxTextLength) { MaxTextLineLength = MaxTextLength; }

            // ScriptType beeinflusst, ob eine Zeile neu durchgerechnet werden muss nach einer Änderung dieser Zelle
            if (!UsedInScript()) {
                ScriptType = ScriptType.Nicht_vorhanden;
            }

            //// Beeinflussst stark den Áufbau bei großen Zeilen.
            //// Aber erst ab 20, da es ansonsten wenige verschiedene Einträge sind, es und es sich nicht reniert.
            //// Zudem können zu kleine Werte ein Berechnungsfehler sein
            //Invalidate_ContentWidth();
            //if (_contentwidth is int v && v > 20 && FixedColumnWidth == 0) {
            //    FixedColumnWidth = v;
            //}
        }
    }

    /// <summary>
    /// Setzt den Wert in die dazugehörige Variable.
    /// </summary>
    /// <param name="type"></param>
    /// <param name="value"></param>
    /// <returns></returns>
    internal string SetValueInternal(TableDataType type, string value) {
        if (type.IsObsolete()) { return string.Empty; }

        switch (type) {
            case TableDataType.ColumnKey: {
                    // Erst die Sammlung umschlüsseln; _keyName erst bei Erfolg ändern -
                    // sonst hätte das Item bei Fehlschlag einen Key, unter dem es in
                    // der Sammlung nicht mehr erreichbar ist.
                    var newKey = value.ToUpperInvariant();
                    var f = Table?.Column.ChangeKey(_keyName, newKey) ?? "Tabelle verworfen";

                    if (!string.IsNullOrEmpty(f)) {
                        var reason = $"Schwerer Spaltenkey Umbenennungsfehler, {f}";
                        Table?.Freeze(reason);
                        return reason;
                    }
                    _keyName = newKey;
                    break;
                }

            case TableDataType.ColumnCaption:
                _caption = value;
                break;

            case TableDataType.ForeColor:
                _foreColor = System.Drawing.Color.FromArgb(IntParse(value));
                break;

            case TableDataType.BackColor:
                _backColor = System.Drawing.Color.FromArgb(IntParse(value));
                break;

            case TableDataType.LineStyleLeft:
                _lineStyleLeft = (ColumnLineStyle)IntParse(value);
                break;

            case TableDataType.LineStyleRight:
                _lineStyleRight = (ColumnLineStyle)IntParse(value);
                break;

            case TableDataType.BackgroundStyle:
                _backgroundStyle = (ColumnBackgroundStyle)LongParse(value);
                break;

            case TableDataType.ColumnQuickInfo:
                _quickInfo = value;
                break;

            case TableDataType.CaptionGroup1:
                _captionGroup1 = value.RemoveChars("\r\n").Trim();
                break;

            case TableDataType.CaptionGroup2:
                _captionGroup2 = value.RemoveChars("\r\n").Trim();
                break;

            case TableDataType.CaptionGroup3:
                _captionGroup3 = value.RemoveChars("\r\n").Trim();
                break;

            case TableDataType.MultiLine:
                _multiLine = value.FromPlusMinus();
                break;

            case TableDataType.IsFirst:
                _isFirst = value.FromPlusMinus();
                Table?.Column.GetSystems();
                break;

            case TableDataType.IsKeyColumn:
                _isKeyColumn = value.FromPlusMinus();
                break;

            case TableDataType.Relationship_to_First:
                _relationship_to_First = value.FromPlusMinus();
                break;

            case TableDataType.DropDownItems:
                _dropDownItems.SplitAndCutByCr_QuickSortAndRemoveDouble(value);
                break;

            case TableDataType.LinkedCellFilter:
                _linkedCellFilter.Clear();
                _linkedCellFilter.AddRange(value.SplitAndCutByCr());
                break;

            case TableDataType.AutoReplaceAfterEdit:
                _afterEditAutoReplace.Clear();
                _afterEditAutoReplace.AddRange(LanguageTool.SortReplaceRules(value.SplitAndCutByCr()));
                break;

            case TableDataType.RegexCheck:
                _regexCheck = value;
                break;

            case TableDataType.ColumnTags:
                _columnTags = value;
                break;

            case TableDataType.AutoFilterJoker:
                _autoFilterJoker = value;
                break;

            case TableDataType.PermissionGroupsChangeCell:
                _permissionGroupsChangeCell.SplitAndCutByCr_QuickSortAndRemoveDouble(value);
                break;

            case TableDataType.AllowedChars:
                _allowedChars = value.DistinctCharsSorted();
                break;

            case TableDataType.MaxTextLineLength:
                _maxTextLineLength = IntParse(value);
                break;

            case TableDataType.FilterOptions:
                _filterOptions = (FilterOptions)IntParse(value);
                break;

            case TableDataType.RelationType:
                _relationType = (RelationType)IntParse(value);
                break;

            case TableDataType.Value_for_Chunk:
                _value_for_Chunk = (ChunkType)IntParse(value);
                Table?.Column.GetSystems();
                break;

            case TableDataType.IgnoreAtRowFilter:
                _ignoreAtRowFilter = value.FromPlusMinus();
                break;

            case TableDataType.SaveContent:
                _saveContent = value.FromPlusMinus();
                break;

            case TableDataType.EditableWithTextInput:
                _editableWithTextInput = value.FromPlusMinus();
                break;

            case TableDataType.ControlStrategy:
                _controlStrategy = value;
                break;

            case TableDataType.ControlStrategyParameter:
                _controlStrategyParameter = value.ParseAsJsonObject();
                SpellCheckingEnabled = _controlStrategyParameter.GetBool("spellcheckingenabled");
                TextFormatingAllowed = _controlStrategyParameter.GetBool("textformatingallowed");
                break;

            case TableDataType.MinTextLength:
                _minTextLength = IntParse(value);
                break;

            case TableDataType.ShowValuesOfOtherCellsInDropdown:
                _showValuesOfOtherCellsInDropdown = value.FromPlusMinus();
                break;

            case TableDataType.SortAndRemoveDoubleAfterEdit:
                _afterEditQuickSortRemoveDouble = value.FromPlusMinus();
                break;

            case TableDataType.AfterEditRound:
                _afterEditRound = IntParse(value);
                break;

            case TableDataType.FixedColumnWidth:
                _fixedColumnWidth = IntParse(value);
                break;

            case TableDataType.MaxTextLength:
                _maxTextLength = IntParse(value);
                break;

            case TableDataType.DoUcaseAfterEdit:
                _afterEditDoUCase = value.FromPlusMinus();
                break;

            case TableDataType.AutoCorrectAfterEdit:
                _afterEditAutoCorrect = value.FromPlusMinus();
                break;

            case TableDataType.ForbiddenChars:
                _forbiddenChars = value.DistinctCharsSorted();
                break;

            case TableDataType.ColumnAdminInfo:
                _adminInfo = value;
                break;

            case TableDataType.ColumnSystemInfo:
                _columnSystemInfo = value;
                break;

            case TableDataType.RendererSettings:
                _rendererSettings = value;
                break;

            case TableDataType.DefaultRenderer:
                _defaultRenderer = value;
                break;

            case TableDataType.CaptionBitmapCode:
                _captionBitmapCode = value;
                break;

            case TableDataType.LinkedTableTableName:
                _linkedTableTableName = value;
                Invalidate_LinkedTable();
                break;

            case TableDataType.DoOpticalTranslation:
                _doOpticalTranslation = (TranslationType)IntParse(value);
                break;

            case TableDataType.AdditionalFormatCheck:
                _additionalFormatCheck = (AdditionalCheck)IntParse(value);
                break;

            case TableDataType.ScriptType:
                _scriptType = (ScriptType)IntParse(value);
                Table?.Row.InvalidateAllCheckData();
                break;

            case TableDataType.EditAllowedDespiteLock:
                _editAllowedDespiteLock = value.FromPlusMinus();
                break;

            case TableDataType.ColumnKeyOfLinkedTable:

                _columnKeyOfLinkedTable = value.IsFormat(Formats.LongFormat.Instance, false) is { Length: > 0 } ? value : string.Empty;

                break;

            case TableDataType.SortType:
                _sortType = string.IsNullOrEmpty(value) ? SortierTyp.Original_String : (SortierTyp)LongParse(value);
                break;

            case TableDataType.SimilarityWeight:
                _similarityWeight = Math.Clamp(FloatParse(value), 0f, 2f);
                break;

            case TableDataType.ColumnAlign:
                var tmpalign = (AlignmentHorizontal)IntParse(value);
                if (tmpalign == (AlignmentHorizontal)(-1)) { tmpalign = AlignmentHorizontal.Links; }
                _align = tmpalign;
                break;

            default:
                if (!string.Equals(type.ToString(), ((int)type).ToString1(), StringComparison.Ordinal)) {
                    return "Interner Fehler: Für den Datentyp '" + type + "' wurde keine Laderegel definiert.";
                }
                break;
        }
        return string.Empty;
    }

    private static string KleineFehlerCorrect(string txt) {
        if (string.IsNullOrEmpty(txt)) { return string.Empty; }
        //if (TextFormatingAllowed) { txt = txt.HtmlSpecialToNormalChar(false); }
        string oTxt;
        do {
            oTxt = txt;
            if (oTxt.Contains(".at", StringComparison.OrdinalIgnoreCase)) { break; }
            if (oTxt.Contains(".de", StringComparison.OrdinalIgnoreCase)) { break; }
            if (oTxt.Contains(".com", StringComparison.OrdinalIgnoreCase)) { break; }
            if (oTxt.Contains("http", StringComparison.OrdinalIgnoreCase)) { break; }
            if (oTxt.Contains("ftp", StringComparison.OrdinalIgnoreCase)) { break; }
            if (oTxt.Contains(".xml", StringComparison.OrdinalIgnoreCase)) { break; }
            if (oTxt.Contains(".doc", StringComparison.OrdinalIgnoreCase)) { break; }
            if (oTxt.IsDateTime()) { break; }
            txt = txt.Replace("\r\n", "\r");
            // 1/2 l Milch
            // 3-5 Stunden
            // 180°C
            // Nach Zahlen KEINE leerzeichen einfügen. Es gibt so viele dinge.... 90er Schichtsalat
            txt = txt.Insert(' ', ',', "1234567890, \r");
            txt = txt.Insert(' ', '!', " !?)\r");
            txt = txt.Insert(' ', '?', " !?)\r");
            txt = txt.Insert(' ', '.', " 1234567890.!?/)\r");
            txt = txt.Insert(' ', ')', " .;!?\r");
            // txt = txt.Insert(" ", ";", " 1234567890\r"); ----> t&ouml;t gibt probleme
            txt = txt.Insert(' ', ':', "1234567890 \\/\r"); // auch 3:50 Uhr
            txt = txt.Replace(" °", "°");
            txt = txt.Replace(" .", ".");
            txt = txt.Replace(" ,", ",");
            txt = txt.Replace(" :", ":");
            txt = txt.Replace(" ?", "?");
            txt = txt.Replace(" !", "!");
            txt = txt.Replace(" )", ")");
            txt = txt.Replace("( ", "(");
            txt = txt.Replace("/ ", "/");
            txt = txt.Replace(" /", "/");
            txt = txt.Replace("\r ", "\r");
            txt = txt.Replace(" \r", "\r");
            txt = txt.Replace("     ", " "); // Wenn das hier nicht da ist, passieren wirklich fehler...
            txt = txt.Replace("    ", " ");
            txt = txt.Replace("   ", " "); // Wenn das hier nicht da ist, passieren wirklich fehler...
            txt = txt.Replace("  ", " ");
            txt = txt.Trim(' ');
            txt = txt.Trim('\r');
            txt = txt.TrimEnd('\t');
        } while (oTxt != txt);

        //if (TextFormatingAllowed) {
        //    txt = txt.CreateHtmlCodes(true);
        //    txt = txt.Replace("<br>", "\r");
        //}
        return txt;
    }

    /// <summary>
    /// Prüft, ob eine Unique-Definition exakt die referenzierten Schlüssel abdeckt.
    /// </summary>
    private static bool UniqueDefinitionMatchesKeys(UniqueValueDefinition uvd, HashSet<string> keys) => uvd.KeyColumns.Count == keys.Count && uvd.KeyColumns.All(kc => keys.Contains(kc._keyName));

    private void CheckIfIAmAKeyColumn() {
        Am_A_Key_For.Clear();

        if (IsDisposed || Table is not { IsDisposed: false } tb) { return; }

        foreach (var c in tb.Column) {
            if (c.RelationType == RelationType.CellValues) {
                foreach (var thisitem in c.LinkedCellFilter) {
                    var tmp = thisitem.SplitBy("|");

                    if (tmp[2].Contains($"~{_keyName}~", StringComparison.OrdinalIgnoreCase)) {
                        Am_A_Key_For.Add(c.KeyName);
                    }
                }
            }
        }
    }

    private void Dispose(bool disposing) {
        if (Interlocked.CompareExchange(ref _isDisposedFlag, 1, 0) != 0) { return; }

        if (disposing) {
            OnDisposed();
            Disposed = null;
            PropertyChanged = null;
            Table = null;
            Invalidate_LinkedTable();
        }

        _afterEditAutoReplace.Clear();
        _dropDownItems.Clear();
        _linkedCellFilter.Clear();
        _permissionGroupsChangeCell.Clear();
    }

    private string? ErrorReason_ChapterColumn() {
        if (Table is not { IsDisposed: false } tb) { return null; }
        if (!IsChapterColumn()) { return null; }
        if (!_multiLine) { return null; }

        // In Ansichten mit wiederholten Kapiteln darf die Kapitel-Spalte nicht mehrzeilig sein.
        if (tb.ColumnArrangements.Any(ca => ca is { IsDisposed: false, ChaptersUnique: false } && ca.ColumnForChapter == this)) {
            return ChapterColumnMultilineWithRepeat;
        }
        return null;
    }

    private string? ErrorReason_Editing() {
        if (SpellCheckingEnabled && !SpellCheckingPossible()) { return SpellCheckNotPossible; }

        if (_controlStrategy == "None") {
            // Mit PowerEdit ist auch ohne Bearbeitungsmethode Texteingabe möglich.
            if (_editableWithTextInput && Table is not { IsDisposed: false, PowerEdit: true }) { return NewValuesNeedMethod; }
            if (_editAllowedDespiteLock) { return EditDespiteLockNeedsMethod; }

            if (_permissionGroupsChangeCell.Count > 0) { return RemoveEditPermissions; }
            if (_showValuesOfOtherCellsInDropdown) { return DropdownNotSelectedAddAll; }
            if (_dropDownItems.Count > 0) { return DropdownNotSelectedItems; }
        }

        foreach (var thisS in _permissionGroupsChangeCell) {
            if (thisS.Contains('|')) { return InvalidGroupChar; }
            if (string.Equals(thisS, Administrator, StringComparison.OrdinalIgnoreCase)) { return AdministratorNotAllowed; }
        }

        if (_showValuesOfOtherCellsInDropdown && !DropdownItemsOfOtherCellsAllowed()) { return AddOtherCellsNotAllowed; }
        if (_minTextLength < 1 && !EmptyPossible()) { return EmptyNotAllowed; }
        return null;
    }

    private string? ErrorReason_Filters() {
        if (_filterOptions != FilterOptions.None && !_filterOptions.HasFlag(FilterOptions.Enabled)) { return FilterCombinationInvalid; }
        if (_filterOptions != FilterOptions.Enabled_OnlyAndAllowed && _filterOptions.HasFlag(FilterOptions.OnlyAndAllowed)) { return FilterCombinationInvalid; }
        if (_filterOptions != FilterOptions.Enabled_OnlyOrAllowed && _filterOptions.HasFlag(FilterOptions.OnlyOrAllowed)) { return FilterCombinationInvalid; }
        if (_filterOptions.HasFlag(FilterOptions.OnlyAndAllowed) || _filterOptions.HasFlag(FilterOptions.OnlyOrAllowed)) {
            if (!_multiLine) {
                return FilterRequiresMultiline;
            }
        }

        return null;
    }

    private string? ErrorReason_KeyAndSizes(Table tb) {
        if (string.IsNullOrEmpty(_keyName)) { return ColumnKeyUndefined; }
        if (!IsValidColumnKey(_keyName)) { return ColumnKeyInvalid; }
        if (_maxTextLength < _maxTextLineLength) { return CellSizeTooSmall; }
        if (_maxTextLength < 1) { return CellSizeTooSmall; }
        if (_maxTextLength > 4000) { return CellSizeTooLarge; }
        if (_maxTextLineLength > 4000) { return MaxLengthTooLarge; }
        if (_minTextLength > _maxTextLineLength) { return MinLengthGreaterThanMax; }

        if (tb.Column is { IsDisposed: false } col && col.Any(thisColumn => thisColumn != this && thisColumn is not null && string.Equals(_keyName, thisColumn._keyName, StringComparison.OrdinalIgnoreCase))) {
            return ColumnKeyDuplicate;
        }

        if (string.IsNullOrEmpty(_caption)) { return CaptionMissing; }
        if (_scriptType == ScriptType.undefiniert) { return ScriptTypeUndefined; }
        if (string.IsNullOrEmpty(_defaultRenderer)) { return RendererMissing; }
        return null;
    }

    private string? ErrorReason_Multiline() {
        if (_multiLine) {
            if (!MultilinePossible()) { return MultilineNotSupported; }
            if (_afterEditRound != -1) { return RoundOnlySingleLine; }
            if (_forbiddenChars.Contains('\r')) { return MultilineButCrForbidden; }
        } else {
            if (_afterEditQuickSortRemoveDouble) { return SortOnlyMultiline; }
            if (!_forbiddenChars.Contains('\r') || !_forbiddenChars.Contains('\n')) { return SingleLineNeedsCrLfForbidden; }
        }

        return null;
    }

    private string? ErrorReason_NoSaveContent() {
        if (_saveContent) { return null; }
        if (_fixedColumnWidth < 16) { return FixedWidthRequired; }
        if (!_ignoreAtRowFilter) { return MustIgnoreRowFilter; }
        if (_isKeyColumn) { return KeyColumnMustSaveContent; }
        if (_isFirst) { return FirstColumnMustSaveContent; }
        if (_value_for_Chunk != ChunkType.None) { return ChunkMustSaveContent; }
        if (_relationType != RelationType.None) { return LinkedMustSaveContent; }
        if (_relationship_to_First) { return RelationMustSaveContent; }
        return null;
    }

    private string? ErrorReason_PostChecks() {
        if (_afterEditRound > 5) { return RoundMaxFiveDecimals; }
        if (_filterOptions == FilterOptions.None) {
            if (!string.IsNullOrEmpty(_autoFilterJoker)) { return NoAutoFilterRemoveJoker; }
        }

        if (_relationType == RelationType.DropDownValues) {
            if (_afterEditRound != -1 || _afterEditAutoReplace.Count > 0 || _afterEditAutoCorrect || _afterEditDoUCase || _afterEditQuickSortRemoveDouble || !string.IsNullOrEmpty(_allowedChars)) {
                return RelationNoAutoEdit;
            }
        }

        if (_relationType != RelationType.None && Table?.UniqueValues is { } uv) {
            if (uv.Any(uvd => uvd.KeyColumns.Contains(this))) { return LinkedColumnInUniqueDefinition; }
        }

        if (IsInUniqueDefinition && _scriptType is not ScriptType.String_Readonly and not ScriptType.Bool_Readonly and not ScriptType.List_Readonly and not ScriptType.Numeral_Readonly and not ScriptType.Nicht_vorhanden) {
            return UniqueColumnScriptReadonly;
        }

        if (IsInUniqueDefinition && _multiLine) {
            return UniqueColumnNoMultiline;
        }

        if (_allowedChars is { Length: > 0 } && _forbiddenChars is { Length: > 0 } && _allowedChars.Intersect(_forbiddenChars).Any()) {
            return AllowedAndForbiddenOverlap;
        }

        if (_minTextLength < 1) {
            if (_scriptType is ScriptType.Bool or ScriptType.Numeral) { return ValueRequiredMissingScript; }
            if (_isFirst) { return ValueRequiredMissingFirst; }
        }

        return null;
    }

    private string? ErrorReason_Relations(Table tb) {
        if (_relationType != RelationType.None) {
            if (LinkedTable is not { IsDisposed: false } l_tb) { return LinkedTableMissing; }
            if (!l_tb.Unlocked) { return LinkedTableLocked; }
            if (tb == l_tb) { return CircularReference; }
            var c = l_tb.Column[_columnKeyOfLinkedTable];
            if (c is null) { return LinkedKeyColumnMissing; }
            if (LinkedCellFilter.Count == 0) {
                if (_relationType != RelationType.DropDownValues) {
                    return NoLinkedFilterDefined;
                }
            }

            if (_relationType == RelationType.CellValues) {
                if (_scriptType is not ScriptType.Nicht_vorhanden) {
                    return LinkedCellScriptInvalid;
                }

                var linkCheck = CellCollection.ValidateLinkedCellFilterConfig(l_tb, this);
                if (linkCheck.IsFailed) {
                    return $"{CellLinkError}: {linkCheck.FailedReason}";
                }

                // Alle im Zell-Filter referenzierten Spalten der Ziel-Tabelle sammeln
                var keys = LinkedCellFilterTargetColumnNames(l_tb);

                // Die referenzierte Kombination muss exakt als Unique-Definition in der Ziel-Tabelle existieren
                if (keys.Count > 0 && !l_tb.UniqueValues.Any(uvd => UniqueDefinitionMatchesKeys(uvd, keys))) {
                    return LinkedCellCombinationNeedsUniqueDefinition;
                }

                // Jede Ziel-Spalte, die in einer Unique-Definition steht, muss vom Zell-Filter erfasst werden

                foreach (var kc in l_tb.Column.ColumnsUsedInUniqueDefinition()) {
                    if (!keys.Contains(kc._keyName)) {
                        return LinkedCellFilterMissingUniqueColumn;
                    }
                }
            }
        } else {
            if (!string.IsNullOrEmpty(_columnKeyOfLinkedTable)) { return LinkedDataOnlyWithLinkedCells; }
        }

        return null;
    }

    private string? ErrorReason_RelationshipToFirst(Table tb) {
        if (!_relationship_to_First) { return null; }
        if (!_multiLine) { return RelationRequiresMultiline; }
        if (tb.Column.First == this) { return RelationNotAllowedOnFirstColumn; }
        return null;
    }

    private string? ErrorReason_ScriptType(Table tb) {
        if (_scriptType is not ScriptType.ListElement) { return null; }

        // Führende Nullen in der Endzahl verbieten: SP01 wäre dasselbe Element wie SP1
        var z = _keyName.Length;
        while (z > 0 && char.IsAsciiDigit(_keyName[z - 1])) { z--; }
        if (_keyName.Length - z > 1 && _keyName[z] == '0') { return ListElementNameLeadingZero; }

        if (!TrySplitListElementName(_keyName, out var basename, out _)) { return ListElementNameInvalid; }

        // Der Listen-Name darf nicht bereits von einer anderen Skript-Spalte verwendet werden
        if (tb.Column.Any(otherCol => otherCol != this
            && otherCol is { IsDisposed: false }
            && string.Equals(otherCol._keyName, basename, StringComparison.OrdinalIgnoreCase)
            && otherCol._scriptType is not (ScriptType.Nicht_vorhanden or ScriptType.undefiniert))) {
            return ListElementNameAlreadyUsed;
        }

        return null;
    }

    private string? ErrorReason_SpecialColumns() {
        if (_isFirst) {
            if (_relationship_to_First || _relationType != RelationType.None) {
                return FirstColumnNoRelation;
            }
        }

        if (_isKeyColumn) {
            if (_relationship_to_First) {
                return KeyColumnNoRowRelation;
            }

            if (_scriptType is not ScriptType.String_Readonly and not ScriptType.Bool_Readonly and not ScriptType.List_Readonly and not ScriptType.Numeral_Readonly and not ScriptType.Nicht_vorhanden &&
                _relationType != RelationType.CellValues) {
                return KeyColumnScriptReadonly;
            }
        }

        if (_value_for_Chunk != ChunkType.None) {
            if (!IsTableChunk(Table)) {
                return ChunkOnlyInCbcb;
            }

            if (_scriptType is not ScriptType.String_Readonly and not ScriptType.Bool_Readonly and not ScriptType.Nicht_vorhanden and not ScriptType.List_Readonly and not ScriptType.Numeral_Readonly) {
                return ChunkScriptReadonly;
            }

            if (!string.IsNullOrEmpty(_autoFilterJoker)) { return ChunkAutoFilterJokerInvalid; }
            if (_filterOptions.HasFlag(FilterOptions.ExtendedFilterEnabled)) { return ChunkExtendedFilterInvalid; }
            if (!_filterOptions.HasFlag(FilterOptions.TextFilterEnabled)) { return ChunkTextFilterRequired; }
            if (!_ignoreAtRowFilter) { return ChunkMustIgnoreRowFilter; }
            if (!_filterOptions.HasFlag(FilterOptions.Enabled)) { return ChunkAutoFilterRequired; }

            if (_relationship_to_First || _relationType != RelationType.None) {
                return ChunkNoRelation;
            }
        }

        return null;
    }

    private void Invalidate_LinkedTable() {
        Table? tableToCleanup = null;

        lock (_linkedTableLock) {
            tableToCleanup = _linkedTable;
            _linkedTable = null; // Sofort auf null setzen (fail-fast)
        }

        // Event-Abmeldung außerhalb des Locks um Deadlocks zu vermeiden
        if (tableToCleanup is not null) {
            try {
                tableToCleanup.Disposed -= LinkedTable_Disposed;
            } catch { }
        }
    }

    /// <summary>
    /// Sammelt die Schlüsselnamen der Ziel-Tabellen-Spalten, nach denen der
    /// Zell-Filter filtert (linke Seite der Filter-Definitionen).
    /// </summary>
    private HashSet<string> LinkedCellFilterTargetColumnNames(Table linkedTable) {
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var thisitem in LinkedCellFilter) {
            var tmp = thisitem.SplitBy("|");
            if (tmp.Length < 3) { continue; }
            if (linkedTable.Column[tmp[0]] is { IsDisposed: false } c) { keys.Add(c._keyName); }
        }
        return keys;
    }

    private void LinkedTable_Disposed(object? sender, System.EventArgs e) => Invalidate_LinkedTable();

    private void OnDisposed() => Disposed?.Invoke(this, System.EventArgs.Empty);

    private void OnPropertyChanged([CallerMemberName] string propertyName = "unknown") => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

    /// <summary>
    /// Berechnet eine fehlende ControlStrategy aus den Spaltenattributen.
    /// Läuft nur in Repair(), wenn alle Attribute geparst sind.
    /// </summary>
    private void RepairControlStrategy() {
        if (!string.IsNullOrEmpty(_controlStrategy)) { return; }

        if (!_editableWithTextInput) {
            DisableAllEditing();
            _controlStrategy = "None";
            return;
        }

        var hasItems = _dropDownItems.Count > 0 || _showValuesOfOtherCellsInDropdown;
        _controlStrategy = hasItems ? "TextBoxSuggestions" : "Textbox";
    }

    private void SubscribeLinkedTableEvents(Table newTable) {
        // Event-Registrierung vor dem Lock
        newTable.Disposed += LinkedTable_Disposed;
    }

    #region IFragmentStoreable

    /// <summary>
    /// Zähler der aktiven SuppressEvents-Aufrufe; Werte größer 0 unterdrücken FragmentChanged.
    /// </summary>
    private int _eventsSuppressCount;

    /// <summary>
    /// Zeigt an, ob FragmentChanged-Events aktuell unterdrückt sind.
    /// </summary>
    public bool IsEventsSuppressed => _eventsSuppressCount > 0;

    /// <summary>
    /// Unterdrückt FragmentChanged-Events; zählbasiert, also verschachtelbar — jedes SuppressEvents braucht ein ResumeEvents.
    /// </summary>
    public void SuppressEvents() => _eventsSuppressCount++;

    /// <summary>
    /// Hebt die Unterdrückung von SuppressEvents wieder auf.
    /// </summary>
    public void ResumeEvents() {
        if (_eventsSuppressCount > 0) { _eventsSuppressCount--; }
    }

    /// <summary>
    /// Bubbling-Event für Fragment-Änderungen (Pendant zu PropertyChanged).
    /// </summary>
    public event EventHandler<FragmentChangedEventArgs>? FragmentChanged;

    /// <summary>
    /// Schreibt alle Spalten-Werte als Fragment-Sätze; der ColumnKey kommt zuerst,
    /// da er die Spalte beim Laden anlegt. Eine Spalte hat keine Sub-Items.
    /// </summary>
    public bool SerializeCore(Stream stream, int depth) {
        if (IsDisposed) { return true; }

        var allok = true;

        allok &= FragmentRecord.Append(stream, depth, ColumnFragmentType.ColumnKey, KeyName);
        allok &= FragmentRecord.Append(stream, depth, ColumnFragmentType.IsFirst, IsFirst);
        allok &= FragmentRecord.Append(stream, depth, ColumnFragmentType.IsKeyColumn, IsKeyColumn);
        allok &= FragmentRecord.Append(stream, depth, ColumnFragmentType.ColumnCaption, Caption);
        allok &= FragmentRecord.Append(stream, depth, ColumnFragmentType.DefaultRenderer, DefaultRenderer);
        allok &= FragmentRecord.Append(stream, depth, ColumnFragmentType.RendererSettings, RendererSettings);
        allok &= FragmentRecord.Append(stream, depth, ColumnFragmentType.CaptionGroup1, CaptionGroup1);
        allok &= FragmentRecord.Append(stream, depth, ColumnFragmentType.CaptionGroup2, CaptionGroup2);
        allok &= FragmentRecord.Append(stream, depth, ColumnFragmentType.CaptionGroup3, CaptionGroup3);
        allok &= FragmentRecord.Append(stream, depth, ColumnFragmentType.MultiLine, MultiLine);
        allok &= FragmentRecord.Append(stream, depth, ColumnFragmentType.SortAndRemoveDoubleAfterEdit, AfterEditQuickSortRemoveDouble);
        allok &= FragmentRecord.Append(stream, depth, ColumnFragmentType.DoUcaseAfterEdit, AfterEditDoUCase);
        allok &= FragmentRecord.Append(stream, depth, ColumnFragmentType.AutoCorrectAfterEdit, AfterEditAutoCorrect);
        allok &= FragmentRecord.Append(stream, depth, ColumnFragmentType.AfterEditRound, AfterEditRound);
        allok &= FragmentRecord.Append(stream, depth, ColumnFragmentType.MaxTextLength, MaxTextLength);
        allok &= FragmentRecord.Append(stream, depth, ColumnFragmentType.FixedColumnWidth, FixedColumnWidth);
        allok &= FragmentRecord.Append(stream, depth, ColumnFragmentType.ForbiddenChars, ForbiddenChars);
        allok &= FragmentRecord.Append(stream, depth, ColumnFragmentType.SaveContent, SaveContent);
        allok &= FragmentRecord.Append(stream, depth, ColumnFragmentType.FilterOptions, (int)FilterOptions);
        allok &= FragmentRecord.Append(stream, depth, ColumnFragmentType.AutoFilterJoker, AutoFilterJoker);
        allok &= FragmentRecord.Append(stream, depth, ColumnFragmentType.IgnoreAtRowFilter, IgnoreAtRowFilter);
        allok &= FragmentRecord.Append(stream, depth, ColumnFragmentType.ControlStrategy, ControlStrategy);
        allok &= FragmentRecord.Append(stream, depth, ColumnFragmentType.ControlStrategyParameter, ControlStrategyParameter);
        allok &= FragmentRecord.Append(stream, depth, ColumnFragmentType.EditableWithTextInput, EditableWithTextInput);
        allok &= FragmentRecord.Append(stream, depth, ColumnFragmentType.Relationship_to_First, Relationship_to_First);
        allok &= FragmentRecord.Append(stream, depth, ColumnFragmentType.ForeColor, ForeColor);
        allok &= FragmentRecord.Append(stream, depth, ColumnFragmentType.BackColor, BackColor);
        allok &= FragmentRecord.Append(stream, depth, ColumnFragmentType.LineStyleLeft, (int)LineStyleLeft);
        allok &= FragmentRecord.Append(stream, depth, ColumnFragmentType.LineStyleRight, (int)LineStyleRight);
        allok &= FragmentRecord.Append(stream, depth, ColumnFragmentType.BackgroundStyle, (long)BackgroundStyle);
        allok &= FragmentRecord.Append(stream, depth, ColumnFragmentType.RelationType, (int)RelationType);
        allok &= FragmentRecord.Append(stream, depth, ColumnFragmentType.Value_for_Chunk, (int)Value_for_Chunk);
        allok &= FragmentRecord.Append(stream, depth, ColumnFragmentType.DropDownItems, DropDownItems);
        allok &= FragmentRecord.Append(stream, depth, ColumnFragmentType.LinkedCellFilter, LinkedCellFilter);
        allok &= FragmentRecord.Append(stream, depth, ColumnFragmentType.AutoReplaceAfterEdit, AfterEditAutoReplace);
        allok &= FragmentRecord.Append(stream, depth, ColumnFragmentType.RegexCheck, RegexCheck);
        allok &= FragmentRecord.Append(stream, depth, ColumnFragmentType.MinTextLength, MinTextLength);
        allok &= FragmentRecord.Append(stream, depth, ColumnFragmentType.ShowValuesOfOtherCellsInDropdown, ShowValuesOfOtherCellsInDropdown);
        allok &= FragmentRecord.Append(stream, depth, ColumnFragmentType.ColumnQuickInfo, QuickInfo);
        allok &= FragmentRecord.Append(stream, depth, ColumnFragmentType.ColumnAdminInfo, AdminInfo);
        allok &= FragmentRecord.Append(stream, depth, ColumnFragmentType.CaptionBitmapCode, CaptionBitmapCode);
        allok &= FragmentRecord.Append(stream, depth, ColumnFragmentType.AllowedChars, AllowedChars);
        allok &= FragmentRecord.Append(stream, depth, ColumnFragmentType.MaxTextLineLength, MaxTextLineLength);
        allok &= FragmentRecord.Append(stream, depth, ColumnFragmentType.PermissionGroupsChangeCell, PermissionGroupsChangeCell);
        allok &= FragmentRecord.Append(stream, depth, ColumnFragmentType.ColumnTags, ColumnTags);
        allok &= FragmentRecord.Append(stream, depth, ColumnFragmentType.EditAllowedDespiteLock, EditAllowedDespiteLock);
        allok &= FragmentRecord.Append(stream, depth, ColumnFragmentType.LinkedTableTableName, LinkedTableTableName);
        allok &= FragmentRecord.Append(stream, depth, ColumnFragmentType.DoOpticalTranslation, (int)DoOpticalTranslation);
        allok &= FragmentRecord.Append(stream, depth, ColumnFragmentType.AdditionalFormatCheck, (int)AdditionalFormatCheck);
        allok &= FragmentRecord.Append(stream, depth, ColumnFragmentType.ScriptType, (int)ScriptType);
        allok &= FragmentRecord.Append(stream, depth, ColumnFragmentType.ColumnKeyOfLinkedTable, ColumnKeyOfLinkedTable);
        allok &= FragmentRecord.Append(stream, depth, ColumnFragmentType.ColumnAlign, (int)Align);
        allok &= FragmentRecord.Append(stream, depth, ColumnFragmentType.SortType, (int)SortType);
        allok &= FragmentRecord.Append(stream, depth, ColumnFragmentType.SimilarityWeight, SimilarityWeight);
        allok &= FragmentRecord.Append(stream, depth, ColumnFragmentType.ColumnSystemInfo, ColumnSystemInfo);

        return allok;
    }

    /// <summary>
    /// Verständlicher Name eines Empfänger-Typs im eigenen Zahlraum; unbekannte
    /// Werte liefern die Zahl.
    /// </summary>
    public static string GetNameOf(ReadOnlySpan<FragmentRecord> path) => ((ColumnFragmentType)path[^1].LeafType).ToString();

    /// <summary>
    /// Verarbeitet den Spalten-Block; die Blatt-Typen spiegeln die TableDataType-Werte (Versatz -100).
    /// </summary>
    public bool DeserializeThis(Stream stream, FragmentRecord record) {
        switch ((ColumnFragmentType)record.LeafType) {
            case ColumnFragmentType.ColumnKey: {
                    // Erst die Sammlung umschlüsseln; _keyName erst bei Erfolg ändern -
                    // sonst hätte das Item bei Fehlschlag einen Key, unter dem es in
                    // der Sammlung nicht mehr erreichbar ist.
                    var newKey = record.StringContent.ToUpperInvariant();
                    var f = Table?.Column.ChangeKey(_keyName, newKey) ?? "Tabelle verworfen";

                    if (!string.IsNullOrEmpty(f)) {
                        Table?.Freeze($"Schwerer Spaltenkey Umbenennungsfehler, {f}");
                        return false;
                    }

                    _keyName = newKey;
                    break;
                }

            case ColumnFragmentType.ColumnCaption:
                _caption = record.StringContent;
                break;

            case ColumnFragmentType.ForeColor:
                _foreColor = record.ColorContent;
                break;

            case ColumnFragmentType.BackColor:
                _backColor = record.ColorContent;
                break;

            case ColumnFragmentType.LineStyleLeft:
                _lineStyleLeft = (ColumnLineStyle)record.IntContent;
                break;

            case ColumnFragmentType.LineStyleRight:
                _lineStyleRight = (ColumnLineStyle)record.IntContent;
                break;

            case ColumnFragmentType.BackgroundStyle:
                _backgroundStyle = (ColumnBackgroundStyle)record.LongContent;
                break;

            case ColumnFragmentType.ColumnQuickInfo:
                _quickInfo = record.StringContent;
                break;

            case ColumnFragmentType.CaptionGroup1:
                _captionGroup1 = record.StringContent.RemoveChars("\r\n").Trim();
                break;

            case ColumnFragmentType.CaptionGroup2:
                _captionGroup2 = record.StringContent.RemoveChars("\r\n").Trim();
                break;

            case ColumnFragmentType.CaptionGroup3:
                _captionGroup3 = record.StringContent.RemoveChars("\r\n").Trim();
                break;

            case ColumnFragmentType.MultiLine:
                _multiLine = record.BoolContent;
                break;

            case ColumnFragmentType.IsFirst:
                _isFirst = record.BoolContent;
                Table?.Column.GetSystems();
                break;

            case ColumnFragmentType.IsKeyColumn:
                _isKeyColumn = record.BoolContent;
                break;

            case ColumnFragmentType.Relationship_to_First:
                _relationship_to_First = record.BoolContent;
                break;

            case ColumnFragmentType.DropDownItems:
                // ListSet-Einträge oder Altformat (CR-Liste); die Domäne normalisiert CR-verbunden
                _dropDownItems.SplitAndCutByCr_QuickSortAndRemoveDouble(string.Join('\r', record.ListContent));
                break;

            case ColumnFragmentType.LinkedCellFilter:
                _linkedCellFilter.Clear();
                _linkedCellFilter.AddRange(record.ListContent);
                break;

            case ColumnFragmentType.AutoReplaceAfterEdit:
                _afterEditAutoReplace.Clear();
                _afterEditAutoReplace.AddRange(LanguageTool.SortReplaceRules(record.ListContent));
                break;

            case ColumnFragmentType.RegexCheck:
                _regexCheck = record.StringContent;
                break;

            case ColumnFragmentType.ColumnTags:
                _columnTags = record.StringContent;
                break;

            case ColumnFragmentType.AutoFilterJoker:
                _autoFilterJoker = record.StringContent;
                break;

            case ColumnFragmentType.PermissionGroupsChangeCell:
                _permissionGroupsChangeCell.Clear();
                _permissionGroupsChangeCell.AddRange(record.ListContent);
                break;

            case ColumnFragmentType.AllowedChars:
                _allowedChars = record.StringContent.DistinctCharsSorted();
                break;

            case ColumnFragmentType.MaxTextLineLength:
                _maxTextLineLength = record.IntContent;
                break;

            case ColumnFragmentType.FilterOptions:
                _filterOptions = (FilterOptions)record.IntContent;
                break;

            case ColumnFragmentType.RelationType:
                _relationType = (RelationType)record.IntContent;
                break;

            case ColumnFragmentType.Value_for_Chunk:
                _value_for_Chunk = (ChunkType)record.IntContent;
                Table?.Column.GetSystems();
                break;

            case ColumnFragmentType.IgnoreAtRowFilter:
                _ignoreAtRowFilter = record.BoolContent;
                break;

            case ColumnFragmentType.SaveContent:
                _saveContent = record.BoolContent;
                break;

            case ColumnFragmentType.EditableWithTextInput:
                _editableWithTextInput = record.BoolContent;
                break;

            case ColumnFragmentType.ControlStrategy:
                _controlStrategy = record.StringContent;
                break;

            case ColumnFragmentType.ControlStrategyParameter:
                if (record.DataType == FragmentDataType.Json) {
                    _controlStrategyParameter = record.JsonContent as JsonObject ?? new JsonObject();
                } else {
                    _controlStrategyParameter = record.StringContent.ParseAsJsonObject();
                }
                SpellCheckingEnabled = _controlStrategyParameter.GetBool("spellcheckingenabled");
                TextFormatingAllowed = _controlStrategyParameter.GetBool("textformatingallowed");
                break;

            case ColumnFragmentType.MinTextLength:
                _minTextLength = record.IntContent;
                break;

            case ColumnFragmentType.ShowValuesOfOtherCellsInDropdown:
                _showValuesOfOtherCellsInDropdown = record.BoolContent;
                break;

            case ColumnFragmentType.SortAndRemoveDoubleAfterEdit:
                _afterEditQuickSortRemoveDouble = record.BoolContent;
                break;

            case ColumnFragmentType.AfterEditRound:
                _afterEditRound = record.IntContent;
                break;

            case ColumnFragmentType.FixedColumnWidth:
                _fixedColumnWidth = record.IntContent;
                break;

            case ColumnFragmentType.MaxTextLength:
                _maxTextLength = record.IntContent;
                break;

            case ColumnFragmentType.DoUcaseAfterEdit:
                _afterEditDoUCase = record.BoolContent;
                break;

            case ColumnFragmentType.AutoCorrectAfterEdit:
                _afterEditAutoCorrect = record.BoolContent;
                break;

            case ColumnFragmentType.ForbiddenChars:
                _forbiddenChars = record.StringContent.DistinctCharsSorted();
                break;

            case ColumnFragmentType.ColumnAdminInfo:
                _adminInfo = record.StringContent;
                break;

            case ColumnFragmentType.ColumnSystemInfo:
                _columnSystemInfo = record.StringContent;
                break;

            case ColumnFragmentType.RendererSettings:
                _rendererSettings = record.StringContent;
                break;

            case ColumnFragmentType.DefaultRenderer:
                _defaultRenderer = record.StringContent;
                break;

            case ColumnFragmentType.CaptionBitmapCode:
                _captionBitmapCode = record.StringContent;
                break;

            case ColumnFragmentType.LinkedTableTableName:
                _linkedTableTableName = record.StringContent;
                Invalidate_LinkedTable();
                break;

            case ColumnFragmentType.DoOpticalTranslation:
                _doOpticalTranslation = (TranslationType)record.IntContent;
                break;

            case ColumnFragmentType.AdditionalFormatCheck:
                _additionalFormatCheck = (AdditionalCheck)record.IntContent;
                break;

            case ColumnFragmentType.ScriptType:
                _scriptType = (ScriptType)record.IntContent;
                Table?.Row.InvalidateAllCheckData();
                break;

            case ColumnFragmentType.EditAllowedDespiteLock:
                _editAllowedDespiteLock = record.BoolContent;
                break;

            case ColumnFragmentType.ColumnKeyOfLinkedTable:
                _columnKeyOfLinkedTable = record.StringContent.IsFormat(Formats.LongFormat.Instance, false) is { Length: > 0 } ? record.StringContent : string.Empty;
                break;

            case ColumnFragmentType.SortType:
                _sortType = (SortierTyp)record.IntContent;
                break;

            case ColumnFragmentType.SimilarityWeight:
                _similarityWeight = Math.Clamp(record.FloatContent, 0f, 2f);
                break;

            case ColumnFragmentType.ColumnAlign:
                var tmpalign = (AlignmentHorizontal)record.IntContent;
                if (tmpalign == (AlignmentHorizontal)(-1)) { tmpalign = AlignmentHorizontal.Links; }
                _align = tmpalign;
                break;

            default:
                // Unbekannter Blatt-Typ — Satz überspringen
                break;
        }

        return true;
    }

    /// <summary>
    /// Löst das FragmentChanged-Event mit den fertigen Argumenten aus (Pendant zu PropertyChanged).
    /// </summary>
    public void OnFragmentChanged(FragmentChangedEventArgs e) {
        if (IsDisposed || IsEventsSuppressed) { return; }

        FragmentChanged?.Invoke(this, e);
    }

    #endregion

    #endregion
}
