// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueTable.EventArgs;
using System.Collections.ObjectModel;

namespace BlueTable.Classes;

/// <summary>
/// Filter-Sammlung als Fragment-Kind: Die Filter liegen schlüsselbasiert in der
/// KeyedItemCollection, je Aufnahme/Entfernung geht ein granularer Journal-Satz
/// an das registrierte Fragment-Oberhaupt (z. B. Table.RowAutoDelete) raus.
/// </summary>
public sealed class FilterCollection : KeyedItemCollection<FilterItem>, IHasTable, IReadableText, IEditable, IErrorCheckable {

    #region Fields

    private List<RowItem>? _rows;
    private Table? _table;

    #endregion

    #region Constructors

    public FilterCollection(string coment) : this(null as Table, coment) { }

    public FilterCollection(Table? table, string coment) : base() {
        Table = table;
        Coment = coment;
    }

    /// <summary>
    /// Erstellt einen Filter, der den Zeilenschlüssel sucht. Mit der SplitColumn als zweiten Filter
    /// </summary>
    public FilterCollection(RowItem r, string coment) : base() {
        Coment = coment;
        if (r.Table is not { IsDisposed: false } tb) {
            Develop.DebugError("Fehler im Filter");
            return;
        }

        Table = tb;

        if (tb.Column.ChunkValueColumn is { IsDisposed: false } spc) {
            _ = Add(new FilterItem(spc, FilterType.Istgleich, r.CellGetString(spc)));
        }

        _ = Add(new FilterItem(tb, FilterType.RowKey, r.KeyName));
    }

    public FilterCollection(FilterItem? fi, string coment) : this(fi?.Table, coment) {
        if (fi is not null) { _ = Add(fi); }
    }

    #endregion

    #region Fragment-Pfad-Namen

    /// <summary>
    /// Verständlicher Name eines Empfänger-Typs im eigenen Zahlraum.
    /// </summary>
    public static string GetNameOf(ReadOnlySpan<FragmentRecord> path) => CollectionNameOf(path, FilterItem.GetNameOf);

    #endregion

    #region KeyedItemCollection

    /// <summary>
    /// Erzeugt den Filter zum Schlüssel des Namens-Satzes; die Filter-Angaben
    /// kommen aus dem nachfolgenden Block. Ohne Tabelle auch für AlwaysFalse-Filter.
    /// </summary>
    protected override FilterItem? Create(string keyName, string typeName) => new(keyName, Table, string.Empty);

    #endregion

    #region Events

    /// <summary>
    /// Wird bei jeder Filter-Änderung ausgelöst — auch bei der ereignisstummen
    /// Übernahme per Update; dient der Invalidierung abhängiger Ansichten.
    /// </summary>
    public event EventHandler? FilterChanged;

    public event EventHandler? RowsChanged;

    #endregion

    #region Properties

    public string CaptionForEditor => "Filter-Sammlung";

    public string ChunkVal {
        get {
            if (Table?.Column.ChunkValueColumn is not { IsDisposed: false } cvc) { return string.Empty; }
            return InitValue(cvc, true, false, [.. this]) ?? string.Empty;
        }
    }

    public string Coment { get; }

    public string RowFilterText {
        get {
            var f = this[null as ColumnItem];
            return f?.SearchValue[0] ?? string.Empty;
        }
        set {
            if (IsDisposed || Table is not { IsDisposed: false }) { return; }

            if (this[null as ColumnItem] is { } f) {
                if (f.SearchValue.Count == 1 && f.SearchValue[0] == value) { return; }
                Remove(f);
            }

            var fi = new FilterItem(Table, FilterType.Instr_UND_GroßKleinEgal, value);
            _ = Add(fi);
        }
    }

    public ReadOnlyCollection<RowItem> Rows {
        get {
            if (IsDisposed || Table is not { IsDisposed: false }) { return new List<RowItem>().AsReadOnly(); }
            _rows ??= CalculateFilteredRows(_table, false, [.. this]);
            return _rows.AsReadOnly();
        }
    }

