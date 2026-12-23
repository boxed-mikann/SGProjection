using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Windows.Foundation;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using WinRT;

namespace SGProjection.Spike;

internal sealed class WgcCaptureProbeWindow : Window
{
    private readonly ComboBox _windows = new() { MinWidth = 440 };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 16, 0, 0) };
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private WgcWindowCapture? _capture;
    private long _previousFrameCount;

    public WgcCaptureProbeWindow()
    {
        Title = "SGProjection - S3 Windows.Graphics.Capture検証";
        Width = 760;
        Height = 300;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var refresh = new Button { Content = "一覧更新", Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(12, 6, 12, 6) };
        var start = new Button { Content = "キャプチャ開始", Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(12, 6, 12, 6) };
        var stop = new Button { Content = "停止", Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(12, 6, 12, 6) };
        refresh.Click += (_, _) => RefreshWindows();
        start.Click += (_, _) => StartCapture();
        stop.Click += (_, _) => StopCapture();
        _timer.Tick += (_, _) => UpdateStatus();

        var controls = new StackPanel { Orientation = Orientation.Horizontal };
        controls.Children.Add(_windows);
        controls.Children.Add(refresh);
        controls.Children.Add(start);
        controls.Children.Add(stop);

        var content = new StackPanel { Margin = new Thickness(24) };
        content.Children.Add(new TextBlock
        {
            Text = "対象ウィンドウを選び、取得FPS・ContentSize・リサイズ再作成を確認します。最小化中はフレームが停止するか観察してください。",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 12)
        });
        content.Children.Add(controls);
        content.Children.Add(_status);
        Content = content;

        Loaded += (_, _) => RefreshWindows();
        Closed += (_, _) => StopCapture();
    }

    private void RefreshWindows()
    {
        var selectedHandle = (_windows.SelectedItem as WindowChoice)?.Handle;
        var currentProcessId = (uint)Environment.ProcessId;
        var choices = NativeWindowEnumerator.GetVisibleWindows(currentProcessId);
        _windows.ItemsSource = choices;
        _windows.DisplayMemberPath = nameof(WindowChoice.DisplayName);
        _windows.SelectedItem = choices.FirstOrDefault(choice => choice.Handle == selectedHandle) ?? choices.FirstOrDefault();
        _status.Text = choices.Count == 0
            ? "キャプチャ可能なウィンドウが見つかりません。"
            : $"GraphicsCaptureSession.IsSupported: {GraphicsCaptureSession.IsSupported()} / ウィンドウ数: {choices.Count}";
    }

    private void StartCapture()
    {
        StopCapture();
        if (_windows.SelectedItem is not WindowChoice selected)
        {
            _status.Text = "キャプチャ対象のウィンドウを選択してください。";
            return;
        }

        if (!GraphicsCaptureSession.IsSupported())
        {
            _status.Text = "このデバイスではWindows.Graphics.Captureを利用できません。";
            return;
        }

        try
        {
            _capture = new WgcWindowCapture(selected.Handle);
            _capture.Start();
            _previousFrameCount = 0;
            _timer.Start();
            UpdateStatus();
        }
        catch (Exception exception)
        {
            StopCapture();
            _status.Text = $"キャプチャ開始に失敗しました。\n{exception}";
        }
    }

    private void StopCapture()
    {
        _timer.Stop();
        _capture?.Dispose();
        _capture = null;
    }

    private void UpdateStatus()
    {
        if (_capture is null)
        {
            return;
        }

        var snapshot = _capture.GetSnapshot();
        var fps = snapshot.FrameCount - _previousFrameCount;
        _previousFrameCount = snapshot.FrameCount;
        var minimized = NativeWindowEnumerator.IsIconic(_capture.TargetHandle);
        var state = snapshot.IsClosed
            ? "対象ウィンドウが閉じられました"
            : minimized
                ? "最小化中"
                : "対象ウィンドウが表示中";
        _status.Text = snapshot.CallbackException is { } exception
            ? $"フレーム処理エラー:\n{exception}"
            : $"状態: {state}\n取得FPS: {fps} / ContentSize: {snapshot.Width} × {snapshot.Height}\nFramePool.Recreate回数: {snapshot.RecreateCount} / 総フレーム数: {snapshot.FrameCount}\n対象ウィンドウをリサイズ・最小化して変化を確認してください。";
    }
}

internal sealed class WgcWindowCapture : IDisposable
{
    private const int FrameCount = 2;
    private static readonly Guid GraphicsCaptureItemIid = new("79C3F95B-31F7-4EC2-A464-632EF5D30760");
    private readonly object _gate = new();
    private readonly ID3D11Device _d3dDevice;
    private readonly ID3D11DeviceContext _immediateContext;
    private readonly ID3D11Multithread _multithread;
    private readonly IDirect3DDevice _winrtDevice;
    private readonly GraphicsCaptureItem _item;
    private ID3D11Texture2D? _stagingTexture;
    private readonly Direct3D11CaptureFramePool _framePool;
    private readonly GraphicsCaptureSession _session;
    private readonly TypedEventHandler<Direct3D11CaptureFramePool, object> _frameArrivedHandler;
    private readonly TypedEventHandler<GraphicsCaptureItem, object> _itemClosedHandler;
    private int _width;
    private int _height;
    private int _stagingWidth;
    private int _stagingHeight;
    private long _frameCount;
    private int _recreateCount;
    private int _isClosed;
    private Exception? _callbackException;
    private bool _disposed;

