using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using Vortice.Mathematics;
using Vortice.DCommon;
using Vortice.Direct2D1;
using Vortice.Direct2D1.Effects;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using SGProjection.Core.Geometry;
using SGProjection.Core.State;
using SGProjection.Spike;
using RawRectF = Vortice.RawRectF;
using VisualTreeHelper = System.Windows.Media.VisualTreeHelper;

namespace SGProjection;

internal sealed class ProjectionTestWindow : Window
{
    private Quad _projector;
    private ProjectionTestSurface? _surface;
    private ProjectState _projectState;
    private readonly Action<ProjectState> _stateChanged;
    private readonly Action<ProjectState> _saveImmediately;
    private ProjectionWindowState _normalWindowState;
    private bool _deviceLossShutdown;

    public void UpdateCaptureFrame(CaptureFramePixels? frame) => RunRender(() => _surface?.UpdateCaptureFrame(frame));

    public void UpdateProjectState(ProjectState state)
    {
        if (state.Locked && !_projectState.Locked)
        {
            _dragIndex = -1;
            _dragAll = false;
            ReleaseMouseCapture();
        }
        _projector = state.Projector;
        _projectState = state with { Window = _projectState.Window };
        RunRender(() => _surface?.UpdateProjectState(_projectState));
    }

    public ProjectionTestWindow(
        ProjectState initialState,
        Action<ProjectState> stateChanged,
        Action<ProjectState> saveImmediately)
    {
        _projector = initialState.Projector;
        _normalWindowState = GetVisibleWindowState(initialState.Window);
        _projectState = initialState with { Window = _normalWindowState with { Open = true } };
        _stateChanged = stateChanged;
        _saveImmediately = saveImmediately;
        Title = "SGProjection - 投影画面";
        Left = _normalWindowState.X;
        Top = _normalWindowState.Y;
        Width = _normalWindowState.Width;
        Height = _normalWindowState.Height;
        WindowStartupLocation = WindowStartupLocation.Manual;
        WindowStyle = WindowStyle.SingleBorderWindow;
        Background = System.Windows.Media.Brushes.Black;
        Loaded += OnLoaded;
        SizeChanged += OnSizeChanged;
        LocationChanged += OnWindowGeometryChanged;
        StateChanged += OnWindowStateChanged;
        Closed += OnClosed;
        KeyDown += OnKeyDown;
        MouseDown += OnMouseDown;
        MouseMove += OnMouseMove;
        MouseUp += OnMouseUp;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            _surface = new ProjectionTestSurface(hwnd, () => _projector);
            _surface.UpdateProjectState(_projectState);
            _surface.ResizeAndDraw();
            if (_normalWindowState.FullScreen)
            {
                ToggleFullScreen();
            }
            else
            {
                NotifyStateChanged();
            }
        }
        catch (Exception exception)
        {
            HandleRenderFailure(exception);
        }
    }

    private void OnSizeChanged(object sender, SizeChangedEventArgs e) => RunRender(() => _surface?.ResizeAndDraw());

    private void OnWindowGeometryChanged(object? sender, EventArgs e)
    {
        if (IsLoaded && WindowState == System.Windows.WindowState.Normal)
        {
            _normalWindowState = new ProjectionWindowState(true, false, Left, Top, Width, Height);
            NotifyStateChanged();
        }
    }

    private void OnWindowStateChanged(object? sender, EventArgs e)
    {
        if (IsLoaded)
        {
            NotifyStateChanged();
        }
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        if (!_deviceLossShutdown)
        {
            _projectState = _projectState with
            {
                Projector = _projector,
                Window = _normalWindowState with { Open = false }
            };
            _stateChanged(_projectState);
        }

        _surface?.Dispose();
        _surface = null;
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F11)
        {
            ToggleFullScreen();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            if (WindowState == System.Windows.WindowState.Maximized)
            {
                WindowState = System.Windows.WindowState.Normal;
                WindowStyle = WindowStyle.SingleBorderWindow;
                Left = _normalWindowState.X;
                Top = _normalWindowState.Y;
                Width = _normalWindowState.Width;
                Height = _normalWindowState.Height;
                NotifyStateChanged();
            }
            else
            {
                Close();
            }
        }
    }

    private int _dragIndex = -1;
    private bool _dragAll;
    private Pt _dragStart;
    private Quad _dragStartQuad;

    private void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_projectState.Locked || _surface is null || _surface.Size.Width <= 0 || _surface.Size.Height <= 0)
        {
            return;
        }

        var normalized = GetNormalizedPosition(e.GetPosition(this));
        var points = _projector.Points;
        for (var i = 0; i < points.Length; i++)
        {
            if (DistanceInDips(normalized, points[i]) <= 24d)
            {
                _dragIndex = i;
                _dragStart = normalized;
                _dragStartQuad = _projector;
                CaptureMouse();
                return;
            }
        }

        if (IsInsideProjector(normalized, _projector))
        {
            _dragAll = true;
            _dragStart = normalized;
            _dragStartQuad = _projector;
            CaptureMouse();
        }
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        if (_projectState.Locked || _surface is null || _surface.Size.Width <= 0 || _surface.Size.Height <= 0 || (!_dragAll && _dragIndex < 0))
        {
            return;
        }

        var position = GetNormalizedPosition(e.GetPosition(this));
        var dx = position.X - _dragStart.X;
        var dy = position.Y - _dragStart.Y;

        Quad next;
        if (_dragAll)
        {
            next = TranslateInsideBounds(_dragStartQuad, dx, dy);
        }
        else
        {
            var points = _dragStartQuad.Points;
            points[_dragIndex] = new Pt(
                Clamp(points[_dragIndex].X + dx, 0, 1),
                Clamp(points[_dragIndex].Y + dy, 0, 1));
            next = new Quad(points[0], points[1], points[2], points[3]);
        }

        if (next.IsConvex())
        {
            _projector = next;
            RunRender(() => _surface.ResizeAndDraw());
            NotifyStateChanged();
            var points = _projector.Points;
            Title = $"SGProjection - 投影 | TL=({points[0].X:F2},{points[0].Y:F2}) TR=({points[1].X:F2},{points[1].Y:F2}) BR=({points[2].X:F2},{points[2].Y:F2}) BL=({points[3].X:F2},{points[3].Y:F2})";
        }
    }

    private void OnMouseUp(object sender, MouseButtonEventArgs e)
    {
        _dragIndex = -1;
        _dragAll = false;
        ReleaseMouseCapture();
    }

    private static ProjectionWindowState GetVisibleWindowState(ProjectionWindowState window)
    {
        var visible = window.X < SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth &&
                      window.X + window.Width > SystemParameters.VirtualScreenLeft &&
                      window.Y < SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight &&
                      window.Y + window.Height > SystemParameters.VirtualScreenTop;
        if (visible)
        {
            return window;
        }

        var width = Math.Min(window.Width, SystemParameters.PrimaryScreenWidth);
        var height = Math.Min(window.Height, SystemParameters.PrimaryScreenHeight);
        return window with
        {
            X = Math.Max(0, (SystemParameters.PrimaryScreenWidth - width) / 2),
            Y = Math.Max(0, (SystemParameters.PrimaryScreenHeight - height) / 2),
            Width = width,
            Height = height
        };
    }

    private void NotifyStateChanged()
    {
        var fullScreen = WindowState == System.Windows.WindowState.Maximized && WindowStyle == WindowStyle.None;
        _projectState = _projectState with
        {
            Projector = _projector,
            Window = _normalWindowState with { Open = true, FullScreen = fullScreen }
        };
        _stateChanged(_projectState);
    }

    private void RunRender(Action render)
    {
        try
        {
            render();
        }
        catch (Exception exception)
        {
            HandleRenderFailure(exception);
        }
    }

    private void HandleRenderFailure(Exception exception)
    {
        AppLog.Write("Projection rendering failed.", exception);
        if (IsDeviceLost(exception))
        {
            _deviceLossShutdown = true;
            var state = _projectState with
            {
                Projector = _projector,
                Window = _normalWindowState with { Open = true }
            };
            _saveImmediately(state);
            var restart = MessageBox.Show(
                this,
                "描画デバイスが失われました。状態は保存しました。アプリを再起動しますか？\n[いいえ]を選ぶと終了します。",
                "描画デバイスの喪失",
                MessageBoxButton.YesNo,
                MessageBoxImage.Error);
            if (restart == MessageBoxResult.Yes)
            {
                try
                {
                    var processPath = Environment.ProcessPath ?? throw new InvalidOperationException("アプリの実行ファイルのパスを取得できません。");
                    Process.Start(new ProcessStartInfo(processPath) { UseShellExecute = true });
                }
                catch (Exception restartException)
                {
                    AppLog.Write("Failed to restart after device loss.", restartException);
                    MessageBox.Show(this, restartException.Message, "再起動に失敗", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }

            Application.Current.Shutdown();
            return;
        }

        MessageBox.Show(this, exception.ToString(), "投影画面の描画に失敗", MessageBoxButton.OK, MessageBoxImage.Error);
        Close();
    }

    private static bool IsDeviceLost(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            var hresult = current.HResult;
            if (hresult is unchecked((int)0x887A0005) or unchecked((int)0x887A0006) or unchecked((int)0x887A0007) or unchecked((int)0x8899000C))
            {
                return true;
            }
        }

        return false;
    }

    public void ToggleFullScreen()
    {
        if (WindowState == System.Windows.WindowState.Maximized)
        {
            WindowState = System.Windows.WindowState.Normal;
            WindowStyle = WindowStyle.SingleBorderWindow;
            Left = _normalWindowState.X;
            Top = _normalWindowState.Y;
            Width = _normalWindowState.Width;
            Height = _normalWindowState.Height;
        }
        else
        {
            _normalWindowState = new ProjectionWindowState(true, false, Left, Top, Width, Height);
            WindowStyle = WindowStyle.None;
            WindowState = System.Windows.WindowState.Maximized;
        }
        NotifyStateChanged();
    }

    private static Quad TranslateInsideBounds(Quad quad, double dx, double dy)
    {
        var points = quad.Points;
        var minX = points.Min(point => point.X);
        var maxX = points.Max(point => point.X);
        var minY = points.Min(point => point.Y);
        var maxY = points.Max(point => point.Y);
        dx = Clamp(dx, -minX, 1 - maxX);
        dy = Clamp(dy, -minY, 1 - maxY);

        for (var i = 0; i < points.Length; i++)
        {
            points[i] = new Pt(points[i].X + dx, points[i].Y + dy);
        }

        return new Quad(points[0], points[1], points[2], points[3]);
    }

    private static bool IsInsideProjector(Pt point, Quad quad)
    {
        var x = point.X;
        var y = point.Y;
        var pts = quad.Points;
        var sign = 0;
        for (var i = 0; i < 4; i++)
        {
            var a = pts[i];
            var b = pts[(i + 1) % 4];
            var cross = (x - a.X) * (b.Y - a.Y) - (y - a.Y) * (b.X - a.X);
            if (Math.Abs(cross) < 1e-9)
            {
                continue;
            }

            var current = cross > 0 ? 1 : -1;
            if (sign == 0)
            {
                sign = current;
            }
            else if (sign != current)
            {
                return false;
            }
        }

        return sign != 0;
    }

    private static double Clamp(double value, double minimum, double maximum) =>
        Math.Min(maximum, Math.Max(minimum, value));

    private Pt GetNormalizedPosition(System.Windows.Point position)
    {
        var size = _surface?.Size ?? (0, 0);
        var dpi = VisualTreeHelper.GetDpi(this);
        return new Pt(position.X * dpi.DpiScaleX / size.Width, position.Y * dpi.DpiScaleY / size.Height);
    }

    private double DistanceInDips(Pt left, Pt right)
    {
        var size = _surface?.Size ?? (0, 0);
        var dpi = VisualTreeHelper.GetDpi(this);
        return Math.Sqrt(
            Math.Pow((left.X - right.X) * size.Width / dpi.DpiScaleX, 2) +
            Math.Pow((left.Y - right.Y) * size.Height / dpi.DpiScaleY, 2));
    }
}

