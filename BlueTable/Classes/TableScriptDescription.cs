// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueScript.Classes;
using System.Collections.ObjectModel;
using System.IO;

namespace BlueTable.Classes;

public static class TableScriptDescriptionExtension {

    #region Methods

    public static List<TableScriptDescription> Get(this IEnumerable<TableScriptDescription> scripts, ScriptEventTypes type) {
        try {
            return [.. scripts.Where(script => script.EventTypes.HasFlag(type))];
        } catch {
            Develop.AbortAppIfStackOverflow();
            return scripts.Get(type);
        }
    }

    #endregion
}

public sealed class TableScriptDescription : ScriptDescription, IHasTable, IFragmentStoreable, IKeyedCollectionItem<TableScriptDescription> {

    #region Fields

    public const string CellValuesReadOnly = "CellValuesReadOnly";

    private bool? _mayAffectUser;

    /// <summary>
    /// Die Skript-Ablage, in der das Skript aktuell abgelegt ist; null, solange es nicht aufgenommen ist.
    /// Der Setter gehört ausschließlich der aufnehmenden Ablage.
    /// </summary>
    public KeyedItemCollection<TableScriptDescription>? Collection { get; set; }

    #endregion

    #region Constructors

    public TableScriptDescription(Table? table, string keyName, string script, string image, string quickInfo, string adminInfo, ReadOnlyCollection<string> userGroups, ScriptEventTypes eventTypes, bool needRow, bool readOnly, string failedReason, IEnumerable<ScriptVariable>? savedVariables, int stoppedtimecount, long averageruntime, double averageinvalidatedrows) : base(adminInfo, image, keyName, quickInfo, script, userGroups, failedReason, savedVariables) {
        Table = table;
        EventTypes = eventTypes;
        NeedRow = needRow;
        ValuesReadOnly = readOnly;
        StoppedTimeCount = stoppedtimecount;
        AverageRunTime = averageruntime;
        AverageInvalidatedRows = averageinvalidatedrows;
        _mayAffectUser = null;
        this.Register(SavedVariables);
    }

    public TableScriptDescription(Table? table, string name, string script) : base(name, script) {
        Table = table;
        NeedRow = false;
        this.Register(SavedVariables);
    }

    public TableScriptDescription(Table? table, string toParse) : this(table) => this.Parse(toParse);

    public TableScriptDescription(Table? table) : this(table, string.Empty, string.Empty) { }

    #endregion

    #region Properties

