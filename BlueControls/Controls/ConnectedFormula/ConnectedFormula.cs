// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueBasics.EventArgs;
using BlueControls.PadItems.FunktionsItems_Formular.Abstract;
using System.IO;
using static BlueBasics.ClassesStatic.IO;

namespace BlueControls.Controls.ConnectedFormula;

/// <summary>
/// Formular- bzw. Layout-Datei (.cfo/.bcr) im binären Fragment-Format: Alle
/// Datei-Aktionen (Öffnen, Speichern, Nachladen, Multi-User-Journal) laufen über
/// die zugeordnete SaveableFile-Instanz, Änderungen der Seiten und deren Elemente
/// werden per Fragment-Bubbling hierher gereicht und als Journal-Einträge
/// geschrieben. Dateien im Legacy-Textformat werden beim Laden erkannt; nach
/// Rückfrage werden sie konvertiert — gespeichert wird ausschließlich im neuen Format.
/// </summary>
public sealed class ConnectedFormula : LiveInstanceCache<ConnectedFormula>, ICreateByKey<ConnectedFormula>, IEditable, IReadableTextWithKey, IParseable, IFragmentStoreable, IDisposableExtended {

    #region IFragmentStoreable Empfänger-Typen

    /// <summary>
    /// Empfänger-Typen des eigenen Blockes im Fragment-Format; die Seiten laufen
    /// als Sub*-Sätze mit dem Seiten-Schlüssel.
    /// </summary>
    internal enum ConnectedFormulaFragmentType : byte {
        // 0 ist reserviert (None); Empfänger-Typen müssen ≥ 1 sein.
        ContentCreateDate = 1,
        ContentCreator = 2,
        /// <summary>
        /// Navigation in eine Seite (Content = KeyName der Seite).
        /// </summary>
        Pages = 3
    }

    #endregion

    #region Fields

    private static readonly object _lock = new();

    private static volatile List<string>? _visibleFor_AllUsed;

    /// <summary>
    /// true: Legacy-Dateien (.cfo/.bcr) werden beim Laden ohne Rückfrage automatisch konvertiert.
    /// Schalter für Nicht-UI-Hosts (Stresstest, CLI, Batch); die App fragt den Benutzer.
    /// </summary>
    public static bool ConvertLegacyAutomatically { get; set; }

    private readonly PageCollection _pages;

    #endregion

    #region Constructors

    /// <summary>
    /// Bereitet die Seiten vor. Das Register erhält das Formular erst nach dem Laden.
    /// </summary>
    internal ConnectedFormula(string filename) {
        Filename = filename.NormalizeFile();

        _pages = new(this);
        this.Register(_pages);
    }

    #endregion

    #region Events

    /// <summary>
    /// Ereignis, das beim Bearbeiten der Datei ausgelöst wird.
    /// </summary>
    public event EventHandler<EditingEventArgs>? Editing;

    /// <summary>
    /// Bubbling-Event für Fragment-Änderungen der Seiten und deren Elemente.
    /// </summary>
    public event EventHandler<FragmentChangedEventArgs>? FragmentChanged;

    /// <summary>
    /// Zähler der aktiven Event-Unterdrückungen; die Register-Verdrahtung kaskadiert Suppress/Resume.
    /// </summary>
    public EventSuppressCounter EventSuppressor { get; } = new();

    /// <summary>
    /// Ereignis, das ausgelöst wird, wenn die Datei-Verwaltung neue Daten eingespielt hat.
    /// </summary>
    public event EventHandler? Invalidated;

    /// <summary>
    /// Ereignis, das nach dem Verwerfen der Instanz ausgelöst wird.
    /// </summary>
    public event EventHandler? Disposed;

    #endregion

    #region Properties

    public static string Type => "ConnectedFormula";

    /// <summary>
    /// 0.50 seit 08.03.2024
    /// </summary>
    public static string Version => "0.50";

    public string CaptionForEditor => "Formular";

    /// <summary>
    /// Das Erstellungsdatum der Datei.
    /// </summary>
    public string CreateDate { get; private set; } = string.Empty;

    /// <summary>
    /// Der Ersteller der Datei.
    /// </summary>
    public string Creator { get; private set; } = string.Empty;

    /// <summary>
    /// Der vollständige Dateipfad.
    /// </summary>
    public string Filename { get; private set; } = string.Empty;

