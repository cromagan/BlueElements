// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.Runtime.InteropServices;
using BlueBasics.Formats;
using BlueControls.Controls.ConnectedFormula;
using BlueControls.Designer_Support;
using BlueControls.EventArgs;
using BlueScript.ScriptVariables;

namespace BlueControls.Controls;

[Designer(typeof(BasicDesigner))]
public sealed partial class EasyText : GenericControlReciver, IHasFieldVariable, IAutoNext {

    #region Fields

    private System.Timers.Timer? _panelMover;
    private Button? btnCopy;
    private Button? btnPaste;
    private GroupBox? EditPanelFrame;

    private int _panelMoveDirection;

    #endregion

    #region Constructors

    public EasyText() : base(true, false, false) {
        InitializeComponent();
        txbText.NavigateToNext += TxbText_NavigateToNext;
        txbText.MouseEnter += TxbText_MouseEnter;
        txbText.MouseLeave += TxbText_MouseLeave;
    }

    #endregion

    #region Properties

    /// <summary>
    /// Wenn gewählt, springt der Cursor zum nächsten Eingabefeld, wenn am Ende des Textes die Nach-rechts-Taste gedrückt wird.
    /// </summary>
    [DefaultValue(false)]
    public bool AutoNext { get; init; }

    /// <summary>
    /// Wenn gewählt, blendet sich bei Mausberührung eine Knopfleiste mit Kopieren und Einfügen ein.
    /// </summary>
    [DefaultValue(true)]
    public bool Buttonleiste {
        get;
        set {
            if (value == field) { return; }
            field = value;
            if (!field) { HidePanel(); }
        }
    } = true;

    /// <summary>
    /// Der Text, den das Feld beim Erzeugen enthält.
    /// </summary>
    [DefaultValue("")]
    public string DefaultValue {
        get;
        set {
            if (IsDisposed || field == value) { return; }
            field = value;
            txbText.Text = value;
        }
    } = string.Empty;

