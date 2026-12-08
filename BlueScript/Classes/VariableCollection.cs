// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.IO;

namespace BlueScript.ScriptVariables;

public class VariableCollection : KeyedItemCollection<ScriptVariable>, IEditable, IParseable {

    #region Fields

    private List<string>? _cachedStringableNames;

    #endregion

    #region Constructors

    public VariableCollection() { }

    /// <summary>
    /// Erstellt eine Sammlung mit den gegebenen Variablen.
    /// </summary>
    public VariableCollection(List<ScriptVariable> v) : base(v) { }

    #endregion

    #region Properties

    public string CaptionForEditor => "Variablen";

    #endregion

    #region Methods

    /// <summary>
    /// Erstellt eine neue Collection, die alle Variablen aus ExistingVars enthält.
    /// Überschreibt die Werte in den existingVars mit den Werten aus newValues. Die Werte aus NewValues können dabei einen besonderen Prefix haben.
    /// Beispiel: ExistingVars die Variable Test
    /// NewValues behinhaltet XX_Test.
    /// mit dem Prefix XX_ wird der Wert aus XX_Test nach Test geschrieben.
    /// </summary>
    /// <param name="existingVars"></param>
    /// <param name="newValues"></param>
    /// <param name="newValsPrefix"></param>
    /// <returns></returns>
    public static VariableCollection Combine(VariableCollection existingVars, VariableCollection newValues, string newValsPrefix) {
        var vaa = existingVars.ToList();

        foreach (var thisvar in vaa) {
            var v = newValues.GetByKey(newValsPrefix + thisvar.KeyName);
            if (v is null) { continue; }

            // Schutz für die Übernahme kurzzeitig lösen; die ReadOnly-Toggles
            // laufen unterdrückt — nur eine echte Wert-Änderung feuert selbst.
            thisvar.EventSuppressor.Suppress();
            try {
                thisvar.ReadOnly = false;
            } finally {
                _ = thisvar.EventSuppressor.Resume();
            }

            var error = thisvar.GetValueFrom(v);

            thisvar.EventSuppressor.Suppress();
            try {
                thisvar.ReadOnly = true;
            } finally {
                _ = thisvar.EventSuppressor.Resume();
            }

            if (error is { Length: > 0 }) { Develop.DebugPrint(error); }
        }

        return [.. vaa];
    }

    public static List<ScriptVariable> ParseVariable(string toParse, bool setReadOnly) {
        List<ScriptVariable> result = [];

        foreach (var t in toParse.SplitAndCutByCr()) {
            if (ParseableItem.NewByParsing<ScriptVariable>(t) is not { } l) { continue; }

            if (setReadOnly) {
                l.ReadOnly = true;
            }

            result.Add(l);
        }

        result.Sort();
        return result;
    }

    /// <summary>
    /// Invalidiert den Namens-Cache vor der Journal-Meldung, damit die Pflege auch
    /// im Suppress-Modus läuft; Verdrahtung und Journal-Meldung macht die Basis.
    /// </summary>
    public override void OnFragmentChanged(FragmentChangedEventArgs e) {
        _cachedStringableNames = null;
        base.OnFragmentChanged(e);
    }
    //    foreach (var thisvar in vaa) {
    //        var v = newVars.Get(newVarsPrefix + thisvar.KeyName);
    public List<string> AllStringableNames() {
        // Used: Hot-Loop in ScriptCommand.ReplaceVariable. Gibt die gecachte Liste direkt zurück,
        // da der einzige Aufrufer (NextText) nur liest. Add/Remove/Set invalidieren den Cache.
        if (_cachedStringableNames is not null) { return _cachedStringableNames; }

        _cachedStringableNames = Items()
            .Where(thisvar => thisvar.ToStringPossible)
            .Select(thisvar => thisvar.KeyName)
            .ToList();

        return _cachedStringableNames;
    }

    /// <summary>
    /// Falls es die Variable gibt, wird dessen Wert ausgegeben. Ansonsten null
    /// </summary>
    /// <param name="name"></param>
    /// <returns></returns>
    public bool? GetBoolean(string name) {
        var v = GetByKey(name);

        if (v is not BoolScriptVariable vb) {
            //Develop.DebugPrint("Falscher Datentyp");
            return null;
        }

        return vb.ValueBool;
    }

    //public object Clone() => new Collection(ToList(), ReadOnly);

    /// <summary>
    /// Falls es die Variable gibt, wird dessen Wert ausgegeben. Ansonsten eine leere Liste
    /// </summary>
    /// <param name="name"></param>
    public List<string> GetList(string name) {
        var v = GetByKey(name);
        if (v is null) { return []; }

        if (v is not ListOfStringsScriptVariable vf) {
            Develop.DebugPrint("Falscher Datentyp");
            return [];
        }

        return vf.ValueList;
    }

