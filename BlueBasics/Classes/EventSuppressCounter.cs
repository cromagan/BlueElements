// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.Threading;

namespace BlueBasics.Classes;

/// <summary>
/// Zähler der aktiven Event-Unterdrückungen; Werte größer 0 schalten die Feuerstellen stumm.
/// Verschachtelbar: jedes Suppress braucht ein Resume. Er dient der Konstruktions-,
/// Initialisierungs- und Übernahme-Unterdrückung (ISupportInitialize);
/// Daten-Änderungen steuern ihre Events stattdessen über ChangeFlags an der Schreibstelle.
/// Über RegisterChild/UnregisterChild — verdrahtet zusammen mit dem Event-Bubbling per
/// Register — hängt ein Zähler an seinen Eltern-Zähler: Ein Knoten gilt als unterdrückt,
/// solange er selbst oder ein Vorfahre aktive Unterdrückungen trägt. Verdrahtete Kinder
/// sind damit automatisch nachgezogen, ohne dass Suppress/Resume den Baum ablaufen muss;
/// Checks sind O(Tiefe), Suppress/Resume und Verdrahtung sind O(1).
/// </summary>
public sealed class EventSuppressCounter {

    #region Fields

    /// <summary>
    /// Eigene aktive Unterdrückungen dieses Knotens (ohne geerbte der Vorfahren).
    /// </summary>
    private int _count;

    /// <summary>
    /// Verdrahteter Eltern-Zähler; die Unterdrückung wird über die Eltern-Kette geerbt.
    /// Nur RegisterChild/UnregisterChild schreiben den Zeiger (Load-/Verdrahtungs-Thread),
    /// IsSuppressed liest ihn nebenläufig — ein transienter Fehl-/Mehrtreffer ist
    /// unkritisch, da die Verdrahtung mit dem Event-Bubbling gesetzt wird.
    /// </summary>
    private volatile EventSuppressCounter? _parent;

    #endregion

    #region Properties

    /// <summary>
    /// Zeigt an, ob Events aktuell unterdrückt sind — bei diesem Knoten selbst
    /// oder bei einem seiner verdrahteten Vorfahren.
    /// </summary>
    public bool IsSuppressed {
        get {
            var c = this;
            while (c is not null) {
                if (Volatile.Read(ref c._count) > 0) { return true; }
                c = c._parent;
            }

            return false;
        }
    }

    #endregion

    #region Methods

    /// <summary>
    /// Erhöht den eigenen Zähler; verdrahtete Kinder erben die Unterdrückung
    /// über die Eltern-Kette, ohne dass eine Kaskade nötig wäre.
    /// </summary>
    public void Suppress() => Interlocked.Increment(ref _count);

    /// <summary>
    /// Verringert den eigenen Zähler (bleibt bei 0 stehen). Liefert true, wenn der
    /// eigene Zähler dadurch 0 erreicht hat.
    /// </summary>
    public bool Resume() {
        while (true) {
            var aktuell = Volatile.Read(ref _count);

            if (aktuell <= 0) { return false; }

            if (Interlocked.CompareExchange(ref _count, aktuell - 1, aktuell) == aktuell) {
                return aktuell - 1 == 0;
            }
        }
    }

    /// <summary>
    /// Verdrahtet einen Kind-Zähler; bereits verdrahtete bleiben wirkungslos.
    /// Läuft im Teilbaum des Elternteils eine Unterdrückung, gilt das Kind über die
    /// Eltern-Kette automatisch als unterdrückt.
    /// </summary>
    public void RegisterChild(EventSuppressCounter? child) {
        if (child is null || child == this) { return; }

        if (child._parent is not null) { return; }

        child._parent = this;
    }

    /// <summary>
    /// Löst die Verdrahtung eines Kind-Zählers; das Kind erbt danach keine
    /// Unterdrückungen mehr von diesem Zweig.
    /// </summary>
    public void UnregisterChild(EventSuppressCounter? child) {
        if (child is null) { return; }

        // Nur lösen, wenn dieses Objekt wirklich der eingetragene Elternteil ist.
        if (ReferenceEquals(child._parent, this)) { child._parent = null; }
    }

    #endregion
}
