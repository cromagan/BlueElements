// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.IO;

namespace BlueTable.Tests;

/// <summary>
/// Prüft die generische Schlüssel-Sammlung KeyedItemCollection&lt;TItem&gt; komplett im Speicher:
/// Aufnahme mit Dubletten-Schutz, Schlüssel-Suche, Entfernen, Umbenennen, Reihenfolge-Operationen,
/// Leeren und Verwerfen, die Verwerfungs-Verdrahtung der Items sowie die Get-or-Create-Fabrik
/// mit Update-Abgleich. Grundlage ist die Test-Fixture TestEintrag mit GeordneteSammlung
/// (eigene Reihenfolge) und LoseSammlung (nur Dictionary-Ablage).
/// </summary>
[TestClass]
public class KeyedItemCollectionTests {

    #region Fields

    /// <summary>
    /// Zähler der FragmentChanged-Aufrufe im zugehörigen Test.
    /// </summary>
    private int _fragmentZaehler;

    /// <summary>
    /// Zähler der ItemAdded-Aufrufe im zugehörigen Test.
    /// </summary>
    private int _hinzufuegZaehler;

    /// <summary>
    /// Zähler der ItemRemoved-Aufrufe im zugehörigen Test.
    /// </summary>
    private int _entferntZaehler;

    /// <summary>
    /// Das zuletzt per ItemRemoved gemeldete Item.
    /// </summary>
    private TestEintrag? _letztesEntferntesItem;

    #endregion

    #region Methods

    /// <summary>
    /// Add nimmt neue Items auf und meldet Benutzer-Befehle über FragmentChanged;
    /// Dubletten, null und leere Schlüssel werden abgelehnt, ohne den Bestand zu ändern.
    /// AddRange nimmt Gültiges auf, überspringt Fehlerhafte und meldet den ersten Fehler.
    /// </summary>
    [TestMethod]
    public void Aufnahme_Add_Und_AddRange_Lehnt_Dubletten_Ab() {
        var sammlung = new GeordneteSammlung();
        sammlung.FragmentChanged += FragmentGeaendertMerken;

        var a = new TestEintrag("a");

        Assert.IsTrue(sammlung.Add(a).IsSuccessful);
        Assert.AreEqual(1, _fragmentZaehler);
        Assert.AreEqual(1, sammlung.Count);

        // Dublette unter gleichem Schlüssel: Ablehnung ohne Bestands-Änderung
        var dublette = new TestEintrag("a");
        var erg = sammlung.Add(dublette);

        Assert.IsTrue(erg.IsFailed);
        Assert.IsTrue(erg.FailedReason is { Length: > 0 });
        Assert.AreEqual(1, sammlung.Count);
        Assert.AreSame(a, sammlung.GetByKey("a"));
        Assert.IsFalse(dublette.IsDisposed);

        // null und leerer Schlüssel: Ablehnung ohne Journal-Versand
        Assert.IsTrue(sammlung.Add(null).IsFailed);
        Assert.IsTrue(sammlung.Add(new TestEintrag(string.Empty)).IsFailed);
        Assert.AreEqual(1, _fragmentZaehler);

        // AddRange: Gültige kommen rein, die Dublette wird übersprungen, der Fehler geht ins Ergebnis
        var stapel = new List<TestEintrag> { new TestEintrag("b"), new TestEintrag("c"), dublette };

        Assert.IsTrue(sammlung.AddRange(stapel).IsFailed);
        Assert.AreEqual(3, sammlung.Count);
        Assert.IsTrue(sammlung.Contains("b"));
        Assert.IsTrue(sammlung.Contains("c"));
        Assert.IsFalse(sammlung.Contains(dublette));
        Assert.IsTrue(sammlung.AddRange(new List<TestEintrag>()).IsSuccessful);
    }

