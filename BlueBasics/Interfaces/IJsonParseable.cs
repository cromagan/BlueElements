// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.ComponentModel;

namespace BlueBasics.Interfaces;

/// <summary>
/// Pendant zu IParseable für die JSON-basierten Serialisierungs-Routinen.
/// Wird parallel zu IParseable implementiert - beide Schnittstellen können
/// koexistieren, ohne sich gegenseitig zu beeinflussen. Die klassischen Routinen
/// (IParseable.ParseThis usw.) bleiben unangetastet.
/// </summary>
public interface IJsonParseable : IJsonStringable {

    #region Methods

    /// <summary>
    /// Wird nach dem Parsen aller Keys aufgerufen und ermöglicht
    /// abschließende Validierungen und Reparaturen. Pendant zu
    /// IParseable.ParseFinished.
    /// </summary>
    /// <param name="parsed">Das komplette JSON-Objekt, das ursprünglich übergeben wurde.</param>
    void ParseFinishedJson(JsonObject parsed);

    /// <summary>
    /// Übernimmt den Zustand aus dem übergebenen <paramref name="json" />.
    /// Pendant zu IJsonStringable.ParseableJson — selbe Spiegel-Richtung:
    /// die Implementierung liest ihre eigenen Keys direkt (z.B.
    /// <c>Drehwinkel = json.GetInt("rotation");</c>) und reicht das gleiche
    /// <paramref name="json" /> anschließend an <c>base.ParseJson(json)</c> weiter.
    /// Damit funktioniert auch ein Partial-Update (<c>{ "rotation": 45 }</c>)
    /// automatisch — alle nicht vorhandenen Keys werden schlicht übersprungen.
    /// Keys sind stets kleingeschrieben.
    /// </summary>
    void ParseJson(JsonObject json);

    #endregion
}

/// <summary>
/// Statische Erweiterungsmethoden für IJsonParseable.
/// Pendant zur ParseableExtension für die klassische
/// String-basierte Serialisierung.
/// </summary>
public static class JsonParseableExtension {

    #region Methods

    /// <summary>
    /// Deserialisiert das übergebene JsonElement in das Zielobjekt,
    /// indem es in ein JsonObject konvertiert (Keys auf
    /// Kleinschreibung normalisiert) und einmalig an
    /// IJsonParseable.ParseJson übergeben wird.
    /// Am Ende wird IJsonParseable.ParseFinishedJson aufgerufen.
    /// </summary>
    public static void ParseJson(this IJsonParseable parsable, JsonElement toParse) {
        if (toParse.ValueKind != JsonValueKind.Object) { return; }

        var jo = new JsonObject();
        foreach (var pair in toParse.EnumerateObject()) {
            jo[pair.Name.ToLowerInvariant()] = pair.Value.ToJsonNode();
        }

        parsable.ParseJson(jo);
        parsable.ParseFinishedJson(jo);
    }

    /// <summary>
    /// Pendant zu ParseJson(IJsonParseable, JsonElement) für
    /// Aufrufer, die bereits ein JsonObject haben. Ruft
    /// IJsonParseable.ParseJson direkt auf und reicht das
    /// gleiche Objekt an IJsonParseable.ParseFinishedJson weiter.
    /// </summary>
    public static void ParseJson(this IJsonParseable parsable, JsonObject toParse) {
        if (parsable is ISupportInitialize pi) { pi.BeginInit(); }
        try {
            parsable.ParseJson(toParse);
            parsable.ParseFinishedJson(toParse);
        } finally {
            if (parsable is ISupportInitialize pi2) { pi2.EndInit(); }
        }
    }

    /// <summary>
    /// Pendant zu ParseJson(IJsonParseable, JsonObject) für
    /// Aufrufer, die den JSON-Text als String haben. Ungültige oder leere
    /// Eingaben (auch Alt-Format) werden stillschweigend ignoriert.
    /// Implementierer von ISupportInitialize werden während
    /// des Parsens gekapselt.
    /// </summary>
    public static void ParseJson(this IJsonParseable parsable, string toParse) {
        if (toParse is not { Length: > 0 }) { return; }
        if (JsonNode.Parse(toParse) is JsonObject jo) {
            parsable.ParseJson(jo);
        }
    }

    #endregion
}