    /// <summary>
    /// Gibt an, ob die Rohdaten bereits verarbeitet sind.
    /// </summary>
    public bool IsParsed { get; private set; }

    /// <summary>
    /// IHasKeyName: Entspricht dem Dateinamen in UpperCase.
    /// </summary>
    public string KeyName => Filename.ToUpperInvariant();

    /// <summary>
    /// Die zugeordnete Datei-Verwaltung; null, wenn die Datei im Legacy-Format
    /// nur gelesen wird (Konvertierung abgelehnt).
    /// </summary>
    private SaveableFile? Saveable { get; set; }

    /// <summary>
    /// True, wenn die Datei ohne Datei-Verwaltung nur gelesen wird (Legacy-Format,
    /// Konvertierung abgelehnt); Bearbeitung und Speichern sind dann nicht möglich.
    /// </summary>
    public bool IsReadOnly => Saveable is null;

    /// <summary>
    /// Endgültiger Schreibschutz der Datei-Verwaltung; false im Legacy-Nur-Lesen-Fall.
    /// </summary>
    public bool ReadOnly => Saveable?.ReadOnly ?? false;

    /// <summary>
    /// True, wenn noch ungespeicherte Änderungen ausständig sind; false im Legacy-Nur-Lesen-Fall.
    /// </summary>
    public bool SaveRequired => Saveable?.SaveRequired ?? false;

    /// <summary>
    /// Schreibgeschützte Ansicht der Änderungs-Historie der Datei-Verwaltung; leer im Legacy-Nur-Lesen-Fall.
    /// </summary>
    public IReadOnlyList<FragmentRecord> Undos => Saveable?.Undos ?? [];

    /// <summary>
    /// Die beim letzten Laden gelesene VersionTag-Kennung; ohne geladenen Satz leer
    /// (das Formular schreibt keinen Versions-Satz).
    /// </summary>
    public string LoadedVersion { get => Saveable?.LoadedVersion ?? string.Empty; set { } }

    /// <summary>
    /// Wartet, bis laufende Speicher-/Lade-Operationen der Datei-Verwaltung abgeschlossen sind;
    /// No-Op im Legacy-Nur-Lesen-Fall.
    /// </summary>
    public void WaitDiskOperationFinished() => Saveable?.WaitDiskOperationFinished();

    public string QuickInfo => string.Empty;

    /// <summary>
    /// True, wenn die Instanz verworfen wurde.
    /// </summary>
    public bool IsDisposed { get; private set; }

    #endregion

    #region IFragmentStoreable

    /// <summary>
    /// Reicht eine Änderung weiter; Seiten-Änderungen bekommen den Pages-Segmenteintrag
    /// vorangestellt, den Item-Nav-Satz mit dem Seiten-Schlüssel stellt die Sammlung selbst.
    /// </summary>
    public void ChildFragmentChanged(object? sender, FragmentChangedEventArgs e) {
        if (IsDisposed) { return; }

        // Die Sammlung stellt den Item-Nav-Satz mit dem Seiten-Schlüssel.
        if (e.TypeSelector is (byte)FragmentTagType.ItemAdd or (byte)FragmentTagType.ItemRemove) { Invalidate_VisibleFor_AllUsed(); }
        OnFragmentChanged(e.WithNavigation(ConnectedFormulaFragmentType.Pages, string.Empty));
    }

    /// <summary>
    /// Löst das FragmentChanged-Event aus und reicht die Änderung an die
    /// Datei-Verwaltung weiter: Journal-Eintrag schreiben, Speicherstand als geändert
    /// markieren. Schlägt der Schrieb fehl, wird das Formular eingefroren —
    /// Änderungen ohne sicheren Journal-Satz dürfen nicht weiterlaufen.
    /// Während einer Unterdrückung ist die Methode eine No-Op.
    /// </summary>
    public void OnFragmentChanged(FragmentChangedEventArgs e) {
        if (IsDisposed || EventSuppressor.IsSuppressed) { return; }

        if (Saveable is { } s) {
            _ = s.LogUndoEntry(e.UndoRecords());
        }

        FragmentChanged?.Invoke(this, e);
    }

