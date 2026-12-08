// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.BlueTableDialogs;
using BlueControls.Controls.ConnectedFormula;
using BlueControls.ControlStrategies;
using BlueControls.Designer_Support;
using BlueControls.EventArgs;
using BlueControls.TableElements;
using BlueScript.ScriptVariables;
using System.Diagnostics;

namespace BlueControls.Controls;

[Designer(typeof(BasicDesigner))]
public partial class FlexiControlForFilter : GenericControlReciverSender, IHasSettings, IHasFieldVariable, IAutoNext {

    #region Fields

    private const int MaxRecentFilterEntries = 20;
    private Renderer.Renderer _renderer;

    #endregion

    #region Constructors

    public FlexiControlForFilter(ColumnItem? filterColumn, CaptionPosition defaultCaptionPosition, FlexiFilterDefaultOutput emptyInputBehavior, FlexiFilterDefaultFilter defaultTextInputFilter, SnapFilterMode einschnappen, bool saveSettings) : base(false, false, false) {
        InitializeComponent();

        Size = new Size(204, 24);
        FilterSingleColumn = filterColumn;
        f.ShowInfoWhenDisabled = true;
        _renderer = TableView.RendererOf(filterColumn, Win11);
        Standard_bei_keiner_Eingabe = emptyInputBehavior;
        Filterart_Bei_Texteingabe = defaultTextInputFilter;
        DefaultCaptionPosition = defaultCaptionPosition;
        Einschnappen = einschnappen;
        SavesSettings = saveSettings;
    }

    #endregion

    #region Properties

    [DefaultValue(false)]
    public bool AutoNext { get; init; }

    /// <summary>
    /// Da die CaptionPosition von dem Steuerelement bei Bedarf geändert wird,
    /// muss ein Defaultwert angegeben werden - wie es normalerweise auszusehen hat.
    /// </summary>
    public CaptionPosition DefaultCaptionPosition { get; }

    /// <summary>
    /// Wann das Textfeld zu einem Knopf einschnappt.
    /// </summary>
    public SnapFilterMode Einschnappen { get; } = SnapFilterMode.Wenn_Vorhanden;

    public string FieldName {
        get {
            if (GeneratedFrom is not IHasFieldVariable efpi) { return string.Empty; }
            return efpi.FieldName;
        }
    }

    public FlexiFilterDefaultFilter Filterart_Bei_Texteingabe { get; } = FlexiFilterDefaultFilter.Textteil;

