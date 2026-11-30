// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.Globalization;
using System.IO;
using static BlueBasics.ClassesStatic.IO;

namespace BlueTable.ClassesStatic;

/// <summary>
/// Konvertiert Legacy-Tabellen (.bdb/.nbdb/.mbdb/.tblh) in das neue Tabellen-Format (.btb).
/// Zwei Phasen: erst alle Kopf-Dateien (.tblh und .mbdb sind die Multi-User-Köpfe), danach
/// die offenen Row-Chunk-Ordner der .tblh-Tabellen — verzeichnisweise: je Arbeitsordner
/// komplett, dessen Chunk-Ordner in zufälliger Reihenfolge; je Ordner lädt die Ziel-Tabelle
/// den Classic-Bestand der neuesten .tblc und der Scoped-Save schreibt ihn als echte .chk
/// des neuen Formats, danach wird nur der ältere Bestand gelöscht. Fertige Arbeitsordner
/// mit mehr als ConvertedMarkerFolderCount Unterverzeichnissen erhalten eine 0-Byte-Markierung
/// (converted.txt) und werden von künftigen Läufen komplett übersprungen. Fortsetzbar:
/// bereits konvertierte Tabellen werden erkannt, deren Original-Dateien werden entfernt,
/// sodass mehrere Läufe und mehrere Rechner sich gegenseitig ergänzen.
/// </summary>
public static class TableFileConverter {

    #region Fields

    /// <summary>
    /// Suffix der Chunk-Dateien im neuen Format.
    /// </summary>
    private const string SuffixOfChunks = "chk";

    /// <summary>
    /// Name der 0-Byte-Markierung in fertig konvertierten Arbeitsordnern.
    /// </summary>
    private const string ConvertedMarkerName = "converted.txt";

    /// <summary>
    /// Erst ab dieser Anzahl Unterverzeichnisse erhält ein fertiger Arbeitsordner
    /// die Skip-Markierung — darunter lohnt die Enumeration nicht genug.
    /// </summary>
    private const int ConvertedMarkerFolderCount = 1000;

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
    /// Konvertiert nur die Kopf-Datei einer Legacy-Tabelle ins neue Format. Solange
    /// offene Row-Chunk-Ordner existieren, bleibt das Original als Einstiegspunkt des
    /// Chunk-Laufs bestehen; ohne offene Ordner wird es mitsamt .bak-Dateien sofort
    /// gelöscht. Liefert einen Ergebnis-Text.
    /// </summary>
    /// <param name="headPath">Vollständiger Pfad der Legacy-Tabellen-Datei.</param>
    public static string ConvertTableHead(string headPath) {
        try {
            var result = ConvertHead(headPath, headPath.FileSuffix().ToLowerInvariant());

            // Ohne konvertierten Kopf keine Chunks nachziehen.
            if (result.StartsWith("Fehler", StringComparison.Ordinal)) { return result; }

            // Original nur löschen, wenn kein Row-Chunk-Ordner mehr offen ist und der
            // Ziel-Kopf existiert — sonst bleibt es dem Chunk-Lauf als Einstiegspunkt
            // erhalten.
            if (PendingChunkFolders(headPath).Count == 0 && FileExists(PathWithSuffix(headPath, TableFileNew.SuffixMainFile))) {
                result += DeleteOriginalAndBackups(headPath);
                WriteConvertedMarker(headPath);
            }

            return result;
        } catch (Exception ex) {
            return "Fehler — " + ex.Message;
        }
    }