    /// <summary>
    /// Schreibt den eigenen Block: Kopf-Angaben und die Seiten-Sammlung als Segmenteintrag.
    /// </summary>
    public bool SerializeCore(Stream stream, int depth) {
        if (IsDisposed) { return false; }

        var allok = true;
        allok &= FragmentRecord.Append(stream, depth, ConnectedFormulaFragmentType.ContentCreateDate, CreateDate);
        allok &= FragmentRecord.Append(stream, depth, ConnectedFormulaFragmentType.ContentCreator, Creator);
        allok &= FragmentRecord.Append(stream, depth, ConnectedFormulaFragmentType.Pages, _pages);

        return allok;
    }

    /// <summary>
    /// Verarbeitet den eigenen Block: Kopf-Angaben und den Seiten-Segmenteintrag.
    /// </summary>
    public bool DeserializeThis(Stream stream, FragmentRecord record) {
        switch ((ConnectedFormulaFragmentType)record.LeafType) {
            case ConnectedFormulaFragmentType.ContentCreateDate:
                CreateDate = record.StringContent;
                return true;

            case ConnectedFormulaFragmentType.ContentCreator:
                Creator = record.StringContent;
                return true;

            case ConnectedFormulaFragmentType.Pages:
                return _pages.Deserialize(stream, record.Depth + 1);

            default:
                // Unbekannter Blatt-Typ — Satz überspringen
                return true;
        }
    }

    /// <summary>
    /// Reicht den Undo-History-Block an die Änderungs-Historie der Datei-Verwaltung weiter;
    /// ohne eine wird der Block still konsumiert, damit der Stream nicht versetzt weiterliest.
    /// </summary>
    public void DeserializeUndo(Stream stream, int depth) {
        if (Saveable is { } saveable) {
            saveable.DeserializeUndo(stream, depth);
        } else {
            stream.SkipBlock(depth);
        }
    }

    /// <summary>
    /// Reicht einen standardisierten Kopf-Blatt-Wert (Passwort, Versions-Tag) an die
    /// Datei-Verwaltung weiter; ohne eine wird der Satz still konsumiert (true).
    /// </summary>
    public bool DeserializeHeadLeaf(FragmentRecord record) => Saveable?.DeserializeHeadLeaf(record) ?? false;

    /// <summary>
    /// Übernimmt die Kopf-Angaben und die Seiten aus der Quelle.
    /// </summary>
    public string Update(IFragmentStoreable source, string comment) {
        if (source is not ConnectedFormula scf) { return "Quelltyp ungültig"; }

        CreateDate = scf.CreateDate;
        Creator = scf.Creator;
        return _pages.Update(scf.Pages, ChangeFlags.None, "Update aus Quell-Formel");
    }

    #endregion

    #region Methods

    /// <summary>
    /// Holt eine bestehende oder erzeugt eine neue ConnectedFormula-Instanz für
    /// den angegebenen Dateipfad; die Datei wird im Schutz des Per-Key-Locks
    /// geladen.
    /// </summary>
    public static ConnectedFormula? Get(string filename) {
        if (filename is not { Length: > 0 }) { return null; }

        var path = filename.NormalizeFile();
        return GetOrCreate(path, Create, true) is { IsDisposed: false } cf && string.Equals(cf.Filename, path, StringComparison.OrdinalIgnoreCase) ? cf : null;
    }

    /// <summary>
    /// Factory für LiveInstanceCache{T}.GetOrCreate; lädt die Datei direkt —
    /// das Laden läuft damit im Per-Key-Lock und ist gegen parallele Aufrufe
    /// gesichert.
    /// </summary>
    public static ConnectedFormula? Create(string key) {
        var cf = new ConnectedFormula(key);
        try {
            cf.EnsureLoaded();
        } catch {
            cf.Dispose();
            throw;
        }
        if (cf.IsParsed) { return cf; }
        cf.Dispose();
        return null;
    }

    /// <summary>
    /// Stößt das Speichern aller Formulare als Fire-and-Forget-Hintergrund-Tasks
    /// an und kehrt sofort zurück. Warten ist nur beim Beenden und an kritischen
    /// Punkten nötig — dort über WaitAllSaved().
    /// </summary>
    public static void SaveAll() {
        foreach (var cf in AllInstances()) {
            if (cf.SaveRequired) { _ = cf.Save(); }
        }
    }

    /// <summary>
    /// Wartet auf alle laufenden Formular-Speicher-Tasks — für das Beenden und
    /// andere kritische Punkte.
    /// </summary>
    public static void WaitAllSaved() {
        foreach (var cf in AllInstances()) {
            cf.Saveable?.WaitDiskOperationFinished();
        }
    }

