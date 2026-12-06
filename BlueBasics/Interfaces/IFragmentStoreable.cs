// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.Collections.ObjectModel;
using System.IO;

namespace BlueBasics.Interfaces;

/// <summary>
/// Pendant zu IJsonParseable für das binäre Fragment-Format „Typ + Key“.
/// Implementierer schreiben ihren Zustand als tiefenbasierte Fragment-Sätze
/// (Serialize) und lesen ihn blockweise zurück (Deserialize): Skalar-Sätze setzt
/// der klasseneigene Switch, Sub*-Sätze (Content = Key) eröffnen den Block des
/// Kind-Objekts, das der Empfänger sucht, notfalls erzeugt, und eine Ebene tiefer
/// selbst per Deserialize einliest — die Einrücktiefe ersetzt den gespeicherten Pfad.
/// Änderungen melden die Schreibstellen selbst: Nur Zugriffe mit ChangeFlags.UserCommand
/// feuern FragmentChanged. Übernahme-Vorgänge (Laden, Zusammenführen, Undo-Nachspiel)
/// laufen über Update mit ChangeFlags.None ereignisstumm; die Unterdrückung kaskadiert über die
/// Register-Verdrahtung auf alle Fragment-Kinder.
/// </summary>
public interface IFragmentStoreable : ISuppressable {

    #region Properties

    /// <summary>
    /// Maximale Anzahl Undo-Sätze in der Änderungs-Historie; sie liegt komplett
    /// im Kopf-Fragment. Darüber hinaus bleiben nur die neuesten.
    /// </summary>
    const int MaxUndos = 5000;

    /// <summary>
    /// Stabiler Typ-Bezeichner des Objekts für den Kopf-Satz „Typ“ des Fragment-Formats.
    /// Basis: der Klassen-Name; Klassen, deren Name sich ändern kann, liefern hier
    /// einen festen Wert, damit gespeicherte Dateien unverändert lesbar bleiben.
    /// </summary>
    string TypeName => GetType().Name;

    /// <summary>
    /// Zähler der aktiven Event-Unterdrückungen; die Register-Verdrahtung kaskadiert
    /// Suppress/Resume an die Fragment-Kinder. SuppressEvents/ResumeEvents und
    /// IsEventsSuppressed liefert die Extension SuppressableExtension; Klassen mit
    /// ParseableItem-Basis bringen eigene Member mit.
    /// </summary>
    EventSuppressCounter EventSuppressor { get; }

    /// <summary>
    /// Nimmt beim Laden einen Undo-History-Block entgegen; Objekte mit Datei-Verwaltung
    /// reichen ihn an deren Änderungs-Historie weiter. Standard: der Block wird
    /// konsumiert, damit der Stream nicht versetzt weiterliest.
    /// </summary>
    void DeserializeUndo(Stream stream, int depth) { stream.SkipBlock(depth); }

    /// <summary>
    /// Nimmt beim Laden einen standardisierten Kopf-Blatt-Wert der Datei-Ebene
    /// (Passwort, Versions-Tag) entgegen; Objekte mit Datei-Verwaltung reichen
    /// ihn weiter. Standard: der Versions-Tag landet in LoadedVersion, das
    /// Kennwort wird still konsumiert. Liefert true, wenn der Satz übernommen
    /// oder still konsumiert wurde, false bei einem Fehler.
    /// </summary>
    bool DeserializeHeadLeaf(FragmentRecord record) {
        if (record.TagType is FragmentTagType.VersionTag) {
            LoadedVersion = record.StringContent.Trim();
            return true;
        }

        return false;
    }

    /// <summary>
    /// Versionskennung des Objekt-Typs im Fragment-Format (z. B. „5.00“ bei der
    /// Tabelle); sie geht als standardisierter Kopf-Wert VersionTag in die Datei
    /// und kommt beim Laden als LoadedVersionTag zurück. Typen ohne eigene
    /// Versionierung liefern eine leere Zeichenfolge — dann wird kein Satz
    /// geschrieben.
    /// </summary>
    string CurrentVersion => string.Empty;

    /// <summary>
    /// Die beim letzten Laden gelesene VersionTag-Kennung; ohne geladenen Satz
    /// gilt die aktuelle Version des eigenen Typs als angenommen. Der Standard
    /// hat keinen eigenen Speicher; den geladenen Wert hält die Klasse mit einem
    /// echten Property, das DeserializeHeadLeaf beim Laden hier schreibt.
    /// </summary>
    string LoadedVersion { get => CurrentVersion; set { } }

