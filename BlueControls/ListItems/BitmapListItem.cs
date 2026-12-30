// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueBasics.ImageFilters;
using System.Threading.Tasks;

namespace BlueControls.ListItems;

public class BitmapListItem : ListItem {

    #region Fields

    private const int ConstMy = 15;
    private readonly int _captionlines = 2;
    private Bitmap? _bitmap;
    private List<string> _captiontmp = [];

    private string _imageFilename = string.Empty;
    private bool _loading;
    private long _retryAfter;
    private float _captionWidth;

    #endregion

    #region Constructors

    public BitmapListItem(Bitmap? bmp, string keyName, string caption, string quickInfo) : base(keyName, true) {
        Caption = caption;
        _captiontmp.Clear();
        _bitmap = bmp;
        Padding = 0;
        Overlays.Clear();
        QuickInfo = quickInfo;
    }

    public BitmapListItem(string filename, string keyName, string caption, string quickInfo) : base(keyName, true) {
        Caption = caption;
        _captiontmp.Clear();
        _imageFilename = filename;
        Padding = 0;
        Overlays.Clear();
        QuickInfo = quickInfo;
    }

    #endregion

    #region Properties

    public Bitmap? Bitmap {
        get {
            if (_bitmap is null && _imageFilename.Length > 0 && !IsDisposed) {
                _bitmap = Image_FromFile(_imageFilename) as Bitmap;
                Invalidate_UntrimmedCanvasSize();
            }
            return _bitmap;
        }
        set {
            _imageFilename = string.Empty;
            _bitmap = value;
            Invalidate_UntrimmedCanvasSize();
            OnPropertyChanged();
        }
    }

    public string Caption { get; }
    internal bool IsDirectory { get; init; }

    //public int CaptionLines {
    //    get => _captionlines;
    //    set {
    //        if (value < 1) { value = 1; }
    //        if (_captionlines == value) { return; }
    //        _captionlines = value;
    //        _captiontmp.Clear();
    //        OnPropertyChanged(string propertyname);
    //    }
    //}

    public List<QuickImage> Overlays { get; } = [];

    public int Padding { get; set; }

    #endregion

    #region Methods

    public override bool FilterMatch(string filterText) => base.FilterMatch(filterText) ||
                                                        Caption.Contains(filterText, StringComparison.OrdinalIgnoreCase) ||
                                                        _imageFilename.Contains(filterText, StringComparison.OrdinalIgnoreCase);

    public override int HeightInControl(ListBoxAppearance style, int columnWidth, Design itemdesign) {
        if (style == ListBoxAppearance.FileSystem) {
            return 110 + _captionlines * ConstMy;
        }

        var size = _imageFilename.Length > 0 && style == ListBoxAppearance.Gallery ? Size.Empty : BitmapSize();
        var height = size.IsEmpty ? (int)(columnWidth * 0.8) : (int)(Math.Min(1f, (float)size.Height / size.Width) * columnWidth);
        return Math.Max((_captionlines + 1) * ConstMy + 4 * Padding, height);
    }

    protected override Size ComputeUntrimmedCanvasSize(Design itemdesign) {
        var size = BitmapSize();
        if (size.IsEmpty) { return new Size(300, 300); }
        return new Size(300, (int)(Math.Min(1f, (float)size.Height / size.Width) * 300));
    }

