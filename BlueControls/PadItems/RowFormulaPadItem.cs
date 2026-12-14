// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.Controls;
using BlueControls.PadItems.Abstract;
using BlueTable.Interfaces;
using System.IO;

namespace BlueControls.PadItems;

/// <summary>
/// Zeigt eine einzelne Zeile einer Tabelle als Bild an, gerendert mit einem eigenen Formular-Layout.
/// </summary>
public class RowFormulaPadItem : FixedRectangleBitmapPadItem, IHasTable, IStyleable {

    #region Fields

    private string _lastQuickInfo = string.Empty;
    private string _rowKey;
    private bool _tableLoaded;
    private string _tableName = string.Empty;
    private string _tmpQuickInfo = string.Empty;

    #endregion

    #region Constructors

    public RowFormulaPadItem() : this(string.Empty, null, string.Empty, string.Empty) { }

    public RowFormulaPadItem(Table table, string rowkey, string layoutId) : this(string.Empty, table, rowkey, layoutId) { }

    public RowFormulaPadItem(string keyName, Table? table, string rowkey, string layoutFileName) : base(keyName) {
        BeginInit();

        try {
            Table = table;
            _rowKey = rowkey;
            Layout_Dateiname = layoutFileName;
        } finally { EndInit(); }
    }

    #endregion

    #region Properties

    public static string ClassId => "ROW";

    /// <summary>
    /// Layout, das für die Anzeige dieser Zeile benutzt wird.
    /// </summary>
    public string Layout_Dateiname {
        get;
        set {
            if (value == field) { return; }
            field = value;
            RemovePic();
            OnFragmentChanged(new FragmentChangedEventArgs(this, RowFormulaPadItemFragmentType.LayoutFile, field, "Property intern geändert"));
        }
    } = string.Empty;

    public override string QuickInfo {
        get {
            var r = Row;
            if (r is not { IsDisposed: false }) { return string.Empty; }
            var q = r.GetQuickInfo();
            if (_lastQuickInfo == q) { return _tmpQuickInfo; }
            _lastQuickInfo = q;
            _tmpQuickInfo = _lastQuickInfo.Replace(r.CellFirstString(), "<b>[<imagecode=Stern|16>" + r.CellFirstString() + "]</b>");
            return _tmpQuickInfo;
        }

        set {
            // Werte zurücksetzen
            _lastQuickInfo = string.Empty;
            _tmpQuickInfo = string.Empty;
        }
    }

    public RowItem? Row => Table?.Row.GetByKey(_rowKey);

    public string SheetStyle => ParentPage is IStyleable ist ? ist.SheetStyle : string.Empty;

    public Table? Table {
        get {
            if (_tableLoaded) { return field; }

            field?.Disposed -= _table_Disposed;

            if (string.IsNullOrEmpty(_tableName)) {
                field = null;
            } else {
                field = Table.Get(_tableName);
            }

            field?.Disposed += _table_Disposed;
            _tableLoaded = true;

            return field;
        }
        private set {
            if (IsDisposed || (value?.IsDisposed ?? true)) { value = null; }
            if (value == field && _tableLoaded) { return; }

            field?.Disposed -= _table_Disposed;
            field = value;

            // Bei null (Tabellen-Ende/Dispose) den Namen behalten, damit die Bindung serialisierbar bleibt.
            _tableName = value?.KeyName ?? _tableName;
            _tableLoaded = true;

            field?.Disposed += _table_Disposed;
            RemovePic();
            OnFragmentChanged(new FragmentChangedEventArgs(this, RowFormulaPadItemFragmentType.Table, _tableName, "Property intern geändert"));
        }
    }

    protected override int SaveOrder => 999;

    #endregion

    #region Methods

    public override List<GenericControl> GetProperties(int widthOfControl) {
        List<GenericControl> result = [];

        if (Row?.Table is { IsDisposed: false } tb) {
            var layouts = new List<ListItem>();
            foreach (var thisLayouts in tb.GetAllLayoutsFileNames()) {
                var p = new CollectionPadItem(thisLayouts);
                layouts.Add(ItemOf(p.Caption, p.KeyName, ImageCode.Stern));
            }
            result.Add(new FlexiControlForProperty<string>(() => Layout_Dateiname, layouts));
        }
        result.AddRange(base.GetProperties(widthOfControl));
        return result;
    }

    public override List<string> ParseableItems() {
        if (IsDisposed) { return []; }
        List<string> result = [.. base.ParseableItems()];
        result.ParseableAdd("LayoutFileName", Layout_Dateiname);
        result.ParseableAdd("Table", _tableName);
        if (!string.IsNullOrEmpty(_rowKey)) { result.ParseableAdd("RowKey", _rowKey); }
        if (Row is { IsDisposed: false } r) { result.ParseableAdd("FirstValue", r.CellFirstString()); }
        return result;
    }

