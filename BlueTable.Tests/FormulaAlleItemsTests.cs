// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.Classes;
using BlueControls.Enums;
using BlueControls.PadItems.FunktionsItems_Formular.Abstract;
using System.Drawing;
using System.IO;

namespace BlueTable.Tests;

/// <summary>
/// Rundtrip-Test mit je einem Element jeder Art in zwei getrennten Dateien: Die Formular-Datei (.cfo)
/// enthält alle Formular-Elemente (FI-*), die Layout-Datei (.bcr) alle Layout-Elemente (Text, Linie,
/// Symbol, Bild, Maßlinie, Unterstufe). Je Datei: anlegen und befüllen, Stand merken, speichern,
/// verwerfen, neu laden und vergleichen; dann alle Elemente ändern (Punkte verschieben, Hauptmerkmale),
/// erneut speichern, verwerfen, neu laden und vergleichen.
/// </summary>
[TestClass]
public class FormulaAlleItemsTests {

    #region Properties

    /// <summary>
    /// Erwartete Elementzahl der Formular-Datei: 14 Formular-Arten plus das Seiten-Eingangselement jeder der beiden Seiten.
    /// </summary>
    private const int CfoErwarteteItems = 16;

    /// <summary>
    /// Erwartete Elementzahl der Layout-Datei: 5 Layout-Arten, ein inneres Textfeld der Unterstufe plus das Seiten-Eingangselement.
    /// </summary>
    private const int BcrErwarteteItems = 8;

    #endregion

    #region Methods

    /// <summary>
    /// Formular-Datei (.cfo): alle Formular-Elemente je einmal, zwei Rundtrips mit Änderungsphase dazwischen.
    /// </summary>
    [TestMethod]
    public void Rundtrip_Cfo_MitAllenFormularItems() {
        var dir = TestDirs.NewLayoutFolder("Formula_Cfo_AlleItems");
        var mainFile = Path.Combine(dir, "fia" + TestSetup.RunId + ".cfo");

        var error = AnlegenPhase(mainFile, BefuelleCfo, out var anfang, out var items);

        if (error is { Length: > 0 }) { Assert.Fail("Cfo / Anlegen+Befüllen: " + error + "\r\nOrdner behalten: " + dir); }

        if (items != CfoErwarteteItems) { Assert.Fail("Cfo / Elementzahl nach dem Anlegen: " + items + ", erwartet: " + CfoErwarteteItems + "\r\nOrdner behalten: " + dir); }

        PruefPhase(mainFile, anfang, "Erster Rundtrip (.cfo)", CfoErwarteteItems, dir);

        error = AenderungsPhase(mainFile, out var geaendert);

        if (error is { Length: > 0 }) { Assert.Fail("Cfo / Änderungen: " + error + "\r\nOrdner behalten: " + dir); }

        PruefPhase(mainFile, geaendert, "Änderungs-Rundtrip (.cfo)", CfoErwarteteItems, dir);

        if (!TestDirs.KeepRequested()) { TestDirs.TryDeleteFolder(dir); }
    }

    /// <summary>
    /// Layout-Datei (.bcr): alle Layout-Elemente je einmal, zwei Rundtrips mit Änderungsphase dazwischen.
    /// </summary>
    [TestMethod]
    public void Rundtrip_Bcr_MitAllenLayoutItems() {
        var dir = TestDirs.NewLayoutFolder("Formula_Bcr_AlleItems");
        var mainFile = Path.Combine(dir, "lil" + TestSetup.RunId + ".bcr");

        var error = AnlegenPhase(mainFile, BefuelleBcr, out var anfang, out var items);

        if (error is { Length: > 0 }) { Assert.Fail("Bcr / Anlegen+Befüllen: " + error + "\r\nOrdner behalten: " + dir); }

        if (items != BcrErwarteteItems) { Assert.Fail("Bcr / Elementzahl nach dem Anlegen: " + items + ", erwartet: " + BcrErwarteteItems + "\r\nOrdner behalten: " + dir); }

        PruefPhase(mainFile, anfang, "Erster Rundtrip (.bcr)", BcrErwarteteItems, dir);

        error = AenderungsPhase(mainFile, out var geaendert);

        if (error is { Length: > 0 }) { Assert.Fail("Bcr / Änderungen: " + error + "\r\nOrdner behalten: " + dir); }

        PruefPhase(mainFile, geaendert, "Änderungs-Rundtrip (.bcr)", BcrErwarteteItems, dir);

        if (!TestDirs.KeepRequested()) { TestDirs.TryDeleteFolder(dir); }
    }

