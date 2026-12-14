// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.IO;

namespace BlueTable.Tests;

/// <summary>
/// Prüft die Vergleichsfilter GrößerAls und KleinerAls (> und <) mit automatisch erkanntem
/// Wert-Typ (Uhrzeit, Zahl, Datum), dazu Between mit Uhrzeiten und die Ablehnung
/// unbrauchbarer Vergleichswerte.
/// </summary>
[TestClass]
public class FilterVergleichTests {

    #region Methods

    [TestMethod]
    public void GroesserAls_Uhrzeit_Vergleicht_Die_Tageszeit() {
        var dir = TestDirs.NewLayoutFolder("FilterVergleich_Uhrzeit");
        var mainFile = Path.Combine(dir, "fv" + TestSetup.RunId + ".btb");
        List<string> problems = [];
        Table? tbl = null;

        try {
            tbl = BaueTabelle(mainFile, ["08:15", "12:30", "14:05:30", "23:59", "13.12.2026 15:00"], problems);

            if (tbl is not { IsDisposed: false } t || problems.Count > 0) {
                Assert.Fail("Tabelle nicht benutzbar: " + JoinProblems(problems) + "\r\nOrdner behalten: " + dir);
                return;
            }

            var spalte = t.Column["wert"];

            if (spalte is not { IsDisposed: false }) {
                Assert.Fail("Spalte 'wert' fehlt.");
                return;
            }

            Assert.AreEqual(4, Treffer(t, spalte, FilterType.GrößerAls, "12:00"), "GrößerAls 12:00");
            Assert.AreEqual(1, Treffer(t, spalte, FilterType.KleinerAls, "12:00"), "KleinerAls 12:00");
            Assert.AreEqual(4, Treffer(t, spalte, FilterType.GrößerAls, "9:00"), "GrößerAls 9:00");
            Assert.AreEqual(4, Treffer(t, spalte, FilterType.GrößerAls, "9:00 Uhr"), "GrößerAls 9:00 Uhr");
            Assert.AreEqual(1, Treffer(t, spalte, FilterType.KleinerAls, "8:16"), "KleinerAls 8:16");
        } finally {
            tbl?.Dispose();
            if (!TestDirs.KeepRequested()) { TestDirs.TryDeleteFolder(dir); }
        }
    }

    [TestMethod]
    public void GroesserAls_Zahlen_Vergleicht_Numerisch() {
        var dir = TestDirs.NewLayoutFolder("FilterVergleich_Zahlen");
        var mainFile = Path.Combine(dir, "fv" + TestSetup.RunId + ".btb");
        List<string> problems = [];
        Table? tbl = null;

        try {
            tbl = BaueTabelle(mainFile, ["5", "10", "42", "3,5"], problems);

            if (tbl is not { IsDisposed: false } t || problems.Count > 0) {
                Assert.Fail("Tabelle nicht benutzbar: " + JoinProblems(problems) + "\r\nOrdner behalten: " + dir);
                return;
            }

            var spalte = t.Column["wert"];

            if (spalte is not { IsDisposed: false }) {
                Assert.Fail("Spalte 'wert' fehlt.");
                return;
            }

            Assert.AreEqual(2, Treffer(t, spalte, FilterType.GrößerAls, "9"), "GrößerAls 9");
            Assert.AreEqual(1, Treffer(t, spalte, FilterType.KleinerAls, "4"), "KleinerAls 4");
            Assert.AreEqual(3, Treffer(t, spalte, FilterType.GrößerAls, "3,5"), "GrößerAls 3,5");
        } finally {
            tbl?.Dispose();
            if (!TestDirs.KeepRequested()) { TestDirs.TryDeleteFolder(dir); }
        }
    }

    [TestMethod]
    public void GroesserAls_Datum_Vergleicht_Das_Datum() {
        var dir = TestDirs.NewLayoutFolder("FilterVergleich_Datum");
        var mainFile = Path.Combine(dir, "fv" + TestSetup.RunId + ".btb");
        List<string> problems = [];
        Table? tbl = null;

        try {
            tbl = BaueTabelle(mainFile, ["01.01.2025", "01.01.2026", "15.06.2026", "31.12.2026"], problems);

            if (tbl is not { IsDisposed: false } t || problems.Count > 0) {
                Assert.Fail("Tabelle nicht benutzbar: " + JoinProblems(problems) + "\r\nOrdner behalten: " + dir);
                return;
            }

            var spalte = t.Column["wert"];

            if (spalte is not { IsDisposed: false }) {
                Assert.Fail("Spalte 'wert' fehlt.");
                return;
            }

            Assert.AreEqual(1, Treffer(t, spalte, FilterType.GrößerAls, "01.07.2026"), "GrößerAls 01.07.2026");
            Assert.AreEqual(3, Treffer(t, spalte, FilterType.KleinerAls, "01.07.2026"), "KleinerAls 01.07.2026");
        } finally {
            tbl?.Dispose();
            if (!TestDirs.KeepRequested()) { TestDirs.TryDeleteFolder(dir); }
        }
    }

