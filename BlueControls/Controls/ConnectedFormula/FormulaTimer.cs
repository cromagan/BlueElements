// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

namespace BlueControls.Controls;

internal partial class FormulaTimer : GenericControl, IBackgroundNone { // UserControl
    #region Fields

    private System.Timers.Timer? _main;
    private int _last;
    private string _value0 = string.Empty;
    private string _value1 = string.Empty;
    private string _value2 = string.Empty;

    #endregion

    #region Constructors

    public FormulaTimer() : base(false, false, false) {
        InitializeComponent();
        chkAktiv.CheckedChanged += ChkAktiv_CheckedChanged;
        _last = -1;
    }

    #endregion

    #region Properties

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public ConnectedFormulaView? ConnectedFormula { get; internal init; }

    [Browsable(false)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public virtual string Mode { get; set; } = string.Empty;

    [Browsable(false)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string Script { get; internal set; } = string.Empty;

    [Browsable(false)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int Seconds { get; init; }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal bool Deaktivierbar { get; init; }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal bool IsActive {
        get => !Deaktivierbar || chkAktiv.Checked;
        init => chkAktiv.Checked = value;
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal string ItemText { get; init; } = string.Empty;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal int MinIdleSekunden { get; init; }

    #endregion

    #region Methods

    protected override void Dispose(bool disposing) {
        base.Dispose(disposing);
        Script = string.Empty;
    }

    protected override void DrawControl(Graphics gr, States state) {
        if (IsDisposed) { return; }
        base.DrawControl(gr, state);
        Skin.Draw_Back_Transparent(gr, ClientRectangle, this); // Hintergrund der Timer-Anzeige.
    }

    protected override void OnHandleCreated(System.EventArgs e) {
        base.OnHandleCreated(e);
        chkAktiv.Visible = Deaktivierbar;
        chkAktiv.Text = ItemText;
        SetTimer(IsActive);
    }

    protected override void OnHandleDestroyed(System.EventArgs e) {
        // Timer vor der Freigabe des Handles stoppen.
        SetTimer(false);
        base.OnHandleDestroyed(e);
    }

    /// <summary>
    /// Setzt den Prüfzyklus zurück, wenn der Timer manuell wieder aktiviert wurde.
    /// </summary>
    private void ChkAktiv_CheckedChanged(object? sender, System.EventArgs e) {
        SetTimer(IsActive);
        if (!IsActive) { return; }
        _last = 0;
        capMessage.Text = "Timer aktiv.";
    }

    private void SetTimer(bool active) {
        _main?.Dispose();
        _main = null;
        if (!active || Ending || IsDisposed || Disposing || !IsHandleCreated) { return; }
        _main = CreateTimer(1000, Main_Tick);
        _main.Start();
    }

    private void Main_Tick(object? sender, System.EventArgs e) {
        if (sender != _main || Ending || IsDisposed || Disposing || !IsHandleCreated || InvokeRequired || !IsActive) { return; }

        // Während des Skriptes keine weiteren Aufrufe einreihen.
        try {
            _last++;
            if (_last < Seconds) { return; }

            if (MinIdleSekunden > 0 && Develop.GetUserIdleSeconds() < MinIdleSekunden) {
                capMessage.Text = "Warte auf Inaktivität...";
                return;
            }

            capAuslösezeit.Text = DateTime.Now.ToString5();

            if (ConnectedFormula?.GetConnectedFormula()?.IsEditing() == true) {
                capMessage.Text = "Editor geöffnet.";
                return;
            }

            if (Parent is not { } parent) { return; }

            var mode = Mode;
            var page = ConnectedFormula?.Page;
            var entry = ConnectedFormula?.ShowingRow;
            if (sender != _main || Ending || IsDisposed || Disposing || Parent != parent || ConnectedFormula?.Page != page) { return; }
            var fieldSources = IHasFieldVariableExtension.GetFieldSources(this);
            var fieldValues = IHasFieldVariableExtension.GetFieldStartValues(fieldSources);
            var t = TimerPadItem.ExecuteScript(Script, mode, _value0, _value1, _value2, true, fieldSources, null);

            if (sender != _main || Ending || IsDisposed || Disposing || !IsHandleCreated || Parent != parent || mode != Mode || !IsActive ||
                ConnectedFormula?.Page != page || ConnectedFormula?.ShowingRow != entry) { return; }
            if (t.Failed || t.Variables is not { } vars) {
                _last = -60; // Nach dem Intervall zzgl. 60 Sekunden erneut versuchen
                capMessage.Text = "Skript-Fehler: " + t.FailedReason;
                return;
            }

            _last = 0;
            var error = IHasFieldVariableExtension.WriteBackFieldSources(fieldValues, vars, parent, false);
            if (error.Length == 0) {
                error = IHasFieldVariableExtension.WriteBackFieldSources(fieldValues, vars, parent, true);
            }
            if (IsDisposed || Disposing) { return; }
            if (error.Length > 0) {
                capMessage.Text = error;
                return;
            }

            capMessage.Text = vars.GetString("Feedback") ?? "-";
            _value0 = vars.GetString("value0") ?? string.Empty;
            _value1 = vars.GetString("value1") ?? string.Empty;
            _value2 = vars.GetString("value2") ?? string.Empty;
        } finally {
            // Nach einem Handle-Wechsel nur auf einem gültigen Handle fortsetzen.
            if (sender == _main && !Ending && !Disposing && !IsDisposed && IsHandleCreated && IsActive) { _main?.Start(); }
        }
    }

    #endregion
}