    /// <summary>
    /// Die Durschnittliche Laufzeit eines Scripts in Millisekunden
    /// </summary>
    public long AverageRunTime {
        get;
        set {
            // Beim Setzen auf 500 ms runden — so wird auch beim Parsen alter,
            // ungerundeter Daten normalisiert. Siehe RoundRunTime.
            value = RoundRunTime(value);
            if (field == value) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, ScriptFragmentType.AverageRunTime, value, "Skriptlauf ausgeführt"));
        }
    }

    /// <summary>
    /// Die durchschnittliche Anzahl an Zeilen, die das Skript je Lauf neu erstellt bzw. invalidiert hat.
    /// Die Zahl der Messungen steckt in StoppedTimeCount.
    /// </summary>
    public double AverageInvalidatedRows {
        get;
        set {
            // Beim Setzen auf zwei Nachkommastellen runden — so wird auch beim Parsen alter,
            // ungerundeter Daten normalisiert. Abweichungen unter 0,01 lösen kein Update aus.
            value = Math.Round(value, 2);
            if (Math.Abs(field - value) < 0.01) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, ScriptFragmentType.AverageInvalidatedRows, value, "Skriptlauf ausgeführt"));
        }
    }

    /// <summary>
    /// Bei welchen Änderungen das Skript automatisch ausgeführt wird.
    /// </summary>
    public ScriptEventTypes EventTypes {
        get;
        set {
            if (field == value) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, ScriptFragmentType.EventTypes, (int)value, "Property intern geändert"));
        }
    }

    public bool MayAffectUser {
        get {
            if (_mayAffectUser is { } b) { return b; }

            if (AllowedMethodsMaxLevel(true) == ScriptCommandType.Standard) {
                _mayAffectUser = false;
                return false;
            }

            var a = false;

            if (StoppedTimeCount < 20) { a = true; }
            if (AverageRunTime > 5000) { a = true; }
            if (!a && UsesGuiCommands) { a = true; }

            _mayAffectUser = a;

            return a;
        }
    }

    /// <summary>
    /// Das Skript arbeitet mit den Werten einer einzelnen Zeile.
    /// </summary>
    public bool NeedRow {
        get;
        set {
            if (field == value) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, ScriptFragmentType.NeedRow, value, "Property intern geändert"));
        }
    }

    /// <summary>
    /// Skripttext; bei Änderung wird die Fehler-Diagnose des letzten Laufs zurückgesetzt
    /// und die Zahl der Statistik-Messungen auf 20 begrenzt.
    /// </summary>
    public override string Script {
        get => base.Script;
        set {
            if (value == Script) { return; }
            base.Script = value;
            FailedReason = string.Empty;
            StoppedTimeCount = Math.Min(20, StoppedTimeCount);
        }
    }

    /// <summary>
    /// So viele Laufzeit-Messnungen wurden abgespeichert.
    /// </summary>
    public int StoppedTimeCount {
        get;
        set {
            if (field == value) { return; }
            field = value;
            _mayAffectUser = null;
            OnFragmentChanged(new FragmentChangedEventArgs(this, ScriptFragmentType.StoppedTimeCount, value, "Skriptlauf ausgeführt"));
        }
    }

    public Table? Table {
        get;
        private set {
            if (IsDisposed || (value?.IsDisposed ?? true)) { value = null; }
            if (value == field) { return; }

            field?.Disposed -= _table_Disposed;
            field = value;

            field?.Disposed += _table_Disposed;
        }
    }

    /// <summary>
    /// Das Skript kann Werte nur lesen, nicht ändern.
    /// </summary>
    public bool ValuesReadOnly {
        get;
        set {
            if (field == value) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, ScriptFragmentType.ValuesReadOnly, value, "Property intern geändert"));
        }
    }

    /// <summary>
    /// Nichtspeicherbare Spalten werden bei FormularVorbereiten benötigt.
    /// </summary>
    public bool VirtalColumns => EventTypes.HasFlag(ScriptEventTypes.prepare_formula);

    #endregion

    #region Methods

    /// <summary>
    /// Verdrahtet die Variable mit ihrer Ablage; außerhalb einer lebenden Ablage ein No-Op.
    /// </summary>
    protected override string ChangeKey(string oldKey, string newKey) => Collection is { IsDisposed: false } ablage ? ablage.ChangeKey(oldKey, newKey) : string.Empty;

    public static bool MustBeReadonly(ScriptEventTypes type) {
        if (type.HasFlag(ScriptEventTypes.prepare_formula)) { return true; }
        if (type.HasFlag(ScriptEventTypes.export)) { return true; }
        if (type.HasFlag(ScriptEventTypes.row_deleting)) { return true; }
        if (type.HasFlag(ScriptEventTypes.value_changed_extra_thread)) { return true; }
        return false;
    }

    public ScriptCommandType AllowedMethodsMaxLevel(bool extended) {
        if (EventTypes == ScriptEventTypes.Ohne_Auslöser) { return ScriptCommandType.GUI; }

        if (EventTypes.HasFlag(ScriptEventTypes.prepare_formula)) { return ScriptCommandType.Standard; }

        if (EventTypes == ScriptEventTypes.value_changed && extended) { return ScriptCommandType.ManipulatesUser; }

        //if (EventTypes == ScriptEventTypes.loaded) { return MethodType.ManipulatesUser; }

        if (EventTypes == ScriptEventTypes.ShownInTableView) { return ScriptCommandType.GUI; }

        return ScriptCommandType.Sub;
    }

    public override List<string> Attributes() {
        var s = new List<string>();
        if (!NeedRow) { s.Add("Rowless"); }
        if (ValuesReadOnly) { s.Add(CellValuesReadOnly); }
        return s;
    }

    public override int CompareTo(object? obj) {
        if (obj is TableScriptDescription v) {
            return string.Compare(CompareKey, v.CompareKey, StringComparison.Ordinal);
        }

        Develop.DebugError("Falscher Objecttyp!");
        return 0;
    }

    public override string ErrorReason() {
        if (Table is not { IsDisposed: false } tb) { return "Tabelle verworfen"; }

        // Nur mit definierter Chunk-Spalte sind die Zeilen gechunkt —
        // dann sind ausschließlich Zeilen-Skripte zulässig.
        if (tb.Column.ChunkValueColumn is { IsDisposed: false }) {
            if (!NeedRow && !ValuesReadOnly && EventTypes != ScriptEventTypes.Ohne_Auslöser) { return "Gechunkte Tabellen unterstützen nur Zeilenskripte."; }
        }

        if (EventTypes.HasFlag(ScriptEventTypes.prepare_formula)) {
            if (!ValuesReadOnly) { return "Routinen, die das Formular vorbereiten, können keine Werte ändern."; }
            if (!NeedRow) { return "Routinen, die das Formular vorbereiten, müssen sich auf Zeilen beziehen."; }
            if (UserGroups.Count > 0) { return "Routinen, die das Formular vorbereiten, können nicht von außerhalb benutzt werden."; }
            if (EventTypes != ScriptEventTypes.prepare_formula) { return "Routinen für den Export müssen für sich alleine stehen."; }
        }

        if (EventTypes.HasFlag(ScriptEventTypes.export)) {
            if (!ValuesReadOnly) { return "Routinen für Export können keine Werte ändern."; }
            if (!NeedRow) { return "Routinen für Export müssen sich auf Zeilen beziehen."; }
            if (UserGroups.Count > 0) { return "Routinen, die den Export vorbereiten, können nicht von außerhalb benutzt werden."; }
            if (EventTypes != ScriptEventTypes.export) { return "Routinen für den Export müssen für sich alleine stehen."; }
        }

        if (EventTypes.HasFlag(ScriptEventTypes.row_deleting)) {
            if (!ValuesReadOnly) { return "Routinen für das Löschen einer Zeile können keine Werte ändern."; }
            if (!NeedRow) { return "Routinen für das Löschen einer Zeile müssen sich auf Zeilen beziehen."; }
            if (UserGroups.Count > 0) { return "Routinen, für das Löschen einer Zeile, können nicht von außerhalb benutzt werden."; }
            if (EventTypes != ScriptEventTypes.row_deleting) { return "Routinen für für das Löschen einer Zeile müssen für sich alleine stehen."; }
        }

        //if (EventTypes.HasFlag(ScriptEventTypes.correct_changed)) {
        //    //if (ChangeValuesAllowed) { return "Routinen für das Löschen einer Zeile können keine Werte ändern."; }
        //    if (!NeedRow) { return "Routinen, die den Fehlerfrei-Status überwachen, einer Zeile müssen sich auf Zeilen beziehen."; }
        //    //if (UserGroups.Count > 0) { return "Routinen, die den Fehlerfrei-Status überwachen, können nicht von außerhalb benutzt werden."; }
        //    if (EventTypes != ScriptEventTypes.correct_changed) { return "Routinen, die den Fehlerfrei-Status überwachen, müssen für sich alleine stehen."; }
        //}

        if (EventTypes.HasFlag(ScriptEventTypes.value_changed_extra_thread)) {
            if (!ValuesReadOnly) { return "Routinen aus einem ExtraThread, können keine Werte ändern."; }
            if (!NeedRow) { return "Routinen aus einem ExtraThread, müssen sich auf Zeilen beziehen."; }
        }

        if (EventTypes.HasFlag(ScriptEventTypes.ShownInTableView)) {
            if (NeedRow) { return "Routinen beim Anzeigen der Tabelle dürfen sich nicht auf Zeilen beziehen."; }
            if (EventTypes != ScriptEventTypes.ShownInTableView) { return "Routinen für die Tabellenanzeige müssen für sich alleine stehen."; }
        }

        if (EventTypes.HasFlag(ScriptEventTypes.value_changed)) {
            if (!NeedRow) { return "Routinen, die Werteänderungen überwachen, müssen sich auf Zeilen beziehen."; }
            if (ValuesReadOnly) { return "Routinen, die Werteänderungen überwachen, müssen auch Werte ändern dürfen."; }
            if (EventTypes != ScriptEventTypes.value_changed) { return "Routinen, die Werteänderungen überwachen, dürfen keine weitern Auslöser haben."; }
        }

        if (EventTypes.HasFlag(ScriptEventTypes.InitialValues)) {
            if (!NeedRow) { return "Routinen, die neue Zeilen überwachen, müssen sich auf Zeilen beziehen."; }
            if (ValuesReadOnly) { return "Routinen, die neue Zeilen überwachen, müssen auch Werte ändern dürfen."; }
            if (UserGroups.Count > 0) { return "Routinen, die die Zeilen initialsieren, können nicht von außerhalb benutzt werden."; }
            if (EventTypes != ScriptEventTypes.InitialValues) { return "Routinen zum Initialisieren dürfen keine weitern Auslöser haben."; }
        }

        //if (EventTypes.HasFlag(ScriptEventTypes.loaded)) {
        //    if (NeedRow) { return "Routinen nach dem Laden einer Tabelle, dürfen sich nicht auf Zeilen beziehen."; }
        //}

        if (NeedRow && EventTypes != ScriptEventTypes.prepare_formula && !Table.IsRowScriptPossible()) { return "Zeilenskripte in dieser Tabelle nicht möglich"; }

        if (EventTypes.ToString() == ((int)EventTypes).ToString1()) { return "Skripte öffnen und neu speichern."; }

        // Bei jeder Aktualisierung der Collection werden alle Objekte per Deserialisierung
        // neu erstellt (Journal-Replay der Skript-Sammlung). Hält eine UI-Komponente noch
        // eine Referenz auf ein veraltetes Objekt, würde die Referenzprüfung (script != this)
        // für jeden Eintrag einen False Positive beim Duplikat-Check auslösen.
        if (!tb.EventScript.Contains(this)) { return base.ErrorReason(); }

        foreach (var script in tb.EventScript) {
            if (script != this) {
                if (string.Equals(script.KeyName, KeyName, StringComparison.OrdinalIgnoreCase)) { return $"Skriptname '{script.KeyName}' mehrfach vorhanden"; }

                var gemeinsame = script.EventTypes & EventTypes;
                if (gemeinsame != 0) { return $"Skript-Typ '{gemeinsame}' mehrfach vorhanden"; }
            }
        }

        return base.ErrorReason();
    }

    public override List<string> ParseableItems() {
        try {
            if (IsDisposed) { return []; }
            List<string> result = [.. base.ParseableItems()];
            result.ParseableAdd("NeedRow", NeedRow);
            result.ParseableAdd("ValuesReadOnly", ValuesReadOnly);
            result.ParseableAdd("Events", EventTypes);
            result.ParseableAdd("StoppedTimeCount", StoppedTimeCount);
            result.ParseableAdd("AverageRunTime", AverageRunTime);
            result.ParseableAdd("AverageInvalidatedRows", AverageInvalidatedRows);
            return result;
        } catch {
            Develop.AbortAppIfStackOverflow();
            return ParseableItems();
        }
    }

    public override bool ParseFinished() {
        if (MustBeReadonly(EventTypes)) {
            ValuesReadOnly = true;
        }

        return true;
    }

    public override bool ParseThis(string key, string value) {
        switch (key) {
            case "name":
                value = value.FromNonCritical();
                break;

            case "needrow":
                NeedRow = value.FromPlusMinus();
                return true;

            case "valuesreadonly":
                ValuesReadOnly = value.FromPlusMinus();
                return true;

            case "events":
                EventTypes = (ScriptEventTypes)IntParse(value);
                return true;

            case "database":
            case "table":
                //Table = Table.GetById(new ConnectionInfo(pair.Value.FromNonCritical(), null), null);
                return true;

            case "stoppedtimecount":
                StoppedTimeCount = IntParse(value.FromNonCritical());
                _mayAffectUser = null;
                return true;

            case "averageruntime":
                AverageRunTime = LongParse(value.FromNonCritical());
                return true;

            case "averageinvalidatedrows":
                AverageInvalidatedRows = DoubleParse(value.FromNonCritical());
                return true;
        }

        return base.ParseThis(key, value);
    }

    public override QuickImage SymbolForReadableText() {
        if (base.SymbolForReadableText() is { } i) { return i; }

        var symb = ImageCode.Formel;
        var c = System.Drawing.Color.Transparent;

        var h = 100;

        if (UserGroups.Count > 0) {
            //c = Color.Yellow;
            symb = ImageCode.Person;
        } else {
            h = 170;
        }

        if (EventTypes.HasFlag(ScriptEventTypes.export)) { symb = ImageCode.Layout; }
        //if (EventTypes.HasFlag(ScriptEventTypes.loaded)) { symb = ImageCode.Diskette; }
        if (EventTypes.HasFlag(ScriptEventTypes.InitialValues)) { symb = ImageCode.Zeile; }
        if (EventTypes.HasFlag(ScriptEventTypes.value_changed)) { symb = ImageCode.Stift; }
        if (EventTypes.HasFlag(ScriptEventTypes.value_changed_extra_thread)) { symb = ImageCode.Wolke; }
        if (EventTypes.HasFlag(ScriptEventTypes.prepare_formula)) { symb = ImageCode.Textfeld; }

        return QuickImage.Get(symb, 16, c, System.Drawing.Color.Transparent, h);
    }

    /// <summary>
    /// Rundet eine Laufzeit auf 500 ms, um Fragment-Schreibvorgänge zu reduzieren.
    /// Die Statistik dient nur der Anzeige (Sekunden) und MayAffectUser (&gt; 5000 ms),
    /// daher ist eine Auflösung von 500 ms mehr als ausreichend.
    /// </summary>
    internal static long RoundRunTime(long milliseconds) => ((milliseconds + 250) / 500) * 500;


    /// <summary>
    /// Übernimmt alle Werte der Quelle (Basis + Skript-spezifisch); die Property-Setter
    /// melden nur die tatsächlich geänderten Blätter als Fragment-Änderung. Bestehende
    /// Instanzen behalten ihre Identität; der MayAffectUser-Cache wird invalidiert.
    /// </summary>
    public string Update(IFragmentStoreable source, string comment) {
        if (IsDisposed) { return "Skript ist verworfen"; }
        if (source is not TableScriptDescription sourceScript) { return "Quelltyp ungültig"; }

        UpdateBaseFrom(sourceScript);
        EventTypes = sourceScript.EventTypes;
        NeedRow = sourceScript.NeedRow;
        ValuesReadOnly = sourceScript.ValuesReadOnly;
        StoppedTimeCount = sourceScript.StoppedTimeCount;
        AverageRunTime = sourceScript.AverageRunTime;
        AverageInvalidatedRows = sourceScript.AverageInvalidatedRows;
        _mayAffectUser = null;
        return string.Empty;
    }

    protected override void Dispose(bool disposing) {
        if (!IsDisposed) {
            this.Unregister(SavedVariables);

            Table = null;
        }

        base.Dispose(disposing);
    }

    private void _table_Disposed(object? sender, System.EventArgs e) => Dispose();

    #region IFragmentStoreable

    /// <summary>
    /// Schreibt den Skript-Block: Name (erster Satz), Skript-Eigenschaften und die
    /// gespeicherten Skript-Variablen.
    /// </summary>
    public bool SerializeCore(Stream stream, int depth) {
        if (IsDisposed) { return true; }

        var allok = true;

        // Der Name ist der erste Satz: Die Empfänger-Fabrik baut das Objekt daraus
        allok &= FragmentRecord.Append(stream, depth, ScriptFragmentType.ScriptName, KeyName);

        // Immer alles hinzufügen, keine Ausschlüsse
        allok &= FragmentRecord.Append(stream, depth, ScriptFragmentType.Script, Script.Replace("\r\n", "\r").TrimEnd(' '));
        allok &= FragmentRecord.Append(stream, depth, ScriptFragmentType.QuickInfo, QuickInfo.Replace("\r\n", "\r").TrimEnd(' '));
        allok &= FragmentRecord.Append(stream, depth, ScriptFragmentType.AdminInfo, AdminInfo.Replace("\r\n", "\r").TrimEnd(' '));
        allok &= FragmentRecord.Append(stream, depth, ScriptFragmentType.Image, Image);
        allok &= FragmentRecord.Append(stream, depth, ScriptFragmentType.UserGroups, UserGroups);
        allok &= FragmentRecord.Append(stream, depth, ScriptFragmentType.FailedReason, FailedReason.Replace("\r\n", "\r").TrimEnd(' '));

        allok &= FragmentRecord.Append(stream, depth, ScriptFragmentType.SubVariableCollection, SavedVariables);

        allok &= FragmentRecord.Append(stream, depth, ScriptFragmentType.NeedRow, NeedRow);
        allok &= FragmentRecord.Append(stream, depth, ScriptFragmentType.ValuesReadOnly, ValuesReadOnly);
        allok &= FragmentRecord.Append(stream, depth, ScriptFragmentType.EventTypes, (int)EventTypes);
        allok &= FragmentRecord.Append(stream, depth, ScriptFragmentType.StoppedTimeCount, StoppedTimeCount);
        allok &= FragmentRecord.Append(stream, depth, ScriptFragmentType.AverageRunTime, AverageRunTime);
        allok &= FragmentRecord.Append(stream, depth, ScriptFragmentType.AverageInvalidatedRows, AverageInvalidatedRows);
        allok &= FragmentRecord.Append(stream, depth, ScriptFragmentType.UsesGuiCommands, UsesGuiCommands);

        return allok;
    }

    /// <summary>
    /// Verarbeitet den Skript-Block: Skript-Eigenschaften im Switch, die gespeicherten
    /// Variablen über den SubVariableCollection-Satz (leerer Key) eine Ebene tiefer.
    /// </summary>
    public bool DeserializeThis(Stream stream, FragmentRecord record) {
        // Die gespeicherten Variablen sind ein eigenes Unter-Objekt (leerer Key)
        if ((ScriptFragmentType)record.LeafType == ScriptFragmentType.SubVariableCollection) { return SavedVariables.Deserialize(stream, record.Depth + 1); }

        switch ((ScriptFragmentType)record.LeafType) {
            case ScriptFragmentType.ScriptName:
                // Name steckt im Objekt; die Empfänger-Fabrik hat ihn übernommen
                break;

            case ScriptFragmentType.Script:
                Script = record.StringContent;
                break;

            case ScriptFragmentType.QuickInfo:
                QuickInfo = record.StringContent;
                break;

            case ScriptFragmentType.AdminInfo:
                AdminInfo = record.StringContent;
                break;

            case ScriptFragmentType.Image:
                Image = record.StringContent;
                break;

            case ScriptFragmentType.UserGroups:
                UserGroups = [.. record.ListContent];
                break;

            case ScriptFragmentType.FailedReason:
                FailedReason = record.StringContent;
                break;

            case ScriptFragmentType.NeedRow:
                NeedRow = record.BoolContent;
                break;

            case ScriptFragmentType.ValuesReadOnly:
                ValuesReadOnly = record.BoolContent;
                // Bestände ohne sauberes Blatt normalisieren (Pendant zu ParseFinished)
                if (MustBeReadonly(EventTypes)) { ValuesReadOnly = true; }
                break;

            case ScriptFragmentType.EventTypes:
                EventTypes = (ScriptEventTypes)record.IntContent;
                if (MustBeReadonly(EventTypes)) { ValuesReadOnly = true; }
                break;

            case ScriptFragmentType.StoppedTimeCount:
                StoppedTimeCount = record.IntContent;
                break;

            case ScriptFragmentType.AverageRunTime:
                AverageRunTime = record.LongContent;
                break;

            case ScriptFragmentType.AverageInvalidatedRows:
                AverageInvalidatedRows = record.DoubleContent;
                break;

            case ScriptFragmentType.UsesGuiCommands:
                UsesGuiCommands = record.BoolContent;
                break;

            default:
                // Unbekannter Blatt-Typ — Satz überspringen
                break;
        }

        return true;
    }

    #endregion

    #endregion
}