    /// <summary>
    /// Zentrale Versions-Abfrage: Liefert eine Fehlermeldung, wenn die geladene
    /// VersionTag-Kennung neuer ist als die aktuelle Version des eigenen Typs —
    /// ein älterer Programmstand darf solche Dateien nicht bearbeiten. Ältere und
    /// gleich aktuelle Stände liefern eine leere Zeichenfolge.
    /// </summary>
    string VersionError() {
        if (IntParse(LoadedVersion.Replace(".", string.Empty)) > IntParse(CurrentVersion.Replace(".", string.Empty))) {
            return $"Dieses Programm kann {TypeName} nur bis Version {CurrentVersion} bearbeiten.";
        }

        return string.Empty;
    }

    /// <summary>
    /// Globales Kennwort des Inhalts; es lebt in der Datei-Verwaltung und geht als
    /// standardisierter Kopf-Wert Password in die Datei. Ohne Datei-Verwaltung ist
    /// der Member ein No-Op, denn das Kennwort ist ein Datei-Merkmal.
    /// </summary>
    string Password { get => string.Empty; set { } }

    /// <summary>
    /// True, solange ein gesetztes Kennwort noch nicht abgefragt wurde; das Laden
    /// stellt sie bei verschlüsselten Inhalten auf false. Ohne Datei-Verwaltung
    /// bleibt das Objekt entsperrt.
    /// </summary>
    bool Unlocked { get => true; set { } }

    #endregion

    #region Events

    /// <summary>
    /// Bubbling-Event: Container abonnieren ihre Kinder und reichen die Änderung
    /// mit dem eigenen Navigationssatz als Präfix weiter zum Root.
    /// </summary>
    event EventHandler<FragmentChangedEventArgs>? FragmentChanged;

    #endregion

    #region Methods

    /// <summary>
    /// Übernimmt die Inhalte von source; liefert bei Erfolg eine leere Zeichenfolge, sonst eine Fehlermeldung.
    /// Sammlungs-Übernahmen (Laden, Zusammenführen, Undo-Nachspiel) laufen über die Update-Überladung
    /// mit ChangeFlags.None; ein direkter Item-Aufruf gilt als Benutzerbefehl und feuert die Setter-Events samt Journal.
    /// </summary>
    string Update(IFragmentStoreable source, string comment);

    /// <summary>
    /// Schreibt System-Bytes (FileSaveUser, Machine, FileSaveTimeUtc), den eigenen Block per
    /// SerializeCore, die Änderungs-Historie als Undo-Blöcke und abschließend den
    /// EOF-Satz. Nur die Wurzel (Tiefe 0) setzt System-Bytes, Historie und EOF;
    /// Sub-Objekte werden mit Serialize(stream, depth + 1) aufgerufen und
    /// schreiben nur ihren Block.
    /// Den Erzeuger-Stempel (FileCreateUser/FileCreateTimeUtc) schreibt der Datei-Layer
    /// vor diesen Kopf-Sätzen.
    /// </summary>
    /// <param name="stream">Ziel-Stream.</param>
    /// <param name="depth">Einrücktiefe des Blocks; 0 = Wurzel.</param>
    /// <param name="type">Typ-Bezeichner für den Kopf-Satz.</param>
    /// <param name="undos">Änderungs-Historie (Basis-Tiefe 0); sie wird ausschließlich
    /// hier geschrieben, direkt vor dem EOF-Satz. Auf die neuesten MaxUndos Sätze
    /// kürzen die Aufrufer vorab per TrimUndos.</param>
    bool Serialize(Stream stream, int depth, string type, List<FragmentRecord> undos) {
        var allok = true;
        var isRoot = depth == 0;

        if (isRoot) {
            // Anfangs bytes nur im Root schreiben, weil sie durchgehend gleich sind
            allok &= FragmentRecord.Append(stream, depth, FragmentTagType.SerializerVersion, FragmentRecord.SerializerVersionCurrent);
            allok &= FragmentRecord.Append(stream, depth, FragmentTagType.CopyrightInfo, "File format specification (c) Christian Peter - see License for details.");
            allok &= FragmentRecord.Append(stream, depth, FragmentTagType.Type, type);
            allok &= FragmentRecord.Append(stream, depth, FragmentTagType.FileSaveUser, UserName);
            allok &= FragmentRecord.Append(stream, depth, FragmentTagType.Machine, Environment.MachineName);
            allok &= FragmentRecord.Append(stream, depth, FragmentTagType.FileSaveTimeUtc, DateTime.UtcNow);

            allok &= SerializeCore(stream, depth);

            // Änderungs-Historie ausschließlich hier, vor dem EOF-Satz; die
            // Kürzung auf MaxUndos übernimmt der Aufrufer (TrimUndos). Die
            // Meta-Stempel (Benutzer, Zeitpunkt, Kommentar) bleiben erhalten —
            // ohne sie wäre die Historie nach dem Neuladen nicht mehr
            // sortier- und mergbar.
            foreach (var u in undos) {
                if (u.Depth == 0) {
                    allok &= FragmentRecord.Append(stream, depth, FragmentTagType.UndoHistory, string.Empty);
                }

                // Die Historien-Sätze leben eine Ebene unter dem Steuer-Satz.
                allok &= u.Append(stream, depth + 1 + u.Depth);
            }

            // EOF-Satz nur am Root schreiben: Er markiert das saubere Datei-Ende.
            allok &= FragmentRecord.Append(stream, depth, FragmentTagType.Eof, string.Empty);
        } else {
            allok &= SerializeCore(stream, depth);
        }

        return allok;
    }

