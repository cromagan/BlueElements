// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.Drawing;
using System.Globalization;
using System.IO;
using System.Threading;

namespace TableStress;

/// <summary>
/// Führt den Formular-Stresstest aus: alle 2 Sekunden eine Zufalls-Aktion auf einer
/// .cfo/.bcr-Datei, 10 Minuten lang. Änderungen betreffen nur eigene STRESS_-Artefakte;
/// der echte Formularinhalt wird nur lesend geprüft.
/// </summary>
public sealed class FormulaStressRunner(ConnectedFormula formula, StressProtocol prot, string user) {

    #region Fields

    private readonly Random random = new();

    private readonly TimeSpan runTime = TimeSpan.FromMinutes(10);

    /// <summary>
    /// Werte mit kritischen Zeichen (Umbruch, Pipe, Anführungszeichen, Unicode, Tabs,
    /// Leerzeichen, Länge): üben die Serialisierung von Standardwerten.
    /// </summary>
    private static readonly string[] SonderWerte = [
        string.Empty,
        "a\r\nb",
        "x\ny",
        "a|b|c",
        "Er sagte \"Hallo\"",
        "a;b,c",
        "a\tb",
        "  gepolstert  ",
        "Wert ✓ #12 🚀 äöüß",
        new string('L', 5000),
    ];

    private static readonly float[] RasterWeiten = [2f, 2.5f, 5f, 10f];

    /// <summary>
    /// Obergrenze für eigene Textfelder; wird überschritten, wandert das älteste in die Löschung.
    /// </summary>
    private const int MaxItems = 60;

    /// <summary>
    /// Obergrenze für Stress-Seiten über alle Benutzer; weitere Anläufe laufen als Meldung.
    /// </summary>
    private const int MaxStressSeiten = 8;

    private readonly AutoResetEvent tickSignal = new(false);

    private DateTime startUtc;

    private bool freezeReported;

    /// <summary>
    /// True, sobald ein NEU-LADEN das Formular nicht wiederherstellen konnte;
    /// der Restlauf läuft dann ohne Aktionen weiter, um keine Flut zu erzeugen.
    /// </summary>
    private bool formularVerlust;

    private System.Threading.Timer? timer;

    private int tickCount;

    private int tickHeartbeat;

    /// <summary>
    /// Eigener Zähler für Stress-Seiten und Feldnamen; wächst über Neuladen hinweg.
    /// </summary>
    private int nummer;

    #endregion

    #region Methods

    /// <summary>
    /// Legt ein eigenes Textfeld auf einer Zufallsseite an; Position und Inhalt tragen den Benutzer-Stempel.
    /// </summary>
    private void ActionItemAnlegen() {
        WartenAufSpeichern();

        var eigene = EigeneItems();

        if (eigene.Count >= MaxItems) { ItemWeg(eigene[0], "Item-Begrenzung"); }

        var page = ZufallsNormaleSeite();

        if (page is null) { prot.Write("ITEM-NEU", "Keine nutzbare Seite vorhanden"); return; }

        nummer++;
        var key = StressName() + "_" + tickCount.ToString10();
        var item = new EasyTextPadItem(key, formula) {
            Feldname = StressFeldname(),
            DefaultValue = RandomValue()
        };
        item.InitialPosition(random.Next(10, 400), random.Next(10, 300), random.Next(60, 200), random.Next(20, 80));

        try {
            page.Add(item);
            prot.Write("ITEM-NEU", $"Name={key} Seite={Logtext(page.Caption)} ok");
        } catch (Exception ex) {
            prot.Write("FEHLER", $"ITEM-NEU Name={key} Typ={ex.GetType().Name} Meldung={ex.Message} Aufrufstack={Develop.DiagStack()}");
        }
    }

