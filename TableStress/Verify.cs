// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace TableStress;

/// <summary>
/// Prüft Verzeichnis, Chunks, Historie und Speicher-Rundtrip einer Fragment-Tabelle.
/// Exitcodes: 0 = sauber, 1 = Fehler oder Warnung, 2 = falsche Argumente, 3 = abgebrochen.
/// </summary>
public static class Verify {

    #region Fields

    private static readonly UTF8Encoding Utf8Bom = new(true);

    private static StreamWriter? _report;

    private static int _fehler;

    private static int _warnungen;

    private static int _meldungCount;

    /// <summary>
    /// Suffixe der Kopf-Snapshots: neues Format (.snp) und Legacy (.tbls).
    /// </summary>
    private static readonly string[] SnapshotSuffixe = ["snp", "tbls"];

    /// <summary>
    /// Suffixe der Kopf-Journale: neues Format (.frg) und Legacy (.tblf).
    /// </summary>
    private static readonly string[] JournalSuffixe = ["frg", "tblf"];

    /// <summary>
    /// Suffixe der Chunk-Dateien: neues Format (.chk) und Legacy (.tblc).
    /// </summary>
    private static readonly string[] ChunkSuffixe = ["chk", "tblc"];

    #endregion

    #region Methods

    private static void DumpSchreiben(Table tbl, string dumpPath) {
        var columns = tbl.Column.Where(c => c is { IsDisposed: false }).ToList();

        using var w = new StreamWriter(dumpPath, false, Utf8Bom);
        w.WriteLine($"#TABELLE|{tbl.KeyName}");
        w.WriteLine($"#ZEIT|{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}");
        w.WriteLine($"#ZEILEN|{tbl.Row.Count}");

        foreach (var row in tbl.Row) {
            foreach (var c in columns) {
                var v = row.CellGetString(c).Replace('|', '/');
                w.WriteLine($"{row.KeyName}|{row.ChunkValue.Replace('|', '/')}|{c.KeyName}|{v}");
            }
        }

        Write("DUMP", dumpPath);
    }

    private static void Fehler(string detail) {
        Interlocked.Increment(ref _fehler);
        Write("FEHLER", detail);
    }

    /// <summary>
    /// Identifiziert einen Meta-Satz unabhängig von seiner Tiefe im Snapshot.
    /// </summary>
    private static string Fingerprint(FragmentRecord r) =>
        $"{r.DateTimeUtc.Ticks}|{r.User.Length}:{r.User}|{r.Comment.Length}:{r.Comment}|{r.ValueId}|{(int)r.DataType}|{Convert.ToBase64String(r.ByteContent)}";

    /// <summary>
    /// Liest die Historie und bei aktuellen Chunks die gespeicherten Zeilenschlüssel im selben Durchlauf.
    /// </summary>
    private static HashSet<string> UndoFingerprints(string file, byte[] content, bool journal, HashSet<string>? keys) {
        var result = new HashSet<string>(StringComparer.Ordinal);
        using var ms = new MemoryStream(content, 0, content.Length, false, true);
        var benutzer = string.Empty;

        while (FragmentRecord.TryReadNext(ms, null) is { } r) {
            if (journal && r.TagType == FragmentTagType.FileSaveUser) { benutzer = r.StringContent; }
            if (keys is not null && r is { Depth: 2, TagType: FragmentTagType.ItemAdd } &&
                (r.DataType != FragmentDataType.KeyNameType || r.KeyNameContent.Length == 0 || !keys.Add(r.KeyNameContent))) {
                Fehler($"Ungültiger oder doppelter Zeilenschlüssel in {file} bei Byte {ms.Position}");
            }
            if (r.HasMeta) {
                result.Add(Fingerprint(benutzer.Length > 0 && r.User != benutzer ? r.WithUser(benutzer) : r));
            }
        }

        if (ms.Position != ms.Length) { Fehler($"Ungültiger Fragment-Satz ab Byte {ms.Position}: {file}"); }
        return result;
    }

