// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.Designer_Support;
using System.Windows.Forms;
using Orientation = BlueBasics.Enums.Orientation;

namespace BlueControls.Controls;

[Designer(typeof(BasicDesigner))]
[DefaultEvent(nameof(ValueChanged))]
public partial class Slider : GenericControl, IBackgroundNone {

    #region Fields

    private const int ButtonSize = 18;

    private const int DragThreshold = 4;

    private readonly object _lock = new();

    private Design _backStyle;

    private Rectangle _clickArea;

    private bool _isDragging;

    private float? _lastFiredValue;
    private float _maximum = 100;
    private float _minimum;
    private Point _mouseDownPos;
    private Orientation _orientation = Orientation.Waagerecht;

    private Rectangle _slider;

    private Design _sliderStyle;

    private float _value;

    #endregion

    #region Constructors

    public Slider() : base(false, false, true) {
        Name = nameof(Slider);
        IsSelectable = false;
        SetStyle(ControlStyles.ContainerControl, true);
    }

    #endregion

    #region Events

    public event EventHandler? ValueChanged;

    #endregion

    #region Properties

    [DefaultValue(10f)]
    public float LargeChange { get; set; } = 10;

    [DefaultValue(100f)]
    public float Maximum {
        get {
            lock (_lock) {
                return Math.Max(_minimum, _maximum);
            }
        }
        set {
            lock (_lock) {
                if (Math.Abs(_maximum - value) < DefaultTolerance) { return; }
                _maximum = value;
            }

            CheckButtonEnabledState();
            Invalidate();

            lock (_lock) {
                Value = CheckMinMax(_value);
            }
        }
    }

    [DefaultValue(0f)]
    public float Minimum {
        get {
            lock (_lock) {
                return Math.Min(_minimum, _maximum);
            }
        }
        set {
            lock (_lock) {
                if (Math.Abs(_minimum - value) < DefaultTolerance) { return; }
                _minimum = value;
            }

            CheckButtonEnabledState();
            Invalidate();

            lock (_lock) {
                Value = CheckMinMax(_value);
            }
        }
    }

    [DefaultValue(1f)]
    public float MouseChange { get; set; } = 1;

    [DefaultValue(Orientation.Waagerecht)]
    public Orientation Orientation {
        get {
            lock (_lock) {
                return _orientation;
            }
        }
        set {
            if (value == _orientation) { return; }

            lock (_lock) {
                if (value == _orientation) { return; }
                _orientation = value;
            }

            GenerateButtons();
        }
    }

    [DefaultValue(1f)]
    public float SmallChange { get; set; } = 1;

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

    [DefaultValue(0f)]
    public float Value {
        get {
            lock (_lock) {
                return _value;
            }
        }
        set {
            lock (_lock) {
                value = CheckMinMax(value);
                // Beim ersten Setzen noch kein Ereignis auslösen.
                if (_lastFiredValue is null) {
                    _lastFiredValue = value;
                    return;
                }
                if (Math.Abs(_value - value) < DefaultTolerance) { return; }
                _value = value;
                _lastFiredValue = _value;
            }

            Invalidate();
            CheckButtonEnabledState();
            OnValueChanged();
        }
    }

    #endregion

    #region Methods