    /// <summary>
    /// Disposed alle lebenden Formular-Instanzen. Wird beim Herunterfahren der Anwendung aufgerufen.
    /// </summary>
    public static void DisposeAll() {
        foreach (var cf in AllInstances()) {
            try { cf.Dispose(); } catch { }
        }
    }

    /// <summary>
    /// Lädt Änderungen anderer Benutzer nach — Abfrage an die Datei-Verwaltung.
    /// </summary>
    public bool Refresh() => Saveable?.Refresh(false) ?? true;

    /// <summary>
    /// Speichert die Datei über die Datei-Verwaltung; vorab laufen die
    /// Standard-Reparaturen — bewusst nicht ereignisgeschützt, damit Lücken
    /// als Journal-Einträge erfasst werden und Laden und Speichern denselben
    /// Inhalt erzeugen.
    /// </summary>
    public OperationResult Save() {
        if (IsDisposed) { return OperationResult.Failed("Objekt bereits verworfen."); }

        if (Saveable is not { } s) { return OperationResult.Failed("Datei im Legacy-Format — bitte konvertieren."); }
        if (s.ReadOnly) { return OperationResult.Failed("Das Formular ist schreibgeschützt."); }

        EnsureCreateStamps();

        Repair();

        return s.Save();
    }

    /// <summary>
    /// Markiert den Speicherstand als geändert, ohne einen Journal-Eintrag zu schreiben; die nächste Speicherung schreibt den aktuellen Stand.
    /// </summary>
    public void MarkChanged() => Saveable?.MarkChanged();

    /// <summary>
    /// Schreibt den aktuellen Inhalt als neue Datei; die bisherige Datei bleibt erhalten.
    /// </summary>
    public OperationResult SaveAs(string filename) {
        if (IsDisposed) { return OperationResult.Failed("Objekt bereits verworfen."); }
        if (filename is not { Length: > 0 }) { return OperationResult.Failed("Kein Dateiname angegeben."); }

        var target = filename.NormalizeFile();

        if (Saveable is { } s && string.Equals(s.Filename, target, StringComparison.OrdinalIgnoreCase)) { return Save(); }

        if (Saveable is { DeleteAllowed: false } || IsFreezed) { return OperationResult.Failed("Das Formular konnte nicht vollständig geladen werden."); }
        var reserved = SaveableFile.ReserveNewDataFolder(target);
        if (reserved.IsFailed) { return reserved; }

        // Die bisherige Verwaltung bleibt bis zum erfolgreichen Speichern erhalten.
        Saveable?.WaitDiskOperationFinished();
        EnsureCreateStamps();
        Repair();
        var previous = Saveable;
        var lastChange = previous?.ChangeCount;
        var newSaveable = new SaveableFile(target);
        newSaveable.Bind(this);
        var r = newSaveable.Save();
        newSaveable.WaitDiskOperationFinished();
        if (r.IsFailed || newSaveable.SaveRequired || newSaveable.ReadOnly || IsDisposed ||
            previous != Saveable || lastChange != previous?.ChangeCount || previous is { DeleteAllowed: false } || !LiveInstances.TryAdd(target, this)) {
            newSaveable.Dispose();
            return r.IsFailed ? r : OperationResult.Failed("Speichern nicht abgeschlossen: " + target);
        }

        LiveInstances.TryRemove(new KeyValuePair<string, ConnectedFormula>(Filename, this));
        Filename = target;
        CreateSaveable(newSaveable);
        previous?.Dispose();
        return r;
    }

    /// <summary>
    /// Konvertiert eine Datei im Legacy-Textformat ohne Rückfrage: Der Inhalt wird geladen und als
    /// neue Datei im Fragment-Format unter dem Zielpfad gespeichert; die Quelldatei bleibt unverändert.
    /// </summary>
    public static OperationResult SaveAsNewFormat(string legacyFilename, string targetFilename) {
        if (legacyFilename is not { Length: > 0 } || !FileExists(legacyFilename)) { return OperationResult.Failed("Quelldatei fehlt: " + legacyFilename); }
        if (targetFilename is not { Length: > 0 }) { return OperationResult.Failed("Kein Zielpfad angegeben."); }

        if (FileExists(targetFilename)) { return OperationResult.Failed("Zieldatei existiert bereits: " + targetFilename); }

        var cf = new ConnectedFormula(legacyFilename);

        try {
            if (ReadAllBytes(legacyFilename, 10).Value is not byte[] bytes || !cf.LoadLegacyContent(bytes)) {
                return OperationResult.Failed("Formular konnte nicht geladen werden: " + legacyFilename);
            }

            var r = cf.SaveAs(targetFilename);

            cf.Saveable?.WaitDiskOperationFinished();

            return r;
        } finally {
            cf.Dispose();
        }
    }

