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
public sealed class SaveableFile : IDisposableExtended, IFragmentStoreable {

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
    /// Wert in Sekunden. Fremde Fragment-Journale, die jünger sind, gelten als
    /// in Bearbeitung: Der komplette Aktualisierungs-Lauf wird übersprungen und
    /// </summary>
    private const int FreshFragmentSkipSeconds = 5;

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
    /// chunkId (lowercase) → Dateiname der zuletzt geparten oder gespeicherten Chunk-Datei.
    /// Chunks werden nach dem Parsen verworfen, nur der Dateiname wird für
    /// Aktualitätsprüfungen vorgehalten.
    /// </summary>
    private readonly ConcurrentDictionary<string, string> _processedFile = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Reentrancy-Sperre für Refresh: 0 = frei, 1 = läuft.
    /// </summary>
    private int _isRefreshing;

    /// <summary>
    /// Serialisiert Save, Reorganize und Komplettierung je Instanz: Nur einer
    /// dieser datenverändernden Vorgänge läuft gleichzeitig. Nicht blockierend
    /// genutzt (Wait(0)) — Kollisionen werden übersprungen und später nachgeholt.
    /// </summary>
    private readonly SemaphoreSlim _saveSemaphore = new(1, 1);

    /// <summary>
    /// Hintergrund-Task des letzten Save-Aufrufs; Grundlage für IsSaving und
    /// das Warten beim Beenden.
    /// </summary>
    private Task? _saveTask;

    /// <summary>
    /// Sperre um _saveTask: dedizierte Task-Erzeugung in Save und Warten über
    /// WaitDiskOperationFinished.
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
    /// Ein veralteter 'existiert nicht'-Stand ist unschädlich — dieser Pfad gilt ohnehin
    /// als editierbar; ein veralteter 'existiert'-Stand scheitert spätestens am Schreibtest.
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
    /// Zuletzt gesehener Meister-Anspruchs-Benutzer aus den Journalen.
    /// </summary>
    private string _foreignMasterUser = string.Empty;

    /// <summary>
    /// Zuletzt gesehener Meister-Anspruchs-Rechner aus den Journalen.
    /// </summary>
    private string _foreignMasterMachine = string.Empty;

    /// <summary>
    /// Zuletzt gesehene Meister-Anspruchs-Instanz-Kennung aus den Journalen.
    /// </summary>
    private string _foreignMasterId = string.Empty;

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
    private Stream? _writer;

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
    /// True, wenn gelöscht und komplettiert werden darf. Ein fehlgeschlagener
    /// Leseversuch einer Fragment-Datei setzt false: Solange ist nicht sicher,
    /// ob alle Journale ausgelesen sind — nichts wird gelöscht und nicht
    /// komplettiert. Der nächste erfolgreich abgeschlossene Lese-Durchlauf
    /// stellt true wieder her.
    /// </summary>
    private bool DeleteAllowed { get; set; } = true;

    /// <summary>
    /// Dateiname der aktuell geführten Journal-Datei; leer, wenn kein Writer offen ist.
    /// </summary>
    private string _myJournalFile = string.Empty;

    /// <summary>
    /// Die Journal-Dateien, deren Änderungen noch nicht in einem Snapshot enthalten sind.
    /// </summary>
    private readonly List<string> _filesNotIncluded = [];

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
    public bool SaveRequired { get; set; }

    /// <summary>
    /// True, solange der initiale Speichervorgang (Erstanlage) noch aussteht.
    /// </summary>
    public bool InitialSavePending { get; set; }

    /// <summary>
    /// True, wenn die Daten nur noch gelesen werden dürfen; einmal gesetzt nicht zurücknehmbar.
    /// </summary>
    public bool ReadOnly { get; private set; }

    /// <summary>
    /// True, wenn der initiale Ladevorgang abgeschlossen ist (auch im Fehlerfall).
    /// </summary>
    public bool MainLoadDone { get; private set; }

    /// <summary>
    /// True, wenn das Objekt verworfen wurde.
    /// </summary>
    public bool IsDisposed { get; private set; }

