// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

namespace BlueScript.ScriptVariables;

public class BitmapScriptVariable : ScriptVariable {

    #region Fields

    private System.Drawing.Bitmap? _bmp;

    #endregion

    #region Constructors

    public BitmapScriptVariable(string name, System.Drawing.Bitmap? value, bool ronly, string comment) : base(name, ronly, comment) => _bmp = value;

    public BitmapScriptVariable() : this(string.Empty, null, true, string.Empty) { }

    public BitmapScriptVariable(string name) : this(name, null, true, string.Empty) { }

    public BitmapScriptVariable(System.Drawing.Bitmap? value) : this(DummyName(), value, true, string.Empty) { }

    #endregion

    #region Properties

    public static string ClassId => "bmp";
    public override int CheckOrder => 99;
    public override string InitializationSample => "var Name = <Rückgabewert eines Bild-Befehls>;";

    public override bool IsNullOrEmpty => _bmp is null;

    public System.Drawing.Bitmap? ValueBitmap {
        get => _bmp;
        set {
            if (ReadOnly) { return; }
            if (_bmp == value) { return; }
            _bmp = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, VariableFragmentType.Value, ValueForReplace, "Änderung über Skript"));
        }
    }

    /// <summary>
    /// Das Bild als Base64-Token (PNG); das Journal kann es dekodieren und zurückspielen.
    /// </summary>
    public override string ValueForReplace {
        get {
            if (_bmp is not { } bmp) { return "{BMP:?}"; }
            return "{BMP:" + BitmapToBase64(bmp, System.Drawing.Imaging.ImageFormat.Png) + "}";
        }
    }

    public override string ValueForCell => string.Empty;

    #endregion

    #region Methods

    public override void DisposeContent() => _bmp?.Dispose();

    public override string GetValueFrom(ScriptVariable variable) {
        if (variable is not BitmapScriptVariable v) { return VerschiedeneTypen(variable); }
        if (ReadOnly) { return Schreibgschützt(); }

        // ValueBitmap meldet das Value-Fragment selbst
        if (v.ValueBitmap is not { } source) {
            ValueBitmap = null;
        } else if (OperatingSystem.IsWindowsVersionAtLeast(6, 1)) {
            System.Drawing.Bitmap copy;
            lock (source) { copy = (System.Drawing.Bitmap)source.Clone(); }
            ValueBitmap = copy;
        } else {
            return "Das Bild kann auf dieser Plattform nicht kopiert werden.";
        }
        return string.Empty;
    }

    protected override void SetValue(object? x) {
        switch (x) {
            case null:
                _bmp = null;
                break;

            case System.Drawing.Bitmap b:
                _bmp = b;
                break;

            default:
                Develop.DebugError("Variablenfehler!");
                break;
        }
    }

    protected override bool TryParseValue(string txt, out object? result) {
        result = null;

        if (txt.Length > 6 && txt.StartsWith("{BMP:", StringComparison.OrdinalIgnoreCase) && txt.EndsWith('}')) {
            var t = txt[5..^1];

            if (t == "?") { return true; }

            result = Base64ToBitmap(t);
            return true;
        }

        return false;
    }

    #endregion
}