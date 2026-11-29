// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.Globalization;
using System.IO;
using static BlueBasics.ClassesStatic.IO;

namespace BlueTable.ClassesStatic;

/// <summary>
/// Konvertiert Legacy-Tabellen (.bdb/.nbdb/.mbdb/.tblh) in das neue Tabellen-Format (.btb).
/// Fortsetzbar: bereits konvertierte Tabellen werden erkannt, deren Original-Dateien
/// werden entfernt, sodass mehrere Läufe und mehrere Rechner sich gegenseitig ergänzen.
/// Erfolgreich konvertierte Original-Dateien, ihr Altbestand und alle .bak-Dateien werden sofort gelöscht.
/// </summary>
public static class TableFileConverter {

    #region Fields

    /// <summary>
    /// Suffix der Chunk-Dateien im neuen Format.
    /// </summary>
    private const string SuffixOfChunks = "chk";

    /// <summary>
    /// Suffix der Legacy-Row-Chunk-Dateien.
    /// </summary>
    private const string SuffixOfLegacyChunks = "tblc";

    /// <summary>
    /// Suffix der Backup-Dateien.
    /// </summary>
    private const string SuffixOfBackups = "bak";

    /// <summary>
    /// Suffix der Daten-Snapshots des neuen Formats.
    /// </summary>
    private const string SuffixOfSnapshots = "snp";

    /// <summary>
    /// Suffixe der Legacy-Tabellen-Formate.
    /// </summary>
    public static readonly string[] LegacySuffixes = ["bdb", "nbdb", "mbdb", "tblh"];

    #endregion

    #region Methods

    /// <summary>
    /// Konvertiert eine Legacy-Tabelle: zuerst die Kopf-Datei, bei .tblh danach die
    /// Row-Chunks je Ordner aus der neuesten .tblc nachziehen. Bei .tblh wird das
    /// Original erst gelöscht, wenn auch alle Chunks durch sind — die .tblh bleibt
    /// sonst als Einstiegspunkt eines erneuten Laufs verloren.
    /// Liefert einen Ergebnis-Text.
    /// </summary>
    /// <param name="headPath">Vollständiger Pfad der Legacy-Tabellen-Datei.</param>
    /// <param name="cancelRequested">Wird zwischen den Arbeitsschritten abgefragt; true bricht ab.</param>
    /// <param name="log">Nimmt Zeilen für das Fortschritts-Protokoll entgegen.</param>
    /// <param name="progress">Wird je bearbeiteter Chunk-Datei aufgerufen.</param>
    public static string ConvertTable(string headPath, Func<bool>? cancelRequested, Action<string>? log, Action? progress) {
        var suffix = headPath.FileSuffix().ToLowerInvariant();

        try {
            var headResult = ConvertHead(headPath, suffix);

            // Ohne konvertierten Kopf keine Chunks nachziehen.
            if (headResult.StartsWith("Fehler", StringComparison.Ordinal)) { return headResult; }

            if (cancelRequested?.Invoke() is true) { return headResult + " — abgebrochen, Chunks nicht nachgezogen."; }

            if (suffix != "tblh") { return headResult; }

            var (converted, complete) = ConvertRowChunks(headPath, cancelRequested, log, progress);
            var chunkResult = headResult + " — Chunks konvertiert: " + converted.ToString1();

            return complete ? chunkResult + DeleteOriginalAndBackups(headPath) : chunkResult + " — Original behalten, Chunks unvollständig.";
        } catch (Exception ex) {
            return "Fehler — " + ex.Message;
        }
    }

