// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueTable.ColumnFormats;
using System.Globalization;
using System.IO;
using System.Threading;

namespace BlueTable.Tests;

/// <summary>
/// Feldtest zur Selbst-Anforderung von Chunk-Rechten bzw. des Tabellen-Masters: 100 Zeilen
/// (fünf Chunks × 20 bzw. ohne Chunk-Spalte) werden angelegt und manuell um eine Stunde
/// gealtert — die Fragment-Dateien per Umbenennen, das Zeilen-Datum per Systemspalten-Stempel.
/// Nach dem Neuladen wird der Benutzer gewechselt, sodass die Zeilen fremd und verwaist sind.
/// Sechs Prüfungen: Mit Skript müssen alle Zeilen selbstständig durchgerechnet werden (über
/// Chunk-Schreibrechte bzw. Tabellen-Master); ohne Skript und mit einem künstlich zu langsamen
/// Skript (10 Minuten) darf nichts geschehen — keine neuen Chunk-Dateien bzw. Undo-Einträge.
/// </summary>
[TestClass]
public class RowCalcRightsTests {

    #region Fields

    private const string ScriptName = "RowCalc";

    /// <summary>
    /// Test-Skript: trägt den Marker 'ok' in die Notiz-Spalte der jeweiligen Zeile.
    /// </summary>
    private const string SkriptText = "notiz = \"ok\";";

    /// <summary>
    /// Fester Pool von Chunk-Werten: genau fünf Chunks, je 20 Zeilen.
    /// </summary>
    private static readonly string[] ChunkWerte = ["Alpha", "Beta", "Gamma", "Delta", "Epsilon"];

    private const int ZeilenJeChunk = 20;

    /// <summary>
    /// Der Aufbau-Benutzer; nach dem Neuladen wird auf den Prüf-Benutzer gewechselt.
    /// </summary>
    private const string AufbauBenutzer = "RCUSER";

    private const string PrüfBenutzer = "RCUSERW";

    /// <summary>
    /// Zeit, um die alle Fragment-Dateien (per Umbenennen) und die Zeilen-Daten (per Stempel)
    /// in die Vergangenheit geschoben werden: Die Edit-Sperre läuft ab und die fremden Zeilen
    /// gelten als verwaist (älter als MyRowLost), bleiben aber unter der Aufräum-Schwelle.
    /// </summary>
    private static readonly TimeSpan Alter = TimeSpan.FromMinutes(60);

    /// <summary>
    /// Wartezeit der Selbst-Durchrechnung im Chunk-Fall: Chunk-Rechte sind sofort beantragbar.
    /// </summary>
    private static readonly TimeSpan PrüfZeitChunk = TimeSpan.FromMinutes(3);

    /// <summary>
    /// Wartezeit im Master-Fall: Der eigene Master-Anspruch entsteht beim Laden und ist wegen
    /// des Propagations-Schutzes (MasterTry = 7 Minuten) frühestens danach für die Übernahme
    /// verwaister Zeilen vertrauenswürdig — drei Minuten sind konstruktionsbedingt unerreichbar.
    /// Zusätzlich arbeitet der Master fensterweise: Das Tick-Nachladen kommt alle 3 Minuten
    /// (RefreshOnTickTicks) und setzt dabei die Frische (DataFreshEnough, 1 Minute), in der
    /// allein Zeilen übernommen werden. Zwei Fenster liegen dadurch bei ~9 und ~12 Minuten,
    /// je Fenster werden rund 60 Zeilen durchgerechnet — 14 Minuten decken beide ab.
    /// </summary>
    private static readonly TimeSpan PrüfZeitMaster = TimeSpan.FromMinutes(14);

    /// <summary>
    /// Wartezeit der Negativ-Prüfungen: In diesem Fenster darf nichts geschehen.
    /// </summary>
    private static readonly TimeSpan BeobachtZeit = TimeSpan.FromMinutes(3);