    #endregion

    #region Helpers

    /// <summary>
    /// Legt die Datei an, befüllt sie, merkt den Inhalt und speichert; liefert leer bei Erfolg, sonst den Fehlertext.
    /// </summary>
    private static string AnlegenPhase(string mainFile, Action<ConnectedFormula> befueller, out string gemerkt, out int items) {
        gemerkt = string.Empty;
        items = 0;

        List<string> problems = [];
        var cf = FormulaAccess.LoadExisting(mainFile, problems);

        if (cf is null) { return JoinProblems(problems, "Neue Datei nicht benutzbar"); }

        string error;

        try {
            befueller(cf);
            gemerkt = InhaltsFingerabdruck(cf);
            items = ZaehleAlleItems(cf);
            error = string.Empty;
        } catch (Exception ex) {
            error = "Befüllen: " + ex.GetType().Name + " " + ex.Message;
        }

        if (error is { Length: > 0 }) {
            cf.Dispose();
            return error;
        }

        error = FormulaAccess.SaveAndWait(cf);
        cf.Dispose();

        return error;
    }

    /// <summary>
    /// Lädt erneut, gleicht Inhalt und Elementzahl mit dem gemerkten Stand und schlägt bei Abweichung fehl.
    /// </summary>
    private static void PruefPhase(string mainFile, string erwartet, string phase, int erwarteteItems, string dir) {
        List<string> problems = [];
        var cf = FormulaAccess.LoadExisting(mainFile, problems);

        if (cf is null) {
            problems.Add(JoinProblems(problems, "Datei nicht ladbar"));
            FailPhase(dir, phase, problems);
            return;
        }

        var geladen = InhaltsFingerabdruck(cf);
        var items = ZaehleAlleItems(cf);
        cf.Dispose();

        if (!string.Equals(erwartet, geladen, StringComparison.Ordinal)) {
            problems.Add("Inhalt nach dem Neuladen abweichend:\r\n  erwartet: " + erwartet + "\r\n  geladen: " + geladen);
        }

        if (items != erwarteteItems) {
            problems.Add("Elementzahl nach dem Neuladen: " + items + ", erwartet: " + erwarteteItems);
        }

        FailPhase(dir, phase, problems);
    }

    /// <summary>
    /// Lädt die Datei, ändert jede Seite und jedes Element (Punkte verschieben, Hauptmerkmale),
    /// merkt den neuen Stand und speichert; liefert leer bei Erfolg, sonst den Fehlertext.
    /// </summary>
    private static string AenderungsPhase(string mainFile, out string gemerkt) {
        gemerkt = string.Empty;

        List<string> problems = [];
        var cf = FormulaAccess.LoadExisting(mainFile, problems);

        if (cf is null) { return JoinProblems(problems, "Datei für Änderungen nicht ladbar"); }

        string error;

        try {
            foreach (var page in cf.Pages) {
                if (page is CollectionPadItem { IsDisposed: false } p) { SeiteAendern(p); }
            }

            gemerkt = InhaltsFingerabdruck(cf);
            error = string.Empty;
        } catch (Exception ex) {
            error = "Ändern: " + ex.GetType().Name + " " + ex.Message;
        }

        if (error is { Length: > 0 }) {
            cf.Dispose();
            return error;
        }

        error = FormulaAccess.SaveAndWait(cf);
        cf.Dispose();

        return error;
    }

    /// <summary>
    /// Setzt Raster und Größe einer Seite auf die Ausgangswerte der Anlege-Phase.
    /// </summary>
    private static void SeiteEinstellen(CollectionPadItem page) {
        page.GridShow = 10f;
        page.GridSnap = 10f;
        page.Breite = 280f;
        page.Höhe = 240f;
    }

