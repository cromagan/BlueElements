// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

using BlueControls.EventArgs;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading;
using static BlueBasics.ClassesStatic.Geometry;

namespace BlueControls.Classes;

public sealed class PointM : IDisposableExtended, IMoveable, IHasKeyName, IParseable, IFragmentStoreable, INotifyPropertyChanged, ISupportInitialize {

    #region Fields

    /// <summary>
    /// Wert wird nur gespeichert, für evtl. erweiterte Berechnungen
    /// </summary>
    private float _angle;

    /// <summary>
    /// Wert wird nur gespeichert, für evtl. erweiterte Berechnungen
    /// </summary>
    private float _distance;

    private volatile int _isDisposedFlag;
    private object? _parent;
    private float _x;
    private float _y;

    #endregion

    #region IFragmentStoreable

    /// <summary>
    /// Empfänger-Typen des eigenen Blockes im Fragment-Format.
    /// </summary>
    internal enum PointFragmentType : byte {
        // 0 ist reserviert (None); Empfänger-Typen müssen ≥ 1 sein.
        Name = 1,
        X = 2,
        Y = 3,
        Distance = 4,
        Angle = 5
    }

    /// <summary>
    /// Zähler der aktiven Event-Unterdrückungen (ISupportInitialize/ISuppressable);
    /// die Register-Verdrahtung kaskadiert Suppress/Resume.
    /// </summary>
    public EventSuppressCounter EventSuppressor { get; } = new();

    /// <summary>
    /// Bubbling-Event für Fragment-Änderungen; der Besitzer-Punkt-Container
    /// reich die Änderung mit Navigationssatz zum Root weiter.
    /// </summary>
    public event EventHandler<FragmentChangedEventArgs>? FragmentChanged;

    /// <summary>
    /// Schreibt den Punkt-Block: Name, Position und die gespeicherten Polar-Werte.
    /// </summary>
    public bool SerializeCore(Stream stream, int depth) {
        if (IsDisposed) { return true; }

        var allok = true;
        allok &= FragmentRecord.Append(stream, depth, PointFragmentType.Name, KeyName);
        allok &= FragmentRecord.Append(stream, depth, PointFragmentType.X, _x);
        allok &= FragmentRecord.Append(stream, depth, PointFragmentType.Y, _y);
        allok &= FragmentRecord.Append(stream, depth, PointFragmentType.Distance, _distance);
        allok &= FragmentRecord.Append(stream, depth, PointFragmentType.Angle, _angle);
        return allok;
    }

    /// <summary>
    /// Verarbeitet den Punkt-Block; der Initialisierungs-Zustand des Ladens verhindert Ereignis-Stürme.
    /// </summary>
    public bool DeserializeThis(Stream stream, FragmentRecord record) {
        switch ((PointFragmentType)record.LeafType) {
            case PointFragmentType.Name:
                KeyName = record.StringContent;
                break;

            case PointFragmentType.X:
                _x = record.FloatContent;
                break;

            case PointFragmentType.Y:
                _y = record.FloatContent;
                break;

            case PointFragmentType.Distance:
                _distance = record.FloatContent;
                break;

            case PointFragmentType.Angle:
                _angle = record.FloatContent;
                break;

            default:
                // Unbekannter Blatt-Typ — Satz überspringen
                break;
        }

        return true;
    }

    /// <summary>
    /// Übernimmt Position und Polar-Werte aus der Quelle; die Setter melden die Änderungen selbst.
    /// </summary>
    public string Update(IFragmentStoreable source, string comment) {
        if (source is not PointM sp) { return "Quelltyp ungültig"; }

        KeyName = sp.KeyName;
        X = sp.X;
        Y = sp.Y;
        Distance = sp.Distance;
        Angle = sp.Angle;
        return string.Empty;
    }

    /// <summary>
    /// Löst das FragmentChanged-Event aus; stumm während der Unterdrückung und nach dem Verwerfen.
    /// </summary>
    public void OnFragmentChanged(FragmentChangedEventArgs e) {
        if (IsDisposed || EventSuppressor.IsSuppressed) { return; }
        FragmentChanged?.Invoke(this, e);
    }

    /// <summary>
    /// Implementiert ISupportInitialize: schaltet die Events des Punktes für das Laden stumm.
    /// </summary>
    public void BeginInit() => EventSuppressor.Suppress();

    /// <summary>
    /// Implementiert ISupportInitialize: hebt die Unterdrückung von BeginInit wieder auf.
    /// </summary>
    public void EndInit() => EventSuppressor.Resume();

    #endregion

    #region Constructors

