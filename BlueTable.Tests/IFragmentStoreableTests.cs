// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.IO;

namespace BlueTable.Tests;

/// <summary>
/// Prüft das Fragment-Speicher-Interface IFragmentStoreable und seine Erweiterungen
/// FragmentStoreableExtension: Undo-Kürzung, Serialize/Deserialize-Roundtrip,
/// SkipBlock, Listen-Einlesen, Verdrahtungs-Bubbling und Versions-Prüfung.
/// </summary>
[TestClass]
public class IFragmentStoreableTests {

    #region Fields

    private int _parentAufrufe;

    private FragmentChangedEventArgs? _letzteArgs;

    #endregion

    #region Methods

    [TestMethod]
    public void Serialize_Deserialize_Roundtrip_Erhaelt_Wert_Undos_Und_Eof() {
        var quell = new MinimalSpeicher("Original-Wert");
        var zeit = new DateTime(2026, 5, 1, 8, 0, 0, DateTimeKind.Utc);
        List<FragmentRecord> undos = [MinimalSpeicher.BlattSatz("Alter-Wert", "Journal-Nutzer", zeit, "Undo-Kommentar")];

        using var ms = new MemoryStream();
        IFragmentStoreable schnitt = quell;
        Assert.IsTrue(schnitt.Serialize(ms, 0, schnitt.TypeName, undos));

        // Struktur der Wurzel-Ausgabe: Kopf-Sätze, eigener Block, Undo-Block, EOF-Satz
        ms.Position = 0;
        var saetze = SaetzeLesen(ms);
        Assert.IsTrue(saetze.Count > 5, "Zu wenige Sätze geschrieben");

        Assert.AreEqual(FragmentTagType.SerializerVersion, saetze[0].TagType);
        Assert.AreEqual(FragmentRecord.SerializerVersionCurrent, saetze[0].StringContent);

        var typIndex = IndexVonTag(saetze, FragmentTagType.Type);
        Assert.IsTrue(typIndex >= 0, "Typ-Satz fehlt");
        Assert.AreEqual("MinimalSpeicher", saetze[typIndex].StringContent);

        var undoIndex = IndexVonTag(saetze, FragmentTagType.UndoHistory);
        Assert.IsTrue(undoIndex >= 0, "Undo-Marker fehlt");
        Assert.AreEqual(0, saetze[undoIndex].Depth);
        Assert.IsTrue(undoIndex + 1 < saetze.Count, "Undo-Marker ohne Inhalt");
        Assert.AreEqual(1, saetze[undoIndex + 1].Depth);
        Assert.IsTrue(saetze[undoIndex + 1].HasMeta);
        Assert.AreEqual("Journal-Nutzer", saetze[undoIndex + 1].User);
        Assert.AreEqual("Undo-Kommentar", saetze[undoIndex + 1].Comment);

        Assert.AreEqual(FragmentTagType.Eof, saetze[^1].TagType);
        Assert.AreEqual(0, saetze[^1].Depth);

        // Frisches Objekt liest den Block ereignisstumm und vollständig zurück
        var ziel = new MinimalSpeicher();
        ms.Position = 0;
        Assert.IsTrue(ziel.Deserialize(ms, 0));
        Assert.AreEqual("Original-Wert", ziel.Name);
        Assert.AreEqual(string.Empty, ziel.LoadedVersion);
        Assert.IsFalse(ziel.IsEventsSuppressed());
        Assert.AreEqual(ms.Length, ms.Position);
    }

