// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.Controls.ConnectedFormula;
using BlueControls.Designer_Support;
using BlueControls.EventArgs;
using System.Collections.ObjectModel;
using static BlueBasics.ClassesStatic.IO;

namespace BlueControls.Controls;

[Designer(typeof(BasicDesigner))]
public sealed partial class EasyPic : GenericControlReciver, IContextMenu //  UserControl //
                                                  {
    #region Fields

    private System.Timers.Timer? _panelMover;
    private volatile int _loadVersion;
    private Bitmap? _bitmap;
    private Bitmap? _preview;
    private InterpolationMode _previewMode;

    private int _panelMoveDirection;

    #endregion

    #region Constructors

    public EasyPic() : base(true, false, false) {
        InitializeComponent();
        IsSelectable = false;
    }

    #endregion

    #region Properties

    [DefaultValue(true)]
    public bool ContextMenuDefault { get; set; } = true;

    [DefaultValue(null)]
    public ReadOnlyCollection<ListItem>? CustomContextMenuItems { get; set; }

    [DefaultValue(true)]
    public bool Editable { get; init; } = true;

    [DefaultValue("")]
    public string FileName {
        get;
        set {
            if (IsDisposed || Disposing || string.Equals(value, field, StringComparison.OrdinalIgnoreCase)) { return; }

            field = value;

            SetBitmap(null);
            if (IsHandleCreated) { LoadImage(); }
        }
    } = string.Empty;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string OriginalText { get; init; } = string.Empty;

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

    #endregion

    #region Methods

    public bool DeleteImageInFileSystem() {
        var filename = FileName;
        if (!Editable || Develop.AllReadOnly || IsDisposed) { return false; }
        if (string.IsNullOrEmpty(filename)) { return true; }
        if (MessageBox.Show("Vorhandenes Bild löschen?", ImageCode.Warnung, "Löschen", "Abbruch") != 0) { return false; }
        if (IsDisposed || filename != FileName || !DeleteFile(filename, 20)) { return false; }

        SetBitmap(null);
        return true;
    }

    public List<ListItem>? GetContextMenuItems(object? hotItem) {
        if (_bitmap is null) { return null; }
        return [ItemOf("Externes Fenster öffnen", ImageCode.Bild, Contextmenu_OpenImage, true)];
    }

    internal void Contextmenu_OpenImage(object? sender, ContextMenuEventArgs e) {
        if (e.HotItem is not Bitmap bitmap || bitmap != _bitmap) { return; }
        var epv = new PictureView(bitmap);
        epv.Show();
    }

    protected override void Dispose(bool disposing) {
        if (disposing && !IsDisposed) {
            _loadVersion++;
            _panelMover?.Dispose();
            _panelMover = null;
            _bitmap?.Dispose();
            _bitmap = null;
            _preview?.Dispose();
            _preview = null;
            OpenDia.Dispose();
            components.Dispose();
        }
        base.Dispose(disposing);
    }

    protected override void DrawControl(Graphics gr, States state) {
        if (IsDisposed) { return; }
        base.DrawControl(gr, state);

        if (state.HasFlag(States.Standard_MouseOver)) { state ^= States.Standard_MouseOver; }
        if (state.HasFlag(States.Standard_MousePressed)) { state ^= States.Standard_MousePressed; }

        Skin.Draw_Back(gr, Design.EasyPic, state, DisplayRectangle, this, true);

        if (_bitmap is not null && Width > 2 && Height > 2) {
            var width = Width - 2;
            var height = Height - 2;
            if (_preview is not null && (_preview.Width != width || _preview.Height != height || _previewMode != gr.InterpolationMode)) {
                _preview.Dispose();
                _preview = null;
            }

            if (_preview is null && (long)width * height <= 4_000_000 && (_bitmap.Width != width || _bitmap.Height != height)) {
                var preview = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
                try {
                    using var g = Graphics.FromImage(preview);
                    _previewMode = g.InterpolationMode = gr.InterpolationMode;
                    g.CompositingQuality = gr.CompositingQuality;
                    g.PixelOffsetMode = gr.PixelOffsetMode;
                    g.DrawImageInRectAspectRatio(_bitmap, 0, 0, width, height);
                    _preview = preview;
                } catch {
                    preview.Dispose();
                    throw;
                }
            }

            if (_preview is not null) {
                gr.DrawImageUnscaled(_preview, 1, 1);
            } else {
                gr.DrawImageInRectAspectRatio(_bitmap, 1, 1, width, height);
            }
        }

        Skin.Draw_Border(gr, Design.EasyPic, state, DisplayRectangle);
    }

    protected override void HandleChangesNow() {
        base.HandleChangesNow();
        if (IsDisposed) { return; }
        if (RowsInputChangedHandled && FilterInputChangedHandled) { return; }

        DoInputFilter(null, false);
        RowsInputChangedHandled = true;
        if (string.IsNullOrEmpty(OriginalText)) { return; }

        var ct = string.Empty;

        if (RowSingleOrNull()?.CheckRow().PrepareFormulaFeedback.Variables is { } list) {
            ct = list.ReplaceInText(OriginalText);
        }

        FileName = ct;
    }

    protected override void OnEnabledChanged(System.EventArgs e) {
        base.OnEnabledChanged(e);
        if (!Enabled) {
            EditPanelFrame.Visible = false;
            _panelMover?.Stop();
            _panelMoveDirection = 0;
        }
    }

    protected override void OnHandleCreated(System.EventArgs e) {
        base.OnHandleCreated(e);
        CheckButtons();
        if (_bitmap is null) { LoadImage(); }
    }

    protected override void OnMouseEnter(System.EventArgs e) {
        base.OnMouseEnter(e);
        if (Editable && Enabled && !IsDisposed && !Disposing) {
            _panelMoveDirection = 1;
            _panelMover ??= CreateTimer(15, PanelMover_Tick);
            _panelMover.Interval = 15;
            _panelMover.Start();
        }
    }

    protected override void OnMouseLeave(System.EventArgs e) {
        base.OnMouseLeave(e);
        if (EditPanelFrame.Visible) { _panelMover?.Start(); }
    }

    protected override void OnMouseUp(System.Windows.Forms.MouseEventArgs e) {
        base.OnMouseUp(e);
        if (e.Button == System.Windows.Forms.MouseButtons.Right) {
            ((IContextMenu)this).ContextMenuShow(_bitmap);
        }
    }

    private void btnScreenshot_Click(object sender, System.EventArgs e) {
        if (!Editable || !HasFileName()) { return; }
        var filename = FileName;
        var capture = ScreenShot.GrabArea(ParentForm);
        capture.Screen?.Dispose();
        if (capture.Area is { } bmp) { SaveNewPicToDisc(filename, bmp); }
    }

    private void CheckButtons() {
        var enabled = Editable && !Develop.AllReadOnly && HasFileName();
        btnDeleteImage.Enabled = _bitmap is not null && Editable && !Develop.AllReadOnly;
        btnLoad.Enabled = enabled;
        btnScreenshot.Enabled = enabled;
    }

    private void DelP_Click(object sender, System.EventArgs e) => DeleteImageInFileSystem();

    private bool HasFileName() {
        if (string.IsNullOrEmpty(FileName)) { return false; }

        if (!FileName.FileSuffix().Equals("PNG", StringComparison.OrdinalIgnoreCase) &&
            !FileName.FileSuffix().Equals("JPG", StringComparison.OrdinalIgnoreCase)) { return false; }

        if (string.IsNullOrEmpty(FileName.FilePath())) { return false; }

        if (string.IsNullOrEmpty(FileName.FileNameWithoutSuffix())) { return false; }

        return true;
    }

    private void SetBitmap(Bitmap? bitmap) {
        _loadVersion++;
        _preview?.Dispose();
        _preview = null;
        _bitmap?.Dispose();
        _bitmap = bitmap;
        InvalidateAndCheckButtons();
    }

    private void LoadImage() {
        if (FileName is not { Length: > 0 } filename || IsDisposed || Disposing) { return; }
        var version = ++_loadVersion;
        _ = this.LoadBitmapAsync(filename, () => version == _loadVersion, SetBitmap);
    }

    private void InvalidateAndCheckButtons() {
        if (EditPanelFrame.Visible && _panelMover is not null) {
            _panelMoveDirection = -1;
            _panelMover.Interval = 15;
            _panelMover.Start();
        }
        CheckButtons();
        Invalidate();
    }

    private void Lade_Click(object sender, System.EventArgs e) {
        if (!Editable || !HasFileName()) { return; }
        var filename = FileName;
        if (OpenDia.ShowDialog() != System.Windows.Forms.DialogResult.OK || IsDisposed || filename != FileName) { return; }

        var version = ++_loadVersion;
        btnLoad.Enabled = false;
        _ = this.LoadBitmapAsync(OpenDia.FileName, () => version == _loadVersion, bmp => {
            CheckButtons();
            if (bmp is null) {
                MessageBox.Show("Das ausgewählte Bild konnte nicht geladen werden.");
            } else {
                SaveNewPicToDisc(filename, bmp);
            }
            if (_bitmap is null && version == _loadVersion) { LoadImage(); }
        });
    }

    private void PanelMover_Tick(object? sender, System.EventArgs e) {
        if (_panelMover is not null) { MoveEditPanel(EditPanelFrame, ref _panelMoveDirection, _panelMover); }
    }

    private void SaveNewPicToDisc(string filename, Bitmap bmp) {
        try {
            if (IsDisposed || !Editable || Develop.AllReadOnly || filename != FileName || !HasFileName()) { return; }
            var overwrite = FileExists(filename);
            if (overwrite && MessageBox.Show("Vorhandenes Bild ersetzen?", ImageCode.Warnung, "Ersetzen", "Abbruch") != 0) { return; }
            if (IsDisposed || filename != FileName) { return; }

            using var memory = new System.IO.MemoryStream();
            bmp.Save(memory, ImageFormat.Png);
            var result = WriteAllBytes(filename, memory.ToArray(), false, overwrite);
            if (result.IsFailed) {
                MessageBox.Show($"Fehler beim Speichern des Bildes: {result.FailedReason}");
                return;
            }

            if (!IsDisposed && filename == FileName) { SetBitmap(bmp); }
        } catch (Exception ex) {
            MessageBox.Show($"Fehler beim Speichern des Bildes: {ex.Message}");
        } finally {
            if (bmp != _bitmap) { bmp.Dispose(); }
        }
    }

    #endregion
}