    public nint TargetHandle { get; }
    public event Action<CaptureFramePixels>? FrameUpdated;

    public WgcWindowCapture(nint hwnd)
    {
        TargetHandle = hwnd;
        _d3dDevice = D3D11.D3D11CreateDevice(DriverType.Hardware, DeviceCreationFlags.BgraSupport);
        _immediateContext = _d3dDevice.ImmediateContext;
        _multithread = _d3dDevice.QueryInterface<ID3D11Multithread>();
        _multithread.SetMultithreadProtected(true);
        using var dxgiDevice = _d3dDevice.QueryInterface<IDXGIDevice>();
        _winrtDevice = CreateWinRtDevice(dxgiDevice);
        _item = CreateCaptureItem(hwnd);
        _width = _item.Size.Width;
        _height = _item.Size.Height;
        _framePool = Direct3D11CaptureFramePool.CreateFreeThreaded(
            _winrtDevice,
            DirectXPixelFormat.B8G8R8A8UIntNormalized,
            FrameCount,
            _item.Size);
        _session = _framePool.CreateCaptureSession(_item);
        _frameArrivedHandler = OnFrameArrived;
        _itemClosedHandler = (_, _) => Interlocked.Exchange(ref _isClosed, 1);
        _framePool.FrameArrived += _frameArrivedHandler;
        _item.Closed += _itemClosedHandler;
    }

    public void Start() => _session.StartCapture();

    public CaptureSnapshot GetSnapshot() => new(
        Volatile.Read(ref _frameCount),
        Volatile.Read(ref _width),
        Volatile.Read(ref _height),
        Volatile.Read(ref _recreateCount),
        Volatile.Read(ref _isClosed) != 0,
        Volatile.Read(ref _callbackException));

    private void OnFrameArrived(Direct3D11CaptureFramePool sender, object args)
    {
        try
        {
            CaptureFramePixels? updatedFrame = null;
            lock (_gate)
            {
                if (_disposed)
                {
                    return;
                }

                var needsRecreate = false;
                using (var frame = sender.TryGetNextFrame())
                {
                    if (frame is null)
                    {
                        return;
                    }

                    var contentSize = frame.ContentSize;
                    if (contentSize.Width <= 0 || contentSize.Height <= 0)
                    {
                        return;
                    }

                    if (contentSize.Width != _width || contentSize.Height != _height)
                    {
                        _width = contentSize.Width;
                        _height = contentSize.Height;
                        needsRecreate = true;
                    }

                    var frameUpdated = FrameUpdated;
                    if (!needsRecreate && frameUpdated is not null)
                    {
                        updatedFrame = ReadFramePixels(frame, _width, _height);
                        needsRecreate = updatedFrame is null;
                    }
                    Interlocked.Increment(ref _frameCount);
                }

                if (needsRecreate)
                {
                    _framePool.Recreate(
                        _winrtDevice,
                        DirectXPixelFormat.B8G8R8A8UIntNormalized,
                        FrameCount,
                        new Windows.Graphics.SizeInt32(_width, _height));
                    Interlocked.Increment(ref _recreateCount);
                }
            }

            if (updatedFrame is not null)
            {
                FrameUpdated?.Invoke(updatedFrame);
            }
        }
        catch (Exception exception)
        {
            Interlocked.CompareExchange(ref _callbackException, exception, null);
        }
    }