    [Browsable(false)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public ColumnItem? FilterSingleColumn { get; private set; }

    /// <summary>
    /// Bei True werden die zuletzt eingegebenen Werte auf Festplatte gespeichert und geladen.
    /// </summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool SavesSettings { get; internal init; }

    public List<string> Settings { get; } = [];
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool SettingsLoaded { get; set; }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string SettingsManualFilename { get; set; } = string.Empty;
    public FlexiFilterDefaultOutput Standard_bei_keiner_Eingabe { get; } = FlexiFilterDefaultOutput.Alles_Anzeigen;
    public bool UsesSettings => true;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string Value {
        get => f.Value;
        set => f.Value = value;
    }

    #endregion

    #region Methods

    public ScriptVariable? GetFieldVariable() {
        if (FilterSingleColumn is { } c) {
            var fn = FieldName;

            if (!string.IsNullOrEmpty(fn)) {
                return RowItem.CellToVariable(fn, c.ScriptType, Value, false, "Feld im Formular");
            }
        }

        return null;
    }

    public override void Invalidate_FilterInput() {
        base.Invalidate_FilterInput();
        HandleChangesNow();
    }

    public void SetValueFromVariable(ScriptVariable v) => Value = v.ValueForCell;

    /// <summary>
    /// Fasst eine verlorene Spalte nach: Die Ausgangs-Tabelle wird aktiv erneut
    /// aufgelöst und das Control invalidiert; heilt die Auflösung, übernimmt das
    /// passive Nachfassen die Spalte. Die Tick-Logik ruft dies nur für sichtbare
    /// Controls — unsichtbare Elemente laden nicht nach.
    /// </summary>
    public void CheckFilterColumn() {
        if (IsDisposed || f is null) { return; }
        if (FilterSingleColumn is { IsDisposed: false } ok && ok.Table is { IsDisposed: false }) { return; }

        if (GeneratedFrom is OutputFilterPadItem quelle && quelle.TableOutput_Nachfassen() is { IsDisposed: false }) {
            Invalidate_FilterInput();
        }
    }

    protected override void Dispose(bool disposing) {
        base.Dispose(disposing);

        if (disposing) {
            f?.Dispose();
            f = null;
        }
    }

    protected override void HandleChangesNow() {
        if (IsDisposed || f is null) { return; }

        base.HandleChangesNow();

        if (FilterInputChangedHandled) { return; }

        DoInputFilter(null, false);

        var filterSingle = FilterInput?[FilterSingleColumn];
        UpdateFilterData(filterSingle);
    }

    protected override void OnCreateControl() {
        base.OnCreateControl();
        F_ValueChanged(this, System.EventArgs.Empty);
    }

    protected override void OnQuickInfoChanged() {
        if (IsDisposed || f is null) { return; }
        base.OnQuickInfoChanged();
        f.QuickInfo = QuickInfo;
    }

    private void AutoFilter_FilterCommand(object? sender, FilterCommandEventArgs e) {
        if (e.Command != "Filter") {
            UpdateFilterData(null);
        } else {
            UpdateFilterData(e.Filter);
        }
    }

    private void Cbx_DropDownShowing(object? sender, System.EventArgs e) {
        if (SavesSettings) {
            this.LoadSettingsFromDisk(false);
            var nr = 0;
            var f2 = FilterHash();
            var recentItems = new List<ListItem>();

            for (var z = Settings.Count - 1; z >= 0 && nr < MaxRecentFilterEntries; z--) {
                var x = Settings[z].SplitAndCutBy("|");
                if (x.GetUpperBound(0) > 0 && !string.IsNullOrEmpty(x[1]) && f2 == x[0]) {
                    var show = (nr + 1).ToString3() + ": " + x[1];
                    var it = new TextListItem(show, x[1], null, false, true, string.Empty, nr.ToString3());
                    recentItems.Add(it);
                    nr++;
                }
            }
            if (nr > 0) {
                f.ListItems = recentItems;
                f.RemoveAllowed = true;
                return;
            }
        }

        f.RemoveAllowed = false;

        if (FilterSingleColumn is null) {
            f.ListItems = [ItemOf("Keine Spalte angegeben.", "|~", ImageCode.Kreuz, false)];
            return;
        }

        var listFilterString = AutoFilter.Autofilter_ItemList(FilterSingleColumn, FilterInput, null, true);
        if (listFilterString.Count == 0) {
            f.ListItems = [ItemOf("Keine (weiteren) Einträge vorhanden", "|~", ImageCode.Kreuz, false)];
        } else if (listFilterString.Count < 200) {
            f.ListItems = ItemsOf(listFilterString, FilterSingleColumn, _renderer).ToList();
        } else {
            f.ListItems = [ItemOf("Zu viele Einträge", "|~", ImageCode.Kreuz, false)];
        }
    }

    private void Cbx_ItemRemoved(object? sender, ListItemEventArgs e) => this.SettingsRemoveValue($"{FilterHash()}|{e.Item.KeyName}");

    private void F_ExecuteCommand(object? sender, System.EventArgs e) {
        var filterSingle = FilterInput?[FilterSingleColumn];

        if (filterSingle is null) {
            Invalidate_FilterOutput();
            f.Value = string.Empty;
            UpdateFilterData(null);
            return;
        }

        if (f.CaptionPosition == CaptionPosition.ohne) {
            Invalidate_FilterOutput();
            return;
        }

        if (FilterSingleColumn is not { IsDisposed: false } c) { return; }

        var autofilter = new AutoFilter(c, FilterInput, null, Width, _renderer);
        var p = PointToScreen(Point.Empty);
        autofilter.Position_LocateToPosition(p with { Y = p.Y + Height });
        autofilter.Show();
        autofilter.FilterCommand += AutoFilter_FilterCommand;
        Develop.Debugprint_BackgroundThread();
    }

    private void F_NavigateToNext(object? sender, NavigationDirectionEventArgs e) {
        if (AutoNext) { NextControl(e.Direction); }
    }

    /// <summary>
    /// Reicht den Fokus an das werttragende Control der Strategie weiter.
    /// </summary>
    protected override void FocusInput() {
        if (f is not null && f.Strategy.Control is { CanFocus: true }) {
            f.Strategy.Focus();
            return;
        }
        base.FocusInput();
    }

    private void F_ValueChanged(object sender, System.EventArgs e) {
        if (IsDisposed || f is null) { return; }

        if (FilterSingleColumn?.Table is not { IsDisposed: false }) {
            UpdateFilterData(null);
            return;
        }

        var filterSingleo = FilterOutput?[FilterSingleColumn];

        var currentValue = filterSingleo is not null ? string.Join('\r', filterSingleo.SearchValue) : string.Empty;

        if (currentValue == f.Value) { return; }

        var _filterOrigin = filterSingleo?.Origin ?? string.Empty;

        FilterItem? filterSingle;
        if (string.IsNullOrEmpty(f.Value)) {
            filterSingle = null;
        } else {
            if (f.WasValueClicked()) {
                filterSingle = new FilterItem(FilterSingleColumn, FilterType.Istgleich_ODER_GroßKleinEgal, f.Value, _filterOrigin);
            } else {
                filterSingle = Filterart_Bei_Texteingabe == FlexiFilterDefaultFilter.Textteil
                    ? new FilterItem(FilterSingleColumn, FilterType.Instr_GroßKleinEgal, f.Value, _filterOrigin)
                    : new FilterItem(FilterSingleColumn, FilterType.Istgleich_ODER_GroßKleinEgal, f.Value, _filterOrigin);
            }
        }

        if (filterSingle is not null && filterSingleo is not null && filterSingle.Equals(filterSingleo)) { return; }

        var strategyBefore = f.Strategy;
        UpdateFilterData(filterSingle);
        if (Einschnappen != SnapFilterMode.Niemals && !strategyBefore.IsCommandButton && f.Strategy.IsCommandButton) {
            NextControl(NavigationDirection.Next);
        }
    }

    private void GenerateQickInfoText(FilterItem? filterSingle) {
        if (FilterSingleColumn is not { IsDisposed: false }) {
            QuickInfo = string.Empty;
            return;
        }

        #region QuickInfo erstellen

        var qi = RowTableElement.QuickInfoText(FilterSingleColumn, string.Empty);

        if (filterSingle is not null) {
            if (string.IsNullOrEmpty(qi)) {
                QuickInfo = "<b><u>Filter:</u></b><br>" + filterSingle.ReadableText().CreateHtmlCodes();
            } else {
                QuickInfo = "<b><u>Filter:</u></b><br>" + filterSingle.ReadableText().CreateHtmlCodes() +
                            "<br><br><b>Info:</b><br>" + qi;
            }
        } else {
            if (!string.IsNullOrEmpty(qi)) {
                QuickInfo = "<b>Info:</b><br>" + qi;
            } else {
                QuickInfo = string.Empty;
            }
        }

        #endregion
    }

    private bool MustMenu() {
        if (FilterSingleColumn is null) { return false; }
        return FilterSingleColumn.FilterOptions.HasFlag(FilterOptions.OnlyAndAllowed) ||
                         FilterSingleColumn.FilterOptions.HasFlag(FilterOptions.OnlyOrAllowed);
    }

    private void SetupButton(CaptionPosition captionPos) {
        var filterSingle = FilterInput?[FilterSingleColumn];

        string buttonText;
        if (captionPos == CaptionPosition.ohne && filterSingle is not null) {
            buttonText = filterSingle.ReadableText();
        } else if (filterSingle is { SearchValue.Count: > 0 } && !string.IsNullOrEmpty(filterSingle.SearchValue[0])) {
            buttonText = LanguageTool.DoTranslate("wählen ({0})", true, filterSingle.SearchValue.Count.ToString1());
        } else {
            buttonText = LanguageTool.DoTranslate("Gewählt: " + f.Value);
            GenerateQickInfoText(null);
        }

        f.CaptionPosition = captionPos;
        f.ControlStrategy = CommandButtonControlStrategy.ClassId;

        if (f.Strategy is CommandButtonControlStrategy button) {
            button.ButtonCaption = buttonText;
            button.ButtonImageCode = captionPos == CaptionPosition.ohne && filterSingle is not null ? "Trichter|16||1" : "Trichter|16";
        }

        f.Translate = false;

        if (captionPos != CaptionPosition.ohne) {
            f.Caption = buttonText;
        }
    }

    private bool TextEntryAllowed() {
        if (FilterSingleColumn is null) { return false; }
        return FilterSingleColumn.FilterOptions.HasFlag(FilterOptions.TextFilterEnabled);
    }

    /// <summary>
    /// Prüft, ob der Text die maximale Textlänge der Spalte erreicht hat.
    /// </summary>
    private static bool MaxTextLengthReached(string value, ColumnItem column) => column.MaxTextLineLength > 0 && value.Length >= column.MaxTextLineLength;

    private void UpdateFilterData(FilterItem? filterSingle) {
        if (IsDisposed || f is null) { return; }

        #region Spalte nachfassen

        // Wurde das Control erzeugt, bevor sich die Ausgangs-Tabelle auflösen ließ,
        // trägt es null oder eine verworfene Spalte. Ist die Tabelle inzwischen
        // geladen, wird die Spalte passiv übernommen — ohne Nachladen.
        if (FilterSingleColumn is not { IsDisposed: false } haltbareSpalte || haltbareSpalte.Table is not { IsDisposed: false }) {
            if (GeneratedFrom is OutputFilterPadItem quelle && quelle.Column_WhenLoaded is { IsDisposed: false } neueSpalte) {
                FilterSingleColumn = neueSpalte;
                _renderer = TableView.RendererOf(neueSpalte, Win11);
            }
        }

        #endregion

        #region Endlosschleifen abfangen

        var stackTrace = new StackTrace();
        if (stackTrace.FrameCount > 100) {
            f.DisabledReason = "Interner Fehler\r\nEndlosschleife abgefangen.";
            f.Caption = "Interner Fehler";
            f.ControlStrategy = TextControlStrategy.ClassId;
            FilterOutput.ChangeTo(new FilterItem(FilterSingleColumn?.Table, string.Empty));
            Invalidate_FilterOutput();
            return;
        }

        #endregion

        #region Wenn keine Spalte vorhanden, Fehler machen

        if (FilterSingleColumn?.Table is not { IsDisposed: false } tb) {
            string grund;
            if (FilterSingleColumn is null) {
                grund = GeneratedFrom is OutputFilterPadItem quelle ? quelle.ColumnFehler() : "Keine Spalte bekannt.";
            } else if (FilterSingleColumn.Table is null) {
                grund = "Die Spalte wurde verworfen.";
            } else {
                grund = "Die Tabelle wurde verworfen.";
            }

            f.DisabledReason = "Bezug zum Filter verloren.\r\n" + grund;
            f.Caption = "?";
            f.ControlStrategy = TextControlStrategy.ClassId;
            QuickInfo = string.Empty;
            f.Value = string.Empty;
            Invalidate_FilterOutput();
            return;
        }

        #endregion

        #region Wenn Ausgangsfilter Disposed ist, Fehler machen

        if (FilterOutput.IsDisposed) {
            f.DisabledReason = "Ausgangsfilter verworfen.";
            f.Caption = "?";
            f.ControlStrategy = TextControlStrategy.ClassId;
            return;
        }

        #endregion

        DoInputFilter(null, false);

        using var fic = FilterInput?.Clone("UpdateFilterData") as FilterCollection ??
                       new FilterCollection(tb, "UpdateFilterData");

        if (filterSingle is null || filterSingle.SearchValue.Count == 0) {
            if (Standard_bei_keiner_Eingabe == FlexiFilterDefaultOutput.Nichts_Anzeigen) {
                fic.RemoveOtherAndAdd(new FilterItem(FilterSingleColumn, FilterType.AlwaysFalse, string.Empty, string.Empty));
            } else {
                fic.Remove(FilterSingleColumn);
            }
        } else {
            fic.RemoveOtherAndAdd(filterSingle);
        }

        FilterOutput.ChangeTo(fic);

        if (FilterOutput.Table is Table tbo && SavesSettings && tbo.Row.Count > 30) {
            this.LoadSettingsFromDisk(false);

            if (Filterart_Bei_Texteingabe == FlexiFilterDefaultFilter.Istgleich && FilterOutput?.Rows.Count > 0) {
                var toAdd = $"{FilterHash()}|{f.Value}";
                this.SettingsAdd(toAdd);
            }
        }

        var nf = FilterOutput?[FilterSingleColumn];

        var nvalue = nf is not null ? string.Join('\r', nf.SearchValue) : string.Empty;
        var _filterOrigin = nf?.Origin ?? string.Empty;

        if (IsDisposed || f is null) { return; }

        f.Value = nvalue;

        GenerateQickInfoText(filterSingle);
        if (IsDisposed || f is null) { return; }
        f.DisabledReason = !string.IsNullOrEmpty(_filterOrigin) ? $"<b>Dieser Filter wurde automatisch gesetzt:</b>\r\n{_filterOrigin}" : string.Empty;

        if (MustMenu()) {
            SetupButton(DefaultCaptionPosition);
            f.Value = nvalue;
            return;
        }

        var showDelFilterButton = false;

        if (filterSingle is not null) {
            if (filterSingle.SearchValue.Count > 1) { showDelFilterButton = true; }
            if (filterSingle.FilterType == FilterType.Istgleich_MultiRowIgnorieren) { showDelFilterButton = true; }
            if (filterSingle.FilterType == FilterType.Ungleich_MultiRowIgnorieren) { showDelFilterButton = true; }

            if (Einschnappen != SnapFilterMode.Niemals && !showDelFilterButton && filterSingle.SearchValue.Count == 1 && filterSingle.Column is { IsDisposed: false } column) {
                if (Einschnappen == SnapFilterMode.Wenn_Format_Stimmt) {
                    showDelFilterButton = f.Value.IsFormat(column, column.MultiLine) is { Length: 0 };
                } else if (Einschnappen == SnapFilterMode.Maximallänge_erreicht) {
                    showDelFilterButton = MaxTextLengthReached(f.Value, column);
                } else if (Einschnappen == SnapFilterMode.Wenn_Format_Stimmt_UND_Maximallänge_erreicht) {
                    showDelFilterButton = f.Value.IsFormat(column, column.MultiLine) is { Length: 0 } && MaxTextLengthReached(f.Value, column);
                } else if (Einschnappen == SnapFilterMode.Wenn_Format_Stimmt_ODER_Maximallänge_erreicht) {
                    showDelFilterButton = f.Value.IsFormat(column, column.MultiLine) is { Length: 0 } || MaxTextLengthReached(f.Value, column);
                } else if (filterSingle.FilterType is not FilterType.Instr_GroßKleinEgal and not FilterType.BeginntMit) {
                    using var fc = new FilterCollection(filterSingle, "Contents Ermittlung");

                    if (filterSingle.Table?.Column.ChunkValueColumn is { IsDisposed: false } spc &&
                        spc != FilterSingleColumn &&
                        fic[spc] is { } fis) {
                        fc.Add(fis);
                    }

                    showDelFilterButton = fc.Rows.Count > 0;
                }
            }

            if (showDelFilterButton) {
                if (IsDisposed || f is null) { return; }
                SetupButton(CaptionPosition.ohne);
                f.Value = nvalue;
                return;
            }
        }

        if (filterSingle is not null) {
            if (filterSingle is { FilterType: FilterType.Instr_GroßKleinEgal, SearchValue.Count: 1 } || Filterart_Bei_Texteingabe == FlexiFilterDefaultFilter.Istgleich) {
                nvalue = filterSingle.SearchValue[0];
            }
        }

        if (!FilterSingleColumn.AutoFilterSymbolPossible()) {
            f.ControlStrategy = TextControlStrategy.ClassId;
            f.DisabledReason = "Kein Filter erlaubt";
            return;
        }

        if (IsDisposed || f is null) { return; }

        f.CaptionPosition = DefaultCaptionPosition;
        f.Caption = FilterSingleColumn.ReadableText() + ":";
        f.ControlStrategy = ComboBoxControlStrategy.ClassId;
        f.TextInputAllowed = TextEntryAllowed();
        f.RaiseChangeDelay = 1;
        f.ListItems = [ItemOf("Keine weiteren Einträge vorhanden", "|~")];

        if (FilterInput?.HasAlwaysFalse() ?? false) {
            f.DisabledReason = "Bitte vorherhige Felder richtig befüllen,\r\ndann gehts auch hier weiter.";
            return;
        }

        f.Value = nvalue;
    }

    #endregion
}