    /// <summary>
    /// Falls es die Variable gibt, wird dessen Wert ausgegeben. Ansonsten string.Empty
    /// </summary>
    /// <param name="name"></param>
    /// <returns></returns>
    public string GetString(string name) {
        var v = GetByKey(name);

        if (v is not StringScriptVariable vf) {
            //Develop.DebugPrint("Falscher Datentyp");
            return string.Empty;
        }

        return vf.ValueString;
    }

    public List<string> ParseableItems() {
        List<string> result = [];

        result.ParseableAdd("Variable", Items());

        return result;
    }

    public bool ParseFinished() => true;

    public bool ParseThis(string key, string value) {
        switch (key) {
            case "variable":
                var v = ParseableItem.NewByParsing<ScriptVariable>(value);
                if (v is not null) { Add(v); }
                return true;

            case "readonly":
                // Legacy-Format: der Sammlungs-Schutz ist entfallen, der Wert wird ignoriert.
                return true;
        }

        return false;
    }

    /// <summary>
    /// Entfernt alle Variablen, deren Kommentar den Suchtext enthält.
    /// </summary>
    /// <param name="commentText">Der Suchtext im Kommentar der zu entfernenden Variablen.</param>
    public void RemoveByCommentText(string commentText) {
        foreach (var thisvar in Items()) {
            if (!thisvar.Comment.Contains(commentText)) { continue; }

            _ = Remove(thisvar.KeyName);
        }
    }

    public string ReplaceInText(string originalText) {
        foreach (var thisvar in Items()) {
            originalText = thisvar.ReplaceInText(originalText);
        }
        return originalText;
    }

    /// <summary>
    /// Erstellt bei Bedarf eine neue Variable und setzt den Wert und auch ReadOnly
    /// </summary>
    /// <param name="name"></param>
    /// <param name="value"></param>
    public bool Set(string name, string value) {
        var n = name.ToUpperInvariant();
        var v = GetByKey(name);
        if (v is null) {
            v = new StringScriptVariable(n, string.Empty, false, string.Empty);
            if (Add(v).IsFailed) { return false; }
        }

        if (v is not StringScriptVariable vf) {
            Develop.DebugPrint("Variablentyp falsch");
            return false;
        }

        // ReadOnly-Toggles unterdrückt — nur die Wert-Änderung feuert selbst.
        vf.EventSuppressor.Suppress();
        try {
            vf.ReadOnly = false; // sonst werden keine Daten geschrieben
        } finally {
            _ = vf.EventSuppressor.Resume();
        }

        vf.ValueString = value;

        vf.EventSuppressor.Suppress();
        try {
            vf.ReadOnly = true;
        } finally {
            _ = vf.EventSuppressor.Resume();
        }

        return true;
    }

    /// <summary>
    /// Erstellt bei Bedarf eine neue Variable und setzt den Wert und auch ReadOnly
    /// </summary>
    /// <param name="name"></param>
    /// <param name="value"></param>
    public bool Set(string name, double value) {
        var n = name.ToUpperInvariant();
        var v = GetByKey(name);
        if (v is null) {
            v = new DoubleScriptVariable(n);
            if (Add(v).IsFailed) { return false; }
        }

        if (v is not DoubleScriptVariable vf) {
            Develop.DebugPrint("Variablentyp falsch");
            return false;
        }

        // ReadOnly-Toggles unterdrückt — nur die Wert-Änderung feuert selbst.
        vf.EventSuppressor.Suppress();
        try {
            vf.ReadOnly = false; // sonst werden keine Daten geschrieben
        } finally {
            _ = vf.EventSuppressor.Resume();
        }

        vf.ValueNum = value;

        vf.EventSuppressor.Suppress();
        try {
            vf.ReadOnly = true;
        } finally {
            _ = vf.EventSuppressor.Resume();
        }

        return true;
    }

    /// <summary>
    /// Erstellt bei Bedarf eine neue Variable und setzt den Wert und auch ReadOnly
    /// </summary>
    /// <param name="name"></param>
    /// <param name="value"></param>
    public bool Set(string name, List<string> value) {
        var n = name.ToUpperInvariant();
        var v = GetByKey(name);
        if (v is null) {
            v = new ListOfStringsScriptVariable(n);
            if (Add(v).IsFailed) { return false; }
        }

        if (v is not ListOfStringsScriptVariable vf) {
            Develop.DebugPrint("Variablentyp falsch");
            return false;
        }

        // ReadOnly-Toggles unterdrückt — nur die Wert-Änderung feuert selbst.
        vf.EventSuppressor.Suppress();
        try {
            vf.ReadOnly = false; // sonst werden keine Daten geschrieben
        } finally {
            _ = vf.EventSuppressor.Resume();
        }

        vf.ValueList = value;

        vf.EventSuppressor.Suppress();
        try {
            vf.ReadOnly = true;
        } finally {
            _ = vf.EventSuppressor.Resume();
        }

        return true;
    }

