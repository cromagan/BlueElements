// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.EventArgs;
using BlueTable.Interfaces;
using System.Collections.ObjectModel;

using Orientation = BlueBasics.Enums.Orientation;

namespace BlueControls.Controls;

/// <summary>
/// Kern-Listbox: enthält ausschließlich die Listbox-Logik und den Slider.
/// Wird von ListBox als untergeordnetes Control gehostet.
/// </summary>
[DefaultEvent(nameof(ItemClicked))]
public sealed partial class ListBoxCore : ZoomPad, IContextMenu, ITranslateable {

    #region Fields

    private readonly List<ListItem> _item = [];

    private readonly object _itemLock = new();
    private Dictionary<string, ListItem>? _itemsByKey;
    private List<ListItem>? _filteredItems;

    private CheckBehavior _checkBehavior = CheckBehavior.SingleSelection;

    private List<ListItem> _checked = [];
    private HashSet<string>? _checkedKeys;

    private Design _controlDesign = Design.Undefined;

    private SizeF _lastCheckedMaxSize = Size.Empty;

    private Size? _maxNeededItemSize;

    private bool _orderedByY;
    private bool _sorted;

    #endregion

    #region Constructors

    public ListBoxCore() {
        ItemDesign = Design.Undefined;
        HotItemForClick = null;
        AutoCenter = false;
        InvalidateItemOrder();
        GetDesigns();
    }

    #endregion

    #region Events

    public event EventHandler? ItemCheckedChanged;

    public event EventHandler<ListItemEventArgs>? ItemClicked;

    /// <summary>
    /// Wird ausgelöst, wenn die Zusatz-Buttons aktualisiert werden müssen.
    /// </summary>
    internal event EventHandler<ButtonUpdateEventArgs>? ButtonUpdate;

    /// <summary>
    /// Wird ausgelöst, wenn sich die Anordnung oder Größe der Items geändert hat
    /// (z.B. Höhe eines Items durch eine Fehler-Statusänderung). Ermöglicht dem
    /// äußeren ListBox-Control, abhängige UI-Elemente wie den
    /// Hinzufügen-Button neu zu positionieren.
    /// </summary>
    internal event EventHandler? ItemLayoutChanged;

    #endregion

    #region Properties

    public static Renderer.Renderer Renderer => BlueControls.Renderer.Renderer.Default;

    [DefaultValue(ListBoxAppearance.Listbox)]
    public ListBoxAppearance Appearance {
        get;
        set {
            if (value == field && ItemDesign != Design.Undefined) { return; }
            field = value;
            GetDesigns();
            InvalidateItemOrder();
            Invalidate();
        }
    } = ListBoxAppearance.Listbox;

    [DefaultValue(true)]
    public bool AutoSort {
        get;
        set {
            if (field == value) { return; }
            field = value;
            InvalidateItemOrder();
        }
    } = true;

    public int BreakAfterItems { get; private set; }

    [DefaultValue(CheckBehavior.SingleSelection)]
    public CheckBehavior CheckBehavior {
        get => _checkBehavior;
        set {
            if (value == _checkBehavior) { return; }
            _checkBehavior = value;
            ValidateCheckStates(_checked.ToListOfString(), string.Empty);
        }
    }

    public ReadOnlyCollection<string> Checked => _checked.ToListOfString().AsReadOnly();

    public ReadOnlyCollection<ListItem> CheckedItems => _checked.AsReadOnly();

    /// <summary>
    /// Machnmal ist die Listbox teil eines anderen Controls.
    /// Z.B. Combobox. Dann soll jedes ListItem die gleichen Einträge
    /// wie die Combobox haben. Hier kann das Control bestimmt werden,
    /// von dem es erben soll.
    /// </summary>
    [DefaultValue(null)]
    public IContextMenu? ContextMenuConnectedControl { get; set; }

    [DefaultValue(true)]
    public bool ContextMenuDefault { get; set; } = true;

    public override bool ControlMustPressedForZoomWithWheel => true;

    [DefaultValue(null)]
    public ReadOnlyCollection<ListItem>? CustomContextMenuItems { get; set; }

    /// <summary>
    /// Inhalt, nach dem die sichtbaren Items gefiltert werden.
    /// Items ohne Treffer werden ausgeblendet.
    /// </summary>
    [DefaultValue("")]
    public string FilterText {
        get;
        set {
            if (field == value) { return; }
            field = value;
            InvalidateItemOrder();
            Invalidate();
        }
    } = string.Empty;

    public int ItemCount => _item.Count;

    public Design ItemDesign { get; private set; }

    [DefaultValue(false)]
    public bool ItemEditAllowed {
        get;
        set {
            if (field == value) { return; }
            field = value;
            DoMouseMovement(-1, -1);
        }
    }