    [TestMethod]
    public void TrimUndos_Kuerzt_Auf_Neueste_Eintraege_Und_Liefert_Kopie() {
        var zeit = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

        // Unter dem Limit: unveränderte Kopie mit denselben Satz-Referenzen
        List<FragmentRecord> kleineHistorie = [
            MinimalSpeicher.NavigationSatz("Eins"),
            MinimalSpeicher.BlattSatz("Wert-Eins", "Nutzer", zeit, "Kommentar-Eins").WithDepth(1),
            MinimalSpeicher.NavigationSatz("Zwei")
        ];

        var kopie = kleineHistorie.TrimUndos();
        Assert.AreNotSame(kleineHistorie, kopie);
        Assert.AreEqual(kleineHistorie.Count, kopie.Count);
        for (var i = 0; i < kleineHistorie.Count; i++) { Assert.AreSame(kleineHistorie[i], kopie[i]); }

        // Über dem Limit: je Eintrag Kopf (Tiefe 0) und Blatt (Tiefe 1); die
        // 2500 neuesten Einträge (Sätze 1000 bis 5999) müssen komplett überleben
        const int eintragAnzahl = 3000;
        List<FragmentRecord> historie = [];
        for (var i = 0; i < eintragAnzahl; i++) {
            historie.Add(MinimalSpeicher.NavigationSatz("Schluessel-" + i));
            historie.Add(MinimalSpeicher.BlattSatz("Wert-" + i, "Nutzer", zeit.AddSeconds(i), "Kommentar-" + i).WithDepth(1));
        }

        var gekuerzt = historie.TrimUndos();
        Assert.AreEqual(IFragmentStoreable.MaxUndos, gekuerzt.Count);
        Assert.AreEqual(0, gekuerzt[0].Depth);
        Assert.AreSame(historie[1000], gekuerzt[0]);
        Assert.AreEqual("Kommentar-500", gekuerzt[1].Comment);
        Assert.AreSame(historie[^1], gekuerzt[^1]);
        Assert.AreEqual("Kommentar-2999", gekuerzt[^1].Comment);

        // Kürzungs-Index fällt aufs Blatt (Tiefe 1): der angeschnittene Eintrag
        // (Kopf Index 1, Blatt Index 2) verschwindet komplett, kein Kopf-Splitter
        List<FragmentRecord> angeschnitten = [
            MinimalSpeicher.NavigationSatz("Eintrag-A"),
            MinimalSpeicher.NavigationSatz("Eintrag-B"),
            MinimalSpeicher.BlattSatz("Wert-B", "Nutzer", zeit, "Kommentar-B").WithDepth(1)
        ];
        for (var i = 0; i < IFragmentStoreable.MaxUndos - 1; i++) { angeschnitten.Add(MinimalSpeicher.NavigationSatz("Rest-" + i)); }

        var gerichtet = angeschnitten.TrimUndos();
        Assert.AreEqual(IFragmentStoreable.MaxUndos - 1, gerichtet.Count);
        Assert.AreEqual(0, gerichtet[0].Depth);
        Assert.AreSame(angeschnitten[3], gerichtet[0]);
        Assert.AreSame(angeschnitten[^1], gerichtet[^1]);
    }

    [TestMethod]
    public void SkipBlock_Setzt_Den_Stream_Exakt_Hinter_Den_Block() {
        using var ms = new MemoryStream();
        Assert.IsTrue(MinimalSpeicher.BlattSatz("start", string.Empty, DateTime.MinValue, string.Empty).Append(ms, 0));
        Assert.IsTrue(MinimalSpeicher.NavigationSatz("Blockpunkt-Eins").Append(ms, 1));
        Assert.IsTrue(MinimalSpeicher.NavigationSatz("Tiefer-Punkt").Append(ms, 2));
        Assert.IsTrue(MinimalSpeicher.NavigationSatz("Blockpunkt-Zwei").Append(ms, 1));
        Assert.IsTrue(MinimalSpeicher.BlattSatz("ende", string.Empty, DateTime.MinValue, string.Empty).Append(ms, 0));
        ms.Position = 0;

        if (FragmentRecord.TryReadNext(ms, 0) is not { } start) { Assert.Fail("Start-Satz nicht lesbar"); return; }

        Assert.AreEqual("start", start.StringContent);

        // Alle Sätze tiefer als Ebene 0 werden konsumiert, der Stream bleibt vor "ende"
        ms.SkipBlock(0);

        if (FragmentRecord.TryReadNext(ms, 0) is not { } ende) { Assert.Fail("Der Stream steht nach SkipBlock nicht vor dem nächsten Satz der Block-Ebene"); return; }

        Assert.AreEqual("ende", ende.StringContent);

        // Steht der nächste Satz schon auf der Block-Ebene, wird nichts verschoben
        using var leer = new MemoryStream();
        Assert.IsTrue(MinimalSpeicher.BlattSatz("nur-ein-satz", string.Empty, DateTime.MinValue, string.Empty).Append(leer, 0));
        leer.Position = 0;
        leer.SkipBlock(0);
        Assert.AreEqual(0L, leer.Position);
    }

