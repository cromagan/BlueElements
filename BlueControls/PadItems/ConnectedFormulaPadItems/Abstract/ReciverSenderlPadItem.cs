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
    private string _tableOutputName = string.Empty;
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
            if (TableInputMustMatchOutputTable && TableInput is { IsDisposed: false }) { return TableInput; }

            if (_tableOutputTried) { return _tableOutput; }

            _tableOutputTried = true;
            _tableOutput = Table.Get(_tableOutputName);

            // Fallback: Wenn die Tabelle namentlich nicht gefunden wurde
            // (z. B. weil noch keine andere Tabelle geladen ist und der
            // Name kein Dateipfad ist), versuche es mit dem HintPath.
            if (_tableOutput is null && _tableOutputHintPath is { Length: > 0 }) {
                _tableOutput = Table.Get(_tableOutputHintPath);
            }

            // HintPath aus der gefundenen Tabelle aktualisieren, damit er
            // beim nächsten Speichern aktuell ist — auch wenn die Tabelle
            // über den Namen (ohne HintPath) gefunden wurde.
            if (_tableOutput is { Filename: { Length: > 0 } fn }) {
                _tableOutputHintPath = fn;
            }

            return _tableOutput;
        }
        set {
            if (IsDisposed) { return; }

            if (TableInputMustMatchOutputTable && !AllowedInputFilter.HasFlag(AllowedInputFilter.None)) { return; }

            if (value == TableOutput) { return; }

            _tableOutput = value;
            _tableOutputName = value?.KeyName ?? string.Empty;
            _tableOutputHintPath = value?.Filename ?? string.Empty;
            _tableOutputTried = true;
            OnDoUpdateSideOptionMenu();
            OnFragmentChanged(new FragmentChangedEventArgs(this, ReciverSenderPadItemFragmentType.OutputTable, _tableOutputName, "Property intern geändert"));
            OnFragmentChanged(new FragmentChangedEventArgs(this, ReciverSenderPadItemFragmentType.OutputTableHintPath, _tableOutputHintPath, "Property intern geändert"));
        }
    }

    /// <summary>
    /// Die Ausgangs-Tabelle, ohne einen Ladeversuch auszulösen; null, wenn sie
    /// (noch) nicht aufgelöst ist. Sichtbarkeits- und Nachfass-Logik beladen damit
    /// keine Tabellen unsichtbarer Elemente.
    /// </summary>
    public Table? TableOutput_WhenLoaded {
        get {
            if (_tableOutput is { IsDisposed: false }) { return _tableOutput; }

            // Passiv über die Eingangskette: Nur bereits aufgelöste Vorgänger lesen.
            foreach (var quelle in GetFilterFromGet()) {
                if (quelle.TableOutput_WhenLoaded is { IsDisposed: false } t) { return t; }
            }

            return null;
        }
    }

    /// <summary>
    /// Löst die Ausgangs-Tabelle aktiv erneut auf; für das Nachfassen sichtbarer
    /// Elemente mit verlorenem Bezug. Ein geladenes Bestands-Objekt wird ohne
    /// Ladezugriff geliefert.
    /// </summary>
    public Table? TableOutput_Nachfassen() {
        if (_tableOutput is { IsDisposed: false }) { return _tableOutput; }

        _tableOutputTried = false;
        return TableOutput;
    }

    /// <summary>
    /// Der gespeicherte Name der Ausgangs-Tabelle; leer, wenn keine angegeben ist.
    /// Für Diagnosen ohne Ladezugriff.
    /// </summary>
    public string TableOutputName => _tableOutputName;

    #endregion

    //public void AddChild(IHasKeyName add) {
    //    var l = new List<string>();
    //    l.AddRange(ChildIds);
    //    l.Add(add.KeyName);
    //    l = l.SortedDistinctList();

    //    ChildIds = l.AsReadOnly();
    //}

    #region Methods

    public override void AddedToCollection(CollectionPadItem parent) {
        if (IsDisposed) { return; }

        // Befindet sich die umgebende Page im Parse-/Initialisierungs-Modus
        // (IsEventsSuppressed), wird dieses Item gerade aus einem Speicherstand
        // geladen. Der unten folgende Initialisierungs-Aufruf (OutputColorId)
        // darf dann keine Versionserhoehung ausloesen -
        // sonst wuerde das die Version bei jedem Roundtrip (altes Format <->
        // JSON) kuenstlich hochzaehlen. Siehe IHasVersion.RaiseVersion.
        // Im interaktiven Fall (Drag & Drop im Editor) ist die Page nicht
        // suppressed und das Verhalten bleibt wie bisher.
        var suppress = parent.IsEventsSuppressed;
        if (suppress) { BeginInit(); }
        try {
            base.AddedToCollection(parent);

            if (Parent is not null) {
                OutputColorId = -1;
                OutputColorId = GetFreeColorId();
            }
        } finally {
            if (suppress) { EndInit(); }
        }
    }

    public override string ErrorReason() {
        if (TableOutput is not { IsDisposed: false }) {
            if (TableInputMustMatchOutputTable) {
                return "Eingehendes Objekt nicht gewählt.";
            }

            return "Ausgehende Tabelle nicht angegeben.";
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
            result.Add(new FlexiControlForProperty<Table?>(() => TableOutput, AllAvailableTables()));
            if (TableOutput is { } tbo) {
                result.Add(new FlexiControlForDelegate(tbo));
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
            result.ParseableAdd("OutputTable", _tableOutputName);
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
                _tableOutputName = value.FromNonCritical();
                _tableOutputTried = false;
                return true;

            case "outputtablehintpath":
                _tableOutputHintPath = value.FromNonCritical();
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

        // HintPath aktuell halten, damit das Laden auch ohne Namens-Auflösung passt.
        // Passiv: Nur eine bereits aufgelöste Tabelle wird gelesen — nichts nachgeladen.
        if (TableOutput_WhenLoaded is { Filename: { Length: > 0 } fn }) {
            _tableOutputHintPath = fn;
        }

        var allok = base.SerializeCore(stream, depth);
        allok &= FragmentRecord.Append(stream, depth, ReciverSenderPadItemFragmentType.OutputTable, _tableOutputName);
        allok &= FragmentRecord.Append(stream, depth, ReciverSenderPadItemFragmentType.OutputTableHintPath, _tableOutputHintPath);
        return allok;
    }

    /// <summary>
    /// Verarbeitet den eigenen Block; übrige Sätze gehen an die Basis.
    /// </summary>
    public override bool DeserializeThis(Stream stream, FragmentRecord record) {
        switch ((ReciverSenderPadItemFragmentType)record.LeafType) {
            case ReciverSenderPadItemFragmentType.OutputTable:
                _tableOutputName = record.StringContent;
                _tableOutputTried = false;
                break;

            case ReciverSenderPadItemFragmentType.OutputTableHintPath:
                _tableOutputHintPath = record.StringContent;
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

        _tableOutputName = src._tableOutputName;
        _tableOutputHintPath = src._tableOutputHintPath;
        _tableOutputTried = false;

        return string.Empty;
    }

    #endregion

    internal int GetFreeColorId() {
        if (Parent is not CollectionPadItem { IsDisposed: false } icpi) { return -1; }

        var usedids = new List<int>();

        foreach (var thisIt in icpi) {
            if (thisIt is ReciverSenderPadItem hci) {
                usedids.Add(hci.OutputColorId);
            }
        }

        for (var c = 0; c < 9999; c++) {
            if (!usedids.Contains(c)) { return c; }
        }
        return -1;
    }

    protected override void Dispose(bool disposing) {
        if (IsDisposed) { return; }

        if (disposing) {
            Table.Added -= Table_Added;
        }

        base.Dispose(disposing);
    }

    /// <summary>
    /// Wird ausgelöst, wenn eine neue Tabelle hinzugefügt wurde.
    /// Passt Name oder Dateipfad zur gesuchten Ausgangstabelle, wird der Zugriff erneut versucht.
    /// </summary>
    private void Table_Added(object? sender, LiveInstanceEventArgs<Table> e) {
        if (IsDisposed) { return; }
        if (_tableOutputTried && _tableOutput is not null) { return; }
        var tb = e.Instance;

        var matches = string.Equals(tb.KeyName, _tableOutputName, StringComparison.OrdinalIgnoreCase);
        if (!matches && tb is { Filename: { Length: > 0 } fn }) {
            matches = string.Equals(fn, _tableOutputHintPath, StringComparison.OrdinalIgnoreCase);
        }

        if (!matches) { return; }

        _tableOutputTried = false;
        OnDoUpdateSideOptionMenu();
    }

    #endregion
}