    /// <summary>
    /// Ändert Eigenschaften eines eigenen Textfelds (Standardwert, Feldname, QuickInfo, NurLesen, AutoNext).
    /// </summary>
    private void ActionItemAendern() {
        WartenAufSpeichern();
        var item = ZufallsEigenesItem();

        if (item is null) { prot.Write("ITEM-META", "Kein eigenes Item vorhanden"); return; }

        switch (random.Next(0, 5)) {
            case 0: {
                var alt = item.DefaultValue;
                item.DefaultValue = RandomValue();
                prot.Write("ITEM-META", $"Name={item.KeyName} DefaultValue='{Logtext(alt)}'→'{Logtext(item.DefaultValue)}'");
                break;
            }

            case 1:
                item.QuickInfo = RandomValue();
                prot.Write("ITEM-META", $"Name={item.KeyName} QuickInfo geändert");
                break;

            case 2:
                item.NurLesen = !item.NurLesen;
                prot.Write("ITEM-META", $"Name={item.KeyName} NurLesen={item.NurLesen}");
                break;

            case 3:
                item.AutoNext = !item.AutoNext;
                prot.Write("ITEM-META", $"Name={item.KeyName} AutoNext={item.AutoNext}");
                break;

            default: {
                nummer++;
                item.Feldname = StressFeldname();
                prot.Write("ITEM-META", $"Name={item.KeyName} Feldname neu='{item.Feldname}'");
                break;
            }
        }
    }

    /// <summary>
    /// Ändert die Z-Order eines eigenen Textfelds.
    /// </summary>
    private void ActionEbeneAendern() {
        WartenAufSpeichern();
        var item = ZufallsEigenesItem();

        if (item is null) { prot.Write("EBENE", "Kein eigenes Item vorhanden"); return; }

        var page = SeiteVonItem(item);

        if (page is null) { prot.Write("EBENE", $"Name={item.KeyName} Seite nicht auffindbar"); return; }

        switch (random.Next(0, 4)) {
            case 0:
                page.BringToFront(item);
                prot.Write("EBENE", $"Name={item.KeyName} BringToFront");
                break;

            case 1:
                page.SendToBack(item);
                prot.Write("EBENE", $"Name={item.KeyName} SendToBack");
                break;

            case 2:
                page.EineEbeneNachVorne(item);
                prot.Write("EBENE", $"Name={item.KeyName} EineEbeneNachVorne");
                break;

            default:
                page.EineEbeneNachHinten(item);
                prot.Write("EBENE", $"Name={item.KeyName} EineEbeneNachHinten");
                break;
        }
    }

    /// <summary>
    /// Leichte In-Memory-Konsistenzprüfung: Seiten zählbar, keine doppelten Item-Keys
    /// je Seite, Stress-Seiten mit Caption, eigener Bestand gezählt.
    /// </summary>
    private void ActionKonsistenzPruefen() {
        List<string> probleme = [];
        var pages = formula.Pages;
        var eigene = 0;

        foreach (var page in pages) {
            if (page is not CollectionPadItem { IsDisposed: false } cpage) { continue; }

            var items = cpage.ToList();
            var doppelte = items.GroupBy(i => i.KeyName, StringComparer.OrdinalIgnoreCase).Count(g => g.Count() > 1);
            if (doppelte > 0) { probleme.Add($"DoppelteItemKeys={doppelte} Seite={Logtext(cpage.Caption)}"); }

            if (IstStressSeite(cpage) && cpage.Caption.Length == 0) { probleme.Add("Stress-Seite ohne Caption"); }

            foreach (var item in items) {
                if (item is { IsDisposed: false } && IstEigenesItem(item)) { eigene++; }
            }
        }

        if (probleme.Count > 0) { prot.Write("FEHLER", $"PRÜFUNG {string.Join("; ", probleme)}"); }

        prot.Write("PRÜFUNG", $"Seiten={pages.Count} EigeneItems={eigene} Ticks={tickCount}");
    }

