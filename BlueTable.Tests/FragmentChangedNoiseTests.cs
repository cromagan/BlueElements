// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.IO;
using BlueControls.Classes;

namespace BlueTable.Tests;

/// <summary>
/// Prüft, dass FragmentChanged nur bei echten Änderungen feuert: Lade- und Bulk-Pfade
/// (ChangeFlags.None), Fehlschläge ohne Bestands-Änderung, Reihenfolge- und Umbenennungs-
/// Operationen, die Ereignis-Unterdrückung, das Verwerfen und der komplette Deserialize-
/// Neuaufbau bleiben ereignisstumm; jedes echte Ereignis erreicht den Zähler genau einmal
/// (keine Doppel-Verdrahtung, kein Echo nach Resume, kein Aufrundungs-Rauschen bei PointM).
/// Grundlage ist die Fixture TestItem in GeordneteSammlung.
/// </summary>
[TestClass]
public class FragmentChangedNoiseTests {

    #region Fields

    /// <summary>
    /// Alle FragmentChanged-Argumente der getesteten Sammlung, in Reihenfolge des Eintreffens.
    /// </summary>
    private readonly List<FragmentChangedEventArgs> _sammlungArgs = [];

    /// <summary>
    /// Alle FragmentChanged-Argumente der getesteten Items, in Reihenfolge des Eintreffens.
    /// </summary>
    private readonly List<FragmentChangedEventArgs> _itemArgs = [];

    /// <summary>
    /// Alle FragmentChanged-Argumente des getesteten Punktes, in Reihenfolge des Eintreffens.
    /// </summary>
    private readonly List<FragmentChangedEventArgs> _punktArgs = [];

    #endregion

    #region Methods

    /// <summary>
    /// null, leerer Schlüssel und Dublette werden abgelehnt, ohne ein FragmentChanged
    /// auszulösen; erst die erfolgreiche Aufnahme feuert — und auch ein zweiter,
    /// scheiternder Aufnahme-Versuch bleibt danach still.
    /// </summary>
    [TestMethod]
    public void Aufnahme_Fehlschlaege_Feuern_Kein_FragmentChanged() {
        var sammlung = new GeordneteSammlung();
        sammlung.FragmentChanged += Sammlung_Fragment_Geaendert;
        var item = new TestItem("a");

        Assert.IsTrue(sammlung.Add(null).IsFailed);
        Assert.IsTrue(sammlung.Add(new TestItem(string.Empty)).IsFailed);
        Assert.AreEqual(0, _sammlungArgs.Count);

        Assert.IsTrue(sammlung.Add(item).IsSuccessful);
        Assert.AreEqual(1, _sammlungArgs.Count);
        Assert.AreEqual((byte)FragmentTagType.ItemAdd, _sammlungArgs[0].TypeSelector);
        Assert.AreEqual("a", _sammlungArgs[0].SourceKey);

        // Dublette unter gleichem Schlüssel: Ablehnung ohne neues Ereignis
        Assert.IsTrue(sammlung.Add(new TestItem("a")).IsFailed);
        Assert.IsTrue(sammlung.Add(item, ChangeFlags.UserCommand, "wieder aufnehmen").IsFailed);
        Assert.AreEqual(1, sammlung.Count);
        Assert.AreEqual(1, _sammlungArgs.Count);
    }