    private Size BitmapSize() {
        if (_bitmap is not { } bmp) { return Size.Empty; }
        try {
            lock (bmp) { return bmp.Size; }
        } catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.Runtime.InteropServices.ExternalException) {
            // Ein belegtes oder freigegebenes Bild darf den Layout-Durchlauf nicht blockieren.
            return Size.Empty;
        }
    }

    protected override void Dispose(bool disposing) {
        if (disposing) {
            _bitmap?.Dispose();
            _bitmap = null;
            _captiontmp.Clear();
            Overlays.Clear();
        }
        base.Dispose(disposing);
    }

    protected override void DrawExplicit(Graphics gr, Rectangle visibleAreaControl, RectangleF positionControl, Design itemdesign, States state, bool drawBorderAndBack, bool translate, float offsetX, float offsetY, float zoom) {
        if (drawBorderAndBack) { Skin.Draw_Back(gr, itemdesign, state, positionControl.ToRect(), null, false); }

        var drawingCoordinates = positionControl;
        drawingCoordinates.Inflate(-Padding, -Padding);
        if (_bitmap is null && _imageFilename.Length > 0 && !_loading && Environment.TickCount64 >= _retryAfter) {
            if (System.Threading.SynchronizationContext.Current is System.Windows.Forms.WindowsFormsSynchronizationContext) {
                _ = GetImage();
            } else {
                _ = Bitmap;
            }
        }

        var captionHeight = drawingCoordinates.Height > Padding * 2 + _captionlines * ConstMy ? _captionlines * ConstMy : 0;
        var bFont = Skin.GetBlueFont(itemdesign, state);
        if (captionHeight > 0 && !string.IsNullOrEmpty(Caption) && (_captiontmp.Count == 0 || Math.Abs(_captionWidth - drawingCoordinates.Width) > DefaultTolerance)) {
            _captionWidth = drawingCoordinates.Width;
            _captiontmp = BlueFont.SplitByWidth(bFont, Caption, _captionWidth, _captionlines);
        }

        var trp = drawingCoordinates.PointOf(Alignment.Horizontal_Vertical_Center);
        var scaledImagePosition = new RectangleF(-trp.X, -trp.Y, 0, 0);
        gr.TranslateTransform(trp.X, trp.Y);
        try {
            if (_bitmap is { } bmp && drawingCoordinates.Width > Padding * 2 && drawingCoordinates.Height > Padding * 2) {
                lock (bmp) {
                    var size = bmp.Size;
                    var areaOfWholeImage = new RectangleF(0, 0, size.Width, size.Height);
                    zoom = (float)Math.Min((drawingCoordinates.Width - Padding * 2) / (double)size.Width,
                        (drawingCoordinates.Height - Padding * 2 - captionHeight) / (double)size.Height);
                    var width = size.Width.CanvasToControl(zoom);
                    var height = size.Height.CanvasToControl(zoom);
                    scaledImagePosition = new RectangleF((drawingCoordinates.Width - width) / 2 + drawingCoordinates.Left - trp.X,
                        (drawingCoordinates.Height - height) / 2 + drawingCoordinates.Top - captionHeight / 2f - trp.Y,
                        width, height);

                    if (state.HasFlag(States.Standard_Disabled)) {
                        using var bmpDisabled = bmp.CloneFromBitmap();
                        bmpDisabled.ApplyFilter(WindowsXPDisabledImageFilter.Instance);
                        gr.DrawImage(bmpDisabled, scaledImagePosition, areaOfWholeImage, GraphicsUnit.Pixel);
                    } else {
                        gr.DrawImage(bmp, scaledImagePosition, areaOfWholeImage, GraphicsUnit.Pixel);
                    }
                }
            }
            foreach (var thisQi in Overlays) {
                gr.DrawImageUnscaled(thisQi, (int)(scaledImagePosition.Left + 8), (int)(scaledImagePosition.Top + 8));
            }
        } catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.Runtime.InteropServices.ExternalException) {
            // Bei belegtem Bitmap erst im nächsten Zeichendurchlauf erneut versuchen.
        }

        if (captionHeight > 0 && !string.IsNullOrEmpty(Caption)) {
            var c = _captiontmp.Count;
            var ausgl = (c - _captionlines) * ConstMy / 2;
            foreach (var thisCap in _captiontmp) {
                c--;
                var s = bFont.FormatedText_NeededSize(thisCap, null, 16);
                var r = new Rectangle((int)(drawingCoordinates.Left + (drawingCoordinates.Width - s.Width) / 2.0),
                       (int)drawingCoordinates.Bottom - s.Height - 3, s.Width, s.Height);
                r.X -= (int)trp.X;
                r.Y -= (int)trp.Y;
                r.Y = r.Y - ConstMy * c + ausgl;
                //r = new Rectangle(r.Left - trp.ControlX, r.Top - trp.Y, r.Width, r.Height);
                //GenericControl.Skin.Draw_Back(GR, Design.Item_ListBox_Caption, vState, r, null, false);
                //GenericControl.Skin.Draw_Border(GR, Design.Item_ListBox_Caption, vState, r);
                Skin.Draw_FormatedText(gr, thisCap, null, Alignment.Horizontal_Vertical_Center, r, Design.Item_ListBox, state, null, false, false);
            }
        }
        gr.TranslateTransform(-trp.X, -trp.Y);
        if (drawBorderAndBack) {
            Skin.Draw_Border(gr, itemdesign, state, positionControl.ToRect());
        }
    }

    protected override string GetCompareKey() => KeyName;

    private async Task GetImage() {
        _loading = true;
        var filename = _imageFilename;
        try {
            var bmp = await Task.Run(() => Image_FromFile(filename) as Bitmap);
            if (IsDisposed || filename != _imageFilename || _bitmap is not null) {
                bmp?.Dispose();
                return;
            }
            if (bmp is null) {
                _retryAfter = Environment.TickCount64 + 3000;
                return;
            }

            _bitmap = bmp;
            Invalidate_UntrimmedCanvasSize();
            OnPropertyChanged(nameof(Bitmap));
        } finally {
            _loading = false;
        }
    }

    #endregion
}