internal sealed class ProjectionTestSurface : IDisposable
{
    private const uint BufferCount = 2;
    private const int PatternWidth = 1920;
    private const int PatternHeight = 1080;

    private readonly nint _hwnd;
    private readonly Func<Quad> _getProjector;
    private readonly IDXGIFactory2 _factory;
    private readonly ID3D11Device _d3dDevice;
    private readonly ID3D11Multithread _multithread;
    private readonly ID2D1Device _d2dDevice;
    private readonly ID2D1DeviceContext1 _d2dContext;
    private readonly IDXGISwapChain1 _swapChain;
    private readonly Transform3D _transform;
    private readonly Morphology _morphology;
    private readonly Sharpen _sharpen;
    private readonly Contrast _contrast;
    private readonly ColorMatrix _colorMatrix;
    private readonly ID2D1Bitmap _patternBitmap;
    private ID2D1Bitmap? _captureBitmap;
    private int _sourceWidth = PatternWidth;
    private int _sourceHeight = PatternHeight;
    private ProjectState _projectState = ProjectState.CreateDefault();
    private readonly ID2D1SolidColorBrush _controlBrush;
    private readonly ID2D1SolidColorBrush _overlayBrush;
    private readonly GCHandle _patternHandle;
    private ID2D1Bitmap1? _targetBitmap;
    private uint _width;
    private uint _height;

