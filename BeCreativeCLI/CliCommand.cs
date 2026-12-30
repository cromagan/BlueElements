// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using BlueTable.EventArgs;

namespace BeCreativeCLI;

/// <summary>
/// Basisklasse aller CLI-Befehle. Ein Befehl entspricht einer Datei im
/// Ordner CliCommands und wird über den Typ-Cache automatisch
/// gefunden. DoIt liefert den Exit-Code:
/// 0 = Erfolg, 1 = Fehler, 2 = Benutzungsfehler.
/// </summary>
public abstract class CliCommand : IHasKeyName {

    #region Fields

    private static readonly AssemblyAwareCache<CliCommand> Cache = new();

    /// <summary>
    /// Dateiendungen, die als Tabelle geladen werden dürfen — oder der Name ganz ohne Endung.
    /// </summary>
    private static readonly HashSet<string> LoadableTableSuffixes = new(StringComparer.OrdinalIgnoreCase) { "bdb", "nbdb", "mbdb", "tblh", "btb" };

    #endregion

    #region Properties

    public static List<CliCommand> All => [.. Cache.Instances.OrderBy(c => c.Command)];

    public abstract string Command { get; }

    /// <summary>
    /// Schalter (Optionen ohne Wert), die dieser Befehl kennt.
    /// Alle übrigen "--"-Optionen erwarten einen Wert.
    /// </summary>
    public virtual List<string> Flags => [];

    /// <summary>
    /// Ergänzender Hilfetext (Quoting, Beispiele), angezeigt von 'bcr help &lt;befehl&gt;'.
    /// </summary>
    public virtual string? HelpDetails => null;

    /// <summary>
    /// true = interner Befehl; wird in der Hilfe nicht gelistet und nur im besonderen Fall ausgeführt.
    /// </summary>
    public virtual bool Hidden => false;    string IHasKeyName.KeyName => Command.ToUpperInvariant();

    /// <summary>
    /// Optionen mit Wert, die dieser Befehl kennt. Alle übrigen "--"-Optionen
    /// gelten als unbekannt und erzeugen einen ParseError.
    /// </summary>
    public virtual List<string> Options => [];

    public abstract string Syntax { get; }

    /// <summary>
    /// Optionen der Zeilenadressierung, die alle zeilenadressierenden Befehle kennen.
    /// </summary>
    protected static List<string> AddressingOptions => ["rowkey", "filtercolumn", "filtervalue", "filtertype"];

    #endregion

    #region Methods

    public static CliCommand? ByName(string name) =>
                            All.Find(c => string.Equals(c.Command, name, StringComparison.OrdinalIgnoreCase));

    public abstract int DoIt(CliArgs args);

    /// <summary>Schützt reine Abfragen und Vorschauen auch vor Schreibzugriffen beim Laden und Freigeben.</summary>
    public virtual bool IsReadOnly(CliArgs args) => args.Flag("dry-run");

    /// <summary>
    /// Liefert den Zelltext für Tab-/CSV-Ausgaben: optional dekodiert. Ohne Escape
    /// werden Zeilentrenner zu CRLF normiert (RFC-4180-Quoting), mit Escape als
    /// Literal \n ersetzt, damit jede Ausgabezeile einem Datensatz entspricht.
    /// </summary>
    protected static string CellTextOf(RowItem row, ColumnItem column, bool decode, bool escape) {
        var value = row.CellGetString(column);

        if (decode) { value = DecodedCellText(column, value); }

        return escape ? EscapeLineBreaks(value) : value.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\n", "\r\n");
    }

    /// <summary>
    /// Dekodiert einen Zelltext lesbar: Entities aufgelöst; bei Spalten mit HTML-Inhalt
    /// gilt &lt;br&gt; als Zeilentrenner und wird zum echten Umbruch.
    /// </summary>
    protected static string DecodedCellText(ColumnItem column, string value) {
        value = System.Net.WebUtility.HtmlDecode(value);

        if (IsHtmlContent(column)) { value = value.Replace("<br>", "\r", RegexOptions.IgnoreCase); }

        return value;
    }

