// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.Editoren;
using BlueControls.Renderer;
using BlueTable.ColumnFormats;
using BlueTable.EventArgs;
using System.IO;
using System.Windows.Forms;

namespace BlueControls.BlueTableDialogs;

/// <summary>
/// Editor zur Anzeige von Fragment-Sätzen als Tabelle: Ein Satz je Zeile.
/// Als Quelle dienen ein Stream, ein Dateiname, ein IFragmentStoreable-Objekt
/// oder eine Liste von Fragment-Sätzen.
/// Der Editor ist rein lesend; ein Zurückschreiben ist nicht vorgesehen.
/// </summary>
public sealed partial class FragmentEditor : UserControl, IIsEditor {

    #region Fields

    /// <summary>
    /// Arbeitskopie der Sätze in Datei-Reihenfolge; die Spalte "Quelle" jeder Zeile
    /// hält den Index in diese Liste.
    /// </summary>
    private List<FragmentRecord> _records = [];

    #endregion

    #region Constructors

    public FragmentEditor() {
        // Dieser Aufruf ist für den Designer erforderlich.
        InitializeComponent();
        tblFragments.VisibleRowsChanged += TblFragments_VisibleRowsChanged;
    }

    #endregion

    #region Events

    /// <summary>
    /// Durchgereichtes Ereignis der eingebetteten Tabelle, z. B. für Statuszeilen der Hosts.
    /// </summary>
    public event EventHandler<TableEventArgs>? VisibleRowsChanged;

    #endregion

    #region Properties

