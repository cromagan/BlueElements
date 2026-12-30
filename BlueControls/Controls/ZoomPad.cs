// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.Designer_Support;
using BlueControls.EventArgs;
using System.Windows.Forms;

namespace BlueControls.Controls;

[Designer(typeof(BasicDesigner))]
public abstract partial class ZoomPad : GenericControl, IBackgroundNone {

    #region Fields

    /// <summary>
    /// Platzbedarf eines Scrollbalkens (Breite des senkrechten, Höhe des
    /// waagerechten Sliders).
    /// </summary>
    public const int SliderSize = 18;

    public static readonly Pen PenGray = new(Color.FromArgb(40, 0, 0, 0));

    private Size _lastSize;

    private bool _lastSliderXVisible;

    private bool _lastSliderYVisible;
    private System.Timers.Timer? _scrollAnimator;
    private int _scrollDurationMs;
    private long _scrollStartTime;
    private int _scrollStartX;
    private int _scrollStartY;
    private int _scrollTargetX;
    private int _scrollTargetY;
    private float _zoomFit = 1;

    #endregion

    #region Constructors

    protected ZoomPad() : base(true, true, false) => InitializeComponent();

    #endregion

    #region Properties

    /// <summary>
    /// Gibt den Zeichenbereich zurück. Entspricht der Control-Größe abzüglich der Slider-Breite/Höhe
    /// </summary>
    /// <returns></returns>
    public Rectangle AvailableControlPaintArea {
        get {
            // Schneller Check ob sich etwas geändert hat
            if (_lastSize == Size &&
                _lastSliderXVisible == SliderX.Visible &&
                _lastSliderYVisible == SliderY.Visible) {
                return field;
            }

            // Nur bei Änderungen neu berechnen

            // Cache aktualisieren
            field = new(
                0,
                0,
                Size.Width - (SliderY.Visible ? SliderSize : 0),
                Size.Height - (SliderX.Visible ? SliderSize : 0)
            );
            _lastSize = Size;
            _lastSliderXVisible = SliderX.Visible;
            _lastSliderYVisible = SliderY.Visible;

            return field;
        }
    }

    public abstract bool ControlMustPressedForZoomWithWheel { get; }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public CanvasMouseEventArgs? CurrentMouseData { get; protected set; }

    public bool Fitting { get; private set; }

    /// <summary>
    /// Die Koordinaten, an der Stelle der Mausknopf gedrückt wurde.
    /// </summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public CanvasMouseEventArgs? MouseDownData { get; protected set; }