    /// <summary>
    /// Liefert die Kapitelspalte der Ansicht 1 oder null, wenn keine definiert ist.
    /// </summary>
    protected static ColumnItem? ChapterColumnOfView1(Table tbl) =>
                        tbl.ColumnArrangements.Count > 1 && tbl.ColumnArrangements[1] is { } view1 ? view1.ColumnForChapter : null;

    /// <summary>
    /// Löst eine Spalte über die Option --column auf.
    /// </summary>
    protected static ColumnItem? ColumnOfOption(Table tbl, CliArgs args) => tbl.Column[args.Option("column") ?? string.Empty];

    /// <summary>
    /// Liefert null, wenn die Spalte per CLI mit dem gewünschten Wert beschreibbar
    /// ist, ansonsten die Fehlermeldung. Systemspalten durchlaufen die separate
    /// SystemColumnWriteProblem-Prüfung. Verknüpfte Spalten (Werte aus anderer
    /// Tabelle) schreiben in die Fremdtabelle und nicht gespeicherte Spalten
    /// verlieren Änderungen beim Entladen — beides lehnt die CLI ab.
    /// </summary>
    protected static string? ColumnWriteProblem(Table tbl, ColumnItem column, string newValue) {
        if (column.IsSystemColumn()) {
            return SystemColumnWriteProblem(tbl, column, newValue);
        }

        if (column.RelationType == RelationType.CellValues) {
            return "Die Spalte '" + column.KeyName + "' zeigt auf Werte einer anderen Tabelle und kann nicht per CLI geändert werden. Bitte die Zeile in der Quell-Tabelle pflegen.";
        }

        if (!column.SaveContent) {
            return "Die Spalte '" + column.KeyName + "' wird nicht gespeichert (berechnete Spalte) — ein Schreiben per CLI würde nichts bewirken.";
        }

        return null;
    }

    /// <summary>
    /// Rechteprüfung für Zellwerte normaler Spalten: 'Change all cell values'
    /// erlaubt jede Spalte, 'Change permitted cell values' nur Spalten, deren
    /// Rechteprüfung wie für einen Benutzer besteht (#CLI bzw. #User: &lt;CLI-Name&gt;).
    /// Systemspalten prüft ausschließlich SystemColumnWriteProblem.
    /// </summary>
    protected static string? CellValueRightProblem(Table tbl, ColumnItem column) {
        if (column.IsSystemColumn()) { return null; }

        if (HasRight(tbl, CliRights.ChangeAllCellValues)) { return null; }

        if (HasRight(tbl, CliRights.ChangePermittedCellValues)) {
            return tbl.PermissionCheck(column.PermissionGroupsChangeCell, null, true)
                ? null
                : "Keine Rechte: Die Spalte '" + column.KeyName + "' ist für die Kommandozeile nicht freigegeben (Spalten-Recht '#CLI' bzw. '#User: <CLI-Name>' fehlt).";
        }

        return RightProblem(tbl, CliRights.ChangeAllCellValues);
    }

    /// <summary>
    /// Ersetzt Zeilenumbrüche durch Literal \n (Backslashes vorher verdoppelt),
    /// damit jede Ausgabezeile genau einem Datensatz entspricht.
    /// </summary>
    protected static string EscapeLineBreaks(string value) =>
        value.Replace("\\", "\\\\").Replace("\r\n", "\\n").Replace("\r", "\\n").Replace("\n", "\\n");

    /// <summary>
    /// Liefert null, wenn --filtertype einen bekannten Vergleichstyp enthält,
    /// ansonsten die Fehlerbeschreibung.
    /// </summary>
    protected static string? FilterTypeProblem(CliArgs args) {
        if (!args.HasOption("filtertype")) { return null; }

        switch ((args.Option("filtertype") ?? string.Empty).ToUpperInvariant()) {
            case "EQUALS":
            case "EXACT":
            case "CONTAINS":
            case "STARTSWITH":
                return null;

            default:
                return "Unbekannter --filtertype: '" + args.Option("filtertype") + "'. Gültig: equals, exact, contains, startswith.";
        }
    }