    [TestMethod]
    public void DeserializeList_Liest_Items_Ueberspringt_Fremdtyp_Und_Liefert_Leere_Liste() {
        // Valider Block: zwei Items des Fixture-Typs, ein Item fremden Typs,
        // danach ein Satz der List-Ebene als sauberes Ende
        using var ms = new MemoryStream();
        Assert.IsTrue(FragmentRecord.Append(ms, 1, FragmentTagType.ItemAdd, "eins", "MinimalSpeicher"));
        Assert.IsTrue(MinimalSpeicher.BlattSatz("inhalt-1", string.Empty, DateTime.MinValue, string.Empty).Append(ms, 2));
        Assert.IsTrue(FragmentRecord.Append(ms, 1, FragmentTagType.ItemAdd, "zwei", "MinimalSpeicher"));
        Assert.IsTrue(MinimalSpeicher.BlattSatz("inhalt-2", string.Empty, DateTime.MinValue, string.Empty).Append(ms, 2));
        Assert.IsTrue(FragmentRecord.Append(ms, 1, FragmentTagType.ItemAdd, "fremd", "FremdTyp"));
        Assert.IsTrue(MinimalSpeicher.BlattSatz("inhalt-fremd", string.Empty, DateTime.MinValue, string.Empty).Append(ms, 2));
        Assert.IsTrue(MinimalSpeicher.NavigationSatz("Ende").Append(ms, 0));
        ms.Position = 0;

        if (FragmentStoreableExtension.DeserializeList(ms, 0, ItemErzeugen) is not { } liste) {
            Assert.Fail("Gültige Item-Liste wurde nicht gelesen");
            return;
        }

        Assert.AreEqual(2, liste.Count);
        Assert.AreEqual("inhalt-1", liste[0].Name);
        Assert.AreEqual("inhalt-2", liste[1].Name);

        // Der Stream steht sauber am nächsten Satz der List-Ebene
        if (FragmentRecord.TryReadNext(ms) is not { } restSatz) { Assert.Fail("Liste hat den Rest-Block verschluckt"); return; }

        Assert.AreEqual("Ende", restSatz.StringContent);

        // Kein tieferer Satz: leere Liste statt null
        using var leerStream = new MemoryStream();
        if (FragmentStoreableExtension.DeserializeList(leerStream, 0, ItemErzeugen) is not { } leere) {
            Assert.Fail("Leerer Block darf nicht null liefern");
            return;
        }

        Assert.AreEqual(0, leere.Count);
    }

    [TestMethod]
    public void DeserializeOrCreate_Nutzt_Bestehendes_Erstellt_Neues_Und_Liefert_Bei_Fehler_Null() {
        // Bestehende Instanz wird wiederverwendet und mit dem Block überschrieben
        using var ms = new MemoryStream();
        Assert.IsTrue(MinimalSpeicher.BlattSatz("geerbt", string.Empty, DateTime.MinValue, string.Empty).Append(ms, 1));
        ms.Position = 0;
        var bestehend = new MinimalSpeicher("alter-stand");

        if (FragmentStoreableExtension.DeserializeOrCreate(ms, 0, bestehend, NeuErzeugen) is not { } gleich) {
            Assert.Fail("Bestehende Instanz wurde nicht wiederverwendet");
            return;
        }

        Assert.AreSame(bestehend, gleich);
        Assert.AreEqual("geerbt", gleich.Name);

        // Ohne bestehende Instanz wird eine neue erzeugt und gefüllt
        ms.Position = 0;

        if (FragmentStoreableExtension.DeserializeOrCreate(ms, 0, null, NeuErzeugen) is not { } neu) {
            Assert.Fail("Neue Instanz wurde nicht erzeugt");
            return;
        }

        Assert.AreNotSame(bestehend, neu);
        Assert.AreEqual("geerbt", neu.Name);

        // Unlesbarer Block (fremder Empfänger-Typ): null statt Ausnahme
        using var fehlerStream = new MemoryStream();
        Assert.IsTrue(FragmentRecord.CreateNavigation(FragmentTagType.ItemPath, "fremd").Append(fehlerStream, 1));
        fehlerStream.Position = 0;
        var kaputt = FragmentStoreableExtension.DeserializeOrCreate(fehlerStream, 0, null, NeuErzeugen);
        Assert.IsNull(kaputt);
    }

