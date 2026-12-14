// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueTable.EventArgs;
using System.IO;
using System.Threading;

namespace BlueTable.Classes;

public class ColumnViewItem : IReadableText, IDisposableExtended, IHasKeyName, IHasTable, IErrorCheckable, IFragmentStoreable {

    #region Enums

    /// <summary>
    /// Empfänger-Typen des Ansichts-Eintrags im binären Fragment-Format.
    /// Die Werte ab Column tragen keinen Satz: sie melden nur transiente
    /// Änderungen (Layout-Invalidierung) und werden nicht serialisiert.
    /// </summary>
    internal enum ViewItemFragmentType : byte {

        /// <summary>
        /// Eintrag dauerhaft anzeigen.
        /// </summary>
        Permanent = 1,

        /// <summary>
        /// Spaltenbeschriftung horizontal drehen.
        /// </summary>
        FontHorizontal = 2,

        /// <summary>
        /// Schlüssel des Eintrags; erster Satz des Blocks, die Empfänger-Fabrik
        /// baut das Objekt daraus.
        /// </summary>
        KeyName = 3,

        /// <summary>
        /// Spaltenzuordnung geändert; Meldung ohne eigenen Satz.
        /// </summary>
        Column = 4,

        /// <summary>
        /// Kapitel aus-/eingeklappt; Meldung ohne eigenen Satz.
        /// </summary>
        IsExpanded = 5
    }

    #endregion

    #region Fields

    private volatile int _isDisposedFlag;

    #endregion

    #region Constructors

    public ColumnViewItem(ColumnItem column) : this(column.Table) => Column = column;

    protected ColumnViewItem(Table? parent) {
        Table = parent;
        Column = null;
        IsExpanded = true;
    }

    #endregion

    #region Events

    public event EventHandler? Disposed;

    /// <summary>
    /// Meldet, dass die Zeichen-Daten des Eintrags veraltet sind; die Sammlung
    /// berechnet Layout und Breiten neu.
    /// </summary>
    public event EventHandler? LayoutInvalidated;

    #endregion

    #region Properties

    /// <summary>
    /// Horizontale Ausrichtung des Zellinhalts. Echte Spalten liefern die
    /// Ausrichtung ihres ColumnItem; virtuelle Spalten
    /// standardmäßig links. Renderer wie <c>Button</c> ignorieren die
    /// Ausrichtung (sie zentrieren selbst).
    /// </summary>
    public virtual AlignmentHorizontal Align => Column?.Align ?? AlignmentHorizontal.Links;

    public bool AutoFilterSymbolPossible => Column?.AutoFilterSymbolPossible() ?? false;

    public System.Drawing.Color BackColor_ColumnCell => Column?.BackColor ?? System.Drawing.Color.White;

    public virtual string Caption => Column?.Caption ?? "[Spalte]";

    public ColumnItem? Column {
        get;
        private set {
            if (field == value) { return; }

            UnRegisterEvents();
            field = value;
            ColumnName = null;
            RegisterEvents();
            OnFragmentChanged(new FragmentChangedEventArgs(this, ViewItemFragmentType.Column, value?.KeyName ?? string.Empty, "Änderung in der Tabellenansicht"));
        }
    }

    public string? ColumnName { get => Column?.KeyName ?? StorageKey ?? field; private set; }

    /// <summary>
    /// Feste Canvas-Breite der Spalte. Echte Spalten (0) berechnen ihre Breite
    /// aus dem Inhalt; virtuelle Spalten liefern hier ihre konstante Breite.
    /// </summary>
    public virtual int FixedWidth => 0;

