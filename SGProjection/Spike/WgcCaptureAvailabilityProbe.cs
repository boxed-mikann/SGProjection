using Windows.Graphics.Capture;

namespace SGProjection.Spike;

internal static class WgcCaptureAvailabilityProbe
{
    public static bool IsSupported() => GraphicsCaptureSession.IsSupported();
}