    [TestMethod]
    public void VersionError_Warnt_Bei_Neuerer_Version_Und_HeadLeaf_Nimmt_VersionTag() {
        var ziel = new MinimalSpeicher();
        IFragmentStoreable schnitt = ziel;

        // Kopf-Blätter direkt: VersionTag wird übernommen, Daten-Sätze abgelehnt
        var versionSatz = FragmentRecord.Create((byte)FragmentTagType.VersionTag, FragmentDataType.String, Encoding.UTF8.GetBytes("2.30"), string.Empty, DateTime.MinValue, string.Empty);
        Assert.IsTrue(schnitt.DeserializeHeadLeaf(versionSatz));
        Assert.AreEqual("2.30", ziel.LoadedVersion);

        var datenSatz = MinimalSpeicher.BlattSatz("wert", string.Empty, DateTime.MinValue, string.Empty);
        Assert.IsFalse(schnitt.DeserializeHeadLeaf(datenSatz));

        // Geladen neuere Version als aktuell: Warnung mit der aktuellen Kennung
        var fehler = schnitt.VersionError();
        Assert.IsTrue(fehler is { Length: > 0 }, "Neuere Version muss eine Fehlermeldung liefern");
        StringAssert.Contains(fehler, "1.20");

        // Gleich alte und ältere Versionen sind erlaubt
        ziel.LoadedVersion = "1.20";
        Assert.AreEqual(string.Empty, schnitt.VersionError());
        ziel.LoadedVersion = "1.10";
        Assert.AreEqual(string.Empty, schnitt.VersionError());

        // End-to-End: Deserialize reicht den VersionTag-Satz an DeserializeHeadLeaf weiter
        using var ms = new MemoryStream();
        Assert.IsTrue(FragmentRecord.Append(ms, 0, FragmentTagType.VersionTag, "1.99"));
        Assert.IsTrue(MinimalSpeicher.BlattSatz("kopf-wert", string.Empty, DateTime.MinValue, string.Empty).Append(ms, 0));
        ms.Position = 0;
        Assert.IsTrue(ziel.Deserialize(ms, 0));
        Assert.AreEqual("1.99", ziel.LoadedVersion);
        Assert.AreEqual("kopf-wert", ziel.Name);
    }

    [TestMethod]
    public void Register_Unregister_Und_Reregister_Verdrahten_Das_Aenderungs_Bubbling() {
        var elternteil = new MinimalSpeicher("Eltern-Wert");
        var kind = new MinimalSpeicher("Kind-Wert");
        var kind2 = new MinimalSpeicher();
        elternteil.FragmentChanged += Eltern_Fragment_Geaendert;

        // Verdrahtung: Kind-Änderung löst am Parent aus; Argumente laufen unverändert durch
        elternteil.Register(kind);
        var args = kind.AenderungMelden("Kind-Neu", "Kommentar-Kind");
        Assert.AreEqual(1, _parentAufrufe);

        if (_letzteArgs is not { } gemeldet) {
            Assert.Fail("Parent hat die Kind-Änderung nicht erhalten");
            return;
        }

        Assert.AreSame(args, gemeldet);

        // Unterdrückungs-Kaskade: Parent-Sperrung gilt auch für das verdrahtete Kind
        elternteil.SuppressEvents();
        Assert.IsTrue(kind.IsEventsSuppressed());
        elternteil.ResumeEvents();
        Assert.IsFalse(kind.IsEventsSuppressed());

        // Unregister beendet Bubbling und Kaskade
        elternteil.Unregister(kind);
        _parentAufrufe = 0;
        _ = kind.AenderungMelden("Kind-Stumm", "Kommentar");
        Assert.AreEqual(0, _parentAufrufe);
        elternteil.SuppressEvents();
        Assert.IsFalse(kind.IsEventsSuppressed());
        elternteil.ResumeEvents();

        // Reregister verdrahtet bereits verdrahtete Kinder sicher neu: genau eine Kette
        elternteil.Reregister(kind);
        _parentAufrufe = 0;
        _ = kind.AenderungMelden("Kind-Neu-2", "Kommentar");
        Assert.AreEqual(1, _parentAufrufe);

        // Sammlungs-Überladung verdrahtet alle Kinder
        List<MinimalSpeicher> kinder = [kind, kind2];
        elternteil.Reregister(kinder);
        _parentAufrufe = 0;
        _ = kind.AenderungMelden("Kind-Liste-1", "Kommentar");
        _ = kind2.AenderungMelden("Kind-Liste-2", "Kommentar");
        Assert.AreEqual(2, _parentAufrufe);
    }

