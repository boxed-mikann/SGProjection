namespace SGProjection.Core.Geometry;

public readonly record struct Quad(Pt Tl, Pt Tr, Pt Br, Pt Bl)
{
    public Pt[] Points => [Tl, Tr, Br, Bl];

    public bool IsConvex(double tolerance = 1e-9)
    {
        var points = Points;
        double? sign = null;

        for (var i = 0; i < 4; i++)
        {
            var a = points[i];
            var b = points[(i + 1) % 4];
            var c = points[(i + 2) % 4];
            var cross = (b.X - a.X) * (c.Y - b.Y) - (b.Y - a.Y) * (c.X - b.X);
            if (Math.Abs(cross) <= tolerance)
            {
                continue;
            }

            var currentSign = cross > 0 ? 1d : -1d;
            if (sign is null)
            {
                sign = currentSign;
            }
            else if (sign != currentSign)
            {
                return false;
            }
        }

        return sign is not null;
    }
}
