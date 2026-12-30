// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.ControlStrategies;
using System.Collections.ObjectModel;
using System.Linq.Expressions;
using System.Windows.Forms;
using Formats = BlueBasics.Classes.Formats;
using Padding = BlueBasics.Structs.Padding;

namespace BlueControls.Controls;

// https://stackoverflow.com/questions/724143/how-do-i-create-a-delegate-for-a-net-property
// http://peisker.net/dotnet/propertydelegates.htm
// http://geekswithblogs.net/akraus1/archive/2006/02/10/69047.aspx
public class FlexiControlForProperty<T> : FlexiControl {

    #region Fields

    private readonly Accessor<T>? _accessor;
    private bool _isUpdating;

    #endregion

    #region Constructors

    /// <summary>
    /// Anzeige als Dropdown-Feld
    /// </summary>
    /// <param name="expr"></param>
    /// <param name="list"></param>
    public FlexiControlForProperty(Expression<Func<T>> expr, List<ListItem>? list) : this(expr, list, false) { }

    /// <summary>
    /// Anzeige als Dropdown-Feld mit eigener Beschriftung
    /// </summary>
    public FlexiControlForProperty(Expression<Func<T>> expr, string captionText, List<ListItem>? list) : this(expr, captionText, 1, list, CheckBehavior.MultiSelection, AddType.None, true) { }

    /// <summary>
    /// Anzeige als Dropdown-Feld
    /// </summary>
    /// <param name="expr"></param>
    /// <param name="list"></param>
    /// <param name="texteditAllowed"></param>
    public FlexiControlForProperty(Expression<Func<T>> expr, List<ListItem>? list, bool texteditAllowed) : this(expr, string.Empty, 1, list, CheckBehavior.MultiSelection, AddType.None, true) {
        // Der Basis-Konstruktor hat die Strategy bereits erzeugt,
        // der Setter propagated den Wert an diese weiter.
        TextInputAllowed = texteditAllowed;
    }

    /// <summary>
    /// Je nach Datentyp eine andere Anzeige, mit der angegeben Anzahl an Zeilen.
    /// Listen werden zu Listbox, String zu Textfeldern
    /// </summary>
    /// <param name="expr"></param>
    /// <param name="rowCount"></param>
    ///
    public FlexiControlForProperty(Expression<Func<T>> expr, int rowCount) : this(expr, string.Empty, rowCount, null, CheckBehavior.MultiSelection, AddType.None, true) { }

    /// <summary>
    /// Je nach Datentyp eine andere Anzeige
    /// </summary>
    /// <param name="expr"></param>
    ///
    public FlexiControlForProperty(Expression<Func<T>> expr) : this(expr, string.Empty, 1, null, CheckBehavior.MultiSelection, AddType.None, true) { }

    /// <summary>
    /// Je nach Datentyp eine andere Anzeige
    /// </summary>
    /// <param name="expr"></param>
    /// <param name="captionText"></param>
    public FlexiControlForProperty(Expression<Func<T>> expr, string captionText) : this(expr, captionText, 1, null, CheckBehavior.MultiSelection, AddType.None, true) { }

    public FlexiControlForProperty() : this(null, string.Empty, 1, null, CheckBehavior.MultiSelection, AddType.None, true) { }

    /// <summary>
    /// Je nach Datentyp eine andere Anzeige
    /// </summary>
    public FlexiControlForProperty(Expression<Func<T>>? expr, string captionText, int rowCount, List<ListItem>? allPossibleItems, CheckBehavior checkBehavior, AddType addallowed, bool autoSort) : base() {
        _accessor = new(expr);

        GenFehlerText();

        CaptionPosition = CaptionPosition.Links_neben_dem_Feld;
        ControlStrategy = TextBoxControlStrategy.ClassId;
        Size = new Size(200, 24);

        CheckBehavior = checkBehavior;
        AddAllowed = addallowed;
        AutoSort = autoSort;
        ListItems = allPossibleItems;

        if (string.IsNullOrEmpty(captionText)) {
            var x = _accessor.Name.SplitAndCutBy("__");
            Caption = x[0].Replace('_', ' ') + ":";
        } else {
            Caption = captionText.TrimEnd(':') + ":";
        }

        switch (_accessor) {
            case Accessor<bool>:
                ControlStrategy = YesNoButtonControlStrategy.ClassId;
                var s1 = BlueControls.Controls.Caption.RequiredTextSize(Caption, Design.Caption, Translate, -1);
                Size = new Size(s1.Width + 30, 22);
                break;

            case Accessor<ReadOnlyCollection<string>> when allPossibleItems is null:
                // Freie Regellisten ohne Auswahl-Items als mehrzeiliges Textfeld bearbeiten.
                SetupTypeDependent(_accessor, rowCount, allPossibleItems);
                break;

            case Accessor<List<string>>:
            case Accessor<ReadOnlyCollection<string>>:
                CaptionPosition = CaptionPosition.Über_dem_Feld;
                ControlStrategy = ListBoxControlStrategy.ClassId;
                Size = new Size(200, 16 + (24 * rowCount));
                RaiseChangeDelay = 1;
                TextInputAllowed = false;
                break;

            default: // Alle enums sind ein eigener Typ.... deswegen alles in die Textbox
                SetupTypeDependent(_accessor, rowCount, allPossibleItems);
                break;
        }

        if (Strategy is CommandButtonControlStrategy button) {
            button.ButtonCaption = "bearbeiten";
            button.ButtonImageCode = "Stift|16";
        }

        QuickInfo = _accessor.QuickInfo;
        _accessor.ValueChanged += _accessor_ValueChanged;

        SetValueFromProperty();
        GenFehlerText();

        CheckEnabledState();
    }