    /// <summary>
    /// Sucht rekursiv alle Legacy-Tabellen unter dem Verzeichnis. Arbeitsordner
    /// mit converted.txt-Markierung werden weder eingelesen noch durchstiegen.
    /// </summary>
    public static List<string> FindLegacyTables(string rootDirectory) {
        List<string> result = [];

        if (!DirectoryExists(rootDirectory)) { return result; }

        var pending = new Stack<string>();
        pending.Push(rootDirectory);

        while (pending.Count > 0) {
            var directory = pending.Pop();

            // Fertig konvertierter Riesen-Arbeitsordner: weder Dateien lesen noch absteigen.
            if (HasConvertedMarker(directory)) { continue; }

            foreach (var f in GetFiles(directory)) {
                if (LegacySuffixes.Contains(f.FileSuffix(), StringComparer.OrdinalIgnoreCase)) { result.Add(f); }
            }

            foreach (var sub in GetDirectories(directory)) { pending.Push(sub); }
        }

        return [.. result.OrderBy(f => f, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>
    /// Sammelt über alle Tabellen hinweg die offenen Row-Chunk-Ordner der
    /// .tblh-Tabellen als (Tabelle, Ordner)-Paare — verzeichnisweise: Je
    /// Arbeitsordner komplett und in zufälliger Reihenfolge, die Arbeitsordner
    /// selbst laufen nacheinander durch.
    /// </summary>
    public static List<(string HeadPath, string Folder)> PendingChunkFolders(List<string> headPaths) {
        List<(string HeadPath, string Folder)> result = [];

        foreach (var headPath in headPaths) {
            foreach (var folder in PendingChunkFolders(headPath)) { result.Add((headPath, folder)); }
        }

        return result;
    }

    /// <summary>
    /// Liefert die Row-Chunk-Ordner der Tabelle, deren neueste .tblc noch nicht als
    /// .chk vorliegt, in zufälliger Reihenfolge. Nur .tblh-Tabellen besitzen
    /// Row-Chunk-Ordner — .mbdb hat keine Chunks (ihre Fragment-Dateien lädt der
    /// Kopf selbst). Mit converted.txt-Markierung wird der Ordner nicht eingelesen.
    /// </summary>
    private static List<string> PendingChunkFolders(string headPath) {
        if (!string.Equals(headPath.FileSuffix(), "tblh", StringComparison.OrdinalIgnoreCase)) { return []; }

        var workFolder = ChunkWorkFolder(headPath);

        if (!DirectoryExists(workFolder) || HasConvertedMarker(workFolder)) { return []; }

        List<string> result = [];

        foreach (var sub in GetDirectories(workFolder)) {
            var chunkId = sub.TrimEnd('\\').FileNameWithSuffix().ToLowerInvariant();

            if (Chunk.IsRowChunk(chunkId) && ChunkFilesNewestFirst(sub, SuffixOfLegacyChunks).Count > 0) { result.Add(sub.TrimEnd('\\')); }
        }

        result.Shuffle();

        return result;
    }

    /// <summary>
    /// Stellt einen Row-Chunk-Ordner komplett fertig: Die Ziel-Tabelle lädt den
    /// Classic-Bestand der neuesten .tblc und der Scoped-Save schreibt ihn als
    /// echte .chk des neuen Formats — danach wird der ältere Bestand des Ordners
    /// gelöscht, nie der jüngere. Ist danach die ganze Tabelle durch (keine
    /// offenen .tblc, Ziel-Kopf vorhanden), wird auch das Original samt
    /// .bak-Dateien gelöscht. Liefert true bei Erfolg bzw. wenn nichts zu tun ist.
    /// </summary>
    /// <param name="headPath">Vollständiger Pfad der Legacy-Tabellen-Datei.</param>
    /// <param name="folder">Der Row-Chunk-Ordner.</param>
    /// <param name="log">Nimmt Zeilen für das Fortschritts-Protokoll entgegen.</param>
    public static bool ConvertChunkFolder(string headPath, string folder, Action<string>? log) {
        var chunkId = folder.FileNameWithSuffix().ToLowerInvariant();

        // System-Ordner (_maindata, _master, …) tragen keine Row-Chunks und
        // werden nie angetastet.
        if (!Chunk.IsRowChunk(chunkId)) { return true; }

        var newest = ChunkFilesNewestFirst(folder, SuffixOfLegacyChunks).FirstOrDefault();

        if (newest is null) { return true; }

        var newestDate = DateOfFileName(newest);

        // Frische fremde Saves auslassen: Innerhalb der Edit-Sperre kann der
        // Speichernde noch weitere Änderungen nachschieben. Der Ordner bleibt offen
        // und wird vom nächsten Lauf erfasst.
        if (DateTime.UtcNow.Subtract(newestDate).TotalSeconds < TableChunk.EditLockSeconds) {
            log?.Invoke("    Chunk übersprungen: " + chunkId + " — vor weniger als " + TableChunk.EditLockSeconds.ToString1() + " s gespeichert");
            return true;
        }

        // Schon überholt? Eine .chk, die jünger ist als die neueste .tblc, enthält
        // deren Stand bereits — es genügt das Räumen des Altbestands.
        if (ChunkFilesNewestFirst(folder, SuffixOfChunks).FirstOrDefault() is { } converted
            && DateOfFileName(converted) > newestDate) {
            log?.Invoke("    Chunk bereits im neuen Format: " + chunkId);
            return FinishChunkFolder(headPath, folder, converted, log);
        }

        var target = PathWithSuffix(headPath, TableFileNew.SuffixMainFile);

        // Ohne Ziel-Kopf keine Konvertierung — die Spalten-Struktur kommt aus dem Kopf.
        if (!FileExists(target)) {
            log?.Invoke("    Chunk fehlgeschlagen: " + chunkId + " — Ziel-Kopf fehlt: " + target.FileNameWithSuffix());
            return false;
        }

        var error = ValidateClassicChunk(newest);

        if (error is not null) {
            log?.Invoke("    Chunk fehlgeschlagen: " + chunkId + "\\" + newest.FileNameWithSuffix() + " — " + error);
            return false;
        }

        error = SaveChunkAsNewFormat(target, chunkId);

        if (!string.IsNullOrEmpty(error)) {
            log?.Invoke("    Chunk fehlgeschlagen: " + chunkId + " — " + error);
            return false;
        }

        // Sicherheitsnetz: Erst wenn eine .chk jünger ist als die konvertierte
        // Quelle, ist deren Stand im neuen Format gesichert. Andernfalls wurde der
        // Chunk z. B. durch eine fremde Edit-Sperre übersprungen — nichts löschen;
        // der nächste Lauf erfasst den Ordner erneut.
        if (ChunkFilesNewestFirst(folder, SuffixOfChunks).FirstOrDefault() is not { } saved
            || DateOfFileName(saved) <= newestDate) {
            log?.Invoke("    Chunk übersprungen: " + chunkId + " — keine frischere .chk, bitte erneut laufen lassen");
            return true;
        }

        log?.Invoke("    Chunk konvertiert: " + chunkId + "\\" + saved.FileNameWithSuffix());

        return FinishChunkFolder(headPath, folder, saved, log);
    }

    /// <summary>
    /// Lädt die Ziel-Tabelle und speichert genau den einen Chunk scoped: Beim
    /// Speichern lädt die Datei-Verwaltung den Classic-Bestand der .tblc selbst
    /// und schreibt den Chunk als echte .chk des neuen Formats. Liefert null bei
    /// Erfolg, sonst die Fehlermeldung.
    /// </summary>
    /// <param name="target">Pfad der Ziel-.btb.</param>
    /// <param name="chunkId">Die Chunk-ID des Row-Chunk-Ordners.</param>
    private static string SaveChunkAsNewFormat(string target, string chunkId) {
        var saveable = new SaveableFile(target);
        TableFileNew? newTable = null;

        try {
            newTable = new TableFileNew(target.FileNameWithoutSuffix(), saveable);
            newTable.LoadFromFile(target, string.Empty);

            if (saveable.IsFreezed) { return "Laden fehlgeschlagen: " + saveable.FrozenReason; }

            saveable.ScopedSaveChunkIds = [chunkId];
            saveable.SaveRequired = true;

            try {
                var opr = newTable.Save();
                saveable.WaitDiskOperationFinished();

                if (opr.IsFailed) { return "Speichern fehlgeschlagen: " + opr.FailedReason; }
                if (saveable.IsFreezed) { return "eingefroren: " + saveable.FrozenReason; }
            } finally {
                saveable.ScopedSaveChunkIds = null;
            }

            return string.Empty;
        } catch (Exception ex) {
            return ex.Message;
        } finally {
            newTable?.Dispose();
            if (newTable is null) { saveable.Dispose(); }
        }
    }

    /// <summary>
    /// Räumt einen fertig konvertierten Row-Chunk-Ordner auf und schließt bei
    /// vollständiger Tabelle deren Original ab: alle Daten-Bestände älter oder
    /// gleich alt wie die neue .chk (.tblc, alte .chk, .chk.old, .bak) werden
    /// gelöscht. Liefert true.
    /// </summary>
    /// <param name="headPath">Vollständiger Pfad der Legacy-Tabellen-Datei.</param>
    /// <param name="folder">Der Row-Chunk-Ordner.</param>
    /// <param name="newestChk">Die neueste .chk des Ordners.</param>
    /// <param name="log">Nimmt Zeilen für das Fortschritts-Protokoll entgegen.</param>
    private static bool FinishChunkFolder(string headPath, string folder, string newestChk, Action<string>? log) {
        var removed = DeleteOtherChunkFiles(folder + "\\", newestChk.FileNameWithSuffix(), DateOfFileName(newestChk));

        if (removed > 0) { log?.Invoke("    " + removed.ToString1() + " alte Dateien gelöscht: " + folder.FileNameWithSuffix()); }

        // Letzter Ordner dieser Tabelle und der Ziel-Kopf existiert — damit ist die
        // Tabelle fertig und das Original geht mitsamt .bak-Dateien.
        if (PendingChunkFolders(headPath).Count == 0 && FileExists(PathWithSuffix(headPath, TableFileNew.SuffixMainFile))) {
            log?.Invoke("    Tabelle vollständig: " + headPath.FileNameWithSuffix() + DeleteOriginalAndBackups(headPath));
            WriteConvertedMarker(headPath);
        }

        return true;
    }

    /// <summary>
    /// Prüft eine .tblc auf Lesbarkeit, Zip-Integrität und EOF-Marker. Liefert
    /// null bei Erfolg, sonst die Fehlermeldung.
    /// </summary>
    /// <param name="tblcFile">Die Quell-.tblc-Datei.</param>
    private static string? ValidateClassicChunk(string tblcFile) {
        if (ReadAllBytes(tblcFile, 5).Value is not byte[] raw || raw.Length == 0) { return "Datei nicht lesbar."; }

        var content = raw.IsZipped() ? raw.UnzipIt() ?? [] : raw;

        return TableFile.HasValidEofMarker(content) ? null : "Unvollständig (kein EOF-Marker).";
    }

    /// <summary>
    /// Konvertiert die Kopf-Datei der Legacy-Tabelle: Legacy laden und direkt an der
    /// Ziel-.btb speichern. Nur die Head-Chunks (System-Chunks) werden geladen — die
    /// Row-Chunks bleiben außerhalb und werden beim Chunk-Lauf nachgezogen. Bei Erfolg
    /// werden die .bak-Dateien und der System-Chunk-Altbestand gelöscht; das Original
    /// entfernt der Abschluss des Chunk-Laufs. Liefert einen Ergebnis-Text.
    /// </summary>
    private static string ConvertHead(string headPath, string suffix) {
        var target = PathWithSuffix(headPath, TableFileNew.SuffixMainFile);

        if (FileExists(target)) {
            // Bereits konvertiert — die Ziel-Datei bleibt unangetastet. Damit erneute
            // Läufe sauber durchlaufen, geht nur der Altbestand: .bak-Dateien und die
            // System-Chunk-.tblc, deren Inhalt jetzt im neuen Kopf liegt.
            if (!HeadIsComplete(target)) { return "Fehler — Ziel vorhanden, aber ohne Daten-Snapshot: " + target.FileNameWithSuffix(); }

            DeleteBakFiles(headPath);
            DeleteSystemChunkFiles(headPath);

            return "OK — Kopf bereits konvertiert.";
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

            // Die überflüssigen Backup-Dateien und der System-Chunk-Altbestand
            // (dessen Inhalt jetzt im neuen Kopf liegt) gehen sofort; das Original
            // entfernt der Abschluss des Chunk-Laufs.
            DeleteBakFiles(headPath);
            DeleteSystemChunkFiles(headPath);
            return "OK — Kopf konvertiert.";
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

        // Mit Markierung ist der Arbeitsordner nachweislich fertig konvertiert.
        if (HasConvertedMarker(workFolder)) { return true; }

        foreach (var f in GetFiles(workFolder, "*", SearchOption.AllDirectories)) {
            var sfx = f.FileSuffix().ToLowerInvariant();

            if (sfx is SuffixOfSnapshots or SuffixOfChunks) { return true; }
        }

        return false;
    }

    /// <summary>
    /// Löscht den Altbestand der System-Chunk-Ordner (_maindata, _master, _vars,
    /// _uses, _rowdata): Deren Inhalt liegt nach der Kopf-Konvertierung im neuen Kopf.
    /// Mit converted.txt-Markierung ist das bereits geschehen — nicht einlesen.
    /// </summary>
    private static void DeleteSystemChunkFiles(string headPath) {
        var workFolder = ChunkWorkFolder(headPath);

        if (!DirectoryExists(workFolder) || HasConvertedMarker(workFolder)) { return; }

        foreach (var sub in GetDirectories(workFolder)) {
            var chunkId = sub.TrimEnd('\\').FileNameWithSuffix().ToLowerInvariant();

            if (Chunk.IsRowChunk(chunkId)) { continue; }

            DeleteLegacyChunkFiles(sub);
        }
    }

    /// <summary>
    /// Listet die Chunk-Dateien des Ordners mit dem angegebenen Suffix nach Datum
    /// im Dateinamen auf (neueste zuerst).
    /// </summary>
    private static List<string> ChunkFilesNewestFirst(string folder, string suffix) => [.. GetFiles(folder)
        .Where(f => string.Equals(f.FileSuffix(), suffix, StringComparison.OrdinalIgnoreCase))
        .OrderByDescending(DateOfFileName)];

    /// <summary>
    /// Löscht in einem Row-Chunk-Ordner den Bestand, der älter oder gleich alt ist
    /// wie die konvertierte Quelle: .tblc und .chk bis auf die neue Ziel-Datei sowie
    /// .chk.old- und .bak-Varianten. Alles Jüngere — frische fremde Saves oder die
    /// Ausgabe eines Parallel-Konverters — bleibt unangetastet. Liefert die Anzahl
    /// der gelöschten Dateien.
    /// </summary>
    private static int DeleteOtherChunkFiles(string folder, string keepFileName, DateTime sourceDate) {
        var deleted = 0;

        foreach (var f in GetFiles(folder)) {
            var fileName = f.FileNameWithSuffix();

            if (string.Equals(fileName, keepFileName, StringComparison.OrdinalIgnoreCase)) { continue; }

            var suffix = f.FileSuffix().ToLowerInvariant();
            var isJunk = suffix == SuffixOfBackups || fileName.EndsWith("." + SuffixOfChunks + ".old", StringComparison.OrdinalIgnoreCase);

            if (suffix != SuffixOfLegacyChunks && suffix != SuffixOfChunks && !isJunk) { continue; }

            // Nur Daten-Bestand von gleichem oder älterem Datum anfassen — alles
            // Jüngere könnte ein frischer fremder Save oder ein Parallel-Konverter sein.
            if (!isJunk && DateOfFileName(f) > sourceDate) { continue; }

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
    /// True, wenn im Verzeichnis die converted.txt-Markierung eines fertig
    /// konvertierten Arbeitsordners liegt.
    /// </summary>
    private static bool HasConvertedMarker(string folder) => FileExists(folder.TrimEnd('\\') + "\\" + ConvertedMarkerName);

    /// <summary>
    /// Schreibt die 0-Byte-Markierung converted.txt in den Arbeitsordner der
    /// fertigen Tabelle, wenn er mehr als ConvertedMarkerFolderCount
    /// Unterverzeichnisse hat — künftige Läufe überspringen den Bestand komplett.
    /// Bestmöglich: Schlägt das Schreiben fehl, wird beim nächsten Lauf erneut
    /// enumeriert.
    /// </summary>
    private static void WriteConvertedMarker(string headPath) {
        var workFolder = ChunkWorkFolder(headPath);

        if (!DirectoryExists(workFolder) || GetDirectories(workFolder).Length <= ConvertedMarkerFolderCount) { return; }

        _ = WriteAllBytes(workFolder + ConvertedMarkerName, []);
    }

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