    [DefaultValue(0f)]
    [Browsable(false)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int OffsetX {
        get => (ShowSliderX || AllowScrollWithoutSliderX) && SlideAndZoomAllowed ? field : 0;
        set {
            if ((!ShowSliderX && !AllowScrollWithoutSliderX) || !SlideAndZoomAllowed) { value = 0; }

            value = (int)Math.Clamp(value, -SliderX.Maximum, -SliderX.Minimum);

            if (Math.Abs(value - field) < DefaultTolerance) { return; }
            field = value;
            OnOffsetXChanged();
        }
    }

    [DefaultValue(0f)]
    [Browsable(false)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int OffsetY {
        get => SlideAndZoomAllowed ? field : 0;
        set {
            if (!SlideAndZoomAllowed) { value = 0; }

            value = (int)Math.Clamp(value, -SliderY.Maximum, -SliderY.Minimum);

            if (Math.Abs(value - field) < DefaultTolerance) { return; }
            field = value;
            OnOffsetYChanged();
        }
    }

    [DefaultValue(true)]
    [Browsable(false)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool SlideAndZoomAllowed {
        get;
        set {
            if (field == value) { return; }
            field = value;

            if (!value) {
                ZoomFit();
            }

            Invalidate();
        }
    } = true;

    [DefaultValue(1f)]
    [Browsable(false)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public float Zoom {
        get => SlideAndZoomAllowed ? field : 1f;
        set {
            if (!SlideAndZoomAllowed || !float.IsFinite(value)) { return; }
            Fitting = false;
            value = Math.Clamp(value, Math.Clamp(_zoomFit / 10f, 0.001f, 20f), 20f);

            if (Math.Abs(value - field) < DefaultTolerance) { return; }
            field = value;
            OnZoomChanged();
        }
    } = 1f;

    /// <summary>
    /// Wenn <c>true</c>, kann OffsetX auch dann frei gesetzt werden,
    /// wenn ShowSliderX <c>false</c> ist und der horizontale Slider
    /// damit unsichtbar bleibt. Die Begrenzungen (SliderX.Minimum/Maximum) werden
    /// in UpdateSliderBounds trotzdem berechnet, sodass der Offset
    /// sauber geclampt wird. Wird z.B. von der TextBox für die Cursor-Verfolgung
    /// im Singleline-Modus genutzt.
    /// </summary>
    protected virtual bool AllowScrollWithoutSliderX => false;

    [DefaultValue(true)]
    [Browsable(false)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    protected bool AutoCenter { get; set; } = true;

    protected RectangleF CanvasMaxBounds {
        get {
            if (!field.IsEmpty) { return field; }
            field = CalculateCanvasMaxBounds();
            return field;
        }
        set;
    }

    protected abstract bool ShowSliderX { get; }

    protected abstract int SmallChangeY { get; }

    /// <summary>
    /// True, wenn aktuell die STRG-Taste gedrückt wird.
    /// </summary>
    [Browsable(false)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    private bool ControlPressing { get; set; }

    #endregion

    #region Methods



    // Nur für nach Y geordnete, überlappungsfreie Zeilen. Position und Höhe werden getrennt gerundet.
    private protected (int Start, int End) VisibleRange<T>(List<T> items, int first, int top, int bottom, Func<T, Rectangle> position) {
        var zoom = Zoom;
        var offsetY = OffsetY;
        var end = items.Count;
        while (first < end) {
            var mid = first + (end - first) / 2;
            var r = position(items[mid]);
            if (r.Bottom.CanvasToControl(zoom) + offsetY < top) {
                first = mid + 1;
            } else {
                end = mid;
            }
        }

        while (end < items.Count && position(items[end]).Y.CanvasToControl(zoom) + offsetY < bottom) { end++; }
        return (first, end);
    }

    public void DoZoom(bool zoomIn) {
        var nz = Zoom;

        if (zoomIn) {
            nz *= 1.05f;
        } else {
            nz *= 1f / 1.05f;
        }

        nz = Math.Max(nz, 0.5f);
        nz = Math.Min(nz, 4);
        Zoom = nz;
    }

    public virtual void ParseView(JsonObject? view) {
        if (view is null || IsDisposed) { return; }

        Zoom = view.GetFloat("Zoom");

        var sx = view.GetInt("SliderX");
        if (sx != 0) {
            SliderX.Minimum = -sx;
            SliderX.Maximum = sx;
            OffsetX = -sx;
        }

        var sy = view.GetInt("SliderY");
        if (sy != 0) {
            SliderY.Minimum = -sy;
            SliderY.Maximum = sy;
            OffsetY = -sy;
        }

        Fitting = false;
    }

    /// <summary>
    /// Scrollt zum Ziel und beendet die Animation bei Ankunft oder Abbruch.
    /// </summary>
    public void SmoothScrollTo(int targetX, int targetY, int durationMs = 200) {
        if (IsDisposed) { return; }

        CancelSmoothScroll();

        _scrollStartX = OffsetX;
        _scrollStartY = OffsetY;
        _scrollTargetX = (int)Math.Clamp(targetX, -SliderX.Maximum, -SliderX.Minimum);
        _scrollTargetY = (int)Math.Clamp(targetY, -SliderY.Maximum, -SliderY.Minimum);
        _scrollStartTime = Environment.TickCount64;
        _scrollDurationMs = durationMs;

        if (Math.Abs(_scrollStartX - _scrollTargetX) < DefaultTolerance &&
            Math.Abs(_scrollStartY - _scrollTargetY) < DefaultTolerance) { return; }

        if (durationMs <= 0 || !IsHandleCreated) {
            OffsetX = _scrollTargetX;
            OffsetY = _scrollTargetY;
            return;
        }

        _scrollAnimator = CreateTimer(16, ScrollAnimatorTick);
        _scrollAnimator.Start();
    }

    public virtual JsonObject ViewToJson() {
        JsonObject json = new();
        json.Set("Zoom", Zoom);
        json.Set("SliderX", (int)SliderX.Value);
        json.Set("SliderY", (int)SliderY.Value);
        return json;
    }

    public void ZoomFit() {
        if (IsDisposed) { return; }
        var controlBounds = AvailableControlPaintArea;
        _zoomFit = CollectionPadItem.ZoomFitValue(CanvasMaxBounds, controlBounds.Size);
        Zoom = _zoomFit;
        Fitting = true;
    }

    public void ZoomIn(MouseEventArgs e) {
        MouseEventArgs x = new(e.Button, e.Clicks, e.X, e.Y, 120);
        OnMouseWheel(x);
    }

    public void ZoomOut(MouseEventArgs e) {
        MouseEventArgs x = new(e.Button, e.Clicks, e.X, e.Y, -120);
        OnMouseWheel(x);
    }

    protected abstract RectangleF CalculateCanvasMaxBounds();

    protected void CancelSmoothScroll() {
        _scrollAnimator?.Dispose();
        _scrollAnimator = null;
    }

    protected override void Dispose(bool disposing) {
        if (disposing) {
            CancelSmoothScroll();
            components?.Dispose();
        }
        base.Dispose(disposing);
    }

    protected override void DrawControl(Graphics gr, States state) {
        if (IsDisposed) { return; }

        UpdateSliderBounds();
        base.DrawControl(gr, state);
    }

    protected void DrawWaitScreen(Graphics gr, string info) {
        Skin.Draw_Back(gr, Design.Table_And_Pad, States.Standard_Disabled, base.DisplayRectangle, this, true);

        if (!string.IsNullOrEmpty(info)) {
            CreativePad.DrawNotEditableOverlay(gr, base.DisplayRectangle, ImageCode.Information, info, States.Standard_Disabled);
        }

        var i = QuickImage.Get(ImageCode.Uhr, 64);
        gr.DrawImageUnscaled(i, (Width - 64) / 2, (Height - 64) / 2);

        Skin.Draw_Border(gr, Design.Table_And_Pad, States.Standard_Disabled, base.DisplayRectangle);
    }

    protected void Invalidate_MaxBounds() {
        CanvasMaxBounds = RectangleF.Empty;

        Invalidate();
    }

    protected override void OnKeyDown(KeyEventArgs e) {
        base.OnKeyDown(e);

        if (IsDisposed) { return; }

        ControlPressing = e.Modifiers == Keys.Control;
        if (e.KeyCode is Keys.PageDown or Keys.PageUp or Keys.Home or Keys.End or Keys.Up or Keys.Down or Keys.Left or Keys.Right) {
            CancelSmoothScroll();
        }

        switch (e.KeyCode) {
            case Keys.PageDown:
                if (SliderY.Enabled) {
                    OffsetY -= (int)SliderY.LargeChange;
                }
                break;

            case Keys.PageUp: // Bild auf
                if (SliderY.Enabled) {
                    OffsetY += (int)SliderY.LargeChange;
                }
                break;

            case Keys.Home:
                if (SliderY.Enabled) {
                    OffsetY = -(int)SliderY.Minimum;
                }
                break;

            case Keys.End:
                if (SliderY.Enabled) {
                    OffsetY = -(int)SliderY.Maximum;
                }
                break;
        }
    }

    protected override void OnKeyUp(KeyEventArgs e) {
        base.OnKeyUp(e);
        ControlPressing = false;
    }

    protected override sealed void OnMouseDown(MouseEventArgs e) {
        CancelSmoothScroll();
        if ((SliderX.Visible && SliderX.Bounds.Contains(e.Location)) ||
            (SliderY.Visible && SliderY.Bounds.Contains(e.Location))) {
            // Windows-Bug, manchmal stimmen die States nicht
            // Diabled/Enabled korrigiert den State
            SliderX.Enabled = false;
            SliderY.Enabled = false;
            SliderX.Enabled = true;
            SliderY.Enabled = true;
            return;
        }

        var cme = new CanvasMouseEventArgs(e, Zoom, OffsetX, OffsetY);
        MouseDownData = cme;
        CurrentMouseData = cme;
        base.OnMouseDown(e);
        OnMouseDown(cme);
    }

    protected virtual void OnMouseDown(CanvasMouseEventArgs e) { }

    protected override void OnMouseLeave(System.EventArgs e) {
        base.OnMouseLeave(e);
        ControlPressing = false;
    }

    protected override sealed void OnMouseMove(MouseEventArgs e) {
        base.OnMouseMove(e);
        var cme = new CanvasMouseEventArgs(e, Zoom, OffsetX, OffsetY);
        CurrentMouseData = cme;
        OnMouseMove(cme);
    }

    protected virtual void OnMouseMove(CanvasMouseEventArgs e) { }

    protected override sealed void OnMouseUp(MouseEventArgs e) {
        base.OnMouseUp(e);
        var cme = new CanvasMouseEventArgs(e, Zoom, OffsetX, OffsetY);
        CurrentMouseData = cme;
        OnMouseUp(cme);
        MouseDownData = null;
    }

    protected virtual void OnMouseUp(CanvasMouseEventArgs e) { }

    protected override sealed void OnMouseWheel(MouseEventArgs e) {
        CancelSmoothScroll();
        base.OnMouseWheel(e);

        if (ControlMustPressedForZoomWithWheel && !ControlPressing) {
            var v = SmallChangeY.CanvasToControl(Zoom);
            if (SliderY.Visible && e.Delta > 0) { OffsetY += v; }
            if (SliderY.Visible && e.Delta < 0) { OffsetY -= v; }
            return;
        }

        Fitting = false;
        var m = new CanvasMouseEventArgs(e, Zoom, OffsetX, OffsetY);

        // Logarithmischer Zoom:
        // Wir wandeln den aktuellen Zoom in einen Exponenten um (Log),
        // ändern diesen linear und wandeln ihn zurück (Pow).
        double logZoom = Math.Log(Zoom, 2);

        // 0.1f ist die Schrittweite. Ein kleinerer Wert macht den Zoom feiner.
        // e.Delta / 120.0f normalisiert das Mausrad (Standard-Tick ist 120).
        float step = 0.15f * (e.Delta / 120.0f);

        logZoom += step;
        Zoom = (float)Math.Pow(2, logZoom);

        UpdateSliderBounds();

        // Fokuspunkt-Korrektur: Canvas-Punkt unter der Maus soll dort bleiben
        OffsetX = (int)(e.X - m.CanvasX * Zoom);
        OffsetY = (int)(e.Y - m.CanvasY * Zoom);
    }

    protected virtual void OnOffsetXChanged() => Invalidate();

    protected virtual void OnOffsetYChanged() => Invalidate();

    protected override void OnSizeChanged(System.EventArgs e) {
        if (!SlideAndZoomAllowed || Fitting) {
            ZoomFit();
        }
        Invalidate_MaxBounds();
        base.OnSizeChanged(e);
    }

    /// <summary>
    /// Wird aufgerufen, wenn sich die Sichtbarkeit eines Sliders (X oder Y)
    /// während UpdateSliderBounds geändert hat. Abgeleitete
    /// Klassen können hier abhängige Größen (z. B. View-Item-Caches)
    /// invalidieren, damit beim unmittelbar folgenden Neuaufbau von
    /// CanvasMaxBounds die korrekte Zeichenbreite verwendet wird.
    /// </summary>
    protected virtual void OnSliderVisibilityChanged() { }

    protected virtual void OnZoomChanged() => Invalidate();

    protected void UpdateSliderBounds() {
        if (IsDisposed) { return; }

        if (InvokeRequired) {
            Invoke(new Action(UpdateSliderBounds));
            return;
        }

        var tmpCanvasMaxBounds = CanvasMaxBounds;

        var freiraumNoSliders = CollectionPadItem.FreiraumControl(tmpCanvasMaxBounds, Size, Zoom);
        var freiraumBoth = CollectionPadItem.FreiraumControl(tmpCanvasMaxBounds, new Size(Size.Width - SliderSize, Size.Height - SliderSize), Zoom);

        var oldSliderYVisible = SliderY.Visible;
        var oldSliderXVisible = SliderX.Visible;

        SliderY.Visible = SlideAndZoomAllowed && freiraumNoSliders.Y < 0;
        if (oldSliderYVisible && SlideAndZoomAllowed && !SliderY.Visible) {
            // Einmal ohne Scrollbalken prüfen, ob der Inhalt bei voller Breite passt.
            CanvasMaxBounds = RectangleF.Empty;
            if (CollectionPadItem.FreiraumControl(CanvasMaxBounds, Size, Zoom).Y < 0) {
                SliderY.Visible = true;
                CanvasMaxBounds = RectangleF.Empty;
                tmpCanvasMaxBounds = CanvasMaxBounds; // Schmales Layout wiederherstellen.
            }
        }
        SliderX.Visible = ShowSliderX && SlideAndZoomAllowed &&
                         (SliderY.Visible ? freiraumBoth.X < 0 : freiraumNoSliders.X < 0);

        if (SliderY.Visible != oldSliderYVisible || SliderX.Visible != oldSliderXVisible) {
            // Abhängige Layouts vor der Neuberechnung der Grenzen aktualisieren.
            OnSliderVisibilityChanged();
            CanvasMaxBounds = RectangleF.Empty;
            tmpCanvasMaxBounds = CanvasMaxBounds;
        }

        var controlArea = AvailableControlPaintArea;
        var freiraumControl = CollectionPadItem.FreiraumControl(tmpCanvasMaxBounds, controlArea.Size, Zoom);

        if (SliderX.Visible || AllowScrollWithoutSliderX) {
            // Struktur analog zu SliderY (unten): Maximum ist die "große" Distanz,
            // Minimum die "kleine". Vertauschte Formeln würden Minimum > Maximum
            // ergeben, wodurch Math.Clamp im OffsetX-Setter eine ArgumentException werfen würde.
            SliderX.Maximum = tmpCanvasMaxBounds.Right.CanvasToControl(Zoom) - controlArea.Right - tmpCanvasMaxBounds.Left.CanvasToControl(Zoom);
            SliderX.Minimum = tmpCanvasMaxBounds.Left.CanvasToControl(Zoom) - controlArea.Left;
            SliderX.LargeChange = controlArea.Width;
            SliderX.Value = -OffsetX;
        } else {
            if (!MousePressing) {
                var val = 0;
                if (AutoCenter) { val = (freiraumControl.X - tmpCanvasMaxBounds.Left.CanvasToControl(Zoom)) / 2; }
                if (!SlideAndZoomAllowed) { val = -freiraumControl.X; }
                SliderX.Minimum = -val;
                SliderX.Maximum = -val;
                SliderX.Value = -val;
            }
        }

        if (SliderY.Visible) {
            SliderY.Maximum = tmpCanvasMaxBounds.Bottom.CanvasToControl(Zoom) - controlArea.Bottom - tmpCanvasMaxBounds.Top.CanvasToControl(Zoom);
            SliderY.Minimum = tmpCanvasMaxBounds.Top.CanvasToControl(Zoom) - controlArea.Top;
            SliderY.LargeChange = controlArea.Height;
            SliderY.Value = -OffsetY;
        } else {
            if (!MousePressing) {
                var val = 0;
                if (AutoCenter) { val = (freiraumControl.Y - tmpCanvasMaxBounds.Top.CanvasToControl(Zoom)) / 2; }
                if (!SlideAndZoomAllowed) { val = -freiraumControl.Y; }
                SliderY.Minimum = -val;
                SliderY.Maximum = -val;
                SliderY.Value = -val;
            }
        }
    }

    private void ScrollAnimatorTick(object? sender, System.EventArgs e) {
        if (sender != _scrollAnimator || Ending || IsDisposed || Disposing || !IsHandleCreated || InvokeRequired) { return; }

        var elapsed = Environment.TickCount64 - _scrollStartTime;
        var t = Math.Min(1.0, (double)elapsed / _scrollDurationMs);

        var ease = 1.0 - (1.0 - t) * (1.0 - t);

        OffsetX = (int)(_scrollStartX + (_scrollTargetX - _scrollStartX) * ease);
        if (sender != _scrollAnimator) { return; }
        OffsetY = (int)(_scrollStartY + (_scrollTargetY - _scrollStartY) * ease);

        if (sender != _scrollAnimator) { return; }
        if (t >= 1.0) {
            CancelSmoothScroll();
        } else {
            _scrollAnimator?.Start();
        }
    }

    private void SliderX_ValueChanged(object sender, System.EventArgs e) => OffsetX = -(int)SliderX.Value;

    private void SliderY_ValueChanged(object sender, System.EventArgs e) => OffsetY = -(int)SliderY.Value;

    #endregion
}