    public static void Invalidate_VisibleFor_AllUsed() {
        lock (_lock) {
            _visibleFor_AllUsed = null;
        }
    }

    public static List<string> VisibleFor_AllUsed() {
        // Der Cache wird erst mit der vollständigen Liste veröffentlicht.
        if (_visibleFor_AllUsed is { } cached) { return cached; }

        lock (_lock) {
            if (_visibleFor_AllUsed is { } current) { return current; }

            var tempResult = new HashSet<string>(StringComparer.Ordinal);
            var hasPages = false;
            foreach (var cf in LiveInstances.Values) {
                if (cf.IsDisposed) { continue; }
                foreach (var icp in cf._pages) {
                    if (icp is CollectionPadItem { IsDisposed: false } page) {
                        hasPages = true;
                        page.VisibleFor_AllUsed(tempResult);
                    }
                }
            }

            if (hasPages) {
                tempResult.Add(Administrator);
                tempResult.Add(Everybody);
                tempResult.Add("#User: " + UserName);
                tempResult.UnionWith(TableView.Permission_AllUsed(false));
            }

            return _visibleFor_AllUsed = Table.RepairUserGroups(tempResult);
        }
    }

    public CollectionPadItem AddPage(string headname) {
        // Ein Gitterkästchen in mm - konsistent zum Repair der Seiten.
        var gridMm = PixelToMm(AutosizableExtension.GridSize, CollectionPadItem.Dpi);

        var p = new CollectionPadItem {
            Caption = headname,
            Breite = 100 * gridMm,
            Höhe = 100 * gridMm,
            GridShow = gridMm,
            GridSnap = gridMm
        };

        var it = new RowEntryPadItem();
        p.Add(it);

        // Parent und Journal-Blatt übernimmt die Sammlung.
        _ = _pages.Add(p);

        return p;
    }

    /// <summary>
    /// Die Seiten des Formulars; beim Zugriff wird die Datei auf Bedarf geladen.
    /// </summary>
    public PageCollection Pages {
        get {
            EnsureLoaded();

            return _pages;
        }
    }

    /// <summary>
    /// Löst das Editing-Ereignis aus und liefert, ob die Datei gerade bearbeitet wird.
    /// </summary>
    public bool IsEditing() {
        if (Editing is null) { return false; }
        var e = new EditingEventArgs();

        OnEditing(e);

        return e.Editing;
    }

    public string ReadableText() => !string.IsNullOrWhiteSpace(Filename) ? Filename.FileNameWithoutSuffix() : string.Empty;

    public QuickImage? SymbolForReadableText() => !string.IsNullOrWhiteSpace(Filename) ? QuickImage.Get(ImageCode.Diskette, 16) : QuickImage.Get(ImageCode.Warnung, 16);

    /// <summary>
    /// Liefert die dateibezogenen Gründe, warum die Datei aktuell nicht bearbeitet
    /// werden kann; ohne Datei-Verwaltung (Legacy nur gelesen) bleibt sie gesperrt.
    /// </summary>
    public string IsNowEditable() {
        if (IsDisposed) { return "Verworfen."; }

        if (IsFreezed) { return "Formular eingefroren: " + FreezedReason; }

        if (Saveable is not { } s) { return "Datei im Legacy-Format — Konvertierung erforderlich."; }

        if (s.ReadOnly) { return "Die Datei ist schreibgeschützt."; }

        return s.EditableError(false);
    }

    /// <summary>
    /// Grund des eingefrorenen Zustands; leer, wenn das Formular frei ist.
    /// Ein Freeze ist endgültig — nur noch Ansicht möglich.
    /// </summary>
    public string FreezedReason { get; private set; } = string.Empty;

