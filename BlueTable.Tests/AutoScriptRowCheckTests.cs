// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.IO;
using System.Threading;
using BlueTable.ColumnFormats;

namespace BlueTable.Tests;

/// <summary>
/// Feldtest zur automatischen Zeilenprüfung: Im Temp-Ordner wird je Szenario eine Tabelle mit
/// gezielten Change-/Created-Werten und einem value_changed-Skript angelegt und manuell geprüft,
/// welche Zeile der Row-Manager (NextRowToCheck / ExecuteValueChangedEvent) und der
/// InvalidatedRowsManager tatsächlich durchprüfen.
/// Regeln: Zu lang laufende Extended-Skripte dürfen nur bei oldestToo (oder MaxDurationMs = 0)
/// automatisch laufen; kurze Skripte laufen im Row-Manager, bei frisch geänderten Zeilen (plus
/// ein paar Sekunden) und bei oldestToo.
/// </summary>
[TestClass]
public class AutoScriptRowCheckTests {

    #region Fields

    private const string ScriptName = "RowCheck";

    /// <summary> Test-Skript mit nur Standard-Befehlen: setzt die Notiz-Spalte der Zeile. </summary>
    private const string KurzesSkript = "notiz = \"geprüft\";";

    /// <summary> Skripttext für den zu langen Lauf; die Laufzeit-Statistik wird künstlich hochgesetzt. </summary>
    private const string LangsamesSkript = "DebugPrint(\"Feldtest langsam\");";

    #endregion

    #region Methods

    /// <summary>
    /// EnableScript muss alle Systemspalten anlegen, die die Zeilenauswahl braucht:
    /// RowState, DateChanged und Changer. Ohne Changer liefert IsMyRow immer false und
    /// der Row-Manager würde keine Zeile mehr wählen.
    /// </summary>
    [TestMethod]
    public void EnableScript_Legt_RowState_DateChanged_Changer_An() {
        var dir = TestDirs.NewLayoutFolder("AutoScript_EnableScript");
        var mainFile = Path.Combine(dir, "as" + TestSetup.RunId + ".btb");

        List<string> problems = [];
        Table? tbl = null;

        try {
            tbl = CreateFieldTable(mainFile, KurzesSkript, 100, 11, problems);

            if (tbl is not { IsDisposed: false } t) {
                Assert.Fail("Feldtest-Tabelle nicht benutzbar: " + JoinProblems(problems) + "\r\nOrdner: " + dir);
                return;
            }

            if (t.Column.SysRowState is null) { problems.Add("EnableScript hat keine RowState-Spalte angelegt."); }
            if (t.Column.SysRowChangeDate is null) { problems.Add("EnableScript hat keine DateChanged-Spalte angelegt."); }
            if (t.Column.SysRowChanger is null) { problems.Add("EnableScript hat keine Changer-Spalte angelegt; der Row-Manager kann ohne diese Spalte keine Zeile wählen. Spalten: " + string.Join(", ", t.Column.Select(c => c is { IsDisposed: false } col ? col.KeyName : "null"))); }

            if (problems.Count > 0) { Assert.Fail(JoinProblems(problems) + "\r\nOrdner behalten: " + dir); }
        } finally {
            tbl?.Dispose();
            if (!TestDirs.KeepRequested()) { TestDirs.TryDeleteFolder(dir); }
        }
    }

