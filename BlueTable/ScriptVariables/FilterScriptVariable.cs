// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

namespace BlueScript.ScriptVariables;

public class FilterScriptVariable : ScriptVariable {

    #region Fields

    private FilterItem? _filter;
    private string _lastText = string.Empty;

    #endregion

    #region Constructors

    public FilterScriptVariable(FilterItem value) : this(DummyName(), value, true, string.Empty) { }

    public FilterScriptVariable() : this(string.Empty, null, true, string.Empty) { }

    public FilterScriptVariable(string name) : this(name, null, true, string.Empty) { }

    public FilterScriptVariable(string name, FilterItem? value, bool ronly, string comment) : base(name, ronly, comment) {
        _filter = value;
        GetText();
    }

    #endregion

    #region Properties

    public static string ClassId => "fil";
    public override int CheckOrder => 99;

    public override string InitializationSample => "var Name = <Rückgabewert eines Filter-Befehls>;";

    public override bool IsNullOrEmpty => _filter?.IsOk() != true;

    public override string ReadableText => _lastText;

    public FilterItem? ValueFilterItem {
        get => _filter;
        private set {
            if (ReadOnly) { return; }
            var changed = _filter != value;
            _filter = value;
            GetText();
            if (!changed) { return; }
            OnFragmentChanged(new FragmentChangedEventArgs(this, VariableFragmentType.Value, ValueForReplace, "Änderung über Skript"));
        }
    }

    /// <summary>
    /// Der Filter als selbstenthaltendes Token; seine Serialisierung trägt Tabelle,
    /// Spalte und Suchwerte, sodass das Journal ihn zurückspielen kann.
    /// </summary>
    public override string ValueForReplace {
        get {
            if (_filter is null) { return "{FILTER:?}"; }
            return "{FILTER:" + _filter.ToString() + "}";
        }
    }

    public override string ValueForCell {
        get => ReadableText;
        set {
            // Filter sind nicht aus einem Zelltext wiederherstellbar - der Aufruf wird ignoriert.
        }
    }

    #endregion

    #region Methods

    public override void DisposeContent() => _filter = null;

    public override string GetValueFrom(ScriptVariable variable) {
        if (variable is not FilterScriptVariable v) { return VerschiedeneTypen(variable); }
        if (ReadOnly) { return Schreibgschützt(); }

        // ValueFilterItem meldet das Value-Fragment selbst
        ValueFilterItem = v.ValueFilterItem;
        return string.Empty;
    }

    protected override void SetValue(object? x) {
        switch (x) {
            case null:
                _filter = null;
                break;

            case FilterItem f:
                _filter = f;
                break;

            default:
                Develop.DebugError("Variablenfehler!");
                break;
        }
        GetText();
    }

    protected override bool TryParseValue(string txt, out object? result) {
        result = null;

        if (txt.Length > 9 && txt.StartsWith("{FILTER:", StringComparison.OrdinalIgnoreCase) && txt.EndsWith('}')) {
            var t = txt[8..^1];

            if (t == "?") { return true; }

            // Der Filter wird ohne Tabellen-Bezug wiederhergestellt; die Spalte
            // löst der Column-Getter beim ersten Zugriff selbst auf.
            result = new FilterItem(null, t.ParseAsJsonObject());
            return true;
        }

        return false;
    }

    private void GetText() => _lastText = _filter?.IsOk() != true ? "Filter: [ERROR]" : "Filter: " + _filter.ReadableText();

    #endregion
}