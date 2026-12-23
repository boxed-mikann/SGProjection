using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using SGProjection.Core.Geometry;
using SGProjection.Core.State;
using SGProjection.Spike;

namespace SGProjection;

internal sealed class SettingsCanvasWindow : Window
{
    private int _captureWidth = 1920;
    private int _captureHeight = 1080;

    private readonly Canvas _canvas = new() { ClipToBounds = true, Background = Brushes.Black };
    private readonly Image _previewImage = new() { Stretch = Stretch.Fill, IsHitTestVisible = false };
    private readonly ComboBox _sourceWindows = new() { MinWidth = 180, MaxWidth = 320, VerticalContentAlignment = VerticalAlignment.Center };
    private readonly TextBlock _sourceStatus = new() { Text = "テストパターン", MaxWidth = 260, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
    private readonly DispatcherTimer _captureStatusTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _frameUpdateTimer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    private readonly Action<ProjectState> _openProjection;
    private readonly Action<CaptureFramePixels?> _publishProjectionFrame;
    private readonly Action<ProjectState> _stateChanged;
    private readonly Button _lockButton = new() { Padding = new Thickness(8, 4, 8, 4), Margin = new Thickness(8, 0, 0, 0) };
    private WgcWindowCapture? _capture;
    private WriteableBitmap? _previewBitmap;
    private CaptureFramePixels? _latestCaptureFrame;
    private CaptureFramePixels? _pendingCaptureFrame;
    private long _pendingFrameVersion;
    private long _latestPreviewVersion;
    private int _previewWorkInProgress;
    private long _lastStatusFrameCount;
    private readonly TextBlock _zoomText = new();
    private readonly TextBox _widthBox = new();
    private readonly TextBox _heightBox = new();
    private readonly TextBox _rotationBox = new();
    private readonly TextBlock _selectedName = new();
    private readonly Button _centerButton = new() { Content = "メイン矩形を中央へ", Padding = new Thickness(12, 4, 12, 4) };
    private readonly Button _addSubButton = new() { Content = "+ サブ矩形", Padding = new Thickness(8, 4, 8, 4) };
    private readonly Button _deleteSubButton = new() { Content = "サブ矩形を削除", Margin = new Thickness(0, 8, 0, 0) };
    private readonly ComboBox _overlayColor = new() { ItemsSource = new[] { "赤", "緑", "シアン", "黄", "白" } };
    private readonly Slider _opacitySlider = new() { Minimum = 0, Maximum = 100, TickFrequency = 10 };
    private readonly Slider _contrastSlider = new() { Minimum = 0.5, Maximum = 2, TickFrequency = 0.1 };
    private readonly Slider _sharpenSlider = new() { Minimum = 0, Maximum = 1, TickFrequency = 0.1 };
    private readonly Slider _expansionSlider = new() { Minimum = 0, Maximum = 8, TickFrequency = 1, IsSnapToTickEnabled = true };
    private readonly CheckBox _processingEnabledCheckBox = new() { Content = "画像処理を有効化 (負荷が高い場合はオフ)" };
    private readonly CheckBox _invertCheckBox = new() { Content = "反転" };
    private string? _selectedSubId;
    private bool _updatingControls;
    private ProjectState _state;

    private double _zoom = 1;
    private double _panX;
    private double _panY;
    private DragOperation? _drag;

    private enum DragKind
    {
        Move,
        Scale,
        Rotate,
        Pan
    }

    private sealed class DragOperation
    {
        public DragKind Kind { get; init; }
        public int Corner { get; init; }
        public Pt CaptureStart { get; init; }
        public ProjectState StateStart { get; init; } = null!;
        public double DistanceStart { get; init; }
        public double AngleStart { get; init; }
        public Pt AnchorCapture { get; init; }
        public string? SubId { get; init; }
        public double PanStartX { get; init; }
        public double PanStartY { get; init; }
        public double PanOriginX { get; init; }
        public double PanOriginY { get; init; }
    }

    public SettingsCanvasWindow(
        ProjectState initialState,
        Action<ProjectState> openProjection,
        Action<CaptureFramePixels?> publishProjectionFrame,
        Action<ProjectState> stateChanged)
    {
        _state = initialState with { Source = new SourceSpec() };
        _openProjection = openProjection;
        _publishProjectionFrame = publishProjectionFrame;
        _stateChanged = stateChanged;
        Title = "SGProjection - M5 設定キャンバス";
        Width = 1200;
        Height = 720;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var root = new DockPanel();
        var top = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(8)
        };
        top.Children.Add(new TextBlock { Text = "映像ソース:", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
        _sourceWindows.DisplayMemberPath = nameof(WindowChoice.DisplayName);
        var refreshSources = new Button { Content = "一覧更新", Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(8, 4, 8, 4) };
        var startSource = new Button { Content = "選択して取得", Margin = new Thickness(6, 0, 12, 0), Padding = new Thickness(8, 4, 8, 4) };
        refreshSources.Click += (_, _) => RefreshSourceWindows();
        startSource.Click += (_, _) => StartCapture();
        top.Children.Add(_sourceWindows);
        top.Children.Add(refreshSources);
        top.Children.Add(startSource);
        top.Children.Add(_sourceStatus);
        _centerButton.Click += (_, _) =>
        {
            if (_state.Locked)
            {
                return;
            }

            _state = _state with { Main = _state.Main with { Cx = 0.5, Cy = 0.5 } };
            UpdatePropertyText();
            Redraw();
        };
        top.Children.Add(_centerButton);
        var projectionButton = new Button { Content = "投影画面を開く", Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(12, 4, 12, 4) };
        projectionButton.Click += (_, _) => OpenProjection();
        top.Children.Add(projectionButton);
        _lockButton.Click += (_, _) =>
        {
            _state = _state with { Locked = !_state.Locked };
            if (_state.Locked)
            {
                _drag = null;
                _canvas.ReleaseMouseCapture();
            }
            Redraw();
        };
        top.Children.Add(_lockButton);
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);

        _updatingControls = true;
        var right = new StackPanel
        {
            Width = 240,
            Margin = new Thickness(12),
            Background = new SolidColorBrush(Color.FromRgb(245, 245, 245))
        };

        right.Children.Add(new TextBlock { Text = "矩形", FontSize = 18, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 8) });
        _addSubButton.Click += (_, _) => AddSubRectangle();
        right.Children.Add(_addSubButton);
        _selectedName.Margin = new Thickness(0, 8, 0, 0);
        right.Children.Add(_selectedName);
        right.Children.Add(new TextBlock { Text = "幅 (mm)", Margin = new Thickness(0, 8, 0, 2) });
        _widthBox.LostKeyboardFocus += SelectedSizeChanged;
        _widthBox.PreviewKeyDown += SelectedSizeKeyDown;
        right.Children.Add(_widthBox);
        right.Children.Add(new TextBlock { Text = "高さ (mm)", Margin = new Thickness(0, 8, 0, 2) });
        _heightBox.LostKeyboardFocus += SelectedSizeChanged;
        _heightBox.PreviewKeyDown += SelectedSizeKeyDown;
        right.Children.Add(_heightBox);
        right.Children.Add(new TextBlock { Text = "回転角 (度)", Margin = new Thickness(0, 8, 0, 2) });
        _rotationBox.LostKeyboardFocus += SelectedRotationChanged;
        _rotationBox.PreviewKeyDown += SelectedRotationKeyDown;
        right.Children.Add(_rotationBox);
        _deleteSubButton.Click += (_, _) => DeleteSelectedSub();
        right.Children.Add(_deleteSubButton);
        right.Children.Add(new TextBlock { Text = "投影オーバーレイ", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 16, 0, 4) });
        _overlayColor.SelectionChanged += (_, _) => UpdateOverlaySettings();
        right.Children.Add(_overlayColor);
        right.Children.Add(new TextBlock { Text = "不透明度 (%)", Margin = new Thickness(0, 6, 0, 0) });
        _opacitySlider.ValueChanged += (_, _) => UpdateOverlaySettings();
        right.Children.Add(_opacitySlider);
        right.Children.Add(new TextBlock { Text = "映像処理", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 16, 0, 4) });
        _processingEnabledCheckBox.Checked += (_, _) => UpdateProcessingEnabled(true);
        _processingEnabledCheckBox.Unchecked += (_, _) => UpdateProcessingEnabled(false);
        right.Children.Add(_processingEnabledCheckBox);
        AddSlider(right, "コントラスト", _contrastSlider, _state.Effects.Contrast, value => _state = _state with { Effects = _state.Effects with { Contrast = value } });
        AddSlider(right, "シャープ化", _sharpenSlider, _state.Effects.Sharpen, value => _state = _state with { Effects = _state.Effects with { Sharpen = value } });
        AddSlider(right, "黒線の膨張", _expansionSlider, _state.Effects.ExpansionRadius, value => _state = _state with { Effects = _state.Effects with { ExpansionRadius = value } });
        _invertCheckBox.Checked += (_, _) => UpdateInvert(true);
        _invertCheckBox.Unchecked += (_, _) => UpdateInvert(false);
        right.Children.Add(_invertCheckBox);
        right.Children.Add(new TextBlock { Text = "ズーム / パン", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 16, 0, 4) });
        _zoomText.Text = "100%";
        right.Children.Add(_zoomText);

        var rightScroll = new ScrollViewer
        {
            Width = 264,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = right
        };
        DockPanel.SetDock(rightScroll, Dock.Right);
        root.Children.Add(rightScroll);
        root.Children.Add(_canvas);
        Content = root;

        _overlayColor.SelectedIndex = 0;
        _opacitySlider.Value = _state.Overlay.Opacity * 100;
        _processingEnabledCheckBox.IsChecked = _state.Effects.Enabled;
        _invertCheckBox.IsChecked = _state.Effects.Invert;
        UpdatePropertyText();
        _updatingControls = false;

        _canvas.SizeChanged += (_, _) => Redraw();
        _canvas.MouseDown += Canvas_MouseDown;
        _canvas.MouseMove += Canvas_MouseMove;
        _canvas.MouseUp += Canvas_MouseUp;
        _canvas.MouseLeave += (_, _) =>
        {
            if (_drag is not null && !_canvas.IsMouseCaptured)
            {
                _drag = null;
            }
        };
        _canvas.MouseWheel += Canvas_MouseWheel;
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Delete && !_state.Locked && _selectedSubId is not null)
            {
                DeleteSelectedSub();
                e.Handled = true;
            }
        };

        _captureStatusTimer.Tick += (_, _) => UpdateCaptureStatus();
        _frameUpdateTimer.Tick += (_, _) => UpdatePendingFrame();
        Loaded += (_, _) =>
        {
            RefreshSourceWindows();
            Redraw();
            if (_state.Window.Open)
            {
                OpenProjection();
            }
        };
        Closed += (_, _) => StopCapture();
    }

    private void OpenProjection()
    {
        _openProjection(_state);
        _publishProjectionFrame(_latestCaptureFrame);
    }

    public void SetStateFromProjection(ProjectState state) => _state = state;

    private void RefreshSourceWindows()
    {
        var selectedHandle = (_sourceWindows.SelectedItem as WindowChoice)?.Handle;
        var sources = NativeWindowEnumerator.GetVisibleWindows((uint)Environment.ProcessId);
        _sourceWindows.ItemsSource = sources;
        _sourceWindows.SelectedItem = sources.FirstOrDefault(source => source.Handle == selectedHandle) ?? sources.FirstOrDefault();
        _sourceStatus.Text = sources.Count == 0
            ? "キャプチャ可能なウィンドウなし（テストパターン表示中）"
            : $"候補 {sources.Count} 件 / テストパターン表示中";
    }

    private void StartCapture()
    {
        StopCapture();
        if (_sourceWindows.SelectedItem is not WindowChoice selected)
        {
            _sourceStatus.Text = "キャプチャ対象を選択してください";
            return;
        }

        if (!Windows.Graphics.Capture.GraphicsCaptureSession.IsSupported())
        {
            _sourceStatus.Text = "このデバイスではWindows.Graphics.Captureを利用できません";
            return;
        }

        try
        {
            var capture = new WgcWindowCapture(selected.Handle);
            capture.FrameUpdated += pixels => OnCaptureFrameUpdated(capture, pixels);
            _state = _state with { Source = new SourceSpec("Window") };
            _capture = capture;
            _lastStatusFrameCount = 0;
            capture.Start();
            _captureStatusTimer.Start();
            _frameUpdateTimer.Start();
            UpdateCaptureStatus();
            Redraw();
        }
        catch (Exception exception)
        {
            StopCapture();
            _sourceStatus.Text = $"キャプチャ開始失敗: {exception.Message}";
        }
    }

    private void OnCaptureFrameUpdated(WgcWindowCapture capture, CaptureFramePixels frame)
    {
        if (ReferenceEquals(Volatile.Read(ref _capture), capture))
        {
            Volatile.Write(ref _pendingCaptureFrame, frame);
            Interlocked.Increment(ref _pendingFrameVersion);
        }
    }

    private void UpdatePendingFrame()
    {
        var frame = Interlocked.Exchange(ref _pendingCaptureFrame, null);
        if (frame is null)
        {
            return;
        }

        _latestCaptureFrame = frame;
        _latestPreviewVersion = Volatile.Read(ref _pendingFrameVersion);
        _publishProjectionFrame(frame);
        if (_captureWidth != frame.Width || _captureHeight != frame.Height)
        {
            _captureWidth = frame.Width;
            _captureHeight = frame.Height;
            Redraw();
        }

        StartPreviewProcessing(frame, _latestPreviewVersion, _state.Effects);
    }

    private async void StartPreviewProcessing(CaptureFramePixels frame, long version, EffectParams effects)
    {
        if (Interlocked.CompareExchange(ref _previewWorkInProgress, 1, 0) != 0)
        {
            return;
        }

        try
        {
            var preview = await Task.Run(() => PreviewImageProcessor.Process(frame, effects, 1280));
            if (version == _latestPreviewVersion && _latestCaptureFrame == frame && effects == _state.Effects)
            {
                UpdatePreviewBitmap(preview);
            }
        }
        finally
        {
            Interlocked.Exchange(ref _previewWorkInProgress, 0);
            if (_latestCaptureFrame is { } latestFrame &&
                (latestFrame != frame || effects != _state.Effects))
            {
                UpdatePreviewFromLatestFrame();
            }
        }
    }

    private void UpdateCaptureStatus()
    {
        if (_capture is not { } capture)
        {
            return;
        }

        var snapshot = capture.GetSnapshot();
        var fps = snapshot.FrameCount - _lastStatusFrameCount;
        _lastStatusFrameCount = snapshot.FrameCount;
        var state = snapshot.IsClosed
            ? "対象ウィンドウが閉じられました（最終フレームを保持）"
            : NativeWindowEnumerator.IsIconic(capture.TargetHandle)
                ? "最小化中（最終フレームを保持）"
                : "取得中";
        _sourceStatus.Text = snapshot.CallbackException is { } exception
            ? $"キャプチャエラー: {exception.Message}"
            : $"{state} / {fps} FPS / {snapshot.Width}×{snapshot.Height}";
    }

    private void StopCapture()
    {
        _captureStatusTimer.Stop();
        _frameUpdateTimer.Stop();
        Interlocked.Exchange(ref _pendingCaptureFrame, null);
        if (_capture is { } capture)
        {
            capture.Dispose();
        }

        _capture = null;
        _latestCaptureFrame = null;
        _state = _state with { Source = new SourceSpec() };
        _publishProjectionFrame(null);
        _previewBitmap = null;
        _previewImage.Source = null;
        _captureWidth = 1920;
        _captureHeight = 1080;
        _sourceStatus.Text = "テストパターン";
        Redraw();
    }

    private void SelectedSizeChanged(object sender, RoutedEventArgs e) => CommitSelectedSize();

    private void SelectedSizeKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CommitSelectedSize();
            Keyboard.ClearFocus();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            var sub = _selectedSubId is { } id && TryFindSub(id, out _, out var selectedSub) ? selectedSub : null;
            _widthBox.Text = (sub?.WidthMm ?? _state.Main.WidthMm).ToString("0.###");
            _heightBox.Text = (sub?.HeightMm ?? _state.Main.HeightMm).ToString("0.###");
            Keyboard.ClearFocus();
            e.Handled = true;
        }
    }

    private void CommitSelectedSize()
    {
        if (!double.TryParse(_widthBox.Text, out var width) || !double.TryParse(_heightBox.Text, out var height) ||
            !double.IsFinite(width) || !double.IsFinite(height) || width <= 0 || height <= 0)
        {
            UpdatePropertyText();
            return;
        }

        if (_selectedSubId is null)
        {
            if (width != _state.Main.WidthMm || height != _state.Main.HeightMm)
            {
                var newScale = ScaleMath.ScaleForMainSize(
                    _state.Scale,
                    _state.Main.WidthMm,
                    _state.Main.HeightMm,
                    width,
                    height);
                _state = _state with
                {
                    Scale = newScale,
                    Main = _state.Main with { WidthMm = width, HeightMm = height }
                };
            }
        }
        else if (TryFindSub(_selectedSubId, out var index, out var sub))
        {
            _state = _state with { Subs = _state.Subs.SetItem(index, sub with { WidthMm = width, HeightMm = height }) };
        }

        Redraw();
    }

    private void SelectedRotationChanged(object sender, RoutedEventArgs e) => CommitSelectedRotation();

    private void SelectedRotationKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CommitSelectedRotation();
            Keyboard.ClearFocus();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            var rotation = _selectedSubId is { } id && TryFindSub(id, out _, out var sub)
                ? sub.Rotation
                : _state.Main.Rotation;
            _rotationBox.Text = (rotation * 180 / Math.PI).ToString("0.###");
            Keyboard.ClearFocus();
            e.Handled = true;
        }
    }

    private void CommitSelectedRotation()
    {
        if (!double.TryParse(_rotationBox.Text, out var degrees) || !double.IsFinite(degrees))
        {
            UpdatePropertyText();
            return;
        }

        var radians = NormalizeAngle(degrees * Math.PI / 180);
        if (_selectedSubId is null)
        {
            _state = _state with { Main = _state.Main with { Rotation = radians } };
        }
        else if (TryFindSub(_selectedSubId, out var index, out var sub))
        {
            _state = _state with { Subs = _state.Subs.SetItem(index, sub with { Rotation = radians }) };
        }

        Redraw();
    }

    private bool TryFindSub(string id, out int index, out SubRect sub) =>
        TryFindSubInState(_state, id, out index, out sub);

    private void AddSubRectangle()
    {
        var sub = new SubRect(0, 0, 0, 100, 100, Guid.NewGuid().ToString("N"))
        {
            Overlay = new OverlayStyle("White", 0.5)
        };
        _state = _state with { Subs = _state.Subs.Add(sub) };
        _selectedSubId = sub.Id;
        UpdatePropertyText();
        Redraw();
    }

    private void DeleteSelectedSub()
    {
        if (_selectedSubId is null || !TryFindSub(_selectedSubId, out var index, out _))
        {
            return;
        }

        _state = _state with { Subs = _state.Subs.RemoveAt(index) };
        _selectedSubId = null;
        Redraw();
    }

    private void UpdateOverlaySettings()
    {
        if (_updatingControls)
        {
            return;
        }

        var color = (_overlayColor.SelectedItem as string) switch
        {
            "緑" => "Green",
            "シアン" => "Cyan",
            "黄" => "Yellow",
            "白" => "White",
            _ => "Red"
        };
        var overlay = new OverlayStyle(color, _opacitySlider.Value / 100);
        if (_selectedSubId is null)
        {
            _state = _state with { Overlay = overlay };
        }
        else if (TryFindSub(_selectedSubId, out var index, out var sub))
        {
            _state = _state with { Subs = _state.Subs.SetItem(index, sub with { Overlay = overlay }) };
        }
        Redraw();
    }

    private void UpdateProcessingEnabled(bool enabled)
    {
        if (!_updatingControls)
        {
            _state = _state with { Effects = _state.Effects with { Enabled = enabled } };
            UpdatePreviewFromLatestFrame();
            Redraw();
        }
    }

    private void UpdateInvert(bool invert)
    {
        if (!_updatingControls)
        {
            _state = _state with { Effects = _state.Effects with { Invert = invert } };
            UpdatePreviewFromLatestFrame();
            Redraw();
        }
    }

    private void AddSlider(Panel panel, string label, Slider slider, double initialValue, Action<double> update)
    {
        panel.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 6, 0, 0) });
        slider.Value = initialValue;
        slider.ValueChanged += (_, _) =>
        {
            if (!_updatingControls)
            {
                update(slider.Value);
                UpdatePreviewFromLatestFrame();
                Redraw();
            }
        };
        panel.Children.Add(slider);
    }

    private void UpdatePreviewFromLatestFrame()
    {
        if (_latestCaptureFrame is { } frame)
        {
            StartPreviewProcessing(frame, _latestPreviewVersion, _state.Effects);
        }
    }

    private void UpdatePreviewBitmap(CaptureFramePixels preview)
    {
        if (_previewBitmap is null || _previewBitmap.PixelWidth != preview.Width || _previewBitmap.PixelHeight != preview.Height)
        {
            _previewBitmap = new WriteableBitmap(preview.Width, preview.Height, 96, 96, PixelFormats.Pbgra32, null);
            _previewImage.Source = _previewBitmap;
        }

        _previewBitmap.WritePixels(
            new Int32Rect(0, 0, preview.Width, preview.Height),
            preview.Pixels,
            preview.Width * 4,
            0);
    }

    private void Canvas_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        var position = Mouse.GetPosition(_canvas);
        var oldZoom = _zoom;
        var zoomFactor = e.Delta > 0 ? 1.1 : 1 / 1.1;
        _zoom = Math.Clamp(_zoom * zoomFactor, 0.25, 8);

        var centerX = _canvas.ActualWidth * 0.5;
        var centerY = _canvas.ActualHeight * 0.5;
        var beforeX = (position.X - centerX - _panX) / oldZoom;
        var beforeY = (position.Y - centerY - _panY) / oldZoom;
        _panX = position.X - centerX - beforeX * _zoom;
        _panY = position.Y - centerY - beforeY * _zoom;
        _zoomText.Text = $"{_zoom * 100:F0}%";
        Redraw();
        e.Handled = true;
    }

    private void Canvas_MouseDown(object sender, MouseButtonEventArgs e)
    {
        var position = e.GetPosition(_canvas);
        if (e.ChangedButton == MouseButton.Middle ||
            (e.ChangedButton == MouseButton.Left && Keyboard.IsKeyDown(Key.Space)))
        {
            _drag = new DragOperation
            {
                Kind = DragKind.Pan,
                CaptureStart = new Pt(position.X, position.Y),
                StateStart = _state,
                PanStartX = position.X,
                PanStartY = position.Y,
                PanOriginX = _panX,
                PanOriginY = _panY
            };
            _canvas.CaptureMouse();
            e.Handled = true;
            return;
        }

        if (e.ChangedButton != MouseButton.Left || _state.Locked)
        {
            return;
        }

        var capturePoint = ScreenToCapture(position);
        var selectedCorners = GetSelectedCornersPixels();
        for (var i = 0; i < selectedCorners.Length; i++)
        {
            if (Distance(position, CaptureToScreen(selectedCorners[i])) <= 16)
            {
                var anchor = selectedCorners[(i + 2) % 4];
                _drag = new DragOperation
                {
                    Kind = DragKind.Scale,
                    Corner = i,
                    CaptureStart = capturePoint,
                    StateStart = _state,
                    SubId = _selectedSubId,
                    AnchorCapture = anchor,
                    DistanceStart = Distance(capturePoint, anchor)
                };
                _canvas.CaptureMouse();
                e.Handled = true;
                return;
            }
        }

        var selectedCenter = GetSelectedCenter(_state);
        var selectedRotation = _selectedSubId is { } selectedId && TryFindSub(selectedId, out _, out var selectedSub)
            ? selectedSub.Rotation
            : _state.Main.Rotation;
        var selectedCenterScreen = CaptureToScreen(selectedCenter);
        var rotationPoint = new Pt(
            selectedCenterScreen.X + Math.Cos(selectedRotation) * 70,
            selectedCenterScreen.Y + Math.Sin(selectedRotation) * 70);
        if (Distance(position, rotationPoint) <= 16)
        {
            _drag = new DragOperation
            {
                Kind = DragKind.Rotate,
                CaptureStart = capturePoint,
                StateStart = _state,
                SubId = _selectedSubId,
                AngleStart = Math.Atan2(position.Y - selectedCenterScreen.Y, position.X - selectedCenterScreen.X)
            };
            _canvas.CaptureMouse();
            e.Handled = true;
            return;
        }

        for (var i = _state.Subs.Length - 1; i >= 0; i--)
        {
            var sub = _state.Subs[i];
            var subPoints = SubCornersPixels(sub, _state);
            if (PointInQuad(position, subPoints.Select(CaptureToScreen).ToArray()))
            {
                _selectedSubId = sub.Id;
                _drag = new DragOperation
                {
                    Kind = DragKind.Move,
                    CaptureStart = capturePoint,
                    StateStart = _state,
                    SubId = sub.Id
                };
                _canvas.CaptureMouse();
                Redraw();
                e.Handled = true;
                return;
            }
        }

        var mainPoints = CaptureGeometry.MainCornersPixels(_state.Main, _state.Scale, _captureWidth, _captureHeight).Points;
        if (PointInQuad(position, mainPoints.Select(CaptureToScreen).ToArray()))
        {
            _selectedSubId = null;
            _drag = new DragOperation { Kind = DragKind.Move, CaptureStart = capturePoint, StateStart = _state };
            _canvas.CaptureMouse();
            Redraw();
        }
        else
        {
            _selectedSubId = null;
            Redraw();
        }
    }

    private void Canvas_MouseMove(object sender, MouseEventArgs e)
    {
        if (_drag is null)
        {
            return;
        }

        var position = Mouse.GetPosition(_canvas);
        var capturePoint = ScreenToCapture(position);

        switch (_drag.Kind)
        {
            case DragKind.Pan:
                _panX = _drag.PanOriginX + position.X - _drag.PanStartX;
                _panY = _drag.PanOriginY + position.Y - _drag.PanStartY;
                break;

            case DragKind.Move when _drag.SubId is { } subId && TryFindSubInState(_drag.StateStart, subId, out var subIndex, out var subStart):
                var rho = _drag.StateStart.Scale * Math.Sqrt(_captureWidth * (double)_captureHeight);
                var moveX = capturePoint.X - _drag.CaptureStart.X;
                var moveY = capturePoint.Y - _drag.CaptureStart.Y;
                var cosine = Math.Cos(_drag.StateStart.Main.Rotation);
                var sine = Math.Sin(_drag.StateStart.Main.Rotation);
                var dxMm = (moveX * cosine + moveY * sine) / rho;
                var dyMm = (-moveX * sine + moveY * cosine) / rho;
                _state = _drag.StateStart with
                {
                    Subs = _drag.StateStart.Subs.SetItem(subIndex, subStart with
                        {
                            DxMm = subStart.DxMm + dxMm,
                            DyMm = subStart.DyMm + dyMm
                        })
                    };
                break;

            case DragKind.Move:
                var dx = (capturePoint.X - _drag.CaptureStart.X) / _captureWidth;
                var dy = (capturePoint.Y - _drag.CaptureStart.Y) / _captureHeight;
                var mainStart = _drag.StateStart.Main;
                _state = _drag.StateStart with
                {
                    Main = mainStart with
                    {
                        Cx = Math.Clamp(mainStart.Cx + dx, 0, 1),
                        Cy = Math.Clamp(mainStart.Cy + dy, 0, 1)
                    }
                };
                break;

            case DragKind.Scale:
                if (_drag.DistanceStart > 1)
                {
                    var distance = Distance(capturePoint, _drag.AnchorCapture);
                    var scaleRatio = distance / _drag.DistanceStart;
                    var nextScale = Math.Clamp(_drag.StateStart.Scale * scaleRatio, 1e-6, 0.02);
                    var adjustedRatio = nextScale / _drag.StateStart.Scale;
                    _state = _drag.SubId is { } subId
                        ? CaptureGeometry.ScaleProjectFromSubCorner(
                            _drag.StateStart,
                            subId,
                            _captureWidth,
                            _captureHeight,
                            _drag.Corner,
                            adjustedRatio)
                        : _drag.StateStart with
                        {
                            Main = CaptureGeometry.ScaleMainFromOppositeCorner(
                                _drag.StateStart.Main,
                                _drag.StateStart.Scale,
                                _captureWidth,
                                _captureHeight,
                                _drag.Corner,
                                adjustedRatio).Main,
                            Scale = nextScale
                        };
                }
                break;

            case DragKind.Rotate:
                var centerCapture = GetSelectedCenter(_drag.StateStart, _drag.SubId);
                var centerScreen = CaptureToScreen(centerCapture);
                var angle = Math.Atan2(position.Y - centerScreen.Y, position.X - centerScreen.X);
                var delta = angle - _drag.AngleStart;
                if (_drag.SubId is { } rotateSubId && TryFindSubInState(_drag.StateStart, rotateSubId, out var rotateIndex, out var rotateSub))
                {
                    _state = _drag.StateStart with
                    {
                        Subs = _drag.StateStart.Subs.SetItem(rotateIndex, rotateSub with
                        {
                            Rotation = NormalizeAngle(rotateSub.Rotation + delta)
                        })
                    };
                }
                else
                {
                    _state = _drag.StateStart with
                    {
                        Main = _drag.StateStart.Main with { Rotation = NormalizeAngle(_drag.StateStart.Main.Rotation + delta) }
                    };
                }
                break;
        }

        UpdatePropertyText();
        Redraw();
    }

    private void Canvas_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton is MouseButton.Left or MouseButton.Middle)
        {
            _drag = null;
            _canvas.ReleaseMouseCapture();
        }
    }

    private Pt CaptureCenter(ProjectState? state = null)
    {
        state ??= _state;
        return new Pt(state.Main.Cx * _captureWidth, state.Main.Cy * _captureHeight);
    }

    private Pt[] GetSelectedCornersPixels() => _selectedSubId is { } id && TryFindSub(id, out _, out var sub)
        ? SubCornersPixels(sub, _state)
        : CaptureGeometry.MainCornersPixels(_state.Main, _state.Scale, _captureWidth, _captureHeight).Points;

    private Pt GetSelectedCenter(ProjectState state, string? subId = null)
    {
        if (subId is not null && TryFindSubInState(state, subId, out _, out var sub))
        {
            var corners = SubCornersPixels(sub, state);
            return new Pt(corners.Average(point => point.X), corners.Average(point => point.Y));
        }

        return new Pt(state.Main.Cx * _captureWidth, state.Main.Cy * _captureHeight);
    }

    private Pt[] SubCornersPixels(SubRect sub, ProjectState state) =>
        CaptureGeometry.SubCornersPixels(sub, state.Main, state.Scale, _captureWidth, _captureHeight).Points;

    private static bool TryFindSubInState(ProjectState state, string id, out int index, out SubRect sub)
    {
        for (index = 0; index < state.Subs.Length; index++)
        {
            if (state.Subs[index].Id == id)
            {
                sub = state.Subs[index];
                return true;
            }
        }

        index = -1;
        sub = null!;
        return false;
    }

    private Pt ScreenToCapture(System.Windows.Point screen) => ScreenToCapture(new Pt(screen.X, screen.Y));

    private Pt ScreenToCapture(Pt screen)
    {
        var centerX = _canvas.ActualWidth * 0.5 + _panX;
        var centerY = _canvas.ActualHeight * 0.5 + _panY;
        var scale = GetFitScale() * _zoom;
        return new Pt((screen.X - centerX) / scale + _captureWidth * 0.5, (screen.Y - centerY) / scale + _captureHeight * 0.5);
    }

    private Pt CaptureToScreen(Pt capture)
    {
        var centerX = _canvas.ActualWidth * 0.5 + _panX;
        var centerY = _canvas.ActualHeight * 0.5 + _panY;
        var scale = GetFitScale() * _zoom;
        return new Pt(centerX + (capture.X - _captureWidth * 0.5) * scale, centerY + (capture.Y - _captureHeight * 0.5) * scale);
    }

    private double GetFitScale()
    {
        if (_canvas.ActualWidth <= 0 || _canvas.ActualHeight <= 0)
        {
            return 1;
        }

        return Math.Min((_canvas.ActualWidth - 40) / _captureWidth, (_canvas.ActualHeight - 40) / _captureHeight);
    }

    private static bool PointInQuad(System.Windows.Point point, Pt[] points) =>
        PointInQuad(new Pt(point.X, point.Y), points);

    private static bool PointInQuad(Pt point, Pt[] points)
    {
        var sign = 0;
        for (var i = 0; i < points.Length; i++)
        {
            var a = points[i];
            var b = points[(i + 1) % 4];
            var cross = (point.X - a.X) * (b.Y - a.Y) - (point.Y - a.Y) * (b.X - a.X);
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

    private static double Distance(Pt left, Pt right) =>
        Math.Sqrt(Math.Pow(left.X - right.X, 2) + Math.Pow(left.Y - right.Y, 2));

    private static double Distance(System.Windows.Point left, Pt right) =>
        Distance(new Pt(left.X, left.Y), right);

    private static double NormalizeAngle(double angle)
    {
        while (angle > Math.PI)
        {
            angle -= 2 * Math.PI;
        }
        while (angle < -Math.PI)
        {
            angle += 2 * Math.PI;
        }
        return angle;
    }

    private void UpdatePropertyText()
    {
        var selectedSub = _selectedSubId is { } id && TryFindSub(id, out _, out var sub) ? sub : null;
        var name = selectedSub is null
            ? "メイン"
            : $"サブ{_state.Subs.TakeWhile(item => item.Id != selectedSub.Id).Count() + 1}";
        var selectedOverlay = selectedSub?.Overlay ?? _state.Overlay;
        _selectedName.Text = $"選択中: {name}";
        _deleteSubButton.Visibility = selectedSub is null ? Visibility.Collapsed : Visibility.Visible;
        _deleteSubButton.IsEnabled = !_state.Locked;
        if (!_widthBox.IsKeyboardFocusWithin)
        {
            _widthBox.Text = (selectedSub?.WidthMm ?? _state.Main.WidthMm).ToString("0.###");
        }
        if (!_heightBox.IsKeyboardFocusWithin)
        {
            _heightBox.Text = (selectedSub?.HeightMm ?? _state.Main.HeightMm).ToString("0.###");
        }
        var rotation = selectedSub?.Rotation ?? _state.Main.Rotation;
        if (!_rotationBox.IsKeyboardFocusWithin)
        {
            _rotationBox.Text = (rotation * 180 / Math.PI).ToString("0.###");
        }

        _updatingControls = true;
        _opacitySlider.Value = selectedOverlay.Opacity * 100;
        _contrastSlider.Value = Math.Clamp(_state.Effects.Contrast, _contrastSlider.Minimum, _contrastSlider.Maximum);
        _sharpenSlider.Value = Math.Clamp(_state.Effects.Sharpen, _sharpenSlider.Minimum, _sharpenSlider.Maximum);
        _expansionSlider.Value = Math.Clamp(_state.Effects.ExpansionRadius, _expansionSlider.Minimum, _expansionSlider.Maximum);
        _processingEnabledCheckBox.IsChecked = _state.Effects.Enabled;
        _invertCheckBox.IsChecked = _state.Effects.Invert;
        _overlayColor.SelectedItem = selectedOverlay.ColorName switch
        {
            "Green" => "緑",
            "Cyan" => "シアン",
            "Yellow" => "黄",
            "White" => "白",
            _ => "赤"
        };
        _addSubButton.IsEnabled = !_state.Locked;
        _widthBox.IsEnabled = !_state.Locked;
        _heightBox.IsEnabled = !_state.Locked;
        _rotationBox.IsEnabled = !_state.Locked;
        _deleteSubButton.IsEnabled = !_state.Locked;
        _lockButton.Content = _state.Locked ? "🔒 ロック中" : "🔓 ロック解除";
        _centerButton.IsEnabled = !_state.Locked;
        _updatingControls = false;
        _zoomText.Text = $"{_zoom * 100:F0}%";
        Title = $"SGProjection - M6 | C=({_state.Main.Cx:F3},{_state.Main.Cy:F3}) s={_state.Scale:F6} θ={_state.Main.Rotation * 180 / Math.PI:F1}°";
    }

    private void Redraw()
    {
        _canvas.Children.Clear();
        var topLeft = CaptureToScreen(new Pt(0, 0));
        var bottomRight = CaptureToScreen(new Pt(_captureWidth, _captureHeight));
        var captureRect = new Rectangle
        {
            Width = bottomRight.X - topLeft.X,
            Height = bottomRight.Y - topLeft.Y,
            Fill = new SolidColorBrush(Color.FromRgb(40, 40, 44)),
            Stroke = Brushes.Gray,
            StrokeThickness = 1
        };
        Canvas.SetLeft(captureRect, topLeft.X);
        Canvas.SetTop(captureRect, topLeft.Y);
        _canvas.Children.Add(captureRect);

        if (_previewImage.Source is not null)
        {
            _previewImage.Width = bottomRight.X - topLeft.X;
            _previewImage.Height = bottomRight.Y - topLeft.Y;
            Canvas.SetLeft(_previewImage, topLeft.X);
            Canvas.SetTop(_previewImage, topLeft.Y);
            _canvas.Children.Add(_previewImage);
        }

        for (var x = 0; x <= _captureWidth; x += 120)
        {
            var start = CaptureToScreen(new Pt(x, 0));
            var end = CaptureToScreen(new Pt(x, _captureHeight));
            _canvas.Children.Add(new Line
            {
                X1 = start.X,
                Y1 = start.Y,
                X2 = end.X,
                Y2 = end.Y,
                Stroke = new SolidColorBrush(Color.FromArgb(70, 180, 180, 180)),
                StrokeThickness = 1
            });
        }

        for (var y = 0; y <= _captureHeight; y += 120)
        {
            var start = CaptureToScreen(new Pt(0, y));
            var end = CaptureToScreen(new Pt(_captureWidth, y));
            _canvas.Children.Add(new Line
            {
                X1 = start.X,
                Y1 = start.Y,
                X2 = end.X,
                Y2 = end.Y,
                Stroke = new SolidColorBrush(Color.FromArgb(70, 180, 180, 180)),
                StrokeThickness = 1
            });
        }

        var mainCorners = CaptureGeometry.MainCornersPixels(_state.Main, _state.Scale, _captureWidth, _captureHeight)
            .Points.Select(CaptureToScreen).ToArray();
        DrawCanvasQuad(mainCorners, CreateCanvasOverlayBrush(_state.Overlay), 3, false);

        for (var subIndex = 0; subIndex < _state.Subs.Length; subIndex++)
        {
            var sub = _state.Subs[subIndex];
            var corners = SubCornersPixels(sub, _state).Select(CaptureToScreen).ToArray();
            var selected = sub.Id == _selectedSubId;
            var subOverlay = sub.Overlay ?? _state.Overlay;
            var subBrush = CreateCanvasOverlayBrush(subOverlay);
            DrawCanvasQuad(corners, selected ? Brushes.Yellow : subBrush, selected ? 2 : 1.5, true);
            if (selected)
            {
                DrawCanvasHandles(corners, Brushes.Yellow);
                var center = CaptureToScreen(GetSelectedCenter(_state, sub.Id));
                var rotationPoint = new Pt(
                    center.X + Math.Cos(sub.Rotation) * 70,
                    center.Y + Math.Sin(sub.Rotation) * 70);
                _canvas.Children.Add(new Line
                {
                    X1 = center.X,
                    Y1 = center.Y,
                    X2 = rotationPoint.X,
                    Y2 = rotationPoint.Y,
                    Stroke = Brushes.Yellow,
                    StrokeThickness = 2
                });
                AddCanvasHandle(rotationPoint, Brushes.Yellow);
            }
        }

        if (_selectedSubId is null)
        {
            DrawCanvasHandles(mainCorners, Brushes.Red);
            var center = CaptureToScreen(CaptureCenter());
            var rotationPoint = new Pt(
                center.X + Math.Cos(_state.Main.Rotation) * 70,
                center.Y + Math.Sin(_state.Main.Rotation) * 70);
            _canvas.Children.Add(new Line
            {
                X1 = center.X,
                Y1 = center.Y,
                X2 = rotationPoint.X,
                Y2 = rotationPoint.Y,
                Stroke = Brushes.Yellow,
                StrokeThickness = 2
            });
            AddCanvasHandle(rotationPoint, Brushes.Yellow);
        }

        if (_state.Locked)
        {
            var lockIndicator = new TextBlock
            {
                Text = "🔒 操作ロック中",
                Foreground = Brushes.White,
                Background = new SolidColorBrush(Color.FromArgb(190, 80, 30, 30)),
                FontSize = 16,
                Padding = new Thickness(8)
            };
            Canvas.SetRight(lockIndicator, 12);
            Canvas.SetTop(lockIndicator, 12);
            _canvas.Children.Add(lockIndicator);
        }

        UpdatePropertyText();
        _stateChanged(_state);
    }

    private static Brush CreateCanvasOverlayBrush(OverlayStyle overlay)
    {
        var color = overlay.ColorName switch
        {
            "Green" => Colors.Lime,
            "Cyan" => Colors.Cyan,
            "Yellow" => Colors.Yellow,
            "White" => Colors.White,
            _ => Colors.Red
        };
        color.A = (byte)Math.Clamp((int)Math.Round(overlay.Opacity * 255), 0, 255);
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private void DrawCanvasQuad(Pt[] corners, Brush stroke, double thickness, bool dashed)
    {
        for (var i = 0; i < corners.Length; i++)
        {
            var start = corners[i];
            var end = corners[(i + 1) % corners.Length];
            _canvas.Children.Add(new Line
            {
                X1 = start.X,
                Y1 = start.Y,
                X2 = end.X,
                Y2 = end.Y,
                Stroke = stroke,
                StrokeThickness = thickness,
                StrokeDashArray = dashed ? new DoubleCollection { 4, 3 } : null
            });
        }
    }

    private void DrawCanvasHandles(Pt[] corners, Brush fill)
    {
        foreach (var corner in corners)
        {
            AddCanvasHandle(corner, fill);
        }
    }

    private void AddCanvasHandle(Pt point, Brush fill)
    {
        var handle = new Ellipse
        {
            Width = 14,
            Height = 14,
            Fill = fill,
            Stroke = Brushes.White,
            StrokeThickness = 1
        };
        Canvas.SetLeft(handle, point.X - 7);
        Canvas.SetTop(handle, point.Y - 7);
        _canvas.Children.Add(handle);
    }
}
