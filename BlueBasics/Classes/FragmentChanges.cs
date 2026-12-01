// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.Runtime.InteropServices;

namespace BlueBasics.Classes;

/// <summary>
/// Allgemeine Auswertung von Fragment-Satz-Listen: Aus einem Undo-Journal oder einer
/// Voll-Serialisierung werden die Wert-Einträge extrahiert und über eine Attribut-Kette
/// aus Typ- und Schlüssel-Angaben gefiltert. Die Pfad-Namen liefert der Typparameter
/// dynamisch über IFragmentStoreable — die Routine kennt keine Domäne.
/// </summary>
public static class FragmentChanges {

    #region Methods

    /// <summary>
    /// Liefert je Wert-Eintrag, dessen Pfad mit der Attribut-Kette beginnt: Start- und
    /// Blatt-Index in der Satz-Liste, der vollständige Änderungspfad, der Wert und der
    /// Meta-Stempel. Ein leerer Filter (null) liefert alle Einträge; endet die Kette am
    /// Blatt, bleiben als Ergebnis effektiv nur die Werte. Die Pfad-Namen kommen von T.
    /// </summary>
    public static List<(int Start, int Leaf, string Pfad, string Wert, string Benutzer, DateTime ZeitUtc, string Kommentar)> Of<T>(IReadOnlyList<FragmentRecord> records, IReadOnlyList<(string Typ, string Key)>? filter) where T : IFragmentStoreable =>
        Kern(records, filter, NameVon<T>, SaveableFile.ChangePathOf<T>);

    /// <summary>
    /// Wie <see cref="Of{T}"/>, ohne Domänen-Kenntnis: Sätze fremder Zahlräume werden
    /// über ihre Tags bzw. Zahlen benannt.
    /// </summary>
    public static List<(int Start, int Leaf, string Pfad, string Wert, string Benutzer, DateTime ZeitUtc, string Kommentar)> Of(IReadOnlyList<FragmentRecord> records, IReadOnlyList<(string Typ, string Key)>? filter) =>
        Kern(records, filter, StandardNameVon, StandardPfadVon);

    /// <summary>
    /// Zerlegt die Satz-Liste in Einträge und behält jene, deren Stufen zur Filter-Kette
    /// passen: Ein Meta-Satz beendet einen Eintrag; ohne Meta endet ein Eintrag an dem
    /// Satz, dem kein tieferer mehr folgt (die Einrücktiefe ersetzen den gespeicherten
    /// Pfad). Steuer-Sätze der Datei-Ebene und Undo-Marker gehören zu keinem Eintrag.
    /// </summary>
    private static List<(int Start, int Leaf, string Pfad, string Wert, string Benutzer, DateTime ZeitUtc, string Kommentar)> Kern(IReadOnlyList<FragmentRecord> records, IReadOnlyList<(string Typ, string Key)>? filter, Func<List<FragmentRecord>, string> nameVon, Func<List<FragmentRecord>, string> pfadVon) {
        List<(int Start, int Leaf, string Pfad, string Wert, string Benutzer, DateTime ZeitUtc, string Kommentar)> result = [];

        // Arbeitskopie: die Auswertung slicet je Eintrag; das Original bleibt unangetastet.
        List<FragmentRecord> liste = [.. records];

        // Filter-Kette normalisieren; null bzw. leer = alle Einträge.
        List<(string Typ, string Key)> kette = [];
        if (filter is { Count: > 0 }) {
            foreach (var (typ, key) in filter) { kette.Add((Normalisiere(typ), key)); }
        }

        var start = -1;

        for (var i = 0; i < liste.Count; i++) {
            var record = liste[i];

            if (record.IsFileTag || record.TagType == FragmentTagType.UndoHistory) {
                start = -1;
                continue;
            }

            if (start < 0) { start = i; }

            var istBlatt = record.HasMeta;
            if (!istBlatt) {
                var next = NextReal(liste, i + 1);
                istBlatt = next < 0 || liste[next].Depth <= record.Depth;
            }

            if (!istBlatt) { continue; }

            var eintrag = liste.GetRange(start, i - start + 1);

            if (PasstZu(eintrag, kette, nameVon)) {
                result.Add((start, i, pfadVon(eintrag), record.ReadableContent(), record.User, record.HasMeta ? record.DateTimeUtc : DateTime.MinValue, record.Comment));
            }

            start = -1;
        }

        return result;
    }

