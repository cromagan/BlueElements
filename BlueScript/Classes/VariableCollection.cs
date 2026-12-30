// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueBasics.Enums;
using System.IO;

namespace BlueScript.ScriptVariables;

public class VariableCollection : KeyedItemCollection<ScriptVariable>, IEditable, IParseable {

    #region Fields

    private List<string>? _cachedStringableNames;

    #endregion

    #region Constructors

    public VariableCollection() { }

    internal VariableCollection(VariableCollection parent, int additionalCapacity) : base(parent, additionalCapacity) =>
        HasNamesWithSeparators = parent.HasNamesWithSeparators;

    /// <summary>
    /// Erstellt eine Sammlung mit den gegebenen Variablen.
    /// </summary>
    public VariableCollection(List<ScriptVariable> v) : base(v) { }

    #endregion

    #region Properties

    public string CaptionForEditor => "Variablen";

    internal bool HasNamesWithSeparators { get; private set; }

    #endregion

    #region Methods

    /// <summary>
    /// Übernimmt die Werte gleichnamiger Variablen mit dem angegebenen Präfix, z. B. TB_Test für Test.
    /// </summary>
    public static string Combine(VariableCollection existingVars, VariableCollection newValues, string newValsPrefix, Dictionary<string, string> startValues, bool apply) {
        foreach (var (name, value) in startValues) {
            if (newValues.GetByKey(newValsPrefix + name) is not { ValueAssigned: true } v) { continue; }
            if (existingVars.GetByKey(name) is not { IsDisposed: false } thisvar || thisvar.ValueForReplace != value) {
                return $"Die Tabellenvariable '{name}' wurde während des Skriptes geändert.";
            }
            if (thisvar.MyClassId != v.MyClassId) { return thisvar.VerschiedeneTypen(v); }
            if (!apply) { continue; }

            // Nur die Wertänderung protokollieren, den Schreibschutz auch im Fehlerfall wiederherstellen.
            var readOnly = thisvar.ReadOnly;
            thisvar.EventSuppressor.Suppress();
            try {
                thisvar.ReadOnly = false;
            } finally {
                thisvar.EventSuppressor.Resume();
            }

            try {
                if (thisvar.GetValueFrom(v) is { Length: > 0 } error) { return error; }
            } finally {
                thisvar.EventSuppressor.Suppress();
                try {
                    thisvar.ReadOnly = readOnly;
                } finally {
                    thisvar.EventSuppressor.Resume();
                }
            }
        }
        return string.Empty;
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
    /// Unterprogramme verwenden die Variablen des Aufrufers ohne neue Ereignisabonnements.
    /// </summary>
    protected override void OnItemAdded(ScriptVariable item, ChangeFlags reason, string comment) {
        InvalidateNames(item.KeyName);
        if (reason == ChangeFlags.None && item.Collection is { IsDisposed: false } owner && owner != this && owner.Contains(item)) { return; }
        base.OnItemAdded(item, reason, comment);
    }

    protected override void OnItemRemoved(ScriptVariable item, ChangeFlags reason, string comment) {
        _cachedStringableNames = null;
        base.OnItemRemoved(item, reason, comment);
    }

    public override string ChangeKey(string oldKey, string newKey) {
        if (!string.Equals(oldKey, newKey, StringComparison.OrdinalIgnoreCase)) { InvalidateNames(newKey); }
        return base.ChangeKey(oldKey, newKey);
    }

    private void InvalidateNames(string key) {
        _cachedStringableNames = null;
        if (!HasNamesWithSeparators && key.AsSpan().ContainsAny(ScriptCommand.Separators)) { HasNamesWithSeparators = true; }
    }

    // Used: Nur lesend für die Variablensuche. Wertänderungen ändern die Namen nicht.
    public List<string> AllStringableNames() => _cachedStringableNames ??= Keys();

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