    protected override void DrawControl(Graphics gr, States state) {
        if (IsDisposed || But1 is null) { return; }
        base.DrawControl(gr, state);

        var stateBack = state;
        var stateSlider = state;

        Rectangle clickArea;
        bool sliderContainsMouse;
        float value, minimum, maximum;
        Orientation orientation;

        lock (_lock) {
            clickArea = _clickArea;
            value = _value;
            minimum = Minimum;
            maximum = Maximum;
            orientation = _orientation;
        }

        var proz = maximum - minimum > 0 ? (value - minimum) / (maximum - minimum) : 0;
        lock (_lock) {
            if (maximum - minimum > 0) {
                _slider = orientation == Orientation.Waagerecht
                ? new Rectangle((int)(clickArea.Left + (proz * (clickArea.Width - But1.Width))), 0, But1.Width, But1.Height)
                : new Rectangle(0, (int)(clickArea.Top + (proz * (clickArea.Height - But1.Height))), But1.Width, But1.Height);
                sliderContainsMouse = _slider.Contains(MousePos());
            } else {
                _slider = new Rectangle();
                sliderContainsMouse = false;
            }
        }

        if (state.HasFlag(States.Standard_MouseOver)) {
            if (sliderContainsMouse) {
                stateBack ^= States.Standard_MouseOver;
            } else {
                stateSlider ^= States.Standard_MouseOver;
            }
        }

        if (state.HasFlag(States.Standard_MousePressed)) {
            if (sliderContainsMouse) {
                stateBack ^= States.Standard_MousePressed;
            } else {
                stateSlider ^= States.Standard_MousePressed;
            }
        }

        Skin.Draw_Back(gr, _backStyle, stateBack, clickArea, this, true);
        Skin.Draw_Border(gr, _backStyle, stateBack, clickArea);

        if (maximum - minimum <= 0) { return; }

        Skin.Draw_Back(gr, _sliderStyle, stateSlider, _slider, this, false);
        Skin.Draw_Border(gr, _sliderStyle, stateSlider, _slider);
    }

    protected override void OnEnabledChanged(System.EventArgs e) {
        base.OnEnabledChanged(e);
        CheckButtonEnabledState();
    }

    protected override void OnHandleCreated(System.EventArgs e) {
        // Verdeckte Scrollleisten benötigen keine Pfeiltasten.
        if (But1 is null) {
            InitializeComponent();
            GenerateButtons();
            CheckButtonEnabledState();
        }
        base.OnHandleCreated(e);
    }

    protected override void OnMouseDown(MouseEventArgs e) {
        base.OnMouseDown(e);

        if (!Enabled) { return; }

        _mouseDownPos = e.Location;
        _isDragging = false;

        Invalidate();
    }

    protected override void OnMouseEnter(System.EventArgs e) {
        base.OnMouseEnter(e);

        if (!Enabled) { return; }
        Invalidate();
    }

    protected override void OnMouseLeave(System.EventArgs e) {
        base.OnMouseLeave(e);

        if (!Enabled) { return; }

        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e) {
        base.OnMouseMove(e);

        if (!Enabled) { return; }

        if (e.Button != MouseButtons.Left) { return; }

        // Erst ab einer kleinen Bewegungsschwelle als Drag werten — verhindert,
        // dass ein normaler Klick (mit minimaler Mausbewegung) sofort den
        // Thumb verschiebt und danach OnMouseUp noch einen LargeChange-Sprung macht.
        if (!_isDragging) {
            if (Math.Abs(e.X - _mouseDownPos.X) < DragThreshold &&
                Math.Abs(e.Y - _mouseDownPos.Y) < DragThreshold) { return; }

            _isDragging = true;
        }

        DoMouseAction(e, true);
    }

    protected override void OnMouseUp(MouseEventArgs e) {
        base.OnMouseUp(e);

        if (!Enabled) { return; }

        if (e.Button == MouseButtons.Left) {
            // LargeChange-Sprung nur bei echtem Klick (ohne Drag) ausführen —
            // sonst würde nach dem Ziehen noch ein zweiter Sprung folgen.
            if (!_isDragging) {
                DoMouseAction(e, false);
            }

            _isDragging = false;
        }

        Invalidate();
    }

    protected override void OnMouseWheel(MouseEventArgs e) {
        base.OnMouseWheel(e);
        if (!Enabled) { return; }
        if (e.Delta > 0) { But1_Click(But1, e); }
        if (e.Delta < 0) { But2_Click(But2, e); }
    }

    protected override void OnSizeChanged(System.EventArgs e) {
        base.OnSizeChanged(e);
        GenerateButtons();
    }

    private void But1_Click(object sender, System.EventArgs e) {
        if (!Enabled) { return; }

        Value -= SmallChange;
    }

    private void But2_Click(object sender, System.EventArgs e) {
        if (!Enabled) { return; }

        Value += SmallChange;
    }

