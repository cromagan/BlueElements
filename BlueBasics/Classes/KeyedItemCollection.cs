// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.Collections;
using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace BlueBasics.Classes;

/// <summary>
/// Schlüsselbasierte Item-Sammlung auf ConcurrentDictionary-Basis (Key = KeyName;
/// Groß-/Kleinschreibung gemäß CaseSensitive). Stellt Speicher, die komplette
/// Standard-API (Add, Remove, AddRange, RemoveRange, Clear — je in Item- und
/// Schlüssel-Ausführung — plus ItemAdded/ItemRemoved-Events) und das komplette
/// Fragment-Gerüst bereit: Add/Remove/Clear
/// melden die Änderung als Journal-Satz, SerializeCore/DeserializeThis implementieren
/// IFragmentStoreable — der konkrete Typ wird beim Serialize über TypeName abgefragt.
/// Alle Ableitungen nutzen dieselben reservierten Pfad-/Blatt-Typen
/// (FragmentTagType, Werte ab 200); die Bytes sind je Rolle fest vergeben.
/// Journal-Nav-Sätze (ItemPath mit Schlüssel-Content) wendet die Klasse granular
/// auf den benannten Eintrag an (Add); unbekannte Sätze werden übersprungen.
/// Der Kommentar jedes Journal-Satzes geht in den Meta-Stempel (Benutzer, Zeitpunkt,
/// Kommentar) ein und wird beim Nachspielen aus dem Satz zurückgelesen und
/// durchgereicht — er übersteht so Journal-Datei, Snapshot und Undo-Historie.
/// Ableitungen liefern nur Domänen-Wissen: die Fabrik Create(keyName, typeName),
/// die Item-Verdrahtung RegisterItem/UnregisterItem,
/// den Besitzer-Guard IsUsable,
/// die Eigenreihenfolge Order und die Hooks OnItemRemoving (cancelbar),
/// OnItemRemoved, OnItemDisposed, OnDisposing, OnUpdateCompleted, NormalizeKey
/// und DisposeOnRemove.
/// Alle Calls sind threadsicher: Die Ablage ist ein ConcurrentDictionary, zusammengesetzte
/// Schreiboperationen und Dispose sind über einen Lock bzw. ein Interlocked-Flag abgesichert.
/// </summary>
public abstract class KeyedItemCollection<TItem> : IEnumerable<TItem>, IFragmentStoreable, IDisposableExtended where TItem : class, IHasKeyName, IFragmentStoreable, IDisposableExtended {

    #region Fields

    /// <summary>
    /// 1 = Sammlung verworfen; Interlocked-gesichert, damit Dispose nur einmal läuft.
    /// </summary>
    private volatile int _isDisposedFlag;

    /// <summary>
    /// Sperrt zusammengesetzte Schreiboperationen (Rename, Register-Buchführung), damit sie atomar bleiben.
    /// </summary>
    private readonly Lock _mutationLock = new();

    #endregion

    #region Constructors

    /// <summary>
    /// Erstellt eine leere, änderbare Sammlung; die Schlüssel-Strategie entspricht CaseSensitive.
    /// </summary>
    protected KeyedItemCollection() => Internal = new(CaseSensitive ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase);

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
    public virtual int Count => Internal.Count;

    /// <summary>
    /// True, wenn die Sammlung verworfen wurde; schaltet den FragmentChanged-Versand ab und schützt alle schreibenden Calls.
    /// </summary>
    public bool IsDisposed => _isDisposedFlag == 1;

    /// <summary>
    /// Zähler der aktiven Event-Unterdrückungen; über die Register-Verdrahtung erbt das Item die Unterdrückungen seiner Sammlung.
    /// </summary>
    public EventSuppressCounter EventSuppressor { get; } = new();

    /// <summary>
    /// True, wenn Schlüssel groß-/kleinschreibungssensitiv abgelegt und gesucht werden. Default: false.
    /// Muss je Instanz konstant sein: Der Comparer der Ablage wird im Konstruktor daraus fixiert.
    /// </summary>
    protected virtual bool CaseSensitive => false;