    /// <summary>
    /// Zusätzlicher Abstand (in Pixeln) zwischen den Items — wird in
    /// CalculateItemPosition zwischen aufeinanderfolgenden
    /// Items eingefügt. Default ist 0 (Items liegen bündig aneinander).
    /// </summary>
    [DefaultValue(0)]
    public int ItemPadding {
        get;
        set {
            if (field == value) { return; }
            field = value;
            InvalidateItemOrder();
        }
    } = 0;

    public ReadOnlyCollection<ListItem> Items {
        get {
            DoItemOrder();
            return _item.AsReadOnly();
        }
    }

    [DefaultValue(false)]
    public bool MoveAllowed {
        get;
        set {
            if (field == value) { return; }
            field = value;
            DoMouseMovement(-1, -1);
        }
    }

    [DefaultValue(false)]
    public bool RemoveAllowed {
        get;
        set {
            if (field == value) { return; }
            field = value;
            DoMouseMovement(-1, -1);
        }
    }

    [Browsable(false)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public List<ListItem> Suggestions { get; } = [];

    [DefaultValue(true)]
    public bool Translate { get; set; } = true;

    /// <summary>
    /// Wenn <c>true</c>, reserviert CalculateCanvasMaxBounds zusätzlichen Platz
    /// am unteren Rand für den Add-Bereich des äußeren ListBox-Controls.
    /// </summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal bool AddAreaVisible {
        get;
        set {
            if (field == value) { return; }
            field = value;
            DoMouseMovement(-1, -1);
        }
    }

    /// <summary>
    /// Das HotItem, das an ContextMenuEventArgs.HotItem übergeben wird,
    /// wenn ein ListItem per Linksklick ausgelöst wird.
    /// </summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal object? HotItemForClick { get; set; }

    /// <summary>
    /// Das aktuelle MouseOver-Item. Wird vom äußeren ListBox benötigt,
    /// um die Zusatz-Buttons (Minus, Up, Down, Edit) zu positionieren.
    /// </summary>
    internal ListItem? MouseOverItem { get; private set; }

    protected override bool ShowSliderX => false;

    protected override int SmallChangeY => 10;

    #endregion

    #region Indexers

    public ListItem? this[string @internal] {
        get {
            if (string.IsNullOrEmpty(@internal)) { return null; }
            lock (_itemLock) {
                if (_item.Count < 16) { return _item.GetByKey(@internal); }
                if (_itemsByKey is null) {
                    _itemsByKey = new Dictionary<string, ListItem>(_item.Count, StringComparer.Ordinal);
                    foreach (var item in _item) { _itemsByKey.TryAdd(item.KeyName, item); }
                }
                return _itemsByKey.GetValueOrDefault(@internal);
            }
        }
    }

    public ListItem? this[int no] {
        get {
            try {
                return (no < 0 || no >= _item.Count) ? null : _item[no];
            } catch {
                Develop.AbortAppIfStackOverflow();
                return this[no];
            }
        }
    }

    #endregion

    #region Methods

    public Size CalculateColumnAndSize(Renderer.Renderer renderer) {
        var (biggestItemX, _, heightAdded, orientation) = _item.CanvasItemData(ItemDesign);
        if (orientation == Orientation.Waagerecht) { return ComputeAllItemPositions(new Size(300, 300), biggestItemX, heightAdded, orientation, renderer); }
        BreakAfterItems = CalculateColumnCount(biggestItemX, heightAdded, orientation);
        return ComputeAllItemPositions(new Size(1, 30), biggestItemX, heightAdded, orientation, renderer);
    }

    /// <summary>
    /// Markiert die angegebenen Schlüssel als ausgewählt.
    /// </summary>
    public void Check(IEnumerable<string> toCheck, bool uncheckOther) {
        if (uncheckOther) {
            var newItems = toCheck.ToList();
            if (!_checked.ToListOfString().IsDifferentTo(newItems)) { return; }
            ValidateCheckStates(newItems, newItems.FirstOrDefault() ?? string.Empty);
        } else {
            // Sammle nur die Items, die noch nicht in der checked-Liste sind
            var newItems = toCheck.Where(name => !IsChecked(name)).ToList();
            if (newItems.Count == 0) { return; }
            // Erstelle eine neue Liste mit kombiniertem Inhalt
            ValidateCheckStates([.. _checked.ToListOfString(), .. newItems], newItems.FirstOrDefault() ?? string.Empty);
        }
    }

    public void Check(ListItem ali) => Check(ali.KeyName);

    public void Check(string name) {
        if (IsChecked(name)) { return; }
        ValidateCheckStates([.. _checked.ToListOfString(), name], name);
    }