    /// <summary>
    /// Füllt die Formular-Datei: zwei Seiten, auf denen je ein Element jeder Formular-Art liegt.
    /// </summary>
    private static void BefuelleCfo(ConnectedFormula cf) {
        var head = cf.Pages.GetByCaption("Head");

        if (head is not { IsDisposed: false }) { throw new InvalidOperationException("Head-Seite fehlt."); }

        SeiteEinstellen(head);

        var seiteZwei = cf.AddPage("Seite_Zwei");
        SeiteEinstellen(seiteZwei);

        var et = new EasyTextPadItem("FI_EasyText", null) {
            Feldname = "Feld_A",
            DefaultValue = "Anfang ÄÖÜ ✓",
            QuickInfo = "QI EasyText",
            AutoNext = true,
            NurLesen = false,
            Buttonleiste = true,
            Drehwinkel = 15
        };
        et.InitialPosition(30, 40, 150, 30);
        head.Add(et);

        var ef = new EditFieldPadItem("FI_EditField", null) {
            ColumnKey = "SPALTE_A",
            CaptionPosition = CaptionPosition.Links_neben_dem_Feld,
            AutoNext = true,
            AutoX = true,
            QuickInfo = "QI EditField"
        };
        ef.InitialPosition(30, 110, 150, 30);
        head.Add(ef);

        var dsr = new DropDownSelectRowPadItem("FI_SelectRow", null) {
            Caption = "Auswahl_A",
            Anzeige = "~Name~",
            CaptionPosition = CaptionPosition.Über_dem_Feld,
            QuickInfo = "QI SelectRow"
        };
        dsr.InitialPosition(30, 180, 150, 30);
        head.Add(dsr);

        var mo = new MonitorPadItem("FI_Monitor", null) {
            Enabled = false,
            QuickInfo = "QI Monitor"
        };
        mo.InitialPosition(30, 250, 150, 30);
        head.Add(mo);

        var ti = new TimerPadItem("FI_Timer") {
            Sekunden = 5,
            MindestInaktivitaet = 0,
            Script = "Timer_Skript_A",
            Text = "Timer_A",
            Deaktivierbar = true,
            StandardAktiviert = true,
            QuickInfo = "QI Timer"
        };
        ti.InitialPosition(30, 320, 150, 30);
        head.Add(ti);

        var ep = new EasyPicPadItem("FI_EasyPic", null) {
            Bild_Dateiname = "bild_a.png",
            Bearbeitbar = true,
            QuickInfo = "QI EasyPic"
        };
        ep.InitialPosition(40, 40, 150, 30);
        seiteZwei.Add(ep);

        var ofi = new OutputFilterPadItem("FI_OutputFilter", null) {
            ColumnKey = "SPALTE_B",
            Einschnappen = SnapFilterMode.Wenn_Vorhanden,
            Filterart_bei_Texteingabe = FlexiFilterDefaultFilter.Textteil,
            Standard_bei_keiner_Eingabe = FlexiFilterDefaultOutput.Alles_Anzeigen,
            AutoNext = true,
            CaptionPosition = CaptionPosition.Über_dem_Feld,
            QuickInfo = "QI OutputFilter"
        };
        ofi.InitialPosition(40, 110, 150, 30);
        seiteZwei.Add(ofi);

        var ra = new RowAdderPadItem("FI_RowAdder", null) {
            EntityID = "Entity_A",
            Script = "Zeile_Skript_A",
            AdditionalInfoColumnKey = "INFO_A",
            OriginIDColumnKey = "ORIGIN_A",
            QuickInfo = "QI RowAdder"
        };
        ra.InitialPosition(40, 180, 150, 30);
        seiteZwei.Add(ra);

        var fc = new FilterConverterPadItem("FI_FilterConverter", null) {
            Filter_Spalte = "SPALTE_C",
            Filter_Wert = "Wert_C",
            Fehler_Text = "Fehler_C",
            Doppelte_Reparieren = true,
            QuickInfo = "QI FilterConverter"
        };
        fc.InitialPosition(240, 40, 150, 30);
        seiteZwei.Add(fc);

        var sb = new ScriptButtonPadItem("FI_ScriptButton", null) {
            Beschriftung = "Knopf_A",
            Bild = "Plus|16",
            ButtonQuickInfo = "Knopf-Info_A",
            Script = "Knopf_Skript_A",
            QuickInfo = "QI ScriptButton"
        };
        sb.InitialPosition(240, 110, 150, 30);
        seiteZwei.Add(sb);

        var tf = new TabFormulaPadItem("FI_TabFormula", null) {
            QuickInfo = "QI TabFormula"
        };
        tf.InitialPosition(240, 180, 150, 30);
        seiteZwei.Add(tf);

        var tv = new TableViewPadItem("FI_TableView", null) {
            Doppelklick_Skript = "Doppel_Skript_A",
            RahmenStil = GroupBoxStyle.Normal,
            Standard_Ansicht = "Ansicht_A",
            QuickInfo = "QI TableView"
        };
        tv.InitialPosition(240, 250, 150, 30);
        seiteZwei.Add(tv);

        var rf = new RegionFormulaPadItem("FI_RegionFormula", null) {
            Child = "Kind_A",
            RahmenStil = GroupBoxStyle.Normal,
            Ausklappbar = true,
            QuickInfo = "QI RegionFormula"
        };
        rf.InitialPosition(40, 320, 150, 30);
        seiteZwei.Add(rf);

        var fe = new FileExplorerPadItem("FI_FileExplorer", null) {
            Pfad = "C:\\Pfad_A",
            Mindest_Pfad = "C:\\Min_A",
            Filter = "*.cfo",
            Bei_Bedarf_erzeugen = true,
            Leere_Ordner_löschen = false,
            QuickInfo = "QI FileExplorer"
        };
        fe.InitialPosition(240, 320, 150, 30);
        seiteZwei.Add(fe);
    }