    public RowItem? RowSingleOrNull {
        get {
            if (IsDisposed || Table is not { IsDisposed: false }) { return null; }
            _rows ??= CalculateFilteredRows(_table, false, [.. this]);
            return _rows.Count != 1 ? null : _rows[0];
        }
    }

    public Table? Table {
        get => _table; 
        set {
            if (IsDisposed || (value?.IsDisposed ?? true)) { value = null; }
            if (_table == value) { return; }

            UnRegisterTableEvents();

            _table = value;
            _ = Clear(ChangeFlags.None, "Tabelle gewechselt");

            RegisterTableEvents();
            Invalidate_FilteredRows();
        }
    }

    #endregion

    #region Indexers

    public FilterItem? this[ColumnItem? column] {
        get {
            // LINQ ist hübscher, aber foreach performanter
            foreach (var fi in this) {
                if (fi.Column == column && fi.IsOk()) { return fi; }
            }
            return null;
        }
    }

    #endregion

    #region Methods

    /// <summary>
    /// Berechnet die gefilterten Zeilen vor, falls noch nicht geschehen.
    /// </summary>
    /// <param name="trustProcessedFile">True: bereits verarbeitete Chunk-Dateien werden als aktuell vertraut.</param>
    public void EnsureRowsCalculated(bool trustProcessedFile) {
        if (IsDisposed || _table is not { IsDisposed: false }) { return; }
        _rows ??= CalculateFilteredRows(_table, trustProcessedFile, [.. this]);
    }

    public static List<RowItem> CalculateFilteredRows(Table? tb, bool trustProcessedFile, params FilterItem[] filter) {
        if (tb?.IsDisposed != false) { return []; }

        if (tb.Column.ChunkValueColumn is { IsDisposed: false } spc) {
            if (InitValue(spc, true, true, filter) is { } i) {
                // Chunk immer laden — auch im PowerEdit-Modus. Ohne Laden können
                // die Zeilen des neu ausgewählten Chunks nicht angezeigt werden.
                if (tb.BeSureRowIsLoaded(i, trustProcessedFile).IsFailed) { return []; }
            } else if (!tb.PowerEdit) {
                // Ohne PowerEdit ist ein Chunk-Filter zwingend erforderlich.
                return [];
            }
        } else {
            // Chunk-Tabelle ohne Chunk-Spalte: Alle Zeilen tragen den "leeren" Chunk-Wert.
            // Dieser wird immer geladen, damit die Zeilen stets angezeigt werden.
            if (tb.BeSureRowIsLoaded(string.Empty, trustProcessedFile).IsFailed) { return []; }
        }

        if (filter.Length == 0) { return [.. tb.Row]; }

        try {
            return tb.Row
                .AsParallel()
                .AsUnordered()
                // Sorgt dafür, dass die Threads in größeren Paketen arbeiten.
                // Bei komplexer Logik reduziert das den Synchronisationsaufwand enorm.
                .WithExecutionMode(ParallelExecutionMode.ForceParallelism)
                .Where(thisRowItem => thisRowItem is { IsDisposed: false } && thisRowItem.MatchesTo(filter))
                .ToList();
        } catch {
            Develop.AbortAppIfStackOverflow();
            return CalculateFilteredRows(tb, trustProcessedFile, filter);
        }
    }

