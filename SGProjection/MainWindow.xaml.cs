using System.IO;
using System.Windows;
using System.Windows.Threading;
using SGProjection.Core.State;
using SGProjection.Spike;

namespace SGProjection;

public partial class MainWindow : Window
{
    private readonly DispatcherTimer _saveTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private ProjectState _state;
    private readonly bool _loadFailed;

    public MainWindow()
    {
        InitializeComponent();
        (_state, _loadFailed) = AppStateStore.Load();
        _saveTimer.Tick += (_, _) => SaveStateImmediately();
        Closing += (_, _) => SaveStateImmediately();
        Loaded += (_, _) =>
        {
            if (_loadFailed)
            {
                MessageBox.Show(this, "保存ファイルを読み込めませんでした。既定値で起動しました。詳細はログを確認してください。", "状態の復元", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        };
    }

    private void OpenSwapChainProbe_Click(object sender, RoutedEventArgs e)
    {
        var probeWindow = new SwapChainProbeWindow { Owner = this };
        probeWindow.Show();
    }

    private void OpenWgcProbe_Click(object sender, RoutedEventArgs e)
    {
        var probeWindow = new WgcCaptureProbeWindow { Owner = this };
        probeWindow.Show();
    }

    private void RunMorphologyProbe_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var result = MorphologyProbe.VerifyBlackLineExpansion();
            MessageBox.Show(result, "S4 Morphology検証", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception exception)
        {
            MessageBox.Show(exception.ToString(), "S4 Morphology検証に失敗", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void RunScaleProbe_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var result = ScaleDownsamplingProbe.Verify4kTo1080P();
            MessageBox.Show(result, "S5 4K縮小検証", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception exception)
        {
            MessageBox.Show(exception.ToString(), "S5 4K縮小検証に失敗", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private ProjectionTestWindow? _projectionTestWindow;

    private void OpenProjectionTest_Click(object sender, RoutedEventArgs e) => ShowProjectionTestWindow(_state);

    private void ShowProjectionTestWindow(ProjectState state)
    {
        if (_projectionTestWindow is { IsLoaded: true })
        {
            _projectionTestWindow.UpdateProjectState(state);
            _projectionTestWindow.Activate();
            return;
        }

        _projectionTestWindow = new ProjectionTestWindow(state, OnProjectionStateChanged, SaveStateImmediately) { Owner = this };
        _projectionTestWindow.Closed += (_, _) => _projectionTestWindow = null;
        _projectionTestWindow.Show();
    }

    private void OnProjectionStateChanged(ProjectState state)
    {
        _state = state;
        _settingsCanvasWindow?.SetStateFromProjection(state);
        ScheduleSave();
    }

    private void OnStateChanged(ProjectState state)
    {
        _state = state;
        _projectionTestWindow?.UpdateProjectState(state);
        ScheduleSave();
    }

    private void ScheduleSave()
    {
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    internal void SaveStateImmediately(ProjectState state)
    {
        _state = state;
        SaveStateImmediately();
    }

    internal void SaveStateImmediately()
    {
        if (Dispatcher.CheckAccess())
        {
            _saveTimer.Stop();
        }

        try
        {
            AppStateStore.Save(_state);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            AppLog.Write("Failed to save project state.", exception);
            if (Dispatcher.CheckAccess())
            {
                MessageBox.Show(this, $"作業状態を保存できませんでした。\n{exception.Message}", "保存エラー", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }

    private SettingsCanvasWindow? _settingsCanvasWindow;

    private void OpenSettingsCanvas_Click(object sender, RoutedEventArgs e)
    {
        if (_settingsCanvasWindow is { IsLoaded: true })
        {
            _settingsCanvasWindow.Activate();
            return;
        }

        try
        {
            _settingsCanvasWindow = new SettingsCanvasWindow(
                _state,
                ShowProjectionTestWindow,
                frame => _projectionTestWindow?.UpdateCaptureFrame(frame),
                OnStateChanged);
            _settingsCanvasWindow.Closed += (_, _) => _settingsCanvasWindow = null;
            _settingsCanvasWindow.Show();
        }
        catch (Exception exception)
        {
            _settingsCanvasWindow = null;
            MessageBox.Show(exception.ToString(), "設定画面の起動に失敗", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void RunStabilityProbe_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var result = await MultithreadStabilityProbe.Verify60SecondsAsync();
            MessageBox.Show(result, "S6 マルチスレッド安定性検証", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception exception)
        {
            MessageBox.Show(exception.ToString(), "S6 マルチスレッド安定性検証に失敗", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void RunDirect2DProbe_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var result = Direct2DTransformProbe.VerifyFourCornerMapping();
            MessageBox.Show(
                result,
                "S1 四隅射影検証",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
        catch (Exception exception)
        {
            MessageBox.Show(
                exception.Message,
                "S1 四隅射影検証に失敗しました",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }
}