using SGProjection.Core.State;

namespace SGProjection.Core.Geometry;

public sealed record MainRect(double Cx, double Cy, double Rotation, double WidthMm, double HeightMm);
public sealed record SubRect(double DxMm, double DyMm, double Rotation, double WidthMm, double HeightMm, string Id)
{
    public OverlayStyle? Overlay { get; init; }
}

public static class CaptureGeometry
{
    public static Quad MainCorners(MainRect main, double scale, int captureWidth, int captureHeight)
    {
        if (captureWidth <= 0 || captureHeight <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(captureWidth), "Capture dimensions must be positive.");
        }

        var pixelsPerMm = scale * Math.Sqrt(captureWidth * (double)captureHeight);
        var centerX = main.Cx * captureWidth;
        var centerY = main.Cy * captureHeight;
        var cosine = Math.Cos(main.Rotation);
        var sine = Math.Sin(main.Rotation);
        var halfWidth = main.WidthMm * 0.5 * pixelsPerMm;
        var halfHeight = main.HeightMm * 0.5 * pixelsPerMm;

        Pt Corner(double ex, double ey)
        {
            var screenX = ex * cosine - ey * sine;
            var screenY = ex * sine + ey * cosine;
            return new Pt(
                (centerX + screenX) / captureWidth,
                (centerY + screenY) / captureHeight);
        }

        return new Quad(
            Corner(-halfWidth, -halfHeight),
            Corner(halfWidth, -halfHeight),
            Corner(halfWidth, halfHeight),
            Corner(-halfWidth, halfHeight));
    }

    public static (MainRect Main, double Scale) ScaleMainFromOppositeCorner(
        MainRect main,
        double scale,
        int captureWidth,
        int captureHeight,
        int draggedCorner,
        double scaleRatio)
    {
        if (draggedCorner is < 0 or > 3)
        {
            throw new ArgumentOutOfRangeException(nameof(draggedCorner));
        }

        if (captureWidth <= 0 || captureHeight <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(captureWidth), "Capture dimensions must be positive.");
        }

        if (!double.IsFinite(scaleRatio) || scaleRatio <= 0 || !double.IsFinite(scale) || scale <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(scaleRatio), "Scale and scale ratio must be finite and positive.");
        }

        var corners = MainCornersPixels(main, scale, captureWidth, captureHeight).Points;
        var oppositeCorner = (draggedCorner + 2) % 4;
        var anchor = corners[oppositeCorner];
        var nextScale = scale * scaleRatio;
        var rho = nextScale * Math.Sqrt(captureWidth * (double)captureHeight);
        var xSign = oppositeCorner is 0 or 3 ? -1 : 1;
        var ySign = oppositeCorner is 0 or 1 ? -1 : 1;
        var cosine = Math.Cos(main.Rotation);
        var sine = Math.Sin(main.Rotation);
        var halfWidth = main.WidthMm * 0.5 * rho;
        var halfHeight = main.HeightMm * 0.5 * rho;
        var offsetX = xSign * cosine * halfWidth - ySign * sine * halfHeight;
        var offsetY = xSign * sine * halfWidth + ySign * cosine * halfHeight;
        var nextMain = main with
        {
            Cx = (anchor.X - offsetX) / captureWidth,
            Cy = (anchor.Y - offsetY) / captureHeight
        };

        return (nextMain, nextScale);
    }

    public static ProjectState ScaleProjectFromSubCorner(
        ProjectState state,
        string subId,
        int captureWidth,
        int captureHeight,
        int draggedCorner,
        double scaleRatio)
    {
        if (draggedCorner is < 0 or > 3)
        {
            throw new ArgumentOutOfRangeException(nameof(draggedCorner));
        }

        if (captureWidth <= 0 || captureHeight <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(captureWidth), "Capture dimensions must be positive.");
        }

        if (!double.IsFinite(scaleRatio) || scaleRatio <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(scaleRatio), "Scale ratio must be finite and positive.");
        }

        var subIndex = -1;
        for (var index = 0; index < state.Subs.Length; index++)
        {
            if (state.Subs[index].Id == subId)
            {
                subIndex = index;
                break;
            }
        }

        if (subIndex < 0)
        {
            throw new ArgumentException("The sub-rectangle does not exist in the project state.", nameof(subId));
        }

        var corners = SubCornersPixels(state.Subs[subIndex], state.Main, state.Scale, captureWidth, captureHeight).Points;
        var anchor = corners[(draggedCorner + 2) % 4];
        var mainCenter = new Pt(state.Main.Cx * captureWidth, state.Main.Cy * captureHeight);
        var nextScale = state.Scale * scaleRatio;
        var nextCenter = new Pt(
            anchor.X - (anchor.X - mainCenter.X) * scaleRatio,
            anchor.Y - (anchor.Y - mainCenter.Y) * scaleRatio);

        return state with
        {
            Scale = nextScale,
            Main = state.Main with
            {
                Cx = nextCenter.X / captureWidth,
                Cy = nextCenter.Y / captureHeight
            }
        };
    }

    public static Quad MainCornersPixels(MainRect main, double scale, int captureWidth, int captureHeight)
    {
        var normalized = MainCorners(main, scale, captureWidth, captureHeight);
        var points = normalized.Points
            .Select(point => new Pt(point.X * captureWidth, point.Y * captureHeight))
            .ToArray();
        return new Quad(points[0], points[1], points[2], points[3]);
    }

    public static Quad SubCornersPixels(SubRect sub, MainRect main, double scale, int captureWidth, int captureHeight)
    {
        var normalized = SubCorners(sub, main, scale, captureWidth, captureHeight);
        var points = normalized.Points
            .Select(point => new Pt(point.X * captureWidth, point.Y * captureHeight))
            .ToArray();
        return new Quad(points[0], points[1], points[2], points[3]);
    }

    public static Quad SubCorners(SubRect sub, MainRect main, double scale, int captureWidth, int captureHeight)
    {
        var rho = scale * Math.Sqrt(captureWidth * (double)captureHeight);
        var mainCosine = Math.Cos(main.Rotation);
        var mainSine = Math.Sin(main.Rotation);
        var subCosine = Math.Cos(sub.Rotation);
        var subSine = Math.Sin(sub.Rotation);
        var centerDx = sub.DxMm * mainCosine - sub.DyMm * mainSine;
        var centerDy = sub.DxMm * mainSine + sub.DyMm * mainCosine;
        var centerX = main.Cx * captureWidth + centerDx * rho;
        var centerY = main.Cy * captureHeight + centerDy * rho;
        var halfWidth = sub.WidthMm * 0.5 * rho;
        var halfHeight = sub.HeightMm * 0.5 * rho;

        Pt Corner(double ex, double ey)
        {
            var screenX = ex * subCosine - ey * subSine;
            var screenY = ex * subSine + ey * subCosine;
            return new Pt((centerX + screenX) / captureWidth, (centerY + screenY) / captureHeight);
        }

        return new Quad(
            Corner(-halfWidth, -halfHeight),
            Corner(halfWidth, -halfHeight),
            Corner(halfWidth, halfHeight),
            Corner(-halfWidth, halfHeight));
    }
}