    /// <summary>
    /// Erstellt bei Bedarf eine neue Variable und setzt den Wert und auch ReadOnly
    /// </summary>
    /// <param name="name"></param>
    /// <param name="value"></param>
    public bool Set(string name, bool value) {
        var n = name.ToUpperInvariant();
        var v = GetByKey(name);
        if (v is null) {
            v = new BoolScriptVariable(n);
            if (Add(v).IsFailed) { return false; }
        }

        if (v is not BoolScriptVariable vf) {
            Develop.DebugPrint("Variablentyp falsch");
            return false;
        }

        // ReadOnly-Toggles unterdrückt — nur die Wert-Änderung feuert selbst.
        vf.EventSuppressor.Suppress();
        try {
            vf.ReadOnly = false; // sonst werden keine Daten geschrieben
        } finally {
            _ = vf.EventSuppressor.Resume();
        }

        vf.ValueBool = value;

        vf.EventSuppressor.Suppress();
        try {
            vf.ReadOnly = true;
        } finally {
            _ = vf.EventSuppressor.Resume();
        }

        return true;
    }

    /// <summary>
    /// Gibt alle Variablen, die 'ToStringPossible' sind, sortiert nach KeyName zurück.
    /// </summary>
    public List<ScriptVariable> ToStringableListVariable() {
        var l = new List<ScriptVariable>();

        foreach (var thiss in ToList()) {
            if (thiss.ToStringPossible) {
                l.Add(thiss);
            }
        }

        return l;
    }

    #endregion

    #region IFragmentStoreable


    /// <summary>
    /// Erzeugt die Variable zum Typ-Anteil des ItemAdd-Kopfs. Konstruktoren erzeugen
    /// schreibgeschützt — zum Einlesen wird freigegeben (wie im Classic-Pfad).
    /// </summary>
    protected override ScriptVariable? Create(string keyName, string typeName) {
        if (ParseableItem.NewByTypeName<ScriptVariable>(typeName) is not { } newVar) { return null; }

        newVar.ReadOnly = false;
        newVar.KeyName = keyName;

        return newVar;

    } 


    /// <summary>
    /// Verständlicher Name eines Empfänger-Typs im Variablen-Pfad: Der Listen-,
    /// Nav- oder Chunk-Satz (ItemPath, ItemList, ItemListChunk) leitet den
    /// Zahlraum der Variable ein, sonst eigener Raum; unbekannte Werte liefern die Zahl.
    /// </summary>
    public static string GetNameOf(ReadOnlySpan<FragmentRecord> path) => CollectionNameOf(path, ScriptVariable.GetNameOf);

    /// <summary>
    /// Wendet ItemPath-Journal-Blöcke auf die benannte Variable an: Add- und
    /// Remove-Blätter buchen die Variable, die übrigen Blöcke folgen dem
    /// Variablen-Format (Type-Satz festlegt den konkreten Typ).
    /// </summary>
    public override bool DeserializeThis(Stream stream, FragmentRecord record) {
        if (record.TagType != BlueBasics.Enums.FragmentTagType.ItemPath || record.DataType != BlueBasics.Enums.FragmentDataType.String) { return base.DeserializeThis(stream, record); }

        // Führende Steuer-Sätze überspringen
        FragmentRecord? first;

        do {
            first = FragmentRecord.TryReadNext(stream, record.Depth + 1);
        } while (first is { IsFileTag: true });

        if (first is null) { return false; }

        if (first.TagType == BlueBasics.Enums.FragmentTagType.ItemRemove) {
            // Idempotent: Fehlt die Variable, ist die Entfernung bereits vollzogen.
            return GetByKey(record.StringContent) is null || Remove(record.StringContent).IsSuccessful;
        }

        if (first.TagType == BlueBasics.Enums.FragmentTagType.ItemAdd) {
            // Nachspiel einer Aufnahme samt Inhalt-Block: die Variable typ-bewusst
            // beschaffen (idempotent) und den Block anwenden — der Stream steht nach
            // dem Blatt, der Block folgt eine Ebene darunter.
            if (GetOrCreateAndAdd(record.StringContent, first.TypeContent, BlueBasics.Enums.ChangeFlags.None, string.Empty) is not { } variabel) { return false; }

            return variabel.Deserialize(stream, record.Depth + 2);
        }

        if (first.LeafType != (byte)ScriptVariable.VariableFragmentType.Type) {
            // Bestehende Variable: Wert-/Kommentar-Sätze direkt auf die Instanz anwenden.
            // Fehlt die Variable (Satz trifft vor dem Anlegen ein), Satz überspringen.
            if (GetByKey(record.StringContent) is not { } existing) { return true; }

            return existing.DeserializeThis(stream, first) && existing.Deserialize(stream, record.Depth + 1);
        }

        // Der Type-Satz (erster Satz des Variablen-Blocks) legt den konkreten Typ fest.
        return Deserialize(stream, record, first.StringContent);
    }

    #endregion
}