    /// <summary>
    /// Schreibt den eigenen Block in den Stream: Blatt-Werte bei der Tiefe depth,
    /// Sub-Objekte als Sub*-Satz (Content = Key) gefolft von deren Block per
    /// Serialize bei depth + 1. Liefert false, wenn ein Satz ungültig oder ein
    /// Sub-Objekt nicht serialisierbar ist.
    /// </summary>
    bool SerializeCore(Stream stream, int depth);

    /// <summary>
    /// Verarbeitet einen einzelnen Satz des eigenen Blocks (Tiefe = record.Depth):
    /// Blatt-Werte im klasseneigenen Switch, Sub*-Sätze suchen bzw. erzeugen den
    /// Empfänger und lassen dessen Block per Deserialize eine Ebene tiefer lesen.
    /// Liefert false bei echten Fehlern.
    /// </summary>
    bool DeserializeThis(Stream stream, FragmentRecord record);

    /// <summary>
    /// Wird von Deserialize nach dem erfolgreichen Einlesen des eigenen Blocks
    /// aufgerufen: hier erfolgen Nacharbeiten wie das Neuaufbauen abgeleiteter
    /// Werte (Pendant zu IParseable.ParseFinished).
    /// </summary>
    bool ParseFinished() => true;

    /// <summary>
    /// Stellt die Datenkonsistenz des Objekts wieder her: fehlende Pflicht-Werte
    /// ergänzen und Verweise auf entfernte Objekte aufräumen. Reparatur ist ein
    /// Systempfad ohne Journal-Einträge und ohne Ansichts-Events; die Standard-
    /// Implementierung macht nichts.
    /// </summary>
    void Repair() { }

    /// <summary>
    /// Löst das FragmentChanged-Event mit den fertigen Argumenten aus
    /// (Pendant zu PropertyChanged).
    /// </summary>
    void OnFragmentChanged(FragmentChangedEventArgs e);

    /// <summary>
    /// Wird beim Bubbling aufgerufen, wenn ein verdrahtetes Fragment-Kind eine Änderung meldet.
    /// Der Default reicht die Änderung unverändert durch; Container mit eigenem Segment
    /// überschreiben die Routine und feuern per WithNavigation um ihren Navigationssatz
    /// erweiterte Argumente weiter - das Root leitet daraus die Undo-Sätze ab.
    /// </summary>
    void ChildFragmentChanged(object? sender, FragmentChangedEventArgs e) => OnFragmentChanged(e);

    #endregion

    #region Fragment-Pfad-Namen

    /// <summary>
    /// Verständlicher Name des letzten Satzes eines Pfades im Zahlraum der Klasse.
    /// Klassen mit eigenem Empfänger-Zahlraum kennen ihre Namen über ihr klasseneigenes
    /// Enum; die allgemeine Fragment-Auswertung ruft sie über den Typparameter auf —
    /// jede Domäne bringt ihre Namen selbst mit. Unbekannte Empfänger liefern Tags bzw. Zahlen.
    /// </summary>
    static virtual string GetNameOf(ReadOnlySpan<FragmentRecord> path) {
        if (path.Length == 0) { return string.Empty; }

        var record = path[^1];
        return record.IsTag ? record.TagType.ToString() : record.ValueId.ToString1();
    }