    public List<ListItem>? GetContextMenuItems(object? hotItem) => null;

    /// <summary>
    /// Aktualisiert die Design-Zuweisung basierend auf der Appearance.
    /// </summary>
    public void GetDesigns() {
        _controlDesign = (Design)Appearance;
        switch (Appearance) {
            case ListBoxAppearance.Autofilter:
                ItemDesign = Design.Item_AutoFilter;
                break;

            case ListBoxAppearance.DropdownSelectbox:
                ItemDesign = Design.Item_DropdownMenu;
                break;

            case ListBoxAppearance.Gallery:
            case ListBoxAppearance.FileSystem:
            case ListBoxAppearance.Listbox_Boxes:
            case ListBoxAppearance.Listbox:
                ItemDesign = Design.Item_ListBox;
                _controlDesign = Design.ListBox;
                break;

            case ListBoxAppearance.KontextMenu:
                ItemDesign = Design.Item_ContextMenu;
                break;

            case ListBoxAppearance.ComboBox_Textbox:
                ItemDesign = Design.ComboBox_TextBox;
                break;

            case ListBoxAppearance.ButtonList:
                ItemDesign = Design.Button;
                _controlDesign = Design.GroupBox;
                break;

            default:
                Develop.DebugError("Unbekanntes Design: " + Appearance);
                break;
        }
    }

    /// <summary>
    /// Fügt ein einzelnes Item hinzu.
    /// </summary>
    public void ItemAdd(ListItem? item) {
        if (item is null) { Develop.DebugError("Item ist null"); return; }
        if (string.IsNullOrEmpty(item.KeyName)) { throw Develop.DebugError("Item ohne Namen!"); }
        if (this[item.KeyName] is { } existing) {
            if (existing == item) { Develop.DebugError("Bereits vorhanden!"); } else { Develop.DebugPrint($"Name bereits vorhanden: {item.KeyName}"); }
            return;
        }

        AddAndRegister(item);
        InvalidateItemOrder();
        ValidateCheckStates(_checked.ToListOfString(), item.KeyName);
    }

    /// <summary>
    /// Fügt eine Liste von Items hinzu und ersetzt bestehende mit gleichem Key.
    /// </summary>
    public void ItemAddRange(List<ListItem>? items) {
        if (items is not { Count: > 0 }) { return; }
        var indices = items.LastIndexByKey();
        if (_item.Count > 0) {
            Remove(_item.FindAll(item => indices.ContainsKey(item.KeyName)));
        }
        for (var i = 0; i < items.Count; i++) {
            if (indices[items[i].KeyName] == i) { AddAndRegister(items[i]); }
        }
        InvalidateItemOrder();
        ValidateCheckStates(_checked.ToListOfString(), items[0].KeyName);
    }

    public void ItemAddRange(List<string>? list) {
        if (list is not { Count: > 0 }) { return; }
        var keys = new HashSet<string>(_item.Count + list.Count, StringComparer.Ordinal);
        foreach (var item in _item) { keys.Add(item.KeyName); }
        for (var i = 0; i < list.Count; i++) {
            if (list[i] is { Length: > 0 } s && keys.Add(s)) { AddAndRegister(ItemOf(s, s)); }
        }
        InvalidateItemOrder();
        ValidateCheckStates(_checked.ToListOfString(), list[0]);
    }

    public void ItemClear() {
        if (_item.Count == 0 && _checked.Count == 0) { return; }
        foreach (var item in _item) { UnRegister(item); }
        _checked.Clear();
        _checkedKeys = null;
        lock (_itemLock) { _item.Clear(); }
        InvalidateItemOrder();
        ValidateCheckStates(null, string.Empty);
    }

    public void Remove(string keyName) {
        if (string.IsNullOrEmpty(keyName)) { return; }
        _item.Where(i => string.Equals(i.KeyName, keyName, StringComparison.OrdinalIgnoreCase))
             .ToList().ForEach(RemoveAndUnRegister);
        ValidateCheckStates(_checked.ToListOfString(), string.Empty);
    }

    public void Remove(List<ListItem> items) {
        if (items.Count == 0) { return; }
        var remove = new HashSet<ListItem>(items);
        var removedKeys = new HashSet<string>(StringComparer.Ordinal);
        lock (_itemLock) {
            _item.RemoveAll(item => {
                if (!remove.Contains(item)) { return false; }
                removedKeys.Add(item.KeyName);
                UnRegister(item);
                return true;
            });
        }
        if (removedKeys.Count == 0) { return; }
        if (_checked.RemoveAll(item => removedKeys.Contains(item.KeyName)) > 0) { _checkedKeys = null; }
        InvalidateItemOrder();
        ValidateCheckStates(_checked.ToListOfString(), string.Empty);
    }