    /// <summary>
    /// Zu langes Extended-Skript (AverageRunTime > MaxDurationMs, MaxDurationMs > 0):
    /// Der Row-Manager wählt die Zeile nicht, der InvalidatedRowsManager legt sie als
    /// Wiedervorlage zurück; nur oldestToo und der Extended-Pfad prüfen sie.
    /// </summary>
    [TestMethod]
    public void Zu_Langes_Extended_Skript_Nur_Ueber_OldestToo_Und_Extended_Pfad() {
        var originalMaxDuration = Script.MaxDurationMs;

        try {
            Script.MaxDurationMs = 1000;

            var dir = TestDirs.NewLayoutFolder("AutoScript_Extended");
            var mainFile = Path.Combine(dir, "as" + TestSetup.RunId + ".btb");

            List<string> problems = [];
            Table? tbl = null;

            try {
                tbl = CreateFieldTable(mainFile, LangsamesSkript, 4000, 25, problems);

                if (tbl is not { IsDisposed: false } t) {
                    Assert.Fail("Feldtest-Tabelle nicht benutzbar: " + JoinProblems(problems) + "\r\nOrdner: " + dir);
                    return;
                }

                var now = DateTime.UtcNow;

                // Neue Zeile (RowState leer) vor fünf Minuten angelegt: Initialisierung wäre ein Extended-Lauf
                var row = AddTestRow(t, "langsameZeile", "offen", null, now.AddMinutes(-5), now.AddMinutes(-5), Generic.UserName, problems);

                if (problems.Count > 0) {
                    Assert.Fail("Anlegen fehlgeschlagen: " + JoinProblems(problems) + "\r\nOrdner: " + dir);
                    return;
                }

                if (!row.NeedsRowUpdate()) { problems.Add("Vorprüfung: Zeile sollte ein Update brauchen."); }
                if (!row.NeedsRowInitialization()) { problems.Add("Vorprüfung: Zeile sollte initialisiert werden müssen."); }

                var gewaehlt = t.Row.NextRowToCheck(false);

                if (gewaehlt is not null) { problems.Add("Row-Manager hat die zu lang laufende Extended-Zeile gewählt: " + gewaehlt.ReadableText()); }

                var oldestToo = t.Row.NextRowToCheck(true);

                if (oldestToo is null) { problems.Add("oldestToo hat die zu lang laufende Extended-Zeile nicht gewählt."); }
                else if (oldestToo != row) { problems.Add("oldestToo hat eine falsche Zeile gewählt: " + oldestToo.ReadableText()); }

                // Warteschlange: Die Zeile ist seit dem Anlegen eingereiht; der Nicht-Extended-Pfad
                // legt sie als Wiedervorlage zurück
                if (RowCollection.InvalidatedRowsManager.PendingRowsCount < 1) { problems.Add("Die neue Zeile ist nicht in der Warteschlange."); }

                RowCollection.InvalidatedRowsManager.DoAllInvalidatedRows(null, false, null);

                if (RowCollection.InvalidatedRowsManager.PendingRowsCount < 1) { problems.Add("Wiedervorlage fehlt: Die zu lange Zeile wurde aus der Warteschlange entfernt, ohne geprüft zu werden."); }

                var zustandVorher = ZustandsText(row);

                if (!string.IsNullOrEmpty(zustandVorher)) { problems.Add("Zeile wurde im Nicht-Extended-Pfad doch geprüft, RowState = " + zustandVorher); }

                // Extended-Pfad (Benutzeraktion) prüft die Zeile endgültig
                RowCollection.InvalidatedRowsManager.DoAllInvalidatedRows(null, true, null);

                if (RowCollection.InvalidatedRowsManager.PendingRowsCount != 0) { problems.Add("Warteschlange nach dem Extended-Pfad nicht leer: " + RowCollection.InvalidatedRowsManager.PendingRowsCount); }

                if (row.NeedsRowUpdate()) { problems.Add("Zeile wurde auch im Extended-Pfad nicht geprüft, RowState = " + ZustandsText(row)); }

                CheckRowStateFresh(row, problems);

                if (problems.Count > 0) { Assert.Fail(JoinProblems(problems) + "\r\nOrdner behalten: " + dir); }
            } finally {
                tbl?.Dispose();
                if (!TestDirs.KeepRequested()) { TestDirs.TryDeleteFolder(dir); }
            }
        } finally {
            Script.MaxDurationMs = originalMaxDuration;
        }
    }

