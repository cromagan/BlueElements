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
    public static string GetNameOf(ReadOnlySpan<FragmentRecord> path) => CollectionNameOf(path, ScriptDescription.GetNameOf);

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
        private set => field = this.BindTable(field, value);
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
            OnFragmentChanged(new FragmentChangedEventArgs(this, ScriptCollectionFragmentType.EventScriptVersion, value, "Property intern geändert"));
        }
    } = DateTime.MinValue;

    /// <summary>
    /// True, wenn genau ein prepare_formula-Skript vorhanden ist (Fehlerprüfung der Zeilen).
    /// </summary>
    public bool HasPrepareFormulaScript {
        get {
            if (_hasPrepareFormulaScript is { } b) { return b; }

            var a = CountFor(ScriptEventTypes.prepare_formula, out _) == 1;

            _hasPrepareFormulaScript = a;
            return a;
        }
    }

    #endregion

    #region Methods

    /// <summary>
    /// Zählt passende Skripte und liefert bei genau einem Treffer das Skript.
    /// </summary>
    internal int CountFor(ScriptEventTypes type, out TableScriptDescription? script) {
        var items = Snapshot(useOrder: false);
        script = null;
        var count = 0;
        for (var i = 0; i < items.Count; i++) {
            var item = items[i];
            if (item.IsDisposed || !item.EventTypes.HasFlag(type)) { continue; }
            count++;
            script = count == 1 ? item : null;
        }
        return count;
    }

    /// <summary>
    /// Übernimmt den Stand ohne Journal-Eintrag — beim Einlesen und bei der Tabellen-Übernahme.
    /// </summary>
    internal void SetEventScriptVersion(DateTime value) => EventScriptVersion = value;

    /// <summary>
    /// Setzt bei Benutzer-Änderungen den abgeleiteten Skript-Merker zurück — vor dem
    /// base-Aufruf, damit die Pflege auch im Suppress-Modus läuft.
    /// </summary>
    public override void OnFragmentChanged(FragmentChangedEventArgs e) {
        InvalidateScriptCache();
        base.OnFragmentChanged(e);
    }

    /// <summary>
    /// Setzt nach einer stummen Übernahme (Laden, Abgleich) den Skript-Merker zurück.
    /// </summary>
    protected override void OnUpdateCompleted(ChangeFlags reason) => InvalidateScriptCache();

    /// <summary>
    /// Setzt den abgeleiteten Skript-Merker zurück; nach Skript-Änderungen neu bewerten.
    /// </summary>
    internal void InvalidateScriptCache() => _hasPrepareFormulaScript = null;


    #endregion

    #region IFragmentStoreable

    /// <summary>
    /// Erzeugt ein leeres Skript zum ItemAdd-Kopf („KeyName|TypeName“).
    /// </summary>
    protected override TableScriptDescription? Create(string keyName, string typeName) => new(Table, keyName, string.Empty);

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

    /// <summary>
    /// Verwirft die Collection, wenn die gebundene Tabelle verworfen wird.
    /// </summary>
    public void TableDisposed(object? sender, System.EventArgs e) => Dispose();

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