    /// <summary>
    /// Ermittelt aus den aktiven Filtern den initialen Wert für eine neue Zeile in der angegebenen Spalte.
    /// Gibt den Suchwert des Filters zurück, der auf diese Spalte angewendet ist, sofern es sich um einen
    /// Gleichheits- oder Enthält-Filter handelt. Systemspalten und die erste Spalte (außer bei firstToo)
    /// werden ignoriert.
    /// </summary>
    /// <param name="column">Die Spalte, deren initialer Wert ermittelt werden soll.</param>
    /// <param name="firstToo">Wenn <c>false</c>, wird <c>null</c> zurückgegeben, wenn <paramref name="column"/> die erste Spalte der Tabelle ist.</param>
    /// <param name="isForSerach">Wenn <c>true</c>, werden alle Suchwerte zurückgegeben (durch Zeilenumbruch getrennt); sonst nur der erste bei Einzeiligkeit.</param>
    /// <param name="filter">Die aktiven Filter, aus denen der Wert ermittelt wird.</param>
    /// <returns>Der initialisierte Wert oder <c>null</c>, wenn kein passender Filter existiert oder die Spalte ignoriert wird.</returns>
    public static string? InitValue(ColumnItem column, bool firstToo, bool isForSerach, params FilterItem[] filter) {
        if (filter is not { Length: not 0 }) { return null; }
        if (column is not { IsDisposed: false }) { return null; }
        if (column.Table is not { IsDisposed: false } tb) { return null; }

        if (!firstToo && tb.Column.First == column) { return null; }

        if (column == tb.Column.SysCorrect ||
            column == tb.Column.SysRowChangeDate ||
            column == tb.Column.SysRowChanger ||
            column == tb.Column.SysRowCreator ||
            column == tb.Column.SysRowCreateDate ||
            column == tb.Column.SysRowCreateComment ||
            column == tb.Column.SysRowChangeComment ||
            column == tb.Column.SysLocked ||
            column == tb.Column.SysRowState) { return null; }

        var fi = filter.FirstOrDefault(thisFilterItem => thisFilterItem?.IsOk() == true && thisFilterItem.Column == column);

        if (fi is not {
            FilterType: not (not FilterType.Istgleich
                and not FilterType.Istgleich_GroßKleinEgal
                and not FilterType.Istgleich_ODER_GroßKleinEgal
                and not FilterType.Istgleich_UND_GroßKleinEgal
                and not FilterType.Instr
                and not FilterType.Instr_GroßKleinEgal
                and not FilterType.Instr_UND_GroßKleinEgal
                and not FilterType.Istgleich_MultiRowIgnorieren
                and not FilterType.Istgleich_GroßKleinEgal_MultiRowIgnorieren)
        }) { return null; }

        var value = string.Join('\r', fi.SearchValue.SortedDistinctList());

        if (isForSerach) { return value; }

        if (!column.MultiLine && fi.SearchValue.Count > 1) { return null; }

        value = column.AutoCorrect(value, false);

        if (string.IsNullOrEmpty(value)) {
            value = column.DefaultValueForColumn();
            value = column.AutoCorrect(value, false);
        }

        return value;
    }

    public override OperationResult Add(FilterItem? item, ChangeFlags reason, string comment) {
        if (item is null) { return base.Add(item, reason, comment); }

        var fi = FilterForCollection(item);

        // Immer-falsch-Filter nur einmal vorhalten; inhalts gleiche Filter verwerfen.
        if (fi.FilterType == FilterType.AlwaysFalse && HasAlwaysFalse()) { return OperationResult.SuccessFalse; }
        if (Exists(fi)) { return OperationResult.SuccessFalse; }

        var result = base.Add(fi, reason, comment);

        if (result.IsSuccessful) {
            Invalidate_FilteredRows();
        }

        return result;
    }

    public void AddIfNotExists(FilterItem fi) {
        if (Exists(fi)) { return; }
        _ = Add(fi);
    }

    public void AddIfNotExists(IEnumerable<FilterItem> filterItems) {
        if (IsDisposed || !filterItems.Any()) { return; }

        foreach (var item in filterItems.Where(item => !Exists(item))) {
            _ = Add(item);
        }
    }

