using System.Runtime.InteropServices;
using Vortice.DCommon;
using Vortice.Direct2D1;
using Vortice.Direct2D1.Effects;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;

namespace SGProjection.Spike;

internal static class MorphologyProbe
{
    private const int Width = 128;
    private const int Height = 64;
    private const int LineLeft = 52;
    private const int LineRight = 75;
    private const int KernelWidth = 5;

    public static string VerifyBlackLineExpansion()
    {
        using var d3dDevice = D3D11.D3D11CreateDevice(DriverType.Hardware, DeviceCreationFlags.BgraSupport);
        using var immediateContext = d3dDevice.ImmediateContext;
        using var dxgiDevice = d3dDevice.QueryInterface<IDXGIDevice>();
        using var d2dDevice = D2D1.D2D1CreateDevice(dxgiDevice);
        using var baseContext = d2dDevice.CreateDeviceContext();
        using var d2dContext = baseContext.QueryInterface<ID2D1DeviceContext1>();
        using var morphology = new Morphology(d2dContext);

        var pixels = CreateInputPattern();
        var inputProperties = new BitmapProperties1(
            new PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied),
            96,
            96);
        var pinnedPixels = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try
        {
            using var inputBitmap = d2dContext.CreateBitmap(
                new SizeI(Width, Height),
                pinnedPixels.AddrOfPinnedObject(),
                Width * 4,
                inputProperties);
            using var outputTexture = d3dDevice.CreateTexture2D(new Texture2DDescription(
                Format.B8G8R8A8_UNorm,
                (uint)Width,
                (uint)Height,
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
                (uint)Width,
                (uint)Height,
                1,
                1,
                BindFlags.None,
                ResourceUsage.Staging,
                CpuAccessFlags.Read,
                1,
                0,
                ResourceOptionFlags.None));

            morphology.SetInput(0, inputBitmap, true);
            morphology.Width = KernelWidth;
            morphology.Height = 1;
            d2dContext.Target = targetBitmap;

            var originalBlackPixels = CountBlackLinePixels(pixels, Width * 4, Height / 2);
            var erodedBlackPixels = RenderAndCountBlackPixels(
                d2dContext,
                immediateContext,
                morphology,
                outputTexture,
                stagingTexture,
                MorphologyMode.Erode);
            var dilatedBlackPixels = RenderAndCountBlackPixels(
                d2dContext,
                immediateContext,
                morphology,
                outputTexture,
                stagingTexture,
                MorphologyMode.Dilate);

            if (erodedBlackPixels <= originalBlackPixels || dilatedBlackPixels >= originalBlackPixels)
            {
                throw new InvalidOperationException(
                    $"黒線の方向判定に失敗しました。入力={originalBlackPixels}px、Erode={erodedBlackPixels}px、Dilate={dilatedBlackPixels}px");
            }

            return $"黒線は Erode で太くなり、Dilate で細くなることを確認しました。\n入力: {originalBlackPixels}px / Erode: {erodedBlackPixels}px / Dilate: {dilatedBlackPixels}px（中央行の黒画素数）";
        }
        finally
        {
            d2dContext.Target = null;
            pinnedPixels.Free();
        }
    }

    private static byte[] CreateInputPattern()
    {
        var pixels = new byte[Width * Height * 4];
        for (var y = 0; y < Height; y++)
        {
            for (var x = 0; x < Width; x++)
            {
                var index = (y * Width + x) * 4;
                var value = x >= LineLeft && x <= LineRight ? (byte)0 : (byte)255;
                pixels[index] = value;
                pixels[index + 1] = value;
                pixels[index + 2] = value;
                pixels[index + 3] = 255;
            }
        }

        return pixels;
    }

    private static int RenderAndCountBlackPixels(
        ID2D1DeviceContext1 d2dContext,
        ID3D11DeviceContext immediateContext,
        Morphology morphology,
        ID3D11Texture2D outputTexture,
        ID3D11Texture2D stagingTexture,
        MorphologyMode mode)
    {
        morphology.Mode = mode;
        d2dContext.BeginDraw();
        d2dContext.Clear(new Color4(1, 1, 1, 1));
        d2dContext.DrawImage(morphology);
        d2dContext.EndDraw().CheckError();
        immediateContext.CopyResource(stagingTexture, outputTexture);

        var mapped = immediateContext.Map(stagingTexture, 0, MapMode.Read, Vortice.Direct3D11.MapFlags.None);
        try
        {
            return CountBlackLinePixels(mapped.DataPointer, (int)mapped.RowPitch, Height / 2);
        }
        finally
        {
            immediateContext.Unmap(stagingTexture, 0);
        }
    }

    private static int CountBlackLinePixels(byte[] pixels, int rowPitch, int y)
    {
        var count = 0;
        var rowStart = y * rowPitch;
        for (var x = 0; x < Width; x++)
        {
            var index = rowStart + x * 4;
            if (pixels[index] < 16 && pixels[index + 1] < 16 && pixels[index + 2] < 16)
            {
                count++;
            }
        }

        return count;
    }

    private static int CountBlackLinePixels(nint data, int rowPitch, int y)
    {
        var count = 0;
        var rowStart = y * rowPitch;
        for (var x = 0; x < Width; x++)
        {
            var pixel = Marshal.ReadInt32(data, rowStart + x * 4);
            if ((pixel & 0xFF) < 16 && ((pixel >> 8) & 0xFF) < 16 && ((pixel >> 16) & 0xFF) < 16)
            {
                count++;
            }
        }

        return count;
    }
}
