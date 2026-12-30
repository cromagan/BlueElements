// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.Controls;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace BlueControls.Renderer;

public abstract class Renderer : ParseableItem, IReadableText, IHasQuickInfo, ISimpleEditor {

    #region Fields

    public static readonly AssemblyAwareCache<Renderer> AllRenderers = new();

    internal static readonly Renderer Bool = new ImageAndTextRenderer("+|Häkchen\r\no|Kreis2\r\n-|Kreuz");
    internal static readonly Renderer Default = new ImageAndTextRenderer();
    private static readonly ConcurrentCache<(string Renderer, string Content, TranslationType Translation, ShortenStyle Style), string> Replaced = new(1000);
    private static readonly ConcurrentCache<(string Renderer, string Content, TranslationType Translation), Size> Sizes = new(1000);
    private static readonly ConcurrentCache<(string Renderer, string Content, TranslationType Translation, int Width), Size> SizesAtWidth = new(2000);
    private BlueFont? _font;

    #endregion

    #region Constructors

    protected Renderer() : this(false) { }

    protected Renderer(bool readOnly) => ReadOnly = readOnly;

    #endregion

    #region Events

    public event EventHandler? DoUpdateSideOptionMenu;

    #endregion

    #region Properties

    public string QuickInfo => Summary(GetType());
    public bool ReadOnly { get; }

    public string SheetStyle {
        get;
        set {
            if (field == value) { return; }
            if (ReadOnly) { Develop.DebugPrint_ReadOnly(); return; }
            field = value;
            _font = null;
            OnPropertyChanged();
        }
    } = Win11;

    #endregion

    #region Methods

    public Size ContentSize(string content, TranslationType translate) {
        // Auch leere Zellen können eine feste Höhe haben.
        var key = (TextSizeKey, content, translate);
        if (Sizes.TryGetValue(key, out var size)) { return size; }
        size = CalculateContentSize(content, translate);
        Sizes.TryAdd(key, size);
        return size;
    }

    /// <summary>
    /// Berechnet die Inhaltsgröße mit den Zeilenumbrüchen der aktuellen Canvas-Breite.
    /// </summary>
    public Size ContentSizeAtWidth(string content, TranslationType translate, int canvasWidth) {
        var key = (TextSizeKey, content, translate, canvasWidth);
        if (SizesAtWidth.TryGetValue(key, out var size)) { return size; }
        size = CalculateContentSizeAtWidth(content, translate, canvasWidth);
        SizesAtWidth.TryAdd(key, size);
        return size;
    }

    public abstract void Draw(Graphics gr, string content, RowItem? affectingRow, Rectangle drawingAreaControl, TranslationType translate, Alignment align, float zoom, Design design, States state);

    public abstract List<GenericControl> GetProperties(int widthOfControl);

    public override List<string> ParseableItems() {
        List<string> result = [.. base.ParseableItems()];

        return result;
    }

    public override bool ParseFinished() {
      var t =  base.ParseFinished();
        TextSizeKey = null;
        return t;
    }

    public override bool ParseThis(string key, string value) {
        switch (key) {
            case "style":
                // Ignoriert — SheetStyle wird vom übergeordneten Element (z.B. TableView) gesetzt
                return true;
        }
        return true;   // Immer true. So kann gefahrlos hin und her geschaltet werden und evtl. Werte aus anderen Renderen benutzt werden.
    }

    public abstract string ReadableText();

    public abstract QuickImage? SymbolForReadableText();

    public string ValueReadable(string content, ShortenStyle style, TranslationType translate) {
        if (string.IsNullOrEmpty(content)) { return string.Empty; }

        var key = (TextSizeKey, content, translate, style);
        if (Replaced.TryGetValue(key, out var text)) { return text; }
        text = CalculateValueReadable(content, style, translate);
        Replaced.TryAdd(key, text);
        return text;
    }

    protected abstract Size CalculateContentSize(string content, TranslationType doOpticalTranslation);

    /// <summary>
    /// Einzeilige Renderer verwenden unabhängig von der Spaltenbreite dieselbe Inhaltsgröße.
    /// </summary>
    protected virtual Size CalculateContentSizeAtWidth(string content, TranslationType doOpticalTranslation, int canvasWidth) => ContentSize(content, doOpticalTranslation);

    protected abstract string CalculateValueReadable(string content, ShortenStyle style, TranslationType doOpticalTranslation);

    protected BlueFont GetFont() {
        _font ??= Skin.GetBlueFont(SheetStyle, PadStyles.Standard);
        return _font;
    }

    protected BlueFont GetFont(float additionalScale) => Math.Abs(1 - additionalScale) < DefaultTolerance ? GetFont() : GetFont().Scale(additionalScale);

    protected BlueFont GetFont(float additionalScale, Design design, States state) {
        var baseFont = GetFont(additionalScale);
        if (state == States.Standard) { return baseFont; }
        var skinFont = Skin.GetBlueFont(design, state);
        return BlueFont.Get(baseFont.FontName, baseFont.Size, baseFont.Bold, baseFont.Italic, baseFont.Underline, baseFont.StrikeOut, skinFont.ColorMain, baseFont.ColorOutline, baseFont.ColorBack);
    }

    protected void OnDoUpdateSideOptionMenu() => DoUpdateSideOptionMenu?.Invoke(this, System.EventArgs.Empty);

    protected override void OnPropertyChanged([CallerMemberName] string propertyName = "unknown") {
        TextSizeKey = null;
        base.OnPropertyChanged(propertyName);
    }

    /// <summary>
    /// Unterscheidet Renderer, Einstellungen und Schriftstile im Cache.
    /// </summary>
    [AllowNull]
    private string TextSizeKey { get => field ??= SheetStyle.Length + ":" + SheetStyle + ParseableItems().FinishParseable(); set; }

    #endregion
}