    /// <summary>
    /// Aufnahme mit ChangeFlags.None (Laden, Zusammenführen, Bulk) bleibt komplett still —
    /// einzeln und per AddRange; ein anschließender Benutzerbefehl feuert normal.
    /// </summary>
    [TestMethod]
    public void Aufnahme_Mit_ChangeFlags_None_Bleibt_Stumm() {
        var sammlung = new GeordneteSammlung();
        sammlung.FragmentChanged += Sammlung_Fragment_Geaendert;

        Assert.IsTrue(sammlung.Add(new TestItem("a"), ChangeFlags.None, "Laden").IsSuccessful);
        Assert.IsTrue(sammlung.Add(new TestItem("b"), ChangeFlags.None, "Laden").IsSuccessful);
        Assert.AreEqual(2, sammlung.Count);
        Assert.AreEqual(0, _sammlungArgs.Count);

        List<TestItem> stapel = [new("c"), new("d")];
        Assert.IsTrue(sammlung.AddRange(stapel, ChangeFlags.None, "Bulk").IsSuccessful);
        Assert.AreEqual(4, sammlung.Count);
        Assert.AreEqual(0, _sammlungArgs.Count);

        Assert.IsTrue(sammlung.Add(new TestItem("e")).IsSuccessful);
        Assert.AreEqual(1, _sammlungArgs.Count);
        Assert.AreEqual((byte)FragmentTagType.ItemAdd, _sammlungArgs[^1].TypeSelector);
        Assert.AreEqual("e", _sammlungArgs[^1].SourceKey);
    }

    /// <summary>
    /// Entfernen fehlender, leerer oder bereits entfernter Schlüssel und das Leeren
    /// eines leeren Bestands lösen kein FragmentChanged aus; nur die echte Entfernung feuert.
    /// </summary>
    [TestMethod]
    public void Entfernen_Fehlschlaege_Und_Leeres_Clear_Bleiben_Stumm() {
        var sammlung = new GeordneteSammlung();
        sammlung.FragmentChanged += Sammlung_Fragment_Geaendert;
        var item = new TestItem("a");
        _ = sammlung.Add(item, ChangeFlags.None, string.Empty);

        Assert.IsTrue(sammlung.Remove("unbekannt").IsFailed);
        Assert.IsTrue(sammlung.Remove((TestItem?)null).IsFailed);
        Assert.IsTrue(sammlung.Remove(string.Empty).IsFailed);
        Assert.AreEqual(0, _sammlungArgs.Count);

        Assert.IsTrue(sammlung.Remove(item).IsSuccessful);
        Assert.AreEqual(1, _sammlungArgs.Count);
        Assert.AreEqual((byte)FragmentTagType.ItemRemove, _sammlungArgs[^1].TypeSelector);

        Assert.IsTrue(sammlung.Remove("a").IsFailed); // Doppel-Entfernung
        Assert.IsTrue(sammlung.Clear("Bestand ist leer").IsSuccessful);
        Assert.AreEqual(0, sammlung.Count);
        Assert.AreEqual(1, _sammlungArgs.Count);
    }

    /// <summary>
    /// Entfernen und Leeren mit ChangeFlags.None (Lade- und Replay-Pfad) bleiben
    /// komplett still — auch über RemoveRange.
    /// </summary>
    [TestMethod]
    public void Entfernen_Mit_ChangeFlags_None_Bleibt_Stumm() {
        var sammlung = new GeordneteSammlung();
        sammlung.FragmentChanged += Sammlung_Fragment_Geaendert;
        sammlung.AddRange(new List<TestItem> { new("a"), new("b"), new("c") }, ChangeFlags.None, string.Empty);
        Assert.AreEqual(3, sammlung.Count);

        Assert.IsTrue(sammlung.Remove("a", ChangeFlags.None, "Laden").IsSuccessful);
        Assert.AreEqual(0, _sammlungArgs.Count);

        Assert.IsTrue(sammlung.RemoveRange(new List<string> { "b", "c" }, ChangeFlags.None, "Laden").IsSuccessful);
        Assert.AreEqual(0, sammlung.Count);
        Assert.AreEqual(0, _sammlungArgs.Count);

        sammlung.AddRange(new List<TestItem> { new("x"), new("y") }, ChangeFlags.None, string.Empty);
        Assert.IsTrue(sammlung.Clear(ChangeFlags.None, "Laden").IsSuccessful);
        Assert.AreEqual(0, sammlung.Count);
        Assert.AreEqual(0, _sammlungArgs.Count);
    }