    /// <summary>
    /// Füllt die Layout-Datei: eine Kopf-Seite mit je einem Element jeder Layout-Art.
    /// </summary>
    private static void BefuelleBcr(ConnectedFormula cf) {
        var head = cf.Pages.GetByCaption("Head");

        if (head is not { IsDisposed: false }) { throw new InvalidOperationException("Head-Seite fehlt."); }

        SeiteEinstellen(head);

        var txt = new TextPadItem("LAY_Text", "Layouttext ÄÖÜ ✓") {
            Ausrichtung = Alignment.Top_Left,
            Style = PadStyles.Standard,
            TextScale = 1.5f,
            Drehwinkel = 10,
            QuickInfo = "QI LayoutText"
        };
        txt.InitialPosition(40, 40, 120, 40);
        head.Add(txt);

        var lin = new LinePadItem("LAY_Linie", PadStyles.Standard, new PointF(40, 140), new PointF(300, 180)) {
            Linien_Verhalten = ConnectorStyle.Direct,
            QuickInfo = "QI LayoutLinie"
        };
        head.Add(lin);

        var sym = new SymbolPadItem {
            KeyName = "LAY_Symbol",
            Symbol = Contour.Rectangle,
            Hintergrundfarbe = Color.Yellow,
            Randfarbe = Color.Black,
            Randdicke = 1.5f,
            Style = PadStyles.Standard,
            Enabled = false,
            QuickInfo = "QI LayoutSymbol"
        };
        sym.InitialPosition(360, 40, 40, 40);
        head.Add(sym);

        var bild = new BitmapPadItem("LAY_Bild", TestBitmap(40, 24, Color.FromArgb(180, 40, 60)), new Size(40, 24)) {
            Bild_Modus = SizeModes.BildAbschneiden,
            PixelGenau = true,
            Hintergrund_Weiß_Füllen = false,
            Style = PadStyles.Standard,
            QuickInfo = "QI LayoutBild"
        };
        bild.InitialPosition(360, 140, 80, 50);
        head.Add(bild);

        var mass = new DimensionPadItem("LAY_Maß", new PointM(40, 300), new PointM(300, 300), 12f) {
            Text_Oben = "Oben_A",
            Text_Unten = "Unten_A",
            Nachkommastellen = 2,
            Suffix = " mm",
            TextScale = 1.2f,
            Style = PadStyles.Alternative,
            QuickInfo = "QI LayoutMaß"
        };
        head.Add(mass);

        var stufe = new CollectionPadItem {
            Caption = "UnterStufe_A",
            QuickInfo = "QI UnterStufe"
        };
        stufe.SetCoordinates(new RectangleF(40, 360, 200, 100));
        stufe.GridShow = 5f;
        stufe.GridSnap = 5f;

        var innen = new TextPadItem("LAY_InnenText", "Innen ÄÖÜ") {
            QuickInfo = "QI InnenText"
        };
        innen.InitialPosition(15, 15, 80, 20);
        stufe.Add(innen);

        head.Add(stufe);
    }

