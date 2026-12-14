// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.IO;
using System.Text;

namespace BlueTable.Tests;

/// <summary>
/// Gemeinsamer Ablauf aller Formular- und Layout-Tests (.cfo/.bcr): anlegen und befüllen, speichern,
/// Roundtrip mit Byte-Vergleich der Snapshot-Stände, verwerfen, neu laden und Inhalt vergleichen,
/// Änderungsphasen (Seite neu, Item neu/ändern/löschen) mit je einem Speicher-/Lade-Rundtrip,
/// Abschluss mit Stabilitäts-Roundtrip. Jede Abweichung wird mit Datei und Inhalt gemeldet.
/// </summary>
public abstract class FormulaRoundtripTestBase {

    #region Properties

    /// <summary>
    /// Anzeigename des Layouts für Ordner und Meldungen.
    /// </summary>
    protected abstract string LayoutName { get; }

    /// <summary>
    /// Datei-Suffix der Hauptdatei (cfo oder bcr).
    /// </summary>
    protected abstract string Suffix { get; }

    #endregion

    #region Methods

    /// <summary>
    /// Der Gesamt-Ablauf: Anlegen, Befüllen, Roundtrip, Änderungsphasen, Abschluss-Roundtrip.
    /// </summary>
    [TestMethod]
    public void Roundtrip_Und_Aenderungen() {
        var dir = TestDirs.NewLayoutFolder(LayoutName);
        var baseName = "rf" + Suffix + TestSetup.RunId;
        var mainFile = Path.Combine(dir, baseName + "." + Suffix);

        var error = AnlegenUndBefuellen(mainFile);

        if (error is { Length: > 0 }) { Assert.Fail(LayoutName + " / Anlegen+Befüllen: " + error + "\r\nOrdner behalten: " + dir); }

        List<string> problems = [];

        RunRoundtrip(mainFile, problems);
        FailPhase(dir, "Roundtrip (Speichern/Verwerfen/Laden mit Vergleich)", problems);

        problems.Clear();
        RunChanges(mainFile, problems);
        FailPhase(dir, "Änderungen (Seite neu, Item neu/ändern/löschen)", problems);

        problems.Clear();
        RunRoundtrip(mainFile, problems);
        FailPhase(dir, "Abschluss-Roundtrip nach den Änderungen", problems);

        if (!TestDirs.KeepRequested()) { TestDirs.TryDeleteFolder(dir); }
    }

    /// <summary>
    /// Erzeugt die Ausgangsdatei; Standard: keine — das Laden über Get legt die neue Datei an.
    /// Überschrieben für Erstanlagen aus einem anderen Format (z. B. Legacy-Layout).
    /// </summary>
    protected virtual string DateiAnlegen(string mainFile) {
        _ = mainFile;
        return string.Empty;
    }

    #endregion

    #region Helpers

    /// <summary>
    /// Legt die Datei an, befüllt sie und speichert; liefert leer bei Erfolg, sonst den Fehlertext.
    /// </summary>
    private string AnlegenUndBefuellen(string mainFile) {
        var error = DateiAnlegen(mainFile);

        if (error is { Length: > 0 }) { return error; }

        List<string> problems = [];
        var cf = FormulaAccess.LoadExisting(mainFile, problems);

        if (cf is null) { return JoinProblems(problems, "Formular nach dem Anlegen nicht benutzbar"); }

        error = Befuellen(cf);

        if (error is { Length: > 0 }) {
            cf.Dispose();
            return error;
        }

        error = FormulaAccess.SaveAndWait(cf);
        cf.Dispose();
        return error;
    }

