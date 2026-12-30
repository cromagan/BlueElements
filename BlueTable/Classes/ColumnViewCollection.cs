// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;

namespace BlueTable.Classes;

/// <summary>
/// Ansichten-Sammlung einer Tabelle (Spaltenanordnung). Erbt Schlüssel-Ablage
/// und das Fragment-Gerüst von KeyedItemCollection; die
/// Reihenfolge der persistenten Einträge führt sie selbst (_internal), die
/// on-demand virtuellen Spalten liegen separat (_onDemand) und werden nicht
/// serialisiert.
/// </summary>
public sealed class ColumnViewCollection : KeyedItemCollection<ColumnViewItem>, ICloneable, IHasTable, IReadableTextWithKey, IEditable, IKeyedCollectionItem<ColumnViewCollection> {

    #region Enums

    /// <summary>
    /// Empfänger-Typen der Ansichts-Eigenschaften im binären Fragment-Format;
    /// Pfad-, Listen- und Journal-Blätter stammen aus dem geschützten Zahlraum
    /// der Basis (FragmentTagType ab 200).
    /// </summary>
    private enum ViewFragmentType : byte {

        ShowHead = 21,

        StartCollapsed = 22,

        ChaptersUnique = 23,

        FilterRows = 24,

        ChapterColumn = 25,

        QuickInfo = 26,

        ColumnHeaderMode = 27,

        ScaleToFit = 28,

        PinAnzeigen = 29,

        AnsichtAnzeigen = 30,

        AehnlicheAnzeigen = 31,

        CollapseButtonAnzeigen = 32,

        ContextmenuScripts = 33,

        ExecuteableScripts = 34,

        ColumnsShowAlwaysFilter = 35,

        PermissionGroups = 36,

        /// <summary>
        /// Name der Ansicht; erster Satz des Blocks, die Empfänger-Fabrik baut das
        /// Objekt daraus.
        /// </summary>
        ViewName = 37,

        /// <summary>
        /// Reihenfolge der persistenten Ansichts-Einträge; Content = Schlüssel-Liste
        /// in Zielreihenfolge. Nur Journal-Satz — die Voll-Speicherung trägt die
        /// Reihenfolge über die Schreib-Reihenfolge des ItemList-Satzes.
        /// </summary>
        ColumnOrder = 38
    }

    #endregion

    /// <summary>
    /// Verständlicher Name eines Empfänger-Typs im Ansicht-Pfad: Der Listen-,
    /// Nav- oder Chunk-Satz (ItemPath, ItemList, ItemListChunk) leitet den
    /// Zahlraum des Ansichts-Eintrags ein, sonst eigener Raum; unbekannte Werte
    /// liefern die Zahl.
    /// </summary>
    public static string GetNameOf(ReadOnlySpan<FragmentRecord> path) {
        if (path.Length == 1) { return StageNameOf(path[0]); }

        return path[0].TagType is FragmentTagType.ItemPath or FragmentTagType.ItemList or FragmentTagType.ItemListChunk
            ? ColumnViewItem.GetNameOf(path[1..])
            : ((ViewFragmentType)path[^1].LeafType).ToString();
    }

    #region Fields

    /// <summary>
    /// Reihenfolge-Träger der persistenten Einträge; parallel dazu liegt die
    /// Schlüssel-Ablage der Basis (Internal).
    /// </summary>
    private readonly List<ColumnViewItem> _order = [];
    private readonly List<ColumnViewItem> _onDemand = [];
    private readonly List<string> _permissionGroups_show = [];

    #endregion

    #region Constructors

    /// <summary>
    /// Erstellt eine leere Ansicht ohne Schlüssel.
    /// </summary>
    public ColumnViewCollection(Table? table) : this(table, string.Empty) { }

    /// <summary>
    /// Erstellt eine leere Ansicht zum Schlüssel (Empfänger-Fabrik der Sammlung).
    /// </summary>
    public ColumnViewCollection(Table? table, string keyName) {
        Table = table;
        KeyName = keyName;
    }

    /// <summary>
    /// Erstellt eine Kopie der Quell-Ansicht auf der Ziel-Tabelle: die Spalten
    /// werden in der eigenen Tabelle aufgelöst, der Schlüssel wird übernommen.
    /// </summary>
    public ColumnViewCollection(Table? table, ColumnViewCollection source) : this(table, source.KeyName) {
        _ = Update((IFragmentStoreable)source, "Kopie der Ansicht");
    }

    /// <summary>
    /// Erstellt eine Kopie der Quell-Ansicht auf der Ziel-Tabelle unter neuem Schlüssel.
    /// </summary>
    public ColumnViewCollection(Table? table, ColumnViewCollection source, string newname) : this(table, source) => KeyName = newname;

    #endregion

    #region Properties

