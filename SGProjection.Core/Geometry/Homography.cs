namespace SGProjection.Core.Geometry;

public static class Homography
{
    private const double DegenerateTolerance = 1e-12;

    public static bool TrySquareToQuad(Quad quad, out Mat3 matrix)
    {
        if (!quad.IsConvex())
        {
            matrix = default;
            return false;
        }

        var p0 = quad.Tl;
        var p1 = quad.Tr;
        var p2 = quad.Br;
        var p3 = quad.Bl;

        var dx1 = p1.X - p2.X;
        var dx2 = p3.X - p2.X;
        var dy1 = p1.Y - p2.Y;
        var dy2 = p3.Y - p2.Y;
        var sx = p0.X - p1.X + p2.X - p3.X;
        var sy = p0.Y - p1.Y + p2.Y - p3.Y;
        var denominator = dx1 * dy2 - dx2 * dy1;

        double g;
        double h;
        if (Math.Abs(sx) <= DegenerateTolerance && Math.Abs(sy) <= DegenerateTolerance)
        {
            g = 0;
            h = 0;
        }
        else
        {
            if (Math.Abs(denominator) <= DegenerateTolerance)
            {
                matrix = default;
                return false;
            }

            g = (sx * dy2 - dx2 * sy) / denominator;
            h = (dx1 * sy - sx * dy1) / denominator;
        }

        matrix = new Mat3(
            p1.X - p0.X + g * p1.X,
            p3.X - p0.X + h * p3.X,
            p0.X,
            p1.Y - p0.Y + g * p1.Y,
            p3.Y - p0.Y + h * p3.Y,
            p0.Y,
            g,
            h,
            1);

        return Mat3.TryInverse(matrix, out _);
    }

    public static bool TryCompute(Quad captureNormalized, Quad projectorPixels, out Mat3 homography)
    {
        if (!TrySquareToQuad(captureNormalized, out var captureMatrix) ||
            !TrySquareToQuad(projectorPixels, out var projectorMatrix) ||
            !Mat3.TryInverse(captureMatrix, out var inverseCapture))
        {
            homography = default;
            return false;
        }

        homography = Mat3.Multiply(projectorMatrix, inverseCapture);

        var sourceCorners = new[] { new Pt(0, 0), new Pt(1, 0), new Pt(1, 1), new Pt(0, 1) };
        for (var i = 0; i < sourceCorners.Length; i++)
        {
            if (!homography.TryApply(sourceCorners[i], out var mapped) ||
                double.IsNaN(mapped.X) || double.IsNaN(mapped.Y) ||
                double.IsInfinity(mapped.X) || double.IsInfinity(mapped.Y))
            {
                homography = default;
                return false;
            }

            var w = homography[2, 0] * sourceCorners[i].X + homography[2, 1] * sourceCorners[i].Y + homography[2, 2];
            if (w <= 0)
            {
                homography = default;
                return false;
            }
        }

        return true;
    }

    public static bool TryMap(HomographySource source, Quad destination, out Mat3 homography)
    {
        var sourceQuad = source.CaptureNormalized;
        return TryCompute(sourceQuad, destination, out homography);
    }

    public readonly record struct HomographySource(Quad CaptureNormalized);
}
