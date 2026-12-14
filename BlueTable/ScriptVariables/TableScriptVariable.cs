// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

namespace BlueScript.ScriptVariables;

public class TableScriptVariable : ScriptVariable, IHasTable {

    #region Fields

    private string _lastText = string.Empty;
    private string? _pendingTableKey;
    private Table? _table;

    #endregion

    #region Constructors

    public TableScriptVariable(string name, Table? value, bool ronly, string comment) : base(name, ronly, comment) {
        _table = value;
        GetText();
    }

    public TableScriptVariable() : this(string.Empty, null, true, string.Empty) { }

    public TableScriptVariable(Table? value) : this(DummyName(), value, true, string.Empty) { }

    public TableScriptVariable(string name) : this(name, null, true, string.Empty) { }

    #endregion

    #region Properties

    public static string ClassId => "tbl";
    public override int CheckOrder => 99;

    public override string InitializationSample => "var Name = <Rückgabewert eines Tabellen-Befehls>;";

    public override bool IsNullOrEmpty => _table is null && _pendingTableKey is not { Length: > 0 };

    /// <summary>
    /// Gibt den Text "Table: Caption" zurück.
    /// </summary>
    public override string ReadableText => _lastText;

    /// <summary>
    /// Explizite Implementierung, da ein Member nicht wie die Klasse selbst heißen darf.
    /// </summary>
    Table? IHasTable.Table => ValueTable;

    public override string ValueForCell {
        get => ReadableText;
        set {
            // Tabellen sind nicht aus einem Zelltext wiederherstellbar - der Aufruf wird ignoriert.
        }
    }

    public override string ValueForReplace {
        get {
            if (_table is { IsDisposed: false } tb) { return "{TBL:" + tb.KeyName + "}"; }
            if (_pendingTableKey is { Length: > 0 } key) { return "{TBL:" + key + "}"; }
            return "{TBL:?}";
        }
    }

    public Table? ValueTable {
        get {
            if (_table is null && _pendingTableKey is { Length: > 0 } key) {
                _table = Table.Get(key);
                _pendingTableKey = null;
            }
            return _table;
        }
        private set {
            if (_table == value && _pendingTableKey is not { Length: > 0 }) { return; }
            _pendingTableKey = null;
            _table = value;
            GetText();
            OnFragmentChanged(new FragmentChangedEventArgs(this, VariableFragmentType.Value, ValueForReplace, "Änderung über Skript"));
        }
    }

    /// <summary>
    /// Tabellen-Schlüssel einer noch nicht aufgelösten Variable; der Setter meldet die Wert-Änderung selbst.
    /// </summary>
    private string? PendingTableKey {
        get => _pendingTableKey;
        set {
            if (_pendingTableKey == value && _table is null) { return; }
            _pendingTableKey = value;
            _table = null;
            GetText();
            OnFragmentChanged(new FragmentChangedEventArgs(this, VariableFragmentType.Value, ValueForReplace, "Änderung über Skript"));
        }
    }

    #endregion

    #region Methods

    public override void DisposeContent() {
        _table = null;
        _pendingTableKey = null;
    }

    public override string GetValueFrom(ScriptVariable variable) {
        if (variable is not TableScriptVariable v) { return VerschiedeneTypen(variable); }
        if (ReadOnly) { return Schreibgschützt(); }

        // ValueTable und PendingTableKey melden das Value-Fragment selbst
        if (v.PendingTableKey is { Length: > 0 } key) {
            PendingTableKey = key;
        } else {
            ValueTable = v._table;
        }

        return string.Empty;
    }

    protected override void SetValue(object? x) {
        _pendingTableKey = null;
        switch (x) {
            case null:
                _table = null;
                break;

            case Table tb:
                _table = tb;
                break;

            case string key:
                _table = null;
                _pendingTableKey = key;
                break;

            default:
                Develop.DebugError("Variablenfehler!");
                break;
        }
        GetText();
    }

    protected override bool TryParseValue(string txt, out object? result) {
        result = null;

        if (txt.Length > 6 && txt.StartsWith("{TBL:", StringComparison.OrdinalIgnoreCase) && txt.EndsWith('}')) {
            var t = txt[5..^1];

            if (t == "?") { return true; }

            result = t;
            return true;
        }

        return false;
    }

    private void GetText() {
        if (_table is not null) {
            _lastText = "Table: " + _table.KeyName;
        } else if (_pendingTableKey is { Length: > 0 } key) {
            _lastText = "Table: " + key;
        } else {
            _lastText = "Table: [NULL]";
        }
    }

    #endregion
}