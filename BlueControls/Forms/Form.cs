// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.Windows.Forms;
using WndMsg = BlueControls.Enums.WndProc;

namespace BlueControls.Forms;

public partial class Form : System.Windows.Forms.Form {

    #region Fields

    /// <summary>
    /// Die Dicke des oberen Balkens und unteren Randes einer Form in Pixel
    /// </summary>
    public const int BorderHeight = 39;

    /// <summary>
    /// Die Dicke des linken und rechen Randes einer Form in Pixel
    /// </summary>
    public const int BorderWidth = 16;

    #endregion

    ///// <summary>
    ///// Die Dicke des oberen Balken einer Form in Pixel
    /// //
    /// </summary>
    //public static readonly int BorderTop = 31;

    #region Constructors

    public Form() : this(Design.Form_Standard) { }

    public Form(Design design) : base() {
        AutoScaleMode = AutoScaleMode.None;
        CheckMemory();
        Design = design;
        if (!Skin.Inited) { Skin.LoadSkin(); }
        InitializeComponent();
        BackColor = Skin.Color_Back(Design, States.Standard);
    }

    #endregion

    #region Properties

    [DefaultValue(false)]
    public override bool AutoSize {
        get => false; //MyBase.AutoSize

        set => base.AutoSize = false;
    }

    public override sealed Color BackColor {
        get => base.BackColor;

        set => base.BackColor = value;
    }

    [DefaultValue(true)]
    public bool CloseButtonEnabled { get; set; } = true;

    [DefaultValue(Design.Form_Standard)]
    public Design Design { get; }

    public bool IsClosed { get; private set; }

    public bool IsClosing { get; private set; }

    /// <summary>
    /// Tags des Fensters im Format "Name: Wert", z. B. als Kontext für Skripte.
    /// </summary>
    public List<string> Tags { get; } = [];

    protected override CreateParams CreateParams {
        get {
            var oParam = base.CreateParams;
            if (BufferFirstPaint) {
                oParam.ExStyle |= (int)Cs.WS_EX_COMPOSITED;
            }
            if (!CloseButtonEnabled) {
                oParam.ClassStyle |= (int)Cs.NOCLOSE;
            }
            return oParam;
        }
    }

    protected override bool ScaleChildren => false;

    private bool BufferFirstPaint { get => field && !DesignMode && !AllowTransparency && this is not FloatingForm; set; } = true;

    #endregion

    #region Methods

    public new void Show() {
        if (FormManager.Running) {
            FormManager.RegisterForm(this);
        }
        base.Show();
    }

    public new DialogResult ShowDialog() {
        if (FormManager.Running) {
            FormManager.RegisterForm(this);
        }
        var t = base.ShowDialog();
        return t;
    }

    //MyBase.ScaleChildren
    protected override Rectangle GetScaledBounds(Rectangle bounds, SizeF factor, BoundsSpecified specified) => bounds;

    protected override void OnCreateControl() {
        Develop.StartService();
        BlueControls.Controls.TableView.StartGlobalService();
        base.OnCreateControl();
    }

    protected override void OnFormClosing(FormClosingEventArgs e) {
        //https://docs.microsoft.com/en-us/dotnet/api/system.windows.forms.form.closed?view=netframework-4.8
        if (IsClosed) { return; }

        IsClosing = true;

        if (this is not FloatingForm) {
            FloatingForm.CloseAllForForm(this);
        }

        if (this is not FloatingForm and not MessageBox and not DialogWithOkAndCancel) {
            FormManager.SaveAllFiles();
        }

        base.OnFormClosing(e);
        if (!e.Cancel) { IsClosed = true; }
        IsClosing = IsClosed;
    }

    protected override void OnInvalidated(InvalidateEventArgs e) {
        if (!IsClosed) { base.OnInvalidated(e); }
    }

    protected override void OnLoad(System.EventArgs e) {
        BackColor = Skin.Color_Back(Design, States.Standard);
        base.OnLoad(e);
    }

    protected override void OnPaint(PaintEventArgs e) {
        if (!IsClosed && !IsDisposed) { base.OnPaint(e); }
    }

    protected override void OnResize(System.EventArgs e) {
        if (!IsClosed) { base.OnResize(e); }
    }

    protected override void OnResizeBegin(System.EventArgs e) {
        if (!IsClosed) { base.OnResizeBegin(e); }
    }

    protected override void OnResizeEnd(System.EventArgs e) {
        if (!IsClosed) { base.OnResizeEnd(e); }
    }

    protected override void OnShown(System.EventArgs e) {
        base.OnShown(e);
        if (!BufferFirstPaint || !IsHandleCreated || IsDisposed || Disposing) {
            BufferFirstPaint = false;
            return;
        }

        // Nur den ersten Aufbau der Kindfenster gemeinsam zeichnen.
        try {
            Update();
        } finally {
            BufferFirstPaint = false;
            if (IsHandleCreated && !IsDisposed && !Disposing) { UpdateStyles(); }
        }
    }

    protected override void OnSizeChanged(System.EventArgs e) {
        if (!IsClosed) { base.OnSizeChanged(e); }
    }

    protected override void ScaleControl(SizeF factor, BoundsSpecified specified) => base.ScaleControl(new SizeF(1, 1), specified);

    protected override void WndProc(ref Message m) {
        // WM_ACTIVATEAPP (wParam=false) wird nur gesendet, wenn ein Fenster
        // EINER ANDEREN Anwendung aktiviert wird — nicht bei Fokuswechseln
        // innerhalb der eigenen App (z.B. Klick auf eine FloatingForm wie
        // AutoFilter oder Dropdown). Genau dann müssen die
        // automatisch-schließenden Popups geschlossen werden, da sie über
        // EX_TOPMOST verfügen und sonst über dem verdeckten Programm stehen
        // bleiben. QuickInfo/Notification/Progressbar (ManualOnly) bleiben unberührt.
        if (this is not FloatingForm
            && m.Msg == (int)WndMsg.WM_ACTIVATEAPP
            && m.WParam == IntPtr.Zero) {
            FloatingForm.CloseAllOutsideClick();
        }
        base.WndProc(ref m);
    }

    #endregion
}