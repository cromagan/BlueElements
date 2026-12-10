// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.Collections.ObjectModel;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text.Json.Nodes;
using BlueScript.ScriptVariables;
using BlueTable.ColumnFormats;

namespace BlueTable.Tests;

/// <summary>
/// Vollständiger Feld-Roundtrip: Eine Tabelle im Temp-Ordner wird in jedem erreichbaren
/// Feld mit einem unverkennbaren Wert befüllt — Kopf-Eigenschaften, Spalten-Eigenschaften,
/// Skripte, Kopf-Variablen, Unique-Definitionen, Spaltenansichten, Sortier-Definition,
/// Zeilen und Zellen. Nach dem Verwerfen wird die Tabelle zweimal neu geladen; jeder
/// Feldstand muss dem Stand unmittelbar vor dem Speichern entsprechen. Die Erwartung
/// wird aus dem beobachteten In-Memory-Stand genommen, damit setterseitige
/// Normalisierungen nicht als Fehler erscheinen.
/// </summary>
[TestClass]
public class TableFullFieldRoundtripTests {

    #region Properties

    /// <summary>
    /// Lauf-Kennung der unverkennbaren Werte; je Testlauf anders (aus TestSetup.RunId).
    /// </summary>
    private static string K => TestSetup.RunId;

    #endregion

    #region Methods

    /// <summary>
    /// Der Gesamt-Ablauf: anlegen, befüllen, Snapshot nehmen, speichern, verwerfen,
    /// zweimal laden und je den kompletten Feldstand vergleichen.
    /// </summary>
    [TestMethod]
    public void Roundtrip_Alle_Felder() {
        var dir = TestDirs.NewLayoutFolder("Table_alle_Felder");
        var mainFile = Path.Combine(dir, "ff" + TestSetup.RunId + ".btb");
        List<string> problems = [];

        // 1. Anlegen und befüllen; der Snapshot stammt aus dem Stand vor dem Speichern.
        var opr = Table.Create(mainFile, null);

        if (opr.IsFailed) {
            Assert.Fail("Anlegen fehlgeschlagen: " + opr.FailedReason + "\r\nOrdner behalten: " + dir);
            return;
        }

        List<string> ladefehler = [];
        var tbl = TableAccess.LoadExisting(mainFile, ladefehler);
        problems.AddRange(ladefehler);

        if (tbl is null) {
            Assert.Fail("Tabelle nach dem Anlegen nicht benutzbar: " + Join(problems) + "\r\nOrdner behalten: " + dir);
            return;
        }

        var befuellFehler = AllesBefuellen(tbl, problems);
        var snapshotVorSpeichern = Snapshot(tbl, problems);

        var saveFehler = TableAccess.SaveAndWait(tbl);
        tbl.Dispose();

        if (befuellFehler is { Length: > 0 } || saveFehler is { Length: > 0 } || problems.Count > 0) {
            Assert.Fail("Befüllen/Speichern: " + (befuellFehler is { Length: > 0 } ? befuellFehler + "; " : string.Empty)
                + (saveFehler is { Length: > 0 } ? "Speichern: " + saveFehler + "; " : string.Empty) + Join(problems) + "\r\nOrdner behalten: " + dir);
            return;
        }

        // Einmalige Reparatur-Übernahme: Laden und sofortiges Speichern schreibt die
        // beim ersten Laden gelaufene Reparatur in die Datei (Muster der Layout-Tests).
        List<string> reparaturFehler = [];
        var rep = TableAccess.LoadExisting(mainFile, reparaturFehler);

        if (rep is null) {
            Assert.Fail("Reparatur-Laden fehlgeschlagen: " + Join(reparaturFehler) + "\r\nOrdner behalten: " + dir);
            return;
        }

        var repSave = TableAccess.SaveAndWait(rep);
        rep.Dispose();

        if (repSave is { Length: > 0 }) {
            Assert.Fail("Reparatur-Speichern: " + repSave + "\r\nOrdner behalten: " + dir);
            return;
        }

        // 2. Verwerfen und erneut laden: Der reparierte Stand ist die Erwartung.
        if (!LadenUndAufnehmen(mainFile, "Laden 2", out var snapshot2, problems)) {
            Assert.Fail("Laden 2 fehlgeschlagen: " + Join(problems) + "\r\nOrdner behalten: " + dir);
            return;
        }

        // Inhalts-Prüfung: Der geladene Stand muss den vor dem Speichern gesetzten Werten
        // entsprechen; nur dokumentierte Ladereparaturen dürfen abweichen.
        VergleicheMitReparaturToleranz(snapshotVorSpeichern, snapshot2, problems);

        var snapshot1 = snapshot2;

        // 3. Erneut verwerfen und laden: Auch dieser Stand muss stabil bleiben.
        if (!LadenUndAufnehmen(mainFile, "Laden 3", out var snapshot3, problems)) {
            Assert.Fail("Laden 3 fehlgeschlagen: " + Join(problems) + "\r\nOrdner behalten: " + dir);
            return;
        }

        Vergleiche(snapshot1, snapshot3, "Laden 3", problems);

        // 4. Kernwerte unabhängig vom Snapshot prüfen: Was geschrieben wurde, muss ladenbar sein.
        KernwertePruefen(mainFile, problems);

        if (problems.Count > 0) {
            Assert.Fail("Feld-Roundtrip abweichend:\r\n  - " + string.Join("\r\n  - ", problems) + "\r\nOrdner behalten: " + dir);
            return;
        }

        if (!TestDirs.KeepRequested()) { TestDirs.TryDeleteFolder(dir); }
    }

    /// <summary>
    /// Kopier-Roundtrip: Eine befüllte Quelle wird über <see cref="Table.Update"/> in eine
    /// zweite Datei übernommen. Die Kopie muss nach dem Verwerfen und Neu-Laden den
    /// kompletten Feldstand der Quelle tragen; die Quelle darf durch den Kopiervorgang
    /// weder im Speicher (Variablen-Stand) noch auf der Datei (SaveRequired, Datei-Stand)
    /// verändert werden.
    /// </summary>
    [TestMethod]
    public void Kopie_Roundtrip_QuelleUnveraendert() {
        var dir = TestDirs.NewLayoutFolder("Table_Kopie");
        var quelldatei = Path.Combine(dir, "fq" + TestSetup.RunId + ".btb");
        var kopiedatei = Path.Combine(dir, "fk" + TestSetup.RunId + ".btb");
        List<string> problems = [];

        // 1. Quelle anlegen, befüllen, speichern, verwerfen, sauber laden.
        var opr = Table.Create(quelldatei, null);

        if (opr.IsFailed) {
            Assert.Fail("Quelle anlegen fehlgeschlagen: " + opr.FailedReason + "\r\nOrdner behalten: " + dir);
            return;
        }

        List<string> ladefehler = [];
        var quelle = TableAccess.LoadExisting(quelldatei, ladefehler);
        problems.AddRange(ladefehler);

        if (quelle is null) {
            Assert.Fail("Quelle nach dem Anlegen nicht benutzbar: " + Join(problems) + "\r\nOrdner behalten: " + dir);
            return;
        }

        var befuellFehler = AllesBefuellen(quelle, problems);
        var saveQ = TableAccess.SaveAndWait(quelle);
        quelle.Dispose();

        if (befuellFehler is { Length: > 0 } || saveQ is { Length: > 0 } || problems.Count > 0) {
            Assert.Fail("Quelle befüllen/speichern: " + befuellFehler + "; " + saveQ + "; " + Join(problems) + "\r\nOrdner behalten: " + dir);
            return;
        }

        ladefehler.Clear();
        quelle = TableAccess.LoadExisting(quelldatei, ladefehler);
        problems.AddRange(ladefehler);

        if (quelle is null) {
            Assert.Fail("Quelle nach dem Laden nicht benutzbar: " + Join(problems) + "\r\nOrdner behalten: " + dir);
            return;
        }

        var snapshotQuelle = Snapshot(quelle, problems);
        var variablenVorher = VariablenZustand(quelle);

        // 2. Kopie anlegen und den Stand übernehmen.
        var oprK = Table.Create(kopiedatei, null);

        if (oprK.IsFailed) {
            quelle.Dispose();
            Assert.Fail("Kopie anlegen fehlgeschlagen: " + oprK.FailedReason + "\r\nOrdner behalten: " + dir);
            return;
        }

        ladefehler.Clear();
        var kopie = TableAccess.LoadExisting(kopiedatei, ladefehler);
        problems.AddRange(ladefehler);

        if (kopie is null) {
            quelle.Dispose();
            Assert.Fail("Kopie nach dem Anlegen nicht benutzbar: " + Join(problems) + "\r\nOrdner behalten: " + dir);
            return;
        }

        var updateFehler = kopie.Update(quelle, "Übernahme im Testlauf");

        if (updateFehler is { Length: > 0 }) { problems.Add("Übernehmen: " + updateFehler); }

        // Die Quelle darf der Kopiervorgang nicht anfassen: Variablen-Stand unverändert,
        // kein ausstehender Speicherstand (früher Zwang auf ReadOnly=true und doppelte
        // Verkabelung haben die Quelle dirty gesetzt).
        var variablenNachher = VariablenZustand(quelle);

        foreach (var pair in variablenVorher) {
            if (!variablenNachher.TryGetValue(pair.Key, out var nachher)) {
                problems.Add("QuelleVariable fehlt nach der Kopie: " + pair.Key);
                continue;
            }

            if (nachher != pair.Value) { problems.Add("QuelleVariable '" + pair.Key + "' nach der Kopie verändert: " + nachher + ", vorher " + pair.Value); }
        }

        foreach (var key in variablenNachher.Keys) {
            if (!variablenVorher.ContainsKey(key)) { problems.Add("QuelleVariable unerwartet nach der Kopie: " + key); }
        }

        if (quelle.SaveRequired) { problems.Add("Quelle durch den Kopiervorgang verändert (SaveRequired)."); }

        var saveK = TableAccess.SaveAndWait(kopie);
        kopie.Dispose();
        quelle.Dispose();

        if (saveK is { Length: > 0 } || problems.Count > 0) {
            Assert.Fail("Kopie speichern: " + saveK + "; " + Join(problems) + "\r\nOrdner behalten: " + dir);
            return;
        }

        // 3. Kopie verwerfen, neu laden, kompletten Feldstand gegen die Quelle vergleichen.
        ladefehler.Clear();
        var kopie2 = TableAccess.LoadExisting(kopiedatei, ladefehler);
        problems.AddRange(ladefehler);

        if (kopie2 is null) {
            Assert.Fail("Kopie nach dem Laden nicht benutzbar: " + Join(problems) + "\r\nOrdner behalten: " + dir);
            return;
        }

        var snapshotKopie = Snapshot(kopie2, problems);
        Vergleiche(snapshotQuelle, snapshotKopie, "Kopie Feldstand", problems);
        kopie2.Dispose();

        // 4. Quelle erneut laden: Auch ihr Datei-Stand muss unverändert sein.
        ladefehler.Clear();
        var quelle2 = TableAccess.LoadExisting(quelldatei, ladefehler);
        problems.AddRange(ladefehler);

        if (quelle2 is null) {
            Assert.Fail("Quelle nach der Kopie nicht benutzbar: " + Join(problems) + "\r\nOrdner behalten: " + dir);
            return;
        }

        Vergleiche(snapshotQuelle, Snapshot(quelle2, problems), "Quelle nach Kopie", problems);
        quelle2.Dispose();

        // 5. Kernwerte direkt in der Kopie prüfen (inkl. ReadOnly der Variablen, GUI-Kennung, Pin/Similarity).
        KernwertePruefen(kopiedatei, problems);

        if (problems.Count > 0) {
            Assert.Fail("Kopier-Roundtrip abweichend:\r\n  - " + string.Join("\r\n  - ", problems) + "\r\nOrdner behalten: " + dir);
            return;
        }

        if (!TestDirs.KeepRequested()) { TestDirs.TryDeleteFolder(dir); }
    }

