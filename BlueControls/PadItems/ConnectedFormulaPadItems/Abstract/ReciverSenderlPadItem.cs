// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.Controls;
using System.IO;

namespace BlueControls.PadItems.FunktionsItems_Formular.Abstract;

/// <summary>
/// Basis für Formularelemente, die Daten von anderen Elementen empfangen und an diese weitergeben.
/// Nur Registerkarten mit einem solchen Element werden angezeigt.
/// </summary>
public abstract class ReciverSenderPadItem : ReciverPadItem {

    #region Fields

    private Table? _tableOutput;
    private string _tableOutputHintPath = string.Empty;
    private bool _tableOutputTried;

    #endregion

    #region Constructors

    protected ReciverSenderPadItem(string keyName, Controls.ConnectedFormula.ConnectedFormula? parentFormula, Table? tableOutput) : base(keyName, parentFormula) {
        BeginInit();

        try {
            Table.Added += Table_Added;
            TableOutput = tableOutput;
        } finally { EndInit(); }
    }

    #endregion

    #region Properties

    public int OutputColorId {
        get;

        private set {
            if (IsDisposed) { return; }

            if (field == value) { return; }

            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, ReciverSenderPadItemFragmentType.OutputColorId, value, "Property intern geändert"));
        }
    } = -1;

    /// <summary>
    /// Die Tabelle, in die dieses Element seine Werte schreibt.
    /// </summary>
    public Table? TableOutput {
        get {
            if (TableSource is not { } source) { return null; }
            if (source._tableOutputTried && source._tableOutput is not { IsDisposed: true }) { return source._tableOutput; }

            source._tableOutputTried = true;
            var table = source.TableOutputName.Length > 0 ? Table.Get(source.TableOutputName) : null;

            // Bei unbekanntem Tabellennamen den gespeicherten Pfad versuchen.
            if (table is null && source._tableOutputHintPath.Length > 0) {
                table = Table.Get(source._tableOutputHintPath);
            }

            // Den Pfad für den nächsten Ladevorgang aktuell halten.
            if (table is { IsDisposed: false, Filename: { Length: > 0 } fn }) {
                source._tableOutputHintPath = fn;
            }

            return source._tableOutput = table is { IsDisposed: false } ? table : null;
        }
        set {
            if (IsDisposed) { return; }

            if (TableInputMustMatchOutputTable && !AllowedInputFilter.HasFlag(AllowedInputFilter.None)) { return; }

            if (ReferenceEquals(value, _tableOutput) && (value is not null || !HasTableOutputReference)) { return; }

            _tableOutput = value;
            TableOutputName = value?.KeyName ?? string.Empty;
            _tableOutputHintPath = value?.Filename ?? string.Empty;
            _tableOutputTried = true;
            OnDoUpdateSideOptionMenu();
            OnFragmentChanged(new FragmentChangedEventArgs(this, ReciverSenderPadItemFragmentType.OutputTable, TableOutputName, "Property intern geändert"));
            OnFragmentChanged(new FragmentChangedEventArgs(this, ReciverSenderPadItemFragmentType.OutputTableHintPath, _tableOutputHintPath, "Property intern geändert"));
        }
    }

    /// <summary>
    /// Liefert die Ausgangstabelle, ohne eine Tabelle nachzuladen.
    /// </summary>
    public Table? TableOutput_WhenLoaded => TableSource?._tableOutput is { IsDisposed: false } t ? t : null;

    internal bool HasTableOutputReference => TableOutputName.Length > 0 || _tableOutputHintPath.Length > 0;

    private ReciverSenderPadItem? TableSource {
        get {
            var current = this;
            HashSet<ReciverSenderPadItem>? visited = null;
            while (!current.IsDisposed && current.TableInputMustMatchOutputTable && current.Parents.Count > 0) {
                // Ein fehlender oder zyklischer Eingang hat keine sichere Zieltabelle.
                if (current.GetFilterFromGet() is not { Count: > 0 } parents || parents[0] == this) { return null; }
                if (current != this && !(visited ??= new(ReferenceEqualityComparer.Instance)).Add(current)) { return null; }
                current = parents[0];
            }
            return current.IsDisposed ? null : current;
        }
    }

    /// <summary>
    /// Gespeicherter Name der Ausgangstabelle ohne Ladezugriff.
    /// </summary>
    public string TableOutputName { get; private set; } = string.Empty;

    #endregion

    //public void AddChild(IHasKeyName add) {
    //    var l = new List<string>();
    //    l.AddRange(ChildIds);
    //    l.Add(add.KeyName);
    //    l = l.SortedDistinctList();

    //    ChildIds = l.AsReadOnly();
    //}

    #region Methods

    /// <summary>
    /// Weist eine freie Ausgangsfarbe zu, beim Laden ohne Versionsänderung.
    /// </summary>
    internal void UpdateOutputColorId(int colorId) {
        if (IsDisposed) { return; }

        if (ParentPage is not { } parent) { return; }

        var suppress = parent.IsEventsSuppressed;
        if (suppress) { BeginInit(); }
        try {
            OutputColorId = colorId;
        } finally {
            if (suppress) { EndInit(); }
        }
    }

    public override string ErrorReason() {
        if (TableOutput is not { IsDisposed: false }) {
            if (TableInputMustMatchOutputTable) {
                return "Eingehendes Objekt nicht gewählt.";
            }

            return HasTableOutputReference ? "Die zugeordnete Tabelle ist nicht erreichbar." : "Ausgehende Tabelle nicht angegeben.";
        }

        return base.ErrorReason();
    }

    public override List<GenericControl> GetProperties(int widthOfControl) {
        List<GenericControl> result = [.. base.GetProperties(widthOfControl),
                                new FlexiControl("Ausgang:", widthOfControl, true)
        ];

        var enableOutput = true;
        Table? outp = null;

        if (TableInputMustMatchOutputTable) {
            enableOutput = AllowedInputFilter.HasFlag(AllowedInputFilter.None);

            outp = TableInput;
            if (outp is not null) { enableOutput = false; }
        }
        if (!enableOutput) {
            if (outp is not null) {
                result.Add(new FlexiControlForDelegate(outp));
            } else {
                result.Add(new FlexiControl("<imagecode=Information|16> Ausgangstabelle wird über den Eingang gewählt.", widthOfControl, false));
            }
        } else {
            outp = TableOutput;
            var tables = AllAvailableTables();
            if (tables.Count == 0 && ParentPage?.GetConnectedFormula()?.Filename.FilePath() is { Length: > 0 } folder) {
                foreach (var file in BlueBasics.ClassesStatic.IO.GetFiles(folder, "*." + Table.SuffixMainFile, SearchOption.TopDirectoryOnly)) {
                    tables.Add(ItemOf(file.FileNameWithoutSuffix(), file));
                }
            }
            if (tables.Count > 0) {
                result.Add(new FlexiControlForProperty<Table?>(() => TableOutput, "Tabelle", tables));
            }
            result.Add(new FlexiControlForDelegate(ChooseTableOutput, "Tabellendatei wählen…", ImageCode.Ordner));
            if (outp is { IsDisposed: false }) {
                result.Add(new FlexiControlForDelegate(outp));
            }
        }

        return result;
    }

    public override List<string> ParseableItems() {
        if (IsDisposed) { return []; }
        List<string> result = [.. base.ParseableItems()];

        if (TableInputMustMatchOutputTable && TableOutput_WhenLoaded is { IsDisposed: false } tb) {
            result.ParseableAdd("OutputTable", tb.KeyName);
        } else {
            result.ParseableAdd("OutputTable", TableOutputName);
        }

        // Der HintPath geht immer mit: Er ist der einzige Weg, eine Tabelle zu
        // finden, die per Name allein (fremder Ordner, noch nicht geladen) nicht auflösbar ist.
        result.ParseableAdd("OutputTableHintPath", _tableOutputHintPath);

        //result.ParseableAdd("SentToChildIds", _childIds, false);

        return result;
    }

    public override bool ParseThis(string key, string value) {
        switch (key) {
            case "table":
            case "outputdatabase":
            case "outputtable":
                TableOutputName = value.FromNonCritical();
                _tableOutput = null;
                _tableOutputTried = false;
                return true;

            case "outputtablehintpath":
                _tableOutputHintPath = value.FromNonCritical();
                _tableOutput = null;
                _tableOutputTried = false;
                return true;

            case "senttochildids":
                return true;
        }
        return base.ParseThis(key, value);
    }

    #region IFragmentStoreable

    /// <summary>
    /// Schreibt den eigenen Block: Basis-Daten, Ausgangs-Tabelle und deren Dateipfad.
    /// </summary>
    public override bool SerializeCore(Stream stream, int depth) {
        if (IsDisposed) { return true; }

        // Beim Speichern nur den Pfad einer bereits geladenen Tabelle übernehmen.
        var hintPath = TableOutput_WhenLoaded is { Filename: { Length: > 0 } fn } ? fn : _tableOutputHintPath;

        var allok = base.SerializeCore(stream, depth);
        allok &= FragmentRecord.Append(stream, depth, ReciverSenderPadItemFragmentType.OutputTable, TableOutputName);
        allok &= FragmentRecord.Append(stream, depth, ReciverSenderPadItemFragmentType.OutputTableHintPath, hintPath);
        return allok;
    }

    /// <summary>
    /// Verarbeitet den eigenen Block; übrige Sätze gehen an die Basis.
    /// </summary>
    public override bool DeserializeThis(Stream stream, FragmentRecord record) {
        switch ((ReciverSenderPadItemFragmentType)record.LeafType) {
            case ReciverSenderPadItemFragmentType.OutputTable:
                TableOutputName = record.StringContent;
                _tableOutput = null;
                _tableOutputTried = false;
                break;

            case ReciverSenderPadItemFragmentType.OutputTableHintPath:
                _tableOutputHintPath = record.StringContent;
                _tableOutput = null;
                _tableOutputTried = false;
                break;

            default:
                return base.DeserializeThis(stream, record);
        }

        return true;
    }

    /// <summary>
    /// Übernimmt die Ausgangs-Tabellen-Angaben feldweise aus der Quelle.
    /// </summary>
    public override string Update(IFragmentStoreable source, string comment) {
        var f = base.Update(source, comment);
        if (f is { Length: > 0 }) { return f; }

        if (source is not ReciverSenderPadItem src) { return "Quelltyp ungültig"; }

        TableOutputName = src.TableOutputName;
        _tableOutputHintPath = src._tableOutputHintPath;
        _tableOutput = null;
        _tableOutputTried = false;

        return string.Empty;
    }

    #endregion

    protected override void Dispose(bool disposing) {
        if (IsDisposed) { return; }

        if (disposing) {
            Table.Added -= Table_Added;
        }

        base.Dispose(disposing);
    }

    private void ChooseTableOutput() {
        if (IsDisposed || ParentPage is not { CanEditItems: true } page) { return; }
        var formula = page.GetConnectedFormula();
        var previous = TableOutputName;
        if (FileDialogs.ChooseFile("Ausgangstabelle wählen", $"Tabellen (*.{Table.SuffixMainFile})|*.{Table.SuffixMainFile}") is not { Length: > 0 } file) { return; }
        if (Table.Get(file) is not { IsDisposed: false } table) {
            Forms.MessageBox.Show("Diese Tabelle konnte nicht geöffnet werden. Die Zuordnung bleibt unverändert.", ImageCode.Warnung, "OK");
            return;
        }
        if (IsDisposed || ParentPage != page || !page.CanEditItems || TableOutputName != previous ||
            page.GetConnectedFormula() != formula || formula?.IsNowEditable() is { Length: > 0 }) { return; }
        TableOutput = table;
    }

    /// <summary>
    /// Erlaubt einen neuen Ladeversuch, sobald die gesuchte Tabelle verfügbar ist.
    /// </summary>
    private void Table_Added(object? sender, LiveInstanceEventArgs<Table> e) {
        if (IsDisposed) { return; }
        if (_tableOutputTried && _tableOutput is { IsDisposed: false }) { return; }
        var tb = e.Instance;

        var matches = string.Equals(tb.KeyName, TableOutputName, StringComparison.OrdinalIgnoreCase);
        if (!matches && tb is { Filename: { Length: > 0 } fn }) {
            matches = string.Equals(fn, _tableOutputHintPath, StringComparison.OrdinalIgnoreCase);
        }

        if (!matches) { return; }

        _tableOutputTried = false;
        OnDoUpdateSideOptionMenu();
    }

    #endregion
}
