// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.Designer_Support;
using BlueTable.Interfaces;
using System.Collections.ObjectModel;
using System.Windows.Forms;

namespace BlueControls.Controls;

[Designer(typeof(BasicDesigner))]
[DefaultEvent(nameof(Click))]
public partial class Caption : GenericControl, IContextMenu, IBackgroundNone, ITranslateable {

    #region Fields

    private Design _design = Design.Undefined;

    private ExtText? _eText;

    private bool? _quickModePossible;

    #endregion

    #region Constructors

    public Caption() : base(true, false, false) {
        // Dieser Aufruf ist für den Designer erforderlich.
        InitializeComponent();
        // Fügen Sie Initialisierungen nach dem InitializeComponent()-Aufruf hinzu.
        IsSelectable = false;
    }

    #endregion

    #region Properties

    [DefaultValue(true)]
    public bool ContextMenuDefault { get; set; } = true;

    [DefaultValue(null)]
    public ReadOnlyCollection<ListItem>? CustomContextMenuItems { get; set; }

    /// <summary>
    /// Benötigt, dass der Designer das nicht erstellt
    /// </summary>
    [DefaultValue(0)]
    public new int TabIndex {
        get => 0;
        set { _ = value; base.TabIndex = 0; }
    }

    /// <summary>
    /// Benötigt, dass der Designer das nicht erstellt
    /// </summary>
    [DefaultValue(false)]
    public new bool TabStop {
        get => false;
        set { _ = value; base.TabStop = false; }
    }

    [DefaultValue(true)]
    public bool Translate { get; set; } = true;

    #endregion

    #region Methods

    public static Size RequiredTextSize(string text, Design design, bool translate, int maxwidth) {
        if (QuickModePossible(text, design, maxwidth)) {
            var s = Skin.GetBlueFont(design, States.Standard).MeasureString(text);
            return new Size((int)(s.Width + 1), (int)(s.Height + 1));
        }
        var eText = GetEText(text, design, States.Standard, translate, maxwidth);
        return eText.LastSize();
    }

    public List<ListItem>? GetContextMenuItems(object? hotItem) => null;

    internal void FitSize(int maxwidth) {
        if (_design == Design.Undefined) { GetDesign(); }
        var s = RequiredTextSize(Text, _design, Translate, maxwidth);
        Width = s.Width;
        Height = s.Height;
    }

    protected override void Dispose(bool disposing) {
        try {
            if (disposing) {
                _eText = null;
            }
        } finally {
            base.Dispose(disposing);
        }
    }

    protected override void DrawControl(Graphics gr, States state) {
        if (IsDisposed) { return; }
        base.DrawControl(gr, state);

        try {
            Skin.Draw_Back_Transparent(gr, DisplayRectangle, this);

            if (_design == Design.Undefined) {
                GetDesign();
                if (_design == Design.Undefined) { return; }
            }

            // Hover-/Zustands-Anhänge entfernen — gezeichnet wird nicht danach
            // unterschieden. Kein DebugPrint hier: Der feuerte pro Paint und koppelte
            // über MessageDG in die Statusleiste zurück (Text → OnTextChanged →
            // Invalidate → Paint → Meldung …).
            state &= ~(States.Standard_MouseOver | States.Standard_MousePressed | States.Standard_HasFocus);
            if (state is not States.Standard and not States.Standard_Disabled) { return; }

            if (!string.IsNullOrEmpty(Text)) {
                _quickModePossible ??= QuickModePossible(Text, _design, Width);
                if (_quickModePossible.Value) {
                    Skin.Draw_FormatedText(gr, Text, null, Alignment.Top_Left, new Rectangle(), _design, state, null, false, Translate);
                } else {
                    UseBackgroundBitmap = true;
                    _eText ??= GetEText(Text, _design, state, Translate, Width);
                    _eText.AreaControl = ClientRectangle;
                    _eText.Draw(gr, 1, 0, 0);
                }
            }
        } catch { }
    }

    protected override void OnMouseUp(MouseEventArgs e) {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Right) { ((IContextMenu)this).ContextMenuShow(this); }
    }

    protected override void OnSizeChanged(System.EventArgs e) {
        base.OnSizeChanged(e);
        _quickModePossible = null;
        _eText = null;
        Invalidate();
    }

    protected override void OnTextChanged(System.EventArgs e) {
        base.OnTextChanged(e);
        _quickModePossible = null;
        _eText = null;
        Invalidate();
    }

    private static ExtText GetEText(string text, Design design, States state, bool translate, int maxwidth) => new ExtText(design, state) {
        HtmlText = LanguageTool.DoTranslate(text, translate),
        TextDimensions = new Size(maxwidth, -1),
    };

    /// <summary>
    /// QuickMode nur für einfache Texte ohne Steuerzeichen, die in die verfügbare Breite passen. Längere Texte umbrechen.
    /// </summary>
    private static bool QuickModePossible(string text, Design design, int maxwidth) {
        if (text.Contains('<') || text.Contains('\r') || text.Contains('&')) { return false; }
        return Skin.GetBlueFont(design, States.Standard).MeasureString(text).Width <= maxwidth;
    }

    private void GetDesign() {
        _design = Design.Undefined;
        if (Parent is null) { return; }
        if (Parent is Forms.Form fm) { _design = fm.Design; }
        switch (_design) {
            case Design.Form_QuickInfo:
            case Design.Form_Notification:
            case Design.Form_Progressbar:
            case Design.Form_ContextMenu:
            case Design.Form_SelectBox_Dropdown:
            case Design.Form_AutoFilter:
                return;
        }
        switch (GetParentType()) {
            case ParentType.RibbonGroupBox:
            case ParentType.RibbonPage:
                _design = Design.RibbonBar_Caption;
                break;

            default:
                _design = Design.Caption;
                break;
        }
    }

    #endregion
}