// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.Collections.Concurrent;
using System.Threading;

namespace BlueBasics.Interfaces;

/// <summary>
/// EventArgs für das LiveInstanceCache{T}.Added-Event. Hält die
/// neu erzeugte Live-Instanz bereit.
/// </summary>
public sealed class LiveInstanceEventArgs<T> : System.EventArgs {

    #region Constructors

    public LiveInstanceEventArgs(T instance) => Instance = instance;

    #endregion

    #region Properties

    /// <summary>
    /// Die neu erzeugte und registrierte Live-Instanz.
    /// </summary>
    public T Instance { get; }

    #endregion
}

/// <summary>
/// Abstrakte Basisklasse für Objekte mit eigenem Register lebender Instanzen
/// (z. B. <c>ConnectedFormula</c>, <c>Table</c>). Stellt pro Typ
/// das statische LiveInstances-Register (protected), das moderne
/// Added-Event, einen Snapshot-Zugriff über AllInstances,
/// das Sync-Root AllFilesLocker sowie die Race-Safe-Factory
/// GetOrCreate bereit.
/// </summary>
/// <remarks>
/// Da statisch abstrakte Member nur in Interfaces, nicht aber in Klassen
/// erlaubt sind, wird der Typ-spezifische Zustand (Register, Event)
/// als statische Member auf dem generischen Typ
/// <c>LiveInstanceCache&lt;T&gt;</c> untergebracht — jedes <c>T</c> erhält
/// dadurch seine eigenen statischen Felder. Die konkrete Klasse implementiert
/// ihre eigene <c>Get(string key)</c>-Methode und ruft darin
/// GetOrCreate mit ihrer typspezifischen Factory auf.
/// </remarks>
/// <typeparam name="T">Der konkrete Live-Typ. Muss selbst
/// LiveInstanceCache{T} erben (CRTP) und zusätzlich
/// IDisposableExtended sowie IHasKeyName
/// implementieren. Bei Vererbungshierarchien gibt der ableitende
/// Basistyp den Typ-Parameter vor.</typeparam>
public abstract class LiveInstanceCache<T> where T : LiveInstanceCache<T>, IDisposableExtended, IHasKeyName {

    #region Fields

    /// <summary>
    /// Sync-Root für Snapshot-Erzeugung über LiveInstances; AllInstances
    /// sperrt darüber. Die Threadsicherheit des ConcurrentDictionary selbst
    /// bleibt erhalten — das Lock serialisiert nur mit kritischen
    /// Registrierungs-Abschnitten (z. B. Table.Get).
    /// </summary>
    public static readonly object AllFilesLocker = new();

    // Das Schloss bleibt erhalten, solange ein Aufrufer lädt oder darauf wartet.
    private static readonly Dictionary<string, (object Locker, int Users)> _loadLocks = new(StringComparer.OrdinalIgnoreCase);

    private static readonly object _loadLocksLocker = new();

    #endregion

    #region Events

    /// <summary>
    /// Wird ausgelöst, sobald eine neue Live-Instanz erzeugt und im Register
    /// eingetragen wurde. Ersetzt bei früheren ObservableCollection-basierten
    /// Implementierungen das <c>CollectionChanged</c>-Event. Moderne
    /// EventHandler-Signatur — der Sender ist <c>null</c>, die Instanz steckt
    /// in LiveInstanceEventArgs{T}.Instance. Ausgelöst wird es
    /// über OnAdded aus GetOrCreate nach der
    /// erfolgreichen Konstruktion und Registrierung.
    /// <para>
    /// <b>Achtung — Subscriber-Leak:</b> Da es sich um ein statisches Event
    /// handelt, hält es starke Referenzen auf jeden Subscriber. Instanz-Handler
    /// (z. B. aus Forms) müssen zwingend in <c>Dispose</c> via
    /// <c>Added -= Handler</c> abgemeldet werden, sonst wird der Subscriber
    /// niemals garbage-collected. Bevorzugt werden statische Handler-Methoden
    /// verwendet, die von sich aus nicht leaken.
    /// </para>
    /// </summary>
    public static event EventHandler<LiveInstanceEventArgs<T>>? Added;

    #endregion

    #region Properties

    /// <summary>
    /// Eigenes Register aller lebenden Instanzen dieses Typs, geordnet nach
    /// KeyName. Schlüsselseitig Case-Insensitive
    /// (StringComparer.OrdinalIgnoreCase). Protected —
    /// externe Aufrufer nutzen AllInstances.
    /// </summary>
    protected static ConcurrentDictionary<string, T> LiveInstances { get; } = new(StringComparer.OrdinalIgnoreCase);

    protected virtual bool IsReady => true;

    #endregion

    #region Methods

    /// <summary>
    /// Momentaufnahme aller im Register eingetragenen Instanzen als Kopie;
    /// bereits disposed Einträge werden ausgefiltert. Jeder Verbraucher
    /// arbeitet auf dieser Liste, damit das Register parallel weiterändern darf.
    /// </summary>
    public static List<T> AllInstances() {
        lock (AllFilesLocker) {
            List<T> result = [];
            foreach (var instance in LiveInstances.Values) {
                if (instance is { IsDisposed: false, IsReady: true }) { result.Add(instance); }
            }
            return result;
        }
    }

