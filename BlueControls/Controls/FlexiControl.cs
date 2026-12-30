// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.ControlStrategies;
using BlueControls.Designer_Support;
using BlueControls.EventArgs;
using BlueScript.EventArgs;
using BlueTable.Interfaces;
using System.Collections.ObjectModel;
using System.Threading;
using System.Threading.Tasks;

namespace BlueControls.Controls;

[Designer(typeof(BasicDesigner))]
[DefaultEvent(nameof(ValueChanged))]
public partial class FlexiControl : GenericControl, IBackgroundNone, IInputFormat, ITranslateable {

    #region Fields

    private Caption? _captionObject;

    private Caption? _infoCaption;
    private ControlStrategy? _strategy;

    #endregion

    #region Constructors

    public FlexiControl() : base(false, false, false) {
        // Dieser Aufruf ist für den Designer erforderlich.
        InitializeComponent();

        ControlStrategy = LineControlStrategy.ClassId;

        Size = new Size(200, 8);
    }

    /// <summary>
    /// Erzeugt eine fette Caption (isCaption) oder einen normalen Info-Text.
    /// Der Text wird immer als Value an die Strategie übergeben.
    /// </summary>
    public FlexiControl(string captionText, int width, bool isCaption) : base(false, false, false) {
        ControlStrategy = isCaption ? CaptionControlStrategy.ClassId : TextControlStrategy.ClassId;

        Value = captionText;
        CaptionPosition = CaptionPosition.ohne;

        Size = BlueControls.Controls.Caption.RequiredTextSize(captionText, Design.Caption, Translate, width);
        CreateSubControls();
    }

    #endregion

    #region Events

    [DefaultValue(AdditionalCheck.None)]
    public event EventHandler? DropDownShowing;

    public event EventHandler? ExecuteCommand;

    public event EventHandler<ListItemEventArgs>? ItemRemoved;

    public event EventHandler<NavigationDirectionEventArgs>? NavigateToNext;

    [Obsolete("Value Changed benutzen", true)]
    public new event EventHandler? TextChanged;

    public event EventHandler? ValueChanged;

    #endregion

    #region Properties