    /// <summary>
    /// Reihenfolge-Operationen (Move, Swap, InsertAt — echt, als No-Op und mit
    /// ungültigen Indizes) und ChangeKey (echte Umbenennung, case-gleiches Ziel,
    /// fehlender Schlüssel, Kollision) feuern kein FragmentChanged.
    /// </summary>
    [TestMethod]
    public void Reihenfolge_Und_ChangeKey_Feuern_Kein_FragmentChanged() {
        var sammlung = new GeordneteSammlung();
        sammlung.FragmentChanged += Sammlung_Fragment_Geaendert;
        sammlung.AddRange(new List<TestItem> { new("x"), new("y"), new("z") }, ChangeFlags.None, string.Empty);

        sammlung.Move(0, 1); // echte Verschiebung
        sammlung.Move(0, 0); // No-Op
        sammlung.Move(5, 0); // ungültig
        sammlung.Swap(0, 2); // echter Tausch
        sammlung.Swap(1, 1); // No-Op

        if (sammlung.GetByKey("z") is not { } itemZ) { Assert.Fail("Item 'z' fehlt"); return; }

        sammlung.InsertAt(itemZ, 0);         // echte Verschiebung
        sammlung.InsertAt(itemZ, 0);         // bereits an Position: No-Op
        sammlung.InsertAt(new TestItem("fremd"), 0); // nicht abgelegt: No-Op
        sammlung.InsertAt(null, 0);

        Assert.AreEqual(3, sammlung.Count);
        Assert.AreEqual(0, _sammlungArgs.Count);

        Assert.AreEqual(string.Empty, sammlung.ChangeKey("y", "yy")); // echte Umbenennung
        Assert.AreEqual(string.Empty, sammlung.ChangeKey("yy", "YY")); // case-gleich: keine Änderung
        Assert.AreEqual(string.Empty, sammlung.ChangeKey("fehlt", "woanders")); // fehlender Schlüssel
        Assert.IsTrue(sammlung.ChangeKey("yy", "z") is { Length: > 0 }); // Kollision

        Assert.AreEqual(0, _sammlungArgs.Count);
    }

    /// <summary>
    /// Update mit ChangeFlags.None übernimmt Aufnahmen, Wert-Änderungen und Entfernungen
    /// komplett ereignisstumm — auch am Kind, dessen Unterdrückung über die Register-
    /// Verdrahtung kaskadiert. Die Wiederholung bleibt ebenfalls stumm; ein echter
    /// Benutzerbefehl feuert danach Item und Sammlung je genau einmal.
    /// </summary>
    [TestMethod]
    public void Update_Mit_ChangeFlags_None_Uebernimmt_Stumm_Und_Idempotent() {
        var ziel = new GeordneteSammlung();
        ziel.FragmentChanged += Sammlung_Fragment_Geaendert;
        var zielA = new TestItem("a", "alt");
        var zielB = new TestItem("b");
        _ = ziel.Add(zielA, ChangeFlags.None, string.Empty);
        _ = ziel.Add(zielB, ChangeFlags.None, string.Empty);
        zielA.FragmentChanged += Item_Fragment_Geaendert;

        var quelle = new GeordneteSammlung();
        var quelA = new TestItem("a", "neu");
        var quelC = new TestItem("c", "Wert-C");
        _ = quelle.Add(quelA, ChangeFlags.None, string.Empty);
        _ = quelle.Add(quelC, ChangeFlags.None, string.Empty);

        // 'b' fehlt in der Quelle (entfernt), 'a' übernimmt "neu", 'c' kommt neu — alles stumm
        Assert.AreEqual(string.Empty, ziel.Update(quelle.ToList(), ChangeFlags.None, "Laden"));
        Assert.AreEqual(2, ziel.Count);
        Assert.IsTrue(zielB.IsDisposed); // Überbleibsel werden entfernt und verworfen
        Assert.AreEqual(0, _itemArgs.Count);
        Assert.AreEqual(0, _sammlungArgs.Count);

        if (ziel.GetByKey("a") is not { } geholt) { Assert.Fail("Item 'a' fehlt nach dem Update"); return; }

        Assert.AreSame(zielA, geholt); // bestehende Instanz behält ihre Identität
        Assert.AreEqual("neu", geholt.Wert);

        // Idempotente Wiederholung: keine Änderung, keine Ereignisse
        Assert.AreEqual(string.Empty, ziel.Update(quelle.ToList(), ChangeFlags.None, "Laden"));
        Assert.AreEqual(2, ziel.Count);
        Assert.AreEqual(0, _itemArgs.Count);
        Assert.AreEqual(0, _sammlungArgs.Count);

        // Die Pipeline funktioniert danach noch: Benutzerbefehl feuert Kind und Sammlung je einmal
        geholt.SetzeWert("von Hand", "Benutzer");
        Assert.AreEqual(1, _itemArgs.Count);
        Assert.AreEqual(1, _sammlungArgs.Count);
    }