    [TestMethod]
    public void FragmentChanges_Of_Liefert_Werte_Meta_Und_Filtert_Nach_Key() {
        var zeit = new DateTime(2026, 3, 1, 10, 0, 0, DateTimeKind.Utc);

        // Zwei Journal-Einträge: je ein Navigationssatz (Tiefe 0) und ein Meta-Blatt (Tiefe 1)
        List<FragmentRecord> journal = [
            MinimalSpeicher.NavigationSatz("Spalte1"),
            MinimalSpeicher.BlattSatz("WertA", "NutzerA", zeit, "KommentarA").WithDepth(1),
            MinimalSpeicher.NavigationSatz("Spalte2"),
            MinimalSpeicher.BlattSatz("WertB", "NutzerB", zeit.AddMinutes(5), "KommentarB").WithDepth(1)
        ];

        var alle = FragmentChanges.Of(journal, null);
        Assert.AreEqual(2, alle.Count);

        Assert.AreEqual(0, alle[0].Start);
        Assert.AreEqual(1, alle[0].Leaf);
        Assert.AreEqual("WertA", alle[0].Wert);
        Assert.AreEqual("KommentarA", alle[0].Kommentar);
        Assert.AreEqual("NutzerA", alle[0].Benutzer);
        Assert.AreEqual(zeit, alle[0].ZeitUtc);
        StringAssert.Contains(alle[0].Pfad, "Spalte1");

        Assert.AreEqual(2, alle[1].Start);
        Assert.AreEqual(3, alle[1].Leaf);
        Assert.AreEqual("WertB", alle[1].Wert);
        Assert.AreEqual("KommentarB", alle[1].Kommentar);
        Assert.AreEqual("NutzerB", alle[1].Benutzer);

        // Filter-Kette (Standard-Name "1" für den Fixture-Zahlraum, Key exakt):
        // nur der Eintrag von Spalte2 bleibt
        List<(string Typ, string Key)> filter = [("1", "Spalte2")];
        var gefiltert = FragmentChanges.Of<MinimalSpeicher>(journal, filter);
        Assert.AreEqual(1, gefiltert.Count);
        Assert.AreEqual("WertB", gefiltert[0].Wert);
        Assert.AreEqual("KommentarB", gefiltert[0].Kommentar);
    }

    #endregion

    #region Helpers

    /// <summary>
    /// Zähler der Parent-Anmeldungen; der Handler zählt jedes Bubbling-Ereignis.
    /// </summary>
    private void Eltern_Fragment_Geaendert(object? sender, FragmentChangedEventArgs e) {
        _ = sender;
        _parentAufrufe++;
        _letzteArgs = e;
    }

    /// <summary>
    /// Empfänger-Fabrik für DeserializeList: nur der Fixture-Typ wird erzeugt,
    /// fremde Typen liefern null (das Segment wird übersprungen).
    /// </summary>
    private static MinimalSpeicher? ItemErzeugen(FragmentRecord kopf) {
        if (kopf.TypeContent == "MinimalSpeicher") { return new MinimalSpeicher(); }

        return null;
    }

    /// <summary>
    /// Empfänger-Fabrik für DeserializeOrCreate.
    /// </summary>
    private static MinimalSpeicher NeuErzeugen() => new();