    /// <summary>
    /// MaxDurationMs = 0 bedeutet unbegrenzt: Dieselbe zu lang markierte Zeile wird
    /// jetzt ganz normal vom Row-Manager gewählt und geprüft.
    /// </summary>
    [TestMethod]
    public void MaxDurationMs_0_Erlaubt_Auch_Zu_Lange_Skripte() {
        var originalMaxDuration = Script.MaxDurationMs;

        try {
            Script.MaxDurationMs = 0;

            var dir = TestDirs.NewLayoutFolder("AutoScript_Max0");
            var mainFile = Path.Combine(dir, "as" + TestSetup.RunId + ".btb");

            List<string> problems = [];
            Table? tbl = null;

            try {
                tbl = CreateFieldTable(mainFile, LangsamesSkript, 4000, 25, problems);

                if (tbl is not { IsDisposed: false } t) {
                    Assert.Fail("Feldtest-Tabelle nicht benutzbar: " + JoinProblems(problems) + "\r\nOrdner: " + dir);
                    return;
                }

                var now = DateTime.UtcNow;
                var row = AddTestRow(t, "unbegrenzteZeile", "offen", null, now.AddMinutes(-5), now.AddMinutes(-5), Generic.UserName, problems);

                if (problems.Count > 0) {
                    Assert.Fail("Anlegen fehlgeschlagen: " + JoinProblems(problems) + "\r\nOrdner: " + dir);
                    return;
                }

                var gewaehlt = t.Row.NextRowToCheck(false);

                if (gewaehlt is null) { problems.Add("Row-Manager hat die Zeile bei MaxDurationMs = 0 nicht gewählt."); }
                else if (gewaehlt != row) { problems.Add("Row-Manager hat eine falsche Zeile gewählt: " + gewaehlt.ReadableText()); }

                RowCollection.ExecuteValueChangedEvent();

                if (row.NeedsRowUpdate()) { problems.Add("Zeile wurde bei MaxDurationMs = 0 nicht geprüft, RowState = " + ZustandsText(row)); }

                if (problems.Count > 0) { Assert.Fail(JoinProblems(problems) + "\r\nOrdner behalten: " + dir); }
            } finally {
                tbl?.Dispose();
                if (!TestDirs.KeepRequested()) { TestDirs.TryDeleteFolder(dir); }
            }
        } finally {
            Script.MaxDurationMs = originalMaxDuration;
        }
    }

    /// <summary>
    /// Frisch geänderte eigene Zeile (vor zehn Sekunden): Der Row-Manager wählt sie in
    /// QuickUpdate-Fenster und ExecuteValueChangedEvent prüft sie inklusive Skript-Schreibback.
    /// </summary>
    [TestMethod]
    public void Frisch_Geaenderte_Zeile_Wird_Vom_RowManager_Geprueft() {
        var dir = TestDirs.NewLayoutFolder("AutoScript_Frisch");
        var mainFile = Path.Combine(dir, "as" + TestSetup.RunId + ".btb");

        List<string> problems = [];
        Table? tbl = null;

        try {
            tbl = CreateFieldTable(mainFile, KurzesSkript, 100, 11, problems);

            if (tbl is not { IsDisposed: false } t) {
                Assert.Fail("Feldtest-Tabelle nicht benutzbar: " + JoinProblems(problems) + "\r\nOrdner: " + dir);
                return;
            }

            var now = DateTime.UtcNow;

            // Bereits geprüfte Zeile (RowState eine Stunde alt), vor zehn Sekunden erneut geändert
            var row = AddTestRow(t, "frischeZeile", "offen", now.AddHours(-1), now.AddSeconds(-10), now.AddHours(-1), Generic.UserName, problems);

            if (problems.Count > 0) {
                Assert.Fail("Anlegen fehlgeschlagen: " + JoinProblems(problems) + "\r\nOrdner: " + dir);
                return;
            }

            if (row.NeedsRowInitialization()) { problems.Add("Vorprüfung: Bestehende Zeile sollte kein Initialisieren brauchen."); }

            var gewaehlt = t.Row.NextRowToCheck(false);

            if (gewaehlt is null) { problems.Add("Row-Manager hat die frisch geänderte Zeile nicht gewählt."); }
            else if (gewaehlt != row) { problems.Add("Row-Manager hat eine falsche Zeile gewählt: " + gewaehlt.ReadableText()); }

            RowCollection.ExecuteValueChangedEvent();

            if (row.NeedsRowUpdate()) { problems.Add("Zeile wurde nicht geprüft, RowState = " + ZustandsText(row)); }

            TableFactory.CompareCell(row, t.Column["notiz"]!, "geprüft", "notiz", "frischeZeile", problems);
            CheckRowStateFresh(row, problems);

            if (RowCollection.InvalidatedRowsManager.PendingRowsCount != 0) { problems.Add("Warteschlange nach der Prüfung nicht leer: " + RowCollection.InvalidatedRowsManager.PendingRowsCount); }

            if (problems.Count > 0) { Assert.Fail(JoinProblems(problems) + "\r\nOrdner behalten: " + dir); }
        } finally {
            tbl?.Dispose();
            if (!TestDirs.KeepRequested()) { TestDirs.TryDeleteFolder(dir); }
        }
    }

