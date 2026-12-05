// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.Controls;
using BlueControls.Controls.ConnectedFormula;
using BlueControls.PadItems.FunktionsItems_Formular.Abstract;
using System.IO;
using System.Windows.Forms;

namespace BlueControls.PadItems.FunktionsItems_Formular;

/// <summary>
/// Eine Registerkarte, in der weitere Formulare angezeigt werden können.
/// </summary>
public class TabFormulaPadItem : ReciverPadItem, IItemToControl, IAutosizable {

    #region Fields

    private static readonly Brush HeadBrush = new SolidBrush(Color.FromArgb(255, 200, 200, 200));
    private readonly List<string> _childs = [];

    #endregion

    #region Constructors

    public TabFormulaPadItem() : this(string.Empty, null) { }

    public TabFormulaPadItem(string keyName, ConnectedFormula? cformula) : base(keyName, cformula) { }

    #endregion

    #region Properties

    public static string ClassId => "FI-ChildFormula";
    public override AllowedInputFilter AllowedInputFilter => AllowedInputFilter.One;
    public bool AutoSizeableHeight => true;

    public override bool InputMustBeOneRow => true;
    public override bool MustBeInDrawingArea => true;
    public override bool TableInputMustMatchOutputTable => false;
    protected override int SaveOrder => 1000;

    #endregion

    #region Methods

    public Control CreateControl(ConnectedFormulaView parent, string mode) {
        var con = new Controls.TabControl {
            Name = this.DefaultItemToControlName(parent?.Page?.UniqueId)
        };
        // Die Input-Settings werden direkt auf das erzeugte
        //con.DoInputSettings(parent, this);
        //con.DoOutputSettings(parent, this);
        return con;
    }

    public void CreateTabs(Controls.TabControl tabctrl, ConnectedFormulaView parentView, string mode) {
        // Eigentlich überpowert die Routine.
        // Sie checkt und aktualisiert die Tabs.
        // Da der Versioncheck aber verlangt, dass immer das tab-Control gelöscht und neu erstellt wird
        // ist das eigentlich nicht nötig

        var tmpc = ListOfChildsPages();

        foreach (var thisPage in tmpc) {

            #region Prüfen, ob der Tab schon vorhanden ist (existsTab)

            TabPage? existTab = null;

            foreach (var thisTab in tabctrl.TabPages) {
                if (thisTab is TabPage tb) {
                    if (tb.Name == thisPage.KeyName) {
                        existTab = tb;
                        break;
                    }
                }
            }

            #endregion

            if (thisPage.HasVisibleItemsForMe(mode)) {

                if (existTab is null) {

                    #region Neuen Tab und ConnectedFormulaView (cc) erstellen

                    var t = new TabPage {
                        Name = thisPage.KeyName,
                        Text = thisPage.Caption,
                    };
                    tabctrl.TabPages.Add(t);

                    var cc = new ConnectedFormulaView(mode, thisPage) {
                        GroupBoxStyle = GroupBoxStyle.Nothing
                    };
                    t.Controls.Add(cc);
                    //cc.InitFormula(thisPage, cc.TableInput);
                    cc.Dock = DockStyle.Fill;
                    cc.DoDefaultSettings(parentView, this, mode);

                    //cc.HandleChangesNow();

                    //cc.GenerateView();

                    #endregion
                }
            } else {
                if (existTab is not null) {

                    #region Tab löschen

                    foreach (var thisC in existTab.Controls) {
                        if (thisC is IDisposable c) {
                            c.Dispose();
                        }
                    }

                    tabctrl.TabPages.Remove(existTab);
                    existTab.Dispose();

                    #endregion
                }
            }
        }
    }

    public override string ErrorReason() {
        if (_childs.Count == 0) {
            return "Keine Formulare gewählt.";
        }

        return base.ErrorReason();
    }

    public override List<GenericControl> GetProperties(int widthOfControl) {
        List<GenericControl> result =
        [
            .. base.GetProperties(widthOfControl),
            new FlexiControl("Einstellungen:", widthOfControl, true),
            new FlexiControl("Formulare:", -1, false),
            Childs()
        ];
        return result;
    }

    public List<CollectionPadItem> ListOfChildsPages() {
        var tmp = new List<CollectionPadItem>();

        foreach (var thisc in _childs) {
            if (GetChild(thisc) is { IsDisposed: false } icpi) { tmp.AddIfNotExists(icpi); }
        }
        return tmp;
    }

    public override List<string> ParseableItems() {
        if (IsDisposed) { return []; }
        List<string> result = [.. base.ParseableItems()];

        result.ParseableAdd("Childs", _childs, false);
        return result;
    }

    public override bool ParseThis(string key, string value) {
        switch (key) {
            // Alte Dateien enthalten den Satz; die Eltern-Formel wird zur Laufzeit verdrahtet
            case "parent":
                return true;

            case "path":
                return true;

            case "childs":
                var tmp = value.FromNonCritical().SplitBy("|");
                _childs.Clear();
                foreach (var thiss in tmp) {
                    _childs.AddIfNotExists(thiss.FromNonCritical());
                }
                return true;

            case "style":
            case "notallowedchilds":
                return true;
        }
        return base.ParseThis(key, value);
    }

    #region IFragmentStoreable

    /// <summary>
    /// Schreibt den eigenen Block: Basis-Daten und Kind-Formulare.
    /// </summary>
    public override bool SerializeCore(Stream stream, int depth) {
        if (IsDisposed) { return true; }

        var allok = base.SerializeCore(stream, depth);
        allok &= FragmentRecord.Append(stream, depth, TabFormulaPadItemFragmentType.Childs, _childs);

        return allok;
    }