    public void Remove(ListItem? item) {
        if (item is null || !_item.Contains(item)) { return; }
        RemoveAndUnRegister(item);
        ValidateCheckStates(_checked.ToListOfString(), string.Empty);
    }

    public void Swap(int index1, int index2) {
        if (index1 == index2 || AutoSort) { return; }
        lock (_itemLock) {
            (_item[index1], _item[index2]) = (_item[index2], _item[index1]);
            _itemsByKey = null;
        }
        InvalidateItemOrder();
        DoItemOrder();
        ValidateCheckStates(_item.ToListOfString(), string.Empty);
    }

    public void UnCheck(ListItem ali) => UnCheck(ali.KeyName);

    public void UnCheck(string name) {
        if (!IsChecked(name)) { return; }
        var l = _checked.ToListOfString();
        l.Remove(name);
        ValidateCheckStates(l, string.Empty);
    }

    public void UncheckAll() => ValidateCheckStates([], string.Empty);

    /// <summary>
    /// Aktualisiert die Liste: Entfernt veraltete Einträge, fügt neue hinzu und behält bestehende mit identischer Referenz bei.
    /// </summary>
    public void UpdateList(IEnumerable<IReadableTextWithKey> updateItems) {
        if (IsDisposed) {
            ItemClear();
            return;
        }

        var updateDict = updateItems.DistinctBy(u => u.KeyName, StringComparer.Ordinal).ToDictionary(u => u.KeyName, u => u, StringComparer.Ordinal);

        // 1. Ermitteln & Löschen: Alles, was nicht mehr da ist oder ersetzt werden muss
        var toRemove = _item.FindAll(item => item is ReadableListItem rli &&
            (!updateDict.TryGetValue(rli.KeyName, out var updated) || !ReferenceEquals(rli.Item, updated)));

        // Auswahl über den Austausch von Einträgen hinweg erhalten.
        var wasChecked = Checked;
        Remove(toRemove);

        // 2. Nur noch fehlende Einträge hinzufügen.
        foreach (var item in _item) { updateDict.Remove(item.KeyName); }
        if (updateDict.Count > 0) {
            foreach (var updateItem in updateDict.Values) { AddAndRegister(ItemOf(updateItem)); }
            InvalidateItemOrder();
            Invalidate();
        }

        Check(wasChecked, true);
    }

    internal void AddAndCheck(ListItem? ali) {
        if (ali is null || this[ali.KeyName] is not null) { return; }
        var tmp = _checkBehavior;
        _checkBehavior = CheckBehavior.MultiSelection;
        ItemAdd(ali);
        _checkBehavior = tmp;
        Check(ali);
    }

    internal Design CheckboxDesign() => (Appearance == ListBoxAppearance.Listbox_Boxes && _checkBehavior != CheckBehavior.AllSelected)
        ? (_checkBehavior is CheckBehavior.SingleSelection or CheckBehavior.UserLockedSingleSelection ? Design.OptionButton_TextStyle : Design.CheckBox_TextStyle)
        : Design.Undefined;

    internal Size ComputeAllItemPositions(Size drawAreaControl, int biggestItemX, int heightAdded, Orientation orientation, Renderer.Renderer renderer) {
        try {
            if (Math.Abs(_lastCheckedMaxSize.Width - drawAreaControl.Width) > 0.1 || Math.Abs(_lastCheckedMaxSize.Height - drawAreaControl.Height) > 0.1) {
                _lastCheckedMaxSize = drawAreaControl;
                _maxNeededItemSize = null;
            }

            if (_maxNeededItemSize is { } size) { return size; }
            if (_item.Count == 0) {
                _maxNeededItemSize = Size.Empty;
                return Size.Empty;
            }
            if (ItemDesign == Design.Undefined) { GetDesigns(); }

            var layoutOrientation = BreakAfterItems < 1 ? Orientation.Waagerecht : orientation;

            var (colWidth, colHeight) = GetColumnDimensions(drawAreaControl, biggestItemX);

            var maxX = 0;
            var maxY = 0;
            var orderedByY = true;
            var filteredItems = FilterText is { Length: > 0 } ? new List<ListItem>() : null;
            ListItem? prev = null;
            var index = -1;
            DoItemOrder();

            foreach (var item in _item) {
                if (IsHiddenByFilter(item)) {
                    item.CanvasPosition = Rectangle.Empty;
                    continue;
                }

                filteredItems?.Add(item);
                index++;
                var isCaption = item is TextListItem { IsCaption: true };
                var wi = (layoutOrientation == Orientation.Waagerecht && isCaption) ? drawAreaControl.Width : colWidth;
                var he = item.HeightInControl(Appearance, colHeight, ItemDesign);

                var (cx, cy) = CalculateItemPosition(item, prev, index, layoutOrientation, drawAreaControl, colWidth, maxY);

                if (he < 1 || cy + he < maxY || prev is not null && cy < prev.CanvasPosition.Y) { orderedByY = false; }
                item.CanvasPosition = new Rectangle(cx, cy, wi, he);
                maxX = Math.Max(item.CanvasPosition.Right, maxX);
                maxY = Math.Max(item.CanvasPosition.Bottom, maxY);
                prev = item;
            }

            _filteredItems = filteredItems;
            _orderedByY = orderedByY;
            _maxNeededItemSize = new Size(maxX, maxY);
            return _maxNeededItemSize.Value;
        } catch (InvalidOperationException) {
            _maxNeededItemSize = null;
            _orderedByY = false;
            Invalidate();
            return Size.Empty;
        }
    }