    /// <summary>
    /// Künstliche Skript-Laufzeit der Langsam-Variante: 10 Minuten.
    /// </summary>
    private const long LangsameLaufzeitMs = 10 * 60 * 1000;

    /// <summary>
    /// Messungen der Langsam-Variante: über 20, damit das Skript als zu lang gilt.
    /// </summary>
    private const int LangsameMessungen = 25;

    /// <summary>
    /// Die im Test geforderte Edit-Sperre (Sekunden): Claims müssen Ablauf und Erneuerung wirklich üben.
    /// </summary>
    private const int EditLockSekunden = 300;

    private static int GesamtZeilen => ChunkWerte.Length * ZeilenJeChunk;

    #endregion

    #region Methods

    /// <summary>
    /// Positive Prüfung mit Chunk-Spalte: alle 100 Zeilen müssen sich selbstständig durchrechnen.
    /// </summary>
    [TestMethod]
    public void Selbstrechnung_Mit_Chunk_Alle_Zeilen_Durchgerechnet() {
        LaufeUndPrüfe("RowCalc_Mit_Chunk_Skript", true, true, false);
    }

    /// <summary>
    /// Positive Prüfung ohne Chunk-Spalte: alle 100 Zeilen müssen sich selbstständig durchrechnen.
    /// </summary>
    [TestMethod]
    public void Selbstrechnung_Ohne_Chunk_Alle_Zeilen_Durchgerechnet() {
        LaufeUndPrüfe("RowCalc_Ohne_Chunk_Skript", false, true, false);
    }

    /// <summary>
    /// Negativ-Prüfung mit Chunk-Spalte und ohne Skript: keine neuen Chunk-Dateien.
    /// </summary>
    [TestMethod]
    public void Ohne_Skript_Mit_Chunk_Keine_Neuen_Chunk_Dateien() {
        LaufeUndPrüfe("RowCalc_Mit_Chunk_OhneSkript", true, false, false);
    }

    /// <summary>
    /// Negativ-Prüfung ohne Chunk-Spalte und ohne Skript: keine neuen Undo-Einträge.
    /// </summary>
    [TestMethod]
    public void Ohne_Skript_Ohne_Chunk_Keine_Neuen_Undo_Eintraege() {
        LaufeUndPrüfe("RowCalc_Ohne_Chunk_OhneSkript", false, false, false);
    }

    /// <summary>
    /// Negativ-Prüfung mit Chunk-Spalte und zu langsamem Skript: keine neuen Chunk-Dateien.
    /// </summary>
    [TestMethod]
    public void Langsames_Skript_Mit_Chunk_Keine_Neuen_Chunk_Dateien() {
        LaufeUndPrüfe("RowCalc_Mit_Chunk_Langsam", true, true, true);
    }

    /// <summary>
    /// Negativ-Prüfung ohne Chunk-Spalte und zu langsamem Skript: keine neuen Undo-Einträge.
    /// </summary>
    [TestMethod]
    public void Langsames_Skript_Ohne_Chunk_Keine_Neuen_Undo_Eintraege() {
        LaufeUndPrüfe("RowCalc_Ohne_Chunk_Langsam", false, true, true);
    }