    public bool Horizontal {
        get;
        set {
            if (field == value) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, ViewItemFragmentType.FontHorizontal, value, "Änderung in der Tabellenansicht"));
        }
    }

    public bool IsDisposed => _isDisposedFlag == 1;

    public bool IsExpanded {
        get;
        set {
            if (field == value) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, ViewItemFragmentType.IsExpanded, value, "Änderung in der Tabellenansicht"));
        }
    } = true;

    /// <summary>
    /// Schlüssel des Eintrags (ColumnName bzw. StorageKey); erster Satz des
    /// eigenen Blocks im Fragment-Format.
    /// </summary>
    public string KeyName => ColumnName ?? string.Empty;

    public ColumnLineStyle LineLeft => Column?.LineStyleLeft ?? ColumnLineStyle.Dünn;

    public ColumnLineStyle LineRight => Column?.LineStyleRight ?? ColumnLineStyle.Ohne;

    public bool Permanent {
        get;
        set {
            if (field == value) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, ViewItemFragmentType.Permanent, value, "Änderung in der Tabellenansicht"));
        }
    }

    /// <summary>
    /// Name des Renderers (ClassId, z. B. "Button" oder "TextOneLine").
    /// Echte Spalten liefern den Namen ihres
    /// ColumnItem.DefaultRenderer; virtuelle Spalten
    /// überschreiben dies mit ihrem festen Renderer-Namen. Wird für die
    /// Serialisierung standardisiert gespeichert.
    /// </summary>
    public virtual string? Renderer => Column?.DefaultRenderer;

    /// <summary>
    /// Serialisierte Renderer-Einstellungen (z. B.
    /// <c>{ClassId="Button",ShowCellValue=+}</c>). Echte Spalten liefern die
    /// Einstellungen ihres ColumnItem.RendererSettings;
    /// virtuelle Spalten überschreiben dies mit ihren festen Einstellungen.
    /// </summary>
    public virtual string RendererSettings => Column?.RendererSettings ?? string.Empty;

    /// <summary>
    /// Schlüssel, unter dem diese Spalte in der ColumnViewCollection
    /// serialisiert wird. Echte Spalten (und on-demand virtuelle Spalten)
    /// liefern null und werden nicht über einen eigenen Schlüssel gespeichert.
    /// Persistente virtuelle Spalten liefern ihren VIR_-Schlüssel
    /// (z. B. "VIR_PIN"); ihre bloße Anwesenheit in der Collection bedeutet
    /// "sichtbar".
    /// </summary>
    public virtual string? StorageKey => null;

    /// <summary>
    /// Sortier-Typ der Spalte für den CompareKey. Echte Spalten liefern den
    /// Typ ihres ColumnItem; virtuelle Spalten überschreiben ihn bei Bedarf.
    /// </summary>
    public virtual SortierTyp SortType => Column?.SortType ?? SortierTyp.Sprachneutral_String;

    public Table? Table { get; }

    public int? TmpIfFilterRemoved { get; set; }

    #endregion

    #region Methods

    /// <summary>
    /// Erzeugt ein ColumnViewItem aus serialisierten Daten des alten Textformats.
    /// Virtuelle Spalten (ColumnName = VIR_…) werden über ihren ClassId-Namen
    /// als echter Subtyp rekonstruiert; nicht auflösbare Spaltenschlüssel bleiben
    /// als reparierbarer Verweis erhalten.
    /// </summary>
    public static ColumnViewItem? Create(Table? table, string toParse) {
        if (toParse.GetAllTags() is not { } x) { return null; }

        var colName = x.Find(kv => kv.Key.Equals("columnname", StringComparison.OrdinalIgnoreCase)).Value
                   ?? x.Find(kv => kv.Key.Equals("column", StringComparison.OrdinalIgnoreCase)).Value;

        if (colName is { Length: > 0 } && colName.StartsWith("VIR_", StringComparison.OrdinalIgnoreCase)) { return ParseableItem.NewByTypeName<ColumnViewItem>(colName); }

        if (table is not { IsDisposed: false } tb) {
            Develop.DebugError("Tabelle unbekannt");
            return null;
        }

        if (colName is not { Length: > 0 }) { return null; }

        ColumnViewItem newItem;

        if (tb.Column[colName] is { IsDisposed: false } column) {
            newItem = new ColumnViewItem(column);
        } else {
            // Schlüssel merken, damit Repair den Verweis später erneut auflösen kann.
            newItem = new ColumnViewItem(tb);
            newItem.ColumnName = colName;
        }

        foreach (var pair in x) {
            switch (pair.Key.ToLowerInvariant()) {
                case "type":
                    // Kompatibilität: Alter Serialisierungswert 2 (PermanentColumn)
                    // wird auf Permanent=true gesetzt.
                    if (IntParse(pair.Value) == 2) { newItem.Permanent = true; }
                    break;

                case "permanent":
                    newItem.Permanent = pair.Value.FromPlusMinus();
                    break;

                case "fonthorizontal":
                    newItem.Horizontal = pair.Value.FromPlusMinus();
                    break;
            }
        }

        return newItem;
    }

    /// <summary>
    /// Liefert den darzustellenden Wert dieser Spalte für die angegebene
    /// Zeile. Echte Spalten delegieren an RowItem.CellGetString(ColumnItem);
    /// virtuelle Spalten überschreiben dies, um ihren Wert zu berechnen
    /// (z. B. Pin-Bildcode, Zeilennummer). Beim Zeichnen ist dies der
    /// einzige Unterschied zwischen echten und virtuellen Spalten.
    /// </summary>
    public virtual string CellGetString(RowItem? row, bool isPinned) {
        if (row is null || Column is not { IsDisposed: false }) { return string.Empty; }
        return row.CellGetString(Column);
    }

    public void Dispose() {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    public string ErrorReason() {
        if (IsDisposed) { return "Objekt verworfen"; }

        if (Column is not { IsDisposed: false } && string.IsNullOrEmpty(StorageKey)) { return "Keine Spalte zugeordnet."; }
        return string.Empty;
    }

    /// <summary>
    /// QuickImage-Code des Kopf-Buttons der Spalte oder null, wenn kein
    /// Button angezeigt wird. Die Basis liefert den Fehler-Button für
    /// kaputte Spalten (nur Administratoren).
    /// </summary>
    public virtual string? ButtonImage {
        get {
            if (Table is not { IsDisposed: false } tb || !tb.IsAdministrator()) { return null; }
            if (Column is not { IsDisposed: false } col || col.ErrorReason() is not { Length: > 0 }) { return null; }
            return "Kritisch";
        }
    }

    /// <summary>
    /// QuickInfo des Kopf-Buttons der Spalte.
    /// </summary>
    public virtual string ButtonQuickinfo => Column is { IsDisposed: false } col ? "Spalte bearbeiten\rFehler: " + col.ErrorReason() : string.Empty;

    /// <summary>
    /// Führt die Aktion des Kopf-Buttons aus. Die Basis öffnet über den Host
    /// den Spalten-Editor der zugeordneten Spalte.
    /// </summary>
    public virtual void HeadButtonClick(IColumnHeadButtonHost host) {
        if (Column is { IsDisposed: false }) { host.EditColumn(Column); }
    }

    /// <summary>
    /// Löst das LayoutInvalidated-Event aus; nach dem Verwerfen wird nicht versendet.
    /// </summary>
    public void OnLayoutInvalidated() {
        if (IsDisposed) { return; }
        LayoutInvalidated?.Invoke(this, System.EventArgs.Empty);
    }

    public string ReadableText() => Column?.ReadableText() ?? Caption;

    public QuickImage? SymbolForReadableText() => Column?.SymbolForReadableText();

    /// <summary>
    /// Löst einen verwaisten Spaltenverweis über den gemerkten Schlüssel
    /// erneut auf, damit ein kurzzeitig nicht auflösbarer Schlüssel die
    /// Spalte nicht dauerhaft aus der Ansicht entfernt.
    /// </summary>
    internal bool RepairColumnReference() {
        if (Column is { IsDisposed: false }) { return true; }
        if (Table is not { IsDisposed: false } tb) { return false; }
        if (ColumnName is not { Length: > 0 } key) { return false; }
        if (tb.Column[key] is not { IsDisposed: false } c) { return false; }

        Column = c;
        return true;
    }

    protected virtual void Dispose(bool disposing) {
        if (Interlocked.CompareExchange(ref _isDisposedFlag, 1, 0) != 0) { return; }

        if (disposing) {
            OnDisposed();
            Disposed = null;
            FragmentChanged = null;
            LayoutInvalidated = null;
            Column = null;
        }
    }

    private void _column_FragmentChanged(object? sender, FragmentChangedEventArgs e) => OnLayoutInvalidated();

    private void Cell_CellValueChanged(object? sender, CellEventArgs e) {
        if (e.Column == Column) { OnLayoutInvalidated(); }
    }

    private void OnDisposed() => Disposed?.Invoke(this, System.EventArgs.Empty);

    private void RegisterEvents() {
        if (Column is not null) {
            Column.FragmentChanged += _column_FragmentChanged;

            if (Column.Table is { IsDisposed: false } tb) {
                tb.CellValueChanged += Cell_CellValueChanged;
            }
        }
    }

    private void UnRegisterEvents() {
        if (Column is not null) {
            Column.FragmentChanged -= _column_FragmentChanged;
            if (Column.Table is { IsDisposed: false } tb) {
                tb.CellValueChanged -= Cell_CellValueChanged;
            }
        }
    }

    #endregion

    #region IFragmentStoreable

    /// <summary>
    /// Bubbling-Event für Fragment-Änderungen; die Sammlung reicht sie mit
    /// Navigationssatz zum Root weiter.
    /// </summary>
    public event EventHandler<FragmentChangedEventArgs>? FragmentChanged;

    /// <summary>
    /// Zähler der aktiven Event-Unterdrückungen; die Register-Verdrahtung kaskadiert Suppress/Resume.
    /// </summary>
    public EventSuppressCounter EventSuppressor { get; } = new();

    /// <summary>
    /// Ein Ansichts-Eintrag hat keine Sub-Items.
    /// </summary>
    public bool SerializeCore(Stream stream, int depth) {
        if (IsDisposed) { return true; }

        var allok = true;

        // Der Schlüssel zuerst; den Eintrag selbst benennt der ItemAdd-Kopf der Liste
        allok &= FragmentRecord.Append(stream, depth, ViewItemFragmentType.KeyName, KeyName);
        allok &= FragmentRecord.Append(stream, depth, ViewItemFragmentType.Permanent, Permanent);
        allok &= FragmentRecord.Append(stream, depth, ViewItemFragmentType.FontHorizontal, Horizontal);

        return allok;
    }

    /// <summary>
    /// Verständlicher Name eines Empfänger-Typs im eigenen Zahlraum; unbekannte
    /// Werte liefern die Zahl.
    /// </summary>
    public static string GetNameOf(ReadOnlySpan<FragmentRecord> path) => ((ViewItemFragmentType)path[^1].LeafType).ToString();

    /// <summary>
    /// Verarbeitet den Block des Ansichts-Eintrags: Permanent immer, FontHorizontal nur wenn gesetzt.
    /// </summary>
    public bool DeserializeThis(Stream stream, FragmentRecord record) {
        switch ((ViewItemFragmentType)record.LeafType) {
            case ViewItemFragmentType.KeyName:
                // Schlüssel steckt im Objekt; die Empfänger-Fabrik hat ihn übernommen
                break;

            case ViewItemFragmentType.Permanent:
                Permanent = record.BoolContent;
                break;

            case ViewItemFragmentType.FontHorizontal:
                Horizontal = record.BoolContent;
                break;

            default:
                // Unbekannter Blatt-Typ — Satz überspringen
                break;
        }

        return true;
    }

    /// <summary>
    /// Übernimmt die Ansichts-Eigenschaften; die Setter melden die Änderungen selbst.
    /// Der Schlüssel bleibt unverändert, da er den Eintrag identifiziert.
    /// </summary>
    public string Update(IFragmentStoreable source, string comment) {
        if (IsDisposed) { return "Eintrag ist verworfen"; }
        if (source is not ColumnViewItem sourceViewItem) { return "Quelltyp ungültig"; }

        Permanent = sourceViewItem.Permanent;
        Horizontal = sourceViewItem.Horizontal;
        return string.Empty;
    }

    /// <summary>
    /// Löst das FragmentChanged-Event mit den fertigen Argumenten aus; nach dem
    /// Verwerfen oder während einer Unterdrückung wird nicht versendet.
    /// </summary>
    public void OnFragmentChanged(FragmentChangedEventArgs e) {
        if (IsDisposed || EventSuppressor.IsSuppressed) { return; }

        FragmentChanged?.Invoke(this, e);
    }

    #endregion
}