    /// <summary>
    /// Gleicht die Sammlung ereignisstumm an die Quelle an: Eine Quell-Sammlung wird
    /// komplett übernommen (die Tabelle folgt der Quelle, vorberechnete Zeilen werden
    /// weitergegeben), ein einzelner Quell-Filter ersetzt den Bestand. Die Filter
    /// kommen jeweils als eigene Instanzen herein, nicht geteilt. Die Übernahme wird
    /// abschließend über FilterChanged gemeldet, nicht über FragmentChanged.
    /// </summary>
    public override string Update(IFragmentStoreable source, string comment) {
        if (IsDisposed) { return "Sammlung ist verworfen"; }

        // Einzelner Filter: der Bestand besteht danach nur noch aus ihm
        if (source is FilterItem fi) {
            if (fi.Table == _table && Count == 1 && Exists(fi)) { return string.Empty; }

            if (_table != fi.Table) {
                UnRegisterTableEvents();
                _table = fi.Table;
                RegisterTableEvents();
            }

            var singleFehler = Update([fi], ChangeFlags.None, comment is { Length: > 0 } ? comment : Coment);

            if (singleFehler is { Length: > 0 }) { return singleFehler; }

            Invalidate_FilteredRows();
            OnFilterChanged();
            return string.Empty;
        }

        if (source is not FilterCollection fc) { return "Quelltyp ungültig"; }
        if (fc.IsDisposed) { return "Quellsammlung ist verworfen"; }

        // Tabellewechsel nur bei Unterschieden durchführen
        if (_table != fc.Table) {
            UnRegisterTableEvents();
            _table = fc.Table;
            RegisterTableEvents();
        }

        var quellRows = fc._rows;

        // Die Filter kommen als eigene Instanzen herein, nicht geteilt: Typische
        // Quellen sind temporäre Sammlungen, die sich nach dem Update mitsamt
        // ihren Filtern verwerfen.
        var fehler = Update(fc.Where(f => f.IsOk()).Select(f => new FilterItem(fc.Table, f.ToJson())).ToList(), ChangeFlags.None, comment is { Length: > 0 } ? comment : Coment);

        if (fehler is { Length: > 0 }) {
            Invalidate_FilteredRows();
            return fehler;
        }

        // Vorberechnete Zeilen direkt übernehmen, statt neu zu rechnen
        if (quellRows is not null) {
            _rows = [.. quellRows];
            OnRowsChanged();
        } else {
            Invalidate_FilteredRows();
        }

        OnFilterChanged();

        return string.Empty;
    }

    /// <summary>
    /// Löst FilterChanged aus; nach dem Verwerfen oder während einer Event-Unterdrückung stumm.
    /// </summary>
    private void OnFilterChanged() {
        if (IsDisposed || EventSuppressor.IsSuppressed) { return; }

        FilterChanged?.Invoke(this, System.EventArgs.Empty);
    }

    /// <summary>
    /// Reicht Fragment-Änderungen an das Journal weiter und meldet sie zusätzlich als FilterChanged.
    /// </summary>
    public override void OnFragmentChanged(FragmentChangedEventArgs e) {
        if (IsDisposed || EventSuppressor.IsSuppressed) { return; }

        base.OnFragmentChanged(e);
        OnFilterChanged();
    }

    public void Clear() {
        if (IsDisposed) { return; }
        if (Count == 0) { return; }

        _ = Clear(ChangeFlags.UserCommand, "Filter gelöscht");
        Invalidate_FilteredRows();
    }

    /// <summary>
    /// Klont die Filter Collection. Vorberechnete Zeilen werden weitergegeben.
    /// </summary>
    /// <returns></returns>
    public object Clone(string c2) {
        var fc = new FilterCollection(Table, "Clone " + c2);

        _ = fc.Update(this, Coment);

        return fc;
    }

    public string ErrorReason() {
        if (Count == 0) { return string.Empty; }

        var cvc = _table?.Column.ChunkValueColumn;
        if (cvc is not { IsDisposed: false }) { cvc = null; }
        var hasChunkFilter = cvc is null;
        var hasAlwaysFalse = false;

        foreach (var thisf in this) {
            if (thisf.ErrorReason() is { Length: > 0 } f) { return f; }

            if (thisf.FilterType == FilterType.AlwaysFalse) {
                hasAlwaysFalse = true;
            } else {
                if (_table != thisf.Table) { return "Filter haben unterschiedliche Tabellen"; }
                if (!hasChunkFilter && thisf.Column == cvc) { hasChunkFilter = true; }
            }
        }

        // Mit PowerEdit ist ein fehlender Chunk-Wert Filter zulässig.
        if (!hasChunkFilter && !hasAlwaysFalse && _table is not { IsDisposed: false, PowerEdit: true }) { return "Chunk-Wert Filter fehlt."; }

        return string.Empty;
    }

    /// <summary>
    /// Prüft, ob der Filter sinngemäß vorhanden ist.
    /// </summary>
    /// <param name="filter"></param>
    /// <returns></returns>
    public bool Exists(FilterItem filter) {
        foreach (var thisFilter in this) {
            if (filter.Equals(thisFilter)) { return true; }
        }

        return false;
    }

