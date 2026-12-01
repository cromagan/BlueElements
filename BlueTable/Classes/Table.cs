// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueScript.Classes;
using BlueScript.EventArgs;
using BlueScript.Interfaces;
using BlueTable.ClassesStatic;
using BlueTable.EventArgs;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using static BlueBasics.ClassesStatic.IO;
using static BlueScript.Classes.Script;

namespace BlueTable.Classes;

/// <summary>
/// Legacy-Basisklasse einer Tabelle: reiner In-Memory-Stand mit dem klassischen
/// Binärformat (Parse/Routinen). Undo und Dateizugriff liegen bei TableFile;
/// das binäre Fragment-Format (SerializeCore/DeserializeThis/FragmentChanged)
/// implementiert die Klasse selbst, die Ableitung TableFileNew hängt die
/// Datei-Verwaltung (SaveableFile) daran an.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public class Table : LiveInstanceCache<Table>, ICreateByKey<Table>, IDisposableExtended, IFragmentStoreable, IHasChunkItems, IHasKeyName, IHasScript, IEditable {

    #region Fields

    public const string KeyShortSuccessMessage = "ShortSuccessMessage";

    public const string TableVersion = "4.11";

    private static List<string> _allavailableTables = [];

    private static DateTime _lastAvailableTableCheck = new(1900, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private readonly List<string> _cliRights = [];
    private readonly List<string> _dictionaryWords = [];

    private readonly object _eventScriptLock = new();

    private readonly List<string> _permissionGroupsNewRow = [];

    private readonly List<string> _tableAdmin = [];
    private readonly List<string> _tags = [];
    private string _assetFolder;

    private string _caption = string.Empty;
    private bool? _changesRowColor;
    private Timer? _checker;
    private string _createDate;
    private string _creator;

    /// <summary>
    /// Zähler für PauseDataReload/ResumeDataReload. Bei &gt; 0 werden gerade Daten neu eingespielt.
    /// </summary>
    private int _dataReloadPaused;

    private readonly TableScriptCollection _eventScript;
    private DateTime _eventScriptVersion = DateTime.MinValue;
    private string _globalShowPass = string.Empty;
    private bool? _hasPrepareFormulaScript;
    private bool? _hasValueChangedScript;
    private volatile int _isDisposedFlag;

    private bool? _mayAffectUser;
    private DateTime _powerEditTime = DateTime.MinValue;
    private string _rowQuickInfo = string.Empty;

    /// <summary>
    /// Die Formulardatei, die standardmäßig zu dieser Tabelle gehört.
    /// </summary>
    private string _standardFormulaFile = string.Empty;

    private string _symbolFolder = string.Empty;
    private string _temporaryTableMasterApp = string.Empty;

    private string _temporaryTableMasterId = string.Empty;

    private string _temporaryTableMasterMachine = string.Empty;

    private string _temporaryTableMasterTimeUtc = string.Empty;

    private string _temporaryTableMasterUser = string.Empty;

    private int _timerPaused;

    private readonly UniqueValueCollection _uniqueValues;

    private string _variableTmp;

    #endregion

    #region Constructors

    protected Table(string tablename) {
        // Keine Konstruktoren mit Dateiname, Filestreams oder sonst was.
        // Weil das OnLoaded-Ereigniss nicht richtig ausgelöst wird.
        Develop.StartService();
        lock (AllFilesLocker) {
            KeyName = BlueBasics.Classes.Formats.SystemNameFormat.MakeValid(tablename);

            if (!IsValidTableName(KeyName)) {
                Develop.DebugError("Tabellenname ungültig: " + tablename);
            }

            Cell = new CellCollection(this);
            Row = new RowCollection(this);
            Column = new ColumnCollection(this);
            _eventScript = new TableScriptCollection(this);
            _uniqueValues = new UniqueValueCollection(this);
            _columnArrangements = new ColumnArrangementCollection(this);

            Column.ColumnDisposed += Column_ColumnChanged;
            Column.ColumnRemoving += Column_ColumnChanged;

            _creator = UserName;
            _createDate = DateTime.UtcNow.ToString9();
            LoadedVersion = TableVersion;
            _assetFolder = "Assets";
            _symbolFolder = "Symbole";
            _variableTmp = string.Empty;

            // Muss vor dem Laden der Daten in LiveInstances eingetragen werden,
            // weil interne Logik (Passwort-Logik, Filter für den Export etc.)
            // die Tabelle über das Register finden muss. Das Added-Event wird
            // nicht mehr aus dem Konstruktor gefeuert — das übernimmt
            // GetOrCreate bzw. der direkte Erzeuger.
            LiveInstances[KeyName] = this;
        }
    }

    protected Table(string tablename, Table? source) : this(tablename) {
        MainChunkLoadDone = true;
        if (source is not null) {
            source.LoadTableRows(false, -1); // Statt BeSureToBeUpToDate: lädt bei TableChunk ALLE Row-Chunks
            _ = Update(source);
        }
    }

    #endregion

    #region Events

    public event EventHandler<CanDoScriptEventArgs>? CanDoScript;

    public event EventHandler<CellEventArgs>? CellValueChanged;

    public event EventHandler? Disposed;

    /// <summary>
    /// Bubbling-Event für Fragment-Änderungen im Sub-Baum (Pendant zu PropertyChanged).
    /// </summary>
    public event EventHandler<FragmentChangedEventArgs>? FragmentChanged;

    public event EventHandler? InvalidateView;

    public event EventHandler<FirstEventArgs>? Loaded;

    public event EventHandler? Loading;

    public event EventHandler? ScriptChanged;

    public event EventHandler? SortParameterChanged;

    public event EventHandler? ViewChanged;

    public event EventHandler<WriteAccessChangedEventArgs>? WriteAccessChanged;

    #endregion

    #region Properties

    /// <summary>
    /// Eigenes Register aller lebenden TableScriptCommand-Instanzen, geordnet nach
    /// KeyName. Schlüsselseitig Case-Insensitive.
    /// </summary>
    public static List<string> ExecutingScriptThreadsAnyTable { get; } = [];

    /// <summary>
    /// Ordner mit zusätzlichen Dateien zur Tabelle, z. B. Spaltenbilder und Layouts.
    /// </summary>
    public string AssetFolder {
        get => _assetFolder;
        set {
            if (_assetFolder == value) { return; }
            _assetFolderTemp = null;
            if (ChangeData(TableDataType.AssetFolder, null, _assetFolder, value) is { Length: > 0 }) { return; }
            OnFragmentChanged(new FragmentChangedEventArgs(this, TableFragmentType.AssetFolder, value));
            Cell.InvalidateAllSizes();
        }
    }

    /// <summary>
    /// Der Name der Tabelle.
    /// </summary>
    public string Caption {
        get => _caption;
        set {
            if (_caption == value) { return; }
            if (ChangeData(TableDataType.Caption, null, _caption, value) is { Length: > 0 }) { return; }
            OnFragmentChanged(new FragmentChangedEventArgs(this, TableFragmentType.Caption, value));
        }
    }

    public string CaptionForEditor => "Tabelle";

    public CellCollection Cell { get; }

    public bool ChangedScriptMayAffectUser {
        get {
            if (_mayAffectUser is { } b) { return b; }

            var l = EventScript.Get(ScriptEventTypes.value_changed);

            var a = false;

            if (l.Count == 1) {
                a = l[0].MayAffectUser;
            }

            _mayAffectUser = a;

            return a;
        }
    }

    public bool ChangesRowColor {
        get {
            if (_changesRowColor is { } b) { return b; }
            if (EventScript.Get(ScriptEventTypes.prepare_formula) is not { } sc || sc.Count != 1) {
                _changesRowColor = false;
                return false;
            }

            var t = sc[0].Script?.IndexOfWord("rowcolor", 0, RegexOptions.IgnoreCase) >= 0;
            _changesRowColor = t;
            return t;
        }
    }

    /// <summary>
    /// Die per Kommandozeile (CLI) erlaubten Aktionen. Die CLI vergleicht ausschließlich diese Texte.
    /// Bekannte Werte siehe <see cref="BlueTable.ClassesStatic.CliRights"/>.
    /// </summary>
    public ReadOnlyCollection<string> CliRights {
        get => new(_cliRights);
        set {
            var repaired = ClassesStatic.CliRights.Repair(value);
            if (!_cliRights.IsDifferentTo(repaired)) { return; }
            if (ChangeData(TableDataType.CliRights, null, string.Join('\r', _cliRights), string.Join('\r', repaired)) is { Length: > 0 }) { return; }
            OnFragmentChanged(new FragmentChangedEventArgs(this, TableFragmentType.CliRights, repaired));
        }
    }

    public ColumnCollection Column { get; }

    public ReadOnlyCollection<ColumnViewCollection> ColumnArrangements {
        get => new(_columnArrangements.ToList());
        set {
            if (IsLegacyFormat) {
                // Legacy-Format: Der ganze Ansichten-Satz wird neu geschrieben
                var l = new List<ColumnViewCollection>();
                l.AddRange(value);

                var caOld = _columnArrangements.ToString(false);
                var caNew = l.ToString(false);

                if (caOld == caNew) { return; }
                if (ChangeData(TableDataType.ColumnArrangement, null, caOld, caNew) is { Length: > 0 }) { return; }
                OnFragmentChanged(new FragmentChangedEventArgs(this, TableDataType.ColumnArrangement, caNew));

                OnViewChanged();
            } else {
                // Binärformat: granular je Ansicht (Navigationspfad in die Fragmente)
                _ = _columnArrangements.Update(value);

                OnViewChanged();
            }
        }
    }

    public string CreateDate {
        get => _createDate;
        set {
            if (_createDate == value) { return; }
            if (ChangeData(TableDataType.ContentCreateDateUTC, null, _createDate, value) is { Length: > 0 }) { return; }
            OnFragmentChanged(new FragmentChangedEventArgs(this, TableFragmentType.ContentCreateDateUTC, value));
        }
    }

    public string Creator {
        get => _creator;
        set {
            value = value.Trim();
            if (_creator == value) { return; }
            if (ChangeData(TableDataType.ContentCreator, null, _creator, value) is { Length: > 0 }) { return; }
            OnFragmentChanged(new FragmentChangedEventArgs(this, TableFragmentType.ContentCreator, value));
        }
    }

    /// <summary>
    /// Zusätzliche Wörter für die Rechtschreibprüfung dieser Tabelle.
    /// </summary>
    public ReadOnlyCollection<string> DictionaryWords {
        get => new(_dictionaryWords);
        set {
            if (!_dictionaryWords.IsDifferentTo(value)) { return; }
            if (ChangeData(TableDataType.DictionaryWords, null, string.Join('\r', _dictionaryWords), string.Join('\r', value)) is { Length: > 0 }) { return; }
            OnFragmentChanged(new FragmentChangedEventArgs(this, TableFragmentType.DictionaryWords, value));
        }
    }

    [DefaultValue(true)]
    public bool DropMessages { get; set; } = true;

    public TableScriptCollection EventScript {
        get {
            lock (_eventScriptLock) { return _eventScript; }
        }
        set {
            if (IsLegacyFormat) {
                // Legacy-Format: Der ganze Skript-Satz wird neu geschrieben
                var l = new List<TableScriptDescription>();
                l.AddRange(value);
                l.Sort();

                string eventScriptOld;
                var eventScriptNew = l.ToString(false);
                lock (_eventScriptLock) {
                    eventScriptOld = _eventScript.ToString(false);
                }

                if (eventScriptOld == eventScriptNew) { return; }

                // ChangeData außerhalb des Locks: feuert OnScriptChanged, dessen Subscriber
                // (UI) synchron invoken. Unter dem Lock deadlockt das mit UI-Lesern des Getters.
                if (ChangeData(TableDataType.EventScript, null, eventScriptOld, eventScriptNew) is { Length: > 0 }) { return; }

                OnFragmentChanged(new FragmentChangedEventArgs(this, TableDataType.EventScript, eventScriptNew));
            } else {
                // Binärformat: granular je Skript (Navigationspfad in die Fragmente)
                _eventScript.UpdateChild(value);
            }
        }
    }

    public DateTime EventScriptVersion {
        get => _eventScriptVersion;
        set {
            if (_eventScriptVersion == value) { return; }
            if (ChangeData(TableDataType.EventScriptVersion, null, _eventScriptVersion.ToString5(), value.ToString5()) is { Length: > 0 }) { return; }
            OnFragmentChanged(new FragmentChangedEventArgs(this, TableFragmentType.EventScriptVersion, value.ToString5()));
        }
    }

    /// <summary>
    /// Der FreezedReason kann niemals wieder rückgängig gemacht werden.
    /// Weil keine Undos mehr geladen werden, würde da nur Chaos entstehen.
    /// Um den FreezedReason zu setzen, die Methode Freeze benutzen.
    /// </summary>
    public string FreezedReason { get; private set; } = string.Empty;

    /// <summary>
    /// Globales Kennwort der Tabelle; ist es gesetzt, wird die Tabelle erst nach Passwort-Eingabe freigegeben.
    /// </summary>
    public string GlobalShowPass {
        get => _globalShowPass;
        set {
            if (_globalShowPass == value) { return; }
            if (ChangeData(TableDataType.GlobalShowPass, null, _globalShowPass, value) is { Length: > 0 }) { return; }
            OnFragmentChanged(new FragmentChangedEventArgs(this, TableFragmentType.GlobalShowPass, value));
        }
    }

    /// <summary>
    /// True, wenn die Tabelle genau ein prepare_formula-Skript besitzt (Fehlerprüfung der Zeilen).
    /// </summary>
    public bool HasPrepareFormulaScript {
        get {
            if (_hasPrepareFormulaScript is { } b) { return b; }

            var a = EventScript.Get(ScriptEventTypes.prepare_formula).Count == 1;

            _hasPrepareFormulaScript = a;
            return a;
        }
    }

    /// <summary>
    /// info: Erweiterte Prüfung: CanDoValueChangedScript
    /// </summary>
    public bool HasValueChangedScript {
        get {
            if (_hasValueChangedScript is { } b) { return b; }

            var l = EventScript.Get(ScriptEventTypes.value_changed);

            var a = l.Count == 1;

            _hasValueChangedScript = a;
            return a;
        }
    }

    /// <summary>
    /// Gibt an, ob gerade Daten neu eingespielt werden (Chunk-Reload, Fragment-Merge).
    /// Dabei sind Spaltenschlüssel kurzzeitig nicht auflösbar; Ansichten dürfen
    /// in diesem Fenster keine Einträge endgültig entfernen und nicht neu berechnet werden.
    /// </summary>
    public virtual bool IsDataReloading => _dataReloadPaused > 0;

    /// <summary>
    /// Zugriff für TableFileNew auf die Kopf-Variablen (Fragment-Laden und Bubbling).
    /// </summary>
    protected VariableCollection _variables { get; } = [];

    /// <summary>
    /// Zugriff für TableFileNew auf die Spaltenanordnungen (Fragment-Laden und Bubbling).
    /// </summary>
    protected ColumnArrangementCollection _columnArrangements { get; }

    /// <summary>
    /// Zugriff für TableFileNew auf die Sortier-Definition (Fragment-Laden).
    /// </summary>
    protected RowSortDefinition? _sortDefinition { get; set; }

    public bool IsDisposed => _isDisposedFlag == 1;

    public bool IsEventsSuppressed => _eventsSuppressCount > 0;

    public bool IsFreezed => !string.IsNullOrEmpty(FreezedReason);

    public string KeyName { get; }

    public DateTime LastChange { get; protected internal set; } = new(1900, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>
    /// Datum/Uhrzeit der letzten Speicherung der Hauptdatei (UTC).
    /// Wird aus dem Datei-Datum (FileInfo) der gespeicherten Datei ermittelt, nicht mehr in der Datei selbst gespeichert.
    /// </summary>
    public virtual DateTime LastSaveMainFileUtcDate => new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>
    /// Wann die Tabelle zuletzt angeschaut / geöffnet / geladen wurde.
    /// Bestimmt die Reihenfolge der Reparaturen
    /// </summary>
    public DateTime LastUsedDate { get; set; } = DateTime.UtcNow;

    public bool MainChunkLoadDone { get; protected internal set; }

    public virtual bool MasterNeeded => false;

    public virtual bool MultiUserPossible => false;
    /// <summary>
    /// Pro Instanz einmalig generierter Hash aus MachineName und einer Guid.
    /// Unterscheidet verschiedene Tabellen-Instanzen — auch im selben Prozess.
    /// Taucht im Dateinamen der .tblc-Dateien auf und in der Master-Id.
    /// </summary>
    public string MyId { get; } = $"{Environment.MachineName}|{Guid.NewGuid()}".GetMD5Hash()[..3].ToUpperInvariant();

    public ReadOnlyCollection<string> PermissionGroupsNewRow {
        get => new(_permissionGroupsNewRow);
        set {
            var repaired = RepairUserGroups(value).AsReadOnly();
            if (!_permissionGroupsNewRow.IsDifferentTo(repaired)) { return; }
            if (ChangeData(TableDataType.PermissionGroupsNewRow, null, string.Join('\r', _permissionGroupsNewRow), string.Join('\r', repaired)) is { Length: > 0 }) { return; }
            OnFragmentChanged(new FragmentChangedEventArgs(this, TableFragmentType.PermissionGroupsNewRow, repaired));
        }
    }

    public bool PowerEdit {
        get => _powerEditTime.Subtract(DateTime.UtcNow).TotalSeconds > 0;

        set {
            _powerEditTime = value ? DateTime.UtcNow.AddSeconds(300) : DateTime.UtcNow.AddSeconds(-1);
            OnViewChanged();
        }
    }

    public RowCollection Row { get; }

    /// <summary>
    /// Die Zeilen als Chunk-Quelle; nur sie tragen einen Chunk-Wert (IHasChunkValue).
    /// </summary>
    public IEnumerable<IHasKeyName> ChunkItems => Row;

    /// <summary>
    /// Vorlage für die Schnellinfo einer Zeile; Platzhalter wie ~Spaltenname~ werden ersetzt.
    /// </summary>
    public string RowQuickInfo {
        get => _rowQuickInfo;
        set {
            if (_rowQuickInfo == value) { return; }
            if (ChangeData(TableDataType.RowQuickInfo, null, _rowQuickInfo, value) is { Length: > 0 }) { return; }
            OnFragmentChanged(new FragmentChangedEventArgs(this, TableFragmentType.RowQuickInfo, value));
        }
    }

    public RowSortDefinition? SortDefinition {
        get => _sortDefinition;
        set {
            var alt = string.Empty;
            var neu = string.Empty;
            if (_sortDefinition is not null) { alt = _sortDefinition.ParseableItems().FinishParseable(); }
            if (value is not null) { neu = value.ParseableItems().FinishParseable(); }
            if (alt == neu) { return; }

            if (!IsLegacyFormat) {
                // Binäres Fragment-Format: granular über die registrierte Instanz —
                // nur ihre Blatt-Sätze (Reverse, ColumnsList) sind im Journal-Replay
                // interpretierbar. Fehlt die Instanz, wird eine leere registriert,
                // damit das Bubbling entspungen kann.
                if (_sortDefinition is null) { ReplaceSortDefinition(SortDefinitionCreate()); }

                var existing = _sortDefinition;

                if (existing is null) { return; }

                _ = existing.Update(value ?? SortDefinitionCreate());
                OnSortParameterChanged();
                return;
            }

            if (ChangeData(TableDataType.SortDefinition, null, alt, neu) is { Length: > 0 }) { return; }
            OnFragmentChanged(new FragmentChangedEventArgs(this, TableDataType.SortDefinition, neu));
            OnSortParameterChanged();
        }
    }

    /// <summary>
    /// Die Formulardatei, die standardmäßig zu dieser Tabelle gehört.
    /// </summary>
    public string StandardFormulaFile {
        get => _standardFormulaFile;
        set {
            if (_standardFormulaFile == value) { return; }
            if (ChangeData(TableDataType.StandardFormulaFile, null, _standardFormulaFile, value) is { Length: > 0 }) { return; }
            OnFragmentChanged(new FragmentChangedEventArgs(this, TableFragmentType.StandardFormulaFile, value));
        }
    }

    /// <summary>
    /// Ordner mit eigenen Symbolbildern (PNG) für diese Tabelle.
    /// </summary>
    public string SymbolFolder {
        get => _symbolFolder;
        set {
            if (_symbolFolder == value) { return; }
            _symbolFolderTemp = null;
            if (ChangeData(TableDataType.SymbolFolder, null, _symbolFolder, value) is { Length: > 0 }) { return; }
            OnFragmentChanged(new FragmentChangedEventArgs(this, TableFragmentType.SymbolFolder, value));
            GetSymbolFolder();
            Cell.InvalidateAllSizes();
        }
    }

    public ReadOnlyCollection<string> TableAdmin {
        get => new(_tableAdmin);
        set {
            var repaired = WithoutCliAdmin(RepairUserGroups(value)).AsReadOnly();
            if (!_tableAdmin.IsDifferentTo(repaired)) { return; }
            if (ChangeData(TableDataType.TableAdminGroups, null, string.Join('\r', _tableAdmin), string.Join('\r', repaired)) is { Length: > 0 }) { return; }
            OnFragmentChanged(new FragmentChangedEventArgs(this, TableFragmentType.TableAdminGroups, repaired));
        }
    }

    /// <summary>
    /// Schlagwörter der Tabelle, z. B. zur Kategorisierung.
    /// </summary>
    public ReadOnlyCollection<string> Tags {
        get => new(_tags);
        set {
            if (!_tags.IsDifferentTo(value)) { return; }
            if (ChangeData(TableDataType.Tags, null, string.Join('\r', _tags), string.Join('\r', value)) is { Length: > 0 }) { return; }
            OnFragmentChanged(new FragmentChangedEventArgs(this, TableFragmentType.Tags, value));
        }
    }

    public string TemporaryTableMasterApp {
        get => _temporaryTableMasterApp;
        set {
            if (_temporaryTableMasterApp == value) { return; }
            if (ChangeData(TableDataType.TemporaryTableMasterApp, null, _temporaryTableMasterApp, value) is { Length: > 0 }) { return; }
            OnFragmentChanged(new FragmentChangedEventArgs(this, TableFragmentType.TemporaryTableMasterApp, value));
        }
    }

    public string TemporaryTableMasterId {
        get => _temporaryTableMasterId;
        set {
            if (_temporaryTableMasterId == value) { return; }
            if (ChangeData(TableDataType.TemporaryTableMasterId, null, _temporaryTableMasterId, value) is { Length: > 0 }) { return; }
            OnFragmentChanged(new FragmentChangedEventArgs(this, TableFragmentType.TemporaryTableMasterId, value));
        }
    }

    public string TemporaryTableMasterMachine {
        get => _temporaryTableMasterMachine;
        set {
            if (_temporaryTableMasterMachine == value) { return; }
            if (ChangeData(TableDataType.TemporaryTableMasterMachine, null, _temporaryTableMasterMachine, value) is { Length: > 0 }) { return; }
            OnFragmentChanged(new FragmentChangedEventArgs(this, TableFragmentType.TemporaryTableMasterMachine, value));
        }
    }

    public string TemporaryTableMasterTimeUtc {
        get => _temporaryTableMasterTimeUtc;
        set {
            if (_temporaryTableMasterTimeUtc == value) { return; }
            if (ChangeData(TableDataType.TemporaryTableMasterTimeUTC, null, _temporaryTableMasterTimeUtc, value) is { Length: > 0 }) { return; }
            OnFragmentChanged(new FragmentChangedEventArgs(this, TableFragmentType.TemporaryTableMasterTimeUTC, value));
        }
    }

    public string TemporaryTableMasterUser {
        get => _temporaryTableMasterUser;
        set {
            if (_temporaryTableMasterUser == value) { return; }
            if (ChangeData(TableDataType.TemporaryTableMasterUser, null, _temporaryTableMasterUser, value) is { Length: > 0 }) { return; }
            OnFragmentChanged(new FragmentChangedEventArgs(this, TableFragmentType.TemporaryTableMasterUser, value));
        }
    }

    /// <summary>
    /// Wenn diese Varianble einen Count von 0 hat, ist der Speicher nicht initialisiert worden.
    /// </summary>
    public UniqueValueCollection UniqueValues {
        get => _uniqueValues;
        set {
            if (IsLegacyFormat) {
                // Legacy-Format: Der ganze Definitions-Satz wird neu geschrieben
                var l = new List<UniqueValueDefinition>();
                l.AddRange(value);
                l.Sort();

                var oldStr = string.Join('\r', _uniqueValues.Select(x => x.ParseableItems().FinishParseable()));
                var newStr = string.Join('\r', l.Select(x => x.ParseableItems().FinishParseable()).SortedDistinctList());

                if (oldStr == newStr) { return; }
                if (ChangeData(TableDataType.UniqueValues, null, oldStr, newStr) is { Length: > 0 }) { return; }

                OnFragmentChanged(new FragmentChangedEventArgs(this, TableDataType.UniqueValues, newStr));
            } else {
                // Binärformat: granular je Definition (Navigationspfad in die Fragmente)
                _ = _uniqueValues.Update((IFragmentStoreable)value);
            }
        }
    }

    /// <summary>
    /// Wenn <c>true</c>, darf die Tabelle im <c>TableView</c>-Control ohne
    /// Passwortabfrage angezeigt werden. Default: <c>true</c>. Wird beim Laden
    /// auf <c>false</c> gesetzt, wenn die Tabelle verschlüsselt ist und kein
    /// Passwort eingegeben wurde. Die Abfrage erfolgt erst bei der Anzeige.
    /// </summary>
    public bool Unlocked { get; set; } = true;

    /// <summary>
    /// True, wenn die Sortier-Definition als Ganzsatz über ChangeData geändert
    /// wird (altes Format). Beim neuen Format läuft die Änderung granular über
    /// die Blatt-Sätze der Instanz, da nur diese im Journal-Replay
    /// interpretierbar sind.
    /// </summary>
    protected internal virtual bool IsLegacyFormat => true;

    public VariableCollection Variables {
        get => [.. _variables];
        set {
            var l = value.ToStringableListVariable();
            foreach (var thisv in l) {
                thisv.ReadOnly = true; // Weil kein OnPropertyChangedEreigniss vorhanden ist
            }

            // Serialisierung VOR dem Dispose berechnen. DisposeContent kann bei
            // einigen Variablen-Typen (VariableTable, VariableRowItem) die
            // internen Referenzen nullen - danach wuerde ValueForReplace nur
            // noch Platzhalter ({TBL:?}, {ROW:?}) liefern und die Referenz
            // waere beim naechsten Laden verloren.
            var serialized = l.ToString(true);
            if (_variableTmp == serialized) { return; }

            if (!IsLegacyFormat) {
                // Binärformat: granular über die registrierte Instanz — nur deren
                // Blatt-Sätze (Add, Remove, Value, Comment, ReadOnly) sind im
                // Journal-Replay interpretierbar. Bestehende Instanzen behalten
                // ihre Identität und melden geänderte Werte selbst.
                _ = _variables.Update(l);
                _variableTmp = _variables.ToString(true);
                return;
            }

            #region Kritische Variablen Disposen

            foreach (var thisVar in _variables) {
                thisVar.DisposeContent();
            }

            #endregion

            if (ChangeData(TableDataType.TableVariables, null, _variableTmp, serialized) is { Length: > 0 }) { return; }

            OnFragmentChanged(new FragmentChangedEventArgs(this, TableDataType.TableVariables, serialized));
        }
    }

    /// <summary>
    /// Gibt an, ob der Instanz-Timer dieser Tabelle pausiert ist (Zähler &gt; 0).
    /// Wird vom statischen TableFile-Update-Timer ausgewertet, damit während
    /// kritischer Bereiche (z.B. SaveInternal) kein Reload angestoßen wird.
    /// </summary>
    internal bool IsTimerPaused => _timerPaused > 0;

    protected internal string LoadedVersion { get; protected set; }

    /// <summary>
    /// Thread-static: zusätzliche Suchpfade, die von Get(string) befüllt
    /// und von CreateInstance ausgewertet
    /// werden. Ermöglicht die Übergabe des expliziten Pfads aus dem Aufrufer-
    /// Kontext an die Factory ohne Interface-Parameter.
    /// </summary>
    [field: ThreadStatic]
    private static List<string> AdditionalSearchPathsOnThisThread => field ??= [];

    [field: ThreadStatic]
    private static Stack<Table> LoadingOnThisThread => field ??= new Stack<Table>();

    private string? _assetFolderTemp { get; set; }

    private string? _symbolFolderTemp { get; set; }

    #endregion

    #region Methods

    public static List<string> AllAvailableTables() {
        if (DateTime.UtcNow.Subtract(_lastAvailableTableCheck).TotalMinutes < 20) {
            return _allavailableTables.Clone(); // Als Clone, damit bezüge gebrochen werden und sich die Auflistung nicht mehr verändern kann
        }

        _allavailableTables.Clear();

        // Wird benutzt, um z.b. das Dateisystem nicht doppelt und dreifach abzufragen.
        // Wenn eine Tabelle z.B. im gleichen Verzeichnis liegt,
        // reicht es, das Verzeichnis einmal zu prüfen
        var allreadychecked = new List<Table>();

        var allfiles = new List<Table>(LiveInstances.Values); // könnte sich ändern, deswegen Zwischenspeichern

        foreach (var thisTb in allfiles) {
            var possibletables = thisTb.AllAvailableTables(allreadychecked);

            allreadychecked.Add(thisTb);

            if (possibletables is not null) {
                _allavailableTables.AddRange(possibletables);
            }
        }
        _allavailableTables = _allavailableTables.SortedDistinctList();
        _lastAvailableTableCheck = DateTime.UtcNow;
        return _allavailableTables.Clone(); // Als Clone, damit bezüge gebrochen werden und sich die Auflistung nicht mehr verändern kann
    }

    public static void BeSureToBeUpToDate(IReadOnlyList<Table> ofTables) {
        List<Table> l = [.. ofTables];

        foreach (var tbl in l) {
            tbl.BeSureToBeUpToDate(false);
        }
    }

    /// <summary>
    /// Factory für LiveInstanceCache{T}.GetOrCreate{TDerived}.
    /// Sucht in den konfigurierten Suchpfaden (vom Aufrufer über Get(string),
    /// plus die Pfade bereits geladener Tabellen) nach einer passenden Datei,
    /// erzeugt über Activator die passende TableFile-Subtyp-Instanz
    /// und lädt den Inhalt ohne Passwort-Abfrage. Der Konstruktor trägt die
    /// Instanz selbst in LiveInstanceCache{T}.LiveInstances ein;
    /// das LiveInstanceCache{T}.Added-Event wird von
    /// LiveInstanceCache{T}.GetOrCreate nach erfolgreicher
    /// Konstruktion gefeuert. Wirft FileNotFoundException, wenn
    /// kein passendes File existiert — Get(string) fängt das
    /// und gibt null zurück.
    /// </summary>
    public static Table Create(string key) => CreateInstance(key);

    /// <summary>
    /// Legt eine neue Tabellendatei an: .btb über TableFileNew mit der
    /// Datei-Verwaltung (der Layout-Kopf der Kopf-Datei wird sofort geschrieben),
    /// alle übrigen Endungen über TableFile.Create.
    /// </summary>
    public static OperationResult Create(string targetPath, Table? source) {
        if (targetPath.FileSuffix().Equals(TableFileNew.SuffixMainFile, StringComparison.OrdinalIgnoreCase)) {
            var saveable = new SaveableFile(targetPath);

            var tbl = new TableFileNew(targetPath, source, saveable, true);
            saveable.WriteHeadFile();
            return tbl.Save();
        }

        return TableFile.Create(targetPath, source);
    }

    public static void FreezeAll(string reason) {
        List<Table> snapshot;
        lock (AllFilesLocker) {
            snapshot = [.. LiveInstances.Values];
        }

        foreach (var thisFile in snapshot) {
            thisFile.Freeze(reason);
        }
    }

    public static Table Get() {
        Table t;

        lock (AllFilesLocker) {
            t = new Table(UniqueKeyValue());
        }
        t.InitDummyTable();
        OnAdded(t);
        return t;
    }

    public static Table? Get(string fileOrTableName) {
        try {
            var file = fileOrTableName;

            if (file.Contains('|')) {
                var t = file.SplitBy("|");
                var tn = string.Empty;
                var fn = string.Empty;

                foreach (var thist in t) {
                    if (string.IsNullOrEmpty(fn) && thist.IsValidFilepathAndName()) {
                        fn = thist;
                    }
                    if (string.IsNullOrEmpty(tn) && IsValidTableName(thist)) {
                        tn = thist;
                    }
                }

                if (!string.IsNullOrEmpty(fn)) {
                    file = fn;
                } else if (!string.IsNullOrEmpty(tn)) {
                    file = tn;
                }
            }

            // Suchpfade für CreateInstance übermitteln (thread-static).
            // Reset + befüllen, damit nur die Pfade des aktuellen Aufrufs gelten.
            AdditionalSearchPathsOnThisThread.Clear();

            if (file.IsValidFilepathAndName()) {
                AdditionalSearchPathsOnThisThread.AddIfNotExists(file.FilePath());
                file = file.FileNameWithoutSuffix();
            }

            file = BlueBasics.Classes.Formats.SystemNameFormat.MakeValid(file);

            // Race-Safe über den Helper: Caching und Locking
            // werden dort behandelt. Create (bzw. CreateInstance) macht die
            // Datei-Suche + Laden.
            return GetOrCreate<Table>(file);
        } catch {
            Develop.AbortAppIfStackOverflow();
            // Rekursion im catch entfernt, um StackOverflow bei permanenten Fehlern zu vermeiden
            return null;
        }
    }

    /// <summary>
    /// Gibt einen Fehlergrund zurück, ob die Zelle bearbeitet werden kann.
    /// Prüft bei verknüpften Zellen (RelationType.CellValues) auch die
    /// Zielzelle in der verknüpften Tabelle.
    /// </summary>
    /// <param name="column">Die Spalte</param>
    /// <param name="row">Die Zeile</param>
    /// <param name="newChunkValue">Der neue Zellwert</param>
    /// <param name="onlyTopLevel">Wenn true, wird nur die eigene Zelle geprüft (nicht die verknüpfte)</param>
    /// <returns>Leerer String bei Erfolg, ansonsten Fehlermeldung</returns>
    public static string IsCellEditable(ColumnItem? column, RowItem? row, string newChunkValue, bool onlyTopLevel) {
        if (column?.Table is not { IsDisposed: false } tb) { return "Es ist keine Spalte ausgewählt."; }

        var f = tb.IsValueEditable(TableDataType.UTF8Value_withoutSizeData, newChunkValue);
        if (!string.IsNullOrEmpty(f)) { return f; }

        if (row is not null) {
            f = tb.IsValueEditable(TableDataType.UTF8Value_withoutSizeData, row.ChunkValue);
            if (!string.IsNullOrEmpty(f)) { return f; }
        } else {
            if (column.RelationType == RelationType.CellValues) {
                return "Verknüpfte Tabelle kann keine Initialzeile erstellt werden.";
            }
        }

        if (onlyTopLevel) { return string.Empty; }

        if (column.RelationType == RelationType.CellValues && row is not null) {
            var (lcolumn, lrow, info, canrepair) = row.LinkedCellData(column, false, false, false);
            if (!string.IsNullOrEmpty(info) && !canrepair) { return info; }

            if (lcolumn?.Table is not { IsDisposed: false } tb2) { return "Verknüpfte Tabelle verworfen."; }

            tb2.PowerEdit = tb.PowerEdit;

            if (lrow is null) { return "Interner Fehler: verknüpfte Zeile nicht ermittelbar."; }

            f = IsCellEditable(lcolumn, lrow, lrow.ChunkValue, true);
            return !string.IsNullOrEmpty(f)
                ? $"Die verlinkte Zelle kann nicht bearbeitet werden: {f}"
                : string.Empty;
        }

        return string.Empty;
    }

    /// <summary>
    /// True, wenn die Tabelle Chunk-Werte unterstützt: das klassische TableChunk-Format
    /// oder das neue Fragment-Format (TableFileNew).
    /// </summary>
    public static bool IsTableChunk(Table? table) => table is TableChunk or TableFileNew;

    public static bool IsValidTableName(string tablename) {
        if (string.IsNullOrEmpty(tablename)) { return false; }

        var t = tablename.ToUpperInvariant();

        if (t.StartsWith("SYS_", StringComparison.Ordinal)) { return false; }
        if (t.StartsWith("BAK_", StringComparison.Ordinal)) { return false; }
        if (t.StartsWith("DATABASE", StringComparison.Ordinal)) { return false; }
        if (t.StartsWith("TABLE", StringComparison.Ordinal)) { return false; }

        if (tablename.IsFormat(BlueBasics.Classes.Formats.SystemNameFormat.Instance, false) is { Length: > 0 }) { return false; }

        if (t == "ALL_TAB_COLS") { return false; } // system-name

        // eigentlich 128, aber minus BAK_ und _2023_03_28
        return t.Length <= 100;
    }

    public static (int pointer, TableDataType type, string value, string colName, string rowKey) Parse(byte[] bLoaded, int pointerIn) {
        var colName = string.Empty;
        var rowKey = string.Empty;
        string value;
        TableDataType type;

        switch ((Routinen)bLoaded[pointerIn]) {
            case Routinen.CellFormatUTF8_V401: {
                    type = (TableDataType)bLoaded[pointerIn + 1];
                    var les = NummerCode3(bLoaded, pointerIn + 2);
                    rowKey = NummerCode7(bLoaded, pointerIn + 5).ToString1();
                    value = Encoding.UTF8.GetString(bLoaded, pointerIn + 12, les);
                    pointerIn += 12 + les;
                    break;
                }

            case Routinen.DatenAllgemeinUTF8: {
                    type = (TableDataType)bLoaded[pointerIn + 1];
                    var les = NummerCode3(bLoaded, pointerIn + 2);
                    rowKey = string.Empty;
                    value = Encoding.UTF8.GetString(bLoaded, pointerIn + 5, les);
                    pointerIn += 5 + les;
                    break;
                }
            case Routinen.ColumnUTF8_V401: {
                    type = (TableDataType)bLoaded[pointerIn + 1];

                    var cles = NummerCode1(bLoaded, pointerIn + 2);
                    colName = Encoding.UTF8.GetString(bLoaded, pointerIn + 3, cles);

                    var les = NummerCode3(bLoaded, pointerIn + 3 + cles);
                    value = Encoding.UTF8.GetString(bLoaded, pointerIn + 6 + cles, les);

                    pointerIn += 6 + les + cles;
                    break;
                }

            case Routinen.CellFormatUTF8_V402: {
                    type = TableDataType.UTF8Value_withoutSizeData;

                    var lengthRowKey = NummerCode1(bLoaded, pointerIn + 1);
                    rowKey = Encoding.UTF8.GetString(bLoaded, pointerIn + 2, lengthRowKey);

                    var lengthValue = NummerCode2(bLoaded, pointerIn + 2 + lengthRowKey);
                    value = Encoding.UTF8.GetString(bLoaded, pointerIn + 2 + lengthRowKey + 2, lengthValue);

                    pointerIn += 2 + lengthRowKey + 2 + lengthValue;

                    break;
                }

            case Routinen.CellFormatUTF8_V403: {
                    type = TableDataType.UTF8Value_withoutSizeData;

                    var lengthColumnKey = NummerCode1(bLoaded, pointerIn + 1);
                    colName = Encoding.UTF8.GetString(bLoaded, pointerIn + 2, lengthColumnKey);

                    var lengthRowKey = NummerCode1(bLoaded, pointerIn + 2 + lengthColumnKey);
                    rowKey = Encoding.UTF8.GetString(bLoaded, pointerIn + 3 + lengthColumnKey, lengthRowKey);

                    var lengthValue = NummerCode2(bLoaded, pointerIn + 3 + lengthRowKey + lengthColumnKey);
                    value = Encoding.UTF8.GetString(bLoaded, pointerIn + 5 + lengthRowKey + lengthColumnKey, lengthValue);

                    pointerIn += 5 + lengthRowKey + lengthValue + lengthColumnKey;

                    break;
                }

            default: {
                    type = 0;
                    value = string.Empty;
                    Develop.DebugPrint($"Laderoutine nicht definiert: {bLoaded[pointerIn]}");
                    break;
                }
        }

        return (pointerIn, type, value, colName, rowKey);
    }

    /// <summary>
    /// Standardisiert Benutzergruppen und eleminiert unterschiedliche Groß/Klein-Schreibweisen
    /// </summary>
    /// <param name="e"></param>
    /// <returns></returns>
    public static List<string> RepairUserGroups(IEnumerable<string> e) {
        var l = new List<string>();

        e = string.Join('|', e).SplitAndCutBy("|").Distinct();
        e = string.Join('\r', e).SplitAndCutByCr().Distinct();

        foreach (var thisUser in e) {
            if (string.Equals(thisUser, Everybody, StringComparison.OrdinalIgnoreCase)) {
                l.Add(Everybody);
            } else if (string.Equals(thisUser, Administrator, StringComparison.OrdinalIgnoreCase)) {
                l.Add(Administrator);
            } else if (string.Equals(thisUser, "#RowCreator", StringComparison.OrdinalIgnoreCase)) {
                l.Add("#RowCreator");
            } else if (thisUser.StartsWith("#USER:", StringComparison.OrdinalIgnoreCase)) {
                var th = thisUser[6..].Trim(' ');

                l.Add("#User: " + th.ToUpperInvariant());
            } else {
                l.Add(thisUser.ToUpperInvariant());
            }
        }

        return l.SortedDistinctList();
    }

    /// <summary>
    /// Entfernt Tabellen-Admin-Einträge, die die Kommandozeile zum Admin machen würden:
    /// alles mit '#CLI' bzw. 'CLI-'-Bezug — die CLI ist nie Tabellen-Administrator.
    /// </summary>
    /// <param name="groups"></param>
    /// <returns></returns>
    private static List<string> WithoutCliAdmin(IEnumerable<string> groups) =>
        [.. groups.Where(v => !v.Contains("#cli", StringComparison.OrdinalIgnoreCase) && !v.Contains("cli-", StringComparison.OrdinalIgnoreCase))];

    /// <summary>
    /// Stößt das Speichern aller Tabellen als Fire-and-Forget-Hintergrund-Tasks
    /// an und kehrt sofort zurück. Warten ist nur beim Beenden nötig — dort über
    /// WaitAllSaved().
    /// </summary>
    public static void SaveAll() {
        Develop.Message(ErrorType.Info, null, ImageCode.Tabelle, "Speichere alle Tabellen (Hintergrund)");

        List<Table> snapshot;
        lock (AllFilesLocker) {
            snapshot = [.. LiveInstances.Values];
        }

        Develop.EndLog($"Table.SaveAll: Start mit {snapshot.Count} Table(n)");

        var count = 0;
        foreach (var thisFile in snapshot) {
            switch (thisFile) {
                case TableFile tbf:
                    Develop.EndLog($"Table.SaveAll: Save '{tbf.KeyName}' angestoßen");
                    if (tbf.Save().IsSuccessful) { count++; }
                    break;
                case TableFileNew tfn:
                    Develop.EndLog($"Table.SaveAll: Save '{tfn.KeyName}' angestoßen");
                    if (tfn.Saveable.Save().IsSuccessful) { count++; }
                    break;
            }
        }

        Develop.EndLog($"Table.SaveAll: {count} Speicher-Tasks angestoßen");

        Develop.Message(ErrorType.Info, null, ImageCode.Häkchen, $"Speichern von {count} Tabellen angestoßen");
    }

    /// <summary>
    /// Wartet auf alle laufenden Tabellen-Speicher-Tasks — für das Beenden und
    /// andere kritische Punkte.
    /// </summary>
    public static void WaitAllSaved() {
        List<Table> snapshot;
        lock (AllFilesLocker) {
            snapshot = [.. LiveInstances.Values];
        }

        foreach (var thisFile in snapshot) {
            switch (thisFile) {
                case TableFile tbf: tbf.WaitDiskOperationFinished(); break;
                case TableFileNew tfn: tfn.Saveable.WaitDiskOperationFinished(); break;
            }
        }
    }

    public static string UniqueKeyValue() {
        lock (AllFilesLocker) {
            var x = 9999;
            do {
                x += 1;
                if (x > 99999) { Develop.DebugError("Unique ID konnte nicht erzeugt werden"); }

                var unique = ("X" + DateTime.UtcNow.ToString("mm.fff", CultureInfo.InvariantCulture) + x.ToString5()).RemoveChars(Char_DateiSonderZeichen + " _.");
                var ok = IsValidTableName(unique) &&
                         !LiveInstances.Values.Any(thisfile => string.Equals(unique, thisfile.KeyName, StringComparison.Ordinal));

                if (ok) { return unique; }
            } while (true);
        }
    }

    public static bool UpdateScript(TableScriptDescription script, string? keyname = null, string? scriptContent = null, string? image = null, string? quickInfo = null, string? adminInfo = null, ScriptEventTypes? eventTypes = null, bool? needRow = null, ReadOnlyCollection<string>? userGroups = null, string? failedReason = null, List<ScriptVariable>? savedVariables = null, bool isDisposed = false, bool? readOnly = null, int? stoppedtimecount = null, long? averageruntime = null, double? averageinvalidatedrows = null) {
        if (script?.Table is not { IsDisposed: false } tb) { return false; }

        if (string.IsNullOrEmpty(failedReason)) {
            savedVariables = null;
        }

        if (tb.IsValueEditable(TableDataType.EventScript, string.Empty) is { Length: > 0 }) { return false; }

        var found = false;
        var unchanged = false;
        TableScriptDescription? updatedScript = null;

        lock (tb._eventScriptLock) {
            foreach (var existingScript in tb._eventScript) {
                if (!ReferenceEquals(existingScript, script) && (existingScript.KeyName != script.KeyName || existingScript.Script != script.Script)) { continue; }

                found = true;

                if (isDisposed) { break; }

                // Prüfe ob sich wirklich etwas geändert hat
                var hasChanges = keyname is not null && keyname != existingScript.KeyName ||
                                scriptContent is not null && scriptContent != existingScript.Script ||
                                image is not null && image != existingScript.Image ||
                                quickInfo is not null && quickInfo != existingScript.QuickInfo ||
                                adminInfo is not null && adminInfo != existingScript.AdminInfo ||
                                eventTypes is not null && eventTypes != existingScript.EventTypes ||
                                needRow is not null && needRow != existingScript.NeedRow ||
                                readOnly is not null && readOnly != existingScript.ValuesReadOnly ||
                                userGroups?.SequenceEqual(existingScript.UserGroups) == false ||
                                failedReason is not null && failedReason != existingScript.FailedReason ||
                                savedVariables is not null && existingScript.SavedVariables.SortByKeyName().IsDifferentTo(savedVariables.SortByKeyName()) ||
                                stoppedtimecount is not null && stoppedtimecount != existingScript.StoppedTimeCount ||
                                averageruntime is not null && averageruntime != existingScript.AverageRunTime ||
                                averageinvalidatedrows is not null && Math.Abs(averageinvalidatedrows.Value - existingScript.AverageInvalidatedRows) > 0.05;

                if (!hasChanges) {
                    // Nichts geändert: nicht schreiben, damit kein Journal-Eintrag entsteht
                    unchanged = true;
                    break;
                }

                // Neues Skript mit aktualisierten Werten
                updatedScript = new TableScriptDescription(
                    existingScript.Table,
                    keyname ?? existingScript.KeyName,
                    scriptContent ?? existingScript.Script,
                    image ?? existingScript.Image,
                    quickInfo ?? existingScript.QuickInfo,
                    adminInfo ?? existingScript.AdminInfo,
                    userGroups ?? existingScript.UserGroups,
                    eventTypes ?? existingScript.EventTypes,
                    needRow ?? existingScript.NeedRow,
                    readOnly ?? existingScript.ValuesReadOnly,
                    failedReason ?? existingScript.FailedReason,
                    savedVariables ?? existingScript.SavedVariables.ToList(),
                    stoppedtimecount ?? existingScript.StoppedTimeCount,
                    averageruntime ?? existingScript.AverageRunTime,
                    averageinvalidatedrows ?? existingScript.AverageInvalidatedRows
                );
                break;
            }

            if (!found && !isDisposed) { updatedScript = script; }
        }

        if (!found && isDisposed) { return true; }

        // Unverändert: nichts zu schreiben
        if (unchanged) { return true; }

        // Schreiben außerhalb des Locks: Es feuert Events, deren Subscriber auf den
        // UI-Thread invoken. Unter dem Lock deadlockt das mit UI-Lesern des Getters.
        if (updatedScript is null) {
            // found && isDisposed: das Skript wird entfernt
            if (tb.IsLegacyFormat) {
                // Legacy-Format: Collections werden komplett überschrieben
                var rest = new List<TableScriptDescription>();

                foreach (var existingScript in tb._eventScript) {
                    if (ReferenceEquals(existingScript, script) || existingScript.KeyName == script.KeyName && existingScript.Script == script.Script) { continue; }

                    rest.Add(existingScript);
                }

                tb.EventScript = new TableScriptCollection(tb, rest);
                return true;
            }

            // Binärformat: gezielte Entfernung je Skript
            return tb.EventScript.Remove(script.KeyName);
        }

        if (tb.IsLegacyFormat) {
            // Legacy-Format: Collections werden komplett überschrieben
            var scripts = new List<TableScriptDescription>();
            var replaced = false;

            foreach (var existingScript in tb._eventScript) {
                if (ReferenceEquals(existingScript, script) || existingScript.KeyName == script.KeyName && existingScript.Script == script.Script) {
                    scripts.Add(updatedScript);
                    replaced = true;
                    continue;
                }

                scripts.Add(existingScript);
            }

            if (!replaced) { scripts.Add(updatedScript); }

            tb.EventScript = new TableScriptCollection(tb, scripts);
            return true;
        }

        // Binärformat: gezielte granulare Änderung je Skript (Navigationspfad in die Fragmente)
        return tb.EventScript.Update(updatedScript);
    }

    public static void WaitScriptsDone() {
        var sw = Stopwatch.StartNew();
        var runTimeID = string.Join('\r', ExecutingScriptThreadsAnyTable);

        var myThread = Environment.CurrentManagedThreadId.ToString10();

        while (HasActiveThreadsExcept(myThread)) {
            try {
                RowCollection.InvalidatedRowsManager.DoAllInvalidatedRows(null, true, null);
                Pause(1, true);
                var newRunTimeID = string.Join('\r', ExecutingScriptThreadsAnyTable);

                if (runTimeID != newRunTimeID) {
                    // Aktivität erkannt - Timer zurücksetzen
                    sw.Restart();
                    runTimeID = newRunTimeID;
                } else if (sw.ElapsedMilliseconds > 10 * 60 * 1000) {
                    // Nur bei Inaktivität abbrechen
                    break;
                }
            } catch { /* WaitScriptsDone: Fehler bei der Ausführung von InvalidatedRows wird ignoriert */ }
        }
    }

    public virtual string[]? AllAvailableTables(List<Table>? allreadychecked) => null;

    /// <summary>
    /// Der komplette Pfad mit abschließenden \
    /// </summary>
    /// <returns></returns>
    public string AssetFolderWhole() {
        if (_assetFolderTemp is not null) { return _assetFolderTemp; }

        if (!string.IsNullOrEmpty(_assetFolder)) {
            var t = _assetFolder.NormalizePath();
            if (t.IsValidFilePath()) {
                _assetFolderTemp = t;
                return t;
            }
        }

        if (this is TableFileNew tbf && !string.IsNullOrEmpty(tbf.Filename)) {
            var t = tbf.Filename.FilePath();

            if (!string.IsNullOrEmpty(_assetFolder)) {
                t = t + _assetFolder + "\\";
            } else {
                t = t + "Assets\\";
            }

            t = t.NormalizePath();
            if (t.IsValidFilePath()) {
                _assetFolderTemp = t;
                return t;
            }
        }
        _assetFolderTemp = string.Empty;
        return string.Empty;
    }

    /// <summary>
    /// Stellt sicher, dass die Zeile zum Chunk-Wert geladen ist.
    /// </summary>
    /// <param name="chunkValue">Der Chunk-Wert der Zeile.</param>
    /// <param name="trustProcessedFile">True: bereits verarbeitete Chunk-Dateien werden als aktuell vertraut. Nur die Anzeige-Reparatur (RepairVisibleRowsAfterDraw) darf true übergeben.</param>
    public virtual OperationResult BeSureRowIsLoaded(string chunkValue, bool trustProcessedFile) {
        var f = IsGenericEditable(false);
        return string.IsNullOrEmpty(f) ? OperationResult.Success : OperationResult.Failed(f);
    }

    public virtual bool BeSureToBeUpToDate(bool firstTime) => true;

    /// <summary>
    /// Info: TableScriptCommand.HasValueChangedScript kann schnell die Existenz Abgefragt werden
    /// </summary>
    /// <param name="notExistingValue">Der Wert, der zurückgebenen werden soll, wenn das Skript NICHT vorhanden ist</param>
    /// <returns></returns>
    public bool CanDoValueChangedScript(bool notExistingValue) => IsRowScriptPossible() && IsThisScriptOk(ScriptEventTypes.value_changed, notExistingValue);

    public string ChangeData(TableDataType command, ColumnItem? column, string previousValue, string changedTo) => ChangeData(command, column, null, previousValue, changedTo, UserName, DateTime.UtcNow, string.Empty, ChangeFlags.UserCommand);

    /// <summary>
    /// Setzt einen Wert dauerhaft (Speicher + Festplatte/Server) und führt Events und Systemspalten-Pflege aus.
    /// </summary>
    /// <param name="type"></param>
    /// <param name="column"></param>
    /// <param name="row"></param>
    /// <param name="previousValue"></param>
    /// <param name="changedTo"></param>
    /// <param name="user"></param>
    /// <param name="datetimeutc"></param>
    /// <param name="comment"></param>
    /// <param name="reason">Flags für Undo/Logging, Events und Systemspalten-Pflege.</param>
    public virtual string ChangeData(TableDataType type, ColumnItem? column, RowItem? row, string previousValue, string changedTo, string user, DateTime datetimeutc, string comment, ChangeFlags reason) {
        if (IsDisposed) { return "Tabelle verworfen!"; }
        if (IsFreezed) { return "Tabelle eingefroren: " + FreezedReason; }
        if (type.IsObsolete()) { return "Obsoleter Befehl angekommen!"; }

        if (row is not null) {
            var cv = row.ChunkValue;
            if (string.IsNullOrEmpty(cv) && !string.IsNullOrEmpty(changedTo)) { cv = changedTo; }
            if (IsValueEditable(TableDataType.UTF8Value_withoutSizeData, cv) is { Length: > 0 } f) { return f; }
            if (PrepareForEdit(TableDataType.UTF8Value_withoutSizeData, cv) is { Length: > 0 } df) { return df; }
        } else {
            if (IsValueEditable(type, string.Empty) is { Length: > 0 } f) { return f; }
            if (PrepareForEdit(type, string.Empty) is { Length: > 0 } df) { return df; }
        }

        var colName = column?.KeyName ?? string.Empty;

        // Bei Zellwerten die Events erst nach erfolgreichem Schreiben feuern,
        // damit ein Rollback unsichtbar bleibt (kein Trigger - Rollback - Trigger).
        var eventsAfterSuccess = type.IsCellValue() && reason.HasFlag(ChangeFlags.RaiseEvents);
        var internalFlags = eventsAfterSuccess ? reason & ~ChangeFlags.RaiseEvents : reason;

        // Bei Spaltenumbenennung die Ansichten VOR der Umbenennung
        // serialisieren — nur so kann das JSON-Fragment granular diffen,
        // weil die Ansichten nach der Umbenennung bereits den neuen
        // Spaltennamen tragen.
        var arrangementsBeforeRename = type == TableDataType.ColumnKey && column is not null
            ? _columnArrangements.ToString(false)
            : string.Empty;

        // ERST Speicher setzen
        var error = SetValueInternal(type, column, row, changedTo, user, datetimeutc, comment, internalFlags);
        if (!string.IsNullOrEmpty(error)) { return error; }

        // DANN Festplatte schreiben
        var f2 = WriteValueToDiscOrServer(type, previousValue, changedTo, colName, row, user, datetimeutc, comment);
        if (!string.IsNullOrEmpty(f2)) {
            Develop.Message(ErrorType.Warning, this, ImageCode.Tabelle, $"Rollback aufgrund eines Fehlers:\r\n{f2}");
            // Rollback: Vorherigen Wert im Speicher wiederherstellen
            SetValueInternal(type, column, row, previousValue, user, datetimeutc, string.Empty, ChangeFlags.IgnoreFreeze);
            return f2;
        }

        if (eventsAfterSuccess && column is not null && row is not null) {
            OnCellValueChanged(column, row, previousValue, changedTo);
        }

        // Bei Spaltenumbenennung auch ColumnArrangements aktualisieren
        if (type == TableDataType.ColumnKey && column is not null) {
            UpdateColumnArrangementsAfterRename(column, arrangementsBeforeRename);
        }

        return string.Empty;
    }

    public string CheckScriptError() {
        foreach (var script in _eventScript) {
            if (!script.IsOk()) { return $"{script.KeyName}: {script.ErrorReason()}"; }
        }
        return string.Empty;
    }

    /// <summary>
    /// Liefert die Spalten der Tabelle in der Speicherreihenfolge:
    /// Zuerst die Spalten aus Ansicht 1 (Index 1) in deren Reihenfolge,
    /// dann die verbleibenden Spalten alphabetisch nach KeyName.
    /// </summary>
    public List<ColumnItem> ColumnsInSaveOrder() {
        var result = new List<ColumnItem>();

        if (ColumnArrangements.Count > 1) {
            foreach (var col in ColumnArrangements[1].ListOfUsedColumn()) {
                if (col is { IsDisposed: false } c && !string.IsNullOrEmpty(c.KeyName)) { result.AddIfNotExists(c); }
            }
        }

        foreach (var col in Column.OrderBy(t => t.KeyName)) {
            if (col is { IsDisposed: false } c && !string.IsNullOrEmpty(c.KeyName)) { result.AddIfNotExists(c); }
        }

        return result;
    }

    /// <summary>
    /// Übernimmt den kompletten Tabellenstand aus der Quelltabelle: Spalten, die
    /// geladenen Zeilen und alle Kopf-Werte. Das Nachladen der Zeilen der Quelle
    /// (LoadTableRows) obliegt dem Aufrufer.
    /// </summary>
    public string Update(IFragmentStoreable source) {
        if (IsDisposed) { return "Tabelle verworfen"; }
        if (source is not Table sourceTable) { return "Quelltyp ungültig"; }
        if (sourceTable.IsDisposed) { return "Quelltabelle verworfen"; }

        sourceTable.Column.CopyTo(Column);
        sourceTable.Row.CopyTo(Row);

        Caption = sourceTable.Caption;
        GlobalShowPass = sourceTable.GlobalShowPass;
        RowQuickInfo = sourceTable.RowQuickInfo;
        StandardFormulaFile = sourceTable.StandardFormulaFile;
        AssetFolder = sourceTable.AssetFolder;
        SymbolFolder = sourceTable.SymbolFolder;
        Tags = sourceTable.Tags;
        DictionaryWords = sourceTable.DictionaryWords;
        PermissionGroupsNewRow = sourceTable.PermissionGroupsNewRow;
        TableAdmin = sourceTable.TableAdmin;
        CliRights = sourceTable.CliRights;

        SortDefinition = sourceTable.SortDefinition is not null
            ? new RowSortDefinition(this, sourceTable.SortDefinition.ParseableItems().FinishParseable())
            : null;

        List<UniqueValueDefinition> uniqueCopies = [];

        if (sourceTable.UniqueValues is { Count: > 0 }) {
            foreach (var unique in sourceTable.UniqueValues) {
                uniqueCopies.Add(new UniqueValueDefinition(this, unique.ParseableItems().FinishParseable()));
            }
        }

        // Klassischer Ganzsatz-Schreibweg: Der Setter schreibt im Legacy-Format
        // den ganzen Definitions-Satz, im binären Format granular.
        UniqueValues = new(this, uniqueCopies);

        // Tief kopiert und per Update übernehmen: Bestehende Ansichten
        // behalten ihre Instanz, damit Referenzen gültig bleiben. Der
        // öffentliche Setter prüft das Editier-Recht der Spaltenanordnung und
        // würde die Übernahme im Lade-Kontext verweigern. Die Ansichten müssen
        // auf die eigene Tabelle und deren Spalten zeigen.
        List<ColumnViewCollection> viewsCopy = [];

        foreach (var view in sourceTable.ColumnArrangements) {
            if (view is { IsDisposed: false }) {
                viewsCopy.Add(new ColumnViewCollection(this, view.ParseableItems().FinishParseable()));
            }
        }

        _ = _columnArrangements.Update(viewsCopy);

        List<TableScriptDescription> scriptCopies = [];

        if (sourceTable.EventScript is { Count: > 0 }) {
            foreach (var script in sourceTable.EventScript) {
                scriptCopies.Add(new TableScriptDescription(this, script.ParseableItems().FinishParseable()));
            }
        }

        // Klassischer Ganzsatz-Schreibweg: Der Setter schreibt im Legacy-Format
        // den ganzen Skript-Satz, im binären Format granular.
        EventScript = new(this, scriptCopies);

        Variables = sourceTable.Variables;

        MainChunkLoadDone = true;

        // Metadaten direkt per Feldzuweisung übernehmen - die öffentlichen Setter
        // würden ChangeData auslösen.
        _creator = sourceTable._creator;
        _createDate = sourceTable._createDate;
        _eventScriptVersion = sourceTable._eventScriptVersion;
        _powerEditTime = sourceTable._powerEditTime;
        _temporaryTableMasterUser = sourceTable._temporaryTableMasterUser;
        _temporaryTableMasterTimeUtc = sourceTable._temporaryTableMasterTimeUtc;
        _temporaryTableMasterApp = sourceTable._temporaryTableMasterApp;
        _temporaryTableMasterMachine = sourceTable._temporaryTableMasterMachine;
        _temporaryTableMasterId = sourceTable._temporaryTableMasterId;

        OnUpdateCompleted(sourceTable);

        return string.Empty;
    }

    /// <summary>
    /// Nachbereitung des Tabellenstands-Übernehmens; Unterklassen ergänzen hier
    /// Pflegeaufgaben, die erst nach allen Kopier-Zuweisungen laufen dürfen.
    /// </summary>
    protected internal virtual void OnUpdateCompleted(Table sourceTable) { }

    public VariableCollection CreateVariableCollection(RowItem? row, bool allReadOnly, bool tableHeadVariables, bool virtualcolumns, bool extendedVariable, IEnumerable<FilterItem>? filter) {

        #region Variablen für Skript erstellen

        VariableCollection vars = [];

        if (row is { IsDisposed: false }) {
            foreach (var thisCol in Column) {
                var v = RowItem.CellToVariable(vars, thisCol, row, allReadOnly, virtualcolumns);
                if (v is not null) { vars.Add(v); }
            }

            vars.Add(new RowScriptVariable("CurrentRow", row, true, "Die Zeile, mit der das Skript aufgerufen wurde."));
            vars.Add(new StringScriptVariable(KeyInputRowKey, row.KeyName, true, "Der interne Zeilenschlüssel der Zeile, mit der das Skript aufgerufen wurde."));
            vars.Add(new StringScriptVariable(KeyChunk, row.ChunkValue, true, "Der Chunk-Wert der Eingangszeile"));
        }

        if (filter is not null) {
            var num = 0;
            foreach (var thisFilter in filter) {
                vars.Add(new FilterScriptVariable($"FilterInput{num}", thisFilter, true, "Ein Eingangsfilter"));
                num++;
            }
        }

        if (tableHeadVariables) {
            foreach (var thisvar in Variables.ToStringableListVariable()) {
                // Typ der Original-Variable erhalten (Bool, Double, …),
                // damit WriteBackVariables -> Combine den Wert typsicher zurückschreiben kann.
                // NewByTypeName + GetValueFrom statt Clone: gleicher Mechanismus wie in
                // Collection.Combine, ohne Serialisierungs-Roundtrip.
                var v = ParseableItem.NewByTypeName<ScriptVariable>(thisvar.MyClassId);
                if (v is null) {
                    Develop.DebugPrint(nameof(CreateVariableCollection) + ": Typ " + thisvar.MyClassId + " konnte nicht erzeugt werden.");
                    continue;
                }
                v.KeyName = "TB_" + thisvar.KeyName;
                v.ReadOnly = false; // notwendig, damit GetValueFrom den Wert setzen darf
                _ = v.GetValueFrom(thisvar);
                v.Comment = "Tabellen-Kopf-Variable\r\n" + thisvar.Comment;
                vars.Add(v);
            }
        }

        vars.Add(new StringScriptVariable("Application", Develop.AppName(), true, "Der Name der App, die gerade geöffnet ist."));
        vars.Add(new StringScriptVariable("User", UserName, true, "ACHTUNG: Keinesfalls dürfen benutzerabhängig Werte verändert werden."));
        vars.Add(new StringScriptVariable("UserGroup", UserGroup, true, "ACHTUNG: Keinesfalls dürfen gruppenabhängig Werte verändert werden."));
        vars.Add(new BoolScriptVariable("Administrator", IsAdministrator(), true, "ACHTUNG: Keinesfalls dürfen gruppenabhängig Werte verändert werden.\r\nDiese Variable gibt zurück, ob der Benutzer Admin für diese Tabelle ist."));
        vars.Add(new StringScriptVariable("Tablename", KeyName, true, "Der aktuelle Tabellenname."));
        vars.Add(new TableScriptVariable("CurrentTable", this, true, "Die aktuelle Tabelle"));
        vars.Add(new BoolScriptVariable("ReadOnly", IsFreezed, true, "Ob die aktuelle Tabelle schreibgeschützt ist."));
        vars.Add(new DoubleScriptVariable("Rows", Row.Count, true, "Die Anzahl der Zeilen in der Tabelle"));
        vars.Add(new StringScriptVariable("StartTimeUTC", DateTime.UtcNow.ToString7(), true, "Die Uhrzeit, wann das Skript gestartet wurde."));
        vars.Add(new RowScriptVariable("RowEmpty", null, true, "Dummy Zeile ohne Inhalt"));

        if (Column.First is { IsDisposed: false } fc) {
            vars.Add(new StringScriptVariable("NameOfFirstColumn", fc.KeyName, true, "Der Name der ersten Spalte"));

            if (row is not null) {
                vars.Add(new StringScriptVariable("ValueOfFirstColumn", row.CellGetString(fc), true, "Der Wert der ersten Spalte der Zeile als String"));
                // Andere Row Felder siehe oben
            }
        }

        //  vars.Add(new String("additionalfilespath", AssetFolderWhole(), true, "OBSOLETE: AssetFolder benutzen!")); // TODO: entfernen

        vars.Add(new StringScriptVariable("AssetFolder", AssetFolderWhole(), true, "Der Dateipfad, in dem zusätzliche Daten gespeichert werden."));
        vars.Add(new BoolScriptVariable(KeyExtendend, extendedVariable, true, "Marker, ob das Skript erweiterte Befehle und Laufzeiten akzeptiert."));
        vars.Add(new ListOfStringsScriptVariable("ErrorColumns", [], true, "Spalten, die mit SetError fehlerhaft gesetzt wurden."));

        if (virtualcolumns) {
            vars.Add(new StringScriptVariable("RowColor", string.Empty, false, "Die Zeilenfarbe\r\nMuss Werte im Format RGB oder ARGB enthalten.\r\nBeispiel: #ff0000 oder #ff120320"));
        }

        #endregion

        return vars;
    }

    /// <summary>
    /// AssetFolder/Tabellepfad mit Forms und abschließenden \
    /// </summary>
    public string DefaultFormulaPath() {
        if (!string.IsNullOrEmpty(AssetFolderWhole())) { return AssetFolderWhole() + "Forms\\"; }
        return string.Empty;
    }

    /// <summary>
    /// AssetFolder/Tabellepfad mit Layouts und abschließenden \
    /// </summary>
    public string DefaultLayoutPath() {
        if (!string.IsNullOrEmpty(AssetFolderWhole())) { return AssetFolderWhole() + "Layouts\\"; }
        return string.Empty;
    }

    /// <summary>
    /// Entfernt die Systemspalte SysRowSortIndex für die benutzerdefinierte Sortierung.
    /// Die Tabellensortierung kehrt zum Standardverhalten zurück.
    /// </summary>
    public void DisableCustomSort() {
        if (IsDisposed) { return; }
        if (Column.SysRowSortIndex is not { IsDisposed: false } sortCol) { return; }

        Column.Remove(sortCol, "Benutzerdefinierte Sortierung deaktiviert");
        RepairAfterParse();
    }

    public void Dispose() {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Erstellt die Systemspalte SysRowSortIndex und nummeriert alle vorhandenen
    /// Zeilen in der Reihenfolge der aktuellen Sortierung fortlaufend.
    /// </summary>
    public void EnableCustomSort() {
        if (IsDisposed) { return; }
        if (IsTableChunk(this)) { return; }
        if (Column.SysRowSortIndex is { IsDisposed: false }) { return; }

        var r = SortDefinition?.SortedRows(Row) ?? [.. Row];

        Column.GenerateAndAddSystem(SystemColumnKeys.RowSortIndex);
        RepairAfterParse();

        RenumberRows(r, "Benutzerdefinierte Sortierung aktiviert");
    }

    public void EnableScript() {
        Column.GenerateAndAddSystem(SystemColumnKeys.RowState);
        Column.GenerateAndAddSystem(SystemColumnKeys.DateChanged);
        Column?.Table?.RepairAfterParse();
    }

    /// <summary>
    ///
    /// </summary>
    /// <param name="script">Wenn keine TableScriptDescription ankommt, hat die Vorroutine entschieden, dass alles ok ist</param>
    /// <param name="produktivphase"></param>
    /// <param name="row"></param>
    /// <param name="args"></param>
    /// <param name="tableHeadVariables"></param>
    /// <param name="extended">True, wenn valueChanged im erweiterten Modus aufgerufen wird</param>
    /// <param name="ignoreError"></param>
    /// <param name="additionalVariables">Zusätzliche Variablen (z. B. FormTags), die dem Skript mitgegeben werden</param>
    /// <returns></returns>
    public ScriptEndedFeedback ExecuteScript(TableScriptDescription script, bool produktivphase, RowItem? row, List<string>? args, bool tableHeadVariables, bool extended, bool ignoreError, VariableCollection? additionalVariables) {
        // Vorab-Prüfungen
        var f = ExternalAbortScriptReason(script.EventTypes, extended);
        if (!string.IsNullOrEmpty(f) && produktivphase) { return new ScriptEndedFeedback($"Automatische Prozesse aktuell nicht möglich: {f}", false, false, script.KeyName); }

        f = IsGenericEditable(false);
        if (!string.IsNullOrEmpty(f)) { return new ScriptEndedFeedback($"Automatische Prozesse aktuell nicht möglich: {f}", false, false, script.KeyName); }

        if (!ignoreError && !script.IsOk()) { return new ScriptEndedFeedback($"Das Skript ist fehlerhaft: {script.ErrorReason()}", false, true, script.KeyName); }

        if (script.NeedRow && row is null) { return new ScriptEndedFeedback("Zeilenskript aber keine Zeile angekommen.", false, false, script.KeyName); }
        if (!script.NeedRow) { row = null; }

        if (!ignoreError && row is not null && RowCollection.TryGetFailedReason(row, out var reason)) {
            return new ScriptEndedFeedback($"Das Skript konnte die Zeile nicht durchrechnen: {reason}", false, false, script.KeyName);
        }

        if (produktivphase) {
            extended = extended || !script.MayAffectUser;
        }

        var isNewId = false;
        var scriptThreadId = Environment.CurrentManagedThreadId.ToString10();
        if (!script.ValuesReadOnly) {
            WaitScriptsDone();

            if (!ExecutingScriptThreadsAnyTable.Contains(scriptThreadId)) {
                ExecutingScriptThreadsAnyTable.Add(scriptThreadId);
                isNewId = true;
            }
        }

        try {
            var startValues = row is { IsDisposed: false } ? row.CellStartValues() : [];
            object addinfo = this;

            if (row is { IsDisposed: false }) { addinfo = row; }

            var vars = CreateVariableCollection(row, script.ValuesReadOnly, tableHeadVariables, script.VirtalColumns, extended, null);
            AddAttributes(vars, args ?? []);

            if (additionalVariables is { Count: > 0 } av) {
                foreach (var v in av) { vars.Add(v); }
            }

            // Nur bei Skripten, die von außerhalb angestoßen werden können (Benutzergruppen vorhanden):
            // Erfolgsmeldung, die nach dem Skript statt der Standardmeldung angezeigt wird.
            if (script.UserGroups.Count > 0) {
                vars.Add(new StringScriptVariable(KeyShortSuccessMessage, string.Empty, false, "Kann im Skript gesetzt werden, um die Erfolgsmeldung zu beeinflussen.\r\nBis drei Wörter: Anzeige als QuickNote am Mauszeiger.\r\nLängere Texte: Anzeige in einer MessageBox."));
            }

            var meth = ScriptCommand.GetMethods(script.AllowedMethodsMaxLevel(extended));

            if (script.VirtalColumns) {
                meth.Add(SetErrorScriptCommand.Method);
                var gn = ScriptCommand.AllMethods.Instances.FirstOrDefault(m => m.Command == "getnote");
                if (gn is not null) { meth.Add(gn); }
            }

            #region Diagnose-Variablen bei Skript-Fehlern

            var varCount = vars.Count;
            vars.Add(new DoubleScriptVariable("AvailableMethodCount", meth.Count, true, "Anzahl der verfügbaren Methoden. Diagnose-Variable bei Skript-Fehlern, um zu prüfen, ob alles richtig geladen wurde."));
            vars.Add(new DoubleScriptVariable("AvailableVariableCount", varCount, true, "Anzahl der verfügbaren Variablen. Diagnose-Variable bei Skript-Fehlern, um zu prüfen, ob alles richtig geladen wurde."));

            #endregion

            #region Script ausführen

            var ki = Caption;

            if (row is { IsDisposed: false }) { ki = ki + "\\" + row.CellFirstString(); }

            var scp = new ScriptProperties(script.KeyName, meth, produktivphase, script.Attributes(), addinfo, script.KeyName, ki);

            var sc = new Script(vars, scp) {
                ScriptText = script.Script
            };

            AbortReason abr = extended ? ExternalAbortScriptReasonExtended : ExternalAbortScriptReason;
            var timew = Stopwatch.StartNew();
            var scf = sc.Parse(0, $"{Caption}/{script.KeyName}", abr);

            #endregion

            #region Fehlerprüfungen

            UpdateScript(script, scf, scp.DebugOutput, timew, row, extended, produktivphase, ignoreError, scp.InvalidierteZeilen);

            if (scf.Failed) { return scf; }

            if (row is not null && !script.ValuesReadOnly) {
                if (row.IsDisposed) { return new ScriptEndedFeedback("Die geprüfte Zeile wurde verworfen", false, false, script.KeyName); }
                if (Column.SysRowChangeDate is null) { return new ScriptEndedFeedback("Zeilen können nur geprüft werden, wenn Änderungen der Zeile geloggt werden.", false, false, script.KeyName); }
                if (row.FirstChangedCell(startValues) is not null) {
                    return new ScriptEndedFeedback("Zeile wurde während des Skriptes verändert.", false, false, script.KeyName);
                }
            }

            #endregion

            var wb = WriteBackVariables(row, vars, script.VirtalColumns, tableHeadVariables, script.KeyName, produktivphase && !script.ValuesReadOnly, startValues);
            if (wb is { Length: > 0 }) { return new ScriptEndedFeedback(wb, false, false, script.KeyName); }

            //  Erfolgreicher Abschluss
            // Vor dem Count-Check entfernen, damit die Prüfung korrekt ist.
            // isNewId zurücksetzen, damit das finally das Remove nicht wiederholt.
            if (isNewId) {
                ExecutingScriptThreadsAnyTable.Remove(scriptThreadId);
                isNewId = false;
            }

            if (!produktivphase) { return scf; }

            if (ExecutingScriptThreadsAnyTable.Count == 0) {
                RowCollection.InvalidatedRowsManager.DoAllInvalidatedRows(row, extended, null);
            }

            return scf;
        } catch (Exception ex) {
            Develop.AbortAppIfStackOverflow();
            Develop.DebugPrint("Skript-Ausführungsfehler: ", ex);
            return new ScriptEndedFeedback("Unerwarteter Fehler: " + ex.Message, false, false, script.KeyName);
        } finally {
            if (isNewId) { ExecutingScriptThreadsAnyTable.Remove(scriptThreadId); }
        }
    }

    /// <summary>
    ///
    /// </summary>
    /// <param name="eventname"></param>
    /// <param name="scriptname"></param>
    /// <param name="produktivphase"></param>
    /// <param name="row"></param>
    /// <param name="args"></param>
    /// <param name="tbHeadVariables"></param>
    /// <param name="extended">True, wenn valueChanged im erweiterten Modus aufgerufen wird</param>
    /// <param name="retrySeconds">Maximale Zeit für Retry bei GiveItAnotherTry, 0 = kein Retry</param>
    /// <returns></returns>
    public ScriptEndedFeedback ExecuteScript(ScriptEventTypes? eventname, string? scriptname, bool produktivphase, RowItem? row, List<string>? args, bool tbHeadVariables, bool extended, float retrySeconds) {
        scriptname ??= string.Empty;

        if (eventname is not null && !string.IsNullOrWhiteSpace(scriptname)) {
            Develop.DebugError("Event und Skript angekommen!");
            return new ScriptEndedFeedback("Event und Skript angekommen!", false, false, "Allgemein");
        }

        if (eventname is null && string.IsNullOrWhiteSpace(scriptname)) {
            return new ScriptEndedFeedback("Weder Eventname noch Skriptname angekommen", false, false, "Allgemein");
        }

        TableScriptDescription? script = null;
        if (string.IsNullOrWhiteSpace(scriptname) && eventname is { } ev) {
            var l = EventScript.Get(ev);

            if (!IsThisScriptOk(ev, true)) {
                var namen = string.Join(", ", l.Select(s => s.KeyName));
                return new ScriptEndedFeedback($"Skript '{namen}' defekt", false, false, namen);
            }

            Develop.Message(ErrorType.DevelopInfo, this, ImageCode.Tabelle, $"Ereignis ausgelöst: {eventname}");

            if (l.Count == 1) {
                script = l[0];
            } else if (l.Count == 0) {
                var vars = CreateVariableCollection(row, true, tbHeadVariables, true, false, null);
                return new ScriptEndedFeedback(vars, string.Empty);
            }
        } else {
            script = EventScript.GetByKey(scriptname, StringComparison.OrdinalIgnoreCase);
        }

        if (script is null) { return new ScriptEndedFeedback("Skript nicht gefunden.", false, false, scriptname); }
        if (!script.IsOk()) { return new ScriptEndedFeedback($"Skript '{script.KeyName}' defekt", false, false, script.KeyName); }

        if (retrySeconds <= 0) {
            return ExecuteScript(script, produktivphase, row, args, tbHeadVariables, extended, false, null);
        }

        var startTime = DateTime.UtcNow;
        var maxAttempts = Math.Max(5, (int)(retrySeconds * 10));
        var attempt = 0;

        do {
            attempt++;
            var erg = ExecuteScript(script, produktivphase, row, args, tbHeadVariables, extended, false, null);

            if (!erg.Failed) { return erg; }

            if (!erg.GiveItAnotherTry || attempt >= maxAttempts || DateTime.UtcNow.Subtract(startTime).TotalSeconds > retrySeconds) {
                return erg;
            }

            Thread.Sleep(20);
        } while (true);
    }

    public string ExternalAbortScriptReason() => ExternalAbortScriptReason(ScriptEventTypes.Ohne_Auslöser, false);

    public string ExternalAbortScriptReasonExtended() => ExternalAbortScriptReason(ScriptEventTypes.Ohne_Auslöser, true);

    public string? FormulaFileName() {
        if (FileExists(_standardFormulaFile)) { return _standardFormulaFile; }
        if (FileExists(AssetFolderWhole() + _standardFormulaFile)) { return AssetFolderWhole() + _standardFormulaFile; }
        if (FileExists(DefaultFormulaPath() + _standardFormulaFile)) { return DefaultFormulaPath() + _standardFormulaFile; }
        return null;
    }

    /// <summary>
    /// Friert die Tabelle komplett ein, nur noch Ansicht möglich.
    /// Setzt auch ReadOnly.
    /// </summary>
    /// <param name="reason"></param>
    public virtual void Freeze(string reason) {
        if (string.IsNullOrEmpty(reason)) { reason = "Eingefroren"; }

        if (!IsFreezed) {
            Develop.Message(ErrorType.Info, this, ImageCode.Tabelle, $"Tabelle {KeyName} wird eingefroren: {reason}");
        }

        FreezedReason = reason;

        Develop.EndLog($"Freeze '{KeyName}': Vor OnWriteAccessChanged (Grund: {reason})");
        OnWriteAccessChanged();
        Develop.EndLog($"Freeze '{KeyName}': Nach OnWriteAccessChanged");
    }

    public List<string> GetAllLayoutsFileNames() {
        List<string> path = [];
        var r = new List<string>();
        if (!IsDisposed) {
            path.Add(DefaultLayoutPath());
            if (!string.IsNullOrEmpty(AssetFolderWhole())) { path.Add(AssetFolderWhole()); }
        }

        foreach (var thisP in path) {
            if (DirectoryExists(thisP)) {
                var e = GetFiles(thisP);
                foreach (var thisFile in e) {
                    if (thisFile.FileType() is FileFormat.HTML or FileFormat.Textdocument or FileFormat.Visitenkarte or FileFormat.BlueCreativeFile or FileFormat.XMLFile) {
                        r.Add(thisFile);
                    }
                }
            }
        }
        return r;
    }

    /// <summary>
    /// IHasScript: Liefert alle Tabellen-Skripte (EventScript).
    /// </summary>
    public IEnumerable<ScriptDescription> GetAllScripts() => EventScript;

    /// <summary>
    /// IHasScript: Ersetzt den Inhalt des Tabellen-Skripts.
    /// </summary>
    public bool SetScript(ScriptDescription script, string newScript) {
        if (script is not TableScriptDescription tableScript) { return false; }
        return UpdateScript(tableScript, scriptContent: newScript, failedReason: string.Empty, stoppedtimecount: Math.Min(20, tableScript.StoppedTimeCount));
    }

    public string ImportCsv(string importText, bool zeileZuordnen, string splitChar, bool eliminateMultipleSplitter, bool eliminateSplitterAtStart) =>
                                            CsvHelper.ImportCsv(this, importText, zeileZuordnen, splitChar, eliminateMultipleSplitter, eliminateSplitterAtStart);

    public string ImportCsv(string importText, bool zeileZuordnen, char separator = ';', bool eliminateMultipleSplitter = false, bool eliminateSplitterAtStart = false) =>
                                    CsvHelper.ImportCsv(this, importText, zeileZuordnen, separator, eliminateMultipleSplitter, eliminateSplitterAtStart);

    /// <summary>
    /// Verständlicher Name eines Empfänger-Typs im Pfad-Kontext: Die Vorfahren-Sätze
    /// bestimmen den Zahlraum (Tabelle, Sammlung, Item); unbekannte Werte liefern die
    /// Zahl. Grundlage der Typ-Spalte im Fragment-Editor.
    /// </summary>
    public static string GetNameOf(ReadOnlySpan<FragmentRecord> path) {
        // Scoped Listen-Köpfe der Chunks und Nav-Sätze benennen den Zahlraum der Folge-Sätze.
        if (path.Length > 1 && path[0].TagType is FragmentTagType.ItemPath or FragmentTagType.ItemList or FragmentTagType.ItemListChunk) {
            return GetNameOf(path[1..]);
        }

        if (path[0].TagType == FragmentTagType.UndoHistory) {
            // Undo-Blöcke enthalten nachgestellte Journal-Einträge — wieder Tabellen-Raum.
            return path.Length == 1 ? nameof(FragmentTagType.UndoHistory) : GetNameOf(path[1..]);
        }

        if (path.Length == 1) { return ((TableFragmentType)path[0].LeafType).ToString(); }

        // Der erste Kette-Eintrag benennt den Empfänger; dessen Zahlraum gilt für den Rest der Kette.
        switch ((TableFragmentType)path[0].LeafType) {
            case TableFragmentType.Columns:
                return ColumnCollection.GetNameOf(path[1..]);

            case TableFragmentType.Rows:
                return RowCollection.GetNameOf(path[1..]);

            case TableFragmentType.UniqueDefinitions:
                return UniqueValueCollection.GetNameOf(path[1..]);

            case TableFragmentType.Scripts:
                return TableScriptCollection.GetNameOf(path[1..]);

            case TableFragmentType.VariableCollection:
                return VariableCollection.GetNameOf(path[1..]);

            case TableFragmentType.ColumnArrangements:
                return ColumnArrangementCollection.GetNameOf(path[1..]);

            case TableFragmentType.SortDefinition:
                return RowSortDefinition.GetNameOf(path[1..]);

            default:
                return ((TableFragmentType)path[^1].LeafType).ToString();
        }
    }

    public bool IsAdministrator() {
        if (string.Equals(UserGroup, Cli, StringComparison.OrdinalIgnoreCase)) { return false; } // Die CLI ist nie Tabellen-Administrator
        if (string.Equals(UserGroup, Administrator, StringComparison.OrdinalIgnoreCase)) { return true; }
        if (_tableAdmin.Count == 0) { return false; }
        if (_tableAdmin.Contains(Everybody, StringComparer.OrdinalIgnoreCase)) { return true; }
        if (!string.IsNullOrEmpty(UserName) && _tableAdmin.Contains("#User: " + UserName, StringComparer.OrdinalIgnoreCase)) { return true; }
        return !string.IsNullOrEmpty(UserGroup) && _tableAdmin.Contains(UserGroup, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Überprüft, ob ein generelles Bearbeiten eine Wertes möglich ist.
    /// Dieser Wert kann sich im Laufe der Ausführung ändern. (z.B. wenn eine Tabelle komplett geladen wurde)
    /// </summary>
    public virtual string IsGenericEditable(bool isloading) {
        if (IsDisposed) { return "Tabelle verworfen."; }
        if (IsFreezed) { return $"Tabelle eingefroren: {FreezedReason}"; }

        if (!isloading && !MainChunkLoadDone) { return "Laden noch nicht abgeschlossen"; }

        if (IntParse(LoadedVersion.Replace(".", string.Empty)) > IntParse(TableVersion.Replace(".", string.Empty))) {
            return $"Dieses Programm kann Tabellen nur bis Version {TableVersion} bearbeiten.";
        }

        return string.Empty;
    }

    /// <summary>
    /// Prüft, ob die Tabelle aktuell bearbeitet werden kann.
    /// </summary>
    /// <returns></returns>
    string IEditable.IsNowEditable() => IsGenericEditable(false);

    public string IsNowNewRowPossible(string? chunkValue, bool checkUserRights) {
        if (IsDisposed) { return "Tabelle verworfen"; }
        if (Column.Count == 0) { return "Keine Spalten vorhanden"; }

        if (!IsThisScriptOk(ScriptEventTypes.InitialValues, true)) { return "Skripte nicht ausführbar"; }

        if (!checkUserRights) { return string.Empty; }

        if (Column.First is not { IsDisposed: false } fc) { return "Erste Spalte nicht definiert"; }

        return IsCellEditable(fc, null, chunkValue, true);
    }

    public bool IsRowScriptPossible() {
        if (Column.SysRowChangeDate is null) { return false; }
        if (Column.SysRowState is null) { return false; }
        return string.IsNullOrEmpty(IsGenericEditable(false));
    }

    /// <summary>
    /// Prüft, ob das Skript des angegebenen Typs ausführbar (OK) ist.
    /// Info: ValueChangedScript kann schnell mit TableScriptCommand.HasValueChangedScript abgefragt werden.
    /// </summary>
    /// <param name="type">Der Skript-Ereignistyp.</param>
    /// <param name="notExistingValue">Der Wert, der zurückgegeben werden soll, wenn das Skript NICHT vorhanden ist.</param>
    /// <returns>true, wenn genau ein Skript existiert und dieses OK ist (bzw. <paramref name="notExistingValue"/> bei keinem Skript). false, wenn mehrere Skripte vorhanden sind oder das gefundene Skript defekt ist.</returns>
    public bool IsThisScriptOk(ScriptEventTypes type, bool notExistingValue) {
        var l = _eventScript.Get(type);

        if (l.Count > 1) { return false; }

        if (l.Count == 0) { return notExistingValue; }

        return l[0].IsOk();
    }

    public virtual string IsValueEditable(TableDataType type, string? chunkValue) => IsGenericEditable(false);

    /// <summary>
    /// Prüft, ob diese Instanz der registrierte Master der Tabelle ist.
    /// Der Master-Eintrag muss mindestens <paramref name="ranges"/> Minuten alt sein (Propagations-Schutz),
    /// und älter als <paramref name="rangee"/> Minuten zählt er als abgelaufen.
    /// </summary>
    /// <param name="ranges">Mindestalter des Master-Eintrags in Minuten, ab dem er vertraut wird.</param>
    /// <param name="rangee">Maximalalter des Master-Eintrags in Minuten, bis dem er gilt.</param>
    /// <param name="updateAllowed">True lädt den Master-Status zuvor von der Festplatte.</param>
    /// <returns></returns>
    public virtual bool AmITemporaryMaster(int ranges, int rangee, bool updateAllowed) {
        if (!MultiUserPossible) { return true; }
        if (!string.IsNullOrEmpty(IsGenericEditable(false))) { return false; }

        if (TemporaryTableMasterUser != UserName) { return false; }
        if (TemporaryTableMasterMachine != Environment.MachineName) { return false; }

        var d = DateTimeParse(TemporaryTableMasterTimeUtc);
        var mins = DateTime.UtcNow.Subtract(d).TotalMinutes;

        ranges = Math.Max(ranges, 0);

        // Info:
        // 5 Minuten, weil alle 3 Minuten SysUndogeprüft wird
        // 55 Minuten, weil alle 60 Minuten der Master wechseln kann
        return mins > ranges && mins < rangee;
    }

    /// <summary>
    /// Diese Routine darf nur aufgerufen werden, wenn die Daten der Tabelle von der Festplatte eingelesen wurden.
    /// </summary>
    public void TryToSetMeTemporaryMaster() {
        if (AmITemporaryMaster(TableFile.MasterBlockedMin, TableFile.MasterBlockedMax, true)) { return; }
        if (!NewMasterPossible()) { return; }
        MasterMe();
    }

    public void UnMasterMe() {
        Develop.EndLog($"UnMasterMe '{KeyName}': START");
        if (AmITemporaryMaster(TableFile.MasterBlockedMin, TableFile.MasterBlockedMax, false)) {
            if (AmITemporaryMaster(TableFile.MasterBlockedMin, TableFile.MasterBlockedMax, true)) {
                TemporaryTableMasterUser = "Unset: " + UserName;
                TemporaryTableMasterTimeUtc = DateTime.UtcNow.AddHours(-0.25).ToString5();
            }
        }
        Develop.EndLog($"UnMasterMe '{KeyName}': ENDE");
    }

    /// <summary>
    /// Lädt Zeilen der Tabelle nach. Je nach Tabellentyp werden andere Funktionen unterstützt
    /// </summary>
    /// <param name="oldest">True wird versucht, die ältesten Zeilen zu laden. Im normalfall langsamer, das Stände verglichen werden müssen</param>
    /// <param name="count">Die Mindestanzahl der Zeilen zum laden. -1 für alle</param>
    /// <returns></returns>
    public virtual bool LoadTableRows(bool oldest, int count) => BeSureToBeUpToDate(false);

    public virtual void MasterMe() {
        RowCollection.WaitDelay = 0;
        TemporaryTableMasterUser = UserName;
        TemporaryTableMasterTimeUtc = DateTime.UtcNow.ToString5();
        TemporaryTableMasterApp = Develop.AppExe();
        TemporaryTableMasterMachine = Environment.MachineName;
        TemporaryTableMasterId = MyId;
    }

    public string NextRowKey() {
        if (IsDisposed) { return string.Empty; }
        var tmp = 0;
        string key;

        do {
            key = GetUniqueKey(tmp, "row");
            tmp++;
        } while (Row.GetByKey(key) is not null);
        return key;
    }

    /// <summary>
    /// Hält die Werte der SysRowSortIndex-Spalte lückenlos und doppelfrei (1, 2, 3, ...):
    /// Beim Setzen eines Wertes weichen die überbrückten Zeilen Platz machend aus,
    /// beim Leeren oder Löschen einer Zeile rücken die Nachfolger in die Lücke.
    /// Wird nach jeder Änderung der Spalte automatisch ausgelöst; die Kettenreaktion
    /// der Rückungen endet von selbst, weil jede Rückung in ein unmittelbar zuvor
    /// freigewordenes Feld zielt und weitere Aufrufe keine Änderung mehr finden.
    /// </summary>
    /// <param name="editedRow">Die geänderte Zeile, oder null, wenn sie gelöscht wurde.</param>
    /// <param name="oldValue">Der bisherige Wert der Zelle bzw. der gelöschten Zeile.</param>
    /// <param name="newValue">Der neue Wert, oder leer bei Löschen/Leeren.</param>
    /// <param name="reason">Kommentar für die Rückungen.</param>
    public void NormalizeSortIndexRows(RowItem? editedRow, string oldValue, string newValue, string reason) {
        if (IsDisposed) { return; }
        if (Column.SysRowSortIndex is not { IsDisposed: false } sortCol) { return; }

        var oldIdx = int.TryParse(oldValue, out var oi) ? oi : -1;
        var newIdx = int.TryParse(newValue, out var ni) ? ni : -1;

        if (oldIdx < 0 && newIdx < 0) { return; }

        // Hochschieben (+1), wenn die Zeile nach oben rückt oder erstmals nummeriert wird;
        // Heruntschieben (-1), wenn sie nach unten rückt, geleert oder gelöscht wird.
        var shiftUp = newIdx >= 0 && (oldIdx < 0 || oldIdx > newIdx);

        var toShift = new List<(RowItem Row, int Value)>();
        foreach (var r in Row) {
            if (r is not { IsDisposed: false } || ReferenceEquals(r, editedRow)) { continue; }
            if (!int.TryParse(r.CellGetStringCore(sortCol), out var v)) { continue; }

            bool hit;
            if (newIdx < 0) {
                // Lücke durch Leeren oder Löschen: alle Nachfolger rücken nach.
                hit = v > oldIdx;
            } else if (shiftUp) {
                // Platz machen nach oben bzw. Erstvergabe: Nachfolgende weichen nach hinten aus.
                hit = v >= newIdx && (oldIdx < 0 || v < oldIdx);
            } else {
                // Zeile nach unten gezogen: der freigewordene Zwischenraum rückt nach oben.
                hit = v > oldIdx && v <= newIdx;
            }

            if (hit) { toShift.Add((r, v)); }
        }

        if (toShift.Count == 0) { return; }

        // Von der Lücke aus rücken: absteigend beim Hochschieben, aufsteigend beim
        // Heruntschieben — so trifft jede Rückung auf ein bereits freies Feld.
        toShift.Sort((x, y) => shiftUp ? y.Value.CompareTo(x.Value) : x.Value.CompareTo(y.Value));

        SuppressEvents();
        try {
            foreach (var (r, v) in toShift) {
                r.CellSet(sortCol, shiftUp ? v + 1 : v - 1, reason);
            }
        } finally {
            ResumeEvents();
        }
    }

    public void OnCanDoScript(CanDoScriptEventArgs e) {
        if (IsDisposed) { return; }
        if (IsEventsSuppressed) { return; }
        CanDoScript?.Invoke(this, e);
    }

    public void OnInvalidateView() {
        if (IsDisposed) { return; }
        if (IsEventsSuppressed) { return; }
        InvalidateView?.Invoke(this, System.EventArgs.Empty);
    }

    public void OnScriptChanged() {
        if (IsDisposed) { return; }
        if (IsEventsSuppressed) { return; }
        ScriptChanged?.Invoke(this, System.EventArgs.Empty);
    }

    public void OnViewChanged() {
        if (IsDisposed) { return; }
        if (IsEventsSuppressed) { return; }
        ViewChanged?.Invoke(this, System.EventArgs.Empty);
    }

    public void Optimize() {
        if (Row.Count < 5) { return; }

        foreach (var thisColumn in Column) {
            thisColumn.Optimize();

            if (thisColumn.RelationType == RelationType.None) {
                var x = thisColumn.Contents();
                if (x.Count == 0) {
                    Column.Remove(thisColumn, "Automatische Optimierung");
                    Optimize();
                    return;
                }
            }
        }
    }

    public bool Parse(byte[] data, bool isMain, HashSet<string>? parsedRowKeys) {
        var pointer = 0;
        var columnUsed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        try {
            ColumnItem? column = null;
            RowItem? row = null;
            var records = 0;

            do {
                if (pointer >= data.Length) { break; }

                var (i, command, value, columname, rowKey) = Parse(data, pointer);

                // Ohne Pointer-Fortschritt (unbekannte Laderoutine) würde die
                // Schleife denselben Satz endlos lesen.
                if (i <= pointer) { Freeze("Tabellen-Ladefehler"); return false; }

                pointer = i;
                records++;

                if (!command.IsObsolete()) {

                    #region Zeile suchen oder erstellen

                    if (!string.IsNullOrEmpty(rowKey)) {
                        parsedRowKeys?.Add(rowKey);
                        row = Row.GetByKey(rowKey);
                        if (row is not { IsDisposed: false }) {
                            Row.ExecuteCommand(TableDataType.Command_AddRow, rowKey, ChangeFlags.IgnoreFreeze, null, null, string.Empty);
                            row = Row.GetByKey(rowKey);
                        }

                        if (row is not { IsDisposed: false }) {
                            Develop.DebugError("Zeile hinzufügen Fehler");
                            Freeze("Zeile hinzufügen Fehler");
                            return false;
                        }
                    }

                    #endregion

                    #region Spalte suchen oder erstellen

                    if (!string.IsNullOrEmpty(columname)) {
                        column = Column[columname];
                        if (command == TableDataType.ColumnKey) {
                            if (column is not { IsDisposed: false }) {
                                Column.ExecuteCommand(TableDataType.Command_AddColumnByName, columname, ChangeFlags.IgnoreFreeze);
                                column = Column[columname];
                                if (column is not { IsDisposed: false }) {
                                    Develop.DebugError("Spalte hinzufügen Fehler");
                                    Freeze("Spalte hinzufügen Fehler");
                                    return false;
                                }
                            }
                            columnUsed.Add(column.KeyName);
                        }
                    }

                    #endregion

                    #region Bei verschlüsselten Tabellen Unlocked auf false setzen

                    // Passwort wird entkoppelt: Die Tabelle lädt IMMER ohne Passwort.
                    // Bei verschlüsselten Tabellen (GlobalShowPass gesetzt) wird
                    // Unlocked = false gesetzt. Die Passwort-Abfrage erfolgt erst
                    // bei der Anzeige im TableView.
                    if (command == TableDataType.GlobalShowPass && !string.IsNullOrEmpty(value)) {
                        Unlocked = false;
                    }

                    #endregion

                    if (command == TableDataType.EOF) { break; }

                    var error = SetValueInternal(command, column, row, value, UserName, DateTime.UtcNow, string.Empty, ChangeFlags.IgnoreFreeze);
                    if (!string.IsNullOrEmpty(error)) {
                        Freeze("Tabellen-Ladefehler");
                        Develop.DebugPrint("Schwerer Tabellenfehler:<br>Version: " + TableVersion + "<br>Datei: " + KeyName + "<br>Meldung: " + error);
                        return false;
                    }
                }
            } while (true);
        } catch (Exception ex) {
            Develop.DebugPrint(ErrorType.Warning, "Parse Fehler", ex);
            Freeze("Parse Fehler!");
            return false;
        }

        FinishMainParse(isMain, columnUsed);

        return true;
    }

    /// <summary>
    /// Nachbereitung eines Haupt-Ladevorgangs: entfernt Spalten, Zeilen und Zellen,
    /// die nicht in den geladenen Daten stehen, und prüft die Tabellen-Version gegen
    /// die geladene Datei-Version.
    /// </summary>
    public void FinishMainParse(bool isMain, HashSet<string> columnUsed) {
        if (isMain) {
            Column.RemoveObsoleteColumns(Column, columnUsed, ChangeFlags.IgnoreFreeze);
            Row.RemoveNullOrEmpty();
            Cell.RemoveOrphans();
        }

        if (IntParse(LoadedVersion.Replace(".", string.Empty)) > IntParse(TableVersion.Replace(".", string.Empty))) { Freeze("Tabelleversions-Konflikt"); }
    }

    /// <summary>
    /// Hält den periodischen Skript-Prüftimer an (z. B. für Bit-Vergleiche im
    /// Batch-Betrieb, bei denen veraltete Zeilen nicht neu gestempelt werden dürfen).
    /// Muss über ResumeTimer wieder aufgehoben werden.
    /// </summary>
    public void PauseTimer() => Interlocked.Increment(ref _timerPaused);

    public bool PermissionCheck(IList<string>? allowed, RowItem? row, bool adminValue) {
        try {
            if (IsAdministrator() || PowerEdit) { return adminValue; }
            if (allowed is not { Count: not 0 }) { return false; }

            foreach (var thisString in allowed) {
                if (string.Equals(thisString, Everybody, StringComparison.OrdinalIgnoreCase)) { return true; }
                if (Column.SysRowCreator is { IsDisposed: false } src &&
                    string.Equals(thisString, "#ROWCREATOR", StringComparison.OrdinalIgnoreCase) &&
                    row is not null && row.CellGetString(src).Equals(UserName, StringComparison.OrdinalIgnoreCase)) { return true; }
                if (string.Equals(thisString, "#USER: " + UserName, StringComparison.OrdinalIgnoreCase)) { return true; }
                if (string.Equals(thisString, "#USER:" + UserName, StringComparison.OrdinalIgnoreCase)) { return true; }
                if (string.Equals(thisString, UserGroup, StringComparison.OrdinalIgnoreCase)) { return true; }
            }
        } catch (Exception ex) {
            Develop.DebugPrint("Fehler beim Rechte-Check", ex);
        }
        return false;
    }

    /// <summary>
    /// Baut die QuickImage-Suchpfade komplett neu auf: Liste leeren und alle
    /// geladenen Tabellen mit ihrem Symbol-Ordner registrieren.
    /// </summary>
    public static void GetSymbolFolder() {
        QuickImage.ResetSearchPaths();
        List<Table> snapshot;
        lock (AllFilesLocker) {
            snapshot = [.. LiveInstances.Values];
        }
        foreach (var tb in snapshot) {
            if (tb is { IsDisposed: false, MainChunkLoadDone: true }) {
                var p = tb.SymbolFolderWhole();
                if (!string.IsNullOrEmpty(p)) { QuickImage.RegisterSearchPath(p); }
            }
        }
    }

    /// <summary>
    /// Nummeriert die übergebenen Zeilen in der übergebenen Reihenfolge fortlaufend
    /// (1, 2, 3, ...) und schreibt die Werte in die Systemspalte für die
    /// benutzerdefinierte Sortierung (ColumnCollection.SysRowSortIndex).
    /// Dispose-Zustände werden übersprungen. Ist keine Sortierspalte aktiv, ist die
    /// Methode eine No-Op. Event-Suppression muss der Aufrufer übernehmen — bei
    /// vielen Zeilen löst jedes RowItem.CellSet synchron teure
    /// Layout-Aktualisierungen aus.
    /// </summary>
    public void RenumberRows(IEnumerable<RowItem> rowsInOrder, string reason) {
        if (IsDisposed) { return; }
        if (Column.SysRowSortIndex is not { IsDisposed: false } sortCol) { return; }

        var nr = 1;
        foreach (var thisRow in rowsInOrder) {
            if (thisRow is { IsDisposed: false }) {
                thisRow.CellSet(sortCol, nr, reason);
                nr++;
            }
        }
    }

    public virtual void ReorganizeChunks() { }

    /// <summary>
    /// Wählt die Chunk-Spalte zweistufig: Die bisherige Chunk-Spalte wird
    /// zuerst auf 'Ohne' gesetzt, wodurch die Chunks aufgelöst und aufgeräumt
    /// werden. Erst danach wird die neue Chunk-Spalte gewählt und die Zeilen
    /// neu verteilt.
    /// </summary>
    public void SetChunkColumn(ColumnItem? column) {
        if (IsDisposed || !IsTableChunk(this)) { return; }

        var changed = false;

        if (Column.ChunkValueColumn is { IsDisposed: false } old && old != column) {
            old.Value_for_Chunk = ChunkType.None;
            changed = true;
        }

        if (column is { IsDisposed: false } && column.Value_for_Chunk == ChunkType.None) {
            column.Value_for_Chunk = ChunkType.ByName;
            changed = true;
        }

        if (changed) { RepairAfterParse(); }
    }

    public virtual void RepairAfterParse() {
        if (!string.IsNullOrEmpty(IsGenericEditable(false))) { return; }

        Column.Repair();

        Row.Repair();

        SortDefinition ??= new RowSortDefinition(this, null as ColumnItem, false);

        SortDefinition?.Repair();

        foreach (var uv in _uniqueValues) { uv.Repair(); }

        // UniqueValueDefinitions ohne Spalten entfernen
        if (_uniqueValues.Any(uv => uv.KeyColumns.Count == 0)) {
            _ = _uniqueValues.Update(_uniqueValues.Where(uv => uv.KeyColumns.Count > 0).ToList());
        }

        PermissionGroupsNewRow = RepairUserGroups(PermissionGroupsNewRow).AsReadOnly();
        TableAdmin = RepairUserGroups(TableAdmin).AsReadOnly();

        // Bei gleichnamigen Skripten das mit dem weniger Inhalt verwerfen
        if (_eventScript.GroupBy(s => s.KeyName, StringComparer.OrdinalIgnoreCase).Any(g => g.Count() > 1)) {
            var deduplicated = _eventScript
                .GroupBy(s => s.KeyName, StringComparer.OrdinalIgnoreCase)
                .Select(g => g.OrderByDescending(s => s.Script.Length).First())
                .ToList();
            deduplicated.Sort();
            _ = _eventScript.Update(deduplicated);
            InvalidateHeadCaches();
        }

        // Spaltenanordnungen reparieren: verwaiste Einträge entfernen,
        // Ansicht 0 erhält alle Spalten, mindestens zwei Ansichten sicherstellen.
        RepairArrangements();

        // Symbol-Pfade für QuickImage neu registrieren; der Guard oben stellt sicher,
        // dass erst nach dem kompletten Laden registriert wird.
        GetSymbolFolder();
    }

    /// <summary>
    /// Liefert reparierte Arbeitskopien aller Spaltenanordnungen: mindestens
    /// zwei Ansichten, verwaiste Einträge entfernt, Ansicht 0 ausschließlich
    /// echte Spalten. Die Tabelle selbst ändert sich erst durch Zuweisung an
    /// ColumnArrangements.
    /// </summary>
    public List<ColumnViewCollection> RepairedArrangements() {
        var tcvc = ColumnViewCollection.ParseAll(this);

        for (var z = 0; z < tcvc.Count; z++) {
            tcvc[z].Repair(z);
        }

        return tcvc;
    }

    /// <summary>
    /// Nimmt die Auslösung von Events wieder auf.
    /// Wenn der Zähler auf 0 zurückgeht, werden InvalidateView und ViewChanged einmalig ausgelöst,
    /// um die UI auf den neuesten Stand zu bringen.
    /// </summary>
    public void ResumeEvents() {
        if (IsDisposed) { return; }
        if (_eventsSuppressCount > 0) { _eventsSuppressCount--; }

        // Kinder manuell mit aufheben: Spalten, Zeilen, Skripte, Uniques,
        // Kopf-Variablen, Sortier-Definition und Ansichten.
        Column.ResumeEvents();
        Row.ResumeEvents();
        EventScript.ResumeEvents();
        UniqueValues.ResumeEvents();
        _variables.ResumeEvents();
        _sortDefinition?.ResumeEvents();
        _columnArrangements.ResumeEvents();

        if (_eventsSuppressCount > 0) { return; }

        // _eventsSuppressCount ist jetzt 0 — On-Methoden feuern wieder.
        // Reihenfolge: Loaded first (signalisiert Daten-Reload, FilterCollection
        // und TableView bauen ihre Row-Sets neu auf), dann ViewChanged für
        // Arrangement/ViewItems, dann InvalidateView für reinen Repaint.
        OnLoaded(false, false);
        OnViewChanged();
        OnInvalidateView();
    }

    public void ResumeTimer() => Interlocked.Decrement(ref _timerPaused);

    /// <summary>
    /// Liefert die nicht-disposed Zeilen dieser Tabelle in der Reihenfolge,
    /// in der sie gespeichert werden sollen. Ist eine SortDefinition
    /// vorhanden, wird diese angewendet. Andernfalls wird aufsteigend nach
    /// RowItem.KeyName sortiert (OrdinalIgnoreCase).
    /// </summary>
    /// <returns>Eine neue, sortierte Liste aller nicht-disposed Zeilen.</returns>
    public List<RowItem> RowsInSaveOrder() {
        if (IsDisposed) { return []; }

        var rows = Row.Where(r => !r.IsDisposed).ToList();

        return SortDefinition is { } sd
            ? sd.SortedRows(rows)
            : [.. rows.OrderBy(r => r.KeyName, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>
    /// Unterbricht die Auslösung aller Events (außer Disposed), auch bei den
    /// Fragment-Kindern: Spalten, Zeilen, Skripte, Uniques, Kopf-Variablen,
    /// Sortier-Definition und Ansichten.
    /// Mehrfache Aufrufe sind möglich und müssen durch entsprechend viele ResumeEvents-Aufrufe aufgehoben werden.
    /// </summary>
    public void SuppressEvents() {
        if (IsDisposed) { return; }
        _eventsSuppressCount++;

        Column.SuppressEvents();
        Row.SuppressEvents();
        EventScript.SuppressEvents();
        UniqueValues.SuppressEvents();
        _variables.SuppressEvents();
        _sortDefinition?.SuppressEvents();
        _columnArrangements.SuppressEvents();
    }

    /// <summary>
    /// Der komplette Symbol-Ordner-Pfad mit abschließenden \
    /// </summary>
    /// <returns></returns>
    public string SymbolFolderWhole() {
        if (_symbolFolderTemp is not null) { return _symbolFolderTemp; }

        if (!string.IsNullOrEmpty(_symbolFolder)) {
            var t = _symbolFolder.NormalizePath();
            if (t.IsValidFilePath()) {
                _symbolFolderTemp = t;
                return t;
            }
        }

        if (this is TableFileNew tbf && !string.IsNullOrEmpty(tbf.Filename) && !string.IsNullOrEmpty(_symbolFolder)) {
            var t = (tbf.Filename.FilePath() + _symbolFolder + "\\").NormalizePath();
            if (t.IsValidFilePath()) {
                _symbolFolderTemp = t;
                return t;
            }
        }

        _symbolFolderTemp = string.Empty;
        return string.Empty;
    }

    public override string ToString() => IsDisposed ? string.Empty : base.ToString() + " " + KeyName;

    public virtual void TouchChunk(string chunkValue) { }

    public void UpdateScript(TableScriptDescription script, ScriptEndedFeedback scf, List<string> debugOutput, Stopwatch tim, RowItem? row, bool extended, bool produktivphase, bool ignoreError, int invalidierteZeilen) {
        var failed = script.FailedReason;
        List<ScriptVariable>? savedVariables = [.. script.SavedVariables];
        var runTimeCount = script.StoppedTimeCount;
        // Bereits auf 500 ms gerundet (siehe AverageRunTime-Setter in TableScriptDescription).
        var avgRunTime = script.AverageRunTime;
        // Bereits auf eine Nachkommastelle gerundet (siehe AverageInvalidatedRows-Setter in TableScriptDescription).
        var avgRows = script.AverageInvalidatedRows;

        if (!string.IsNullOrEmpty(scf.FailedReason)) {
            // Skript fehlgeschlagen: Es darf keine neue Laufzeit geschrieben werden,
            // da die gemessene Zeit bei einem Abbruch verfälscht ist.
            if (scf.NeedsScriptFix && !ignoreError && produktivphase) {
                if (string.IsNullOrEmpty(failed)) {
                    failed = scf.ProtocolText + DebugPrintSuffix(debugOutput);
                    savedVariables = scf.Variables?.ToList();
                }
            }
        } else {
            var newStoppedTime = tim.ElapsedMilliseconds + 500; // +500 wegen Variablen zurückschreiben und so Zeugs

            if (extended || scf.Variables?.GetByKey(KeyExtendend) is null) {
                if (runTimeCount < int.MaxValue - 100) {
                    var deviation = Math.Abs(newStoppedTime - avgRunTime) / (double)avgRunTime;

                    var newt = avgRunTime;
                    if ((runTimeCount < 100 && deviation > 0.1f) || deviation > 0.3f) {
                        newt = TableScriptDescription.RoundRunTime(((avgRunTime * runTimeCount) + newStoppedTime) / (runTimeCount + 1));
                    }

                    // runTimeCount wird weitergezählt (für MayAffectUser/Anzeige), aber persistiert
                    // wird nur, wenn sich der gerundete Durchschnitt tatsächlich geändert hat.
                    // Der Zeilen-Durchschnitt führt denselben Lauf-Zähler weiter und wird
                    // deshalb nur gemeinsam mit der Laufzeit fortgeschrieben.
                    if (newt != avgRunTime || runTimeCount < 25) {
                        var newRows = Math.Round(((avgRows * runTimeCount) + invalidierteZeilen) / (runTimeCount + 1), 2);
                        avgRows = newRows;
                        runTimeCount++;
                        avgRunTime = newt;
                    }
                }
            }
        }

        if (row is not null && !string.IsNullOrEmpty(scf.FailedReason)) {
            RowCollection.FailedRows[row] = new(scf.FailedReason, DateTime.UtcNow);
            Develop.Message(ErrorType.Info, this, ImageCode.Tabelle, $"Skript-Fehler: {scf.FailedReason}");

            // Sperr-Feature deaktiviert: Das Skript wird nicht mehr nach zu vielen
            // Fehlerzeilen als fehlerhaft markiert.
            //if (!ignoreError && produktivphase && string.IsNullOrEmpty(failed)) {
            //    var failedCount = RowCollection.FailedRows.Keys.Count(thisRow => thisRow.Table == this);
            //    if (failedCount > 19) {
            //        failed = $"Zu viele Zeilen mit Skript-Fehlern ({failedCount})." + DebugPrintSuffix(debugOutput);
            //        savedVariables = scf.Variables?.ToList();
            //    }
            //}
        }

        var failedChanged = failed != script.FailedReason;
        // Auch ein reiner Zählerstand muss persistiert werden, sonst friert der Zähler
        // ein, sobald der gerundete Durchschnitt (500-ms-Blöcke) stabil bleibt.
        var statsChanged = avgRunTime != script.AverageRunTime || runTimeCount != script.StoppedTimeCount;

        if (failedChanged || statsChanged) {
            // Variablen dürfen nur in Kombination mit einem geänderten FailedReason gespeichert werden
            UpdateScript(script,
                failedReason: failed,
                savedVariables: savedVariables,
                stoppedtimecount: runTimeCount,
                averageruntime: avgRunTime,
                averageinvalidatedrows: avgRows);
        }
    }

    /// <summary>
    /// Schreibt Skript-Variablen in Zeile und Kopf zurück.
    /// Liefert eine Fehlermeldung, wenn eine Zelle gegenüber startValues fremderseits geändert wurde (WriteBack abgebrochen).
    /// </summary>
    public string WriteBackVariables(RowItem? row, VariableCollection vars, bool virtualcolumns, bool tableHeadVariables, string comment, bool doWriteBack, Dictionary<ColumnItem, string> startValues) {
        if (doWriteBack) {
            if (row is { IsDisposed: false }) {
                foreach (var thisCol in Column) {
                    if (row.VariableToCell(thisCol, vars, comment, startValues)) { return "Zeile wurde während des Skriptes verändert."; }
                }
            }
            if (tableHeadVariables) {
                Variables = VariableCollection.Combine(Variables, vars, "TB_");
            }
        }

        if (virtualcolumns) {
            if (row is { IsDisposed: false } ro) {
                foreach (var thisCol in Column) {
                    if (!thisCol.SaveContent) {
                        if (ro.VariableToCell(thisCol, vars, comment, startValues)) { return "Zeile wurde während des Skriptes verändert."; }
                    }
                }
            }
        }

        return string.Empty;
    }

    internal void DevelopWarnung(string t) {
        try {
            t += "\r\nColumn-Count: " + Column.Count;
            t += "\r\nRow-Count: " + Row.Count;
            t += "\r\nTable: " + KeyName;
        } catch { /* DevelopWarnung: Fehler beim Abrufen der Debug-Informationen wird ignoriert */ }
        Develop.DebugPrint(t);
    }

    /// <summary>
    /// Setzt die abgeleiteten Kopf-Caches (Skript-Merker, Variablen-Serialisierung)
    /// zurück und meldet neue Sortier-Parameter. Wird nach dem granularen
    /// Einspielen von Fragment-Zeilen benötigt, da diese die Blobs umgehen,
    /// die die Caches normalerweise invalidieren.
    /// </summary>
    internal void InvalidateHeadCaches() {
        _hasPrepareFormulaScript = null;
        _hasValueChangedScript = null;
        _mayAffectUser = null;
        _changesRowColor = null;
        _variableTmp = _variables.ToString(true);
        OnSortParameterChanged();
    }

    internal virtual void OnCellValueChanged(ColumnItem column, RowItem rowItem, string previewsValue, string currentValue) {
        if (column.Relationship_to_First) { rowItem.RepairRelationText(column, previewsValue); }

        if (column.Am_A_Key_For.Count > 0) {
            // Snapshot: Verkettete Zelländerungen können Am_A_Key_For neu aufbauen (CheckIfIAmAKeyColumn).
            foreach (var linkedColumnName in column.Am_A_Key_For.ToArray()) {
                if (Column[linkedColumnName] is { IsDisposed: false } thisColumn) {
                    rowItem.LinkedCellData(thisColumn, true, true, false);
                }
            }
        }

        if (Column.First is { IsDisposed: false } c && c == column) {
            foreach (var thisColumn in Column) {
                if (thisColumn.Relationship_to_First) {
                    rowItem.RelationTextNameChanged(thisColumn, KeyName, previewsValue, currentValue);
                }
            }
        }

        column.UcaseNamesSortedByLength = null;
        if (!IsEventsSuppressed) {
            // Reparatur passiert verzögert beim Anzeigen der Zeile in einer TableView (RepairLinkedCellIfDue).
            rowItem.LastLinkedCellCheck = DateTime.UtcNow.Subtract(new TimeSpan(0, 0, 5));
            CellValueChanged?.Invoke(this, new CellEventArgs(column, rowItem));
        }
    }

    protected virtual void Checker_Tick(object? state) {
        if (Ending) { return; }
        if (_timerPaused > 0) { return; }

        // Grundlegende Überprüfungen
        if (!string.IsNullOrEmpty(IsGenericEditable(false))) { return; }

        // Script-Überprüfung
        var e = new CanDoScriptEventArgs(ScriptEventTypes.value_changed, false);
        OnCanDoScript(e);
        if (!e.Cancel) { RowCollection.ExecuteValueChangedEvent(); }
    }

    protected internal void CreateWatcher() {
        _checker?.Dispose();
        _checker = null;

        if (string.IsNullOrEmpty(IsGenericEditable(true))) {
            _checker = new Timer(Checker_Tick);
            _checker.Change(2000, 2000);
        }
    }

    protected virtual void Dispose(bool disposing) {
        if (Interlocked.CompareExchange(ref _isDisposedFlag, 1, 0) != 0) { return; }

        if (disposing) {
            LiveInstances.TryRemove(new KeyValuePair<string, Table>(KeyName, this));

            try {
                OnDisposed();
                UnregisterEvents();

                // Timer zuerst disposen
                _checker?.Dispose();
                _checker = null;

                // Dann Collections disposen
                Column.Dispose();
                Row.Dispose();
                Cell.Dispose();

                // Listen leeren
                _ = _eventScript.Update([]);
                _ = _uniqueValues.Update([]);
                _tableAdmin.Clear();
                _cliRights.Clear();
                _permissionGroupsNewRow.Clear();
                _tags.Clear();
                _dictionaryWords.Clear();
            } catch (Exception ex) {
                Develop.DebugError("Fehler beim Dispose: " + ex.Message);
            }
        }
    }

    protected internal void OnLoaded(bool isFirst, bool affectingHead) {
        if (IsDisposed) { return; }
        if (IsEventsSuppressed) { return; }
        Loaded?.Invoke(this, new FirstEventArgs(isFirst, affectingHead));
        // Schreibzugriff kann sich durch den Ladevorgang geändert haben
        // (z.B. MainChunkLoadDone, LoadedVersion oder Chunk-Locks), deshalb erneut prüfen.
        OnWriteAccessChanged();
    }

    protected internal void OnLoading() {
        if (IsDisposed) { return; }
        if (IsEventsSuppressed) { return; }
        Loading?.Invoke(this, System.EventArgs.Empty);
    }

    protected void OnWriteAccessChanged() {
        if (IsDisposed) { return; }
        if (IsEventsSuppressed) { return; }
        var reason = IsValueEditable(TableDataType.Command_AddColumnByName, string.Empty);
        WriteAccessChanged?.Invoke(this, new WriteAccessChangedEventArgs(string.IsNullOrEmpty(reason), reason));
    }

    /// <summary>
    /// Markiert den Bereich, in dem Daten neu eingespielt werden. In diesem Fenster
    /// löst RepairAfterParse keine endgültigen Entfernungen in den Ansichten aus.
    /// </summary>
    protected internal void PauseDataReload() => Interlocked.Increment(ref _dataReloadPaused);

    /// <summary>
    /// Tiefenprüfung der Editierbarkeit auf Dateiebene (z.B. Chunk vom Laufwerk
    /// laden und Edit-Lock prüfen). Wird ausschließlich bei akuter Bearbeitungsabsicht
    /// — in ChangeData — aufgerufen, nicht bei reinen UI-Abfragen über
    /// IsValueEditable. Letztere bleibt schnell, da sie nur In-Memory-Status prüft.
    /// </summary>
    protected virtual string PrepareForEdit(TableDataType type, string? chunkValue) => string.Empty;

    /// <summary>
    /// Repariert alle Spaltenanordnungen und schreibt das Ergebnis zurück.
    /// </summary>
    protected void RepairArrangements() {
        if (!string.IsNullOrEmpty(IsGenericEditable(false))) { return; }

        ColumnArrangements = RepairedArrangements().AsReadOnly();
    }

    protected internal void ResumeDataReload() => Interlocked.Decrement(ref _dataReloadPaused);

    /// <summary>
    /// Diese Routine setzt Werte auf den richtigen Speicherplatz und führt Commands aus.
    /// Es wird WriteValueToDiscOrServer aufgerufen - echtzeitbasierte Systeme können dort den Wert speichern
    /// </summary>
    /// <param name="type"></param>
    /// <param name="value"></param>
    /// <param name="column"></param>
    /// <param name="row"></param>
    /// <param name="datetimeutc"></param>
    /// <param name="changeFlags"></param>
    /// <param name="user"></param>
    /// <param name="comment">Änderungs-Grund für die Systemspalten-Pflege (Änder-Kommentar, Erstell-Kommentar).</param>
    /// <returns>Leer, wenn da Wert setzen erfolgreich war. Andernfalls der Fehlertext.</returns>
    // internal protected: TableFileNew/SaveableFile spielen geladene
    // Fragment-Änderungen direkt ins eigene Objekt (gleiche Assembly).
    internal protected virtual string SetValueInternal(TableDataType type, ColumnItem? column, RowItem? row, string value, string user, DateTime datetimeutc, string comment, ChangeFlags changeFlags) {
        if (IsDisposed) { return "Tabelle verworfen!"; }

        if (!changeFlags.HasFlag(ChangeFlags.IgnoreFreeze)) {
            var f = IsGenericEditable(false);
            if (!string.IsNullOrEmpty(f)) { return $"Tabelle eingefroren: {f}"; }
        }

        if (type.IsObsolete()) { return string.Empty; }

        LastChange = DateTime.UtcNow;

        if (type.IsCellValue()) {
            if (column?.Table is not { IsDisposed: false } tb) { return string.Empty; }
            if (row is null) { return string.Empty; }
            if (!column.SaveContent) { return string.Empty; }

            var previousValue = row.CellGetStringCore(column);

            if (row.CellSetInMemory(column, value, comment) is { Length: > 0 } f) { return f; }

            row.DoSystemColumns(column, user, datetimeutc, comment, changeFlags);

            if (changeFlags.HasFlag(ChangeFlags.RaiseEvents)) {
                tb.OnCellValueChanged(column, row, previousValue, value);
            }
            return string.Empty;
        }

        if (type.IsColumnTag()) {
            if (column is not { IsDisposed: false } || Column.IsDisposed) {
                Develop.Message(ErrorType.Info, this, ImageCode.Tabelle, $"Wert nicht gesetzt, Spalte nicht vorhanden");
                return string.Empty;
            }

            return column.SetValueInternal(type, value);
        }

        if (type.IsCommand()) {
            switch (type) {
                case TableDataType.Command_RemoveColumn:
                    if (Column[value] is not { } c) { return string.Empty; }
                    return Column.ExecuteCommand(type, c.KeyName, changeFlags);

                case TableDataType.Command_AddColumnByName:
                    return Column.ExecuteCommand(type, value, changeFlags);

                case TableDataType.Command_RemoveRow:
                    if (Row.GetByKey(value) is not { } r) { return string.Empty; }
                    return Row.ExecuteCommand(type, r.KeyName, changeFlags, user, datetimeutc, comment).FailedReason;

                case TableDataType.Command_AddRow:
                    return Row.ExecuteCommand(type, value, changeFlags, user, datetimeutc, comment).FailedReason;

                case TableDataType.Command_NewStart:
                    return string.Empty;

                default:
                    if (LoadedVersion == TableVersion) {
                        Freeze("Ladefehler der Tabelle (Datentyp " + (int)type + ")");
                        if (!IsFreezed) {
                            Develop.DebugError("Laden von Datentyp \'" + type + "\' nicht definiert.<br>Wert: " + value + "<br>Tabelle: " + KeyName);
                        }
                    }
                    return "Befehl unbekannt.";
            }
        }

        switch (type) {
            case TableDataType.Version:
                LoadedVersion = value.Trim();
                break;

            case TableDataType.Werbung:
                break;

            case TableDataType.ContentCreator:
                _creator = value;
                break;

            case TableDataType.ContentCreateDateUTC:
                _createDate = value;
                break;

            case TableDataType.TemporaryTableMasterId:
                _temporaryTableMasterId = value;
                break;

            case TableDataType.TemporaryTableMasterApp:
                _temporaryTableMasterApp = value;
                break;

            case TableDataType.TemporaryTableMasterMachine:
                _temporaryTableMasterMachine = value;
                break;

            case TableDataType.TemporaryTableMasterUser:
                _temporaryTableMasterUser = value;
                break;

            case TableDataType.TemporaryTableMasterTimeUTC:
                _temporaryTableMasterTimeUtc = value;
                break;

            case TableDataType.TableAdminGroups:
                _tableAdmin.SplitAndCutByCr_QuickSortAndRemoveDouble(string.Join('\r', WithoutCliAdmin(value.SplitAndCutByCr())));
                break;

            case TableDataType.CliRights:
                _cliRights.Clear();
                _cliRights.AddRange(ClassesStatic.CliRights.Repair(value.SplitAndCutByCr()));
                break;

            case TableDataType.SortDefinition:
                ReplaceSortDefinition(new RowSortDefinition(this, value));
                break;

            case TableDataType.UniqueValues: {
                    var parsed = value.ToUpperInvariant()
                        .SplitAndCutByCr()
                        .SortedDistinctList()
                        .Select(t => new UniqueValueDefinition(this, t))
                        .ToList();

                    // Bestehende Instanzen behalten ihre Identität (Referenzen in UI und Skripten)
                    _ = _uniqueValues.Update(parsed);
                    break;
                }

            case TableDataType.Caption:
                _caption = value;
                break;

            case TableDataType.AssetFolder:
                _assetFolder = value;
                break;

            case TableDataType.SymbolFolder:
                _symbolFolder = value;
                _symbolFolderTemp = null;
                break;

            case TableDataType.StandardFormulaFile:
                _standardFormulaFile = value;
                break;

            case TableDataType.RowQuickInfo:
                _rowQuickInfo = value;
                break;

            case TableDataType.Tags:
                _tags.Clear();
                _tags.AddRange(value.SplitAndCutByCr());

                break;

            case TableDataType.DictionaryWords:
                _dictionaryWords.Clear();
                _dictionaryWords.AddRange(value.SplitAndCutByCr());
                break;

            case TableDataType.EventScript: {
                    var parsed = value.SplitAndCutByCr().Select(t => new TableScriptDescription(this, t)).ToList();

                    // IsOnlyStatisticsUpdate muss gegen den ALTEN Stand von _eventScript
                    // gebildet werden, deshalb vor der Aktualisierung auswerten.
                    var isOnlyStatisticsUpdate = IsOnlyStatisticsUpdate(_eventScript.ToList(), parsed);

                    // Bestehende Instanzen behalten ihre Identität (Referenzen in UI und Skripten)
                    _ = _eventScript.Update(parsed);

                    InvalidateHeadCaches();

                    // OnScriptChanged() ERST nach der Aktualisierung von _eventScript feuern:
                    // Subscriber (z. B. TableViewForm.UpdateScripts) lesen tb.EventScript und
                    // werten CheckScriptError/ErrorReason aus. Mit dem alten Stand wuerde die
                    // Aufgabenbox nicht den korrigierten Fehlerstatus anzeigen.
                    if (!isOnlyStatisticsUpdate) {
                        Row.InvalidateAllCheckData();
                        OnScriptChanged();
                    }
                    break;
                }

            case TableDataType.TableVariables:
                _variables.Clear();
                // SortByKeyName liefert eine neue Liste - direkt als sortierte
                // Quelle fuer AddRange verwenden. Ohne diese Sortierung waere
                // _variableTmp (CheckOrder+KeyName) nie identisch mit der
                // Serialisierung im Setter (KeyName), und jede Zuweisung wuerde
                // ueberfluessig ein ChangeData/Fragment schreiben.
                _variables.AddRange(VariableCollection.ParseVariable(value, true).SortByKeyName());
                _variableTmp = _variables.ToString(true);
                break;

            case TableDataType.ColumnArrangement:
                var cas = value.SplitAndCutByCr();

                // Bestehende Instanzen behalten ihre Identität (Referenzen in UI und Skripten)
                _ = _columnArrangements.Update(cas.Select(t => new ColumnViewCollection(this, t)).ToList());
                break;

            case TableDataType.PermissionGroupsNewRow:
                _permissionGroupsNewRow.SplitAndCutByCr_QuickSortAndRemoveDouble(value);
                break;

            case TableDataType.GlobalShowPass:
                _globalShowPass = value;
                break;

            case TableDataType.EventScriptVersion:
                _eventScriptVersion = DateTimeParse(value);
                InvalidateHeadCaches();
                break;

            case TableDataType.CheckPoint:
                break;

            case TableDataType.Undo:
                // Undo-Journal-Sätze des Classic-Formats: Beim Parsen von Classic-Inhalten
                // (Legacy-Konvertierung) bewusst nicht übernehmen — die Classic-Lader
                // fassen sie in ihrer eigenen Historie, bevor die Basis erreicht wird.
                break;

            case TableDataType.EOF:
                return string.Empty;

            default:
                // Variable type
                if (LoadedVersion == TableVersion) {
                    Freeze("Ladefehler der Tabelle (Datentyp " + (int)type + ")");
                    if (!IsFreezed) {
                        Develop.DebugError("Laden von Datentyp \'" + type + "\' nicht definiert.<br>Wert: " + value + "<br>Tabelle: " + KeyName);
                    }
                }

                return "Datentyp unbekannt.";
        }
        return string.Empty;
    }

    /// <summary>
    /// Ersetzt die Sortier-Definition und verdrahtet das Bubbling neu; null löst die Verdrahtung.
    /// </summary>
    private void ReplaceSortDefinition(RowSortDefinition? newDefinition) {
        this.Unregister(_sortDefinition);
        _sortDefinition = newDefinition;
        this.Register(newDefinition);
    }


    /// <summary>
    /// Schreibt einen Wert auf die Festplatte oder den Server.
    /// previousValue enthält den Stand vor der Änderung (leer, wenn nicht
    /// bekannt) - für granulare JSON-Fragmente (Diff) erforderlich.
    /// </summary>
    protected virtual string WriteValueToDiscOrServer(TableDataType type, string previousValue, string value, string column, RowItem? row, string user, DateTime datetimeutc, string comment) {
        if (type.IsObsolete()) { return "Obsoleter Typ darf hier nicht ankommen"; }
        return IsGenericEditable(false);
    }

    private static Table CreateInstance(string key) {
        // Suchpfade sammeln: explizit vom Aufrufer (thread-static) plus
        // die Pfade bereits geladener Tabellen.
        var folder = new List<string>(AdditionalSearchPathsOnThisThread);

        foreach (var thisTb in LiveInstances.Values) {
            if (thisTb is TableFile { IsDisposed: false } tbf && tbf.Filename.IsValidFilepathAndName()) {
                folder.AddIfNotExists(tbf.Filename.FilePath());
            }

            if (thisTb is TableFileNew { IsDisposed: false } tbfn && tbfn.Filename.IsValidFilepathAndName()) {
                folder.AddIfNotExists(tbfn.Filename.FilePath());
            }

        }

        foreach (var thisfolder in folder) {
            var f = thisfolder + key;

            // Neues Fragment-Format vor den klassischen Formaten prüfen:
            // TableFileNew ist keine TableFile-Ableitung; die Kopf-Datei muss
            // ein gültiger Fragment-Baum sein. Bestände ohne gültigen Layout-Kopf
            // (leere Head-Dummies und Komplettstände vor dem Kopf-Datei-Muster)
            // werden bewusst nicht mehr geraten.
            var fsFragment = f + "." + TableFileNew.SuffixMainFile;

            if (FileExists(fsFragment)) {
                if (!SaveableFile.HasValidHead(fsFragment)) {
                    throw new InvalidDataException("Die Kopf-Datei '" + fsFragment + "' trägt keinen gültigen Layout-Kopf (alter Bestand oder beschädigt) und kann nicht geladen werden.");
                }

                var tfn = new TableFileNew(key, new SaveableFile(fsFragment));
                LoadingOnThisThread.Push(tfn);
                try {
                    tfn.LoadFromFile(fsFragment, string.Empty);
                } finally {
                    LoadingOnThisThread.Pop();
                }
                return tfn;
            }

            foreach (var (suffix, type) in TableFile.LoadableFileTypes.Value) {
                var fs = f + suffix;

                if (!FileExists(fs)) { continue; }

                if (!TableFile.IsFileAllowedToLoad(fs)) {
                    // Datei wird bereits von einer anderen Instanz geladen:
                    // Rekursion auf Get, um die bestehende Instanz zurückzugeben.
                    var existingTb = Get(fs);
                    if (existingTb is not null) { return existingTb; }
                    continue;
                }

                if (Activator.CreateInstance(type, key) is not TableFile tb) {
                    throw new InvalidOperationException($"Konnte keine Instanz erzeugen für {type.Name} mit Key '{key}'.");
                }

                LoadingOnThisThread.Push(tb);
                try {
                    tb.LoadFromFile(fs, string.Empty);
                } finally {
                    LoadingOnThisThread.Pop();
                }

                return tb;
            }
        }

        throw new FileNotFoundException($"Tabelle '{key}' konnte in keinem Suchpfad gefunden werden.");
    }

    /// <summary>
    /// Die gesammelten DebugPrint-Ausgaben des Laufs als Anhang für die Fehlermeldung (oder leer).
    /// </summary>
    private static string DebugPrintSuffix(List<string> debugOutput) => debugOutput is { Count: > 0 } l ? "\r\n\r\nDebugPrint-Ausgaben:\r\n" + string.Join("\r\n", l) : string.Empty;

    private static bool HasActiveThreadsExcept(string excludeThreadId) {
        try {
            return ExecutingScriptThreadsAnyTable.Exists(thread => thread != excludeThreadId);
        } catch (Exception ex) {
            // Kein Wiederholen per Rekursion: Ein bleibender Fehler würde den Stack aufbrauchen.
            Develop.DebugPrint(ErrorType.Warning, "HasActiveThreadsExcept fehlgeschlagen", ex);
            return false;
        }
    }

    /// <summary>
    /// Ermittelt, ob sich zwei Skript-Collections ausschließlich in den reinen
    /// Laufzeit-Statistiken (AverageRunTime, StoppedTimeCount) unterscheiden.
    /// true = nur Statistik geändert, kein Eingriff in die Zeilen-Prüfung nötig.
    /// </summary>
    private static bool IsOnlyStatisticsUpdate(List<TableScriptDescription> oldScripts, List<TableScriptDescription> newScripts) {
        if (oldScripts.Count != newScripts.Count) { return false; }

        foreach (var ns in newScripts) {
            var match = oldScripts.FirstOrDefault(os => os.KeyName == ns.KeyName);
            if (match is null || !match.ContentEquals(ns)) { return false; }
        }
        return true;
    }

    private static int NummerCode1(byte[] b, int pointer) => b[pointer];

    private static int NummerCode2(byte[] b, int pointer) => b[pointer] * 255 + b[pointer + 1];

    private static int NummerCode3(byte[] b, int pointer) => b[pointer] * 65025 + b[pointer + 1] * 255 + b[pointer + 2];

    private static long NummerCode7(byte[] b, int pointer) {
        long nu = 0;
        for (var n = 0; n < 7; n++) {
            nu += b[pointer + n] * (long)Math.Pow(255, 6 - n);
        }
        return nu;
    }

    private void Column_ColumnChanged(object? sender, ColumnEventArgs e) {
        if (IsDisposed) { return; }
        RepairAfterParse();
    }

    private string ExternalAbortScriptReason(ScriptEventTypes scriptType, bool extended) {
        var e = new CanDoScriptEventArgs(scriptType, extended);
        OnCanDoScript(e);
        return e.CancelReason;
    }

    private bool NewMasterPossible() {
        if (!IsAdministrator()) { return false; }

        if (!string.IsNullOrEmpty(IsGenericEditable(false))) { return false; }

        // Master wurde bewusst freigegeben (UnMasterMe) — ein neuer Master darf sofort übernehmen.
        if (TemporaryTableMasterUser.Contains("Unset")) { return true; }

        if (DateTimeTryParse(TemporaryTableMasterTimeUtc, out var dt)) {
            if (DateTime.UtcNow.Subtract(dt).TotalMinutes < TableFile.MasterBlockedMax) { return false; }
            if (DateTime.UtcNow.Subtract(dt).TotalDays > 1) { return true; }
        }

        if (RowCollection.WaitDelay > 90) { return true; }

        if (MasterNeeded) { return true; }

        try {
            var masters = 0;
            List<Table> snapshot;
            lock (AllFilesLocker) {
                snapshot = [.. LiveInstances.Values];
            }

            foreach (var thisTb in snapshot) {
                if (thisTb is { IsDisposed: false, MultiUserPossible: true } tbf &&
                    tbf.AmITemporaryMaster(TableFile.MasterBlockedMin, TableFile.MasterCount, false)) {
                    masters++;
                    if (masters >= TableFile.MaxMasterCount) { return false; }
                }
            }
        } catch {
            return false;
        }

        return true;
    }

    private void InitDummyTable() {
        DropMessages = false;

        PauseTimer();

        OnLoading();

        BeSureToBeUpToDate(true);

        MainChunkLoadDone = true;

        RepairAfterParse();

        OnLoaded(true, true);

        CreateWatcher();

        ResumeTimer();
    }

    private void OnDisposed() => Disposed?.Invoke(this, System.EventArgs.Empty);

    private void OnSortParameterChanged() {
        if (IsDisposed) { return; }
        if (IsEventsSuppressed) { return; }
        SortParameterChanged?.Invoke(this, System.EventArgs.Empty);
    }

    private void UnregisterEvents() {
        try {
            // Column Events
            if (Column is not null) {
                Column.ColumnDisposed -= Column_ColumnChanged;
                Column.ColumnRemoving -= Column_ColumnChanged;
            }

            // Eigene Events auf null setzen
            CanDoScript = null;
            Disposed = null;
            InvalidateView = null;
            Loaded = null;
            Loading = null;
            ScriptChanged = null;
            SortParameterChanged = null;
            ViewChanged = null;
            CellValueChanged = null;
        } catch (Exception ex) {
            Develop.DebugPrint("Fehler beim Abmelden der Events", ex);
        }
    }

    private void UpdateColumnArrangementsAfterRename(ColumnItem column, string previousArrangements) {
        if (_columnArrangements.Count == 0) { return; }

        foreach (var arrangement in _columnArrangements) {
            if (arrangement[column] is not null) {
                var updatedArrangements = _columnArrangements.ToString(false);
                WriteValueToDiscOrServer(TableDataType.ColumnArrangement, previousArrangements, updatedArrangements, string.Empty, null, UserName, DateTime.UtcNow, "Automatische Aktualisierung nach Spaltenumbenennung");
                return;
            }
        }
    }

    #endregion

    #region IFragmentStoreable

    /// <summary>
    /// Empfänger- und Pfad-Typen der Table im binären Fragment-Format.
    /// Eigenständiger Zahlraum (1 bis < 230); Überschneidungen mit den
    /// Klassenzahlräumen der Kinder sind bewusst und unschädlich, denn die Stufen
    /// werden strukturgenau geroutet: Jeder Segmenteintritt trägt einen leeren
    /// Key, der Block des Kindes folgt eine Ebene tiefer und beginnt dort mit
    /// dessen eigenem Zahlraum.
    /// </summary>
    protected enum TableFragmentType : byte {

        /// <summary>
        /// Segmenteintritt in die Spalten; die Folge-Sätze liest die Sammlung.
        /// </summary>
        Columns = 1,

        /// <summary>
        /// Segmenteintritt in die Unique-Wert-Definitionen.
        /// </summary>
        UniqueDefinitions = 3,

        /// <summary>
        /// Segmenteintritt in die Tabellen-Skripte.
        /// </summary>
        Scripts = 4,

        /// <summary>
        /// Segmenteintritt in die Kopf-Variablen.
        /// </summary>
        VariableCollection = 5,

        /// <summary>
        /// Segmenteintritt in die Spaltenanordnungen.
        /// </summary>
        ColumnArrangements = 6,

        /// <summary>
        /// Segmenteintritt in die Sortier-Definition; deren Sätze folgen eine
        /// Ebene tiefer.
        /// </summary>
        SortDefinition = 7,

        /// <summary>
        /// Segmenteintritt in die Zeilen.
        /// </summary>
        Rows = 8,

        TableVersion = 9,

        TemporaryTableMasterTimeUTC = 10,

        TemporaryTableMasterUser = 11,

        TemporaryTableMasterMachine = 12,

        TemporaryTableMasterApp = 13,

        TemporaryTableMasterId = 14,

        GlobalShowPass = 15,

        ContentCreator = 16,

        ContentCreateDateUTC = 17,

        Caption = 18,

        Tags = 19,

        DictionaryWords = 20,

        PermissionGroupsNewRow = 21,

        TableAdminGroups = 22,

        CliRights = 23,

        AssetFolder = 24,

        SymbolFolder = 25,

        RowQuickInfo = 26,

        StandardFormulaFile = 27,

        EventScriptVersion = 28
    }

    /// <summary>
    /// Zähler der aktiven SuppressEvents-Aufrufe; Werte größer 0 unterdrücken FragmentChanged
    /// und die übrigen On-Methoden.
    /// </summary>
    private int _eventsSuppressCount;

    /// <summary>
    /// Löst das Fragment-Änderungs-Event aus; Kopf-Property-Setter rufen sie nach
    /// erfolgreichem ChangeData auf, die Datei-Verwaltung schreibt die Änderung
    /// in ihr Journal. Der Typ-Selektor trägt einen TableFragmentType-Wert —
    /// das Journal-Replay dispatched über dieses Enum, nicht über TableDataType.
    /// </summary>
    public virtual void OnFragmentChanged(FragmentChangedEventArgs e) {
        if (IsDisposed || IsEventsSuppressed) { return; }

        FragmentChanged?.Invoke(this, e);
    }

    /// <summary>
    /// Reicht eine Kind-Änderung eine Ebene höher und stellt jedem Blatt den eigenen
    /// Navigationssatz (Segmenteintritt, leerer Key) voran; die tieferen Stufen
    /// ergänzen ihre Sätze ihrerseits in deren ChildFragmentChanged (Item-Nav mit Schlüssel).
    /// </summary>
    public virtual void ChildFragmentChanged(object? sender, FragmentChangedEventArgs e) {
        if (IsDisposed || IsEventsSuppressed) { return; }

        Enum? navigationType = null;

        switch (sender) {
            case ColumnCollection: navigationType = TableFragmentType.Columns; break;

            case RowCollection: navigationType = TableFragmentType.Rows; break;

            case UniqueValueCollection: navigationType = TableFragmentType.UniqueDefinitions; break;

            case TableScriptCollection: navigationType = TableFragmentType.Scripts; break;

            case ColumnArrangementCollection: navigationType = TableFragmentType.ColumnArrangements; break;

            case VariableCollection: navigationType = TableFragmentType.VariableCollection; break;

            case RowSortDefinition: navigationType = TableFragmentType.SortDefinition; break;
        }

        if (navigationType is { } navigation) { e = e.WithNavigation(navigation, string.Empty); }

        OnFragmentChanged(e);
    }

    /// <summary>
    /// Schreibt den kompletten Tabellenstand als tiefenbasierte Fragment-Blöcke:
    /// Kopf-Werte, Spalten als Liste, Sortier-Definition, Ansichten, Uniques,
    /// Skripte, Kopf-Variablen und Zeilen. Reihenfolge wie der Classic-Content,
    /// damit Referenzen (Spalten) vor ihren Nutzern da sind.
    /// </summary>
    public virtual bool SerializeCore(Stream stream, int depth) {
        var allok = true;

        if (IsDisposed) { return false; }

        // Kopf-Werte (Reihenfolge wie Classic-GenerateMainChunk)
        allok &= FragmentRecord.Append(stream, depth, TableFragmentType.TableVersion, TableVersion);
        allok &= FragmentRecord.Append(stream, depth, TableFragmentType.TemporaryTableMasterUser, TemporaryTableMasterUser);
        allok &= FragmentRecord.Append(stream, depth, TableFragmentType.TemporaryTableMasterTimeUTC, TemporaryTableMasterTimeUtc);
        allok &= FragmentRecord.Append(stream, depth, TableFragmentType.TemporaryTableMasterApp, TemporaryTableMasterApp);
        allok &= FragmentRecord.Append(stream, depth, TableFragmentType.TemporaryTableMasterMachine, TemporaryTableMasterMachine);
        allok &= FragmentRecord.Append(stream, depth, TableFragmentType.TemporaryTableMasterId, TemporaryTableMasterId);
        allok &= FragmentRecord.Append(stream, depth, TableFragmentType.GlobalShowPass, GlobalShowPass);
        allok &= FragmentRecord.Append(stream, depth, TableFragmentType.ContentCreator, Creator);
        allok &= FragmentRecord.Append(stream, depth, TableFragmentType.ContentCreateDateUTC, CreateDate);
        allok &= FragmentRecord.Append(stream, depth, TableFragmentType.Caption, Caption);
        allok &= FragmentRecord.Append(stream, depth, TableFragmentType.Tags, Tags);
        allok &= FragmentRecord.Append(stream, depth, TableFragmentType.DictionaryWords, DictionaryWords.SortedDistinctList());
        allok &= FragmentRecord.Append(stream, depth, TableFragmentType.PermissionGroupsNewRow, PermissionGroupsNewRow.SortedDistinctList());
        allok &= FragmentRecord.Append(stream, depth, TableFragmentType.TableAdminGroups, TableAdmin.SortedDistinctList());
        allok &= FragmentRecord.Append(stream, depth, TableFragmentType.CliRights, CliRights.SortedDistinctList());
        allok &= FragmentRecord.Append(stream, depth, TableFragmentType.AssetFolder, AssetFolder);
        allok &= FragmentRecord.Append(stream, depth, TableFragmentType.SymbolFolder, SymbolFolder);
        allok &= FragmentRecord.Append(stream, depth, TableFragmentType.RowQuickInfo, RowQuickInfo);
        allok &= FragmentRecord.Append(stream, depth, TableFragmentType.StandardFormulaFile, StandardFormulaFile);
        allok &= FragmentRecord.Append(stream, depth, TableFragmentType.EventScriptVersion, EventScriptVersion);

        // Spalten inkl. Systeminfo (Classic: Main- und Uses-Chunk) — die
        // ColumnCollection schreibt die Spalten in der Speicherreihenfolge
        allok &= FragmentRecord.Append(stream, depth, TableFragmentType.Columns, Column);

        // Sortier-Definition und Ansichten
        if (_sortDefinition is { } sortDefinition) {
            allok &= FragmentRecord.Append(stream, depth, TableFragmentType.SortDefinition, sortDefinition);
        }

        // Ansichten, Unique-Definitionen und Skripte: je ein Segmenteintritt
        // der Tabelle, darunter der ListKeyObject der Sammlung eine Ebene tiefer
        allok &= FragmentRecord.Append(stream, depth, TableFragmentType.ColumnArrangements, _columnArrangements);

        allok &= FragmentRecord.Append(stream, depth, TableFragmentType.UniqueDefinitions, UniqueValues);

        allok &= FragmentRecord.Append(stream, depth, TableFragmentType.Scripts, EventScript);

        // Kopf-Variablen (Classic: Variables-Chunk)
        allok &= FragmentRecord.Append(stream, depth, TableFragmentType.VariableCollection, _variables);

        // Zeilen (Classic: RowChunk) — die RowCollection schreibt die Zeilen als Liste
        allok &= FragmentRecord.Append(stream, depth, TableFragmentType.Rows, Row);

        return allok;
    }

    /// <summary>
    /// Verarbeitet den Tabellen-Block: Kopf-Werte im Switch, Segmenteintritte
    /// reichen an die Unter-Objekte weiter, deren Block eine Ebene tiefer gelesen
    /// wird.
    /// </summary>
    public virtual bool DeserializeThis(Stream stream, FragmentRecord record) {
        if (IsDisposed) { return false; }

        LastChange = DateTime.UtcNow;

        switch ((TableFragmentType)record.LeafType) {
            // Segmenteintritte: der Block des Kindes folgt eine Ebene tiefer und
            // beginnt dort mit dessen klasseneigenem Zahlraum
            case TableFragmentType.Columns:
                return Column.Deserialize(stream, record.Depth + 1);

            case TableFragmentType.VariableCollection:
                return _variables.Deserialize(stream, record.Depth + 1);

            case TableFragmentType.Rows:
                return Row.Deserialize(stream, record.Depth + 1);

            case TableFragmentType.SortDefinition:
                // Teil-Sätze (granularer Journal-Schreibweg) auf die bestehende
                // Instanz anwenden — nur so überlebt ein Einzel-Satz (z. B. nur
                // Reverse) die übrigen Werte. Akkumulationsfrei sind die Blätter
                // selbst: ColumnsList leert die Spalten vorab, Reverse ist ein
                // Blatt-Wert; ein kompletter Block trifft nur frische Instanzen.
                if (FragmentStoreableExtension.DeserializeOrCreate(stream, record.Depth, _sortDefinition, SortDefinitionCreate) is not { } sortDefinition) { return false; }

                ReplaceSortDefinition(sortDefinition);
                break;

            case TableFragmentType.UniqueDefinitions:
                return UniqueValues.Deserialize(stream, record.Depth + 1);

            case TableFragmentType.Scripts:
                return EventScript.Deserialize(stream, record.Depth + 1);

            case TableFragmentType.ColumnArrangements:
                return _columnArrangements.Deserialize(stream, record.Depth + 1);

            case TableFragmentType.TableVersion:
                LoadedVersion = record.StringContent.Trim();
                break;

            // Blatt-Werte: Direkte Feld-Zuordnung, denn die Nummernkreise der beiden
            // Enums (Fragment/Classic) laufen künftig auseinander.
            case TableFragmentType.TemporaryTableMasterUser:
                _temporaryTableMasterUser = record.StringContent;
                break;

            case TableFragmentType.TemporaryTableMasterTimeUTC:
                _temporaryTableMasterTimeUtc = record.StringContent;
                break;

            case TableFragmentType.TemporaryTableMasterApp:
                _temporaryTableMasterApp = record.StringContent;
                break;

            case TableFragmentType.TemporaryTableMasterMachine:
                _temporaryTableMasterMachine = record.StringContent;
                break;

            case TableFragmentType.TemporaryTableMasterId:
                _temporaryTableMasterId = record.StringContent;
                break;

            case TableFragmentType.GlobalShowPass:
                _globalShowPass = record.StringContent;
                break;

            case TableFragmentType.ContentCreator:
                _creator = record.StringContent;
                break;

            case TableFragmentType.ContentCreateDateUTC:
                _createDate = record.StringContent;
                break;

            case TableFragmentType.Caption:
                _caption = record.StringContent;
                break;

            case TableFragmentType.Tags:
                _tags.Clear();
                _tags.AddRange(record.ListContent);
                break;

            case TableFragmentType.DictionaryWords:
                _dictionaryWords.Clear();
                _dictionaryWords.AddRange(record.ListContent);
                break;

            case TableFragmentType.PermissionGroupsNewRow:
                _permissionGroupsNewRow.SplitAndCutByCr_QuickSortAndRemoveDouble(string.Join('\r', record.ListContent));
                break;

            case TableFragmentType.TableAdminGroups:
                _tableAdmin.SplitAndCutByCr_QuickSortAndRemoveDouble(string.Join('\r', WithoutCliAdmin(record.ListContent)));
                break;

            case TableFragmentType.CliRights:
                _cliRights.Clear();
                _cliRights.AddRange(ClassesStatic.CliRights.Repair(record.ListContent));
                break;

            case TableFragmentType.AssetFolder:
                _assetFolder = record.StringContent;
                break;

            case TableFragmentType.SymbolFolder:
                _symbolFolder = record.StringContent;
                _symbolFolderTemp = null;
                break;

            case TableFragmentType.RowQuickInfo:
                _rowQuickInfo = record.StringContent;
                break;

            case TableFragmentType.StandardFormulaFile:
                _standardFormulaFile = record.StringContent;
                break;

            case TableFragmentType.EventScriptVersion:
                _eventScriptVersion = record.DateTimeContent;
                InvalidateHeadCaches();
                break;
        }

        return true;
    }

    /// <summary>
    /// Erzeugt eine leere Sortier-Definition; die Werte liefert das Einlesen.
    /// </summary>
    private RowSortDefinition SortDefinitionCreate() => new(this, [], false);

    #endregion
}