    /// <summary>
    /// Führt einen kompletten Lauf aus und lässt die Probleme über Assert.Fail sichtbar werden:
    /// Tabelle aufbauen und speichern, Fragment-Dateien und Zeilen-Datum altern, neu laden,
    /// Skript (je Variante) einrichten, Benutzer wechseln und die Variante prüfen.
    /// </summary>
    private static void LaufeUndPrüfe(string layoutName, bool withChunk, bool mitSkript, bool langsam) {
        var dir = TestDirs.NewLayoutFolder(layoutName);
        var mainFile = Path.Combine(dir, "rc" + TestSetup.RunId + ".btb");
        List<string> problems = [];
        Table? tbl = null;
        var originalUser = Generic.UserName;
        var originalLock = SaveableFile.EditLockSeconds;

        try {
            // Realistische Edit-Sperre: Die gealterten Dateien müssen per Claim neu angefordert
            // werden; mit EditLockSeconds = 0 würde der Rechte-Cache sofort ablaufen.
            SaveableFile.EditLockSeconds = EditLockSekunden;
            Generic.UserName = AufbauBenutzer;

            var aufbauFehler = BaueTabelle(mainFile, withChunk, problems);

            if (aufbauFehler is { Length: > 0 }) {
                problems.Add(aufbauFehler);
                Assert.Fail(JoinProblems(problems) + "\r\nOrdner behalten: " + dir);
                return;
            }

            var alterFehler = AlteriereFragmente(mainFile);

            if (alterFehler is { Length: > 0 }) {
                problems.Add(alterFehler);
                Assert.Fail(JoinProblems(problems) + "\r\nOrdner behalten: " + dir);
                return;
            }

            tbl = TableAccess.LoadExisting(mainFile, problems);

            if (tbl is null) {
                Assert.Fail(JoinProblems(problems) + "\r\nOrdner behalten: " + dir);
                return;
            }

            var bestandFehler = PrüfeBestand(tbl, withChunk);

            if (bestandFehler is { Length: > 0 }) {
                problems.Add(bestandFehler);
                tbl.Dispose();
                Assert.Fail(JoinProblems(problems) + "\r\nOrdner behalten: " + dir);
                return;
            }

            if (mitSkript) {
                var scriptFehler = FügeSkriptHinzu(tbl, langsam);

                if (scriptFehler is { Length: > 0 }) {
                    problems.Add(scriptFehler);
                    tbl.Dispose();
                    Assert.Fail(JoinProblems(problems) + "\r\nOrdner behalten: " + dir);
                    return;
                }
            }

            // Der Benutzerwechsel nach dem erneuten Laden macht die Aufbau-Zeilen fremd:
            // Die Durchrechnung kann nur noch über Chunk-Rechte bzw. Tabellen-Master laufen.
            Generic.UserName = PrüfBenutzer;

            if (!withChunk) {
                // Ohne Chunk-Spalte läuft die Übernahme der fremden Zeilen über den
                // Tabellen-Master: Der Prüf-Benutzer beansprucht den Master neu — der
                // Aufbau-Anspruch endet mit dem Verwerfen der Aufbau-Instanz.
                tbl.MasterMe();
            }

            // Ladebedingte Schreibvorgänge (Master-Anspruch, Komplettierung) abschließen,
            // damit die Negativ-Prüfungen eine stabile Basislinie messen.
            tbl.WaitDiskOperationFinished();
            Thread.Sleep(3000);

            if (mitSkript && !langsam) {
                WarteAufDurchrechnung(tbl, mainFile, withChunk, problems);
            } else {
                PrüfeUnverändert(tbl, mainFile, withChunk, langsam, problems);
            }

            if (problems.Count > 0) { Assert.Fail(JoinProblems(problems) + "\r\nOrdner behalten: " + dir); }
        } finally {
            if (tbl is { IsDisposed: false } restTabelle) {
                // Hintergrund-Arbeit der Zeilen-Verarbeitung auslaufen lassen, damit der
                // Teardown die Tabelle nicht mitten in einem Skript-/Speicherlauf freigibt.
                RowCollection.InvalidatedRowsManager.DoAllInvalidatedRows(null, true, null);
                restTabelle.WaitDiskOperationFinished();
                Thread.Sleep(1000);
                restTabelle.Dispose();
            }

            Generic.UserName = originalUser;
            SaveableFile.EditLockSeconds = originalLock;
            if (!TestDirs.KeepRequested()) { TestDirs.TryDeleteFolder(dir); }
        }
    }