    /// <summary>
    /// Prüft, ob die Tabelle per Kommandozeile bearbeitet werden kann.
    /// Fragment-Tabellen führen automatisch die jüngste, sauber mit EOF
    /// abgeschlossene Fragment-Datei des eigenen Benutzers fort (jünger als
    /// 5 Minuten; neue Änderungen werden per Append angehängt): Dies
    /// übernimmt die SaveableFile.
    /// Gibt es keine, legt das System beim ersten Schreiben eine neue
    /// Fragment-Datei an. Das Öffnen hängt sofort einen ContinueEOF-Marker an,
    /// damit kein zweiter Prozess dieselbe Datei zum Schreiben öffnen kann.
    /// Ohne Datei-Verwaltung (Dummy-Tabelle) wird nicht geschrieben.
    /// Liefert null, wenn die Bearbeitung erlaubt ist, ansonsten die Fehlermeldung.
    /// </summary>
    protected static string? FragmentEditProblem(Table tbl) {
        if (AllReadOnly || tbl.ReadOnly) { return "Die Tabelle ist schreibgeschützt."; }
        if (tbl.IsGenericEditable(false) is { Length: > 0 } problem) { return problem; }

        // Geeignete Fragment-Datei automatisch erkennen (EOF am Ende, eigener Benutzer,
        // jünger als 5 Minuten); ohne Fund startet der Writer eine neue Datei.
        var fragmentFile = NewestFragmentOf(tbl);

        if (fragmentFile is null) { return null; }

        var f = tbl.ContinueFragment(fragmentFile);

        return f is { Length: > 0 } ? f : null;
    }

