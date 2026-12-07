// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System;
using System.IO;
using UndoEintraege = System.Collections.Generic.List<(int Start, int Leaf, string Pfad, string Wert, string Benutzer, System.DateTime ZeitUtc, string Kommentar)>;

namespace BlueTable.Tests;

/// <summary>
/// Undo-Verwaltung einer Tabelle über mehrere Speicherzyklen: deduplizierte, verlustfreie
/// Historie, Meta-Stempel (Benutzer, ZeitUtc), Wert-Delta von Zell-Änderungen mit
/// Letzter-Stand-Gewinnt, Zeilen-Lebensläufe und Still-Verhalten bei identischer Änderung.
/// </summary>
[TestClass]
public class TableUndoVerwaltungTests {

    #region Methods

    /// <summary>
    /// Mehrere Zell-Änderungen plus Zeilen-Anlegen und -Löschen; drei Speichern-Nachladen-Zyklen
    /// dürfen die Historie weder verlängern (Dubletten) noch kürzen; die ZeitUtc-Folge bleibt chronologisch.
    /// </summary>
    [TestMethod]
    public void Historie_Konstant_Und_Chronologisch_Ueber_Speicherzyklen() {
        var dir = TestDirs.NewLayoutFolder("TableUndo");
        var datei = Path.Combine(dir, "tu_zyk_" + TestSetup.RunId + ".btb");
        List<string> problems = [];

        var tbl = NeueTabelle(datei, problems);

        if (tbl is null) { Fail(dir, problems, "Tabelle nach dem Anlegen nicht benutzbar"); return; }

        var zeile1 = ZeileAnlegen(tbl, "wert1", "10", "zyk Zeile anlegen 1", problems);
        var zeile2 = ZeileAnlegen(tbl, "wert2", "20", "zyk Zeile anlegen 2", problems);

        if (zeile1 is null || zeile2 is null) { tbl.Dispose(); Fail(dir, problems, "Zeilen anlegen fehlgeschlagen"); return; }

        var f1 = MengeSetzen(tbl, zeile1, "111", "zyk Zelle 1");
        var f2 = MengeSetzen(tbl, zeile2, "222", "zyk Zelle 2");
        var oprDel = tbl.Row.Remove(zeile2, "zyk Zeile löschen");

        if (f1 is { Length: > 0 } || f2 is { Length: > 0 }) { tbl.Dispose(); Fail(dir, problems, "Zell-Änderungen: " + f1 + " " + f2); return; }

        if (oprDel.IsFailed) { tbl.Dispose(); Fail(dir, problems, "Zeile löschen: " + oprDel.FailedReason); return; }

        var fehler = TableAccess.SaveAndWait(tbl);

        if (fehler is { Length: > 0 }) { tbl.Dispose(); Fail(dir, problems, "Erste Speicherung: " + fehler); return; }

        var basisSaetze = tbl.Undos.Count;
        var basisHistorie = Historie(tbl);
        var basisEintraege = basisHistorie.Count;
        var basisMeta = MetaZaehler(basisHistorie);

        if (basisMeta < 4) { tbl.Dispose(); Fail(dir, problems, "Historie zu kurz: nur " + basisMeta + " echte Einträge"); return; }

        ChronologiePruefen(basisHistorie, problems);

        for (var zyklus = 1; zyklus <= 3; zyklus++) {
            var speicherFehler = TableAccess.SaveAndWait(tbl);
            tbl.Dispose();

            if (speicherFehler is { Length: > 0 }) { Fail(dir, problems, "Zyklus " + zyklus + ", speichern: " + speicherFehler); return; }

            List<string> ladeprobleme = [];
            tbl = TableAccess.LoadExisting(datei, ladeprobleme);
            problems.AddRange(ladeprobleme);

            if (tbl is null) { Fail(dir, problems, "Zyklus " + zyklus + ", laden fehlgeschlagen"); return; }

            var historie = Historie(tbl);

            if (tbl.Undos.Count != basisSaetze) { problems.Add("Zyklus " + zyklus + ": Satz-Zahl " + tbl.Undos.Count + ", erwartet " + basisSaetze); }

            if (historie.Count != basisEintraege) { problems.Add("Zyklus " + zyklus + ": Eintrags-Zahl " + historie.Count + ", erwartet " + basisEintraege); }

            var meta = MetaZaehler(historie);

            if (meta != basisMeta) { problems.Add("Zyklus " + zyklus + ": echte Einträge " + meta + ", erwartet " + basisMeta); }

            ChronologiePruefen(historie, problems);
        }

        tbl.Dispose();

        if (!TestDirs.KeepRequested()) { TestDirs.TryDeleteFolder(dir); }

        if (problems is { Count: > 0 }) { Assert.Fail("Historie über Speicherzyklen fehlerhaft:\r\n  - " + string.Join("\r\n  - ", problems) + "\r\nOrdner behalten: " + dir); }
    }