    internal void DoMouseMovement(int controlX, int controlY) {
        if (IsDisposed || Parent is null) { return; }
        var isInForm = controlX >= 0 && controlY >= 0;
        var nd = isInForm ? ItemAtPosition(controlX, controlY) : null;
        if (!Enabled || !Parent.Enabled || !Visible) { nd = null; isInForm = false; }

        QuickInfo = nd?.QuickInfo ?? string.Empty;

        if (nd == MouseOverItem) {
            OnButtonUpdate(isInForm, false);
            return;
        }
        MouseOverItem = nd;

        OnButtonUpdate(isInForm, true);

        DoQuickInfo();
        Invalidate();
    }

    internal void Item_CompareKeyChanged(object? sender, System.EventArgs e) => InvalidateItemOrder();

    internal int ItemsCanvasBottom() {
        if (_item.Count == 0) { return 0; }
        if (_maxNeededItemSize is null) { _ = CalculateCanvasMaxBounds(); }
        return _maxNeededItemSize.GetValueOrDefault().Height;
    }

    internal void SetValuesTo(List<string> values) {
        var ist = _item.ToListOfString();
        var keep = new HashSet<string>(values, StringComparer.Ordinal);
        Remove(_item.FindAll(item => !keep.Contains(item.KeyName)));

        foreach (var s in values.Except(ist)) {
            var it = Suggestions.GetByKey(s) ?? CreateFileItem(s) ?? ItemOf(s);
            AddAndRegister(it);
        }
        InvalidateItemOrder();
    }

    protected override RectangleF CalculateCanvasMaxBounds() {
        var (biggestX, _, heightAdded, orientation) = BreakAfterItems > 0
            ? _item.CanvasItemData(ItemDesign)
            : (0, 0, 0, Orientation.Waagerecht);
        var s = ComputeAllItemPositions(CanvasDrawArea(), biggestX, heightAdded, orientation, Renderer);
        return new RectangleF(0, 0, s.Width, s.Height + (AddAreaVisible ? 26 : 0));
    }

    protected override void Dispose(bool disposing) {
        try {
            if (disposing) {
                foreach (var item in _item) { UnRegister(item); }
                _item.Clear();
                _filteredItems = null;
                _checked.Clear();
                _checkedKeys = null;
            }
        } finally {
            base.Dispose(disposing);
        }
    }

    protected override void DrawControl(Graphics gr, States state) {
        if (IsDisposed) { return; }
        base.DrawControl(gr, state);
        var checkboxDesign = CheckboxDesign();
        var controlState = state & ~(States.Standard_MouseOver | States.Standard_MousePressed | States.Standard_HasFocus);
        var controPaintArea = AvailableControlPaintArea;

        if (_maxNeededItemSize is null) { _ = CalculateCanvasMaxBounds(); }

        Skin.Draw_Back(gr, _controlDesign, controlState, controPaintArea, this, true);
        DoItemOrder();

        ICollection<string>? checkedKeys = CheckBehavior == CheckBehavior.AllSelected || _checked.Count == 0
            ? null : (ICollection<string>?)_checkedKeys ?? _checked.ToListOfString();
        IEnumerable<ListItem> items = _item;
        if (_maxNeededItemSize is { IsEmpty: true }) {
            items = [];
        } else if (_orderedByY && _maxNeededItemSize.HasValue) {
            var positioned = _filteredItems ?? _item;
            var (start, end) = VisibleRange(positioned, 0, controPaintArea.Top, controPaintArea.Bottom, static item => item.CanvasPosition);
            items = positioned.Skip(start).Take(end - start);
        }
        items.DrawItems(gr, controPaintArea, MouseOverItem, OffsetX, OffsetY, controlState, ItemDesign, checkboxDesign, checkedKeys, Zoom);

        if (_controlDesign == Design.ListBox) { Skin.Draw_Border(gr, _controlDesign, controlState, controPaintArea); }
    }

