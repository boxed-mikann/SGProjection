using System.Numerics;
using System.Runtime.InteropServices;
using Vortice.Direct2D1;
using Vortice.Direct2D1.Effects;
using Vortice.DCommon;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;

namespace SGProjection.Spike;

internal static class ScaleDownsamplingProbe
{
    private const int SourceWidth = 3840;
    private const int SourceHeight = 2160;
    private const int TargetWidth = 1920;
    private const int TargetHeight = 1080;

    public static string Verify4kTo1080P()
    {
        using var d3dDevice = D3D11.D3D11CreateDevice(DriverType.Hardware, DeviceCreationFlags.BgraSupport);
        using var immediateContext = d3dDevice.ImmediateContext;
        using var dxgiDevice = d3dDevice.QueryInterface<IDXGIDevice>();
        using var d2dDevice = D2D1.D2D1CreateDevice(dxgiDevice);
        using var baseContext = d2dDevice.CreateDeviceContext();
        using var d2dContext = baseContext.QueryInterface<ID2D1DeviceContext1>();

        var pixels = CreatePattern();
        var inputProperties = new BitmapProperties1(
            new PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied),
            96,
            96);
        var pinnedPixels = GCHandle.Alloc(pixels, GCHandleType.Pinned);

        try
        {
            using var inputBitmap = d2dContext.CreateBitmap(
                new SizeI(SourceWidth, SourceHeight),
                pinnedPixels.AddrOfPinnedObject(),
                SourceWidth * 4,
                inputProperties);
            using var outputTexture = d3dDevice.CreateTexture2D(new Texture2DDescription(
                Format.B8G8R8A8_UNorm,
                TargetWidth,
                TargetHeight,
                1,
                1,
                BindFlags.RenderTarget | BindFlags.ShaderResource,
                ResourceUsage.Default,
                CpuAccessFlags.None,
                1,
                0,
                ResourceOptionFlags.None));
            using var outputSurface = outputTexture.QueryInterface<IDXGISurface>();
            using var targetBitmap = d2dContext.CreateBitmapFromDxgiSurface(
                outputSurface,
                new BitmapProperties1(
                    new PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied),
                    96,
                    96,
                    BitmapOptions.Target));
            using var stagingTexture = d3dDevice.CreateTexture2D(new Texture2DDescription(
                Format.B8G8R8A8_UNorm,
                TargetWidth,
                TargetHeight,
                1,
                1,
                BindFlags.None,
                ResourceUsage.Staging,
                CpuAccessFlags.Read,
                1,
                0,
                ResourceOptionFlags.None));

            using var linearScale = new Scale(d2dContext);
            linearScale.SetInput(0, inputBitmap, true);
            linearScale.SetValue((int)ScaleProperties.Scale, new Vector2(0.5f, 0.5f));
            linearScale.SetValue((int)ScaleProperties.CenterPoint, new Vector2(SourceWidth * 0.5f, SourceHeight * 0.5f));
            linearScale.SetValueByName(
                "InterpolationMode",
                PropertyType.Enum,
                BitConverter.GetBytes((int)ScaleInterpolationMode.Linear),
                sizeof(int));

            using var cubicScale = new Scale(d2dContext);
            cubicScale.SetInput(0, inputBitmap, true);
            cubicScale.SetValue((int)ScaleProperties.Scale, new Vector2(0.5f, 0.5f));
            cubicScale.SetValue((int)ScaleProperties.CenterPoint, new Vector2(SourceWidth * 0.5f, SourceHeight * 0.5f));
            cubicScale.SetValueByName(
                "InterpolationMode",
                PropertyType.Enum,
                BitConverter.GetBytes((int)ScaleInterpolationMode.HighQualityCubic),
                sizeof(int));
            cubicScale.SetValue((int)ScaleProperties.Sharpness, 0.5f);

            d2dContext.Target = targetBitmap;
            var linear = RenderAndMeasure(d2dContext, immediateContext, linearScale, outputTexture, stagingTexture);
            var cubic = RenderAndMeasure(d2dContext, immediateContext, cubicScale, outputTexture, stagingTexture);

