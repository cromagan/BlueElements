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

    private static List<string>? _visibleFor_AllUsed;

    /// <summary>
    /// true: Legacy-Dateien (.cfo/.bcr) werden beim Laden ohne Rückfrage automatisch konvertiert.
    /// Schalter für Nicht-UI-Hosts (Stresstest, CLI, Batch); die App fragt den Benutzer.
    /// </summary>
    public static bool ConvertLegacyAutomatically { get; set; }

    private readonly PageCollection _pages;

    #endregion

    #region Constructors

    /// <summary>
    /// Erstellt eine neue ConnectedFormula-Instanz für den angegebenen Dateipfad
    /// und registriert sie im Live-Register. Das Laden geschieht über die Factory
    /// Create im Schutz des Per-Key-Locks.
    /// </summary>
    internal ConnectedFormula(string filename) {
        Filename = filename.NormalizeFile();
        LiveInstances[Filename] = this;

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

        // Nur _pages ist als Fragment-Kind verdrahtet; den Item-Nav-Satz
        // mit dem Seiten-Schlüssel stellt die Sammlung selbst.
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
        if (IsDisposed) { return true; }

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

        return GetOrCreate(filename, Create) is { IsDisposed: false } cf ? cf : null;
    }

    /// <summary>
    /// Factory für LiveInstanceCache{T}.GetOrCreate; lädt die Datei direkt —
    /// das Laden läuft damit im Per-Key-Lock und ist gegen parallele Aufrufe
    /// gesichert.
    /// </summary>
    public static ConnectedFormula Create(string key) {
        var cf = new ConnectedFormula(key);
        cf.EnsureLoaded();
        return cf;
    }

    /// <summary>
    /// Stößt das Speichern aller Formulare als Fire-and-Forget-Hintergrund-Tasks
    /// an und kehrt sofort zurück. Warten ist nur beim Beenden und an kritischen
    /// Punkten nötig — dort über WaitAllSaved().
    /// </summary>
    public static void SaveAll() {
        foreach (var cf in AllInstances()) {
            _ = cf.Save();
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

        if (FileExists(target)) { return OperationResult.Failed("Zieldatei existiert bereits: " + target); }

        // Alte Verwaltung schließen; die Seiten bleiben vollständig im Speicher.
        Saveable?.Dispose();
        Saveable = null;

        LiveInstances.TryRemove(new KeyValuePair<string, ConnectedFormula>(Filename, this));

        Filename = target;
        LiveInstances[Filename] = this;

        var newSaveable = CreateSaveable();

        newSaveable.WriteHeadFile();
        newSaveable.SaveRequired = true;

        var r = Save();

        newSaveable.WaitDiskOperationFinished();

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
            _ = cf.LoadLegacyContent();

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
        // Erster Check ohne Lock für die Performance (Double-Check Locking Prinzip)
        if (_visibleFor_AllUsed is not null) { return _visibleFor_AllUsed; }

        lock (_lock) {
            // Zweiter Check innerhalb des Locks, falls ein anderer Thread gerade fertig geworden ist
            if (_visibleFor_AllUsed is not null) { return _visibleFor_AllUsed; }

            List<string> tempResult = []; // Lokale Liste, um den Cache erst am Ende zu füllen

            foreach (var cf in LiveInstances.Values) {
                if (cf is not { IsDisposed: false } thisCf) { continue; }

                foreach (var icp in thisCf._pages) {
                    if (icp is { IsDisposed: false }) {
                        tempResult.AddRange(icp.VisibleFor_AllUsed());
                    }
                }
            }

            _visibleFor_AllUsed = tempResult.SortedDistinctList();
            return _visibleFor_AllUsed;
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

    public List<string> AllPages() {
        var p = new List<string>();

        foreach (var thisp in _pages) {
            if (thisp is { IsDisposed: false, HasItems: true }) {
                p.AddIfNotExists(thisp.Caption);
            }
        }

        return p;
    }

    /// <summary>
    /// Liefert die Seite zum Schlüssel oder zur Beschriftung; das Laden erfolgt auf Bedarf.
    /// </summary>
    public CollectionPadItem? GetPage(string keyOrCaption) {
        EnsureLoaded();

        if (_pages.GetByKey(keyOrCaption) is { } page) { return page; }

        foreach (var icp in _pages) {
            if (icp is not { IsDisposed: false }) { continue; }
            if (string.Equals(icp.Caption, keyOrCaption, StringComparison.OrdinalIgnoreCase)) { return icp; }
        }

        return null;
    }

    public IReadOnlyList<CollectionPadItem> Pages {
        get {
            EnsureLoaded();
            return _pages.ToList();
        }
    }

    /// <summary>
    /// Löst das Editing-Ereignis aus und liefert, ob die Datei gerade bearbeitet wird.
    /// </summary>
    public bool IsEditing() {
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
            if (icpi is { IsDisposed: false, HasItems: true } && !notAllowedChilds.Contains(icpi.KeyName) && !icpi.IsHead()) {
                list.Add(ItemOf(icpi));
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

        if (!FileExists(Filename)) {
            // Neue Datei: die Verwaltung legt Kopf und Arbeitsordner an, der Stand
            // entsteht aus den Reparaturen (Loaded-Behandlung) und wird sofort gesichert.
            var s = LoadSaveable(false);

            if (s is null) { return; }

            // Die Erstanlage behält ihren Konstruktor-Impuls; der Snapshot schreibt
            // den reparierten Stand als Basis für spätere Journale.
            _ = Save();
            s.WaitDiskOperationFinished();
            return;
        }

        if (SaveableFile.HasValidHead(Filename)) {
            _ = LoadSaveable(false);
            return;
        }

        // Legacy-Format: konvertieren (automatisch oder nach Rückfrage); sonst nur lesen.
        if (ConvertLegacyAutomatically) {
            _ = LoadLegacyContent();
            ConvertLegacyToNewFormat();
            return;
        }

        _ = LoadLegacyContent();
    }



    /// <summary>
    /// Liest den Legacy-Text der Datei in die Objektstruktur (ohne Datei-Verwaltung).
    /// Ältere Layout-Dateien mit einem einzelnen ITEMCOLLECTION-Root (.bcr) werden als eine Seite übernommen.
    /// </summary>
    private bool LoadLegacyContent() {
        var c = ReadAllText(Filename, Win1252);

        // Ältere Layout-Dateien: Der Root ist direkt eine Seite (ITEMCOLLECTION) statt eines Formulars.
        if (ParseableItem.NewByParsing<CollectionPadItem>(c) is { IsDisposed: false } page) {
            _ = _pages.Add(page);
            IsParsed = true;
            return true;
        }

        if (!this.Parse(c)) {
            // Leer oder nicht parsebar: die Reparaturen erzeugen einen brauchbaren Stand.
            Repair();
        }

        IsParsed = true;
        return true;
    }

    /// <summary>
    /// Konvertiert den im Speicher befindlichen Legacy-Stand in das Fragment-Format:
    /// Nach einer Sicherungskopie wird die Kopf-Datei neu geschrieben und der
    /// komplette Stand als erster Snapshot gesichert.
    /// </summary>
    private void ConvertLegacyToNewFormat() {
        _ = FileCopy(Filename, Filename + ".bak", true);

        var s = CreateSaveable();

        s.WriteHeadFile();

        s.SaveRequired = true;

        _ = Save();

        s.WaitDiskOperationFinished();

        // Fehlgeschlagene Erstanlagen übernehmen den Kopf-Stand regulär; im
        // Regelfall ist der Aufruf ein No-Op (Erstanlage setzt MainLoadDone).
        _ = LoadSaveable(false);
    }

    /// <summary>
    /// Erstellt und verdrahtet die Datei-Verwaltung; ein bereits vorhandene wird zurückgegeben.
    /// </summary>
    private SaveableFile CreateSaveable() {
        if (Saveable is { } s) { return s; }

        var newSaveable = new SaveableFile(Filename);
        newSaveable.Bind(this);

        newSaveable.Loading += Saveable_Loading;
        newSaveable.Loaded += Saveable_Loaded;
        newSaveable.InvalidateView += Saveable_InvalidateView;
        newSaveable.Freeze += Saveable_Freeze;

        Saveable = newSaveable;
        return newSaveable;
    }

    /// <summary>
    /// Erstellt bei Bedarf die Datei-Verwaltung und lädt die Datei. Die Seiten-Items
    /// schalten sich beim Parsen selbst stumm (ISupportInitialize), die Aufnahme
    /// läuft ohne Journal (ChangeFlags.None).
    /// </summary>
    private SaveableFile? LoadSaveable(bool setreadonly) {
        var s = CreateSaveable();

        s.LoadFromFile(Filename, setreadonly);

        return s;
    }

    /// <summary>
    /// Füllt Erstellungs-Stempel, sofern noch keine vorhanden sind.
    /// </summary>
    private void EnsureCreateStamps() {
        if (CreateDate is not { Length: > 0 }) { CreateDate = DateTime.UtcNow.ToString7(); }
        if (Creator is not { Length: > 0 }) { Creator = UserName; }
    }

    /// <summary>
    /// Stellt die Konsistenz des Formulars her: Default-Head sicherstellen, die
    /// Seiten samt Elemente per Kette reparieren und die Receiver neu verdrahten.
    /// </summary>
    public void Repair() {
        IsParsed = true;

        if (_pages.Count == 0) {
            AddPage("Head");
        }

        _pages.Repair();

        RepairRecivers();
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
        foreach (var page in _pages.ToList()) {
            _ = _pages.Remove(page.KeyName);
            page.Dispose();
        }

        _pages.Dispose();
    }

    private void RepairReciver(CollectionPadItem icpi) {
        foreach (var thisIt in icpi) {
            if (thisIt is CollectionPadItem { IsDisposed: false } icp2) {
                RepairReciver(icp2);
            }

            if (thisIt is ReciverPadItem itcf) {
                itcf.ParentFormula = this;
            }
        }
    }

    private void RepairRecivers() {
        foreach (var page in _pages) {
            if (page is { IsDisposed: false }) {
                RepairReciver(page);
            }
        }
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

        OnDisposed();
    }

    /// <summary>
    /// Löst das Disposed-Ereignis aus.
    /// </summary>
    private void OnDisposed() => Disposed?.Invoke(this, System.EventArgs.Empty);

    #endregion
}