    /// <summary>
    /// GetByKey, Contains und IndexOf liefern Treffer (auch groß-/kleinschreibungsunabhängig)
    /// und melden Fehlgriffe über null, false und -1, ohne den Bestand zu ändern.
    /// </summary>
    [TestMethod]
    public void Suche_GetByKey_Contains_Und_IndexOf_Treffer_Und_Fehlgriff() {
        var sammlung = new GeordneteSammlung();
        var a = new TestEintrag("alpha");
        var b = new TestEintrag("beta");

        _ = sammlung.Add(a, ChangeFlags.None, string.Empty);
        _ = sammlung.Add(b, ChangeFlags.None, string.Empty);

        Assert.IsTrue(sammlung.Contains("alpha"));
        Assert.IsTrue(sammlung.Contains("ALPHA")); // Vergleich gemäß CaseSensitive = false
        Assert.IsFalse(sammlung.Contains("gamma"));
        Assert.AreSame(a, sammlung.GetByKey("alpha"));
        Assert.AreSame(a, sammlung.GetByKey("Alpha"));
        Assert.IsNull(sammlung.GetByKey("gamma"));
        Assert.IsNull(sammlung.GetByKey(null));
        Assert.IsNull(sammlung.GetByKey(string.Empty));
        Assert.AreSame(a, sammlung["ALPHA"]);

        Assert.IsTrue(sammlung.Contains(a));
        Assert.IsFalse(sammlung.Contains(new TestEintrag("alpha"))); // nur exakt diese Instanz zählt

        Assert.AreEqual(0, sammlung.IndexOf(a));
        Assert.AreEqual(1, sammlung.IndexOf(b));
        Assert.AreEqual(-1, sammlung.IndexOf(null));
        Assert.AreEqual(-1, sammlung.IndexOf(new TestEintrag("alpha")));

        Assert.IsNull(sammlung[-1]);
        Assert.IsNull(sammlung[2]);

        var liste = sammlung.ToList();

        Assert.AreEqual(2, liste.Count);
        Assert.AreSame(a, liste[0]);
        Assert.AreSame(b, liste[1]);
    }

    /// <summary>
    /// Remove nimmt per Schlüssel und per Item-Referenz aus, meldet fehlende Schlüssel,
    /// null und Doppel-Entfernung als Fehlschlag ohne Exception und lässt den Rest
    /// des Bestandes unangetastet.
    /// </summary>
    [TestMethod]
    public void Entfernen_Remove_Nach_Key_Und_Item_Scheitert_Sauber() {
        var sammlung = new GeordneteSammlung();
        var a = new TestEintrag("a");
        var b = new TestEintrag("b");
        var c = new TestEintrag("c");
        var stapel = new List<TestEintrag> { a, b, c };

        Assert.IsTrue(sammlung.AddRange(stapel, ChangeFlags.None, string.Empty).IsSuccessful);
        Assert.AreEqual(3, sammlung.Count);

        Assert.IsTrue(sammlung.Remove("b").IsSuccessful);
        Assert.AreEqual(2, sammlung.Count);
        Assert.IsFalse(sammlung.Contains("b"));
        Assert.IsTrue(sammlung.Contains("a"));
        Assert.IsTrue(sammlung.Contains("c"));

        Assert.IsTrue(sammlung.Remove(a).IsSuccessful);
        Assert.AreEqual(1, sammlung.Count);
        Assert.IsFalse(sammlung.Contains(a));

        var erg = sammlung.Remove("unbekannt");

        Assert.IsTrue(erg.IsFailed);
        Assert.IsTrue(erg.FailedReason is { Length: > 0 });
        Assert.AreEqual(1, sammlung.Count);

        Assert.IsTrue(sammlung.Remove((TestEintrag?)null).IsFailed);

        Assert.IsTrue(sammlung.Remove("c").IsSuccessful);
        Assert.IsTrue(sammlung.Remove("c").IsFailed); // Doppel-Entfernung bleibt sauber
        Assert.AreEqual(0, sammlung.Count);
        Assert.IsFalse(c.IsDisposed); // Remove verwirft das Item nicht (DisposeOnRemove = false)
    }

