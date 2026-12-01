// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.Collections.Concurrent;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Threading;
using static BlueTable.Classes.Chunk;

namespace BlueTable.Classes;

/// <summary>
/// Tabellen-Typ mit Lite-Hauptdatei (.tblh, Head + CheckPoint + EOF, keine Nutzdaten)
/// und Row-Chunks in eigenen Unterordnern mit Benutzer-spezifischen .tblc-Dateien.
/// Jeder Benutzer schreibt in seine eigene Datei (yyyy-MM-dd-HH-mm-ss-fff_Username-Hash.tblc),
/// wobei Hash ein 3-stelliger Wert aus MachineName und Instanz-ID ist. So werden auch
/// verschiedene Maschinen/Instanzen bei gleichem Benutzernamen unterschieden.
/// Das Datum im Dateinamen (UTC) ist der alleinige Vergleich für Aktualität.
/// Dateien älter als eine Stunde werden gelöscht (wenn mehrere vorhanden).
/// Edit-Sperre: Neueste Datei &lt;10 Min → nur der Ersteller darf bearbeiten.
/// <para>
/// Im Gegensatz zur regulären Chunk-Verwaltung werden Chunks hier NICHT über das
/// CachedFileSystem verwaltet (CachedFileSystem wurde entfernt).
/// Geladene Chunks werden nach dem Parsen sofort verworfen — nur der Dateiname
/// wird für Aktualitätsprüfungen gemerkt. Jeder Chunk ist ein Einweg (write-once):
/// eine einmal gespeicherte Datei wird nie wieder überschrieben. Vor dem Parsen
/// wird TableFile.HasValidEofMarker geprüft, damit nur komplett
/// gespeicherte Chunks eingelesen werden.
/// </para>
/// </summary>
/// <remarks>
/// Datei-Layout:
///   [TableName].tblh                                                       (Lite-Chunk, keine Nutzdaten)
///   [TableName]\[ChunkID]\yyyy-MM-dd-HH-mm-ss-fff_Username-Hash.tblc       (Row-Chunk pro Chunk)
/// </remarks>
[Browsable(false)]
[EditorBrowsable(EditorBrowsableState.Never)]
public class TableChunk : TableFile {

    #region Fields

    /// <summary>
    /// Wert in Stunden. Benutzer-Dateien, die älter sind, werden gelöscht
    /// (sofern mindestens FileCount neuere Dateien im gleichen Ordner existieren).
    /// </summary>
    public const int DeleteOldFilesAfterHours = 2;

    public static readonly string Chunk_AdditionalUseCases = "_uses";

    /// <summary>
    /// Chunk-ID für die Lite-Hauptdatei (.tblh). Enthält nur Head + CheckPoint + EOF,
    /// keine Nutzdaten. Die eigentlichen Daten liegen in den Row-Chunks (.tblc).
    /// </summary>
    public static readonly string Chunk_MainDataLite = "_MainDataLite";

    public static readonly string Chunk_Master = "_master";

    public static readonly string Chunk_UnknownData = "_rowdata";

    public static readonly string Chunk_Variables = "_vars";

    /// <summary>
    /// Anzahl der zu behaltenden Dateien in einem Chunk-Ordner
    /// </summary>
    private const int FileCount = 5;

    /// <summary>
    /// chunkId (lowercase) → SHA256-Hash des kompletten Chunk-Inhalts (Head + Daten + EOF).
    /// Verhindert unnötiges Schreiben bei unverändertem Inhalt (Write-once: keine
    /// identischen Duplikate erzeugen).
    /// </summary>
    private readonly ConcurrentDictionary<string, string> _lastContentHash = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// chunkId (lowercase) → UTC-Zeitpunkt des letzten Zugriffs (Laden, Speichern,
    /// Refresh, Anzeige via TouchChunk). Wird genutzt, um ungenutzte Chunks bei
    /// BeSureToBeUpToDate zu überspringen.
    /// </summary>
    private readonly ConcurrentDictionary<string, DateTime> _lastUsed = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// chunkId (lowercase) → Dateiname der zuletzt geparten oder gespeicherten Chunk-Datei.
    /// Leichtgewichtiges Tracking anstelle von im Speicher gehaltenen Chunk-Objekten:
    /// Chunks werden nach dem Parsen verworfen, nur der Dateiname wird für
    /// Aktualitätsprüfungen (Refresh) vorgehalten.
    /// </summary>
    private readonly ConcurrentDictionary<string, string> _processedFile = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Reentrancy-Sperre für BeSureToBeUpToDate: 0 = frei, 1 = läuft.
    /// UI-Aktionen können die Methode zeitgleich aufrufen. Ohne Sperre
    /// überlappen sich die Aufrufe und erzeugen doppelte "Lade Chunk..."-Meldungen.
    /// </summary>
    private int _isRefreshingChunks;