    public bool HasAlwaysFalse() {
        foreach (var thisFi in this) {
            if (thisFi.FilterType == FilterType.AlwaysFalse) { return true; }
        }
        return false;
    }

    public bool HasFilterToLinkedCell() {
        foreach (var filter in this) {
            if (filter.Column is { IsDisposed: false } c && c.RelationType == RelationType.CellValues) { return true; }
        }
        return false;
    }

    public void Invalidate_FilteredRows() {
        if (_rows is null) { return; }
        _rows = null;
        OnRowsChanged();
    }

    public bool IsDifferentTo(FilterCollection? fc) {
        if (IsDisposed) { return false; }
        if (fc == this) { return false; }

        if (fc is not { IsDisposed: false }) { return true; }

        if (fc.Count != Count) { return true; }

        foreach (var thisf in this) {
            if (!fc.Exists(thisf)) { return true; }
        }

        // Zweite Schleife obosolet, wenn alle vorhanden sind und Count gleich.

        return false;
    }

    public override string IsNowEditable() => string.Empty;

    public bool IsRowFilterActiv() => this[null as ColumnItem]?.FilterType.HasFlag(FilterType.Instr) ?? false;

    public bool MayHaveRowFilter(ColumnItem? column) => column is { IsDisposed: false, IgnoreAtRowFilter: false } && IsRowFilterActiv();

    public FilterCollection Normalized() {
        var tmp = new List<FilterItem>();

        foreach (var thisf in this) {
            tmp.Add(thisf.Normalized());
        }

        var fcn = new FilterCollection(Table, "Normalize");
        foreach (var thisf in tmp.OrderBy(e => e.ReadableText())) {
            fcn.Add(thisf);
        }
        return fcn;
    }

    public void OnRowsChanged() {
        if (IsDisposed) { return; }
        //if(_rows is null) { return;}
        RowsChanged?.Invoke(this, System.EventArgs.Empty);
    }

    /// <summary>
    /// Schreibt alle gültigen Filter als JSON-Objekt mit dem Array 'Filter' —
    /// auch bei leerer Sammlung, damit ein vorhandener Satz beim Zurücklesen geleert wird.
    /// </summary>
    public JsonObject ToJson() {
        JsonObject result = new();
        JsonArray filter = [];

        if (!IsDisposed) {
            foreach (var thisFilterItem in this) {
                if (thisFilterItem.IsOk()) { filter.Add(thisFilterItem.ToJson()); }
            }
        }

        result.Set("Filter", filter);
        return result;
    }

    /// <summary>
    /// Liest einen JSON-Satz gemäß ToJson(); ein fehlender Satz ändert nichts.
    /// </summary>
    public void Parse(JsonNode? json) {
        if (json is not JsonObject jo || jo.GetJson("Filter") is not JsonArray filter) { return; }

        foreach (var thisNode in filter) {
            if (thisNode is JsonObject thisFilter) { _ = Add(new FilterItem(Table, thisFilter), ChangeFlags.None, Coment); }
        }
    }

    public string ReadableText() {
        if (Count <= 0) { return "Kein Filter"; }

        var sb = new System.Text.StringBuilder();
        foreach (var thisf in this) {
            sb.AppendLine(thisf.ReadableText());
        }

        return sb.ToString().TrimEnd('\r', '\n');
    }

    public void Remove(ColumnItem? column) => RemoveRange(this.Where(thisFilter => thisFilter.Column == column));

    public void Remove(FilterType filterType) => RemoveRange(this.Where(thisFilter => thisFilter.FilterType.HasFlag(filterType)));

    /// <summary>
    /// Entfernt alle inhalts gleichen Filter; die Entfernung läuft über den
    /// Schlüssel der gefundenen Instanzen und journalt je Satz.
    /// </summary>
    public override OperationResult Remove(FilterItem? filter) {
        if (IsDisposed) { return OperationResult.Failed("Sammlung ist verworfen"); }

        var did = false;
        OperationResult? lastResult = null;

        foreach (var thisItem in this.Where(thisFilter => thisFilter.Equals(filter)).ToList()) {
            var result = base.Remove(thisItem.KeyName);
            lastResult = result;
            did |= result.ValueTrue;
        }

        if (did) {
            Invalidate_FilteredRows();
        }

        return lastResult ?? OperationResult.SuccessFalse;
    }