    /// <summary>
    /// True, wenn das Formular eingefroren ist (nur noch Ansicht möglich).
    /// </summary>
    public bool IsFreezed => !string.IsNullOrEmpty(FreezedReason);

    /// <summary>
    /// Friert das Formular komplett ein, nur noch Ansicht möglich. Der Freeze-Grund
    /// wird formularseitig gehalten; Schreibschutz und das Schließen der Schreib-
    /// Handles übernimmt die Datei-Verwaltung.
    /// </summary>
    /// <param name="reason"></param>
    public void Freeze(string reason) {
        if (string.IsNullOrEmpty(reason)) { reason = "Eingefroren"; }

        if (!IsFreezed) {
            Develop.Message(ErrorType.Info, this, ImageCode.Formel, $"Formular {KeyName} wird eingefroren: {reason}");
        }

        Saveable?.SetReadOnly();

        FreezedReason = reason;
    }

    /// <summary>
    /// Gibt alle bekannten Formulare zurück - außer die in notAllowedChilds.
    /// </summary>
    internal List<ListItem> AllKnownChilds(IReadOnlyList<string> notAllowedChilds) {
        List<ListItem> list = [];

        if (FileExists(Filename)) {
            foreach (var thisf in GetFiles(Filename.FilePath(), "*.cfo", System.IO.SearchOption.TopDirectoryOnly)) {
                if (!notAllowedChilds.Contains(thisf)) {
                    list.Add(ItemOf(thisf.FileNameWithoutSuffix(), thisf, ImageCode.Diskette));
                }
            }
        }

        foreach (var thisf in LiveInstances.Values) {
            if (!notAllowedChilds.Contains(thisf.Filename)) {
                if (list.GetByKey(thisf.Filename) is null) {
                    list.Add(ItemOf(thisf.Filename.FileNameWithoutSuffix(), thisf.Filename, ImageCode.Diskette));
                }
            }
        }

        foreach (var icpi in _pages) {
            if (icpi is CollectionPadItem { IsDisposed: false, HasItems: true } page && !notAllowedChilds.Contains(page.KeyName) && !page.IsHead()) {
                list.Add(ItemOf(page));
            }
        }

        return list;
    }

    /// <summary>
    /// Verarbeitet ein Schlüssel-Wert-Paar des Legacy-Textformats; dient nur noch
    /// dem Laden bestehender Dateien — gespeichert wird ausschließlich im Fragment-Format.
    /// </summary>
    public bool ParseThis(string key, string value) {
        switch (key) {
            case "type":
            case "version":
                return true;

            case "createdate":
                CreateDate = value.FromNonCritical();
                return true;

            case "createname":
                Creator = value.FromNonCritical();
                return true;

            case "page":
            case "paditemdata":
                var container = new CollectionPadItem();
                container.Parse(value.FromNonCritical());

                // Altes Container-Format: direkte Kinder sind ausschließlich
                // ItemCollection → als einzelne Pages übernehmen.
                // Sonst den Container selbst als eine Page behandeln.
                if (container.Any() && container.All(it => it is CollectionPadItem)) {
                    foreach (var child in container.ToList()) {
                        if (child is CollectionPadItem { IsDisposed: false } page) {
                            container.Remove(child);
                            _ = _pages.Add(page);
                        }
                    }
                } else {
                    _ = _pages.Add(container);
                }
                return true;

            case "databasefiles":
            case "tablefiles":
            case "notallowedchilds":
            case "lastusedid":
            case "events":
            case "variables":
                return true;
        }

        return false;
    }

    /// <summary>
    /// Nachbereitung des Legacy-Ladens; die Reparaturen laufen beim Fragment-Laden
    /// über die Loaded-Behandlung der Datei-Verwaltung.
    /// </summary>
    public bool ParseFinished() => true;

    /// <summary>
    /// Liefert die serialisierbaren Elemente im Legacy-Textformat; nur noch für
    /// die Schnittstelle — gespeichert wird ausschließlich im Fragment-Format.
    /// </summary>
    public List<string> ParseableItems() {
        if (IsDisposed) { return []; }
        List<string> result = [];

        result.ParseableAdd("Type", Type);
        result.ParseableAdd("Version", Version);
        result.ParseableAdd("CreateDate", CreateDate);
        result.ParseableAdd("CreateName", Creator);

        foreach (var p in _pages) {
            if (!p.IsDisposed) {
                result.ParseableAdd("Page", p as IStringable);
            }
        }

        return result;
    }