    /// <summary>
    /// Roundtrip: Laden, Inhalt merken, Speichern erzwingen mit Byte-Vergleich der Datei-Bestände,
    /// verwerfen, neu laden und den Inhalt mit dem gemerkten Stand gleichen; danach ein zweites Mal
    /// speichern — auch dieser Stand muss byte-identisch bleiben.
    /// </summary>
    private void RunRoundtrip(string mainFile, List<string> problems) {
        var dir = Path.GetDirectoryName(mainFile) ?? string.Empty;
        var mainFileRel = Path.GetFileName(mainFile).ToLowerInvariant();

        var vorSpeicherung = FileInventory.Of(dir);

        var cf = FormulaAccess.LoadExisting(mainFile, problems);

        if (cf is null) { return; }

        var gemerkt = InhaltsFingerabdruck(cf);

        FormulaAccess.ForceSaveRequired(cf);

        var error = FormulaAccess.SaveAndWait(cf);
        cf.Dispose();

        if (error is { Length: > 0 }) {
            problems.Add("Erste Speicherung: " + error);
            return;
        }

        var nachSpeicherung = FileInventory.Of(dir);
        FileInventory.CompareRoundtrip(LayoutName + " / erster Roundtrip", mainFileRel, vorSpeicherung, nachSpeicherung, ["snp"], [SaveableFile.SuffixOfFragments], [], true, problems);

        // Verwerfen war das Dispose; jetzt neu laden und den Inhalt vergleichen.
        var neu = FormulaAccess.LoadExisting(mainFile, problems);

        if (neu is null) { return; }

        var geladen = InhaltsFingerabdruck(neu);

        FormulaAccess.ForceSaveRequired(neu);
        error = FormulaAccess.SaveAndWait(neu);

        if (error is { Length: > 0 }) {
            problems.Add("Zweite Speicherung: " + error);
        } else {
            var abschluss = FileInventory.Of(dir);
            FileInventory.CompareRoundtrip(LayoutName + " / zweiter Roundtrip", mainFileRel, nachSpeicherung, abschluss, ["snp"], [SaveableFile.SuffixOfFragments], [], true, problems);
        }

        neu.Dispose();

        if (!string.Equals(gemerkt, geladen, StringComparison.Ordinal)) {
            problems.Add("Inhalt nach dem Neuladen abweichend:\r\n  gemerkt: " + gemerkt + "\r\n  geladen: " + geladen);
        }
    }

    /// <summary>
    /// Führt alle Änderungsphasen aus; jede Phase speichert, verwirft, lädt neu und gleicht den Inhalt.
    /// </summary>
    private static void RunChanges(string mainFile, List<string> problems) {
        SeiteNeu(mainFile, problems);
        ItemNeu(mainFile, problems);
        ItemAendern(mainFile, problems);
        ItemLoeschen(mainFile, problems);
    }

    /// <summary>
    /// Phase: Seite anlegen, speichern, nachladen und den Inhalt gleichen.
    /// </summary>
    private static void SeiteNeu(string mainFile, List<string> problems) {
        var cf = FormulaAccess.LoadExisting(mainFile, problems);

        if (cf is null) { return; }

        _ = cf.AddPage("Stressseite_" + TestSetup.RunId);

        var erwartet = InhaltsFingerabdruck(cf);

        var error = FormulaAccess.SaveAndWait(cf);
        cf.Dispose();

        if (error is { Length: > 0 }) {
            problems.Add("Seite neu / Speichern: " + error);
            return;
        }

        PruefeGeladenenStand(mainFile, erwartet, "Seite neu", problems);
    }

    /// <summary>
    /// Phase: Textfeld mit kritischen Werten anlegen, speichern, nachladen und den Inhalt gleichen.
    /// </summary>
    private static void ItemNeu(string mainFile, List<string> problems) {
        var cf = FormulaAccess.LoadExisting(mainFile, problems);

        if (cf is null) { return; }

        var page = cf.Pages.GetByCaption("Seite_Eins");

        if (page is not { IsDisposed: false }) {
            problems.Add("Item neu: Seite 'Seite_Eins' nicht gefunden.");
            cf.Dispose();
            return;
        }

        var error = TextfeldAnlegen(page, "Feld_B", "feld_b", "Neu ÄÖÜ ✓ \"Zitat\"|Pipe\r\nUmbruch", "Info B");

        if (error is { Length: > 0 }) {
            problems.Add("Item neu: " + error);
            cf.Dispose();
            return;
        }

        var erwartet = InhaltsFingerabdruck(cf);

        error = FormulaAccess.SaveAndWait(cf);
        cf.Dispose();

        if (error is { Length: > 0 }) {
            problems.Add("Item neu / Speichern: " + error);
            return;
        }

        PruefeGeladenenStand(mainFile, erwartet, "Item neu", problems);
    }