    /// <summary>
    /// Prüft zentrale unverkennbare Werte direkt gegen die geladene Tabelle.
    /// </summary>
    private static void KernwertePruefen(string mainFile, List<string> problems) {
        List<string> ladefehler = [];
        var tbl = TableAccess.LoadExisting(mainFile, ladefehler);
        problems.AddRange(ladefehler);

        if (tbl is null) { return; }

        if (!string.Equals(tbl.Caption, "FF-Titel ÄÖÜ ✓ " + K, StringComparison.Ordinal)) { problems.Add("Kernwert Caption abweichend: '" + tbl.Caption + "'"); }

        if (tbl.Column["menge"] is not { IsDisposed: false } menge || !string.Equals(menge.Caption, "FF-Menge " + K, StringComparison.Ordinal)) {
            problems.Add("Kernwert Spalte menge/Caption abweichend.");
        }

        var script = tbl.EventScript.GetByKey("ff_script1");

        if (script is not { IsDisposed: false }) {
            problems.Add("Kernwert Skript ff_script1 fehlt.");
        } else if (script.QuickInfo is not { Length: > 0 } || !script.QuickInfo.Contains("FF-Skript", StringComparison.Ordinal)) {
            problems.Add("Kernwert Skript ff_script1/QuickInfo abweichend: '" + script.QuickInfo + "'");
        }

        var variablen = tbl.Variables.Count(v => v.KeyName.StartsWith("ff_var", StringComparison.OrdinalIgnoreCase));

        if (variablen != 2) { problems.Add("Kernwert Kopf-Variablen: " + variablen.ToString1() + " von 2 vorhanden."); }

        if (tbl.Variables.GetByKey("ff_var1") is { IsDisposed: false } v1) {
            if (!v1.ValueForReplace.Contains("FF-Wert 1", StringComparison.Ordinal)) { problems.Add("Kernwert Variable ff_var1/Value abweichend: '" + v1.ValueForReplace + "'"); }

            if (!string.Equals(v1.MyClassId, StringScriptVariable.ClassId, StringComparison.Ordinal)) { problems.Add("Kernwert Variable ff_var1/Typ abweichend: '" + v1.MyClassId + "'"); }
        }

        if (tbl.ColumnArrangements.GetByKey("ff_ansicht1") is { IsDisposed: false } ansicht) {
            if (ansicht.ShowHead) { problems.Add("Kernwert Ansicht ff_ansicht1/ShowHead abweichend (true)."); }

            if (ansicht.FilterRows != 7) { problems.Add("Kernwert Ansicht ff_ansicht1/FilterRows abweichend: " + ansicht.FilterRows.ToString1()); }

            if (ansicht.Count != 2) { problems.Add("Kernwert Ansicht ff_ansicht1/Einträge: " + ansicht.Count.ToString1() + " statt 2."); }
        }

        if (tbl.UniqueValues.Count == 0) { problems.Add("Kernwert Unique-Definitionen fehlen."); }

        if (!tbl.ColumnArrangements.Any(v => string.Equals(v.KeyName, "ff_ansicht1", StringComparison.OrdinalIgnoreCase))) {
            problems.Add("Kernwert Ansicht ff_ansicht1 fehlt.");
        }

        var zeilen = tbl.RowsInSaveOrder();

        if (zeilen.Count != 8) { problems.Add("Kernwert Zeilenzahl: " + zeilen.Count.ToString1() + " statt 8."); }

        // Persistente Pin-Spalte in Ansicht 2: muss als PinColumnItem mit VIR_PIN zurückkehren.
        if (tbl.ColumnArrangements.GetByKey("ff_ansicht2") is not { IsDisposed: false } ansicht2Pin) {
            problems.Add("Kernwert Ansicht ff_ansicht2 fehlt (Pin-Prüfung).");
        } else {
            var pinEintrag = ansicht2Pin.GetByKey("VIR_PIN");

            if (pinEintrag is not PinColumnItem) {
                problems.Add("Kernwert Pin-Eintrag: nicht vom Typ PinColumnItem, sondern " + (pinEintrag?.GetType().Name ?? "fehlt") + ".");
            } else if (pinEintrag is not { IsDisposed: false } pinOk) {
                problems.Add("Kernwert Pin-Eintrag ist verworfen.");
            } else {
                if (!pinOk.Permanent) { problems.Add("Kernwert Pin-Eintrag/Permanent abweichend (false)."); }
                if (pinOk.Horizontal) { problems.Add("Kernwert Pin-Eintrag/Horizontal abweichend (true)."); }
            }

            // Persistente Ähnlichkeits-Spalte: muss als SimilarityColumnItem mit VIR_SIMILARITY zurückkehren.
            var simEintrag = ansicht2Pin.GetByKey("VIR_SIMILARITY");

            if (simEintrag is not SimilarityColumnItem) {
                problems.Add("Kernwert Ähnlichkeits-Eintrag: nicht vom Typ SimilarityColumnItem, sondern " + (simEintrag?.GetType().Name ?? "fehlt") + ".");
            } else if (simEintrag is not { IsDisposed: false } simOk) {
                problems.Add("Kernwert Ähnlichkeits-Eintrag ist verworfen.");
            } else {
                if (!simOk.Permanent) { problems.Add("Kernwert Ähnlichkeits-Eintrag/Permanent abweichend (false)."); }
                if (!simOk.Horizontal) { problems.Add("Kernwert Ähnlichkeits-Eintrag/Horizontal abweichend (false)."); }
            }
        }

        // Skript-Variablen von ff_script1
        var scriptKern = tbl.EventScript.GetByKey("ff_script1");

        if (scriptKern is not { IsDisposed: false } sk) {
            problems.Add("Kernwert Skript-Variable: ff_script1 fehlt.");
        } else {
            var sv1 = sk.SavedVariables.GetByKey("ff_sv1");

            if (sv1 is not { IsDisposed: false }) {
                problems.Add("Kernwert Skript-Variable ff_sv1 fehlt.");
            } else {
                if (!sv1.ValueForReplace.Contains("FF-SV 1", StringComparison.Ordinal)) { problems.Add("Kernwert Skript-Variable ff_sv1/Value abweichend: '" + sv1.ValueForReplace + "'"); }

                if (!string.Equals(sv1.MyClassId, StringScriptVariable.ClassId, StringComparison.Ordinal)) { problems.Add("Kernwert Skript-Variable ff_sv1/Typ abweichend: '" + sv1.MyClassId + "'"); }
            }

            if (sk.SavedVariables.GetByKey("ff_sv2") is not { IsDisposed: false } sv2 || !sv2.ReadOnly) {
                problems.Add("Kernwert Skript-Variable ff_sv2 fehlt oder ReadOnly abweichend.");
            }
        }

        // Skript 2 trägt einen GUI-Befehl; UsesGuiCommands muss den Stand überleben.
        if (tbl.EventScript.GetByKey("ff_script2") is not { IsDisposed: false } guiScript || !guiScript.UsesGuiCommands) {
            problems.Add("Kernwert Skript ff_script2 fehlt oder UsesGuiCommands abweichend (false).");
        }

        if (tbl.EventScript.EventScriptVersion != new DateTime(2026, 12, 2, 15, 30, 45, DateTimeKind.Utc)) {
            problems.Add("Kernwert EventScriptVersion abweichend: " + ZeitStempel(tbl.EventScript.EventScriptVersion));
        }

        if (tbl.Column["zahlen"] is { IsDisposed: false } zahlenKern) {
            if (!zahlenKern.IgnoreAtRowFilter) { problems.Add("Kernwert zahlen/IgnoreAtRowFilter abweichend (false)."); }
        } else {
            problems.Add("Kernwert Spalte zahlen fehlt.");
        }

        if (tbl.Column["farbe"] is { IsDisposed: false } farbeKern) {
            if (farbeKern.RelationType != RelationType.CellValues) { problems.Add("Kernwert farbe/RelationType abweichend: " + farbeKern.RelationType); }
            if (!string.Equals(farbeKern.LinkedTableTableName, "FF_" + K + "_Zieltabelle", StringComparison.Ordinal)) { problems.Add("Kernwert farbe/LinkedTableTableName abweichend: '" + farbeKern.LinkedTableTableName + "'"); }
            if (!string.Equals(farbeKern.ColumnKeyOfLinkedTable, "1234567890", StringComparison.Ordinal)) { problems.Add("Kernwert farbe/ColumnKeyOfLinkedTable abweichend: '" + farbeKern.ColumnKeyOfLinkedTable + "'"); }
        } else {
            problems.Add("Kernwert Spalte farbe fehlt.");
        }

        if (tbl.Column["anmerkung"] is { IsDisposed: false } anmerkungKern) {
            if (!string.Equals(anmerkungKern.ControlStrategy, "Combobox", StringComparison.Ordinal)) { problems.Add("Kernwert anmerkung/ControlStrategy abweichend: '" + anmerkungKern.ControlStrategy + "'"); }

            var canon = JsonCanon(anmerkungKern.ControlStrategyParameter);

            if (!canon.Contains("ff-voice=", StringComparison.Ordinal) || !canon.Contains("\"FF-Stimme " + K + "\"", StringComparison.Ordinal)) { problems.Add("Kernwert anmerkung/ControlStrategyParameter abweichend: '" + canon + "'"); }
        } else {
            problems.Add("Kernwert Spalte anmerkung fehlt.");
        }

        tbl.Dispose();
    }