    /// <summary>
    /// Verarbeitet den eigenen Block; übrige Sätze gehen an die Basis.
    /// </summary>
    public override bool DeserializeThis(Stream stream, FragmentRecord record) {
        switch ((TabFormulaPadItemFragmentType)record.LeafType) {
            case TabFormulaPadItemFragmentType.Childs:
                _childs.Clear();
                _childs.AddRange(record.ListContent);
                break;

            default:
                return base.DeserializeThis(stream, record);
        }

        return true;
    }

    /// <summary>
    /// Übernimmt die Kind-Formulare aus der Quelle.
    /// </summary>
    public override string Update(IFragmentStoreable source, string comment) {
        var f = base.Update(source, comment);
        if (f is { Length: > 0 }) { return f; }

        if (source is not TabFormulaPadItem src) { return "Quelltyp ungültig"; }

        _childs.Clear();
        _childs.AddRange(src._childs);

        return string.Empty;
    }

    #endregion

    public override string ReadableText() {
        const string txt = "Register-Karten: ";

        return txt + TableInput?.Caption;
    }

    /// <summary>
    /// Liefert alle als Kind gewählten Formulardateien (.cfo).
    /// </summary>
    internal override List<string> ReferencedFormulaFiles() {
        List<string> result = [];

        foreach (var thisc in _childs) {
            if (thisc.EndsWith(".cfo", StringComparison.OrdinalIgnoreCase)) {
                result.Add(thisc);
            }
        }

        return result;
    }

    public override QuickImage SymbolForReadableText() => QuickImage.Get(ImageCode.Registersammlung, 16, Color.Transparent, Skin.IdColor(InputColorId));

    protected override void DrawExplicit(Graphics gr, Rectangle visibleAreaControl, RectangleF positionControl, float zoom, float offsetX, float offsetY, bool forPrinting) {
        DrawColorScheme(gr, positionControl, zoom, null, false, false, false);
        var headh = 25.CanvasToControl(zoom);
        var headb = 70.CanvasToControl(zoom);

        var body = positionControl with { Y = positionControl.Y + headh, Height = positionControl.Height - headh };
        var c = -1;

        var lc = ListOfChildsPages();

        foreach (var thisC in lc) {
            c++;
            var it = new RectangleF(positionControl.X + c * headb, positionControl.Y, headb, headh);

            gr.FillRectangle(HeadBrush, it);

            Skin.Draw_FormatedText(gr, thisC.BestCaption(), null, Alignment.Horizontal_Vertical_Center, it.ToRect(), ColumnFont?.Scale(zoom), false);
            using var borderPen = new Pen(Color.Black, zoom);
            gr.DrawRectangle(borderPen, it);
        }

        gr.FillRectangle(HeadBrush, body);

        using var bodyPen = new Pen(Color.Black, zoom);
        gr.DrawRectangle(bodyPen, body);

        if (!forPrinting) {
            DrawColorScheme(gr, positionControl, zoom, InputColorId, true, true, true);
        }

        base.DrawExplicit(gr, visibleAreaControl, positionControl, zoom, offsetX, offsetY, forPrinting);

        DrawArrorInput(gr, positionControl, zoom, forPrinting, InputColorId);
    }

    private Controls.ListBox Childs() {
        var childs = new Controls.ListBox {
            AddAllowed = AddType.Suggestions,
            RemoveAllowed = true,
            MoveAllowed = true,
            AutoSort = false,
            ItemEditAllowed = true,
            CheckBehavior = CheckBehavior.AllSelected,
        };

        var tmp = ListOfChildsPages();

        var allchilds = ParentFormula?.AllKnownChilds(tmp.ToListOfString());
        childs.Suggestions.Clear();
        if (allchilds is not null) { childs.Suggestions.AddRange(allchilds); }

        foreach (var thisc in tmp) {
            childs.AddAndCheck(ItemOf(thisc));
        }

        childs.ItemCheckedChanged += Childs_ItemCheckedChanged;
        childs.Disposed += Childs_Disposed;
        childs.ParentChanged += Childs_ParentChanged;

        return childs;
    }

    private void Childs_Disposed(object? sender, System.EventArgs e) {
        if (sender is Controls.ListBox childs) {
            childs.ItemCheckedChanged -= Childs_ItemCheckedChanged;
            childs.Disposed -= Childs_Disposed;
            childs.ParentChanged -= Childs_ParentChanged;
        }
    }

    private void Childs_ItemCheckedChanged(object? sender, System.EventArgs e) {
        if (IsDisposed) { return; }
        if (sender is not Controls.ListBox lb) { return; }

        _childs.Clear();

        foreach (var thisIt in lb.Items) {
            if (thisIt is ReadableListItem rli && rli.Item is CollectionPadItem icpi) {
                if (icpi.IsHead()) {
                    _childs.AddIfNotExists(icpi.GetConnectedFormula()?.Filename ?? string.Empty);
                } else {
                    _childs.AddIfNotExists(icpi.Caption);
                }
            } else {
                _childs.AddIfNotExists(thisIt.KeyName);
            }
        }

        //_childs.AddRange(((BlueControls.Controls.ListBox)sender).Checked);
        OnFragmentChanged(new FragmentChangedEventArgs(this, TabFormulaPadItemFragmentType.Childs, _childs, "Property intern geändert"));
        this.RaiseVersion();
        OnDoUpdateSideOptionMenu();
    }

    private void Childs_ParentChanged(object? sender, System.EventArgs e) {
        if (sender is Controls.ListBox { Parent: null } childs) {
            childs.Dispose();
        }
    }

    #endregion
}