    public PointM(object? parent, string name, float startX, float startY, float laenge, float alpha) : this(parent) {
        KeyName = name;
        var tempVar = PolarToCartesian(laenge, alpha);
        _x = startX + tempVar.X;
        _y = startY + tempVar.Y;
    }

    public PointM(PointM startPoint, float laenge, float alpha) : this(null, string.Empty, startPoint.X, startPoint.Y, laenge, alpha) { }

    public PointM(PointF startPoint, float laenge, float alpha) : this(null, string.Empty, startPoint.X, startPoint.Y, laenge, alpha) { }

    public PointM(object? parent, string toParse) : this(parent) => this.Parse(toParse);

    public PointM(object? parent, string name, float x, float y) {
        _parent = parent;
        _x = x;
        _y = y;
        KeyName = name;
    }

    public PointM() : this(null, string.Empty, 0f, 0f) { }

    public PointM(object? parent) : this(parent, string.Empty, 0f, 0f) { }

    public PointM(string name, float x, float y) : this(null, name, x, y) { }

    public PointM(object? parent, string name, int x, int y) : this(parent, name, x, (float)y) { }

    public PointM(PointF point) : this(null, string.Empty, point.X, point.Y) { }

    public PointM(int x, int y) : this(null, string.Empty, x, (float)y) { }

    public PointM(float x, float y) : this(null, string.Empty, x, y) { }

    public PointM(PointM point) : this(null, string.Empty, point.X, point.Y) { }

    public PointM(object parent, PointM template) : this(parent, template.KeyName, template.X, template.Y) { }

    #endregion

    #region Events

    public event EventHandler? Disposed;

    public event EventHandler<MoveEventArgs>? Moved;

    public event PropertyChangedEventHandler? PropertyChanged;

    #endregion

    #region Properties