    [TestMethod]
    public void Journal_Liest_Aufeinanderfolgende_Loeschsaetze_Auch_Bei_Wiederholung_Vollstaendig() {
        using var sammlung = new GeordneteSammlung();
        using var journal = new MemoryStream();
        var bleibt = new TestEintrag("bleibt");
        Assert.IsTrue(sammlung.Add(bleibt, ChangeFlags.None, string.Empty).IsSuccessful);

        foreach (var key in new[] { "a", "b" }) {
            Assert.IsTrue(sammlung.Add(new TestEintrag(key), ChangeFlags.None, string.Empty).IsSuccessful);
            Assert.IsTrue(FragmentRecord.Append(journal, 1, FragmentTagType.ItemPath, key));
            Assert.IsTrue(FragmentRecord.Append(journal, 2, FragmentTagType.ItemRemove, string.Empty));
        }

        var blockEnde = journal.Position;
        Assert.IsTrue(FragmentRecord.Append(journal, 0, FragmentTagType.Eof, string.Empty));

        for (var durchlauf = 0; durchlauf < 2; durchlauf++) {
            journal.Position = 0;
            Assert.IsTrue(sammlung.Deserialize(journal, 1));
            Assert.AreEqual(blockEnde, journal.Position);
            Assert.AreSame(bleibt, sammlung[0]);
            Assert.HasCount(1, sammlung);
            Assert.AreEqual(FragmentTagType.Eof, FragmentRecord.TryReadNext(journal, 0)?.TagType);
            Assert.AreEqual(journal.Length, journal.Position);
        }
    }

    /// <summary>
    /// ChangeKey benennt einen Eintrag unter Erhalt der Instanz um; eine Kollision mit einem
    /// belegten Ziel-Schlüssel wird abgelehnt und legt das Item unter dem alten Schlüssel zurück.
    /// Fehlende Quell-Schlüssel und Groß-/Kleinschreibungs-Varianten des Ziels sind kein Fehler.
    /// </summary>
    [TestMethod]
    public void Umbenennen_ChangeKey_Erfolg_Und_Kollision_Abgelehnt() {
        var sammlung = new GeordneteSammlung();
        var a = new TestEintrag("a");
        var b = new TestEintrag("b");

        _ = sammlung.Add(a, ChangeFlags.None, string.Empty);
        _ = sammlung.Add(b, ChangeFlags.None, string.Empty);

        Assert.AreEqual(string.Empty, sammlung.ChangeKey("a", "aa"));
        Assert.IsFalse(sammlung.Contains("a"));
        Assert.AreSame(a, sammlung.GetByKey("aa"));

        // Ziel-Schlüssel belegt: Ablehnung, das Item bleibt unter dem alten Schlüssel erreichbar
        Assert.IsTrue(sammlung.ChangeKey("aa", "b") is { Length: > 0 });
        Assert.AreSame(a, sammlung.GetByKey("aa"));
        Assert.AreSame(b, sammlung.GetByKey("b"));
        Assert.AreEqual(2, sammlung.Count);

        // Fehlender Quell-Schlüssel: kein Fehler
        Assert.AreEqual(string.Empty, sammlung.ChangeKey("fehlt", "woanders"));
        Assert.AreEqual(2, sammlung.Count);

        // Ziel wie Quelle gemäß Comparer gleich: kein Fehler, keine Änderung
        Assert.AreEqual(string.Empty, sammlung.ChangeKey("B", "b"));
        Assert.AreSame(b, sammlung.GetByKey("b"));
    }