    /// <summary>
    /// True, wenn die Sammlung einsatzbereit ist; sonst verweigern GetByKey, Add, Remove,
    /// ChangeKey und Update den Dienst. Ableitungen mit Besitzer prüfen hier den Besitzer.
    /// </summary>
    protected virtual bool IsUsable => true;

    /// <summary>
    /// Eigenreihenfolge der Ableitung oder null, wenn keine eigene Reihenfolge
    /// geführt wird; Enumeration, IndexOf und das Speichern lesen sie, Move, Swap
    /// und InsertAt schreiben jede Neuordnung hierüber — die Journal-Meldung der
    /// Reihenfolge macht der Setter der Ableitung. Ableitungen führen sie als
    /// List&lt;TItem&gt;, damit die Basis sie lesen kann.
    /// </summary>
    public virtual IReadOnlyList<TItem>? Order {
        get => null;
        set { }
    }

    /// <summary>
    /// Schlüssel-Ablage der Items unter ihrem KeyName; Roh-Ablage für Ableitungen,
    /// die ihre Aufnahme/Entfernung selbst journaled.
    /// </summary>
    private ConcurrentDictionary<string, TItem> Internal { get; }

    #endregion

    #region Indexers

    /// <summary>
    /// Liefert das Item zum KeyName oder null; verworfene Items werden gemeldet und nicht geliefert.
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
    /// Liefert eine flache Kopie der Items in Enumerationsreihenfolge.
    /// </summary>
    protected List<TItem> Items() => [.. Internal.Values];

    /// <summary>
    /// Liefert eine flache Kopie der Schlüssel — in Eigenreihenfolge (Order), wenn vorhanden, sonst Ablage-Reihenfolge.
    /// </summary>
    protected List<string> Keys() => Order is { } order ? [.. order.Select(thisItem => thisItem.KeyName)] : [.. Internal.Keys];

    /// <summary>
    /// True, wenn ein Item unter dem KeyName abgelegt ist.
    /// </summary>
    public bool Contains(string keyName) => GetByKey(keyName) is not null;

    /// <summary>
    /// True, wenn genau diese Instanz in der Ablage liegt.
    /// </summary>
    public bool Contains(TItem item) => item is not null && Internal.TryGetValue(item.KeyName, out var found) && ReferenceEquals(found, item);