    /// <summary>
    /// Während der Unterdrückung bleibt jede Aufnahme stumm; nach Resume gibt es
    /// keinen Nachtrag und kein Echo. Verschachtelte Unterdrückungen zählen sauber
    /// herunter, und die Pipeline feuert danach wieder normal.
    /// </summary>
    [TestMethod]
    public void Unterdrueckung_Feuert_Nachtraglos_Nach_Resume() {
        var sammlung = new GeordneteSammlung();
        sammlung.FragmentChanged += Sammlung_Fragment_Geaendert;

        sammlung.SuppressEvents();
        sammlung.SuppressEvents(); // verschachtelt
        Assert.IsTrue(sammlung.IsEventsSuppressed());

        sammlung.ResumeEvents();
        Assert.IsTrue(sammlung.IsEventsSuppressed());

        var item = new TestItem("a");
        Assert.IsTrue(sammlung.Add(item).IsSuccessful); // Benutzerbefehl, aber unterdrückt
        Assert.AreEqual(1, sammlung.Count);
        Assert.AreEqual(0, _sammlungArgs.Count);

        sammlung.ResumeEvents();
        Assert.IsFalse(sammlung.IsEventsSuppressed());
        Assert.AreEqual(0, _sammlungArgs.Count); // kein Echo des unterdrückten Befehls

        item.FragmentChanged += Item_Fragment_Geaendert;
        item.SetzeWert("x", "Benutzer");
        Assert.AreEqual(1, _itemArgs.Count);
        Assert.AreEqual(1, _sammlungArgs.Count); // Bubbling nach dem Resume

        Assert.IsTrue(sammlung.Add(new TestItem("b")).IsSuccessful);
        Assert.AreEqual(2, _sammlungArgs.Count);
    }

    /// <summary>
    /// Nach dem Verwerfen der Sammlung bleiben OnFragmentChanged, ChildFragmentChanged
    /// und alle gescheiterten Befehle stumm; ein Mehrfach-Dispose bleibt ebenfalls still,
    /// und die Items sind mit verworfen.
    /// </summary>
    [TestMethod]
    public void Verwerfen_Schaltet_Den_FragmentChanged_Versand_Ab() {
        var sammlung = new GeordneteSammlung();
        sammlung.FragmentChanged += Sammlung_Fragment_Geaendert;
        var item = new TestItem("a");
        var zweites = new TestItem("b");
        _ = sammlung.Add(item, ChangeFlags.None, string.Empty);
        _ = sammlung.Add(zweites, ChangeFlags.None, string.Empty);
        Assert.AreEqual(0, _sammlungArgs.Count);

        sammlung.Dispose();

        Assert.IsTrue(sammlung.IsDisposed);
        Assert.IsTrue(item.IsDisposed);
        Assert.IsTrue(zweites.IsDisposed);

        sammlung.OnFragmentChanged(new FragmentChangedEventArgs(sammlung, FragmentTagType.ItemAdd, "nachlauf", "Test"));
        sammlung.ChildFragmentChanged(item, new FragmentChangedEventArgs(item, FragmentTagType.ItemAdd, "nachlauf", "Test"));
        Assert.IsTrue(sammlung.Add(new TestItem("c")).IsFailed);
        Assert.IsTrue(sammlung.Remove("a").IsFailed);
        Assert.AreEqual(0, sammlung.Count);
        Assert.AreEqual(0, _sammlungArgs.Count);

        sammlung.Dispose(); // Mehrfachaufruf ist wirkungslos
        Assert.AreEqual(0, _sammlungArgs.Count);
    }

