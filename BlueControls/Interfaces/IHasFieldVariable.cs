// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.PadItems.Abstract;
using BlueScript.Classes;
using BlueScript.ScriptVariables;
using System.Windows.Forms;

namespace BlueControls.Interfaces;

/// <summary>
/// Steuerelemente, die Formularwerte für Skripte bereitstellen.
/// </summary>
public interface IHasFieldVariable {

    #region Properties

    string FieldName { get; }

    string? FieldValue => null;

    #endregion

    #region Methods

    ScriptVariable? GetFieldVariable();

    void SetValueFromVariable(ScriptVariable v);

    #endregion
}

public static class IHasFieldVariableExtension {

    #region Methods

    internal static VariableCollection CreateVariables(string? mode) {
        var vars = new VariableCollection();
        vars.Add(new StringScriptVariable("Application", Develop.AppName(), true, "Der Name der App, die gerade geöffnet ist."), ChangeFlags.None);
        vars.Add(new StringScriptVariable("User", UserName, true, "ACHTUNG: Keinesfalls dürfen benutzerabhängig Werte verändert werden."), ChangeFlags.None);
        vars.Add(new StringScriptVariable("Usergroup", UserGroup, true, "ACHTUNG: Keinesfalls dürfen gruppenabhängig Werte verändert werden."), ChangeFlags.None);
        if (mode is not null) {
            vars.Add(new StringScriptVariable("Mode", mode, true, "In welchem Modus die Formulare angezeigt werden."), ChangeFlags.None);
        }
        vars.Add(new RowScriptVariable("RowEmpty", null, true, "Dummy Zeile ohne Inhalt"), ChangeFlags.None);
        return vars;
    }

    /// <summary>
    /// Ermittelt die Feldvariablen des Containers und seiner Steuerelemente.
    /// </summary>
    public static List<IHasFieldVariable>? GetFieldSources(Control control) {
        if (control.Parent is not { IsDisposed: false, Disposing: false } parent) { return null; }

        var fieldSources = new List<IHasFieldVariable>();
        if (parent is IHasFieldVariable hfvp) { fieldSources.Add(hfvp); }
        foreach (Control child in parent.Controls) {
            if (child is IHasFieldVariable hfv && !child.IsDisposed && !child.Disposing) { fieldSources.Add(hfv); }
        }
        return fieldSources;
    }

    public static List<IHasFieldVariable>? GetFieldSources(PadItem item) {
        List<IHasFieldVariable>? fieldSources = null;
        if (item.ParentPage is CollectionPadItem { IsDisposed: false } icpi) {
            fieldSources = [];
            foreach (var thisCon in icpi) {
                if (thisCon is IHasFieldVariable hfv) { fieldSources.Add(hfv); }
            }
        }
        return fieldSources;
    }

    internal static ScriptEndedFeedback ExecuteScript(this IEnumerable<IHasFieldVariable>? fieldSources, VariableCollection vars, string scripttext, string name, bool produktiv, RowItem? row) {
        if (fieldSources is not null) {
            foreach (var hfv in fieldSources) {
                if (hfv.GetFieldVariable() is { } v && vars.Add(v, ChangeFlags.None).IsFailed) {
                    return new ScriptEndedFeedback("Feldname nicht eindeutig: " + v.KeyName, false, true, name);
                }
            }
        }

        var normalized = Script.NormalizedText(scripttext);
        if (normalized.IsFailed) { return new ScriptEndedFeedback(normalized.FailedReason, false, true, "Main"); }
        var scp = new ScriptProperties(name, ScriptCommand.AllMethods.Instances, produktiv, [], row, name, name + " in Formular");
        return Script.Parse(vars, scp, normalized.Value as string ?? string.Empty, 0, "Main", null);
    }

    internal static List<(IHasFieldVariable Field, string Name, string Value)> GetFieldStartValues(List<IHasFieldVariable>? fieldSources) {
        List<(IHasFieldVariable, string, string)> result = [];
        if (fieldSources is null) { return result; }
        foreach (var field in fieldSources) {
            if (field.FieldName is { Length: > 0 } name && field.FieldValue is { } value) {
                result.Add((field, name, value));
            }
        }
        return result;
    }

    internal static string WriteBackFieldSources(List<(IHasFieldVariable Field, string Name, string Value)> startValues, VariableCollection vars, Control parent, bool apply) {
        foreach (var (field, name, value) in startValues) {
            if (vars.GetByKey(name) is not { ReadOnly: false, ValueAssigned: true } v || v.ValueForCell == value) { continue; }
            if (field is not Control { IsDisposed: false, Disposing: false } control || control.Parent != parent ||
                field.FieldName != name || field.FieldValue != value) {
                return $"Das Feld '{name}' wurde während des Skriptes geändert.";
            }
            if (apply) { field.SetValueFromVariable(v); }
        }
        return string.Empty;
    }

    #endregion
}