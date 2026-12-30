// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.Collections;
using System.Collections.ObjectModel;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace BlueBasics.Classes;

/// <summary>
/// Verwaltet Items unter ihrem KeyName und meldet Änderungen über Ereignisse und Journal-Sätze.
/// Zugriffe auf die Schlüsselablage sind synchronisiert. Durchläufe verwenden Momentaufnahmen der Referenzen.
/// </summary>
/// <remarks>
/// Die gemeinsamen Fragmenttypen ab 200 speichern den Item-Typ und adressieren Einträge über ihren Schlüssel.
/// Unbekannte Sätze werden übersprungen. Benutzer, Zeitpunkt und Kommentar bleiben beim Nachspielen erhalten.
/// Ableitungen bestimmen die Erzeugung, Verdrahtung, Reihenfolge und Lebensdauer ihrer Items.
/// </remarks>
public abstract class KeyedItemCollection<TItem> : IEnumerable<TItem>, IFragmentStoreable, IDisposableExtended where TItem : class, IHasKeyName, IFragmentStoreable, IDisposableExtended {

    #region Fields

    /// <summary>
    /// Verhindert mehrfaches Verwerfen der Sammlung.
    /// </summary>
    private volatile int _isDisposedFlag;

    private readonly Dictionary<string, TItem> _items;
    private ReadOnlyCollection<TItem>? _snapshot;
    private readonly StringComparer _keyComparer;

    // Schützt die Schlüsselablage. Ereignisse und Aufrufe von Ableitungen bleiben außerhalb der Sperre.
    private readonly Lock _mutationLock = new();

    #endregion

    #region Constructors

    /// <summary>
    /// Erstellt eine leere Sammlung mit dem festgelegten Schlüsselvergleich.
    /// </summary>
    protected KeyedItemCollection() {
        _keyComparer = CaseSensitive ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;
        _items = new(7, _keyComparer);
    }

    /// <summary>
    /// Kopiert nur die Schlüsselablage. Besitzer und Ereignisse bleiben bei der Quelle.
    /// </summary>
    protected KeyedItemCollection(KeyedItemCollection<TItem> source, int additionalCapacity) {
        _keyComparer = source._keyComparer;
        lock (source._mutationLock) {
            _items = new(source._items, _keyComparer);
        }
        _items.EnsureCapacity(_items.Count + additionalCapacity);
    }

    /// <summary>
    /// Übernimmt die Items (gleichnamige Doppel werden verworfen).
    /// </summary>
    protected KeyedItemCollection(IEnumerable<TItem> items) : this() {
        AddRange(items);
    }

    #endregion

    #region Abstract

    /// <summary>
    /// Erzeugt ein neues Item zum Schlüssel und Typ („KeyName|TypeName“); null, wenn
    /// die Ableitung den Typ nicht kennt. Die Aufnahme macht die Basis (GetOrCreate).
    /// </summary>
    protected abstract TItem? Create(string keyName, string typeName);

    #endregion

    #region Properties

    /// <summary>
    /// Anzahl der enthaltenen Items.
    /// </summary>
    public virtual int Count {
        get {
            lock (_mutationLock) { return _items.Count; }
        }
    }

    /// <summary>
    /// True, wenn die Sammlung verworfen wurde; schaltet den FragmentChanged-Versand ab und schützt alle schreibenden Calls.
    /// </summary>
    public bool IsDisposed => _isDisposedFlag == 1;

    /// <summary>
    /// Zähler der aktiven Event-Unterdrückungen; über die Register-Verdrahtung erbt das Item die Unterdrückungen seiner Sammlung.
    /// </summary>
    public EventSuppressCounter EventSuppressor { get; } = new();

    /// <summary>
    /// Legt bei der Erstellung fest, ob die Groß- und Kleinschreibung der Schlüssel zählt.
    /// </summary>
    protected virtual bool CaseSensitive => false;

    /// <summary>
    /// True, wenn die Sammlung einsatzbereit ist; sonst verweigern GetByKey, Add, Remove,
    /// ChangeKey und Update den Dienst. Ableitungen mit Besitzer prüfen hier den Besitzer.
    /// </summary>
    protected virtual bool IsUsable => true;

    /// <summary>
    /// Eigene Reihenfolge für Durchläufe, Positionszugriffe und Speicherung oder null.
    /// Ableitungen verwalten ihre Listen und melden Änderungen der Reihenfolge ans Journal.
    /// </summary>
    public virtual IReadOnlyList<TItem>? Order {
        get => null;
        set { }
    }

    #endregion

    #region Indexers

    /// <summary>
    /// Liefert das aktive Item zum KeyName oder null.
    /// </summary>
    public TItem? this[string keyName] => GetByKey(keyName);

    /// <summary>
    /// Liefert das Item an der Position der eigenen Reihenfolge (Order) oder null;
    /// außerhalb des Bereichs null. Ohne eigene Reihenfolge ist der Zugriff ein
    /// Programmierfehler und wird über Develop gemeldet.
    /// </summary>
    public TItem? this[int index] {
        get {
            if (Order is not { } order) {
                Develop.DebugPrint_RoutineMussUeberschriebenWerden(true);
                return null;
            }

            return index >= 0 && index < order.Count ? order[index] : null;
        }
    }

    #endregion

    #region Lookup

    /// <summary>
    /// Liefert eine flache Kopie in Ablagereihenfolge.
    /// </summary>
    protected List<TItem> Items() {
        lock (_mutationLock) { return new(_items.Values); }
    }

    public void EnsureCapacity(int capacity) {
        lock (_mutationLock) {
            if (!IsDisposed) { _items.EnsureCapacity(capacity); }
        }
    }

    /// <summary>
    /// Liefert die Schlüssel in Eigenreihenfolge oder in der Reihenfolge der Ablage.
    /// </summary>
    protected List<string> Keys() {
        if (Order is { } order) {
            var keys = new List<string>(order.Count);
            foreach (var item in order) { keys.Add(item.KeyName); }
            return keys;
        }

        lock (_mutationLock) { return new(_items.Keys); }
    }

    /// <summary>
    /// Liefert den gespeicherten Eintrag unabhängig von seinem Zustand und von virtuellen Einträgen.
    /// </summary>
    private TItem? StoredItem(string keyName) {
        lock (_mutationLock) { return _items.TryGetValue(keyName, out var item) ? item : null; }
    }

    /// <summary>
    /// Entfernt nur die erwartete Instanz, wenn auch ein zu erhaltender Eintrag noch unverändert ist.
    /// </summary>
    protected virtual bool RemoveStoredItem(string keyName, TItem expected, int? version, (TItem Item, int Version)? keep) {
        bool IsCurrent(string key, TItem item, int? checkVersion) =>
            _items.TryGetValue(key, out var current) && ReferenceEquals(current, item) &&
            (!checkVersion.HasValue || !item.IsDisposed && item is IHasVersion tracked && tracked.Version == checkVersion);

        lock (_mutationLock) {
            if (IsDisposed || !IsCurrent(keyName, expected, version)) { return false; }
            if (keep is { } other && !IsCurrent(other.Item.KeyName, other.Item, other.Version)) { return false; }
            _snapshot = null;
            return _items.Remove(keyName);
        }
    }