    /// <summary>
    /// Jeder echte Änderungs-Eintrag trägt einen Benutzer und eine plausible UTC-Zeit;
    /// die eigenen Aktionen der Test-Sitzung sind mit 'UNDOTEST' gestempelt.
    /// </summary>
    [TestMethod]
    public void Undo_Eintraege_Tragen_Benutzer_Und_Plausible_Zeiten() {
        var dir = TestDirs.NewLayoutFolder("TableUndo");
        var datei = Path.Combine(dir, "tu_meta_" + TestSetup.RunId + ".btb");
        List<string> problems = [];

        var tbl = NeueTabelle(datei, problems);

        if (tbl is null) { Fail(dir, problems, "Tabelle nach dem Anlegen nicht benutzbar"); return; }

        var alterBenutzer = Generic.UserName;
        var aktionsStart = DateTime.UtcNow.AddSeconds(-2);
        string aenderungsFehler;

        Generic.UserName = "UNDOTEST";

        try {
            var zeile1 = ZeileAnlegen(tbl, "meta1", "10", "meta Zeile 1", problems);
            var zeile2 = ZeileAnlegen(tbl, "meta2", "20", "meta Zeile 2", problems);

            if (zeile1 is null || zeile2 is null) {
                aenderungsFehler = "Zeilen anlegen fehlgeschlagen";
            } else {
                var f1 = MengeSetzen(tbl, zeile1, "11", "meta Zelle 1");
                var f2 = MengeSetzen(tbl, zeile2, "22", "meta Zelle 2");

                aenderungsFehler = f1 is { Length: > 0 } || f2 is { Length: > 0 } ? "Zell-Änderungen: " + f1 + " " + f2 : string.Empty;
            }
        } finally {
            Generic.UserName = alterBenutzer;
        }

        if (aenderungsFehler is { Length: > 0 } || problems is { Count: > 0 }) {
            tbl.Dispose();
            Fail(dir, problems, aenderungsFehler is { Length: > 0 } ? aenderungsFehler : "Änderungen fehlgeschlagen");
            return;
        }

        var fehler = TableAccess.SaveAndWait(tbl);
        var historie = Historie(tbl);
        tbl.Dispose();

        if (fehler is { Length: > 0 }) { Fail(dir, problems, "Speichern: " + fehler); return; }

        var meta = MetaZaehler(historie);

        if (meta < 4) { problems.Add("Zu wenige echte Einträge: " + meta + ", mindestens 4 erwartet"); }

        foreach (var eintrag in historie) {
            if (eintrag.ZeitUtc == DateTime.MinValue) { continue; }

            if (eintrag.Benutzer is not { Length: > 0 }) { problems.Add("Eintrag ohne Benutzer: " + eintrag.Pfad); }

            if (eintrag.ZeitUtc < aktionsStart) { problems.Add("ZeitUtc vor dem Test-Start: " + eintrag.ZeitUtc.Ticks + " (" + eintrag.Pfad + ")"); }

            if (eintrag.ZeitUtc > DateTime.UtcNow.AddSeconds(5)) { problems.Add("ZeitUtc in der Zukunft: " + eintrag.ZeitUtc.Ticks + " (" + eintrag.Pfad + ")"); }
        }

        foreach (var eintrag in historie) {
            if (!eintrag.Kommentar.StartsWith("meta ", StringComparison.Ordinal)) { continue; }

            if (!string.Equals(eintrag.Benutzer, "UNDOTEST", StringComparison.Ordinal)) {
                problems.Add("Eintrag '" + eintrag.Kommentar + "' trägt Benutzer '" + eintrag.Benutzer + "', erwartet 'UNDOTEST'");
            }
        }

        ChronologiePruefen(historie, problems);

        if (!TestDirs.KeepRequested()) { TestDirs.TryDeleteFolder(dir); }

        if (problems is { Count: > 0 }) { Assert.Fail("Meta-Stempel fehlerhaft:\r\n  - " + string.Join("\r\n  - ", problems) + "\r\nOrdner behalten: " + dir); }
    }

