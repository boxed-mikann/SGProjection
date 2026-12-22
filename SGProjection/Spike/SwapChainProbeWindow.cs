using System.Numerics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Vortice.DCommon;
using Vortice.Direct2D1;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;
using RawRectF = Vortice.RawRectF;

namespace SGProjection.Spike;

internal sealed class SwapChainProbeWindow : Window
{
    private SwapChainSurface? _surface;

    public SwapChainProbeWindow()
    {
        Title = "SGProjection - S2 SwapChain表示検証";
        Width = 1000;
        Height = 700;
        MinWidth = 480;
        MinHeight = 360;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Brushes.Black;
        Loaded += OnLoaded;
        SizeChanged += OnSizeChanged;
        Closed += OnClosed;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            _surface = new SwapChainSurface(hwnd, title => Title = title);
            _surface.ResizeAndDraw();
        }
        catch (Exception exception)
        {
            MessageBox.Show(this, exception.ToString(), "S2 SwapChain初期化に失敗", MessageBoxButton.OK, MessageBoxImage.Error);
            Close();
        }
    }

    private void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        try
        {
            _surface?.ResizeAndDraw();
        }
        catch (Exception exception)
        {
            MessageBox.Show(this, exception.ToString(), "S2 SwapChainリサイズに失敗", MessageBoxButton.OK, MessageBoxImage.Error);
            Close();
        }
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _surface?.Dispose();
        _surface = null;
    }
}

internal sealed class SwapChainSurface : IDisposable
{
    private const uint BufferCount = 2;
    private readonly nint _hwnd;
    private readonly Action<string> _setWindowTitle;
    private readonly IDXGIFactory2 _factory;
    private readonly ID3D11Device _d3dDevice;
    private readonly ID3D11DeviceContext _immediateContext;
    private readonly ID2D1Device _d2dDevice;
    private readonly ID2D1DeviceContext _d2dContext;
    private readonly IDXGISwapChain1 _swapChain;
    private ID2D1Bitmap1? _targetBitmap;
    private ID2D1SolidColorBrush? _redBrush;
    private ID2D1SolidColorBrush? _greenBrush;
    private ID2D1SolidColorBrush? _blueBrush;
    private ID2D1SolidColorBrush? _whiteBrush;
    private uint _width;
    private uint _height;
    private bool _disposed;

    public SwapChainSurface(nint hwnd, Action<string> setWindowTitle)
    {
        _hwnd = hwnd;
        _setWindowTitle = setWindowTitle;
        _factory = DXGI.CreateDXGIFactory1<IDXGIFactory2>();
        _d3dDevice = D3D11.D3D11CreateDevice(DriverType.Hardware, DeviceCreationFlags.BgraSupport);
        _immediateContext = _d3dDevice.ImmediateContext;
        using var dxgiDevice = _d3dDevice.QueryInterface<IDXGIDevice>();
        _d2dDevice = D2D1.D2D1CreateDevice(dxgiDevice);
        _d2dContext = _d2dDevice.CreateDeviceContext();

        var description = new SwapChainDescription1
        {
            Width = 1,
            Height = 1,
            Format = Format.B8G8R8A8_UNorm,
            Stereo = false,
            SampleDescription = new SampleDescription(1, 0),
            BufferUsage = Usage.RenderTargetOutput,
            BufferCount = BufferCount,
            Scaling = Scaling.Stretch,
            SwapEffect = SwapEffect.FlipDiscard,
            AlphaMode = Vortice.DXGI.AlphaMode.Ignore,
            Flags = SwapChainFlags.None
        };
        var fullscreen = new SwapChainFullscreenDescription { Windowed = true };
        _swapChain = _factory.CreateSwapChainForHwnd(_d3dDevice, hwnd, description, fullscreen);
        _factory.MakeWindowAssociation(hwnd, WindowAssociationFlags.IgnoreAltEnter);

        _redBrush = _d2dContext.CreateSolidColorBrush(new Color4(1, 0.1f, 0.1f, 1));
        _greenBrush = _d2dContext.CreateSolidColorBrush(new Color4(0.1f, 1, 0.1f, 1));
        _blueBrush = _d2dContext.CreateSolidColorBrush(new Color4(0.1f, 0.35f, 1, 1));
        _whiteBrush = _d2dContext.CreateSolidColorBrush(new Color4(1, 1, 1, 1));
    }