    [DefaultValue(AddType.None)]
    [Browsable(false)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public AddType AddAllowed {
        get;
        set {
            if (field == value) { return; }
            if (InvokeRequired) {
                Invoke(new Action(() => { AddAllowed = value; }));
                return;
            }
            field = value;
            _strategy?.AddAllowed = value;
        }
    }

    [DefaultValue(AdditionalCheck.None)]
    public AdditionalCheck AdditionalFormatCheck {
        get;
        set {
            if (field == value) { return; }

            if (InvokeRequired) {
                Invoke(new Action(() => { AdditionalFormatCheck = value; }));
                return;
            }

            field = value;
            _strategy?.AdditionalFormatCheck = value;
        }
    } = AdditionalCheck.None;

    public bool Allinitialized { get; private set; }

    [DefaultValue("")]
    public string AllowedChars {
        get;
        set {
            if (field == value) { return; }

            if (InvokeRequired) {
                Invoke(new Action(() => { AllowedChars = value; }));
                return;
            }

            field = value;
            _strategy?.AllowedChars = value;
        }
    } = string.Empty;

    [DefaultValue(true)]
    [Browsable(false)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool AutoSort {
        get;
        set {
            if (field == value) { return; }
            if (InvokeRequired) {
                Invoke(new Action(() => { AutoSort = value; }));
                return;
            }
            field = value;
            _strategy?.AutoSort = value;
        }
    } = true;

    [DefaultValue("")]
    public string Caption {
        get;
        set {
            if (field == value) { return; }

            if (InvokeRequired) {
                Invoke(new Action(() => { Caption = value; }));
                return;
            }

            field = value;
            UpdateLayout();
        }
    } = "";

    [DefaultValue(CaptionPosition.Über_dem_Feld)]
    public CaptionPosition CaptionPosition {
        get;
        set {
            if (field == value) { return; }

            if (InvokeRequired) {
                Invoke(new Action(() => { CaptionPosition = value; }));
                return;
            }

            field = value;
            UpdateLayout();
        }
    } = CaptionPosition.ohne;

    [DefaultValue(CheckBehavior.MultiSelection)]
    [Browsable(false)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public CheckBehavior CheckBehavior {
        get;
        set {
            if (field == value) { return; }
            if (InvokeRequired) {
                Invoke(new Action(() => { CheckBehavior = value; }));
                return;
            }
            field = value;
            _strategy?.CheckBehavior = value;
        }
    } = CheckBehavior.MultiSelection;

    /// <summary>
    /// ClassId der ControlStrategie, die das Bearbeitungs-Control erzeugt.
    /// </summary>
    [DefaultValue("None")]
    public string ControlStrategy {
        get;
        set {
            if (field == value) { return; }

            if (InvokeRequired) {
                Invoke(new Action(() => { ControlStrategy = value; }));
                return;
            }

            field = value;
            RemoveStrategy();
        }
    } = NoneControlStrategy.ClassId;

    /// <summary>
    /// Parameter der ControlStrategie als Json — analog zu RendererSettings beim Renderer.
    /// </summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public JsonObject ControlStrategyParameter {
        get;
        set {
            if (field == value) { return; }

            if (InvokeRequired) {
                Invoke(new Action(() => { ControlStrategyParameter = value; }));
                return;
            }

            field = value;
            RemoveStrategy();
        }
    } = new();

    /// <summary>
    /// Ab welchen Wert in Pixel das Eingabesteuerelement beginnen darf.
    /// </summary>
    [DefaultValue(-1)]
    public int ControlX {
        get;
        set {
            if (field == value) { return; }

            if (InvokeRequired) {
                Invoke(new Action(() => { ControlX = value; }));
                return;
            }

            field = value;
            UpdateLayout();
        }
    } = -1;

    [DefaultValue(null)]
    [Browsable(false)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public ReadOnlyCollection<ListItem>? CustomContextMenuItems {
        get;
        set {
            if (field == value) { return; }
            if (InvokeRequired) {
                Invoke(new Action(() => { CustomContextMenuItems = value; }));
                return;
            }

            field = value;
            _strategy?.CustomContextMenuItems = value;
        }
    }

    [DefaultValue(null)]
    [Browsable(false)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public IReadOnlySet<string>? CustomVocabulary {
        get;
        set {
            if (field == value) { return; }

            if (InvokeRequired) {
                Invoke(new Action(() => { CustomVocabulary = value; }));
                return;
            }

            field = value;
            _strategy?.CustomVocabulary = value;
        }
    }

    /// <summary>
    /// Info wird nur angezeigt, wenn ShowInfoWhenDisabled True ist
    /// </summary>
    [DefaultValue("")]
    [Browsable(false)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string DisabledReason {
        get;
        set {
            if (field == value) { return; }

            if (InvokeRequired) {
                Invoke(new Action(() => { DisabledReason = value; }));
                return;
            }

            var changeEnabled = string.IsNullOrEmpty(field) != string.IsNullOrEmpty(value);
            field = value;
            if (changeEnabled) {
                DoEnabledState();
            } else if (ShowInfoWhenDisabled) {
                DoInfoTextCaption();
            }
        }
    } = string.Empty;

    /// <summary>
    /// Berücksichtigt die eigene Sperre und die des übergeordneten Steuerelements.
    /// </summary>
    [DefaultValue(true)]
    [Browsable(false)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public new bool Enabled => base.Enabled && InputEnabled;

    private bool InputEnabled => !DesignMode && string.IsNullOrEmpty(DisabledReason);

    [DefaultValue("")]
    public string ForbiddenChars {
        get;
        set {
            if (field == value) { return; }

            if (InvokeRequired) {
                Invoke(new Action(() => { ForbiddenChars = value; }));
                return;
            }

            field = value;
            _strategy?.ForbiddenChars = value;
        }
    } = string.Empty;

    /// <summary>
    /// Zeigt rechts oben im Eck ein kleines Symbol an, dessen hier eingegebener Text angezeigt wird.
    /// </summary>
    [DefaultValue("")]
    public string InfoText {
        get;
        set {
            if (field == value) { return; }

            if (InvokeRequired) {
                Invoke(new Action(() => { InfoText = value; }));
                return;
            }

            field = value;
            DoInfoTextCaption();
        }
    } = string.Empty;

    public bool Initializing { get; private set; }

    [DefaultValue(null)]
    [Browsable(false)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public List<ListItem>? ListItems {
        get;
        set {
            if (field == value) { return; }
            if (InvokeRequired) {
                Invoke(new Action(() => { ListItems = value; }));
                return;
            }

            field = value;
            _strategy?.ListItems = value;
        }
    }

    [DefaultValue(4000)]
    public int MaxTextLength {
        get;
        set {
            if (field == value) { return; }

            if (InvokeRequired) {
                Invoke(new Action(() => { MaxTextLength = value; }));
                return;
            }

            field = value;
            _strategy?.MaxTextLength = value;
        }
    } = 4000;

    [DefaultValue(4000)]
    public int MaxTextLineLength {
        get;
        set {
            if (field == value) { return; }

            if (InvokeRequired) {
                Invoke(new Action(() => { MaxTextLineLength = value; }));
                return;
            }

            field = value;
            _strategy?.MaxTextLineLength = value;
        }
    } = 4000;

    [DefaultValue(0)]
    public int MinTextLength {
        get;
        set {
            if (field == value) { return; }

            if (InvokeRequired) {
                Invoke(new Action(() => { MinTextLength = value; }));
                return;
            }

            field = value;
            _strategy?.MinTextLength = value;
        }
    }

    [DefaultValue(false)]
    [Browsable(false)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool MoveAllowed {
        get;
        set {
            if (field == value) { return; }
            if (InvokeRequired) {
                Invoke(new Action(() => { MoveAllowed = value; }));
                return;
            }

            field = value;
            _strategy?.MoveAllowed = value;
        }
    }

    /// <summary>
    /// Falls das Steuerelement Multiline unterstützt, wird dieser angezeigt
    /// </summary>
    [DefaultValue(false)]
    public bool MultiLine {
        get;
        set {
            if (field == value) { return; }

            if (InvokeRequired) {
                Invoke(new Action(() => { MultiLine = value; }));
                return;
            }

            field = value;
            _strategy?.MultiLine = value;
        }
    }

    /// <summary>
    /// Optische Ersetzungsregeln im Format "Alt|Neu", längster Suchtext zuerst.
    /// Wird der Wert in einem Textfeld bearbeitet, wird zu jedem Treffer eine graue Ersatz-Vorschau angezeigt.
    /// </summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public ReadOnlyCollection<string> OpticalReplace {
        get;
        set {
            if (ReferenceEquals(field, value)) { return; }
            var v = LanguageTool.SortReplaceRules(value);
            if (!field.IsDifferentTo(v)) { return; }

            if (InvokeRequired) {
                Invoke(new Action(() => { OpticalReplace = v; }));
                return;
            }

            field = v;
            _strategy?.OpticalReplace = v;
        }
    } = ReadOnlyCollection<string>.Empty;

    [DefaultValue(1)]
    [Browsable(false)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int RaiseChangeDelay {
        get;
        set {
            if (field == value) { return; }
            if (InvokeRequired) {
                Invoke(new Action(() => { RaiseChangeDelay = value; }));
                return;
            }
            field = value;
            _strategy?.RaiseChangeDelay = value;
        }
    }

    [DefaultValue("")]
    public string RegexCheck {
        get;
        set {
            if (field == value) { return; }

            if (InvokeRequired) {
                Invoke(new Action(() => { RegexCheck = value; }));
                return;
            }

            field = value;
            _strategy?.RegexCheck = value;
        }
    } = string.Empty;

    [DefaultValue(false)]
    [Browsable(false)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool RemoveAllowed {
        get;
        set {
            if (field == value) { return; }
            if (InvokeRequired) {
                Invoke(new Action(() => { RemoveAllowed = value; }));
                return;
            }

            field = value;
            _strategy?.RemoveAllowed = value;
        }
    }

    [DefaultValue(false)]
    public bool ShowInfoWhenDisabled {
        get;
        set {
            if (field == value) { return; }

            if (InvokeRequired) {
                Invoke(new Action(() => { ShowInfoWhenDisabled = value; }));
                return;
            }

            field = value;
            DoInfoTextCaption();
        }
    }

    /// <summary>
    /// Aktive Strategie; wird beim ersten Zugriff automatisch erzeugt.
    /// Bleibt die Erzeugung erfolglos, die gecachte Prototyp-Instanz.
    /// </summary>
    [Browsable(false)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public ControlStrategy Strategy {
        get {
            if (!Allinitialized && !Initializing && !IsDisposed) { CreateSubControls(); }
            return _strategy ?? ControlStrategies.ControlStrategy.Cached(ControlStrategy);
        }
    }

    /// <summary>
    /// Falls das Steuerelement eine Suffix unterstützt, wird dieser angezeigt
    /// </summary>
    [DefaultValue("")]
    public string Suffix {
        get;
        set {
            if (field == value) { return; }

            if (InvokeRequired) {
                Invoke(new Action(() => { Suffix = value; }));
                return;
            }

            field = value;
            _strategy?.Suffix = value;
        }
    } = string.Empty;

    [Obsolete("Value anstelle Text benutzen", true)]
    [DefaultValue("")]
    [Browsable(false)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public new string Text { get; set; } = string.Empty;

    [DefaultValue(false)]
    public bool TextInputAllowed {
        get;
        set {
            if (field == value) { return; }
            if (InvokeRequired) {
                Invoke(new Action(() => { TextInputAllowed = value; }));
                return;
            }

            field = value;
            _strategy?.TextInputAllowed = value;
        }
    } = false;

    [DefaultValue(true)]
    public bool Translate {
        get;
        set {
            if (field == value) { return; }

            if (InvokeRequired) {
                Invoke(new Action(() => { Translate = value; }));
                return;
            }

            field = value;

            if (_captionObject is { IsDisposed: false } c) { c.Translate = value; }
        }
    } = true;

    [DefaultValue("")]
    [Browsable(false)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string Value {
        get;
        set {
            if (field == value) { return; }

            if (InvokeRequired) {
                Invoke(new Action(() => { Value = value; }));
                return;
            }

            field = value; // Wert beim Strategiewechsel erhalten.
            _strategy?.Value = value;
            OnValueChanged();
        }
    } = string.Empty;

    #endregion

    #region Methods

    public void BeginUpdate() => _strategy?.BeginInit();

    public void EndUpdate() => _strategy?.EndInit();

    public Task HighlightWordsAsync(IReadOnlyList<string> words, string ownWord, CancellationToken cancellationToken) =>
                    _strategy?.HighlightWordsAsync(words, ownWord, cancellationToken) ?? Task.CompletedTask;

    public bool WasValueClicked() => _strategy?.WasValueClicked() ?? false;

    internal void InvokeNavigateToNext(NavigationDirection direction) => OnNavigateToNext(direction);

    protected override void Dispose(bool disposing) {
        try {
            if (disposing) {
                _strategy?.Dispose();
                _strategy = null;

                _captionObject = null;
                _infoCaption = null;

                Allinitialized = false;

                var childControls = new List<System.Windows.Forms.Control>();
                foreach (System.Windows.Forms.Control c in Controls) { childControls.Add(c); }

                foreach (var c in childControls) {
                    if (c is IDisposable d) { d.Dispose(); }
                }

                components?.Dispose();
            }
        } finally {
            base.Dispose(disposing);
        }
    }

    protected override void DrawControl(Graphics gr, States state) {
        if (IsDisposed) { return; }
        base.DrawControl(gr, state);

        Skin.Draw_Back_Transparent(gr, ClientRectangle, this);
        if (!Allinitialized) { CreateSubControls(); }
    }

    protected override void OnEnabledChanged(System.EventArgs e) {
        base.OnEnabledChanged(e);
        // WinForms vererbt die Sperre des übergeordneten Steuerelements.
        if ((ShowInfoWhenDisabled || InfoText is { Length: > 0 }) && string.IsNullOrEmpty(DisabledReason) && !InvokeRequired) {
            DoInfoTextCaption();
        }
    }

    protected virtual void OnDropDownShowing() {
        if (IsDisposed) { return; }
        DropDownShowing?.Invoke(this, System.EventArgs.Empty);
    }

    protected virtual void OnExecuteCommand() {
        if (IsDisposed) { return; }
        ExecuteCommand?.Invoke(this, System.EventArgs.Empty);
    }

    protected virtual void OnItemRemoved(ListItemEventArgs e) {
        if (IsDisposed) { return; }
        ItemRemoved?.Invoke(this, e);
    }

    protected virtual void OnNavigateToNext(NavigationDirection direction) {
        if (IsDisposed) { return; }
        NavigateToNext?.Invoke(this, new NavigationDirectionEventArgs(direction));
    }

    protected override void OnQuickInfoChanged() {
        if (IsDisposed) { return; }
        base.OnQuickInfoChanged();
        if (_strategy is { } s) { s.QuickInfo = QuickInfo; }
    }

    protected override void OnSizeChanged(System.EventArgs e) {
        base.OnSizeChanged(e);
        if (_strategy is { } s) { s.ParentHeight = Height; }
    }

    protected virtual void OnValueChanged() {
        if (IsDisposed) { return; }
        ValueChanged?.Invoke(this, System.EventArgs.Empty);
    }

    private void _InfoCaption_Click(object? sender, System.EventArgs e) => _strategy?.HandleCaptionClick();

    private void Control_Create_Caption() {
        if (CaptionPosition == CaptionPosition.ohne) { return; }
        _captionObject ??= new Caption { Enabled = InputEnabled };
        _captionObject.Translate = Translate;

        // Die Beschriftung darf beim Zeichnen keine weitere Größenänderung auslösen.

        _captionObject.Text = CaptionPosition is CaptionPosition.Links_neben_dem_Feld_unsichtbar
                     or CaptionPosition.Über_dem_Feld_unsichtbar
            ? " "
            : Caption;

        _captionObject.Size = BlueControls.Controls.Caption.RequiredTextSize(_captionObject.Text, Design.Caption, Translate, -1);
        if (_captionObject.Parent != this) { Controls.Add(_captionObject); }
        _captionObject.Visible = true;
        _captionObject.BringToFront();
    }

    /// <summary>
    /// Erstellt Beschriftung und Eingabefeld mit dem aktuellen Wert.
    /// </summary>
    internal void CreateSubControls() {
        if (InvokeRequired) {
            Invoke(new Action(CreateSubControls));
            return;
        }
        if (IsDisposed) { return; }
        if (Allinitialized || Initializing) { return; }

        if (Width < 5 || Height < 5) { return; }
        Initializing = true;
        SuspendLayout();

        try {
            _strategy = ControlStrategies.ControlStrategy.CreateNew(ControlStrategy);

            _strategy.BeginInit();
            _strategy.ControlStrategyParameter = ControlStrategyParameter;

            _strategy.AdditionalFormatCheck = AdditionalFormatCheck;
            _strategy.AddAllowed = AddAllowed;
            _strategy.AllowedChars = AllowedChars;
            _strategy.ForbiddenChars = ForbiddenChars;
            _strategy.AutoSort = AutoSort;
            _strategy.CheckBehavior = CheckBehavior;
            _strategy.MaxTextLength = MaxTextLength;
            _strategy.MaxTextLineLength = MaxTextLineLength;
            _strategy.MinTextLength = MinTextLength;
            _strategy.MultiLine = MultiLine;
            _strategy.MoveAllowed = MoveAllowed;
            _strategy.RegexCheck = RegexCheck;
            _strategy.CustomVocabulary = CustomVocabulary;
            _strategy.Suffix = Suffix;
            _strategy.OpticalReplace = OpticalReplace;
            _strategy.ParentHeight = Height;
            _strategy.QuickInfo = QuickInfo;
            _strategy.ListItems = ListItems;
            _strategy.CustomContextMenuItems = CustomContextMenuItems;
            _strategy.RaiseChangeDelay = RaiseChangeDelay;
            _strategy.TextInputAllowed = TextInputAllowed;

            // Control erst nach den Parametern erzeugen — Border bestimmt, welches Control zurückgegeben wird.
            var _strategyControl = _strategy.CreateControl();

            Control_Create_Caption();
            if (_strategyControl is { IsDisposed: false }) {
                PositionStrategyControl(_strategyControl);
                if (!InputEnabled) { _strategyControl.Enabled = false; }
                Controls.Add(_strategyControl);
            }

            Allinitialized = true;
            _strategy.EndInit();

            // Wert erst nach EndInit zuweisen: ApplyStyle (u. a. TextFormatingAllowed)
            // muss am Control ankommen, bevor der Text (HTML vs. Plain) geparst wird.
            _strategy.Value = Value;

            // Der Value-Setter verdrahtet die Strategie auch bei leerem Wert.
            DoEnabledState();

            _strategy.ValueChanged += Strategy_ValueChanged;
            _strategy.NavigateToNext += Strategy_NavigateToNext;
            _strategy.ExecuteCommand += Strategy_ExecuteCommand;
            _strategy.DropDownShowing += Strategy_DropDownShowing;
            _strategy.ItemRemoved += Strategy_ItemRemoved;
        } catch {
            _strategy?.Dispose();
            _strategy = null;
            Allinitialized = true;
        } finally {
            Initializing = false;
            ResumeLayout(true);
        }
    }

    private void DoEnabledState() {
        var enabled = InputEnabled;
        var parentEnabled = base.Enabled;
        for (var i = 0; i < Controls.Count; i++) {
            if (Controls[i] is { } child && child != _infoCaption && (!parentEnabled || child.Enabled != enabled)) {
                child.Enabled = enabled;
            }
        }
        if (ShowInfoWhenDisabled || InfoText is { Length: > 0 }) { DoInfoTextCaption(); }
    }

    private void DoInfoTextCaption() {
        if (Disposing || IsDisposed) { return; }
        var disabledReason = DisabledReason;
        if (string.IsNullOrEmpty(disabledReason) && !base.Enabled) { disabledReason = "Übergeordnetes Steuerelement ist deaktiviert."; }

        if (string.IsNullOrEmpty(disabledReason) ? string.IsNullOrEmpty(InfoText) : !ShowInfoWhenDisabled) {
            _infoCaption?.Visible = false;
            return;
        }

        string txt;
        string symbol;
        if (string.IsNullOrEmpty(disabledReason)) {
            symbol = "<imagecode=Warnung|16>";
            txt = InfoText;
        } else if (string.IsNullOrEmpty(InfoText)) {
            symbol = "  <imagecode=Schloss|10|||||150||20>";
            txt = disabledReason;
        } else {
            symbol = "<imagecode=Information|16>";
            txt = "<b>Der Wert kann nicht bearbeitet werden:</b><br>" + disabledReason + "<br><br><b>Enthält aber einen Fehler:</b><br>" + InfoText;
        }

        if (_infoCaption is null) {
            _infoCaption = new Caption {
                Name = "Info",
                Bounds = new Rectangle(Width - 18, 0, 18, 18),
                Anchor = System.Windows.Forms.AnchorStyles.Right | System.Windows.Forms.AnchorStyles.Top
            };
            _infoCaption.Click += _InfoCaption_Click;
        }

        _infoCaption.QuickInfo = txt;
        _infoCaption.Text = symbol;
        if (_infoCaption.Parent != this) { Controls.Add(_infoCaption); }
        _infoCaption.Visible = true;
        _infoCaption.BringToFront();
    }

    private void PositionStrategyControl(System.Windows.Forms.Control control) {
        var left = 0;
        var top = 0;
        if (CaptionPosition != CaptionPosition.ohne) {
            var size = _captionObject is { IsDisposed: false } caption && caption.Text == Caption
                ? caption.Size
                : BlueControls.Controls.Caption.RequiredTextSize(Caption, Design.Caption, Translate, -1);

            if (CaptionPosition is CaptionPosition.Links_neben_dem_Feld or CaptionPosition.Links_neben_dem_Feld_unsichtbar) {
                left = Math.Max(ControlX, size.Width + Skin.PaddingSmal);
            } else {
                top = Math.Max(ControlX, size.Height);
            }
        }

        control.SetBounds(left, top, Math.Max(0, Width - left), Math.Max(0, Height - top));
        control.Anchor = System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Left | System.Windows.Forms.AnchorStyles.Right | System.Windows.Forms.AnchorStyles.Bottom;
        control.Visible = true;
    }

    /// <summary>
    /// Entfernt nur die Strategy und deren Control. Caption und InfoCaption bleiben erhalten.
    /// Setzt Allinitialized auf false, sodass beim nächsten Zeichnen die Strategy neu erstellt wird.
    /// </summary>
    private void RemoveStrategy() {
        if (_strategy is null) {
            Allinitialized = false;
            return;
        }
        _strategy.Dispose();
        _strategy = null;
        Allinitialized = false;
    }

    private void Strategy_DropDownShowing(object? sender, System.EventArgs e) => OnDropDownShowing();

    private void Strategy_ExecuteCommand(object? sender, System.EventArgs e) => OnExecuteCommand();

    private void Strategy_ItemRemoved(object? sender, ListItemEventArgs e) => OnItemRemoved(e);

    private void Strategy_NavigateToNext(object? sender, NavigationDirectionEventArgs e) => InvokeNavigateToNext(e.Direction);

    private void Strategy_ValueChanged(object? sender, TextEventArgs e) => Value = e.Text;

    /// <summary>
    /// Aktualisiert das Layout (Caption und Position des Strategy-Controls),
    /// ohne die Strategy zu zerstören.
    /// </summary>
    private void UpdateLayout() {
        if (CaptionPosition == CaptionPosition.ohne && _captionObject is { IsDisposed: false }) {
            _captionObject.Visible = false;
            _captionObject.Dispose();
            _captionObject = null;
        }

        if (_strategy is null && _captionObject is null) { return; }
        Control_Create_Caption();
        if (_strategy?.Control is { IsDisposed: false } control) { PositionStrategyControl(control); }
        Invalidate();
    }

    #endregion
}