    /// <summary>
    /// Eine Zell-Änderung kommt als Wert-Delta an: je Änderung ein Eintrag mit dem Neu-Wert,
    /// der spätere Eintrag gewinnt und beide Deltas überstehen Speichern und Nachladen.
    /// </summary>
    [TestMethod]
    public void Zell_Aenderung_Wert_Delta_Und_Letzter_Stand_Gewinnt() {
        var dir = TestDirs.NewLayoutFolder("TableUndo");
        var datei = Path.Combine(dir, "tu_delta_" + TestSetup.RunId + ".btb");
        List<string> problems = [];

        var tbl = NeueTabelle(datei, problems);

        if (tbl is null) { Fail(dir, problems, "Tabelle nach dem Anlegen nicht benutzbar"); return; }

        var zeile = ZeileAnlegen(tbl, "delta", "10", "delta Anlegen", problems);

        if (zeile is null) { tbl.Dispose(); Fail(dir, problems, "Zeile anlegen fehlgeschlagen"); return; }

        var f1 = MengeSetzen(tbl, zeile, "4711", "delta eins");

        if (f1 is { Length: > 0 }) { tbl.Dispose(); Fail(dir, problems, "Änderung eins: " + f1); return; }

        var f2 = MengeSetzen(tbl, zeile, "9999", "delta zwei");

        if (f2 is { Length: > 0 }) { tbl.Dispose(); Fail(dir, problems, "Änderung zwei: " + f2); return; }

        var historie = Historie(tbl);
        var i1 = IndexVonKommentar(historie, "delta eins");
        var i2 = IndexVonKommentar(historie, "delta zwei");

        if (i1 < 0) { problems.Add("Eintrag 'delta eins' fehlt in der Historie."); }

        if (i2 < 0) { problems.Add("Eintrag 'delta zwei' fehlt in der Historie."); }

        if (i1 >= 0 && i2 >= 0) {
            if (!string.Equals(historie[i1].Wert, "4711", StringComparison.Ordinal)) { problems.Add("'delta eins' trägt Wert '" + historie[i1].Wert + "', erwartet '4711'"); }

            if (!string.Equals(historie[i2].Wert, "9999", StringComparison.Ordinal)) { problems.Add("'delta zwei' trägt Wert '" + historie[i2].Wert + "', erwartet '9999'"); }

            if (i2 <= i1) { problems.Add("'delta zwei' steht nicht hinter 'delta eins' (Index " + i2 + " vs " + i1 + ")"); }

            if (historie[i2].ZeitUtc < historie[i1].ZeitUtc) { problems.Add("ZeitUtc von 'delta zwei' liegt vor 'delta eins'"); }

            if (!historie[i2].Pfad.Contains("menge", StringComparison.OrdinalIgnoreCase)) { problems.Add("Pfad von 'delta zwei' nennt die Spalte nicht: " + historie[i2].Pfad); }
        }

        if (problems is { Count: > 0 }) { tbl.Dispose(); Assert.Fail("Wert-Delta fehlerhaft:\r\n  - " + string.Join("\r\n  - ", problems) + "\r\nOrdner behalten: " + dir); }

        var fehler = TableAccess.SaveAndWait(tbl);
        tbl.Dispose();

        if (fehler is { Length: > 0 }) { Fail(dir, problems, "Speichern: " + fehler); return; }

        List<string> ladeprobleme = [];
        tbl = TableAccess.LoadExisting(datei, ladeprobleme);
        problems.AddRange(ladeprobleme);

        if (tbl is null) { Fail(dir, problems, "Nachladen fehlgeschlagen"); return; }

        var historieNeu = Historie(tbl);
        var j1 = IndexVonKommentar(historieNeu, "delta eins");
        var j2 = IndexVonKommentar(historieNeu, "delta zwei");

        if (j1 < 0 || j2 < 0) {
            problems.Add("Nach dem Laden fehlen Deltas: eins=" + j1 + ", zwei=" + j2);
        } else {
            if (!string.Equals(historieNeu[j2].Wert, "9999", StringComparison.Ordinal)) { problems.Add("Nach dem Laden trägt der letzte Eintrag '" + historieNeu[j2].Wert + "', erwartet '9999'"); }

            if (j2 <= j1) { problems.Add("Nach dem Laden steht 'delta zwei' nicht hinter 'delta eins'"); }
        }

        var nameSpalte = tbl.Column["name"];
        var mengeSpalte = tbl.Column["menge"];

        if (nameSpalte is not { IsDisposed: false } nSpalte || mengeSpalte is not { IsDisposed: false } mSpalte) {
            problems.Add("Spalten nach dem Laden fehlen.");
        } else {
            var zeileNeu = TableFactory.FindRow(tbl, nSpalte, "delta", null);

            if (zeileNeu is not { IsDisposed: false } ziel) {
                problems.Add("Zeile 'delta' nach dem Laden nicht gefunden.");
            } else {
                TableFactory.CompareCell(ziel, mSpalte, "9999", "menge", "delta", problems);
            }
        }

        tbl.Dispose();

        if (!TestDirs.KeepRequested()) { TestDirs.TryDeleteFolder(dir); }

        if (problems is { Count: > 0 }) { Assert.Fail("Wert-Delta nach dem Nachladen fehlerhaft:\r\n  - " + string.Join("\r\n  - ", problems) + "\r\nOrdner behalten: " + dir); }
    }

