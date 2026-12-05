// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueScript.Classes;
using System.IO;

namespace BlueTable.Classes;

/// <summary>
/// Beobachtbare Skript-Sammlung der Tabelle. Zwei Betriebsarten: Im Legacy-Format
/// läuft jede Skript-Änderung als ganzer Skript-Satz über den EventScript-Setter
/// der Tabelle. Im binären Fragment-Format reichen Add, Remove und granulare
/// Ersetzungen FragmentChanged mit dem fertigen Scripts-Navigationspfad bis zur
/// Tabelle durch, die sie als gezielte Änderung in die Fragmentdatei schreibt.
/// </summary>
public sealed class TableScriptCollection : KeyedItemCollection<TableScriptDescription>, IHasTable {

    #region Enums

    /// <summary>
    /// Empfänger-Typen der Sammlungs-Eigenschaften im binären Fragment-Format;
    /// Pfad-, Listen- und Journal-Blätter stammen aus dem geschützten Zahlraum
    /// der Basis (FragmentTagType ab 200).
    /// </summary>
    private enum ScriptCollectionFragmentType : byte {

        /// <summary>
        /// Zeitstempel der Skript-Version; Content als Ticks.
        /// </summary>
        EventScriptVersion = 21
    }

    #endregion

    private bool? _hasPrepareFormulaScript;

    /// <summary>
    /// Verständlicher Name eines Empfänger-Typs im Skript-Pfad: Der Listen-,
    /// Nav- oder Chunk-Satz (ItemPath, ItemList, ItemListChunk) leitet den
    /// Zahlraum des Skripts ein, sonst eigener Raum; unbekannte Werte liefern die Zahl.
    /// </summary>
    public static string GetNameOf(ReadOnlySpan<FragmentRecord> path) {
        if (path.Length == 1) { return StageNameOf(path[0]); }

        return path[0].TagType is FragmentTagType.ItemPath or FragmentTagType.ItemList or FragmentTagType.ItemListChunk
            ? ScriptDescription.GetNameOf(path[1..])
            : ((FragmentTagType)path[^1].ValueId).ToString();
    }

    #region Constructors

    /// <summary>
    /// Erstellt die Sammlung; die Tabellen-Referenz wird zum Erzeugen neuer
    /// Skripte beim Einlesen benötigt.
    /// </summary>
    public TableScriptCollection(Table? table) {
        Table = table;
    }

    /// <summary>
    /// Erstellt die Sammlung mit Startbestand; gleichnamige Doppel werden verworfen.
    /// </summary>
    public TableScriptCollection(Table? table, IEnumerable<TableScriptDescription> scripts) {
        Table = table;
        _ = AddRange(scripts);
    }

    #endregion

    #region Properties