    #endregion
}

/// <summary>
/// Statische Erweiterungsmethoden für IFragmentStoreable.
/// </summary>
public static class FragmentStoreableExtension {

    #region Methods

    /// <summary>
    /// Verdrahtet ein neues Fragment-Kind für das Bubbling: Bei einer Kind-Änderung wird
    /// ChildFragmentChanged des Parents aufgerufen, und die Event-Unterdrückung des
    /// Parents kaskadiert auf das Kind.
    /// </summary>
    public static void Register(this IFragmentStoreable parent, IFragmentStoreable? child) {
        if (child is null) { return; }

        child.FragmentChanged += parent.ChildFragmentChanged;
        parent.EventSuppressor.RegisterChild(child.EventSuppressor);
    }

    /// <summary>
    /// Löst die Verdrahtung eines Fragment-Kindes.
    /// </summary>
    public static void Unregister(this IFragmentStoreable parent, IFragmentStoreable? child) {
        if (child is null) { return; }

        child.FragmentChanged -= parent.ChildFragmentChanged;
        parent.EventSuppressor.UnregisterChild(child.EventSuppressor);
    }

    /// <summary>
    /// Löst die Verdrahtung eines Fragment-Kindes und verdrahtet es neu — sicher bei Kindern, die bereits verdrahtet sein können.
    /// </summary>
    public static void Reregister(this IFragmentStoreable parent, IFragmentStoreable? child) {
        Unregister(parent, child);
        Register(parent, child);
    }

    /// <summary>
    /// Verdrahtet alle Elemente der Liste als Fragment-Kinder für das FragmentChanged-Bubbling.
    /// Bewusst ICollection statt IEnumerable: Typen, die IFragmentStoreable und IEnumerable sind
    /// (z. B. VariableCollection), bleiben damit eindeutig der Einzel-Überladung zugeordnet.
    /// </summary>
    public static void Register<T>(this IFragmentStoreable parent, ICollection<T>? children) where T : IFragmentStoreable {
        if (children is null) { return; }

        foreach (var child in children) { Register(parent, child); }
    }

    /// <summary>
    /// Löst die Verdrahtung aller Elemente der Liste.
    /// </summary>
    public static void Unregister<T>(this IFragmentStoreable parent, ICollection<T>? children) where T : IFragmentStoreable {
        if (children is null) { return; }

        foreach (var child in children) { Unregister(parent, child); }
    }

    /// <summary>
    /// Löst die Verdrahtung aller Elemente der Liste und verdrahtet sie neu — sicher bei Kindern, die bereits verdrahtet sein können.
    /// </summary>
    public static void Reregister<T>(this IFragmentStoreable parent, ICollection<T>? children) where T : IFragmentStoreable {
        if (children is null) { return; }

        foreach (var child in children) { Reregister(parent, child); }
    }

    /// <summary>
    /// Schreibt System-Bytes (FileSaveUser, Machine, FileSaveTimeUtc), den eigenen Block per
    /// SerializeCore und abschließend den EOF-Satz, ohne Änderungs-Historie (Details
    /// im Interface). Diese Überladung ermöglicht den Serialize-Aufruf über konkrete
    /// Klassentypen, da Default-Interface-Methoden nur über den Schnittstellentyp
    /// sichtbar sind.
    /// </summary>
    public static bool Serialize(this IFragmentStoreable sender, Stream stream, int depth) => sender.Serialize(stream, depth, sender.TypeName, []);

    /// <summary>
    /// Kürzt eine Änderungs-Historie auf die neuesten MaxUndos Sätze, ausgerichtet
    /// an Eintrags-Grenzen (Satz mit Tiefe 0). Liefert stets eine neue Liste.
    /// </summary>
    public static List<FragmentRecord> TrimUndos(this List<FragmentRecord> undos) {
        if (undos.Count <= IFragmentStoreable.MaxUndos) { return [.. undos]; }

        var first = undos.Count - IFragmentStoreable.MaxUndos;
        while (first < undos.Count && undos[first].Depth != 0) { first++; }

        return [.. undos[first..]];
    }