    protected override void OnMouseLeave(System.EventArgs e) {
        base.OnMouseLeave(e);
        var clientPos = PointToClient(System.Windows.Forms.Cursor.Position);
        if (!ClientRectangle.Contains(clientPos)) {
            DoMouseMovement(-1, -1);
        }
    }

    protected override void OnMouseMove(CanvasMouseEventArgs e) {
        base.OnMouseMove(e);
        DoMouseMovement(e.ControlX, e.ControlY);
    }

    protected override void OnMouseUp(CanvasMouseEventArgs e) {
        base.OnMouseUp(e);
        var nd = ItemAtPosition(e.ControlX, e.ControlY);
        if (!Enabled) { return; }
        if (nd is { Enabled: false }) { return; }

        if (e.Button == System.Windows.Forms.MouseButtons.Left) {
            if (nd is not null) {
                if (IsAppearanceClickable() && nd.IsClickable() && CheckBehavior != CheckBehavior.AllSelected) { ChangeCheck(nd); }
                OnItemClicked(new ListItemEventArgs(nd));
                nd.LeftClickExecute?.Invoke(this, new ContextMenuEventArgs(nd, HotItemForClick));
            } else if (IsAppearanceClickable() &&
                       CheckBehavior is CheckBehavior.SingleSelection or CheckBehavior.MultiSelection) {
                UncheckAll();
            }
        } else if (e.Button == System.Windows.Forms.MouseButtons.Right) {
            ((IContextMenu)this).ContextMenuShow(nd);
        }
    }

    protected override void OnOffsetYChanged() {
        base.OnOffsetYChanged();
        if (IsDisposed) { return; }
        MouseOverItem = null;
        var p = PointToClient(System.Windows.Forms.Cursor.Position);
        DoMouseMovement(p.X, p.Y);
        Invalidate();
    }

    protected override void OnParentEnabledChanged(System.EventArgs e) {
        if (IsDisposed) { return; }
        DoMouseMovement(-1, -1);
        base.OnParentEnabledChanged(e);
    }

    protected override void OnVisibleChanged(System.EventArgs e) {
        DoMouseMovement(-1, -1);
        base.OnVisibleChanged(e);
    }

    protected override void OnZoomChanged() {
        _maxNeededItemSize = null;
        _lastCheckedMaxSize = SizeF.Empty;
        Invalidate_MaxBounds();
        base.OnZoomChanged();
        // Items haben sich durch den neuen Zoom faktisch neu positioniert —
        // das äußere ListBox-Control muss Add-Area UND Hover-Buttons sofort
        // nachführen. Die Items selbst zoomen nur über ihre Zeichen-Transformation,
        // ihre CanvasPosition ist aber Grundlage für die Button-Positionierung.
        OnItemLayoutChanged();
    }

    private void AddAndRegister(ListItem item) {
        lock (_itemLock) {
            _item.Add(item);
            _itemsByKey?.TryAdd(item.KeyName, item);
        }
        item.CompareKeyChanged += Item_CompareKeyChanged;
        item.PropertyChanged += Item_PropertyChanged;
    }

    private int CalculateColumnCount(int biggestItemWidth, int allItemsHeight, Orientation orientation) {
        if (orientation != Orientation.Senkrecht) { Develop.DebugError("Nur 'senkrecht' erlaubt mehrere Spalten"); }
        if (_item.Count < 12) { return -1; }
        var avgHeight = allItemsHeight / _item.Count;
        for (var testSp = 10; testSp >= 1; testSp--) {
            var colc = _item.Count / testSp;
            var rest = _item.Count % colc;
            var ok = !(rest > 0 && rest < colc / 2) &&
                colc is >= 5 and <= 20 &&
                colc * avgHeight is >= 150 and <= 600 && testSp * biggestItemWidth <= 600 &&
                (colc * (float)avgHeight / (testSp * (float)biggestItemWidth)) >= 0.5;
            if (ok) { return colc; }
        }
        return -1;
    }

    private (int Width, int Height) CalculateDefaultDimensions(Size area, int biggestX) {
        if (BreakAfterItems < 1) { return (area.Width, area.Width); }
        var colCount = Math.Max(1, (int)Math.Ceiling((double)_item.Count / BreakAfterItems));
        var w = area.Width < 5 ? biggestX : area.Width / colCount;
        return (w, w);
    }

