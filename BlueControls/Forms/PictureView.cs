// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using System.Diagnostics.CodeAnalysis;

namespace BlueControls.Forms;

public partial class PictureView : FormWithStatusBar, IDisposableExtended {

    #region Fields

    private readonly List<string> _fileList = [];
    private int _nr = -1;
    private volatile int _loadVersion;

    #endregion

    #region Constructors

    public PictureView() : this(null, false, string.Empty, -1, -1) { }

    public PictureView(List<string>? fileList, bool mitScreenResize, string windowCaption, int imageno) : this(fileList, mitScreenResize, windowCaption, -1, imageno) { }

    public PictureView(Bitmap? bmp) : this(null, false, string.Empty, -1, -1) {
        Pad.Bmp = bmp?.CloneFromBitmap();
        Pad.ZoomFit();
        btnZoomIn.Checked = true;
        btnChoose.Enabled = false;
    }

    public PictureView(List<string>? fileList, bool mitScreenResize, string windowCaption, int openOnScreen, int imageno) : base() {
        InitializeComponent();

        if (mitScreenResize) {
            if (System.Windows.Forms.Screen.AllScreens.Length == 1 || openOnScreen < 0) {
                var opScNr = PointOnScreenNr(System.Windows.Forms.Cursor.Position);
                Width = (int)(System.Windows.Forms.Screen.AllScreens[opScNr].WorkingArea.Width / 1.5);
                Height = (int)(System.Windows.Forms.Screen.AllScreens[opScNr].WorkingArea.Height / 1.5);
                Left = (int)(System.Windows.Forms.Screen.AllScreens[opScNr].WorkingArea.Left + ((System.Windows.Forms.Screen.AllScreens[opScNr].WorkingArea.Width - Width) / 2.0));
                Top = (int)(System.Windows.Forms.Screen.AllScreens[opScNr].WorkingArea.Top + ((System.Windows.Forms.Screen.AllScreens[opScNr].WorkingArea.Height - Height) / 2.0));
            } else {
                Width = System.Windows.Forms.Screen.AllScreens[openOnScreen].WorkingArea.Width;
                Height = System.Windows.Forms.Screen.AllScreens[openOnScreen].WorkingArea.Height;
                Left = System.Windows.Forms.Screen.AllScreens[openOnScreen].WorkingArea.Left;
                Top = System.Windows.Forms.Screen.AllScreens[openOnScreen].WorkingArea.Top;
            }
        }

        if (!string.IsNullOrEmpty(windowCaption)) { Text = windowCaption; }

        btnZoomIn.Checked = true;
        btnChoose.Enabled = false;

        SetFiles(fileList, imageno);
    }

    #endregion

    #region Properties

    [AllowNull]
    public override sealed string Text {
        get => base.Text;
        set => base.Text = value;
    }

    #endregion

    #region Methods

    public void SetFiles(List<string>? fileList, int imageno) {
        if (IsDisposed || Disposing) { return; }
        _fileList.Clear();
        if (fileList is not null) { _fileList.AddRange(fileList); }
        LoadPic(imageno);
    }

    protected override void Dispose(bool disposing) {
        if (disposing && !IsDisposed) {
            _loadVersion++;
            Pad.Bmp?.Dispose();
        }
        base.Dispose(disposing);
    }

    protected override void OnHandleCreated(System.EventArgs e) {
        base.OnHandleCreated(e);
        if (_nr >= 0 && _nr < _fileList.Count && Pad.Bmp is null) { LoadPic(_nr); }
    }

    protected void LoadPic(int nr) {
        if (IsDisposed || Disposing) { return; }
        var version = ++_loadVersion;
        var previous = Pad.Bmp;
        Pad.Bmp = null;
        Pad.Items?.Clear();
        previous?.Dispose();

        _nr = nr;
        if (_fileList.Count < 2) {
            grpSeiten.Visible = false;
            grpSeiten.Enabled = false;
            btnZurueck.Enabled = false;
            btnVor.Enabled = false;
        } else {
            grpSeiten.Visible = true;
            grpSeiten.Enabled = true;
            btnZurueck.Enabled = _nr > 0;
            btnVor.Enabled = _nr < _fileList.Count - 1;
        }

        if (IsHandleCreated && nr >= 0 && nr < _fileList.Count) {
            UseWaitCursor = true;
            _ = this.LoadBitmapAsync(_fileList[nr], () => version == _loadVersion, SetBitmap);
        } else {
            UseWaitCursor = false;
            Pad.ZoomFit();
        }
    }

    private void SetBitmap(Bitmap? bmp) {
        UseWaitCursor = false;
        Pad.Bmp = bmp;
        Pad.ZoomFit();
        if (bmp is null) { UpdateStatus(ErrorType.Warning, ImageCode.Bild, "Das Bild konnte nicht geladen werden.", true); }
    }

    private void btnTopMost_CheckedChanged(object sender, System.EventArgs e) => TopMost = btnTopMost.Checked;

    private void btnVor_Click(object sender, System.EventArgs e) {
        if (_fileList.Count < 2) { return; }
        _nr++;
        if (_nr >= _fileList.Count) { _nr = _fileList.Count - 1; }
        LoadPic(_nr);
    }

    private void btnZoomFit_Click(object sender, System.EventArgs e) => Pad.ZoomFit();

    private void btnZurueck_Click(object sender, System.EventArgs e) {
        if (_fileList.Count < 2) { return; }
        _nr--;
        if (_nr <= 0) { _nr = 0; }
        LoadPic(_nr);
    }

    private void Pad_MouseUp(object sender, System.Windows.Forms.MouseEventArgs e) {
        if (btnZoomIn.Checked) { Pad.ZoomIn(e); }
        if (btnZoomOut.Checked) { Pad.ZoomOut(e); }
    }

    #endregion
}