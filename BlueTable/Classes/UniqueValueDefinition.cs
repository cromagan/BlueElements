// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.Collections.ObjectModel;
using System.IO;
using System.Threading;

namespace BlueTable.Classes;

public sealed class UniqueValueDefinition : IEditable, IHasTable, IEquatable<UniqueValueDefinition>, IComparable, IReadableTextWithKey, IErrorCheckable, IFragmentStoreable, IDisposableExtended {

    #region Fields

    private readonly List<ColumnItem> _columns = [];

    /// <summary>
    /// 1 = Objekt verworfen; Interlocked-gesichert, damit Dispose nur einmal läuft.
    /// </summary>
    private int _isDisposedFlag;

    #endregion

    #region Constructors

    /// <summary>
    /// Erzeugt die Definition mit einem frischen festen Schlüssel.
    /// </summary>
    public UniqueValueDefinition(Table table, List<ColumnItem> columns) : this(table, GetUniqueKey(), columns) { }

    /// <summary>
    /// Erzeugt die Definition unter dem mitgegebenen festen Schlüssel; das Einlesen
    /// adoptiert damit den Schlüssel des Namens-Satzes.
    /// </summary>
    public UniqueValueDefinition(Table table, string keyName, List<ColumnItem> columns) {
        Table = table;
        KeyName = keyName;
        foreach (var thisColumn in columns) {
            if (thisColumn is { IsDisposed: false }) { _columns.Add(thisColumn); }
        }
        SortColumnsBySaveOrder();
    }

    #endregion

    #region Properties

    public string CaptionForEditor => "Unique-Wert-Definition";

    public ReadOnlyCollection<ColumnItem> KeyColumns => _columns.AsReadOnly();

    /// <summary>
    /// Fester Schlüssel der Definition; er wird nie abgeleitet und nie geändert.
    /// </summary>
    public string KeyName { get; }

    public string QuickInfo => string.Empty;
    public Table Table { get; }

    #endregion

    #region Methods

    public bool Equals(UniqueValueDefinition? other) {
        if (other is null) { return false; }
        return string.Equals(KeyName, other.KeyName, StringComparison.OrdinalIgnoreCase);
    }

    public override bool Equals(object? obj) => Equals(obj as UniqueValueDefinition);

    /// <summary>
    /// Sortiert Definitionen nebenwirkungsfrei nach Schlüssel.
    /// </summary>
    public int CompareTo(object? obj) {
        if (obj is UniqueValueDefinition other) {
            return string.Compare(KeyName, other.KeyName, StringComparison.OrdinalIgnoreCase);
        }

        return 0;
    }

    public string ErrorReason() {
        if (Table is not { IsDisposed: false }) { return "Tabelle verworfen"; }
        if (_columns.Count == 0) { return "Mindestens eine Spalte muss ausgewählt sein."; }

        var linkedColumns = _columns.Where(c => c.RelationType != RelationType.None).ToList();
        if (linkedColumns.Count > 0) {
            return "Verlinkte Spalten können nicht in einer Unique-Definition sein: " + string.Join(", ", linkedColumns.Select(c => c.KeyName));
        }

        return string.Empty;
    }

    // GetHashCode MUSS zu Equals passen: Equals vergleicht KeyName mit
    // OrdinalIgnoreCase, also muss der Hash auf der gleichen Normierung basieren.
    // Sonst kaputte Objekte in HashSet/Dictionary (CS0659).
    public override int GetHashCode() => KeyName.GetHashCode(StringComparison.OrdinalIgnoreCase);

    string IEditable.IsNowEditable() {
        if (Table is not { IsDisposed: false } tb) { return "Tabelle verworfen."; }
        return tb.IsValueEditable(string.Empty);
    }

    public string ReadableText() => _columns.Count == 0 ? "(leer)" : string.Join(";", _columns.Select(x => x.Caption));

    public void Repair() {
        if (_columns.Count == 0) { return; }
        if (Table is not { IsDisposed: false } tb) { return; }
        if (!string.IsNullOrEmpty(tb.IsValueEditable(string.Empty))) { return; }

        _columns.RemoveAll(c => c is not { IsDisposed: false });

        var repaired = ColumnCollection.ColumnsIncludingChunk(tb, _columns);
        _columns.Clear();
        _columns.AddRange(repaired);

        // Muss hier gemacht werden!
        // Bei den Spaltenprüfungen hat man nur noch die Möglichkeit, die Verlinkung zu löschen.
        _columns.RemoveAll(c => c is not { IsDisposed: false } || c.RelationType != RelationType.None);

        SortColumnsBySaveOrder();
    }

