// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueScript.Classes;
using System.Collections.ObjectModel;

namespace BlueScript.ScriptCommands;

/// <summary>
/// Erstellt einen Filter, der für andere Befehle (z.B. LookupFilter) verwendet werden kann.
/// Aktuell werden die FilterTypen 'is', 'isnot', 'instr', 'startswith', 'between', 'greater' und 'less' unterstützt.
/// Bei diesem Filter wird die Groß/Kleinschreibung ignoriert.
/// Bei Between müssen die Werte so Angegeben werden: 50|100
/// Greater und less vergleichen Zahl, Uhrzeit und Datum; der Typ wird automatisch erkannt (Uhrzeit = '8:15').
/// </summary>
public class FilterScriptCommand : TableGenericScriptCommand {

    #region Properties

    public override List<List<string>> Args => [[TableScriptVariable.ClassId], [StringScriptVariable.ClassId], [StringScriptVariable.ClassId], [StringScriptVariable.ClassId]];
    public override string Command => "filter";

    public override List<string> Constants => ["IS", "ISNOT", "INSTR", "STARTSWITH", "BETWEEN", "GREATER", "LESS"];

    public override LastArgMinCountTypeScriptCommand LastArgMinCount => LastArgMinCountTypeScriptCommand.MinOnce;
    public override bool MustUseReturnValue => true;
    public override string Returns => FilterScriptVariable.ClassId;
    public override string Syntax => "Filter(Table, Spalte, Filtertyp, Wert)";

    #endregion

    #region Methods

    public static (FilterCollection? allFi, string failedReason, bool needsScriptFix) ObjectToFilter(IReadOnlyList<ScriptVariable> attributes, int ab, Table? sourcetable, string user, bool must) {
        if (ab >= attributes.Count) {
            if (!must) { return (null, string.Empty, false); }
            return (null, "Fehler bei der Filtererstellung.", true);
        }

        var allFi = new List<FilterItem>(attributes.Count - ab);

        for (var z = ab; z < attributes.Count; z++) {
            if (attributes[z] is not FilterScriptVariable fi) { return (null, $"Attribut {z + 1} ist kein Filter.", true); }

            if (fi.ValueFilterItem is not { } fii) { return (null, $"Attribut {z + 1} enthält keinen Filter.", true); }

            if (fii.Column?.Table is { IsDisposed: false } tb) {
                fii.Column.AddSystemInfo("Value Used in Script-Filter", sourcetable ?? tb, user);

                if (tb.IsDisposed) { return (null, "Tabellenfehler!", false); }

                //if (tb != sourcetable && !tb.AreScriptsExecutable()) { return (null, $"In der Tabelle '{tb.Caption}' sind die Skripte defekt", false); }
            }

            if (fii.ErrorReason() is { Length: > 0 } error) { return (null, $"Der Filter des Attributes {z + 1} ist fehlerhaft: {error}", true); }

            if (z > ab) {
                if (fii.Table != allFi[0].Table) { return (null, "Filter über verschiedene Tabellen wird nicht unterstützt.", true); }
            }

            // Eigene Instanz: Das Verwerfen der temporären FilterCollection darf die Variable nicht treffen.
            allFi.Add(new FilterItem(null, fii));
        }

        var f = new FilterCollection(allFi[0].Table, "method_filter");
        foreach (var fi in allFi) {
            var added = f.Add(fi, ChangeFlags.None);
            if (added.IsFailed) {
                f.Dispose();
                return (null, added.FailedReason, false);
            }
        }

        if (f.ErrorReason() is { Length: > 0 } reason) {
            f.Dispose();
            return (null, reason, true);
        }

        return (f, string.Empty, false);
    }

    internal static (ReadOnlyCollection<RowItem> Rows, Table? Table, DoItFeedback? Error) FilterRows(SplittedAttributesFeedback attvar, int ab, ScriptProperties scp) {
        var (allFi, failedReason, needsScriptFix) = ObjectToFilter(attvar.Attributes, ab, MyTable(scp), scp.ScriptName, true);
        if (allFi is null) { return (ReadOnlyCollection<RowItem>.Empty, null, new DoItFeedback($"Filter-Fehler: {failedReason}", needsScriptFix)); }

        using (allFi) {
            var load = allFi.EnsureRowsCalculated(false, out var rows);
            if (load.IsFailed) { return (rows, null, new DoItFeedback($"Filter-Fehler: {load.FailedReason}", false)); }
            return (rows, allFi.Table, null);
        }
    }

    public static FilterType StringToFilterType(string type) {
        switch (type.ToLowerInvariant()) {
            case "is":
                return FilterType.Istgleich_GroßKleinEgal;

            case "isnot":
                return FilterType.Ungleich_MultiRowIgnorieren_GroßKleinEgal;

            case "instr":
                return FilterType.Instr_GroßKleinEgal;

            case "startswith":
                return FilterType.BeginntMit_GroßKleinEgal;

            case "between":
                return FilterType.Between;

            case "greater":
                return FilterType.GrößerAls;

            case "less":
                return FilterType.KleinerAls;

            default:
                return FilterType.AlwaysFalse;
        }
    }

    public override DoItFeedback DoIt(VariableCollection varCol, SplittedAttributesFeedback attvar, ScriptProperties scp) {
        if (attvar.Attributes[0] is not TableScriptVariable vtb || vtb.ValueTable is not { IsDisposed: false } tb) { return new DoItFeedback("Tabelle nicht vorhanden", true); }

        //if (tb != myDb && !tb.AreScriptsExecutable()) { return new DoItFeedback($"In der Tabelle '{attvar.ValueStringGet(0)}' sind die Skripte defekt", false); }

        #region Spalte ermitteln

        var filterColumn = tb.Column[attvar.ValueStringGet(1)];
        if (filterColumn is null) { return new DoItFeedback($"Spalte '{attvar.ValueStringGet(1)}' in Tabelle '{tb.Caption}' nicht gefunden", true); }

        #endregion

        #region Typ ermitteln

        var filtertype = StringToFilterType(attvar.ValueStringGet(2));

        if (filtertype == FilterType.AlwaysFalse) {
            return new DoItFeedback("Filtertype unbekannt: " + attvar.ValueStringGet(2), true);
        }

        #endregion

        var fii = new FilterItem(filterColumn, filtertype, attvar.ValueStringGet(3));

        if (!fii.IsOk()) {
            return new DoItFeedback("Filter konnte nicht erstellt werden: '" + fii.ErrorReason() + "'", true);
        }

        filterColumn.AddSystemInfo("Filter in Script", tb, scp.ScriptName);

        return new DoItFeedback(new FilterScriptVariable(fii));
    }

    #endregion
}