    #endregion

    #region Methods

    protected override void Dispose(bool disposing) {
        if (disposing && _accessor is not null) {
            _accessor.ValueChanged -= _accessor_ValueChanged;
            _accessor.Dispose();
        }
        base.Dispose(disposing);
    }

    protected override void OnControlAdded(ControlEventArgs e) {
        CheckEnabledState();
        base.OnControlAdded(e);
    }

    protected override void OnExecuteCommand() {
        base.OnExecuteCommand();
        if (_accessor is not null) {
            object? x = _accessor.Get();

            if (x is IEditable iei) {
                iei.Edit();
            }
        }
    }

    protected override void OnHandleDestroyed(System.EventArgs e) {
        if (_accessor is not Accessor<Table?>) { FillPropertyNow(); }
        base.OnHandleDestroyed(e);
    }

    protected override void OnValueChanged() {
        if (IsDisposed) { return; }
        GenFehlerText();
        FillPropertyNow();
        if (IsDisposed) { return; }
        base.OnValueChanged();
    }

    private static BlueBasics.Formats.Format InputFormatFor(Accessor<T> accessor) {
        switch (accessor) {
            case Accessor<long> or Accessor<int>:
                return Formats.LongFormat.Instance;

            case Accessor<float> or Accessor<double>:
                return Formats.FloatFormat.Instance;

            default:
                return Formats.TextFormat.Instance;
        }
    }

    private void _accessor_ValueChanged(object? sender, System.EventArgs e) {
        if (IsHandleCreated) {
            BeginInvoke(new Action(SetValueFromProperty));
        } else {
            SetValueFromProperty();
        }
    }

    private bool CheckEnabledState() {
        if (DesignMode) {
            DisabledReason = string.Empty;
            return true;
        }

        if (_accessor is null) {
            DisabledReason = "Kein zugehöriges Objekt definiert.";
            return false;
        }

        if (!_accessor.CanWrite) {
            DisabledReason = "Feld kann generell nicht beschrieben werden.";
            return false;
        }
        //if (_alwaysDiabled) {
        //    DisabledReason = "Feld ist schreibgeschützt.";
        //    return false;
        //}
        DisabledReason = string.Empty;
        return true;
    }

    /// <summary>
    /// Schreibt den Wert von Value in das Property Objekt zurück
    /// </summary>
    private void FillPropertyNow() {
        if (IsDisposed) { return; }
        if (!Allinitialized) { return; }
        if (_isUpdating) { return; }
        if (!CheckEnabledState()) { return; }

        if (_accessor is not { CanRead: true } || !_accessor.CanWrite) { return; }

        _isUpdating = true;
        try {
            switch (_accessor) {
                case Accessor<string> al:
                    if (al.Get() != Value) { al.Set(Value); }
                    break;

                case Accessor<ReadOnlyCollection<string>> roc:
                    var listnewro = Value.SplitAndCutByCr().ToList().AsReadOnly();
                    if (listnewro.IsDifferentTo(roc.Get())) { roc.Set(listnewro); }
                    break;

                case Accessor<List<string>> ls:
                    var listnew = Value.SplitAndCutByCr().ToList();
                    if (listnew.IsDifferentTo(ls.Get())) { ls.Set(listnew); }
                    break;

                case Accessor<bool> ab:
                    var nb = Value.FromPlusMinus();
                    if (ab.Get() != nb) { ab.Set(nb); }
                    break;

                case Accessor<Color> ac:
                    if (ac.Get().ToHtmlCode() != Value) { ac.Set(ColorParse(Value)); }
                    break;

                case Accessor<Padding> ap:
                    var np = BlueBasics.Structs.Padding.Parse(Value);
                    if (!ap.Get().Equals(np)) { ap.Set(np); }
                    break;

                case Accessor<int> ai:
                    _ = int.TryParse(Value, out var i);
                    if (ai.Get() != i) { ai.Set(i); }
                    break;

                case Accessor<double> ad:
                    _ = DoubleTryParse(Value, out var d);
                    if (Math.Abs(ad.Get() - d) > DefaultTolerance) { ad.Set(d); }
                    break;

                case Accessor<float> af:
                    _ = FloatTryParse(Value, out var f);
                    if (Math.Abs(af.Get() - f) > DefaultTolerance) { af.Set(f); }
                    break;

                case Accessor<Table?> adb:
                    if (!Enabled || Disposing) { return; }
                    var previous = adb.Get();
                    if (Value is { Length: > 0 } path && Table.Get(path) is { IsDisposed: false } tb) {
                        if (!IsDisposed && !Disposing && Enabled && Value == path && previous != tb && adb.Get() == previous) { adb.Set(tb); }
                    } else if (!IsDisposed && !Disposing) {
                        _isUpdating = false;
                        SetValueFromProperty();
                        InfoText = "Die Tabelle konnte nicht geöffnet werden. Die Zuordnung bleibt unverändert.";
                    }
                    break;

                default:
                    switch (_accessor.Get()) {
                        case null:
                            break;

                        case IEditable:
                            break;

                        case Enum:
                            var ef = IntParse(Value);
                            var nval = (T)Enum.ToObject(typeof(T), ef); // https://stackoverflow.com/questions/29482/how-can-i-cast-int-to-enum
                            if (nval.ToString() != _accessor.Get()?.ToString()) { _accessor.Set(nval); }
                            break;

                        default:
                            Develop.DebugError("Art unbekannt!");
                            break;
                    }
                    break;
            }
        } finally {
            _isUpdating = false;
        }
    }

