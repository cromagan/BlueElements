// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.Controls;
using BlueControls.EventArgs;
using BlueControls.MarkRenderer;
using BlueTable.Interfaces;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace BlueControls.ControlStrategies;

/// <summary>
/// Einfaches Textfeld zur freien Eingabe von Text.
/// </summary>
public class TextBoxControlStrategy : ControlStrategy {

    #region Fields

    /// <summary>
    /// JSON-Keys innerhalb von ControlStrategyParameter.
    /// </summary>
    public const string SpellCheckingEnabledKey = "spellcheckingenabled";

    public const string TextFormatingAllowedKey = "textformatingallowed";

    private TextBox? _control;

    #endregion

    #region Properties

    public static string ClassId => "Textbox";

    public override string KeyName => ClassId;

    /// <summary>
    /// Wenn gewählt, wird der Text auf Schreibfehler geprüft und gefundene Stellen werden unterstreicht.
    /// </summary>
    public bool SpellCheckingEnabled {
        get;
        set {
            if (IsDisposed || field == value) { return; }
            field = value;
            ControlStrategyParameter.Set(SpellCheckingEnabledKey, value);
            if (IsEventsSuppressed) { return; }
            OnDoUpdateSideOptionMenu();
            ApplyStyle();
        }
    }

    public override bool SupportsTextEdit => true;
    public override bool SupportsWordHighlighting => true;

    /// <summary>
    /// Wenn gewählt, kann der Benutzer den Text gestalten, z. B. fett, kursiv oder farbig.
    /// </summary>
    public bool TextFormatingAllowed {
        get;
        set {
            if (IsDisposed || field == value) { return; }
            field = value;
            ControlStrategyParameter.Set(TextFormatingAllowedKey, value);
            if (IsEventsSuppressed) { return; }
            OnDoUpdateSideOptionMenu();
            ApplyStyle();
        }
    }

    protected override System.Windows.Forms.Control? ControlCore => _control;

    #endregion

    #region Methods

    public override List<GenericControl> GetProperties(int widthOfControl)
        => [.. base.GetProperties(widthOfControl),
            new FlexiControlForProperty<bool>(() => SpellCheckingEnabled, "Rechtschreibprüfung"),
            new FlexiControlForProperty<bool>(() => TextFormatingAllowed, "Formatierung erlauben")];

    public override async Task HighlightWordsAsync(IReadOnlyList<string> words, string ownWord, CancellationToken cancellationToken) {
        if (_control is not { IsDisposed: false } txb) { return; }
        cancellationToken.ThrowIfCancellationRequested();

        string ReadText() => txb.Text;
        var initT = txb.InvokeRequired ? await txb.InvokeAsync(ReadText, cancellationToken) : txb.Text;
        List<(string Type, int First, int Last)> matches = [];

        void FindMatches() {
            foreach (var thisWord in words) {
                var cap = 0;
                while (cap < initT.Length) {
                    cancellationToken.ThrowIfCancellationRequested();
                    var fo = initT.IndexOfWord(thisWord, cap, RegexOptions.IgnoreCase);
                    if (fo < 0) { break; }

                    cap = fo + thisWord.Length;
                    var type = string.Equals(thisWord, ownWord, StringComparison.OrdinalIgnoreCase) ? MyOwnMarkRenderer.Type : OtherRowMarkRenderer.Type;
                    matches.Add((type, fo, cap - 1));
                }
            }
        }

        void ApplyMatches() {
            if (cancellationToken.IsCancellationRequested || txb.IsDisposed || txb != _control || txb.Text != initT) { return; }

            txb.Unmark(MyOwnMarkRenderer.Type);
            txb.Unmark(OtherRowMarkRenderer.Type);
            foreach (var match in matches) {
                txb.Mark(match.Type, match.First, match.Last);
            }
            txb.Invalidate();
        }

        if (initT.Length > 0 && words.Count > 0) { await Task.Run(FindMatches, cancellationToken); }
        if (txb.InvokeRequired) {
            await txb.InvokeAsync(ApplyMatches, cancellationToken);
        } else {
            ApplyMatches();
        }
    }