    private CaptureFramePixels? ReadFramePixels(Direct3D11CaptureFrame frame, int width, int height)
    {
        var surfaceAccess = frame.Surface.As<IDirect3DDxgiInterfaceAccess>();
        var textureIid = new Guid("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
        surfaceAccess.GetInterface(ref textureIid, out var texturePointer);
        using var texture = new ID3D11Texture2D(texturePointer);
        var textureDescription = texture.Description;
        var textureWidth = checked((int)textureDescription.Width);
        var textureHeight = checked((int)textureDescription.Height);
        if (width > textureWidth || height > textureHeight)
        {
            return null;
        }

        if (_stagingTexture is null || textureWidth != _stagingWidth || textureHeight != _stagingHeight)
        {
            _stagingTexture?.Dispose();
            _stagingTexture = _d3dDevice.CreateTexture2D(new Texture2DDescription(
                Format.B8G8R8A8_UNorm,
                (uint)textureWidth,
                (uint)textureHeight,
                1,
                1,
                BindFlags.None,
                ResourceUsage.Staging,
                CpuAccessFlags.Read,
                1,
                0,
                ResourceOptionFlags.None));
            _stagingWidth = textureWidth;
            _stagingHeight = textureHeight;
        }

        _immediateContext.CopyResource(_stagingTexture, texture);
        var mapped = _immediateContext.Map(_stagingTexture, 0, MapMode.Read, Vortice.Direct3D11.MapFlags.None);
        try
        {
            var stride = checked(width * 4);
            var pixels = new byte[checked(stride * height)];
            for (var y = 0; y < height; y++)
            {
                Marshal.Copy(IntPtr.Add(mapped.DataPointer, y * checked((int)mapped.RowPitch)), pixels, y * stride, stride);
            }

            return new CaptureFramePixels(width, height, pixels);
        }
        finally
        {
            _immediateContext.Unmap(_stagingTexture, 0);
        }
    }

    private static IDirect3DDevice CreateWinRtDevice(IDXGIDevice dxgiDevice)
    {
        var result = CreateDirect3D11DeviceFromDXGIDevice(dxgiDevice.NativePointer, out var devicePointer);
        Marshal.ThrowExceptionForHR(unchecked((int)result));
        try
        {
            return MarshalInterface<IDirect3DDevice>.FromAbi(devicePointer);
        }
        finally
        {
            Marshal.Release(devicePointer);
        }
    }

    private static GraphicsCaptureItem CreateCaptureItem(nint hwnd)
    {
        var interop = GraphicsCaptureItem.As<IGraphicsCaptureItemInterop>();
        var itemIid = GraphicsCaptureItemIid;
        var itemPointer = interop.CreateForWindow(hwnd, ref itemIid);
        if (itemPointer == 0)
        {
            throw new InvalidOperationException("GraphicsCaptureItemを対象ウィンドウから作成できませんでした。");
        }

        try
        {
            return MarshalInterface<GraphicsCaptureItem>.FromAbi(itemPointer);
        }
        finally
        {
            Marshal.Release(itemPointer);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _framePool.FrameArrived -= _frameArrivedHandler;
            _item.Closed -= _itemClosedHandler;
            _session.Dispose();
            _framePool.Dispose();
            _stagingTexture?.Dispose();
            _winrtDevice.Dispose();
            _immediateContext.Dispose();
            _multithread.Dispose();
            _d3dDevice.Dispose();
        }
    }

    [DllImport("d3d11.dll", EntryPoint = "CreateDirect3D11DeviceFromDXGIDevice", ExactSpelling = true)]
    private static extern uint CreateDirect3D11DeviceFromDXGIDevice(nint dxgiDevice, out nint graphicsDevice);

    [ComImport]
    [Guid("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDirect3DDxgiInterfaceAccess
    {
        void GetInterface(ref Guid iid, out nint resource);
    }

    [ComImport]
    [Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IGraphicsCaptureItemInterop
    {
        nint CreateForWindow(nint window, ref Guid iid);
        nint CreateForMonitor(nint monitor, ref Guid iid);
    }
}

internal readonly record struct CaptureSnapshot(long FrameCount, int Width, int Height, int RecreateCount, bool IsClosed, Exception? CallbackException);
internal sealed record CaptureFramePixels(int Width, int Height, byte[] Pixels);

internal sealed record WindowChoice(nint Handle, uint ProcessId, string DisplayName);

internal static class NativeWindowEnumerator
{
    public static List<WindowChoice> GetVisibleWindows(uint excludedProcessId)
    {
        var results = new List<WindowChoice>();
        EnumWindows((hwnd, _) =>
        {
            if (!IsWindowVisible(hwnd))
            {
                return true;
            }

            var length = GetWindowTextLength(hwnd);
            if (length <= 0)
            {
                return true;
            }

            var title = new System.Text.StringBuilder(length + 1);
            GetWindowText(hwnd, title, title.Capacity);
            GetWindowThreadProcessId(hwnd, out var processId);
            if (processId == 0 || processId == excludedProcessId || string.IsNullOrWhiteSpace(title.ToString()))
            {
                return true;
            }

            var processName = $"PID {processId}";
            try
            {
                using var process = Process.GetProcessById((int)processId);
                processName = process.ProcessName;
            }
            catch (ArgumentException)
            {
            }
            catch (InvalidOperationException)
            {
            }
            catch (System.ComponentModel.Win32Exception)
            {
            }

            results.Add(new WindowChoice(hwnd, processId, $"{processName} — {title}"));
            return true;
        }, 0);

        return results.OrderBy(choice => choice.DisplayName, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public static bool IsIconic(nint hwnd) => IsIconicWindow(hwnd);

    private delegate bool EnumWindowsProc(nint hwnd, nint lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumWindowsProc callback, nint lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(nint hwnd);

    [DllImport("user32.dll", EntryPoint = "IsIconic")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconicWindow(nint hwnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int GetWindowText(nint hwnd, System.Text.StringBuilder text, int maxCount);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int GetWindowTextLength(nint hwnd);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint hwnd, out uint processId);
}
