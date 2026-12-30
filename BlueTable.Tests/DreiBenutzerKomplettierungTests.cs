// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.IO;
using System.Threading;

namespace BlueTable.Tests;

/// <summary>
/// Prüft über drei jeweils vierminütige Sitzungen, dass die Komplettierung alle Zeilen erhält.
/// </summary>
[TestClass]
public class DreiBenutzerKomplettierungTests {

    #region Fields

    /// <summary>
    /// Haltedauer je Sitzung, in der Daten nachgeladen und MasterMe wiederholt werden.
    /// </summary>
    private static readonly TimeSpan WartezeitJeDurchlauf = TimeSpan.FromMinutes(4);

    /// <summary>
    /// Abstand der Nachladen-/MasterMe-Ticks während der Wartezeit.
    /// </summary>
    private const int NachladenIntervallMs = 2000;

    #endregion

    #region Methods

    /// <summary>
    /// Drei Durchläufe mit je sechs Zeilen (First-Wert 'Row_XXX_Y') und abschließender
    /// Komplettierung; nach dem letzten Lauf muss die Datei genau 18 Zeilen enthalten.
    /// </summary>
    [TestMethod]
    public void DreiBenutzer_JeSechsZeilen_ErgebenAchtzehnZeilen() {
        var dir = TestDirs.NewLayoutFolder("DreiBenutzerKomplettierung");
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

        // Jede Sitzung öffnet und schließt die Tabelle unter ihrem eigenen Benutzer.
        var vorherigerBenutzer = Generic.UserName;
        try {
            for (var xxx = 1; xxx <= 3; xxx++) {
                Generic.UserName = "User" + xxx;
                problems = [];
                using var sitzung = TableAccess.LoadExisting(mainFile, problems);

                if (sitzung is null) { Assert.Fail(FailText(dir, "Durchlauf " + xxx + ": Laden", problems)); }

                if (sitzung.Column["First"] is not { IsDisposed: false } first) {
                    Assert.Fail("Durchlauf " + xxx + ": First-Spalte fehlt.\r\nOrdner behalten: " + dir);
                    return;
                }

                for (var y = 1; y <= 5; y++) {
                    fehler = AddRow(sitzung, first, "Row_" + xxx + "_" + y, "User" + xxx + " Zeile " + y);

                    if (fehler is { Length: > 0 }) {
                        Assert.Fail("Durchlauf " + xxx + ", Zeile " + y + ": " + fehler + "\r\nOrdner behalten: " + dir);
                    }
                }

                WaitAndReload(sitzung, xxx, problems);

                if (problems.Count > 0) { Assert.Fail(FailText(dir, "Durchlauf " + xxx + ": Wartephase", problems)); }

                fehler = AddRow(sitzung, first, "Row_" + xxx + "_6", "User" + xxx + " Zeile 6");

                if (fehler is { Length: > 0 }) {
                    Assert.Fail("Durchlauf " + xxx + ", Zeile 6: " + fehler + "\r\nOrdner behalten: " + dir);
                }

                // Komplettierung manuell anstoßen, falls die zeitgesteuerte nicht gelaufen ist.
                Assert.AreEqual(string.Empty, sitzung.ReorganizeChunks(), $"Komplettierung in Sitzung {xxx} fehlgeschlagen. Ordner behalten: {dir}");
                sitzung.WaitDiskOperationFinished();
            }
        } finally {
            Generic.UserName = vorherigerBenutzer;
        }

        // Abschlussprüfung: Die Zeilen aller drei Sitzungen müssen vollständig vorhanden sein.
        problems = [];
        using (var ende = TableAccess.LoadExisting(mainFile, problems)) {
            Assert.IsNotNull(ende, FailText(dir, "Abschließendes Laden", problems));
            Assert.AreEqual(18, ende.Row.Count, "Erwartet werden 18 Zeilen (3 Durchläufe × 6 Zeilen).\r\nOrdner behalten: " + dir);
            var first = ende.Column["First"];
            Assert.IsNotNull(first);
            var werte = new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in ende.Row) {
                var wert = row.CellGetStringCore(first);
                Assert.IsTrue(werte.Add(wert), $"Doppelter Wert '{wert}' in {dir}");
            }
            for (var benutzer = 1; benutzer <= 3; benutzer++) {
                for (var nr = 1; nr <= 6; nr++) {
                    var erwartet = first.AutoCorrect($"Row_{benutzer}_{nr}", true);
                    Assert.Contains(erwartet, werte, $"Zeile '{erwartet}' fehlt in {dir}");
                }
            }
        }

        if (!TestDirs.KeepRequested()) { TestDirs.TryDeleteFolder(dir); }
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
        var result = tbl.UniqueValues.Add(new UniqueValueDefinition(tbl, [first]));
        return result.IsFailed ? result.FailedReason : string.Empty;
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