    /// <summary>
    /// Schwergewichtiger Rundtrip: speichern, Formular freigeben, neu laden — der Reload
    /// läuft mitten im Lauf, während andere Benutzer weiterschreiben. Die eigene Anzahl
    /// Textfelder und die Seitenzahl müssen den Stand vor dem Neuladen bestätigen.
    /// </summary>
    private void ActionFormularNeuLaden() {
        var datei = formula.Filename;

        if (datei is not { Length: > 0 }) { prot.Write("NEU-LADEN", "Kein Dateiname — übersprungen"); return; }

        var speichern = Speichern();

        if (speichern.IsFailed) { prot.Write("FEHLER", $"NEU-LADEN Speichern fehlgeschlagen: {speichern.FailedReason}"); }

        var seitenVorher = formula.Pages.Count;
        var eigeneVorher = EigeneItems().Count;

        formula.Dispose();
        Thread.Sleep(1500);

        var neu = ConnectedFormula.Get(datei);

        if (neu is not { IsDisposed: false }) {
            Thread.Sleep(3000);
            neu = ConnectedFormula.Get(datei);
        }

        if (neu is not { IsDisposed: false }) {
            formularVerlust = true;
            prot.Write("FEHLER", $"NEU-LADEN Formular nach dem Freigeben nicht ladbar: {datei} — Aktionen ausgesetzt");
            return;
        }

        formula = neu;
        freezeReported = false;

        var seitenNachher = formula.Pages.Count;
        var eigeneNachher = EigeneItems().Count;
        var ok = seitenNachher >= seitenVorher && eigeneNachher == eigeneVorher;

        if (!ok) {
            prot.Write("FEHLER", $"NEU-LADEN Bestand abweichend: Seiten {seitenVorher}→{seitenNachher} EigeneItems {eigeneVorher}→{eigeneNachher}");
        }

        prot.Write("NEU-LADEN", $"Seiten {seitenVorher}→{seitenNachher} EigeneItems {eigeneVorher}→{eigeneNachher}{(ok ? " ok" : " FEHLER")}");
    }

    /// <summary>
    /// Legt eine eigene Stress-Seite an; ab der globalen Obergrenze läuft der Tick als Meldung.
    /// </summary>
    private void ActionSeiteAnlegen() {
        WartenAufSpeichern();

        var stressSeiten = formula.Pages.Count(p => p is CollectionPadItem { IsDisposed: false } c && IstStressSeite(c));

        if (stressSeiten >= MaxStressSeiten) {
            prot.Write("SEITE-NEU", $"Idle — Stress-Seiten-Begrenzung erreicht ({stressSeiten})");
            return;
        }

        nummer++;
        var p = formula.AddPage("SEITE" + nummer.ToString("00", CultureInfo.InvariantCulture) + "_" + DateTime.Now.ToString("HHmmss", CultureInfo.InvariantCulture));
        prot.Write("SEITE-NEU", $"Name={p.Caption} ok");
    }

    /// <summary>
    /// Ändert Caption, Raster oder Größe einer eigenen Stress-Seite.
    /// </summary>
    private void ActionSeiteMetadaten() {
        WartenAufSpeichern();

        var stressSeiten = formula.Pages.OfType<CollectionPadItem>().Where(p => p is { IsDisposed: false } && IstStressSeite(p)).ToList();

        if (stressSeiten.Count == 0) { prot.Write("SEITE-META", "Keine eigene Stress-Seite vorhanden"); return; }

        var page = stressSeiten[random.Next(stressSeiten.Count)];

        switch (random.Next(0, 3)) {
            case 0: {
                var alt = page.Caption;
                page.Caption = StressName();
                prot.Write("SEITE-META", $"Seite='{Logtext(alt)}'→'{Logtext(page.Caption)}'");
                break;
            }

            case 1:
                page.GridShow = RasterWeiten[random.Next(RasterWeiten.Length)];
                page.GridSnap = page.GridShow;
                prot.Write("SEITE-META", $"Seite='{Logtext(page.Caption)}' Raster={page.GridShow}");
                break;

            default: {
                page.Breite += random.Next(-50, 50);
                page.Höhe += random.Next(-50, 50);
                prot.Write("SEITE-META", $"Seite='{Logtext(page.Caption)}' Größe={page.Breite}x{page.Höhe}");
                break;
            }
        }
    }