    /// <summary>
    /// Kürzt einzeilig die Höhe auf das 2,5-Fache der Zeilenhöhe. Reicht die
    /// Höhe für den Text nicht, wächst die Breite um SliderSize, damit der
    /// vertikale Scrollbalken außerhalb der Zelle liegt. Fehlt dafür am
    /// rechten Rand der Platz, bleibt die volle Zellhöhe erhalten und der
    /// Balken liegt in der Zelle.
    /// </summary>
    public override Rectangle CalculateRequiredBounds(Rectangle bounds, Rectangle visibleArea) {
        var required = base.CalculateRequiredBounds(bounds, visibleArea);

        if (_control is not { IsDisposed: false } c) { return required; }

        // Einzeilig: Höhe auf das 2,5-Fache der Zeilenhöhe begrenzen.
        var shortened = MultiLine
            ? required
            : new Rectangle(required.Location, new Size(required.Width, Math.Min(required.Height, MaxSingleLineFillHeight)));

        if (!c.NeedsVerticalScrollbar(shortened.Size)) { return shortened; }

        // Text passt nicht: Platz für den Balken außerhalb der Zelle vorhanden,
        // sonst volle Zellhöhe, damit der Balken in der Zelle liegen kann.
        if (shortened.Right + ZoomPad.SliderSize <= visibleArea.Right) {
            return new Rectangle(shortened.Location, new Size(shortened.Width + ZoomPad.SliderSize, shortened.Height));
        }

        return required;
    }

    public override string ReadableText() => "Textfeld";

    public override void SubscribeEvents() {
        _control?.TextChanged += ValueChanged_TextBox;
        _control?.NavigateToNext += Control_NavigateToNext;
        _control?.EnterKey += Control_EnterKey;
        _control?.EscKey += Control_EscKey;
        _control?.TabKey += Control_TabKey;
        _control?.LostFocus += Control_LostFocus;
    }

    public override QuickImage? SymbolForReadableText() => QuickImage.Get(ImageCode.Textfeld);

    public override void UnsubscribeEvents() {
        _control?.TextChanged -= ValueChanged_TextBox;
        _control?.NavigateToNext -= Control_NavigateToNext;
        _control?.EnterKey -= Control_EnterKey;
        _control?.EscKey -= Control_EscKey;
        _control?.TabKey -= Control_TabKey;
        _control?.LostFocus -= Control_LostFocus;
    }

    protected override void ApplyStyle() {
        _control?.CustomContextMenuItems = CustomContextMenuItems;
        _control?.RaiseChangeDelay = RaiseChangeDelay;
        _control?.GetStyleFrom(this);
        _control?.CustomVocabulary = CustomVocabulary;
        _control?.Suffix = Suffix;
        _control?.OpticalReplace = OpticalReplace;
        _control?.SpellCheckingEnabled = SpellCheckingEnabled;
        _control?.TextFormatingAllowed = TextFormatingAllowed;
        _control?.MultiLine = MultiLine;
        _control?.Verhalten = ParentHeight > 20.CanvasToControl(Zoom)
            ? SteuerelementVerhalten.Scrollen_mit_Textumbruch
            : SteuerelementVerhalten.Scrollen_ohne_Textumbruch;
        _control?.QuickInfo = QuickInfo;
        _control?.Zoom = Zoom;
    }

    protected override void CreateControlCore() => _control = new TextBox();

    protected override void ForceWriteBackValue() {
        if (_control is not { IsDisposed: false } c) { return; }
        Value = c.Text;
    }

    protected override void ReadParameters(JsonObject json) {
        base.ReadParameters(json);
        SpellCheckingEnabled = json.GetBool(SpellCheckingEnabledKey, SpellCheckingEnabled);
        TextFormatingAllowed = json.GetBool(TextFormatingAllowedKey, TextFormatingAllowed);
    }

    protected override void SetValueToControlInternal(string value) => _control?.Text = value;

    private void Control_EnterKey(object? sender, System.EventArgs e) => OnEnterKey();

    private void Control_EscKey(object? sender, System.EventArgs e) => OnEscKey();

    private void Control_LostFocus(object? sender, System.EventArgs e) => OnLostFocus();

    private void Control_NavigateToNext(object? sender, NavigationDirectionEventArgs e) => OnNavigateToNext(e.Direction);

    private void Control_TabKey(object? sender, System.EventArgs e) => OnTabKey();

    private void ValueChanged_TextBox(object? sender, System.EventArgs e) => ForceWriteBackValue();

    #endregion
}