    /// <summary>
    /// Move und InsertAt arbeiten mit Einfüge-Slots (vor dem dort stehenden Eintrag, wie
    /// beim Spalten-Drag), Swap tauscht direkt; ungültige Indizes, Items außerhalb der
    /// Ablage und null führen zu einem aufgeräumten No-Op.
    /// Ohne eigene Reihenfolge bleiben die Position-Operationen wirkungslos.
    /// </summary>
    [TestMethod]
    public void Reihenfolge_Move_Swap_Und_InsertAt_Tolerieren_Invalid_Indizes() {
        var sammlung = new GeordneteSammlung();
        var x = new TestEintrag("x");
        var y = new TestEintrag("y");
        var z = new TestEintrag("z");

        _ = sammlung.Add(x, ChangeFlags.None, string.Empty);
        _ = sammlung.Add(y, ChangeFlags.None, string.Empty);
        _ = sammlung.Add(z, ChangeFlags.None, string.Empty);

        Assert.AreEqual("x", SchluesselVon(sammlung[0]));
        Assert.AreEqual("y", SchluesselVon(sammlung[1]));
        Assert.AreEqual("z", SchluesselVon(sammlung[2]));

        sammlung.Move(0, 2);
        Assert.AreEqual("y", SchluesselVon(sammlung[0]));
        Assert.AreEqual("x", SchluesselVon(sammlung[1]));
        Assert.AreEqual("z", SchluesselVon(sammlung[2]));

        sammlung.Swap(0, 1);
        Assert.AreEqual("x", SchluesselVon(sammlung[0]));
        Assert.AreEqual("y", SchluesselVon(sammlung[1]));

        // Ungültige Indizes: keine Änderung, keine Korruption
        sammlung.Move(7, 1);
        sammlung.Move(-1, 0);
        sammlung.Swap(0, 9);
        Assert.AreEqual("x", SchluesselVon(sammlung[0]));
        Assert.AreEqual("y", SchluesselVon(sammlung[1]));
        Assert.AreEqual("z", SchluesselVon(sammlung[2]));
        Assert.AreEqual(3, sammlung.Count);

        sammlung.InsertAt(sammlung.GetByKey("z"), 0);
        Assert.AreEqual("z", SchluesselVon(sammlung[0]));
        Assert.AreEqual("x", SchluesselVon(sammlung[1]));

        // Index wird auf das gültige Ende geklemmt
        sammlung.InsertAt(sammlung.GetByKey("x"), 99);
        Assert.AreEqual("y", SchluesselVon(sammlung[1]));
        Assert.AreEqual("x", SchluesselVon(sammlung[2]));

        // Nicht abgelegte Items und null bleiben ohne Wirkung
        sammlung.InsertAt(new TestEintrag("neu"), 0);
        sammlung.InsertAt(null, 0);
        Assert.AreEqual(3, sammlung.Count);
        Assert.AreEqual("z", SchluesselVon(sammlung[0]));

        Assert.IsNull(sammlung[-1]);
        Assert.IsNull(sammlung[3]);

        // Ohne eigene Reihenfolge: Position-Operationen sind No-Ops;
        // Index-Zugriff ist ein Programmierfehler (Develop-Meldung, hier nicht testbar)
        var lose = new LoseSammlung();
        var p = new TestEintrag("p");

        _ = lose.Add(p, ChangeFlags.None, string.Empty);

        lose.Move(0, 0);
        lose.Swap(0, 0);
        Assert.AreEqual(1, lose.Count);
        Assert.IsTrue(lose.IndexOf(p) >= 0); // die Dictionary-Reihenfolge trägt die Position
    }

    /// <summary>
    /// Clear räumt den Bestand, ohne die Items zu verwerfen; Dispose leert die Sammlung,
    /// verwirft die verbliebenen Items, verweigert danach jede Änderung und ist idempotent.
    /// </summary>
    [TestMethod]
    public void Leeren_Clear_Und_Dispose_Verwerfen_Sammlung_Und_Items() {
        var sammlung = new GeordneteSammlung();
        var a = new TestEintrag("a");
        var b = new TestEintrag("b");

        _ = sammlung.Add(a, ChangeFlags.None, string.Empty);
        _ = sammlung.Add(b, ChangeFlags.None, string.Empty);

        Assert.IsTrue(sammlung.Clear("Leeren im Test").IsSuccessful);
        Assert.AreEqual(0, sammlung.Count);
        Assert.IsFalse(a.IsDisposed);
        Assert.IsFalse(b.IsDisposed);

        // Die geleerte Sammlung bleibt benutzbar
        Assert.IsTrue(sammlung.Add(a, ChangeFlags.None, string.Empty).IsSuccessful);
        Assert.AreEqual(1, sammlung.Count);

        sammlung.Dispose();

        Assert.IsTrue(sammlung.IsDisposed);
        Assert.IsTrue(a.IsDisposed);    // verbliebenes Item wird mit verworfen
        Assert.IsFalse(b.IsDisposed);   // per Clear entfernt: nicht mehr Bestand der Sammlung
        Assert.IsNull(sammlung.GetByKey("a"));
        Assert.AreEqual(0, sammlung.Count);
        Assert.IsTrue(sammlung.Add(new TestEintrag("c")).IsFailed);
        Assert.IsTrue(sammlung.Remove("a").IsFailed);
        Assert.IsTrue(sammlung.Clear("Leeren im Test").IsFailed);

        sammlung.Dispose(); // Mehrfachaufruf ist wirkungslos

        Assert.IsTrue(sammlung.IsDisposed);
    }