    /// <summary>
    /// Zu frisch geänderte Zeile (vor einer Sekunde): Der Row-Manager wartet die
    /// paar Sekunden ab und wählt sie danach im QuickUpdate-Fenster.
    /// </summary>
    [TestMethod]
    public void Zu_Frische_Zeile_Wird_Erst_Nach_Ein_Paar_Sekunden_Gewaehlt() {
        var dir = TestDirs.NewLayoutFolder("AutoScript_ZuFrisch");
        var mainFile = Path.Combine(dir, "as" + TestSetup.RunId + ".btb");

        List<string> problems = [];
        Table? tbl = null;

        try {
            tbl = CreateFieldTable(mainFile, KurzesSkript, 100, 11, problems);

            if (tbl is not { IsDisposed: false } t) {
                Assert.Fail("Feldtest-Tabelle nicht benutzbar: " + JoinProblems(problems) + "\r\nOrdner: " + dir);
                return;
            }

            var now = DateTime.UtcNow;
            var row = AddTestRow(t, "zuFrischeZeile", "offen", now.AddHours(-1), now.AddSeconds(-1), now.AddHours(-1), Generic.UserName, problems);

            if (problems.Count > 0) {
                Assert.Fail("Anlegen fehlgeschlagen: " + JoinProblems(problems) + "\r\nOrdner: " + dir);
                return;
            }

            var zuFrisch = t.Row.NextRowToCheck(false);

            if (zuFrisch is not null) { problems.Add("Row-Manager hat die zu frische Zeile sofort gewählt: " + zuFrisch.ReadableText()); }

            Thread.Sleep(3500);

            var danach = t.Row.NextRowToCheck(false);

            if (danach is null) { problems.Add("Row-Manager hat die Zeile nach ein paar Sekunden immer noch nicht gewählt."); }
            else if (danach != row) { problems.Add("Row-Manager hat eine falsche Zeile gewählt: " + danach.ReadableText()); }

            if (problems.Count > 0) { Assert.Fail(JoinProblems(problems) + "\r\nOrdner behalten: " + dir); }
        } finally {
            tbl?.Dispose();
            if (!TestDirs.KeepRequested()) { TestDirs.TryDeleteFolder(dir); }
        }
    }

