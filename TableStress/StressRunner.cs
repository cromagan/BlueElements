// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;

namespace TableStress;

/// <summary>
/// Führt den Stresstest aus: alle 2 Sekunden eine Zufalls-Aktion auf der Tabelle, 10 Minuten lang.
/// </summary>
public sealed class StressRunner(Table tbl, StressProtocol prot, string user) {

    #region Fields

    private readonly Random random = new();

    private readonly TimeSpan runTime = TimeSpan.FromMinutes(10);

    /// <summary>
    /// Werte mit kritischen Zeichen (Umbruch, Pipe, Anführungszeichen, Unicode, Tabs,
    /// Leerzeichen, Länge): üben die Serialisierung von Zellinhalten.
    /// </summary>
    private static readonly string[] SonderWerte = [
        string.Empty,
        "a\r\nb",
        "x\ny",
        "a|b|c",
        "Er sagte \"Hallo\"",
        "a;b,c",
        "a\tb",
        "  gepolstert  ",
        "Zelle ✓ #12 🚀 äöüß",
        new string('L', 5000),
    ];

    /// <summary>
    /// Fester Pool von Chunk-Werten: hält die Zahl der Chunk-Ordner überschaubar,
    /// sodass sich Zeilen nachweisbar zwischen den Ordnern verteilen und wandern.
    /// </summary>
    private static readonly string[] ChunkWerte = ["Alpha", "Beta", "Gamma", "Delta", "Epsilon", "Zeta"];

    /// <summary>
    /// Master setzen und Komplettierung anstoßen sind nur in dieser Anfangszeit erlaubt; danach ist der Tick Idle.
    /// </summary>
    private readonly TimeSpan masterTime = TimeSpan.FromMinutes(2);

    private readonly AutoResetEvent tickSignal = new(false);

    private DateTime startUtc;

    private bool freezeReported;

    /// <summary>
    /// True, sobald ein NEU-LADEN die Tabelle nicht wiederherstellen konnte;
    /// der Restlauf läuft dann ohne Aktionen weiter, um keine Flut zu erzeugen.
    /// </summary>
    private bool tabellenVerlust;

    /// <summary>
    /// True, nachdem die volle Skript-Diagnose zur gewollten Skript-Sperre einmal
    /// protokolliert wurde; weitere Sperr-Meldungen laufen kompakt, damit das
    /// Protokoll nicht flutet.
    /// </summary>
    private bool skriptSperreDiagnoseGeloggt;

    private int scriptCount;

    private int spaltenCount;

    private int sitzung;

    private System.Threading.Timer? timer;

    private int tickCount;

    /// <summary>
    /// Bezeichner der laufenden Zufalls-Aktion (leer = keine); der Tick-Wächter
    /// liest sie, um lang laufende Aktionen vom Stillstand unterscheiden zu können.
    /// </summary>
    private string aktionsBezeichner = string.Empty;

    /// <summary>
    /// UTC-Ticks des Starts der laufenden Zufalls-Aktion (0 = keine).
    /// </summary>
    private long aktionsStartUtcTicks;

    /// <summary>
    /// Zustand des Threads während einer laufenden Aktion.
    /// </summary>
    private Thread? aktionsThread;

    /// <summary>
    /// Signal zum sofortigen Beenden des Tick-Wächters.
    /// </summary>
    private readonly ManualResetEventSlim wächterBeenden = new(false);

    /// <summary>
    /// Übersprungene Ladeaktionen werden am Ende je Typ zusammengefasst.
    /// </summary>
    private readonly Dictionary<string, int> schlussdrittelÜbersprungen = [];
    private TimeSpan längsteLadezeit;

    #endregion

    #region Methods

    /// <summary>
    /// Liefert die Chunk-Ids, deren neueste Datei von einem fremden Benutzer innerhalb
    /// der Edit-Lock-Zeit geschrieben wurde — Spiegel der internen Edit-Sperre der
    /// Speicher-Engine, die diese Liste nicht öffentlich anbietet.
    /// </summary>
    internal static List<string> ForeignLockedChunkIds(string tableFilename, string currentUser) {
        var basis = $"{tableFilename.FilePath()}{tableFilename.FileNameWithoutSuffix()}\\";

        if (!Directory.Exists(basis)) { return []; }

        var sperren = new List<string>();

        foreach (var ordner in Directory.GetDirectories(basis)) {
            var dateien = Directory.GetFiles(ordner)
                .Where(f => f.FileSuffix() is "chk" or "tblc")
                .OrderByDescending(ParseChunkDateiDatum)
                .ToList();

            if (dateien.Count == 0 || ParseChunkDateiDatum(dateien[0]) is not { } datum) { continue; }
            if (DateTime.UtcNow.Subtract(datum).TotalSeconds >= SaveableFile.EditLockSeconds) { continue; }
            if (IsChunkDateiVonFremdem(dateien[0], currentUser)) { sperren.Add(Path.GetFileName(ordner)); }
        }

        return sperren;
    }