    /// <summary>
    /// Das Verwerfen eines Items trägt seinen Eintrag über die Disposed-Verdrahtung aus
    /// der Sammlung aus und meldet ihn über ItemRemoved; die Sammlung selbst bleibt benutzbar.
    /// </summary>
    [TestMethod]
    public void Verdrahtung_Item_Verwerfung_Traegt_Eintrag_Aus() {
        var sammlung = new GeordneteSammlung();
        var item = new TestEintrag("kontakt");
        var zweites = new TestEintrag("vertrag");

        sammlung.ItemAdded += HinzugefuegtMerken;
        sammlung.ItemRemoved += EntferntMerken;

        _ = sammlung.Add(item, ChangeFlags.None, string.Empty);
        _ = sammlung.Add(zweites, ChangeFlags.None, string.Empty);
        Assert.AreEqual(2, _hinzufuegZaehler);

        item.Dispose(); // die Verwerfungs-Verdrahtung muss den Eintrag austragen

        Assert.IsFalse(sammlung.IsDisposed);
        Assert.IsFalse(sammlung.Contains("kontakt"));
        Assert.AreEqual(1, sammlung.Count);
        Assert.AreSame(zweites, sammlung.GetByKey("vertrag"));
        Assert.AreEqual(1, _entferntZaehler);
        Assert.AreSame(item, _letztesEntferntesItem);

        // Doppeltes Dispose des Items bleibt ohne zweite Meldung
        item.Dispose();
        Assert.AreEqual(1, _entferntZaehler);
    }

    /// <summary>
    /// GetOrCreateAndAdd beschafft neue Items über die Fabrik, liefert bestehende Instanzen
    /// wieder und lehnt unbekannte Typen ab. Der Update-Abgleich übernimmt die Werte gemeinsamer
    /// Einträge, beschafft fehlende, entfernt Überbleibsel samt Verwerfen und läuft wiederholbar.
    /// </summary>
    [TestMethod]
    public void Fabrik_GetOrCreateAndAdd_Und_Update_Gleicht_Bestand_Ab() {
        var ziel = new GeordneteSammlung();
        var bestand = ziel.GetOrCreateAndAdd("n1", nameof(TestEintrag), ChangeFlags.None, string.Empty);

        if (bestand is not { } item1) { Assert.Fail("Fabrik hat kein Item erzeugt"); return; }

        Assert.AreEqual("n1", item1.KeyName);
        Assert.AreSame(item1, ziel.GetOrCreateAndAdd("n1", nameof(TestEintrag), ChangeFlags.None, string.Empty));
        Assert.AreEqual(1, ziel.Count);

        // Unbekannter Typ: Ablehnung ohne Bestands-Änderung
        Assert.IsNull(ziel.GetOrCreateAndAdd("unbekannt", "UnbekannterTyp", ChangeFlags.None, string.Empty));
        Assert.AreEqual(1, ziel.Count);
        Assert.IsNull(ziel.GetByKey("unbekannt"));

        var quelle = new GeordneteSammlung();
        var quelA = new TestEintrag("n1", "Wert-A");
        var quelB = new TestEintrag("n2", "Wert-B");

        _ = quelle.Add(quelA, ChangeFlags.None, string.Empty);
        _ = quelle.Add(quelB, ChangeFlags.None, string.Empty);

        // Überbleibsel anlegen: n3 fehlt in der Quelle und muss danach weg sein
        var quelC = new TestEintrag("n3");
        _ = ziel.Add(quelC, ChangeFlags.None, string.Empty);

        var fehler = ziel.Update(quelle.ToList(), ChangeFlags.None, "Abgleich");

        Assert.AreEqual(string.Empty, fehler, "Update meldet: " + fehler);
        Assert.AreEqual(2, ziel.Count);
        Assert.AreSame(item1, ziel.GetByKey("n1")); // bestehende Instanz behält ihre Identität
        Assert.AreEqual("Wert-A", item1.Wert);

        var aufgenommen = ziel.GetByKey("n2");

        if (aufgenommen is not { } item2) { Assert.Fail("Quell-Item 'n2' wurde nicht beschafft"); return; }

        Assert.AreEqual("Wert-B", item2.Wert);
        Assert.IsFalse(ziel.Contains("n3"));
        Assert.IsTrue(quelC.IsDisposed); // Überbleibsel werden entfernt und verworfen

        // Wiederholung ist wirkungslos
        Assert.AreEqual(string.Empty, ziel.Update(quelle.ToList(), ChangeFlags.None, "Abgleich"));
        Assert.AreEqual(2, ziel.Count);
    }