    #endregion

    #region private Methoden

    /// <summary>
    /// Befüllt alle Feldbereiche der Tabelle; liefert bei Fehlern die Meldung, sonst leer.
    /// </summary>
    internal static string AllesBefuellen(Table tbl, List<string> problems) {
        var error = SpaltenAnlegen(tbl);

        if (error is { Length: > 0 }) { return error; }

        KopfBefuellen(tbl);
        SkripteAnlegen(tbl, problems);
        VariablenAnlegen(tbl, problems);
        UniquesAnlegen(tbl);
        AnsichtenAnlegen(tbl, problems);
        SortierungSetzen(tbl);
        ZeilenBefuellen(tbl, problems);

        RowCollection.InvalidatedRowsManager.DoAllInvalidatedRows(null, true, null);
        return string.Empty;
    }

    /// <summary>
    /// Legt die Spalten mit unverkennbaren Kopf-Werten an.
    /// </summary>
    private static string SpaltenAnlegen(Table tbl) {
        var format = FormatOf("TextOneLine");

        if (format is null) { return "Format 'TextOneLine' nicht gefunden."; }

        if (tbl.Column.Add("name", "FF-Name " + K, format, "FF-QI Name " + K) is null ||
            tbl.Column.Add("menge", "FF-Menge " + K, format, "FF-QI Menge " + K) is null ||
            tbl.Column.Add("notiz", "FF-Notiz " + K, format, "FF-QI Notiz " + K) is null ||
            tbl.Column.Add("zahlen", "FF-Zahlen " + K, format, "FF-QI Zahlen " + K) is null ||
            tbl.Column.Add("anmerkung", "FF-Anmerkung " + K, format, "FF-QI Anmerkung " + K) is null ||
            tbl.Column.Add("farbe", "FF-Farbe " + K, format, "FF-QI Farbe " + K) is null) {
            return "Basis-Spalten konnten nicht angelegt werden.";
        }

        if (tbl.Column.Add("chunk", "FF-Chunk " + K, format, "FF-QI Chunk " + K) is not { IsDisposed: false } chunkSpalte) {
            return "Chunk-Spalte konnte nicht angelegt werden.";
        }

        chunkSpalte.Value_for_Chunk = ChunkType.ByName;
        tbl.Column.GetSystems();

        if (tbl.Column["name"] is not { IsDisposed: false } name ||
            tbl.Column["menge"] is not { IsDisposed: false } menge ||
            tbl.Column["notiz"] is not { IsDisposed: false } notiz ||
            tbl.Column["zahlen"] is not { IsDisposed: false } zahlen ||
            tbl.Column["anmerkung"] is not { IsDisposed: false } anmerkung ||
            tbl.Column["farbe"] is not { IsDisposed: false } farbe) {
            return "Basis-Spalten nach dem Anlegen nicht gefunden.";
        }

        // Spalte 'name': Schlüssel-Spalte
        name.IsFirst = true;
        name.IsKeyColumn = true;
        name.CaptionGroup1 = "FF-Gruppe 1 " + K;
        name.CaptionGroup2 = "FF-Gruppe 2 " + K;
        name.CaptionGroup3 = "FF-Gruppe 3 " + K;
        name.CaptionBitmapCode = "FF-Bitmap " + K;

        // Spalte 'menge': Nachbearbeitung und Listen
        menge.AfterEditDoUCase = true;
        menge.AfterEditAutoCorrect = true;
        menge.AfterEditQuickSortRemoveDouble = true;
        menge.AfterEditAutoReplace = Liste("AA1", "BB2");
        menge.AfterEditRound = 2;
        menge.AutoFilterJoker = "*";
        menge.SortType = SortierTyp.ZahlenwertFloat;
        menge.SimilarityWeight = 1.5f;
        menge.DropDownItems = Liste("DD1-" + K, "DD2-" + K, "DD3-" + K);
        menge.Relationship_to_First = true;

        // Spalte 'notiz': Mehrzeilig und Optik
        notiz.MultiLine = true;
        notiz.MaxTextLineLength = 99;
        notiz.ForeColor = Color.FromArgb(12, 34, 56);
        notiz.BackColor = Color.FromArgb(240, 200, 160);
        notiz.BackgroundStyle = ColumnBackgroundStyle.Darken;
        notiz.LineStyleLeft = ColumnLineStyle.Dünn;
        notiz.LineStyleRight = ColumnLineStyle.Dick;
        notiz.Align = AlignmentHorizontal.Zentriert;
        notiz.FixedColumnWidth = 123;
        notiz.ShowValuesOfOtherCellsInDropdown = true;

        // Spalte 'zahlen': Eingabe-Prüfung und Verknüpfungs-Metadaten
        zahlen.AdditionalFormatCheck = AdditionalCheck.Integer;
        zahlen.EditableWithTextInput = true;
        zahlen.EditAllowedDespiteLock = true;
        zahlen.DoOpticalTranslation = TranslationType.Übersetzen;
        zahlen.MinTextLength = 2;
        zahlen.MaxTextLength = 777;
        zahlen.AllowedChars = "0123ABCabc";
        zahlen.ForbiddenChars = "<>|";
        zahlen.FilterOptions = FilterOptions.Enabled | FilterOptions.TextFilterEnabled;
        zahlen.ScriptType = ScriptType.Numeral_Readonly;
        zahlen.IgnoreAtRowFilter = true;

        // Spalte 'anmerkung': Regeln und Rechte
        anmerkung.RegexCheck = "^FF_[0-9]+$";
        anmerkung.PermissionGroupsChangeCell = Liste("PG_A-" + K, "PG_B-" + K);
        anmerkung.LinkedCellFilter = Liste("LF1-" + K, "LF2-" + K);
        anmerkung.ColumnTags = "FF-CT1-" + K + " FF-CT2-" + K;
        anmerkung.AdminInfo = "FF-AdminInfo Spalte " + K;
        anmerkung.DefaultRenderer = "FF-Renderer " + K;
        anmerkung.RendererSettings = "FF-RenderSettings " + K;
        anmerkung.ControlStrategy = "Combobox";
        anmerkung.ControlStrategyParameter = JsonObjectBauen(["spellcheckingenabled", "textformatingallowed", "ff-voice"], [JsonValue.Create(false), JsonValue.Create(true), JsonValue.Create("FF-Stimme " + K)]);

        // Spalte 'farbe': Ansichts-Verhalten und Verknüpfungs-Metadaten (keine Zellwerte,
        // damit die Verknüpfung den Zell-Zugriff nicht blockiert)
        farbe.FilterOptions = FilterOptions.ExtendedFilterEnabled;
        farbe.ScriptType = ScriptType.String_Readonly;
        farbe.Align = AlignmentHorizontal.Rechts;
        farbe.RelationType = RelationType.CellValues;
        farbe.ColumnKeyOfLinkedTable = "1234567890";
        farbe.LinkedTableTableName = "FF_" + K + "_Zieltabelle";

        // System-Info je Spalte: unverkennbarer Eintrag statt des leeren Stands, der
        // bei jedem Laden neu mit der aktuellen Zeit gestempelt würde.
        name.AddSystemInfo("FF-System", K);
        menge.AddSystemInfo("FF-System", K);
        notiz.AddSystemInfo("FF-System", K);
        zahlen.AddSystemInfo("FF-System", K);
        anmerkung.AddSystemInfo("FF-System", K);
        farbe.AddSystemInfo("FF-System", K);
        chunkSpalte.AddSystemInfo("FF-System", K);

        return string.Empty;
    }

