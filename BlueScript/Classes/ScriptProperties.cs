// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.Collections.Immutable;

namespace BlueScript.Classes;

public class ScriptProperties {

    #region Fields

    private readonly ScriptProperties _messWurzel;
    private readonly ScriptProperties? _sameMethods;
    private bool? _hasReturnWithoutParentheses;
    private IReadOnlyCollection<ScriptVariable>? _varTypes;
    private List<ScriptVariable>? _sortedVarTypes;
    private int _invalidierteZeilen;

    #endregion

    #region Constructors

    public ScriptProperties(string scriptname, IEnumerable<ScriptCommand> allowedMethods, bool produktivphase, List<string> scriptAttributes, object? additionalInfo, string chain, string mainInfo) {
        ScriptName = scriptname;
        AllowedMethods = allowedMethods;
        ProduktivPhase = produktivphase;
        ScriptAttributes = scriptAttributes;
        AdditionalInfo = additionalInfo;
        Stufe = 0;
        Chain = chain;
        MainInfo = mainInfo;
        _messWurzel = this;
    }

    public ScriptProperties(ScriptProperties scriptProperties, IEnumerable<ScriptCommand> allowedMethods, int stufe, string chain) : this(scriptProperties.ScriptName, allowedMethods, scriptProperties.ProduktivPhase, scriptProperties.ScriptAttributes, scriptProperties.AdditionalInfo, chain, scriptProperties.MainInfo) {
        Stufe = stufe;
        _messWurzel = scriptProperties._messWurzel;
        if (ReferenceEquals(allowedMethods, scriptProperties.AllowedMethods)) {
            _sameMethods = scriptProperties._sameMethods ?? scriptProperties;
        }
    }

    #endregion

    #region Properties

    public object? AdditionalInfo { get; }
    public IEnumerable<ScriptCommand> AllowedMethods { get; }
    public string Chain { get; } = string.Empty;

    /// <summary>
    /// DebugPrint-Ausgaben der gesamten Skript-Ausführung inkl. aller Unter-Skripte (gemeinsame Liste).
    /// </summary>
    public List<string> DebugOutput => field ??= _messWurzel == this ? [] : _messWurzel.DebugOutput;

    public string MainInfo { get; } = string.Empty;

    public IEnumerable<ScriptCommand> LoopMethods {
        get {
            if (_sameMethods is not null) { return _sameMethods.LoopMethods; }
            if (field is not null) { return field; }
            if (MethodLookup.TryGetValue("break", out var commands) && commands.Exists(IsBreak)) { return field = AllowedMethods; }
            return field = ImmutableArray.CreateRange(AllowedMethods).Add(BreakScriptCommand.Method);
        }
    }

    public Dictionary<string, List<ScriptCommand>> MethodLookup => field ??= _sameMethods?.MethodLookup ??
        (AllowedMethods is IReadOnlyCollection<ScriptCommand> all && (all is ImmutableArray<ScriptCommand> || ReferenceEquals(all, ScriptCommand.AllMethods.Instances))
            ? ScriptCommand.CommandLookups.GetValue(all, BuildScriptCommandLookup)
            : BuildScriptCommandLookup(AllowedMethods));

    internal List<ScriptCommand> EmptyStartMethods {
        get {
            if (_sameMethods is not null) { return _sameMethods.EmptyStartMethods; }
            if (field is not null) { return field; }

            List<ScriptCommand> list = [];
            foreach (var m in AllowedMethods) {
                if (m.StartSequence.Length == 0) { list.Add(m); }
            }
            return field = list;
        }
    }

    internal List<ScriptVariable> SortedVarTypes {
        get {
            var instances = ScriptVariable.VarTypes.Instances;
            if (_messWurzel._sortedVarTypes is { } sorted && ReferenceEquals(instances, _messWurzel._varTypes)) { return sorted; }

            // Neue Assemblies können die verfügbaren Variablentypen ändern.
            List<ScriptVariable> types = [.. instances];
            types.Sort();
            _messWurzel._varTypes = instances;
            return _messWurzel._sortedVarTypes = types;
        }
    }

    public List<string> MethodsWithReturnSearch => field ??= _sameMethods?.MethodsWithReturnSearch ?? BuildMethodsWithReturnSearch();

    internal bool HasReturnWithoutParentheses {
        get {
            if (_sameMethods is not null) { return _sameMethods.HasReturnWithoutParentheses; }
            if (_hasReturnWithoutParentheses is { } known) { return known; }
            foreach (var method in AllowedMethods) {
                if (method.Returns.Length > 0 && !method.StartSequence.Contains('(')) {
                    _hasReturnWithoutParentheses = true;
                    return true;
                }
            }
            _hasReturnWithoutParentheses = false;
            return false;
        }
    }

    public bool ProduktivPhase { get; }

    /// <summary>
    /// Mindestattribute für das nachfolgende Skript.
    /// </summary>
    public List<string> ScriptAttributes { get; }

    public string ScriptName { get; }
    public int Stufe { get; }

    /// <summary>
    /// Zeilen, die dieser Skript-Lauf neu erstellt bzw. invalidiert hat;
    /// gemeinsamer Zähler inkl. aller Unter-Skripte.
    /// </summary>
    public int InvalidierteZeilen => _messWurzel._invalidierteZeilen;

    #endregion

    #region Methods

    /// <summary>
    /// Meldet eine erstellte oder invalidierte Zeile für die Lauf-Messung.
    /// </summary>
    public void ZeileInvalidiert() => _messWurzel._invalidierteZeilen++;

    private static bool IsBreak(ScriptCommand command) => command is BreakScriptCommand;

    private List<string> BuildMethodsWithReturnSearch() {
        _ = AllowedMethods.TryGetNonEnumeratedCount(out var count);
        var list = new List<string>(count);
        foreach (var m in AllowedMethods) {
            if (!string.IsNullOrEmpty(m.Returns)) {
                list.Add(m.CommandStart);
            }
        }
        return list;
    }

    internal static Dictionary<string, List<ScriptCommand>> BuildScriptCommandLookup(IEnumerable<ScriptCommand> methods) {
        _ = methods.TryGetNonEnumeratedCount(out var count);
        var lookup = new Dictionary<string, List<ScriptCommand>>(count, StringComparer.OrdinalIgnoreCase);
        foreach (var m in methods) {
            if (!lookup.TryGetValue(m.Command, out var list)) {
                list = [];
                lookup[m.Command] = list;
            }
            list.Add(m);
        }
        return lookup;
    }

    #endregion
}