    /// <summary>
    /// Eigene Zeile, vor fünf Minuten geändert und noch nie nach dem Skript-Update geprüft:
    /// Der Row-Manager zieht sie über diePendingUpdate-Stufe nach.
    /// </summary>
    [TestMethod]
    public void Aeltere_Eigene_Zeile_Wird_Im_RowManager_Nachgezogen() {
        var dir = TestDirs.NewLayoutFolder("AutoScript_Aelter");
        var mainFile = Path.Combine(dir, "as" + TestSetup.RunId + ".btb");

        List<string> problems = [];
        Table? tbl = null;

        try {
            tbl = CreateFieldTable(mainFile, KurzesSkript, 100, 11, problems);

            if (tbl is not { IsDisposed: false } t) {
                Assert.Fail("Feldtest-Tabelle nicht benutzbar: " + JoinProblems(problems) + "\r\nOrdner: " + dir);
                return;
            }

            var now = DateTime.UtcNow;
            var row = AddTestRow(t, "aeltereZeile", "offen", now.AddMinutes(-5), now.AddMinutes(-5), now.AddMinutes(-5), Generic.UserName, problems);

            if (problems.Count > 0) {
                Assert.Fail("Anlegen fehlgeschlagen: " + JoinProblems(problems) + "\r\nOrdner: " + dir);
                return;
            }

            var gewaehlt = t.Row.NextRowToCheck(false);

            if (gewaehlt is null) { problems.Add("Row-Manager hat die fünf Minuten alte eigene Zeile nicht gewählt."); }
            else if (gewaehlt != row) { problems.Add("Row-Manager hat eine falsche Zeile gewählt: " + gewaehlt.ReadableText()); }

            RowCollection.ExecuteValueChangedEvent();

            if (row.NeedsRowUpdate()) { problems.Add("Zeile wurde nicht geprüft, RowState = " + ZustandsText(row)); }

            TableFactory.CompareCell(row, t.Column["notiz"]!, "geprüft", "notiz", "aeltereZeile", problems);

            if (problems.Count > 0) { Assert.Fail(JoinProblems(problems) + "\r\nOrdner behalten: " + dir); }
        } finally {
            tbl?.Dispose();
            if (!TestDirs.KeepRequested()) { TestDirs.TryDeleteFolder(dir); }
        }
    }

    /// <summary>
    /// Zeile eines anderen Benutzers: Weder der Row-Manager noch oldestToo wählt sie,
    /// solange diese Instanz kein temporärer Master ist.
    /// </summary>
    [TestMethod]
    public void Fremde_Zeile_Wird_Nicht_Angefasst() {
        var dir = TestDirs.NewLayoutFolder("AutoScript_Fremd");
        var mainFile = Path.Combine(dir, "as" + TestSetup.RunId + ".btb");

        List<string> problems = [];
        Table? tbl = null;

        try {
            tbl = CreateFieldTable(mainFile, KurzesSkript, 100, 11, problems);

            if (tbl is not { IsDisposed: false } t) {
                Assert.Fail("Feldtest-Tabelle nicht benutzbar: " + JoinProblems(problems) + "\r\nOrdner: " + dir);
                return;
            }

            var now = DateTime.UtcNow;
            var row = AddTestRow(t, "fremdeZeile", "offen", now.AddHours(-2), now.AddHours(-1), now.AddHours(-2), "FREMDUSER", problems);

            if (problems.Count > 0) {
                Assert.Fail("Anlegen fehlgeschlagen: " + JoinProblems(problems) + "\r\nOrdner: " + dir);
                return;
            }

            var gewaehlt = t.Row.NextRowToCheck(false);

            if (gewaehlt is not null) { problems.Add("Row-Manager hat die fremde Zeile gewählt: " + gewaehlt.ReadableText()); }

            var oldestToo = t.Row.NextRowToCheck(true);

            if (oldestToo is not null) { problems.Add("oldestToo hat die fremde Zeile ohne Master-Titel gewählt: " + oldestToo.ReadableText()); }

            RowCollection.ExecuteValueChangedEvent();

            if (!row.NeedsRowUpdate()) { problems.Add("Fremde Zeile wurde doch geprüft, RowState = " + ZustandsText(row)); }

            TableFactory.CompareCell(row, t.Column["notiz"]!, "offen", "notiz", "fremdeZeile", problems);

            if (problems.Count > 0) { Assert.Fail(JoinProblems(problems) + "\r\nOrdner behalten: " + dir); }
        } finally {
            tbl?.Dispose();
            if (!TestDirs.KeepRequested()) { TestDirs.TryDeleteFolder(dir); }
        }
    }

