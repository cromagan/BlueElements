// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

namespace BlueScript.ScriptVariables;

public class BoolScriptVariable : ScriptVariable {

    #region Fields

    private bool _valuebool;

    #endregion

    #region Constructors

    public BoolScriptVariable(string name, bool value, bool ronly, string comment) : base(name, ronly, comment) => _valuebool = value;

    public BoolScriptVariable(string name) : this(name, false, true, string.Empty) { }

    public BoolScriptVariable() : this(string.Empty, false, true, string.Empty) { }

    public BoolScriptVariable(bool value) : this(DummyName(), value, true, string.Empty) { }

    #endregion

    #region Properties

    public static string ClassId => "bol";
    public override int CheckOrder => 0;

    public override string InitializationSample => "var Name = true;";

    public override bool IsNullOrEmpty => false;
    public override string ReadableText => _valuebool.ToString();

    public bool ValueBool {
        get => _valuebool;
        set {
            if (ReadOnly) { return; }
            if (!IsEventsSuppressed) { ValueAssigned = true; }
            if (_valuebool == value) { return; }
            _valuebool = value; // Variablen enthalten immer den richtigen Wert und es werden nur beim Ersetzen im Script die kritischen Zeichen entfernt
            OnFragmentChanged(new FragmentChangedEventArgs(this, VariableFragmentType.Value, ValueForReplace, "Änderung über Skript"));
        }
    }

    public override string ValueForCell {
        get => _valuebool.ToPlusMinus();
        set => ValueBool = value.FromPlusMinus();
    }

    public override string ValueForReplace => _valuebool ? "true" : "false";

    #endregion

    #region Methods

    public override void DisposeContent() { }

    public override string GetValueFrom(ScriptVariable variable) {
        if (variable is not BoolScriptVariable v) { return VerschiedeneTypen(variable); }
        if (ReadOnly) { return Schreibgschützt(); }

        // ValueBool meldet das Value-Fragment selbst
        ValueBool = v.ValueBool;
        return string.Empty;
    }

    protected override void SetValue(object? x) {
        if (x is bool val) {
            _valuebool = val;
        } else {
            Develop.DebugError("Variablenfehler!");
        }
    }

    protected override bool TryParseValue(string txt, out object? result) {
        result = null;

        if (txt.Length is not (1 or 4 or 5 or 6)) { return false; }
        switch (txt.ToLowerInvariant()) {
            case "true":
            case "+":
            case "wahr":
                result = true;
                return true;

            case "false":
            case "-":
            case "falsch":
                result = false;
                return true;
        }

        return false;
    }

    #endregion
}