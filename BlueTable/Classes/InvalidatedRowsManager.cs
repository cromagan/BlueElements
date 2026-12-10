// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueTable.EventArgs;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading;

namespace BlueTable.Classes;

public class InvalidatedRowsManager {

    #region Fields

    // ConcurrentDictionary für threadsichere Sammlung der ungültigen Zeilen (Key = KeyName, Value = RowItem)
    private readonly ConcurrentDictionary<string, RowItem> _invalidatedRows = new();

    // Lock-Objekt nur für den Verarbeitungsstatus
    private readonly object _processingLock = new();

    //// ConcurrentDictionary für threadsichere Nachverfolgung verarbeiteter Einträge
    //private readonly ConcurrentDictionary<string, bool> _processedRowIds = new ConcurrentDictionary<string, bool>();
    // Flag für laufende Verarbeitung
    private volatile bool _isProcessing;

    #endregion

    #region Delegates

    public delegate void DGDoUpdateRow(RowItem? masterRow, RowItem row, bool extendedAllowed);

    #endregion

    #region Events

    public event EventHandler<RowEventArgs>? RowChecked;

    #endregion

    #region Properties

    /// <summary>
    /// Eine Routine, die sich um das Update der Row kümmert. Kann evtl. umgeleitet werden. Ruft im Regelfall UpdateRowNow auf.
    /// </summary>
    public static DGDoUpdateRow DoUpdateRow { get; set; } = UpdateRowNow;

    /// <summary>
    /// Gibt die aktuelle Anzahl der zu verarbeitenden Zeilen zurück.
    /// </summary>
    public int PendingRowsCount => _invalidatedRows.Count;

    #endregion

    #region Methods

    /// <summary>
    /// Eine Routine, die direkt das Update macht. Im Gegensatz zu DoUpdateRow - das ruft evl. eine Umleitung auf.
    /// </summary>
    /// <param name="masterRow"></param>
    /// <param name="row"></param>
    /// <param name="extendedAllowed"></param>
    public static void UpdateRowNow(RowItem? masterRow, RowItem row, bool extendedAllowed) {
        if (masterRow?.Table is not null) {
            row.UpdateRow(extendedAllowed, "Update von " + masterRow.ReadableText());
        } else {
            row.UpdateRow(extendedAllowed, "Normales Update");
        }
    }

    /// <summary>
    /// Fügt ein neues Row-Item zur Sammlung hinzu, wenn es nicht bereits vorhanden
    /// oder als verarbeitet markiert ist.
    /// </summary>
    /// <param name="rowItem">Das hinzuzufügende Row-Item</param>
    /// <returns>True wenn das Item hinzugefügt wurde, False wenn nicht</returns>
    public bool AddInvalidatedRow(RowItem? rowItem) {
        if (rowItem?.Table is not { IsDisposed: false } tb) { return false; }

        // Ohne Berechnungs- und Prüfskript gibt es nichts zu tun
        if (!tb.HasValueChangedScript && !tb.EventScript.HasPrepareFormulaScript) { return false; }

        // Gegenstück ist Endloschleife mit Monitor; lehnt auch defekte/mehrere Skripte ab
        if (tb.HasValueChangedScript && !tb.CanDoValueChangedScript(false)) { return false; }

        //// Prüfe, ob die Zeile bereits als verarbeitet markiert ist
        //if (_processedRowIds.ContainsKey(rowItem.KeyName)) {
        //    return false;
        //}

        // Prüfe, ob die Zeile bereits als verarbeitet markiert ist
        if (_invalidatedRows.ContainsKey(rowItem.KeyName)) { return false; }

        Develop.Message(ErrorType.Info, this, ImageCode.Zeile, $"Neuer Job (Offen: {_invalidatedRows.Count + 1}) durch neue invalide Zeile: {rowItem.CellFirstString()} der Tabelle {tb.Caption}");

        // Prüfe, ob die Zeile bereits in der Sammlung ist und füge sie hinzu, falls nicht
        return _invalidatedRows.TryAdd(rowItem.KeyName, rowItem);
    }