    /// <summary>
    /// Wert wird nur gespeichert, für evtl. erweiterte Berechnungen
    /// </summary>
    public float Angle {
        get => _angle;
        set {
            if (Math.Abs(_angle - value) < DefaultTolerance) { return; }
            _angle = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, PointFragmentType.Angle, _angle, "Property intern geändert"));
        }
    }

    /// <summary>
    /// Wert wird nur gespeichert, für evtl. erweiterte Berechnungen
    /// </summary>
    public float Distance {
        get => _distance;
        set {
            if (Math.Abs(_distance - value) < DefaultTolerance) { return; }
            _distance = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, PointFragmentType.Distance, _distance, "Property intern geändert"));
        }
    }

    public bool IsDisposed => _isDisposedFlag == 1;

    public string KeyName {
        get;
        set {
            if (field == value) { return; }
            field = value;
            OnFragmentChanged(new FragmentChangedEventArgs(this, PointFragmentType.Name, value, "Punkt umbenannt"));
        }
    }

    public bool MoveXByMouse { get; set; } = true;
    public bool MoveYByMouse { get; set; } = true;

    public object? Parent {
        get => _parent;
        set {
            if (_parent == value) { return; }
            _parent = value;
            OnPropertyChanged();
        }
    }

    public float X {
        get => _x;
        set {
            if (Math.Abs(_x - value) < DefaultTolerance) { return; }
            SetTo(value, _y, false);
        }
    }

    public float Y {
        get => _y;
        set {
            if (Math.Abs(_y - value) < DefaultTolerance) { return; }
            SetTo(_x, value, false);
        }
    }

    #endregion

    #region Methods

    public static explicit operator Point(PointM p) => new((int)p.X, (int)p.Y);

    public static implicit operator PointF(PointM p) => new(p.X, p.Y);

    public static PointM operator -(PointM a) => new(-a._x, -a._y);

    public static PointM operator -(PointM a, PointM b) => new(a._x - b._x, a._y - b._y);

    public static PointM operator *(PointM a, float b) => new(a._x * b, a._y * b);

    public static PointM operator +(PointM a, PointM b) => new(a._x + b._x, a._y + b._y);

    public Point CanvasToControl(float zoom, float offsetX, float offsetY) => new Point(_x.CanvasToControl(zoom, offsetX), _y.CanvasToControl(zoom, offsetY));

    public void Dispose() {
        if (Interlocked.CompareExchange(ref _isDisposedFlag, 1, 0) != 0) { return; }
        OnDisposed();
        Disposed = null;
        PropertyChanged = null;
        Moved = null;
        FragmentChanged = null;
        _parent = null;
    }

    public float DistanzZuLinie(PointM p1, PointM p2) => DistanzZuLinie(p1.X, p1.Y, p2.X, p2.Y);

    public float DistanzZuLinie(float x1, float y1, float x2, float y2) => GetLength(this, PointOnLine(this, x1, y1, x2, y2));

    public void Draw(Graphics gr, float zoom, float offsetX, float offsetY, Design type, States state) {
        var contX = _x.CanvasToControl(zoom, offsetX);
        var contY = _y.CanvasToControl(zoom, offsetY);
        var r = new Rectangle(contX - 4, contY - 4, 9, 9);
        Skin.Draw_Back(gr, type, state, r, null, false);
        Skin.Draw_Border(gr, type, state, r);
    }

    public void Mirror(PointM? p, bool vertical, bool horizontal) {
        if (p is null) { return; }

        if (vertical) { X -= (X - p.X) * 2; }
        if (horizontal) { Y -= (Y - p.Y) * 2; }
    }

    public void Move(float x, float y, bool isMouse) => SetTo(_x + x, _y + y, isMouse);

    public void OnMoved(MoveEventArgs e) => Moved?.Invoke(this, e);

    public List<string> ParseableItems() {
        List<string> result = [];

        if (_parent is not null) {
            switch (_parent) {
                case IHasKeyName item:
                    result.ParseableAdd("ParentName", item.KeyName);
                    break;

                //case ItemCollection:
                //case CreativePad:
                //    result.ParseableAdd("ParentType", "Main");
                //    break;

                default:
                    result.ParseableAdd("ParentType", _parent.GetType().FullName);
                    break;
            }
        }
        result.ParseableAdd("Name", KeyName);
        result.ParseableAdd("X", _x);
        result.ParseableAdd("Y", _y);
        result.ParseableAdd("Distance", _distance);
        result.ParseableAdd("Angle", _angle);
        //result.ParseableAdd("Tag", _tag);
        return result;
    }

    public bool ParseFinished() => true;

    public bool ParseThis(string key, string value) {
        switch (key) {
            case "parentname":
                return true;

            case "name":
                KeyName = value.FromNonCritical();
                return true;   
                
            case "tag":
                //_tag = value.FromNonCritical(); // TODO: 13.09.2024
                return true;

            case "x":
                _x = FloatParse(value);
                return true;

            case "y":
                _y = FloatParse(value);
                return true;

            case "distance":
                _distance = FloatParse(value);
                return true;

            case "angle":
                _angle = FloatParse(value);
                return true;

            case "fix": // TODO: Entfernt, 24.05.2021
                return true;

            case "moveable": // TODO: Entfernt, 24.05.2021
                return true;

            case "getsnapped": // TODO: Entfernt, 24.05.2021
                return true;

            case "primarygridsnappoint": // TODO: Entfernt, 24.05.2021
                return true;
        }

        return false;
    }

    public void SetTo(float x, float y, bool byMouse) {
        // Bewegungen unter DefaultTolerance sind reine Float-Rundung (z. B. neu gerechnete
        // Mittel-Punkte) und werden ignoriert; sonst würde jeder Ladevorgang die
        // Punkte minimal verschieben und Dateien ohne echte Änderung verändern.
        var moveX = Math.Abs(x - _x) >= DefaultTolerance;
        var moveY = Math.Abs(y - _y) >= DefaultTolerance;

        if (!moveX && !moveY) { return; }

        if (moveX) { _x = x; }
        if (moveY) { _y = y; }

        OnMoved(new MoveEventArgs(byMouse));
        OnPropertyChanged("Position");

        if (moveX) { OnFragmentChanged(new FragmentChangedEventArgs(this, PointFragmentType.X, _x, "Punkt verschoben")); }
        if (moveY) { OnFragmentChanged(new FragmentChangedEventArgs(this, PointFragmentType.Y, _y, "Punkt verschoben")); }
    }

    public void SetTo(PointM startPoint, float länge, float alpha, bool byMouse) {
        var tempVar = PolarToCartesian(länge, alpha);
        SetTo(startPoint.X + tempVar.X, Y = startPoint.Y + tempVar.Y, byMouse);
    }

    public void SetTo(PointF point, bool byMouse) => SetTo(point.X, point.Y, byMouse);

    public void SetTo(PointM point, bool byMouse) => SetTo(point.X, point.Y, byMouse);

    public void SetTo(Point point, bool byMouse) => SetTo(point.X, (float)point.Y, byMouse);

    public void SetTo(int x, int y, bool byMouse) => SetTo(x, (float)y, byMouse);

    public override string ToString() => ParseableItems().FinishParseable();

    private void OnDisposed() => Disposed?.Invoke(this, System.EventArgs.Empty);

    private void OnPropertyChanged([CallerMemberName] string propertyName = "unknown") {
        if (IsDisposed || EventSuppressor.IsSuppressed) { return; }
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    #endregion
}