// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueScript.Classes;
using BlueScript.EventArgs;
using BlueScript.Interfaces;
using BlueTable.ClassesStatic;
using BlueTable.EventArgs;
using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using static BlueBasics.ClassesStatic.IO;
using static BlueScript.Classes.Script;

namespace BlueTable.Classes;

/// <summary>
/// Dateibasierte Tabelle im binären Fragment-Format: Der reine In-Memory-Stand
/// (Parse/Routinen) und die Datei-Verwaltung (SaveableFile: Öffnen, Speichern,
/// Nachladen, Undo) sind in einer Klasse vereint. Alle Datei-Aktionen und die
/// dateirelevanten Editier-Prüfungen laufen über die SaveableFile
/// (Kopf-Fragment-Journal mit Komplettierung und Chunk-Verteilung). Der
/// Chunk-Pfad der Verwaltung folgt der Chunk-Spalte: Nur mit gesetzter
/// Chunk-Spalte verteilen sich die Zeilen je Chunk-Wert, ohne läuft alles im
/// Kopf-Fragment. Der Loader prüft den Layout-Kopf der Kopf-Datei, bevor die
/// Verwaltung erzeugt wird. Dummy-Instanzen (Table.Get()) arbeiten ohne
/// Datei-Verwaltung rein im Speicher.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class Table : LiveInstanceCache<Table>, ICreateByKey<Table>, IDisposableExtended, IFragmentStoreable, IHasChunkItems, IHasKeyName, IHasScript, IEditable, ISupportInitialize {

    #region Fields

    public const string KeyShortSuccessMessage = "ShortSuccessMessage";

    public const string TableVersion = "5.00";

    /// <summary>
    /// Die Versionskennung der Tabelle im Fragment-Format; sie geht als
    /// standardisierter Kopf-Wert VersionTag in die Datei.
    /// </summary>
    public string CurrentVersion => TableVersion;

    /// <summary>
    /// Datei-Suffix der Kopf-Datei im Fragment-Format.
    /// </summary>
    public const string SuffixMainFile = "btb";

    /// <summary>
    /// Wert in Minuten. Ist jemand Master in diesen Range, ist kein Master der Tabelle setzen möglich
    /// </summary>
    public const int MasterBlockedMax = 180;

    /// <summary>
    /// Wert in Minuten. Ist jemand Master in diesen Range, ist kein Master der Tabelle setzen möglich.
    /// Bewusst 0: Die Prüfung greift ab sofort.
    /// </summary>
    public const int MasterBlockedMin = 0;

    /// <summary>
    /// Wert in Minuten. Ist man selbst Master in diesen Range, dann zählt das, dass man ein Master ist
    /// </summary>
    public const int MasterCount = 150;

    /// <summary>
    /// Wert in Minuten. Solange dürfen werden und Masters willkürlich gesetzt.
    /// </summary>
    public const int MasterTry = 7;

    /// <summary>
    /// Wert in Minuten. Solange gilt der gesetzte Master Wert.
    /// </summary>
    public const int MasterUntil = 175;

    /// <summary>
    /// Wert in Minuten. Ab diesen Wert dürfen Master die Zeilenberechnung übernehmen
    /// </summary>
    public const int MyRowLost = 15;

    /// <summary>
    /// Wert in Sekunden. Nach einer abgelehnten Chunk-Schreibrechts-Anforderung
    /// wird für denselben Chunk frühestens dann erneut versucht.
    /// </summary>
    private const int ChunkWriteRightsRetrySeconds = 60;

    /// <summary>
    /// So viele Master of Table darf man sein
    /// </summary>
    public static int MaxMasterCount { get; set; } = 3;

    private static List<string> _allavailableTables = [];

    private static DateTime _lastAvailableTableCheck = new(1900, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private readonly List<string> _cliRights = [];
    private readonly List<string> _dictionaryWords = [];

    private readonly List<string> _permissionGroupsNewRow = [];

    private readonly List<string> _tableAdmin = [];
    private readonly List<string> _tags = [];
    private string _assetFolder;

    private string _caption = string.Empty;
    private bool? _changesRowColor;
    private Timer? _checker;
    private string _createDate;
    private string _creator;

    private bool? _hasValueChangedScript;
    private readonly Dictionary<(ScriptCommandType Level, bool Virtual), IReadOnlyCollection<ScriptCommand>> _allowedMethods = [];
    private IReadOnlyCollection<ScriptCommand>? _availableMethods;
    private volatile int _isDisposedFlag;

    private bool? _mayAffectUser;
    private DateTime _powerEditTime = DateTime.MinValue;
    private string _rowQuickInfo = string.Empty;

    /// <summary>
    /// Die Formulardatei, die standardmäßig zu dieser Tabelle gehört.
    /// </summary>
    private string _standardFormulaFile = string.Empty;

    private string _symbolFolder = string.Empty;

    /// <summary>
    /// Chunk-Ids mit beantragten Chunk-Schreibrechten; Wert = UTC, bis wann die
    /// Rechte gelten (ValidUntil) und wann erneut versucht werden darf (NextTryUtc).
    /// </summary>
    private readonly ConcurrentDictionary<string, (DateTime ValidUntil, DateTime NextTryUtc)> _chunkWriteRights = new(StringComparer.OrdinalIgnoreCase);

    #endregion

    #region Constructors

    private Table(string tablename) {
        // Keine Konstruktoren mit Dateiname, Filestreams oder sonst was.
        // Weil das OnLoaded-Ereigniss nicht richtig ausgelöst wird.
        Develop.StartService();
        lock (AllFilesLocker) {
            KeyName = BlueBasics.Classes.Formats.SystemNameFormat.MakeValid(tablename);

            if (!IsValidTableName(KeyName)) {
                throw Develop.DebugError("Tabellenname ungültig: " + tablename);
            }

            Cell = new CellCollection(this);
            Row = new RowCollection(this);
            Column = new ColumnCollection(this);
            EventScript = new TableScriptCollection(this);
            UniqueValues = new UniqueValueCollection(this);
            ColumnArrangements = new ColumnArrangementCollection(this);

            // Sammlungen als Fragment-Kinder verdrahten: ihre Änderungen bubblen an
            // die Tabelle, und die Event-Unterdrückung der Tabelle kaskadiert auf sie —
            // auch bei Dummy-Tabellen ohne Datei-Verwaltung.
            this.Register(Variables);
            this.Register(EventScript);
            this.Register(UniqueValues);
            this.Register(ColumnArrangements);
            this.Register(Column);
            this.Register(Row);

            // Sortier-Definition als Fragment-Kind verdrahten; eine neue Tabelle startet ohne Sortierung.
            SortDefinition = new(this, [], false);

            this.Register(SortDefinition);

            // RowAutoDelete als Fragment-Kind verdrahten: Filter-Änderungen
            // journalen granular als ItemAdd/ItemRemove bis zur Tabelle.
            RowAutoDelete = new FilterCollection(this, "RowAutoDelete");

            this.Register(RowAutoDelete);

            // Änderungen im Spalten-Bestand (Entfernen, Verwerfen über die
            // Standard-Entfernung) erkennt die Tabelle über FragmentChanged;
            // ist die Chunk-Spalte betroffen, wird sofort reorganisiert.
            Column.FragmentChanged += Column_FragmentChanged;

            _creator = UserName;
            _createDate = DateTime.UtcNow.ToString9();
            _assetFolder = "Assets";
            _symbolFolder = "Symbole";

            // Dateigebundene Tabellen erst nach dem Verdrahten der Datei-Verwaltung eintragen.
            // Das Added-Ereignis folgt nach Abschluss des Ladens.
        }
    }

    /// <summary>
    /// Initialisiert eine neue Tabelle und ordnet sie der übergebenen
    /// Datei-Verwaltung zu. Diese trägt ihre ClassId in den Layout-Kopf der Kopf-Datei.
    /// </summary>
    /// <param name="tablename">Name der Tabelle.</param>
    /// <param name="saveable">Die Datei-Verwaltung für Öffnen, Speichern, Nachladen und Undo.</param>
    public Table(string tablename, SaveableFile saveable) : this(tablename) {
        Saveable = saveable;
        saveable.Bind(this);
        saveable.DropMessages = DropMessages;

        // Lebenszyklus der Datei-Verwaltung klassisch an die Tabelle verdrahten
        saveable.Loading += SaveableLoading;
        saveable.Loaded += SaveableLoaded;
        saveable.InvalidateView += SaveableInvalidateView;
        saveable.RefreshDataSystems += SaveableRefreshDataSystems;
        saveable.Freeze += SaveableFreeze;

        // Chunk-Zuordnung: Die Verwaltung kennt genau EINEN Wert — den
        // Chunk-Pfad. Er wird nur gesetzt, wenn eine Chunk-Spalte gesetzt ist;
        // ohne Chunk-Spalte läuft alles als Kopf-Fragment. Das Nachziehen und
        // Entfernen regelt SyncChunkPath anhand der aktuellen Spaltenlage.
        SyncChunkPath(false);
        if (!LiveInstances.TryAdd(KeyName, this)) { Freeze($"Eine Tabelle '{KeyName}' ist bereits geöffnet."); }
    }

    /// <summary>
    /// Initialisiert eine neue Tabelle als Kopie einer bestehenden Tabelle.
    /// </summary>
    /// <param name="filename">Dateiname der neuen Tabelle.</param>
    /// <param name="source">Quelltabelle, deren Daten kopiert werden.</param>
    /// <param name="saveable">Die Datei-Verwaltung für Öffnen, Speichern, Nachladen und Undo.</param>
    /// <param name="loadRows">True: Die Quelle lädt alle ihre Zeilen nach (vollständige Kopie).
    /// False: Nur die bereits geladenen Zeilen werden übernommen — Row-Chunks bleiben ungeladen.</param>
    public Table(string filename, Table? source, SaveableFile saveable, bool loadRows) : this(filename, saveable) {
        if (IsFreezed) { return; }
        // Developer-Safeguard: Der Dateiname muss bereits ein gültiger Systemname sein.
        var baseName = filename.FileNameWithoutSuffix();
        if (!string.Equals(baseName, BlueBasics.Classes.Formats.SystemNameFormat.MakeValid(baseName), StringComparison.OrdinalIgnoreCase)) {
            throw Develop.DebugError($"Dateiname '{baseName}' ist kein gültiger Systemname für eine Tabelle.");
        }

        if (source is not null) {
            // Vollständige Kopie: Die Quelle lädt alle Zeilen nach. Mit loadRows false
            // bleiben die Row-Chunks ungeladen (z. B. Tabellen-Konvertierung).
            if (loadRows && !source.LoadTableRows(false, -1)) {
                Freeze("Übernehmen fehlgeschlagen: Nicht alle Zeilen der Quelle konnten geladen werden.");
                return;
            }

            // Update übernimmt die Ansichten und schaltet sie zum granularen Ändern frei.
            // Schlägt die Übernahme fehl, darf keine halbe Kopie als Erfolg gespeichert werden:
            // Die Tabelle wird eingefroren, Create() meldet den Fehler und verwirft die Datei.
            var updateFehler = Update(source, "Übernahme beim Laden");

            if (updateFehler is { Length: > 0 }) {
                Freeze("Übernehmen fehlgeschlagen: " + updateFehler);
                return;
            }

            // Die Chunk-Spalte der Quelle bestimmt die Chunk-Verteilung der neuen Datei.
            SyncChunkPath(false);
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
    /// Sperr-Objekt für <see cref="ExecutingScriptThreadsAnyTable"/>; Skript-Threads laufen parallel.
    /// </summary>
    private static readonly object ExecutingScriptThreadsLock = new();

    /// <summary>
    /// Ordner mit zusätzlichen Dateien zur Tabelle, z. B. Spaltenbilder und Layouts.
    /// </summary>
    public string AssetFolder {
        get => _assetFolder;
        set {
            if (_assetFolder == value) { return; }
            _assetFolderTemp = null;
            _assetFolder = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, TableFragmentType.AssetFolder, value, "Property intern geändert"));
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
            _caption = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, TableFragmentType.Caption, value, "Property intern geändert"));
        }
    }

    public string CaptionForEditor => "Tabelle";

    public CellCollection Cell { get; }

    public bool ChangedScriptMayAffectUser {
        get {
            if (_mayAffectUser is { } b) { return b; }

            var a = EventScript.CountFor(ScriptEventTypes.value_changed, out var script) == 1 && script is { MayAffectUser: true };

            _mayAffectUser = a;

            return a;
        }
    }

    public bool ChangesRowColor {
        get {
            if (_changesRowColor is { } b) { return b; }
            if (EventScript.CountFor(ScriptEventTypes.prepare_formula, out var sc) != 1 || sc is null) {
                _changesRowColor = false;
                return false;
            }

            var t = sc.Script?.IndexOfWord("rowcolor", 0, RegexOptions.IgnoreCase) >= 0;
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
            _cliRights.Clear();
            _cliRights.AddRange(repaired);
            OnFragmentChanged(new FragmentChangedEventArgs(this, TableFragmentType.CliRights, repaired, "Property intern geändert"));
        }
    }

    public ColumnCollection Column { get; }

    /// <summary>
    /// Die registrierten Ansichten in gespeicherter Reihenfolge; Änderungen an den
    /// Instanzen schreiben granular in die Fragmente.
    /// </summary>
    public ColumnArrangementCollection ColumnArrangements { get; }

    public string CreateDate {
        get => _createDate;
        set {
            if (_createDate == value) { return; }
            _createDate = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, TableFragmentType.ContentCreateDateUTC, value, "Property intern geändert"));
        }
    }

    public string Creator {
        get => _creator;
        set {
            value = value.Trim();
            if (_creator == value) { return; }
            _creator = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, TableFragmentType.ContentCreator, value, "Property intern geändert"));
        }
    }

    /// <summary>
    /// Zusätzliche Wörter für die Rechtschreibprüfung dieser Tabelle.
    /// </summary>
    public ReadOnlyCollection<string> DictionaryWords {
        get => new(_dictionaryWords);
        set {
            if (!_dictionaryWords.IsDifferentTo(value)) { return; }
            _dictionaryWords.Clear();
            _dictionaryWords.AddRange(value);
            DictionaryWordSet = _dictionaryWords.ToFrozenSet(StringComparer.Ordinal);
            OnFragmentChanged(new FragmentChangedEventArgs(this, TableFragmentType.DictionaryWords, value, "Wörterbuch ergänzt"));
        }
    }

    public IReadOnlySet<string> DictionaryWordSet { get; private set; } = FrozenSet<string>.Empty;

    [DefaultValue(true)]
    public bool DropMessages { get; set; } = true;

    public TableScriptCollection EventScript { get; }

    /// <summary>
    /// Der FreezedReason kann niemals wieder rückgängig gemacht werden.
    /// Weil keine Undos mehr geladen werden, würde da nur Chaos entstehen.
    /// Um den FreezedReason zu setzen, die Methode Freeze benutzen.
    /// </summary>
    public string FreezedReason { get; private set; } = string.Empty;

    /// <summary>
    /// Globales Kennwort der Tabelle; ist es gesetzt, wird die Tabelle erst nach Passwort-Eingabe freigegeben.
    /// Der Wert lebt in der Datei-Verwaltung als standardisierter Kopf-Wert Password.
    /// </summary>
    public string GlobalShowPass {
        get => Saveable?.Password ?? string.Empty;
        set { if (Saveable is { } s) { s.SetPassword(value, "Property intern geändert"); } }
    }

    /// <summary>
    /// info: Erweiterte Prüfung: CanDoValueChangedScript
    /// </summary>
    public bool HasValueChangedScript {
        get {
            if (_hasValueChangedScript is { } b) { return b; }

            var a = EventScript.CountFor(ScriptEventTypes.value_changed, out _) == 1;

            _hasValueChangedScript = a;
            return a;
        }
    }

    /// <summary>
    /// Gibt an, ob gerade Daten neu eingespielt werden (Chunk-Reload, Fragment-Merge).
    /// Dabei sind Spaltenschlüssel kurzzeitig nicht auflösbar; Ansichten dürfen
    /// in diesem Fenster keine Einträge endgültig entfernen und nicht neu berechnet werden.
    /// </summary>
    public bool IsDataReloading => Saveable?.IsDataReloading ?? false;

    internal bool HasCompleteData => Saveable is not { DeleteAllowed: false };

    /// <summary>
    /// UTC-Stand der Chunk-Datei, die gerade eingespielt wird; MinValue außerhalb
    /// eines Chunk-Ladens. Basis des Altstand-Schutzes beim Zeilen-Einspielen.
    /// </summary>
    public DateTime DateOfCurrentChunkLoadUtc => Saveable?.DateOfCurrentChunkLoadUtc ?? DateTime.MinValue;

    public bool IsDisposed => _isDisposedFlag == 1;

    public bool IsFreezed => !string.IsNullOrEmpty(FreezedReason);

    public string KeyName { get; }
    /// <summary>
    /// Die zugeordnete Datei-Verwaltung. Sie verwaltet alle Datei-Aktionen;
    /// bei Dummy-Instanzen (Table.Get()) null.
    /// </summary>
    internal SaveableFile? Saveable { get; }

    /// <summary>
    /// Dateiname der Hauptdatei — Abfrage an die Datei-Verwaltung; leer bei Dummy-Instanzen.
    /// </summary>
    public string Filename => Saveable?.Filename ?? string.Empty;

    /// <summary>
    /// Die Änderungs-Historie der Datei-Verwaltung; leer bei Dummy-Instanzen.
    /// </summary>
    public IReadOnlyList<FragmentRecord> Undos => Saveable?.Undos ?? [];

    /// <summary>
    /// True, wenn die Datei-Verwaltung schreibgeschützt ist; Dummy-Instanzen sind es nicht.
    /// </summary>
    public bool ReadOnly => Saveable?.ReadOnly ?? false;

    /// <summary>
    /// True, wenn noch Änderungen auf die Festplatte ausständig sind.
    /// </summary>
    public bool SaveRequired => Saveable?.SaveRequired ?? false;

    /// <summary>
    /// True, solange der initiale Speichervorgang nach der Anlage ausständig ist.
    /// </summary>
    public bool InitialSavePending => Saveable?.InitialSavePending ?? false;

    /// <summary>
    /// True, sobald der erste Ladevorgang der Datei-Verwaltung abgeschlossen ist.
    /// </summary>
    public bool MainLoadDone => Saveable?.MainLoadDone ?? false;

    protected override bool IsReady => Saveable is null || MainLoadDone && !Saveable.LoadInProgress || LoadingOnThisThread.Contains(this);

    /// <summary>
    /// Zahl der bekannten Chunk-Abage-Ordner; 0 bei Dummy-Instanzen.
    /// </summary>
    public int ChunkPathCount => Saveable?.ChunkPath.Count ?? 0;

    /// <summary>
    /// Die der Datei-Verwaltung bekannten Chunk-Ids; leer bei Dummy-Instanzen.
    /// </summary>
    public List<string> KnownChunkIds() => Saveable?.KnownChunkIds() ?? [];

    /// <summary>
    /// [Datenordner]\[Name]\_Head\ — Ablage der Kopf-Snapshots und Fragment-Journale.
    /// </summary>
    public string HeadFolder() => Saveable?.HeadFolder() ?? string.Empty;

    /// <summary>
    /// Setzt das Fragment-Journal an der genannten, sauber abgeschlossenen Datei fort
    /// (hängt sofort einen ContinueEOF-Marker an). Liefert bei Problemen die Fehlermeldung,
    /// sonst leer; Dummy-Instanzen melden leer.
    /// </summary>
    public string ContinueFragment(string fragmentFilename) => Saveable?.ContinueFragment(fragmentFilename) ?? string.Empty;

    /// <summary>
    /// Die beim letzten Laden gelesene VersionTag-Kennung; ohne geladenen Satz gilt die aktuelle Version.
    /// </summary>
    public string LoadedVersion { get => Saveable is { LoadedVersion: { Length: > 0 } v } ? v : CurrentVersion; set { } }

    /// <summary>
    /// Reicht den Undo-History-Block an die Änderungs-Historie der Datei-Verwaltung weiter;
    /// ohne eine wird der Block still konsumiert, damit der Stream nicht versetzt weiterliest.
    /// </summary>
    public void DeserializeUndo(Stream stream, int depth) {
        if (Saveable is { } saveable) {
            saveable.DeserializeUndo(stream, depth);
        } else {
            stream.SkipBlock(depth);
        }
    }

    /// <summary>
    /// Reicht einen standardisierten Kopf-Blatt-Wert (Passwort, Versions-Tag) an die
    /// Datei-Verwaltung weiter; ohne eine wird der Satz still konsumiert (true).
    /// </summary>
    public bool DeserializeHeadLeaf(FragmentRecord record) => Saveable?.DeserializeHeadLeaf(record) ?? false;


    /// <summary>
    /// Datum/Uhrzeit der letzten Speicherung der Hauptdatei (UTC).
    /// Wird aus dem Datei-Datum (FileInfo) der gespeicherten Datei ermittelt, nicht mehr in der Datei selbst gespeichert.
    /// </summary>
    public  DateTime LastSaveMainFileUtcDate => Saveable?.LastSaveMainFileUtcDate ?? new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>
    /// Benutzer des zuletzt gesehenen Meister-Anspruchs der Datei-Verwaltung.
    /// </summary>
    public string MasterUser => Saveable?.MasterUser ?? string.Empty;

    /// <summary>
    /// Rechner des zuletzt gesehenen Meister-Anspruchs der Datei-Verwaltung.
    /// </summary>
    public string MasterMachine => Saveable?.MasterMachine ?? string.Empty;

    /// <summary>
    /// UTC-Zeitpunkt des zuletzt gesehenen Meister-Anspruchs der Datei-Verwaltung;
    /// MinValue, wenn keiner gesehen wurde.
    /// </summary>
    public DateTime MasterTimeUtc => Saveable?.MasterTimeUtc ?? DateTime.MinValue;

    /// <summary>
    /// Wann die Tabelle zuletzt angeschaut / geöffnet / geladen wurde.
    /// Bestimmt die Reihenfolge der Reparaturen
    /// </summary>
    public DateTime LastUsedDate { get; set; } = DateTime.UtcNow;

    public ReadOnlyCollection<string> PermissionGroupsNewRow {
        get => new(_permissionGroupsNewRow);
        set {
            var repaired = RepairUserGroups(value).AsReadOnly();
            if (!_permissionGroupsNewRow.IsDifferentTo(repaired)) { return; }
            _permissionGroupsNewRow.SplitAndCutByCr_QuickSortAndRemoveDouble(string.Join('\r', repaired));
            OnFragmentChanged(new FragmentChangedEventArgs(this, TableFragmentType.PermissionGroupsNewRow, repaired, "Property intern geändert"));
        }
    }

    public bool PowerEdit {
        get => _powerEditTime.Subtract(DateTime.UtcNow).TotalSeconds > 0;

        set {
            var vorher = PowerEdit;
            _powerEditTime = value ? DateTime.UtcNow.AddSeconds(300) : DateTime.UtcNow.AddSeconds(-1);
            if (vorher != PowerEdit) { OnViewChanged(); }
        }
    }

    public RowCollection Row { get; }

    /// <summary>
    /// Die Zeilen als Chunk-Quelle; nur sie tragen einen Chunk-Wert (IHasChunkValue).
    /// </summary>
    public IEnumerable<IHasKeyName> ChunkItems => Row;

    /// <summary>
    /// True, wenn die Zeilen je Chunk-Wert verteilt werden (Chunk-Spalte gesetzt).
    /// </summary>
    public bool IsChunked => Saveable is { } saveable && saveable.ChunkPath is { Count: > 0 };

    /// <summary>
    /// Filter-Sammlung zum automatischen Zeilen-Löschen: Geladene Zeilen, auf die
    /// alle Filter zutreffen, werden nach dem Laden der Tabelle oder eines Chunks
    /// ohne Rückfrage entfernt. Als Fragment-Kind journalt die Sammlung granular.
    /// </summary>
    public FilterCollection RowAutoDelete { get; }

    /// <summary>
    /// Vorlage für die Schnellinfo einer Zeile; Platzhalter wie ~Spaltenname~ werden ersetzt.
    /// </summary>
    public string RowQuickInfo {
        get => _rowQuickInfo;
        set {
            if (_rowQuickInfo == value) { return; }
            _rowQuickInfo = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, TableFragmentType.RowQuickInfo, value, "Property intern geändert"));
        }
    }

    /// <summary>
    /// Die Sortier-Definition als Fragment-Kind; Wert-Übernahme über Update.
    /// </summary>
    public RowSortDefinition SortDefinition { get; private set; }

    /// <summary>
    /// Die Formulardatei, die standardmäßig zu dieser Tabelle gehört.
    /// </summary>
    public string StandardFormulaFile {
        get => _standardFormulaFile;
        set {
            if (_standardFormulaFile == value) { return; }
            _standardFormulaFile = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, TableFragmentType.StandardFormulaFile, value, "Property intern geändert"));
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
            _symbolFolder = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, TableFragmentType.SymbolFolder, value, "Property intern geändert"));
            GetSymbolFolder();
            Cell.InvalidateAllSizes();
        }
    }

    public ReadOnlyCollection<string> TableAdmin {
        get => new(_tableAdmin);
        set {
            var repaired = WithoutCliAdmin(RepairUserGroups(value)).AsReadOnly();
            if (!_tableAdmin.IsDifferentTo(repaired)) { return; }
            _tableAdmin.SplitAndCutByCr_QuickSortAndRemoveDouble(string.Join('\r', repaired));
            OnFragmentChanged(new FragmentChangedEventArgs(this, TableFragmentType.TableAdminGroups, repaired, "Property intern geändert"));
        }
    }

    /// <summary>
    /// Schlagwörter der Tabelle, z. B. zur Kategorisierung.
    /// </summary>
    public ReadOnlyCollection<string> Tags {
        get => new(_tags);
        set {
            if (!_tags.IsDifferentTo(value)) { return; }
            _tags.Clear();
            _tags.AddRange(value);
            OnFragmentChanged(new FragmentChangedEventArgs(this, TableFragmentType.Tags, value, "Property intern geändert"));
        }
    }

    /// <summary>
    /// Wenn diese Varianble einen Count von 0 hat, ist der Speicher nicht initialisiert worden.
    /// </summary>
    public UniqueValueCollection UniqueValues { get; }

    /// <summary>
    /// Wenn <c>true</c>, darf die Tabelle im <c>TableView</c>-Control ohne
    /// Passwortabfrage angezeigt werden. Default: <c>true</c>. Wird beim Laden
    /// auf <c>false</c> gesetzt, wenn die Tabelle verschlüsselt ist und kein
    /// Passwort eingegeben wurde. Die Abfrage erfolgt erst bei der Anzeige.
    /// Der Zustand lebt in der Datei-Verwaltung.
    /// </summary>
    public bool Unlocked {
        get => Saveable?.Unlocked ?? true;
        set { if (Saveable is { } s) { s.Unlocked = value; } }
    }

    /// <summary>
    /// Die Kopf-Variablen als registrierte Fragment-Sammlung; Änderungen an den
    /// Instanzen schreiben granular in die Fragmente.
    /// </summary>
    public VariableCollection Variables { get; } = [];



    /// <summary>
    /// Thread-static: zusätzliche Suchpfade, die von Get(string) befüllt
    /// und von CreateInstance ausgewertet
    /// werden. Ermöglicht die Übergabe des expliziten Pfads aus dem Aufrufer-
    /// Kontext an die Factory ohne Interface-Parameter.
    /// </summary>
    [field: ThreadStatic]
    private static List<string> AdditionalSearchPathsOnThisThread => field ??= [];

    /// <summary>
    /// Nur der ladende Thread darf die Tabelle für interne Verweise vorzeitig auflösen.
    /// </summary>
    [field: ThreadStatic]
    private static Stack<Table> LoadingOnThisThread => field ??= new Stack<Table>();

    private string? _assetFolderTemp { get; set; }

    private string? _symbolFolderTemp { get; set; }

    #endregion

    #region Methods

    public static List<string> AllAvailableTables() {
        var allfiles = AllInstances();
        var opened = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var table in allfiles) {
            if (table.Filename is { Length: > 0 } filename) { opened.Add(filename); }
        }
        if (opened.Count == 0) { return []; }

        lock (AllFilesLocker) {
            if (DateTime.UtcNow.Subtract(_lastAvailableTableCheck).TotalMinutes < 20 && opened.IsSubsetOf(_allavailableTables)) {
                return _allavailableTables.Clone(); // Aufrufer erhalten eine unabhängige Liste.
            }
        }

        // Jedes Verzeichnis nur einmal und außerhalb der Sperre lesen.
        var neu = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var allreadychecked = new List<Table>();
        foreach (var thisTb in allfiles) {
            var possibletables = thisTb.AllAvailableTables(allreadychecked);
            allreadychecked.Add(thisTb);
            if (possibletables is not null) { neu.UnionWith(possibletables); }
        }

        // Bereits geöffnete Tabellen bleiben bei einer unvollständigen Ordnerauskunft wählbar.
        neu.UnionWith(opened);
        var result = new List<string>(neu);
        result.Sort(StringComparer.Ordinal);
        lock (AllFilesLocker) {
            _allavailableTables = result;
            _lastAvailableTableCheck = DateTime.UtcNow;
            return _allavailableTables.Clone();
        }
    }

    public static void BeSureToBeUpToDate(IReadOnlyList<Table> ofTables) {
        List<Table> l = [.. ofTables];

        foreach (var tbl in l) {
            tbl.BeSureToBeUpToDate(false);
        }
    }

    /// <summary>
    /// Factory für LiveInstanceCache{T}.GetOrCreate{TDerived}:
    /// sucht in den Suchpfaden nach einer passenden Datei, erzeugt eine
    /// Table-Instanz und lädt den Inhalt ohne Passwort-Abfrage.
    /// Gibt null zurück, wenn keine Datei mit gültigem Layout-Kopf gefunden wird.
    /// </summary>
    public static Table? Create(string key) => CreateInstance(key);

    /// <summary>
    /// Legt eine neue Tabellendatei an: ausschließlich .btb im Fragment-Layout
    /// mit der Datei-Verwaltung (der Layout-Kopf der Kopf-Datei wird sofort geschrieben).
    /// </summary>
    public static OperationResult Create(string targetPath, Table? source) {
        if (!targetPath.FileSuffix().Equals(SuffixMainFile, StringComparison.OrdinalIgnoreCase)) {
            return OperationResult.Failed("Zieldatei-Erweiterung wird nicht unterstützt. Erlaubt: ." + SuffixMainFile);
        }

        // Gleichnamige Instanzen dürfen sich auch während des Ladens nicht gegenseitig ersetzen.
        var key = BlueBasics.Classes.Formats.SystemNameFormat.MakeValid(targetPath.FileNameWithoutSuffix());

        if (LiveInstances.TryGetValue(key, out var existing) && !existing.IsDisposed) {
            return OperationResult.Failed("Eine Tabelle '" + key + "' ist bereits geöffnet. Bitte erst schließen.");
        }

        if (!string.Equals(key, targetPath.FileNameWithoutSuffix(), StringComparison.OrdinalIgnoreCase)) {
            return OperationResult.Failed("Ungültiger Tabellenname: " + targetPath);
        }
        if (source is not null) {
            source.WaitDiskOperationFinished();
            if (source.IsDisposed || source.IsFreezed ||
                source.Saveable is { MainLoadDone: true, ReadOnly: false } && !source.BeSureToBeUpToDate(false) ||
                source.Saveable is { DeleteAllowed: false } || !source.LoadTableRows(false, -1)) {
                return OperationResult.Failed("Übernehmen fehlgeschlagen: Die Quelle konnte nicht vollständig geladen werden.");
            }
        }

        var changeAtStart = source?.Saveable?.ChangeCount;
        var reserved = SaveableFile.ReserveNewDataFolder(targetPath);
        if (reserved.IsFailed) { return reserved; }

        var saveable = new SaveableFile(targetPath);
        Table tbl;

        try {
            tbl = new Table(targetPath, source, saveable, false);
        } catch (Exception ex) {
            saveable.Dispose();
            Develop.DebugPrint(ErrorType.Error, "Table.Create fehlgeschlagen: " + targetPath, ex);
            return OperationResult.Failed(ex);
        }

        // Eine halbe Kopie (Übernahmefehler im Konstruktor) wird nie auf die Platte geschrieben.
        if (tbl.IsFreezed) {
            var grund = tbl.FreezedReason;
            tbl.Dispose();
            return OperationResult.Failed(grund);
        }

        if (source is { IsDisposed: true } or { IsFreezed: true } or { IsDataReloading: true } ||
            source?.Saveable is { DeleteAllowed: false } || source?.Saveable?.ChangeCount != changeAtStart) {
            tbl.Dispose();
            return OperationResult.Failed("Die Quelltabelle wurde beim Kopieren geändert.");
        }

        if (saveable.WriteHeadFile(false) is null) {
            tbl.Dispose();
            return OperationResult.Failed("Die neue Kopf-Datei konnte nicht angelegt werden: " + targetPath);
        }

        var save = tbl.Save();
        tbl.WaitDiskOperationFinished();

        if (save.IsFailed || tbl.SaveRequired || tbl.ReadOnly) {
            tbl.Dispose();
            return save.IsFailed ? save : OperationResult.Failed("Erstanlage nicht abgeschlossen: " + targetPath);
        }

        OnAdded(tbl);
        return save;
    }

    public static void FreezeAll(string reason) {
        var snapshot = AllInstances();

        foreach (var thisFile in snapshot) {
            thisFile.Freeze(reason);
        }
    }

    public static Table Get() {
        Table t;

        lock (AllFilesLocker) {
            t = new Table(UniqueKeyValue());
            LiveInstances.TryAdd(t.KeyName, t);
        }
        t.InitDummyTable();
        OnAdded(t);
        return t;
    }

    public static Table? Get(string fileOrTableName) {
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

        // Ein expliziter Pfad darf nicht zu einer gleichnamigen Tabelle in einem anderen Ordner führen.
        AdditionalSearchPathsOnThisThread.Clear();
        string? path = null;
        if (file.IsValidFilepathAndName()) {
            path = file.NormalizeFile();
            AdditionalSearchPathsOnThisThread.Add(path.FilePath());
            file = path.FileNameWithoutSuffix();
        }

        file = BlueBasics.Classes.Formats.SystemNameFormat.MakeValid(file);
        var table = GetOrCreate<Table>(file, LoadingOnThisThread.Count == 0);
        return path is null || string.Equals(table?.Filename, path, StringComparison.OrdinalIgnoreCase) ? table : null;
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

        var f = tb.IsValueEditable(newChunkValue);
        if (!string.IsNullOrEmpty(f)) { return f; }

        if (row is not null) {
            // Meist ist der bisherige Chunk-Wert identisch mit dem neuen — eine
            // zweite Ordner-Prüfung ist nur bei einem Wechsel nötig.
            if (row.ChunkValue != newChunkValue) {
                f = tb.IsValueEditable(row.ChunkValue);
                if (!string.IsNullOrEmpty(f)) { return f; }
            }
        } else {
            if (column.RelationType == RelationType.CellValues) {
                return "Verknüpfte Tabelle kann keine Initialzeile erstellt werden.";
            }
        }

        if (onlyTopLevel) { return string.Empty; }

        if (column.RelationType == RelationType.CellValues && row is not null) {
            var (lcolumn, lrow, info, canrepair) = row.LinkedCellData(column, false, false, false);
            if (!string.IsNullOrEmpty(info) && !canrepair) { return info; }

            if (lcolumn?.Table is not { IsDisposed: false }) { return "Verknüpfte Tabelle verworfen."; }

            if (lrow is null) { return "Interner Fehler: verknüpfte Zeile nicht ermittelbar."; }

            f = IsCellEditable(lcolumn, lrow, lrow.ChunkValue, true);
            return !string.IsNullOrEmpty(f)
                ? $"Die verlinkte Zelle kann nicht bearbeitet werden: {f}"
                : string.Empty;
        }

        return string.Empty;
    }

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

    /// <summary>
    /// Vereinheitlicht die Schreibweise und sortiert die eindeutigen Benutzergruppen.
    /// </summary>
    public static List<string> RepairUserGroups(IEnumerable<string> e) {
        if (e is IReadOnlyCollection<string> { Count: 0 }) { return []; }
        var groups = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in e) {
            if (string.IsNullOrEmpty(entry)) { continue; }
            if (entry.AsSpan().IndexOfAny('|', '\r', '\n') < 0) {
                AddGroup(entry);
                continue;
            }

            foreach (var part in entry.AsSpan().SplitAny("|\r\n")) {
                if (part.Start.Value != part.End.Value) { AddGroup(entry[part]); }
            }
        }

        var l = new List<string>(groups);
        l.Sort(StringComparer.Ordinal);
        return l;

        void AddGroup(string thisUser) {
            if (string.Equals(thisUser, Everybody, StringComparison.OrdinalIgnoreCase)) {
                groups.Add(Everybody);
            } else if (string.Equals(thisUser, Administrator, StringComparison.OrdinalIgnoreCase)) {
                groups.Add(Administrator);
            } else if (string.Equals(thisUser, "#RowCreator", StringComparison.OrdinalIgnoreCase)) {
                groups.Add("#RowCreator");
            } else if (thisUser.StartsWith("#USER:", StringComparison.OrdinalIgnoreCase)) {
                groups.Add("#User: " + thisUser[6..].Trim(' ').ToUpperInvariant());
            } else {
                groups.Add(thisUser.ToUpperInvariant());
            }
        }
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

        var snapshot = AllInstances();

        Develop.EndLog($"Table.SaveAll: Start mit {snapshot.Count} Table(n)");

        var count = 0;
        foreach (var thisFile in snapshot) {
            if (thisFile.Saveable is not { } saveable) { continue; }

            Develop.EndLog($"Table.SaveAll: Save '{thisFile.KeyName}' angestoßen");
            if (saveable.Save().IsSuccessful) { count++; }
        }

        Develop.EndLog($"Table.SaveAll: {count} Speicher-Tasks angestoßen");

        Develop.Message(ErrorType.Info, null, ImageCode.Häkchen, $"Speichern von {count} Tabellen angestoßen");
    }

    /// <summary>
    /// Wartet auf alle laufenden Tabellen-Speicher-Tasks — für das Beenden und
    /// andere kritische Punkte.
    /// </summary>
    public static void WaitAllSaved() {
        var snapshot = AllInstances();

        foreach (var thisFile in snapshot) {
            thisFile.Saveable?.WaitDiskOperationFinished();
        }
    }

    public static string UniqueKeyValue() {
        lock (AllFilesLocker) {
            var x = 9999;
            do {
                x += 1;
                if (x > 99999) { throw Develop.DebugError("Unique ID konnte nicht erzeugt werden"); }

                var unique = ("X" + DateTime.UtcNow.ToString("mm.fff", CultureInfo.InvariantCulture) + x.ToString5()).RemoveChars(Char_DateiSonderZeichen + " _.");
                var ok = IsValidTableName(unique) &&
                         !LiveInstances.ContainsKey(unique);

                if (ok) { return unique; }
            } while (true);
        }
    }

    public static void WaitScriptsDone() {
        var sw = Stopwatch.StartNew();
        string runTimeID;
        lock (ExecutingScriptThreadsLock) { runTimeID = string.Join('\r', ExecutingScriptThreadsAnyTable); }

        var myThread = Environment.CurrentManagedThreadId.ToString10();

        while (HasActiveThreadsExcept(myThread)) {
            try {
                // Automatischer Nebenlauf beim Warten: Zu lang laufende Extended-Skripte bleiben Wiedervorlage
                RowCollection.InvalidatedRowsManager.DoAllInvalidatedRows(null, false, null);
                Pause(1, true);
                string newRunTimeID;
                lock (ExecutingScriptThreadsLock) { newRunTimeID = string.Join('\r', ExecutingScriptThreadsAnyTable); }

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

    /// <summary>
    /// Liefert die Ordner, in denen Tabellen-Dateien gesucht werden können —
    /// bei dateibasierten Tabellen der Ordner der eigenen Kopf-Datei; bereits
    /// geprüfte Instanzen werden übersprungen. Dummy-Instanzen liefern null.
    /// </summary>
    public  string[]? AllAvailableTables(List<Table>? allreadychecked) {
        if (Saveable is not { } saveable || string.IsNullOrWhiteSpace(saveable.Filename)) { return null; }

        var path = saveable.Filename.FilePath();

        if (allreadychecked is not null) {
            foreach (var thisa in allreadychecked) {
                if (thisa is { IsDisposed: false, Saveable: { } s } &&
                    string.Equals(s.Filename.FilePath(), path, StringComparison.Ordinal)) { return null; }
            }
        }

        // Mit Suchmuster statt Nachfilter: Auf Netzlaufwerken wandert nur die
        // handhabbare Treffermenge über die Leitung.
        return GetFiles(path, "*." + SuffixMainFile, SearchOption.TopDirectoryOnly);
    }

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

        if (Saveable is { } saveable && !string.IsNullOrEmpty(saveable.Filename)) {
            var t = saveable.Filename.FilePath();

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
    /// Stellt sicher, dass die Zeile zum Chunk-Wert geladen ist — bei dateibasierten
    /// Tabellen per Delegation an die Datei-Verwaltung.
    /// </summary>
    /// <param name="chunkValue">Der Chunk-Wert der Zeile.</param>
    /// <param name="trustProcessedFile">True: bereits verarbeitete Chunk-Dateien werden als aktuell vertraut. Nur die Anzeige-Reparatur (RepairVisibleRowsAfterDraw) darf true übergeben.</param>
    public  OperationResult BeSureRowIsLoaded(string chunkValue, bool trustProcessedFile) {
        if (Saveable is not { } saveable) {
            var f = IsGenericEditable(false);
            return string.IsNullOrEmpty(f) ? OperationResult.Success : OperationResult.Failed(f);
        }

        var result = saveable.EnsureLoaded(chunkValue, trustProcessedFile);

        // Frisch geladene Chunk-Daten prüfen: Zeilen, auf die die
        // RowAutoDelete-Filter zutreffen, werden entfernt.
        if (result.Value is true) { RowAutoDeleteCleanup(); }

        return result;
    }

    /// <summary>
    /// Ermittelt die geladenen Zeilen, auf die alle RowAutoDelete-Filter zutreffen,
    /// und löscht sie ohne Rückfrage. Ohne allgemeine Schreibrechte bleibt der
    /// Stand unangetastet, denn ein Löschen ohne Journal-Satz wäre unsicher.
    /// </summary>
    private void RowAutoDeleteCleanup() {
        if (IsDisposed || IsInitializing) { return; }
        if (RowAutoDelete.Count == 0) { return; }
        if (IsGenericEditable(false) is { Length: > 0 }) { return; }

        // Der Löschfilter kann sich während des Nachladens auch unter demselben Schlüssel ändern.
        using var filter = new FilterCollection(this, "RowAutoDelete");
        if (filter.Update(RowAutoDelete, "RowAutoDelete").Length > 0 || filter.Count == 0 || !filter.IsOk()) { return; }
        if (filter.EnsureRowsCalculated(false, out var rows).IsFailed || rows.Count == 0) { return; }

        _ = Row.RemoveMatchingRows(rows, [.. filter], RowAutoDelete, "RowAutoDelete");
    }

    /// <summary>
    /// Prüft alle relevanten Dateien auf Aktualität und lädt Änderungen nach —
    /// Delegation an die Datei-Verwaltung. Anschließend läuft die
    /// Master-Prüfung der Tabelle; die periodische Nachlade- und
    /// Komplettierungs-Kadenz trägt der Tick der Datei-Verwaltung.
    /// Dummy-Instanzen sind immer aktuell.
    /// </summary>
    public  bool BeSureToBeUpToDate(bool firstTime) {
        if (Saveable is not { } saveable) { return true; }

        var ok = saveable.Refresh(firstTime);

        if (ok) { TryToSetMeTemporaryMaster(); }

        return ok;
    }

    /// <summary>
    /// True, wenn der Datenbereich des Chunk-Werts aktuell geladen ist (geparst wurde) —
    /// Delegation an die Datei-Verwaltung. Wird für verlinkte Zellen benötigt, um
    /// sicherzustellen, dass die Zielzeile verfügbar ist; ohne Datei-Verwaltung ist
    /// alles im Speicher und damit immer geladen.
    /// </summary>
    public bool ChunkIsLoaded(string chunkValue) => Saveable?.ChunkIsLoaded(chunkValue) ?? true;

    /// <summary>
    /// Stößt das Speichern aller relevanten Dateien Fire-and-Forget im
    /// Hintergrund an — Delegation an die Datei-Verwaltung. Vorab läuft die
    /// Reparatur, damit auch der erste Speicherstand bereits im reparierten
    /// Zustand vorliegt und Laden/Speichern denselben Inhalt erzeugen.
    /// Dummy-Instanzen melden Erfolg, weil es nichts zu speichern gibt.
    /// Bei CLI-Aufrufen auch für neu angelegte Kopien das Ende des Schreibvorgangs abwarten.
    /// </summary>
    public OperationResult Save() {
        if (Saveable is not { } saveable) { return OperationResult.Success; }

        Repair();

        var result = saveable.Save();
        if (result.IsFailed || !IsCli() || Develop.AllReadOnly) { return result; }

        saveable.WaitDiskOperationFinished();
        if (IsFreezed) { return OperationResult.Failed(FreezedReason); }
        if (ReadOnly || SaveRequired) { return OperationResult.Failed("Speichern nicht abgeschlossen: " + Filename); }
        return result;
    }

    /// <summary>
    /// Öffnet und lädt die Datei — Delegation an die Datei-Verwaltung.
    /// </summary>
    /// <param name="info">Datei-Info, z. B. Dateiname oder Chunk-Name.</param>
    /// <param name="setreadonly">Setzt die Datei schreibgeschützt.</param>
    public void LoadFromFile(string info, bool setreadonly) => Saveable?.LoadFromFile(info, setreadonly, null);

    /// <summary>
    /// Wartet, bis laufende Speicher-/Lade-Operationen der Datei-Verwaltung
    /// abgeschlossen sind — für kritische Punkte und Testläufe.
    /// </summary>
    public void WaitDiskOperationFinished() => Saveable?.WaitDiskOperationFinished();

    /// <summary>
    /// Markiert den Stand als geändert; der nächste Speichervorgang schreibt —
    /// Delegation an die Datei-Verwaltung.
    /// </summary>
    public void MarkChanged() => Saveable?.MarkChanged();

    /// <summary>
    /// Info: TableScriptCommand.HasValueChangedScript kann schnell die Existenz Abgefragt werden
    /// </summary>
    /// <param name="notExistingValue">Der Wert, der zurückgebenen werden soll, wenn das Skript NICHT vorhanden ist</param>
    /// <returns></returns>
    public bool CanDoValueChangedScript(bool notExistingValue) => IsRowScriptPossible() && IsThisScriptOk(ScriptEventTypes.value_changed, notExistingValue);

    public string CheckScriptError() {
        foreach (var script in EventScript) {
            if (script.ErrorReason() is { Length: > 0 } error) { return $"{script.KeyName}: {error}"; }
        }
        return string.Empty;
    }

    /// <summary>
    /// Übernimmt den kompletten Tabellenstand aus der Quelltabelle: Spalten, die
    /// geladenen Zeilen, alle Kopf-Werte und die Änderungs-Historie. Das Nachladen
    /// der Zeilen der Quelle (LoadTableRows) obliegt dem Aufrufer.
    /// </summary>
    public string Update(IFragmentStoreable source, string comment) {
        if (IsDisposed) { return "Tabelle verworfen"; }
        if (source is not Table sourceTable) { return "Quelltyp ungültig"; }
        if (sourceTable.IsDisposed) { return "Quelltabelle verworfen"; }

        // Die Änderungs-Historie der Quelle vorab übernehmen: Der Basis-Snapshot
        // unten trägt sie, damit die Historie einen Neustart übersteht.
        Saveable?.AdoptUndos(sourceTable.Undos);

        var columnFehler = Column.Update(sourceTable.Column, comment);

        if (columnFehler is { Length: > 0 }) { return columnFehler; }

        var rowFehler = Row.Update(sourceTable.Row, comment);

        if (rowFehler is { Length: > 0 }) { return rowFehler; }

        Caption = sourceTable.Caption;
        GlobalShowPass = sourceTable.GlobalShowPass;
        // Gleiche Semantik wie das Fragment-Laden: Mit Passwort startet die Kopie gesperrt.
        Unlocked = GlobalShowPass is not { Length: > 0 };
        RowQuickInfo = sourceTable.RowQuickInfo;
        StandardFormulaFile = sourceTable.StandardFormulaFile;
        AssetFolder = sourceTable.AssetFolder;
        SymbolFolder = sourceTable.SymbolFolder;
        Tags = sourceTable.Tags;
        DictionaryWords = sourceTable.DictionaryWords;
        PermissionGroupsNewRow = sourceTable.PermissionGroupsNewRow;
        TableAdmin = sourceTable.TableAdmin;
        CliRights = sourceTable.CliRights;

        // Die bestehende Sortierdefinition behält ihre Instanz.
        if (SortDefinition.Update(sourceTable.SortDefinition, comment) is { Length: > 0 } sortFehler) { return sortFehler; }

        List<UniqueValueDefinition> uniqueCopies = [];

        if (sourceTable.UniqueValues is { Count: > 0 }) {
            foreach (var unique in sourceTable.UniqueValues) {
                // Die Spalten gehören zum Ziel, der Schlüssel der Definition bleibt erhalten.
                List<ColumnItem> uniqueColumns = [];

                foreach (var c in unique.KeyColumns) {
                    if (c.IsDisposed || Column[c.KeyName] is not { IsDisposed: false } cc) { return $"Spalte '{c.KeyName}' konnte nicht übernommen werden."; }
                    uniqueColumns.Add(cc);
                }

                uniqueCopies.Add(new UniqueValueDefinition(this, unique.KeyName, uniqueColumns));
            }
        }

        // Die Definitionen einzeln übernehmen.
        if (UniqueValues.Update(uniqueCopies, ChangeFlags.None, comment) is { Length: > 0 } uniqueFehler) { return uniqueFehler; }

        // Löschfilter immer an die eigenen Spalten binden.
        List<FilterItem> filterCopies = [];

        foreach (var sourceFilter in sourceTable.RowAutoDelete) {
            if (sourceFilter is not { IsDisposed: false }) { continue; }
            var column = sourceFilter.Column is { IsDisposed: false } sc ? Column[sc.KeyName] : null;
            if (sourceFilter.Column is not null && column is not { IsDisposed: false }) { return "Spalte eines Löschfilters konnte nicht übernommen werden."; }
            filterCopies.Add(new FilterItem(this, column, sourceFilter.FilterType, sourceFilter.SearchValue, sourceFilter.Origin));
        }

        if (RowAutoDelete.Update(filterCopies, ChangeFlags.None, comment) is { Length: > 0 } filterFehler) { return filterFehler; }

        // Bestehende Ansichten und ihre Referenzen auf die eigenen Spalten erhalten.
        List<ColumnViewCollection> viewsCopy = [];

        foreach (var view in sourceTable.ColumnArrangements) {
            if (view is { IsDisposed: false }) {
                viewsCopy.Add(new ColumnViewCollection(this, view));
            }
        }

        if (ColumnArrangements.Update(viewsCopy, ChangeFlags.None, comment) is { Length: > 0 } viewFehler) { return viewFehler; }

        // Die Sammlung übernimmt Skripte und geschützte Variablen in eigene Instanzen ohne Journal-Einträge.
        if (EventScript.Update(sourceTable.EventScript, ChangeFlags.None, comment) is { Length: > 0 } scriptFehler) { return scriptFehler; }

        // Die Skripte können sich geändert haben: Kopf-Caches und Zeilen-Prüfungen
        // neu bewerten (die stille Übernahme feuert keine Ereignisse).
        InvalidateHeadCaches();
        Row.InvalidateAllCheckData();

        // Eigene Variablen verhindern doppelte Journale und erhalten den Schreibschutz der Quelle.
        if (Variables.Update(sourceTable.Variables, comment) is { Length: > 0 } varFehler) { return varFehler; }

        // Metadaten direkt per Feldzuweisung übernehmen - die öffentlichen Setter
        // würden Fragment-Änderungen auslösen.
        _creator = sourceTable._creator;
        _createDate = sourceTable._createDate;
        EventScript.SetEventScriptVersion(sourceTable.EventScript.EventScriptVersion);
        _powerEditTime = sourceTable._powerEditTime;

        // Der stille Kopier-Stand erzeugt keine Journal-Sätze; nur ein neuer
        // Basis-Snapshot sichert alle übernommenen Felder dauerhaft auf der
        // Datei. Schlägt das Schreiben fehl, geht der Fehler an den Aufrufer.
        var basisFehler = Saveable?.RenewBaseSnapshot() ?? string.Empty;

        if (!string.IsNullOrEmpty(basisFehler)) { return "Übernehmen fehlgeschlagen: " + basisFehler; }

        Saveable?.ClearUndos();

        return string.Empty;
    }

    public VariableCollection CreateVariableCollection(RowItem? row, bool allReadOnly, bool tableHeadVariables, bool virtualcolumns, bool extendedVariable, IEnumerable<FilterItem>? filter, VariableCollection vars) {

        #region Variablen für Skript erstellen

        vars.EnsureCapacity(vars.Count + (row is { IsDisposed: false } ? Column.Count + 4 : 0) +
                            (tableHeadVariables ? Variables.Count : 0) + 15);

        if (row is { IsDisposed: false }) {
            foreach (var thisCol in Column) {
                if (RowItem.CellToVariable(vars, thisCol, row, allReadOnly, virtualcolumns) is { Collection: null } v) {
                    vars.Add(v, ChangeFlags.None);
                }
            }

            vars.Add(new RowScriptVariable("CurrentRow", row, true, "Die Zeile, mit der das Skript aufgerufen wurde."), ChangeFlags.None);
            vars.Add(new StringScriptVariable(KeyInputRowKey, row.KeyName, true, "Der interne Zeilenschlüssel der Zeile, mit der das Skript aufgerufen wurde."), ChangeFlags.None);
            vars.Add(new StringScriptVariable(KeyChunk, row.ChunkValue, true, "Der Chunk-Wert der Eingangszeile"), ChangeFlags.None);
        }

        if (filter is not null) {
            var num = 0;
            foreach (var thisFilter in filter) {
                vars.Add(new FilterScriptVariable($"FilterInput{num}", thisFilter, true, "Ein Eingangsfilter"), ChangeFlags.None);
                num++;
            }
        }

        if (tableHeadVariables) {
            foreach (var thisvar in Variables) {
                // Kopien behalten den Variablentyp. Die Übernahme ist noch keine Zuweisung des Skriptes.
                var v = ParseableItem.NewByTypeName<ScriptVariable>(thisvar.MyClassId);
                if (v is null) {
                    Develop.DebugPrint(nameof(CreateVariableCollection) + ": Typ " + thisvar.MyClassId + " konnte nicht erzeugt werden.");
                    continue;
                }
                v.KeyName = "TB_" + thisvar.KeyName;
                v.EventSuppressor.Suppress();
                try {
                    v.ReadOnly = false;
                    if (v.GetValueFrom(thisvar) is { Length: > 0 } error) { throw new InvalidOperationException(error); }
                } finally {
                    v.EventSuppressor.Resume();
                }
                v.Comment = "Tabellen-Kopf-Variable\r\n" + thisvar.Comment;
                vars.Add(v, ChangeFlags.None);
            }
        }

        if (!vars.Contains("Application")) { vars.Add(new StringScriptVariable("Application", Develop.AppName(), true, "Der Name der App, die gerade geöffnet ist."), ChangeFlags.None); }
        if (!vars.Contains("User")) { vars.Add(new StringScriptVariable("User", UserName, true, "ACHTUNG: Keinesfalls dürfen benutzerabhängig Werte verändert werden."), ChangeFlags.None); }
        if (!vars.Contains("UserGroup")) { vars.Add(new StringScriptVariable("UserGroup", UserGroup, true, "ACHTUNG: Keinesfalls dürfen gruppenabhängig Werte verändert werden."), ChangeFlags.None); }
        vars.Add(new BoolScriptVariable("Administrator", IsAdministrator(), true, "ACHTUNG: Keinesfalls dürfen gruppenabhängig Werte verändert werden.\r\nDiese Variable gibt zurück, ob der Benutzer Admin für diese Tabelle ist."), ChangeFlags.None);
        vars.Add(new StringScriptVariable("Tablename", KeyName, true, "Der aktuelle Tabellenname."), ChangeFlags.None);
        vars.Add(new TableScriptVariable("CurrentTable", this, true, "Die aktuelle Tabelle"), ChangeFlags.None);
        vars.Add(new BoolScriptVariable("ReadOnly", IsFreezed, true, "Ob die aktuelle Tabelle schreibgeschützt ist."), ChangeFlags.None);
        vars.Add(new DoubleScriptVariable("Rows", Row.Count, true, "Die Anzahl der Zeilen in der Tabelle"), ChangeFlags.None);
        vars.Add(new StringScriptVariable("StartTimeUTC", DateTime.UtcNow.ToString7(), true, "Die Uhrzeit, wann das Skript gestartet wurde."), ChangeFlags.None);
        if (!vars.Contains("RowEmpty")) { vars.Add(new RowScriptVariable("RowEmpty", null, true, "Dummy Zeile ohne Inhalt"), ChangeFlags.None); }

        if (Column.First is { IsDisposed: false } fc) {
            vars.Add(new StringScriptVariable("NameOfFirstColumn", fc.KeyName, true, "Der Name der ersten Spalte"), ChangeFlags.None);

            if (row is not null) {
                vars.Add(new StringScriptVariable("ValueOfFirstColumn", row.CellGetString(fc), true, "Der Wert der ersten Spalte der Zeile als String"), ChangeFlags.None);
                // Andere Row Felder siehe oben
            }
        }

        vars.Add(new StringScriptVariable("AssetFolder", AssetFolderWhole(), true, "Der Dateipfad, in dem zusätzliche Daten gespeichert werden."), ChangeFlags.None);
        vars.Add(new BoolScriptVariable(KeyExtendend, extendedVariable, true, "Marker, ob das Skript erweiterte Befehle und Laufzeiten akzeptiert."), ChangeFlags.None);
        vars.Add(new ListOfStringsScriptVariable("ErrorColumns", [], true, "Spalten, die mit SetError fehlerhaft gesetzt wurden."), ChangeFlags.None);

        if (virtualcolumns) {
            vars.Add(new StringScriptVariable("RowColor", string.Empty, false, "Die Zeilenfarbe\r\nMuss Werte im Format RGB oder ARGB enthalten.\r\nBeispiel: #ff0000 oder #ff120320"), ChangeFlags.None);
        }

        #endregion

        return vars;
    }

    /// <summary>
    /// AssetFolder/Tabellepfad mit Forms und abschließenden \
    /// </summary>
    public string DefaultFormulaPath() {
        return AssetFolderWhole() is { Length: > 0 } path ? path + "Forms\\" : string.Empty;
    }

    /// <summary>
    /// AssetFolder/Tabellepfad mit Layouts und abschließenden \
    /// </summary>
    public string DefaultLayoutPath() {
        return AssetFolderWhole() is { Length: > 0 } path ? path + "Layouts\\" : string.Empty;
    }

    /// <summary>
    /// Entfernt die Systemspalte SysRowSortIndex für die benutzerdefinierte Sortierung.
    /// Die Tabellensortierung kehrt zum Standardverhalten zurück.
    /// </summary>
    public void DisableCustomSort() {
        if (IsDisposed) { return; }
        if (Column.SysRowSortIndex is not { IsDisposed: false } sortCol) { return; }

        Column.Remove(sortCol);
        Repair();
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
        if (Saveable is not null) { return; }
        if (Column.SysRowSortIndex is { IsDisposed: false }) { return; }

        var r = SortDefinition.SortedRows(Row);

        Column.AddSystem(SystemColumnKeys.RowSortIndex);
        Repair();

        RenumberRows(r, "Benutzerdefinierte Sortierung aktiviert");
    }

    public void EnableScript() {
        // Changer gehört zum Pflicht-Set: Die Zeilenauswahl (IsMyRow) braucht ihn,
        // ohne die Spalte würde der Row-Manager keine Zeile mehr wählen.
        Column.AddSystem(SystemColumnKeys.RowState, SystemColumnKeys.DateChanged, SystemColumnKeys.Changer);
        Repair();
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

        //// Automatische Prozesse führen Skripte, deren geschätzte Dauer über der Toleranz liegt, erst gar nicht aus
        //if (produktivphase && script.StoppedTimeCount > 20 && script.AverageRunTime > Script.MaxDurationMs) {
        //    var reason2 = $"'{script.KeyName}' dauert voraussichtlich {script.AverageRunTime / 1000.0:N1} Sekunden.";
        //    return new ScriptEndedFeedback($"Automatische Prozesse aktuell nicht möglich: {reason2}", false, false, script.KeyName);
        //}

        f = IsGenericEditable(false);
        if (!string.IsNullOrEmpty(f)) { return new ScriptEndedFeedback($"Automatische Prozesse aktuell nicht möglich: {f}", false, false, script.KeyName); }

        if (!ignoreError && script.ErrorReason() is { Length: > 0 } error) { return new ScriptEndedFeedback($"Das Skript ist fehlerhaft: {error}", false, true, script.KeyName); }

        var text = script.Script;
        var name = script.KeyName;
        var readOnly = script.ValuesReadOnly;
        var needRow = script.NeedRow;
        var trigger = script.EventTypes;
        var virtualColumns = script.VirtalColumns;
        bool ScriptChanged() => script.IsDisposed || script.Script != text || script.KeyName != name || script.EventTypes != trigger ||
                                script.ValuesReadOnly != readOnly || script.NeedRow != needRow;
        if (needRow && row is null) { return new ScriptEndedFeedback("Zeilenskript aber keine Zeile angekommen.", false, false, script.KeyName); }
        if (!needRow) { row = null; }

        if (!ignoreError && row is not null && RowCollection.TryGetFailedReason(row, out var reason)) {
            return new ScriptEndedFeedback($"Das Skript konnte die Zeile nicht durchrechnen: {reason}", false, false, script.KeyName);
        }

        if (produktivphase) {
            extended = extended || !script.MayAffectUser;
        }

        var isNewId = false;
        var scriptThreadId = string.Empty;
        if (!readOnly) {
            scriptThreadId = Environment.CurrentManagedThreadId.ToString10();
            WaitScriptsDone();

            lock (ExecutingScriptThreadsLock) {
                if (!ExecutingScriptThreadsAnyTable.Contains(scriptThreadId)) {
                    ExecutingScriptThreadsAnyTable.Add(scriptThreadId);
                    isNewId = true;
                }
            }
        }

        try {
            var startValues = row is { IsDisposed: false } && (!readOnly || virtualColumns) ? row.CellStartValues() : [];
            Dictionary<string, string>? headStartValues = null;
            if (tableHeadVariables && produktivphase && !readOnly && Variables.Count > 0) {
                headStartValues = new Dictionary<string, string>(Variables.Count, StringComparer.OrdinalIgnoreCase);
                foreach (var v in Variables) { headStartValues.Add(v.KeyName, v.ValueForReplace); }
            }
            object addinfo = this;

            if (row is { IsDisposed: false }) { addinfo = row; }

            var vars = CreateVariableCollection(row, readOnly, tableHeadVariables, virtualColumns, extended, null, []);
            AddAttributes(vars, args);

            if (additionalVariables is { Count: > 0 } av) {
                foreach (var v in av) { vars.Add(v, ChangeFlags.None); }
            }

            // Nur bei Skripten, die von außerhalb angestoßen werden können (Benutzergruppen vorhanden):
            // Erfolgsmeldung, die nach dem Skript statt der Standardmeldung angezeigt wird.
            if (script.UserGroups.Count > 0) {
                vars.Add(new StringScriptVariable(KeyShortSuccessMessage, string.Empty, false, "Kann im Skript gesetzt werden, um die Erfolgsmeldung zu beeinflussen.\r\nBis drei Wörter: Anzeige als QuickNote am Mauszeiger.\r\nLängere Texte: Anzeige in einer MessageBox."), ChangeFlags.None);
            }

            var level = script.AllowedMethodsMaxLevel(extended);
            var meth = GetAllowedMethods(level, virtualColumns);

            #region Diagnose-Variablen bei Skript-Fehlern

            var varCount = vars.Count;
            vars.Add(new DoubleScriptVariable("AvailableMethodCount", meth.Count, true, "Anzahl der verfügbaren Methoden. Diagnose-Variable bei Skript-Fehlern, um zu prüfen, ob alles richtig geladen wurde."), ChangeFlags.None);
            vars.Add(new DoubleScriptVariable("AvailableVariableCount", varCount, true, "Anzahl der verfügbaren Variablen. Diagnose-Variable bei Skript-Fehlern, um zu prüfen, ob alles richtig geladen wurde."), ChangeFlags.None);

            #endregion

            #region Script ausführen

            var ki = Caption;

            if (row is { IsDisposed: false }) { ki = ki + "\\" + row.CellFirstString(); }

            var scp = new ScriptProperties(name, meth, produktivphase, script.Attributes(), addinfo, name, ki);

            if (ScriptChanged()) { return new ScriptEndedFeedback("Das Skript wurde vor der Ausführung geändert.", false, false, name); }
            var subname = $"{Caption}/{name}";
            AbortReason abr = extended ? ExternalAbortScriptReasonExtended : ExternalAbortScriptReason;
            var timew = Stopwatch.StartNew();
            var normalized = script.NormalizedText(text);
            var scf = normalized.IsFailed
                ? new ScriptEndedFeedback(normalized.FailedReason, false, true, subname)
                : Script.Parse(vars, scp, normalized.Value as string ?? string.Empty, 0, subname, abr);

            #endregion

            #region Fehlerprüfungen

            if (ScriptChanged()) {
                return new ScriptEndedFeedback("Das Skript wurde während der Ausführung geändert.", false, false, script.KeyName);
            }
            UpdateScript(script, scf, scp.DebugOutput, timew, row, extended, produktivphase, ignoreError, scp.InvalidierteZeilen);

            if (scf.Failed) {
                return scf;
            }

            if (row is not null && !readOnly) {
                if (row.IsDisposed) { return new ScriptEndedFeedback("Die geprüfte Zeile wurde verworfen", false, false, script.KeyName); }
                if (Column.SysRowChangeDate is null) { return new ScriptEndedFeedback("Zeilen können nur geprüft werden, wenn Änderungen der Zeile geloggt werden.", false, false, script.KeyName); }
                if (row.FirstChangedCell(startValues) is not null) {
                    return new ScriptEndedFeedback("Zeile wurde während des Skriptes verändert.", false, false, script.KeyName);
                }
            }

            #endregion

            var wb = WriteBackVariables(row, vars, virtualColumns, headStartValues, script.KeyName, produktivphase && !readOnly, startValues);
            if (wb is { Length: > 0 }) { return new ScriptEndedFeedback(wb, false, false, script.KeyName); }

            //  Erfolgreicher Abschluss
            // Vor dem Count-Check entfernen, damit die Prüfung korrekt ist.
            // isNewId zurücksetzen, damit das finally das Remove nicht wiederholt.
            if (isNewId) {
                lock (ExecutingScriptThreadsLock) { ExecutingScriptThreadsAnyTable.Remove(scriptThreadId); }
                isNewId = false;
            }

            if (!produktivphase) { return scf; }

            bool keineThreads;

            lock (ExecutingScriptThreadsLock) {
                keineThreads = ExecutingScriptThreadsAnyTable.Count == 0;
            }

            if (keineThreads) {
                // Automatischer Nachlauf: Zu lang laufende Extended-Skripte bleiben Wiedervorlage (Benutzeraktion oder oldestToo erledigt sie)
                RowCollection.InvalidatedRowsManager.DoAllInvalidatedRows(row, false, null);
            }

            return scf;
        } catch (Exception ex) {
            Develop.AbortAppIfStackOverflow();
            Develop.DebugPrint("Skript-Ausführungsfehler: ", ex);
            return new ScriptEndedFeedback("Unerwarteter Fehler: " + ex.Message, false, false, script.KeyName);
        } finally {
            if (isNewId) {
                lock (ExecutingScriptThreadsLock) { ExecutingScriptThreadsAnyTable.Remove(scriptThreadId); }
            }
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
            var count = EventScript.CountFor(ev, out script);

            if (count > 1) {
                var namen = string.Join(", ", EventScript.Get(ev).Select(s => s.KeyName));
                return new ScriptEndedFeedback($"Skript '{namen}' defekt", false, false, namen);
            }

            Develop.Message(ErrorType.DevelopInfo, this, ImageCode.Tabelle, $"Ereignis ausgelöst: {eventname}");

            if (count == 0) {
                var vars = CreateVariableCollection(row, true, tbHeadVariables, true, false, null, []);
                return new ScriptEndedFeedback(vars, string.Empty);
            }
        } else {
            script = EventScript.GetByKey(scriptname);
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

    private IReadOnlyCollection<ScriptCommand> GetAllowedMethods(ScriptCommandType level, bool virtualColumns) {
        var methods = ScriptCommand.AllMethods.Instances;
        lock (_allowedMethods) {
            if (!ReferenceEquals(_availableMethods, methods)) {
                _allowedMethods.Clear();
                _availableMethods = methods;
            }

            var key = (level, virtualColumns);
            if (_allowedMethods.TryGetValue(key, out var cached)) { return cached; }

            var allowed = ScriptCommand.GetMethods(level);
            if (virtualColumns) {
                allowed.Add(SetErrorScriptCommand.Method);
                foreach (var method in methods) {
                    if (method.Command != "getnote") { continue; }
                    allowed.Add(method);
                    break;
                }
            }

            return _allowedMethods[key] = allowed.ToImmutableArray();
        }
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
    /// Der Freeze-Grund wird tabellenseitig gehalten; Schreibschutz und das
    /// Schließen der Schreib-Handles übernimmt die Datei-Verwaltung.
    /// </summary>
    /// <param name="reason"></param>
    public  void Freeze(string reason) {
        if (string.IsNullOrEmpty(reason)) { reason = "Eingefroren"; }

        if (!IsFreezed) {
            Develop.Message(ErrorType.Info, this, ImageCode.Tabelle, $"Tabelle {KeyName} wird eingefroren: {reason}");
        }

        Saveable?.SetReadOnly();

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
        if (path.Length == 0) { return string.Empty; }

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

            case TableFragmentType.RowAutoDelete:
                return FilterCollection.GetNameOf(path[1..]);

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
        if (IsCli()) { return false; } // Die CLI ist nie Tabellen-Administrator
        if (string.Equals(UserGroup, Administrator, StringComparison.OrdinalIgnoreCase)) { return true; }
        if (_tableAdmin.Count == 0) { return false; }
        if (_tableAdmin.Contains(Everybody, StringComparer.OrdinalIgnoreCase)) { return true; }
        if (!string.IsNullOrEmpty(UserName) && _tableAdmin.Contains("#User: " + UserName, StringComparer.OrdinalIgnoreCase)) { return true; }
        return !string.IsNullOrEmpty(UserGroup) && _tableAdmin.Contains(UserGroup, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Überprüft, ob ein generelles Bearbeiten eine Wertes möglich ist.
    /// Dieser Wert kann sich im Laufe der Ausführung ändern. (z.B. wenn eine Tabelle komplett geladen wurde)
    /// Zusätzlich laufen die dateirelevanten Abfragen der Datei-Verwaltung.
    /// </summary>
    public string IsGenericEditable(bool isloading) {
        if (IsDisposed) { return "Tabelle verworfen."; }
        if (IsFreezed) { return $"Tabelle eingefroren: {FreezedReason}"; }
        // Die Zustands- und Versions-Abfragen laufen zentral über die Datei-Verwaltung (EditableError).
        return Saveable?.EditableError(isloading) ?? string.Empty;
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

        return IsCellEditable(fc, null, chunkValue ?? string.Empty, true);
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
        var count = EventScript.CountFor(type, out var script);
        return count == 0 ? notExistingValue : count == 1 && script is not null && script.IsOk();
    }

    /// <summary>
    /// Prüft, ob der Wert des Datenbereichs editierbar ist — die
    /// dateirelevanten Abfragen laufen über die Datei-Verwaltung.
    /// </summary>
    public string IsValueEditable(string? chunkValue) {
        var f = IsGenericEditable(false);
        if (!string.IsNullOrEmpty(f)) { return f; }

        return Saveable?.IsEditable(chunkValue ?? string.Empty) ?? string.Empty;
    }

    /// <summary>
    /// Bereitet die Bearbeitung des Chunks des Chunk-Werts vor: Edit-Sperre
    /// prüfen, nachladen und per Claim fremde Instanzen ab Bearbeitungsbeginn
    /// sperren.
    /// </summary>
    public string PrepareEdit(string chunkValue) => Saveable?.PrepareEdit(chunkValue) ?? string.Empty;

    /// <summary>
    /// True, wenn diese Instanz Schreibrechte am Chunk des Chunk-Werts hält
    /// (gecachter Stand erfolgreicher Anforderungen; Ablauf nach EditLockSeconds).
    /// Ohne Chunk-Wert gibt es keine Sperre. Die Zeilenprüfung greift nur auf den
    /// Cache zu, nie aufs Laufwerk.
    /// </summary>
    internal bool HasChunkWriteRights(string chunkValue) {
        if (chunkValue is not { Length: > 0 }) { return true; }

        return _chunkWriteRights.TryGetValue(IHasChunkValueExtension.ChunkId(chunkValue), out var eintrag) && DateTime.UtcNow < eintrag.ValidUntil;
    }

    /// <summary>
    /// Fordert für den Chunk des Chunk-Werts Schreibrechte an — bei Chunk ist der
    /// Master der, der die Schreibrechte hält. Misslingt es (fremde frische
    /// Sperre, Ladefehler), wird frühestens nach ChunkWriteRightsRetrySeconds
    /// erneut versucht.
    /// </summary>
    private void RequestChunkWriteRights(string chunkValue) {
        var jetzt = DateTime.UtcNow;
        var chunkId = IHasChunkValueExtension.ChunkId(chunkValue);

        if (_chunkWriteRights.TryGetValue(chunkId, out var eintrag) && (jetzt < eintrag.ValidUntil || jetzt < eintrag.NextTryUtc)) { return; }

        // PrepareEdit prüft die Edit-Sperre selbst: Nur wenn die erlaubte Zeit es zulässt, wird beansprucht.
        if (PrepareEdit(chunkValue) is { Length: > 0 }) {
            _chunkWriteRights[chunkId] = (DateTime.MinValue, jetzt.AddSeconds(ChunkWriteRightsRetrySeconds));
            return;
        }

        _chunkWriteRights[chunkId] = (jetzt.AddSeconds(SaveableFile.EditLockSeconds), DateTime.MinValue);
    }

    /// <summary>
    /// Prüft, ob diese Instanz der registrierte Master der Tabelle ist; die
    /// Registrierung führt die Datei-Verwaltung (Meister-Anspruch im Journal).
    /// Der Anspruch muss mindestens <paramref name="ranges"/> Minuten alt sein (Propagations-Schutz),
    /// und älter als <paramref name="rangee"/> Minuten zählt er als abgelaufen.
    /// Nur bei frischem Datenstand der Datei-Verwaltung.
    /// </summary>
    /// <param name="ranges">Mindestalter des Master-Anspruchs in Minuten, ab dem er vertraut wird.</param>
    /// <param name="rangee">Maximalalter des Master-Anspruchs in Minuten, bis dem er gilt.</param>
    public bool AmITemporaryMaster(int ranges, int rangee) {
        if (Saveable is not { } saveable) { return true; } // Dummy-Tabellen ohne Datei-Verwaltung
        if (!saveable.IsMaster || !saveable.AmITemporaryMaster()) { return false; }
        if (!string.IsNullOrEmpty(IsGenericEditable(false))) { return false; }

        var mins = DateTime.UtcNow.Subtract(saveable.MasterSinceUtc).TotalMinutes;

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
        if (AmITemporaryMaster(MasterBlockedMin, MasterBlockedMax)) { return; }
        if (!NewMasterPossible()) { return; }
        MasterMe();
    }

    public void UnMasterMe() {
        Develop.EndLog($"UnMasterMe '{KeyName}': START");
        Saveable?.UnMasterMe();
        Develop.EndLog($"UnMasterMe '{KeyName}': ENDE");
    }

    /// <summary>
    /// Lädt Zeilen der Tabelle nach. Je nach Tabellentyp werden andere Funktionen unterstützt
    /// </summary>
    /// <param name="oldest">True wird versucht, die ältesten Zeilen zu laden. Im normalfall langsamer, das Stände verglichen werden müssen</param>
    /// <param name="count">Die Mindestanzahl der Zeilen zum laden. -1 für alle</param>
    /// <returns></returns>
    public  bool LoadTableRows(bool oldest, int count) => Saveable?.EnsureDataLoaded(oldest, count) ?? true;

    /// <summary>
    /// Setzt die Instanz als Master, sofern die Daten der Datei-Verwaltung aktuell genug sind;
    /// die Verwaltung trägt den Master-Stempel als allgemeine Sätze ins Journal.
    /// </summary>
    public void MasterMe() {
        if (Saveable is { } saveable) {
            if (!saveable.DataFreshEnough) { return; }

            saveable.MasterMe();
        }

        RowCollection.WaitDelay = 0;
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
    /// Die Kette arbeitet nur auf geladenen Zeilen: Bei aktiver Chunk-Spalte tragen
    /// Zeilen in noch nicht geladenen Chunks bis zu deren Nachladen die alten Nummern.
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
        // Die Rückungen sind Folgeschreibzugriffe des eigenen Schreibzugriffs:
        // ChangeFlags.None hält sie ohne Journal und ohne erneute Kette.
        toShift.Sort((x, y) => shiftUp ? y.Value.CompareTo(x.Value) : x.Value.CompareTo(y.Value));

        foreach (var (r, v) in toShift) {
            _ = r.CellSet(sortCol, shiftUp ? v + 1 : v - 1, reason, ChangeFlags.None);
        }
    }

    public void OnCanDoScript(CanDoScriptEventArgs e) {
        if (IsDisposed || IsInitializing) { return; }
        CanDoScript?.Invoke(this, e);
    }

    public void OnInvalidateView() {
        if (IsDisposed || IsInitializing) { return; }
        InvalidateView?.Invoke(this, System.EventArgs.Empty);
    }

    public void OnScriptChanged() {
        if (IsDisposed || IsInitializing) { return; }
        ScriptChanged?.Invoke(this, System.EventArgs.Empty);
    }

    public void OnViewChanged() {
        if (IsDisposed || IsInitializing) { return; }
        ViewChanged?.Invoke(this, System.EventArgs.Empty);
    }

    public void Optimize() {
        if (IsDisposed) { return; }
        if (Row.Count < 5) { return; }

        foreach (var thisColumn in Column) {
            thisColumn.Optimize();

            if (thisColumn.RelationType == RelationType.None) {
                var x = thisColumn.Contents();
                if (x.Count == 0) {
                    Column.Remove(thisColumn);
                    Optimize();
                    return;
                }
            }
        }
    }
    public bool PermissionCheck(IList<string>? allowed, RowItem? row, bool adminValue) {
        try {
            // Die CLI braucht PowerEdit für Chunk-Filter. Die Spaltenfreigaben gelten weiterhin.
            if (IsAdministrator() || (PowerEdit && !IsCli())) { return adminValue; }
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
        var snapshot = AllInstances();
        foreach (var tb in snapshot) {
            if (tb is { IsDisposed: false } && (tb.Saveable?.MainLoadDone ?? true)) {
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

    /// <summary>
    /// Setzt den LastUsed-Stempel des Datenbereichs — Delegation an die Datei-Verwaltung.
    /// </summary>
    public  void TouchChunk(string chunkValue) => Saveable?.TouchChunk(chunkValue);

    /// <summary>
    /// Verteilt alle Zeilen nach einer Änderung der Chunk-Spalte neu: den
    /// Chunk-Pfad an die neue Lage anpassen und die alte Verteilung räumen —
    /// der nächste Speichervorgang schreibt den angepassten Stand.
    /// Vor dem ersten Laden (Anlagen-/Kopier-Kontext) entfällt die Reorganisation:
    /// Es gibt keinen etablierten Chunk-Stand, der zu räumen wäre, und der erste
    /// Save verteilt die Zeilen selbst. Ohne die Sperre würde die Spalten-Übernahme
    /// beim Kopieren einer Quelltabelle alle Chunk-Ordner nachladen und räumen.
    /// Liefert leer bei Erfolg, sonst den Abbruch-Grund.
    /// </summary>
    public string ReorganizeChunks() {
        SyncChunkPath(false);

        if (Saveable is not { } saveable || !saveable.MainLoadDone) { return string.Empty; }

        // Vor dem Neuverteilen alle bis jetzt sichtbaren Journaländerungen übernehmen.
        if (!saveable.Refresh(false)) { return "Vor der Neuverteilung konnten nicht alle Änderungen eingelesen werden."; }
        return saveable.Reorganize();
    }

    /// <summary>
    /// Gleicht den Chunk-Pfad der Datei-Verwaltung an die Chunk-Spalte an: Nur
    /// mit gesetzter Chunk-Spalte werden die Zeilen je Chunk-Wert verteilt;
    /// ohne Chunk-Spalte speichert die Verwaltung alles im Kopf-Fragment.
    /// </summary>
    /// <param name="reorganizeOnChange">True: bei einem Pfad-Wechsel sofort
    /// reorganisieren (Chunk-Ordner räumen; die Zeilen liegen zuvor vollständig
    /// im Speicher); False: nur den Pfad setzen.</param>
    private void SyncChunkPath(bool reorganizeOnChange) {
        if (IsDisposed || Saveable is not { } saveable) { return; }

        Column.GetSystems();

        List<byte> path = Column.ChunkValueColumn is { IsDisposed: false }
            ? [(byte)TableFragmentType.Rows]
            : [];

        // Der Pfad ist nur leer oder genau [Rows]; eine Änderung zeigt sich
        // an der Länge bzw. dem einzigen Wert.
        var changed = saveable.ChunkPath.Count != path.Count
            || (path.Count == 1 && saveable.ChunkPath[0] != path[0]);

        if (!changed) { return; }

        saveable.ChunkPath = path;

        if (reorganizeOnChange && saveable.Reorganize() is { Length: > 0 } error) { Freeze(error); }
    }

    /// <summary>
    /// Wählt die Chunk-Spalte zweistufig: Die bisherige Chunk-Spalte wird
    /// zuerst auf 'Ohne' gesetzt, wodurch die Chunks aufgelöst und aufgeräumt
    /// werden. Erst danach wird die neue Chunk-Spalte gewählt und die Zeilen
    /// neu verteilt.
    /// </summary>
    public string SetChunkColumn(ColumnItem? column) {
        if (IsGenericEditable(false) is { Length: > 0 } error) { return error; }
        if (Saveable is null || ReferenceEquals(column, Column.ChunkValueColumn)) { return string.Empty; }
        if (column is not null && (column.IsDisposed || column.Table != this || !ReferenceEquals(Column[column.KeyName], column))) {
            return "Die gewählte Chunk-Spalte ist nicht mehr verfügbar.";
        }

        if (Saveable.MainLoadDone && Saveable.CheckChunkLocks(false) is { Length: > 0 } conflict) { return conflict; }
        if (Column.ChunkValueColumn is { IsDisposed: false } old) {
            old.Value_for_Chunk = ChunkType.None;
            if (IsFreezed) { return FreezedReason; }
        }

        if (column is not null) {
            if (IsDisposed || ReadOnly || column.IsDisposed || !ReferenceEquals(Column[column.KeyName], column)) {
                return "Die gewählte Chunk-Spalte ist nicht mehr verfügbar.";
            }
            column.Value_for_Chunk = ChunkType.ByName;
            if (IsFreezed) { return FreezedReason; }
        }

        Repair();
        return ReferenceEquals(column, Column.ChunkValueColumn) ? string.Empty : "Die Chunk-Spalte wurde nicht übernommen.";
    }

    /// <summary>
    /// Stellt die Konsistenz der Tabelle her: Spalten, Zeilen, Sortierung,
    /// Unique-Values, Berechtigungen, Skripte und Spaltenanordnungen.
    /// </summary>
    public  void Repair() {
        if (!string.IsNullOrEmpty(IsGenericEditable(false))) { return; }

        lock (EventSuppressor) {
            // Reparaturen sind keine Benutzer-Änderungen: Sie dürfen weder Undo-Journal-
            // Einträge erzeugen noch als Änderung beim Nachspielen fremder Journale landen.
            BeginInit();
            try {
                Column.Repair();

                Row.Repair();

                SortDefinition.Repair();

                UniqueValues.Repair();

                // UniqueValueDefinitions ohne Spalten entfernen
                if (UniqueValues.Any(uv => uv.KeyColumns.Count == 0)) {
                    _ = UniqueValues.Update(UniqueValues.Where(uv => uv.KeyColumns.Count > 0).ToList(), ChangeFlags.None, "Update aus Tabellen-Reparatur");
                }

                PermissionGroupsNewRow = RepairUserGroups(PermissionGroupsNewRow).AsReadOnly();
                TableAdmin = RepairUserGroups(TableAdmin).AsReadOnly();

                // Bei gleichnamigen Skripten das mit dem weniger Inhalt verwerfen
                if (EventScript.GroupBy(s => s.KeyName, StringComparer.OrdinalIgnoreCase).Any(g => g.Count() > 1)) {
                    var deduplicated = EventScript
                        .GroupBy(s => s.KeyName, StringComparer.OrdinalIgnoreCase)
                        .Select(g => g.OrderByDescending(s => s.Script.Length).First())
                        .ToList();
                    deduplicated.Sort();
                    _ = EventScript.Update(deduplicated, ChangeFlags.None, "Update aus Tabellen-Reparatur");
                    InvalidateHeadCaches();
                }

                // Spaltenanordnungen reparieren: mindestens zwei Ansichten sicherstellen,
                // verwaiste Einträge entfernen, Ansicht 0 ausschließlich echte Spalten.
                ColumnArrangements.Repair();

                // Symbol-Pfade für QuickImage neu registrieren; der Guard oben stellt sicher,
                // dass erst nach dem kompletten Laden registriert wird.
                GetSymbolFolder();
            } finally {
                EndInit();
            }
        }
    }

    /// <summary>
    /// Frischt nach einem abgeschlossenen Bulk-Vorgang (Import, Kopieren, Sammel-Reparatur)
    /// die Ansichten einmalig auf: Loaded signalisiert den Daten-Reload (FilterCollection
    /// und TableView bauen ihre Row-Sets neu auf), ViewChanged übernimmt Arrangement-
    /// Änderungen, InvalidateView löst den Repaint aus. Ersatz für die gebündelten
    /// Einzel-Events, die Bulk-Vorgänge über ChangeFlags.None unterdrücken.
    /// </summary>
    public void ReloadViews() {
        if (IsDisposed) { return; }
        OnLoaded(false, false);
        OnViewChanged();
        OnInvalidateView();
    }

    /// <summary>
    /// Liefert die nicht-disposed Zeilen dieser Tabelle in der Reihenfolge,
    /// in der sie gespeichert werden sollen — gemäß Sortier-Definition;
    /// deren CompareKey endet stets aufsteigend im RowItem.KeyName.
    /// </summary>
    /// <returns>Eine neue, sortierte Liste aller nicht-disposed Zeilen.</returns>
    public List<RowItem> RowsInSaveOrder() {
        if (IsDisposed) { return []; }

        var rows = Row.Where(r => !r.IsDisposed).ToList();

        return SortDefinition.SortedRows(rows);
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

        if (Saveable is { } saveable && !string.IsNullOrEmpty(saveable.Filename) && !string.IsNullOrEmpty(_symbolFolder)) {
            var t = (saveable.Filename.FilePath() + _symbolFolder + "\\").NormalizePath();
            if (t.IsValidFilePath()) {
                _symbolFolderTemp = t;
                return t;
            }
        }

        _symbolFolderTemp = string.Empty;
        return string.Empty;
    }

    public override string ToString() => IsDisposed ? string.Empty : base.ToString() + " " + KeyName;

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

                    // Der Laufzeit-Stand trägt nur Werte und Kommentare; der gespeicherte
                    // Schreibschutz der Variablen bleibt erhalten, sonst verliert jede
                    // fehlgeschlagene Zeile den ReadOnly-Stand der Skript-Variablen.
                    if (scf.Variables is { Count: > 0 } laufVariablen) {
                        foreach (var gespeichert in script.SavedVariables) {
                            if (laufVariablen.GetByKey(gespeichert.KeyName) is { IsDisposed: false } lauf) { lauf.ReadOnly = gespeichert.ReadOnly; }
                        }
                    }

                    savedVariables = scf.Variables?.ToList();
                }
            }
        } else {
            // Auch ein erfolgreicher Lauf räumt einen gespeicherten FailedReason
            // absichtlich nicht weg: Das Skript bleibt gesperrt, bis ein Admin die
            // Fehlerquelle geprüft und freigegeben hat.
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
            if (IsValueEditable(string.Empty) is { Length: > 0 }) { return; }

            // Variablen dürfen nur in Kombination mit einem geänderten FailedReason gespeichert werden
            script.FailedReason = failed;

            if (!string.IsNullOrEmpty(failed)) {
                // Mit UserCommand: die Variablen müssen die Datei erreichen —
                // eine stille Übernahme würde beim Neustart weg sein.
                _ = script.SavedVariables.Update(savedVariables ?? [], ChangeFlags.UserCommand, "Update aus Skript-Rückschreiben");
            }

            script.StoppedTimeCount = runTimeCount;
            script.AverageRunTime = avgRunTime;
            script.AverageInvalidatedRows = avgRows;
        }
    }

    /// <summary>
    /// Schreibt Skript-Variablen in Zeile und Kopf zurück.
    /// Bricht bei konkurrierenden Änderungen oder Schreibfehlern ab.
    /// </summary>
    public string WriteBackVariables(RowItem? row, VariableCollection vars, bool virtualcolumns, Dictionary<string, string>? headStartValues, string comment, bool doWriteBack, Dictionary<ColumnItem, string> startValues) {
        if ((doWriteBack || virtualcolumns) && row is not null && (row.IsDisposed || row.Table != this)) { return "Zeile verworfen."; }
        (string? Chunk, DateTime Until) prepared = default;
        if (doWriteBack) {
            if (headStartValues is not null && VariableCollection.Combine(Variables, vars, "TB_", headStartValues, false) is { Length: > 0 } conflict) { return conflict; }
            if (row is { IsDisposed: false }) {
                foreach (var thisCol in Column) {
                    if (row.VariableToCell(thisCol, vars, comment, startValues, ref prepared) is { Length: > 0 } error) { return error; }
                }
            }
            if (headStartValues is not null) {
                // Nur die geänderten Werte melden. Die registrierten Variablen behalten ihre Sammlung.
                lock (EventSuppressor) {
                    if (IsDisposed || IsDataReloading || IsInitializing || IsFreezed || ReadOnly) { return "Tabellenvariablen sind nicht bearbeitbar."; }
                    var error = VariableCollection.Combine(Variables, vars, "TB_", headStartValues, true);
                    return IsFreezed ? FreezedReason : error;
                }
            }
        }

        if (virtualcolumns && !doWriteBack) {
            if (row is { IsDisposed: false } ro) {
                foreach (var thisCol in Column) {
                    if (!thisCol.SaveContent) {
                        if (ro.VariableToCell(thisCol, vars, comment, startValues, ref prepared) is { Length: > 0 } error) { return error; }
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
    /// Setzt die abgeleiteten Kopf-Caches (Skript-Merker) zurück und meldet neue
    /// Sortier-Parameter. Wird nach dem granularen Einspielen von Fragment-Zeilen
    /// benötigt, da diese die Blobs umgehen, die die Caches normalerweise invalidieren.
    /// </summary>
    internal void InvalidateHeadCaches() {
        EventScript.InvalidateScriptCache();
        _hasValueChangedScript = null;
        _mayAffectUser = null;
        _changesRowColor = null;
        OnSortParameterChanged();
    }

    internal void OnCellValueChanged(ColumnItem column, RowItem rowItem, string previewsValue, string currentValue) {
        if (IsDisposed) { return; }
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
        // Reparatur passiert verzögert beim Anzeigen der Zeile in einer TableView (RepairLinkedCellIfDue).
        rowItem.LastLinkedCellCheck = DateTime.UtcNow.Subtract(new TimeSpan(0, 0, 5));
        CellValueChanged?.Invoke(this, new CellEventArgs(column, rowItem));
    }

    private  void Checker_Tick(object? state) {
        // Eine unbehandelte Exception im Timer-Callback würde den Prozess beenden.
        try {
            if (Ending || (Develop.AllReadOnly && IsCli())) { return; }

            // Script-Läufe pausieren, solange eine Tabelle lädt/speichert und 30 Sekunden danach.
            if (SaveableFile.AnyLoadSaveActiveOrRecent()) { return; }

            // Grundlegende Überprüfungen
            if (!string.IsNullOrEmpty(IsGenericEditable(false))) { return; }

            // Gechunkte Tabelle: Scheitert die Zeilenberechnung an fehlenden
            // Chunk-Schreibrechten, wird genau ein Chunk je Tick angefordert —
            // die Edit-Sperre (PrepareEdit) entscheidet über die erlaubte Zeit.
            if (Row.ChunkNeedingWriteRights is { Length: > 0 } chunkWert) { RequestChunkWriteRights(chunkWert); }

            // Script-Überprüfung
            var e = new CanDoScriptEventArgs(ScriptEventTypes.value_changed, false);
            OnCanDoScript(e);
            if (!e.Cancel) { RowCollection.ExecuteValueChangedEvent(); }
        } catch (Exception ex) {
            Develop.DebugPrint("Checker_Tick: ", ex);
        }
    }

    internal void CreateWatcher() {
        _checker?.Dispose();
        _checker = null;

        if (string.IsNullOrEmpty(IsGenericEditable(true))) {
            _checker = new Timer(Checker_Tick);
            _checker.Change(2000, 2000);
        }
    }

    private void Dispose(bool disposing) {
        if (disposing && !IsDisposed) { Saveable?.WaitDiskOperationFinished(); }
        if (Interlocked.CompareExchange(ref _isDisposedFlag, 1, 0) != 0) { return; }

        if (disposing) {
            // Timer zuerst stoppen: Jeder spätere Fehler darf den 2-Sekunden-Tick
            // nicht mehr auf die halb-verworfene Tabelle loslassen.
            _checker?.Dispose();
            _checker = null;

            if (Saveable is { } saveable) {
                // Die Datei-Verwaltung beenden, bevor ihre Daten freigegeben werden.
                saveable.Loading -= SaveableLoading;
                saveable.Loaded -= SaveableLoaded;
                saveable.InvalidateView -= SaveableInvalidateView;
                saveable.RefreshDataSystems -= SaveableRefreshDataSystems;
                saveable.Freeze -= SaveableFreeze;
                saveable.Dispose();
            }

            LiveInstances.TryRemove(new KeyValuePair<string, Table>(KeyName, this));

            try {
                OnDisposed();
                UnregisterEvents();

                // Dann Collections disposen
                Column.Dispose();
                Row.Dispose();
                Cell.Dispose();

                // Listen leeren
                _ = EventScript.Update([], ChangeFlags.None, "Update im Dispose");
                _ = UniqueValues.Update([], ChangeFlags.None, "Update im Dispose");
                _tableAdmin.Clear();
                _cliRights.Clear();
                _permissionGroupsNewRow.Clear();
                _tags.Clear();
                _dictionaryWords.Clear();
                DictionaryWordSet = FrozenSet<string>.Empty;
            } catch (Exception ex) {
                Develop.DebugPrint(ErrorType.Error, "Fehler beim Dispose von " + KeyName, ex);
            }

            // Fragment-Bubbling und Suppress-Kaskade der Kinder abmelden
            this.Unregister(Variables);
            this.Unregister(EventScript);
            this.Unregister(UniqueValues);
            this.Unregister(RowAutoDelete);
            this.Unregister(Column);
            this.Unregister(Row);
            this.Unregister(SortDefinition);
            this.Unregister(ColumnArrangements);


        }
    }

    #region Datei-Verwaltung verdrahten

    /// <summary>
    /// Meldet den Beginn eines Ladevorgangs der Datei-Verwaltung.
    /// </summary>
    private void SaveableLoading(object? sender, System.EventArgs e) => OnLoading();

    /// <summary>
    /// Meldet den Abschluss eines Ladevorgangs: Die Tabelle führt ihre
    /// Nacharbeiten aus (Repair) und startet beim Erstladen ihren eigenen
    /// Watcher (Skript-Tick).
    /// </summary>
    private void SaveableLoaded(object? sender, SaveableFileLoadedEventArgs e) {
        // Erstladen = die Tabelle selbst wurde deserialisiert, also Kopf betroffen;
        // alle weiteren Läufe spielen nur Zeilen-/Zell-Daten nach.
        OnLoaded(e.IsFirst, e.IsFirst);

        // Nacharbeiten immer nach dem Loaded-Durchlauf der Ansichten; die
        // Reparaturen halten sich selbst ereignisstumm (Reparaturen sind
        // keine Benutzer-Änderungen und dürfen weder Undo-Journal-Einträge
        // erzeugen noch als Änderung beim Nachspielen fremder Journale landen).
        Repair();

        // Der Chunk-Pfad folgt der geladenen Chunk-Spalte; ohne Chunk-Spalte
        // läuft alles im Kopf-Fragment. Beim Laden wird bewusst nicht
        // reorganisiert — die Chunk-Ordner sind gerade die Datenquelle.
        SyncChunkPath(false);

        // Geladene Zeilen prüfen: Zeilen, auf die die RowAutoDelete-Filter
        // zutreffen, werden nach dem Laden entfernt.
        RowAutoDeleteCleanup();

        if (e.IsFirst) { CreateWatcher(); }
    }

    /// <summary>
    /// Fordert die Ansichten zur Auffrischung.
    /// </summary>
    private void SaveableInvalidateView(object? sender, System.EventArgs e) => OnInvalidateView();

    /// <summary>
    /// Fordert die Aktualisierung der Nachschlage-Systeme; anschließend folgt
    /// der Chunk-Pfad der aktuellen Chunk-Spalten-Lage — eine übernommene
    /// Änderung an der Chunk-Spalte (z. B. deren Entfernung) reorganisiert sofort.
    /// Während des ersten Ladens wird nur der Pfad angepasst, nicht
    /// reorganisiert — die Chunk-Ordner sind gerade die Datenquelle.
    /// </summary>
    private void SaveableRefreshDataSystems(object? sender, System.EventArgs e) {
        if (Saveable is not { } saveable) { return; }

        SyncChunkPath(saveable.MainLoadDone);
    }

    /// <summary>
    /// Friert die Tabelle ein, wenn die Datei-Verwaltung einen kritischen Fehler
    /// meldet; der konkrete Grund kommt aus der Datei-Verwaltung.
    /// </summary>
    private void SaveableFreeze(object? sender, SaveableFileFreezeEventArgs e) {
        if (IsDisposed) { return; }

        Freeze(e.Reason);
    }

    /// <summary>
    /// Meldet eine Änderung im Spalten-Bestand: Wird eine Spalte entfernt
    /// (auch über ihre Verwerfung, die als Standard-Entfernung läuft), wird
    /// repariert und der Chunk-Pfad folgt sofort der neuen Lage — ist die
    /// Chunk-Spalte betroffen, wird reorganisiert.
    /// </summary>
    private void Column_FragmentChanged(object? sender, FragmentChangedEventArgs e) {
        if (IsDisposed || (FragmentTagType)e.TypeSelector != FragmentTagType.ItemRemove) { return; }

        Repair();
        SyncChunkPath(true);
    }

    #endregion

    internal void OnLoaded(bool isFirst, bool affectingHead) {
        if (IsDisposed || IsInitializing) { return; }
        Loaded?.Invoke(this, new FirstEventArgs(isFirst, affectingHead));
        // Schreibzugriff kann sich durch den Ladevorgang geändert haben
        // (z.B. MainChunkLoadDone, LoadedVersion oder Chunk-Locks), deshalb erneut prüfen.
        OnWriteAccessChanged();
    }

    internal void OnLoading() {
        if (IsDisposed || IsInitializing) { return; }
        Loading?.Invoke(this, System.EventArgs.Empty);
    }

    private void OnWriteAccessChanged() {
        if (IsDisposed || IsInitializing) { return; }
        if (WriteAccessChanged is null) { return; }
        var reason = IsValueEditable(string.Empty);
        WriteAccessChanged?.Invoke(this, new WriteAccessChangedEventArgs(string.IsNullOrEmpty(reason), reason));
    }

    private static Table? CreateInstance(string key) {
        // Nur bei einer Namenssuche die Ordner bereits geladener Tabellen verwenden.
        var folder = new List<string>(AdditionalSearchPathsOnThisThread);
        if (folder.Count == 0) {
            foreach (var thisTb in LiveInstances.Values) {
                if (thisTb is { IsDisposed: false, Saveable: not null } tbfn && tbfn.Filename.IsValidFilepathAndName()) {
                    folder.AddIfNotExists(tbfn.Filename.FilePath());
                }
            }
        }

        foreach (var thisfolder in folder) {
            var f = thisfolder + key;

            // Die Kopf-Datei muss ein gültiger Fragment-Baum sein. Bestände ohne
            // gültigen Layout-Kopf (leere Head-Dummies und Komplettstände vor dem
            // Kopf-Datei-Muster) werden bewusst nicht mehr geraten.
            var fsFragment = f + "." + SuffixMainFile;

            var read = ReadAllBytes(fsFragment, 5);
            if (read.Value is byte[] head) {
                var tfn = new Table(key, new SaveableFile(fsFragment));
                if (tfn.IsFreezed) {
                    tfn.Dispose();
                    return null;
                }
                LoadingOnThisThread.Push(tfn);
                try {
                    tfn.Saveable?.LoadFromFile(fsFragment, false, head);
                } finally {
                    LoadingOnThisThread.Pop();
                }
                if (!tfn.MainLoadDone) {
                    tfn.Dispose();
                    Develop.DebugPrint(ErrorType.Warning, "Kopf-Datei oder Datenbestand nicht vollständig lesbar: " + fsFragment);
                    return null;
                }
                return tfn;
            }
            if (read.FailedReason != FileMissing) { return null; }
        }

        //Develop.DebugPrint(ErrorType.Warning, "Tabelle '" + key + "' konnte in keinem Suchpfad gefunden werden.");
        return null;
    }

    /// <summary>
    /// Die gesammelten DebugPrint-Ausgaben des Laufs als Anhang für die Fehlermeldung (oder leer).
    /// </summary>
    private static string DebugPrintSuffix(List<string> debugOutput) => debugOutput is { Count: > 0 } l ? "\r\n\r\nDebugPrint-Ausgaben:\r\n" + string.Join("\r\n", l) : string.Empty;

    private static bool HasActiveThreadsExcept(string excludeThreadId) {
        try {
            lock (ExecutingScriptThreadsLock) { return ExecutingScriptThreadsAnyTable.Exists(thread => thread != excludeThreadId); }
        } catch (Exception ex) {
            // Kein Wiederholen per Rekursion: Ein bleibender Fehler würde den Stack aufbrauchen.
            Develop.DebugPrint(ErrorType.Warning, "HasActiveThreadsExcept fehlgeschlagen", ex);
            return false;
        }
    }


    private string ExternalAbortScriptReason(ScriptEventTypes scriptType, bool extended) {
        var e = new CanDoScriptEventArgs(scriptType, extended);
        OnCanDoScript(e);
        return e.CancelReason;
    }

    private bool NewMasterPossible() {
        if (!IsAdministrator()) { return false; }

        if (!string.IsNullOrEmpty(IsGenericEditable(false))) { return false; }

        if (Saveable is not { } saveable) { return true; } // Dummy-Tabellen ohne Datei-Verwaltung

        // Master wurde bewusst freigegeben (UnMasterMe) — ein neuer Master darf sofort übernehmen.
        if (saveable.MasterUser.StartsWith("Unset", StringComparison.Ordinal)) { return true; }

        if (saveable.MasterTimeUtc != DateTime.MinValue) {
            var anspruch = DateTime.UtcNow.Subtract(saveable.MasterTimeUtc);
            if (anspruch.TotalMinutes < MasterBlockedMax) { return false; }
            if (anspruch.TotalDays > 1) { return true; }
        }

        if (RowCollection.WaitDelay > 90) { return true; }

        if (saveable.MasterNeeded) { return true; }

        try {
            var masters = 0;
            var snapshot = AllInstances();

            foreach (var thisTb in snapshot) {
                if (thisTb is { IsDisposed: false, Saveable: not null } tbf &&
                    tbf.AmITemporaryMaster(MasterBlockedMin, MasterCount)) {
                    masters++;
                    if (masters >= MaxMasterCount) { return false; }
                }
            }
        } catch {
            return false;
        }

        return true;
    }

    private void InitDummyTable() {
        DropMessages = false;


        OnLoading();

        BeSureToBeUpToDate(true);

        Repair();

        OnLoaded(true, true);

        CreateWatcher();

    }

    private void OnDisposed() => Disposed?.Invoke(this, System.EventArgs.Empty);

    private void OnSortParameterChanged() {
        if (IsDisposed || IsInitializing) { return; }
        SortParameterChanged?.Invoke(this, System.EventArgs.Empty);
    }

    private void UnregisterEvents() {
        try {
            // Column Events
            Column?.FragmentChanged -= Column_FragmentChanged;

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

    #endregion

    #region IFragmentStoreable

    /// <summary>
    /// Empfänger- und Pfad-Typen der Table im binären Fragment-Format.
    /// Eigenständiger Zahlraum (1 bis kleiner 230); Überschneidungen mit den
    /// Klassenzahlräumen der Kinder sind bewusst und unschädlich, denn die Stufen
    /// werden strukturgenau geroutet: Jeder Segmenteintritt trägt einen leeren
    /// Key, der Block des Kindes folgt eine Ebene tiefer und beginnt dort mit
    /// dessen eigenem Zahlraum.
    /// </summary>
    private enum TableFragmentType : byte {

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

        // 10 - 14 ehemals TemporaryTableMaster*; die Meister-Registrierung
        // führt allein die Datei-Verwaltung. Alte Sätze werden verworfen.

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

        EventScriptVersion = 28,

        /// <summary>
        /// Segmenteintritt in die Filter-Sammlung zum automatischen Zeilen-Löschen.
        /// </summary>
        RowAutoDelete = 29
    }

    /// <summary>
    /// Zähler der aktiven Event-Unterdrückungen (ISupportInitialize/ISuppressable):
    /// Deserialize, Repair und Update(None) schalten damit die eigenen
    /// Feuerstellen stumm; die Register-Verdrahtung kaskadiert Suppress/Resume an
    /// die Fragment-Kinder. Laufzeit-Bulk-Vorgänge nutzen keine Unterdrückung —
    /// ihre Schreibzugriffe laufen über ChangeFlags.None.
    /// </summary>
    public EventSuppressCounter EventSuppressor { get; } = new();

    /// <summary>
    /// Zeigt an, ob die Tabelle gerade initialisiert oder repariert wird.
    /// </summary>
    public bool IsInitializing => EventSuppressor.IsSuppressed;

    /// <summary>
    /// Implementiert ISupportInitialize: schaltet die Feuerstellen der Tabelle für
    /// Deserialize und Repair stumm. Verschachtelungssicher.
    /// </summary>
    public void BeginInit() => EventSuppressor.Suppress();

    /// <summary>
    /// Implementiert ISupportInitialize: hebt die Unterdrückung von BeginInit wieder auf.
    /// </summary>
    public void EndInit() => EventSuppressor.Resume();

    /// <summary>
    /// Löst das Fragment-Änderungs-Event aus; die Kopf-Property-Setter und die
    /// Fragment-Kinder melden ihre Änderungen hier. Die Datei-Verwaltung schreibt
    /// den Journal-Eintrag und markiert den Speicherstand als geändert. Der
    /// Typ-Selektor trägt einen TableFragmentType-Wert — das Journal-Replay
    /// dispatched über dieses Enum.
    /// </summary>
    public void OnFragmentChanged(FragmentChangedEventArgs e) {
        if (IsDisposed) { return; }

        if (IsInitializing) { return; }

        // Nur dateigebundene Tabellen benötigen einen Journal-Eintrag.
        if (Saveable is { } s) {
            _ = s.LogUndoEntry(e.UndoRecords());
        }

        FragmentChanged?.Invoke(this, e);
    }

    /// <summary>
    /// Reicht eine Kind-Änderung eine Ebene höher und stellt jedem Blatt den eigenen
    /// Navigationssatz (Segmenteintritt, leerer Key) voran; die tieferen Stufen
    /// ergänzen ihre Sätze ihrerseits in deren ChildFragmentChanged (Item-Nav mit Schlüssel).
    /// Direkt geänderte Instanzen melden ihre Änderungen selbst; die Nachbereitung
    /// (UI-Events, abgeleitete Caches) hängt je Quelle an.
    /// </summary>
    public  void ChildFragmentChanged(object? sender, FragmentChangedEventArgs e) {
        if (IsDisposed || IsInitializing) { return; }

        Enum? navigationType = null;

        switch (sender) {
            case ColumnCollection:
                navigationType = TableFragmentType.Columns;
                break;

            case RowCollection:
                navigationType = TableFragmentType.Rows;
                break;

            case UniqueValueCollection:
                navigationType = TableFragmentType.UniqueDefinitions;
                break;

            case FilterCollection:
                navigationType = TableFragmentType.RowAutoDelete;
                break;

            case TableScriptCollection:
                navigationType = TableFragmentType.Scripts;
                break;

            case ColumnArrangementCollection:
                navigationType = TableFragmentType.ColumnArrangements;
                break;

            case VariableCollection:
                navigationType = TableFragmentType.VariableCollection;
                break;

            case RowSortDefinition:
                navigationType = TableFragmentType.SortDefinition;
                break;
        }

        if (navigationType is { } navigation) { e = e.WithNavigation(navigation, string.Empty); }

        OnFragmentChanged(e);

        switch (sender) {
            case ColumnArrangementCollection:
                OnViewChanged();
                break;

            case RowSortDefinition:
                OnSortParameterChanged();
                break;

            case TableScriptCollection:
                InvalidateHeadCaches();
                Row.InvalidateAllCheckData();
                OnScriptChanged();
                break;
        }
    }

    /// <summary>
    /// Schreibt den kompletten Tabellenstand als tiefenbasierte Fragment-Blöcke:
    /// Kopf-Werte, Spalten als Liste, Sortier-Definition, Ansichten, Uniques,
    /// Skripte, Kopf-Variablen und Zeilen. Reihenfolge wie der Classic-Content,
    /// damit Referenzen (Spalten) vor ihren Nutzern da sind.
    /// </summary>
    public  bool SerializeCore(Stream stream, int depth) {
        var allok = true;

        if (IsDisposed) { return false; }

        // Kopf-Werte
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
        allok &= FragmentRecord.Append(stream, depth, TableFragmentType.EventScriptVersion, EventScript.EventScriptVersion);

        // Spalten inkl. Systeminfo (Classic: Main- und Uses-Chunk) — die
        // ColumnCollection schreibt die Spalten in der Speicherreihenfolge
        allok &= FragmentRecord.Append(stream, depth, TableFragmentType.Columns, Column);

        // Sortier-Definition und Ansichten
        allok &= FragmentRecord.Append(stream, depth, TableFragmentType.SortDefinition, SortDefinition);

        // Ansichten, Unique-Definitionen und Skripte: je ein Segmenteintritt
        // der Tabelle, darunter der ListKeyObject der Sammlung eine Ebene tiefer
        allok &= FragmentRecord.Append(stream, depth, TableFragmentType.ColumnArrangements, ColumnArrangements);

        allok &= FragmentRecord.Append(stream, depth, TableFragmentType.UniqueDefinitions, UniqueValues);

        allok &= FragmentRecord.Append(stream, depth, TableFragmentType.RowAutoDelete, RowAutoDelete);

        allok &= FragmentRecord.Append(stream, depth, TableFragmentType.Scripts, EventScript);

        // Kopf-Variablen (Classic: Variables-Chunk)
        allok &= FragmentRecord.Append(stream, depth, TableFragmentType.VariableCollection, Variables);

        // Zeilen (Classic: RowChunk) — die RowCollection schreibt die Zeilen als Liste
        allok &= FragmentRecord.Append(stream, depth, TableFragmentType.Rows, Row);

        return allok;
    }

    /// <summary>
    /// Verarbeitet den Tabellen-Block: Kopf-Werte im Switch, Segmenteintritte
    /// reichen an die Unter-Objekte weiter, deren Block eine Ebene tiefer gelesen wird.
    /// </summary>
    public  bool DeserializeThis(Stream stream, FragmentRecord record) {
        switch ((TableFragmentType)record.LeafType) {
            // Segmenteintritte: der Block des Kindes folgt eine Ebene tiefer und
            // beginnt dort mit dessen klasseneigenem Zahlraum
            case TableFragmentType.Columns:
                return Column.Deserialize(stream, record.Depth + 1);

            case TableFragmentType.VariableCollection:
                return Variables.Deserialize(stream, record.Depth + 1);

            case TableFragmentType.Rows:
                return Row.Deserialize(stream, record.Depth + 1);

            case TableFragmentType.SortDefinition:
                // Teil-Sätze (granularer Journal-Schreibweg) auf die bestehende
                // Instanz anwenden — nur so überlebt ein Einzel-Satz (z. B. nur
                // Reverse) die übrigen Werte. Die Blätter sind akkumulationsfrei:
                // ColumnsList leert die Spalten vorab, Reverse ist ein Blatt-Wert,
                // ColumnKeyName hat Dopplungsschutz.
                return SortDefinition.Deserialize(stream, record.Depth + 1);

            case TableFragmentType.UniqueDefinitions:
                return UniqueValues.Deserialize(stream, record.Depth + 1);

            case TableFragmentType.RowAutoDelete:
                return RowAutoDelete.Deserialize(stream, record.Depth + 1);

            case TableFragmentType.Scripts:
                return EventScript.Deserialize(stream, record.Depth + 1);

            case TableFragmentType.ColumnArrangements:
                return ColumnArrangements.Deserialize(stream, record.Depth + 1);

            // Blatt-Werte: Direkte Feld-Zuordnung, denn die Nummernkreise der beiden
            // Enums (Fragment/Classic) laufen künftig auseinander.
            // Alte Sätze TemporaryTableMaster* (10–14) werden bewusst verworfen;
            // die Meister-Registrierung führt allein die Datei-Verwaltung.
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
                DictionaryWordSet = _dictionaryWords.ToFrozenSet(StringComparer.Ordinal);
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
                _assetFolderTemp = null;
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
                EventScript.SetEventScriptVersion(record.DateTimeContent);
                InvalidateHeadCaches();
                break;
        }

        return true;
    }


    #endregion
}