    /// <summary>
    /// Anlegen, Ändern und Löschen einer Zeile erzeugen je Phase einen Meta-Eintrag in
    /// chronologischer Reihenfolge; die Reihenfolge übersteht Speichern und Nachladen.
    /// </summary>
    [TestMethod]
    public void Zeilen_Lebenslauf_Journalisiert_Und_Uebersteht_Neuladen() {
        var dir = TestDirs.NewLayoutFolder("TableUndo");
        var datei = Path.Combine(dir, "tu_leben_" + TestSetup.RunId + ".btb");
        List<string> problems = [];

        var tbl = NeueTabelle(datei, problems);

        if (tbl is null) { Fail(dir, problems, "Tabelle nach dem Anlegen nicht benutzbar"); return; }

        var zeile = ZeileAnlegen(tbl, "leben", "5", "leben anlegen", problems);

        if (zeile is null) { tbl.Dispose(); Fail(dir, problems, "Zeile anlegen fehlgeschlagen"); return; }

        var f = MengeSetzen(tbl, zeile, "55", "leben ändern");

        if (f is { Length: > 0 }) { tbl.Dispose(); Fail(dir, problems, "Zelle ändern: " + f); return; }

        var opr = tbl.Row.Remove(zeile, "leben löschen");

        if (opr.IsFailed) { tbl.Dispose(); Fail(dir, problems, "Zeile löschen: " + opr.FailedReason); return; }

        var historie = Historie(tbl);
        var iAn = IndexVonKommentar(historie, "leben anlegen");
        var iAe = IndexVonKommentar(historie, "leben ändern");
        var iLo = IndexVonKommentar(historie, "leben löschen");

        if (iAn < 0) { problems.Add("Anlegen-Eintrag fehlt in der Historie."); }

        if (iAe < 0) { problems.Add("Ändern-Eintrag fehlt in der Historie."); }

        if (iLo < 0) { problems.Add("Löschen-Eintrag fehlt in der Historie."); }

        if (iAn >= 0 && iAe >= 0 && iLo >= 0) {
            if (!(iAn < iAe && iAe < iLo)) { problems.Add("Reihenfolge im Journal falsch: anlegen=" + iAn + ", ändern=" + iAe + ", löschen=" + iLo); }

            if (!string.Equals(historie[iAe].Wert, "55", StringComparison.Ordinal)) { problems.Add("Ändern-Eintrag trägt Wert '" + historie[iAe].Wert + "', erwartet '55'"); }

            if (historie[iAe].ZeitUtc < historie[iAn].ZeitUtc || historie[iLo].ZeitUtc < historie[iAe].ZeitUtc) { problems.Add("Zeiten des Lebenslaufs sind nicht aufsteigend."); }
        }

        if (problems is { Count: > 0 }) { tbl.Dispose(); Assert.Fail("Zeilen-Lebenslauf fehlerhaft:\r\n  - " + string.Join("\r\n  - ", problems) + "\r\nOrdner behalten: " + dir); }

        var fehler = TableAccess.SaveAndWait(tbl);
        tbl.Dispose();

        if (fehler is { Length: > 0 }) { Fail(dir, problems, "Speichern: " + fehler); return; }

        List<string> ladeprobleme = [];
        tbl = TableAccess.LoadExisting(datei, ladeprobleme);
        problems.AddRange(ladeprobleme);

        if (tbl is null) { Fail(dir, problems, "Nachladen fehlgeschlagen"); return; }

        var historieNeu = Historie(tbl);
        var jAn = IndexVonKommentar(historieNeu, "leben anlegen");
        var jAe = IndexVonKommentar(historieNeu, "leben ändern");
        var jLo = IndexVonKommentar(historieNeu, "leben löschen");

        if (jAn < 0 || jAe < 0 || jLo < 0) {
            problems.Add("Nach dem Laden fehlen Lebenslauf-Einträge: anlegen=" + jAn + ", ändern=" + jAe + ", löschen=" + jLo);
        } else {
            if (!(jAn < jAe && jAe < jLo)) { problems.Add("Reihenfolge nach dem Laden falsch: anlegen=" + jAn + ", ändern=" + jAe + ", löschen=" + jLo); }

            if (!string.Equals(historieNeu[jAe].Wert, "55", StringComparison.Ordinal)) { problems.Add("Ändern-Eintrag trägt nach dem Laden '" + historieNeu[jAe].Wert + "', erwartet '55'"); }

            if (historieNeu[jAe].ZeitUtc == DateTime.MinValue || historieNeu[jLo].ZeitUtc == DateTime.MinValue) { problems.Add("Nach dem Laden fehlen Meta-Zeiten im Lebenslauf."); }
        }

        tbl.Dispose();

        if (!TestDirs.KeepRequested()) { TestDirs.TryDeleteFolder(dir); }

        if (problems is { Count: > 0 }) { Assert.Fail("Zeilen-Lebenslauf nach dem Nachladen fehlerhaft:\r\n  - " + string.Join("\r\n  - ", problems) + "\r\nOrdner behalten: " + dir); }
    }