    /// <summary>
    /// Phase: Standardwert und QuickInfo eines Textfelds ändern, speichern, nachladen und den Inhalt gleichen.
    /// </summary>
    private static void ItemAendern(string mainFile, List<string> problems) {
        var cf = FormulaAccess.LoadExisting(mainFile, problems);

        if (cf is null) { return; }

        var item = FindeTextfeld(cf, "Feld_A");

        if (item is null) {
            problems.Add("Item ändern: Feld 'Feld_A' nicht gefunden.");
            cf.Dispose();
            return;
        }

        item.DefaultValue = "Geändert ÄÖÜ ✓ " + TestSetup.RunId;
        item.QuickInfo = "Neu gesetzt";

        var erwartet = InhaltsFingerabdruck(cf);

        var error = FormulaAccess.SaveAndWait(cf);
        cf.Dispose();

        if (error is { Length: > 0 }) {
            problems.Add("Item ändern / Speichern: " + error);
            return;
        }

        PruefeGeladenenStand(mainFile, erwartet, "Item ändern", problems);
    }

    /// <summary>
    /// Phase: Textfeld löschen, speichern, nachladen und prüfen, dass der Rest unverändert bleibt.
    /// </summary>
    private static void ItemLoeschen(string mainFile, List<string> problems) {
        var cf = FormulaAccess.LoadExisting(mainFile, problems);

        if (cf is null) { return; }

        var item = FindeTextfeld(cf, "Feld_A");

        if (item is null) {
            problems.Add("Item löschen: Feld 'Feld_A' nicht gefunden.");
            cf.Dispose();
            return;
        }

        var page = SeiteVonItem(cf, item);

        if (page is null) {
            problems.Add("Item löschen: Seite von 'Feld_A' nicht auffindbar.");
            cf.Dispose();
            return;
        }

        page.Remove(item);
        item.Dispose();

        var erwartet = InhaltsFingerabdruck(cf);

        var error = FormulaAccess.SaveAndWait(cf);
        cf.Dispose();

        if (error is { Length: > 0 }) {
            problems.Add("Item löschen / Speichern: " + error);
            return;
        }

        PruefeGeladenenStand(mainFile, erwartet, "Item löschen", problems);
    }

    /// <summary>
    /// Lädt erneut und gleicht den Inhalt mit dem erwarteten Stand; der Zeilenumbruch trennt die Fingerprint-Zeilen.
    /// </summary>
    private static void PruefeGeladenenStand(string mainFile, string erwartet, string phase, List<string> problems) {
        var neu = FormulaAccess.LoadExisting(mainFile, problems);

        if (neu is null) { return; }

        var geladen = InhaltsFingerabdruck(neu);
        neu.Dispose();

        if (!string.Equals(erwartet, geladen, StringComparison.Ordinal)) {
            problems.Add(phase + ": Inhalt nach dem Neuladen abweichend:\r\n  erwartet: " + erwartet + "\r\n  geladen: " + geladen);
        }
    }

    /// <summary>
    /// Füllt Seiten und Textfelder mit kritischen Werten; liefert leer bei Erfolg, sonst den Fehlertext.
    /// </summary>
    internal static string Befuellen(ConnectedFormula cf) {
        try {
            var seite1 = cf.AddPage("Seite_Eins");

            var error = TextfeldAnlegen(seite1, "Feld_A", "feld_a", "Wert ÄÖÜ ✓ \"Zitat\"", "Info A");

            if (error is { Length: > 0 }) { return error; }

            error = TextfeldAnlegen(seite1, "Feld_A2", "feld_a2", new string('L', 5000), string.Empty);

            return error is { Length: > 0 } ? error : string.Empty;
        } catch (Exception ex) {
            return "Befüllen: " + ex.GetType().Name + " " + ex.Message;
        }
    }