    /// <summary>
    /// Zelländerung reiht die Zeile in den InvalidatedRowsManager ein; der Nicht-Extended-Pfad
    /// prüft eine bestehende Zeile mit kurzem Skript vollständig ab.
    /// </summary>
    [TestMethod]
    public void Invalide_Zeile_Laeuft_Ueber_Den_InvalidatedRowsManager() {
        var dir = TestDirs.NewLayoutFolder("AutoScript_Queue");
        var mainFile = Path.Combine(dir, "as" + TestSetup.RunId + ".btb");

        List<string> problems = [];
        Table? tbl = null;

        try {
            tbl = CreateFieldTable(mainFile, KurzesSkript, 100, 11, problems);

            if (tbl is not { IsDisposed: false } t) {
                Assert.Fail("Feldtest-Tabelle nicht benutzbar: " + JoinProblems(problems) + "\r\nOrdner: " + dir);
                return;
            }

            var now = DateTime.UtcNow;
            var row = AddTestRow(t, "queueZeile", "offen", now.AddHours(-1), now.AddHours(-1), now.AddHours(-1), Generic.UserName, problems);

            if (problems.Count > 0) {
                Assert.Fail("Anlegen fehlgeschlagen: " + JoinProblems(problems) + "\r\nOrdner: " + dir);
                return;
            }

            var notizSpalte = t.Column["notiz"]!;
            var fehler = row.CellSet(notizSpalte, "geändert", "Feldtest Zelländerung");

            if (fehler is { Length: > 0 }) { problems.Add("Zelländerung abgelehnt: " + fehler); }

            if (RowCollection.InvalidatedRowsManager.PendingRowsCount < 1) { problems.Add("Zelländerung hat die Zeile nicht in die Warteschlange eingereiht."); }

            if (!row.NeedsRowUpdate()) { problems.Add("Nach der Zelländerung sollte die Zeile ein Update brauchen, RowState = " + ZustandsText(row)); }

            RowCollection.InvalidatedRowsManager.DoAllInvalidatedRows(null, false, null);

            if (RowCollection.InvalidatedRowsManager.PendingRowsCount != 0) { problems.Add("Warteschlange nach der Abarbeitung nicht leer: " + RowCollection.InvalidatedRowsManager.PendingRowsCount); }

            if (row.NeedsRowUpdate()) { problems.Add("Zeile wurde über die Warteschlange nicht geprüft, RowState = " + ZustandsText(row)); }

            TableFactory.CompareCell(row, notizSpalte, "geprüft", "notiz", "queueZeile", problems);
            CheckRowStateFresh(row, problems);

            if (problems.Count > 0) { Assert.Fail(JoinProblems(problems) + "\r\nOrdner behalten: " + dir); }
        } finally {
            tbl?.Dispose();
            if (!TestDirs.KeepRequested()) { TestDirs.TryDeleteFolder(dir); }
        }
    }

