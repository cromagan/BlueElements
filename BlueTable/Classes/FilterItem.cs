// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.Collections.ObjectModel;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;

namespace BlueTable.Classes;

public sealed partial class FilterItem : IReadableText, IHasQuickInfo, ICanBeEmpty, IErrorCheckable, IHasTable, IHasKeyName, IFragmentStoreable, IEquatable<FilterItem>, IDisposableExtended {

    #region Fields

    /// <summary>
    /// 1 = Objekt verworfen; Interlocked-gesichert, damit Dispose nur einmal läuft.
    /// </summary>
    private int _isDisposedFlag;

    private string? _pendingColumnName;
    private string? _pendingTableName;

    /// <summary>
    /// Treffer der Datums-Variablen ~Heute-N~ (N Tage zurück).
    /// </summary>
    [GeneratedRegex("~Heute-(?<tage>\\d+)~", RegexOptions.IgnoreCase)]
    private static partial Regex HeuteRegex { get; }

    #endregion

    #region Constructors

    public FilterItem(Table? tb, FilterType filterType, string searchValue) : this(tb, filterType, [searchValue]) { }

    /// <summary>
    /// Ein AlwaysFalse Filter
    /// </summary>
    public FilterItem(Table? table, string origin) {
        KeyName = GetUniqueKey();
        Table = table;
        FilterType = FilterType.AlwaysFalse;
        Column = null;
        Origin = origin;
        SearchValue = new List<string>().AsReadOnly();
    }

    /// <summary>
    /// Erzeugt den Filter aus einem JSON-Satz gemäß ToJson(); Tabelle und Spalte werden
    /// beim ersten Zugriff über ihre Namen aufgelöst.
    /// </summary>
    public FilterItem(Table? table, JsonObject toParse) {
        KeyName = GetUniqueKey();
        Table = table;
        Origin = toParse.GetString("Origin");

        var values = toParse.GetStringList("Values");
        SearchValue = values is { Count: > 0 } ? values.AsReadOnly() : EmptyReadOnly;

        FilterType = toParse.GetEnum<FilterType>("Type");
        if (toParse.GetString("Table") is { Length: > 0 } tableName) { _pendingTableName = tableName; }
        _pendingColumnName = toParse.GetString("Column");
    }

    public FilterItem(ColumnItem column, double from, double to) : this(column, FilterType.Between | FilterType.UND, from.ToString1_5() + "|" + to.ToString1_5()) { }

    /// <summary>
    /// Bei diesem Construktor muss der Tag 'Table' vorkommen!
    /// </summary>
    public FilterItem(ColumnItem column, FilterType filterType, string searchValue) : this(column, filterType, [searchValue], string.Empty) { }

    public FilterItem(ColumnItem column, FilterType filterType, string searchValue, string origin) : this(column, filterType, [searchValue], origin) { }

    public FilterItem(ColumnItem column, FilterType filterType, IList<string> searchValue) : this(column, filterType, searchValue, string.Empty) { }

    public FilterItem(ColumnItem column, FilterType filterType, IList<string>? searchValue, string origin) {
        KeyName = GetUniqueKey();
        Table = column.Table;
        Column = column;
        FilterType = filterType;
        Origin = origin;

        SearchValue = searchValue is { Count: > 0 } ? new ReadOnlyCollection<string>(searchValue) : EmptyReadOnly;
    }

    public FilterItem(Table? table, ColumnItem? column, FilterType filterType, IList<string>? searchValue, string origin) {
        KeyName = GetUniqueKey();
        Table = table ?? column?.Table;

        Column = column;

        FilterType = filterType;

        Origin = origin;

        // Setze SearchValue
        SearchValue = searchValue is { Count: > 0 } ? new ReadOnlyCollection<string>(searchValue) : EmptyReadOnly;
    }

    /// <summary>
    /// Erzeugt den Filter unter dem mitgegebenen festen Schlüssel; das Einlesen
    /// adoptiert damit den Schlüssel des Namens-Satzes.
    /// </summary>
    internal FilterItem(string keyName, Table? table, string origin) {
        KeyName = keyName;
        Table = table;
        Origin = origin;

        SearchValue = new List<string>().AsReadOnly();
    }