    /// <summary>
    /// Legt ein Textfeld mit Position und Inhalt an; liefert leer bei Erfolg, sonst den Fehlertext.
    /// </summary>
    internal static string TextfeldAnlegen(CollectionPadItem page, string keyName, string feldname, string standardWert, string quickinfo) {
        try {
            var item = new EasyTextPadItem(keyName, null) {
                Feldname = feldname,
                DefaultValue = standardWert,
                QuickInfo = quickinfo,
                AutoNext = true
            };
            item.InitialPosition(10, 10, 120, 24);
            page.Add(item);
            return string.Empty;
        } catch (Exception ex) {
            return "Textfeld " + keyName + ": " + ex.GetType().Name + " " + ex.Message;
        }
    }

    /// <summary>
    /// Sucht ein Textfeld über seinen Key über alle Seiten.
    /// </summary>
    internal static EasyTextPadItem? FindeTextfeld(ConnectedFormula cf, string keyName) {
        foreach (var page in cf.Pages) {
            if (page is not CollectionPadItem { IsDisposed: false } cpage) { continue; }

            foreach (var item in cpage.ToList()) {
                if (item is EasyTextPadItem { IsDisposed: false } eti && string.Equals(eti.KeyName, keyName, StringComparison.OrdinalIgnoreCase)) { return eti; }
            }
        }

        return null;
    }

    /// <summary>
    /// Liefert die Seite, die das angegebene Item enthält, oder null.
    /// </summary>
    internal static CollectionPadItem? SeiteVonItem(ConnectedFormula cf, PadItem item) {
        foreach (var page in cf.Pages) {
            if (page is not CollectionPadItem { IsDisposed: false } cpage) { continue; }

            foreach (var i in cpage.ToList()) {
                if (ReferenceEquals(i, item)) { return cpage; }
            }
        }

        return null;
    }

    /// <summary>
    /// Baut einen deterministischen Fingerabdruck des Inhalts: je Seite Caption, Raster, Größe und
    /// je Textfeld Key, Typ, Eigenschaften und Position. Dient dem Vergleich vor dem Verwerfen
    /// mit dem Stand nach dem Neuladen.
    /// </summary>
    internal static string InhaltsFingerabdruck(ConnectedFormula cf) {
        var sb = new StringBuilder();

        foreach (var page in cf.Pages) {
            if (page is not CollectionPadItem { IsDisposed: false } p) { _ = sb.Append("Seite=verworfen#"); continue; }

            _ = sb.Append("Seite=").Append(p.Caption)
                  .Append("|Grid=").Append(p.GridShow.ToString1_5()).Append('/').Append(p.GridSnap.ToString1_5())
                  .Append("|Größe=").Append(p.Breite.ToString1_5()).Append('x').Append(p.Höhe.ToString1_5())
                  .Append('#');

            foreach (var item in p.ToList()) {
                if (item is not { IsDisposed: false } it) { _ = sb.Append("Item=verworfen#"); continue; }

                _ = sb.Append("Item=").Append(it.KeyName).Append('|').Append(it.GetType().Name);

                if (it is EasyTextPadItem eti) {
                    var a = eti.CanvasUsedArea;
                    _ = sb.Append("|Feld=").Append(eti.Feldname)
                          .Append("|Wert=").Append(eti.DefaultValue)
                          .Append("|Info=").Append(eti.QuickInfo)
                          .Append("|NurLesen=").Append(eti.NurLesen)
                          .Append("|AutoNext=").Append(eti.AutoNext)
                          .Append("|Drehwinkel=").Append(eti.Drehwinkel.ToString1())
                          .Append("|Pos=").Append(a.X.ToString1_5()).Append(',').Append(a.Y.ToString1_5())
                          .Append(',').Append(a.Width.ToString1_5()).Append(',').Append(a.Height.ToString1_5());
                }

                _ = sb.Append('#');
            }
        }

        return sb.ToString();
    }

    /// <summary>
    /// Schlägt mit allen gesammelten Problemen fehl; der Ordner bleibt zur Analyse bestehen.
    /// </summary>
    private void FailPhase(string dir, string phase, List<string> problems) {
        if (problems.Count == 0) { return; }

        Assert.Fail(LayoutName + " / " + phase + ":\r\n  - " + string.Join("\r\n  - ", problems) + "\r\nOrdner behalten: " + dir);
    }

    private static string JoinProblems(List<string> problems, string fallback) => problems is { Count: > 0 } ? string.Join("; ", problems) : fallback;

    #endregion
}