    /// <summary>
    /// Ändert die Seite (Name außer Head, Raster, Größe) und danach alle ihre Elemente.
    /// </summary>
    private static void SeiteAendern(CollectionPadItem page) {
        if (!string.Equals(page.Caption, "Head", StringComparison.OrdinalIgnoreCase)) {
            page.Caption = "Seite_Neu";
        }

        page.GridShow = 15f;
        page.GridSnap = 15f;
        page.Breite = 330f;
        page.Höhe = 290f;

        foreach (var item in page.ToList()) {
            ItemAendern(item);
        }
    }

    /// <summary>
    /// Ändert ein Element: Grundmerkmale, Punkte verschieben (ganzes Element plus Eckpunkt)
    /// und die typ-eigenen Hauptmerkmale; Unterstufen werden rekursiv mit geändert.
    /// </summary>
    private static void ItemAendern(PadItem item) {
        if (item is not { IsDisposed: false }) { return; }

        item.QuickInfo = "QI_Neu ÄÖÜ ✓";
        item.Enabled = !item.Enabled;
        item.Bei_Export_sichtbar = !item.Bei_Export_sichtbar;

        // Punkte verschieben: das ganze Element und danach ein Eckpunkt (Größe ändern).
        item.Move(21, -17, false);

        if (item is SizeableRectanglePadItem sizeable) {
            sizeable.Drehwinkel += 20;
            VerschiebePunkt(sizeable, "RU", 30, 25);
        }

        switch (item) {
            case EasyTextPadItem v:
                v.Feldname = "Feld_Neu";
                v.DefaultValue = "Neu ÄÖÜ ✓ \"Zitat\"";
                v.AutoNext = false;
                v.NurLesen = true;
                v.Buttonleiste = false;
                v.X_Position = XPosition.Linke_Hälfte;
                break;

            case EditFieldPadItem v:
                v.ColumnKey = "SPALTE_N";
                v.CaptionPosition = CaptionPosition.Über_dem_Feld;
                v.AutoNext = false;
                v.AutoX = false;
                break;

            case DropDownSelectRowPadItem v:
                v.Caption = "Auswahl_Neu";
                v.Anzeige = "~Kurz~";
                v.CaptionPosition = CaptionPosition.ohne;
                break;

            case EasyPicPadItem v:
                v.Bild_Dateiname = "bild_n.png";
                v.Bearbeitbar = false;
                break;

            case OutputFilterPadItem v:
                v.ColumnKey = "SPALTE_N";
                v.Einschnappen = SnapFilterMode.Maximallänge_erreicht;
                v.Filterart_bei_Texteingabe = FlexiFilterDefaultFilter.Istgleich;
                v.Standard_bei_keiner_Eingabe = FlexiFilterDefaultOutput.Nichts_Anzeigen;
                v.AutoNext = false;
                v.CaptionPosition = CaptionPosition.Links_neben_dem_Feld;
                break;

            case RowAdderPadItem v:
                v.EntityID = "Entity_N";
                v.Script = "Zeile_Skript_N";
                v.AdditionalInfoColumnKey = "INFO_N";
                v.OriginIDColumnKey = "ORIGIN_N";
                break;

            case FilterConverterPadItem v:
                v.Filter_Spalte = "SPALTE_N";
                v.Filter_Wert = "Wert_N";
                v.Fehler_Text = "Fehler_N";
                v.Doppelte_Reparieren = false;
                break;

            case ScriptButtonPadItem v:
                v.Beschriftung = "Knopf_Neu";
                v.Bild = "Minus|16";
                v.ButtonQuickInfo = "Knopf-Info_Neu";
                v.Script = "Knopf_Skript_N";
                break;

            case TableViewPadItem v:
                v.Doppelklick_Skript = "Doppel_Skript_N";
                v.RahmenStil = GroupBoxStyle.RibbonBar;
                v.Standard_Ansicht = "Ansicht_Neu";
                break;

            case TimerPadItem v:
                v.Sekunden = 42;
                v.MindestInaktivitaet = 7;
                v.Script = "Timer_Skript_N";
                v.Text = "Timer_Neu";
                v.Deaktivierbar = false;
                v.StandardAktiviert = false;
                break;

            case RegionFormulaPadItem v:
                v.Child = "Kind_Neu";
                v.RahmenStil = GroupBoxStyle.RoundRect;
                v.Ausklappbar = false;
                break;

            case FileExplorerPadItem v:
                v.Pfad = "C:\\Pfad_N";
                v.Mindest_Pfad = "C:\\Min_N";
                v.Filter = "*.bcr";
                v.Bei_Bedarf_erzeugen = false;
                v.Leere_Ordner_löschen = true;
                break;

            case TextPadItem v:
                v.TextValue = "Layouttext_Neu ÄÖÜ ✓";
                v.Ausrichtung = Alignment.Top_HorizontalCenter;
                v.Style = PadStyles.Title;
                v.TextScale = 2.5f;
                break;

            case LinePadItem v:
                v.Style = PadStyles.Alternative;
                v.Linien_Verhalten = ConnectorStyle.AusweichenUndGerade;
                VerschiebePunkt(v, "Punkt 2", 40, 35);
                break;

            case SymbolPadItem v:
                v.Symbol = Contour.Arrow;
                v.Hintergrundfarbe = Color.FromArgb(10, 200, 30);
                v.Randfarbe = Color.FromArgb(200, 10, 30);
                v.Randdicke = 3.5f;
                v.Style = PadStyles.Emphasized;
                break;

            case BitmapPadItem v:
                v.BitmapValue = TestBitmap(64, 36, Color.FromArgb(30, 10, 200));
                v.Bild_Modus = SizeModes.Verzerren;
                v.PixelGenau = false;
                v.Hintergrund_Weiß_Füllen = true;
                v.Style = PadStyles.Subtitle;
                break;

            case DimensionPadItem v:
                v.Text_Oben = "Oben_Neu";
                v.Text_Unten = "Unten_Neu";
                v.Nachkommastellen = 3;
                v.Suffix = " cm";
                v.TextScale = 1.8f;
                VerschiebePunkt(v, "Mitte Text", 0, -12);
                break;

            case CollectionPadItem v:
                v.Caption = "UnterStufe_Neu";
                v.GridShow = 12f;
                v.GridSnap = 12f;
                break;
        }

        if (item is CollectionPadItem { IsDisposed: false } unterstufe) {
            foreach (var inner in unterstufe.ToList()) {
                ItemAendern(inner);
            }
        }
    }

