// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace BlueBasics.Classes;

/// <summary>
/// Datei-Verwaltung für das Fragment-Format: Die Kopf-Datei trägt die Verwaltung
/// selbst als Fragment-Baum. Die Daten liegen
/// im Arbeitsunterordner gleichen Namens ohne Suffix: Der Kopf-Stand als
/// Zeitstempel-Snapshot (write-once) plus Fragment-Journal je Benutzer im
/// Unterordner _Head, die Daten
/// mit Chunk-Wert zusätzlich als unveränderliche Chunk-Dateien je Chunk-Ordner.
/// Jede Änderung wird als binäres Fragment (Navigationspfad + Blatt-Satz mit Meta)
/// geschrieben — eine bestehende Datei wird nie überschrieben. Alle Benutzer laden
/// die Journale der anderen nach; bei der Komplettierung schreibt der Master einen
/// neuen Snapshot und räumt alte Journale und überzählige Snapshots auf. Ein
/// statischer Watcher tickt alle Instanzen periodisch und antreibt deren
/// CheckerTick (Nachladen und bedarfsgesteuertes Speichern).
/// <para>
/// Die Chunk-Erkennung läuft über Areas: genau EIN Wert — der Chunk-Pfad. Trifft
/// der Empfänger-Typen-Pfad eines Eintrags diesen Pfad und liefert der
/// ItemPath-Item-Kenner einen Chunk-Wert (IHasChunkValue), gehört der Eintrag in
/// den Chunk des Werts; sonst ist er ein Kopf-Fragment. Ohne Chunk-Pfad ist
/// jeder Eintrag ein Kopf-Fragment — der gesamte Inhalt wird im Kopf geführt.
/// </para>
/// </summary>
public sealed class SaveableFile : IDisposableExtended {

    #region Layout

    /// <summary>
    /// Wert in Sekunden. Eine Chunk-Datei, die jünger ist, blockiert andere Benutzer.
    /// Nur der Ersteller der Datei darf in diesem Zeitraum bearbeiten.
    /// </summary>
    public static int EditLockSeconds { get; set; } = 300;

    #endregion

    #region Fields

    /// <summary>
    /// Wert in Stunden. Chunk-Dateien, die älter sind, werden gelöscht
    /// (sofern mindestens ChunkFileCount neuere Dateien im gleichen Ordner existieren).
    /// </summary>
    private const int DeleteOldChunkFilesAfterHours = 2;

    /// <summary>
    /// Wert in Minuten. Chunk-Dateien ohne EOF-Marker gelten erst nach dieser Zeit als
    /// abgebrochener Schreibvorgang und werden unabhängig vom Anzahl-Limit aufgeräumt.
    /// </summary>
    private const int EofGraceMinutes = 60;

    /// <summary>
    /// Anzahl der zu behaltenden Dateien in einem Chunk-Ordner.
    /// </summary>
    private const int ChunkFileCount = 5;

    /// <summary>
    /// Suffix der Chunk-Dateien.
    /// </summary>
    private const string SuffixOfChunks = "chk";

    /// <summary>
    /// Wert in Sekunden. Nach dieser Zeit soll der Fragment-Aufräumer beendet werden.
    /// </summary>
    private const int AbortFragmentDeletion = 10;

    /// <summary>
    /// Wert in Minuten. Nach dieser Zeit dürfen Fragmente gelöscht werden.
    /// </summary>
    private const int DeleteFragmentsAfter = 60 * 2 + 5 * 2;

    /// <summary>
    /// Wert in Minuten. Nach dieser Zeit sollte eine Komplettierung erfolgen.
    /// </summary>
    private const int DoComplete = 60;

    /// <summary>
    /// Wert in Stunden. Snapshots, die älter sind, werden gelöscht
    /// (sofern mindestens KeepSnapshots neuere existieren).
    /// </summary>
    private const int DeleteSnapshotsAfterHours = 2;

    /// <summary>
    /// Anzahl der Snapshots im Arbeitsverzeichnis, die immer behalten werden,
    /// unabhängig von ihrem Alter.
    /// </summary>
    private const int KeepSnapshots = 5;

    /// <summary>
    /// Wert in Tagen. Snapshots mit einem Größensprung von mehr als
    /// SizeJumpPercent zum Nachfolger bleiben mindestens so lange erhalten.
    /// </summary>
    private const int KeepSizeJumpSnapshotsDays = 30;

    /// <summary>
    /// Größensprung in Prozent zum Nachfolger-Snapshot, ab dem ein Snapshot
    /// als bedeutsamer Stand gilt und für KeepSizeJumpSnapshotsDays vorgehalten wird.
    /// </summary>
    private const int SizeJumpPercent = 10;

    /// <summary>
    /// Suffix der Snapshot-Dateien (Komplettstände).
    /// </summary>
    private const string SuffixOfSnapshots = "snp";

    /// <summary>
    /// Suffix der Fragment-Dateien (Journale).
    /// </summary>
    public const string SuffixOfFragments = "frg";

    /// <summary>
    /// Name des Unterordners im Arbeitsverzeichnis, in dem Kopf-Snapshots und Fragment-Journale liegen.
    /// </summary>
    private const string HeadFolderName = "_Head";

    /// <summary>
    /// Wert in Sekunden. Toleranz-Fenster zwischen dem Lesen der Journale und dem
    /// Speichern der Komplettierung: Einträge, die sicher vor der letzten
    /// Snapshot-Speicherung liegen, werden übersprungen.
    /// </summary>
    private const int JournalToleranceSeconds = 60;

    /// <summary>
    /// Wert in Minuten. Ein fremder Meister-Anspruch im Journal gilt als aktiv,
    /// solange er jünger ist; danach darf eine andere Instanz übernehmen —
    /// Ablauf unterhalb der DoComplete-Kadenz.
    /// </summary>
    private const int MasterClaimMinutes = 55;

    /// <summary>
    /// Mindestgröße des Kopf-Snapshot-Inhalts; schützt vor korrupten Re-Saves.
    /// Beim initialen Speichern ist der Inhalt legitim klein.
    /// </summary>
    private const int MinimumContentSize = 200;

    /// <summary>
    /// Anzahl der Watcher-Ticks (2-Sekunden-Takt) zwischen den Tick-Nachladen
    /// von Instanzen mit RefreshOnTick: alle 3 Minuten.
    /// </summary>
    private const int RefreshOnTickTicks = 90;

    /// <summary>
    /// Nachlaufzeit in Sekunden, die automatische Scripte nach dem Ende eines
    /// Lade- oder Speichervorgangs warten.
    /// </summary>
    private const int LoadSaveCooldownSeconds = 30;

    /// <summary>
    /// Interne Reentrancy-Zähler für Lade- und Speichervorgänge; der
    /// statische Watcher überspringt Instanzen mit Zähler &gt; 0.
    /// </summary>
    private int _timerPaused;

    /// <summary>
    /// Benutzer, der die Daten erzeugt hat; aus dem Kopf der geladenen Datei erhalten.
    /// </summary>
    private string _createUser = string.Empty;

    /// <summary>
    /// UTC-Zeitpunkt der Erzeugung der Daten; aus dem Kopf der geladenen Datei erhalten.
    /// </summary>
    private DateTime _createTimeUtc = DateTime.MinValue;

    /// <summary>
    /// Dateinamen (normiert, upper) der Ladevorgänge, die aktuell laufen;
    /// die Reservierungen gelten pro Datei global, nicht pro Instanz.
    /// </summary>
    private static readonly ConcurrentDictionary<string, byte> FilesInLoad = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Alle lebenden Instanzen; der statische Watcher tickt sie periodisch.
    /// </summary>
    private static readonly ConcurrentDictionary<SaveableFile, byte> Instances = new();

    /// <summary>
    /// UTC-Ticks des letzten beendeten Lade- oder Speichervorgangs irgendeiner
    /// Instanz; Basis für die Nachlauf-Sperre automatischer Scripte.
    /// </summary>
    private static long _lastLoadSaveFinishedUtcTicks;

    /// <summary>
    /// Statischer Watcher (2-Sekunden-Takt), der CheckerTick aller Instanzen antreibt.
    /// </summary>
    private static Timer? _watcherTimer;

    /// <summary>
    /// Flag gegen doppeltes Dispose.
    /// </summary>
    private int _isDisposedFlag;

    /// <summary>
    /// Zähler für kritische Daten-Einspielungen; bei &gt; 0 sollen Ansichten
    /// keine endgültigen Aufräumaktionen durchführen.
    /// </summary>
    private int _dataReloadPaused;

    /// <summary>
    /// chunkId (lowercase) → SHA256-Hash des kompletten Chunk-Inhalts.
    /// Verhindert unnötiges Schreiben bei unverändertem Inhalt (Write-once: keine
    /// identischen Duplikate erzeugen).
    /// </summary>
    private readonly ConcurrentDictionary<string, string> _lastContentHash = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// chunkId (lowercase) → UTC-Zeitpunkt des letzten Zugriffs (Laden, Speichern,
    /// Refresh, Anzeige via TouchChunk). Wird genutzt, um ungenutzte Chunks bei
    /// Refresh zu überspringen.
    /// </summary>
    private readonly ConcurrentDictionary<string, DateTime> _lastUsed = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Dateiname des zuletzt geladenen oder gespeicherten Stands je Chunk.
    /// </summary>
    private readonly ConcurrentDictionary<string, string> _processedFile = new(StringComparer.OrdinalIgnoreCase);

    // Die gespeicherten Schlüssel erfassen bei Verschiebungen und Löschungen auch den Quell-Chunk.
    private readonly ConcurrentDictionary<string, HashSet<string>> _storedChunkItems = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _pendingChunkItems = new(StringComparer.OrdinalIgnoreCase);
    // Ein Verweis je eingespieltem Journaleintrag genügt, um einen älteren Chunk zu ergänzen.
    private readonly Dictionary<string, List<FragmentRecord>> _chunkJournal = new(StringComparer.OrdinalIgnoreCase);
    private bool _saveAllChunks;

    /// <summary>
    /// Reentrancy-Sperre für Refresh: 0 = frei, 1 = läuft.
    /// </summary>
    private int _isRefreshing;

    /// <summary>
    /// Serialisiert Speichern, Neuverteilung und Komplettierung je Instanz.
    /// </summary>
    private readonly SemaphoreSlim _saveSemaphore = new(1, 1);

    /// <summary>
    /// Ein Speichervorgang und höchstens eine nachzuholende Anforderung je Datei.
    /// </summary>
    private Task? _saveTask;
    private Task? _completionTask;
    private bool _saveAgain;

    /// <summary>
    /// Schützt Speicheranforderungen und die Bestätigung des geschriebenen Stands.
    /// </summary>
    private readonly object _saveLock = new();

    /// <summary>
    /// Serialisiert Journal-Schreibzugriffe (UnMasterMe, WriteMasterClaim,
    /// LogUndoEntry, Flush) mit Writer-Wechseln (CloseWriter, StartWriter,
    /// ContinueFragment).
    /// </summary>
    private readonly object _writerLock = new();

    /// <summary>
    /// Thread-Id des aktiven Hintergrund-Speicher-Tasks; -1, wenn keiner läuft.
    /// Nur der speichernde Thread selbst darf während des Speicherns eigene
    /// Editier-Prüfungen passieren (PrepareNewSnapshot, StartWriter).
    /// </summary>
    private volatile int _savingThreadId = -1;

    /// <summary>
    /// Zähler für aktive Änderungsprozesse zur Vermeidung von Race-Conditions.
    /// </summary>
    private int _doingChanges;

    /// <summary>
    /// Zähler der MarkChanged-Rufe; SaveInternal vergleicht ihn mit dem Stand am
    /// Save-Start, um während des Speicherns eingetroffene Änderungen zu erkennen.
    /// </summary>
    private long _markChangedCount;

    /// <summary>
    /// TTL-Cache der Chunk-Ordner-Existenz für EditableError: Der periodische Tick
    /// prüft sonst alle 2 Sekunden das Verzeichnis auf dem Laufwerk (Netzwerk-Roundtrip).
    /// Bei einem fehlenden Bestandsordner erst nach einer erfolgreichen Prüfung weiterschreiben.
    /// </summary>
    private DateTime _chunkFolderCheckUtc = DateTime.MinValue;

    /// <summary>
    /// Gecachtes Ergebnis der letzten Chunk-Ordner-Existenz-Prüfung.
    /// </summary>
    private bool _chunkFolderExisted;

    /// <summary>
    /// Letzter Lade-Stand der Kopf-Daten.
    /// </summary>
    private DateTime _isInCache = new(0);

    /// <summary>
    /// UTC-Zeitpunkt des Kopf-Snapshots, auf dem der eigene Speicherstand basiert.
    /// Wurde seitdem ein fremder Snapshot geschrieben, fehlen dem Speicher dessen
    /// absorbierte Journal-Einträge — eine eigene Komplettierung wäre ein Zurückrollen.
    /// </summary>
    private DateTime _loadedSnapshotUtcDate = new(0);

    /// <summary>
    /// UTC-Zeitpunkt der letzten erfolglosen Vollständigkeits-Prüfung des neuesten
    /// Snapshots; steuert die Nachlauf-Frist für eine erneute Prüfung.
    /// </summary>
    private DateTime _newestSnapshotCheckUtc = new(0);

    /// <summary>
    /// UTC-Zeitpunkt des zuletzt gesehenen Meister-Anspruchs; MinValue, wenn keiner gesehen wurde.
    /// </summary>
    private DateTime _foreignMasterSinceUtc = DateTime.MinValue;

    /// <summary>
    /// Sperrt die Meister-Anspruchs-Felder gegen gleichzeitige Buchung (Lesen der Journale) und Abfrage.
    /// </summary>
    private readonly object _masterClaimLock = new();

    /// <summary>
    /// Der offene Schreib-Stream der eigenen Journal-Datei; null, wenn keiner offen ist.
    /// </summary>
    private FileStream? _writer;

    /// <summary>
    /// Der aktuell geladene Kopf-Snapshot. Wird beim Aufräumen nie gelöscht.
    /// </summary>
    private string _mySnapshotFile = string.Empty;

    /// <summary>
    /// Die verbuchten Journal-Eintrags-Hashes; Basis für das Dedup beim Schreiben und
    /// Nachladen von Journal-Einträgen.
    /// </summary>
    private readonly ConcurrentDictionary<string, byte> _processedHashes = new();

    /// <summary>
    /// True, wenn die Journal-Datei beim Schließen gelöscht werden darf
    /// (keine wichtigen Änderungen enthalten).
    /// </summary>
    private bool _canDeleteWriter = true;

    /// <summary>
    /// Nur ein vollständiger Lesevorgang erlaubt Löschen und Komplettieren.
    /// </summary>
    public bool DeleteAllowed {
        get => Volatile.Read(ref field);
        private set => Volatile.Write(ref field, value);
    } = true;

    /// <summary>
    /// Dateiname der aktuell geführten Journal-Datei; leer, wenn kein Writer offen ist.
    /// </summary>
    private string _myJournalFile = string.Empty;

    /// <summary>
    /// Die Journal-Dateien, deren Änderungen noch nicht in einem Snapshot enthalten sind.
    /// </summary>
    private readonly ConcurrentDictionary<string, byte> _filesNotIncluded = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Zähler der Speicher-Ticks seit der letzten gespeicherten Änderung.
    /// </summary>
    private int _checkerTickCount = -5;

    /// <summary>
    /// Zähler der Watcher-Ticks seit dem letzten Tick-Nachladen.
    /// </summary>
    private int _refreshTickCount;

    #endregion

    #region Constructors

    /// <summary>
    /// Erstellt die Verwaltung; das besitzende Objekt wird über Bind() zugeordnet,
    /// sobald sein Konstruktor die Instanz übernommen hat.
    /// </summary>
    public SaveableFile(string filename) {
        Filename = filename.NormalizeFile();
        InitialSavePending = true;
        _saveAllChunks = true;
        SaveRequired = true;
        _ = Instances.TryAdd(this, default);

        if (_watcherTimer is null) {
            var t = new Timer(WatcherTick, null, 2000, 2000);
            if (Interlocked.CompareExchange(ref _watcherTimer, t, null) is not null) { t.Dispose(); }
        }
    }

    #endregion

    #region Properties

    /// <summary>
    /// Der Chunk-Pfad — der einzige Wert der Area-Regeln: die Empfänger-Typen
    /// von der Wurzel bis zum gegchunkten Bereich. Nur dieser Bereich wird je
    /// Chunk-Wert der Items verteilt; alles andere — inklusive Items ohne
    /// Chunk-Wert — läuft als Kopf-Fragment. Ohne Pfad (leer) wird nichts
    /// verteilt: der gesamte Inhalt läuft im Kopf-Fragment.
    /// </summary>
    public List<byte> ChunkPath { get; set; } = [];

    /// <summary>
    /// Sperre für alle Zugriffe auf die Änderungs-Historie.
    /// </summary>
    private object UndoLock { get; } = new();

    /// <summary>
    /// Änderungs-Historie als Fragment-Sätze (Basis-Tiefe 0): je Eintrag eine
    /// Navigationskette plus Blatt-Satz mit Meta. Eintragsgrenze ist der Satz mit Tiefe 0.
    /// Beim Speichern läuft sie komplett ins Kopf-Fragment und wird auf die
    /// neuesten MaxUndos Sätze gekürzt.
    /// </summary>
    private readonly List<FragmentRecord> _undos = [];

    /// <summary>
    /// Schreibgeschützte Ansicht der Änderungs-Historie.
    /// </summary>
    public IReadOnlyList<FragmentRecord> Undos => _undos;

    /// <summary>
    /// Fingerabdrücke der verbuchten Undo-Einträge; Basis der Dubletten-Erkennung
    /// beim Nachladen bereits bekannter Inhalte.
    /// </summary>
    private readonly HashSet<string> _undoEntryHashes = new(StringComparer.Ordinal);

    /// <summary>
    /// Instanz-Kennung aus Rechner und Zufallswert; dient der Unterscheidung
    /// eigener von fremden Dateien im Multi-User-Betrieb.
    /// </summary>
    public string MyId { get; } = $"{Environment.MachineName}|{Guid.NewGuid()}".GetMD5Hash()[..3].ToUpperInvariant();

    /// <summary>
    /// Wert in Minuten. Datenbereiche, die länger nicht verwendet wurden,
    /// werden bei der periodischen Aktualisierung übersprungen.
    /// </summary>
    public const int SkipIfUnusedMinutes = 5;

    /// <summary>
    /// Das besitzende Objekt; wird über Bind() zugeordnet.
    /// </summary>
    public IFragmentStoreable Owner { get; private set; } = null!;

    /// <summary>
    /// Globales Kennwort des Inhalts; ist es gesetzt, wird das Objekt erst nach
    /// Passwort-Eingabe freigegeben (Unlocked). Als standardisierter Kopf-Wert
    /// Password gespeichert; eine leere Zeichenfolge bedeutet: kein Kennwort.
    /// </summary>
    public string Password { get; private set; } = string.Empty;

    /// <summary>
    /// True, solange ein gesetztes Kennwort noch nicht abgefragt wurde; das Laden
    /// stellt sie bei verschlüsselten Inhalten auf false, die Abfrage erfolgt bei
    /// der Anzeige.
    /// </summary>
    public bool Unlocked { get; set; } = true;

    /// <summary>
    /// Die beim letzten Laden gelesene VersionTag-Kennung; leer, wenn die Datei
    /// keinen Satz trug (dann gilt die aktuelle Version des Typs als angenommen).
    /// </summary>
    public string LoadedVersion { get; private set; } = string.Empty;

    /// <summary>
    /// Dateiname der Hauptdatei (mit Pfad).
    /// </summary>
    public string Filename { get; private set; } = string.Empty;

    /// <summary>
    /// True, wenn Meldungen ausgegeben werden sollen.
    /// </summary>
    public bool DropMessages { get; set; } = true;

    /// <summary>
    /// True, wenn seit dem letzten Speichern etwas geändert wurde.
    /// </summary>
    public bool SaveRequired {
        get => Volatile.Read(ref field);
        set => Volatile.Write(ref field, value);
    }

    /// <summary>
    /// True, solange der initiale Speichervorgang (Erstanlage) noch aussteht.
    /// </summary>
    public bool InitialSavePending { get; set; }

    /// <summary>
    /// True, wenn die Daten nur noch gelesen werden dürfen; einmal gesetzt nicht zurücknehmbar.
    /// </summary>
    public bool ReadOnly {
        get => Volatile.Read(ref field);
        private set => Volatile.Write(ref field, value);
    }

    /// <summary>
    /// True, wenn ein verwendbarer Datenstand geladen oder angelegt wurde.
    /// </summary>
    public bool MainLoadDone {
        get => Volatile.Read(ref field);
        private set => Volatile.Write(ref field, value);
    }

    /// <summary>
    /// True, wenn das Objekt verworfen wurde.
    /// </summary>
    public bool IsDisposed { get; private set; }

    public bool LoadInProgress => FilesInLoad.ContainsKey(Filename);

    /// <summary>
    /// True, während gerade Daten neu eingespielt werden; Ansichten dürfen in
    /// diesem Fenster keine endgültigen Entfernungen in ihren Einträgen vornehmen.
    /// </summary>
    public bool IsDataReloading => Volatile.Read(ref _dataReloadPaused) > 0;

    /// <summary>
    /// UTC-Stand der Chunk-Datei, die gerade eingespielt wird (Zeitstempel aus dem
    /// Dateinamen); MinValue außerhalb eines Chunk-Ladens. Basis des Altstand-Schutzes:
    /// Bestände, die jünger sind als dieser Stand, dürfen nicht überholt werden.
    /// </summary>
    public DateTime DateOfCurrentChunkLoadUtc { get; private set; } = DateTime.MinValue;

    /// <summary>
    /// UTC-Zeitpunkt der letzten gemeldeten Datenänderung; Basis für die
    /// Geändert-während-Speicherung-Prüfung.
    /// </summary>
    public DateTime LastChangeUtc { get; private set; } = DateTime.MinValue;

    public long ChangeCount => Interlocked.Read(ref _markChangedCount);

