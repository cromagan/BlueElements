// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.Chars;

using BlueControls.Designer_Support;
using BlueControls.EventArgs;
using BlueControls.MarkRenderer;
using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;

namespace BlueControls.Controls;

[Designer(typeof(TextBoxDesigner))]
[DefaultEvent(nameof(TextChanged))]
public partial class TextBox : ZoomPad, IContextMenu, IInputFormat {

    #region Fields

    private const string ExtCharFormat = "BlueElements.ExtChar";
    private readonly ExtText _eTxt;
    private readonly List<ZoneMarkRenderer> _zones = [];

    private int _blinkCount;

    private System.Threading.Timer? _blinker;

    private bool _blinkerEnabled;

    private bool _cursorVisible;

    private bool _doubleClicked;

    private Size _lastCanvasSize = Size.Empty;

    private string _lastCheckedText = string.Empty;

    private DateTime _lastUserActionForSpellChecking = DateTime.UtcNow;

    private int _markEnd = -1;

    private int _markStart = -1;

    private bool _mustCheck = true;

    private List<(string Search, string Replace)> _opticalRules = [];

    private int _raiseChangeDelay;

    #endregion

    #region Constructors

    public TextBox() {
        // ZoomPad-Konstruktor bereits übernommen (incl. InitializeComponent für Slider).
        // TextBox-Initialisierung folgt nach dem Designer-Init.
        InitializeComponent();

        // TextBox soll den Text oben links darstellen - nicht zentrieren,
        // falls der Slider nicht sichtbar ist (Default von ZoomPad wäre AutoCenter = true).
        AutoCenter = false;

        _eTxt = new ExtText(Design, States.Standard); // Design auf Standard setzen wegen Virtal member call
        _eTxt.PropertyChanged += _eTxt_PropertyChanged;
        _blinker = new System.Threading.Timer(_ => {
            if (!IsDisposed && IsHandleCreated) {
                try { BeginInvoke(new Action(Blinker_Tick)); } catch { /* Control disposed */ }
            }
        }, null, System.Threading.Timeout.Infinite, System.Threading.Timeout.Infinite);
    }

    #endregion

    #region Events

    public event EventHandler? EnterKey;

    public event EventHandler? EscKey;

    public event EventHandler<NavigationDirectionEventArgs>? NavigateToNext;

    public event EventHandler? TabKey;

    #endregion

    #region Properties

    public static bool IsSpellChecking { get; private set; }

    [DefaultValue(AdditionalCheck.None)]
    public AdditionalCheck AdditionalFormatCheck { get; set; } = AdditionalCheck.None;

    [DefaultValue("")]
    public string AllowedChars {
        get;
        set {
            if (IsDisposed || field == value) { return; }
            field = value;
            GenerateEtxt(false);
        }
    } = string.Empty;

    [DefaultValue(true)]
    public bool ContextMenuDefault { get; set; } = true;

    /// <summary>
    /// Zoom per Mausrad nur aktiv, wenn STRG gedrückt ist.
    /// Ohne STRG wird (sofern vorhanden) der vertikale Slider bewegt.
    /// </summary>
    public override bool ControlMustPressedForZoomWithWheel => true;

    [DefaultValue(null)]
    public ReadOnlyCollection<ListItem>? CustomContextMenuItems { get; set; }

    [DefaultValue(null)]
    [Browsable(false)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public IReadOnlySet<string>? CustomVocabulary {
        get;
        set {
            if (IsDisposed || field == value) { return; }
            field = value;
            _mustCheck = true;
            Invalidate();
        }
    }

    [DefaultValue("")]
    public string ForbiddenChars {
        get;
        set {
            if (IsDisposed || field == value) { return; }
            field = value;
            GenerateEtxt(false);
        }
    } = string.Empty;

    [DefaultValue(4000)]
    public int MaxTextLength {
        get;
        set {
            if (IsDisposed || field == value) { return; }
            field = value;
            GenerateEtxt(false);
        }
    } = 4000;

    [DefaultValue(4000)]
    public int MaxTextLineLength {
        get;
        set {
            if (IsDisposed || field == value) { return; }
            field = value;
            GenerateEtxt(false);
        }
    } = 4000;

    [DefaultValue(0)]
    public int MinTextLength {
        get;
        set {
            if (IsDisposed || field == value) { return; }
            field = value;
            GenerateEtxt(false);
        }
    }

    /// <summary>
    /// Falls das Steuerelement Multiline unterstützt, wird dieser angezeigt
    /// </summary>
    [DefaultValue(false)]
    public bool MultiLine {
        get;
        set {
            if (IsDisposed || field == value) { return; }
            field = value;
            GenerateEtxt(false);
            Invalidate_MaxBounds();
        }
    }

    /// <summary>
    /// Optische Ersetzungsregeln im Format "Alt|Neu", längster Suchtext zuerst.
    /// Zu jedem Treffer wird ein nicht löschbarer OpticalReplaceChar eingefügt,
    /// der den Ersatz halb so groß und hellgrau anzeigt.
    /// Der längste Suchtext greift zuerst (X1|A1 vor X|Y).
    /// </summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public ReadOnlyCollection<string> OpticalReplace {
        get;
        set {
            if (IsDisposed) { return; }
            var v = LanguageTool.SortReplaceRules(value);
            if (!field.IsDifferentTo(v)) { return; }
            field = v;
            _opticalRules = LanguageTool.ParseOpticalReplace([.. v]);
            UpdateOpticalReplaceChars();
            Invalidate();
        }
    } = new([]);

    [DefaultValue(0)]
    public int RaiseChangeDelay {
        get => _raiseChangeDelay / 2; // Umrechnung aus Sekunden
        set {
            if (IsDisposed || _raiseChangeDelay == value * 2) { return; }
            _raiseChangeDelay = value * 2;
            RaiseEventIfTextChanged(false);
        }
    }

    /// <summary>
    /// Meldet, ob sich der Text seit dem letzten ausgelösten TextChanged geändert hat (RaiseChangeDelay läuft noch).
    /// </summary>
    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool IsChangePending => !IsDisposed && Text != _lastCheckedText;

    [DefaultValue("")]
    public string RegexCheck {
        get;
        set {
            if (IsDisposed || field == value) { return; }
            field = value;
            GenerateEtxt(false);
        }
    } = string.Empty;

    [DefaultValue(false)]
    public bool SpellCheckingEnabled {
        get;
        set {
            if (IsDisposed || field == value) { return; }
            field = value;
            AbortSpellChecking();
            Invalidate();
        }
    }

    [DefaultValue("")]
    public string Suffix {
        get;
        set {
            if (IsDisposed || field == value) { return; }
            field = value;
            Invalidate();
        }
    } = string.Empty;

    [AllowNull]
    [DefaultValue("")]
    public override string Text {
        get {
            if (IsDisposed) { return string.Empty; }
            return TextFormatingAllowed ? _eTxt.HtmlText : _eTxt.PlainText;
        }

        set {
            if (IsDisposed) { return; }

            var processedValue = value ?? string.Empty;
            if (!string.IsNullOrEmpty(processedValue)) {
                processedValue = processedValue.Replace("\n", string.Empty).Replace("\r", "\r\n");
            }

            if (TextFormatingAllowed) {
                if (processedValue == _eTxt.HtmlText) { return; }
            } else {
                if (processedValue == _eTxt.PlainText) { return; }
            }

            AbortSpellChecking();
            GenerateEtxt(true);

            if (TextFormatingAllowed) {
                _eTxt.HtmlText = processedValue;
            } else {
                _eTxt.PlainText = processedValue;
            }

            _mustCheck = true;
            Invalidate();
            RaiseEventIfTextChanged(true);  // Wichtig, z.B: für ComboBox
        }
    }