    /// <summary>
    /// Das Verwerfen eines abgelegten Items meldet über die Verwerfungs-Verdrahtung
    /// genau einen ItemRemove-Satz; ein doppeltes Dispose bleibt ohne zweites Ereignis.
    /// </summary>
    [TestMethod]
    public void Item_Verwerfung_Feuert_Genau_Einen_ItemRemove_Satz() {
        var sammlung = new GeordneteSammlung();
        sammlung.FragmentChanged += Sammlung_Fragment_Geaendert;
        var item = new TestItem("kontakt");
        var zweites = new TestItem("vertrag");

        Assert.IsTrue(sammlung.Add(item).IsSuccessful);
        Assert.IsTrue(sammlung.Add(zweites).IsSuccessful);
        Assert.AreEqual(2, _sammlungArgs.Count);

        item.Dispose();

        Assert.IsFalse(sammlung.Contains("kontakt"));
        Assert.AreEqual(1, sammlung.Count);
        Assert.AreEqual(3, _sammlungArgs.Count);
        Assert.AreEqual((byte)FragmentTagType.ItemRemove, _sammlungArgs[^1].TypeSelector);

        item.Dispose(); // doppeltes Verwerfen
        Assert.AreEqual(3, _sammlungArgs.Count);
        Assert.AreEqual(1, sammlung.Count);
    }

    /// <summary>
    /// Die Kind-Änderung bubbling genau einmal zur Sammlung — auch nach einer zusätzlichen
    /// Re-Verdrahtung; nach der stummen Entfernung ist die Kette gelöst und das Root bleibt still.
    /// </summary>
    [TestMethod]
    public void Kind_Aenderung_Bubbelt_Genau_Einmal() {
        var sammlung = new GeordneteSammlung();
        sammlung.FragmentChanged += Sammlung_Fragment_Geaendert;
        var item = new TestItem("a");
        _ = sammlung.Add(item, ChangeFlags.None, string.Empty); // Verdrahtung steht auch bei stummer Aufnahme
        item.FragmentChanged += Item_Fragment_Geaendert;

        item.SetzeWert("1", "Benutzer");
        Assert.AreEqual(1, _itemArgs.Count);
        Assert.AreEqual(1, _sammlungArgs.Count);

        sammlung.Reregister(item); // Doppel-Verdrahtung darf keine zweite Meldung erzeugen
        item.SetzeWert("2", "Benutzer");
        Assert.AreEqual(2, _itemArgs.Count);
        Assert.AreEqual(2, _sammlungArgs.Count);

        sammlung.Remove("a", ChangeFlags.None, string.Empty); // stumme Entfernung löst die Kette
        item.SetzeWert("3", "Benutzer");
        Assert.AreEqual(3, _itemArgs.Count);
        Assert.AreEqual(2, _sammlungArgs.Count);
    }