    /// <summary>
    /// Erfasst Warnungen und Fehler im Prüfbericht.
    /// </summary>
    private static void OnDevelopMessage(ErrorType type, object? reference, ImageCode symbol, string message) {
        _ = reference;
        _ = symbol;
        if (!StressProtocol.IstProblem(type, message)) { return; }

        if (_report is not { } report) { return; }
        lock (report) {
            if (!ReferenceEquals(report, _report)) { return; }
            Interlocked.Increment(ref _meldungCount);
            if (type == ErrorType.Warning) { Warnung("MELDUNG: " + message); } else { Fehler("MELDUNG: " + message); }
        }
    }

    private static DateTime? ParseChunkFileDate(string filePath) {
        var n = filePath.FileNameWithoutSuffix();
        if (n.Length < 23) { return null; }

        return DateTime.TryParseExact(n[..23], "yyyy-MM-dd-HH-mm-ss-fff", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? DateTime.SpecifyKind(d, DateTimeKind.Utc)
            : null;
    }

    /// <summary>
    /// Prüft alle Meta-Sätze der Historie gegen Kopf-Snapshots, Journale und Legacy-Chunks.
    /// </summary>
    private static void PruefeUndos(Table tbl, string phase, HashSet<string> aufPlatte) {
        var fehlt = 0;
        var eintraege = 0;
        var gefunden = 0;
        foreach (var satz in tbl.Undos) {
            if (satz.Depth == 0) { eintraege++; }
            if (!satz.HasMeta) { continue; }
            if (aufPlatte.Contains(Fingerprint(satz))) {
                gefunden++;
                continue;
            }

            fehlt++;
            if (fehlt <= 10) {
                Write("UNDO-FEHLT", $"Phase={phase} Eintrag={eintraege} Typ={satz.ValueId} User={satz.User} Zeit={satz.DateTimeUtc:O} Kommentar={satz.Comment}");
            }
        }

        if (fehlt > 0) { Fehler($"Phase={phase}: {fehlt} Undo-Meta-Sätze fehlen auf der Festplatte"); }
        Write("UNDO", $"Phase={phase} Einträge={eintraege} Sätze={tbl.Undos.Count} Gefunden={gefunden} Fehlt={fehlt}");
    }

    /// <summary>
    /// Prüft Kopf-Datei, Arbeitsverzeichnis, Ordner-Namen und alle Fragment-Dateien
    /// auf gültige Namen, Zeitstempel und sauberen Abschluss (EOF-Marker).
    /// </summary>
    private static void PruefeVerzeichnis(Table tbl, string phase, Dictionary<string, (HashSet<string> Meta, HashSet<string>? Keys)> festeDateien) {
        // Nur weiterhin vorhandene Dateien zählen. Snapshots und Chunks sind write-once, Journale veränderlich.
        var aufPlatte = new HashSet<string>(StringComparer.Ordinal);
        var datei = tbl.Filename;
        if (datei is not { Length: > 0 }) { Fehler("Kein Dateiname"); return; }

        if (!IO.FileExists(datei)) {
            Fehler("Kopf-Datei fehlt: " + datei);
        } else if (!SaveableFile.HasValidHead(datei)) {
            Fehler("Kopf-Datei ohne gültigen Layout-Kopf: " + datei);
        } else {
            Write("LAYOUT", $"Phase={phase} OK");
        }

        var basis = datei.FilePath() + datei.FileNameWithoutSuffix() + "\\";
        if (!Directory.Exists(basis)) { Fehler("Arbeitsverzeichnis fehlt: " + basis); return; }

        var systemOrdner = 0;
        var datenOrdner = 0;
        var dateiGesamt = 0;
        List<string> leereDatenOrdner = [];
        var chunkDateien = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var chunkKeys = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

        // Nur bei Legacy-Sitzungs-Journalen muss ein vorhandener _maindata-Ordner Inhalt tragen.
        var legacyChunksGesehen = false;
        string? leereHauptdaten = null;

        foreach (var dir in Directory.GetDirectories(basis)) {
            var name = dir.TrimEnd(Path.DirectorySeparatorChar).FileNameWithSuffix();

            // Der _Head-Ordner trägt die Kopf-Snapshots und -Journale und wird
            // unten gesondert geprüft — kein Chunk-Ordner.
            if (name.Equals("_Head", StringComparison.OrdinalIgnoreCase)) { continue; }

            var files = Directory.GetFiles(dir, "*", SearchOption.TopDirectoryOnly);

            if (name.Length > 0 && name[0] == '_') {
                systemOrdner++;
            } else {
                datenOrdner++;

                if (!name.Equals(name.ToLowerInvariant(), StringComparison.Ordinal)) { Fehler($"Chunk-Ordner nicht lowercase: {name}"); }
                if (name.Length > 12) { Fehler($"Chunk-Ordner länger als 12 Zeichen: {name}"); }
            }

            // Leere System-Ordner sind zulässig. Daten-Ordner können noch auf die Bereinigung warten.
            if (files.Length == 0 && name.Equals("_maindata", StringComparison.OrdinalIgnoreCase)) {
                leereHauptdaten = dir;
            } else if (files.Length == 0 && !name.StartsWith('_')) {
                leereDatenOrdner.Add(name);
            }

            var anzahl = 0;
            string? aktuell = null;
            foreach (var pfad in files) {
                if (pfad.EndsWith(".chk", StringComparison.OrdinalIgnoreCase) && StringComparer.OrdinalIgnoreCase.Compare(pfad, aktuell) > 0) { aktuell = pfad; }
            }
            foreach (var f in files) {
                dateiGesamt++;
                var suffix = f.FileSuffix().ToLowerInvariant();
                if (!ChunkSuffixe.Contains(suffix)) {
                    Fehler($"Unerwartete Datei im Chunk-Ordner: {f}");
                    continue;
                }

                anzahl++;
                if (suffix == "tblc") { legacyChunksGesehen = true; }

                if (ParseChunkFileDate(f) is null) { Fehler($"Dateiname ohne gültigen Zeitstempel: {f}"); }

                if (festeDateien.TryGetValue(f, out var gespeichert) && (f != aktuell || gespeichert.Keys is not null)) {
                    aufPlatte.UnionWith(gespeichert.Meta);
                    if (f == aktuell && gespeichert.Keys is { } aktuelleKeys) { chunkKeys[name] = aktuelleKeys; }
                    continue;
                }

                if (IO.ReadAllBytes(f, 5).Value is not byte[] raw || raw.Length == 0) {
                    Fehler($"Datei nicht lesbar: {f}");
                    continue;
                }

                var content = raw.IsZipped() ? raw.UnzipIt() : raw;

                // Legacy-Chunks sind Sitzungs-Journale ohne EOF. Die Union aller Dateien bildet den Bestand.
                if (content is not { Length: > 0 }) {
                    Fehler($"Inhalt leer: {f}");
                    continue;
                }
                if (suffix != "tblc" && !FragmentRecord.HasValidEofMarker(content)) {
                    Fehler($"Inhalt unvollständig (kein EOF-Marker): {f}");
                    continue;
                }

                var keys = f == aktuell ? new HashSet<string>(StringComparer.OrdinalIgnoreCase) : null;
                var meta = UndoFingerprints(f, content, false, keys);
                if (keys is not null) { chunkKeys[name] = keys; }
                festeDateien[f] = (meta, keys);
                aufPlatte.UnionWith(meta);
            }

            chunkDateien[name] = anzahl;
        }

        if (leereHauptdaten is not null) {
            if (legacyChunksGesehen) {
                Fehler($"Haupt-Chunk-Ordner leer: {leereHauptdaten}");
            } else {
                Warnung($"Leerer Legacy-Ordner _maindata ohne Legacy-Dateien (Konvertierungs-Relikt): {leereHauptdaten}");
            }
        }

        // Reorganize bereinigt verwaiste Marker. Die Sammelzeile hält den Bericht kompakt.
        if (leereDatenOrdner.Count > 0) {
            var beispiele = string.Join(",", [.. leereDatenOrdner.OrderBy(n => n, StringComparer.Ordinal).Take(5)]);
            Warnung($"Leere Daten-Ordner={leereDatenOrdner.Count} (Marker/Nachläufer, Aufräumarbeit durch Reorganize) Beispiele={beispiele}");
        }

        // Kopf-Dateien werden ebenso auf Name und Abschluss geprüft: Neue Snapshots
        // und Journale (.snp/.frg) liegen im _Head-Ordner, Legacy-Stände (.tbls/.tblf)
        // direkt im Arbeitsverzeichnis. Das eigene offene Journal hat noch keinen EOF-Marker.
        var eigenesJournalMuster = "_" + Generic.UserName + "-";
        var headOrdner = basis + "_Head\\";
        var kopfDateien = (Directory.Exists(headOrdner)
            ? Directory.GetFiles(headOrdner, "*", SearchOption.TopDirectoryOnly)
            : []).ToList();
        var loseDateien = Directory.GetFiles(basis, "*", SearchOption.TopDirectoryOnly);
        kopfDateien.AddRange(loseDateien);
        var kopfNeu = 0;
        var kopfLegacy = 0;

        foreach (var f in kopfDateien) {
            var suffix = f.FileSuffix().ToLowerInvariant();

            if (SnapshotSuffixe.Contains(suffix) || JournalSuffixe.Contains(suffix)) {
                var istSnapshot = SnapshotSuffixe.Contains(suffix);
                var istNeu = suffix is "snp" or "frg";

                if (istNeu) { kopfNeu++; } else { kopfLegacy++; }

                // Snapshots tragen den Zeitstempel; Journal-Dateien sind
                // benutzerbezogen benannt und werden nur auf Abschluss geprüft.
                if (istSnapshot && ParseChunkFileDate(f) is null) { Fehler($"Snapshot-Name ohne gültigen Zeitstempel: {f}"); }

                if (istSnapshot && festeDateien.TryGetValue(f, out var gespeichert)) {
                    aufPlatte.UnionWith(gespeichert.Meta);
                    continue;
                }

                if (IO.ReadAllBytes(f, 5).Value is not byte[] rawF || rawF.Length == 0) {
                    Fehler($"Datei nicht lesbar: {f}");
                    continue;
                }

                var contentF = rawF.IsZipped() ? rawF.UnzipIt() : rawF;
                if (contentF is not { Length: > 0 }) {
                    Fehler($"Inhalt leer: {f}");
                    continue;
                }
                if (!FragmentRecord.HasValidEofMarker(contentF)) {
                    // Nach einem Absturz kann das Journal trotz fehlendem EOF noch lesbar sein.
                    if (istSnapshot) {
                        Fehler($"Snapshot unvollständig (kein EOF-Marker): {f}");
                    } else if (!f.FileNameWithoutSuffix().StartsWith(eigenesJournalMuster, StringComparison.OrdinalIgnoreCase)) {
                        Warnung($"Journal ohne EOF-Marker (Sitzung nicht sauber beendet): {f}");
                    }
                }

                var meta = UndoFingerprints(f, contentF, !istSnapshot, null);
                if (istSnapshot) { festeDateien.Add(f, (meta, null)); }
                aufPlatte.UnionWith(meta);
                continue;
            }

            Warnung("Unerwartete Datei im Arbeitsverzeichnis: " + f);
        }

        Write("VERZEICHNIS", $"Phase={phase} SystemOrdner={systemOrdner} DatenOrdner={datenOrdner} LeereDatenOrdner={leereDatenOrdner.Count} Dateien={dateiGesamt + kopfDateien.Count} KopfNeu={kopfNeu} KopfLegacy={kopfLegacy} Basis={basis}");
        if (phase != "NACH-SPEICHERN") { PruefeZeilenZuChunks(tbl, chunkDateien, chunkKeys); }
        PruefeUndos(tbl, phase, aufPlatte);
    }

    /// <summary>
    /// Prüft die Verteilung der Zeilen auf die Datenordner. Bei Chunk-Tabellen gehört der leere Wert zu "_".
    /// </summary>
    private static void PruefeZeilenZuChunks(Table tbl, Dictionary<string, int> chunkDateien, Dictionary<string, HashSet<string>> chunkKeys) {
        var chunkSpalte = tbl.Column.ChunkValueColumn;

        if (tbl.IsChunked != (chunkSpalte is { IsDisposed: false })) {
            Fehler($"Inkonsistenter Chunk-Modus: IsChunked={tbl.IsChunked} Spalte={chunkSpalte?.KeyName}");
        }

        if (chunkSpalte is { IsDisposed: false } cvc) {
            List<ColumnItem> saveOrder = [.. tbl.Column.ViewZeroOrder];
            Write("CHUNK-INFO", $"ChunkValueColumn={cvc.KeyName} SaveContent={cvc.SaveContent} ValueForChunk={cvc.Value_for_Chunk} SaveOrder={(saveOrder.Exists(c => c.KeyName.Equals(cvc.KeyName, StringComparison.OrdinalIgnoreCase)) ? "enthalten" : "FEHLT")}");
        }

        foreach (var row in tbl.Row.Take(5)) {
            Write("ZEILE", $"Key={row.KeyName} ChunkValue='{row.ChunkValue}' → {row.ChunkId()}");
        }

        Write("CHUNK-IDS", $"Bekannt={string.Join(",", tbl.KnownChunkIds())}");

        var ohneOrdner = 0;
        var kopfZeilen = 0;
        List<string> verteilung = [];

        // Pro Chunk die Zeilen- und Dateizahl aus der Verzeichnisprüfung verwenden (-1 = Ordner fehlt).
        if (tbl.IsChunked) {
            // Auch leere Quell-Chunks prüfen. Ein Journal kann einen veralteten Dateistand beim Laden verdecken.
            foreach (var (id, keys) in chunkKeys) {
                foreach (var key in keys) {
                    var row = tbl.Row.GetByKey(key);
                    if (row is not { IsDisposed: false } || !string.Equals(row.ChunkId(), id, StringComparison.OrdinalIgnoreCase)) {
                        Fehler($"Chunk '{id}' enthält veraltete Zeile {key}, aktueller Chunk={row?.ChunkId() ?? "entfernt"}");
                    }
                }
            }
            // Für die Statistik genügen je Chunk die Anzahl und ein Beispielschlüssel.
            var bestand = new Dictionary<string, (int Anzahl, string Beispiel)>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in tbl.Row) {
                var id = row.ChunkId();
                if (chunkKeys.TryGetValue(id, out var keys) && !keys.Contains(row.KeyName)) {
                    Fehler($"Zeile {row.KeyName} fehlt im aktuellen Chunk '{id}'.");
                }
                bestand[id] = bestand.TryGetValue(id, out var bisher)
                    ? (bisher.Anzahl + 1, bisher.Beispiel)
                    : (1, row.KeyName);
            }
            foreach (var id in bestand.Keys.Order(StringComparer.Ordinal)) {
                var dateien = chunkDateien.GetValueOrDefault(id, -1);
                var (anzahl, beispiel) = bestand[id];
                verteilung.Add($"{id}={anzahl}/{dateien}");
                if (dateien > 0) { continue; }

                ohneOrdner += anzahl;
                var ursache = dateien < 0 ? "Ordner fehlt" : "keine Chunk-Dateien";
                Fehler($"Chunk '{id}': {ursache}, Zeilen={anzahl}, Beispiel={beispiel}");
            }
        } else {
            // Ohne Chunk-Spalte liegen alle Zeilen im Kopf.
            kopfZeilen = tbl.Row.Count;
            verteilung.Add($"Kopf={kopfZeilen}");
        }

        Write("CHUNKS", $"Zeilen={tbl.Row.Count} KopfZeilen={kopfZeilen} OhneChunkDateien={ohneOrdner}");
        Write("CHUNK-VERTEILUNG", string.Join(" ", verteilung));
    }

