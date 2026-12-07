// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.IO;
using System.Threading;

namespace BlueTable.Tests;

/// <summary>
/// Langzeit-Test über zehn Benutzer-Sitzungen: Die Tabelle entsteht ohne Chunk-Spalte,
/// aber mit allen Systemspalten, einer unique First-Spalte und drei Datenspalten. Je
/// Durchlauf öffnet ein anderer Benutzer die Datei, legt Zeilen an, hält die Sitzung
/// fünf Minuten mit wiederkehrendem Nachladen und MasterMe offen und erzwingt die
/// Komplettierung. Der Abschluss prüft auf genau 60 Zeilen. Laufzeit rund 50 Minuten.
/// </summary>
[TestClass]
public class ZehnBenutzerKomplettierungTests {

    #region Fields

    /// <summary>
    /// Haltedauer je Sitzung, in der Daten nachgeladen und MasterMe wiederholt werden.
    /// </summary>
    private static readonly TimeSpan WartezeitJeDurchlauf = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Abstand der Nachladen-/MasterMe-Ticks während der Wartezeit.
    /// </summary>
    private const int NachladenIntervallMs = 2000;

    #endregion

    #region Methods

    /// <summary>
    /// Zehn Durchläufe mit je sechs Zeilen (First-Wert 'Row_XXX_Y') und abschließender
    /// Komplettierung; nach dem letzten Lauf muss die Datei genau 60 Zeilen enthalten.
    /// </summary>
    [TestMethod]
    public void ZehnBenutzer_JeSechsZeilen_ErgebenSechzigZeilen() {
        var dir = TestDirs.NewLayoutFolder("ZehnBenutzerKomplettierung");
        var mainFile = Path.Combine(dir, "user.btb");

        // Erstanlage: Keine Chunk-Spalte, alle Systemspalten, First-Spalte (unique) und drei Datenspalten.
        var opr = Table.Create(mainFile, null);

        if (opr.IsFailed) { Assert.Fail("Anlegen fehlgeschlagen: " + opr.FailedReason + "\r\nOrdner behalten: " + dir); }

        List<string> problems = [];
        var tbl = TableAccess.LoadExisting(mainFile, problems);

        if (tbl is null) { Assert.Fail(FailText(dir, "Laden nach dem Anlegen", problems)); }

        var fehler = CreateColumns(tbl);

        if (fehler is { Length: > 0 }) {
            tbl.Dispose();
            Assert.Fail("Spalten anlegen: " + fehler + "\r\nOrdner behalten: " + dir);
        }

        fehler = TableAccess.SaveAndWait(tbl);
        tbl.Dispose();

        if (fehler is { Length: > 0 }) { Assert.Fail("Erste Speicherung: " + fehler + "\r\nOrdner behalten: " + dir); }

        // Zehn Sitzungen: XXX steht für den Durchlauf, Y für die Zeilennummer der Sitzung.
        for (var xxx = 1; xxx <= 10; xxx++) {
            problems = [];
            tbl = TableAccess.LoadExisting(mainFile, problems);

            if (tbl is null) { Assert.Fail(FailText(dir, "Durchlauf " + xxx + ": Laden", problems)); }

            Generic.UserName = "User" + xxx;

            if (tbl.Column["First"] is not { IsDisposed: false } first) {
                tbl.Dispose();
                Assert.Fail("Durchlauf " + xxx + ": First-Spalte fehlt.\r\nOrdner behalten: " + dir);
                return;
            }

            for (var y = 1; y <= 5; y++) {
                fehler = AddRow(tbl, first, "Row_" + xxx + "_" + y, "User" + xxx + " Zeile " + y);

                if (fehler is { Length: > 0 }) {
                    tbl.Dispose();
                    Assert.Fail("Durchlauf " + xxx + ", Zeile " + y + ": " + fehler + "\r\nOrdner behalten: " + dir);
                }
            }

            WaitAndReload(tbl, xxx, problems);

            if (problems.Count > 0) {
                tbl.Dispose();
                Assert.Fail(FailText(dir, "Durchlauf " + xxx + ": Wartephase", problems));
            }

            fehler = AddRow(tbl, first, "Row_" + xxx + "_6", "User" + xxx + " Zeile 6");

            if (fehler is { Length: > 0 }) {
                tbl.Dispose();
                Assert.Fail("Durchlauf " + xxx + ", Zeile 6: " + fehler + "\r\nOrdner behalten: " + dir);
            }

            // Komplettierung manuell anstoßen, falls die zeitgesteuerte nicht gelaufen ist.
            tbl.ReorganizeChunks();
            tbl.WaitDiskOperationFinished();
            tbl.Dispose();
        }

        // Abschlussprüfung: Die Zeilen aller zehn Sitzungen müssen vollständig vorhanden sein.
        problems = [];
        var ende = TableAccess.LoadExisting(mainFile, problems);

        if (ende is null) { Assert.Fail(FailText(dir, "Abschließendes Laden", problems)); }

        var zeilen = ende.Row.Count;
        ende.Dispose();

        if (!TestDirs.KeepRequested()) { TestDirs.TryDeleteFolder(dir); }

        Assert.AreEqual(60, zeilen, "Erwartet werden 60 Zeilen (10 Durchläufe × 6 Zeilen).\r\nOrdner behalten: " + dir);
    }