    /// <summary>
    /// Speicher-Telemetrie: Managed Memory (mit erzwungener Sammlung) und Working
    /// Set je Seiten-/Item-Zahl — macht wachsende Lecks über mehrere Läufe sichtbar.
    /// </summary>
    private void ActionSpeicherStand() {
        var managed = GC.GetTotalMemory(true);
        var workingSet = Environment.WorkingSet;

        prot.Write("SPEICHERSTAND", $"Managed={managed} WorkingSet={workingSet} Seiten={formula.Pages.Count} Items={AlleItems()} Ticks={tickCount}");
    }

    /// <summary>
    /// Füllt Standardwert oder QuickInfo eines eigenen Textfelds mit kritischen Sonderzeichen.
    /// </summary>
    private void ActionSonderwerte() {
        WartenAufSpeichern();
        var item = ZufallsEigenesItem();

        if (item is null) { prot.Write("ZELLE-SPEZIAL", "Kein eigenes Item vorhanden"); return; }

        var wert = SonderWerte[random.Next(SonderWerte.Length)];

        if (random.Next(0, 2) == 0) {
            item.DefaultValue = wert;
            prot.Write("ZELLE-SPEZIAL", $"Name={item.KeyName} DefaultValue='{Logtext(wert)}' Länge={wert.Length}");
        } else {
            item.QuickInfo = wert;
            prot.Write("ZELLE-SPEZIAL", $"Name={item.KeyName} QuickInfo='{Logtext(wert)}' Länge={wert.Length}");
        }
    }

    /// <summary>
    /// Skaliert ein eigenes Textfeld.
    /// </summary>
    private void ActionItemSkalieren() {
        WartenAufSpeichern();
        var item = ZufallsEigenesItem();

        if (item is null) { prot.Write("ITEM-META", "Kein eigenes Item vorhanden"); return; }

        item.Breite = Math.Max(20, item.Breite + random.Next(-60, 60));
        item.Höhe = Math.Max(10, item.Höhe + random.Next(-30, 30));
        prot.Write("ITEM-META", $"Name={item.KeyName} Größe={item.Breite}x{item.Höhe}");
    }

    /// <summary>
    /// Ändert den Drehwinkel eines eigenen Textfelds.
    /// </summary>
    private void ActionItemDrehen() {
        WartenAufSpeichern();
        var item = ZufallsEigenesItem();

        if (item is null) { prot.Write("ITEM-META", "Kein eigenes Item vorhanden"); return; }

        item.Drehwinkel = random.Next(0, 360);
        prot.Write("ITEM-META", $"Name={item.KeyName} Drehwinkel={item.Drehwinkel}");
    }

    /// <summary>
    /// Verschiebt ein eigenes Textfeld.
    /// </summary>
    private void ActionItemVerschieben() {
        WartenAufSpeichern();
        var item = ZufallsEigenesItem();

        if (item is null) { prot.Write("ITEM-META", "Kein eigenes Item vorhanden"); return; }

        var a = item.CanvasUsedArea;
        item.SetCoordinates(new RectangleF(a.X + random.Next(-80, 80), a.Y + random.Next(-60, 60), a.Width, a.Height));
        prot.Write("ITEM-META", $"Name={item.KeyName} Position=({a.X:0};{a.Y:0})");
    }

    /// <summary>
    /// Löscht ein eigenes Textfeld.
    /// </summary>
    private void ActionItemLoeschen() {
        WartenAufSpeichern();
        var item = ZufallsEigenesItem();

        if (item is null) { prot.Write("ITEM-WEG", "Kein eigenes Item vorhanden"); return; }

        ItemWeg(item, "Zufall");
    }

    /// <summary>
    /// Lädt Änderungen anderer Benutzer nach.
    /// </summary>
    private void ActionNachladen() {
        var ok = formula.Refresh();
        prot.Write("NACHLADEN", $"{(ok ? "ok" : "FEHLER: Nachladen fehlgeschlagen")} Seiten={formula.Pages.Count} Items={AlleItems()}");
    }