    /// <summary>
    /// Der komplette Deserialize-Neuaufbau (Serialize-Roundtrip in eine frische Sammlung)
    /// bleibt ereignisstumm; der identische Zweit-Lauf in dieselbe Instanz ebenso, und die
    /// Ereignis-Unterdrückung ist danach sauber aufgehoben.
    /// </summary>
    [TestMethod]
    public void Deserialize_Neuaufbau_Bleibt_Komplett_Stumm() {
        var quelle = new GeordneteSammlung();
        var quelA = new TestItem("a", "Wert-A");
        var quelB = new TestItem("b", "Wert-B");
        quelle.AddRange(new List<TestItem> { quelA, quelB }, ChangeFlags.None, string.Empty);

        using var ms = new MemoryStream();
        IFragmentStoreable quellSchnitt = quelle;
        Assert.IsTrue(quellSchnitt.Serialize(ms, 0, quellSchnitt.TypeName, []));

        var ziel = new GeordneteSammlung();
        ziel.FragmentChanged += Sammlung_Fragment_Geaendert;
        IFragmentStoreable zielSchnitt = ziel;

        ms.Position = 0;
        Assert.IsTrue(zielSchnitt.Deserialize(ms, 0));
        Assert.AreEqual(2, ziel.Count);
        Assert.IsFalse(ziel.IsEventsSuppressed());
        Assert.AreEqual(0, _sammlungArgs.Count);

        if (ziel.GetByKey("a") is not { } itemA) { Assert.Fail("Item 'a' wurde nicht geladen"); return; }

        Assert.AreEqual("Wert-A", itemA.Wert);
        Assert.AreNotSame(quelA, itemA); // frische Instanzen

        // Identischer Zweit-Lauf in dieselbe Instanz: ebenfalls stumm
        ms.Position = 0;
        Assert.IsTrue(zielSchnitt.Deserialize(ms, 0));
        Assert.AreEqual(2, ziel.Count);
        Assert.IsFalse(ziel.IsEventsSuppressed());
        Assert.AreEqual(0, _sammlungArgs.Count);

        // Die Ereignis-Pipeline funktioniert danach: Benutzerbefehl feuert Kind und Sammlung
        itemA.FragmentChanged += Item_Fragment_Geaendert;
        itemA.SetzeWert("frisch", "Benutzer");
        Assert.AreEqual(1, _itemArgs.Count);
        Assert.AreEqual(1, _sammlungArgs.Count);
    }

    /// <summary>
    /// PointM feuert nur bei echter Änderung: gleiche Werte, Rundungs-Rauschen unter
    /// DefaultTolerance und eine identische Übernahme per Update bleiben stumm; echte
    /// Änderungen feuern je genau einmal, das Laden über BeginInit/EndInit bleibt
    /// komplett stumm ohne Nachglühen, und nach dem Verwerfen wird nicht mehr versendet.
    /// </summary>
    [TestMethod]
    public void PointM_Setter_Feuern_Nur_Bei_Echter_Aenderung() {
        var punkt = new PointM("p1", 10f, 5f);
        punkt.FragmentChanged += Punkt_Fragment_Geaendert;

        // Gleiche Werte und Rundungs-Rauschen bleiben stumm
        punkt.X = 10f;
        punkt.X = 10f + (DefaultTolerance / 2);
        punkt.Y = 5f;
        punkt.Distance = 0f;
        punkt.Angle = 0f;
        punkt.KeyName = "p1";
        punkt.SetTo(10f + (DefaultTolerance / 2), 5f, false);
        punkt.Move(DefaultTolerance / 4, DefaultTolerance / 4, false);
        Assert.AreEqual(0, _punktArgs.Count);

        // Echte Änderungen feuern je genau ein Ereignis
        punkt.X = 11f;
        Assert.AreEqual(1, _punktArgs.Count);
        Assert.AreEqual("Punkt verschoben", _punktArgs[^1].Comment);

        punkt.Y = 6f;
        Assert.AreEqual(2, _punktArgs.Count);

        punkt.SetTo(12f, 6f, false); // nur X ändert sich
        Assert.AreEqual(3, _punktArgs.Count);

        punkt.KeyName = "p2";
        Assert.AreEqual(4, _punktArgs.Count);
        Assert.AreEqual("Punkt umbenannt", _punktArgs[^1].Comment);

        punkt.Distance = 7f;
        punkt.Angle = 90f;
        Assert.AreEqual(6, _punktArgs.Count);

        // Identische Übernahme per Update bleibt stumm
        var zwilling = new PointM("p2", 12f, 6f) {
            Distance = 7f,
            Angle = 90f
        };

        punkt.Update(zwilling, "Test");
        Assert.AreEqual(6, _punktArgs.Count);

        // Laden: BeginInit/EndInit unterdrückt komplett, ohne Nachglühen nach EndInit
        punkt.BeginInit();
        punkt.X = 100f;
        punkt.Y = 100f;
        punkt.KeyName = "p3";
        punkt.Distance = 50f;
        punkt.Angle = 45f;
        punkt.EndInit();
        Assert.AreEqual(6, _punktArgs.Count);

        // Danach feuert wieder normal; Rundungs-Rauschen weiter stumm
        punkt.SetTo(100f + (DefaultTolerance / 2), 100f, false);
        Assert.AreEqual(6, _punktArgs.Count);

        punkt.X = 101f;
        Assert.AreEqual(7, _punktArgs.Count);

        // Nach dem Verwerfen bleibt alles stumm
        punkt.Dispose();
        punkt.X = 200f;
        punkt.KeyName = "p4";
        punkt.Distance = 10f;
        Assert.AreEqual(7, _punktArgs.Count);
    }

