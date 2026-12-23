namespace SGProjection.Core.Geometry;

public static class ScaleMath
{
    public static double ScaleForMainSize(double currentScale, double oldWidth, double oldHeight, double newWidth, double newHeight)
    {
        if (currentScale <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(currentScale));
        }
        if (oldWidth <= 0 || oldHeight <= 0 || newWidth <= 0 || newHeight <= 0)
        {
            throw new ArgumentOutOfRangeException("Width and height values must be positive.");
        }

        return currentScale * Math.Sqrt((oldWidth * oldHeight) / (newWidth * newHeight));
    }

    public static bool TryScaleForMainSize(double currentScale, double oldWidth, double oldHeight, double newWidth, double newHeight, out double newScale)
    {
        if (currentScale <= 0 || oldWidth <= 0 || oldHeight <= 0 || newWidth <= 0 || newHeight <= 0 ||
            double.IsNaN(currentScale) || double.IsInfinity(currentScale) ||
            double.IsNaN(oldWidth) || double.IsInfinity(oldWidth) ||
            double.IsNaN(oldHeight) || double.IsInfinity(oldHeight) ||
            double.IsNaN(newWidth) || double.IsInfinity(newWidth) ||
            double.IsNaN(newHeight) || double.IsInfinity(newHeight))
        {
            newScale = 0;
            return false;
        }

        newScale = ScaleForMainSize(currentScale, oldWidth, oldHeight, newWidth, newHeight);
        return newScale > 0 && double.IsFinite(newScale);
    }
}