    private void DoRandomAction() {
        if (formularVerlust) {
            tickCount++;

            // Herzschlag ohne Aktionen: Der Lauf bleibt beobachtbar, ohne das verlorene Formular zu berühren.
            if (tickCount % 15 == 0) { prot.Write("MELDUNG", "Formular nach NEU-LADEN verloren — Restlauf ohne Aktionen"); }
            return;
        }

        if (!freezeReported && formula.ReadOnly) {
            freezeReported = true;
            prot.Write("FEHLER", "Formular schreibgeschützt");
        }

        tickCount++;
        var value = random.Next(0, 30);
        var action = ActionOf(value);

        try {
            switch (action) {
                case FormulaAction.TextfeldAnlegen: ActionItemAnlegen(); break;
                case FormulaAction.SeiteAnlegen: ActionSeiteAnlegen(); break;
                case FormulaAction.SeiteMetadaten: ActionSeiteMetadaten(); break;
                case FormulaAction.TextfeldAendern: ActionItemAendern(); break;
                case FormulaAction.Sonderwerte: ActionSonderwerte(); break;
                case FormulaAction.ItemVerschieben: ActionItemVerschieben(); break;
                case FormulaAction.ItemSkalieren: ActionItemSkalieren(); break;
                case FormulaAction.ItemDrehen: ActionItemDrehen(); break;
                case FormulaAction.EbeneAendern: ActionEbeneAendern(); break;
                case FormulaAction.ItemLoeschen: ActionItemLoeschen(); break;
                case FormulaAction.KonsistenzPruefen: ActionKonsistenzPruefen(); break;
                case FormulaAction.FormularNeuLaden: ActionFormularNeuLaden(); break;
                case FormulaAction.SpeicherStand: ActionSpeicherStand(); break;
                case FormulaAction.Nachladen: ActionNachladen(); break;
                default:
                    tickHeartbeat++;
                    if (tickHeartbeat % 20 == 0) { prot.Write("IDLE", "Herzschlag ohne Aktion"); }
                    break;
            }
        } catch (Exception ex) {
            prot.Write("FEHLER", $"Aktion={action} Zufallswert={value} Typ={ex.GetType().Name} Meldung={ex.Message} Aufrufstack={Develop.DiagStack()}");
        }

        // Alle 15 Ticks die Änderungen bündeln und schreiben — so übersteht auch ein Watchdog-Kill.
        if (tickCount % 15 == 0) { FlushChanges("periodisch"); }
    }

    private int Finish() {
        if (formularVerlust) {
            prot.Write("ENDE", $"Formular verloren (NEU-LADEN) — Ticks={tickCount} Ende nach {runTime.TotalMinutes:0} Minuten");
            return 1;
        }

        _ = Speichern();
        WriteFragmentStatistik();
        prot.Write("ENDE", $"Seiten={formula.Pages.Count} Items={AlleItems()} Ticks={tickCount} reguläres Ende nach {runTime.TotalMinutes:0} Minuten");
        formula.Dispose();
        return 0;
    }

    private void FlushChanges(string reason) {
        try {
            var opr = Speichern();

            // Ein verwerfener Versuch wird einmal nachgezogen, bevor der Zustand bewertet wird.
            if (formula.SaveRequired) {
                Thread.Sleep(3000);
                opr = Speichern();
            }

            var ausständig = formula.SaveRequired;
            var hinweis = ausständig ? " — FEHLER: SaveRequired bleibt aktiv" : string.Empty;

            prot.Write("SPEICHERN", $"{reason}: {(opr.IsFailed ? "FEHLER: " + opr.FailedReason : "ok")}{hinweis}");

            if (ausständig) { prot.Write("FEHLER", $"SPEICHERN SaveRequired bleibt aktiv ({reason})"); }
        } catch (Exception ex) {
            prot.Write("FEHLER", $"SPEICHERN Typ={ex.GetType().Name} Meldung={ex.Message}");
        }
    }

    #endregion

    #region Helpers

    /// <summary>
    /// Zählt alle nicht verworfenen Items über alle Seiten.
    /// </summary>
    private int AlleItems() {
        var n = 0;

        foreach (var page in formula.Pages) {
            if (page is not CollectionPadItem { IsDisposed: false } cpage) { continue; }

            foreach (var item in cpage.ToList()) {
                if (item is { IsDisposed: false }) { n++; }
            }
        }

        return n;
    }