    /// <summary>
    /// Eine identische Zell-Änderung bleibt still (kein Journal-Eintrag); eine echte Änderung
    /// ergibt genau einen Eintrag, und das Nachladen derselben Datei lässt die Historie nicht wachsen.
    /// </summary>
    [TestMethod]
    public void Identische_Zellaenderung_Still_Und_Nachladen_Ohne_Wachstum() {
        var dir = TestDirs.NewLayoutFolder("TableUndo");
        var datei = Path.Combine(dir, "tu_ident_" + TestSetup.RunId + ".btb");
        List<string> problems = [];

        var tbl = NeueTabelle(datei, problems);

        if (tbl is null) { Fail(dir, problems, "Tabelle nach dem Anlegen nicht benutzbar"); return; }

        var zeile = ZeileAnlegen(tbl, "ident", "10", "ident Anlegen", problems);

        if (zeile is null) { tbl.Dispose(); Fail(dir, problems, "Zeile anlegen fehlgeschlagen"); return; }

        var basisHistorie = Historie(tbl);
        var basisEintraege = basisHistorie.Count;
        var basisMeta = MetaZaehler(basisHistorie);

        var fStill = MengeSetzen(tbl, zeile, "10", "ident doppelt");

        if (fStill is { Length: > 0 }) { tbl.Dispose(); Fail(dir, problems, "Identische Änderung meldete einen Fehler: " + fStill); return; }

        var nachDoppelt = Historie(tbl);

        if (nachDoppelt.Count != basisEintraege) { problems.Add("Identische Änderung erzeugte Einträge: " + basisEintraege + " -> " + nachDoppelt.Count); }

        if (MetaZaehler(nachDoppelt) != basisMeta) { problems.Add("Identische Änderung erzeugte echte Einträge: " + basisMeta + " -> " + MetaZaehler(nachDoppelt)); }

        if (IndexVonKommentar(nachDoppelt, "ident doppelt") >= 0) { problems.Add("Die Still-Änderung wurde doch journalliert."); }

        var fEcht = MengeSetzen(tbl, zeile, "20", "ident echt");

        if (fEcht is { Length: > 0 }) { tbl.Dispose(); Fail(dir, problems, "Echte Änderung meldete einen Fehler: " + fEcht); return; }

        var nachEcht = Historie(tbl);

        if (nachEcht.Count != basisEintraege + 1) { problems.Add("Echte Änderung änderte die Eintrags-Zahl von " + basisEintraege + " auf " + nachEcht.Count + ", genau +1 erwartet"); }

        if (MetaZaehler(nachEcht) != basisMeta + 1) { problems.Add("Echte Änderung änderte die echten Einträge von " + basisMeta + " auf " + MetaZaehler(nachEcht) + ", genau +1 erwartet"); }

        if (IndexVonKommentar(nachEcht, "ident echt") < 0) { problems.Add("Der Eintrag 'ident echt' fehlt."); }

        if (problems is { Count: > 0 }) { tbl.Dispose(); Assert.Fail("Journal-Verhalten bei identischer Änderung fehlerhaft:\r\n  - " + string.Join("\r\n  - ", problems) + "\r\nOrdner behalten: " + dir); }

        var fehler = TableAccess.SaveAndWait(tbl);
        tbl.Dispose();

        if (fehler is { Length: > 0 }) { Fail(dir, problems, "Speichern: " + fehler); return; }

        for (var zyklus = 1; zyklus <= 2; zyklus++) {
            List<string> ladeprobleme = [];
            tbl = TableAccess.LoadExisting(datei, ladeprobleme);
            problems.AddRange(ladeprobleme);

            if (tbl is null) { Fail(dir, problems, "Zyklus " + zyklus + ", laden fehlgeschlagen"); return; }

            var historie = Historie(tbl);

            if (historie.Count != basisEintraege + 1) { problems.Add("Zyklus " + zyklus + ": Nachlassen ließ die Historie wachsen/schrumpfen: " + (basisEintraege + 1) + " -> " + historie.Count); }

            if (MetaZaehler(historie) != basisMeta + 1) { problems.Add("Zyklus " + zyklus + ": echte Einträge " + MetaZaehler(historie) + ", erwartet " + (basisMeta + 1)); }

            if (IndexVonKommentar(historie, "ident echt") < 0) { problems.Add("Zyklus " + zyklus + ": Der Eintrag 'ident echt' fehlt nach dem Laden."); }

            if (zyklus < 2) {
                var speicherFehler = TableAccess.SaveAndWait(tbl);
                tbl.Dispose();

                if (speicherFehler is { Length: > 0 }) { Fail(dir, problems, "Zyklus " + zyklus + ", speichern: " + speicherFehler); return; }
            } else {
                tbl.Dispose();
            }
        }

        if (!TestDirs.KeepRequested()) { TestDirs.TryDeleteFolder(dir); }

        if (problems is { Count: > 0 }) { Assert.Fail("Historien-Wachstum beim Nachladen fehlerhaft:\r\n  - " + string.Join("\r\n  - ", problems) + "\r\nOrdner behalten: " + dir); }
    }