    /// <summary>
    /// Prüft, ob die Fragment-Datei sauber abgeschlossen ist: binäre Fragmente
    /// (SaveableFile-Journale) enden auf den Eof-Marker (255).
    /// </summary>
    protected static bool FragmentEndsAtEof(string filename) {
        try {
            using var stream = new FileStream(filename, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            return FragmentRecord.EndsOnEof(stream);
        } catch {
            // Unlesbare Datei (z. B. exklusiv gesperrt) überspringen.
            return false;
        }
    }

    /// <summary>
    /// Liest den Benutzer aus dem Kopf der Fragment-Datei: binäre Fragmente
    /// (SaveableFile-Journale) führen ihn im Satz 233 (FileSaveUser).
    /// </summary>
    protected static bool FragmentIsMine(string filename, string user) {
        try {
            using var stream = new FileStream(filename, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);

            while (FragmentRecord.TryReadNext(stream, null) is { } record) {
                if (record.IsFileTag && record.TagType == FragmentTagType.FileSaveUser) { return string.Equals(record.StringContent, user, StringComparison.OrdinalIgnoreCase); }

                // Kopf-Ende: Erster Daten-Satz
                if (!record.IsFileTag) { return false; }
            }

            return false;
        } catch {
            // Unlesbare Datei (z. B. exklusiv gesperrt) überspringen.
            return false;
        }
    }

    /// <summary>
    /// Liest den Vergleichstyp der Option --filtertype. Standard: equals (Groß-/Kleinschreibung egal).
    /// Greater und less vergleichen Zahl, Uhrzeit und Datum; der Typ wird automatisch erkannt.
    /// </summary>
    protected static FilterType GetFilterType(CliArgs args) {
        var type = args.Option("filtertype");

        if (string.IsNullOrEmpty(type)) { return FilterType.Istgleich_GroßKleinEgal; }

        switch (type.ToUpperInvariant()) {
            case "EQUALS":
                return FilterType.Istgleich_GroßKleinEgal;

            case "EXACT":
                return FilterType.Istgleich;

            case "CONTAINS":
                return FilterType.Instr_GroßKleinEgal;

            case "STARTSWITH":
                return FilterType.BeginntMit_GroßKleinEgal;

            case "GREATER":
                return FilterType.GrößerAls;

            case "LESS":
                return FilterType.KleinerAls;

            default:
                return FilterType.Istgleich_GroßKleinEgal;
        }
    }

    /// <summary>
    /// True, wenn die Tabelle das CLI-Recht gesetzt hat. Die CLI vergleicht
    /// ausschließlich diese Texte — die Benutzergruppen-Rechte der Tabelle
    /// werden ignoriert, ausgenommen die Spalten-Rechte bei 'Change permitted
    /// cell values' (siehe CellValueRightProblem).
    /// </summary>
    protected static bool HasRight(Table tbl, string right) => tbl.CliRights.Contains(right, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// True, wenn Zellinhalte der Spalte als HTML gelesen werden (RichText-Renderer
    /// oder erlaubte Textformatierung) und Sonderzeichen daher als HTML-Entities
    /// gespeichert werden — so legt die App die Werte selbst ab.
    /// </summary>
    protected static bool IsHtmlContent(ColumnItem column) =>
        column.TextFormatingAllowed || column.DefaultRenderer.Equals("RichText", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Liefert true, wenn die Zelle in einer abgeschlossenen Zeile liegt und nicht
    /// geschrieben werden darf. Ausgenommen sind die Sperrspalte selbst und Spalten
    /// mit 'Bearbeitbar trotz Zeilensperre'.
    /// </summary>
    protected static bool IsLocked(ColumnItem? column, RowItem row) {
        if (row.Table is not { IsDisposed: false } tb || tb.Column.SysLocked is not { IsDisposed: false } sl) { return false; }

        if (column is { IsDisposed: false } c && (c == sl || c.EditAllowedDespiteLock)) { return false; }

        return row.CellGetBoolean(sl);
    }

    /// <summary>
    /// Lädt die Tabelle aus dem ersten Positionsargument und entsperrt sie bei Bedarf
    /// mit --password. Ohne Pfadangabe wird das aktuelle Verzeichnis als Suchpfad ergänzt.
    /// Gibt bei Problemen (nicht gefunden, falsches Kennwort) eine
    /// Fehlermeldung aus und liefert null.
    /// </summary>
    protected static Table? LoadTable(CliArgs args) {
        if (args[0] is not { Length: > 0 } name) { return null; }

        // Bewusst ablehnen statt stillschweigend eine gleichnamige Tabelle zu öffnen.
        var suffix = name.FileSuffix();

        if (suffix is { Length: > 0 } && !LoadableTableSuffixes.Contains(suffix)) {
            Console.Error.WriteLine("Ungültige Dateiendung '." + suffix + "' — unterstützt werden .bdb, .nbdb, .mbdb, .tblh, .btb (oder ganz ohne Endung).");
            return null;
        }

        if (!name.IsValidFilepathAndName() && !name.Contains('|')) {
            try {
                name = Path.GetFullPath(name);
            } catch {
                Console.Error.WriteLine("Tabelle nicht gefunden: " + name);
                return null;
            }
        }

        var tbl = Table.Get(name);

        if (tbl is not { IsDisposed: false }) {
            Console.Error.WriteLine("Tabelle nicht gefunden: " + name);
            return null;
        }

        if (!tbl.Unlocked) {
            var pwd = args.Option("password") ?? string.Empty;

            if (pwd.Length == 0) {
                Console.Error.WriteLine("Tabelle '" + tbl.KeyName + "' ist passwortgeschützt — --password <kennwort> angeben.");
                tbl.Dispose();
                return null;
            }

            if (!string.Equals(pwd, tbl.GlobalShowPass, StringComparison.Ordinal)) {
                Console.Error.WriteLine("Falsches Passwort für Tabelle '" + tbl.KeyName + "'.");
                tbl.Dispose();
                return null;
            }

            tbl.Unlocked = true;
        }

        // Bei JEDEM Aufruf aktualisieren: lädt z. B. Fragmente nach, die andere
        // Prozesse seit dem letzten Laden geschrieben haben.
        if (!tbl.BeSureToBeUpToDate(false)) {
            Console.Error.WriteLine("Tabelle '" + tbl.KeyName + "' konnte nicht auf den aktuellen Stand gebracht werden (Fragmentspeicher nicht lesbar).");
            tbl.Dispose();
            return null;
        }

        // Zeilen sind bei allen Formaten lazy: Ohne Nachladen sehen alle Befehle
        // nur den Kopfstand (0 Zeilen).
        if (!tbl.LoadTableRows(false, -1)) {
            Console.Error.WriteLine("Tabelle '" + tbl.KeyName + ": Die Zeilen konnten nicht geladen werden.");
            tbl.Dispose();
            return null;
        }

        // Chunk-Tabellen erzwingen ohne PowerEdit einen Chunk-Filter
        // (CalculateFilteredRows und RowItem.MatchesTo). Die CLI lädt bewusst
        // alle Zeilen und adressiert sie als Batch — deshalb öffnet sie das
        // zeitlich begrenzte, rein instanzlokale PowerEdit-Fenster.
        tbl.PowerEdit = true;

        return tbl;
    }

    /// <summary>
    /// Liefert die jüngste, sauber mit EOF abgeschlossene Fragment-Datei der Tabelle,
    /// die dieser Benutzer zuletzt genutzt hat — oder null. Nur Dateien jünger als
    /// 5 Minuten gelten.
    /// </summary>
    protected static string? NewestFragmentOf(Table tbl) {
        string directory;
        string suffix;

        // Kopf-Journale liegen im _Head-Unterordner des Arbeitsverzeichnisses.
        if (string.IsNullOrEmpty(tbl.HeadFolder())) { return null; }

        directory = tbl.HeadFolder();
        suffix = SaveableFile.SuffixOfFragments;

        string? newest = null;
        var newestUtc = DateTime.MinValue;
        var limitUtc = DateTime.UtcNow.AddMinutes(-5);

        // Alle Journale des tabelleneigenen Arbeitsordners — auch Alt-Bestand
        // mit Tabellennamen im Dateinamen.
        foreach (var file in GetFiles(directory, "*." + suffix, SearchOption.TopDirectoryOnly)) {
            var info = GetFileInfo(file);

            if (info is null || info.LastWriteTimeUtc < limitUtc) { continue; }
            if (!FragmentEndsAtEof(file)) { continue; }
            if (!FragmentIsMine(file, UserName)) { continue; }
            if (info.LastWriteTimeUtc <= newestUtc) { continue; }

            newestUtc = info.LastWriteTimeUtc;
            newest = file;
        }

        return newest;
    }

    /// <summary>Liest UTF-8 aus einer Datei oder bei "-" aus der umgeleiteten Standardeingabe.</summary>
    protected static (string Text, string? Error) ReadInputText(string source) {
        try {
            var encoding = new UTF8Encoding(true, true);
            if (source == "-") {
                if (!Console.IsInputRedirected) { return (string.Empty, "Eingabe über eine Pipe oder Datei umleiten."); }
                using var input = new StreamReader(Console.OpenStandardInput(), encoding, false);
                return (input.ReadToEnd(), null);
            }

            var path = Path.GetFullPath(source);
            if (!FileExists(path)) { return (string.Empty, "Eingabedatei nicht gefunden: " + path); }
            return (ReadAllText(path, encoding), null);
        } catch (DecoderFallbackException) {
            return (string.Empty, "Die Eingabe enthält ungültiges UTF-8.");
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) {
            return (string.Empty, "Eingabe konnte nicht gelesen werden: " + ex.Message);
        }
    }

    /// <summary>
    /// Löst die Komma-getrennte Spaltenliste (z. B. Option --columns) auf.
    /// Reihenfolge und Mehrfachnennungen bleiben erhalten.
    /// </summary>
    protected static (List<ColumnItem> Columns, string? Error) ResolveColumns(Table tbl, string columnList) {
        List<ColumnItem> columns = [];

        foreach (var name in columnList.Split(',')) {
            var key = name.Trim();

            if (key.Length == 0) {
                return ([], "Die Spaltenliste enthält einen leeren Spaltennamen.");
            }

            var column = tbl.Column[key];

            if (column is not { IsDisposed: false }) {
                return ([], "Spalte nicht gefunden: " + key);
            }

            columns.Add(column);
        }

        return (columns, null);
    }

    /// <summary>
    /// Liest die Option --max (0 = unbegrenzt). Liefert null, wenn die Angabe gültig ist, ansonsten die Fehlerbeschreibung.
    /// </summary>
    protected static (int Max, string? Error) ResolveMax(CliArgs args) {
        if (!args.HasOption("max")) { return (0, null); }

        var max = IntParse(args.Option("max") ?? string.Empty);

        return max <= 0 ? (0, "--max erwartet eine positive Zahl.") : (max, null);
    }

    /// <summary>
    /// Ermittelt die adressierten Zeilen. --rowkey akzeptiert Komma-getrennte
    /// Key-Listen (auch mehrfach angegeben). Vorausgesetzt wird eine zuvor mit
    /// RowAddressingProblem geprüfte Zeilenadressierung. Eine leere Liste bedeutet:
    /// keine Zeile getroffen — ob das ein Fehler ist, entscheidet der Aufrufer.
    /// </summary>
    protected static (List<RowItem> Rows, string? Error) ResolveRows(Table tbl, CliArgs args) {
        if (args.HasOption("rowkey")) {
            List<RowItem> keyed = [];

            foreach (var name in args.AllOptions("rowkey").SelectMany(v => v.Split(','))) {
                var key = name.Trim();

                if (key.Length == 0) { return ([], "Die Zeilen-Keys enthalten einen leeren Eintrag."); }

                var row = tbl.Row.GetByKey(key);

                if (row is null) {
                    return ([], $"Zeile nicht gefunden: {key}");
                }

                keyed.AddIfNotExists(row);
            }

            return (keyed, null);
        }

        var columnName = args.Option("filtercolumn") ?? string.Empty;
        var column = tbl.Column[columnName];

        if (column is null) { return ([], $"Spalte nicht gefunden: {columnName}"); }

        var rows = FilterCollection.CalculateFilteredRows(tbl, false, new FilterItem(column, GetFilterType(args), args.Option("filtervalue") ?? string.Empty));
        return (rows, null);
    }

    /// <summary>
    /// Liefert null, wenn das CLI-Recht gesetzt ist, ansonsten die Fehlermeldung.
    /// </summary>
    protected static string? RightProblem(Table tbl, string right) =>
        HasRight(tbl, right)
            ? null
            : "Keine Rechte: Das CLI-Recht '" + right + "' ist in der Tabelle nicht gesetzt (Tabellen-Eigenschaften > CLI-Rechte).";

    /// <summary>
    /// Prüft die Zeilenadressierung (--rowkey oder --filtercolumn/--filtervalue)
    /// und den Vergleichstyp --filtertype. Liefert null, wenn alle Angaben gültig
    /// sind, ansonsten die Fehlerbeschreibung.
    /// </summary>
    protected static string? RowAddressingProblem(CliArgs args) {
        var hasRowKey = args.HasOption("rowkey");
        var hasFilter = args.HasOption("filtercolumn") || args.HasOption("filtervalue");

        if (hasRowKey && hasFilter) { return "--rowkey darf nicht mit --filtercolumn/--filtervalue kombiniert werden."; }

        if (!hasRowKey && !hasFilter) { return "Es muss --rowkey <key> oder --filtercolumn <spalte> mit --filtervalue <wert> angegeben werden."; }

        if (hasRowKey && args.HasOption("filtertype")) { return "--filtertype benötigt --filtercolumn/--filtervalue."; }

        if (hasFilter && !(args.HasOption("filtercolumn") && args.HasOption("filtervalue"))) { return "--filtercolumn und --filtervalue müssen zusammen angegeben werden."; }

        if (args.HasOption("filtertype")) {
            var ftProblem = FilterTypeProblem(args);

            if (ftProblem is not null) { return ftProblem; }
        }

        return null;
    }

    /// <summary>
    /// Speichert die Tabelle (sofern dateibasiert), nachdem alle in dieser Session
    /// invalidierten Zeilen vollständig abgearbeitet sind, und gibt die Tabelle frei:
    /// Beim Freigeben schreibt der Fragment-Writer den EOF-Marker, sodass der nächste
    /// Aufruf dieselbe Fragment-Datei fortsetzen kann, statt eine neue anzulegen.
    /// Liefert den Exit-Code: 0 = Erfolg, 1 = Fehler beim Speichern.
    /// </summary>
    protected static int SaveTable(Table tbl) {
        RowCollection.InvalidatedRowsManager.DoAllInvalidatedRows(null, true, null);

        OperationResult opr = tbl.Save();

        if (opr.IsFailed) {
            Console.Error.WriteLine("Speichern fehlgeschlagen: " + opr.FailedReason);
            return 1;
        }

        tbl.Dispose();
        return 0;
    }

    /// <summary>
    /// Liefert den Zelltext, in dem gesucht wird: Bei Spalten mit HTML-Inhalt
    /// dekodiert (Entities wie &#252; werden zu ü), sonst der Rohtext.
    /// </summary>
    protected static string SearchTextOf(ColumnItem column, string cellValue) =>
        IsHtmlContent(column) ? System.Net.WebUtility.HtmlDecode(cellValue) : cellValue;

    /// <summary>
    /// Überführt einen geänderten Zelltext in das Speicherformat: Bei Spalten mit
    /// HTML-Inhalt werden Sonderzeichen als HTML-Entities codiert (so speichert
    /// die App selbst), sonst bleibt es beim Rohtext.
    /// </summary>
    protected static string StorageTextOf(ColumnItem column, string text) =>
        IsHtmlContent(column) ? text.CreateHtmlCodes() : text;

    /// <summary>
    /// Separate Rechteprüfung der CLI ausschließlich für Systemspalten: Die
    /// Zeilen-Identität (SYS_ROWKEY) sowie Changer/ChangeDate und die
    /// Kommentar-Spalten (SYS_CREATECOMMENT/SYS_CHANGECOMMENT) pflegt das
    /// System selbst und ist nie beschreibbar, die Sperrspalte (SYS_LOCKED)
    /// beschreibbar je Zielwert nur mit 'Lock row' (gesperrt) bzw.
    /// 'Remove row lock' (ungesperrt), die Sortierindex-Spalte
    /// (SYS_ROWSORTINDEX) nur mit 'Move rows' — sie hält die Nummern
    /// lückenlos —, alle übrigen Systemspalten nur mit 'Change all cell values'.
    /// </summary>
    protected static string? SystemColumnWriteProblem(Table tbl, ColumnItem column, string newValue) {
        if (tbl.Column.SysRowKey == column) {
            return "Die Spalte '" + column.KeyName + "' hält die Zeilen-Identität und wird vom System verwaltet.";
        }

        if (tbl.Column.SysRowChanger == column || tbl.Column.SysRowChangeDate == column ||
            tbl.Column.SysRowCreateComment == column || tbl.Column.SysRowChangeComment == column) {
            return "Die Spalte '" + column.KeyName + "' pflegt das System bei jeder Änderung selbst (Benutzer/Zeitstempel/Kommentar) und ist nicht beschreibbar.";
        }

        string right;
        if (tbl.Column.SysLocked == column) {
            right = newValue.FromPlusMinus() ? CliRights.LockRow : CliRights.RemoveRowLock;
        } else if (tbl.Column.SysRowSortIndex == column) {
            right = CliRights.MoveRows;
        } else {
            right = CliRights.ChangeAllCellValues;
        }

        return HasRight(tbl, right)
            ? null
            : "Die Systemspalte '" + column.KeyName + "' ist nur mit dem CLI-Recht '" + right + "' änderbar.";
    }

    /// <summary>
    /// Prüft die Zeile per prepare_formula. Meldet die Prüfung einen Fehler,
    /// wird der Zeilenstatus invalidiert und die komplette Datenüberprüfung
    /// erneut ausgeführt — veraltete Fehlalarme werden so ausgeschlossen.
    /// </summary>
    protected static RowPrepareFormulaEventArgs VerifiedCheckRow(RowItem row) {
        var check = row.CheckRow();

        if (check.ColumnsWithErrors is { Count: 0 }) { return check; }

        row.InvalidateCheckData();
        return row.CheckRow();
    }

    /// <summary>
    /// Gibt eine Diff-Analyse zweier Byte-Folgen aus: Längendifferenz, erste
    /// Abweichung mit Kontext (Text und Hex) und Anzahl unterschiedlicher Bytes.
    /// </summary>
    protected static void GenerateDiffReport(byte[] original, byte[] roundtrip) {
        Out(string.Empty);
        Out("--- Diff-Analyse ---");
        Out("Längendifferenz (Roundtrip - Original): " + (roundtrip.Length - original.Length) + " Bytes");

        var minLen = Math.Min(original.Length, roundtrip.Length);
        var firstDiff = -1;

        for (var i = 0; i < minLen; i++) {
            if (original[i] != roundtrip[i]) {
                firstDiff = i;
                break;
            }
        }

        if (firstDiff < 0) {
            // Alle gemeinsamen Bytes sind identisch - der Unterschied liegt in der Länge
            if (original.Length < roundtrip.Length) {
                var extra = roundtrip[original.Length..];
                Out("Inhalt ist im gemeinsamen Bereich (0.." + (original.Length - 1) + ") identisch.");
                Out("Roundtrip hat zusätzlichen Inhalt ab Position " + original.Length + " (" + extra.Length + " Bytes):");
                Out(BytesToPrintable(extra));
            } else {
                var missing = original[roundtrip.Length..];
                Out("Inhalt ist im gemeinsamen Bereich (0.." + (roundtrip.Length - 1) + ") identisch.");
                Out("Roundtrip fehlt Inhalt ab Position " + roundtrip.Length + " (" + missing.Length + " Bytes):");
                Out(BytesToPrintable(missing));
            }
            return;
        }

        Out("Erste Abweichung an Byte-Position: " + firstDiff);

        // Kontext um die erste Abweichung: als Text (escaped) und als Hex-Dump
        var contextStart = Math.Max(0, firstDiff - 40);
        var contextEnd = Math.Min(minLen, firstDiff + 40);

        Out("Kontext Original (Bytes " + contextStart + ".." + (contextEnd - 1) + "):");
        Out("Text: " + BytesToPrintable(original[contextStart..contextEnd]));
        Out("Hex : " + BytesToHex(original[contextStart..contextEnd]));
        Out("Kontext Roundtrip:");
        Out("Text: " + BytesToPrintable(roundtrip[contextStart..contextEnd]));
        Out("Hex : " + BytesToHex(roundtrip[contextStart..contextEnd]));

        var diffCount = 0;

        for (var i = 0; i < minLen; i++) {
            if (original[i] != roundtrip[i]) { diffCount++; }
        }

        Out("Anzahl unterschiedlicher Bytes im gemeinsamen Bereich (0.." + (minLen - 1) + "): " + diffCount);
        Out("Größenunterschied: " + Math.Abs(original.Length - roundtrip.Length) + " Bytes");
    }

    private static string BytesToHex(byte[] bytes) {
        var sb = new StringBuilder(bytes.Length * 3);

        foreach (var b in bytes) {
            if (sb.Length > 0) { sb.Append(' '); }
            sb.Append(b.ToString("X2", CultureInfo.InvariantCulture));
        }

        return sb.ToString();
    }

    /// <summary>
    /// Wandelt Bytes in Win1252-Text um und escaped Steuerzeichen, damit die
    /// Ausgabe verlustfrei kopierbar ist.
    /// </summary>
    private static string BytesToPrintable(byte[] bytes) {
        try {
            return Win1252.GetString(bytes).EncodeControlChars();
        } catch {
            return "<binär nicht darstellbar>";
        }
    }

    /// <summary>
    /// Merkt einen Prüffehler und gibt ihn sofort aus.
    /// </summary>
    protected static void Fail(List<string> failures, string check, string? detail) {
        failures.Add(check + ": " + detail);
        Out("  [FAIL] " + check + " — " + detail);
    }

    /// <summary>
    /// Gibt eine konkrete Fehlerursache plus die Syntaxzeile aus. Exit-Code 2.
    /// </summary>
    protected int UsageError(string message) {
        Console.Error.WriteLine(message);
        Console.Error.WriteLine("Syntax: " + Syntax);
        return 2;
    }

    /// <summary>
    /// Schreibt eine Zeile auf die Standardausgabe.
    /// </summary>
    protected static void Out(string text) => Console.Out.WriteLine(text);




    #endregion
}