    public (double Width, double Height) Size => (_width, _height);

    public ProjectionTestSurface(nint hwnd, Func<Quad> getProjector)
    {
        _hwnd = hwnd;
        _getProjector = getProjector;
        _factory = DXGI.CreateDXGIFactory1<IDXGIFactory2>();
        _d3dDevice = D3D11.D3D11CreateDevice(DriverType.Hardware, DeviceCreationFlags.BgraSupport);
        _multithread = _d3dDevice.QueryInterface<ID3D11Multithread>();
        _multithread.SetMultithreadProtected(true);
        using var dxgiDevice = _d3dDevice.QueryInterface<IDXGIDevice>();
        _d2dDevice = D2D1.D2D1CreateDevice(dxgiDevice);
        var baseContext = _d2dDevice.CreateDeviceContext();
        _d2dContext = baseContext.QueryInterface<ID2D1DeviceContext1>();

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
        _swapChain = _factory.CreateSwapChainForHwnd(_d3dDevice, hwnd, description, new SwapChainFullscreenDescription { Windowed = true });
        _factory.MakeWindowAssociation(hwnd, WindowAssociationFlags.IgnoreAltEnter);

        var pattern = CreatePattern();
        _patternHandle = GCHandle.Alloc(pattern, GCHandleType.Pinned);
        _patternBitmap = _d2dContext.CreateBitmap(
            new SizeI(PatternWidth, PatternHeight),
            _patternHandle.AddrOfPinnedObject(),
            PatternWidth * 4,
            new BitmapProperties1(
                new PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied),
                96,
                96));
        _transform = new Transform3D(_d2dContext);
        _transform.SetInput(0, _patternBitmap, true);
        _morphology = new Morphology(_d2dContext);
        _morphology.SetInputEffect(0, _transform, true);
        _sharpen = new Sharpen(_d2dContext);
        _sharpen.SetInputEffect(0, _morphology, true);
        _contrast = new Contrast(_d2dContext);
        _contrast.SetInputEffect(0, _sharpen, true);
        _colorMatrix = new ColorMatrix(_d2dContext);
        _colorMatrix.SetInputEffect(0, _contrast, true);
        _controlBrush = _d2dContext.CreateSolidColorBrush(new Color4(1, 0.15f, 0.15f, 1));
        _overlayBrush = _d2dContext.CreateSolidColorBrush(new Color4(1, 0, 0, 0.5f));
    }

    public void UpdateProjectState(ProjectState state)
    {
        _projectState = state;
        ResizeAndDraw();
    }

    public void UpdateCaptureFrame(CaptureFramePixels? frame)
    {
        if (frame is null)
        {
            _transform.SetInput(0, _patternBitmap, true);
            _captureBitmap?.Dispose();
            _captureBitmap = null;
            _sourceWidth = PatternWidth;
            _sourceHeight = PatternHeight;
        }
        else
        {
            var pixelsHandle = GCHandle.Alloc(frame.Pixels, GCHandleType.Pinned);
            try
            {
                if (_captureBitmap is null || _sourceWidth != frame.Width || _sourceHeight != frame.Height)
                {
                    var nextBitmap = _d2dContext.CreateBitmap(
                        new SizeI(frame.Width, frame.Height),
                        pixelsHandle.AddrOfPinnedObject(),
                        (uint)(frame.Width * 4),
                        new BitmapProperties1(
                            new PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied),
                            96,
                            96));
                    _transform.SetInput(0, nextBitmap, true);
                    _captureBitmap?.Dispose();
                    _captureBitmap = nextBitmap;
                    _sourceWidth = frame.Width;
                    _sourceHeight = frame.Height;
                }
                else
                {
                    _captureBitmap.CopyFromMemory(pixelsHandle.AddrOfPinnedObject(), (uint)(frame.Width * 4));
                }
            }
            finally
            {
                pixelsHandle.Free();
            }
        }

        ResizeAndDraw();
    }

    public void ResizeAndDraw()
    {
        if (!GetClientRect(_hwnd, out var rect))
        {
            return;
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
            _swapChain.ResizeBuffers(BufferCount, width, height, Format.B8G8R8A8_UNorm, SwapChainFlags.None);
            using var backBuffer = _swapChain.GetBuffer<ID3D11Texture2D>(0);
            using var surface = backBuffer.QueryInterface<IDXGISurface>();
            _targetBitmap = _d2dContext.CreateBitmapFromDxgiSurface(surface, null);
            _d2dContext.Target = _targetBitmap;
            _width = width;
            _height = height;
        }

        Draw();
        _swapChain.Present(1, PresentFlags.None).CheckError();
    }

    private void Draw()
    {
        var projectorPixels = _getProjector();
        var points = projectorPixels.Points;
        var destination = new Quad(
            new Pt(points[0].X * _width, points[0].Y * _height),
            new Pt(points[1].X * _width, points[1].Y * _height),
            new Pt(points[2].X * _width, points[2].Y * _height),
            new Pt(points[3].X * _width, points[3].Y * _height));

        var mainCorners = CaptureGeometry.MainCornersPixels(_projectState.Main, _projectState.Scale, _sourceWidth, _sourceHeight);
        var hasHomography = Homography.TryCompute(mainCorners, destination, out var homography);
        if (hasHomography)
        {
            _transform.TransformMatrix = ToMatrix(homography);
        }

        if (_projectState.Effects.Enabled)
        {
            UpdateEffects();
        }
        var mainOverlay = GetOverlayColor(_projectState.Overlay.ColorName, (float)_projectState.Overlay.Opacity);
        _controlBrush.Color = mainOverlay;
        _d2dContext.BeginDraw();
        _d2dContext.Clear(new Color4(0, 0, 0, 1));
        _d2dContext.DrawImage(_projectState.Effects.Enabled ? _colorMatrix : _transform);
        if (hasHomography)
        {
            DrawGeometryOverlay(mainCorners, homography, _projectState.Overlay, drawGrid: true);
            foreach (var sub in _projectState.Subs)
            {
                var subCorners = CaptureGeometry.SubCorners(sub, _projectState.Main, _projectState.Scale, _sourceWidth, _sourceHeight);
                var subPixels = new Quad(
                    new Pt(subCorners.Tl.X * _sourceWidth, subCorners.Tl.Y * _sourceHeight),
                    new Pt(subCorners.Tr.X * _sourceWidth, subCorners.Tr.Y * _sourceHeight),
                    new Pt(subCorners.Br.X * _sourceWidth, subCorners.Br.Y * _sourceHeight),
                    new Pt(subCorners.Bl.X * _sourceWidth, subCorners.Bl.Y * _sourceHeight));
                DrawGeometryOverlay(subPixels, homography, sub.Overlay ?? _projectState.Overlay, drawGrid: false);
            }
        }
        foreach (var point in points)
        {
            _d2dContext.FillEllipse(
                new Ellipse(new Vector2((float)(point.X * _width), (float)(point.Y * _height)), 12, 12),
                _controlBrush);
        }
        _d2dContext.EndDraw().CheckError();
    }

    private void UpdateEffects()
    {
        var effects = _projectState.Effects;
        var radius = Math.Clamp((int)Math.Round(effects.ExpansionRadius), 0, 8);
        _morphology.Mode = MorphologyMode.Erode;
        _morphology.Width = radius * 2 + 1;
        _morphology.Height = radius * 2 + 1;
        _sharpen.Sharpness = (float)Math.Clamp(effects.Sharpen, 0, 1);
        _sharpen.Threshold = 0.1f;
        _contrast.Value = (float)Math.Clamp(effects.Contrast, 0.5, 2);
        _colorMatrix.Matrix = effects.Invert
            ? new Matrix5x4(-1, 0, 0, 0, 0, -1, 0, 0, 0, 0, -1, 0, 0, 0, 0, 1, 1, 1, 1, 0)
            : new Matrix5x4(1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0);
    }

    private void DrawGeometryOverlay(Quad source, Mat3 homography, OverlayStyle style, bool drawGrid)
    {
        _overlayBrush.Color = GetOverlayColor(style.ColorName, (float)style.Opacity);
        var points = source.Points;
        Vector2 Transform(Pt point)
        {
            if (!homography.TryApply(point, out var output))
            {
                throw new InvalidOperationException("投影オーバーレイの射影変換に失敗しました。");
            }

            return new Vector2((float)output.X, (float)output.Y);
        }

        for (var i = 0; i < 4; i++)
        {
            _d2dContext.DrawLine(Transform(points[i]), Transform(points[(i + 1) % 4]), _overlayBrush, 2);
        }

        if (!drawGrid)
        {
            return;
        }

        for (var division = 1; division < 4; division++)
        {
            var t = division / 4d;
            var top = Lerp(points[0], points[1], t);
            var bottom = Lerp(points[3], points[2], t);
            _d2dContext.DrawLine(Transform(top), Transform(bottom), _overlayBrush, 1);
            var left = Lerp(points[0], points[3], t);
            var right = Lerp(points[1], points[2], t);
            _d2dContext.DrawLine(Transform(left), Transform(right), _overlayBrush, 1);
        }

        static Pt Lerp(Pt start, Pt end, double amount) =>
            new(start.X + (end.X - start.X) * amount, start.Y + (end.Y - start.Y) * amount);
    }

    private static Color4 GetOverlayColor(string colorName, float opacity) => colorName switch
    {
        "Green" => new Color4(0, 1, 0, opacity),
        "Cyan" => new Color4(0, 1, 1, opacity),
        "Yellow" => new Color4(1, 1, 0, opacity),
        "White" => new Color4(1, 1, 1, opacity),
        _ => new Color4(1, 0, 0, opacity)
    };

    private static Matrix4x4 ToMatrix(Mat3 matrix) => new(
        (float)matrix[0, 0], (float)matrix[1, 0], 0, (float)matrix[2, 0],
        (float)matrix[0, 1], (float)matrix[1, 1], 0, (float)matrix[2, 1],
        0, 0, 1, 0,
        (float)matrix[0, 2], (float)matrix[1, 2], 0, (float)matrix[2, 2]);

    private static byte[] CreatePattern()
    {
        var pixels = new byte[PatternWidth * PatternHeight * 4];
        for (var y = 0; y < PatternHeight; y++)
        {
            for (var x = 0; x < PatternWidth; x++)
            {
                var index = (y * PatternWidth + x) * 4;
                var grid = x % 120 == 0 || y % 120 == 0;
                var border = x < 8 || y < 8 || x >= PatternWidth - 8 || y >= PatternHeight - 8;
                var value = grid || border ? (byte)240 : (byte)24;
                pixels[index] = value;
                pixels[index + 1] = value;
                pixels[index + 2] = value;
                pixels[index + 3] = 255;
            }
        }

        return pixels;
    }

    public void Dispose()
    {
        _d2dContext.Target = null;
        _targetBitmap?.Dispose();
        _controlBrush.Dispose();
        _overlayBrush.Dispose();
        _captureBitmap?.Dispose();
        _colorMatrix.Dispose();
        _contrast.Dispose();
        _sharpen.Dispose();
        _morphology.Dispose();
        _transform.Dispose();
        _patternBitmap.Dispose();
        _d2dContext.Dispose();
        _d2dDevice.Dispose();
        _swapChain.Dispose();
        _multithread.Dispose();
        _d3dDevice.Dispose();
        _factory.Dispose();
        if (_patternHandle.IsAllocated)
        {
            _patternHandle.Free();
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetClientRect(nint hWnd, out NativeRect lpRect);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }
}