    /// <summary>
    /// Liest alle Sätze des Streams (jede Tiefe) in eine Liste.
    /// </summary>
    private static List<FragmentRecord> SaetzeLesen(Stream stream) {
        List<FragmentRecord> result = [];
        while (FragmentRecord.TryReadNext(stream) is { } satz) { result.Add(satz); }

        return result;
    }

    /// <summary>
    /// Index des ersten Satzes mit dem gesuchten Tag; -1 wenn fehlend.
    /// </summary>
    private static int IndexVonTag(List<FragmentRecord> saetze, FragmentTagType tag) {
        for (var i = 0; i < saetze.Count; i++) {
            if (saetze[i].TagType == tag) { return i; }
        }

        return -1;
    }

    /// <summary>
    /// Repräsentiert ein minimales Fragment-Speicher-Objekt: ein einziger String-Wert
    /// mit eigenem Empfänger-Zahlraum — kleinste legitime Implementierung des Interfaces
    /// für Roundtrip-, Kürzungs- und Verdrahtungs-Tests.
    /// </summary>
    private sealed class MinimalSpeicher : IFragmentStoreable {

        /// <summary>
        /// Eigener Empfänger-Zahlraum des Fixture: Wert 1 = der Name.
        /// </summary>
        private enum Wert : byte {
            Bezeichner = 1
        }

        #region Constructors

        public MinimalSpeicher() { }

        public MinimalSpeicher(string startWert) => Name = startWert;

        #endregion

        #region Properties

        public EventSuppressCounter EventSuppressor { get; } = new();

        public event EventHandler<FragmentChangedEventArgs>? FragmentChanged;

        /// <summary>
        /// Aktuelle Versions-Kennung des Fixture für die Versions-Prüfung.
        /// </summary>
        public string CurrentVersion => "1.20";

        /// <summary>
        /// Beim Laden übernommene Versions-Kennung.
        /// </summary>
        public string LoadedVersion { get; set; } = string.Empty;

        /// <summary>
        /// Der eine Inhalt des Fixture.
        /// </summary>
        public string Name { get; private set; } = string.Empty;

        #endregion

        #region Methods

        public string Update(IFragmentStoreable source, string comment) {
            if (source is not MinimalSpeicher other) { return "Fremder Typ: " + source.GetType().Name; }

            Name = other.Name;
            return string.Empty;
        }

        public bool SerializeCore(Stream stream, int depth) => FragmentRecord.Append(stream, depth, Wert.Bezeichner, Name);

        public bool DeserializeThis(Stream stream, FragmentRecord record) {
            if (record.LeafType == (byte)Wert.Bezeichner && record.DataType == FragmentDataType.String) {
                Name = record.StringContent;
                return true;
            }

            return false;
        }

        public void OnFragmentChanged(FragmentChangedEventArgs e) => FragmentChanged?.Invoke(this, e);

        /// <summary>
        /// Meldet eine Wert-Änderung als Benutzerbefehl und liefert die erzeugten Argumente.
        /// </summary>
        public FragmentChangedEventArgs AenderungMelden(string neuerWert, string kommentar) {
            var args = new FragmentChangedEventArgs(this, Wert.Bezeichner, neuerWert, kommentar);
            OnFragmentChanged(args);
            return args;
        }

        /// <summary>
        /// Navigationssatz des Fixture-Zahlraums (Basis-Tiefe 0, ohne Meta).
        /// </summary>
        public static FragmentRecord NavigationSatz(string key) => FragmentRecord.CreateNavigation(Wert.Bezeichner, key);

        /// <summary>
        /// Daten-Satz des Fixture-Zahlraums (Basis-Tiefe 0); mit MinValue-Zeit ohne Meta.
        /// </summary>
        public static FragmentRecord BlattSatz(string wert, string benutzer, DateTime zeitUtc, string kommentar) =>
            FragmentRecord.Create((byte)Wert.Bezeichner, FragmentDataType.String, Encoding.UTF8.GetBytes(wert), benutzer, zeitUtc, kommentar);

        #endregion
    }

    #endregion
}