    /// <summary>
    /// Stellt sicher, dass die Datei geladen ist: Neue Dateien erhalten eine
    /// Datei-Verwaltung mit Erstanlage, bestehende werden im Fragment-Format
    /// geladen; Dateien im Legacy-Textformat werden konvertiert (automatisch
    /// oder nach Rückfrage) oder nur gelesen.
    /// </summary>
    private void EnsureLoaded() {
        if (IsParsed || IsDisposed) { return; }

        var read = ReadAllBytes(Filename, 5);
        if (read.FailedReason == FileMissing) {
            // Der erste Snapshot enthält die reparierten Seiten.
            if (SaveableFile.ReserveNewDataFolder(Filename).IsFailed) { return; }
            var s = new SaveableFile(Filename);
            s.Bind(this);
            CreateSaveable(s);
            if (s.WriteHeadFile(false) is null) { return; }
            var result = Save();
            s.WaitDiskOperationFinished();
            if (result.IsFailed || s.SaveRequired || s.ReadOnly) { IsParsed = false; }
            return;
        }

        if (read.Value is not byte[] bytes || bytes.Length == 0) { return; }
        if (SaveableFile.HasValidHead(bytes)) {
            LoadSaveable(bytes);
            return;
        }

        // Nur lesbare Legacy-Dateien dürfen konvertiert werden.
        if (bytes[0] != FragmentRecord.StandardStorageType && LoadLegacyContent(bytes) && ConvertLegacyAutomatically) {
            ConvertLegacyToNewFormat(bytes);
        }
    }



    /// <summary>
    /// Liest den Legacy-Text der Datei in die Objektstruktur (ohne Datei-Verwaltung).
    /// Ältere Layout-Dateien mit einem einzelnen ITEMCOLLECTION-Root (.bcr) werden als eine Seite übernommen.
    /// </summary>
    private bool LoadLegacyContent(byte[] bytes) {
        var c = DecodeText(bytes, Win1252);

        // Ältere Layout-Dateien: Der Root ist direkt eine Seite (ITEMCOLLECTION) statt eines Formulars.
        if (ParseableItem.NewByParsing<CollectionPadItem>(c) is { IsDisposed: false } page) {
            _ = _pages.Add(page);
            IsParsed = true;
            return true;
        }

        // Bei nicht lesbarem Inhalt kein leeres Ersatzformular erzeugen.
        if (c.GetAllTags() is not { Count: > 0 } tags ||
            !tags.Exists(static t => t.Key is "page" or "paditemdata" ||
                t.Key == "type" && string.Equals(t.Value, Type, StringComparison.OrdinalIgnoreCase)) ||
            !this.Parse(tags)) { return false; }

        IsParsed = true;
        return true;
    }

    /// <summary>
    /// Sichert ein Legacy-Formular vor der Konvertierung und veröffentlicht den Kopf zuletzt.
    /// </summary>
    private void ConvertLegacyToNewFormat(byte[] bytes) {
        if (Develop.AllReadOnly || DirectoryExists(Path.ChangeExtension(Filename, null))) { return; }
        var backup = Filename + ".bak";
        if (WriteAllBytes(backup, bytes, false, false).IsFailed &&
            (ReadAllBytes(backup, 5).Value is not byte[] saved || !bytes.AsSpan().SequenceEqual(saved))) { return; }

        EnsureCreateStamps();
        Repair();
        var s = new SaveableFile(Filename);
        s.Bind(this);
        // Bei einem Fehler bleibt die ursprüngliche Datei die Ladegrundlage.
        if (s.RenewBaseSnapshot().Length > 0 || ReadAllBytes(Filename, 5).Value is not byte[] current ||
            !bytes.AsSpan().SequenceEqual(current) || s.WriteHeadFile(true) is null) {
            s.Dispose();
            return;
        }

        CreateSaveable(s);
        _ = Save();
        s.WaitDiskOperationFinished();
    }

    /// <summary>
    /// Verbindet die Datei-Verwaltung mit dem Formular.
    /// </summary>
    private void CreateSaveable(SaveableFile newSaveable) {

        newSaveable.Loading += Saveable_Loading;
        newSaveable.Loaded += Saveable_Loaded;
        newSaveable.InvalidateView += Saveable_InvalidateView;
        newSaveable.Freeze += Saveable_Freeze;

        Saveable = newSaveable;
    }