    public bool Ansichtbearbeitung { get; set; }

    /// <summary>
    /// Ansichten-Button (gespeicherte Ansichten) in der Filterleiste anzeigen.
    /// </summary>
    public bool Ansicht_anzeigen {
        get;
        set {
            if (field == value) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, ViewFragmentType.AnsichtAnzeigen, value, "Änderung in der Tabellenansicht"));
        }
    } = true;

    /// <summary>
    /// Ähnlichkeits-Spalte und Ähnlich-Button der Ähnlichen-Zeilen-Suche anzeigen.
    /// </summary>
    public bool Ähnliche_anzeigen {
        get;
        set {
            if (field == value) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, ViewFragmentType.AehnlicheAnzeigen, value, "Änderung in der Tabellenansicht"));
        }
    } = true;

    public ReadOnlyCollection<string> Ausführbare_Skripte {
        get;
        set {
            if (!value.IsDifferentTo(field)) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, ViewFragmentType.ExecuteableScripts, value, "Änderung in der Tabellenansicht"));
        }
    } = new List<string>().AsReadOnly();

    public string CaptionForEditor => "Spaltenanordnung";

    public ColumnItem? ColumnForChapter {
        get;
        set {
            if (field == value) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, ViewFragmentType.ChapterColumn, value?.KeyName ?? string.Empty, "Änderung in der Tabellenansicht"));
        }
    }

    /// <summary>
    /// Kapitel einzigartig anzeigen: Kapitel werden zusammengefasst und nur einmal angezeigt.
    /// Ist false, erscheinen die Zeilen in der Reihenfolge der aktuellen Sortierung
    /// und Kapitelüberschriften können sich wiederholen.
    /// </summary>
    public bool ChaptersUnique {
        get;
        set {
            if (field == value) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, ViewFragmentType.ChaptersUnique, value, "Änderung in der Tabellenansicht"));
        }
    } = true;

    /// <summary>
    /// Kapitel-Button (alle Kapitel auf-/zuklappen) in der Filterleiste anzeigen.
    /// </summary>
    public bool CollapseButton_anzeigen {
        get;
        set {
            if (field == value) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, ViewFragmentType.CollapseButtonAnzeigen, value, "Änderung in der Tabellenansicht"));
        }
    } = true;

    public ColumnHeaderMode ColumnHeaderMode {
        get;
        set {
            if (field == value) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, ViewFragmentType.ColumnHeaderMode, (int)value, "Änderung in der Tabellenansicht"));
        }
    }

    public ReadOnlyCollection<string> Filter_immer_Anzeigen {
        get;
        set {
            if (!value.IsDifferentTo(field)) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, ViewFragmentType.ColumnsShowAlwaysFilter, value, "Änderung in der Tabellenansicht"));
        }
    } = new List<string>().AsReadOnly();

    public int FilterRows {
        get;
        set {
            if (field == value) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, ViewFragmentType.FilterRows, value, "Änderung in der Tabellenansicht"));
        }
    } = 1;

    public bool Invalidated { get; set; } = true;

    /// <summary>
    /// Die übergeordnete Ansichten-Ablage; null, solange diese Ansicht nicht verschachtelt aufgenommen ist.
    /// Der Setter gehört ausschließlich der aufnehmenden Ablage.
    /// </summary>
    public KeyedItemCollection<ColumnViewCollection>? Collection { get; set; }

    /// <summary>
    /// Name der Ansicht; der Setter benennt die Ablage um (ChangeKey) und übernimmt
    /// den Namen erst bei Erfolg.
    /// </summary>
    public string KeyName {
        get;
        set {
            if (field == value) { return; }

            if (Collection is { IsDisposed: false } ablage && ablage.ChangeKey(field, value) is { Length: > 0 } fehler) {
                Develop.DebugPrint("Umbenennen fehlgeschlagen: " + fehler);
                return;
            }

            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, ViewFragmentType.ViewName, value, "Ansicht umbenannt"));
        }
    }

    public ReadOnlyCollection<string> Kontextmenu_Skripte {
        get;
        set {
            if (!value.IsDifferentTo(field)) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, ViewFragmentType.ContextmenuScripts, value, "Änderung in der Tabellenansicht"));
        }
    } = new List<string>().AsReadOnly();

    public ReadOnlyCollection<string> PermissionGroups_Show {
        get => new(_permissionGroups_show);
        set {
            var l = value.SortedDistinctList();

            if (l.IsDifferentTo(_permissionGroups_show)) {
                _permissionGroups_show.Clear();
                _permissionGroups_show.AddRange(l);
                OnFragmentChanged(new FragmentChangedEventArgs(this, ViewFragmentType.PermissionGroups, l, "Änderung in der Tabellenansicht"));
            }
        }
    }

    /// <summary>
    /// Pin-Spalte und Pin-Buttons in der Filterleiste anzeigen.
    /// </summary>
    public bool Pin_anzeigen {
        get;
        set {
            if (field == value) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, ViewFragmentType.PinAnzeigen, value, "Änderung in der Tabellenansicht"));
        }
    } = true;

    public string QuickInfo {
        get;
        set {
            if (field == value) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, ViewFragmentType.QuickInfo, value, "Änderung in der Tabellenansicht"));
        }
    } = string.Empty;

    /// <summary>
    /// Alle für die Darstellung relevante Spalten: die persistenten
    /// (_internal) in ihrer gespeicherten Reihenfolge plus die
    /// on-demand virtuellen (_onDemand) an ihrer Standardposition
    /// (Pin vorne, Ähnlichkeits-Spalte direkt dahinter, Hinzufügen
    /// hinten). Editier-Operationen (Move/Remove/IndexOf) und die
    /// Serialisierung arbeiten weiterhin ausschließlich auf den
    /// persistenten Spalten.
    /// </summary>
    public IEnumerable<ColumnViewItem> RenderingItems {
        get {
            if (_onDemand.Count == 0) { return _order; }

            var pin = _onDemand.Find(static item => item is PinColumnItem);
            var add = _onDemand.Find(static item => item is AddColumnItem);
            var similarity = _onDemand.Find(static item => item is SimilarityColumnItem);

            IEnumerable<ColumnViewItem> result = _order;
            if (add is not null) { result = result.Append(add); }
            if (similarity is not null) { result = result.Prepend(similarity); }
            if (pin is not null) { result = result.Prepend(pin); }
            return result;
        }
    }

    public ScaleToFitMode ScaleToFit {
        get;
        set {
            if (field == value) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, ViewFragmentType.ScaleToFit, (int)value, "Änderung in der Tabellenansicht"));
        }
    } = ScaleToFitMode.Normal;

    [DefaultValue(Win11)]
    public string SheetStyle { get; set; } = Win11;

    public bool ShowHead {
        get;
        set {
            if (field == value) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, ViewFragmentType.ShowHead, value, "Änderung in der Tabellenansicht"));
        }
    } = true;

    /// <summary>
    /// Wenn true, klappt die TableView beim Umschalten auf diese Ansicht
    /// alle Kapitelüberschriften ein.
    /// </summary>
    public bool StartCollapsed {
        get;
        set {
            if (field == value) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, ViewFragmentType.StartCollapsed, value, "Änderung in der Tabellenansicht"));
        }
    }

    /// <summary>
    /// Die zugehörige Tabelle.
    /// </summary>
    public Table? Table {
        get;
        private set => field = this.BindTable(field, value);
    }

    #endregion

    #region Indexers

    /// <summary>
    /// Liefert den Ansichts-Eintrag zu einer Spalte.
    /// </summary>
    public ColumnViewItem? this[ColumnItem? column] {
        get {
            if (column is null) { return null; }
            foreach (var thisViewItem in _order) {
                if (thisViewItem is not null && thisViewItem.Column == column) { return thisViewItem; }
            }
            return null;
        }
    }

    /// <summary>
    /// Liefert den Ansichts-Eintrag zum Schlüssel (ColumnName bzw. StorageKey),
    /// inklusive der on-demand Spalten.
    /// </summary>
    public override ColumnViewItem? GetByKey(string? keyName) {
        if (string.IsNullOrEmpty(keyName)) { return null; }

        foreach (var thisViewItem in _onDemand) {
            if (thisViewItem is not null && string.Equals(thisViewItem.ColumnName, keyName, StringComparison.OrdinalIgnoreCase)) { return thisViewItem; }
        }

        return base.GetByKey(keyName);
    }

    #endregion

    #region Methods

    /// <summary>
    /// Nimmt einen Ansichts-Eintrag in die Eigenreihenfolge auf; die Ereignis-
    /// Verdrahtung und die Journal-Meldung macht die Basis.
    /// </summary>
    protected override void RegisterItem(ColumnViewItem columnViewItem, ChangeFlags reason) {
        columnViewItem.LayoutInvalidated += ColumnViewItem_LayoutInvalidated;
        _order.Add(columnViewItem);
    }

    public object Clone() => new ColumnViewCollection(Table, this);

    public ColumnViewItem? First() => _order.Find(thisViewItem => thisViewItem?.Column is not null);

    /// <summary>
    /// Reihenfolge-Träger der persistenten Einträge; Enumeration, IndexOf, Move
    /// und Swap pflegt die Basis darüber. Das Schreiben übernimmt die übergebene
    /// Reihenfolge (bekannte Einträge vorab, Rest hinten) und meldet die neue
    /// Spaltenreihenfolge als Journal-Satz (ColumnOrder); Laden, Journal-Nachspiel
    /// und Reparatur sind über die Ereignis-Guards stumm.
    /// </summary>
    public override IReadOnlyList<ColumnViewItem>? Order {
        get => _order;
        set {
            if (value is not { } reihenfolge) { return; }

            List<ColumnViewItem> geordnet = [];

            foreach (var thisViewItem in reihenfolge) {
                if (ReferenceEquals(GetByKey(thisViewItem.KeyName), thisViewItem) && !geordnet.Contains(thisViewItem)) { geordnet.Add(thisViewItem); }
            }

            foreach (var thisViewItem in _order) {
                if (!geordnet.Contains(thisViewItem)) { geordnet.Add(thisViewItem); }
            }

            if (geordnet.IsDifferentTo(_order)) {
                _order.Clear();
                _order.AddRange(geordnet);
                OnFragmentChanged(new FragmentChangedEventArgs(this, ViewFragmentType.ColumnOrder, _order.ToListOfString(), "Spaltenreihenfolge geändert"));
            }
        }
    }

    public void HideSystemColumns() {
        foreach (var thisViewItem in this) {
            if (thisViewItem is not null && (thisViewItem.Column is null || thisViewItem.Column.IsSystemColumn())) {
                // Leitet über die Key-Variante zur KeyedItemCollection.
                _ = Remove(thisViewItem.KeyName);
                HideSystemColumns();
                return;
            }
        }
    }

    public override string IsNowEditable() {
        if (Table is not { IsDisposed: false } tb) { return "Tabelle verworfen"; }

        return tb.IsValueEditable(string.Empty);
    }

    public ColumnViewItem? Last() => _order.Last(thisViewItem => thisViewItem?.Column is not null);

    public List<ColumnItem> ListOfUsedColumn() {
        List<ColumnItem> colList = [];
        foreach (var t in _order) {
            if (t?.Column is not null) { colList.Add(t.Column); }
        }
        return colList;
    }

    public ColumnViewItem? NextVisible(ColumnViewItem? viewItem) {
        if (viewItem is null) { return null; }

        var viewItemNo = IndexOf(viewItem);

        if (viewItemNo < 0) { return null; }
        do {
            viewItemNo++;
            if (viewItemNo >= _order.Count) { return null; }
            if (_order[viewItemNo]?.Column is not null) { return _order[viewItemNo]; }
        } while (true);
    }

    public ColumnViewItem? PreviousVisible(ColumnViewItem? viewItem) {
        if (viewItem is null) { return null; }

        var viewItemNo = IndexOf(viewItem);

        do {
            viewItemNo--;
            if (viewItemNo < 0) { return null; }
            if (_order[viewItemNo]?.Column is not null) { return _order[viewItemNo]; }
        } while (true);
    }

    public string ReadableText() => KeyName;

    /// <summary>
    /// Stellt die on-demand virtuellen Spalten (Pin, Hinzufügen,
    /// Ähnlichkeits-Suche) gemäß den übergebenen Bedingungen sicherhaft ein.
    /// Die Hinzufügen-Spalte wird ausschließlich on-demand geführt —
    /// persistente Einträge in _internal werden entfernt, sobald sie nicht
    /// mehr benötigt werden. Die Pin-Spalte bleibt auch als persistenter
    /// Eintrag erhalten. On-demand-Spalten landen in _onDemand und werden
    /// nicht serialisiert. Die Number-Spalte hat keinen on-demand-Trigger
    /// und erscheint ausschließlich als VIR_NUMBER.
    /// </summary>
    public void ReconcileVirtualColumns(bool needPin, bool needAdd, bool needSimilarity) {
        var changed = false;

        for (var z = _onDemand.Count - 1; z >= 0; z--) {
            var v = _onDemand[z];

            var want = v switch {
                PinColumnItem => needPin,
                AddColumnItem => needAdd,
                SimilarityColumnItem => needSimilarity,
                _ => false
            };

            if (!want) {
                v.FragmentChanged -= ColumnViewItem_FragmentChanged;
                v.LayoutInvalidated -= ColumnViewItem_LayoutInvalidated;
                _onDemand.RemoveAt(z);
                changed = true;
            }
        }

        // Persistente Hinzufügen-Spalten ("Neue Spalte") auflösen — sie werden
        // ausschließlich on-demand bereitgestellt und dürfen nicht in der
        // Ansicht gespeichert werden.
        foreach (var add in _order.OfType<AddColumnItem>().ToList()) {
            // Leitet über die Key-Variante zur KeyedItemCollection.
            _ = Remove(add.KeyName);
            changed = true;
        }

        if (needPin && !_order.OfType<PinColumnItem>().Any() && !_onDemand.OfType<PinColumnItem>().Any()) {
            var p = new PinColumnItem {
                Permanent = true
            };
            p.FragmentChanged += ColumnViewItem_FragmentChanged;
            p.LayoutInvalidated += ColumnViewItem_LayoutInvalidated;
            _onDemand.Add(p);
            changed = true;
        }

        if (needAdd && !_order.OfType<AddColumnItem>().Any() && !_onDemand.OfType<AddColumnItem>().Any()) {
            var a = new AddColumnItem();
            a.FragmentChanged += ColumnViewItem_FragmentChanged;
            a.LayoutInvalidated += ColumnViewItem_LayoutInvalidated;
            _onDemand.Add(a);
            changed = true;
        }

        if (needSimilarity && !_order.OfType<SimilarityColumnItem>().Any() && !_onDemand.OfType<SimilarityColumnItem>().Any()) {
            var s = new SimilarityColumnItem();
            s.FragmentChanged += ColumnViewItem_FragmentChanged;
            s.LayoutInvalidated += ColumnViewItem_LayoutInvalidated;
            _onDemand.Add(s);
            changed = true;
        }

        if (changed) { Invalidated = true; }
    }

    public void Reduce(string[] columns) {
        foreach (var thiscv in _order) {
            if (thiscv?.Column is { IsDisposed: false } ci) {
                thiscv.IsExpanded = !columns.Contains(ci.KeyName);
            }
        }
    }

    public List<ColumnItem> ReducedColumns() {
        var x = new List<ColumnItem>();
        foreach (var thiscol in _order) {
            if (thiscol is { Column: not null, IsExpanded: false }) { x.Add(thiscol.Column); }
        }
        return x;
    }

    /// <summary>
    /// Nimmt den Eintrag aus der Eigenreihenfolge; die Basis löst die Verdrahtung
    /// und meldet den Journal-Block.
    /// </summary>
    protected override void UnregisterItem(ColumnViewItem columnViewItem) {
        columnViewItem.LayoutInvalidated -= ColumnViewItem_LayoutInvalidated;
        _ = _order.Remove(columnViewItem);
    }

    /// <summary>
    /// Verworfene Einträge fallen sofort aus der Eigenreihenfolge.
    /// </summary>
    protected override void OnItemDisposed(ColumnViewItem columnViewItem) {
        columnViewItem.LayoutInvalidated -= ColumnViewItem_LayoutInvalidated;
        base.OnItemDisposed(columnViewItem);
        _ = _order.Remove(columnViewItem);
    }

    /// <summary>
    /// Jede Bestands- oder Reihenfolge-Änderung macht die Darstellung veraltet — vor dem
    /// base-Aufruf, damit die Pflege auch im Suppress-Modus läuft.
    /// </summary>
    public override void OnFragmentChanged(FragmentChangedEventArgs e) {
        Invalidated = true;
        base.OnFragmentChanged(e);
    }

    /// <summary>
    /// Transiente Meldungen der Ansichts-Einträge (Spaltenzuordnung, Aus-/Einklappen,
    /// Layout) machen nur die Darstellung veraltet und erzeugen keinen Journal-Satz;
    /// die übrigen Änderungen verpackt die Basis für das Bubbling.
    /// </summary>
    public override void ChildFragmentChanged(object? sender, FragmentChangedEventArgs e) {
        if ((ColumnViewItem.ViewItemFragmentType)e.TypeSelector is ColumnViewItem.ViewItemFragmentType.Column or ColumnViewItem.ViewItemFragmentType.IsExpanded) {
            Invalidated = true;
            return;
        }

        base.ChildFragmentChanged(sender, e);
    }

    /// <summary>
    /// Meldet nach einer stummen Übernahme (Laden, Abgleich) die Darstellung als veraltet.
    /// </summary>
    protected override void OnUpdateCompleted(ChangeFlags reason) => Invalidated = true;



    public override void Repair() {
        if (Table is not { IsDisposed: false } tb) { return; }
        var number = Math.Max(0, Table?.ColumnArrangements.IndexOf(this) ?? 0);

        #region Ungültige Spalten entfernen

        for (var z = 0; z < _order.Count; z++) {
            var thisViewItem = _order[z];
            if (thisViewItem is null) {
                _order.RemoveAt(z);
                z--;
                continue;
            }
            if (thisViewItem.StorageKey is not null) { continue; }
            if (thisViewItem.Column is { IsDisposed: false } && tb.Column.Contains(thisViewItem.Column)) { continue; }

            // Verwaisten Verweis zuerst neu auflösen: Ein kurzzeitig nicht
            // auflösbarer Schlüssel (Reload, Umbenennung) darf die Spalte
            // nicht dauerhaft aus der Ansicht entfernen.
            if (thisViewItem.RepairColumnReference()) { continue; }

            // Während eines Reloads sind gültige Schlüssel kurzzeitig nicht
            // auflösbar, weil die Spalten nacheinander neu eingespielt werden.
            // Der Eintrag bleibt erhalten und wird nach dem Reload bereinigt.
            if (tb.IsDataReloading) { continue; }

            // Reparatur ist ein Systempfad: still entfernen, kein Journal-Eintrag
            _ = Remove(thisViewItem, ChangeFlags.None);
            z--;
        }

        #endregion

        var tmp = Table.RepairUserGroups(PermissionGroups_Show);
        tmp.RemoveString(Administrator, false);

        switch (number) {
            case 0:
                if (string.IsNullOrEmpty(KeyName)) { KeyName = "Alle Spalten"; }
                // Ansicht 0 zeigt ausschließlich alle echten Spalten; virtuelle Spalten sind hier nicht erlaubt.
                RemoveVirtualColumns();

                // Ansicht 0 folgt der Speicher-Reihenfolge der Spalten (ViewZeroOrder).
                Order = ShowAllColumns();
                break;

            case 1:
                if (string.IsNullOrEmpty(KeyName)) { KeyName = "Standard"; }
                tmp.AddIfNotExists(Everybody);
                break;
        }

        PermissionGroups_Show = tmp.AsReadOnly();

        if (string.IsNullOrEmpty(KeyName)) { KeyName = "Ansicht " + number; }
    }

    /// <summary>
    /// Entfernt alle persistenten virtuellen Spalten (Pin, Hinzufügen, Ähnlichkeit) aus der Ansicht und der Ablage.
    /// Die Entfernung ist still (kein Journal-Eintrag).
    /// </summary>
    public void RemoveVirtualColumns() {
        for (var z = _order.Count - 1; z >= 0; z--) {
            if (_order[z] is { StorageKey: not null } v) { Remove(v, ChangeFlags.None); }
        }
    }

    /// <summary>
    /// Blendet alle fehlenden echten Spalten ein und liefert die sichtbaren Ansicht-Einträge
    /// in ViewZeroOrder-Reihenfolge; virtuelle Spalten (VIR_) sind nicht enthalten.
    /// </summary>
    public List<ColumnViewItem> ShowAllColumns() {
        if (IsDisposed || Table is not { IsDisposed: false } tb) { return []; }

        // ViewZeroOrder ordnet nach Ansicht-0-Kriterien; Systemspalten stehen so automatisch am Ende.
        List<ColumnViewItem> result = [];

        foreach (var thisColumn in tb.Column.ViewZeroOrder) {
            var viewItem = this[thisColumn];

            if (viewItem is null) {
                viewItem = new ColumnViewItem(thisColumn);
                _ = Add(viewItem);
            }

            if (viewItem is { IsDisposed: false }) { result.Add(viewItem); }
        }

        return result;
    }

    public void ShowColumns(params string[] columnKeys) {
        if (IsDisposed || Table is not { IsDisposed: false }) { return; }

        foreach (var thisColumnKey in columnKeys) {
            var thisColumn = Table?.Column[thisColumnKey];

            if (thisColumn is not null && this[thisColumn] is null && !thisColumn.IsDisposed) {
                _ = Add(new ColumnViewItem(thisColumn));
            }
        }
    }

    public QuickImage? SymbolForReadableText() => null;

    /// <summary>
    /// Verwirft die Collection, wenn die gebundene Tabelle verworfen wird.
    /// </summary>
    public void TableDisposed(object? sender, System.EventArgs e) => Dispose();

    /// <summary>
    /// On-demand Spalten liegen außerhalb der Basis-Verdrahtung; ihre Änderungen
    /// kommen direkt hier an und machen die Darstellung veraltet.
    /// </summary>
    private void ColumnViewItem_FragmentChanged(object? sender, FragmentChangedEventArgs e) => Invalidated = true;

    /// <summary>
    /// Layout-Invalidierung eines Eintrags; die Darstellung wird bei Gelegenheit neu berechnet.
    /// </summary>
    private void ColumnViewItem_LayoutInvalidated(object? sender, System.EventArgs e) => Invalidated = true;

    /// <summary>
    /// Erzeugt den Ansichts-Eintrag zum Schlüssel des ItemAdd-Kopfs: on-demand
    /// Spalte oder virtueller Subtyp; null, wenn der Schlüssel zu keiner Spalte gehört.
    /// </summary>
    protected override ColumnViewItem? Create(string keyName, string typeName) {
        if (keyName.StartsWith("VIR_", StringComparison.OrdinalIgnoreCase)) { return ParseableItem.NewByTypeName<ColumnViewItem>(keyName); }

        return Table?.Column[keyName] is { IsDisposed: false } column ? new ColumnViewItem(column) : null;
    }

    /// <summary>
    /// Räumt die Ansicht ab: on-demand Spalten verwerfen und die Tabelle lösen;
    /// die persistenten Einträge und die Events übernimmt die Basis.
    /// </summary>
    protected override void OnDisposing(bool disposing) {
        if (disposing) {
            Table = null;
            foreach (var item in _onDemand) {
                item.Dispose();
            }
        }
        _onDemand.Clear();
    }

    #endregion

    #region IFragmentStoreable

    /// <summary>
    /// Schreibt die Ansicht: eigene Werte nur wenn nicht im Standard, danach die
    /// persistenten Ansichts-Einträge als ItemList-Satz mit je einem ItemAdd-Kopf
    /// und Einträge-Block.
    /// </summary>
    public override bool SerializeCore(Stream stream, int depth) {
        if (IsDisposed) { return true; }

        var allok = true;

        allok &= FragmentRecord.Append(stream, depth, ViewFragmentType.ViewName, KeyName);
        allok &= FragmentRecord.Append(stream, depth, ViewFragmentType.ShowHead, ShowHead);
        allok &= FragmentRecord.Append(stream, depth, ViewFragmentType.StartCollapsed, StartCollapsed);
        allok &= FragmentRecord.Append(stream, depth, ViewFragmentType.ChaptersUnique, ChaptersUnique);
        allok &= FragmentRecord.Append(stream, depth, ViewFragmentType.FilterRows, FilterRows);

        if (ColumnForChapter is { IsDisposed: false } chapter) {
            allok &= FragmentRecord.Append(stream, depth, ViewFragmentType.ChapterColumn, chapter.KeyName);
        }


        allok &= FragmentRecord.Append(stream, depth, ViewFragmentType.QuickInfo, QuickInfo);
        allok &= FragmentRecord.Append(stream, depth, ViewFragmentType.ColumnHeaderMode, (int)ColumnHeaderMode);
        allok &= FragmentRecord.Append(stream, depth, ViewFragmentType.ScaleToFit, (int)ScaleToFit);
        allok &= FragmentRecord.Append(stream, depth, ViewFragmentType.PinAnzeigen, Pin_anzeigen);
        allok &= FragmentRecord.Append(stream, depth, ViewFragmentType.AnsichtAnzeigen, Ansicht_anzeigen);
        allok &= FragmentRecord.Append(stream, depth, ViewFragmentType.AehnlicheAnzeigen, Ähnliche_anzeigen);
        allok &= FragmentRecord.Append(stream, depth, ViewFragmentType.CollapseButtonAnzeigen, CollapseButton_anzeigen);
        allok &= FragmentRecord.Append(stream, depth, ViewFragmentType.ContextmenuScripts, Kontextmenu_Skripte);
        allok &= FragmentRecord.Append(stream, depth, ViewFragmentType.ExecuteableScripts, Ausführbare_Skripte);
        allok &= FragmentRecord.Append(stream, depth, ViewFragmentType.ColumnsShowAlwaysFilter, Filter_immer_Anzeigen);

        var tmp = PermissionGroups_Show.SortedDistinctList();
        tmp.RemoveString(Administrator, false);

        allok &= FragmentRecord.Append(stream, depth, ViewFragmentType.PermissionGroups, tmp);

        allok &= FragmentRecord.Append(stream, depth, FragmentTagType.ItemList, _order);

        return allok;
    }

    /// <summary>
    /// Verarbeitet die eigenen Werte im Switch; Nav-, Listen- und Journal-Sätze
    /// übernimmt das Gerüst der Basis.
    /// </summary>
    public override bool DeserializeThis(Stream stream, FragmentRecord record) {
        switch ((ViewFragmentType)record.LeafType) {
            case ViewFragmentType.ShowHead:
                ShowHead = record.BoolContent;
                break;

            case ViewFragmentType.StartCollapsed:
                StartCollapsed = record.BoolContent;
                break;

            case ViewFragmentType.ChaptersUnique:
                ChaptersUnique = record.BoolContent;
                break;

            case ViewFragmentType.FilterRows:
                FilterRows = record.IntContent;
                break;

            case ViewFragmentType.ChapterColumn:
                ColumnForChapter = Table?.Column[record.StringContent];
                break;

            case ViewFragmentType.ViewName:
                // Name steckt im Objekt; die Empfänger-Fabrik hat ihn übernommen
                break;

            case ViewFragmentType.QuickInfo:
                QuickInfo = record.StringContent;
                break;

            case ViewFragmentType.ColumnHeaderMode:
                ColumnHeaderMode = (ColumnHeaderMode)record.IntContent;
                break;

            case ViewFragmentType.ScaleToFit:
                ScaleToFit = (ScaleToFitMode)record.IntContent;
                break;

            case ViewFragmentType.PinAnzeigen:
                Pin_anzeigen = record.BoolContent;
                break;

            case ViewFragmentType.AnsichtAnzeigen:
                Ansicht_anzeigen = record.BoolContent;
                break;

            case ViewFragmentType.AehnlicheAnzeigen:
                Ähnliche_anzeigen = record.BoolContent;
                break;

            case ViewFragmentType.CollapseButtonAnzeigen:
                CollapseButton_anzeigen = record.BoolContent;
                break;

            case ViewFragmentType.ContextmenuScripts:
                Kontextmenu_Skripte = [.. record.ListContent];
                break;

            case ViewFragmentType.ExecuteableScripts:
                Ausführbare_Skripte = [.. record.ListContent];
                break;

            case ViewFragmentType.ColumnsShowAlwaysFilter:
                Filter_immer_Anzeigen = [.. record.ListContent];
                break;

            case ViewFragmentType.PermissionGroups:
                PermissionGroups_Show = [.. record.ListContent];
                break;

            case ViewFragmentType.ColumnOrder:
                Order = _order.Reorder([.. record.ListContent]);
                break;

            default:
                // Nav-, Listen- und übrige Sätze: das Gerüst der Basis
                return base.DeserializeThis(stream, record);
        }

        return true;
    }

    /// <summary>
    /// Übernimmt die Ansicht aus der Quelle: Die Property-Setter melden ihre Änderungen
    /// selbst, die Ansichts-Einträge werden abgeglichen — fehlende entfernt, neue
    /// aufgenommen (beides meldet die Journal-Ereignisse), gemeinsame per Eintrag-Update
    /// beschrieben; anschließend übernimmt die Ansicht die Reihenfolge der Quelle.
    /// Die Spalten werden in der eigenen Tabelle aufgelöst.
    /// Auch schreibgeschützte Ansichten (Legacy-Live-Ansichten) werden beschrieben:
    /// Alle Aufrufer sind Systempfade (Einlesen, Journal, Reparatur, Tabellenkopie).
    /// </summary>
    public override string Update(IFragmentStoreable source, string comment) {
        if (IsDisposed) { return "Ansicht ist verworfen"; }
        if (source is not ColumnViewCollection sourceView) { return "Quelltyp ungültig"; }

        ShowHead = sourceView.ShowHead;
        StartCollapsed = sourceView.StartCollapsed;
        ChaptersUnique = sourceView.ChaptersUnique;
        FilterRows = sourceView.FilterRows;
        ColumnForChapter = sourceView.ColumnForChapter is { IsDisposed: false } chapter ? Table?.Column[chapter.KeyName] : null;
        QuickInfo = sourceView.QuickInfo;
        ColumnHeaderMode = sourceView.ColumnHeaderMode;
        ScaleToFit = sourceView.ScaleToFit;
        Pin_anzeigen = sourceView.Pin_anzeigen;
        Ansicht_anzeigen = sourceView.Ansicht_anzeigen;
        Ähnliche_anzeigen = sourceView.Ähnliche_anzeigen;
        CollapseButton_anzeigen = sourceView.CollapseButton_anzeigen;
        Kontextmenu_Skripte = sourceView.Kontextmenu_Skripte;
        Ausführbare_Skripte = sourceView.Ausführbare_Skripte;
        Filter_immer_Anzeigen = sourceView.Filter_immer_Anzeigen;
        PermissionGroups_Show = sourceView.PermissionGroups_Show;

        foreach (var thisItem in _order.ToList()) {
            if (sourceView[thisItem.KeyName] is not null) { continue; }

            // Remove meldet die Entfernung selbst als Journal-Eintrag.
            Remove(thisItem);
        }

        foreach (var sourceItem in sourceView._order) {
            if (sourceItem is not { IsDisposed: false }) { continue; }

            // Fehlende Einträge in dieser Tabelle rekonstruieren (Spalte auflösen
            // bzw. virtueller Subtyp); gemeinsame behalten ihre Instanz.
            var target = this[sourceItem.KeyName] ?? GetOrCreateAndAdd(sourceItem.KeyName, string.Empty, ChangeFlags.None, string.Empty);
            if (target is null) { continue; }

            var error = target.Update(sourceItem, comment);
            if (error is { Length: > 0 }) { return error; }
        }

        // Reihenfolge der Quelle übernehmen: der Abgleich oben lässt bestehende
        // Einträge an ihrer Position und hängt neue hinten an.
        for (var z = 0; z < sourceView._order.Count; z++) {
            if (sourceView._order[z] is not { IsDisposed: false } quelle) { continue; }
            if (this[quelle.KeyName] is not { IsDisposed: false } ziel || !_order.Contains(ziel)) { continue; }

            var index = _order.IndexOf(ziel);
            if (index != z) { Move(index, z); }
        }

        return string.Empty;
    }

    #endregion
}