    [Browsable(false)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string FieldName => GeneratedFrom is EasyTextPadItem { IsDisposed: false } e ? e.FieldName : string.Empty;

    string IHasFieldVariable.FieldValue => txbText.Text;

    /// <summary>
    /// Wenn gewählt, kann der Benutzer den Text nicht ändern.
    /// </summary>
    [DefaultValue(false)]
    public bool ReadOnly {
        get;
        set {
            if (value == field) { return; }
            field = value;
            txbText.Enabled = !field;
            CheckButtons();
        }
    }

    [DefaultValue(0)]
    public new int TabIndex {
        get => 0;

        set => base.TabIndex = 0;
    }

    [DefaultValue(false)]
    public new bool TabStop {
        get => false;

        set => base.TabStop = false;
    }

    [Browsable(false)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal string FormatKey {
        get;
        set {
            if (string.Equals(value, field, StringComparison.OrdinalIgnoreCase)) { return; }
            field = value;

            if (Format.AllFormats.Instances.FirstOrDefault(thisF => string.Equals(thisF.KeyName, field, StringComparison.OrdinalIgnoreCase)) is not { } f) { return; }

            txbText.AllowedChars = f.AllowedChars;
            txbText.ForbiddenChars = f.ForbiddenChars;
            txbText.MaxTextLineLength = f.MaxTextLineLength;
            txbText.MaxTextLength = f.MaxTextLength;
            txbText.MinTextLength = f.MinTextLength;
            txbText.MultiLine = f.MultiLine;
            txbText.RegexCheck = f.RegexCheck;
            txbText.AdditionalFormatCheck = f.AdditionalFormatCheck;
        }
    } = string.Empty;

    #endregion

    #region Methods

    public ScriptVariable? GetFieldVariable() {
        var fn = FieldName;

        if (!string.IsNullOrEmpty(fn)) {
            return new StringScriptVariable(fn, txbText.Text, false, "Wert des Formular-Feldes");
        }

        return null;
    }

    public void SetValueFromVariable(ScriptVariable v) => txbText.Text = v.ValueForCell;

    protected override void Dispose(bool disposing) {
        if (disposing && _panelMover is not null) {
            _panelMover.Elapsed -= PanelMover_Tick;
            _panelMover.Dispose();
            _panelMover = null;
        }
        base.Dispose(disposing);
    }

    protected override void DrawControl(Graphics gr, States state) {
        if (IsDisposed) { return; }
        base.DrawControl(gr, state);

        if (state.HasFlag(States.Standard_MouseOver)) { state ^= States.Standard_MouseOver; }
        if (state.HasFlag(States.Standard_MousePressed)) { state ^= States.Standard_MousePressed; }

        Skin.Draw_Back(gr, Design.TextBox, state, DisplayRectangle, this, true);
        Skin.Draw_Border(gr, Design.TextBox, state, DisplayRectangle);
    }

    protected override void FocusInput() => txbText.Focus();

    protected override void HandleChangesNow() {
        base.HandleChangesNow();
        if (IsDisposed) { return; }
        if (RowsInputChangedHandled && FilterInputChangedHandled) { return; }

        DoInputFilter(null, false);
        RowsInputChangedHandled = true;
    }

    protected override void OnEnabledChanged(System.EventArgs e) {
        base.OnEnabledChanged(e);
        if (!Enabled && !IsDisposed && !Disposing && EditPanelFrame is not null) { HidePanel(); }
    }

    protected override void OnMouseEnter(System.EventArgs e) {
        base.OnMouseEnter(e);
        PanelSlideIn();
    }

    protected override void OnMouseLeave(System.EventArgs e) {
        base.OnMouseLeave(e);
        if (EditPanelFrame is { Visible: true }) { _panelMover?.Start(); }
    }

    private void BtnCopy_Click(object sender, System.EventArgs e) {
        if (CopytoClipboard(txbText.Text)) {
            QuickNote.Show(NoteSymbols.Ok, "Kopiert");
        } else {
            QuickNote.Show(NoteSymbols.Critical, "Fehlgeschlagen");
        }
    }

    private void BtnPaste_Click(object sender, System.EventArgs e) {
        if (ReadOnly || !txbText.Enabled) { return; }
        try {
            if (System.Windows.Forms.Clipboard.GetText() is { Length: > 0 } text) { txbText.Text = text; }
        } catch (ExternalException) {
            QuickNote.Show(NoteSymbols.Critical, "Zwischenablage nicht verfügbar");
        }
    }

    private void CheckButtons() {
        if (EditPanelFrame is not { Visible: true } || btnCopy is null || btnPaste is null) { return; }
        btnCopy.Enabled = txbText is { Text: { Length: > 0 } };
        try {
            btnPaste.Enabled = txbText.Enabled && System.Windows.Forms.Clipboard.ContainsText();
        } catch (ExternalException) {
            btnPaste.Enabled = false;
        }
    }

    private void HidePanel() {
        _panelMover?.Stop();
        EditPanelFrame?.Visible = false;
        _panelMoveDirection = 0;
        SetTextbox();
    }

    private void PanelMover_Tick(object? sender, System.EventArgs e) {
        if (_panelMover is null || EditPanelFrame is null || !Buttonleiste || !IsHandleCreated || InvokeRequired) { return; }
        var wasVisible = EditPanelFrame.Visible;
        if (MoveEditPanel(EditPanelFrame, ref _panelMoveDirection, _panelMover)) {
            if (!wasVisible && EditPanelFrame.Visible) { CheckButtons(); }
            SetTextbox();
        }
    }

    /// <summary>
    /// Startet das Einblenden der Knopfleiste.
    /// Die Ereignisse kommen vom Textfeld, da dieses die gesamte Fläche überdeckt.
    /// </summary>
    private void PanelSlideIn() {
        if (!Buttonleiste || !Enabled || IsDisposed || Disposing) { return; }
        if (_panelMover is null) {
            _panelMover = CreateTimer(15, PanelMover_Tick);
            InitializeEditPanel();
        }

        _panelMoveDirection = 1;
        _panelMover.Interval = 15;
        _panelMover.Start();
    }

    private void SetTextbox() {
        var top = EditPanelFrame is { Visible: true } ? Math.Max(EditPanelFrame.Bottom, 0) : 0;
        txbText.SetBounds(txbText.Left, top, txbText.Width, Math.Max(0, Height - top));
    }

    private void TxbText_MouseEnter(object? sender, System.EventArgs e) => PanelSlideIn();

    private void TxbText_MouseLeave(object? sender, System.EventArgs e) {
        if (EditPanelFrame is { Visible: true }) { _panelMover?.Start(); }
    }

    private void TxbText_NavigateToNext(object? sender, NavigationDirectionEventArgs e) {
        if (AutoNext) { NextControl(e.Direction); }
    }

    private void TxbText_TextChanged(object sender, System.EventArgs e) => CheckButtons();

    #endregion
}