    /// <summary>
    /// Baut einen deterministischen Fingerabdruck des Inhalts: je Seite Name, Raster, Größe und Punkte,
    /// je Element Grundmerkmale, alle Punkte und die typ-eigenen Hauptmerkmale; Unterstufen rekursiv.
    /// Dient dem Vergleich des gemerkten Standes mit dem Stand nach dem Neuladen.
    /// </summary>
    private static string InhaltsFingerabdruck(ConnectedFormula cf) {
        var sb = new StringBuilder();

        foreach (var page in cf.Pages) {
            if (page is not CollectionPadItem { IsDisposed: false } p) { _ = sb.Append("Seite=verworfen#"); continue; }

            _ = sb.Append("Seite=").Append(p.Caption)
                  .Append("|Grid=").Append(p.GridShow.ToString1_5()).Append('/').Append(p.GridSnap.ToString1_5())
                  .Append("|Größe=").Append(p.Breite.ToString1_5()).Append('x').Append(p.Höhe.ToString1_5())
                  .Append('|').Append(PunkteText(p))
                  .Append('#');

            foreach (var item in p.ToList()) {
                ItemFingerabdruck(sb, item);
            }
        }

        return sb.ToString();
    }

    /// <summary>
    /// Hängt die Zeile eines Elements an den Fingerabdruck an; Unterstufen hängen ihre Kinder als eigene Zeilen an.
    /// </summary>
    private static void ItemFingerabdruck(StringBuilder sb, PadItem it) {
        if (it is not { IsDisposed: false }) { _ = sb.Append("Item=verworfen#"); return; }

        _ = sb.Append("Item=").Append(it.KeyName)
              .Append('|').Append(it.GetType().Name)
              .Append("|En=").Append(it.Enabled)
              .Append("|Pr=").Append(it.Bei_Export_sichtbar)
              .Append("|QI=").Append(it.QuickInfo)
              .Append("|Z=").Append(it.ZOrder);

        if (it is SizeableRectanglePadItem srp) { _ = sb.Append("|Rot=").Append(srp.Drehwinkel); }

        if (it is ReciverPadItem rpi) { _ = sb.Append("|XLock=").Append((int)rpi.X_Position).Append("|Vis=").Append(rpi.VisibleFor.Count); }

        _ = sb.Append('|').Append(PunkteText(it));

        switch (it) {
            case EasyTextPadItem v:
                _ = sb.Append("|Feld=").Append(v.Feldname)
                      .Append("|Wert=").Append(v.DefaultValue)
                      .Append("|Next=").Append(v.AutoNext)
                      .Append("|Ro=").Append(v.NurLesen)
                      .Append("|Bar=").Append(v.Buttonleiste);
                break;

            case EditFieldPadItem v:
                _ = sb.Append("|Spalte=").Append(v.ColumnKey)
                      .Append("|Cap=").Append((int)v.CaptionPosition)
                      .Append("|Next=").Append(v.AutoNext)
                      .Append("|AutoX=").Append(v.AutoX);
                break;

            case DropDownSelectRowPadItem v:
                _ = sb.Append("|CapTxt=").Append(v.Caption)
                      .Append("|Anzeige=").Append(v.Anzeige)
                      .Append("|Cap=").Append((int)v.CaptionPosition);
                break;

            case EasyPicPadItem v:
                _ = sb.Append("|Pic=").Append(v.Bild_Dateiname)
                      .Append("|Bearb=").Append(v.Bearbeitbar);
                break;

            case OutputFilterPadItem v:
                _ = sb.Append("|Spalte=").Append(v.ColumnKey)
                      .Append("|Snap=").Append((int)v.Einschnappen)
                      .Append("|Fart=").Append((int)v.Filterart_bei_Texteingabe)
                      .Append("|Std=").Append((int)v.Standard_bei_keiner_Eingabe)
                      .Append("|Next=").Append(v.AutoNext);
                break;

            case RowAdderPadItem v:
                _ = sb.Append("|Entity=").Append(v.EntityID)
                      .Append("|Script=").Append(v.Script)
                      .Append("|Info=").Append(v.AdditionalInfoColumnKey)
                      .Append("|Origin=").Append(v.OriginIDColumnKey);
                break;

            case FilterConverterPadItem v:
                _ = sb.Append("|FSpalte=").Append(v.Filter_Spalte)
                      .Append("|FWert=").Append(v.Filter_Wert)
                      .Append("|FFehler=").Append(v.Fehler_Text)
                      .Append("|FRep=").Append(v.Doppelte_Reparieren);
                break;

            case ScriptButtonPadItem v:
                _ = sb.Append("|Txt=").Append(v.Beschriftung)
                      .Append("|Bild=").Append(v.Bild)
                      .Append("|Script=").Append(v.Script)
                      .Append("|BtnQI=").Append(v.ButtonQuickInfo);
                break;

            case TableViewPadItem v:
                _ = sb.Append("|Dbl=").Append(v.Doppelklick_Skript)
                      .Append("|Rahmen=").Append((int)v.RahmenStil)
                      .Append("|Ansicht=").Append(v.Standard_Ansicht);
                break;

            case TimerPadItem v:
                _ = sb.Append("|Sek=").Append(v.Sekunden)
                      .Append("|Idle=").Append(v.MindestInaktivitaet)
                      .Append("|Script=").Append(v.Script)
                      .Append("|Txt=").Append(v.Text)
                      .Append("|Dis=").Append(v.Deaktivierbar)
                      .Append("|Akt=").Append(v.StandardAktiviert);
                break;

            case RegionFormulaPadItem v:
                _ = sb.Append("|Kind=").Append(v.Child)
                      .Append("|Rahmen=").Append((int)v.RahmenStil)
                      .Append("|Ausklapp=").Append(v.Ausklappbar);
                break;

            case FileExplorerPadItem v:
                _ = sb.Append("|Pfad=").Append(v.Pfad)
                      .Append("|Min=").Append(v.Mindest_Pfad)
                      .Append("|Filter=").Append(v.Filter)
                      .Append("|Dir=").Append(v.Bei_Bedarf_erzeugen)
                      .Append("|Del=").Append(v.Leere_Ordner_löschen);
                break;

            case TextPadItem v:
                _ = sb.Append("|Txt=").Append(v.TextValue)
                      .Append("|Aus=").Append((int)v.Ausrichtung)
                      .Append("|Stil=").Append((int)v.Style)
                      .Append("|Skala=").Append(v.TextScale.ToString1_5());
                break;

            case LinePadItem v:
                _ = sb.Append("|Stil=").Append((int)v.Style)
                      .Append("|Verh=").Append((int)v.Linien_Verhalten);
                break;

            case SymbolPadItem v:
                _ = sb.Append("|Symbol=").Append((int)v.Symbol)
                      .Append("|Hint=").Append(v.Hintergrundfarbe.ToArgb())
                      .Append("|Rand=").Append(v.Randfarbe.ToArgb())
                      .Append("|Dicke=").Append(v.Randdicke.ToString1_5())
                      .Append("|Stil=").Append((int)v.Style);
                break;

            case BitmapPadItem v:
                _ = sb.Append("|Modus=").Append((int)v.Bild_Modus)
                      .Append("|Pix=").Append(v.PixelGenau)
                      .Append("|Weiß=").Append(v.Hintergrund_Weiß_Füllen)
                      .Append("|Stil=").Append((int)v.Style)
                      .Append("|Bild=").Append(v.BitmapValue is { } bmp ? bmp.Width + "x" + bmp.Height : "leer");
                break;

            case DimensionPadItem v:
                _ = sb.Append("|Oben=").Append(v.Text_Oben)
                      .Append("|Unten=").Append(v.Text_Unten)
                      .Append("|Dez=").Append(v.Nachkommastellen)
                      .Append("|Prä=").Append(v.Präfix)
                      .Append("|Suf=").Append(v.Suffix)
                      .Append("|Skala=").Append(v.TextScale.ToString1_5())
                      .Append("|Stil=").Append((int)v.Style);
                break;

            case CollectionPadItem v:
                _ = sb.Append("|Cap=").Append(v.Caption)
                      .Append("|Grid=").Append(v.GridShow.ToString1_5()).Append('/').Append(v.GridSnap.ToString1_5());

                foreach (var inner in v.ToList()) {
                    ItemFingerabdruck(sb, inner);
                }
                break;
        }

        _ = sb.Append('#');
    }