    #endregion

    #region Helpers

    /// <summary>
    /// Legt eine neue Tabellen-Datei an, lädt sie und ergänzt die Spalten name und menge.
    /// Liefert null bei Problemen; die Meldungen stehen in problems.
    /// </summary>
    private static Table? NeueTabelle(string datei, List<string> problems) {
        var opr = Table.Create(datei, null);

        if (opr.IsFailed) {
            problems.Add("Anlegen fehlgeschlagen: " + opr.FailedReason);
            return null;
        }

        var tbl = TableAccess.LoadExisting(datei, problems);

        if (tbl is null) { return null; }

        if (tbl.Column.Add("name", "Name", null, string.Empty) is not { IsDisposed: false }) {
            problems.Add("Spalte 'name' konnte nicht angelegt werden.");
            tbl.Dispose();
            return null;
        }

        if (tbl.Column.Add("menge", "Menge", null, string.Empty) is not { IsDisposed: false }) {
            problems.Add("Spalte 'menge' konnte nicht angelegt werden.");
            tbl.Dispose();
            return null;
        }

        return tbl;
    }

    /// <summary>
    /// Legt eine Zeile mit Name-Wert über die Namens-Spalte an und setzt ihren Menge-Wert;
    /// liefert null bei Fehlschlag (Meldung in problems).
    /// </summary>
    private static RowItem? ZeileAnlegen(Table tbl, string rowName, string mengeWert, string kommentar, List<string> problems) {
        var nameSpalte = tbl.Column["name"];
        var mengeSpalte = tbl.Column["menge"];

        if (nameSpalte is not { IsDisposed: false } nSpalte || mengeSpalte is not { IsDisposed: false } mSpalte) {
            problems.Add("Basis-Spalten fehlen.");
            return null;
        }

        List<FilterItem> filters = [new(nSpalte, FilterType.Istgleich, nSpalte.AutoCorrect(rowName, true))];

        var opr = tbl.Row.Add([.. filters], kommentar);

        if (opr.IsFailed || opr.Value is not RowItem row) {
            problems.Add("Zeile anlegen '" + rowName + "': " + opr.FailedReason);
            return null;
        }

        var fehler = row.CellSet(mSpalte, mengeWert, kommentar);

        if (fehler is { Length: > 0 }) {
            problems.Add("Zelle setzen '" + rowName + "': " + fehler);
            return null;
        }

        return row;
    }