    /// <summary>
    /// Schreibt den Prüfbericht auch bei einem vorzeitigen Abbruch.
    /// </summary>
    public static int Run(string tablePath, string? dumpPath) {
        _fehler = 0;
        _warnungen = 0;
        _meldungCount = 0;

        try {
            // Der Bericht muss auch bei einem ungültigen Tabellenpfad verfügbar sein.
            var reportPath = Path.Combine(Program.StressOrdner(), $"VERIFY-{DateTime.Now:HH-mm-ss-fff}-{Environment.ProcessId}.txt");
            using var report = new StreamWriter(reportPath, false, Utf8Bom) { AutoFlush = true };
            _report = report;
            var abgebrochen = false;
            var einstellungen = (Generic.UserName, Generic.UserGroup, Develop.AllReadOnly, RowCollection.AllowProcessingAborts);

            try {
                Write("START", $"Tabelle={tablePath} PID={Environment.ProcessId}");
                Develop.StartService();
                // Der CLI-Modus verhindert Masteranspruch, automatische Komplettierung und Journalbereinigung.
                Generic.UserName = "VERIFY";
                Generic.UserGroup = Constants.Cli;
                RowCollection.AllowProcessingAborts = false;
                Develop.MessageDG += OnDevelopMessage;

                // Table.Get benötigt einen absoluten Pfad. Nur ein geprüfter Stand darf geschrieben werden.
                if (einstellungen.AllReadOnly) {
                    Fehler("Der globale Schreibschutz verhindert den Speicher-Rundtrip.");
                } else {
                    Develop.AllReadOnly = true;
                    PruefeRundtrip(Path.GetFullPath(tablePath.Trim()), dumpPath);
                }
            } catch (Exception ex) {
                abgebrochen = true;
                Fehler($"Fatal Typ={ex.GetType().Name} Meldung={ex.Message} Aufrufstack={ex.StackTrace}");
            } finally {
                Develop.MessageDG -= OnDevelopMessage;
                (Generic.UserName, Generic.UserGroup, Develop.AllReadOnly, RowCollection.AllowProcessingAborts) = einstellungen;
                lock (report) {
                    Write("ENDE", $"FEHLER={_fehler} WARNUNGEN={_warnungen} MELDUNGEN={_meldungCount} Bericht={reportPath}");
                    _report = null;
                }
            }

            if (abgebrochen) { return 3; }
            return _fehler == 0 && _warnungen == 0 ? 0 : 1;
        } catch (Exception ex) {
            _report = null;
            Fehler($"Prüfbericht fehlgeschlagen: {ex.GetType().Name} {ex.Message}");
            return 3;
        }
    }