    /// <summary>
    /// Die zugehörige Tabelle.
    /// </summary>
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
    /// Zeitstempel der Skript-Version; Zeilen mit älterem RowState benötigen ein Update.
    /// Der Setter kapppt auf Sekunden: Die RowState-Stempel der Zeilen sind sekundengenau,
    /// Millisekunden würden den Vergleich sonst für Stempel derselben Sekunde stets
    /// als veraltet werten.
    /// </summary>
    public DateTime EventScriptVersion {
        get;
        set {
            value = new(value.Year, value.Month, value.Day, value.Hour, value.Minute, value.Second, value.Kind);

            if (field == value) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, ScriptCollectionFragmentType.EventScriptVersion, value));
        }
    } = DateTime.MinValue;

    /// <summary>
    /// True, wenn genau ein prepare_formula-Skript vorhanden ist (Fehlerprüfung der Zeilen).
    /// </summary>
    public bool HasPrepareFormulaScript {
        get {
            if (_hasPrepareFormulaScript is { } b) { return b; }

            var a = this.Get(ScriptEventTypes.prepare_formula).Count == 1;

            _hasPrepareFormulaScript = a;
            return a;
        }
    }

    #endregion

    #region Methods

    /// <summary>
    /// Übernimmt den Stand ohne Journal-Eintrag — beim Einlesen und bei der Tabellen-Übernahme.
    /// </summary>
    internal void SetEventScriptVersion(DateTime value) => EventScriptVersion = value;

    /// <summary>
    /// Nach jeder Bestands-Änderung: den abgeleiteten Skript-Merker zurücksetzen.
    /// </summary>
    protected override void OnItemsChanged() {
        InvalidateScriptCache();
        base.OnItemsChanged();
    }

    /// <summary>
    /// Setzt den abgeleiteten Skript-Merker zurück; nach Skript-Änderungen neu bewerten.
    /// </summary>
    internal void InvalidateScriptCache() => _hasPrepareFormulaScript = null;

    /// <summary>
    /// Ersetzt ein Skript granular (Binärformat): Ein geändertes Skript übernimmt die
    /// Werte auf die beobachtete Instanz — die Setter melden nur geänderte Blätter
    /// unter dem Pfad Scripts/Skriptname. Fehlt das Skript, wird es als Aufnahme
    /// gemeldet; bei Namenswechsel als Entfernung unter dem alten und Aufnahme unter
    /// dem neuen Namen. Inhaltlich unveränderte Skripte erzeugen keinen Journal-Eintrag.
    /// Mit ChangeFlags.UserCommand tragen Aufnahme und Entfernung die Journal-Sätze.
    /// </summary>
    public bool Update(TableScriptDescription? script, ChangeFlags reason) {
        if (script is null) { return false; }

        // Bestehende Instanz suchen: gleicher Name oder gleiche Instanz (umbenannt)
        var existing = ExistingOrThis(script);

        // Neu: als Aufnahme melden
        if (existing is null) { return AddNew(script, reason); }

        // Unverändert und nicht die beobachtete Instanz selbst: kein Journal-Eintrag
        if (!ReferenceEquals(existing, script) && existing.ParseableItems().FinishParseable() == script.ParseableItems().FinishParseable()) { return true; }

        // Gleicher Name: die Setter melden nur die tatsächlich geänderten Blätter
        if (string.Equals(existing.KeyName, script.KeyName, StringComparison.OrdinalIgnoreCase)) {
            return existing.Update(script) is { Length: 0 };
        }

        // Umbenennung: Entfernung unter dem alten und Aufnahme unter dem neuen Namen
        _ = Remove(existing.KeyName, reason);
        return AddNew(script, reason);
    }

    /// <summary>
    /// Nimmt ein neues Skript auf: Erst der leere ItemAdd-Kopf, dann die Werte über die
    /// Setter — nur so tragen die Property-Blätter (Skript-Text, Auslöser, ...) den
    /// Journal-Eintrag; ein vorgefülltes Item würde nur den Kopf ohne Inhalt journale.
    /// </summary>
    private bool AddNew(TableScriptDescription script, ChangeFlags reason) {
        var neu = new TableScriptDescription(Table, script.KeyName, string.Empty);
        return Add(neu, reason) && neu.Update(script) is { Length: 0 };
    }

    /// <summary>
    /// Gleicht die Sammlung granular an: Fehlende Skripte werden entfernt, neue als
    /// Aufnahme gemeldet; geänderte übernehmen die Werte auf die beobachtete Instanz,
    /// sodass nur geänderte Blätter journalt werden. Mit ChangeFlags.UserCommand
    /// tragen Entfernung und Aufnahme die Journal-Sätze. Liefert true, wenn sich der
    /// Bestand oder ein Skript-Inhalt geändert hat.
    /// </summary>
    public override bool UpdateChild(IEnumerable<TableScriptDescription> sourceItems, ChangeFlags reason) {
        if (IsDisposed) { return false; }

        var changed = false;
        var sourceKeys = new HashSet<string>(sourceItems.Select(s => s.KeyName), StringComparer.OrdinalIgnoreCase);

        foreach (var keyName in Keys()) {
            if (!sourceKeys.Contains(keyName)) { changed |= Remove(keyName, reason); }
        }

        foreach (var sourceItem in sourceItems) {
            var existing = ExistingOrThis(sourceItem);

            // Inhaltlich unverändert: Update würde aussteigen, kein Änderungs-Merker
            if (existing is not null && !ReferenceEquals(existing, sourceItem)
                && existing.ParseableItems().FinishParseable() == sourceItem.ParseableItems().FinishParseable()) { continue; }

            changed = true;
            _ = Update(sourceItem, reason);
        }

        return changed;
    }

    #endregion

    #region IFragmentStoreable

    /// <summary>
    /// Erzeugt das Skript zum ItemAdd-Kopf („KeyName|TypeName“); die Übernahme in die
    /// Sammlung macht die Basis (bestehende Instanzen behalten ihre Identität).
    /// </summary>
    protected override TableScriptDescription? CreateItem(string keyName, string typeName) => new(Table, keyName, string.Empty);

    /// <summary>
    /// Fängt den ItemPath-Nav-Satz des Journals ab: Vor dem Anwenden wird der
    /// erste Blocksatz gelesen, um reine Laufzeit-Statistik zu erkennen — in dem
    /// Fall bleiben Zeilen-Prüfung und Script-Event aus. Eigene Blätter wendet
    /// der Switch an; Nav-, Listen- und Item-Sätze übernimmt die Basis.
    /// </summary>
    public override bool DeserializeThis(Stream stream, FragmentRecord record) {
        if (record.TagType == FragmentTagType.ItemPath && record.DataType == FragmentDataType.String && record.StringContent is { Length: > 0 }) {
            // Ersten Blocksatz vorab lesen; die Anwendung selbst macht ApplySubItem (liest den Satz erneut).
            var blockStart = stream.Position;
            FragmentRecord? firstLeaf = FragmentRecord.TryReadNext(stream, record.Depth + 1);
            stream.Position = blockStart;

            var statisticsOnly = firstLeaf is { IsTag: false } first && (TableScriptDescription.ScriptFragmentType)first.LeafType is ScriptDescription.ScriptFragmentType.StoppedTimeCount or ScriptDescription.ScriptFragmentType.AverageRunTime;

            if (!base.DeserializeThis(stream, record)) { return false; }

            Table?.InvalidateHeadCaches();

            if (!statisticsOnly) {
                Table?.Row.InvalidateAllCheckData();
                Table?.OnScriptChanged();
            }

            return true;
        }

        switch ((ScriptCollectionFragmentType)record.LeafType) {
            case ScriptCollectionFragmentType.EventScriptVersion:
                EventScriptVersion = record.DateTimeContent;
                Table?.InvalidateHeadCaches();
                break;

            default:
                // Nav-, Listen- und übrige Sätze: das Gerüst der Basis
                return base.DeserializeThis(stream, record);
        }

        return true;
    }

    private void _table_Disposed(object? sender, System.EventArgs e) => Dispose();

    /// <summary>
    /// Löst die Tabelle; die Skripte und Events übernimmt die Basis.
    /// </summary>
    protected override void OnDisposing(bool disposing) {
        if (disposing) {
            Table = null;
        }
    }

    #endregion
}