            if (cubic.MissingLineRate > linear.MissingLineRate || cubic.AverageDarkRunLength < 0.75d)
            {
                throw new InvalidOperationException(
                    $"HighQualityCubicの縮小線安定性がLinearを上回りませんでした。Linear: 欠落={linear.MissingLineRate:P1}, 暗線平均幅={linear.AverageDarkRunLength:F2}px; Cubic: 欠落={cubic.MissingLineRate:P1}, 暗線平均幅={cubic.AverageDarkRunLength:F2}px");
            }

            return "4K (3840x2160) から1080p (1920x1080) の縮小線安定性を確認しました。\n" +
                   $"Linear: 欠落線={linear.MissingLineRate:P1}、暗線平均幅={linear.AverageDarkRunLength:F2}px / " +
                   $"HighQualityCubic: 欠落線={cubic.MissingLineRate:P1}、暗線平均幅={cubic.AverageDarkRunLength:F2}px";
        }
        finally
        {
            d2dContext.Target = null;
            pinnedPixels.Free();
        }
    }

    private static byte[] CreatePattern()
    {
        var pixels = new byte[SourceWidth * SourceHeight * 4];
        for (var y = 0; y < SourceHeight; y++)
        {
            for (var x = 0; x < SourceWidth; x++)
            {
                var index = (y * SourceWidth + x) * 4;
                var verticalLine = x % 48 < 2;
                var dark = verticalLine;
                var value = dark ? (byte)16 : (byte)232;
                pixels[index] = value;
                pixels[index + 1] = value;
                pixels[index + 2] = value;
                pixels[index + 3] = 255;
            }
        }

        return pixels;
    }

    private static LineMetrics RenderAndMeasure(
        ID2D1DeviceContext1 d2dContext,
        ID3D11DeviceContext immediateContext,
        Scale scale,
        ID3D11Texture2D outputTexture,
        ID3D11Texture2D stagingTexture)
    {
        d2dContext.BeginDraw();
        d2dContext.Clear(new Color4(1, 1, 1, 1));
        d2dContext.DrawImage(scale);
        d2dContext.EndDraw().CheckError();
        immediateContext.CopyResource(stagingTexture, outputTexture);

        var mapped = immediateContext.Map(stagingTexture, 0, MapMode.Read, Vortice.Direct3D11.MapFlags.None);
        try
        {
            return MeasureVerticalLines(mapped.DataPointer, (int)mapped.RowPitch);
        }
        finally
        {
            immediateContext.Unmap(stagingTexture, 0);
        }
    }

    private static LineMetrics MeasureVerticalLines(nint data, int rowPitch)
    {
        var expectedLineCount = TargetWidth / 24;
        var detected = 0;
        var runLengths = new List<int>();

        var y = TargetHeight / 2;
        var rowStart = y * rowPitch;
        var inDarkRun = false;
        var runLength = 0;

        for (var x = 0; x < TargetWidth; x++)
        {
            var pixel = Marshal.ReadInt32(data, rowStart + x * 4);
            var red = (byte)((pixel >> 16) & 0xFF);
            var green = (byte)((pixel >> 8) & 0xFF);
            var blue = (byte)(pixel & 0xFF);
            var dark = red < 100 && green < 100 && blue < 100;

            if (dark)
            {
                if (!inDarkRun)
                {
                    inDarkRun = true;
                    runLength = 0;
                }

                runLength++;
            }
            else if (inDarkRun)
            {
                runLengths.Add(runLength);
                detected++;
                inDarkRun = false;
            }
        }

        if (inDarkRun)
        {
            runLengths.Add(runLength);
            detected++;
        }

        var missing = Math.Max(0, expectedLineCount - detected);
        var missingRate = expectedLineCount == 0 ? 0 : (double)missing / expectedLineCount;
        var averageRunLength = runLengths.Count == 0 ? 0 : runLengths.Average();
        return new LineMetrics(missingRate, averageRunLength);
    }

    private readonly record struct LineMetrics(double MissingLineRate, double AverageDarkRunLength);
}