    /// <summary>
    /// Parst das UTC-Datum aus einem Chunk-Dateinamen (yyyy-MM-dd-HH-mm-ss-fff_...).
    /// </summary>
    private static DateTime? ParseChunkDateiDatum(string filePath) {
        var n = filePath.FileNameWithoutSuffix();
        if (n.Length < 23) { return null; }

        return DateTime.TryParseExact(n[..23], "yyyy-MM-dd-HH-mm-ss-fff", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? DateTime.SpecifyKind(d, DateTimeKind.Utc)
            : null;
    }

    /// <summary>
    /// True, wenn der Benutzername im Chunk-Dateinamen nicht dem aktuellen Benutzer entspricht.
    /// </summary>
    private static bool IsChunkDateiVonFremdem(string filePath, string currentUser) {
        var n = filePath.FileNameWithoutSuffix();
        var idx = n.IndexOf('_');
        if (idx <= 0) { return false; }

        var userAndHash = n[(idx + 1)..];
        var sepIdx = userAndHash.LastIndexOf('-');
        var ersteller = sepIdx >= 0 && sepIdx == userAndHash.Length - 4 ? userAndHash[..sepIdx] : userAndHash;
        return !string.Equals(ersteller, currentUser, StringComparison.OrdinalIgnoreCase);
    }

    private void ActionAlleDatenLaden() {
        tbl.WaitDiskOperationFinished();
        var ok = tbl.LoadTableRows(false, -1);
        prot.Write("DATENLADEN", ok ? $"Alle Daten geladen, Zeilen={tbl.Row.Count}" : "FEHLER: Nachladen fehlgeschlagen");
    }

    private void ActionCsvExportPruefen() {
        var csv = CsvHelper.ExportCSV(tbl, ';', true);

        if (csv.Length == 0 && tbl.Row.Count > 0) { prot.Write("FEHLER", "CSV-Export leer, obwohl Zeilen vorhanden"); }

        prot.Write("CSV", $"Zeichen={csv.Length} Zeilen={csv.SplitBy("\r\n").Count(l => l.Length > 0)} TabellenZeilen={tbl.Row.Count}");
    }

    /// <summary>
    /// Setzt die CHUNK-Zelle einer Zufallszeile auf einen anderen Pool-Wert:
    /// Die Zeile wandert beim Speichern in einen anderen Chunk-Ordner, inklusive
    /// der zugehörigen Undo-Historie.
    /// </summary>
    private void ActionChunkWechsel() {
        tbl.WaitDiskOperationFinished();
        var spalte = ChunkSpalte();

        if (spalte is null) { prot.Write("CHUNK-WECHSEL", "Keine Chunk-Spalte vorhanden"); return; }

        var rows = tbl.Row.ToArray();

        if (rows.Length == 0) { prot.Write("CHUNK-WECHSEL", "Keine Zeile vorhanden"); return; }

        var row = SchreibZeile(rows);
        var alt = row.CellGetString(spalte);
        var neu = ZufallsChunk(alt);
        var failed = row.CellSet(spalte, neu, $"StressTest {user} Chunk wechseln");

        prot.Write("CHUNK-WECHSEL", failed is { Length: > 0 }
            ? $"Key={row.KeyName} {ZellDetail(failed)}"
            : $"Key={row.KeyName} Wert='{Logtext(alt)}'→'{neu}' Id={IHasChunkValueExtension.ChunkId(alt)}→{IHasChunkValueExtension.ChunkId(neu)} ok");
    }

    private void ActionDuplikatePruefen() {
        var columns = tbl.Column.Where(c => c is { IsDisposed: false }).ToList();

        if (columns.Count == 0) { prot.Write("DUPLIKATE", "Keine Spalte vorhanden"); return; }

        var spalte = columns[random.Next(columns.Count)];
        var gruppen = RowCollection.DuplicateGroups(tbl, [spalte], null, false).ToList();

        prot.Write("DUPLIKATE", $"Spalte={spalte.KeyName} Gruppen={gruppen.Count} Zeilen={gruppen.Sum(g => g.Count)}");
    }

    /// <summary>
    /// Prüft die Quellzeile und alle Treffer eines Gleichheitsfilters einschließlich des Chunks.
    /// </summary>
    private void ActionFilterPruefung() {
        var rows = tbl.Row.ToArray();

        if (rows.Length == 0) { prot.Write("FILTER", "Keine Zeile vorhanden"); return; }

        var chunkSpalte = ChunkSpalte();
        var columns = tbl.Column.Where(c => c is { IsDisposed: false } && !c.KeyName.StartsWith("SYS_", StringComparison.OrdinalIgnoreCase) && c != chunkSpalte).ToArray();

        if (columns.Length == 0) { prot.Write("FILTER", "Keine filterbare Spalte vorhanden"); return; }

        var row = rows[random.Next(rows.Length)];
        var column = columns[random.Next(columns.Length)];
        var wert = row.CellGetString(column);
        var zellFilter = new FilterItem(column, FilterType.Istgleich, wert);

        // Ohne Chunk-Filter liefert die Engine bei Chunk-Tabellen bewusst ein leeres Ergebnis.
        var chunkWert = string.Empty;
        FilterItem[] filter;

        if (chunkSpalte is { IsDisposed: false } cvc) {
            chunkWert = row.CellGetString(cvc);
            filter = [new FilterItem(cvc, FilterType.Istgleich, chunkWert), zellFilter];
        } else {
            filter = [zellFilter];
        }

        var treffer = FilterCollection.CalculateFilteredRows(tbl, false, filter);
        var enthalten = PruefeTreffer(treffer);
        var quellePasst = row.MatchesTo(filter);

        if (!quellePasst) {
            // Bei mehrzeiligen Werten vergleicht der Filter einzelne Zeilen.
            if ((column.MultiLine || wert.Contains('\r')) && !row.MatchesTo(zellFilter)) {
                prot.Write("FILTER", $"Spalte={column.KeyName} Mehrzeilen-Semantik — Volltext-Selbstvergleich übersprungen");
                return;
            }

            // Konkurrenz: Eine fremde Änderung oder ein laufender Refresh kann
            // kurzzeitig einen anderen Stand liefern — der Zweitversuch muss stabil sein.
            Thread.Sleep(500);
            var jetzt = row.CellGetString(column);

            if (!string.Equals(jetzt, wert, StringComparison.Ordinal) || !string.Equals(row.ChunkValue, chunkWert, StringComparison.Ordinal)) {
                prot.Write("FILTER", $"Spalte={column.KeyName} Wert inzwischen fremd geändert — Stichprobe neutral");
                return;
            }

            if (row.MatchesTo(filter)) {
                prot.Write("FILTER", $"Spalte={column.KeyName} erstes Lesen kurzzeitig inkonsistent, Zweitversuch ok — neutral");
                return;
            }

            // Die Zeile kann zwischenzeitlich fremd gelöscht worden sein: Jede Prüfung
            // einer entsorgten Zeile liefert guard-leer bzw. false — kein echter Fehler.
            if (row.IsDisposed) {
                prot.Write("FILTER", "Quellzeile inzwischen gelöscht — Stichprobe neutral");
                return;
            }

            prot.Write("FEHLER", $"FILTER Quellzeile passt nicht auf den eigenen Wert: Key={row.KeyName} Spalte={column.KeyName} Wert={Logtext(wert)}");
        }

        if (quellePasst && !enthalten) {
            // Konkurrenz: Ein fremder Chunk-Wechsel oder eine Zell-Änderung zwischen
            // Lesen und Suche nimmt der Zeile den Treffer legitim wieder weg —
            // der stabile Zweitversuch muss sie wieder liefern.
            Thread.Sleep(500);
            var wertJetzt = row.CellGetString(column);
            var chunkJetzt = chunkSpalte is { IsDisposed: false } cs ? row.CellGetString(cs) : string.Empty;

            if (row.IsDisposed || !string.Equals(wertJetzt, wert, StringComparison.Ordinal) || !string.Equals(chunkJetzt, chunkWert, StringComparison.Ordinal)) {
                prot.Write("FILTER", "Quellzeile inzwischen fremd geändert/gelöscht — Stichprobe neutral");
                return;
            }

            var trefferZwei = FilterCollection.CalculateFilteredRows(tbl, false, filter);

            if (PruefeTreffer(trefferZwei)) {
                prot.Write("FILTER", "erste Suche kurzzeitig inkonsistent, Zweitversuch ok — neutral");
                return;
            }

            prot.Write("FEHLER", $"FILTER Quellzeile fehlt im Ergebnis: Key={row.KeyName} Spalte={column.KeyName} Treffer={treffer.Count}");
        }

        prot.Write("FILTER", $"Spalte={column.KeyName} Wert={Logtext(wert)} Treffer={treffer.Count} QuelleEnthalten={(enthalten ? "ja" : "nein")} QuellePasst={(quellePasst ? "ja" : "NEIN")}");

        bool PruefeTreffer(List<RowItem> ergebnis) {
            var gefunden = false;
            var fremde = 0;
            foreach (var kandidat in ergebnis) {
                if (!kandidat.MatchesTo(filter)) { fremde++; }
                if (string.Equals(kandidat.KeyName, row.KeyName, StringComparison.OrdinalIgnoreCase)) { gefunden = true; }
            }
            if (fremde > 0) {
                prot.Write("FEHLER", $"FILTER {fremde} Treffer erfüllen den Filter nicht: Spalte={column.KeyName} Chunk={Logtext(chunkWert)} Treffer={ergebnis.Count}");
            }
            return gefunden;
        }
    }

    private void ActionKomplettierung() {
        if (MasterIdle()) {
            prot.Write("KOMPLETTIERUNG", "Idle — Master setzen ist nur in den ersten 2 Minuten erlaubt");
            return;
        }

        tbl.BeSureToBeUpToDate(false);
        tbl.MasterMe();

        // Der Refresh-Zyklus stößt die Komplettierung an, wenn der letzte Snapshot zu alt ist.
        var refreshed = tbl.BeSureToBeUpToDate(false);
        var master = tbl.MasterUser;
        var masterOk = string.Equals(master, user, StringComparison.OrdinalIgnoreCase);

        prot.Write("KOMPLETTIERUNG", $"Refresh={(refreshed ? "ok" : "fehlgeschlagen")} Master={master}{(masterOk ? string.Empty : " (MasterMe erfolglos)")}");
    }

    /// <summary>
    /// Leichte In-Memory-Konsistenzprüfung: doppelte Zeilen-Keys, leere Chunk-Ids
    /// (nur mit Chunk-Spalte — ohne sind alle Zeilen korrekt Kopf-Fragmente),
    /// leere Spalten-Keys.
    /// </summary>
    private void ActionKonsistenzPruefen() {
        List<string> probleme = [];
        var rows = tbl.Row.Where(r => !r.IsDisposed).ToList();

        var doppelte = rows.GroupBy(r => r.KeyName, StringComparer.OrdinalIgnoreCase).Count(g => g.Count() > 1);
        if (doppelte > 0) { probleme.Add($"DoppelteRowKeys={doppelte}"); }

        if (tbl.Column.ChunkValueColumn is { IsDisposed: false }) {
            var leereChunks = rows.Count(r => r.ChunkId() is not { Length: > 0 });
            if (leereChunks > 0) { probleme.Add($"LeereChunkIds={leereChunks}"); }
        }

        var leereKeys = tbl.Column.Count(c => c is { IsDisposed: false } && c.KeyName is not { Length: > 0 });
        if (leereKeys > 0) { probleme.Add($"LeereSpaltenKeys={leereKeys}"); }

        if (probleme.Count > 0) { prot.Write("FEHLER", "Konsistenz " + string.Join("; ", probleme)); }

        var chunkIds = tbl.KnownChunkIds().Count;

        prot.Write("PRÜFUNG", $"Zeilen={rows.Count} Spalten={tbl.Column.Count} ChunkIds={chunkIds} Probleme={probleme.Count}");
    }

    private void ActionMasterSetzen() {
        if (MasterIdle()) {
            prot.Write("MASTER", "Idle — Master setzen ist nur in den ersten 2 Minuten erlaubt");
            return;
        }

        tbl.BeSureToBeUpToDate(false);
        tbl.MasterMe();
        var master = tbl.MasterUser;

        // MasterMe kann still erfolglos bleiben (Chunk gesperrt, Daten nicht frisch genug) — sichtbar machen.
        if (string.Equals(master, user, StringComparison.OrdinalIgnoreCase)) {
            var zeitUtc = tbl.MasterTimeUtc != DateTime.MinValue ? tbl.MasterTimeUtc.ToString5() : string.Empty;
            prot.Write("MASTER", $"Master={master} ZeitUtc={zeitUtc} Rechner={tbl.MasterMachine}");
        } else {
            prot.Write("MASTER", $"MasterMe erfolglos, Master bleibt {master}");
        }
    }

    private void ActionNeueZeile() {
        tbl.WaitDiskOperationFinished();
        var opr = NeueMussZeile($"StressTest {user} Neue Zeile");

        if (opr.IsFailed || opr.Value is not RowItem row) {
            prot.Write("NEUEZEILE", ZeilenAnlageDetail(opr.FailedReason));
            return;
        }

        prot.Write("NEUEZEILE", $"Key={row.KeyName} ok");
    }

    /// <summary>
    /// Liefert bei Skript-Sperren die Ursache: Zahl der Skripte, InitialValues-Bestand,
    /// Ladestatus und je Skript Events/Ok — macht "Skripte nicht ausführbar" erklärbar.
    /// </summary>
    private string SkriptDiagnoseBei(string failedReason) {
        if (failedReason is not { Length: > 0 } || !failedReason.Contains("Skripte", StringComparison.Ordinal)) { return string.Empty; }

        var scripts = tbl.EventScript.ToList();
        var initial = scripts.Get(ScriptEventTypes.InitialValues);
        var teile = new List<string> { "— Diagnose:", $"Skripte={scripts.Count}", $"InitialValues={initial.Count}", $"LadenFertig={tbl.MainLoadDone}" };

        foreach (var s in scripts.Take(12)) {
            var ok = s.IsOk();
            teile.Add($"{s.KeyName}(E{(int)s.EventTypes}){(ok ? string.Empty : "!OK:" + Logtext(s.ErrorReason()))}");
        }

        return " " + string.Join(" ", teile);
    }

    /// <summary>
    /// Bildet den Zufallswert 0-49 auf die Aktion ab.
    /// </summary>
    private static StressAction ActionOf(int value) {
        switch (value) {
            case <= 3: return StressAction.NeueZeile;
            case 4: return StressAction.ZeileLoeschen;
            case <= 20: return StressAction.ZelleAendern;
            case 21: return StressAction.MasterSetzen;
            case 22: return StressAction.Komplettierung;
            case 23: return StressAction.ScriptErstellen;
            case <= 26: return StressAction.AlleDatenLaden;
            case <= 28: return StressAction.SpalteAnlegen;
            case 29: return StressAction.SpalteLoeschen;
            case 30: return StressAction.ZelleSonderzeichen;
            case 31: return StressAction.ZeileDuplizieren;
            case 32: return StressAction.SpalteMetadaten;
            case 33: return StressAction.SortierungPruefen;
            case 34: return StressAction.DuplikatePruefen;
            case 35: return StressAction.ScriptLoeschen;
            case 36: return StressAction.KonsistenzPruefen;
            case 37: return StressAction.CsvExportPruefen;
            case <= 39: return StressAction.ChunkWechsel;
            case 40: return StressAction.SchreibPruefung;
            case 41: return StressAction.UniqueVerletzung;
            case <= 43: return StressAction.FilterPruefung;
            case 44: return StressAction.ZeilenSchub;
            case <= 46: return StressAction.ZeileVollLesen;
            case 47: return StressAction.TabelleNeuLaden;
            case 48: return StressAction.ScriptAusfuehren;
            default: return StressAction.SpeicherStand;
        }
    }

    /// <summary>
    /// Prüft den angeforderten Zellwert, den neuen Journal-Eintrag und die Speicherung.
    /// </summary>
    private void ActionSchreibPruefung() {
        tbl.WaitDiskOperationFinished();
        var rows = tbl.Row.ToArray();

        if (rows.Length == 0) { prot.Write("SCHREIB", "Keine Zeile vorhanden"); return; }

        var chunkSpalte = ChunkSpalte();

        // Systemspalten (SYS_) sind nie beschreibbar; die Chunk-Spalte hat eigene Aktionen.
        var columns = tbl.Column.Where(c => c is { IsDisposed: false } && !c.KeyName.StartsWith("SYS_", StringComparison.OrdinalIgnoreCase) && c != chunkSpalte).ToArray();

        if (columns.Length == 0) { prot.Write("SCHREIB", "Keine bearbeitbare Spalte vorhanden"); return; }

        var row = SchreibZeile(rows);
        var column = columns[random.Next(columns.Length)];
        var vorher = row.CellGetString(column);
        var kommentar = $"StressTest {user} Schreib-Stichprobe";

        // AutoCorrect kann den Zufallswert auf den Altstand kollabieren (verbotene
        // Zeichen werden entfernt) — der Schreibzugriff wäre dann berechtigterweise
        // ein No-op. Bis zu fünf Werte probieren, sonst neutral melden.
        var korrigiert = string.Empty;
        var kollabiert = true;

        for (var versuch = 0; versuch < 5; versuch++) {
            korrigiert = column.AutoCorrect(Zellwert(column), true);

            if (!string.Equals(korrigiert, vorher, StringComparison.Ordinal)) {
                kollabiert = false;
                break;
            }
        }

        if (kollabiert) {
            prot.Write("SCHREIB", $"Key={row.KeyName} Spalte={column.KeyName} neutral: AutoCorrect kollabiert jeden Zufallswert auf den Altstand");
            return;
        }

        var undoVorher = tbl.Undos.Count;
        var failed = row.CellSet(column, korrigiert, kommentar);

        if (failed is { Length: > 0 }) {
            prot.Write("SCHREIB", $"Key={row.KeyName} Spalte={column.KeyName} {ZellDetail(failed)}");
            return;
        }

        // Den ersten Schreibzugriff selbst prüfen. Ein weiterer könnte einen verlorenen Wert verdecken.
        var nachher = row.CellGetString(column);
        if (!string.Equals(nachher, korrigiert, StringComparison.Ordinal)) {
            prot.Write("FEHLER", $"SCHREIB Key={row.KeyName} Spalte={column.KeyName} Soll={Logtext(korrigiert)} Ist={Logtext(nachher)}");
            return;
        }

        // Der Speicherbedarf kann durch einen automatischen Speichervorgang bereits erledigt sein.
        var undoNachher = tbl.Undos.Count;
        if (column.SaveContent && undoNachher <= undoVorher) {
            prot.Write("FEHLER", $"SCHREIB Key={row.KeyName} Spalte={column.KeyName} Journal unverändert: {undoVorher}→{undoNachher}");
            return;
        }

        var saveRequired = tbl.SaveRequired;
        prot.Write("SCHREIB", $"Key={row.KeyName} Spalte={column.KeyName} Wert={Logtext(nachher)} übernommen SaveRequired={saveRequired} UndoSaetze={undoVorher}→{undoNachher}");
        if (saveRequired || !column.SaveContent) { return; }

        // Ein Hintergrundspeichern kann schon fertig sein. Ohne künstliche Änderung neu laden
        // und die Zelle ausschließlich über die neu geladenen Objekte prüfen.
        var zeilenKey = row.KeyName;
        var spaltenKey = column.KeyName;
        if (!ActionTabelleNeuLaden()) { return; }

        var zelle = $"SCHREIB Key={zeilenKey} Spalte={spaltenKey}";
        if (tbl.Row.GetByKey(zeilenKey) is not { IsDisposed: false } geladen) {
            prot.Write("FEHLER", $"{zelle} Zeile nach dem Neuladen verloren");
        } else if (tbl.Column[spaltenKey] is not { IsDisposed: false } spalte) {
            prot.Write("FEHLER", $"{zelle} Spalte nach dem Neuladen verloren");
        } else {
            var wert = geladen.CellGetStringCore(spalte);
            if (!string.Equals(wert, nachher, StringComparison.Ordinal)) {
                prot.Write("FEHLER", $"{zelle} Wert nach dem Neuladen '{Logtext(wert)}', erwartet '{Logtext(nachher)}' (vorher '{Logtext(vorher)}')");
            } else {
                prot.Write("SCHREIB", $"{zelle} SaveRequired=false, gespeicherter Wert nach Neuladen bestätigt");
            }
        }
    }

    /// <summary>
    /// Führt das neueste eigene Stress-Script aus: Die Skript-Engine läuft sonst
    /// im ganzen Stresstest nie echt; ein fehlgeschlagener Durchlauf wird sichtbar.
    /// </summary>
    private void ActionScriptAusfuehren() {
        var praefix = $"Stress_{user}_";
        var eigene = tbl.EventScript.Where(s => s.KeyName.StartsWith(praefix, StringComparison.Ordinal)).ToList();

        if (eigene.Count == 0) { prot.Write("SCRIPT-AUS", "Kein eigenes Script vorhanden"); return; }

        var script = eigene[^1];

        // Kollisionen mit laufenden Automatik-Prozessen (Refresh/Komplettierung)
        // sind unter Zehn-Benutzer-Last normal — mit Backoff erneut versuchen.
        var f = tbl.ExecuteScript(script, true, null, null, false, false, true, null);
        var versuch = 1;

        while (f.Failed && versuch < 8 && f.FailedReason.Contains("Automatische Prozesse", StringComparison.OrdinalIgnoreCase)) {
            Thread.Sleep(5000);
            versuch++;
            f = tbl.ExecuteScript(script, true, null, null, false, false, true, null);
        }

        var automatikAbgebrochen = f.Failed && f.FailedReason.Contains("Automatische Prozesse", StringComparison.OrdinalIgnoreCase);
        var text = f.Failed
            ? $"Name={script.KeyName} FEHLER: {Logtext(f.FailedReason)}"
            : $"Name={script.KeyName} ok (Break={f.BreakFired} Return={f.ReturnFired})";

        if (versuch > 1) { text += $" — Versuche: {versuch}"; }

        prot.Write("SCRIPT-AUS", text);

        if (f.Failed && automatikAbgebrochen) {
            // Tabellen-Last ist kein Systemfehler: Der gleiche Script läuft wenige
            // Ticks später regelmäßig durch. Als Warnung mit Grund protokollieren.
            prot.Write("MELDUNG", $"Warning: SCRIPT-AUS Start durch Tabellen-Last abgebrochen: Name={script.KeyName} Grund={Logtext(f.FailedReason)}");
        } else if (f.Failed) {
            prot.Write("FEHLER", $"SCRIPT-AUS Ausführung fehlgeschlagen: Name={script.KeyName} Grund={Logtext(f.FailedReason)}");
        }
    }

    private void ActionScriptErstellen() {
        tbl.WaitDiskOperationFinished();
        string name;
        do {
            scriptCount++;
            name = $"Stress_{user}_{scriptCount:000}";
        } while (tbl.EventScript.Contains(name));

        if (!ScriptDescription.IsValidName(name)) {
            prot.Write("FEHLER", $"SCRIPT Name ungültig: {name}");
            return;
        }

        var text = $"DebugPrint(\"Stress {user} {scriptCount:000}\");";
        var precheck = ScriptPreCheck.Check(text);

        if (precheck.HasSyntaxErrors) {
            prot.Write("FEHLER", $"SCRIPT Syntaxfehler in {name}: {string.Join("; ", precheck.SyntaxErrors)}");
            return;
        }

        var script = new TableScriptDescription(tbl, name, text);
        var result = tbl.EventScript.Add(script);
        if (result.IsFailed) {
            script.Dispose();
            prot.Write("FEHLER", $"SCRIPT Name={name} Grund={Logtext(result.FailedReason)}");
            return;
        }

        prot.Write("SCRIPT", $"Name={name} ok");
    }

    private void ActionScriptLoeschen() {
        tbl.WaitDiskOperationFinished();
        var praefix = $"Stress_{user}_";
        var eigene = tbl.EventScript.Where(s => s.KeyName.StartsWith(praefix, StringComparison.Ordinal)).ToList();

        if (eigene.Count == 0) { prot.Write("SCRIPT-WEG", "Kein eigenes Script vorhanden"); return; }

        var ziel = eigene[^1];
        var name = ziel.KeyName;
        var result = tbl.EventScript.Remove(ziel);
        if (result.IsFailed) {
            prot.Write("FEHLER", $"SCRIPT-WEG Name={name} Grund={Logtext(result.FailedReason)}");
            return;
        }

        prot.Write("SCRIPT-WEG", $"Name={name} ok");
    }

    private void ActionSortierungPruefen() {
        var rows = tbl.Row.ToArray();

        if (rows.Length == 0) { prot.Write("SORTIERUNG", "Keine Zeile vorhanden"); return; }

        var columns = tbl.Column.Where(c => c is { IsDisposed: false }).ToArray();

        if (columns.Length == 0) { prot.Write("SORTIERUNG", "Keine Spalte vorhanden"); return; }

        var column = columns[random.Next(columns.Length)];
        var sorted = new RowSortDefinition(tbl, column, random.Next(2) == 0).SortedRows(rows);

        prot.Write("SORTIERUNG", $"Spalte={column.KeyName} Zeilen={sorted.Count} Erste={sorted.FirstOrDefault()?.KeyName} Letzte={sorted.LastOrDefault()?.KeyName}");
    }

    /// <summary>
    /// Legt eine Stress-Spalte an; ab 25 Stress-Spalten wird die älteste zuvor entfernt.
    /// </summary>
    private void ActionSpalteAnlegen() {
        tbl.WaitDiskOperationFinished();
        var stressSpalten = StressSpalten().ToList();

        if (stressSpalten.Count >= 25) {
            var aelteste = stressSpalten[0];
            var removeResult = tbl.Column.Remove(aelteste);
            if (removeResult.IsFailed) {
                prot.Write("SPALTE-WEG", $"Key={aelteste.KeyName} {ZellDetail(removeResult.FailedReason)} (Begrenzung)");
                return;
            }
            prot.Write("SPALTE-WEG", $"Key={aelteste.KeyName} ok (Begrenzung)");
        }

        spaltenCount++;
        var name = $"STRESS_{user}_{spaltenCount:000}";

        if (!ColumnItem.IsValidColumnKey(name)) {
            prot.Write("FEHLER", $"SPALTE-NEU Name ungültig: {name}");
            return;
        }

        var column = tbl.Column.Add(name, $"Stress {user} {spaltenCount:000}", null, string.Empty);

        prot.Write("SPALTE-NEU", column is { IsDisposed: false } c ? $"Key={c.KeyName} ok" : $"FEHLER: Anlage von {name} fehlgeschlagen");
    }

    private void ActionSpalteLoeschen() {
        tbl.WaitDiskOperationFinished();
        var spalten = StressSpalten().ToList();

        if (spalten.Count == 0) { prot.Write("SPALTE-WEG", "Keine Stress-Spalte vorhanden"); return; }

        var column = spalten[0];
        var removeResult = tbl.Column.Remove(column);

        prot.Write("SPALTE-WEG", removeResult.IsSuccessful ? $"Key={column.KeyName} ok" : $"Key={column.KeyName} {ZellDetail(removeResult.FailedReason)}");
    }

    private void ActionSpalteMetadaten() {
        tbl.WaitDiskOperationFinished();
        var spalten = StressSpalten().ToList();

        if (spalten.Count == 0) { prot.Write("SPALTE-META", "Keine Stress-Spalte vorhanden"); return; }

        var column = spalten[random.Next(spalten.Count)];
        var caption = $"Stress {user} Kap {random.Next(100):00}";
        var quickinfo = $"QI-{user}-{random.Next(1000, 9999)}";

        column.Caption = caption;
        column.QuickInfo = quickinfo;

        prot.Write("SPALTE-META", $"Key={column.KeyName} Caption='{caption}' QuickInfo='{quickinfo}' ok");
    }

    /// <summary>
    /// Speicher-Telemetrie: Managed Memory (mit erzwungener Sammlung) und Working
    /// Set je Zeilen-/Spaltenzahl — macht wachsende Lecks über mehrere Läufe sichtbar.
    /// </summary>
    private void ActionSpeicherStand() {
        var managed = GC.GetTotalMemory(true);
        var workingSet = Environment.WorkingSet;

        prot.Write("SPEICHERSTAND", $"Managed={managed} WorkingSet={workingSet} Zeilen={tbl.Row.Count} Spalten={tbl.Column.Count} Scripte={tbl.EventScript.Count} Ticks={tickCount}");
    }

    /// <summary>
    /// Schwergewichtiger Rundtrip: speichern, Tabelle freigeben, neu laden — der
    /// Reload läuft mitten im Lauf, während andere Benutzer weiterschreiben.
    /// Zeilen- und Spaltenzahlen dürfen sich durch fremde Änderungen verschieben.
    /// </summary>
    private bool ActionTabelleNeuLaden() {
        var datei = tbl.Filename;

        if (datei is not { Length: > 0 }) { prot.Write("FEHLER", "NEU-LADEN Kein Dateiname"); return false; }

        // Bei ungesicherten Änderungen die noch geladene Tabelle behalten.
        if (!FlushChanges("vor Neuladen")) { return false; }

        var zeilenVorher = tbl.Row.Count;
        var spaltenVorher = tbl.Column.Count;
        var masterVorher = tbl.MasterUser;

        tabellenVerlust = true;
        tbl.Dispose();
        Thread.Sleep(1500);

        var neu = Table.Get(datei);

        if (neu is not { IsDisposed: false }) {
            Thread.Sleep(3000);
            neu = Table.Get(datei);
        }

        if (neu is not { IsDisposed: false }) {
            prot.Write("FEHLER", $"NEU-LADEN Tabelle nach dem Freigeben nicht ladbar: {datei} — Aktionen ausgesetzt");
            return false;
        }

        tbl = neu;
        freezeReported = false;

        if (!Program.BeSureUpToDateMitWiederholung(tbl, 30) || !tbl.LoadTableRows(false, -1) || tbl.Column.Count == 0) {
            prot.Write("FEHLER", $"NEU-LADEN {tbl.KeyName} unvollständig, Zeilen={tbl.Row.Count} Spalten={tbl.Column.Count} — Aktionen ausgesetzt");
            tbl.Dispose();
            return false;
        }

        tabellenVerlust = false;
        sitzung++;
        prot.Write("NEU-LADEN", $"ok Zeilen {zeilenVorher}→{tbl.Row.Count} Spalten {spaltenVorher}→{tbl.Column.Count} Master {masterVorher}→{tbl.MasterUser}");
        return true;
    }

    /// <summary>
    /// Negativ-Test zur Unique-Durchsetzung: Zwei Zeilen desselben Chunks werden
    /// auf denselben Wert einer Unique-Spalte gesetzt — die zweite Änderung muss
    /// verweigert werden und den alten Wert erhalten (Unique gilt je Chunk).
    /// </summary>
    private void ActionUniqueVerletzung() {
        tbl.WaitDiskOperationFinished();
        var chunkSpalte = ChunkSpalte();
        var uniqueColumns = tbl.Column.ColumnsUsedInUniqueDefinition()
            .Where(c => c is { IsDisposed: false } && c != chunkSpalte && !c.KeyName.StartsWith("SYS_", StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (uniqueColumns.Count == 0) { prot.Write("UNIQUE-NEG", "Keine Unique-Spalte vorhanden"); return; }

        var rows = tbl.Row.ToArray();

        if (rows.Length < 2) { prot.Write("UNIQUE-NEG", "Zu wenig Zeilen"); return; }

        // Für einen echten Unique-Konflikt braucht die beschreibbare Zielzeile eine
        // zweite Zeile im selben Chunk. Auch kleine eigene Chunks gezielt einbeziehen.
        var ziel = SchreibZeile(rows);
        var spalte = uniqueColumns[random.Next(uniqueColumns.Count)];
        var zielWert = ziel.CellGetString(spalte);
        var chunk = ziel.ChunkValue;
        var start = random.Next(rows.Length);
        RowItem? quelle = null;

        for (var i = 0; i < rows.Length; i++) {
            var kandidat = rows[(start + i) % rows.Length];
            if (kandidat == ziel || !string.Equals(kandidat.ChunkValue, chunk, StringComparison.OrdinalIgnoreCase)) { continue; }
            if (string.Equals(kandidat.CellGetString(spalte), zielWert, StringComparison.Ordinal)) { continue; }
            quelle = kandidat;
            break;
        }

        if (quelle is null) { prot.Write("UNIQUE-NEG", "Keine Zeilenkombination mit verschiedenen Werten im selben Chunk gefunden"); return; }

        var failed = ziel.CellSet(spalte, quelle.CellGetString(spalte), $"StressTest {user} Unique-Verletzung");

        if (failed is { Length: > 0 }) {
            var erhalten = string.Equals(ziel.CellGetString(spalte), zielWert, StringComparison.Ordinal);
            if (!erhalten) { prot.Write("FEHLER", $"UNIQUE-NEG Verweigerung hat den alten Wert nicht erhalten: Key={ziel.KeyName} Spalte={spalte.KeyName}"); }

            // Eine fremde Edit-Sperre ist kein Unique-Nachweis: Der Wert bleibt zwar
            // erhalten, aber über die Sperre — nicht über den Unique-Schutz.
            if (IstFremdeSperre(failed)) {
                prot.Write("UNIQUE-NEG", $"Key={ziel.KeyName} Spalte={spalte.KeyName} Sperre: {Logtext(failed)} — Stichprobe neutral");
                return;
            }

            if (!failed.Contains("einzigartig", StringComparison.OrdinalIgnoreCase)) {
                prot.Write("FEHLER", $"UNIQUE-NEG Unerwartete Ablehnung: Key={ziel.KeyName} Spalte={spalte.KeyName} {Logtext(failed)}");
                return;
            }
            prot.Write("UNIQUE-NEG", $"Key={ziel.KeyName} Quelle={quelle.KeyName} Spalte={spalte.KeyName} verweigert ({Logtext(failed)}){(erhalten ? ", alter Wert erhalten" : string.Empty)}");
            return;
        }

        // Jede Definition gilt eigenständig innerhalb desselben Chunks.
        if (!ziel.IsDisposed && !quelle.IsDisposed && string.Equals(ziel.ChunkValue, quelle.ChunkValue, StringComparison.OrdinalIgnoreCase)) {
            foreach (var definition in tbl.UniqueValues) {
                var keys = definition.KeyColumns;
                if (!keys.Contains(spalte)) { continue; }
                var kollision = true;
                foreach (var key in keys) {
                    if (!string.Equals(ziel.CellGetStringCore(key), quelle.CellGetStringCore(key), StringComparison.OrdinalIgnoreCase)) {
                        kollision = false;
                        break;
                    }
                }
                if (kollision) {
                    prot.Write("FEHLER", $"UNIQUE-NEG Verletzung akzeptiert: Key={ziel.KeyName} Quelle={quelle.KeyName} Spalte={spalte.KeyName} Definition={definition.KeyName}");
                    return;
                }
            }
        }
        prot.Write("UNIQUE-NEG", $"Key={ziel.KeyName} Spalte={spalte.KeyName} geändert — keine vollständige Kollision");
    }

    /// <summary>
    /// Legt eine Zeile mit den Werten einer Zufallszeile an; Unique-Spalten erhalten neue Zufallswerte.
    /// </summary>
    private void ActionZeileDuplizieren() {
        tbl.WaitDiskOperationFinished();
        var rows = tbl.Row.ToArray();

        if (rows.Length == 0) { prot.Write("ZEILE-DUP", "Keine Zeile vorhanden"); return; }

        var quelle = rows[random.Next(rows.Length)];
        var uniqueColumns = tbl.Column.ColumnsUsedInUniqueDefinition();
        var chunkSpalte = ChunkSpalte();

        // Muss-Spalten-Ordnung wie beim Neuanlegen: Chunk-Spalte zuerst.
        List<FilterItem> filter = [];
        var ordered = tbl.Column.ToList();

        if (chunkSpalte is { IsDisposed: false } cvc) {
            ordered.Remove(cvc);
            ordered.Insert(0, cvc);
        }

        foreach (var thisColumn in ordered) {
            if (thisColumn is not { IsDisposed: false }) { continue; }
            if (thisColumn.KeyName.StartsWith("SYS_", StringComparison.OrdinalIgnoreCase)) { continue; }

            string wert;

            if (thisColumn == chunkSpalte) {
                // Die Chunk-Spalte ist per ColumnsIncludingChunk zugleich in den
                // Unique-Definitionen — sie muss VOR den Unique-Spalten geprüft
                // werden und erhält einen Pool-Wert.
                wert = ZufallsChunk();
            } else if (uniqueColumns.Contains(thisColumn)) {
                wert = Zellwert(thisColumn);
            } else {
                wert = quelle.CellGetString(thisColumn);
            }

            filter.Add(new FilterItem(thisColumn, FilterType.Istgleich, wert));
        }

        var opr = ZeileAnlegen(filter, $"StressTest {user} Duplikat von {quelle.KeyName}");

        // Bei einer Sperre ein eigenes Ziel verwenden.
        if (opr.IsFailed && chunkSpalte is { IsDisposed: false } ziel && IstFremdeSperre(opr.FailedReason)) {
            filter[0] = new FilterItem(ziel, FilterType.Istgleich, EigenerChunk(0));
            opr = ZeileAnlegen(filter, $"StressTest {user} Duplikat von {quelle.KeyName} (eigener Chunk)");
        }

        if (opr.IsFailed || opr.Value is not RowItem neu) {
            prot.Write("ZEILE-DUP", ZeilenAnlageDetail(opr.FailedReason));
            return;
        }

        prot.Write("ZEILE-DUP", $"Quelle={quelle.KeyName} Neu={neu.KeyName} ok");
    }

    private void ActionZeileLoeschen() {
        tbl.WaitDiskOperationFinished();
        var rows = tbl.Row.ToArray();
        if (rows.Length == 0) { prot.Write("LÖSCHEN", "Keine Zeile vorhanden"); return; }

        var row = SchreibZeile(rows);
        var opr = tbl.Row.Remove(row, $"StressTest {user} Zeile löschen");

        if (opr.IsSuccessful) {
            prot.Write("LÖSCHEN", $"Key={row.KeyName} ok");
            return;
        }

        prot.Write("LÖSCHEN", IstFremdeSperre(opr.FailedReason)
            ? $"Key={row.KeyName} Sperre: {Logtext(opr.FailedReason)}"
            : $"Key={row.KeyName} FEHLER: {opr.FailedReason}");
    }

    /// <summary>
    /// Legt in einem Rutsch vier Zeilen an und löscht sie sofort wieder: übt das
    /// schnelle Anlegen und Löschen vor dem periodischen Speichern ab — die Sätze
    /// landen im Journal, ohne dass die Zeilen je einen Datenstand erreichen.
    /// </summary>
    private void ActionZeilenSchub() {
        tbl.WaitDiskOperationFinished();
        List<RowItem> angelegt = [];
        var bekannteKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var vorhandene in tbl.Row) { _ = bekannteKeys.Add(vorhandene.KeyName); }

        for (var i = 0; i < 4; i++) {
            var opr = NeueMussZeile($"StressTest {user} Zeilen-Schub {i + 1}");

            if (opr.IsFailed || opr.Value is not RowItem row) {
                prot.Write("ZEILEN-SCHUB", $"Anlegen {i + 1} {ZeilenAnlageDetail(opr.FailedReason)} BereitsAngelegt={angelegt.Count}");
                break;
            }

            // Bei einem Unique-Treffer liefert Add eine bestehende Zeile. Nur neue Schlüssel löschen.
            if (bekannteKeys.Add(row.KeyName)) { angelegt.Add(row); }
        }

        var gelöscht = 0;

        foreach (var row in angelegt) {
            var opr = tbl.Row.Remove(row, $"StressTest {user} Zeilen-Schub löschen");

            if (opr.IsFailed) {
                if (!IstFremdeSperre(opr.FailedReason)) { prot.Write("FEHLER", $"ZEILEN-SCHUB Löschen fehlgeschlagen: Key={row.KeyName} {opr.FailedReason}"); }

                continue;
            }

            gelöscht++;
        }

        prot.Write("ZEILEN-SCHUB", $"Angelegt={angelegt.Count} Gelöscht={gelöscht} Keys={string.Join(",", angelegt.Select(r => r.KeyName))}");
    }

    /// <summary>
    /// Liest alle Zellen einer Zufallszeile zweimal: raucht die Lesepfade über die
    /// kritischen Werte ab und prüft, dass der Datenstand beim Lesen stabil bleibt.
    /// </summary>
    private void ActionZeileVollLesen() {
        var rows = tbl.Row.ToArray();

        if (rows.Length == 0) { prot.Write("ZEILE-LESEN", "Keine Zeile vorhanden"); return; }

        var row = rows[random.Next(rows.Length)];
        var columns = tbl.Column.Where(c => c is { IsDisposed: false }).ToList();

        if (columns.Count == 0) { prot.Write("ZEILE-LESEN", "Keine Spalte vorhanden"); return; }

        var erst = columns.ToDictionary(c => c.KeyName, c => row.CellGetString(c), StringComparer.OrdinalIgnoreCase);
        var zweit = columns.ToDictionary(c => c.KeyName, c => row.CellGetString(c), StringComparer.OrdinalIgnoreCase);
        var instabil = erst.Count(kv => !string.Equals(zweit[kv.Key], kv.Value, StringComparison.Ordinal));
        var längste = erst.OrderByDescending(kv => kv.Value.Length).First();

        if (instabil > 0) { prot.Write("FEHLER", $"ZEILE-LESEN {instabil} Zellen ändern sich beim erneuten Lesen: Key={row.KeyName}"); }

        prot.Write("ZEILE-LESEN", $"Key={row.KeyName} ChunkId={row.ChunkId()} Zellen={erst.Count} Zeichen={erst.Sum(kv => kv.Value.Length)} Längste={längste.Key}={längste.Value.Length} Instabil={instabil}");
    }

    /// <summary>
    /// Schreibt einen Zufallswert oder Sonderzeichen und protokolliert den übernommenen Zellwert.
    /// </summary>
    private void ActionZelleAendern(bool sonderzeichen) {
        tbl.WaitDiskOperationFinished();
        var aktion = sonderzeichen ? "ZELLE-SPEZIAL" : "ZELLE";
        var rows = tbl.Row.ToArray();
        if (rows.Length == 0) { prot.Write(aktion, "Keine Zeile vorhanden"); return; }

        // Systemspalten sind nicht beschreibbar. Bool-Spalten vertragen nur Plus und Minus.
        List<ColumnItem> columns = [];
        foreach (var c in tbl.Column) {
            if (c is not { IsDisposed: false } || c.KeyName.StartsWith("SYS_", StringComparison.OrdinalIgnoreCase)) { continue; }
            if (sonderzeichen && IstBoolSpalte(c)) { continue; }
            columns.Add(c);
        }
        if (columns.Count == 0) { prot.Write(aktion, "Keine bearbeitbare Spalte vorhanden"); return; }

        var row = SchreibZeile(rows);
        var column = columns[random.Next(columns.Count)];
        var value = sonderzeichen ? SonderWerte[random.Next(SonderWerte.Length)] : Zellwert(column);
        var failed = row.CellSet(column, value, $"StressTest {user} {(sonderzeichen ? "Sonderzeichen" : "Zelle ändern")}");
        var zelle = $"Key={row.KeyName} Spalte={column.KeyName}";
        if (failed is { Length: > 0 }) {
            prot.Write(aktion, $"{zelle} {ZellDetail(failed)}");
            return;
        }

        // Umbrüche und überlange Eingaben können vom Spaltenformat angepasst werden.
        var gespeichert = row.CellGetStringCore(column);
        var eingabe = gespeichert == value ? string.Empty : $" Eingabe={Logtext(value)}";
        prot.Write(aktion, $"{zelle} Wert={Logtext(gespeichert)} Zeichen={gespeichert.Length}{eingabe} ok");
    }

    private void DoRandomAction() {
        if (tabellenVerlust) {
            tickCount++;

            // Herzschlag ohne Aktionen: Der Lauf bleibt beobachtbar, ohne die verlorene Tabelle zu berühren.
            if (tickCount % 15 == 0) { prot.Write("MELDUNG", "Tabelle nach NEU-LADEN verloren — Restlauf ohne Aktionen"); }
            return;
        }

        tickCount++;
        var value = random.Next(0, 50);
        var action = ActionOf(value);

        // Nur bei tatsächlich langen Ladezeiten Spielraum für die Abschlusssicherung
        // lassen. Kurze Ladevorgänge laufen bis zum letzten Tick mit.
        var ladeAktion = action is StressAction.TabelleNeuLaden or StressAction.AlleDatenLaden or StressAction.SchreibPruefung;
        var restlauf = runTime - DateTime.UtcNow.Subtract(startUtc);

        if (ladeAktion && längsteLadezeit > restlauf + TimeSpan.FromSeconds(30)) {
            // Nur zählen statt je Tick melden: Die Sammelzeile am Lauf-Ende hält das Protokoll lesbar.
            lock (schlussdrittelÜbersprungen) {
                _ = schlussdrittelÜbersprungen.TryGetValue(action.ToString(), out var bislang);
                schlussdrittelÜbersprungen[action.ToString()] = bislang + 1;
            }

            return;
        }

        if (!freezeReported && tbl.IsFreezed) {
            freezeReported = true;
            prot.Write("FEHLER", $"Tabelle eingefroren: {tbl.FreezedReason}");
        }

        var beginn = Stopwatch.GetTimestamp();
        Interlocked.Exchange(ref aktionsBezeichner, action.ToString());
        Interlocked.Exchange(ref aktionsStartUtcTicks, DateTime.UtcNow.Ticks);

        try {
            WarteAufNachladen();
            switch (action) {
                case StressAction.NeueZeile: ActionNeueZeile(); break;
                case StressAction.ZeileLoeschen: ActionZeileLoeschen(); break;
                case StressAction.ZelleAendern: ActionZelleAendern(false); break;
                case StressAction.MasterSetzen: ActionMasterSetzen(); break;
                case StressAction.Komplettierung: ActionKomplettierung(); break;
                case StressAction.ScriptErstellen: ActionScriptErstellen(); break;
                case StressAction.AlleDatenLaden: ActionAlleDatenLaden(); break;
                case StressAction.SpalteAnlegen: ActionSpalteAnlegen(); break;
                case StressAction.SpalteLoeschen: ActionSpalteLoeschen(); break;
                case StressAction.ZelleSonderzeichen: ActionZelleAendern(true); break;
                case StressAction.ZeileDuplizieren: ActionZeileDuplizieren(); break;
                case StressAction.SpalteMetadaten: ActionSpalteMetadaten(); break;
                case StressAction.SortierungPruefen: ActionSortierungPruefen(); break;
                case StressAction.DuplikatePruefen: ActionDuplikatePruefen(); break;
                case StressAction.ScriptLoeschen: ActionScriptLoeschen(); break;
                case StressAction.KonsistenzPruefen: ActionKonsistenzPruefen(); break;
                case StressAction.CsvExportPruefen: ActionCsvExportPruefen(); break;
                case StressAction.ChunkWechsel: ActionChunkWechsel(); break;
                case StressAction.SchreibPruefung: ActionSchreibPruefung(); break;
                case StressAction.UniqueVerletzung: ActionUniqueVerletzung(); break;
                case StressAction.FilterPruefung: ActionFilterPruefung(); break;
                case StressAction.ZeilenSchub: ActionZeilenSchub(); break;
                case StressAction.ZeileVollLesen: ActionZeileVollLesen(); break;
                case StressAction.TabelleNeuLaden: _ = ActionTabelleNeuLaden(); break;
                case StressAction.ScriptAusfuehren: ActionScriptAusfuehren(); break;
                case StressAction.SpeicherStand: ActionSpeicherStand(); break;
                default: prot.Write("UNBEKANNT", "Zufallswert " + value); break;
            }
        } catch (Exception ex) {
            var wurzel = ex.InnerException is { } ie ? $"{ex.GetType().Name} → {ie.GetType().Name}" : ex.GetType().Name;
            var ursprung = "kein Stack";

            if (ex.StackTrace is { Length: > 0 } st) {
                var stZeilen = st.Replace("\r", string.Empty).Split('\n');
                ursprung = stZeilen[0].Trim();
                foreach (var zeile in stZeilen) {
                    if (zeile.Contains("BlueBasics", StringComparison.Ordinal) || zeile.Contains("BlueTable", StringComparison.Ordinal)) {
                        ursprung = zeile.Trim();
                        break;
                    }
                }
            }

            prot.Write("FEHLER", $"Aktion={action} Zufallswert={value} Typ={wurzel} Meldung={ex.Message} Ursprung={ursprung} Aufrufstack={Develop.DiagStack()}");
        } finally {
            if (ladeAktion) {
                var dauer = Stopwatch.GetElapsedTime(beginn);
                if (dauer > längsteLadezeit) { längsteLadezeit = dauer; }
            }
            Interlocked.Exchange(ref aktionsBezeichner, string.Empty);
            Interlocked.Exchange(ref aktionsStartUtcTicks, 0);
        }
    }

    private int Finish() {
        lock (schlussdrittelÜbersprungen) {
            if (schlussdrittelÜbersprungen.Count > 0) {
                var text = string.Join(", ", schlussdrittelÜbersprungen.OrderBy(k => k.Key).Select(k => k.Key + "=" + k.Value));
                prot.Write("SCHLUSSDRITTEL", $"übersprungene Aktionen: {text}");
            }
        }

        if (tabellenVerlust) {
            prot.Write("ENDE", $"Tabelle verloren (NEU-LADEN) — Ticks={tickCount} Ende nach {runTime.TotalMinutes:0} Minuten");
            return 1;
        }

        _ = FlushChanges("Programmende");
        Interlocked.Exchange(ref aktionsBezeichner, "Freigabe");
        Interlocked.Exchange(ref aktionsStartUtcTicks, DateTime.UtcNow.Ticks);
        WriteFragmentStatistik();
        var bilanz = $"Zeilen={tbl.Row.Count} Spalten={tbl.Column.Count} Scripte={tbl.EventScript.Count} Ticks={tickCount}";
        tbl.Dispose();
        prot.Write("ENDE", $"{bilanz} {(prot.HasErrors ? "fehlerhaftes" : "reguläres")} Ende nach {runTime.TotalMinutes:0} Minuten");
        return prot.HasErrors ? 1 : 0;
    }

    private bool FlushChanges(string reason) {
        var vorher = Interlocked.Exchange(ref aktionsBezeichner, "Speichern " + reason);
        var start = Interlocked.Exchange(ref aktionsStartUtcTicks, DateTime.UtcNow.Ticks);
        try {
            WarteAufNachladen();
            RowCollection.InvalidatedRowsManager.DoAllInvalidatedRows(null, true, null);
            var opr = tbl.Save();
            tbl.WaitDiskOperationFinished();

            // Bei ausstehender Speicherung einmal nachziehen und erst den endgültigen Stand bewerten.
            if (opr.IsSuccessful && tbl.SaveRequired) {
                Thread.Sleep(3000);
                opr = tbl.Save();
                tbl.WaitDiskOperationFinished();
            }

            if (opr.IsFailed || tbl.IsFreezed || tbl.SaveRequired) {
                var grund = tbl.IsFreezed ? tbl.FreezedReason : "SaveRequired bleibt aktiv";
                if (opr.IsFailed) { grund = opr.FailedReason; }
                var sperren = ForeignLockedChunkIds(tbl.Filename, user);
                var hinweis = sperren.Count > 0 ? $" (fremde Edit-Sperren: {string.Join(",", sperren)})" : string.Empty;
                prot.Write("FEHLER", $"SPEICHERN {reason}: {grund}{hinweis}");
                return false;
            }

            prot.Write("SPEICHERN", $"{reason}: ok");
            return true;
        } catch (Exception ex) {
            prot.Write("FEHLER", $"SPEICHERN {reason} Typ={ex.GetType().Name} Meldung={ex.Message}");
            return false;
        } finally {
            Interlocked.Exchange(ref aktionsBezeichner, vorher);
            Interlocked.Exchange(ref aktionsStartUtcTicks, start);
        }
    }

    /// <summary>
    /// Kürzt einen Wert fürs Protokoll und ersetzt das Trennzeichen der Protokollzeile.
    /// </summary>
    private static string Logtext(string text) => (text.Length > 80 ? text[..60] + "..." : text).Replace('|', '/');

    /// <summary>
    /// Detail-Text für eine nicht erfolgte Zell-Änderung: Fremde Edit-Sperren,
    /// Fremd-Einspielungen und Unique-Verweigerungen sind erwartete Schutzzustände
    /// des Mehrbenutzer-Betriebs und kein FEHLER; alles andere bleibt ein FEHLER-Detail.
    /// </summary>
    private static string ZellDetail(string failed) {
        if (failed.StartsWith("Der Chunk '", StringComparison.Ordinal)) { return "Sperre: " + Logtext(failed); }
        if (IstFremdeSperre(failed)) { return "Sperre (Fremd-Einspielung): " + Logtext(failed); }
        if (failed.Contains("einzigartig", StringComparison.OrdinalIgnoreCase)) { return "Verweigert (Unique): " + Logtext(failed); }
        return "FEHLER: " + Logtext(failed);
    }

    /// <summary>
    /// True, wenn der Grund einer Verweigerung eine fremde Edit-Sperre oder eine
    /// laufende Fremd-Einspielung ist — legitime Nebenläufigkeitsfälle, kein Fehler.
    /// Der Sperrentext kann je Pfad mit einem Präfix stehen (z. B. "Neue Zeilen nicht möglich: …").
    /// </summary>
    private static bool IstFremdeSperre(string? reason) => reason is { Length: > 0 } r && (
        r.Contains("Der Chunk '", StringComparison.Ordinal) ||
        r.Contains("spielt gerade fremde Daten ein", StringComparison.Ordinal));

    /// <summary>
    /// Detail für eine abgelehnte Zeilen-Anlage: Fremde Edit-Sperren und
    /// Unique-Verweigerungen sind erwartete Schutzzustände des Mehrbenutzer-Betriebs;
    /// alles andere bleibt ein FEHLER-Detail samt Skript-Diagnose. Die gewollte
    /// Skript-Sperre (gespeicherte Skript-Fehler bis zur Admin-Freigabe) läuft
    /// kompakt — die volle Diagnose erscheint nur beim ersten Auftreten, sonst flutet das Protokoll.
    /// </summary>
    private string ZeilenAnlageDetail(string? failedReason) {
        if (IstFremdeSperre(failedReason)) { return "Sperre: " + Logtext(failedReason ?? string.Empty); }

        if (failedReason is { Length: > 0 } f && f.Contains("einzigartig", StringComparison.OrdinalIgnoreCase)) { return "Verweigert (Unique): " + Logtext(f); }

        if (failedReason is { Length: > 0 } sperre && sperre.Contains("Skripte nicht ausführbar", StringComparison.Ordinal)) {
            if (skriptSperreDiagnoseGeloggt) { return "FEHLER: Skripte gesperrt (gespeicherte Skript-Fehler, Admin-Freigabe ausständig)"; }

            skriptSperreDiagnoseGeloggt = true;
            return "FEHLER: " + sperre + SkriptDiagnoseBei(sperre);
        }

        return "FEHLER: " + failedReason + SkriptDiagnoseBei(failedReason ?? string.Empty);
    }

    /// <summary>
    /// True, wenn die Master-Zeit (erste 2 Minuten) abgelaufen ist: Master setzen und Komplettierung laufen dann als Idle.
    /// </summary>
    private bool MasterIdle() => DateTime.UtcNow.Subtract(startUtc) >= masterTime;

    private string RandomValue() => $"{user}-{DateTime.Now:HHmmss.fff}-{random.Next(1000, 9999)}";

    /// <summary>
    /// True bei Bool-Spalten (lesend oder schreibend): Diese dürfen nur Plus/Minus
    /// enthalten — Zufallstexte würden beim Parsen unbekannte Warnungen erzeugen.
    /// </summary>
    private static bool IstBoolSpalte(ColumnItem column) => column.ScriptType is ScriptType.Bool or ScriptType.Bool_Readonly;

    /// <summary>
    /// Zellwert für eine Spalte: Bool-Spalten erhalten gültige Plus/Minus-Werte
    /// (Zufallstexte würden später beim Parsen unbekannte Warnungen erzeugen),
    /// die Chunk-Spalte einen Pool-Wert, alles andere den Zufallswert.
    /// </summary>
    private string Zellwert(ColumnItem column) {
        if (column == ChunkSpalte()) { return ZufallsChunk(); }
        if (IstBoolSpalte(column)) { return random.Next(2) == 0 ? "+" : "-"; }
        return RandomValue();
    }

    /// <summary>
    /// Die Chunk-Spalte der Tabelle oder null, wenn keine vorhanden ist.
    /// </summary>
    private ColumnItem? ChunkSpalte() => tbl.Column.ChunkValueColumn is { IsDisposed: false } c ? c : null;

    /// <summary>
    /// Muss-Spalten-Wert beim Zeilen-Anlegen: die Chunk-Spalte erhält den
    /// übergebenen Wert oder, falls leer, einen Pool-Wert; alles andere den
    /// AutoCorrect-geprüften Zufallswert mit Benutzer-Stempel. Der Wert wird
    /// bewusst so übernommen, wie das System ihn speichern würde — kollabiert
    /// AutoCorrect das Format (z. B. zu leer), liefert der Get-or-Create-Pfad
    /// die bestehende Zeile statt einer Verweigerung.
    /// </summary>
    private string MussWert(ColumnItem column, ColumnItem? chunkSpalte, string chunkWert) {
        if (column == chunkSpalte) { return chunkWert is { Length: > 0 } ? chunkWert : ZufallsChunk(); }
        if (IstBoolSpalte(column)) { return random.Next(2) == 0 ? "+" : "-"; }

        return column.AutoCorrect(RandomValue(), true);
    }

    /// <summary>
    /// Legt eine Zeile an und füllt die Muss-Spalten (Erstspalte, Chunk- und
    /// Unique-Spalten) per Istgleich-Filter; die Chunk-Spalte wird vor den
    /// Unique-Spalten geprüft. Kollidiert die Anlage im Get-or-Create-Rennen
    /// zweier Benutzer, findet ein Zweitversuch die gewinnende Zeile. Rückgabe
    /// ist das Ergebnis mit der neuen bzw. gefundenen Zeile.
    /// </summary>
    private OperationResult NeueMussZeile(string kommentar) {
        var opr = NeueMussZeileCore(kommentar, string.Empty);

        // Unter Zehn-Benutzer-Last ist jeder Chunk-Ordner fast immer fremd-gesperrt
        // (EditLockSeconds), das Anlegen würde sonst nie ausgeübt. Ausweichwert: ein
        // eigener, frischer Chunk, in dem nur dieser Benutzer schreibt.
        if (opr.IsFailed && opr.FailedReason is { Length: > 0 } sperre && IstFremdeSperre(sperre)) {
            opr = NeueMussZeileCore(kommentar, EigenerChunk(0));
        }

        return opr;
    }

    /// <summary>
    /// Zwei Ausweichziele pro Sitzung erlauben Wechsel auch während fremder Sperren.
    /// </summary>
    private string EigenerChunk(int nummer) => $"Neu{user}{sitzung:000}{nummer}";

    /// <summary>
    /// Mischt Zeilen aus den eigenen Chunks mit zufälligen Zugriffen auf den Gesamtbestand.
    /// </summary>
    private RowItem SchreibZeile(RowItem[] rows) {
        if (tbl.IsChunked && random.Next(3) != 0) {
            var erster = EigenerChunk(0);
            var zweiter = EigenerChunk(1);
            var treffer = 0;
            RowItem? auswahl = null;
            foreach (var row in rows) {
                var wert = row.ChunkValue;
                if (!string.Equals(wert, erster, StringComparison.OrdinalIgnoreCase) && !string.Equals(wert, zweiter, StringComparison.OrdinalIgnoreCase)) { continue; }
                if (random.Next(++treffer) == 0) { auswahl = row; }
            }
            if (auswahl is not null) { return auswahl; }
        }
        return rows[random.Next(rows.Length)];
    }

    /// <summary>
    /// Ein Anlage-Versuch: Muss-Spalten-Filter bauen und Add rufen.
    /// </summary>
    private OperationResult NeueMussZeileCore(string kommentar, string chunkWert) {
        var chunkSpalte = ChunkSpalte();
        var ordered = tbl.Column.ToList();

        if (chunkSpalte is { IsDisposed: false } cvc) {
            ordered.Remove(cvc);
            ordered.Insert(0, cvc);
        }

        var uniqueColumns = tbl.Column.ColumnsUsedInUniqueDefinition();
        List<FilterItem> filter = [];

        foreach (var thisColumn in ordered) {
            if (thisColumn is not { IsDisposed: false }) { continue; }
            if (thisColumn.IsFirst || thisColumn.Value_for_Chunk != ChunkType.None || uniqueColumns.Contains(thisColumn)) {
                filter.Add(new FilterItem(thisColumn, FilterType.Istgleich, MussWert(thisColumn, chunkSpalte, chunkWert)));
            }
        }

        return ZeileAnlegen(filter, kommentar);
    }

    /// <summary>
    /// Wartet begrenzt, bis der laufende Abgleich die Zeilen und Spalten wieder freigibt.
    /// </summary>
    private void WarteAufNachladen() {
        if (!tbl.IsDataReloading) { return; }
        var start = Stopwatch.GetTimestamp();
        while (tbl.IsDataReloading) {
            if (Stopwatch.GetElapsedTime(start).TotalSeconds >= 10) {
                throw new TimeoutException("Nachladen nach zehn Sekunden noch nicht abgeschlossen.");
            }
            Thread.Sleep(20);
        }
    }

    /// <summary>
    /// Wiederholt die Anlage mit denselben Werten, wenn die Vorprüfung während eines Abgleichs scheitert.
    /// </summary>
    private OperationResult ZeileAnlegen(List<FilterItem> filter, string kommentar) {
        var werte = filter.ToArray();
        var opr = tbl.Row.Add(werte, kommentar);
        if (opr.IsSuccessful || opr.FailedReason is not { Length: > 0 } grund) { return opr; }

        if (grund.Contains("Änderungen werden nachgeladen", StringComparison.Ordinal) ||
            grund.Contains("Speicherung oder Nachladen läuft", StringComparison.Ordinal)) {
            tbl.WaitDiskOperationFinished();
            WarteAufNachladen();
        } else if (opr.IsRetryable && grund.Contains("einzigartig", StringComparison.OrdinalIgnoreCase)) {
            // Bei einer Unique-Kollision kann der Zweitversuch die Gewinnerzeile übernehmen.
            Thread.Sleep(250);
        } else {
            return opr;
        }

        prot.Write("WIEDERHOLUNG", $"{kommentar}: {Logtext(grund)}");
        return tbl.Row.Add(werte, kommentar);
    }

    /// <summary>
    /// Zufälliger Chunk-Pool-Wert, möglichst verschieden vom bisherigen Wert.
    /// </summary>
    private string ZufallsChunk(string bisher) {
        var neu = ZufallsChunk();

        if (string.Equals(neu, bisher, StringComparison.OrdinalIgnoreCase)) { neu = ChunkWerte[(Array.IndexOf(ChunkWerte, neu) + 1) % ChunkWerte.Length]; }

        if (IstFremdeSperre(tbl.IsValueEditable(neu))) {
            return string.Equals(bisher, EigenerChunk(0), StringComparison.OrdinalIgnoreCase) ? EigenerChunk(1) : EigenerChunk(0);
        }
        return neu;
    }

    /// <summary>
    /// Zufälliger Chunk-Pool-Wert.
    /// </summary>
    private string ZufallsChunk() => ChunkWerte[random.Next(ChunkWerte.Length)];

    /// <summary>
    /// Führt zehn Minuten lang versetzte Aktionen im Zwei-Sekunden-Takt aus.
    /// </summary>
    public int Run() {
        startUtc = DateTime.UtcNow;
        prot.Write("START", $"Laufzeit={runTime.TotalMinutes:0}min Masterzeit={masterTime.TotalMinutes:0}min Zeilen={tbl.Row.Count} Spalten={tbl.Column.Count} Master={tbl.MasterUser}");

        _ = int.TryParse(user.Length > 1 ? user[1..] : string.Empty, out var eigenNummer);
        timer = new System.Threading.Timer(TimerTick, null, 2000 + eigenNummer * 200, 2000);

        aktionsThread = Thread.CurrentThread;
        var wächter = new Thread(TickWächterSchleife) {
            IsBackground = true,
            Name = "TickWächter"
        };
        wächter.Start();

        try {
            while (DateTime.UtcNow.Subtract(startUtc) < runTime) {
                if (!tickSignal.WaitOne(1000)) { continue; }
                DoRandomAction();

                // Auch bei übersprungenen Aktionen alle 15 Ticks speichern.
                if (!tabellenVerlust && tickCount % 15 == 0) { _ = FlushChanges("periodisch"); }
            }

            return Finish();
        } finally {
            StopTimer();
            wächterBeenden.Set();
            if (wächter.Join(3000)) { wächterBeenden.Dispose(); }
        }
    }

    /// <summary>
    /// Meldet ab 60 Sekunden die laufende Aktion, ihre Dauer und den Thread-Zustand.
    /// </summary>
    private void TickWächterSchleife() {
        var letzteMeldung = string.Empty;
        var letzteAktion = string.Empty;

        while (!wächterBeenden.Wait(10000)) {
            var bezeichner = Interlocked.CompareExchange(ref aktionsBezeichner, string.Empty, null);

            if (bezeichner is not { Length: > 0 }) { letzteMeldung = string.Empty; letzteAktion = string.Empty; continue; }

            var startTicks = Interlocked.Read(ref aktionsStartUtcTicks);

            if (startTicks == 0) { continue; }

            var dauer = DateTime.UtcNow - new DateTime(startTicks, DateTimeKind.Utc);

            if (dauer < TimeSpan.FromSeconds(60)) { continue; }

            var meldung = $"Aktion={bezeichner} läuft seit {dauer.TotalSeconds:0}s";
            var ersteWarnung = !string.Equals(bezeichner, letzteAktion, StringComparison.Ordinal);
            var zustand = ersteWarnung ? ZustandOf(aktionsThread) : string.Empty;

            if (!string.Equals(meldung, letzteMeldung, StringComparison.Ordinal)) {
                letzteMeldung = meldung;
                letzteAktion = bezeichner;
                prot.Write("MELDUNG", $"Warning: {meldung}{(zustand is { Length: > 0 } ? " ThreadZustand: " + zustand : string.Empty)}");
            }
        }
    }

    /// <summary>
    /// Liest den Zustand des Aktions-Threads: WaitSleepJoin heißt blockiert (Sperre/Nachladen),
    /// Running heißt rechnend (Skript-Arbeit). Diagnose-only.
    /// </summary>
    private static string ZustandOf(Thread? thread) {
        if (thread is not { IsAlive: true }) { return "Thread beendet"; }

        try {
            return "T" + thread.ManagedThreadId + "=" + thread.ThreadState;
        } catch {
            return "Zustand nicht lesbar";
        }
    }

    private void StopTimer() {
        if (timer is not { } t) { return; }
        _ = t.Change(Timeout.Infinite, Timeout.Infinite);
        t.Dispose();
        timer = null;
    }

    /// <summary>
    /// Nicht veränderte Stress-Spalten (STRESS_-Präfix) der Tabelle.
    /// </summary>
    private IEnumerable<ColumnItem> StressSpalten() => tbl.Column.Where(c => c is { IsDisposed: false } && c.KeyName.StartsWith("STRESS_", StringComparison.OrdinalIgnoreCase));

    private void TimerTick(object? state) {
        _ = state;
        tickSignal.Set();
    }

    /// <summary>
    /// Protokolliert die Fragment-Dateien im Arbeitsverzeichnis: Kopf-Snapshots,
    /// Journale sowie die System- und Daten-Ordner der Tabelle (je Ordner die
    /// Datei-Anzahl — so ist die Chunk-Verteilung im Protokoll nachweisbar).
    /// </summary>
    private void WriteFragmentStatistik() {
        if (tbl.Filename is not { Length: > 0 } dateiName) { return; }

        var basis = dateiName.FilePath() + dateiName.FileNameWithoutSuffix() + "\\";
        if (!Directory.Exists(basis)) { return; }

        var headOrdner = basis + "_Head\\";
        var kopfDateien = Directory.Exists(headOrdner)
            ? Directory.GetFiles(headOrdner, "*", SearchOption.TopDirectoryOnly)
            : [];

        // Neue Kopf-Snapshots und -Journale (.snp/.frg) liegen im _Head-Ordner,
        // Legacy-Stände (.tbls/.tblf) noch direkt im Arbeitsverzeichnis.
        var snaps = 0;
        var journale = 0;

        foreach (var f in kopfDateien) {
            switch (f.FileSuffix().ToLowerInvariant()) {
                case "snp": snaps++; break;
                case "frg": journale++; break;
            }
        }

        foreach (var f in Directory.GetFiles(basis, "*", SearchOption.TopDirectoryOnly)) {
            switch (f.FileSuffix().ToLowerInvariant()) {
                case "tbls": snaps++; break;
                case "tblf": journale++; break;
            }
        }

        var (zeilenOrdnerGesamt, zeilenOrdnerLeer, systemOrdner, datenOrdner) = OrdnerStatistik(basis);

        var detail = zeilenOrdnerGesamt > 0 ? $" Zeilenordner={zeilenOrdnerGesamt} Leer={zeilenOrdnerLeer}" : string.Empty;
        var datenDetail = datenOrdner.Count > 0 ? " Daten: " + string.Join(" ", [.. datenOrdner.Take(40)]) : string.Empty;

        prot.Write("FRAGMENTE", $"Layout=ChunkFragment Snapshots={snaps} Journale={journale}{detail} " + string.Join(" ", systemOrdner) + datenDetail);
    }

    /// <summary>
    /// Zählt die Chunk-Ordner: System-Ordner („_“-Präfix) je Datei-Anzahl,
    /// Daten-Ordner gesamt, leer und je Datei-Anzahl. Der _Head-Ordner der
    /// Kopf-Fragmente zählt nicht als Chunk-Ordner.
    /// </summary>
    private static (int Gesamt, int Leer, List<string> SystemOrdner, List<string> DatenOrdner) OrdnerStatistik(string basis) {
        List<string> systemOrdner = [];
        List<string> datenOrdner = [];
        var zeilenOrdnerGesamt = 0;
        var zeilenOrdnerLeer = 0;

        foreach (var dir in Directory.GetDirectories(basis)) {
            var name = Path.GetFileName(dir.TrimEnd(Path.DirectorySeparatorChar));

            if (name.Equals("_Head", StringComparison.OrdinalIgnoreCase)) { continue; }

            var dateien = Directory.GetFiles(dir, "*", SearchOption.AllDirectories);

            if (name.Length > 0 && name[0] == '_') {
                systemOrdner.Add($"{name}={dateien.Length}");
                continue;
            }

            zeilenOrdnerGesamt++;
            datenOrdner.Add($"{name}={dateien.Length}");

            if (dateien.Length == 0) { zeilenOrdnerLeer++; }
        }

        systemOrdner.Sort(StringComparer.Ordinal);
        datenOrdner.Sort(StringComparer.Ordinal);
        return (zeilenOrdnerGesamt, zeilenOrdnerLeer, systemOrdner, datenOrdner);
    }

    #endregion
}