    /// <summary>
    /// Befüllt die Kopf-Eigenschaften der Tabelle mit unverkennbaren Werten; die
    /// Lauf-Kennung macht die Werte je Testlauf anders.
    /// </summary>
    private static void KopfBefuellen(Table tbl) {
        tbl.Caption = "FF-Titel ÄÖÜ ✓ " + K;
        tbl.RowQuickInfo = "FF-RowQuickInfo " + K;
        tbl.StandardFormulaFile = "FF_Standard_" + K + ".fwf";
        tbl.AssetFolder = "FF-Assets-" + K + "\\";
        tbl.SymbolFolder = "FF-Symbole-" + K + "\\";
        tbl.GlobalShowPass = "FF-Passwort " + K;
        tbl.Creator = "FF-Christian " + K;
        tbl.CreateDate = "2026-12-02 " + K;
        tbl.Tags = Liste("FF-" + K + "-Tag1", "FF-" + K + "-Tag2", "FF-" + K + "-Tag3");
        tbl.TableAdmin = Liste("FF_" + K + "_Admin_A", "FF_" + K + "_Admin_B");
        tbl.CliRights = Liste(CliRights.DeleteRow, CliRights.EditScript);
        tbl.PermissionGroupsNewRow = Liste("FF_" + K + "_PgA", "FF_" + K + "_PgB");
        tbl.DictionaryWords = Liste("FFWort1" + K, "FFWort2" + K, "FFWort3" + K);
        tbl.EventScript.EventScriptVersion = new DateTime(2026, 12, 2, 15, 30, 45, DateTimeKind.Utc);
    }

    /// <summary>
    /// Legt zwei Tabellen-Skripte an; das erste mit allen beobachtbaren Kopf-Werten.
    /// </summary>
    private static void SkripteAnlegen(Table tbl, List<string> problems) {
        var e1 = TableFactory.AddScript(tbl, "ff_script1", "DebugPrint(\"FF-Roundtrip 1 " + K + "\");");

        if (e1 is { Length: > 0 }) {
            problems.Add("Skript 1 anlegen: " + e1);
            return;
        }

        if (tbl.EventScript.GetByKey("ff_script1") is not { IsDisposed: false } script1) {
            problems.Add("Skript 1 nach der Aufnahme nicht gefunden.");
            return;
        }

        script1.QuickInfo = "FF-Skript-QuickInfo " + K;
        script1.AdminInfo = "FF-Skript-AdminInfo " + K;
        script1.Image = "FF-Bild " + K;
        script1.UserGroups = Liste("UG_A-" + K, "UG_B-" + K);
        script1.NeedRow = true;
        script1.ValuesReadOnly = true;
        script1.EventTypes = ScriptEventTypes.Ohne_Auslöser;
        script1.StoppedTimeCount = 3;
        script1.AverageRunTime = 1500;
        script1.AverageInvalidatedRows = 12.34;
        script1.FailedReason = "FF-Grund " + K;

        // Skript-Variablen: der komplette Subbaum je Skript
        if (script1.SavedVariables.Add(new StringScriptVariable("ff_sv1")).IsFailed) { problems.Add("Skript-Variable ff_sv1 konnte nicht aufgenommen werden."); }

        if (script1.SavedVariables.GetByKey("ff_sv1") is not { IsDisposed: false } sv1) {
            problems.Add("Skript-Variable ff_sv1 nach der Aufnahme nicht gefunden.");
        } else {
            sv1.ValueForReplace = "\"FF-SV 1 ÄÖÜ " + K + "\"";
            sv1.ReadOnly = false;
            sv1.Comment = "FF-SV-Kommentar 1 " + K;
        }

        if (script1.SavedVariables.Add(new StringScriptVariable("ff_sv2")).IsFailed) { problems.Add("Skript-Variable ff_sv2 konnte nicht aufgenommen werden."); }

        if (script1.SavedVariables.GetByKey("ff_sv2") is not { IsDisposed: false } sv2) {
            problems.Add("Skript-Variable ff_sv2 nach der Aufnahme nicht gefunden.");
        } else {
            sv2.ValueForReplace = "\"FF-SV 2 " + K + "\"";
            sv2.ReadOnly = true;
            sv2.Comment = "FF-SV-Kommentar 2 " + K;
        }

        // Skript 2 mit GUI-Befehl: Der Text leitet UsesGuiCommands=true ab; das
        // Blatt muss den abgeleiteten Wert persistieren.
        var e2 = TableFactory.AddScript(tbl, "ff_script2", "Execute(\"FF-Shell " + K + "\", \"\");");

        if (e2 is { Length: > 0 }) { problems.Add("Skript 2 anlegen: " + e2); }
    }

    /// <summary>
    /// Legt zwei Kopf-Variablen mit unverkennbaren Werten an. Kanonisches Muster:
    /// erst leer aufnehmen, dann über die beobachtete Instanz setzen — nur so
    /// werden die Property-Blätter als Journal erfasst.
    /// </summary>
    private static void VariablenAnlegen(Table tbl, List<string> problems) {
        if (tbl.Variables.Add(new StringScriptVariable("ff_var1")).IsFailed) { problems.Add("Variable ff_var1 konnte nicht aufgenommen werden."); }

        if (tbl.Variables.GetByKey("ff_var1") is not { IsDisposed: false } v1) {
            problems.Add("Variable ff_var1 nach der Aufnahme nicht gefunden.");
        } else {
            v1.ValueForReplace = "\"FF-Wert 1 ÄÖÜ " + K + "\"";
            v1.ReadOnly = false;
            v1.Comment = "FF-Kommentar 1 " + K;
        }

        if (tbl.Variables.Add(new StringScriptVariable("ff_var2")).IsFailed) { problems.Add("Variable ff_var2 konnte nicht aufgenommen werden."); }

        if (tbl.Variables.GetByKey("ff_var2") is not { IsDisposed: false } v2) {
            problems.Add("Variable ff_var2 nach der Aufnahme nicht gefunden.");
        } else {
            v2.ValueForReplace = "\"FF-Wert 2 " + K + "\"";
            v2.ReadOnly = true;
            v2.Comment = "FF-Kommentar 2 " + K;
        }
    }

    /// <summary>
    /// Legt eine Unique-Definition über zwei Spalten an.
    /// </summary>
    private static void UniquesAnlegen(Table tbl) {
        if (tbl.Column["name"] is not { IsDisposed: false } name ||
            tbl.Column["menge"] is not { IsDisposed: false } menge) { return; }

        _ = tbl.UniqueValues.Add(new UniqueValueDefinition(tbl, [name, menge]));
    }