    #endregion

    #region Helpers

    /// <summary>
    /// Legt alle Systemspalten, die First-Spalte (in einer Unique-Definition) und drei
    /// Datenspalten an — bewusst keine Chunk-Spalte. Liefert leer bei Erfolg, sonst den Fehlertext.
    /// </summary>
    private static string CreateColumns(Table tbl) {
        var format = TableFactory.TextOneLineFormat();

        if (format is null) { return "Format 'TextOneLine' nicht gefunden."; }

        tbl.Column.AddSystem();

        var first = tbl.Column.Add("First", "First", format, string.Empty);
        var daten1 = tbl.Column.Add("Daten1", "Daten 1", format, string.Empty);
        var daten2 = tbl.Column.Add("Daten2", "Daten 2", format, string.Empty);
        var daten3 = tbl.Column.Add("Daten3", "Daten 3", format, string.Empty);

        if (first is not { IsDisposed: false } || daten1 is not { IsDisposed: false } || daten2 is not { IsDisposed: false } || daten3 is not { IsDisposed: false }) {
            return "Spalten konnten nicht angelegt werden.";
        }

        first.IsFirst = true;

        // Die First-Spalte in eine Unique-Definition aufnehmen: Ab dann ist sie
        // Muss-Spalte beim Zeilen-Anlegen (Unique-Prüfung inklusive).
        _ = tbl.UniqueValues.Add(new UniqueValueDefinition(tbl, [first]));

        return string.Empty;
    }

    /// <summary>
    /// Legt eine Zeile über die unique First-Spalte an; liefert leer bei Erfolg, sonst den Fehlertext.
    /// </summary>
    private static string AddRow(Table tbl, ColumnItem first, string firstValue, string comment) {
        List<FilterItem> filter = [new(first, FilterType.Istgleich, first.AutoCorrect(firstValue, true))];
        var opr = tbl.Row.Add([.. filter], comment);

        return opr.IsFailed || opr.Value is not RowItem ? "Zeile '" + firstValue + "': " + opr.FailedReason : string.Empty;
    }

    /// <summary>
    /// Hält die Sitzung die Wartezeit offen: Im festen Abstand Daten nachladen und
    /// MasterMe ausführen; Probleme werden in die Liste eingetragen.
    /// </summary>
    private static void WaitAndReload(Table tbl, int durchlauf, List<string> problems) {
        var bis = DateTime.UtcNow + WartezeitJeDurchlauf;

        while (DateTime.UtcNow < bis) {
            Thread.Sleep(NachladenIntervallMs);

            if (tbl.IsDisposed) {
                problems.Add("Durchlauf " + durchlauf + ": Tabelle wurde während der Wartezeit freigegeben.");
                return;
            }

            if (!tbl.LoadTableRows(false, -1)) { problems.Add("Durchlauf " + durchlauf + ": Daten-Nachladen fehlgeschlagen."); }

            tbl.MasterMe();
            tbl.WaitDiskOperationFinished();
        }
    }

    /// <summary>
    /// Baut den Meldungstext mit Problem-Liste und behaltenem Ordner.
    /// </summary>
    private static string FailText(string dir, string phase, List<string> problems) => phase + " fehlgeschlagen:\r\n  - " + string.Join("\r\n  - ", problems) + "\r\nOrdner behalten: " + dir;

    #endregion
}