    public Type? EditorFor => null;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public object? InputItem {
        get => _records;
        set {
            switch (value) {
                case null:
                    LoadFragments([]);
                    break;

                case string filename:
                    LoadFragments(filename);
                    break;

                case Stream stream:
                    LoadFragments(stream);
                    break;

                case IEnumerable<FragmentRecord> fragments:
                    LoadFragments(fragments.ToList());
                    break;

                case IFragmentStoreable storeable:
                    LoadFragments(storeable);
                    break;
            }
        }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public EditorMode Mode { get; set; } = EditorMode.OnlyShow;

    public EditorMode SupportedModes => EditorMode.OnlyShow;

    #endregion

    #region Methods

    /// <summary>
    /// Der Editor ist rein lesend; es wird kein verändertes Objekt erzeugt.
    /// </summary>
    public object? CreateNewItem() => null;

    /// <summary>
    /// Löst das VisibleRowsChanged-Ereignis aus (inkl. Disposed-Prüfung).
    /// </summary>
    private void OnVisibleRowsChanged(TableEventArgs e) {
        if (IsDisposed) { return; }
        VisibleRowsChanged?.Invoke(this, e);
    }

    private static string SymbolFor(FragmentRecord record) {
        if (record.IsTag) { return ImageCode.Information + "|24"; }
        if (record.HasMeta) { return ImageCode.Stift + "|24"; }
        return ImageCode.Puzzle + "|24";
    }

    /// <summary>
    /// Typ-Bezeichner des Kopf-Satzes „Typ“ der Datei; leer bei Journal-Listen.
    /// </summary>
    private static string LayoutTypeName(List<FragmentRecord> records) {
        foreach (var record in records) {
            if (record.TagType == FragmentTagType.Type) { return record.StringContent; }
        }

        return string.Empty;
    }

    private void EnsureTable() {
        if (tblFragments.Table is { IsDisposed: false }) { return; }

        var tb = Table.Get();

        var cNr = tb.Column.Add("Nr", "Nr.", LongOnlyPositiveColumnFormat.Instance);
        if (cNr is { IsDisposed: false }) { cNr.IsFirst = true; }

        _ = tb.Column.Add("Tiefe", "Tiefe", LongOnlyPositiveColumnFormat.Instance);
        var cTyp = tb.Column.Add("Typ", "Typ", TextOneLineColumnFormat.Instance);
        var cDatentyp = tb.Column.Add("Datentyp", "Datentyp", TextOneLineColumnFormat.Instance);
        var cWert = tb.Column.Add("Wert", "Wert", TextMultilineColumnFormat.Instance);
        var cBenutzer = tb.Column.Add("Benutzer", "Benutzer", TextOneLineColumnFormat.Instance);
        var cZeit = tb.Column.Add("Zeit", "Zeit (UTC)", DateTimeColumnFormat.Instance);
        var cKommentar = tb.Column.Add("Kommentar", "Kommentar", TextOneLineColumnFormat.Instance);
        var cSymbol = tb.Column.Add("Symbol", "Symbol", ImageAndTextColumnFormat.Instance);

        // "Quelle" bleibt unsichtbar und verknüpft die Zeile mit dem Arbeitssatz.
        _ = tb.Column.Add("Quelle", "Quelle", LongOnlyPositiveColumnFormat.Instance);

        // Nur Ansicht: keinerlei Spalte ist veränderbar.
        tb.Column.DisableAllEditing();

        foreach (var thisColumn in tb.Column) {
            if (thisColumn.IsSystemColumn()) { continue; }
            if (thisColumn == cTyp || thisColumn == cDatentyp || thisColumn == cWert || thisColumn == cBenutzer || thisColumn == cKommentar) {
                thisColumn.DefaultRenderer = TextOneLineRenderer.ClassId;
            }
        }

        cWert?.MultiLine = true;
        cKommentar?.MultiLine = true;

        if (cZeit is { IsDisposed: false }) {
            var o = new DateTimeRenderer {
                UTCToLocal = true,
                ShowSymbol = true
            };
            cZeit.DefaultRenderer = o.MyClassId;
            cZeit.RendererSettings = o.ParseableItems().FinishParseable();
        }

        if (cSymbol is { IsDisposed: false }) {
            var o = new ImageAndTextRenderer {
                Text_anzeigen = false,
                Bild_anzeigen = true
            };
            cSymbol.DefaultRenderer = o.MyClassId;
            cSymbol.RendererSettings = o.ParseableItems().FinishParseable();
        }

        tb.Repair();

        // Systempfad (Aufbau der Fragment-Ansicht): ereignisstumm.
        tb.ColumnArrangements.EventSuppressor.Suppress();
        try {
            if (tb.ColumnArrangements.Count > 1 && tb.ColumnArrangements[1] is { } ansicht1) {
                ansicht1.ShowColumns("Nr", "Tiefe", "Typ", "Datentyp", "Wert", "Benutzer", "Zeit", "Kommentar", "Symbol");
                ansicht1.ScaleToFit = ScaleToFitMode.Aggressiv;
            }
        } finally {
            _ = tb.ColumnArrangements.EventSuppressor.Resume();
        }

        tb.Repair();

        tblFragments.Table = tb;
        tblFragments.Arrangement = string.Empty;
        tblFragments.ColumnMoveAllowed = false;
        tblFragments.SortDefinitionTemporary = new RowSortDefinition(tb, cNr, false);
    }


    private void FillRows() {
        if (tblFragments.Table is not { IsDisposed: false } tb) { return; }

        // Wert-Einträge über die allgemeine Fragment-Auswertung; Tabellen-Pfade
        // benennt die Tabelle selbst, fremde Zahlräume ihre Tags bzw. Zahlen.
        var layoutTypeName = LayoutTypeName(_records);
        var einträge = layoutTypeName is not { Length: > 0 } || layoutTypeName.Contains(nameof(Table), StringComparison.OrdinalIgnoreCase)
            ? FragmentChanges.Of<Table>(_records, null)
            : FragmentChanges.Of(_records, null);

        // Die Anzeige-Zeilen laufen stumm (ChangeFlags.None), ReloadViews frischt
        // die Ansichten einmalig auf; die Reparaturen halten sich selbst stumm.
        tb.Row.Clear("Anzeige-Zeilen neu aufgebaut");

        var nr = 0;
        foreach (var eintrag in einträge) {
            nr++;
            AddEntryRow(tb, nr, eintrag, _records[eintrag.Leaf]);
        }

        tb.ReloadViews();
        tb.Repair();
    }

    /// <summary>
    /// Eine Zeile je Wert-Eintrag: Der Änderungspfad steht in der Typ-Spalte, Wert und
    /// Meta kommen vom Blatt-Satz.
    /// </summary>
    private static void AddEntryRow(Table tb, int nr, (int Start, int Leaf, string Pfad, string Wert, string Benutzer, DateTime ZeitUtc, string Kommentar) eintrag, FragmentRecord blatt) {
        var r = tb.Row.Add(nr.ToString1(), string.Empty, ChangeFlags.None);
        if (r is not { IsDisposed: false }) { return; }

        r.CellSet("Typ", eintrag.Pfad, string.Empty, ChangeFlags.None);
        r.CellSet("Datentyp", blatt.DataType.ToString(), string.Empty, ChangeFlags.None);
        r.CellSet("Wert", eintrag.Wert, string.Empty, ChangeFlags.None);
        r.CellSet("Benutzer", eintrag.Benutzer, string.Empty, ChangeFlags.None);
        if (blatt.HasMeta) { r.CellSet("Zeit", eintrag.ZeitUtc, string.Empty, ChangeFlags.None); }
        r.CellSet("Kommentar", eintrag.Kommentar, string.Empty, ChangeFlags.None);
        r.CellSet("Symbol", SymbolFor(blatt), string.Empty, ChangeFlags.None);
        r.CellSet("Quelle", eintrag.Leaf, string.Empty, ChangeFlags.None);
    }

    private void LoadFragments(List<FragmentRecord> fragments) {
        _records = fragments;
        EnsureTable();
        FillRows();
    }

    private void LoadFragments(Stream stream) {
        List<FragmentRecord> fragments = [];

        try {
            while (FragmentRecord.TryReadNext(stream, null) is { } record) {
                fragments.Add(record);
            }
        } catch (Exception ex) {
            Notification.Show("Fragment-Daten unlesbar:<br>" + ex.Message, ImageCode.Warnung);
            return;
        }

        LoadFragments(fragments);
    }

    /// <summary>
    /// Serialisiert das Objekt ins Fragment-Format und zeigt dessen Sätze an.
    /// </summary>
    private void LoadFragments(IFragmentStoreable storeable) {
        using var ms = new MemoryStream();

        if (!storeable.Serialize(ms, 0)) {
            Notification.Show("Fragment-Daten konnten nicht erzeugt werden.", ImageCode.Warnung);
            return;
        }

        ms.Position = 0;
        LoadFragments(ms);
    }

    private void LoadFragments(string filename) {
        var data = IO.ReadAllBytes(filename, 10);

        if (data.IsFailed || data.Value is not byte[] content) {
            Notification.Show($"Fragment-Datei konnte nicht geladen werden:<br>{filename}<br><br>{data.FailedReason}", ImageCode.Warnung);
            return;
        }

        if (content.IsZipped()) { content = content.UnzipIt() ?? []; }

        using var ms = new MemoryStream(content);

        LoadFragments(ms);
    }

    private void TblFragments_VisibleRowsChanged(object? sender, TableEventArgs e) {
        if (InvokeRequired) {
            Invoke(new Action(() => TblFragments_VisibleRowsChanged(sender, e)));
            return;
        }

        OnVisibleRowsChanged(e);
    }

    #endregion
}