    #endregion

    #region Helpers

    /// <summary>
    /// Nimmt die FragmentChanged-Meldungen der Sammlung auf.
    /// </summary>
    private void Sammlung_Fragment_Geaendert(object? sender, FragmentChangedEventArgs e) {
        _ = sender;
        _sammlungArgs.Add(e);
    }

    /// <summary>
    /// Nimmt die FragmentChanged-Meldungen der Items auf.
    /// </summary>
    private void Item_Fragment_Geaendert(object? sender, FragmentChangedEventArgs e) {
        _ = sender;
        _itemArgs.Add(e);
    }

    /// <summary>
    /// Nimmt die FragmentChanged-Meldungen des Punktes auf.
    /// </summary>
    private void Punkt_Fragment_Geaendert(object? sender, FragmentChangedEventArgs e) {
        _ = sender;
        _punktArgs.Add(e);
    }

    /// <summary>
    /// Test-Item für die Sammlung: benannter Eintrag mit Beispiel-Wert; der Wert wird
    /// nur bei echter Änderung gemeldet, Unterdrückung und Verwerfen schalten den Versand ab.
    /// </summary>
    private sealed class TestItem(string keyName) : IHasKeyName, IFragmentStoreable, IDisposableExtended {

        /// <summary>
        /// Empfänger-Zahlraum des Fixture: Wert 1 = der Beispiel-Wert.
        /// </summary>
        private enum BlattTyp : byte {
            Wert = 1
        }

        #region Constructors

        /// <summary>
        /// Erstellt den Eintrag mit Beispiel-Wert; für Quell-Items des Abgleichs.
        /// </summary>
        public TestItem(string keyName, string wert) : this(keyName) { Wert = wert; }

        #endregion

        #region Properties

        /// <summary>
        /// Schlüssel des Eintrags.
        /// </summary>
        public string KeyName { get; } = keyName;

        /// <summary>
        /// Beispiel-Wert, dessen Änderung gemeldet wird.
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
        /// Verwirft den Eintrag; das Disposed-Event feuert einmalig, der Fragment-Versand endet.
        /// </summary>
        public void Dispose() {
            if (IsDisposed) { return; }

            IsDisposed = true;
            Disposed?.Invoke(this, System.EventArgs.Empty);
            Disposed = null;
            FragmentChanged = null;
        }