    private static bool LadeDaten(Table tbl, string phase) {
        if (tbl.ReadOnly || tbl.IsFreezed || !tbl.MainLoadDone) {
            Fehler($"Phase={phase} Ungültiger Ladestand: ReadOnly={tbl.ReadOnly} MainLoadDone={tbl.MainLoadDone} Freeze={tbl.FreezedReason}");
            return false;
        }

        if (!Program.BeSureUpToDateMitWiederholung(tbl, 30)) {
            Fehler($"Phase={phase} Tabelle {tbl.KeyName} konnte nicht aktualisiert werden");
            return false;
        }

        tbl.WaitDiskOperationFinished();
        if (!tbl.LoadTableRows(false, -1)) {
            Fehler($"Phase={phase} LoadTableRows fehlgeschlagen");
            return false;
        }

        tbl.WaitDiskOperationFinished();
        Write("DATENLADEN", $"Phase={phase} Zeilen={tbl.Row.Count} Spalten={tbl.Column.Count}");
        if (tbl.Column.Count == 0) { Fehler($"Phase={phase} Tabelle hat keine Spalten"); }
        if (tbl.IsFreezed) { Fehler($"Phase={phase} Tabelle eingefroren: {tbl.FreezedReason}"); }
        if (tbl.ReadOnly) { Fehler($"Phase={phase} Tabelle schreibgeschützt"); }
        return _fehler == 0;
    }