    /// <summary>
    /// Sucht rekursiv alle Legacy-Tabellen unter dem Verzeichnis.
    /// </summary>
    public static List<string> FindLegacyTables(string rootDirectory) => [.. GetFiles(rootDirectory, "*", SearchOption.AllDirectories)
        .Where(f => LegacySuffixes.Contains(f.FileSuffix(), StringComparer.OrdinalIgnoreCase))
        .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)];

    /// <summary>
    /// Liefert die Anzahl der bei der Konvertierung bearbeiteten Dateien einer
    /// Legacy-Tabelle: der Kopf plus je eine Datei pro Row-Chunk-Ordner mit .tblc-Bestand.
    /// </summary>
    public static int CountFiles(string headPath) {
        var count = 1;

        if (!string.Equals(headPath.FileSuffix(), "tblh", StringComparison.OrdinalIgnoreCase)) { return count; }

        var workFolder = ChunkWorkFolder(headPath);

        if (!DirectoryExists(workFolder)) { return count; }

        foreach (var sub in GetDirectories(workFolder)) {
            var chunkId = sub.TrimEnd('\\').FileNameWithSuffix().ToLowerInvariant();

            if (Chunk.IsRowChunk(chunkId) && TblcFilesNewestFirst(sub).Count > 0) { count++; }
        }

        return count;
    }

    /// <summary>
    /// Konvertiert je Row-Chunk-Ordner nur die neueste .tblc (Datum im Dateinamen),
    /// indem sie unverändert als .chk kopiert wird — die Zieltabelle wird nie geöffnet.
    /// Die Ziel-Datei erhält das aktuelle UTC-Datum und gewinnt damit beim Laden gegen
    /// allen Altbestand; dieser wird nach erfolgreicher Konvertierung gelöscht.
    /// Liefert (konvertiert, vollständig).
    /// </summary>
    /// <param name="headPath">Vollständiger Pfad der Legacy-Tabellen-Datei.</param>
    /// <param name="cancelRequested">Wird zwischen den Arbeitsschritten abgefragt; true bricht ab.</param>
    /// <param name="log">Nimmt Zeilen für das Fortschritts-Protokoll entgegen.</param>
    /// <param name="progress">Wird je bearbeiteter Chunk-Datei aufgerufen.</param>
    private static (int Converted, bool Complete) ConvertRowChunks(string headPath, Func<bool>? cancelRequested, Action<string>? log, Action? progress) {
        var workFolder = ChunkWorkFolder(headPath);

        if (!DirectoryExists(workFolder)) { return (0, true); }

        // Vorab-Durchlauf ohne Zieltabelle: offene .tblc einsammeln.
        List<(string ChunkId, string TblcFile, string Target)> pending = [];

        foreach (var sub in GetDirectories(workFolder).OrderBy(f => f, StringComparer.OrdinalIgnoreCase)) {
            if (cancelRequested?.Invoke() is true) { return (0, false); }

            var chunkId = sub.TrimEnd('\\').FileNameWithSuffix().ToLowerInvariant();
            if (!Chunk.IsRowChunk(chunkId)) { continue; }

            var newest = TblcFilesNewestFirst(sub).FirstOrDefault();

            if (newest is null) { continue; }

            pending.Add((chunkId, newest, newest.FilePath() + TargetChunkFileName(newest)));
        }

        // Nichts offen: Es bleibt beim reinen Datei-Bestand — die Zieltabelle wird
        // nie geöffnet, Zeilen-Chunks laden nicht.
        if (pending.Count == 0) { return (0, true); }

        var converted = 0;
        var complete = true;

        foreach (var (chunkId, tblcFile, target) in pending) {
            if (cancelRequested?.Invoke() is true) { complete = false; break; }

            var error = CopyOneChunk(tblcFile, target);

            if (error is null) {
                converted++;
                log?.Invoke("    Chunk konvertiert: " + chunkId + "\\" + target.FileNameWithSuffix());

                // Erfolgreich kopiert — Quelldatei und gesamten Altbestand sofort löschen.
                var removed = DeleteOtherChunkFiles(target.FilePath(), target.FileNameWithSuffix());

                if (removed > 0) { log?.Invoke("    " + removed.ToString1() + " alte Dateien gelöscht: " + chunkId); }
            } else {
                complete = false;
                log?.Invoke("    Chunk fehlgeschlagen: " + chunkId + "\\" + tblcFile.FileNameWithSuffix() + " — " + error);
            }

            progress?.Invoke();
        }

        return (converted, complete);
    }

    /// <summary>
    /// Kopiert eine einzelne .tblc unverändert als .chk in den Chunk-Ordner — die
    /// Zieltabelle wird nicht geöffnet. Der Loader erkennt den Classic-Bestand am
    /// Format und parst ihn beim Laden selbst. Liefert null bei Erfolg, sonst die
    /// Fehlermeldung.
    /// </summary>
    /// <param name="tblcFile">Die Quell-.tblc-Datei.</param>
    /// <param name="target">Ziel-Pfad der .chk-Datei (Ordner + neuer Name).</param>
    private static string? CopyOneChunk(string tblcFile, string target) {
        if (ReadAllBytes(tblcFile, 5).Value is not byte[] raw || raw.Length == 0) { return "Datei nicht lesbar."; }

        var content = raw.IsZipped() ? raw.UnzipIt() ?? [] : raw;

        if (!TableFile.HasValidEofMarker(content)) { return "Unvollständig (kein EOF-Marker)."; }

        return FileCopy(tblcFile, target, true) ? null : "Kopieren fehlgeschlagen.";
    }

    /// <summary>
    /// Konvertiert die Kopf-Datei der Legacy-Tabelle: Legacy laden und direkt an der
    /// Ziel-.btb speichern. Nur die Head-Chunks (System-Chunks) werden geladen — die
    /// Row-Chunks bleiben außerhalb und werden beim Chunk-Lauf nachgezogen. Bei Erfolg
    /// werden die .bak-Dateien gelöscht, das Original ebenfalls (bei .tblh erst nach
    /// dem Chunk-Lauf). Liefert einen Ergebnis-Text.
    /// </summary>
    private static string ConvertHead(string headPath, string suffix) {
        var target = headPath.FilePath() + headPath.FileNameWithoutSuffix() + "." + TableFileNew.SuffixMainFile;

        if (FileExists(target)) {
            // Bereits konvertiert — die Ziel-Datei bleibt unangetastet. Damit erneute
            // Läufe sauber durchlaufen, geht nur der Altbestand: Original, .bak-Dateien
            // und die System-Chunk-.tblc, deren Inhalt jetzt im neuen Kopf liegt.
            if (!HeadIsComplete(target)) { return "Fehler — Ziel vorhanden, aber ohne Daten-Snapshot: " + target.FileNameWithSuffix(); }

            DeleteBakFiles(headPath);
            DeleteSystemChunkFiles(headPath);

            return suffix == "tblh"
                ? "OK — Kopf bereits konvertiert."
                : "OK — Kopf bereits konvertiert." + DeleteOriginalAndBackups(headPath);
        }

        // Ungültige Tabellennamen kann es im neuen Format nicht geben — überspringen,
        // statt dass der Legacy-Konstruktor den Prozess mit einem Fehler-DebugPrint beendet.
        if (!Table.IsValidTableName(headPath.FileNameWithoutSuffix())) { return "übersprungen — kein gültiger Tabellenname."; }

        TableFile? legacy = null;
        TableFileNew? newTable = null;
        SaveableFile? saveable = null;

        try {
            switch (suffix) {
                case "tblh":
                    legacy = new TableChunk(headPath.FileNameWithoutSuffix());
                    break;
                case "mbdb":
                    legacy = new TableFragments(headPath.FileNameWithoutSuffix());
                    break;
                default:
                    legacy = new TableFile(headPath.FileNameWithoutSuffix());
                    break;
            }

            legacy.LoadFromFile(headPath, string.Empty);

            if (legacy.IsFreezed) { return "Fehler — Laden fehlgeschlagen: " + legacy.FreezedReason; }

            // Bei .tblh sind die Chunk-Ordner autoritativ — geladene Zeilen dieser Ordner
            // (z. B. aus _rowdata) würden dort doppelt stehen.
            if (legacy is TableChunk tc) { RemoveRowsOfConvertedFolders(tc, headPath); }

            saveable = new SaveableFile(target);

            // loadRows false: Beim Konvertieren nur die Head-Chunks laden — die
            // Row-Chunks zieht der Chunk-Lauf einzeln nach.
            newTable = new TableFileNew(target, legacy, saveable, false);

            // Der Kopf-Save schreibt ausschließlich die Ordner der übernommenen
            // Zeilen — auch wenn das keine sind. Ohne den Scope läuft der Save
            // durch sämtliche (Legacy-)Chunk-Ordner des Arbeitsverzeichnisses.
            saveable.ScopedSaveChunkIds = [.. saveable.KnownChunkIds()];

            saveable.SaveRequired = true;

            try {
                // Kopf und Erstanlage-Snapshot entstehen atomar im Save — ein Abbruch
                // hinterlässt keinen Kopf-Stub ohne Daten-Snapshot.
                var opr = newTable.Save();
                saveable.WaitDiskOperationFinished();

                if (opr.IsFailed) { return "Fehler — Speichern fehlgeschlagen: " + opr.FailedReason; }
                if (saveable.IsFreezed) { return "Fehler — eingefroren: " + saveable.FrozenReason; }
                if (saveable.SaveRequired) { return "Fehler — Speichern unvollständig."; }
            } finally {
                saveable.ScopedSaveChunkIds = null;
            }

            if (suffix == "tblh") {
                // Die .tblh bleibt als Einstiegspunkt eines erneuten Laufs bestehen;
                // die überflüssigen Backup-Dateien und der System-Chunk-Altbestand
                // (dessen Inhalt jetzt im neuen Kopf liegt) gehen trotzdem sofort.
                DeleteBakFiles(headPath);
                DeleteSystemChunkFiles(headPath);
                return "OK — Kopf konvertiert.";
            }

            // Erfolgreich konvertiert — Original und Backup-Dateien löschen.
            return "OK — Kopf konvertiert." + DeleteOriginalAndBackups(headPath);
        } finally {
            newTable?.Dispose();
            if (newTable is null) { saveable?.Dispose(); }
            legacy?.Dispose();
        }
    }

    /// <summary>
    /// Entfernt geladene Zeilen, deren Chunk-Id auf einen bereits vorhandenen Row-Chunk-Ordner
    /// trifft — deren Inhalt liegt in den dortigen .chk-Dateien.
    /// </summary>
    private static void RemoveRowsOfConvertedFolders(TableChunk legacy, string headPath) {
        var workFolder = ChunkWorkFolder(headPath);

        if (!DirectoryExists(workFolder)) { return; }

        var chunkType = legacy.Column.ChunkValueColumn?.Value_for_Chunk ?? ChunkType.None;

        List<string> remove = [];

        foreach (var row in legacy.Row) {
            var chunkId = TableChunk.ChunkValueToId(chunkType, row.ChunkValue);

            // Nur Zeilen echter Row-Chunk-Ordner entfernen — deren Inhalt konvertiert
            // der Chunk-Lauf einzeln. Zeilen der System-Ordner (z. B. _rowdata bei
            // Tabellen ohne Chunk-Spalte) bleiben stehen und wandern mit dem
            // Kopf-Save ins neue Format.
            if (Chunk.IsRowChunk(chunkId) && DirectoryExists(workFolder + chunkId + "\\")) { remove.Add(row.KeyName); }
        }

        foreach (var key in remove) { _ = legacy.Row.Remove(key); }
    }

    /// <summary>
    /// True, wenn neben der Ziel-Datei Daten-Snapshots, Journale oder Chunks liegen —
    /// der Kopf wurde also vollständig konvertiert, nicht nur der Stub geschrieben.
    /// </summary>
    private static bool HeadIsComplete(string targetPath) {
        var workFolder = ChunkWorkFolder(targetPath);

        if (!DirectoryExists(workFolder)) { return false; }

        foreach (var f in GetFiles(workFolder, "*", SearchOption.AllDirectories)) {
            var sfx = f.FileSuffix().ToLowerInvariant();

            if (sfx is SuffixOfSnapshots or SuffixOfChunks) { return true; }
        }

        return false;
    }

    /// <summary>
    /// Löscht den Altbestand der System-Chunk-Ordner (_maindata, _master, _vars,
    /// _uses, _rowdata): Deren Inhalt liegt nach der Kopf-Konvertierung im neuen Kopf.
    /// </summary>
    private static void DeleteSystemChunkFiles(string headPath) {
        var workFolder = ChunkWorkFolder(headPath);

        if (!DirectoryExists(workFolder)) { return; }

        foreach (var sub in GetDirectories(workFolder)) {
            var chunkId = sub.TrimEnd('\\').FileNameWithSuffix().ToLowerInvariant();

            if (Chunk.IsRowChunk(chunkId)) { continue; }

            DeleteLegacyChunkFiles(sub);
        }
    }

    /// <summary>
    /// Listet die .tblc-Dateien des Ordners nach Datum im Dateinamen auf (neueste zuerst).
    /// </summary>
    private static List<string> TblcFilesNewestFirst(string folder) => [.. GetFiles(folder)
        .Where(f => string.Equals(f.FileSuffix(), SuffixOfLegacyChunks, StringComparison.OrdinalIgnoreCase))
        .OrderByDescending(DateOfFileName)];

    /// <summary>
    /// Datei-Name der Ziel-.chk: der Zeitstempel der Quelle wird durch das aktuelle
    /// UTC-Datum ersetzt, der Rest des Namens (Benutzer-Hash) bleibt — so gewinnt
    /// die konvertierte Datei beim Laden gegen jeden Altbestand.
    /// </summary>
    private static string TargetChunkFileName(string tblcFile) {
        var stamp = DateTime.UtcNow.ToString("yyyy-MM-dd-HH-mm-ss-fff", CultureInfo.InvariantCulture);
        var baseName = tblcFile.FileNameWithoutSuffix();

        return DateOfFileName(tblcFile) == DateTime.MinValue
            ? stamp + "_" + baseName + "." + SuffixOfChunks
            : stamp + baseName[23..] + "." + SuffixOfChunks;
    }

    /// <summary>
    /// Löscht in einem Row-Chunk-Ordner den gesamten Altbestand: alle .tblc, alle
    /// .chk außer der neuen Ziel-Datei sowie .chk.old- und .bak-Varianten.
    /// Liefert die Anzahl der gelöschten Dateien.
    /// </summary>
    private static int DeleteOtherChunkFiles(string folder, string keepFileName) {
        var deleted = 0;

        foreach (var f in GetFiles(folder)) {
            var fileName = f.FileNameWithSuffix();

            if (string.Equals(fileName, keepFileName, StringComparison.OrdinalIgnoreCase)) { continue; }

            var suffix = f.FileSuffix().ToLowerInvariant();

            if (suffix != SuffixOfLegacyChunks && suffix != SuffixOfChunks && suffix != SuffixOfBackups
                && !fileName.EndsWith("." + SuffixOfChunks + ".old", StringComparison.OrdinalIgnoreCase)) { continue; }

            if (DeleteFile(f, 10)) { deleted++; }
        }

        return deleted;
    }

    /// <summary>
    /// Löscht den Altbestand eines System-Chunk-Ordners: alle .tblc, beiseitegelegte
    /// .chk.old und alle .bak-Varianten. Die aktuellen .chk bleiben stehen.
    /// </summary>
    private static void DeleteLegacyChunkFiles(string folder) {
        foreach (var f in GetFiles(folder)) {
            var suffix = f.FileSuffix().ToLowerInvariant();

            if (suffix != SuffixOfLegacyChunks && suffix != SuffixOfBackups
                && !f.FileNameWithSuffix().EndsWith("." + SuffixOfChunks + ".old", StringComparison.OrdinalIgnoreCase)) { continue; }

            _ = DeleteFile(f, 10);
        }
    }

    /// <summary>
    /// UTC-Datum aus einem Chunk-Dateinamen (yyyy-MM-dd-HH-mm-ss-fff_...);
    /// DateTime.MinValue bei ungültigem Namen.
    /// </summary>
    private static DateTime DateOfFileName(string filePath) {
        var fileName = filePath.FileNameWithoutSuffix();

        if (fileName.Length < 23) { return DateTime.MinValue; }

        return DateTime.TryParseExact(fileName[..23], "yyyy-MM-dd-HH-mm-ss-fff", CultureInfo.InvariantCulture, DateTimeStyles.None, out var result)
            ? DateTime.SpecifyKind(result, DateTimeKind.Utc)
            : DateTime.MinValue;
    }

    /// <summary>
    /// Arbeitsordner einer Tabelle: [Verzeichnis]\[Name]\
    /// </summary>
    private static string ChunkWorkFolder(string headPath) => headPath.FilePath() + headPath.FileNameWithoutSuffix() + "\\";

    /// <summary>
    /// Löscht die erfolgreich konvertierte Original-Datei samt ihren .bak-Varianten
    /// bestmöglich und liefert den passenden Ergebnis-Zusatztext.
    /// </summary>
    private static string DeleteOriginalAndBackups(string originalPath) {
        var ok = DeleteFile(originalPath, 10);
        DeleteBakFiles(originalPath);
        return ok
            ? " — Original gelöscht."
            : " — Original nicht gelöscht: " + originalPath.FileNameWithSuffix();
    }

    /// <summary>
    /// Löscht die .bak-Varianten einer Datei: Name.suffix.bak und Name.bak.
    /// </summary>
    private static void DeleteBakFiles(string originalPath) {
        _ = DeleteFile(BackupName(originalPath), 10);
        _ = DeleteFile(PathWithSuffix(originalPath, SuffixOfBackups), 10);
    }

    /// <summary>
    /// Ersetzt das Suffix des Pfades; Verzeichnis und Basisname bleiben unverändert.
    /// </summary>
    private static string PathWithSuffix(string path, string suffix) => path.FilePath() + path.FileNameWithoutSuffix() + "." + suffix;

    #endregion
}