    /// <summary>
    /// Liest den eigenen Block bis zu seinem Ende: Sätze genau der Tiefe depth gehen an
    /// DeserializeThis, ein Satz anderer Tiefe beendet den Block (der Stream bleibt an
    /// dessen Satzanfang stehen). Steuer-Sätze der Datei-Ebene werden übersprungen;
    /// Undo-History-Blöcke gehen an die Änderungs-Historie der Datei-Verwaltung des
    /// Empfängers, ItemAdd und ItemRemove nur an eine KeyedItemCollection — bei allen
    /// anderen Empfängern werden Kopf samt Block still konsumiert. Ist der Empfänger
    /// verworfen (Verwerfen-Race), wird der Rest des Blocks still übergangen und true
    /// geliefert. Nach dem erfolgreichen Block-Ende wird ParseFinished aufgerufen.
    /// Liefert false bei echten Lesefehlern.
    /// </summary>
    public static bool Deserialize(this IFragmentStoreable sender, Stream stream, int depth) {
        // Ereignisgeschützt laden (Pendant zum Text-Parsen): Property-Setter dürfen
        // während des Deserialisierens keine Change-Seiten-Effekte auslösen, sonst
        // verfälschen z. B. Version-Zähler den Roundtrip. Die Unterdrückung kaskadiert
        // über die Register-Verdrahtung auf die Kinder.
        sender.SuppressEvents();

        var itemSammlung = IsKeyedItemCollection(sender.GetType());

        try {
            while (FragmentRecord.TryReadNext(stream, depth) is { } record) {
                // Verwerfen-Race (Dispose mitten im Nachspielen): Der Empfänger nimmt
                // nichts mehr an; still aussteigen, ohne einen Lesefehler vorzutäuschen.
                if (sender is IDisposableExtended { IsDisposed: true }) { return true; }

                if (record.IsFileTag) {
                    // Steuer-Sätze der Datei-Ebene tragen keine Klassen-Daten.
                    continue;
                }

                // Undo-History-Blöcke wandern in die Änderungs-Historie der
                // Datei-Verwaltung des Empfängers; ohne eine wird der Block
                // still konsumiert, damit der Stream nicht versetzt weiterliest.
                if (record.TagType == FragmentTagType.UndoHistory) {
                    sender.DeserializeUndo(stream, record.Depth);
                    continue;
                }

                // Passwort und Versions-Tag sind standardisierte Kopf-Blatt-Werte;
                // sie gehen an DeserializeHeadLeaf (Standard: der Versions-Tag
                // landet in LoadedVersion, das Kennwort wird still konsumiert),
                // damit der Stream nicht versetzt weiterliest.
                if (sender.DeserializeHeadLeaf(record)) { continue; }



                // ItemAdd trägt seinen Item-Block eine Ebene darunter und ist nur
                // für eine KeyedItemCollection lesbar; ItemRemove ist rein dem
                // Undo-Journal vorbehalten. Fremde Empfänger bekommen diese Sätze
                // nicht — Kopf samt Block konsumieren, damit der Stream nicht
                // versetzt weiterliest.
                if (record.TagType is FragmentTagType.ItemAdd or FragmentTagType.ItemRemove && !itemSammlung) {
                    stream.SkipBlock(record.Depth);
                    Develop.DebugError("Falscher Code");
                    continue;
                }

                if (!sender.DeserializeThis(stream, record)) {
                    // Kontrakt: false bei echten Lesefehlern — der Aufrufer (ParseMainContent,
                    // DeserializeList) friert den Stand ein oder skippt das Segment. Ein Throw
                    // würde stattdessen Hintergrund-Threads (Refresh, Chunk-Laden) ungefiltert
                    // beenden; die Meldung bleibt sichtbar und der Stand bleibt geschützt.
                    Develop.Message(ErrorType.Error, sender, ImageCode.Warnung, $"IFragmentStoreable.Deserialize: false von {sender.GetType().Name}, Leaf={record.LeafType}, T{record.Depth}, Content={record.ReadableContent().Left(60)} Aufrufstack={Develop.DiagStack()}");
                    return false;
                }
            }

            if (!sender.ParseFinished()) {
                Develop.Message(ErrorType.Error, sender, ImageCode.Warnung, $"IFragmentStoreable.Deserialize: ParseFinished false von {sender.GetType().Name} Aufrufstack={Develop.DiagStack()}");
                return false;
            }

            return true;
        } finally {
            sender.ResumeEvents();
        }
    }