    /// <summary>
    /// Holt eine bestehende oder erstellt eine neue Live-Instanz für den
    /// angegebenen Key. Race-Safe: konstruieren zwei Threads gleichzeitig eine
    /// Instanz für denselben Key, serialisiert ein Per-Key-Lock die Konstruktion.
    /// Der Key wird nur einmal erzeugt, beide Aufrufer erhalten dieselbe Instanz.
    /// Gibt <c>null</c> zurück, wenn <paramref name="key" /> leer ist oder die
    /// Factory keine Instanz erzeugen kann (z. B. Datei nicht gefunden).
    /// </summary>
    /// <param name="key">KeyName bzw. Dateiname der zu holenden Instanz.</param>
    /// <param name="factory">Lädt die Instanz beim ersten Zugriff. Nur die endgültige Instanz löst Added aus.</param>
    /// <param name="wait">Bei verschachtelten Ladevorgängen gegenseitiges Warten vermeiden.</param>
    protected static T? GetOrCreate(string key, Func<string, T?> factory, bool wait) {
        if (string.IsNullOrEmpty(key)) { return null; }

        // Bereits geladene Instanzen ohne erneute Dateisuche liefern.
        if (LiveInstances.TryGetValue(key, out var existing) && !existing.IsDisposed && existing.IsReady) { return existing; }

        object perKeyLock;
        lock (_loadLocksLocker) {
            if (!_loadLocks.TryGetValue(key, out var entry)) {
                entry = (new object(), 0);
            } else if (!wait || Monitor.IsEntered(entry.Locker)) {
                return null;
            }
            perKeyLock = entry.Locker;
            _loadLocks[key] = (perKeyLock, entry.Users + 1);
        }

        try {
            lock (perKeyLock) {
                // Verworfene Instanzen nur entfernen, wenn noch genau diese hinterlegt ist.
                if (LiveInstances.TryGetValue(key, out var raceWinner)) {
                    if (!raceWinner.IsDisposed) { return raceWinner.IsReady ? raceWinner : null; }
                    LiveInstances.TryRemove(new KeyValuePair<string, T>(key, raceWinner));
                }

                var created = factory(key);
                if (created is null) { return null; }

                var winner = LiveInstances.GetOrAdd(key, created);
                if (!ReferenceEquals(winner, created)) {
                    created.Dispose();
                } else {
                    OnAdded(winner);
                }
                return winner;
            }
        } finally {
            lock (_loadLocksLocker) {
                var users = _loadLocks[key].Users - 1;
                if (users == 0) {
                    _loadLocks.Remove(key);
                } else {
                    _loadLocks[key] = (perKeyLock, users);
                }
            }
        }
    }

    /// <summary>
    /// Holt eine bestehende oder erzeugt eine neue Live-Instanz für den
    /// angegebenen Key, ohne dass der Aufrufer eine Factory übergeben muss —
    /// die Konstruktion erfolgt über den statisch abstrakten Member
    /// ICreateByKey{T}.Create von <typeparamref name="TDerived" />.
    /// </summary>
    /// <remarks>
    /// Gedacht für Vererbungshierarchien, bei denen der
    /// Typparameter von LiveInstanceCache{T} nicht der
    /// konkrete zu erzeugende Typ ist: <typeparamref name="TDerived" /> ist
    /// der Subtyp, <typeparamref name="T" /> der vom Cache verwaltete Basistyp.
    /// Die eigentliche Race-Safe-Logik übernimmt
    /// GetOrCreate mit der Factory des Typs. Diese Überladung
    /// reicht <c><typeparamref name="TDerived" />.Create</c> als Factory durch
    /// und wandelt das Ergebnis typsicher zurück.
    /// </remarks>
    /// <typeparam name="TDerived">Der konkret zu erzeugende Typ. Muss von
    /// <typeparamref name="T" /> abgeleitet sein und
    /// ICreateByKey{TDerived} implementieren, damit die
    /// Factory statisch aufgerufen werden kann.</typeparam>
    /// <param name="key">KeyName bzw. Dateiname der zu holenden Instanz.</param>
    /// <returns>Die bestehende oder neu erzeugte Instanz vom Typ
    /// <typeparamref name="TDerived" /> oder <c>null</c>, wenn der Key leer ist,
    /// im Cache eine Instanz eines anderen Typs liegt oder
    /// <c>TDerived.Create</c> keine Instanz erzeugen konnte.</returns>
    /// <param name="wait">True, wenn auf einen anderen Ladevorgang gewartet werden darf.</param>
    protected static TDerived? GetOrCreate<TDerived>(string key, bool wait) where TDerived : T, ICreateByKey<TDerived>
        => GetOrCreate(key, TDerived.Create, wait) as TDerived;

    /// <summary>
    /// Löst das Added-Event aus. Wird aus GetOrCreate
    /// nach der erfolgreichen Registrierung aufgerufen — nicht mehr aus dem
    /// Konstruktor der konkreten Klasse. Aufrufer, die eine Instanz direkt per
    /// <c>new</c> erzeugen (außerhalb von GetOrCreate), müssen
    /// OnAdded selbst auslösen.
    /// </summary>
    protected static void OnAdded(T instance) => Added?.Invoke(null, new LiveInstanceEventArgs<T>(instance));

    #endregion
}