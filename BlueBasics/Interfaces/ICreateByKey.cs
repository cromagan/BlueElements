// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

namespace BlueBasics.Interfaces;

/// <summary>
/// Markiert Typen, die sich über einen Schlüssel (z. B. Dateipfad oder
/// Tabellennamen) neu erzeugen können. Wird zusammen mit
/// LiveInstanceCache{T}.GetOrCreate{TDerived} genutzt, damit der
/// Cache eine neue Instanz ohne explizit übergebene Factory erzeugen kann —
/// die typspezifische Konstruktion erfolgt über den statisch abstrakten
/// Member Create.
/// </summary>
/// <typeparam name="T">Der konkrete Typ, den Create liefert.
/// Identisch mit dem implementierenden Typ (CRTP).</typeparam>
public interface ICreateByKey<T> where T : class {

    #region Methods

    /// <summary>
    /// Erzeugt eine neue Instanz von <typeparamref name="T" /> für den
    /// angegebenen Schlüssel. Wird von
    /// LiveInstanceCache{T}.GetOrCreate{TDerived} nur bei einem
    /// Cache-Miss aufgerufen. Der Konstruktor trägt sich selbst in
    /// LiveInstanceCache{T}.LiveInstances ein.
    /// </summary>
    /// <param name="key">Schlüssel (z. B. Dateipfad oder Tabellenname), für den
    /// eine Instanz erzeugt werden soll.</param>
    /// <returns>Die neue Instanz oder <c>null</c>, wenn für den Key keine
    /// erzeugt werden kann (z. B. Datei nicht gefunden).</returns>
    static abstract T? Create(string key);

    #endregion
}