    /// <summary>
    /// Erstellt die Tabelle: Spalten name/notiz (und chunk), Systemspalten via EnableScript,
    /// 100 Zeilen mit gealtertem Zeilen-Datum; ohne Chunk-Spalte zusätzlich MasterMe.
    /// Liefert leer bei Erfolg, sonst den Fehlertext.
    /// </summary>
    private static string BaueTabelle(string mainFile, bool withChunk, List<string> problems) {
        RowCollection.FailedRows.Clear();
        RowCollection.InvalidatedRowsManager.DoAllInvalidatedRows(null, true, null);

        var opr = Table.Create(mainFile, null);

        if (opr.IsFailed) { return "Anlegen fehlgeschlagen: " + opr.FailedReason; }

        var tbl = TableAccess.LoadExisting(mainFile, problems);

        if (tbl is null) { return "Tabelle nach dem Anlegen nicht ladbar"; }

        var format = TableFactory.TextOneLineFormat();

        if (format is null) {
            tbl.Dispose();
            return "Format 'TextOneLine' nicht gefunden.";
        }

        var nameSpalte = tbl.Column.Add("name", "Name", format, string.Empty);
        var notizSpalte = tbl.Column.Add("notiz", "Notiz", format, string.Empty);

        if (nameSpalte is null || notizSpalte is null) {
            tbl.Dispose();
            return "Spalten konnten nicht angelegt werden.";
        }

        ColumnItem? chunkSpalte = null;

        if (withChunk) {
            chunkSpalte = tbl.Column.Add("chunk", "Chunk", format, string.Empty);

            if (chunkSpalte is not { IsDisposed: false } cvc) {
                tbl.Dispose();
                return "Chunk-Spalte konnte nicht angelegt werden.";
            }

            cvc.Value_for_Chunk = ChunkType.ByName;
            tbl.Column.GetSystems();
        }

        tbl.EnableScript();

        var alter = DateTime.UtcNow.Subtract(Alter);

        for (var c = 0; c < ChunkWerte.Length; c++) {
            for (var r = 0; r < ZeilenJeChunk; r++) {
                var fehler = LegeZeileAn(tbl, nameSpalte, notizSpalte, chunkSpalte, ChunkWerte[c], $"Zeile-{c:00}-{r:00}", alter);

                if (fehler is { Length: > 0 }) {
                    tbl.Dispose();
                    return fehler;
                }
            }
        }

        if (tbl.Row.Count != GesamtZeilen) {
            tbl.Dispose();
            return $"Nur {tbl.Row.Count} von {GesamtZeilen} Zeilen angelegt.";
        }

        if (!withChunk) {
            // Ohne Chunk-Spalte entscheidet der Tabellen-Master über die Übernahme: Der
            // Anspruch aus dem Aufbau wird durch das Alterungs-Renaming älter als
            // MasterClaimMinutes, sodass das Neuladen selbstständig zum Master werden darf.
            tbl.MasterMe();
        }

        RowCollection.InvalidatedRowsManager.DoAllInvalidatedRows(null, true, null);

        var saveFehler = TableAccess.SaveAndWait(tbl);
        tbl.Dispose();

        return saveFehler is { Length: > 0 } ? "Speichern nach dem Aufbau: " + saveFehler : string.Empty;
    }

