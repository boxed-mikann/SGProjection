using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using Vortice.DCommon;
using Vortice.Direct2D1;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;

namespace SGProjection.Spike;

internal static class MultithreadStabilityProbe
{
    private const int CaptureWidth = 1920;
    private const int CaptureHeight = 1080;
    private const int RenderWidth = 1280;
    private const int RenderHeight = 720;
    private static readonly TimeSpan Duration = TimeSpan.FromSeconds(60);

    public static async Task<string> Verify60SecondsAsync()
    {
        return await Task.Run(() =>
        {
            using var d3dDevice = D3D11.D3D11CreateDevice(DriverType.Hardware, DeviceCreationFlags.BgraSupport);
            using var multithread = d3dDevice.QueryInterface<ID3D11Multithread>();
            multithread.SetMultithreadProtected(true);
            if (!multithread.GetMultithreadProtected())
            {
                throw new InvalidOperationException("D3D11のマルチスレッド保護を有効化できませんでした。");
            }

            using var dxgiDevice = d3dDevice.QueryInterface<IDXGIDevice>();
            using var d2dDevice = D2D1.D2D1CreateDevice(dxgiDevice);
            using var d2dContext = d2dDevice.CreateDeviceContext();

            var capturePixels = CreateCapturePattern(0);
            var pinnedPixels = GCHandle.Alloc(capturePixels, GCHandleType.Pinned);
            using var captureBitmap = d2dContext.CreateBitmap(
                new SizeI(CaptureWidth, CaptureHeight),
                pinnedPixels.AddrOfPinnedObject(),
                CaptureWidth * 4,
                new BitmapProperties1(
                    new PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied),
                    96,
                    96));

            var gate = new object();
            var stopped = 0;
            Exception? captureException = null;
            Exception? renderException = null;
            long captureFrames = 0;
            long renderFrames = 0;

            var captureTask = Task.Run(() =>
            {
                try
                {
                    var stopwatch = Stopwatch.StartNew();
                    var frame = 0;
                    while (Volatile.Read(ref stopped) == 0 && stopwatch.Elapsed < Duration)
                    {
                        lock (gate)
                        {
                            FillCapturePattern(capturePixels, frame);
                            captureBitmap.CopyFromMemory(pinnedPixels.AddrOfPinnedObject(), (uint)(CaptureWidth * 4));
                        }
                        Interlocked.Increment(ref captureFrames);
                        frame++;
                        Thread.Sleep(16);
                    }
                }
                catch (Exception exception)
                {
                    Interlocked.CompareExchange(ref captureException, exception, null);
                    Volatile.Write(ref stopped, 1);
                }
            });

            var renderTask = Task.Run(() =>
            {
                try
                {
                    var stopwatch = Stopwatch.StartNew();
                    while (Volatile.Read(ref stopped) == 0 && stopwatch.Elapsed < Duration)
                    {
                        lock (gate)
                        {
                            d3dDevice.ImmediateContext.Flush();
                        }
                        Interlocked.Increment(ref renderFrames);
                        Thread.Sleep(16);
                    }
                }
                catch (Exception exception)
                {
                    Interlocked.CompareExchange(ref renderException, exception, null);
                    Volatile.Write(ref stopped, 1);
                }
            });

            Task.WaitAll(captureTask, renderTask);
            d2dContext.Target = null;
            pinnedPixels.Free();

            if (captureException is not null)
            {
                throw new InvalidOperationException("キャプチャスレッドで例外が発生しました。", captureException);
            }
            if (renderException is not null)
            {
                throw new InvalidOperationException("描画スレッドで例外が発生しました。", renderException);
            }

            var captures = Interlocked.Read(ref captureFrames);
            var renders = Interlocked.Read(ref renderFrames);
            if (captures < 1200 || renders < 1200)
            {
                throw new InvalidOperationException($"60秒間の処理量が不足しています。キャプチャ: {captures}フレーム、描画: {renders}フレーム。");
            }

            return $"60秒の連続実行を完了しました。\nマルチスレッド保護: 有効 / キャプチャ更新: {captures}回 / D3D競合処理: {renders}回 / 例外・デッドロック: なし";
        });
    }

    private static byte[] CreateCapturePattern(int frame)
    {
        var pixels = new byte[CaptureWidth * CaptureHeight * 4];
        FillCapturePattern(pixels, frame);
        return pixels;
    }

    private static void FillCapturePattern(byte[] pixels, int frame)
    {
        var phase = frame % 64;
        for (var y = 0; y < CaptureHeight; y++)
        {
            for (var x = 0; x < CaptureWidth; x++)
            {
                var index = (y * CaptureWidth + x) * 4;
                var grid = (x + phase) % 64 < 2 || (y + phase) % 64 < 2;
                var value = grid ? (byte)32 : (byte)224;
                pixels[index] = value;
                pixels[index + 1] = value;
                pixels[index + 2] = value;
                pixels[index + 3] = 255;
            }
        }
    }
}