    public override bool ParseThis(string key, string value) {
        switch (key) {
            case "layoutfilename":
            case "layoutid":
                Layout_Dateiname = value.FromNonCritical();
                return true;

            case "database":
            case "table":
                _tableName = value.FromNonCritical();
                _tableLoaded = false;
                return true;

            case "rowid": // TODO: alt
            case "rowkey":
                _rowKey = value;
                return true;

            case "firstvalue":
                var n = value.FromNonCritical();
                if (Row is { IsDisposed: false }) {
                    if (!string.Equals(Row.CellFirstString(), n, StringComparison.OrdinalIgnoreCase)) {
                        MessageBox.Show("<b><u>Eintrag hat sich geändert:</b></u><br><b>Von: </b> " + n + "<br><b>Nach: </b>" + Row.CellFirstString(), ImageCode.Information, "OK");
                    }
                    return true; // Alles beim Alten
                }

                if (Table?.Row.ByFirstColumn(n) is { IsDisposed: false } rowtmp) {
                    _rowKey = rowtmp.KeyName;
                    MessageBox.Show("<b><u>Eintrag neu gefunden:</b></u><br>" + n, ImageCode.Warnung, "OK");
                } else {
                    MessageBox.Show("<b><u>Eintrag nicht hinzugefügt</b></u><br>" + n, ImageCode.Warnung, "OK");
                }
                return true; // Alles beim Alten
        }
        return base.ParseThis(key, value);
    }

    public override string ReadableText() => "Zeile";

    public override QuickImage SymbolForReadableText() => QuickImage.Get(ImageCode.Zeile, 16);

    protected override void Dispose(bool disposing) {
        if (disposing) { Table = null; }
        base.Dispose(disposing);
    }

    protected override void GeneratePic() {
        if (IsDisposed || string.IsNullOrEmpty(Layout_Dateiname) || Table is not { IsDisposed: false } tb) {
            GeneratedBitmap = QuickImage.Get(ImageCode.Warnung, 128);
            return;
        }

        var icp = new CollectionPadItem(Layout_Dateiname);

        if (!icp.Any()) {
            GeneratedBitmap = QuickImage.Get(ImageCode.Warnung, 128);
            return;
        }

        icp.ResetVariables();
        icp.ReplaceVariables(tb, _rowKey);
        GeneratedBitmap = icp.ToBitmap(1);
    }

    private void _table_Disposed(object? sender, System.EventArgs e) => Table = null;

    #endregion

    #region IFragmentStoreable

    /// <summary>
    /// Schreibt den eigenen Block: Basis-Daten, Geometrie, Layout und Tabellen-Bezug.
    /// </summary>
    public override bool SerializeCore(Stream stream, int depth) {
        if (IsDisposed) { return true; }

        var allok = base.SerializeCore(stream, depth);
        allok &= FragmentRecord.Append(stream, depth, RowFormulaPadItemFragmentType.LayoutFile, Layout_Dateiname);
        allok &= FragmentRecord.Append(stream, depth, RowFormulaPadItemFragmentType.Table, _tableName);
        allok &= FragmentRecord.Append(stream, depth, RowFormulaPadItemFragmentType.Key, _rowKey);
        return allok;
    }

    /// <summary>
    /// Verarbeitet Layout und Tabellen-Bezug; der Tabellen-Bezug wird feldweise gesetzt, übrige Sätze gehen an die Basis.
    /// </summary>
    public override bool DeserializeThis(Stream stream, FragmentRecord record) {
        switch ((RowFormulaPadItemFragmentType)record.LeafType) {
            case RowFormulaPadItemFragmentType.LayoutFile:
                Layout_Dateiname = record.StringContent;
                return true;

            case RowFormulaPadItemFragmentType.Table:
                _tableName = record.StringContent;
                _tableLoaded = false;
                return true;

            case RowFormulaPadItemFragmentType.Key:
                _rowKey = record.StringContent;
                return true;

            default:
                return base.DeserializeThis(stream, record);
        }
    }

    /// <summary>
    /// Übernimmt Layout und Tabellen-Bezug aus der Quelle; das Bild wird neu erzeugt.
    /// </summary>
    public override string Update(IFragmentStoreable source, string comment) {
        var f = base.Update(source, comment);
        if (f is { Length: > 0 }) { return f; }

        if (source is not RowFormulaPadItem src) { return "Quelltyp ungültig"; }

        Layout_Dateiname = src.Layout_Dateiname;
        _tableName = src._tableName;
        _tableLoaded = false;
        _rowKey = src._rowKey;
        RemovePic();
        return string.Empty;
    }

    #endregion
}