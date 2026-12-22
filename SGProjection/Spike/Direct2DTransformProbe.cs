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

internal static class Direct2DTransformProbe
{
    private const int SourceWidth = 320;
    private const int SourceHeight = 240;
    private const int TargetWidth = 640;
    private const int TargetHeight = 480;
    private const int MarkerHalfSize = 6;

    private static readonly Vector2[] DestinationCorners =
    [
        new(80, 60),
        new(560, 40),
        new(520, 420),
        new(100, 400)
    ];

    private static readonly Marker[] Markers =
    [
        new(24, 24, 0, 0, 255),
        new(296, 24, 0, 255, 0),
        new(296, 216, 255, 0, 0),
        new(24, 216, 0, 255, 255)
    ];

    public static string VerifyFourCornerMapping()
    {
        using var d3dDevice = D3D11.D3D11CreateDevice(
            DriverType.Hardware,
            DeviceCreationFlags.BgraSupport);
        using var immediateContext = d3dDevice.ImmediateContext;
        using var dxgiDevice = d3dDevice.QueryInterface<IDXGIDevice>();
        using var d2dDevice = D2D1.D2D1CreateDevice(dxgiDevice);
        using var baseContext = d2dDevice.CreateDeviceContext();
        using var d2dContext = baseContext.QueryInterface<ID2D1DeviceContext1>();
        using var transform = new Transform3D(d2dContext);

        var inputPixels = CreatePattern();
        var inputProperties = new BitmapProperties1(
            new PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied),
            96,
            96);
        var inputHandle = GCHandle.Alloc(inputPixels, GCHandleType.Pinned);
        try
        {
            using var inputBitmap = d2dContext.CreateBitmap(
                new SizeI(SourceWidth, SourceHeight),
                inputHandle.AddrOfPinnedObject(),
                SourceWidth * 4,
                inputProperties);

            var renderDescription = CreateTextureDescription(
                TargetWidth,
                TargetHeight,
                ResourceUsage.Default,
                BindFlags.RenderTarget | BindFlags.ShaderResource,
                CpuAccessFlags.None);
            using var outputTexture = d3dDevice.CreateTexture2D(renderDescription);
            using var outputSurface = outputTexture.QueryInterface<IDXGISurface>();
            var targetProperties = new BitmapProperties1(
                new PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied),
                96,
                96,
                BitmapOptions.Target);
            using var targetBitmap = d2dContext.CreateBitmapFromDxgiSurface(outputSurface, targetProperties);

            var homography = SolveHomography(SourceWidth, SourceHeight, DestinationCorners);
            transform.SetInput(0, inputBitmap, true);
            transform.TransformMatrix = ToTransform3DMatrix(homography);

            d2dContext.Target = targetBitmap;
            d2dContext.BeginDraw();
            d2dContext.Clear(new Color4(0, 0, 0, 1));
            d2dContext.DrawImage(transform);
            d2dContext.EndDraw().CheckError();
            d2dContext.Target = null;

            var stagingDescription = CreateTextureDescription(
                TargetWidth,
                TargetHeight,
                ResourceUsage.Staging,
                BindFlags.None,
                CpuAccessFlags.Read);
            using var stagingTexture = d3dDevice.CreateTexture2D(stagingDescription);
            immediateContext.CopyResource(stagingTexture, outputTexture);

            var mapped = immediateContext.Map(stagingTexture, 0, MapMode.Read, Vortice.Direct3D11.MapFlags.None);
            try
            {
                var failures = new List<string>();
                foreach (var marker in Markers)
                {
                    var expected = MapPoint(homography, marker.X, marker.Y);
                    var observed = FindMarker(mapped, marker);
                    var error = Vector2.Distance(expected, observed);
                    if (error > 2.5f)
                    {
                        failures.Add($"expected {FormatPoint(expected)}, got {FormatPoint(observed)} (error {error:F2}px)");
                    }
                }

                if (failures.Count > 0)
                {
                    throw new InvalidOperationException(
                        "Transform3Dの四隅射影検証に失敗しました: " + string.Join("; ", failures));
                }
            }
            finally
            {
                immediateContext.Unmap(stagingTexture, 0);
            }