    /// <summary>
    /// Prüft positionsweise, ob jede Filter-Stufe auf die entsprechende Pfad-Stufe des
    /// Eintrags passt. Ein leerer Typ bzw. Key gilt als beliebig; die Kette muss vor dem
    /// Blatt enden oder das Blatt selbst erreichen.
    /// </summary>
    private static bool PasstZu(List<FragmentRecord> eintrag, List<(string Typ, string Key)> kette, Func<List<FragmentRecord>, string> nameVon) {
        if (kette is not { Count: > 0 }) { return true; }
        if (kette.Count > eintrag.Count) { return false; }

        for (var i = 0; i < kette.Count; i++) {
            var (typ, key) = kette[i];
            var record = eintrag[i];
            var prefix = eintrag.GetRange(0, i + 1);

            // Typ: der über GetNameOf dynamisch gelieferte Name der Stufe;
            // Sammlungs-, Key- und Plural-Endungen sind egal, damit „RowCollection“
            // zu „Rows“ passt.
            if (typ is { Length: > 0 } && typ != Normalisiere(nameVon(prefix))) { return false; }

            // Key: der Navigations- bzw. Aufnahme-Schlüssel muss exakt stimmen.
            if (key is { Length: > 0 } && !KeyPasst(record, key)) { return false; }
        }

        return true;
    }

    /// <summary>
    /// Schlüssel einer Stufe: ItemPath benennt den Eintrag, ItemAdd den Aufnahme-Namen,
    /// sonstige Navigationssätze tragen ihren Schlüssel als String-Content. Blatt-Sätze
    /// haben keinen Schlüssel.
    /// </summary>
    private static bool KeyPasst(FragmentRecord record, string key) {
        if (record.TagType is FragmentTagType.ItemPath or FragmentTagType.ItemList or FragmentTagType.ItemListChunk) {
            return record.DataType == FragmentDataType.String && record.StringContent == key;
        }

        if (record.TagType == FragmentTagType.ItemAdd) {
            return record.DataType == FragmentDataType.KeyNameType && record.KeyNameContent == key;
        }

        return !record.HasMeta && record.DataType == FragmentDataType.String && record.StringContent == key;
    }

    /// <summary>
    /// Vergleichs-Form eines Typ-Textes: klein, ohne Leer- und Unterstrich; Sammlungs-,
    /// Key- und Plural-Endungen werden wiederholt entfernt.
    /// </summary>
    private static string Normalisiere(string text) {
        var t = text.Trim().ToLowerInvariant().Replace(" ", string.Empty).Replace("_", string.Empty);

        var geändert = true;
        while (geändert && t.Length > 0) {
            geändert = false;
            if (t.EndsWith("collection", StringComparison.Ordinal)) {
                t = t[..^"collection".Length];
                geändert = true;
            } else if (t.EndsWith("key", StringComparison.Ordinal)) {
                t = t[..^3];
                geändert = true;
            } else if (t.Length > 3 && t.EndsWith('s')) {
                t = t[..^1];
                geändert = true;
            }
        }

        return t;
    }

    /// <summary>
    /// Index des nächsten Satzes, der zu einem Eintrag gehören kann; -1 am Listen-Ende.
    /// </summary>
    private static int NextReal(List<FragmentRecord> records, int ab) {
        for (var i = ab; i < records.Count; i++) {
            if (records[i].IsFileTag || records[i].TagType == FragmentTagType.UndoHistory) { continue; }
            return i;
        }

        return -1;
    }

    /// <summary>
    /// Empfänger-Name des letzten Pfad-Satzes über den Typparameter.
    /// </summary>
    private static string NameVon<T>(List<FragmentRecord> prefix) where T : IFragmentStoreable => T.GetNameOf(CollectionsMarshal.AsSpan(prefix));

    /// <summary>
    /// Empfänger-Name ohne Domänen-Kenntnis: Tags bzw. Zahlen.
    /// </summary>
    private static string StandardNameVon(List<FragmentRecord> prefix) {
        if (prefix.Count == 0) { return string.Empty; }

        var record = prefix[^1];
        return record.IsTag ? record.TagType.ToString() : record.ValueId.ToString1();
    }

    /// <summary>
    /// Pfad-Text ohne Domänen-Kenntnis: je Stufe Name und Schlüssel.
    /// </summary>
    private static string StandardPfadVon(List<FragmentRecord> entry) {
        List<string> stufen = [];

        foreach (var record in entry) {
            var name = record.IsTag ? record.TagType.ToString() : record.ValueId.ToString1();
            var key = !record.HasMeta && record.DataType == FragmentDataType.String ? record.StringContent : string.Empty;

            stufen.Add(key is { Length: > 0 } ? name + " [" + key + "]" : name);
        }

        return string.Join(" -> ", stufen);
    }

    #endregion
}