    /// <summary>
    /// Setzt den Menge-Wert einer Zeile; liefert leer bei Erfolg, sonst die Fehlermeldung.
    /// </summary>
    private static string MengeSetzen(Table tbl, RowItem zeile, string wert, string kommentar) {
        var spalte = tbl.Column["menge"];

        if (spalte is not { IsDisposed: false } ziel) { return "Spalte 'menge' fehlt."; }

        return zeile.CellSet(ziel, wert, kommentar);
    }

    /// <summary>
    /// Liefert alle Historien-Einträge der Tabelle als ausgewertete Fragment-Änderungen.
    /// </summary>
    private static UndoEintraege Historie(Table tbl) => FragmentChanges.Of<Table>(tbl.Undos, null);

    /// <summary>
    /// Index des ersten Eintrags mit dem gesuchten Kommentar; -1 wenn fehlend.
    /// </summary>
    private static int IndexVonKommentar(UndoEintraege eintraege, string kommentar) {
        for (var i = 0; i < eintraege.Count; i++) {
            if (string.Equals(eintraege[i].Kommentar, kommentar, StringComparison.Ordinal)) { return i; }
        }

        return -1;
    }

    /// <summary>
    /// Zählt die Einträge mit Meta-Stempel (echte Änderungs-Einträge, ZeitUtc gesetzt).
    /// </summary>
    private static int MetaZaehler(UndoEintraege eintraege) {
        var n = 0;

        foreach (var eintrag in eintraege) {
            if (eintrag.ZeitUtc != DateTime.MinValue) { n++; }
        }

        return n;
    }

    /// <summary>
    /// Prüft, dass echte Änderungs-Einträge eine nicht sinkende ZeitUtc-Folge bilden.
    /// </summary>
    private static void ChronologiePruefen(UndoEintraege eintraege, List<string> problems) {
        var letzte = DateTime.MinValue;

        foreach (var eintrag in eintraege) {
            if (eintrag.ZeitUtc == DateTime.MinValue) { continue; }

            if (eintrag.ZeitUtc < letzte) {
                problems.Add("ZeitUtc-Folge springt zurück: Eintrag '" + eintrag.Kommentar + "' (" + eintrag.ZeitUtc.Ticks + ") nach " + letzte.Ticks + " (Pfad " + eintrag.Pfad + ")");
                return;
            }

            letzte = eintrag.ZeitUtc;
        }
    }

    /// <summary>
    /// Versieht die Meldung mit der Problem-Liste und dem behaltenen Test-Ordner und bricht den Test ab.
    /// </summary>
    private static void Fail(string dir, List<string> problems, string meldung) {
        problems.Insert(0, meldung);
        Assert.Fail(meldung + "\r\nWeitere Probleme: " + string.Join("; ", problems) + "\r\nOrdner behalten: " + dir);
    }

    #endregion
}