    public void Remove_RowFilter() => Remove(null as ColumnItem);

    public void RemoveOtherAndAdd(FilterItem fi, string? newOrigin) {
        RemoveOtherAndAdd(new FilterItem(fi.Table, fi.Column, fi.FilterType, fi.SearchValue, newOrigin ?? fi.Origin));
    }

    /// <summary>
    /// Ändert einen Filter mit der gleichen Spalte auf diesen Filter ab. Perfekt um so wenig Events wie möglich auszulösen
    /// </summary>
    public void RemoveOtherAndAdd(FilterItem? fi) {
        if (fi is null) { return; }
        if (IsDisposed) { return; }
        if (!fi.IsOk()) {
            Develop.DebugError("Filter Fehler: " + fi.ErrorReason());
            return;
        }

        var existingColumnFilter = this.Where(thisFilter => IsSameFilterGroup(thisFilter, fi)).ToList();

        if (existingColumnFilter.Count == 1) {
            if (Exists(fi)) { return; }
        }

        foreach (var thisItem in existingColumnFilter) {
            _ = Remove(thisItem);
        }

        // Eigene Instanz statt geteilter Referenz: Das Verwerfen der Quelle darf den Bestand nicht treffen
        _ = Add(new FilterItem(fi.Table, fi.Column, fi.FilterType, fi.SearchValue, fi.Origin));
        Invalidate_FilteredRows();
    }

    public void RemoveOtherAndAdd(FilterCollection? fc, string? newOrigin) {
        if (fc is null || IsDisposed || fc.Count == 0) { return; }

        // Sammle alle Filter, die hinzugefügt werden sollen
        List<FilterItem> filtersToAdd = [];

        foreach (var thisFi in fc) {
            if (!thisFi.IsOk()) { continue; }

            // Eigene Instanz statt geteilter Referenz: Das Verwerfen der Quelle darf den Bestand nicht treffen
            filtersToAdd.Add(new FilterItem(thisFi.Table, thisFi.Column, thisFi.FilterType, thisFi.SearchValue, newOrigin ?? thisFi.Origin));
        }

        if (filtersToAdd.Count == 0) { return; }

        // Prüfe, ob tatsächlich Änderungen erforderlich sind und entferne bestehende Filter
        var needChanges = false;
        var toRemove = new List<FilterItem>();

        foreach (var filterToAdd in filtersToAdd) {
            var existingFilters = this.Where(f => IsSameFilterGroup(f, filterToAdd)).ToList();

            if (existingFilters.Count != 1 || !Exists(filterToAdd)) {
                needChanges = true;
                toRemove.AddRange(existingFilters);
            }
        }

        if (!needChanges) { return; }

        // Entferne die identifizierten Filter
        foreach (var filter in toRemove) {
            _ = Remove(filter);
        }

        // Füge neue Filter hinzu
        foreach (var filter in filtersToAdd) {
            _ = Add(filter);
        }

        Invalidate_FilteredRows();
    }

    public void RemoveRange(IEnumerable<FilterItem> fi) {
        if (IsDisposed) { return; }

        var did = false;

        foreach (var thisItem in fi.ToList()) {
            if (Exists(thisItem)) {
                _ = Remove(thisItem);
                did = true;
            }
        }

        if (did) {
            Invalidate_FilteredRows();
        }
    }

    //    foreach (var thisItem in _internal) {
    //        if (thisItem.Origin.Equals(origin, StringComparison.OrdinalIgnoreCase)) {
    //            l.Add(thisItem);
    //        }
    //    }
    //    RemoveRange(l);
    //}
    public QuickImage SymbolForReadableText() {
        switch (Count) {
            case 0:
                return QuickImage.Get(ImageCode.Kreuz, 16);

            case 1:
                return QuickImage.Get(ImageCode.Trichter, 16);

            default:
                return QuickImage.Get(ImageCode.Trichter, 16, System.Drawing.Color.Red, System.Drawing.Color.Transparent);
        }
    }