    /// <summary>
    /// Liest eine Liste von Schlüssel-Objekten: Der ListKeyObject-Satz wurde bereits
    /// vom Switch des Aufrufers gelesen. Der komplette Block (alle Sätze tiefer als
    /// die List-Ebene) wird gepuffert und an den ItemAdd-Köpfen (Tiefe depth + 1)
    /// segmentiert — je Segment exakt ein Item; das Listen-Ende fällt auf die
    /// Listen-Ebene zurück. Der ItemAdd-Kopf („KeyName|TypeName“) jedes Segments
    /// geht an create (baut den Empfänger), die Eigenschafts-Blöcke eine Ebene
    /// darunter liest das Item selbst per Deserialize. Liefert null bei echten
    /// Lesefehlern.
    /// </summary>
    public static ReadOnlyCollection<T>? DeserializeList<T>(Stream stream, int depth, Func<FragmentRecord, T?> create) where T : class, IFragmentStoreable {
        // Listen-Block in den Puffer kopieren: alle Sätze tiefer als depth.
        // Der stream steht danach exakt am nächsten Satz der List-Ebene.
        using var blockStream = new MemoryStream();

        while (true) {
            var pos0 = stream.Position;

            if (FragmentRecord.TryReadNext(stream) is not { } record) { stream.Position = pos0; break; }

            var pos1 = stream.Position;

            if (record.Depth <= depth) {
                stream.Position = pos0;
                break;
            }

            var size = (int)(pos1 - pos0);
            var tmp = new byte[size];
            _ = stream.Position = pos0;
            _ = stream.Read(tmp, 0, size);
            blockStream.Write(tmp, 0, size);
        }

        // Segmentgrenzen: je ItemAdd-Kopf (Tiefe depth + 1) beginnt ein Segment.
        var buffer = blockStream.ToArray();
        List<long> cuts = [0];
        blockStream.Position = 0;

        while (true) {
            var cutPos = blockStream.Position;

            if (FragmentRecord.TryReadNext(blockStream) is not { } rec) { break; }

            if (rec.Depth == depth + 1 && cuts[^1] != cutPos) { cuts.Add(cutPos); }
        }

        cuts.Add(blockStream.Length);

        List<T> result = [];

        for (var i = 0; i < cuts.Count - 1; i++) {
            var start = (int)cuts[i];
            var len = (int)(cuts[i + 1] - start);

            if (len <= 0) { continue; }

            using var segment = new MemoryStream(buffer, start, len);

            // ItemAdd-Kopf des Segments („KeyName|TypeName“)
            if (FragmentRecord.TryReadNext(segment) is not { } first) { continue; }

            if (first.TagType != FragmentTagType.ItemAdd) {
                Develop.DebugError("DeserializeList: Segment ohne ItemAdd-Kopf, Leaf=" + first.ValueId + ", T" + first.Depth);
                return null;
            }

            if (create(first) is not { } item) {
                // Empfänger nicht erzeugbar (z. B. Ansichts-Eintrag einer
                // entfernten Spalte): das Segment ist unverwertbar und wird
                // übersprungen — die Nacharbeiten (Repair) räumen ab.
                continue;
            }

            if (!item.Deserialize(segment, depth + 2)) { return null; }

            result.Add(item);
        }

        return new ReadOnlyCollection<T>(result);
    }

    /// <summary>
    /// Liest den Block eines einzelnen Sub*-Objekts: Der bereits gelesene
    /// Navigations-Satz benennt den Empfänger; ein bestehendes Objekt (existing)
    /// wird wiederverwendet, sonst per create erzeugt. Liefert null bei Lesefehlern.
    /// </summary>
    public static T? DeserializeOrCreate<T>(Stream stream, int depth, T? existing, Func<T> create) where T : class, IFragmentStoreable {
        var target = existing ?? create();

        return target.Deserialize(stream, depth + 1) ? target : null;
    }

    /// <summary>
    /// Konsumiert alle Sätze tiefer als die angegebene Ebene; der Stream bleibt
    /// vor dem nächsten Satz dieser Ebene stehen.
    /// </summary>
    public static void SkipBlock(this Stream stream, int depth) {
        while (true) {
            var pos = stream.Position;

            if (FragmentRecord.TryReadNext(stream) is not { } skip || skip.Depth <= depth) {
                stream.Position = pos;
                break;
            }
        }
    }

    /// <summary>
    /// Prüft über die Basis-Typen, ob der Empfänger eine KeyedItemCollection ist:
    /// Nur deren DeserializeThis versteht die Sammlungs-Sätze ItemAdd und ItemRemove.
    /// </summary>
    private static bool IsKeyedItemCollection(Type type) {
        for (var t = type; t is not null; t = t.BaseType) {
            if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(KeyedItemCollection<>)) { return true; }
        }

        return false;
    }

    #endregion
}