    /// <summary>
    /// UTC-Zeitpunkt des neuesten Kopf-Snapshots. Aus dem Dateinamen ermittelt,
    /// nicht aus LastWriteTimeUtc — der Zeitstempel im Namen ist der alleinige
    /// Vergleich für Aktualität (robust gegen Kopieren/Archivieren).
    /// </summary>
    public DateTime LastSaveMainFileUtcDate {
        get =>
        field == DateTime.MinValue
            ? new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc)
            : field; private set;
    } = DateTime.MinValue;

    /// <summary>
    /// True, wenn der geladene Kopf-Datenstand höchstens eine Minute alt ist.
    /// </summary>
    public bool DataFreshEnough => DeleteAllowed && DateTime.UtcNow.Subtract(_isInCache).TotalMinutes <= 1;

    /// <summary>
    /// True, wenn mindestens ein Chunk kürzlich verwendet wurde.
    /// </summary>
    public bool IsRecentlyUsed {
        get {
            if (_lastUsed.IsEmpty) { return false; }
            var threshold = DateTime.UtcNow.AddMinutes(-SkipIfUnusedMinutes);
            foreach (var kvp in _lastUsed) {
                if (kvp.Value > threshold) { return true; }
            }
            return false;
        }
    }

    /// <summary>
    /// True, wenn die letzte Komplettierung zu lange zurückliegt.
    /// </summary>
    public bool MasterNeeded { get; private set; }

    /// <summary>
    /// True, wenn diese Instanz den Master-Stempel trägt.
    /// </summary>
    public bool IsMaster {
        get => Volatile.Read(ref field);
        private set => Volatile.Write(ref field, value);
    }

    /// <summary>
    /// UTC-Zeitpunkt, seit dem diese Instanz Master ist.
    /// </summary>
    public DateTime MasterSinceUtc { get; private set; } = DateTime.MinValue;

    /// <summary>
    /// Benutzer des zuletzt gesehenen Meister-Anspruchs; der eigene schlägt den fremden.
    /// </summary>
    public string MasterUser {
        get {
            lock (_masterClaimLock) {
                return IsMaster ? UserName : field;
            }
        }

        private set;
    } = string.Empty;

    /// <summary>
    /// Rechner des zuletzt gesehenen Meister-Anspruchs; der eigene schlägt den fremden.
    /// </summary>
    public string MasterMachine {
        get {
            lock (_masterClaimLock) {
                return IsMaster ? Environment.MachineName : field;
            }
        }

        private set;
    } = string.Empty;

    /// <summary>
    /// Instanz-Kennung des zuletzt gesehenen Meister-Anspruchs; der eigene schlägt den fremden.
    /// </summary>
    public string MasterId {
        get {
            lock (_masterClaimLock) {
                return IsMaster ? MyId : field;
            }
        }

        private set;
    } = string.Empty;

    /// <summary>
    /// UTC-Zeitpunkt des zuletzt gesehenen Meister-Anspruchs; der eigene schlägt den fremden.
    /// MinValue, wenn kein Anspruch gesehen wurde.
    /// </summary>
    public DateTime MasterTimeUtc {
        get {
            lock (_masterClaimLock) {
                return IsMaster ? MasterSinceUtc : _foreignMasterSinceUtc;
            }
        }
    }

    /// <summary>
    /// Die Items mit Chunk-Wert (IHasKeyName + IHasChunkValue); Quelle ist das
    /// gebundene Objekt (IHasChunkItems).
    /// </summary>
    private IEnumerable<IHasKeyName> ChunkItemSource => Owner is IHasChunkItems source ? source.ChunkItems : [];

    #endregion

    #region Events

    /// <summary>
    /// Wird ausgelöst, wenn Dispose aufgerufen wird. IsDisposed ist zu diesem
    /// Zeitpunkt bereits true, die Events werden aber erst im Anschluss genullet.
    /// </summary>
    public event EventHandler? Disposed;

    /// <summary>
    /// Meldet den Beginn eines Ladevorgangs.
    /// </summary>
    public event EventHandler? Loading;

    /// <summary>
    /// Meldet den Abschluss eines Ladevorgangs; die Nacharbeiten des besitzenden
    /// Objekts (Repair) erfolgen in dessen Behandlung.
    /// </summary>
    public event EventHandler<SaveableFileLoadedEventArgs>? Loaded;

    /// <summary>
    /// Fordert die Ansichten des besitzenden Objekts zur Auffrischung auf.
    /// </summary>
    public event EventHandler? InvalidateView;

    /// <summary>
    /// Fordert die Aktualisierung der Nachschlage-Systeme des besitzenden Objekts an.
    /// </summary>
    public event EventHandler? RefreshDataSystems;

    /// <summary>
    /// Meldet, dass das Objekt wegen eines kritischen Fehlers endgültig eingefroren
    /// wird; der Besitzer setzt darauf seinen Freeze-Zustand (nur noch Ansicht).
    /// </summary>
    public event EventHandler<SaveableFileFreezeEventArgs>? Freeze;

    #endregion

    #region Methods

    /// <summary>
    /// Ordnet das besitzende Objekt zu. Wird von dessen Konstruktor aufgerufen.
    /// </summary>
    public void Bind(IFragmentStoreable owner) => Owner = owner;

    /// <summary>
    /// Setzt das globale Kennwort und schreibt es als Journal-Eintrag (standardisierter
    /// Satz Password); ein unveränderter Wert wird verworfen. Die Freigabe (Unlocked)
    /// bleibt unberührt — sie reagiert erst auf Laden bzw. Passwort-Abfrage.
    /// </summary>
    public void SetPassword(string value, string comment) {
        if (IsDisposed) { return; }
        if (Password == value) { return; }

        Password = value;
        LogUndoEntry([new FragmentChangedEventArgs(Owner, FragmentTagType.Password, value, comment).CreateUndoRecord()]);
    }

    /// <summary>
    /// Übernimmt einen standardisierten Kopf-Wert (Password, VersionTag) beim Laden
    /// und beim Journal-Nachspiel: ereignis- und journallos, denn Übernahme-Vorgänge
    /// laufen stumm. Ein Kennwort lässt den Inhalt gesperrt starten; die Abfrage
    /// erfolgt erst bei der Anzeige. Liefert true bei Übernahme, false
    /// bei einem nicht unterstützten Satz-Typ.
    /// </summary>
    public bool DeserializeHeadLeaf(FragmentRecord record) {
        switch (record.TagType) {
            case FragmentTagType.Password:
                Password = record.StringContent;
                Unlocked = Password is not { Length: > 0 };
                return true;

            case FragmentTagType.VersionTag:
                LoadedVersion = record.StringContent.Trim();
                return true;

            default:
                return false;
        }
    }

    /// <summary>
    /// Setzt den Schreibschutz endgültig und schließt das Journal.
    /// </summary>
    public void SetReadOnly() {
        if (ReadOnly) { return; }

        ReadOnly = true;

        CloseWriter();
    }

    /// <summary>
    /// Fordert die Sicherung aller Änderungen ohne eigenen Journal-Eintrag an.
    /// </summary>
    public void MarkChanged() {
        lock (_saveLock) {
            _saveAllChunks = true;
            RegisterChange();
        }
    }

    // Der Zähler erhält auch während einer Speicherung eintreffende Änderungen.
    private void RegisterChange() {
        Interlocked.Increment(ref _markChangedCount);
        SaveRequired = true;
        LastChangeUtc = DateTime.UtcNow;
    }

    /// <summary>
    /// Schützt eigene Änderungen und seit dem Stand der Chunk-Datei hinzugekommene Elemente.
    /// </summary>
    public bool PreserveChunkItem(string key, bool missing) {
        lock (_saveLock) {
            if (_pendingChunkItems.Contains(key)) { return true; }
        }
        if (!missing) { return false; }
        lock (UndoLock) {
            return _chunkJournal.TryGetValue(key, out var changes) && changes[^1].EntryDateTimeUtc > DateOfCurrentChunkLoadUtc;
        }
    }

    /// <summary>
    /// Merkt die von einer gemeinsamen Strukturänderung betroffenen Elemente zur Sicherung vor.
    /// </summary>
    public void MarkChunkItemsChanged(IReadOnlyCollection<string> keys) {
        lock (_saveLock) {
            _pendingChunkItems.UnionWith(keys);
            RegisterChange();
        }
    }

    /// <summary>
    /// Stempelt den Chunk des Chunk-Werts als zuletzt verwendet; steuert das
    /// Überspringen ungenutzter Chunks bei der periodischen Aktualisierung.
    /// </summary>
    public void TouchChunk(string chunkValue) {
        if (chunkValue is not { Length: > 0 }) { return; }

        _lastUsed[IHasChunkValueExtension.ChunkId(chunkValue)] = DateTime.UtcNow;
    }

    /// <summary>
    /// Disposed die Verwaltung: markiert sie als verworfen, trägt sie aus dem
    /// Watcher-Register aus und gibt die Inhalte frei.
    /// </summary>
    public void Dispose() {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Standard-Dispose-Ablauf: idempotent, markiert IsDisposed, trägt die
    /// Instanz aus dem Watcher-Register aus und gibt die Inhalte frei. Der
    /// Journal-Writer läuft nach dem Dispose, damit die von UnMasterMe
    /// geschriebenen Sätze in dieselbe, sauber mit EOF abgeschlossene
    /// Fragment-Datei landen und kein Stream-Handle offen bleibt.
    /// </summary>
    private void Dispose(bool disposing) {
        if (Interlocked.CompareExchange(ref _isDisposedFlag, 1, 0) != 0) { return; }
        if (!disposing) { return; }

        // Laufende Hintergrund-Vorgänge abschließen, bevor Zustand und Writer
        // freigegeben werden: Speicher-Task abwarten und die Reserve-Semaphore
        // gegen Reorganize/Komplettierung reservieren.
        WaitDiskOperationFinished();

        var reserved = false;
        try {
            reserved = _saveSemaphore.Wait(30000);
        } catch (ObjectDisposedException) { }

        IsDisposed = true;
        _ = Instances.TryRemove(this, out _);

        OnDisposed();

        Loading = null;
        Loaded = null;
        InvalidateView = null;
        RefreshDataSystems = null;
        Disposed = null;

        // Meister-Anspruch freigeben, BEVOR der Journal-Writer geschlossen wird:
        // Die Freigabe-Sätze landen in derselben, sauber mit EOF abgeschlossenen Datei.
        UnMasterMe();

        CloseWriter();

        if (reserved) {
            try {
                _saveSemaphore.Release();
            } catch (ObjectDisposedException) { }
        }
    }


    /// <summary>
    /// Liest die Sätze eines Undo-Blocks und verbucht sie eintragsweise in der
    /// Änderungs-Historie; sie werden auf Basis-Tiefe zurückgeschoben. Einträge,
    /// deren Fingerabdruck bereits verbucht ist, werden verworfen — so übersteht
    /// ein Nachladen desselben Inhalts die Historie ohne Dubletten.
    /// </summary>
    /// <param name="stream">Quell-Stream, positioniert hinter dem Steuer-Satz.</param>
    /// <param name="navDepth">Tiefe des Steuer-Satzes.</param>
    public void DeserializeUndo(Stream stream, int navDepth) {
        lock (UndoLock) {
            List<FragmentRecord>? entry = null;

            foreach (var undoRecord in FragmentRecord.ReadEntryRecords(stream, navDepth)) {
                // Die Historien-Sätze liegen eine Ebene unter dem Steuer-Satz;
                // der erste Satz eines Eintrags gehört auf Basis-Tiefe 0.
                var basisRecord = undoRecord.WithDepth(undoRecord.Depth - 1);

                if (basisRecord.Depth == 0 && entry is { Count: > 0 }) {
                    AddUndoEntry(entry);
                    entry = [];
                }

                entry ??= [];
                entry.Add(basisRecord);
            }

            if (entry is { Count: > 0 }) { AddUndoEntry(entry); }
        }
    }

    /// <summary>
    /// Injiziert den Journal-Eigentümer in einen Undo-Satz — ausschließlich in
    /// Meta-Sätze: Die Anzeige liest Benutzer und Zeit vom Blatt; Navigationssätze
    /// bleiben unverändert, damit die Dubletten-Erkennung (UndoEntryHash) für
    /// denselben Eintrag in Historie und Journal übereinstimmt.
    /// </summary>
    private static FragmentRecord WithJournalUser(FragmentRecord record, string user) => record.HasMeta ? record.WithUser(user) : record;

    /// <summary>
    /// Indiziert eingespielte Chunk-Änderungen und übernimmt jeden Eintrag einmal in die Historie.
    /// </summary>
    private void AddUndoEntry(IReadOnlyList<FragmentRecord> entry) {
        // Ein Snapshot kann die Historie bereits enthalten, obwohl die Chunk-Datei älter ist.
        if (entry[0] is { Entry: not null } first && IsChunkArea(first.LeafType) && ChunkItemKey(entry) is { Length: > 0 } key) {
            if (!_chunkJournal.TryGetValue(key, out var changes)) {
                changes = [];
                _chunkJournal.Add(key, changes);
            }
            var index = changes.Count;
            while (index > 0 && changes[index - 1].EntryDateTimeUtc > first.EntryDateTimeUtc) { index--; }
            changes.Insert(index, first);
        }
        if (!_undoEntryHashes.Add(UndoEntryHash(entry))) { return; }

        _undos.AddRange(entry);
    }

    /// <summary>
    /// Fingerabdruck eines Undo-Eintrags über alle seine Sätze; Basis der
    /// Dubletten-Erkennung beim Nachladen. Ohne den Benutzer: Journal-Dateien
    /// können den Benutzer anders repräsentieren (Kopf-Satz statt Meta) — der
    /// Fingerabdruck muss für denselben Eintrag in Datei und Historie gleich sein.
    /// </summary>
    private static string UndoEntryHash(IReadOnlyList<FragmentRecord> entry) {
        var sb = new System.Text.StringBuilder();

        foreach (var record in entry) {
            _ = sb.Append(record.Depth).Append(':')
                  .Append(record.ValueId).Append(':')
                  .Append((int)record.DataType).Append(':')
                  .Append(Convert.ToBase64String(record.ByteContent)).Append(':')
                  .Append(record.DateTimeUtc.Ticks).Append(':')
                  .Append(record.Comment).Append('#');
        }

        return sb.ToString();
    }

    /// <summary>
    /// Verwirft die gesamte Änderungs-Historie samt Dubletten-Merkern.
    /// </summary>
    public void ClearUndos() {
        lock (UndoLock) {
            _undos.Clear();
            _undoEntryHashes.Clear();
        }
    }

    /// <summary>
    /// Übernimmt die Änderungs-Historie einer Quell-Datei-Verwaltung (Kopier-Vorgang).
    /// Der nächste Basis-Snapshot trägt sie, damit die Historie einen Neustart übersteht.
    /// </summary>
    public void AdoptUndos(IReadOnlyList<FragmentRecord> historie) {
        if (historie is not { Count: > 0 }) { return; }

        lock (UndoLock) {
            _undos.AddRange(historie);
        }
    }

    /// <summary>
    /// Verständlicher Pfad eines Wert-Eintrags, universell für alle Domänen: je Stufe
    /// der über GetNameOf dynamisch gelieferte Name des Zahlraums und ihr Schlüssel;
    /// der ItemPath-Eintritt ersetzt den Kopf der Sammlung, z. B.
    /// „Row [R1] -> ColumnKey [Preis] -> UTF8Value_withoutSizeData“.
    /// </summary>
    public static string ChangePathOf<T>(List<FragmentRecord> entry) where T : IFragmentStoreable {
        List<string> stufen = [];

        for (var i = 0; i < entry.Count; i++) {
            var record = entry[i];
            var key = !record.HasMeta && record.DataType == FragmentDataType.String ? record.StringContent : string.Empty;
            var name = T.GetNameOf(CollectionsMarshal.AsSpan(entry)[..(i + 1)]);

            // Eintritt in einen benannten Eintrag (ItemPath mit Schlüssel): Name und
            // Schlüssel ersetzen den Kopf der Sammlung — „Rows -> ItemPath [R1]“ wird „Row [R1]“.
            if (record.TagType == FragmentTagType.ItemPath && key is { Length: > 0 } && stufen is { Count: > 0 }) {
                stufen[^1] = name + " [" + key + "]";
                continue;
            }

            stufen.Add(key is { Length: > 0 } ? name + " [" + key + "]" : name);
        }

        return string.Join(" -> ", stufen);
    }

    /// <summary>
    /// True, wenn die Datei geladen werden darf; reserviert sie für diesen
    /// Ladevorgang. Läuft bereits ein Ladevorgang derselben Datei, liefert die
    /// Methode false, und der Aufrufer bricht still ab.
    /// </summary>
    public bool AllowLoad(string filename) => FilesInLoad.TryAdd(filename, default);

    /// <summary>
    /// True, wenn diese Instanz temporärer Master werden darf: Datenstand frisch,
    /// kein CLI-Aufruf, nicht schreibgeschützt und kein fremder Meister-Anspruch aktiv.
    /// </summary>
    public bool AmITemporaryMaster() => !Generic.IsCli() && DataFreshEnough && !ReadOnly && ForeignMasterAllowsUs();

    /// <summary>
    /// Bestätigt den Master erst nach dem Schreiben. Beim Auffrischen bleibt der Erst-Stempel erhalten.
    /// </summary>
    public void MasterMe() {
        lock (_writerLock) {
            if (IsDisposed || ReadOnly || Develop.AllReadOnly || !ForeignMasterAllowsUs()) { return; }
            var now = DateTime.UtcNow;
            if (!WriteMasterClaim(false, now)) {
                IsMaster = false;
                return;
            }

            if (!IsMaster || now.Subtract(MasterSinceUtc).TotalMinutes >= MasterClaimMinutes) { MasterSinceUtc = now; }
            IsMaster = true;
        }
    }

    /// <summary>
    /// Versucht, diese Instanz zum Master zu machen, wenn sie es noch nicht ist
    /// und die Daten aktuell genug sind.
    /// </summary>
    public void TryToSetMeTemporaryMaster() {
        if (!IsMaster && AmITemporaryMaster()) { MasterMe(); }
    }

    /// <summary>
    /// Gibt den Anspruch mit der Unset-Kennung und einem zurückdatierten Stempel frei.
    /// </summary>
    public void UnMasterMe() {
        lock (_writerLock) {
            if (!IsMaster) { return; }
            IsMaster = false;
            if (!Develop.AllReadOnly && !ReadOnly) {
                _ = WriteMasterClaim(true, DateTime.UtcNow.AddMinutes(-2 * MasterClaimMinutes));
            }
        }
    }

    /// <summary>
    /// Schreibt die zusammengehörigen Steuer-Sätze in einem Zug.
    /// </summary>
    private bool WriteMasterClaim(bool release, DateTime timeUtc) {
        try {
            if (_writer is null && !release) { StartWriter(); }
            if (_writer is null) { return false; }

            using var ms = new MemoryStream();
            if (!FragmentRecord.Append(ms, 0, FragmentTagType.MasterUser, release ? "Unset: " + UserName : UserName) ||
                !FragmentRecord.Append(ms, 0, FragmentTagType.MasterTimeUtc, timeUtc)) { return false; }
            if (!release && (!FragmentRecord.Append(ms, 0, FragmentTagType.MasterApp, Develop.AppExe()) ||
                !FragmentRecord.Append(ms, 0, FragmentTagType.MasterMachine, Environment.MachineName) ||
                !FragmentRecord.Append(ms, 0, FragmentTagType.MasterId, MyId))) { return false; }

            ms.WriteTo(_writer);
            _writer.Flush();
            return true;
        } catch (Exception ex) {
            SetReadOnly();
            Develop.Message(ErrorType.Warning, this, ImageCode.Diskette, $"Master-Status konnte nicht gesichert werden: {Filename} — {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// True, wenn kein fremder Meister-Anspruch aktiv ist: Ein Anspruch zählt nur
    /// für andere Benutzer/Rechner/Instanzen und nur bis zum Ablauf von
    /// MasterClaimMinutes; eine „Unset“-Freigabe hebt ihn sofort auf.
    /// </summary>
    private bool ForeignMasterAllowsUs() {
        lock (_masterClaimLock) {
            if (_foreignMasterSinceUtc == DateTime.MinValue) { return true; }
            return DateTime.UtcNow.Subtract(_foreignMasterSinceUtc).TotalMinutes > MasterClaimMinutes;
        }
    }

    /// <summary>
    /// Lädt alle verfügbaren Daten-Chunks nach (Komplett-Scan); einzelne Chunks
    /// lädt EnsureLoaded gezielt nach. Mit count wird die Auswahl begrenzt:
    /// oldest=True nimmt die am längsten unangetasteten Chunks, sonst eine
    /// zufällige Auswahl — so erreicht ein Klient mit wenigen Zugriffen einen
    /// repräsentativen Datenstand. Bereits aktuelle Chunks werden übersprungen;
    /// neu geladene Daten melden sich über die Ereignisse an die Ansichten.
    /// </summary>
    /// <param name="oldest">True wird versucht, die ältesten Chunks zu laden.</param>
    /// <param name="count">Die Mindestanzahl der Chunks zum laden. -1 für alle.</param>
    public bool EnsureDataLoaded(bool oldest, int count) {
        if (IsDisposed || string.IsNullOrEmpty(Filename)) { return true; }

        // Während des Hintergrund-Speicherns kein Einspielen von Chunks — nur
        // der speichernde Thread selbst (Vorab-Laden in SaveChunks) darf laden.
        if (_savingThreadId != -1 && _savingThreadId != Environment.CurrentManagedThreadId) { return false; }

        if (GetAvailableChunkIds() is not { } chunkIds) { return false; }
        if (count < 0 && !_processedFile.IsEmpty) {
            chunkIds = [.. chunkIds.Union(_processedFile.Keys, StringComparer.OrdinalIgnoreCase)];
        }
        if (chunkIds.Count == 0) { return true; }

        if (count >= 0) {
            if (oldest) {
                chunkIds = chunkIds
                    .AsParallel()
                    .Select(id => (Id: id, MTime: GetChunkDirLastWriteUtc(GetChunkFolder(id))))
                    .OrderBy(x => x.MTime)
                    .Take(count)
                    .Select(x => x.Id)
                    .ToList();
            } else {
                chunkIds = [.. chunkIds.OrderBy(_ => Constants.GlobalRnd.Next()).Take(count)];
            }
        }

        OnLoading();
        var ok = LoadChunks(chunkIds, false, out var loaded);

        if (loaded && !IsDisposed) {
            OnRefreshDataSystems();
            OnInvalidateView();
            OnLoaded(false);
        }

        return ok;
    }

    /// <summary>
    /// Stellt sicher, dass der Chunk zum Chunk-Wert geladen ist; ohne
    /// Chunk-Verteilung liegt alles im Kopf-Fragment und es wird nichts geladen.
    /// </summary>
    /// <param name="chunk">Der Chunk-Wert der Zeile.</param>
    /// <param name="trustProcessedFile">True: bereits geladene Chunks (Eintrag in _processedFile)
    /// erzeugen keinen Verzeichniszugriff mehr — der Reload läuft ausschließlich
    /// über RefreshLoadedChunks. False: immer prüfen.</param>
    public OperationResult EnsureLoaded(string chunk, bool trustProcessedFile) {
        // Ohne Chunk-Verteilung gibt es keine Chunk-Ordner: Weder Nachladen
        // noch ein Ordner-Zugriff — auch nicht für den "_"-Chunk des leeren
        // Chunk-Werts. Nachladen von Altbeständen läuft über EnsureDataLoaded.
        if (ChunkPath is not { Count: > 0 }) { return OperationResult.SuccessFalse; }

        var chunkId = IHasChunkValueExtension.ChunkId(chunk);

        // Reload ignorieren: Der Chunk ist geladen und wird nicht erneut von der
        // Festplatte geprüft. Aktualität liefert RefreshLoadedChunks (Fenster).
        if (trustProcessedFile && _processedFile.ContainsKey(chunkId)) {
            _lastUsed[chunkId] = DateTime.UtcNow;
            return OperationResult.SuccessFalse;
        }

        var result = LoadChunkWithChunkId(chunkId, GetChunkFilesOrderedByTime(GetChunkFolder(chunkId), SuffixOfChunks), null);

        // Bei neuen Daten die Ansichten informieren (u. a. Spaltenbreiten neu berechnen).
        if (result.Value is true) { OnInvalidateView(); }

        return result;
    }

    /// <summary>
    /// Prüft die Edit-Sperre des Chunks des Chunk-Werts; ohne Wert entfällt die Prüfung.
    /// </summary>
    public string IsEditable(string chunk) {
        if (ChunkPath is not { Count: > 0 } || chunk is not { Length: > 0 }) { return string.Empty; }

        var chunkId = IHasChunkValueExtension.ChunkId(chunk);
        return CheckEditLock(chunkId, GetChunkFilesOrderedByTime(GetChunkFolder(chunkId), SuffixOfChunks));
    }

    /// <summary>
    /// True, wenn der Chunk des Chunk-Werts aktuell geladen ist (geparst wurde);
    /// ohne Chunk-Wert true. Es findet kein Nachladen statt.
    /// </summary>
    public bool ChunkIsLoaded(string chunk) {
        if (chunk is not { Length: > 0 }) { return true; }

        return _processedFile.ContainsKey(IHasChunkValueExtension.ChunkId(chunk));
    }

    /// <summary>
    /// Tiefe Prüfung vor der Bearbeitung des Chunks des Chunk-Werts:
    /// Edit-Sperre prüfen, den Chunk nachladen und per Claim die Rechte
    /// markieren — fremde Instanzen werden ab Bearbeitungsbeginn gesperrt,
    /// nicht erst mit der nächsten Speicherung.
    /// </summary>
    public string PrepareEdit(string chunk) {
        if (IsDisposed) { return "Objekt ist bereits freigegeben"; }
        if (Develop.AllReadOnly) { return string.Empty; }
        if (ChunkPath is not { Count: > 0 }) { return string.Empty; }
        if (ReadOnly) { return "Die Datei ist schreibgeschützt."; }

        var chunkId = IHasChunkValueExtension.ChunkId(chunk);

        var folder = GetChunkFolder(chunkId);

        // Der aktuelle Stand gilt für Sperrprüfung, Nachladen und Aufräumen.
        var chunkFiles = GetChunkFilesOrderedByTime(folder, SuffixOfChunks);
        if (chunkFiles is null) { return $"Chunk-Ordner konnte nicht gelesen werden: {folder}"; }

        if (CheckEditLock(chunkId, chunkFiles) is { Length: > 0 } f) { return f; }

        // Ohne Sperrzeit hat eine Reservierungsdatei keine Wirkung. Den aktuellen Stand trotzdem prüfen.
        if (EditLockSeconds <= 0) {
            var result = LoadChunkWithChunkId(chunkId, chunkFiles, null);
            return result.IsFailed ? result.FailedReason : string.Empty;
        }

        var newestFile = chunkFiles.FirstOrDefault();
        byte[]? rawBytes;
        string hash;
        if (newestFile is null) {
            // Für die erste Bearbeitung nur den leeren Stand reservieren.
            var content = GenerateContentToSave([], chunkId);
            rawBytes = content.Length == 0 ? null : content.ZipIt();
            if (rawBytes is not { Length: > 0 }) { return "Leerer Chunk konnte nicht erzeugt werden."; }
            hash = Generic.GetSHA256HashString(ChunkCompareBasis(content));
            if (IO.CreateDirectory(folder).IsFailed) { return $"Chunk-Ordner konnte nicht angelegt werden: {folder}"; }
        } else {
            // Bereits markiert: Die neueste Datei ist frisch und von dieser Instanz.
            if (ExtractDateFromFileName(newestFile) is { } fileDate
                && DateTime.UtcNow.Subtract(fileDate).TotalSeconds < EditLockSeconds
                && IsFileFromCurrentUser(newestFile)) {
                var result = LoadChunkWithChunkId(chunkId, chunkFiles, null);
                return result.IsFailed ? result.FailedReason : string.Empty;
            }

            var read = ReadChunkFile(chunkId, newestFile, out rawBytes);
            if (read.IsFailed) { return read.FailedReason; }
            if (rawBytes is null || read.Value is not byte[] content) { return $"Chunk '{chunkId}' ist unvollständig."; }
            var loaded = LoadChunkWithChunkId(chunkId, chunkFiles, read);
            if (loaded.IsFailed) { return loaded.FailedReason; }
            hash = Generic.GetSHA256HashString(ChunkCompareBasis(content));
        }

        using var claim = IO.TryLockDirectory(folder);
        if (claim is null) { return $"Chunk '{chunkId}' kann nicht für die Bearbeitung gesperrt werden."; }
        if (IsDisposed || ReadOnly || !DeleteAllowed || Owner is IDisposableExtended { IsDisposed: true } ||
            (newestFile is not null && (!_lastContentHash.TryGetValue(chunkId, out var previous) || hash != previous)) ||
            GetChunkFilesOrderedByTime(folder, SuffixOfChunks) is not { } current ||
            !string.Equals(current.FirstOrDefault(), newestFile, StringComparison.OrdinalIgnoreCase)) {
            return $"Der Chunk '{chunkId}' wurde während des Ladens geändert.";
        }

        var claimedPath = $"{folder}{GenerateChunkTimestamp()}.{SuffixOfChunks}";
        if (newestFile is not null && ExtractDateFromFileName(claimedPath) <= ExtractDateFromFileName(newestFile)) { return "Zeitstempel des Chunks ist nicht aktuell."; }
        if (IO.WriteAllBytes(claimedPath, rawBytes, false, false).IsFailed) { return $"Claim-Datei konnte nicht erstellt werden: {claimedPath}"; }

        // Buchhaltung: Der Claim trägt denselben Inhalt wie der geladene Stand.
        _processedFile[chunkId] = claimedPath;
        _lastContentHash[chunkId] = hash;
        _lastUsed[chunkId] = DateTime.UtcNow;

        CleanupOldChunkFiles(chunkFiles);

        return string.Empty;
    }

    /// <summary>
    /// Stellt die Ablage nach einer Änderung der Chunk-Spalte neu: Diese Instanz
    /// übernimmt den Master-Stempel, es folgt eine sofortige Komplettierung und
    /// mit Chunk-Spalte das Schreiben aller Daten-Chunks; ohne Chunk-Spalte
    /// werden alle Chunk-Ordner gelöscht. Vorab werden alle Daten-Chunks
    /// nachgeladen, damit keine nur in Chunk-Dateien liegende Zeile verloren
    /// geht; mit fehlgeschlagenem Nachladen wird nichts verändert. Läuft
    /// synchron — der Aufrufer wartet auf das Ergebnis. Ein laufender
    /// Hintergrund-Speicher-Task wird dabei abgewartet. Liefert leer bei Erfolg,
    /// sonst den Abbruch-Grund.
    /// </summary>
    public string Reorganize() {
        if (IsDisposed || Develop.AllReadOnly) { return string.Empty; }

        // Gegen Save und Komplettierung im Hintergrund serialisiert: Warten ist
        // hier gewollt — der Aufrufer bekommt das Ergebnis der Neuverteilung.
        var reserved = false;
        try {
            reserved = _saveSemaphore.Wait(60000);
        } catch (ObjectDisposedException) { return string.Empty; }

        if (!reserved) { return $"Reorganize abgebrochen: Auf '{Filename}' läuft weiterhin ein anderer Speichervorgang."; }

        try {
            return ReorganizeCore();
        } finally {
            try {
                _saveSemaphore.Release();
            } catch (ObjectDisposedException) { }
        }
    }

    /// <summary>
    /// Schreibt den aktuellen Speicherstand als neuen Basis-Snapshot und setzt
    /// die eigene Journal-Verwaltung zurück; gegen laufende Speicherung
    /// serialisiert. Liefert leer bei Erfolg, sonst den Fehler. Einige
    /// Änderungen erzeugen keine Journal-Sätze (z. B. der stille Kopier-Stand
    /// von Table.Update) — nur ein neuer Basis-Stand sichert sie dauerhaft.
    /// </summary>
    public string RenewBaseSnapshot() {
        if (IsDisposed) { return "Objekt ist bereits freigegeben"; }

        var reserved = false;
        try {
            reserved = _saveSemaphore.Wait(60000);
        } catch (ObjectDisposedException) { return "Objekt ist bereits freigegeben"; }

        if (!reserved) { return $"Auf '{Filename}' läuft weiterhin ein anderer Speichervorgang."; }

        try {
            return RenewBaseSnapshotCore();
        } finally {
            try {
                _saveSemaphore.Release();
            } catch (ObjectDisposedException) { }
        }
    }

    /// <summary>
    /// Eigentlicher Basis-Stand-Ablauf; nur unter der Reserve-Semaphore aufrufen.
    /// Mit Chunk-Spalte werden vorab alle Daten-Chunks aus dem Speicherstand
    /// geschrieben; ohne Chunk-Spalte liegen alle Zeilen im Snapshot und alte
    /// Chunk-Ordner werden entfernt.
    /// </summary>
    private string RenewBaseSnapshotCore() {
        // Vor dem Räumen der Chunk-Ordner: Ein schreibgeschütztes Objekt darf
        // keinen Bestand löschen, der danach nicht neu geschrieben werden kann.
        if (ReadOnly) { return "Die Datei ist schreibgeschützt."; }

        // Unausgelesene Fragmente: Nichts löschen und nicht komplettieren —
        // der nächste erfolgreich abgeschlossene Lese-Durchlauf erlaubt es wieder.
        if (!DeleteAllowed) { return "Fragmente sind noch nicht vollständig ausgelesen — Löschen und Komplettieren sind ausgesetzt."; }

        var chunkFolder = BaseChunkFolder();
        var hasChunkPath = ChunkPath is { Count: > 0 };
        if (InitialSavePending && IO.CreateDirectory(chunkFolder).IsFailed) { return "Datenordner konnte nicht erstellt werden."; }

        if (!hasChunkPath && !_processedFile.IsEmpty && CheckChunkLocks(true) is { Length: > 0 } conflict) { return conflict; }
        if (hasChunkPath) {
            // Neue Stände zuerst veröffentlichen. Bei einem Schreibfehler bleiben die alten Dateien erhalten.
            var chunkError = SaveChunks(true);

            if (!string.IsNullOrEmpty(chunkError)) { return chunkError; }
        }

        var opr = PrepareNewSnapshot(out var changeAtStart);

        if (opr.IsFailed) { return opr.FailedReason; }

        if (opr.Value is not byte[] content) { return OperationResult.FailedInternalError.FailedReason; }

        var f = WriteSnapshotFile(content, changeAtStart);

        if (!string.IsNullOrEmpty(f)) { return f; }

        if (IsDisposed) { return "Objekt ist bereits freigegeben"; }

        // Die eigene Komplettierung ist der neue Basis-Stand des Speichers.
        _loadedSnapshotUtcDate = LastSaveMainFileUtcDate;

        CloseWriter();
        StartWriter();

        MasterNeeded = false;
        _filesNotIncluded.Clear();

        // Ohne Chunk-Spalte stehen die übernommenen Zeilen jetzt im Kopf-Snapshot.
        if (!hasChunkPath && !RemoveAllChunkFolders()) {
            return "Nicht alle übernommenen Chunk-Dateien konnten sicher entfernt werden.";
        }

        // Der Snapshot entspricht dem Speicherstand; eine ausstehende
        // Erstanlage ist damit erledigt.
        InitialSavePending = false;
        MainLoadDone = true;

        return string.Empty;
    }

    /// <summary>
    /// Eigentlicher Reorganize-Ablauf; nur unter der Reserve-Semaphore aufrufen.
    /// Liefert leer bei Erfolg, sonst den Abbruch-Grund.
    /// </summary>
    private string ReorganizeCore() {
        if (IsDisposed || Develop.AllReadOnly) { return string.Empty; }

        // Fremde Snapshots nach dem eigenen Lade-Stand: Der Speicher kann deren
        // absorbierte Journal-Einträge fehlen — erst neu laden, dann neu verteilen.
        if (!InitialSavePending && LastSaveMainFileUtcDate.Subtract(_loadedSnapshotUtcDate).TotalSeconds > JournalToleranceSeconds) {
            return "Reorganize abgebrochen: Der Kopf-Stand von '" + Filename + "' wurde seit dem eigenen Laden fremd komplementiert. Tabelle neu laden.";
        }

        // Eigenes Gedächtnis zu alt: Ohne frische Journal-Lesung fehlen fremde
        // Einträge der letzten Minuten im Speicher. Das Komplett-Schreiben würde
        // sie zurückrollen und deren spätes Einspielen dauerhaft verhindern.
        if (DateTime.UtcNow.Subtract(_isInCache).TotalSeconds > JournalToleranceSeconds) {
            return "Reorganize abgebrochen: Der Stand von '" + Filename + "' wird seit mehr als " + JournalToleranceSeconds + " Sekunden nicht mit den Journalen abgeglichen.";
        }

        if (!EnsureDataLoaded(true, -1)) {
            return "Reorganize abgebrochen: Nicht alle Chunks von '" + Filename + "' konnten geladen werden.";
        }

        MasterMe();

        // Sofortige Komplettierung statt des zeitgesteuerten Komplettstands; die
        // Routine schreibt bei Chunk-Spalte vorab alle Daten-Chunks und erzeugt
        // den Kopf-Snapshot erst, wenn das Schreiben gelang.
        var fehl = RenewBaseSnapshotCore();

        if (!string.IsNullOrEmpty(fehl)) { return "Komplettierung fehlgeschlagen: " + fehl; }

        if (IsDisposed) { return string.Empty; }

        OnInvalidateView();

        if (ChunkPath is { Count: > 0 }) { return string.Empty; }

        SaveRequired = true;
        return string.Empty;
    }


    /// <summary>
    /// Prüft vor einer Neuverteilung alle Sperren und bei Bedarf den vollständig geladenen Stand.
    /// </summary>
    public string CheckChunkLocks(bool compareLoaded) {
        if (IsDisposed || ReadOnly) { return "Die Datei ist schreibgeschützt."; }
        if (GetAvailableChunkIds() is not { } ids) { return "Die Chunk-Ordner sind nicht vollständig erreichbar."; }
        foreach (var id in ids.Union(_processedFile.Keys, StringComparer.OrdinalIgnoreCase)) {
            var files = GetChunkFilesOrderedByTime(GetChunkFolder(id), SuffixOfChunks);
            if (CheckEditLock(id, files) is { Length: > 0 } error) { return error; }
            if (compareLoaded && files is { Count: > 0 } && (!_processedFile.TryGetValue(id, out var loaded) ||
                !string.Equals(loaded, files[0], StringComparison.OrdinalIgnoreCase))) {
                return $"Der Chunk '{id}' hat sich während der Neuverteilung geändert.";
            }
        }
        return string.Empty;
    }

    /// <summary>
    /// Entfernt nur die übernommenen Chunk-Dateien. Der Kopf und fremde Dateien bleiben erhalten.
    /// </summary>
    private bool RemoveAllChunkFolders() {
        foreach (var (chunkId, lastFile) in _processedFile) {
            var folder = GetChunkFolder(chunkId);
            using (var claim = IO.TryLockDirectory(folder)) {
                if (claim is null) { return false; }
                var files = GetChunkFilesOrderedByTime(folder, SuffixOfChunks);
                if (!DeleteAllowed || files is not { Count: > 0 } ||
                    !string.Equals(lastFile, files[0], StringComparison.OrdinalIgnoreCase) ||
                    CheckEditLock(chunkId, files).Length > 0) { return false; }

                foreach (var file in files) {
                    if (!ExtractDateFromFileName(file).HasValue) { return false; }
                }

                try {
                    if (IO.GetFileInfo(lastFile)?.Directory is not { } dir || dir.Attributes.HasFlag(FileAttributes.ReparsePoint)) { return false; }
                } catch (IOException) {
                    return false;
                } catch (UnauthorizedAccessException) {
                    return false;
                }
                for (var i = files.Count - 1; i >= 0; i--) {
                    if (!IO.DeleteFile(files[i], false)) { return false; }
                }
            }

            IO.DeleteEmptyDir(folder);
            _processedFile.TryRemove(chunkId, out _);
            _storedChunkItems.TryRemove(chunkId, out _);
            _lastUsed.TryRemove(chunkId, out _);
            _lastContentHash.TryRemove(chunkId, out _);
        }
        return true;
    }

    /// <summary>
    /// Liefert die dateirelevanten Gründe, warum das Objekt aktuell nicht
    /// editierbar ist: Lade-Zustand, laufende Speicherung und kritische
    /// Prozesse; das Chunk-Arbeitsverzeichnis muss beschreibbar sein. Der
    /// Schreibschutz (ReadOnly) wird separat geprüft.
    /// </summary>
    public string EditableError(bool isloading) {
        if (IsDisposed) { return "Objekt ist bereits freigegeben"; }
        if (ReadOnly) { return "Die Datei ist schreibgeschützt."; }

        // Während des Hintergrund-Speicherns: keine Skripte, Zell-Änderungen und
        // Editoren; nur der speichernde Thread selbst läuft durch diese Prüfung.
        // Kurzes Speichern wird statt einer Ablehnung begrenzt abgewartet — eine
        // Abweisung erzeugt beim Aufrufer nur Rollback und Wiederholungsaufwand.
        // Ein bereits begonnener Journal-Eintrag hält die Sperre, die der Speicher-Thread zum Flush braucht.
        if (_savingThreadId != -1 && _savingThreadId != Environment.CurrentManagedThreadId && !Monitor.IsEntered(_writerLock)) {
            for (var warte = 0; warte < 50 && _savingThreadId != -1; warte++) {
                Develop.Message(ErrorType.Info, this, ImageCode.Auge, "Warte auf Speicherzugriff");
                lock (_saveLock) {
                    if (_savingThreadId == -1) { break; }
                    Monitor.Wait(_saveLock, 200);
                }
            }
            if (_savingThreadId != -1 && _savingThreadId != Environment.CurrentManagedThreadId) { return "Tabelle wird gerade gespeichert."; }
            if (IsDisposed || ReadOnly) { return "Die Datei ist schreibgeschützt."; }
        }

        // Zentrale Versions-Abfrage: Neuere Dateien werden weder bearbeitet noch
        // gespeichert und auch nicht mit Journal-Einträgen angereichert.
        if (Owner.VersionError() is { Length: > 0 } versionFehler) { return versionFehler; }

        // Eine frische Erstanlage ist vollständig im Speicher; der erste Save()
        // erzeugt die Datei und setzt MainLoadDone.
        if (!isloading && !MainLoadDone && !InitialSavePending) { return "Laden noch nicht abgeschlossen"; }
        if (!isloading && MainLoadDone && !DeleteAllowed && Volatile.Read(ref _isRefreshing) == 0) {
            return "Der Datenstand ist unvollständig. Bitte erneut laden.";
        }

        if (string.IsNullOrEmpty(Filename)) { return "Fragmentpfad nicht gesetzt."; }

        if (Volatile.Read(ref _doingChanges) > 0) { return "Aktuell läuft ein kritischer Prozess, Änderungen werden nachgeladen."; }

        // Frische Erstanlage: Der Ordner fehlt noch und wird vom ersten Save() angelegt.
        // Existenz-Prüfung mit TTL: Der periodische Tick ruft diese Prüfung sonst alle
        // 2 Sekunden pro Tabelle — ein unnötiger Metadaten-Roundtrip auf Netzlaufwerken.
        if (DateTime.UtcNow.Subtract(_chunkFolderCheckUtc).TotalSeconds >= 60) {
            _chunkFolderExisted = IO.DirectoryExists(BaseChunkFolder());
            _chunkFolderCheckUtc = DateTime.UtcNow;
        }

        // CanWriteInDirectory legt eine Prüfdatei an. Eine CLI-Vorschau darf auch auf Lesemedien laufen.
        if (Develop.AllReadOnly && Generic.IsCli()) { return string.Empty; }
        if (!_chunkFolderExisted) {
            if (InitialSavePending) { return string.Empty; }
            _chunkFolderCheckUtc = DateTime.MinValue;
            return "Der Datenordner ist nicht erreichbar.";
        }

        var opr = IO.CanWriteInDirectory(BaseChunkFolder());

        return opr.IsFailed ? opr.FailedReason : string.Empty;
    }

    /// <summary>
    /// Liest den Objekt-Baum aus dem übergebenen Inhalt. Vorab werden
    /// Erzeuger-Stempel und Format-Version aus den Kopf-Sätzen erfasst; eine
    /// abweichende Format-Version bricht ab.
    /// </summary>
    private bool ParseMainContent(Stream stream) {
        if (!ReadCreationStamp(stream)) { return false; }

        // Deserialize unterdrückt die Ereignisse. Eine parallele Eingabe muss ihr Journal behalten.
        lock (Owner.EventSuppressor) {
            return !IsDisposed && Owner.Deserialize(stream, 0) && stream.Position == stream.Length &&
                   !IsDisposed && Owner is not IDisposableExtended { IsDisposed: true };
        }
    }

    /// <summary>
    /// Erzeugt die Dateidaten mit Erzeuger-Stempel und der gewählten Historie
    /// oder einen leeren Chunk. Ungültige Inhalte liefern keine Bytes.
    /// </summary>
    private byte[] GenerateContentToSave(List<FragmentRecord> undos, string? emptyChunkId) {
        using var ms = new MemoryStream();

        if (!FragmentRecord.Append(ms, 0, FragmentTagType.FileCreateUser, _createUser is { Length: > 0 } u ? u : UserName) ||
            !FragmentRecord.Append(ms, 0, FragmentTagType.FileCreateTimeUtc, _createTimeUtc > DateTime.MinValue ? _createTimeUtc : DateTime.UtcNow)) { return []; }

        if (emptyChunkId is not null) {
            if (ChunkPath is not [var area] ||
                !FragmentRecord.AppendData(ms, 0, area, FragmentDataType.String, [], null) ||
                !FragmentRecord.Append(ms, 1, FragmentTagType.ItemListChunk, emptyChunkId) ||
                !FragmentRecord.Append(ms, 0, FragmentTagType.Eof, string.Empty)) { return []; }
            return ms.ToArray();
        }

        // Version-Kennung und Kennwort als standardisierte Kopf-Werte; ohne
        // Kennwort bleibt der Satz weg, dann gilt beim Laden: entsperrt.
        if (Owner.CurrentVersion is { Length: > 0 } versionTag && !FragmentRecord.Append(ms, 0, FragmentTagType.VersionTag, versionTag)) { return []; }

        if (Password is { Length: > 0 } && !FragmentRecord.Append(ms, 0, FragmentTagType.Password, Password)) { return []; }

        return Owner.Serialize(ms, 0, Owner.TypeName, undos) ? ms.ToArray() : [];
    }

    /// <summary>
    /// Liest Erzeuger-Stempel (FileCreateUser, FileCreateTimeUtc) und Format-Version aus
    /// den Kopf-Sätzen des Streams und setzt die Stream-Position danach zurück,
    /// damit der Inhalt unverändert weitergelesen werden kann. Liefert false bei
    /// einer abweichenden Format-Version; ohne Versions-Satz (Fragment-Journal-
    /// Einträge) wird akzeptiert.
    /// </summary>
    private bool ReadCreationStamp(Stream stream) {
        var start = stream.Position;
        string? createUser = null;
        var createTimeUtc = DateTime.MinValue;
        var serializerVersion = string.Empty;

        while (FragmentRecord.TryReadNext(stream, null) is { } record) {
            if (!record.IsFileTag) { break; }

            switch (record.TagType) {
                case FragmentTagType.FileCreateUser:
                    createUser = record.StringContent;
                    break;
                case FragmentTagType.FileCreateTimeUtc:
                    createTimeUtc = record.DateTimeContent;
                    break;
                case FragmentTagType.SerializerVersion:
                    serializerVersion = record.StringContent;
                    break;
            }
        }

        stream.Position = start;

        // Fremde Format-Version (alter Bestand, neuere Anwendung): gar nicht erst
        // in die Klassen-Parser lassen, sonst knallen fremde Satz-Layouts im Deep-Parse.
        if (serializerVersion is { Length: > 0 } v && !string.Equals(v, FragmentRecord.SerializerVersionCurrent, StringComparison.Ordinal)) { return false; }

        if (createUser is { Length: > 0 } u) {
            _createUser = u;
            _createTimeUtc = createTimeUtc;
        }

        return true;
    }

    /// <summary>
    /// Liest die Kopf-Datei und legt sie nur bei bestätigtem Fehlen an.
    /// </summary>
    private byte[]? EnsureHeadFileExists() {
        if (Filename is not { Length: > 0 }) { return null; }

        var result = IO.ReadAllBytes(Filename, 5);
        if (result.Value is byte[] vorhanden) { return vorhanden; }
        if (result.FailedReason != IO.FileMissing) { return null; }

        // Bei paralleler Erstanlage den fremden Kopf prüfen, niemals überschreiben.
        return WriteHeadFile(false) ?? IO.ReadAllBytes(Filename, 5).Value as byte[];
    }

    /// <summary>
    /// Schreibt den Standard-Kopf mit Typ-Satz und EOF.
    /// </summary>
    public byte[]? WriteHeadFile(bool overwrite) {
        if (Filename is not { Length: > 0 }) { throw Develop.DebugError("Dateiname für die Kopf-Datei fehlt."); }

        using var ms = new MemoryStream();

        // Bewusst nur Kopf-Sätze und kein Eigentümer-Content: Die Daten liegen im
        // Arbeitsunterordner; HasValidHead lehnt Dateien mit Daten-Sätzen ab.
        var allok = FragmentRecord.AppendStandardHead(ms, nameof(SaveableFile));
        allok &= FragmentRecord.Append(ms, 0, FragmentTagType.Eof, string.Empty);
        if (!allok) { throw Develop.DebugError("Kopf-Datei konnte nicht erzeugt werden."); }

        var bytes = ms.ToArray();
        var opr = IO.WriteAllBytes(Filename, bytes, false, overwrite);
        return opr.IsFailed ? null : bytes;
    }

    /// <summary>
    /// Schreibt den Standard-Kopf und ersetzt einen vorhandenen Inhalt.
    /// </summary>
    public void WriteHeadFile() {
        if (WriteHeadFile(true) is null) { throw Develop.DebugError("Kopf-Datei konnte nicht geschrieben werden: " + Filename); }
    }

    public static OperationResult ReserveNewDataFolder(string filename) {
        if (Develop.AllReadOnly) { return OperationResult.Failed("Schreibschutz aktiv."); }
        var folder = Path.ChangeExtension(filename, null);
        if (IO.FileExists(filename) || IO.DirectoryExists(filename) || IO.DirectoryExists(folder) || IO.FileExists(folder)) {
            return OperationResult.Failed("Zieldatei oder Datenordner bereits vorhanden: " + filename);
        }

        var temp = Path.Combine(filename.FilePath(), Path.GetRandomFileName());
        var created = IO.CreateDirectory(temp);
        if (created.IsFailed) { return created; }
        if (IO.DirectoryMove(temp, folder, false)) { return OperationResult.Success; }

        IO.DeleteEmptyDir(temp);
        return OperationResult.Failed("Datenordner konnte nicht exklusiv angelegt werden: " + folder);
    }

    /// <summary>
    /// True, wenn der Inhalt ein gültiger Fragment-Baum mit aktuellem
    /// Format-Stempel ist. False bei leerem oder ungültigem Inhalt und
    /// bei fremden Format-Versionen. Läuft bewusst ohne Instanz: die Gültigkeit
    /// entscheidet, ob die Datei überhaupt geladen wird.
    /// </summary>
    public static bool HasValidHead(byte[]? bytes) {
        if (bytes is not { Length: > 0 } || !FragmentRecord.HasValidEofMarker(bytes)) { return false; }

        using var ms = new MemoryStream(bytes, 0, bytes.Length, false, true);
        var version = false;

        while (FragmentRecord.TryReadNext(ms, null) is { } record) {
            if (!record.IsFileTag) { return false; } // Daten-Sätze gehören nicht in die Kopf-Datei

            if (record.TagType == FragmentTagType.SerializerVersion) {
                if (!string.Equals(record.StringContent, FragmentRecord.SerializerVersionCurrent, StringComparison.Ordinal)) { return false; }
                version = true;
            } else if (record.TagType == FragmentTagType.Eof) {
                return version && ms.Position == ms.Length;
            }
        }

        return false;
    }

    /// <summary>
    /// True, wenn die Kopf-Datei ein gültiger Fragment-Baum mit aktuellem
    /// Format-Stempel ist.
    /// </summary>
    public static bool HasValidHead(string filename) {
        if (filename is not { Length: > 0 }) { return false; }

        return HasValidHead(IO.ReadAllBytes(filename, 5).Value as byte[]);
    }

    #endregion

    #region Speichern

    /// <summary>
    /// Startet die Speicherung im Hintergrund und bündelt weitere Anforderungen bis zum nächsten Durchlauf.
    /// </summary>
    public OperationResult Save() {
        if (ReadOnly && (SaveRequired || !DeleteAllowed)) { return OperationResult.Failed("Die Datei ist schreibgeschützt."); }
        if (Develop.AllReadOnly || !SaveRequired) { return OperationResult.Success; }

        lock (_saveLock) {
            if (IsDisposed) { return OperationResult.Failed("Objekt ist bereits freigegeben"); }
            if (_saveTask is { IsCompleted: false }) {
                _saveAgain = true;
            } else {
                _saveTask = Task.Run(SavePending);
            }
        }

        return OperationResult.Success;
    }

    private void SavePending() {
        while (true) {
            try {
                var result = SaveCore();
                if (result.IsRetryable) {
                    Develop.Message(ErrorType.Warning, this, ImageCode.Diskette, $"Speichern von {Filename} verschoben: {result.FailedReason}");
                }
            } catch (Exception ex) {
                Develop.Message(ErrorType.Warning, this, ImageCode.Diskette, $"Speichern von {Filename} fehlgeschlagen: {ex.Message}");
            }

            lock (_saveLock) {
                if (!_saveAgain || !SaveRequired || IsDisposed || ReadOnly) {
                    _saveAgain = false;
                    _saveTask = null;
                    return;
                }
                _saveAgain = false;
            }
        }
    }


    /// <summary>
    /// Wartet auf laufende Speicherungen und Komplettierungen einschließlich Folgeaufträgen.
    /// </summary>
    public void WaitDiskOperationFinished() {
        while (true) {
            Task t;
            lock (_saveLock) {
                // Ein Ereignis auf dem ausführenden Thread darf nicht auf den eigenen Auftrag warten.
                if (Task.CurrentId is { } id && (id == _saveTask?.Id || id == _completionTask?.Id)) { return; }
                if (_completionTask is { IsCompleted: false } completion) {
                    t = completion;
                } else if (_saveTask is { IsCompleted: false } save) {
                    t = save;
                } else {
                    return;
                }
            }

            // Während des Wartens kann eine weitere Speicherung angefordert worden sein.
            if (t.Wait(TimeSpan.FromSeconds(5))) { continue; }

            Develop.Message(ErrorType.Info, null, ImageCode.Diskette, $"Warte auf das Speichern von '{Filename}'...");
            Develop.DoEvents();
        }
    }

    /// <summary>
    /// Eigentlicher Speicher-Ablauf im Hintergrund-Task: Kopf-Teil und
    /// Daten-Chunks schreiben. Mit Reserve-Semaphore gegen Reorganize und
    /// Komplettierung serialisiert; Fehler werden gemeldet und SaveRequired
    /// bleibt aktiv, damit ein erneuter Versuch die Daten nachholt. Während
    /// des Ablaufs sind Skripte, Zell-Änderungen und Editoren der eigenen
    /// Tabelle über EditableError blockiert.
    /// </summary>
    private OperationResult SaveCore() {
        if (!SaveRequired) { return OperationResult.Success; }
        if (IsDisposed) { return OperationResult.Failed("Objekt ist bereits freigegeben"); }

        // Nach einem Lesefehler dürfen erst ein vollständiger Abgleich und die erneute
        // Prüfung der Chunk-Stände das Schreiben wieder freigeben.
        if (!DeleteAllowed && !Refresh(false)) {
            return OperationResult.FailedRetryable("Daten noch nicht vollständig geladen.");
        }

        // Mit Reserve-Semaphore gegen Reorganize und Komplettierung serialisiert:
        // Ein angestoßenes Speichern wartet begrenzt auf die Freigabe, statt den
        // Vorgang still ausfallen zu lassen — der Nachhol-Tick kommt unter Last
        // zu unzuverlässig, und bei Programmende blieben Chunk-Schreiben stehen.
        if (!_saveSemaphore.Wait(5000)) {
            return OperationResult.FailedRetryable("Anderer Speichervorgang läuft");
        }

        // Ein halber Journal-Stand darf nie zur Grundlage eines Snapshots werden.
        lock (_saveLock) {
            if (_doingChanges != 0 || IsDataReloading) {
                _ = _saveSemaphore.Release();
                return OperationResult.FailedRetryable("Fragments-Einspielung läuft");
            }
            _savingThreadId = Environment.CurrentManagedThreadId;
        }

        // Checker-Tick (Skripte) für die Dauer des Speicherns anhalten.
        PauseTimer();

        try {
            var result = SaveInternal();
            OnInvalidateView();

            if (!string.IsNullOrEmpty(result)) {
                Develop.Message(ErrorType.Warning, this, ImageCode.Diskette, $"Speichern von {Filename} fehlgeschlagen: {result}");
                return OperationResult.Failed(result);
            }
        } catch (Exception ex) {
            Develop.Message(ErrorType.Warning, this, ImageCode.Diskette, $"Speichern von {Filename} fehlgeschlagen: {ex.Message}");
            return OperationResult.Failed(ex);
        } finally {
            lock (_saveLock) {
                _savingThreadId = -1;
                Monitor.PulseAll(_saveLock);
            }
            ResumeTimer();
            _ = _saveSemaphore.Release();
        }

        return OperationResult.Success;
    }

    /// <summary>
    /// Interner Speicheraufruf: Der Kopf-Teil erzeugt bei der Erstanlage einen
    /// Snapshot und flusht danach nur die Journale; danach werden die
    /// Daten-Chunks write-once geschrieben. Chunks, die durch eine fremde
    /// Edit-Sperre blockiert sind oder nicht geladen werden konnten, werden
    /// übersprungen — SaveRequired bleibt aktiv, der nächste Versuch holt
    /// sie nach.
    /// </summary>
    private string SaveInternal() {
        // Speicher-Willen-Zähler am Start merken: Jeder während des Speicherns
        // eintreffende MarkChanged-Ruf muss den Bedarf am Ende aufrecht erhalten.
        var markChangedAtStart = ChangeCount;

        // Bei einer gezielten Konvertierung nur die ausgewählten Chunks schreiben.
        if (InitialSavePending || ScopedSaveChunkIds is null) {
            var headError = SaveHeadInternal();
            if (!string.IsNullOrEmpty(headError)) { return headError; }
        }

        var chunkError = SaveChunks(false);
        if (!string.IsNullOrEmpty(chunkError)) { return chunkError; }

        // Nur den vollständig geschriebenen Stand quittieren, einschließlich aller Chunks.
        lock (_saveLock) {
            if (!ReadOnly && markChangedAtStart == _markChangedCount) {
                _pendingChunkItems.Clear();
                _saveAllChunks = false;
                SaveRequired = false;
            }
        }
        return string.Empty;
    }

    /// <summary>
    /// Interner Speicheraufruf des Kopf-Teils: Bei der Erstanlage wird ein Snapshot
    /// erzeugt, danach werden nur die Journale geflusht — Änderungen landen als
    /// Fragmente, nie als Überschreiben einer Datei.
    /// </summary>
    private string SaveHeadInternal() {
        // Vor jedem Schreibzugriff prüfen: Ein schreibgeschütztes Objekt schreibt
        // weder einen Snapshot noch einen Journal-Flush.
        if (ReadOnly) { return "Die Datei ist schreibgeschützt."; }

        if (InitialSavePending) {
            var opr = PrepareNewSnapshot(out var changeAtStart);

            if (opr.IsFailed) { return opr.FailedReason; }
            if (opr.Value is not byte[] content) { return OperationResult.FailedInternalError.FailedReason; }

            var f = WriteSnapshotFile(content, changeAtStart);
            if (!string.IsNullOrEmpty(f)) { return f; }

            // Die Kopf-Datei erst nach dem Snapshot sicherstellen: Bricht die
            // Erstanlage ab, bleibt kein Kopf-Stub ohne Daten-Snapshot zurück.
            if (!HasValidHead(EnsureHeadFileExists())) { return "Kopf-Datei konnte nicht gesichert werden."; }

            // Der Erstanlage-Snapshot ist der Basis-Stand des Speichers.
            _loadedSnapshotUtcDate = LastSaveMainFileUtcDate;
            InitialSavePending = false;
            MainLoadDone = true; // der Snapshot entspricht jetzt dem Speicherstand
            return string.Empty;
        }

        if (_writer is null) {
            // Ohne offenen Writer existieren keine eigenen Journal-Einträge —
            // ein frisch geladener, unveränderter Stand hat nichts zu speichern.
            // SaveRequired räumt das Ende von SaveInternal weg, nachdem die
            // Daten-Chunks geprüft wurden.
            return string.Empty;
        }

        try {
            Develop.Message(ErrorType.Info, null, ImageCode.Diskette, $"Speichere '{Filename.FileNameWithoutSuffix()}'");

            lock (_writerLock) {
                if (_writer is null) { return string.Empty; }
                _writer.Flush(true);
            }
            return string.Empty;
        } catch (Exception ex) {
            return ex.Message;
        }
    }

    #endregion

    #region Kopf-Journal

    /// <summary>
    /// Stellt sicher, dass die Daten aktuell sind: Ein neuerer fremder
    /// Komplettstand ersetzt den Speicherstand, die Kopf-Journale aller
    /// Benutzer werden nachgeladen und die geladenen Daten-Chunks auf
    /// neuere Dateien geprüft.
    /// </summary>
    /// <returns>True, wenn die Daten aktuell sind oder kein Lauf nötig war; false, wenn der Lauf fehlgeschlagen ist.</returns>
    public bool Refresh(bool firstTime) {
        // Reentrancy-Sperre: Tick, Ansichten und UI-Aktionen können Refresh
        // zeitgleich aufrufen. Ohne Sperre würden sich die Aufrufe überlappen.
        if (Interlocked.CompareExchange(ref _isRefreshing, 1, 0) != 0) { return false; }

        try {
            if (IsDisposed || ReadOnly || string.IsNullOrEmpty(Filename)) { return false; }

            var readStartedUtc = DateTime.UtcNow;
            if (IO.GetStorageEntries(HeadFolder(), false, false) is not { } allFiles) {
                DeleteAllowed = false;
                return false;
            }
            return RefreshCore(firstTime, allFiles, readStartedUtc, false);
        } finally {
            Interlocked.Exchange(ref _isRefreshing, 0);
        }
    }

    /// <summary>
    /// Gleicht Snapshot, Journale und geladene Chunks anhand derselben Ordnerliste ab.
    /// </summary>
    private bool RefreshCore(bool firstTime, string[] allFiles, DateTime readStartedUtc, bool recover) {
        var previousSnapshot = _mySnapshotFile;
        var repeat = !DeleteAllowed;
        var refreshViews = firstTime || repeat || LastChangeUtc >= _isInCache;
        DeleteAllowed = false;

        if (DropMessages) { Develop.Message(ErrorType.Info, this, ImageCode.Tabelle, "Lade Fragmente von '" + Filename.FileNameWithoutSuffix() + "'"); }

        // Der fremde Komplettstand bestimmt, welche Journal-Einträge noch fehlen.
        var snapshots = GetSnapshotFilesNewestFirst(allFiles);
        if (!ReplaceByNewerSnapshot(snapshots)) { return false; }
        var replaced = !string.Equals(previousSnapshot, _mySnapshotFile, StringComparison.OrdinalIgnoreCase);
        refreshViews |= replaced;

        // Nach einem Basiswechsel auch die noch nicht übernommenen eigenen Einträge einspielen.
        var fragmentFiles = allFiles.Where(f => string.Equals(f.FileSuffix(), SuffixOfFragments, StringComparison.OrdinalIgnoreCase)).ToList();
        string journal;
        lock (_writerLock) {
            journal = _writer is null ? string.Empty : _myJournalFile;
            if ((replaced || repeat) && !_canDeleteWriter && journal.Length > 0) {
                if (!fragmentFiles.Contains(journal, StringComparer.OrdinalIgnoreCase)) { fragmentFiles.Add(journal); }
            } else {
                fragmentFiles.Remove(journal);
            }
        }

        var closedFiles = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        var undoRecords = GetLastChanges(fragmentFiles, closedFiles, out var complete);
        if (undoRecords.IsFailed || !complete && (!recover || InitialSavePending)) { return false; }
        if (firstTime && InitialSavePending && _processedHashes.IsEmpty && undoRecords.Value is not List<FragmentRecord> { Count: > 0 }) { return false; }

        var opr = InjectData(undoRecords, firstTime);
        if (opr.IsFailed || IsDisposed) { return false; }
        refreshViews |= opr.ValueTrue;

        // Nach einem zweiten unvollständigen Lesen nur den rekonstruierbaren Stand anzeigen.
        if (!complete) { return false; }

        // Ohne Komplettstand lässt sich eine abgebrochene Erstanlage nicht von einem Datenverlust unterscheiden.
        if (firstTime && InitialSavePending && LoadInProgress) {
            SetReadOnly();
            InitialSavePending = false;
            Develop.Message(ErrorType.Warning, this, ImageCode.Diskette, $"Der Komplettstand von '{Filename}' fehlt. Nur Journaländerungen sind sichtbar. Der Inhalt kann unvollständig sein und ist schreibgeschützt.");
            return true;
        }

        // Die Verzeichnisabfrage und das Vorlesen blockieren keine Eingaben.
        if (!RefreshLoadedChunks(firstTime || repeat, out var loaded) || IsDisposed) { return false; }
        _isInCache = readStartedUtc;
        DeleteAllowed = true;
        refreshViews |= loaded;
        if (refreshViews) { OnRefreshDataSystems(); }

        // Erst nach der vollständigen Ladung und Schreibschutzprüfung aufräumen.
        if (MainLoadDone) {
            fragmentFiles.Remove(journal);
            DoWorkAfterLastChanges(fragmentFiles, closedFiles, readStartedUtc, snapshots);
            TryToSetMeTemporaryMaster();
            if (refreshViews) {
                OnInvalidateView();
                OnLoaded(false);
            }
        }
        return true;
    }

    /// <summary>
    /// Dateinamen-Präfix der eigenen Journal-Dateien: „_" + Benutzer + "-" + Rechner, reduziert auf die
    /// erlaubten Zeichen, mit abschließendem Bindestrich vor dem Zeitstempel.
    /// </summary>
    private string MyJournalPrefix() {
        var wunschName = ("_" + UserName + "-" + Environment.MachineName).ReduceToChars(Char_Numerals + " _+-#" + Char_Buchstaben + Char_Buchstaben.ToUpperInvariant());

        if (wunschName.Length > 60) { wunschName = wunschName[..60]; } // Platz für Zeitstempel lassen

        return wunschName + "-";
    }

    /// <summary>
    /// Übernimmt einen neueren Kopf-Snapshot ohne die geladenen Chunk-Zeilen zu ersetzen.
    /// Bei unklarem Stand bleiben Löschen und Komplettieren gesperrt.
    /// </summary>
    private bool ReplaceByNewerSnapshot(List<string> snapshotFiles) {
        if (IsDisposed) { return false; }
        if (InitialSavePending) { return snapshotFiles.Count == 0; }
        if (snapshotFiles.Count == 0) { return false; }
        if (snapshotFiles.Count > 1 && ExtractDateFromFileName(snapshotFiles[0]) == ExtractDateFromFileName(snapshotFiles[1])) { return false; }
        if (string.Equals(snapshotFiles[0], _mySnapshotFile, StringComparison.OrdinalIgnoreCase)) { return true; }

        // Während eines Schreibvorgangs erst im nächsten Zyklus erneut abgleichen.
        if (!_saveSemaphore.Wait(0)) { return false; }

        try {
            foreach (var candidate in snapshotFiles) {
                if (ExtractDateFromFileName(candidate) is not { } candidateDate) { continue; }

                // Auch kurz aufeinanderfolgende Komplettstände können andere Daten enthalten.
                if (candidateDate <= _loadedSnapshotUtcDate) { return false; }

                // Ein anderer Master kann die Datei gerade anlegen.
                if (IO.ReadAllBytes(candidate, 5).Value is not byte[] rawBytes || rawBytes.Length == 0) { return false; }

                byte[] content;
                if (rawBytes.IsZipped()) {
                    content = rawBytes.UnzipIt() ?? [];
                } else {
                    content = rawBytes;
                }

                // Unvollständige Snapshots (Schreibvorgang läuft noch): Der
                // nächste Zyklus nimmt den vollständigen Stand.
                if (!FragmentRecord.HasValidEofMarker(content)) { return false; }

                if (content[0] != FragmentRecord.StandardStorageType) {
                    SetReadOnly();
                    return false;
                }

                bool parsed;

                PauseDataReload();
                try {
                    using var ms = new MemoryStream(content, 0, content.Length, false, true);
                    parsed = ParseMainContent(ms);
                } finally {
                    ResumeDataReload();
                }

                if (!parsed) {
                    SetReadOnly();
                    return false;
                }

                _mySnapshotFile = candidate;
                LastSaveMainFileUtcDate = candidateDate;
                _loadedSnapshotUtcDate = candidateDate; // Der fremde Komplettstand ist der neue Basis-Stand.
                InitialSavePending = false;
                _filesNotIncluded.Clear(); // Noch fehlende Einträge werden erneut eingelesen.

                // Dedup-Merker verwerfen: Der neue Basis-Stand kann zuvor angewendete
                // Journal-Einträge vermissen — deren erneutes Einspielen darf die
                // Dubletten-Sperre nicht blockieren; das Wieder-Einspielen ist idempotent.
                _processedHashes.Clear();
                lock (UndoLock) { _chunkJournal.Clear(); }

                // Geladene Chunks bleiben geladen: Items mit Chunk-Wert räumt der
                // Kopf-Snapshot nicht weg (Schutz in KeyedItemCollection.Update) —
                // hier wird nichts nachgeladen.
                Develop.Message(ErrorType.Info, this, ImageCode.Tabelle, "Übernehme Komplettstand: " + candidate.FileNameWithSuffix());
                return true;
            }
            return false;
        } finally {
            _ = _saveSemaphore.Release();
        }
    }

    /// <summary>
    /// Bereitet die Fortführung einer sauber abgeschlossenen Fragment-Datei vor:
    /// Ordner- und Existenzprüfung, Writer-Übernahme und Kennzeichnung als eigene Datei.
    /// Liefert bei Problemen die Fehlermeldung, sonst leer.
    /// </summary>
    public string ContinueFragment(string fragmentFilename) {
        if (ReadOnly || Develop.AllReadOnly || IsDisposed) { return "Die Datei ist schreibgeschützt."; }
        if (!string.Equals(fragmentFilename.FilePath().NormalizePath(), HeadFolder().NormalizePath(), StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(fragmentFilename.FileSuffix(), SuffixOfFragments, StringComparison.OrdinalIgnoreCase)) {
            return "Die Datei liegt nicht im Fragment-Ordner: " + fragmentFilename;
        }

        lock (_writerLock) {
            if (ReadOnly || IsDisposed) { return "Die Datei ist schreibgeschützt."; }
            // Erst den alten Writer schließen, wenn das abgeschlossene Journal sicher übernommen wurde.
            var error = ContinueFragmentFile(fragmentFilename, out var writer);
            if (writer is null) { return error; }
            CloseWriter();
            _myJournalFile = fragmentFilename;
            _canDeleteWriter = false;
            _writer = writer;
            return string.Empty;
        }
    }

    /// <summary>
    /// Löst das Freeze-Event aus: Das Objekt ist wegen eines kritischen Fehlers
    /// endgültig eingefroren; der Besitzer setzt seinen Freeze-Zustand.
    /// </summary>
    private void OnFreeze(string reason) {
        if (IsDisposed) { return; }
        // Auch der erste fehlgeschlagene Journal-Eintrag muss beim Beenden sichtbar bleiben.
        MarkChanged();
        SetReadOnly();
        Freeze?.Invoke(this, new SaveableFileFreezeEventArgs(reason));
    }

    /// <summary>
    /// Nimmt einen kompletten Undo-Eintrag als Kopf-Fragment entgegen und schreibt
    /// ihn als Journal-Eintrag: In einem Stück in die Journal-Datei, als verarbeitet
    /// verbucht und samt Fingerabdruck in die Änderungs-Historie gebucht; danach
    /// markiert die Routine den Speicher-Bedarf selbst, damit die Chunks nachziehen.
    /// Liefert true, wenn der Eintrag sicher im Journal steht; bei Fehlschlag wird
    /// das besitzende Objekt über OnFreeze eingefroren und false zurückgegeben.
    /// Beim Laden und beim Einspielen fremder Fragmente still.
    /// </summary>
    public bool LogUndoEntry(IReadOnlyList<FragmentRecord> entry) {
        if (IsDisposed) { return false; }
        if (Develop.AllReadOnly) { return true; }
        if (entry is not { Count: > 0 }) {
            OnFreeze("Unvollständiger Journal-Eintrag für " + Filename);
            return false;
        }

        ReadOnlySpan<byte> entryBytes;

        // Nur vollständige Einträge zusammenhängend ins Journal schreiben.
        try {
            using var ms = new MemoryStream();
            for (var i = 0; i < entry.Count; i++) {
                var record = entry[i];
                if (!record.Append(ms, record.Depth)) {
                    OnFreeze("Journal-Eintrag konnte nicht erzeugt werden: " + Filename + " — das Objekt wird eingefroren.");
                    return false;
                }
            }

            entryBytes = ms.GetBuffer().AsSpan(0, (int)ms.Length);
        } catch (Exception ex) {
            OnFreeze("Journal-Eintrag konnte nicht erzeugt werden: " + Filename + " — " + ex.Message);
            return false;
        }

        try {
            lock (_writerLock) {
                if (IsDisposed || ReadOnly) { return false; }
                if (_writer is null) { StartWriter(); }

                var written = false;
                try {
                    if (_writer is not null) {
                        _writer.Write(entryBytes);
                        _writer.Flush();
                        written = true;
                    }
                } catch  {
                    try {
                        _writer?.Dispose();
                    } catch { }
                    _writer = null;
                }

                if (!written) {
                    OnFreeze("Änderung konnte nicht gesichert werden: " + Filename + " — das Objekt wird eingefroren.");
                    return false;
                }

                _canDeleteWriter = false;

                // Eigene Änderung als verarbeitet verbuchen: Der gleiche Eintrag
                // wird beim Nachladen fremder Journale nicht erneut angewendet.
                _ = MarkProcessed(EntryHash(entryBytes));

                lock (UndoLock) {
                    AddUndoEntry(entry);
                }

                // Nur selbst geschriebene Journal-Einträge erzeugen lokalen Speicherbedarf.
                lock (_saveLock) {
                    if (IsChunkArea(entry[0].LeafType)) {
                        if (ChunkItemKey(entry) is { Length: > 0 } key) {
                            _pendingChunkItems.Add(key);
                        } else {
                            _saveAllChunks = true;
                        }
                    }
                    RegisterChange();
                }

                return true;
            }
        } catch (Exception ex) {
            OnFreeze("Änderung konnte nicht verbucht werden: " + Filename + " — " + ex.Message);
            return false;
        }
    }

    /// <summary>
    /// Nimmt eine Journal-Daten-Einspielung entgegen; Schreibschutz- und
    /// Editierbarkeits-Prüfung vorab. Liefert Fehlermeldung oder leer.
    /// </summary>
    private string CheckInjectAllowed(bool initialload) {
        if (IsDisposed || ReadOnly) { return "Die Datei ist schreibgeschützt."; }
        // Beim ersten Öffnen auch ohne Schreibrecht die zugehörigen Journale lesen.
        if (initialload && !MainLoadDone) { return Owner.VersionError(); }
        return EditableError(initialload);
    }

    /// <summary>
    /// Markiert einen Eintrags-Hash atomar als verbucht. Liefert false bei Duplikat.
    /// </summary>
    private bool MarkProcessed(string hash) => _processedHashes.TryAdd(hash, default);

    /// <summary>
    /// Liefert den Dedup-Hash eines Journal-Eintrags über seine kanonischen Bytes.
    /// </summary>
    private static string EntryHash(ReadOnlySpan<byte> entry) => Generic.GetSHA256HashString(entry);

    /// <summary>
    /// Schließt das Journal mit EOF ab und entfernt reine Sitzungsjournale ohne Änderungen.
    /// </summary>
    private void CloseWriter() {
        lock (_writerLock) {
            if (_writer is not { } writerToClose) { return; }
            _writer = null;

            long length;
            try {
                using (writerToClose) {
                    if (!FragmentRecord.Append(writerToClose, 0, FragmentTagType.Eof, string.Empty)) {
                        throw new IOException("Journalabschluss konnte nicht geschrieben werden.");
                    }
                    writerToClose.Flush(true);
                    length = writerToClose.Position;
                }
            } catch (Exception ex) {
                if (!_canDeleteWriter) {
                    MarkChanged();
                    Develop.Message(ErrorType.Warning, this, ImageCode.Diskette, $"Journal konnte nicht abgeschlossen werden: {_myJournalFile} — {ex.Message}");
                }
                return;
            }

            // Eine zwischenzeitliche Fortsetzung des Journals darf nicht verloren gehen.
            if (_canDeleteWriter) { IO.DeleteUnchangedFile(_myJournalFile, length, DateTime.MaxValue); }
        }
    }

    /// <summary>
    /// Führt Aufräumarbeiten nach dem Laden von Fragmenten durch,
    /// inkl. Komplettierung und Bereinigung alter Dateien.
    /// </summary>
    /// <param name="fragmentFiles">Die im selben Lesezyklus ermittelten Fragment-Dateien.</param>
    /// <param name="closedFiles">Größe der vollständig abgeschlossenen Journale.</param>
    /// <param name="startTimeUtc">UTC-Zeitpunkt des Lese-Starts des Nachlade-Durchlaufs</param>
    /// <param name="snapshots">Die nach Alter sortierten Snapshots dieses Lesezyklus.</param>
    private void DoWorkAfterLastChanges(List<string> fragmentFiles, Dictionary<string, long> closedFiles, DateTime startTimeUtc, List<string> snapshots) {
        if (Ending || ReadOnly) { return; }
        if (!string.IsNullOrEmpty(EditableError(false))) { return; }

        // Ein Lesefehler in diesem Durchlauf: Nichts löschen und nicht komplettieren
        // — es ist nicht sicher, ob alle Journale ausgelesen sind. Der nächste
        // erfolgreich abgeschlossene Durchlauf erlaubt beides wieder.
        if (!DeleteAllowed) { return; }

        // Auch fremde Komplettierungen erkennen: Neuesten Snapshot-Stand übernehmen.
        // Die Auflistung vom Zyklus-Start dient beiden Prüfungen (Stempel + Aufräum),
        // damit der Refresh-Zyklus insgesamt nur ein Listing kostet.
        RefreshNewestSnapshotUtc(snapshots);

        // Kurzlebige CLI-Aufrufe dürfen bei Teilabfragen keine Vollstände ersetzen oder Journale aufräumen.
        if (Generic.IsCli()) {
            MasterNeeded = false;
            return;
        }

        MasterNeeded = DateTime.UtcNow.Subtract(LastSaveMainFileUtcDate).TotalMinutes > DoComplete;

        // Alte Snapshots räumen immer auf — unabhängig davon, ob fremde
        // Fragmente gelesen wurden.
        CleanupOldSnapshots(snapshots, startTimeUtc);

        if (fragmentFiles is { Count: >= 1 } && MasterNeeded && IsMaster && AmITemporaryMaster()) {
            // Erst-Laden noch nicht abgeschlossen: Der Speicherstand enthält noch
            // nicht alle Chunk-Dateien und Journal-Einträge. Eine Komplettierung
            // würde einen unvollständigen Stand als neuen Basis-Stempel schreiben;
            // alle älteren Journal-Einträge galten danach als "im Stand enthalten"
            // und wären dauerhaft verloren. Der nächste Zyklus nach dem Laden
            // komplettiert dann mit vollem Stand.
            if (!MainLoadDone) { return; }

            // Fremde Snapshots nach dem eigenen Lade-Stand: Deren absorbierte Journal-
            // Einträge wurden hier per Toleranz übersprungen und fehlen im Speicher.
            // Ein Komplett-Schreiben würde sie aus dem Kopf-Stand zurückrollen.
            if (!InitialSavePending && LastSaveMainFileUtcDate.Subtract(_loadedSnapshotUtcDate).TotalSeconds > JournalToleranceSeconds) {
                UnMasterMe();
                return;
            }

            // Bei belegter Reserve bleibt die Komplettierung für den nächsten Abgleich vorgemerkt.
            lock (_saveLock) {
                if (_saveSemaphore.Wait(0)) { _completionTask = Task.Run(CompletePending); }
            }

            void CompletePending() {
                try {
                    CompleteAsMaster(startTimeUtc);
                } catch (Exception ex) {
                    Develop.Message(ErrorType.Warning, this, ImageCode.Tabelle, $"Komplettierung von '{Filename}' fehlgeschlagen: {ex.Message}");
                } finally {
                    _ = _saveSemaphore.Release();
                }
            }
        }

        if (fragmentFiles is not { Count: >= 1 }) { return; }

        if (DateTime.UtcNow.Subtract(startTimeUtc).TotalSeconds > AbortFragmentDeletion) { return; }

        // Nur abgeschlossene Journale löschen, deren letzter Schreibzugriff vor dem gesicherten Stand liegt.
        var cutoff = _loadedSnapshotUtcDate < startTimeUtc ? _loadedSnapshotUtcDate : startTimeUtc;
        if (cutoff <= DateTime.MinValue.AddMinutes(DeleteFragmentsAfter)) { return; }
        cutoff = cutoff.AddMinutes(-DeleteFragmentsAfter);
        fragmentFiles.Shuffle();
        foreach (var thisf in fragmentFiles) {
            if (!DeleteAllowed || IsDisposed || ReadOnly || DateTime.UtcNow.Subtract(startTimeUtc).TotalSeconds > AbortFragmentDeletion) { break; }
            if (_filesNotIncluded.ContainsKey(thisf) || !closedFiles.TryGetValue(thisf, out var length)) { continue; }
            var f = thisf.FileNameWithoutSuffix();
            if (f.Length <= 19 || !DateTimeTryParse(f[^19..], out var d2) || d2 >= cutoff) { continue; }
            if (IO.DeleteUnchangedFile(thisf, length, cutoff)) {
                Develop.Message(ErrorType.Info, this, ImageCode.Tabelle, "Fragment aufgeräumt: " + thisf.FileNameWithSuffix());
            }
        }
    }

    /// <summary>
    /// Schreibt den Komplettstand im Hintergrund: Snapshot erzeugen und
    /// schreiben, Journal neu starten und den eigenen Basis-Stand nachziehen.
    /// Toleranz-Prüfungen werden erneut ausgeführt, da zwischen Anstoß und
    /// Ausführung Zeit vergehen kann.
    /// </summary>
    private void CompleteAsMaster(DateTime startTimeUtc) {
        if (IsDisposed || Ending || ReadOnly || !DeleteAllowed || !IsMaster || !AmITemporaryMaster()) { return; }

        var opr = PrepareNewSnapshot(out var changeAtStart);

        if (opr.IsFailed) {
            Develop.Message(ErrorType.Info, this, ImageCode.Tabelle, $"Komplettierung fehlgeschlagen: {opr.FailedReason}");
            return;
        }

        if (opr.Value is not byte[] content) {
            Develop.Message(ErrorType.Info, this, ImageCode.Tabelle, $"Komplettierung fehlgeschlagen: {OperationResult.FailedInternalError.FailedReason}");
            return;
        }

        if (DateTime.UtcNow.Subtract(startTimeUtc).TotalSeconds >= JournalToleranceSeconds) {
            // Fremd-Einträge, die während dieses Lese-Zyklus geschrieben wurden,
            // wären nach dem Schreiben älter als die Toleranz in ReadJournalFile
            // und würden dauerhaft übersprungen. Der nächste Refresh-Zyklus
            // liest die Journale erneut und Komplettiert dann.
            Develop.Message(ErrorType.Info, this, ImageCode.Tabelle, $"Komplettierung von {Filename} verschoben: Nachladen benötigte länger als {JournalToleranceSeconds} Sekunden");
            return;
        }

        // Fremd-Komplettierung in der Zwischenzeit? Deren absorbierte Journal-
        // Einträge fehlen im Speicher — ein Komplett-Schreiben würde sie aus
        // dem Kopf-Stand zurückrollen.
        if (!InitialSavePending && LastSaveMainFileUtcDate.Subtract(_loadedSnapshotUtcDate).TotalSeconds > JournalToleranceSeconds) {
            UnMasterMe();
            return;
        }

        if (IsDisposed || Ending || ReadOnly || !DeleteAllowed || !IsMaster || !AmITemporaryMaster()) { return; }
        Develop.Message(ErrorType.Info, this, ImageCode.Tabelle, "Erstelle neuen Komplettstand: " + Filename);

        var f = WriteSnapshotFile(content, changeAtStart);

        if (!string.IsNullOrEmpty(f)) {
            Develop.Message(ErrorType.Info, this, ImageCode.Tabelle, $"Komplettierung fehlgeschlagen: {f}");
            return;
        }

        if (IsDisposed) { return; }

        CloseWriter();
        StartWriter();

        MasterMe();

        // Die eigene Komplettierung ist der neue Basis-Stand des Speichers.
        _loadedSnapshotUtcDate = LastSaveMainFileUtcDate;

        MasterNeeded = false;
        OnInvalidateView();
        _filesNotIncluded.Clear();
    }

    /// <summary>
    /// Liest neue Journal-Einträge und meldet unvollständige Dateien getrennt.
    /// </summary>
    private OperationResult GetLastChanges(List<string> fragmentFiles, Dictionary<string, long> closedFiles, out bool complete) {
        complete = true;

        try {
            List<FragmentRecord> undoRecords = [];
            var newest = (User: string.Empty, Machine: string.Empty, Id: string.Empty, SinceUtc: DateTime.MinValue);

            // Begrenzt parallel lesen. Die Journal-Reihenfolge beim Auswerten bleibt erhalten.
            foreach (var files in fragmentFiles.Chunk(4)) {
                if (files.Length == 1) {
                    complete &= ReadJournalFile(files[0], IO.ReadAllBytes(files[0], 5).Value as byte[], undoRecords, closedFiles, ref newest);
                    continue;
                }

                var data = new byte[]?[files.Length];
                void Read(int i) => data[i] = IO.ReadAllBytes(files[i], 5).Value as byte[];
                Parallel.For(0, files.Length, Read);
                for (var i = 0; i < files.Length; i++) {
                    complete &= ReadJournalFile(files[i], data[i], undoRecords, closedFiles, ref newest);
                }
            }

            if (complete) {
                lock (_masterClaimLock) {
                    (MasterUser, MasterMachine, MasterId, _foreignMasterSinceUtc) = newest;
                }
            }

            return new OperationResult(undoRecords);
        } catch {
            complete = false;
            return OperationResult.Failed("Fehler beim Lesen der Fragment-Journale.");
        }
    }

    /// <summary>
    /// Übernimmt ganze Journal-Einträge mit Zeitstempel und Benutzer. Ein ungültiger Rest sperrt die Bereinigung.
    /// </summary>
    private bool ReadJournalFile(string container, byte[]? rawBytes, List<FragmentRecord> undoRecords, Dictionary<string, long> closedFiles,
        ref (string User, string Machine, string Id, DateTime SinceUtc) newest) {
        if (rawBytes is not { Length: > 0 }) { return false; }
        var data = rawBytes.IsZipped() ? rawBytes.UnzipIt() : rawBytes;
        if (data is not { Length: > 0 }) { return false; }

        var headUser = string.Empty;
        var claim = (User: string.Empty, Machine: string.Empty, Id: string.Empty, SinceUtc: DateTime.MinValue);
        var checkProcessed = !_processedHashes.IsEmpty;
        List<FragmentRecord> entryRecords = [];
        var pos = 0;

        while (pos < data.Length) {
            // Nach einem beschädigten Satz ist der Beginn des nächsten Eintrags nicht mehr gesichert.
            if (data[pos] != FragmentRecord.StandardStorageType) { return false; }

            // Bekannte Einträge direkt anhand der frisch gelesenen Bytes erkennen.
            if (checkProcessed && data.Length - pos >= 7 && data[pos + 1] == 0 && data[pos + 6] < (byte)FragmentTagType.Comment) {
                var end = pos;
                do {
                    if (!FragmentRecord.TryParse(data, end, out _, out end, true)) { return false; }
                } while (data.Length - end >= 2 && data[end] == FragmentRecord.StandardStorageType && data[end + 1] != 0);

                if (_processedHashes.ContainsKey(EntryHash(data.AsSpan(pos, end - pos)))) {
                    pos = end;
                    continue;
                }
            }

            if (FragmentRecord.TryParse(data, pos, out var first, out var afterFirst, false) && first is not null) {
                if (first.Depth > 0) { return false; }
                if (first.IsFileTag) {
                    // Den Benutzer aus dem Kopf auf die Einträge übertragen.
                    if (first.TagType == FragmentTagType.FileSaveUser) { headUser = first.StringContent; }

                    // Eine abweichende Format-Version sperrt auch Löschen und Komplettieren.
                    if (first.TagType == FragmentTagType.SerializerVersion &&
                        !string.Equals(first.StringContent, FragmentRecord.SerializerVersionCurrent, StringComparison.Ordinal)) { return false; }

                    // Zusammengehörige Angaben nur innerhalb desselben Journals auswerten.
                    switch (first.TagType) {
                        case FragmentTagType.MasterUser:
                            claim = (first.StringContent, string.Empty, string.Empty, DateTime.MinValue);
                            break;
                        case FragmentTagType.MasterMachine:
                            claim.Machine = first.StringContent;
                            break;
                        case FragmentTagType.MasterId:
                            claim.Id = first.StringContent;
                            break;
                        case FragmentTagType.MasterTimeUtc:
                            claim.SinceUtc = first.DateTimeContent;
                            break;
                        case FragmentTagType.Eof:
                            if (afterFirst == data.Length) { closedFiles[container] = rawBytes.LongLength; }
                            claim.SinceUtc = DateTime.MinValue;
                            break;
                    }

                    pos = afterFirst;
                    continue;
                }

                // Die Eintrags-Sätze tragen den Journal-Eigentümer und werden als Undo-Sätze übernommen;
                // der Benutzer wandert nur in Meta-Sätze — Meta-lose Sätze (Navigation) bleiben unverändert,
                // damit ihr Fingerabdruck dem der Historie entspricht.
                entryRecords.Clear();
                entryRecords.Add(WithJournalUser(first, headUser));

                var entryStart = pos;
                var entryEnd = afterFirst;
                pos = afterFirst;

                var dateTimeUtc = first.HasMeta ? first.DateTimeUtc : DateTime.MinValue;
                var hasMeta = first.HasMeta;

                // Alle tieferen Sätze gehören zum Eintrag; der Meta-Stempel kommt
                // aus dem ersten Blatt-Satz mit Meta (Navigationssätze tragen keine).
                while (pos < data.Length && data[pos] == FragmentRecord.StandardStorageType) {
                    if (pos + 1 < data.Length && data[pos + 1] == 0) { break; }
                    if (!FragmentRecord.TryParse(data, pos, out var inner, out var innerNext, false) || inner is null) { return false; }

                    pos = innerNext;
                    entryEnd = innerNext;

                    if (!hasMeta && !inner.IsFileTag && inner.HasMeta) {
                        hasMeta = true;
                        dateTimeUtc = inner.DateTimeUtc;
                    }

                    if (!inner.IsFileTag) { entryRecords.Add(WithJournalUser(inner, headUser)); }
                }

                pos = entryEnd;

                if (!hasMeta) { return false; }

                // Einträge, die sicher vor dem eigenen Basis-Stand lagen, sind im
                // geladenen Snapshot enthalten und werden übersprungen; die Toleranz
                // überbrückt das Zeitfenster zwischen dem Lesen der Journale und dem
                // Speichern der Komplettierung. Maßgeblich ist ausschließlich der
                // geladene Stand: Das Datum des neuesten Snapshots kann seinem Inhalt
                // vorauseilen (abgebrochene Komplettierung, zurückkopierter Stand) —
                // ein Skip dagegen würde Einträge dauerhaft verwerfen.
                // Einträge in den Chunk-Bereich sind nie im Komplett-Stand: Der
                // Kopf-Snapshot trägt nur Items ohne Chunk-Wert, die übrigen
                // liegen in den Chunk-Dateien — deren Schreiben hinkt hinterher
                // (träge Hintergrund-Speicherung, Edit-Sperren, Beenden vor dem
                // ersten Schreiben). Ein Skip hier verwirft solche Zeilen
                // dauerhaft; das Wieder-Einspielen ist idempotent.
                if (!IsChunkArea(first.LeafType) && (_loadedSnapshotUtcDate - dateTimeUtc).TotalSeconds > JournalToleranceSeconds) { continue; }

                var entry = data[entryStart..entryEnd];

                // Dedup bewusst erst anwendungsseitig (InjectData) verbuchen: Ein
                // dort fehlgeschlagener Eintrag bleibt so wiederholbar.
                foreach (var thisRecord in entryRecords) {
                    undoRecords.Add(thisRecord.WithEntry(entry, container, dateTimeUtc));
                }
            } else {
                // Unlesbaren Rest beim nächsten Durchlauf erneut prüfen.
                return false;
            }
        }

        // Der jüngste noch aktive fremde Anspruch gewinnt.
        if (claim.SinceUtc > newest.SinceUtc && !claim.User.StartsWith("Unset: ", StringComparison.Ordinal) &&
            (claim.User != UserName || claim.Machine != Environment.MachineName || claim.Id != MyId)) {
            newest = claim;
        }
        return true;
    }

    /// <summary>
    /// Injiziert die geladenen Journal-Einträge in die aktuelle Struktur: Die
    /// Undo-Sätze werden nach Eintrags-Zeitstempel sortiert; jeder Eintrag (gleiche
    /// Entry-Referenz) wird einmalig über den Inhalts-Seam angewendet und seine
    /// Sätze (mit injiziertem Benutzer) in die Änderungs-Historie übernommen.
    /// </summary>
    /// <param name="undoRecords">Die vollständig gelesenen Journal-Einträge.</param>
    /// <param name="initialload">True während der ersten Ladung.</param>
    private OperationResult InjectData(OperationResult undoRecords, bool initialload) {
        if (undoRecords.Value is not List<FragmentRecord> { Count: > 0 } data) { return OperationResult.SuccessFalse; }

        // Bei initialload die MainLoadDone-Sperre umgehen - das Objekt
        // befindet sich gerade im ersten Ladevorgang (EditableError prüft
        // mit isloading=true). Schreibschutz- und Prozess-Prüfungen bleiben aktiv.
        if (CheckInjectAllowed(initialload) is { Length: > 0 } f) { return OperationResult.Failed(f); }

        var dataSorted = data.OrderBy(obj => obj.EntryDateTimeUtc);
        var changed = false;

        try {
            lock (_saveLock) {
                if (IsDataReloading || _savingThreadId != -1 && _savingThreadId != Environment.CurrentManagedThreadId) {
                    return OperationResult.FailedRetryable("Speicherung oder Nachladen läuft");
                }
                Interlocked.Increment(ref _doingChanges);
            }
            // Während des Einspielens sind Schlüssel kurzzeitig nicht
            // auflösbar. In diesem Fenster dürfen Ansichten keine Einträge
            // endgültig entfernen (Repair), sonst verschwinden
            // Bereiche dauerhaft aus der Ansicht.
            PauseDataReload();
            try {
                // Die Sätze eines Journal-Eintrags tragen dieselbe Entry-Referenz und
                // stehen nach dem Sortieren direkt hintereinander; der Eintrag wird
                // einmalig angewendet, seine Sätze sammeln sich bis zum nächsten Eintrag.
                var pendingRecords = new List<FragmentRecord>();
                byte[]? appliedEntry = null;
                var currentEntrySkipped = false;

                foreach (var thisWork in dataSorted) {
                    if (ReferenceEquals(appliedEntry, thisWork.Entry)) {
                        if (!currentEntrySkipped) { pendingRecords.Add(thisWork); }
                        continue;
                    }

                    // Der vorherige Eintrag ist vollständig angewendet; seine
                    // Undo-Sätze in die Änderungs-Historie übernehmen.
                    if (pendingRecords.Count > 0) {
                        lock (UndoLock) {
                            AddUndoEntry(pendingRecords);
                        }

                        pendingRecords.Clear();
                    }
                    currentEntrySkipped = false;

                    // Eintrag ohne Bytes gibt es nicht anzuwenden — überspringen.
                    if (thisWork.Entry is not { } entryBytes) { continue; }

                    // Ein mitten im Einspielen beginnendes Speichern würde sonst
                    // stets mit dem Konsistenz-Check des Speicherlaufs kollidieren.
                    // Abbrechen zwischen zwei Einträgen ist sicher: Angewendete
                    // Einträge sind in die Historie übernommen, der aktuelle bleibt
                    // unverarbeitet und wird beim nächsten Zyklus erneut angewendet.
                    if (_savingThreadId != -1 && _savingThreadId != Environment.CurrentManagedThreadId) {
                        return OperationResult.FailedRetryable("Speicherung läuft — Einspielung zwischen zwei Einträgen unterbrochen");
                    }

                    appliedEntry = entryBytes;

                    // Dedup erst anwendungsseitig verbuchen: Schlägt die Anwendung
                    // fehl, bleibt der Eintrag wiederholbar — ein beim Lesen
                    // vorab gebuchter Hash würde ihn dauerhaft verschwinden lassen.
                    var entryHash = EntryHash(entryBytes);

                    if (!MarkProcessed(entryHash)) {
                        currentEntrySkipped = true;
                        continue;
                    }

                    using var ms = new MemoryStream(entryBytes, 0, entryBytes.Length, false, true);

                    bool parsed;

                    try {
                        parsed = ParseMainContent(ms);
                    } catch {
                        // Hash wieder freigeben: Ein späterer Zyklus versucht den
                        // Eintrag erneut, statt ihn als verarbeitet zu übersehen.
                        _ = _processedHashes.TryRemove(entryHash, out _);
                        // Ein kaputter Eintrag darf den Prozess nicht beenden:
                        // als Schreibschutz mit Ursache quittieren und den Rest verwerfen.
                        SetReadOnly();
                        return OperationResult.Failed("Journal-Eintrag konnte nicht angewendet werden");
                    }

                    if (!parsed) {
                        // Bewusst NICHT in der Historie/_filesNotIncluded aufnehmen: Ein
                        // nicht anwendbares Item darf weder in der Historie noch als
                        // "erledigt" landen, sonst stuft ein späteres Seeding es
                        // fälschlich als "im Hauptfile enthalten" ein und überspringt
                        // es dauerhaft.
                        var detail = string.Empty;
                        var scanPos = 0;

                        // ReadableContent statt StringContent: Journal-Sätze können
                        // KeyNameType (ItemAdd-Köpfe) und ListSet tragen; StringContent
                        // würde auf fremden Content-Typen mit einem Abbruch antworten.
                        while (FragmentRecord.TryParse(thisWork.Entry, scanPos, out var failRecord, out scanPos, false) && failRecord is not null && detail.Length < 160) {
                            detail += " [Typ " + failRecord.LeafType + ", T" + failRecord.Depth + ", '" + failRecord.ReadableContent().Left(20) + "']";
                        }

                        _ = _processedHashes.TryRemove(entryHash, out _);
                        SetReadOnly();
                        return OperationResult.Failed("Journal-Eintrag konnte nicht angewendet werden" + (detail is { Length: > 0 } ? ": " + detail : string.Empty));
                    }

                    changed = true;
                    _filesNotIncluded.TryAdd(thisWork.Container, 0);
                    pendingRecords.Add(thisWork);
                }

                // Undo-Sätze des letzten Eintrags übernehmen (LogUndo bleibt beim
                // Einspielen still).
                if (pendingRecords.Count > 0) {
                    lock (UndoLock) {
                        AddUndoEntry(pendingRecords);
                    }
                }
            } finally {
                ResumeDataReload();
                Interlocked.Decrement(ref _doingChanges);
            }
        } catch (Exception ex) {
            // Der nächste Abgleich versucht das Einspielen erneut.
            Develop.DebugPrint(ErrorType.Warning, "InjectData fehlgeschlagen: " + Filename, ex);
            return OperationResult.Failed("Fehler beim Einspielen der Fragmente: " + ex.Message);
        }

        return changed ? OperationResult.SuccessTrue : OperationResult.SuccessFalse;
    }

    /// <summary>
    /// Initialisiert den Stream für die Journal-Datei und schreibt die Kopf-Sätze.
    /// </summary>
    private void StartWriter() {
        if (string.IsNullOrEmpty(Filename)) {
            SetReadOnly();
            return;
        }

        if (ReadOnly || Develop.AllReadOnly) { return; }

        lock (_writerLock) {
            if (_writer is not null || IsDisposed || ReadOnly) { return; }
            // Nur bei der Erstanlage einen fehlenden Journal-Ordner anlegen.
            var folder = HeadFolder();
            if (InitialSavePending && IO.CreateDirectory(folder).IsFailed) { return; }
            if (EditableError(false).Length > 0) { return; }

            // CreateNew reserviert den Namen für Benutzer, Rechner und Sekunde in einem Zugriff.
            var basis = folder.NormalizePath() + MyJournalPrefix();
            var stempel = DateTime.UtcNow;
            var versuch = 1;
            while (versuch <= 5 && !IsDisposed && !ReadOnly && !Develop.AllReadOnly) {
                var path = basis + stempel.ToString4() + "." + SuffixOfFragments;
                FileStream? fileStream = null;
                try {
                    fileStream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
                    WriteJournalStartRecords(fileStream);
                    fileStream.Flush();

                    _myJournalFile = path;
                    _canDeleteWriter = true;
                    _writer = fileStream;
                    return;
                } catch (IOException ex) when (fileStream is null && (ex.HResult & 0xFFFF) is 80 or 183) {
                    // Belegte Namen behalten das 19-stellige Zeitformat für den Aufräumer.
                    stempel = stempel.AddSeconds(1);
                } catch (Exception ex) {
                    try { fileStream?.Dispose(); } catch (IOException) { }
                    Develop.Message(ErrorType.Warning, this, ImageCode.Diskette, $"Journaldatei nicht offen (Versuch {versuch}): {path.FileNameWithSuffix()} — {ex.Message}");
                    versuch++;
                    if (versuch <= 5) { Pause(1, false); }
                }
            }
            if (versuch > 5) { SetReadOnly(); }
        }
    }

    /// <summary>
    /// Schreibt die Kopf-Sätze einer neuen Fragment-Datei. Basis: Version,
    /// Inhaltstyp, Erzeuger, Speicherer und Rechner.
    /// </summary>
    private void WriteJournalStartRecords(Stream writer) {
        var nowUtc = DateTime.UtcNow;

        if (!FragmentRecord.Append(writer, 0, FragmentTagType.SerializerVersion, FragmentRecord.SerializerVersionCurrent) ||
            !FragmentRecord.Append(writer, 0, FragmentTagType.Type, Owner.TypeName) ||
            !FragmentRecord.Append(writer, 0, FragmentTagType.FileCreateUser, UserName) ||
            !FragmentRecord.Append(writer, 0, FragmentTagType.FileCreateTimeUtc, nowUtc) ||
            !FragmentRecord.Append(writer, 0, FragmentTagType.FileSaveUser, UserName) ||
            !FragmentRecord.Append(writer, 0, FragmentTagType.Machine, Environment.MachineName) ||
            !FragmentRecord.Append(writer, 0, FragmentTagType.FileSaveTimeUtc, nowUtc)) {
            throw new IOException("Journal-Kopf konnte nicht geschrieben werden.");
        }
    }

    /// <summary>
    /// Filtert aus der übergebenen Ordner-Auflistung die Snapshot-Dateien heraus,
    /// sortiert nach dem Zeitstempel im Dateinamen (neueste zuerst). Dateien ohne
    /// gültiges Datum werden ans Ende sortiert.
    /// </summary>
    private static List<string> GetSnapshotFilesNewestFirst(IEnumerable<string> allFiles) =>
        allFiles.Where(f => string.Equals(f.FileSuffix(), SuffixOfSnapshots, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(f => ExtractDateFromFileName(f) ?? DateTime.MinValue)
            .ToList();

    /// <summary>
    /// Löscht überzählige Snapshots: Die KeepSnapshots neuesten bleiben stehen,
    /// ältere werden gelöscht, wenn sie älter als DeleteSnapshotsAfterHours sind.
    /// Stände mit einem Größensprung von mehr als SizeJumpPercent zum Nachfolger
    /// bleiben stattdessen bis KeepSizeJumpSnapshotsDays liegen.
    /// Der Zeitstempel im Dateinamen (UTC) ist das Alter-Kriterium; die Frist
    /// schützt Leser, die die Datei gerade geladen haben.
    /// </summary>
    private void CleanupOldSnapshots(List<string> snapshots, DateTime startTimeUtc) {
        if (DateTime.UtcNow.Subtract(startTimeUtc).TotalSeconds > AbortFragmentDeletion) { return; }

        if (snapshots.Count <= KeepSnapshots) { return; }

        var threshold = DateTime.UtcNow.AddHours(-DeleteSnapshotsAfterHours);
        var longThreshold = DateTime.UtcNow.AddDays(-KeepSizeJumpSnapshotsDays);

        for (var i = snapshots.Count - 1; i >= KeepSnapshots; i--) {
            var thisf = snapshots[i];

            // Der eigene geladene Snapshot bleibt stehen — diese Instanz könnte
            // ihn als Fallback noch einmal benötigen.
            if (string.Equals(thisf, _mySnapshotFile, StringComparison.OrdinalIgnoreCase)) { continue; }

            var fileDate = ExtractDateFromFileName(thisf);
            var delete = fileDate < threshold;

            // Bedeutsame Stände (Größensprung zum Nachfolger) bleiben 30 Tage liegen.
            if (delete && fileDate.HasValue && fileDate.Value >= longThreshold && HasSizeJumpToSuccessor(snapshots, i)) {
                delete = false;
            }

            if (delete) {
                Develop.Message(ErrorType.Info, this, ImageCode.Tabelle, "Räume alten Snapshot auf: " + thisf.FileNameWithSuffix());
                // Best-effort ohne Lösch-Bestätigung: Der nächste Aufräum-Zyklus wiederholt ohnehin.
                try { IO.DeleteFile(thisf, 5f, false); } catch { }
            }

            if (DateTime.UtcNow.Subtract(startTimeUtc).TotalSeconds > AbortFragmentDeletion) { break; }
        }
    }

    /// <summary>
    /// Prüft, ob die Dateigröße des Snapshots an der Position um mehr als
    /// SizeJumpPercent vom Nachfolger (nächstneuerer Stand) abweicht.
    /// </summary>
    private static bool HasSizeJumpToSuccessor(List<string> snapshots, int index) {
        if (index <= 0) { return false; }

        var own = IO.GetFileInfo(snapshots[index], false, 0.01f)?.Length ?? -1;
        var successor = IO.GetFileInfo(snapshots[index - 1], false, 0.01f)?.Length ?? -1;
        if (own < 0 || successor < 0) { return true; }

        var percent = Math.Abs(own - successor) * 100.0 / Math.Max(successor, 1);
        return percent > SizeJumpPercent;
    }

    /// <summary>
    /// Übernimmt den Zeitstempel des neuesten vollständigen Snapshots vom
    /// Dateisystem. Erkennt damit auch Komplettierungen anderer Master.
    /// Unvollständige Snapshots (Schreibvorgang läuft, abgebrochene
    /// Komplettierung) bleiben unberücksichtigt — ihr Datum darf dem
    /// Toleranz-Stempel nicht vorauseilen. Fehlgeschlagene Prüfungen laufen
    /// mit einer Toleranz-Frist nach, damit eine Datei im Aufbau nicht im
    /// Sekundentakt gelesen wird.
    /// </summary>
    private void RefreshNewestSnapshotUtc(List<string> snapshots) {
        if (snapshots.FirstOrDefault() is not { } newest) { return; }
        if (ExtractDateFromFileName(newest) is not { } d) { return; }

        // Stand bereits bekannt: nichts zu tun.
        if (d <= LastSaveMainFileUtcDate) { return; }

        // Die letzte Prüfung liegt noch nicht lange genug zurück: Stand bleibt offen.
        if (DateTime.UtcNow.Subtract(_newestSnapshotCheckUtc).TotalSeconds < JournalToleranceSeconds) { return; }

        var isComplete = false;

        if (IO.ReadAllBytes(newest, 5).Value is byte[] rawBytes && rawBytes.Length > 0) {
            byte[] content;
            if (rawBytes.IsZipped()) {
                content = rawBytes.UnzipIt() ?? [];
            } else {
                content = rawBytes;
            }

            isComplete = FragmentRecord.HasValidEofMarker(content);
        }

        _newestSnapshotCheckUtc = DateTime.UtcNow;

        if (isComplete) { LastSaveMainFileUtcDate = d; }
    }

    /// <summary>
    /// Erstellt den Kopf mit Historie und allen Elementen ohne Chunk-Wert.
    /// </summary>
    private byte[] GenerateSnapshotContent() {
        List<FragmentRecord> undos;
        lock (UndoLock) {
            undos = _undos.TrimUndos();
        }

        var source = GenerateContentToSave(undos, null);
        if (ChunkPath is not { Count: > 0 } || source.Length == 0) { return source; }
        var itemIds = ChunkItemsIndex();
        return itemIds.Count == 0 ? source : BuildHeadContent(source, itemIds).ToArray();
    }

    /// <summary>
    /// Erzeugt einen Kopf-Snapshot und prüft Konsistenz und Mindestgröße.
    /// </summary>
    private OperationResult PrepareNewSnapshot(out long changeAtStart) {
        changeAtStart = ChangeCount;
        if (ReadOnly) { return OperationResult.Failed("Die Datei ist schreibgeschützt."); }

        var f = EditableError(false);
        if (f is { Length: > 0 }) { return OperationResult.Failed(f); }

        var content = GenerateSnapshotContent();

        if (changeAtStart != ChangeCount) { return OperationResult.Failed("Daten wurden während der Speicherung geändert."); }

        if (content.Length == 0) { return OperationResult.Failed("Snapshot konnte nicht erzeugt werden."); }

        // Nur eine echte Erstanlage ohne Datenbestand darf kleiner als die Mindestgröße sein.
        if (content.Length < MinimumContentSize) {
            var folder = HeadFolder();
            var hatBestand = false;

            if (InitialSavePending) {
                // Eine einzige Ordner-Enumeration prüft Snapshots und Journale gemeinsam.
                var folderFiles = IO.GetStorageEntries(folder, false, true);
                hatBestand = folderFiles is null || GetSnapshotFilesNewestFirst(folderFiles).Count > 0 ||
                    Array.Exists(folderFiles, f => string.Equals(f.FileSuffix(), SuffixOfFragments, StringComparison.OrdinalIgnoreCase)) ||
                    GetAvailableChunkIds() is not { Count: 0 };
            }

            if (hatBestand) {
                Develop.Message(ErrorType.Warning, this, ImageCode.Tabelle, "Speicherung verweigert: Datenbestand vorhanden, aber Snapshot-Inhalt zu klein — Alter Bestand wird nicht überschrieben: " + Filename);
            }

            if (!InitialSavePending || hatBestand) {
                SetReadOnly();
                return OperationResult.Failed("Datei zu klein für Speicherung.");
            }
        }

        return new OperationResult(content);
    }

    /// <summary>
    /// Schreibt einen vollständigen Kopf-Snapshot unter einem neuen UTC-Zeitstempel.
    /// </summary>
    private string WriteSnapshotFile(byte[] bytes, long changeAtStart) {
        if (IsDisposed || ReadOnly || !DeleteAllowed || Owner is IDisposableExtended { IsDisposed: true }) { return "Speicherung nicht möglich."; }
        var folder = HeadFolder();
        if (InitialSavePending && IO.CreateDirectory(folder).IsFailed) { return "Verzeichnis konnte nicht erstellt werden."; }
        var stamp = DateTime.UtcNow;
        if (!InitialSavePending && (stamp - _isInCache).TotalSeconds >= JournalToleranceSeconds) {
            return "Der Journal-Abgleich ist nicht mehr aktuell. Bitte erneut laden.";
        }
        var path = folder + $"{stamp:yyyy-MM-dd-HH-mm-ss-fff}_{UserName}-{MyId}.{SuffixOfSnapshots}";


        // Nur vollständige Snapshots komprimieren.
        if (!FragmentRecord.HasValidEofMarker(bytes)) { return "Der Snapshot ist unvollständig."; }
        var zipped = bytes.ZipIt();
        if (zipped is null || zipped.Length == 0) {
            SetReadOnly();
            return "Komprimierung fehlgeschlagen";
        }

        using var claim = IO.TryLockDirectory(folder);
        if (claim is null) { return "Der Kopf-Ordner konnte nicht gesperrt werden."; }
        var files = GetChunkFilesOrderedByTime(folder, SuffixOfSnapshots);
        if (files is null || !string.Equals(files.FirstOrDefault() ?? string.Empty, _mySnapshotFile, StringComparison.OrdinalIgnoreCase)) {
            return "Der geladene Kopf-Snapshot ist nicht mehr eindeutig erreichbar.";
        }
        if (files.Count > 0 && (ExtractDateFromFileName(files[0]) is not { } newest || newest > LastSaveMainFileUtcDate ||
            ExtractDateFromFileName(path) <= newest)) {
            return "Der Kopf-Snapshot hat sich geändert. Bitte den aktuellen Stand erneut einlesen.";
        }

        if (IsDisposed || ReadOnly || !DeleteAllowed || Owner is IDisposableExtended { IsDisposed: true }) { return "Speicherung abgebrochen."; }
        if (changeAtStart != ChangeCount) { return "Daten wurden während der Speicherung geändert."; }
        if (!InitialSavePending && (DateTime.UtcNow - _isInCache).TotalSeconds >= JournalToleranceSeconds) {
            return "Der Journal-Abgleich ist nicht mehr aktuell. Bitte erneut laden.";
        }
        var wr = IO.WriteAllBytes(path, zipped, false, false);
        if (wr.IsFailed) {
            SetReadOnly();
            return wr.FailedReason;
        }

        _mySnapshotFile = path;
        _chunkFolderExisted = true;
        _chunkFolderCheckUtc = DateTime.UtcNow;
        LastSaveMainFileUtcDate = stamp;

        Develop.Message(ErrorType.Info, this, ImageCode.Tabelle, "Neuer Komplettstand: " + path.FileNameWithSuffix());

        return string.Empty;
    }

    /// <summary>
    /// Öffnet die Fragment-Datei im Append-Modus und hängt sofort einen 254-Satz
    /// (ContinueEOF) an, damit kein zweiter Prozess Schreibzugriff auf dieselbe Datei erhält.
    /// Liefert bei Problemen die Fehlermeldung, sonst leer.
    /// </summary>
    private static string ContinueFragmentFile(string fragmentFilename, out FileStream? writer) {
        writer = null;
        FileStream? fileStream = null;
        try {
            // EOF unter derselben Schreibsperre prüfen, die für ContinueEOF und alle folgenden Einträge gilt.
            fileStream = new FileStream(fragmentFilename, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
            if (!FragmentRecord.EndsOnEof(fileStream)) {
                fileStream.Dispose();
                return "Journal ist nicht vollständig abgeschlossen: " + fragmentFilename;
            }
            writer = fileStream;
            fileStream = null;

            if (!FragmentRecord.Append(writer, 0, FragmentTagType.ContinueEof, string.Empty)) {
                throw new IOException("Journal konnte nicht fortgesetzt werden.");
            }
            writer.Flush();

            return string.Empty;
        } catch (Exception ex) {
            fileStream?.Dispose();
            writer?.Dispose();
            writer = null;

            return ex.Message;
        }
    }

    #endregion

    #region Chunk-Ziel und Inhaltszerlegung

    
    /// <summary>
    /// Ordnet die Schlüssel der Chunk-Items ihrer Chunk-ID zu.
    /// </summary>
    private Dictionary<string, string> ChunkItemsIndex() {
        var ids = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in ChunkItemSource) {
            if (item.KeyName is { Length: > 0 } key && item is IHasChunkValue hasChunkValue &&
                hasChunkValue.ChunkId() is { Length: > 0 } id) { ids[key] = id; }
        }
        return ids;
    }

    /// <summary>
    /// Liefert die Chunk-IDs (lowercase, sortiert-distinkt) aller Chunk-Items;
    /// die IDs liefert IHasChunkValueExtension.ChunkId.
    /// </summary>
    public List<string> KnownChunkIds() {
        List<string> ids = [];

        foreach (var item in ChunkItemSource) {
            if (item is not IHasChunkValue hasChunkValue) { continue; }

            if (hasChunkValue.ChunkId() is not { Length: > 0 } id) { continue; }

            ids.Add(id);
        }

        return ids.SortedDistinctList();
    }

    /// <summary>
    /// Begrenzt die Speicherung auf die angegebenen Chunk-IDs. Ohne Vorgabe werden alle
    /// geladenen und im Speicher vorhandenen Chunks berücksichtigt.
    /// </summary>
    public HashSet<string>? ScopedSaveChunkIds { get; set; }

    /// <summary>
    /// True, wenn der Empfänger-Typ den Eintritt in den Chunk-Bereich markiert.
    /// </summary>
    private bool IsChunkArea(byte leafType) => ChunkPath is { Count: > 0 } && ChunkPath[0] == leafType;

    private static string? ChunkItemKey(IReadOnlyList<FragmentRecord> entry) {
        if (entry.Count < 2) { return null; }
        var item = entry[1];
        if (item is { TagType: FragmentTagType.ItemPath, DataType: FragmentDataType.String }) { return item.StringContent; }
        return item is { TagType: FragmentTagType.ItemAdd, DataType: FragmentDataType.KeyNameType } ? item.KeyNameContent : null;
    }

    /// <summary>
    /// Erzeugt den Kopf-Inhalt (Stempel + Kopf-Bereiche + Kopf-Historie +
    /// Abschluss-Marker): Alle Bereiche inklusive kompletter Änderungs-Historie
    /// laufen unverändert in den Kopf — nur der Chunk-Bereich wird auf die Items
    /// ohne Chunk-Wert reduziert. Quelle ist der vollständige Fragment-Baum
    /// des Speicherstands.
    /// </summary>
    private List<byte> BuildHeadContent(byte[] source, Dictionary<string, string> itemIds) {
        var records = ParseRecords(source);

        var result = new List<byte>();
        var i = 0;

        // Datei-Stempel am Kopf unverändert übernehmen
        while (i < records.Count && records[i].Record.IsFileTag) {
            result.AddRange(source.AsSpan()[records[i].Start..records[i].End]);
            i++;
        }

        // Nutzdaten regelbasiert übernehmen
        while (i < records.Count) {
            var (start, end, record) = records[i];

            if (record.TagType == FragmentTagType.Eof) {
                result.AddRange(source.AsSpan()[start..end]);
                break;
            }

            if (record.Depth > 0) { i++; continue; } // Satz außerhalb der Wurzel-Ebene — überspringen

            // Chunk-Bereich: auf die Items ohne Chunk-Wert reduzieren.
            if (IsChunkArea(record.LeafType) && i + 1 < records.Count && records[i + 1].Record.TagType == FragmentTagType.ItemList) {
                result.AddRange(source.AsSpan()[start..records[i + 1].End]); // Bereichs-Eintritt + Listen-Kopf

                var j = i + 2;
                while (j < records.Count && records[j].Record.Depth > record.Depth + 1) {
                    var next = BlockEnd(records, j);

                    if (!itemIds.ContainsKey(records[j].Record.KeyNameContent ?? string.Empty)) {
                        result.AddRange(source.AsSpan()[records[j].Start..(next < records.Count ? records[next].Start : source.Length)]);
                    }

                    j = next;
                }

                i = j;
                continue;
            }

            // Fester Bereich: komplett in den Kopf.
            var areaEnd = EntryEnd(records, i);
            result.AddRange(source.AsSpan()[start..(areaEnd < records.Count ? records[areaEnd].Start : source.Length)]);
            i = areaEnd;
        }

        return result;
    }

    /// <summary>
    /// Verteilt die Einträge in einem Durchlauf. Jeder Chunk erhält Stempel, eigenen Listenkopf und EOF.
    /// Die Änderungshistorie bleibt im Kopf-Fragment.
    /// </summary>
    private Dictionary<string, (List<byte> Content, HashSet<string> Keys)> BuildChunkContent(IEnumerable<string> chunkIds, byte[] source, Dictionary<string, string> itemIds) {
        var records = ParseRecords(source);
        var result = new Dictionary<string, (List<byte> Content, HashSet<string> Keys)>(StringComparer.OrdinalIgnoreCase);
        var i = 0;

        // Datei-Stempel am Kopf unverändert übernehmen
        while (i < records.Count && records[i].Record.IsFileTag && records[i].Record.TagType != FragmentTagType.Eof) { i++; }
        foreach (var chunkId in chunkIds) {
            var content = new List<byte>();
            content.AddRange(source.AsSpan(0, records[i].Start));
            result.Add(chunkId.ToLowerInvariant(), (content, new(StringComparer.OrdinalIgnoreCase)));
        }

        // Nutzdaten regelbasiert übernehmen
        while (i < records.Count) {
            var (start, end, record) = records[i];
            if (record.TagType == FragmentTagType.Eof) {
                foreach (var chunk in result.Values) { chunk.Content.AddRange(source.AsSpan()[start..end]); }
                return result;
            }

            // Feste Bereiche gehören nur in den Kopf.
            if (!IsChunkArea(record.LeafType) || i + 1 >= records.Count || records[i + 1].Record.TagType != FragmentTagType.ItemList) {
                i = EntryEnd(records, i);
                continue;
            }

            // Auch leere Chunks benötigen ihren Scoped-Listenkopf, um Altbestand zu räumen.
            foreach (var (chunkId, chunk) in result) {
                chunk.Content.AddRange(source.AsSpan()[start..records[i + 1].Start]);
                chunk.Content.AddRange(ScopedListHead(records[i + 1].Record.Depth, chunkId));
            }

            i += 2;
            while (i < records.Count && records[i].Record.Depth > record.Depth + 1) {
                var next = BlockEnd(records, i);
                var key = records[i].Record.KeyNameContent;
                if (key is { Length: > 0 } && itemIds.TryGetValue(key, out var itemId) && result.TryGetValue(itemId, out var chunk)) {
                    chunk.Content.AddRange(source.AsSpan()[records[i].Start..records[next - 1].End]);
                    chunk.Keys.Add(key);
                }
                i = next;
            }
        }

        throw new InvalidDataException("Chunk-Abschluss fehlt.");
    }

    /// <summary>
    /// Zerlegt den Quell-Inhalt in Sätze samt Byte-Bereich (Start, Ende).
    /// </summary>
    private static List<(int Start, int End, FragmentRecord Record)> ParseRecords(byte[] source) {
        var records = new List<(int Start, int End, FragmentRecord Record)>();
        var recordStart = 0;

        while (recordStart < source.Length) {
            // Der Verteiler braucht Kopf, Listen und ItemAdd. Tiefere Inhalte bleiben als geprüfter Bytebereich beim Item.
            if (source.Length - recordStart >= 2 && source[recordStart + 1] > 2 && records.Count > 0) {
                var last = records[^1];
                do {
                    if (!FragmentRecord.TryParse(source, recordStart, out _, out recordStart, true)) {
                        throw new InvalidDataException("Unvollständige Fragment-Daten.");
                    }
                } while (source.Length - recordStart >= 2 && source[recordStart + 1] > 2);
                records[^1] = (last.Start, recordStart, last.Record);
                continue;
            }

            if (!FragmentRecord.TryParse(source, recordStart, out var record, out var next, false) || record is null) {
                throw new InvalidDataException("Unvollständige Fragment-Daten.");
            }
            records.Add((recordStart, next, record));
            recordStart = next;
        }

        return records;
    }

    /// <summary>
    /// Index des ersten Satzes, der nicht mehr zum Eintrag an der angegebenen
    /// Position gehört (nächster Kopf derselben Ebene oder ein Satz darüber).
    /// </summary>
    private static int EntryEnd(List<(int Start, int End, FragmentRecord Record)> records, int i) {
        var end = i + 1;

        while (end < records.Count && records[end].Record.Depth > 0) { end++; }

        return end;
    }

    /// <summary>
    /// Index des ersten Satzes, der nicht mehr zum Block an der angegebenen
    /// Position gehört (nächster Kopf derselben Ebene oder ein Satz darüber).
    /// </summary>
    private static int BlockEnd(List<(int Start, int End, FragmentRecord Record)> records, int itemIndex) {
        var depth = records[itemIndex].Record.Depth;
        var i = itemIndex + 1;

        while (i < records.Count && records[i].Record.Depth > depth) { i++; }

        return i;
    }

    /// <summary>
    /// Erzeugt einen Scoped Listen-Kopf (ItemListChunk, Content = Chunk-ID), dessen
    /// Einlesen nur den Bestand dieses Chunks angleicht.
    /// </summary>
    private static byte[] ScopedListHead(int depth, string chunkId) {
        using var head = new MemoryStream();
        if (!FragmentRecord.Append(head, depth, FragmentTagType.ItemListChunk, chunkId)) {
            throw new InvalidDataException("Chunk-Listenkopf fehlt.");
        }
        return head.ToArray();
    }

    /// <summary>
    /// Inhalt ab dem ersten Nutzdaten-Satz (Datei-Stempel am Kopf ausgenommen);
    /// Vergleichsbasis des Unverändert-Checks, da die Stempel je Speicherung wechseln.
    /// </summary>
    private static ReadOnlySpan<byte> ChunkCompareBasis(byte[] content) {
        using var ms = new MemoryStream(content, 0, content.Length, false, true);

        var start = 0L;
        while (FragmentRecord.TryReadNext(ms, null) is { IsFileTag: true }) { start = ms.Position; }

        return content.AsSpan((int)start);
    }

    #endregion

    #region Chunk-Speicherung

    /// <summary>
    /// Speichert alle Daten-Chunks write-once: je Chunk der vollständige Inhalt
    /// aus dem Speicherstand, je Chunk Edit-Sperre geprüft; unveränderte Chunks
    /// bleiben unangetastet. Wandert ein Wert in einen Chunk, muss der Ziel-Chunk
    /// vorher geladen sein — nicht geladene Chunks werden vorab geladen,
    /// fehlgeschlagene übersprungen. Ohne Chunk-Pfad wird kein Daten-Chunk
    /// geschrieben — der gesamte Inhalt läuft im Kopf-Fragment. Liefert bei
    /// Problemen die Fehlermeldung, sonst leer.
    /// </summary>
    private string SaveChunks(bool renew) {
        if (IsDisposed) { return "Objekt ist bereits freigegeben"; }
        if (Develop.AllReadOnly) { return string.Empty; }
        if (ReadOnly) { return "Die Datei ist schreibgeschützt."; }

        // Ohne Chunk-Pfad stehen alle Daten im Kopf-Snapshot und im Journal.
        if (ChunkPath is not { Count: > 0 }) { return string.Empty; }
        if (!DeleteAllowed) { return "Daten noch nicht vollständig geladen."; }

        var changeAtStart = ChangeCount;

        // Bei einer Konvertierung nur die Auswahl sichern. Im laufenden Betrieb gehören
        // fremde Journaländerungen nicht in den Speicherauftrag dieser Instanz.
        Dictionary<string, string>? itemIds = null;
        HashSet<string> dataChunkIds;
        if (ScopedSaveChunkIds is { } scoped) {
            dataChunkIds = new(scoped, StringComparer.OrdinalIgnoreCase);
        } else {
            HashSet<string>? pending = null;
            lock (_saveLock) {
                if (!renew && !_saveAllChunks) {
                    if (_pendingChunkItems.Count == 0) { return string.Empty; }
                    pending = new(_pendingChunkItems, StringComparer.OrdinalIgnoreCase);
                }
            }

            itemIds = ChunkItemsIndex();
            if (pending is null) {
                dataChunkIds = new(itemIds.Values, StringComparer.OrdinalIgnoreCase);
                dataChunkIds.UnionWith(_processedFile.Keys);
            } else {
                dataChunkIds = new(StringComparer.OrdinalIgnoreCase);
                foreach (var key in pending) {
                    if (itemIds.TryGetValue(key, out var target)) { dataChunkIds.Add(target); }
                }
                foreach (var (origin, keys) in _storedChunkItems) {
                    if (keys.Overlaps(pending)) { dataChunkIds.Add(origin); }
                }
            }
        }

        if (dataChunkIds.Count == 0) { return string.Empty; }

        // Ein Daten-Chunk wird nur gespeichert, wenn er vorher geladen wurde —
        // der Inhalt wird aus dem Fragment-Baum geschnitten. Wandert ein Wert
        // in einen noch nicht geladenen Chunk, wird dieser zuerst geladen,
        // sonst fehlen seine übrigen Items im Snapshot und würden beim
        // nächsten Einlesen als veraltet entfernt. Lädt der Chunk nicht, wird
        // er übersprungen — SaveRequired bleibt aktiv, der nächste Versuch
        // holt ihn nach.
        var loadFailedChunkIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var thisChunkId in dataChunkIds) {
            if (renew || _processedFile.ContainsKey(thisChunkId)) { continue; }

            // Nach jedem Nachladen müssen auch die bereits vorhandenen Zeilen im Index stehen.
            itemIds = null;
            var chunkFiles = GetChunkFilesOrderedByTime(GetChunkFolder(thisChunkId), SuffixOfChunks);
            var loadResult = LoadChunkWithChunkId(thisChunkId, chunkFiles, null);

            if (loadResult.IsFailed) {
                loadFailedChunkIds.Add(thisChunkId);
                Develop.Message(ErrorType.Warning, this, ImageCode.Diskette, $"Chunk '{thisChunkId}' von '{Filename}' konnte nicht geladen werden — Speicherung übersprungen: {loadResult.FailedReason}");
            }
        }

        // Ein unvollständiger Index könnte beim Schreiben Zeilen verlieren.
        itemIds ??= ChunkItemsIndex();

        // Vollständiger Fragment-Baum des Speicherstands ohne Änderungs-Historie;
        // Quelle aller Chunk-Inhalte — die Historie bleibt komplett im Kopf-Fragment.
        var source = GenerateContentToSave([], null);
        if (!FragmentRecord.HasValidEofMarker(source)) { return "Chunk-Daten konnten nicht vollständig erzeugt werden."; }

        if (changeAtStart != ChangeCount) { return "Daten wurden während der Speicherung geändert."; }

        // Jeder Eintrag wird nur einmal seinem Ziel zugeordnet.
        dataChunkIds.ExceptWith(loadFailedChunkIds);
        var chunkData = BuildChunkContent(dataChunkIds, source, itemIds);
        var chunksSkipped = loadFailedChunkIds.Count;
        var writeError = (string?)null;

        // Die Ordner sind unabhängig. Unveränderte Chunks brauchen keinen Schreibzugriff.
        Parallel.ForEach(chunkData, new ParallelOptions { MaxDegreeOfParallelism = 4 }, kvp => {
            var chunkId = kvp.Key;
            var fullContent = kvp.Value.Content.ToArray();
            var fullHash = Generic.GetSHA256HashString(ChunkCompareBasis(fullContent));
            if (!renew && _lastContentHash.TryGetValue(chunkId, out var storedHash) && storedHash == fullHash) {
                if (!_processedFile.TryGetValue(chunkId, out var existing) || !IO.FileExists(existing)) {
                    Interlocked.Increment(ref chunksSkipped);
                }
                return;
            }

            // Chunk-Dateien werden gezippt gespeichert.
            var zipped = fullContent.ZipIt();
            if (zipped is null || zipped.Length == 0) {
                SetReadOnly();
                _ = Interlocked.CompareExchange(ref writeError, $"Komprimierung fehlgeschlagen für '{chunkId}'", null);
                return;
            }

            // Direkt vor dem Schreiben Sperre und geladenen Stand prüfen. Fremde Änderungen bleiben erhalten.
            var folder = GetChunkFolder(chunkId);
            _processedFile.TryGetValue(chunkId, out var previous);
            if (previous is null && IO.CreateDirectory(folder).IsFailed) {
                Interlocked.Increment(ref chunksSkipped);
                return;
            }

            // Prüfung und Veröffentlichung müssen auch zwischen zwei Rechnern zusammengehören.
            using var claim = IO.TryLockDirectory(folder);
            if (claim is null) {
                Interlocked.Increment(ref chunksSkipped);
                return;
            }
            var chunkFiles = GetChunkFilesOrderedByTime(folder, SuffixOfChunks);
            if (IsDisposed || ReadOnly || !DeleteAllowed || Owner is IDisposableExtended { IsDisposed: true } ||
                chunkFiles is null || CheckEditLock(chunkId, chunkFiles) is { Length: > 0 } ||
                !string.Equals(previous, chunkFiles.FirstOrDefault(), StringComparison.OrdinalIgnoreCase) || changeAtStart != ChangeCount) {
                Interlocked.Increment(ref chunksSkipped);
                return;
            }

            // Chunks sind write-once. WriteAllBytes legt fehlende Zielordner an.
            var path = $"{folder}{GenerateChunkTimestamp()}.{SuffixOfChunks}";
            if (previous is not null && ExtractDateFromFileName(path) <= ExtractDateFromFileName(previous)) {
                _ = Interlocked.CompareExchange(ref writeError, $"Zeitstempel von Chunk '{chunkId}' ist nicht aktuell.", null);
                return;
            }
            var writeResult = IO.WriteAllBytes(path, zipped, false, false);
            if (writeResult.IsFailed) {
                _ = Interlocked.CompareExchange(ref writeError, writeResult.FailedReason, null);
                return;
            }

            // Dateiname und Hash erst nach erfolgreichem Speichern übernehmen.
            _storedChunkItems[chunkId] = kvp.Value.Keys;
            _processedFile[chunkId] = path;
            _lastContentHash[chunkId] = fullHash;
            _lastUsed[chunkId] = DateTime.UtcNow;
            if (!renew && chunkFiles.Count >= ChunkFileCount) {
                chunkFiles.Insert(0, path);
                CleanupOldChunkFiles(chunkFiles);
            }
        });

        if (writeError is { Length: > 0 }) { return writeError; }

        // Blockierte Chunks müssen vor einer Komplettierung erneut gespeichert werden.
        if (chunksSkipped == 0) { return string.Empty; }
        SaveRequired = true;
        return $"{chunksSkipped} Chunks sind noch gesperrt oder nicht vollständig geladen.";
    }

    /// <summary>
    /// Generiert den Timestamp-String für Chunk-Dateinamen im Format
    /// yyyy-MM-dd-HH-mm-ss-fff_Username-Hash.
    /// </summary>
    internal string GenerateChunkTimestamp() =>
        $"{DateTime.UtcNow:yyyy-MM-dd-HH-mm-ss-fff}_{UserName}-{MyId}";

    /// <summary>
    /// Extrahiert das UTC-Datum aus einem Bereichs-Dateinamen
    /// (Format: yyyy-MM-dd-HH-mm-ss-fff_Username-Hash.Suffix).
    /// Millisekunden sind verpflichtend. Liefert null, wenn das Datum nicht geparst werden kann.
    /// </summary>
    internal static DateTime? ExtractDateFromFileName(string filePath) {
        var fileName = filePath.FileNameWithoutSuffix();
        if (fileName.Length < 23) { return null; }
        var datePart = fileName[..23];
        if (DateTime.TryParseExact(datePart, "yyyy-MM-dd-HH-mm-ss-fff", CultureInfo.InvariantCulture, DateTimeStyles.None, out var result)) {
            return DateTime.SpecifyKind(result, DateTimeKind.Utc);
        }
        return null;
    }

    /// <summary>
    /// Räumt alte Chunk-Dateien auf und erhält die neuesten Stände als Reserve.
    /// </summary>
    private void CleanupOldChunkFiles(List<string>? files) {
        if (files is null || files.Count <= ChunkFileCount) { return; }

        // Unausgelesene Fragmente: nichts löschen — der nächste erfolgreich
        // abgeschlossene Lese-Durchlauf erlaubt das Aufräumen wieder.
        if (!DeleteAllowed) { return; }

        var threshold = DateTime.UtcNow.AddHours(-DeleteOldChunkFilesAfterHours);
        var eofThreshold = DateTime.UtcNow.AddMinutes(-EofGraceMinutes);

        for (var i = files.Count - 1; i >= ChunkFileCount; i--) {
            var file = files[i];
            var fileDate = ExtractDateFromFileName(file);
            if (!fileDate.HasValue || fileDate >= eofThreshold) { continue; }

            // Bei einem Lesefehler darf auch ein älterer Stand nicht gelöscht werden.
            if (fileDate >= threshold && DateiVollständig(file) is not false) { continue; }

            // Best-effort ohne Lösch-Bestätigung: Der nächste Aufräum-Zyklus wiederholt
            // ohnehin; das Confirm-Polling kostet auf Netzlaufwerken bis zu 20 Abfragen je Datei.
            try { IO.DeleteFile(file, 5f, false); } catch { }
        }
    }

    /// <summary>
    /// True, wenn der Inhalt der Chunk-Datei lesbar und mit EOF-Marker abgeschlossen ist;
    /// Legacy-Sitzungs-Journale (.tblc) gelten ohne EOF-Prüfung als vollständig.
    /// </summary>
    private static bool? DateiVollständig(string file) {
        if (file.FileSuffix().Equals("tblc", StringComparison.OrdinalIgnoreCase)) { return true; }

        if (IO.ReadAllBytes(file, 5).Value is not byte[] raw) { return null; }

        var content = raw.IsZipped() ? raw.UnzipIt() : raw;

        return content is null ? null : FragmentRecord.HasValidEofMarker(content);
    }

    /// <summary>
    /// Extrahiert den 3-stelligen Machine/Instance-Hash aus einem Chunk-Dateinamen
    /// (Format: yyyy-MM-dd-HH-mm-ss-fff_Username-Hash). Gibt string.Empty zurück,
    /// wenn kein Hash vorhanden ist (alte Dateien).
    /// </summary>
    private static string ExtractMachineInstanceHashFromFileName(string filePath) {
        var fileName = filePath.FileNameWithoutSuffix();
        var idx = fileName.IndexOf('_');
        if (idx <= 0) { return string.Empty; }
        var userAndHash = fileName[(idx + 1)..];
        var sepIdx = userAndHash.LastIndexOf('-');
        // Hash ist genau 3 Zeichen am Ende, eingeleitet durch einen Bindestrich.
        // sepIdx muss >= 0 sein, sonst hat userAndHash keinen Bindestrich (alte Datei).
        return sepIdx >= 0 && sepIdx == userAndHash.Length - 4 ? userAndHash[(sepIdx + 1)..] : string.Empty;
    }

    /// <summary>
    /// Extrahiert den Benutzernamen aus einem Chunk-Dateinamen
    /// (Format: yyyy-MM-dd-HH-mm-ss-fff_Username-Hash). Der angehängte
    /// Machine/Instance-Hash wird abgeschnitten. Bei alten Dateien ohne Hash
    /// wird der komplette Teil nach dem ersten Unterstrich zurückgegeben.
    /// </summary>
    private static string ExtractUserNameFromFileName(string filePath) {
        var fileName = filePath.FileNameWithoutSuffix();
        var idx = fileName.IndexOf('_');
        if (idx <= 0) { return fileName; }
        var userAndHash = fileName[(idx + 1)..];
        var sepIdx = userAndHash.LastIndexOf('-');
        // Hash ist genau 3 Zeichen am Ende, eingeleitet durch einen Bindestrich.
        // sepIdx muss >= 0 sein, sonst hat userAndHash keinen Bindestrich (alte Datei).
        return sepIdx >= 0 && sepIdx == userAndHash.Length - 4 ? userAndHash[..sepIdx] : userAndHash;
    }

    /// <summary>
    /// Listet alle Chunk-Dateien des Ordners mit dem angegebenen Suffix auf,
    /// sortiert nach Datum im Dateinamen (neueste zuerst). Dateien ohne gültiges
    /// Datum werden ans Ende sortiert; ein fehlender Ordner liefert eine leere Liste.
    /// </summary>
    private static List<string>? GetChunkFilesOrderedByTime(string folder, string suffix) {
        var files = IO.GetStorageEntries(folder, false, true)?
            .Where(f => string.Equals(f.FileSuffix(), suffix, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(f => ExtractDateFromFileName(f) ?? DateTime.MinValue)
            .ToList();
        if (files is { Count: > 1 } && ExtractDateFromFileName(files[0]) == ExtractDateFromFileName(files[1])) { return null; }
        return files;
    }

    /// <summary>
    /// [Datenordner]\[Name]\ — Arbeitsverzeichnis der Chunk-Dateien.
    /// </summary>
    public string BaseChunkFolder() => $"{Filename.FilePath()}{Filename.FileNameWithoutSuffix()}\\";

    /// <summary>
    /// [Datenordner]\[Name]\_Head\ — Ablage der Kopf-Snapshots und Fragment-Journale.
    /// </summary>
    public string HeadFolder() => $"{BaseChunkFolder()}{HeadFolderName}\\";

    /// <summary>
    /// Prüft die Edit-Sperre für einen Chunk: Wenn die neueste Datei im Ordner
    /// jünger als die Sperrzeit ist und nicht vom aktuellen Benutzer stammt,
    /// wird das Bearbeiten blockiert.
    /// </summary>
    /// <param name="chunkId">Chunk-ID des geprüften Chunks.</param>
    /// <param name="chunkFiles">Die vom Aufrufer ermittelte Ordner-Auflistung, neueste Datei zuerst.</param>
    private string CheckEditLock(string chunkId, List<string>? chunkFiles) {
        if (chunkFiles is null) { return $"Der Chunk-Ordner '{chunkId}' ist nicht lesbar."; }
        // Ein fehlender oder leerer Ordner liefert keine Sperre.
        if (chunkFiles.Count == 0) {
            return _processedFile.ContainsKey(chunkId) ? $"Geladener Chunk '{chunkId}' ist nicht mehr erreichbar." : string.Empty;
        }
        var newestFile = chunkFiles[0];

        var fileDate = ExtractDateFromFileName(newestFile);
        if (!fileDate.HasValue) { return "Datums-Fehler in Dateien"; }

        if (DateTime.UtcNow.Subtract(fileDate.Value).TotalSeconds >= EditLockSeconds) {
            return string.Empty;
        }

        if (IsFileFromCurrentUser(newestFile)) { return string.Empty; }

        var creator = ExtractUserNameFromFileName(newestFile);
        var creatorHash = ExtractMachineInstanceHashFromFileName(newestFile);
        var creatorDisplay = string.IsNullOrEmpty(creatorHash) ? creator : $"{creator} - {creatorHash}";
        var lockUntil = fileDate.Value.AddSeconds(EditLockSeconds).ToLocalTime();
        return $"Der Chunk '{chunkId}' wird bis {lockUntil:HH:mm} Uhr von '{creatorDisplay}' bearbeitet";
    }

    /// <summary>
    /// Listet alle Chunk-IDs aus dem Dateisystem auf — jeder Ordner ist ein
    /// Chunk; der _Head-Ordner der Kopf-Fragmente bleibt außen vor.
    /// </summary>
    private List<string>? GetAvailableChunkIds() {
        if (string.IsNullOrEmpty(Filename)) { return []; }

        // Ordnernamen (= Chunk-IDs) direkt als Chunk-Werte verwenden; ein
        // fehlender Ordner liefert eine leere Liste.
        var allChunkIds = new List<string>();

        if (IO.GetStorageEntries(BaseChunkFolder(), true, InitialSavePending) is not { } directories) { return null; }
        foreach (var subDir in directories) {
            var chunkId = subDir.TrimEnd('\\').FileNameWithSuffix().ToLowerInvariant();

            if (string.Equals(chunkId, HeadFolderName, StringComparison.OrdinalIgnoreCase)) { continue; }

            allChunkIds.Add(chunkId);
        }

        return allChunkIds.OrderBy(c => c).ToList();
    }

    /// <summary>
    /// [Datenordner]\[Name]\[Chunk]\ — Ablage der Chunk-Dateien eines Chunks.
    /// </summary>
    private string GetChunkFolder(string chunkId) => $"{BaseChunkFolder()}{chunkId.ToLowerInvariant()}\\";

    private static DateTime GetChunkDirLastWriteUtc(string dir) {
        try {
            return IO.DirectoryExists(dir) ? new DirectoryInfo(dir).LastWriteTimeUtc : DateTime.MaxValue;
        } catch {
            return DateTime.MaxValue;
        }
    }

    /// <summary>
    /// Prüft, ob die gegebene Chunk-Datei von der aktuellen Instanz erstellt
    /// wurde: Benutzername und Machine/Instance-Hash müssen übereinstimmen.
    /// Eine weitere Instanz desselben Benutzers gilt als fremd.
    /// </summary>
    private bool IsFileFromCurrentUser(string filePath) {
        var creator = ExtractUserNameFromFileName(filePath);
        if (!string.Equals(creator, UserName, StringComparison.OrdinalIgnoreCase)) { return false; }

        var creatorHash = ExtractMachineInstanceHashFromFileName(filePath);
        return string.Equals(creatorHash, MyId, StringComparison.OrdinalIgnoreCase);
    }

    #endregion

    #region Chunk-Laden

    /// <summary>
    /// Lädt einen Chunk direkt von der Festplatte.
    /// Nach dem Parsen wird der Chunk-Inhalt verworfen — nur der Dateiname wird
    /// für Aktualitätsprüfungen gemerkt.
    /// </summary>
    /// <param name="chunkId">Chunk-ID (wird auf Lowercase normalisiert).</param>
    /// <param name="chunkFiles">Die vom Aufrufer ermittelte Ordner-Auflistung, neueste Datei zuerst;
    /// ein fehlender oder leerer Ordner liefert eine leere Liste.</param>
    /// <param name="read">Vorgelesener Inhalt der neuesten Datei, sonst null.</param>
    /// <returns>True bei neu geladenem Inhalt, false bei unverändertem Stand.</returns>
    private OperationResult LoadChunkWithChunkId(string chunkId, List<string>? chunkFiles, OperationResult? read) {
        if (chunkFiles is null) { return OperationResult.Failed($"Chunk-Ordner '{chunkId}' konnte nicht gelesen werden."); }
        if (string.IsNullOrEmpty(chunkId)) { return OperationResult.Failed("Keine ID angekommen"); }
        chunkId = chunkId.ToLowerInvariant();

        // Die Neueste-Datei-Ermittlung kommt vom Aufrufer — entscheidend für den
        // Multi-User-Abgleich: Ein anderer Benutzer konnte zwischenzeitlich eine
        // neuere Datei ablegen; der Ordner wird so je Aufruf nur einmal gelesen.
        string? newestFile = chunkFiles.Count > 0 ? chunkFiles[0] : null;

        // Ein älterer Stand darf bei einer unvollständigen Verzeichnisliste nicht zurückgespielt werden.
        if (newestFile is not null && _processedFile.TryGetValue(chunkId, out var lastFile)) {
            if (string.Equals(lastFile, newestFile, StringComparison.OrdinalIgnoreCase)) {
                _lastUsed[chunkId] = DateTime.UtcNow;
                return OperationResult.SuccessFalse;
            }
            if (ExtractDateFromFileName(newestFile) is not { } date || date <= ExtractDateFromFileName(lastFile)) {
                return OperationResult.Failed($"Aktueller Stand von Chunk '{chunkId}' ist nicht eindeutig erreichbar.");
            }
        }

        if (newestFile is null) {
            // Ein bereits geladener Chunk darf bei einem Netzwerkausfall nicht zum neuen leeren Chunk werden.
            if (_processedFile.ContainsKey(chunkId)) { return OperationResult.Failed($"Geladener Chunk '{chunkId}' ist nicht mehr erreichbar."); }
            // Für unbekannte Chunks erst beim Speichern einen Ordner anlegen.

            _lastUsed[chunkId] = DateTime.UtcNow;
            return OperationResult.SuccessFalse;
        }

        // Raw bytes direkt von der Festplatte lesen, wenn sie nicht bereits vorliegen.
        var result = read ?? ReadChunkFile(chunkId, newestFile, out _);
        if (result.IsFailed) { return result; }
        if (result.Value is not byte[] chunkContent) { return OperationResult.FailedInternalError; }
        // Nach dem Vorlesen kann bereits ein anderer Thread einen neueren Stand übernommen haben.
        lock (Owner.EventSuppressor) {
            if (IsDisposed || Owner is IDisposableExtended { IsDisposed: true }) { return OperationResult.Failed("Objekt verworfen"); }
            if (_processedFile.TryGetValue(chunkId, out var current)) {
                if (string.Equals(current, newestFile, StringComparison.OrdinalIgnoreCase)) { return OperationResult.SuccessFalse; }
                if (ExtractDateFromFileName(newestFile) is not { } date || date <= ExtractDateFromFileName(current)) {
                    return OperationResult.FailedRetryable($"Chunk '{chunkId}' wurde während des Lesens geändert.");
                }
            }

            lock (_saveLock) {
                if (IsDataReloading || _doingChanges != 0 || _savingThreadId != -1 && _savingThreadId != Environment.CurrentManagedThreadId) {
                    return OperationResult.FailedRetryable("Speicherung oder Nachladen läuft");
                }
                PauseDataReload();
            }

            try {
                result = LoadChunkFile(chunkId, newestFile, chunkFiles, chunkContent);
            } finally {
                ResumeDataReload();
            }
        }

        if (result.ValueTrue) { CleanupOldChunkFiles(chunkFiles); }
        return result;
    }

    private static OperationResult ReadChunkFile(string chunkId, string newestFile, out byte[]? rawBytes) {

        rawBytes = IO.ReadAllBytes(newestFile, 5).Value as byte[];
        if (rawBytes is not { Length: > 0 }) {
            return OperationResult.Failed($"Chunk '{chunkId}' konnte nicht gelesen werden");
        }

        // Für Parsing entpacken (Chunk-Dateien werden gezippt gespeichert)
        byte[] chunkContent;
        if (rawBytes.IsZipped()) {
            chunkContent = rawBytes.UnzipIt() ?? [];
            if (chunkContent.Length == 0) {
                return OperationResult.Failed($"Chunk '{chunkId}' konnte nicht entpackt werden");
            }
        } else {
            chunkContent = rawBytes;
        }

        if (!FragmentRecord.HasValidEofMarker(chunkContent)) { return OperationResult.Failed($"Chunk '{chunkId}' ist unvollständig."); }
        return new OperationResult(chunkContent);
    }

    /// <summary>
    /// Übernimmt die geprüfte Chunk-Datei und aktualisiert Dateiname und Hash.
    /// </summary>
    private OperationResult LoadChunkFile(string chunkId, string newestFile, List<string> chunkFiles, byte[] chunkContent) {
        Develop.Message(ErrorType.Info, this, ImageCode.Tabelle, $"Lade Chunk '{chunkId}' von '{Filename.FileNameWithoutSuffix()}'");

        var basis = ChunkCompareBasis(chunkContent);
        var start = chunkContent.Length - basis.Length;
        if (!basis.IsEmpty &&
            (!FragmentRecord.TryParse(chunkContent, start, out var area, out var next, false) || area is not { Depth: 0 } ||
             ChunkPath.Count > 0 && !IsChunkArea(area.LeafType) ||
             !FragmentRecord.TryParse(chunkContent, next, out var list, out _, false) ||
             list is not { Depth: 1, TagType: FragmentTagType.ItemListChunk, DataType: FragmentDataType.String } ||
             !string.Equals(list.StringContent, chunkId, StringComparison.OrdinalIgnoreCase))) {
            return OperationResult.Failed($"Die Datei gehört nicht zu Chunk '{chunkId}'.");
        }

        var hash = Generic.GetSHA256HashString(basis);
        HashSet<string>? pending = null;
        var untracked = false;
        lock (_saveLock) {
            if (SaveRequired && !InitialSavePending) {
                if (_pendingChunkItems.Count > 0) { pending = new(_pendingChunkItems, StringComparer.OrdinalIgnoreCase); }
                untracked = _saveAllChunks && pending is null;
            }
        }

        var local = untracked || pending is not null && _storedChunkItems.TryGetValue(chunkId, out var stored) && stored.Overlaps(pending);
        if (!local && pending is not null) {
            foreach (var item in ChunkItemSource) {
                if (pending.Contains(item.KeyName) && item is IHasChunkValue value && value.ChunkId() == chunkId) {
                    local = true;
                    break;
                }
            }
        }

        if (_processedFile.ContainsKey(chunkId)) {
            var sameContent = _lastContentHash.TryGetValue(chunkId, out var previous) && hash == previous;
            if (local && (!sameContent || CheckEditLock(chunkId, chunkFiles).Length > 0)) {
                return OperationResult.FailedRetryable($"Chunk '{chunkId}' wurde extern geändert. Lokale Änderungen sind noch nicht gespeichert.");
            }
            if (sameContent) {
                _processedFile[chunkId] = newestFile;
                _lastUsed[chunkId] = DateTime.UtcNow;
                return OperationResult.SuccessFalse;
            }
        }
        if (local && CheckEditLock(chunkId, chunkFiles) is { Length: > 0 } error) { return OperationResult.FailedRetryable(error); }

        // Jüngere Einträge bleiben beim Laden erhalten.
        DateOfCurrentChunkLoadUtc = ExtractDateFromFileName(newestFile) ?? DateTime.MinValue;
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Ein nur teilweise übernommener Chunk darf nicht zurückgeschrieben werden.
        try {
            foreach (var (_, _, record) in ParseRecords(chunkContent)) {
                if (record is not { Depth: 2, TagType: FragmentTagType.ItemAdd, DataType: FragmentDataType.KeyNameType }) { continue; }
                var key = record.KeyNameContent;
                if (pending?.Contains(key) == true) {
                    return OperationResult.FailedRetryable($"Chunk '{chunkId}' enthält bereits einen lokalen Schlüssel: {key}");
                }
                keys.Add(key);
            }
            using var ms = new MemoryStream(chunkContent, 0, chunkContent.Length, false, true);
            ms.Position = start;
            if (!Owner.Deserialize(ms, 0) || ms.Position != ms.Length || IsDisposed || Owner is IDisposableExtended { IsDisposed: true }) {
                DeleteAllowed = false;
                SetReadOnly();
                return OperationResult.Failed($"Chunk '{chunkId}' Parsen fehlgeschlagen");
            }

            // Die Datei liefert auch Felder, die im Journal fehlen. Danach nur die jüngeren
            // Änderungen dieser Schlüssel anwenden, ohne sie erneut in der Historie zu buchen.
            List<byte[]> updates = [];
            lock (UndoLock) {
                foreach (var key in keys) {
                    if (!_chunkJournal.TryGetValue(key, out var changes) || changes[^1].EntryDateTimeUtc <= DateOfCurrentChunkLoadUtc) { continue; }
                    foreach (var change in changes) {
                        if (change.EntryDateTimeUtc > DateOfCurrentChunkLoadUtc && change.Entry is { } bytes) { updates.Add(bytes); }
                    }
                }
            }
            foreach (var bytes in updates) {
                using var journal = new MemoryStream(bytes, 0, bytes.Length, false, true);
                if (!ParseMainContent(journal)) {
                    DeleteAllowed = false;
                    SetReadOnly();
                    return OperationResult.Failed($"Journaländerung für Chunk '{chunkId}' konnte nicht übernommen werden.");
                }
            }
        } catch (Exception ex) {
            DeleteAllowed = false;
            SetReadOnly();
            return OperationResult.Failed(ex);
        } finally {
            DateOfCurrentChunkLoadUtc = DateTime.MinValue;
        }

        // Den Dateiinhalt nach dem Parsen freigeben, nur Stand und Schlüssel behalten.
        _storedChunkItems[chunkId] = keys;
        _processedFile[chunkId] = newestFile;
        _lastUsed[chunkId] = DateTime.UtcNow;
        _lastContentHash[chunkId] = hash;

        return OperationResult.SuccessTrue;
    }

    /// <summary>
    /// Aktualisiert die zuletzt verwendeten Chunks, beim ersten Laden alle bekannten.
    /// </summary>
    private bool RefreshLoadedChunks(bool firstTime, out bool loaded) {
        var chunkIds = _processedFile.Keys;
        if (firstTime) { return LoadChunks(chunkIds, false, out loaded); }

        var threshold = DateTime.UtcNow.AddMinutes(-SkipIfUnusedMinutes);
        return LoadChunks(chunkIds.Where(id => !_lastUsed.TryGetValue(id, out var lastUsed) || lastUsed > threshold), true, out loaded);
    }

    /// <summary>
    /// Liest höchstens vier Dateien parallel vor und übernimmt sie nacheinander in der vorgegebenen Reihenfolge.
    /// </summary>
    private bool LoadChunks(IEnumerable<string> chunkIds, bool refreshOnly, out bool loaded) {
        loaded = false;
        var ok = true;
        foreach (var ids in chunkIds.Chunk(4)) {
            if (IsDisposed) { return false; }
            var batch = new (string? Previous, List<string>? Files, OperationResult? Read)[ids.Length];
            void Read(int i) {
                _processedFile.TryGetValue(ids[i], out var previous);
                var files = GetChunkFilesOrderedByTime(GetChunkFolder(ids[i]), SuffixOfChunks);
                batch[i] = (previous, files, null);
                if (files is { Count: > 0 } && !string.Equals(files[0], previous, StringComparison.OrdinalIgnoreCase)) {
                    batch[i].Read = ReadChunkFile(ids[i], files[0], out _);
                }
            }

            if (ids.Length == 1) { Read(0); } else { Parallel.For(0, ids.Length, Read); }

            for (var i = 0; i < ids.Length; i++) {
                if (IsDisposed) { return false; }
                var (previous, files, read) = batch[i];
                _processedFile.TryGetValue(ids[i], out var current);
                if (!string.Equals(previous, current, StringComparison.OrdinalIgnoreCase)) {
                    // Zwischenzeitlich geladene oder gespeicherte Stände nicht zurücksetzen.
                    files = GetChunkFilesOrderedByTime(GetChunkFolder(ids[i]), SuffixOfChunks);
                    read = null;
                } else if (refreshOnly && files is { Count: > 0 } && string.Equals(files[0], current, StringComparison.OrdinalIgnoreCase)) {
                    // Ein unveränderter Hintergrundabgleich verlängert die Nutzungsfrist nicht.
                    continue;
                }
                var result = LoadChunkWithChunkId(ids[i], files, read);
                if (result.IsFailed) {
                    ok = false;
                    DeleteAllowed = false;
                    Develop.Message(ErrorType.Warning, this, ImageCode.Tabelle, result.FailedReason);
                }
                loaded |= result.Value is true;
            }
        }
        return ok;
    }

    #endregion

    #region Laden

    /// <summary>
    /// Lädt eine gültige Kopf-Datei mit dem zugehörigen Datenbestand.
    /// </summary>
    /// <param name="info">Datei-Info, z. B. Dateiname oder Bereichsname.</param>
    /// <param name="setreadonly">Setzt die Datei auf Readonly</param>
    /// <param name="head">Bereits für diese Datei gelesener Kopf oder null zum Einlesen.</param>
    public void LoadFromFile(string info, bool setreadonly, byte[]? head) {
        if (!PrepareLoad(info, out var fileNameToLoad)) { return; }

        Filename = fileNameToLoad;

        // Einen fehlenden oder ungültigen Layout-Kopf beim Laden nicht ersetzen.
        if (!HasValidHead(head ?? IO.ReadAllBytes(Filename, 5).Value as byte[])) {
            SetReadOnly();
            _ = FilesInLoad.TryRemove(fileNameToLoad, out _);
            return;
        }

        LoadCore(fileNameToLoad, setreadonly);
    }

    /// <summary>
    /// Prüft die Basis-Voraussetzungen zum Laden und behandelt den Konflikt-Fall
    /// (Datei wird bereits von einer anderen Instanz geladen). Fragt auch die
    /// OwnerClass ab: Ist das besitzende Objekt verworfen, wird still abgebrochen.
    /// Liefert false, wenn der Aufruf damit abgeschlossen ist.
    /// </summary>
    private bool PrepareLoad(string info, out string fileNameToLoad) {
        fileNameToLoad = string.Empty;

        if (IsDisposed) { return false; }

        // Nicht gebunden oder Besitzer bereits verworfen: kein Laden.
        if (Owner is not IDisposableExtended { IsDisposed: false }) { return false; }

        if (string.IsNullOrEmpty(info)) { throw Develop.DebugError("Dateiname nicht angegeben!"); }
        fileNameToLoad = info.NormalizeFile();

        // Bereits geladene Datei erneut laden: No-Op.
        if (MainLoadDone && string.Equals(fileNameToLoad, Filename, StringComparison.OrdinalIgnoreCase)) { return false; }

        if (MainLoadDone && !string.IsNullOrEmpty(Filename)) { throw Develop.DebugError("Geladene Dateien können nicht als neue Dateien geladen werden."); }

        if (!AllowLoad(fileNameToLoad)) {
            SetReadOnly();
            return false;
        }

        return true;
    }

    /// <summary>
    /// Standard-Ablauf nach dem Setzen des Dateinamens: lädt die Kopf-Daten über
    /// LoadMainDataCore, vollzieht die Lebenszyklus-Schritte und meldet das Ergebnis.
    /// </summary>
    private void LoadCore(string fileNameToLoad, bool setreadonly) {
        PauseTimer();

        var changeAtLoadStart = ChangeCount;

        try {
            OnLoading();

            var readStartedUtc = DateTime.UtcNow;
            if (!LoadMainDataCore(out var allFiles)) { return; }
            if (InitialSavePending) {
                // Auf Netzlaufwerken kann der Komplettstand erst nach den Journalen sichtbar werden.
                Pause(0.25, false);
                readStartedUtc = DateTime.UtcNow;
                if (IsDisposed || !LoadMainDataCore(out allFiles)) { return; }
            }

            if (!ReadOnly && !RefreshCore(true, allFiles, readStartedUtc, false)) {
                // Ein Journal kann während der Verzeichnisabfrage noch im Aufbau gewesen sein.
                readStartedUtc = DateTime.UtcNow;
                if (ReadOnly) { return; }
                if (IO.GetStorageEntries(HeadFolder(), false, false) is not { } retryFiles ||
                    !RefreshCore(true, retryFiles, readStartedUtc, true)) {
                    // Ohne vollständige Basis nie eine Erstanlage oder einen teilweise geparsten Stand freigeben.
                    if (ReadOnly) { return; }
                    SetReadOnly();
                    if (InitialSavePending) { return; }
                    Develop.Message(ErrorType.Warning, this, ImageCode.Diskette, $"Änderungen von '{Filename}' konnten nicht vollständig geladen werden. Schreibschutz ist aktiv.");
                }
            }

            if (setreadonly) { SetReadOnly(); }
            if (!ReadOnly) { CheckWritePermissionAfterLoad(); }
            MainLoadDone = true;
            if (!ReadOnly && !InitialSavePending) { TryToSetMeTemporaryMaster(); }
            OnLoaded(true);

            // Änderungen während des Ladens und Erstanlagen bleiben speicherbedürftig.
            lock (_saveLock) {
                if (_markChangedCount == changeAtLoadStart && !InitialSavePending) {
                    _saveAllChunks = false;
                    SaveRequired = false;
                }
            }

            if (!IsDisposed && DropMessages) { Develop.Message(ErrorType.Info, this, ImageCode.Tabelle, $"Laden abgeschlossen: {fileNameToLoad.FileNameWithSuffix()}"); }
        } catch (Exception ex) {
            Develop.Message(ErrorType.Warning, this, ImageCode.Tabelle, $"Laden von '{Filename}' fehlgeschlagen: {ex.Message}");
            SetReadOnly();
            MainLoadDone = false;
        } finally {
            FilesInLoad.TryRemove(fileNameToLoad, out _);
            ResumeTimer();
        }
    }

    /// <summary>
    /// Lädt den neuesten vollständigen Kopf-Snapshot oder erkennt einen reinen Journalbestand.
    /// </summary>
    /// <param name="allFiles">Die Dateien des _Head-Ordners; der Aufrufer reicht sie
    /// an den Aktualisierungs-Lauf weiter, damit der Ordner nur einmal gelistet wird.</param>
    private bool LoadMainDataCore(out string[] allFiles) {
        if (IO.GetStorageEntries(HeadFolder(), false, false) is not { Length: > 0 } files) {
            allFiles = [];
            SetReadOnly();
            return false;
        }
        allFiles = files;
        _chunkFolderExisted = true;
        _chunkFolderCheckUtc = DateTime.UtcNow;
        var snapshots = GetSnapshotFilesNewestFirst(allFiles);

        foreach (var candidate in snapshots) {
            // Read mit Retry: Ein anderer Master kann die Datei gerade anlegen.
            if (IO.ReadAllBytes(candidate, 5).Value is not byte[] rawBytes || rawBytes.Length == 0) { continue; }

            byte[] content;
            if (rawBytes.IsZipped()) {
                content = rawBytes.UnzipIt() ?? [];
            } else {
                content = rawBytes;
            }

            // Bei einem unvollständigen Snapshot ist nur lesender Zugriff auf den Vorgänger sicher.
            if (!FragmentRecord.HasValidEofMarker(content)) { continue; }

            // Binärer Snapshot (Fragment-Sätze): Blockweise über den Inhalts-Seam einlesen
            if (content is not { Length: > 0 } || content[0] != FragmentRecord.StandardStorageType) {
                SetReadOnly();
                return false;
            }

            using var ms = new MemoryStream(content, 0, content.Length, false, true);

            if (!ParseMainContent(ms)) {
                SetReadOnly();
                return false;
            }

            _mySnapshotFile = candidate;
            LastSaveMainFileUtcDate = ExtractDateFromFileName(candidate) ?? DateTime.UtcNow;

            // Merker, welche Kopf-Version der eigene Speicherstand abbildet.
            _loadedSnapshotUtcDate = LastSaveMainFileUtcDate;
            InitialSavePending = false; // vollständiger Stand aus dem Snapshot geladen
            // Vor dem ersten Journallesen muss der Chunk-Pfad aus dem geladenen Kopf feststehen.
            OnRefreshDataSystems();
            if (candidate != snapshots[0]) {
                DeleteAllowed = false;
                SetReadOnly();
                Develop.Message(ErrorType.Warning, this, ImageCode.Diskette, $"Der neueste Stand von '{Filename}' ist nicht lesbar. Der ältere Stand wurde schreibgeschützt geöffnet.");
            }
            return true;
        }

        if (snapshots.Count > 0 || !Array.Exists(files, f => string.Equals(f.FileSuffix(), SuffixOfFragments, StringComparison.OrdinalIgnoreCase))) {
            SetReadOnly();
            return false;
        }

        // Ohne Basisstand nur eine schreibgeschützte Wiederherstellung aus Journalen zulassen.
        InitialSavePending = true;
        return true;
    }

    /// <summary>
    /// Dateiberechtigte Prüfung nach dem gelungenen Einlesen: Das Chunk-Arbeitsverzeichnis muss schreibbar sein.
    /// </summary>
    private void CheckWritePermissionAfterLoad() {
        if (Develop.AllReadOnly && Generic.IsCli()) { return; }
        var opr = IO.CanWriteInDirectory(BaseChunkFolder());

        if (opr.IsFailed) { SetReadOnly(); }
    }

    #endregion

    #region Periodischer Tick

    /// <summary>
    /// Periodischer Tick: lädt bei RefreshOnTick fremde Journale nach und
    /// speichert nach Inaktivität oder Vielzahl von Ticks.
    /// </summary>
    public void CheckerTick() {
        // Tick-Nachladen: Instanzen ohne eigene periodische Nachlade-Quelle
        // kommen so an fremde Änderungen und bleiben komplettierungsfähig.
        _refreshTickCount = Math.Min(_refreshTickCount + 1, RefreshOnTickTicks);

        if (!ReadOnly && _refreshTickCount >= RefreshOnTickTicks) {
            _refreshTickCount = 0;
            _ = Refresh(false);
        }

        if (!SaveRequired || ReadOnly) {
            _checkerTickCount = 0;
            return;
        }

        _checkerTickCount++;
        _checkerTickCount = Math.Min(_checkerTickCount, 5000);

        var timeSinceLastAction = Develop.GetUserIdleSeconds();

        // Speichern nach 20 Ticks bei Benutzer-Inaktivität oder spätestens nach 110 Ticks.
        var mustSave = _checkerTickCount > 20 && timeSinceLastAction > 20 || _checkerTickCount > 110;

        if (mustSave) { _ = Save(); }

        if (!SaveRequired) { _checkerTickCount = 0; }
    }

    #endregion

    #region Interner Lebenszyklus

    /// <summary>
    /// Setzt den Reentrancy-Zähler für Lade- und Speichervorgänge; der
    /// statische Watcher überspringt die Instanz solange.
    /// </summary>
    private void PauseTimer() => Interlocked.Increment(ref _timerPaused);

    /// <summary>
    /// Gibt den Reentrancy-Zähler für Lade- und Speichervorgänge frei und
    /// startet die Nachlauf-Sperre für automatische Scripte.
    /// </summary>
    private void ResumeTimer() {
        Interlocked.Decrement(ref _timerPaused);
        RegisterLoadSaveFinished();
    }

    /// <summary>
    /// Setzt den Zähler für kritische Daten-Einspielungen; in diesem Fenster
    /// führen Ansichten keine endgültigen Entfernungen in ihren Einträgen durch.
    /// </summary>
    private void PauseDataReload() => Interlocked.Increment(ref _dataReloadPaused);

    /// <summary>
    /// Gibt den Zähler für kritische Daten-Einspielungen frei.
    /// </summary>
    private void ResumeDataReload() => Interlocked.Decrement(ref _dataReloadPaused);

    /// <summary>
    /// Löst das Disposed-Ereignis aus.
    /// </summary>
    private void OnDisposed() => Disposed?.Invoke(this, System.EventArgs.Empty);

    /// <summary>
    /// Löst das Loading-Ereignis aus.
    /// </summary>
    private void OnLoading() => Loading?.Invoke(this, System.EventArgs.Empty);

    /// <summary>
    /// Löst das Loaded-Ereignis aus.
    /// </summary>
    private void OnLoaded(bool isFirst) => Loaded?.Invoke(this, new SaveableFileLoadedEventArgs(isFirst));

    /// <summary>
    /// Löst das InvalidateView-Ereignis aus.
    /// </summary>
    private void OnInvalidateView() => InvalidateView?.Invoke(this, System.EventArgs.Empty);

    /// <summary>
    /// Löst das RefreshDataSystems-Ereignis aus.
    /// </summary>
    private void OnRefreshDataSystems() => RefreshDataSystems?.Invoke(this, System.EventArgs.Empty);

    /// <summary>
    /// Tick des statischen Watchers: trägt verworfene Instanzen aus und ruft
    /// CheckerTick aller geladenen, nicht gepausten Instanzen auf — dort liegt
    /// das Nachladen und das bedarfsgesteuerte Speichern. Ein Fehler im Tick
    /// wird gemeldet, darf den Prozess aber nicht beenden.
    /// </summary>
    private static void WatcherTick(object? state) {
        foreach (var instance in Instances.Keys) {
            if (instance.IsDisposed) {
                _ = Instances.TryRemove(instance, out _);
                continue;
            }

            // Während des Ladens/Speicherns und vor dem ersten Laden/Erstanlage nicht ticken.
            if (!instance.MainLoadDone || instance._timerPaused > 0) { continue; }

            try {
                instance.CheckerTick();
            } catch (Exception ex) {
                Develop.Message(ErrorType.Warning, instance, ImageCode.Tabelle, $"CheckerTick fehlgeschlagen: {ex.GetType().Name} {ex.Message} Aufrufstack={Develop.DiagStack()}");
            }
        }
    }

    /// <summary>
    /// Meldet das Ende eines Lade- oder Speichervorgangs und startet damit
    /// die Nachlauf-Sperre automatischer Scripte.
    /// </summary>
    public static void RegisterLoadSaveFinished() => Interlocked.Exchange(ref _lastLoadSaveFinishedUtcTicks, DateTime.UtcNow.Ticks);

    /// <summary>
    /// True, solange eine Instanz lädt oder speichert oder der letzte Lade-/
    /// Speichervorgang weniger als 30 Sekunden zurückliegt. Automatische
    /// Scripte warten in diesem Fenster.
    /// </summary>
    public static bool AnyLoadSaveActiveOrRecent() {
        if (DateTime.UtcNow.Ticks - Interlocked.Read(ref _lastLoadSaveFinishedUtcTicks) < LoadSaveCooldownSeconds * TimeSpan.TicksPerSecond) { return true; }
        foreach (var instance in Instances.Keys) {
            if (instance._timerPaused > 0) { return true; }
        }
        return false;
    }

    #endregion
}
