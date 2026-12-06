// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.IO;
using System.Text.RegularExpressions;

namespace BlueScript.ScriptVariables;

public abstract class ScriptVariable : ParseableItem, IComparable, IParseable, IHasKeyName, IJsonParseable, IFragmentStoreable {

    #region Enums

    /// <summary>
    /// Empfänger-Typen der Variablen im binären Fragment-Format (Blatt-Werte unterhalb
    /// des SubVariable-Pfades).
    /// </summary>
    public enum VariableFragmentType : byte {

        /// <summary>
        /// ClassId des Variablen-Typs (z. B. "String"); der Writer schreibt diesen
        /// Satz immer zuerst, damit der Empfänger den konkreten Typ kennt.
        /// </summary>
        Type = 1,

        Value = 2,

        Comment = 3,

        ReadOnly = 4,

        /// <summary>
        /// KeyName der Variablen; die Listen-Empfänger (z. B. VariableCollection)
        /// erzeugen die Instanz über den Type-Satz und lesen den Schlüssel hier.
        /// </summary>
        KeyName = 5
    }

    #endregion

    #region Fields

    public static readonly AssemblyAwareCache<ScriptVariable> VarTypes = new();

    private static readonly ConcurrentCache<Type, ScriptVariable> _instanceCache = new(30);

    private static HashSet<string>? _commandNames;

    private static long _dummyCount;
    private string _comment = string.Empty;

    #endregion

    #region Constructors

    protected ScriptVariable(string name, bool ronly, string comment) : base() {
        if (string.IsNullOrEmpty(name)) { name = GetUniqueKey(); }

        KeyName = name;

        ReadOnly = ronly;
        Comment = comment;
    }

    #endregion

    #region Properties

    public static string Any_Plain => "any";
    public abstract int CheckOrder { get; }