    /// <summary>
    /// Legt eine Zeile mit Name-, Chunk- und Notiz-Wert an und stempelt das Zeilen-Datum
    /// auf den gealterten Zeitpunkt. Liefert leer bei Erfolg, sonst den Fehlertext.
    /// </summary>
    private static string LegeZeileAn(Table tbl, ColumnItem nameSpalte, ColumnItem notizSpalte, ColumnItem? chunkSpalte, string chunkWert, string name, DateTime alter) {
        List<FilterItem> filters = [new(nameSpalte, FilterType.Istgleich, nameSpalte.AutoCorrect(name, true))];

        // Muss-Spalten-Ordnung: Die Chunk-Spalte gehört vor die übrigen Werte.
        if (chunkSpalte is { IsDisposed: false } cs) { filters.Add(new(cs, FilterType.Istgleich, chunkWert)); }

        var opr = tbl.Row.Add([.. filters], "RowCalcRights Aufbau");

        if (opr.IsFailed || opr.Value is not RowItem row) { return $"Zeile '{name}': {opr.FailedReason}"; }

        var e = row.CellSet(notizSpalte, "offen", "RowCalcRights Aufbau");

        if (e is { Length: > 0 }) { return $"notiz, Zeile '{name}': {e}"; }

        // Das Zeilen-Datum muss ebenfalls altern: Erst das alte Zelldatum macht fremde
        // Zeilen verwaist (älter als MyRowLost) und damit über Chunk-Rechte/Master übernehmbar.
        // RowState bleibt absichtlich leer — die Zeilen gelten als nie durchgerechnet.
        List<string> stempelProbleme = [];
        StampSystemColumns(tbl, row, alter, stempelProbleme);

        return stempelProbleme.Count == 0 ? string.Empty : $"Stempel, Zeile '{name}': " + JoinProblems(stempelProbleme);
    }

    /// <summary>
    /// Stempelt Changer und DateChanged der Zeile auf den gealterten Zeitpunkt.
    /// IgnoreSystemColumns hält Autostempel und Invalidierung der Schreib-Pipeline fern.
    /// </summary>
    private static void StampSystemColumns(Table tbl, RowItem row, DateTime alter, List<string> problems) {
        SetSystemCell(tbl, row, tbl.Column.SysRowChanger, AufbauBenutzer, alter, "Changer", problems);
        SetSystemCell(tbl, row, tbl.Column.SysRowChangeDate, alter.ToString5(), alter, "DateChanged", problems);
    }

    /// <summary>
    /// Schreibt eine Systemspalte über CellSet mit kontrolliertem Benutzer und Zeitstempel.
    /// </summary>
    private static void SetSystemCell(Table tbl, RowItem row, ColumnItem? column, string value, DateTime changedUtc, string fehlerkontext, List<string> problems) {
        if (column is not { IsDisposed: false }) {
            problems.Add("Systemspalte fehlt: " + fehlerkontext);
            return;
        }

        var oldValue = row.CellGetStringCore(column);

        if (oldValue == value) { return; }

        var fehler = row.CellSet(column, value, "RowCalcRights Stempel", ChangeFlags.UserCommand | ChangeFlags.IgnoreSystemColumns, AufbauBenutzer, changedUtc);

        if (fehler is { Length: > 0 }) { problems.Add(fehlerkontext + ": " + fehler); }
    }

    /// <summary>
    /// Benennt alle Fragment-Dateien des Arbeitsordners manuell um, sodass ihr Zeitstempel
    /// eine Stunde in der Vergangenheit liegt. Liefert leer bei Erfolg, sonst den Fehlertext.
    /// </summary>
    private static string AlteriereFragmente(string mainFile) {
        var basis = ArbeitsOrdner(mainFile);

        if (!Directory.Exists(basis)) { return "Arbeitsordner fehlt: " + basis; }

        var umbenannt = 0;

        foreach (var datei in Directory.GetFiles(basis, "*", SearchOption.AllDirectories)) {
            var name = datei.FileNameWithoutSuffix();

            if (name.Length < 23 || !DateTime.TryParseExact(name[..23], "yyyy-MM-dd-HH-mm-ss-fff", CultureInfo.InvariantCulture, DateTimeStyles.None, out var datum)) { continue; }

            var ordner = Path.GetDirectoryName(datei);

            if (ordner is not { Length: > 0 }) { continue; }

            var neu = Path.Combine(ordner, datum.Subtract(Alter).ToString("yyyy-MM-dd-HH-mm-ss-fff", CultureInfo.InvariantCulture) + name[23..] + "." + datei.FileSuffix());

            if (File.Exists(neu)) { continue; }

            File.Move(datei, neu);
            umbenannt++;
        }

        return umbenannt == 0 ? "Keine Fragment-Datei gealtert — keine Zeitstempel-Namen in: " + basis : string.Empty;
    }

