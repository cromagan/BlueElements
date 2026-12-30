// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.Buffers;

namespace BlueScript.ScriptVariables;

public class DoubleScriptVariable : ScriptVariable {

    #region Fields

    private static readonly SearchValues<char> Operators = SearchValues.Create("^*/+-");
    private double _double;

    #endregion

    #region Constructors

    public DoubleScriptVariable(string name, double value, bool ronly, string comment) : base(name, ronly, comment) => _double = value;

    public DoubleScriptVariable(double value) : this(DummyName(), value, true, string.Empty) { }

    public DoubleScriptVariable() : this(string.Empty, 0f, true, string.Empty) { }

    public DoubleScriptVariable(string name) : this(name, 0f, true, string.Empty) { }

    #endregion

    #region Properties

    public static string ClassId => "num";
    public override int CheckOrder => 1;

    public override string InitializationSample => "var Name = 1.23;";

    public override bool IsNullOrEmpty => false;

    /// <summary>
    /// Der Zahlenwert mit maximal 5 Kommastellen (0.#####)
    /// </summary>
    public override string ReadableText => _double.ToString1_5();

    public override string ValueForCell {
        get => ReadableText;
        set => ValueNum = DoubleParse(value);
    }

    /// <summary>
    /// Der Zahlenwert mit maximal 5 Kommastellen (0.#####)
    /// </summary>
    public override string ValueForReplace => ReadableText;

    public int ValueInt => (int)_double;

    public double ValueNum {
        get => _double;
        set {
            if (ReadOnly) { return; }
            if (!IsEventsSuppressed) { ValueAssigned = true; }
            value = Math.Round(value, 5, MidpointRounding.AwayFromZero);
            if (_double == value) { return; }
            _double = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, VariableFragmentType.Value, ValueForReplace, "Änderung über Skript"));
        }
    }

    #endregion

    #region Methods

    public override void DisposeContent() { }

    public override string GetValueFrom(ScriptVariable variable) {
        if (variable is not DoubleScriptVariable v) { return VerschiedeneTypen(variable); }
        if (ReadOnly) { return Schreibgschützt(); }

        // ValueNum meldet das Value-Fragment selbst
        ValueNum = v.ValueNum;
        return string.Empty;
    }

    protected override void SetValue(object? x) {
        switch (x) {
            case float val:
                _double = val;
                break;

            case double vald:
                _double = vald;
                break;

            default:
                Develop.DebugError("Variablenfehler!");
                break;
        }
    }

    protected override bool TryParseValue(string txt, out object? result) {
        if (txt.AsSpan().ContainsAny(Operators) && (!txt.AsSpan().ContainsAny('(', '[', '{') ||
            NextText(txt, 0, RechenOperatoren, false, false, Brackets).pos >= 0)) {
            if (MathFormulaParser.Ergebnis(txt) is { } erg && double.IsFinite(erg)) {
                result = erg;
                return true;
            }
        } else if (DoubleTryParse(txt, out var zahl)) {
            result = zahl;
            return true;
        }

        result = null;
        return false;
    }

    #endregion
}