            return "四隅の射影を読み戻しで確認しました。\n許容誤差: 2.5px以内（4点すべて）";
        }
        finally
        {
            inputHandle.Free();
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
                var grid = x % 32 == 0 || y % 32 == 0;
                pixels[index] = grid ? (byte)100 : (byte)24;
                pixels[index + 1] = grid ? (byte)100 : (byte)24;
                pixels[index + 2] = grid ? (byte)100 : (byte)24;
                pixels[index + 3] = 255;
            }
        }

        foreach (var marker in Markers)
        {
            for (var y = marker.Y - MarkerHalfSize; y <= marker.Y + MarkerHalfSize; y++)
            {
                for (var x = marker.X - MarkerHalfSize; x <= marker.X + MarkerHalfSize; x++)
                {
                    var index = (y * SourceWidth + x) * 4;
                    pixels[index] = marker.Blue;
                    pixels[index + 1] = marker.Green;
                    pixels[index + 2] = marker.Red;
                }
            }
        }

        return pixels;
    }

    private static Texture2DDescription CreateTextureDescription(
        int width,
        int height,
        ResourceUsage usage,
        BindFlags bindFlags,
        CpuAccessFlags cpuAccessFlags) => new(
            Format.B8G8R8A8_UNorm,
            (uint)width,
            (uint)height,
            1,
            1,
            bindFlags,
            usage,
            cpuAccessFlags,
            1,
            0,
            ResourceOptionFlags.None);

    private static double[] SolveHomography(int width, int height, Vector2[] corners)
    {
        var source = new[]
        {
            new Vector2(0, 0),
            new Vector2(width, 0),
            new Vector2(width, height),
            new Vector2(0, height)
        };
        var equations = new double[8, 9];
        for (var i = 0; i < 4; i++)
        {
            var x = source[i].X;
            var y = source[i].Y;
            var u = corners[i].X;
            var v = corners[i].Y;
            var row = i * 2;
            equations[row, 0] = x;
            equations[row, 1] = y;
            equations[row, 2] = 1;
            equations[row, 6] = -u * x;
            equations[row, 7] = -u * y;
            equations[row, 8] = u;
            equations[row + 1, 3] = x;
            equations[row + 1, 4] = y;
            equations[row + 1, 5] = 1;
            equations[row + 1, 6] = -v * x;
            equations[row + 1, 7] = -v * y;
            equations[row + 1, 8] = v;
        }

        for (var column = 0; column < 8; column++)
        {
            var pivot = column;
            for (var row = column + 1; row < 8; row++)
            {
                if (Math.Abs(equations[row, column]) > Math.Abs(equations[pivot, column]))
                {
                    pivot = row;
                }
            }

            if (Math.Abs(equations[pivot, column]) < 1e-12)
            {
                throw new InvalidOperationException("検証用の射影行列を計算できません。");
            }

            for (var j = column; j <= 8; j++)
            {
                (equations[column, j], equations[pivot, j]) =
                    (equations[pivot, j], equations[column, j]);
            }

            var divisor = equations[column, column];
            for (var j = column; j <= 8; j++)
            {
                equations[column, j] /= divisor;
            }

            for (var row = 0; row < 8; row++)
            {
                if (row == column)
                {
                    continue;
                }

                var factor = equations[row, column];
                for (var j = column; j <= 8; j++)
                {
                    equations[row, j] -= factor * equations[column, j];
                }
            }
        }

        return Enumerable.Range(0, 8).Select(i => equations[i, 8]).ToArray();
    }

    private static Matrix4x4 ToTransform3DMatrix(double[] h) => new(
        (float)h[0], (float)h[3], 0, (float)h[6],
        (float)h[1], (float)h[4], 0, (float)h[7],
        0, 0, 1, 0,
        (float)h[2], (float)h[5], 0, 1);

    private static Vector2 MapPoint(double[] h, float x, float y)
    {
        var denominator = h[6] * x + h[7] * y + 1;
        return new Vector2(
            (float)((h[0] * x + h[1] * y + h[2]) / denominator),
            (float)((h[3] * x + h[4] * y + h[5]) / denominator));
    }

    private static Vector2 FindMarker(MappedSubresource mapped, Marker marker)
    {
        var sumX = 0d;
        var sumY = 0d;
        var count = 0;
        for (var y = 0; y < TargetHeight; y++)
        {
            for (var x = 0; x < TargetWidth; x++)
            {
                var pixel = Marshal.ReadInt32(mapped.DataPointer, y * (int)mapped.RowPitch + x * 4);
                var blue = (byte)(pixel & 0xFF);
                var green = (byte)((pixel >> 8) & 0xFF);
                var red = (byte)((pixel >> 16) & 0xFF);
                if (red == marker.Red && green == marker.Green && blue == marker.Blue)
                {
                    sumX += x + 0.5;
                    sumY += y + 0.5;
                    count++;
                }
            }
        }

        if (count == 0)
        {
            throw new InvalidOperationException($"色マーカー ({marker.X}, {marker.Y}) を読み戻し画像で検出できません。");
        }

        return new Vector2((float)(sumX / count), (float)(sumY / count));
    }

    private static string FormatPoint(Vector2 point) => $"({point.X:F1}, {point.Y:F1})";

    private readonly record struct Marker(int X, int Y, byte Blue, byte Green, byte Red);
}
