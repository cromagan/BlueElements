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
/// auf den benannten Eintrag an (ApplySubItem); unbekannte Sätze werden übersprungen.
/// Ableitungen liefern nur Domänen-Wissen: die Fabrik CreateItem(keyName, typeName),
/// die Item-Verdrahtung RegisterItem/UnregisterItem, den Besitzer-Guard IsUsable,
/// die Speicher-Reihenfolge SaveOrder und die Hooks OnItemRemoving (cancelbar),
/// OnItemRemoved, OnDisposing, OnUpdateCompleted, CreateOwnItem, NormalizeKey und
/// DisposeOnRemove.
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
    /// Erzeugt ein Item zum Schlüssel und Typ („KeyName|TypeName“); null lässt den Satz fallen.
    /// Die Basis leitet daraus die Listen-Fabrik, das Journal-Add-Blatt und GetOrCreateItem ab.
    /// </summary>
    protected abstract TItem? CreateItem(string keyName, string typeName);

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
    /// Zähler der aktiven Event-Unterdrückungen; die Register-Verdrahtung der Items kaskadiert Suppress/Resume.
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
    /// Schlüssel-Ablage der Items unter ihrem KeyName; Roh-Ablage für Ableitungen,
    /// die ihre Aufnahme/Entfernung selbst journaled.
    /// </summary>
    protected ConcurrentDictionary<string, TItem> Internal { get; }

    #endregion

    #region Indexers

    /// <summary>
    /// Liefert das Item zum KeyName oder null; verworfene Items werden gemeldet und nicht geliefert.
    /// </summary>
    public TItem? this[string keyName] => GetByKey(keyName);

    /// <summary>
    /// Liefert das Item an der Position der eigenen Reihenfolge (OrderedList) oder null;
    /// ohne eigene Reihenfolge liefert der Indexer null.
    /// </summary>
    public virtual TItem? this[int index] => OrderedList() is { } order && index >= 0 && index < order.Count ? order[index] : null;

    #endregion

    #region Lookup

    /// <summary>
    /// Liefert die beobachtete Instanz eines Items: zum KeyName, sonst die Instanz, die bereits in der Ablage liegt; null, wenn neu.
    /// </summary>
    protected TItem? ExistingOrThis(TItem item) {
        if (GetByKey(item.KeyName) is { } existing) { return existing; }

        foreach (var thisItem in Items()) {
            if (ReferenceEquals(thisItem, item)) { return thisItem; }
        }

        return null;
    }

    /// <summary>
    /// Liefert eine flache Kopie der Items in Enumerationsreihenfolge.
    /// </summary>
    protected List<TItem> Items() => [.. Internal.Values];

    /// <summary>
    /// Liefert den Reihenfolge-Träger der Ableitung oder null, wenn keine eigene
    /// Reihenfolge geführt wird; Enumeration, IndexOf, Move und Swap pflegt die
    /// Basis darüber.
    /// </summary>
    protected virtual List<TItem>? OrderedList() => null;

    /// <summary>
    /// Liefert eine flache Kopie der Schlüssel.
    /// </summary>
    protected List<string> Keys() => [.. Internal.Keys];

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
    /// Liefert das Item zum KeyName oder null; verworfene Items werden gemeldet und nicht geliefert.
    /// </summary>
    public virtual TItem? GetByKey(string? keyName) {
        if (IsDisposed || !IsUsable || string.IsNullOrEmpty(keyName)) { return null; }

        try {
            var item = Internal.TryGetValue(keyName, out var value) ? value : null;
            if (item is { IsDisposed: true }) {
                Develop.DebugError("Interner Sammlungsfehler, Item verworfen: " + keyName);
                return null;
            }

            return item;
        } catch {
            Develop.AbortAppIfStackOverflow();
            return GetByKey(keyName);
        }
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
    /// (OrderedList) bzw. in Dictionary-Reihenfolge.
    /// </summary>
    public virtual IEnumerator<TItem> GetEnumerator() => Snapshot().GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>
    /// Liefert eine flache Kopie der Items in Enumerationsreihenfolge.
    /// </summary>
    private List<TItem> Snapshot() => OrderedList() is { } order ? [.. order] : [.. Internal.Values];

    /// <summary>
    /// Nimmt ein Item unter seinem KeyName auf; die Aufnahme meldet OnItemAdded
    /// und erzeugt den Journal-Satz (Benutzer-Befehl). Lade- und Replay-Pfade nutzen
    /// die Variante mit ChangeFlags.None.
    /// </summary>
    public virtual bool Add(TItem? item) => Add(item, ChangeFlags.UserCommand);

    /// <summary>
    /// Nimmt ein Item unter seinem KeyName auf; die Aufnahme meldet OnItemAdded.
    /// Mit ChangeFlags.UserCommand erzeugt die Aufnahme den Journal-Satz und feuert FragmentChanged,
    /// mit ChangeFlags.None läuft sie still (Laden, Zusammenführen, Bulk).
    /// </summary>
    public virtual bool Add(TItem? item, ChangeFlags reason) {
        if (IsDisposed || !IsUsable || item is null) { return false; }

        lock (_mutationLock) {
            if (IsDisposed || !Internal.TryAdd(item.KeyName, item)) { return false; }
        }

        OnItemAdded(item, reason);
        return true;
    }

    /// <summary>
    /// Nimmt mehrere Items auf; true, wenn alle erfolgreich aufgenommen wurden.
    /// </summary>
    public bool AddRange(IEnumerable<TItem> items) => AddRange(items, ChangeFlags.UserCommand);

    /// <summary>
    /// Nimmt mehrere Items auf; true, wenn alle erfolgreich aufgenommen wurden.
    /// Mit ChangeFlags.None läuft die Aufnahme still (Laden, Bulk).
    /// </summary>
    public bool AddRange(IEnumerable<TItem> items, ChangeFlags reason) {
        if (IsDisposed) { return false; }

        var ok = true;
        foreach (var item in items) {
            if (!Add(item, reason)) { ok = false; }
        }

        return ok;
    }

    /// <summary>
    /// Entfernt das Item zum KeyName; die Entfernung meldet OnItemRemoved
    /// und erzeugt den Journal-Satz (Benutzer-Befehl). Lade- und Replay-Pfade
    /// nutzen die Variante mit ChangeFlags.None.
    /// </summary>
    public virtual bool Remove(string keyName) => Remove(keyName, ChangeFlags.UserCommand);

    /// <summary>
    /// Entfernt das Item zum KeyName; die Entfernung meldet OnItemRemoving vorab
    /// (das Item liegt noch in der Ablage) und OnItemRemoved nach der Entfernung.
    /// Mit ChangeFlags.UserCommand erzeugt die Entfernung den Journal-Satz und feuert FragmentChanged,
    /// mit ChangeFlags.None läuft sie still (Laden, Zusammenführen, Bulk).
    /// </summary>
    public virtual bool Remove(string keyName, ChangeFlags reason) {
        if (IsDisposed || !IsUsable) { return false; }

        if (!Internal.TryGetValue(keyName, out var item)) { return false; }

        if (OnItemRemoving(item, reason) is { Length: > 0 }) { return false; }

        lock (_mutationLock) {
            if (IsDisposed || !Internal.TryRemove(keyName, out item)) { return false; }
        }

        OnItemRemoved(item, reason);
        return true;
    }

    /// <summary>
    /// Entfernt das Item unter seinem KeyName; die Entfernung meldet OnItemRemoved
    /// und erzeugt den Journal-Satz (Benutzer-Befehl).
    /// </summary>
    public virtual bool Remove(TItem? item) => item is not null && Remove(item.KeyName);

    /// <summary>
    /// Entfernt das Item unter seinem KeyName; die Entfernung meldet OnItemRemoved.
    /// Mit ChangeFlags.None läuft sie still (Laden, Bulk).
    /// </summary>
    public virtual bool Remove(TItem? item, ChangeFlags reason) => item is not null && Remove(item.KeyName, reason);

    /// <summary>
    /// Entfernt mehrere Items (Schlüssel); true, wenn alle erfolgreich entfernt wurden.
    /// </summary>
    public bool RemoveRange(IEnumerable<string> keyNames) => RemoveRange(keyNames, ChangeFlags.UserCommand);

    /// <summary>
    /// Entfernt mehrere Items (Schlüssel); true, wenn alle erfolgreich entfernt wurden.
    /// Mit ChangeFlags.None läuft die Entfernung still (Laden, Bulk).
    /// </summary>
    public bool RemoveRange(IEnumerable<string> keyNames, ChangeFlags reason) {
        if (IsDisposed || keyNames is null) { return false; }

        var ok = true;
        foreach (var keyName in keyNames) {
            if (!Remove(keyName, reason)) { ok = false; }
        }

        return ok;
    }

    /// <summary>
    /// Entfernt mehrere Items; true, wenn alle erfolgreich entfernt wurden.
    /// </summary>
    public bool RemoveRange(IEnumerable<TItem?> items) => RemoveRange(items, ChangeFlags.UserCommand);

    /// <summary>
    /// Entfernt mehrere Items; true, wenn alle erfolgreich entfernt wurden.
    /// Mit ChangeFlags.None läuft die Entfernung still (Laden, Bulk).
    /// </summary>
    public bool RemoveRange(IEnumerable<TItem?> items, ChangeFlags reason) {
        if (IsDisposed || items is null) { return false; }

        var ok = true;
        foreach (var item in items) {
            if (!Remove(item, reason)) { ok = false; }
        }

        return ok;
    }

    /// <summary>
    /// Entfernt alle Items; jede Entfernung meldet OnItemRemoved mit Journal-Satz.
    /// </summary>
    public virtual bool Clear() => Clear(ChangeFlags.UserCommand);

    /// <summary>
    /// Entfernt alle Items; jede Entfernung meldet OnItemRemoved.
    /// Mit ChangeFlags.None läuft sie still (Laden, Bulk).
    /// </summary>
    public virtual bool Clear(ChangeFlags reason) {
        if (IsDisposed) { return false; }

        var ok = true;
        foreach (var item in ToList()) {
            if (!Remove(item.KeyName, reason)) { ok = false; }
        }

        return ok;
    }

    /// <summary>
    /// Verschiebt ein Element von <paramref name="oldIndex"/> nach <paramref name="newIndex"/>;
    /// dazwischenliegende Elemente rücken entsprechend. Ohne eigene Reihenfolge
    /// (OrderedList) eine No-Op.
    /// </summary>
    public virtual void Move(int oldIndex, int newIndex) {
        if (OrderedList() is not { } order) { return; }
        if (oldIndex < 0 || newIndex < 0 || oldIndex >= order.Count) { return; }
        if (newIndex > order.Count) { newIndex = order.Count; }
        if (oldIndex == newIndex) { return; }

        var item = order[oldIndex];
        order.RemoveAt(oldIndex);
        if (newIndex > oldIndex) { newIndex--; }
        order.Insert(newIndex, item);

        OnItemsChanged();
    }

    /// <summary>
    /// Tauscht die Positionen zweier Elemente. Ohne eigene Reihenfolge
    /// (OrderedList) eine No-Op.
    /// </summary>
    public virtual void Swap(int index1, int index2) {
        if (OrderedList() is not { } order) { return; }
        if (index1 < 0 || index2 < 0 || index1 >= order.Count || index2 >= order.Count) { return; }
        if (index1 == index2) { return; }
        (order[index1], order[index2]) = (order[index2], order[index1]);

        OnItemsChanged();
    }

    /// <summary>
    /// Interface-Implementierung: gleicht die Sammlung ereignisstumm (ChangeFlags.None) an die Quelle an.
    /// </summary>
    public virtual string Update(IFragmentStoreable source) => Update(source, ChangeFlags.None);

    /// <summary>
    /// Gleicht die Sammlung an die Quelle an: Items, die in der Quelle fehlen, werden
    /// entfernt und neue aufgenommen — beides meldet OnItemRemoved/OnItemAdded — und
    /// gemeinsame Items übernehmen die Werte per Item-Update. Fehlende Items erzeugt die
    /// Basis über CreateOwnItem, sonst übernimmt sie die Instanz der Quelle.
    /// </summary>
    public virtual string Update(IFragmentStoreable source, ChangeFlags reason) {
        if (IsDisposed) { return "Sammlung ist verworfen"; }
        if (!IsUsable) { return "Sammlung ist ungültig"; }
        if (source is not KeyedItemCollection<TItem> sourceCollection) { return "Quelltyp ungültig"; }
        if (sourceCollection.IsDisposed) { return "Quellsammlung ist verworfen"; }

        return Update(sourceCollection.ToList(), reason);
    }

    /// <summary>
    /// Gleicht die Sammlung an die Quelle an: Items, die in der Quelle fehlen, werden
    /// entfernt und verworfen, neue aufgenommen — beides meldet OnItemRemoved/OnItemAdded — und
    /// gemeinsame Items übernehmen die Werte per Item-Update. Fehlende Items erzeugt die Basis
    /// über CreateOwnItem als eigene Instanz (und übernimmt die Quell-Werte), sonst nimmt sie
    /// die Instanz der Quelle auf. Verworfene Quell-Items gelten als fehlend; bereits verworfene
    /// Items der Ablage werden still entfernt. Bei ParseableItem-Items mit abweichendem Typ wird
    /// der bestehende Eintrag entfernt und die Quelle aufgenommen (Typ-Tausch). Mit
    /// ChangeFlags.None läuft die Übernahme ereignisstumm: Die Unterdrückung wird einmal für die
    /// ganze Operation gesetzt und kaskadiert über die Register-Verdrahtung auf die Items.
    /// Liefert einen Fehlergrund oder string.Empty. Die eigene Reihenfolge (OrderedList)
    /// gleicht die Basis am Ende an die Quell-Reihenfolge an.
    /// </summary>
    public virtual string Update(IEnumerable<TItem> sourceItems, ChangeFlags reason) {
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
                // (z. B. Skripte, die sich beim Disposed-Event der Tabelle selbst verwerfen)
                // werden beim Aufräumen still entfernt statt als interner Fehler zu gelten.
                if (!Internal.TryGetValue(keyName, out var item) || !Remove(keyName, reason)) { return "Entfernen von '" + keyName + "' fehlgeschlagen"; }

                obsolete.Add(item);
            }

            foreach (var sourceItem in source) {
                if (GetByKey(sourceItem.KeyName) is not { } existing) {
                    var neu = CreateOwnItem(sourceItem) ?? sourceItem;

                    if (!Add(neu, reason)) { return "Hinzufügen von '" + sourceItem.KeyName + "' fehlgeschlagen"; }

                    if (!ReferenceEquals(neu, sourceItem) && neu.Update(sourceItem) is { Length: > 0 } addFehler) { return addFehler; }
                    continue;
                }

                if (ReferenceEquals(existing, sourceItem)) { continue; }

                // Typ-Tausch (ParseableItem): Werte lassen sich nur typgleich übernehmen —
                // der abweichende Eintrag weicht und die Quelle kommt neu. Invariant: Jeder
                // ParseableItem-Untertyp, der in einer KeyedItemCollection leben kann, trägt
                // eine statische ClassId (sonst wirft MyClassId bewusst laut).
                if (existing is ParseableItem bestehend && sourceItem is ParseableItem quelle
                    && !string.Equals(bestehend.MyClassId, quelle.MyClassId, StringComparison.Ordinal)) {
                    if (!Remove(existing.KeyName, reason)) { return "Entfernen von '" + existing.KeyName + "' fehlgeschlagen"; }
                    if (bestehend is { IsDisposed: false }) { bestehend.Dispose(); }

                    if (!Add(sourceItem, reason)) { return "Hinzufügen von '" + sourceItem.KeyName + "' fehlgeschlagen"; }
                    continue;
                }

                var error = existing.Update(sourceItem);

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
    /// Erzeugt bei der Übernahme (Update) eine eigene Instanz für die Quelle; null übernimmt
    /// die Quell-Instanz. Ableitungen mit besitzergebundenen Items fabrizieren hier ihr eigenes Objekt.
    /// </summary>
    protected virtual TItem? CreateOwnItem(TItem sourceItem) => null;

    /// <summary>
    /// Nach einem abgeschlossenen Update — auch bei Teilfehlern: einmalige Nacharbeit,
    /// z. B. Ansichten auffrischen.
    /// </summary>
    protected virtual void OnUpdateCompleted(ChangeFlags reason) { }

    /// <summary>
    /// Bringt die eigene Reihenfolge (OrderedList) in die Reihenfolge der Quelle; ohne eigene
    /// Reihenfolge eine No-Op.
    /// </summary>
    private void ReorderTo(List<TItem> source) {
        if (OrderedList() is not { } order) { return; }

        for (var ziel = 0; ziel < source.Count; ziel++) {
            if (GetByKey(source[ziel].KeyName) is not { } item || !order.Contains(item)) { continue; }

            var aktuell = order.IndexOf(item);
            if (aktuell != ziel) { Move(aktuell, ziel); }
        }
    }

    /// <summary>
    /// Gleicht die Sammlung granular an: Items, die in der Quelle fehlen, werden
    /// entfernt, neue aufgenommen; geänderte werden als Entfernung + Aufnahme gemeldet,
    /// sodass Add/Remove die Journal-Sätze erzeugen. Inhaltlich unveränderte Items
    /// (erkennbar bei IStringable) erzeugen keinen Journal-Eintrag. Ableitungen mit
    /// granular journallenden Items überschreiben die Routine.
    /// Mit ChangeFlags.UserCommand erzeugen Entfernung und Aufnahme die Journal-Sätze.
    /// Liefert true, wenn mindestens ein Item aufgenommen, entfernt oder geändert wurde.
    /// </summary>
    public virtual bool UpdateChild(IEnumerable<TItem> sourceItems, ChangeFlags reason) {
        if (IsDisposed) { return false; }

        var changed = false;
        var sourceKeys = new HashSet<string>(sourceItems.Select(s => s.KeyName), Internal.Comparer);

        foreach (var keyName in Keys()) {
            if (!sourceKeys.Contains(keyName)) { changed |= Remove(keyName, reason); }
        }

        foreach (var sourceItem in sourceItems) {
            var existing = ExistingOrThis(sourceItem);

            // Neu: als Aufnahme melden
            if (existing is null) { _ = Add(sourceItem, reason); changed = true; continue; }
            // Unverändert und nicht die beobachtete Instanz selbst: kein Journal-Eintrag
            if (!ReferenceEquals(existing, sourceItem)
                && existing is IStringable existingStringable
                && sourceItem is IStringable sourceStringable
                && existingStringable.ParseableItems().FinishParseable() == sourceStringable.ParseableItems().FinishParseable()) { continue; }

            // Entfernung und Aufnahme melden die Journal-Sätze selbst
            _ = Remove(existing.KeyName, reason);
            _ = Add(sourceItem, reason);
            changed = true;
        }

        return changed;
    }

    /// <summary>
    /// Bucht ein Item unter einem neuen Schlüssel um: Die Ablage wechselt, Instanz und
    /// Verdrahtung bleiben. Belegt ein neuerer Eintrag inzwischen den Zielkey, bleibt der
    /// alte bestehen (false). Die Umbenennung selbst wird über das Key-Fragment des Items
    /// gemeldet — die Routine ist deren Anwendepfad und erzeugt keinen eigenen Journal-Satz.
    /// </summary>
    protected bool RenameKey(string oldKey, string newKey) {
        if (IsDisposed) { return false; }

        lock (_mutationLock) {
            if (IsDisposed || !Internal.TryRemove(oldKey, out var item)) { return false; }

            if (Internal.TryAdd(newKey, item)) { return true; }

            // Zielkey inzwischen belegt: Item unter dem alten Key zurücklegen, damit es nicht verloren geht.
            _ = Internal.TryAdd(oldKey, item);
            return false;
        }
    }

    /// <summary>
    /// Benennt das Item zum alten Schlüssel unter dem neuen Schlüssel um (via RenameKey);
    /// beide Schlüssel werden vorab per NormalizeKey normiert, der Vergleich folgt KeyComparer.
    /// Liefert einen Fehlergrund oder string.Empty; identischer oder fehlender Quell-Schlüssel
    /// ist kein Fehler.
    /// </summary>
    public virtual string ChangeKey(string oldKey, string newKey) {
        oldKey = NormalizeKey(oldKey);
        newKey = NormalizeKey(newKey);

        if (Internal.Comparer.Equals(oldKey, newKey)) { return string.Empty; }
        if (IsDisposed || !IsUsable) { return "Sammlung ist verworfen"; }

        if (GetByKey(oldKey) is null) { return string.Empty; }

        return RenameKey(oldKey, newKey) ? string.Empty : "Umbenennen fehlgeschlagen";
    }

    /// <summary>
    /// Normiert einen Schlüssel für ChangeKey; Basis-Standard: unverändert. Ableitungen mit
    /// festen Schreibregeln normieren hier (z. B. Großschreibung).
    /// </summary>
    protected virtual string NormalizeKey(string key) => key;

    /// <summary>
    /// Entfernt Items, die null sind oder sich als leer melden; true, wenn mindestens eines entfernt wurde.
    /// Verlangt, dass der Item-Typ ICanBeEmpty erfüllt; sonst Fehlermeldung und Abbruch.
    /// </summary>
    public bool RemoveNullOrEmpty() {
        if (!typeof(ICanBeEmpty).IsAssignableFrom(typeof(TItem))) {
            Develop.DebugError("RemoveNullOrEmpty verlangt ICanBeEmpty am Item-Typ: " + typeof(TItem).Name);
            return false;
        }

        if (Internal is not { Count: not 0 }) { return false; }

        var remo = Internal.ToArray()
            .Where(pair => pair.Value is null || ((ICanBeEmpty)pair.Value).IsNullOrEmpty())
            .Select(pair => pair.Key)
            .ToList();

        if (remo.Count == 0) { return false; }

        var removedAny = false;

        foreach (var key in remo) {
            while (Internal.ContainsKey(key)) {
                if (Internal.TryRemove(key, out _)) {
                    removedAny = true;
                    break;
                }
                Thread.Sleep(1);
            }
        }

        return removedAny;
    }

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
    /// seine Verwerfungs-Verdrahtung, pflegt den Bestand (OnItemsChanged), löst
    /// ItemAdded aus und meldet die Aufnahme als Journal-Blatt ItemAdd mit
    /// „KeyName|TypeName“ ans Root — direkt unter dem eigenen Segment, ohne
    /// Nav-Satz und ohne Item-Block; die Eigenschaften tragen die Property-Blätter.
    /// Der Journal-Satz und FragmentChanged entstehen nur bei ChangeFlags.UserCommand.
    /// </summary>
    protected virtual void OnItemAdded(TItem item, ChangeFlags reason) {
        RegisterItem(item, reason);

        item.Disposed += Item_Disposed;

        Develop.Diagnose("ItemAdd", $"'{item.KeyName}' reason={reason} feuert={reason.HasFlag(ChangeFlags.UserCommand)}");
        this.Reregister(item);
        OnItemsChanged();

        ItemAdded?.Invoke(this, item);

        if (!reason.HasFlag(ChangeFlags.UserCommand)) { return; }

        OnFragmentChanged(new FragmentChangedEventArgs(this, FragmentTagType.ItemAdd, item));
    }

    /// <summary>
    /// Verdrahtet das Item nach der Aufnahme mit dem Besitzer (z. B. Parent, Kind-Events)
    /// und pflegt eigene Buchhaltung; die Verwerfungs- und Journal-Verdrahtung macht die Basis.
    /// </summary>
    protected virtual void RegisterItem(TItem item, ChangeFlags reason) { }

    /// <summary>
    /// Löst die Verdrahtung des Items (Gegenstück zu RegisterItem).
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
    /// Nach einer erfolgreichen Entfernung: löst die Verdrahtung (UnregisterItem), hebt die
    /// Verdrahtung (Unregister), pflegt den Bestand (OnItemsChanged), löst ItemRemoved aus und meldet die Entfernung
    /// mit Navigationssatz (Nav-Schlüssel = KeyName des Items) und ItemRemove-Blatt
    /// ans Root. Journal-Satz und FragmentChanged entstehen nur bei ChangeFlags.UserCommand.
    /// Mit DisposeOnRemove verwirft die Basis das Item abschließend.
    /// </summary>
    protected virtual void OnItemRemoved(TItem item, ChangeFlags reason) {
        UnregisterItem(item);

        item.Disposed -= Item_Disposed;
        this.Unregister(item);
        OnItemsChanged();

        ItemRemoved?.Invoke(this, item);

        if (reason.HasFlag(ChangeFlags.UserCommand)) {
            var e = new FragmentChangedEventArgs(this, FragmentTagType.ItemRemove, string.Empty)
                .WithNavigation(FragmentTagType.ItemPath, item.KeyName);

            OnFragmentChanged(e);
        }

        if (DisposeOnRemove && item is { IsDisposed: false }) { item.Dispose(); }
    }

    /// <summary>
    /// Reagiert auf die Verwerfung eines Kinds: der Eintrag wird über die
    /// Standard-Entfernung (OnItemRemoving/OnItemRemoved) aus der Ablage genommen.
    /// </summary>
    private void Item_Disposed(object? sender, System.EventArgs e) {
        if (sender is not TItem item) { return; }

        item.Disposed -= Item_Disposed;
        _ = Remove(item.KeyName);
    }

    /// <summary>
    /// Nach jeder Aufnahme, Entfernung oder Positionsänderung: der Bestand bzw.
    /// seine Reihenfolge hat sich geändert; Ableitungen pflegen hier z. B.
    /// abgeleitete Zeiger oder Caches.
    /// </summary>
    protected virtual void OnItemsChanged() { }

    /// <summary>
    /// Löst das FragmentChanged-Event mit den fertigen Argumenten aus (Pendant zu PropertyChanged); nach dem Verwerfen oder während einer Unterdrückung wird nicht mehr versendet.
    /// </summary>
    public virtual void OnFragmentChanged(FragmentChangedEventArgs e) {
        if (IsDisposed || EventSuppressor.IsSuppressed) { return; }

        FragmentChanged?.Invoke(this, e);
    }

    /// <summary>
    /// Reicht eine Item-Änderung mit eigenem Navigationssatz (ItemPath, Key des
    /// Kindes je Ereignis frisch gelesen) eine Ebene weiter — das Root erhält ihn
    /// unmittelbar vor dem Blatt-Satz.
    /// </summary>
    public virtual void ChildFragmentChanged(object? sender, FragmentChangedEventArgs e) {
        if (IsDisposed) { return; }

        // Nur das Blatt liefert seinen Blatt-Satz; diese Stufe feuert mit ihrem
        // eigenen Navigationssatz weiter.
        FragmentChanged?.Invoke(this, e.WithNavigation(FragmentTagType.ItemPath, FragmentChangedEventArgs.SenderKey(sender)));
    }

    /// <summary>
    /// Schreibt die Items als Liste: ein ItemList-Satz (ListKeyObject), darunter je Item
    /// ein ItemAdd-Kopf („KeyName|TypeName“) und darunter der Item-Block. Reihenfolge =
    /// SaveOrder().
    /// </summary>
    public virtual bool SerializeCore(Stream stream, int depth) {
        if (IsDisposed) { return true; }

        return FragmentRecord.Append(stream, depth, FragmentTagType.ItemList, SaveOrder());
    }

    /// <summary>
    /// Die Schreib-Reihenfolge der ItemList beim Serialisieren; Basis-Standard: ToList().
    /// Ableitungen mit Speicher-Reihenfolge (z. B. ZOrder) oder Teilmengen überschreiben die Routine.
    /// </summary>
    protected virtual List<TItem> SaveOrder() => ToList();

    /// <summary>
    /// Verarbeitet die Listen- und Journal-Sätze der Sammlung: Nav-Sätze (Content =
    /// Schlüssel) wenden den Block eine Ebene tiefer granular auf den benannten
    /// Eintrag an, ItemList liest die ganze Liste; Add- und Remove-Blätter
    /// stammen aus Journal-Fragmenten, nie aus der Voll-Speicherung (das Add-Blatt
    /// trägt „KeyName|TypeName“); alles andere wird übersprungen.
    /// </summary>
    public virtual bool DeserializeThis(Stream stream, FragmentRecord record) {
        if (IsDisposed) {
            // Verwerfen-Race (Dispose mitten im Nachspielen): Der Empfänger nimmt
            // keine Daten mehr an; den Block still enden lassen, statt einen
            // Lesefehler vorzutäuschen, der den Stand einfrieren würde.
            return true;
        }

        // Journal-Nav-Satz (Content = Schlüssel statt Liste): den Block eine Ebene
        // tiefer auf den benannten Eintrag anwenden. Leerer Key = Segmenteintritt
        // des Übergeordneten: die Folge-Sätze gehören dieser Ebene und werden
        // dort gelesen (Granular-Navs tragen den Item-Schlüssel).
        if (record.TagType == FragmentTagType.ItemPath && record.DataType == FragmentDataType.String) {
            return record.StringContent is { Length: > 0 }
                ? ApplySubItem(stream, record)
                : this.Deserialize(stream, record.Depth + 1);
        }

        // Die ganze Liste lesen und per Update angleichen: bestehende Instanzen
        // behalten ihre Identität, Überbleibsel werden entfernt.
        if (record.TagType == FragmentTagType.ItemList) {
            if (FragmentStoreableExtension.DeserializeList<TItem>(stream, record.Depth, first => CreateItem(first)) is not { } items) { return false; }

            var upFehler = Update(items, ChangeFlags.None);

            if (upFehler is { Length: > 0 }) {
                Develop.Message(ErrorType.Error, this, ImageCode.Warnung, $"Liste nicht vollständig übernommen von {GetType().Name} ({record.ValueId}): {upFehler}");
                return false;
            }

            return true;
        }

        // Teil-Bestand eines Daten-Chunks: nur den Bestand des eigenen Chunks
        // angleichen; Items anderer Chunks bleiben unberührt.
        if (record.TagType == FragmentTagType.ItemListChunk) {
            if (FragmentStoreableExtension.DeserializeList<TItem>(stream, record.Depth, first => CreateItem(first)) is not { } items) { return false; }

            var chunkFehler = UpdateChunk(items, record.StringContent);

            if (chunkFehler is { Length: > 0 }) {
                Develop.Message(ErrorType.Error, this, ImageCode.Warnung, $"Chunk '{record.StringContent}' nicht vollständig übernommen von {GetType().Name} ({record.ValueId}): {chunkFehler}");
                return false;
            }

            return true;
        }

        if (record.TagType == FragmentTagType.ItemAdd) {
            return ApplyItemAdd(record.KeyNameContent, record.TypeContent);
        }

        if (record.TagType == FragmentTagType.ItemRemove) {
            return ApplyItemRemove(record.StringContent);
        }

        // Übrige (unbekannte) Satz-Typen überspringen.
        return true;
    }

    /// <summary>
    /// Übernimmt ein Journal-Add-Blatt „KeyName|TypeName“: der Eintrag wird über die Fabrik
    /// (CreateItem) idempotent erzeugt und still aufgenommen (ChangeFlags.None — das Nachspielen
    /// eines fremden Journals erzeugt kein Echo). Liefert die Fabrik null, wird das Blatt still
    /// konsumiert; hängt die Fabrik das Item selbst an, wird das erkannt und als angewendet gewertet.
    /// </summary>
    protected virtual bool ApplyItemAdd(string keyName, string typeName) {
        if (GetByKey(keyName) is not null) { return true; }

        if (CreateItem(keyName, typeName) is not { } neu) { return true; }

        return ApplyItemAdd(neu, "Update aus Journal");
    }

    /// <summary>
    /// Erzeugt das Item zum ItemAdd-Kopf („KeyName|TypeName“) eines Listen-Segments.
    /// </summary>
    protected virtual TItem? CreateItem(FragmentRecord first) => CreateItem(first.KeyNameContent, first.TypeContent);

    /// <summary>
    /// Übernimmt ein deserialisiertes Item aus einem Journal-Add-Blatt: fehlt der
    /// Eintrag, wird er still aufgenommen (ChangeFlags.None — das Nachspielen eines
    /// fremden Journals erzeugt kein Echo); sonst behält die bestehende Instanz ihre
    /// Identität (Werte per UpdateExistingItem übernommen, ein Fehlergrund ergibt false).
    /// CreateItem bereits angehängte Instanzen gelten als angewendet.
    /// </summary>
    /// <param name="item">Das deserialisierte Item.</param>
    /// <param name="comment">Grund der Übernahme für die Änderungs-Meldungen der Ableitungen.</param>
    protected bool ApplyItemAdd(TItem item, string comment) {
        if (string.IsNullOrEmpty(item.KeyName)) { return false; }

        var existing = GetByKey(item.KeyName);

        if (ReferenceEquals(existing, item)) { return true; }

        if (existing is not null) {
            return UpdateExistingItem(existing, item, comment) is { Length: 0 };
        }

        return Add(item, ChangeFlags.None);
    }

    /// <summary>
    /// Standard-Hook der Item-Übernahme: übernimmt den Quell-Stand auf den
    /// bestehenden Eintrag. Ableitungen können hier z. B. Änderungs-Zeitstempel
    /// vergleichen, um ältere Quellstände zu ignorieren, und melden ihre
    /// Änderungen mit comment als Grund.
    /// </summary>
    /// <param name="existing">Der bestehende Eintrag.</param>
    /// <param name="quelle">Die Quelle, deren Inhalte übernommen werden.</param>
    /// <param name="comment">Grund der Übernahme für die Änderungs-Meldungen.</param>
    public virtual string UpdateExistingItem(TItem existing, TItem quelle, string comment) => existing.Update(quelle);

    /// <summary>
    /// Gleicht den Teil-Bestand eines Daten-Chunks an (ItemListChunk): Items des
    /// Chunks werden aufgenommen bzw. übernommen; Bestand mit gleichem Chunk-Wert,
    /// der im Chunk fehlt, wird entfernt. Items ohne Chunk-Wert und Bestand
    /// anderer Chunks bleiben unberührt.
    /// </summary>
    private string UpdateChunk(ReadOnlyCollection<TItem> items, string chunkId) {
        if (IsDisposed) { return "Sammlung ist verworfen"; }

        var chunkKeys = new HashSet<string>(items.Select(s => s.KeyName), Internal.Comparer);

        foreach (var item in items) {
            var vorhandenen = GetByKey(item.KeyName);
            if (vorhandenen is { IsDisposed: false }) { Develop.Diagnose("UpdateChunk", $"Zeile {item.KeyName} wird per Update überschrieben (Chunk {chunkId})."); }

            if (!ApplyItemAdd(item, "Update aus Chunk-Datei")) {
                var grund = "Hinzufügen von '" + item.KeyName + "' fehlgeschlagen";
                return grund;
            }
        }

        List<TItem> obsolete = [];

        foreach (var keyName in Keys()) {
            if (chunkKeys.Contains(keyName)) { continue; }

            if (!Internal.TryGetValue(keyName, out var item) || item is not IHasChunkValue hasChunkValue ||
                !string.Equals(hasChunkValue.ChunkId(), chunkId, StringComparison.OrdinalIgnoreCase)) { continue; }

            if (!Remove(keyName)) { return "Entfernen von '" + keyName + "' fehlgeschlagen"; }

            obsolete.Add(item);
        }

        foreach (var item in obsolete) {
            if (item is { IsDisposed: false }) { item.Dispose(); }
        }

        return string.Empty;
    }

    /// <summary>
    /// Wendet eine Entfernung aus einem Journal-Block an; true, auch wenn der Eintrag
    /// fehlt. Ableitungen überschreiben die Routine, um z. B. still zu entfernen.
    /// </summary>
    protected virtual bool ApplyItemRemove(string keyName) {
        if (IsDisposed || GetByKey(keyName) is null) { return true; }


        var removed = Remove(keyName, ChangeFlags.None);


        return removed;
    }

    /// <summary>
    /// Liefert das Item zum Schlüssel eines Journal-Blocks; fehlt es, wird es über die Fabrik
    /// erzeugt und still aufgenommen (ChangeFlags.None). Liefert die Fabrik null, liefert die
    /// Routine null.
    /// </summary>
    protected virtual TItem? GetOrCreateItem(string keyName) {
        if (GetByKey(keyName) is { } item) { return item; }

        return CreateItem(keyName, string.Empty) is not { } neu || !Add(neu, ChangeFlags.None) ? null : neu;
    }

    /// <summary>
    /// Wendet einen Journal-Block an (Nav-Satz mit Schlüssel + tiefere Sätze): Der
    /// erste Blocksatz entscheidet — ItemRemove entfernt den benannten Eintrag,
    /// ein ItemAdd des eigenen Schlüssels übernimmt den benannten Eintrag, ein
    /// ItemAdd eines anderen Schlüssels gehört einem Eintrag des Kindes und wird
    /// eine Ebene tiefer gereicht, übrige Sätze gehen als Property-Block direkt
    /// auf den Eintrag; fehlt er, wird er über GetOrCreateItem beschafft. Ein
    /// leerer Block wird übersprungen.
    /// </summary>
    protected bool ApplySubItem(Stream stream, FragmentRecord record) {
        // Ersten Blocksatz vorab lesen: Journal-Blatt oder Property-Satz; danach zurückschauen.
        var blockStart = stream.Position;
        FragmentRecord? firstLeaf = FragmentRecord.TryReadNext(stream, record.Depth + 1);
        stream.Position = blockStart;

        if (firstLeaf is null) { return true; }

        if (firstLeaf is { TagType: FragmentTagType.ItemRemove }) {
            return ApplyItemRemove(record.StringContent);
        }

        if (firstLeaf is { TagType: FragmentTagType.ItemAdd } addLeaf && string.Equals(addLeaf.KeyNameContent, record.StringContent, StringComparison.OrdinalIgnoreCase)) {
            return ApplyItemAdd(record.StringContent, addLeaf.TypeContent);
        }

        // Property-Journal oder Enkel-ItemAdd: Eintrag beschaffen, notfalls erzeugen,
        // Block an das Eintrag-Objekt weiterreichen. Fehlt der Eintrag (kein
        // Auto-Create — nur Add-Blätter erzeugen), muss der Block dennoch konsumiert
        // werden, damit der Stream nicht versetzt weiterliest.
        if (GetOrCreateItem(record.StringContent) is not { } item) {
            Develop.Diagnose("ApplySubItem", $"Eintrag '{record.StringContent}' fehlt — Block ({firstLeaf.ValueId}) wird fallen gelassen. Stack: {Develop.DiagStack()}");
            // Block konsumieren: alle Sätze tiefer als der Nav-Satz gehören zum
            // fehlenden Eintrag; der Stream bleibt vor dem nächsten Satz der
            // eigenen Ebene stehen, damit die Folgeblöcke korrekt lesen.
            while (true) {
                var pos = stream.Position;

                if (FragmentRecord.TryReadNext(stream) is not { } skip) { stream.Position = pos; break; }

                if (skip.Depth <= record.Depth) { stream.Position = pos; break; }
            }

            return true;
        }

        return item.Deserialize(stream, record.Depth + 1);
    }

    #endregion

    #region Fragment-Pfad-Namen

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
