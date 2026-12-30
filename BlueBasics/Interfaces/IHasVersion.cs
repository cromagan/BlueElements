// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueBasics.Classes;

namespace BlueBasics.Interfaces;

public interface IHasVersion : IHasKeyName {

    #region Properties

    int Version { get; }

    #endregion
}

public static class IHasVersionExtension {

    #region Methods

    public static string DefaultItemToControlName(this IHasVersion item, string? parentNameHash) =>
        $"{item.KeyName}-{item.Version}-{parentNameHash ?? "[UNKNOWN]"}";

    /// <summary>
    /// Erhöht die Layoutversion außerhalb der Initialisierung und des Parsens.
    /// </summary>
    public static void RaiseVersion<T>(this T item, ref int version) where T : ParseableItem, IHasVersion {
        if (item.IsEventsSuppressed) {
            return;
        }

        int current;
        do {
            current = System.Threading.Volatile.Read(ref version);
        } while (System.Threading.Interlocked.CompareExchange(ref version, current == int.MaxValue ? 1 : current + 1, current) != current);
    }

    #endregion
}