        /// <summary>
        /// Löst das FragmentChanged-Event aus; nach dem Verwerfen oder während einer Unterdrückung still.
        /// </summary>
        public void OnFragmentChanged(FragmentChangedEventArgs e) {
            if (IsDisposed || EventSuppressor.IsSuppressed) { return; }

            FragmentChanged?.Invoke(this, e);
        }

        /// <summary>
        /// Übernimmt den Beispiel-Wert der Quelle und meldet ihn wie einen Benutzerbefehl;
        /// gleiche Werte bleiben stumm. Fremde Quell-Typen liefern einen Fehlergrund.
        /// </summary>
        public string Update(IFragmentStoreable source, string comment) {
            if (source is not TestItem other) { return "Quelltyp ungültig"; }

            SetzeWert(other.Wert, comment);
            return string.Empty;
        }

        /// <summary>
        /// Übernimmt den Wert und meldet nur echte Änderungen als FragmentChanged.
        /// </summary>
        public void SetzeWert(string neuerWert, string kommentar) {
            if (Wert == neuerWert) { return; }

            Wert = neuerWert;
            OnFragmentChanged(new FragmentChangedEventArgs(this, BlattTyp.Wert, Wert, kommentar));
        }

        /// <summary>
        /// Schreibt den Beispiel-Wert als Blatt-Satz.
        /// </summary>
        public bool SerializeCore(Stream stream, int depth) => FragmentRecord.Append(stream, depth, BlattTyp.Wert, Wert);

        /// <summary>
        /// Liest den Beispiel-Wert ereignisstumm aus dem Blatt-Satz.
        /// </summary>
        public bool DeserializeThis(Stream stream, FragmentRecord record) {
            if (record.LeafType == (byte)BlattTyp.Wert && record.DataType == FragmentDataType.String) {
                Wert = record.StringContent;
                return true;
            }

            return false;
        }

        #endregion
    }

    /// <summary>
    /// Sammlung mit eigener Reihenfolge: neue Items hängen hinten an, entfernte fallen
    /// aus der Reihenfolge; Indexer, Move, Swap und InsertAt arbeiten darauf. Die
    /// Reihenfolge-Pflege selbst feuert keine Fragment-Änderungen.
    /// </summary>
    private sealed class GeordneteSammlung : KeyedItemCollection<TestItem> {

        #region Fields

        /// <summary>
        /// Eigene Reihenfolge der Aufnahme.
        /// </summary>
        private readonly List<TestItem> _reihenfolge = [];

        #endregion

        #region Methods

        /// <summary>
        /// Erzeugt den Eintrag zum bekannten Typ; fremde Typen werden abgelehnt.
        /// </summary>
        protected override TestItem? Create(string keyName, string typeName) {
            if (typeName != nameof(TestItem)) { return null; }

            return new TestItem(keyName);
        }

        /// <summary>
        /// Liefert die eigene Reihenfolge; das Schreiben übernimmt sie.
        /// </summary>
        public override IReadOnlyList<TestItem>? Order {
            get => _reihenfolge;
            set {
                if (value is not List<TestItem> neu) { return; }

                _reihenfolge.Clear();
                _reihenfolge.AddRange(neu);
            }
        }

        /// <summary>
        /// Hängt neue Items an die Reihenfolge an.
        /// </summary>
        protected override void OnItemAdded(TestItem item, ChangeFlags reason, string comment) {
            base.OnItemAdded(item, reason, comment);

            if (!_reihenfolge.Contains(item)) { _reihenfolge.Add(item); }
        }

        /// <summary>
        /// Nimmt entfernte Items aus der Reihenfolge.
        /// </summary>
        protected override void OnItemRemoved(TestItem item, ChangeFlags reason, string comment) {
            base.OnItemRemoved(item, reason, comment);

            _ = _reihenfolge.Remove(item);
        }

        #endregion
    }

    #endregion
}
