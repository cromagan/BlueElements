// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

namespace BlueControls.ListItems;

public class LayoutPreviewListItem : ListItem {

    #region Fields

    private const int ConstBadgeHPad = 6;
    private const int ConstBadgeVPad = 2;
    private const int ConstPadding = 8;
    private const int ConstTopPadding = 4;
    private Bitmap? _tmpBmp;
    private int _previewVersion;

    #endregion

    #region Constructors

    public LayoutPreviewListItem(CollectionPadItem page) : base(page.KeyName, true) {
        Caption = page.Caption;
        Page = page;
    }

    #endregion

    #region Properties

    public string Caption { get; }

    public CollectionPadItem Page { get; }

    #endregion

    #region Methods

    public override int HeightInControl(ListBoxAppearance style, int columnWidth, Design itemdesign) {
        var size = Page.IsDisposed ? Size.Empty : Page.PreviewSize(300, out _);
        var sc = size.Width > 0 ? Math.Min(1, (float)size.Height / size.Width) : 1f;
        var badgeH = (int)Math.Ceiling(BadgeSize().Height);
        return (int)(sc * (columnWidth - ConstPadding * 2)) + ConstTopPadding + badgeH * 2 / 3 + ConstPadding;
    }

    protected override Size ComputeUntrimmedCanvasSize(Design itemdesign) =>
        new(300, HeightInControl(default, 300, itemdesign) + ConstTopPadding + ConstPadding);

    protected override void Dispose(bool disposing) {
        if (disposing) {
            RemovePic();
        }
        base.Dispose(disposing);
    }

    protected override void DrawExplicit(Graphics gr, Rectangle visibleAreaControl, RectangleF positionControl, Design itemdesign, States state, bool drawBorderAndBack, bool translate, float offsetX, float offsetY, float zoom) {
        if (_tmpBmp is null || _previewVersion != Page.Version) { GeneratePic(); }

        if (drawBorderAndBack) {
            Skin.Draw_Back(gr, itemdesign, state, positionControl.ToRect(), null, false);
        }

        // Weißes Vorschaufeld: oben Platz für das zu 2/3 darüber stehende Titel-Badge plus Top-Padding.
        var badge = BadgeSize();
        var topOffset = ConstTopPadding + badge.Height * 2f / 3f;
        var previewArea = new RectangleF(
            positionControl.Left + ConstPadding,
            positionControl.Top + topOffset,
            positionControl.Width - ConstPadding * 2,
            positionControl.Height - topOffset - ConstPadding);

        gr.FillRectangle(Brushes.White, previewArea);

        var imgRect = RectangleF.Empty;

        if (_tmpBmp is not null) {
            var sc = (float)Math.Min(previewArea.Width / (double)_tmpBmp.Width, previewArea.Height / (double)_tmpBmp.Height);
            var imgW = _tmpBmp.Width * sc;
            var imgH = _tmpBmp.Height * sc;
            imgRect = new RectangleF(
                previewArea.Left + (previewArea.Width - imgW) / 2,
                previewArea.Top + (previewArea.Height - imgH) / 2,
                imgW, imgH);

            gr.DrawImage(_tmpBmp, imgRect, new RectangleF(0, 0, _tmpBmp.Width, _tmpBmp.Height), GraphicsUnit.Pixel);

            gr.DrawRectangle(Pens.DarkGray, imgRect.Left, imgRect.Top, imgRect.Width, imgRect.Height);
        }

        gr.DrawRectangle(Pens.LightGray, previewArea.Left, previewArea.Top, previewArea.Width, previewArea.Height);

        // Titel als Badge mittig über dem Bild, zu 1/3 überlappend und nur so breit wie die Schrift.
        if (!imgRect.IsEmpty) {
            var badgeRect = new RectangleF(
                imgRect.Left + (imgRect.Width - badge.Width) / 2,
                imgRect.Top - badge.Height * 2f / 3f,
                badge.Width,
                badge.Height);

            Skin.Draw_Back(gr, Design.Badge_Caption, States.Standard, badgeRect.ToRect(), null, false);
            Skin.Draw_FormatedText(gr, Caption, null, Alignment.Horizontal_Vertical_Center, badgeRect.ToRect(), Design.Badge_Caption, States.Standard, null, false, false);
            Skin.Draw_Border(gr, Design.Badge_Caption, States.Standard, badgeRect.ToRect());
        }

        if (drawBorderAndBack) {
            Skin.Draw_Border(gr, itemdesign, state, positionControl.ToRect());
        }
    }

    protected override string GetCompareKey() => KeyName;

    private SizeF BadgeSize() {
        var font = Skin.GetBlueFont(Design.Badge_Caption, States.Standard);
        var s = font.MeasureString(Caption);
        return new SizeF(s.Width + ConstBadgeHPad * 2, s.Height + ConstBadgeVPad * 2);
    }

    private void GeneratePic() {
        RemovePic();
        _previewVersion = Page.Version;
        if (!Page.IsDisposed) {
            try {
                _tmpBmp = Page.GeneratePreviewBitmap(300);
            } catch {
                Develop.AbortAppIfStackOverflow();
            }
        }
        _tmpBmp ??= new Bitmap((Bitmap)QuickImage.Get(ImageCode.Warnung, 64));
    }

    internal void RemovePic() {
        _tmpBmp?.Dispose();
        _tmpBmp = null;
    }

    #endregion
}