    /// <summary>
    /// Liefert den Arbeitsordner (Fragment-Ablage) der Tabelle.
    /// </summary>
    private static string ArbeitsOrdner(string mainFile) => $"{mainFile.FilePath()}{mainFile.FileNameWithoutSuffix()}\\";

    /// <summary>
    /// Prüft Zeilenzahl und (mit Chunk-Spalte) die Chunk-Spalte nach dem Neuladen.
    /// </summary>
    private static string PrüfeBestand(Table tbl, bool withChunk) {
        if (tbl.Row.Count != GesamtZeilen) { return $"Nach dem Neuladen {tbl.Row.Count} Zeilen, erwartet {GesamtZeilen}."; }

        if (withChunk && tbl.Column.ChunkValueColumn is not { IsDisposed: false }) { return "Chunk-Spalte nach dem Neuladen nicht gefunden."; }

        return string.Empty;
    }

    /// <summary>
    /// Richtet das Table-Changed-Skript (value_changed, zeilenbezogen) ein; in der
    /// Langsam-Variante wird die Laufzeit-Statistik künstlich auf 10 Minuten gesetzt.
    /// Liefert leer bei Erfolg, sonst den Fehlertext.
    /// </summary>
    private static string FügeSkriptHinzu(Table tbl, bool langsam) {
        var error = TableFactory.AddScript(tbl, ScriptName, SkriptText);

        if (error is { Length: > 0 }) { return "Skript anlegen: " + error; }

        var script = tbl.EventScript.GetByKey(ScriptName, StringComparison.OrdinalIgnoreCase);

        if (script is not { IsDisposed: false }) { return "Skript nach dem Anlegen nicht gefunden: " + ScriptName; }

        script.EventTypes = ScriptEventTypes.value_changed;
        script.NeedRow = true;

        if (langsam) {
            // Über 20 Messungen und über Script.MaxDurationMs (20 s): Der Row-Manager darf
            // solche Skripte nie automatisch ausführen (WouldRunExtendedScript).
            script.AverageRunTime = LangsameLaufzeitMs;
            script.StoppedTimeCount = LangsameMessungen;
        }

        var grund = script.ErrorReason();

        if (grund is { Length: > 0 }) { return "Skript unbrauchbar: " + grund; }

        // Skript-Version stempeln: Alle Zeilen brauchen ab jetzt eine Durchrechnung.
        tbl.EventScript.EventScriptVersion = DateTime.UtcNow;
        return string.Empty;
    }

    /// <summary>
    /// Positive Prüfung: Wartet, bis alle Zeilen durchgerechnet sind (früh beendet), und
    /// verlangt den Marker 'ok' je Zeile sowie — mit Chunk-Spalte — nachweisliche
    /// Rechte-Anforderungen des Prüf-Benutzers in den Chunk-Ordnern.
    /// </summary>
    private static void WarteAufDurchrechnung(Table tbl, string mainFile, bool withChunk, List<string> problems) {
        var prüfZeit = withChunk ? PrüfZeitChunk : PrüfZeitMaster;
        var startUtc = DateTime.UtcNow;
        var offen = OffeneZeilen(tbl, out var jeChunk);

        while (offen > 0 && DateTime.UtcNow.Subtract(startUtc) < prüfZeit) {
            Thread.Sleep(2000);
            offen = OffeneZeilen(tbl, out jeChunk);
        }

        if (offen > 0) {
            problems.Add($"Nach {prüfZeit.TotalMinutes:0} Minuten sind noch {offen}/{GesamtZeilen} Zeilen nicht durchgerechnet.{ChunkText(jeChunk)}");

            var failed = FailedRowsText();

            if (failed is { Length: > 0 }) { problems.Add("FailedRows (Auszug): " + failed); }
        }

        MarkerPrüfen(tbl, "ok", problems);

        if (withChunk) { ChunkRechtePrüfen(mainFile, problems); }
    }

