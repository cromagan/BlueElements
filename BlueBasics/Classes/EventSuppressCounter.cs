// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.Threading;

namespace BlueBasics.Classes;

/// <summary>
/// Zähler der aktiven Event-Unterdrückungen; Werte größer 0 schalten die Feuerstellen stumm.
/// Verschachtelbar: jedes Suppress braucht ein Resume. Er dient der Konstruktions-,
/// Initialisierungs- und Übernahme-Unterdrückung (ISupportInitialize);
/// Daten-Änderungen steuern ihre Events stattdessen über ChangeFlags an der Schreibstelle.
/// Über RegisterChild/UnregisterChild — verdrahtet zusammen mit dem Event-Bubbling per
/// Register — kaskadiert ein Suppress an alle Kinder; Kinder, die während einer aktiven
/// Unterdrückung verdrahtet werden, werden nachgezogen.
/// </summary>
public sealed class EventSuppressCounter {

    #region Fields

    private int _count;

    /// <summary>
    /// Verdrahtete Kind-Zähler; ein Suppress/Resume des eigenen Zählers reicht an sie weiter.
    /// Die Liste wird über mehrere Threads gelesen (Suppress/Resume im Refresh- und
    /// Chunk-Load-Thread) und parallel verdrahtet (RegisterChild/UnregisterChild beim
    /// Anlegen und Verwerfen von Items) — jede Enumeration läuft daher über einen Snapshot.
    /// </summary>
    private readonly object _childrenLock = new();

    private List<EventSuppressCounter> _children = [];

    #endregion

    #region Properties

    /// <summary>
    /// Zeigt an, ob Events aktuell unterdrückt sind.
    /// </summary>
    public bool IsSuppressed => Volatile.Read(ref _count) > 0;

    #endregion

    #region Methods

    /// <summary>
    /// Erhöht den Zähler und reicht die Unterdrückung an die verdrahteten Kinder weiter.
    /// </summary>
    public void Suppress() {
        Interlocked.Increment(ref _count);
        foreach (var child in ChildrenSnapshot()) { child.Suppress(); }
    }

    /// <summary>
    /// Verringert den Zähler (bleibt bei 0 stehen) und hebt die Weiterreichung bei den
    /// Kindern auf. Liefert true, wenn der Zähler dadurch 0 erreicht hat.
    /// </summary>
    public bool Resume() {
        while (true) {
            var aktuell = Volatile.Read(ref _count);

            if (aktuell <= 0) { return false; }

            if (Interlocked.CompareExchange(ref _count, aktuell - 1, aktuell) == aktuell) {
                foreach (var child in ChildrenSnapshot()) { _ = child.Resume(); }
                return aktuell - 1 == 0;
            }
        }
    }

    /// <summary>
    /// Verdrahtet einen Kind-Zähler; bereits verdrahtete bleiben wirkungslos. Läuft der
    /// eigene Zähler, wird das Kind direkt nachgezogen.
    /// </summary>
    public void RegisterChild(EventSuppressCounter? child) {
        if (child is null || child == this) { return; }

        lock (_childrenLock) {
            if (_children.Contains(child)) { return; }

            _children.Add(child);
        }

        if (IsSuppressed) { child.Suppress(); }
    }

    /// <summary>
    /// Löst die Verdrahtung eines Kind-Zählers; läuft der eigene Zähler, wird die
    /// Weiterreichung beim Kind aufgehoben.
    /// </summary>
    public void UnregisterChild(EventSuppressCounter? child) {
        if (child is null) { return; }

        lock (_childrenLock) {
            if (!_children.Remove(child)) { return; }
        }

        if (IsSuppressed) { _ = child.Resume(); }
    }

    /// <summary>
    /// Liefert eine stabile Momentaufnahme der Kinder; Suppress/Resume rufen die
    /// Kinder außerhalb des Locks auf, damit keine Verkettung im Lock läuft.
    /// </summary>
    private EventSuppressCounter[] ChildrenSnapshot() {
        lock (_childrenLock) {
            return [.. _children];
        }
    }

    #endregion
}