    [TestMethod]
    public void Between_Unterstuetzt_Auch_Uhrzeiten() {
        var dir = TestDirs.NewLayoutFolder("FilterVergleich_BetweenUhrzeit");
        var mainFile = Path.Combine(dir, "fv" + TestSetup.RunId + ".btb");
        List<string> problems = [];
        Table? tbl = null;

        try {
            tbl = BaueTabelle(mainFile, ["08:15", "12:30", "14:05:30", "23:59", "13.12.2026 15:00"], problems);

            if (tbl is not { IsDisposed: false } t || problems.Count > 0) {
                Assert.Fail("Tabelle nicht benutzbar: " + JoinProblems(problems) + "\r\nOrdner behalten: " + dir);
                return;
            }

            var spalte = t.Column["wert"];

            if (spalte is not { IsDisposed: false }) {
                Assert.Fail("Spalte 'wert' fehlt.");
                return;
            }

            Assert.AreEqual(4, Treffer(t, spalte, FilterType.Between, "08:00|17:00"), "Between 08:00|17:00");
            Assert.AreEqual(1, Treffer(t, spalte, FilterType.Between, "23:00|23:59"), "Between 23:00|23:59");
        } finally {
            tbl?.Dispose();
            if (!TestDirs.KeepRequested()) { TestDirs.TryDeleteFolder(dir); }
        }
    }

    [TestMethod]
    public void Unbrauchbarer_Vergleichswert_Wird_Abgelehnt() {
        var dir = TestDirs.NewLayoutFolder("FilterVergleich_Ungueltig");
        var mainFile = Path.Combine(dir, "fv" + TestSetup.RunId + ".btb");
        List<string> problems = [];
        Table? tbl = null;

        try {
            tbl = BaueTabelle(mainFile, ["12:30", "42"], problems);

            if (tbl is not { IsDisposed: false } t || problems.Count > 0) {
                Assert.Fail("Tabelle nicht benutzbar: " + JoinProblems(problems) + "\r\nOrdner behalten: " + dir);
                return;
            }

            var spalte = t.Column["wert"];

            if (spalte is not { IsDisposed: false }) {
                Assert.Fail("Spalte 'wert' fehlt.");
                return;
            }

            var ungültig = new FilterItem(spalte, FilterType.GrößerAls, "abc");

            Assert.AreNotEqual(0, ungültig.ErrorReason().Length, "GrößerAls 'abc' muss einen Fehler liefern");
            Assert.IsFalse(ungültig.IsOk(), "GrößerAls 'abc' darf nicht IsOk sein");

            var ungültigKleiner = new FilterItem(spalte, FilterType.KleinerAls, "abc");

            Assert.AreNotEqual(0, ungültigKleiner.ErrorReason().Length, "KleinerAls 'abc' muss einen Fehler liefern");

            var gültig = new FilterItem(spalte, FilterType.GrößerAls, "12:00");

            Assert.AreEqual(0, gültig.ErrorReason().Length, "GrößerAls '12:00' muss fehlerfrei sein");
            Assert.IsTrue(gültig.IsOk(), "GrößerAls '12:00' muss IsOk sein");
        } finally {
            tbl?.Dispose();
            if (!TestDirs.KeepRequested()) { TestDirs.TryDeleteFolder(dir); }
        }
    }

    /// <summary>
    /// Baut eine Tabelle mit der Text-Spalte 'wert' und je Wert eine Zeile; Probleme werden eingetragen, bei Fehlern wird null geliefert.
    /// </summary>
    private static Table? BaueTabelle(string mainFile, List<string> werte, List<string> problems) {
        var opr = Table.Create(mainFile, null);

        if (opr.IsFailed) {
            problems.Add("Anlegen fehlgeschlagen: " + opr.FailedReason);
            return null;
        }

        var tbl = TableAccess.LoadExisting(mainFile, problems);

        if (tbl is not { IsDisposed: false }) {
            problems.Add("Tabelle nach dem Anlegen nicht benutzbar");
            return null;
        }

        var format = TableFactory.TextOneLineFormat();

        if (format is null) {
            problems.Add("Format 'TextOneLine' nicht gefunden.");
            tbl.Dispose();
            return null;
        }

        var spalte = tbl.Column.Add("wert", "Wert", format, string.Empty);

        if (spalte is not { IsDisposed: false }) {
            problems.Add("Spalte 'wert' konnte nicht angelegt werden.");
            tbl.Dispose();
            return null;
        }

        foreach (var w in werte) {
            var oprRow = tbl.Row.Add([new FilterItem(spalte, FilterType.Istgleich, spalte.AutoCorrect(w, true))], "FilterVergleichTests befüllen");

            if (oprRow.IsFailed || oprRow.Value is not RowItem) {
                problems.Add("Zeile '" + w + "': " + oprRow.FailedReason);
            }
        }

        if (problems.Count > 0) {
            tbl.Dispose();
            return null;
        }

        return tbl;
    }

    private static string JoinProblems(List<string> problems) => problems.Count == 0 ? "keine" : string.Join("\r\n", problems);

    /// <summary>
    /// Zählt die Zeilen der Tabelle, die dem Vergleichsfilter entsprechen.
    /// </summary>
    private static int Treffer(Table tbl, ColumnItem spalte, FilterType typ, string wert) {
        var fi = new FilterItem(spalte, typ, wert);
        var n = 0;

        foreach (var r in tbl.Row) {
            if (r.MatchesTo(fi)) { n++; }
        }

        return n;
    }

    #endregion
}