    /// <summary>
    /// Negative Prüfung: Über das Beobachtungsfenster dürfen keine neuen Chunk-Dateien
    /// (mit Chunk-Spalte) bzw. Undo-Einträge (ohne Chunk-Spalte) entstehen und keine Zeile
    /// darf berechnet werden. In der Langsam-Variante müssen die Zeilen zudem weiterhin
    /// eine Durchrechnung brauchen.
    /// </summary>
    private static void PrüfeUnverändert(Table tbl, string mainFile, bool withChunk, bool langsam, List<string> problems) {
        var basisDateien = ChunkDateiZahl(mainFile);
        var basisUndos = tbl.Undos.Count;
        var startUtc = DateTime.UtcNow;

        while (DateTime.UtcNow.Subtract(startUtc) < BeobachtZeit) {
            Thread.Sleep(5000);

            var dateien = ChunkDateiZahl(mainFile);
            var undos = tbl.Undos.Count;
            var verstrichen = (int)DateTime.UtcNow.Subtract(startUtc).TotalSeconds;

            if (withChunk && dateien > basisDateien) {
                problems.Add($"Nach {verstrichen}s entstanden {dateien - basisDateien} neue Chunk-Dateien (Basis={basisDateien}) — ohne Berechnungs-Anlass darf nichts geschrieben werden.");
                return;
            }

            if (!withChunk && undos > basisUndos) {
                problems.Add($"Nach {verstrichen}s entstanden {undos - basisUndos} neue Undo-Einträge (Basis={basisUndos}) — ohne Berechnungs-Anlass darf nichts geschrieben werden.");
                return;
            }
        }

        MarkerPrüfen(tbl, "offen", problems);

        if (langsam) {
            var offen = OffeneZeilen(tbl, out var jeChunk);

            if (offen != GesamtZeilen) {
                problems.Add($"Zu langsames Skript: Nur {offen}/{GesamtZeilen} Zeilen brauchen noch eine Durchrechnung — es wurde doch gerechnet.{ChunkText(jeChunk)}");
            }
        }
    }

    /// <summary>
    /// Prüft, dass jede nicht mehr offene Zeile den erwarteten Notiz-Marker trägt.
    /// </summary>
    private static void MarkerPrüfen(Table tbl, string erwartet, List<string> problems) {
        var notizSpalte = tbl.Column["notiz"];

        if (notizSpalte is not { IsDisposed: false }) {
            problems.Add("Spalte 'notiz' nicht gefunden.");
            return;
        }

        foreach (var row in tbl.Row) {
            if (row is not { IsDisposed: false }) { continue; }

            var wert = row.CellGetString(notizSpalte);

            if (!string.Equals(wert, erwartet, StringComparison.Ordinal)) {
                problems.Add($"Zeile '{row.KeyName}' trägt notiz='{wert}', erwartet '{erwartet}'.");
                return;
            }
        }
    }

    /// <summary>
    /// Verlangt je Chunk-Ordner mindestens eine Datei des Prüf-Benutzers: Jeder Zähler
    /// belegt eine selbstständige Rechte-Anforderung (Claim) nach dem Neuladen.
    /// </summary>
    private static void ChunkRechtePrüfen(string mainFile, List<string> problems) {
        var basis = ArbeitsOrdner(mainFile);

        if (!Directory.Exists(basis)) {
            problems.Add("Arbeitsordner fehlt: " + basis);
            return;
        }

        foreach (var chunkWert in ChunkWerte) {
            var chunkId = IHasChunkValueExtension.ChunkId(chunkWert);
            var ordner = Path.Combine(basis, chunkId);

            if (!Directory.Exists(ordner)) {
                problems.Add($"Chunk-Ordner '{chunkId}' fehlt.");
                continue;
            }

            var fremd = 0;

            foreach (var datei in Directory.GetFiles(ordner)) {
                if (string.Equals(BenutzerAusDateiName(datei), PrüfBenutzer, StringComparison.OrdinalIgnoreCase)) { fremd++; }
            }

            if (fremd == 0) { problems.Add($"Chunk '{chunkWert}' (Id {chunkId}): keine Datei des Prüf-Benutzers '{PrüfBenutzer}' — die Rechte wurden nicht selbstständig angefordert."); }
        }
    }