    private (int X, int Y) CalculateItemPosition(ListItem current, ListItem? prev, int index, Orientation layout, Size area, int colWidth, int maxY) {
        if (prev is null) { return (0, 0); }
        var isCaption = current is TextListItem { IsCaption: true };
        var pad = ItemPadding;

        if (layout == Orientation.Waagerecht) {
            if (prev.CanvasPosition.Right + colWidth + pad > area.Width || isCaption) { return (0, maxY + pad); }
            return (prev.CanvasPosition.Right + pad, prev.CanvasPosition.Top);
        }

        if (index % BreakAfterItems == 0) { return (prev.CanvasPosition.Right + pad, 0); }
        return (prev.CanvasPosition.Left, prev.CanvasPosition.Bottom + pad);
    }

    private bool IsHiddenByFilter(ListItem item) => FilterText is { Length: > 0 } ft && !item.FilterMatch(ft);

    private Size CanvasDrawArea() {
        var control = AvailableControlPaintArea;
        return new Size((int)(control.Width / Zoom), (int)(control.Height / Zoom));
    }

    private void ChangeCheck(ListItem ne) {
        if (IsChecked(ne)) {
            // Bei UserLockedSingleSelection kann der Benutzer den Eintrag nicht abwählen
            if (_checkBehavior != CheckBehavior.UserLockedSingleSelection) { UnCheck(ne); }
        } else {
            Check(ne);
        }
    }

    private ListItem? CreateFileItem(string path) {
        if (!IO.FileExists(path)) { return null; }
        return path.FileType() == FileFormat.Image
            ? ItemOf(path, path, path.FileNameWithoutSuffix(), string.Empty)
            : ItemOf(path.FileNameWithSuffix(), path, QuickImage.Get(path.FileType(), 48));
    }

    private void DoItemOrder() {
        if (!AutoSort || _sorted) { return; }
        lock (_itemLock) {
            _item.Sort();
            _itemsByKey = null;
        }
        _sorted = true;
    }

    private (int Width, int Height) GetColumnDimensions(Size area, int biggestX) => Appearance switch {
        ListBoxAppearance.Gallery => (area.Width < 5 ? 200 : Math.Min(200, area.Width), area.Width < 5 ? 200 : Math.Min(200, area.Width)),
        ListBoxAppearance.FileSystem => (110, 110),
        ListBoxAppearance.ButtonList => (64, 80),
        _ => CalculateDefaultDimensions(area, biggestX)
    };

    private void InvalidateItemOrder() {
        _maxNeededItemSize = null;
        _filteredItems = null;
        _sorted = false;
        Invalidate_MaxBounds();
        if (MouseOverItem is { } item && (item.IsDisposed || this[item.KeyName] != item || IsHiddenByFilter(item))) { DoMouseMovement(-1, -1); }
    }

    private bool IsAppearanceClickable() => Appearance is ListBoxAppearance.Listbox or ListBoxAppearance.Listbox_Boxes or ListBoxAppearance.Autofilter or ListBoxAppearance.Gallery or ListBoxAppearance.FileSystem or ListBoxAppearance.ButtonList or ListBoxAppearance.DropdownSelectbox;

    private bool IsChecked(ListItem item) => IsChecked(item.KeyName);

    private bool IsChecked(string name) => _checkedKeys?.Contains(name) ?? _checked.Exists(x => x.KeyName == name);

    private ListItem? ItemAtPosition(int x, int y) {
        if (_maxNeededItemSize is { IsEmpty: true }) { return null; }
        if (!_orderedByY || _maxNeededItemSize is null) { return _item.ElementAtPosition(x, y, Zoom, OffsetX, OffsetY); }

        var positioned = _filteredItems ?? _item;
        var (start, end) = VisibleRange(positioned, 0, y, y + 1, static item => item.CanvasPosition);
        for (var i = end - 1; i >= start; i--) {
            if (positioned[i].ControlPosition(Zoom, OffsetX, OffsetY).Contains(x, y)) { return positioned[i]; }
        }
        return null;
    }