    private void GenFehlerText() => InfoText = string.Empty;

    private void SetupTypeDependent(Accessor<T> accessor, int rowCount, List<ListItem>? allPossibleItems) {
        var value = accessor.Get();

        if (allPossibleItems is not null) {
            ControlStrategy = ComboBoxControlStrategy.ClassId;
            var s2 = BlueControls.Controls.Caption.RequiredTextSize(Caption, Design.Caption, Translate, -1);

            var (biggestItemX, biggestItemY, _, _) = allPossibleItems.CanvasItemData(Design.ComboBox_TextBox);
            var x2 = Math.Max(biggestItemX + 20 + s2.Width, 200);
            var y2 = Math.Max(biggestItemY + (Skin.PaddingSmal * 2), 24);
            Size = new Size(x2, y2);

            RaiseChangeDelay = 1;
            TextInputAllowed = false;
            return;
        }

        if (value is IEditable) {
            ControlStrategy = CommandButtonControlStrategy.ClassId;
            var s1 = BlueControls.Controls.Caption.RequiredTextSize(Caption, Design.Caption, Translate, -1);
            Size = new Size(s1.Width + 30, 22);
            Caption = "bearbeiten";
            return;
        }

        if (value is null) {
            CaptionPosition = CaptionPosition.Links_neben_dem_Feld;
            ControlStrategy = TextControlStrategy.ClassId;
            return;
        }

        ControlStrategy = TextBoxControlStrategy.ClassId;
        if (rowCount >= 2) {
            CaptionPosition = CaptionPosition.Über_dem_Feld;
            Size = new Size(200, 16 + (24 * rowCount));
            this.GetStyleFrom(Formats.TextFormat.Instance);
            MultiLine = true;
        } else {
            CaptionPosition = CaptionPosition.Links_neben_dem_Feld;
            Size = new Size(200, 24);
            MultiLine = false;
            this.GetStyleFrom(InputFormatFor(accessor));
        }
        RaiseChangeDelay = 1;
        TextInputAllowed = false;
    }

    private void SetValueFromProperty() {
        if (IsDisposed) { return; }
        if (_isUpdating) { return; }
        if (_accessor is not { CanRead: true }) {
            Value = string.Empty;
            InfoText = string.Empty;
            return;
        }
        _isUpdating = true;
        try {
            object? x = _accessor.Get();

            switch (x) {
                case null:
                    Value = string.Empty;
                    break;

                case string s:
                    Value = s;
                    break;

                case ReadOnlyCollection<string> roc:
                    Value = string.Join('\r', roc);
                    break;

                case List<string> ls:
                    Value = string.Join('\r', ls);
                    break;

                case bool bo:
                    Value = bo.ToPlusMinus();
                    break;

                case int iv:
                    Value = iv.ToString1();
                    break;

                case Enum:
                    Value = ((int)x).ToString1();
                    break;

                case double db:
                    Value = db.ToString1_2();
                    break;

                case float fl:
                    Value = fl.ToString1_2();
                    break;

                case Color co:
                    Value = co.ToHtmlCode();
                    break;

                case Padding pa:
                    Value = pa.ToParseable().Trim('{', '}');
                    break;

                case Table tb:
                Value = ListItems?.GetByKey(tb.Filename, StringComparison.OrdinalIgnoreCase)?.KeyName ?? tb.KeyName;
                    break;

                case IEditable:
                    break;

                default:
                    Develop.DebugError("Art unbekannt!");
                    break;
            }
        } finally {
            _isUpdating = false;
        }
    }

    #endregion
}