    [DefaultValue(false)]
    public bool TextFormatingAllowed {
        get;
        set {
            if (IsDisposed || field == value) { return; }
            field = value;
            GenerateEtxt(false);
        }
    }

    [DefaultValue(SteuerelementVerhalten.Scrollen_ohne_Textumbruch)]
    public SteuerelementVerhalten Verhalten {
        get;
        set {
            if (IsDisposed || field == value) { return; }
            field = value;
            Invalidate_MaxBounds();
        }
    } = SteuerelementVerhalten.Scrollen_ohne_Textumbruch;

    /// <summary>
    /// Hook für externe Erweiterungen des Kontextmenüs.
    /// Wird zu Beginn von GetContextMenuItems aufgerufen;
    /// die gelieferten Einträge werden vor den Standard-Einträgen eingefügt.
    /// Wird z.B. von TextBoxSuggestions genutzt, um die Vorschläge
    /// in das Kontextmenü der internen TextBox zu transferieren.
    /// </summary>
    [Browsable(false)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal Func<object?, List<ListItem>?>? AdditionalContextMenuItems { get; set; }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal int CursorPosition {
        get => Math.Max(0, Math.Max(_markStart, _markEnd));
        set {
            _markStart = Math.Clamp(value, 0, _eTxt.Count);
            _markEnd = -1;
            EnsureCursorVisible();
            Invalidate();
        }
    }

    protected override bool AllowScrollWithoutSliderX => true;
    protected virtual Design Design => Design.TextBox;

    /// <summary>
    /// Horizontaler Slider wird von der TextBox nicht genutzt.
    /// Horizontales Scrollen (Cursor-Verfolgung im Singleline-Modus) erfolgt
    /// durch direktes Setzen von ZoomPad.OffsetX, siehe
    /// EnsureCursorVisible.
    /// </summary>
    protected override bool ShowSliderX => false;

    protected override int SmallChangeY => 20;

    #endregion

    #region Methods

    public static (int markStart, int markEnd, string word) GetContextData(object? context) {
        if (context is not List<string> tags) { return (-1, -1, string.Empty); }

        return (
            IntParse(tags.TagGet("MarkStart")),
            IntParse(tags.TagGet("MarkEnd")),
            tags.TagGet("Word") ?? string.Empty
        );
    }

    public virtual List<ListItem>? GetContextMenuItems(object? hotItem) {
        List<ListItem> contextMenu = [];
        AbortSpellChecking();

        if (AdditionalContextMenuItems?.Invoke(hotItem) is { } additional && additional.Count > 0) {
            contextMenu.AddRange(additional);
        }

        var (markStart, markEnd, word) = GetContextData(hotItem);

        if (SpellCheckingEnabled && !Dictionary.IsWordOk(word, CustomVocabulary)) {
            contextMenu.Add(ItemOf("Rechtschreibprüfung", true));
            if (IsSpellChecking) {
                contextMenu.Add(ItemOf("Gerade ausgelastet...", "Gerade ausgelastet...", false));
            } else {
                var sim = Dictionary.SimilarTo(word, CustomVocabulary);
                if (sim is not null) {
                    var delStart = markEnd < 0 ? _eTxt.WordStart(markStart) : markStart;
                    var delEnd = markEnd < 0 ? _eTxt.WordEnd(markStart) : markEnd;
                    foreach (var thisS in sim) {
                        contextMenu.Add(ItemOf($" - {thisS}", null, (s, e) => {
                            _markStart = Char_DelBereich(delStart, delEnd, false);
                            _markEnd = -1;
                            _markStart = Insert(_markStart, thisS);
                        }, true, string.Empty));
                    }
                } else {
                    contextMenu.Add(ItemOf("Keine Vorschläge", "Keine Vorschläge", false));
                }
            }
            contextMenu.Add(Separator());
        }

        var marked = markEnd > markStart;
        if (this is not ComboBox { DropDownStyle: not DropDownMode.DropDown }) {
            contextMenu.Add(ItemOf("Ausschneiden", ImageCode.Schere, Contextmenu_Cut, marked));
            contextMenu.Add(ItemOf("Kopieren", ImageCode.Kopieren, Contextmenu_Copy, marked));
            contextMenu.Add(ItemOf("Einfügen (Text)", ImageCode.Clipboard, Contextmenu_Paste, System.Windows.Forms.Clipboard.ContainsText() && Enabled));

            if (TextFormatingAllowed) {
                contextMenu.Add(Separator());
                contextMenu.Add(ItemOf("Sonderzeichen einfügen", ImageCode.Sonne, Contextmenu_Sonderzeichen, true));

                contextMenu.Add(Separator());
                contextMenu.Add(ItemOf("Als Überschrift markieren", Skin.GetBlueFont(Win11, PadStyles.Title).SymbolForReadableText(), Contextmenu_Caption, marked, string.Empty));
                contextMenu.Add(ItemOf("Fettschrift", Skin.GetBlueFont(Win11, PadStyles.Emphasized).SymbolForReadableText(), Contextmenu_Bold, marked, string.Empty));
                contextMenu.Add(ItemOf("Als normalen Text markieren", Skin.GetBlueFont(Win11, PadStyles.Standard).SymbolForReadableText(), Contextmenu_NoCaption, marked, string.Empty));
            }
        }

        return contextMenu;
    }

    public int Insert(int pos, string? nt) {
        if (string.IsNullOrEmpty(nt)) { return pos; }

        var filtered = nt.RemoveChars(Char_NotFromClip);
        if (!MultiLine) { filtered = filtered.RemoveChars("\r\n"); }

        foreach (var t in filtered) {
            pos = Insert(pos, t, false);
        }

        EnsureCursorVisible();
        RaiseEventIfTextChanged(false);
        Invalidate();

        return pos;
    }

    public void Mark(string markKey, int first, int last) => Mark(markKey, first, last, null);

    /// <summary>
    /// True, wenn der Text bei der gegebenen Control-Größe nicht passt und
    /// der vertikale Scrollbalken (SliderSize breit) erscheinen wird.
    /// </summary>
    public bool NeedsVerticalScrollbar(Size controlSize) {
        if (IsDisposed || Verhalten != SteuerelementVerhalten.Scrollen_mit_Textumbruch) { return false; }

        // Umbruchbreite in Canvas-Koordinaten, identisch zur Berechnung im DrawControl.
        var wrapWidth = Math.Max(1, (int)((controlSize.Width - (Skin.PaddingSmal * 2)) / Zoom));

        var oldDimensions = _eTxt.TextDimensions;
        _eTxt.TextDimensions = new Size(wrapWidth, -1);
        var neededHeight = _eTxt.HeightControl * Zoom;
        _eTxt.TextDimensions = oldDimensions;

        return neededHeight > controlSize.Height;
    }

    public void Unmark(string markKey) => _zones.RemoveAll(z => z.Type == markKey);

    internal void Mark(string markKey, int first, int last, Color? overrideColor) {
        var renderer = AllRenderers[markKey];
        if (renderer is null) { return; }
        var end = Math.Min(last, _eTxt.Count - 1);
        _zones.Add(new ZoneMarkRenderer(renderer, first, end, overrideColor));
    }

    internal void ProcessKey(AsciiKey keyAscii) {
        _blinkCount = 0;
        // http://www.manderby.com/informatik/allgemeines/ascii.php
        if (MousePressing) { return; }

        switch (keyAscii) {
            case AsciiKey.DEL:
                // Eigentlich auch noch Ascii Code - steht bei ISO als Del
                if (_markEnd < 0) {
                    // Ein einzelnes geschütztes Zeichen wird nicht gelöscht
                    if (_markStart < _eTxt.Count && _eTxt[_markStart].IsProtected) { break; }
                    _markStart = Char_DelBereich(_markStart, _markStart + 1, true);
                } else {
                    // Geschützte Zeichen in der Markierung wandern an den Anfang der Markierung
                    _markStart = Char_DelBereich(_markStart, _markEnd, true);
                }
                _markEnd = -1;
                break;

            case AsciiKey.ENTER:
                if (MultiLine) {
                    _markStart = Char_DelBereich(_markStart, _markEnd, false);
                    _markEnd = -1;
                    _markStart = Insert(_markStart, new CrLfChar(_eTxt, _markStart), true);
                }
                break;

            case AsciiKey.BackSpace:
                if (_markEnd < 0) {
                    // Ein einzelnes geschütztes Zeichen wird nicht gelöscht
                    if (_markStart > 0 && _eTxt[_markStart - 1].IsProtected) { break; }
                    _markStart = Char_DelBereich(Math.Max(_markStart - 1, 0), _markStart, true);
                } else {
                    // Geschützte Zeichen in der Markierung wandern an den Anfang der Markierung
                    _markStart = Char_DelBereich(_markStart, _markEnd, true);
                }
                _markEnd = -1;
                break;

            case AsciiKey.StrgC:
                Clipboard_Copy(_markStart, _markEnd);
                return;

            case AsciiKey.StrgV:
                _markStart = Char_DelBereich(_markStart, _markEnd, false);
                _markEnd = -1;
                _markStart = InsertClipboard(_markStart);
                break;

            case AsciiKey.StrgX:
                Clipboard_Copy(_markStart, _markEnd);
                _markStart = Char_DelBereich(_markStart, _markEnd, true);
                break;

            case AsciiKey.StrgF:
            case AsciiKey.LineFeed:   //Zeilenumbruch, Kommt vor, wen man was aus einem anderen Programm kopiert,
            case AsciiKey.TAB:
                return;

            case AsciiKey.StrgA:
                MarkAll();
                break;

            default:
                if (keyAscii >= AsciiKey.Space) //Ascii-Codes (Außer 127 = DEL)
                    {
                    _markStart = Char_DelBereich(_markStart, _markEnd, false);
                    _markEnd = -1;
                    _markStart = Insert(_markStart, (char)keyAscii, true);
                    if (MaxTextLength > 0 && _eTxt.TextLength >= MaxTextLength) {
                        OnNavigateToNext(NavigationDirection.Next);
                    }
                }
                break;
        }

        if (keyAscii != AsciiKey.StrgA) { ScheduleIncrementalSpellCheck(); }
        EnsureCursorVisible();
    }

    internal void UpdateOrAddMark(string markKey, int first, int last, Color? overrideColor) {
        var end = Math.Min(last, _eTxt.Count - 1);
        foreach (var z in _zones) {
            if (z.Type == markKey) {
                if (z.StartPos == first && z.EndPos == end) { return; }
                z.StartPos = first;
                z.EndPos = end;
                return;
            }
        }
        var renderer = AllRenderers[markKey];
        if (renderer is null) { return; }
        _zones.Add(new ZoneMarkRenderer(renderer, first, end, overrideColor));
    }

    internal bool WordStarts(string word, int position) {
        if (InvokeRequired) {
            return Invoke(new Func<bool>(() => WordStarts(word, position)));
        }
        try {
            return _eTxt.WordMatchesAt(word, position);
        } catch {
            Develop.AbortAppIfStackOverflow();
            return WordStarts(word, position);
        }
    }

    /// <summary>
    /// Liefert die Canvas-Grenze, die ZoomPad für die Slider-Berechnung verwendet.
    /// Beim Verhalten SteuerelementVerhalten.Steuerelement_Anpassen
    /// wächst das Control statt zu scrollen - dort wird eine leere Grenze geliefert.
    /// In allen anderen Fällen entspricht die Grenze der zuletzt gemessenen
    /// Textgröße (Canvas-Koordinaten).
    /// </summary>
    protected override RectangleF CalculateCanvasMaxBounds() {
        if (IsDisposed) { return RectangleF.Empty; }
        if (Verhalten == SteuerelementVerhalten.Steuerelement_Anpassen) { return RectangleF.Empty; }
        if (_lastCanvasSize.IsEmpty) { return RectangleF.Empty; }

        // Minimale rechte Reserve (2 * PaddingSmal): Ohne sie endet der
        // OffsetX-Clamp (SliderX.Maximum) exakt am Textende und würde den
        // letzten Scroll-Schritt abschneiden - der Cursor (steht rechts NEBEN
        // dem letzten Zeichen, Textzeichnung bei +Padding) bliebe außen.
        var reserve = Skin.PaddingSmal * 2 / Zoom;
        return new RectangleF(0, 0, _lastCanvasSize.Width + reserve, _lastCanvasSize.Height);
    }

    protected override void Dispose(bool disposing) {
        if (IsDisposed) { return; }

        if (disposing) {
            EnterKey = null;
            EscKey = null;
            NavigateToNext = null;
            TabKey = null;
            _blinker?.Dispose();
            _blinker = null;
            _eTxt.Dispose();
            _zones.Clear();
            components?.Dispose();
        }

        base.Dispose(disposing);
    }

    protected override void DrawControl(Graphics gr, States state) {
        if (IsDisposed) { return; }
        base.DrawControl(gr, state);

        var controlArea = AvailableControlPaintArea;
        var effectWidth = controlArea.Width;

        _eTxt.PropertyChanged -= _eTxt_PropertyChanged;
        switch (Verhalten) {
            case SteuerelementVerhalten.Scrollen_mit_Textumbruch:
                // Umbruchbreite in Canvas-Koordinaten angeben. Da der Text später mit
                // Zoom gezeichnet wird, muss die Breite durch Zoom geteilt werden,
                // damit der Umbruch bei jedem Zoom-Faktor exakt in die sichtbare Breite passt.
                //
                // Basis ist die Slider-bereinigte effectWidth, damit Zeilen nicht hinter
                // dem vertikalen Scrollbalken liegen. Math.Max(1, ...) verhindert bei sehr
                // schmalen TextBoxen das Zusammenfallen auf eine Zeile (Umbruchbreite ≤ 0
                // bedeutet in ComputeSubLayout "kein Umbruch") und damit das Flackern des
                // Sliders. Überschießende Einzelzeichen schneidet AreaControl ab.
                _eTxt.TextDimensions = new Size(Math.Max(1, (int)((effectWidth - (Skin.PaddingSmal * 2)) / Zoom)), -1);
                _eTxt.AreaControl = new Rectangle(0, 0, effectWidth, controlArea.Height);
                break;

            case SteuerelementVerhalten.Scrollen_ohne_Textumbruch:
            case SteuerelementVerhalten.Text_Abschneiden:
                _eTxt.TextDimensions = Size.Empty;
                _eTxt.AreaControl = new Rectangle(0, 0, effectWidth, controlArea.Height);
                break;

            case SteuerelementVerhalten.Steuerelement_Anpassen:
                _eTxt.TextDimensions = Size.Empty;
                _eTxt.AreaControl = new Rectangle(0, 0, Width, Height);
                var targetWidth = this is ComboBox
                    ? Math.Max(_eTxt.WidthControl + (Skin.PaddingSmal * 3) + 20, Width)
                    : Math.Max(_eTxt.WidthControl + (Skin.PaddingSmal * 3), Width);
                var targetHeight = Math.Max(_eTxt.HeightControl + (Skin.PaddingSmal * 2), Height);
                if (targetWidth != Width || targetHeight != Height) {
                    Width = targetWidth;
                    Height = targetHeight;
                }
                break;

            default:
                Develop.DebugPrint(Verhalten);
                break;
        }
        _eTxt.PropertyChanged += _eTxt_PropertyChanged;

        // Gemessene Textgröße cachen und SliderX-Grenzen auffrischen,
        // damit EnsureCursorVisible im selben Draw-Zyklus korrekt clampt.
        RefreshCanvasBounds();
        EnsureCursorVisible();

        var drawOffsetX = OffsetX + Skin.PaddingSmal;
        var drawOffsetY = OffsetY + Skin.PaddingSmal;

        _eTxt.UpdateBaseFont(Skin.GetBlueFont(Design, state));
        Skin.Draw_Back(gr, Design, state, DisplayRectangle, this, true);
        SetupSelectionZone();
        DrawMarkings(gr, Zoom, drawOffsetX, drawOffsetY, true);
        _eTxt.Draw(gr, Zoom, drawOffsetX, drawOffsetY);
        DrawMarkings(gr, Zoom, drawOffsetX, drawOffsetY, false);

        if (!string.IsNullOrEmpty(Suffix)) {
            var r = new Rectangle((int)(_eTxt.WidthControl * Zoom) + drawOffsetX, drawOffsetY, 1000, 1000);
            if (_eTxt.Count > 0) {
                r.X += 2;
                Skin.Draw_FormatedText(gr, Suffix, null, Alignment.Top_Left, r, Design, States.Standard_Disabled, this, false, false);
            } else {
                Skin.Draw_FormatedText(gr, $"[in {Suffix}]", null, Alignment.Top_Left, r, Design, States.Standard_Disabled, this, false, true);
            }
        }

        Cursor_Show(gr, drawOffsetX, drawOffsetY);
        Skin.Draw_Border(gr, Design, state, DisplayRectangle);
        if (_mustCheck && !IsSpellChecking && Dictionary.DictionaryRunning(!DesignMode) && SpellChecker is { CancellationPending: false, IsBusy: false }) { SpellChecker.RunWorkerAsync(); }
    }

    protected override bool IsInputKey(System.Windows.Forms.Keys keyData) {
        // Ganz wichtig diese Routine!
        // Wenn diese NICHT ist, geht der Fokus weg, sobald der cursor gedrückt wird.
        // http://technet.microsoft.com/de-de/subscriptions/control.isinputkey%28v=vs.100%29

        if (keyData is System.Windows.Forms.Keys.Up
                    or System.Windows.Forms.Keys.Down
                    or System.Windows.Forms.Keys.Left
                    or System.Windows.Forms.Keys.Right) { return true; }
        return base.IsInputKey(keyData);
    }

    protected override void OnDoubleClick(System.EventArgs e) {
        if (IsDisposed) { return; }
        base.OnDoubleClick(e);

        Selection_WortMarkieren(_markStart);

        _lastUserActionForSpellChecking = DateTime.UtcNow;
        _doubleClicked = true;
        Invalidate();
    }

    protected override void OnEnabledChanged(System.EventArgs e) {
        if (IsDisposed) { return; }
        base.OnEnabledChanged(e);
        RaiseEventIfTextChanged(true);
        _markStart = -1;
        _markEnd = -1;
    }

    protected override void OnGotFocus(System.EventArgs e) {
        if (IsDisposed) { return; }
        base.OnGotFocus(e);
        if (!Enabled) { return; }

        if (!FloatingForm.IsShowing(this)) {
            _markStart = _eTxt.Count;
            _markEnd = -1;

            if (!MultiLine && (!ContainsMouse || !MousePressing)) { MarkAll(); }
            _lastUserActionForSpellChecking = DateTime.UtcNow.AddSeconds(-30);
        }
        _blinkerEnabled = true;
        _blinker?.Change(500, 500);
    }

    protected override void OnKeyDown(System.Windows.Forms.KeyEventArgs e) {
        if (IsDisposed) { return; }
        base.OnKeyDown(e);
        _blinkCount = 0;

        if (!Enabled || MousePressing) { return; }
        _lastUserActionForSpellChecking = DateTime.UtcNow;

        switch (e.KeyCode) {
            case System.Windows.Forms.Keys.Left:
                if (_markStart == 0 && _markEnd < 0) {
                    _cursorVisible = true;
                    Invalidate();
                    OnNavigateToNext(NavigationDirection.Previous);
                    e.Handled = true;
                    return;
                }
                Cursor_Richtung(-1, 0);
                break;

            case System.Windows.Forms.Keys.Right:
                if (_markStart >= _eTxt.Count && _markEnd < 0) {
                    _cursorVisible = true;
                    Invalidate();
                    OnNavigateToNext(NavigationDirection.Next);
                    e.Handled = true;
                    return;
                }
                Cursor_Richtung(1, 0);
                break;

            case System.Windows.Forms.Keys.Down:
                Cursor_Richtung(0, 1);
                break;

            case System.Windows.Forms.Keys.Up:
                Cursor_Richtung(0, -1);
                break;

            case System.Windows.Forms.Keys.Delete:
                ProcessKey(AsciiKey.DEL);
                break;
        }

        _cursorVisible = true;
        Invalidate();
    }

    protected override void OnKeyPress(System.Windows.Forms.KeyPressEventArgs e) {
        if (IsDisposed) { return; }
        _blinkCount = 0;
        base.OnKeyPress(e);
        _lastUserActionForSpellChecking = DateTime.UtcNow;
        if (!Enabled) {
            if (e.KeyChar != (int)AsciiKey.StrgX) { e.KeyChar = (char)AsciiKey.StrgC; }
            if (e.KeyChar != (int)AsciiKey.StrgC) { return; }
        }
        switch ((AsciiKey)e.KeyChar) {
            case AsciiKey.ENTER:
                ProcessKey((AsciiKey)e.KeyChar);
                OnEnterKey();
                e.Handled = true;
                return;

            case AsciiKey.ESC:
                OnEscKey();
                e.Handled = true;
                return;

            case AsciiKey.TAB:
                OnTabKey();
                OnNavigateToNext(ModifierKeys.HasFlag(System.Windows.Forms.Keys.Shift) ? NavigationDirection.Previous : NavigationDirection.Next);
                e.Handled = true;
                return;

            default:
                ProcessKey((AsciiKey)e.KeyChar);
                break;
        }
        e.Handled = true;
        Invalidate();
        if (IsDisposed) { return; }
        RaiseEventIfTextChanged(false);
    }

    protected override void OnLostFocus(System.EventArgs e) {
        if (IsDisposed) { return; }

        RaiseEventIfTextChanged(true);
        base.OnLostFocus(e);
        _lastUserActionForSpellChecking = DateTime.UtcNow.AddSeconds(-30);
        if (!FloatingForm.IsShowing(this)) { _markStart = -1; _markEnd = -1; }
        _blinkerEnabled = false;
        _blinker?.Change(System.Threading.Timeout.Infinite, System.Threading.Timeout.Infinite);
        _cursorVisible = false;
        Invalidate(); // Muss sein, weil evtl. der Cursor stehen bleibt
    }

    protected override void OnMouseDown(CanvasMouseEventArgs e) {
        if (IsDisposed) { return; }
        base.OnMouseDown(e);
        _lastUserActionForSpellChecking = DateTime.UtcNow;
        if (!Enabled || e.Button == System.Windows.Forms.MouseButtons.Right) { return; }
        _cursorVisible = true;
        _doubleClicked = false;
        _markStart = Cursor_PosAt(e.ControlX, e.ControlY);
        _markEnd = -1;
        Selection_Repair(false);
        Invalidate();
    }

    protected override void OnMouseMove(CanvasMouseEventArgs e) {
        if (IsDisposed) { return; }
        base.OnMouseMove(e);
        if (e.Button != System.Windows.Forms.MouseButtons.Left || !Enabled) { return; }
        _lastUserActionForSpellChecking = DateTime.UtcNow;
        _markEnd = Cursor_PosAt(e.ControlX, e.ControlY);
        Selection_Repair(false);
        Invalidate();
    }

    protected override void OnMouseUp(CanvasMouseEventArgs e) {
        if (IsDisposed) { return; }
        base.OnMouseUp(e);
        _lastUserActionForSpellChecking = DateTime.UtcNow;
        if (Enabled) {
            if (!_doubleClicked) {
                if (e.Button == System.Windows.Forms.MouseButtons.Right) {
                    var tags = new List<string>();

                    if (_markEnd < 0) {
                        var cp = Cursor_PosAt(e.ControlX, e.ControlY);
                        var ws = _eTxt.WordStart(cp);
                        tags.TagSet("MarkStart", cp.ToString1());
                        tags.TagSet("MarkEnd", "-1");
                        tags.TagSet("Word", _eTxt.Word(ws));
                    } else {
                        tags.TagSet("MarkStart", _markStart.ToString1());
                        tags.TagSet("MarkEnd", _markEnd.ToString1());
                        tags.TagSet("Word", _eTxt.Word(_markStart));
                    }

                    ((IContextMenu)this).ContextMenuShow(tags);
                } else if (e.Button == System.Windows.Forms.MouseButtons.Left) {
                    _markEnd = Cursor_PosAt(e.ControlX, e.ControlY);
                    Selection_Repair(true);
                }
            }
            _doubleClicked = false;
        } else {
            _markStart = -1;
            _markEnd = -1;
        }
        Invalidate();
    }

    protected override void OnVisibleChanged(System.EventArgs e) {
        if (IsDisposed) { return; }
        RaiseEventIfTextChanged(true);
        base.OnVisibleChanged(e);
    }

    private void _eTxt_PropertyChanged(object? sender, PropertyChangedEventArgs e) => Invalidate();

    private void AbortSpellChecking() {
        if (SpellChecker.IsBusy) { SpellChecker.CancelAsync(); }
    }

    private void Blinker_Tick() {
        if (Ending) { return; }
        if (IsDisposed) { return; }
        if (_blinkCount < _raiseChangeDelay + 1 && _raiseChangeDelay > 0) {
            _blinkCount++;
            RaiseEventIfTextChanged(false);
        }

        if (!Focused || !Enabled) { return; }

        if (_markStart > -1 && _markEnd == -1) {
            _cursorVisible = !_cursorVisible;
            Invalidate();
        } else if (_cursorVisible) {
            _cursorVisible = false;
            Invalidate();
        }
    }

    private int Char_DelBereich(int von, int bis, bool raiseEvent) {
        _cursorVisible = true;
        if (von < 0 && bis <= 0) { return 0; }
        if (von < 0 || bis < 0 || von == bis) { return von; }

        var countBefore = _eTxt.Count;
        var actualFirst = _eTxt.Delete(von, bis - 1);
        var deletedCount = countBefore - _eTxt.Count;
        if (deletedCount > 0) { ShiftZones(actualFirst + deletedCount, -deletedCount); }

        if (raiseEvent) {
            RaiseEventIfTextChanged(false);
            Invalidate();
        }

        return actualFirst;
    }

    private void Clipboard_Copy(int markStart, int markEnd) {
        if (markStart < 0 || markEnd < 0) { return; }
        _markStart = markStart;
        _markEnd = markEnd;
        Selection_Repair(true);

        var html = _eTxt.BuildHtmlText(_markStart, _markEnd - 1);

        var dataObject = new System.Windows.Forms.DataObject();
        dataObject.SetData(ExtCharFormat, html);
        dataObject.SetText(_eTxt.BuildPlainText(_markStart, _markEnd - 1));
        System.Windows.Forms.Clipboard.SetDataObject(dataObject, true);
    }

    /// <summary>
    /// Ermittelt alle Regel-Treffer im sichtbaren Text. Die Positionen beziehen sich
    /// auf die Zeichenliste ohne OpticalReplaceChar und geben die Einfügeposition
    /// direkt hinter dem Treffer an. Überlappende Treffer werden verworfen,
    /// die zuerst passende Regel gewinnt.
    /// </summary>
    private List<(int Pos, string Text)> ComputeOpticalReplacePositions() {
        List<(int Pos, string Text)> result = [];
        if (_opticalRules is not { Count: > 0 }) { return result; }

        var sb = new System.Text.StringBuilder(_eTxt.Count);
        var offsetToCharPos = new List<int>(_eTxt.Count);
        var cleanedPos = 0;
        for (var i = 0; i < _eTxt.Count; i++) {
            if (_eTxt[i] is OpticalReplaceChar) { continue; }
            var pt = _eTxt[i].PlainText();
            for (var z = 0; z < pt.Length; z++) { offsetToCharPos.Add(cleanedPos); }
            sb.Append(pt);
            cleanedPos++;
        }

        if (sb.Length == 0) { return result; }
        var text = sb.ToString();

        // Bereits belegte Bereiche merken, damit sich kürzere Regeln nicht in
        // längere Treffer hineinhängen (z. B. "Forschung #1" in "Forschung #101").
        var belegt = new bool[text.Length];

        foreach (var (search, replace) in _opticalRules) {
            var cap = 0;
            while (true) {
                var fo = text.IndexOf(search, cap, StringComparison.Ordinal);
                if (fo < 0) { break; }
                var bis = fo + search.Length;
                cap = bis;

                var frei = true;
                for (var p = fo; p < bis; p++) {
                    if (belegt[p]) {
                        frei = false;
                        break;
                    }
                }
                if (!frei) { continue; }

                for (var p = fo; p < bis; p++) { belegt[p] = true; }
                result.Add((offsetToCharPos[bis - 1] + 1, replace));
            }
        }

        result.Sort();
        return result;
    }

    private void Contextmenu_Bold(object? sender, ContextMenuEventArgs e) {
        var (markStart, markEnd, _) = GetContextData(e.HotItem);
        if (markStart < 0 || markEnd < 0) { return; }

        _markStart = markStart;
        _markEnd = markEnd;
        Selection_Repair(true);
        _eTxt.ChangeStructuralTag(_markStart, _markEnd - 1, "strong");
        Invalidate();
        RaiseEventIfTextChanged(false);
    }

    private void Contextmenu_Caption(object? sender, ContextMenuEventArgs e) {
        var (markStart, markEnd, _) = GetContextData(e.HotItem);
        if (markStart < 0 || markEnd < 0) { return; }

        Selection_Repair(true);
        _eTxt.ChangeStructuralTag(markStart, markEnd - 1, "h1");
        Invalidate();
        RaiseEventIfTextChanged(false);
    }

    private void Contextmenu_Copy(object? sender, ContextMenuEventArgs e) {
        var (markStart, markEnd, _) = GetContextData(e.HotItem);
        Clipboard_Copy(markStart, markEnd);
    }

    private void Contextmenu_Cut(object? sender, ContextMenuEventArgs e) {
        var (markStart, markEnd, _) = GetContextData(e.HotItem);
        Clipboard_Copy(markStart, markEnd);
        if (!Enabled) { return; }

        _markStart = Char_DelBereich(markStart, markEnd, true);
        _markEnd = -1;
    }

    private void Contextmenu_NoCaption(object? sender, ContextMenuEventArgs e) {
        var (markStart, markEnd, _) = GetContextData(e.HotItem);
        if (markStart < 0 || markEnd < 0) { return; }

        _markStart = markStart;
        _markEnd = markEnd;
        Selection_Repair(true);
        _eTxt.ChangeStructuralTag(_markStart, _markEnd - 1, null);
        Invalidate();
        RaiseEventIfTextChanged(false);
    }

    private void Contextmenu_Paste(object? sender, ContextMenuEventArgs e) {
        var (markStart, markEnd, _) = GetContextData(e.HotItem);
        _markStart = Char_DelBereich(markStart, markEnd, false);
        _markEnd = -1;
        _markStart = InsertClipboard(_markStart);
    }

    private void Contextmenu_Sonderzeichen(object? sender, ContextMenuEventArgs e) {
        var (markStart, markEnd, _) = GetContextData(e.HotItem);
        List<ListItem> i = [
            ItemOf("Kugel", "sphere", QuickImage.Get(ImageCode.Kugel, 20)),
            ItemOf("Warnung", "Warnung", QuickImage.Get(ImageCode.Warnung, 20)),
            ItemOf("Information", "Information", QuickImage.Get(ImageCode.Information, 20)),
            ItemOf("Kritisch", "Kritisch", QuickImage.Get(ImageCode.Kritisch, 20)),
            ItemOf("Frage", "Frage", QuickImage.Get(ImageCode.Frage, 20))
        ];

        foreach (var s in QuickImage.UserSymbols()) {
            i.Add(ItemOf(s, s, QuickImage.Get(s, 20)));
        }

        var r = InputBoxListBoxStyle.Show("Wählen sie:", i, CheckBehavior.SingleSelection, null, AddType.None);
        if (r is not { Count: 1 }) { return; }

        _markStart = Char_DelBereich(markStart, markEnd, false);
        _markStart = Insert(_markStart, new IconChar(_eTxt, _markStart, QuickImage.Get(r[0].KeyName)), true);
    }

    /// <summary>
    /// Sucht den aktuellen Buchstaben, der unter den angegeben Control-Koordinaten liegt.
    /// Wird auf die hintere Hälfte eines Zeichens gewählt, wird der nächste Buchstabe angegeben.
    /// </summary>
    /// <remarks>Control-Koordinaten werden intern auf Canvas-Koordinaten umgerechnet.</remarks>
    private int Cursor_PosAt(int controlX, int controlY) {
        var canvasX = Math.Clamp((controlX - OffsetX - Skin.PaddingSmal) / Zoom, 0f, _eTxt.WidthControl);
        var canvasY = Math.Clamp((controlY - OffsetY - Skin.PaddingSmal) / Zoom, 0f, _eTxt.HeightControl);

        var c = Math.Max(0, _eTxt.Char_Search((int)canvasX, (int)canvasY));

        if (c < _eTxt.Count && canvasY > _eTxt[c].PosCanvas.Y + _eTxt[c].SizeCanvas.Height) {
            while (c < _eTxt.Count && _eTxt[c].PosCanvas.Y + _eTxt[c].SizeCanvas.Height <= canvasY) { c++; }
            return c;
        }

        return c < _eTxt.Count && canvasX > _eTxt[c].PosCanvas.X + (_eTxt[c].SizeCanvas.Width / 2.0) ? c + 1 : c;
    }

    private void Cursor_Richtung(short x, short y) {
        if (x != 0) {
            if (_markStart > -1 && _markEnd > -1) {
                _markStart = x == -1 ? Math.Min(_markEnd, _markStart) : Math.Max(_markEnd, _markStart) + 1;
            } else if (_markStart > -1) {
                if (x == -1 && _markStart > 0)
                    _markStart--;
                if (x == 1 && _markStart < _eTxt.Count)
                    _markStart++;
            } else {
                _markStart = 0;
            }
        }

        if (y != 0) {
            var ri = _eTxt.CursorCanvasPosX(Math.Max(0, _markStart));
            var posY = (int)(ri.Top + (ri.Height / 2f) + (y > 0 ? _eTxt[Math.Min(_markStart, _eTxt.Count - 1)].SizeCanvas.Height : -_eTxt[Math.Max(0, _markStart - 1)].SizeCanvas.Height));
            var controlX = (int)(ri.Left * Zoom) + OffsetX + Skin.PaddingSmal;
            var controlY = (int)(posY * Zoom) + OffsetY + Skin.PaddingSmal;
            _markStart = _markStart >= _eTxt.Count && y < 0
                ? (_eTxt.Count > 0 ? Cursor_PosAt(controlX, controlY) : 0)
                : Cursor_PosAt(controlX, controlY);
        }

        _markStart = Math.Max(0, _markStart);
        _markEnd = -1;
        _cursorVisible = true;
        EnsureCursorVisible();
    }

    private void Cursor_Show(Graphics gr, int offsetX, int offsetY) {
        if (!_cursorVisible || _markStart < 0 || _markEnd > -1) { return; }
        var r = _eTxt.CursorCanvasPosX(_markStart);
        using var pen = new Pen(Color.Black);
        var x = (r.Left * Zoom) + offsetX;
        var y1 = (r.Top * Zoom) + offsetY;
        var y2 = (r.Bottom * Zoom) + offsetY;
        gr.DrawLine(pen, x, y1, x, y2);
    }

    private void DrawMarkings(Graphics gr, float zoom, int offsetX, int offsetY, bool beforeText) {
        if (_zones.Count == 0) { return; }

        var sorted = _zones.Where(z => z.BeforeText == beforeText).OrderBy(z => z.Priority).ThenBy(z => z.StartPos).ToList();
        foreach (var zone in sorted) {
            zone.Render(_eTxt, gr, zoom, offsetX, offsetY);
        }
    }

    /// <summary>
    /// Passt den horizontalen Scroll-Offset so an, dass der Cursor im sichtbaren
    /// Bereich bleibt. Nur im Singleline-Modus ohne Textumbruch aktiv.
    /// Wird direkt bei Cursor-Änderungen (Tippen, Pfeiltasten) aufgerufen,
    /// nicht erst im Draw-Zyklus - WinForms koalesziert Paints, sonst
    /// rutscht der Text erst nach, wenn der Cursor längst außen ist.
    /// </summary>
    private void EnsureCursorVisible() {
        if (IsDisposed) { return; }

        // Nur im Singleline-Modus ohne Textumbruch wird horizontal gescrollt
        if (MultiLine || Verhalten != SteuerelementVerhalten.Scrollen_ohne_Textumbruch) {
            if (OffsetX != 0) { OffsetX = 0; }
            return;
        }

        if (_markStart < 0) { return; }

        RefreshCanvasBounds();

        var controlArea = AvailableControlPaintArea;
        var padding = Skin.PaddingSmal;
        var innerWidth = controlArea.Width - (padding * 2);
        var textWidthControl = _eTxt.WidthControl * Zoom;

        // Wenn der Text vollständig in das Control passt, kein Scrollen nötig
        if (textWidthControl <= innerWidth) {
            if (OffsetX != 0) { OffsetX = 0; }
            return;
        }

        // Cursor-X in Control-Koordinaten (absolut)
        var cursorRect = _eTxt.CursorCanvasPosX(_markStart);
        var cursorXControl = (cursorRect.Left * Zoom) + OffsetX + padding;

        // Minimal-Scrolling: Der Text rutscht nur so weit, bis der Cursor
        // knapp innen am Rand steht. Kein Vorlauf/Margin - sonst springt
        // der Text sichtbar um mehrere Pixel nach.
        var visibleLeft = (float)padding;
        var visibleRight = controlArea.Width - padding;

        var newOffset = OffsetX;
        if (cursorXControl < visibleLeft) {
            // Cursor hinter dem linken Rand - minimal nach rechts scrollen
            newOffset += (int)Math.Ceiling(visibleLeft - cursorXControl);
        } else if (cursorXControl > visibleRight) {
            // Cursor hinter dem rechten Rand - minimal nach links scrollen
            newOffset -= (int)Math.Ceiling(cursorXControl - visibleRight);
        }

        // Begrenzungen übernimmt der OffsetX-Setter (via SliderX-Min/Max in UpdateSliderBounds)
        if (newOffset != OffsetX) { OffsetX = newOffset; }
    }

    /// <summary>
    /// Wenn das Format, die Maxlänge oder Multiline sich geändert haben,
    /// wird für das dementsprechende Format die Verbote/Erlaubnisse gesetzt.
    /// z.B. wird beim Format Datum die Maxlänge auf 10 gesetzt und nur noch Ziffern und Punkt erlaubt.
    /// </summary>
    /// <remarks></remarks>
    private void GenerateEtxt(bool resetCoords) {
        if (IsDisposed) { return; }
        if (InvokeRequired) {
            Invoke(new Action(() => GenerateEtxt(resetCoords)));
            return;
        }

        if (resetCoords) {
            // Slider und Offset zurücksetzen; ZoomPad kümmert sich um die Slider-Logik.
            OffsetX = 0;
            OffsetY = 0;
            _eTxt.AreaControl = new Rectangle(0, 0, -1, -1);
            _eTxt.TextDimensions = Size.Empty;
            _lastCanvasSize = Size.Empty;
            Invalidate_MaxBounds();
        }
    }

    private int Insert(int pos, char c, bool raiseEvent) => c < 13 ? pos : Insert(pos, new AsciiChar(_eTxt, pos, c), raiseEvent);

    private int Insert(int pos, Chars.Char chr, bool raiseEvent) {
        if (MaxTextLength > 0 && _eTxt.TextLength >= MaxTextLength) {
            ShowMaxLengthInfo();
            return pos;
        }

        if (MaxTextLineLength > 0 && !chr.IsLineBreak() && _eTxt.TextLengthOfLine(pos) >= MaxTextLineLength) {
            ShowMaxLineLengthInfo();
            return pos;
        }

        if (_eTxt.Insert(pos, chr)) {
            ShiftZones(pos, 1);
            if (raiseEvent)
                RaiseEventIfTextChanged(false);
            return pos + 1;
        }
        if (raiseEvent)
            RaiseEventIfTextChanged(false);
        return pos;
    }

    private int InsertClipboard(int pos) {
        if (TextFormatingAllowed) {
            if (System.Windows.Forms.Clipboard.ContainsData(ExtCharFormat)) {
                if (System.Windows.Forms.Clipboard.GetData(ExtCharFormat) is string sd && !string.IsNullOrEmpty(sd)) {
                    var parsedChars = _eTxt.ParseHtmlToChars(sd);
                    foreach (var extChar in parsedChars) {
                        pos = Insert(pos, extChar, false);
                    }
                    RaiseEventIfTextChanged(false);
                    return pos;
                }
            }
        }

        if (System.Windows.Forms.Clipboard.ContainsText()) {
            return Insert(pos, System.Windows.Forms.Clipboard.GetText());
        }

        RaiseEventIfTextChanged(false);
        Invalidate();

        return pos;
    }

    private void MarkAll() {
        if (_eTxt.Count > 0) {
            _markStart = 0;
            _markEnd = _eTxt.Count;
            _cursorVisible = false;
        } else {
            _markStart = 0;
            _markEnd = -1;
        }
    }

    private void OnEnterKey() => EnterKey?.Invoke(this, System.EventArgs.Empty);

    private void OnEscKey() => EscKey?.Invoke(this, System.EventArgs.Empty);

    private void OnNavigateToNext(NavigationDirection direction) => NavigateToNext?.Invoke(this, new NavigationDirectionEventArgs(direction));

    private void OnTabKey() => TabKey?.Invoke(this, System.EventArgs.Empty);

    private void RaiseEventIfTextChanged(bool doChangeNow) {
        if (IsDisposed) { return; }
        UpdateOpticalReplaceChars();

        var newtext = Text;
        if (newtext == _lastCheckedText) {
            _blinkCount = 0;
            return;
        }

        if (doChangeNow || !_blinkerEnabled || _blinkCount >= _raiseChangeDelay) {
            _lastCheckedText = newtext;
            _blinkCount = 0;
            OnTextChanged(System.EventArgs.Empty);
        }
    }

    /// <summary>
    /// Misst die aktuelle Textgröße neu und aktualisiert die Slider-Grenzen,
    /// damit OffsetX-Änderungen nicht an veralteten Canvas-Grenzen clampen.
    /// </summary>
    private void RefreshCanvasBounds() {
        var measured = new Size(_eTxt.WidthControl, _eTxt.HeightControl);
        if (measured == _lastCanvasSize) { return; }
        _lastCanvasSize = measured;
        Invalidate_MaxBounds();
        UpdateSliderBounds();
    }

    private void ScheduleIncrementalSpellCheck() {
        if (!SpellCheckingEnabled || IsDisposed || _eTxt.Count == 0 || SpellChecker.IsBusy) { return; }

        var pos = Math.Clamp(_markStart, 0, _eTxt.Count - 1);
        var woStart = _eTxt.WordStart(pos);
        if (woStart < 0) { return; }
        var woEnd = _eTxt.WordEnd(pos);
        if (woEnd < 0) { return; }
        var word = _eTxt.Word(pos);
        if (string.IsNullOrEmpty(word)) { return; }

        var startPos = woStart;
        var endPos = woEnd - 1;
        var vocab = CustomVocabulary;

        System.Threading.ThreadPool.QueueUserWorkItem(_ => {
            try {
                if (IsDisposed) { return; }
                var isOk = Dictionary.IsWordOk(word, vocab);
                try { BeginInvoke(new Action(() => UpdateRingelchenZone(startPos, endPos, word, !isOk))); } catch { /* disposed */ }
            } catch { /* ignore */ }
        });
    }

    private void Selection_Repair(bool swapThem) {
        if (_markStart < 0 && _markEnd < 0) { return; }

        _markStart = Math.Clamp(_markStart, 0, _eTxt.Count);
        _markEnd = Math.Clamp(_markEnd, -1, _eTxt.Count);

        if (_markStart == _markEnd) { _markEnd = -1; }

        if (swapThem && _markStart > _markEnd && _markEnd > -1) {
            Swap(ref _markStart, ref _markEnd);
        }
    }

    private void Selection_WortMarkieren(int pos) {
        if (_eTxt.Count == 0) {
            _markStart = -1;
            _markEnd = -1;
            return;
        }
        _markStart = _eTxt.WordStart(pos);
        _markEnd = _eTxt.WordEnd(pos);
        Selection_Repair(true);
    }

    private void SetupSelectionZone() {
        Selection_Repair(false);
        if (_markEnd < 0) {
            Unmark(SelectionMarkRenderer.Type);
            return;
        }

        var mas = Math.Min(_markStart, _markEnd);
        var mae = Math.Max(_markStart, _markEnd);
        if (mas == mae) {
            Unmark(SelectionMarkRenderer.Type);
            return;
        }

        var overrideFont = Skin.GetBlueFont(Design, States.Checked);
        UpdateOrAddMark(SelectionMarkRenderer.Type, mas, mae - 1, overrideFont.ColorMain);
    }

    private void ShiftZones(int position, int delta) {
        foreach (var z in _zones) {
            if (z.StartPos >= position) { z.StartPos += delta; }
            if (z.EndPos >= position) { z.EndPos += delta; }
        }
        if (delta < 0) {
            _zones.RemoveAll(z => z.EndPos < 0 || z.EndPos < z.StartPos);
        }
    }



    /// <summary>
    /// Zeigt eine Notify, wenn das Textfeld voll ist und kein Zeichen mehr aufgenommen werden kann.
    /// </summary>
    private void ShowMaxLengthInfo() => QuickNote.Show(NoteSymbols.Warning, "Maximal " + MaxTextLength + " Zeichen");

    /// <summary>
    /// Zeigt eine Notify, wenn die aktuelle Zeile voll ist und kein Zeichen mehr aufgenommen werden kann.
    /// </summary>
    private void ShowMaxLineLengthInfo() => QuickNote.Show(NoteSymbols.Warning, "Maximal " + MaxTextLineLength + " Zeichen");

    private void SpellChecker_DoWork(object? sender, DoWorkEventArgs e) {
        try {
            if (IsSpellChecking || (DateTime.UtcNow - _lastUserActionForSpellChecking).TotalSeconds < 2) { return; }

            IsSpellChecking = true;
            if (!SpellCheckingEnabled || !Dictionary.DictionaryRunning(!DesignMode)) { return; }

            var pos = 0;
            var woEnd = -1;
            bool ok;
            do {
                ok = true;
                SpellChecker.ReportProgress(0, "Unmark");
                try {
                    while (true) {
                        if (SpellChecker.CancellationPending) { return; }
                        pos = Math.Max(woEnd + 1, pos + 1);
                        if (pos >= _eTxt.Count) { break; }

                        var woStart = _eTxt.WordStart(pos);
                        if (woStart > -1) {
                            woEnd = _eTxt.WordEnd(pos);
                            var wort = _eTxt.Word(pos);
                            if (!Dictionary.IsWordOk(wort, CustomVocabulary)) {
                                if (SpellChecker.CancellationPending) { return; }
                                SpellChecker.ReportProgress((int)(woEnd / (double)_eTxt.Count * 100), $"Mark;{woStart};{woEnd - 1}");
                            }
                        }
                    }
                } catch { ok = false; }
            } while (!ok);
        } catch { /* Error handling */ }
        SpellChecker.ReportProgress(100, "Done");
    }

    private void SpellChecker_ProgressChanged(object? sender, ProgressChangedEventArgs e) {
        if (SpellChecker.CancellationPending || e.UserState is not string us) { return; }

        var x = us.SplitAndCutBy(";");
        switch (x[0]) {
            case "Unmark":
                Unmark(JigglyRedLineMarkRenderer.Type);
                Invalidate();
                break;

            case "Mark":
                Mark(JigglyRedLineMarkRenderer.Type, IntParse(x[1]), IntParse(x[2]));
                Invalidate();
                break;

            case "Done":
                _mustCheck = false;
                break;
        }
    }

    private void SpellChecker_RunWorkerCompleted(object? sender, RunWorkerCompletedEventArgs e) => IsSpellChecking = false;

    /// <summary>
    /// Gleicht die OpticalReplaceChar mit den aktuellen Regeln und dem Text ab.
    /// Da die Zeichen nichts zum Text beitragen, entsteht keine Änderungsrückkopplung.
    /// </summary>
    private void UpdateOpticalReplaceChars() {
        if (IsDisposed) { return; }

        // Bestehende Vorschauzeichen sammeln (aufsteigend, Positionen ohne OpticalReplaceChar)
        List<(int Pos, string Text)> existing = [];
        var cleanedPos = 0;
        for (var i = 0; i < _eTxt.Count; i++) {
            if (_eTxt[i] is OpticalReplaceChar c) {
                existing.Add((cleanedPos, c.ReplacementText));
                continue;
            }
            cleanedPos++;
        }

        var desired = ComputeOpticalReplacePositions();

        var same = existing.Count == desired.Count;
        for (var i = 0; same && i < existing.Count; i++) {
            same = existing[i].Pos == desired[i].Pos && existing[i].Text == desired[i].Text;
        }
        if (same) { return; }

        _eTxt.RemoveOpticalReplaceChars();
        for (var i = desired.Count - 1; i >= 0; i--) {
            var pos = Math.Min(desired[i].Pos, _eTxt.Count);
            _eTxt.Insert(pos, new OpticalReplaceChar(_eTxt, pos, desired[i].Text));
        }
        Invalidate();
    }

    private void UpdateRingelchenZone(int startPos, int endPos, string expectedWord, bool markAsError) {
        if (IsDisposed || SpellChecker.IsBusy) { return; }
        if (!_eTxt.WordMatchesAt(expectedWord, startPos)) {
            _mustCheck = true;
            return;
        }
        _zones.RemoveAll(z => z.Type == JigglyRedLineMarkRenderer.Type && !(z.EndPos < startPos || z.StartPos > endPos));
        if (markAsError) { Mark(JigglyRedLineMarkRenderer.Type, startPos, endPos); }
        Invalidate();
    }

    #endregion
}