    /// <summary>
    /// Eigene Stress-Textfelder über alle Seiten, in Anlage-Reihenfolge.
    /// </summary>
    private List<EasyTextPadItem> EigeneItems() {
        List<EasyTextPadItem> liste = [];

        foreach (var page in formula.Pages) {
            if (page is not CollectionPadItem { IsDisposed: false } cpage) { continue; }

            foreach (var item in cpage.ToList()) {
                if (item is EasyTextPadItem { IsDisposed: false } eti && IstEigenesItem(eti)) { liste.Add(eti); }
            }
        }

        return liste;
    }

    /// <summary>
    /// Ein zufälliges eigenes Stress-Textfeld oder null.
    /// </summary>
    private EasyTextPadItem? ZufallsEigenesItem() {
        var eigene = EigeneItems();
        return eigene.Count == 0 ? null : eigene[random.Next(eigene.Count)];
    }

    /// <summary>
    /// Die Seite, die das angegebene Item enthält, oder null.
    /// </summary>
    private CollectionPadItem? SeiteVonItem(PadItem item) {
        foreach (var page in formula.Pages) {
            if (page is not CollectionPadItem { IsDisposed: false } cpage) { continue; }

            foreach (var i in cpage.ToList()) {
                if (ReferenceEquals(i, item)) { return cpage; }
            }
        }

        return null;
    }

    /// <summary>
    /// True, wenn der Item-Key dem eigenen Stress-Präfix entspricht.
    /// </summary>
    private bool IstEigenesItem(PadItem item) => item.KeyName.StartsWith(EigenesPräfix(), StringComparison.Ordinal);

    /// <summary>
    /// True, wenn die Caption dem Stress-Seiten-Präfix irgendeines Benutzers entspricht.
    /// </summary>
    private static bool IstStressSeite(CollectionPadItem page) => page.Caption.StartsWith("STRESS_", StringComparison.Ordinal);

    /// <summary>
    /// Eigenes Stress-Präfix: STRESS_B<n>_.
    /// </summary>
    private string EigenesPräfix() => "STRESS_" + user + "_";

    /// <summary>
    /// Eindeutiger Feldname für ein eigenes Textfeld (variablen-tauglich, ohne Sonderzeichen).
    /// </summary>
    private string StressFeldname() => EigenesPräfix() + "F" + nummer.ToString("000", CultureInfo.InvariantCulture);

    /// <summary>
    /// Benutzer- und Zeit-gestempelter Stress-Name.
    /// </summary>
    private string StressName() => EigenesPräfix() + DateTime.Now.ToString("HHmmss", CultureInfo.InvariantCulture) + "-" + random.Next(1000, 9999);

    /// <summary>
    /// Entfernt und verwirft ein eigenes Item; der Grund wird protokolliert.
    /// </summary>
    private void ItemWeg(EasyTextPadItem item, string grund) {
        var page = SeiteVonItem(item);

        if (page is null) {
            prot.Write("ITEM-WEG", $"Name={item.KeyName} Seite nicht auffindbar ({grund})");
            return;
        }

        page.Remove(item);

        if (item is { IsDisposed: false }) { item.Dispose(); }

        prot.Write("ITEM-WEG", $"Name={item.KeyName} ({grund}) ok");
    }

    /// <summary>
    /// Kürzt einen Wert fürs Protokoll und ersetzt das Trennzeichen der Protokollzeile.
    /// </summary>
    private static string Logtext(string text) => (text.Length > 80 ? text[..60] + "..." : text).Replace('|', '/');

    /// <summary>
    /// Zufällige Seite, keine Head-Seite und nicht verworfen. Die Head-Seite trägt
    /// den RowEntry-Empfänger und wird von den Reparaturen gepflegt — sie bleibt außen vor.
    /// </summary>
    private CollectionPadItem? ZufallsNormaleSeite() {
        var seiten = formula.Pages.OfType<CollectionPadItem>().Where(p => p is { IsDisposed: false } && !IstHeadSeite(p)).ToList();
        return seiten.Count == 0 ? null : seiten[random.Next(seiten.Count)];
    }