    #endregion

    #region Helpers

    /// <summary>
    /// Zählt die FragmentChanged-Meldungen der Sammlung.
    /// </summary>
    private void FragmentGeaendertMerken(object? sender, FragmentChangedEventArgs e) => _fragmentZaehler++;

    /// <summary>
    /// Zählt die ItemAdded-Meldungen der Sammlung.
    /// </summary>
    private void HinzugefuegtMerken(object? sender, TestEintrag e) => _hinzufuegZaehler++;

    /// <summary>
    /// Merkt das zuletzt entfernte Item und zählt die Meldung.
    /// </summary>
    private void EntferntMerken(object? sender, TestEintrag e) {
        _letztesEntferntesItem = e;
        _entferntZaehler++;
    }

    /// <summary>
    /// Liefert den Schlüssel des Items; fehlt es, bricht der Test ab.
    /// </summary>
    private static string SchluesselVon(TestEintrag? item) {
        if (item is not { } eintrag) { Assert.Fail("Item fehlt in der Reihenfolge"); return string.Empty; }

        return eintrag.KeyName;
    }

    /// <summary>
    /// Test-Item für die Sammlung: benannter Eintrag mit Beispiel-Wert und eigener
    /// Verwerfungs-Meldung; die Fragment-Schnittstellen bleiben absichtlich ohne Datei-Format.
    /// </summary>
    private sealed class TestEintrag(string keyName) : IHasKeyName, IFragmentStoreable, IDisposableExtended {

        #region Constructors

        /// <summary>
        /// Erstellt den Eintrag mit eigenem Beispiel-Wert; für Quell-Items des Abgleichs.
        /// </summary>
        public TestEintrag(string keyName, string wert) : this(keyName) { Wert = wert; }

        #endregion

        #region Properties

        /// <summary>
        /// Schlüssel des Eintrags.
        /// </summary>
        public string KeyName { get; } = keyName;

        /// <summary>
        /// Beispiel-Wert, dessen Übernahme der Update-Pfad zeigt.
        /// </summary>
        public string Wert { get; private set; } = string.Empty;

        /// <summary>
        /// True, sobald der Eintrag verworfen wurde.
        /// </summary>
        public bool IsDisposed { get; private set; }

        /// <summary>
        /// Zähler der aktiven Event-Unterdrückungen.
        /// </summary>
        public EventSuppressCounter EventSuppressor { get; } = new();

        #endregion

        #region Events

        /// <summary>
        /// Wird beim Verwerfen ausgelöst.
        /// </summary>
        public event EventHandler? Disposed;

        /// <summary>
        /// Bubbling-Event für Fragment-Änderungen.
        /// </summary>
        public event EventHandler<FragmentChangedEventArgs>? FragmentChanged;

        #endregion

        #region Methods

        /// <summary>
        /// Verwirft den Eintrag; das Disposed-Event feuert einmalig.
        /// </summary>
        public void Dispose() {
            if (IsDisposed) { return; }

            IsDisposed = true;
            OnDisposed();
            Disposed = null;
            FragmentChanged = null;
        }