    /// <summary>
    /// Legt zwei Spaltenansichten mit unverkennbaren Werten an. Kanonisches Muster:
    /// die Ansicht erst leer aufnehmen, dann die Eigenschaften und Einträge setzen.
    /// </summary>
    private static void AnsichtenAnlegen(Table tbl, List<string> problems) {
        if (tbl.Column["name"] is not { IsDisposed: false } name ||
            tbl.Column["menge"] is not { IsDisposed: false } menge ||
            tbl.Column["notiz"] is not { IsDisposed: false } notiz ||
            tbl.Column["chunk"] is not { IsDisposed: false } chunk) {
            problems.Add("Ansichten anlegen: Basis-Spalten fehlen.");
            return;
        }

        var view1 = new ColumnViewCollection(tbl, "ff_ansicht1");

        if (tbl.ColumnArrangements.Add(view1).IsFailed) { problems.Add("Ansicht 1 konnte nicht aufgenommen werden."); }

        if (tbl.ColumnArrangements.GetByKey("ff_ansicht1") is not { IsDisposed: false } ansicht1) {
            problems.Add("Ansicht 1 nach der Aufnahme nicht gefunden.");
            return;
        }

        ansicht1.ShowHead = false;
        ansicht1.StartCollapsed = true;
        ansicht1.FilterRows = 7;
        ansicht1.ColumnHeaderMode = ColumnHeaderMode.Zahlen_AktuelleAnsicht;
        ansicht1.ScaleToFit = ScaleToFitMode.Aggressiv;
        ansicht1.QuickInfo = "FF-Ansicht-QuickInfo " + K;
        ansicht1.Pin_anzeigen = false;
        ansicht1.Ansicht_anzeigen = true;
        ansicht1.Ähnliche_anzeigen = false;
        ansicht1.CollapseButton_anzeigen = true;
        ansicht1.ChaptersUnique = true;
        ansicht1.ColumnForChapter = chunk;
        ansicht1.Kontextmenu_Skripte = Liste("KM1-" + K, "KM2-" + K);
        ansicht1.Ausführbare_Skripte = Liste("AS1-" + K);
        ansicht1.Filter_immer_Anzeigen = Liste("FA1-" + K);
        ansicht1.PermissionGroups_Show = Liste("PGS1-" + K);
        EintragAnlegen(ansicht1, name, problems);
        EintragAnlegen(ansicht1, menge, problems);

        var view2 = new ColumnViewCollection(tbl, "ff_ansicht2");

        if (tbl.ColumnArrangements.Add(view2).IsFailed) { problems.Add("Ansicht 2 konnte nicht aufgenommen werden."); }

        if (tbl.ColumnArrangements.GetByKey("ff_ansicht2") is not { IsDisposed: false } ansicht2) {
            problems.Add("Ansicht 2 nach der Aufnahme nicht gefunden.");
            return;
        }

        EintragAnlegen(ansicht2, notiz, problems);
        EintragAnlegen(ansicht2, chunk, problems);

        // Persistente Pin-Spalte: Kanonisches Muster — erst aufnehmen, dann die
        // Eigenschaften über die beobachtete Instanz setzen; Werte, die vor der
        // Aufnahme gesetzt werden, landen nicht im Journal.
        var pinNeu = new PinColumnItem();

        if (ansicht2.Add(pinNeu).IsFailed) { problems.Add("Ansicht 2: Pin-Eintrag konnte nicht aufgenommen werden."); }

        if (ansicht2.GetByKey(PinColumnItem.ClassId) is not { IsDisposed: false } pinOk) {
            problems.Add("Ansicht 2: Pin-Eintrag nach der Aufnahme nicht gefunden.");
        } else {
            pinOk.Permanent = true;
            pinOk.Horizontal = false;
        }

        // Persistente Ähnlichkeits-Spalte: gleicher Mechanismus wie der Pin-Eintrag.
        var simNeu = new SimilarityColumnItem();

        if (ansicht2.Add(simNeu).IsFailed) { problems.Add("Ansicht 2: Ähnlichkeits-Eintrag konnte nicht aufgenommen werden."); }

        if (ansicht2.GetByKey(SimilarityColumnItem.ClassId) is not { IsDisposed: false } simOk) {
            problems.Add("Ansicht 2: Ähnlichkeits-Eintrag nach der Aufnahme nicht gefunden.");
        } else {
            simOk.Permanent = true;
            simOk.Horizontal = true;
        }
    }

    /// <summary>
    /// Nimmt einen Ansicht-Eintrag auf und setzt die Eintrags-Eigenschaften über
    /// die beobachtete Instanz.
    /// </summary>
    private static void EintragAnlegen(ColumnViewCollection view, ColumnItem column, List<string> problems) {
        var neu = new ColumnViewItem(column);

        if (view.Add(neu).IsFailed) {
            problems.Add("Ansicht '" + view.KeyName + "': Eintrag '" + column.KeyName + "' konnte nicht aufgenommen werden.");
            return;
        }

        if (view.GetByKey(column.KeyName) is not { IsDisposed: false } eintrag) {
            problems.Add("Ansicht '" + view.KeyName + "': Eintrag '" + column.KeyName + "' nach der Aufnahme nicht gefunden.");
            return;
        }

        eintrag.Permanent = neu.Permanent;
        eintrag.Horizontal = !string.Equals(column.KeyName, "NOTIZ", StringComparison.Ordinal);
    }

    /// <summary>
    /// Setzt die Sortier-Definition auf zwei Spalten, absteigend.
    /// </summary>
    private static void SortierungSetzen(Table tbl) {
        if (tbl.Column["menge"] is not { IsDisposed: false } menge ||
            tbl.Column["name"] is not { IsDisposed: false } name) { return; }

        _ = tbl.SortDefinition.Update(new RowSortDefinition(tbl, [menge, name], true), "Sortierung für Testlauf gesetzt");
    }

    /// <summary>
    /// Legt acht Zeilen über drei Chunk-Werte an und befüllt alle Zellen mit unverkennbaren Werten.
    /// </summary>
    private static void ZeilenBefuellen(Table tbl, List<string> problems) {
        if (tbl.Column["name"] is not { IsDisposed: false } name ||
            tbl.Column["menge"] is not { IsDisposed: false } menge ||
            tbl.Column["notiz"] is not { IsDisposed: false } notiz ||
            tbl.Column["zahlen"] is not { IsDisposed: false } zahlen ||
            tbl.Column["anmerkung"] is not { IsDisposed: false } anmerkung ||
            tbl.Column["chunk"] is not { IsDisposed: false } chunk) {
            problems.Add("Zeilen befüllen: Basis-Spalten fehlen.");
            return;
        }

        for (var i = 1; i <= 8; i++) {
            List<FilterItem> filters =
            [
                new(name, FilterType.Istgleich, name.AutoCorrect("ff" + K + "_wert" + i.ToString1(), true)),
                new(menge, FilterType.Istgleich, menge.AutoCorrect((1000 + i).ToString1(), true)),
                new(chunk, FilterType.Istgleich, "cb" + (i % 3).ToString1())
            ];

            var opr = tbl.Row.Add([.. filters], "bluetable.tests Feld-Roundtrip " + K);

            if (opr.IsFailed || opr.Value is not RowItem row) {
                problems.Add("Zeile " + i.ToString1() + ": " + opr.FailedReason);
                continue;
            }

            ZelleSetzen(row, notiz, "FF-Zeile " + i.ToString1() + " ÄÖÜ ✓ " + K + "\r\nzweite Zeile \"Zitat\"", i, problems);
            ZelleSetzen(row, zahlen, "42" + i.ToString1() + K, i, problems);
            ZelleSetzen(row, anmerkung, "FF_" + K + i.ToString1(), i, problems);
        }
    }

    /// <summary>
    /// Setzt eine Zelle und trägt Fehlschläge ein.
    /// </summary>
    private static void ZelleSetzen(RowItem row, ColumnItem column, string value, int index, List<string> problems) {
        var error = row.CellSet(column, value, "bluetable.tests Feld-Roundtrip");

        if (error is { Length: > 0 }) { problems.Add("Zeile " + index.ToString1() + ", Spalte '" + column.KeyName + "': " + error); }
    }

    /// <summary>
    /// Nimmt die Kopf-Variablen mit Wert, Schreibschutz und Kommentar auf; Schlüssel sind die Variablen-Namen.
    /// </summary>
    private static Dictionary<string, (string Wert, bool ReadOnly, string Kommentar)> VariablenZustand(Table tbl) {
        Dictionary<string, (string, bool, string)> result = [];

        foreach (var variable in tbl.Variables) {
            if (variable is not { IsDisposed: false } v) { continue; }

            result[v.KeyName] = (v.ValueForReplace, v.ReadOnly, v.Comment);
        }

        return result;
    }

    /// <summary>
    /// Lädt die Tabelle und nimmt den Feld-Snapshot; trägt Lade- und Zustandsprobleme ein.
    /// </summary>
    private static bool LadenUndAufnehmen(string mainFile, string phase, out Dictionary<string, string> snapshot, List<string> problems) {
        snapshot = [];

        List<string> ladefehler = [];
        var tbl = TableAccess.LoadExisting(mainFile, ladefehler);
        problems.AddRange(ladefehler);

        if (tbl is null) { return false; }

        if (tbl.IsFreezed) { problems.Add(phase + ": Tabelle eingefroren: " + tbl.FreezedReason); }

        if (tbl.ReadOnly) { problems.Add(phase + ": Datei-Verwaltung schreibgeschützt"); }

        snapshot = Snapshot(tbl, problems);
        tbl.Dispose();
        return true;
    }