    /// <summary>
    /// True, wenn die Seite die Head-Seite ist (Caption "Head", Groß/Klein ignoriert).
    /// </summary>
    private static bool IstHeadSeite(CollectionPadItem page) => string.Equals(page.Caption, "Head", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Zufälliger Wert mit Benutzer-Stempel.
    /// </summary>
    private string RandomValue() => $"{user}-{DateTime.Now:HHmmss.fff}-{random.Next(1000, 9999)}";

    /// <summary>
    /// Startet den 2-Sekunden-Timer und läuft 10 Minuten; Rückgabe ist der Exit-Code.
    /// </summary>
    public int Run() {
        startUtc = DateTime.UtcNow;
        prot.Write("START", $"Laufzeit={runTime.TotalMinutes:0}min Datei={formula.Filename} Seiten={formula.Pages.Count} Items={AlleItems()}");

        timer = new System.Threading.Timer(TimerTick, null, 2000, 2000);

        while (DateTime.UtcNow.Subtract(startUtc) < runTime) {
            if (!tickSignal.WaitOne(1000)) { continue; }
            DoRandomAction();
        }

        StopTimer();
        return Finish();
    }

    /// <summary>
    /// Wartet, bis kein eigener Speicher-Task läuft: unmittelbar vor Schreibaktionen
    /// aufgerufen, überbrückt es auch das bedarfsgesteuerte Speichern — sonst erzeugt
    /// der Schreibzugriff nur ein Rollback mit Warnung.
    /// </summary>
    private void WartenAufSpeichern() => formula.WaitDiskOperationFinished();

    /// <summary>
    /// Speichert das Formular und wartet auf den Hintergrund-Speicher-Task.
    /// </summary>
    private OperationResult Speichern() {
        var r = formula.Save();
        formula.WaitDiskOperationFinished();
        return r;
    }

    private void StopTimer() {
        if (timer is not { } t) { return; }
        _ = t.Change(Timeout.Infinite, Timeout.Infinite);
        t.Dispose();
        timer = null;
    }

    /// <summary>
    /// Protokolliert die Datei-Zahlen im Arbeitsverzeichnis des Formulars.
    /// </summary>
    private void WriteFragmentStatistik() {
        var dateiName = formula.Filename;

        if (dateiName is not { Length: > 0 }) { return; }

        var basis = dateiName.FilePath() + dateiName.FileNameWithoutSuffix() + "\\";
        if (!Directory.Exists(basis)) { return; }

        var snaps = 0;
        var journale = 0;

        foreach (var f in Directory.GetFiles(basis, "*", SearchOption.TopDirectoryOnly)) {
            switch (f.FileSuffix().ToLowerInvariant()) {
                case "snp": snaps++; break;
                case "frg": journale++; break;
            }
        }

        prot.Write("FRAGMENTE", $"Snapshots={snaps} Journale={journale} Ordner={Path.GetFileName(basis.TrimEnd('\\'))}");
    }

    private void TimerTick(object? state) {
        _ = state;
        tickSignal.Set();
    }

    /// <summary>
    /// Liefert die Aktion zum Zufallswert; die Bereiche stehen bei FormulaAction.
    /// </summary>
    private static FormulaAction ActionOf(int value) {
        switch (value) {
            case < 3: return FormulaAction.TextfeldAnlegen;
            case 3: return FormulaAction.SeiteAnlegen;
            case 4: return FormulaAction.SeiteMetadaten;
            case < 8: return FormulaAction.TextfeldAendern;
            case 8: return FormulaAction.Sonderwerte;
            case 9: return FormulaAction.ItemVerschieben;
            case 10: return FormulaAction.ItemSkalieren;
            case 11: return FormulaAction.ItemDrehen;
            case 12: return FormulaAction.EbeneAendern;
            case 13: return FormulaAction.ItemLoeschen;
            case 14: return FormulaAction.KonsistenzPruefen;
            case 15: return FormulaAction.FormularNeuLaden;
            case 16: return FormulaAction.SpeicherStand;
            case 17: return FormulaAction.Nachladen;
            default: return FormulaAction.Idle;
        }
    }

    #endregion
}