        /// <summary>
        /// Löst das Disposed-Event aus; IsDisposed ist zu diesem Zeitpunkt bereits true.
        /// </summary>
        private void OnDisposed() {
            if (IsDisposed) { Disposed?.Invoke(this, System.EventArgs.Empty); }
        }

        /// <summary>
        /// Löst das FragmentChanged-Event aus; nach dem Verwerfen oder während einer Unterdrückung still.
        /// </summary>
        public void OnFragmentChanged(FragmentChangedEventArgs e) {
            if (IsDisposed || EventSuppressor.IsSuppressed) { return; }

            FragmentChanged?.Invoke(this, e);
        }

        /// <summary>
        /// Übernimmt den Beispiel-Wert der Quelle; fremde Quell-Typen liefern einen Fehlergrund.
        /// </summary>
        public string Update(IFragmentStoreable source, string comment) {
            if (source is not TestEintrag quelle) { return "Quelltyp ungültig"; }

            Wert = quelle.Wert;
            return string.Empty;
        }

        /// <summary>
        /// Schreibt keinen Inhalt; die Fixture braucht kein Datei-Format.
        /// </summary>
        public bool SerializeCore(Stream stream, int depth) => true;

        /// <summary>
        /// Verarbeitet keine Sätze; die Fixture braucht kein Datei-Format.
        /// </summary>
        public bool DeserializeThis(Stream stream, FragmentRecord record) => true;

        #endregion
    }

    /// <summary>
    /// Sammlung mit eigener Reihenfolge: neue Items hängen hinten an, entfernte fallen
    /// aus der Reihenfolge; Indexer, IndexOf, Move, Swap und InsertAt arbeiten darauf.
    /// </summary>
    private sealed class GeordneteSammlung : KeyedItemCollection<TestEintrag> {

        #region Fields

        /// <summary>
        /// Eigene Reihenfolge der Aufnahme.
        /// </summary>
        private readonly List<TestEintrag> _reihenfolge = [];

        #endregion

        #region Methods

        /// <summary>
        /// Erzeugt den Eintrag zum bekannten Typ; fremde Typen werden abgelehnt.
        /// </summary>
        protected override TestEintrag? Create(string keyName, string typeName) {
            if (typeName != nameof(TestEintrag)) { return null; }

            return new TestEintrag(keyName);
        }

        /// <summary>
        /// Liefert die eigene Reihenfolge; das Schreiben übernimmt sie.
        /// </summary>
        public override IReadOnlyList<TestEintrag>? Order {
            get => _reihenfolge;
            set {
                if (value is not List<TestEintrag> neu) { return; }

                _reihenfolge.Clear();
                _reihenfolge.AddRange(neu);
            }
        }

        /// <summary>
        /// Hängt neue Items an die Reihenfolge an.
        /// </summary>
        protected override void OnItemAdded(TestEintrag item, ChangeFlags reason, string comment) {
            base.OnItemAdded(item, reason, comment);

            if (!_reihenfolge.Contains(item)) { _reihenfolge.Add(item); }
        }

        /// <summary>
        /// Nimmt entfernte Items aus der Reihenfolge.
        /// </summary>
        protected override void OnItemRemoved(TestEintrag item, ChangeFlags reason, string comment) {
            base.OnItemRemoved(item, reason, comment);

            _ = _reihenfolge.Remove(item);
        }

        #endregion
    }

    /// <summary>
    /// Sammlung ohne eigene Reihenfolge: nur die Dictionary-Ablage trägt den Bestand,
    /// Position-Operationen sind damit No-Ops und der Index-Indexer liefert null.
    /// </summary>
    private sealed class LoseSammlung : KeyedItemCollection<TestEintrag> {

        #region Methods

        /// <summary>
        /// Erzeugt den Eintrag zum bekannten Typ; fremde Typen werden abgelehnt.
        /// </summary>
        protected override TestEintrag? Create(string keyName, string typeName) {
            if (typeName != nameof(TestEintrag)) { return null; }

            return new TestEintrag(keyName);
        }

        #endregion
    }

    #endregion
}