    /// <summary>
    /// Prüft den Speicherstand vor und nach dem Neuladen.
    /// </summary>
    private static void PruefeRundtrip(string tablePath, string? dumpPath) {
        List<ZeilenStand> snap1;
        HashSet<string> spalten1;
        Dictionary<string, string> skripte1;
        FragmentRecord[] historie;
        var festeDateien = new Dictionary<string, (HashSet<string> Meta, HashSet<string>? Keys)>(StringComparer.OrdinalIgnoreCase);

        using (var tbl = Table.Get(tablePath)) {
            if (tbl is not { IsDisposed: false }) {
                Fehler($"Tabelle nicht ladbar: {tablePath}");
                return;
            }

            // Ein unvollständiger Stand darf keine vorhandenen Daten überdecken.
            if (!LadeDaten(tbl, "LADEN")) { return; }
            PruefeVerzeichnis(tbl, "LADEN", festeDateien);
            if (_fehler > 0 || _warnungen > 0) { return; }

            snap1 = Snapshot(tbl, out spalten1, out skripte1);
            if (_fehler > 0 || _warnungen > 0) { return; }
            historie = [.. tbl.Undos];

            // Nur für die Schreibprüfung und den vollständigen Speichervorgang freigeben.
            try {
                Develop.AllReadOnly = false;
                if (tbl.IsGenericEditable(false) is { Length: > 0 } grund) {
                    Fehler("Speichern nicht möglich: " + grund);
                    return;
                }

                var opr = tbl.Save();
                tbl.WaitDiskOperationFinished();
                if (opr.IsFailed) { Fehler("Speichern fehlgeschlagen: " + opr.FailedReason); }
            } finally {
                Develop.AllReadOnly = true;
            }

            if (tbl.IsFreezed) { Fehler("Speichern eingefroren: " + tbl.FreezedReason); }
            if (tbl.ReadOnly) { Fehler("Schreibschutz nach dem Speichern"); }
            if (tbl.SaveRequired) {
                var sperren = StressRunner.ForeignLockedChunkIds(tbl.Filename, Generic.UserName);
                Fehler($"Speichern unvollständig: SaveRequired aktiv, fremde Chunk-Sperren={string.Join(",", sperren)}");
            }

            if (_fehler > 0 || _warnungen > 0) { return; }
            Write("SPEICHERN", "ok");
            PruefeVerzeichnis(tbl, "NACH-SPEICHERN", festeDateien);
        }

        Thread.Sleep(1500);

        using var neu = Table.Get(tablePath);
        if (neu is not { IsDisposed: false }) {
            Fehler("Tabelle nach dem Neuladen nicht ladbar");
            return;
        }

        if (!LadeDaten(neu, "RELOAD")) { return; }
        var snap2 = Snapshot(neu, out var spalten2, out var skripte2);
        if (!spalten1.SetEquals(spalten2)) {
            Fehler($"Spalten nach Reload verloren=[{string.Join(",", spalten1.Except(spalten2))}] neu=[{string.Join(",", spalten2.Except(spalten1))}]");
        }

        foreach (var (name, text) in skripte1) {
            if (!skripte2.TryGetValue(name, out var neuText)) {
                Fehler($"Skript nach Reload verloren: {name}");
            } else if (!string.Equals(text, neuText, StringComparison.Ordinal)) {
                Fehler($"Skripttext nach Reload geändert: {name}");
            }
        }
        foreach (var name in skripte2.Keys.Except(skripte1.Keys)) {
            Fehler($"Unerwartetes Skript nach Reload: {name}");
        }
        Write("SKRIPTE", $"Vorher={skripte1.Count} Nachher={skripte2.Count}");
        VergleicheSnapshots(snap1, snap2);
        PruefeVerzeichnis(neu, "RELOAD", festeDateien);
        VergleicheHistorie(historie, neu.Undos);
        if (dumpPath is { Length: > 0 }) { DumpSchreiben(neu, dumpPath); }
    }