    private string _systemChunksError = string.Empty;

    /// <summary>
    /// Wird beim Init einmalig verifiziert, ob alle System-Chunks ladbar sind.
    /// IsGenericEditable gibt dieses Ergebnis zurück, ohne bei jedem
    /// Aufruf die Chunks neu zu laden — das würde bei jedem SetValue/Checker-Tick
    /// ewig dauern. Siehe VerifySystemChunksEditable.
    /// </summary>
    private bool _systemChunksVerified;

    #endregion

    #region Constructors

    public TableChunk(string tablename) : base(tablename) { }

    public TableChunk(string filename, Table? source) : base(filename, source) { }

    #endregion

    #region Properties

    /// <summary>
    /// Wert in Sekunden. Eine Benutzer-Datei, die jünger ist, blockiert andere Benutzer.
    /// Nur der Ersteller der Datei darf in diesem Zeitraum bearbeiten.
    /// </summary>
    public static int EditLockSeconds { get; set; } = 300;

    /// <summary>
    /// Letzter UTC-Zeitpunkt der letzten Speicherung der Hauptdatei.
    /// Liest direkt vom Dateisystem (ohne Caching-Schicht).
    /// </summary>
    public override DateTime LastSaveMainFileUtcDate {
        get {
            if (string.IsNullOrEmpty(Filename)) { return new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc); }

            var fi = IO.GetFileInfo(Filename);
            if (fi is { Exists: true }) { return fi.LastWriteTimeUtc; }

            return new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        }
    }

    public override bool MultiUserPossible => true;

    #endregion

    #region Methods

    /// <summary>
    /// Ermittelt die Chunk-ID LOWERCASE anhand des konfigurierten ChunkValueColumn-Typs (Hash/Name).
    /// Wird von GetChunkId genutzt.
    /// </summary>
    public static string ChunkValueToId(ChunkType chunkType, string chunkvalue) {
        if (string.IsNullOrEmpty(chunkvalue)) { chunkvalue = " "; }

        switch (chunkType) {
            //case ChunkType.ByHash_1Char:
            //    return chunkvalue.ToLowerInvariant().GetSHA256HashString().Right(1).ToLowerInvariant();

            //case ChunkType.ByHash_2Chars:
            //    return chunkvalue.ToLowerInvariant().GetSHA256HashString().Right(2).ToLowerInvariant();

            //case ChunkType.ByHash_3Chars:
            //    return chunkvalue.ToLowerInvariant().GetSHA256HashString().Right(3).ToLowerInvariant();

            case ChunkType.ByName:
                var t = BlueBasics.Classes.Formats.SystemNameFormat.MakeValid(chunkvalue).TrimStart('_');
                return string.IsNullOrEmpty(t) ? "_" : t.Left(12).ToLowerInvariant();

            default:
                return Chunk_UnknownData.ToLowerInvariant();
        }
    }

    /// <summary>
    /// Ermittelt die Chunk-ID (_maindata, _master, namen-basiert, etc.) LOWERCASE für den angegebenen Typ und Wert.
    /// Zellenwerte (inkl. Undo/AddRow/RemoveRow) werden über ChunkValueToId aufgelöst.
    /// </summary>
    public static string GetChunkId(Table tb, TableDataType type, string chunkvalue) {
        if (tb.IsDisposed) { return string.Empty; }
        if (type is TableDataType.Command_RemoveColumn
                or TableDataType.Command_AddColumnByName) { return Chunk_MainData.ToLowerInvariant(); }
        if (type == TableDataType.Command_NewStart) { return string.Empty; }
        if (type.IsObsolete()) { return string.Empty; }
        if (type == TableDataType.ColumnSystemInfo) { return Chunk_AdditionalUseCases.ToLowerInvariant(); }
        if (type == TableDataType.TableVariables) { return Chunk_Variables.ToLowerInvariant(); }
        if (type is TableDataType.TemporaryTableMasterUser
                 or TableDataType.TemporaryTableMasterTimeUTC
                 or TableDataType.TemporaryTableMasterApp
                 or TableDataType.TemporaryTableMasterMachine
                 or TableDataType.TemporaryTableMasterId) { return Chunk_Master.ToLowerInvariant(); }
        if (type == TableDataType.CheckPoint) { return string.Empty; }
        if (type.IsCellValue() || type is TableDataType.Undo or TableDataType.Command_AddRow or TableDataType.Command_RemoveRow) {
            var chunktype = tb.Column.ChunkValueColumn?.Value_for_Chunk ?? ChunkType.None;

            return ChunkValueToId(chunktype, chunkvalue);
        }
        return Chunk_MainData.ToLowerInvariant();
    }

    /// <summary>
    /// Liefert alle Zeilen der Tabelle <paramref name="tb"/>, deren Chunk-ID
    /// (ermittelt über GetChunkId für Cell-Daten) <paramref name="chunkId"/>
    /// entspricht. Vergleich ordinal-ignore-case, da beide Seiten laut Konvention
    /// lowercase sind, die Normalisierung aber nicht erzwungen ist.
    /// Für die Lite-Hauptdatei (.tblh) ist das Ergebnis immer leer —
    /// GetChunkId liefert niemals Chunk_MainDataLite,
    /// und die Lite-Datei enthält per Definition keine Row-Daten.
    /// </summary>
    public static List<RowItem> RowsOfChunk(Table tb, string chunkId) {
        if (tb is null || tb.IsDisposed) { return []; }
        if (string.IsNullOrEmpty(chunkId)) { return []; }
        if (tb is not TableChunk) { return []; }

        var chunktype = tb.Column.ChunkValueColumn?.Value_for_Chunk ?? ChunkType.None;

        return [.. tb.Row.Where(r => ReferenceEquals(r.Table, tb) && string.Equals(ChunkValueToId(chunktype, r.ChunkValue), chunkId, StringComparison.OrdinalIgnoreCase))];
    }

    public override bool AmITemporaryMaster(int ranges, int rangee, bool updateAllowed) {
        if (updateAllowed) {
            OnLoading();
            var result = LoadChunkWithChunkId(Chunk_Master, false);
            if (result.IsFailed) { return false; }
            if (result.Value is true) { OnLoaded(false, true); }
        }

        return base.AmITemporaryMaster(ranges, rangee, updateAllowed);
    }

    public override OperationResult BeSureRowIsLoaded(string chunkValue, bool trustProcessedFile) {
        var baseResult = base.BeSureRowIsLoaded(chunkValue, trustProcessedFile);
        if (baseResult.IsFailed) { return baseResult; }

        var chunkValues = chunkValue.SplitAndCutByCr().SortedDistinctList();

        var loaded = false;
        OnLoading();

        foreach (var thisvalue in chunkValues) {
            var chunkId = GetChunkId(this, TableDataType.UTF8Value_withoutSizeData, thisvalue);
            var result = LoadChunkWithChunkId(chunkId, trustProcessedFile);
            if (result.IsFailed) { return result; }
            loaded = loaded || result.Value is true;
        }

        if (loaded) { OnLoaded(false, false); }

        return OperationResult.Success;
    }

    public override bool BeSureToBeUpToDate(bool firstTime) {
        if (!base.BeSureToBeUpToDate(firstTime)) { return false; }
        if (IsDisposed || !DropMessages) { return true; }
        if (string.IsNullOrEmpty(Filename)) { return true; }

        // Reentrancy-Sperre: UI-Aktionen (Button-Klicks, Editoren) können
        // BeSureToBeUpToDate zeitgleich aufrufen. Ohne Sperre würden sich die
        // Aufrufe überlappen und doppelte "Lade Chunk..."-Meldungen erzeugen.
        if (Interlocked.CompareExchange(ref _isRefreshingChunks, 1, 0) != 0) {
            Develop.Message(ErrorType.Info, this, ImageCode.Tabelle, $"Aktualisierung von '{KeyName}' läuft bereits — übersprungen, um eine Überlagerung zu vermeiden");
            return true;
        }

        try {
            Develop.Message(ErrorType.Info, this, ImageCode.Tabelle, "Lade Chunks von '" + KeyName + "'");

            if (firstTime) {
                if (IO.CreateDirectory(BaseChunkFolder()).IsFailed) { return false; }
            }

            var loaded = false;
            var ok = true;

            // Während des Neuladens sind Spaltenschlüssel kurzzeitig nicht
            // auflösbar. In diesem Fenster dürfen Ansichten keine Einträge
            // endgültig entfernen (RepairArrangements), sonst verschwinden
            // Spalten dauerhaft aus der Ansicht.
            PauseDataReload();
            try {
                OnLoading();

                if (!firstTime) {
                    var result = LoadChunkWithChunkId(Chunk_MainData, false);
                    if (result.IsFailed) {
                        Develop.Message(ErrorType.Warning, this, ImageCode.Tabelle, $"Haupt-Chunk von '{KeyName}' konnte nicht geladen werden: {result.FailedReason}");
                        return false;
                    }
                    loaded = result.Value is true;
                }

                Column.GetSystems();

                List<string> list = [Chunk_AdditionalUseCases, Chunk_Master, Chunk_Variables, Chunk_UnknownData];

                foreach (var item in list) {
                    // System-Chunks werden immer geprüft (kein SkipIfUnusedMinutes-Skip).
                    // Es gibt kein automatisches Erkennen neu erscheinender Dateien.
                    // Ohne diese Prüfung würden neu erstellte System-Chunks anderer Benutzer (z.B. _master)
                    // nie bemerkt werden, sobald sie einmal als "nicht vorhanden" erkannt wurden.
                    // LoadChunkWithChunkId kehrt bei unveränderten Dateien schnell zurück
                    // (Already-Current-Check via Dateiname-Vergleich).
                    var result = LoadChunkWithChunkId(item, false);
                    loaded = loaded || result.Value is true;
                    ok = ok && result.IsSuccessful;
                }

                loaded = loaded || RefreshLoadedChunks(firstTime);

                if (loaded) { OnLoaded(firstTime, true); }
            } finally {
                ResumeDataReload();
            }

            // Nach dem Reload sind alle Spalten wieder vollständig. Einträge, die
            // jetzt noch nicht auflösbar sind (echt gelöschte Spalten), werden
            // hier endgültig aus den Ansichten entfernt.
            if (!firstTime) { RepairArrangements(); }

            return ok;
        } finally {
            Interlocked.Exchange(ref _isRefreshingChunks, 0);
        }
    }

    /// <summary>
    /// Prüft, ob der Row-Chunk für den angegebenen Chunk-Wert aktuell im Speicher
    /// geladen ist (geparst wurde). Wird für verlinkte Zellen benötigt, um
    /// sicherzustellen, dass die Zielzeile verfügbar ist.
    /// </summary>
    public bool ChunkIsLoaded(string chunkVal) {
        var chunkId = GetChunkId(this, TableDataType.UTF8Value_withoutSizeData, chunkVal);
        return _processedFile.ContainsKey(chunkId);
    }

    public override string IsGenericEditable(bool isloading) {
        var f = base.IsGenericEditable(isloading);
        if (!string.IsNullOrEmpty(f)) { return f; }

        if (InitialSavePending) { return string.Empty; }

        // Chunk-Verifikation nur einmal beim Init durchführen und cachen.
        // Bei jedem Aufruf (z.B. SetValue, Checker-Tick) die Chunks neu zu laden,
        // dauert auf langsamen Netzwerken zu lange.
        if (!_systemChunksVerified) {
            // Flag VOR dem Laden setzen — Reentrancy-Sperre.
            // VerifySystemChunksEditable löst Chunk-Parsen aus, das über
            // RowScriptVariable.TryParseValue → BeSureRowIsLoaded wieder hier
            // landet. Ohne Vorab-Setzung entstünde ein Stack Overflow.
            _systemChunksVerified = true;
            _systemChunksError = VerifySystemChunksEditable();
        }

        return _systemChunksError;
    }

    /// <summary>
    /// Überschrieben, da die Basisklasse TableFile.IsValueEditable
    /// auf <c>Chunk.Get(Filename)</c> zurückgreift, was für .tblh-Dateien
    /// nicht funktioniert (Suffix wird nicht von Chunk unterstützt).
    /// </summary>
    public override string IsValueEditable(TableDataType type, string? chunkValue) {
        if (InitialSavePending) { return string.Empty; }

        var f = IsGenericEditable(false);
        if (!string.IsNullOrEmpty(f)) { return f; }

        if (type == TableDataType.Command_AddRow && string.IsNullOrEmpty(chunkValue)) { return string.Empty; }

        var chunkId = GetChunkId(this, type, chunkValue ?? string.Empty);
        if (string.IsNullOrEmpty(chunkId)) { return "Fehlerhafter Chunk-Wert"; }

        return CheckEditLock(chunkId);
    }

    public override bool LoadTableRows(bool oldest, int count) {
        if (!base.LoadTableRows(oldest, count)) { return false; }

        if (string.IsNullOrEmpty(Filename)) { return true; }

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
                chunkIds = [.. chunkIds.OrderBy(_ => GlobalRnd.Next()).Take(count)];
            }
        }

        var loaded = false;
        var ok = true;
        OnLoading();

        foreach (var chunkId in chunkIds) {
            var result = LoadChunkWithChunkId(chunkId, false);
            loaded = loaded || result.Value is true;
            ok = ok && result.IsSuccessful;
        }

        if (loaded) { OnLoaded(false, true); }

        return ok;
    }

    /// <summary>
    /// Bei TableChunk ist die benutzerdefinierte Sortierung (SYS_ROWSORTINDEX)
    /// nicht erlaubt. Eine vorhandene Systemspalte wird während des Repars zu
    /// einer normalen Spalte (ROWSORTINDEX) herabgestuft, damit sie nicht mehr
    /// als Systemspalte erkannt wird. Die Umbenennung muss VOR
    /// Table.RepairAfterParse erfolgen, damit
    /// ColumnCollection.GetSystems die Spalte nicht registriert.
    /// </summary>
    public override void RepairAfterParse() {
        if (string.IsNullOrEmpty(IsGenericEditable(false))) {
            if (Column[SystemColumnKeys.RowSortIndex] is { IsDisposed: false } sortCol && Column["ROWSORTINDEX"] is null) {
                sortCol.KeyName = "ROWSORTINDEX";
            }
        }

        base.RepairAfterParse();
    }

    /// <summary>
    /// Setzt den LastUsed-Stempel des Row-Chunks. Rufen TableViews und
    /// ConnectedFormula-Views beim Anzeigen von Zeilen auf sowie längere
    /// Import-/Skriptläufe, damit RefreshLoadedChunks den Chunk im
    /// 2-Minuten-Fenster weiterhin aktuell hält.
    /// </summary>
    public override void TouchChunk(string chunkValue) {
        if (chunkValue is not { Length: > 0 }) { return; }
        var chunkId = GetChunkId(this, TableDataType.UTF8Value_withoutSizeData, chunkValue);
        _lastUsed[chunkId] = DateTime.UtcNow;
    }

    protected override bool LoadMainData() {
        EnsureDummyFileExists();

        if (IO.CreateDirectory(BaseChunkFolder()).IsFailed) { return false; }

        var result = LoadChunkWithChunkId(Chunk_MainData, false);
        if (result.IsFailed) { return false; }

        // Bei einer geladenen Tabelle muss der Hauptchunk vorhanden sein.
        // Fehlt er (Ordner leer), ist die Tabelle korrupt.
        if (!_processedFile.ContainsKey(Chunk_MainData.ToLowerInvariant())) {
            Freeze("Hauptchunk der Tabelle fehlt");
            return false;
        }

        return true;
    }

    /// <summary>
    /// Tiefenprüfung auf Dateiebene: lädt den Chunk vom Laufwerk und prüft den
    /// Edit-Lock. Wird nur bei akuter Bearbeitungsabsicht aus
    /// Table.ChangeData aufgerufen.
    /// </summary>
    protected override string PrepareForEdit(TableDataType type, string? chunkValue) {
        if (InitialSavePending) { return string.Empty; }

        if (type == TableDataType.Command_AddRow && string.IsNullOrEmpty(chunkValue)) { return string.Empty; }

        var chunkId = GetChunkId(this, type, chunkValue ?? string.Empty);
        if (string.IsNullOrEmpty(chunkId)) { return "Fehlerhafter Chunk-Wert"; }

        // Regel 1: Bevor das Bearbeiten erlaubt wird (man 'Bearbeiter' des
        // Chunks wird), muss der Chunk vom Laufwerk geladen sein — sonst würde
        // auf einem veralteten Stand gearbeitet und eine spätere Speicherung
        // fremde Änderungen überdecken. Bei unverändertem Ordner ist
        // LoadChunkWithChunkId ein schneller Frühpfad (ein Folder-Stat).
        var loadResult = LoadChunkWithChunkId(chunkId, false);
        if (loadResult.IsFailed) {
            return $"Chunk '{chunkId}' konnte nicht geladen werden: {loadResult.FailedReason}";
        }

        return CheckEditLock(chunkId);
    }

    /// <summary>
    /// Löscht alle .tblc-Dateien in der übergebenen Liste, die älter als
    /// DeleteOldFilesAfterHours Stunden sind, sofern mindestens FileCount neuere Dateien
    /// vorhanden sind. Dateien mit ungültigem Datumsformat werden ebenfalls gelöscht.
    /// Die Liste muss nach Datum absteigend (neueste zuerst) sortiert sein.
    /// </summary>
    private static void CleanupOldFilesInFolder(string[] files) {
        if (files.Length <= FileCount) { return; }

        var threshold = DateTime.UtcNow.AddHours(-DeleteOldFilesAfterHours);

        for (var i = files.Length - 1; i >= FileCount; i--) {
            var file = files[i];
            var fileDate = ExtractDateFromFileName(file);
            if (!fileDate.HasValue || fileDate.Value < threshold) {
                try { IO.DeleteFile(file, false); } catch { }
            }
        }
    }

    /// <summary>
    /// Extrahiert das UTC-Datum aus einem Chunk-Dateinamen (Format: yyyy-MM-dd-HH-mm-ss-fff_Username-Hash.tblc).
    /// Millisekunden sind verpflichtend. Gibt null zurück, wenn das Datum nicht geparst werden kann.
    /// Wird auch für Snapshot-Dateien des Fragment-Formats (.tbls) mit gleichem Namensformat genutzt.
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
    /// Extrahiert den 3-stelligen Machine/Instance-Hash aus einem Chunk-Dateinamen
    /// (Format: yyyy-MM-dd-HH-mm-ss-fff_Username-Hash.tblc). Gibt string.Empty zurück,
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
    /// (Format: yyyy-MM-dd-HH-mm-ss-fff_Username-Hash.tblc). Der angehängte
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

    private static DateTime GetChunkDirLastWriteUtc(string dir) {
        try {
            return IO.DirectoryExists(dir) ? new DirectoryInfo(dir).LastWriteTimeUtc : DateTime.MaxValue;
        } catch {
            return DateTime.MaxValue;
        }
    }

    /// <summary>
    /// Listet alle .tblc-Dateien im Ordner auf, sortiert nach Datum im Dateinamen
    /// (neueste zuerst). Dateien ohne gültiges Datum werden ans Ende sortiert.
    /// Liest direkt vom Dateisystem, damit neu hinzugekommene Dateien anderer
    /// Benutzer sofort erkannt werden.
    /// </summary>
    private static IEnumerable<string> GetChunkFilesOrderedByTime(string folder) {
        if (!IO.DirectoryExists(folder)) { return []; }

        try {
            return IO.GetFiles(folder)
                .Where(f => string.Equals(f.FileSuffix(), "tblc", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(f => ExtractDateFromFileName(f) ?? DateTime.MinValue);
        } catch {
            return [];
        }
    }

    /// <summary>
    /// C:\xxx\[Tablename]\
    /// </summary>
    /// <returns></returns>
    private string BaseChunkFolder() => $"{Filename.FilePath()}{Filename.FileNameWithoutSuffix()}\\";

    /// <summary>
    /// Prüft die Edit-Sperre für einen Chunk: Wenn die neueste Datei im Ordner
    /// jünger als EditLockSeconds ist und nicht vom aktuellen Benutzer stammt,
    /// wird das Bearbeiten blockiert.
    /// </summary>
    private string CheckEditLock(string chunkId) {
        var folder = GetChunkFolder(chunkId);
        if (!IO.DirectoryExists(folder)) { return string.Empty; }

        if (GetChunkFilesOrderedByTime(folder).FirstOrDefault() is not { } newestFile) { return string.Empty; }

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
    /// Stellt sicher, dass die Dummy .tblh-Datei existiert (0 Bytes).
    /// </summary>
    private void EnsureDummyFileExists() {
        if (string.IsNullOrEmpty(Filename)) { return; }
        if (!IO.FileExists(Filename)) {
            IO.WriteAllBytes(Filename, []);
        }
    }

    /// <summary>
    /// Listet verfügbare Chunk-IDs aus dem Dateisystem auf.
    /// </summary>
    private List<string> GetAvailableChunkIds() {
        if (string.IsNullOrEmpty(Filename)) { return []; }

        var chunkFolder = BaseChunkFolder();
        if (!IO.DirectoryExists(chunkFolder)) { return []; }

        // Ordnernamen (= Chunk-IDs) direkt als Chunk-Werte verwenden.
        var allChunkIds = new List<string>();
        foreach (var subDir in IO.GetDirectories(chunkFolder)) {
            var chunkId = subDir.TrimEnd('\\').FileNameWithSuffix().ToLowerInvariant();
            if (IsRowChunk(chunkId)) { allChunkIds.Add(chunkId); }
        }

        return allChunkIds.OrderBy(c => c).ToList();
    }

    /// <summary>
    /// C:\xxx\[Tablename]\[Chunk]\
    /// </summary>
    private string GetChunkFolder(string chunkId) => $"{BaseChunkFolder()}{chunkId.ToLowerInvariant()}\\";

    /// <summary>
    /// Prüft, ob die gegebene Chunk-Datei vom aktuellen Benutzer UND der aktuellen
    /// TableChunk-Instanz erstellt wurde. Stimmt nur der Benutzername, aber nicht der
    /// Machine/Instance-Hash überein, gilt die Datei als fremd (anderer Rechner/Session
    /// oder andere Instanz im selben Prozess).
    /// </summary>
    private bool IsFileFromCurrentUser(string filePath) {
        var creator = ExtractUserNameFromFileName(filePath);
        if (!string.Equals(creator, UserName, StringComparison.OrdinalIgnoreCase)) { return false; }

        var creatorHash = ExtractMachineInstanceHashFromFileName(filePath);
        return string.Equals(creatorHash, MyId, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Lädt einen Chunk direkt von der Festplatte.
    /// Vor dem Parsen wird TableFile.HasValidEofMarker geprüft,
    /// damit nur komplett gespeicherte Chunks eingelesen werden. Nach dem
    /// Parsen wird der Chunk-Inhalt verworfen — nur der Dateiname wird
    /// für Aktualitätsprüfungen gemerkt.
    /// </summary>
    /// <param name="chunkId">Chunk-ID (wird auf Lowercase normalisiert).</param>
    /// <param name="trustProcessedFile">True: bereits geladene Chunks (Eintrag in _processedFile)
    /// erzeugen keinen Verzeichniszugriff mehr — der erste Load bleibt unberührt,
    /// der Reload läuft ausschließlich über RefreshLoadedChunks. False: immer prüfen
    /// (System-Chunks im Timer und gezielter Refresh nach erkannter neuer Datei).</param>
    /// <returns>Ob ein Load stattgefunden hat. False heißt, es ist so alles in Ordnung gewesen. Fehler können mit IsFailed abgefragt werden.</returns>
    private OperationResult LoadChunkWithChunkId(string chunkId, bool trustProcessedFile) {
        if (string.IsNullOrEmpty(chunkId)) { return OperationResult.Failed("Keine ID angekommen"); }
        chunkId = chunkId.ToLowerInvariant();

        // Reload ignorieren: Der Chunk ist geladen und wird nicht erneut von der
        // Festplatte geprüft. Aktualität liefert RefreshLoadedChunks (2-Minuten-Fenster).
        if (trustProcessedFile && _processedFile.ContainsKey(chunkId)) {
            _lastUsed[chunkId] = DateTime.UtcNow;
            return OperationResult.SuccessFalse;
        }

        var folder = GetChunkFolder(chunkId);

        // Neueste Datei im Ordner ermitteln — entscheidend für den Multi-User-Abgleich.
        // Ein anderer Benutzer konnte zwischenzeitlich eine neuere .tblc-Datei ablegen.
        var chunkFiles = IO.DirectoryExists(folder) ? GetChunkFilesOrderedByTime(folder).ToArray() : [];
        string? newestFile = chunkFiles.Length > 0 ? chunkFiles[0] : null;

        // Bereits aktuell? (gleiche Datei wie zuletzt verarbeitet)
        if (newestFile is not null &&
            _processedFile.TryGetValue(chunkId, out var lastFile) &&
            string.Equals(lastFile, newestFile, StringComparison.OrdinalIgnoreCase)) {
            _lastUsed[chunkId] = DateTime.UtcNow;
            return OperationResult.SuccessFalse;
        }

        if (!IO.DirectoryExists(folder)) {
            if (IO.CreateDirectory(folder).IsFailed) {
                return OperationResult.Failed("Ordner konnte nicht erstellt werden");
            }
            // _lastUsed aktualisieren, damit nicht-existierende Chunks in BeSureToBeUpToDate
            // nicht permanent übersprungen werden, sondern nach SkipIfUnusedMinutes neu geprüft werden.
            _lastUsed[chunkId] = DateTime.UtcNow;
            return OperationResult.SuccessFalse;
        }

        if (newestFile is null) {
            // Alle Dateien des Chunks wurden gelöscht — Tracking-Eintrag entfernen,
            // damit veraltete Daten nicht als "aktuell" gelten.
            _processedFile.TryRemove(chunkId, out _);
            _lastUsed[chunkId] = DateTime.UtcNow;
            return OperationResult.SuccessFalse;
        }

        // Raw bytes direkt von der Festplatte lesen
        Develop.Message(ErrorType.Info, this, ImageCode.Tabelle, $"Lade Chunk '{chunkId}' von '{KeyName}'");

        if (IO.ReadAllBytes(newestFile, 5).Value is not byte[] rawBytes || rawBytes.Length == 0) {
            return OperationResult.Failed($"Row-Chunk '{chunkId}' konnte nicht gelesen werden");
        }

        //// VOR dem Parsen: EOF-Marker prüfen — nur komplett gespeicherte Chunks laden.
        //// Fehlt der Marker, ist die Datei möglicherweise gerade beim Schreiben
        //// (anderer Benutzer) oder korrupt. In beiden Fall nicht laden.
        //if (!HasValidEofMarker(rawBytes)) {
        //    return OperationResult.Failed($"Row-Chunk '{chunkId}' ist unvollständig (kein EOF-Marker)");
        //}

        // Für Parsing entpacken (Chunk-Dateien werden gezippt gespeichert)
        byte[] chunkContent;
        if (rawBytes.IsZipped()) {
            chunkContent = rawBytes.UnzipIt() ?? [];
            if (chunkContent.Length == 0) {
                return OperationResult.Failed($"Row-Chunk '{chunkId}' konnte nicht entpackt werden");
            }
        } else {
            chunkContent = rawBytes;
        }

        //// CheckPoint prüfen (System-Chunks suchen nach ~^{KeyName}^~, Row-Chunks immer ok)
        //if (!HasCheckPoint(chunkContent, chunkId)) {
        //    return OperationResult.Failed($"Row-Chunk '{chunkId}' enthält keinen gültigen CheckPoint");
        //}

        var isMain = string.Equals(chunkId, Chunk_MainData, StringComparison.OrdinalIgnoreCase);

        if (!ParseChunk(chunkContent, chunkId, isMain)) {
            return OperationResult.Failed($"Row-Chunk '{chunkId}' Parsen fehlgeschlagen");
        }

        // Chunk nach dem Parsen verwerfen — nur Dateiname und Hash tracken
        _processedFile[chunkId] = newestFile;
        _lastUsed[chunkId] = DateTime.UtcNow;
        _lastContentHash[chunkId] = Generic.GetSHA256HashString(chunkContent);

        CleanupOldFilesInFolder(chunkFiles);

        return new OperationResult(true);
    }

    /// <summary>
    /// Parst den Chunk-Inhalt in die Tabellen-Daten. Nach dem Parsen kann der
    /// Inhalt verworfen werden — die Daten sind in den Rows/Columns eingebucht.
    /// </summary>
    private bool ParseChunk(byte[] chunkContent, string chunkId, bool isMain) {
        if (chunkContent.Length == 0) { return true; }

        var parsedRowKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var parseSuccessful = Parse(chunkContent, isMain, parsedRowKeys);

        if (!parseSuccessful) {
            Freeze($"Chunk {chunkId} Parsen fehlgeschlagen");
            return false;
        }

        Row.RemoveObsoleteRows(RowsOfChunk(this, chunkId), parsedRowKeys);

        return true;
    }

    /// <summary>
    /// Aktualisiert alle bekannten Row-Chunks (Einträge in _processedFile):
    /// Prüft für jeden, ob eine neuere Datei im Ordner existiert und lädt
    /// diese ggf. neu. Neue Chunk-Ordner anderer Benutzer werden hier nicht
    /// entdeckt — das übernimmt GetAvailableChunkIds via LoadTableRows.
    /// Chunks, deren LastUsed-Stempel älter als SkipIfUnusedMinutes ist,
    /// werden übersprungen, sofern <paramref name="firstTime"/> false ist.
    /// Da Chunks write-once sind, reicht der Dateiname-Vergleich (kein IsStale nötig).
    /// </summary>
    private bool RefreshLoadedChunks(bool firstTime) {
        if (string.IsNullOrEmpty(Filename)) { return false; }

        var loaded = false;

        // Gezielter Zugriff pro bekanntem Chunk (alle im Speicher befindlichen
        // Chunk-IDs aus _processedFile). Keine Ordner-Enumeration (GetDirectories),
        // kein Ordner-Zeitstempel-Schnellpfad — der ist auf manchen Dateisystemen
        // unzuverlässig (LastWriteTime des Ordners wird nicht zuverlässig
        // aktualisiert) und führte dazu, dass Änderungen anderer Instanzen nicht
        // erkannt wurden. Stattdessen wird die neueste Datei direkt mit der
        // zuletzt verarbeiteten verglichen.
        foreach (var chunkId in _processedFile.Keys.ToList()) {
            // System-Chunks (maindata, _master, _vars, _uses, _rowdata, _maindatalite)
            // werden in BeSureToBeUpToDate vor diesem Refresh explizit geladen.
            if (!IsRowChunk(chunkId)) { continue; }

            // SkipIfUnusedMinutes-Fenster: Niemand schaut den Chunk mehr an — kein Refresh nötig.
            if (!firstTime && _lastUsed.TryGetValue(chunkId, out var lastUsed)
                && DateTime.UtcNow.Subtract(lastUsed).TotalMinutes >= SkipIfUnusedMinutes) { continue; }

            var folder = GetChunkFolder(chunkId);
            if (!IO.DirectoryExists(folder)) { continue; }

            // Neueste Datei ermitteln und mit der zuletzt verarbeiteten vergleichen.
            if (GetChunkFilesOrderedByTime(folder).FirstOrDefault() is not { } newestFile) { continue; }

            var processedFile = _processedFile[chunkId];

            // Reload wenn eine andere Datei die neueste ist. Da Chunks write-once
            // sind, bedeutet ein anderer Dateiname zwingend anderen Inhalt.
            if (string.Equals(processedFile, newestFile, StringComparison.OrdinalIgnoreCase)) { continue; }

            var result = LoadChunkWithChunkId(chunkId, false);
            if (result.IsFailed) {
                Develop.DebugPrint(ErrorType.Warning, $"Chunk '{chunkId}' Refresh fehlgeschlagen: {result.FailedReason}");
            }
            loaded = loaded || result.Value is true;
        }

        return loaded;
    }

    /// <summary>
    /// Lädt die System-Chunks einmalig und prüft auf Fehler.
    /// Das Ergebnis wird in _systemChunksError/_systemChunksVerified
    /// gecacht, damit IsGenericEditable bei jedem Aufruf ohne
    /// Festplattenzugriff reagieren kann.
    /// </summary>
    private string VerifySystemChunksEditable() {
        string[] checkIds = [Chunk_MainData, Chunk_Master, Chunk_Variables, Chunk_AdditionalUseCases];

        foreach (var id in checkIds) {
            var loadResult = LoadChunkWithChunkId(id, false);
            if (loadResult.IsFailed) { return $"Interner Chunk-Fehler bei Chunk '{id}'\r\n({loadResult.FailedReason})"; }
        }

        return string.Empty;
    }

    #endregion
}