    /// <summary>
    /// Nimmt den kompletten Feldstand der Tabelle als Schlüssel-Wert-Paare auf.
    /// </summary>
    internal static Dictionary<string, string> Snapshot(Table tbl, List<string> problems) {
        Dictionary<string, string> result = [];

        KopfSnapshot(tbl, result);
        SpaltenSnapshot(tbl, result);
        SkripteSnapshot(tbl, result);
        VariablenSnapshot(tbl, result);
        UniquesSnapshot(tbl, result);
        AnsichtenSnapshot(tbl, result);
        SortierungSnapshot(tbl, result);
        ZeilenSnapshot(tbl, result);
        SystemSnapshot(tbl, result, problems);
        return result;
    }

    /// <summary>
    /// Nimmt die Kopf-Eigenschaften auf.
    /// </summary>
    private static void KopfSnapshot(Table tbl, Dictionary<string, string> result) {
        result["Kopf|Caption"] = tbl.Caption;
        result["Kopf|Creator"] = tbl.Creator;
        result["Kopf|CreateDate"] = tbl.CreateDate;
        result["Kopf|RowQuickInfo"] = tbl.RowQuickInfo;
        result["Kopf|StandardFormulaFile"] = tbl.StandardFormulaFile;
        result["Kopf|AssetFolder"] = tbl.AssetFolder;
        result["Kopf|SymbolFolder"] = tbl.SymbolFolder;
        result["Kopf|GlobalShowPass"] = tbl.GlobalShowPass;
        result["Kopf|Tags"] = Join(tbl.Tags);
        result["Kopf|TableAdmin"] = Join(tbl.TableAdmin);
        result["Kopf|CliRights"] = Join(tbl.CliRights);
        result["Kopf|PermissionGroupsNewRow"] = Join(tbl.PermissionGroupsNewRow);
        result["Kopf|DictionaryWords"] = Join(tbl.DictionaryWords);
        result["Kopf|EventScriptVersion"] = ZeitStempel(tbl.EventScript.EventScriptVersion);
    }

    /// <summary>
    /// Nimmt alle persistierbaren Spalten-Eigenschaften auf.
    /// </summary>
    private static void SpaltenSnapshot(Table tbl, Dictionary<string, string> result) {
        result["System|SpaltenReihenfolge"] = Join(tbl.Column.ViewZeroOrder.Select(c => c.KeyName));

        foreach (var column in tbl.Column) {
            if (column is not { IsDisposed: false } c) { continue; }

            var k = "Spalte|" + c.KeyName + "|";
            result[k + "Caption"] = c.Caption;
            result[k + "QuickInfo"] = c.QuickInfo;
            result[k + "AdminInfo"] = c.AdminInfo;
            result[k + "ColumnTags"] = c.ColumnTags;
            result[k + "DefaultRenderer"] = c.DefaultRenderer;
            result[k + "RendererSettings"] = c.RendererSettings;
            result[k + "ScriptType"] = c.ScriptType.ToString();
            result[k + "AdditionalFormatCheck"] = c.AdditionalFormatCheck.ToString();
            result[k + "DoOpticalTranslation"] = c.DoOpticalTranslation.ToString();
            result[k + "FilterOptions"] = c.FilterOptions.ToString();
            result[k + "SaveContent"] = c.SaveContent.ToString();
            result[k + "EditableWithTextInput"] = c.EditableWithTextInput.ToString();
            result[k + "EditAllowedDespiteLock"] = c.EditAllowedDespiteLock.ToString();
            result[k + "AfterEditAutoReplace"] = Join(c.AfterEditAutoReplace);
            result[k + "AllowedChars"] = c.AllowedChars;
            result[k + "ForbiddenChars"] = c.ForbiddenChars;
            result[k + "RegexCheck"] = c.RegexCheck;
            result[k + "AutoFilterJoker"] = c.AutoFilterJoker;
            result[k + "Value_for_Chunk"] = c.Value_for_Chunk.ToString();
            result[k + "DropDownItems"] = Join(c.DropDownItems);
            result[k + "LinkedCellFilter"] = Join(c.LinkedCellFilter);
            result[k + "PermissionGroupsChangeCell"] = Join(c.PermissionGroupsChangeCell);
            result[k + "MultiLine"] = c.MultiLine.ToString();
            result[k + "AfterEditQuickSortRemoveDouble"] = c.AfterEditQuickSortRemoveDouble.ToString();
            result[k + "AfterEditDoUCase"] = c.AfterEditDoUCase.ToString();
            result[k + "AfterEditAutoCorrect"] = c.AfterEditAutoCorrect.ToString();
            result[k + "AfterEditRound"] = c.AfterEditRound.ToString(CultureInfo.InvariantCulture);
            result[k + "MaxTextLength"] = c.MaxTextLength.ToString(CultureInfo.InvariantCulture);
            result[k + "MinTextLength"] = c.MinTextLength.ToString(CultureInfo.InvariantCulture);
            result[k + "MaxTextLineLength"] = c.MaxTextLineLength.ToString(CultureInfo.InvariantCulture);
            result[k + "FixedColumnWidth"] = c.FixedColumnWidth.ToString(CultureInfo.InvariantCulture);
            result[k + "ForeColor"] = c.ForeColor.ToHtmlCode();
            result[k + "BackColor"] = c.BackColor.ToHtmlCode();
            result[k + "LineStyleLeft"] = c.LineStyleLeft.ToString();
            result[k + "LineStyleRight"] = c.LineStyleRight.ToString();
            result[k + "BackgroundStyle"] = c.BackgroundStyle.ToString();
            result[k + "Align"] = c.Align.ToString();
            result[k + "SortType"] = c.SortType.ToString();
            result[k + "SimilarityWeight"] = c.SimilarityWeight.ToString("R", CultureInfo.InvariantCulture);
            result[k + "CaptionBitmapCode"] = c.CaptionBitmapCode;
            result[k + "CaptionGroup1"] = c.CaptionGroup1;
            result[k + "CaptionGroup2"] = c.CaptionGroup2;
            result[k + "CaptionGroup3"] = c.CaptionGroup3;
            result[k + "IsFirst"] = c.IsFirst.ToString();
            result[k + "IsKeyColumn"] = c.IsKeyColumn.ToString();
            result[k + "ControlStrategy"] = c.ControlStrategy;
            result[k + "ControlStrategyParameter"] = JsonCanon(c.ControlStrategyParameter);
            result[k + "IgnoreAtRowFilter"] = c.IgnoreAtRowFilter.ToString();
            result[k + "ShowValuesOfOtherCellsInDropdown"] = c.ShowValuesOfOtherCellsInDropdown.ToString();
            result[k + "Relationship_to_First"] = c.Relationship_to_First.ToString();
            result[k + "RelationType"] = c.RelationType.ToString();
            result[k + "ColumnKeyOfLinkedTable"] = c.ColumnKeyOfLinkedTable;
            result[k + "LinkedTableTableName"] = c.LinkedTableTableName;
            result[k + "SystemInfo"] = c.ColumnSystemInfo;
        }
    }

    /// <summary>
    /// Nimmt alle Skript-Eigenschaften auf.
    /// </summary>
    private static void SkripteSnapshot(Table tbl, Dictionary<string, string> result) {
        foreach (var script in tbl.EventScript) {
            if (script is not { IsDisposed: false } s) { continue; }

            var k = "Skript|" + s.KeyName + "|";
            result[k + "Script"] = s.Script;
            result[k + "QuickInfo"] = s.QuickInfo;
            result[k + "AdminInfo"] = s.AdminInfo;
            result[k + "Image"] = s.Image;
            result[k + "FailedReason"] = s.FailedReason;
            result[k + "UserGroups"] = Join(s.UserGroups);
            result[k + "NeedRow"] = s.NeedRow.ToString();
            result[k + "ValuesReadOnly"] = s.ValuesReadOnly.ToString();
            result[k + "EventTypes"] = s.EventTypes.ToString();
            result[k + "StoppedTimeCount"] = s.StoppedTimeCount.ToString(CultureInfo.InvariantCulture);
            result[k + "AverageRunTime"] = s.AverageRunTime.ToString(CultureInfo.InvariantCulture);
            result[k + "AverageInvalidatedRows"] = s.AverageInvalidatedRows.ToString("R", CultureInfo.InvariantCulture);
            result[k + "UsesGuiCommands"] = s.UsesGuiCommands.ToString();

            var vnr = 0;

            foreach (var variable in s.SavedVariables) {
                if (variable is not { IsDisposed: false } v) { continue; }

                result[k + "Var|" + vnr.ToString1() + "|KeyName"] = v.KeyName;
                result[k + "Var|" + vnr.ToString1() + "|Typ"] = v.MyClassId;
                result[k + "Var|" + vnr.ToString1() + "|Value"] = v.ValueForReplace;
                result[k + "Var|" + vnr.ToString1() + "|ReadOnly"] = v.ReadOnly.ToString();
                result[k + "Var|" + vnr.ToString1() + "|Comment"] = v.Comment;
                vnr++;
            }

            result[k + "VarAnzahl"] = vnr.ToString1();
        }
    }