    private static void VergleicheHistorie(FragmentRecord[] vorher, IReadOnlyList<FragmentRecord> nachher) {
        if (vorher.Length != nachher.Count) {
            Fehler($"Historie nach Reload: {nachher.Count} Sätze statt {vorher.Length}");
        }

        for (var i = 0; i < Math.Min(vorher.Length, nachher.Count); i++) {
            var a = vorher[i];
            var b = nachher[i];
            if (a.Depth == b.Depth && a.ValueId == b.ValueId && a.DataType == b.DataType && a.HasMeta == b.HasMeta &&
                a.DateTimeUtc == b.DateTimeUtc && a.User == b.User && a.Comment == b.Comment &&
                a.ByteContent.AsSpan().SequenceEqual(b.ByteContent)) { continue; }

            Fehler($"Historie nach Reload ab Satz {i} verändert: Tiefe={a.Depth}/{b.Depth} Typ={a.ValueId}/{b.ValueId} User={a.User}/{b.User} Zeit={a.DateTimeUtc:O}/{b.DateTimeUtc:O}");
            return;
        }

        Write("HISTORIE", $"Sätze Vorher={vorher.Length} Nachher={nachher.Count}");
    }

    /// <summary>
    /// Erfasst Spalten, Skripte und Zeilen mit Chunk und Zellwerten.
    /// </summary>
    private static List<ZeilenStand> Snapshot(Table tbl, out HashSet<string> spalten, out Dictionary<string, string> skripte) {
        skripte = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var script in tbl.EventScript) {
            if (script is not { IsDisposed: false }) { continue; }
            if (!skripte.TryAdd(script.KeyName, script.Script)) { Fehler($"Doppeltes Skript: {script.KeyName}"); }
            if (script.FailedReason is { Length: > 0 } grund) { Fehler($"Gesperrtes Skript {script.KeyName}: {grund}"); }
        }

