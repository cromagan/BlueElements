// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.Controls.ConnectedFormula;
using BlueControls.Designer_Support;
using System.Globalization;

namespace BlueControls.Controls;

[Designer(typeof(BasicDesigner))]
public sealed partial class Monitor : GenericControlReciver {
    #region Fields

    private int _n = 99999;

    #endregion

    #region Constructors

    public Monitor() : base(false, false, false) {
        // Dieser Aufruf ist für den Designer erforderlich.
        InitializeComponent();
        // Fügen Sie Initialisierungen nach dem InitializeComponent()-Aufruf hinzu.
        IsSelectable = false;

        // Handler für Develop.Message registrieren
        Develop.MessageDG += OnDevelopMessage;
    }

    #endregion

    #region Properties

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public RowItem? LastRow {
        get;

        set {
            if (value?.Table is null || value.IsDisposed) { value = null; }

            if (field == value) { return; }

            _n = 99999;
            field = value;
            capInfo.Text = string.Empty;
            lstDone.ItemClear();

            if (field is not null) {
                capInfo.Text = "Überwache: " + field.ReadableText();
                // Simuliere eine Start-Meldung
                _lastRow_DropMessage(field, ImageCode.Monitor, "Überwachung gestartet");
            }
        }
    }

    #endregion

    #region Methods

    protected override void Dispose(bool disposing) {
        if (disposing) {
            // Handler wieder entfernen
            Develop.MessageDG -= OnDevelopMessage;
        }
        base.Dispose(disposing);
    }

    protected override void HandleChangesNow() {
        if (IsDisposed || Disposing || RowsInputChangedHandled && FilterInputChangedHandled) { return; }

        DoInputFilter(null, false);
        base.HandleChangesNow();
        RowsInputChangedHandled = true;

        LastRow = RowSingleOrNull();
    }

    /// <summary>
    /// Zeigt eine Meldung nur für die weiterhin ausgewählte Zeile an.
    /// </summary>
    private void _lastRow_DropMessage(object? reference, ImageCode symbol, string message) {
        if (Disposing || IsDisposed || reference is not InvalidatedRowsManager && reference != LastRow) { return; }

        if (InvokeRequired) {
            try {
                BeginInvoke(new Action<object?, ImageCode, string>(_lastRow_DropMessage), reference, symbol, message);
            } catch (InvalidOperationException) when (!IsHandleCreated || Disposing || IsDisposed) { }
            return;
        }

        _n--;
        if (_n < 0) { _n = 99999; }

        lstDone.ItemAdd(ItemOf(message, GetUniqueKey(), symbol, false, _n.ToString7()));

        lstDone.Invalidate();
        //capInfo.Text = message;
    }

    /// <summary>
    /// Berücksichtigt Meldungen zur überwachten Zeile und zur Zeilenberechnung.
    /// </summary>
    private void OnDevelopMessage(ErrorType type, object? reference, ImageCode symbol, string message) {
        if (!IsHandleCreated || reference is null || reference is not InvalidatedRowsManager && reference != LastRow) { return; }

        message = "[" + DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture) + "] " + message;
        _lastRow_DropMessage(reference, symbol, message);
    }

    #endregion
}
