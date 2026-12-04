// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.Collections.ObjectModel;
using System.Drawing;
using System.Globalization;
using System.IO;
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

        if (tbl.Variables.GetByKey("ff_var1") is { IsDisposed: false } v1 && !v1.ValueForReplace.Contains("FF-Wert 1", StringComparison.Ordinal)) {
            problems.Add("Kernwert Variable ff_var1/Value abweichend: '" + v1.ValueForReplace + "'");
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

        tbl.Dispose();
    }

    #endregion

    #region private Methoden

    /// <summary>
    /// Befüllt alle Feldbereiche der Tabelle; liefert bei Fehlern die Meldung, sonst leer.
    /// </summary>
    private static string AllesBefuellen(Table tbl, List<string> problems) {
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

        // Spalte 'zahlen': Eingabe-Prüfung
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

        // Spalte 'anmerkung': Regeln und Rechte
        anmerkung.RegexCheck = "^FF_[0-9]+$";
        anmerkung.PermissionGroupsChangeCell = Liste("PG_A-" + K, "PG_B-" + K);
        anmerkung.LinkedCellFilter = Liste("LF1-" + K, "LF2-" + K);
        anmerkung.ColumnTags = "FF-CT1-" + K + " FF-CT2-" + K;
        anmerkung.AdminInfo = "FF-AdminInfo Spalte " + K;
        anmerkung.DefaultRenderer = "FF-Renderer " + K;
        anmerkung.RendererSettings = "FF-RenderSettings " + K;

        // Spalte 'farbe': Ansichts-Verhalten
        farbe.FilterOptions = FilterOptions.ExtendedFilterEnabled;
        farbe.ScriptType = ScriptType.String_Readonly;
        farbe.Align = AlignmentHorizontal.Rechts;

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
        tbl.TemporaryTableMasterUser = "FF-MasterUser " + K;
        tbl.TemporaryTableMasterTimeUtc = "2026-12-02 " + K;
        tbl.TemporaryTableMasterApp = "FF-App " + K;
        tbl.TemporaryTableMasterMachine = "FF-Machine " + K;
        tbl.TemporaryTableMasterId = "FF-MasterId " + K;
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

        var e2 = TableFactory.AddScript(tbl, "ff_script2", "DebugPrint(\"FF-Roundtrip 2 " + K + "\");");

        if (e2 is { Length: > 0 }) { problems.Add("Skript 2 anlegen: " + e2); }
    }

    /// <summary>
    /// Legt zwei Kopf-Variablen mit unverkennbaren Werten an. Kanonisches Muster:
    /// erst leer aufnehmen, dann über die beobachtete Instanz setzen — nur so
    /// werden die Property-Blätter als Journal erfasst.
    /// </summary>
    private static void VariablenAnlegen(Table tbl, List<string> problems) {
        if (!tbl.Variables.Add(new StringScriptVariable("ff_var1"))) { problems.Add("Variable ff_var1 konnte nicht aufgenommen werden."); }

        if (tbl.Variables.GetByKey("ff_var1") is not { IsDisposed: false } v1) {
            problems.Add("Variable ff_var1 nach der Aufnahme nicht gefunden.");
        } else {
            v1.ValueForReplace = "\"FF-Wert 1 ÄÖÜ " + K + "\"";
            v1.ReadOnly = false;
            v1.Comment = "FF-Kommentar 1 " + K;
        }

        if (!tbl.Variables.Add(new StringScriptVariable("ff_var2"))) { problems.Add("Variable ff_var2 konnte nicht aufgenommen werden."); }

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

        if (!tbl.ColumnArrangements.Add(view1)) { problems.Add("Ansicht 1 konnte nicht aufgenommen werden."); }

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

        if (!tbl.ColumnArrangements.Add(view2)) { problems.Add("Ansicht 2 konnte nicht aufgenommen werden."); }

        if (tbl.ColumnArrangements.GetByKey("ff_ansicht2") is not { IsDisposed: false } ansicht2) {
            problems.Add("Ansicht 2 nach der Aufnahme nicht gefunden.");
            return;
        }

        EintragAnlegen(ansicht2, notiz, problems);
        EintragAnlegen(ansicht2, chunk, problems);
    }

    /// <summary>
    /// Nimmt einen Ansicht-Eintrag auf und setzt die Eintrags-Eigenschaften über
    /// die beobachtete Instanz.
    /// </summary>
    private static void EintragAnlegen(ColumnViewCollection view, ColumnItem column, List<string> problems) {
        var neu = new ColumnViewItem(column);

        if (!view.Add(neu, null)) {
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

        _ = tbl.SortDefinition.Update(new RowSortDefinition(tbl, [menge, name], true));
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
    /// Lädt die Tabelle und nimmt den Feld-Snapshot; trägt Lade- und Zustandsprobleme ein.
    /// </summary>
    private static bool LadenUndAufnehmen(string mainFile, string phase, out Dictionary<string, string> snapshot, List<string> problems) {
        snapshot = [];

        List<string> ladefehler = [];
        var tbl = TableAccess.LoadExisting(mainFile, ladefehler);
        problems.AddRange(ladefehler);

        if (tbl is null) { return false; }

        if (tbl.IsFreezed) { problems.Add(phase + ": Tabelle eingefroren: " + tbl.FreezedReason); }

        if (tbl.SaveableFrozenReason is { Length: > 0 } frozen) { problems.Add(phase + ": Datei-Verwaltung eingefroren: " + frozen); }

        snapshot = Snapshot(tbl, problems);
        tbl.Dispose();
        return true;
    }

    /// <summary>
    /// Nimmt den kompletten Feldstand der Tabelle als Schlüssel-Wert-Paare auf.
    /// </summary>
    private static Dictionary<string, string> Snapshot(Table tbl, List<string> problems) {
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
        result["Kopf|TemporaryTableMasterUser"] = tbl.TemporaryTableMasterUser;
        result["Kopf|TemporaryTableMasterTimeUtc"] = tbl.TemporaryTableMasterTimeUtc;
        result["Kopf|TemporaryTableMasterApp"] = tbl.TemporaryTableMasterApp;
        result["Kopf|TemporaryTableMasterMachine"] = tbl.TemporaryTableMasterMachine;
        result["Kopf|TemporaryTableMasterId"] = tbl.TemporaryTableMasterId;
        result["Kopf|Tags"] = Join(tbl.Tags);
        result["Kopf|TableAdmin"] = Join(tbl.TableAdmin);
        result["Kopf|CliRights"] = Join(tbl.CliRights);
        result["Kopf|PermissionGroupsNewRow"] = Join(tbl.PermissionGroupsNewRow);
        result["Kopf|DictionaryWords"] = Join(tbl.DictionaryWords);
    }

    /// <summary>
    /// Nimmt alle persistierbaren Spalten-Eigenschaften auf.
    /// </summary>
    private static void SpaltenSnapshot(Table tbl, Dictionary<string, string> result) {
        result["System|SpaltenReihenfolge"] = Join(tbl.ColumnsInSaveOrder().Select(c => c.KeyName));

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
        }
    }

    /// <summary>
    /// Nimmt die Kopf-Variablen auf.
    /// </summary>
    private static void VariablenSnapshot(Table tbl, Dictionary<string, string> result) {
        foreach (var variable in tbl.Variables) {
            if (variable is not { IsDisposed: false } v) { continue; }

            var k = "Variable|" + v.KeyName + "|";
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
    /// die Ansicht 0 wird befüllt, Unique-Definitionen gechunkter Tabellen erhalten die
    /// Chunk-Spalte. Jede Regel prüft nur die dokumentierte Richtung.
    /// </summary>
    private static bool IstDokumentierteReparatur(string key, string erwartet, string geladen) {
        // Ansicht 0 ('Alle Spalten') wird beim Laden mit allen Spalten befüllt;
        // zusätzliche Einträge und deren Eigenschaften sind dokumentiert.
        if (key.StartsWith("Ansicht|Alle Spalten|Eintrag", StringComparison.Ordinal)) { return true; }

        if (erwartet == "<fehlt>" || geladen == "<fehlt>") { return false; }

        if (key.StartsWith("Spalte|", StringComparison.Ordinal)) {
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
        }

        // Unique-Definitionen: die Reparatur ergänzt die Chunk-Spalte; alle erwarteten
        // Spalten müssen weiterhin enthalten sein.
        if (key.StartsWith("Unique|", StringComparison.Ordinal) && key.EndsWith("|Spalten", StringComparison.Ordinal)) {
            var erwartetListe = erwartet.Split('|');
            var geladenListe = geladen.Split('|');
            return erwartetListe.All(e => geladenListe.Contains(e, StringComparer.Ordinal));
        }

        if (key.StartsWith("Unique|", StringComparison.Ordinal) && key.EndsWith("|KeyName", StringComparison.Ordinal)) {
            return geladen.Contains(erwartet, StringComparison.Ordinal);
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

    #endregion
}
