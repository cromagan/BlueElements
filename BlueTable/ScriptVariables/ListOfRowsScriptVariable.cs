// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

namespace BlueScript.ScriptVariables;

public class ListOfRowsScriptVariable : ScriptVariable {

    #region Fields

    private List<RowItem> _list;

    #endregion

    #region Constructors

    public ListOfRowsScriptVariable(string name, IReadOnlyCollection<RowItem>? value, bool ronly, string comment) : base(name, ronly, comment) {
        _list = [];
        if (value is not null) {
            _list.AddRange(value);
        }
    }

    public ListOfRowsScriptVariable() : this(string.Empty, null, true, string.Empty) { }

    public ListOfRowsScriptVariable(string name) : this(name, null, true, string.Empty) { }

    public ListOfRowsScriptVariable(IReadOnlyCollection<RowItem>? value) : this(DummyName(), value, true, string.Empty) { }

    public ListOfRowsScriptVariable(IEnumerable<RowItem> value) : this([.. value]) { }

    #endregion

    #region Properties

    public static string ClassId => "lsr";
    public override int CheckOrder => 99;

    public override string InitializationSample => "var Name = <Rückgabewert eines Zeilenlisten-Befehls>;";

    public override bool IsNullOrEmpty => _list.Count == 0;

    /// <summary>
    /// Gibt den Text "Rowlist: Anzahl" zurück.
    /// </summary>
    public override string ReadableText => _list.Count == 0 ? "Rowlist: [LEER]" : "Rowlist: " + _list.Count + " Zeilen";

    public override string ValueForCell {
        get => ReadableText;
        set {
            // Zeilenlisten sind nicht aus einem Zelltext wiederherstellbar - der Aufruf wird ignoriert.
        }
    }

    public List<RowItem> ValueList {
        get => _list;
        set {
            if (ReadOnly) { return; }
            if (!value.IsDifferentTo(_list)) { return; }
            _list = [.. value];
            OnFragmentChanged(new FragmentChangedEventArgs(this, VariableFragmentType.Value, ValueForReplace, "Änderung über Skript"));
        }
    }

    /// <summary>
    /// Die Zeilen als Token mit Schlüssel und Chunk-Wert je Zeile; das Journal kann sie
    /// über die Tabelle zurückspielen. Zeilen ohne gültige Tabelle bleiben außen vor.
    /// </summary>
    public override string ValueForReplace {
        get {
            if (_list.FirstOrDefault(r => r is { IsDisposed: false } && r.Table is { IsDisposed: false }) is not { } first || first.Table is not { IsDisposed: false } tb) { return "{ROWS:?}"; }

            var sb = new System.Text.StringBuilder("{ROWS:" + tb.KeyName);

            foreach (var r in _list) {
                if (r is not { IsDisposed: false } row || row.Table != tb) { continue; }
                _ = sb.Append(';').Append(row.KeyName).Append('|').Append(row.ChunkValue);
            }

            return sb.Append('}').ToString();
        }
    }

    #endregion

    #region Methods

    public override void DisposeContent() => _list.Clear();

    public override string GetValueFrom(ScriptVariable variable) {
        if (variable is not ListOfRowsScriptVariable v) { return VerschiedeneTypen(variable); }
        if (ReadOnly) { return Schreibgschützt(); }

        // ValueList meldet das Value-Fragment selbst
        ValueList = v.ValueList;
        return string.Empty;
    }

    protected override void SetValue(object? x) {
        switch (x) {
            case null:
                _list.Clear();
                break;

            case List<RowItem> l:
                _list = l;
                break;

            default:
                Develop.DebugError("Variablenfehler!");
                break;
        }
    }

    protected override bool TryParseValue(string txt, out object? result) {
        result = null;

        if (txt.Length > 7 && txt.StartsWith("{ROWS:", StringComparison.OrdinalIgnoreCase) && txt.EndsWith('}')) {
            var t = txt[6..^1];

            if (t == "?") { return true; }

            var tx = t.SplitBy(";");
            if (tx.Length < 1) { return true; }

            if (Table.Get(tx[0]) is not { IsDisposed: false } tb) { return true; }

            List<RowItem> l = [];

            for (var i = 1; i < tx.Length; i++) {
                var teile = tx[i].SplitBy("|");
                if (teile.Length != 2) { continue; }

                tb.BeSureRowIsLoaded(teile[1], false);

                if (tb.Row.GetByKey(teile[0]) is { IsDisposed: false } row) { l.Add(row); }
            }

            result = l;
            return true;
        }

        return false;
    }

    #endregion
}
