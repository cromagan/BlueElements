// Licensed under MIT; see License.md for disclaimer, details, and extended user conditions.

namespace BlueBasics.Structs;

/// <summary>
/// Plattformunabhängiger Innenabstand (Links, Oben, Rechts, Unten) — Gegenstück zu System.Windows.Forms.Padding.
/// </summary>
public struct Padding : IEquatable<Padding> {

    #region Properties

    public int Left { get; set; }
    public int Top { get; set; }
    public int Right { get; set; }
    public int Bottom { get; set; }

    public static Padding Empty { get; } = new(0);

    #endregion

    #region Constructors

    public Padding(int all) : this(all, all, all, all) { }

    public Padding(int left, int top, int right, int bottom) {
        Left = left;
        Top = top;
        Right = right;
        Bottom = bottom;
    }

    #endregion

    #region Methods

    /// <summary>
    /// Kompakte, parsbare Darstellung: {X}, {X, Y} oder {L, T, R, B}.
    /// </summary>
    public string ToParseable() {
        if (Left == Right && Top == Bottom) {
            return Left == Top ? $"{{{Left}}}" : $"{{{Left}, {Top}}}";
        }
        return $"{{{Left}, {Top}, {Right}, {Bottom}}}";
    }

    /// <summary>
    /// Liest eine Darstellung gemäß ToParseable; leere oder defekte Angaben liefern Empty.
    /// </summary>
    public static Padding Parse(string? toParse) {
        if (toParse is not { Length: > 0 }) { return Empty; }

        var clean = toParse.FromNonCritical().RemoveChars("{}LeftTopRightBm= ");
        var w = clean.Split(',', StringSplitOptions.RemoveEmptyEntries);

        switch (w.Length) {
            case 1:
                return new Padding(IntParse(w[0]));
            case 2:
                return new Padding(IntParse(w[0]), IntParse(w[1]), IntParse(w[0]), IntParse(w[1]));
            case 4:
                return new Padding(IntParse(w[0]), IntParse(w[1]), IntParse(w[2]), IntParse(w[3]));
            default:
                return Empty;
        }
    }

    public override string ToString() => ToParseable();

    public bool Equals(Padding other) => Left == other.Left && Top == other.Top && Right == other.Right && Bottom == other.Bottom;

    public override bool Equals(object? obj) => obj is Padding other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(Left, Top, Right, Bottom);

    public static bool operator ==(Padding left, Padding right) => left.Equals(right);

    public static bool operator !=(Padding left, Padding right) => !left.Equals(right);

    #endregion
}