    /// <summary>
    /// Verarbeitet alle ungültigen Zeilen. Verhindert parallele Aufrufe.
    /// Verarbeitet auch Zeilen, die während der Ausführung hinzugekommen sind.
    /// </summary>
    /// <param name="masterRow">Die Hauptzeile, falls vorhanden</param>
    /// <param name="extendedAllowed">Flag für erweiterte Verarbeitung</param>
    /// <param name="minutelyDelegate"></param>
    public void DoAllInvalidatedRows(RowItem? masterRow, bool extendedAllowed, Action? minutelyDelegate) {
        lock (_processingLock) {
            if (_isProcessing) { return; }
            _isProcessing = true;
        }
        try {
            if (!_invalidatedRows.IsEmpty) {
                Develop.Message(ErrorType.Info, this, ImageCode.Taschenrechner, $"Arbeite {_invalidatedRows.Count} invalide Zeilen ab");
            } else {
                //Develop.Message(ErrorType.DevelopInfo, this, "InvalidatetRowManager", ImageCode.Taschenrechner, "Keine invaliden Zeilen bekannt", 0);
                return;
            }

            var totalProcessedCount = 0;
            var entriesBeforeProcessing = 0;
            var lastDelegateCall = DateTime.MinValue;
            var processingStart = Stopwatch.StartNew();
            var deferredKeys = new HashSet<string>();

            // Verarbeite in einer Schleife, bis keine Einträge mehr vorhanden sind
            do {
                if (RowCollection.AllowProcessingAborts) {
                    if (processingStart.ElapsedMilliseconds > 60 * 1000) {
                        Develop.Message(ErrorType.DevelopInfo, this, ImageCode.Taschenrechner, $"Abarbeitung nach 60s Timeout abgebrochen, {_invalidatedRows.Count} Zeilen verbleibend");
                        break;
                    }

                    if (Develop.GetUserIdleSeconds() < 1) {
                        Develop.Message(ErrorType.DevelopInfo, this, ImageCode.Taschenrechner, $"Abarbeitung wegen User-Aktion abgebrochen, {_invalidatedRows.Count} Zeilen verbleibend");
                        break;
                    }
                }
                // Prüfe, ob der Delegat aufgerufen werden soll (mindestens 1 Minute vergangen)
                var currentTime = DateTime.Now;
                if (minutelyDelegate is not null && currentTime - lastDelegateCall >= TimeSpan.FromMinutes(1)) {
                    minutelyDelegate();
                    lastDelegateCall = currentTime;
                }

                // Sammle alle aktuellen Schlüssel; übersprungene erst beim nächsten Aufruf erneut versuchen
                var keysToProcess = _invalidatedRows.Keys.Where(k => !deferredKeys.Contains(k)).ToList();
                if (keysToProcess.Count == 0) {
                    if (masterRow is { IsDisposed: false } mr && mr.Table is { IsDisposed: false } mrtb && mrtb.DropMessages) {
                        Develop.Message(ErrorType.DevelopInfo, mr, ImageCode.Zeile, _invalidatedRows.IsEmpty ? "Alle Einträge abgearbeitet" : $"Alle sofort bearbeitbaren Einträge abgearbeitet, {_invalidatedRows.Count} in Wiedervorlage");
                    }
                    break;
                }

                // Prüfe, ob neue Einträge hinzugekommen sind
                var newEntries = keysToProcess.Count - entriesBeforeProcessing;

                // Gib eine Meldung aus, wenn neue Einträge hinzugekommen sind
                if (newEntries > 0) {
                    Develop.Message(ErrorType.Info, this, ImageCode.Stern, $"{newEntries} neue Einträge zum Abarbeiten");
                }

                // Anzahl der zu verarbeitenden Zeilen vor der Verarbeitung merken
                entriesBeforeProcessing = keysToProcess.Count;

                // Verarbeite alle Zeilen
                foreach (var key in keysToProcess) {
                    if (_invalidatedRows.TryGetValue(key, out var rowx) && rowx?.Table is { IsDisposed: false } tbl) {
                        var f = tbl.ExternalAbortScriptReasonExtended();
                        if (!string.IsNullOrEmpty(f)) {
                            Develop.Message(ErrorType.DevelopInfo, this, ImageCode.Taschenrechner, $"Abarbeitung invalider Zeilen abgebrochen: {f}");
                            return;
                        }
                    }

                    // Versuche, die Zeile zu entfernen und zu verarbeiten
                    if (_invalidatedRows.TryRemove(key, out var row) && row is not null) {
                        if (ProcessSingleRow(row, masterRow, extendedAllowed, totalProcessedCount + 1)) {
                            // Job verbraucht (verarbeitet oder gegenstandslos)
                            totalProcessedCount++;
                            OnRowChecked(new RowEventArgs(row));
                        } else {
                            // Noch nicht bearbeitbar (z. B. Initialisierung nötig oder Skript zu lang):
                            // zurück in die Warteschlange, dieser Durchlauf versucht es nicht erneut
                            _ = _invalidatedRows.TryAdd(key, row);
                            deferredKeys.Add(key);
                        }
                    }
                    // KEIN else-Zweig mehr: TryRemove() Fehlschlag ist normal bei Concurrency
                    // Andere Threads können das Item bereits verarbeitet haben
                }

                Thread.Sleep(10);     // Eine kurze Pause, um anderen Threads Zeit zu geben
            } while (true);

            Develop.Message(ErrorType.DevelopInfo, this, ImageCode.Taschenrechner, $"Abarbeitung invalider Zeilen fertig");
        } catch (Exception ex) {
            Develop.Message(ErrorType.Warning, this, ImageCode.Taschenrechner, $"Abarbeitung invalider Zeilen unerwartet abgebrochen: {ex.ToString()}");
        } finally {
            // Verarbeitung beenden, egal was passiert
            lock (_processingLock) {
                _isProcessing = false;
            }
        }
    }