    /// <summary>
    /// True, während gerade Daten neu eingespielt werden; Ansichten dürfen in
    /// diesem Fenster keine endgültigen Entfernungen in ihren Einträgen vornehmen.
    /// </summary>
    public bool IsDataReloading => _dataReloadPaused > 0;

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
    public bool DataFreshEnough => DateTime.UtcNow.Subtract(_isInCache).TotalMinutes <= 1;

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
    public bool IsMaster { get; private set; }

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
                return IsMaster ? UserName : _foreignMasterUser;
            }
        }
    }

    /// <summary>
    /// Rechner des zuletzt gesehenen Meister-Anspruchs; der eigene schlägt den fremden.
    /// </summary>
    public string MasterMachine {
        get {
            lock (_masterClaimLock) {
                return IsMaster ? Environment.MachineName : _foreignMasterMachine;
            }
        }
    }

    /// <summary>
    /// Instanz-Kennung des zuletzt gesehenen Meister-Anspruchs; der eigene schlägt den fremden.
    /// </summary>
    public string MasterId {
        get {
            lock (_masterClaimLock) {
                return IsMaster ? MyId : _foreignMasterId;
            }
        }
    }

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

    #region IFragmentStoreable

    /// <summary>
    /// Bubbling-Event der Schnittstelle; die Verwaltung löst es nie aus.
    /// </summary>
    public event EventHandler<FragmentChangedEventArgs>? FragmentChanged;

    /// <summary>
    /// Zähler der aktiven Event-Unterdrückungen; die Verwaltung feuert nie eigene Blätter.
    /// </summary>
    public EventSuppressCounter EventSuppressor { get; } = new();

    /// <summary>
    /// Eine Verwaltung hat keine übernehmbaren Inhalte; jede Übernahme wird abgelehnt.
    /// </summary>
    public string Update(IFragmentStoreable source, string comment) => "Verwaltung hat keine übernehmbaren Inhalte";

    /// <summary>
    /// Die Verwaltung hat keine eigenen Blatt-Sätze; ihre Identität trägt der
    /// Typ-Satz des Standard-Kopfes. Kopf-Blöcke bestehen daher nur aus Tags.
    /// </summary>
    public bool SerializeCore(Stream stream, int depth) => true;

    /// <summary>
    /// Verarbeitet den Kopf-Block; die Verwaltung hat keine eigenen Blatt-Sätze,
    /// unbekannte Blatt-Typen werden übersprungen.
    /// </summary>
    public bool DeserializeThis(Stream stream, FragmentRecord record) => true;

    /// <summary>
    /// Löst das FragmentChanged-Event aus; die Verwaltung ändert sich nie über diesen Weg.
    /// </summary>
    public void OnFragmentChanged(FragmentChangedEventArgs e) {
        if (IsDisposed || EventSuppressor.IsSuppressed) { return; }
        FragmentChanged?.Invoke(this, e);
    }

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
    /// Setzt den Schreibschutz endgültig und schließt den Journal-Writer; der Grund wird protokolliert.
    /// </summary>
    public void SetReadOnly() {
        if (ReadOnly) { return; }

        ReadOnly = true;

        CloseWriter();
    }

    /// <summary>
    /// Erzwingt den Speicher-Bedarf ohne eigenen Journal-Eintrag; der nächste
    /// Speichervorgang schreibt den aktuellen Stand. LogUndoEntry ruft die Routine
    /// nach jedem geschriebenen Journal-Eintrag selbst — öffentliche Rufe sind nur
    /// für Änderungen ohne Journal-Satz gedacht (z. B. Ansichts-Stände, erzwungene
    /// Zweit-Speicherung).
    /// Der Zähler macht die Rufe während eines laufenden Speichervorgangs
    /// erkennbar: SaveInternal darf den Speicher-Bedarf am Ende nur zurücksetzen,
    /// wenn sich der Zähler seit seinem Start nicht verändert hat — sonst würde
    /// eine während des Schreibens gemachte Änderung ihren Speicher-Bedarf
    /// verlieren (die Journal-Einträge sind zwar gesichert, aber der nächste
    /// Speicher-Tick würde die Chunks nicht nachziehen).
    /// </summary>
    public void MarkChanged() {
        Interlocked.Increment(ref _markChangedCount);
        SaveRequired = true;
        LastChangeUtc = DateTime.UtcNow;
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
    /// Verbucht einen kompletten Undo-Eintrag samt Fingerabdruck; einen bereits
    /// bekannten Fingerabdruck verwirft sie. Läuft im UndoLock.
    /// </summary>
    private void AddUndoEntry(IReadOnlyList<FragmentRecord> entry) {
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
    public bool AllowLoad(string filename) => FilesInLoad.TryAdd(filename.ToUpperInvariant(), default);

    /// <summary>
    /// True, wenn diese Instanz temporärer Master werden darf: Datenstand frisch,
    /// nicht eingefroren und kein fremder Meister-Anspruch aktiv.
    /// </summary>
    public bool AmITemporaryMaster() => DataFreshEnough && !ReadOnly && ForeignMasterAllowsUs();

    /// <summary>
    /// Setzt den Master-Stempel dieser Instanz und trägt den Anspruch als
    /// Steuer-Sätze ins Journal, damit andere Prozesse ihn erkennen.
    /// Läuft der Anspruch bereits und ist nicht abgelaufen, bleibt der
    /// Erst-Stempel erhalten und nur der Journal-Antrag wird aufgefrischt —
    /// sonst startet der Propagations-Schutz erneut und verwaiste Zeilen
    /// warten zusätzlich die volle Anspruchs-Frist.
    /// </summary>
    public void MasterMe() {
        if (IsMaster && DateTime.UtcNow.Subtract(MasterSinceUtc).TotalMinutes < MasterClaimMinutes) {
            WriteMasterClaim();
            return;
        }

        IsMaster = true;
        MasterSinceUtc = DateTime.UtcNow;
        WriteMasterClaim();
    }

    /// <summary>
    /// Versucht, diese Instanz zum Master zu machen, wenn sie es noch nicht ist
    /// und die Daten aktuell genug sind.
    /// </summary>
    public void TryToSetMeTemporaryMaster() {
        if (!IsMaster && AmITemporaryMaster()) { MasterMe(); }
    }

    /// <summary>
    /// Gibt den eigenen Meister-Anspruch prozessübergreifend auf: Steuer-Sätze mit
    /// „Unset“-Kennung und zurückdatiertem Zeitpunkt werden ins Journal geschrieben.
    /// </summary>
    public void UnMasterMe() {
        if (!IsMaster) { return; }
        IsMaster = false;

        if (Develop.AllReadOnly) { return; }

        try {
            lock (_writerLock) {
                if (_writer is null) { StartWriter(); }
                if (_writer is null) { return; }

                _ = FragmentRecord.Append(_writer, 0, FragmentTagType.MasterUser, "Unset: " + UserName);
                _ = FragmentRecord.Append(_writer, 0, FragmentTagType.MasterTimeUtc, DateTime.UtcNow.AddMinutes(-2 * MasterClaimMinutes));
                _writer.Flush();
            }
        } catch (Exception ex) {
            Develop.DebugPrint(ErrorType.Warning, "Meister-Freigabe nicht geschrieben: " + Filename, ex);
        }
    }

    /// <summary>
    /// Trägt den eigenen Meister-Anspruch als Steuer-Sätze ins Journal; andere
    /// Instanzen erkennen ihn beim Nachladen der Journale. Ein Schreibfehler ist
    /// unkritisch: Der Anspruch bleibt dann nur prozessintern.
    /// </summary>
    private void WriteMasterClaim() {
        if (Develop.AllReadOnly) { return; }

        try {
            lock (_writerLock) {
                if (_writer is null) { StartWriter(); }
                if (_writer is null) { return; }

                _ = FragmentRecord.Append(_writer, 0, FragmentTagType.MasterUser, UserName);
                _ = FragmentRecord.Append(_writer, 0, FragmentTagType.MasterTimeUtc, DateTime.UtcNow);
                _ = FragmentRecord.Append(_writer, 0, FragmentTagType.MasterApp, Develop.AppExe());
                _ = FragmentRecord.Append(_writer, 0, FragmentTagType.MasterMachine, Environment.MachineName);
                _ = FragmentRecord.Append(_writer, 0, FragmentTagType.MasterId, MyId);
                _writer.Flush();
            }
        } catch (Exception ex) {
            Develop.DebugPrint(ErrorType.Warning, "Meister-Anspruch nicht geschrieben: " + Filename, ex);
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
            if (_foreignMasterUser.StartsWith("Unset", StringComparison.Ordinal)) { return true; }
            if (_foreignMasterUser == UserName && _foreignMasterMachine == Environment.MachineName && _foreignMasterId == MyId) { return true; }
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

        var chunkFolder = BaseChunkFolder();
        if (!IO.DirectoryExists(chunkFolder)) { return true; }

        var chunkIds = GetAvailableChunkIds();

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

        var loaded = false;
        var ok = true;
        OnLoading();

        foreach (var chunkId in chunkIds) {
            var result = LoadChunkWithChunkId(chunkId, GetChunkFilesOrderedByTime(GetChunkFolder(chunkId), SuffixOfChunks));
            loaded = loaded || result.Value is true;
            ok = ok && result.IsSuccessful;
        }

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

        var result = LoadChunkWithChunkId(chunkId, GetChunkFilesOrderedByTime(GetChunkFolder(chunkId), SuffixOfChunks));

        // Bei neuen Daten die Ansichten informieren (u. a. Spaltenbreiten neu berechnen).
        if (result.Value is true) { OnInvalidateView(); }

        return result;
    }

    /// <summary>
    /// Prüft die Edit-Sperre des Chunks des Chunk-Werts; ohne Wert entfällt die Prüfung.
    /// </summary>
    public string IsEditable(string chunk) {
        if (chunk is not { Length: > 0 }) { return string.Empty; }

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



        if (chunk is not { Length: > 0 }) { return string.Empty; }

        var chunkId = IHasChunkValueExtension.ChunkId(chunk);

        var folder = GetChunkFolder(chunkId);

        // Ein Listing dient der Sperren-Prüfung, dem Nachladen, der Neueste-Datei-
        // Prüfung und dem Aufräumen; ein fehlender Ordner liefert eine leere Liste
        // und damit nichts zu beanspruchen.
        var chunkFiles = GetChunkFilesOrderedByTime(folder, SuffixOfChunks);

        if (CheckEditLock(chunkId, chunkFiles) is { Length: > 0 } f) { return f; }

        var result = LoadChunkWithChunkId(chunkId, chunkFiles);

        if (result.IsFailed) { return result.FailedReason; }

        if (chunkFiles.Count == 0) { return string.Empty; }

        var newestFile = chunkFiles[0];

        // Bereits markiert: Die neueste Datei ist frisch und von dieser Instanz.
        if (ExtractDateFromFileName(newestFile) is { } fileDate
            && DateTime.UtcNow.Subtract(fileDate).TotalSeconds < EditLockSeconds
            && IsFileFromCurrentUser(newestFile)) { return string.Empty; }

        var claimedPath = $"{folder}{GenerateChunkTimestamp()}.{SuffixOfChunks}";

        if (!IO.FileCopy(newestFile, claimedPath, false)) { return $"Claim-Datei konnte nicht erstellt werden: {claimedPath}"; }

        // Buchhaltung: Der Claim trägt denselben Inhalt wie der geladene Stand.
        _processedFile[chunkId] = claimedPath;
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

        if (hasChunkPath) {
            // Mit Chunk-Spalte zuerst die alte Verteilung räumen und alle
            // Daten-Chunks schreiben: SaveChunks überspringt sonst als
            // verarbeitet markierte Chunks. Der Kopf-Snapshot trägt nur Items
            // ohne Chunk-Wert — schlägt das Schreiben fehl, darf nicht
            // komplettiert werden, sonst liegen diese Zeilen nirgends dauerhaft.
            RemoveAllChunkFolders(chunkFolder);

            var chunkError = SaveChunks();

            if (!string.IsNullOrEmpty(chunkError)) { return chunkError; }
        }

        var opr = PrepareNewSnapshot();

        if (opr.IsFailed) { return opr.FailedReason; }

        if (opr.Value is not List<byte> content) { return OperationResult.FailedInternalError.FailedReason; }

        var f = WriteSnapshotFile(content);

        if (!string.IsNullOrEmpty(f)) { return f; }

        if (IsDisposed) { return "Objekt ist bereits freigegeben"; }

        // Die eigene Komplettierung ist der neue Basis-Stand des Speichers.
        _loadedSnapshotUtcDate = LastSaveMainFileUtcDate;

        CloseWriter();
        StartWriter();

        MasterNeeded = false;
        _filesNotIncluded.Clear();

        if (!hasChunkPath) {
            // Ohne Chunk-Spalte liegen alle Zeilen im Kopf-Snapshot:
            // alle Chunk-Ordner löschen.
            RemoveAllChunkFolders(chunkFolder);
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

        var chunkFolder = BaseChunkFolder();

        if (IO.DirectoryExists(chunkFolder) && !EnsureDataLoaded(true, -1)) {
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
    /// Löscht alle Chunk-Ordner und verwirft deren Verarbeitungs-Stempel;
    /// ein fehlender Ordner liefert keine Untereinträge. Der _Head-Ordner
    /// der Kopf-Fragmente bleibt unangetastet.
    /// </summary>
    private void RemoveAllChunkFolders(string chunkFolder) {
        foreach (var subDir in IO.GetDirectories(chunkFolder)) {
            var chunkId = subDir.TrimEnd('\\').FileNameWithSuffix().ToLowerInvariant();

            if (chunkId.Equals(HeadFolderName, StringComparison.OrdinalIgnoreCase)) { continue; }

            IO.DeleteDir(subDir, false);
            _processedFile.TryRemove(chunkId, out _);
            _lastUsed.TryRemove(chunkId, out _);
            _lastContentHash.TryRemove(chunkId, out _);
        }
    }

    /// <summary>
    /// Liefert die dateirelevanten Gründe, warum das Objekt aktuell nicht
    /// editierbar ist: Lade-Zustand, laufende Speicherung und kritische
    /// Prozesse; das Chunk-Arbeitsverzeichnis muss beschreibbar sein. Der
    /// Schreibschutz (ReadOnly) wird separat geprüft.
    /// </summary>
    public string EditableError(bool isloading) {
        // Während des Hintergrund-Speicherns: keine Skripte, Zell-Änderungen und
        // Editoren; nur der speichernde Thread selbst läuft durch diese Prüfung.
        // Kurzes Speichern wird statt einer Ablehnung begrenzt abgewartet — eine
        // Abweisung erzeugt beim Aufrufer nur Rollback und Wiederholungsaufwand.
        if (_savingThreadId != -1 && _savingThreadId != Environment.CurrentManagedThreadId) {
            for (var warte = 0; warte < 50 && _savingThreadId != -1; warte++) {
                Develop.Message(ErrorType.Info, this, ImageCode.Auge, "Warte auf Speicherzugriff");
                Thread.Sleep(200);
            }
            if (_savingThreadId != -1 && _savingThreadId != Environment.CurrentManagedThreadId) { return "Tabelle wird gerade gespeichert."; }
        }

        // Zentrale Versions-Abfrage: Neuere Dateien werden weder bearbeitet noch
        // gespeichert und auch nicht mit Journal-Einträgen angereichert.
        if (Owner.VersionError() is { Length: > 0 } versionFehler) { return versionFehler; }

        // Eine frische Erstanlage ist vollständig im Speicher; der erste Save()
        // erzeugt die Datei und setzt MainLoadDone.
        if (!isloading && !MainLoadDone && !InitialSavePending) { return "Laden noch nicht abgeschlossen"; }

        if (string.IsNullOrEmpty(Filename)) { return "Fragmentpfad nicht gesetzt."; }

        if (_doingChanges > 0) { return "Aktuell läuft ein kritischer Prozess, Änderungen werden nachgeladen."; }

        // Frische Erstanlage: Der Ordner fehlt noch und wird vom ersten Save() angelegt.
        // Existenz-Prüfung mit TTL: Der periodische Tick ruft diese Prüfung sonst alle
        // 2 Sekunden pro Tabelle — ein unnötiger Metadaten-Roundtrip auf Netzlaufwerken.
        if (DateTime.UtcNow.Subtract(_chunkFolderCheckUtc).TotalSeconds >= 60) {
            _chunkFolderExisted = IO.DirectoryExists(BaseChunkFolder());
            _chunkFolderCheckUtc = DateTime.UtcNow;
        }

        if (!_chunkFolderExisted) { return string.Empty; }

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

        // Das Einspielen von Journal-/Snapshot-Inhalten ist keine Änderung: Die
        // Feuerstellen des Eigentümers stehen still, damit das Nachspielen seine
        // eigenen Sätze nicht erneut ins Journal schreibt.
        Owner.SuppressEvents();
        try {
            return Owner.Deserialize(stream, 0);
        } finally {
            Owner.ResumeEvents();
        }
    }

    /// <summary>
    /// Erzeugt den zu speichernden Inhalt: Erzeuger-Stempel und Objekt-Baum des
    /// besitzenden Objekts. Welche Änderungs-Historie eingeht, entscheidet der
    /// Aufrufer und übergibt sie. Liefert eine leere Liste, wenn der Inhalt
    /// ungültig ist. Vor dem Objekt-Baum wird der Erzeuger-Stempel geschrieben:
    /// beim ersten Speichern wird gestempelt, danach bleibt der Stempel der
    /// geladenen Datei erhalten.
    /// </summary>
    private List<byte> GenerateContentToSave(List<FragmentRecord> undos) {
        using var ms = new MemoryStream();

        _ = FragmentRecord.Append(ms, 0, FragmentTagType.FileCreateUser, _createUser is { Length: > 0 } u ? u : UserName);
        _ = FragmentRecord.Append(ms, 0, FragmentTagType.FileCreateTimeUtc, _createTimeUtc > DateTime.MinValue ? _createTimeUtc : DateTime.UtcNow);

        // Version-Kennung und Kennwort als standardisierte Kopf-Werte; ohne
        // Kennwort bleibt der Satz weg, dann gilt beim Laden: entsperrt.
        if (Owner.CurrentVersion is { Length: > 0 } versionTag) { _ = FragmentRecord.Append(ms, 0, FragmentTagType.VersionTag, versionTag); }

        if (Password is { Length: > 0 }) { _ = FragmentRecord.Append(ms, 0, FragmentTagType.Password, Password); }

        return Owner.Serialize(ms, 0, Owner.TypeName, undos) ? [.. ms.ToArray()] : [];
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

        while (FragmentRecord.TryReadNext(stream) is { } record) {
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
    /// Stellt sicher, dass die Kopf-Datei existiert und einen gültigen
    /// Layout-Kopf trägt. Fehlt sie oder ist sie leer (abgebrochene
    /// Erstanlage), wird sie neu geschrieben; ein abweichender Inhalt bleibt
    /// unangetastet und führt beim Laden zu einer klaren Fehlermeldung.
    /// Liefert den Inhalt der Kopf-Datei (null, wenn kein Dateiname gesetzt ist),
    /// damit Aufrufer die Gültigkeit ohne erneutes Lesen prüfen können.
    /// </summary>
    private byte[]? EnsureHeadFileExists() {
        if (Filename is not { Length: > 0 }) { return null; }

        if (IO.ReadAllBytes(Filename, 5).Value is byte[] { Length: > 0 } vorhanden) { return vorhanden; }

        // Nur eine bestätigt fehlende Datei wird neu geschrieben; existiert sie, aber
        // das Lesen lieferte nichts (Netzwerk-Fehler, Schreibvorgang läuft), bleibt der
        // Bestand unangetastet und die Gültigkeitsprüfung meldet den Zustand.
        if (IO.FileExists(Filename)) { return null; }

        return HeadFileBytes();
    }

    /// <summary>
    /// Serialisiert die Verwaltung als Fragment-Baum, schreibt die Kopf-Datei
    /// (bestehender Inhalt wird überschrieben) und liefert den geschriebenen Inhalt.
    /// </summary>
    private byte[]? HeadFileBytes() {
        if (Filename is not { Length: > 0 }) { throw Develop.DebugError("Dateiname für die Kopf-Datei fehlt."); }

        using var ms = new MemoryStream();

        if (!this.Serialize(ms, 0)) { throw Develop.DebugError("Kopf-Datei konnte nicht erzeugt werden."); }

        var bytes = ms.ToArray();
        var opr = IO.WriteAllBytes(Filename, bytes);
        if (opr.IsFailed) { throw Develop.DebugError("Kopf-Datei konnte nicht geschrieben werden: " + opr.FailedReason); }

        return bytes;
    }

    /// <summary>
    /// Schreibt die Kopf-Datei: Diese Verwaltung serialisiert sich als Fragment-Baum
    /// (Standard-Kopf mit Typ-Satz). Ein bestehender Inhalt wird überschrieben.
    /// </summary>
    public void WriteHeadFile() {
        _ = HeadFileBytes();
    }

    /// <summary>
    /// True, wenn der Inhalt ein gültiger Fragment-Baum mit aktuellem
    /// Format-Stempel ist. False bei leerem oder ungültigem Inhalt und
    /// bei fremden Format-Versionen. Läuft bewusst ohne Instanz: die Gültigkeit
    /// entscheidet, ob die Datei überhaupt geladen wird.
    /// </summary>
    public static bool HasValidHead(byte[]? bytes) {
        if (bytes is not { Length: > 0 }) { return false; }

        using var ms = new MemoryStream(bytes);

        while (FragmentRecord.TryReadNext(ms) is { } record) {
            if (!record.IsFileTag) { return false; } // Daten-Sätze gehören nicht in die Kopf-Datei

            if (record.TagType == FragmentTagType.SerializerVersion) {
                return string.Equals(record.StringContent, FragmentRecord.SerializerVersionCurrent, StringComparison.Ordinal);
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
    /// Stößt das Speichern als Fire-and-Forget-Hintergrund-Task an und kehrt
    /// sofort zurück. Läuft bereits ein Speichervorgang, wird der Aufruf
    /// verworfen — SaveRequired bleibt aktiv und der nächste Tick holt nach.
    /// Fehler werden gemeldet, nicht an den Aufrufer zurückgegeben.
    /// </summary>
    public OperationResult Save() {
        if (Develop.AllReadOnly) { return OperationResult.Success; }
        if (!SaveRequired) { return OperationResult.Success; }

        lock (_saveLock) {
            if (_saveTask is { IsCompleted: false }) {
                // Es läuft bereits ein Speichervorgang: einen Folge-Task anhängen,
                // der danach den dann aktuellen Stand nachzieht — so deckt
                // WaitDiskOperationFinished auch die neuesten Änderungen ab.
                var vorgänger = _saveTask;
                _saveTask = Task.Run(async () => {
                    await vorgänger;
                    try {
                        return SaveCore();
                    } catch (Exception ex) {
                        return OperationResult.Failed(ex);
                    }
                });
                return OperationResult.Success;
            }

            _saveTask = Task.Run(() => {
                try {
                    return SaveCore();
                } catch (Exception ex) {
                    return OperationResult.Failed(ex);
                }
            });
        }

        return OperationResult.Success;
    }


    /// <summary>
    /// Wartet auf das Ende eines laufenden Hintergrund-Speicher-Tasks —
    /// für das Beenden und andere kritische Punkte. Während des Wartens
    /// erscheint alle 5 Sekunden eine Statusmeldung; die Methode kehrt erst
    /// zurück, wenn keine Speicherung mehr ausständig ist.
    /// </summary>
    public void WaitDiskOperationFinished() {
        while (true) {
            Task? t;
            lock (_saveLock) {
                t = _saveTask;
            }
            if (t is not { IsCompleted: false }) { return; }

            _ = t.Wait(TimeSpan.FromSeconds(5));
            if (t.IsCompleted) { return; }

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
        if (IsDisposed) { return OperationResult.Failed("Objekt ist bereits freigegeben"); }

        if (!_saveSemaphore.Wait(0)) { return OperationResult.FailedRetryable("Anderer Speichervorgang läuft"); }

        // Checker-Tick (Skripte) stoppen und fremde Threads über EditableError blockieren.
        PauseTimer();
        _savingThreadId = Environment.CurrentManagedThreadId;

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
            _savingThreadId = -1;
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
        var markChangedAtStart = Interlocked.Read(ref _markChangedCount);

        // Scoped-Chunk-Save (z. B. Konvertierung eines einzelnen Chunks): Der
        // Kopf-Journal-Flush ist dort ohne Bedeutung — nur die Ziel-Chunks schreiben.
        if (!InitialSavePending && ScopedSaveChunkIds is not null) {
            if (markChangedAtStart == Interlocked.Read(ref _markChangedCount)) { SaveRequired = false; }

            return SaveChunks();
        }

        var headError = SaveHeadInternal();
        if (!string.IsNullOrEmpty(headError)) { return headError; }

        var chunkError = SaveChunks();

        // SaveRequired erst nach dem vollständigen Chunk-Schreiben zurücksetzen:
        // Beobachter (Beenden, Warte-Routinen) dürfen den Stand nicht für
        // vollständig gespeichert halten, während Chunk-Dateien noch fehlen.
        // Bei Fehler bleibt der Speicherwillen bestehen — der nächste Versuch holt nach.
        // Kam während des Speicherns eine Änderung dazu, bleibt der Bedarf ebenfalls
        // bestehen — der nächste Speichervorgang erfasst sie in Chunks und Snapshot.
        if (string.IsNullOrEmpty(chunkError) && markChangedAtStart == Interlocked.Read(ref _markChangedCount)) { SaveRequired = false; }

        return chunkError;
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
            var opr = PrepareNewSnapshot();

            if (opr.IsFailed) { return opr.FailedReason; }
            if (opr.Value is not List<byte> content) { return OperationResult.FailedInternalError.FailedReason; }

            var f = WriteSnapshotFile(content);
            if (!string.IsNullOrEmpty(f)) { return f; }

            // Die Kopf-Datei erst nach dem Snapshot sicherstellen: Bricht die
            // Erstanlage ab, bleibt kein Kopf-Stub ohne Daten-Snapshot zurück.
            EnsureHeadFileExists();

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
            Develop.Message(ErrorType.Info, null, ImageCode.Diskette, $"Speichere '{Filename.FileNameWithoutSuffix}'");

            lock (_writerLock) {
                if (_writer is null) { return string.Empty; }
                _writer.Flush();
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
    /// <returns>True, wenn die Daten aktuell sind oder kein Lauf nötig war; false, wenn der Lauf ausgesetzt oder fehlgeschlagen ist.</returns>
    public bool Refresh(bool firstTime) {
        // Reentrancy-Sperre: Tick, Ansichten und UI-Aktionen können Refresh
        // zeitgleich aufrufen. Ohne Sperre würden sich die Aufrufe überlappen.
        if (Interlocked.CompareExchange(ref _isRefreshing, 1, 0) != 0) { return true; }

        try {
            if (IsDisposed || string.IsNullOrEmpty(Filename)) { return true; }

            return RefreshCore(firstTime, IO.GetFiles(HeadFolder()));
        } finally {
            Interlocked.Exchange(ref _isRefreshing, 0);
        }
    }

    /// <summary>
    /// Führt den Aktualisierungs-Lauf mit der vorgegebenen Dateiliste des
    /// _Head-Ordners aus: Eine einzige Ordner-Enumeration dient der
    /// Frische-Prüfung, dem Snapshot-Ersatz und dem Journal-Nachladen.
    /// </summary>
    /// <param name="firstTime">True beim Ladevorgang; die Frische-Prüfung entfällt.</param>
    /// <param name="allFiles">Die Dateien des _Head-Ordners, vom Aufrufer gelistet.</param>
    private bool RefreshCore(bool firstTime, string[] allFiles) {
        // Frisch veränderte fremde Fragmente: Ein anderer Benutzer schreibt
        // vermutlich noch an seinen Journalen. Der Lauf wird komplett
        // übersprungen und das Sperrflag gesetzt — Löschen und Komplettieren
        // bleiben ausgesetzt, bis ein späterer Lauf alles ausgelesen hat.
        if (!firstTime && HasFreshForeignFragment(allFiles)) {
            DeleteAllowed = false;
            if (!IsDisposed && DropMessages) { Develop.Message(ErrorType.Info, this, ImageCode.Tabelle, "Aktualisierung ausgesetzt, Fragmente frisch verändert: '" + Filename + "'"); }
            return false;
        }

        if (!RefreshHeadJournals(firstTime, allFiles)) { return false; }

        bool loaded;

        PauseDataReload();
        try {
            loaded = RefreshLoadedChunks(firstTime);
        } finally {
            ResumeDataReload();
        }

        if (loaded && !IsDisposed) {
            OnRefreshDataSystems();
            OnInvalidateView();
            OnLoaded(false);
        }

        return true;
    }

    /// <summary>
    /// Stellt sicher, dass die Kopf-Daten aktuell sind, indem vorab ein
    /// neuerer fremder Komplettstand übernommen und die Journale aller
    /// Benutzer nachgeladen werden.
    /// </summary>
    private bool RefreshHeadJournals(bool firstTime, string[] allFiles) {
        if (firstTime) {
            // Das erste Lesen deckt den kompletten Datei-Stand ab: Die Frische-
            // Buchhaltung erhält den Lese-Zeitpunkt, nicht das (ggf. Tage alte)
            // Datei-Datum — sonst bliebe eine frisch geladene Tabelle für immer
            // „nicht frisch genug" und der Master-Anspruch würde nie anerkannt.
            _isInCache = DateTime.UtcNow;
        }

        if (!IsDisposed && DropMessages) { Develop.Message(ErrorType.Info, this, ImageCode.Tabelle, "Lade Fragmente von '" + Filename.FileNameWithoutSuffix() + "'"); }

        // Fremden Komplettstand vorab übernehmen: Der neue Basis-Stand legt
        // die Toleranz-Prüfung des Journal-Nachladens fest.
        ReplaceByNewerSnapshot(GetSnapshotFilesNewestFirst(allFiles));

        // Zeitstempel VOR dem Lesen der Fragmente erfassen.
        // Wird als readStartedUtc an InjectData übergeben und dort als _isInCache
        // gesetzt sowie für die Toleranz-Prüfung der Komplettierung genutzt.
        // Konservativ: Fragmente, die während des Lesens hinzukommen, werden beim
        // nächsten Aufruf erneut gelesen - lieber doppelt als verloren.
        var readStartedUtc = DateTime.UtcNow;

        // Neuer Lese-Durchlauf: Löschen und Komplettieren sind wieder erlaubt;
        // ein Lesefehler in diesem Durchlauf setzt das Flag erneut auf false.
        DeleteAllowed = true;

        // Alle Journale des _Head-Ordners lesen — auch
        // Alt-Bestand mit Tabellennamen im Dateinamen.
        var fragmentFiles = allFiles.Where(f => string.Equals(f.FileSuffix(), SuffixOfFragments, StringComparison.OrdinalIgnoreCase)).ToList();
        fragmentFiles.Remove(_myJournalFile);

        var undoRecords = GetLastChanges(fragmentFiles);
        if (undoRecords.IsFailed) { return false; }

        var opr = InjectData(fragmentFiles, undoRecords, readStartedUtc, firstTime, allFiles);
        return opr.IsSuccessful;
    }

    /// <summary>
    /// True, wenn ein fremdes Fragment-Journal nach dem letzten Lese-Zyklus
    /// verändert wurde: Ein anderer Benutzer schreibt vermutlich noch, Löschen
    /// und Komplettieren bleiben ausgesetzt. Eigene Journale — auch die der
    /// Vorgänger-Sitzung mit gleichem Benutzer und Rechner — zählen nicht:
    /// eigene Saves und schnelle Neuanläufe dürfen das Nachladen der eigenen
    /// Daten nicht blockieren.
    /// </summary>
    private bool HasFreshForeignFragment(string[] allFiles) {
        var freshUntilUtc = DateTime.UtcNow.AddSeconds(-FreshFragmentSkipSeconds);
        var myPrefix = MyJournalPrefix();

        foreach (var thisf in allFiles) {
            if (!string.Equals(thisf.FileSuffix(), SuffixOfFragments, StringComparison.OrdinalIgnoreCase)) { continue; }
            if (thisf == _myJournalFile) { continue; }

            if (thisf.FileNameWithSuffix().StartsWith(myPrefix, StringComparison.OrdinalIgnoreCase)) { continue; }

            try {
                if (new FileInfo(thisf).LastWriteTimeUtc > freshUntilUtc) { return true; }
            } catch {
                // Unlesbare/verschwundene Datei: kein Grund zur Aussetzung.
            }
        }

        return false;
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
    /// Ersetzt den Speicherstand durch einen neueren fremden Komplettstand aus
    /// der übergebenen, nach Datum sortierten Snapshot-Liste.
    /// Der Kopf-Snapshot trägt nur Items ohne Chunk-Wert: Geladene Chunk-Zeilen
    /// bleiben unangetastet — Items mit Chunk-Wert gehören zu ihren Chunks und
    /// werden hier weder angerührt noch nachgeladen. Journale spielen im selben
    /// Zyklus die Nachfolger-Einträge ein; der Ersatz ist gegen Save, Reorganize
    /// und Komplettierung über die Reserve-Semaphore serialisiert.
    /// </summary>
    private void ReplaceByNewerSnapshot(List<string> snapshotFiles) {
        if (InitialSavePending || IsDisposed) { return; }

        // Läuft bereits ein datenverändernder Vorgang, wird der Ersatz im
        // nächsten Zyklus nachgeholt.
        if (!_saveSemaphore.Wait(0)) { return; }

        try {
            foreach (var candidate in snapshotFiles) {
                if (ExtractDateFromFileName(candidate) is not { } candidateDate) { continue; }

                // Kein Stand neuer als der eigene Basis-Stand: nichts zu ersetzen.
                if (candidateDate.Subtract(_loadedSnapshotUtcDate).TotalSeconds <= JournalToleranceSeconds) { return; }

                // Read mit Retry: Ein anderer Master kann die Datei gerade anlegen.
                if (IO.ReadAllBytes(candidate, 5).Value is not byte[] rawBytes || rawBytes.Length == 0) { return; }

                byte[] content;
                if (rawBytes.IsZipped()) {
                    content = rawBytes.UnzipIt() ?? [];
                } else {
                    content = rawBytes;
                }

                // Unvollständige Snapshots (Schreibvorgang läuft noch): Der
                // nächste Zyklus nimmt den vollständigen Stand.
                if (!FragmentRecord.HasValidEofMarker(content)) { return; }

                if (content is not { Length: > 0 } || content[0] != FragmentRecord.StandardStorageType) {
                    SetReadOnly();
                    return;
                }

                bool parsed;

                PauseDataReload();
                try {
                    using var ms = new MemoryStream(content);
                    parsed = ParseMainContent(ms);
                } finally {
                    ResumeDataReload();
                }

                if (!parsed) {
                    SetReadOnly();
                    return;
                }

                _mySnapshotFile = candidate;
                LastSaveMainFileUtcDate = candidateDate;
                _loadedSnapshotUtcDate = candidateDate; // Der fremde Komplettstand ist der neue Basis-Stand.
                InitialSavePending = false;
                _filesNotIncluded.Clear(); // Der Komplettstand enthält alle Einträge bis zu seinem Zeitstempel.

                // Dedup-Merker verwerfen: Der neue Basis-Stand kann zuvor angewendete
                // Journal-Einträge vermissen — deren erneutes Einspielen darf die
                // Dubletten-Sperre nicht blockieren; das Wieder-Einspielen ist idempotent.
                _processedHashes.Clear();

                // Geladene Chunks bleiben geladen: Items mit Chunk-Wert räumt der
                // Kopf-Snapshot nicht weg (Schutz in KeyedItemCollection.Update) —
                // hier wird nichts nachgeladen.
                Develop.Message(ErrorType.Info, this, ImageCode.Tabelle, "Übernehme Komplettstand: " + candidate.FileNameWithSuffix());
                return;
            }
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
        if (!fragmentFilename.StartsWith(HeadFolder(), StringComparison.OrdinalIgnoreCase)) { return "Die Datei liegt nicht im Fragment-Ordner: " + fragmentFilename; }
        if (!IO.FileExists(fragmentFilename)) { return "Fragment-Datei nicht gefunden: " + fragmentFilename; }

        // Ggf. bereits offenen Writer schließen (z. B. Master-Eintrag beim Laden):
        // Diese (fast leere) Neue-Datei darf das Aufräumen dann entsorgen.
        CloseWriter();

        // Ab sofort als eigene Datei führen: hält sie beim Nachladen aus den
        // Fremd-Fragmenten heraus und schützt sie vor Aufräum-Löschungen.
        _myJournalFile = fragmentFilename;
        _canDeleteWriter = false;

        // Satz 254 (ContinueEOF) anhängen: Die Datei endet nicht mehr auf EOF,
        // daher wählt sie kein zweiter Prozess zur Fortführung.
        var error = ContinueFragmentFile(fragmentFilename, out var writer);
        lock (_writerLock) {
            _writer = writer;
        }
        return error;
    }

    /// <summary>
    /// Löst das Freeze-Event aus: Das Objekt ist wegen eines kritischen Fehlers
    /// endgültig eingefroren; der Besitzer setzt seinen Freeze-Zustand.
    /// </summary>
    private void OnFreeze(string reason) {
        if (IsDisposed) { return; }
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
        if (entry is not { Count: > 0 }) { return true; }

        if (IsDisposed) { return false; }
        if (Develop.AllReadOnly) { return true; }

        byte[] entryBytes;

        // Die Eintrags-Bytes zuerst bauen: Ein nicht serialisierbarer Eintrag ist
        // unbrauchbar — ohne Journal-Satz darf die Änderung nicht durchgehen.
        try {
            using var ms = new MemoryStream();
            var failedRecord = entry.FirstOrDefault(record => !record.Append(ms, record.Depth));

            if (failedRecord is not null) {
                OnFreeze("Journal-Eintrag konnte nicht erzeugt werden: " + Filename + " — das Objekt wird eingefroren.");
                return false;
            }

            entryBytes = ms.ToArray();
        } catch (Exception ex) {
            Develop.Message(ErrorType.Error, this, ImageCode.Kritisch, "Journal-Eintrag konnte nicht erzeugt werden: " + Filename + " — " + ex.Message);
            return false;
        }

        try {
            lock (_writerLock) {
                if (_writer is null) { StartWriter(); }

                var written = false;
                try {
                    if (_writer is not null) {
                        _writer.Write(entryBytes, 0, entryBytes.Length);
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

                // Der Journal-Eintrag zieht den Datenstand nach: Den Speicher-Bedarf
                // an dieser einzigen Stelle markieren, nicht beim Aufrufer koppeln.
                MarkChanged();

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
        if (ReadOnly) { return "Die Datei ist schreibgeschützt."; }

        return EditableError(initialload);
    }

    /// <summary>
    /// Markiert einen Eintrags-Hash atomar als verbucht. Liefert false bei Duplikat.
    /// </summary>
    private bool MarkProcessed(string hash) => _processedHashes.TryAdd(hash, default);

    /// <summary>
    /// Liefert den Dedup-Hash eines Journal-Eintrags über seine kanonischen Bytes.
    /// </summary>
    private static string EntryHash(byte[] entry) => Convert.ToBase64String(entry).GetMD5Hash();

    /// <summary>
    /// Überprüft und erstellt den Journal-Ordner.
    /// </summary>
    private void CheckPath() {
        if (string.IsNullOrEmpty(Filename)) { return; }
        IO.CreateDirectory(HeadFolder());
    }

    /// <summary>
    /// Schließt den aktuellen Writer und löscht die Journal-Datei, falls sie keine
    /// permanenten Daten enthält. Abschließend wird der EOF-Satz geschrieben.
    /// </summary>
    private void CloseWriter() {
        lock (_writerLock) {
            var writerToClose = _writer;
            if (writerToClose is not null) {
                _writer = null;

                try {
                    _ = FragmentRecord.Append(writerToClose, 0, FragmentTagType.Eof, string.Empty);
                    writerToClose.Flush();
                } catch { } finally {
                    try {
                        writerToClose.Dispose();
                    } catch { }
                }

                if (_canDeleteWriter) {
                    // Eigenes Sitzungs-Journal ohne eigene Einträge: Best-effort
                    // ohne Lösch-Bestätigung.
                    IO.DeleteFile(_myJournalFile, 5f, false);
                }
            }
        }
    }

    /// <summary>
    /// Führt Aufräumarbeiten nach dem Laden von Fragmenten durch,
    /// inkl. Komplettierung und Bereinigung alter Dateien.
    /// </summary>
    /// <param name="fragmentFiles">Die im selben Lesezyklus ermittelten Fragment-Dateien.</param>
    /// <param name="startTimeUtc">UTC-Zeitpunkt des Lese-Starts des Nachlade-Durchlaufs</param>
    /// <param name="allFiles">Die Ordner-Auflistung vom Zyklus-Start; Grundlage der Snapshot-Erkennung und des Aufräumens.</param>
    private void DoWorkAfterLastChanges(List<string> fragmentFiles, DateTime startTimeUtc, IEnumerable<string> allFiles) {
        if (Ending || ReadOnly) { return; }
        if (!string.IsNullOrEmpty(EditableError(false))) { return; }

        // Ein Lesefehler in diesem Durchlauf: Nichts löschen und nicht komplettieren
        // — es ist nicht sicher, ob alle Journale ausgelesen sind. Der nächste
        // erfolgreich abgeschlossene Durchlauf erlaubt beides wieder.
        if (!DeleteAllowed) { return; }

        // Auch fremde Komplettierungen erkennen: Neuesten Snapshot-Stand übernehmen.
        // Die Auflistung vom Zyklus-Start dient beiden Prüfungen (Stempel + Aufräum),
        // damit der Refresh-Zyklus insgesamt nur ein Listing kostet.
        var snapshots = GetSnapshotFilesNewestFirst(allFiles);
        RefreshNewestSnapshotUtc(snapshots);

        MasterNeeded = DateTime.UtcNow.Subtract(LastSaveMainFileUtcDate).TotalMinutes > DoComplete;

        // Alte Snapshots räumen immer auf — unabhängig davon, ob fremde
        // Fragmente gelesen wurden.
        CleanupOldSnapshots(snapshots, startTimeUtc);

        if (fragmentFiles is { Count: >= 1 } && MasterNeeded && AmITemporaryMaster()) {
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

            // Komplettierung Fire-and-Forget im Hintergrund; gegen Save und
            // Reorganize über die Reserve-Semaphore serialisiert. Schlägt die
            // Reservierung fehl, läuft gerade ein anderer Vorgang — MasterNeeded
            // bleibt aktiv und der nächste Refresh-Zyklus komplettiert erneut.
            if (_saveSemaphore.Wait(0)) {
                _ = Task.Run(() => {
                    try {
                        CompleteAsMaster(startTimeUtc);
                    } finally {
                        _ = _saveSemaphore.Release();
                    }
                });
            }
        }

        if (fragmentFiles is not { Count: >= 1 }) { return; }

        if (DateTime.UtcNow.Subtract(startTimeUtc).TotalSeconds > AbortFragmentDeletion) { return; }

        #region Dateien schützen, deren Änderungen noch nicht in einem Snapshot stehen

        // Zusätzliche Safety zur Zeitstempel-Prüfung unten: Dateien, die in diesem
        // Durchlauf gelesen wurden und deren Items noch nicht in einem Snapshot
        // stehen (_filesNotIncluded), werden explizit aus der Lösch-Liste entfernt.
        // Nach einer erfolgreichen Komplettierung ist die Liste geleert -
        // dann greift ausschließlich die Zeitstempel-Prüfung.
        if (_filesNotIncluded.Count != 0) {
            // Snapshot statt Direkt-Enumeration: Die Fire-and-Forget-Komplettierung
            // leert die Liste parallel — das Live-Enumerieren wirft sonst
            // "Collection was modified". Ein veralteter Snapshot schützt Dateien
            // bewusst zu konservativ, statt sie zu früh zu löschen.
            foreach (var thisch in _filesNotIncluded.ToList()) {
                fragmentFiles.Remove(thisch);
            }
        }

        #endregion

        fragmentFiles.Shuffle();

        foreach (var thisf in fragmentFiles) {
            var f = thisf.FileNameWithoutSuffix();
            if (f.Length > 19) {
                var da = f[^19..];

                if (DateTimeTryParse(da, out var d2)) {
                    // Löschen nur gegen den eigenen Basis-Stand: Nur der geladene
                    // Stand bürgt dafür, dass die Einträge der Datei in einem
                    // Snapshot enthalten sind.
                    if (DateTime.UtcNow.Subtract(d2).TotalMinutes > DeleteFragmentsAfter &&
                         _loadedSnapshotUtcDate.Subtract(d2).TotalMinutes > DeleteFragmentsAfter) {
                        Develop.Message(ErrorType.Info, this, ImageCode.Tabelle, "Räume Fragmente auf: " + thisf.FileNameWithoutSuffix());
                        IO.DeleteFile(thisf, 0, false);
                        if (DateTime.UtcNow.Subtract(startTimeUtc).TotalSeconds > AbortFragmentDeletion) { break; }
                    }
                }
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
        if (IsDisposed || Ending) { return; }

        var opr = PrepareNewSnapshot();

        if (opr.IsFailed) {
            Develop.Message(ErrorType.Info, this, ImageCode.Tabelle, $"Komplettierung fehlgeschlagen: {opr.FailedReason}");
            return;
        }

        if (opr.Value is not List<byte> content) {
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

        Develop.Message(ErrorType.Info, this, ImageCode.Tabelle, "Erstelle neuen Komplettstand: " + Filename);

        var f = WriteSnapshotFile(content);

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
    /// Ermittelt die neuesten Änderungen aus den Journal-Dateien: Jede Datei wird
    /// generisch in Eintrags-Bytes (Basis-Tiefe 0) zerlegt und als flache Liste der
    /// Undo-Sätze geliefert; diese tragen ihre Eintrags-Daten (Entry, Container,
    /// EntryDateTimeUtc) als Felder. Einträge, die sicher vor der letzten
    /// Snapshot-Speicherung liegen, und bereits verbuchte Einträge werden übersprungen.
    /// </summary>
    /// <param name="fragmentFiles">Die zuvor ermittelten Journal-Dateien.</param>
    private OperationResult GetLastChanges(List<string> fragmentFiles) {
        if (ReadOnly) { return OperationResult.Failed("Die Datei ist schreibgeschützt."); }

        if (EditableError(true) is { Length: > 0 } f) { return OperationResult.Failed(f); }

        try {
            List<FragmentRecord> undoRecords = [];

            foreach (var thisf in fragmentFiles) {
                ReadJournalFile(thisf, undoRecords);
            }

            return new OperationResult(undoRecords);
        } catch { }
        return OperationResult.Failed("Fehler beim Lesen der Fragment-Journale.");
    }

    /// <summary>
    /// Zerlegt eine Journal-Datei in Einträge: Ein Eintrag beginnt an einem
    /// Daten-Satz der Tiefe 0 und umfasst alle tieferen Sätze; der Zeitstempel
    /// kommt aus dem Meta des ersten Satzes mit Meta. Kopf- und Steuer-Sätze der
    /// Datei-Ebene der Tiefe 0 und Müll-Zeilen werden übersprungen, Einträge ohne Meta verworfen; eine
    /// Datei mit abweichender Format-Version wird komplett übergegangen. Die
    /// Meta trägt den Benutzer nicht mehr; er kommt aus dem Kopf-Satz des
    /// Journals und wird den Undo-Sätzen des Eintrags injiziert. Jeder Undo-Satz
    /// erhält die Eintrags-Daten (Entry, Container, EntryDateTimeUtc) als Felder.
    /// </summary>
    private void ReadJournalFile(string container, List<FragmentRecord> undoRecords) {
        if (IO.ReadAllBytes(container, 5).Value is not byte[] rawBytes || rawBytes.Length == 0) {
            // Lesefehler (langsames/überlastetes Laufwerk): Löschen und Komplettieren
            // aussetzen — es ist nicht sicher, ob alle Journale ausgelesen sind.
            DeleteAllowed = false;
            return;
        }

        byte[] data;
        if (rawBytes.IsZipped()) {
            data = rawBytes.UnzipIt() ?? [];
            if (data.Length == 0) {
                DeleteAllowed = false;
                return;
            }
        } else {
            data = rawBytes;
        }

        var headUser = string.Empty;

        var pos = 0;

        while (pos < data.Length) {
            // Müll-Zeilen (z. B. unvollständiger Schreibvorgang): bis zum Zeilenende überspringen;
            // jeder Satz beginnt mit dem SpeicherTyp
            if (data[pos] != FragmentRecord.StandardStorageType) {
                var lineEnd = Array.IndexOf(data, (byte)'\n', pos);
                pos = lineEnd < 0 ? data.Length : lineEnd + 1;
                continue;
            }

            if (FragmentRecord.TryParse(data, pos, out var first, out var afterFirst) && first is not null) {
                if (first.Depth > 0 || first.IsFileTag) {
                    // Kopf-Benutzer merken; Blockreste ohne Eintrag bzw. übrige Kopf-Sätze überspringen.
                    // Abweichende Format-Version: die ganze Datei übergehen.
                    if (first.IsFileTag && first.TagType == FragmentTagType.FileSaveUser) { headUser = first.StringContent; }

                    // Abweichende Format-Version: die ganze Datei übergehen — und
                    // Löschen/Komplettieren aussetzen: Ihre Einträge können nicht
                    // geprüft werden, die Datei darf nicht gelöscht werden.
                    if (first.IsFileTag && first.TagType == FragmentTagType.SerializerVersion
                        && !string.Equals(first.StringContent, FragmentRecord.SerializerVersionCurrent, StringComparison.Ordinal)) {
                        DeleteAllowed = false;
                        return;
                    }

                    TrackForeignMasterClaim(first);

                    pos = afterFirst;
                    continue;
                }

                // Die Eintrags-Sätze tragen den Journal-Eigentümer und werden als Undo-Sätze übernommen;
                // der Benutzer wandert nur in Meta-Sätze — Meta-lose Sätze (Navigation) bleiben unverändert,
                // damit ihr Fingerabdruck dem der Historie entspricht.
                List<FragmentRecord> entryRecords = [WithJournalUser(first, headUser)];

                var entryStart = pos;
                var entryEnd = afterFirst;
                pos = afterFirst;

                var dateTimeUtc = first.HasMeta ? first.DateTimeUtc : DateTime.MinValue;
                var hasMeta = first.HasMeta;

                // Alle tieferen Sätze gehören zum Eintrag; der Meta-Stempel kommt
                // aus dem ersten Blatt-Satz mit Meta (Navigationssätze tragen keine).
                while (pos < data.Length && data[pos] == FragmentRecord.StandardStorageType) {
                    if (!FragmentRecord.TryParse(data, pos, out var inner, out var innerNext) || inner is null) { break; }

                    if (inner.Depth <= 0) { break; }

                    pos = innerNext;
                    entryEnd = innerNext;

                    if (!hasMeta && !inner.IsFileTag && inner.HasMeta) {
                        hasMeta = true;
                        dateTimeUtc = inner.DateTimeUtc;
                    }

                    if (!inner.IsFileTag) { entryRecords.Add(WithJournalUser(inner, headUser)); }
                }

                pos = entryEnd;

                if (!hasMeta) { continue; }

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
                if (!IsChunkArea(first.LeafType) && dateTimeUtc.AddSeconds(JournalToleranceSeconds) < _loadedSnapshotUtcDate) { continue; }

                var entry = data[entryStart..entryEnd];

                // Dedup bewusst erst anwendungsseitig (InjectData) verbuchen: Ein
                // dort fehlgeschlagener Eintrag bleibt so wiederholbar.
                foreach (var thisRecord in entryRecords) {
                    undoRecords.Add(thisRecord.WithEntry(entry, container, dateTimeUtc));
                }
            } else {
                // Unlesbarer Satz: Rest der Datei verwerfen.
                pos = data.Length;
            }
        }
    }

    /// <summary>
    /// Bucht Meister-Anspruchs-Sätze (MasterUser/MasterTimeUtc/MasterMachine/MasterId)
    /// aus den Journalen; der jeweils neuere Anspruch gewinnt.
    /// </summary>
    private void TrackForeignMasterClaim(FragmentRecord record) {
        lock (_masterClaimLock) {
            switch (record.TagType) {
                case FragmentTagType.MasterUser:
                    _foreignMasterUser = record.StringContent;
                    break;

                case FragmentTagType.MasterMachine:
                    _foreignMasterMachine = record.StringContent;
                    break;

                case FragmentTagType.MasterId:
                    _foreignMasterId = record.StringContent;
                    break;

                case FragmentTagType.MasterTimeUtc:
                    if (record.DateTimeContent > _foreignMasterSinceUtc) { _foreignMasterSinceUtc = record.DateTimeContent; }
                    break;
            }
        }
    }

    /// <summary>
    /// Injiziert die geladenen Journal-Einträge in die aktuelle Struktur: Die
    /// Undo-Sätze werden nach Eintrags-Zeitstempel sortiert; jeder Eintrag (gleiche
    /// Entry-Referenz) wird einmalig über den Inhalts-Seam angewendet und seine
    /// Sätze (mit injiziertem Benutzer) in die Änderungs-Historie übernommen.
    /// </summary>
    /// <param name="fragmentFiles">Die im selben Lesezyklus ermittelten Fragment-Dateien.</param>
    /// <param name="undoRecords">Die Undo-Sätze aus GetLastChanges.</param>
    /// <param name="readStartedUtc">UTC-Zeitpunkt vor dem Lesen der Journale; Grundlage der Toleranz-Prüfung bei der Komplettierung</param>
    /// <param name="initialload"></param>
    /// <param name="allFiles">Die Ordner-Auflistung vom Zyklus-Start; Grundlage der nachgelagerten Snapshot-Prüfungen.</param>
    private OperationResult InjectData(List<string> fragmentFiles, OperationResult undoRecords, DateTime readStartedUtc, bool initialload, IEnumerable<string> allFiles) {
        if (undoRecords.Value is not List<FragmentRecord> data) { return OperationResult.Success; }

        // Bei initialload die MainLoadDone-Sperre umgehen - das Objekt
        // befindet sich gerade im ersten Ladevorgang (EditableError prüft
        // mit isloading=true). Schreibschutz- und Prozess-Prüfungen bleiben aktiv.
        if (CheckInjectAllowed(initialload) is { Length: > 0 } f) { return OperationResult.Failed(f); }

        var dataSorted = data.OrderBy(obj => obj.EntryDateTimeUtc);

        try {
            Interlocked.Increment(ref _doingChanges);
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
                    if (appliedEntry is not null) {
                        lock (UndoLock) {
                            AddUndoEntry(pendingRecords);
                        }

                        pendingRecords.Clear();
                        currentEntrySkipped = false;
                    }

                    // Eintrag ohne Bytes gibt es nicht anzuwenden — überspringen.
                    if (thisWork.Entry is not { } entryBytes) { continue; }

                    appliedEntry = entryBytes;

                    // Dedup erst anwendungsseitig verbuchen: Schlägt die Anwendung
                    // fehl, bleibt der Eintrag wiederholbar — ein beim Lesen
                    // vorab gebuchter Hash würde ihn dauerhaft verschwinden lassen.
                    var entryHash = EntryHash(entryBytes);

                    if (!MarkProcessed(entryHash)) {
                        currentEntrySkipped = true;
                        continue;
                    }

                    _filesNotIncluded.Add(thisWork.Container);

                    using var ms = new MemoryStream(entryBytes);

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
                        while (FragmentRecord.TryParse(thisWork.Entry, scanPos, out var failRecord, out scanPos) && failRecord is not null && detail.Length < 160) {
                            detail += " [Typ " + failRecord.LeafType + ", T" + failRecord.Depth + ", '" + failRecord.ReadableContent().Left(20) + "']";
                        }

                        _ = _processedHashes.TryRemove(entryHash, out _);
                        SetReadOnly();
                        return OperationResult.Failed("Journal-Eintrag konnte nicht angewendet werden" + (detail is { Length: > 0 } ? ": " + detail : string.Empty));
                    }

                    pendingRecords.Add(thisWork);
                }

                // Undo-Sätze des letzten Eintrags übernehmen (LogUndo bleibt beim
                // Einspielen still).
                if (appliedEntry is not null) {
                    lock (UndoLock) {
                        AddUndoEntry(pendingRecords);
                    }
                }

                _isInCache = readStartedUtc;
            } finally {
                ResumeDataReload();
                Interlocked.Decrement(ref _doingChanges);

                if (!IsDisposed) {
                    OnRefreshDataSystems();
                    // Lese-Start statt Zeitpunkt nach dem Lesen: Der Toleranz-Guard
                    // in DoWorkAfterLastChanges muss das gesamte Nachladen messen,
                    // sonst würden Fremd-Einträge, die während der Lese-Phase
                    // geschrieben wurden, nach der Komplettierung dauerhaft
                    // übersprungen.
                    DoWorkAfterLastChanges(fragmentFiles, readStartedUtc, allFiles);
                    TryToSetMeTemporaryMaster();
                    OnInvalidateView();
                    // Loaded zuletzt: Die Nacharbeiten (Repair) des
                    // besitzenden Objekts laufen in dessen Loaded-Behandlung.
                    OnLoaded(false);
                }
            }
        } catch (Exception ex) {
            // Kein Wiederholen per Rekursion: Ein bleibender Fehler würde den Stack
            // aufbrauchen (Stack-Overflow-Meldung und Stillstand). Der nächste
            // BeSureToBeUpToDate-Aufruf versucht das Einspielen erneut.
            Develop.DebugPrint(ErrorType.Warning, "InjectData fehlgeschlagen: " + Filename, ex);
            return OperationResult.Failed("Fehler beim Einspielen der Fragmente: " + ex.Message);
        }

        return OperationResult.Success;
    }

    /// <summary>
    /// Initialisiert den Stream für die Journal-Datei und schreibt die Kopf-Sätze.
    /// </summary>
    private void StartWriter() {
        if (string.IsNullOrEmpty(Filename)) {
            SetReadOnly();
            return;
        }

        if (ReadOnly) { return; }

        lock (_writerLock) {
            // Begrenzte Wiederholungen statt Rekursion: Kollisionen werden mit neuem
            // Sekunden-Stempel erneut versucht; ein bleibender Fehler setzt das Objekt schreibgeschützt,
            // statt den Stack aufzubrauchen.
            for (var versuch = 1; versuch <= 5; versuch++) {
                if (!string.IsNullOrEmpty(EditableError(false))) { return; }
                CheckPath();

                // Der Ordner benennt bereits die Tabelle; die Datei beginnt mit "_"
                // und führt Benutzer und Maschine: Jeder Benutzer führt sein eigenes
                // Journal, und mehrere Prozesse auf derselben Maschine kollidieren nicht
                // mehr. CreateNew entscheidet atomar, wem die Datei gehört; der Verlierer
                // probiert die nächste Sekunde.
                var basis = HeadFolder().NormalizePath() + MyJournalPrefix();

                // Der Name endet immer auf den 19-stelligen Zeitstempel, den die
                // Aufräumarbeit ausliest. Belegte Namen (z. B. das eigene, eben
                // behaltene Journal aus derselben Sekunde) werden gemieden: Der
                // Sekunden-Stempel wird erhöht, bis der Name frei ist. CreateNew
                // bleibt der atomare Schiedsrichter gegen Fremd-Zugriffe.
                var stempel = DateTime.UtcNow;
                _myJournalFile = basis + stempel.ToString4() + "." + SuffixOfFragments;

                while (IO.FileExists(_myJournalFile)) {
                    stempel = stempel.AddSeconds(1);
                    _myJournalFile = basis + stempel.ToString4() + "." + SuffixOfFragments;
                }

                if (Develop.AllReadOnly) { return; }

                FileStream? fileStream = null;
                try {
                    fileStream = new FileStream(_myJournalFile, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
                    _writer = fileStream;
                    fileStream = null;

                    WriteJournalStartRecords(_writer);

                    _canDeleteWriter = true;
                    _writer.Flush();
                    return;
                } catch (Exception ex) {
                    fileStream?.Dispose();
                    _writer?.Dispose();
                    _writer = null;

                    // Existiert die Zieldatei bereits, hat CreateNew die Namens-Kollision
                    // (gleicher Sekunden-Stempel) erkannt — erwartet und wird vom nächsten
                    // Versuch gelöst. Nur echte Fehler melden.
                    if (!IO.FileExists(_myJournalFile)) {
                        Develop.DebugPrint(ErrorType.Warning, "Journaldatei nicht offen (Versuch " + versuch.ToString1() + "): " + _myJournalFile.FileNameWithSuffix(), ex);
                    }

                    Pause(1, false);
                }
            }
        }

        SetReadOnly();
    }

    /// <summary>
    /// Schreibt die Kopf-Sätze einer neuen Fragment-Datei. Basis: Version,
    /// Inhaltstyp, Erzeuger, Speicherer und Rechner.
    /// </summary>
    private void WriteJournalStartRecords(Stream writer) {
        var nowUtc = DateTime.UtcNow;

        _ = FragmentRecord.Append(writer, 0, FragmentTagType.SerializerVersion, FragmentRecord.SerializerVersionCurrent);
        _ = FragmentRecord.Append(writer, 0, FragmentTagType.Type, Owner.TypeName);
        _ = FragmentRecord.Append(writer, 0, FragmentTagType.FileCreateUser, UserName);
        _ = FragmentRecord.Append(writer, 0, FragmentTagType.FileCreateTimeUtc, nowUtc);
        _ = FragmentRecord.Append(writer, 0, FragmentTagType.FileSaveUser, UserName);
        _ = FragmentRecord.Append(writer, 0, FragmentTagType.Machine, Environment.MachineName);
        _ = FragmentRecord.Append(writer, 0, FragmentTagType.FileSaveTimeUtc, nowUtc);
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
            var delete = !fileDate.HasValue || fileDate.Value < threshold;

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
        if (own < 0 || successor < 0) { return false; }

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
    /// Der Kopf-Snapshot trägt die komplette Änderungs-Historie; der Chunk-Bereich
    /// wird auf die Items ohne Chunk-Wert reduziert.
    /// </summary>
    private List<byte> GenerateSnapshotContent() {
        var itemIds = ChunkItemsIndex().ChunkIds;

        List<FragmentRecord> undos;
        lock (UndoLock) {
            undos = _undos.TrimUndos();
        }

        var source = GenerateContentToSave(undos).ToArray();

        return BuildHeadContent(source, itemIds);
    }

    /// <summary>
    /// Erzeugt den Inhalt eines neuen Kopf-Snapshots und prüft Konsistenz und
    /// Mindestgröße. Bei Erfolg liegt der Inhalt in Value.
    /// </summary>
    private OperationResult PrepareNewSnapshot() {
        if (ReadOnly) { return OperationResult.Failed("Die Datei ist schreibgeschützt."); }

        var f = EditableError(false);
        if (f is { Length: > 0 }) { return OperationResult.Failed(f); }

        var x = LastChangeUtc;

        var content = GenerateSnapshotContent();

        if (x != LastChangeUtc) { return OperationResult.Failed("Daten wurden während der Speicherung geändert."); }

        if (content.Count == 0) { return OperationResult.Failed("Snapshot konnte nicht erzeugt werden."); }

        // Die Mindestgrößen-Prüfung schützt vor korrupten Snapshots. Beim initialen
        // Snapshot ist der Inhalt legitim klein und darf
        // nicht zum Schreibschutz führen — sonst wäre das neue Objekt sofort blockiert.
        // Datenbestand (_Head-Ordner, Chunk-Ordner)
        // widerspricht dem: Der Kopf-Stand ist dann verloren, und ein leerer
        // Erstanlage-Snapshot würde ihn als neue Wahrheit überschreiben.
        if (content.Count < MinimumContentSize) {
            var folder = HeadFolder();
            var hatBestand = false;

            if (InitialSavePending && IO.DirectoryExists(folder)) {
                // Eine einzige Ordner-Enumeration prüft Snapshots und Journale gemeinsam.
                var folderFiles = IO.GetFiles(folder);
                hatBestand = GetSnapshotFilesNewestFirst(folderFiles).Count > 0 ||
                    Array.Exists(folderFiles, f => string.Equals(f.FileSuffix(), SuffixOfFragments, StringComparison.OrdinalIgnoreCase)) ||
                    GetAvailableChunkIds().Count > 0;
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
    /// Schreibt den erzeugten Snapshot-Inhalt als neue Datei mit UTC-Zeitstempel
    /// im Namen; die bisherigen Dateien bleiben unangetastet. Schreibfehler sind
    /// unkritisch: Loader überspringen Snapshots ohne gültigen EOF-Marker.
    /// Liefert bei Problemen die Fehlermeldung, sonst leer.
    /// </summary>
    private string WriteSnapshotFile(List<byte> content) {
        if (IO.CreateDirectory(HeadFolder()).IsFailed) { return "Verzeichnis konnte nicht erstellt werden."; }

        // UTC-Zeitstempel, Benutzer, Maschinen/Instanz-Hash.
        var path = HeadFolder() + $"{DateTime.UtcNow:yyyy-MM-dd-HH-mm-ss-fff}_{UserName}-{MyId}.{SuffixOfSnapshots}";

        // Snapshots werden gezippt gespeichert.
        var zipped = content.ToArray().ZipIt();
        if (zipped is null || zipped.Length == 0) {
            SetReadOnly();
            return "Komprimierung fehlgeschlagen";
        }

        var wr = IO.WriteAllBytes(path, zipped);
        if (wr.IsFailed) {
            SetReadOnly();
            return wr.FailedReason;
        }

        _mySnapshotFile = path;
        LastSaveMainFileUtcDate = DateTime.UtcNow;

        Develop.Message(ErrorType.Info, this, ImageCode.Tabelle, "Neuer Komplettstand: " + path.FileNameWithSuffix());

        return string.Empty;
    }

    /// <summary>
    /// Öffnet die Fragment-Datei im Append-Modus und hängt sofort einen 254-Satz
    /// (ContinueEOF) an, damit kein zweiter Prozess Schreibzugriff auf dieselbe Datei erhält.
    /// Liefert bei Problemen die Fehlermeldung, sonst leer.
    /// </summary>
    private static string ContinueFragmentFile(string fragmentFilename, out Stream? writer) {
        writer = null;
        if (Develop.AllReadOnly) { return string.Empty; }

        FileStream? fileStream = null;
        try {
            fileStream = new FileStream(fragmentFilename, FileMode.Append, FileAccess.Write, FileShare.Read);
            writer = fileStream;
            fileStream = null;

            _ = FragmentRecord.Append(writer, 0, FragmentTagType.ContinueEof, string.Empty);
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
    /// Index der Chunk-Items: Schlüssel → Chunk-ID (lowercase, nur Items mit
    /// Chunk-Wert) und die Menge aller bekannten Schlüssel.
    /// </summary>
    private (Dictionary<string, string> ChunkIds, HashSet<string> KnownKeys) ChunkItemsIndex() {
        var ids = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        HashSet<string> keys = [];

        foreach (var item in ChunkItemSource) {
            if (item.KeyName is not { Length: > 0 } key) { continue; }

            _ = keys.Add(key);

            if (item is IHasChunkValue hasChunkValue && hasChunkValue.ChunkId() is { Length: > 0 } id) { ids[key] = id; }
        }

        return (ids, keys);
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
    /// Wenn gesetzt, schreibt der Speicher ausschließlich diese Chunk-Ids und
    /// fasst keine übrigen Ordner an — die Legacy-Konvertierung schreibt so
    /// genau einen Ordner je Schritt. Null = alle bekannten Chunks inklusive
    /// Ordner-Aufzählung des Arbeitsverzeichnisses; eine leere Menge schreibt
    /// keinen Ordner und überspringt auch die Aufzählung.
    /// </summary>
    public HashSet<string>? ScopedSaveChunkIds { get; set; }

    /// <summary>
    /// True, wenn der Empfänger-Typ den Eintritt in den Chunk-Bereich markiert.
    /// </summary>
    private bool IsChunkArea(byte leafType) => ChunkPath is { Count: > 0 } && ChunkPath[0] == leafType;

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
            result.AddRange(source[records[i].Start..records[i].End]);
            i++;
        }

        // Nutzdaten regelbasiert übernehmen
        while (i < records.Count) {
            var (start, end, record) = records[i];

            if (record.TagType == FragmentTagType.Eof) {
                result.AddRange(source[start..end]);
                break;
            }

            if (record.Depth > 0) { i++; continue; } // Satz außerhalb der Wurzel-Ebene — überspringen

            // Chunk-Bereich: auf die Items ohne Chunk-Wert reduzieren.
            if (IsChunkArea(record.LeafType) && i + 1 < records.Count && records[i + 1].Record.TagType == FragmentTagType.ItemList) {
                result.AddRange(source[start..records[i + 1].End]); // Bereichs-Eintritt + Listen-Kopf

                var j = i + 2;
                while (j < records.Count && records[j].Record.Depth > record.Depth + 1) {
                    var next = BlockEnd(records, j);

                    if (!itemIds.ContainsKey(records[j].Record.KeyNameContent ?? string.Empty)) {
                        result.AddRange(source[records[j].Start..(next < records.Count ? records[next].Start : source.Length)]);
                    }

                    j = next;
                }

                i = j;
                continue;
            }

            // Fester Bereich: komplett in den Kopf.
            var areaEnd = EntryEnd(records, i);
            result.AddRange(source[start..(areaEnd < records.Count ? records[areaEnd].Start : source.Length)]);
            i = areaEnd;
        }

        return result;
    }

    /// <summary>
    /// Erzeugt den kompletten Inhalt des Chunks mit der angegebenen ID (Stempel +
    /// der Chunk-Bereich mit den Items des Chunk-Werts + Abschluss-Marker); die
    /// Änderungs-Historie bleibt komplett im Kopf-Fragment. Der Chunk-Bereich
    /// erhält einen Scoped Listen-Kopf (ItemListChunk), dessen Einlesen nur den
    /// Bestand dieses Chunks angleicht — leere verteilte Chunks räumen so ihren
    /// Altbestand selbst ab.
    /// </summary>
    /// <summary>
    /// Schneidet den Inhalt eines Chunks aus dem vorab zerlegten Quell-Baum:
    /// Datei-Stempel am Kopf, danach nur die Items dieses Chunks mit Scoped
    /// Listen-Kopf; der Rest der Wurzel-Ebene wird übersprungen.
    /// </summary>
    private List<byte> BuildChunkContent(string chunkId, byte[] source, List<(int Start, int End, FragmentRecord Record)> records, Dictionary<string, string> itemIds) {
        var result = new List<byte>();
        var i = 0;

        // Datei-Stempel am Kopf unverändert übernehmen
        while (i < records.Count && records[i].Record.IsFileTag) {
            result.AddRange(source[records[i].Start..records[i].End]);
            i++;
        }

        // Nutzdaten regelbasiert übernehmen
        while (i < records.Count) {
            var (start, end, record) = records[i];

            if (record.TagType == FragmentTagType.Eof) {
                result.AddRange(source[start..end]);
                break;
            }

            if (record.Depth > 0) { i++; continue; } // Satz außerhalb der Wurzel-Ebene — überspringen

            // Chunk-Bereich: nur die Items dieses Chunks, mit Scoped Listen-Kopf.
            if (IsChunkArea(record.LeafType) && i + 1 < records.Count && records[i + 1].Record.TagType == FragmentTagType.ItemList) {
                var j = i + 2;
                var keepItems = new List<int>();
                var distributed = false;

                while (j < records.Count && records[j].Record.Depth > record.Depth + 1) {
                    var next = BlockEnd(records, j);

                    distributed = true;

                    if (itemIds.TryGetValue(records[j].Record.KeyNameContent ?? string.Empty, out var itemId) &&
                        string.Equals(itemId, chunkId, StringComparison.OrdinalIgnoreCase)) { keepItems.Add(j); }

                    j = next;
                }

                if (keepItems.Count > 0 || distributed) {
                    result.AddRange(source[start..records[i + 1].Start]); // Bereichs-Eintritt

                    if (distributed) {
                        result.AddRange(ScopedListHead(records[i + 1].Record.Depth, chunkId));
                    } else {
                        result.AddRange(source[records[i + 1].Start..records[i + 1].End]); // Listen-Kopf
                    }

                    foreach (var itemIndex in keepItems) {
                        var next = BlockEnd(records, itemIndex);
                        result.AddRange(source[records[itemIndex].Start..(next < records.Count ? records[next].Start : source.Length)]);
                    }
                }

                i = j;
                continue;
            }

            // Fester Bereich: gehört nicht in diesen Chunk — überspringen.
            var areaEnd = EntryEnd(records, i);
            i = areaEnd;
        }

        return result;
    }

    /// <summary>
    /// Zerlegt den Quell-Inhalt in Sätze samt Byte-Bereich (Start, Ende).
    /// </summary>
    private static List<(int Start, int End, FragmentRecord Record)> ParseRecords(byte[] source) {
        var records = new List<(int Start, int End, FragmentRecord Record)>();
        using var ms = new MemoryStream(source);

        var recordStart = 0L;

        while (FragmentRecord.TryReadNext(ms) is { } record) {
            records.Add(((int)recordStart, (int)ms.Position, record));
            recordStart = ms.Position;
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
    private static List<byte> ScopedListHead(int depth, string chunkId) {
        using var head = new MemoryStream();
        _ = FragmentRecord.Append(head, depth, FragmentTagType.ItemListChunk, chunkId);
        return [.. head.ToArray()];
    }

    /// <summary>
    /// Inhalt ab dem ersten Nutzdaten-Satz (Datei-Stempel am Kopf ausgenommen);
    /// Vergleichsbasis des Unverändert-Checks, da die Stempel je Speicherung wechseln.
    /// </summary>
    private static byte[] ChunkCompareBasis(byte[] content) {
        using var ms = new MemoryStream(content);

        var start = 0L;
        while (FragmentRecord.TryReadNext(ms) is { IsFileTag: true }) { start = ms.Position; }

        return content[(int)start..];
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
    private string SaveChunks() {
        if (IsDisposed) { return "Objekt ist bereits freigegeben"; }
        if (Develop.AllReadOnly) { return string.Empty; }
        if (ReadOnly) { return "Die Datei ist schreibgeschützt."; }

        // Ohne Chunk-Pfad gibt es keine Chunk-Verteilung: ALLES wird im
        // Kopf-Fragment geführt (Snapshot und Journal).
        if (ChunkPath is not { Count: > 0 }) { return string.Empty; }

        // Ohne Chunk-Ordner und ohne Items mit Chunk-Wert gibt es nichts zu tun —
        // das Verhalten ist vollständig das des Fragment-Journals.
        if (!IO.DirectoryExists(BaseChunkFolder()) && KnownChunkIds().Count == 0) { return string.Empty; }

        var x = LastChangeUtc;
        var timestamp = GenerateChunkTimestamp();

        // Daten-Chunks ermitteln: alle Chunks mit aktuellem Item-Bestand plus
        // bereits geladene Ordner-Chunks — Letztere bekommen ohne Bestand
        // nur ihren Scoped-Listenkopf ohne Items geschrieben, damit das Einlesen
        // deren Altbestand räumt und keine verwaisten Ordner bleiben.
        // Nie geladene Ordner-Chunks bleiben unangetastet: Ihr aktueller Stand
        // liegt auf Disk; ein Bau aus dem unvollständigen Fragment-Baum würde
        // sie leer schreiben (Datenverlust) und den Speichervorgang über
        // hunderte Nachlade-Läufe blockieren. Klassische Bestände werden so
        // Chunk für Chunk beim jeweiligen Speichern ins neue Format überführt.
        // Mit ScopedSaveChunkIds werden ausschließlich die gesetzten Chunks
        // geschrieben — die Legacy-Konvertierung schreibt so genau einen
        // Ordner je Schritt, ohne Phantom-Dateien in übrige Ordner zu streuen.
        // Null = unscoped; eine leere Menge schreibt bewusst keinen Ordner
        // und umgeht auch die Ordner-Aufzählung des Arbeitsverzeichnisses.
        List<string> dataChunkIds = ScopedSaveChunkIds is not null ? [.. ScopedSaveChunkIds] : KnownChunkIds();

        if (ScopedSaveChunkIds is null) {
            foreach (var thisChunkId in GetAvailableChunkIds()) {
                if (!dataChunkIds.Contains(thisChunkId) && _processedFile.ContainsKey(thisChunkId)) { dataChunkIds.Add(thisChunkId); }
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
            if (_processedFile.ContainsKey(thisChunkId)) { continue; }

            var chunkFiles = GetChunkFilesOrderedByTime(GetChunkFolder(thisChunkId), SuffixOfChunks);
            var loadResult = LoadChunkWithChunkId(thisChunkId, chunkFiles);

            if (loadResult.IsFailed) {
                loadFailedChunkIds.Add(thisChunkId);
                Develop.Message(ErrorType.Warning, this, ImageCode.Diskette, $"Chunk '{thisChunkId}' von '{Filename}' konnte nicht geladen werden — Speicherung übersprungen: {loadResult.FailedReason}");
            }
        }

        // Item-Index und vollständiger Fragment-Baum des Speicherstands — erst
        // NACH dem Vorab-Laden: der Index ist sonst leer, und BuildChunkContent
        // würde alle Items fallen lassen (leere Chunk-Dateien schreiben).
        var itemIds = ChunkItemsIndex().ChunkIds;

        // Vollständiger Fragment-Baum des Speicherstands ohne Änderungs-Historie;
        // Quelle aller Chunk-Inhalte — die Historie bleibt komplett im Kopf-Fragment.
        var source = GenerateContentToSave([]).ToArray();

        if (x != LastChangeUtc) { return "Daten wurden während der Speicherung geändert."; }

        // Der Quell-Baum wird genau einmal zerlegt und von allen Chunks nur lesend
        // genutzt — ein Parse je Chunk skaliert mit der Zahl der Chunk-Ordner und
        // hat Speichervorgänge großer Tabellen in Minutenfestplatten verwandelt.
        var sourceRecords = ParseRecords(source);

        // path → vollständiger Inhalt, fertig zum Schreiben
        var chunkData = new ConcurrentDictionary<string, List<byte>>(StringComparer.OrdinalIgnoreCase);
        // chunkId (lowercase) → Hash des Voll-Inhalts, aktualisiert nach erfolgreichem Speichern
        var newHashes = new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        // chunkIds mit echten Änderungen (für EditLock Re-Check vor dem Schreiben)
        var changedChunkIds = new ConcurrentDictionary<string, byte>(StringComparer.OrdinalIgnoreCase);
        // Anzahl der Chunks, die durch die Edit-Sperre oder einen Ladefehler
        // blockiert wurden. In diesem Fall bleibt SaveRequired true, damit der
        // nächste Speicherversuch die ungespeicherten Änderungen erneut versucht.
        var chunksSkipped = 0;

        // Aufbau und Hash je Chunk parallel: CPU-lastig (Baum-Schnitte, SHA256);
        // Quelle (source) und Item-Index sind eingefroren und nur lesend genutzt.
        Parallel.ForEach(dataChunkIds, thisChunkId => {
            var idLower = thisChunkId.ToLowerInvariant();

            if (loadFailedChunkIds.Contains(idLower)) {
                Interlocked.Increment(ref chunksSkipped);
                return;
            }

            // Per-Chunk-Editierbarkeit: ist der Chunk durch einen anderen
            // Benutzer gesperrt, wird er übersprungen — die anderen Chunks
            // werden weiter gespeichert.
            var chunkFiles = GetChunkFilesOrderedByTime(GetChunkFolder(idLower), SuffixOfChunks);
            if (CheckEditLock(idLower, chunkFiles) is { Length: > 0 }) {
                Interlocked.Increment(ref chunksSkipped);
                return;
            }

            // Vollständigen Inhalt aufbauen (inkl. Stempel und Abschluss-Marker)
            var fullContent = BuildChunkContent(idLower, source, sourceRecords, itemIds);
            if (fullContent.Count == 0) { return; }

            var fullHash = Generic.GetSHA256HashString(ChunkCompareBasis([.. fullContent]));
            newHashes[idLower] = fullHash;

            // Unchanged-Check: bei identischem Inhalt keine neue Datei schreiben
            if (_lastContentHash.TryGetValue(idLower, out var storedHash) && storedHash == fullHash) { return; }

            chunkData[$"{GetChunkFolder(idLower)}{timestamp}.{SuffixOfChunks}"] = fullContent;
            changedChunkIds[idLower] = default;
        });

        // Re-Check: Es wird vorab kein Claim geschrieben, daher kann ein anderer
        // Benutzer zwischenzeitlich einen der zu schreibenden Chunks gesperrt haben.
        // Der betroffene Chunk wird wie im Vorab-Check übersprungen und nicht
        // geschrieben — sein Write-once-Bestand bleibt fremd aktuell, die eigenen
        // Änderungen bleiben im Kopf-Journal und der nächste Versuch holt nach.
        // Ein Schreibschutz wäre hier falsch: Die Sperre ist zeitlich begrenzt.
        foreach (var chunkId in changedChunkIds.Keys) {
            // Bewusst frisches Listing: Seit dem Vorab-Check kann fremd gesperrt worden sein.
            if (CheckEditLock(chunkId, GetChunkFilesOrderedByTime(GetChunkFolder(chunkId), SuffixOfChunks)) is { Length: > 0 }) {
                chunksSkipped++;
                _ = chunkData.TryRemove($"{GetChunkFolder(chunkId)}{timestamp}.{SuffixOfChunks}", out _);
                _ = newHashes.TryRemove(chunkId, out _);
            }
        }

        // Direkt auf Festplatte schreiben.
        // Chunks sind write-once — jede Datei ist neu und wird nie überschrieben.
        Develop.Message(ErrorType.Info, this, ImageCode.Diskette, $"Speichere {chunkData.Count} Chunks von '{Filename}'");

        // Schreiben je Chunk parallel: eigenständige Ordner, write-once —
        // keine gemeinsamen Ressourcen außer den Concurrent-Verwaltungen.
        var writeError = (string?)null;
        Parallel.ForEach(chunkData, kvp => {
            var path = kvp.Key;

            // Chunk-Dateien werden gezippt gespeichert
            var zipped = kvp.Value.ToArray().ZipIt();
            if (zipped is null || zipped.Length == 0) {
                SetReadOnly();
                _ = Interlocked.CompareExchange(ref writeError, $"Komprimierung fehlgeschlagen für '{path}'", null);
                return;
            }

            // WriteAllBytes legt den Ziel-Ordner selbst an; ein fehlgeschlagenes
            // Anlegen friert über den Write-Fehler ohnehin.
            var writeResult = IO.WriteAllBytes(path, zipped);
            if (writeResult.IsFailed) {
                SetReadOnly();
                _ = Interlocked.CompareExchange(ref writeError, writeResult.FailedReason, null);
                return;
            }

            // Nach dem Speichern: nur den Dateinamen tracken, Daten verwerfen
            var folder = path.FilePath();
            var chunkId = folder.TrimEnd('\\').FileNameWithSuffix().ToLowerInvariant();
            _processedFile[chunkId] = path;
            _lastUsed[chunkId] = DateTime.UtcNow;
            CleanupOldChunkFiles(GetChunkFilesOrderedByTime(folder, SuffixOfChunks));
        });

        if (writeError is { Length: > 0 }) { return writeError; }

        // Hashes nach erfolgreichem Speichern aktualisieren
        foreach (var kvp2 in newHashes) {
            _lastContentHash[kvp2.Key] = kvp2.Value;
        }

        // SaveRequired nur aktiv halten, wenn Chunks ausständig blieben.
        if (chunksSkipped != 0) { SaveRequired = true; }

        return string.Empty;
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
    /// Räumt die übergebene, nach Datum absteigend sortierte Chunk-Datei-Liste auf:
    /// Dateien ohne gültiges Datumsformat werden gelöscht; überzählige Dateien
    /// (jenseits der neuesten ChunkFileCount) fallen unter das Alters-Limit
    /// (DeleteOldChunkFilesAfterHours). Unvollständige Dateien (kein EOF-Marker) sind
    /// abgebrochene Schreibvorgänge und werden nie gelesen — sie fallen nach der
    /// EOF-Grace-Zeit unabhängig vom Anzahl-Limit, sonst blockieren sie dauerhaft
    /// einen Ordner-Slot (sichtbar als Verify-Fehler ohne Laufzeit-Wirkung).
    /// Legacy-Sitzungs-Journale (.tblc) sind ausgenommen: Deren Union ergibt den
    /// Bestand, ein EOF-Marker ist dort nicht vorgesehen.
    /// </summary>
    private void CleanupOldChunkFiles(List<string> files) {
        if (files.Count == 0) { return; }

        // Unausgelesene Fragmente: nichts löschen — der nächste erfolgreich
        // abgeschlossene Lese-Durchlauf erlaubt das Aufräumen wieder.
        if (!DeleteAllowed) { return; }

        var threshold = DateTime.UtcNow.AddHours(-DeleteOldChunkFilesAfterHours);
        var eofThreshold = DateTime.UtcNow.AddMinutes(-EofGraceMinutes);

        for (var i = files.Count - 1; i >= 0; i--) {
            var file = files[i];
            var fileDate = ExtractDateFromFileName(file);

            // Die neuesten ChunkFileCount Dateien bleiben stehen, solange sie nicht
            // als unvollständig verurteilt sind: ohne Datumsformat unverwertbar,
            // innerhalb der EOF-Grace-Zeit möglicherweise noch in Arbeit,
            // danach nur bei vorhandenem EOF-Marker.
            if (i < ChunkFileCount && (!fileDate.HasValue || fileDate.Value >= eofThreshold || DateiVollständig(file))) { break; }

            bool löschen;

            if (!fileDate.HasValue) {
                löschen = true;
            } else if (fileDate.Value < eofThreshold && !DateiVollständig(file)) {
                löschen = true;
            } else {
                löschen = fileDate.Value < threshold;
            }

            if (!löschen) { continue; }

            // Best-effort ohne Lösch-Bestätigung: Der nächste Aufräum-Zyklus wiederholt
            // ohnehin; das Confirm-Polling kostet auf Netzlaufwerken bis zu 20 Abfragen je Datei.
            try { IO.DeleteFile(file, 5f, false); } catch { }
        }
    }

    /// <summary>
    /// True, wenn der Inhalt der Chunk-Datei lesbar und mit EOF-Marker abgeschlossen ist;
    /// Legacy-Sitzungs-Journale (.tblc) gelten ohne EOF-Prüfung als vollständig.
    /// </summary>
    private static bool DateiVollständig(string file) {
        if (file.FileSuffix().Equals("tblc", StringComparison.OrdinalIgnoreCase)) { return true; }

        if (IO.ReadAllBytes(file, 5).Value is not byte[] raw || raw.Length == 0) { return false; }

        var content = raw.IsZipped() ? raw.UnzipIt() : raw;

        return content is { Length: > 0 } && FragmentRecord.HasValidEofMarker(content);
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
    private static List<string> GetChunkFilesOrderedByTime(string folder, string suffix) =>
        IO.GetFiles(folder)
            .Where(f => string.Equals(f.FileSuffix(), suffix, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(f => ExtractDateFromFileName(f) ?? DateTime.MinValue)
            .ToList();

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
    private string CheckEditLock(string chunkId, List<string> chunkFiles) {
        // Ein fehlender oder leerer Ordner liefert keine Sperre.
        if (chunkFiles.FirstOrDefault() is not { } newestFile) { return string.Empty; }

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
    private List<string> GetAvailableChunkIds() {
        if (string.IsNullOrEmpty(Filename)) { return []; }

        // Ordnernamen (= Chunk-IDs) direkt als Chunk-Werte verwenden; ein
        // fehlender Ordner liefert eine leere Liste.
        var allChunkIds = new List<string>();

        foreach (var subDir in IO.GetDirectories(BaseChunkFolder())) {
            var chunkId = subDir.TrimEnd('\\').FileNameWithSuffix().ToLowerInvariant();

            if (chunkId.Equals(HeadFolderName, StringComparison.OrdinalIgnoreCase)) { continue; }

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
    /// <returns>Ob ein Load stattgefunden hat. False heißt, es ist so alles in Ordnung gewesen. Fehler können mit IsFailed abgefragt werden.</returns>
    private OperationResult LoadChunkWithChunkId(string chunkId, List<string> chunkFiles) {
        if (string.IsNullOrEmpty(chunkId)) { return OperationResult.Failed("Keine ID angekommen"); }
        chunkId = chunkId.ToLowerInvariant();

        // Die Neueste-Datei-Ermittlung kommt vom Aufrufer — entscheidend für den
        // Multi-User-Abgleich: Ein anderer Benutzer konnte zwischenzeitlich eine
        // neuere Datei ablegen; der Ordner wird so je Aufruf nur einmal gelesen.
        string? newestFile = chunkFiles.Count > 0 ? chunkFiles[0] : null;

        // Bereits aktuell? (gleiche Datei wie zuletzt verarbeitet)
        if (newestFile is not null &&
            _processedFile.TryGetValue(chunkId, out var lastFile) &&
            string.Equals(lastFile, newestFile, StringComparison.OrdinalIgnoreCase)) {
            _lastUsed[chunkId] = DateTime.UtcNow;
            return OperationResult.SuccessFalse;
        }

        if (newestFile is null) {
            // Ohne Ordner oder ohne Dateien gibt es nichts zu laden — und es wird auch
            // kein Ordner angelegt: Das Speichern erzeugt Ordner nur für Chunks mit
            // Inhalt; so bleiben Phantom-Ordner für unbekannte Chunk-IDs aus.
            // Tracking-Eintrag entfernen, damit veraltete Daten nicht als "aktuell" gelten.
            // _lastUsed aktualisieren, damit nicht-existierende Chunks in Refresh
            // nicht permanent übersprungen werden, sondern nach SkipIfUnusedMinutes neu geprüft werden.
            _processedFile.TryRemove(chunkId, out _);
            _lastUsed[chunkId] = DateTime.UtcNow;
            return OperationResult.SuccessFalse;
        }

        // Raw bytes direkt von der Festplatte lesen
        return LoadChunkFile(chunkId, newestFile, chunkFiles);
    }

    /// <summary>
    /// Liest die neueste Chunk-Datei (.chk), parst ihren Inhalt
    /// in den Owner und aktualisiert das Tracking (verarbeitete Datei, Hashes,
    /// alte Dateien).
    /// </summary>
    private OperationResult LoadChunkFile(string chunkId, string newestFile, List<string> chunkFiles) {
        Develop.Message(ErrorType.Info, this, ImageCode.Tabelle, $"Lade Chunk '{chunkId}' von '{Filename}'");

        if (IO.ReadAllBytes(newestFile, 5).Value is not byte[] rawBytes || rawBytes.Length == 0) {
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

        // Stand der ladenden Datei als Altstand-Referenz bereitstellen: Der
        // Eigentümer schützt beim Einspielen Bestände, die jünger sind als dieser Stand.
        DateOfCurrentChunkLoadUtc = ExtractDateFromFileName(newestFile) ?? DateTime.MinValue;

        // Während des Einspielens fremder Inhalte keine Undo-Einträge verbuchen
        PauseDataReload();

       try {
            if (chunkContent[0] == FragmentRecord.StandardStorageType) {
                // Neues Fragment-Format: Datei-Stempel überspringen; der Inhalt wird über
                // den Standard-Deserialize des Owners eingelesen — dessen Klassen-Switch
                // entscheidet, welche Bereiche (Zeilen, …) ihn übernehmen.
                using var ms = new MemoryStream(chunkContent);

                var start = 0L;
                while (FragmentRecord.TryReadNext(ms) is { IsFileTag: true }) { start = ms.Position; }

                ms.Position = start;

                if (!Owner.Deserialize(ms, 0)) { return OperationResult.Failed($"Chunk '{chunkId}' Parsen fehlgeschlagen"); }
            } else {
                return OperationResult.Failed($"Chunk '{chunkId}' trägt keinen gültigen Format-Stempel");
            }
        } finally {
            DateOfCurrentChunkLoadUtc = DateTime.MinValue;
            ResumeDataReload();
        }

        // Chunk nach dem Parsen verwerfen - nur Dateiname und Hash tracken
        _processedFile[chunkId] = newestFile;
        _lastUsed[chunkId] = DateTime.UtcNow;
        _lastContentHash[chunkId] = Generic.GetSHA256HashString(ChunkCompareBasis(chunkContent));

        CleanupOldChunkFiles(chunkFiles);

        return new OperationResult(true);
    }

    /// <summary>
    /// Aktualisiert alle bekannten Daten-Chunks (Einträge in _processedFile):
    /// Jeder Ordner wird einmal aufgelistet; ob die neueste Datei bereits
    /// verarbeitet ist, entscheidet LoadChunkWithChunkId (Chunks sind
    /// write-once, der Dateiname-Vergleich genügt). Neue Chunk-Ordner anderer
    /// Benutzer werden hier nicht entdeckt — das übernimmt GetAvailableChunkIds
    /// via EnsureDataLoaded. Chunks, deren LastUsed-Stempel älter als
    /// SkipIfUnusedMinutes ist, werden übersprungen, sofern firstTime false ist.
    /// </summary>
    private bool RefreshLoadedChunks(bool firstTime) {
        if (string.IsNullOrEmpty(Filename)) { return false; }

        var loaded = false;

        // Gezielter Zugriff pro bekanntem Chunk (alle im Speicher befindlichen
        // Chunk-IDs aus _processedFile); die Auflistung wandert als Parameter
        // nach unten, damit der Ordner je Zyklus nur einmal gelesen wird.
        foreach (var chunkId in _processedFile.Keys.ToList()) {
            // SkipIfUnusedMinutes-Fenster: Niemand schaut den Chunk mehr an — kein Refresh nötig.
            if (!firstTime && _lastUsed.TryGetValue(chunkId, out var lastUsed)
                && DateTime.UtcNow.Subtract(lastUsed).TotalMinutes >= SkipIfUnusedMinutes) { continue; }

            // Ein fehlender Ordner liefert eine leere Liste und damit nichts zu tun.
            var chunkFiles = GetChunkFilesOrderedByTime(GetChunkFolder(chunkId), SuffixOfChunks);
            if (chunkFiles.Count == 0) { continue; }

            var result = LoadChunkWithChunkId(chunkId, chunkFiles);
            if (result.IsFailed) {
                Develop.DebugPrint(ErrorType.Warning, $"Chunk '{chunkId}' Refresh fehlgeschlagen: {result.FailedReason}");
            }
            loaded = loaded || result.Value is true;
        }

        return loaded;
    }

    #endregion

    #region Laden

    /// <summary>
    /// Öffnet und lädt die Ablage: Die Kopf-Datei wird mit Layout-Kopf
    /// sichergestellt, Bestände mit fremdem Inhalt ohne gültigen Layout-Kopf
    /// werden abgelehnt, und der Kopf-Datenstand kommt aus dem neuesten Snapshot
    /// des Arbeitsverzeichnisses.
    /// </summary>
    /// <param name="info">Datei-Info, z. B. Dateiname oder Bereichsname.</param>
    /// <param name="setreadonly">Setzt die Datei auf Readonly</param>
    public void LoadFromFile(string info, bool setreadonly) {
        if (!PrepareLoad(info, out var fileNameToLoad)) { return; }

        Filename = fileNameToLoad;

        var kopfBytes = EnsureHeadFileExists();

        // Einheitliche Regel: Eine Kopf-Datei mit Inhalt, aber ohne gültigen
        // Layout-Kopf (Bestand vor dem Kopf-Datei-Muster), wird nicht geraten.
        if (!HasValidHead(kopfBytes)) {
            SetReadOnly();
            MainLoadDone = true;
            _ = FilesInLoad.TryRemove(fileNameToLoad.ToUpperInvariant(), out _);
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
            MainLoadDone = true;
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

        var changeAtLoadStart = LastChangeUtc;

        try {
            OnLoading();

            if (!LoadMainDataCore(out var allFiles)) { return; }

            var refreshOk = RefreshCore(true, allFiles);

            // Ohne geladenen Snapshot sind die Journale die einzige Quelle
            // (abgebrochene Erstanlage). Schlägt das Nachladen fehl, darf der
            // leere Speicherstand nicht zur neuen Wahrheit werden — sonst
            // schreibt der erste Speichervorgang einen leeren Komplettstand
            // und wirft Kopf-Daten und Zeilen des Bestandes weg.
            if (!refreshOk && InitialSavePending) {
                SetReadOnly();
                MainLoadDone = true;
                return;
            }

            MainLoadDone = true;

            CheckWritePermissionAfterLoad();

            if (setreadonly) { SetReadOnly(); }
            OnLoaded(true);

            // Ein geladener Stand ist nicht speicherbedürftig: Der Konstruktor-Impuls
            // gilt mit dem geladenen Snapshot als erledigt. Ohne Snapshot (Erstanlage)
            // bleibt der Impuls bestehen — der erste Speichervorgang schreibt den
            // Basis-Snapshot. Änderungen aus dem Lade-Durchlauf (z. B. Reparaturen in
            // Loaded-Handlern) behalten den Impuls — erkennbar an einer verschobenen
            // LastChangeUtc.
            if (LastChangeUtc == changeAtLoadStart && !InitialSavePending) { SaveRequired = false; }

            if (!IsDisposed && DropMessages) { Develop.Message(ErrorType.Info, this, ImageCode.Tabelle, $"Laden abgeschlossen: {fileNameToLoad.FileNameWithSuffix()}"); }
        } catch (Exception ex) {
            Develop.Message(ErrorType.Warning, this, ImageCode.Tabelle, $"Laden von '{Filename}' fehlgeschlagen: {ex.Message}");
            SetReadOnly();
            MainLoadDone = true;
        } finally {
            FilesInLoad.TryRemove(fileNameToLoad.ToUpperInvariant(), out _);
            ResumeTimer();
        }
    }

    /// <summary>
    /// Lädt den neuesten vollständigen Kopf-Snapshot. Ohne Snapshot (z. B.
    /// abgebrochene Erstanlage) wird als neue Daten gestartet; noch vorhandene
    /// Fragmente lädt Refresh nach.
    /// </summary>
    /// <param name="allFiles">Die Dateien des _Head-Ordners; der Aufrufer reicht sie
    /// an den Aktualisierungs-Lauf weiter, damit der Ordner nur einmal gelistet wird.</param>
    private bool LoadMainDataCore(out string[] allFiles) {
        if (IO.CreateDirectory(HeadFolder()).IsFailed) {
            SetReadOnly();
            allFiles = [];
            return false;
        }

        allFiles = IO.GetFiles(HeadFolder());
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

            // Unvollständige Snapshots (Schreibvorgang läuft noch) überspringen —
            // der nächstältere vollständige Snapshot ist eine gültige Basis.
            if (!FragmentRecord.HasValidEofMarker(content)) { continue; }

            // Binärer Snapshot (Fragment-Sätze): Blockweise über den Inhalts-Seam einlesen
            if (content is not { Length: > 0 } || content[0] != FragmentRecord.StandardStorageType) {
                SetReadOnly();
                return false;
            }

            using var ms = new MemoryStream(content);

            if (!ParseMainContent(ms)) {
                SetReadOnly();
                return false;
            }

            _mySnapshotFile = candidate;
            LastSaveMainFileUtcDate = ExtractDateFromFileName(candidate) ?? DateTime.UtcNow;

            // Merker, welche Kopf-Version der eigene Speicherstand abbildet.
            _loadedSnapshotUtcDate = LastSaveMainFileUtcDate;
            InitialSavePending = false; // vollständiger Stand aus dem Snapshot geladen
            return true;
        }

        if (snapshots.Count > 0) {
            SetReadOnly();
            return false;
        }

        // Kein Snapshot (z. B. abgebrochene Erstanlage): Als neue Daten starten.
        // Noch vorhandene Fragmente lädt Refresh nach; der nächste
        // Speichervorgang erzeugt den ersten Snapshot.
        InitialSavePending = true;
        return true;
    }

    /// <summary>
    /// Dateiberechtigte Prüfung nach dem gelungenen Einlesen: Das Chunk-Arbeitsverzeichnis muss schreibbar sein.
    /// </summary>
    private void CheckWritePermissionAfterLoad() {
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