    private void CheckButtonEnabledState() {
        if (But1 is null || But2 is null) { return; }
        if (!Enabled) {
            But1.Enabled = false;
            But2.Enabled = false;
            return;
        }

        bool newBut1Enabled, newBut2Enabled;

        lock (_lock) {
            if (_clickArea.Width <= 0 || _clickArea.Height <= 0) {
                newBut1Enabled = _value > Minimum;
                newBut2Enabled = _value < Maximum;
            } else {
                newBut1Enabled = true;
                newBut2Enabled = true;
            }
        }

        But1.Enabled = newBut1Enabled;
        But2.Enabled = newBut2Enabled;
    }

    private float CheckMinMax(float valueToCheck) => Math.Clamp(valueToCheck, Math.Min(_minimum, _maximum), Math.Max(_minimum, _maximum));

    private void DoMouseAction(MouseEventArgs e, bool mouseisMoving) {
        Rectangle clickArea;
        Rectangle slider;
        float value, minimum, maximum, mouseChange, largeChange;
        Orientation orientation;

        lock (_lock) {
            clickArea = _clickArea;
            slider = _slider;
            value = _value;
            minimum = Minimum;
            maximum = Maximum;
            mouseChange = MouseChange;
            largeChange = LargeChange;
            orientation = _orientation;
        }

        var clickAreaContainsMouse = clickArea.Contains(e.X, e.Y);
        var sliderContainsMouse = slider.Contains(e.X, e.Y);

        if (!clickAreaContainsMouse && !mouseisMoving) { return; }
        if (sliderContainsMouse && !mouseisMoving) { return; }
        if (clickArea.Width <= 0 || clickArea.Height <= 0) { return; }

        var testVal = orientation == Orientation.Waagerecht
            ? minimum + ((e.X - clickArea.Left - (slider.Width / 2f)) / (clickArea.Width - slider.Width) * (maximum - minimum))
            : minimum + ((e.Y - clickArea.Top - (slider.Height / 2f)) / (clickArea.Height - slider.Height) * (maximum - minimum));

        testVal = CheckMinMax((int)(testVal / mouseChange) * mouseChange);

        if (!mouseisMoving) {
            testVal = testVal > value ? value + largeChange : value - largeChange;
        }

        if (Math.Abs(testVal - value) < 0.00001) { return; }

        Value = testVal;
    }

    private void GenerateButtons() {
        if (But1 is null || But2 is null) { return; }
        if (_orientation == Orientation.Waagerecht) {
            _backStyle = Design.Slider_Background_Horizontal;
            _sliderStyle = Design.Button_Slider_Horizontal;
            But1.SetBounds(0, 0, ButtonSize, Height);
            But1.ImageCode = "Pfeil_Links_Scrollbar|8|||||0";
            But2.SetBounds(Width - ButtonSize, 0, ButtonSize, Height);
            But2.ImageCode = "Pfeil_Rechts_Scrollbar|8|||||0";

            lock (_lock) {
                _clickArea = new Rectangle(DisplayRectangle.Left + But1.Width, DisplayRectangle.Top, DisplayRectangle.Width - But1.Width - But2.Width, DisplayRectangle.Height);
            }

            Invalidate();
            return;
        }

        _backStyle = Design.Slider_Background_Vertical;
        _sliderStyle = Design.Button_Slider_Vertical;
        But1.ImageCode = "Pfeil_Oben_Scrollbar|8|||||0";
        But1.SetBounds(0, 0, Width, ButtonSize);
        But2.ImageCode = "Pfeil_Unten_Scrollbar|8|||||0";
        But2.SetBounds(0, Height - ButtonSize, Width, ButtonSize);

        lock (_lock) {
            _clickArea = new Rectangle(DisplayRectangle.Left, DisplayRectangle.Top + But1.Height, DisplayRectangle.Width, DisplayRectangle.Height - But1.Height - But2.Height);
        }

        Invalidate();
    }

    protected virtual void OnValueChanged() {
        if (!IsDisposed) { ValueChanged?.Invoke(this, System.EventArgs.Empty); }
    }

    #endregion
}