    /// <summary>
    /// Entfernt die Zeile aus der Liste der zu verarbeitenden Einträge, falls vorhanden.
    /// </summary>
    /// <param name="rowItem">Die zu entfernende Zeile</param>
    public void MarkAsProcessed(RowItem? rowItem) {
        if (rowItem is null) { return; }

        // Versuche die Zeile aus der Liste der zu verarbeitenden zu entfernen
        _invalidatedRows.TryRemove(rowItem.KeyName, out _);
    }

    private void OnRowChecked(RowEventArgs e) => RowChecked?.Invoke(this, e);

    /// <summary>
    /// Verarbeitet eine einzelne Zeile mit der tatsächlichen Verarbeitungslogik.
    /// </summary>
    /// <param name="row">Die zu verarbeitende Zeile</param>
    /// <param name="masterRow">Die Hauptzeile, falls vorhanden</param>
    /// <param name="extendedAllowed">Flag für erweiterte Verarbeitung</param>
    /// <param name="currentIndex">Aktueller Index für Statusmeldungen</param>
    /// <returns>True wenn der Job verbraucht ist (verarbeitet oder gegenstandslos), false für Wiedervorlage.</returns>
    private bool ProcessSingleRow(RowItem row, RowItem? masterRow, bool extendedAllowed, int currentIndex) {
        if (row.Table is not { IsDisposed: false } tb) { return true; }

        // Status-Meldungen nur, wenn die Tabelle der Master-Zeile sie ausgibt
        RowItem? msgRow = masterRow is { IsDisposed: false } mr && mr.Table is { IsDisposed: false } mrtb && mrtb.DropMessages ? mr : null;

        // Eigene frisch angelegte Zeilen (innerhalb NewRowTolerance) sofort initialisieren,
        // fremde oder abgelaufene in die Wiedervorlage
        if (!extendedAllowed && row.NeedsRowInitialization() && !row.IsMyRow(RowCollection.NewRowTolerance, false)) {
            if (msgRow is not null) {
                Develop.Message(ErrorType.Info, msgRow, ImageCode.Zeile, $"Nr. {currentIndex}  (Offen: {_invalidatedRows.Count + 1}): Zeile {tb.Caption} / {row.ReadableText()} abbruch, benötigt Initialisierung");
            }
            return false;
        }

        if (!row.NeedsRowUpdate()) {
            if (msgRow is not null) {
                Develop.Message(ErrorType.Info, msgRow, ImageCode.Zeile, $"Nr. {currentIndex} (Offen: {_invalidatedRows.Count + 1}): Zeile {tb.Caption} / {row.ReadableText()} bereits aktuell");
            }
            return true;
        }

        // Zu lang laufende Extended-Skripte nicht automatisch abarbeiten: Wiedervorlage,
        // erledigt werden sie nur über den Extended-Pfad (Benutzeraktion)
        if (!extendedAllowed && RowCollection.WouldRunExtendedScript(row)) {
            if (msgRow is not null) {
                Develop.Message(ErrorType.Info, msgRow, ImageCode.Zeile, $"Nr. {currentIndex} (Offen: {_invalidatedRows.Count + 1}): Zeile {tb.Caption} / {row.ReadableText()} übersprungen, value_changed-Skript zu lang");
            }
            return false;
        }

        if (msgRow is not null) {
            Develop.Message(ErrorType.Info, msgRow, ImageCode.Zeile, $"Nr. {currentIndex} (Offen: {_invalidatedRows.Count + 1}): Aktualisiere {tb.Caption} / {row.ReadableText()}");
        }

        DoUpdateRow?.Invoke(masterRow, row, extendedAllowed);
        return true;
    }

    #endregion
}