    /// <summary>
    /// Legt die Feldtest-Tabelle im Temp-Ordner an: Spalten, Systemspalten über EnableScript,
    /// Zusatz-Systemspalten für die Created-Werte, Skript mit künstlicher Laufzeit-Statistik
    /// und Skript-Version-Stempel. Füllt problems bei jeder Abweichung.
    /// </summary>
    private static Table? CreateFieldTable(string mainFile, string scriptText, long averageRunTimeMs, int stoppedTimeCount, List<string> problems) {
        RowCollection.FailedRows.Clear();
        RowCollection.InvalidatedRowsManager.DoAllInvalidatedRows(null, true, null);

        var opr = Table.Create(mainFile, null);

        if (opr.IsFailed) {
            problems.Add("Anlegen fehlgeschlagen: " + opr.FailedReason);
            return null;
        }

        var tbl = TableAccess.LoadExisting(mainFile, problems);

        if (tbl is null) { return null; }

        var format = TextOneLineFormat();

        if (format is null) {
            problems.Add("Format 'TextOneLine' nicht gefunden.");
            tbl.Dispose();
            return null;
        }

        var nameSpalte = tbl.Column.GenerateAndAdd("name", "Name", format, string.Empty);
        var notizSpalte = tbl.Column.GenerateAndAdd("notiz", "Notiz", format, string.Empty);

        if (nameSpalte is null || notizSpalte is null) {
            problems.Add("Spalten konnten nicht angelegt werden.");
            tbl.Dispose();
            return null;
        }

        // Produktionspfad: Skripte aktivieren legt RowState und DateChanged an (Regressions-Prüfung auf Changer im eigenen Test)
        tbl.EnableScript();

        // Zusätzliche Systemspalten für die Created-Werte des Feldtests
        tbl.Column.GenerateAndAddSystem(SystemColumnKeys.DateCreated, SystemColumnKeys.Creator);

        var error = TableFactory.AddScript(tbl, ScriptName, scriptText);

        if (error is { Length: > 0 }) {
            problems.Add("Skript anlegen: " + error);
            tbl.Dispose();
            return null;
        }

        var script = tbl.EventScript.GetByKey(ScriptName, StringComparison.OrdinalIgnoreCase);

        if (script is not { IsDisposed: false }) {
            problems.Add("Skript nach dem Anlegen nicht gefunden: " + ScriptName);
            tbl.Dispose();
            return null;
        }

        script.EventTypes = ScriptEventTypes.value_changed;
        script.NeedRow = true;
        script.StoppedTimeCount = stoppedTimeCount;
        script.AverageRunTime = averageRunTimeMs;

        // Skript-Version stempeln: Alle RowState-Werte davor brauchen ein Update
        tbl.EventScriptVersion = DateTime.UtcNow;

        return tbl;
    }

    /// <summary>
    /// Sucht das Spalten-Format 'TextOneLine' über den Instanzen-Cache; nur Spalten mit
    /// Skript-Typ erzeugen Skript-Variablen, die das Zeilen-Skript beschreiben kann.
    /// </summary>
    private static ColumnFormat? TextOneLineFormat() {
        foreach (var format in ColumnFormat.AllFormats.Instances) {
            if (string.Equals(format.KeyName, "TextOneLine", StringComparison.OrdinalIgnoreCase)) { return format; }
        }

        return null;
    }

    /// <summary>
    /// Fügt eine Zeile mit kontrollierten Werten ein: notiz wird normal gesetzt, danach
    /// werden RowState (geprüft-am), DateChanged, DateCreated und Changer gezielt gestempelt.
    /// rowStateCheckedUtc = null bedeutet: noch nie geprüft (neue Zeile, leerer RowState).
    /// </summary>
    private static RowItem AddTestRow(Table tbl, string name, string notiz, DateTime? rowStateCheckedUtc, DateTime changedUtc, DateTime createdUtc, string changer, List<string> problems) {
        var nameSpalte = tbl.Column["name"]!;
        var notizSpalte = tbl.Column["notiz"]!;

        List<FilterItem> filters = [new(nameSpalte, FilterType.Istgleich, nameSpalte.AutoCorrect(name, true))];

        var opr = tbl.Row.GenerateAndAdd([.. filters], "Feldtest AutoScriptRowCheck");

        if (opr.IsFailed || opr.Value is not RowItem row) {
            problems.Add("Zeile '" + name + "': " + opr.FailedReason);
            return null!;
        }

        var fehler = row.CellSet(notizSpalte, notiz, "Feldtest AutoScriptRowCheck");

        if (fehler is { Length: > 0 }) { problems.Add("notiz, Zeile '" + name + "': " + fehler); }

        StampSystemColumns(tbl, row, rowStateCheckedUtc, changedUtc, createdUtc, changer, problems);
        return row;
    }

