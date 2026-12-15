namespace SteinAnimation.Core.Geometry;

/// <summary>A point with double precision, in physical screen pixels unless stated otherwise.</summary>
public readonly record struct PointD(double X, double Y);

/// <summary>A point in whole physical pixels.</summary>
public readonly record struct PointI(int X, int Y);

/// <summary>An axis-aligned rectangle with double precision. Right/Bottom are exclusive edges.</summary>
public readonly record struct RectD(double Left, double Top, double Right, double Bottom)
{
    public double Width => Right - Left;
    public double Height => Bottom - Top;
    public PointD Center => new((Left + Right) / 2, (Top + Bottom) / 2);
    public bool IsEmpty => Width <= 0 || Height <= 0;

    public static RectD FromCorners(PointD a, PointD b) =>
        new(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y));

    public bool Contains(PointD p) => p.X >= Left && p.X < Right && p.Y >= Top && p.Y < Bottom;

    public RectD Union(RectD other) => new(
        Math.Min(Left, other.Left), Math.Min(Top, other.Top),
        Math.Max(Right, other.Right), Math.Max(Bottom, other.Bottom));

    public RectD Intersect(RectD other)
    {
        var r = new RectD(
            Math.Max(Left, other.Left), Math.Max(Top, other.Top),
            Math.Min(Right, other.Right), Math.Min(Bottom, other.Bottom));
        return r.IsEmpty ? default : r;
    }

    public double Area => IsEmpty ? 0 : Width * Height;

    public RectD Inflate(double amount) => new(Left - amount, Top - amount, Right + amount, Bottom + amount);

    public RectI ToRectI() => new(
        (int)Math.Floor(Left), (int)Math.Floor(Top), (int)Math.Ceiling(Right), (int)Math.Ceiling(Bottom));
}

/// <summary>An integer rectangle in physical pixels. Right/Bottom are exclusive edges.</summary>
public readonly record struct RectI(int Left, int Top, int Right, int Bottom)
{
    public int Width => Right - Left;
    public int Height => Bottom - Top;
    public bool IsEmpty => Width <= 0 || Height <= 0;
    public RectD ToRectD() => new(Left, Top, Right, Bottom);
    public RectI Offset(int dx, int dy) => new(Left + dx, Top + dy, Right + dx, Bottom + dy);
}