    private FilterItem(Table? table, FilterType filterType, IList<string>? searchValue) {
        //Table?, weil AlwaysFalse keine Angaben braucht
        KeyName = GetUniqueKey();
        Table = table;

        FilterType = filterType;
        Origin = string.Empty;

        SearchValue = searchValue is { Count: > 0 } ? new ReadOnlyCollection<string>(searchValue) : new List<string>().AsReadOnly();
    }

    #endregion

    #region Properties

    public ColumnItem? Column {
        get {
            if (_pendingColumnName is not null) {
                var name = _pendingColumnName;
                _pendingColumnName = null;

                // Stumme Auflösung des hängenden Namens: Der geladene/geparste Stand ändert
                // sich nicht, daher direkt ins Feld — der Setter würde sonst ein
                // Journal-Echo für eine reine Materialisierung auslösen.
                field = Table?.Column[name];
            }
            return field;
        }

        private set {
            if (_pendingColumnName is not null) {
                var name = _pendingColumnName;
                _pendingColumnName = null;

                // Hängenden Namen stumm auflösen, damit der Vergleich und das Journal
                // den materialisierten Stand sehen statt des alten Feldinhalts.
                field = Table?.Column[name];
            }

            if (field == value) { return; }

            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, FilterFragmentType.ColumnKey, value?.KeyName ?? string.Empty, "Property intern geändert"));
        }
    }

    /// <summary>
    /// Wie die Werte beim Filtern verglichen werden.
    /// </summary>
    public FilterType FilterType {
        get;
        private set {
            if (field == value) { return; }

            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, FilterFragmentType.Type, (int)value, "Property intern geändert"));
        }
    }

    /// <summary>
    /// Fester Schlüssel des Filters; er wird nie abgeleitet und nie geändert.
    /// </summary>
    public string KeyName { get; }

    public string Origin {
        get;
        private set {
            if (field == value) { return; }

            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, FilterFragmentType.Origin, value, "Property intern geändert"));
        }
    }

    public string QuickInfo => ReadableText();

    public ReadOnlyCollection<string> SearchValue {
        get;
        private set {
            if (!field.IsDifferentTo(value)) { return; }

            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, FilterFragmentType.Values, [.. value], "Property intern geändert"));
        }
    } = EmptyReadOnly;

    /// <summary>
    /// Der Edit-Dialog braucht die Tabelle, um mit Texten die Spalte zu suchen.
    /// </summary>
    public Table? Table {
        get {
            if (_pendingTableName is not null) {
                var name = _pendingTableName;
                _pendingTableName = null;
                Table = Table.Get(name);
            }
            return field;
        }
        private set {
            if (value?.IsDisposed ?? true) { value = null; }
            if (value == field) { return; }

            field?.Disposed -= _table_Disposed;
            field = value;

            field?.Disposed += _table_Disposed;
        }
    }

    #endregion

    #region Methods

    /// <summary>
    /// Prüft, ob der Filter identisch ist. Die Herkunft wird dabei ignoriert.
    /// </summary>
    /// <param name="thisFilter"></param>
    /// <returns></returns>
    public bool Equals(FilterItem? thisFilter) => thisFilter?.FilterType == FilterType &&
                                                   thisFilter.Column == Column &&
                                                   thisFilter.Origin == Origin &&
                                                   string.Join('\r', thisFilter.SearchValue) == string.Join('\r', SearchValue);

    public override bool Equals(object? obj) => Equals(obj as FilterItem);

    public string ErrorReason() {
        if (FilterType == FilterType.AlwaysFalse) { return string.Empty; }

        if (Table is null) { return "Keine Tabelle angegeben"; }

        if (Table.IsDisposed) { return "Tabelle verworfen"; }

        if (FilterType is FilterType.GroßKleinEgal or FilterType.UND or FilterType.ODER or FilterType.MultiRowIgnorieren) { return "Fehlerhafter Filter"; }

        if (Column is not null && Column.Table != Table) { return "Tabellen inkonsistent"; }

        if (SearchValue.Count == 0) { return "Kein Suchtext vorhanden"; }

        if (FilterType == FilterType.RowKey) {
            if (Column is not null) { return "RowKey suche mit Spaltenangabe"; }
            if (SearchValue.Count != 1) { return "RowKey mit ungültiger Suche"; }
            return string.Empty;
        }

        if (Column is null && !FilterType.HasFlag(FilterType.Instr_GroßKleinEgal)) { return "Fehlerhafter Zeilenfilter"; }

        if (FilterType.HasFlag(FilterType.Instr) && SearchValue.Any(string.IsNullOrEmpty)) { return "Instr-Filter ohne Suchtext"; }

        if (Column?.Value_for_Chunk is not null && Column.Value_for_Chunk != ChunkType.None) {
            if (SearchValue.Count == 0) { return "Split-Spalte mit ungültiger Suche"; }
            if (FilterType is not FilterType.Istgleich
                and not FilterType.Istgleich_GroßKleinEgal
                and not FilterType.Istgleich_MultiRowIgnorieren
                and not FilterType.Istgleich_ODER_GroßKleinEgal
                and not FilterType.Istgleich_UND_GroßKleinEgal
                and not FilterType.Istgleich_GroßKleinEgal_MultiRowIgnorieren) { return "Falscher Typ"; }
        }

        if (FilterType.HasFlag(FilterType.GrößerAls) || FilterType.HasFlag(FilterType.KleinerAls)) {
            return SearchValue.Any(IstKeinVergleichswert) ? "Vergleichswert ist keine Zahl, Uhrzeit oder Datum" : string.Empty;
        }

        //foreach (var thisV in SearchValue) {
        //    if (thisV.Contains('~')) { return $"Unaufgelöste Variable {thisV}"; }
        //}
        return string.Empty;
    }

    /// <summary>
    /// True, wenn der Wert als Vergleichswert ungeeignet ist; Variablen (~) bleiben ungeprüft.
    /// </summary>
    private static bool IstKeinVergleichswert(string value) => !value.Contains('~') && !RowItem.IstVergleichbarerWert(value);

    /// <summary>
    /// Löst die Filter-Variablen (~USER~, ~USERGROUP~, ~Heute-N~) zum aktuellen Stand auf; ohne Variablen bleibt die Liste unverändert.
    /// </summary>
    internal static ReadOnlyCollection<string> ResolveVariables(ReadOnlyCollection<string> searchValue) {
        var geändert = false;
        var erg = new List<string>(searchValue.Count);

        foreach (var value in searchValue) {
            var neuwert = ResolveVariable(value);
            geändert |= neuwert != value;
            erg.Add(neuwert);
        }

        return geändert ? erg.AsReadOnly() : searchValue;
    }

    /// <summary>
    /// Löst im Suchwert die Variablen ~USER~, ~USERGROUP~ und ~Heute-N~ (N Tage zurück) auf.
    /// </summary>
    private static string ResolveVariable(string value) {
        if(!value.Contains('~')) { return value; }
        var w = value;

        if (w.Contains("~USER~", StringComparison.OrdinalIgnoreCase)) { w = w.Replace("~USER~", UserName, StringComparison.OrdinalIgnoreCase); }

        if (w.Contains("~USERGROUP~", StringComparison.OrdinalIgnoreCase)) { w = w.Replace("~USERGROUP~", UserGroup, StringComparison.OrdinalIgnoreCase); }

        if (w.Contains("~Heute-", StringComparison.OrdinalIgnoreCase)) { w = HeuteRegex.Replace(w, HeuteTagErsetzen); }

        return w;
    }

    /// <summary>
    /// Liefert das Datum von vor N Tagen; unplausible Angaben bleiben unverändert.
    /// </summary>
    private static string HeuteTagErsetzen(Match match) {
        if (!int.TryParse(match.Groups["tage"].Value, out var tage) || tage > 36500) { return match.Value; }

        return DateTime.Now.AddDays(-tage).ToString6();
    }

    public override int GetHashCode() => HashCode.Combine(FilterType, Column, Origin, string.Join('\r', SearchValue));

    public bool IsNullOrEmpty() => !this.IsOk();

    /// <summary>
    /// Schreibt den Filter als JSON-Objekt mit Type, Table, Column, Values und Origin.
    /// </summary>
    public JsonObject ToJson() {
        JsonObject result = new();
        result.Set("Type", (int)FilterType);
        result.Set("Table", Table?.KeyName ?? string.Empty);
        result.Set("Column", Column?.KeyName ?? string.Empty);
        result.Set("Values", SearchValue);
        result.Set("Origin", Origin);
        return result;
    }

    public string ReadableText() {
        // Bei Nich OK schön en Text zurück geben für FlexiControlForFilter
        if (!this.IsOk()) { return "Filter ohne Funktion"; }

        if (FilterType == FilterType.AlwaysFalse) {
            return "Kein Zeilen-Anzeige";
        }

        if (FilterType == FilterType.RowKey) {
            return SearchValue.Count == 0 ? "Row-Key: ?" : "Row-Key: " + SearchValue[0];
        }

        if (Column is null) {
            return SearchValue.Count == 0 ? "Zeilen-Filter" : "Zeilen-Filter: " + SearchValue[0];
        }
        var nam = Column.ReadableText();

        if (SearchValue.Count > 1) {
            switch (FilterType) {
                case FilterType.Istgleich or FilterType.IstGleich_ODER or FilterType.Istgleich_GroßKleinEgal
                    or FilterType.Istgleich_ODER_GroßKleinEgal:
                    return $"{nam} - eins davon: '{string.Join("', '", SearchValue)}'";

                case FilterType.IstGleich_UND or FilterType.Istgleich_UND_GroßKleinEgal:
                    return $"{nam} - alle: '{string.Join("', '", SearchValue)}'";

                case FilterType.GrößerAls or FilterType.GrößerAls | FilterType.ODER or FilterType.GrößerAls | FilterType.UND:
                    return $"{nam} größer als: '{string.Join("', '", SearchValue)}'";

                case FilterType.KleinerAls or FilterType.KleinerAls | FilterType.ODER or FilterType.KleinerAls | FilterType.UND:
                    return $"{nam} kleiner als: '{string.Join("', '", SearchValue)}'";

                default:
                    return $"{nam}: Spezial-Filter";
            }
        }

        if (Column == Table?.Column.SysCorrect && FilterType.HasFlag(FilterType.Istgleich)) {
            if (SearchValue[0].FromPlusMinus()) { return "Fehlerfreie Zeilen"; }
            if (!SearchValue[0].FromPlusMinus()) { return "Fehlerhafte Zeilen"; }
        }

        switch (FilterType) {
            case FilterType.Istgleich:

            case FilterType.Istgleich_GroßKleinEgal:

            case FilterType.Istgleich_ODER_GroßKleinEgal:

            case FilterType.Istgleich_UND_GroßKleinEgal:
                if (string.IsNullOrEmpty(SearchValue[0])) { return nam + " ist 'leer'"; }

                if (Column is null) { return "Unbekannter Filter"; }
                return nam + " = " + LanguageTool.PrepaireText(SearchValue[0], ShortenStyle.Replaced, string.Empty, string.Empty, Column.DoOpticalTranslation, null);

            case FilterType.Ungleich_MultiRowIgnorieren:

            case FilterType.Ungleich_MultiRowIgnorieren_UND_GroßKleinEgal:

            case FilterType.Ungleich_MultiRowIgnorieren_GroßKleinEgal:
                if (string.IsNullOrEmpty(SearchValue[0])) { return nam + " ist 'befüllt'"; }
                if (Column is null) { return "Unbekannter Filter"; }
                return nam + " ist nicht '" + LanguageTool.PrepaireText(SearchValue[0], ShortenStyle.Replaced, string.Empty, string.Empty, Column.DoOpticalTranslation, null) + "'";

            case FilterType.Istgleich_GroßKleinEgal_MultiRowIgnorieren:

            case FilterType.Istgleich_MultiRowIgnorieren:
                if (SearchValue.Count == 1 && string.IsNullOrEmpty(SearchValue[0])) { return nam + " muss leer sein"; }
                return "Der ganze Zelleninhalt von " + nam + " muss genau '" + SearchValue[0] + "' sein.";

            case FilterType.Instr:

            case FilterType.Instr_GroßKleinEgal:
                if (SearchValue.Count == 0 || string.IsNullOrEmpty(SearchValue[0])) { return "Filter aktuell ohne Funktion"; }
                return nam + " beinhaltet den Text '" + SearchValue[0] + "'";

            case FilterType.GrößerAls:

            case FilterType.GrößerAls | FilterType.ODER:

            case FilterType.GrößerAls | FilterType.UND:
                return nam + " > " + LanguageTool.PrepaireText(SearchValue[0], ShortenStyle.Replaced, string.Empty, string.Empty, Column.DoOpticalTranslation, null);

            case FilterType.KleinerAls:

            case FilterType.KleinerAls | FilterType.ODER:

            case FilterType.KleinerAls | FilterType.UND:
                return nam + " < " + LanguageTool.PrepaireText(SearchValue[0], ShortenStyle.Replaced, string.Empty, string.Empty, Column.DoOpticalTranslation, null);

            case FilterType.Between:

            case FilterType.Between | FilterType.UND:
                return nam + ": von " + SearchValue[0].Replace("|", " bis ");

            case FilterType.BeginntMit:
            case FilterType.BeginntMit_GroßKleinEgal:
                return nam + " beginnt mit '" + SearchValue[0] + "'";

            case FilterType.AlwaysFalse:
                return "Immer FALSCH";

            case FilterType.RowKey:
                return "Spezielle Zeile";

            default:
                return nam + ": Spezial-Filter";
        }
    }

    public QuickImage? SymbolForReadableText() => null;

    public override string ToString() => ToJson().ToJsonString();

    internal FilterItem Normalized() {
        var tb = Table ?? Column?.Table;

        var f = FilterType;

        if (SearchValue.Count < 2) {
            if (f.HasFlag(FilterType.ODER)) { f ^= FilterType.ODER; }
            if (f.HasFlag(FilterType.UND)) { f ^= FilterType.UND; }
        }

        return new FilterItem(tb, Column, f, SearchValue.SortedDistinctList().AsReadOnly(), "Normalize");
    }

    private void _table_Disposed(object? sender, System.EventArgs e) => Table = null;

    #endregion

    #region IFragmentStoreable

    /// <summary>
    /// Empfänger-Typen des Filters im binären Fragment-Format. Nur dem Filter selbst bekannt.
    /// </summary>
    private enum FilterFragmentType : byte {

        /// <summary>
        /// Die Filterart samt Modifikatoren; Content = Int.
        /// </summary>
        Type = 1,

        /// <summary>
        /// Die Tabelle als KeyName.
        /// </summary>
        Table = 2,

        /// <summary>
        /// Die Spalte als KeyName; entfällt bei zeilenweiten Filtern.
        /// </summary>
        ColumnKey = 3,

        /// <summary>
        /// Die Suchwerte als ListSet.
        /// </summary>
        Values = 4,

        /// <summary>
        /// Die Herkunft des Filters.
        /// </summary>
        Origin = 5
    }

    /// <summary>
    /// Bubbling-Event für Fragment-Änderungen (Pendant zu PropertyChanged).
    /// </summary>
    public event EventHandler<FragmentChangedEventArgs>? FragmentChanged;

    /// <summary>
    /// Zähler der aktiven Event-Unterdrückungen; die Register-Verdrahtung kaskadiert Suppress/Resume.
    /// </summary>
    public EventSuppressCounter EventSuppressor { get; } = new();

    /// <summary>
    /// Verständlicher Name eines Empfänger-Typs im eigenen Zahlraum; unbekannte Werte liefern die Zahl.
    /// </summary>
    public static string GetNameOf(ReadOnlySpan<FragmentRecord> path) => ((FilterFragmentType)path[^1].LeafType).ToString();

    /// <summary>
    /// Schreibt die Filter-Angaben als Blatt-Sätze; jede Angabe geht immer raus, auch wenn sie leer ist.
    /// </summary>
    public bool SerializeCore(Stream stream, int depth) {
        var allok = FragmentRecord.Append(stream, depth, FilterFragmentType.Type, (int)FilterType);

        allok &= FragmentRecord.Append(stream, depth, FilterFragmentType.Table, Table?.KeyName ?? string.Empty);
        allok &= FragmentRecord.Append(stream, depth, FilterFragmentType.ColumnKey, Column?.KeyName ?? string.Empty);
        allok &= FragmentRecord.Append(stream, depth, FilterFragmentType.Values, [.. SearchValue]);
        allok &= FragmentRecord.Append(stream, depth, FilterFragmentType.Origin, Origin);

        return allok;
    }

    /// <summary>
    /// Verarbeitet die Filter-Angaben; Spalten- und Tabellen-Namen bleiben hängen und
    /// werden beim ersten Zugriff gegen die Tabelle aufgelöst (wie beim Text-Parsen).
    /// </summary>
    public bool DeserializeThis(Stream stream, FragmentRecord record) {
        switch ((FilterFragmentType)record.LeafType) {
            case FilterFragmentType.Type:
                FilterType = (FilterType)record.IntContent;
                break;

            case FilterFragmentType.Table:
                _pendingTableName = record.StringContent;
                break;

            case FilterFragmentType.ColumnKey:
                _pendingColumnName = record.StringContent;
                break;

            case FilterFragmentType.Values:
                SearchValue = record.ListContent is { Length: > 0 } werte ? werte.ToList().AsReadOnly() : new List<string>().AsReadOnly();
                break;

            case FilterFragmentType.Origin:
                Origin = record.StringContent;
                break;

            default:
                // Unbekannter Blatt-Typ — Satz überspringen
                break;
        }

        return true;
    }

    /// <summary>
    /// Übernimmt die Filter-Angaben der Quelle; die Setter melden jede Änderung selbst.
    /// Die Tabelle bleibt unverändert — der Filter gehört weiter zur Sammlung seiner Tabelle.
    /// </summary>
    public string Update(IFragmentStoreable source, string comment) {
        if (source is not FilterItem sourceFilter) { return "Quelltyp ungültig"; }

        Column = sourceFilter.Column;
        FilterType = sourceFilter.FilterType;
        Origin = sourceFilter.Origin;
        SearchValue = sourceFilter.SearchValue;

        return string.Empty;
    }

    /// <summary>
    /// Löst das FragmentChanged-Event mit den fertigen Argumenten aus (Pendant zu PropertyChanged);
    /// während einer Unterdrückung ist die Methode eine No-Op.
    /// </summary>
    public void OnFragmentChanged(FragmentChangedEventArgs e) {
        if (IsDisposed || EventSuppressor.IsSuppressed) { return; }

        FragmentChanged?.Invoke(this, e);
    }

    #endregion

    #region IDisposableExtended

    /// <summary>
    /// Wird beim Verwerfen ausgelöst; IsDisposed ist zu diesem Zeitpunkt bereits true.
    /// </summary>
    public event EventHandler? Disposed;

    /// <summary>
    /// True, wenn das Objekt verworfen wurde.
    /// </summary>
    public bool IsDisposed => _isDisposedFlag == 1;

    public void Dispose() {
        if (Interlocked.CompareExchange(ref _isDisposedFlag, 1, 0) != 0) { return; }

        // Die Tabellen-Referenz lösen; der Setter meldet die Verdrahtung ab.
        Table = null;

        OnDisposed();
        Disposed = null;
        FragmentChanged = null;
    }

    private void OnDisposed() => Disposed?.Invoke(this, System.EventArgs.Empty);

    #endregion
}