    public QuickImage? SymbolForReadableText() => QuickImage.Get(ImageCode.Schloss, 16);

    /// <summary>
    /// Übernimmt die Spalten der Quelle und journalt die Änderung als Spalten-Blatt;
    /// der eigene Schlüssel bleibt fest, Aufnahme und Entfernung meldet die Sammlung.
    /// </summary>
    public string Update(IFragmentStoreable source, string comment) {
        if (source is not UniqueValueDefinition sourceDefinition) { return "Quelltyp ungültig"; }

        List<string> alteSpalten = ColumnKeys();

        _columns.Clear();
        _columns.AddRange(sourceDefinition._columns);
        SortColumnsBySaveOrder();

        // Blatt nur bei tatsächlicher Änderung; identische Spalten wären ein redundanter Journalsatz.
        if (!alteSpalten.SequenceEqual(ColumnKeys(), StringComparer.OrdinalIgnoreCase)) {
            OnFragmentChanged(new FragmentChangedEventArgs(this, UniqueFragmentType.Columns, ColumnKeys(), comment));
        }

        return string.Empty;
    }

    /// <summary>
    /// Die Schlüssel der Definitionsspalten als ListSet-Inhalt (SerializeCore und Journal-Blatt).
    /// </summary>
    private List<string> ColumnKeys() {
        List<string> keys = [];
        foreach (var c in KeyColumns) { keys.Add(c.KeyName); }

        return keys;
    }

    /// <summary>
    /// Sortiert die Spalten in der Reihenfolge, in der sie auch gespeichert werden
    /// (FIRST, Unique, Überschrift, Farbe; Systemspalten zuletzt). Siehe ColumnCollection.ViewZeroOrder.
    /// </summary>
    private void SortColumnsBySaveOrder() {
        if (Table is not { IsDisposed: false }) { return; }

        List<ColumnItem> saveOrder = [.. Table.Column.ViewZeroOrder];
        if (saveOrder.Count == 0) { return; }

        _columns.Sort((a, b) => saveOrder.IndexOf(a).CompareTo(saveOrder.IndexOf(b)));
    }

    #region IFragmentStoreable

    /// <summary>
    /// Empfänger-Typen der Unique-Wert-Definition im binären Fragment-Format.
    /// Nur der Definition selbst bekannt.
    /// </summary>
    private enum UniqueFragmentType : byte {

        /// <summary>
        /// Spalten der Definition; Content = ColumnKeys als ListSet.
        /// </summary>
        Columns = 1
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
    /// Eine Unique-Wert-Definition hat keine Sub-Items.
    /// </summary>
    public bool SerializeCore(Stream stream, int depth) {
        if (KeyColumns.Count == 0) { return true; }

        return FragmentRecord.Append(stream, depth, UniqueFragmentType.Columns, ColumnKeys());
    }

    /// <summary>
    /// Verständlicher Name eines Empfänger-Typs im eigenen Zahlraum; unbekannte
    /// Werte liefern die Zahl.
    /// </summary>
    public static string GetNameOf(ReadOnlySpan<FragmentRecord> path) => ((UniqueFragmentType)path[^1].LeafType).ToString();

    /// <summary>
    /// Verarbeitet den Definitions-Block; der Content der Spalten enthält die
    /// ColumnKeys als ListSet-Einträge. Der eigene Schlüssel bleibt fest — er kommt
    /// aus dem Namens-Satz und wird nicht aus den Spalten abgeleitet.
    /// </summary>
    public bool DeserializeThis(Stream stream, FragmentRecord record) {
        switch ((UniqueFragmentType)record.LeafType) {
            case UniqueFragmentType.Columns:
                // Erst leeren: Ein wiederverwendetes Objekt bleibt damit beim
                // Wieder-Einspielen des Blocks idempotent.
                _columns.Clear();

                foreach (var thisc in record.ListContent) {
                    if (Table.Column[thisc] is { } c) { _columns.Add(c); }
                }

                SortColumnsBySaveOrder();
                break;

            default:
                // Unbekannter Blatt-Typ — Satz überspringen
                break;
        }

        return true;
    }

    /// <summary>
    /// Löst das FragmentChanged-Event mit den fertigen Argumenten aus (Pendant zu PropertyChanged); während einer Unterdrückung ist die Methode eine No-Op.
    /// </summary>
    public void OnFragmentChanged(FragmentChangedEventArgs e) {
        if (EventSuppressor.IsSuppressed) { return; }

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

        OnDisposed();
        Disposed = null;
    }

    private void OnDisposed() => Disposed?.Invoke(this, System.EventArgs.Empty);

    #endregion

    #endregion
}