    /// <summary>
    /// Erstellt bei Bedarf die Datei-Verwaltung und lädt die Datei. Die Seiten-Items
    /// schalten sich beim Parsen selbst stumm (ISupportInitialize), die Aufnahme
    /// läuft ohne Journal (ChangeFlags.None).
    /// </summary>
    private void LoadSaveable(byte[] head) {
        var s = Saveable ?? new SaveableFile(Filename);
        if (Saveable is null) {
            s.Bind(this);
            CreateSaveable(s);
        }
        s.LoadFromFile(Filename, false, head);
        if (!s.MainLoadDone) { IsParsed = false; }
    }

    /// <summary>
    /// Füllt Erstellungs-Stempel, sofern noch keine vorhanden sind.
    /// </summary>
    private void EnsureCreateStamps() {
        if (CreateDate is not { Length: > 0 }) { CreateDate = DateTime.UtcNow.ToString7(); }
        if (Creator is not { Length: > 0 }) { Creator = UserName; }
    }

    /// <summary>
    /// Stellt die Head-Seite sicher und repariert die Seiten samt Elementen.
    /// </summary>
    public void Repair() {
        IsParsed = true;

        if (_pages.Count == 0) {
            AddPage("Head");
        }

        _pages.Repair();
    }

    /// <summary>
    /// Ruft das Editing-Ereignis auf.
    /// </summary>
    private void OnEditing(EditingEventArgs e) => Editing?.Invoke(this, e);

    /// <summary>
    /// Meldet den Abschluss eines Ladevorgangs: die Standard-Reparaturen laufen.
    /// </summary>
    private void Saveable_Loaded(object? sender, SaveableFileLoadedEventArgs e) {
        if (IsDisposed) { return; }

        Invalidate_VisibleFor_AllUsed();
        Repair();
        EnsureCreateStamps();
    }

    /// <summary>
    /// Meldet frisch eingespielte Daten an die Ansichten weiter.
    /// </summary>
    private void Saveable_InvalidateView(object? sender, System.EventArgs e) {
        if (IsDisposed) { return; }
        Invalidated?.Invoke(this, e);
    }

    private void Saveable_Loading(object? sender, System.EventArgs e) {
        // Bewusst leer: der Lade-Beginn braucht keine Reaktion.
    }

    /// <summary>
    /// Friert das Formular ein, wenn die Datei-Verwaltung einen kritischen Fehler
    /// meldet; der konkrete Grund kommt aus der Datei-Verwaltung.
    /// </summary>
    private void Saveable_Freeze(object? sender, SaveableFileFreezeEventArgs e) {
        if (IsDisposed) { return; }

        Freeze(e.Reason);
    }

    /// <summary>
    /// Räumt die Seiten ab: Verdrahtung lösen, Seiten verwerfen, Sammlung verwerfen.
    /// </summary>
    private void ClearPages() {
        foreach (var page in _pages) {
            _ = _pages.Remove(page, ChangeFlags.None);
            page.Dispose();
        }

        _pages.Dispose();
    }

    #endregion

    #region Dispose

    /// <summary>
    /// Gibt alle Ressourcen frei; die Datei-Verwaltung schließt ihre Journale danach.
    /// </summary>
    public void Dispose() {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Standard-Dispose-Ablauf: idempotent, meldet IsDisposed und gibt die Inhalte frei.
    /// </summary>
    private void Dispose(bool disposing) {
        if (IsDisposed) { return; }
        if (disposing) { Saveable?.WaitDiskOperationFinished(); }
        IsDisposed = true;

        if (!disposing) { return; }

        Saveable?.Dispose();
        Saveable = null;

        // Fragment-Bubbling der Seiten abmelden, bevor die Seiten verworfen werden.
        this.Unregister(_pages);

        Editing = null;
        FragmentChanged = null;
        Invalidated = null;

        ClearPages();

        LiveInstances.TryRemove(new KeyValuePair<string, ConnectedFormula>(Filename, this));
        Invalidate_VisibleFor_AllUsed();

        OnDisposed();
    }

    /// <summary>
    /// Löst das Disposed-Ereignis aus.
    /// </summary>
    private void OnDisposed() => Disposed?.Invoke(this, System.EventArgs.Empty);

    #endregion
}