    /// <summary>
    /// True, wenn ein Item unter dem KeyName abgelegt ist.
    /// </summary>
    public bool Contains(string keyName) => GetByKey(keyName) is not null;

    /// <summary>
    /// True, wenn genau diese Instanz in der Ablage liegt.
    /// </summary>
    public bool Contains(TItem item) => item is not null && ReferenceEquals(StoredItem(item.KeyName), item);

    /// <summary>
    /// Liefert die Position des Items in der Reihenfolge der Sammlung; -1, wenn es fehlt.
    /// </summary>
    public virtual int IndexOf(TItem? item) {
        if (item is null) { return -1; }

        var items = Snapshot(useOrder: true);
        for (var i = 0; i < items.Count; i++) {
            if (ReferenceEquals(items[i], item)) { return i; }
        }

        return -1;
    }

    #endregion

    #region Events

    /// <summary>
    /// Bubbling-Event für Fragment-Änderungen (Pendant zu PropertyChanged).
    /// </summary>
    public event EventHandler<FragmentChangedEventArgs>? FragmentChanged;

    /// <summary>
    /// Wird beim Verwerfen ausgelöst; IsDisposed ist zu diesem Zeitpunkt bereits true.
    /// </summary>
    public event EventHandler? Disposed;

    /// <summary>
    /// Wird nach einer erfolgreichen Aufnahme ausgelöst; das Item liegt bereits in der Ablage.
    /// </summary>
    public event EventHandler<TItem>? ItemAdded;

    /// <summary>
    /// Wird vor einer Entfernung ausgelöst; das Item liegt noch in der Ablage und
    /// die Entfernung kann in der Ablage noch fehlschlagen.
    /// </summary>
    public event EventHandler<TItem>? ItemRemoving;

    /// <summary>
    /// Wird nach einer erfolgreichen Entfernung ausgelöst; das Item liegt nicht mehr in der Ablage.
    /// </summary>
    public event EventHandler<TItem>? ItemRemoved;

    #endregion

    #region Dispose