    public string Comment {
        get => _comment;
        set {
            if (_comment == value) { return; }
            _comment = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, VariableFragmentType.Comment, value, "Property intern geändert"));
        }
    }

    public string CompareKey => CheckOrder.ToString3() + "|" + KeyName.ToUpperInvariant();
    public abstract bool GetFromStringPossible { get; }

    /// <summary>
    /// Beispiel im Skript-Format, wie eine Variable dieses Typs erstellt wird.
    /// Leer, wenn der Typ nicht direkt im Skript erstellt werden kann.
    /// </summary>
    public virtual string InitializationSample => string.Empty;

    public abstract bool IsNullOrEmpty { get; }

    public string KeyName {
        get;
        set {
            value = value.ToUpperInvariant();
            if (field == value) { return; }
            field = value;

            if (DiagProbeAktiv && field is "FF_VAR2" or "FF_SV1" or "FF_SV2") { Develop.Diagnose("VarInstanz", $"'{field}' Instanz erzeugt/geändert. Stack: {Develop.DiagStack()}"); }
        }
    }

    public virtual string ReadableText => "Objekt: " + MyClassId;

    /// <summary>
    /// Schreibschutz der Variablen; jeder Wechsel wird als Fragment-Blatt gemeldet.
    /// </summary>
    public bool ReadOnly {
        get;
        set {
            if (field == value) { return; }

            if (DiagProbeAktiv && KeyName is "FF_VAR2" or "FF_SV1" or "FF_SV2") { Develop.Diagnose("ReadOnlySet", $"'{KeyName}' {field}→{value}, Instanz={GetHashCode()}. Stack: {Develop.DiagStack()}"); }

            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, VariableFragmentType.ReadOnly, value, "Property intern geändert"));
        }
    }

    /// <summary>
    /// Schaltet die Diagnose-Ausgabe der ReadOnly-Rücksetzung (nur für Fehlersuchen).
    /// </summary>
    public static bool DiagProbeAktiv { get; set; }

    /// <summary>
    /// Wichtig für Boolsche Vergleiche
    /// </summary>
    public abstract bool ToStringPossible { get; }

    /// <summary>
    /// Liefert den Zellwert für die Anzeige (z. B. im Variablen-Editor) bzw.
    /// übernimmt einen Zelltext. Das Format ist bei Get und Set identisch.
    /// Basistypen ohne bearbeitbaren Inhalt (z. B. Bitmap) ignorieren den Set-Aufruf.
    /// </summary>
    public virtual string ValueForCell {
        get {
            Develop.DebugPrint_RoutineMussUeberschriebenWerden(true);
            return MyClassId;
        }

        set => Develop.DebugError("Unbekannter Typ");
    }

    /// <summary>
    /// Wichtig für Boolsche Vergleiche
    /// </summary>
    public virtual string ValueForReplace {
        get {
            if (ToStringPossible) { Develop.DebugPrint_RoutineMussUeberschriebenWerden(true); }

            return "\"" + MyClassId + ";" + KeyName + "\"";
        }
        set {
            if (!TryParseValue(value, out var result)) {
                Develop.DebugError($"Variablenfehler({MyClassId}): {value}");
            }
            SetValue(result);
            OnFragmentChanged(new FragmentChangedEventArgs(this, VariableFragmentType.Value, value, "Property intern geändert"));
        }
    }

    #endregion

    #region Methods

    public static string DummyName() {
        if (_dummyCount >= long.MaxValue) { _dummyCount = 0; }
        _dummyCount++;
        return "DUMMY" + _dummyCount;
    }

    public static bool IsValidName(string v) {
        v = v.ToLowerInvariant();
        var vo = v;
        v = v.ReduceToChars(AllowedCharsVariableName);
        if (v != vo || string.IsNullOrEmpty(v)) { return false; }

        _commandNames ??= new HashSet<string>(ScriptCommand.AllMethods.Instances.Select(m => m.Command), StringComparer.OrdinalIgnoreCase);
        return !_commandNames.Contains(v);
    }

    public static bool TryParseValue<T>(string txt, out object? result) where T : ScriptVariable, new() {
        if (!_instanceCache.TryGetValue(typeof(T), out var instance)) {
            instance = new T();
            _instanceCache.TryAdd(typeof(T), instance);
        }
        return instance.TryParseValue(txt, out result);
    }

    public int CompareTo(object? obj) {
        if (obj is ScriptVariable v) {
            return string.Compare(CompareKey, v.CompareKey, StringComparison.Ordinal);
        }

        Develop.DebugError("Falscher Objecttyp!");
        return 0;
    }

    public abstract void DisposeContent();

    /// <summary>
    /// Liefert das Element an der angegebenen Position, z.B. bei Listen.
    /// </summary>
    public virtual DoItFeedback GetValueByIndex(ScriptVariable index) => new("Der Variablen-Typ '" + MyClassId + "' unterstützt keinen Index-Zugriff.", true);

    public abstract string GetValueFrom(ScriptVariable variable);

    public override List<string> ParseableItems() {
        if (!ToStringPossible) { return []; }

        List<string> result = [.. base.ParseableItems()];

        result.ParseableAdd("Key", KeyName);
        result.ParseableAdd("Value", ValueForReplace);
        result.ParseableAdd("Comment", Comment);
        result.ParseableAdd("ReadOnly", ReadOnly);
        return result;
    }

    /// <summary>
    /// JSON-Pendant zu ParseableItems. Schreibt die gemeinsamen
    /// Metadaten aller Variablen (Typ, Schlüssel, Kommentar, Schreibschutz).
    /// Subklassen überschreiben diese Methode, rufen <c>base.ParseableJson()</c>
    /// auf und ergänzen ihren Wert.
    /// </summary>
    public virtual JsonObject ParseableJson() {
        var json = new JsonObject();
        json.Set("type", MyClassId);
        json.Set("key", KeyName);
        json.Set("comment", Comment);
        json.Set("readonly", ReadOnly);
        // Objekt-Werte (z. B. Tabellen-Referenzen) haben keine eigene JSON-Darstellung
        // und laufen wie im Textformat über den Replace-Wert.
        if (ToStringPossible) { json.Set("replacevalue", ValueForReplace); }
        return json;
    }

    public virtual void ParseFinishedJson() { }

    /// <summary>
    /// JSON-Pendant zu ParseThis. Liest die gemeinsamen Metadaten.
    /// Subklassen überschreiben diese Methode, lesen ihren eigenen Wert aus
    /// <paramref name="json" /> und rufen am Ende <c>base.ParseJson(json)</c> auf.
    /// Nicht vorhandene Keys werden übersprungen, sodass auch Partial-Updates funktionieren.
    /// </summary>
    public virtual void ParseJson(JsonObject json) {
        BeginInit();
        try {
            KeyName = json.GetString("key", KeyName);
            Comment = json.GetString("comment", Comment);
            ReadOnly = json.GetBool("readonly", ReadOnly);
            if (json.GetString("replacevalue", string.Empty) is { Length: > 0 } replaceValue) { ValueForReplace = replaceValue; }
        } finally {
            EndInit();
        }
    }

    public override bool ParseThis(string key, string value) {
        switch (key) {
            case "key":
            case "name":
            case "keyname":
                KeyName = value.FromNonCritical().ToUpperInvariant();
                return true;

            case "classid":
            case "type":
                return value.ToNonCritical() == MyClassId;

            case "value":
                ValueForReplace = value.FromNonCritical();
                return true;

            case "comment":
                _comment = value.FromNonCritical();
                return true;

            case "readonly":
                ReadOnly = value.FromPlusMinus();
                return true;

            case "system": // Todo: Entfernen 21.12.2023
                //SystemVariable = value.FromPlusMinus();
                return true;
        }

        return false;
    }

    public string ReplaceInText(string txt) => txt.Contains($"~{KeyName}~", StringComparison.OrdinalIgnoreCase)
                ? txt.Replace($"~{KeyName}~", ReadableText, RegexOptions.IgnoreCase)
                : txt;

    public string Schreibgschützt() => $"Variable '{KeyName}' ist schreibgeschützt.";

    /// <summary>
    /// Setzt das Element an der angegebenen Position, z.B. bei Listen.
    /// Liefert bei Erfolg eine leere Zeichenfolge, sonst die Fehlermeldung.
    /// </summary>
    public virtual string SetValueByIndex(ScriptVariable index, ScriptVariable value) => "Der Variablen-Typ '" + MyClassId + "' unterstützt keinen Index-Zugriff.";

    public override string ToString() => $"({MyClassId}){KeyName}";

    public bool TryParse(string txt, out ScriptVariable? succesVar) {
        if (!TryParseValue(txt, out var result)) {
            succesVar = null;
            return false;
        }

        // Neue Instanz des gleichen Typs mit NewByTypeName erstellen
        var newVar = NewByTypeName<ScriptVariable>(MyClassId);
        if (newVar is null) {
            succesVar = null;
            return false;
        }

        // Den Wert setzen
        newVar.SetValue(result);
        succesVar = newVar;

        return true;
    }

    public string VerschiedeneTypen(ScriptVariable var2) => $"Variable '{KeyName}' ist nicht der erwartete Typ {var2.MyClassId}, sondern {MyClassId}";

    /// <summary>
    /// Wird nur für Parse operationen gebraucht. Z.B. beim Laden von aus dem Dateisystem
    /// </summary>
    /// <param name="x"></param>
    protected abstract void SetValue(object? x);

    protected abstract bool TryParseValue(string txt, out object? result);

    #endregion

    #region IFragmentStoreable

    /// <summary>
    /// Stabiler Typ-Bezeichner: die ClassId (z. B. „str“), damit ItemAdd-Köpfe
    /// und Journal-Blätter per NewByTypeName auflösbar sind.
    /// </summary>
    public string TypeName => MyClassId;

    /// <summary>
    /// Bubbling-Event für Fragment-Änderungen (Pendant zu PropertyChanged).
    /// </summary>
    public event EventHandler<FragmentChangedEventArgs>? FragmentChanged;

    /// <summary>
    /// Schreibt den Variablen-Block: Type (prüft den konkreten Typ gegen den
    /// ItemAdd-Kopf), KeyName, Wert, Kommentar und Schreibschutz.
    /// </summary>
    public bool SerializeCore(Stream stream, int depth) {
        var allok = true;

        if (ToStringPossible) {
            if (DiagProbeAktiv && KeyName is "FF_VAR2" or "FF_SV1" or "FF_SV2") { Develop.Diagnose("VarSerialize", $"'{KeyName}' wird geschrieben, ReadOnly={ReadOnly}, Instanz={GetHashCode()}. Stack: {Develop.DiagStack()}"); }

            allok &= FragmentRecord.Append(stream, depth, VariableFragmentType.Type, MyClassId);
            allok &= FragmentRecord.Append(stream, depth, VariableFragmentType.KeyName, KeyName);
            allok &= FragmentRecord.Append(stream, depth, VariableFragmentType.Value, ValueForReplace);
            allok &= FragmentRecord.Append(stream, depth, VariableFragmentType.Comment, Comment);
            allok &= FragmentRecord.Append(stream, depth, VariableFragmentType.ReadOnly, ReadOnly);
        }

        return allok;
    }

    /// <summary>
    /// Verständlicher Name eines Empfänger-Typs im eigenen Zahlraum; unbekannte
    /// Werte liefern die Zahl.
    /// </summary>
    public static string GetNameOf(ReadOnlySpan<FragmentRecord> path) => ((VariableFragmentType)path[^1].LeafType).ToString();

    /// <summary>
    /// Verarbeitet den Variablen-Block: Type, KeyName, Wert, Kommentar und
    /// Schreibschutz.
    /// </summary>
    public bool DeserializeThis(Stream stream, FragmentRecord record) {
        switch ((VariableFragmentType)record.LeafType) {
            case VariableFragmentType.Type:
                // Der Typ ist beim Erzeugen der Instanz bereits festgelegt
                if (record.StringContent != MyClassId) { return false; }
                break;

            case VariableFragmentType.KeyName:
                KeyName = record.StringContent;
                break;

            case VariableFragmentType.Value:
                if (!ToStringPossible) { return false; }
                ValueForReplace = record.StringContent;
                break;

            case VariableFragmentType.Comment:
                Comment = record.StringContent;
                break;

            case VariableFragmentType.ReadOnly:
                ReadOnly = record.BoolContent;
                break;

            default:
                // Unbekannter Blatt-Typ — Satz überspringen
                break;
        }

        return true;
    }

    /// <summary>
    /// Übernimmt Wert, Kommentar und Schreibschutz typsicher aus der Quelle; die
    /// Property-Setter melden die Änderungen selbst. Der Schlüssel bleibt unverändert,
    /// da er die Identität der Variablen trägt.
    /// </summary>
    public virtual string Update(IFragmentStoreable source, string comment) {
        if (source is not ScriptVariable sourceVariable) { return "Quelltyp ungültig"; }
        if (sourceVariable.MyClassId != MyClassId) { return VerschiedeneTypen(sourceVariable); }

        // Der Schreibschutz wird für die Übernahme gelöst; der Endstand übernimmt
        // ihn aus der Quelle — der alte Stand des Ziels wäre bei einer neu
        // erzeugten Instanz stets false und würde den Schutz verschlucken.
        var oldValue = ValueForReplace;
        ReadOnly = false;
        var error = GetValueFrom(sourceVariable);
        Comment = sourceVariable.Comment;
        ReadOnly = sourceVariable.ReadOnly;

        // Nur tatsächliche Änderungen melden: Automatische Rückläufe (Skript-Writeback)
        // laufen häufig mit unverändertem Stand — ein Feuer bei jedem Lauf würde das
        // Journal und damit die Laufwerkszugriffe fluten.
        if (error is not { Length: > 0 } && ToStringPossible && !string.Equals(oldValue, ValueForReplace, StringComparison.Ordinal)) {
            OnFragmentChanged(new FragmentChangedEventArgs(this, VariableFragmentType.Value, ValueForReplace, "Änderung über Skript"));
        }

        return error;
    }

    /// <summary>
    /// Löst das FragmentChanged-Event mit den fertigen Argumenten aus (Pendant zu PropertyChanged).
    /// </summary>
    public void OnFragmentChanged(FragmentChangedEventArgs e) {
        if (IsEventsSuppressed) { return; }

        FragmentChanged?.Invoke(this, e);
    }

    #endregion
}