    public void ResizeAndDraw()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!GetClientRect(_hwnd, out var rect))
        {
            throw new InvalidOperationException("投影ウィンドウのクライアント領域を取得できません。");
        }

        var width = (uint)(rect.Right - rect.Left);
        var height = (uint)(rect.Bottom - rect.Top);
        if (width == 0 || height == 0)
        {
            return;
        }

        if (width != _width || height != _height)
        {
            _d2dContext.Target = null;
            _targetBitmap?.Dispose();
            _targetBitmap = null;
            _swapChain.ResizeBuffers(BufferCount, width, height, Format.B8G8R8A8_UNorm, SwapChainFlags.None);
            using var backBuffer = _swapChain.GetBuffer<ID3D11Texture2D>(0);
            using var surface = backBuffer.QueryInterface<IDXGISurface>();
            _targetBitmap = _d2dContext.CreateBitmapFromDxgiSurface(surface, null);
            _d2dContext.Target = _targetBitmap;
            _width = width;
            _height = height;
        }

        DrawPattern();
        _swapChain.Present(1, PresentFlags.None).CheckError();
        var dpi = GetDpiForWindow(_hwnd);
        _setWindowTitle($"SGProjection - S2 SwapChain表示検証 | Client: {_width} × {_height}px | DPI: {dpi} ({dpi * 100 / 96}%)");
    }

    private void DrawPattern()
    {
        var width = (float)_width;
        var height = (float)_height;
        _d2dContext.BeginDraw();
        _d2dContext.Clear(new Color4(0.02f, 0.02f, 0.02f, 1));

        const float margin = 32;
        var left = margin;
        var top = margin;
        var right = Math.Max(left + 1, width - margin);
        var bottom = Math.Max(top + 1, height - margin);
        var centerX = (left + right) / 2;
        var centerY = (top + bottom) / 2;
        _d2dContext.FillRectangle(new RawRectF(left, top, centerX, centerY), _redBrush!);
        _d2dContext.FillRectangle(new RawRectF(centerX, top, right, centerY), _greenBrush!);
        _d2dContext.FillRectangle(new RawRectF(left, centerY, centerX, bottom), _blueBrush!);
        _d2dContext.DrawLine(new Vector2(left, top), new Vector2(right, top), _whiteBrush!, 2);
        _d2dContext.DrawLine(new Vector2(right, top), new Vector2(right, bottom), _whiteBrush!, 2);
        _d2dContext.DrawLine(new Vector2(right, bottom), new Vector2(left, bottom), _whiteBrush!, 2);
        _d2dContext.DrawLine(new Vector2(left, bottom), new Vector2(left, top), _whiteBrush!, 2);
        _d2dContext.DrawLine(new Vector2(centerX, top), new Vector2(centerX, bottom), _whiteBrush!, 1);
        _d2dContext.DrawLine(new Vector2(left, centerY), new Vector2(right, centerY), _whiteBrush!, 1);
        _d2dContext.EndDraw().CheckError();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _d2dContext.Target = null;
        _targetBitmap?.Dispose();
        _whiteBrush?.Dispose();
        _blueBrush?.Dispose();
        _greenBrush?.Dispose();
        _redBrush?.Dispose();
        _swapChain.Dispose();
        _d2dContext.Dispose();
        _d2dDevice.Dispose();
        _immediateContext.Dispose();
        _d3dDevice.Dispose();
        _factory.Dispose();
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetClientRect(nint hWnd, out NativeRect lpRect);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint hwnd);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }
}