        List<ColumnItem> columns = [];
        spalten = new HashSet<string>(StringComparer.Ordinal);
        foreach (var column in tbl.Column) {
            if (column is not { IsDisposed: false }) { continue; }
            columns.Add(column);
            if (!spalten.Add(column.KeyName)) { Fehler($"Doppelte Spalte: {column.KeyName}"); }
        }

        List<ZeilenStand> result = [];

        foreach (var row in tbl.Row) {
            List<ZellWert> zellen = [];

            foreach (var c in columns) {
                zellen.Add(new ZellWert(c.KeyName, row.CellGetString(c)));
            }

            result.Add(new ZeilenStand(row.KeyName, row.ChunkValue, zellen));
        }

        return [.. result.OrderBy(r => r.Key, StringComparer.OrdinalIgnoreCase)];
    }

    private static void VergleicheSnapshots(List<ZeilenStand> snap1, List<ZeilenStand> snap2) {
        var keys1 = snap1.Select(r => r.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var keys2 = snap2.Select(r => r.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var verloren = keys1.Except(keys2).ToList();
        var geister = keys2.Except(keys1).ToList();

        foreach (var k in verloren.Take(10)) { Fehler($"Zeile nach Reload verloren: {k}"); }
        foreach (var k in geister.Take(10)) { Fehler($"Zeile nach Reload neu/Geist: {k}"); }

        var zellDifferenzen = 0;
        var chunkDifferenzen = 0;

        var byKey2 = snap2.ToDictionary(r => r.Key, StringComparer.OrdinalIgnoreCase);

        foreach (var r1 in snap1) {
            if (!byKey2.TryGetValue(r1.Key, out var r2)) { continue; }

            if (!string.Equals(r1.ChunkValue, r2.ChunkValue, StringComparison.Ordinal)) {
                chunkDifferenzen++;
                if (chunkDifferenzen <= 10) { Fehler($"Chunk-Wert geändert nach Reload: {r1.Key} '{r1.ChunkValue}' → '{r2.ChunkValue}'"); }
            }

            var z2 = r2.Zellen.ToDictionary(z => z.Spalte, StringComparer.OrdinalIgnoreCase);

            foreach (var z1 in r1.Zellen) {
                if (!z2.TryGetValue(z1.Spalte, out var w2)) { continue; }

                if (!string.Equals(z1.Wert, w2.Wert, StringComparison.Ordinal)) {
                    zellDifferenzen++;
                    if (zellDifferenzen <= 10) { Fehler($"Zellwert geändert nach Reload: {r1.Key} / {z1.Spalte}: '{z1.Wert}' → '{w2.Wert}'"); }
                }
            }
        }

        if (zellDifferenzen > 10) { Fehler($"Weitere {zellDifferenzen - 10} Zellwert-Differenzen nach Reload (Details unterdrückt)"); }

        Write("RELOAD", $"Zeilen Vorher={snap1.Count} Nachher={snap2.Count} Verloren={verloren.Count} Geister={geister.Count} ChunkDiff={chunkDifferenzen} ZellDiff={zellDifferenzen}");
    }

    private static void Warnung(string detail) {
        Interlocked.Increment(ref _warnungen);
        Write("WARNUNG", detail);
    }

    private static void Write(string aktion, string detail) {
        var line = $"VERIFY|{DateTime.Now:HH:mm:ss.fff}|{aktion}|{StressProtocol.OneLine(detail)}";

        if (_report is { } r) {
            lock (r) { r.WriteLine(line); }
        }

        Console.Out.WriteLine(line);
    }

    #endregion

    private sealed record ZellWert(string Spalte, string Wert);

    private sealed record ZeilenStand(string Key, string ChunkValue, List<ZellWert> Zellen);
}