    private void Item_PropertyChanged(object? sender, PropertyChangedEventArgs e) {
        // CanvasPosition ist ein Layout-ERGEBNIS und wird in ComputeAllItemPositions
        // innerhalb eines laufenden Paint-/Bounds-Durchlaufs gesetzt. Jegliche
        // Reaktion — auch nur Invalidate — koppelt den Loop zurück ins Paint
        // (Layout → PropertyChanged → Invalidate → Paint → Layout …) und ergibt
        // eine Endlosschleife. Der Durchlauf zeichnet die neuen Positionen selbst.
        if (e.PropertyName == nameof(ListItem.CanvasPosition)) {
            _orderedByY = false;
            return;
        }
        if (e.PropertyName == nameof(ListItem.KeyName)) {
            _itemsByKey = null;
            _checkedKeys = null;
        }
        if (e.PropertyName == nameof(BitmapListItem.Bitmap) && sender is BitmapListItem item &&
            (Appearance == ListBoxAppearance.FileSystem || Appearance == ListBoxAppearance.Gallery &&
                item.CanvasPosition.Height == item.HeightInControl(Appearance, item.CanvasPosition.Width, ItemDesign))) {
            var area = item.ControlPosition(Zoom, OffsetX, OffsetY);
            if (area.IntersectsWith(ClientRectangle)) { Invalidate(area); }
            return;
        }

        // Inhalt/Größe kann sich geändert haben (Text, Symbol, Fehler-Status …):
        // Item-Positionen neu berechnen lassen, damit z.B. der Hinzufügen-Button
        // des äußeren ListBox-Controls richtig nachrutscht.
        // Bewusst OHNE Invalidate_MaxBounds: Ein Verwerfen von CanvasMaxBounds
        // führt bei jedem Paint (UpdateSliderBounds) zu minimal schwankendem
        // OffsetY — und jeder OffsetY-Wechsel setzt MouseOverItem zurück und
        // blendet die Hover-Buttons neu ein/aus → Flackern. Der Slider-Bereich
        // passt sich stattdessen beim nächsten Resize/ZoomFit an.
        _maxNeededItemSize = null;
        Invalidate();
        OnItemLayoutChanged();
    }

    private void OnButtonUpdate(bool isInForm, bool mouseOverChanged) =>
                                                                                                                                                                                                                                                                                                            ButtonUpdate?.Invoke(this, new ButtonUpdateEventArgs(isInForm, mouseOverChanged));

    private void OnItemCheckedChanged() => ItemCheckedChanged?.Invoke(this, System.EventArgs.Empty);

    private void OnItemClicked(ListItemEventArgs e) => ItemClicked?.Invoke(this, e);

    private void OnItemLayoutChanged() => ItemLayoutChanged?.Invoke(this, System.EventArgs.Empty);

    private void UnRegister(ListItem item) {
        _itemsByKey = null;
        item.CompareKeyChanged -= Item_CompareKeyChanged;
        item.PropertyChanged -= Item_PropertyChanged;
    }

    private void RemoveAndUnRegister(ListItem item) {
        UnRegister(item);
        lock (_itemLock) { _item.Remove(item); }
        if (_checked.RemoveAll(x => x.KeyName == item.KeyName) > 0) { _checkedKeys = null; }
        InvalidateItemOrder();
    }

    private void ValidateCheckStates(List<string>? newChecked, string lastAdded) {
        newChecked ??= [];
        switch (_checkBehavior) {
            case CheckBehavior.NoSelection:
                newChecked.Clear();
                break;

            case CheckBehavior.SingleSelection when newChecked.Count > 1:
                var keep = string.IsNullOrEmpty(lastAdded) ? newChecked[0] : lastAdded;
                newChecked.Clear();
                newChecked.Add(keep);
                break;

            case CheckBehavior.UserLockedSingleSelection when newChecked.Count > 1:
                var keepExisting = string.IsNullOrEmpty(lastAdded)
                    ? _checked.FirstOrDefault(c => newChecked.Contains(c.KeyName))?.KeyName ?? newChecked[0]
                    : lastAdded;
                newChecked.Clear();
                newChecked.Add(keepExisting);
                break;
        }

        if (newChecked.Count == 0 && _checked.Count == 0) {
            Invalidate();
            return;
        }

        var newList = new List<ListItem>(newChecked.Count);
        Dictionary<string, ListItem>? suggestions = null;
        var allRegistered = true;
        foreach (var s in newChecked) {
            var it = this[s];
            if (it is null) {
                allRegistered = false;
                if (newChecked.Count > 1 && Suggestions.Count > 0 && suggestions is null) {
                    suggestions = new Dictionary<string, ListItem>(Suggestions.Count, StringComparer.Ordinal);
                    foreach (var item in Suggestions) { suggestions.TryAdd(item.KeyName, item); }
                }
                it = (suggestions is null ? Suggestions.GetByKey(s) : suggestions.GetValueOrDefault(s)) ?? ItemOf(s);
            }
            if (it.IsClickable()) { newList.Add(it); }
        }

        if (newList.ToListOfString().IsDifferentTo(_checked.ToListOfString())) {
            if (_checkBehavior == CheckBehavior.AllSelected) { SetValuesTo(newChecked); }
            _checked = newList;
            _checkedKeys = allRegistered && _checked.Count > 8 && _checkBehavior != CheckBehavior.AllSelected
                ? _checked.Select(static item => item.KeyName).ToHashSet(StringComparer.Ordinal)
                : null;
            OnItemCheckedChanged();
        }
        Invalidate();
    }

    #endregion
}