    /// <summary>
    /// Nimmt die Kopf-Variablen auf.
    /// </summary>
    private static void VariablenSnapshot(Table tbl, Dictionary<string, string> result) {
        foreach (var variable in tbl.Variables) {
            if (variable is not { IsDisposed: false } v) { continue; }

            var k = "Variable|" + v.KeyName + "|";
            result[k + "Typ"] = v.MyClassId;
            result[k + "Value"] = v.ValueForReplace;
            result[k + "ReadOnly"] = v.ReadOnly.ToString();
            result[k + "Comment"] = v.Comment;
        }
    }

    /// <summary>
    /// Nimmt die Unique-Definitionen auf.
    /// </summary>
    private static void UniquesSnapshot(Table tbl, Dictionary<string, string> result) {
        var nr = 0;

        foreach (var definition in tbl.UniqueValues) {
            if (definition is not { IsDisposed: false } d) { continue; }

            result["Unique|" + nr.ToString1() + "|KeyName"] = d.KeyName;
            result["Unique|" + nr.ToString1() + "|Spalten"] = Join(d.KeyColumns.Select(c => c.KeyName));
            nr++;
        }

        result["Unique|Anzahl"] = nr.ToString1();
    }

    /// <summary>
    /// Nimmt alle Ansichten inkl. Spalteneinträge auf.
    /// </summary>
    private static void AnsichtenSnapshot(Table tbl, Dictionary<string, string> result) {
        foreach (var view in tbl.ColumnArrangements) {
            if (view is not { IsDisposed: false } v) { continue; }

            var k = "Ansicht|" + v.KeyName + "|";
            result[k + "ShowHead"] = v.ShowHead.ToString();
            result[k + "StartCollapsed"] = v.StartCollapsed.ToString();
            result[k + "FilterRows"] = v.FilterRows.ToString(CultureInfo.InvariantCulture);
            result[k + "ColumnHeaderMode"] = v.ColumnHeaderMode.ToString();
            result[k + "ScaleToFit"] = v.ScaleToFit.ToString();
            result[k + "QuickInfo"] = v.QuickInfo;
            result[k + "Pin_anzeigen"] = v.Pin_anzeigen.ToString();
            result[k + "Ansicht_anzeigen"] = v.Ansicht_anzeigen.ToString();
            result[k + "Ähnliche_anzeigen"] = v.Ähnliche_anzeigen.ToString();
            result[k + "CollapseButton_anzeigen"] = v.CollapseButton_anzeigen.ToString();
            result[k + "ChaptersUnique"] = v.ChaptersUnique.ToString();
            result[k + "ColumnForChapter"] = v.ColumnForChapter is { IsDisposed: false } cfc ? cfc.KeyName : string.Empty;
            result[k + "Kontextmenu_Skripte"] = Join(v.Kontextmenu_Skripte);
            result[k + "Ausführbare_Skripte"] = Join(v.Ausführbare_Skripte);
            result[k + "Filter_immer_Anzeigen"] = Join(v.Filter_immer_Anzeigen);
            result[k + "PermissionGroups_Show"] = Join(v.PermissionGroups_Show);

            var nr = 0;

            foreach (var item in v) {
                if (item is not { IsDisposed: false } itemOk) { continue; }

                var ik = k + "Eintrag|" + nr.ToString1() + "|";
                result[ik + "KeyName"] = itemOk.KeyName;
                result[ik + "Spalte"] = itemOk.Column is { IsDisposed: false } c ? c.KeyName : string.Empty;
                result[ik + "Permanent"] = itemOk.Permanent.ToString();
                result[ik + "Horizontal"] = itemOk.Horizontal.ToString();
                nr++;
            }

            result[k + "EintragAnzahl"] = nr.ToString1();
        }

        result["Ansicht|Reihenfolge"] = Join(tbl.ColumnArrangements.Select(v => v.KeyName));
    }

    /// <summary>
    /// Nimmt die Sortier-Definition auf.
    /// </summary>
    private static void SortierungSnapshot(Table tbl, Dictionary<string, string> result) {
        result["Sortierung|Reverse"] = tbl.SortDefinition.Reverse.ToString();
        result["Sortierung|Spalten"] = Join(tbl.SortDefinition.UsedColumns.Select(c => c.KeyName));
    }

    /// <summary>
    /// Nimmt alle Zeilen und Zellen inkl. Reihenfolge auf.
    /// </summary>
    private static void ZeilenSnapshot(Table tbl, Dictionary<string, string> result) {
        var zeilen = tbl.RowsInSaveOrder();
        result["System|ZeilenReihenfolge"] = Join(zeilen.Select(r => r.KeyName));

        foreach (var row in zeilen) {
            if (row is not { IsDisposed: false } r) { continue; }

            foreach (var column in tbl.Column) {
                if (column is not { IsDisposed: false } c) { continue; }

                result["Zeile|" + r.KeyName + "|Zelle|" + c.KeyName] = r.CellGetStringCore(c);
            }
        }
    }

    /// <summary>
    /// Nimmt die Systemdaten (Chunk-Verteilung) auf.
    /// </summary>
    private static void SystemSnapshot(Table tbl, Dictionary<string, string> result, List<string> problems) {
        var chunkIds = tbl.KnownChunkIds();
        result["System|ChunkIds"] = Join(chunkIds.OrderBy(x => x, StringComparer.Ordinal));

        foreach (var erwartet in new[] { "cb0", "cb1", "cb2" }) {
            if (!chunkIds.Contains(erwartet, StringComparer.Ordinal)) {
                problems.Add("Chunk-Wert '" + erwartet + "' fehlt in den bekannten Chunk-Bezeichnern: " + Join(chunkIds));
            }
        }
    }

    /// <summary>
    /// Vergleicht den Stand vor dem Speichern gegen den geladenen Stand. Differenzen
    /// auf dokumentierten Reparatur-Pfaden sind erlaubt — und nur in die dokumentierte
    /// Richtung; alle anderen gelten als Verlust.
    /// </summary>
    private static void VergleicheMitReparaturToleranz(Dictionary<string, string> expected, Dictionary<string, string> actual, List<string> problems) {
        foreach (var key in expected.Keys.Union(actual.Keys)) {
            var erwartet = expected.GetValueOrDefault(key, "<fehlt>");
            var geladen = actual.GetValueOrDefault(key, "<fehlt>");

            if (string.Equals(erwartet, geladen, StringComparison.Ordinal)) { continue; }

            if (IstDokumentierteReparatur(key, erwartet, geladen)) { continue; }

            problems.Add("Inhalt nach dem Laden abweichend: " + key + ": '" + geladen + "', vor dem Speichern '" + erwartet + "'");
        }
    }