    /// <summary>
    /// Verwirft die Sammlung: Ablage leeren, alle Items verwerfen, Events lösen. Mehrfachaufrufe sind wirkungslos.
    /// </summary>
    public void Dispose() {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Leert die rein verwaltete Ablage einmalig. Nur Dispose(true) löst Ereignisse und verwirft eigene Items.
    /// </summary>
    protected virtual void Dispose(bool disposing) {
        if (Interlocked.CompareExchange(ref _isDisposedFlag, 1, 0) != 0) { return; }

        OnDisposing(disposing);

        List<TItem>? items = null;
        lock (_mutationLock) {
            if (disposing) { items = new(_items.Values); }
            _items.Clear();
            _snapshot = null;
        }

        if (items is not null) {
            OnDisposed();
            Disposed = null;
            FragmentChanged = null;
            ItemAdded = null;
            ItemRemoving = null;
            ItemRemoved = null;

            if (items.Count == 0) { return; }

            // Vor dem Verwerfen Rückmeldungen abmelden und fremde Items ausnehmen.
            EventHandler handler = Item_Disposed;
            for (var i = items.Count - 1; i >= 0; i--) {
                var item = items[i];
                item.Disposed -= handler;
                if (item is IKeyedCollectionItem<TItem> { Collection: { } owner } && owner != this) {
                    items.RemoveAt(i);
                }
            }

            if (items.Count < 128) {
                foreach (var item in items) { item.Dispose(); }
            } else {
                Parallel.ForEach(items, DisposeItem);
            }

            static void DisposeItem(TItem item) => item.Dispose();

        }
    }

    /// <summary>
    /// Vor dem Räumen: Ableitungen lösen hier ihre Besitzer-Referenzen und eigene Events.
    /// </summary>
    protected virtual void OnDisposing(bool disposing) { }

    /// <summary>
    /// Löst das Disposed-Event aus; IsDisposed ist zu diesem Zeitpunkt bereits true.
    /// </summary>
    private void OnDisposed() => Disposed?.Invoke(this, System.EventArgs.Empty);

    #endregion

    #region Methods

    /// <summary>
    /// Liefert einen Fehlergrund, wenn die Sammlung gerade nicht editierbar ist; sonst string.Empty
    /// (erfüllt IEditable der Ableitungen).
    /// </summary>
    public virtual string IsNowEditable() => IsDisposed ? "Sammlung ist verworfen" : string.Empty;

    /// <summary>
    /// Liefert das aktive Item zum Schlüssel oder null. Bereits verworfene Einträge werden ausgetragen.
    /// </summary>
    public virtual TItem? GetByKey(string? keyName) {
        if (IsDisposed || !IsUsable || string.IsNullOrEmpty(keyName)) { return null; }

        if (StoredItem(keyName) is not { } value) { return null; }
        if (!value.IsDisposed) { return value; }

        _ = RemoveStoredItem(keyName, value, null, null);
        return null;
    }

    public TItem? GetByKey(ReadOnlySpan<char> keyName) {
        if (IsDisposed || !IsUsable || keyName.IsEmpty) { return null; }

        TItem? item;
        lock (_mutationLock) {
            if (!_items.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(keyName, out item)) { return null; }
        }
        return item.IsDisposed ? null : item;
    }

    /// <summary>
    /// Liefert das Item zum Schlüssel und Typ („KeyName|TypeName“); fehlt es, erzeugt
    /// die Ableitung es per Create und nimmt die Basis es auf (Get-or-Create); null,
    /// wenn die Ableitung den Typ nicht kennt oder die Aufnahme scheitert
    /// (verworfen oder Doppel-Key) — der Satz fällt dann.
    /// Die Basis leitet daraus die Listen-Fabrik und das Journal-Add-Blatt ab.
    /// </summary>
    public TItem? GetOrCreateAndAdd(string keyName, string typeName, ChangeFlags reason, string comment) {
        if (GetByKey(keyName) is { } existing) { return existing; }

        if (Create(keyName, typeName) is not { } item) { return null; }

        return Add(item, reason, comment).IsSuccessful ? item : null;
    }

    /// <summary>
    /// Liefert eine nach Schlüssel sortierte Kopie der Items.
    /// </summary>
    public virtual List<TItem> ToList() {
        var items = Order is { } order ? new List<TItem>(order) : Items();
        items.Sort(CompareKeys);
        return items;
    }

    protected int CompareKeys(TItem left, TItem right) => _keyComparer.Compare(left.KeyName, right.KeyName);

    /// <summary>
    /// Durchläuft eine Momentaufnahme in Eigenreihenfolge oder in der Reihenfolge der Ablage.
    /// </summary>
    public virtual IEnumerator<TItem> GetEnumerator() => Snapshot(useOrder: true).GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>
    /// Kopiert auf Wunsch die eigene Reihenfolge, sofern vorhanden.
    /// Andernfalls bleibt die Momentaufnahme der Ablage bis zur nächsten Änderung im Cache.
    /// </summary>
    protected IReadOnlyList<TItem> Snapshot(bool useOrder) {
        if (useOrder && Order is { } order) { return [.. order]; }

        lock (_mutationLock) {
            return _snapshot ??= _items.Count == 0 ? ReadOnlyCollection<TItem>.Empty : Array.AsReadOnly(_items.Values.ToArray());
        }
    }

    /// <summary>
    /// Nimmt ein Item unter seinem KeyName auf; die Aufnahme meldet OnItemAdded
    /// und erzeugt den Journal-Satz (Benutzer-Befehl). Lade- und Replay-Pfade nutzen
    /// die Variante mit ChangeFlags.None.
    /// </summary>
    public OperationResult Add(TItem? item) => Add(item, ChangeFlags.UserCommand, "Element aufgenommen");

    /// <summary>
    /// Nimmt ein Item unter seinem KeyName auf; die Aufnahme meldet OnItemAdded.
    /// Mit ChangeFlags.UserCommand erzeugt die Aufnahme den Journal-Satz und feuert FragmentChanged,
    /// mit ChangeFlags.None läuft sie still (Laden, Zusammenführen, Bulk).
    /// </summary>
    public OperationResult Add(TItem? item, ChangeFlags reason) => Add(item, reason, "Element aufgenommen");

    /// <summary>
    /// Nimmt ein Item unter seinem KeyName auf; der Kommentar geht in den
    /// Meta-Stempel des Journal-Satzes ein (WO/WARUM die Aufnahme geschah).
    /// </summary>
    public virtual OperationResult Add(TItem? item, ChangeFlags reason, string comment) {
        if (IsDisposed) { return OperationResult.Failed("Sammlung ist verworfen"); }
        if (!IsUsable) { return OperationResult.Failed("Sammlung ist ungültig"); }
        if (item is null) { return OperationResult.Failed("Kein Item angegeben"); }
        if (item.KeyName is not { Length: > 0 } keyName) { return OperationResult.Failed("Item ohne Schlüssel"); }

        lock (_mutationLock) {
            if (IsDisposed) { return OperationResult.Failed("Sammlung ist verworfen"); }
            if (!_items.TryAdd(keyName, item)) { return OperationResult.Failed($"Schlüssel '{keyName}' ist bereits belegt"); }
            _snapshot = null;
        }

        OnItemAdded(item, reason, comment);
        return OperationResult.Success;
    }

    /// <summary>
    /// Nimmt mehrere Items auf; Dubletten und Fehlerhafte werden übersprungen.
    /// </summary>
    public OperationResult AddRange(IEnumerable<TItem> items) => AddRange(items, ChangeFlags.UserCommand, "Element aufgenommen");

    /// <summary>
    /// Nimmt mehrere Items auf; der Kommentar geht in den Meta-Stempel der
    /// Journal-Sätze ein. Fehlerhafte Aufnahmen werden übersprungen; die Meldung
    /// des ersten Fehlers geht in das Ergebnis ein.
    /// </summary>
    public OperationResult AddRange(IEnumerable<TItem> items, ChangeFlags reason, string comment) {
        if (IsDisposed) { return OperationResult.Failed("Sammlung ist verworfen"); }

        var failedReason = string.Empty;

        foreach (var item in items) {
            var result = Add(item, reason, comment);

            if (result.IsFailed && failedReason is { Length: 0 }) { failedReason = result.FailedReason; }
        }

        return failedReason is { Length: > 0 } ? OperationResult.Failed(failedReason) : OperationResult.Success;
    }

    /// <summary>
    /// Entfernt das Item zum KeyName; die Entfernung meldet OnItemRemoved
    /// und erzeugt den Journal-Satz (Benutzer-Befehl). Lade- und Replay-Pfade
    /// nutzen die Variante mit ChangeFlags.None.
    /// </summary>
    public OperationResult Remove(string keyName) => Remove(keyName, ChangeFlags.UserCommand, "Element entfernt");

    /// <summary>
    /// Entfernt das zum Schlüssel gefundene Item, sofern es noch dasselbe ist.
    /// </summary>
    public virtual OperationResult Remove(string keyName, ChangeFlags reason, string comment) => Remove(keyName, null, reason, comment, null, null);

    protected OperationResult Remove(string keyName, TItem? expected, ChangeFlags reason, string comment, Func<TItem, string>? check, (TItem Item, int Version)? keep) {
        if (IsDisposed) { return OperationResult.Failed("Sammlung ist verworfen"); }
        if (!IsUsable) { return OperationResult.Failed("Sammlung ist ungültig"); }
        if (string.IsNullOrEmpty(keyName)) { return OperationResult.Failed("Kein Schlüssel angegeben"); }

        if (StoredItem(keyName) is not { } item || expected is not null && !ReferenceEquals(expected, item)) {
            return OperationResult.Failed($"Schlüssel '{keyName}' nicht gefunden");
        }

        var version = item is IHasVersion tracked && !item.IsDisposed && reason.HasFlag(ChangeFlags.UserCommand) && !EventSuppressor.IsSuppressed
            ? tracked.Version : (int?)null;
        if (OnItemRemoving(item, reason) is { Length: > 0 } veto) { return OperationResult.Failed(veto); }
        if (check?.Invoke(item) is { Length: > 0 } conflict) { return OperationResult.Failed(conflict); }

        if (!RemoveStoredItem(keyName, item, version, keep)) { return OperationResult.Failed($"Entfernen von '{keyName}' fehlgeschlagen"); }

        OnItemRemoved(item, reason, comment);
        return OperationResult.Success;
    }

    /// <summary>
    /// Entfernt das Item unter seinem KeyName; die Entfernung meldet OnItemRemoved
    /// und erzeugt den Journal-Satz (Benutzer-Befehl).
    /// </summary>
    public virtual OperationResult Remove(TItem? item) => Remove(item, ChangeFlags.UserCommand, "Element entfernt");

    /// <summary>
    /// Entfernt das Item unter seinem KeyName; die Entfernung meldet OnItemRemoved.
    /// Mit ChangeFlags.None läuft sie still (Laden, Bulk).
    /// </summary>
    public OperationResult Remove(TItem? item, ChangeFlags reason) => Remove(item, reason, "Element entfernt");

    /// <summary>
    /// Entfernt das Item unter seinem KeyName; der Kommentar geht in den Meta-Stempel
    /// des Journal-Satzes ein (WO/WARUM die Entfernung geschah).
    /// </summary>
    public OperationResult Remove(TItem? item, ChangeFlags reason, string comment) => item is not null ? Remove(item.KeyName, item, reason, comment, null, null) : OperationResult.Failed("Kein Item angegeben");

    /// <summary>
    /// Entfernt das Item als Benutzer-Befehl; der Kommentar geht in den Meta-Stempel
    /// des Journal-Satzes ein. Fehlende oder verworfene Items liefern 'false'.
    /// </summary>
    public OperationResult Remove(TItem? item, string comment) {
        if (item is not { IsDisposed: false } i) { return OperationResult.SuccessFalse; }
        return Remove(i, ChangeFlags.UserCommand, comment);
    }

    /// <summary>
    /// Entfernt mehrere Items als Benutzer-Befehl; der Kommentar geht in die
    /// Meta-Stempel der Journal-Sätze ein. Doppelte Items werden nur einmal entfernt;
    /// true bedeutet, dass mindestens ein Item entfernt wurde.
    /// </summary>
    public OperationResult RemoveRange(ICollection<TItem>? items, string comment) {
        if (items is null || items.Count == 0) { return OperationResult.SuccessFalse; }

        var did = false;

        foreach (var item in items.Distinct()) {
            var result = Remove(item, comment);
            if (result.IsFailed) { return result; }

            did = did || result.ValueTrue;
        }

        return new OperationResult(did);
    }

    /// <summary>
    /// Entfernt mehrere Items (Schlüssel); der Kommentar geht in den Meta-Stempel
    /// der Journal-Sätze ein. Fehlende Schlüssel und Fehlschläge werden übersprungen;
    /// die Meldung des ersten Fehlers geht in das Ergebnis ein.
    /// </summary>
    public OperationResult RemoveRange(IEnumerable<string> keyNames, ChangeFlags reason, string comment) {
        if (keyNames is null) { return OperationResult.Failed("Keine Schlüssel angegeben"); }
        if (IsDisposed) { return OperationResult.Failed("Sammlung ist verworfen"); }

        var failedReason = string.Empty;

        foreach (var keyName in keyNames) {
            var result = Remove(keyName, reason, comment);

            if (result.IsFailed && failedReason is { Length: 0 }) { failedReason = result.FailedReason; }
        }

        return failedReason is { Length: > 0 } ? OperationResult.Failed(failedReason) : OperationResult.Success;
    }

    /// <summary>
    /// Entfernt mehrere Items; der Kommentar geht in den Meta-Stempel
    /// der Journal-Sätze ein. Fehlschläge werden übersprungen; die Meldung
    /// des ersten Fehlers geht in das Ergebnis ein.
    /// </summary>
    public OperationResult RemoveRange(IEnumerable<TItem?> items, ChangeFlags reason, string comment) {
        if (items is null) { return OperationResult.Failed("Keine Items angegeben"); }
        if (IsDisposed) { return OperationResult.Failed("Sammlung ist verworfen"); }

        var failedReason = string.Empty;

        foreach (var item in items) {
            var result = Remove(item, reason, comment);

            if (result.IsFailed && failedReason is { Length: 0 }) { failedReason = result.FailedReason; }
        }

        return failedReason is { Length: > 0 } ? OperationResult.Failed(failedReason) : OperationResult.Success;
    }

    /// <summary>
    /// Entfernt alle Items als Benutzer-Befehl; der Kommentar geht in die
    /// Meta-Stempel der Journal-Sätze ein.
    /// </summary>
    public OperationResult Clear(string comment) => Clear(ChangeFlags.UserCommand, comment);

    /// <summary>
    /// Entfernt alle Items; der Kommentar geht in den Meta-Stempel der Journal-Sätze ein.
    /// Fehlschläge werden übersprungen; die Meldung des ersten Fehlers geht in das Ergebnis ein.
    /// </summary>
    public virtual OperationResult Clear(ChangeFlags reason, string comment) {
        if (IsDisposed) { return OperationResult.Failed("Sammlung ist verworfen"); }

        var failedReason = string.Empty;

        foreach (var item in ToList()) {
            var result = Remove(item, reason, comment);

            if (result.IsFailed && failedReason is { Length: 0 }) { failedReason = result.FailedReason; }
        }

        return failedReason is { Length: > 0 } ? OperationResult.Failed(failedReason) : OperationResult.Success;
    }

    /// <summary>
    /// Verschiebt ein Element in den Einfüge-Slot <paramref name="newIndex"/> — vor den dort
    /// stehenden Eintrag, wie beim Spalten-Drag; ein Slot direkt hinter der eigenen Position
    /// ist ein No-Op. Ohne eigene Reihenfolge (Order) eine No-Op.
    /// </summary>
    public virtual void Move(int oldIndex, int newIndex) {
        if (Order is not List<TItem> order) { return; }
        if (oldIndex < 0 || newIndex < 0 || oldIndex >= order.Count) { return; }
        if (newIndex > order.Count) { newIndex = order.Count; }
        if (oldIndex == newIndex) { return; }

        List<TItem> neu = [.. order];
        var item = neu[oldIndex];
        neu.RemoveAt(oldIndex);
        if (newIndex > oldIndex) { newIndex--; }
        neu.Insert(newIndex, item);

        Order = neu;
    }

    /// <summary>
    /// Tauscht die Positionen zweier Elemente. Ohne eigene Reihenfolge
    /// (Order) eine No-Op.
    /// </summary>
    public virtual void Swap(int index1, int index2) {
        if (Order is not List<TItem> order) { return; }
        if (index1 < 0 || index2 < 0 || index1 >= order.Count || index2 >= order.Count) { return; }
        if (index1 == index2) { return; }
        List<TItem> neu = [.. order];
        (neu[index1], neu[index2]) = (neu[index2], neu[index1]);

        Order = neu;
    }

    /// <summary>
    /// Stellt ein abgelegtes Item an die Position in der Eigenreihenfolge (Order):
    /// ein noch nicht gelistetes Item wird eingefügt, ein gelistetes verschoben. Items
    /// außerhalb der Ablage bleiben unberührt; ohne eigene Reihenfolge eine No-Op.
    /// </summary>
    public virtual void InsertAt(TItem? item, int index) {
        if (item is null) { return; }
        if (Order is not List<TItem> order) { return; }
        if (!ReferenceEquals(GetByKey(item.KeyName), item)) { return; } // nur abgelegte Items

        index = Math.Max(0, Math.Min(index, order.Count));

        var aktuell = order.IndexOf(item);

        if (aktuell == index) { return; }

        List<TItem> neu = [.. order];
        if (aktuell >= 0) {
            neu.RemoveAt(aktuell);
            if (index > aktuell) { index--; }
        }

        neu.Insert(index, item);

        Order = neu;
    }

    /// <summary>
    /// Nimmt fehlende Items auf und übernimmt bei bestehenden Instanzen nur die Werte.
    /// </summary>
    public string UpdateChild(TItem sourceItem, ChangeFlags reason, string comment) {
        if (IsDisposed) { return "Sammlung ist verworfen"; }
        if (sourceItem.KeyName is not { Length: > 0 } keyName) { return "Item ohne Schlüssel"; }

        if (GetByKey(keyName) is not { IsDisposed: false } existing) {
            return Add(sourceItem, reason, comment).FailedReason;
        }

        if (ReferenceEquals(existing, sourceItem)) { return string.Empty; }

        return existing.Update(sourceItem, comment);
    }

    /// <summary>
    /// Gleicht die Sammlung ereignisstumm an die Quellsammlung an.
    /// </summary>
    public virtual string Update(IFragmentStoreable source, string comment) {
        if (IsDisposed) { return "Sammlung ist verworfen"; }
        if (!IsUsable) { return "Sammlung ist ungültig"; }
        if (source is not KeyedItemCollection<TItem> sourceCollection) { return "Quelltyp ungültig"; }
        if (sourceCollection.IsDisposed) { return "Quellsammlung ist verworfen"; }

        return Update(sourceCollection.ToList(), ChangeFlags.None, comment is { Length: > 0 } ? comment : "Update aus Quelle");
    }

    /// <summary>
    /// Gleicht Bestand, Werte, Typen und Reihenfolge an die aktiven Quell-Items an.
    /// Separat gespeicherte Chunk-Einträge bleiben erhalten, wenn sie in der Quelle fehlen.
    /// </summary>
    public string Update(IEnumerable<TItem> sourceItems, ChangeFlags reason, string comment) {
        if (IsDisposed) { return "Sammlung ist verworfen"; }
        if (!IsUsable) { return "Sammlung ist ungültig"; }

        // Ereignisstumme Übernahme (Laden, Zusammenführen, Undo-Nachspiel): Ein Echo der
        // übernommenen Inhalte wäre ein falscher Journal-Eintrag.
        var stumm = reason == ChangeFlags.None;
        if (stumm) { EventSuppressor.Suppress(); }

        try {
            _ = sourceItems.TryGetNonEnumeratedCount(out var count);
            var source = new List<TItem>(count);
            var keys = Keys();
            var sourceKeys = keys.Count == 0 ? null : new HashSet<string>(count, _keyComparer);
            foreach (var item in sourceItems) {
                if (item.IsDisposed) { continue; }
                if (item.KeyName is not { Length: > 0 } keyName) { return "Item ohne Schlüssel"; }
                source.Add(item);
                sourceKeys?.Add(keyName);
            }

            var obsolete = new List<TItem>();

            foreach (var keyName in keys) {
                if (sourceKeys?.Contains(keyName) == true) { continue; }

                // Parallel entfernte Einträge sind bereits erledigt.
                if (StoredItem(keyName) is not { } item) { continue; }

                // Der Kopf-Snapshot darf keine Einträge aus separat gespeicherten Chunks entfernen.
                if (item is IHasChunkValue hasChunkValue && hasChunkValue.ChunkId() is { Length: > 0 }) { continue; }

                if (RemoveObsolete(keyName, item, reason, comment, obsolete) is { Length: > 0 } error) { return error; }
            }

            foreach (var sourceItem in source) {
                if (GetByKey(sourceItem.KeyName) is not { } existing) {
                    // Bei inhaltsbasierten Schlüsseln stellt erst Update den endgültigen Schlüssel her.
                    if (GetOrCreateAndAdd(sourceItem.KeyName, sourceItem.TypeName, reason, comment) is not { } neu) { return $"Aufnahme von '{sourceItem.KeyName}' fehlgeschlagen"; }

                    if (neu.Update(sourceItem, comment) is { Length: > 0 } addFehler) { return addFehler; }
                    continue;
                }

                if (ReferenceEquals(existing, sourceItem)) { continue; }

                // Bei einem Typwechsel zuerst die unabhängige Kopie vorbereiten. Die Quelle bleibt in ihrer Sammlung.
                if (existing is ParseableItem bestehend && sourceItem is ParseableItem quelle
                    && !string.Equals(bestehend.MyClassId, quelle.MyClassId, StringComparison.Ordinal)) {
                    if (Create(sourceItem.KeyName, sourceItem.TypeName) is not { } kopie) { return $"Erstellen von '{sourceItem.KeyName}' fehlgeschlagen"; }
                    if (kopie.Update(sourceItem, comment) is { Length: > 0 } fehler) {
                        kopie.Dispose();
                        return fehler;
                    }

                    var wechsel = Remove(existing, reason, comment);
                    if (wechsel.IsFailed) {
                        kopie.Dispose();
                        return wechsel.FailedReason;
                    }

                    var neuAufnahme = Add(kopie, reason, comment);
                    if (neuAufnahme.IsFailed) {
                        kopie.Dispose();
                        if (!existing.IsDisposed && GetByKey(existing.KeyName) is null) { _ = Add(existing, reason, comment); }
                        return neuAufnahme.FailedReason;
                    }
                    if (!bestehend.IsDisposed) { bestehend.Dispose(); }
                    continue;
                }

                var error = UpdateChild(sourceItem, reason, comment);

                if (error is { Length: > 0 }) { return error; }
            }

            DisposeObsolete(obsolete);
            ReorderTo(source);

            return string.Empty;
        } finally {
            if (stumm) { EventSuppressor.Resume(); }
            OnUpdateCompleted(reason);
        }
    }

    /// <summary>
    /// Merkt nur selbst entfernte Instanzen zum Verwerfen vor. Ein Veto zählt, solange der Schlüssel belegt ist.
    /// </summary>
    private string RemoveObsolete(string keyName, TItem item, ChangeFlags reason, string comment, List<TItem> obsolete) {
        var result = Remove(keyName, item, reason, comment, null, null);
        if (result.IsFailed) { return StoredItem(keyName) is null ? string.Empty : result.FailedReason; }

        if (!item.IsDisposed) { obsolete.Add(item); }
        return string.Empty;
    }

    /// <summary>
    /// Verwirft entfernte Items und überspringt erneut aufgenommene Instanzen.
    /// </summary>
    private void DisposeObsolete(List<TItem> obsolete) {
        foreach (var item in obsolete) {
            if (item.IsDisposed || item is IKeyedCollectionItem<TItem> { Collection: not null } || Contains(item)) { continue; }
            item.Dispose();
        }
    }

    /// <summary>
    /// Schließt die Aktualisierung auch bei Teilfehlern ab.
    /// </summary>
    protected virtual void OnUpdateCompleted(ChangeFlags reason) { }

    /// <summary>
    /// Bringt die eigene Reihenfolge (Order) in die Reihenfolge der Quelle; ohne eigene
    /// Reihenfolge eine No-Op.
    /// </summary>
    private void ReorderTo(List<TItem> source) {
        if (Order is not List<TItem> order) { return; }

        for (var ziel = 0; ziel < source.Count; ziel++) {
            if (GetByKey(source[ziel].KeyName) is not { } item || ziel < order.Count && ReferenceEquals(order[ziel], item)) { continue; }

            var aktuell = order.IndexOf(item);
            if (aktuell >= 0 && aktuell != ziel) { Move(aktuell, ziel); }
        }
    }

    /// <summary>
    /// Wechselt den normalisierten Schlüssel atomar und erhält bei einer Kollision den alten Eintrag.
    /// Gleiche oder fehlende Quellschlüssel bleiben ohne Wirkung. Das Item meldet die Änderung über sein Schlüsselfragment.
    /// </summary>
    public virtual string ChangeKey(string oldKey, string newKey) {
        oldKey = NormalizeKey(oldKey);
        newKey = NormalizeKey(newKey);

        if (_keyComparer.Equals(oldKey, newKey)) { return string.Empty; }
        if (IsDisposed || !IsUsable) { return "Sammlung ist verworfen"; }

        lock (_mutationLock) {
            if (IsDisposed || !_items.TryGetValue(oldKey, out var item)) { return string.Empty; }

            // Den alten Schlüssel erst freigeben, wenn der neue sicher belegt ist.
            if (!_items.TryAdd(newKey, item)) { return "Umbenennen fehlgeschlagen"; }
            _ = _items.Remove(oldKey);
            _snapshot = null;
            return string.Empty;
        }
    }

    /// <summary>
    /// Normiert einen Schlüssel für ChangeKey; Basis-Standard: unverändert. Ableitungen mit
    /// festen Schreibregeln normieren hier (z. B. Großschreibung).
    /// </summary>
    protected virtual string NormalizeKey(string key) => key;

    /// <summary>
    /// Repariert alle Items der Sammlung; die Items tragen die eigentliche Reparatur.
    /// Ableitungen überschreiben die Routine und rufen die Basis für den Bestand auf.
    /// </summary>
    public virtual void Repair() {
        foreach (var item in this) {
            item.Repair();
        }
    }

    /// <summary>
    /// Nach einer erfolgreichen Aufnahme: verdrahtet das Kind neu (RegisterItem) und registriert
    /// seine Verwerfungs-Verdrahtung, löst ItemAdded aus und meldet die Aufnahme als Journal-Blatt
    /// ItemAdd mit „KeyName|TypeName“ samt serialisiertem Item-Block ans Root — direkt unter dem
    /// eigenen Segment, ohne Nav-Satz. Der Journal-Satz und FragmentChanged entstehen
    /// nur bei ChangeFlags.UserCommand; der Kommentar geht in den Meta-Stempel des
    /// Undo-Eintrags ein. Die Cache-Pflege der Ableitungen läuft über den
    /// OnFragmentChanged-Override (vor dem base-Aufruf) bzw. OnUpdateCompleted.
    /// </summary>
    protected virtual void OnItemAdded(TItem item, ChangeFlags reason, string comment) {
        // Rück-Verdrahtung vor RegisterItem: Ableitungen (z. B. die Farbvergabe der
        // Formular-Elemente) lesen ParentPage und brauchen die Ablage bereits.
        if (item is IKeyedCollectionItem<TItem> keyed) { keyed.Collection = this; }

        RegisterItem(item, reason);

        item.Disposed += Item_Disposed;

        this.Reregister(item);

        ItemAdded?.Invoke(this, item);

        if (!reason.HasFlag(ChangeFlags.UserCommand)) { return; }

        // Das Journal benötigt den kompletten Item-Block, auch wenn seit der Aufnahme nichts geändert wurde.
        var block = EventSuppressor.IsSuppressed ? null : ContentBlockOf(item);
        OnFragmentChanged(new FragmentChangedEventArgs(FragmentTagType.ItemAdd, item, comment, block));
    }

    /// <summary>
    /// Liefert den vollständigen Item-Block für das Journal oder null bei einem Fehler.
    /// </summary>
    private static List<FragmentRecord>? ContentBlockOf(TItem item) {
        if (item is not { IsDisposed: false }) { return null; }

        try {
            using var ms = new MemoryStream();
            if (!item.SerializeCore(ms, 0)) { return null; }

            var bytes = ms.GetBuffer();
            var block = new List<FragmentRecord>();
            var pos = 0;
            while (pos < ms.Length) {
                if (!FragmentRecord.TryParse(bytes, pos, out var record, out pos, false) || record is null || pos > ms.Length) { return null; }
                block.Add(record);
            }

            return block;
        } catch {
            Develop.AbortAppIfStackOverflow();
            return null;
        }
    }

    /// <summary>
    /// Verdrahtet das Item nach der Aufnahme mit dem Besitzer (z. B. Parent, Kind-Events);
    /// die Collection-Rück-Verdrahtung des Items ist über seine get-only Collection
    /// fest und wird hier nicht angetastet. Überschreibungen rufen die Basis auf.
    /// </summary>
    protected virtual void RegisterItem(TItem item, ChangeFlags reason) { }

    /// <summary>
    /// Löst die Verdrahtung des Items (Gegenstück zu RegisterItem); die get-only
    /// Collection des Items bleibt unverändert.
    /// </summary>
    protected virtual void UnregisterItem(TItem item) { }

    /// <summary>
    /// True, wenn die Entfernung das Item verwirft; die Basis ruft item.Dispose() nach dem
    /// Journal-Versand auf. Ableitungen mit schweren Items schalten das ein.
    /// </summary>
    protected virtual bool DisposeOnRemove => false;

    /// <summary>
    /// Vor einer Entfernung: das Item liegt noch in der Ablage, die Entfernung kann
    /// in der Ablage noch fehlschlagen. Liefert die Routine einen Fehlergrund ungleich leer,
    /// wird die Entfernung abgebrochen. Die Basis löst hier das ItemRemoving-Event;
    /// Ableitungen ergänzen Vorab-Arbeit (z. B. Skripte, Zellen räumen).
    /// </summary>
    protected virtual string OnItemRemoving(TItem item, ChangeFlags reason) {
        ItemRemoving?.Invoke(this, item);
        return string.Empty;
    }

    /// <summary>
    /// Nach einer erfolgreichen Entfernung: löst die Verdrahtung (UnregisterItem und Unregister),
    /// löst ItemRemoved aus und meldet die Entfernung
    /// mit Navigationssatz (Nav-Schlüssel = KeyName des Items) und ItemRemove-Blatt
    /// ans Root. Journal-Satz und FragmentChanged entstehen nur bei ChangeFlags.UserCommand.
    /// Mit DisposeOnRemove verwirft die Basis das Item abschließend.
    /// </summary>
    protected virtual void OnItemRemoved(TItem item, ChangeFlags reason, string comment) {
        // Gegenstück zur Rück-Verdrahtung der Aufnahme.
        if (item is IKeyedCollectionItem<TItem> keyed && ReferenceEquals(keyed.Collection, this)) { keyed.Collection = null; }

        UnregisterItem(item);

        item.Disposed -= Item_Disposed;
        this.Unregister(item);

        ItemRemoved?.Invoke(this, item);

        if (reason.HasFlag(ChangeFlags.UserCommand)) {
            var e = new FragmentChangedEventArgs(this, FragmentTagType.ItemRemove, string.Empty, comment)
                .WithNavigation(FragmentTagType.ItemPath, item.KeyName);

            OnFragmentChanged(e);
        }

        if (DisposeOnRemove && item is { IsDisposed: false }) { item.Dispose(); }
    }

    /// <summary>
    /// Reagiert auf die Verwerfung eines Kinds: ruft OnItemDisposed und nimmt den
    /// Eintrag über die Standard-Entfernung (OnItemRemoving/OnItemRemoved) aus der Ablage.
    /// </summary>
    private void Item_Disposed(object? sender, System.EventArgs e) {
        if (sender is not TItem item) { return; }

        item.Disposed -= Item_Disposed;
        OnItemDisposed(item);
        _ = Remove(item, ChangeFlags.UserCommand, "Element entfernt");
    }

    /// <summary>
    /// Nach der Verwerfung eines Kinds, vor der Standard-Entfernung: Ableitungen
    /// mit eigener Buchhaltung (z. B. der Eigenreihenfolge Order) tragen das Item
    /// hier aus.
    /// </summary>
    protected virtual void OnItemDisposed(TItem item) { }

    /// <summary>
    /// Löst das FragmentChanged-Event mit den fertigen Argumenten aus (Pendant zu PropertyChanged); nach dem Verwerfen oder während einer Unterdrückung wird nicht mehr versendet.
    /// </summary>
    public virtual void OnFragmentChanged(FragmentChangedEventArgs e) {
        if (IsDisposed || EventSuppressor.IsSuppressed) { return; }

        FragmentChanged?.Invoke(this, e);
    }

    /// <summary>
    /// Zieht eine Selbstumbenennung des Kindes in der Ablage nach und reicht eine
    /// Item-Änderung mit eigenem Navigationssatz (ItemPath, Key des Kindes je
    /// Ereignis frisch gelesen) eine Ebene weiter — das Root erhält ihn
    /// unmittelbar vor dem Blatt-Satz.
    /// </summary>
    public virtual void ChildFragmentChanged(object? sender, FragmentChangedEventArgs e) {
        if (IsDisposed) { return; }

        // Selbst umbenannte Kinder nur nachziehen, wenn sie noch unter dem alten Schlüssel liegen.
        if (sender is TItem { IsDisposed: false } item && e.SourceKey != item.KeyName
            && ReferenceEquals(StoredItem(NormalizeKey(e.SourceKey)), item)) {
            _ = ChangeKey(e.SourceKey, item.KeyName);
        }

        // Den eigenen Navigationssatz vor dem Blatt ergänzen.
        OnFragmentChanged(e.WithNavigation(FragmentTagType.ItemPath, FragmentChangedEventArgs.SenderKey(sender)));
    }

    /// <summary>
    /// Schreibt die Items als Liste: ein ItemList-Satz (ListKeyObject), darunter je Item
    /// ein ItemAdd-Kopf („KeyName|TypeName“) und darunter der Item-Block. Reihenfolge =
    /// Eigenreihenfolge (Order), sonst alphabetisch.
    /// </summary>
    public virtual bool SerializeCore(Stream stream, int depth) {
        if (IsDisposed) { return true; }

        return FragmentRecord.Append(stream, depth, FragmentTagType.ItemList, Order is { } order ? [.. order] : ToList());
    }

    /// <summary>
    /// Verarbeitet die Listen- und Journal-Sätze der Sammlung: Nav-Sätze (Content =
    /// Schlüssel) wenden den Block eine Ebene tiefer granular auf den benannten
    /// Eintrag an, ItemList liest die ganze Liste; Add- und Remove-Blätter
    /// stammen aus Journal-Fragmenten, nie aus der Voll-Speicherung (das Add-Blatt
    /// trägt „KeyName|TypeName“); alles andere wird übersprungen.
    /// </summary>
    public virtual bool DeserializeThis(Stream stream, FragmentRecord record) {
        // Journal-Nav-Satz (Content = Schlüssel statt Liste): den Block eine Ebene
        // tiefer auf den benannten Eintrag anwenden. Leerer Key = Segmenteintritt
        // des Übergeordneten: die Folge-Sätze gehören dieser Ebene und werden
        // dort gelesen (Granular-Navs tragen den Item-Schlüssel).
        if (record.TagType == FragmentTagType.ItemPath && record.DataType == FragmentDataType.String) {
            // Das Einspielen läuft unterdrückt und feuert keine Ereignisse: Das Item
            // vorab am alten Schlüssel greifen und nach dem Block eine darin
            // vollzogene Umbenennung über ChangeKey (virtual → Ableitungen) nachziehen.
            var item = GetByKey(record.StringContent);
            var altKey = item?.KeyName;

            if (!Add(stream, record, item)) { return false; }

            if (item is { IsDisposed: false } && altKey is { Length: > 0 } alt
                && !_keyComparer.Equals(NormalizeKey(alt), NormalizeKey(item.KeyName))) {
                _ = ChangeKey(alt, item.KeyName);
            }

            return true;
        }

        // Die ganze Liste lesen und per Update angleichen: bestehende Instanzen
        // behalten ihre Identität, Überbleibsel werden entfernt. Die Liste stammt
        // aus einem Kopf-Stand und trägt nur Items ohne Chunk-Wert: Geladene
        // Chunk-Zeilen werden nicht weggeräumt (chunkBestandBehalten) — ihr Stand
        // liegt in den Chunk-Dateien, erst ItemListChunk räumt dort ab.
        if (record.TagType == FragmentTagType.ItemList) {
            if (FragmentStoreableExtension.DeserializeList<TItem>(stream, record.Depth, first => GetOrCreateAndAdd(first.KeyNameContent, first.TypeContent, ChangeFlags.None, string.Empty)) is not { } items) { return false; }

            var upFehler = Update(items, ChangeFlags.None, "Update aus Journal");

            if (upFehler is { Length: > 0 }) {
                Develop.Message(ErrorType.Error, this, ImageCode.Warnung, $"Liste nicht vollständig übernommen von {GetType().Name} ({record.ValueId}): {upFehler}");
                return false;
            }

            return true;
        }

        // Teil-Bestand eines Daten-Chunks: nur den Bestand des eigenen Chunks
        // angleichen; Items anderer Chunks bleiben unberührt. Die Fabrik überspringt
        // Blöcke, deren Bestand die Sammlung als Altstand verurteilt (IstBlockZuÜberspringen);
        // die übersprungenen Keys gelten als vorhanden und werden nicht weggeräumt.
        if (record.TagType == FragmentTagType.ItemListChunk) {
            List<string> übersprungeneKeys = [];

            if (FragmentStoreableExtension.DeserializeList<TItem>(stream, record.Depth, first => {
                    if (IstBlockZuÜberspringen(first.KeyNameContent, false)) {
                        übersprungeneKeys.Add(first.KeyNameContent);
                        return null;
                    }

                    return GetOrCreateAndAdd(first.KeyNameContent, first.TypeContent, ChangeFlags.None, string.Empty);
                }) is not { } items) { return false; }

            var chunkFehler = UpdateChunk(items, record.StringContent, übersprungeneKeys);

            if (chunkFehler is { Length: > 0 }) {
                Develop.Message(ErrorType.Error, this, ImageCode.Warnung, $"Chunk '{record.StringContent}' nicht vollständig übernommen von {GetType().Name} ({record.ValueId}): {chunkFehler}");
                return false;
            }

            return true;
        }

        if (record.TagType == FragmentTagType.ItemAdd) {
            // Nachspiel einer Aufnahme: das Item idempotent über die Fabrik beschaffen
            // und den angehängten Item-Block anwenden. Der Save flusht nach der
            // Erstanlage nur Journale — ohne Block wäre ein konstruiertes Item
            // (z. B. eine Definition mit ihren Spalten) nicht rekonstruierbar.
            // Einträge ohne Block bleiben gültig (leer); den Typ bekommt die Fabrik
            // aus dem Kopf.
            if (GetOrCreateAndAdd(record.KeyNameContent, record.TypeContent, ChangeFlags.UserCommand, record.Comment) is not { } item) { return false; }

            return item.Deserialize(stream, record.Depth + 1);
        }

        if (record.TagType == FragmentTagType.ItemRemove) {
            // Idempotent: Fehlt das Item, ist die Entfernung bereits vollzogen.
            return GetByKey(record.StringContent) is null || Remove(record.StringContent, ChangeFlags.UserCommand, record.Comment).IsSuccessful;
        }

        // Übrige (unbekannte) Satz-Typen überspringen.
        return true;
    }

    /// <summary>
    /// Schützt neuere Einträge vor veralteten Blöcken oder dem Entfernen bei fehlendem Block.
    /// </summary>
    protected virtual bool IstBlockZuÜberspringen(string keyName, bool fehltImChunk) => false;

    /// <summary>
    /// Gleicht den Teil-Bestand eines Daten-Chunks an (ItemListChunk): Items des
    /// Chunks werden aufgenommen bzw. übernommen; Bestand mit gleichem Chunk-Wert,
    /// der im Chunk fehlt, wird entfernt. Items ohne Chunk-Wert und Bestand
    /// anderer Chunks bleiben unberührt. Die Übernahme läuft ereignisstumm über Update.
    /// Übersprungene Keys (Altstand-Schutz) gelten als vorhanden.
    /// </summary>
    private string UpdateChunk(ReadOnlyCollection<TItem> items, string chunkId, List<string> übersprungeneKeys) {
        if (IsDisposed) { return "Sammlung ist verworfen"; }

        var chunkKeys = new HashSet<string>(items.Count + übersprungeneKeys.Count, _keyComparer);
        foreach (var item in items) { chunkKeys.Add(item.KeyName); }
        foreach (var übersprungen in übersprungeneKeys) { chunkKeys.Add(übersprungen); }

        foreach (var item in items) {
            var fehler = UpdateChild(item, ChangeFlags.None, "Update aus Chunk-Datei");

            if (fehler is { Length: > 0 }) { return fehler; }
        }

        List<TItem> obsolete = [];

        foreach (var keyName in Keys()) {
            if (chunkKeys.Contains(keyName)) { continue; }

            if (StoredItem(keyName) is not { } item || item is not IHasChunkValue hasChunkValue ||
                !string.Equals(hasChunkValue.ChunkId(), chunkId, StringComparison.OrdinalIgnoreCase) || IstBlockZuÜberspringen(keyName, true)) { continue; }

            // Ein parallel entfernter oder umbenannter Eintrag gehört nicht mehr zu diesem Abgleich.
            if (RemoveObsolete(keyName, item, ChangeFlags.None, "Update aus Chunk-Datei", obsolete) is { Length: > 0 } error) { return error; }
        }

        DisposeObsolete(obsolete);
        return string.Empty;
    }


    /// <summary>
    /// Wendet den Journal-Block auf den benannten Eintrag an und überspringt leere Blöcke.
    /// </summary>
    private bool Add(Stream stream, FragmentRecord record, TItem? item) {
        // Die Sammlung verarbeitet Löschsätze selbst. Nur weitergereichte Blöcke zurückspulen.
        var blockStart = stream.Position;
        var firstLeaf = FragmentRecord.TryReadNext(stream, record.Depth + 1);

        if (firstLeaf is null) { return true; }

        if (firstLeaf is { TagType: FragmentTagType.ItemRemove } removeLeaf) {
            // Auch bei wiederholter Entfernung bleibt der Löschsatz vollständig gelesen.
            return item is null || Remove(record.StringContent, ChangeFlags.UserCommand, removeLeaf.Comment).IsSuccessful;
        }

        stream.Position = blockStart;
        if (firstLeaf is { TagType: FragmentTagType.ItemAdd } addLeaf && string.Equals(addLeaf.KeyNameContent, record.StringContent, StringComparison.OrdinalIgnoreCase)) {
            // Nachspiel einer Aufnahme samt Inhalt-Block: das Item idempotent
            // beschaffen (typ-bewusst über den Kopf) und Blatt + Block auf das Item
            // anwenden — der Stream wird auf den Blocksatz zurückgesetzt, das Item
            // liest selbst.
            if (GetOrCreateAndAdd(record.StringContent, addLeaf.TypeContent, ChangeFlags.UserCommand, addLeaf.Comment) is not { } aufnahme) {
                // Block konsumieren: alle Sätze tiefer als der Nav-Satz gehören zum
                // fehlenden Eintrag; der Stream bleibt vor dem nächsten Satz der
                // eigenen Ebene stehen, damit die Folgeblöcke korrekt lesen.
                stream.SkipBlock(record.Depth);

                return true;
            }

            return aufnahme.Deserialize(stream, record.Depth + 1);
        }

        // Ein verspäteter Wert oder ein untergeordnetes ItemAdd darf einen gelöschten
        // Eintrag nicht wieder anlegen. Nur ein eigenes ItemAdd nimmt ihn erneut auf.
        if (item is not { IsDisposed: false }) {
            // Den ganzen Pfad bis zum nächsten gleichrangigen Satz überspringen.
            stream.SkipBlock(record.Depth);

            return true;
        }

        return item.Deserialize(stream, record.Depth + 1);
    }

    /// <summary>
    /// Wendet einen Block an, dessen konkreter Item-Typ als Type-Satz im Block
    /// steht statt im Kopf: das Item idempotent über die Fabrik beschaffen und
    /// den Rest-Block anwenden.
    /// </summary>
    protected bool Deserialize(Stream stream, FragmentRecord record, string typeName) {
        if (GetOrCreateAndAdd(record.StringContent, typeName, ChangeFlags.None, string.Empty) is not { } item) { return false; }

        return item.Deserialize(stream, record.Depth + 1);
    }

    #endregion

    #region Fragment-Pfad-Namen

    /// <summary>
    /// Benennt die Rest-Kette eines Items im Zahlraum der Ableitung.
    /// </summary>
    protected delegate string ItemPathNameOf(ReadOnlySpan<FragmentRecord> path);

    /// <summary>
    /// Stufiger Name einer Sammlungs-Pfad-Kette: Der Listen-, Nav- oder Chunk-Satz
    /// (ItemPath, ItemList, ItemListChunk) leitet den Zahlraum des Items ein und
    /// reicht die Rest-Kette an die Ableitung; ein einzelner Satz wird über die
    /// Sammlungs-Stufe benannt, übrige Sätze mit ihrem Tag bzw. ihrer Zahl.
    /// </summary>
    protected static string CollectionNameOf(ReadOnlySpan<FragmentRecord> path, ItemPathNameOf itemNameOf) {
        if (path.Length == 1) { return StageNameOf(path[0]); }

        return path[0].TagType is FragmentTagType.ItemPath or FragmentTagType.ItemList or FragmentTagType.ItemListChunk
            ? itemNameOf(path[1..])
            : ((FragmentTagType)path[^1].ValueId).ToString();
    }

    /// <summary>
    /// Verständlicher Name einer Einzel-Stufe des Sammlungs-Zahlraums: Der ItemPath-Satz
    /// benennt den Eintrag mit dem Item-Namen (z. B. „Row“ statt „ItemPath“), übrige
    /// Sätze mit ihrem Tag bzw. ihrer Zahl.
    /// </summary>
    protected static string StageNameOf(FragmentRecord record) => (FragmentTagType)record.ValueId == FragmentTagType.ItemPath ? ItemNameOf() : ((FragmentTagType)record.ValueId).ToString();

    /// <summary>
    /// Lesbarer Name des Item-Typs der Sammlung: Klassen-Name ohne „Item“-Endung,
    /// z. B. „RowItem“ → „Row“.
    /// </summary>
    protected static string ItemNameOf() {
        var name = typeof(TItem).Name;
        return name.EndsWith("Item", StringComparison.Ordinal) ? name[..^"Item".Length] : name;
    }

    #endregion
}