    /// <summary>
    /// Stempelt die Systemspalten der Zeile mit den kontrollierten Feldtest-Werten. Das
    /// öffentliche ChangeData mit eigenem Benutzer und Zeitstempel setzt die Werte exakt;
    /// IgnoreSystemColumns hält Autostempel und Invalidierung der Schreib-Pipeline fern.
    /// </summary>
    private static void StampSystemColumns(Table tbl, RowItem row, DateTime? rowStateCheckedUtc, DateTime changedUtc, DateTime createdUtc, string changer, List<string> problems) {
        var name = row.CellFirstString();

        SetSystemCell(tbl, row, tbl.Column.SysRowCreateDate, createdUtc.ToString5(), changer, changedUtc, "DateCreated, Zeile '" + name + "'", problems);
        SetSystemCell(tbl, row, tbl.Column.SysRowChanger, changer, changer, changedUtc, "Changer, Zeile '" + name + "'", problems);
        SetSystemCell(tbl, row, tbl.Column.SysRowChangeDate, changedUtc.ToString5(), changer, changedUtc, "DateChanged, Zeile '" + name + "'", problems);

        var zustand = rowStateCheckedUtc is { } checkUtc ? checkUtc.ToString5() : string.Empty;
        SetSystemCell(tbl, row, tbl.Column.SysRowState, zustand, changer, changedUtc, "RowState, Zeile '" + name + "'", problems);
    }

    /// <summary>
    /// Schreibt eine Systemspalte über ChangeData mit kontrolliertem Benutzer und Zeitstempel.
    /// </summary>
    private static void SetSystemCell(Table tbl, RowItem row, ColumnItem? column, string value, string changer, DateTime changedUtc, string fehlerkontext, List<string> problems) {
        if (column is not { IsDisposed: false }) {
            problems.Add("Systemspalte fehlt: " + fehlerkontext);
            return;
        }

        var oldValue = row.CellGetStringCore(column);

        if (oldValue == value) { return; }

        var fehler = tbl.ChangeData(TableDataType.UTF8Value_withoutSizeData, column, row, oldValue, value, changer, changedUtc, "Feldtest Stempel", ChangeFlags.UserCommand | ChangeFlags.IgnoreSystemColumns);

        if (fehler is { Length: > 0 }) { problems.Add(fehlerkontext + ": " + fehler); }
    }

    /// <summary>
    /// Prüft, dass der RowState der Zeile einen frischen Zeitstempel trägt (in den letzten 15 Sekunden).
    /// </summary>
    private static void CheckRowStateFresh(RowItem row, List<string> problems) {
        var srs = row.Table?.Column.SysRowState;

        if (srs is not { IsDisposed: false }) {
            problems.Add("RowState-Spalte fehlt, Prüfung des Stempels nicht möglich.");
            return;
        }

        var zustand = row.CellGetDateTime(srs);
        var alter = DateTime.UtcNow.Subtract(zustand).TotalSeconds;

        if (alter is < -5 or > 15) { problems.Add("RowState frisch geprüft, aber der Stempel ist " + alter.ToString1_5() + " Sekunden alt."); }
    }

    /// <summary>
    /// Liefert den aktuellen RowState-Text der Zeile (leer, wenn die Spalte fehlt).
    /// </summary>
    private static string ZustandsText(RowItem row) {
        var srs = row.Table?.Column.SysRowState;
        return srs is not { IsDisposed: false } ? string.Empty : row.CellGetStringCore(srs);
    }

    /// <summary>
    /// Verbindet die Problemliste zu einem Prüftext.
    /// </summary>
    private static string JoinProblems(List<string> problems) => problems.Count == 0 ? string.Empty : string.Join("\r\n", problems);

    #endregion
}