    /// <summary>
    /// Bestimmt, ob zwei Filter zur gleichen Gruppe gehören und sich gegenseitig
    /// ersetzen dürfen. Spaltenspezifische Filter werden nach ihrer Spalte gruppiert.
    /// Filter ohne Spalte (RowKey, Zeilenfilter, AlwaysFalse) werden nach ihrer
    /// Basis-Filterart gruppiert. Modifikatoren (GroßKleinEgal, UND, ODER,
    /// MultiRowIgnorieren) bleiben unberücksichtigt.
    /// </summary>
    private static bool IsSameFilterGroup(FilterItem existing, FilterItem toAdd) {
        if (existing.Column != toAdd.Column) { return false; }
        if (toAdd.Column is not null) { return true; }
        const FilterType modifiers = FilterType.GroßKleinEgal | FilterType.ODER | FilterType.UND | FilterType.MultiRowIgnorieren;
        return (existing.FilterType & ~modifiers) == (toAdd.FilterType & ~modifiers);
    }
    private void _Table_CellValueChanged(object? sender, CellEventArgs e) {
        if (_rows is null) { return; }
        if (e.Row.IsDisposed || e.Column.IsDisposed) { return; }

        if (this[e.Column] is null && !MayHaveRowFilter(e.Column)) { return; }

        if (e.Row.MatchesTo([.. this]) != _rows.Contains(e.Row)) {
            Invalidate_FilteredRows();
        }
    }

    private void _table_Disposed(object? sender, System.EventArgs e) => Dispose();

    private void _table_Loaded(object? sender, System.EventArgs e) => Invalidate_FilteredRows();

    /// <summary>
    /// Prüft die Tabellen-Konsistenz eines Filters gegen den Bestand; Filter einer
    /// anderen Tabelle werden in einen AlwaysFalse-Filter ohne Tabelle umgewandelt.
    /// </summary>
    private FilterItem FilterForCollection(FilterItem fi) {
        if (fi.FilterType == FilterType.AlwaysFalse) { return fi; }

        foreach (var internalFilter in this) {
            if (internalFilter.FilterType != FilterType.AlwaysFalse && internalFilter.Table != fi.Table) {
                return new FilterItem(null, "AddInternal");
            }
        }

        if (fi.Table != Table) {
            return new FilterItem(null, "AddInternal");
        }

        return fi;
    }
    /// <summary>
    /// Vor dem Räumen: die Tabellen-Verdrahtung lösen und die vorkalkulierten Zeilen freigeben.
    /// </summary>
    protected override void OnDisposing(bool disposing) {
        if (!disposing) { return; }

        UnRegisterTableEvents();
        _table = null;
        Invalidate_FilteredRows();
    }

    private void RegisterTableEvents() {
        if (_table is not null) {
            _table.Loaded += _table_Loaded;
            _table.Disposed += _table_Disposed;
            _table.Row.ItemRemoved += Row_RowRemoved;
            _table.Row.ItemAdded += Row_Added;
            _table.CellValueChanged += _Table_CellValueChanged;
        }
    }

    private void Row_Added(object? sender, RowItem e) {
        if (IsDisposed || Table is not { IsDisposed: false }) { return; }
        if (_rows is null) { return; }
        if (e.MatchesTo([.. this])) { Invalidate_FilteredRows(); }
    }

    private void Row_RowRemoved(object? sender, RowItem e) {
        if (IsDisposed || Table is not { IsDisposed: false }) { return; }
        if (_rows is null) { return; }
        if (_rows.Contains(e)) { Invalidate_FilteredRows(); }
    }

    private void UnRegisterTableEvents() {
        if (_table is not null) {
            _table.Loaded -= _table_Loaded;
            _table.Disposed -= _table_Disposed;
            _table.Row.ItemRemoved -= Row_RowRemoved;
            _table.Row.ItemAdded -= Row_Added;
            _table.CellValueChanged -= _Table_CellValueChanged;
        }
    }


    #endregion
}