    /// <summary>
    /// Liefert die Position des Items in der Reihenfolge der Sammlung; -1, wenn es fehlt.
    /// </summary>
    public virtual int IndexOf(TItem? item) {
        if (item is null) { return -1; }

        var items = Snapshot();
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
    /// Räumt die Sammlung idempotent auf: Ablage leeren; bei disposing=true die Items verwerfen und die Events lösen.
    /// Ableitungen ergänzen ihr eigenes Aufräumen in OnDisposing.
    /// </summary>
    protected virtual void Dispose(bool disposing) {
        if (Interlocked.CompareExchange(ref _isDisposedFlag, 1, 0) != 0) { return; }

        OnDisposing(disposing);

        var items = Items();
        Internal.Clear();

        if (disposing) {
            OnDisposed();
            Disposed = null;
            FragmentChanged = null;
            ItemAdded = null;
            ItemRemoving = null;
            ItemRemoved = null;

            // Verwerfungs-Verdrahtung lösen, bevor die Items parallel verworfen
            // werden: Item_Disposed meldet nicht ins eigene Aufräumen, die Listen
            // der Ableitungen bleiben von der Parallelität unberührt.
            foreach (var item in items) { item.Disposed -= Item_Disposed; }

            Parallel.ForEach(items, item => item.Dispose());

        }
    }

    /// <summary>
    /// Finalizer: räumt ohne Item-Verwerfen und ohne Events auf (Dispose(false)).
    /// </summary>
    ~KeyedItemCollection() => Dispose(false);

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
    /// Liefert das Item zum KeyName oder null; verworfene Items werden nicht geliefert.
    /// Ein verworfen aber noch abgelegtes Item (Verwerfen-Race zwischen IsDisposed und
    /// dem austragenden Item_Disposed) wird bei der Gelegenheit aus der Ablage geräumt
    /// und wie "nicht gefunden" behandelt, statt den Lauf zu beenden.
    /// </summary>
    public virtual TItem? GetByKey(string? keyName) {
        if (IsDisposed || !IsUsable || string.IsNullOrEmpty(keyName)) { return null; }

        try {
            if (Internal.TryGetValue(keyName, out var value)) {
                if (value is { IsDisposed: true }) {
                    _ = Internal.TryRemove(keyName, out _);
                    return null;
                }

                return value;
            }

            return null;
        } catch {
            Develop.AbortAppIfStackOverflow();
            return GetByKey(keyName);
        }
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
    /// Liefert eine flache Kopie der Items, sortiert nach KeyName gemäß CaseSensitive —
    /// die einzige stabile Reihenfolge, die die Standard-Ablage anbieten kann.
    /// </summary>
    public virtual List<TItem> ToList() {
        var l = Snapshot();
        l.Sort((a, b) => (CaseSensitive ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase).Compare(a.KeyName, b.KeyName));
        return l;
    }

    /// <summary>
    /// Enumeriert die Items in der Reihenfolge des Reihenfolge-Trägers
    /// (Order) bzw. in Dictionary-Reihenfolge.
    /// </summary>
    public virtual IEnumerator<TItem> GetEnumerator() => Snapshot().GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>
    /// Liefert eine flache Kopie der Items in Enumerationsreihenfolge.
    /// </summary>
    private List<TItem> Snapshot() => Order is { } order ? [.. order] : [.. Internal.Values];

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
        if (string.IsNullOrEmpty(item.KeyName)) { return OperationResult.Failed("Item ohne Schlüssel"); }

        lock (_mutationLock) {
            if (IsDisposed) { return OperationResult.Failed("Sammlung ist verworfen"); }
            if (!Internal.TryAdd(item.KeyName, item)) { return OperationResult.Failed($"Schlüssel '{item.KeyName}' ist bereits belegt"); }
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
    /// Entfernt das Item zum KeyName; OnItemRemoving läuft vorab (das Item liegt noch
    /// in der Ablage), OnItemRemoved nach der Entfernung; der Kommentar geht in den
    /// Meta-Stempel des Journal-Satzes ein (WO/WARUM die Entfernung geschah). Ein
    /// verworfen, aber noch abgelegtes Item wird wie "nicht gefunden" behandelt und
    /// bei der Gelegenheit aus der Ablage geräumt.
    /// </summary>
    public virtual OperationResult Remove(string keyName, ChangeFlags reason, string comment) {
        if (IsDisposed) { return OperationResult.Failed("Sammlung ist verworfen"); }
        if (!IsUsable) { return OperationResult.Failed("Sammlung ist ungültig"); }
        if (string.IsNullOrEmpty(keyName)) { return OperationResult.Failed("Kein Schlüssel angegeben"); }

        if (!Internal.TryGetValue(keyName, out var item)) { return OperationResult.Failed($"Schlüssel '{keyName}' nicht gefunden"); }

        if (OnItemRemoving(item, reason) is { Length: > 0 } veto) { return OperationResult.Failed(veto); }

        lock (_mutationLock) {
            if (IsDisposed || !Internal.TryRemove(keyName, out item)) { return OperationResult.Failed($"Entfernen von '{keyName}' fehlgeschlagen"); }
        }

        OnItemRemoved(item, reason, comment);
        return OperationResult.Success;
    }

    /// <summary>
    /// Entfernt das Item unter seinem KeyName; die Entfernung meldet OnItemRemoved
    /// und erzeugt den Journal-Satz (Benutzer-Befehl).
    /// </summary>
    public virtual OperationResult Remove(TItem? item) => item is not null ? Remove(item.KeyName) : OperationResult.Failed("Kein Item angegeben");

    /// <summary>
    /// Entfernt das Item unter seinem KeyName; die Entfernung meldet OnItemRemoved.
    /// Mit ChangeFlags.None läuft sie still (Laden, Bulk).
    /// </summary>
    public OperationResult Remove(TItem? item, ChangeFlags reason) => Remove(item, reason, "Element entfernt");

    /// <summary>
    /// Entfernt das Item unter seinem KeyName; der Kommentar geht in den Meta-Stempel
    /// des Journal-Satzes ein (WO/WARUM die Entfernung geschah).
    /// </summary>
    public OperationResult Remove(TItem? item, ChangeFlags reason, string comment) => item is not null ? Remove(item.KeyName, reason, comment) : OperationResult.Failed("Kein Item angegeben");

    /// <summary>
    /// Entfernt das Item als Benutzer-Befehl; der Kommentar geht in den Meta-Stempel
    /// des Journal-Satzes ein. Fehlende oder verworfene Items liefern 'false'.
    /// </summary>
    public OperationResult Remove(TItem? item, string comment) {
        if (item is not { IsDisposed: false } i) { return OperationResult.SuccessFalse; }
        return Remove(i.KeyName, ChangeFlags.UserCommand, comment);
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
            var result = Remove(item.KeyName, reason, comment);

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
    /// Gleicht die Sammlung ereignisstumm (ChangeFlags.None) an die Quell-Sammlung an;
    /// der Kommentar beschreibt, woher die Übernahme kommt.
    /// </summary>
    public virtual string Update(IFragmentStoreable source, string comment) {
        if (IsDisposed) { return "Sammlung ist verworfen"; }
        if (!IsUsable) { return "Sammlung ist ungültig"; }
        if (source is not KeyedItemCollection<TItem> sourceCollection) { return "Quelltyp ungültig"; }
        if (sourceCollection.IsDisposed) { return "Quellsammlung ist verworfen"; }

        return Update(sourceCollection.ToList(), ChangeFlags.None, comment is { Length: > 0 } ? comment : "Update aus Quelle");
    }

    /// <summary>
    /// Übernimmt ein einzelnes Quell-Item in den Bestand: Fehlt der Eintrag, wird das
    /// Item aufgenommen (ChangeFlags.None: Das Nachspiel eines Journals oder einer
    /// Chunk-Datei erzeugt kein Echo); sonst behält der bestehende Eintrag seine
    /// Identität und übernimmt die Quell-Werte selbst. Die Wert-Übernahme ist Sache
    /// des Items — die Routine ist bewusst nicht überschreibbar.
    /// </summary>
    public string UpdateChild(TItem sourceItem, ChangeFlags reason, string comment) {
        if (IsDisposed) { return "Sammlung ist verworfen"; }
        if (string.IsNullOrEmpty(sourceItem.KeyName)) { return "Item ohne Schlüssel"; }

        if (GetByKey(sourceItem.KeyName) is not { IsDisposed: false } existing) {
            return Add(sourceItem, reason, comment).FailedReason;
        }

        if (ReferenceEquals(existing, sourceItem)) { return string.Empty; }

        return existing.Update(sourceItem, comment);
    }



    /// <summary>
    /// Gleicht die Sammlung an die Quelle an: Items, die in der Quelle fehlen, werden
    /// entfernt und verworfen, neue aufgenommen — beides meldet OnItemRemoved/OnItemAdded — und
    /// gemeinsame Items übernehmen die Werte per Item-Update. Fehlende Items beschafft die Basis
    /// über GetOrCreateAndAdd als eigene Instanz und übernimmt die Quell-Werte. Verworfene
    /// Quell-Items gelten als fehlend; bereits verworfene
    /// Items der Ablage werden still entfernt. Bei ParseableItem-Items mit abweichendem Typ wird
    /// der bestehende Eintrag entfernt und die Quelle aufgenommen (Typ-Tausch). Mit
    /// ChangeFlags.None läuft die Übernahme ereignisstumm: Die Unterdrückung wird einmal für die
    /// ganze Operation gesetzt und kaskadiert über die Register-Verdrahtung auf die Items.
    /// Mit chunkBestandBehalten bleiben Items mit Chunk-Wert von der Entfernung
    /// ausgenommen — Listen ohne Chunk-Bestand (Kopf-Snapshot) räumen geladene
    /// Chunk-Zeilen nicht weg; deren Stand liegt in den Chunk-Dateien.
    /// Liefert einen Fehlergrund oder string.Empty. Die eigene Reihenfolge (Order)
    /// gleicht die Basis am Ende an die Quell-Reihenfolge an.
    /// </summary>
    public string Update(IEnumerable<TItem> sourceItems, ChangeFlags reason, string comment) {
        if (IsDisposed) { return "Sammlung ist verworfen"; }
        if (!IsUsable) { return "Sammlung ist ungültig"; }

        // Ereignisstumme Übernahme (Laden, Zusammenführen, Undo-Nachspiel): Ein Echo der
        // übernommenen Inhalte wäre ein falscher Journal-Eintrag.
        var stumm = reason == ChangeFlags.None;
        if (stumm) { EventSuppressor.Suppress(); }

        try {
            var source = sourceItems.Where(s => !s.IsDisposed).ToList();
            var sourceKeys = new HashSet<string>(source.Select(s => s.KeyName), Internal.Comparer);
            var obsolete = new List<TItem>();

            foreach (var keyName in Keys()) {
                if (sourceKeys.Contains(keyName)) { continue; }

                // Direkt in der Ablage nachsehen, nicht über den Indexer: Verworfene Rest-Items
                // (z. B. Skripte, die sich beim Disposed-Event der Tabelle selbst verwerfen) und
                // zwischenzeitlich von einem anderen Thread entfernte Items (Replay-Race) gelten
                // als bereits entfernt — das Nachspielen ist idempotent. Nur eine echte Verweigerung
                // (OnItemRemoving-Veto, das Item liegt dann noch in der Ablage) zählt als Fehler.
                if (!Internal.TryGetValue(keyName, out var item)) { continue; }

                // Items mit Chunk-Wert gehören zu ihrem Daten-Chunk: Listen ohne
                // Chunk-Bestand (Kopf-Snapshot) räumen sie nicht weg — ihr Stand
                // wird allein über die Chunk-Dateien (ItemListChunk) verwaltet.
                if (item is IHasChunkValue hasChunkValue && hasChunkValue.ChunkId() is { Length: > 0 }) { continue; }

                var removeResult = Remove(keyName, reason, comment);
                if (removeResult.IsFailed && Internal.ContainsKey(keyName)) { return removeResult.FailedReason; }

                obsolete.Add(item);
            }

            foreach (var sourceItem in source) {
                if (GetByKey(sourceItem.KeyName) is not { } existing) {
                    if (sourceItem.KeyName is not { Length: > 0 }) { return "Item ohne Schlüssel"; }

                    // Die frische Instanz direkt übernehmen, statt sie per UpdateChild
                    // erneut zu suchen: Items mit inhaltsbasiertem Schlüssel
                    // (UniqueValueDefinition: Create liefert „LEER", der echte Schlüssel
                    // entsteht erst aus den Spalten) liegen sonst unter ihrem
                    // Erstlings-Schlüssel in der Ablage, und UpdateChild würde die Quelle
                    // zusätzlich unter ihrem echten Schlüssel aufnehmen — der Leereintrag
                    // bliebe als Geist zurück. Die Wert-Übernahme zieht den Schlüssel
                    // per ChangeKey an die richtige Stelle.
                    if (GetOrCreateAndAdd(sourceItem.KeyName, sourceItem.TypeName, reason, comment) is not { } neu) { return $"Aufnahme von '{sourceItem.KeyName}' fehlgeschlagen"; }

                    if (neu.Update(sourceItem, comment) is { Length: > 0 } addFehler) { return addFehler; }
                    continue;
                }

                if (ReferenceEquals(existing, sourceItem)) { continue; }

                // Typ-Tausch (ParseableItem): Werte lassen sich nur typgleich übernehmen —
                // der abweichende Eintrag weicht und die Quelle kommt neu. Invariant: Jeder
                // ParseableItem-Untertyp, der in einer KeyedItemCollection leben kann, trägt
                // eine statische ClassId (sonst wirft MyClassId bewusst laut).
                if (existing is ParseableItem bestehend && sourceItem is ParseableItem quelle
                    && !string.Equals(bestehend.MyClassId, quelle.MyClassId, StringComparison.Ordinal)) {
                    var wechsel = Remove(existing.KeyName, reason, comment);
                    if (wechsel.IsFailed) { return wechsel.FailedReason; }
                    if (bestehend is { IsDisposed: false }) { bestehend.Dispose(); }

                    var neuAufnahme = Add(sourceItem, reason, comment);
                    if (neuAufnahme.IsFailed) { return neuAufnahme.FailedReason; }
                    continue;
                }

                var error = UpdateChild(sourceItem, reason, comment);

                if (error is { Length: > 0 }) { return error; }
            }

            foreach (var item in obsolete) {
                if (item is { IsDisposed: false }) { item.Dispose(); }
            }

            ReorderTo(source);

            return string.Empty;
        } finally {
            if (stumm) { EventSuppressor.Resume(); }
            OnUpdateCompleted(reason);
        }
    }

    /// <summary>
    /// Nach einem abgeschlossenen Update — auch bei Teilfehlern: einmalige Nacharbeit,
    /// z. B. Ansichten auffrischen.
    /// </summary>
    protected virtual void OnUpdateCompleted(ChangeFlags reason) { }

    /// <summary>
    /// Bringt die eigene Reihenfolge (Order) in die Reihenfolge der Quelle; ohne eigene
    /// Reihenfolge eine No-Op.
    /// </summary>
    private void ReorderTo(List<TItem> source) {
        if (Order is not List<TItem> order) { return; }

        for (var ziel = 0; ziel < source.Count; ziel++) {
            if (GetByKey(source[ziel].KeyName) is not { } item || !order.Contains(item)) { continue; }

            var aktuell = order.IndexOf(item);
            if (aktuell != ziel) { Move(aktuell, ziel); }
        }
    }

    /// <summary>
    /// Benennt das Item zum alten Schlüssel unter dem neuen Schlüssel um: Die Ablage wechselt,
    /// Instanz und Verdrahtung bleiben; belegt ein neuerer Eintrag inzwischen den Zielkey, bleibt
    /// der alte bestehen. Beide Schlüssel werden vorab per NormalizeKey normiert. Liefert einen
    /// Fehlergrund oder string.Empty; identischer oder fehlender Quell-Schlüssel ist kein Fehler.
    /// Die Umbenennung wird über das Key-Fragment des Items gemeldet, kein eigener Journal-Satz.
    /// </summary>
    public virtual string ChangeKey(string oldKey, string newKey) {
        oldKey = NormalizeKey(oldKey);
        newKey = NormalizeKey(newKey);

        if (Internal.Comparer.Equals(oldKey, newKey)) { return string.Empty; }
        if (IsDisposed || !IsUsable) { return "Sammlung ist verworfen"; }

        lock (_mutationLock) {
            if (IsDisposed || !Internal.TryRemove(oldKey, out var item)) { return string.Empty; }

            if (Internal.TryAdd(newKey, item)) { return string.Empty; }

            // Zielkey inzwischen belegt: Item unter dem alten Key zurücklegen, damit es nicht verloren geht.
            _ = Internal.TryAdd(oldKey, item);
            return "Umbenennen fehlgeschlagen";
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

        // Der Aufnahme folgt der serialisierte Item-Block: Der Save flusht nach
        // der Erstanlage nur Journale, daher muss die Aufnahme den Inhalt mitbringen,
        // damit das Nachspielen das Item komplett rekonstruieren kann.
        var e = new FragmentChangedEventArgs(FragmentTagType.ItemAdd, item, comment, ContentBlockOf(item));

        OnFragmentChanged(e);
    }

    /// <summary>
    /// Serialisiert den Block eines neuen Items (die Sätze von SerializeCore);
    /// das Journal-Nachspielen wendet ihn auf das beschaffte Item an. Fehler oder
    /// ein leerer Block liefern eine leere Liste — der Block ist die Rekonstruktions-
    /// Basis des Nachspiels, sein Fehlen entspricht dem alten Journal-Format.
    /// </summary>
    private List<FragmentRecord> ContentBlockOf(TItem item) {
        if (item is not { IsDisposed: false }) { return []; }

        try {
            using var ms = new MemoryStream();

            if (!item.SerializeCore(ms, 0)) { return []; }

            var bytes = ms.ToArray();
            var block = new List<FragmentRecord>();
            var pos = 0;

            while (FragmentRecord.TryParse(bytes, pos, out var record, out pos) && record is not null) { block.Add(record); }

            return block;
        } catch {
            Develop.AbortAppIfStackOverflow();
            return [];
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
        if (item is IKeyedCollectionItem<TItem> keyed) { keyed.Collection = null; }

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
        _ = Remove(item.KeyName);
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

        // Selbstumbenennung des Kindes nachziehen: Es hat seinen KeyName gesetzt, ohne die
        // Ablage zu fragen, und steht noch am alten Schlüssel (SourceKey). Nur ein dort
        // abgelegter, eigener Sender wird per ChangeKey angeglichen — ehe die Änderung
        // weiterreicht. Kinder, die die Ablage selbst umbenannt haben, sind hier ein No-Op.
        if (sender is TItem { IsDisposed: false } item
            && Internal.TryGetValue(NormalizeKey(e.SourceKey), out var abgelegt)
            && ReferenceEquals(abgelegt, item)) {
            _ = ChangeKey(e.SourceKey, item.KeyName);
        }

        // Nur das Blatt liefert seinen Blatt-Satz; diese Stufe feuert mit ihrem
        // eigenen Navigationssatz weiter — über OnFragmentChanged, damit die
        // Verwerfungs- und Unterdrückungs-Prüfung der Stufe greift.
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

            if (!Add(stream, record)) { return false; }

            if (item is { IsDisposed: false } && altKey is { Length: > 0 } alt
                && !Internal.Comparer.Equals(NormalizeKey(alt), NormalizeKey(item.KeyName))) {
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
                    if (IstBlockZuÜberspringen(first.KeyNameContent)) {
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
    /// Altstand-Schutz für Chunk-Blöcke: Liefert true, wenn der bestehende Eintrag
    /// frischer ist als der Stand der gerade ladenden Chunk-Datei — ihr Block ist
    /// dann sicher veraltet und darf die Zeile nicht überschreiben. Basis: nie.
    /// </summary>
    protected virtual bool IstBlockZuÜberspringen(string keyName) => false;

    /// <summary>
    /// Gleicht den Teil-Bestand eines Daten-Chunks an (ItemListChunk): Items des
    /// Chunks werden aufgenommen bzw. übernommen; Bestand mit gleichem Chunk-Wert,
    /// der im Chunk fehlt, wird entfernt. Items ohne Chunk-Wert und Bestand
    /// anderer Chunks bleiben unberührt. Die Übernahme läuft ereignisstumm über Update.
    /// Übersprungene Keys (Altstand-Schutz) gelten als vorhanden.
    /// </summary>
    private string UpdateChunk(ReadOnlyCollection<TItem> items, string chunkId, List<string> übersprungeneKeys) {
        if (IsDisposed) { return "Sammlung ist verworfen"; }

        var chunkKeys = new HashSet<string>(items.Select(s => s.KeyName), Internal.Comparer);

        foreach (var übersprungen in übersprungeneKeys) { chunkKeys.Add(übersprungen); }

        foreach (var item in items) {
            var fehler = UpdateChild(item, ChangeFlags.None, "Update aus Chunk-Datei");

            if (fehler is { Length: > 0 }) { return fehler; }
        }

        List<TItem> obsolete = [];

        foreach (var keyName in Keys()) {
            if (chunkKeys.Contains(keyName)) { continue; }

            if (!Internal.TryGetValue(keyName, out var item) || item is not IHasChunkValue hasChunkValue ||
                !string.Equals(hasChunkValue.ChunkId(), chunkId, StringComparison.OrdinalIgnoreCase)) { continue; }

            // Ein zwischenzeitlich von einem anderen Thread entferntes Item (Race) ist
            // kein Fehler — das Aufräumen ist idempotent; nur ein Veto (Item bleibt)
            // zählt als Fehler.
            var removeResult = Remove(keyName);
            if (removeResult.IsFailed && Internal.ContainsKey(keyName)) { return removeResult.FailedReason; }

            obsolete.Add(item);
        }

        foreach (var item in obsolete) {
            if (item is { IsDisposed: false }) { item.Dispose(); }
        }

        return string.Empty;
    }


    /// <summary>
    /// Wendet einen Journal-Block an (Nav-Satz mit Schlüssel + tiefere Sätze): Der
    /// erste Blocksatz entscheidet — ItemRemove entfernt den benannten Eintrag,
    /// ein ItemAdd des eigenen Schlüssels übernimmt den benannten Eintrag, ein
    /// ItemAdd eines anderen Schlüssels gehört einem Eintrag des Kindes und wird
    /// eine Ebene tiefer gereicht, übrige Sätze gehen als Property-Block direkt
    /// auf den Eintrag; fehlt er, wird er über Create beschafft. Ein
    /// leerer Block wird übersprungen.
    /// </summary>
    private bool Add(Stream stream, FragmentRecord record) {
        // Ersten Blocksatz vorab lesen: Journal-Blatt oder Property-Satz; danach zurückschauen.
        var blockStart = stream.Position;
        FragmentRecord? firstLeaf = FragmentRecord.TryReadNext(stream, record.Depth + 1);
        stream.Position = blockStart;

        if (firstLeaf is null) { return true; }

        if (firstLeaf is { TagType: FragmentTagType.ItemRemove } removeLeaf) {
            // Idempotent: Fehlt das Item, ist die Entfernung bereits vollzogen.
            return GetByKey(record.StringContent) is null || Remove(record.StringContent, ChangeFlags.UserCommand, removeLeaf.Comment).IsSuccessful;
        }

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

            stream.Position = blockStart;

            return aufnahme.Deserialize(stream, record.Depth + 1);
        }

        // Property-Journal oder Enkel-ItemAdd: Eintrag beschaffen, notfalls erzeugen,
        // Block an das Eintrag-Objekt weiterreichen. Fehlt der Eintrag (kein
        // Auto-Create — nur Add-Blätter erzeugen), muss der Block dennoch konsumiert
        // werden, damit der Stream nicht versetzt weiterliest.
        if (GetOrCreateAndAdd(record.StringContent, string.Empty, ChangeFlags.None, string.Empty) is not { } item) {
            // Block konsumieren: alle Sätze tiefer als der Nav-Satz gehören zum
            // fehlenden Eintrag; der Stream bleibt vor dem nächsten Satz der
            // eigenen Ebene stehen, damit die Folgeblöcke korrekt lesen.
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
