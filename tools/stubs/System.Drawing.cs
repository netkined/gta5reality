// ============================================================================
//  COMPILE-TIME ONLY — System.Drawing shim (never shipped to the game)
//  Assembly identity kept equal to .NET Framework's System.Drawing (4.0.0.0)
//  so assemblies compiled against this shim bind to the real framework
//  assembly at runtime.
// ============================================================================
using System;
using System.Reflection;

[assembly: AssemblyVersion("4.0.0.0")]
[assembly: AssemblyFileVersion("4.0.0.0")]
[assembly: AssemblyTitle("COMPILE-TIME SHIM: System.Drawing")]

namespace System.Drawing
{
    public struct Color : IEquatable<Color>
    {
        public byte A { get; set; }
        public byte R { get; set; }
        public byte G { get; set; }
        public byte B { get; set; }

        public Color(byte a, byte r, byte g, byte b) { A = a; R = r; G = g; B = b; }

        public static Color FromArgb(int argb)
        {
            unchecked
            {
                return new Color(
                    (byte)((argb >> 24) & 0xFF),
                    (byte)((argb >> 16) & 0xFF),
                    (byte)((argb >> 8) & 0xFF),
                    (byte)(argb & 0xFF));
            }
        }

        public static Color FromArgb(int r, int g, int b) => FromArgb(255, r, g, b);

        public static Color FromArgb(int a, int r, int g, int b)
        {
            return new Color((byte)Clamp255(a), (byte)Clamp255(r), (byte)Clamp255(g), (byte)Clamp255(b));
        }

        private static int Clamp255(int v) => v < 0 ? 0 : (v > 255 ? 255 : v);

        public int ToArgb()
        {
            unchecked
            {
                return (A << 24) | (R << 16) | (G << 8) | B;
            }
        }

        public bool Equals(Color other) => A == other.A && R == other.R && G == other.G && B == other.B;
        public override bool Equals(object obj) => obj is Color c && Equals(c);
        public override int GetHashCode() => ToArgb();
        public override string ToString() => "[Shim Color]";

        public static bool operator ==(Color left, Color right) => left.Equals(right);
        public static bool operator !=(Color left, Color right) => !left.Equals(right);

        public static Color Transparent => FromArgb(0, 255, 255, 255);
        public static Color White => FromArgb(255, 255, 255, 255);
        public static Color WhiteSmoke => FromArgb(245, 245, 245);
        public static Color Red => FromArgb(255, 0, 0);
        public static Color RedDark => FromArgb(139, 0, 0);
        public static Color Green => FromArgb(0, 128, 0);
        public static Color LightGreen => FromArgb(144, 238, 144);
        public static Color Blue => FromArgb(0, 0, 255);
        public static Color BlueDark => FromArgb(0, 0, 139);
        public static Color SkyBlue => FromArgb(135, 206, 235);
        public static Color SandyBrown => FromArgb(244, 164, 96);
        public static Color Yellow => FromArgb(255, 255, 0);
    }

    public struct Point : IEquatable<Point>
    {
        public int X { get; set; }
        public int Y { get; set; }
        public Point(int x, int y) { X = x; Y = y; }
        public static Point Empty => new Point(0, 0);
        public bool Equals(Point other) => X == other.X && Y == other.Y;
        public override bool Equals(object obj) => obj is Point p && Equals(p);
        public override int GetHashCode() => X ^ (Y << 16);
        public static implicit operator PointF(Point p) => new PointF(p.X, p.Y);
    }

    public struct PointF : IEquatable<PointF>
    {
        public float X { get; set; }
        public float Y { get; set; }
        public PointF(float x, float y) { X = x; Y = y; }
        public static PointF Empty => new PointF(0f, 0f);
        public bool Equals(PointF other) => X.Equals(other.X) && Y.Equals(other.Y);
        public override bool Equals(object obj) => obj is PointF p && Equals(p);
        public override int GetHashCode() => X.GetHashCode() ^ (Y.GetHashCode() << 16);
        public override string ToString() => $"{{X={X}, Y={Y}}}";
        public static PointF operator +(PointF a, PointF b) => new PointF(a.X + b.X, a.Y + b.Y);
        public static PointF operator -(PointF a, PointF b) => new PointF(a.X - b.X, a.Y - b.Y);
        public static PointF operator *(PointF a, float scalar) => new PointF(a.X * scalar, a.Y * scalar);
        public static PointF operator /(PointF a, float scalar) => new PointF(a.X / scalar, a.Y / scalar);
        public static bool operator ==(PointF a, PointF b) => a.Equals(b);
        public static bool operator !=(PointF a, PointF b) => !a.Equals(b);
    }

    public struct Size : IEquatable<Size>
    {
        public int Width { get; set; }
        public int Height { get; set; }
        public Size(int width, int height) { Width = width; Height = height; }
        public static Size Empty => new Size(0, 0);
        public bool Equals(Size other) => Width == other.Width && Height == other.Height;
        public override bool Equals(object obj) => obj is Size s && Equals(s);
        public override int GetHashCode() => Width ^ (Height << 16);
        public static implicit operator SizeF(Size s) => new SizeF(s.Width, s.Height);
    }

    public struct SizeF : IEquatable<SizeF>
    {
        public float Width { get; set; }
        public float Height { get; set; }
        public SizeF(float width, float height) { Width = width; Height = height; }
        public SizeF(PointF point) { Width = point.X; Height = point.Y; }
        public SizeF(Size size) { Width = size.Width; Height = size.Height; }
        public static SizeF Empty => new SizeF(0f, 0f);
        public bool IsEmpty => Width == 0f && Height == 0f;
        public bool Equals(SizeF other) => Width.Equals(other.Width) && Height.Equals(other.Height);
        public override bool Equals(object obj) => obj is SizeF s && Equals(s);
        public override int GetHashCode() => Width.GetHashCode() ^ (Height.GetHashCode() << 16);
        public override string ToString() => $"{{Width={Width}, Height={Height}}}";
        public static SizeF operator +(SizeF a, SizeF b) => new SizeF(a.Width + b.Width, a.Height + b.Height);
        public static SizeF operator -(SizeF a, SizeF b) => new SizeF(a.Width - b.Width, a.Height - b.Height);
        public static SizeF operator *(SizeF a, float scalar) => new SizeF(a.Width * scalar, a.Height * scalar);
        public static SizeF operator /(SizeF a, float scalar) => new SizeF(a.Width / scalar, a.Height / scalar);
        public static bool operator ==(SizeF a, SizeF b) => a.Equals(b);
        public static bool operator !=(SizeF a, SizeF b) => !a.Equals(b);
    }
}