    /// <summary>
    /// Dokumentierte Ladereparaturen: Die Spalten-Reparatur normalisiert Prüf-Regeln,
    /// die beiden Standard-Ansichten werden angelegt und befüllt, die Ansichten-Reihenfolge
    /// rückt die Standard-Ansichten nach vorne und Unique-Definitionen gechunkter Tabellen
    /// erhalten die Chunk-Spalte. Jede Regel prüft nur die dokumentierte Richtung.
    /// </summary>
    private static bool IstDokumentierteReparatur(string key, string erwartet, string geladen) {
        // Ansicht 0 ('Alle Spalten') wird beim Laden mit allen Spalten befüllt;
        // zusätzliche Einträge und deren Eigenschaften sind dokumentiert.
        if (key.StartsWith("Ansicht|Alle Spalten|Eintrag", StringComparison.Ordinal)) { return true; }

        // Die beiden Standard-Ansichten ("Alle Spalten", "Standard") legt die
        // Ladereparatur neu an — ihr vollständiger Stand ist dokumentiert.
        if (erwartet == "<fehlt>" && (key.StartsWith("Ansicht|Alle Spalten|", StringComparison.Ordinal) || key.StartsWith("Ansicht|Standard|", StringComparison.Ordinal))) { return true; }

        if (erwartet == "<fehlt>" || geladen == "<fehlt>") { return false; }

        if (key.StartsWith("Spalte|", StringComparison.Ordinal)) {
            // Chunk-Spalte: Die Reparatur erzwingt IgnoreAtRowFilter=true; Chunk-Spalten zählen nie zum Zeilen-Filter.
            if (key.EndsWith("|IgnoreAtRowFilter", StringComparison.Ordinal) && key.Contains("|CHUNK|", StringComparison.Ordinal)) {
                return string.Equals(erwartet, "False", StringComparison.Ordinal) && string.Equals(geladen, "True", StringComparison.Ordinal);
            }

            // Mindest-Länge: wird auf 0 zurückgesetzt (Bool/Numeral- und Schlüssel-Spalten auf 1).
            if (key.EndsWith("|MinTextLength", StringComparison.Ordinal)) {
                return geladen is "0" or "1";
            }

            // Maximal-Länge: wird nur angehoben (auf mindestens die Zeilen-Maximal-Länge).
            if (key.EndsWith("|MaxTextLength", StringComparison.Ordinal)) {
                return int.TryParse(geladen, CultureInfo.InvariantCulture, out var nGeladen)
                    && int.TryParse(erwartet, CultureInfo.InvariantCulture, out var nErwartet)
                    && nGeladen >= nErwartet;
            }

            // First-, Chunk- und Unique-Spalten zählen nie zur Ähnlichkeits-Suche: Gewicht 0.
            if (key.EndsWith("|SimilarityWeight", StringComparison.Ordinal)) {
                return float.TryParse(geladen, NumberStyles.Float, CultureInfo.InvariantCulture, out var fGeladen) && fGeladen == 0f;
            }

            // Skript-Typ: nur Readonly-Varianten sind ein dokumentierter Übergang.
            if (key.EndsWith("|ScriptType", StringComparison.Ordinal)) {
                return geladen.EndsWith("_Readonly", StringComparison.Ordinal);
            }

            // Filter-Optionen: nur Verengung (geladen ⊆ erwartet) ist dokumentiert.
            if (key.EndsWith("|FilterOptions", StringComparison.Ordinal)) {
                return IstFlagTeilmenge(geladen, erwartet);
            }

            // Einzeilige Spalten verbieten Zeilenumbrüche; die Reparatur ergänzt die Zeichen.
            if (key.EndsWith("|ForbiddenChars", StringComparison.Ordinal)) {
                return string.Equals(NurVergleichszeichen(erwartet), NurVergleichszeichen(geladen), StringComparison.Ordinal);
            }

            // System-Info: Die Ladereparatur setzt beim ersten Laden den 'Seit UTC:'-Stempel;
            // danach bleibt der Wert stabil in der Datei.
            if (key.EndsWith("|SystemInfo", StringComparison.Ordinal)) {
                return erwartet.Length == 0 && geladen.StartsWith("Seit UTC: ", StringComparison.Ordinal);
            }
        }

        // Unique-Definitionen: die Reparatur ergänzt die Chunk-Spalte; alle erwarteten
        // Spalten müssen weiterhin enthalten sein.
        if (key.StartsWith("Unique|", StringComparison.Ordinal) && key.EndsWith("|Spalten", StringComparison.Ordinal)) {
            var erwartetListe = erwartet.Split('|');
            var geladenListe = geladen.Split('|');
            return erwartetListe.All(e => geladenListe.Contains(e, StringComparer.Ordinal));
        }

        // Die Speicher-Reihenfolge rückt die Chunk-Spalte durch ihre Unique-Mitgliedschaft
        // nach vorne; die übrigen Spalten behalten ihre relative Reihenfolge.
        if (string.Equals(key, "System|SpaltenReihenfolge", StringComparison.Ordinal)) {
            var erwarteteSpalten = erwartet.Split('|').ToList();
            var geladeneSpalten = geladen.Split('|').ToList();

            if (!geladeneSpalten.Remove("CHUNK")) { return false; }

            _ = erwarteteSpalten.Remove("CHUNK");

            return erwarteteSpalten.SequenceEqual(geladeneSpalten, StringComparer.OrdinalIgnoreCase);
        }

        if (key.StartsWith("Unique|", StringComparison.Ordinal) && key.EndsWith("|KeyName", StringComparison.Ordinal)) {
            // Die Reparatur sortiert nach Speicher-Reihenfolge um und ergänzt CHUNK:
            // Alle erwarteten Spalten müssen weiterhin enthalten sein, zusätzlich
            // ist nur die Chunk-Spalte erlaubt.
            var erwartetSpalten = erwartet.Split(';');
            var geladenSpalten = geladen.Split(';');
            return erwartetSpalten.All(e => geladenSpalten.Contains(e, StringComparer.OrdinalIgnoreCase))
                && geladenSpalten.All(g => erwartetSpalten.Contains(g, StringComparer.OrdinalIgnoreCase) || string.Equals(g, "CHUNK", StringComparison.OrdinalIgnoreCase));
        }

        // Die Ansichten-Reihenfolge rückt die (neu angelegten) Standard-Ansichten
        // nach vorne; die übrigen Ansichten müssen ihre Reihenfolge behalten.
        if (string.Equals(key, "Ansicht|Reihenfolge", StringComparison.Ordinal)) {
            var erwarteteAnsichten = erwartet.Split('|').Where(v => !IstStandardAnsicht(v)).ToList();
            var geladeneAnsichten = geladen.Split('|').Where(v => !IstStandardAnsicht(v)).ToList();
            return erwarteteAnsichten.SequenceEqual(geladeneAnsichten, StringComparer.OrdinalIgnoreCase);
        }

        if (string.Equals(key, "Ansicht|Alle Spalten|EintragAnzahl", StringComparison.Ordinal)) {
            return int.TryParse(geladen, out var n) && int.TryParse(erwartet, out var e) && n >= e;
        }

        return false;
    }

    /// <summary>
    /// True, wenn jeder Flag-Anteil von kandidat auch in basis enthalten ist.
    /// </summary>
    private static bool IstFlagTeilmenge(string kandidat, string basis) {
        var basisListe = basis.Split(", ").Select(v => v.Trim()).ToList();

        foreach (var anteil in kandidat.Split(", ")) {
            var v = anteil.Trim();

            if (!basisListe.Contains(v, StringComparer.Ordinal)) { return false; }
        }

        return true;
    }

    /// <summary>
    /// True für die beiden von der Ladereparatur geführten Standard-Ansichten.
    /// </summary>
    private static bool IstStandardAnsicht(string keyName) => keyName is "Alle Spalten" or "Standard";

    /// <summary>
    /// Entfernt Zeilenumbrüche und Leerzeichen für den ForbiddenChars-Vergleich.
    /// </summary>
    private static string NurVergleichszeichen(string text) {
        StringBuilder result = new();

        foreach (var c in text) {
            if (c is '\r' or '\n' or ' ' or '\t') { continue; }

            _ = result.Append(c);
        }

        return result.ToString();
    }

    /// <summary>
    /// Vergleicht zwei Snapshots vollständig; fehlende, zusätzliche und abweichende Werte werden eingetragen.
    /// </summary>
    private static void Vergleiche(Dictionary<string, string> expected, Dictionary<string, string> actual, string phase, List<string> problems) {
        foreach (var pair in expected) {
            if (!actual.TryGetValue(pair.Key, out var wert)) {
                problems.Add(phase + ": Feld fehlt nach dem Laden: " + pair.Key + " (erwartet '" + pair.Value + "')");
                continue;
            }

            if (!string.Equals(wert, pair.Value, StringComparison.Ordinal)) {
                problems.Add(phase + ": Feld abweichend: " + pair.Key + ": '" + wert + "', erwartet '" + pair.Value + "'");
            }
        }

        foreach (var key in actual.Keys) {
            if (!expected.ContainsKey(key)) { problems.Add(phase + ": Feld unerwartet nach dem Laden: " + key + " = '" + actual[key] + "'"); }
        }
    }

    /// <summary>
    /// Sucht das Spalten-Format über den Instanzen-Cache.
    /// </summary>
    internal static ColumnFormat? FormatOfPublic(string keyName) => FormatOf(keyName);

    private static ColumnFormat? FormatOf(string keyName) {
        foreach (var format in ColumnFormat.AllFormats.Instances) {
            if (string.Equals(format.KeyName, keyName, StringComparison.OrdinalIgnoreCase)) { return format; }
        }

        return null;
    }

    /// <summary>
    /// Liefert die Texte als schreibgeschützte Liste.
    /// </summary>
    private static ReadOnlyCollection<string> Liste(params string[] werte) => new List<string>(werte).AsReadOnly();

    /// <summary>
    /// Verbindet Texte mit '|' als Trenner.
    /// </summary>
    private static string Join(IEnumerable<string?>? liste) => liste is null ? string.Empty : string.Join("|", liste);

    private static string Join(List<string> problems) => problems is { Count: > 0 } ? string.Join("; ", problems) : string.Empty;

    /// <summary>
    /// Sekundengenaue, kind-unabhängige Textform eines Zeitstempels für Snapshot-Vergleiche.
    /// </summary>
    private static string ZeitStempel(DateTime zeit) => zeit.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + " " + zeit.Kind;

    /// <summary>
    /// Schlüssel-sorteierte Kanonform eines JsonObject; damit ist der Vergleich unabhängig von der Schlüssel-Reihenfolge.
    /// </summary>
    private static string JsonCanon(JsonObject? objekt) {
        if (objekt is null) { return string.Empty; }

        List<string> teile = [];

        foreach (var pair in objekt) {
            teile.Add(pair.Key + "=" + (pair.Value?.ToJsonString() ?? string.Empty));
        }

        return string.Join(";", [.. teile.OrderBy(t => t, StringComparer.Ordinal)]);
    }

    /// <summary>
    /// Baut ein JsonObject aus Schlüsseln und vorbereiteten JsonNode-Werten.
    /// </summary>
    private static JsonObject JsonObjectBauen(string[] keys, JsonNode?[] werte) {
        JsonObject result = new();

        for (var i = 0; i < keys.Length; i++) { result.Add(keys[i], werte[i]?.DeepClone()); }

        return result;
    }

    #endregion
}
