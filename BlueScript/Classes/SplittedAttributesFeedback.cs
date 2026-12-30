// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

namespace BlueScript.Classes;

public readonly struct SplittedAttributesFeedback {

    #region Constructors

    public SplittedAttributesFeedback(List<ScriptVariable> atts) => Attributes = atts;

    public SplittedAttributesFeedback(ScriptIssueType type, string failedReason, bool needsScriptFix) {
        Attributes = [];
        FailedReason = failedReason;
        ScriptIssueType = type;
        NeedsScriptFix = needsScriptFix;
    }

    #endregion

    #region Properties

    public List<ScriptVariable> Attributes { get; }
    public bool Failed => NeedsScriptFix || !string.IsNullOrWhiteSpace(FailedReason) || ScriptIssueType != ScriptIssueType.ohne;

    public string FailedReason { get; } = string.Empty;
    public bool NeedsScriptFix { get; } = false;
    public ScriptIssueType ScriptIssueType { get; } = ScriptIssueType.ohne;

    #endregion

    #region Methods

    public string MyClassId(int varno) {
        if (varno < 0 || varno >= Attributes.Count) { return string.Empty; }

        return Attributes[varno] is { } vs ? vs.MyClassId : string.Empty;
    }

    public string Name(int varno) {
        if (varno < 0 || varno >= Attributes.Count) { return string.Empty; }

        return Attributes[varno] is { } vs ? vs.KeyName : string.Empty;
    }

    public string ReadableText(int varno) {
        if (varno < 0 || varno >= Attributes.Count) { return string.Empty; }

        return Attributes[varno] is { } vs ? vs.ReadableText : string.Empty;
    }

    public bool ReadOnly(int varno) {
        if (varno < 0 || varno >= Attributes.Count) { return true; }

        return Attributes[varno] is not { ReadOnly: false };
    }

    public System.Drawing.Bitmap? ValueBitmapGet(int varno) {
        if (varno < 0 || varno >= Attributes.Count) { return null; }

        return Attributes[varno] is BitmapScriptVariable vs ? vs.ValueBitmap : null;
    }

    public bool ValueBoolGet(int varno) {
        if (varno < 0 || varno >= Attributes.Count) { return false; }

        return Attributes[varno] is BoolScriptVariable { ValueBool: true };
    }

    public DateTime? ValueDateGet(int varno) {
        if (varno < 0 || varno >= Attributes.Count) { return null; }

        if (Attributes[varno] is StringScriptVariable vs) {
            if (DateTimeTryParse(vs.ValueString, out var d)) { return d; }
        }
        return null;
    }

    public int ValueIntGet(int varno) {
        if (varno < 0 || varno >= Attributes.Count) { return 0; }

        return Attributes[varno] is DoubleScriptVariable vs ? vs.ValueInt : 0;
    }

    public List<string> ValueListStringGet(int varno) {
        if (varno < 0 || varno >= Attributes.Count) { return []; }

        return Attributes[varno] is ListOfStringsScriptVariable vs ? vs.ValueList : [];
    }

    public DoItFeedback? ValueListStringSet(int varno, List<string> value) {
        if (varno < 0 || varno >= Attributes.Count) { return DoItFeedback.WertKonnteNichtGesetztWerden(varno); }

        if (Attributes[varno] is ListOfStringsScriptVariable vs) {
            vs.ValueList = value;
            return null;
        }
        return DoItFeedback.WertKonnteNichtGesetztWerden(varno);
    }

    public double ValueNumGet(int varno) {
        if (varno < 0 || varno >= Attributes.Count) { return 0; }

        return Attributes[varno] is DoubleScriptVariable vs ? vs.ValueNum : 0;
    }

    public string ValueStringGet(int varno) {
        if (varno < 0 || varno >= Attributes.Count) { return string.Empty; }

        return Attributes[varno] is StringScriptVariable vs ? vs.ValueString : string.Empty;
    }

    public List<string> StringArguments(int start) {
        if (start < 0 || start >= Attributes.Count) { return []; }
        var values = new List<string>(Attributes.Count - start);
        for (var i = start; i < Attributes.Count; i++) {
            if (Attributes[i] is StringScriptVariable v) { values.Add(v.ValueString); }
        }
        return values;
    }

    internal DoItFeedback? ValueBoolSet(int varno, bool value) {
        if (varno < 0 || varno >= Attributes.Count) { return DoItFeedback.WertKonnteNichtGesetztWerden(varno); }

        if (Attributes[varno] is BoolScriptVariable vs) {
            vs.ValueBool = value;
            return null;
        }
        return DoItFeedback.WertKonnteNichtGesetztWerden(varno);
    }

    internal DoItFeedback? ValueNumSet(int varno, double value) {
        if (varno < 0 || varno >= Attributes.Count) { return DoItFeedback.WertKonnteNichtGesetztWerden(varno); }

        if (Attributes[varno] is DoubleScriptVariable vs) {
            vs.ValueNum = value;
            return null;
        }
        return DoItFeedback.WertKonnteNichtGesetztWerden(varno);
    }

    internal DoItFeedback? ValueStringSet(int varno, string value) {
        if (varno < 0 || varno >= Attributes.Count) { return DoItFeedback.WertKonnteNichtGesetztWerden(varno); }

        if (Attributes[varno] is StringScriptVariable vs) {
            vs.ValueString = value;
            return null;
        }
        return DoItFeedback.WertKonnteNichtGesetztWerden(varno);
    }

    #endregion
}