    /// <summary>
    /// Liefert alle beweglichen Punkte eines Elements als Text „Name=X,Y;…“.
    /// </summary>
    private static string PunkteText(PadItem it) {
        var sb = new StringBuilder();

        foreach (var p in it.MovablePoint) {
            _ = sb.Append(p.KeyName).Append('=').Append(p.X.ToString1_5()).Append(',').Append(p.Y.ToString1_5()).Append(';');
        }

        return sb.ToString();
    }

    /// <summary>
    /// Verschiebt einen einzelnen beweglichen Punkt um die angegebene Strecke; unbekannte Namen bleiben unbehandelt.
    /// </summary>
    private static void VerschiebePunkt(PadItem item, string punktName, float dx, float dy) {
        if (item.MovablePoint.GetByKey(punktName) is not { } punkt) { return; }

        punkt.Move(dx, dy, false);
    }

    /// <summary>
    /// Erzeugt ein Bild fester Größe in einheitlicher Farbe für die Bild-Elemente.
    /// </summary>
    private static Bitmap TestBitmap(int breite, int höhe, Color farbe) {
        var bmp = new Bitmap(breite, höhe);

        using var gr = Graphics.FromImage(bmp);
        gr.Clear(farbe);

        return bmp;
    }

    /// <summary>
    /// Zählt alle Elemente aller Seiten einer Formular-Datei, Unterstufen eingeschlossen.
    /// </summary>
    private static int ZaehleAlleItems(ConnectedFormula cf) {
        var count = 0;

        foreach (var page in cf.Pages) {
            if (page is CollectionPadItem { IsDisposed: false } p) { count += ZaehleItems(p); }
        }

        return count;
    }

    /// <summary>
    /// Zählt die Elemente einer Seite, Unterstufen rekursiv eingeschlossen.
    /// </summary>
    private static int ZaehleItems(CollectionPadItem page) {
        var count = 0;

        foreach (var item in page.ToList()) {
            if (item is not { IsDisposed: false }) { continue; }

            count++;

            if (item is CollectionPadItem { IsDisposed: false } sub) { count += ZaehleItems(sub); }
        }

        return count;
    }

    /// <summary>
    /// Schlägt mit allen gesammelten Problemen fehl; der Ordner bleibt zur Analyse bestehen.
    /// </summary>
    private static void FailPhase(string dir, string phase, List<string> problems) {
        if (problems.Count == 0) { return; }

        Assert.Fail(phase + ":\r\n  - " + string.Join("\r\n  - ", problems) + "\r\nOrdner behalten: " + dir);
    }

    private static string JoinProblems(List<string> problems, string fallback) => problems is { Count: > 0 } ? string.Join("; ", problems) : fallback;

    #endregion
}