    /// <summary>
    /// Zählt die Daten-Chunk-Dateien der Chunk-Unterordner; Kopf-Fragmente (_Head)
    /// bleiben außen — deren Komplettierung ist dateiwartung, kein Schreib-Anlass.
    /// </summary>
    private static int ChunkDateiZahl(string mainFile) {
        var basis = ArbeitsOrdner(mainFile);

        if (!Directory.Exists(basis)) { return 0; }

        var zahl = 0;

        foreach (var ordner in Directory.GetDirectories(basis)) {
            if (string.Equals(Path.GetFileName(ordner), "_Head", StringComparison.OrdinalIgnoreCase)) { continue; }

            zahl += Directory.GetFiles(ordner, "*.chk", SearchOption.TopDirectoryOnly).Length;
        }

        return zahl;
    }

    /// <summary>
    /// Liest den Benutzer aus einem Fragment-Dateinamen (&lt;Zeitstempel&gt;_&lt;Benutzer&gt;[-&lt;Hash&gt;]).
    /// </summary>
    private static string? BenutzerAusDateiName(string datei) {
        var n = datei.FileNameWithoutSuffix();
        var idx = n.IndexOf('_');

        if (idx <= 0 || n.Length <= idx + 1) { return null; }

        var userAndHash = n[(idx + 1)..];
        var sepIdx = userAndHash.LastIndexOf('-');

        return sepIdx >= 0 && sepIdx == userAndHash.Length - 4 ? userAndHash[..sepIdx] : userAndHash;
    }

    /// <summary>
    /// Zählt die Zeilen, die noch eine Durchrechnung brauchen; je Chunk-Wert mitgezählt.
    /// </summary>
    private static int OffeneZeilen(Table tbl, out Dictionary<string, int> jeChunk) {
        Dictionary<string, int> zähler = [];
        var offen = 0;
        var chunkSpalte = tbl.Column.ChunkValueColumn;

        foreach (var row in tbl.Row) {
            if (row is not { IsDisposed: false } || !row.NeedsRowUpdate()) { continue; }

            offen++;

            var key = chunkSpalte is { IsDisposed: false } cs ? row.CellGetString(cs) : "_";
            _ = zähler.TryGetValue(key, out var bislang);
            zähler[key] = bislang + 1;
        }

        jeChunk = zähler;
        return offen;
    }

    /// <summary>
    /// Baut eine kompakte Offen-Liste je Chunk-Wert für die Fehlermeldung.
    /// </summary>
    private static string ChunkText(Dictionary<string, int> jeChunk) {
        if (jeChunk.Count == 0) { return string.Empty; }

        List<string> teile = [];

        foreach (var kvp in jeChunk) {
            teile.Add(kvp.Key + "=" + kvp.Value);
        }

        teile.Sort(StringComparer.Ordinal);
        return " Offen je Chunk: " + string.Join(",", teile);
    }

    /// <summary>
    /// Liefert einen kurzen Auszug der FailedRows-Gründe.
    /// </summary>
    private static string FailedRowsText() {
        List<string> teile = [];

        foreach (var kvp in RowCollection.FailedRows) {
            var grund = kvp.Value.Reason;
            teile.Add(kvp.Key.KeyName + ":" + (grund.Length > 100 ? grund[..100] : grund));

            if (teile.Count >= 5) { break; }
        }

        return string.Join("; ", teile);
    }

    /// <summary>
    /// Verbindet die Problemliste zu einem Prüftext.
    /// </summary>
    private static string JoinProblems(List<string> problems) => problems.Count == 0 ? string.Empty : string.Join("\r\n", problems);

    #endregion
}
