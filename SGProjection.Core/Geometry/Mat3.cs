namespace SGProjection.Core.Geometry;

public readonly record struct Mat3
{
    private readonly double[] _values;

    public Mat3(params double[] values)
    {
        if (values.Length != 9)
        {
            throw new ArgumentException("A 3x3 matrix requires 9 values.", nameof(values));
        }

        _values = (double[])values.Clone();
    }

    public double this[int row, int column] => _values[row * 3 + column];

    public static Mat3 Identity => new(1, 0, 0, 0, 1, 0, 0, 0, 1);

    public static Mat3 Multiply(Mat3 left, Mat3 right)
    {
        var values = new double[9];
        for (var row = 0; row < 3; row++)
        {
            for (var column = 0; column < 3; column++)
            {
                values[row * 3 + column] =
                    left[row, 0] * right[0, column] +
                    left[row, 1] * right[1, column] +
                    left[row, 2] * right[2, column];
            }
        }

        return new Mat3(values);
    }

    public static bool TryInverse(Mat3 matrix, out Mat3 inverse)
    {
        var a = matrix[0, 0];
        var b = matrix[0, 1];
        var c = matrix[0, 2];
        var d = matrix[1, 0];
        var e = matrix[1, 1];
        var f = matrix[1, 2];
        var g = matrix[2, 0];
        var h = matrix[2, 1];
        var i = matrix[2, 2];

        var determinant =
            a * (e * i - f * h) -
            b * (d * i - f * g) +
            c * (d * h - e * g);
        if (Math.Abs(determinant) < 1e-12)
        {
            inverse = default;
            return false;
        }

        var scale = 1d / determinant;
        inverse = new Mat3(
            (e * i - f * h) * scale,
            (c * h - b * i) * scale,
            (b * f - c * e) * scale,
            (f * g - d * i) * scale,
            (a * i - c * g) * scale,
            (c * d - a * f) * scale,
            (d * h - e * g) * scale,
            (b * g - a * h) * scale,
            (a * e - b * d) * scale);
        return true;
    }

    public Pt Apply(Pt point)
    {
        var x = point.X;
        var y = point.Y;
        var w = this[2, 0] * x + this[2, 1] * y + this[2, 2];
        if (Math.Abs(w) < 1e-12)
        {
            throw new InvalidOperationException("The transformed homogeneous coordinate is zero.");
        }

        return new Pt(
            (this[0, 0] * x + this[0, 1] * y + this[0, 2]) / w,
            (this[1, 0] * x + this[1, 1] * y + this[1, 2]) / w);
    }

    public bool TryApply(Pt point, out Pt transformed)
    {
        var w = this[2, 0] * point.X + this[2, 1] * point.Y + this[2, 2];
        if (Math.Abs(w) < 1e-12)
        {
            transformed = default;
            return false;
        }

        transformed = new Pt(
            (this[0, 0] * point.X + this[0, 1] * point.Y + this[0, 2]) / w,
            (this[1, 0] * point.X + this[1, 1] * point.Y + this[1, 2]) / w);
        return true;
    }
}
