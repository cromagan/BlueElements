// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.ComponentModel;
using System.Diagnostics;
using System.Threading;
using static BlueBasics.ClassesStatic.Develop;
using static BlueBasics.ClassesStatic.IO;

namespace BlueTable.Classes;

/// <summary>
/// Legacy-Tabelle im Classic-Format (.bdb/.nbdb): Nur noch der Lade-Pfad ist
/// funktionsfähig — er wird von der Chunk-Konvertierung (TableFileConverter)
/// benötigt. Speichern, automatisches Nachladen und Timer-Logik sind entfernt;
/// diese Aufgaben trägt ausschließlich SaveableFile.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public class TableFile : Table {

    #region Fields

    public static readonly string Chunk_MainData = "_MainData";

    /// <summary>
    /// Wert in Minuten. Ist jemand Master in diesen Range, ist kein Master der Tabelle setzen möglich
    /// </summary>
    public static readonly int MasterBlockedMax = 180;

    /// <summary>
    /// Wert in Minuten. Ist jemand Master in diesen Range, ist kein Master der Tabelle setzen möglich.
    /// Bewusst 0: TableFile selbst ist immer Single-User (MultiUserPossible = false),
    /// Unterklassen (z. B. TableChunk) definieren ihre eigene Master-Logik.
    /// </summary>
    public static readonly int MasterBlockedMin;

    /// <summary>
    /// Wert in Minuten. Ist man selbst Master in diesen Range, dann zählt das, dass man ein Master ist
    /// </summary>
    public static readonly int MasterCount = 150;

    /// <summary>
    /// Wert in Minuten. Solange dürfen werden und Masters willkürlich gesetzt.
    /// </summary>
    public static readonly int MasterTry = 7;

    /// <summary>
    /// Wert in Minuten. Solange gilt der gesetzte Master Wert.
    /// </summary>
    public static readonly int MasterUntil = 175;

    /// <summary>
    /// Wert in Minuten. Ab diesen Wert dürfen Master die Zeilenberechnung übernehmen
    /// </summary>
    public static readonly int MyRowLost = 15;

    /// <summary>
    /// Wert in Minuten, in welchem Intervall die Tabellen auf Aktualität geprüft werden.
    /// </summary>
    public static readonly int UpdateTable = 5;

    #endregion

    #region Constructors

    public TableFile(string tablename) : base(tablename) { }

    public TableFile(string filename, Table? source) : base(BlueBasics.Classes.Formats.SystemNameFormat.MakeValid(filename), null) {
        // Developer-Safeguard: Der Dateiname muss bereits ein gültiger Systemname sein.
        // Die Validierung beim Aufrufer (z.B. CreateTable) muss sicherstellen,
        // dass MakeValid den Basisnamen nicht verändert.
        var baseName = filename.FileNameWithoutSuffix();
        if (!string.Equals(baseName, BlueBasics.Classes.Formats.SystemNameFormat.MakeValid(baseName), StringComparison.OrdinalIgnoreCase)) {
            throw DebugError($"Dateiname '{baseName}' ist kein gültiger Systemname für eine Tabelle.");
        }

        Filename = filename.NormalizeFile();
        InitialSavePending = true;
        if (source is not null) {
            source.LoadTableRows(false, -1); // Statt BeSureToBeUpToDate: lädt bei TableChunk ALLE Row-Chunks
            _ = Update(source);
        }
    }

    #endregion

    #region Properties

    /// <summary>
    /// So viele Master of Table darf man sein
    /// </summary>
    public static int MaxMasterCount { get; set; } = 3;

    public string Filename { get; protected set; } = string.Empty;

    /// <summary>
    /// Datum/Uhrzeit der letzten Speicherung der Hauptdatei (UTC).
    /// Wird aus dem FileInfo (LastWriteTimeUtc) des zugehörigen Chunk ermittelt.
    /// </summary>
    public override DateTime LastSaveMainFileUtcDate {
        get {
            if (string.IsNullOrEmpty(Filename)) { return new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc); }

            var chunk = Chunk.Get(Filename);
            if (chunk?.FileInfo is { Exists: true } fi) { return fi.LastWriteTimeUtc; }

            return new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        }
    }

    public override bool MasterNeeded => false;

    public override bool MultiUserPossible => false;

    /// <summary>
    /// Markiert die initiale Speicherung als abgeschlossen. Muss von SaveInternal-Ableitungen
    /// nach der ersten erfolgreichen Speicherung aufgerufen werden.
    /// </summary>
    protected bool InitialSavePending { get; set; }

    #endregion

    #region Methods

    /// <summary>
    /// Prüft, ob Byte-Daten (ggf. gezippt) einen gültigen EOF-Marker enthalten.
    /// Binäres Fragment-Format: endet auf den 255-EOF-Satz (valueId FF, leerer Content, 0x0D).
    /// Classic-Format: Der Marker besteht aus
    /// [0x03 DatenAllgemeinUTF8] [0xFF EOF] [3 Bytes Länge] [UTF8 "END"].
    /// </summary>
    public static bool HasValidEofMarker(byte[] rawBytes) {
        try {
            if (rawBytes is not { Length: > 8 }) { return false; }

            byte[]? data;
            if (rawBytes.IsZipped()) {
                data = rawBytes.UnzipIt();
                if (data is null) { return false; }
            } else {
                data = rawBytes;
            }

            if (data.Length < 9) { return false; }

            if (data[0] == 0x01) { // Fragment-Format: erster Satz der Wurzel-Ebene, ohne Tab
                // 255-EOF-Satz: ... 0x20, valueId 0xFF, Content-Typ, 4 Längen-Bytes (leerer Content), 0x0D
                return data[^7] == (byte)FragmentTagType.Eof
                    && data[^6] <= FragmentRecord.MaxUserTypeValue
                    && data[^5] == 0x00
                    && data[^4] == 0x00
                    && data[^3] == 0x00
                    && data[^2] == 0x00
                    && data[^1] == 0x0D;
            }

            var offset = data.Length - 8;
            return data[offset] == 0x03
                && data[offset + 1] == (byte)FragmentTagType.Eof
                && data[offset + 2] == 0x00
                && data[offset + 3] == 0x00
                && data[offset + 4] == 0x03
                && data[offset + 5] == 0x45  // 'E'
                && data[offset + 6] == 0x4E  // 'N'
                && data[offset + 7] == 0x44; // 'D'
        } catch {
            return false;
        }
    }

    public static bool IsFileAllowedToLoad(string fileName) {
        lock (AllFilesLocker) {
            foreach (var thisFile in LiveInstances.Values) {
                if (thisFile is TableFile { IsDisposed: false } tbf) {
                    if (string.Equals(tbf.Filename, fileName, StringComparison.OrdinalIgnoreCase)) {
                        //tbf.Save(false);
                        //Develop.DebugPrint("Doppletes Laden von " + fileName);
                        return false;
                    }
                }
            }

            return true;
        }
    }

    /// <summary>
    /// Versucht, eine Datei aus dem Backup (.bak) wiederherzustellen.
    /// Wartet maximal <paramref name="maxWaitMs"/> auf das Erscheinen der Datei.
    /// Backup wird nur verwendet, wenn es einen gültigen EOF-Marker enthält.
    /// </summary>
    public static bool TryRecoverFromBackup(string fileName, string chunkid, int maxWaitMs) {
        if (!fileName.IsValidFilepathAndName()) {
            throw DebugError($"{fileName} ist kein gültiger Dateiname.");
        }

        var backup = fileName + ".bak";
        var s = Stopwatch.StartNew();

        do {
            if (FileExists(fileName)) { return true; }
            //Diagnose("CF",$"Recovery-Versuch {s.ElapsedMilliseconds}ms: {fileName.FileNameWithSuffix()} (chunk={chunkid}, backup={FileExists(backup)})");
            Thread.Sleep(300);
            if (!FileExists(backup) && s.ElapsedMilliseconds > 1000) { return false; }
        } while (s.ElapsedMilliseconds < maxWaitMs);

        if (!FileExists(backup)) { return false; }

        if (ReadAllBytes(backup, 5).Value is not byte[] backupBytes) {
            DebugPrint(ErrorType.Warning, $"Backup ungültig (Keine Daten), Recovery abgebrochen: {fileName.FileNameWithoutSuffix()}");
            return false;
        }

        if (backupBytes.IsZipped()) {
            if (backupBytes.UnzipIt() is not { } unzipped) { return false; }
            backupBytes = unzipped;
        }

        if (!HasValidEofMarker(backupBytes)) {
            //Develop.DebugPrint(ErrorType.Warning, $"Backup ungültig (kein EOF-Marker), Recovery abgebrochen: {fileName.FileNameWithoutSuffix()}");
            return false;
        }

        if (!Chunk.HasCheckPoint(backupBytes, chunkid)) {
            //Develop.DebugPrint(ErrorType.Warning, $"Backup ungültig (ID fehlt: {chunkid}), Recovery abgebrochen: {fileName.FileNameWithoutSuffix()}");
            return false;
        }

        FileCopy(backup, fileName, false);

        DebugPrint(ErrorType.Warning, $"Backup wiederhergestellt: {fileName.FileNameWithoutSuffix()}");
        return true;
    }

    public override string[]? AllAvailableTables(List<Table>? allreadychecked) {
        if (string.IsNullOrWhiteSpace(Filename)) { return null; }

        var path = Filename.FilePath();

        if (allreadychecked is not null) {
            foreach (var thisa in allreadychecked) {
                if (thisa is TableFile { IsDisposed: false } tbf &&
                    string.Equals(tbf.Filename.FilePath(), path, StringComparison.Ordinal)) { return null; }
            }
        }

        var suffixes = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "btb", "bdb", "nbdb", "mbdb", "tblh" };
        return GetFiles(path).Where(f => suffixes.Contains(f.FileSuffix())).ToArray();
    }

    /// <summary>
    /// Prüft, warum die Tabelle aktuell nicht editierbar ist.
    /// </summary>
    public override string IsGenericEditable(bool isloading) {
        if (string.IsNullOrEmpty(Filename)) { return "Kein Dateiname angegeben."; }

        // Das ist eins super schnelle Prüfung, also vorziehen.
        var f = base.IsGenericEditable(isloading);
        if (!string.IsNullOrWhiteSpace(f)) { return f; }

        var opr = CanWriteInDirectory(Filename.FilePath());
        if (opr.IsFailed) { return opr.FailedReason; }

        return string.Empty;
    }

    public override string IsValueEditable(TableDataType type, string? chunkValue) {
        var f = IsGenericEditable(false);
        if (!string.IsNullOrEmpty(f)) { return f; }

        if (type == TableDataType.Command_AddRow && string.IsNullOrEmpty(chunkValue)) { return string.Empty; }

        if (!string.IsNullOrEmpty(chunkValue)) { return string.Empty; }

        if (InitialSavePending) { return string.Empty; }

        var chunk = Chunk.Get(Filename);
        if (chunk is null) {
            return "Interner Chunk-Fehler bei Editier-Prüfung.";
        }
        return chunk.IsNowEditable();
    }

    public virtual void LoadFromFile(string fileNameToLoad, string freeze) {
        if (string.IsNullOrEmpty(fileNameToLoad)) { throw DebugError("Dateiname nicht angegeben!"); }

        fileNameToLoad = fileNameToLoad.NormalizeFile();

        if (string.Equals(fileNameToLoad, Filename, StringComparison.OrdinalIgnoreCase)) { return; }
        if (!string.IsNullOrEmpty(Filename)) { throw DebugError("Geladene Dateien können nicht als neue Dateien geladen werden."); }

        var allowed = IsFileAllowedToLoad(fileNameToLoad);

        if (!allowed) {
            // Eine andere Instanz lädt diese Datei bereits (Race-Condition).
            // Diese Instanz ist ein "Ghost" — ohne Freeze/MainChunkLoadDone
            // würde WaitInitialDone 120 s hängen.
            Freeze("Datei wird bereits von einer anderen Instanz geladen");
            MainChunkLoadDone = true;
            return;
        }

        TryRecoverFromBackup(fileNameToLoad, Chunk_MainData, 120000);

        if (!FileExists(fileNameToLoad)) {
            Freeze("Datei existiert nicht");
            if (!IsDisposed && DropMessages) { Message(ErrorType.Warning, this, ImageCode.Tabelle, $"Tabelle nicht im Dateisystem vorhanden {fileNameToLoad.FileNameWithSuffix()}"); }
            return;
        }

        Filename = fileNameToLoad;
        //ReCreateWatcher();
        // Wenn ein Dateiname auf Nix gesezt wird, z.B: bei Bitmap import
        if (string.IsNullOrEmpty(Filename)) { return; }

        try {
            OnLoading();

            // Beim Laden dürfen Zell-Setzungen keine Change-Events feuern;
            // ResumeEvents löst am Ende einmalig den Sammel-Refresh aus.
            SuppressEvents();

            LoadMainData();

            BeSureToBeUpToDate(true);

            MainChunkLoadDone = true;

            ResumeEvents();

            RepairAfterParse();

            var opr = CanWriteInDirectory(fileNameToLoad.FilePath());

            if (opr.IsFailed) { Freeze(opr.FailedReason); }

            if (!string.IsNullOrEmpty(freeze)) { Freeze(freeze); }
            OnLoaded(true, true);

            CreateWatcher();

            if (!IsDisposed && DropMessages) { Message(ErrorType.Info, this, ImageCode.Tabelle, $"Laden der Tabelle {fileNameToLoad.FileNameWithoutSuffix()} abgeschlossen"); }
        } catch (Exception ex) {
            // Schlägt das Laden fehl (z.B. Netzwerk-/IO-Fehler, Parser-Exception),
            // MUSS MainChunkLoadDone trotzdem gesetzt werden — sonst hängen alle
            // WaitInitialDone-Aufrufe anderer Threads bis zum 120-s-Timeout.
            // Freeze markiert die Tabelle als unbrauchbar, IsFreezed löst WaitInitialDone zusätzlich aus.
            Message(ErrorType.Warning, this, ImageCode.Tabelle, $"Laden der Tabelle {KeyName} fehlgeschlagen: {ex.Message}");
            Freeze("Laden der Tabelle fehlgeschlagen: " + ex.Message);
            MainChunkLoadDone = true;
        }
    }

    public override void RepairAfterParse() {
        // Nicht IsInCache setzen — der Classic-Lade-Pfad führt keinen Cache-Stand.

        if (!string.IsNullOrEmpty(Filename)) {
            if (!string.Equals(KeyName, BlueBasics.Classes.Formats.SystemNameFormat.MakeValid(Filename), StringComparison.OrdinalIgnoreCase)) {
                DebugPrint("Tabellenname stimmt nicht: " + Filename);
            }
        }

        base.RepairAfterParse();
    }

    /// <summary>
    /// Lädt die Hauptdaten über den Classic-Parser.
    /// </summary>
    protected virtual bool LoadMainData() {
        var chunk = Chunk.Get(Filename);

        if (chunk is null || chunk.LoadFailed) {
            Freeze("Laden fehlgeschlagen");
            return false;
        }

        var data = chunk.LoadContent();

        if (!Parse(data, true, null)) {
            Freeze("Parsen fehlgeschlagen!");
            return false;
        }

        return true;
    }

    #endregion
}