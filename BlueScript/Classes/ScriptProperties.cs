// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

namespace BlueScript.Classes;

public class ScriptProperties {

    #region Fields

    private readonly ScriptProperties _messWurzel;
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
        DebugOutput = scriptProperties.DebugOutput;
        _messWurzel = scriptProperties._messWurzel;
    }

    #endregion

    #region Properties

    public object? AdditionalInfo { get; }
    public IEnumerable<ScriptCommand> AllowedMethods { get; }
    public string Chain { get; } = string.Empty;

    /// <summary>
    /// DebugPrint-Ausgaben der gesamten Skript-Ausführung inkl. aller Unter-Skripte (gemeinsame Liste).
    /// </summary>
    public List<string> DebugOutput { get; } = [];

    public string MainInfo { get; } = string.Empty;

    public Dictionary<string, List<ScriptCommand>> MethodLookup => field ??= BuildScriptCommandLookup();

    public List<string> MethodsWithReturnSearch => field ??= BuildMethodsWithReturnSearch();

    public bool ProduktivPhase { get; }

    /// <summary>
    /// Diese Attriute muss das nachfolgende Script mindestens erfüllen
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

    private List<string> BuildMethodsWithReturnSearch() {
        List<string> list = [];
        foreach (var m in AllowedMethods) {
            if (!string.IsNullOrEmpty(m.Returns)) {
                list.Add(m.Command + m.StartSequence);
            }
        }
        return list;
    }

    private Dictionary<string, List<ScriptCommand>> BuildScriptCommandLookup() {
        var lookup = new Dictionary<string, List<ScriptCommand>>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in AllowedMethods) {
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